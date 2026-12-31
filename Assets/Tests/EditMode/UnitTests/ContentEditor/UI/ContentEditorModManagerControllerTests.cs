using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UserSettingsModel = global::UserSettings;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorModManagerControllerTests : ContentEditorViewTestBase
    {
        private ContentEditorModManagerController controller;
        private string settingsPath;
        private string previousSettings;
        private const string _eraId = "editor-fixture";
        private const string _duplicateDefinition =
            "<ContentPack><ID>duplicate</ID><DisplayName>Duplicate</DisplayName><Version>0.9.0</Version></ContentPack>";

        /// <summary>
        /// Isolates shared application preferences before exercising installation actions.
        /// </summary>
        [SetUp]
        public void SavePreferences()
        {
            settingsPath = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
            previousSettings = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            File.WriteAllText(settingsPath, "{\"Content\":{\"HasModLoadOrderPreferences\":true}}");
        }

        /// <summary>
        /// Releases the controller and restores settings before the shared view fixture is removed.
        /// </summary>
        [TearDown]
        public void RestoreLibrary()
        {
            controller?.Dispose();
            controller = null;
            if (settingsPath == null)
                return;
            if (previousSettings == null)
                File.Delete(settingsPath);
            else
                File.WriteAllText(settingsPath, previousSettings);
        }

        [TestCase(1, false, false)]
        [TestCase(2, false, false)]
        [TestCase(1, true, false)]
        [TestCase(1, false, true)]
        [TestCase(2, false, true)]
        public async Task Install_CompletionRefreshFails_RetriesWithoutInstallingAgainAsync(
            int failures,
            bool cancel,
            bool hostRefresh
        )
        {
            int remaining = failures;
            var (store, transport) = await OpenDownloadFixtureAsync(() =>
            {
                if (hostRefresh && remaining-- > 0)
                    throw new IOException("The library view could not be refreshed.");
            });
            string root = Path.Combine(folder, "downloads", "Content");
            string catalogPath = Path.Combine(root, "catalog.xml");
            string backup = catalogPath + ".refresh-test";
            bool interrupted = false;
            controller.OperationChanged += (_, _, running) =>
            {
                if (hostRefresh || running || interrupted || store.GetInstalled().Count == 0)
                    return;
                interrupted = true;
                File.Move(catalogPath, backup);
            };
            int resumed = 0;
            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "1.0.0", "Fixture"),
                () => resumed++
            );
            await WaitForIdleAsync();
            ChooseRecoveryRelease("1.0.0");
            await WaitForIdleAsync();
            Assert.That(interrupted, Is.EqualTo(!hostRefresh));
            Assert.That(store.GetInstalled().Count, Is.EqualTo(1));
            Assert.That(resumed, Is.Zero);
            string registry = File.ReadAllText(ContentInstallationRegistry.GetPath(root));
            for (int attempt = 1; attempt < failures; attempt++)
            {
                ClickDialog("Retry operation");
                await WaitForIdleAsync();
                Assert.That(resumed, Is.Zero);
            }
            if (!hostRefresh)
                File.Move(backup, catalogPath);
            if (cancel)
                controller.Cancel();
            ClickDialog("Retry operation");
            await WaitForIdleAsync();
            Assert.That(resumed, Is.EqualTo(cancel ? 0 : 1));
            Assert.That(transport.Downloads, Has.Count.EqualTo(1));
            Assert.That(
                File.ReadAllText(ContentInstallationRegistry.GetPath(root)),
                Is.EqualTo(registry)
            );
        }

        [TestCase("correct")]
        [TestCase("wrong-name")]
        [TestCase("wrong-version")]
        [TestCase("missing-manifest")]
        public async Task Import_DistributionRecovery_VerifiesBeforePublicationAsync(
            string scenario
        )
        {
            string root = Path.Combine(folder, "zip-dependency-recovery", "Content");
            TestPackFixture.Install(root);
            ScriptedClient transport = new();
            ModPackageStore store = new(root, transport);
            CacheDuplicateRelease(store);
            var dependent = store.Catalog.Read().Single();
            dependent.Latest.dependencies = new[] { "Fixture-Needed-1.0.0" };
            transport.Packages = new[] { dependent };
            File.WriteAllText(
                store.Catalog.CachePath,
                "[" + UnityEngine.JsonUtility.ToJson(dependent) + "]"
            );
            string providedVersion = scenario == "wrong-version" ? "2.0.0" : "1.0.0";
            var provided = CacheNativePack(
                store,
                scenario == "wrong-name" ? "Other" : "Needed",
                "needed",
                providedVersion
            );
            string chosen = Path.Combine(folder, "chosen-dependency.zip");
            File.Copy(GetCachedArchivePath(store, provided.full_name, providedVersion), chosen);
            if (scenario == "missing-manifest")
                using (var zip = ZipFile.Open(chosen, ZipArchiveMode.Update))
                    zip.GetEntry("manifest.json").Delete();
            controller = new ContentEditorModManagerController(
                view.ModManager,
                root,
                () => Array.Empty<string>(),
                view.ShowPackageAction,
                () => { },
                store,
                view.ShowMissingPack,
                selectArchive: () => Task.FromResult(chosen)
            );
            controller.Show(false, refresh: false);
            controller.Cancel();
            await WaitForIdleAsync();
            view.ModManager.SelectPackage(dependent.full_name);
            ClickInstall();
            await WaitForIdleAsync();
            ClickDialog("Find required package");
            var import = ManagerControl<Button>("importButton");
            Assert.That(import.interactable, Is.True);
            import.onClick.Invoke();
            await WaitForIdleAsync();
            if (scenario != "correct")
            {
                Assert.That(
                    store.GetInstalled(),
                    Is.Empty,
                    "A mismatched ZIP must be rejected before publication."
                );
                chosen = GetCachedArchivePath(store, "Fixture-Needed", "1.0.0");
                if (!File.Exists(chosen))
                    CacheNativePack(store, "Needed", "needed", "1.0.0");
                ClickDialog("Find required package");
                import.onClick.Invoke();
                await WaitForIdleAsync();
            }
            Assert.That(
                store.GetInstalled().Select(package => package.ReleaseID),
                Is.EquivalentTo(new[] { "Fixture-Needed-1.0.0", "Fixture-Duplicate-1.0.0" })
            );
            Assert.That(
                store.GetInstalled().Single(package => package.Name == "Duplicate").Dependencies,
                Is.EqualTo(new[] { "Fixture-Needed-1.0.0" })
            );
        }

        [Test]
        public async Task Show_SameLocalCopies_DistinguishesFolders()
        {
            var (root, _, store, release, projectRoot) = await CreateDevelopmentCopyAsync();
            store.Uninstall(release, Array.Empty<string>());
            var second = Path.Combine(Path.GetDirectoryName(projectRoot), "other");
            Directory.CreateDirectory(second);
            File.Copy(Path.Combine(projectRoot, "pack.xml"), Path.Combine(second, "pack.xml"));
            OpenSelectionLibrary(root, store);
            var cards = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Where(c => c.Entry.Installation?.IsDevelopment == true)
                .ToArray();
            Assert.That(
                cards.Select(card => card.Entry.Description),
                Is.EquivalentTo(new[] { "Projects/example", "Projects/other" })
            );
        }

        [Test]
        public async Task Show_HigherDevelopmentVersion_OpensCopyOnCard()
        {
            var (root, _, store, release, projectRoot) = await CreateDevelopmentCopyAsync();
            var file = Path.Combine(projectRoot, "pack.xml");
            File.WriteAllText(
                file,
                File.ReadAllText(file)
                    .Replace("<Version>1.0.0</Version>", "<Version>1.0.1</Version>")
            );
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(release.PackageID);
            var card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(c => c.Entry.ID == release.PackageID);
            var picker = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            Assert.That(picker.captionText.text, Is.EqualTo($"{card.Entry.Version} (Installed)"));
        }

        [Test]
        public async Task Activate_ArchivedInstalledPack_SelectsTheRequestedReleaseAsync()
        {
            string root = Path.Combine(folder, "archived-activation", "Content");
            var pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            var older = await InstallSelectionFixtureAsync(
                store,
                pack.Definition,
                "1.0.0",
                gamePack: true
            );
            await InstallSelectionFixtureAsync(store, pack.Definition, "2.0.0", gamePack: true);
            UserSettingsManager.UpdateContentSelection(
                root,
                "example",
                null,
                Array.Empty<InstalledModContent>(),
                true,
                "2.0.0"
            );
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(older.PackageID);
            var versions = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            versions.value = versions.options.FindIndex(option => option.text == "1.0.0");
            var activate = ManagerControl<Button>("activateButton");
            Assert.That(activate.interactable, Is.True);
            activate.onClick.Invoke();
            Assert.That(
                UserSettingsManager.ReadContentSelection().ActivePackVersion,
                Is.EqualTo("1.0.0")
            );
        }

        [Test]
        public void RefreshAfterRemoval_SpareProjectDeleted_KeepsInstalledGamePackSelected()
        {
            string root = Path.Combine(ContentEditorPaths.Resolve(folder), "spare", "Content");
            var pack = TestPackFixture.Install(root);
            var store = new ModPackageStore(root, new ThunderstoreClient());
            string local = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(root),
                "alternate"
            );
            using var project = ContentPackEditorStorage.CreateInFolder(
                root,
                pack.Definition.ID,
                local,
                "alternate",
                "Alternate",
                "1.0.0"
            );
            string installed = Path.Combine(root, "Packs", "Alternate");
            foreach (var path in Directory.GetFiles(local, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(installed, Path.GetRelativePath(local, path));
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(path, destination);
            }
            UserSettingsManager.UpdateContentSelection(
                root,
                "alternate",
                string.Empty,
                Array.Empty<InstalledModContent>(),
                false,
                "1.0.0"
            );
            OpenSelectionLibrary(root, store);
            var removed = ContentPackEditorStorage.DeleteLocalProject(
                root,
                ContentEditorLocalProject.Read(local),
                store,
                null
            );
            controller.RefreshAfterRemoval(new[] { removed });

            Assert.That(
                UserSettingsManager.ReadContentSelection().ActivePackID,
                Is.EqualTo("alternate")
            );
        }

        [Test]
        public void RefreshAfterRemoval_DeletedLocalActivePack_ClearsItsSelection()
        {
            string root = Path.Combine(folder, "local-project-removal", "Content");
            TestPackFixture.Install(root);
            string project = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(root),
                "local-project"
            );
            Directory.CreateDirectory(project);
            File.WriteAllText(
                Path.Combine(project, "pack.xml"),
                "<ContentPackage Type=\"GamePack\"><ID>local-project</ID>"
                    + "<DisplayName>Local project</DisplayName><Version>1.0.0</Version>"
                    + "</ContentPackage>"
            );
            var store = new ModPackageStore(root, new ThunderstoreClient());
            InstalledModContent removed = store
                .GetInstalled()
                .SelectMany(package => package.Content)
                .Single(content => content.ID == "local-project");
            UserSettingsManager.UpdateContentSelection(
                root,
                removed.ID,
                string.Empty,
                Array.Empty<InstalledModContent>(),
                false,
                removed.Version
            );
            OpenSelectionLibrary(root, store);
            Directory.Delete(project, recursive: true);

            controller.RefreshAfterRemoval(new[] { removed });

            UserContentSettings saved = UserSettingsManager.ReadContentSelection();
            Assert.That(saved.ActivePackID, Is.Not.EqualTo(removed.ID));
            Assert.That(saved.GetPackVersion(removed.ID), Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RefreshAfterRemoval_DeletedCampaignProject_ResetsOnlyAnUnavailableCampaign(
            bool packAvailable
        )
        {
            string root = Path.Combine(folder, "deleted-campaign", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            string id = packAvailable ? pack.Definition.ID : "missing-pack";
            string version = pack.Definition.Version;
            string projects = ContentFileResolver.ResolveProjectsRootPath(root);
            using var kept = ContentPackEditorStorage.CreateInFolder(
                root,
                pack.Definition.ID,
                Path.Combine(projects, "kept"),
                "other",
                "Other",
                "1.0.0",
                asMod: true
            );
            var preferences = new UserContentSettings();
            preferences.SetActivePack(id, version, "removed-campaign");
            preferences.SetModLoadOrder(
                id,
                new[] { "campaign", "other" },
                new[] { "1.0.0", "1.0.0" },
                version,
                modProjectFolders: new[] { "draft", "kept" }
            );
            File.WriteAllText(
                settingsPath,
                UnityEngine.JsonUtility.ToJson(new UserSettingsModel { Content = preferences })
            );
            OpenSelectionLibrary(root, new ModPackageStore(root, new ThunderstoreClient()));
            var removed = new InstalledModContent
            {
                ID = "campaign",
                Version = "1.0.0",
                ProjectRoot = Path.Combine(projects, "draft"),
                BasePackID = id,
                BasePackVersion = version,
            };

            controller.RefreshAfterRemoval(new[] { removed });

            var saved = UserSettingsManager.ReadContentSelection();
            Assert.That(saved.GetModLoadOrder(id), Is.EqualTo(new[] { "other" }));
            Assert.That(
                saved.ActiveScenarioID,
                Is.EqualTo(packAvailable ? pack.Scenario.ID : "removed-campaign")
            );
        }

        [TestCase("healthy")]
        [TestCase("missing-base")]
        [TestCase("missing-mod")]
        public async Task Uninstall_SavedStack_ClearsRemovedMembershipAsync(string scenario)
        {
            string root = Path.Combine(folder, "unavailable-selection", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            ScriptedClient transport = new() { Packages = Array.Empty<ThunderstorePackage>() };
            ModPackageStore store = new(root, transport);
            var basis =
                scenario == "missing-base"
                    ? new ContentPackDefinition { ID = "unavailable-base", Version = "1.0.0" }
                    : pack.Definition;
            var installed = await InstallSelectionFixtureAsync(store, basis, "1.0.0");
            var preferences = new UserContentSettings();
            preferences.SetActivePack(
                pack.Definition.ID,
                pack.Definition.Version,
                pack.Scenario.ID
            );
            preferences.SetModLoadOrder(
                basis.ID,
                scenario == "missing-mod"
                    ? new[] { "example", "unavailable-mod" }
                    : new[] { "example" },
                scenario == "missing-mod" ? new[] { "1.0.0", "1.0.0" } : new[] { "1.0.0" },
                "1.0.0"
            );
            File.WriteAllText(
                settingsPath,
                UnityEngine.JsonUtility.ToJson(new UserSettingsModel { Content = preferences })
            );
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(installed.PackageID);
            var uninstall = ManagerControl<Button>("uninstallButton", includeInactive: true);
            Assert.That(uninstall.interactable, Is.True);
            uninstall.onClick.Invoke();
            ClickDialog("Uninstall");
            await WaitForIdleAsync();
            Assert.That(
                store.GetInstalled(),
                Is.Empty,
                "The package removal must finish before checking preferences."
            );
            var saved = UserSettingsManager.ReadContentSelection();
            Assert.That(
                saved.GetModLoadOrder(basis.ID, "1.0.0"),
                Is.EqualTo(
                    scenario == "missing-mod" ? new[] { "unavailable-mod" } : Array.Empty<string>()
                )
            );
            Assert.That(saved.ActivePackID, Is.EqualTo(pack.Definition.ID));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public async Task Install_DistributionRequirementFoundLater_ResumesOnlyAnUncanceledExactRecoveryAsync(
            bool cancel,
            bool catalogFails
        )
        {
            string root = Path.Combine(folder, "package-search", "Content");
            TestPackFixture.Install(root);
            ScriptedClient transport = new();
            ModPackageStore store = new(root, transport);
            CacheDuplicateRelease(store);
            var dependent = ThunderstoreClient
                .ParseCatalog(File.ReadAllText(store.Catalog.CachePath))
                .Single();
            dependent.Latest.dependencies = new[] { "Fixture-Needed-1.0.0" };
            string dependentArchive = GetCachedArchivePath(store, "Fixture-Duplicate", "1.0.0");
            using (var zip = ZipFile.Open(dependentArchive, ZipArchiveMode.Update))
            {
                zip.GetEntry("manifest.json").Delete();
                using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
                writer.Write(
                    "{\"name\":\"Duplicate\",\"version_number\":\"1.0.0\",\"dependencies\":[\"Fixture-Needed-1.0.0\"]}"
                );
            }
            dependent.Latest.file_size = new FileInfo(dependentArchive).Length;
            var needed = CacheNativePack(store, "Needed", "needed", "2.0.0");
            transport.Packages = new[] { dependent, needed };
            WriteCatalog(store, transport.Packages);
            var open = OpenCachedBrowse(root, store, cacheRelease: false);
            while (open.MoveNext())
                await Task.Yield();
            int before = transport.CatalogRequests;
            transport.FailCatalog = catalogFails;
            ClickInstall();
            await WaitForIdleAsync();
            Assert.That(transport.CatalogRequests - before, Is.EqualTo(1));
            ClickDialog("Find required package");
            view.ModManager.SelectPackage("Fixture-Needed");
            ManagerControl<Button>("installButton").onClick.Invoke();
            await WaitForIdleAsync();
            Assert.That(
                store.GetInstalled(),
                Is.Empty,
                "A different release must not satisfy the pending requirement."
            );
            ClickDialog("Find required package");
            if (cancel)
                controller.Cancel();
            var exact = CacheNativePack(store, "Needed", "needed", "1.0.0");
            needed.versions = new[] { needed.Latest, exact.Latest };
            transport.FailCatalog = false;
            transport.Packages = new[] { dependent, needed };
            ManagerControl<Button>("refreshButton").onClick.Invoke();
            await WaitForIdleAsync();
            view.ModManager.SelectPackage("Fixture-Needed");
            var releases = ManagerControl<TMP_Dropdown>("versions");
            releases.value = releases.options.FindIndex(option => option.text == "1.0.0");
            ManagerControl<Button>("installButton").onClick.Invoke();
            await WaitForIdleAsync();
            Assert.That(
                store.GetInstalled().Select(package => package.ReleaseID),
                cancel
                    ? Is.EquivalentTo(new[] { "Fixture-Needed-1.0.0" })
                    : Is.EquivalentTo(new[] { "Fixture-Needed-1.0.0", "Fixture-Duplicate-1.0.0" })
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Uninstall_SelectedPackRelease_UpdatesActiveAndRememberedSelectionsAsync(
            bool active
        )
        {
            string root = Path.Combine(folder, "default-removal", "Content");
            var pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            var older = await InstallSelectionFixtureAsync(
                store,
                pack.Definition,
                "1.0.0",
                gamePack: true
            );
            await InstallSelectionFixtureAsync(store, pack.Definition, "2.0.0", gamePack: true);
            var catalog = ContentDefinitionSerializer.Deserialize<ContentCatalogDefinition>(
                Path.Combine(root, "catalog.xml")
            );
            catalog.ActivePackID = "example";
            ContentDefinitionSerializer.Serialize(Path.Combine(root, "catalog.xml"), catalog);
            UserSettingsManager.UpdateContentSelection(
                root,
                "example",
                null,
                Array.Empty<InstalledModContent>(),
                true,
                "1.0.0"
            );
            if (!active)
                UserSettingsManager.UpdateContentSelection(
                    root,
                    pack.Definition.ID,
                    null,
                    Array.Empty<InstalledModContent>(),
                    true,
                    pack.Definition.Version
                );
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(older.PackageID);
            var releases = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            releases.value = releases.options.FindIndex(option => option.text == older.Version);

            ManagerControl<Button>("uninstallButton", includeInactive: true).onClick.Invoke();
            ClickDialog("Uninstall");
            await WaitForIdleAsync();

            var saved = UserSettingsManager.ReadContentSelection();
            Assert.That(saved.ActivePackID, Is.EqualTo(active ? "example" : pack.Definition.ID));
            Assert.That(
                saved.ActivePackVersion,
                Is.EqualTo(active ? "2.0.0" : pack.Definition.Version)
            );
            Assert.That(saved.GetPackVersion("example"), Is.EqualTo("2.0.0"));
            Assert.That(
                ContentPackLoader
                    .CreatePackResolver(root, "example", saved.GetPackVersion("example"))
                    .PackRootPath,
                Does.Not.Contain("retained")
            );
        }

        [Test]
        public async Task RecoverMissingPack_ReceiptChangesDuringSearch_UsesRefreshedPickerOrderAsync()
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            ClickInstall();
            await WaitForIdleAsync();
            AddNewerRelease(store);
            transport.FailCatalog = true;
            string root = Path.Combine(folder, "downloads", "Content");
            var registry = ContentInstallationRegistry.Read(root);
            var receipt = registry.Packages.Single();
            receipt.Version = "3.0.0";
            registry.Write(root);
            controller.OperationChanged += (_, _, busy) =>
            {
                if (!busy)
                {
                    receipt.Version = "1.0.0";
                    registry.Write(root);
                }
            };

            controller.RecoverMissingPack(MissingPair("1.0.0"));
            await WaitForIdleAsync();
            view.ModManager.PackRecovery.TryCancel();
            var picker = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            Assert.That(picker.options[0].text, Is.EqualTo("2.0.0"));
            picker.value = 0;

            Assert.That(picker.captionText.text, Is.EqualTo("2.0.0"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RecoverMissingPack_RecordedReleaseChangesAfterCatalogRead_FallsBackToSourceSelectionAsync(
            bool automatic
        )
        {
            var (store, _) = await OpenDownloadFixtureAsync();
            ClickInstall();
            await WaitForIdleAsync();
            string root = Path.Combine(folder, "downloads", "Content");
            bool changed = false;
            controller.OperationChanged += (_, _, busy) =>
            {
                if (busy || changed)
                    return;
                changed = true;
                var registry = ContentInstallationRegistry.Read(root);
                registry.Packages.Single().Version = "2.0.0";
                registry.Write(root);
            };

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "0.9.0", "Fixture"),
                automatic: automatic
            );
            await WaitForIdleAsync();

            var dialog = view.GetComponentsInChildren<ActionDialogView>(true)
                .Single(item => item.name == "Confirmation");
            Assert.That(
                dialog.GetComponentsInChildren<TMP_Text>().Select(item => item.text),
                Does.Contain("Find required pack")
            );
        }

        [TestCase(null)]
        [TestCase("")]
        public async Task Install_RememberedMissingModHasNoVersion_FillsItsVersionAfterRepairAsync(
            string version
        )
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            string archive = GetCachedArchivePath(store, "Fixture-Duplicate", "1.0.0");
            File.Delete(archive);
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                using (var manifest = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                    manifest.Write("{\"name\":\"Duplicate\",\"version_number\":\"1.0.0\"}");
                using var definition = new StreamWriter(zip.CreateEntry("pack.xml").Open());
                definition.Write(
                    "<ContentPackage Type=\"Mod\"><ID>missing</ID><DisplayName>Missing</DisplayName><Version>1.0.0</Version><BasePackID>editor-fixture</BasePackID><BasePackVersion>1.0.0</BasePackVersion></ContentPackage>"
                );
            }
            transport.Archive = File.ReadAllBytes(archive);
            transport.Packages.Single().Latest.file_size = transport.Archive.Length;
            File.Delete(archive);
            File.WriteAllText(
                store.Catalog.CachePath,
                "[" + UnityEngine.JsonUtility.ToJson(transport.Packages.Single()) + "]"
            );
            controller.Show(false, refresh: false);
            var selection = new UserContentSettings { ActivePackID = "editor-fixture" };
            selection.SetModLoadOrder(
                "editor-fixture",
                new[] { "missing" },
                version == null ? null : new[] { version }
            );
            File.WriteAllText(
                settingsPath,
                UnityEngine.JsonUtility.ToJson(new global::UserSettings { Content = selection })
            );

            ClickInstall();
            await WaitForIdleAsync();

            Assert.That(store.GetInstalled().Single().Content.Single().ID, Is.EqualTo("missing"));
            var saved = UserSettingsManager.ReadContentSelection();
            Assert.That(saved.GetModLoadOrder("editor-fixture"), Is.EqualTo(new[] { "missing" }));
            Assert.That(saved.GetModVersions("editor-fixture"), Is.EqualTo(new[] { "1.0.0" }));
        }

        [Test]
        public async Task RecoverMissingPack_QuickInstallRequested_OpensReleaseDetailsWithoutDownloadingAsync()
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "0.9.0", "Fixture")
            );
            await WaitForIdleAsync();
            ClickDialog("Find required pack");
            var card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry.ID == "Fixture-Duplicate");

            card.GetComponentsInChildren<Button>()
                .Single(button => button.name == "PrimaryAction")
                .onClick.Invoke();
            await WaitForIdleAsync();

            Assert.That(store.GetInstalled(), Is.Empty);
            Assert.That(transport.Downloads, Is.Empty);
            Assert.That(
                view.ModManager.GetComponentsInChildren<UnityEngine.Transform>(true)
                    .Single(item => item.name == "PackageDetailsOverlay")
                    .gameObject.activeSelf,
                Is.True
            );
        }

        [TestCase("null")]
        [TestCase("{broken")]
        public async Task RecoverMissingPack_UnreadableSettings_OffersSettingsCorrectionInsteadOfAnotherReleaseAsync(
            string invalid
        )
        {
            var (store, _) = await OpenDownloadFixtureAsync();
            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "0.9.0", "Fixture")
            );
            await WaitForIdleAsync();
            ClickDialog("Find required pack");
            string action = null;
            view.ModManager.FailureRequested += (_, label, _, _) => action = label;
            File.WriteAllText(settingsPath, invalid);

            ManagerControl<Button>("installButton", includeInactive: true).onClick.Invoke();
            await WaitForIdleAsync();

            Assert.That(action, Is.EqualTo("Open settings folder"));
            Assert.That(store.GetInstalled(), Is.Empty);
            Assert.That(File.ReadAllText(settingsPath), Is.EqualTo(invalid));
        }

        [Test]
        public async Task RecoverMissingPack_AdultListingHidden_LeavesTheFocusedBrowserConsistentAsync()
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            transport.Packages.Single().has_nsfw_content = true;
            File.WriteAllText(
                store.Catalog.CachePath,
                "[" + UnityEngine.JsonUtility.ToJson(transport.Packages.Single()) + "]"
            );
            controller.Show(false, refresh: false);

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "0.9.0", "Fixture")
            );
            await WaitForIdleAsync();
            ClickDialog("Find required pack");

            Assert.That(view.ModManager.Filters.Read().ShowNsfw, Is.False);
            Assert.That(
                view.ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                    .Where(card => card.gameObject.activeInHierarchy)
                    .Select(card => card.Entry.ID),
                Does.Not.Contain("Fixture-Duplicate")
            );
            Assert.That(
                view.ModManager.GetComponentsInChildren<UnityEngine.Transform>(true)
                    .Single(item => item.name == "PackageDetailsOverlay")
                    .gameObject.activeSelf,
                Is.False
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Show_DefaultPackRetained_ShowsTheSelectedRelease(bool managed)
        {
            string root = Path.Combine(folder, "retained-selection", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            string archive = managed
                ? Path.Combine(ContentInstallationRegistry.GetStateRoot(root), "retained", "old")
                : Path.Combine(ContentFileResolver.ResolveModsRootPath(root), ".versions", "old");
            Directory.CreateDirectory(Path.GetDirectoryName(archive));
            Directory.Move(pack.PackRootPath, archive);
            string newer = Path.Combine(root, "Packs", "newer");
            Directory.CreateDirectory(newer);
            var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                Path.Combine(archive, "pack.xml")
            );
            definition.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(Path.Combine(newer, "pack.xml"), definition);
            UserSettingsManager.UpdateContentSelection(
                root,
                pack.Definition.ID,
                null,
                Array.Empty<InstalledModContent>(),
                true,
                pack.Definition.Version
            );
            OpenSelectionLibrary(root, new ModPackageStore(root, new ThunderstoreClient()));
            view.ModManager.SelectPackage(pack.Definition.ID);

            var card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry.ID == pack.Definition.ID);
            var versions = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            Assert.That(card.Entry.Version, Is.EqualTo(pack.Definition.Version));
            Assert.That(card.Entry.IsActivePack, Is.True);
            Assert.That(versions.options[versions.value].text, Is.EqualTo(pack.Definition.Version));
        }

        [Test]
        public void Show_MultipleUnmanagedPackReleases_KeepsCardDetailsAndActivationConsistent()
        {
            string root = Path.Combine(folder, "native-releases", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            string newer = Path.Combine(root, "Packs", "newer");
            Directory.CreateDirectory(newer);
            var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                Path.Combine(pack.FileResolver.PackRootPath, "pack.xml")
            );
            definition.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(Path.Combine(newer, "pack.xml"), definition);
            OpenSelectionLibrary(root, new ModPackageStore(root, new ThunderstoreClient()));
            view.ModManager.SelectPackage(definition.ID);
            var card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry.ID == definition.ID);
            var versions = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);

            Assert.That(card.Entry.Version, Is.EqualTo("2.0.0"));
            Assert.That(versions.options[versions.value].text, Does.Contain("2.0.0"));
            versions.value = 1;
            ManagerControl<Button>("activateButton", includeInactive: true).onClick.Invoke();

            Assert.That(
                UserSettingsManager.ReadContentSelection().ActivePackVersion,
                Is.EqualTo("1.0.0")
            );
            card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry.ID == definition.ID);
            Assert.That(card.Entry.Version, Is.EqualTo("1.0.0"));
            Assert.That(card.Entry.IsActivePack, Is.True);
            versions.value = 0;
            Assert.That(
                ManagerControl<Button>("activateButton", includeInactive: true).interactable,
                Is.True
            );
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        public async Task Show_OlderManagedReleaseIsActive_OpensThatReleaseAsync(
            bool gamePack,
            bool remembered
        )
        {
            string root = Path.Combine(folder, "active-release", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            var older = await InstallSelectionFixtureAsync(
                store,
                pack.Definition,
                "1.0.0",
                gamePack
            );
            await InstallSelectionFixtureAsync(store, pack.Definition, "2.0.0", gamePack);
            if (remembered)
                UserSettingsManager.UpdateContentSelection(
                    root,
                    gamePack ? "example" : pack.Definition.ID,
                    null,
                    gamePack ? Array.Empty<InstalledModContent>() : older.Content,
                    true,
                    "1.0.0"
                );
            else
                File.WriteAllText(settingsPath, "{\"Content\":{\"ActivePackID\":\"example\"}}");
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(older.PackageID);

            var card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry.ID == older.PackageID);
            var versions = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            Assert.That(card.Entry.Version, Is.EqualTo(remembered ? "1.0.0" : "2.0.0"));
            Assert.That(card.Entry.IsActivePack, Is.EqualTo(gamePack));
            Assert.That(
                versions.options[versions.value].text,
                Does.Contain(remembered ? "1.0.0" : "2.0.0")
            );
        }

        [TestCase("1.0.0", true)]
        [TestCase("2.0.0", false)]
        public async Task Show_DefaultPackWithoutSavedVersion_OnlyAllowsChangingRelease(
            string version,
            bool canActivate
        )
        {
            string root = Path.Combine(folder, "default-release", "Content");
            var pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            var first = await InstallSelectionFixtureAsync(
                store,
                pack.Definition,
                "1.0.0",
                gamePack: true
            );
            await InstallSelectionFixtureAsync(store, pack.Definition, "2.0.0", gamePack: true);
            File.WriteAllText(settingsPath, "{\"Content\":{\"ActivePackID\":\"example\"}}");
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(first.PackageID);
            var versions = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);

            versions.value = versions.options.FindIndex(option => option.text.Contains(version));

            var action = ManagerControl<Button>("activateButton", includeInactive: true);
            Assert.That(action.interactable, Is.EqualTo(canActivate));
        }

        [Test]
        public async Task Show_AddOnUpdatedToGamePack_GroupsActiveReleaseWithAddOns()
        {
            string root = Path.Combine(folder, "changed-type", "Content");
            var pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            var mod = await InstallSelectionFixtureAsync(store, pack.Definition, "1.0.0");
            await InstallSelectionFixtureAsync(store, pack.Definition, "2.0.0", gamePack: true);
            UserSettingsManager.UpdateContentSelection(
                root,
                pack.Definition.ID,
                null,
                mod.Content,
                true,
                pack.Definition.Version
            );

            OpenSelectionLibrary(root, store);

            var cards = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .OrderBy(card => card.Index);
            Assert.That(
                cards.Select(card => card.Entry.IsGamePack),
                Is.EqualTo(new[] { false, true })
            );
        }

        [Test]
        public async Task Activate_DevelopmentVersionChanges_StartupUsesEditedProject()
        {
            var (root, pack, store, release, projectRoot) = await CreateDevelopmentCopyAsync();
            var project = store.GetLibrary().Single(item => item.IsDevelopment);
            await UserSettingsManager.UpdateModSelectionAsync(
                root,
                project.Content,
                project.Content,
                true,
                CancellationToken.None
            );
            using var edited = ContentPackEditorStorage.OpenFolder(root, projectRoot);
            edited.SetReleaseVersion("1.0.1");
            ContentPackEditorStorage.Save(edited);

            var prefs = UserSettingsManager.ReadContentSelection();
            var loaded = ContentPackLoader.OpenActive(
                root,
                prefs.ActivePackID,
                prefs.ActiveScenarioID,
                prefs.DisabledModIDs,
                prefs.GetModLoadOrder,
                message => Assert.Fail(message),
                prefs.GetModVersions,
                prefs.GetPackVersion,
                prefs.GetModProjectFolders
            );
            var active = loaded.FileResolver.Mods.Single();
            Assert.That((active.ProjectFolder, active.Version), Is.EqualTo(("example", "1.0.1")));
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        public async Task Uninstall_DevelopmentModRequiresOneCopy_ProtectsOnlySelectedReleaseAsync(
            bool useInstalled,
            bool missingSibling
        )
        {
            var (root, _, store, release, _) = await CreateDevelopmentCopyAsync();
            await EnableDependentProjectAsync(
                root,
                store,
                useInstalled ? release : store.GetLibrary().Single(item => item.IsDevelopment)
            );
            if (missingSibling)
            {
                var selection = UserSettingsManager.ReadContentSelection();
                var order = selection.ModLoadOrders.Single(item => item.ModIDs.Contains("child"));
                selection.SetModLoadOrder(
                    order.PackID,
                    order.ModIDs.Append("missing"),
                    order.ModVersions.Append("1.0.0"),
                    order.PackVersion,
                    modProjectFolders: order.ModProjectFolders.Append("")
                );
                File.WriteAllText(
                    settingsPath,
                    UnityEngine.JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                );
            }
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(release.PackageID);
            var versions = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            versions.value = versions.options.FindIndex(opt => opt.text == "1.0.0 (Installed)");
            var uninstall = ManagerControl<Button>("uninstallButton", includeInactive: true);
            Assert.That(uninstall.interactable && uninstall.gameObject.activeSelf, Is.True);
            uninstall.onClick.Invoke();
            ClickDialog("Uninstall");
            await WaitForIdleAsync();

            Assert.That(
                store.GetInstalled().Any(item => item.ReleaseID == release.ReleaseID),
                Is.EqualTo(useInstalled)
            );
        }

        [Test]
        public async Task RefreshAfterRemoval_InstalledCopyRemoved_LeavesWorkingCopyEnabled()
        {
            var (root, pack, store, release, _) = await CreateDevelopmentCopyAsync();
            var project = store.GetLibrary().Single(item => item.IsDevelopment);
            await UserSettingsManager.UpdateModSelectionAsync(
                root,
                project.Content,
                project.Content,
                true,
                CancellationToken.None
            );
            OpenSelectionLibrary(root, store);
            store.Uninstall(release, Array.Empty<string>());
            controller.RefreshAfterRemoval(release.Content);
            var active = UserSettingsManager.ReadModLoadOrder(
                root,
                pack.Definition.ID,
                pack.Definition.Version
            );
            Assert.That(active.Single().ProjectFolder, Is.EqualTo("example"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Activate_DevelopmentCopyNeedsRepair_OnlyEnablesOriginalProjectAsync(
            bool removeProject
        )
        {
            var (pack, projectRoot, activate) = await SelectProjectForRepairAsync();
            string error = null;
            view.ModManager.FailureRequested += (message, _, _, _) => error = message;
            activate.onClick.Invoke();
            await WaitForIdleAsync();

            if (removeProject)
                Directory.Delete(projectRoot, true);
            ClickDialog("Import from file");
            await WaitForIdleAsync();

            Assert.That(error, Is.Null, error);
            var saved = UserSettingsManager.ReadContentSelection();
            Assert.That(
                saved.GetModLoadOrder(pack.Definition.ID, pack.Definition.Version),
                Does.Not.Contain("example")
            );
            Assert.That(
                saved.GetModProjectFolders("needed", "1.0.0"),
                removeProject ? Is.Empty : Is.EqualTo(new[] { "example" })
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Activate_LibraryClosedDuringValidation_DoesNotReopenRepairDialogAsync(
            bool useProjects
        )
        {
            var (_, _, activate) = await SelectProjectForRepairAsync();
            activate.onClick.Invoke();
            Assert.That(controller.IsBusy, Is.True);
            view.TryCancel();
            if (useProjects)
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "Projects")
                    .onClick.Invoke();
            else
                view.TryCancel();
            Assert.That(view.ModManager.IsOpen, Is.False);
            await WaitForIdleAsync();

            Assert.That(
                view.GetComponentsInChildren<ActionDialogView>()
                    .Any(item => item.name == "Confirmation"),
                Is.False
            );
        }

        [Test]
        public async Task Show_DisabledMod_UsesTheMutedStatusColor()
        {
            var (root, _, store, release, _) = await CreateDevelopmentCopyAsync();
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(release.PackageID);

            var status = ManagerControl<TMP_Text>("PackageState");
            var mode =
                status.GetComponentInParent<ContentEditorAppearance>()?.Mode
                ?? ContentEditorColorMode.Dark;
            Assert.That(status.text, Is.EqualTo("Disabled"));
            Assert.That(
                status.color,
                Is.EqualTo(ContentEditorAppearance.ColorFor(mode, ContentEditorColorRole.Muted))
            );
        }

        [Test]
        public async Task Show_MissingGamePackRestored_ReturnsEmphasisFromRepairToEnable()
        {
            string root = Path.Combine(folder, "repair", "Content");
            var pack = TestPackFixture.Install(root);
            var store = new ModPackageStore(root, new ThunderstoreClient());
            var release = await InstallSelectionFixtureAsync(store, pack.Definition, "1.0.0");
            string path = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(root),
                release.Content.Single().Folder,
                "pack.xml"
            );
            var manifest = XElement.Load(path);
            manifest.Element("BasePackID").Value = "missing";
            manifest.Save(path);
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(release.PackageID);

            var repair = ManagerControl<Button>("installButton");
            var enable = ManagerControl<Button>("activateButton");
            var mode =
                enable.GetComponentInParent<ContentEditorAppearance>()?.Mode
                ?? ContentEditorColorMode.Dark;
            var accent = ContentEditorAppearance.ColorFor(mode, ContentEditorColorRole.Accent);
            var secondary = ContentEditorAppearance.ColorFor(mode, ContentEditorColorRole.Button);
            Assert.That(repair.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Repair"));
            Assert.That(repair.interactable, Is.True);
            Assert.That(repair.targetGraphic.color, Is.EqualTo(accent));
            Assert.That(enable.interactable, Is.False);
            Assert.That(enable.targetGraphic.color, Is.EqualTo(secondary));

            manifest.Element("BasePackID").Value = pack.Definition.ID;
            manifest.Save(path);
            controller.Show(true, refresh: false);
            view.ModManager.SelectPackage(release.PackageID);

            Assert.That(enable.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Enable mod"));
            Assert.That(enable.interactable, Is.True);
            Assert.That(enable.targetGraphic.color, Is.EqualTo(accent));
        }

        [Test]
        public async Task Show_InstalledCopyWithoutDescription_HidesTheDescriptionArea()
        {
            var (root, _, store, release, _) = await CreateDevelopmentCopyAsync();
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(release.PackageID);

            var details = ManagerControl<ScrollAreaLayout>("PackageDetails", includeInactive: true);
            Assert.That(details.gameObject.activeSelf, Is.False);
        }

        [Test]
        public async Task Show_TwoProjectsAtTheSameVersion_ShowsBothFolderNamesInFull()
        {
            var (root, _, store, release, projectRoot) = await CreateDevelopmentCopyAsync();
            string second = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(root),
                "example-balanced"
            );
            Directory.CreateDirectory(second);
            File.Copy(Path.Combine(projectRoot, "pack.xml"), Path.Combine(second, "pack.xml"));
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(release.PackageID);
            var picker = ManagerControl<TMP_Dropdown>("versions");
            UnityEngine.Canvas.ForceUpdateCanvases();

            Assert.That(
                picker.options.Select(option => option.text),
                Is.EqualTo(
                    new[]
                    {
                        "1.0.0 (Installed)",
                        "example · Project 1.0.0",
                        "example-balanced · Project 1.0.0",
                    }
                )
            );
            foreach (var choice in picker.options)
                Assert.That(
                    picker.captionText.GetPreferredValues(choice.text).x,
                    Is.LessThanOrEqualTo(picker.captionText.rectTransform.rect.width)
                );
        }

        [Test]
        public async Task Activate_SameReleaseAndProject_SwitchesCopiesOnOneCard()
        {
            var (root, pack, store, release, _) = await CreateDevelopmentCopyAsync();
            OpenSelectionLibrary(root, store);

            view.ModManager.SelectPackage(release.PackageID);
            var versions = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            var activate = ManagerControl<Button>("activateButton", includeInactive: true);
            foreach (bool useProject in new[] { true, false })
            {
                string label = useProject ? "example · Project 1.0.0" : "1.0.0 (Installed)";
                versions.value = versions.options.FindIndex(option => option.text == label);
                var uninstall = ManagerControl<Button>("uninstallButton", includeInactive: true);
                Assert.That(uninstall.gameObject.activeSelf, Is.EqualTo(!useProject));
                Assert.That(versions.captionText.text, Is.EqualTo(label));
                Assert.That(
                    activate.GetComponentInChildren<TMP_Text>().text,
                    Is.EqualTo(useProject ? "Use project" : "Use installed copy")
                );
                Assert.That(activate.interactable, Is.True);
                activate.onClick.Invoke();
                await WaitForIdleAsync();

                var selected = UserSettingsManager.ReadModLoadOrder(
                    root,
                    pack.Definition.ID,
                    pack.Definition.Version
                );
                var card = view
                    .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                    .Single(item => item.Entry.ID == release.PackageID);
                Assert.That(
                    card.Entry.Name,
                    Is.EqualTo(useProject ? "Example (Project)" : "Example")
                );
                Assert.That(selected.Single().DisplayName, Is.EqualTo(card.Entry.Name));
            }
        }

        [Test]
        public async Task Show_BrowsingInstalledMod_DisplaysSavedEnablementOnTheCardAsync()
        {
            string root = Path.Combine(folder, "card-enablement", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            var older = await InstallSelectionFixtureAsync(store, pack.Definition, "1.0.0");
            await InstallSelectionFixtureAsync(store, pack.Definition, "2.0.0");
            UserSettingsManager.UpdateContentSelection(
                root,
                pack.Definition.ID,
                null,
                older.Content,
                true,
                pack.Definition.Version
            );
            OpenSelectionLibrary(root, store);

            controller.Show(false, refresh: false);

            ContentEditorModCardView card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry.ID == older.PackageID);
            Assert.That(
                card.GetComponentsInChildren<TMP_Text>().Single(text => text.name == "Author").text,
                Does.StartWith("Enabled")
            );

            UserSettingsManager.UpdateContentSelection(root, null, null, older.Content, false);
            controller.Show(false, refresh: false);

            card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry.ID == older.PackageID);
            Assert.That(
                card.GetComponentsInChildren<TMP_Text>().Single(text => text.name == "Author").text,
                Does.StartWith("Disabled")
            );
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public async Task Cleanup_LibraryPreview_RemovesCacheOnlyAfterConfirmationAsync(
            bool approve,
            bool switchTabs
        )
        {
            string root = Path.Combine(folder, "cleanup", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            InstalledModPackage receipt = await InstallSelectionFixtureAsync(
                store,
                pack.Definition,
                "1.0.0"
            );
            string archive = Directory
                .GetFiles(
                    Path.Combine(ContentInstallationRegistry.GetStateRoot(root), "archives"),
                    "*.zip"
                )
                .Single();
            OpenSelectionLibrary(root, store);
            Button cleanup = ManagerControl<Button>("cleanupButton");

            cleanup.onClick.Invoke();
            if (switchTabs)
                controller.Show(false, refresh: false);
            await WaitForIdleAsync();

            Assert.That(File.Exists(archive), Is.True);
            ActionDialogView prompt = view.GetComponentsInChildren<ActionDialogView>()
                .Single(dialog => dialog.name == "Confirmation");
            Assert.That(
                prompt
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label =>
                        label.text.Contains("Free up ") && label.text.Contains("1 cached ZIP")
                    ),
                Is.True
            );
            ClickDialog(approve ? "Clean up" : "Cancel");
            if (switchTabs)
                controller.Show(true, refresh: false);
            await WaitForIdleAsync();

            Assert.That(File.Exists(archive), Is.EqualTo(!approve));
            Assert.That(store.GetInstalled().Single().ReleaseID, Is.EqualTo(receipt.ReleaseID));
            Assert.That(store.GetCompatibilityIssue(receipt), Is.Null.Or.Empty);
            Assert.That(cleanup.interactable, Is.True);
            if (approve)
                Assert.That(
                    ManagerControl<TMP_Text>("ManagerStatus").text,
                    Does.StartWith("Freed ")
                );
        }

        [Test]
        public async Task Cleanup_ArchiveChangedBeforeConfirmation_ReportsSkippedDownloadAsync()
        {
            string archive = StartCleanupPreview();
            await WaitForIdleAsync();
            File.AppendAllText(archive, "new download");

            ClickDialog("Clean up");
            await WaitForIdleAsync();

            Assert.That(File.Exists(archive), Is.True);
            Assert.That(
                ManagerControl<TMP_Text>("ManagerStatus").text,
                Does.StartWith("Freed 0 B").And.Contain("Some files changed")
            );
        }

        [Test]
        public async Task Cleanup_PreviewCanceled_DoesNotOfferDeletionAsync()
        {
            string archive = StartCleanupPreview();
            controller.Cancel();
            await WaitForIdleAsync();

            Assert.That(File.Exists(archive), Is.True);
            Assert.That(
                view.GetComponentsInChildren<ActionDialogView>()
                    .Any(dialog => dialog.name == "Confirmation"),
                Is.False
            );
            Assert.That(ManagerControl<TMP_Text>("ManagerStatus").text, Does.Contain("canceled"));
        }

        [Test]
        public async Task Cleanup_EmptyLibrary_ShowsStatusWithoutPromptAsync()
        {
            string root = Path.Combine(folder, "empty-cleanup", "Content");
            TestPackFixture.Install(root);
            OpenSelectionLibrary(root, new ModPackageStore(root, new ThunderstoreClient()));
            Button cleanup = ManagerControl<Button>("cleanupButton");

            cleanup.onClick.Invoke();
            await WaitForIdleAsync();

            Assert.That(
                view.GetComponentsInChildren<ActionDialogView>()
                    .Any(dialog => dialog.name == "Confirmation"),
                Is.False
            );
            Assert.That(
                ManagerControl<TMP_Text>("ManagerStatus").text,
                Does.Contain("No cached ZIPs")
            );
            controller.Show(false, refresh: false);
            Assert.That(cleanup.gameObject.activeSelf, Is.False);
        }

        [TestCase("1.0.0", "2.0.0")]
        [TestCase("2.0.0", "1.0.0")]
        public async Task Uninstall_UnusedModRelease_PreservesTheAppliedReleaseAsync(
            string applied,
            string removed
        )
        {
            string root = Path.Combine(folder, "unused-release", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            var older = await InstallSelectionFixtureAsync(store, pack.Definition, "1.0.0");
            var newer = await InstallSelectionFixtureAsync(store, pack.Definition, "2.0.0");
            var chosen = applied == "1.0.0" ? older : newer;
            UserSettingsManager.UpdateContentSelection(
                root,
                pack.Definition.ID,
                pack.Scenario.ID,
                chosen.Content,
                true,
                pack.Definition.Version
            );
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(chosen.PackageID);
            ManagerControl<TMP_Dropdown>("versions", includeInactive: true).value =
                removed == "2.0.0" ? 0 : 1;
            ManagerControl<Button>("uninstallButton", includeInactive: true).onClick.Invoke();
            ClickDialog("Uninstall");
            await WaitForIdleAsync();

            var preferences = UserSettingsManager.ReadContentSelection();
            Assert.That(
                preferences.GetModLoadOrder(pack.Definition.ID),
                Is.EqualTo(new[] { "example" })
            );
            Assert.That(
                preferences.GetModVersions(pack.Definition.ID),
                Is.EqualTo(new[] { applied })
            );
            Assert.That(preferences.DisabledModIDs, Does.Not.Contain("example"));
        }

        [TestCase("1.0.0", "1.0.0", "1.0.0")]
        [TestCase("1.0.0", "2.0.0", "1.0.0")]
        [TestCase("2.0.0", "1.0.0", "1.0.0")]
        [TestCase("2.0.0", "2.0.0", "1.0.0")]
        [TestCase("1.0.0", "1.0.0", null)]
        [TestCase("1.0.0", "2.0.0", null)]
        [TestCase("2.0.0", "1.0.0", null)]
        [TestCase("2.0.0", "2.0.0", null)]
        [TestCase("1.0.0", "1.0.0", "")]
        [TestCase("1.0.0", "2.0.0", "")]
        [TestCase("2.0.0", "1.0.0", "")]
        [TestCase("2.0.0", "2.0.0", "")]
        public async Task Uninstall_AddOnForEitherBaseRelease_ClearsOnlyItsOwnSavedMembershipAsync(
            string selectedVersion,
            string removedVersion,
            string rememberedVersion
        )
        {
            string root = Path.Combine(folder, "different-base-release", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            string newerRoot = Path.Combine(root, "Packs", "newer");
            foreach (
                string file in Directory.EnumerateFiles(
                    pack.FileResolver.PackRootPath,
                    "*",
                    SearchOption.AllDirectories
                )
            )
            {
                string target = Path.Combine(
                    newerRoot,
                    Path.GetRelativePath(pack.FileResolver.PackRootPath, file)
                );
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
            string path = Path.Combine(newerRoot, "pack.xml");
            var newerPack = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(path);
            newerPack.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(path, newerPack);
            var store = new ModPackageStore(root, new ThunderstoreClient());
            var older = await InstallSelectionFixtureAsync(store, pack.Definition, "1.0.0");
            var newer = await InstallSelectionFixtureAsync(
                store,
                newerPack,
                "2.0.0",
                native: "1.0.0"
            );
            UserSettingsManager.UpdateContentSelection(
                root,
                pack.Definition.ID,
                pack.Scenario.ID,
                older.Content,
                true,
                "1.0.0"
            );
            UserSettingsManager.UpdateContentSelection(
                root,
                pack.Definition.ID,
                pack.Scenario.ID,
                newer.Content,
                true,
                "2.0.0"
            );
            UserSettingsManager.UpdateContentSelection(
                root,
                pack.Definition.ID,
                pack.Scenario.ID,
                Array.Empty<InstalledModContent>(),
                true,
                selectedVersion
            );
            var preferences = UserSettingsManager.ReadContentSelection();
            foreach (string release in new[] { "1.0.0", "2.0.0" })
                preferences.SetModLoadOrder(
                    pack.Definition.ID,
                    new[] { "example" },
                    new[] { rememberedVersion },
                    release
                );
            File.WriteAllText(
                settingsPath,
                UnityEngine.JsonUtility.ToJson(new UserSettingsModel { Content = preferences })
            );
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(older.PackageID);
            ManagerControl<TMP_Dropdown>("versions", includeInactive: true).value =
                removedVersion == "1.0.0" ? 1 : 0;
            ManagerControl<Button>("uninstallButton", includeInactive: true).onClick.Invoke();
            ClickDialog("Uninstall");
            await WaitForIdleAsync();

            var saved = UserSettingsManager.ReadContentSelection();
            string keptVersion = removedVersion == "1.0.0" ? "2.0.0" : "1.0.0";
            Assert.That(saved.ActivePackVersion, Is.EqualTo(selectedVersion));
            Assert.That(saved.GetModLoadOrder(pack.Definition.ID, removedVersion), Is.Empty);
            Assert.That(saved.GetModVersions(pack.Definition.ID, removedVersion), Is.Empty);
            Assert.That(
                saved.GetModLoadOrder(pack.Definition.ID, keptVersion),
                Is.EqualTo(new[] { "example" })
            );
            Assert.That(
                saved.GetDisabledModsForPack(pack.Definition.ID, keptVersion, new[] { "example" }),
                Is.Empty
            );
            Assert.That(
                store.GetInstalled().Single().Content.Single().BasePackVersion,
                Is.EqualTo(keptVersion)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Uninstall_SharedNativeRelease_PreservesAppliedContentAsync(bool gamePack)
        {
            string root = Path.Combine(folder, "shared-release", "Content");
            ContentPack pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            var older = await InstallSelectionFixtureAsync(
                store,
                pack.Definition,
                "1.0.0",
                gamePack
            );
            var newer = await InstallSelectionFixtureAsync(
                store,
                pack.Definition,
                "2.0.0",
                gamePack,
                native: "1.0.0"
            );
            Assert.That(older.Content.Single().Folder, Is.EqualTo(newer.Content.Single().Folder));
            UserSettingsManager.UpdateContentSelection(
                root,
                gamePack ? "example" : pack.Definition.ID,
                gamePack ? string.Empty : pack.Scenario.ID,
                gamePack ? Array.Empty<InstalledModContent>() : older.Content,
                true,
                pack.Definition.Version
            );
            OpenSelectionLibrary(root, store);
            view.ModManager.SelectPackage(older.PackageID);
            ManagerControl<Button>("uninstallButton", includeInactive: true).onClick.Invoke();
            ClickDialog("Uninstall");
            await WaitForIdleAsync();

            var preferences = UserSettingsManager.ReadContentSelection();
            Assert.That(
                preferences.ActivePackID,
                Is.EqualTo(gamePack ? "example" : pack.Definition.ID)
            );
            Assert.That(preferences.ActivePackVersion, Is.EqualTo("1.0.0"));
            if (!gamePack)
                Assert.That(
                    preferences.GetModVersions(pack.Definition.ID),
                    Is.EqualTo(new[] { "1.0.0" })
                );
            Assert.That(
                store.GetInstalled().Single().Content.Single().Folder,
                Is.EqualTo(older.Content.Single().Folder)
            );
        }

        [TestCase("download")]
        [TestCase("permissions")]
        [TestCase("archive")]
        public async Task Install_FailedTransport_OffersWorkingRetryAndKeepsExistingFilesAsync(
            string failure
        )
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            transport.Failure = failure;
            transport.FailuresRemaining = 1;
            string retained = Path.Combine(folder, "downloads", "Content", "retained.txt");
            File.WriteAllText(retained, "Existing content");

            ClickInstall();
            await WaitForIdleAsync();

            Assert.That(store.GetInstalled(), Is.Empty);
            Assert.That(File.ReadAllText(retained), Is.EqualTo("Existing content"));
            Assert.That(DialogButton("Retry operation").interactable, Is.True);
            ClickDialog("Retry operation");
            await WaitForIdleAsync();

            Assert.That(
                store.GetInstalled().Single().ReleaseID,
                Is.EqualTo("Fixture-Duplicate-1.0.0")
            );
            Assert.That(transport.Downloads, Is.EqualTo(new[] { "1.0.0", "1.0.0" }));
            Assert.That(File.ReadAllText(retained), Is.EqualTo("Existing content"));
        }

        [TestCase("1.0.0", true)]
        [TestCase("1.0.1", true)]
        [TestCase("1.0.0", false)]
        public async Task Show_NewerReleaseAddedDuringRefresh_KeepsSelectedDevelopmentCopyAsync(
            string version,
            bool alreadyInstalled
        )
        {
            var (root, pack, original, release, projectRoot) = await CreateDevelopmentCopyAsync();
            if (!alreadyInstalled)
                original.Uninstall(release, Array.Empty<string>());
            var project = original.GetLibrary().Single(item => item.IsDevelopment);
            var client = new ScriptedClient
            {
                Packages = Array.Empty<ThunderstorePackage>(),
                WaitForCatalog = new TaskCompletionSource<bool>(),
            };
            var store = new ModPackageStore(root, client);
            OpenSelectionLibrary(root, store);
            controller.Show();
            view.ModManager.SelectPackage(project.LibraryID);
            var picker = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            picker.value = picker.options.FindIndex(option =>
                option.text == "example · Project 1.0.0"
            );
            Assert.That(picker.captionText.text, Is.EqualTo("example · Project 1.0.0"));

            using var edited = ContentPackEditorStorage.OpenFolder(root, projectRoot);
            edited.SetReleaseVersion(version);
            ContentPackEditorStorage.Save(edited);
            await InstallSelectionFixtureAsync(store, pack.Definition, "2.0.0");
            client.WaitForCatalog.SetResult(true);
            await WaitForIdleAsync();

            Assert.That(picker.options.First().text, Is.EqualTo("2.0.0 (Installed)"));
            Assert.That(picker.captionText.text, Is.EqualTo($"example · Project {version}"));
        }

        [Test]
        public async Task Show_ReleaseSelectedDuringRefresh_PreservesLatestChoice()
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            var listing = AddNewerRelease(store);
            view.ModManager.SelectPackage(listing.full_name);
            transport.WaitForCatalog = new TaskCompletionSource<bool>();
            controller.Show(false);
            var picker = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            Assert.That(picker.interactable, Is.True);
            picker.value = 1;
            Assert.That(picker.captionText.text, Is.EqualTo("1.0.0"));

            transport.WaitForCatalog.SetResult(true);
            await WaitForIdleAsync();

            Assert.That(picker.captionText.text, Is.EqualTo("1.0.0"));
        }

        [Test]
        public async Task Install_RetryAfterChangingRelease_InstallsTheOriginallyRequestedReleaseAsync()
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            WriteCatalog(store, AddNewerRelease(store));
            controller.Show(false, refresh: false);
            transport.FailuresRemaining = 1;
            view.ModManager.SelectPackage("Fixture-Duplicate");
            TMP_Dropdown releases = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            releases.value = 1;
            ManagerControl<Button>("installButton", includeInactive: true).onClick.Invoke();
            await WaitForIdleAsync();
            releases.value = 0;

            ClickDialog("Retry operation");
            await WaitForIdleAsync();

            Assert.That(transport.Downloads.Distinct(), Is.EqualTo(new[] { "1.0.0" }));
            Assert.That(store.GetInstalled().Single().Version, Is.EqualTo("1.0.0"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Install_CanceledOrDisposedDuringDownload_DoesNotResumeOriginalActionAsync(
            bool dispose
        )
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            transport.WaitForRelease = new TaskCompletionSource<bool>();
            bool resumed = false;
            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "1.0.0", "Fixture"),
                () => resumed = true
            );
            await WaitForIdleAsync();
            ChooseRecoveryRelease("1.0.0");
            Assert.That(controller.IsBusy, Is.True);

            if (dispose)
                controller.Dispose();
            else
                controller.Cancel();
            transport.WaitForRelease.SetResult(true);
            await WaitForIdleAsync();

            Assert.That(resumed, Is.False);
            Assert.That(store.GetInstalled(), Is.Empty);
        }

        [Test]
        public async Task Install_ProjectsOpenedDuringDownload_ResumesOriginalActionAsync()
        {
            var (_, transport) = await OpenDownloadFixtureAsync();
            transport.WaitForRelease = new TaskCompletionSource<bool>();
            bool resumed = false;
            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "1.0.0", "Fixture"),
                () => resumed = true
            );
            await WaitForIdleAsync();
            ChooseRecoveryRelease("1.0.0");
            Assert.That(controller.IsBusy, Is.True);

            view.ShowProjects();
            transport.WaitForRelease.SetResult(true);
            await WaitForIdleAsync();

            Assert.That(resumed, Is.True);
        }

        [Test]
        public async Task Install_DownloadFailsAfterCancellation_DoesNotOfferRetryAsync()
        {
            var (_, transport) = await OpenDownloadFixtureAsync();
            transport.WaitForRelease = new TaskCompletionSource<bool>();
            string action = null;
            view.ModManager.FailureRequested += (_, label, _, _) => action = label;
            ClickInstall();

            controller.Cancel();
            transport.WaitForRelease.SetException(new IOException("Connection closed."));
            await WaitForIdleAsync();

            Assert.That(action, Is.Null);
        }

        [Test]
        public async Task Install_RepeatedClickWhileDownloading_StartsOnlyOneDownloadAsync()
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            transport.WaitForRelease = new TaskCompletionSource<bool>();
            ClickInstall();
            ClickInstall();
            transport.WaitForRelease.SetResult(true);
            await WaitForIdleAsync();

            Assert.That(transport.Downloads, Has.Count.EqualTo(1));
            Assert.That(store.GetInstalled().Count, Is.EqualTo(1));
        }

        [Test]
        public async Task RecoverMissingPack_FailedInstallDismissed_DoesNotResumeLaterUnrelatedInstallAsync()
        {
            var (_, transport) = await OpenDownloadFixtureAsync();
            transport.Failure = "archive";
            transport.FailuresRemaining = 1;
            bool resumed = false;
            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "1.0.0", "Fixture"),
                () => resumed = true
            );
            await WaitForIdleAsync();
            ChooseRecoveryRelease("1.0.0");
            await WaitForIdleAsync();
            ClickDialog("Cancel");

            ClickInstall();
            await WaitForIdleAsync();

            Assert.That(resumed, Is.False);
        }

        [Test]
        public async Task RecoverMissingPack_CatalogFinishesAfterCancellation_DoesNotOpenRecoveryPromptAsync()
        {
            var (_, transport) = await OpenDownloadFixtureAsync();
            transport.WaitForCatalog = new TaskCompletionSource<bool>();
            controller.RecoverMissingPack(
                new ContentPackNotFoundException("unknown-native-pack", "1.0.0", "Fixture")
            );
            Assert.That(controller.IsBusy, Is.True);
            controller.Cancel();
            transport.WaitForCatalog.SetResult(true);
            await WaitForIdleAsync();

            Assert.That(
                view.GetComponentsInChildren<ActionDialogView>()
                    .Any(dialog => dialog.name == "Confirmation"),
                Is.False
            );
        }

        [Test]
        public async Task Install_ProjectUsesExistingRelease_ClosesThroughGuardBeforeRetryingAsync()
        {
            var (store, _) = await OpenDownloadFixtureAsync();
            ClickInstall();
            await WaitForIdleAsync();
            bool protectedContent = true;
            bool closeRequested = false;
            controller.Dispose();
            string root = Path.Combine(folder, "downloads", "Content");
            controller = new ContentEditorModManagerController(
                view.ModManager,
                root,
                () => protectedContent ? new[] { "duplicate" } : Array.Empty<string>(),
                view.ShowPackageAction,
                () => { },
                store,
                view.ShowMissingPack,
                releaseProject: continued =>
                {
                    closeRequested = true;
                    protectedContent = false;
                    continued();
                }
            );
            controller.Show(false, refresh: false);
            view.ModManager.SelectPackage("Fixture-Duplicate");
            ManagerControl<Button>("installButton", includeInactive: true).onClick.Invoke();
            await WaitForIdleAsync();
            Assert.That(closeRequested, Is.False);

            ClickDialog("Close project and retry");
            await WaitForIdleAsync();

            Assert.That(closeRequested, Is.True);
            Assert.That(store.GetInstalled().Single().Version, Is.EqualTo("1.0.0"));
            Assert.That(
                view.GetComponentsInChildren<ActionDialogView>()
                    .Any(dialog => dialog.name == "Confirmation"),
                Is.False
            );
        }

        [TestCase("duplicate", false, true)]
        [TestCase("other", false, false)]
        [TestCase("duplicate", true, false)]
        public async Task Import_PickerFailsThenRetries_VerifiesOriginalNativeRequirementAsync(
            string id,
            bool cancel,
            bool expectedResume
        )
        {
            var (store, transport) = await OpenDownloadFixtureAsync();
            controller.Dispose();
            string archive = Path.Combine(folder, "chosen.zip");
            File.WriteAllBytes(archive, transport.Archive);
            TaskCompletionSource<string> selection = new();
            int requests = 0;
            controller = new ContentEditorModManagerController(
                view.ModManager,
                Path.Combine(folder, "downloads", "Content"),
                () => Array.Empty<string>(),
                view.ShowPackageAction,
                () => { },
                store,
                view.ShowMissingPack,
                selectArchive: () =>
                    ++requests == 1
                        ? throw new IOException("The file picker could not open.")
                        : selection.Task
            );
            controller.Show(false, refresh: false);
            bool resumed = false;
            controller.RecoverMissingPack(
                new ContentPackNotFoundException(id, "1.0.0", "Fixture"),
                () => resumed = true
            );
            await WaitForIdleAsync();
            ClickDialog("Import from file");
            Assert.That(requests, Is.EqualTo(1));

            ClickDialog("Import from file");
            Assert.That(controller.IsBusy, Is.True);
            Assert.That(store.GetInstalled(), Is.Empty);
            if (cancel)
                controller.Cancel();
            selection.SetResult(archive);
            await WaitForIdleAsync();

            Assert.That(requests, Is.EqualTo(2));
            Assert.That(resumed, Is.EqualTo(expectedResume));
            Assert.That(store.GetInstalled().Count, Is.EqualTo(expectedResume ? 1 : 0));
        }

        [TestCase(null)]
        [TestCase(false)]
        [TestCase(true)]
        public async Task Install_ConflictingCopyRemovalConfirmed_ContinuesOriginalInstallAsync(
            bool? showLibrary
        )
        {
            var (store, _) = await OpenDownloadFixtureAsync();
            string copy = Path.Combine(folder, "downloads", "Content", "Packs", "Existing");
            Directory.CreateDirectory(copy);
            File.WriteAllText(
                Path.Combine(copy, "pack.xml"),
                _duplicateDefinition.Replace("0.9.0", "1.0.0")
            );
            controller.Show(false, refresh: false);
            ClickInstall();
            await WaitForIdleAsync();
            Assert.That(Directory.Exists(copy), Is.True);

            ClickDialog("Delete existing copy");
            if (showLibrary.HasValue)
                controller.Show(showLibrary.Value, refresh: false);
            await WaitForIdleAsync();

            Assert.That(Directory.Exists(copy), Is.False);
            Assert.That(
                store.GetInstalled().Single().ReleaseID,
                Is.EqualTo("Fixture-Duplicate-1.0.0")
            );
        }

        [Test]
        public async Task Show_LibraryRefreshFails_KeepsDefaultPackActionDisabledAsync()
        {
            var (_, transport) = await OpenDownloadFixtureAsync();
            transport.WaitForCatalog = new TaskCompletionSource<bool>();
            controller.Show();
            view.ModManager.SelectPackage("editor-fixture");
            var action = ManagerControl<Button>("activateButton");
            Assert.That(
                action.GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo("Default game pack")
            );

            File.Delete(Path.Combine(folder, "downloads", "Content", "catalog.xml"));
            transport.WaitForCatalog.SetResult(true);
            await WaitForIdleAsync();

            Assert.That(action.interactable, Is.False);
        }

        [Test]
        public async Task Show_FailedCatalogRefresh_RetriesWithoutLosingCachedPackagesAsync()
        {
            var (_, transport) = await OpenDownloadFixtureAsync();
            transport.FailCatalog = true;
            controller.Show(false);
            await WaitForIdleAsync();
            Assert.That(
                view.ModManager.GetComponentsInChildren<ContentEditorModCardView>(),
                Has.Length.EqualTo(1)
            );
            transport.FailCatalog = false;

            ClickDialog("Retry operation");
            await WaitForIdleAsync();

            Assert.That(transport.CatalogRequests, Is.EqualTo(2));
            Assert.That(
                view.ModManager.GetComponentsInChildren<ContentEditorModCardView>(),
                Has.Length.EqualTo(1)
            );
        }

        [UnityTest]
        public IEnumerator Install_NativeDependencyOmittedFromListing_RepairsExactRecordedParent()
        {
            string root = Path.Combine(folder, "native-dependency", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            ThunderstorePackage parent = CacheNativePack(
                store,
                "25th_Anniversary",
                "twenty-fifth-anniversary",
                "1.0.7"
            );
            Task install = store.InstallAsync(
                parent,
                parent.Latest,
                new[] { parent },
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            while (!install.IsCompleted)
                yield return null;
            install.GetAwaiter().GetResult();
            string parentPath = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(root),
                store.GetInstalled().Single().Content.Single().Folder,
                "pack.xml"
            );
            File.Delete(parentPath);
            ThunderstorePackage newer = CacheNativePack(
                store,
                "25th_Anniversary",
                "twenty-fifth-anniversary",
                "1.0.8"
            );
            parent.versions = new[] { newer.Latest, parent.Latest };
            ThunderstorePackage expansion = CacheNativePack(
                store,
                "Expansion",
                "expansion",
                "1.0.0",
                "twenty-fifth-anniversary",
                "1.0.7"
            );
            File.WriteAllText(
                store.Catalog.CachePath,
                "["
                    + UnityEngine.JsonUtility.ToJson(parent)
                    + ","
                    + UnityEngine.JsonUtility.ToJson(expansion)
                    + "]"
            );
            yield return OpenCachedBrowse(root, store, cacheRelease: false);

            view.ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(card => card.Entry.ID == expansion.full_name)
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "PrimaryAction")
                .onClick.Invoke();
            while (controller.IsBusy)
                yield return null;

            Assert.That(File.Exists(parentPath), Is.True);
            Assert.That(
                store.GetInstalled().Single(package => package.Name == "25th_Anniversary").Version,
                Is.EqualTo("1.0.7")
            );
            Assert.That(
                store.GetCompatibilityIssue(
                    store.GetInstalled().Single(package => package.Name == "Expansion")
                ),
                Is.Empty
            );
        }

        [Test]
        public async Task RecoverMissingPack_RecordedPacksHaveDifferentListingNames_SkipsCatalogRefreshAsync()
        {
            string root = Path.Combine(folder, "recorded-sources", "Content");
            TestPackFixture.Install(root);
            var client = new ScriptedClient { FailCatalog = true };
            var store = new ModPackageStore(root, client);
            var releases = new[]
            {
                CacheNativePack(store, "Alpha", "First", "1.0.0", distributionVersion: "2.0.0"),
                CacheNativePack(store, "Beta", "Second", "1.0.0"),
            };
            foreach (var listing in releases)
                await store.InstallAsync(
                    listing,
                    listing.Latest,
                    releases,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                );
            OpenSelectionLibrary(root, store);

            controller.RecoverMissingPack(MissingPair("1.0.0"));
            await WaitForIdleAsync();

            Assert.That(client.CatalogRequests, Is.Zero);
            Assert.That(
                RecoveryAction().GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo("Download and continue")
            );
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_StaleVersion_RefreshesOnceForTheEntireReview()
        {
            string root = Path.Combine(folder, "stale", "Content");
            TestPackFixture.Install(root);
            ScriptedClient client = new();
            var store = new ModPackageStore(root, client);
            var old = CacheNativePack(store, "First", "First", "1.0.0");
            var current = CacheNativePack(store, "First", "First", "2.0.0");
            var second = CacheNativePack(store, "Second", "Second", "1.0.0");
            WriteCatalog(store, old, second);
            client.Packages = new[] { current, second };
            yield return OpenCachedBrowse(root, store, cacheRelease: false);
            int before = client.CatalogRequests;
            controller.RecoverMissingPack(MissingPair("2.0.0"));
            while (controller.IsBusy)
                yield return null;

            Assert.That(client.CatalogRequests - before, Is.EqualTo(1));
            Assert.That(
                RecoveryAction().GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo("Download and continue")
            );
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public async Task RecoverMissingPack_BundleCoversUnavailableSource_ResumesOnceAsync(
            bool bundleFirst,
            bool corruptDownload
        )
        {
            var (store, client) = await OpenBundleRecoveryAsync("1.0.0", corruptDownload);
            var missing = MissingPair("1.0.0");
            if (!bundleFirst)
                missing = new ContentPackNotFoundException(
                    "Second",
                    "1.0.0",
                    "Fixture",
                    missing.MissingPacks.Reverse().ToArray()
                );

            int resumed = 0;
            controller.RecoverMissingPack(missing, () => resumed++);
            await WaitForIdleAsync();
            RecoveryAction().onClick.Invoke();
            await WaitForIdleAsync();

            Assert.That(resumed, Is.EqualTo(1));
            Assert.That(store.GetInstalled().Single().Name, Is.EqualTo("First"));
            Assert.That(client.Downloads, Has.Count.EqualTo(bundleFirst ? 0 : 1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RecoverMissingPack_BundleHasWrongVersion_RetriesWithoutPartialInstallationAsync(
            bool corruptDownload
        )
        {
            var (store, _) = await OpenBundleRecoveryAsync("2.0.0", corruptDownload);
            int resumed = 0;
            controller.RecoverMissingPack(MissingPair("1.0.0"), () => resumed++);
            await WaitForIdleAsync();
            RecoveryAction().onClick.Invoke();
            await WaitForIdleAsync();

            Assert.That(store.GetInstalled(), Is.Empty);
            Assert.That(resumed, Is.Zero);
            ClickDialog("Retry operation");
            RecoveryAction().onClick.Invoke();
            await WaitForIdleAsync();
            Assert.That(resumed, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_WrongMatch_ReopensOnlyRejectedRow()
        {
            string root = Path.Combine(folder, "retry", "Content");
            TestPackFixture.Install(root);
            var store = new ModPackageStore(root, new ScriptedClient { FailCatalog = true });
            var first = CacheNativePack(store, "First", "Unrelated", "1.0.0");
            var second = CacheNativePack(store, "Second", "Second", "1.0.0");
            WriteCatalog(store, first, second);
            yield return OpenCachedBrowse(root, store, cacheRelease: false);
            controller.RecoverMissingPack(MissingPair("1.0.0"));
            while (controller.IsBusy)
                yield return null;
            RecoveryAction().onClick.Invoke();
            while (controller.IsBusy)
                yield return null;

            var rows = view
                .ModManager.PackRecovery.GetComponentsInChildren<TMP_Text>()
                .Where(label => label.name == "Pack")
                .Select(label => label.text);
            Assert.That(rows, Is.EqualTo(new[] { "First  1.0.0" }));
            Assert.That(RecoveryAction().interactable, Is.False);
        }

        [UnityTest]
        public IEnumerator Install_TwoMissingDistributionReleases_ImportsBothAndResumesOnce()
        {
            string root = Path.Combine(folder, "group", "Content");
            TestPackFixture.Install(root);
            var client = new ScriptedClient();
            var store = new ModPackageStore(root, client);
            var parent = CacheNativePack(store, "Parent", "Parent", "1.0.0");
            parent.Latest.dependencies = new[] { "Fixture-First-1.0.0", "Fixture-Second-1.0.0" };
            client.Packages = new[] { parent };
            WriteCatalog(store, parent);
            var archives = new Queue<string>();
            foreach (string id in new[] { "First", "Second" })
            {
                var item = CacheNativePack(store, id, id, "1.0.0");
                var zip = Path.Combine(folder, id + ".zip");
                File.Move(GetCachedArchivePath(store, item.full_name, "1.0.0"), zip);
                archives.Enqueue(zip);
            }
            controller = new ContentEditorModManagerController(
                view.ModManager,
                root,
                () => Array.Empty<string>(),
                view.ShowPackageAction,
                () => { },
                store,
                view.ShowMissingPack,
                selectArchive: () => Task.FromResult(archives.Dequeue())
            );
            controller.Show(false, refresh: false);
            controller.Cancel();
            while (controller.IsBusy)
                yield return null;
            int before = client.CatalogRequests;
            view.ModManager.SelectPackage(parent.full_name);
            ManagerControl<Button>("installButton").onClick.Invoke();
            while (controller.IsBusy)
                yield return null;
            Assert.That(client.CatalogRequests - before, Is.EqualTo(1));
            RecoveryAction().onClick.Invoke();
            var buttons = view
                .ModManager.PackRecovery.GetComponentsInChildren<Button>()
                .Where(b => b.name == "Archive")
                .ToArray();
            Assert.That(buttons, Has.Length.EqualTo(2));
            foreach (var button in buttons)
                button.onClick.Invoke();
            RecoveryAction().onClick.Invoke();
            RecoveryAction().onClick.Invoke();
            while (controller.IsBusy)
                yield return null;

            Assert.That(
                store.GetInstalled().Select(item => item.ReleaseID),
                Is.EquivalentTo(
                    new[] { "Fixture-First-1.0.0", "Fixture-Second-1.0.0", "Fixture-Parent-1.0.0" }
                )
            );
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_PinnedAndUnpinnedParents_ResumesOnceAfterBothInstall()
        {
            string root = Path.Combine(folder, "mixed-parents", "Content");
            TestPackFixture.Install(root);
            var store = new ModPackageStore(root, new ScriptedClient { FailCatalog = true });
            var first = CacheNativePack(store, "First", "First", "2.0.0");
            var second = CacheNativePack(store, "Second", "Second", "1.0.0");
            WriteCatalog(store, first, second);
            yield return OpenCachedBrowse(root, store, cacheRelease: false);

            int resumed = 0;
            controller.RecoverMissingPack(MissingPair(null), () => resumed++);
            while (controller.IsBusy)
                yield return null;
            RecoveryAction().onClick.Invoke();
            var choices = view
                .ModManager.PackRecovery.GetComponentsInChildren<TMP_Dropdown>()
                .Single();
            choices.value = choices.options.FindIndex(option =>
                option.text.StartsWith(first.full_name, StringComparison.Ordinal)
            );
            RecoveryAction().onClick.Invoke();
            RecoveryAction().onClick.Invoke();
            while (controller.IsBusy)
                yield return null;

            Assert.That(resumed, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_PartialRepair_KeepsOnlyUnresolvedPackForReview()
        {
            string root = Path.Combine(folder, "partial", "Content");
            TestPackFixture.Install(root);
            var store = new ModPackageStore(root, new ScriptedClient { FailCatalog = true });
            var first = CacheNativePack(store, "First", "First", "1.0.0");
            var second = CacheNativePack(
                store,
                "Second",
                "Second",
                "1.0.0",
                distributionVersion: "2.0.0"
            );
            File.WriteAllText(
                store.Catalog.CachePath,
                "["
                    + UnityEngine.JsonUtility.ToJson(first)
                    + ","
                    + UnityEngine.JsonUtility.ToJson(second)
                    + "]"
            );
            yield return OpenCachedBrowse(root, store, cacheRelease: false);
            var missing = new ContentPackNotFoundException(
                "First",
                "1.0.0",
                "Fixture",
                new[]
                {
                    new ContentPackDependency { ID = "First", Version = "1.0.0" },
                    new ContentPackDependency { ID = "Second", Version = "1.0.0" },
                }
            );
            bool resumed = false;
            controller.RecoverMissingPack(missing, () => resumed = true);
            while (controller.IsBusy)
                yield return null;
            var review = view.ModManager.PackRecovery;
            review
                .GetComponentsInChildren<Button>()
                .Single(item => item.name == "Partial")
                .onClick.Invoke();
            while (controller.IsBusy)
                yield return null;
            review
                .GetComponentsInChildren<Button>()
                .Single(item => item.name == "Install")
                .onClick.Invoke();
            var remaining = review
                .GetComponentsInChildren<TMP_Text>()
                .Where(item => item.name == "Pack")
                .Select(item => item.text);
            Assert.That(remaining, Is.EqualTo(new[] { "Second  1.0.0" }));
            review.TryCancel();
            Assert.That(resumed, Is.False);
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_FiftyMissingParents_ResumesOnceAfterOneReview()
        {
            string root = Path.Combine(folder, "chain", "Content");
            TestPackFixture.Install(root);
            var store = new ModPackageStore(root, new ScriptedClient { FailCatalog = true });
            var releases = new List<ThunderstorePackage>();
            var parents = new List<ContentPackDependency>();
            for (int i = 0; i < 50; i++)
            {
                string id = $"Layer{i:D2}";
                releases.Add(CacheNativePack(store, id, id, "1.0.0", chain: parents));
                parents.Insert(0, new ContentPackDependency { ID = id, Version = "1.0.0" });
            }
            File.WriteAllText(
                store.Catalog.CachePath,
                "["
                    + string.Join(",", releases.Select(p => UnityEngine.JsonUtility.ToJson(p)))
                    + "]"
            );
            yield return OpenCachedBrowse(root, store, cacheRelease: false);
            var draft = new ContentPackDefinition
            {
                ID = "draft",
                Version = "1.0.0",
                BasePackID = parents[0].ID,
                InheritedPacks = parents,
            };
            string directory = Directory.CreateDirectory(Path.Combine(folder, "draft")).FullName;
            var missing = Assert.Throws<ContentPackNotFoundException>(() =>
                ContentPackLoader.CreateFolderResolver(root, directory, draft)
            );
            int resumed = 0;
            controller.RecoverMissingPack(
                missing,
                () =>
                {
                    ContentPackLoader.CreateFolderResolver(root, directory, draft);
                    resumed++;
                }
            );
            while (controller.IsBusy)
                yield return null;
            var review = view.ModManager.PackRecovery;
            Assert.That(review.IsOpen, Is.True);
            var buttons = review.GetComponentsInChildren<Button>();
            var install = buttons.Single(button => button.name == "Install");
            Assert.That(review.GetComponentsInChildren<TMP_Dropdown>(), Is.Empty);
            Assert.That(
                install.GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo("Download and continue")
            );
            Assert.That(install.interactable, Is.True);
            install.onClick.Invoke();
            while (controller.IsBusy)
                yield return null;
            Assert.That(resumed, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_UnrecordedSource_KeepsNativeAndDistributionVersionsIndependent()
        {
            string root = Path.Combine(folder, "independent-versions", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ScriptedClient { FailCatalog = true });
            ThunderstorePackage older = CacheNativePack(
                store,
                "Example",
                "example",
                "1.0.7",
                distributionVersion: "7.0.0"
            );
            ThunderstorePackage newer = CacheNativePack(
                store,
                "Example",
                "example",
                "1.0.8",
                distributionVersion: "1.0.7"
            );
            older.versions = new[] { newer.Latest, older.Latest };
            File.WriteAllText(
                store.Catalog.CachePath,
                "[" + UnityEngine.JsonUtility.ToJson(older) + "]"
            );
            yield return OpenCachedBrowse(root, store, cacheRelease: false);
            bool resumed = false;

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("example", "1.0.7", "Fixture"),
                () => resumed = true
            );
            while (controller.IsBusy)
                yield return null;

            Assert.That(store.GetInstalled(), Is.Empty);
            Assert.That(resumed, Is.False);
            Assert.That(
                view.GetComponentsInChildren<ActionDialogView>()
                    .Where(dialog => dialog.name == "Confirmation")
                    .SelectMany(dialog => dialog.GetComponentsInChildren<Button>())
                    .Any(button =>
                        button.GetComponentInChildren<TMP_Text>().text == "Install and continue"
                    ),
                Is.False
            );
            ChooseRecoveryRelease("7.0.0", older.full_name);
            while (controller.IsBusy)
                yield return null;

            Assert.That(store.GetInstalled().Single().Version, Is.EqualTo("7.0.0"));
            Assert.That(
                store.GetInstalled().Single().Content.Single().Version,
                Is.EqualTo("1.0.7")
            );
            Assert.That(resumed, Is.True);
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_NativeAndListingNamesDiffer_FindsDistinctiveName()
        {
            string root = Path.Combine(folder, "native-name", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ScriptedClient { FailCatalog = true });
            ThunderstorePackage listing = CacheNativePack(
                store,
                "25th_Anniversary",
                "twenty-fifth-anniversary",
                "1.0.7"
            );
            File.WriteAllText(
                store.Catalog.CachePath,
                "[" + UnityEngine.JsonUtility.ToJson(listing) + "]"
            );
            yield return OpenCachedBrowse(root, store, cacheRelease: false);
            bool resumed = false;

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("twenty-fifth-anniversary", "1.0.7", "Fixture"),
                () => resumed = true
            );
            while (controller.IsBusy)
                yield return null;
            ChooseRecoveryRelease("1.0.7", listing.full_name);
            while (controller.IsBusy)
                yield return null;

            Assert.That(
                store.GetInstalled().Single().Content.Single().ID,
                Is.EqualTo("twenty-fifth-anniversary")
            );
            Assert.That(resumed, Is.True);
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_RecordedRelease_RepairsAndResumesAfterUnlocking()
        {
            string root = Path.Combine(folder, "recover-recorded", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ScriptedClient { FailCatalog = true });
            yield return OpenCachedBrowse(root, store);
            ThunderstorePackage listing = store.Catalog.Read().Single();
            Task install = store.InstallAsync(
                listing,
                listing.Latest,
                new[] { listing },
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            while (!install.IsCompleted)
                yield return null;
            install.GetAwaiter().GetResult();
            InstalledModContent content = store.GetInstalled().Single().Content.Single();
            string installed = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(root),
                content.Folder,
                "pack.xml"
            );
            File.Delete(installed);
            int resumed = 0;
            bool resumedWhileBusy = true;

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", content.Version, "Fixture"),
                () =>
                {
                    resumed++;
                    resumedWhileBusy = controller.IsBusy;
                }
            );
            while (controller.IsBusy)
                yield return null;
            ClickDialog("Install and continue");
            while (controller.IsBusy)
                yield return null;

            Assert.That(
                File.Exists(installed),
                Is.True,
                string.Join(
                    "\n",
                    view.GetComponentsInChildren<TMP_Text>().Select(label => label.text)
                )
            );
            Assert.That(resumed, Is.EqualTo(1));
            Assert.That(resumedWhileBusy, Is.False);
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_UnrecordedOlderVersion_RequiresAnExplicitReleaseChoice()
        {
            string root = Path.Combine(folder, "recover-older", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ScriptedClient { FailCatalog = true });
            CacheDuplicateRelease(store);
            ThunderstorePackage listing = ThunderstoreClient
                .ParseCatalog(File.ReadAllText(store.Catalog.CachePath))
                .Single();
            listing.versions = new[]
            {
                new ThunderstorePackageVersion
                {
                    version_number = "1.0.1",
                    download_url = "https://thunderstore.io/fixture.zip",
                    dependencies = Array.Empty<string>(),
                },
                listing.Latest,
            };
            File.WriteAllText(
                store.Catalog.CachePath,
                "[" + UnityEngine.JsonUtility.ToJson(listing) + "]"
            );
            yield return OpenCachedBrowse(root, store, cacheRelease: false);
            bool resumed = false;

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "1.0.0", "Fixture"),
                () => resumed = true
            );
            while (controller.IsBusy)
                yield return null;
            Assert.That(store.GetInstalled(), Is.Empty);
            ChooseRecoveryRelease("1.0.0");
            while (controller.IsBusy)
                yield return null;

            Assert.That(store.GetInstalled().Single().Version, Is.EqualTo("1.0.0"));
            Assert.That(resumed, Is.True);
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_CandidateHasWrongNativeVersion_DoesNotInstallOrResume()
        {
            string root = Path.Combine(folder, "recover-wrong", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ScriptedClient { FailCatalog = true });
            yield return OpenCachedBrowse(root, store);
            bool resumed = false;

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "9.0.0", "Fixture"),
                () => resumed = true
            );
            while (controller.IsBusy)
                yield return null;
            ChooseRecoveryRelease("1.0.0");
            while (controller.IsBusy)
                yield return null;

            Assert.That(store.GetInstalled(), Is.Empty);
            Assert.That(resumed, Is.False);
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Choose another release"),
                Is.True
            );
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_CanceledPrompt_DoesNotResumeAnUnrelatedInstall()
        {
            string root = Path.Combine(folder, "recover-cancel", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ScriptedClient { FailCatalog = true });
            yield return OpenCachedBrowse(root, store);
            bool resumed = false;

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "1.0.0", "Fixture"),
                () => resumed = true
            );
            while (controller.IsBusy)
                yield return null;
            ClickDialog("Cancel");
            view.ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single()
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "PrimaryAction")
                .onClick.Invoke();
            while (controller.IsBusy)
                yield return null;

            Assert.That(store.GetInstalled().Count, Is.EqualTo(1));
            Assert.That(resumed, Is.False);
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_CanceledInstall_DoesNotResumeALaterInstall()
        {
            string root = Path.Combine(folder, "recover-download-cancel", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ScriptedClient { FailCatalog = true });
            yield return OpenCachedBrowse(root, store);
            bool resumed = false;

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "1.0.0", "Fixture"),
                () => resumed = true
            );
            while (controller.IsBusy)
                yield return null;
            ChooseRecoveryRelease("1.0.0");
            controller.Cancel();
            while (controller.IsBusy)
                yield return null;

            Assert.That(store.GetInstalled(), Is.Empty);
            Assert.That(resumed, Is.False);
            view.ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single()
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "PrimaryAction")
                .onClick.Invoke();
            while (controller.IsBusy)
                yield return null;

            Assert.That(store.GetInstalled().Count, Is.EqualTo(1));
            Assert.That(resumed, Is.False);
        }

        [UnityTest]
        public IEnumerator RecoverMissingPack_AmbiguousName_OpensFocusedSearchWithoutInstalling()
        {
            string root = Path.Combine(folder, "recover-search", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            CacheDuplicateRelease(store);
            string json = File.ReadAllText(store.Catalog.CachePath);
            string other = json.TrimStart('[')
                .TrimEnd(']')
                .Replace("Fixture-Duplicate", "Fixture-Duplicate_Extra")
                .Replace("\"name\":\"Duplicate\"", "\"name\":\"Duplicate_Extra\"");
            File.WriteAllText(store.Catalog.CachePath, json.TrimEnd(']') + "," + other + "]");
            yield return OpenCachedBrowse(root, store, cacheRelease: false);

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "1.0.0", "Fixture")
            );
            while (controller.IsBusy)
                yield return null;
            ClickDialog("Find required pack");

            Assert.That(view.ModManager.Search, Is.EqualTo("duplicate"));
            Assert.That(
                view.ModManager.GetComponentsInChildren<ContentEditorModCardView>().Length,
                Is.EqualTo(2)
            );
            Assert.That(store.GetInstalled(), Is.Empty);
        }

        [UnityTest]
        public IEnumerator ActivateLibraryCard_UnapprovedDependency_RequiresApprovalBeforeSavingEitherMod()
        {
            yield return PrepareLibrary();
            string root = Path.Combine(folder, "library", "Content");
            InstalledModContent dependency = new ModPackageStore(root, new ThunderstoreClient())
                .GetInstalled()
                .SelectMany(item => item.Content)
                .Single(item => item.ID == "Dependency");
            string assemblies = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(root),
                dependency.Folder,
                "Assemblies"
            );
            Directory.CreateDirectory(assemblies);
            TestPackFixture.WriteAssembly(
                Path.Combine(assemblies, "Mod.dll"),
                Guid.NewGuid().ToString("N")
            );
            string path = Path.Combine(UserDataPaths.GameRoot, "approved-gameplay-code.txt");
            string previous = File.Exists(path) ? File.ReadAllText(path) : null;
            try
            {
                string before = File.ReadAllText(settingsPath);
                GetLibraryActivationButton("Parent").onClick.Invoke();
                yield return WaitForSelection();
                DialogButton("Cancel").onClick.Invoke();
                Assert.AreEqual(before, File.ReadAllText(settingsPath));
                GetLibraryActivationButton("Parent").onClick.Invoke();
                yield return WaitForSelection();
                DialogButton("Enable").onClick.Invoke();
                yield return WaitForSelection();
                CollectionAssert.AreEquivalent(
                    new[] { "Parent", "Dependency" },
                    UserSettingsManager.ReadContentSelection().GetModLoadOrder(_eraId)
                );
                ContentPack pack = ContentPackLoader.OpenActive(root);
                Assert.IsNull(CodeModApprovals.Player.Pending(pack.CodeMods));
                Assert.AreEqual(1, pack.CodeMods.Count);
            }
            finally
            {
                if (previous == null)
                    File.Delete(path);
                else
                    File.WriteAllText(path, previous);
            }
        }

        [UnityTest]
        public IEnumerator ActivateLibraryCard_Clicked_TogglesModWithoutOpeningDetails()
        {
            yield return PrepareLibrary();
            var overlay = view
                .ModManager.GetComponentsInChildren<UnityEngine.Transform>(true)
                .Single(item => item.name == "PackageDetailsOverlay")
                .gameObject;
            Button activation = GetLibraryActivationButton("Parent");
            Assert.That(activation.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Enable"));
            var pointer = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
            };
            Assert.That(
                ExecuteEvents.ExecuteHierarchy(
                    activation.gameObject,
                    pointer,
                    ExecuteEvents.pointerDownHandler
                ),
                Is.SameAs(activation.gameObject)
            );

            ExecuteEvents.Execute(
                activation.gameObject,
                pointer,
                ExecuteEvents.pointerClickHandler
            );

            Assert.That(overlay.activeSelf, Is.False);
            Assert.That(controller.IsBusy, Is.True);
            Assert.That(activation.interactable, Is.False);
            yield return WaitForSelection();
            CollectionAssert.Contains(
                UserSettingsManager.ReadContentSelection().GetModLoadOrder(_eraId),
                "Parent"
            );
            activation = GetLibraryActivationButton("Parent");
            Assert.That(activation.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Disable"));
            Assert.That(
                activation
                    .GetComponentInParent<ContentEditorModCardView>()
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "Author")
                    .text,
                Does.Not.Contain("Enabled")
            );

            ExecuteEvents.Execute(
                activation.gameObject,
                pointer,
                ExecuteEvents.pointerClickHandler
            );

            Assert.That(overlay.activeSelf, Is.False);
            yield return WaitForSelection();
            CollectionAssert.DoesNotContain(
                UserSettingsManager.ReadContentSelection().GetModLoadOrder(_eraId),
                "Parent"
            );
        }

        [UnityTest]
        public IEnumerator ActivateLibraryCard_RequiredProjectSelected_BlocksDisablingIt()
        {
            yield return PrepareLibrary();
            GetLibraryActivationButton("Parent").onClick.Invoke();
            yield return WaitForSelection();
            yield return SelectDependencyProject();

            GetLibraryActivationButton("Dependency").onClick.Invoke();
            yield return WaitForSelection();

            Assert.That(
                UserSettingsManager.ReadContentSelection().GetModLoadOrder(_eraId),
                Is.EquivalentTo(new[] { "Dependency", "Parent" })
            );
        }

        [UnityTest]
        public IEnumerator ActivateLibraryCard_ProjectAlreadyEnabled_PreservesItWhenEnablingParent()
        {
            yield return PrepareLibrary();
            yield return SelectDependencyProject();

            GetLibraryActivationButton("Parent").onClick.Invoke();
            yield return WaitForSelection();

            var saved = UserSettingsManager.ReadContentSelection();
            Assert.That(saved.GetModLoadOrder(_eraId), Does.Contain("Parent"));
            Assert.That(saved.GetModProjectFolders(_eraId), Does.Contain("DevDependency"));
        }

        [UnityTest]
        public IEnumerator ActivateLibraryCard_EnabledDependent_BlocksDisablingItsDependency()
        {
            yield return PrepareLibrary();
            GetLibraryActivationButton("Parent").onClick.Invoke();
            yield return WaitForSelection();
            string correction = null;
            view.ModManager.FailureRequested += (_, label, _, _) => correction = label;

            GetLibraryActivationButton("Dependency").onClick.Invoke();

            Assert.That(correction, Is.EqualTo("View Parent"));
            CollectionAssert.Contains(
                UserSettingsManager.ReadContentSelection().GetModLoadOrder(_eraId),
                "Dependency"
            );
        }

        [UnityTest]
        public IEnumerator ActivateLibraryCard_DependentEnabledForAnotherPack_BlocksDisablingItsDependency()
        {
            yield return PrepareLibrary();
            GetLibraryActivationButton("Parent").onClick.Invoke();
            yield return WaitForSelection();
            string root = Path.Combine(folder, "library", "Content");
            var store = new ModPackageStore(root, new ThunderstoreClient());
            var alternate = InstallSelectionFixtureAsync(store, null, "1.0.0", gamePack: true);
            while (!alternate.IsCompleted)
                yield return null;
            InstalledModContent pack = alternate.GetAwaiter().GetResult().Content.Single();
            var preferences = UnityEngine.JsonUtility.FromJson<UserSettingsModel>(
                File.ReadAllText(settingsPath)
            );
            preferences.Content.SetActivePack(pack.ID, pack.Version, string.Empty);
            File.WriteAllText(settingsPath, UnityEngine.JsonUtility.ToJson(preferences));
            string correction = null;
            view.ModManager.FailureRequested += (_, label, _, _) => correction = label;

            GetLibraryActivationButton("Dependency").onClick.Invoke();

            Assert.That(correction, Is.EqualTo("View Parent"));
        }

        [UnityTest]
        public IEnumerator Activate_InvalidSavedSettings_OffersTheSettingsFolderWithoutChangingTheFile()
        {
            yield return PrepareLibrary();
            const string invalid = "{broken";
            File.WriteAllText(settingsPath, invalid);
            string actionLabel = null;
            Action correction = null;
            view.ModManager.FailureRequested += (_, label, action, _) =>
            {
                actionLabel = label;
                correction = action;
            };

            yield return Toggle("Parent");

            Assert.That(File.ReadAllText(settingsPath), Is.EqualTo(invalid));
            Assert.That(actionLabel, Is.EqualTo("Open settings folder"));
            Assert.That(correction, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator Activate_EnablingDependent_EnablesRequiredAddOn()
        {
            yield return PrepareLibrary();
            yield return Toggle("Parent");

            Assert.That(
                UserSettingsManager.ReadContentSelection().GetModLoadOrder(_eraId),
                Is.EqualTo(new[] { "Dependency", "Parent" })
            );
        }

        [UnityTest]
        public IEnumerator Activate_InactivePack_EnablesUniversalDependencyOnlyForItsParent()
        {
            yield return PrepareLibrary(universalDependency: true);
            string root = Path.Combine(folder, "library", "Content");
            var store = new ModPackageStore(root, new ThunderstoreClient());
            var alternate = InstallSelectionFixtureAsync(store, null, "1.0.0", gamePack: true);
            while (!alternate.IsCompleted)
                yield return null;
            var pack = alternate.GetAwaiter().GetResult().Content.Single();
            var preferences = UnityEngine.JsonUtility.FromJson<UserSettingsModel>(
                File.ReadAllText(settingsPath)
            );
            preferences.Content.SetActivePack(pack.ID, pack.Version, string.Empty);
            preferences.Content.SetModLoadOrder(
                pack.ID,
                Array.Empty<string>(),
                packVersion: pack.Version
            );
            File.WriteAllText(settingsPath, UnityEngine.JsonUtility.ToJson(preferences));

            string failure = null;
            view.ModManager.FailureRequested += (message, _, _, _) => failure = message;
            yield return Toggle("Parent");

            Assert.That(failure, Is.Null);
            var saved = UserSettingsManager.ReadContentSelection();
            Assert.That(saved.ActivePackID, Is.EqualTo(pack.ID));
            Assert.That(saved.GetModLoadOrder(pack.ID, pack.Version), Is.Empty);
            Assert.That(
                saved.GetModLoadOrder(_eraId, "1.0.0"),
                Is.EqualTo(new[] { "Dependency", "Parent" })
            );
        }

        [UnityTest]
        public IEnumerator Activate_EnabledDependent_RejectsDisablingItsDependency()
        {
            yield return PrepareLibrary();
            yield return Toggle("Parent");

            yield return Toggle("Dependency");
            bool corrected = false;
            view.ModManager.FailureRequested += (_, label, correction, _) =>
            {
                Assert.That(label, Is.EqualTo("View Parent"));
                correction();
                corrected = true;
            };
            yield return Toggle("Dependency");
            Assert.That(corrected, Is.True);
            Assert.That(
                view.ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                    .Single(card => card.Entry.Installation?.Name == "Parent")
                    .Entry.Installation.Name,
                Is.EqualTo("Parent")
            );

            string[] disabled = UserSettingsManager.ReadContentSelection().DisabledModIDs;
            CollectionAssert.DoesNotContain(disabled, "Dependency");
        }

        [UnityTest]
        public IEnumerator Activate_DependentDisabled_AllowsDisablingItsDependency()
        {
            yield return PrepareLibrary();
            yield return Toggle("Parent");
            yield return Toggle("Parent");

            yield return Toggle("Dependency");

            Assert.That(
                UserSettingsManager.ReadContentSelection().GetModLoadOrder(_eraId),
                Is.Empty
            );
        }

        [UnityTest]
        public IEnumerator Show_LibraryContainsModsAndEras_PlacesEraSectionSecond()
        {
            yield return PrepareLibrary();

            TMP_Text[] labels = view.ModManager.GetComponentsInChildren<TMP_Text>();
            TMP_Text mods = labels.Single(label => label.name == "ModsHeading");
            TMP_Text gamePacks = labels.Single(label => label.name == "GamePacksHeading");
            var cards = view.ModManager.GetComponentsInChildren<ContentEditorModCardView>();

            Assert.That(
                gamePacks.rectTransform.anchoredPosition.y,
                Is.LessThan(mods.rectTransform.anchoredPosition.y)
            );
            CollectionAssert.AreEqual(
                new[] { false, false, true },
                cards.Select(card => card.Entry.IsGamePack)
            );
        }

        [UnityTest]
        public IEnumerator InstallLatest_BrowseCard_InstallsWithoutOpeningDetails()
        {
            string root = Path.Combine(folder, "inline-install", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            view.ClearProject();
            view.SetWorkspaceNavigation(ContentEditorPage.Browse);
            yield return OpenCachedBrowse(
                root,
                store,
                () => view.Initialize(ContentPackLoader.DiscoverPacks(root), root)
            );
            ContentEditorModCardView card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry?.ID == "Fixture-Duplicate");
            Button install = card.GetComponentsInChildren<Button>()
                .Single(button => button.name == "PrimaryAction");
            var details = view
                .ModManager.GetComponentsInChildren<UnityEngine.Transform>(true)
                .Single(item => item.name == "PackageDetailsOverlay")
                .gameObject;

            install.onClick.Invoke();
            bool openedDetails = details.activeSelf;
            while (controller.IsBusy)
                yield return null;

            Assert.That(openedDetails, Is.False);
            Assert.That(view.ModManager.IsOpen, Is.True);
            Assert.That(store.GetInstalled().Single().PackageID, Is.EqualTo("Fixture-Duplicate"));
        }

        [UnityTest]
        public IEnumerator InstallLatest_PinnedDependency_RetainsBothInstalledVersions()
        {
            string root = Path.Combine(folder, "pinned-update", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            Task setup = PreparePinnedUpdateAsync(store);
            while (!setup.IsCompleted)
                yield return null;
            setup.GetAwaiter().GetResult();
            UserSettingsManager.UpdateContentSelection(
                root,
                "duplicate",
                null,
                Array.Empty<InstalledModContent>(),
                true,
                "1.0.0"
            );
            view.ClearProject();
            view.SetWorkspaceNavigation(ContentEditorPage.Browse);
            yield return OpenCachedBrowse(root, store, cacheRelease: false);
            ContentEditorModCardView card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry?.ID == "Fixture-Duplicate");

            card.GetComponentsInChildren<Button>()
                .Single(button => button.name == "PrimaryAction")
                .onClick.Invoke();
            while (controller.IsBusy)
                yield return null;

            Assert.That(
                UserSettingsManager.ReadContentSelection().ActivePackVersion,
                Is.EqualTo("1.0.0")
            );
            Assert.That(
                store.GetInstalled().Count(item => item.Name == "Duplicate"),
                Is.EqualTo(2)
            );
            Assert.That(
                store
                    .GetRequiredPackages(store.GetInstalled().Single(item => item.Name == "FotG"))
                    .Single(item => item.Name == "Duplicate")
                    .Version,
                Is.EqualTo("1.0.0")
            );
        }

        [UnityTest]
        public IEnumerator Install_RequiredLegacyPack_OpensBlockingContentFromExplanation()
        {
            string root = Path.Combine(folder, "pinned-legacy-copy", "Content");
            TestPackFixture.Install(root);
            string existing = Path.Combine(root, "Packs", "ExistingFolder");
            Directory.CreateDirectory(existing);
            File.WriteAllText(
                Path.Combine(existing, "pack.xml"),
                _duplicateDefinition.Replace("0.9.0", "1.0.0")
            );
            string dependent = Path.Combine(ContentFileResolver.ResolveModsRootPath(root), "fotg");
            Directory.CreateDirectory(dependent);
            File.WriteAllText(
                Path.Combine(dependent, "pack.xml"),
                "<ContentPackage Type=\"Mod\"><ID>fotg</ID><DisplayName>FotG</DisplayName><Version>1.0.0</Version>"
                    + "<BasePackID>duplicate</BasePackID><BasePackVersion>1.0.0</BasePackVersion></ContentPackage>"
            );
            ModPackageStore store = new(root, new ThunderstoreClient());
            yield return OpenCachedBrowse(root, store);
            ContentEditorModCardView card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry?.ID == "Fixture-Duplicate");

            view.ModManager.SearchForDependency("Duplicate");
            card.GetComponentsInChildren<Button>()
                .Single(button => button.name == "PrimaryAction")
                .onClick.Invoke();
            while (controller.IsBusy)
                yield return null;

            ActionDialogView dialog = view.GetComponentsInChildren<ActionDialogView>(true)
                .Single(item => item.name == "Confirmation");
            Assert.That(
                dialog.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain(
                    "Cannot remove Duplicate: FotG requires Duplicate 1.0.0. Update or uninstall FotG first."
                )
            );
            dialog
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "View FotG")
                .onClick.Invoke();

            var details = view
                .ModManager.GetComponentsInChildren<UnityEngine.Transform>(true)
                .Single(item => item.name == "PackageDetailsOverlay");
            Assert.That(details.gameObject.activeInHierarchy, Is.True);
            Assert.That(
                details.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain("FotG")
            );
            Assert.That(Directory.Exists(existing), Is.True);
        }

        [UnityTest]
        public IEnumerator Install_ExistingPackCopy_RequiresExplicitDeletion()
        {
            string root = Path.Combine(folder, "duplicate-library", "Content");
            TestPackFixture.Install(root);
            string existing = Path.Combine(root, "Packs", "ExistingFolder");
            Directory.CreateDirectory(existing);
            File.WriteAllText(
                Path.Combine(existing, "pack.xml"),
                _duplicateDefinition.Replace("0.9.0", "1.0.0")
            );
            ModPackageStore store = new(root, new ThunderstoreClient());
            yield return OpenCachedBrowse(root, store);
            ContentEditorModCardView card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item => item.Entry?.ID == "Fixture-Duplicate");
            card.OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                }
            );
            Button install = ManagerControl<Button>("installButton");
            ActionDialogView dialog = view.GetComponentsInChildren<ActionDialogView>(true)
                .Single(item => item.name == "Confirmation");

            install.onClick.Invoke();
            while (controller.IsBusy)
                yield return null;

            Assert.That(dialog.gameObject.activeInHierarchy, Is.True);
            Assert.That(
                dialog.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain("Delete existing copy")
            );
            Assert.That(dialog.TryCancel(), Is.True);
            Assert.That(
                File.ReadAllText(Path.Combine(existing, "pack.xml")),
                Is.EqualTo(_duplicateDefinition.Replace("0.9.0", "1.0.0"))
            );
        }

        /// <summary>
        /// Starts reviewing an isolated cache through the Library button.
        /// </summary>
        /// <returns>The cache file under review.</returns>
        private string StartCleanupPreview()
        {
            string root = Path.Combine(folder, "review-cleanup", "Content");
            TestPackFixture.Install(root);
            string archives = Path.Combine(
                ContentInstallationRegistry.GetStateRoot(root),
                "archives"
            );
            Directory.CreateDirectory(archives);
            string archive = Path.Combine(archives, new string('A', 64) + ".zip");
            using (FileStream stream = File.Create(archive))
                stream.SetLength(1024 * 1024);
            OpenSelectionLibrary(root, new ModPackageStore(root, new ThunderstoreClient()));
            ManagerControl<Button>("cleanupButton").onClick.Invoke();
            return archive;
        }

        /// <summary>
        /// Opens an isolated installed library without a metadata refresh.
        /// </summary>
        /// <param name="root">The fixture content root.</param>
        /// <param name="store">The fixture package inventory.</param>
        /// <param name="selectArchive">The optional archive chosen for dependency repair.</param>
        private void OpenSelectionLibrary(
            string root,
            ModPackageStore store,
            Func<Task<string>> selectArchive = null
        )
        {
            controller = new ContentEditorModManagerController(
                view.ModManager,
                root,
                () => Array.Empty<string>(),
                view.ShowPackageAction,
                () => { },
                store,
                view.ShowMissingPack,
                selectArchive: selectArchive
            );
            controller.Show(true, refresh: false);
        }

        /// <summary>
        /// Removes the selected project's parent after the library renders and supplies its ZIP for repair.
        /// </summary>
        /// <returns>The installed copy's pack, working folder and activation control.</returns>
        private async Task<(
            ContentPack Pack,
            string ProjectRoot,
            Button Activate
        )> SelectProjectForRepairAsync()
        {
            var (root, pack, _, release, projectRoot) = await CreateDevelopmentCopyAsync();
            var store = new ModPackageStore(root, new ScriptedClient { FailCatalog = true });
            string local = Path.Combine(Path.GetDirectoryName(projectRoot), "needed");
            using var parent = ContentPackEditorStorage.CreateInFolder(
                root,
                pack.Definition.ID,
                local,
                "needed",
                "Needed",
                "1.0.0"
            );
            string archive = Path.Combine(folder, "needed.zip");
            ZipFile.CreateFromDirectory(local, archive);
            string supplied = Path.Combine(root, "Packs", "needed");
            ZipFile.ExtractToDirectory(archive, supplied);
            string manifest = Path.Combine(projectRoot, "pack.xml");
            var editable = XElement.Load(manifest);
            editable.Element("BasePackID").Value = "needed";
            editable.Save(manifest);
            OpenSelectionLibrary(root, store, () => Task.FromResult(archive));
            view.ModManager.SelectPackage(release.PackageID);
            var picker = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            picker.value = picker.options.FindIndex(item => item.text == "example · Project 1.0.0");
            var activate = ManagerControl<Button>("activateButton", includeInactive: true);
            Assert.That(activate.interactable, Is.True);
            Directory.Delete(supplied, true);
            return (pack, projectRoot, activate);
        }

        /// <summary>
        /// Installs an add-on and creates an editable copy at the same version.
        /// </summary>
        /// <returns>The isolated installation and both copies.</returns>
        private async Task<(
            string Root,
            ContentPack Pack,
            ModPackageStore Store,
            InstalledModPackage Release,
            string ProjectRoot
        )> CreateDevelopmentCopyAsync()
        {
            string root = Path.Combine(
                ContentEditorPaths.Resolve(folder),
                "development",
                "Content"
            );
            ContentPack pack = TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
            var release = await InstallSelectionFixtureAsync(store, pack.Definition, "1.0.0");
            string projectRoot = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(root),
                "example"
            );
            Directory.CreateDirectory(projectRoot);
            File.Copy(
                Path.Combine(
                    ContentFileResolver.ResolveModsRootPath(root),
                    release.Content.Single().Folder,
                    "pack.xml"
                ),
                Path.Combine(projectRoot, "pack.xml")
            );
            return (root, pack, store, release, projectRoot);
        }

        /// <summary>
        /// Applies a development mod that requires the selected copy of the example add-on.
        /// </summary>
        /// <param name="root">The fixture content directory.</param>
        /// <param name="store">The fixture package inventory.</param>
        /// <param name="dependency">The specific release or working copy to enable.</param>
        /// <returns>Completion of the saved mod selection.</returns>
        private static async Task EnableDependentProjectAsync(
            string root,
            ModPackageStore store,
            InstalledModPackage dependency
        )
        {
            var content = dependency.Content.Single();
            string child = Path.Combine(ContentFileResolver.ResolveProjectsRootPath(root), "child");
            Directory.CreateDirectory(child);
            File.WriteAllText(
                Path.Combine(child, "pack.xml"),
                "<ContentPackage Type='Mod'><ID>child</ID><DisplayName>Child</DisplayName><Version>1.0.0</Version>"
                    + $"<BasePackID>{content.BasePackID}</BasePackID><BasePackVersion>{content.BasePackVersion}</BasePackVersion>"
                    + "<Requires><Mod><ID>example</ID><Version>1.0.0</Version></Mod></Requires></ContentPackage>"
            );
            var stack = dependency
                .Content.Concat(
                    store.GetLibrary().Single(item => item.ProjectFolder == "child").Content
                )
                .ToArray();
            await UserSettingsManager.UpdateModSelectionAsync(
                root,
                stack,
                stack,
                true,
                CancellationToken.None
            );
        }

        /// <summary>
        /// Installs one fixture distribution containing a chosen native release.
        /// </summary>
        /// <param name="store">The fixture package inventory.</param>
        /// <param name="basePack">The compatible game pack for add-on fixtures.</param>
        /// <param name="distribution">The distribution release.</param>
        /// <param name="gamePack">Whether the fixture supplies a game pack.</param>
        /// <param name="native">The content version when different from the distribution release.</param>
        /// <returns>The installed release receipt.</returns>
        private async Task<InstalledModPackage> InstallSelectionFixtureAsync(
            ModPackageStore store,
            ContentPackDefinition basePack,
            string distribution,
            bool gamePack = false,
            string native = null
        )
        {
            string archive = Path.Combine(folder, "selection-" + distribution + ".zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                using (var manifest = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                    manifest.Write(
                        "{\"name\":\"Example\",\"version_number\":\"" + distribution + "\"}"
                    );
                using var definition = new StreamWriter(zip.CreateEntry("pack.xml").Open());
                definition.Write(
                    "<ContentPackage Type=\""
                        + (gamePack ? "GamePack" : "Mod")
                        + "\"><ID>example</ID><DisplayName>Example</DisplayName><Version>"
                        + (native ?? distribution)
                        + "</Version>"
                        + (
                            gamePack
                                ? string.Empty
                                : "<BasePackID>"
                                    + basePack.ID
                                    + "</BasePackID><BasePackVersion>"
                                    + basePack.Version
                                    + "</BasePackVersion>"
                        )
                        + "</ContentPackage>"
                );
            }
            return await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
        }

        /// <summary>
        /// Caches a bundle and makes the separate source for its second pack fail on the first download.
        /// </summary>
        /// <param name="secondVersion">The version of the second pack inside the bundle.</param>
        /// <param name="corruptDownload">Whether the first request returns an unreadable ZIP.</param>
        /// <returns>The isolated store and its scripted transport.</returns>
        private async Task<(ModPackageStore Store, ScriptedClient Client)> OpenBundleRecoveryAsync(
            string secondVersion,
            bool corruptDownload
        )
        {
            string root = Path.Combine(folder, "bundle", "Content");
            TestPackFixture.Install(root);
            var client = new ScriptedClient
            {
                FailuresRemaining = 1,
                FailCatalog = true,
                Failure = corruptDownload ? "corrupt" : "download",
            };
            var store = new ModPackageStore(root, client);
            var first = CacheNativePack(store, "First", "First", "1.0.0");
            var second = CacheNativePack(store, "Second", "Second", "1.0.0");
            string bundle = GetCachedArchivePath(store, first.full_name, "1.0.0");
            using (var zip = ZipFile.Open(bundle, ZipArchiveMode.Update))
            {
                zip.GetEntry("pack.xml").Delete();
                foreach (
                    var (id, version) in new[] { ("First", "1.0.0"), ("Second", secondVersion) }
                )
                {
                    using var writer = new StreamWriter(zip.CreateEntry(id + "/pack.xml").Open());
                    writer.Write(
                        $"<ContentPack><ID>{id}</ID><DisplayName>{id}</DisplayName><Version>{version}</Version></ContentPack>"
                    );
                }
            }
            first.Latest.file_size = new FileInfo(bundle).Length;
            string separate = GetCachedArchivePath(store, second.full_name, "1.0.0");
            client.Archive = File.ReadAllBytes(separate);
            File.Delete(separate);
            WriteCatalog(store, first, second);
            var open = OpenCachedBrowse(root, store, cacheRelease: false);
            while (open.MoveNext())
                await Task.Yield();
            return (store, client);
        }

        /// <summary>
        /// Opens a deterministic download source whose failures do not involve an external network.
        /// </summary>
        /// <param name="contentChanged">Refreshes host presentation after installation.</param>
        /// <returns>The isolated store and its scripted network source.</returns>
        private async Task<(
            ModPackageStore Store,
            ScriptedClient Transport
        )> OpenDownloadFixtureAsync(Action contentChanged = null)
        {
            string root = Path.Combine(folder, "downloads", "Content");
            TestPackFixture.Install(root);
            ScriptedClient transport = new();
            ModPackageStore store = new(root, transport);
            CacheDuplicateRelease(store);
            transport.Packages = store.Catalog.Read().ToArray();
            string archive = GetCachedArchivePath(store, "Fixture-Duplicate", "1.0.0");
            transport.Archive = File.ReadAllBytes(archive);
            File.Delete(archive);
            IEnumerator open = OpenCachedBrowse(root, store, contentChanged, cacheRelease: false);
            while (open.MoveNext())
                await Task.Yield();
            return (store, transport);
        }

        /// <summary>
        /// Invokes the visible install action without bypassing its controller command.
        /// </summary>
        private void ClickInstall() =>
            view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(card => card.Entry.ID == "Fixture-Duplicate")
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "PrimaryAction")
                .onClick.Invoke();

        /// <summary>
        /// Gets a semantic confirmation button from the visible dialog.
        /// </summary>
        /// <param name="label">The visible action label.</param>
        /// <returns>The requested dialog control.</returns>
        private Button DialogButton(string label) =>
            view.GetComponentsInChildren<ActionDialogView>()
                .Single(dialog => dialog.name == "Confirmation")
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == label);

        /// <summary>
        /// Waits for fixture-owned work with a deadline so a regression cannot hang the test runner.
        /// </summary>
        /// <returns>The operation's completion.</returns>
        private async Task WaitForIdleAsync()
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(15);
            while (controller.IsBusy && DateTime.UtcNow < deadline)
                await Task.Delay(1);
            Assert.That(controller.IsBusy, Is.False, "The fixture operation did not complete.");
        }

        /// <summary>
        /// Supplies controlled catalog and download failures for correction-action tests.
        /// </summary>
        private sealed class ScriptedClient : IThunderstoreClient
        {
            public ThunderstorePackage[] Packages;
            public byte[] Archive;
            public string Failure = "download";
            public int FailuresRemaining;
            public bool FailCatalog;
            public int CatalogRequests;
            public readonly List<string> Downloads = new();
            public TaskCompletionSource<bool> WaitForRelease;
            public TaskCompletionSource<bool> WaitForCatalog;

            /// <summary>
            /// Returns the scripted catalog or a connection failure.
            /// </summary>
            /// <param name="cancellationToken">The requested cancellation.</param>
            /// <returns>The scripted catalog and its cache document.</returns>
            public async Task<(ThunderstorePackage[] Packages, string Json)> GetCatalogAsync(
                CancellationToken cancellationToken
            )
            {
                CatalogRequests++;
                cancellationToken.ThrowIfCancellationRequested();
                if (WaitForCatalog != null)
                    await WaitForCatalog.Task;
                if (FailCatalog)
                    throw new IOException("The catalog could not be downloaded.");
                return (
                    Packages,
                    "["
                        + string.Join(
                            ",",
                            Packages.Select(package => UnityEngine.JsonUtility.ToJson(package))
                        )
                        + "]"
                );
            }

            /// <summary>
            /// Returns empty filter choices without making a network request.
            /// </summary>
            /// <param name="cancellationToken">The requested cancellation.</param>
            /// <returns>The empty filter document.</returns>
            public Task<(
                ThunderstoreCommunityFilters Filters,
                string Json
            )> GetCommunityFiltersAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult((new ThunderstoreCommunityFilters(), "{}"));
            }

            /// <summary>
            /// Supplies one archive or fails before publication, optionally after cancellation.
            /// </summary>
            /// <param name="version">The exact requested release.</param>
            /// <param name="destination">The transaction-owned temporary file.</param>
            /// <param name="progress">The download progress sink.</param>
            /// <param name="cancellationToken">The requested cancellation.</param>
            /// <returns>The controlled download completion.</returns>
            public async Task DownloadAsync(
                ThunderstorePackageVersion version,
                string destination,
                Action<float> progress,
                CancellationToken cancellationToken
            )
            {
                Downloads.Add(version.version_number);
                if (WaitForRelease != null)
                    await WaitForRelease.Task;
                cancellationToken.ThrowIfCancellationRequested();
                if (FailuresRemaining-- > 0)
                {
                    if (Failure == "corrupt")
                    {
                        File.WriteAllBytes(destination, new byte[Archive.Length]);
                        return;
                    }
                    throw Failure switch
                    {
                        "permissions" => new UnauthorizedAccessException(
                            "The download folder is not writable."
                        ),
                        "archive" => new InvalidDataException(
                            "The downloaded archive is incomplete."
                        ),
                        _ => new IOException("The download connection was interrupted."),
                    };
                }
                File.WriteAllBytes(destination, Archive);
                progress?.Invoke(1);
            }
        }

        /// <summary>
        /// Adds a newer release to the browsing fixture so a test can choose the older version.
        /// </summary>
        /// <param name="store">The fixture with a single cached listing.</param>
        /// <returns>The amended listing.</returns>
        private static ThunderstorePackage AddNewerRelease(ModPackageStore store)
        {
            var listing = store.Catalog.Read().Single();
            var older = listing.Latest;
            listing.versions = new[]
            {
                new ThunderstorePackageVersion
                {
                    version_number = "2.0.0",
                    download_url = older.download_url,
                    file_size = older.file_size,
                    dependencies = Array.Empty<string>(),
                },
                older,
            };
            return listing;
        }

        /// <summary>
        /// Writes the fixture catalog before the browser reads it.
        /// </summary>
        /// <param name="store">The isolated package store.</param>
        /// <param name="listings">Cached packages.</param>
        private static void WriteCatalog(
            ModPackageStore store,
            params ThunderstorePackage[] listings
        ) =>
            File.WriteAllText(
                store.Catalog.CachePath,
                "[" + string.Join(",", listings.Select(UnityEngine.JsonUtility.ToJson)) + "]"
            );

        /// <summary>
        /// Returns the active recovery action.
        /// </summary>
        /// <returns>The primary button.</returns>
        private Button RecoveryAction() =>
            view
                .ModManager.PackRecovery.GetComponentsInChildren<Button>()
                .Single(b => b.name == "Install");

        /// <summary>
        /// Describes the two missing fixture packs.
        /// </summary>
        /// <param name="version">Required version of the first pack.</param>
        /// <returns>The missing release identities.</returns>
        private static ContentPackNotFoundException MissingPair(string version) =>
            new(
                "First",
                version,
                "Fixture",
                new[]
                {
                    new ContentPackDependency { ID = "First", Version = version },
                    new ContentPackDependency { ID = "Second", Version = "1.0.0" },
                }
            );

        /// <summary>
        /// Caches a community release whose native identity and inheritance can differ from its listing.
        /// </summary>
        /// <param name="store">The isolated package cache.</param>
        /// <param name="name">The distribution name.</param>
        /// <param name="id">The native game-pack ID.</param>
        /// <param name="version">The fixture release.</param>
        /// <param name="parent">The optional inherited pack ID.</param>
        /// <param name="parentVersion">The exact inherited release.</param>
        /// <param name="distributionVersion">The independent community release version.</param>
        /// <param name="chain">An optional complete chain, nearest release first.</param>
        /// <returns>The downloadable release metadata corresponding to the cached archive.</returns>
        private static ThunderstorePackage CacheNativePack(
            ModPackageStore store,
            string name,
            string id,
            string version,
            string parent = null,
            string parentVersion = null,
            string distributionVersion = null,
            IReadOnlyList<ContentPackDependency> chain = null
        )
        {
            distributionVersion ??= version;
            string path = GetCachedArchivePath(store, "Fixture-" + name, distributionVersion);
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("manifest.json").Open()))
                    writer.Write(
                        "{\"name\":\""
                            + name
                            + "\",\"version_number\":\""
                            + distributionVersion
                            + "\",\"dependencies\":[]}"
                    );
                using var definition = new StreamWriter(archive.CreateEntry("pack.xml").Open());
                if (parent != null)
                    chain = new[]
                    {
                        new ContentPackDependency { ID = parent, Version = parentVersion },
                    };
                var pack = new XElement(
                    "ContentPack",
                    new XElement("ID", id),
                    new XElement("DisplayName", name),
                    new XElement("Version", version)
                );
                if (chain is { Count: > 0 })
                    pack.Add(
                        new XElement("BasePackID", chain[0].ID),
                        new XElement(
                            "InheritedPacks",
                            chain.Select(p => new XElement(
                                "Pack",
                                new XAttribute("ID", p.ID),
                                new XAttribute("Version", p.Version)
                            ))
                        )
                    );
                pack.Save(definition);
            }
            return new ThunderstorePackage
            {
                name = name,
                owner = "Fixture",
                full_name = "Fixture-" + name,
                versions = new[]
                {
                    new ThunderstorePackageVersion
                    {
                        version_number = distributionVersion,
                        file_size = new FileInfo(path).Length,
                        download_url = "https://thunderstore.io/fixture.zip",
                        dependencies = Array.Empty<string>(),
                    },
                },
            };
        }

        /// <summary>
        /// Chooses an unverified source and release explicitly through the recovery browser.
        /// </summary>
        /// <param name="version">The distribution release chosen by the user.</param>
        /// <param name="packageID">The selected community listing.</param>
        private void ChooseRecoveryRelease(string version, string packageID = "Fixture-Duplicate")
        {
            ClickDialog("Find required pack");
            view.ModManager.SelectPackage(packageID);
            TMP_Dropdown versions = ManagerControl<TMP_Dropdown>("versions");
            int index = versions.options.FindIndex(option => option.text == version);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            versions.value = index;
            ManagerControl<Button>("installButton").onClick.Invoke();
        }

        /// <summary>
        /// Chooses a visible semantic action through the shared recovery dialog.
        /// </summary>
        /// <param name="label">The action's visible text.</param>
        private void ClickDialog(string label) =>
            view.GetComponentsInChildren<ActionDialogView>()
                .Single(dialog => dialog.name == "Confirmation")
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == label)
                .onClick.Invoke();

        /// <summary>
        /// Opens Browse with an isolated cached listing.
        /// </summary>
        /// <param name="root">The fixture content root.</param>
        /// <param name="store">The fixture package store.</param>
        /// <param name="contentChanged">The optional installation callback.</param>
        /// <param name="cacheRelease">Whether to create the default single-release catalog.</param>
        /// <returns>The asynchronous fixture setup.</returns>
        private IEnumerator OpenCachedBrowse(
            string root,
            ModPackageStore store,
            Action contentChanged = null,
            bool cacheRelease = true
        )
        {
            if (cacheRelease)
                CacheDuplicateRelease(store);
            controller = new ContentEditorModManagerController(
                view.ModManager,
                root,
                () => Array.Empty<string>(),
                view.ShowPackageAction,
                contentChanged ?? (() => { }),
                store,
                view.ShowMissingPack
            );
            controller.Show(showInstalled: false, refresh: false);
            controller.Cancel();
            while (controller.IsBusy)
                yield return null;
        }

        /// <summary>
        /// Installs a package pinned by FotG and advertises an incompatible update without downloading it.
        /// </summary>
        /// <param name="store">The isolated installation and catalog cache.</param>
        /// <returns>The preparation of both installed receipts and the update listing.</returns>
        private async Task PreparePinnedUpdateAsync(ModPackageStore store)
        {
            CacheDuplicateRelease(store);
            ThunderstorePackage dependency = store.Catalog.Read().Single();
            await store.InstallAsync(
                dependency,
                dependency.Latest,
                new[] { dependency },
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            string path = GetCachedArchivePath(store, "Fixture-FotG", "1.0.0");
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var manifest = new StreamWriter(archive.CreateEntry("manifest.json").Open()))
                    manifest.Write("{\"name\":\"FotG\",\"version_number\":\"1.0.0\"}");
                using (var definition = new StreamWriter(archive.CreateEntry("pack.xml").Open()))
                    definition.Write(
                        _duplicateDefinition
                            .Replace("<ID>duplicate</ID>", "<ID>fotg</ID>")
                            .Replace("Duplicate", "FotG")
                            .Replace("0.9.0", "1.0.0")
                    );
            }
            ThunderstorePackage dependent = new()
            {
                name = "FotG",
                owner = "Fixture",
                full_name = "Fixture-FotG",
                versions = new[]
                {
                    new ThunderstorePackageVersion
                    {
                        version_number = "1.0.0",
                        file_size = new FileInfo(path).Length,
                        download_url = "https://thunderstore.io/fotg.zip",
                        dependencies = new[] { dependency.full_name + "-1.0.0" },
                    },
                },
            };
            Assert.That(store.GetInstalled().Single().PackageID, Is.EqualTo(dependency.full_name));
            Assert.That(store.GetInstalled().Single().Version, Is.EqualTo("1.0.0"));
            Assert.That(dependent.full_name, Is.EqualTo("Fixture-FotG"));
            await store.InstallAsync(
                dependent,
                dependent.Latest,
                new[] { dependency, dependent },
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            string update = GetCachedArchivePath(store, dependency.full_name, "1.0.1");
            using (ZipArchive archive = ZipFile.Open(update, ZipArchiveMode.Create))
            {
                using (var manifest = new StreamWriter(archive.CreateEntry("manifest.json").Open()))
                    manifest.Write("{\"name\":\"Duplicate\",\"version_number\":\"1.0.1\"}");
                using var native = new StreamWriter(archive.CreateEntry("pack.xml").Open());
                native.Write(_duplicateDefinition.Replace("0.9.0", "1.0.1"));
            }
            dependency.versions = new[]
            {
                new ThunderstorePackageVersion
                {
                    version_number = "1.0.1",
                    file_size = new FileInfo(update).Length,
                    download_url = "https://thunderstore.io/not-downloaded.zip",
                    dependencies = Array.Empty<string>(),
                },
                dependency.Latest,
            };
            File.WriteAllText(
                store.Catalog.CachePath,
                "["
                    + string.Join(
                        ",",
                        new[] { dependency, dependent }.Select(package =>
                            UnityEngine.JsonUtility.ToJson(package)
                        )
                    )
                    + "]"
            );
        }

        /// <summary>
        /// Writes a cached release that conflicts with the local fixture.
        /// </summary>
        /// <param name="store">The fixture package store.</param>
        private static void CacheDuplicateRelease(ModPackageStore store)
        {
            string path = GetCachedArchivePath(store, "Fixture-Duplicate", "1.0.0");
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var manifest = new StreamWriter(archive.CreateEntry("manifest.json").Open()))
                    manifest.Write("{\"name\":\"Duplicate\",\"version_number\":\"1.0.0\"}");
                using (var definition = new StreamWriter(archive.CreateEntry("pack.xml").Open()))
                    definition.Write(_duplicateDefinition.Replace("0.9.0", "1.0.0"));
            }
            File.WriteAllText(
                store.Catalog.CachePath,
                "[{\"name\":\"Duplicate\",\"owner\":\"Fixture\",\"full_name\":\"Fixture-Duplicate\",\"versions\":[{"
                    + "\"version_number\":\"1.0.0\",\"download_url\":\"https://thunderstore.io/fixture.zip\",\"file_size\":"
                    + new FileInfo(path).Length
                    + "}]}]"
            );
        }

        /// <summary>
        /// Locates the archive cache for an exact fixture release without using a remote download.
        /// </summary>
        /// <param name="store">The fixture's package store.</param>
        /// <param name="packageID">The distribution package identity.</param>
        /// <param name="version">The exact distribution version.</param>
        /// <returns>The cache path with its parent directory created.</returns>
        private static string GetCachedArchivePath(
            ModPackageStore store,
            string packageID,
            string version
        )
        {
            string archives = Path.Combine(
                Path.GetDirectoryName(store.Catalog.CachePath),
                "archives"
            );
            Directory.CreateDirectory(archives);
            using SHA256 hash = SHA256.Create();
            string key = BitConverter
                .ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(packageID + "\0" + version)))
                .Replace("-", string.Empty);
            return Path.Combine(archives, key + ".zip");
        }

        /// <summary>
        /// Adds a working copy of the required package and selects it through the Library.
        /// </summary>
        /// <returns>The selection operation.</returns>
        private IEnumerator SelectDependencyProject()
        {
            string root = Path.Combine(folder, "library", "Content");
            var store = new ModPackageStore(root, new ThunderstoreClient());
            var dependency = store.GetInstalled().Single(p => p.Name == "Dependency");
            string working = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(root),
                "DevDependency"
            );
            Directory.CreateDirectory(working);
            string source = ContentPackageManifest.Find(
                Path.Combine(
                    ContentFileResolver.ResolveModsRootPath(root),
                    dependency.Content.Single().Folder
                )
            );
            File.Copy(source, Path.Combine(working, Path.GetFileName(source)));
            controller.Show(true, refresh: false);
            view.ModManager.SelectPackage(dependency.PackageID);
            var versions = ManagerControl<TMP_Dropdown>("versions", includeInactive: true);
            versions.value = versions.options.FindIndex(t =>
                t.text.StartsWith("DevDependency · Project", StringComparison.Ordinal)
            );
            ManagerControl<Button>("activateButton").onClick.Invoke();
            yield return WaitForSelection();
            Assert.That(
                UserSettingsManager.ReadContentSelection().GetModProjectFolders(_eraId),
                Does.Contain("DevDependency")
            );
            view.ModManager.TryCancel();
        }

        /// <summary>
        /// Installs a dependent add-on pair in an isolated content root and opens its library.
        /// </summary>
        /// <param name="universalDependency">Uses a pack-specific visual mod requiring an all-packs visual mod.</param>
        /// <returns>The asynchronous fixture preparation.</returns>
        private IEnumerator PrepareLibrary(bool universalDependency = false)
        {
            string root = Path.Combine(folder, "library", "Content");
            ContentPack fixture = TestPackFixture.Install(root);
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            File.WriteAllText(settingsPath, "{\"Content\":{\"HasModLoadOrderPreferences\":true}}");
            ModPackageStore store = new(root, new ThunderstoreClient());
            Task install = InstallAddOnsAsync(store, fixture.Definition, universalDependency);
            while (!install.IsCompleted)
                yield return null;
            install.GetAwaiter().GetResult();
            UserSettingsManager.UpdateContentSelection(
                root,
                fixture.Definition.ID,
                fixture.Scenario.ID,
                store.GetInstalled().SelectMany(package => package.Content).ToArray(),
                false
            );
            controller = new ContentEditorModManagerController(
                view.ModManager,
                root,
                () => Array.Empty<string>(),
                view.ShowPackageAction,
                () => { },
                store
            );
            controller.Show(refresh: false);
            controller.Cancel();
            while (controller.IsBusy)
                yield return null;
        }

        /// <summary>
        /// Selects a package card and invokes its displayed enable or disable action.
        /// </summary>
        /// <param name="id">The installed add-on identity.</param>
        /// <returns>The completion of the selection change.</returns>
        private IEnumerator Toggle(string id)
        {
            ContentEditorModCardView card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(item =>
                    item.Entry?.Installation?.Content.Any(content => content.ID == id) == true
                );
            card.OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                }
            );
            Button activate = ManagerControl<Button>("activateButton");
            Assert.IsTrue(activate.interactable);
            activate.onClick.Invoke();
            yield return WaitForSelection();
        }

        /// <summary>
        /// Waits until the pending library selection is applied.
        /// </summary>
        /// <returns>The coroutine that observes the pending selection.</returns>
        private IEnumerator WaitForSelection()
        {
            Task idle = WaitForIdleAsync();
            while (!idle.IsCompleted)
                yield return null;
            idle.GetAwaiter().GetResult();
        }

        /// <summary>
        /// Finds the activation button for an installed library item.
        /// </summary>
        /// <param name="id">The installed add-on identity.</param>
        /// <returns>The activation button on the matching library card.</returns>
        private Button GetLibraryActivationButton(string id) =>
            view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(card =>
                    card.Entry?.Installation?.Content.Any(content => content.ID == id) == true
                )
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "ModActivation");

        /// <summary>
        /// Creates cached add-on releases and records their dependency through installation.
        /// </summary>
        /// <param name="store">The fixture-owned package store.</param>
        /// <param name="gamePack">The compatible game pack for the test add-ons.</param>
        /// <param name="universalDependency">Whether to include a shared visual dependency in the package and native manifest.</param>
        /// <returns>The installation completion.</returns>
        private async Task InstallAddOnsAsync(
            ModPackageStore store,
            ContentPackDefinition gamePack,
            bool universalDependency = false
        )
        {
            ThunderstorePackage[] listings = new ThunderstorePackage[2];
            string[] names = { "Dependency", "Parent" };
            for (int index = 0; index < names.Length; index++)
            {
                string name = names[index];
                string source = Path.Combine(folder, name + "-source");
                Directory.CreateDirectory(source);
                File.WriteAllText(
                    Path.Combine(source, "mod.xml"),
                    "<ContentModDefinition><ID>"
                        + name
                        + "</ID><DisplayName>"
                        + name
                        + "</DisplayName><Version>1.0.0</Version>"
                        + (
                            universalDependency && index == 0
                                ? "<ClientOnly>true</ClientOnly>"
                                : $"<BasePackID>{gamePack.ID}</BasePackID><BasePackVersion>{gamePack.Version}</BasePackVersion>"
                        )
                        + (
                            universalDependency && index == 1
                                ? "<ClientOnly>true</ClientOnly><Requires><Mod><ID>Dependency</ID></Mod></Requires>"
                                : string.Empty
                        )
                        + "</ContentModDefinition>"
                );
                File.WriteAllText(
                    Path.Combine(source, "manifest.json"),
                    "{\"name\":\"" + name + "\",\"version_number\":\"1.0.0\"}"
                );
                string archive = Path.Combine(folder, name + ".zip");
                ZipFile.CreateFromDirectory(source, archive);
                await store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                );
                InstalledModPackage receipt = store
                    .GetInstalled()
                    .Single(item => item.Name == name);
                listings[index] = new ThunderstorePackage
                {
                    name = name,
                    owner = "Fixture",
                    full_name = receipt.PackageID,
                    versions = new[]
                    {
                        new ThunderstorePackageVersion
                        {
                            version_number = "1.0.0",
                            file_size = new FileInfo(archive).Length,
                            dependencies =
                                index == 0
                                    ? Array.Empty<string>()
                                    : new[] { listings[0].full_name + "-1.0.0" },
                        },
                    },
                };
            }
            await store.InstallAsync(
                listings[1],
                listings[1].Latest,
                listings,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
        }
    }
}
