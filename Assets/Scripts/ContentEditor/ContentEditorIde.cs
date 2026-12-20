using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>
/// Finds available desktop C# editors and navigates to compiler diagnostics.
/// </summary>
internal static class ContentEditorIde
{
    private const string _preference = "ContentEditor.PreferredIDE";
    private const string _code = "VS Code";
    private const string _rider = "Rider";
    private const string _visualStudio = "Visual Studio";
    private const string _default = "Default app";

    internal static string Dotnet =>
        Find(
            "dotnet",
            "/usr/local/share/dotnet/dotnet",
            "/usr/share/dotnet/dotnet",
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "dotnet",
                "dotnet.exe"
            )
        ) ?? "dotnet";

    /// <summary>
    /// Locates a tool by its standard installation or search path.
    /// </summary>
    /// <param name="name">The command name.</param>
    /// <param name="paths">Known desktop installations.</param>
    /// <returns>The executable, if installed.</returns>
    private static string Find(string name, params string[] paths)
    {
        string suffix = Path.DirectorySeparatorChar == '\\' ? ".exe" : "";
        return paths
            .Concat(
                (Environment.GetEnvironmentVariable("PATH") ?? "")
                    .Split(Path.PathSeparator)
                    .Where(Path.IsPathRooted)
                    .Select(p => Path.Combine(p, name + suffix))
            )
            .FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Enumerates available applications in preference order.
    /// </summary>
    /// <returns>Editor names and their executable paths.</returns>
    internal static Dictionary<string, string> Installed()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var result = new Dictionary<string, string>();
        string code = Find(
            "code",
            Path.Combine(local, "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(programs, "Microsoft VS Code", "Code.exe"),
            "/Applications/Visual Studio Code.app/Contents/MacOS/Electron"
        );
        if (code != null)
            result.Add(_code, code);
        string rider = Find("rider", "/Applications/Rider.app/Contents/MacOS/rider");
        foreach (
            string root in new[]
            {
                Path.Combine(local, "Programs"),
                Path.Combine(programs, "JetBrains"),
            }
        )
            if (Directory.Exists(root))
                rider ??= Directory
                    .GetDirectories(root, "*Rider*")
                    .Select(p => Path.Combine(p, "bin", "rider64.exe"))
                    .FirstOrDefault(File.Exists);
        if (rider != null)
            result.Add(_rider, rider);
        string vs = Path.Combine(programs, "Microsoft Visual Studio");
        if (Directory.Exists(vs))
        {
            string exe = Directory
                .GetDirectories(vs)
                .OrderByDescending(x => x)
                .SelectMany(p => Directory.GetDirectories(p))
                .Select(p => Path.Combine(p, "Common7", "IDE", "devenv.exe"))
                .FirstOrDefault(File.Exists);
            if (exe != null)
                result.Add(_visualStudio, exe);
        }
        result.Add(_default, null);
        return result;
    }

    /// <summary>
    /// Uses the remembered application if it is still installed.
    /// </summary>
    /// <param name="apps">Available applications.</param>
    /// <returns>The selected application name.</returns>
    internal static string Preferred(Dictionary<string, string> apps)
    {
        string saved = PlayerPrefs.GetString(_preference);
        return apps.ContainsKey(saved) ? saved : apps.Keys.First();
    }

    /// <summary>
    /// Opens an authoring folder, project, or source file without invoking a command shell.
    /// </summary>
    /// <param name="code">The selected project.</param>
    /// <param name="choice">An explicit application selection to remember.</param>
    /// <param name="issue">Optional source location.</param>
    /// <param name="folder">Whether to reveal the source directory.</param>
    internal static void Open(
        ContentEditorCodeProject code,
        string choice = null,
        ContentEditorValidationIssue issue = null,
        bool folder = false
    )
    {
        code.RefreshReferences();
        var apps = Installed();
        string app = folder ? _default : choice ?? Preferred(apps);
        string path =
            issue?.DocumentAddress ?? (folder || app == _code ? code.Source : code.ProjectPath);
        if (!ContentEditorPaths.Contains(code.Source, path))
            throw new IOException("Choose a file inside the mod source folder.");
        var info = new ProcessStartInfo
        {
            FileName = apps[app] ?? path,
            UseShellExecute = app == _default,
        };
        if (app != _default)
        {
            if (issue?.XmlLocation is { } position)
            {
                if (app == _code)
                {
                    info.ArgumentList.Add("--goto");
                    path += $":{position.Line}:{position.Column}";
                }
                else if (app == _rider)
                {
                    info.ArgumentList.Add("--line");
                    info.ArgumentList.Add(position.Line.ToString());
                    info.ArgumentList.Add("--column");
                    info.ArgumentList.Add(position.Column.ToString());
                }
            }
            info.ArgumentList.Add(path);
            if (app == _visualStudio && issue?.XmlLocation is { } line)
            {
                info.ArgumentList.Add("/Command");
                info.ArgumentList.Add("Edit.Goto " + line.Line);
            }
        }
        Process.Start(info)?.Dispose();
        if (choice != null)
        {
            PlayerPrefs.SetString(_preference, choice);
            PlayerPrefs.Save();
        }
    }
}
