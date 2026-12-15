using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentPackEditorCollectionTests
    {
        private ContentPackEditorProject project;
        private string folder;
        private ContentPackEditorRecord Setup =>
            project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == "GameGenerationConfig");

        /// <summary>
        /// Creates independent starting-setup definitions for collection edits.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(
                Path.GetTempPath(),
                "editor-setup-" + Guid.NewGuid().ToString("N")
            );
            project = ContentEditorTestData.CreateProject(folder);
        }

        /// <summary>
        /// Removes fixture-owned content.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }

        [Test]
        public void MoveHardpoint_PositionEdit_StoresAllCoordinatesAsOneUndoableEdit()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            XElement mount = project.AddShipComponent(ship, nameof(Hardpoint));
            XElement other = project.AddShipComponent(ship, nameof(Hardpoint));
            string before = ship.Catalog.Document.Text;
            XElement sibling = new XElement(other);

            project.MoveShipComponent(ship, mount, new System.Numerics.Vector3(-1.2f, 0.4f, 2.6f));

            XElement position = mount.Element("Position");
            Assert.AreEqual(-1.2f, (float)position.Attribute("X"));
            Assert.AreEqual(0.4f, (float)position.Attribute("Y"));
            Assert.AreEqual(2.6f, (float)position.Attribute("Z"));
            Assert.IsTrue(XNode.DeepEquals(sibling, other));
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(before, ship.Catalog.Document.Text);
        }

        [Test]
        public void SetField_HardpointCooldowns_WritesAndClearsCanonicalAttributes()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            XElement mount = project.AddShipComponent(ship, nameof(Hardpoint));
            XElement bank = mount.Element("Banks").Element("Bank");
            ContentPackEditorField FindCooldown(string name)
            {
                var data = ContentEditorContentSections
                    .ReadShipHardpoints(ship)
                    .Single(entry => entry.Element == mount)
                    .Component;
                return ContentEditorContentSections
                    .WeaponBankFields(ship, mount, data)
                    .Single(field => field.MemberName == name);
            }

            project.SetField(FindCooldown(nameof(CooldownRange.Min)), "1.25");
            project.SetField(FindCooldown(nameof(CooldownRange.Max)), "2.5");

            XElement cooldown = bank.Element(nameof(WeaponBank.RandomCooldownSeconds));
            Assert.That((double)cooldown.Attribute("Min"), Is.EqualTo(1.25));
            Assert.That((double)cooldown.Attribute("Max"), Is.EqualTo(2.5));
            Assert.That(cooldown.HasElements, Is.False);

            ContentPackEditorField minimum = FindCooldown(nameof(CooldownRange.Min));
            Assert.That(minimum.Value, Is.EqualTo("1.25"));
            project.SetField(minimum, string.Empty);
            Assert.That(cooldown.Attribute("Min"), Is.Null);
            Assert.That((double)cooldown.Attribute("Max"), Is.EqualTo(2.5));

            project.SetField(FindCooldown(nameof(CooldownRange.Max)), string.Empty);
            Assert.That(bank.Element(nameof(WeaponBank.RandomCooldownSeconds)), Is.Null);
        }

        [Test]
        public void SetHardpointFiringArc_PaintedSectors_StoresOneUndoableEdit()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            XElement mount = project.AddShipComponent(ship, nameof(Hardpoint));
            string before = ship.Catalog.Document.Text;
            List<FiringArcSector> sectors = new()
            {
                new()
                {
                    StartDegrees = 355,
                    SweepDegrees = 20,
                    MinElevationDegrees = 10.5f,
                    MaxElevationDegrees = 65,
                },
                new()
                {
                    StartDegrees = 45,
                    SweepDegrees = 25,
                    Mode = FiringArcMode.TraverseOnly,
                },
            };

            project.SetHardpointFiringArc(ship, mount, sectors);

            Assert.That(mount.Element("FiringArcs").Elements("Arc").Count(), Is.EqualTo(2));
            using StringReader xml = new(mount.ToString());
            Hardpoint runtime = (Hardpoint)new GameSerializer(typeof(Hardpoint)).Deserialize(xml);
            Assert.That(runtime.FiringArcs[0].MinElevationDegrees, Is.EqualTo(10.5f));
            Assert.That(runtime.FiringArcs[0].StartDegrees, Is.EqualTo(355f));
            Assert.That(runtime.FiringArcs[1].Mode, Is.EqualTo(FiringArcMode.TraverseOnly));
            Assert.That(
                ((Hardpoint)runtime.CreateCopy()).FiringArcs[1],
                Is.Not.SameAs(runtime.FiringArcs[1])
            );
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(before, ship.Catalog.Document.Text);
        }

        [Test]
        public void GetCollection_MissingCollection_DoesNotCreateAnOverride()
        {
            var record = Setup;
            XElement ship = record.Element.Descendants("FixedFleetShip").First();
            ship.Element("Cargo")?.Remove();
            string before = record.Catalog.Document.Text;
            var collection = project.GetCollection(record, ship, "Cargo");
            Assert.IsNotNull(collection);
            Assert.AreEqual(before, record.Catalog.Document.Text);
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase("Officers", "StartingOfficers", "StartingOfficerRule")]
        [TestCase("GalaxyClassification", "FactionSetups", "FactionSetup")]
        [TestCase("GalaxyClassification", "FactionBuckets", "FactionBucketConfig")]
        [TestCase("FacilityGeneration", "CoreFacilityTable", "WeightedFacilityEntry")]
        [TestCase("FacilityGeneration", "RimFacilityTable", "WeightedFacilityEntry")]
        [TestCase("FacilityGeneration", "HQLoadouts", "HQFacilityLoadout")]
        [TestCase("UnitDeployment", "FixedGarrisons", "FixedGarrison")]
        [TestCase("UnitDeployment", "FixedFleets", "FixedFleet")]
        [TestCase("UnitDeployment", "FactionBudgets", "FactionBudget")]
        [TestCase("PlanetResources", "Profiles", "PlanetResourceProfile")]
        public void AddCollectionEntry_StartingSetupCollection_AddsIndependentEntryAndUndoesExactly(
            string group,
            string member,
            string elementName
        )
        {
            var record = Setup;
            string before = record.Catalog.Document.Text;
            var collection = project.GetCollection(record, record.Element, group, member);
            int count = collection.Entries.Count;
            project.AddCollectionEntry(collection);
            Assert.AreEqual(count + 1, collection.Entries.Count);
            Assert.AreEqual(elementName, collection.Entries.Last().Name.LocalName);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(before, Setup.Catalog.Document.Text);
            Assert.IsTrue(project.Redo());
            Assert.AreEqual(
                count + 1,
                project.GetCollection(Setup, Setup.Element, group, member).Entries.Count
            );
        }

        [Test]
        public void AddCollectionEntry_OmittedStartingIntelligence_CreatesDifficultyProfile()
        {
            var record = Setup;
            var collection = project.GetCollection(
                record,
                record.Element,
                nameof(GameGenerationConfig.StartingIntelligence)
            );
            Assert.IsEmpty(collection.Entries);

            project.AddCollectionEntry(collection);

            XElement profile = collection.Entries.Single();
            Assert.AreEqual(nameof(StartingIntelligenceProfile), profile.Name.LocalName);
            Assert.AreEqual(
                GameDifficulty.Easy.ToString(),
                (string)profile.Element(nameof(StartingIntelligenceProfile.Difficulty))
            );
            Assert.AreEqual(
                "true",
                (string)profile.Element(nameof(StartingIntelligenceProfile.RevealAgents))
            );
            Assert.AreEqual(
                "true",
                (string)profile.Element(nameof(StartingIntelligenceProfile.RevealFleets))
            );
            Assert.AreEqual(
                "true",
                (string)profile.Element(nameof(StartingIntelligenceProfile.RevealBuildings))
            );
            Assert.AreEqual(
                "false",
                (string)
                    profile.Element(nameof(StartingIntelligenceProfile.StartWithUnexploredPlanets))
            );
        }

        [Test]
        public void SetCollectionQuantities_UnchangedDuplicateUnits_PreservesXmlAndHistory()
        {
            var record = Setup;
            var collection = project.GetCollection(
                record,
                record.Element,
                "UnitDeployment",
                "FixedGarrisons"
            );
            project.AddCollectionEntry(collection);
            XElement placement = collection.Entries.Last();
            var units = project.GetCollection(record, placement, "Units");
            string id = project.GetCollectionUnitOptions(units).Keys.First();
            units.Element.Add(
                new XElement(
                    "UnitEntry",
                    new XComment("retained"),
                    new XElement("TypeID", id),
                    new XElement("Count", 2)
                ),
                new XElement("UnitEntry", new XElement("TypeID", id), new XElement("Count", 3))
            );
            record.Catalog.Commit();
            string before = record.Catalog.Document.Text;
            string history = project.UndoDescription;
            project.SetCollectionQuantities(units, new Dictionary<string, int> { [id] = 5 });
            Assert.AreEqual(before, record.Catalog.Document.Text);
            Assert.AreEqual(history, project.UndoDescription);
        }

        [Test]
        public void SetCollectionQuantities_ChangedSelection_ChangesOnlySelectedCountsAndSupportsUndo()
        {
            var record = Setup;
            var collection = project.GetCollection(
                record,
                record.Element,
                "UnitDeployment",
                "FixedGarrisons"
            );
            project.AddCollectionEntry(collection);
            var units = project.GetCollection(record, collection.Entries.Last(), "Units");
            string[] ids = project.GetCollectionUnitOptions(units).Keys.Take(2).ToArray();
            project.SetCollectionQuantities(units, new Dictionary<string, int> { [ids[0]] = 2 });
            string before = record.Catalog.Document.Text;
            project.SetCollectionQuantities(
                units,
                new Dictionary<string, int> { [ids[0]] = 4, [ids[1]] = 3 }
            );
            CollectionAssert.AreEqual(
                new[] { 4, 3 },
                units.Entries.Select(entry => (int)entry.Element("Count"))
            );
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(before, Setup.Catalog.Document.Text);
        }

        [Test]
        public void SetCollectionQuantities_UnknownUnit_RejectsWithoutChangingTheDocument()
        {
            var record = Setup;
            var placements = project.GetCollection(
                record,
                record.Element,
                "UnitDeployment",
                "FixedGarrisons"
            );
            project.AddCollectionEntry(placements);
            var units = project.GetCollection(record, placements.Entries.Last(), "Units");
            string before = record.Catalog.Document.Text;
            Assert.Throws<ArgumentException>(() =>
                project.SetCollectionQuantities(
                    units,
                    new Dictionary<string, int> { ["missing"] = 2 }
                )
            );
            Assert.AreEqual(before, record.Catalog.Document.Text);
        }

        [Test]
        public void SetCollectionQuantities_RemovingAllCargo_OmitsOptionalBlockAndUndoesExactly()
        {
            var record = Setup;
            XElement ship = record
                .Element.Descendants("FixedFleetShip")
                .First(entry => entry.Element("Cargo") != null);
            var cargo = project.GetCollection(record, ship, "Cargo");
            string before = record.Catalog.Document.Text;
            project.SetCollectionQuantities(cargo, new Dictionary<string, int>());
            Assert.IsNull(ship.Element("Cargo"));
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(before, Setup.Catalog.Document.Text);
        }

        [Test]
        public void RemoveCollectionEntry_SelectedEntry_RemovesOnlyThatEntryAndUndoesExactly()
        {
            var record = Setup;
            var collection = project.GetCollection(
                record,
                record.Element,
                "Officers",
                "StartingOfficers"
            );
            string before = record.Catalog.Document.Text;
            string[] remaining = collection
                .Entries.Skip(1)
                .Select(entry => entry.ToString())
                .ToArray();
            project.RemoveCollectionEntry(collection, 0);
            CollectionAssert.AreEqual(
                remaining,
                collection.Entries.Select(entry => entry.ToString())
            );
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(before, Setup.Catalog.Document.Text);
        }
    }
}
