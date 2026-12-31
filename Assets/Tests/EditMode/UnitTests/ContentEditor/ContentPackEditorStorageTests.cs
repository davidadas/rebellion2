using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentPackEditorStorageTests : ContentPackEditorTestBase
    {
        [Test]
        public void SaveModCompatibility_ChangingPreview_DoesNotPinTheMod()
        {
            using var other = CreateWorkingProject();
            string folder = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                "new-ui"
            );
            using var project = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                folder,
                "new-ui",
                "New UI",
                "1.0.0",
                asMod: true,
                clientOnly: true,
                allPacks: true
            );
            string manifest = Path.Combine(folder, "pack.xml");
            string original = File.ReadAllText(manifest);
            Assert.That(XElement.Parse(original).Element("BasePackID"), Is.Null);
            Assert.That(XElement.Parse(original).Element("BasePackVersion"), Is.Null);
            Assert.That(project.Mod.SupportsAllPacks, Is.True);
            Assert.That(project.Definition.ID, Is.EqualTo("base-pack"));

            SetExitLayout(project, new XElement("X", 15));
            ContentPackEditorStorage.Save(project);
            using var preview = ContentPackEditorStorage.SaveModCompatibility(
                project,
                other.Definition,
                true,
                true
            );
            Assert.That(File.ReadAllText(manifest), Is.EqualTo(original));
            Assert.That(preview.Definition.ID, Is.EqualTo(other.ID));
            Assert.That(preview.Mod.SupportsAllPacks, Is.True);
            Assert.That(
                preview.GetCatalogs().Single(c => c.Document.IsModPackOverlay).Document.Text,
                Does.Contain("<X>15</X>")
            );

            using var pinned = ContentPackEditorStorage.SaveModCompatibility(
                preview,
                other.Definition,
                true,
                false
            );
            Assert.That(pinned.Mod.BasePackID, Is.EqualTo(other.ID));
            Assert.That(pinned.Mod.BasePackVersion, Is.EqualTo(other.Version));
            Assert.That(pinned.Mod.ClientOnly, Is.True);
            using var universal = ContentPackEditorStorage.SaveModCompatibility(
                pinned,
                project.Definition,
                true,
                true
            );
            Assert.That(universal.Mod.SupportsAllPacks, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SaveModCompatibility_ScopedRequirement_RejectsConversionBeforeWriting(
            bool transitive
        )
        {
            string mods = ContentFileResolver.ResolveModsRootPath(contentRoot);
            using var support = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(mods, "support"),
                "support",
                "Support",
                "1.0.0",
                asMod: true,
                clientOnly: true
            );
            string required = "support";
            if (transitive)
            {
                required = "intermediate";
                string folder = Path.Combine(mods, required);
                Directory.CreateDirectory(folder);
                File.WriteAllText(
                    Path.Combine(folder, "mod.xml"),
                    "<ContentModDefinition><ID>intermediate</ID><Version>1.0.0</Version>"
                        + "<DisplayName>Intermediate</DisplayName><ClientOnly>true</ClientOnly>"
                        + "<Requires><Mod><ID>support</ID></Mod></Requires></ContentModDefinition>"
                );
            }
            string path = Path.Combine(mods, "visual");
            using var project = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                path,
                "visual",
                "Visual",
                "1.0.0",
                asMod: true,
                clientOnly: true
            );
            using var pinned = ContentPackEditorStorage.SaveModRule(
                project,
                ContentEditorModRule.Requires,
                new[] { required }
            );
            string manifest = Path.Combine(path, "pack.xml");
            byte[] before = File.ReadAllBytes(manifest);

            var error = Assert.Throws<InvalidOperationException>(() =>
                ContentPackEditorStorage.SaveModCompatibility(pinned, pinned.Definition, true, true)
            );

            Assert.That(error.Message, Does.Contain("support").And.Contain("base-pack"));
            Assert.That(File.ReadAllBytes(manifest), Is.EqualTo(before));
            using var reopened = ContentPackEditorStorage.OpenFolder(contentRoot, path);
            Assert.That(reopened.Mod.BasePackID, Is.EqualTo("base-pack"));
        }

        [Test]
        public void SaveModCompatibility_GameplayFiles_RejectsConversionWithoutChangingManifest()
        {
            using var project = CreateWorkingMod("balance", "balance");
            string manifest = project.ModManifest.TargetPath;
            string original = File.ReadAllText(manifest);
            Directory.CreateDirectory(project.PackRootPath);
            File.WriteAllText(
                Path.Combine(project.PackRootPath, "pack.xml"),
                "<ContentPack Inherit='true'><DefaultScenarioID>new</DefaultScenarioID></ContentPack>"
            );
            Assert.Throws<InvalidDataException>(() =>
                ContentPackEditorStorage.SaveModCompatibility(
                    project,
                    project.Definition,
                    true,
                    true
                )
            );
            Assert.That(File.ReadAllText(manifest), Is.EqualTo(original));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SaveModCompatibility_EnabledModChangesPack_PreservesUnrelatedMods(
            bool universal
        )
        {
            var pack = TestPackFixture.Install(contentRoot);
            string id = pack.Definition.ID;
            string version = pack.Definition.Version;
            using var alternate = ContentPackEditorStorage.Create(
                contentRoot,
                id,
                "alternate",
                "Alternate",
                "1.0.0"
            );
            string projects = ContentFileResolver.ResolveProjectsRootPath(contentRoot);
            using var draft = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                id,
                Path.Combine(projects, "work"),
                "art",
                "Art",
                "1.0.0",
                asMod: true,
                clientOnly: universal,
                allPacks: universal
            );
            using var unrelated = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                id,
                Path.Combine(projects, "keep"),
                "other",
                "Other",
                "1.1.0",
                asMod: true
            );
            TestPackFixture.AddCampaign(
                (universal ? unrelated : draft).PackRootPath,
                pack,
                "custom"
            );
            var selection = new UserContentSettings();
            selection.SetActivePack(id, version, "custom");
            selection.SetModLoadOrder(
                id,
                new[] { "art", "other" },
                new[] { "1.0.0", "1.1.0" },
                version,
                modProjectFolders: new[] { "work", "keep" }
            );
            if (universal)
                selection.SetModLoadOrder(
                    alternate.ID,
                    new[] { "art" },
                    new[] { "1.0.0" },
                    alternate.Version,
                    modProjectFolders: new[] { "work" }
                );

            WithLibrarySelection(
                selection,
                () =>
                {
                    Assert.That(
                        TestPackFixture
                            .RestartWithSelection(pack)
                            .FileResolver.Mods.Select(mod => mod.ID),
                        Is.EquivalentTo(new[] { "art", "other" })
                    );
                    using var updated = ContentPackEditorStorage.SaveModCompatibility(
                        draft,
                        alternate.Definition,
                        universal,
                        false
                    );
                    var remaining = TestPackFixture
                        .RestartWithSelection(pack)
                        .FileResolver.Mods.Single();
                    Assert.That(
                        (remaining.ID, remaining.Version, remaining.ProjectFolder),
                        Is.EqualTo(("other", "1.1.0", "keep"))
                    );
                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.ActiveScenarioID,
                        Is.EqualTo(universal ? "custom" : pack.Scenario.ID)
                    );
                    Assert.That(saved.GetModVersions(id, version), Is.EqualTo(new[] { "1.1.0" }));
                    Assert.That(
                        saved.GetModProjectFolders(alternate.ID, alternate.Version),
                        Is.EqualTo(universal ? new[] { "work" } : Array.Empty<string>())
                    );
                }
            );
        }

        [TestCase("sibling")]
        [TestCase("")]
        public void SaveModCompatibility_AnotherCopySelected_KeepsSelection(string folder)
        {
            using var draft = CreateWorkingMod("work", "art");
            using var alternate = CreateWorkingProject();
            var selection = new UserContentSettings();
            selection.SetModLoadOrder(
                "base-pack",
                new[] { "art" },
                new[] { draft.Version },
                draft.Definition.Version,
                modProjectFolders: new[] { folder }
            );
            WithLibrarySelection(
                selection,
                () =>
                {
                    using var updated = ContentPackEditorStorage.SaveModCompatibility(
                        draft,
                        alternate.Definition,
                        false,
                        false
                    );
                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.GetModLoadOrder("base-pack"), Is.EqualTo(new[] { "art" }));
                    Assert.That(
                        saved.GetModProjectFolders("base-pack"),
                        Is.EqualTo(new[] { folder })
                    );
                }
            );
        }

        [Test]
        public void SaveModCompatibility_EnabledDependent_LeavesManifestAndSelectionUntouched()
        {
            using var child = OpenDependentProject();
            using var helper = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                Path.Combine(ContentFileResolver.ResolveProjectsRootPath(contentRoot), "draft")
            );
            using var alternate = CreateWorkingProject();
            var selection = new UserContentSettings();
            selection.SetModLoadOrder(
                "base-pack",
                new[] { "helper", "child" },
                new[] { "1.0.0", "1.0.0" },
                helper.Definition.Version,
                modProjectFolders: new[] { "draft", "child" }
            );
            WithLibrarySelection(
                selection,
                () =>
                {
                    string manifest = helper.ModManifest.TargetPath;
                    byte[] original = File.ReadAllBytes(manifest);
                    var error = Assert.Throws<ModPackageStore.DependencyConflict>(() =>
                        ContentPackEditorStorage.SaveModCompatibility(
                            helper,
                            alternate.Definition,
                            false,
                            false
                        )
                    );
                    Assert.That(error.DependentID, Is.EqualTo("child"));
                    Assert.That(File.ReadAllBytes(manifest), Is.EqualTo(original));
                    Assert.That(
                        UserSettingsManager.ReadContentSelection().GetModLoadOrder("base-pack"),
                        Is.EqualTo(new[] { "helper", "child" })
                    );
                }
            );
        }

        [Test]
        public void SaveModCompatibility_SettingsLockedForReading_RestoresOriginalFiles()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                Assert.Ignore("This test uses Windows file sharing to prevent replacement.");
            using var draft = CreateWorkingMod("work", "art");
            using var alternate = CreateWorkingProject();
            var selection = new UserContentSettings();
            selection.SetModLoadOrder(
                "base-pack",
                new[] { "art" },
                new[] { draft.Version },
                draft.Definition.Version,
                modProjectFolders: new[] { "work" }
            );
            WithLibrarySelection(
                selection,
                () =>
                {
                    string manifest = draft.ModManifest.TargetPath;
                    string settings = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
                    byte[] before = File.ReadAllBytes(manifest);
                    byte[] preferences = File.ReadAllBytes(settings);
                    using var lease = File.Open(
                        settings,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read
                    );
                    Assert.Catch<IOException>(() =>
                        ContentPackEditorStorage.SaveModCompatibility(
                            draft,
                            alternate.Definition,
                            false,
                            false
                        )
                    );
                    Assert.That(File.ReadAllBytes(manifest), Is.EqualTo(before));
                    Assert.That(File.ReadAllBytes(settings), Is.EqualTo(preferences));
                }
            );
        }

        [Test]
        public void DeleteLocalProject_FolderReusedAfterConfirmation_ProtectsReplacement()
        {
            using var first = CreateWorkingMod("work", "first");
            string folder = first.ProjectRootPath;
            var selected = ContentEditorLocalProject.Read(folder);
            Directory.Move(folder, folder + "-old");
            using var second = CreateWorkingMod("work", "second");
            string notes = Path.Combine(folder, "notes.txt");
            File.WriteAllText(notes, "Keep me");
            var store = new ModPackageStore(contentRoot, new ThunderstoreClient());

            var error = Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.DeleteLocalProject(contentRoot, selected, store, null)
            );
            Assert.That(error.Message, Does.Contain("changed"));
            Assert.That(File.ReadAllText(notes), Is.EqualTo("Keep me"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DeleteLocalProject_DuplicateWorkingCopies_ProtectsOnlyTheOpenDependency(
            bool inUse
        )
        {
            using var open = OpenDependentProject();
            using var other = CreateWorkingMod("other", "helper");
            var store = new ModPackageStore(contentRoot, new ThunderstoreClient());
            string target = inUse
                ? Path.Combine(ContentFileResolver.ResolveProjectsRootPath(contentRoot), "draft")
                : other.ProjectRootPath;

            if (inUse)
                Assert.Throws<IOException>(() =>
                    ContentPackEditorStorage.DeleteLocalProject(
                        contentRoot,
                        ContentEditorLocalProject.Read(target),
                        store,
                        open
                    )
                );
            else
                ContentPackEditorStorage.DeleteLocalProject(
                    contentRoot,
                    ContentEditorLocalProject.Read(target),
                    store,
                    open
                );

            Assert.That(Directory.Exists(target), Is.EqualTo(inUse));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DeleteLocalProject_LooseInstallationWithMatchingDraft_ProtectsOnlyTheOpenSource(
            bool useDraft
        )
        {
            using var open = OpenDependentProject(useDraft);
            string installed = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                "helper"
            );
            var store = new ModPackageStore(contentRoot, new ThunderstoreClient());

            if (useDraft)
                ContentPackEditorStorage.DeleteLocalProject(
                    contentRoot,
                    ContentEditorLocalProject.Read(installed),
                    store,
                    open
                );
            else
                Assert.Throws<ModPackageStore.ContentInUse>(() =>
                    ContentPackEditorStorage.DeleteLocalProject(
                        contentRoot,
                        ContentEditorLocalProject.Read(installed),
                        store,
                        open
                    )
                );

            Assert.That(Directory.Exists(installed), Is.EqualTo(!useDraft));
        }

        [Test]
        public void SaveModRule_LibraryNoLongerSelectsDraft_KeepsOpenDependency()
        {
            using var open = OpenDependentProject();
            using var changed = ContentPackEditorStorage.SaveModRule(
                open,
                ContentEditorModRule.LoadAfter,
                new[] { "helper" }
            );

            Assert.That(
                changed.CreateResolver().Mods.Single(mod => mod.ID == "helper").ProjectFolder,
                Is.EqualTo("draft")
            );
        }

        [Test]
        public void OpenSnapshot_DraftNoLongerMatchesPin_RejectsInstalledSubstitution()
        {
            using var open = OpenDependentProject();
            string manifest = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(contentRoot),
                "draft",
                "pack.xml"
            );
            XElement draft = XElement.Load(manifest);
            draft.SetElementValue("Version", "2.0.0");
            draft.Save(manifest);

            Assert.Throws<InvalidOperationException>(() =>
                ContentPackEditorStorage.OpenSnapshot(open, open.ProjectRootPath)
            );
        }

        [TestCase("pack.xml")]
        [TestCase("mod.xml")]
        public void DeleteLocalProject_NestedProject_PreservesBothFolders(string manifest)
        {
            using var parent = CreateWorkingProject();
            string nested = Path.Combine(parent.ProjectRootPath, "campaigns", "nested");
            Directory.CreateDirectory(nested);
            File.WriteAllText(
                Path.Combine(nested, manifest),
                "<ContentPackage Type='Mod'><ID>nested</ID><DisplayName>Nested</DisplayName><Version>1.0.0</Version></ContentPackage>"
            );
            Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.DeleteLocalProject(
                    contentRoot,
                    ContentEditorLocalProject.Read(parent.ProjectRootPath),
                    new ModPackageStore(contentRoot, new ThunderstoreClient()),
                    null
                )
            );
            Assert.That(File.Exists(Path.Combine(nested, manifest)), Is.True);
            Assert.That(File.Exists(Path.Combine(parent.ProjectRootPath, "pack.xml")), Is.True);
        }

        [Test]
        public void DeleteLocalProject_ModWithPackOverlay_DeletesItsOwnFiles()
        {
            string folder = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(contentRoot),
                "example"
            );
            using var project = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                folder,
                "example",
                "Example",
                "1.0.0",
                asMod: true
            );
            string overlay = Path.Combine(folder, "Content", "Pack");
            Directory.CreateDirectory(overlay);
            File.WriteAllText(Path.Combine(overlay, "pack.xml"), "<ContentPack Inherit='true'/>");
            ContentPackEditorStorage.DeleteLocalProject(
                contentRoot,
                ContentEditorLocalProject.Read(folder),
                new ModPackageStore(contentRoot, new ThunderstoreClient()),
                null
            );
            Assert.That(Directory.Exists(folder), Is.False);
        }

        [TestCase(false, "Mod.dll", true, "Code > Clean")]
        [TestCase(true, "Mod.dll", true, "Code > Clean")]
        [TestCase(false, "Mod.dll", false, "Move")]
        [TestCase(true, "Mod.dll", false, "Move")]
        [TestCase(false, "Imported.DLL", false, "Move")]
        [TestCase(true, "Imported.DLL", true, "Move")]
        public void SaveModCompatibility_GameplayDll_RejectsConversionWithoutChangingFiles(
            bool allPacks,
            string fileName,
            bool withSource,
            string expectedAction
        )
        {
            using var project = CreateWorkingMod("balance", "balance");
            var code = new ContentEditorCodeProject(project);
            if (withSource)
                code.Create();
            string directory = Directory
                .CreateDirectory(Path.GetDirectoryName(code.Output))
                .FullName;
            string dll = Path.Combine(directory, fileName);
            File.WriteAllText(dll, "compiled mod");
            string manifest = project.ModManifest.TargetPath;
            byte[] before = File.ReadAllBytes(manifest);

            var error = Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.SaveModCompatibility(
                    project,
                    project.Definition,
                    true,
                    allPacks
                )
            );

            Assert.That(error.Message, Does.Contain(expectedAction));
            Assert.That(File.ReadAllBytes(manifest), Is.EqualTo(before));
            Assert.That(File.ReadAllText(dll), Is.EqualTo("compiled mod"));
        }

        [Test]
        public void SaveModCompatibility_CleanedProject_AllowsConversionWithIdeOutput()
        {
            using var project = CreateWorkingMod("balance", "balance");
            var code = new ContentEditorCodeProject(project);
            code.Create();
            Directory.CreateDirectory(Path.GetDirectoryName(code.Output));
            File.WriteAllText(code.Output, "compiled mod");
            string bin = Directory.CreateDirectory(Path.Combine(code.Source, "bin")).FullName;
            File.WriteAllText(Path.Combine(bin, "Mod.dll"), "local build");
            code.Clean();

            using var visual = ContentPackEditorStorage.SaveModCompatibility(
                project,
                project.Definition,
                true,
                false
            );

            Assert.That(visual.Mod.ClientOnly, Is.True);
            Assert.That(File.Exists(code.ProjectPath), Is.True);
        }

        [Test]
        public void DeleteLocalProject_LocalWorkingCopy_DeletesOnlyItsFolder()
        {
            using ContentPackEditorProject project = CreateWorkingProject();
            string folder = project.ProjectRootPath;
            string basePack = Path.Combine(contentRoot, "Packs", "BasePack");
            File.WriteAllText(Path.Combine(folder, "notes.txt"), "Project notes");

            ContentPackEditorStorage.DeleteLocalProject(
                contentRoot,
                ContentEditorLocalProject.Read(folder),
                new ModPackageStore(contentRoot, new ThunderstoreClient()),
                null
            );

            Assert.That(Directory.Exists(folder), Is.False);
            Assert.That(File.Exists(Path.Combine(basePack, "pack.xml")), Is.True);
        }

        [Test]
        public void DeleteLocalProject_RegisteredLocalImport_PreservesPackageFolder()
        {
            const string id = "imported";
            string folder = Path.Combine(ContentFileResolver.ResolveModsRootPath(contentRoot), id);
            Directory.CreateDirectory(folder);
            string manifest = Path.Combine(folder, "pack.xml");
            File.WriteAllText(
                manifest,
                "<ContentPackage Type='Mod'><ID>imported</ID></ContentPackage>"
            );
            var registry = new ContentInstallationRegistry
            {
                Packages = new[]
                {
                    new InstalledModPackage
                    {
                        PackageID = "local-imported",
                        Version = "1.0.0",
                        Local = true,
                        Content = new[]
                        {
                            new InstalledModContent { ID = id, Folder = id },
                        },
                    },
                },
            };
            registry.Write(contentRoot);
            var store = new ModPackageStore(contentRoot, new ThunderstoreClient());

            Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.DeleteLocalProject(
                    contentRoot,
                    ContentEditorLocalProject.Read(folder),
                    store,
                    null
                )
            );
            Assert.That(File.Exists(manifest), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ValidateLocalProjectRemoval_ChangedParent_ProtectsTheNewParent(bool reload)
        {
            using var parent = CreateWorkingProject();
            using var child = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(Path.GetDirectoryName(contentRoot), "outside", "child"),
                "child",
                "Child",
                "1.0.0"
            );
            var manifest = child.Documents.Single(item => item.Address == "Pack/pack.xml");
            var xml = XElement.Load(manifest.TargetPath);
            xml.SetElementValue("BasePackID", parent.ID);
            if (reload)
            {
                xml.Save(manifest.TargetPath);
                ContentPackEditorStorage.ReloadDocument(child, manifest);
            }
            else
            {
                child.SetDocumentText(manifest, xml.ToString());
                ContentPackEditorStorage.Save(child);
            }
            var store = new ModPackageStore(contentRoot, new ThunderstoreClient());

            Assert.Throws<ModPackageStore.ContentInUse>(() =>
                ContentPackEditorStorage.ValidateLocalProjectRemoval(
                    contentRoot,
                    parent.ProjectRootPath,
                    store,
                    child
                )
            );
        }

        [Test]
        public void DeleteLocalProject_InheritedByAnotherProject_PreservesBothProjects()
        {
            ContentPackEditorProject basis = CreateWorkingProject();
            ContentPackEditorProject dependent = ContentPackEditorStorage.Create(
                contentRoot,
                basis.ID,
                "dependent-pack",
                "Dependent pack",
                "1.0.0"
            );
            string basisFolder = basis.ProjectRootPath;
            string dependentFolder = dependent.ProjectRootPath;
            basis.Dispose();
            dependent.Dispose();
            var store = new ModPackageStore(contentRoot, new ThunderstoreClient());

            Assert.Throws<ModPackageStore.DependencyConflict>(() =>
                ContentPackEditorStorage.DeleteLocalProject(
                    contentRoot,
                    ContentEditorLocalProject.Read(basisFolder),
                    store,
                    null
                )
            );

            Assert.That(File.Exists(Path.Combine(basisFolder, "pack.xml")), Is.True);
            Assert.That(File.Exists(Path.Combine(dependentFolder, "pack.xml")), Is.True);
        }

        [Test]
        public void Save_OneReportPicture_ReopeningInheritsUpdatedBaseTextAndNewReports()
        {
            const string baseline =
                "<MessageDefinitions><MessageDefinition><InstanceID>arrived</InstanceID><ResultType>FleetArrived</ResultType><Body>Old arrival</Body><BackgroundImage Path='base.png'/></MessageDefinition><MessageDefinition><InstanceID>abduction</InstanceID><ResultType>MissionReport</ResultType><Body>Old report</Body></MessageDefinition></MessageDefinitions>";
            WriteFixtureFile("Data/units.xml", baseline);
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord report = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/Data/units.xml")
                .Records.Single(record => record.ID == "arrived");
            ContentPackEditorField image = report
                .GetFields()
                .Single(field =>
                    field.XmlElement.Name.LocalName == "BackgroundImage"
                    && field.XmlAttributeName == "Path"
                );
            string source = Path.Combine(Directory.GetParent(contentRoot).FullName, "custom.png");
            File.WriteAllBytes(source, new byte[] { 1 });
            string address = ContentPackEditorStorage.ImportAsset(project, source);
            project.SetField(image, address);

            ContentPackEditorStorage.Save(project);

            XElement authored = XElement.Load(report.Catalog.Document.TargetPath);
            Assert.AreEqual("true", (string)authored.Attribute("Inherit"));
            Assert.AreEqual(1, authored.Elements().Count());
            Assert.IsFalse(authored.Descendants("Body").Any());
            string pack = project.PackRootPath;
            project.Dispose();
            WriteFixtureFile(
                "Data/units.xml",
                baseline
                    .Replace("Old arrival", "Corrected arrival")
                    .Replace(
                        "</MessageDefinitions>",
                        "<MessageDefinition><InstanceID>target-killed</InstanceID><ResultType>MissionReport</ResultType><Outcome>TargetKilled</Outcome><Body>Target died</Body></MessageDefinition></MessageDefinitions>"
                    )
            );

            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                pack
            );
            ContentPackEditorRecord[] records = reopened
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/Data/units.xml")
                .Records.ToArray();

            Assert.AreEqual(3, records.Length);
            Assert.AreEqual(
                "Corrected arrival",
                records.Single(record => record.ID == "arrived").GetField("Body").Value
            );
            Assert.AreEqual(
                address,
                (string)
                    records
                        .Single(record => record.ID == "arrived")
                        .Element.Element("BackgroundImage")
                        .Attribute("Path")
            );
            Assert.AreEqual(
                "Target died",
                records.Single(record => record.ID == "target-killed").GetField("Body").Value
            );
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void StoreArtworkLayerSource_FailedPublish_RetryWritesAllPreviouslyStagedRecipeSources(
            int blockedSource
        )
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            Dictionary<string, byte[]> pending = new(StringComparer.Ordinal);
            string[] addresses = new string[4];
            for (int index = 0; index < addresses.Length; index++)
            {
                string source = Path.Combine(
                    Directory.GetParent(contentRoot).FullName,
                    "source-" + index + ".png"
                );
                File.WriteAllBytes(source, new[] { (byte)(index + 1) });
                addresses[index] = ContentPackEditorStorage.StageArtworkLayerSource(
                    source,
                    pending
                );
            }
            ContentEditorArtworkRecipe recipe = new()
            {
                ExistingSources = new[] { addresses[0] },
                TravelPatterns = new[] { addresses[1] },
                TravelSubjects = new[] { addresses[2] },
            };
            recipe.Layers.Add(new ContentEditorArtworkLayer { ImageSource = addresses[3] });
            string blocker = Path.Combine(project.PackRootPath, addresses[blockedSource][5..]);
            Directory.CreateDirectory(blocker);
            Assert.Throws<IOException>(() =>
            {
                foreach (string address in recipe.SourceAddresses)
                    ContentPackEditorStorage.StoreArtworkLayerSource(
                        project,
                        address,
                        pending[address]
                    );
            });
            Directory.Delete(blocker);

            foreach (string address in recipe.SourceAddresses)
                ContentPackEditorStorage.StoreArtworkLayerSource(
                    project,
                    address,
                    pending[address]
                );
            ContentPackEditorStorage.Save(project);
            project.Dispose();

            foreach (string address in addresses)
                CollectionAssert.AreEqual(
                    pending[address],
                    File.ReadAllBytes(Path.Combine(project.PackRootPath, address[5..]))
                );
        }

        [Test]
        public void ImportAsset_ReadOnlySource_KeepsTheSourceReadOnlyAndCleansWritableUndoCopies()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            string source = Path.Combine(
                Directory.GetParent(contentRoot).FullName,
                "read-only.wav"
            );
            File.WriteAllBytes(source, new byte[] { 1 });
            File.SetAttributes(source, FileAttributes.ReadOnly);
            try
            {
                string address = ContentPackEditorStorage.ImportAsset(project, source);
                string history = Path.Combine(
                    project.PackRootPath,
                    ".rebellion2-editor",
                    "History"
                );
                Assert.IsTrue((File.GetAttributes(source) & FileAttributes.ReadOnly) != 0);
                Assert.IsTrue(
                    Directory
                        .GetFiles(history, "*", SearchOption.AllDirectories)
                        .All(file => (File.GetAttributes(file) & FileAttributes.ReadOnly) == 0)
                );

                project.DiscardChanges();
                project.Dispose();

                Assert.IsFalse(File.Exists(Path.Combine(project.PackRootPath, address[5..])));
                Assert.IsEmpty(Directory.GetFiles(history, "*", SearchOption.AllDirectories));
                Assert.IsTrue((File.GetAttributes(source) & FileAttributes.ReadOnly) != 0);
            }
            finally
            {
                File.SetAttributes(source, FileAttributes.Normal);
            }
        }

        [Test]
        public void ReplaceAsset_StreamedMedia_SupportsUndoRedoSaveAndDiscardWithoutChangingTheSource()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            string source = Path.Combine(Directory.GetParent(contentRoot).FullName, "large.wav");
            byte[] block = Enumerable
                .Range(0, 65536)
                .Select(index => (byte)(index % 251))
                .ToArray();
            const int length = 3 * 1024 * 1024 + 19;
            using (FileStream output = File.Create(source))
                for (int offset = 0; offset < length; offset += block.Length)
                    output.Write(block, 0, Math.Min(block.Length, length - offset));
            string originalHash = GetFileHash(source);
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/pack.xml")
                .DocumentRecord.GetField("MainMenuMusicPath");
            string address;
            using (project.BeginEdit("Import media"))
            {
                address = ContentPackEditorStorage.ImportAsset(project, source);
                project.SetField(field, address);
            }
            string imported = Path.Combine(project.PackRootPath, address[5..]);
            Assert.IsTrue(project.Undo());
            Assert.IsFalse(File.Exists(imported));
            Assert.IsTrue(project.Redo());
            ContentPackEditorStorage.Save(project);
            Assert.AreEqual(originalHash, GetFileHash(imported));
            using (FileStream update = File.OpenWrite(source))
            {
                update.Position = length - 1;
                update.WriteByte(255);
            }
            string replacementHash = GetFileHash(source);
            field = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/pack.xml")
                .DocumentRecord.GetField("MainMenuMusicPath");

            ContentPackEditorStorage.ReplaceAsset(project, source, field);

            Assert.AreEqual(replacementHash, GetFileHash(imported));
            Assert.IsTrue(project.IsDirty);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(originalHash, GetFileHash(imported));
            Assert.IsFalse(project.IsDirty);
            Assert.IsTrue(project.Redo());
            Assert.AreEqual(replacementHash, GetFileHash(imported));
            project.DiscardChanges();
            Assert.AreEqual(originalHash, GetFileHash(imported));
            Assert.AreEqual(replacementHash, GetFileHash(source));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void StageArtworkLayerSource_UnsavedDraft_DoesNotPublishFilesOrMarkTheProjectDirty()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            string source = Path.Combine(Directory.GetParent(contentRoot).FullName, "draft.png");
            File.WriteAllBytes(source, new byte[] { 1 });
            Dictionary<string, byte[]> pending = new();

            string address = ContentPackEditorStorage.StageArtworkLayerSource(source, pending);

            Assert.IsFalse(project.IsDirty);
            Assert.IsFalse(File.Exists(Path.Combine(project.PackRootPath, address[5..])));
            CollectionAssert.AreEqual(new byte[] { 1 }, pending[address]);
        }

        [TestCase(null)]
        [TestCase("")]
        public void StageArtworkLayerSource_AbsentOptionalTemplate_DoesNotStageAnAsset(
            string source
        )
        {
            Dictionary<string, byte[]> pending = new();

            Assert.IsNull(ContentPackEditorStorage.StageArtworkLayerSource(source, pending));

            Assert.IsEmpty(pending);
        }

        [Test]
        public void WriteGeneratedPng_NonUnitArtwork_DiscardRestoresTheSavedImageAndRecipe()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<FactionTheme><SavedGameSlotIconImagePath>Pack/Assets/icon</SavedGameSlotIconImagePath></FactionTheme>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/Data/units.xml")
                .Records.Single()
                .GetField("SavedGameSlotIconImagePath");
            string address = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 1 },
                layerRecipe: "saved"
            );
            project.SetField(field, address);
            ContentPackEditorStorage.Save(project);
            ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 2 },
                layerRecipe: "unsaved"
            );
            Assert.IsTrue(project.IsDirty);

            project.DiscardChanges();

            string image = Path.Combine(project.PackRootPath, address[5..]);
            CollectionAssert.AreEqual(new byte[] { 1 }, File.ReadAllBytes(image));
            Assert.AreEqual("saved", File.ReadAllText(image + ".layers.json"));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void StoreArtworkLayerSource_DiscardAfterSave_PreservesSavedSourcesAndRemovesNewSources()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            string source = Path.Combine(Directory.GetParent(contentRoot).FullName, "source.png");
            File.WriteAllBytes(source, new byte[] { 1 });
            string saved = ContentPackEditorStorage.StoreArtworkLayerSource(project, source);
            ContentPackEditorStorage.Save(project);
            File.WriteAllBytes(source, new byte[] { 2 });
            string unsaved = ContentPackEditorStorage.StoreArtworkLayerSource(project, source);

            project.DiscardChanges();

            CollectionAssert.AreEqual(
                new byte[] { 1 },
                File.ReadAllBytes(Path.Combine(project.PackRootPath, saved[5..]))
            );
            Assert.IsFalse(File.Exists(Path.Combine(project.PackRootPath, unsaved[5..])));
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WriteBytesAtomically_LongArtworkPath_PublishesBytesAndCleansTemporary(
            bool replacesExisting
        )
        {
            string directory = Path.Combine(contentRoot, "Assets", "ArtworkSources");
            Directory.CreateDirectory(directory);
            string target = Path.Combine(
                directory,
                new string('a', 250 - directory.Length - 1 - ".png".Length) + ".png"
            );
            byte[] expected = { 1, 2, 3 };
            if (replacesExisting)
                File.WriteAllBytes(target, new byte[] { 4, 5 });
            ContentPackEditorStorage.WriteBytesAtomically(target, expected);

            CollectionAssert.AreEqual(expected, File.ReadAllBytes(target));
            Assert.IsEmpty(Directory.GetFiles(directory, "*.tmp"));
        }

        [Test]
        public void Save_HeadquartersFacilityList_PreservesOrderedQuantitiesWhenLoaded()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorDocument generation = project.Documents.Single(document =>
                document.Address.EndsWith("/generation.xml", StringComparison.Ordinal)
            );
            XDocument xml = XDocument.Parse(generation.Text);
            xml.Descendants("FacilityTypeIDs").First().RemoveNodes();
            project.SetDocumentText(generation, xml.ToString());
            ContentPackEditorField facilities = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "GameGenerationConfig")
                .SelectMany(record => record.GetFields())
                .First(field => field.MemberName == "FacilityTypeIDs");
            string[] buildingIDs = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "Building")
                .Select(record => record.ID)
                .Take(2)
                .ToArray();
            string[] expected = { buildingIDs[1], buildingIDs[0], buildingIDs[1] };

            project.SetFieldValues(facilities, expected);
            ContentPackEditorStorage.Save(project);
            ContentPack loaded = ContentPackLoader.OpenFolder(contentRoot, project.PackRootPath);

            CollectionAssert.AreEqual(
                expected,
                loaded.GameData.GenerationConfig.FacilityGeneration.HQLoadouts[0].FacilityTypeIDs
            );
        }

        [Test]
        public void Save_StartupVideoImported_PersistsThePackVideoAddress()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord manifest = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/pack.xml")
                .Records.Single();
            ContentPackEditorField field = manifest.GetField(
                nameof(ContentPackDefinition.StartupIntroVideoPath)
            );
            string source = Path.Combine(contentRoot, "custom-intro.mp4");
            File.WriteAllText(source, "fixture");
            string address = ContentPackEditorStorage.ImportAsset(project, source, field);

            project.SetField(field, address);
            ContentPackEditorStorage.Save(project);

            ContentPackDefinition reopened =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                    Path.Combine(project.PackRootPath, "pack.xml")
                );
            Assert.AreEqual("Pack/Assets/custom-intro.mp4", reopened.StartupIntroVideoPath);
        }

        [Test]
        public void ImportAsset_RelativeAdvisorAudio_KeepsTheDeclaredRootAndClipName()
        {
            WriteFixtureFile(
                "Data/theme.xml",
                "<FactionTheme><StrategyAdvisor><AudioRoot>Pack/Advisor/Audio</AudioRoot><InvalidOrderRejected><AudioOptions><Path>existing</Path></AudioOptions></InvalidOrderRejected></StrategyAdvisor></FactionTheme>"
            );
            string manifestPath = Path.Combine(contentRoot, "Packs", "BasePack", "pack.xml");
            ContentPackDefinition definition =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(manifestPath);
            definition.ThemePaths = new() { "Data/theme.xml" };
            ContentDefinitionSerializer.Serialize(manifestPath, definition);
            WriteFixtureFile("Advisor/Audio/existing.wav", "fixture");
            string source = Path.Combine(
                Directory.GetParent(contentRoot).FullName,
                "replacement.wav"
            );
            File.WriteAllText(source, "fixture");
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/Data/theme.xml")
                .Records[0]
                .GetFields()
                .Single(candidate => candidate.MemberName == "AudioOptions");
            string stored = ContentPackEditorStorage.ImportAsset(project, source, field);
            Assert.AreEqual("replacement.wav", stored);
            Assert.AreEqual("Pack/Advisor/Audio/replacement.wav", field.GetMediaAddress(stored));
            Assert.IsTrue(
                File.Exists(Path.Combine(project.PackRootPath, "Advisor", "Audio", stored))
            );
            Assert.DoesNotThrow(() => project.SetFieldValues(field, new[] { stored }));
        }

        [Test]
        public void ImportAsset_InvalidExitAnimation_LeavesPackUntouched()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            var field = SetExitLayout(
                    project,
                    new XElement("X", 3),
                    new XElement("AnimationImagePath")
                )
                .GetFields()
                .Single(item => item.MemberName == "AnimationImagePath");
            string source = Path.Combine(contentRoot, "exit.png");
            WriteTestPng(source, 128, 128);

            var error = Assert.Throws<ArgumentException>(() =>
                ContentPackEditorStorage.ImportAsset(project, source, field)
            );

            StringAssert.Contains("6 columns and 5 rows", error.Message);
            Assert.IsFalse(File.Exists(Path.Combine(project.PackRootPath, "Assets", "exit.png")));
        }

        [TestCase("AnimationImagePath", "Pack/Assets/current")]
        [TestCase("PressedImagePath", "Pack/Assets/current")]
        [TestCase("PressedImagePath", "Pack/Assets/shared")]
        public void ReplaceAsset_InvalidExitAnimation_PreservesCurrentSheet(
            string member,
            string animationAddress
        )
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            File.WriteAllText(
                Path.Combine(project.PackRootPath, ContentArtworkAliases.FileName),
                ContentArtworkAliases.Serialize(
                    new Dictionary<string, string>
                    {
                        ["Pack/Assets/shared"] = "Pack/Assets/current.png",
                    }
                )
            );
            var field = SetExitLayout(
                    project,
                    new XElement("AnimationImagePath", animationAddress),
                    new XElement("PressedImagePath", "Pack/Assets/current.png")
                )
                .GetFields()
                .Single(item => item.MemberName == member);
            string target = Path.Combine(project.PackRootPath, "Assets", "current.png");
            WriteTestPng(target, 120, 100);
            byte[] before = File.ReadAllBytes(target);
            string source = Path.Combine(contentRoot, "exit.png");
            WriteTestPng(source, 128, 128);

            var error = Assert.Throws<ArgumentException>(() =>
                ContentPackEditorStorage.ReplaceAsset(project, source, field)
            );

            StringAssert.Contains("6 columns and 5 rows", error.Message);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(target));
        }

        [TestCase("Pack/Assets/current.png")]
        [TestCase("Pack/Assets/current")]
        public void ReplaceAsset_PackOwnedImage_OverwritesFileAndPreservesAddress(string address)
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter")
                .GetField("DisplayImagePath");
            string target = Path.Combine(project.PackRootPath, "Assets", "current.png");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(target, "old image");
            project.SetField(field, address);
            string source = Path.Combine(Directory.GetParent(contentRoot).FullName, "new.png");
            File.WriteAllText(source, "new image");

            Assert.IsTrue(ContentPackEditorStorage.CanReplaceAsset(project, field));
            ContentPackEditorStorage.ReplaceAsset(project, source, field);

            Assert.AreEqual("new image", File.ReadAllText(target));
            Assert.AreEqual(address, field.Value);
        }

        [Test]
        public void ReadGeneratedLayers_ReplacedImage_IgnoresThePreviousRecipe()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter")
                .GetField("DamagedSmallImagePath");
            string address = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 1, 2, 3 },
                preservePrevious: true,
                layerRecipe: "{}"
            );
            project.SetField(field, address);
            string source = Path.Combine(Directory.GetParent(contentRoot).FullName, "new.png");
            File.WriteAllBytes(source, new byte[] { 4, 5, 6 });

            ContentPackEditorStorage.ReplaceAsset(project, source, field);

            Assert.IsNull(ContentPackEditorStorage.ReadGeneratedLayers(project, field));
        }

        [Test]
        public void ReplaceAsset_DifferentFileType_RejectsWithoutChangingCurrentFile()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter")
                .GetField("DisplayImagePath");
            string target = Path.Combine(project.PackRootPath, "Assets", "current.png");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(target, "old image");
            project.SetField(field, "Pack/Assets/current.png");
            string source = Path.Combine(Directory.GetParent(contentRoot).FullName, "new.jpg");
            File.WriteAllText(source, "new image");

            Assert.Throws<ArgumentException>(() =>
                ContentPackEditorStorage.ReplaceAsset(project, source, field)
            );

            Assert.AreEqual("old image", File.ReadAllText(target));
        }

        [Test]
        public void WriteGeneratedPng_UnitOutput_UsesStablePackPathAndOverwritesIt()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter")
                .GetField("DisplayImagePath");

            string first = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 1, 2, 3 }
            );
            string second = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 4, 5 }
            );

            Assert.AreEqual(first, second);
            StringAssert.StartsWith(
                "Pack/Factions/Alliance/Units/Starfighters/" + field.Record.ID + "/",
                first
            );
            StringAssert.EndsWith("/display", first);
            CollectionAssert.AreEqual(
                new byte[] { 4, 5 },
                File.ReadAllBytes(Path.Combine(project.PackRootPath, first[5..] + ".png"))
            );
        }

        [Test]
        public void WriteGeneratedPng_LayerRecipe_ReopensWithTheSelectedArtworkVersion()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter")
                .GetField("DamagedSmallImagePath");
            const string firstRecipe = "{\"Version\":1,\"Seed\":8}";
            const string nextRecipe = "{\"Version\":1,\"Seed\":9}";
            byte[] image = { 1, 2, 3 };
            string first = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                image,
                preservePrevious: true,
                layerRecipe: firstRecipe
            );
            string next = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                image,
                preservePrevious: true,
                layerRecipe: nextRecipe
            );
            Assert.AreEqual(first, next);
            Assert.IsTrue(project.Undo());

            field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter")
                .GetField("DamagedSmallImagePath");

            project.SetField(field, first);
            ContentPackEditorStorage.Save(project);
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                project.PackRootPath
            );
            ContentPackEditorField saved = reopened
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == "Starfighter" && record.ID == field.Record.ID)
                .GetField("DamagedSmallImagePath");
            Assert.AreEqual(
                firstRecipe,
                ContentPackEditorStorage.ReadGeneratedLayers(reopened, saved)
            );
        }

        [Test]
        public void WriteGeneratedPng_StableAddress_UndoRestoresPreviousBytes()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter")
                .GetField("DamagedSmallImagePath");
            byte[] firstImage = { 1, 2, 3 };
            byte[] nextImage = { 4, 5 };

            string first = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                firstImage,
                preservePrevious: true
            );
            string second = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                nextImage,
                preservePrevious: true
            );

            Assert.AreEqual(first, second);
            Assert.IsTrue(project.Undo());
            field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter")
                .GetField("DamagedSmallImagePath");
            CollectionAssert.AreEqual(
                firstImage,
                File.ReadAllBytes(Path.Combine(project.PackRootPath, first[5..] + ".png"))
            );
            Assert.AreEqual(
                first,
                ContentPackEditorStorage.WriteGeneratedPng(
                    project,
                    field,
                    firstImage,
                    preservePrevious: true
                )
            );
        }

        [Test]
        public void Create_IndependentUniverse_HasNoInstalledPackDependency()
        {
            using var draft = ContentPackEditorStorage.Create(
                contentRoot,
                null,
                "blank",
                "Blank",
                "1.0.0"
            );

            Assert.That(draft.Definition.BasePackID, Is.Null);
            Assert.That(draft.Definition.InheritedPacks, Is.Null.Or.Empty);
            Assert.That(draft.Definition.FactionPaths, Is.Empty);
            Assert.That(
                draft.CreateResolver().PackRootPaths,
                Is.EquivalentTo(new[] { draft.PackRootPath })
            );
            Assert.That(
                ContentPackLoader.DiscoverPacks(contentRoot).Select(pack => pack.ID),
                Does.Not.Contain("blank")
            );
        }

        [Test]
        public void Create_IndependentUniverse_SavesAndReopensTheFirstFaction()
        {
            string path;
            string id;
            using (
                var draft = ContentPackEditorStorage.Create(
                    contentRoot,
                    null,
                    "blank",
                    "Blank",
                    "1.0.0"
                )
            )
            {
                path = draft.ProjectRootPath;
                id = draft.AddFaction().ID;
                ContentPackEditorStorage.Save(draft);
            }

            using var reopened = ContentPackEditorStorage.OpenFolder(contentRoot, path);

            Assert.That(
                reopened
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Any(record => record.Kind == "Faction" && record.ID == id),
                Is.True
            );
        }

        [Test]
        public void CreateInFolder_OlderReleaseSelected_ReopensWithTheSelectedParent()
        {
            var newer = TestPackFixture.Install(Path.Combine(contentRoot, "other", "Content"));
            newer.Definition.ID = "base-pack";
            newer.Definition.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(
                Path.Combine(newer.PackRootPath, "pack.xml"),
                newer.Definition
            );
            Directory.Move(newer.PackRootPath, Path.Combine(contentRoot, "Packs", "Newer"));
            string folder = Path.Combine(contentRoot, "draft");
            using (
                var draft = ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    "base-pack",
                    folder,
                    "draft",
                    "Draft",
                    "1.0.0",
                    basePackVersion: "1.0.0"
                )
            ) { }
            using var reopened = ContentPackEditorStorage.OpenFolder(contentRoot, folder);
            Assert.That(
                reopened.CreateResolver().PackRootPaths.Last(),
                Is.EqualTo(Path.Combine(contentRoot, "Packs", "BasePack"))
            );
        }

        [Test]
        public async Task CreateInFolder_InsideManagedRelease_RejectsBeforeWritingAsync()
        {
            var store = new ModPackageStore(contentRoot, new ThunderstoreClient());
            string archive = Path.Combine(contentRoot, "installed.zip");
            using (
                var zip = System.IO.Compression.ZipFile.Open(
                    archive,
                    System.IO.Compression.ZipArchiveMode.Create
                )
            )
            using (var writer = new StreamWriter(zip.CreateEntry("pack.xml").Open()))
                writer.Write(
                    "<ContentPackage Type='GamePack'><ID>installed</ID><Version>1.0.0</Version><DisplayName>Installed</DisplayName></ContentPackage>"
                );
            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                System.Threading.CancellationToken.None
            );
            string target = Path.Combine(
                store
                    .GetManagedDirectories()
                    .Single(dir => File.Exists(Path.Combine(dir, "pack.xml"))),
                "draft"
            );
            Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    null,
                    target,
                    "draft",
                    "Draft",
                    "1.0.0"
                )
            );
            Assert.That(Directory.Exists(target), Is.False);
        }

        [Test]
        public void CreateInFolder_ModWithoutBase_RejectsBeforeWriting()
        {
            string target = Path.Combine(contentRoot, "draft");
            Assert.Throws<ArgumentException>(() =>
                ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    null,
                    target,
                    "blank",
                    "Blank",
                    "1.0.0",
                    asMod: true
                )
            );
            Assert.That(Directory.Exists(target), Is.False);
        }

        [Test]
        public void Create_DefaultLocation_UsesModsAndCanBeResolvedByTheGame()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            Assert.AreEqual(
                Path.Combine(Directory.GetParent(contentRoot).FullName, "Mods", "sample-pack"),
                project.PackRootPath
            );
            Assert.IsTrue(
                ContentPackLoader.DiscoverPacks(contentRoot).Any(pack => pack.ID == "sample-pack")
            );
            ContentFileResolver resolver = ContentPackLoader.CreatePackResolver(
                contentRoot,
                "sample-pack"
            );
            Assert.AreEqual(
                Path.Combine(contentRoot, "Packs", "BasePack", "Data", "units.xml"),
                resolver.ResolveFile("Pack/Data/units.xml")
            );
        }

        [Test]
        public void OpenFolder_UnreferencedSettingOverride_IgnoresAndPreservesTheFile()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            string unrelatedPath = Path.Combine(
                project.PackRootPath,
                "KelsFiles",
                "Data",
                "renamed.xml"
            );
            Directory.CreateDirectory(Path.GetDirectoryName(unrelatedPath));
            const string unrelated = "<Buildings Inherit=\"true\"><Building /></Buildings>";
            File.WriteAllText(unrelatedPath, unrelated);

            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            ContentPackEditorStorage.Save(reopened);

            Assert.IsFalse(
                reopened.Documents.Any(document =>
                    string.Equals(
                        document.TargetPath,
                        unrelatedPath,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
            );
            Assert.AreEqual(unrelated, File.ReadAllText(unrelatedPath));
        }

        [Test]
        public void Create_ReferencedDefinitions_OpensTheirNestedDocuments()
        {
            string packRoot = Path.Combine(contentRoot, "Packs", "BasePack");
            ContentPackDefinition definition =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                    Path.Combine(packRoot, "pack.xml")
                );
            definition.FactionPaths.Add("Definitions/faction.xml");
            definition.ScenarioPaths.Add("Definitions/scenario.xml");
            definition.Preloads.Add(
                new ContentPreloadDefinition { ID = "strategy", Path = "Definitions/preload.xml" }
            );
            ContentDefinitionSerializer.Serialize(Path.Combine(packRoot, "pack.xml"), definition);
            Directory.CreateDirectory(Path.Combine(packRoot, "Definitions"));
            ContentDefinitionSerializer.Serialize(
                Path.Combine(packRoot, "Definitions", "faction.xml"),
                new ContentFactionDefinition
                {
                    ID = "faction",
                    FactionDataPath = "Nested/faction-data.xml",
                    CapitalShipsPath = "Nested/capital-ships.xml",
                    StarfightersPath = "Nested/starfighters.xml",
                    RegimentsPath = "Nested/regiments.xml",
                    SpecialForcesPath = "Nested/special-forces.xml",
                    OfficersPath = "Nested/officers.xml",
                    EncyclopediaEntriesPath = "Nested/encyclopedia.xml",
                    ThemePath = "Nested/theme.xml",
                }
            );
            ContentDefinitionSerializer.Serialize(
                Path.Combine(packRoot, "Definitions", "scenario.xml"),
                new ContentScenarioDefinition
                {
                    ID = "standard",
                    GenerationConfigPath = "Nested/generation.xml",
                }
            );
            ContentDefinitionSerializer.Serialize(
                Path.Combine(packRoot, "Definitions", "preload.xml"),
                new ContentPreloadManifest()
            );
            string[] nestedPaths =
            {
                "faction-data.xml",
                "capital-ships.xml",
                "starfighters.xml",
                "regiments.xml",
                "special-forces.xml",
                "officers.xml",
                "encyclopedia.xml",
                "theme.xml",
                "generation.xml",
            };
            foreach (string path in nestedPaths)
                WriteFixtureFile("Nested/" + path, "<Fixture />");

            ContentPackEditorProject project = CreateWorkingProject();

            CollectionAssert.IsSubsetOf(
                new[]
                {
                    "Pack/Definitions/faction.xml",
                    "Pack/Definitions/scenario.xml",
                    "Pack/Definitions/preload.xml",
                    "Pack/Nested/faction-data.xml",
                    "Pack/Nested/capital-ships.xml",
                    "Pack/Nested/starfighters.xml",
                    "Pack/Nested/regiments.xml",
                    "Pack/Nested/special-forces.xml",
                    "Pack/Nested/officers.xml",
                    "Pack/Nested/encyclopedia.xml",
                    "Pack/Nested/theme.xml",
                    "Pack/Nested/generation.xml",
                },
                project.Documents.Select(document => document.Address)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Save_ChangingTheBasePack_RefreshesInheritedDocumentsAndKeepsLocalOverrides(
            bool localOverride
        )
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument units = project.Documents.Single(document =>
                document.Address == "Pack/Data/units.xml"
            );
            if (localOverride)
                units.SetText("<Units><Unit ID=\"local\" /></Units>");
            ContentPackEditorStorage.Save(project);
            string nextRoot = Path.Combine(contentRoot, "Packs", "AnotherBase");
            Directory.CreateDirectory(Path.Combine(nextRoot, "Data"));
            ContentDefinitionSerializer.Serialize(
                Path.Combine(nextRoot, "pack.xml"),
                new ContentPackDefinition
                {
                    ID = "another-base",
                    Version = "1.0.0",
                    DisplayName = "Another base",
                    PlanetSectorsPath = "Data/new.xml",
                    BuildingsPath = "Data/units.xml",
                }
            );
            File.WriteAllText(
                Path.Combine(nextRoot, "Data", "units.xml"),
                "<Units><Unit ID=\"base\" /></Units>"
            );
            File.WriteAllText(Path.Combine(nextRoot, "Data", "new.xml"), "<NewEntries />");
            File.Copy(
                Path.Combine(contentRoot, "Packs", "BasePack", "Data", "neutral.xml"),
                Path.Combine(nextRoot, "Data", "neutral.xml")
            );
            ContentPackEditorDocument manifest = project.Documents.Single(document =>
                document.Address == "Pack/pack.xml"
            );
            project.SetDocumentText(
                manifest,
                manifest
                    .Text.Replace(
                        "<BasePackID>base-pack</BasePackID>",
                        "<BasePackID>another-base</BasePackID>"
                    )
                    .Replace(
                        "<PlanetSectorsPath>Data/units.xml</PlanetSectorsPath>",
                        "<PlanetSectorsPath>Data/new.xml</PlanetSectorsPath>"
                    )
            );

            ContentPackEditorStorage.Save(project);

            Assert.AreEqual("another-base", project.Definition.BasePackID);
            Assert.AreEqual(
                "<NewEntries />",
                project.Documents.Single(document => document.Address == "Pack/Data/new.xml").Text
            );
            ContentPackEditorDocument effective = project.Documents.Single(document =>
                document.Address == "Pack/Data/units.xml"
            );
            Assert.AreEqual(
                System
                    .Xml.Linq.XElement.Parse(
                        localOverride
                            ? "<Units><Unit ID=\"local\" /></Units>"
                            : "<Units><Unit ID=\"base\" /></Units>"
                    )
                    .ToString(),
                System.Xml.Linq.XElement.Parse(effective.Text).ToString()
            );
            Assert.AreEqual(!localOverride, effective.IsInherited);
            Assert.AreEqual(
                "<Units />",
                File.ReadAllText(
                    Path.Combine(contentRoot, "Packs", "BasePack", "Data", "units.xml")
                )
            );
        }

        [Test]
        public void Save_ChangingToAMissingBase_DoesNotCommitTheManifest()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument manifest = project.Documents.Single(document =>
                document.Address == "Pack/pack.xml"
            );
            string saved = File.ReadAllText(manifest.TargetPath);
            project.SetDocumentText(
                manifest,
                manifest.Text.Replace(
                    "<BasePackID>base-pack</BasePackID>",
                    "<BasePackID>missing</BasePackID>"
                )
            );
            Assert.Throws<ContentPackNotFoundException>(() =>
                ContentPackEditorStorage.Save(project)
            );
            Assert.AreEqual(saved, File.ReadAllText(manifest.TargetPath));
            Assert.AreEqual("base-pack", project.Definition.BasePackID);
        }

        [Test]
        public void SetField_InheritedShipModel_ReplacesTheSharedPath()
        {
            UpdateBaseFactionDefinition(definition =>
                definition.CapitalShipsPath = "Factions/Fixture/Data/capital-ships.xml"
            );
            const string definition =
                "<CapitalShips><CapitalShip><TypeID>ship</TypeID><Model>"
                + "<ModelPath>Pack/Data/ship</ModelPath>"
                + "<Scale>3</Scale></Model></CapitalShip></CapitalShips>";
            WriteFixtureFile("Factions/Fixture/Data/capital-ships.xml", definition);
            WriteFixtureFile("Data/ship.glb", "Ship model fixture");
            WriteFixtureFile("Data/test-model.glb", "Model fixture");
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == "CapitalShip" && record.ID == "ship");
            ContentPackEditorField field = ship.GetShipModelPath();
            Assert.AreEqual(ContentPackEditorMediaType.Model, field.MediaType);
            Assert.AreEqual("Pack/Data/ship", field.Value);
            ContentPackEditorDocument document = ship.Catalog.Document;
            Assert.IsFalse(document.IsDirty);

            string address;
            using (project.BeginEdit("Change ship model"))
            {
                string fixture = Path.Combine(
                    contentRoot,
                    "Packs",
                    "BasePack",
                    "Data",
                    "test-model.glb"
                );
                address = ContentPackEditorStorage.ImportAsset(project, fixture, field);
                project.SetField(field, address);
            }
            string imported = Path.Combine(project.PackRootPath, address[5..]);
            Assert.IsTrue(File.Exists(imported));
            AssertModel(document, address);

            Assert.IsTrue(project.Undo());
            Assert.IsFalse(File.Exists(imported));
            AssertModel(document, "Pack/Data/ship");
            Assert.IsTrue(project.Redo());
            Assert.IsTrue(File.Exists(imported));
            ContentPackEditorStorage.Save(project);

            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            AssertModel(
                reopened.Documents.Single(candidate => candidate.Address == document.Address),
                address
            );
            Assert.AreEqual(definition, File.ReadAllText(document.SourcePath));

            static void AssertModel(ContentPackEditorDocument document, string address)
            {
                XElement model = XElement.Parse(document.Text).Descendants("Model").Single();
                Assert.AreEqual(address, (string)model.Element("ModelPath"));
                Assert.AreEqual(1, model.Descendants("ModelPath").Count());
                Assert.AreEqual("3", model.Element("Scale").Value);
            }
        }

        [Test]
        public void CreateInFolder_ExistingEmptyFolder_CreatesThePack()
        {
            string folder = Path.Combine(contentRoot, "Working");
            Directory.CreateDirectory(folder);
            ContentPackEditorProject project = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                folder,
                "new-pack",
                "New pack",
                "1.0.0"
            );
            Assert.AreEqual("new-pack", project.Definition.ID);
            Assert.IsTrue(File.Exists(Path.Combine(folder, "pack.xml")));
        }

        [Test]
        public void CreateInFolder_NonemptyFolder_PreservesExistingFiles()
        {
            string folder = Path.Combine(contentRoot, "Working");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "existing.txt"), "Keep this");
            Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    "base-pack",
                    folder,
                    "new-pack",
                    "New pack",
                    "1.0.0"
                )
            );
            Assert.AreEqual("Keep this", File.ReadAllText(Path.Combine(folder, "existing.txt")));
        }

        [Test]
        public void Create_ValidDerivedPack_InheritsManifestAndDocuments()
        {
            ContentPackEditorProject project = ContentPackEditorStorage.Create(
                contentRoot,
                "base-pack",
                "sample-pack",
                "Sample pack",
                "1.0.0"
            );

            Assert.AreEqual("sample-pack", project.Definition.ID);
            Assert.AreEqual("base-pack", project.Definition.BasePackID);
            Assert.AreEqual("Sample pack", project.Definition.DisplayName);
            ContentPackEditorDocument document = project.Documents.Single(candidate =>
                candidate.Address == "Pack/Data/units.xml"
            );
            Assert.IsTrue(document.IsInherited);
            Assert.AreEqual("<Units />", document.Text);
        }

        [Test]
        public void Save_InheritedDocument_CreatesLocalOverride()
        {
            ContentPackEditorProject project = ContentPackEditorStorage.Create(
                contentRoot,
                "base-pack",
                "sample-pack",
                "Sample pack",
                "1.0.0"
            );
            ContentPackEditorDocument document = project.Documents.Single(candidate =>
                candidate.Address == "Pack/Data/units.xml"
            );

            document.SetText("<Units><Unit /></Units>");
            ContentPackEditorStorage.Save(project);

            Assert.IsFalse(document.IsDirty);
            Assert.IsFalse(document.IsInherited);
            Assert.IsTrue(ContentXmlOverrides.IsOverlay(File.ReadAllText(document.TargetPath)));
            Assert.AreEqual(1, System.Xml.Linq.XElement.Parse(document.Text).Elements().Count());
            Assert.AreEqual(
                "<Units />",
                File.ReadAllText(
                    Path.Combine(contentRoot, "Packs", "BasePack", "Data", "units.xml")
                )
            );
        }

        [Test]
        public void Save_ApprovedDraftWithMissingArtwork_PersistsItsWorkingXml()
        {
            const string missingArtwork = "Pack/Assets/missing-officer-image";
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorDocument officers = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Document;
            XDocument xml = XDocument.Parse(officers.Text);
            xml.Descendants("Officer").First().SetElementValue("DisplayImagePath", missingArtwork);
            project.SetDocumentText(officers, xml.ToString());

            ContentPackEditorStorage.Save(project, null, allowContentErrors: true);

            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                project.ProjectRootPath
            );
            Assert.That(
                reopened
                    .GetCatalogs()
                    .Single(catalog => catalog.Document.Address == officers.Address)
                    .Document.Text,
                Does.Contain(missingArtwork)
            );
        }

        [Test]
        public void Save_MalformedXml_DoesNotReplaceTarget()
        {
            ContentPackEditorProject project = ContentPackEditorStorage.Create(
                contentRoot,
                "base-pack",
                "sample-pack",
                "Sample pack",
                "1.0.0"
            );
            ContentPackEditorDocument document = project.Documents.Single(candidate =>
                candidate.Address == "Pack/pack.xml"
            );
            string original = File.ReadAllText(document.TargetPath);
            document.SetText("<ContentPack>");

            Assert.Throws<XmlException>(() => ContentPackEditorStorage.Save(project));
            Assert.AreEqual(original, File.ReadAllText(document.TargetPath));
        }

        [Test]
        public void Save_AnyMalformedDocument_PreventsAllWrites()
        {
            ContentPackEditorProject project = ContentPackEditorStorage.Create(
                contentRoot,
                "base-pack",
                "sample-pack",
                "Sample pack",
                "1.0.0"
            );
            ContentPackEditorDocument manifest = project.Documents.Single(candidate =>
                candidate.Address == "Pack/pack.xml"
            );
            ContentPackEditorDocument units = project.Documents.Single(candidate =>
                candidate.Address == "Pack/Data/units.xml"
            );
            string originalManifest = File.ReadAllText(manifest.TargetPath);
            manifest.SetText(manifest.Text.Replace("Sample pack", "Changed pack"));
            units.SetText("<Units>");

            Assert.Throws<XmlException>(() => ContentPackEditorStorage.Save(project));
            Assert.AreEqual(originalManifest, File.ReadAllText(manifest.TargetPath));
            Assert.IsFalse(File.Exists(units.TargetPath));
        }

        [TestCase("CountBuggula_Mod")]
        [TestCase("Old-Pack_Name")]
        public void Create_MixedCaseIdentifier_PreservesItsSpelling(string packID)
        {
            using ContentPackEditorProject project = ContentPackEditorStorage.Create(
                contentRoot,
                "base-pack",
                packID,
                "Existing project",
                "1.0.0"
            );

            ContentPackEditorStorage.Save(project);
            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );

            Assert.AreEqual(packID, reopened.ID);
        }

        [Test]
        public void Create_InvalidIdentifier_DoesNotCreatePackDirectory()
        {
            Assert.Throws<ArgumentException>(() =>
                ContentPackEditorStorage.Create(
                    contentRoot,
                    "base-pack",
                    "Bad Pack",
                    "Bad pack",
                    "1.0.0"
                )
            );
            Assert.AreEqual(
                1,
                Directory.EnumerateDirectories(Path.Combine(contentRoot, "Packs")).Count()
            );
        }

        [TestCase("-")]
        [TestCase("--")]
        [TestCase("starts-")]
        [TestCase("-ends")]
        [TestCase("two--hyphens")]
        [TestCase("../outside")]
        [TestCase("nested/pack")]
        [TestCase("nested\\pack")]
        [TestCase("bad.name")]
        public void Create_StructurallyInvalidIdentifier_DoesNotCreatePackDirectory(string packID)
        {
            Assert.Throws<ArgumentException>(() =>
                ContentPackEditorStorage.Create(
                    contentRoot,
                    "base-pack",
                    packID,
                    "Bad pack",
                    "1.0.0"
                )
            );
            Assert.AreEqual(
                1,
                Directory.EnumerateDirectories(Path.Combine(contentRoot, "Packs")).Count()
            );
        }

        [Test]
        public void CreateInFolder_OutsideInstalledPacks_ResolvesInheritedDocumentsAndReopens()
        {
            string folder = Path.Combine(contentRoot, "Working", "MyPack");
            ContentPackEditorProject project = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                folder,
                "my-pack",
                "My pack",
                "1.0.0"
            );
            ContentPackEditorDocument units = project.Documents.Single(document =>
                document.Address == "Pack/Data/units.xml"
            );
            units.SetText("<Units><Unit ID='changed'/></Units>");
            ContentPackEditorStorage.Save(project);

            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                folder
            );

            Assert.AreEqual(
                System.Xml.Linq.XElement.Parse(units.Text).ToString(),
                System
                    .Xml.Linq.XElement.Parse(
                        reopened
                            .Documents.Single(document => document.Address == units.Address)
                            .Text
                    )
                    .ToString()
            );
            Assert.AreEqual(
                "<Units />",
                File.ReadAllText(
                    Path.Combine(contentRoot, "Packs", "BasePack", "Data", "units.xml")
                )
            );
            Assert.IsFalse(Directory.Exists(Path.Combine(contentRoot, "Packs", "MyPack")));
        }

        [Test]
        public void Save_ExternallyCreatedOverride_PreservesExternalFileAndPendingEdits()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument document = project.Documents.Single(candidate =>
                candidate.Address == "Pack/Data/units.xml"
            );
            document.SetText("<Units><Unit /></Units>");
            Directory.CreateDirectory(Path.GetDirectoryName(document.TargetPath));
            File.WriteAllText(document.TargetPath, "<Units><Other /></Units>");

            Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project));

            Assert.AreEqual("<Units><Other /></Units>", File.ReadAllText(document.TargetPath));
            Assert.IsTrue(document.IsDirty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Save_ApprovedDiskRevision_ChangesOnlyTheApprovedVersion(bool changedAgain)
        {
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument document = project.Documents.Single(item =>
                item.Address == "Pack/Data/units.xml"
            );
            document.SetText("<Units><Editor /></Units>");
            Directory.CreateDirectory(Path.GetDirectoryName(document.TargetPath));
            File.WriteAllText(document.TargetPath, "<Units><External /></Units>");
            ContentPackEditorFileConflict conflict = ContentPackEditorFileConflict.FromException(
                Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project))
            );
            Assert.That(conflict.FilePath, Is.EqualTo(document.TargetPath));
            Assert.That(conflict.CanOverwrite, Is.True);
            var approvals = new Dictionary<ContentPackEditorDocument, ContentPackEditorFileConflict>
            {
                [document] = conflict,
            };

            if (changedAgain)
            {
                const string newer = "<Units><Newer /></Units>";
                File.WriteAllText(document.TargetPath, newer);
                var updated = ContentPackEditorFileConflict.FromException(
                    Assert.Throws<IOException>(() =>
                        ContentPackEditorStorage.Save(project, approvals)
                    )
                );
                Assert.That(updated.DiskText, Is.EqualTo(newer));
                Assert.That(File.ReadAllText(document.TargetPath), Is.EqualTo(newer));
            }
            else
            {
                ContentPackEditorStorage.Save(project, approvals);
                StringAssert.Contains("<Editor />", File.ReadAllText(document.TargetPath));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReloadDocument_ThemeWithReplacedRecording_DiscardRestoresOriginalImport(
            bool saved
        )
        {
            using var project = CreateModWithAdvisor();
            string path = ReloadThemeAfterReplacement(project, saved);

            project.DiscardChanges();

            Assert.That(File.ReadAllText(path), Is.EqualTo("original"));
        }

        [Test]
        public void ReloadDocument_UndoneImportWithoutRedo_RestoresTheSavedRecording()
        {
            using var project = CreateModWithAdvisor();
            var clip = UndoSavedImport(project);
            string other = Path.Combine(contentRoot, "menu.wav");
            File.WriteAllText(other, "menu");
            ContentEditorAudioEdits.Import(project, MenuSelection(project), other, false);
            Assert.That(project.CanRedo, Is.False);

            ContentPackEditorStorage.ReloadDocument(project, clip.Field.Document);

            Assert.That(File.ReadAllText(AdvisorClip(project).FilePath), Is.EqualTo("saved"));
            Assert.That(project.Undo(), Is.True);
            Assert.That(AdvisorClip(project).FilePath, Is.EqualTo(clip.FilePath));
        }

        [Test]
        public void ReloadDocument_UndoneImportRestoredExternally_PreservesTheExternalFile()
        {
            using var project = CreateModWithAdvisor();
            var clip = UndoSavedImport(project);
            File.WriteAllText(clip.FilePath, "external");

            Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.ReloadDocument(project, clip.Field.Document)
            );

            Assert.That(File.ReadAllText(clip.FilePath), Is.EqualTo("external"));
            Assert.That(project.CanRedo, Is.True);
            File.Delete(clip.FilePath);
            ContentPackEditorStorage.ReloadDocument(project, clip.Field.Document);
        }

        [Test]
        public void ReloadDocument_ThemeWithReplacedRecording_KeepsFileOnlyUndo()
        {
            using var project = CreateModWithAdvisor();
            string path = ReloadThemeAfterReplacement(project, true);

            Assert.That(project.IsDirty, Is.True);
            Assert.That(project.Undo(), Is.True);
            Assert.That(File.ReadAllText(path), Is.EqualTo("original"));
            Assert.That(project.Redo(), Is.True);
            Assert.That(File.ReadAllText(path), Is.EqualTo("replacement"));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ReloadDocument_ModManifestChanges_PreservesRecordingSavePoint(
            bool changeCompatibility,
            bool restoring
        )
        {
            using var project = CreatePinnedVisualMod();
            string original = Path.Combine(contentRoot, ApplicationSounds.Select + ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(original));
            File.WriteAllText(original, "installed");
            string recording = Path.Combine(contentRoot, "custom.wav");
            File.WriteAllText(recording, "custom");
            ContentEditorAudioEdits.Import(project, MenuSelection(project), recording, false);
            if (restoring)
            {
                ContentPackEditorStorage.Save(project);
                ContentEditorAudioEdits.Restore(project, MenuSelection(project));
            }

            var manifest = project.ModManifest;
            var disk = XElement.Load(manifest.TargetPath);
            if (changeCompatibility)
            {
                disk.Elements("BasePackID").Remove();
                disk.Elements("BasePackVersion").Remove();
            }
            else
                disk.SetElementValue("Version", "1.1.0");
            disk.Save(manifest.TargetPath);
            var conflict = ContentPackEditorFileConflict.FromException(
                Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project))
            );
            ContentPackEditorStorage.ReloadDocument(project, conflict.Document);

            Assert.That(project.IsDirty, Is.True);
            project.DiscardChanges();
            Assert.That(
                File.ReadAllText(MenuSelection(project).FilePath),
                Is.EqualTo(restoring ? "custom" : "installed")
            );
        }

        [Test]
        public void ReloadDocument_NewManifestVersion_KeepsIndependentRecordingUndoAndRedo()
        {
            using var project = CreatePinnedVisualMod();
            string recording = Path.Combine(contentRoot, "custom.wav");
            File.WriteAllText(recording, "custom");
            ContentEditorAudioEdits.Import(project, MenuSelection(project), recording, false);
            var manifest = project.ModManifest;
            var disk = XElement.Load(manifest.TargetPath);
            disk.SetElementValue("Version", "1.1.0");
            disk.Save(manifest.TargetPath);

            ContentPackEditorStorage.ReloadDocument(project, manifest);

            Assert.That(project.Undo(), Is.True);
            Assert.That(MenuSelection(project).FilePath, Is.Null);
            Assert.That(project.Redo(), Is.True);
            Assert.That(File.ReadAllText(MenuSelection(project).FilePath), Is.EqualTo("custom"));
            Assert.That(project.Version, Is.EqualTo("1.1.0"));
        }

        [Test]
        public void ReloadDocument_ChangedLoadOrder_KeepsTheOpenWorkingDependency()
        {
            using var project = OpenDependentProject();
            var manifest = project.ModManifest;
            var disk = XElement.Load(manifest.TargetPath);
            disk.Add(new XElement("LoadAfter", new XElement("ModID", "helper")));
            disk.Save(manifest.TargetPath);

            ContentPackEditorStorage.ReloadDocument(project, manifest);

            Assert.That(
                project.CreateResolver().Mods.Single(mod => mod.ID == "helper").ProjectFolder,
                Is.EqualTo("draft")
            );
        }

        [Test]
        public void ReloadDocument_RemovedRequirement_ReleasesTheWorkingDependency()
        {
            using var project = OpenDependentProject();
            string draft = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(contentRoot),
                "draft"
            );
            Assert.That(project.UsesDependencyFolder(draft), Is.True);
            var manifest = project.ModManifest;
            var disk = XElement.Load(manifest.TargetPath);
            disk.Elements("Requires").Remove();
            disk.Save(manifest.TargetPath);

            ContentPackEditorStorage.ReloadDocument(project, manifest);

            Assert.That(project.UsesDependencyFolder(draft), Is.False);
        }

        [Test]
        public void ReloadDocument_ChangedModCompatibility_PreservesUnsavedMenuLayout()
        {
            using var project = CreatePinnedVisualMod();
            SetExitLayout(project, new XElement("X", 29));
            var manifest = project.ModManifest;
            var disk = XElement.Load(manifest.TargetPath);
            disk.Elements("BasePackID").Remove();
            disk.Elements("BasePackVersion").Remove();
            disk.Save(manifest.TargetPath);

            ContentPackEditorStorage.ReloadDocument(project, manifest);

            var layout = project.Documents.Single(document => document.IsModPackOverlay);
            Assert.That(layout.IsDirty, Is.True);
            Assert.That(layout.Text, Does.Contain("<X>29</X>"));
            ContentPackEditorStorage.Save(project);
            Assert.That(File.ReadAllText(layout.TargetPath), Does.Contain("<X>29</X>"));
        }

        [Test]
        public void ReloadDocument_UnavailableModBase_KeepsTheOpenManifest()
        {
            using var project = CreatePinnedVisualMod();
            var manifest = project.ModManifest;
            var disk = XElement.Load(manifest.TargetPath);
            disk.SetElementValue("BasePackID", "unavailable-pack");
            disk.Save(manifest.TargetPath);

            Assert.Throws<ContentPackNotFoundException>(() =>
                ContentPackEditorStorage.ReloadDocument(project, manifest)
            );

            Assert.That(project.ModManifest, Is.SameAs(manifest));
            Assert.That(project.Mod.BasePackID, Is.EqualTo("base-pack"));
        }

        [Test]
        public void ReloadDocument_ExternalEdit_KeepsOtherDocumentsDirty()
        {
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument document = project.Documents.Single(item =>
                item.Address == "Pack/Data/units.xml"
            );
            ContentPackEditorDocument manifest = project.Documents.Single(item =>
                item.Address == "Pack/pack.xml"
            );
            XElement changedManifest = XElement.Parse(manifest.Text);
            changedManifest.SetElementValue("DisplayName", "Unsaved pack name");
            manifest.SetText(changedManifest.ToString());
            document.SetText("<Units><Editor /></Units>");
            Directory.CreateDirectory(Path.GetDirectoryName(document.TargetPath));
            const string external = "<Units><External /></Units>";
            File.WriteAllText(document.TargetPath, external);

            ContentPackEditorStorage.ReloadDocument(project, document);

            ContentPackEditorDocument reloaded = project.Documents.Single(item =>
                item.Address == document.Address
            );
            Assert.That(reloaded.Text, Is.EqualTo(external));
            Assert.That(reloaded.IsDirty, Is.False);
            Assert.That(File.ReadAllText(document.TargetPath), Is.EqualTo(external));
            Assert.That(manifest.IsDirty, Is.True);
            StringAssert.Contains("Unsaved pack name", manifest.Text);
        }

        [Test]
        public void ReloadDocument_UnfinishedDeclaration_KeepsDraftAndUsesLastValidReferences()
        {
            UpdateBaseFactionDefinition(faction => faction.CapitalShipsPath = "Data/old-ships.xml");
            WriteFixtureFile("Data/old-ships.xml", "<CapitalShips />");
            WriteFixtureFile("Data/draft-ships.xml", "<CapitalShips />");
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument faction = project.Documents.Single(item =>
                item.Address == "Pack/Factions/Fixture/faction.xml"
            );
            XElement valid = XElement.Parse(faction.Text);
            valid.SetElementValue("CapitalShipsPath", "Data/draft-ships.xml");
            faction.SetText(valid.ToString());
            const string unfinished = "<Faction>";
            faction.SetText(unfinished);

            ContentPackEditorDocument manifest = project.Documents.Single(item =>
                item.Address == "Pack/pack.xml"
            );
            XElement disk = XElement.Load(manifest.TargetPath);
            disk.SetElementValue("DisplayName", "External edit");
            disk.Save(manifest.TargetPath);

            ContentPackEditorStorage.ReloadDocument(project, manifest);

            Assert.That(project.DisplayName, Is.EqualTo("External edit"));
            Assert.That(faction.Text, Is.EqualTo(unfinished));
            Assert.That(faction.IsDirty, Is.True);
            string[] addresses = project
                .GetCatalogs()
                .Select(item => item.Document.Address)
                .ToArray();
            Assert.That(addresses, Does.Contain("Pack/Data/draft-ships.xml"));
            Assert.That(addresses, Does.Not.Contain("Pack/Data/old-ships.xml"));
        }

        [Test]
        public void ReloadDocument_ChangedBase_ReappliesDraftAndSavePointToNewDefaults()
        {
            const string initial =
                "<Units><InheritedValue>Before</InheritedValue><DraftValue>Default</DraftValue></Units>";
            WriteFixtureFile("Data/units.xml", initial);
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument units = project.Documents.Single(item =>
                item.Address == "Pack/Data/units.xml"
            );
            units.SetText(initial.Replace("Default", "Saved"));
            ContentPackEditorStorage.Save(project);
            units.SetText(initial.Replace("Default", "Pending"));

            string oldRoot = Path.Combine(contentRoot, "Packs", "BasePack");
            string newRoot = Path.Combine(contentRoot, "Packs", "NewBase");
            Directory.CreateDirectory(Path.Combine(newRoot, "Data"));
            var next = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                Path.Combine(oldRoot, "pack.xml")
            );
            next.ID = "new-base";
            ContentDefinitionSerializer.Serialize(Path.Combine(newRoot, "pack.xml"), next);
            File.Copy(
                Path.Combine(oldRoot, "Data/neutral.xml"),
                Path.Combine(newRoot, "Data/neutral.xml")
            );
            File.WriteAllText(
                Path.Combine(newRoot, "Data/units.xml"),
                initial.Replace("Before", "After")
            );

            ContentPackEditorDocument manifest = project.Documents.Single(item =>
                item.Address == "Pack/pack.xml"
            );
            XElement content = XElement.Load(manifest.TargetPath);
            content.SetElementValue("BasePackID", next.ID);
            content.Save(manifest.TargetPath);

            ContentPackEditorStorage.ReloadDocument(project, manifest);

            ContentPackEditorDocument reloaded = project.Documents.Single(item =>
                item.Address == units.Address
            );
            XElement draft = XElement.Parse(reloaded.Text);
            Assert.That(draft.Element("InheritedValue").Value, Is.EqualTo("After"));
            Assert.That(draft.Element("DraftValue").Value, Is.EqualTo("Pending"));
            Assert.That(reloaded.IsDirty, Is.True);

            project.DiscardChanges();
            XElement saved = XElement.Parse(reloaded.Text);
            Assert.That(saved.Element("InheritedValue").Value, Is.EqualTo("After"));
            Assert.That(saved.Element("DraftValue").Value, Is.EqualTo("Saved"));
            Assert.That(project.IsDirty, Is.False);
        }

        [TestCase("Faction", "CapitalShipsPath")]
        [TestCase("Scenario", "GenerationConfigPath")]
        public void ReloadDocument_ChangedDeclaration_UpdatesRegisteredFiles(
            string kind,
            string referenceMember
        )
        {
            const string declarationPath = "Definitions/entry.xml";
            UpdateBasePackDefinition(definition =>
                (kind == "Faction" ? definition.FactionPaths : definition.ScenarioPaths).Add(
                    declarationPath
                )
            );
            WriteFixtureFile(
                declarationPath,
                new XElement(
                    kind,
                    new XElement("ID", "entry"),
                    new XElement(referenceMember, "Data/old.xml")
                ).ToString()
            );
            WriteFixtureFile("Data/old.xml", "<Old />");
            WriteFixtureFile("Data/new.xml", "<New />");
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument declaration = project.Documents.Single(item =>
                item.Address == "Pack/" + declarationPath
            );
            ContentPackEditorDocument units = project.Documents.Single(item =>
                item.Address == "Pack/Data/units.xml"
            );
            units.SetText("<Units><Pending /></Units>");
            Assert.That(
                project.Documents.Select(item => item.Address),
                Does.Contain("Pack/Data/old.xml")
            );
            XElement external = XElement.Parse(declaration.Text);
            external.SetElementValue(referenceMember, "Data/new.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(declaration.TargetPath));
            external.Save(declaration.TargetPath);

            ContentPackEditorStorage.ReloadDocument(project, declaration);

            string[] addresses = project.Documents.Select(item => item.Address).ToArray();
            Assert.That(addresses, Does.Contain("Pack/Data/new.xml"));
            Assert.That(addresses, Does.Not.Contain("Pack/Data/old.xml"));
            Assert.That(project.Documents, Does.Contain(units));
            Assert.That(units.IsDirty, Is.True);
        }

        [Test]
        public void Save_ChangedInheritedSource_RefusesToWriteStaleOverride()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument document = project.Documents.Single(candidate =>
                candidate.Address == "Pack/Data/units.xml"
            );
            document.SetText("<Units><Unit /></Units>");
            File.WriteAllText(document.SourcePath, "<Units><Updated /></Units>");

            Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project));

            Assert.IsFalse(File.Exists(document.TargetPath));
            Assert.IsTrue(document.IsDirty);
        }

        [Test]
        public void OpenFolder_InstalledBasePack_RejectsEditingWithoutChangingFiles()
        {
            string folder = Path.Combine(contentRoot, "Packs", "BasePack");
            string before = File.ReadAllText(Path.Combine(folder, "pack.xml"));
            Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.OpenFolder(contentRoot, folder)
            );
            Assert.AreEqual(before, File.ReadAllText(Path.Combine(folder, "pack.xml")));
        }

        [Test]
        public void Save_InstalledReferenceProject_RejectsWritingBaseData()
        {
            ContentPackEditorProject reference = ContentPackEditorStorage.Open(
                contentRoot,
                "base-pack"
            );
            ContentPackEditorDocument document = reference.Documents.Single(item =>
                item.Address == "Pack/Data/units.xml"
            );
            document.SetText("<Units><Unit /></Units>");
            Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(reference));
            Assert.AreEqual("<Units />", File.ReadAllText(document.SourcePath));
        }

        [Test]
        public void ImportAsset_InstalledReferenceProject_RejectsWritingAssets()
        {
            ContentPackEditorProject reference = ContentPackEditorStorage.Open(
                contentRoot,
                "base-pack"
            );
            Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.ImportAsset(
                    reference,
                    Path.Combine(contentRoot, "file.png")
                )
            );
            Assert.IsFalse(Directory.Exists(Path.Combine(reference.PackRootPath, "Assets")));
        }

        [Test]
        public void CreateInFolder_InsideInstalledContent_RejectsCreation()
        {
            Assert.Throws<IOException>(() =>
                ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    "base-pack",
                    Path.Combine(contentRoot, "Packs", "NewPack"),
                    "new-pack",
                    "New pack",
                    "1.0.0"
                )
            );
        }

        /// <summary>
        /// Installs a temporary selection and restores the profile even when a check fails.
        /// </summary>
        /// <param name="selection">The selected releases and projects.</param>
        /// <param name="test">The checks to perform with this selection.</param>
        private static void WithLibrarySelection(UserContentSettings selection, Action test)
        {
            string path = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
            byte[] original = File.Exists(path) ? File.ReadAllBytes(path) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try
            {
                File.WriteAllText(
                    path,
                    UnityEngine.JsonUtility.ToJson(new global::UserSettings { Content = selection })
                );
                test();
            }
            finally
            {
                if (original == null)
                    File.Delete(path);
                else
                    File.WriteAllBytes(path, original);
            }
        }

        /// <summary>
        /// Creates a working mod in the isolated Projects folder.
        /// </summary>
        /// <param name="folder">The working directory name.</param>
        /// <param name="id">The native mod identity.</param>
        /// <returns>The editable mod.</returns>
        private ContentPackEditorProject CreateWorkingMod(string folder, string id) =>
            ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(ContentFileResolver.ResolveProjectsRootPath(contentRoot), folder),
                id,
                id,
                "1.0.0",
                asMod: true
            );

        /// <summary>
        /// Opens a mod with a pinned working dependency while an identical release is installed.
        /// </summary>
        /// <param name="useDraft">Whether to bind the draft or the installed release.</param>
        /// <returns>The open project with its captured dependency.</returns>
        private ContentPackEditorProject OpenDependentProject(bool useDraft = true)
        {
            using var helper = CreateWorkingMod("draft", "helper");
            string installed = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                "helper"
            );
            Directory.CreateDirectory(installed);
            File.Copy(
                Path.Combine(helper.ProjectRootPath, "pack.xml"),
                Path.Combine(installed, "pack.xml")
            );
            using var child = CreateWorkingMod("child", "child");
            string path = Path.Combine(child.ProjectRootPath, "pack.xml");
            var manifest = XElement.Load(path);
            manifest.Add(
                XElement.Parse(
                    "<Requires><Mod><ID>helper</ID><Version>1.0.0</Version></Mod></Requires>"
                )
            );
            manifest.Save(path);
            var mod = ContentFileResolver.ReadValidatedMod(child.ProjectRootPath);
            var resolver = ContentPackLoader.CreateModFolderResolver(
                contentRoot,
                child.ProjectRootPath,
                mod,
                selectProjects: (_, _) =>
                    useDraft ? new Dictionary<string, string> { { "helper", "draft" } } : null
            );
            using var source = new ContentPackEditorProject(
                resolver,
                child.Definition,
                Array.Empty<ContentPackEditorDocument>(),
                child.ProjectRootPath,
                mod
            );
            return ContentPackEditorStorage.OpenSnapshot(source, child.ProjectRootPath);
        }

        /// <summary>
        /// Hashes a fixture payload without buffering its complete contents.
        /// </summary>
        /// <param name="path">The fixture source or imported copy.</param>
        /// <returns>The complete content digest.</returns>
        private static string GetFileHash(string path)
        {
            using SHA256 hash = SHA256.Create();
            using FileStream input = File.OpenRead(path);
            return BitConverter.ToString(hash.ComputeHash(input));
        }

        /// <summary>
        /// Creates a mod with an unassigned advisor response.
        /// </summary>
        /// <returns>The editable presentation project.</returns>
        private ContentPackEditorProject CreateModWithAdvisor()
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<StrategyAdvisor><AudioRoot>Pack/Voices</AudioRoot>"
                    + "<InvalidOrderRejected><Audio/></InvalidOrderRejected>"
                    + "</StrategyAdvisor></FactionTheme></FactionThemes>"
            );
            return CreatePinnedVisualMod();
        }

        /// <summary>
        /// Undoes a saved import before an external edit to the assigned theme.
        /// </summary>
        /// <param name="project">The editable mod.</param>
        /// <returns>The recording referenced by the saved theme.</returns>
        private ContentEditorAudioClip UndoSavedImport(ContentPackEditorProject project)
        {
            string source = Path.Combine(contentRoot, "voice.wav");
            File.WriteAllText(source, "saved");
            ContentEditorAudioEdits.Import(project, AdvisorClip(project), source, false);
            var clip = AdvisorClip(project);
            ContentPackEditorStorage.Save(project);
            Assert.That(project.Undo(), Is.True);
            File.AppendAllText(clip.Field.Document.TargetPath, "<!-- External change -->");
            return clip;
        }

        /// <summary>
        /// Reloads an externally edited theme with a pending recording replacement.
        /// </summary>
        /// <param name="project">The mod containing the advisor response.</param>
        /// <param name="saved">Whether the editor saved the initial assignment.</param>
        /// <returns>The path of the replaced recording.</returns>
        private string ReloadThemeAfterReplacement(ContentPackEditorProject project, bool saved)
        {
            var source = Path.Combine(contentRoot, "voice.wav");
            File.WriteAllText(source, "original");
            ContentEditorAudioEdits.Import(project, AdvisorClip(project), source, false);
            var clip = AdvisorClip(project);
            var theme = clip.Field.Document;
            if (saved)
                ContentPackEditorStorage.Save(project);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(theme.TargetPath));
                File.WriteAllText(theme.TargetPath, theme.Text);
            }
            File.WriteAllText(source, "replacement");
            ContentEditorAudioEdits.Import(project, clip, source, false);
            File.AppendAllText(theme.TargetPath, "<!-- External change -->");
            ContentPackEditorStorage.ReloadDocument(project, theme);
            return clip.FilePath;
        }

        /// <summary>
        /// Resolves the current advisor response after an import.
        /// </summary>
        /// <param name="project">The working mod.</param>
        /// <returns>The advisor response row.</returns>
        private static ContentEditorAudioClip AdvisorClip(ContentPackEditorProject project)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs(), true);
            return new ContentEditorAudioCatalog(project)
                .GetClips(navigation.Find("audio/strategy").Fields)
                .Single(item => item.Field.MemberName == "Audio");
        }

        /// <summary>
        /// Resolves the menu selection recording after changes to the project or its manifest.
        /// </summary>
        /// <param name="project">The working mod.</param>
        /// <returns>The current selection sound.</returns>
        private static ContentEditorAudioClip MenuSelection(ContentPackEditorProject project)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs(), true);
            return new ContentEditorAudioCatalog(project)
                .GetClips(navigation.Find("audio/main-menu").Fields)
                .Single(item => item.Address == ApplicationSounds.Select);
        }

        /// <summary>
        /// Creates a project with an explicit preview pack and an editable menu override.
        /// </summary>
        /// <returns>The newly created visuals and audio mod.</returns>
        private ContentPackEditorProject CreatePinnedVisualMod() =>
            ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(contentRoot, "voice-mod"),
                "voice-mod",
                "Voice mod",
                "1.0.0",
                asMod: true,
                clientOnly: true
            );
    }
}
