using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentXmlOverridesTests
    {
        private const string _shipWithBanks =
            "<CapitalShips><CapitalShip><TypeID>frigate</TypeID><Components>"
            + "<Hardpoints><Hardpoint ComponentID='turret'><Banks>"
            + "<Bank BankID='short'><Projectile><Damage>3</Damage></Projectile></Bank>"
            + "<Bank BankID='long'><Projectile><Damage>9</Damage></Projectile></Bank>"
            + "</Banks></Hardpoint></Hardpoints></Components></CapitalShip></CapitalShips>";

        private string folder;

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
        public void Merge_InterfaceLayers_UpdatesByControlIdAndPreservesUnrelatedLayers()
        {
            const string baseline =
                "<ContentPack><InterfaceLayers>"
                + "<InterfaceLayer ID='Info'><Order>1</Order></InterfaceLayer>"
                + "<InterfaceLayer ID='Close'><Order>2</Order></InterfaceLayer>"
                + "</InterfaceLayers></ContentPack>";
            const string overlay =
                "<ContentPack Inherit='true'><InterfaceLayers>"
                + "<InterfaceLayer ID='Close'><Order>4</Order></InterfaceLayer>"
                + "</InterfaceLayers></ContentPack>";

            var order = XElement
                .Parse(ContentXmlOverrides.Merge(baseline, overlay))
                .Descendants("InterfaceLayer")
                .Select(layer => ((string)layer.Attribute("ID"), (int)layer.Element("Order")));

            Assert.That(order, Is.EquivalentTo(new[] { ("Info", 1), ("Close", 4) }));
        }

        /// <summary>
        /// Preserves the control identity when saving and reloading a single size edit.
        /// </summary>
        [Test]
        public void Update_MainMenuControlSize_RoundTripsOnlyTheEditedControl()
        {
            const string baseline =
                "<ContentPack><MainMenuLayout>"
                + "<Control ID='LeftFactionLaunchButton'><Size><Width>211</Width></Size></Control>"
                + "<Control ID='RightFactionLaunchButton'><Size><Height>120</Height></Size></Control>"
                + "</MainMenuLayout></ContentPack>";
            string edited = baseline.Replace("<Height>120</Height>", "<Height>137</Height>");
            string overlay = ContentXmlOverrides.Update(
                baseline,
                edited,
                ContentXmlOverrides.Create(baseline)
            );

            XElement authoredControl = XElement.Parse(overlay).Descendants("Control").Single();
            Assert.AreEqual("RightFactionLaunchButton", (string)authoredControl.Attribute("ID"));
            MainMenuLayout layout = ContentDefinitionSerializer
                .DeserializeText<ContentPackDefinition>(
                    ContentXmlOverrides.Merge(baseline, overlay)
                )
                .MainMenuLayout;
            Assert.AreEqual(2, layout.Controls.Count);
            Assert.AreEqual(211, layout.FindControl("LeftFactionLaunchButton").Size.Width);
            Assert.AreEqual(137, layout.FindControl("RightFactionLaunchButton").Size.Height);
        }

        /// <summary>
        /// Keeps independently authored control sizes when loading two mods in either order.
        /// </summary>
        /// <param name="leftFirst">Whether to apply the left button mod first.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void Merge_IndependentMainMenuControlSizes_KeepsBothControls(bool leftFirst)
        {
            const string baseline = "<ContentPack />";
            const string left =
                "<ContentPack Inherit='true'><MainMenuLayout>"
                + "<Control ID='LeftFactionLaunchButton'><Size><Width>211</Width></Size></Control>"
                + "</MainMenuLayout></ContentPack>";
            const string right =
                "<ContentPack Inherit='true'><MainMenuLayout>"
                + "<Control ID='RightFactionLaunchButton'><Size><Height>137</Height></Size></Control>"
                + "</MainMenuLayout></ContentPack>";

            string merged = leftFirst
                ? ContentXmlOverrides.Merge(ContentXmlOverrides.Merge(baseline, left), right)
                : ContentXmlOverrides.Merge(ContentXmlOverrides.Merge(baseline, right), left);
            MainMenuLayout layout = ContentDefinitionSerializer
                .DeserializeText<ContentPackDefinition>(merged)
                .MainMenuLayout;

            Assert.AreEqual(2, layout.Controls.Count);
            Assert.AreEqual(211, layout.FindControl("LeftFactionLaunchButton").Size.Width);
            Assert.AreEqual(137, layout.FindControl("RightFactionLaunchButton").Size.Height);
        }

        [Test]
        public void Merge_HardpointOverride_MatchesComponentID()
        {
            const string baseline =
                "<CapitalShip><Components><Hardpoints>"
                + "<Hardpoint ComponentID='bow'><FacingDegrees>0</FacingDegrees></Hardpoint>"
                + "<Hardpoint ComponentID='stern'><FacingDegrees>180</FacingDegrees></Hardpoint>"
                + "</Hardpoints></Components></CapitalShip>";
            const string overlay =
                "<CapitalShip Inherit='true'><Components><Hardpoints>"
                + "<Hardpoint ComponentID='stern'><FacingDegrees>160</FacingDegrees></Hardpoint>"
                + "</Hardpoints></Components></CapitalShip>";

            XElement[] mounts = XElement
                .Parse(ContentXmlOverrides.Merge(baseline, overlay))
                .Descendants("Hardpoint")
                .ToArray();

            Assert.That(
                mounts.Select(mount => (string)mount.Attribute("ComponentID")),
                Is.EqualTo(new[] { "bow", "stern" })
            );
            Assert.That(
                mounts.Select(mount => (float)mount.Element("FacingDegrees")),
                Is.EqualTo(new[] { 0, 160 })
            );
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Update_AddedHardpoint_PreservesInheritedRatingsAndOrder(int index)
        {
            const string baseline =
                "<CapitalShip><TypeID>ship</TypeID><Components><Hardpoints>"
                + "<Hardpoint ComponentID='aft'><Health>7</Health></Hardpoint>"
                + "<Hardpoint ComponentID='a'><Health>8</Health></Hardpoint>"
                + "<Hardpoint ComponentID='b'><Health>9</Health></Hardpoint>"
                + "</Hardpoints></Components></CapitalShip>";
            XElement edited = XElement.Parse(baseline);
            XElement collection = edited.Descendants("Hardpoints").Single();
            XElement added = XElement.Parse(
                "<Hardpoint ComponentID='extra'><Health>11</Health></Hardpoint>"
            );
            if (index == collection.Elements().Count())
                collection.Add(added);
            else
                collection.Elements().ElementAt(index).AddBeforeSelf(added);

            string overlay = ContentXmlOverrides.Update(baseline, edited.ToString(), null);
            XElement patched = XElement.Parse(baseline);
            patched.Descendants("Health").First().SetValue(19);
            XElement merged = XElement.Parse(
                ContentXmlOverrides.Merge(patched.ToString(), overlay)
            );

            Assert.That(
                XElement.Parse(overlay).Descendants("Health").Select(value => (int)value),
                Is.EqualTo(new[] { 11 })
            );
            Assert.That(
                merged
                    .Descendants("Hardpoint")
                    .Select(mount => (string)mount.Attribute("ComponentID")),
                Is.EqualTo(
                    edited
                        .Descendants("Hardpoint")
                        .Select(mount => (string)mount.Attribute("ComponentID"))
                )
            );
            Assert.That((int)merged.Descendants("Health").First(), Is.EqualTo(19));
        }

        [TestCase("DockingPort")]
        [TestCase("GravityWellGenerator")]
        public void Update_UnnamedPart_UsesItsElementNameAndKeepsNamedSiblings(string kind)
        {
            string baseline =
                "<CapitalShip><TypeID>ship</TypeID><Components>"
                + $"<{kind} ComponentID='other'><Health>50</Health></{kind}>"
                + $"<{kind}><Health>10</Health></{kind}>"
                + "</Components></CapitalShip>";
            XElement edited = XElement.Parse(baseline);
            XElement unnamed = edited.Descendants(kind).Last();
            unnamed.Element("Health").SetValue(30);
            unnamed.Add(new XElement("Targetable", true));

            string overlay = ContentXmlOverrides.Update(baseline, edited.ToString(), null);
            XElement part = XElement.Parse(overlay).Descendants(kind).Single();
            Assert.That(part.Attribute("ComponentID"), Is.Null);
            XElement merged = XElement.Parse(ContentXmlOverrides.Merge(baseline, overlay));
            Assert.That(
                merged.Descendants("Health").Select(value => (int)value),
                Is.EqualTo(new[] { 50, 30 })
            );
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(merged.ToString());
            Assert.DoesNotThrow(() => TestGameData.Create(capitalShips: new[] { ship }));
        }

        [Test]
        public void Update_BayPosition_InheritsTheRestOfTheBay()
        {
            const string baseline =
                "<CapitalShip><TypeID>ship</TypeID><Components>"
                + "<StarfighterBay ComponentID='bay'><Capacity>8</Capacity>"
                + "<Position X='0' Y='-2.5' Z='5'/></StarfighterBay>"
                + "</Components></CapitalShip>";
            XElement edited = XElement.Parse(baseline);
            edited.Descendants("Position").Single().SetAttributeValue("Z", 7);

            string overlay = ContentXmlOverrides.Update(baseline, edited.ToString(), null);
            Assert.That(XElement.Parse(overlay).Descendants("Capacity"), Is.Empty);
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                ContentXmlOverrides.Merge(baseline, overlay)
            );
            Assert.That(ship.StarfighterBay.Capacity, Is.EqualTo(8));
            Assert.That(
                ship.StarfighterBay.Position,
                Is.EqualTo(new System.Numerics.Vector3(0, -2.5f, 7))
            );
        }

        [TestCase(
            "<Hardpoints><Hardpoint ComponentID='aft'/><Hardpoint ComponentID='aft'/></Hardpoints>",
            "ComponentID 'aft'"
        )]
        [TestCase(
            "<Hardpoints><Hardpoint ComponentID='turret'><Banks><Bank BankID='short'/><Bank BankID='short'/></Banks></Hardpoint></Hardpoints>",
            "BankID 'short'"
        )]
        [TestCase(
            "<DockingPort ComponentID='port'/><DockingPort ComponentID='port'/>",
            "ComponentID 'port'"
        )]
        [TestCase(
            "<StarfighterBay ComponentID='bay'><LaunchPaths><FlightPath/><FlightPath/></LaunchPaths></StarfighterBay>",
            "Name '' on FlightPath"
        )]
        public void Merge_DuplicateSelectorsInOneLayer_RejectsTheLayer(
            string components,
            string error
        )
        {
            string overlay =
                "<CapitalShips Inherit='true'><CapitalShip><TypeID>frigate</TypeID><Components>"
                + components
                + "</Components></CapitalShip></CapitalShips>";
            Assert.That(
                () => ContentXmlOverrides.Merge(_shipWithBanks, overlay),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains(error)
            );
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void Update_AddedBank_InheritsOtherBanksInTheirAuthoredOrder(int index)
        {
            XElement edited = XElement.Parse(_shipWithBanks);
            XElement banks = edited.Descendants("Banks").Single();
            XElement extra = new XElement("Bank", new XAttribute("BankID", "extra"));
            if (index == 2)
                banks.Add(extra);
            else
                banks.Elements().ElementAt(index).AddBeforeSelf(extra);

            string overlay = ContentXmlOverrides.Update(_shipWithBanks, edited.ToString(), null);
            XElement patched = XElement.Parse(_shipWithBanks);
            patched.Descendants("Damage").First().SetValue(11);
            XElement merged = XElement.Parse(
                ContentXmlOverrides.Merge(patched.ToString(), overlay)
            );

            Assert.That(
                XElement.Parse(overlay).Descendants("Banks").Single().Attribute("Inherit"),
                Is.Null
            );
            Assert.That(XElement.Parse(overlay).Descendants("Damage"), Is.Empty);
            Assert.That(
                merged.Descendants("Bank").Select(bank => (string)bank.Attribute("BankID")),
                Is.EqualTo(banks.Elements().Select(bank => (string)bank.Attribute("BankID")))
            );
            Assert.That(
                merged.Descendants("Damage").Select(damage => (int)damage),
                Is.EqualTo(new[] { 11, 9 })
            );
        }

        [Test]
        public void Update_AppendBankAndRemoveAnother_KeepsTheRemainingBankFirst()
        {
            XElement edited = XElement.Parse(_shipWithBanks);
            XElement banks = edited.Descendants("Banks").Single();
            banks.Elements().First().Remove();
            banks.Add(new XElement("Bank", new XAttribute("BankID", "extra")));

            string overlay = ContentXmlOverrides.Update(_shipWithBanks, edited.ToString(), null);
            XElement merged = XElement.Parse(ContentXmlOverrides.Merge(_shipWithBanks, overlay));

            Assert.That(
                XElement
                    .Parse(overlay)
                    .Descendants("Bank")
                    .First(bank => (string)bank.Attribute("BankID") == "short")
                    .Attribute("Remove")
                    ?.Value,
                Is.EqualTo("true")
            );
            Assert.That(
                merged.Descendants("Bank").Select(bank => (string)bank.Attribute("BankID")),
                Is.EqualTo(new[] { "long", "extra" })
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Merge_InsertedBankWhenBaseDropsAnchor_DoesNotRestoreRemovedBanks(
            bool removeCollection
        )
        {
            XElement edited = XElement.Parse(_shipWithBanks);
            edited
                .Descendants("Bank")
                .Last()
                .AddBeforeSelf(new XElement("Bank", new XAttribute("BankID", "extra")));
            string overlay = ContentXmlOverrides.Update(_shipWithBanks, edited.ToString(), null);
            XElement patched = XElement.Parse(_shipWithBanks);
            if (removeCollection)
                patched.Descendants("Banks").Single().Remove();
            else
                patched.Descendants("Bank").Last().Remove();

            XElement merged = XElement.Parse(
                ContentXmlOverrides.Merge(patched.ToString(), overlay)
            );

            Assert.That(
                merged.Descendants("Bank").Select(bank => (string)bank.Attribute("BankID")),
                Is.EqualTo(removeCollection ? new[] { "extra" } : new[] { "short", "extra" })
            );
        }

        [Test]
        public void Reset_InsertedBankNeighborRating_KeepsTheInsertionPosition()
        {
            XElement edited = XElement.Parse(_shipWithBanks);
            XElement neighbor = edited.Descendants("Bank").Last();
            neighbor.AddBeforeSelf(new XElement("Bank", new XAttribute("BankID", "extra")));
            XElement damage = neighbor.Descendants("Damage").Single();
            damage.SetValue(15);
            string overlay = ContentXmlOverrides.Update(_shipWithBanks, edited.ToString(), null);

            string reset = ContentXmlOverrides.Reset(overlay, damage);
            XElement merged = XElement.Parse(ContentXmlOverrides.Merge(_shipWithBanks, reset));

            Assert.That(
                merged.Descendants("Bank").Select(bank => (string)bank.Attribute("BankID")),
                Is.EqualTo(new[] { "short", "extra", "long" })
            );
            Assert.That(
                merged.Descendants("Damage").Select(value => (int)value),
                Is.EqualTo(new[] { 3, 9 })
            );
        }

        [Test]
        public void Update_ReorderedInheritedBanks_KeepsTheExplicitOrder()
        {
            XElement edited = XElement.Parse(_shipWithBanks);
            XElement banks = edited.Descendants("Banks").Single();
            XElement first = banks.Elements().First();
            first.Remove();
            banks.Add(first);

            string overlay = ContentXmlOverrides.Update(_shipWithBanks, edited.ToString(), null);
            XElement merged = XElement.Parse(ContentXmlOverrides.Merge(_shipWithBanks, overlay));

            Assert.That(
                (bool?)XElement.Parse(overlay).Descendants("Banks").Single().Attribute("Inherit"),
                Is.False
            );
            Assert.That(
                merged.Descendants("Bank").Select(bank => (string)bank.Attribute("BankID")),
                Is.EqualTo(new[] { "long", "short" })
            );
        }

        [Test]
        public void Update_BayFlightPathWaypoints_PreservesOtherRoutes()
        {
            const string baseline =
                "<CapitalShip><TypeID>carrier</TypeID><Components><StarfighterBay ComponentID='main-bay'>"
                + "<LaunchPaths><FlightPath Name='direct'><Waypoint Z='1'/><Waypoint Z='2'/></FlightPath>"
                + "<FlightPath Name='outer'><Waypoint Z='3'/></FlightPath></LaunchPaths></StarfighterBay>"
                + "<StarfighterBay ComponentID='auxiliary-bay'><LaunchPaths>"
                + "<FlightPath Name='outer'><Waypoint Z='9'/></FlightPath></LaunchPaths></StarfighterBay>"
                + "</Components></CapitalShip>";
            XElement edited = XElement.Parse(baseline);
            edited
                .Descendants("LaunchPaths")
                .First()
                .Elements()
                .Last()
                .ReplaceNodes(new XElement("Waypoint", new XAttribute("Z", 8)));

            string overlay = ContentXmlOverrides.Update(baseline, edited.ToString(), null);

            XElement route = XElement.Parse(overlay).Descendants("FlightPath").Single();
            Assert.That((string)route.Attribute("Name"), Is.EqualTo("outer"));
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                ContentXmlOverrides.Merge(baseline, overlay)
            );
            Assert.That(
                ship.StarfighterBay.LaunchPaths.Select(path => path.Name),
                Is.EqualTo(new[] { "direct", "outer" })
            );
            Assert.That(
                ship.StarfighterBay.LaunchPaths[0].Waypoints.Select(point => point.Z),
                Is.EqualTo(new[] { 1f, 2f })
            );
            Assert.That(ship.StarfighterBay.LaunchPaths[1].Waypoints.Single().Z, Is.EqualTo(8));
            var auxiliaryBay = ship.GetComponents().OfType<StarfighterBay>().Last();
            Assert.That(auxiliaryBay.LaunchPaths.Single().Waypoints.Single().Z, Is.EqualTo(9));
            Assert.DoesNotThrow(() => TestGameData.Create(capitalShips: new[] { ship }));
        }

        [TestCase("<SublightEngine><Health>30</Health></SublightEngine>")]
        [TestCase("<SublightEngine ComponentID='port'/><SublightEngine ComponentID='port'/>")]
        public void Merge_AmbiguousComponentSelector_RejectsTheOverride(string componentXml)
        {
            const string baseline =
                "<CapitalShip><TypeID>ship</TypeID><Components>"
                + "<SublightEngine ComponentID='port'><Health>10</Health></SublightEngine>"
                + "<SublightEngine ComponentID='starboard'><Health>20</Health></SublightEngine>"
                + "</Components></CapitalShip>";
            string overlay =
                "<CapitalShip Inherit='true'><Components>"
                + componentXml
                + "</Components></CapitalShip>";

            Assert.That(
                () => ContentXmlOverrides.Merge(baseline, overlay),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains("ComponentID")
            );
        }

        [Test]
        public void Update_ShieldRecharge_InheritsCapacityAndOtherGenerators()
        {
            const string baseline =
                "<CapitalShip><Components>"
                + "<ShieldGenerator ComponentID='left'><Capacity>10</Capacity><RechargeRate>2</RechargeRate></ShieldGenerator>"
                + "<ShieldGenerator ComponentID='right'><Capacity>20</Capacity><RechargeRate>4</RechargeRate></ShieldGenerator>"
                + "</Components></CapitalShip>";
            XElement edited = XElement.Parse(baseline);
            edited.Descendants("RechargeRate").Last().SetValue(9);

            string overlay = ContentXmlOverrides.Update(baseline, edited.ToString(), null);

            XElement shield = XElement.Parse(overlay).Descendants("ShieldGenerator").Single();
            Assert.That((string)shield.Attribute("ComponentID"), Is.EqualTo("right"));
            Assert.That(shield.Element("Capacity"), Is.Null);
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                ContentXmlOverrides.Merge(baseline, overlay)
            );
            Assert.That(ship.MaxShieldStrength, Is.EqualTo(30));
            Assert.That(ship.ShieldRechargeRate, Is.EqualTo(11));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Merge_VolleyFormOverride_ReplacesTheInheritedForm(bool useSequence)
        {
            const string prefix =
                "<CapitalShip{0}><Components><Hardpoints><Hardpoint ComponentID='gun'><Banks><Bank BankID='main'>";
            const string suffix =
                "</Bank></Banks></Hardpoint></Hardpoints></Components></CapitalShip>";
            const string sequence =
                "<FiringSequence><Step><Muzzles><Muzzle>left</Muzzle><Muzzle>right</Muzzle></Muzzles></Step></FiringSequence>";
            const string repeat = "<ShotsPerVolley>4</ShotsPerVolley>";
            string baseline =
                string.Format(prefix, "")
                + (useSequence ? repeat : sequence)
                + "<Projectile><Damage>30</Damage></Projectile>"
                + suffix;
            string overlay =
                string.Format(prefix, " Inherit='true'")
                + (useSequence ? sequence : repeat)
                + suffix;

            CapitalShip merged = SerializationHelper.Deserialize<CapitalShip>(
                ContentXmlOverrides.Merge(baseline, overlay)
            );
            WeaponBank bank = merged.GetHardpoints().Single().Banks.Single();

            Assert.That(bank.ShotsPerVolley, Is.EqualTo(useSequence ? (int?)null : 4));
            Assert.That(bank.VolleyDamage, Is.EqualTo(useSequence ? 60 : 120));
            if (!useSequence)
                Assert.That(bank.FiringSequence, Is.Null);
        }

        [Test]
        public void Merge_ProjectileImpactModel_ReplacesFramesAndKeepsTargetFilter()
        {
            const string prefix =
                "<Starfighter{0}><Components><Hardpoints><Hardpoint ComponentID='laser'>"
                + "<Banks><Bank BankID='main'><Projectile><HullImpactEffect>";
            const string suffix =
                "</HullImpactEffect></Projectile></Bank></Banks></Hardpoint></Hardpoints>"
                + "</Components></Starfighter>";
            string baseline =
                string.Format(prefix, "")
                + "<FramePaths><Path>Pack/impact</Path></FramePaths><CapitalShipsOnly>true</CapitalShipsOnly>"
                + suffix;
            string overlay =
                string.Format(prefix, " Inherit='true'")
                + "<ModelPath>Pack/impact-model</ModelPath>"
                + suffix;

            Starfighter fighter = SerializationHelper.Deserialize<Starfighter>(
                ContentXmlOverrides.Merge(baseline, overlay)
            );

            var effect = fighter
                .GetHardpoints()
                .Single()
                .Banks.Single()
                .Projectile.HullImpactEffect;
            Assert.That(effect.ModelPath, Is.EqualTo("Pack/impact-model"));
            Assert.That(effect.FramePaths, Is.Null);
            Assert.That(effect.CapitalShipsOnly, Is.True);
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

        [TestCase(true)]
        [TestCase(false)]
        public void Merge_MusicListAndSingleItemAlias_UsesTheOverridingShape(
            bool overrideWithPlaylist
        )
        {
            const string single = "<AdvantageTrackPath>Pack/single</AdvantageTrackPath>";
            const string list =
                "<AdvantageTrackPaths><Path>Pack/first</Path><Path>Pack/second</Path></AdvantageTrackPaths>";
            string baseline =
                "<FactionTheme><StrategyMusic>"
                + (overrideWithPlaylist ? single : list)
                + "</StrategyMusic></FactionTheme>";
            string change = overrideWithPlaylist ? list : single;
            string layer =
                "<FactionTheme Inherit='true'><StrategyMusic>"
                + change
                + "</StrategyMusic></FactionTheme>";

            XElement result = XElement.Parse(ContentXmlOverrides.Merge(baseline, layer));

            Assert.That(
                XNode.DeepEquals(
                    result.Element("StrategyMusic").Elements().Single(),
                    XElement.Parse(change)
                ),
                Is.True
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

        [TestCase("<GameConfig/>")]
        [TestCase("<GameConfig><ProbabilityTables><Mission/></ProbabilityTables></GameConfig>")]
        public void Merge_NewMissionTable_RemovesInheritanceDirective(string defaults)
        {
            const string overlay =
                "<GameConfig Inherit='true'><ProbabilityTables><Mission>"
                + "<DeathStarSabotage Inherit='false'><Entry><Key>0</Key><Value>37</Value></Entry>"
                + "</DeathStarSabotage></Mission></ProbabilityTables></GameConfig>";

            XElement resolved = XElement.Parse(ContentXmlOverrides.Merge(defaults, overlay));

            Assert.IsEmpty(resolved.DescendantsAndSelf().Attributes("Inherit"));
            Assert.AreEqual("37", resolved.Descendants("Value").Single().Value);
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
                    ? "<OfficerTraits><Trait ID='one'><DisplayName>Travel</DisplayName></Trait></OfficerTraits>"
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
