using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests.ContentEditor.Publishing
{
    [TestFixture]
    public sealed class ThunderstorePackageExporterTests : ContentPackEditorTestBase
    {
        [TestCase("mod.xml")]
        [TestCase("pack.xml")]
        public async Task WriteArchiveAsync_NestedProject_KeepsExistingArchiveUntouched(
            string manifest
        )
        {
            using var project = CreateLoadableProject();
            string nested = Path.Combine(project.ProjectRootPath, "drafts", "next");
            Directory.CreateDirectory(
                Path.Combine(nested, ContentEditorPublishingStorage.DirectoryName)
            );
            File.Copy(
                Path.Combine(project.ProjectRootPath, "pack.xml"),
                Path.Combine(nested, manifest)
            );
            File.WriteAllText(
                Path.Combine(nested, ContentEditorPublishingStorage.DirectoryName, "settings.json"),
                "{}"
            );
            string destination = Path.Combine(contentRoot, "release.zip");
            File.WriteAllText(destination, "previous release");

            var error = await ExpectFailureAsync<IOException>(() =>
                ThunderstorePackageExporter.WriteArchiveAsync(
                    project,
                    CreateSettings(project),
                    destination
                )
            );

            Assert.That(error.Message, Does.Contain(nested));
            Assert.That(File.ReadAllText(destination), Is.EqualTo("previous release"));
        }

        [TestCase(".publishing")]
        [TestCase("draft/.rebellion2-editor")]
        [TestCase(".git")]
        public async Task WriteArchiveAsync_ReferencedDocumentInPrivateFolder_RejectsExportAsync(
            string directory
        )
        {
            using var project = CreateLoadableProject();
            string relative = directory + "/buildings.xml";
            string target = Path.Combine(project.ProjectRootPath, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            var buildings = project.Documents.Single(item =>
                item.Address == "Pack/" + project.Definition.BuildingsPath
            );
            File.WriteAllText(target, buildings.Text);
            string path = Path.Combine(project.ProjectRootPath, "pack.xml");
            var manifest = XElement.Load(path);
            manifest.SetElementValue("BuildingsPath", relative);
            manifest.Save(path);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );
            string destination = Path.Combine(contentRoot, "release.zip");

            var error = await ExpectFailureAsync<IOException>(() =>
                ThunderstorePackageExporter.WriteArchiveAsync(
                    reopened,
                    CreateSettings(reopened),
                    destination
                )
            );

            Assert.That(error.Message, Does.Contain("private folder"));
            Assert.That(File.Exists(destination), Is.False);
        }

        [Test]
        public async Task WriteArchiveAsync_ChangedPackManifest_ReportsDiskConflictAsync()
        {
            using var project = CreateLoadableProject();
            string path = Path.Combine(project.ProjectRootPath, "pack.xml");
            var manifest = XElement.Load(path);
            manifest.SetElementValue("Version", "4.2.1");
            manifest.Save(path);

            var error = await ExpectFailureAsync<IOException>(() =>
                ThunderstorePackageExporter.WriteArchiveAsync(
                    project,
                    CreateSettings(project),
                    Path.Combine(contentRoot, "release.zip")
                )
            );

            Assert.That(
                ContentPackEditorFileConflict.FromException(error)?.FilePath,
                Is.EqualTo(path)
            );
        }

        [Test]
        public async Task WriteArchiveAsync_EditedReleaseVersion_UsesSameVersionInBothManifests()
        {
            using var project = CreateLoadableProject();
            project.SetReleaseVersion("2.3.4");
            string destination = Path.Combine(contentRoot, "release.zip");

            await ThunderstorePackageExporter.WriteArchiveAsync(
                project,
                CreateSettings(project),
                destination
            );

            using var archive = ZipFile.OpenRead(destination);
            using var listing = new StreamReader(archive.GetEntry("manifest.json").Open());
            using var native = archive.GetEntry("Mods/" + project.ID + "/pack.xml").Open();
            Assert.That(
                JsonUtility.FromJson<Manifest>(listing.ReadToEnd()).version_number,
                Is.EqualTo("2.3.4")
            );
            Assert.That(XDocument.Load(native).Root.Element("Version")?.Value, Is.EqualTo("2.3.4"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task WriteArchiveAsync_DraftVersion_UpdatesOnlyReleaseManifestsAsync(
            bool addOn
        )
        {
            using var pack = CreateLoadableProject();
            using var mod = addOn
                ? ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    pack.BasePackID,
                    Path.Combine(contentRoot, "working-mod"),
                    "working-mod",
                    "Working mod",
                    "1.0.0",
                    asMod: true
                )
                : null;
            var project = mod ?? pack;
            var source = Path.Combine(project.ProjectRootPath, "pack.xml");
            var before = File.ReadAllText(source);
            string version = project.Version;
            var settings = CreateSettings(project);
            settings.ReleaseVersion = "5.4.3";
            string destination = Path.Combine(contentRoot, "draft-release.zip");

            await ThunderstorePackageExporter.WriteArchiveAsync(project, settings, destination);

            using var archive = ZipFile.OpenRead(destination);
            using var listing = new StreamReader(archive.GetEntry("manifest.json").Open());
            using var native = archive.GetEntry("Mods/" + project.ID + "/pack.xml").Open();
            Assert.That(
                JsonUtility.FromJson<Manifest>(listing.ReadToEnd()).version_number,
                Is.EqualTo("5.4.3")
            );
            Assert.That(XDocument.Load(native).Root.Element("Version")?.Value, Is.EqualTo("5.4.3"));
            Assert.That(project.Version, Is.EqualTo(version));
            Assert.That(File.ReadAllText(source), Is.EqualTo(before));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task WriteArchiveAsync_BackupSource_InstallsWithoutShippingSourceAsync(
            bool thunderstore
        )
        {
            using var baseline = CreateLoadableProject();
            using var mod = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                baseline.BasePackID,
                Path.Combine(contentRoot, "working"),
                "backup-mod",
                "Backup mod",
                "1.0.0",
                asMod: true
            );
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            var obj = Directory.CreateDirectory(Path.Combine(code.Source, "obj"));
            File.WriteAllText(Path.Combine(obj.FullName, "project.assets.json"), code.Source);
            var bin = Directory.CreateDirectory(Path.Combine(code.Source, "bin", "Debug"));
            File.WriteAllText(Path.Combine(bin.FullName, "draft.dll"), "IDE output");
            var settings = Directory.CreateDirectory(Path.Combine(code.Source, "Properties"));
            File.WriteAllText(Path.Combine(settings.FullName, "launchSettings.json"), code.Source);
            File.WriteAllText(code.ProjectPath + ".user", code.Source);
            Directory.Move(code.Source, Path.Combine(mod.ProjectRootPath, "Source-old"));
            var sibling = Directory.CreateDirectory(
                Path.Combine(mod.ProjectRootPath, "Source-old-art")
            );
            File.WriteAllText(Path.Combine(sibling.FullName, "credits.txt"), "mod artwork");
            File.WriteAllText(Path.Combine(mod.ProjectRootPath, "Mod.CS"), "private draft");
            File.WriteAllText(Path.Combine(mod.ProjectRootPath, "build.PS1"), "local build script");
            await ContentPackEditorExporter.ValidateWorkingCopyAsync(
                mod,
                null,
                CancellationToken.None
            );
            string archive = Path.Combine(contentRoot, "backup.zip");
            if (thunderstore)
                await ThunderstorePackageExporter.WriteArchiveAsync(
                    mod,
                    CreateSettings(mod),
                    archive
                );
            else
                await ContentPackEditorExporter.WriteArchiveAsync(mod, archive);

            using var zip = ZipFile.OpenRead(archive);
            Assert.IsFalse(
                zip.Entries.Any(entry =>
                    entry.Name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.Contains("Source-old/")
                    || entry.Name == "build.PS1"
                )
            );
            Assert.IsTrue(
                zip.Entries.Any(entry =>
                    entry.FullName.EndsWith("Source-old-art/credits.txt", StringComparison.Ordinal)
                )
            );
            var store = new ModPackageStore(contentRoot, new ThunderstoreClient());
            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
        }

        [Test]
        public async Task WriteArchiveAsync_PackageWithVideo_NeverPublishesUncheckedVideoAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            var settings = CreateSettings(project);
            string destination = Path.Combine(contentRoot, "package.zip");
            string video = Path.Combine(project.PackRootPath, "intro.WebM");
            File.Copy(
                Path.Combine(
                    Application.dataPath,
                    "Tests/EditMode/UnitTests/ContentEditor/MediaFixtures/black-frame.webm"
                ),
                video
            );
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--disable-videos") >= 0)
            {
                var error = await ExpectFailureAsync<InvalidDataException>(() =>
                    ThunderstorePackageExporter.WriteArchiveAsync(project, settings, destination)
                );
                StringAssert.Contains("intro.WebM", error.Message);
                Assert.IsFalse(File.Exists(destination));
                string history = Directory
                    .CreateDirectory(
                        Path.Combine(project.PackRootPath, ContentEditorAssetChange.EditorDirectory)
                    )
                    .FullName;
                File.Move(video, Path.Combine(history, "intro.WebM"));
            }
            await ThunderstorePackageExporter.WriteArchiveAsync(project, settings, destination);
            using var archive = ZipFile.OpenRead(destination);
            Assert.AreEqual(
                Array.IndexOf(Environment.GetCommandLineArgs(), "--disable-videos") < 0,
                archive.Entries.Any(entry => entry.Name == "intro.WebM")
            );
        }

        [TestCase("Team-Dependency-1.2.3")]
        [TestCase("team-name-pack-name-1.2.3")]
        public async Task WriteArchiveAsync_PinnedDependencies_ExportsMetadataAndExcludesPrivateDraftsAsync(
            string dependency
        )
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentEditorPublishingSettings settings = CreateSettings(project);
            settings.Dependencies = dependency;
            ContentEditorPublishingStorage.Save(project, settings);
            string editor = Path.Combine(
                project.PackRootPath,
                ContentEditorAssetChange.EditorDirectory
            );
            Directory.CreateDirectory(editor);
            File.WriteAllText(Path.Combine(editor, "private.json"), "private");
            string destination = Path.Combine(contentRoot, "release.zip");

            await ThunderstorePackageExporter.WriteArchiveAsync(project, settings, destination);

            using ZipArchive archive = ZipFile.OpenRead(destination);
            string[] paths = archive.Entries.Select(entry => entry.FullName).ToArray();
            CollectionAssert.Contains(paths, "Mods/" + project.Definition.ID + "/pack.xml");
            CollectionAssert.Contains(paths, "icon.png");
            Assert.That(
                paths.Any(path =>
                    path.Contains(".publishing")
                    || path.Contains(ContentEditorAssetChange.EditorDirectory)
                ),
                Is.False
            );
            using var manifestReader = new StreamReader(archive.GetEntry("manifest.json").Open());
            Manifest manifest = JsonUtility.FromJson<Manifest>(manifestReader.ReadToEnd());
            Assert.That(manifest.name, Is.EqualTo(settings.PackageName));
            Assert.That(manifest.version_number, Is.EqualTo(project.Definition.Version));
            Assert.That(manifest.description, Is.EqualTo(settings.Description));
            Assert.That(manifest.website_url, Is.EqualTo(settings.WebsiteUrl));
            using var changelog = new StreamReader(archive.GetEntry("CHANGELOG.md").Open());
            Assert.That(changelog.ReadToEnd(), Is.EqualTo(settings.Changelog));
            CollectionAssert.AreEqual(new[] { dependency }, manifest.dependencies);
            using var readme = new StreamReader(archive.GetEntry("README.md").Open());
            Assert.That(readme.ReadToEnd(), Is.EqualTo(settings.Readme));
        }

        [TestCase("CountBuggula_Mod", "ExistingMod")]
        [TestCase("Mixed-Pack_Name", "EXISTING_MOD")]
        public async Task WriteArchiveAsync_MixedCaseIdentity_PreservesPackAndListingNamesAsync(
            string packID,
            string listingName
        )
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorDocument definition = project.Documents.Single(document =>
                document.Address == "Pack/pack.xml"
            );
            XDocument xml = XDocument.Parse(definition.Text);
            xml.Root.Element("ID").Value = packID;
            project.SetDocumentText(definition, xml.ToString());
            ContentPackEditorStorage.Save(project);
            ContentEditorPublishingSettings settings = CreateSettings(project);
            settings.PackageName = listingName;
            string destination = Path.Combine(contentRoot, "release.zip");

            await ThunderstorePackageExporter.WriteArchiveAsync(project, settings, destination);

            using ZipArchive archive = ZipFile.OpenRead(destination);
            using Stream pack = archive.GetEntry("Mods/" + packID + "/pack.xml").Open();
            Assert.AreEqual(packID, XDocument.Load(pack).Root.Element("ID")?.Value);
            using StreamReader manifest = new(archive.GetEntry("manifest.json").Open());
            Assert.AreEqual(listingName, JsonUtility.FromJson<Manifest>(manifest.ReadToEnd()).name);
        }

        [TestCase("team-name-pack-name-1.2.3-beta")]
        [TestCase("team-name-pack-name-01.2.3")]
        public async Task WriteArchiveAsync_InvalidDependencyVersion_RejectsArchiveAsync(
            string dependency
        )
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentEditorPublishingSettings settings = CreateSettings(project);
            settings.Dependencies = dependency;
            string destination = Path.Combine(contentRoot, "release.zip");

            await ExpectFailureAsync<ArgumentException>(() =>
                ThunderstorePackageExporter.WriteArchiveAsync(project, settings, destination)
            );

            Assert.That(File.Exists(destination), Is.False);
        }

        [Test]
        public async Task WriteArchiveAsync_LocalImport_RetainsPackIdentityAndAuthoredVersionAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            string destination = Path.Combine(contentRoot, "release.zip");
            await ThunderstorePackageExporter.WriteArchiveAsync(
                project,
                CreateSettings(project),
                destination
            );
            var store = new ModPackageStore(
                Path.Combine(contentRoot, "installation", "Content"),
                new ThunderstoreClient()
            );

            await store.InstallLocalAsync(
                destination,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );

            InstalledModContent pack = store.GetInstalled().Single().Content.Single();
            Assert.That(pack.IsPack, Is.True);
            Assert.That(pack.ID, Is.EqualTo(project.Definition.ID));
            Assert.That(pack.Version, Is.EqualTo(project.Definition.Version));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task WriteArchiveAsync_ValidationFailsOrCanceled_PreservesDestinationAndUnsavedEditsAsync(
            bool canceled
        )
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentEditorPublishingSettings settings = CreateSettings(project);
            ContentPackEditorRecord building = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Building" && record.GetField("ProcessRate").Value != "0"
                );
            project.SetField(building.GetField("ProcessRate"), "0");
            string destination = Path.Combine(contentRoot, "release.zip");
            File.WriteAllText(destination, "existing release");
            if (!canceled)
                settings.PackageName = "";
            if (canceled)
                await ExpectFailureAsync<OperationCanceledException>(() =>
                    ThunderstorePackageExporter.WriteArchiveAsync(
                        project,
                        settings,
                        destination,
                        cancellationToken: new CancellationToken(true)
                    )
                );
            else
                await ExpectFailureAsync<ArgumentException>(() =>
                    ThunderstorePackageExporter.WriteArchiveAsync(project, settings, destination)
                );
            Assert.That(File.ReadAllText(destination), Is.EqualTo("existing release"));
            Assert.That(project.IsDirty, Is.True);
            Assert.That(building.GetField("ProcessRate").Value, Is.EqualTo("0"));
        }

        [Test]
        public async Task WriteArchiveAsync_StackableMod_UsesItsOwnReleaseIdentityAsync()
        {
            using ContentPackEditorProject baseline = CreateLoadableProject();
            using ContentPackEditorProject mod = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                baseline.BasePackID,
                Path.Combine(contentRoot, "authoring-mod"),
                "release-mod",
                "Release mod",
                "3.2.1",
                asMod: true
            );
            ContentEditorPublishingSettings settings = CreateSettings(mod);
            ContentEditorPublishingStorage.Save(mod, settings);
            string destination = Path.Combine(contentRoot, "mod-release.zip");

            await ThunderstorePackageExporter.WriteArchiveAsync(mod, settings, destination);

            using ZipArchive archive = ZipFile.OpenRead(destination);
            using Stream packageManifest = archive.GetEntry("Mods/release-mod/pack.xml").Open();
            Assert.That(
                System.Xml.Linq.XElement.Load(packageManifest).Attribute("Type")?.Value,
                Is.EqualTo("Mod")
            );
            Assert.That(
                archive.Entries.Any(entry => entry.FullName.Contains(".publishing")),
                Is.False
            );
            using var manifestReader = new StreamReader(archive.GetEntry("manifest.json").Open());
            Manifest manifest = JsonUtility.FromJson<Manifest>(manifestReader.ReadToEnd());
            Assert.That(manifest.version_number, Is.EqualTo("3.2.1"));
        }

        [Test]
        public async Task WriteArchiveAsync_NestedDestination_RejectsWritingInsideWorkingProjectAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            string destination = Path.Combine(project.PackRootPath, "release.zip");
            await ExpectFailureAsync<IOException>(() =>
                ThunderstorePackageExporter.WriteArchiveAsync(
                    project,
                    CreateSettings(project),
                    destination
                )
            );
            Assert.That(File.Exists(destination), Is.False);
        }

        /// <summary>
        /// Creates valid listing metadata with an independently owned icon.
        /// </summary>
        /// <param name="project">The authored project.</param>
        /// <returns>The listing used by export checks.</returns>
        private ContentEditorPublishingSettings CreateSettings(ContentPackEditorProject project)
        {
            Texture2D icon = new(256, 256, TextureFormat.RGBA32, false);
            string path = Path.Combine(contentRoot, "icon.png");
            try
            {
                File.WriteAllBytes(path, icon.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(icon);
            }
            return new ContentEditorPublishingSettings
            {
                PackageName = project.ID.Replace('-', '_'),
                Description = "Sample content",
                WebsiteUrl = "https://example.com",
                Changelog = "Release notes",
                Readme = "# Sample\n",
                IconPath = path,
            };
        }

        [Serializable]
        private sealed class Manifest
        {
            public string name;
            public string version_number;
            public string description;
            public string website_url;
            public string[] dependencies;
        }
    }
}
