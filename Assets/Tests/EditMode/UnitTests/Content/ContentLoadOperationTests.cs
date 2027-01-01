using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Modding;
using UnityEngine;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentLoadOperationTests
    {
        private string _directory;
        private string _settingsPath;
        private string _modDirectory;
        private ContentPack _fixturePack;
        private UserSettingsManager _settings;
        private SaveGameManager _saves;
        private ContentPack _previous;

        /// <summary>
        /// Creates isolated preferences and saves with a distinct previous content identity.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "content-load-" + Guid.NewGuid().ToString("N")
            );
            _settingsPath = Path.Combine(_directory, "user-settings.json");
            _settings = CreateSettings(_settingsPath);
            _settings.Settings.Content.ActivePackID = "previous";
            _settings.Settings.Content.ActiveScenarioID = "previous-scenario";
            _settings.Settings.Content.DisabledModIDs = new[] { "other-pack-mod", "previous-mod" };
            _settings.Save();
            _saves = new SaveGameManager(Path.Combine(_directory, "saves"));
            ContentPack source = TestPackFixture.Install(Path.Combine(_directory, "Content"));
            _fixturePack = source;
            _previous = new ContentPack(
                source.ContentRootPath,
                source.PackRootPath,
                source.FileResolver,
                new ContentPackDefinition { ID = "previous" },
                source.Scenario,
                source.Factions,
                source.GameData,
                new Dictionary<string, ContentPreloadManifest>()
            );
        }

        /// <summary>
        /// Deletes only files and content owned by this fixture.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_modDirectory != null && Directory.Exists(_modDirectory))
                Directory.Delete(_modDirectory, true);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task PrepareContentReloadAsync_SelectedPackRetained_LoadsThatExactReleaseAsync(
            bool managed
        )
        {
            string original = _fixturePack.PackRootPath;
            string newer = original + "-new";
            foreach (
                string file in Directory.EnumerateFiles(original, "*", SearchOption.AllDirectories)
            )
            {
                string target = Path.Combine(newer, Path.GetRelativePath(original, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
            var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                Path.Combine(newer, "pack.xml")
            );
            definition.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(Path.Combine(newer, "pack.xml"), definition);
            string archive = managed
                ? Path.Combine(
                    ContentInstallationRegistry.GetStateRoot(_fixturePack.ContentRootPath),
                    "retained",
                    "old"
                )
                : Path.Combine(
                    ContentFileResolver.ResolveModsRootPath(_fixturePack.ContentRootPath),
                    ".versions",
                    "old"
                );
            Directory.CreateDirectory(Path.GetDirectoryName(archive));
            Directory.Move(original, archive);
            ContentLoadOperation operation = CreateOperation();

            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                packVersion: _fixturePack.Definition.Version
            );

            Assert.That(
                operation.Pack.Definition.Version,
                Is.EqualTo(_fixturePack.Definition.Version)
            );
            Assert.That(operation.Pack.PackRootPath, Is.EqualTo(archive));
        }

        [Test]
        public void Complete_SettingsWriteFailure_RestoresRememberedPackVersions()
        {
            _settings.Settings.Content.SetActivePack("previous", "1.0.0", "previous-scenario");
            _settings.Settings.Content.SetPackVersion("inactive", "2.0.0");
            ContentLoadOperation operation = CreatePreparedOperation();
            string blockedPath = Path.Combine(_directory, "blocked-versions.json");
            Directory.CreateDirectory(blockedPath);
            UserSettingsManager blocked = CreateSettings(blockedPath);
            Assert.Throws<IOException>(() => operation.Complete(operation.Pack, blocked));
            Assert.That(blocked.Settings.Content.GetPackVersion("previous"), Is.EqualTo("1.0.0"));
            Assert.That(blocked.Settings.Content.GetPackVersion("inactive"), Is.EqualTo("2.0.0"));
            Assert.That(
                blocked.Settings.Content.PackVersions.Select(selection => selection.PackID),
                Does.Not.Contain(operation.Pack.Definition.ID)
            );
        }

        [Test]
        public async Task PrepareContentReloadAsync_NewerModInstalled_KeepsAppliedReleaseAsync()
        {
            string id = CreateMod();
            string original = _modDirectory;
            string newer = original + "-new";
            Directory.CreateDirectory(newer);
            string manifest = ContentPackageManifest.Find(original);
            File.WriteAllText(
                Path.Combine(newer, "pack.xml"),
                File.ReadAllText(manifest)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );
            try
            {
                _settings.Settings.Content.SetModLoadOrder(
                    _fixturePack.Definition.ID,
                    new[] { id },
                    new[] { "1.0.0" },
                    _fixturePack.Definition.Version
                );
                ContentLoadOperation operation = CreateOperation();

                await operation.PrepareContentReloadAsync(
                    _fixturePack.Definition.ID,
                    Array.Empty<string>(),
                    new[] { id },
                    _fixturePack.Definition.Version
                );

                Assert.That(operation.Pack.FileResolver.Mods.Single().Version, Is.EqualTo("1.0.0"));
            }
            finally
            {
                Directory.Delete(newer, true);
            }
        }

        [Test]
        public async Task PrepareContentReloadAsync_PendingSelection_LeavesSettingsFileUnchangedAsync()
        {
            byte[] before = File.ReadAllBytes(_settingsPath);
            ContentLoadOperation operation = CreateOperation();

            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>()
            );
            _settings.Save();

            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
            Assert.IsTrue(operation.RequiresContentRestart);
            Assert.AreEqual("MainMenu", operation.DestinationScene);
            Assert.IsNull(operation.SaveFileName);
        }

        [Test]
        public async Task Complete_ReviewedCodeForRestart_SavesOnlyAfterValidationAsync()
        {
            string id = CreateMod("patrol");
            string folder = Path.Combine(_modDirectory, "Assemblies");
            Directory.CreateDirectory(folder);
            TestPackFixture.WriteAssembly(Path.Combine(folder, "Mod.dll"), "reviewed");
            string identity = CodeMod.Identity(OpenModSelection().CodeMods);
            Assert.IsNotEmpty(identity);
            var operation = CreateOperation();
            byte[] before = File.ReadAllBytes(_settingsPath);

            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                restartCodeIdentity: identity
            );

            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
            operation.Complete(operation.Pack, _settings);
            var saved = CreateSettings(_settingsPath).Settings.Content;
            CollectionAssert.AreEqual(
                new[] { id },
                saved.GetModLoadOrder(_fixturePack.Definition.ID)
            );
        }

        [Test]
        public async Task Complete_ReviewedProjectWithInstalledCopy_RechecksTheProjectAsync()
        {
            string id = CreateMod("patrol");
            var pack = _fixturePack.Definition;
            string root = _fixturePack.ContentRootPath;
            string project = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(root),
                "draft"
            );
            Directory.CreateDirectory(Path.Combine(project, "Assemblies"));
            File.Copy(Path.Combine(_modDirectory, "mod.xml"), Path.Combine(project, "mod.xml"));
            TestPackFixture.WriteAssembly(Path.Combine(project, "Assemblies", "Mod.dll"), "draft");
            string[] ids = { id };
            string[] folders = { "draft" };
            _settings.Settings.Content.SetModLoadOrder(
                pack.ID,
                ids,
                new[] { "1.0.0" },
                pack.Version,
                modProjectFolders: folders
            );
            var reviewed = ContentPackLoader.DiscoverModResolver(
                root,
                pack.ID,
                Array.Empty<string>(),
                ids,
                packVersion: pack.Version,
                modProjectFolders: folders
            );
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                pack.ID,
                Array.Empty<string>(),
                restartCodeIdentity: CodeMod.Identity(CodeMod.Read(reviewed))
            );

            operation.Complete(operation.Pack, _settings);

            var saved = CreateSettings(_settingsPath).Settings.Content;
            Assert.That(saved.GetModProjectFolders(pack.ID, pack.Version), Is.EqualTo(folders));
        }

        [TestCase(null)]
        [TestCase("")]
        public void PrepareContentReloadAsync_UnexpectedCode_RejectsTheSelection(string expected)
        {
            CreateMod("patrol");
            string folder = Path.Combine(_modDirectory, "Assemblies");
            Directory.CreateDirectory(folder);
            TestPackFixture.WriteAssembly(Path.Combine(folder, "Mod.dll"), "unexpected");
            byte[] before = File.ReadAllBytes(_settingsPath);
            var operation = CreateOperation();

            var error = Assert.ThrowsAsync<InvalidOperationException>(() =>
                operation.PrepareContentReloadAsync(
                    _fixturePack.Definition.ID,
                    Array.Empty<string>(),
                    restartCodeIdentity: expected
                )
            );

            StringAssert.Contains("code changed", error.Message);
            Assert.AreSame(_previous, operation.Pack);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public async Task Complete_CodeChangesAfterReview_PreservesPreviousSelectionAsync(
            bool hadCode,
            bool hasCode
        )
        {
            CreateMod("patrol");
            string folder = Path.Combine(_modDirectory, "Assemblies");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "Mod.dll");
            if (hadCode)
                TestPackFixture.WriteAssembly(file, "reviewed");
            string identity = CodeMod.Identity(OpenModSelection().CodeMods);
            var operation = CreateOperation();
            byte[] before = File.ReadAllBytes(_settingsPath);
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                restartCodeIdentity: identity
            );

            if (hasCode)
                TestPackFixture.WriteAssembly(file, "replacement");
            else
                File.Delete(file);
            var error = Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, _settings)
            );

            StringAssert.Contains("code changed", error.Message);
            Assert.IsFalse(operation.HasCommittedContent);
            Assert.AreEqual("previous", _settings.Settings.Content.ActivePackID);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public void Complete_ReturnToRetainedMenu_UsesMenuPackWithoutSavingModChanges()
        {
            var operation = CreateOperation();
            byte[] before = File.ReadAllBytes(_settingsPath);
            operation.PrepareMenuReturn(_fixturePack);

            operation.Complete(_fixturePack, _settings);

            Assert.IsTrue(operation.HasCommittedContent);
            Assert.AreSame(_fixturePack, operation.Pack);
            Assert.AreEqual("MainMenu", operation.DestinationScene);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public async Task Complete_ModXmlChangesAfterValidation_PreservesPreviousSelectionAsync(
            bool restart,
            bool newFile
        )
        {
            CreateMod("patrol");
            string relative = _fixturePack.Scenario.GenerationConfigPath;
            string address = Path.Combine(_modDirectory, "Content", "Pack", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(address));
            var generation = XDocument.Load(Path.Combine(_fixturePack.PackRootPath, relative));
            if (!newFile)
                generation.Save(address);
            var operation = CreateOperation();
            byte[] before = File.ReadAllBytes(_settingsPath);
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                restartCodeIdentity: restart ? string.Empty : null,
                reviewedMods: OpenModSelection().FileResolver.Mods
            );

            generation.Descendants("OfficerInstanceID").First().Value = "missing-officer";
            generation.Save(address);

            Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, _settings)
            );
            Assert.IsFalse(operation.HasCommittedContent);
            Assert.AreEqual("previous", _settings.Settings.Content.ActivePackID);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public async Task PrepareContentReloadAsync_NewInstallAfterReview_UsesOnlyReviewedModsAsync(
            bool restarting,
            bool empty
        )
        {
            if (!empty)
                CreateMod("patrol");
            var reviewed = OpenModSelection().FileResolver.Mods;
            var operation = CreateOperation();
            CreateMod("unreviewed");

            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                restartCodeIdentity: restarting ? string.Empty : null,
                reviewedMods: reviewed
            );
            operation.Complete(operation.Pack, _settings);

            var expected = empty ? Array.Empty<string>() : new[] { "patrol" };
            Assert.That(
                operation.Pack.FileResolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(expected)
            );
            var saved = _settings.Load().Content;
            Assert.That(saved.GetModLoadOrder(_fixturePack.Definition.ID), Is.EqualTo(expected));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Complete_NewMissingDependencyDuringApply_PreservesSelectionAsync(
            bool restarting
        )
        {
            CreateMod("patrol");
            var operation = CreateOperation();
            byte[] before = File.ReadAllBytes(_settingsPath);
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                restartCodeIdentity: restarting ? string.Empty : null
            );

            string path = ContentPackageManifest.Find(_modDirectory);
            var manifest = XDocument.Load(path);
            manifest.Root.Add(
                new XElement("Requires", new XElement("Mod", new XElement("ID", "radar")))
            );
            manifest.Save(path);
            var error = Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, _settings)
            );

            StringAssert.Contains("radar", error.Message);
            Assert.IsFalse(operation.HasCommittedContent);
            Assert.AreEqual("previous", _settings.Settings.Content.ActivePackID);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public async Task Complete_ModOrderChangedDuringRestart_PreservesSelectionAsync()
        {
            CreateMod("first");
            CreateMod("second");
            var operation = CreateOperation();
            byte[] before = File.ReadAllBytes(_settingsPath);
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                new[] { "first", "second" },
                restartCodeIdentity: string.Empty
            );
            Assert.That(operation.Pack.FileResolver.Mods.First().ID, Is.EqualTo("first"));
            string path = ContentPackageManifest.Find(_modDirectory);
            var manifest = XDocument.Load(path);
            manifest.Root.Add(new XElement("LoadBefore", new XElement("ModID", "first")));
            manifest.Save(path);

            var error = Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, _settings)
            );

            StringAssert.Contains("selected mods changed", error.Message);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public async Task Complete_ReviewedReleaseRemoved_RejectsReplacementVersionAsync()
        {
            CreateMod("patrol");
            string folder = Path.Combine(_modDirectory, "Assemblies");
            Directory.CreateDirectory(folder);
            TestPackFixture.WriteAssembly(Path.Combine(folder, "Mod.dll"), "reviewed");
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                restartCodeIdentity: CodeMod.Identity(OpenModSelection().CodeMods)
            );

            string path = ContentPackageManifest.Find(_modDirectory);
            var manifest = XDocument.Load(path);
            manifest.Root.Element("Version").Value = "2.0.0";
            manifest.Save(path);

            Assert.Throws<ContentModNotFoundException>(() =>
                operation.Complete(operation.Pack, _settings)
            );
            Assert.AreEqual("previous", _settings.Settings.Content.ActivePackID);
        }

        [Test]
        public void PrepareContentReloadAsync_CanceledCheck_DoesNotStageContent()
        {
            var operation = CreateOperation();
            Assert.CatchAsync<OperationCanceledException>(() =>
                operation.PrepareContentReloadAsync(
                    _fixturePack.Definition.ID,
                    Array.Empty<string>(),
                    restartCodeIdentity: string.Empty,
                    cancellationToken: new CancellationToken(canceled: true)
                )
            );

            Assert.AreSame(_previous, operation.Pack);
            Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, _settings)
            );
        }

        [Test]
        public void PrepareContentReloadAsync_MissingStartingOfficer_PreservesAppliedSelection()
        {
            CreateMod();
            string relative = _fixturePack.Scenario.GenerationConfigPath;
            XDocument generation = XDocument.Load(
                Path.Combine(_fixturePack.PackRootPath, relative)
            );
            generation.Descendants("OfficerInstanceID").First().Value = "missing-officer";
            string address = Path.Combine(_modDirectory, "Content", "Pack", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(address));
            generation.Save(address);
            ContentLoadOperation operation = CreateOperation();

            var error = Assert.ThrowsAsync<InvalidDataException>(() =>
                operation.PrepareContentReloadAsync(
                    _fixturePack.Definition.ID,
                    Array.Empty<string>()
                )
            );

            Assert.That(error.Message, Does.Contain("starting officer 'missing-officer'"));
            Assert.That(operation.Pack, Is.SameAs(_previous));
            Assert.That(
                CreateSettings(_settingsPath).Settings.Content.ActivePackID,
                Is.EqualTo("previous")
            );
        }

        [Test]
        public void PrepareContentReloadAsync_ComposedArtworkAliasCycle_PreservesAppliedSelection()
        {
            CreateMod();
            string modPack = Path.Combine(_modDirectory, "Content", "Pack");
            Directory.CreateDirectory(modPack);
            File.WriteAllText(
                Path.Combine(_fixturePack.PackRootPath, ContentArtworkAliases.FileName),
                "<ArtworkAliases><Image From='Pack/first' To='Pack/second'/></ArtworkAliases>"
            );
            File.WriteAllText(
                Path.Combine(modPack, ContentArtworkAliases.FileName),
                "<ArtworkAliases><Image From='Pack/second' To='Pack/first'/></ArtworkAliases>"
            );
            ContentLoadOperation operation = CreateOperation();

            var error = Assert.ThrowsAsync<InvalidDataException>(() =>
                operation.PrepareContentReloadAsync(
                    _fixturePack.Definition.ID,
                    Array.Empty<string>()
                )
            );

            Assert.That(error.Message, Does.Contain("cycle between content layers"));
            Assert.That(operation.Pack, Is.SameAs(_previous));
        }

        [Test]
        public void Complete_InitializedCandidate_PersistsCompleteModSelection()
        {
            ContentLoadOperation operation = CreatePreparedOperation();

            operation.Complete(operation.Pack, _settings);

            UserSettingsManager reloaded = CreateSettings(_settingsPath);
            Assert.AreEqual(operation.Pack.Definition.ID, reloaded.Settings.Content.ActivePackID);
            CollectionAssert.AreEqual(
                new[] { "candidate-mod", "other-pack-mod" },
                reloaded.Settings.Content.DisabledModIDs
            );
        }

        [Test]
        public async Task Complete_DisabledUniversalMod_OnlyChangesTheSelectedPackAsync()
        {
            string modID = CreateMod();
            File.WriteAllText(
                Path.Combine(_modDirectory, "mod.xml"),
                $"<ContentModDefinition><ID>{modID}</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Local</DisplayName><ClientOnly>true</ClientOnly></ContentModDefinition>"
            );
            _settings.Settings.Content.SetModLoadOrder("previous", new[] { modID });
            ContentLoadOperation operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                new[] { modID, "other-pack-mod" }
            );
            Assert.That(
                operation.Pack.FileResolver.AvailableMods.Select(mod => mod.ID),
                Does.Contain(modID)
            );

            operation.Complete(operation.Pack, _settings);

            UserContentSettings saved = CreateSettings(_settingsPath).Settings.Content;
            Assert.That(saved.DisabledModIDs, Is.EqualTo(new[] { "other-pack-mod" }));
            Assert.That(saved.GetModLoadOrder(_fixturePack.Definition.ID), Does.Not.Contain(modID));
            Assert.That(saved.GetModLoadOrder("previous"), Is.EqualTo(new[] { modID }));
        }

        [Test]
        public async Task Complete_AppliedOrder_RoundTripsThroughUserSettingsAsync()
        {
            string modID = CreateMod();
            ContentLoadOperation operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                new[] { modID }
            );

            operation.Complete(operation.Pack, _settings);

            UserSettingsManager reloaded = CreateSettings(_settingsPath);
            Assert.That(
                reloaded.Settings.Content.GetModLoadOrder(_fixturePack.Definition.ID),
                Is.EqualTo(operation.Pack.FileResolver.Mods.Select(mod => mod.ID))
            );
            Assert.That(
                reloaded.Settings.Content.GetModVersions(_fixturePack.Definition.ID),
                Is.EqualTo(operation.Pack.FileResolver.Mods.Select(mod => mod.Version))
            );
        }

        [Test]
        public async Task Complete_EditorRecordsEmptyOrder_RestartsWithFirstEnabledCodeModAsync()
        {
            string id = CreateMod("patrol");
            var folder = Directory.CreateDirectory(Path.Combine(_modDirectory, "Assemblies"));
            TestPackFixture.WriteAssembly(Path.Combine(folder.FullName, "Mod.dll"), "reviewed");
            var pack = _fixturePack.Definition;
            var content = _settings.Settings.Content;
            content.SetActivePack(pack.ID, pack.Version, _fixturePack.Scenario.ID);
            content.HasModLoadOrderPreferences = true;
            _settings.Save();
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                pack.ID,
                Array.Empty<string>(),
                new[] { id },
                restartCodeIdentity: CodeMod.Identity(OpenModSelection().CodeMods)
            );

            SetSavedMods(CreateSettings(_settingsPath));
            operation.Complete(operation.Pack, _settings);

            var saved = CreateSettings(_settingsPath).Settings.Content;
            var reopened = ContentPackLoader.OpenActive(
                _fixturePack.ContentRootPath,
                saved.ActivePackID,
                saved.ActiveScenarioID,
                saved.DisabledModIDs,
                saved.GetModLoadOrder,
                getModVersions: saved.GetModVersions
            );
            CollectionAssert.AreEqual(
                new[] { id },
                reopened.FileResolver.Mods.Select(mod => mod.ID)
            );
            CollectionAssert.DoesNotContain(saved.DisabledModIDs, id);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Complete_EditorEnablesModDuringReorder_KeepsItsEnabledStateAsync(
            bool implicitOrder
        )
        {
            string first = CreateMod("first");
            string second = CreateMod("second");
            var pack = _fixturePack.Definition;
            var content = _settings.Settings.Content;
            content.SetActivePack(pack.ID, pack.Version, _fixturePack.Scenario.ID);
            if (implicitOrder)
                content.HasModLoadOrderPreferences = true;
            else
                content.SetModLoadOrder(pack.ID, Array.Empty<string>(), packVersion: pack.Version);
            _settings.Save();
            string[] moved = { second, first };
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(pack.ID, moved, moved);

            var editor = CreateSettings(_settingsPath);
            SetSavedMods(editor, second);
            operation.Complete(operation.Pack, CreateSettings(_settingsPath));

            var saved = CreateSettings(_settingsPath).Settings.Content;
            Assert.That(saved.GetModLoadOrder(pack.ID, pack.Version), Is.EqualTo(new[] { second }));
            Assert.That(saved.DisabledModIDs, Does.Not.Contain(second));
            Assert.That(saved.GetPreferredModOrder(pack.ID, pack.Version), Is.EqualTo(moved));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Complete_EditorMovesDisabledModDuringToggle_KeepsTheNewPriorityAsync(
            bool restart
        )
        {
            string[] before = PrepareModPriority();
            var operation = CreateOperation();
            var pack = _fixturePack.Definition;
            await operation.PrepareContentReloadAsync(
                pack.ID,
                new[] { "d" },
                before,
                restartCodeIdentity: restart ? string.Empty : null
            );
            string[] moved = { "d", "a", "b", "c" };
            SavePriority(CreateSettings(_settingsPath), moved);

            operation.Complete(operation.Pack, restart ? _settings : CreateSettings(_settingsPath));

            var saved = CreateSettings(_settingsPath).Settings.Content;
            CollectionAssert.AreEqual(new[] { "a", "b", "c" }, saved.GetModLoadOrder(pack.ID));
            CollectionAssert.AreEqual(moved, saved.GetPreferredModOrder(pack.ID, pack.Version));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Complete_ConflictingPriorityChanges_RequiresAnotherReviewAsync(
            bool enableMovedMod
        )
        {
            string[] before = PrepareModPriority();
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                enableMovedMod ? new[] { "c" } : new[] { "c", "d" },
                enableMovedMod ? before : new[] { "c", "a", "d", "b" }
            );
            SavePriority(CreateSettings(_settingsPath), new[] { "d", "a", "b", "c" });
            byte[] edited = File.ReadAllBytes(_settingsPath);

            Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, CreateSettings(_settingsPath))
            );
            Assert.IsTrue(operation.HasModConflict);
            CollectionAssert.AreEqual(edited, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public async Task Complete_EditorDisablesModDuringReorder_KeepsItDisabledAfterReloadAsync()
        {
            string enabled = CreateMod("enabled");
            string disabled = CreateMod("disabled");
            var pack = _fixturePack.Definition;
            var content = _settings.Settings.Content;
            content.SetActivePack(pack.ID, pack.Version, _fixturePack.Scenario.ID);
            content.DisabledModIDs = new[] { disabled };
            content.SetModLoadOrder(
                pack.ID,
                new[] { enabled },
                new[] { "1.0.0" },
                pack.Version,
                new[] { enabled, disabled }
            );
            _settings.Save();
            string[] moved = { disabled, enabled };
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(pack.ID, new[] { disabled }, moved);

            var editor = CreateSettings(_settingsPath);
            editor.Settings.Content.DisabledModIDs = moved;
            editor.Settings.Content.SetModLoadOrder(
                pack.ID,
                Array.Empty<string>(),
                packVersion: pack.Version
            );
            editor.Save();
            operation.Complete(operation.Pack, CreateSettings(_settingsPath));

            var saved = CreateSettings(_settingsPath).Settings.Content;
            Assert.That(saved.GetModLoadOrder(pack.ID, pack.Version), Is.Empty);
            Assert.That(saved.DisabledModIDs, Is.EquivalentTo(moved));
            Assert.That(saved.GetPreferredModOrder(pack.ID, pack.Version), Is.EqualTo(moved));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Complete_EditorReordersEnabledMods_RejectsStaleReloadAsync(
            bool moveDisabled
        )
        {
            string first = CreateMod("first");
            string second = CreateMod("second");
            string disabled = CreateMod("disabled");
            SetSavedMods(_settings, first, second);
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                new[] { disabled },
                moveDisabled ? new[] { disabled, first, second } : new[] { first, second, disabled }
            );

            SetSavedMods(CreateSettings(_settingsPath), second, first);
            byte[] edited = File.ReadAllBytes(_settingsPath);
            var rebuilt = CreateSettings(_settingsPath);

            Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, rebuilt)
            );
            Assert.IsTrue(operation.HasModConflict);
            Assert.IsFalse(operation.HasCommittedContent);
            CollectionAssert.AreEqual(edited, File.ReadAllBytes(_settingsPath));
        }

        [TestCase("1.0.0", "draft")]
        [TestCase("2.0.0", "")]
        public async Task Complete_EditorReplacesEnabledCopy_RejectsStaleReloadAsync(
            string version,
            string folder
        )
        {
            string id = CreateMod("patrol");
            var pack = _fixturePack.Definition;
            SetSavedMods(_settings, id);
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(pack.ID, Array.Empty<string>());

            var editor = CreateSettings(_settingsPath);
            editor.Settings.Content.SetModLoadOrder(
                pack.ID,
                new[] { id },
                new[] { version },
                pack.Version,
                modProjectFolders: folder == "" ? Array.Empty<string>() : new[] { folder }
            );
            editor.Save();
            byte[] edited = File.ReadAllBytes(_settingsPath);
            var rebuilt = CreateSettings(_settingsPath);

            Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, rebuilt)
            );
            Assert.IsTrue(operation.HasModConflict);
            Assert.IsFalse(operation.HasCommittedContent);
            CollectionAssert.AreEqual(edited, File.ReadAllBytes(_settingsPath));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Complete_EditorDisablesModDuringApply_RejectsStaleSelectionAsync(
            bool reorder
        )
        {
            string first = CreateMod("first");
            string second = CreateMod("second");
            string third = CreateMod("third");
            SetSavedMods(_settings, first, third);
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                reorder ? new[] { second } : Array.Empty<string>(),
                reorder ? new[] { third, first, second } : new[] { first, second, third }
            );
            SetSavedMods(CreateSettings(_settingsPath), first);
            byte[] latest = File.ReadAllBytes(_settingsPath);
            var rebuilt = CreateSettings(_settingsPath);

            Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, rebuilt)
            );
            Assert.IsFalse(operation.HasCommittedContent);
            CollectionAssert.AreEqual(latest, File.ReadAllBytes(_settingsPath));
            Assert.IsTrue(operation.BeginRecovery());
            var recovered = CreateSettings(_settingsPath);
            operation.Complete(operation.Pack, recovered);
            recovered.SaveActiveSettings();
            CollectionAssert.AreEqual(
                new[] { first },
                CreateSettings(_settingsPath)
                    .Settings.Content.GetModLoadOrder(_fixturePack.Definition.ID)
            );
        }

        [Test]
        public async Task Complete_ReloadInterruptedAfterEditorSave_KeepsEditorSelectionOnQuitAsync()
        {
            string mod = CreateMod("patrol");
            SetSavedMods(_settings, mod);
            var operation = CreateOperation();
            var pack = _fixturePack.Definition;
            await operation.PrepareContentReloadAsync(pack.ID, Array.Empty<string>());
            SetSavedMods(CreateSettings(_settingsPath));

            Assert.IsTrue(operation.BeginRecovery());
            var recovered = CreateSettings(_settingsPath);
            operation.Complete(operation.Pack, recovered);
            recovered.SaveActiveSettings();

            var saved = CreateSettings(_settingsPath).Settings.Content;
            Assert.IsEmpty(saved.GetModLoadOrder(pack.ID, pack.Version));
            CollectionAssert.Contains(saved.DisabledModIDs, mod);
        }

        [TestCase("2.0.0", "")]
        [TestCase("1.0.0", "draft")]
        public async Task Complete_EditorChangesReleaseBeforeRestart_KeepsEditorSelectionAsync(
            string version,
            string folder
        )
        {
            var pack = _fixturePack.Definition;
            string mod = CreateMod("patrol");
            SetSavedMods(_settings, mod);
            var operation = CreateOperation();
            var assemblies = Directory.CreateDirectory(Path.Combine(_modDirectory, "Assemblies"));
            TestPackFixture.WriteAssembly(Path.Combine(assemblies.FullName, "Mod.dll"), "updated");
            await operation.PrepareContentReloadAsync(
                pack.ID,
                Array.Empty<string>(),
                restartCodeIdentity: CodeMod.Identity(OpenModSelection().CodeMods)
            );
            var editor = CreateSettings(_settingsPath);
            editor.Settings.Content.SetModLoadOrder(
                pack.ID,
                new[] { mod },
                new[] { version },
                pack.Version,
                modProjectFolders: folder == "" ? Array.Empty<string>() : new[] { folder }
            );
            editor.Save();
            byte[] latest = File.ReadAllBytes(_settingsPath);

            Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(operation.Pack, _settings)
            );
            Assert.IsFalse(operation.HasCommittedContent);
            CollectionAssert.AreEqual(latest, File.ReadAllBytes(_settingsPath));
            Assert.That(
                _settings.Settings.Content.GetModVersions(pack.ID),
                Is.EqualTo(new[] { version })
            );
            Assert.That(
                _settings.Settings.Content.GetModProjectFolders(pack.ID).FirstOrDefault() ?? "",
                Is.EqualTo(folder)
            );
        }

        [Test]
        public async Task Complete_EditorChangesAnotherPack_AppliesBothSelectionsAsync()
        {
            string mod = CreateMod("patrol");
            SetSavedMods(_settings);
            var operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>()
            );
            var editor = CreateSettings(_settingsPath);
            editor.Settings.Content.SetModLoadOrder("another-pack", new[] { "unrelated" });
            editor.Save();

            operation.Complete(operation.Pack, CreateSettings(_settingsPath));

            var saved = CreateSettings(_settingsPath).Settings.Content;
            Assert.That(
                saved.GetModLoadOrder(_fixturePack.Definition.ID),
                Is.EqualTo(new[] { mod })
            );
            Assert.That(saved.GetModLoadOrder("another-pack"), Is.EqualTo(new[] { "unrelated" }));
        }

        [Test]
        public void HasCommittedContent_ReplacementReady_ChangesOnlyAfterSuccessfulCommit()
        {
            ContentLoadOperation operation = CreatePreparedOperation();
            Assert.IsFalse(operation.HasCommittedContent);

            operation.Complete(operation.Pack, _settings);

            Assert.IsTrue(operation.HasCommittedContent);
            Assert.IsFalse(operation.BeginRecovery());
        }

        [TestCase(7)]
        [TestCase(31)]
        [TestCase(89)]
        public async Task Complete_ShuffledMixedMods_RestartReproducesTheAppliedStackAsync(int seed)
        {
            const string shipCatalog = "Pack/Factions/Alliance/Data/capital-ships.xml";
            const string regimentCatalog = "Pack/Factions/Alliance/Data/regiments.xml";
            const string artwork = "Pack/Assets/stack-probe";
            var mods = new List<string>();
            var icons = new Dictionary<string, byte[]>();
            for (int variant = 0; variant < 8; variant++)
            {
                string upkeep = $"upkeep-{variant}";
                string shields = $"shields-{variant}";
                string names = $"ship-name-{variant}";
                string infantry = $"infantry-{variant}";
                string travel = $"travel-{variant}";
                string art = $"art-{variant}";
                mods.AddRange(new[] { upkeep, shields, names, infantry, travel, art });
                WriteModText(
                    upkeep,
                    shipCatalog,
                    $"<CapitalShips Inherit='true'><CapitalShip><TypeID>CSAL001</TypeID><MaintenanceCost>{40 + variant}</MaintenanceCost></CapitalShip></CapitalShips>"
                );
                WriteModText(
                    shields,
                    shipCatalog,
                    "<CapitalShips Inherit='true'><CapitalShip><TypeID>CSAL001</TypeID>"
                        + "<Components><ShieldGenerator ComponentID='shield-generator-1'>"
                        + $"<Capacity>{240 + variant}</Capacity>"
                        + "</ShieldGenerator></Components></CapitalShip></CapitalShips>"
                );
                WriteModText(
                    names,
                    shipCatalog,
                    $"<CapitalShips Inherit='true'><CapitalShip><TypeID>CSAL001</TypeID><DisplayName>Trial cruiser {variant}</DisplayName></CapitalShip></CapitalShips>"
                );
                WriteModText(
                    infantry,
                    regimentCatalog,
                    $"<Regiments Inherit='true'><Regiment><TypeID>REAL001</TypeID><ConstructionCost>{15 + variant}</ConstructionCost></Regiment></Regiments>"
                );
                WriteModText(
                    travel,
                    "Application/Rules/game.xml",
                    $"<GameConfig Inherit='true'><Movement><DistanceDivisor>{2 + variant}</DistanceDivisor></Movement></GameConfig>"
                );
                CreateMod(art);
                byte[] icon = CreateStackIcon(variant);
                icons.Add(art, icon);
                string target = Path.Combine(_modDirectory, "Content", artwork + ".png");
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.WriteAllBytes(target, icon);
            }
            var random = new System.Random(seed);
            string[] order = mods.OrderBy(_ => random.Next()).ToArray();
            ContentLoadOperation operation = CreateOperation();
            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                order
            );
            operation.Complete(operation.Pack, _settings);
            WriteModText(
                "new-unapplied",
                shipCatalog,
                "<CapitalShips Inherit='true'><CapitalShip><TypeID>CSAL001</TypeID><MaintenanceCost>999</MaintenanceCost></CapitalShip></CapitalShips>"
            );
            UserContentSettings persisted = CreateSettings(_settingsPath).Settings.Content;

            ContentPack reopened = ContentPackLoader.OpenActive(
                _fixturePack.ContentRootPath,
                persisted.ActivePackID,
                persisted.ActiveScenarioID,
                persisted.DisabledModIDs,
                persisted.GetModLoadOrder,
                getModVersions: persisted.GetModVersions
            );

            var ship = reopened.GameData.CapitalShips.Single(unit => unit.TypeID == "CSAL001");
            var regiment = reopened.GameData.Regiments.Single(unit => unit.TypeID == "REAL001");
            Assert.That(reopened.FileResolver.Mods.Select(mod => mod.ID), Is.EqualTo(order));
            Assert.That(ship.MaintenanceCost, Is.EqualTo(40 + LastVariant("upkeep-")));
            Assert.That(ship.MaxShieldStrength, Is.EqualTo(240 + LastVariant("shields-")));
            Assert.That(ship.DisplayName, Is.EqualTo($"Trial cruiser {LastVariant("ship-name-")}"));
            Assert.That(regiment.ConstructionCost, Is.EqualTo(15 + LastVariant("infantry-")));
            Assert.That(
                reopened.GameData.GameConfig.Movement.DistanceDivisor,
                Is.EqualTo(2 + LastVariant("travel-"))
            );
            Assert.That(
                File.ReadAllBytes(reopened.FileResolver.ResolveFile(artwork, ".png")),
                Is.EqualTo(icons[$"art-{LastVariant("art-")}"])
            );

            int LastVariant(string prefix) =>
                int.Parse(
                    order.Last(id => id.StartsWith(prefix, System.StringComparison.Ordinal))[^1..]
                );
        }

        [Test]
        public async Task PrepareContentReloadAsync_IndependentCampaignMods_LoadsBothScenariosAsync()
        {
            WriteCampaignMod("border-skirmish", "Border skirmish", makeDefault: true);
            WriteCampaignMod("rim-defense", "Rim defense", makeDefault: false);
            ContentLoadOperation operation = CreateOperation();

            await operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                new[] { "rim-defense", "border-skirmish" }
            );

            Assert.That(operation.Pack.Scenario.ID, Is.EqualTo("border-skirmish"));
            Assert.That(
                operation.Pack.Scenarios.Select(scenario => scenario.ID),
                Is.EquivalentTo(new[] { "standard", "border-skirmish", "rim-defense" })
            );
        }

        [Test]
        public async Task PrepareContentReloadAsync_IndividuallyValidRuleEdits_RejectsTheInvalidCombinationAsync()
        {
            const string rules = "Application/Rules/game.xml";
            GameConfig defaults = _fixturePack.GameData.GameConfig.CreateCopy();
            defaults.Combat.Bombardment.StrikeRollMinimum = 1;
            defaults.Combat.Bombardment.StrikeRollMaximum = 10;
            File.WriteAllText(
                Path.Combine(_fixturePack.ContentRootPath, rules),
                SerializationHelper.Serialize(defaults)
            );
            WriteModText(
                "harder-minimum",
                rules,
                "<GameConfig Inherit='true'><Combat><Bombardment><StrikeRollMinimum>8</StrikeRollMinimum></Bombardment></Combat></GameConfig>"
            );
            WriteModText(
                "lower-maximum",
                rules,
                "<GameConfig Inherit='true'><Combat><Bombardment><StrikeRollMaximum>5</StrikeRollMaximum></Bombardment></Combat></GameConfig>"
            );
            await CreateOperation()
                .PrepareContentReloadAsync(_fixturePack.Definition.ID, new[] { "lower-maximum" });
            await CreateOperation()
                .PrepareContentReloadAsync(_fixturePack.Definition.ID, new[] { "harder-minimum" });
            byte[] committed = File.ReadAllBytes(_settingsPath);
            ContentLoadOperation combined = CreateOperation();

            var error = Assert.ThrowsAsync<InvalidDataException>(() =>
                combined.PrepareContentReloadAsync(
                    _fixturePack.Definition.ID,
                    Array.Empty<string>()
                )
            );

            Assert.That(error.Message, Does.Contain("strike roll minimum must not exceed"));
            Assert.That(combined.Pack, Is.SameAs(_previous));
            Assert.That(File.ReadAllBytes(_settingsPath), Is.EqualTo(committed));
        }

        [Test]
        public void Complete_DifferentContent_RejectsCompletionWithoutWritingSettings()
        {
            ContentLoadOperation operation = CreatePreparedOperation();
            byte[] before = File.ReadAllBytes(_settingsPath);

            Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(_previous, _settings)
            );

            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public void Complete_SettingsWriteFailure_RestoresPreferencesBeforeShutdownSave()
        {
            ContentLoadOperation operation = CreatePreparedOperation();
            string blockedPath = Path.Combine(_directory, "blocked.json");
            Directory.CreateDirectory(blockedPath);
            UserSettingsManager blocked = CreateSettings(blockedPath);

            Assert.Throws<IOException>(() => operation.Complete(operation.Pack, blocked));

            Directory.Delete(blockedPath);
            blocked.Save();
            UserSettingsManager reloaded = CreateSettings(blockedPath);
            Assert.AreEqual("previous", reloaded.Settings.Content.ActivePackID);
            CollectionAssert.AreEqual(
                new[] { "other-pack-mod", "previous-mod" },
                reloaded.Settings.Content.DisabledModIDs
            );
            Assert.IsTrue(operation.BeginRecovery());
        }

        [Test]
        public async Task BeginRecovery_PendingSavedGame_SelectsPreviousContentWithoutSaveRequestAsync()
        {
            SaveGame(_fixturePack);
            ContentLoadOperation operation = CreateOperation();
            await operation.PrepareSavedGameAsync(_saves, "campaign");

            Assert.IsTrue(operation.BeginRecovery());

            Assert.AreSame(_previous, operation.Pack);
            Assert.AreEqual("MainMenu", operation.DestinationScene);
            Assert.IsNull(operation.SaveFileName);
        }

        [Test]
        public void BeginRecovery_RecoveryAlreadyStarted_RejectsAnotherAttempt()
        {
            ContentLoadOperation operation = CreatePreparedOperation();
            operation.BeginRecovery();

            Assert.IsFalse(operation.BeginRecovery());
        }

        [Test]
        public void Complete_RestoredContent_PreservesOriginalSettingsFile()
        {
            ContentLoadOperation operation = CreatePreparedOperation();
            byte[] before = File.ReadAllBytes(_settingsPath);
            operation.BeginRecovery();
            _settings.Settings.Content.DisabledModIDs[0] = "uncommitted-change";

            operation.Complete(_previous, _settings);

            Assert.AreEqual("previous", _settings.Settings.Content.ActivePackID);
            CollectionAssert.AreEqual(
                new[] { "other-pack-mod", "previous-mod" },
                _settings.Settings.Content.DisabledModIDs
            );
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
            Assert.IsFalse(operation.BeginRecovery());
        }

        [Test]
        public void Complete_AlreadyCompleted_DoesNotWriteSettingsAgain()
        {
            ContentLoadOperation operation = CreatePreparedOperation();
            operation.Complete(operation.Pack, _settings);
            byte[] before = File.ReadAllBytes(_settingsPath);
            _settings.Settings.Content.ActivePackID = "later-selection";

            operation.Complete(operation.Pack, _settings);

            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
            Assert.IsFalse(operation.BeginRecovery());
        }

        [Test]
        public void PrepareSavedGameAsync_UnsupportedEmbeddedVersion_RejectsBeforePreparingContent()
        {
            SaveGame(_fixturePack);
            string path = _saves.GetSaveFilePath("campaign");
            XDocument xml = XDocument.Load(path);
            int version = GameMetadata.CurrentSaveVersion - 1;
            xml.Root.Element(nameof(GameRoot.Metadata))
                .SetElementValue(nameof(GameMetadata.SaveVersion), version);
            xml.Save(path);
            File.SetLastWriteTimeUtc(
                _saves.GetSaveMetadataFilePath("campaign"),
                File.GetLastWriteTimeUtc(path).AddMinutes(1)
            );
            ContentLoadOperation operation = CreateOperation();

            InvalidDataException error = Assert.ThrowsAsync<InvalidDataException>(() =>
                operation.PrepareSavedGameAsync(_saves, "campaign")
            );
            StringAssert.Contains($"uses format version {version}", error.Message);
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        public async Task PrepareSavedGameAsync_AnotherRelease_UsesItsOwnVisualsForSavesAndLobbiesAsync(
            bool enableOnTarget,
            bool samePackID
        )
        {
            var source = _fixturePack.Definition;
            string root = _fixturePack.ContentRootPath;
            var target = TestPackFixture.Install(Path.Combine(_directory, "Second"));
            string id = samePackID ? source.ID : "other-pack";
            target.Definition.ID = id;
            target.Definition.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(
                Path.Combine(target.PackRootPath, "pack.xml"),
                target.Definition
            );
            Directory.Move(target.PackRootPath, Path.Combine(root, "Packs", "Second"));

            CreateMod("ui");
            File.WriteAllText(
                Path.Combine(_modDirectory, "mod.xml"),
                "<ContentModDefinition><ID>ui</ID><Version>1.0.0</Version><DisplayName>UI</DisplayName>"
                    + "<ClientOnly>true</ClientOnly></ContentModDefinition>"
            );
            var active = ContentPackLoader.OpenDefaultScenario(
                root,
                source.ID,
                enableOnTarget ? new[] { "ui" } : Array.Empty<string>(),
                packVersion: source.Version
            );
            CreateMod("host");
            File.WriteAllText(
                Path.Combine(_modDirectory, "mod.xml"),
                "<ContentModDefinition><ID>host</ID><Version>1.0.0</Version><DisplayName>Host</DisplayName>"
                    + $"<BasePackID>{id}</BasePackID><BasePackVersion>2.0.0</BasePackVersion>"
                    + (
                        enableOnTarget
                            ? ""
                            : "<IncompatibleWith><ModID>ui</ModID></IncompatibleWith>"
                    )
                    + "</ContentModDefinition>"
            );
            var required = ContentPackLoader.OpenDefaultScenario(
                root,
                id,
                new[] { "ui" },
                packVersion: "2.0.0"
            );
            SaveGame(required);
            var preferences = _settings.Settings.Content;
            preferences.SetModLoadOrder(
                source.ID,
                active.FileResolver.Mods.Select(mod => mod.ID),
                packVersion: source.Version
            );
            preferences.SetModLoadOrder(
                id,
                enableOnTarget ? new[] { "ui", "unrelated-gameplay" } : Array.Empty<string>(),
                enableOnTarget ? new[] { "1.0.0", "1.0.0" } : Array.Empty<string>(),
                "2.0.0"
            );
            var operation = new ContentLoadOperation(
                active,
                _settings,
                new[] { "main-menu", "strategy" }
            );

            await operation.PrepareSavedGameAsync(_saves, "campaign");
            var host = required.CreateDefaultGameSummary();
            var joined = SaveContentResolver.Open(active, host, preferences);

            Assert.That(host.ModIDs, Is.EqualTo(new[] { "host" }));
            foreach (var opened in new[] { operation.Pack, joined })
            {
                Assert.That(opened.MatchesContentIdentity(host), Is.True);
                Assert.That(
                    opened.FileResolver.Mods.Select(mod => mod.ID),
                    Is.EqualTo(enableOnTarget ? new[] { "host", "ui" } : new[] { "host" })
                );
            }
        }

        [Test]
        public async Task PrepareSavedGameAsync_DifferentModSelection_PreservesNewGamePreferencesAsync()
        {
            string modID = CreateMod();
            ContentPack required = ContentPackLoader.OpenExact(
                _fixturePack.ContentRootPath,
                _fixturePack.Definition.ID,
                _fixturePack.Scenario.ID,
                Array.Empty<string>()
            );
            SaveGame(required);
            _settings.Settings.Content.DisabledModIDs = new[] { "other-pack-mod", modID };
            _settings.Settings.Content.SetModLoadOrder(
                _fixturePack.Definition.ID,
                new[] { "new-game-mod" }
            );
            _settings.Save();
            byte[] before = File.ReadAllBytes(_settingsPath);
            ContentLoadOperation operation = CreateOperation();

            await operation.PrepareSavedGameAsync(_saves, "campaign");
            operation.Complete(operation.Pack, _settings);

            Assert.IsTrue(operation.Pack.FileResolver.Mods.Any(mod => mod.ID == modID));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
            Assert.AreSame(_previous, operation.MenuPack);
        }

        [TestCase("initial", null, "missing")]
        [TestCase("initial", "updated", "different")]
        [TestCase(null, "new", "unexpected")]
        public void PrepareSavedGameAsync_SameModVersionWithChangedCode_IdentifiesRequiredRelease(
            string original,
            string replacement,
            string issue
        )
        {
            CreateMod("layer-without-code");
            string id = CreateMod("raid");
            string file = Path.Combine(_modDirectory, "Assemblies", "Mod.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            if (original != null)
                TestPackFixture.WriteAssembly(file, original);
            var initial = OpenModSelection();
            var summary = initial.CreateDefaultGameSummary();
            _saves.SaveGameData(new GameRoot { Summary = summary }, "campaign");
            var metadata = _saves.GetSaveMetadataForLoad("campaign");
            var loaded = _saves.LoadGameData("campaign");
            Assert.IsTrue(initial.MatchesContentIdentity(metadata));
            Assert.IsTrue(initial.MatchesContentIdentity(loaded.Summary));
            if (original != null)
            {
                Assert.AreEqual(2, metadata.ModCodeHashes.Length);
                Assert.AreEqual(
                    initial.CodeMods.Single().Digest,
                    metadata.ModCodeHashes[Array.IndexOf(metadata.ModIDs, id)]
                );
            }

            if (replacement == null)
                File.Delete(file);
            else
                TestPackFixture.WriteAssembly(file, replacement);
            Assert.IsTrue(initial.MatchesContentIdentity(metadata));
            var restarted = OpenModSelection();
            Assert.IsFalse(restarted.MatchesContentIdentity(metadata));
            Assert.IsFalse(restarted.MatchesContentIdentity(loaded.Summary));
            var operation = new ContentLoadOperation(restarted, _settings, Array.Empty<string>());
            var error = Assert.ThrowsAsync<InvalidOperationException>(() =>
                operation.PrepareSavedGameAsync(_saves, "campaign")
            );
            StringAssert.Contains(issue, error.Message);
            StringAssert.Contains(id, error.Message);
            StringAssert.Contains("1.0.0", error.Message);
            var manager = new GameSessionManager(restarted, _saves);
            var direct = Assert.Throws<InvalidOperationException>(() =>
                manager.StartLoadedGame(loaded)
            );
            StringAssert.Contains(issue, direct.Message);
            Assert.IsFalse(manager.HasActiveGame);
        }

        [Test]
        public void PrepareSavedGameAsync_MatchingPackWithUnloadedCode_RequiresRestart()
        {
            var current = TestPackFixture.WithCodeMod(_fixturePack);
            _saves.SaveGameData(
                new GameRoot { Summary = current.CreateDefaultGameSummary() },
                "campaign"
            );
            var operation = new ContentLoadOperation(current, _settings, Array.Empty<string>());
            var error = Assert.ThrowsAsync<InvalidOperationException>(() =>
                operation.PrepareSavedGameAsync(_saves, "campaign")
            );
            StringAssert.Contains("restart", error.Message);
        }

        [Test]
        public async Task PrepareSavedGameAsync_MatchingContent_ReusesContentWithoutSavingPreferencesAsync()
        {
            ContentPack current = _fixturePack;
            SaveGame(current);
            ContentLoadOperation operation = new ContentLoadOperation(
                current,
                _settings,
                new[] { "main-menu", "strategy" }
            );
            byte[] before = File.ReadAllBytes(_settingsPath);

            await operation.PrepareSavedGameAsync(_saves, "campaign");
            operation.Complete(current, _settings);

            Assert.IsFalse(operation.RequiresContentRestart);
            Assert.AreSame(current, operation.Pack);
            Assert.AreEqual("campaign", operation.SaveFileName);
            Assert.AreEqual("StrategyView", operation.DestinationScene);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public async Task PrepareContentReloadAsync_CallerChangesPreferences_CommitsOriginalSelectionAsync()
        {
            ContentLoadOperation operation = CreateOperation();
            string[] disabled = { "selected-mod" };
            Task preparation = operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                disabled
            );
            disabled[0] = "changed-mod";
            await preparation;

            operation.Complete(operation.Pack, _settings);

            CollectionAssert.AreEqual(
                new[] { "selected-mod" },
                _settings.Settings.Content.DisabledModIDs
            );
        }

        [Test]
        public void PrepareContentReloadAsync_AlreadyPrepared_RejectsAnotherRequest()
        {
            ContentLoadOperation operation = CreatePreparedOperation();

            Assert.ThrowsAsync<InvalidOperationException>(() =>
                operation.PrepareContentReloadAsync(
                    _fixturePack.Definition.ID,
                    Array.Empty<string>()
                )
            );
        }

        [Test]
        public void PrepareContentReloadAsync_MissingPack_RecoversWithPreviousContent()
        {
            ContentLoadOperation operation = CreateOperation();

            Assert.ThrowsAsync<InvalidOperationException>(() =>
                operation.PrepareContentReloadAsync("missing-pack", Array.Empty<string>())
            );

            Assert.AreSame(_previous, operation.Pack);
            Assert.IsFalse(operation.RequiresContentRestart);
            Assert.IsTrue(operation.BeginRecovery());
            operation.Complete(_previous, _settings);
        }

        [Test]
        public void Fail_RecoveryCannotInitialize_RejectsFurtherRecoveryAndCompletion()
        {
            ContentLoadOperation operation = CreatePreparedOperation();
            operation.BeginRecovery();

            operation.Fail();

            Assert.IsFalse(operation.BeginRecovery());
            Assert.Throws<InvalidOperationException>(() =>
                operation.Complete(_previous, _settings)
            );
        }

        [Test]
        public async Task BeginRecovery_PreparationStillRunning_RetainsPreviousSelectionAfterPreparationAsync()
        {
            ContentLoadOperation operation = CreateOperation();
            Task preparation = operation.PrepareContentReloadAsync(
                _fixturePack.Definition.ID,
                Array.Empty<string>()
            );

            Assert.IsTrue(operation.BeginRecovery());
            await preparation;

            Assert.AreSame(_previous, operation.Pack);
            Assert.IsTrue(operation.IsRecovering);
            operation.Complete(_previous, _settings);
        }

        [Test]
        public async Task BeginRecovery_SameContentSceneReady_ReturnsToMenuWithoutReconstructionAsync()
        {
            ContentPack current = _fixturePack;
            SaveGame(current);
            ContentLoadOperation operation = new ContentLoadOperation(
                current,
                _settings,
                new[] { "main-menu", "strategy" }
            );
            await operation.PrepareSavedGameAsync(_saves, "campaign");
            operation.Complete(current, _settings);

            Assert.IsTrue(operation.BeginRecovery());

            Assert.IsFalse(operation.RequiresContentRestart);
            Assert.AreEqual("MainMenu", operation.DestinationScene);
            Assert.IsNull(operation.SaveFileName);
            operation.Complete(current, _settings);
            Assert.IsFalse(operation.BeginRecovery());
        }

        [Test]
        public void PrepareCustomGame_ValidSelection_PreservesDetachedConfigurationWithoutSaving()
        {
            ContentPack selected = _fixturePack;
            GameSummary summary = GameLaunchContext.CreateDefaultSummary(selected);
            summary.Difficulty = GameDifficulty.Hard;
            summary.CustomSettings = new CustomGameSettings
            {
                GenerationConfig = selected.GameData.GenerationConfig.CreateCopy(),
            };
            byte[] before = File.ReadAllBytes(_settingsPath);
            ContentLoadOperation operation = CreateOperation();

            operation.PrepareCustomGame(selected, summary);
            summary.Difficulty = GameDifficulty.Easy;
            summary.CustomSettings.GenerationConfig.FacilityGeneration.CoreMineMultiplier = 999;

            Assert.AreSame(selected, operation.Pack);
            Assert.IsTrue(operation.RequiresContentRestart);
            Assert.AreEqual("StrategyView", operation.DestinationScene);
            Assert.IsNull(operation.SaveFileName);
            Assert.AreEqual(GameDifficulty.Hard, operation.CustomGameSummary.Difficulty);
            Assert.AreNotEqual(
                999,
                operation
                    .CustomGameSummary
                    .CustomSettings
                    .GenerationConfig
                    .FacilityGeneration
                    .CoreMineMultiplier
            );
            GameSummary exposed = operation.CustomGameSummary;
            exposed.Difficulty = GameDifficulty.Easy;
            Assert.AreEqual(GameDifficulty.Hard, operation.CustomGameSummary.Difficulty);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public void PrepareCustomGame_MismatchedIdentity_RejectsLaunchWithoutSaving()
        {
            GameSummary summary = GameLaunchContext.CreateDefaultSummary(_fixturePack);
            summary.PackID = "missing";
            byte[] before = File.ReadAllBytes(_settingsPath);
            ContentLoadOperation operation = CreateOperation();

            Assert.Throws<InvalidOperationException>(() =>
                operation.PrepareCustomGame(_fixturePack, summary)
            );

            Assert.AreSame(_previous, operation.Pack);
            Assert.IsNull(operation.CustomGameSummary);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public void BeginRecovery_CustomGame_DiscardsLaunchAndPreservesPreviousPreferences()
        {
            ContentLoadOperation operation = CreateOperation();
            operation.PrepareCustomGame(
                _fixturePack,
                GameLaunchContext.CreateDefaultSummary(_fixturePack)
            );
            byte[] before = File.ReadAllBytes(_settingsPath);

            Assert.IsTrue(operation.BeginRecovery());
            operation.Complete(_previous, _settings);

            Assert.AreSame(_previous, operation.Pack);
            Assert.AreEqual("MainMenu", operation.DestinationScene);
            Assert.IsNull(operation.CustomGameSummary);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_settingsPath));
        }

        [Test]
        public void Complete_CustomGame_RemembersAppliedOrderForTheSelectedPack()
        {
            string modID = CreateMod();
            ContentPack selected = ContentPackLoader.OpenDefaultScenario(
                _fixturePack.ContentRootPath,
                _fixturePack.Definition.ID,
                Array.Empty<string>(),
                new[] { modID }
            );
            ContentLoadOperation operation = CreateOperation();
            operation.PrepareCustomGame(selected, GameLaunchContext.CreateDefaultSummary(selected));

            operation.Complete(operation.Pack, _settings);

            Assert.That(
                _settings.Settings.Content.GetModLoadOrder(selected.Definition.ID),
                Is.EqualTo(selected.FileResolver.Mods.Select(mod => mod.ID))
            );
        }

        [Test]
        public void Complete_CustomGame_PreservesOtherPacksModPreferences()
        {
            string modID = CreateMod();
            ContentPack selected = ContentPackLoader.OpenExact(
                _fixturePack.ContentRootPath,
                _fixturePack.Definition.ID,
                _fixturePack.Scenario.ID,
                new[] { modID }
            );
            ContentLoadOperation operation = CreateOperation();
            operation.PrepareCustomGame(selected, GameLaunchContext.CreateDefaultSummary(selected));

            operation.Complete(operation.Pack, _settings);

            UserContentSettings content = CreateSettings(_settingsPath).Settings.Content;
            Assert.AreEqual(_fixturePack.Definition.ID, content.ActivePackID);
            Assert.AreEqual(_fixturePack.Scenario.ID, content.ActiveScenarioID);
            CollectionAssert.AreEquivalent(
                new[] { "other-pack-mod", "previous-mod", modID },
                content.DisabledModIDs
            );
        }

        /// <summary>
        /// Creates four mods and saves their initial priority with only a and b enabled.
        /// </summary>
        /// <returns>The initial order, including disabled mods.</returns>
        private string[] PrepareModPriority()
        {
            string[] order = { "a", "d", "b", "c" };
            foreach (string id in order)
                CreateMod(id);
            SetSavedMods(_settings, "a", "b");
            SavePriority(_settings, order);
            return order;
        }

        /// <summary>
        /// Saves a priority change while keeping a and b enabled in the same order.
        /// </summary>
        /// <param name="settings">The window saving the change.</param>
        /// <param name="order">The priority of all four mods.</param>
        private void SavePriority(UserSettingsManager settings, string[] order)
        {
            var pack = _fixturePack.Definition;
            settings.Settings.Content.SetModLoadOrder(
                pack.ID,
                new[] { "a", "b" },
                new[] { "1.0.0", "1.0.0" },
                pack.Version,
                order
            );
            settings.Save();
        }

        /// <summary>
        /// Saves the fixture pack with only the listed mods enabled.
        /// </summary>
        /// <param name="settings">The window writing the selection.</param>
        /// <param name="enabled">Enabled mod IDs in load order.</param>
        private void SetSavedMods(UserSettingsManager settings, params string[] enabled)
        {
            var pack = _fixturePack.Definition;
            var selection = settings.Settings.Content;
            selection.SetActivePack(pack.ID, pack.Version, _fixturePack.Scenario.ID);
            selection.DisabledModIDs = ContentPackLoader
                .DiscoverModResolver(_fixturePack.ContentRootPath, pack.ID, Array.Empty<string>())
                .AvailableMods.Select(mod => mod.ID)
                .Except(enabled)
                .ToArray();
            selection.SetModLoadOrder(pack.ID, enabled, enabled.Select(_ => "1.0.0"), pack.Version);
            settings.Save();
        }

        /// <summary>
        /// Reopens the fixture with all installed mods enabled.
        /// </summary>
        /// <returns>The freshly resolved content selection.</returns>
        private ContentPack OpenModSelection() =>
            ContentPackLoader.OpenExact(
                _fixturePack.ContentRootPath,
                _fixturePack.Definition.ID,
                _fixturePack.Scenario.ID,
                Array.Empty<string>()
            );

        /// <summary>
        /// Creates a pending operation over the fixture's committed content preferences.
        /// </summary>
        /// <returns>The operation.</returns>
        private ContentLoadOperation CreateOperation()
        {
            return new ContentLoadOperation(
                _previous,
                _settings,
                new[] { "main-menu", "strategy" }
            );
        }

        /// <summary>
        /// Prepares installed replacement content for lifecycle tests without mutating preferences.
        /// </summary>
        /// <returns>The prepared operation.</returns>
        private ContentLoadOperation CreatePreparedOperation()
        {
            ContentLoadOperation operation = CreateOperation();
            operation
                .PrepareContentReloadAsync(
                    _fixturePack.Definition.ID,
                    new[] { "other-pack-mod", "candidate-mod" }
                )
                .GetAwaiter()
                .GetResult();
            return operation;
        }

        /// <summary>
        /// Writes a minimal save declaring the supplied content selection.
        /// </summary>
        /// <param name="pack">The content required by the save.</param>
        private void SaveGame(ContentPack pack)
        {
            _saves.SaveGameData(
                new GameRoot
                {
                    Summary = new GameSummary
                    {
                        PackID = pack.Definition.ID,
                        PackVersion = pack.Definition.Version,
                        ScenarioID = pack.Scenario.ID,
                        ModIDs = pack.FileResolver.Mods.Select(mod => mod.ID).ToArray(),
                        ModVersions = pack.FileResolver.Mods.Select(mod => mod.Version).ToArray(),
                    },
                },
                "campaign"
            );
        }

        /// <summary>
        /// Creates a compatible mod used to verify saved-game preference reconciliation.
        /// </summary>
        /// <param name="modID">The fixture ID, or null to generate one.</param>
        /// <param name="extendsPack">Whether the fixture can register additional scenarios.</param>
        /// <returns>The mod identifier.</returns>
        private string CreateMod(string modID = null, bool extendsPack = false)
        {
            ContentPack pack = _fixturePack;
            modID ??= "content-load-test-" + Guid.NewGuid().ToString("N");
            _modDirectory = Path.Combine(
                Directory.GetParent(pack.ContentRootPath).FullName,
                "Mods",
                modID
            );
            Directory.CreateDirectory(_modDirectory);
            File.WriteAllText(
                Path.Combine(_modDirectory, "mod.xml"),
                $"<ContentModDefinition><ID>{modID}</ID><Version>1.0.0</Version>"
                    + $"<DisplayName>Content load test</DisplayName><BasePackID>{pack.Definition.ID}</BasePackID>"
                    + $"<BasePackVersion>{pack.Definition.Version}</BasePackVersion>"
                    + (extendsPack ? "<ExtendsPack>true</ExtendsPack>" : "")
                    + "</ContentModDefinition>"
            );
            return modID;
        }

        /// <summary>
        /// Creates a fixture mod that supplies one text asset.
        /// </summary>
        /// <param name="modID">The fixture mod ID.</param>
        /// <param name="address">The mod-relative content address.</param>
        /// <param name="text">The replacement asset.</param>
        private void WriteModText(string modID, string address, string text)
        {
            CreateMod(modID);
            string target = Path.Combine(_modDirectory, "Content", address);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(target, text);
        }

        /// <summary>
        /// Creates a fixture mod that registers a campaign.
        /// </summary>
        /// <param name="modID">The mod and scenario ID.</param>
        /// <param name="displayName">The scenario name.</param>
        /// <param name="makeDefault">Whether the mod sets the default scenario.</param>
        private void WriteCampaignMod(string modID, string displayName, bool makeDefault)
        {
            CreateMod(modID, extendsPack: true);
            string relative = $"Scenarios/{modID}/scenario.xml";
            string target = Path.Combine(_modDirectory, "Content", "Pack", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            ContentDefinitionSerializer.Serialize(
                target,
                new ContentScenarioDefinition
                {
                    ID = modID,
                    DisplayName = displayName,
                    GenerationConfigPath = _fixturePack.Scenario.GenerationConfigPath,
                    DefaultPlayerFactionID = _fixturePack.Scenario.DefaultPlayerFactionID,
                    PlayableFactionIDs = _fixturePack.Scenario.PlayableFactionIDs.ToList(),
                }
            );
            File.WriteAllText(
                Path.Combine(_modDirectory, "Content", "Pack", "pack.xml"),
                "<ContentPack Inherit='true'>"
                    + (makeDefault ? $"<DefaultScenarioID>{modID}</DefaultScenarioID>" : "")
                    + $"<ScenarioPaths><Path>{relative}</Path></ScenarioPaths></ContentPack>"
            );
        }

        /// <summary>
        /// Encodes a fixture icon with a distinct color.
        /// </summary>
        /// <param name="variant">The fixture color index.</param>
        /// <returns>The PNG bytes.</returns>
        private static byte[] CreateStackIcon(int variant)
        {
            var icon = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                icon.SetPixels32(
                    Enumerable.Repeat(new Color32((byte)(variant * 29), 60, 190, 255), 4).ToArray()
                );
                icon.Apply();
                return icon.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(icon);
            }
        }

        /// <summary>
        /// Loads isolated preferences without applying changes to the real display.
        /// </summary>
        /// <param name="path">The fixture-owned preference path.</param>
        /// <returns>The preference service.</returns>
        private static UserSettingsManager CreateSettings(string path)
        {
            DisplayManager display = new DisplayManager(
                () => new[] { new Vector2Int(1920, 1080) },
                () => new Vector2Int(1920, 1080),
                (_, _, _) => { }
            );
            UserSettingsManager settings = new UserSettingsManager(null, display, null, path);
            settings.Load();
            return settings;
        }
    }
}
