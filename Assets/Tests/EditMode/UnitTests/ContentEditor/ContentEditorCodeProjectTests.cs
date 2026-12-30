using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Modding;

namespace Rebellion.Tests.ContentEditor
{
    public sealed class ContentEditorCodeProjectTests : ContentPackEditorTestBase
    {
        [Test]
        public void Create_NewProject_LeavesModInitializerEmpty()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();

            string source = File.ReadAllText(Path.Combine(code.Source, "Mod.cs"));
            Assert.That(source, Does.Contain("public sealed class Mod : GameMod"));
            Assert.That(
                source,
                Does.Contain("public override void Initialize(ModContext context) { }")
            );
        }

        [Test]
        public void Create_ExistingSources_PreservesUserEdits()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            File.WriteAllText(code.ProjectPath, "user edits");
            Assert.Throws<IOException>(() => code.Create());
            Assert.AreEqual("user edits", File.ReadAllText(code.ProjectPath));
        }

        [TestCase(null)]
        [TestCase("Imported.DLL")]
        public void Create_ExportedModWithoutSource_ProtectsOnlyAssembly(string name)
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            string folder = Directory.CreateDirectory(Path.GetDirectoryName(code.Output)).FullName;
            string file = Path.Combine(folder, name ?? Path.GetFileName(code.Output));
            File.WriteAllText(file, "original");

            Assert.Throws<IOException>(() => code.Create());
            Assert.That(Directory.Exists(code.Source), Is.False);
            Assert.That(File.ReadAllText(file), Is.EqualTo("original"));
        }

        [Test]
        public void Clean_ExportedModWithoutSource_ProtectsOnlyAssembly()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            Directory.CreateDirectory(Path.GetDirectoryName(code.Output));
            File.WriteAllText(code.Output, "original");

            Assert.Throws<IOException>(() => code.Clean());
            Assert.That(File.ReadAllText(code.Output), Is.EqualTo("original"));
        }

        [Test]
        public async Task BuildAsync_PreviouslyCollidingIDs_ProduceDistinctAssembliesAsync()
        {
            using var first = CreateMod("Fran\u00e7ois");
            using var second = CreateMod("Fran_ois");
            var a = new ContentEditorCodeProject(first);
            var b = new ContentEditorCodeProject(second);
            a.Create();
            b.Create();
            await BuildStarterAsync(a);
            await BuildStarterAsync(b);
            Assert.That(
                AssemblyName.GetAssemblyName(a.Output).Name,
                Is.Not.EqualTo(AssemblyName.GetAssemblyName(b.Output).Name).IgnoreCase
            );
        }

        [TestCase(null)]
        [TestCase("public class Helper {}")]
        [TestCase("public class Mod<T> : GameMod {}")]
        [TestCase("public class Mod : GameMod { private Mod() {} }")]
        [TestCase("public class Mod : GameMod {} public class Second : Mod {}")]
        public async Task BuildAsync_InvalidEntryPoint_PreservesLastWorkingDllAsync(string source)
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            string path = Path.Combine(code.Source, "Mod.cs");
            if (source == null)
                File.Delete(path);
            else
                File.WriteAllText(path, "using Rebellion.Modding; " + source);
            Directory.CreateDirectory(Path.GetDirectoryName(code.Output));
            File.WriteAllText(code.Output, "previous");

            var issues = await BuildWithSdkAsync(code);
            Assert.That(issues, Has.Count.EqualTo(1));
            Assert.That(issues[0].Message, Does.Contain("one public GameMod"));
            Assert.That(File.ReadAllText(code.Output), Is.EqualTo("previous"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task BuildAsync_TwoMods_InitializesBeforePatchingAndRollsBackFailureAsync(
            bool failPatch
        )
        {
            using var seed = CreateLoadableProject();
            string id = "first-" + Guid.NewGuid().ToString("N");
            using var first = CreateMod(id);
            using var second = CreateMod("second-" + Guid.NewGuid().ToString("N"));
            var a = new ContentEditorCodeProject(first);
            var b = new ContentEditorCodeProject(second);
            a.Create();
            b.Create();
            File.WriteAllText(
                Path.Combine(a.Source, "Mod.cs"),
                @"using HarmonyLib;
using Rebellion.Modding;
[HarmonyPatch(typeof(Mod), nameof(Mod.Target))]
public sealed class Mod : GameMod {
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static int Target() => 1;
    [HarmonyPostfix] public static void Postfix(ref int __result) => __result = 2;
}"
            );
            string owner = "rebellion2." + id;
            string patch = failPatch ? @"[HarmonyPatch(typeof(Mod), ""Missing"")]" : "";
            File.WriteAllText(
                Path.Combine(b.Source, "Mod.cs"),
                $@"using HarmonyLib;
using Rebellion.Modding;
{patch}
public sealed class Mod : GameMod {{
    public override void Initialize(ModContext context) {{
        if (Harmony.HasAnyPatches(""{owner}"")) throw new System.Exception(""Premature patch"");
    }}
    [HarmonyPostfix] public static void Postfix() {{ }}
}}"
            );
            await BuildStarterAsync(a);
            await BuildStarterAsync(b);
            var mods = new[]
            {
                new CodeMod(first.Mod, a.Output),
                new CodeMod(second.Mod, b.Output),
            };
            if (!failPatch)
            {
                Assert.AreEqual(2, CodeModRuntime.Load(mods).Count);
                return;
            }
            var failure = Assert.Throws<InvalidDataException>(() => CodeModRuntime.Load(mods));
            StringAssert.Contains("Cannot patch", failure.Message);
            var harmony = Assembly
                .LoadFrom(ModRuntimePaths.HarmonyPath)
                .GetType("HarmonyLib.Harmony", true);
            Assert.IsFalse(
                (bool)
                    harmony
                        .GetMethod("HasAnyPatches", new[] { typeof(string) })
                        .Invoke(null, new object[] { owner })
            );
        }

        [Test]
        public async Task BuildAsync_CompiledHarmonyMod_RestoresPatchedValueOnReloadAsync()
        {
            using var mod = CreateMod("probe-" + System.Guid.NewGuid().ToString("N"));
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            File.WriteAllText(
                Path.Combine(code.Source, "Mod.cs"),
                @"using HarmonyLib;
using Rebellion.Game;
using Rebellion.Modding;
using System.Runtime.CompilerServices;

public abstract class ModBase : GameMod { }

[HarmonyPatch(typeof(Mod), nameof(Mod.Probe))]
public sealed class Mod : ModBase
{
    public override void OnGameLoaded(GameRoot game)
    {
        if (Context.Queries.Movement == null)
            throw new System.InvalidOperationException();
        if (Context.Data.TryGet(game, ""value"", out var value))
            Context.Data.Set(game, ""restored"", value);
        else
            Context.Data.Set(game, ""value"", Probe());
    }

    public override void OnGameUnloaded(GameRoot game) =>
        Context.Data.Set(game, ""unloaded"", ""yes"");

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string Probe() => ""unpatched"";

    [HarmonyPostfix]
    public static void Postfix(ref string __result) => __result = ""patched"";
}"
            );
            await BuildStarterAsync(code);
            var contexts = CodeModRuntime.Load(new[] { new CodeMod(mod.Mod, code.Output) });
            var context = contexts[0];
            Assert.IsNull(context.Game);
            string root = Directory.GetParent(contentRoot).FullName;
            var pack = TestPackFixture.Install(Path.Combine(root, "game-content"));
            var saves = new SaveGameManager(Path.Combine(root, "saves"));
            var manager = new GameSessionManager(pack, saves, mods: contexts);
            var game = new GameRoot
            {
                Summary = new GameSummary
                {
                    PackID = pack.Definition.ID,
                    PackVersion = pack.Definition.Version,
                    ScenarioID = pack.Scenario.ID,
                },
            };
            try
            {
                manager.StartGame(game);
                Assert.AreSame(game, context.Game);
                saves.SaveGameData(game, "checkpoint");
                Assert.IsTrue(await manager.LoadGameAsync("checkpoint"));
                Assert.AreNotSame(game, context.Game);
                Assert.AreSame(manager.GetActiveGame(), context.Game);
                Assert.IsTrue(context.Data.TryGet(game, "unloaded", out _));
                Assert.IsTrue(context.Data.TryGet(context.Game, "restored", out string saved));
                Assert.AreEqual("patched", saved);
            }
            finally
            {
                manager.EndGame();
            }
            Assert.IsNull(context.Game);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ValidateWorkingCopyAsync_SaveWithoutBuild_LeavesSourceEditableAsync(
            bool clean
        )
        {
            using var seed = CreateLoadableProject();
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            if (clean)
            {
                await BuildStarterAsync(code);
                code.Clean();
            }

            await ContentPackEditorExporter.ValidateWorkingCopyAsync(
                mod,
                null,
                CancellationToken.None,
                checkStartupAndMedia: false
            );
            Assert.IsFalse(File.Exists(code.Output));
            await AssertBlockedAsync<IOException>(mod, "Build the C# project");
        }

        [Test]
        public async Task WriteSnapshotAsync_CodeProject_IncludesOnlyRuntimeFilesAsync()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            await BuildStarterAsync(code);
            string snapshot = Path.Combine(contentRoot, "snapshot");
            await ContentPackEditorExporter.WriteSnapshotAsync(
                mod,
                snapshot,
                CancellationToken.None
            );
            Assert.IsTrue(
                File.Exists(Path.Combine(snapshot, "Assemblies", Path.GetFileName(code.Output)))
            );
            Assert.IsFalse(Directory.Exists(Path.Combine(snapshot, "Source")));
        }

        [Test]
        public async Task BuildAsync_IdeBuildAndClean_PreserveValidatedOutputAsync()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            await BuildStarterAsync(code);
            byte[] validated = File.ReadAllBytes(code.Output);

            File.WriteAllText(Path.Combine(code.Source, "Mod.cs"), "public class Helper {}");
            RunIde(code, "build");
            string helper = Directory
                .GetFiles(Path.Combine(code.Source, "bin"), "*.dll", SearchOption.AllDirectories)
                .Single();
            Assert.AreEqual(
                AssemblyName.GetAssemblyName(code.Output).Name,
                AssemblyName.GetAssemblyName(helper).Name
            );
            CollectionAssert.AreEqual(validated, File.ReadAllBytes(code.Output));
            RunIde(code, "clean");
            CollectionAssert.AreEqual(validated, File.ReadAllBytes(code.Output));
        }

        [Test]
        public async Task BuildAsync_ChangedInstallation_RefreshesOnlyGeneratedReferencesAsync()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            string project = File.ReadAllText(code.ProjectPath) + "\n<!-- author's settings -->";
            File.WriteAllText(code.ProjectPath, project);
            var import = XDocument.Parse(project).Descendants("Import").Single();
            string references = Path.Combine(code.Source, import.Attribute("Project").Value);
            File.WriteAllText(references, "<Project />");

            await BuildStarterAsync(code);

            Assert.AreEqual(project, File.ReadAllText(code.ProjectPath));
            string[] paths = XDocument
                .Load(references)
                .Descendants("HintPath")
                .Select(item => item.Value)
                .ToArray();
            Assert.IsNotEmpty(paths);
            Assert.That(paths, Does.Contain(typeof(ModContext).Assembly.Location));
            Assert.IsTrue(paths.All(File.Exists));
            RunIde(code, "build");
        }

        [Test]
        public async Task BuildAsync_CallerFilePath_RepeatedBuildsProduceTheSameBytesAsync()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            File.WriteAllText(
                Path.Combine(code.Source, "Mod.cs"),
                @"using Rebellion.Modding;
using System.Runtime.CompilerServices;
public sealed class Mod : GameMod {
    static string Where([CallerFilePath] string file = """") => file;
    public override void Initialize(ModContext c) => c.Log(Where());
}"
            );
            await BuildStarterAsync(code);
            byte[] first = File.ReadAllBytes(code.Output);
            await BuildStarterAsync(code);
            CollectionAssert.AreEqual(first, File.ReadAllBytes(code.Output));
            string bytes =
                Encoding.Unicode.GetString(first)
                + Encoding.Unicode.GetString(first, 1, first.Length - 1);
            StringAssert.Contains("/_/Source/Mod.cs", bytes.Replace('\\', '/'));
            StringAssert.DoesNotContain("rebellion2-code-", bytes);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task WriteSnapshotAsync_LostProjectFile_StopsTestValidationAndExportAsync(
            bool hasDll
        )
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            if (hasDll)
                await BuildStarterAsync(code);
            File.Delete(code.ProjectPath);
            File.WriteAllText(Path.Combine(code.Source, "Mod.cs"), "public class Edited {}");
            await AssertBlockedAsync<IOException>(mod, "Source/RebellionMod.csproj");
        }

        [TestCase(null)]
        [TestCase("RebellionMod.references.props")]
        public async Task WriteSnapshotAsync_BinaryWithoutEntryPoint_RejectsUnchangedFileWithoutSdkAsync(
            string workspaceFile
        )
        {
            using var seed = CreateLoadableProject();
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            Directory.CreateDirectory(Path.GetDirectoryName(code.Output));
            File.Copy(typeof(GameRoot).Assembly.Location, code.Output);
            if (workspaceFile != null)
                File.WriteAllText(
                    Path.Combine(Path.GetDirectoryName(code.Output), workspaceFile),
                    "<Project />"
                );
            byte[] before = File.ReadAllBytes(code.Output);
            await AssertBlockedAsync<InvalidDataException>(mod, "one public GameMod");
            CollectionAssert.AreEqual(before, File.ReadAllBytes(code.Output));
        }

        [Test]
        public async Task WriteSnapshotAsync_SameAssemblyNameDifferentBytes_RechecksBinaryOnlyCopyAsync()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            await BuildStarterAsync(code);
            string source = Path.Combine(code.Source, "Mod.cs");
            File.WriteAllText(source, "public class Helper {}");
            RunIde(code, "build");
            string helper = Directory
                .GetFiles(Path.Combine(code.Source, "bin"), "*.dll", SearchOption.AllDirectories)
                .Single();
            File.Copy(helper, code.Output, true);
            Directory.Move(code.Source, Path.Combine(contentRoot, "backup"));
            await AssertBlockedAsync<InvalidDataException>(mod, "one public GameMod");
        }

        [TestCase(null)]
        [TestCase("RebellionMod.csproj")]
        [TestCase("RebellionMod.references.props")]
        public async Task WriteArchiveAsync_BinaryOnlyMod_InstallsInLongGameDirectoryWithIdenticalCodeAsync(
            string workspaceFile
        )
        {
            using var seed = ContentEditorTestData.CreateLoadableProject(contentRoot);
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            await BuildStarterAsync(code);
            byte[] expected = File.ReadAllBytes(code.Output);
            if (workspaceFile != null)
            {
                string folder = Path.GetDirectoryName(code.Output);
                File.Copy(
                    Path.Combine(code.Source, workspaceFile),
                    Path.Combine(folder, workspaceFile)
                );
                File.WriteAllText(Path.Combine(folder, "local.settings.json"), code.Source);
            }
            Directory.Move(code.Source, Path.Combine(contentRoot, "backup"));
            string zip = Path.Combine(contentRoot, "patrol.zip");
            await ContentPackEditorExporter.WriteArchiveAsync(mod, zip);
            using (var archive = ZipFile.OpenRead(zip))
            {
                CollectionAssert.AreEqual(
                    new[] { "Assemblies/Mod.dll" },
                    archive
                        .Entries.Select(item => item.FullName)
                        .Where(path => path.StartsWith("Assemblies/", StringComparison.Ordinal))
                );
                Assert.IsFalse(
                    archive.Entries.Any(item =>
                        item.FullName.StartsWith("Source/", StringComparison.Ordinal)
                    )
                );
            }

            string game = Path.Combine(Directory.GetParent(contentRoot).FullName, "installation")
                .PadRight(97, 'x');
            string content = Path.Combine(game, "Content");
            using var target = ContentEditorTestData.CreateLoadableProject(content);
            var store = new ModPackageStore(content, new ThunderstoreClient());
            await store.InstallLocalAsync(zip, Array.Empty<string>(), null, CancellationToken.None);
            var installed = ContentPackLoader.OpenExact(content, "base-pack", "standard", null);
            CollectionAssert.AreEqual(expected, installed.CodeMods.Single().Image);
        }

        [Test]
        public async Task BuildAsync_LastArrivalExample_PreservesSettledDestinationOnReloadAsync()
        {
            using var seed = ContentEditorTestData.CreateLoadableProject(contentRoot);
            using var mod = CreateMod("arrivals-" + Guid.NewGuid().ToString("N"));
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            File.Copy(
                Path.Combine(
                    UnityEngine.Application.dataPath,
                    "..",
                    "Tools",
                    "Modding",
                    "Examples",
                    "LastArrival.cs"
                ),
                Path.Combine(code.Source, "Mod.cs"),
                true
            );
            await BuildStarterAsync(code);
            string zip = Path.Combine(contentRoot, "arrival.zip");
            await ContentPackEditorExporter.WriteArchiveAsync(mod, zip);
            var store = new ModPackageStore(contentRoot, new ThunderstoreClient());
            await store.InstallLocalAsync(zip, Array.Empty<string>(), null, CancellationToken.None);
            var pack = ContentPackLoader.OpenExact(contentRoot, "base-pack", "standard", null);
            var contexts = CodeModRuntime.Load(pack.CodeMods);
            var data = contexts.Single().Data;
            var saves = new SaveGameManager(Path.Combine(contentRoot, "saves"));
            var manager = new GameSessionManager(pack, saves, mods: contexts);
            const string key = "last-arrival/v1/planet";
            try
            {
                var game = new GameRoot { Summary = pack.CreateDefaultGameSummary() };
                var session = manager.StartGame(game);
                Assert.IsTrue(data.TryGet(game, key, out string start));
                Assert.IsEmpty(start);
                session.Results.Publish(
                    new UnitArrivedResult
                    {
                        Unit = new Starfighter(),
                        Destination = new Planet { InstanceID = "home" },
                    }
                );
                saves.SaveGameData(game, "campaign");
                Assert.IsTrue(await manager.LoadGameAsync("campaign"));
                Assert.IsTrue(data.TryGet(manager.GetActiveGame(), key, out string saved));
                Assert.AreEqual("home", saved);
            }
            finally
            {
                manager.EndGame();
            }
        }

        [Test]
        public void Diagnostics_RepeatedCompilerFailure_OpensSourceOnceAtLineAndColumn()
        {
            string file = Path.Combine(contentRoot, "Mod.cs");
            File.WriteAllText(file, "broken");
            string message = "Mod.cs(12,4): error CS1002: ; expected\n";
            var errors = ContentEditorCodeProject.Diagnostics(
                message + message,
                contentRoot,
                contentRoot
            );
            Assert.AreEqual(1, errors.Count);
            Assert.AreEqual(file, errors[0].DocumentAddress);
            Assert.AreEqual((12, 4), errors[0].XmlLocation);
        }

        /// <summary>
        /// Verifies the same rejection during validation, test preparation and export.
        /// </summary>
        /// <typeparam name="T">The expected exception type.</typeparam>
        /// <param name="mod">The invalid working copy.</param>
        /// <param name="message">The expected diagnostic.</param>
        /// <returns>The pending checks.</returns>
        private async Task AssertBlockedAsync<T>(ContentPackEditorProject mod, string message)
            where T : Exception
        {
            var validate = await ExpectFailureAsync<T>(() =>
                ContentPackEditorExporter.ValidateWorkingCopyAsync(
                    mod,
                    null,
                    CancellationToken.None
                )
            );
            StringAssert.Contains(message, validate.Message);
            var play = await ExpectFailureAsync<T>(() =>
                ContentEditorPlaySession.PrepareAsync(
                    mod,
                    new ContentEditorPlayOptions(
                        "standard",
                        "alliance",
                        GameSize.Small,
                        GameDifficulty.Easy
                    )
                )
            );
            StringAssert.Contains(message, play.Message);
            string zip = Path.Combine(contentRoot, "blocked.zip");
            var export = await ExpectFailureAsync<T>(() =>
                ContentPackEditorExporter.WriteArchiveAsync(mod, zip)
            );
            StringAssert.Contains(message, export.Message);
            Assert.IsFalse(File.Exists(zip));
        }

        /// <summary>
        /// Runs an ordinary SDK command against the project opened by the IDE.
        /// </summary>
        /// <param name="code">The generated project.</param>
        /// <param name="command">The SDK operation to run.</param>
        private static void RunIde(ContentEditorCodeProject code, string command)
        {
            using var process = Process.Start(
                new ProcessStartInfo
                {
                    FileName = ContentEditorIde.Dotnet,
                    WorkingDirectory = code.Source,
                    Arguments =
                        command
                        + " RebellionMod.csproj -c Release -v:q --nologo -p:NuGetAudit=false -p:UseSharedCompilation=false",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }
            );
            Assert.IsTrue(process.WaitForExit(60000));
            Assert.AreEqual(0, process.ExitCode);
        }

        /// <summary>
        /// Compiles a starter and reports its first diagnostic on failure.
        /// </summary>
        /// <param name="code">The generated starter.</param>
        /// <returns>The pending compilation.</returns>
        private static async Task BuildStarterAsync(ContentEditorCodeProject code)
        {
            var issues = await BuildWithSdkAsync(code);
            Assert.That(issues, Is.Empty, issues.Count == 0 ? "" : issues[0].Message);
        }

        /// <summary>
        /// Runs SDK integration checks where the compiler is installed.
        /// </summary>
        /// <param name="code">The isolated mod project.</param>
        /// <returns>The compiler diagnostics.</returns>
        private static async Task<System.Collections.Generic.IReadOnlyList<ContentEditorValidationIssue>> BuildWithSdkAsync(
            ContentEditorCodeProject code
        )
        {
            try
            {
                return await code.BuildAsync(CancellationToken.None);
            }
            catch (ContentEditorCodeProject.MissingSdkException error)
            {
                Assert.Ignore(error.Message);
                throw;
            }
        }

        /// <summary>
        /// Creates a working gameplay mod beside the test installation.
        /// </summary>
        /// <param name="id">The case-sensitive mod ID.</param>
        /// <returns>The editable project.</returns>
        private ContentPackEditorProject CreateMod(string id = "raid") =>
            ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(Directory.GetParent(contentRoot).FullName, id),
                id,
                "Raid",
                "1.0.0",
                asMod: true
            );
    }
}
