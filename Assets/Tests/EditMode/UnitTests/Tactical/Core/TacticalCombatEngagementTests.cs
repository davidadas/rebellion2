using System;
using NUnit.Framework;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tactical;

namespace Rebellion.Tests.Tactical
{
    [TestFixture]
    public sealed class TacticalCombatEngagementTests
    {
        [Test]
        public void Update_AgainstFighters_UsesIonBatteryRangeInStandOffScore()
        {
            CapitalShip ship = new()
            {
                InstanceID = "capital",
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                WeaponRecharge = 10,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.IonCannon, new[] { 10, 0, 0, 0, 35 });
            ship.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 10, 0, 0, 0, 50 });
            CombatUnit capital = TacticalCombatDeployment.CreateUnit(
                ship,
                CombatSide.Defender,
                1000001
            );
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    LaserCannon = 1,
                    LaserRange = 12,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                CombatSide.Attacker,
                1
            );
            TacticalCombatEngagement engagement = new();

            engagement.Update(new[] { capital }, fighter, false);

            Assert.AreEqual(12, engagement.MinimumRange);
            Assert.AreEqual(35, engagement.MaximumRange);
        }

        [Test]
        public void GetAttackRate_CapitalAssessment_RetainsFinalDivisionUntilConsumerStore()
        {
            CombatUnit unit = CreateCapital(631, 1000, 11, 7, 13, 7);

            double attack = TacticalCombatEngagement.GetAttackRate(unit, null);

            Assert.AreEqual(0x4008e43044970b09L, BitConverter.DoubleToInt64Bits(attack));
        }

        [Test]
        public void GetAttackRate_PartialFighterHull_AddsLiveLaneContributionsBeforeStore()
        {
            CombatUnit unit = CreateFighter();

            double attack = TacticalCombatEngagement.GetAttackRate(unit, null);

            Assert.AreEqual(0x400dfbceba84b7f9L, BitConverter.DoubleToInt64Bits(attack));
        }

        [Test]
        public void GetAttackRate_UnshieldedCapital_RoundsTorpedoBudgetBeforeSecondHullScaling()
        {
            CombatUnit unit = CreateFighter();
            CombatUnit target = CreateCapital(100, 100, 0, 0, 0, 0);

            double attack = TacticalCombatEngagement.GetAttackRate(unit, target);

            Assert.AreEqual(0x40238f362c121be0L, BitConverter.DoubleToInt64Bits(attack));
        }

        [Test]
        public void GetAttackRate_CombinedMountCountAboveSignedRange_UsesUnsignedNormalization()
        {
            CombatUnit unit = CreateCapital(100, 100, int.MaxValue, int.MaxValue, 0, 1);

            double attack = TacticalCombatEngagement.GetAttackRate(unit, null);

            Assert.AreEqual(0x3fe2ac0837a978cfL, BitConverter.DoubleToInt64Bits(attack));
        }

        [Test]
        public void Update_DisabledTimedMounts_UsesOnlyOperationalRangeAndAttackRate()
        {
            CapitalShip ship = new()
            {
                InstanceID = "source",
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
            };
            ship.Components.Hardpoints.Add(
                new Hardpoint
                {
                    Banks = new()
                    {
                        new()
                        {
                            WeaponType = HardpointWeaponType.LaserCannon,
                            Range = 15,
                            MinCooldownSeconds = 1,
                            Projectile = new() { Damage = 2 },
                        },
                    },
                }
            );
            ship.Components.Hardpoints.Add(
                new Hardpoint
                {
                    Health = 10,
                    CurrentHealth = 0,
                    Banks = new()
                    {
                        new()
                        {
                            WeaponType = HardpointWeaponType.LaserCannon,
                            Range = 200,
                            MinCooldownSeconds = 1,
                            Projectile = new() { Damage = 100 },
                        },
                    },
                }
            );
            CombatUnit unit = TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, 1);
            CombatUnit target = CreateCapital(100, 100, 0, 0, 0, 0);
            TacticalCombatEngagement engagement = new();

            engagement.Update(new[] { unit }, target, closeAttack: false);

            Assert.AreEqual(15, engagement.MaximumRange);
            Assert.AreEqual(15, TacticalCombatFireControl.GetMaximumRange(unit));
            Assert.AreEqual(2, TacticalCombatEngagement.GetAttackRate(unit, target));
        }

        [Test]
        public void GetAttackRate_UnorderedFighterHull_ReturnsZero()
        {
            CombatUnit unit = CreateFighter();
            unit.RestorePools(float.NaN, 0);

            Assert.AreEqual(0, TacticalCombatEngagement.GetAttackRate(unit, null));
        }

        /// <summary>
        /// Captures a capital with a single authored forward battery.
        /// </summary>
        /// <param name="hull">The surviving hull pool.</param>
        /// <param name="maximumHull">The complete hull pool.</param>
        /// <param name="lasers">The forward laser mounts.</param>
        /// <param name="ions">The forward ion mounts.</param>
        /// <param name="turbolasers">The forward heavy mounts.</param>
        /// <param name="recharge">The authored recharge rate.</param>
        /// <returns>The captured capital ship.</returns>
        private static CombatUnit CreateCapital(
            int hull,
            int maximumHull,
            int lasers,
            int ions,
            int turbolasers,
            int recharge
        )
        {
            CapitalShip ship = new()
            {
                InstanceID = "capital",
                MaxHullStrength = maximumHull,
                CurrentHullStrength = hull,
                WeaponRecharge = recharge,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.LaserCannon, new[] { lasers, 0, 0, 0, 10 });
            ship.SetPrimaryWeapon(HardpointWeaponType.IonCannon, new[] { ions, 0, 0, 0, 10 });
            ship.SetPrimaryWeapon(
                HardpointWeaponType.Turbolaser,
                new[] { turbolasers, 0, 0, 0, 10 }
            );
            return TacticalCombatDeployment.CreateUnit(ship, CombatSide.Defender, 1000001);
        }

        /// <summary>
        /// Captures a twelve-craft squadron and applies a partial hull loss after entry.
        /// </summary>
        /// <returns>The squadron with active laser, ion, and torpedo payloads.</returns>
        private static CombatUnit CreateFighter()
        {
            CombatUnit unit = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    LaserCannon = 5,
                    IonCannon = 2,
                    Torpedoes = 3,
                    Hyperdrive = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                CombatSide.Attacker,
                1
            );
            unit.ApplyHullLoss(23);
            return unit;
        }
    }
}
