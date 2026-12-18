using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Tactical;
using CapitalShipRank = Rebellion.Tactical.TacticalCombatDeployment.CapitalShipRank;

namespace Rebellion.Tests.Tactical
{
    [TestFixture]
    public sealed class TacticalCombatDeploymentTests
    {
        [Test]
        public void FighterDeployment_FollowingSquadrons_SplitAndKeepOriginalLeader()
        {
            CombatUnit[] fighters = new CombatUnit[12];
            for (int index = 0; index < fighters.Length; index++)
            {
                CombatUnit unit = CombatUnit.Create(
                    new Starfighter
                    {
                        InstanceID = $"fighter-{index}",
                        MaxSquadronSize = 12,
                        CurrentSquadronSize = 12,
                    }
                );
                TacticalCombatDeployment.InitializeUnit(unit, CombatSide.Attacker, index + 1);
                fighters[index] = unit;
            }
            List<TacticalCombatGroup> groups = new();

            TacticalCombatDeployment.PlaceUnits(fighters, Vector3.UnitZ, 136);
            TacticalCombatDeployment.CreateGroups(fighters, groups, Vector3.UnitZ, 12);

            Assert.That(
                fighters.Select(unit => unit.Position.X),
                Is.EqualTo(new[] { 0f, 5, -5, -10, 10, 15, -15, -20, 20, 25, -25, -30 })
            );
            Assert.AreSame(fighters[0], groups[0].PrimaryMember);
            Assert.That(groups[1].Members, Is.EqualTo(fighters.Skip(1).Take(6)));
        }

        [Test]
        public void PlaceUnits_InitialPlacement_SetsFacingBeforeFirstSteeringUpdate()
        {
            CombatUnit unit = CreateUnit(1, 12);

            TacticalCombatDeployment.PlaceUnits(new[] { unit }, -Vector3.UnitZ, 136);

            Assert.AreEqual(-Vector3.UnitZ, unit.Heading);
            Assert.AreEqual(Vector3.Zero, unit.DesiredHeading);
        }

        [TestCase(0, 0, CombatUnitStatus.Docked)]
        [TestCase(80, 0, CombatUnitStatus.Active)]
        [TestCase(0, 80, CombatUnitStatus.Active)]
        public void InitializeUnit_CarrierFighter_DeploysWithInstalledDrive(
            int primaryRating,
            int backupRating,
            CombatUnitStatus expected
        )
        {
            CapitalShip carrier = new()
            {
                InstanceID = "carrier",
                StarfighterCapacity = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter fighter = new()
            {
                InstanceID = "fighter",
                Hyperdrive = primaryRating,
                BackupHyperdrive = backupRating,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
            };
            foreach (ShipComponent part in fighter.Components.Items)
                part.CurrentHealth = 0;
            carrier.AddChild(fighter);
            fighter.SetParent(carrier);

            CombatUnit unit = TacticalCombatDeployment.CreateUnit(fighter, CombatSide.Attacker, 1);

            Assert.That(unit.Status, Is.EqualTo(expected));
        }

        [TestCase(null, 24)]
        [TestCase(ComponentDisableBehavior.Never, 24)]
        [TestCase(ComponentDisableBehavior.BattleOnly, 24)]
        [TestCase(ComponentDisableBehavior.UntilRepaired, 0)]
        public void InitializeUnit_FighterWithStoredWeaponDamage_UsesComponentPolicy(
            ComponentDisableBehavior? behavior,
            int weaponStrength
        )
        {
            Starfighter fighter = new()
            {
                InstanceID = "fighter",
                MaxSquadronSize = 12,
                CurrentSquadronSize = 7,
                LaserCannon = 2,
                LaserRange = 20,
            };
            Hardpoint mount = fighter.Components.Hardpoints.Single();
            mount.CurrentHealth = 0;
            mount.DisableBehavior = behavior;

            CombatUnit unit = TacticalCombatDeployment.CreateUnit(fighter, CombatSide.Defender, 1);

            Assert.AreEqual(
                weaponStrength,
                unit.GetWeaponStrength(TacticalWeaponArc.Forward, HardpointWeaponType.LaserCannon)
            );
            Assert.AreEqual(7, unit.InitialSquadronSize);
            Assert.That(mount.CurrentHealth, Is.Zero);
        }

        [Test]
        public void Constructor_InstalledLaserWithZeroRange_ClassifiesArmedLaserDeployment()
        {
            CombatUnit unit = CreateUnit(1, 0);

            CapitalShipRank deployment = new(unit);

            Assert.AreEqual(1, deployment.Category);
            Assert.AreEqual(-1.96f, deployment.Score);
        }

        [Test]
        public void Constructor_EngineDamageAfterCapture_RetainsEntryScore()
        {
            CombatUnit unit = CreateUnit(1, 12);
            CapitalShipRank deployment = new(unit);
            for (int damage = 0; damage < 4; damage++)
                TacticalCombatDamage.ApplyComponentEvent(unit, TacticalShipSystem.Engines, false);

            Assert.AreEqual(0, TacticalCombatMotion.GetSpeed(unit));
            Assert.AreEqual(-120001.96f, deployment.Score);
        }

        [Test]
        public void Compare_EqualScores_UsesUnsignedRegistrationOrder()
        {
            CapitalShipRank last = new(CreateUnit(-1, 12));
            CapitalShipRank first = new(CreateUnit(1, 12));

            Assert.Greater(CapitalShipRank.Compare(last, first), 0);
        }

        /// <summary>
        /// Captures a complete capital ship with one installed laser battery.
        /// </summary>
        /// <param name="index">The battle registration identifier.</param>
        /// <param name="range">The laser range.</param>
        /// <returns>The deployed capital ship.</returns>
        private static CombatUnit CreateUnit(int index, int range)
        {
            CapitalShip ship = new()
            {
                InstanceID = "deployment-" + index,
                MaxHullStrength = 1000,
                CurrentHullStrength = 1000,
                SublightSpeed = 4,
                SublightEngine = new SublightEngine(),
                Hyperdrive = 1,
                WeaponRecharge = 10,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.LaserCannon, new[] { 5, 0, 0, 0, range });
            return TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, index);
        }
    }
}
