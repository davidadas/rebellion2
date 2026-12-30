using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests.Content.Packages
{
    [TestFixture]
    public sealed class ModPackageStoreTests
    {
        private string folder;
        private string contentRoot;
        private ModPackageStore store;

        /// <summary>
        /// Creates an isolated installation and cache.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(
                Path.GetTempPath(),
                "package-store-" + Guid.NewGuid().ToString("N")
            );
            contentRoot = Path.Combine(folder, "Content");
            Directory.CreateDirectory(contentRoot);
            store = new ModPackageStore(contentRoot, new ThunderstoreClient());
        }

        /// <summary>
        /// Removes only this fixture's installation and archives.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }

        [Test]
        public async Task InstallLocalAsync_GameplayMod_PreservesItsAssemblyAsync()
        {
            var pack = TestPackFixture.Install(contentRoot);
            string archive = Path.Combine(folder, "raid.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                using (
                    var definition = new StreamWriter(zip.CreateEntry("Mods/raid/pack.xml").Open())
                )
                    definition.Write(
                        $"<ContentPackage Type=\"Mod\"><ID>raid</ID><DisplayName>Raid</DisplayName><Version>1.0.0</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion></ContentPackage>"
                    );
                using var output = new StreamWriter(
                    zip.CreateEntry("Mods/raid/Assemblies/Raid.dll").Open()
                );
                output.Write("test image");
            }
            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            string file = Directory
                .EnumerateFiles(
                    ContentFileResolver.ResolveModsRootPath(contentRoot),
                    "Raid.dll",
                    SearchOption.AllDirectories
                )
                .Single();
            Assert.That(File.ReadAllText(file), Is.EqualTo("test image"));
        }

        [TestCase("Assemblies/Example.dll")]
        [TestCase("Content/Assemblies/Example.dll")]
        [TestCase("Example.dll")]
        public async Task InstallLocalAsync_DllInsideGamePack_RejectsPackageAsync(string path)
        {
            string archive = CreateArchive("Example");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
                zip.CreateEntry(path);
            await ExpectFailureAsync<InvalidDataException>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );
        }

        [TestCase("Team")]
        [TestCase("Team-With-Hyphens")]
        public async Task InstallLocalAsync_RequestedCommunityRelease_KeepsItsExactIdentityAsync(
            string author
        )
        {
            string archive = CreateArchive("Example-Content", "3.0.0", nativeVersion: "1.0.0");
            string reference = author + "-Example-Content-3.0.0";
            var installed = await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None,
                requiredPackageReference: reference
            );
            Assert.That(installed.ReleaseID, Is.EqualTo(reference));
            Assert.That(installed.Author, Is.EqualTo(author));
            Assert.That(installed.Name, Is.EqualTo("Example-Content"));
            Assert.That(installed.Local, Is.False);
            Assert.That(installed.Content.Single().Version, Is.EqualTo("1.0.0"));
            Assert.That(
                store.GetAvailablePackages().Single().full_name,
                Is.EqualTo(author + "-Example-Content")
            );
        }

        [TestCase("Team-Different-1.0.0")]
        [TestCase("Team-Example-2.0.0")]
        [TestCase("Example-1.0.0")]
        [TestCase("../Team-Example-1.0.0")]
        public async Task InstallLocalAsync_MismatchedCommunityRelease_PreservesInstalledFilesAsync(
            string reference
        )
        {
            string existingArchive = CreateArchive("Existing");
            var existing = await store.InstallLocalAsync(
                existingArchive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            string registryPath = ContentInstallationRegistry.GetPath(contentRoot);
            string before = File.ReadAllText(registryPath);
            string archive = CreateArchive("Example");
            await ExpectFailureAsync<InvalidDataException>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None,
                    requiredPackageReference: reference
                )
            );
            Assert.That(store.GetInstalled().Single().ReleaseID, Is.EqualTo(existing.ReleaseID));
            Assert.That(File.ReadAllText(registryPath), Is.EqualTo(before));
            Assert.That(
                File.ReadAllText(
                    Path.Combine(
                        ContentFileResolver.ResolveModsRootPath(contentRoot),
                        existing.Content.Single().Folder,
                        "payload.txt"
                    )
                ),
                Is.EqualTo("Original payload")
            );
        }

        [Test]
        public async Task InstallLocalAsync_LongContentID_UsesBoundedFolderNameAsync()
        {
            string archive = CreateArchive("LongContentID", nativeID: new string('a', 160));

            InstalledModPackage installed = await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            Assert.That(installed.Content.Single().Folder, Has.Length.EqualTo(24));
        }

        [TestCase("")]
        [TestCase("Mods/")]
        [TestCase("Content/Packs/")]
        public async Task InstallLocalAsync_LongArchiveWrapper_PreservesPayloadPathsAsync(
            string container
        )
        {
            const string artwork = "Factions/Alliance/Missions/Abduction/encyclopedia.png";
            string wrapper = container + new string('a', 160) + "/";
            string archive = Path.Combine(folder, "long-wrapper.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                zip.CreateEntry(wrapper);
                using (
                    var definition = new StreamWriter(zip.CreateEntry(wrapper + "pack.xml").Open())
                )
                    definition.Write(
                        "<ContentPack><ID>Wrapped</ID><DisplayName>Wrapped</DisplayName><Version>1.0.0</Version></ContentPack>"
                    );
                using var image = new StreamWriter(zip.CreateEntry(wrapper + artwork).Open());
                image.Write("Fixture artwork");
            }

            InstalledModPackage package = await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            string installed = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                package.Content.Single().Folder
            );
            Assert.That(
                File.ReadAllText(Path.Combine(installed, artwork)),
                Is.EqualTo("Fixture artwork")
            );
        }

        [TestCase(false, "1.0.0")]
        [TestCase(true, "1.0.0")]
        [TestCase(true, "2.0.0")]
        public async Task InstallLocalAsync_ModSharesPackID_PreservesTheGamePackAsync(
            bool sameID,
            string version
        )
        {
            var pack = TestPackFixture.Install(contentRoot);
            string id = sameID ? pack.Definition.ID : "separate-addon";
            string archive = Path.Combine(folder, "addon.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            using (var definition = new StreamWriter(zip.CreateEntry("mod.xml").Open()))
                definition.Write(
                    $"<ContentModDefinition><ID>{id}</ID><DisplayName>Example add-on</DisplayName><Version>{version}</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion></ContentModDefinition>"
                );
            var installed = await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            Assert.That(store.GetInstalled().Single().Content.Single().IsPack, Is.False);
            store.Uninstall(installed, Array.Empty<string>());
            Assert.That(store.GetInstalled(), Is.Empty);
            Assert.That(File.Exists(Path.Combine(pack.PackRootPath, "pack.xml")), Is.True);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public async Task InstallAsync_PlanSharesNativePackRelease_PublishesFilesOnlyOnceAsync(
            bool inherited,
            bool localImport
        )
        {
            Func<Task> install = PrepareSharedPackInstall(inherited, localImport, false);
            await install();
            var owners = store
                .GetInstalled()
                .Where(package => package.Content.Any(content => content.ID == "Shared"))
                .ToArray();
            Assert.That(owners.Length, Is.EqualTo(2));
            Assert.That(
                owners
                    .SelectMany(package => package.Content)
                    .Select(content => content.Folder)
                    .Distinct()
                    .Count(),
                Is.EqualTo(1)
            );
            Assert.That(File.ReadAllText(PayloadPath("First")), Is.EqualTo("Original payload"));
            Assert.That(PayloadPath("Second"), Is.EqualTo(PayloadPath("First")));
            if (inherited)
                Assert.That(
                    ContentInstallationRegistry
                        .Read(contentRoot)
                        .GetPackDependencies("Shared", "1.0.0")
                        .Select(parent => (parent.ID, parent.Version)),
                    Is.EqualTo(new[] { ("Base", "1.0.0") })
                );
            var resolver = ContentPackLoader.CreatePackResolver(contentRoot, "Shared", "1.0.0");
            Assert.That(resolver.PackRootPaths.Count, Is.EqualTo(inherited ? 2 : 1));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public async Task InstallAsync_SharedNativeReleaseHasConflictingFiles_PreservesTheInstallationAsync(
            bool inherited,
            bool localImport
        )
        {
            await ExpectFailureAsync<InvalidDataException>(
                PrepareSharedPackInstall(inherited, localImport, true)
            );
            Assert.That(store.GetInstalled(), Is.Empty);
        }

        [TestCase(false, "1.0.0")]
        [TestCase(true, "1.0.0")]
        [TestCase(false, "7.0.0")]
        [TestCase(true, "7.0.0")]
        public async Task InstallAsync_NewChildHasExactDistributionParent_PinsTheRequiredNativeReleaseAsync(
            bool localImport,
            string distributionVersion
        )
        {
            ThunderstorePackage older = await ImportAsync("Base", distributionVersion, "1.0.0");
            await ImportAsync("Base", "2.0.0");
            await InstallAsync(older);
            string archive = CreateArchive("Child");
            SetNativeParent(archive, "Base");
            SetArchiveDependencies(archive, older.full_name + "-" + older.Latest.version_number);
            await InstallChildArchiveAsync(archive, older, localImport);

            var parents = ContentInstallationRegistry
                .Read(contentRoot)
                .GetPackDependencies("Child", "1.0.0");
            Assert.That(
                parents.Select(parent => (parent.ID, parent.Version)),
                Is.EqualTo(new[] { ("Base", "1.0.0") })
            );
            var resolver = ContentPackLoader.CreatePackResolver(contentRoot, "Child", "1.0.0");
            Assert.That(
                ContentDefinitionSerializer
                    .Deserialize<ContentPackDefinition>(
                        Path.Combine(resolver.PackRootPaths[1], "pack.xml")
                    )
                    .Version,
                Is.EqualTo("1.0.0")
            );
            Assert.That(
                ContentDefinitionSerializer
                    .Deserialize<ContentPackDefinition>(
                        Path.Combine(resolver.PackRootPath, "pack.xml")
                    )
                    .InheritedPacks,
                Is.Null.Or.Empty
            );
        }

        [Test]
        public async Task InstallAsync_DirectParentDiffersFromTransitiveParent_UsesTheDirectRequirementAsync()
        {
            ThunderstorePackage older = await ImportAsync("Base", "1.0.0");
            ThunderstorePackage newer = await ImportAsync("Base", "2.0.0");
            string helperArchive = CreateArchive("Helper");
            SetNativeParent(helperArchive, "Base");
            ThunderstorePackage helper = CacheChildArchive(
                helperArchive,
                "Helper",
                newer.full_name + "-2.0.0"
            );
            string childArchive = CreateArchive("Child");
            SetNativeParent(childArchive, "Base");
            ThunderstorePackage child = CacheChildArchive(
                childArchive,
                "Child",
                older.full_name + "-1.0.0"
            );
            child.Latest.dependencies = new[]
            {
                older.full_name + "-1.0.0",
                helper.full_name + "-1.0.0",
            };

            await InstallAsync(child, older, newer, helper);

            Assert.That(
                ContentInstallationRegistry
                    .Read(contentRoot)
                    .GetPackDependencies("Child", "1.0.0")
                    .Single()
                    .Version,
                Is.EqualTo("1.0.0")
            );
            Assert.That(
                ContentInstallationRegistry
                    .Read(contentRoot)
                    .GetPackDependencies("Helper", "1.0.0")
                    .Single()
                    .Version,
                Is.EqualTo("2.0.0")
            );
        }

        [Test]
        public async Task InstallAsync_ConflictingDirectNativeParents_RejectsBeforePublishingAsync()
        {
            ThunderstorePackage older = await ImportAsync("Base", "1.0.0");
            ThunderstorePackage newer = await ImportAsync("Base", "2.0.0");
            string archive = CreateArchive("Child");
            SetNativeParent(archive, "Base");
            ThunderstorePackage child = CacheChildArchive(
                archive,
                "Child",
                older.full_name + "-1.0.0"
            );
            child.Latest.dependencies = new[]
            {
                older.full_name + "-1.0.0",
                newer.full_name + "-2.0.0",
            };

            await ExpectFailureAsync<InvalidDataException>(() => InstallAsync(child, older, newer));

            Assert.That(
                store.GetInstalled().Select(package => package.Name),
                Is.EquivalentTo(new[] { "Base", "Base" })
            );
            Assert.That(
                ContentInstallationRegistry.Read(contentRoot).GetPackDependencies("Child", "1.0.0"),
                Is.Null
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task InstallLocalAsync_BundleContainsParentAndChild_RecordsTheSameChainInEitherArchiveOrderAsync(
            bool childFirst
        )
        {
            ThunderstorePackage older = await ImportAsync("Base", "1.0.0");
            await ImportAsync("Base", "2.0.0");
            await InstallAsync(older);
            string archive = CreateArchive("Bundle");
            SetArchiveDependencies(archive, older.full_name + "-1.0.0");
            using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Update))
            {
                zip.GetEntry("pack.xml").Delete();
                foreach (
                    string id in childFirst
                        ? new[] { "Child", "Parent" }
                        : new[] { "Parent", "Child" }
                )
                {
                    using var writer = new StreamWriter(zip.CreateEntry(id + "/pack.xml").Open());
                    writer.Write(
                        "<ContentPack><ID>"
                            + id
                            + "</ID><DisplayName>"
                            + id
                            + "</DisplayName><Version>1.0.0</Version><BasePackID>"
                            + (id == "Child" ? "Parent" : "Base")
                            + "</BasePackID></ContentPack>"
                    );
                }
            }

            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            Assert.That(
                ContentInstallationRegistry
                    .Read(contentRoot)
                    .GetPackDependencies("Child", "1.0.0")
                    .Select(pack => (pack.ID, pack.Version)),
                Is.EqualTo(new[] { ("Parent", "1.0.0"), ("Base", "1.0.0") })
            );
            Assert.That(
                ContentPackLoader
                    .CreatePackResolver(contentRoot, "Child", "1.0.0")
                    .PackRootPaths.Count,
                Is.EqualTo(3)
            );
        }

        [Test]
        public async Task InstallReleasesAsync_MixedSources_InstallsEachReleaseOnceAsync()
        {
            var first = CacheChildArchive(CreateArchive("First"), "First");
            var second = CreateArchive("Second");
            var one = new ModPackageStore.ReleaseRequest(
                first,
                first.Latest,
                new ContentPackDependency { ID = "First", Version = "1.0.0" }
            );
            var two = new ModPackageStore.ReleaseRequest(
                second,
                new ContentPackDependency { ID = "Second", Version = "1.0.0" }
            );
            await store.InstallReleasesAsync(
                new[] { one, one, two, two },
                new[] { first },
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            Assert.That(
                store.GetInstalled().SelectMany(item => item.Content).Select(item => item.ID),
                Is.EquivalentTo(new[] { "First", "Second" })
            );
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public async Task InstallReleasesAsync_BundleCoversAnotherMatch_OmitsUnrelatedReleaseAsync(
            bool bundleFirst,
            bool missingDependency
        )
        {
            string archive = CreateBundle();
            var bundle = CacheChildArchive(archive, "First");
            var other = CacheChildArchive(CreateArchive("Second", nativeID: "Unrelated"), "Second");
            if (missingDependency)
                other.Latest.dependencies = new[] { "Fixture-Unrelated-1.0.0" };
            var first = new ModPackageStore.ReleaseRequest(
                bundle,
                bundle.Latest,
                new ContentPackDependency { ID = "First", Version = "1.0.0" }
            );
            var second = new ModPackageStore.ReleaseRequest(
                other,
                other.Latest,
                new ContentPackDependency { ID = "Second", Version = "1.0.0" }
            );
            await store.InstallReleasesAsync(
                bundleFirst ? new[] { first, second } : new[] { second, first },
                new[] { bundle, other },
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            Assert.That(
                store.GetInstalled().Select(item => item.Name),
                Is.EqualTo(new[] { "First" })
            );
        }

        [Test]
        public async Task InstallReleasesAsync_SwappedMatches_RejectsBothSourcesAsync()
        {
            var first = CacheChildArchive(CreateArchive("First", nativeID: "Second"), "First");
            var second = CacheChildArchive(CreateArchive("Second", nativeID: "First"), "Second");
            var requests = new[]
            {
                new ModPackageStore.ReleaseRequest(
                    first,
                    first.Latest,
                    new ContentPackDependency { ID = "First", Version = "1.0.0" }
                ),
                new ModPackageStore.ReleaseRequest(
                    second,
                    second.Latest,
                    new ContentPackDependency { ID = "Second", Version = "1.0.0" }
                ),
            };
            var failure = await ExpectFailureAsync<ModPackageStore.RejectedSources>(() =>
                store.InstallReleasesAsync(
                    requests,
                    new[] { first, second },
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            Assert.That(failure.Requests, Is.EquivalentTo(requests));
        }

        [Test]
        public async Task InstallReleasesAsync_WrongExactArchive_RejectsBeforePreparingOtherReleasesAsync()
        {
            var wrong = new ModPackageStore.ReleaseRequest(
                CreateArchive("Wrong"),
                null,
                "Fixture-First-1.0.0"
            );
            var second = CacheChildArchive(CreateArchive("Second"), "Second");
            var messages = new List<string>();
            await ExpectFailureAsync<ModPackageStore.RejectedSources>(() =>
                store.InstallReleasesAsync(
                    new[] { new ModPackageStore.ReleaseRequest(second, second.Latest), wrong },
                    new[] { second },
                    Array.Empty<string>(),
                    (message, _) => messages.Add(message),
                    CancellationToken.None
                )
            );
            Assert.That(messages, Is.Empty);
        }

        [Test]
        public async Task InstallReleasesAsync_MismatchedExactArchives_RejectsAllWrongSelectionsAsync()
        {
            var requests = new[] { "One", "Two" }
                .Select(id => new ModPackageStore.ReleaseRequest(
                    CreateArchive("Wrong" + id),
                    null,
                    "Fixture-" + id + "-1.0.0"
                ))
                .ToArray();
            var failure = await ExpectFailureAsync<ModPackageStore.RejectedSources>(() =>
                store.InstallReleasesAsync(
                    requests,
                    Array.Empty<ThunderstorePackage>(),
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );
            Assert.That(failure.Requests, Is.EquivalentTo(requests));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task InstallReleasesAsync_BundleCoversCorruptLocalArchive_InstallsOnlyBundleAsync(
            bool bundleFirst
        )
        {
            var first = new ModPackageStore.ReleaseRequest(
                CreateBundle(),
                new ContentPackDependency { ID = "First", Version = "1.0.0" }
            );
            string bad = Path.Combine(folder, "Bad.zip");
            File.WriteAllText(bad, "bad");
            var second = new ModPackageStore.ReleaseRequest(
                bad,
                new ContentPackDependency { ID = "Second", Version = "1.0.0" }
            );
            await store.InstallReleasesAsync(
                bundleFirst ? new[] { first, second } : new[] { second, first },
                Array.Empty<ThunderstorePackage>(),
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            Assert.That(
                store.GetInstalled().Single().Content.Select(item => item.ID),
                Is.EquivalentTo(new[] { "First", "Second" })
            );
        }

        [Test]
        public async Task InstallReleasesAsync_BundleContainsNativePack_StillRequiresExactPackageAsync()
        {
            var bundle = new ModPackageStore.ReleaseRequest(
                CreateBundle(),
                null,
                "Fixture-First-1.0.0"
            );
            var wrong = new ModPackageStore.ReleaseRequest(
                CreateArchive("Other"),
                null,
                "Fixture-Second-1.0.0"
            );

            var failure = await ExpectFailureAsync<ModPackageStore.RejectedSources>(() =>
                store.InstallReleasesAsync(
                    new[] { bundle, wrong },
                    Array.Empty<ThunderstorePackage>(),
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );
            Assert.That(failure.Requests, Is.EqualTo(new[] { wrong }));
            Assert.That(store.GetInstalled(), Is.Empty);
        }

        [Test]
        public async Task InstallReleasesAsync_MultipleExactArchives_ResolvesDependencyWithinBatchAsync()
        {
            var parent = CreateArchive("Parent");
            SetArchiveDependencies(parent, "Fixture-Child-1.0.0");
            var child = CreateArchive("Child");
            await store.InstallReleasesAsync(
                new[]
                {
                    new ModPackageStore.ReleaseRequest(parent, null, "Fixture-Parent-1.0.0"),
                    new ModPackageStore.ReleaseRequest(child, null, "Fixture-Child-1.0.0"),
                },
                Array.Empty<ThunderstorePackage>(),
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            Assert.That(
                store.GetInstalled().Select(item => item.ReleaseID),
                Is.EquivalentTo(new[] { "Fixture-Parent-1.0.0", "Fixture-Child-1.0.0" })
            );
        }

        [Test]
        public async Task InstallLocalAsync_MissingAcrossDependencyBranches_ReportsEveryMissingReleaseOnceAsync()
        {
            var child = CacheChildArchive(
                CreateArchive("Child"),
                "Child",
                "Fixture-Deep-1.0.0",
                "Fixture-Shared-1.0.0"
            );
            child.Latest.download_url = "https://thunderstore.io/fixture.zip";
            File.WriteAllText(store.Catalog.CachePath, "[" + JsonUtility.ToJson(child) + "]");
            var root = CreateArchive("Root");
            SetArchiveDependencies(
                root,
                "Fixture-Shared-1.0.0",
                "Fixture-Child-1.0.0",
                "Fixture-Other-2.0.0"
            );
            var error = await ExpectFailureAsync<ModPackageStore.DependencyUnavailable>(() =>
                store.InstallLocalAsync(root, Array.Empty<string>(), null, CancellationToken.None)
            );

            Assert.That(
                error.References,
                Is.EquivalentTo(
                    new[] { "Fixture-Deep-1.0.0", "Fixture-Shared-1.0.0", "Fixture-Other-2.0.0" }
                )
            );
        }

        [Test]
        public void GetRequiredPackages_MissingInstalledDependencies_ReportsEveryReleaseOnce()
        {
            var child = new InstalledModPackage
            {
                PackageID = "Team-Child",
                Version = "1.0.0",
                Dependencies = new[] { "Team-Missing-1.0.0", "Team-Shared-1.0.0" },
            };
            var root = new InstalledModPackage
            {
                PackageID = "Team-Root",
                Version = "1.0.0",
                Dependencies = new[] { "Team-Shared-1.0.0", child.ReleaseID },
            };
            var error = Assert.Throws<ModPackageStore.DependencyUnavailable>(() =>
                store.GetRequiredPackages(root, new[] { root, child })
            );

            Assert.That(
                error.References,
                Is.EquivalentTo(new[] { "Team-Missing-1.0.0", "Team-Shared-1.0.0" })
            );
        }

        [Test]
        public async Task InstallReleasesAsync_WrongNativeVersion_LeavesWholeBatchUninstalledAsync()
        {
            var first = CacheChildArchive(CreateArchive("First"), "First");
            var second = CreateArchive("Second");
            var targets = new[]
            {
                new ModPackageStore.ReleaseRequest(
                    first,
                    first.Latest,
                    new ContentPackDependency { ID = "First", Version = "1.0.0" }
                ),
                new ModPackageStore.ReleaseRequest(
                    second,
                    new ContentPackDependency { ID = "Second", Version = "2.0.0" }
                ),
            };
            await ExpectFailureAsync<ModPackageStore.RejectedSources>(() =>
                store.InstallReleasesAsync(
                    targets,
                    new[] { first },
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );
            Assert.That(store.GetInstalled(), Is.Empty);
        }

        [Test]
        public async Task InstallAsync_ParentAndChildPreparedTogether_RecordsTheCompleteParentChainAsync()
        {
            ThunderstorePackage ancestor = await ImportAsync("Ancestor", "1.0.0");
            await ImportAsync("Ancestor", "2.0.0");
            string parentArchive = CreateArchive("Parent");
            SetNativeParent(parentArchive, "Ancestor");
            SetArchiveDependencies(parentArchive, ancestor.full_name + "-1.0.0");
            ThunderstorePackage parent = CacheChildArchive(
                parentArchive,
                "Parent",
                ancestor.full_name + "-1.0.0"
            );
            string childArchive = CreateArchive("Child");
            SetNativeParent(childArchive, "Parent");
            ThunderstorePackage child = CacheChildArchive(
                childArchive,
                "Child",
                parent.full_name + "-1.0.0"
            );

            await InstallAsync(child, parent, ancestor);

            Assert.That(
                ContentInstallationRegistry
                    .Read(contentRoot)
                    .GetPackDependencies("Child", "1.0.0")
                    .Select(pack => (pack.ID, pack.Version)),
                Is.EqualTo(new[] { ("Parent", "1.0.0"), ("Ancestor", "1.0.0") })
            );
        }

        [Test]
        public async Task Uninstall_ChildParentChanged_UsesTheLiveParentDeclarationAsync()
        {
            await ImportAsync("Base");
            await ImportAsync("Other");
            string archive = CreateArchive("Child");
            SetNativeParent(archive, "Base");
            InstalledModPackage child = await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            string manifest = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                child.Content.Single().Folder,
                "pack.xml"
            );
            var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                manifest
            );
            definition.BasePackID = "Other";
            ContentDefinitionSerializer.Serialize(manifest, definition);
            InstalledModPackage oldParent = store
                .GetInstalled()
                .Single(package => package.Name == "Base");
            InstalledModPackage newParent = store
                .GetInstalled()
                .Single(package => package.Name == "Other");

            store.Uninstall(oldParent, Array.Empty<string>());

            Assert.That(store.GetInstalled().Any(package => package.Name == "Base"), Is.False);
            Assert.That(
                ContentPackLoader.CreatePackResolver(contentRoot, "Child").PackRootPaths.Last(),
                Is.EqualTo(
                    Path.Combine(
                        ContentFileResolver.ResolveModsRootPath(contentRoot),
                        newParent.Content.Single().Folder
                    )
                )
            );
        }

        [Test]
        public async Task InstallAsync_ParentBindingPreparedButPublishFails_RetainsOnlyPreviousBindingsAsync()
        {
            ThunderstorePackage older = await ImportAsync("Base", "1.0.0");
            await ImportAsync("Base", "2.0.0");
            string archive = CreateArchive("Child");
            SetNativeParent(archive, "Base");
            ThunderstorePackage child = CacheChildArchive(
                archive,
                "Child",
                older.full_name + "-1.0.0"
            );
            await ExpectFailureAsync<IOException>(() =>
                store.InstallAsync(
                    child,
                    child.Latest,
                    new[] { older, child },
                    Array.Empty<string>(),
                    (message, _) =>
                    {
                        if (message != "Installing prepared packages")
                            return;
                        string staged = Directory
                            .EnumerateFiles(
                                Path.GetDirectoryName(store.Catalog.CachePath),
                                "pack.xml",
                                SearchOption.AllDirectories
                            )
                            .Select(Path.GetDirectoryName)
                            .Single(path =>
                                Path.GetFileName(Path.GetDirectoryName(path)) == "payload"
                            );
                        string mods = ContentFileResolver.ResolveModsRootPath(contentRoot);
                        Directory.CreateDirectory(mods);
                        File.WriteAllText(
                            Path.Combine(mods, Path.GetFileName(staged)),
                            "Blocked destination"
                        );
                    },
                    CancellationToken.None
                )
            );

            store.RecoverInterruptedInstallations();
            Assert.That(store.GetInstalled().Any(package => package.Name == "Child"), Is.False);
            Assert.That(
                ContentInstallationRegistry.Read(contentRoot).GetPackDependencies("Child", "1.0.0"),
                Is.Null
            );
        }

        [Test, Combinatorial]
        public async Task InstallAsync_AllReleaseInstallationOrders_PreservesExactDependencyAndOtherVersionsAsync(
            [Values("1.0.7", "1.0.8")] string required,
            [Values(0, 1, 2, 3, 4, 5)] int order,
            [Values("matching", "different", "shared")] string nativeMapping
        )
        {
            ThunderstorePackage older = await ImportAsync(
                "Dependency",
                "1.0.7",
                nativeMapping == "matching" ? "1.0.7" : "3.0.0"
            );
            ThunderstorePackage newer = await ImportAsync(
                "Dependency",
                "1.0.8",
                nativeMapping == "matching" ? "1.0.8"
                    : nativeMapping == "shared" ? "3.0.0"
                    : "4.0.0"
            );
            ThunderstorePackage parent = await ImportAsync("Parent");
            foreach (InstalledModPackage installed in store.GetInstalled().Reverse())
                store.Uninstall(installed, Array.Empty<string>());
            parent.Latest.dependencies = new[] { older.full_name + "-" + required };
            var catalog = new[] { older, newer, parent };
            int[][] orders =
            {
                new[] { 0, 1, 2 },
                new[] { 0, 2, 1 },
                new[] { 1, 0, 2 },
                new[] { 1, 2, 0 },
                new[] { 2, 0, 1 },
                new[] { 2, 1, 0 },
            };

            foreach (int index in orders[order])
                await store.InstallAsync(
                    catalog[index],
                    catalog[index].Latest,
                    catalog,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                );

            var inventory = store.GetInstalled();
            Assert.That(
                inventory.Select(item => item.ReleaseID),
                Is.EquivalentTo(
                    new[]
                    {
                        older.full_name + "-1.0.7",
                        newer.full_name + "-1.0.8",
                        parent.full_name + "-1.0.0",
                    }
                )
            );
            InstalledModPackage installedParent = inventory.Single(item => item.Name == "Parent");
            Assert.That(
                store.GetRequiredPackages(installedParent).Select(item => item.ReleaseID),
                Is.EqualTo(new[] { older.full_name + "-" + required, installedParent.ReleaseID })
            );
            Assert.That(
                inventory
                    .SelectMany(item => item.Content)
                    .All(content =>
                        File.Exists(
                            Path.Combine(
                                ContentFileResolver.ResolveModsRootPath(contentRoot),
                                content.Folder,
                                "pack.xml"
                            )
                        )
                    ),
                Is.True
            );
        }

        [Test]
        public void GetRequiredPackages_ProvidedInventory_ResolvesTheSuppliedSnapshot()
        {
            var dependency = new InstalledModPackage
            {
                PackageID = "Fixture-Dependency",
                Name = "Dependency",
                Version = "1.0.7",
            };
            var parent = new InstalledModPackage
            {
                PackageID = "Fixture-Parent",
                Name = "Parent",
                Version = "2.0.0",
                Dependencies = new[] { dependency.ReleaseID },
            };

            var result = store.GetRequiredPackages(parent, new[] { dependency, parent });

            Assert.That(result, Is.EqualTo(new[] { dependency, parent }));
            Assert.That(store.GetInstalled(), Is.Empty);
        }

        [TestCase("Other", "1.0.0")]
        [TestCase("Required", "9.0.0")]
        public async Task InstallAsync_UnrelatedRecoveryRelease_LeavesInstallationUntouchedAsync(
            string id,
            string version
        )
        {
            ThunderstorePackage listing = await ImportAsync("Required");
            string before = File.ReadAllText(PayloadPath("Required"));

            await ExpectFailureAsync<InvalidDataException>(() =>
                store.InstallAsync(
                    listing,
                    listing.Latest,
                    new[] { listing },
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None,
                    new ContentPackDependency { ID = id, Version = version }
                )
            );

            Assert.That(File.ReadAllText(PayloadPath("Required")), Is.EqualTo(before));
            Assert.That(store.GetInstalled().Single().Local, Is.True);
        }

        [TestCase("1.0.7")]
        [TestCase(null)]
        public async Task InstallAsync_RecoveryUsesNativeVersion_InstallsMatchingReleaseAsync(
            string requiredVersion
        )
        {
            ThunderstorePackage listing = await ImportAsync("Required", "2.0.0", "1.0.7");

            await store.InstallAsync(
                listing,
                listing.Latest,
                new[] { listing },
                Array.Empty<string>(),
                null,
                CancellationToken.None,
                new ContentPackDependency { ID = "Required", Version = requiredVersion }
            );

            InstalledModPackage installed = store.GetInstalled().Single();
            Assert.That(installed.Version, Is.EqualTo("2.0.0"));
            Assert.That(installed.Content.Single().Version, Is.EqualTo("1.0.7"));
            Assert.That(installed.Local, Is.False);
        }

        [Test]
        public async Task InstallAsync_RequirementProvidedByDependency_AcceptsExactDependencyAsync()
        {
            ThunderstorePackage dependency = await ImportAsync("Required");
            ThunderstorePackage parent = await ImportAsync("Parent");
            parent.Latest.dependencies = new[] { dependency.full_name + "-1.0.0" };

            await store.InstallAsync(
                parent,
                parent.Latest,
                new[] { dependency, parent },
                Array.Empty<string>(),
                null,
                CancellationToken.None,
                new ContentPackDependency { ID = "Required", Version = "1.0.0" }
            );

            Assert.That(
                store.GetInstalled().Single(package => package.Name == "Parent").Local,
                Is.False
            );
            Assert.That(File.Exists(PayloadPath("Required")), Is.True);
        }

        [Test]
        public async Task GetAvailablePackages_CatalogOmitsRecordedRelease_RetainsItsExactDownloadIdentityAsync()
        {
            ThunderstorePackage listing = await ImportAsync("Required", "2.0.0", "1.0.7");
            await InstallAsync(listing);

            ThunderstorePackage source = store.GetAvailablePackages().Single();

            Assert.That(source.full_name, Is.EqualTo(listing.full_name));
            Assert.That(source.Latest.version_number, Is.EqualTo("2.0.0"));
            Assert.That(
                source.Latest.download_url,
                Is.EqualTo("https://thunderstore.io/package/download/Fixture/Required/2.0.0/")
            );
            Assert.That(
                store.FindPackSources("Required", "1.0.7").Single().Version,
                Is.EqualTo("2.0.0")
            );
            Assert.That(store.FindPackSources("Required", "2.0.0"), Is.Empty);
        }

        [Test]
        public async Task GetAvailablePackages_RecordedOlderRelease_KeepsCatalogMetadataAndBothVersionsAsync()
        {
            ThunderstorePackage listing = await ImportAsync("Required");
            string archives = Path.Combine(
                Path.GetDirectoryName(store.Catalog.CachePath),
                "archives"
            );
            string cached = Directory.EnumerateFiles(archives, "*.zip").Single();
            listing.full_name = "Fixture-Required";
            using (var hash = System.Security.Cryptography.SHA256.Create())
            {
                string key = BitConverter
                    .ToString(
                        hash.ComputeHash(
                            Encoding.UTF8.GetBytes(
                                listing.full_name + "\0" + listing.Latest.version_number
                            )
                        )
                    )
                    .Replace("-", string.Empty);
                File.Copy(cached, Path.Combine(archives, key + ".zip"));
            }
            await InstallAsync(listing);
            listing.versions[0].version_number = "1.0.1";
            listing.versions[0].description = "New release";
            listing.versions[0].download_url = "https://thunderstore.io/fixture.zip";
            listing.is_deprecated = true;
            File.WriteAllText(store.Catalog.CachePath, "[" + JsonUtility.ToJson(listing) + "]");
            var reopened = new ModPackageStore(contentRoot, new ThunderstoreClient());

            ThunderstorePackage result = reopened.GetAvailablePackages().Single();

            Assert.That(
                result.versions.Select(release => release.version_number),
                Is.EqualTo(new[] { "1.0.1", "1.0.0" })
            );
            Assert.That(result.Latest.description, Is.EqualTo("New release"));
            Assert.That(result.is_deprecated, Is.True);
            Assert.That(reopened.Catalog.Read().Single().versions.Length, Is.EqualTo(1));
        }

        [Test]
        public async Task InstallLocalAsync_DependencyMissingFromCatalog_IdentifiesReleaseAndDoesNotInstallAsync()
        {
            string archive = CreateArchive("ParentZip");
            SetArchiveDependencies(archive, "Fixture-Missing-1.0.7");
            var failure = await ExpectFailureAsync<ModPackageStore.DependencyUnavailable>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            Assert.That(failure.Reference, Is.EqualTo("Fixture-Missing-1.0.7"));
            Assert.That(store.GetInstalled(), Is.Empty);
        }

        [Test]
        public async Task FindPackSources_LocalArchive_DoesNotGuessCommunityIdentityAsync()
        {
            await ImportAsync("Required");

            Assert.That(store.FindPackSources("Required", "1.0.0"), Is.Empty);
            Assert.That(store.GetAvailablePackages(), Is.Empty);
        }

        [Test]
        public async Task InstallLocalAsync_ArchiveRequiresMissingDependency_RepairsItFromRecordedSourceAsync()
        {
            ThunderstorePackage dependency = await ImportAsync("Dependency");
            await InstallAsync(dependency);
            File.Delete(PayloadPath("Dependency"));
            string archive = CreateArchive("ParentZip");
            SetArchiveDependencies(archive, dependency.full_name + "-1.0.0");

            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            Assert.That(
                File.ReadAllText(PayloadPath("Dependency")),
                Is.EqualTo("Original payload")
            );
            Assert.That(
                store.GetInstalled().Single(package => package.Name == "ParentZip").Dependencies,
                Is.EqualTo(new[] { dependency.full_name + "-1.0.0" })
            );
        }

        [Test]
        public async Task InstallLocalAsync_DependencyHasLocalEdits_RetainsEditsAndDoesNotInstallParentAsync()
        {
            ThunderstorePackage dependency = await ImportAsync("Dependency");
            await InstallAsync(dependency);
            File.WriteAllText(PayloadPath("Dependency"), "Local changes");
            string archive = CreateArchive("ParentZip");
            SetArchiveDependencies(archive, dependency.full_name + "-1.0.0");

            await ExpectFailureAsync<ModPackageStore.InstallationConflict>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            Assert.That(File.ReadAllText(PayloadPath("Dependency")), Is.EqualTo("Local changes"));
            Assert.That(
                store.GetInstalled().Select(package => package.Name),
                Is.EqualTo(new[] { "Dependency" })
            );
        }

        [Test]
        public async Task InstallLocalAsync_WrongRecoveryPack_DoesNotInstallArchiveAsync()
        {
            string archive = CreateArchive("Wrong");

            await ExpectFailureAsync<InvalidDataException>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None,
                    new ContentPackDependency { ID = "Required", Version = "1.0.0" }
                )
            );

            Assert.That(store.GetInstalled(), Is.Empty);
        }

        [Test]
        public async Task InstallLocalAsync_AddOnUsesRequiredPackID_DoesNotTreatItAsAGamePackAsync()
        {
            string archive = CreateArchive("Pretender");
            using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Update))
            {
                zip.GetEntry("pack.xml").Delete();
                using var writer = new StreamWriter(zip.CreateEntry("pack.xml").Open());
                writer.Write(
                    "<ContentPackage Type=\"Mod\"><ID>Pretender</ID><DisplayName>Pretender</DisplayName><Version>1.0.0</Version><BasePackID>basis</BasePackID><BasePackVersion>1.0.0</BasePackVersion></ContentPackage>"
                );
            }

            await ExpectFailureAsync<InvalidDataException>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None,
                    new ContentPackDependency { ID = "Pretender", Version = "1.0.0" }
                )
            );

            Assert.That(store.GetInstalled(), Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GetCompatibilityError_BaseReleaseRetained_UsesTheSameAvailabilityAsTheLoader(
            bool managed
        )
        {
            string parent = WritePackCopy("Base", "base", "1.0.0");
            string retained = managed
                ? Path.Combine(
                    ContentInstallationRegistry.GetStateRoot(contentRoot),
                    "retained",
                    "base"
                )
                : Path.Combine(
                    ContentFileResolver.ResolveModsRootPath(contentRoot),
                    ".versions",
                    "base"
                );
            Directory.CreateDirectory(Path.GetDirectoryName(retained));
            Directory.Move(parent, retained);
            string mod = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                "dependent"
            );
            Directory.CreateDirectory(mod);
            File.WriteAllText(
                Path.Combine(mod, "mod.xml"),
                "<ContentModDefinition><ID>dependent</ID><DisplayName>Dependent</DisplayName><Version>1.0.0</Version><BasePackID>base</BasePackID><BasePackVersion>1.0.0</BasePackVersion></ContentModDefinition>"
            );
            var installed = store.GetInstalled().Single();

            Assert.That(
                ContentPackLoader.CreatePackResolver(contentRoot, "base", "1.0.0").PackRootPath,
                Is.EqualTo(retained)
            );
            Assert.That(store.GetCompatibilityError(installed), Is.Null);
        }

        [Test]
        public void GetCompatibilityError_SeveralMissingParents_ListsEachExactReleaseOnce()
        {
            var ids = new[] { "one", "two", "three" };
            string root = ContentFileResolver.ResolveModsRootPath(contentRoot);
            foreach (string id in ids)
            {
                string directory = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
                string parent = id == "two" ? "other" : "shared";
                File.WriteAllText(
                    Path.Combine(directory, "pack.xml"),
                    $"<ContentPackage Type='Mod'><ID>{id}</ID><DisplayName>{id}</DisplayName><Version>1.0.0</Version><BasePackID>{parent}</BasePackID><BasePackVersion>2.0.0</BasePackVersion></ContentPackage>"
                );
            }
            var bundle = new InstalledModPackage
            {
                Name = "Bundle",
                Version = "1.0.0",
                Content = ids.Select(id => new InstalledModContent
                    {
                        ID = id,
                        Folder = id,
                        Version = "1.0.0",
                    })
                    .ToArray(),
            };
            var failure = store.GetCompatibilityError(bundle) as ContentPackNotFoundException;
            Assert.That(
                failure?.MissingPacks.Select(p => (p.ID, p.Version)),
                Is.EquivalentTo(new[] { ("shared", "2.0.0"), ("other", "2.0.0") })
            );
        }

        [Test]
        public void GetCompatibilityError_MissingNativeParent_IdentifiesRequiredRelease()
        {
            string path = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                "dependent"
            );
            Directory.CreateDirectory(path);
            File.WriteAllText(
                Path.Combine(path, "pack.xml"),
                "<ContentPackage Type=\"Mod\"><ID>dependent</ID><DisplayName>Dependent</DisplayName><Version>2.0.0</Version><BasePackID>required</BasePackID><BasePackVersion>1.0.7</BasePackVersion></ContentPackage>"
            );
            var installed = new InstalledModPackage
            {
                Name = "Dependent",
                Version = "2.0.0",
                Content = new[]
                {
                    new InstalledModContent
                    {
                        ID = "dependent",
                        Folder = "dependent",
                        Version = "2.0.0",
                        BasePackID = "required",
                        BasePackVersion = "1.0.7",
                    },
                },
            };

            var failure = store.GetCompatibilityError(installed) as ContentPackNotFoundException;

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure.PackID, Is.EqualTo("required"));
            Assert.That(failure.RequiredVersion, Is.EqualTo("1.0.7"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task GetCompatibilityError_PinnedNativeParentMissing_PreservesExactRequiredVersionAsync(
            bool newerInstalled
        )
        {
            if (newerInstalled)
                await ImportAsync("Required", "1.0.8");
            string archive = CreateArchive("Dependent");
            using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Update))
            {
                zip.GetEntry("pack.xml").Delete();
                using var writer = new StreamWriter(zip.CreateEntry("pack.xml").Open());
                writer.Write(
                    "<ContentPack><ID>Dependent</ID><DisplayName>Dependent</DisplayName><Version>1.0.0</Version><BasePackID>Required</BasePackID><InheritedPacks><Pack ID=\"Required\" Version=\"1.0.7\" /></InheritedPacks></ContentPack>"
                );
            }
            InstalledModPackage installed = await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            var failure = store.GetCompatibilityError(installed) as ContentPackNotFoundException;

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure.PackID, Is.EqualTo("Required"));
            Assert.That(failure.RequiredVersion, Is.EqualTo("1.0.7"));
        }

        [Test]
        public async Task InstallLocalAsync_DistributionChangesWithoutNativeChanges_SharesNativeFilesAsync()
        {
            await ImportAsync("Shared");
            string original = PayloadPath("Shared");
            string archive = CreateArchive("Shared", "1.0.1", "1.0.0");

            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            Assert.That(PayloadPath("Shared", "1.0.1"), Is.EqualTo(original));
            Assert.That(
                ContentPackLoader
                    .DiscoverPackReleases(contentRoot)
                    .Count(pack => pack.ID == "Shared"),
                Is.EqualTo(1)
            );
            InstalledModPackage first = store
                .GetInstalled()
                .Single(item => item.Version == "1.0.0");
            store.Uninstall(first, Array.Empty<string>());
            Assert.That(File.ReadAllText(original), Is.EqualTo("Original payload"));
            Assert.That(store.GetInstalled().Single().Version, Is.EqualTo("1.0.1"));
        }

        [Test]
        public async Task InstallLocalAsync_SameNativeReleaseWithDifferentFiles_PreservesExistingFilesAsync()
        {
            await ImportAsync("Shared");
            string archive = CreateArchive("Shared", "1.0.1", "1.0.0");
            using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Update))
            {
                zip.GetEntry("payload.txt").Delete();
                using var writer = new StreamWriter(zip.CreateEntry("payload.txt").Open());
                writer.Write("Changed payload");
            }

            await ExpectFailureAsync<ModPackageStore.InstallationConflict>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            Assert.That(File.ReadAllText(PayloadPath("Shared")), Is.EqualTo("Original payload"));
            Assert.That(store.GetInstalled().Count, Is.EqualTo(1));
        }

        [Test]
        public async Task InstallAsync_ExistingFolderUsesLegacyName_RepairsWithoutMovingItAsync()
        {
            ThunderstorePackage listing = await ImportAsync("Legacy");
            string existing = Path.GetDirectoryName(PayloadPath("Legacy"));
            string mods = Path.GetDirectoryName(existing);
            string legacy = Path.Combine(mods, "Legacy");
            string registry = Path.Combine(
                Path.GetDirectoryName(store.Catalog.CachePath),
                "installed.json"
            );
            File.WriteAllText(
                registry,
                File.ReadAllText(registry).Replace(Path.GetFileName(existing), "Legacy")
            );
            Directory.Move(existing, legacy);
            File.Delete(Path.Combine(legacy, "payload.txt"));

            await InstallAsync(listing);

            Assert.That(Path.GetDirectoryName(PayloadPath("Legacy")), Is.EqualTo(legacy));
            Assert.That(File.ReadAllText(PayloadPath("Legacy")), Is.EqualTo("Original payload"));
            Assert.That(Directory.Exists(existing), Is.False);
        }

        [TestCase("<ContentPack />")]
        [TestCase(
            "<ContentPack xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:nil=\"true\" />"
        )]
        public void GetInstalled_UnreadableLocalManifest_KeepsOtherPackagesAvailable(string xml)
        {
            string root = ContentFileResolver.ResolveModsRootPath(contentRoot);
            string invalid = Path.Combine(root, "Broken");
            string valid = Path.Combine(root, "Valid");
            Directory.CreateDirectory(invalid);
            Directory.CreateDirectory(valid);
            File.WriteAllText(Path.Combine(invalid, "pack.xml"), xml);
            File.WriteAllText(
                Path.Combine(valid, "pack.xml"),
                "<ContentPack><ID>valid</ID><Version>1.0.0</Version><DisplayName>Valid</DisplayName></ContentPack>"
            );

            var installed = store.GetInstalled();

            Assert.That(installed.Count, Is.EqualTo(2));
            Assert.That(
                installed.Single(item => item.Name == "Broken").Description,
                Does.Contain("could not be read")
            );
            Assert.That(
                installed.Single(item => item.Name == "Valid").Content.Single().ID,
                Is.EqualTo("valid")
            );
        }

        [Test]
        public void GetCompatibilityIssue_ManifestBecomesNull_ReturnsIssue()
        {
            string root = ContentFileResolver.ResolveModsRootPath(contentRoot);
            string local = Path.Combine(root, "Edited");
            Directory.CreateDirectory(local);
            File.WriteAllText(
                Path.Combine(local, "pack.xml"),
                "<ContentPack xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:nil=\"true\" />"
            );
            var package = new InstalledModPackage
            {
                Content = new[]
                {
                    new InstalledModContent
                    {
                        Folder = "Edited",
                        ID = "edited",
                        Version = "1.0.0",
                        IsPack = true,
                    },
                },
            };

            Assert.That(store.GetCompatibilityIssue(package), Is.Not.Empty);
        }

        [Test]
        public async Task RecoverInterruptedInstallations_UnchangedReceiptDuringDependencyRepair_RestoresPreviousFilesAsync()
        {
            await InstallDependencyPairAsync();
            string state = Path.GetDirectoryName(store.Catalog.CachePath);
            string registry = File.ReadAllText(Path.Combine(state, "installed.json"));
            string transaction = Path.Combine(state, "transactions", "interrupted-repair");
            string backup = new string('A', 64);
            Directory.CreateDirectory(Path.Combine(transaction, "previous"));
            Directory.Move(
                Path.GetDirectoryName(PayloadPath("Dependency")),
                Path.Combine(transaction, "previous", backup)
            );
            var journal = new RecoveryJournal
            {
                PreviousRegistry = registry,
                NextRegistry = registry,
                RetainPrevious = false,
                Changes = new[]
                {
                    new RecoveryChange
                    {
                        Folder = Path.GetFileName(Path.GetDirectoryName(PayloadPath("Dependency"))),
                        Backup = backup,
                        HadPrevious = true,
                    },
                    new RecoveryChange
                    {
                        Folder = Path.GetFileName(Path.GetDirectoryName(PayloadPath("Parent"))),
                        Backup = new string('B', 64),
                        HadPrevious = true,
                    },
                },
            };
            File.WriteAllText(
                Path.Combine(transaction, "pending.json"),
                JsonUtility.ToJson(journal)
            );

            store.RecoverInterruptedInstallations();

            Assert.That(
                File.ReadAllText(PayloadPath("Dependency")),
                Is.EqualTo("Original payload")
            );
            Assert.That(File.ReadAllText(PayloadPath("Parent")), Is.EqualTo("Original payload"));
            Assert.That(store.GetInstalled().Count, Is.EqualTo(2));
            Assert.That(Directory.Exists(transaction), Is.False);
        }

        [Test]
        public void RecoverInterruptedInstallations_UnjournaledPreviousFiles_ArePreservedOutsideStaging()
        {
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            string transaction = Path.Combine(state, "transactions", "stranded");
            string previous = Path.Combine(transaction, "previous", new string('B', 64));
            Directory.CreateDirectory(previous);
            string file = Path.Combine(previous, "notes.txt");
            File.WriteAllText(file, "only remaining copy");

            Assert.That(store.PreviewStorageCleanup().BackupCount, Is.Zero);
            Assert.That(File.Exists(file), Is.True);
            store.RecoverInterruptedInstallations();
            store.CleanStorage(store.PreviewStorageCleanup());

            Assert.That(Directory.Exists(transaction), Is.False);
            string preserved = Directory
                .GetFiles(Path.Combine(state, "removed"), "notes.txt", SearchOption.AllDirectories)
                .Single();
            Assert.That(File.ReadAllText(preserved), Is.EqualTo("only remaining copy"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task RecoverInterruptedInstallations_RetainedReleaseSwap_LeavesComparisonForCleanupAsync(
            bool displaced
        )
        {
            (string backup, string retained, string cache) = await PrepareDuplicateBackupAsync();
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            string transaction = Path.Combine(
                state,
                "transactions",
                Path.GetFileName(Path.GetDirectoryName(backup))
            );
            string previous = Path.Combine(transaction, "previous");
            Directory.CreateDirectory(previous);
            string hash = new string('B', 64);
            Directory.Move(displaced ? retained : backup, Path.Combine(previous, hash));
            RecoveryJournal journal = new()
            {
                PreviousRegistry = "before uninstall",
                NextRegistry = File.ReadAllText(Path.Combine(state, "installed.json")),
                RetainPrevious = true,
                Changes = new[]
                {
                    new RecoveryChange
                    {
                        Folder = Path.GetFileName(backup),
                        Backup = hash,
                        HadPrevious = true,
                        RetainedRelease = Path.GetFileName(retained),
                    },
                },
            };
            File.WriteAllText(
                Path.Combine(transaction, "pending.json"),
                JsonUtility.ToJson(journal)
            );

            Assert.Throws<InvalidOperationException>(() => store.PreviewStorageCleanup());
            Assert.That(File.Exists(cache), Is.True);
            Assert.That(Directory.Exists(Path.Combine(previous, hash)), Is.True);
            store.RecoverInterruptedInstallations();

            Assert.That(Directory.Exists(transaction), Is.False);
            Assert.That(
                File.ReadAllText(Path.Combine(retained, "payload.txt")),
                Is.EqualTo("Original payload")
            );
            Assert.That(Directory.Exists(backup), Is.True);
            Assert.That(store.PreviewStorageCleanup().BackupCount, Is.EqualTo(1));
        }

        [Test]
        public async Task InstallLocalAsync_RepairWithReadOnlyPreviousFile_CompletesAndAllowsNextInstallAsync()
        {
            string archive = CreateArchive("Example");
            await InstallFixtureAsync(archive);
            string payload = PayloadPath("Example");
            File.Delete(Path.Combine(Path.GetDirectoryName(payload), "second.txt"));
            try
            {
                File.SetAttributes(payload, FileAttributes.ReadOnly);

                InstalledModPackage repaired = await InstallFixtureAsync(archive);
                Assert.That(store.GetCompatibilityIssue(repaired), Is.Null.Or.Empty);
                store.RecoverInterruptedInstallations();
                await ImportAsync("Other");

                Assert.That(store.GetInstalled().Count, Is.EqualTo(2));
                Assert.That(
                    File.ReadAllText(Path.Combine(Path.GetDirectoryName(payload), "second.txt")),
                    Is.EqualTo("Second file")
                );
            }
            finally
            {
                RestorePayloadAttributes();
            }
        }

        [Test]
        public async Task InstallAsync_RepairLeavesPackageMetadataUnchanged_PublishesDistinctCommitIdentityAsync()
        {
            ThunderstorePackage package = await ImportAsync("Root");
            File.Delete(PayloadPath("Root"));
            await InstallAsync(package);
            string path = Path.Combine(
                Path.GetDirectoryName(store.Catalog.CachePath),
                "installed.json"
            );
            string previous = File.ReadAllText(path);
            File.Delete(PayloadPath("Root"));

            await InstallAsync(package);

            Assert.That(File.ReadAllText(PayloadPath("Root")), Is.EqualTo("Original payload"));
            Assert.That(
                File.ReadAllText(path),
                Is.Not.EqualTo(previous),
                "Recovery must distinguish a completed repair from its initial state."
            );
        }

        [Test]
        public async Task InstallAsync_DeepArtworkPath_RestoresArtworkFromCachedReleaseAsync()
        {
            const string name = "DeepArtwork";
            const string artwork = "Factions/Alliance/Missions/Abduction/encyclopedia.png";
            const string nativeFolder = "Content/Packs/DeepArtwork/";
            const string artworkData = "Fixture artwork";
            string archivePath = Path.Combine(folder, "deep-artwork.zip");
            using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                using (var manifest = new StreamWriter(archive.CreateEntry("manifest.json").Open()))
                    manifest.Write("{\"name\":\"DeepArtwork\",\"version_number\":\"1.0.0\"}");
                using (
                    var pack = new StreamWriter(
                        archive.CreateEntry(nativeFolder + "pack.xml").Open()
                    )
                )
                    pack.Write(
                        "<ContentPack><ID>DeepArtwork</ID><DisplayName>DeepArtwork</DisplayName><Version>1.0.0</Version></ContentPack>"
                    );
                using var image = new StreamWriter(
                    archive.CreateEntry(nativeFolder + artwork).Open()
                );
                image.Write(artworkData);
            }
            await store.InstallLocalAsync(
                archivePath,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            InstalledModPackage receipt = store.GetInstalled().Single();
            var package = new ThunderstorePackage
            {
                name = name,
                owner = "Fixture",
                full_name = receipt.PackageID,
                versions = new[]
                {
                    new ThunderstorePackageVersion
                    {
                        version_number = receipt.Version,
                        file_size = new FileInfo(archivePath).Length,
                        dependencies = Array.Empty<string>(),
                    },
                },
            };
            string installedImage = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                receipt.Content.Single().Folder,
                artwork
            );
            File.Delete(installedImage);

            await InstallAsync(package);

            Assert.That(File.ReadAllText(installedImage), Is.EqualTo(artworkData));
        }

        [Test]
        public async Task InstallAsync_InstalledDependentPinsOldVersion_RetainsBothReleasesAsync()
        {
            var (dependency, parent) = await InstallDependencyPairAsync();
            string oldPayload = PayloadPath("Dependency");
            ThunderstorePackage update = await ImportAsync("Dependency", "1.0.1");

            await InstallAsync(update, parent);

            Assert.That(
                store.GetInstalled().Count(item => item.PackageID == dependency.full_name),
                Is.EqualTo(2)
            );
            Assert.That(File.ReadAllText(oldPayload), Is.EqualTo("Original payload"));
            Assert.That(
                store
                    .GetRequiredPackages(store.GetInstalled().Single(item => item.Name == "Parent"))
                    .Single(item => item.Name == "Dependency")
                    .Version,
                Is.EqualTo("1.0.0")
            );
            Assert.That(PayloadPath("Dependency", "1.0.1"), Is.Not.EqualTo(oldPayload));
        }

        [Test]
        public async Task InstallAsync_NewerDependencyAlreadyInstalled_InstallsExactRequiredReleaseAsync()
        {
            ThunderstorePackage newest = await ImportAsync("Dependency", "1.0.1");
            string archive = CreateArchive("Dependency");
            var dependency = new ThunderstorePackage
            {
                name = "Dependency",
                owner = "Fixture",
                full_name = newest.full_name,
                versions = new[]
                {
                    new ThunderstorePackageVersion
                    {
                        version_number = "1.0.0",
                        file_size = new FileInfo(archive).Length,
                        download_url = "http://not-a-download.invalid/fixture.zip",
                    },
                },
            };
            string cache = Directory
                .EnumerateFiles(
                    Path.GetDirectoryName(store.Catalog.CachePath),
                    "*.zip",
                    SearchOption.AllDirectories
                )
                .Single();
            using var hash = System.Security.Cryptography.SHA256.Create();
            string key = BitConverter
                .ToString(
                    hash.ComputeHash(Encoding.UTF8.GetBytes(dependency.full_name + "\0" + "1.0.0"))
                )
                .Replace("-", string.Empty);
            File.Copy(archive, Path.Combine(Path.GetDirectoryName(cache), key + ".zip"));
            ThunderstorePackage parent = await ImportAsync("Parent");
            parent.Latest.dependencies = new[] { dependency.full_name + "-1.0.0" };

            await InstallAsync(parent, dependency);

            Assert.That(
                store.GetInstalled().Count(item => item.Name == "Dependency"),
                Is.EqualTo(2)
            );
            Assert.That(File.Exists(PayloadPath("Dependency", "1.0.0")), Is.True);
        }

        [Test]
        public async Task Uninstall_OlderReleaseRequired_LeavesBothReleasesInstalledAsync()
        {
            await InstallDependencyPairAsync();
            await ImportAsync("Dependency", "1.0.1");
            InstalledModPackage older = store
                .GetInstalled()
                .Single(item => item.Name == "Dependency" && item.Version == "1.0.0");

            Assert.Throws<ModPackageStore.DependencyConflict>(() =>
                store.Uninstall(older, Array.Empty<string>())
            );

            Assert.That(
                store.GetInstalled().Count(item => item.Name == "Dependency"),
                Is.EqualTo(2)
            );
        }

        [Test]
        public async Task Uninstall_UnreferencedNewerRelease_KeepsRequiredOlderReleaseAsync()
        {
            await InstallDependencyPairAsync();
            await ImportAsync("Dependency", "1.0.1");
            InstalledModPackage newer = store
                .GetInstalled()
                .Single(item => item.Name == "Dependency" && item.Version == "1.0.1");

            store.Uninstall(newer, Array.Empty<string>());

            Assert.That(File.Exists(PayloadPath("Dependency")), Is.True);
            Assert.That(
                store.GetInstalled().Single(item => item.Name == "Dependency").Version,
                Is.EqualTo("1.0.0")
            );
        }

        [Test]
        public async Task InstallLocalAsync_UnversionedChildPack_KeepsItsExistingParentReleaseAsync()
        {
            string original = WritePackCopy("Original", "Dependency", "1.0.0");
            WritePackCopy("Child", "Child", "1.0.0", "Dependency");

            await ImportAsync("Dependency", "1.0.1");

            ContentFileResolver resolver = ContentPackLoader.CreatePackResolver(
                contentRoot,
                "Child",
                "1.0.0"
            );
            Assert.That(resolver.PackRootPaths[1], Is.EqualTo(original));
            Assert.That(
                ContentPackLoader
                    .CreatePackResolver(contentRoot, "Dependency", "1.0.1")
                    .PackRootPath,
                Is.Not.EqualTo(original)
            );
        }

        [Test]
        public async Task InstallAsync_PartiallyMissingDependency_RestoresMissingFilesAsync()
        {
            var (dependency, parent) = await InstallDependencyPairAsync();
            File.Delete(PayloadPath("Dependency"));

            await InstallAsync(parent, dependency);

            Assert.AreEqual("Original payload", File.ReadAllText(PayloadPath("Dependency")));
            Assert.AreEqual(2, store.GetInstalled().Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task InstallAsync_LocallyEditedDependency_PreservesEditsAsync(bool missingFile)
        {
            var (dependency, parent) = await InstallDependencyPairAsync();
            File.WriteAllText(PayloadPath("Dependency"), "Local changes");
            if (missingFile)
                File.Delete(
                    Path.Combine(Path.GetDirectoryName(PayloadPath("Dependency")), "second.txt")
                );

            await ExpectFailureAsync<InvalidOperationException>(() =>
                InstallAsync(parent, dependency)
            );

            Assert.AreEqual("Local changes", File.ReadAllText(PayloadPath("Dependency")));
        }

        [Test]
        public async Task InstallAsync_AdditionalLocalFile_PreservesFileAndBlocksReplacementAsync()
        {
            var (dependency, parent) = await InstallDependencyPairAsync();
            string extra = Path.Combine(
                Path.GetDirectoryName(PayloadPath("Dependency")),
                "custom.txt"
            );
            File.WriteAllText(extra, "Keep this");

            await ExpectFailureAsync<InvalidOperationException>(() =>
                InstallAsync(parent, dependency)
            );

            Assert.AreEqual("Keep this", File.ReadAllText(extra));
        }

        [Test]
        public async Task InstallAsync_ProtectedIncompleteDependency_LeavesInstallationUntouchedAsync()
        {
            var (dependency, parent) = await InstallDependencyPairAsync();
            File.Delete(PayloadPath("Dependency"));

            await ExpectFailureAsync<InvalidOperationException>(() =>
                store.InstallAsync(
                    parent,
                    parent.Latest,
                    new[] { dependency, parent },
                    new[] { "Dependency" },
                    null,
                    CancellationToken.None
                )
            );

            Assert.IsFalse(File.Exists(PayloadPath("Dependency")));
            Assert.AreEqual("Original payload", File.ReadAllText(PayloadPath("Parent")));
        }

        [Test]
        public async Task InstallAsync_CorruptCacheWithMatchingSize_DiscardsCacheBeforeFreshDownloadAsync()
        {
            ThunderstorePackage package = await ImportAsync("Sample");
            string cache = Directory
                .GetFiles(
                    Path.GetDirectoryName(store.Catalog.CachePath),
                    "*.zip",
                    SearchOption.AllDirectories
                )
                .Single();
            byte[] corrupt = new byte[new FileInfo(cache).Length];
            File.WriteAllBytes(cache, corrupt);

            await ExpectFailureAsync<InvalidDataException>(() => InstallAsync(package));

            Assert.IsFalse(File.Exists(cache));
            Assert.AreEqual("Original payload", File.ReadAllText(PayloadPath("Sample")));
        }

        [Test]
        public async Task InstallAsync_CanceledBeforePreparation_RetainsCachedArchiveAsync()
        {
            ThunderstorePackage package = await ImportAsync("Sample");
            string cache = Directory
                .GetFiles(
                    Path.GetDirectoryName(store.Catalog.CachePath),
                    "*.zip",
                    SearchOption.AllDirectories
                )
                .Single();
            using CancellationTokenSource cancellation = new();
            cancellation.Cancel();

            await ExpectFailureAsync<OperationCanceledException>(() =>
                store.InstallAsync(
                    package,
                    package.Latest,
                    new[] { package },
                    Array.Empty<string>(),
                    null,
                    cancellation.Token
                )
            );

            Assert.IsTrue(File.Exists(cache));
        }

        [Test]
        public async Task GetRequiredPackages_TransitiveDependencies_ReturnsEveryRequiredPackageOnceAsync()
        {
            var (dependency, parent) = await InstallDependencyPairAsync();
            ThunderstorePackage root = await ImportAsync("Root");
            root.Latest.dependencies = new[]
            {
                parent.full_name + "-1.0.0",
                dependency.full_name + "-1.0.0",
            };
            await InstallAsync(root, dependency, parent);

            CollectionAssert.AreEqual(
                new[] { dependency.full_name, parent.full_name, root.full_name },
                store
                    .GetRequiredPackages(
                        store.GetInstalled().Single(item => item.PackageID == root.full_name)
                    )
                    .Select(item => item.PackageID)
            );
        }

        [Test]
        public void Uninstall_RequiredNativeMod_LeavesItInstalled()
        {
            string dependency = WriteLocalMod("colors", "1.0.0", "");
            WriteLocalMod(
                "layout",
                "2.0.0",
                "<Requires><Mod><ID>colors</ID><Version>1.0.0</Version></Mod></Requires>"
            );
            InstalledModPackage selected = store
                .GetInstalled()
                .Single(item => item.Name == "colors");

            var error = Assert.Throws<ModPackageStore.DependencyConflict>(() =>
                store.Uninstall(selected, Array.Empty<string>())
            );

            StringAssert.Contains("layout requires colors", error.Message);
            Assert.That(error.DependentID, Is.EqualTo("layout"));
            Assert.IsTrue(File.Exists(Path.Combine(dependency, "pack.xml")));
        }

        [Test]
        public async Task Uninstall_CanceledBeforeInspection_KeepsInstalledReleaseAsync()
        {
            await ImportAsync("Example");
            InstalledModPackage installed = store.GetInstalled().Single();

            Assert.Throws<OperationCanceledException>(() =>
                store.Uninstall(installed, Array.Empty<string>(), new CancellationToken(true))
            );

            Assert.That(store.GetInstalled().Single().ReleaseID, Is.EqualTo(installed.ReleaseID));
            Assert.That(File.ReadAllText(PayloadPath("Example")), Is.EqualTo("Original payload"));
        }

        [Test]
        public async Task Uninstall_RepeatedRelease_OnlyKeepsOneRecoveryCopyAsync()
        {
            string archive = CreateArchive("Example");
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            for (int index = 0; index < 3; index++)
            {
                InstalledModPackage receipt = await InstallFixtureAsync(archive);
                store.Uninstall(receipt, Array.Empty<string>());
            }

            Assert.That(store.GetInstalled(), Is.Empty);
            Assert.That(
                Directory.GetFiles(state, "payload.txt", SearchOption.AllDirectories),
                Has.Length.EqualTo(1)
            );
            Assert.That(
                Directory.GetDirectories(Path.Combine(state, "retained")),
                Has.Length.EqualTo(1)
            );
            Assert.That(Directory.GetFiles(Path.Combine(state, "archives")), Has.Length.EqualTo(1));
        }

        [TestCase("payload.txt", "Modified payload")]
        [TestCase("payload.txt.meta", "local metadata")]
        [TestCase(".DS_Store", "local metadata")]
        public async Task Uninstall_RetainedFilesDiffer_PreservesBothCopiesAsync(
            string relative,
            string text
        )
        {
            string archive = CreateArchive("Example");
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            InstalledModPackage receipt = await InstallFixtureAsync(archive);
            store.Uninstall(receipt, Array.Empty<string>());
            string retained = Directory.GetDirectories(Path.Combine(state, "retained")).Single();
            File.WriteAllText(Path.Combine(retained, relative), text);

            for (int index = 0; index < 3; index++)
            {
                InstalledModPackage next = await InstallFixtureAsync(archive);
                store.Uninstall(next, Array.Empty<string>());
            }
            ModPackageStore.StorageCleanup preview = store.PreviewStorageCleanup();
            Assert.That(preview.BackupCount, Is.Zero);
            store.CleanStorage(preview);

            Assert.That(
                File.ReadAllText(Path.Combine(retained, "payload.txt")),
                Is.EqualTo("Original payload")
            );
            string second = Directory
                .GetFiles(
                    Path.Combine(state, "removed"),
                    "payload.txt",
                    SearchOption.AllDirectories
                )
                .Single();
            Assert.That(
                File.ReadAllText(Path.Combine(Path.GetDirectoryName(second), relative)),
                Is.EqualTo(text)
            );
        }

        [Test]
        public async Task Uninstall_AlternatingMetadata_KeepsOneCopyOfEachVariantAsync()
        {
            string archive = CreateArchive("Example");
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            string[] variants = { "blue", "red", "green", "purple", "blue", "green" };
            foreach (string variant in variants)
            {
                InstalledModPackage installed = await InstallFixtureAsync(archive);
                File.WriteAllText(PayloadPath("Example") + ".meta", variant);
                store.Uninstall(installed, Array.Empty<string>());
                Assert.That(store.PreviewStorageCleanup().BackupCount, Is.Zero);
            }

            Assert.That(
                Directory
                    .GetFiles(state, "payload.txt.meta", SearchOption.AllDirectories)
                    .Select(File.ReadAllText),
                Is.EquivalentTo(variants.Distinct())
            );
        }

        [Test]
        public async Task Uninstall_ReadOnlyDuplicate_DoesNotBlockNextInstallAsync()
        {
            string archive = CreateArchive("Example");
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            store.Uninstall(await InstallFixtureAsync(archive), Array.Empty<string>());
            InstalledModPackage second = await InstallFixtureAsync(archive);
            try
            {
                File.SetAttributes(PayloadPath("Example"), FileAttributes.ReadOnly);
                store.Uninstall(second, Array.Empty<string>());
                Assert.That(
                    Directory.GetDirectories(Path.Combine(state, "transactions")),
                    Is.Empty
                );
                store.RecoverInterruptedInstallations();
                await ImportAsync("Other");
                Assert.That(File.ReadAllText(PayloadPath("Other")), Is.EqualTo("Original payload"));
            }
            finally
            {
                RestorePayloadAttributes();
            }
        }

        [Test]
        public async Task Uninstall_LockedRetainedFile_KeepsBothCopiesAndFinishesRecoveryAsync()
        {
            string archive = CreateArchive("Example");
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            InstalledModPackage first = await InstallFixtureAsync(archive);
            store.Uninstall(first, Array.Empty<string>());
            string retained = Directory.GetDirectories(Path.Combine(state, "retained")).Single();
            InstalledModPackage second = await InstallFixtureAsync(archive);
            using (
                File.Open(
                    Path.Combine(retained, "payload.txt"),
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.None
                )
            )
            {
                store.Uninstall(second, Array.Empty<string>());
                Assert.That(store.GetInstalled(), Is.Empty);
                Assert.That(store.PreviewStorageCleanup().BackupCount, Is.Zero);
                Assert.That(
                    Directory.GetDirectories(Path.Combine(state, "transactions")),
                    Is.Empty
                );
            }

            ModPackageStore.StorageCleanup preview = store.PreviewStorageCleanup();
            Assert.That(preview.BackupCount, Is.EqualTo(1));
            Assert.That(store.CleanStorage(preview).BackupCount, Is.EqualTo(1));
            Assert.That(
                File.ReadAllText(
                    Path.Combine(
                        ContentPackLoader
                            .CreatePackResolver(contentRoot, "Example", "1.0.0")
                            .PackRootPath,
                        "payload.txt"
                    )
                ),
                Is.EqualTo("Original payload")
            );
        }

        [Test]
        public async Task Uninstall_LockedDamagedPack_ResolvesOnlyTheFreshReleaseAsync()
        {
            string archive = CreateArchive("Example");
            store.Uninstall(await InstallFixtureAsync(archive), Array.Empty<string>());
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            string first = Directory.GetDirectories(Path.Combine(state, "retained")).Single();
            File.WriteAllText(Path.Combine(first, "payload.txt"), "edited copy");
            InstalledModPackage second = await InstallFixtureAsync(archive);

            using (
                File.Open(
                    Path.Combine(first, "second.txt"),
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.None
                )
            )
            {
                store.Uninstall(second, Array.Empty<string>());
                string current = ContentPackLoader
                    .CreatePackResolver(contentRoot, "Example", "1.0.0")
                    .PackRootPath;
                Assert.That(
                    File.ReadAllText(Path.Combine(current, "payload.txt")),
                    Is.EqualTo("Original payload")
                );
            }

            store = new ModPackageStore(contentRoot, new ThunderstoreClient());
            store.RecoverInterruptedInstallations();
            store.CleanStorage(store.PreviewStorageCleanup());
            Assert.That(
                Directory
                    .GetFiles(state, "payload.txt", SearchOption.AllDirectories)
                    .Select(File.ReadAllText),
                Is.EquivalentTo(new[] { "Original payload", "edited copy" })
            );
            string reopened = ContentPackLoader
                .CreatePackResolver(contentRoot, "Example", "1.0.0")
                .PackRootPath;
            Assert.That(
                File.ReadAllText(Path.Combine(reopened, "payload.txt")),
                Is.EqualTo("Original payload")
            );
        }

        [Test]
        public async Task CleanStorage_DuplicateAndCachedZip_KeepsTheRetainedReleaseAndUserFilesAsync()
        {
            (string backup, string retained, string cache) = await PrepareDuplicateBackupAsync();
            string unrelated = Path.Combine(Path.GetDirectoryName(cache), "my-project.zip");
            File.WriteAllText(unrelated, "unmanaged");
            string manual = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                ".versions",
                "other"
            );
            Directory.CreateDirectory(manual);
            File.WriteAllText(Path.Combine(manual, "notes.txt"), "manual copy");
            long expected =
                new FileInfo(cache).Length
                + Directory
                    .GetFiles(backup, "*", SearchOption.AllDirectories)
                    .Sum(path => new FileInfo(path).Length);

            ModPackageStore.StorageCleanup preview = store.PreviewStorageCleanup();
            Assert.That(preview.ArchiveCount, Is.EqualTo(1));
            Assert.That(preview.BackupCount, Is.EqualTo(1));
            Assert.That(preview.Bytes, Is.EqualTo(expected));
            Assert.That(File.Exists(cache), Is.True);
            Assert.That(Directory.Exists(backup), Is.True);

            ModPackageStore.StorageCleanup cleaned = store.CleanStorage(preview);

            Assert.That(cleaned.Bytes, Is.EqualTo(expected));
            Assert.That(Directory.Exists(Path.GetDirectoryName(backup)), Is.False);
            Assert.That(File.Exists(cache), Is.False);
            Assert.That(
                File.ReadAllText(Path.Combine(retained, "payload.txt")),
                Is.EqualTo("Original payload")
            );
            Assert.That(File.ReadAllText(unrelated), Is.EqualTo("unmanaged"));
            Assert.That(
                File.ReadAllText(Path.Combine(manual, "notes.txt")),
                Is.EqualTo("manual copy")
            );
            Assert.That(store.CleanStorage(preview).Bytes, Is.Zero);
        }

        [Test]
        public async Task CleanStorage_FilesChangeAfterPreview_RechecksCopiesAndSkipsNewDownloadsAsync()
        {
            (string backup, string retained, string cache) = await PrepareDuplicateBackupAsync();
            ModPackageStore.StorageCleanup preview = store.PreviewStorageCleanup();
            File.WriteAllText(Path.Combine(backup, "payload.txt"), "Modified payload");
            File.AppendAllText(cache, "new contents");
            await ImportAsync("Other");

            ModPackageStore.StorageCleanup cleaned = store.CleanStorage(preview);

            Assert.That(cleaned.Bytes, Is.Zero);
            Assert.That(
                File.ReadAllText(Path.Combine(backup, "payload.txt")),
                Is.EqualTo("Modified payload")
            );
            Assert.That(
                File.ReadAllText(Path.Combine(retained, "payload.txt")),
                Is.EqualTo("Original payload")
            );
            Assert.That(
                Directory.GetFiles(Path.GetDirectoryName(cache), "*.zip"),
                Has.Length.EqualTo(2)
            );
            Assert.That(File.ReadAllText(PayloadPath("Other")), Is.EqualTo("Original payload"));
        }

        [Test]
        public async Task CleanStorage_ReplacedArchiveWithSameSizeAndTimestamp_SkipsReplacementAsync()
        {
            (string _, string _, string cache) = await PrepareDuplicateBackupAsync();
            ModPackageStore.StorageCleanup preview = store.PreviewStorageCleanup();
            DateTime written = File.GetLastWriteTimeUtc(cache);
            byte[] bytes = File.ReadAllBytes(cache);
            bytes[^1] ^= 1;
            File.WriteAllBytes(cache, bytes);
            File.SetLastWriteTimeUtc(cache, written);

            Assert.That(store.CleanStorage(preview).ArchiveCount, Is.Zero);
            Assert.That(File.ReadAllBytes(cache), Is.EqualTo(bytes));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task CleanStorage_BlockedFiles_SkipsEntireBackupAndArchiveAsync(bool readOnly)
        {
            (string backup, string _, string cache) = await PrepareDuplicateBackupAsync();
            string asset = Path.Combine(backup, "second.txt");
            string[] files = Directory.GetFiles(backup);
            ModPackageStore.StorageCleanup preview = store.PreviewStorageCleanup();
            try
            {
                if (readOnly)
                {
                    File.SetAttributes(asset, FileAttributes.ReadOnly);
                    File.SetAttributes(cache, FileAttributes.ReadOnly);
                }
                using FileStream assetLock = readOnly ? null : File.OpenRead(asset);
                using FileStream archiveLock = readOnly ? null : File.OpenRead(cache);
                Assert.That(store.PreviewStorageCleanup().Bytes, Is.Zero);
                Assert.That(store.CleanStorage(preview).Bytes, Is.Zero);
                Assert.That(Directory.GetFiles(backup), Is.EquivalentTo(files));
                Assert.That(File.Exists(cache), Is.True);
            }
            finally
            {
                if (readOnly)
                {
                    if (File.Exists(asset))
                        File.SetAttributes(asset, FileAttributes.Normal);
                    if (File.Exists(cache))
                        File.SetAttributes(cache, FileAttributes.Normal);
                }
            }
            Assert.That(store.CleanStorage(preview).Bytes, Is.EqualTo(preview.Bytes));
        }

        [Test]
        public async Task CleanStorage_MatchingEditedBackups_KeepsOneOfEachVariantAsync()
        {
            (string backup, string retained, string _) = await PrepareDuplicateBackupAsync();
            File.WriteAllText(Path.Combine(backup, "payload.txt.meta"), "local metadata");
            string removed = Path.GetDirectoryName(Path.GetDirectoryName(backup));
            string other = Path.Combine(removed, new string('b', 22), Path.GetFileName(backup));
            Directory.CreateDirectory(other);
            foreach (string path in Directory.GetFiles(backup))
                File.Copy(path, Path.Combine(other, Path.GetFileName(path)));

            ModPackageStore.StorageCleanup preview = store.PreviewStorageCleanup();
            Assert.That(preview.BackupCount, Is.EqualTo(1));
            Assert.That(store.CleanStorage(preview).BackupCount, Is.EqualTo(1));

            Assert.That(
                File.ReadAllText(Path.Combine(retained, "payload.txt")),
                Is.EqualTo("Original payload")
            );
            string meta = Directory
                .GetFiles(removed, "payload.txt.meta", SearchOption.AllDirectories)
                .Single();
            Assert.That(File.ReadAllText(meta), Is.EqualTo("local metadata"));
            Assert.That(store.PreviewStorageCleanup().Bytes, Is.Zero);
        }

        [Test]
        public async Task CleanStorage_NestedAssetEditedAtEndAfterPreview_PreservesBackupAsync()
        {
            (string backup, string retained, string _) = await PrepareDuplicateBackupAsync();
            byte[] data = new byte[131073];
            string original = Directory.CreateDirectory(Path.Combine(retained, "Art")).FullName;
            string copy = Directory.CreateDirectory(Path.Combine(backup, "Art")).FullName;
            File.WriteAllBytes(Path.Combine(original, "asset.bin"), data);
            string asset = Path.Combine(copy, "asset.bin");
            File.WriteAllBytes(asset, data);
            ModPackageStore.StorageCleanup preview = store.PreviewStorageCleanup();
            Assert.That(preview.BackupCount, Is.EqualTo(1));

            data[^1] = 42;
            File.WriteAllBytes(asset, data);

            Assert.That(store.CleanStorage(preview).BackupCount, Is.Zero);
            Assert.That(File.ReadAllBytes(asset)[^1], Is.EqualTo(42));
        }

        [Test]
        public async Task CleanStorage_LeaseInUseOrCanceled_LeavesSelectionUntouchedAsync()
        {
            (string backup, string _, string cache) = await PrepareDuplicateBackupAsync();
            ModPackageStore.StorageCleanup preview = store.PreviewStorageCleanup();
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            using (
                File.Open(
                    Path.Combine(state, "install.lock"),
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.None
                )
            )
                Assert.Throws<IOException>(() => store.CleanStorage(preview));
            Assert.Throws<OperationCanceledException>(() =>
                store.CleanStorage(preview, new CancellationToken(true))
            );
            Assert.That(File.Exists(cache), Is.True);
            Assert.That(Directory.Exists(backup), Is.True);
        }

        [TestCase(null, null)]
        [TestCase("mod.xml", null)]
        [TestCase("Content/Pack/payload.txt", null)]
        [TestCase("mod.xml", "Content/Pack/payload.txt")]
        [TestCase("Content/Pack/payload.txt", "mod.xml")]
        public async Task Uninstall_IntactAddOn_KeepsItsExactReleaseAvailableForSavesAsync(
            string missingFile,
            string lockedFile
        )
        {
            string source = Path.Combine(folder, "add-on-source");
            string payload = Path.Combine(source, "Content", "Pack");
            Directory.CreateDirectory(payload);
            File.WriteAllText(
                Path.Combine(source, "mod.xml"),
                "<ContentModDefinition><ID>retired</ID><DisplayName>Retired</DisplayName><Version>1.0.0</Version><BasePackID>base</BasePackID><BasePackVersion>1.0.0</BasePackVersion></ContentModDefinition>"
            );
            File.WriteAllText(Path.Combine(payload, "payload.txt"), "Retained artwork data");
            string archive = Path.Combine(folder, "retired.zip");
            ZipFile.CreateFromDirectory(source, archive);
            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            store.Uninstall(store.GetInstalled().Single(), Array.Empty<string>());

            if (missingFile != null)
            {
                string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
                string retained = Directory
                    .GetDirectories(Path.Combine(state, "retained"))
                    .Single();
                File.Delete(Path.Combine(retained, missingFile));
                InstalledModPackage reinstalled = await InstallFixtureAsync(archive);
                using (
                    FileStream reader =
                        lockedFile == null
                            ? null
                            : File.Open(
                                Path.Combine(retained, lockedFile),
                                FileMode.Open,
                                FileAccess.Read,
                                FileShare.None
                            )
                )
                {
                    store.Uninstall(reinstalled, Array.Empty<string>());
                    AssertRetiredAddOnLoads();
                }
                store = new ModPackageStore(contentRoot, new ThunderstoreClient());
                store.RecoverInterruptedInstallations();
                Assert.That(
                    Directory.GetDirectories(Path.Combine(state, "transactions")),
                    Is.Empty
                );
            }

            store.CleanStorage(store.PreviewStorageCleanup());
            AssertRetiredAddOnLoads();
        }

        [Test]
        public async Task InstallLocalAsync_DeclaredExtractionSizeTooLarge_RejectsBeforeInstallingFilesAsync()
        {
            string archivePath = CreateArchive("Oversized");
            using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
                for (int index = 0; index < 6; index++)
                    archive.CreateEntry("large-" + index + ".bin");
            byte[] bytes = File.ReadAllBytes(archivePath);
            for (int index = 0; index < bytes.Length - 46; index++)
            {
                if (BitConverter.ToUInt32(bytes, index) != 0x02014b50)
                    continue;
                int nameLength = BitConverter.ToUInt16(bytes, index + 28);
                string name = Encoding.UTF8.GetString(bytes, index + 46, nameLength);
                if (name.StartsWith("large-", StringComparison.Ordinal))
                    Array.Copy(
                        BitConverter.GetBytes(3u * 1024 * 1024 * 1024),
                        0,
                        bytes,
                        index + 24,
                        4
                    );
            }
            File.WriteAllBytes(archivePath, bytes);

            InvalidDataException failure = await ExpectFailureAsync<InvalidDataException>(() =>
                store.InstallLocalAsync(
                    archivePath,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            StringAssert.Contains("limit", failure.Message);
            Assert.IsEmpty(store.GetInstalled());
        }

        [Test]
        public async Task InstallLocalAsync_TooManyArchiveEntries_RejectsBeforeInstallingFilesAsync()
        {
            string archivePath = Path.Combine(folder, "many.zip");
            using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
                for (int index = 0; index < 100001; index++)
                    archive.CreateEntry("entry-" + index);

            InvalidDataException failure = await ExpectFailureAsync<InvalidDataException>(() =>
                store.InstallLocalAsync(
                    archivePath,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            StringAssert.Contains("limit", failure.Message);
            Assert.IsEmpty(store.GetInstalled());
        }

        [Test]
        public async Task ImportProjectAsync_ExistingDestination_PreservesWorkingFiles()
        {
            string destination = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(contentRoot),
                "Example"
            );
            Directory.CreateDirectory(destination);
            string draft = Path.Combine(destination, "draft.txt");
            File.WriteAllText(draft, "unsaved");
            var listing = CacheChildArchive(CreateArchive("Example"), "Example");

            await ExpectFailureAsync<IOException>(() =>
                store.ImportProjectAsync(
                    listing,
                    (_, _, _) => Assert.Fail(),
                    null,
                    CancellationToken.None
                )
            );

            Assert.That(File.ReadAllText(draft), Is.EqualTo("unsaved"));
        }

        [Test]
        public async Task ImportProjectAsync_ListingFails_LeavesNoPartialProject()
        {
            var listing = CacheChildArchive(CreateArchive("Example"), "Example");

            await ExpectFailureAsync<InvalidDataException>(() =>
                store.ImportProjectAsync(
                    listing,
                    (_, _, _) => throw new InvalidDataException(),
                    null,
                    CancellationToken.None
                )
            );

            Assert.That(store.GetUnmanagedProjectFolders(), Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RestoreMissingProject_UniqueBackup_PreservesRecoveryCopy(bool gamePack)
        {
            string source = gamePack
                ? WriteLoosePack("draft")
                : WriteLocalMod("draft", "1.0.0", "");
            string backup = MoveToRecovery(source);
            string restored = store.RestoreMissingProject(source, backup);
            Assert.That(
                File.ReadAllBytes(Path.Combine(restored, "pack.xml")),
                Is.EqualTo(File.ReadAllBytes(Path.Combine(backup, "pack.xml")))
            );
        }

        [Test]
        public void RestoreMissingProject_OccupiedAfterDiscovery_LeavesExistingFolderAlone()
        {
            string source = WriteLocalMod("draft", "1.0.0", "");
            string backup = MoveToRecovery(source);
            store.FindProjectBackup(source, out string destination);
            Directory.CreateDirectory(destination);

            Assert.That(store.RestoreMissingProject(source, backup), Is.Null);
        }

        [Test]
        public void FindProjectBackup_TwoBackups_RequiresManualLocation()
        {
            string source = WriteLocalMod("draft", "1.0.0", "");
            MoveToRecovery(source);
            MoveToRecovery(WriteLocalMod("draft", "1.0.1", ""));

            Assert.That(store.FindProjectBackup(source, out _), Is.Null);
        }

        [Test]
        public async Task InstallLocalAsync_EditedInstallation_KeepsReceiptOwnershipAsync()
        {
            var archive = CreateArchive("Challenge");
            var installed = await InstallFixtureAsync(archive);
            string root = ContentFileResolver.ResolveModsRootPath(contentRoot);
            File.WriteAllText(
                Path.Combine(root, installed.Content.Single().Folder, "payload.txt"),
                "edited"
            );

            var conflict = await ExpectFailureAsync<ModPackageStore.InstallationConflict>(() =>
                InstallFixtureAsync(archive)
            );

            Assert.That(conflict.CanMoveToProjects, Is.False);
        }

        [Test]
        public async Task MoveConflictingProject_OccupiedDestination_PreservesBothProjectsAsync()
        {
            string source = WriteLoosePack("Challenge");
            string projects = ContentFileResolver.ResolveProjectsRootPath(contentRoot);
            string existing = Path.Combine(projects, "Challenge");
            Directory.CreateDirectory(existing);
            File.WriteAllText(Path.Combine(existing, "draft.txt"), "other");
            File.WriteAllText(Path.Combine(projects, "Challenge (2)"), "reserved");
            File.WriteAllText(Path.Combine(source, "draft.txt"), "mine");
            string archive = CreateArchive("Challenge");
            var conflict = await ExpectFailureAsync<ModPackageStore.InstallationConflict>(() =>
                InstallFixtureAsync(archive)
            );

            var moved = store.MoveConflictingProject(conflict, Array.Empty<string>());
            await InstallFixtureAsync(archive);

            Assert.That(moved.Source, Is.EqualTo(source));
            Assert.That(moved.Destination, Is.EqualTo(Path.Combine(projects, "Challenge (3)")));
            Assert.That(File.ReadAllText(Path.Combine(existing, "draft.txt")), Is.EqualTo("other"));
            Assert.That(
                File.ReadAllText(Path.Combine(moved.Destination, "draft.txt")),
                Is.EqualTo("mine")
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task MoveConflictingProject_WorkingFolder_PreservesProjectThroughInstallAndUninstallAsync(
            bool gamePack
        )
        {
            string source = gamePack
                ? WriteLoosePack("example")
                : WriteLocalMod("example", "1.0.0", "");
            byte[] definition = File.ReadAllBytes(Path.Combine(source, "pack.xml"));
            string archive = Path.Combine(folder, "example.zip");
            ZipFile.CreateFromDirectory(source, archive);
            File.WriteAllText(Path.Combine(source, "draft.txt"), "unpublished");
            var conflict = await ExpectFailureAsync<ModPackageStore.InstallationConflict>(() =>
                InstallFixtureAsync(archive)
            );

            store.MoveConflictingProject(conflict, Array.Empty<string>());
            var release = await InstallFixtureAsync(archive);
            store.Uninstall(release, Array.Empty<string>());

            string project = store.GetUnmanagedProjectFolders().Single();
            Assert.That(
                File.ReadAllText(Path.Combine(project, "draft.txt")),
                Is.EqualTo("unpublished")
            );
            Assert.That(
                File.ReadAllBytes(Path.Combine(project, "pack.xml")),
                Is.EqualTo(definition)
            );
        }

        [Test]
        public async Task RemoveConflictingInstallation_UnpackedCopy_AllowsInstallingNewVersionAsync()
        {
            string existing = WritePackCopy("SeparateFolder", "Duplicate", "1.0.0");
            File.WriteAllText(Path.Combine(existing, "artwork.txt"), "Existing artwork");
            string archive = CreateArchive("Duplicate");
            var conflict = await ExpectFailureAsync<ModPackageStore.InstallationConflict>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            store.RemoveConflictingInstallation(conflict, Array.Empty<string>());
            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            string recovered = Directory
                .EnumerateFiles(
                    Path.Combine(Path.GetDirectoryName(store.Catalog.CachePath), "removed"),
                    "artwork.txt",
                    SearchOption.AllDirectories
                )
                .Single();
            Assert.That(File.ReadAllText(recovered), Is.EqualTo("Existing artwork"));
            Assert.That(Directory.Exists(existing), Is.False);
            Assert.That(store.GetInstalled().Single().Version, Is.EqualTo("1.0.0"));
        }

        [Test]
        public async Task InstallLocalAsync_DefaultPackConflict_DoesNotOfferRemovalAsync()
        {
            string existing = WritePackCopy("DefaultFolder", "Default", "1.0.0");
            File.WriteAllText(
                Path.Combine(contentRoot, "catalog.xml"),
                "<ContentCatalog><ActivePackID>Default</ActivePackID></ContentCatalog>"
            );
            string archive = CreateArchive("Default");

            var exception = await ExpectFailureAsync<InvalidOperationException>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            Assert.That(exception, Is.Not.InstanceOf<ModPackageStore.InstallationConflict>());
            Assert.That(Directory.Exists(existing), Is.True);
        }

        [Test]
        public async Task RemoveConflictingInstallation_CopyIsNowInUse_LeavesCopyInstalledAsync()
        {
            string existing = WritePackCopy("SeparateFolder", "Duplicate", "1.0.0");
            string archive = CreateArchive("Duplicate");
            var conflict = await ExpectFailureAsync<ModPackageStore.InstallationConflict>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            Assert.Throws<ModPackageStore.ContentInUse>(() =>
                store.RemoveConflictingInstallation(conflict, new[] { "Duplicate" })
            );
            Assert.That(Directory.Exists(existing), Is.True);
        }

        [Test]
        public async Task InstallLocalAsync_PackCopyHasDependent_DoesNotOfferRemovalAsync()
        {
            string existing = WritePackCopy("SeparateFolder", "Duplicate", "1.0.0");
            WritePackCopy("ExpansionFolder", "Expansion", "1.0.0", "Duplicate");
            string archive = CreateArchive("Duplicate");

            var exception = await ExpectFailureAsync<ModPackageStore.DependencyConflict>(() =>
                store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
            );

            Assert.That(exception.Message, Does.Contain("Expansion requires Duplicate"));
            Assert.That(exception.DependentID, Is.EqualTo("Expansion"));
            Assert.That(exception, Is.Not.InstanceOf<ModPackageStore.InstallationConflict>());
            Assert.That(Directory.Exists(existing), Is.True);
        }

        /// <summary>
        /// Moves a fixture project to a separate recovery transaction.
        /// </summary>
        /// <param name="source">The loose project folder.</param>
        /// <returns>The location of the backup.</returns>
        private string MoveToRecovery(string source)
        {
            string transaction = Path.Combine(
                Path.GetDirectoryName(store.Catalog.CachePath),
                "removed",
                Guid.NewGuid().ToString("N")[..22]
            );
            Directory.CreateDirectory(transaction);
            string backup = Path.Combine(transaction, Path.GetFileName(source));
            Directory.Move(source, backup);
            return backup;
        }

        /// <summary>
        /// Writes a local mod manifest to the fixture library.
        /// </summary>
        /// <param name="id">The installed mod ID.</param>
        /// <param name="version">The installed mod version.</param>
        /// <param name="rules">The optional manifest rules.</param>
        /// <returns>The local mod folder.</returns>
        private string WriteLocalMod(string id, string version, string rules)
        {
            string root = Path.Combine(ContentFileResolver.ResolveModsRootPath(contentRoot), id);
            Directory.CreateDirectory(root);
            File.WriteAllText(
                Path.Combine(root, "pack.xml"),
                $"<ContentPackage Type=\"Mod\"><ID>{id}</ID><DisplayName>{id}</DisplayName>"
                    + $"<Version>{version}</Version><BasePackID>base</BasePackID>"
                    + $"<BasePackVersion>1.0.0</BasePackVersion>{rules}</ContentPackage>"
            );
            return root;
        }

        /// <summary>
        /// Awaits an expected failure without blocking Unity's continuation queue.
        /// </summary>
        /// <typeparam name="T">The expected exception type.</typeparam>
        /// <param name="action">The asynchronous operation.</param>
        /// <returns>The expected exception.</returns>
        private static async Task<T> ExpectFailureAsync<T>(Func<Task> action)
            where T : Exception
        {
            try
            {
                await action();
            }
            catch (T exception)
            {
                return exception;
            }
            Assert.Fail("Expected " + typeof(T).Name);
            return null;
        }

        /// <summary>
        /// Creates a single release supplying both required game packs.
        /// </summary>
        /// <returns>The local archive path.</returns>
        private string CreateBundle()
        {
            string archive = CreateArchive("First");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
            {
                zip.GetEntry("pack.xml").Delete();
                foreach (var id in new[] { "First", "Second" })
                {
                    using var writer = new StreamWriter(zip.CreateEntry(id + "/pack.xml").Open());
                    writer.Write(
                        $"<ContentPack><ID>{id}</ID><DisplayName>{id}</DisplayName><Version>1.0.0</Version></ContentPack>"
                    );
                }
            }
            return archive;
        }

        /// <summary>
        /// Places a game pack in the editor's legacy working directory.
        /// </summary>
        /// <param name="id">The pack and folder name.</param>
        /// <returns>The working folder.</returns>
        private string WriteLoosePack(string id)
        {
            string mods = ContentFileResolver.ResolveModsRootPath(contentRoot);
            Directory.CreateDirectory(mods);
            string target = Path.Combine(mods, id);
            Directory.Move(WritePackCopy(id, id, "1.0.0"), target);
            return target;
        }

        /// <summary>
        /// Installs a fixture game pack directly in the pack directory.
        /// </summary>
        /// <param name="name">The pack folder name.</param>
        /// <param name="id">The pack ID.</param>
        /// <param name="version">The pack version.</param>
        /// <param name="basePackID">The optional inherited pack ID.</param>
        /// <returns>The installed pack folder.</returns>
        private string WritePackCopy(
            string name,
            string id,
            string version,
            string basePackID = null
        )
        {
            string catalog = Path.Combine(contentRoot, "catalog.xml");
            if (!File.Exists(catalog))
                File.WriteAllText(
                    catalog,
                    "<ContentCatalog><ActivePackID>Default</ActivePackID></ContentCatalog>"
                );
            string existing = Path.Combine(contentRoot, "Packs", name);
            Directory.CreateDirectory(existing);
            ContentDefinitionSerializer.Serialize(
                Path.Combine(existing, "pack.xml"),
                new ContentPackDefinition
                {
                    ID = id,
                    DisplayName = id,
                    Version = version,
                    BasePackID = basePackID,
                }
            );
            return existing;
        }

        /// <summary>
        /// Installs two cached packages and records the parent's exact dependency.
        /// </summary>
        /// <returns>The installed dependency and its parent listing.</returns>
        private async Task<(
            ThunderstorePackage Dependency,
            ThunderstorePackage Parent
        )> InstallDependencyPairAsync()
        {
            ThunderstorePackage dependency = await ImportAsync("Dependency");
            ThunderstorePackage parent = await ImportAsync("Parent");
            parent.Latest.dependencies = new[] { dependency.full_name + "-1.0.0" };
            await InstallAsync(parent, dependency);
            return (dependency, parent);
        }

        /// <summary>
        /// Prepares two cached distributions supplying the same native release in one install plan.
        /// </summary>
        /// <param name="inherited">Whether the shared pack inherits its distribution dependency.</param>
        /// <param name="localImport">Whether the root package is imported from a ZIP.</param>
        /// <param name="differentFiles">Whether the second distribution conflicts with the shared native files.</param>
        /// <returns>The cached installation action.</returns>
        private Func<Task> PrepareSharedPackInstall(
            bool inherited,
            bool localImport,
            bool differentFiles
        )
        {
            var basis = CacheChildArchive(CreateArchive("Base"), "Base");
            var shared = new List<ThunderstorePackage>();
            foreach (string name in new[] { "First", "Second" })
            {
                string archive = CreateArchive(name);
                using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
                {
                    zip.GetEntry("pack.xml").Delete();
                    using (var writer = new StreamWriter(zip.CreateEntry("pack.xml").Open()))
                        writer.Write(
                            "<ContentPack><ID>Shared</ID><DisplayName>Shared</DisplayName><Version>1.0.0</Version>"
                                + (inherited ? "<BasePackID>Base</BasePackID>" : string.Empty)
                                + "</ContentPack>"
                        );
                    if (differentFiles && name == "Second")
                    {
                        zip.GetEntry("payload.txt").Delete();
                        using var writer = new StreamWriter(zip.CreateEntry("payload.txt").Open());
                        writer.Write("Different native files");
                    }
                }
                shared.Add(CacheChildArchive(archive, name, basis.full_name + "-1.0.0"));
            }
            string rootArchive = CreateArchive("Root");
            string[] dependencies = shared
                .Select(package => package.full_name + "-1.0.0")
                .ToArray();
            SetArchiveDependencies(rootArchive, dependencies);
            var root = CacheChildArchive(rootArchive, "Root", dependencies);
            var catalog = shared.Append(basis).Append(root).ToArray();
            foreach (var listing in catalog)
                listing.Latest.download_url = "https://thunderstore.io/fixture.zip";
            File.WriteAllText(
                store.Catalog.CachePath,
                "[" + string.Join(",", catalog.Select(JsonUtility.ToJson)) + "]"
            );
            return () =>
                localImport
                    ? store.InstallLocalAsync(
                        rootArchive,
                        Array.Empty<string>(),
                        null,
                        CancellationToken.None
                    )
                    : InstallAsync(root, shared.Append(basis).ToArray());
        }

        /// <summary>
        /// Imports a package through the public path to create both its receipt and cached ZIP.
        /// </summary>
        /// <param name="name">The fixture's unique content identity.</param>
        /// <param name="version">The distribution and native release.</param>
        /// <param name="nativeVersion">An optional native content version distinct from its distribution release.</param>
        /// <returns>The listing corresponding to that cached package.</returns>
        private async Task<ThunderstorePackage> ImportAsync(
            string name,
            string version = "1.0.0",
            string nativeVersion = null
        )
        {
            string archive = CreateArchive(name, version, nativeVersion);
            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            InstalledModPackage receipt = store
                .GetInstalled()
                .Single(item => item.Name == name && item.Version == version);
            return new ThunderstorePackage
            {
                name = name,
                owner = "Fixture",
                full_name = receipt.PackageID,
                versions = new[]
                {
                    new ThunderstorePackageVersion
                    {
                        version_number = version,
                        file_size = new FileInfo(archive).Length,
                        download_url = "http://not-a-download.invalid/fixture.zip",
                        dependencies = Array.Empty<string>(),
                    },
                },
            };
        }

        /// <summary>
        /// Installs a child archive through either supported installation entry point.
        /// </summary>
        /// <param name="archive">The child archive with an implicit native parent.</param>
        /// <param name="parent">The exact distribution parent.</param>
        /// <param name="localImport">Whether to use ZIP import rather than a catalog release.</param>
        /// <returns>The installation completion.</returns>
        private Task InstallChildArchiveAsync(
            string archive,
            ThunderstorePackage parent,
            bool localImport
        ) =>
            localImport
                ? store.InstallLocalAsync(
                    archive,
                    Array.Empty<string>(),
                    null,
                    CancellationToken.None
                )
                : InstallAsync(
                    CacheChildArchive(
                        archive,
                        "Child",
                        parent.full_name + "-" + parent.Latest.version_number
                    ),
                    parent
                );

        /// <summary>
        /// Caches a prepared archive under a catalog identity without first installing it.
        /// </summary>
        /// <param name="archive">The fixture ZIP.</param>
        /// <param name="name">The distribution name.</param>
        /// <param name="dependencies">The exact distribution dependencies.</param>
        /// <returns>The catalog release backed by the fixture archive.</returns>
        private ThunderstorePackage CacheChildArchive(
            string archive,
            string name,
            params string[] dependencies
        )
        {
            string directory = Path.Combine(
                Path.GetDirectoryName(store.Catalog.CachePath),
                "archives"
            );
            Directory.CreateDirectory(directory);
            using var hash = System.Security.Cryptography.SHA256.Create();
            string key = BitConverter
                .ToString(
                    hash.ComputeHash(Encoding.UTF8.GetBytes("Fixture-" + name + "\0" + "1.0.0"))
                )
                .Replace("-", string.Empty);
            File.Copy(archive, Path.Combine(directory, key + ".zip"));
            return new ThunderstorePackage
            {
                name = name,
                owner = "Fixture",
                full_name = "Fixture-" + name,
                versions = new[]
                {
                    new ThunderstorePackageVersion
                    {
                        version_number = "1.0.0",
                        file_size = new FileInfo(archive).Length,
                        download_url = "https://not-a-download.invalid/fixture.zip",
                        dependencies = dependencies,
                    },
                },
            };
        }

        /// <summary>
        /// Gives a staged fixture pack an implicit native parent.
        /// </summary>
        /// <param name="archive">The fixture archive to update.</param>
        /// <param name="id">The native parent identifier.</param>
        private static void SetNativeParent(string archive, string id)
        {
            using ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Update);
            XElement definition;
            using (var reader = new StreamReader(zip.GetEntry("pack.xml").Open()))
                definition = XElement.Parse(reader.ReadToEnd());
            definition.SetElementValue("BasePackID", id);
            zip.GetEntry("pack.xml").Delete();
            using var writer = new StreamWriter(zip.CreateEntry("pack.xml").Open());
            writer.Write(definition);
        }

        /// <summary>
        /// Adds exact community dependencies to a fixture archive through its distribution manifest.
        /// </summary>
        /// <param name="archive">The fixture ZIP to update.</param>
        /// <param name="dependencies">The exact distribution references required by the archive.</param>
        private static void SetArchiveDependencies(string archive, params string[] dependencies)
        {
            using ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Update);
            string manifest;
            using (var reader = new StreamReader(zip.GetEntry("manifest.json").Open()))
                manifest = reader.ReadToEnd();
            zip.GetEntry("manifest.json").Delete();
            using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
            writer.Write(
                manifest.TrimEnd('}')
                    + ",\"dependencies\":["
                    + string.Join(",", dependencies.Select(value => "\"" + value + "\""))
                    + "]}"
            );
        }

        /// <summary>
        /// Reuses an archive for repeated installations of the same release.
        /// </summary>
        /// <param name="archive">The existing fixture ZIP.</param>
        /// <returns>The installed receipt used for removal.</returns>
        private Task<InstalledModPackage> InstallFixtureAsync(string archive) =>
            store.InstallLocalAsync(archive, Array.Empty<string>(), null, CancellationToken.None);

        /// <summary>
        /// Recreates a duplicate in the location used by a completed uninstall.
        /// </summary>
        /// <returns>The redundant copy, the release needed by saves, and its cache file.</returns>
        private async Task<(
            string Backup,
            string Retained,
            string Cache
        )> PrepareDuplicateBackupAsync()
        {
            string archive = CreateArchive("Example");
            InstalledModPackage receipt = await InstallFixtureAsync(archive);
            store.Uninstall(receipt, Array.Empty<string>());
            string state = ContentInstallationRegistry.GetStateRoot(contentRoot);
            string retained = Directory.GetDirectories(Path.Combine(state, "retained")).Single();
            string transaction = Path.Combine(state, "removed", new string('a', 22));
            Directory.CreateDirectory(transaction);
            string backup = Path.Combine(transaction, receipt.Content.Single().Folder);
            Directory.Move(retained, backup);
            InstalledModPackage second = await InstallFixtureAsync(archive);
            store.Uninstall(second, Array.Empty<string>());
            string cache = Directory.GetFiles(Path.Combine(state, "archives"), "*.zip").Single();
            return (backup, retained, cache);
        }

        /// <summary>
        /// Builds a small native pack with two independently repairable content files.
        /// </summary>
        /// <param name="name">The content identity and archive name.</param>
        /// <param name="version">The distribution release.</param>
        /// <param name="nativeVersion">An optional native release distinct from its distribution.</param>
        /// <param name="nativeID">An optional native identifier distinct from the archive name.</param>
        /// <returns>The fixture-owned archive path.</returns>
        private string CreateArchive(
            string name,
            string version = "1.0.0",
            string nativeVersion = null,
            string nativeID = null
        )
        {
            string source = Path.Combine(folder, name + "-" + version + "-source");
            Directory.CreateDirectory(source);
            ContentDefinitionSerializer.Serialize(
                Path.Combine(source, "pack.xml"),
                new ContentPackDefinition
                {
                    ID = nativeID ?? name,
                    DisplayName = name,
                    Version = nativeVersion ?? version,
                }
            );
            File.WriteAllText(
                Path.Combine(source, "manifest.json"),
                "{\"name\":\"" + name + "\",\"version_number\":\"" + version + "\"}"
            );
            File.WriteAllText(Path.Combine(source, "payload.txt"), "Original payload");
            File.WriteAllText(Path.Combine(source, "second.txt"), "Second file");
            string archive = Path.Combine(folder, name + "-" + version + ".zip");
            ZipFile.CreateFromDirectory(source, archive);
            return archive;
        }

        /// <summary>
        /// Installs the selected fixture release without using a remote service.
        /// </summary>
        /// <param name="package">The cached package to install.</param>
        /// <param name="dependencies">The other cached dependency listings.</param>
        /// <returns>The installation completion.</returns>
        private Task InstallAsync(
            ThunderstorePackage package,
            params ThunderstorePackage[] dependencies
        ) =>
            store.InstallAsync(
                package,
                package.Latest,
                dependencies.Append(package).ToArray(),
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

        /// <summary>
        /// Locates the installed data file through the shared content path convention.
        /// </summary>
        /// <param name="name">The content folder identity.</param>
        /// <param name="version">The installed distribution release.</param>
        /// <returns>The installed payload path.</returns>
        private string PayloadPath(string name, string version = "1.0.0") =>
            Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                store
                    .GetInstalled()
                    .Single(item => item.Name == name && item.Version == version)
                    .Content.Single()
                    .Folder,
                "payload.txt"
            );

        /// <summary>
        /// Resolves the exact removed add-on version as a saved selection.
        /// </summary>
        private void AssertRetiredAddOnLoads()
        {
            ContentFileResolver resolver = ContentFileResolver.Discover(
                contentRoot,
                Path.Combine(contentRoot, "Packs", "base"),
                "base",
                "1.0.0",
                appliedModIDs: new[] { "retired" },
                appliedModVersions: new[] { "1.0.0" }
            );
            Assert.That(
                File.ReadAllText(resolver.ResolveFile("Pack/payload.txt")),
                Is.EqualTo("Retained artwork data")
            );
        }

        /// <summary>
        /// Clears the read-only test flag even if recovery moved the payload during the test.
        /// </summary>
        private void RestorePayloadAttributes()
        {
            foreach (
                string path in Directory.GetFiles(
                    folder,
                    "payload.txt",
                    SearchOption.AllDirectories
                )
            )
                File.SetAttributes(path, FileAttributes.Normal);
        }

        [Serializable]
        private sealed class RecoveryJournal
        {
            public string PreviousRegistry;
            public string NextRegistry;
            public RecoveryChange[] Changes;
            public bool RetainPrevious;
        }

        [Serializable]
        private sealed class RecoveryChange
        {
            public string Folder;
            public string Backup;
            public bool HadPrevious;
            public string RetainedRelease;
        }
    }
}
