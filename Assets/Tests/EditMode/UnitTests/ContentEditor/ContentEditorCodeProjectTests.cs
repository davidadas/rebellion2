using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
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
            Assert.That(source, Does.Match(@"Initialize\s*\(\s*ModContext\s+\w+\s*\)\s*\{\s*\}"));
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
        [TestCase("public class Mod<T> : IGameMod { public void Initialize(ModContext c) {} }")]
        [TestCase(
            "public class Mod : IGameMod { private Mod() {} public void Initialize(ModContext c) {} }"
        )]
        [TestCase(
            "public class Mod : IGameMod { public void Initialize(ModContext c) {} } public class Second : Mod {}"
        )]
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
            Assert.That(issues[0].Message, Does.Contain("one public IGameMod"));
            Assert.That(File.ReadAllText(code.Output), Is.EqualTo("previous"));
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
using Rebellion.Modding;
using System.Runtime.CompilerServices;

[HarmonyPatch(typeof(Mod), nameof(Mod.Probe))]
public sealed class Mod : IGameMod
{
    public void Initialize(ModContext context)
    {
        context.OnGameLoaded(game =>
        {
            if (context.Data.TryGet(game, ""value"", out var value))
                context.Data.Set(game, ""restored"", value);
            else
                context.Data.Set(game, ""value"", Probe());
        });
        context.OnGameUnloaded(game => context.Data.Set(game, ""unloaded"", ""yes""));
    }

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

        [Test]
        public async Task WriteSnapshotAsync_CodeProject_IncludesOnlyRuntimeFilesAsync()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            Directory.CreateDirectory(Path.GetDirectoryName(code.Output));
            File.WriteAllText(code.Output, "test");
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
