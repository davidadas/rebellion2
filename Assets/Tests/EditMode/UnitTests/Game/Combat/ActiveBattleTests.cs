using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Combat
{
    [TestFixture]
    public sealed class ActiveBattleTests
    {
        [Test]
        public void AddCombatant_SingleUnit_CreatesIndependentCopyForOwningFaction()
        {
            CapitalShip source = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "faction",
                CurrentHullStrength = 75,
            };
            ActiveBattle battle = CreateBattle();

            CombatUnit combatant = battle.AddCombatant(source);

            Assert.AreEqual("faction", combatant.Unit.OwnerInstanceID);
            Assert.AreSame(combatant, battle.Combatants.Single());
            Assert.AreNotSame(source, combatant.Unit);
            ((CapitalShip)combatant.Unit).CurrentHullStrength = 10;
            Assert.AreEqual(75, source.CurrentHullStrength);
        }

        [Test]
        public void AddCombatant_DifferentOwners_KeepCombatantsInEntryOrder()
        {
            ActiveBattle battle = CreateBattle();

            battle.AddCombatant(new CapitalShip { OwnerInstanceID = "first" });
            battle.AddCombatant(new CapitalShip { OwnerInstanceID = "second" });
            battle.AddCombatant(new CapitalShip { OwnerInstanceID = "first" });

            CollectionAssert.AreEqual(
                new[] { "first", "second", "first" },
                battle.Combatants.Select(combatant => combatant.Unit.OwnerInstanceID)
            );
        }

        [Test]
        public void AddCombatant_DestroyedSquadron_DoesNotAddCombatant()
        {
            ActiveBattle battle = CreateBattle();

            CombatUnit combatant = battle.AddCombatant(
                new Starfighter { OwnerInstanceID = "faction", CurrentSquadronSize = 0 }
            );

            Assert.IsNull(combatant);
            Assert.IsEmpty(battle.Combatants);
        }

        [Test]
        public void AddCombatant_UnsupportedUnit_ThrowsBeforeAddingCombatant()
        {
            ActiveBattle battle = CreateBattle();

            Assert.Throws<ArgumentException>(() =>
                battle.AddCombatant(new Regiment { OwnerInstanceID = "faction" })
            );
            Assert.IsEmpty(battle.Combatants);
        }

        [Test]
        public void AddCombatant_GroundBattle_RejectsSpaceUnit()
        {
            ActiveBattle battle = new ActiveBattle { Kind = BattleKind.Ground };

            Assert.Throws<InvalidOperationException>(() =>
                battle.AddCombatant(new CapitalShip { OwnerInstanceID = "faction" })
            );
        }

        [Test]
        public void Serialize_ActiveBattle_RoundTripsBattleCopyAndSourceIdentity()
        {
            ActiveBattle battle = CreateBattle();
            battle.PlanetInstanceID = "planet";
            battle.AddCombatant(
                new CapitalShip
                {
                    InstanceID = "ship",
                    OwnerInstanceID = "faction",
                    CurrentHullStrength = 75,
                }
            );

            CombatUnit combatant = battle.GetCombatant("ship");
            combatant.TractorCommandPending = true;
            combatant.MovementDelay = 1e-9f;
            battle.Resume = new ActiveBattle.ResumeState();
            battle.Resume.Groups.Add(new ActiveBattle.GroupState { PrimaryTargetLost = true });
            battle.Resume.Commands.Add(
                new ActiveBattle.CommandState
                {
                    Kind = ActiveBattle.CommandKind.Fire,
                    SourceID = "ship",
                    BatteryComponentIDs = new[] { "bow-turbolaser-1", "bow-turbolaser-2" },
                }
            );
            battle.Resume.Notifications = new ActiveBattle.NotificationQueue();
            battle.Resume.Notifications.Pending.Add(
                new ActiveBattle.NotificationState
                {
                    CueName = "FighterSelection",
                    FactionInstanceID = "faction",
                    Kind = ActiveBattle.NotificationKind.Sound,
                }
            );

            string xml = SerializationHelper.Serialize(battle);
            Assert.That(xml, Does.Contain("<Combatants>").And.Not.Contain("<Participants>"));
            Assert.That(
                xml,
                Does.Contain("<BatteryComponentIDs>").And.Not.Contain("<BatteryMountIndices>")
            );

            ActiveBattle restored = SerializationHelper.Deserialize<ActiveBattle>(xml);
            CombatUnit restoredCombatant = restored.GetCombatant("ship");

            Assert.IsNotNull(restoredCombatant);
            Assert.AreEqual("planet", restored.PlanetInstanceID);
            Assert.AreEqual(75, ((CapitalShip)restoredCombatant.Unit).CurrentHullStrength);
            Assert.IsTrue(restoredCombatant.TractorCommandPending);
            Assert.AreEqual(combatant.MovementDelay, restoredCombatant.MovementDelay);
            Assert.IsTrue(restored.Resume.Groups[0].PrimaryTargetLost);
            CollectionAssert.AreEqual(
                new[] { "bow-turbolaser-1", "bow-turbolaser-2" },
                restored.Resume.Commands[0].BatteryComponentIDs
            );
            ActiveBattle.NotificationState cue = restored.Resume.Notifications.Pending.Single();
            Assert.AreEqual("FighterSelection", cue.CueName);
            Assert.AreEqual("faction", cue.FactionInstanceID);
        }

        [Test]
        public void GameRootSerialization_CarrierWithTwoBays_KeepsEachBaysQueueAndRoute()
        {
            CapitalShip carrier = SerializationHelper.Deserialize<CapitalShip>(
                @"<CapitalShip>
                    <Components>
                      <StarfighterBay ComponentID=""port"">
                        <Capacity>2</Capacity>
                        <LaunchDelaySeconds>3</LaunchDelaySeconds>
                        <RecoveryPaths><RecoveryPath PathName=""land-port"" /></RecoveryPaths>
                      </StarfighterBay>
                      <StarfighterBay ComponentID=""starboard"">
                        <Capacity>3</Capacity>
                        <LaunchDelaySeconds>7</LaunchDelaySeconds>
                        <RecoveryPaths><RecoveryPath PathName=""land-starboard"" /></RecoveryPaths>
                      </StarfighterBay>
                    </Components>
                    <FlightPaths>
                      <Path Name=""land-port""><Waypoint X=""-5"" /></Path>
                      <Path Name=""land-starboard""><Waypoint X=""5"" /></Path>
                    </FlightPaths>
                  </CapitalShip>"
            );
            carrier.InstanceID = "carrier";
            carrier.OwnerInstanceID = "faction";
            GameRoot game = new GameRoot { ActiveBattle = CreateBattle() };
            ActiveBattle battle = game.ActiveBattle;
            battle.AddCombatant(carrier);
            foreach (string fighterID in new[] { "first", "second", "returning", "landed" })
                battle.AddCombatant(
                    new Starfighter
                    {
                        InstanceID = fighterID,
                        OwnerInstanceID = "faction",
                        CurrentSquadronSize = 1,
                    }
                );

            battle.Resume = new ActiveBattle.ResumeState();
            battle.Resume.Carriers.Add(
                new ActiveBattle.CarrierState
                {
                    UnitID = "carrier",
                    Bays =
                    {
                        new()
                        {
                            ComponentID = "port",
                            NextLaunch = 12.5f,
                            LaunchQueue = { "first", "second" },
                        },
                        new()
                        {
                            ComponentID = "starboard",
                            NextLaunch = 18f,
                            Recovered = { "landed" },
                            Recoveries =
                            {
                                new()
                                {
                                    FighterID = "returning",
                                    Phase = ActiveBattle.RecoveryPhase.Approaching,
                                    HoldsReservation = true,
                                },
                            },
                        },
                    },
                }
            );

            string xml = SerializationHelper.Serialize(game);
            XElement savedCarrier = XElement.Parse(xml).Descendants("Carrier").Single();
            CollectionAssert.AreEqual(
                new[] { "port", "starboard" },
                savedCarrier.Elements("Bay").Select(bay => (string)bay.Attribute("ComponentID"))
            );
            Assert.That(savedCarrier.Descendants("Occupied"), Is.Empty);
            Assert.That(savedCarrier.Descendants("Reserved"), Is.Empty);
            Assert.That(XElement.Parse(xml).Descendants("FighterCapacity"), Is.Empty);

            ActiveBattle restored = SerializationHelper.Deserialize<GameRoot>(xml).ActiveBattle;
            ActiveBattle.CarrierState carrierState = restored.Resume.Carriers.Single();
            CapitalShip restoredShip = (CapitalShip)restored.GetCombatant(carrierState.UnitID).Unit;
            ActiveBattle.BayState port = carrierState.Bays[0];
            ActiveBattle.BayState starboard = carrierState.Bays[1];
            Assert.AreEqual(12.5f, port.NextLaunch);
            CollectionAssert.AreEqual(new[] { "first", "second" }, port.LaunchQueue);
            Assert.That(port.Recoveries, Is.Empty);
            Assert.AreEqual(18f, starboard.NextLaunch);
            Assert.That(starboard.LaunchQueue, Is.Empty);
            Assert.AreEqual("landed", starboard.Recovered.Single());
            ActiveBattle.RecoveryState recovery = starboard.Recoveries.Single();
            Assert.AreEqual("returning", recovery.FighterID);
            Assert.AreEqual(ActiveBattle.RecoveryPhase.Approaching, recovery.Phase);
            Assert.IsTrue(recovery.HoldsReservation);

            StarfighterBay[] bays = restoredShip.GetComponents().OfType<StarfighterBay>().ToArray();
            CollectionAssert.AreEqual(
                carrierState.Bays.Select(bay => bay.ComponentID),
                bays.Select(bay => bay.ComponentID)
            );
            CollectionAssert.AreEqual(new[] { 3d, 7d }, bays.Select(bay => bay.LaunchDelaySeconds));
            CollectionAssert.AreEqual(
                new[] { -5f, 5f },
                bays.Select(bay =>
                    restoredShip
                        .FlightPaths.Single(path =>
                            path.Name == bay.RecoveryPaths.Single().PathName
                        )
                        .Waypoints.Single()
                        .X
                )
            );
            Assert.AreEqual(5, restoredShip.StarfighterCapacity);
            bays[1].CurrentHealth = 0;
            Assert.AreEqual(2, restoredShip.StarfighterCapacity);
        }

        [TestCase("port")]
        [TestCase("missing")]
        [TestCase(null)]
        public void GameRootSerialization_InvalidBayReference_RejectsTheSave(string bayID)
        {
            ActiveBattle battle = CreateBattle();
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = "faction",
                StarfighterBay = new StarfighterBay { ComponentID = "port", Capacity = 2 },
            };
            battle.AddCombatant(carrier);
            battle.Resume = new ActiveBattle.ResumeState
            {
                Carriers =
                {
                    new() { UnitID = "carrier", Bays = { new() { ComponentID = "port" } } },
                },
            };
            GameRoot game = new GameRoot { ActiveBattle = battle };
            XElement xml = XElement.Parse(SerializationHelper.Serialize(game));
            XElement invalidBay = new XElement("Bay");
            invalidBay.SetAttributeValue("ComponentID", bayID);
            xml.Descendants("Carrier").Single().Add(invalidBay);

            Exception error = Assert.Catch(() =>
                SerializationHelper.Deserialize<GameRoot>(xml.ToString())
            );
            Assert.That(
                error.GetBaseException(),
                Is.TypeOf<InvalidDataException>().With.Message.Contains("bay ID")
            );
        }

        [Test]
        public void GameRootSerialization_ActiveBattle_RoundTripsLocationAndSides()
        {
            GameRoot game = new GameRoot
            {
                ActiveBattle = new ActiveBattle
                {
                    Kind = BattleKind.Space,
                    PlanetInstanceID = "planet",
                    AttackingFactionIDs = { "attacker", "other-attacker" },
                    DefendingFactionIDs = { "defender", "other-defender" },
                    Resume = new ActiveBattle.ResumeState
                    {
                        Sides =
                        {
                            new() { Side = CombatSide.Attacker },
                            new() { Side = CombatSide.Defender },
                        },
                    },
                },
            };
            game.ActiveBattle.AddCombatant(
                new CapitalShip { InstanceID = "ship", OwnerInstanceID = "attacker" }
            );

            string xml = SerializationHelper.Serialize(game);
            XElement battle = XDocument.Parse(xml).Root.Element("ActiveBattle");
            CollectionAssert.AreEqual(
                new[] { "attacker", "other-attacker" },
                battle.Element("AttackingFactionIDs").Elements("FactionID").Select(id => id.Value)
            );
            CollectionAssert.AreEqual(
                new[] { "defender", "other-defender" },
                battle.Element("DefendingFactionIDs").Elements("FactionID").Select(id => id.Value)
            );
            Assert.IsNull(battle.Element("AttackerOwnerInstanceID"));
            Assert.IsNull(battle.Element("DefenderOwnerInstanceID"));
            Assert.That(battle.Descendants("FactionIndex"), Is.Empty);

            ActiveBattle restored = SerializationHelper.Deserialize<GameRoot>(xml).ActiveBattle;
            Assert.AreEqual("planet", restored.PlanetInstanceID);
            Assert.AreEqual(BattleKind.Space, restored.Kind);
            CollectionAssert.AreEqual(
                game.ActiveBattle.AttackingFactionIDs,
                restored.AttackingFactionIDs
            );
            CollectionAssert.AreEqual(
                game.ActiveBattle.DefendingFactionIDs,
                restored.DefendingFactionIDs
            );
            CollectionAssert.AreEqual(
                new[] { CombatSide.Attacker, CombatSide.Defender },
                restored.Resume.Sides.Select(side => side.Side)
            );
            Assert.AreEqual("attacker", restored.Combatants.Single().Unit.OwnerInstanceID);
        }

        /// <summary>
        /// Creates an empty space battle for a test.
        /// </summary>
        /// <returns>The new battle.</returns>
        private static ActiveBattle CreateBattle() => new ActiveBattle { Kind = BattleKind.Space };
    }
}
