using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Missions;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.ContentEditor.Integration
{
    [TestFixture]
    [Category("Integration")]
    public sealed class ContentPackEditorStorageTests : ContentPackEditorTestBase
    {
        [TestCase("Officers")]
        [TestCase("Starfighters")]
        [TestCase("Capital ships")]
        [TestCase("Troops")]
        [TestCase("Special forces")]
        [TestCase("Buildings")]
        [Category("RequiresMedia")]
        public void Save_AddedUnit_LoadsInTheRuntimeCatalog(string category)
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Name == category);
            ContentPackEditorRecord unit = project.AddUnit(catalog);

            string member =
                category == "Officers"
                    ? "RecruitingFactionInstanceIDs"
                    : "ManufacturingFactionInstanceIDs";
            string faction = project.GetFactionOptions().Last().Key;
            project.SetFieldValues(unit.GetField(member), new[] { faction });

            ContentPackEditorStorage.Save(project);

            ContentFileResolver source = ContentPackLoader.CreatePackResolver(
                project.ContentRootPath,
                project.Definition.BasePackID
            );
            ContentFileResolver resolver = new ContentFileResolver(
                project.ContentRootPath,
                project.PackRootPath,
                fallbackPackRootPaths: new[] { source.PackRootPath }
            );
            ContentPack loaded = ContentPackLoader.LoadPack(
                resolver,
                project.Definition,
                project.Definition.DefaultScenarioID
            );
            var definitions = loaded
                .GameData.Buildings.Cast<ISceneNode>()
                .Concat(loaded.GameData.CapitalShips)
                .Concat(loaded.GameData.Starfighters)
                .Concat(loaded.GameData.Regiments)
                .Concat(loaded.GameData.SpecialForces)
                .Concat(loaded.GameData.Officers);
            ISceneNode created = definitions.Single(definition =>
                definition.TypeID == unit.ID && definition.DisplayName == unit.Name
            );
            CollectionAssert.AreEqual(
                new[] { faction },
                created is Officer officer
                    ? officer.RecruitingFactionInstanceIDs
                    : ((IManufacturable)created).ManufacturingFactionInstanceIDs
            );
        }

        [Test]
        public void Save_InheritedSettingEdit_WritesOnlyTheAuthoredValue()
        {
            ContentPackEditorProject project = CreateThemeProject();
            project.SetField(ThemeField(project, "FactionPrimaryColorHex"), "blue");

            ContentPackEditorStorage.Save(project);

            XElement saved = XElement.Load(ThemePath(project));
            Assert.AreEqual("true", (string)saved.Attribute("Inherit"));
            Assert.IsNull(saved.Element("FactionTheme").Element("UseUpperButtonLayout"));
            Assert.AreEqual(
                "blue",
                (string)saved.Element("FactionTheme").Element("FactionPrimaryColorHex")
            );
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            Assert.AreEqual("true", ThemeField(reopened, "UseUpperButtonLayout").Value);
            Assert.IsTrue(ThemeField(reopened, "UseUpperButtonLayout").IsInherited);
        }

        [Test]
        public void Save_UneditedInheritedSettings_DoesNotCreateAnOverride()
        {
            ContentPackEditorProject project = CreateThemeProject();
            Assert.AreEqual("red", ThemeField(project, "FactionPrimaryColorHex").Value);

            ContentPackEditorStorage.Save(project);

            Assert.IsFalse(File.Exists(ThemePath(project)));
        }

        [Test]
        public void OpenFolder_UpdatedBaseSetting_UsesNewValueWithoutChangingAuthoredValue()
        {
            ContentPackEditorProject project = CreateThemeProject();
            project.SetField(ThemeField(project, "FactionPrimaryColorHex"), "blue");
            ContentPackEditorStorage.Save(project);
            WriteFixtureFile("Data/theme.xml", ThemeXml(false));

            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );

            Assert.AreEqual("false", ThemeField(reopened, "UseUpperButtonLayout").Value);
            Assert.AreEqual("blue", ThemeField(reopened, "FactionPrimaryColorHex").Value);
        }

        [Test]
        public void ResetFieldToInherited_SavedOverride_RemovesFileAndPreservesUndo()
        {
            ContentPackEditorProject project = CreateThemeProject();
            project.SetField(ThemeField(project, "FactionPrimaryColorHex"), "blue");
            ContentPackEditorStorage.Save(project);

            project.ResetFieldToInherited(ThemeField(project, "FactionPrimaryColorHex"));
            ContentPackEditorStorage.Save(project);

            Assert.IsFalse(File.Exists(ThemePath(project)));
            Assert.AreEqual("red", ThemeField(project, "FactionPrimaryColorHex").Value);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual("blue", ThemeField(project, "FactionPrimaryColorHex").Value);
            Assert.IsTrue(project.IsDirty);
            Assert.IsTrue(project.Redo());
            Assert.AreEqual("red", ThemeField(project, "FactionPrimaryColorHex").Value);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Save_ExplicitFalseMatchingUpdatedBase_KeepsItsOverride()
        {
            ContentPackEditorProject project = CreateThemeProject();
            project.SetField(ThemeField(project, "UseUpperButtonLayout"), "false");
            ContentPackEditorStorage.Save(project);
            WriteFixtureFile("Data/theme.xml", ThemeXml(false));
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            reopened.SetField(ThemeField(reopened, "FactionPrimaryColorHex"), "blue");

            ContentPackEditorStorage.Save(reopened);

            Assert.AreEqual(
                "false",
                (string)
                    XElement
                        .Load(ThemePath(reopened))
                        .Element("FactionTheme")
                        .Element("UseUpperButtonLayout")
            );
            Assert.IsFalse(ThemeField(reopened, "UseUpperButtonLayout").IsInherited);
        }

        [Test]
        public void Save_ExternallyChangedInheritedSetting_RejectsWritingAnOverride()
        {
            ContentPackEditorProject project = CreateThemeProject();
            project.SetField(ThemeField(project, "FactionPrimaryColorHex"), "blue");
            WriteFixtureFile("Data/theme.xml", ThemeXml(false));

            Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project));
            Assert.IsFalse(File.Exists(ThemePath(project)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Save_LegacyThemeReferences_WritesThemePaths(bool legacyNeutral)
        {
            WriteFixtureFile(
                "Factions/Sample/faction.xml",
                "<Faction><ID>sample</ID><ThemePath>Data/sample.xml</ThemePath></Faction>"
            );
            WriteFixtureFile(
                "Data/sample.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>sample</FactionInstanceID></FactionTheme></FactionThemes>"
            );
            UpdateBasePackDefinition(pack => pack.FactionPaths.Add("Factions/Sample/faction.xml"));
            using ContentPackEditorProject created = CreateWorkingProject();
            string path = Path.Combine(created.PackRootPath, "pack.xml");
            if (legacyNeutral)
            {
                XElement legacy = XElement.Load(path);
                legacy.Element("ThemePaths").Remove();
                legacy.Add(new XElement("NeutralThemePath", "Data/neutral.xml"));
                legacy.Save(path);
            }
            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                created.PackRootPath
            );

            ContentPackEditorStorage.Save(reopened);

            XElement manifest = XElement.Load(path);
            Assert.That(manifest.Element("NeutralThemePath"), Is.Null);
            Assert.That(
                manifest.Element("ThemePaths").Elements("Path").Select(element => element.Value),
                Is.EqualTo(new[] { "Data/neutral.xml", "Data/sample.xml" })
            );
        }

        [Test]
        public void Save_MixedNeutralReferences_WritesOnlyExplicitNeutral()
        {
            using ContentPackEditorProject created = CreateWorkingProject();
            string path = Path.Combine(created.PackRootPath, "pack.xml");
            XElement mixed = XElement.Load(path);
            mixed.Add(new XElement("NeutralThemePath", "Data/old-neutral.xml"));
            mixed.Save(path);
            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                created.PackRootPath
            );

            ContentPackEditorStorage.Save(reopened);

            XElement manifest = XElement.Load(path);
            Assert.That(manifest.Element("NeutralThemePath"), Is.Null);
            Assert.That(
                manifest.Element("ThemePaths").Elements("Path").Select(element => element.Value),
                Is.EqualTo(new[] { "Data/neutral.xml" })
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Save_InvalidNeutralThemeCount_RejectsThePack(bool duplicate)
        {
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument neutral = project.Documents.Single(document =>
                document.Address == "Pack/Data/neutral.xml"
            );
            XElement xml = XElement.Parse(neutral.Text);
            if (duplicate)
                xml.Add(new XElement("FactionTheme", new XElement("FactionInstanceID", "default")));
            else
                xml.Element("FactionTheme").SetElementValue("FactionInstanceID", "other-faction");
            project.SetDocumentText(neutral, xml.ToString());

            Assert.Throws<InvalidDataException>(() => ContentPackEditorStorage.Save(project));
        }

        [Test]
        public void SaveModRule_KeepingARequiredMod_PreservesItsVersionPin()
        {
            string mods = ContentFileResolver.ResolveModsRootPath(contentRoot);
            using ContentPackEditorProject dependency = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(mods, "colors"),
                "colors",
                "Colors",
                "1.0.0",
                asMod: true
            );
            using ContentPackEditorProject another = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(mods, "art"),
                "art",
                "Art",
                "1.0.0",
                asMod: true
            );
            using ContentPackEditorProject created = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(mods, "sample"),
                "sample",
                "Sample",
                "1.0.0",
                asMod: true
            );
            string manifest = Path.Combine(created.ProjectRootPath, "pack.xml");
            XElement xml = XElement.Load(manifest);
            xml.Add(
                XElement.Parse(
                    "<Requires><Mod><ID>colors</ID><Version>1.0.0</Version></Mod></Requires>"
                )
            );
            xml.Save(manifest);
            using ContentPackEditorProject project = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                created.ProjectRootPath
            );

            using ContentPackEditorProject saved = ContentPackEditorStorage.SaveModRule(
                project,
                ContentEditorModRule.Requires,
                new[] { "art", "colors" }
            );

            Assert.AreEqual("1.0.0", saved.Mod.Requires.Single(mod => mod.ID == "colors").Version);
        }

        [TestCase(ContentPackageType.GamePack)]
        [TestCase(ContentPackageType.Mod)]
        public void SetPackageType_UntypedManifest_OpensAsChosenType(ContentPackageType type)
        {
            string folder = Path.Combine(contentRoot, "PackageTypeFixture");
            using (
                ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    "base-pack",
                    folder,
                    "package-type-fixture",
                    "Package type fixture",
                    "1.0.0",
                    asMod: type == ContentPackageType.Mod
                )
            ) { }
            string path = Path.Combine(folder, ContentPackageManifest.FileName);
            XElement manifest = XElement.Load(path);
            Assert.That(manifest.Name.LocalName, Is.EqualTo(ContentPackageManifest.RootName));
            Assert.That((string)manifest.Attribute("Type"), Is.EqualTo(type.ToString()));
            manifest.Attribute("Type")?.Remove();
            manifest.Save(path);

            ContentPackEditorStorage.SetPackageType(contentRoot, folder, type);

            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                folder
            );
            Assert.That(reopened.Mod != null, Is.EqualTo(type == ContentPackageType.Mod));
        }

        [Test]
        public void OpenFolder_LegacyEraType_LoadsGamePack()
        {
            string folder = Path.Combine(contentRoot, "LegacyGamePack");
            using (
                ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    "base-pack",
                    folder,
                    "legacy-game-pack",
                    "Legacy game pack",
                    "1.0.0"
                )
            ) { }
            string path = Path.Combine(folder, ContentPackageManifest.FileName);
            XElement manifest = XElement.Load(path);
            manifest.SetAttributeValue("Type", "Era");
            manifest.Save(path);

            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                folder
            );

            Assert.That(reopened.ID, Is.EqualTo("legacy-game-pack"));
            Assert.That(reopened.Mod, Is.Null);
        }

        [Test]
        public void OpenFolder_ModHasRequirement_ShowsItsInheritedValues()
        {
            WriteFixtureFile("Data/theme.xml", ThemeXml(true));
            UpdateBasePackDefinition(pack => pack.ThemePaths.Add("Data/theme.xml"));
            string mods = ContentFileResolver.ResolveModsRootPath(contentRoot);
            ContentPackEditorProject required = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(mods, "colors"),
                "colors",
                "Colors",
                "1.0.0",
                asMod: true
            );
            required.SetField(ThemeField(required, "FactionPrimaryColorHex"), "blue");
            ContentPackEditorStorage.Save(required);
            string project = Path.Combine(contentRoot, "Projects", "layout");
            Directory.CreateDirectory(project);
            File.WriteAllText(
                Path.Combine(project, "mod.xml"),
                "<ContentModDefinition><ID>layout</ID><DisplayName>Layout</DisplayName><Version>1.0.0</Version>"
                    + "<BasePackID>base-pack</BasePackID><BasePackVersion>1.0.0</BasePackVersion>"
                    + "<Requires><Mod><ID>colors</ID></Mod></Requires></ContentModDefinition>"
            );

            ContentPackEditorProject opened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project
            );

            Assert.That(ThemeField(opened, "FactionPrimaryColorHex").Value, Is.EqualTo("blue"));
        }

        [Test]
        public async Task WriteSnapshotAsync_TwoModsEditOneDocument_LoadsBothOverridesAsync()
        {
            WriteFixtureFile("Data/theme.xml", ThemeXml(true));
            UpdateBasePackDefinition(pack => pack.ThemePaths.Add("Data/theme.xml"));
            string projects = Path.Combine(contentRoot, "Projects");
            string mods = ContentFileResolver.ResolveModsRootPath(contentRoot);
            ContentPackEditorProject color = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(projects, "colors"),
                "colors",
                "Colors",
                "1.0.0",
                asMod: true
            );
            ContentPackEditorProject layout = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(projects, "layout"),
                "layout",
                "Layout",
                "1.0.0",
                asMod: true
            );
            color.SetField(ThemeField(color, "FactionPrimaryColorHex"), "blue");
            layout.SetField(ThemeField(layout, "UseUpperButtonLayout"), "false");
            await ContentPackEditorExporter.WriteSnapshotAsync(
                color,
                Path.Combine(mods, "colors"),
                CancellationToken.None
            );
            await ContentPackEditorExporter.WriteSnapshotAsync(
                layout,
                Path.Combine(mods, "layout"),
                CancellationToken.None
            );

            ContentFileResolver resolver = ContentPackLoader.DiscoverModResolver(
                contentRoot,
                "base-pack",
                null
            );
            XElement theme = XElement
                .Parse(ContentXmlOverrides.Load(resolver, "Pack/Data/theme.xml"))
                .Element("FactionTheme");

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "colors", "layout" })
            );
            Assert.That(theme.Element("FactionPrimaryColorHex")?.Value, Is.EqualTo("blue"));
            Assert.That(theme.Element("UseUpperButtonLayout")?.Value, Is.EqualTo("false"));
            Assert.That(resolver.DescribeModOverrides(), Is.Empty);
        }

        [Test]
        public void Save_TwoModsAddHardpointsToTheSameShip_LoadsBothMounts()
        {
            const string relativePath = "Factions/Fixture/Data/capital-ships.xml";
            UpdateBaseFactionDefinition(faction => faction.CapitalShipsPath = relativePath);
            WriteFixtureFile(
                relativePath,
                "<CapitalShips><CapitalShip><TypeID>test-ship</TypeID><DisplayName>Test ship</DisplayName></CapitalShip></CapitalShips>"
            );
            string mods = ContentFileResolver.ResolveModsRootPath(contentRoot);
            foreach (string id in new[] { "upper-turret", "lower-turret" })
            {
                using ContentPackEditorProject project = ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    "base-pack",
                    Path.Combine(mods, id),
                    id,
                    id,
                    "1.0.0",
                    asMod: true
                );
                ContentPackEditorRecord ship = project
                    .GetCatalogs()
                    .Single(catalog => catalog.Name == "Capital ships")
                    .Records.Single();
                project.AddShipComponent(ship, nameof(Hardpoint));
                ContentPackEditorStorage.Save(project);
            }

            ContentFileResolver resolver = ContentPackLoader.DiscoverModResolver(
                contentRoot,
                "base-pack",
                null
            );
            XElement merged = XElement.Parse(
                ContentXmlOverrides.Load(resolver, "Pack/" + relativePath)
            );
            Assert.That(
                merged
                    .Descendants("Hardpoint")
                    .Select(mount => (string)mount.Attribute("ComponentID")),
                Is.EquivalentTo(new[] { "upper-turret-hardpoint-1", "lower-turret-hardpoint-1" })
            );
        }

        [Test]
        public void Save_ShieldGeneratorEdits_OnInheritedShip_LoadsOnlyTheInstalledGenerator()
        {
            const string relativePath = "Factions/Fixture/Data/capital-ships.xml";
            UpdateBaseFactionDefinition(faction => faction.CapitalShipsPath = relativePath);
            WriteFixtureFile(
                relativePath,
                "<CapitalShips><CapitalShip><TypeID>test-ship</TypeID><DisplayName>Test ship</DisplayName>"
                    + "<Components><ShieldGenerator ComponentID='first'><Capacity>1</Capacity></ShieldGenerator>"
                    + "<ShieldGenerator ComponentID='second'><Capacity>2</Capacity></ShieldGenerator></Components>"
                    + "</CapitalShip></CapitalShips>"
            );

            string modFolder = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                "shields"
            );
            using ContentPackEditorProject project = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                modFolder,
                "shields",
                "Shields",
                "1.0.0",
                asMod: true
            );
            ContentPackEditorRecord ship = GetShip(project);
            XElement first = ship.GetShipComponents().First();
            project.RemoveShipComponent(ship, first);
            XElement added = project.AddShipComponent(ship, nameof(ShieldGenerator));
            var location = new System.Numerics.Vector3(2, 1, -3);
            project.MoveShipComponent(ship, added, location, "Bridge/Generator");
            ContentPackEditorField capacity = ContentEditorContentSections
                .ShipComponentFields(ship, added, new ShieldGenerator())
                .Single(field => field.MemberName == nameof(ShieldGenerator.Capacity));
            project.SetField(capacity, "100");
            ContentPackEditorStorage.Save(project);

            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                modFolder
            );
            var parts = ContentEditorContentSections.ReadShipComponents(GetShip(reopened));
            Assert.That(
                parts.Select(part => part.Component.ComponentID),
                Is.EqualTo(new[] { "second", "shields-component-1" })
            );
            var generator = (ShieldGenerator)parts[1].Component;
            Assert.That(generator.Capacity, Is.EqualTo(100));
            Assert.That(generator.Position, Is.EqualTo(location));
            Assert.That(generator.ModelNodePath, Is.EqualTo("Bridge/Generator"));

            static ContentPackEditorRecord GetShip(ContentPackEditorProject editor) =>
                editor
                    .GetCatalogs()
                    .Single(catalog => catalog.Name == "Capital ships")
                    .Records.Single();
        }

        [Test]
        public void Save_WeaponBankEdits_OnInheritedHardpoint_ReloadsTheSelectedBanks()
        {
            const string relativePath = "Factions/Fixture/Data/capital-ships.xml";
            UpdateBaseFactionDefinition(faction => faction.CapitalShipsPath = relativePath);
            WriteFixtureFile(
                relativePath,
                "<CapitalShips><CapitalShip><TypeID>test-ship</TypeID><DisplayName>Test ship</DisplayName>"
                    + "<Components><Hardpoints><Hardpoint ComponentID='turret'><Banks>"
                    + "<Bank BankID='original'><WeaponType>LaserCannon</WeaponType><Range>50</Range></Bank>"
                    + "</Banks></Hardpoint></Hardpoints></Components></CapitalShip></CapitalShips>"
            );
            string modFolder = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                "armament"
            );
            using ContentPackEditorProject project = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                modFolder,
                "armament",
                "Armament",
                "1.0.0",
                asMod: true
            );
            ContentPackEditorRecord ship = GetShip(project);
            XElement mount = ship.GetShipHardpoints().Single();
            var collection = new ContentPackEditorCollection(ship, mount, nameof(Hardpoint.Banks));
            project.AddCollectionEntry(collection);
            project.AddCollectionEntry(collection);
            project.RemoveCollectionEntry(collection, 0);
            var edited = ContentEditorContentSections.ReadShipHardpoints(ship).Single();
            ContentPackEditorField range = ContentEditorContentSections
                .WeaponBankFields(ship, mount, edited.Component, 1)
                .Single(field => field.MemberName == nameof(WeaponBank.Range));
            project.SetField(range, "120");
            ContentPackEditorStorage.Save(project);

            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                modFolder
            );
            var banks = ContentEditorContentSections
                .ReadShipHardpoints(GetShip(reopened))
                .Single()
                .Component.Banks;
            Assert.That(
                banks.Select(bank => bank.BankID),
                Is.EqualTo(new[] { "armament-bank-1", "armament-bank-2" })
            );
            Assert.That(banks.Select(bank => bank.Range), Is.EqualTo(new[] { 1d, 120d }));

            static ContentPackEditorRecord GetShip(ContentPackEditorProject editor) =>
                editor
                    .GetCatalogs()
                    .Single(catalog => catalog.Name == "Capital ships")
                    .Records.Single();
        }

        [Test]
        public async Task WriteSnapshotAsync_InheritedSettingEdit_ExportsOnlyTheOverrideAsync()
        {
            ContentPackEditorProject project = CreateThemeProject();
            project.SetField(ThemeField(project, "FactionPrimaryColorHex"), "blue");
            string snapshot = Path.Combine(contentRoot, "Snapshot");
            Directory.CreateDirectory(snapshot);

            await ContentPackEditorExporter.WriteSnapshotAsync(
                project,
                snapshot,
                CancellationToken.None
            );

            XElement saved = XElement.Load(Path.Combine(snapshot, "Data/theme.xml"));
            Assert.IsNull(saved.Element("FactionTheme").Element("UseUpperButtonLayout"));
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                snapshot
            );
            Assert.AreEqual("true", ThemeField(reopened, "UseUpperButtonLayout").Value);
            Assert.IsFalse(File.Exists(ThemePath(project)));
        }

        [Test]
        public async Task WriteSnapshotAsync_UnsavedReset_OmitsTheSavedOverrideAsync()
        {
            ContentPackEditorProject project = CreateThemeProject();
            project.SetField(ThemeField(project, "FactionPrimaryColorHex"), "blue");
            ContentPackEditorStorage.Save(project);
            project.ResetFieldToInherited(ThemeField(project, "FactionPrimaryColorHex"));
            string snapshot = Path.Combine(contentRoot, "Snapshot");
            Directory.CreateDirectory(snapshot);

            await ContentPackEditorExporter.WriteSnapshotAsync(
                project,
                snapshot,
                CancellationToken.None
            );

            Assert.IsFalse(File.Exists(Path.Combine(snapshot, "Data/theme.xml")));
            Assert.IsTrue(File.Exists(ThemePath(project)));
            Assert.AreEqual(
                "red",
                ThemeField(
                    ContentPackEditorStorage.OpenFolder(contentRoot, snapshot),
                    "FactionPrimaryColorHex"
                ).Value
            );
        }

        [Test]
        public void Save_ApplicationRulesOverride_ReopensWithResolvedDefaults()
        {
            ContentPackEditorProject project = CreateApplicationRulesProject();
            project.SetField(RulesField(project), "9");
            ContentPackEditorStorage.Save(project);

            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );

            Assert.AreEqual("9", RulesField(reopened).Value);
            Assert.IsFalse(RulesField(reopened).IsInherited);
        }

        [Test]
        public async Task WriteSnapshotAsync_ResetLastApplicationRulesOverride_OmitsTheManifestLinkAsync()
        {
            ContentPackEditorProject project = CreateApplicationRulesProject();
            project.SetField(RulesField(project), "9");
            ContentPackEditorStorage.Save(project);
            project = ContentPackEditorStorage.OpenFolder(contentRoot, project.PackRootPath);
            project.ResetFieldToInherited(RulesField(project));
            string snapshot = Path.Combine(contentRoot, "RulesSnapshot");
            Directory.CreateDirectory(snapshot);

            await ContentPackEditorExporter.WriteSnapshotAsync(
                project,
                snapshot,
                CancellationToken.None
            );

            ContentPackEditorProject exported = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                snapshot
            );
            Assert.IsTrue(string.IsNullOrWhiteSpace(exported.Definition.GameConfigPath));
            Assert.AreEqual("5", RulesField(exported).Value);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual("9", RulesField(project).Value);
            Assert.AreEqual("Shared/Data/game-config.xml", project.Definition.GameConfigPath);
        }

        [Test]
        public void Save_ResetLastApplicationRulesOverride_RemovesTheManifestLink()
        {
            ContentPackEditorProject project = CreateApplicationRulesProject();
            project.SetField(RulesField(project), "9");
            ContentPackEditorStorage.Save(project);
            project.ResetFieldToInherited(RulesField(project));

            ContentPackEditorStorage.Save(project);

            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            Assert.IsTrue(string.IsNullOrWhiteSpace(reopened.Definition.GameConfigPath));
            Assert.AreEqual("5", RulesField(reopened).Value);
        }

        [Test]
        public void OpenFolder_LowestRulesLayerInheritsApplicationDefaults_ResolvesTheLayer()
        {
            CreateApplicationRulesProject();
            WriteFixtureFile(
                "Data/rules.xml",
                "<GameConfig Inherit='true'><Movement><DistanceDivisor>7</DistanceDivisor></Movement></GameConfig>"
            );
            string manifest = Path.Combine(contentRoot, "Packs/BasePack/pack.xml");
            ContentPackDefinition definition =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(manifest);
            definition.GameConfigPath = "Data/rules.xml";
            ContentDefinitionSerializer.Serialize(manifest, definition);
            ContentPackEditorProject derived = ContentPackEditorStorage.Create(
                contentRoot,
                "base-pack",
                "second-pack",
                "Second pack",
                "1.0.0"
            );
            Assert.AreEqual("7", RulesField(derived).Value);
        }

        [Test]
        public void Save_ChangedApplicationRules_RejectsTheStaleRulesOverride()
        {
            ContentPackEditorProject project = CreateApplicationRulesProject();
            project.SetField(RulesField(project), "9");
            ContentPackEditorStorage.Save(project);
            project = ContentPackEditorStorage.OpenFolder(contentRoot, project.PackRootPath);
            project.SetField(RulesField(project), "11");
            File.WriteAllText(
                Path.Combine(contentRoot, "Application/Rules/game.xml"),
                "<GameConfig/>"
            );
            Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project));
        }

        [Test]
        [Category("RequiresMedia")]
        public Task Save_ResetLegacySparseRules_PreservesUnrelatedResolvedSettingsAsync() =>
            VerifyLegacyRuleResetAsync(false);

        [Test]
        [Category("RequiresMedia")]
        public Task WriteSnapshotAsync_ResetLegacySparseRules_PreservesUnrelatedResolvedSettingsAsync() =>
            VerifyLegacyRuleResetAsync(true);

        [Test]
        [Category("RequiresMedia")]
        public void ResetFieldToInherited_LegacySparseRules_PreservesApplicationDefaultsWhenBasePackDiffers()
        {
            ContentPackEditorProject project = CreateLegacyRulesProject(false, 21);
            GameConfig before = ContentPackLoader.LoadGameConfig(
                contentRoot,
                project.PackRootPath,
                project.Definition.GameConfigPath
            );

            project.ResetFieldToInherited(RulesField(project));
            ContentPackEditorStorage.Save(project);

            GameConfig after = ContentPackLoader.LoadGameConfig(
                contentRoot,
                project.PackRootPath,
                project.Definition.GameConfigPath
            );
            Assert.AreEqual(before.Research.BaseResearchPoints, after.Research.BaseResearchPoints);
            Assert.AreNotEqual(21, after.Research.BaseResearchPoints);
        }

        [Test]
        [Category("RequiresMedia")]
        public void OpenFolder_LegacySparseRules_ShowsTheInheritedMissionCurve()
        {
            using ContentPackEditorProject project = CreateLegacyRulesProject();

            ContentEditorNumericGrid curve = SabotageCurve(project);

            CollectionAssert.AreEqual(new[] { "Success" }, curve.Columns);
            Assert.That(curve.GetCell(0, 0).Value, Is.EqualTo("1"));
            Assert.That(curve.GetCell(0, 0).IsInherited, Is.True);
            Assert.That(project.IsDirty, Is.False);
        }

        [Test]
        [Category("RequiresMedia")]
        public void Save_LegacySabotageOdds_KeepDeathStarFallbackThroughUnrelatedEdits()
        {
            using ContentPackEditorProject original = CreateLegacyRulesProject();
            string path = Path.Combine(original.PackRootPath, original.Definition.GameConfigPath);
            File.WriteAllText(
                path,
                "<GameConfig><ProbabilityTables><Mission><Sabotage>"
                    + "<Entry><Key>0</Key><Value>73</Value></Entry>"
                    + "</Sabotage></Mission></ProbabilityTables></GameConfig>"
            );
            using ContentPackEditorProject project = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                original.PackRootPath
            );
            ContentEditorNumericGrid curve = SabotageCurve(
                project,
                MissionTypeIDs.DeathStarSabotage
            );
            Assert.AreEqual("73", curve.GetCell(0, 0).Value);
            project.SetField(RulesField(project), "11");
            ContentPackEditorStorage.Save(project);

            Assert.IsEmpty(XElement.Load(path).Descendants(MissionTypeIDs.DeathStarSabotage));
            GameConfig config = ContentPackLoader.LoadGameConfig(
                contentRoot,
                project.PackRootPath,
                project.Definition.GameConfigPath
            );
            var tables = config.ProbabilityTables.Mission;
            Assert.AreEqual(73, tables.Sabotage[0]);
            CollectionAssert.AreEquivalent(
                tables.Sabotage,
                tables.GetSuccessTable(MissionTypeIDs.DeathStarSabotage)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        [Category("RequiresMedia")]
        public void Save_EmptyInheritedDeathStarCurve_PreservesDefaultChanceAcrossOtherEdits(
            bool clearInEditor
        )
        {
            using ContentPackEditorProject original = CreateLegacyRulesProject();
            string path = Path.Combine(original.PackRootPath, original.Definition.GameConfigPath);
            File.WriteAllText(
                path,
                "<GameConfig Inherit='true'><ProbabilityTables><Mission>"
                    + "<DefaultSuccessProbability>17</DefaultSuccessProbability>"
                    + (clearInEditor ? "" : "<DeathStarSabotage/>")
                    + "</Mission></ProbabilityTables></GameConfig>"
            );
            using ContentPackEditorProject project = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                original.PackRootPath
            );
            if (clearInEditor)
            {
                string id = MissionTypeIDs.DeathStarSabotage;
                foreach (int score in SabotageCurve(project, id).Scores)
                    project.ClearFields(new[] { SabotageCurve(project, id).GetCell(score, 0) });
            }
            project.SetField(RulesField(project), "11");
            ContentPackEditorStorage.Save(project);

            GameConfig config = ContentPackLoader.LoadGameConfig(
                contentRoot,
                project.PackRootPath,
                project.Definition.GameConfigPath
            );
            var tables = config.ProbabilityTables.Mission;
            Assert.IsEmpty(tables.DeathStarSabotage);
            Assert.AreEqual(17, tables.GetSuccessProbability(MissionTypeIDs.DeathStarSabotage, 0));
            Assert.AreEqual(1, tables.Sabotage[0]);

            var updated = ReloadWithNewSabotageScore(project);
            Assert.AreEqual(73, updated.GetSuccessProbability(MissionTypeIDs.Sabotage, 40));
            Assert.IsEmpty(updated.DeathStarSabotage);
            Assert.AreEqual(
                17,
                updated.GetSuccessProbability(MissionTypeIDs.DeathStarSabotage, 40)
            );
        }

        [TestCase(MissionTypeIDs.Sabotage)]
        [TestCase(MissionTypeIDs.DeathStarSabotage)]
        [Category("RequiresMedia")]
        public void Save_MultipleLegacyTables_KeepsReplacementOddsAfterMovementEdit(
            string missionID
        )
        {
            using ContentPackEditorProject original = CreateLegacyRulesProject();
            string path = Path.Combine(original.PackRootPath, original.Definition.GameConfigPath);
            File.WriteAllText(
                path,
                "<GameConfig><ProbabilityTables><Mission>"
                    + $"<{missionID}><Entry><Key>0</Key><Value>37</Value></Entry></{missionID}>"
                    + "<Diplomacy><Entry><Key>0</Key><Value>50</Value></Entry></Diplomacy>"
                    + "</Mission></ProbabilityTables></GameConfig>"
            );
            using ContentPackEditorProject project = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                original.PackRootPath
            );
            project.SetField(RulesField(project), "11");
            ContentPackEditorStorage.Save(project);

            Assert.IsNull(XElement.Load(path).Attribute("Inherit"));
            var tables = ReloadWithNewSabotageScore(project);
            Assert.AreEqual(37, tables.GetSuccessProbability(MissionTypeIDs.DeathStarSabotage, 40));
            Assert.AreEqual(50, tables.GetSuccessProbability(MissionTypeIDs.Diplomacy, 40));
        }

        [TestCase(true)]
        [TestCase(false)]
        [Category("RequiresMedia")]
        public void Save_OneSabotageScore_InheritsOtherScoresAndKeepsDedicatedTable(bool empty)
        {
            string entries = empty ? "" : "<Entry><Key>0</Key><Value>37</Value></Entry>";
            using ContentPackEditorProject original = CreateLegacyRulesProject();
            string path = Path.Combine(original.PackRootPath, original.Definition.GameConfigPath);
            File.WriteAllText(
                path,
                "<GameConfig><ProbabilityTables><Mission>"
                    + "<DefaultSuccessProbability>17</DefaultSuccessProbability>"
                    + $"<DeathStarSabotage>{entries}</DeathStarSabotage>"
                    + "</Mission></ProbabilityTables></GameConfig>"
            );
            using (
                ContentPackEditorProject project = ContentPackEditorStorage.OpenFolder(
                    contentRoot,
                    original.PackRootPath
                )
            )
            {
                project.SetField(SabotageCurve(project).GetCell(0, 0), "7");
                ContentPackEditorStorage.Save(project);
            }
            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                original.PackRootPath
            );
            reopened.SetField(RulesField(reopened), "11");
            ContentPackEditorStorage.Save(reopened);

            Assert.AreEqual(
                1,
                XElement
                    .Load(path)
                    .Descendants(MissionTypeIDs.Sabotage)
                    .Single()
                    .Elements("Entry")
                    .Count()
            );
            var tables = ReloadWithNewSabotageScore(reopened);
            Assert.AreEqual(7, tables.Sabotage[0]);
            Assert.AreEqual(83, tables.Sabotage[20]);
            Assert.AreEqual(73, tables.Sabotage[40]);
            Assert.AreEqual(
                empty ? 17 : 37,
                tables.GetSuccessProbability(MissionTypeIDs.DeathStarSabotage, 40)
            );
        }

        [TestCase(false, false, 37)]
        [TestCase(true, false, 91)]
        [TestCase(true, true, 91)]
        [Category("RequiresMedia")]
        public void Save_UnrelatedEdit_PreservesDeathStarCurveInheritance(
            bool inherit,
            bool removeIndividualScores,
            int expected
        )
        {
            using ContentPackEditorProject original = CreateLegacyRulesProject();
            string path = Path.Combine(original.PackRootPath, original.Definition.GameConfigPath);
            string entries = removeIndividualScores
                ? "<Entry Remove='true'><Key>0</Key></Entry><Entry Remove='true'><Key>20</Key></Entry>"
                : "<Entry><Key>0</Key><Value>37</Value></Entry>";
            File.WriteAllText(
                path,
                (inherit ? "<GameConfig Inherit='true'>" : "<GameConfig>")
                    + "<ProbabilityTables><Mission><DeathStarSabotage>"
                    + entries
                    + "</DeathStarSabotage></Mission></ProbabilityTables></GameConfig>"
            );
            using ContentPackEditorProject project = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                original.PackRootPath
            );
            project.SetField(RulesField(project), "11");
            ContentPackEditorStorage.Save(project);

            string defaults = Path.Combine(contentRoot, "Application/Rules/game.xml");
            XElement updated = XElement.Parse(File.ReadAllText(defaults));
            updated
                .Descendants(MissionTypeIDs.DeathStarSabotage)
                .Single()
                .Add(XElement.Parse("<Entry><Key>77</Key><Value>91</Value></Entry>"));
            File.WriteAllText(defaults, updated.ToString());

            GameConfig config = ContentPackLoader.LoadGameConfig(
                contentRoot,
                project.PackRootPath,
                project.Definition.GameConfigPath
            );
            Assert.AreEqual(
                expected,
                config.ProbabilityTables.Mission.GetSuccessProbability(
                    MissionTypeIDs.DeathStarSabotage,
                    77
                )
            );
        }

        [TestCase(MissionTypeIDs.Sabotage, MissionTypeIDs.DeathStarSabotage)]
        [TestCase(MissionTypeIDs.DeathStarSabotage, MissionTypeIDs.Sabotage)]
        [Category("RequiresMedia")]
        public void Save_EditedInheritedMissionCurve_ChangesOnlyTheSelectedPoint(
            string missionID,
            string otherID
        )
        {
            using ContentPackEditorProject project = CreateLegacyRulesProject();
            ContentEditorNumericGrid curve = SabotageCurve(project, missionID);
            project.SetField(curve.GetCell(0, 0), "7");

            ContentPackEditorStorage.Save(project);

            string path = Path.Combine(project.PackRootPath, project.Definition.GameConfigPath);
            Assert.AreEqual(
                1,
                XElement.Load(path).Descendants(missionID).Single().Elements("Entry").Count()
            );
            GameConfig config = ContentPackLoader.LoadGameConfig(
                contentRoot,
                project.PackRootPath,
                project.Definition.GameConfigPath
            );
            var tables = config.ProbabilityTables.Mission;
            Assert.That(tables.GetSuccessTable(missionID)[0], Is.EqualTo(7));
            Assert.That(tables.GetSuccessTable(missionID)[20], Is.EqualTo(20));
            Assert.That(tables.GetSuccessTable(otherID)[0], Is.EqualTo(1));
        }

        [Test]
        [Category("RequiresMedia")]
        public void Save_EditingLegacySparseRules_KeepsUneditedDefaultsUnauthored()
        {
            ContentPackEditorProject project = CreateLegacyRulesProject();
            project.SetField(RulesField(project), "11");
            ContentPackEditorStorage.Save(project);
            XElement saved = XElement.Load(
                Path.Combine(project.PackRootPath, "Shared/Data/game-config.xml")
            );
            Assert.IsNull(saved.Attribute("Inherit"));
            Assert.IsNull(saved.Element("DifficultyModifiers"));
            Assert.AreEqual(2, saved.Elements().Count());
        }

        [Test]
        [Category("RequiresMedia")]
        public void ResetFieldToInherited_LegacySparseRules_UndoRestoresTheOriginalAuthoredText()
        {
            ContentPackEditorProject project = CreateLegacyRulesProject();
            string authored = RulesField(project).Document.Text;
            project.ResetFieldToInherited(RulesField(project));
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(authored, RulesField(project).Document.Text);
            Assert.IsTrue(project.Redo());
            Assert.IsNotNull(
                XElement.Parse(RulesField(project).Document.Text).Element("DifficultyModifiers")
            );
        }

        /// <summary>
        /// Changes an inherited score and adds a new one before reloading the child pack.
        /// </summary>
        /// <param name="project">The saved child pack.</param>
        /// <returns>The mission odds after the base pack update.</returns>
        private GameConfig.MissionProbabilityTablesConfig ReloadWithNewSabotageScore(
            ContentPackEditorProject project
        )
        {
            string basePath = Path.Combine(
                contentRoot,
                "Packs/BasePack/Shared/Data/game-config.xml"
            );
            XElement rules = XElement.Load(basePath);
            XElement parent = rules.Element("ProbabilityTables").Element("Mission");
            foreach (
                string id in new[] { MissionTypeIDs.Sabotage, MissionTypeIDs.DeathStarSabotage }
            )
                parent
                    .Element(id)
                    .Add(XElement.Parse("<Entry><Key>40</Key><Value>73</Value></Entry>"));
            parent
                .Element(MissionTypeIDs.Sabotage)
                .Elements("Entry")
                .Single(entry => (int)entry.Element("Key") == 20)
                .SetElementValue("Value", 83);
            rules.Save(basePath);

            ContentFileResolver resolver = ContentPackLoader.CreateFolderResolver(
                contentRoot,
                project.PackRootPath,
                project.Definition
            );
            ContentPack reloaded = ContentPackLoader.LoadPack(
                resolver,
                project.Definition,
                project.Definition.DefaultScenarioID
            );
            return reloaded.GameData.GameConfig.ProbabilityTables.Mission;
        }

        /// <summary>
        /// Opens the same probability grid the sabotage rules tab uses.
        /// </summary>
        /// <param name="project">The working pack with its loaded rules.</param>
        /// <param name="missionID">The sabotage mission to edit.</param>
        /// <returns>The editable sabotage success curve.</returns>
        private static ContentEditorNumericGrid SabotageCurve(
            ContentPackEditorProject project,
            string missionID = MissionTypeIDs.Sabotage
        )
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("missions/" + missionID);
            return new ContentEditorNumericGrid(
                page.Fields.Where(field => field.Record.Kind == "GameConfig").ToArray(),
                page.MissionID
            );
        }

        /// <summary>
        /// Verifies that resetting a legacy rule preserves resolved settings through persistence.
        /// </summary>
        /// <param name="snapshot">Whether to verify a snapshot export.</param>
        /// <returns>The completed save or snapshot verification.</returns>
        private async Task VerifyLegacyRuleResetAsync(bool snapshot)
        {
            ContentPackEditorProject project = CreateLegacyRulesProject();
            ContentFileResolver resolver = ContentPackLoader.CreateFolderResolver(
                contentRoot,
                project.PackRootPath,
                project.Definition
            );
            string defaults = ContentXmlOverrides.Load(resolver, "Application/Rules/game.xml");
            XElement expected = XElement.Parse(
                ContentXmlOverrides.Load(resolver, "Pack/Shared/Data/game-config.xml", defaults)
            );
            string inherited = ContentXmlOverrides.Load(
                ContentPackLoader.CreatePackResolver(contentRoot, "base-pack"),
                "Pack/Shared/Data/game-config.xml",
                defaults
            );
            expected
                .Element("Movement")
                .SetElementValue(
                    "DistanceDivisor",
                    XElement.Parse(inherited).Element("Movement").Element("DistanceDivisor").Value
                );

            project.ResetFieldToInherited(RulesField(project));
            string destination = project.PackRootPath;
            if (snapshot)
            {
                destination = Path.Combine(contentRoot, "LegacySnapshot");
                Directory.CreateDirectory(destination);
                await ContentPackEditorExporter.WriteSnapshotAsync(
                    project,
                    destination,
                    CancellationToken.None
                );
            }
            else
                ContentPackEditorStorage.Save(project);

            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                destination
            );
            resolver = ContentPackLoader.CreateFolderResolver(
                contentRoot,
                destination,
                reopened.Definition
            );
            XElement actual = XElement.Parse(
                ContentXmlOverrides.Load(resolver, "Pack/Shared/Data/game-config.xml", defaults)
            );
            ContentPack loaded = ContentPackLoader.LoadPack(
                resolver,
                reopened.Definition,
                reopened.Definition.DefaultScenarioID
            );
            Assert.IsTrue(
                XNode.DeepEquals(ComparableRules(expected), ComparableRules(actual)),
                "Reset must change only the selected rule."
            );
            Assert.AreEqual(3, loaded.GameData.GameConfig.Research.BaseResearchPoints);
        }

        /// <summary>
        /// Compares dictionary entries by key while preserving ordered values and ignoring XML comments.
        /// </summary>
        /// <param name="rules">The resolved rules to compare.</param>
        /// <returns>An independent rules tree with canonical dictionary entry order.</returns>
        private static XElement ComparableRules(XElement rules)
        {
            XElement result = new XElement(rules);
            result.DescendantNodes().OfType<XComment>().Remove();
            foreach (XElement parent in result.DescendantsAndSelf().Reverse().ToArray())
                if (
                    parent.HasElements
                    && parent
                        .Elements()
                        .All(child => child.Name == "Entry" && child.Element("Key") != null)
                )
                    parent.ReplaceNodes(
                        parent
                            .Elements()
                            .OrderBy(
                                child =>
                                    child.Element("Key").ToString(SaveOptions.DisableFormatting),
                                System.StringComparer.Ordinal
                            )
                            .Select(child => new XElement(child))
                            .ToArray()
                    );
            return result;
        }

        /// <summary>
        /// Opens a legacy sparse local rules file over independently configured application and pack defaults.
        /// </summary>
        /// <param name="localResearch">Whether the local file explicitly changes research.</param>
        /// <param name="baseResearch">An optional inherited pack value distinct from the application default.</param>
        /// <returns>The isolated authored project.</returns>
        private ContentPackEditorProject CreateLegacyRulesProject(
            bool localResearch = true,
            int? baseResearch = null
        )
        {
            ContentPackEditorProject project = CreateLoadableProject();
            if (baseResearch.HasValue)
            {
                string path = Path.Combine(
                    contentRoot,
                    "Packs/BasePack/Shared/Data/game-config.xml"
                );
                XElement xml = XElement.Load(path);
                xml.Element("Research").SetElementValue("BaseResearchPoints", baseResearch.Value);
                xml.Save(path);
            }
            string manifest = Path.Combine(project.PackRootPath, "pack.xml");
            ContentPackDefinition definition =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(manifest);
            definition.GameConfigPath = "Shared/Data/game-config.xml";
            ContentDefinitionSerializer.Serialize(manifest, definition);
            string target = Path.Combine(project.PackRootPath, definition.GameConfigPath);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(
                target,
                "<GameConfig><Movement><DistanceDivisor>9</DistanceDivisor></Movement>"
                    + (
                        localResearch
                            ? "<Research><BaseResearchPoints>3</BaseResearchPoints></Research>"
                            : string.Empty
                    )
                    + "</GameConfig>"
            );
            return ContentPackEditorStorage.OpenFolder(contentRoot, project.PackRootPath);
        }

        /// <summary>
        /// Creates editable rules whose only inherited source is the application document.
        /// </summary>
        /// <returns>The temporary derived project.</returns>
        private ContentPackEditorProject CreateApplicationRulesProject()
        {
            string path = Path.Combine(contentRoot, "Application/Rules/game.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(
                path,
                "<GameConfig><Movement><DistanceDivisor>5</DistanceDivisor></Movement></GameConfig>"
            );
            return CreateWorkingProject();
        }

        /// <summary>
        /// Gets the editable distance divisor from the public catalog contract.
        /// </summary>
        /// <param name="project">The project owning the rules.</param>
        /// <returns>The distance-divisor setting.</returns>
        private static ContentPackEditorField RulesField(ContentPackEditorProject project) =>
            project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Rules")
                .Records.Single()
                .GetFields()
                .Single(field => field.MemberName == "DistanceDivisor");

        /// <summary>
        /// Opens an inherited theme with two independently editable settings.
        /// </summary>
        /// <returns>The isolated derived project.</returns>
        private ContentPackEditorProject CreateThemeProject()
        {
            WriteFixtureFile("Data/theme.xml", ThemeXml(true));
            UpdateBasePackDefinition(pack => pack.ThemePaths.Add("Data/theme.xml"));
            return CreateWorkingProject();
        }

        /// <summary>
        /// Creates the base theme with a selectable inherited Boolean.
        /// </summary>
        /// <param name="upper">The inherited layout value.</param>
        /// <returns>The base fixture XML.</returns>
        private static string ThemeXml(bool upper) =>
            "<FactionThemes><FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID><FactionPrimaryColorHex>red</FactionPrimaryColorHex><UseUpperButtonLayout>"
            + upper.ToString().ToLowerInvariant()
            + "</UseUpperButtonLayout></FactionTheme></FactionThemes>";

        /// <summary>
        /// Finds one field through the editable public project contract.
        /// </summary>
        /// <param name="project">The project owning the theme.</param>
        /// <param name="name">The serialized setting name.</param>
        /// <returns>The editable field.</returns>
        private static ContentPackEditorField ThemeField(
            ContentPackEditorProject project,
            string name
        ) =>
            project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/Data/theme.xml")
                .Records.Single()
                .GetField(name);

        /// <summary>
        /// Gets the local theme override destination.
        /// </summary>
        /// <param name="project">The project owning the override.</param>
        /// <returns>The theme file path.</returns>
        private static string ThemePath(ContentPackEditorProject project) =>
            Path.Combine(project.PackRootPath, "Data/theme.xml");
    }
}
