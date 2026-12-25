using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using UnityEngine;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorPlaySessionTests
    {
        private string folder;
        private ContentPackEditorProject project;

        /// <summary>
        /// Creates an independent loadable campaign for authoring launch checks.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(
                Path.GetTempPath(),
                "editor-play-project-" + Guid.NewGuid().ToString("N")
            );
            project = ContentEditorTestData.CreateLoadableProject(Path.Combine(folder, "Content"));
        }

        /// <summary>
        /// Removes only the fixture-owned source project.
        /// </summary>
        [TearDown]
        public void TearDown() => Directory.Delete(folder, true);

        [TestCase("Building", "ProcessRate", -1)]
        [TestCase("Officer", "ForceValue", 32768)]
        public async Task PrepareAsync_InvalidRawNumericValue_RejectsTheSnapshotAsync(
            string kind,
            string member,
            int value
        )
        {
            ContentPackEditorRecord record = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(item => item.Kind == kind);
            XDocument xml = XDocument.Parse(record.Catalog.Document.Text);
            xml.Descendants(kind).First().SetElementValue(member, value);
            project.SetDocumentText(record.Catalog.Document, xml.ToString());
            try
            {
                using ContentEditorPlaySession session =
                    await ContentEditorPlaySession.PrepareAsync(
                        project,
                        new ContentEditorPlayOptions(
                            project.Definition.DefaultScenarioID,
                            project.GetFactionOptions().Keys.First(),
                            GameSize.Small,
                            GameDifficulty.Easy
                        )
                    );
                Assert.Fail("The invalid snapshot must not launch.");
            }
            catch (ArgumentException error)
            {
                StringAssert.Contains(record.GetField(member).Name, error.Message);
            }
        }

        [Test]
        public async Task PrepareAsync_UnsavedChanges_UsesTheSnapshotWithoutSavingTheProjectAsync()
        {
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            project.SetField(officer.GetField("DisplayName"), "Unsaved test face");
            string faction = project.GetFactionOptions().Keys.First();
            using ContentEditorPlaySession session = await ContentEditorPlaySession.PrepareAsync(
                project,
                new ContentEditorPlayOptions(
                    project.Definition.DefaultScenarioID,
                    faction,
                    GameSize.Large,
                    GameDifficulty.Medium
                )
            );
            NewGameLaunchRequest request = NewGameLaunchRequest.Read(
                new[] { "-newGame", session.RequestPath }
            );
            ContentPack pack = request.OpenContent(project.ContentRootPath);
            Assert.IsTrue(
                pack.GameData.Officers.Any(item => item.DisplayName == "Unsaved test face")
            );
            Assert.IsTrue(project.IsDirty);
            Assert.IsFalse(File.Exists(officer.Catalog.Document.TargetPath));
            Assert.AreEqual(session.PackPath, pack.PackRootPath);
            Assert.AreEqual(faction, request.Summary.PlayerFactionID);
            Assert.AreEqual(GameSize.Large, request.Summary.GalaxySize);
            Assert.AreEqual(GameDifficulty.Medium, request.Summary.Difficulty);
            Assert.AreEqual(GameResourceAvailability.Normal, request.Summary.ResourceAvailability);
            Assert.AreEqual(
                session.ProfilePath,
                UserDataPaths.Resolve(new[] { "-userDataPath", session.ProfilePath }, "unused")
            );
        }

        [TestCase(false, "draft", "draft")]
        [TestCase(true, "draft", "draft")]
        [TestCase(true, "draft", null)]
        [TestCase(true, null, "draft")]
        public async Task PrepareAsync_SelectedWorkingDependency_ReopensSameCopyAtLaunchAsync(
            bool installedCopy,
            string openedFolder,
            string libraryFolder
        )
        {
            string root = project.ContentRootPath;
            string projects = ContentFileResolver.ResolveProjectsRootPath(root);
            string draft = Path.Combine(projects, "draft");
            using var dependency = ContentPackEditorStorage.CreateInFolder(
                root,
                project.BasePackID,
                draft,
                "helper",
                "Helper",
                "1.0.0",
                asMod: true
            );
            if (installedCopy)
            {
                string installed = Path.Combine(
                    ContentFileResolver.ResolveModsRootPath(root),
                    "helper"
                );
                Directory.CreateDirectory(installed);
                File.Copy(Path.Combine(draft, "pack.xml"), Path.Combine(installed, "pack.xml"));
            }
            string path = Path.Combine(projects, "child");
            using var child = ContentPackEditorStorage.CreateInFolder(
                root,
                project.BasePackID,
                path,
                "child",
                "Child",
                "1.0.0",
                asMod: true
            );
            var selection = new UserContentSettings();
            selection.SetModLoadOrder(
                child.Definition.ID,
                new[] { "helper", "child" },
                new[] { "1.0.0", "1.0.0" },
                child.Definition.Version,
                modProjectFolders: new[] { openedFolder ?? "", "child" }
            );
            string settings = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
            string previous = File.Exists(settings) ? File.ReadAllText(settings) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            try
            {
                File.WriteAllText(
                    settings,
                    JsonUtility.ToJson(new global::UserSettings { Content = selection })
                );
                using var linked = ContentPackEditorStorage.SaveModRule(
                    child,
                    ContentEditorModRule.Requires,
                    new[] { "helper" }
                );
                using var reopened = ContentPackEditorStorage.OpenFolder(root, path);
                selection.SetModLoadOrder(
                    child.Definition.ID,
                    new[] { "helper", "child" },
                    new[] { "1.0.0", "1.0.0" },
                    child.Definition.Version,
                    modProjectFolders: new[] { libraryFolder ?? "", "child" }
                );
                File.WriteAllText(
                    settings,
                    JsonUtility.ToJson(new global::UserSettings { Content = selection })
                );
                using var session = await ContentEditorPlaySession.PrepareAsync(
                    reopened,
                    new ContentEditorPlayOptions(
                        project.Definition.DefaultScenarioID,
                        project.GetFactionOptions().Keys.First(),
                        GameSize.Large,
                        GameDifficulty.Medium
                    )
                );
                var request = NewGameLaunchRequest.Read(new[] { "-newGame", session.RequestPath });
                var loaded = request.OpenContent(root);
                Assert.That(
                    loaded.FileResolver.Mods.Single(mod => mod.ID == "helper").ProjectFolder,
                    Is.EqualTo(openedFolder)
                );
            }
            finally
            {
                if (previous == null)
                    File.Delete(settings);
                else
                    File.WriteAllText(settings, previous);
            }
        }

        [Test]
        public async Task Dispose_PreparedSession_RemovesOnlyItsSnapshotAsync()
        {
            string faction = project.GetFactionOptions().Keys.First();
            ContentEditorPlaySession session = await ContentEditorPlaySession.PrepareAsync(
                project,
                new ContentEditorPlayOptions(
                    project.Definition.DefaultScenarioID,
                    faction,
                    GameSize.Small,
                    GameDifficulty.Easy
                )
            );
            string snapshot = session.DirectoryPath;
            Assert.IsTrue(Directory.Exists(snapshot));
            session.Dispose();
            session.Dispose();
            Assert.IsFalse(Directory.Exists(snapshot));
            Assert.IsTrue(File.Exists(Path.Combine(project.PackRootPath, "pack.xml")));
        }

        [Test]
        public void PrepareAsync_CanceledRequest_LeavesTheAuthoredProjectUnchanged()
        {
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await ContentEditorPlaySession.PrepareAsync(
                    project,
                    new ContentEditorPlayOptions(
                        project.Definition.DefaultScenarioID,
                        project.GetFactionOptions().Keys.First(),
                        GameSize.Large,
                        GameDifficulty.Medium
                    ),
                    new CancellationToken(true)
                )
            );
            Assert.IsFalse(project.IsDirty);
            Assert.AreEqual(
                1,
                Directory.GetFiles(project.PackRootPath, "*", SearchOption.AllDirectories).Length
            );
        }

        [Test]
        public async Task PrepareAsync_UnknownFaction_RejectsTheTestBeforeLaunchingAsync()
        {
            Exception failure = null;
            try
            {
                await ContentEditorPlaySession.PrepareAsync(
                    project,
                    new ContentEditorPlayOptions(
                        project.Definition.DefaultScenarioID,
                        "missing-faction",
                        GameSize.Large,
                        GameDifficulty.Medium
                    )
                );
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            Assert.IsInstanceOf<ArgumentException>(failure);
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase(RuntimePlatform.WindowsPlayer, "rebellion2.exe")]
        [TestCase(RuntimePlatform.LinuxPlayer, "rebellion2.x86_64")]
        [TestCase(RuntimePlatform.WindowsPlayer, "Custom game.exe")]
        [TestCase(RuntimePlatform.LinuxPlayer, "Rebellion2.x86_64")]
        public async Task CreateStartInfo_DesktopLayout_PassesSeparateArgumentsAndAnIsolatedProfileAsync(
            RuntimePlatform platform,
            string executable
        )
        {
            string install = Path.Combine(folder, "installation with spaces");
            WritePlayer(install, executable);
            string editorData = WritePlayer(
                install,
                "rebellion2-editor" + Path.GetExtension(executable)
            );
            File.WriteAllText(
                Path.Combine(install, "uninstaller" + Path.GetExtension(executable)),
                "fixture"
            );
            using ContentEditorPlaySession session = await ContentEditorPlaySession.PrepareAsync(
                project,
                new ContentEditorPlayOptions(
                    project.Definition.DefaultScenarioID,
                    project.GetFactionOptions().Keys.First(),
                    GameSize.Small,
                    GameDifficulty.Easy
                )
            );
            var info = session.CreateStartInfo(editorData, platform);
            Assert.AreEqual(Path.Combine(install, executable), info.FileName);
            Assert.IsFalse(info.UseShellExecute);
            CollectionAssert.Contains(info.ArgumentList, session.RequestPath);
            CollectionAssert.Contains(info.ArgumentList, session.ProfilePath);
            CollectionAssert.Contains(info.ArgumentList, project.ContentRootPath);
        }

        [TestCase(0, "couldn't find Rebellion 2", "from the full game installation")]
        [TestCase(
            2,
            "found more than one copy of Rebellion 2",
            "from a folder with only one copy of the game"
        )]
        public async Task CreateStartInfo_InvalidGameCount_ExplainsHowToOpenTheEditorAsync(
            int gameCount,
            string problem,
            string correction
        )
        {
            string install = Path.Combine(folder, "installation");
            string editorData = WritePlayer(install, "rebellion2-editor.exe");
            for (int index = 0; index < gameCount; index++)
                WritePlayer(install, $"rebellion2-{index}.exe");

            using ContentEditorPlaySession session = await ContentEditorPlaySession.PrepareAsync(
                project,
                new ContentEditorPlayOptions(
                    project.Definition.DefaultScenarioID,
                    project.GetFactionOptions().Keys.First(),
                    GameSize.Small,
                    GameDifficulty.Easy
                )
            );

            IOException error = Assert.Throws<IOException>(() =>
                session.CreateStartInfo(editorData, RuntimePlatform.WindowsPlayer)
            );
            StringAssert.Contains(problem, error.Message);
            StringAssert.Contains(correction, error.Message);
        }

        /// <summary>
        /// Writes the files that identify a desktop player in the test installation.
        /// </summary>
        /// <param name="install">The fixture's installation directory.</param>
        /// <param name="executable">The player executable's filename.</param>
        /// <returns>The player's data directory.</returns>
        private static string WritePlayer(string install, string executable)
        {
            string data = Path.Combine(
                install,
                Path.GetFileNameWithoutExtension(executable) + "_Data"
            );
            string managed = Path.Combine(data, "Managed");
            Directory.CreateDirectory(managed);
            File.WriteAllText(Path.Combine(managed, "Rebellion.App.dll"), "fixture");
            File.WriteAllText(Path.Combine(install, executable), "fixture");
            return data;
        }
    }
}
