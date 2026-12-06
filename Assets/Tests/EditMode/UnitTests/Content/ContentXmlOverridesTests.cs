using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentXmlOverridesTests
    {
        private string folder;

        [Test]
        public void Merge_SparseMountOverride_KeepsInheritedBatteryMembership()
        {
            const string baseline =
                "<CapitalShip><Components><Hardpoints>"
                + "<HardpointGroup GroupID='forward'><Hardpoint ComponentID='bow'><FacingDegrees>0</FacingDegrees></Hardpoint></HardpointGroup>"
                + "<HardpointGroup GroupID='aft'><Hardpoint ComponentID='stern'><FacingDegrees>180</FacingDegrees></Hardpoint></HardpointGroup>"
                + "</Hardpoints></Components></CapitalShip>";
            const string overlay =
                "<CapitalShip Inherit='true'><Components><Hardpoints>"
                + "<Hardpoint ComponentID='bow'><FacingDegrees>10</FacingDegrees></Hardpoint>"
                + "</Hardpoints></Components></CapitalShip>";

            XElement layout = XElement
                .Parse(ContentXmlOverrides.Merge(baseline, overlay))
                .Element("Components")
                .Element("Hardpoints");

            Assert.That(layout.Elements("Hardpoint"), Is.Empty);
            Assert.That(
                layout.Descendants("FacingDegrees").Select(element => (int)element),
                Is.EqualTo(new[] { 10, 180 })
            );
        }

        [Test]
        public void Merge_SparseWeaponBankOverride_MatchesTheGroupAndBankByID()
        {
            const string baseline =
                "<CapitalShip><Components><Hardpoints>"
                + "<HardpointGroup GroupID='aft'><Hardpoint ComponentID='stern'/></HardpointGroup>"
                + "<HardpointGroup GroupID='forward'><Hardpoint ComponentID='bow'>"
                + "<Banks><Bank BankID='ion'><WeaponType>IonCannon</WeaponType><Range>25</Range></Bank>"
                + "<Bank BankID='turbolaser'><WeaponType>Turbolaser</WeaponType><Range>20</Range>"
                + "<Projectile><Damage>5</Damage></Projectile></Bank></Banks>"
                + "</Hardpoint></HardpointGroup></Hardpoints></Components></CapitalShip>";
            const string overlay =
                "<CapitalShip Inherit='true'><Components><Hardpoints>"
                + "<HardpointGroup GroupID='forward'><Hardpoint ComponentID='bow'>"
                + "<Banks><Bank BankID='turbolaser'><Range>40</Range></Bank></Banks>"
                + "</Hardpoint></HardpointGroup></Hardpoints></Components></CapitalShip>";

            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                ContentXmlOverrides.Merge(baseline, overlay)
            );
            Hardpoint mount = ship.GetHardpoints().Single(item => item.ComponentID == "bow");
            WeaponData bank = mount.Banks.Single(item => item.BankID == "turbolaser");

            Assert.That(
                ship.GetHardpoints().Select(item => item.GroupID),
                Is.EqualTo(new[] { "aft", "forward" })
            );
            Assert.That(
                mount.Banks.Select(item => item.BankID),
                Is.EqualTo(new[] { "ion", "turbolaser" })
            );
            Assert.AreEqual(25d, mount.Banks[0].Range);
            Assert.AreEqual(40d, bank.Range);
            Assert.AreEqual(HardpointWeaponType.Turbolaser, bank.WeaponType);
            Assert.AreEqual(5d, bank.Projectile.Damage);
        }

        [Test]
        public void Update_OneGroupedBankEdit_WritesOnlyItsChangedSetting()
        {
            const string baseline =
                "<CapitalShip><Components><Hardpoints>"
                + "<HardpointGroup GroupID='forward'><Hardpoint ComponentID='bow'>"
                + "<Banks><Bank BankID='laser'><Range>20</Range><FiringSoundPaths><Path>Pack/Effects/laser</Path></FiringSoundPaths></Bank>"
                + "<Bank BankID='ion'><Range>30</Range></Bank></Banks>"
                + "</Hardpoint></HardpointGroup>"
                + "<HardpointGroup GroupID='aft'><Hardpoint ComponentID='stern'/></HardpointGroup>"
                + "</Hardpoints></Components></CapitalShip>";
            string edited = baseline.Replace("<Range>20</Range>", "<Range>40</Range>");

            string overlay = ContentXmlOverrides.Update(baseline, edited, null);
            XElement change = XElement.Parse(overlay);
            XElement group = change.Descendants("HardpointGroup").Single();
            XElement bank = group.Descendants("Bank").Single();

            Assert.AreEqual("forward", (string)group.Attribute("GroupID"));
            Assert.AreEqual("laser", (string)bank.Attribute("BankID"));
            Assert.AreEqual("Range", bank.Elements().Single().Name.LocalName);
            Assert.That(
                XNode.DeepEquals(
                    XElement.Parse(edited),
                    XElement.Parse(ContentXmlOverrides.Merge(baseline, overlay))
                ),
                Is.True
            );
        }

        [TestCase(1, 1)]
        [TestCase(1, 2)]
        [TestCase(2, 1)]
        [TestCase(1, 0)]
        public void Merge_WeaponBankListReplacement_UsesOnlyAuthoredBanks(
            int inheritedCount,
            int authoredCount
        )
        {
            string baseline =
                "<Hardpoint><Banks>"
                + string.Concat(
                    Enumerable
                        .Range(1, inheritedCount)
                        .Select(index =>
                            $"<Bank BankID='laser-{index}'><Range>20</Range><FiringSoundPaths><Path>Pack/Effects/laser</Path></FiringSoundPaths></Bank>"
                        )
                )
                + "</Banks></Hardpoint>";
            string overlay =
                "<Hardpoint Inherit='true'><Banks Inherit='false'>"
                + string.Concat(
                    Enumerable
                        .Range(1, authoredCount)
                        .Select(index => $"<Bank BankID='laser-{index}'><Range>40</Range></Bank>")
                )
                + "</Banks></Hardpoint>";

            XElement banks = XElement
                .Parse(ContentXmlOverrides.Merge(baseline, overlay))
                .Element("Banks");

            Assert.AreEqual(authoredCount, banks.Elements("Bank").Count());
            Assert.IsNull(banks.Attribute("Inherit"));
            Assert.That(
                banks.Elements("Bank").Select(bank => (int)bank.Element("Range")),
                Is.All.EqualTo(40)
            );
            Assert.IsEmpty(banks.Descendants("FiringSoundPaths"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Update_WeaponBankEdits_RoundTripMemberRemoval(bool replaceBanks)
        {
            const string baseline =
                "<Hardpoint><Banks><Bank BankID='laser'><Range>20</Range><FiringSoundPaths><Path>Pack/Effects/laser</Path></FiringSoundPaths>"
                + "<Projectile><Damage>5</Damage></Projectile></Bank></Banks></Hardpoint>";
            string effective = baseline
                .Replace("<Range>20</Range>", "<Range>40</Range>")
                .Replace(
                    "<FiringSoundPaths><Path>Pack/Effects/laser</Path></FiringSoundPaths>",
                    string.Empty
                );
            string previous = replaceBanks
                ? baseline
                    .Replace("<Hardpoint>", "<Hardpoint Inherit='true'>")
                    .Replace("<Banks>", "<Banks Inherit='false'>")
                : null;

            string overlay = ContentXmlOverrides.Update(baseline, effective, previous);
            XElement banks = XElement.Parse(overlay).Element("Banks");
            XElement bank = banks.Element("Bank");

            if (replaceBanks)
            {
                Assert.AreEqual(false, (bool?)banks.Attribute("Inherit"));
                Assert.IsNotNull(bank.Element("Projectile"));
            }
            else
            {
                Assert.IsNull(banks.Attribute("Inherit"));
                Assert.IsNull(bank.Element("Projectile"));
                Assert.AreEqual(true, (bool?)bank.Element("FiringSoundPaths").Attribute("Remove"));
            }
            Assert.AreEqual(40, (int)bank.Element("Range"));
            XElement merged = XElement.Parse(ContentXmlOverrides.Merge(baseline, overlay));
            Assert.That(XNode.DeepEquals(XElement.Parse(effective), merged), Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Update_MoveMountIntoOrOutOfGroup_RoundTripsMembership(bool grouped)
        {
            const string prefix = "<CapitalShip><Components><Hardpoints>";
            const string mount =
                "<Hardpoint ComponentID='bow'><FacingDegrees>0</FacingDegrees></Hardpoint>";
            const string suffix = "</Hardpoints></Components></CapitalShip>";
            string standalone = prefix + mount + suffix;
            string battery =
                prefix
                + "<HardpointGroup GroupID='forward'>"
                + mount
                + "</HardpointGroup>"
                + suffix;
            string baseline = grouped ? standalone : battery;
            string edited = grouped ? battery : standalone;

            string overlay = ContentXmlOverrides.Update(baseline, edited, null);
            string merged = ContentXmlOverrides.Merge(baseline, overlay);

            Assert.That(XNode.DeepEquals(XElement.Parse(merged), XElement.Parse(edited)), Is.True);
        }

        [Test]
        public void Merge_FighterEquipmentOverrides_ChangesInstalledEquipmentAcrossLayers()
        {
            const string baseline =
                "<Starfighter><MaximumVelocity X=\"0\" Y=\"0\" Z=\"8\" />"
                + "<Agility>5</Agility><Components><SublightEngine ComponentID=\"engine\" />"
                + "<ShieldGenerator ComponentID=\"shield\"><Capacity>4</Capacity></ShieldGenerator>"
                + "<Hyperdrive ComponentID=\"drive\"><Rating>60</Rating></Hyperdrive>"
                + "<Hardpoints><Hardpoint ComponentID=\"laser\" /></Hardpoints>"
                + "</Components></Starfighter>";
            const string equipment =
                "<Starfighter Inherit=\"true\"><MaximumVelocity Z=\"10\" /><Components>"
                + "<ShieldGenerator ComponentID=\"shield\"><Capacity>6</Capacity></ShieldGenerator>"
                + "<Hyperdrive ComponentID=\"drive\"><Rating>70</Rating></Hyperdrive>"
                + "</Components></Starfighter>";
            const string later =
                "<Starfighter Inherit=\"true\"><Agility>7</Agility><Components>"
                + "<Hyperdrive ComponentID=\"backup\"><Rating>140</Rating></Hyperdrive>"
                + "</Components></Starfighter>";

            string merged = ContentXmlOverrides.Merge(
                ContentXmlOverrides.Merge(baseline, equipment),
                later
            );
            Starfighter fighter = SerializationHelper.Deserialize<Starfighter>(merged);
            Assert.AreEqual(10, fighter.SublightSpeed);
            Assert.AreEqual(7, fighter.Agility);
            Assert.AreEqual(6, fighter.ShieldStrength);
            Assert.AreEqual(70, fighter.Hyperdrive);
            Assert.AreEqual(140, fighter.BackupHyperdrive);
            Assert.AreEqual("laser", fighter.GetHardpoints().Single().ComponentID);
        }

        [Test]
        public void Merge_CylinderDiameterOverride_KeepsTheInheritedHeight()
        {
            const string baseline =
                "<CapitalShip><MovementCollision><Cylinder><Diameter>8</Diameter>"
                + "<Height>3</Height></Cylinder></MovementCollision></CapitalShip>";
            const string overlay =
                "<CapitalShip Inherit=\"true\"><MovementCollision><Cylinder><Diameter>14</Diameter>"
                + "</Cylinder></MovementCollision></CapitalShip>";

            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                ContentXmlOverrides.Merge(baseline, overlay)
            );
            Assert.AreEqual(14, ship.MovementCollision.Cylinder.Diameter);
            Assert.AreEqual(3, ship.MovementCollision.Cylinder.Height);
        }

        [Test]
        public void Merge_ExplicitBox_ReplacesTheInheritedCollisionShape()
        {
            const string baseline =
                "<CapitalShip><MovementCollision><Cylinder><Diameter>16</Diameter>"
                + "<Height>2</Height></Cylinder></MovementCollision></CapitalShip>";
            const string overlay =
                "<CapitalShip Inherit=\"true\"><MovementCollision><Box>"
                + "<Center X=\"1\" Y=\"0\" Z=\"-2\" /><Size X=\"6\" Y=\"2\" Z=\"14\" />"
                + "</Box></MovementCollision></CapitalShip>";

            string merged = ContentXmlOverrides.Merge(baseline, overlay);
            XElement shape = XElement
                .Parse(merged)
                .Element("MovementCollision")
                .Elements()
                .Single();
            Assert.AreEqual("Box", shape.Name.LocalName);
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(merged);
            Assert.IsNull(ship.MovementCollision.Cylinder);
            Assert.AreEqual(14, ship.MovementCollision.Box.Size.Z);
        }

        [Test]
        public void Merge_CombatCues_ReplacesOrderedVariantsAndRetainsOtherCues()
        {
            const string baseline =
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                + "<SpaceCombat><SoundEffects>"
                + "<Cue Name=\"CapitalLaser\"><Paths><Path>laser-a</Path><Path>laser-b</Path></Paths></Cue>"
                + "<Cue Name=\"red-laser\"><Paths><Path>red-a</Path><Path>red-2</Path></Paths></Cue>"
                + "</SoundEffects><VoiceSet><Cue Name=\"FleetReady\"><Paths><Path>voice</Path></Paths></Cue>"
                + "</VoiceSet></SpaceCombat></FactionTheme></FactionThemes>";
            const string overlay =
                "<FactionThemes Inherit=\"true\"><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                + "<SpaceCombat><SoundEffects>"
                + "<Cue Name=\"red-laser\"><Paths><Path>red-b</Path></Paths></Cue>"
                + "</SoundEffects><VoiceSet>"
                + "<Cue Name=\"FleetReady\"><Paths><Path /><Path>new-voice</Path></Paths></Cue>"
                + "</VoiceSet></SpaceCombat></FactionTheme></FactionThemes>";

            FactionThemes themes = FactionThemes.Read(ContentXmlOverrides.Merge(baseline, overlay));
            SpaceCombatTheme theme = themes.Single().SpaceCombat;

            Assert.That(
                theme.SoundEffects.Select(cue => cue.Name),
                Is.EqualTo(new[] { "CapitalLaser", "red-laser" })
            );
            Assert.That(theme.SoundEffects[0].Variants, Is.EqualTo(new[] { "laser-a", "laser-b" }));
            Assert.That(theme.SoundEffects[1].Variants, Is.EqualTo(new[] { "red-b" }));
            Assert.That(theme.VoiceSet.Single().Name, Is.EqualTo("FleetReady"));
            Assert.That(theme.VoiceSet[0].Variants.Count, Is.EqualTo(2));
            Assert.That(theme.VoiceSet[0].Variants[0], Is.Null.Or.Empty);
            Assert.That(theme.VoiceSet[0].Variants[1], Is.EqualTo("new-voice"));
        }

        [Test]
        public void Merge_NamedCombatEffects_UpdatesOneEffect()
        {
            const string baseline =
                "<SpaceCombatTheme><Effects>"
                + "<Effect EffectID=\"ShieldHit\"><Size>2</Size></Effect>"
                + "<Effect EffectID=\"BlueExhaust\"><Size>1</Size></Effect>"
                + "</Effects></SpaceCombatTheme>";
            const string overlay =
                "<SpaceCombatTheme Inherit=\"true\"><Effects>"
                + "<Effect EffectID=\"ShieldHit\"><Size>3</Size></Effect>"
                + "</Effects></SpaceCombatTheme>";

            SpaceCombatTheme presentation = SerializationHelper.Deserialize<SpaceCombatTheme>(
                ContentXmlOverrides.Merge(baseline, overlay)
            );
            Assert.AreEqual(2, presentation.Effects.Count);
            Assert.AreEqual(
                3,
                presentation.Effects.Single(effect => effect.EffectID == "ShieldHit").Size
            );
            Assert.AreEqual(
                1,
                presentation.Effects.Single(effect => effect.EffectID == "BlueExhaust").Size
            );
            XElement canonical = XElement.Parse(SerializationHelper.Serialize(presentation));
            CollectionAssert.AreEqual(
                new[] { "ShieldHit", "BlueExhaust" },
                canonical
                    .Element("Effects")
                    .Elements("Effect")
                    .Select(effect => (string)effect.Attribute("EffectID"))
            );
        }

        /// <summary>
        /// Creates an isolated content root for layer-resolution checks.
        /// </summary>
        [SetUp]
        public void SetUp() =>
            folder = Path.Combine(
                Path.GetTempPath(),
                "content-overrides-" + Guid.NewGuid().ToString("N")
            );

        /// <summary>
        /// Removes the isolated content layers.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }

        [Test]
        public void Merge_IndependentScenarioRegistrations_KeepsBoth()
        {
            string baseline =
                "<ContentPack><ScenarioPaths><Path>standard.xml</Path></ScenarioPaths></ContentPack>";
            string first =
                "<ContentPack Inherit='true'><ScenarioPaths><Path>first.xml</Path></ScenarioPaths></ContentPack>";
            string second =
                "<ContentPack Inherit='true'><ScenarioPaths><Path>second.xml</Path></ScenarioPaths></ContentPack>";

            string result = ContentXmlOverrides.Merge(
                ContentXmlOverrides.Merge(baseline, first),
                second
            );

            Assert.That(
                ContentDefinitionSerializer
                    .DeserializeText<ContentPackDefinition>(result)
                    .ScenarioPaths,
                Is.EqualTo(new[] { "standard.xml", "first.xml", "second.xml" })
            );
        }

        [Test]
        public void Update_OneMessagePicture_WritesOnlyThatSettingAndIdentity()
        {
            string baseline = Messages(
                Report("arrived", "FleetArrived"),
                Report("report", "MissionReport")
            );
            XElement edited = XElement.Parse(baseline);
            edited
                .Elements()
                .First()
                .Element("BackgroundImage")
                .SetAttributeValue("Path", "custom.png");

            string authored = ContentXmlOverrides.Update(
                baseline,
                edited.ToString(),
                ContentXmlOverrides.Create(baseline)
            );

            Assert.IsTrue(ContentXmlOverrides.IsOverlay(authored));
            XElement saved = XElement.Parse(authored);
            Assert.AreEqual(1, saved.Elements().Count());
            Assert.AreEqual(
                "arrived",
                saved.Element("MessageDefinition").Element("InstanceID").Value
            );
            Assert.IsFalse(saved.Descendants("Body").Any());
            Assert.AreEqual(
                "custom.png",
                (string)saved.Descendants("BackgroundImage").Single().Attribute("Path")
            );
        }

        [Test]
        public void Merge_MessagePictureOverride_InheritsUpdatedTextAndNewReportTypes()
        {
            string baseline = Messages(
                Report("arrived", "FleetArrived"),
                Report("report", "MissionReport")
            );
            XElement edited = XElement.Parse(baseline);
            edited
                .Elements()
                .First()
                .Element("BackgroundImage")
                .SetAttributeValue("Path", "custom.png");
            string authored = ContentXmlOverrides.Update(
                baseline,
                edited.ToString(),
                ContentXmlOverrides.Create(baseline)
            );
            string updated = Messages(
                Report("arrived", "FleetArrived", "Updated arrival"),
                Report("report", "MissionReport", "Updated report"),
                Report("killed", "MissionReport", "Target killed")
            );

            XElement result = XElement.Parse(ContentXmlOverrides.Merge(updated, authored));

            Assert.AreEqual(3, result.Elements().Count());
            Assert.AreEqual("Updated arrival", result.Elements().First().Element("Body").Value);
            Assert.AreEqual(
                "custom.png",
                (string)result.Elements().First().Element("BackgroundImage").Attribute("Path")
            );
            Assert.AreEqual("Target killed", result.Elements().Last().Element("Body").Value);
        }

        [Test]
        public void Update_RemovedIdentifiedMessage_KeepsRemovalAndInheritsFutureAdditions()
        {
            string baseline = Messages(
                Report("arrived", "FleetArrived"),
                Report("report", "MissionReport")
            );
            string edited = Messages(Report("arrived", "FleetArrived"));

            string authored = ContentXmlOverrides.Update(
                baseline,
                edited,
                ContentXmlOverrides.Create(baseline)
            );
            XElement result = XElement.Parse(
                ContentXmlOverrides.Merge(
                    Messages(
                        Report("arrived", "FleetArrived"),
                        Report("report", "MissionReport"),
                        Report("new", "BlockadeDetected")
                    ),
                    authored
                )
            );

            Assert.IsTrue(ContentXmlOverrides.IsOverlay(authored));
            CollectionAssert.AreEqual(
                new[] { "arrived", "new" },
                result.Elements().Select(record => record.Element("InstanceID").Value)
            );
            Assert.AreEqual(
                "true",
                (string)XElement.Parse(authored).Element("MessageDefinition").Attribute("Remove")
            );
        }

        [Test]
        public void Reset_MessagePicture_PrunesTheOverrideAndRestoresInheritance()
        {
            string baseline = Messages(Report("arrived", "FleetArrived"));
            XElement edited = XElement.Parse(baseline);
            XElement picture = edited.Element("MessageDefinition").Element("BackgroundImage");
            picture.SetAttributeValue("Path", "custom.png");
            string authored = ContentXmlOverrides.Update(
                baseline,
                edited.ToString(),
                ContentXmlOverrides.Create(baseline)
            );
            Assert.IsTrue(ContentXmlOverrides.CanResetSetting(picture, "Path"));
            Assert.IsFalse(
                ContentXmlOverrides.CanResetSetting(
                    edited.Element("MessageDefinition").Element("InstanceID")
                )
            );

            string reset = ContentXmlOverrides.Reset(authored, picture, "Path");

            Assert.IsTrue(ContentXmlOverrides.IsEmpty(reset));
            Assert.AreEqual(baseline, ContentXmlOverrides.Merge(baseline, reset));
        }

        [Test]
        public void Update_ChangedMessageOutcome_KeepsIdentityAndLookupOrder()
        {
            string baseline = Messages(
                Report("first", "MissionReport"),
                Report("second", "MissionReport")
            );
            XElement edited = XElement.Parse(baseline);
            edited.Elements().First().SetElementValue("Outcome", "Failed");

            string authored = ContentXmlOverrides.Update(
                baseline,
                edited.ToString(),
                ContentXmlOverrides.Create(baseline)
            );
            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, authored));

            Assert.IsTrue(ContentXmlOverrides.IsOverlay(authored));
            CollectionAssert.AreEqual(
                new[] { "first", "second" },
                result.Elements().Select(record => record.Element("InstanceID").Value)
            );
            Assert.AreEqual("Failed", result.Elements().First().Element("Outcome").Value);
        }

        [Test]
        public void Update_InsertedMessage_PreservesItsPositionWithoutCopyingNeighbors()
        {
            string baseline = Messages(
                Report("first", "FleetArrived"),
                Report("last", "MissionReport")
            );
            string edited = Messages(
                Report("first", "FleetArrived"),
                Report("inserted", "BlockadeDetected"),
                Report("last", "MissionReport")
            );

            string authored = ContentXmlOverrides.Update(
                baseline,
                edited,
                ContentXmlOverrides.Create(baseline)
            );
            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, authored));

            Assert.IsTrue(ContentXmlOverrides.IsOverlay(authored));
            CollectionAssert.AreEqual(
                new[] { "first", "inserted", "last" },
                result.Elements().Select(record => record.Element("InstanceID").Value)
            );
            XElement anchor = XElement
                .Parse(authored)
                .Elements()
                .Single(record => (string)record.Element("InstanceID") == "last");
            Assert.AreEqual(1, anchor.Elements().Count());
        }

        [Test]
        public void Merge_RemovedInsertionAnchor_DoesNotCreateAnIncompleteReport()
        {
            string baseline = Messages(
                Report("first", "FleetArrived"),
                Report("last", "MissionReport")
            );
            string edited = Messages(
                Report("first", "FleetArrived"),
                Report("inserted", "BlockadeDetected"),
                Report("last", "MissionReport")
            );
            string authored = ContentXmlOverrides.Update(
                baseline,
                edited,
                ContentXmlOverrides.Create(baseline)
            );

            XElement result = XElement.Parse(
                ContentXmlOverrides.Merge(Messages(Report("first", "FleetArrived")), authored)
            );

            CollectionAssert.AreEqual(
                new[] { "first", "inserted" },
                result.Elements().Select(record => record.Element("InstanceID").Value)
            );
        }

        [Test]
        public void Update_ReorderedMessages_PreservesExplicitReplacementOrder()
        {
            string baseline = Messages(
                Report("first", "FleetArrived"),
                Report("last", "MissionReport")
            );
            string edited = Messages(
                Report("last", "MissionReport"),
                Report("first", "FleetArrived")
            );

            string authored = ContentXmlOverrides.Update(
                baseline,
                edited,
                ContentXmlOverrides.Create(baseline)
            );

            Assert.IsFalse(ContentXmlOverrides.IsOverlay(authored));
            Assert.IsTrue(XNode.DeepEquals(XElement.Parse(edited), XElement.Parse(authored)));
        }

        [Test]
        public void Merge_AnonymousOverlayAboveIdentifiedMessages_PreservesCompleteReplacement()
        {
            string baseline = Messages(
                Report("first", "FleetArrived"),
                Report("last", "MissionReport")
            );
            string authored =
                "<MessageDefinitions Inherit='true'><MessageDefinition><ResultType>FleetDestroyed</ResultType><Body>Local</Body></MessageDefinition></MessageDefinitions>";

            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, authored));

            Assert.AreEqual(1, result.Elements().Count());
            Assert.AreEqual(
                "FleetDestroyed",
                result.Element("MessageDefinition").Element("ResultType").Value
            );
            Assert.IsFalse(result.Descendants("InstanceID").Any());
        }

        [Test]
        public void Update_MessageLosesItsIdentity_PreservesCompleteReplacement()
        {
            string baseline = Messages(Report("first", "FleetArrived"));
            XElement edited = XElement.Parse(baseline);
            edited.Element("MessageDefinition").Element("InstanceID").Remove();

            string authored = ContentXmlOverrides.Update(
                baseline,
                edited.ToString(),
                ContentXmlOverrides.Create(baseline)
            );

            Assert.IsFalse(ContentXmlOverrides.IsOverlay(authored));
            Assert.IsFalse(XElement.Parse(authored).Descendants("InstanceID").Any());
        }

        [Test]
        public void Load_LegacyMessageReplacement_DoesNotReintroduceOmittedDefinitions()
        {
            string baseline = WriteLayer(
                "Base",
                Messages(Report("first", "FleetArrived"), Report("new", "MissionReport"))
            );
            string authored =
                "<MessageDefinitions><MessageDefinition><ResultType>FleetArrived</ResultType><Body>Local</Body></MessageDefinition></MessageDefinitions>";
            string local = WriteLayer("Local", authored);
            ContentFileResolver resolver = new(
                folder,
                local,
                fallbackPackRootPaths: new[] { baseline }
            );

            string result = ContentXmlOverrides.Load(resolver, "Pack/theme.xml");

            Assert.AreEqual(authored, result);
        }

        [Test]
        public void Merge_OneFactionSetting_PreservesOtherSettingsAndFactions()
        {
            string baseline =
                "<FactionThemes><FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID><FactionPrimaryColorHex>green</FactionPrimaryColorHex><IntroCutscenePath>intro</IntroCutscenePath></FactionTheme><FactionTheme><FactionInstanceID>FNALL1</FactionInstanceID><FactionPrimaryColorHex>red</FactionPrimaryColorHex></FactionTheme></FactionThemes>";
            string overlay =
                "<FactionThemes Inherit='true'><FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID><FactionPrimaryColorHex>blue</FactionPrimaryColorHex></FactionTheme></FactionThemes>";
            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, overlay));
            Assert.AreEqual(2, result.Elements().Count());
            Assert.AreEqual(
                "intro",
                result.Element("FactionTheme").Element("IntroCutscenePath").Value
            );
            Assert.AreEqual(
                "blue",
                result.Element("FactionTheme").Element("FactionPrimaryColorHex").Value
            );
            Assert.IsNull(result.Attribute("Inherit"));
        }

        [Test]
        public void Merge_ExplicitFalseZeroAndEmpty_PreservesAuthoredValues()
        {
            string baseline =
                "<FactionTheme><UseUpperButtonLayout>true</UseUpperButtonLayout><IntroCutscenePath>intro</IntroCutscenePath><WindowTitleTheme><Height>10</Height></WindowTitleTheme></FactionTheme>";
            string overlay =
                "<FactionTheme Inherit='true'><UseUpperButtonLayout>false</UseUpperButtonLayout><IntroCutscenePath/><WindowTitleTheme><Height>0</Height></WindowTitleTheme></FactionTheme>";
            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, overlay));
            Assert.AreEqual("false", result.Element("UseUpperButtonLayout").Value);
            Assert.AreEqual(string.Empty, result.Element("IntroCutscenePath").Value);
            Assert.AreEqual("0", result.Element("WindowTitleTheme").Element("Height").Value);
        }

        [Test]
        public void Merge_EmptyRankList_ClearsInheritedList()
        {
            string baseline =
                "<Officers><Officer><TypeID>one</TypeID><AllowedRanks><OfficerRank>Admiral</OfficerRank></AllowedRanks></Officer></Officers>";
            string overlay =
                "<Officers Inherit='true'><Officer><TypeID>one</TypeID><AllowedRanks/></Officer></Officers>";
            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, overlay));
            Assert.IsEmpty(result.Element("Officer").Element("AllowedRanks").Elements());
        }

        [Test]
        public void Merge_ActionList_ReplacesOrderedActionsWithoutMergingVariableKeys()
        {
            string baseline =
                "<GameEvents><GameEvent><InstanceID>one</InstanceID><Actions><SetEventVariable><Key>old</Key><Operand>1</Operand></SetEventVariable></Actions></GameEvent></GameEvents>";
            string overlay =
                "<GameEvents Inherit='true'><GameEvent><InstanceID>one</InstanceID><Actions><SetEventVariable><Key>new</Key><Operand>2</Operand></SetEventVariable></Actions></GameEvent></GameEvents>";
            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, overlay));
            XElement actions = result.Element("GameEvent").Element("Actions");
            Assert.AreEqual(1, actions.Elements().Count());
            Assert.AreEqual("new", actions.Element("SetEventVariable").Element("Key").Value);
        }

        [Test]
        public void Update_OneDisplayedEdit_OmitsUnchangedInheritedMembers()
        {
            string baseline =
                "<FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID><FactionPrimaryColorHex>green</FactionPrimaryColorHex><IntroCutscenePath>intro</IntroCutscenePath></FactionTheme>";
            string edited = baseline.Replace("green", "blue");
            XElement result = XElement.Parse(
                ContentXmlOverrides.Update(baseline, edited, ContentXmlOverrides.Create(baseline))
            );
            Assert.IsNull(result.Element("IntroCutscenePath"));
            Assert.AreEqual("blue", result.Element("FactionPrimaryColorHex").Value);
        }

        [Test]
        public void Update_PreviouslyPinnedDefault_KeepsExplicitOverride()
        {
            string baseline =
                "<FactionTheme><UseUpperButtonLayout>false</UseUpperButtonLayout><FactionPrimaryColorHex>green</FactionPrimaryColorHex></FactionTheme>";
            string authored =
                "<FactionTheme Inherit='true'><UseUpperButtonLayout>false</UseUpperButtonLayout></FactionTheme>";
            XElement result = XElement.Parse(
                ContentXmlOverrides.Update(baseline, baseline.Replace("green", "blue"), authored)
            );
            Assert.AreEqual("false", result.Element("UseUpperButtonLayout").Value);
        }

        [Test]
        public void Update_RemovedRecord_DoesNotResurrectInheritedRecord()
        {
            string baseline =
                "<Officers><Officer><TypeID>one</TypeID><DisplayName>One</DisplayName></Officer><Officer><TypeID>two</TypeID><DisplayName>Two</DisplayName></Officer></Officers>";
            string edited =
                "<Officers><Officer><TypeID>two</TypeID><DisplayName>Two</DisplayName></Officer></Officers>";
            string authored = ContentXmlOverrides.Update(
                baseline,
                edited,
                ContentXmlOverrides.Create(baseline)
            );
            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, authored));
            Assert.AreEqual(1, result.Elements().Count());
            Assert.AreEqual("two", result.Element("Officer").Element("TypeID").Value);
        }

        [Test]
        public void Reset_OneOverride_PreservesOtherOverrides()
        {
            string baseline =
                "<FactionTheme><UseUpperButtonLayout>true</UseUpperButtonLayout><FactionPrimaryColorHex>green</FactionPrimaryColorHex></FactionTheme>";
            string authored =
                "<FactionTheme Inherit='true'><UseUpperButtonLayout>false</UseUpperButtonLayout><FactionPrimaryColorHex>blue</FactionPrimaryColorHex></FactionTheme>";
            XElement effective = XElement.Parse(ContentXmlOverrides.Merge(baseline, authored));
            string reset = ContentXmlOverrides.Reset(
                authored,
                effective.Element("UseUpperButtonLayout")
            );
            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, reset));
            Assert.AreEqual("true", result.Element("UseUpperButtonLayout").Value);
            Assert.AreEqual("blue", result.Element("FactionPrimaryColorHex").Value);
        }

        [Test]
        public void Merge_MissingInheritedDocument_RejectsOverlay()
        {
            Assert.Throws<InvalidDataException>(() =>
                ContentXmlOverrides.Merge(null, "<FactionTheme Inherit='true'/>")
            );
        }

        [Test]
        public void Merge_EmptyOverlayWithDifferentRoot_RejectsOverlay()
        {
            Assert.Throws<InvalidDataException>(() =>
                ContentXmlOverrides.Merge("<Officers/>", "<Buildings Inherit='true'/>")
            );
        }

        [Test]
        public void Merge_AliasedSetting_OverridesTheSamePersistedMember()
        {
            string baseline =
                "<ReadAliasItem><Name>base</Name><CurrentValue>1</CurrentValue></ReadAliasItem>";
            string overlay =
                "<ReadAliasItem Inherit='true'><LegacyValue>2</LegacyValue></ReadAliasItem>";
            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, overlay));
            Assert.AreEqual("2", (string)result.Element("CurrentValue"));
            Assert.IsNull(result.Element("LegacyValue"));
        }

        [Test]
        public void Load_MultipleInheritedPacks_AppliesOverridesInLayerOrder()
        {
            string baseline = WriteLayer(
                "Base",
                "<FactionTheme><UseUpperButtonLayout>true</UseUpperButtonLayout><FactionPrimaryColorHex>red</FactionPrimaryColorHex></FactionTheme>"
            );
            string middle = WriteLayer(
                "Middle",
                "<FactionTheme Inherit='true'><FactionPrimaryColorHex>blue</FactionPrimaryColorHex></FactionTheme>"
            );
            string local = WriteLayer(
                "Local",
                "<FactionTheme Inherit='true'><UseUpperButtonLayout>false</UseUpperButtonLayout></FactionTheme>"
            );
            ContentFileResolver resolver = new ContentFileResolver(
                folder,
                local,
                fallbackPackRootPaths: new[] { middle, baseline }
            );

            XElement result = XElement.Parse(ContentXmlOverrides.Load(resolver, "Pack/theme.xml"));

            Assert.AreEqual("blue", (string)result.Element("FactionPrimaryColorHex"));
            Assert.AreEqual("false", (string)result.Element("UseUpperButtonLayout"));
        }

        [Test]
        public void Load_FullReplacement_DoesNotReadMalformedOverriddenBase()
        {
            string baseline = WriteLayer("Base", "malformed hidden XML");
            string replacement =
                "<FactionTheme><FactionPrimaryColorHex>blue</FactionPrimaryColorHex></FactionTheme>";
            string local = WriteLayer("Local", replacement);
            ContentFileResolver resolver = new ContentFileResolver(
                folder,
                local,
                fallbackPackRootPaths: new[] { baseline }
            );

            Assert.AreEqual(replacement, ContentXmlOverrides.Load(resolver, "Pack/theme.xml"));
        }

        [Test]
        public void Update_RemovedAttribute_PreservesItsAbsenceAfterMerge()
        {
            string baseline =
                "<GameEvents><GameEvent MaximumActivations='1'><InstanceID>one</InstanceID></GameEvent></GameEvents>";
            string edited =
                "<GameEvents><GameEvent><InstanceID>one</InstanceID></GameEvent></GameEvents>";
            string authored = ContentXmlOverrides.Update(
                baseline,
                edited,
                ContentXmlOverrides.Create(baseline)
            );

            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, authored));

            Assert.IsNull(result.Element("GameEvent").Attribute("MaximumActivations"));
            Assert.IsNull(result.Element("GameEvent").Attribute("RemoveAttributes"));
        }

        [Test]
        public void Reset_RemovedAttribute_RestoresTheInheritedValue()
        {
            XElement baseline = XElement.Parse(
                "<GameEvents><GameEvent MaximumActivations='1'><InstanceID>one</InstanceID></GameEvent></GameEvents>"
            );
            string authored =
                "<GameEvents Inherit='true'><GameEvent RemoveAttributes='MaximumActivations'><InstanceID>one</InstanceID></GameEvent></GameEvents>";
            string reset = ContentXmlOverrides.Reset(
                authored,
                baseline.Element("GameEvent"),
                "MaximumActivations"
            );

            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline.ToString(), reset));

            Assert.AreEqual(
                "1",
                (string)result.Element("GameEvent").Attribute("MaximumActivations")
            );
        }

        [Test]
        public void Update_RemovedRecordAlsoMissingFromBase_PreservesExplicitDeletion()
        {
            string previous =
                "<Officers Inherit='true'><Officer Remove='true'><TypeID>one</TypeID></Officer></Officers>";
            string authored = ContentXmlOverrides.Update("<Officers/>", "<Officers/>", previous);

            XElement result = XElement.Parse(
                ContentXmlOverrides.Merge(
                    "<Officers><Officer><TypeID>one</TypeID><DisplayName>Restored</DisplayName></Officer></Officers>",
                    authored
                )
            );

            Assert.IsEmpty(result.Elements());
        }

        [Test]
        public void Merge_SingleAnonymousRootRecord_ReplacesTheCollection()
        {
            string baseline =
                "<MessageDefinitions><MessageDefinition><ResultType>FleetArrived</ResultType><Subject>Old</Subject><Body>Old body</Body></MessageDefinition></MessageDefinitions>";
            string overlay =
                "<MessageDefinitions Inherit='true'><MessageDefinition><ResultType>FleetDestroyed</ResultType><Subject>New</Subject></MessageDefinition></MessageDefinitions>";

            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, overlay));

            Assert.AreEqual(
                "FleetDestroyed",
                (string)result.Element("MessageDefinition").Element("ResultType")
            );
            Assert.IsNull(result.Element("MessageDefinition").Element("Body"));
        }

        [Test]
        public void Update_RemovingLastAnonymousRootRecord_WritesAnEmptyReplacement()
        {
            string baseline =
                "<MessageDefinitions><MessageDefinition><ResultType>FleetArrived</ResultType><Subject>Old</Subject></MessageDefinition></MessageDefinitions>";

            string authored = ContentXmlOverrides.Update(
                baseline,
                "<MessageDefinitions/>",
                ContentXmlOverrides.Create(baseline)
            );

            Assert.IsFalse(ContentXmlOverrides.IsOverlay(authored));
            Assert.IsEmpty(XElement.Parse(authored).Elements());
        }

        [Test]
        public void Merge_EmptyIdentifiedCollection_DoesNotCreateRemovedRecords()
        {
            string resolved = ContentXmlOverrides.Merge(
                "<FactionThemes/>",
                "<FactionThemes Inherit='true'><FactionTheme Remove='true'><FactionInstanceID>FNEMP1</FactionInstanceID></FactionTheme></FactionThemes>"
            );
            Assert.IsEmpty(XElement.Parse(resolved).Elements());
        }

        [Test]
        public void Update_EmptyIdentifiedCollection_PreservesRecordRemovalIntent()
        {
            string previous =
                "<FactionThemes Inherit='true'><FactionTheme Remove='true'><FactionInstanceID>FNEMP1</FactionInstanceID></FactionTheme></FactionThemes>";
            string updated = ContentXmlOverrides.Update(
                "<FactionThemes/>",
                "<FactionThemes/>",
                previous
            );
            Assert.AreEqual(
                "true",
                (string)XElement.Parse(updated).Element("FactionTheme")?.Attribute("Remove")
            );
        }

        [Test]
        public void Load_RulesOverlayAboveLegacySparseRules_InheritsDefaultsBeforeApplyingRemovals()
        {
            string inherited = WriteLayer(
                "Base",
                "<GameConfig><Movement><DistanceDivisor>7</DistanceDivisor></Movement></GameConfig>"
            );
            string local = WriteLayer(
                "Local",
                "<GameConfig Inherit='true'><DifficultyModifiers Remove='true'/></GameConfig>"
            );
            ContentFileResolver resolver = new ContentFileResolver(
                folder,
                local,
                fallbackPackRootPaths: new[] { inherited }
            );
            XElement resolved = XElement.Parse(
                ContentXmlOverrides.Load(
                    resolver,
                    "Pack/theme.xml",
                    "<GameConfig><Movement><DistanceDivisor>5</DistanceDivisor></Movement><Research><BaseResearchPoints>1</BaseResearchPoints></Research><DifficultyModifiers/></GameConfig>"
                )
            );
            Assert.AreEqual("7", resolved.Element("Movement").Element("DistanceDivisor").Value);
            Assert.AreEqual("1", resolved.Element("Research").Element("BaseResearchPoints").Value);
            Assert.IsNull(resolved.Element("DifficultyModifiers"));
        }

        [TestCase("Officer", "TypeID")]
        [TestCase("Planet", "InstanceID")]
        [TestCase("FactionTheme", "FactionInstanceID")]
        [TestCase("Entry", "Key")]
        public void CanResetSetting_OverlaySelector_DisallowsIndependentInheritance(
            string record,
            string member
        )
        {
            XElement xml = XElement.Parse(
                "<Records><"
                    + record
                    + "><"
                    + member
                    + ">one</"
                    + member
                    + "></"
                    + record
                    + "></Records>"
            );
            Assert.IsFalse(
                ContentXmlOverrides.CanResetSetting(xml.Element(record).Element(member))
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Reset_OverlaySelector_RejectsRemovingTheSelector(bool attribute)
        {
            XElement xml = XElement.Parse(
                attribute
                    ? "<OfficerTraits><Trait ID='one'><PersonnelTravelTimePercent>80</PersonnelTravelTimePercent></Trait></OfficerTraits>"
                    : "<FactionThemes><FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID><FactionPrimaryColorHex>blue</FactionPrimaryColorHex></FactionTheme></FactionThemes>"
            );
            XElement member = attribute
                ? xml.Element("Trait")
                : xml.Element("FactionTheme").Element("FactionInstanceID");
            Assert.Throws<InvalidOperationException>(() =>
                ContentXmlOverrides.Reset(xml.ToString(), member, attribute ? "ID" : null)
            );
        }

        [Test]
        public void CanResetSetting_CompositeKeyMember_DisallowsPartialSelectorReset()
        {
            XElement xml = XElement.Parse(
                "<Entries><Entry><Key><HardpointWeaponType>Turbolaser</HardpointWeaponType></Key><Value>40</Value></Entry></Entries>"
            );
            Assert.IsFalse(
                ContentXmlOverrides.CanResetSetting(xml.Descendants("HardpointWeaponType").Single())
            );
        }

        [Test]
        public void Reset_MissingSetting_PreservesTheAuthoredOverlay()
        {
            string overlay = "<FactionThemes Inherit='true'/>";
            Assert.AreEqual(overlay, ContentXmlOverrides.Reset(overlay, null));
        }

        [Test]
        public void IsOverridden_MissingSetting_ReturnsFalse()
        {
            Assert.IsFalse(
                ContentXmlOverrides.IsOverridden("<FactionThemes Inherit='true'/>", null)
            );
        }

        /// <summary>
        /// Builds an identified report with separate editable text and image settings.
        /// </summary>
        /// <param name="id">The stable message identity.</param>
        /// <param name="result">The existing runtime result selector.</param>
        /// <param name="body">The report text.</param>
        /// <returns>The complete report definition.</returns>
        private static XElement Report(string id, string result, string body = "Inherited body") =>
            new(
                "MessageDefinition",
                new XElement("InstanceID", id),
                new XElement("ResultType", result),
                new XElement("Body", body),
                new XElement("BackgroundImage", new XAttribute("Path", "base.png"))
            );

        /// <summary>
        /// Wraps report definitions in their serialized collection.
        /// </summary>
        /// <param name="reports">The definitions in authored lookup order.</param>
        /// <returns>The complete message document.</returns>
        private static string Messages(params XElement[] reports) =>
            new XElement("MessageDefinitions", reports).ToString();

        /// <summary>
        /// Writes one isolated layer without installing a global content selection.
        /// </summary>
        /// <param name="name">The layer name.</param>
        /// <param name="xml">The layer's authored XML.</param>
        /// <returns>The layer root.</returns>
        private string WriteLayer(string name, string xml)
        {
            string root = Path.Combine(folder, name);
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "theme.xml"), xml);
            return root;
        }
    }
}
