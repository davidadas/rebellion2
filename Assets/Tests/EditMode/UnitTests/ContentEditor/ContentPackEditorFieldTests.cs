using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentPackEditorFieldTests
    {
        [TestCase(nameof(ShipModel.BillboardImagePath))]
        [TestCase(nameof(ShipModel.ConstructionBillboardImagePath))]
        public void MediaType_ShipBillboard_UsesImageFiles(string member)
        {
            ContentPackEditorCatalog catalog = Create(
                "<CapitalShips><CapitalShip><TypeID>SHIP</TypeID><Model>"
                    + $"<{member}>Pack/Art/billboard</{member}>"
                    + "</Model></CapitalShip></CapitalShips>"
            );
            ContentPackEditorField field = catalog
                .Records.Single()
                .GetFields()
                .Single(candidate => candidate.MemberName == member);

            Assert.That(field.MediaType, Is.EqualTo(ContentPackEditorMediaType.Image));
            CollectionAssert.Contains(field.MediaExtensions, ".png");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void IsInherited_ClearedCanonicalRole_RemainsAnOverride(bool recreateField)
        {
            const string inherited =
                "<Starfighters><Starfighter><TypeID>FIGHTER</TypeID><Role>Bomber</Role>"
                + "</Starfighter></Starfighters>";
            ContentPackEditorCatalog catalog = new(
                new ContentPackEditorDocument(
                    "Pack/Data/starfighters.xml",
                    Path.Combine(Path.GetTempPath(), "source.xml"),
                    Path.Combine(Path.GetTempPath(), "target.xml"),
                    inherited,
                    inherited,
                    null
                )
            );
            ContentPackEditorField field = catalog.Records.Single().GetField("Role");
            Assert.IsTrue(field.IsInherited);

            field.SetValue(string.Empty);
            if (recreateField)
                field = catalog.Records.Single().GetField("Role");

            Assert.AreEqual(string.Empty, field.Value);
            Assert.IsFalse(field.IsInherited);
            Assert.IsTrue(field.CanResetToDefault);
        }

        [Test]
        public void Inspector_TractorBeam_ExposesComponentPowerAndRange()
        {
            ContentPackEditorCatalog catalog = Create(
                "<CapitalShips><CapitalShip><TypeID>SHIP</TypeID><Components>"
                    + "<TractorBeam ComponentID='tractor'><Power>1</Power><Range>20</Range></TractorBeam>"
                    + "</Components></CapitalShip></CapitalShips>"
            );

            ContentPackEditorRecord ship = catalog.Records.Single();
            var part = ContentEditorContentSections.ReadShipComponents(ship).Single();
            var fields = ContentEditorContentSections.ShipComponentFields(
                ship,
                part.Element,
                part.Component
            );
            Assert.AreEqual("1", fields.Single(field => field.MemberName == "Power").Value);
            Assert.AreEqual("20", fields.Single(field => field.MemberName == "Range").Value);
        }

        [TestCase("Starfighter", "Never")]
        [TestCase("CapitalShip", "UntilRepaired")]
        public void Inspector_ComponentDisableBehavior_UsesUnitDefaultAndWritesOverride(
            string unitKind,
            string expected
        )
        {
            ContentPackEditorRecord ship = Create(
                $"<{unitKind}s><{unitKind}><TypeID>SHIP</TypeID><Components>"
                    + "<Hyperdrive ComponentID='drive'><Rating>80</Rating></Hyperdrive>"
                    + $"</Components></{unitKind}></{unitKind}s>"
            )
                .Records.Single();
            var part = ContentEditorContentSections.ReadShipComponents(ship).Single();
            ContentPackEditorField field = ContentEditorContentSections
                .ShipComponentFields(ship, part.Element, part.Component)
                .Single(candidate => candidate.MemberName == nameof(ShipComponent.DisableBehavior));

            Assert.AreEqual(expected, field.Value);
            Assert.IsNull(part.Element.Element(nameof(ShipComponent.DisableBehavior)));
            field.SetValue("BattleOnly");
            Assert.AreEqual(
                "BattleOnly",
                part.Element.Element(nameof(ShipComponent.DisableBehavior))?.Value
            );
        }

        [TestCase("<Power>invalid</Power>", 20)]
        [TestCase("<UnknownSetting />", 0)]
        [TestCase("<Power>invalid</Power><UnknownSetting />", 0)]
        public void ReadShipComponents_InvalidPart_LeavesOtherPartsAndDraftIntact(
            string invalidSettings,
            int expectedRange
        )
        {
            ContentPackEditorCatalog catalog = Create(
                "<CapitalShips><CapitalShip><TypeID>SHIP</TypeID><Components>"
                    + $"<TractorBeam ComponentID='tractor'>{invalidSettings}<Range>20</Range></TractorBeam>"
                    + "<ShieldGenerator ComponentID='shield'><Capacity>120</Capacity></ShieldGenerator>"
                    + "</Components></CapitalShip></CapitalShips>"
            );
            ContentPackEditorRecord ship = catalog.Records.Single();
            string authored = catalog.Document.Text;

            var parts = ContentEditorContentSections.ReadShipComponents(ship);

            Assert.That(parts.Length, Is.EqualTo(2));
            TractorBeam tractor = (TractorBeam)parts[0].Component;
            Assert.That(tractor.ComponentID, Is.EqualTo("tractor"));
            Assert.That(tractor.Range, Is.EqualTo(expectedRange));
            Assert.That(((ShieldGenerator)parts[1].Component).Capacity, Is.EqualTo(120));
            Assert.That(catalog.Document.Text, Is.EqualTo(authored));
        }

        [TestCase("<Size X='invalid' />")]
        [TestCase("<UnknownSetting />")]
        public void ReadBounds_InvalidValue_HidesTheBoxAndKeepsTheDraft(string settings)
        {
            XElement bounds = XElement.Parse($"<Bounds>{settings}</Bounds>");
            XElement authored = new(bounds);

            Assert.That(ContentEditorContentSections.ReadBounds(bounds), Is.Null);
            Assert.That(XNode.DeepEquals(bounds, authored), Is.True);
        }

        [Test]
        public void SetValue_InvalidNumber_DoesNotChangeWorkingDocument()
        {
            ContentPackEditorCatalog catalog = Create(
                "<SpecialForces><SpecialForce><TypeID>SF1</TypeID><ConstructionCost>4</ConstructionCost></SpecialForce></SpecialForces>"
            );
            ContentPackEditorField cost = catalog
                .Records[0]
                .GetFields()
                .Single(field => field.Name == "Construction cost");

            Assert.Throws<ArgumentException>(() => cost.SetValue("not a number"));
            Assert.IsFalse(catalog.Document.IsDirty);
            Assert.AreEqual("4", cost.Value);
        }

        [Test]
        public void SetValue_DuplicateIdentifier_DoesNotChangeRecord()
        {
            ContentPackEditorCatalog catalog = Create(
                "<Officers><Officer><TypeID>OF1</TypeID></Officer><Officer><TypeID>OF2</TypeID></Officer></Officers>"
            );
            ContentPackEditorField id = catalog.Records[0].GetFields().Single();

            Assert.Throws<ArgumentException>(() => id.SetValue("OF2"));
            Assert.AreEqual("OF1", catalog.Records[0].ID);
        }

        [Test]
        public void SetValue_DuplicateAttributeIdentifier_DoesNotChangeTheWorkingDocument()
        {
            ContentPackEditorCatalog catalog = Create(
                "<GameEvents><GameEvent ID='one' /><GameEvent ID='two' /></GameEvents>"
            );
            ContentPackEditorField id = catalog.Records[0].GetFields().Single();

            Assert.Throws<ArgumentException>(() => id.SetValue("two"));
            Assert.IsFalse(catalog.Document.IsDirty);
            Assert.AreEqual("one", catalog.Records[0].ID);
        }

        [Test]
        public void SetValue_OneMuzzleCoordinate_PreservesOtherMountsAndCatalogEntries()
        {
            ContentPackEditorCatalog catalog = Create(
                "<CapitalShips><CapitalShip><TypeID>CS1</TypeID><Hardpoints>"
                    + "<Hardpoint><Position X=\"1\" Y=\"0\" Z=\"3\"/><FacingDegrees>90</FacingDegrees></Hardpoint>"
                    + "<Hardpoint><Position X=\"-1\" Y=\"0\" Z=\"3\"/><FacingDegrees>270</FacingDegrees></Hardpoint>"
                    + "</Hardpoints></CapitalShip><CapitalShip><TypeID>CS2</TypeID><DisplayName>Other ship</DisplayName></CapitalShip></CapitalShips>"
            );
            XElement other = new XElement(catalog.Records[1].Element);
            ContentPackEditorField muzzle = catalog
                .Records[0]
                .GetFields()
                .Single(field => field.MemberName == "X" && field.Value == "1");
            Assert.IsTrue(muzzle.IsNumber);
            Assert.AreEqual("X", muzzle.Caption);
            muzzle.SetValue("1.25");

            CollectionAssert.AreEqual(
                new[] { "1.25", "-1" },
                XDocument
                    .Parse(catalog.Document.Text)
                    .Descendants("Position")
                    .Select(element => (string)element.Attribute("X"))
            );
            Assert.IsTrue(XNode.DeepEquals(other, catalog.Records[1].Element));
        }

        [Test]
        public void SetValue_SectorCoordinate_AlsoMovesPlanets()
        {
            ContentPackEditorCatalog catalog = CreateMap();

            catalog
                .Records[0]
                .GetFields()
                .Single(field => field.Name == "Position X")
                .SetValue("130");

            Assert.AreEqual(135, catalog.Records[0].Planets[0].X);
            Assert.AreEqual(57, catalog.Records[0].Planets[0].Y);
        }

        [Test]
        public void SetValue_EventAttribute_PreservesConditionsAndActions()
        {
            ContentPackEditorCatalog catalog = Create(
                "<GameEvents><GameEvent Category='Story'><InstanceID>EVENT</InstanceID><Schedule><RandomDelay MinimumTicks='200' MaximumTicks='300'/></Schedule><Conditionals><IsActive NodeInstanceID='PERSON'/></Conditionals></GameEvent></GameEvents>"
            );

            catalog
                .Records[0]
                .GetFields()
                .Single(field => field.Name.EndsWith("Minimum ticks", StringComparison.Ordinal))
                .SetValue("150");

            XDocument xml = XDocument.Parse(catalog.Document.Text);
            Assert.AreEqual(
                "150",
                xml.Descendants("RandomDelay").Single().Attribute("MinimumTicks").Value
            );
            Assert.AreEqual(
                "300",
                xml.Descendants("RandomDelay").Single().Attribute("MaximumTicks").Value
            );
            Assert.AreEqual(
                "PERSON",
                xml.Descendants("IsActive").Single().Attribute("NodeInstanceID").Value
            );
        }

        [Test]
        public void SetValue_IntegerMember_RejectsFractionalValues()
        {
            ContentPackEditorCatalog catalog = Create(
                "<CapitalShips><CapitalShip><TypeID>CS1</TypeID><ConstructionCost>4</ConstructionCost></CapitalShip></CapitalShips>"
            );
            ContentPackEditorField field = catalog
                .Records[0]
                .GetFields()
                .Single(candidate => candidate.MemberName == "ConstructionCost");

            Assert.Throws<ArgumentException>(() => field.SetValue("1.5"));
            Assert.AreEqual("4", field.Value);
            Assert.IsFalse(catalog.Document.IsDirty);
        }

        [Test]
        public void SetValue_EnumMember_RejectsUndefinedNamesAndNumericValues()
        {
            ContentPackEditorCatalog catalog = Create(
                "<Officers><Officer><TypeID>OF1</TypeID><CurrentRank>None</CurrentRank></Officer></Officers>"
            );
            ContentPackEditorField field = catalog.Records[0].GetField("CurrentRank");

            ArgumentException unknown = Assert.Throws<ArgumentException>(() =>
                field.SetValue("UnknownRank")
            );
            ArgumentException numeric = Assert.Throws<ArgumentException>(() =>
                field.SetValue("999")
            );
            StringAssert.Contains("'UnknownRank' is not an available option", unknown.Message);
            StringAssert.DoesNotContain("Parameter name", unknown.Message);
            StringAssert.Contains("'999' is not an available option", numeric.Message);
            StringAssert.DoesNotContain("Parameter name", numeric.Message);
            Assert.AreEqual("None", field.Value);
            field.SetValue("Admiral");
            Assert.AreEqual("Admiral", field.Value);
        }

        [TestCase("PlanetControl, PlanetResources")]
        [TestCase("CapitalShips, Starfighters")]
        [TestCase("Regiments, SpecialForces")]
        [TestCase("PlanetMilitaryProduction, Officers")]
        [TestCase("768")]
        [TestCase("None")]
        [TestCase("All")]
        public void ValidateValues_FlagCombination_AcceptsDeclaredBits(string value)
        {
            ContentPackEditorField field = CreateIntelligenceField(value);

            Assert.DoesNotThrow(() => field.ValidateValues(field.Values));
        }

        [TestCase("UnknownCategory")]
        [TestCase("PlanetControl, UnknownCategory")]
        [TestCase("32768")]
        [TestCase("33024")]
        [TestCase("-1")]
        public void ValidateValues_InvalidFlags_RejectsValue(string value)
        {
            ContentPackEditorField field = CreateIntelligenceField(value);

            Assert.Throws<ArgumentException>(() => field.ValidateValues(field.Values));
        }

        [Test]
        public void SetListValues_FlagCombinations_PreservesSeparateEntries()
        {
            ContentPackEditorField field = CreateIntelligenceField("None");
            string[] values =
            {
                "PlanetControl, PlanetResources",
                "CapitalShips, Starfighters",
                "Regiments, SpecialForces",
            };

            field.SetListValues(values);

            CollectionAssert.AreEqual(values, field.Values);
        }

        [TestCase("PlanetControl, UnknownCategory")]
        [TestCase("32768")]
        public void SetListValues_InvalidFlags_DoesNotChangeDocument(string value)
        {
            ContentPackEditorField field = CreateIntelligenceField("None");

            Assert.Throws<ArgumentException>(() => field.SetListValues(new[] { value }));
            CollectionAssert.AreEqual(new[] { "None" }, field.Values);
            Assert.IsFalse(field.Record.Catalog.Document.IsDirty);
        }

        [Test]
        public void SetImportedAsset_EmptyVoiceList_PreservesPathItemNameAndPunctuation()
        {
            ContentPackEditorCatalog catalog = Create(
                "<Officers><Officer><TypeID>OF1</TypeID><VoiceSet><Order/></VoiceSet></Officer></Officers>"
            );
            ContentPackEditorField field = catalog
                .Records[0]
                .GetFields()
                .Single(candidate => candidate.Group == "VoiceSet");

            field.SetImportedAsset("Pack/Assets/yes, commander.wav");

            Assert.AreEqual(ContentPackEditorMediaType.Audio, field.MediaType);
            XElement list = catalog.Records[0].Element.Element("VoiceSet").Element("Order");
            Assert.AreEqual(1, list.Elements().Count());
            Assert.AreEqual("Path", list.Elements().Single().Name.LocalName);
            Assert.AreEqual("Pack/Assets/yes, commander.wav", list.Elements().Single().Value);
        }

        /// <summary>
        /// Creates an incident intelligence list with one authored flag value.
        /// </summary>
        /// <param name="value">The flag value stored in the rules.</param>
        /// <returns>The editable intelligence list.</returns>
        private static ContentPackEditorField CreateIntelligenceField(string value) =>
            Create(
                $"<GameConfig><Uprising><IncidentIntelligence><PlanetIntelligenceCategory>{value}</PlanetIntelligenceCategory></IncidentIntelligence></Uprising></GameConfig>"
            )
                .Records[0]
                .GetFields()
                .Single(field => field.MemberName == "IncidentIntelligence");

        /// <summary>
        /// Creates a sector with two planets for coordinate-edit tests.
        /// </summary>
        /// <returns>The editable catalog.</returns>
        private static ContentPackEditorCatalog CreateMap()
        {
            return Create(
                "<PlanetSectors><PlanetSector><TypeID>SECTOR</TypeID><PositionX>100</PositionX><PositionY>50</PositionY><Planets><Planet><TypeID>ONE</TypeID><PositionX>105</PositionX><PositionY>57</PositionY></Planet><Planet><TypeID>TWO</TypeID><PositionX>120</PositionX><PositionY>59</PositionY></Planet></Planets></PlanetSector></PlanetSectors>"
            );
        }

        /// <summary>
        /// Creates an in-memory catalog without touching the filesystem.
        /// </summary>
        /// <param name="xml">The authored fixture document.</param>
        /// <returns>The editable catalog.</returns>
        private static ContentPackEditorCatalog Create(string xml) =>
            new(
                new ContentPackEditorDocument(
                    "Pack/Data/units.xml",
                    Path.Combine(Path.GetTempPath(), "source.xml"),
                    Path.Combine(Path.GetTempPath(), "target.xml"),
                    xml
                )
            );
    }
}
