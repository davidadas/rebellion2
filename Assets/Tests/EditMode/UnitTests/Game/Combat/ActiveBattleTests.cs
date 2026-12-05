using System;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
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
            battle.Resume.Commands.Add(
                new ActiveBattle.CommandState
                {
                    Kind = ActiveBattle.CommandKind.Fire,
                    SourceID = "ship",
                    BatteryComponentIDs = new[] { "bow-turbolaser-1", "bow-turbolaser-2" },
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
            Assert.AreEqual(1u, restored.GetDamage(TacticalShipSystem.Engines));
            Assert.AreEqual(1, ((CapitalShip)restored.Unit).SystemDamage.Engines);
            Assert.AreEqual("ship", restored.InstanceID);
            Assert.AreEqual(
                unit.GetBatteryCharge(TacticalWeaponArc.Forward),
                restored.GetBatteryCharge(TacticalWeaponArc.Forward)
            );
        }

        [Test]
        public void GameRootSerialization_AuthoredMounts_SharesArcChargeAcrossReload()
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
                SublightEngine = new SublightEngine { Thrust = 10 },
            };
            foreach (int damage in new[] { 7, 11 })
                source
                    .GetHardpoints()
                    .Add(
                        new Hardpoint
                        {
                            Position = new(2, 0.5f, damage),
                            FacingDegrees = 90,
                            GroupIndex = (int)TacticalWeaponArc.Starboard,
                            FiringArcs = new()
                            {
                                new() { StartDegrees = 347.5f, SweepDegrees = 25 },
                            },
                            Weapon = new WeaponData
                            {
                                WeaponType = HardpointWeaponType.LaserCannon,
                                Projectile = new() { Damage = damage },
                                Range = 200,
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
            Assert.AreEqual(6, restored.GetBatteryCharge(TacticalWeaponArc.Starboard));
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
