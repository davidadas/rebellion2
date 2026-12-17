using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Rebellion.Game;
using Rebellion.Gameplay;
using Rebellion.Modding;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

/// <summary>
/// Creates IDE files and compiles only the authored C# sources with the bundled game references.
/// </summary>
internal sealed class ContentEditorCodeProject
{
    private const string _starter =
        @"using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Modding;

public sealed class Mod : IGameMod
{
    /// <summary>
    /// Remember the last planet reached by each fighter squadron.
    /// </summary>
    /// <param name=""context"">Storage and campaign callbacks for this mod.</param>
    public void Initialize(ModContext context)
    {
        context.Observe<UnitArrivedResult>((_, arrival) =>
        {
            if (arrival.Unit is Starfighter squadron && arrival.Destination != null)
                context.Data.Set(squadron, ""lastPlanet"", arrival.Destination.InstanceID);
        });
    }
}
";
    private const string _projectName = "RebellionMod.csproj";
    private readonly ContentPackEditorProject project;
    internal string Source => Path.Combine(project.ProjectRootPath, "Source");
    internal string ProjectPath => Path.Combine(Source, _projectName);
    internal bool Exists => File.Exists(ProjectPath);
    private string AssemblyName
    {
        get
        {
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(project.Mod.ID));
            return "RebellionMod_" + BitConverter.ToString(digest).Replace("-", "");
        }
    }
    internal string Output =>
        Path.Combine(project.ProjectRootPath, "Assemblies", AssemblyName + ".dll");

    /// <summary>
    /// Checks whether this project can author gameplay code.
    /// </summary>
    /// <param name="value">The current workspace.</param>
    /// <returns>True for editable gameplay mods.</returns>
    internal static bool Available(ContentPackEditorProject value) =>
        value?.Mod is { ClientOnly: false } && !value.IsInstalled;

    /// <summary>
    /// Identifies the source and output owned by this mod.
    /// </summary>
    /// <param name="value">An editable gameplay mod.</param>
    internal ContentEditorCodeProject(ContentPackEditorProject value)
    {
        if (!Available(value))
            throw new InvalidOperationException("Open a working gameplay mod to edit code.");
        project = value;
    }

    /// <summary>
    /// Creates the starter files without replacing existing work.
    /// </summary>
    internal void Create()
    {
        ContentEditorPaths.VerifyWritePath(project, Source, true);
        if (Directory.Exists(Source))
            throw new IOException(
                "Source already exists. Move it aside before creating a C# project."
            );
        VerifyOutput(creating: true);
        string xml = ProjectXml();
        Directory.CreateDirectory(Source);
        File.WriteAllText(Path.Combine(Source, "Mod.cs"), _starter);
        File.WriteAllText(ProjectPath, xml);
    }

    /// <summary>
    /// Deletes only the DLL produced by this editor for the selected mod.
    /// </summary>
    internal void Clean()
    {
        VerifyOutput(creating: false);
        if (File.Exists(Output))
            File.Delete(Output);
    }

    /// <summary>
    /// Protects imported DLLs that cannot be regenerated from this project.
    /// </summary>
    /// <param name="creating">Whether the editor is about to create starter sources.</param>
    private void VerifyOutput(bool creating)
    {
        string output = Output;
        ContentEditorPaths.VerifyWritePath(project, output, true);
        if (!creating && !Exists)
            throw new IOException("Restore the C# project before building or cleaning this mod.");
        string folder = Path.GetDirectoryName(output);
        if (
            Directory.Exists(folder)
            && Directory
                .EnumerateFiles(folder)
                .Any(file =>
                    Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase)
                    && (creating || Path.GetFileName(file) != Path.GetFileName(output))
                )
        )
            throw new IOException(
                "This mod already contains a gameplay DLL. Restore its source project or move the DLL to a safe backup before continuing."
            );
    }

    /// <summary>
    /// Copies only trusted validation inputs into a sibling of the untrusted source snapshot.
    /// </summary>
    /// <param name="root">The isolated build directory.</param>
    private static void PrepareCheck(string root)
    {
        string tools = Path.GetDirectoryName(ModRuntimePaths.HarmonyPath);
        string check = Directory.CreateDirectory(Path.Combine(root, "Check")).FullName;
        string entry = UnityEngine.Application.isEditor
            ? Path.Combine(
                UnityEngine.Application.dataPath,
                "Scripts",
                "Sessions",
                "ModEntryPoint.cs"
            )
            : Path.Combine(tools, "ModEntryPoint.cs");
        File.Copy(entry, Path.Combine(check, "ModEntryPoint.cs"));
        File.Copy(Path.Combine(tools, "Check.cs"), Path.Combine(check, "Check.cs"));
        File.Copy(Path.Combine(tools, "Check.csproj.txt"), Path.Combine(check, "Check.csproj"));
    }

    /// <summary>
    /// Writes a portable SDK project with local game references and no copied game binaries.
    /// </summary>
    /// <returns>The project document used by both the IDE and the isolated compiler.</returns>
    private string ProjectXml()
    {
        var files = new[]
        {
            typeof(ModContext),
            typeof(GameRoot),
            typeof(ISceneNode),
            typeof(ContentModDefinition),
            typeof(MovementCommands),
            typeof(GameSerializer),
            typeof(UnityEngine.Object),
        }
            .Select(type => type.Assembly.Location)
            .Append(ModRuntimePaths.HarmonyPath)
            .Distinct();
        return new XElement(
            "Project",
            new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            new XElement(
                "PropertyGroup",
                new XElement("TargetFramework", "netstandard2.1"),
                new XElement("LangVersion", "latest"),
                new XElement("AssemblyName", AssemblyName),
                new XElement("OutputPath", "../Assemblies/"),
                new XElement("AppendTargetFrameworkToOutputPath", "false"),
                new XElement("GenerateDependencyFile", "false"),
                new XElement("DebugType", "none")
            ),
            new XElement(
                "ItemGroup",
                files.Select(file => new XElement(
                    "Reference",
                    new XAttribute("Include", Path.GetFileNameWithoutExtension(file)),
                    new XElement("HintPath", file),
                    new XElement("Private", "false")
                ))
            )
        ).ToString();
    }

    /// <summary>
    /// Builds a clean source snapshot, without importing project-supplied MSBuild tasks or targets.
    /// </summary>
    /// <param name="token">Cancels the build before publishing its output.</param>
    /// <returns>Distinct compiler errors with links to the authored files.</returns>
    internal async Task<IReadOnlyList<ContentEditorValidationIssue>> BuildAsync(
        CancellationToken token
    )
    {
        ContentEditorPaths.VerifyWritePath(project, Source, true);
        VerifyOutput(creating: false);
        string xml = ProjectXml();
        string output = Output;
        string name = AssemblyName;
        string root = Path.Combine(
            Path.GetTempPath(),
            "rebellion2-code-" + Guid.NewGuid().ToString("N")
        );
        string work = Path.Combine(root, "Source");
        Directory.CreateDirectory(work);
        try
        {
            PrepareCheck(root);
            await Task.Run(() => CopySources(Source, work, token), token);
            File.WriteAllText(Path.Combine(work, _projectName), xml);
            var info = new ProcessStartInfo
            {
                FileName = ContentEditorIde.Dotnet,
                WorkingDirectory = work,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                Arguments =
                    "build ../Check/Check.csproj"
                    + " -c Release --nologo -v:q -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false -p:NuGetAudit=false -p:UseSharedCompilation=false",
            };
            info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
            using var process = new Process { StartInfo = info };
            try
            {
                process.Start();
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                throw new MissingSdkException(error);
            }
            using var cancel = token.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill();
                }
                catch (InvalidOperationException) { }
            });
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await Task.Run(process.WaitForExit);
            string log = await stdout + "\n" + await stderr;
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                if (
                    log.IndexOf("No .NET SDKs", StringComparison.OrdinalIgnoreCase) >= 0
                    || log.Contains("compatible .NET SDK")
                )
                    throw new MissingSdkException(null);
                string errorPath = Path.Combine(root, "Check", "entry-error.txt");
                return Diagnostics(
                    File.Exists(errorPath) ? File.ReadAllText(errorPath) : log,
                    work,
                    Source
                );
            }
            string dll = Path.Combine(root, "Assemblies", name + ".dll");
            VerifyOutput(creating: false);
            if (output != Output)
                throw new IOException("The mod ID changed during compilation. Build again.");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string temp = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(dll, temp);
                if (File.Exists(output))
                    File.Replace(temp, output, null);
                else
                    File.Move(temp, output);
            }
            finally
            {
                File.Delete(temp);
            }
            return Array.Empty<ContentEditorValidationIssue>();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Copies regular C# files while excluding links and IDE build outputs.
    /// </summary>
    /// <param name="source">The authored directory.</param>
    /// <param name="target">The corresponding temporary directory.</param>
    /// <param name="token">The active build cancellation token.</param>
    private static void CopySources(string source, string target, CancellationToken token)
    {
        foreach (var item in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            if (
                (item.Attributes & FileAttributes.ReparsePoint) != 0
                || item.Name.StartsWith(".", StringComparison.Ordinal)
            )
                continue;
            string destination = Path.Combine(target, item.Name);
            if (item is DirectoryInfo)
            {
                if (
                    item.Name.Equals("obj", StringComparison.OrdinalIgnoreCase)
                    || item.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)
                )
                    continue;
                Directory.CreateDirectory(destination);
                CopySources(item.FullName, destination, token);
            }
            else if (item.Extension.Equals(".cs", StringComparison.OrdinalIgnoreCase))
                File.Copy(item.FullName, destination);
        }
    }

    /// <summary>
    /// Maps compiler locations back to working files, rejecting paths outside the snapshot.
    /// </summary>
    /// <param name="log">Compiler output.</param>
    /// <param name="work">The build directory.</param>
    /// <param name="source">The authored directory.</param>
    /// <returns>Navigable errors or the plain build failure.</returns>
    internal static IReadOnlyList<ContentEditorValidationIssue> Diagnostics(
        string log,
        string work,
        string source
    )
    {
        var issues = new List<ContentEditorValidationIssue>();
        foreach (string line in log.Split('\n').Select(x => x.Trim()).Distinct())
        {
            Match m = Regex.Match(line, @"^(.+\.cs)\((\d+),(\d+)\): error (.+)$");
            if (!m.Success)
                continue;
            string file = Path.GetFullPath(Path.Combine(work, m.Groups[1].Value));
            if (!File.Exists(file) || !ContentEditorPaths.Contains(work, file))
                continue;
            string relative = Path.GetRelativePath(work, file);
            string message = line.Replace(" [" + Path.Combine(work, _projectName) + "]", "")
                .Replace(work + Path.DirectorySeparatorChar, "");
            issues.Add(
                new ContentEditorValidationIssue(
                    new IOException(message),
                    Path.Combine(source, relative),
                    xmlLocation: (int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value))
                )
            );
        }
        if (issues.Count == 0)
            issues.Add(new ContentEditorValidationIssue(new IOException(log.Trim())));
        return issues;
    }

    internal sealed class MissingSdkException : Exception
    {
        /// <summary>
        /// Identifies a missing SDK separately from syntax errors.
        /// </summary>
        /// <param name="cause">The process launch failure, if any.</param>
        internal MissingSdkException(Exception cause)
            : base("Install the .NET SDK to build C# mods.", cause) { }
    }
}
