using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentPackEditorProjectTests : ContentPackEditorTestBase
    {
        private static readonly string[] _officerStatusMembers =
        {
            "InjuredImagePath",
            "CapturedOverlayImagePath",
            "InTransitImagePath",
            "InTransitSmallImagePath",
        };

        [Test]
        public void GetRequiredPacks_DerivedPack_OnlyIncludesParents()
        {
            using var project = CreateLoadableProject();
            var required = project.GetRequiredPacks().Single();

            Assert.That(required.ID, Is.EqualTo(project.BasePackID));
            Assert.That(required.Version, Is.EqualTo("1.0.0"));
        }

        [Test]
        public void GetRequiredPacks_AddOn_IncludesTargetAndInheritedReleases()
        {
            using var pack = CreateLoadableProject();
            using var mod = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                pack.ID,
                Path.Combine(contentRoot, "source"),
                "example-mod",
                "Example mod",
                "2.0.0",
                asMod: true
            );

            var requirements = mod.GetRequiredPacks().Select(item => (item.ID, item.Version));
            CollectionAssert.AreEqual(
                new[] { (pack.ID, pack.Version), (pack.BasePackID, "1.0.0") },
                requirements
            );
        }

        [Test]
        public void GetRequiredPacks_UniversalMod_ExcludesPreviewPack()
        {
            using var pack = CreateLoadableProject();
            using var mod = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                pack.BasePackID,
                Path.Combine(contentRoot, "source"),
                "example-mod",
                "Example mod",
                "2.0.0",
                asMod: true,
                clientOnly: true,
                allPacks: true
            );

            Assert.That(mod.GetRequiredPacks(), Is.Empty);
        }

        [Test]
        public void SetReleaseVersion_InvalidVersion_LeavesProjectUnchanged()
        {
            using var project = CreateLoadableProject();
            string original = project.Version;

            Assert.Throws<ArgumentException>(() => project.SetReleaseVersion("1.2"));

            Assert.That(project.Version, Is.EqualTo(original));
        }

        [Test]
        public void SetReleaseVersion_ModChange_UndoesWithoutEditingBasePack()
        {
            using var basis = CreateLoadableProject();
            using var mod = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                basis.BasePackID,
                Path.Combine(contentRoot, "source"),
                "example-mod",
                "Example mod",
                "1.0.0",
                asMod: true
            );
            string original = mod.Definition.Version;

            mod.SetReleaseVersion("2.0.0");

            Assert.That(mod.Version, Is.EqualTo("2.0.0"));
            Assert.That(mod.Definition.Version, Is.EqualTo(original));
            Assert.That(mod.Undo(), Is.True);
            Assert.That(mod.Version, Is.EqualTo("1.0.0"));
        }

        [TestCase(true, "0")]
        [TestCase(true, "-10")]
        [TestCase(false, "0")]
        [TestCase(false, "25")]
        public void SetTraitModifierType_ChangedOperation_PreservesValueAndSupportsUndo(
            bool percentage,
            string value
        )
        {
            string previous = percentage ? "Amount" : "Percent";
            string selected = percentage ? "Percent" : "Amount";
            WriteFixtureFile(
                "Data/units.xml",
                "<OfficerTraits><Trait ID=\"test\"><Modifiers><Modifier Stat=\"Combat\" "
                    + previous
                    + "=\""
                    + value
                    + "\"/></Modifiers></Trait></OfficerTraits>"
            );
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord trait = project
                .GetCatalogs()
                .Single(catalog => catalog.CanAddTrait)
                .Records.Single();
            XElement modifier = trait.Element.Element("Modifiers").Element("Modifier");

            project.SetTraitModifierType(trait, modifier, percentage);

            Assert.AreEqual(value, (string)modifier.Attribute(selected));
            Assert.IsNull(modifier.Attribute(previous));
            Assert.IsTrue(project.Undo());
            trait = project.GetCatalogs().Single(catalog => catalog.CanAddTrait).Records.Single();
            modifier = trait.Element.Element("Modifiers").Element("Modifier");
            Assert.AreEqual(value, (string)modifier.Attribute(previous));
            Assert.IsNull(modifier.Attribute(selected));
        }

        [Test]
        public void SetField_TravelModifierChangedToSkill_RemovesGroupScopeAndSupportsUndo()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<OfficerTraits><Trait ID=\"test\"><Modifiers>"
                    + "<Modifier Stat=\"PersonnelTravelTime\" Percent=\"-50\" Scope=\"Group\"/>"
                    + "</Modifiers></Trait></OfficerTraits>"
            );
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord trait = project
                .GetCatalogs()
                .Single(catalog => catalog.CanAddTrait)
                .Records.Single();
            XElement modifier = trait.Element.Element("Modifiers").Element("Modifier");
            ContentPackEditorField stat = trait
                .GetFields(modifier)
                .Single(field => field.MemberName == "Stat");

            project.SetField(stat, "Combat");

            Assert.AreEqual("Combat", (string)modifier.Attribute("Stat"));
            Assert.IsNull(modifier.Attribute("Scope"));
            Assert.IsTrue(project.Undo());
            trait = project.GetCatalogs().Single(catalog => catalog.CanAddTrait).Records.Single();
            modifier = trait.Element.Element("Modifiers").Element("Modifier");
            Assert.AreEqual("PersonnelTravelTime", (string)modifier.Attribute("Stat"));
            Assert.AreEqual("Group", (string)modifier.Attribute("Scope"));
        }

        [TestCase("10", "25", 2)]
        [TestCase("0", "25", 1)]
        [TestCase("10", "0", 1)]
        [TestCase("0", "0", 1)]
        public void GetCatalogs_CombinedTraitModifier_PreservesEffectsWithoutEditingDocument(
            string amount,
            string percent,
            int count
        )
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<OfficerTraits><Trait ID=\"test\"><Modifiers><Modifier Stat=\"Combat\" Amount=\""
                    + amount
                    + "\" Percent=\""
                    + percent
                    + "\"/></Modifiers></Trait></OfficerTraits>"
            );
            using ContentPackEditorProject project = CreateWorkingProject();

            ContentPackEditorRecord trait = project
                .GetCatalogs()
                .Single(catalog => catalog.CanAddTrait)
                .Records.Single();

            XElement[] modifiers = trait.Element.Element("Modifiers").Elements().ToArray();
            Assert.AreEqual(count, modifiers.Length);
            Assert.IsTrue(
                modifiers.All(modifier =>
                    (modifier.Attribute("Amount") != null)
                    != (modifier.Attribute("Percent") != null)
                )
            );
            Assert.AreEqual(
                int.Parse(amount, CultureInfo.InvariantCulture),
                modifiers.Sum(modifier => (int?)modifier.Attribute("Amount") ?? 0)
            );
            Assert.AreEqual(
                int.Parse(percent, CultureInfo.InvariantCulture),
                modifiers.Sum(modifier => (int?)modifier.Attribute("Percent") ?? 0)
            );
            Assert.AreEqual(
                1,
                XElement
                    .Parse(trait.Catalog.Document.Text)
                    .Element("Trait")
                    .Element("Modifiers")
                    .Elements()
                    .Count()
            );
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void SetXml_ShipEquipment_ReopensWithUniquePartsAndEditedOrder()
        {
            WriteFixtureFile(
                "Data/capital-ships.xml",
                "<CapitalShips><CapitalShip><TypeID>SHIP</TypeID><Components>"
                    + "<Hyperdrive ComponentID='first'><Rating>50</Rating></Hyperdrive>"
                    + "<Hyperdrive ComponentID='second'><Rating>100</Rating></Hyperdrive>"
                    + "<SublightEngine ComponentID='engine'><Health>10</Health></SublightEngine>"
                    + "<StarfighterBay ComponentID='bay'>"
                    + "<LaunchPaths><FlightPath><Waypoint X='0' Y='0' Z='1'/></FlightPath></LaunchPaths>"
                    + "<RecoveryPaths><FlightPath><Waypoint X='0' Y='0' Z='2'/></FlightPath></RecoveryPaths>"
                    + "</StarfighterBay></Components></CapitalShip></CapitalShips>"
            );
            UpdateBaseFactionDefinition(faction =>
                faction.CapitalShipsPath = "Data/capital-ships.xml"
            );
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == "SHIP");
            XElement edited = new(ship.Element);
            XElement components = edited.Element("Components");
            XElement first = components.Elements("Hyperdrive").First();
            first.Remove();
            components.Element("Hyperdrive").AddAfterSelf(first);
            components.Add(
                new XElement(components.Element("SublightEngine")),
                new XElement("SublightEngine", new XElement("Health", 30))
            );
            edited
                .Descendants("RecoveryPaths")
                .Single()
                .Element("FlightPath")
                .Element("Waypoint")
                .SetAttributeValue("Z", 7);

            project.SetXml(ContentEditorXmlScope.Create(ship, null).Single(), edited.ToString());
            ContentPackEditorStorage.Save(project);
            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            XElement saved = reopened
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == "SHIP")
                .Element;
            CapitalShip loaded = SerializationHelper.Deserialize<CapitalShip>(saved.ToString());

            Assert.AreEqual(100, loaded.GetOperationalHyperdrive());
            Assert.AreEqual(1f, loaded.StarfighterBay.LaunchPaths.Single().Waypoints[0].Z);
            Assert.AreEqual(7f, loaded.StarfighterBay.RecoveryPaths.Single().Waypoints[0].Z);
            XElement[] engines = saved.Element("Components").Elements("SublightEngine").ToArray();
            Assert.That(
                engines.Select(engine => (int)engine.Element("Health")),
                Is.EqualTo(new[] { 10, 10, 30 })
            );
            string[] ids = engines
                .Select(engine => (string)engine.Attribute("ComponentID"))
                .ToArray();
            Assert.That(ids[0], Is.EqualTo("engine"));
            Assert.IsTrue(ids.All(id => !string.IsNullOrWhiteSpace(id)));
            Assert.That(ids, Is.Unique);
        }

        [Test]
        public void SetDocumentText_IndependentMountAdditions_ComposeWithUpdatedBaseShip()
        {
            const string path = "Data/capital-ships.xml";
            const string baseline =
                "<CapitalShips><CapitalShip><TypeID>SHIP</TypeID><Components>"
                + "<GravityWellGenerator/><DockingPort/>"
                + "<Hardpoints><Hardpoint ComponentID='base'><Health>7</Health></Hardpoint></Hardpoints>"
                + "</Components></CapitalShip></CapitalShips>";
            WriteFixtureFile(path, baseline);
            UpdateBaseFactionDefinition(faction => faction.CapitalShipsPath = path);
            XElement updatedBase = XElement.Parse(baseline);
            updatedBase.Descendants("Health").Single().SetValue(19);
            string effective = updatedBase.ToString();
            foreach (string modID in new[] { "first-mount", "second-mount" })
            {
                using ContentPackEditorProject project = ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    "base-pack",
                    Path.Combine(Directory.GetParent(contentRoot).FullName, modID),
                    modID,
                    modID,
                    "1.0.0",
                    asMod: true
                );
                ContentPackEditorDocument document = project.Documents.Single(doc =>
                    doc.Address == "Pack/" + path
                );
                XElement edited = XElement.Parse(document.Text);
                edited
                    .Descendants("Hardpoints")
                    .Single()
                    .Add(XElement.Parse("<Hardpoint><Health>11</Health></Hardpoint>"));
                project.SetDocumentText(document, edited.ToString());
                ContentPackEditorStorage.Save(project);

                string patch = File.ReadAllText(document.TargetPath);
                XElement mount = XElement.Parse(patch).Descendants("Hardpoint").Single();
                Assert.That(
                    (string)mount.Attribute("ComponentID"),
                    Is.EqualTo(modID + "-component-1")
                );
                Assert.That(XElement.Parse(patch).Descendants("GravityWellGenerator"), Is.Empty);
                Assert.That(XElement.Parse(patch).Descendants("DockingPort"), Is.Empty);
                effective = ContentXmlOverrides.Merge(effective, patch);
            }

            XElement merged = XElement.Parse(effective);
            Assert.That(
                merged
                    .Descendants("Hardpoint")
                    .Select(mount => (string)mount.Attribute("ComponentID")),
                Is.EqualTo(new[] { "base", "first-mount-component-1", "second-mount-component-1" })
            );
            Assert.That(
                merged.Descendants("Health").Select(health => (int)health),
                Is.EqualTo(new[] { 19, 11, 11 })
            );
        }

        [Test]
        public void SetXml_AuthoredShipCatalog_AssignsNewIDWithoutCopyingInheritedEquipment()
        {
            const string path = "Data/capital-ships.xml";
            const string inheritedId = "ship-equipment-component-1";
            WriteFixtureFile(
                path,
                "<CapitalShips><CapitalShip><TypeID>SHIP</TypeID><Components><Hardpoints>"
                    + $"<Hardpoint ComponentID='{inheritedId}'><Health>19</Health></Hardpoint>"
                    + "</Hardpoints></Components></CapitalShip></CapitalShips>"
            );
            UpdateBaseFactionDefinition(faction => faction.CapitalShipsPath = path);
            using ContentPackEditorProject project = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(Directory.GetParent(contentRoot).FullName, "ship-equipment"),
                "ship-equipment",
                "Ship equipment",
                "1.0.0",
                asMod: true
            );
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.Document.Address == "Pack/" + path);
            ContentEditorXmlScope scope = new(
                catalog.DocumentRecord,
                XElement.Parse(catalog.Document.AuthoredText),
                "Capital ships",
                isAuthoredDocument: true
            );

            const string overlayStart =
                "<CapitalShips Inherit='true'><CapitalShip><TypeID>SHIP</TypeID><Components><Hardpoints>";
            const string overlayEnd = "</Hardpoints></Components></CapitalShip></CapitalShips>";
            foreach (string directive in new[] { "Move", "Remove" })
                Assert.Throws<InvalidDataException>(() =>
                    project.SetXml(
                        scope,
                        overlayStart + $"<Hardpoint {directive}='true'/>" + overlayEnd
                    )
                );

            ContentPackEditorRecord edited = project.SetXml(
                scope,
                overlayStart + "<Hardpoint><Health>11</Health></Hardpoint>" + overlayEnd
            );
            ContentPackEditorStorage.Save(project);

            XElement authored = XElement.Load(catalog.Document.TargetPath);
            Assert.That((bool)authored.Attribute("Inherit"), Is.True);
            XElement authoredMount = authored.Descendants("Hardpoint").Single();
            Assert.That(
                (string)authoredMount.Attribute("ComponentID"),
                Is.EqualTo("ship-equipment-component-2")
            );
            Assert.That((int)authoredMount.Element("Health"), Is.EqualTo(11));
            Assert.That(
                edited
                    .Element.Descendants("Hardpoint")
                    .Select(mount => (int)mount.Element("Health")),
                Is.EqualTo(new[] { 19, 11 })
            );
        }

        [Test]
        public void SetField_StarfighterRole_KeepsFormationOrderAcrossHistory()
        {
            WriteFixtureFile(
                "Data/starfighters.xml",
                "<Starfighters><Starfighter><TypeID>FIGHTER</TypeID><Role>Bomber</Role>"
                    + "<FormationOrder>2</FormationOrder></Starfighter></Starfighters>"
            );
            UpdateBaseFactionDefinition(faction =>
                faction.StarfightersPath = "Data/starfighters.xml"
            );
            using ContentPackEditorProject project = CreateWorkingProject();

            project.SetField(GetStarfighterRecord(project).GetField("Role"), "Interceptor");

            Assert.AreEqual("Interceptor", GetStarfighterRecord(project).GetField("Role").Value);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual("Bomber", GetStarfighterRecord(project).GetField("Role").Value);
            Assert.IsTrue(project.Redo());
            Assert.AreEqual("Interceptor", GetStarfighterRecord(project).GetField("Role").Value);
            Assert.AreEqual("2", GetStarfighterRecord(project).GetField("FormationOrder").Value);
        }

        [Test]
        public void ResetFieldToInherited_ClearedCanonicalRole_RestoresDefaultAcrossHistory()
        {
            WriteFixtureFile(
                "Data/starfighters.xml",
                "<Starfighters><Starfighter><TypeID>FIGHTER</TypeID><Role>Bomber</Role>"
                    + "<FormationOrder>2</FormationOrder></Starfighter></Starfighters>"
            );
            UpdateBaseFactionDefinition(faction =>
                faction.StarfightersPath = "Data/starfighters.xml"
            );
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord starfighter = GetStarfighterRecord(project);
            XElement authored = new(starfighter.Element);
            authored.SetElementValue("Role", string.Empty);
            project.SetDocumentText(
                starfighter.Catalog.Document,
                new XElement("Starfighters", authored).ToString()
            );
            ContentPackEditorStorage.Save(project);
            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            ContentPackEditorField field = GetStarfighterRecord(reopened).GetField("Role");
            Assert.AreEqual(string.Empty, field.Value);
            Assert.IsFalse(field.IsInherited);
            Assert.IsTrue(field.CanResetToDefault);

            reopened.ResetFieldToInherited(field);

            field = GetStarfighterRecord(reopened).GetField("Role");
            Assert.AreEqual("Bomber", field.Value);
            Assert.IsTrue(field.IsInherited);
            Assert.IsFalse(field.CanResetToDefault);
            Assert.IsTrue(reopened.Undo());
            field = GetStarfighterRecord(reopened).GetField("Role");
            Assert.AreEqual(string.Empty, field.Value);
            Assert.IsFalse(field.IsInherited);
            Assert.IsTrue(field.CanResetToDefault);
            Assert.IsTrue(reopened.Redo());
            field = GetStarfighterRecord(reopened).GetField("Role");
            Assert.AreEqual("Bomber", field.Value);
            Assert.IsTrue(field.IsInherited);
            Assert.AreEqual("2", GetStarfighterRecord(reopened).GetField("FormationOrder").Value);
        }

        [TestCase(
            "NeutralTrackPaths",
            "<StrategyMusic><NeutralTrackPaths><string>Pack/Audio/first</string></NeutralTrackPaths></StrategyMusic>"
        )]
        [TestCase(
            "Paths",
            "<SpaceCombat><SoundEffects><Cue Name=\"TargetLocked\"><Paths><Path>Pack/Audio/first</Path></Paths></Cue></SoundEffects></SpaceCombat>"
        )]
        public void RemoveAudioClip_LastRequiredEntry_KeepsTheClip(string member, string theme)
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + theme
                    + "</FactionTheme></FactionThemes>"
            );
            using var project = CreateWorkingProject();
            var field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == nameof(FactionTheme))
                .GetFields()
                .Single(item => item.MemberName == member);
            var clip = new ContentEditorAudioCatalog(project).GetFieldClips(field).Single();

            Assert.That(clip.CanRemove, Is.False);
            Assert.Throws<ArgumentException>(() => project.RemoveAudioClip(field, 0));
            CollectionAssert.AreEqual(new[] { "Pack/Audio/first" }, field.Values);
        }

        [Test]
        public void RemoveAudioClip_MultipleMissingFiles_RemovesOnlyTheSelectedEntryAndSupportsUndo()
        {
            using ContentPackEditorProject project = CreateAudioProject(
                "<VoiceSet><Order><Path>Pack/missing-one</Path><Path>Pack/missing-two</Path></Order></VoiceSet>"
            );
            ContentPackEditorField field = ContentEditorUnitAudio
                .GetFields(GetAudioOfficer(project))
                .Single(item => item.MemberName == "Order");

            project.RemoveAudioClip(field, 1);

            CollectionAssert.AreEqual(new[] { "Pack/missing-one" }, field.Values);
            Assert.IsTrue(project.Undo());
            CollectionAssert.AreEqual(
                new[] { "Pack/missing-one", "Pack/missing-two" },
                ContentEditorUnitAudio
                    .GetFields(GetAudioOfficer(project))
                    .Single(item => item.MemberName == "Order")
                    .Values
            );
        }

        [Test]
        public void RemoveAudioClip_DuplicateReferences_RemovesOnlyOneOccurrence()
        {
            using ContentPackEditorProject project = CreateAudioProject(
                "<VoiceSet><Order><Path>Pack/same</Path><Path>Pack/same</Path></Order></VoiceSet>"
            );
            ContentPackEditorField field = ContentEditorUnitAudio
                .GetFields(GetAudioOfficer(project))
                .Single(item => item.MemberName == "Order");

            project.RemoveAudioClip(field, 1);

            CollectionAssert.AreEqual(new[] { "Pack/same" }, field.Values);
        }

        [Test]
        public void RemoveAudioClip_LastInheritedClip_KeepsTheCategoryEmptyAfterSave()
        {
            using ContentPackEditorProject project = CreateAudioProject(
                "<VoiceSet><Order><Path>Pack/Audio/one.wav</Path></Order></VoiceSet>"
            );
            WriteFixtureFile("Audio/one.wav", "fixture");
            ContentPackEditorField field = ContentEditorUnitAudio
                .GetFields(GetAudioOfficer(project))
                .Single(item => item.MemberName == "Order");

            project.RemoveAudioClip(field, 0);
            ContentPackEditorStorage.Save(project);

            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            Assert.IsEmpty(
                ContentEditorUnitAudio
                    .GetFields(GetAudioOfficer(reopened))
                    .Single(item => item.MemberName == "Order")
                    .Values
            );
            Assert.IsTrue(File.Exists(Path.Combine(contentRoot, "Packs/BasePack/Audio/one.wav")));
        }

        [TestCase(-1)]
        [TestCase(2)]
        public void RemoveAudioClip_InvalidIndex_RejectsTheRemovalWithoutChangingTheList(int index)
        {
            using ContentPackEditorProject project = CreateAudioProject(
                "<VoiceSet><Order><Path>Pack/one</Path></Order></VoiceSet>"
            );
            ContentPackEditorField field = ContentEditorUnitAudio
                .GetFields(GetAudioOfficer(project))
                .Single(item => item.MemberName == "Order");

            Assert.Throws<ArgumentOutOfRangeException>(() => project.RemoveAudioClip(field, index));

            CollectionAssert.AreEqual(new[] { "Pack/one" }, field.Values);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void RemoveAudioClip_ScalarField_RejectsTheRemovalWithoutEditingIt()
        {
            using ContentPackEditorProject project = CreateAudioProject();
            ContentPackEditorField field = GetAudioOfficer(project).GetField("DisplayName");

            Assert.Throws<ArgumentException>(() => project.RemoveAudioClip(field, 0));

            Assert.AreEqual("Officer", field.Value);
            Assert.IsFalse(project.IsDirty);
        }

        [TestCaseSource(nameof(_officerStatusMembers))]
        public void ApplyOfficerStatusArtwork_DifferentIndividualImages_SharesSelectedImageAcrossOfficers(
            string member
        )
        {
            using ContentPackEditorProject project = CreateOfficerStatusProject();
            ContentPackEditorField source = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == "OFF1")
                .GetField(member);
            string[] before = Directory.GetFiles(
                project.PackRootPath,
                "*",
                SearchOption.AllDirectories
            );

            string[] untouched = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "Officer")
                .SelectMany(record =>
                    _officerStatusMembers
                        .Where(name => name != member)
                        .Select(name => record.GetField(name).Value)
                )
                .ToArray();

            int count = project.ApplyOfficerStatusArtwork(source);

            Assert.AreEqual(3, count);
            CollectionAssert.AreEqual(
                untouched,
                project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(record => record.Kind == "Officer")
                    .SelectMany(record =>
                        _officerStatusMembers
                            .Where(name => name != member)
                            .Select(name => record.GetField(name).Value)
                    )
            );
            Assert.That(
                project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(record => record.Kind == "Officer")
                    .All(record => record.GetField(member).Value == source.Value),
                Is.True
            );
            Assert.AreEqual(
                "Pack/Shared/Icons/old",
                project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Single(record => record.ID == "SHIP1")
                    .GetField("DamagedImagePath")
                    .Value
            );
            CollectionAssert.AreEquivalent(
                before,
                Directory.GetFiles(project.PackRootPath, "*", SearchOption.AllDirectories)
            );
        }

        [TestCaseSource(nameof(_officerStatusMembers))]
        public void ApplyOfficerStatusArtwork_Undo_RestoresAllPreviousAssignmentsInOneStep(
            string member
        )
        {
            using ContentPackEditorProject project = CreateOfficerStatusProject();
            ContentPackEditorField source = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == "OFF1")
                .GetField(member);
            project.ApplyOfficerStatusArtwork(source);

            Assert.IsTrue(project.Undo());

            CollectionAssert.AreEqual(
                new[]
                {
                    "Pack/Shared/Icons/new",
                    "Pack/Shared/Icons/old",
                    "Pack/Shared/Icons/other",
                },
                project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(record => record.Kind == "Officer")
                    .OrderBy(record => record.ID)
                    .Select(record => record.GetField(member).Value)
            );
        }

        [TestCaseSource(nameof(_officerStatusMembers))]
        public void ApplyOfficerStatusArtwork_Redo_ReappliesAllAssignmentsInOneStep(string member)
        {
            using ContentPackEditorProject project = CreateOfficerStatusProject();
            ContentPackEditorField source = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == "OFF1")
                .GetField(member);
            project.ApplyOfficerStatusArtwork(source);
            project.Undo();

            Assert.IsTrue(project.Redo());

            Assert.That(
                project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(record => record.Kind == "Officer")
                    .All(record => record.GetField(member).Value == "Pack/Shared/Icons/new"),
                Is.True
            );
        }

        [TestCaseSource(nameof(_officerStatusMembers))]
        public void ApplyOfficerStatusArtwork_RepeatedApplication_AddsNoDuplicateUndoStep(
            string member
        )
        {
            using ContentPackEditorProject project = CreateOfficerStatusProject();
            ContentPackEditorField source = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == "OFF1")
                .GetField(member);
            project.ApplyOfficerStatusArtwork(source);
            project.ApplyOfficerStatusArtwork(source);
            Assert.IsTrue(project.Undo());

            Assert.AreEqual(
                "Pack/Shared/Icons/old",
                project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Single(record => record.ID == "OFF2")
                    .GetField(member)
                    .Value
            );
        }

        [TestCaseSource(nameof(_officerStatusMembers))]
        public void ApplyOfficerStatusArtwork_MissingImage_LeavesOtherOfficersUnchanged(
            string member
        )
        {
            using ContentPackEditorProject project = CreateOfficerStatusProject();
            File.Delete(Path.Combine(contentRoot, "Packs/BasePack/Shared/Icons/new.png"));
            ContentPackEditorField source = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == "OFF1")
                .GetField(member);
            string before = string.Join("\n", project.Documents.Select(document => document.Text));

            Assert.Throws<ArgumentException>(() => project.ApplyOfficerStatusArtwork(source));

            Assert.AreEqual(
                before,
                string.Join("\n", project.Documents.Select(document => document.Text))
            );
        }

        [TestCaseSource(nameof(_officerStatusMembers))]
        public void ApplyOfficerStatusArtwork_SaveAndReopen_PreservesSharedAssignment(string member)
        {
            using ContentPackEditorProject project = CreateOfficerStatusProject();
            ContentPackEditorField source = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == "OFF1")
                .GetField(member);
            string address = "Pack/Factions/Fixture/Units/Officers/OFF1/injured";
            string image = Path.Combine(project.PackRootPath, address[5..] + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(image));
            File.WriteAllBytes(image, new byte[] { 1, 2, 3 });
            project.SetField(source, address);
            project.ApplyOfficerStatusArtwork(source);
            ContentPackEditorStorage.Save(project);
            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );

            Assert.That(
                reopened
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(record => record.Kind == "Officer")
                    .All(record => record.GetField(member).Value == address),
                Is.True
            );
            Assert.AreEqual(
                1,
                Directory
                    .GetFiles(project.PackRootPath, "*.png", SearchOption.AllDirectories)
                    .Length
            );
        }

        [TestCase("OFF1", "DisplayImagePath")]
        [TestCase("SHIP1", "DamagedImagePath")]
        public void ApplyOfficerStatusArtwork_UnsupportedImage_LeavesAssignmentsUnchanged(
            string id,
            string member
        )
        {
            using ContentPackEditorProject project = CreateOfficerStatusProject();
            ContentPackEditorField source = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == id)
                .GetField(member);
            string before = string.Join("\n", project.Documents.Select(document => document.Text));

            Assert.Throws<ArgumentException>(() => project.ApplyOfficerStatusArtwork(source));

            Assert.AreEqual(
                before,
                string.Join("\n", project.Documents.Select(document => document.Text))
            );
        }

        [Test]
        public void DiscardChanges_LaterAssetCannotBeRemoved_RollsBackEarlierRestoreAndAllowsRetry()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                Assert.Ignore(
                    "This test uses Unix directory permissions to inject a file-operation failure."
                );
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            string image = Path.Combine(project.PackRootPath, field.Value[5..] + ".png");
            ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 });
            string source = Path.Combine(Directory.GetParent(contentRoot).FullName, "import.png");
            File.WriteAllBytes(source, new byte[] { 3 });
            string imported = ContentPackEditorStorage.ImportAsset(project, source);
            string copy = Path.Combine(project.PackRootPath, imported[5..]);
            string directory = Path.GetDirectoryName(copy);
            Assert.AreEqual(0, SetDirectoryPermissions(directory, 320));
            try
            {
                string probe = Path.Combine(directory, "permission-probe");
                try
                {
                    File.WriteAllText(probe, "probe");
                    File.Delete(probe);
                    Assert.Ignore(
                        "The filesystem permits writes despite the directory permission change."
                    );
                }
                catch (UnauthorizedAccessException) { }
                Exception failure = Assert.Catch(project.DiscardChanges);
                Assert.That(
                    failure,
                    Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>()
                );
                CollectionAssert.AreEqual(new byte[] { 2 }, File.ReadAllBytes(image));
                Assert.IsTrue(File.Exists(copy));
                Assert.IsTrue(project.IsDirty);
            }
            finally
            {
                Assert.AreEqual(0, SetDirectoryPermissions(directory, 448));
            }

            project.DiscardChanges();

            CollectionAssert.AreEqual(new byte[] { 1 }, File.ReadAllBytes(image));
            Assert.IsFalse(File.Exists(copy));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void IsDirty_ArtworkUndoAcrossSave_TracksTheSavedBytes()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 });
            Assert.IsTrue(project.IsDirty);

            ContentPackEditorStorage.Save(project);

            Assert.IsFalse(project.IsDirty);
            Assert.IsTrue(project.Undo());
            Assert.IsTrue(project.IsDirty);
            Assert.IsTrue(project.Redo());
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void DiscardChanges_ArtworkAndSettings_RestoresTheMostRecentSave()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 2 },
                layerRecipe: "saved"
            );
            ContentPackEditorStorage.Save(project);
            ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 3 },
                layerRecipe: "unsaved"
            );
            project.SetField(field.Record.GetField("DisplayName"), "Unsaved name");

            project.DiscardChanges();

            Assert.IsFalse(project.IsDirty);
            Assert.IsFalse(project.CanUndo);
            Assert.AreEqual("Fighter", GetArtworkField(project).Record.Name);
            string image = Path.Combine(project.PackRootPath, field.Value[5..] + ".png");
            CollectionAssert.AreEqual(new byte[] { 2 }, File.ReadAllBytes(image));
            Assert.AreEqual("saved", File.ReadAllText(image + ".layers.json"));
            project.Dispose();
            CollectionAssert.AreEqual(new byte[] { 2 }, File.ReadAllBytes(image));
        }

        [Test]
        public void DiscardChanges_UnsavedNewArtwork_RemovesItsFileAndAssignment()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateArtworkProject();
            string address = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 2 }
            );
            project.SetField(field, address);

            project.DiscardChanges();

            Assert.IsFalse(File.Exists(Path.Combine(project.PackRootPath, address[5..] + ".png")));
            Assert.IsEmpty(GetArtworkField(project).Value);
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase(".png")]
        [TestCase(".wav")]
        public void DiscardChanges_UnsavedMediaImport_RemovesOnlyTheImportedCopy(string extension)
        {
            (ContentPackEditorProject project, ContentPackEditorField _) =
                CreateSavedArtworkProject();
            string source = Path.Combine(
                Directory.GetParent(contentRoot).FullName,
                "incoming" + extension
            );
            File.WriteAllBytes(source, new byte[] { 2 });
            string address = ContentPackEditorStorage.ImportAsset(project, source);
            Assert.IsTrue(project.IsDirty);

            project.DiscardChanges();

            Assert.IsFalse(File.Exists(Path.Combine(project.PackRootPath, address[5..])));
            Assert.IsTrue(File.Exists(source));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Dispose_UnsavedArtworkReplacement_RestoresSavedArtworkBeforeCleanup()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            string image = Path.Combine(project.PackRootPath, field.Value[5..] + ".png");
            ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 });

            project.Dispose();

            CollectionAssert.AreEqual(new byte[] { 1 }, File.ReadAllBytes(image));
            Assert.IsEmpty(
                Directory.GetDirectories(
                    Path.Combine(project.PackRootPath, ".rebellion2-editor", "History")
                )
            );
        }

        [Test]
        public void DiscardChanges_ExternallyChangedAsset_PreservesEveryCurrentFileAndRecoveryCopy()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            string image = Path.Combine(project.PackRootPath, field.Value[5..] + ".png");
            ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 });
            string otherAddress = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field.Record.GetField("SmallDisplayImagePath"),
                new byte[] { 3 }
            );
            string otherImage = Path.Combine(project.PackRootPath, otherAddress[5..] + ".png");
            File.WriteAllBytes(otherImage, new byte[] { 9 });
            string history = Path.Combine(project.PackRootPath, ".rebellion2-editor", "History");
            string[] snapshots = Directory.GetFiles(history, "*", SearchOption.AllDirectories);

            Assert.Throws<IOException>(project.DiscardChanges);

            CollectionAssert.AreEqual(new byte[] { 2 }, File.ReadAllBytes(image));
            CollectionAssert.AreEqual(new byte[] { 9 }, File.ReadAllBytes(otherImage));
            CollectionAssert.AreEquivalent(
                snapshots,
                Directory.GetFiles(history, "*", SearchOption.AllDirectories)
            );
            Assert.IsTrue(project.IsDirty);
            project.Dispose();
            CollectionAssert.AreEqual(new byte[] { 2 }, File.ReadAllBytes(image));
            CollectionAssert.AreEqual(new byte[] { 9 }, File.ReadAllBytes(otherImage));
            CollectionAssert.AreEquivalent(
                snapshots,
                Directory.GetFiles(history, "*", SearchOption.AllDirectories)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DiscardChanges_ConfirmedDiskConflict_LeavesExternalFilesOnDisk(
            bool mediaChanged
        )
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            using (project)
            {
                string image = Path.Combine(project.PackRootPath, field.Value[5..] + ".png");
                ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 });
                string documentPath = field.Document.TargetPath;
                string savedXml = File.ReadAllText(documentPath);
                string externalXml = savedXml + "\n<!-- External edit -->";
                if (mediaChanged)
                    File.WriteAllBytes(image, new byte[] { 9 });
                else
                    File.WriteAllText(documentPath, externalXml);

                ContentPackEditorFileConflict conflict =
                    ContentPackEditorFileConflict.FromException(
                        Assert.Throws<IOException>(project.DiscardChanges)
                    );
                Assert.That(conflict, Is.Not.Null);
                Assert.That(
                    conflict.FilePath,
                    Is.EqualTo(mediaChanged ? Path.GetFullPath(image) : documentPath)
                );

                project.DiscardChanges(keepArtworkOnDisk: true);
                Assert.That(project.IsDirty, Is.False);
                Assert.That(
                    File.ReadAllText(documentPath),
                    Is.EqualTo(mediaChanged ? savedXml : externalXml)
                );
                CollectionAssert.AreEqual(
                    new byte[] { mediaChanged ? (byte)9 : (byte)2 },
                    File.ReadAllBytes(image)
                );
            }
        }

        [Test]
        public void DiscardChanges_UndoAfterSave_RestoresSavedBytesRatherThanUndoneBytes()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            string image = Path.Combine(project.PackRootPath, field.Value[5..] + ".png");
            ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 });
            ContentPackEditorStorage.Save(project);
            Assert.IsTrue(project.Undo());
            CollectionAssert.AreEqual(new byte[] { 1 }, File.ReadAllBytes(image));

            project.DiscardChanges();

            CollectionAssert.AreEqual(new byte[] { 2 }, File.ReadAllBytes(image));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Save_ExternallyChangedArtwork_RejectsSettingsAndAllowsRetryAfterConflictResolution()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            string image = Path.Combine(project.PackRootPath, field.Value[5..] + ".png");
            string savedText = File.ReadAllText(field.Document.TargetPath);
            ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 });
            project.SetField(field.Record.GetField("DisplayName"), "Unsaved name");
            File.WriteAllBytes(image, new byte[] { 9 });

            Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project));

            Assert.AreEqual(savedText, File.ReadAllText(field.Document.TargetPath));
            Assert.IsTrue(project.IsDirty);
            File.WriteAllBytes(image, new byte[] { 2 });
            project.DiscardChanges();
            Assert.IsFalse(project.IsDirty);
            CollectionAssert.AreEqual(new byte[] { 1 }, File.ReadAllBytes(image));
        }

        [Test]
        public void DiscardChanges_FailedSave_RestoresThePreviousSuccessfulArtworkSave()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 });
            field.Document.SetText("<invalid");
            Assert.Throws<XmlException>(() => ContentPackEditorStorage.Save(project));

            project.DiscardChanges();

            Assert.IsFalse(project.IsDirty);
            CollectionAssert.AreEqual(
                new byte[] { 1 },
                File.ReadAllBytes(Path.Combine(project.PackRootPath, field.Value[5..] + ".png"))
            );
        }

        [Test]
        public void Save_LaterDocumentWriteFails_RollsBackEarlierDocumentAndKeepsArtworkUnsaved()
        {
            WriteFixtureFile(
                "Data/zz-regiments.xml",
                "<Regiments><Regiment><TypeID>REG</TypeID><DisplayName>Saved regiment</DisplayName></Regiment></Regiments>"
            );
            UpdateBasePackDefinition(definition =>
                definition.EncyclopediaEntriesPath = "Data/zz-regiments.xml"
            );
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateSavedArtworkProject();
            string savedText = File.ReadAllText(field.Document.TargetPath);
            project.SetField(field.Record.GetField("DisplayName"), "Unsaved fighter");
            ContentPackEditorRecord regiment = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/Data/zz-regiments.xml")
                .Records.Single();
            project.SetField(regiment.GetField("DisplayName"), "Unsaved regiment");
            Directory.CreateDirectory(regiment.Catalog.Document.TargetPath);
            ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 });

            Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project));

            Assert.AreEqual(savedText, File.ReadAllText(field.Document.TargetPath));
            Assert.IsTrue(project.IsDirty);
            project.DiscardChanges();
            CollectionAssert.AreEqual(
                new byte[] { 1 },
                File.ReadAllBytes(Path.Combine(project.PackRootPath, field.Value[5..] + ".png"))
            );
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Dispose_ArtworkUndoHistory_RemovesOnlyOwnedSnapshots(bool undoBeforeClosing)
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateArtworkProject();
            string address;
            using (project.BeginEdit("First artwork"))
            {
                address = ContentPackEditorStorage.WriteGeneratedPng(
                    project,
                    field,
                    new byte[] { 1 },
                    layerRecipe: "first"
                );
                project.SetField(field, address);
            }
            ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 2 },
                layerRecipe: "second"
            );
            if (undoBeforeClosing)
                Assert.IsTrue(project.Undo());
            ContentPackEditorStorage.Save(project);
            string image = Path.Combine(project.PackRootPath, address[5..] + ".png");
            string history = Path.Combine(project.PackRootPath, ".rebellion2-editor", "History");
            string session = Directory.GetDirectories(history).Single();
            string legacy = Path.Combine(history, "previous-version-file");
            string source = Path.Combine(
                project.PackRootPath,
                "Assets",
                "ArtworkSources",
                "keep.png"
            );
            string backup = Path.Combine(
                project.PackRootPath,
                ".rebellion2-editor",
                "Backups",
                "keep.xml"
            );
            Directory.CreateDirectory(Path.GetDirectoryName(source));
            Directory.CreateDirectory(Path.GetDirectoryName(backup));
            File.WriteAllText(legacy, "unowned history");
            File.WriteAllBytes(source, new byte[] { 3 });
            File.WriteAllText(backup, "backup");
            string document = field.Document.Text;
            string recipe = File.ReadAllText(image + ".layers.json");

            project.Dispose();

            Assert.IsFalse(Directory.Exists(session));
            CollectionAssert.AreEqual(
                new byte[] { undoBeforeClosing ? (byte)1 : (byte)2 },
                File.ReadAllBytes(image)
            );
            Assert.AreEqual(recipe, File.ReadAllText(image + ".layers.json"));
            Assert.IsTrue(File.Exists(image + ".layers.hash"));
            Assert.AreEqual(document, field.Document.Text);
            Assert.IsTrue(File.Exists(source));
            Assert.IsTrue(File.Exists(backup));
            Assert.IsTrue(File.Exists(legacy));
            Assert.IsFalse(project.CanUndo);
            Assert.IsFalse(project.CanRedo);
            Assert.DoesNotThrow(project.Dispose);
        }

        [Test]
        public void Dispose_AnotherWorkspaceIsOpen_PreservesItsSnapshotsAndUndo()
        {
            (ContentPackEditorProject first, ContentPackEditorField field) = CreateArtworkProject();
            string address = ContentPackEditorStorage.WriteGeneratedPng(
                first,
                field,
                new byte[] { 1 }
            );
            first.SetField(field, address);
            ContentPackEditorStorage.Save(first);
            using ContentPackEditorProject second = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                first.PackRootPath
            );
            ContentPackEditorField secondField = second
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Starfighters")
                .Records.Single()
                .GetField("SmallDisplayImagePath");
            string secondAddress = ContentPackEditorStorage.WriteGeneratedPng(
                second,
                secondField,
                new byte[] { 2 }
            );
            string secondImage = Path.Combine(second.PackRootPath, secondAddress[5..] + ".png");
            string history = Path.Combine(first.PackRootPath, ".rebellion2-editor", "History");
            Assert.AreEqual(2, Directory.GetDirectories(history).Length);

            first.Dispose();

            Assert.AreEqual(1, Directory.GetDirectories(history).Length);
            Assert.IsTrue(second.CanUndo);
            Assert.IsTrue(second.Undo());
            Assert.IsFalse(File.Exists(secondImage));
            Assert.IsTrue(second.Redo());
            CollectionAssert.AreEqual(new byte[] { 2 }, File.ReadAllBytes(secondImage));
            second.Dispose();
            Assert.IsEmpty(Directory.GetDirectories(history));
        }

        [Test]
        public void Dispose_DocumentOnlyEdits_DoesNotCreateAnArtworkCache()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateArtworkProject();
            project.SetField(field.Record.GetField("DisplayName"), "Renamed fighter");

            project.Dispose();

            Assert.IsFalse(
                Directory.Exists(
                    Path.Combine(project.PackRootPath, ".rebellion2-editor", "History")
                )
            );
        }

        [Test]
        public void Dispose_ClosedProject_RejectsFurtherArtworkWrites()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateArtworkProject();
            string address = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 1 }
            );
            project.SetField(field, address);
            ContentPackEditorStorage.Save(project);
            project.Dispose();

            Assert.Throws<ObjectDisposedException>(() =>
                ContentPackEditorStorage.WriteGeneratedPng(project, field, new byte[] { 2 })
            );

            CollectionAssert.AreEqual(
                new byte[] { 1 },
                File.ReadAllBytes(Path.Combine(project.PackRootPath, address[5..] + ".png"))
            );
        }

        [TestCase("theme")]
        [TestCase("dictionary")]
        public void ResetFieldToInherited_OverlaySelector_RejectsResetWithoutChangingTheDocument(
            string kind
        )
        {
            string xml =
                kind == "theme"
                    ? "<FactionThemes><FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID><FactionPrimaryColorHex>red</FactionPrimaryColorHex></FactionTheme></FactionThemes>"
                    : "<Officers><Officer><TypeID>one</TypeID><Ratings><Entry><Key>Diplomacy</Key><Value>40</Value></Entry></Ratings></Officer></Officers>";
            WriteFixtureFile("Data/units.xml", xml);
            ContentPackEditorProject project = CreateWorkingProject();
            Directory.CreateDirectory(Path.Combine(project.PackRootPath, "Data"));
            File.WriteAllText(Path.Combine(project.PackRootPath, "Data/units.xml"), xml);
            project = ContentPackEditorStorage.OpenFolder(contentRoot, project.PackRootPath);
            ContentPackEditorRecord record = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/Data/units.xml")
                .Records.Single();
            XElement element = record
                .Element.Descendants(kind == "theme" ? "FactionInstanceID" : "Key")
                .Single();
            ContentPackEditorField selector = new ContentPackEditorField(
                record,
                element,
                "Selector"
            );
            string before = record.Catalog.Document.Text;

            Assert.IsFalse(selector.CanInherit);
            Assert.Throws<InvalidOperationException>(() => project.ResetFieldToInherited(selector));
            Assert.AreEqual(before, record.Catalog.Document.Text);
        }

        [Test]
        public void ResetFieldsToInherited_NewFinderOverrides_RequiresTheWholePlacement()
        {
            const string path = "Data/units.xml";
            const string theme =
                "<FactionThemes><FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID></FactionTheme></FactionThemes>";
            WriteFixtureFile(path, theme);
            WriteTestPng(Path.Combine(contentRoot, "Packs", "BasePack", "finder.png"), 32, 24);
            using ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument document = project.Documents.Single(item =>
                item.Address == "Pack/" + path
            );
            XElement edited = XElement.Parse(document.Text);
            edited
                .Element("FactionTheme")
                .Add(
                    XElement.Parse(
                        "<StrategyWindows><Finder>"
                            + "<SystemFinderBackgroundImagePath>Pack/finder</SystemFinderBackgroundImagePath>"
                            + "<Layout><SearchArea><X>35</X><Y>45</Y><Width>175</Width><Height>17</Height></SearchArea></Layout>"
                            + "</Finder></StrategyWindows>"
                    )
                );
            project.SetDocumentText(document, edited.ToString());
            ContentPackEditorStorage.Save(project);

            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            var fields = reopened
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == document.Address)
                .Records.Single()
                .GetFields();
            ContentPackEditorField background = fields.Single(field =>
                field.MemberName == nameof(FinderWindowTheme.SystemFinderBackgroundImagePath)
            );
            ContentPackEditorField[] bounds = fields
                .Where(field => field.Container?.Name == nameof(FinderWindowLayout.SearchArea))
                .ToArray();
            ContentPackEditorField width = bounds.Single(field =>
                field.MemberName == nameof(SourceRectLayout.Width)
            );
            string before = width.Document.Text;
            Assert.Throws<InvalidOperationException>(() => reopened.ResetFieldToInherited(width));
            Assert.Throws<InvalidOperationException>(() =>
                reopened.ResetFieldsToInherited(new[] { background, width })
            );
            Assert.That(width.Document.Text, Is.EqualTo(before));
            Assert.That(reopened.CanUndo, Is.False);

            reopened.ResetFieldsToInherited(bounds.Prepend(background).ToArray());
            ContentPackEditorStorage.Save(reopened);

            Assert.That(File.Exists(document.TargetPath), Is.False);
            Assert.That(
                XNode.DeepEquals(XElement.Parse(width.Document.Text), XElement.Parse(theme)),
                Is.True
            );
        }

        [Test]
        public void ResetFieldsToInherited_LayoutOnRemovedFinderButton_PreservesTheRemoval()
        {
            const string path = "Data/units.xml";
            WriteFixtureFile(
                path,
                "<FactionThemes><FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID>"
                    + "<StrategyWindows><Finder><SystemsButton><UpImagePath>Pack/tab</UpImagePath>"
                    + "</SystemsButton></Finder></StrategyWindows></FactionTheme></FactionThemes>"
            );
            using ContentPackEditorProject project = CreateWorkingProject();
            var document = project.Documents.Single(item => item.Address == "Pack/" + path);
            var theme = XElement.Parse(document.Text);
            XElement button = theme.Descendants("SystemsButton").Single();
            button.Remove();
            project.SetDocumentText(document, theme.ToString());
            button.ReplaceNodes(
                XElement.Parse(
                    "<SourceLayout><X>5</X><Y>2</Y><Width>42</Width><Height>31</Height></SourceLayout>"
                )
            );
            theme.Descendants("Finder").Single().Add(button);
            project.SetDocumentText(document, theme.ToString());
            var bounds = project
                .GetCatalogs()
                .Single(catalog => catalog.Document == document)
                .Records.Single()
                .GetFields()
                .Where(field => field.Container?.Name == "SourceLayout")
                .ToArray();

            Assert.That(bounds.Length, Is.EqualTo(4));
            project.ResetFieldsToInherited(bounds);
            Assert.That(XElement.Parse(document.Text).Descendants("SystemsButton"), Is.Empty);
            Assert.That(project.Undo(), Is.True);
            Assert.That(
                XElement
                    .Parse(document.Text)
                    .Descendants("SourceLayout")
                    .Single()
                    .Element("X")
                    ?.Value,
                Is.EqualTo("5")
            );
        }

        [Test]
        public void ResetFieldToInherited_BuildingCategory_RestoresProductionAndUndoesTogether()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<Buildings><Building><TypeID>MINE</TypeID><BuildingType>Mine</BuildingType><ProductionType>None</ProductionType></Building></Buildings>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord building = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Buildings")
                .Records.Single();
            project.SetField(building.GetField("BuildingType"), "Shipyard");

            project.ResetFieldToInherited(building.GetField("BuildingType"));

            building = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Buildings")
                .Records.Single();
            Assert.AreEqual("Mine", building.GetField("BuildingType").Value);
            Assert.AreEqual("None", building.GetField("ProductionType").Value);
            Assert.IsTrue(project.Undo());
            building = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Buildings")
                .Records.Single();
            Assert.AreEqual("Shipyard", building.GetField("BuildingType").Value);
            Assert.AreEqual("Ship", building.GetField("ProductionType").Value);
        }

        [Test]
        public void ResetFieldsToInherited_MultipleOverrides_RestoresAllInOneUndoableEdit()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<Officers><Officer><TypeID>OFFICER</TypeID><DisplayName>Inherited name</DisplayName><EncyclopediaDescription>Inherited description</EncyclopediaDescription></Officer></Officers>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records.Single();
            ContentPackEditorField name = officer.GetField("DisplayName");
            ContentPackEditorField description = officer.GetField("EncyclopediaDescription");
            project.SetField(name, "Authored name");
            project.SetField(description, "Authored description");

            project.ResetFieldsToInherited(new[] { name, description });

            officer = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records.Single();
            Assert.AreEqual("Inherited name", officer.GetField("DisplayName").Value);
            Assert.AreEqual(
                "Inherited description",
                officer.GetField("EncyclopediaDescription").Value
            );
            Assert.AreEqual("Reset section to defaults", project.UndoDescription);
            Assert.IsTrue(project.Undo());
            officer = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records.Single();
            Assert.AreEqual("Authored name", officer.GetField("DisplayName").Value);
            Assert.AreEqual(
                "Authored description",
                officer.GetField("EncyclopediaDescription").Value
            );
        }

        [TestCase("Production", "ScrapRefundDivisor", 0)]
        [TestCase("Production", "ScrapRefundDivisor", -1)]
        [TestCase("AI", "TickInterval", 0)]
        [TestCase("AI", "TickInterval", -1)]
        [TestCase("AI.Garrison", "ResourceFacilitiesPerGarrison", 0)]
        [TestCase("AI.Garrison", "ResourceFacilitiesPerGarrison", -1)]
        [TestCase("Combat.PlanetaryAssault", "PersonnelDivisor", 0)]
        [TestCase("Combat.PlanetaryAssault", "GeneralLeadershipDivisor", 0)]
        [TestCase("Combat.PlanetaryAssault", "GeneralLeadershipDivisor", -1)]
        [TestCase("Combat.PlanetaryAssault", "DefenseFireDivisor", 0)]
        [TestCase("Combat.PlanetaryAssault", "DefenseFireDivisor", -1)]
        [TestCase("Combat.Bombardment", "AttackerLeadershipDivisor", 0)]
        [TestCase("Combat.Bombardment", "AttackerLeadershipDivisor", -1)]
        [TestCase("Combat.Bombardment", "DefenderLeadershipDivisor", 0)]
        [TestCase("Combat.Bombardment", "DefenderLeadershipDivisor", -1)]
        [TestCase("Uprising", "MissionLeadershipDivisor", 0)]
        [TestCase("Uprising", "MissionLeadershipDivisor", -1)]
        [TestCase("Uprising", "DiceRange", 0)]
        [TestCase("Uprising", "DiceRange", -2)]
        [TestCase("Uprising", "DiceRange", int.MaxValue)]
        [TestCase("Research", "RefreshIntervalSpread", -2)]
        [TestCase("Research", "RefreshIntervalSpread", int.MaxValue)]
        [TestCase("Combat.Bombardment", "StrikeRollMinimum", -1)]
        [TestCase("Combat.Bombardment", "StrikeRollMaximum", -1)]
        [TestCase("Combat.Bombardment", "StrikeRollMaximum", int.MaxValue)]
        public void SetField_InvalidGameRule_PreservesWorkingDocument(
            string section,
            string member,
            int value
        )
        {
            var (project, catalog) = CreateGameRules(section, (member, 2));
            ContentPackEditorField field = catalog
                .Records[0]
                .GetFields()
                .Single(candidate => candidate.MemberName == member);
            string before = catalog.Document.Text;

            ArgumentException error = Assert.Throws<ArgumentException>(() =>
                project.SetField(field, value.ToString(CultureInfo.InvariantCulture))
            );

            Assert.AreEqual(before, catalog.Document.Text);
            Assert.IsFalse(project.IsDirty);
            Assert.IsFalse(project.CanUndo);
            StringAssert.Contains(field.Name, error.Message);
            StringAssert.Contains(catalog.Document.Address, error.Message);
        }

        [TestCase("Production", "ScrapRefundDivisor", 1)]
        [TestCase("AI", "TickInterval", 1)]
        [TestCase("AI.Garrison", "ResourceFacilitiesPerGarrison", 1)]
        [TestCase("Combat.PlanetaryAssault", "PersonnelDivisor", 1)]
        [TestCase("Combat.PlanetaryAssault", "GeneralLeadershipDivisor", 1)]
        [TestCase("Combat.PlanetaryAssault", "DefenseFireDivisor", 1)]
        [TestCase("Combat.Bombardment", "AttackerLeadershipDivisor", 1)]
        [TestCase("Combat.Bombardment", "DefenderLeadershipDivisor", 1)]
        [TestCase("Uprising", "MissionLeadershipDivisor", 1)]
        [TestCase("Uprising", "DiceRange", 1)]
        [TestCase("Research", "RefreshIntervalSpread", 0)]
        public void SetField_GameRuleBoundary_AcceptsValue(string section, string member, int value)
        {
            var (project, catalog) = CreateGameRules(section, (member, 2));
            ContentPackEditorField field = catalog
                .Records[0]
                .GetFields()
                .Single(candidate => candidate.MemberName == member);
            string proposed = value.ToString(CultureInfo.InvariantCulture);

            project.SetField(field, proposed);

            Assert.AreEqual(proposed, field.Value);
        }

        [TestCase("StrikeRollMinimum", 11)]
        [TestCase("StrikeRollMaximum", 0)]
        public void SetField_InvertedBombardmentRange_PreservesWorkingDocument(
            string member,
            int value
        )
        {
            var (project, catalog) = CreateGameRules(
                "Combat.Bombardment",
                ("StrikeRollMinimum", 1),
                ("StrikeRollMaximum", 10)
            );
            string before = catalog.Document.Text;

            Assert.Throws<ArgumentException>(() =>
                project.SetField(
                    catalog
                        .Records[0]
                        .GetFields()
                        .Single(candidate => candidate.MemberName == member),
                    value.ToString()
                )
            );

            Assert.AreEqual(before, catalog.Document.Text);
            Assert.IsFalse(project.IsDirty);
            Assert.IsFalse(project.CanUndo);
        }

        [TestCase("StrikeRollMinimum", 10)]
        [TestCase("StrikeRollMaximum", 1)]
        public void SetField_EqualBombardmentBounds_AcceptsValue(string member, int value)
        {
            var (project, catalog) = CreateGameRules(
                "Combat.Bombardment",
                ("StrikeRollMinimum", 1),
                ("StrikeRollMaximum", 10)
            );
            ContentPackEditorField field = catalog
                .Records[0]
                .GetFields()
                .Single(candidate => candidate.MemberName == member);

            project.SetField(field, value.ToString());

            Assert.AreEqual(value.ToString(), field.Value);
        }

        [TestCase(BuildingType.Mine, ManufacturingType.None)]
        [TestCase(BuildingType.Shipyard, ManufacturingType.Ship)]
        [TestCase(BuildingType.TrainingFacility, ManufacturingType.Troop)]
        [TestCase(BuildingType.ConstructionFacility, ManufacturingType.Building)]
        [Category("RequiresMedia")]
        public void SetField_BuildingType_SynchronizesProductionType(
            BuildingType buildingType,
            ManufacturingType productionType
        )
        {
            ContentPackEditorProject project = ContentEditorTestData.CreateProject(
                Path.Combine(contentRoot, "WorkingProject")
            );
            ContentPackEditorRecord building = project.AddUnit(
                project.GetCatalogs().Single(catalog => catalog.Name == "Buildings")
            );

            project.SetField(
                building.GetField(nameof(Building.BuildingType)),
                buildingType.ToString()
            );

            Assert.AreEqual(
                productionType.ToString(),
                building.GetField(nameof(Building.ProductionType)).Value
            );
        }

        [TestCase("Officers", "RecruitingFactionInstanceIDs", 0)]
        [TestCase("Officers", "RecruitingFactionInstanceIDs", 1)]
        [TestCase("Capital ships", "ManufacturingFactionInstanceIDs", 0)]
        [TestCase("Capital ships", "ManufacturingFactionInstanceIDs", 1)]
        [TestCase("Starfighters", "ManufacturingFactionInstanceIDs", 0)]
        [TestCase("Starfighters", "ManufacturingFactionInstanceIDs", 1)]
        [TestCase("Troops", "ManufacturingFactionInstanceIDs", 0)]
        [TestCase("Troops", "ManufacturingFactionInstanceIDs", 1)]
        [TestCase("Special forces", "ManufacturingFactionInstanceIDs", 0)]
        [TestCase("Special forces", "ManufacturingFactionInstanceIDs", 1)]
        [TestCase("Buildings", "ManufacturingFactionInstanceIDs", 0)]
        [TestCase("Buildings", "ManufacturingFactionInstanceIDs", 1)]
        [Category("RequiresMedia")]
        public void AddUnit_ExistingFaction_AssignsOnlyThatFactionAndSupportsUndo(
            string category,
            string member,
            int factionIndex
        )
        {
            ContentPackEditorProject project = ContentEditorTestData.CreateProject(
                Path.Combine(contentRoot, "WorkingProject")
            );
            string faction = project
                .GetFactionOptions()
                .Keys.OrderBy(id => id, StringComparer.Ordinal)
                .ElementAt(factionIndex);
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Name == category);
            int before = catalog.Records.Count;

            ContentPackEditorRecord created = project.AddUnit(catalog, faction);

            Assert.AreEqual(before + 1, catalog.Records.Count);
            CollectionAssert.AreEqual(new[] { faction }, created.GetField(member).Values);
            Assert.IsTrue(string.IsNullOrEmpty(created.Element.Element("OwnerInstanceID")?.Value));
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                before,
                project
                    .GetCatalogs()
                    .Single(item => item.Document == catalog.Document)
                    .Records.Count
            );
            Assert.IsTrue(project.Redo());
            CollectionAssert.AreEqual(
                new[] { faction },
                project
                    .GetCatalogs()
                    .Single(item => item.Document == catalog.Document)
                    .Records.Last()
                    .GetField(member)
                    .Values
            );
        }

        [Test]
        public void AddFaction_BlankDefinition_RegistersEmptyCatalogsWithoutWritingFiles()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            int before = project.Documents.Count;
            ContentPackEditorRecord faction = project.AddFaction();
            Assert.AreEqual(before + 9, project.Documents.Count);
            Assert.AreEqual("New faction", faction.Name);
            Assert.IsTrue(faction.GetFields().Any(field => field.Group == "Settings"));
            Assert.IsTrue(project.GetFactionOptions().ContainsKey(faction.ID));
            Assert.AreEqual(1, project.Definition.FactionPaths.Count);
            ContentPackEditorCatalog[] units = project
                .GetCatalogs()
                .Where(catalog => catalog.Faction == faction.Catalog.Faction && catalog.CanAddUnit)
                .ToArray();
            Assert.AreEqual(5, units.Length);
            Assert.IsTrue(units.All(catalog => catalog.Records.Count == 0));
            Assert.IsFalse(
                Directory.Exists(Path.GetDirectoryName(faction.Catalog.Document.TargetPath))
            );
            ContentPackEditorRecord officer = project.AddUnit(
                units.Single(catalog => catalog.Name == "Officers")
            );
            Assert.IsEmpty(officer.GetField("RecruitingFactionInstanceIDs").Values);
        }

        [Test]
        public void AddUnit_UnknownFaction_RejectsCreationWithoutChangingTheCatalog()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord faction = project.AddFaction();
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.Name == "Officers" && item.Faction == faction.Catalog.Faction);
            string before = catalog.Document.Text;

            Assert.Throws<ArgumentException>(() => project.AddUnit(catalog, "missing-faction"));

            Assert.IsEmpty(catalog.Records);
            Assert.AreEqual(before, catalog.Document.Text);
        }

        [Test]
        public void AddUnit_NewFactionCatalog_AssignsEligibilityInOneUndoableEdit()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord faction = project.AddFaction();
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.Name == "Officers" && item.Faction == faction.Catalog.Faction);

            ContentPackEditorRecord officer = project.AddUnit(catalog, faction.ID);

            CollectionAssert.AreEqual(
                new[] { faction.ID },
                officer.GetField("RecruitingFactionInstanceIDs").Values
            );
            Assert.IsTrue(project.Undo());
            Assert.IsEmpty(
                project.GetCatalogs().Single(item => item.Document == catalog.Document).Records
            );
            Assert.IsTrue(project.Redo());
            CollectionAssert.AreEqual(
                new[] { faction.ID },
                project
                    .GetCatalogs()
                    .Single(item => item.Document == catalog.Document)
                    .Records.Single()
                    .GetField("RecruitingFactionInstanceIDs")
                    .Values
            );
        }

        [Test]
        public void DuplicateRecord_Faction_RejectsAnUnregisteredClone()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord faction = project.AddFaction();
            string before = faction.Catalog.Document.Text;
            Assert.IsFalse(faction.Catalog.CanDuplicate);
            Assert.Throws<InvalidOperationException>(() => project.DuplicateRecord(faction));
            Assert.AreEqual(before, faction.Catalog.Document.Text);
            Assert.AreEqual(1, project.GetFactionOptions().Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RemoveRecord_Faction_RemovesLinkedDocumentsAndSupportsSaveUndoRedo(
            bool savedCreation
        )
        {
            ContentPackEditorProject project = CreateWorkingProject();
            string[] before = project.Documents.Select(document => document.Address).ToArray();
            ContentPackEditorRecord faction = project.AddFaction();
            string id = faction.ID;
            string[] createdPaths = project
                .Documents.Where(document => !before.Contains(document.Address))
                .Select(document => document.TargetPath)
                .ToArray();
            if (savedCreation)
                ContentPackEditorStorage.Save(project);
            project.RemoveRecord(faction);
            Assert.IsEmpty(project.Definition.FactionPaths);
            Assert.IsEmpty(project.GetFactionOptions());
            CollectionAssert.AreEquivalent(
                before,
                project.Documents.Select(document => document.Address)
            );
            Assert.IsTrue(createdPaths.All(path => File.Exists(path) == savedCreation));
            ContentPackEditorStorage.Save(project);
            Assert.IsTrue(createdPaths.All(path => !File.Exists(path)));
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            Assert.IsEmpty(reopened.GetFactionOptions());
            Assert.IsFalse(
                reopened
                    .GetCatalogs()
                    .Any(catalog =>
                        catalog.DocumentRecord.Element.Element("FactionDataPath") != null
                    )
            );
            Assert.IsTrue(project.Undo());
            Assert.IsTrue(project.GetFactionOptions().ContainsKey(id));
            ContentPackEditorStorage.Save(project);
            Assert.IsTrue(createdPaths.All(File.Exists));
            Assert.IsTrue(project.Redo());
            ContentPackEditorStorage.Save(project);
            Assert.IsTrue(createdPaths.All(path => !File.Exists(path)));
        }

        [Test]
        public void RemoveRecord_InheritedFaction_ReopeningKeepsItRemovedWithoutChangingBaseFiles()
        {
            var inherited = ContentEditorFactionFactory.Create("FACTION", "Factions/Example", null);
            foreach (var file in inherited)
                WriteFixtureFile(file.Key, file.Value.ToString());
            string manifestPath = Path.Combine(contentRoot, "Packs", "BasePack", "pack.xml");
            XDocument manifest = XDocument.Load(manifestPath);
            manifest.Root.Element("FactionPaths")?.Remove();
            manifest.Root.Add(
                new XElement("FactionPaths", new XElement("Path", "Factions/Example/faction.xml"))
            );
            manifest.Save(manifestPath);
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord faction = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "Faction"
                    && record.Element.Element("InstanceID")?.Value == "FACTION"
                );
            Assert.IsTrue(faction.Catalog.Document.IsInherited);
            project.RemoveRecord(faction);
            ContentPackEditorStorage.Save(project);
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            Assert.IsEmpty(reopened.GetFactionOptions());
            Assert.IsFalse(reopened.GetCatalogs().Any(catalog => catalog.Faction == "Example"));
            foreach (var file in inherited)
                Assert.AreEqual(
                    file.Value.ToString(),
                    File.ReadAllText(Path.Combine(contentRoot, "Packs", "BasePack", file.Key))
                );
        }

        [Test]
        public void RemoveRecord_FactionSharingACatalog_PreservesTheOtherFactionsDefinitions()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord first = project.AddFaction();
            ContentPackEditorRecord second = project.AddFaction();
            first = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "Faction"
                    && record.Element.Element("InstanceID")?.Value == first.ID
                );
            ContentPackEditorCatalog ships = project
                .GetCatalogs()
                .Single(catalog =>
                    catalog.Name == "Capital ships" && catalog.Faction == first.Catalog.Faction
                );
            ContentPackEditorRecord ship = project.AddUnit(ships, second.ID);
            ContentPackEditorRecord declaration = project
                .GetCatalogs()
                .Single(catalog =>
                    catalog.DocumentRecord.Element.Element("FactionDataPath") != null
                    && catalog.DocumentRecord.Element.Element("ID")?.Value == second.ID
                )
                .DocumentRecord;
            project.SetField(declaration.GetField("CapitalShipsPath"), ships.Document.Address[5..]);
            project.RemoveRecord(first);
            Assert.IsFalse(project.GetFactionOptions().ContainsKey(first.ID));
            Assert.IsTrue(project.GetFactionOptions().ContainsKey(second.ID));
            Assert.AreEqual(
                ship.ID,
                project
                    .GetCatalogs()
                    .Single(catalog => catalog.Document == ships.Document)
                    .Records.Single()
                    .ID
            );
            ContentPackEditorStorage.Save(project);
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            Assert.AreEqual(
                ship.ID,
                reopened
                    .GetCatalogs()
                    .Single(catalog => catalog.Document.Address == ships.Document.Address)
                    .Records.Single()
                    .ID
            );
        }

        [Test]
        public void RemoveRecord_RenamedFactionIdentity_RemovesTheDeclarationForItsDataFile()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord faction = project.AddFaction();
            project.SetField(faction.GetField("InstanceID"), "RENAMED_FACTION");
            project.RemoveRecord(faction);
            Assert.IsEmpty(project.Definition.FactionPaths);
            Assert.IsEmpty(project.GetFactionOptions());
            Assert.IsFalse(
                project
                    .GetCatalogs()
                    .Any(catalog =>
                        catalog.DocumentRecord.Element.Element("FactionDataPath") != null
                    )
            );
        }

        [Test]
        public void RemoveRecord_FactionWithAnAlreadyRemovedGameplayEntry_CleansUpItsDeclaration()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord faction = project.AddFaction();
            faction.Catalog.Remove(faction);
            ContentPackEditorRecord declaration = project
                .GetCatalogs()
                .Single(catalog =>
                    catalog.DocumentRecord.Element.Element("ID")?.Value == faction.ID
                    && catalog.DocumentRecord.Element.Element("FactionDataPath") != null
                )
                .DocumentRecord;
            project.RemoveRecord(declaration);
            Assert.IsEmpty(project.Definition.FactionPaths);
            Assert.IsFalse(
                project
                    .GetCatalogs()
                    .Any(catalog =>
                        catalog.DocumentRecord.Element.Element("FactionDataPath") != null
                    )
            );
        }

        [Test]
        public void RemoveRecord_MultipleFactionsInOneDataFile_PreservesTheRemainingEntry()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord faction = project.AddFaction();
            ContentPackEditorRecord retained = faction.Catalog.Duplicate(faction);
            string before = faction.Catalog.Document.Text;
            project.RemoveRecord(faction);
            Assert.IsFalse(project.GetFactionOptions().ContainsKey(faction.ID));
            Assert.IsTrue(project.GetFactionOptions().ContainsKey(retained.ID));
            Assert.AreEqual(1, project.Definition.FactionPaths.Count);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                before,
                project
                    .GetCatalogs()
                    .Single(catalog => catalog.Document == faction.Catalog.Document)
                    .Document.Text
            );
        }

        [Test]
        public void AddFaction_FirstInNewUniverse_BecomesDefaultPlayer()
        {
            using var project = ContentPackEditorStorage.Create(
                contentRoot,
                null,
                "draft",
                "Draft",
                "1.0.0"
            );
            string first = project.AddFaction().ID;
            Assert.That(
                (string)ReadScenario(project).Element("DefaultPlayerFactionID"),
                Is.EqualTo(first)
            );
        }

        [Test]
        public void AddFaction_ReopenedUniverse_OnlyFirstTwoJoinStartingRoster()
        {
            using var project = ContentPackEditorStorage.Create(
                contentRoot,
                null,
                "draft",
                "Draft",
                "1.0.0"
            );
            string first = project.AddFaction().ID;
            ContentPackEditorStorage.Save(project);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );
            string second = reopened.AddFaction().ID;
            reopened.AddFaction();
            Assert.That(
                ReadScenario(reopened).Descendants("FactionID").Select(id => id.Value),
                Is.EqualTo(new[] { first, second })
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SetField_StartingFactionRenamed_ReopeningKeepsPlayableIdentity(bool renameFirst)
        {
            using var project = ContentPackEditorStorage.Create(
                contentRoot,
                null,
                "draft",
                "Draft",
                "1.0.0"
            );
            var first = project.AddFaction();
            if (renameFirst)
                project.SetField(first.GetField("InstanceID"), "RENAMED");
            var second = project.AddFaction();
            if (!renameFirst)
                project.SetField(second.GetField("InstanceID"), "RENAMED");
            ContentPackEditorStorage.Save(project);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );
            var scenario = ReadScenario(reopened);
            var expected = new[] { first.ID, second.ID };
            Assert.That(
                scenario.Descendants("FactionID").Select(id => id.Value),
                Is.EqualTo(expected)
            );
            Assert.That(
                (string)scenario.Element("DefaultPlayerFactionID"),
                Is.EqualTo(expected[0])
            );
            Assert.That(
                reopened
                    .GetCatalogs()
                    .Where(item => item.DocumentRecord.Element.Element("FactionDataPath") != null)
                    .Select(item => item.DocumentRecord.ID),
                Is.EquivalentTo(expected)
            );
            Assert.That(
                reopened
                    .GetCatalogs()
                    .SelectMany(item => item.Records)
                    .Any(record =>
                        (string)record.Element.Element("FactionInstanceID") == "RENAMED"
                    ),
                Is.True
            );
        }

        [TestCase(1, 0)]
        [TestCase(2, 0)]
        [TestCase(2, 1)]
        public void RemoveRecord_StartingFactionReplaced_ReopeningPreservesStartingSlots(
            int count,
            int removed
        )
        {
            using var project = ContentPackEditorStorage.Create(
                contentRoot,
                null,
                "draft",
                "Draft",
                "1.0.0"
            );
            var ids = Enumerable.Range(0, count).Select(_ => project.AddFaction().ID).ToList();
            ContentPackEditorStorage.Save(project);
            var faction = project
                .GetCatalogs()
                .SelectMany(c => c.Records)
                .Single(record =>
                    record.Kind == "Faction"
                    && (string)record.Element.Element("InstanceID") == ids[removed]
                );
            project.RemoveRecord(faction);
            ids.RemoveAt(removed);
            Assert.That(
                ReadScenario(project).Descendants("FactionID").Select(id => id.Value),
                Is.EqualTo(ids)
            );
            ids.Add(project.AddFaction().ID);
            ContentPackEditorStorage.Save(project);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );
            var scenario = ReadScenario(reopened);
            Assert.That(scenario.Descendants("FactionID").Select(id => id.Value), Is.EqualTo(ids));
            Assert.That((string)scenario.Element("DefaultPlayerFactionID"), Is.EqualTo(ids[0]));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SetField_CustomStartingRoster_RenamesOnlyMatchingPlayerReferences(
            bool renameDefault
        )
        {
            using var project = ContentPackEditorStorage.Create(
                contentRoot,
                null,
                "draft",
                "Draft",
                "1.0.0"
            );
            string first = project.AddFaction().ID;
            string second = project.AddFaction().ID;
            var scenario = ReadScenario(project);
            scenario.SetElementValue("DefaultPlayerFactionID", second);
            scenario.Element("PlayableFactionIDs").ReplaceNodes(new XElement("FactionID", second));
            project.SetDocumentText(
                project.Documents.Single(item => item.Address == "Pack/scenario.xml"),
                scenario.ToString()
            );
            string oldID = renameDefault ? second : first;
            var record = project
                .GetCatalogs()
                .SelectMany(c => c.Records)
                .Single(r =>
                    r.Kind == "Faction" && (string)r.Element.Element("InstanceID") == oldID
                );
            project.SetField(record.GetField("InstanceID"), "RENAMED");
            ContentPackEditorStorage.Save(project);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );
            var saved = ReadScenario(reopened);
            string expected = renameDefault ? "RENAMED" : second;
            Assert.That(
                saved.Descendants("FactionID").Select(item => item.Value),
                Is.EqualTo(new[] { expected })
            );
            Assert.That((string)saved.Element("DefaultPlayerFactionID"), Is.EqualTo(expected));
            Assert.That(
                reopened
                    .GetCatalogs()
                    .Where(item => item.DocumentRecord.Element.Element("FactionDataPath") != null)
                    .Select(item => item.DocumentRecord.ID),
                Is.EquivalentTo(reopened.GetFactionOptions().Keys)
            );
        }

        [Test]
        public void RemoveRecord_CustomStartingRoster_PreservesAuthoredMembership()
        {
            using var project = ContentPackEditorStorage.Create(
                contentRoot,
                null,
                "draft",
                "Draft",
                "1.0.0"
            );
            string first = project.AddFaction().ID;
            string second = project.AddFaction().ID;
            project.AddFaction();
            var scenario = ReadScenario(project);
            scenario.SetElementValue("DefaultPlayerFactionID", second);
            scenario.Element("PlayableFactionIDs").ReplaceNodes(new XElement("FactionID", second));
            var document = project.Documents.Single(item => item.Address == "Pack/scenario.xml");
            project.SetDocumentText(document, scenario.ToString());
            var faction = project
                .GetCatalogs()
                .SelectMany(c => c.Records)
                .Single(record =>
                    record.Kind == "Faction"
                    && (string)record.Element.Element("InstanceID") == first
                );
            project.RemoveRecord(faction);
            Assert.That(XNode.DeepEquals(scenario, ReadScenario(project)), Is.True);
        }

        [Test]
        public void AddFaction_UndoFirstInNewUniverse_RestoresEmptyScenario()
        {
            using var project = ContentPackEditorStorage.Create(
                contentRoot,
                null,
                "draft",
                "Draft",
                "1.0.0"
            );
            var initial = ReadScenario(project);
            project.AddFaction();
            project.Undo();
            Assert.That(XNode.DeepEquals(initial, ReadScenario(project)), Is.True);
        }

        [Test]
        public void AddFaction_RepeatedCreation_UsesIndependentIdentitiesAndCatalogs()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord first = project.AddFaction();
            ContentPackEditorRecord second = project.AddFaction();
            Assert.AreNotEqual(first.ID, second.ID);
            Assert.AreNotEqual(first.Catalog.Document.Address, second.Catalog.Document.Address);
            Assert.AreEqual(2, project.GetFactionOptions().Count);
            Assert.AreEqual(2, project.Definition.FactionPaths.Distinct().Count());
        }

        [Test]
        public void AddFaction_IdentityUsedByPlanet_AllocatesAnUnusedIdentity()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<PlanetSectors><PlanetSector><TypeID>SECTOR</TypeID><Planets>"
                    + "<Planet><InstanceID>NEW_FACTION</InstanceID></Planet></Planets></PlanetSector></PlanetSectors>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord faction = project.AddFaction();
            Assert.AreNotEqual("NEW_FACTION", faction.ID);
            Assert.IsTrue(project.GetFactionOptions().ContainsKey(faction.ID));
        }

        [Test]
        public void AddFaction_UndoRedo_RestoresAllDocumentsAndManifestAsOneEdit()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            string[] before = project.Documents.Select(document => document.Text).ToArray();
            string id = project.AddFaction().ID;
            Assert.IsTrue(project.Undo());
            CollectionAssert.AreEqual(before, project.Documents.Select(document => document.Text));
            Assert.IsFalse(project.IsDirty);
            Assert.IsEmpty(project.Definition.FactionPaths);
            Assert.IsEmpty(project.GetFactionOptions());
            Assert.IsTrue(project.Redo());
            Assert.IsTrue(project.GetFactionOptions().ContainsKey(id));
            Assert.AreEqual(1, project.Definition.FactionPaths.Count);
        }

        [Test]
        public void AddFaction_UndoSavedCreation_RemovesOnlyItsFilesOnSaveAndCanBeRedone()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            string[] before = project.Documents.Select(document => document.Address).ToArray();
            string id = project.AddFaction().ID;
            string[] addedPaths = project
                .Documents.Where(document => !before.Contains(document.Address))
                .Select(document => document.TargetPath)
                .ToArray();
            ContentPackEditorStorage.Save(project);
            Assert.IsTrue(addedPaths.All(File.Exists));
            Assert.IsTrue(project.Undo());
            ContentPackEditorStorage.Save(project);
            Assert.IsTrue(addedPaths.All(path => !File.Exists(path)));
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            CollectionAssert.AreEquivalent(
                before,
                reopened.Documents.Select(document => document.Address)
            );
            Assert.IsEmpty(reopened.Definition.FactionPaths);
            Assert.IsTrue(project.Redo());
            ContentPackEditorStorage.Save(project);
            reopened = ContentPackEditorStorage.OpenFolder(contentRoot, project.PackRootPath);
            Assert.IsTrue(reopened.GetFactionOptions().ContainsKey(id));
            Assert.AreEqual(
                "<Units />",
                File.ReadAllText(
                    Path.Combine(contentRoot, "Packs", "BasePack", "Data", "units.xml")
                )
            );
        }

        [Test]
        public async Task AddFaction_UndoSavedCreation_SnapshotExcludesRemovedFilesAsync()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            string[] before = project.Documents.Select(document => document.Address).ToArray();
            project.AddFaction();
            ContentPackEditorStorage.Save(project);
            project.Undo();
            string snapshot = Path.Combine(Directory.GetParent(contentRoot).FullName, "Snapshot");
            Directory.CreateDirectory(snapshot);
            await ContentPackEditorExporter.WriteSnapshotAsync(
                project,
                snapshot,
                CancellationToken.None
            );
            Assert.IsFalse(
                Directory
                    .EnumerateFiles(snapshot, "*.xml", SearchOption.AllDirectories)
                    .Any(path => Path.GetRelativePath(snapshot, path).StartsWith("Factions"))
            );
            ContentPackEditorProject copy = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                snapshot
            );
            CollectionAssert.AreEquivalent(
                before,
                copy.Documents.Select(document => document.Address)
            );
        }

        [Test]
        public void AddFaction_ExternalChangeAfterSave_RejectsRemovalWithoutDeletingFiles()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            string path = project.AddFaction().Catalog.Document.TargetPath;
            ContentPackEditorStorage.Save(project);
            File.AppendAllText(path, "\n<!-- External edit -->");
            project.Undo();
            Assert.Throws<IOException>(() => ContentPackEditorStorage.Save(project));
            StringAssert.Contains("External edit", File.ReadAllText(path));
        }

        [Test]
        [Category("RequiresMedia")]
        public void AddFaction_LoadablePack_ProductionLoaderReadsFactionWithoutChangingScenario()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            string[] playable = project
                .Documents.Where(document => document.Text.Contains("<Scenario>"))
                .Select(document => document.Text)
                .ToArray();
            int factions = project.GetFactionOptions().Count;
            ContentPackEditorRecord added = project.AddFaction();
            string id = added.ID;
            int authoredProcessing = int.Parse(
                added
                    .GetFields()
                    .Single(field => field.MemberName == "ResourceProcessingPointsPerFacility")
                    .Value
            );
            ContentPackEditorStorage.Save(project);
            ContentPack pack = ContentPackLoader.LoadPack(
                ContentPackLoader.CreateFolderResolver(
                    project.ContentRootPath,
                    project.PackRootPath,
                    project.Definition
                ),
                project.Definition,
                null
            );
            Assert.AreEqual(factions + 1, pack.GameData.Factions.Length);
            Assert.IsTrue(pack.GameData.Factions.Any(faction => faction.InstanceID == id));
            Assert.AreEqual(
                authoredProcessing,
                pack.GameData.Factions.Single(faction =>
                    faction.InstanceID == id
                ).Settings.ResourceProcessingPointsPerFacility
            );
            Assert.IsFalse(pack.Scenario.PlayableFactionIDs.Contains(id));
            CollectionAssert.AreEqual(
                playable,
                project
                    .Documents.Where(document => document.Text.Contains("<Scenario>"))
                    .Select(document => document.Text)
            );
            Assert.IsNotNull(
                pack.GameData.FactionThemes.Single(theme =>
                    theme.FactionInstanceID == id
                ).PlanetOverlayTheme
            );
        }

        [Test]
        public void AddFaction_InstalledPack_RejectsCreation()
        {
            ContentPackEditorProject project = ContentPackEditorStorage.Open(
                contentRoot,
                "base-pack"
            );
            Assert.Throws<IOException>(() => project.AddFaction());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AddFactionMessage_ExistingOrMissingCategory_PreservesMessagesAndSupportsUndoRedo(
            bool existing
        )
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<Factions><Faction><InstanceID>SIDE</InstanceID>"
                    + (
                        existing
                            ? "<Messages><Entry><Key>Advice</Key><Value><ArrayOfMessage><Message><Type>Advice</Type><Title>Existing advice</Title><Body>Keep me</Body></Message></ArrayOfMessage></Value></Entry></Messages>"
                            : ""
                    )
                    + "</Faction></Factions>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.Records.Any(record => record.Kind == "Faction"));
            string before = catalog.Document.Text;

            ContentPackEditorField title = project.AddFactionMessage(
                catalog.Records.Single(),
                MessageType.Advice
            );
            project.SetField(title, "My new advice");
            Assert.AreEqual(
                existing ? 2 : 1,
                catalog.DocumentRecord.Element.Descendants("Message").Count()
            );
            Assert.AreEqual("My new advice", title.Value);
            using (StringReader reader = new(catalog.Document.Text))
            {
                var factions = (Faction[])
                    new GameSerializer(
                        typeof(Faction[]),
                        new GameSerializerSettings { RootName = "Factions" }
                    ).Deserialize(reader);
                Assert.AreEqual(
                    existing ? 2 : 1,
                    factions.Single().Messages[MessageType.Advice].Count
                );
            }
            Assert.IsTrue(project.Undo());
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                before,
                project
                    .GetCatalogs()
                    .Single(item => item.Document.Address == catalog.Document.Address)
                    .Document.Text
            );
            Assert.IsTrue(project.Redo());
            Assert.IsTrue(project.Redo());
            ContentPackEditorStorage.Save(project);
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                project.PackRootPath
            );
            Assert.IsTrue(
                reopened
                    .GetCatalogs()
                    .SelectMany(item => item.Records)
                    .SelectMany(record => record.Element.Descendants("Title"))
                    .Any(element => element.Value == "My new advice")
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AddSector_EmptyOrPopulatedGalaxy_CreatesIndependentDefinitionsAndPreservesHistory(
            bool populated
        )
        {
            WriteFixtureFile(
                "Data/units.xml",
                populated
                    ? "<PlanetSectors><PlanetSector><TypeID>SECTOR</TypeID><Planets><Planet><TypeID>SECTOR2</TypeID></Planet></Planets></PlanetSector></PlanetSectors>"
                    : "<PlanetSectors/>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorCatalog map = project.GetCatalogs().Single(catalog => catalog.IsMap);
            string before = map.Document.Text;
            ContentPackEditorRecord first = project.AddSector(map, 150, 250);
            ContentPackEditorRecord second = project.AddSector(map, 200, 300);
            Assert.AreEqual("New sector", first.Name);
            Assert.AreEqual(150, first.X);
            Assert.AreEqual(250, first.Y);
            Assert.IsEmpty(first.Planets);
            Assert.AreNotEqual(first.ID, second.ID);
            string[] identities = map
                .Records.SelectMany(record => new[] { record }.Concat(record.Planets))
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element))
                .ToArray();
            Assert.AreEqual(identities.Length, identities.Distinct().Count());
            Assert.IsTrue(project.Undo());
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                before,
                project.GetCatalogs().Single(catalog => catalog.IsMap).Document.Text
            );
            Assert.IsTrue(project.Redo());
            Assert.IsTrue(project.Redo());
            ContentPackEditorStorage.Save(project);
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                project.PackRootPath
            );
            ContentPackEditorRecord saved = reopened
                .GetCatalogs()
                .Single(catalog => catalog.IsMap)
                .Records.Single(record => record.ID == first.ID);
            Assert.AreEqual(150, saved.X);
            Assert.AreEqual(250, saved.Y);
            Assert.IsEmpty(saved.Planets);
            using StringReader text = new(saved.Element.ToString());
            var sector = (PlanetSector)new GameSerializer(typeof(PlanetSector)).Deserialize(text);
            Assert.AreEqual(first.ID, sector.TypeID);
        }

        [Test]
        public void AddSector_NonMapCatalog_RejectsTheDestinationWithoutChangingTheProject()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<Officers><Officer><TypeID>OFFICER</TypeID></Officer></Officers>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            Assert.Throws<ArgumentException>(() =>
                project.AddSector(
                    project.GetCatalogs().Single(catalog => catalog.Name == "Officers"),
                    10,
                    20
                )
            );
            Assert.IsFalse(project.IsDirty);
            Assert.IsFalse(project.CanUndo);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void AddPlanet_EmptyOrPopulatedSector_CreatesUniqueBlankDefinitionsAndPreservesHistory(
            bool populated,
            bool hasCollection
        )
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<PlanetSectors><PlanetSector><TypeID>SECTOR</TypeID>"
                    + "<PositionX>123</PositionX><PositionY>456</PositionY>"
                    + (hasCollection ? "<Planets>" : string.Empty)
                    + (
                        populated
                            ? "<Planet><TypeID>PLANET</TypeID><InstanceID>NEW_PLANET</InstanceID><DisplayName>Existing</DisplayName></Planet>"
                            : string.Empty
                    )
                    + (hasCollection ? "</Planets>" : string.Empty)
                    + "</PlanetSector></PlanetSectors>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorCatalog map = project.GetCatalogs().Single(catalog => catalog.IsMap);
            string before = map.Document.Text;
            ContentPackEditorRecord first = project.AddPlanet(map.Records.Single(), 123, 456);
            ContentPackEditorRecord second = project.AddPlanet(map.Records.Single(), 123, 456);
            Assert.AreEqual("New planet", first.Name);
            Assert.AreEqual(123, first.X);
            Assert.AreEqual(456, first.Y);
            Assert.AreEqual(string.Empty, first.GetField("PlanetIconPath").Value);
            Assert.IsFalse(first.Element.Element("IsColonized").Value == "true");
            string[] ids = map
                .Records.SelectMany(record => record.Planets)
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element))
                .ToArray();
            Assert.AreEqual(ids.Length, ids.Distinct().Count());
            Assert.AreNotEqual(first.ID, second.ID);
            Assert.IsTrue(project.Undo());
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                before,
                project.GetCatalogs().Single(catalog => catalog.IsMap).Document.Text
            );
            Assert.IsTrue(project.Redo());
            Assert.IsTrue(project.Redo());
            ContentPackEditorStorage.Save(project);
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                project.PackRootPath
            );
            Assert.AreEqual(
                (populated ? 1 : 0) + 2,
                reopened
                    .GetCatalogs()
                    .Single(catalog => catalog.IsMap)
                    .Records.Single()
                    .Planets.Count
            );
        }

        [Test]
        public void AddPlanet_NonSectorRecord_RejectsTheDestinationWithoutChangingTheProject()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<PlanetSectors><PlanetSector><TypeID>SECTOR</TypeID><Planets><Planet><TypeID>PLANET</TypeID></Planet></Planets></PlanetSector></PlanetSectors>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord planet = project
                .GetCatalogs()
                .Single(catalog => catalog.IsMap)
                .Records.Single()
                .Planets.Single();
            Assert.Throws<ArgumentException>(() => project.AddPlanet(planet, 123, 456));
            Assert.IsFalse(project.IsDirty);
            Assert.IsFalse(project.CanUndo);
        }

        [Test]
        public void SetField_MissingImage_RejectsTheReferenceWithoutChangingTheDocument()
        {
            WriteFixtureFile(
                "Data/officers.xml",
                "<Officers><Officer><TypeID>one</TypeID><DisplayImagePath /></Officer></Officers>"
            );
            UpdateBaseFactionDefinition(faction => faction.OfficersPath = "Data/officers.xml");
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records[0]
                .GetField("DisplayImagePath");
            ArgumentException error = Assert.Throws<ArgumentException>(() =>
                project.SetField(field, "Pack/Images/missing")
            );
            Assert.AreEqual("File not found. Use Import.", error.Message);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void SetField_UnsupportedImageFile_RejectsTheReference()
        {
            WriteFixtureFile(
                "Data/officers.xml",
                "<Officers><Officer><TypeID>one</TypeID><DisplayImagePath /></Officer></Officers>"
            );
            UpdateBaseFactionDefinition(faction => faction.OfficersPath = "Data/officers.xml");
            WriteFixtureFile("Images/wrong.txt", "not an image");
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records[0]
                .GetField("DisplayImagePath");
            ArgumentException error = Assert.Throws<ArgumentException>(() =>
                project.SetField(field, "Pack/Images/wrong.txt")
            );
            Assert.AreEqual("Unsupported file type.", error.Message);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void SetField_UnknownRecruitingFaction_RejectsTheValue()
        {
            WriteFixtureFile(
                "Data/officers.xml",
                "<Officers><Officer><TypeID>one</TypeID><RecruitingFactionInstanceIDs /></Officer></Officers>"
            );
            UpdateBaseFactionDefinition(faction => faction.OfficersPath = "Data/officers.xml");
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records[0]
                .GetField("RecruitingFactionInstanceIDs");
            Assert.Throws<ArgumentException>(() =>
                project.SetFieldValues(field, new[] { "not-a-faction" })
            );
            Assert.IsFalse(project.IsDirty);
            Assert.IsEmpty(field.Values);
        }

        [Test]
        public void SetFieldValues_OfficerTraits_UsesInheritedDefinitionsAndPreservesHistory()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<OfficerTraits><Trait ID=\"fast-travel\"><Modifiers>"
                    + "<Modifier Stat=\"PersonnelTravelTime\" Percent=\"-30\"/>"
                    + "</Modifiers></Trait><Trait ID=\"leadership\" /></OfficerTraits>"
            );
            WriteFixtureFile(
                "Data/officers.xml",
                "<Officers><Officer><TypeID>one</TypeID><Traits /></Officer></Officers>"
            );
            UpdateBaseFactionDefinition(faction => faction.OfficersPath = "Data/officers.xml");
            ContentPackEditorProject project = CreateWorkingProject();
            CollectionAssert.AreEquivalent(
                new[] { "fast-travel", "leadership" },
                project.GetTraitOptions().Keys
            );
            ContentPackEditorCatalog officers = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers");
            project.SetFieldValues(
                officers.Records.Single().GetField("Traits"),
                new[] { "fast-travel", "leadership" }
            );
            CollectionAssert.AreEqual(
                new[] { "fast-travel", "leadership" },
                officers.Records.Single().GetField("Traits").Values
            );
            Assert.IsTrue(project.Undo());
            Assert.IsEmpty(
                project
                    .GetCatalogs()
                    .Single(catalog => catalog.Name == "Officers")
                    .Records.Single()
                    .GetField("Traits")
                    .Values
            );
            Assert.IsTrue(project.Redo());
            StringAssert.Contains(
                "<TraitID>fast-travel</TraitID>",
                project.GetCatalogs().Single(catalog => catalog.Name == "Officers").Document.Text
            );
        }

        [Test]
        public void SetFieldValues_UnknownOfficerTrait_RejectsTheValueWithoutChangingTheDocument()
        {
            WriteFixtureFile(
                "Data/officers.xml",
                "<Officers><Officer><TypeID>one</TypeID><Traits /></Officer></Officers>"
            );
            UpdateBaseFactionDefinition(faction => faction.OfficersPath = "Data/officers.xml");
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records.Single()
                .GetField("Traits");
            Assert.Throws<ArgumentException>(() =>
                project.SetFieldValues(field, new[] { "not-a-trait" })
            );
            Assert.IsEmpty(field.Values);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void GetMediaFiles_ImageDirectory_UsesTheInheritedFiles()
        {
            WriteFixtureFile(
                "Data/theme.xml",
                "<FactionTheme><StrategyAdvisor><AnimationImageRoot>Pack/Frames</AnimationImageRoot></StrategyAdvisor></FactionTheme>"
            );
            UpdateBasePackDefinition(pack => pack.ThemePaths = new() { "Data/theme.xml" });
            WriteFixtureFile("Frames/idle/frame-001.png", "fixture");
            WriteFixtureFile("Frames/idle/frame-002.png", "fixture");
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/Data/theme.xml")
                .Records[0]
                .GetFields()
                .Single();
            Assert.IsTrue(field.IsMediaDirectory);
            CollectionAssert.AreEqual(
                new[] { "Pack/Frames/idle/frame-001.png", "Pack/Frames/idle/frame-002.png" },
                project.GetMediaFiles(field)
            );
            Assert.DoesNotThrow(() => project.ValidateField(field));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Undo_CompletedFieldEdit_RestoresOriginalDocumentAndCleanState()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument units = project.Documents.Single(document =>
                document.Address == "Pack/Data/units.xml"
            );
            string original = units.Text;
            units.SetText("<Units><Unit/></Units>");

            Assert.IsTrue(project.CanUndo);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(original, units.Text);
            Assert.IsFalse(project.IsDirty);
            Assert.IsTrue(project.CanRedo);
            Assert.IsTrue(project.Redo());
            Assert.AreEqual("<Units><Unit/></Units>", units.Text);
            Assert.IsTrue(project.IsDirty);
        }

        [Test]
        public void Redo_InvalidDraftGroup_PreservesOverrideOnRepair()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<Officers><Officer><TypeID>ONE</TypeID><DisplayName>Base name</DisplayName></Officer></Officers>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument units = project.Documents.Single(document =>
                document.Address == "Pack/Data/units.xml"
            );
            string original = units.Text;
            XDocument edited = XDocument.Parse(original);
            edited.Root.Element("Officer").SetElementValue("DisplayName", "Changed name");
            string invalid = "<Officers>";
            units.SetText(invalid);
            using (project.BeginEdit("Edit draft"))
            {
                project.SetDocumentText(units, edited.ToString());
                units.SetText(invalid);
            }

            Assert.IsTrue(project.Undo());
            Assert.IsTrue(project.Redo());
            project.SetDocumentText(units, original);

            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == "ONE");
            Assert.IsFalse(officer.GetField("DisplayName").IsInherited);
        }

        [Test]
        public void BeginEdit_ContinuousChangesAcrossDocuments_UndoesAsOneOperation()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument units = project.Documents.Single(document =>
                document.Address == "Pack/Data/units.xml"
            );
            ContentPackEditorDocument manifest = project.Documents.Single(document =>
                document.Address == "Pack/pack.xml"
            );
            string originalManifest = manifest.Text;
            using (project.BeginEdit("Move sector"))
            {
                units.SetText("<Units><Unit X='1'/></Units>");
                units.SetText("<Units><Unit X='2'/></Units>");
                manifest.SetText(manifest.Text.Replace("Sample pack", "Edited pack"));
            }

            Assert.AreEqual("Move sector", project.UndoDescription);
            project.Undo();
            Assert.IsFalse(project.CanUndo);
            Assert.AreEqual("<Units />", units.Text);
            Assert.AreEqual(originalManifest, manifest.Text);
            project.Redo();
            Assert.AreEqual("<Units><Unit X='2'/></Units>", units.Text);
            StringAssert.Contains("Edited pack", manifest.Text);
        }

        [Test]
        public void Undo_AfterSave_MarksRestoredValuesUnsaved()
        {
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorDocument units = project.Documents.Single(document =>
                document.Address == "Pack/Data/units.xml"
            );
            units.SetText("<Units><Unit/></Units>");
            ContentPackEditorStorage.Save(project);

            project.Undo();

            Assert.AreEqual("<Units />", units.Text);
            Assert.IsTrue(project.IsDirty);
            Assert.IsTrue(ContentXmlOverrides.IsOverlay(File.ReadAllText(units.TargetPath)));
        }

        [Test]
        public void Move_LaterPlacementWouldOverflow_LeavesEveryRecordAndHistoryUnchanged()
        {
            WriteFixtureFile(
                "Data/planets.xml",
                "<PlanetSectors><PlanetSector><TypeID>FIRST</TypeID><PositionX>0</PositionX><PositionY>0</PositionY><Planets/></PlanetSector><PlanetSector><TypeID>SECOND</TypeID><PositionX>0</PositionX><PositionY>0</PositionY><Planets><Planet><TypeID>PLANET</TypeID><PositionX>2147483647</PositionX><PositionY>0</PositionY></Planet></Planets></PlanetSector></PlanetSectors>"
            );
            UpdateBasePackDefinition(pack => pack.PlanetSectorsPath = "Data/planets.xml");
            var project = CreateWorkingProject();
            var catalog = project.GetCatalogs().Single(item => item.IsMap);
            string before = catalog.Document.Text;
            string first = catalog.Records[0].Element.ToString();

            Assert.Throws<ArgumentException>(() =>
                project.Move(new[] { (catalog.Records[0], 10, 10), (catalog.Records[1], 1, 1) })
            );

            Assert.AreEqual(before, catalog.Document.Text);
            Assert.AreEqual(first, catalog.Records[0].Element.ToString());
            Assert.IsFalse(project.CanUndo);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Move_OverlappingParentAndChildPlacements_RejectsTheAmbiguousGroupWithoutChanges()
        {
            WriteFixtureFile(
                "Data/planets.xml",
                "<PlanetSectors><PlanetSector><TypeID>SECTOR</TypeID><PositionX>0</PositionX><PositionY>0</PositionY><Planets><Planet><TypeID>PLANET</TypeID><PositionX>1</PositionX><PositionY>0</PositionY></Planet></Planets></PlanetSector></PlanetSectors>"
            );
            UpdateBasePackDefinition(pack => pack.PlanetSectorsPath = "Data/planets.xml");
            var project = CreateWorkingProject();
            var catalog = project.GetCatalogs().Single(item => item.IsMap);
            var sector = catalog.Records.Single();
            string before = catalog.Document.Text;

            Assert.Throws<ArgumentException>(() =>
                project.Move(new[] { (sector.Planets.Single(), int.MaxValue, 0), (sector, 1, 0) })
            );

            Assert.AreEqual(before, catalog.Document.Text);
            Assert.IsFalse(project.IsDirty);
            Assert.IsFalse(project.CanUndo);
        }

        [Test]
        public void Move_MultiplePlacements_UndoesTheCompleteGroupOnce()
        {
            WriteFixtureFile(
                "Data/planets.xml",
                "<PlanetSectors><PlanetSector><TypeID>FIRST</TypeID><PositionX>0</PositionX><PositionY>0</PositionY><Planets/></PlanetSector><PlanetSector><TypeID>SECOND</TypeID><PositionX>0</PositionX><PositionY>0</PositionY><Planets/></PlanetSector></PlanetSectors>"
            );
            UpdateBasePackDefinition(pack => pack.PlanetSectorsPath = "Data/planets.xml");
            var project = CreateWorkingProject();
            var catalog = project.GetCatalogs().Single(item => item.IsMap);
            string before = catalog.Document.Text;

            project.Move(new[] { (catalog.Records[0], 10, 20), (catalog.Records[1], 30, 40) });

            Assert.AreEqual(10, catalog.Records[0].X);
            Assert.AreEqual(40, catalog.Records[1].Y);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(before, catalog.Document.Text);
            Assert.IsFalse(project.CanUndo);
        }

        [Test]
        public void SetField_DefaultRules_CreatesReversibleLocalOverrideWithoutChangingApplication()
        {
            string rulesPath = Path.Combine(contentRoot, "Application", "Rules", "game.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(rulesPath));
            string defaults =
                "<GameConfig><Movement><DistanceDivisor>5</DistanceDivisor></Movement></GameConfig>";
            File.WriteAllText(rulesPath, defaults);
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorCatalog rules = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Rules");
            ContentPackEditorField field = rules
                .Records[0]
                .GetFields()
                .Single(candidate => candidate.MemberName == "DistanceDivisor");

            project.SetField(field, "9");

            StringAssert.Contains(
                "Shared/Data/game-config.xml",
                project.Documents.Single(document => document.Address == "Pack/pack.xml").Text
            );
            Assert.AreEqual(defaults, File.ReadAllText(rulesPath));
            project.Undo();
            Assert.IsFalse(project.IsDirty);
            Assert.IsFalse(project.CanUndo);
            project.Redo();
            ContentPackEditorStorage.Save(project);
            Assert.AreEqual("Shared/Data/game-config.xml", project.Definition.GameConfigPath);
            StringAssert.Contains(
                ">9<",
                File.ReadAllText(
                    Path.Combine(project.PackRootPath, "Shared", "Data", "game-config.xml")
                )
            );
            Assert.AreEqual(defaults, File.ReadAllText(rulesPath));
        }

        [Test]
        public void DuplicateRecord_IdentityUsedInAnotherCatalog_AllocatesAnUnusedIdentityAndSupportsUndo()
        {
            string data = Path.Combine(contentRoot, "Packs", "BasePack", "Data");
            File.WriteAllText(
                Path.Combine(data, "units.xml"),
                "<Officers><Officer><TypeID>UNIT</TypeID></Officer></Officers>"
            );
            File.WriteAllText(
                Path.Combine(data, "ships.xml"),
                "<CapitalShips><CapitalShip><TypeID>UNIT_COPY</TypeID></CapitalShip></CapitalShips>"
            );
            UpdateBaseFactionDefinition(faction =>
            {
                faction.OfficersPath = "Data/units.xml";
                faction.CapitalShipsPath = "Data/ships.xml";
            });
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorRecord source = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records[0];

            ContentPackEditorRecord copy = project.DuplicateRecord(source);

            Assert.AreNotEqual("UNIT", copy.ID);
            Assert.AreNotEqual("UNIT_COPY", copy.ID);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                1,
                project.GetCatalogs().Single(catalog => catalog.Name == "Officers").Records.Count
            );
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void SetField_UnscopedArtworkPath_RejectsItBeforeChangingTheDocument()
        {
            File.WriteAllText(
                Path.Combine(contentRoot, "Packs", "BasePack", "Data", "units.xml"),
                "<Officers><Officer><TypeID>UNIT</TypeID><DisplayImagePath>Pack/Art/unit</DisplayImagePath></Officer></Officers>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records[0]
                .GetField("DisplayImagePath");

            Assert.Throws<ArgumentException>(() => project.SetField(field, "unscoped/image.png"));
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase("field")]
        [TestCase("duplicate")]
        [TestCase("remove")]
        [Category("RequiresMedia")]
        public void Undo_StaleRecordHandle_RejectsMutationWithoutChangingRestoredText(
            string operation
        )
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            ContentPackEditorField name = officer.GetField("DisplayName");
            string before = officer.Catalog.Document.Text;
            project.SetField(name, "Edited officer");
            Assert.IsTrue(project.Undo());
            Assert.Throws<ArgumentException>(() =>
            {
                if (operation == "field")
                    project.SetField(name, "Stale edit");
                else if (operation == "duplicate")
                    project.DuplicateRecord(officer);
                else
                    project.RemoveRecord(officer);
            });
            Assert.AreEqual(before, officer.Catalog.Document.Text);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        [Category("RequiresMedia")]
        public void Move_UndoThenStaleSectorHandle_RejectsTheDiscardedCoordinates()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord sector = project
                .GetCatalogs()
                .Single(catalog => catalog.IsMap)
                .Records.First();
            string before = sector.Catalog.Document.Text;
            project.Move(sector, sector.X + 3, sector.Y + 4);
            Assert.IsTrue(project.Undo());
            Assert.Throws<ArgumentException>(() => project.Move(sector, 100, 100));
            Assert.AreEqual(before, sector.Catalog.Document.Text);
        }

        [Test]
        [Category("RequiresMedia")]
        public void SetField_DuplicatePlanetIdentity_RejectsTheEditWithoutChangingTheMap()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord[] planets = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.Planets)
                .Take(2)
                .ToArray();
            string before = planets[0].Catalog.Document.Text;

            Assert.Throws<ArgumentException>(() =>
                project.SetField(planets[0].GetField("TypeID"), planets[1].ID)
            );

            Assert.AreEqual(before, planets[0].Catalog.Document.Text);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void GetFields_SpaceCombatImage_UsesThePlanetImagePicker()
        {
            using ContentPackEditorProject project = CreateSpaceCombatProject();
            ContentPackEditorRecord planet = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.Planets)
                .First();
            ContentPackEditorField field = ContentEditorInspectorLayout
                .GetFields(planet)
                .Single(item => item.MemberName == nameof(Planet.SpaceCombatImagePath));
            string before = field.Document.Text;

            var options = ContentEditorPlanetArtwork.GetChoices(project, field);

            Assert.That(field.Value, Is.Null.Or.Empty);
            Assert.That(field.MediaType, Is.EqualTo(ContentPackEditorMediaType.Image));
            Assert.That(field.Caption, Is.EqualTo("Space combat image"));
            Assert.That(options[string.Empty], Is.EqualTo("No image"));
            Assert.That(field.Document.Text, Is.EqualTo(before));
            Assert.That(project.IsDirty, Is.False);
        }

        [TestCase(nameof(WeaponBank.FiringSoundPaths))]
        [TestCase(nameof(ProjectileData.ShieldImpactSoundPaths))]
        [TestCase(nameof(ProjectileData.HullImpactSoundPaths))]
        public void HardpointFields_Sounds_EditOrderedAssetPaths(string member)
        {
            using ContentPackEditorProject project = CreateSpaceCombatProject();
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            var mount = ContentEditorContentSections.ReadShipHardpoints(ship).First();
            ContentPackEditorField field = ContentEditorContentSections
                .WeaponBankFields(ship, mount.Element, mount.Component)
                .Single(item => item.MemberName == member);

            Assert.That(project.GetReferenceOptions(field), Is.Null);
            Assert.That(field.MediaType, Is.EqualTo(ContentPackEditorMediaType.Audio));
            Assert.That(field.IsList, Is.True);
            Assert.That(project.IsDirty, Is.False);

            field.SetListValues(new[] { "Pack/Audio/discharge-a", "Pack/Audio/discharge-b" });

            CollectionAssert.AreEqual(
                new[] { "Pack/Audio/discharge-a", "Pack/Audio/discharge-b" },
                mount
                    .Element.Descendants(member)
                    .Single()
                    .Elements("Path")
                    .Select(item => item.Value)
            );
        }

        [Test]
        public void HardpointFields_ImpactArt_ReplacesFramesWithModelAndCanClearTheEffect()
        {
            using ContentPackEditorProject project = CreateSpaceCombatProject();
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            var mount = ContentEditorContentSections.ReadShipHardpoints(ship).First();
            var fields = ContentEditorContentSections.WeaponBankFields(
                ship,
                mount.Element,
                mount.Component
            );
            ContentPackEditorField frames = fields.Single(field =>
                field.MemberName == nameof(CombatEffect.FramePaths)
                && field.SectionPath.Last() == "Shield impact"
            );
            ContentPackEditorField model = fields.Single(field =>
                field.MemberName == nameof(CombatEffect.ModelPath)
                && field.SectionPath.Last() == "Shield impact"
            );
            Assert.That(frames.MediaType, Is.EqualTo(ContentPackEditorMediaType.Image));
            Assert.That(model.MediaType, Is.EqualTo(ContentPackEditorMediaType.Model));
            frames.SetListValues(new[] { "Pack/Effects/shield-flash" });
            model.SetValue("Pack/Effects/shield-ripple");
            XElement effect = mount
                .Element.Descendants(nameof(ProjectileData.ShieldImpactEffect))
                .Single();
            Assert.That(effect.Element(nameof(CombatEffect.FramePaths)), Is.Null);
            Assert.That(
                effect.Element(nameof(CombatEffect.ModelPath))?.Value,
                Is.EqualTo("Pack/Effects/shield-ripple")
            );

            model.SetValue(string.Empty);

            Assert.That(
                mount.Element.Descendants(nameof(ProjectileData.ShieldImpactEffect)),
                Is.Empty
            );
        }

        [Test]
        [Category("RequiresMedia")]
        public void GetReferenceOptions_GenerationMine_ShowsBuildingNamesWithoutChangingTheDocument()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "GameGenerationConfig")
                .SelectMany(record => record.GetFields())
                .Single(candidate => candidate.MemberName == "MineTypeID");
            string before = field.Document.Text;

            var options = project.GetReferenceOptions(field);

            Assert.IsTrue(options.ContainsKey(field.Value));
            Assert.AreEqual("None", options[string.Empty]);
            Assert.Greater(options.Count, 1);
            Assert.AreEqual(before, field.Document.Text);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        [Category("RequiresMedia")]
        public void GetReferenceOptions_OrderedFacilityList_ProvidesNamedChoicesWithoutChangingQuantities()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.GetFields())
                .First(candidate => candidate.MemberName == "FacilityTypeIDs");

            string[] before = field.Values.ToArray();
            Assert.IsNotNull(project.GetReferenceOptions(field));
            CollectionAssert.AreEqual(before, field.Values);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        [Category("RequiresMedia")]
        public void ValidateField_UnchangedInvalidScalar_RejectsTheAuthoredTypeMismatch()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            XDocument xml = XDocument.Parse(ship.Catalog.Document.Text);
            xml.Root.Elements()
                .First()
                .Element("Components")
                .Element("Hyperdrive")
                .SetElementValue("Rating", "invalid");
            project.SetDocumentText(ship.Catalog.Document, xml.ToString());
            ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            Assert.Throws<ArgumentException>(() =>
                project.ValidateField(
                    ship.GetFields()
                        .First(field =>
                            field.MemberName == "Rating" && field.Container?.Name == "Hyperdrive"
                        )
                )
            );
        }

        /// <summary>
        /// Sets Unix permissions on a fixture-owned directory to exercise real storage failures.
        /// </summary>
        /// <param name="path">The temporary fixture directory.</param>
        /// <param name="mode">The Unix permission bits.</param>
        /// <returns>Zero when the directory permissions were changed.</returns>
        [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
        private static extern int SetDirectoryPermissions(string path, uint mode);

        /// <summary>
        /// Creates a saved image baseline for file-only edits and save/discard checks.
        /// </summary>
        /// <returns>The saved working project and its display artwork field.</returns>
        private (
            ContentPackEditorProject Project,
            ContentPackEditorField Field
        ) CreateSavedArtworkProject()
        {
            (ContentPackEditorProject project, ContentPackEditorField field) =
                CreateArtworkProject();
            string address = ContentPackEditorStorage.WriteGeneratedPng(
                project,
                field,
                new byte[] { 1 },
                layerRecipe: "first"
            );
            project.SetField(field, address);
            ContentPackEditorStorage.Save(project);
            return (project, field);
        }

        /// <summary>
        /// Resolves the current starfighter record after reopening or history rebuilds.
        /// </summary>
        /// <param name="project">The working starfighter fixture.</param>
        /// <returns>The fixture's current starfighter record.</returns>
        private static ContentPackEditorRecord GetStarfighterRecord(
            ContentPackEditorProject project
        ) =>
            project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Starfighters")
                .Records.Single();

        /// <summary>
        /// Resolves the current field wrappers after undo or discard rebuilds the catalogs.
        /// </summary>
        /// <param name="project">The working starfighter fixture.</param>
        /// <returns>The current display artwork field.</returns>
        private static ContentPackEditorField GetArtworkField(ContentPackEditorProject project) =>
            project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Starfighters")
                .Records.Single()
                .GetField("DisplayImagePath");

        /// <summary>
        /// Creates an inherited artwork record without requiring installed game media.
        /// </summary>
        /// <returns>The working project and its display artwork field.</returns>
        private (
            ContentPackEditorProject Project,
            ContentPackEditorField Field
        ) CreateArtworkProject()
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<Starfighters><Starfighter><TypeID>FIGHTER</TypeID><DisplayName>Fighter</DisplayName><DisplayImagePath/><SmallDisplayImagePath/></Starfighter></Starfighters>"
            );
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorField field = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Starfighters")
                .Records.Single()
                .GetField("DisplayImagePath");
            return (project, field);
        }

        /// <summary>
        /// Creates a sparse rules document over an empty application rules baseline.
        /// </summary>
        /// <param name="section">The dotted path to the configuration section.</param>
        /// <param name="values">The authored scalar members.</param>
        /// <returns>The editable project and its sparse rules catalog.</returns>
        private (
            ContentPackEditorProject Project,
            ContentPackEditorCatalog Catalog
        ) CreateGameRules(string section, params (string Member, int Value)[] values)
        {
            string rulesPath = Path.Combine(contentRoot, "Application", "Rules", "game.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(rulesPath));
            File.WriteAllText(rulesPath, "<GameConfig />");
            XElement root = new XElement("GameConfig");
            XElement container = root;
            foreach (string member in section.Split('.'))
            {
                XElement child = new XElement(member);
                container.Add(child);
                container = child;
            }
            foreach (var value in values)
                container.Add(new XElement(value.Member, value.Value));
            WriteFixtureFile("Data/game-config.xml", root.ToString());
            string manifest = Path.Combine(contentRoot, "Packs", "BasePack", "pack.xml");
            ContentPackDefinition definition =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(manifest);
            definition.GameConfigPath = "Data/game-config.xml";
            ContentDefinitionSerializer.Serialize(manifest, definition);
            ContentPackEditorProject project = CreateWorkingProject();
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.Name == "Rules");
            return (project, catalog);
        }

        /// <summary>
        /// Creates two factions' officers with different status images and an unrelated ship.
        /// </summary>
        /// <returns>The isolated editable project.</returns>
        private ContentPackEditorProject CreateOfficerStatusProject()
        {
            WriteFixtureFile(
                "Factions/Fixture/officers.xml",
                new XElement(
                    "Officers",
                    CreateOfficerStatusDefinition("OFF1", "new"),
                    CreateOfficerStatusDefinition("OFF2", "old")
                ).ToString()
            );
            WriteFixtureFile(
                "Factions/Other/officers.xml",
                new XElement("Officers", CreateOfficerStatusDefinition("OFF3", "other")).ToString()
            );
            WriteFixtureFile(
                "Factions/Fixture/ships.xml",
                "<CapitalShips><CapitalShip><TypeID>SHIP1</TypeID><DamagedImagePath>Pack/Shared/Icons/old</DamagedImagePath></CapitalShip></CapitalShips>"
            );
            UpdateBaseFactionDefinition(faction =>
            {
                faction.OfficersPath = "Factions/Fixture/officers.xml";
                faction.CapitalShipsPath = "Factions/Fixture/ships.xml";
            });
            WriteFixtureFile(
                "Factions/Other/faction.xml",
                "<Faction><ID>other</ID><OfficersPath>Factions/Other/officers.xml</OfficersPath></Faction>"
            );
            UpdateBasePackDefinition(pack => pack.FactionPaths.Add("Factions/Other/faction.xml"));
            string folder = Path.Combine(contentRoot, "Packs/BasePack/Shared/Icons");
            Directory.CreateDirectory(folder);
            foreach (string name in new[] { "new", "old", "other" })
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), new byte[] { 1, 2, 3 });
            return CreateWorkingProject();
        }

        /// <summary>
        /// Creates one officer with all independently selectable status slots populated.
        /// </summary>
        /// <param name="id">The officer type identifier.</param>
        /// <param name="image">The installed fixture image filename.</param>
        /// <returns>The officer definition.</returns>
        private static XElement CreateOfficerStatusDefinition(string id, string image) =>
            new(
                "Officer",
                new XElement("TypeID", id),
                _officerStatusMembers.Select(member => new XElement(
                    member,
                    "Pack/Shared/Icons/" + image
                ))
            );

        /// <summary>
        /// Opens an inherited fixture pack with named combat sounds and effects on Neutral.
        /// </summary>
        /// <returns>The editable working project.</returns>
        private ContentPackEditorProject CreateSpaceCombatProject()
        {
            using ContentPackEditorProject fixture = CreateLoadableProject();
            WriteFixtureFile(
                "Shared/Strategy/UI/Neutral/theme.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<SpaceCombat><Effects><Effect EffectID=\"customImpact\" /></Effects><SoundEffects>"
                    + "<Cue Name=\"broadside\"><Paths><Path>Application/Audio/tone</Path></Paths></Cue>"
                    + "<Cue Name=\"IonHullHit\"><Paths><Path>Application/Audio/tone</Path></Paths></Cue>"
                    + "</SoundEffects></SpaceCombat></FactionTheme></FactionThemes>"
            );
            return ContentPackEditorStorage.Create(
                contentRoot,
                "base-pack",
                "battle-theme-test",
                "Battle theme test",
                "1.0.0"
            );
        }

        /// <summary>
        /// Creates an inherited officer catalog with optional fixture voice data.
        /// </summary>
        /// <param name="voice">The existing authored voice set, when needed by a test.</param>
        /// <returns>The isolated editable project.</returns>
        private ContentPackEditorProject CreateAudioProject(string voice = "")
        {
            WriteFixtureFile(
                "Data/officers.xml",
                "<Officers><Officer><TypeID>OFF1</TypeID><DisplayName>Officer</DisplayName>"
                    + voice
                    + "</Officer></Officers>"
            );
            UpdateBaseFactionDefinition(faction => faction.OfficersPath = "Data/officers.xml");
            return CreateWorkingProject();
        }

        /// <summary>
        /// Finds the fixture officer in the project's current document generation.
        /// </summary>
        /// <param name="project">The project owning the effective officer.</param>
        /// <returns>The fixture officer.</returns>
        private static ContentPackEditorRecord GetAudioOfficer(ContentPackEditorProject project) =>
            project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Officers")
                .Records.First(record => record.ID == "OFF1");

        /// <summary>
        /// Reads the authored starting scenario through the project document collection.
        /// </summary>
        /// <param name="project">The independent universe under test.</param>
        /// <returns>The current scenario contents.</returns>
        private static XElement ReadScenario(ContentPackEditorProject project) =>
            XElement.Parse(
                project.Documents.Single(item => item.Address == "Pack/scenario.xml").Text
            );
    }
}
