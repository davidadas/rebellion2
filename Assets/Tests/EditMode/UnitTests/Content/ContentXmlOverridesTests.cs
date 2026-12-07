using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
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
        public void Merge_HardpointGroupOverride_MatchesTheGroupByID()
        {
            const string baseline =
                "<CapitalShip><Components><Hardpoints>"
                + "<HardpointGroup GroupID='fore'><Hardpoint ComponentID='a'><FacingDegrees>0</FacingDegrees></Hardpoint></HardpointGroup>"
                + "<HardpointGroup GroupID='aft'><Hardpoint ComponentID='b'><FacingDegrees>180</FacingDegrees></Hardpoint></HardpointGroup>"
                + "</Hardpoints></Components></CapitalShip>";
            const string overlay =
                "<CapitalShip Inherit='true'><Components><Hardpoints>"
                + "<HardpointGroup GroupID='aft'><Hardpoint ComponentID='b'><FacingDegrees>160</FacingDegrees></Hardpoint></HardpointGroup>"
                + "</Hardpoints></Components></CapitalShip>";

            XElement[] groups = XElement
                .Parse(ContentXmlOverrides.Merge(baseline, overlay))
                .Descendants("HardpointGroup")
                .ToArray();

            Assert.That(
                groups.Select(group => (string)group.Attribute("GroupID")),
                Is.EqualTo(new[] { "fore", "aft" })
            );
            Assert.AreEqual("0", (string)groups[0].Element("Hardpoint")?.Element("FacingDegrees"));
            Assert.AreEqual(
                "160",
                (string)groups[1].Element("Hardpoint")?.Element("FacingDegrees")
            );
        }

        [TestCase(false, 1)]
        [TestCase(false, 2)]
        [TestCase(true, 1)]
        [TestCase(true, 2)]
        public void Update_AddedHardpoint_PreservesInheritedRatingsAndOrder(bool grouped, int index)
        {
            const string baseline =
                "<CapitalShip><TypeID>ship</TypeID><Components><Hardpoints>"
                + "<Hardpoint ComponentID='aft'><Health>7</Health></Hardpoint>"
                + "<HardpointGroup GroupID='aft'><Hardpoint ComponentID='a'><Health>8</Health></Hardpoint>"
                + "<Hardpoint ComponentID='b'><Health>9</Health></Hardpoint></HardpointGroup>"
                + "</Hardpoints></Components></CapitalShip>";
            XElement edited = XElement.Parse(baseline);
            string collectionName = grouped ? "HardpointGroup" : "Hardpoints";
            XElement collection = edited.Descendants(collectionName).Single();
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

        [TestCase(false)]
        [TestCase(true)]
        public void Update_NamedDockingPortMove_TransfersTheExistingPort(bool dockInBay)
        {
            XElement baseline = XElement.Parse(
                "<CapitalShip><TypeID>ship</TypeID><Components>"
                    + "<StarfighterBay ComponentID='bay'><DockingPorts/></StarfighterBay>"
                    + "</Components></CapitalShip>"
            );
            XElement edited = new(baseline);
            const string port = "<DockingPort ComponentID='port'><Health>20</Health></DockingPort>";
            baseline
                .Descendants(dockInBay ? "Components" : "DockingPorts")
                .Single()
                .Add(XElement.Parse(port));
            edited
                .Descendants(dockInBay ? "DockingPorts" : "Components")
                .Single()
                .Add(XElement.Parse(port));

            string overlay = ContentXmlOverrides.Update(
                baseline.ToString(),
                edited.ToString(),
                null
            );
            XElement authoredPort = XElement.Parse(overlay).Descendants("DockingPort").Single();
            Assert.That((bool?)authoredPort.Attribute("Move"), Is.True);
            Assert.That(authoredPort.Element("Health"), Is.Null);

            XElement adjusted = new(baseline);
            adjusted.Descendants("Health").Single().SetValue(37);
            string adjustment = ContentXmlOverrides.Update(
                baseline.ToString(),
                adjusted.ToString(),
                null
            );
            baseline.Descendants("Health").Single().SetValue(89);
            XElement merged = XElement.Parse(
                ContentXmlOverrides.Merge(baseline.ToString(), overlay)
            );
            XElement transferred = merged.Descendants("DockingPort").Single();
            Assert.AreEqual(
                dockInBay ? "DockingPorts" : "Components",
                transferred.Parent.Name.LocalName
            );
            Assert.AreEqual("89", transferred.Element("Health")?.Value);
            Assert.That(transferred.Attribute("Move"), Is.Null);
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(merged.ToString());
            Assert.DoesNotThrow(() => TestGameData.Create(capitalShips: new[] { ship }));

            Assert.That(
                ContentXmlOverrides.Merge(merged.ToString(), adjustment),
                Is.EqualTo(
                    ContentXmlOverrides.Merge(
                        ContentXmlOverrides.Merge(baseline.ToString(), adjustment),
                        overlay
                    )
                )
            );
            Assert.That(
                (int)
                    XElement
                        .Parse(ContentXmlOverrides.Merge(merged.ToString(), adjustment))
                        .Descendants("Health")
                        .Single(),
                Is.EqualTo(37)
            );

            XElement health = transferred.Element("Health");
            Assert.That(ContentXmlOverrides.IsOverridden(adjustment, health), Is.True);
            string reset = ContentXmlOverrides.Reset(adjustment, health);
            Assert.That(
                ContentXmlOverrides.Merge(merged.ToString(), reset),
                Is.EqualTo(merged.ToString())
            );

            adjusted.Descendants("DockingPort").Remove();
            string removal = ContentXmlOverrides.Update(
                baseline.ToString(),
                adjusted.ToString(),
                null
            );
            Assert.That(
                XElement
                    .Parse(ContentXmlOverrides.Merge(merged.ToString(), removal))
                    .Descendants("DockingPort"),
                Is.Empty
            );
            string withoutPort = ContentXmlOverrides.Merge(baseline.ToString(), removal);
            Assert.That(
                XElement
                    .Parse(ContentXmlOverrides.Merge(withoutPort, overlay))
                    .Descendants("DockingPort"),
                Is.Empty
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Update_RegroupedHardpoint_InheritsOtherGunsAndFollowsThePart(bool newGroup)
        {
            const string baseline =
                "<CapitalShip><TypeID>ship</TypeID><Components><Hardpoints>"
                + "<HardpointGroup GroupID='fore'><Hardpoint ComponentID='bow'><Health>30</Health>"
                + "<Banks><Bank BankID='main'><Projectile><Damage>2</Damage></Projectile></Bank></Banks>"
                + "</Hardpoint></HardpointGroup>"
                + "<HardpointGroup GroupID='aft'><Hardpoint ComponentID='aft'><Health>20</Health></Hardpoint></HardpointGroup>"
                + "</Hardpoints></Components></CapitalShip>";
            XElement edited = XElement.Parse(baseline);
            XElement bow = edited.Descendants("Hardpoint").First();
            XElement oldGroup = bow.Parent;
            bow.Remove();
            oldGroup.Remove();
            XElement aft = edited.Descendants("Hardpoint").Single();
            if (newGroup)
                aft.Parent.AddBeforeSelf(
                    new XElement("HardpointGroup", new XAttribute("GroupID", "new"), bow)
                );
            else
                aft.AddBeforeSelf(bow);

            string overlay = ContentXmlOverrides.Update(baseline, edited.ToString(), null);
            XElement authored = XElement.Parse(overlay);
            Assert.That(authored.Descendants("Health"), Is.Empty);
            Assert.That(authored.Descendants("Banks"), Is.Empty);
            Assert.That(
                (bool?)
                    authored
                        .Descendants("Hardpoint")
                        .Single(part => (string)part.Attribute("ComponentID") == "bow")
                        .Attribute("Move"),
                Is.True
            );

            XElement patched = XElement.Parse(baseline);
            patched.Descendants("Health").Last().SetValue(55);
            XElement adjusted = XElement.Parse(baseline);
            adjusted.Descendants("Damage").Single().SetValue(6);
            string adjustment = ContentXmlOverrides.Update(baseline, adjusted.ToString(), null);
            string moved = ContentXmlOverrides.Merge(patched.ToString(), overlay);
            string merged = ContentXmlOverrides.Merge(moved, adjustment);
            Assert.That(
                merged,
                Is.EqualTo(
                    ContentXmlOverrides.Merge(
                        ContentXmlOverrides.Merge(patched.ToString(), adjustment),
                        overlay
                    )
                )
            );
            XElement ship = XElement.Parse(merged);
            XElement[] mounts = ship.Descendants("Hardpoint").ToArray();
            Assert.That(
                mounts.Select(part => (string)part.Attribute("ComponentID")),
                Is.EqualTo(new[] { "bow", "aft" })
            );
            Assert.That(
                (string)mounts[0].Parent.Attribute("GroupID"),
                Is.EqualTo(newGroup ? "new" : "aft")
            );
            Assert.That((int)mounts[0].Descendants("Damage").Single(), Is.EqualTo(6));
            Assert.That((int)mounts[1].Element("Health"), Is.EqualTo(55));
            Assert.That(
                ship.Descendants("HardpointGroup")
                    .Any(group => (string)group.Attribute("GroupID") == "fore"),
                Is.False
            );
        }

        [TestCase(
            "<Hardpoints><HardpointGroup GroupID='aft'/><HardpointGroup GroupID='aft'/></Hardpoints>",
            "GroupID 'aft'"
        )]
        [TestCase(
            "<Hardpoints><Hardpoint ComponentID='turret'><Banks><Bank BankID='short'/><Bank BankID='short'/></Banks></Hardpoint></Hardpoints>",
            "BankID 'short'"
        )]
        [TestCase(
            "<DockingPort ComponentID='port'/><StarfighterBay ComponentID='bay'><DockingPorts><DockingPort ComponentID='port'/></DockingPorts></StarfighterBay>",
            "ComponentID 'port'"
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
        public void Update_FlightPathWaypoints_PreservesOtherNamedRoutes()
        {
            const string baseline =
                "<CapitalShip><TypeID>carrier</TypeID><FlightPaths>"
                + "<Path Name='launch'><Waypoint Z='1'/><Waypoint Z='2'/></Path>"
                + "<Path Name='recover'><Waypoint Z='3'/></Path>"
                + "</FlightPaths><Components><StarfighterBay ComponentID='bay'>"
                + "<LaunchPaths><LaunchPath PathName='launch'/></LaunchPaths>"
                + "<RecoveryPaths><RecoveryPath PathName='recover'/></RecoveryPaths>"
                + "</StarfighterBay></Components></CapitalShip>";
            XElement edited = XElement.Parse(baseline);
            edited
                .Element("FlightPaths")
                .Elements()
                .Last()
                .ReplaceNodes(new XElement("Waypoint", new XAttribute("Z", 8)));

            string overlay = ContentXmlOverrides.Update(baseline, edited.ToString(), null);

            XElement route = XElement.Parse(overlay).Element("FlightPaths").Elements().Single();
            Assert.That((string)route.Attribute("Name"), Is.EqualTo("recover"));
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                ContentXmlOverrides.Merge(baseline, overlay)
            );
            Assert.That(
                ship.FlightPaths.Select(path => path.Name),
                Is.EqualTo(new[] { "launch", "recover" })
            );
            Assert.That(
                ship.FlightPaths[0].Waypoints.Select(point => point.Z),
                Is.EqualTo(new[] { 1f, 2f })
            );
            Assert.That(ship.FlightPaths[1].Waypoints.Single().Z, Is.EqualTo(8));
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
        public void Update_DirectionalShieldRating_MatchesArcByFacing()
        {
            const string baseline =
                "<CapitalShip><Components><ShieldGenerator ComponentID='shield'><Arcs>"
                + "<Arc Facing='Forward'><Capacity>10</Capacity></Arc>"
                + "<Arc Facing='Aft'><Capacity>20</Capacity><RechargeRate>4</RechargeRate></Arc>"
                + "</Arcs></ShieldGenerator></Components></CapitalShip>";
            XElement edited = XElement.Parse(baseline);
            edited.Descendants("RechargeRate").Single().SetValue(9);

            string overlay = ContentXmlOverrides.Update(baseline, edited.ToString(), null);

            XElement arc = XElement.Parse(overlay).Descendants("Arc").Single();
            Assert.That((string)arc.Attribute("Facing"), Is.EqualTo("Aft"));
            Assert.That(arc.Element("Capacity"), Is.Null);
            XElement[] effective = XElement
                .Parse(ContentXmlOverrides.Merge(baseline, overlay))
                .Descendants("Arc")
                .ToArray();
            Assert.That(
                effective.Select(item => (int)item.Element("Capacity")),
                Is.EqualTo(new[] { 10, 20 })
            );
            Assert.That((int)effective[1].Element("RechargeRate"), Is.EqualTo(9));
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
