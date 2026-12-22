using System.Numerics;
using NUnit.Framework;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Tactical;

namespace Rebellion.Tests.Tactical
{
    [TestFixture]
    public sealed class TacticalCombatUnitTests
    {
        [Test]
        public void Constructor_ReusedCampaignShip_CreatesIndependentCombatants()
        {
            CapitalShip ship = new()
            {
                InstanceID = "ship",
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
            };
            Hardpoint mount = new()
            {
                Banks = new()
                {
                    new()
                    {
                        WeaponType = HardpointWeaponType.Turbolaser,
                        Projectile = new() { Damage = 40 },
                    },
                },
            };
            ship.Components.Hardpoints.Add(mount);
            CombatUnit first = TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, 1);
            CombatUnit second = TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, 1);

            first.ApplyHullLoss(20);
            TacticalCombatDamage.ApplyComponentEvent(first, TacticalShipSystem.Engines, false);
            first.GetHardpointsFacing(TacticalWeaponArc.Forward)[0].Banks[0].Projectile.Damage = 5;

            Assert.AreEqual(100, second.Hull);
            Assert.AreEqual(0, TacticalCombatDamage.GetDamage(second, TacticalShipSystem.Engines));
            Assert.AreEqual(0, TacticalTestData.ComponentDamage(ship, TacticalShipSystem.Engines));
            Assert.AreEqual(40, mount.Banks[0].Projectile.Damage);
            Assert.AreEqual(
                40,
                second.GetHardpointsFacing(TacticalWeaponArc.Forward)[0].Banks[0].Projectile.Damage
            );
        }

        [TestCase(0, 1, 0, true)]
        [TestCase(1, 1, 1, true)]
        [TestCase(1, 1, 2, true)]
        [TestCase(0, 0, 2, false)]
        public void ApplyComponentEvent_FighterDrives_PreservesAuthoredAvailability(
            int primary,
            int backup,
            int damaged,
            bool expected
        )
        {
            Starfighter fighter = new()
            {
                InstanceID = "fighter",
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = primary,
            };
            fighter.BackupHyperdrive = backup;
            CombatUnit unit = TacticalCombatDeployment.CreateUnit(fighter, CombatSide.Attacker, 1);
            for (int index = 0; index < damaged; index++)
                TacticalCombatDamage.ApplyComponentEvent(
                    unit,
                    TacticalShipSystem.Hyperdrive,
                    false
                );

            Assert.AreEqual(expected, unit.HasHyperdrive);
        }

        [TestCase("custom-ship", null, 3.60000014f)]
        [TestCase("CSEM014", 38f, 19f)]
        public void InitializeUnit_ShipMovementCollision_UsesAuthoredOrDefaultCylinder(
            string typeID,
            float? diameter,
            float expectedRadius
        )
        {
            CapitalShip ship = CreateShip();
            ship.TypeID = typeID;
            ship.Bounds = new() { Size = new Vector3(40, 50, 60) };
            if (diameter.HasValue)
                ship.MovementCollision = new() { Cylinder = new() { Diameter = diameter.Value } };

            CombatUnit unit = TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, 1);

            Assert.AreEqual(3, unit.HalfHeight);
            Assert.AreEqual(expectedRadius, unit.CollisionRadius);
            Assert.AreEqual(new Vector3(40, 50, 60), ((CapitalShip)unit.Unit).Bounds.Size);
        }

        [Test]
        public void InitializeUnit_OrdinaryCapitalWithoutTurnCap_UsesUncappedManeuverRate()
        {
            CapitalShip ship = CreateShip();
            ship.SublightSpeed = 1;
            CombatUnit unit = TacticalCombatDeployment.CreateUnit(
                ship,
                CombatSide.Attacker,
                1
            );

            Assert.That(unit.TurnRate, Is.GreaterThan(0.001f));
            Assert.AreEqual(0, unit.MaximumTurnRate);
        }

        [Test]
        public void InitializeUnit_LargeCapitalWithAuthoredTurnCap_UsesShipTurnCap()
        {
            CapitalShip ship = CreateShip();
            ship.TypeID = "CSEM014";
            ship.SublightSpeed = 1;
            ship.TurnTimeSeconds = new() { Yaw = 2 * System.Math.PI / 0.0523598827f };
            CombatUnit unit = TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, 1);

            Assert.AreEqual(0.0523598827f, unit.MaximumTurnRate);
            Assert.AreEqual(0.0523598827f, unit.TurnRate);
        }

        [Test]
        public void Constructor_IncompleteOrdinaryCapital_RemainsActive()
        {
            CapitalShip ship = CreateShip();
            ship.ManufacturingStatus = ManufacturingStatus.Building;

            CombatUnit unit = TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, 1);

            Assert.AreEqual(CombatUnitStatus.Active, unit.Status);
        }

        [Test]
        public void Proximity_MovementMagnitudeNearFloatMidpoint_RetainsMovementArithmeticPrecision()
        {
            CombatUnit unit = TacticalCombatDeployment.CreateUnit(
                CreateShip(),
                CombatSide.Attacker,
                1
            );
            unit.CollisionRadius = 0;
            unit.Velocity = new Vector3(
                0.9999999403953552f,
                0.00048828125f,
                9.313225746154785e-10f
            );

            Assert.AreEqual(0.5f, TacticalCombatSpatialIndex.GetProximity(unit));
        }

        /// <summary>
        /// Creates a complete capital ship with a maneuver rating above its baseline turn rate.
        /// </summary>
        /// <returns>The campaign ship used to capture tactical initialization.</returns>
        private static CapitalShip CreateShip() =>
            new()
            {
                InstanceID = "ship",
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                Maneuverability = 5,
            };
    }
}
