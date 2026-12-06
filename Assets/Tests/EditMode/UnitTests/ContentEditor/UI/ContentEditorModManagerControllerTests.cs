using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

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

        [UnityTest]
        public IEnumerator RecoverMissingPack_NativeAndListingNamesDiffer_FindsDistinctiveName()
        {
            string root = Path.Combine(folder, "native-name", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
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
            ClickDialog("Install and continue");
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
            ModPackageStore store = new(root, new ThunderstoreClient());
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
        public IEnumerator RecoverMissingPack_UnrecordedOlderVersion_PrefersTheMatchingRelease()
        {
            string root = Path.Combine(folder, "recover-older", "Content");
            TestPackFixture.Install(root);
            ModPackageStore store = new(root, new ThunderstoreClient());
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
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.Contains("Duplicate 1.0.0")),
                Is.True
            );
            ClickDialog("Install and continue");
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
            ModPackageStore store = new(root, new ThunderstoreClient());
            yield return OpenCachedBrowse(root, store);
            bool resumed = false;

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "9.0.0", "Fixture"),
                () => resumed = true
            );
            while (controller.IsBusy)
                yield return null;
            ClickDialog("Install and continue");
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
            ModPackageStore store = new(root, new ThunderstoreClient());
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
            ModPackageStore store = new(root, new ThunderstoreClient());
            yield return OpenCachedBrowse(root, store);
            bool resumed = false;

            controller.RecoverMissingPack(
                new ContentPackNotFoundException("duplicate", "1.0.0", "Fixture"),
                () => resumed = true
            );
            while (controller.IsBusy)
                yield return null;
            ClickDialog("Install and continue");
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
        public IEnumerator Activate_InvalidSavedSettings_LeavesDocumentUntouched()
        {
            yield return PrepareLibrary();
            const string invalid = "{broken";
            File.WriteAllText(settingsPath, invalid);

            Toggle("Parent");

            Assert.That(File.ReadAllText(settingsPath), Is.EqualTo(invalid));
        }

        [UnityTest]
        public IEnumerator Activate_EnablingDependent_EnablesRequiredAddOn()
        {
            yield return PrepareLibrary();
            Toggle("Parent");

            Assert.That(
                UserSettingsManager.ReadContentSelection().GetModLoadOrder(_eraId),
                Is.EqualTo(new[] { "Dependency", "Parent" })
            );
        }

        [UnityTest]
        public IEnumerator Activate_EnabledDependent_RejectsDisablingItsDependency()
        {
            yield return PrepareLibrary();
            Toggle("Parent");

            Toggle("Dependency");

            string[] disabled = UserSettingsManager.ReadContentSelection().DisabledModIDs;
            CollectionAssert.DoesNotContain(disabled, "Dependency");
        }

        [UnityTest]
        public IEnumerator Activate_DependentDisabled_AllowsDisablingItsDependency()
        {
            yield return PrepareLibrary();
            Toggle("Parent");
            Toggle("Parent");

            Toggle("Dependency");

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
            Button install = view
                .ModManager.GetComponentsInChildren<Button>()
                .Single(button => button.name == "installButton");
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
        /// Caches a community release whose native identity and inheritance can differ from its listing.
        /// </summary>
        /// <param name="store">The isolated package cache.</param>
        /// <param name="name">The distribution name.</param>
        /// <param name="id">The native game-pack ID.</param>
        /// <param name="version">The fixture release.</param>
        /// <param name="parent">The optional inherited pack ID.</param>
        /// <param name="parentVersion">The exact inherited release.</param>
        /// <returns>The downloadable release metadata corresponding to the cached archive.</returns>
        private static ThunderstorePackage CacheNativePack(
            ModPackageStore store,
            string name,
            string id,
            string version,
            string parent = null,
            string parentVersion = null
        )
        {
            string path = GetCachedArchivePath(store, "Fixture-" + name, version);
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("manifest.json").Open()))
                    writer.Write(
                        "{\"name\":\""
                            + name
                            + "\",\"version_number\":\""
                            + version
                            + "\",\"dependencies\":[]}"
                    );
                using var definition = new StreamWriter(archive.CreateEntry("pack.xml").Open());
                definition.Write(
                    "<ContentPack><ID>"
                        + id
                        + "</ID><DisplayName>"
                        + name
                        + "</DisplayName><Version>"
                        + version
                        + "</Version>"
                        + (
                            parent == null
                                ? string.Empty
                                : "<BasePackID>"
                                    + parent
                                    + "</BasePackID><InheritedPacks><Pack ID=\""
                                    + parent
                                    + "\" Version=\""
                                    + parentVersion
                                    + "\" /></InheritedPacks>"
                        )
                        + "</ContentPack>"
                );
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
                        version_number = version,
                        file_size = new FileInfo(path).Length,
                        download_url = "https://thunderstore.io/fixture.zip",
                        dependencies = Array.Empty<string>(),
                    },
                },
            };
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
            controller.Show(showInstalled: false);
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
        /// Installs a dependent add-on pair in an isolated content root and opens its library.
        /// </summary>
        /// <returns>The asynchronous fixture preparation.</returns>
        private IEnumerator PrepareLibrary()
        {
            string root = Path.Combine(folder, "library", "Content");
            ContentPack fixture = TestPackFixture.Install(root);
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            File.WriteAllText(settingsPath, "{\"Content\":{\"HasModLoadOrderPreferences\":true}}");
            ModPackageStore store = new(root, new ThunderstoreClient());
            Task install = InstallAddOnsAsync(store, fixture.Definition);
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
                (_, _, action, _) => action(),
                () => { },
                store
            );
            controller.Show();
            controller.Cancel();
            while (controller.IsBusy)
                yield return null;
        }

        /// <summary>
        /// Selects a package card and invokes its displayed enable or disable action.
        /// </summary>
        /// <param name="id">The installed add-on identity.</param>
        private void Toggle(string id)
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
            Button activate = view
                .ModManager.GetComponentsInChildren<Button>()
                .Single(button => button.name == "activateButton");
            Assert.IsTrue(activate.interactable);
            activate.onClick.Invoke();
        }

        /// <summary>
        /// Creates cached add-on releases and records their dependency through installation.
        /// </summary>
        /// <param name="store">The fixture-owned package store.</param>
        /// <param name="gamePack">The compatible game pack for the test add-ons.</param>
        /// <returns>The installation completion.</returns>
        private async Task InstallAddOnsAsync(ModPackageStore store, ContentPackDefinition gamePack)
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
                        + $"<BasePackID>{gamePack.ID}</BasePackID><BasePackVersion>{gamePack.Version}</BasePackVersion></ContentModDefinition>"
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
