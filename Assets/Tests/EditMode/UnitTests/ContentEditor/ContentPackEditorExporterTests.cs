using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentPackEditorExporterTests : ContentPackEditorTestBase
    {
        [Test]
        public async Task ConvertToModAsync_AncestorChainWouldChange_RejectsConversionWithoutWritingTheDestinationAsync()
        {
            using var project = CreateLoadableProject();
            foreach (string version in new[] { "1.0.0", "2.0.0" })
            {
                string root = Path.Combine(contentRoot, "Packs", "Ancestor" + version);
                Directory.CreateDirectory(root);
                ContentDefinitionSerializer.Serialize(
                    Path.Combine(root, "pack.xml"),
                    new ContentPackDefinition
                    {
                        ID = "ancestor",
                        DisplayName = "Ancestor",
                        Version = version,
                    }
                );
            }
            string manifest = Path.Combine(contentRoot, "Packs", "BasePack", "pack.xml");
            var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                manifest
            );
            definition.BasePackID = "ancestor";
            ContentDefinitionSerializer.Serialize(manifest, definition);
            var document = project.Documents.Single(item => item.Address == "Pack/pack.xml");
            var xml = XElement.Parse(document.Text);
            xml.Add(
                new XElement(
                    "InheritedPacks",
                    new XElement(
                        "Pack",
                        new XAttribute("ID", "base-pack"),
                        new XAttribute("Version", "1.0.0")
                    ),
                    new XElement(
                        "Pack",
                        new XAttribute("ID", "ancestor"),
                        new XAttribute("Version", "1.0.0")
                    )
                )
            );
            project.SetDocumentText(document, xml.ToString());
            new ContentInstallationRegistry
            {
                PackBindings = new[]
                {
                    new ContentPackBinding
                    {
                        ID = "base-pack",
                        Version = "1.0.0",
                        Parents = new[]
                        {
                            new ContentPackDependency { ID = "ancestor", Version = "2.0.0" },
                        },
                    },
                },
            }.Write(contentRoot);
            string destination = Path.Combine(contentRoot, "converted");

            var error = await ExpectFailureAsync<InvalidDataException>(() =>
                ContentPackEditorExporter.ConvertToModAsync(project, destination)
            );

            Assert.That(error.Message, Does.Contain("inherited releases differ"));
            Assert.That(Directory.Exists(destination), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ConvertToModAsync_OlderBaseReleasePinned_KeepsManifestAndOverlayOnThatReleaseAsync(
            bool recorded
        )
        {
            using ContentPackEditorProject source = CreateLoadableProject();
            var manifest = source.Documents.Single(document => document.Address == "Pack/pack.xml");
            XElement authored = XElement.Parse(manifest.Text);
            if (recorded)
                new ContentInstallationRegistry
                {
                    PackBindings = new[]
                    {
                        new ContentPackBinding
                        {
                            ID = source.ID,
                            Version = source.Version,
                            Parents = new[]
                            {
                                new ContentPackDependency { ID = "base-pack", Version = "1.0.0" },
                            },
                        },
                    },
                }.Write(contentRoot);
            else
            {
                authored.Add(
                    new XElement(
                        "InheritedPacks",
                        new XElement(
                            "Pack",
                            new XAttribute("ID", "base-pack"),
                            new XAttribute("Version", "1.0.0")
                        )
                    )
                );
                source.SetDocumentText(manifest, authored.ToString());
            }
            string installed = Path.Combine(contentRoot, "Packs", "BasePack");
            string newer = Path.Combine(contentRoot, "Packs", "NewerBase");
            foreach (
                string file in Directory.EnumerateFiles(installed, "*", SearchOption.AllDirectories)
            )
            {
                string target = Path.Combine(newer, Path.GetRelativePath(installed, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
            string path = Path.Combine(newer, "pack.xml");
            var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(path);
            definition.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(path, definition);
            string destination = Path.Combine(contentRoot, "converted");

            await ContentPackEditorExporter.ConvertToModAsync(source, destination);

            using var converted = ContentPackEditorStorage.OpenFolder(contentRoot, destination);
            Assert.That(converted.Mod.BasePackVersion, Is.EqualTo("1.0.0"));
            Assert.That(converted.CreateResolver().PackRootPaths.Last(), Is.EqualTo(installed));
        }

        [Test]
        public async Task ConvertToModAsync_DerivedPack_CopiesAssetsAndCampaignEditsAsync()
        {
            using ContentPackEditorProject source = CreateLoadableProject();
            string originalPath = Path.Combine(source.ProjectRootPath, "pack.xml");
            string originalManifest = File.ReadAllText(originalPath);
            string assets = Path.Combine(source.ProjectRootPath, "Assets");
            Directory.CreateDirectory(assets);
            File.Copy(
                Path.Combine(contentRoot, "Application", "Audio", "tone.wav"),
                Path.Combine(assets, "tone.wav")
            );
            ContentPackEditorDocument document = source.Documents.Single(item =>
                item.Address == "Pack/pack.xml"
            );
            XElement draft = XElement.Parse(document.Text);
            draft.SetElementValue("MainMenuMusicPath", "Pack/Assets/tone");
            source.SetDocumentText(document, draft.ToString());
            string destination = Path.Combine(contentRoot, "converted");

            await ContentPackEditorExporter.ConvertToModAsync(source, destination);

            using ContentPackEditorProject mod = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                destination
            );
            Assert.That(mod.Mod.BasePackID, Is.EqualTo("base-pack"));
            Assert.That(mod.Mod.BasePackVersion, Is.EqualTo("1.0.0"));
            Assert.That(mod.Definition.MainMenuMusicPath, Is.EqualTo("Pack/Assets/tone"));
            Assert.That(
                File.Exists(Path.Combine(destination, "Content", "Pack", "Assets", "tone.wav")),
                Is.True
            );
            Assert.That(File.ReadAllText(originalPath), Is.EqualTo(originalManifest));
        }

        [Test]
        public async Task WriteArchiveAsync_BundledVideo_RequiresPlaybackBeforeReplacingTheArchiveAsync()
        {
            using var project = CreateLoadableProject();
            string media = Directory
                .CreateDirectory(Path.Combine(project.PackRootPath, "Videos"))
                .FullName;
            string archive = Path.Combine(contentRoot, "release.zip");
            File.WriteAllText(archive, "existing archive");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--disable-videos") >= 0)
            {
                const string fileName = "clip.MP4";
                string video = Path.Combine(media, fileName);
                File.WriteAllText(video, "invalid video");
                var error = await ExpectFailureAsync<InvalidDataException>(() =>
                    ContentPackEditorExporter.WriteArchiveAsync(project, archive)
                );
                StringAssert.Contains(fileName, error.Message);
                StringAssert.Contains("Enable video playback", error.Message);
                Assert.AreEqual("existing archive", File.ReadAllText(archive));
                File.Move(video, Path.Combine(contentRoot, "Packs", "BasePack", fileName));
            }
            else
            {
                File.Copy(
                    Path.Combine(
                        UnityEngine.Application.dataPath,
                        "Tests/EditMode/UnitTests/ContentEditor/MediaFixtures/black-frame.webm"
                    ),
                    Path.Combine(media, "clip.webm")
                );
            }

            await ContentPackEditorExporter.WriteArchiveAsync(project, archive);
            using var result = ZipFile.OpenRead(archive);
            Assert.AreEqual(
                Array.IndexOf(Environment.GetCommandLineArgs(), "--disable-videos") < 0,
                result.Entries.Any(entry => entry.Name == "clip.webm")
            );
            Assert.IsFalse(result.Entries.Any(entry => entry.Name == "clip.MP4"));
        }

        [Test]
        public async Task ConvertToModAsync_ApplicationSound_PreservesItsPlaybackAddressAsync()
        {
            using var project = CreateLoadableProject();
            const string address = ApplicationSounds.ChatReceived + ".wav";
            string recording = Path.Combine(project.PackRootPath, address);
            Directory.CreateDirectory(Path.GetDirectoryName(recording));
            File.Copy(Path.Combine(contentRoot, "Application", "Audio", "tone.wav"), recording);
            string destination = Path.Combine(contentRoot, "converted");

            await ContentPackEditorExporter.ConvertToModAsync(project, destination);

            using var converted = ContentPackEditorStorage.OpenFolder(contentRoot, destination);
            Assert.That(
                converted.CreateResolver().ResolveFile(ApplicationSounds.ChatReceived, ".wav"),
                Is.EqualTo(
                    Path.Combine(
                        destination,
                        "Content",
                        address.Replace('/', Path.DirectorySeparatorChar)
                    )
                )
            );
        }

        [TestCase("Pack/Application/Audio/tone")]
        [TestCase("Pack/./Application/Audio/tone")]
        [TestCase("Pack/Audio/../Application/Audio/tone.wav")]
        public async Task ConvertToModAsync_PackAudioInsideApplicationFolder_KeepsThePackAddressAsync(
            string address
        )
        {
            using var project = CreateLoadableProject();
            string folder = Path.Combine(project.PackRootPath, "Application", "Audio");
            Directory.CreateDirectory(folder);
            File.Copy(
                Path.Combine(contentRoot, "Application", "Audio", "tone.wav"),
                Path.Combine(folder, "tone.wav")
            );
            var manifest = project.Documents.Single(document =>
                document.Address == "Pack/pack.xml"
            );
            XElement draft = XElement.Parse(manifest.Text);
            draft.SetElementValue("MainMenuMusicPath", address);
            project.SetDocumentText(manifest, draft.ToString());
            string destination = Path.Combine(contentRoot, "converted");

            await ContentPackEditorExporter.ConvertToModAsync(project, destination);

            using var converted = ContentPackEditorStorage.OpenFolder(contentRoot, destination);
            Assert.That(converted.CreateResolver().ResolveFile(address, ".wav"), Is.Not.Null);
        }

        [Test]
        public async Task WriteArchiveAsync_InvalidRawCost_DoesNotReplaceAnExistingArchiveAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorDocument document = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Buildings")
                .Document;
            XDocument xml = XDocument.Parse(document.Text);
            xml.Descendants("Building").First().SetElementValue("ConstructionCost", -1);
            project.SetDocumentText(document, xml.ToString());
            string archive = Path.Combine(contentRoot, "existing.zip");
            File.WriteAllText(archive, "existing archive");

            await ExpectFailureAsync<ArgumentException>(() =>
                ContentPackEditorExporter.WriteArchiveAsync(project, archive)
            );

            Assert.AreEqual("existing archive", File.ReadAllText(archive));
        }

        [Test]
        public async Task WriteArchiveAsync_LegalProductionRestriction_ExportsAndReturnsTheWarningAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord building = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.ID == "BDFA01");
            project.SetField(building.GetField("ProcessRate"), "0");
            string archive = Path.Combine(contentRoot, "warning.zip");

            IReadOnlyList<string> warnings = await ContentPackEditorExporter.WriteArchiveAsync(
                project,
                archive
            );

            Assert.IsTrue(File.Exists(archive));
            Assert.IsTrue(project.IsDirty);
            Assert.That(
                warnings,
                Has.Some.Contains("Building 'BDFA01' has a zero production rate")
            );
        }

        [Test]
        public async Task ValidateWorkingCopyAsync_ExternalEdit_LeavesConflictForSaveAsync()
        {
            using var project = CreateLoadableProject();
            string path = Path.Combine(project.ProjectRootPath, "pack.xml");
            var disk = XElement.Load(path);
            disk.SetElementValue("DisplayName", "External edit");
            disk.Save(path);
            project.SetReleaseVersion("2.0.0");

            await ContentPackEditorExporter.ValidateWorkingCopyAsync(
                project,
                null,
                CancellationToken.None,
                checkStartupAndMedia: false
            );

            var error = Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project));
            Assert.That(
                ContentPackEditorFileConflict.FromException(error)?.FilePath,
                Is.EqualTo(path)
            );
        }

        [Test]
        public async Task ValidateWorkingCopyAsync_UnsavedEdit_ValidatesItWithoutSavingAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord building = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.ID == "BDFA01");
            ContentPackEditorField rate = building.GetField("ProcessRate");
            string path = rate.Document.TargetPath;
            string saved = File.Exists(path) ? File.ReadAllText(path) : null;
            project.SetField(rate, "0");

            IReadOnlyList<string> warnings =
                await ContentPackEditorExporter.ValidateWorkingCopyAsync(
                    project,
                    null,
                    CancellationToken.None
                );

            Assert.That(
                warnings,
                Has.Some.Contains("Building 'BDFA01' has a zero production rate")
            );
            Assert.AreEqual(saved, File.Exists(path) ? File.ReadAllText(path) : null);
            Assert.IsTrue(project.IsDirty);
            Assert.IsTrue(project.CanUndo);
        }

        [Test]
        public async Task ValidateWorkingCopyAsync_ReopenedInvalidExitAnimation_ReportsGridAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            WriteTestPng(Path.Combine(project.PackRootPath, "Assets", "exit.png"), 128, 128);
            SetExitLayout(project, new XElement("AnimationImagePath", "Pack/Assets/exit"));
            ContentPackEditorStorage.Save(project);
            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );

            var error = await ExpectFailureAsync<ArgumentException>(() =>
                ContentPackEditorExporter.ValidateWorkingCopyAsync(
                    reopened,
                    null,
                    CancellationToken.None
                )
            );

            StringAssert.Contains("6 columns and 5 rows", error.Message);
        }

        [Test]
        public async Task ValidateWorkingCopyAsync_LocalMedia_ReadsReferencedMediaFromTheProjectAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            string assets = Path.Combine(project.PackRootPath, "Assets");
            Directory.CreateDirectory(assets);
            File.Copy(
                Path.Combine(contentRoot, "Application", "Audio", "tone.wav"),
                Path.Combine(assets, "tone.wav")
            );
            ContentPackEditorRecord manifest = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/pack.xml")
                .DocumentRecord;
            project.SetField(manifest.GetField("MainMenuMusicPath"), "Pack/Assets/tone");
            using FileStream unused = File.Open(
                Path.Combine(assets, "unused.mp4"),
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None
            );
            List<string> progress = new();

            await ContentPackEditorExporter.ValidateWorkingCopyAsync(
                project,
                progress.Add,
                CancellationToken.None
            );

            Assert.That(progress, Does.Contain("Checking media: Pack/Assets/tone"));
        }

        [Test]
        public async Task WriteArchiveAsync_TwoInheritedPacks_RecordsBothExactReleasesAsync()
        {
            ContentPackEditorProject parent = CreateLoadableProject();
            ContentPackEditorProject child = ContentPackEditorStorage.Create(
                contentRoot,
                parent.Definition.ID,
                "child-pack",
                "Child pack",
                "1.0.0"
            );
            string archivePath = Path.Combine(contentRoot, "child.zip");

            await ContentPackEditorExporter.WriteArchiveAsync(child, archivePath);

            using ZipArchive archive = ZipFile.OpenRead(archivePath);
            using StreamReader reader = new StreamReader(archive.GetEntry("pack.xml").Open());
            var manifest = ContentDefinitionSerializer.DeserializeText<ContentPackDefinition>(
                reader.ReadToEnd()
            );
            Assert.That(
                manifest.InheritedPacks.Select(pack => (pack.ID, pack.Version)),
                Is.EqualTo(new[] { ("sample-pack", "1.0.0"), ("base-pack", "1.0.0") })
            );
        }

        [Test]
        public async Task WriteSnapshotAsync_UnsavedProject_PreservesSourceAndWritesIndependentCopyAsync()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument units = project.Documents.Single(document =>
                document.Address == "Pack/Data/units.xml"
            );
            units.SetText("<Units><Unit ID='edited'/></Units>");
            string destination = Path.Combine(contentRoot, "Copies", "Copy");

            Directory.CreateDirectory(destination);
            await ContentPackEditorExporter.WriteSnapshotAsync(
                project,
                destination,
                CancellationToken.None
            );
            ContentPackEditorProject copy = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                destination
            );

            Assert.AreEqual("sample-pack", copy.Definition.ID);
            Assert.AreEqual("base-pack", copy.Definition.BasePackID);
            Assert.IsFalse(copy.IsDirty);
            Assert.IsTrue(project.IsDirty);
            Assert.AreEqual(
                System.Xml.Linq.XElement.Parse(units.Text).ToString(),
                System
                    .Xml.Linq.XElement.Parse(
                        copy.Documents.Single(document => document.Address == units.Address).Text
                    )
                    .ToString()
            );
            Assert.IsFalse(File.Exists(units.TargetPath));
            Assert.AreEqual(
                "sample-pack",
                ContentPackEditorStorage.OpenFolder(contentRoot, project.PackRootPath).Definition.ID
            );
        }

        [Test]
        public async Task WriteArchiveAsync_UnsavedEditsAndLocalMedia_IncludesOverridesWithoutCopyingBaseContentAsync()
        {
            ContentPackEditorProject project = ContentEditorTestData.CreateLoadableProject(
                contentRoot
            );
            string[] baselineFiles = Directory
                .GetFiles(project.PackRootPath, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(project.PackRootPath, path).Replace('\\', '/'))
                .ToArray();
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            ContentPackEditorDocument units = officer.Catalog.Document;
            project.SetField(officer.GetField("DisplayName"), "Edited officer");
            string source = Path.Combine(contentRoot, "sound.wav");
            byte[] media = { 1, 2, 3, 4, 5 };
            File.WriteAllBytes(source, media);
            ContentPackEditorStorage.ImportAsset(project, source);
            string archivePath = Path.Combine(contentRoot, "export.zip");

            int checks = 0;
            await ContentPackEditorExporter.WriteArchiveAsync(
                project,
                archivePath,
                message =>
                {
                    if (++checks % 100 == 0)
                        TestContext.Progress.WriteLine($"Validation check {checks}: {message}");
                }
            );

            using ZipArchive archive = ZipFile.OpenRead(archivePath);
            Assert.IsNotNull(archive.GetEntry("pack.xml"));
            CollectionAssert.AreEquivalent(
                baselineFiles.Concat(new[] { units.Address[5..], "Assets/sound.wav" }).Distinct(),
                archive.Entries.Select(entry => entry.FullName)
            );
            using StreamReader text = new StreamReader(archive.GetEntry(units.Address[5..]).Open());
            string exported = text.ReadToEnd();
            Assert.IsTrue(ContentXmlOverrides.IsOverlay(exported));
            Assert.AreEqual(
                System.Xml.Linq.XElement.Parse(units.Text).ToString(),
                System
                    .Xml.Linq.XElement.Parse(
                        ContentXmlOverrides.Merge(File.ReadAllText(units.SourcePath), exported)
                    )
                    .ToString()
            );
            using Stream asset = archive.GetEntry("Assets/sound.wav").Open();
            using MemoryStream buffer = new MemoryStream();
            asset.CopyTo(buffer);
            CollectionAssert.AreEqual(media, buffer.ToArray());
            Assert.IsTrue(project.IsDirty);
        }

        [Test]
        public async Task WriteArchiveAsync_UnsavedStartupFailure_PreservesTheExistingArchiveAndWorkingProjectAsync()
        {
            ContentPackEditorProject project = ContentEditorTestData.CreateLoadableProject(
                contentRoot
            );
            ContentPackEditorDocument generation = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Starting setup")
                .Document;
            XDocument xml = XDocument.Parse(generation.Text);
            xml.Descendants("OfficerInstanceID").First().Value = "missing-export-officer";
            project.SetDocumentText(generation, xml.ToString());
            string output = Path.Combine(contentRoot, "existing.zip");
            File.WriteAllText(output, "existing archive");

            InvalidDataException error = await ExpectFailureAsync<InvalidDataException>(() =>
                ContentPackEditorExporter.WriteArchiveAsync(project, output)
            );

            StringAssert.Contains("missing-export-officer", error.Message);
            Assert.AreEqual("existing archive", File.ReadAllText(output));
            Assert.IsFalse(File.Exists(generation.TargetPath));
            Assert.IsTrue(project.IsDirty);
        }

        [Test]
        public async Task WriteArchiveAsync_CorruptReferencedImage_PreservesTheArchiveAndUnsavedProjectAsync()
        {
            ContentPackEditorProject project = ContentEditorTestData.CreateLoadableProject(
                contentRoot
            );
            string badFile = Path.Combine(contentRoot, "corrupt.png");
            File.WriteAllText(badFile, "Not a PNG file.");
            string address = ContentPackEditorStorage.ImportAsset(project, badFile);
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            project.SetField(officer.GetField("DisplayImagePath"), address);
            string output = Path.Combine(contentRoot, "existing.zip");
            File.WriteAllText(output, "existing archive");

            InvalidDataException failure = await ExpectFailureAsync<InvalidDataException>(() =>
                ContentPackEditorExporter.WriteArchiveAsync(project, output)
            );

            StringAssert.Contains(
                "Pack/Factions/Alliance/Units/Officers/" + officer.ID + "/display",
                failure.Message
            );
            Assert.AreEqual("existing archive", File.ReadAllText(output));
            Assert.IsTrue(project.IsDirty);
            Assert.IsFalse(File.Exists(officer.Catalog.Document.TargetPath));
        }

        [Test]
        public async Task WriteArchiveAsync_CancelledAfterStarting_PreservesExistingOutputAndUnsavedEditsAsync()
        {
            ContentPackEditorProject project = ContentEditorTestData.CreateLoadableProject(
                contentRoot
            );
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            project.SetField(officer.GetField("DisplayName"), "Unsaved officer");
            string output = Path.Combine(contentRoot, "existing.zip");
            File.WriteAllText(output, "existing archive");
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            Task pending = ContentPackEditorExporter.WriteArchiveAsync(
                project,
                output,
                cancellationToken: cancellation.Token
            );
            Assert.IsFalse(pending.IsCompleted);

            cancellation.Cancel();
            try
            {
                await pending;
                Assert.Fail("Export must observe cancellation.");
            }
            catch (OperationCanceledException) { }

            Assert.AreEqual("existing archive", File.ReadAllText(output));
            Assert.AreEqual("Unsaved officer", officer.Name);
            Assert.IsTrue(project.IsDirty);
            Assert.IsFalse(File.Exists(officer.Catalog.Document.TargetPath));
            Assert.IsFalse(Directory.EnumerateFiles(contentRoot, "existing.zip.*.tmp").Any());
        }

        [Test]
        public async Task WriteArchiveAsync_MalformedWorkingDocument_PreservesExistingArchiveAsync()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            project
                .Documents.Single(document => document.Address == "Pack/Data/units.xml")
                .SetText("<Units>");
            string output = Path.Combine(contentRoot, "export.zip");
            File.WriteAllText(output, "existing archive");

            await ExpectFailureAsync<XmlException>(() =>
                ContentPackEditorExporter.WriteArchiveAsync(project, output)
            );

            Assert.AreEqual("existing archive", File.ReadAllText(output));
        }

        [Test]
        public void WriteArchiveAsync_DestinationInsideSource_RejectsRecursiveCopy()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            string output = Path.Combine(project.PackRootPath, "Nested.zip");

            Assert.ThrowsAsync<IOException>(() =>
                ContentPackEditorExporter.WriteArchiveAsync(project, output)
            );

            Assert.IsFalse(File.Exists(output));
        }
    }
}
