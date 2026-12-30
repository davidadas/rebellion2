using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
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
        @"using Rebellion.Modding;

public sealed class Mod : GameMod
{
    /// <summary>
    /// Initializes the mod once at startup.
    /// </summary>
    /// <param name=""context"">Storage and result subscriptions for this mod.</param>
    public override void Initialize(ModContext context) { }
}
";
    private const string _projectName = "RebellionMod.csproj";
    private const string _referencesName = "RebellionMod.references.props";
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
    internal string Output => Path.Combine(project.ProjectRootPath, "Assemblies", "Mod.dll");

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
        string xml = ProjectXml(isolated: false);
        Directory.CreateDirectory(Source);
        File.WriteAllText(Path.Combine(Source, "Mod.cs"), _starter);
        RefreshReferences();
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
    /// Checks the runtime folder separately from the local IDE's build output.
    /// </summary>
    /// <returns>Gameplay DLLs that the mod supplies to the game.</returns>
    private IEnumerable<string> EnumerateGameplayDlls()
    {
        string folder = Path.GetDirectoryName(Output);
        return Directory.Exists(folder)
            ? Directory
                .EnumerateFiles(folder)
                .Where(file =>
                    Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase)
                )
            : Array.Empty<string>();
    }

    /// <summary>
    /// Keeps the code tools available until the author removes the gameplay DLL.
    /// </summary>
    internal void ValidateVisualConversion()
    {
        string[] files = EnumerateGameplayDlls().Take(2).ToArray();
        if (files.Length == 0)
            return;

        throw new IOException(
            files.Length == 1 && files[0] == Output && Exists
                ? "Use Code > Clean to remove the compiled DLL before switching to Visuals and audio."
                : "Move the DLLs in Assemblies outside the mod folder before switching to Visuals and audio."
        );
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
        if (
            EnumerateGameplayDlls()
                .Any(file => creating || Path.GetFileName(file) != Path.GetFileName(output))
        )
            throw new IOException(
                "This mod already contains a gameplay DLL. Restore its source project or move the DLL to a safe backup before continuing."
            );
    }

    /// <summary>
    /// Loads the trusted, editor-only reader. The selected mod is never loaded into the editor.
    /// </summary>
    /// <returns>The metadata reader bundled with the current editor.</returns>
    private static IModAssemblyInspector LoadInspector()
    {
        const string name = "Rebellion.ModInspection";
        Assembly reader;
        if (UnityEngine.Application.isEditor)
            reader = Assembly.Load(name);
        else
        {
            string tools = Path.GetDirectoryName(ModRuntimePaths.HarmonyPath);
            Assembly.LoadFrom(Path.Combine(tools, "Mono.Cecil.dll"));
            reader = Assembly.LoadFrom(Path.Combine(tools, name + ".dll"));
        }
        return (IModAssemblyInspector)
            Activator.CreateInstance(
                reader.GetType("Rebellion.Modding.ModAssemblyInspector", true)
            );
    }

    /// <summary>
    /// Checks the actual runtime files after copying, including imported binary-only mods.
    /// </summary>
    /// <param name="project">The project supplying this snapshot.</param>
    /// <param name="staging">The frozen runtime folder.</param>
    /// <param name="token">Cancellation for the source scan.</param>
    /// <param name="requireBuild">Whether editable source needs a compiled DLL.</param>
    internal static void ValidateSnapshot(
        ContentPackEditorProject project,
        string staging,
        CancellationToken token,
        bool requireBuild
    )
    {
        bool editable =
            requireBuild
            && Available(project)
            && new ContentEditorCodeProject(project).RequiresBuild(token);
        string[] files = Directory
            .EnumerateFiles(staging, "*", SearchOption.AllDirectories)
            .Where(file =>
                Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase)
            )
            .Take(2)
            .ToArray();
        if (files.Length == 0)
        {
            if (editable)
                throw new IOException("Build the C# project before testing or exporting this mod.");
            return;
        }
        if (
            project.Mod is not { ClientOnly: false }
            || files.Length != 1
            || Path.GetRelativePath(staging, Path.GetDirectoryName(files[0])) != "Assemblies"
        )
            throw new InvalidDataException(
                "Only gameplay mods may include one DLL directly inside Assemblies."
            );
        token.ThrowIfCancellationRequested();
        LoadInspector().Validate(files[0]);
    }

    /// <summary>
    /// Refreshes only the generated local references, preserving the author's project settings.
    /// </summary>
    internal void RefreshReferences()
    {
        string path = Path.Combine(Source, _referencesName);
        ContentEditorPaths.VerifyWritePath(project, path, true);
        string xml = new XElement("Project", GameReferences()).ToString();
        if (!File.Exists(path) || File.ReadAllText(path) != xml)
            File.WriteAllText(path, xml);
    }

    /// <summary>
    /// Builds the reference list from the current installation.
    /// </summary>
    /// <returns>Reference items that never copy game binaries to the output.</returns>
    private static XElement GameReferences()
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
            "ItemGroup",
            files.Select(file => new XElement(
                "Reference",
                new XAttribute("Include", Path.GetFileNameWithoutExtension(file)),
                new XElement("HintPath", file),
                new XElement("Private", "false")
            ))
        );
    }

    /// <summary>
    /// Identifies files that mark the root of a local C# workspace, even after a rename.
    /// </summary>
    /// <param name="path">A file in the project being staged.</param>
    /// <returns>Whether the file is the toolkit project or its generated references.</returns>
    internal static bool IsWorkspaceMarker(string path)
    {
        string name = Path.GetFileName(path);
        return name.Equals(_projectName, StringComparison.OrdinalIgnoreCase)
            || name.Equals(_referencesName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Identifies the output and intermediate folders of the generated C# project.
    /// </summary>
    /// <param name="name">A single directory name.</param>
    /// <returns>Whether the IDE generates build artifacts in this folder.</returns>
    private static bool IsBuildDirectory(string name) =>
        name.Equals("obj", StringComparison.OrdinalIgnoreCase)
        || name.Equals("bin", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Keeps ordinary IDE builds under bin and reserves staged output for isolated builds.
    /// </summary>
    /// <param name="isolated">Whether this project will run in a private build directory.</param>
    /// <returns>The SDK project for the selected build environment.</returns>
    private string ProjectXml(bool isolated)
    {
        var settings = new XElement(
            "PropertyGroup",
            new XElement("TargetFramework", "netstandard2.1"),
            new XElement("LangVersion", "latest"),
            new XElement("AssemblyName", AssemblyName)
        );
        if (isolated)
            settings.Add(
                new XElement("OutputPath", "../Assemblies/"),
                new XElement("AppendTargetFrameworkToOutputPath", "false"),
                new XElement("GenerateDependencyFile", "false"),
                new XElement("DebugType", "none"),
                new XElement("PathMap", "$(MSBuildProjectDirectory)=/_/Source")
            );
        return new XElement(
            "Project",
            new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            settings,
            isolated
                ? GameReferences()
                : new XElement("Import", new XAttribute("Project", _referencesName))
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
        RefreshReferences();
        string xml = ProjectXml(isolated: true);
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
            string source = Source;
            await Task.Run(() => CopySources(source, work, token), token);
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
                    "build "
                    + _projectName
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
                return Diagnostics(log, work, Source);
            }
            string dll = Path.Combine(root, "Assemblies", name + ".dll");
            try
            {
                LoadInspector().Validate(dll);
            }
            catch (InvalidDataException error)
            {
                return new List<ContentEditorValidationIssue> { new(error) };
            }
            if (!await Task.Run(() => SourcesMatch(source, work, token), token))
                throw new IOException("C# source files changed during compilation. Build again.");
            token.ThrowIfCancellationRequested();
            VerifyOutput(creating: false);
            if (name != AssemblyName || output != Output)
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
    /// Distinguishes a source-free package from authored C# whose project file was lost.
    /// </summary>
    /// <param name="token">Cancellation for the source scan.</param>
    /// <returns>Whether the editor must build a project.</returns>
    internal bool RequiresBuild(CancellationToken token)
    {
        if (Exists)
            return true;
        if (Directory.Exists(Source) && SourceFiles(Source, token).Any())
            throw new IOException(
                "Found C# source without Source/RebellionMod.csproj. Restore that project file before testing or exporting this mod."
            );
        return false;
    }

    /// <summary>
    /// Enumerates authored C# only, ignoring generated IDE outputs and links.
    /// </summary>
    /// <param name="directory">A source folder under the working project.</param>
    /// <param name="token">Cancellation for the source scan.</param>
    /// <returns>Source paths eligible for compilation.</returns>
    private static IEnumerable<string> SourceFiles(string directory, CancellationToken token)
    {
        foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            if (
                (item.Attributes & FileAttributes.ReparsePoint) != 0
                || item.Name.StartsWith(".", StringComparison.Ordinal)
            )
                continue;
            if (item is DirectoryInfo)
            {
                if (IsBuildDirectory(item.Name))
                    continue;
                foreach (var file in SourceFiles(item.FullName, token))
                    yield return file;
            }
            else if (item.Extension.Equals(".cs", StringComparison.OrdinalIgnoreCase))
                yield return item.FullName;
        }
    }

    /// <summary>
    /// Copies only authored C# into the private project, ignoring custom build targets.
    /// </summary>
    /// <param name="source">The authoring folder.</param>
    /// <param name="target">The empty compiler input folder.</param>
    /// <param name="token">Cancellation for the source scan.</param>
    private static void CopySources(string source, string target, CancellationToken token)
    {
        foreach (string file in SourceFiles(source, token))
        {
            string destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.Copy(file, destination);
        }
    }

    /// <summary>
    /// Compares the authored paths and bytes with the compiler inputs before publishing the DLL.
    /// </summary>
    /// <param name="source">The working source directory.</param>
    /// <param name="work">The staged source directory, excluding compiler outputs.</param>
    /// <param name="token">Cancellation for the source scan.</param>
    /// <returns>Whether this build still represents all authored C# files.</returns>
    private static bool SourcesMatch(string source, string work, CancellationToken token)
    {
        var staged = SourceFiles(work, token)
            .Select(path => Path.GetRelativePath(work, path))
            .ToHashSet(StringComparer.Ordinal);
        foreach (string file in SourceFiles(source, token))
        {
            string relative = Path.GetRelativePath(source, file);
            if (
                !staged.Remove(relative)
                || !File.ReadAllBytes(file)
                    .AsSpan()
                    .SequenceEqual(File.ReadAllBytes(Path.Combine(work, relative)))
            )
                return false;
        }
        return staged.Count == 0;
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
