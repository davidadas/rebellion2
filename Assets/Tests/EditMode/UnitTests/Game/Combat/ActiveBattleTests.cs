using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Tactical;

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

            ActiveBattle restored = SerializationHelper.Deserialize<ActiveBattle>(xml);
            CombatUnit restoredCombatant = restored.GetCombatant("ship");

            Assert.IsNotNull(restoredCombatant);
            Assert.AreEqual("planet", restored.PlanetInstanceID);
            Assert.AreEqual(75, ((CapitalShip)restoredCombatant.Unit).CurrentHullStrength);
            Assert.IsTrue(restoredCombatant.TractorCommandPending);
            Assert.AreEqual(combatant.MovementDelay, restoredCombatant.MovementDelay);
            Assert.IsTrue(restored.Resume.Groups[0].PrimaryTargetLost);
            ActiveBattle.NotificationState cue = restored.Resume.Notifications.Pending.Single();
            Assert.AreEqual("FighterSelection", cue.CueName);
            Assert.AreEqual("faction", cue.FactionInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GameRootSerialization_QueuedShots_KeepsBothBanksOnOneHardpoint(bool isFighter)
        {
            BaseSceneNode ship = isFighter
                ? new Starfighter { CurrentSquadronSize = 1 }
                : new CapitalShip();
            ship.InstanceID = "ship";
            ship.OwnerInstanceID = "faction";
            ShipComponentCollection components = ship is Starfighter fighter
                ? fighter.Components
                : ((CapitalShip)ship).Components;
            components.Hardpoints.Add(
                new Hardpoint
                {
                    ComponentID = "turret",
                    Banks = new()
                    {
                        new()
                        {
                            BankID = "short",
                            WeaponType = HardpointWeaponType.LaserCannon,
                            Projectile = new ProjectileData { Speed = 100 },
                        },
                        new()
                        {
                            BankID = "long",
                            WeaponType = HardpointWeaponType.LaserCannon,
                            Projectile = new ProjectileData { Speed = 500 },
                        },
                    },
                }
            );
            ActiveBattle battle = CreateBattle();
            battle.AddCombatant(ship);
            battle.Resume = new ActiveBattle.ResumeState
            {
                Commands =
                {
                    new()
                    {
                        Kind = ActiveBattle.CommandKind.FireWeapon,
                        SourceID = "ship",
                        ComponentID = "turret",
                        BankID = "short",
                        Weapon = HardpointWeaponType.LaserCannon,
                    },
                    new()
                    {
                        Kind = ActiveBattle.CommandKind.Hit,
                        SourceID = "ship",
                        ComponentID = "turret",
                        BankID = "long",
                        Weapon = HardpointWeaponType.LaserCannon,
                    },
                    new() { Kind = ActiveBattle.CommandKind.Fire, SourceID = "ship" },
                },
            };
            XElement xml = XElement.Parse(
                SerializationHelper.Serialize(new GameRoot { ActiveBattle = battle })
            );
            XElement[] commands = xml.Descendants("Command").ToArray();
            Assert.AreEqual("short", (string)commands[0].Element("BankID"));
            Assert.AreEqual("long", (string)commands[1].Element("BankID"));
            Assert.IsNull(commands[2].Element("BankID"));

            ActiveBattle restored = SerializationHelper
                .Deserialize<GameRoot>(xml.ToString())
                .ActiveBattle;
            BaseSceneNode restoredShip = restored.GetCombatant("ship").Unit;
            Hardpoint mount = (
                restoredShip is Starfighter squadron
                    ? squadron.GetHardpoints()
                    : ((CapitalShip)restoredShip).GetHardpoints()
            ).Single();
            CollectionAssert.AreEqual(
                new[] { 100f, 500f },
                restored
                    .Resume.Commands.Take(2)
                    .Select(command =>
                        mount.Banks.Single(bank => bank.BankID == command.BankID).Projectile.Speed
                    )
            );

            commands[0].Element("BankID").Remove();
            commands[1].SetElementValue("BankID", "missing");
            Exception missing = Assert.Catch(() =>
                SerializationHelper.Deserialize<GameRoot>(xml.ToString())
            );
            Assert.That(
                missing.GetBaseException(),
                Is.TypeOf<InvalidDataException>().With.Message.Contains("bank ID")
            );

            commands[0].SetElementValue("BankID", "short");
            Exception unknown = Assert.Catch(() =>
                SerializationHelper.Deserialize<GameRoot>(xml.ToString())
            );
            Assert.That(
                unknown.GetBaseException(),
                Is.TypeOf<InvalidDataException>().With.Message.Contains("missing")
            );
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
                        <RecoveryPaths><FlightPath><Waypoint X=""-5"" /></FlightPath></RecoveryPaths>
                      </StarfighterBay>
                      <StarfighterBay ComponentID=""starboard"">
                        <Capacity>3</Capacity>
                        <LaunchDelaySeconds>7</LaunchDelaySeconds>
                        <RecoveryPaths><FlightPath><Waypoint X=""5"" /></FlightPath></RecoveryPaths>
                      </StarfighterBay>
                    </Components>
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
                                new()
                                {
                                    FighterID = "landed",
                                    Phase = ActiveBattle.RecoveryPhase.LandingQueued,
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
            ActiveBattle.RecoveryState recovery = starboard.Recoveries[0];
            Assert.AreEqual("returning", recovery.FighterID);
            Assert.AreEqual(ActiveBattle.RecoveryPhase.Approaching, recovery.Phase);
            Assert.IsTrue(recovery.HoldsReservation);
            Assert.AreEqual("landed", starboard.Recoveries[1].FighterID);
            Assert.IsFalse(starboard.Recoveries[1].HoldsReservation);

            StarfighterBay[] bays = restoredShip.GetComponents().OfType<StarfighterBay>().ToArray();
            CollectionAssert.AreEqual(
                carrierState.Bays.Select(bay => bay.ComponentID),
                bays.Select(bay => bay.ComponentID)
            );
            CollectionAssert.AreEqual(new[] { 3d, 7d }, bays.Select(bay => bay.LaunchDelaySeconds));
            CollectionAssert.AreEqual(
                new[] { -5f, 5f },
                bays.Select(bay => bay.RecoveryPaths.Single().Waypoints.Single().X)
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

        [TestCase("<LaunchQueue><UnitID>docked</UnitID></LaunchQueue>", "assigned more than once")]
        [TestCase("<Recovered><UnitID>docked</UnitID></Recovered>", "assigned more than once")]
        [TestCase(
            "<Recoveries><Recovery><FighterID>unknown</FighterID></Recovery></Recoveries>",
            "unknown fighter"
        )]
        [TestCase("<LaunchQueue><UnitID>carrier</UnitID></LaunchQueue>", "unknown fighter")]
        [TestCase("<LaunchQueue><UnitID>opposing</UnitID></LaunchQueue>", "another faction")]
        [TestCase("<Recovered><UnitID>opposing</UnitID></Recovered>", "another faction")]
        [TestCase(
            "<Recoveries><Recovery><FighterID>opposing</FighterID></Recovery></Recoveries>",
            "another faction"
        )]
        public void GameRootSerialization_InvalidFighterAssignment_RejectsTheSave(
            string assignment,
            string expectedError
        )
        {
            ActiveBattle battle = CreateBattle();
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = "faction",
            };
            carrier.Components.Items.Add(new StarfighterBay { ComponentID = "port", Capacity = 2 });
            carrier.Components.Items.Add(
                new StarfighterBay { ComponentID = "starboard", Capacity = 2 }
            );
            battle.AddCombatant(carrier);
            battle.AddCombatant(
                new Starfighter
                {
                    InstanceID = "docked",
                    OwnerInstanceID = "faction",
                    CurrentSquadronSize = 1,
                }
            );
            battle.AddCombatant(
                new Starfighter
                {
                    InstanceID = "opposing",
                    OwnerInstanceID = "opponent",
                    CurrentSquadronSize = 1,
                }
            );
            battle.Resume = new ActiveBattle.ResumeState
            {
                Carriers =
                {
                    new()
                    {
                        UnitID = "carrier",
                        Bays =
                        {
                            new() { ComponentID = "port", LaunchQueue = { "docked" } },
                            new() { ComponentID = "starboard" },
                        },
                    },
                },
            };
            XElement xml = XElement.Parse(
                SerializationHelper.Serialize(new GameRoot { ActiveBattle = battle })
            );
            xml.Descendants("Bay").Last().Add(XElement.Parse(assignment));

            Exception error = Assert.Catch(() =>
                SerializationHelper.Deserialize<GameRoot>(xml.ToString())
            );
            Assert.That(
                error.GetBaseException(),
                Is.TypeOf<InvalidDataException>().With.Message.Contains(expectedError)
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

        [Test]
        public void GameRootSerialization_ActiveBattle_RoundTripsLiveDamageAndPosition()
        {
            GameRoot game = new GameRoot { ActiveBattle = CreateBattle() };
            CombatUnit unit = game.ActiveBattle.AddCombatant(
                new CapitalShip
                {
                    InstanceID = "ship",
                    OwnerInstanceID = "owner",
                    SublightEngine = new SublightEngine(),
                    MaxHullStrength = 1000,
                    CurrentHullStrength = 1000,
                }
            );
            TacticalCombatDeployment.InitializeUnit(unit, CombatSide.Attacker, 1);
            unit.Position = new Vector3(12, 0, -48);
            unit.ApplyHullLoss(99.5f);
            TacticalCombatDamage.ApplyComponentEvent(
                unit,
                TacticalShipSystem.Engines,
                isRepair: false
            );

            string xml = SerializationHelper.Serialize(game);
            Assert.That(
                xml,
                Does.Contain("<Hull>900.5</Hull>").And.Not.Contain("<ComponentDamage>")
            );
            CombatUnit restored = SerializationHelper
                .Deserialize<GameRoot>(xml)
                .ActiveBattle.GetCombatant("ship");

            Assert.AreEqual(unit.Position, restored.Position);
            Assert.AreEqual(900.5f, restored.Hull);
            Assert.AreEqual(
                1u,
                TacticalCombatDamage.GetDamage(restored, TacticalShipSystem.Engines)
            );
            Assert.AreEqual(75, ((CapitalShip)restored.Unit).SublightEngine.CurrentHealth);
            Assert.AreEqual("ship", restored.InstanceID);
            Assert.AreEqual(
                unit.GetBatteryCharge(TacticalWeaponArc.Forward),
                restored.GetBatteryCharge(TacticalWeaponArc.Forward)
            );
        }

        [Test]
        public void GameRootSerialization_AuthoredMounts_RestoreIndependentCharge()
        {
            GameRoot game = new() { ActiveBattle = CreateBattle() };
            CapitalShip source = new()
            {
                InstanceID = "ship",
                OwnerInstanceID = "owner",
                CurrentHullStrength = 100,
                MaxHullStrength = 100,
                SublightSpeed = 10,
                Maneuverability = 3,
            };
            foreach (int damage in new[] { 7, 11 })
                source.Components.Hardpoints.Add(
                    new Hardpoint
                    {
                        Position = new(2, 0.5f, damage),
                        FacingDegrees = 90,

                        FiringArcs = new()
                        {
                            new() { StartDegrees = 347.5f, SweepDegrees = 25 },
                        },
                        Banks = new()
                        {
                            new()
                            {
                                WeaponType = HardpointWeaponType.LaserCannon,
                                Projectile = new() { Damage = damage },
                                Range = 200,
                            },
                        },
                    }
                );
            Assert.AreEqual(
                18,
                source.GetWeaponStrength(
                    HardpointWeaponType.LaserCannon,
                    TacticalWeaponArc.Starboard
                )
            );
            Assert.AreEqual(200, source.GetWeaponRange(HardpointWeaponType.LaserCannon));
            CombatUnit unit = game.ActiveBattle.AddCombatant(source);
            TacticalCombatDeployment.InitializeUnit(unit, CombatSide.Attacker, 1);
            unit.DischargeBattery(TacticalWeaponArc.Starboard, HardpointWeaponType.LaserCannon);
            TacticalCombatFireControl.RechargeBatteries(unit, 1, 6);

            string xml = SerializationHelper.Serialize(game);
            Assert.That(xml, Does.Contain("<Hardpoints>").And.Not.Contain("<HardpointGroups>"));
            Assert.That(xml, Does.Contain("<Position X=\"2\" Y=\"0.5\" Z=\"7\""));
            Assert.That(xml, Does.Not.Contain("<Arc>Starboard</Arc>"));
            CombatUnit restored = SerializationHelper
                .Deserialize<GameRoot>(xml)
                .ActiveBattle.GetCombatant("ship");

            Assert.AreEqual(
                0,
                restored.GetWeaponStrength(
                    TacticalWeaponArc.Forward,
                    HardpointWeaponType.LaserCannon
                )
            );
            Assert.AreEqual(
                18,
                restored.GetWeaponStrength(
                    TacticalWeaponArc.Starboard,
                    HardpointWeaponType.LaserCannon
                )
            );
            Assert.AreEqual(
                200,
                restored.GetWeaponRange(
                    TacticalWeaponArc.Starboard,
                    HardpointWeaponType.LaserCannon
                )
            );
            Assert.AreEqual(
                unit.GetBatteryCharge(TacticalWeaponArc.Starboard),
                restored.GetBatteryCharge(TacticalWeaponArc.Starboard)
            );
            for (int index = 0; index < unit.BatteryCount; index++)
                Assert.AreEqual(unit.GetBatteryCharge(index), restored.GetBatteryCharge(index));
            Assert.AreEqual(10, ((CapitalShip)restored.Unit).SublightSpeed);
            TacticalCombatFireControl.RechargeBatteries(restored, 1, 12);
            Assert.IsTrue(restored.IsBatteryReady(TacticalWeaponArc.Starboard));
            Assert.AreEqual(
                25,
                restored
                    .GetHardpointsFacing(TacticalWeaponArc.Starboard)[0]
                    .FiringArcs[0]
                    .SweepDegrees
            );
            Assert.AreEqual(
                new Vector3(2, 0.5f, 7),
                restored.GetHardpointsFacing(TacticalWeaponArc.Starboard)[0].Position
            );
            Assert.AreNotSame(
                source.GetHardpoints()[0],
                unit.GetHardpointsFacing(TacticalWeaponArc.Starboard)[0]
            );
        }

        /// <summary>
        /// Creates an empty space battle for a test.
        /// </summary>
        /// <returns>The new battle.</returns>
        private static ActiveBattle CreateBattle() => new ActiveBattle { Kind = BattleKind.Space };
    }
}
