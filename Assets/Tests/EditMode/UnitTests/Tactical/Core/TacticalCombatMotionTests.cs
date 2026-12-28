using System.Numerics;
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
    public sealed class TacticalCombatMotionTests
    {
        [TestCase(1)]
        [TestCase(9)]
        public void Advance_StationInMobileFormation_StaysPutWithoutSlowingTheShip(float command)
        {
            CombatUnit station = TacticalCombatDeployment.CreateUnit(
                new CapitalShip
                {
                    InstanceID = "station",
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                CombatSide.Attacker,
                1
            );
            CombatUnit ship = CreateCapital(2);
            station.CommandBudget = ship.CommandBudget = command;
            station.Position = new Vector3(50, 0, 0);
            Vector3 stationPosition = station.Position;
            Vector3 shipPosition = ship.Position;
            TacticalCombatGroup group = new(3, new[] { ship, station }, Vector3.UnitZ);
            group.Formation.Refresh(0);
            group.Formation.SetPosition(new Vector3(0, 0, 100));
            TacticalCombatSpatialIndex spatial = new(new[] { ship, station });
            TacticalCombatMotion motion = new();

            for (int step = 0; step < 3; step++)
            {
                motion.Advance(station, group, null, 1000, spatial, 1000);
                motion.Advance(ship, group, null, 1000, spatial, 1000);
            }

            Assert.AreEqual(0, TacticalCombatMotion.GetSpeed(station));
            Assert.AreEqual(TacticalCombatMotion.GetSpeed(ship), group.Formation.MovementSpeed);
            Assert.AreEqual(stationPosition, station.Position);
            Assert.AreNotEqual(shipPosition, ship.Position);
        }

        [Test]
        public void Advance_UnorderedPosition_UsesLowerBattleBoundary()
        {
            CombatUnit unit = TacticalCombatDeployment.CreateUnit(
                new CapitalShip
                {
                    InstanceID = "ship",
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                CombatSide.Attacker,
                1
            );
            unit.Position = new Vector3(float.NaN, float.NaN, float.NaN);
            TacticalCombatGroup group = new(2, new[] { unit }, Vector3.UnitZ);
            TacticalCombatSpatialIndex spatial = new(new[] { unit });
            TacticalCombatMotion motion = new();

            motion.Advance(unit, group, null, 100, spatial, 16);

            Assert.AreEqual(new Vector3(-100 * 0.6666667f), unit.Position);
        }

        [Test]
        public void Advance_FighterWithMinimumPositiveMovement_StillTurns()
        {
            CombatUnit unit = CreateFighter();
            unit.CommandBudget = float.Epsilon;
            TacticalCombatGroup group = new(2, new[] { unit }, Vector3.UnitX);
            TacticalCombatSpatialIndex spatial = new(new[] { unit });
            TacticalCombatMotion motion = new();

            motion.Advance(unit, group, null, 100, spatial, 1000);

            Assert.AreEqual(float.Epsilon, TacticalCombatMotion.GetSpeed(unit));
            Assert.That(unit.Heading.X, Is.GreaterThan(0));
        }

        [Test]
        public void Advance_FighterWithUnorderedElapsed_PreservesHeading()
        {
            CombatUnit unit = CreateFighter();
            TacticalCombatGroup group = new(2, new[] { unit }, Vector3.UnitX);
            TacticalCombatSpatialIndex spatial = new(new[] { unit });
            TacticalCombatMotion motion = new();

            motion.Advance(unit, group, null, 100, spatial, float.NaN);

            Assert.AreEqual(Vector3.UnitZ, unit.Heading);
        }

        [Test]
        public void Advance_CapitalFollowingDistantSlot_UsesFullForwardSpeedAndReducedClimbSpeed()
        {
            CombatUnit unit = CreateCapital(1);
            TacticalCombatGroup group = new(2, new[] { unit }, Vector3.UnitZ);
            group.Formation.Refresh(0);
            group.Formation.SetPosition(new Vector3(0, 10, 20));
            TacticalCombatSpatialIndex spatial = new(new[] { unit });
            TacticalCombatMotion motion = new();
            float fullStep = TacticalCombatMotion.GetSpeed(unit) * 0.05f;

            motion.Advance(unit, group, null, 1000, spatial, 50);

            Assert.Zero(unit.Position.Z);
            Assert.That(unit.Position.Y, Is.EqualTo(fullStep * 0.4f).Within(0.00001f));

            motion.Advance(unit, group, null, 1000, spatial, 50);

            Assert.That(unit.Position.Z, Is.EqualTo(fullStep).Within(0.00001f));
            Assert.That(unit.Position.Y, Is.EqualTo(fullStep * 0.8f).Within(0.00001f));
        }

        [TestCase(int.MinValue, 1, 6)]
        [TestCase(1, int.MinValue, -6)]
        public void Advance_EqualHeightCapitalWithHighBitRegistration_UsesUnsignedAvoidanceOrder(
            int movingIndex,
            int neighborIndex,
            float expectedHeight
        )
        {
            CombatUnit unit = CreateCapital(movingIndex);
            CombatUnit neighbor = CreateCapital(neighborIndex);
            TacticalCombatGroup group = new(2, new[] { unit }, Vector3.UnitZ);
            group.Formation.Refresh(0);
            group.SetWaypoint(new Vector3(0, 0, 100));
            group.Advance(1000, 1000, 0);
            TacticalCombatSpatialIndex spatial = new(new[] { unit, neighbor });
            TacticalCombatMotion motion = new();

            motion.Advance(unit, group, null, 1000, spatial, 1000);

            Assert.AreEqual(expectedHeight, unit.Position.Y);
        }

        /// <summary>
        /// Creates a moving capital ship with an explicit battle registration key.
        /// </summary>
        /// <param name="index">The battle registration key.</param>
        /// <returns>The complete tactical ship.</returns>
        private static CombatUnit CreateCapital(int index) =>
            TacticalCombatDeployment.CreateUnit(
                new CapitalShip
                {
                    InstanceID = $"ship-{index}",
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                    SublightSpeed = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                CombatSide.Attacker,
                index
            );

        /// <summary>
        /// Creates a squadron whose stored direction can turn toward a group heading.
        /// </summary>
        /// <returns>The complete tactical squadron.</returns>
        private static CombatUnit CreateFighter()
        {
            CombatUnit unit = CombatUnit.Create(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    Agility = 5,
                }
            );
            ((Starfighter)unit.Unit).Components.Items.Add(new SublightEngine());
            TacticalCombatDeployment.InitializeUnit(unit, CombatSide.Attacker, 1);
            return unit;
        }
    }
}
