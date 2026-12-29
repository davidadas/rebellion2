using System.Numerics;
using NUnit.Framework;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tactical;
using BitConverter = global::System.BitConverter;

namespace Rebellion.Tests.Tactical
{
    [TestFixture]
    public sealed class TacticalCombatGroupTests
    {
        [Test]
        public void Advance_CapitalAtBufferedRangeBoundary_StopsUsingStoredMovementDistance()
        {
            CapitalShip ship = new()
            {
                InstanceID = "member",
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                SublightSpeed = 1,
                WeaponRecharge = 1,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 1, 1, 1, 1, 6 });
            CombatUnit member = TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, 1);
            CombatUnit target = TacticalCombatDeployment.CreateUnit(
                new CapitalShip
                {
                    InstanceID = "target",
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                },
                CombatSide.Defender,
                1000001
            );
            target.Position = new Vector3(3.999999761581421f, 0.001953125f, 3.725290298461914e-9f);
            TacticalCombatGroup group = new(10, new[] { member }, Vector3.UnitZ);
            group.SetTarget(target);
            group.Refresh(new[] { member, target }, 0);
            Assert.AreEqual(5, group.Engagement.MinimumRange);
            Assert.AreEqual(6, group.Engagement.MaximumRange);
            Assert.That(group.Formation.MovementSpeed, Is.GreaterThan(0));

            group.Advance(1000, 100, 0);

            Assert.AreEqual(Vector3.Zero, group.Formation.Position);
            Assert.AreEqual(Vector3.Zero, group.Formation.Velocity);
        }

        [Test]
        public void Advance_AssignedFiringLane_ApproachesAndHoldsAtRange()
        {
            CombatUnit member = CreateCapital(1, new[] { 1, 1, 1, 1, 35 }, speed: 1);
            member.Position = new Vector3(0, 0, -30);
            CombatUnit target = CreateCapital(
                1000001,
                new[] { 0, 0, 0, 0, 0 },
                CombatSide.Defender
            );
            TacticalCombatGroup group = new(10, new[] { member }, Vector3.UnitZ);
            Vector3 firingPosition = new(0, 10, -30);
            group.ApplyTarget(target, false, firingPosition);
            group.Refresh(new[] { member, target }, 0);

            group.Advance(1000, 100, 0);

            Assert.Greater(group.Formation.Position.Y, 0);
            Vector3 settled =
                Vector3.Normalize(firingPosition) * group.Engagement.FiringPositionRange;
            group.Formation.SetPosition(settled);
            target.Position = new Vector3(0, 0, -3);

            group.Advance(1000, 100, 0);

            Assert.AreEqual(settled, group.Formation.Position);
            Assert.AreEqual(Vector3.Zero, group.Formation.Velocity);
            Assert.IsTrue(group.CaptureState(true).AttackApproachDirection.HasValue);

            group.RemoveTarget(target, requested: false);

            Assert.IsNull(group.CaptureState(true).AttackApproachDirection);
        }

        [TestCase(46f, false)]
        [TestCase(47.6f, false)]
        [TestCase(47.9f, true)]
        public void GetMemberMovement_WithinFormationTolerance_ClosesOnlyWhenOutOfRange(
            float distance,
            bool shouldClose
        )
        {
            CombatUnit leader = CreateCapital(1, new[] { 1, 1, 1, 1, 17 });
            CombatUnit member = CreateCapital(2, new[] { 1, 1, 1, 1, 50 });
            member.Position = new Vector3(-12, 0, -0.9f);
            CombatUnit target = CreateCapital(
                1000001,
                new[] { 0, 0, 0, 0, 0 },
                CombatSide.Defender
            );
            target.Position = new Vector3(0, 0, distance);
            TacticalCombatGroup group = new(10, new[] { leader, member }, Vector3.UnitZ);
            group.SetTarget(target);
            group.Refresh(new[] { leader, member, target }, 0);

            group.Advance(50, 106, 0);

            Assert.AreEqual(Vector3.Zero, group.Formation.Position);
            Assert.AreEqual(Vector3.Zero, group.Formation.Velocity);
            Vector3 movement = group.GetMemberMovement(member, 106, null);
            Assert.AreEqual(0, movement.X);
            Assert.AreEqual(0, movement.Y);
            if (shouldClose)
                Assert.Greater(movement.Z, 0);
            else
                Assert.AreEqual(0, movement.Z);
        }

        [Test]
        public void GetMemberMovement_MixedRanges_OnlyShortRangeShipAdvancesAndReturnsWhenCleared()
        {
            CombatUnit leader = CreateCapital(1, new[] { 1, 1, 1, 1, 50 });
            CombatUnit member = CreateCapital(2, new[] { 1, 1, 1, 1, 17 });
            member.Position = new Vector3(-12, 0, 0);
            CombatUnit target = CreateCapital(1000001, new int[5], CombatSide.Defender);
            target.Position = new Vector3(0, 0, 30);
            TacticalCombatGroup group = new(10, new[] { leader, member }, Vector3.UnitZ);
            group.SetTarget(target);
            group.Refresh(new[] { leader, member, target }, 0);
            group.Advance(50, 106, 0);

            Vector3 movement = group.GetMemberMovement(member, 106, null);

            Assert.AreEqual(Vector3.Zero, group.GetMemberMovement(leader, 106, null));
            Assert.AreEqual(0, movement.X);
            Assert.AreEqual(0, movement.Y);
            Assert.That(movement.Z, Is.InRange(17f, 20f));
            member.Position += movement;
            Assert.LessOrEqual(Vector3.Distance(member.Position, target.Position), 17);
            Assert.AreEqual(Vector3.Zero, group.GetMemberMovement(member, 106, null));
            group.RemoveTarget(target, requested: false);
            Assert.AreEqual(-movement, group.GetMemberMovement(member, 106, null));
        }

        [TestCase(false, 1f)]
        [TestCase(true, 1f)]
        [TestCase(true, 0.5f)]
        public void GetMemberMovement_TargetPullsAway_LineCatchesUpWithoutTurningWingBack(
            bool restore,
            float traveledFraction
        )
        {
            CombatUnit leader = CreateCapital(1, new[] { 1, 1, 1, 1, 17 }, speed: 10);
            CombatUnit wing = CreateCapital(2, new[] { 1, 1, 1, 1, 17 }, speed: 10);
            wing.Position = new Vector3(-12, 0, 0);
            CombatUnit target = CreateCapital(1000001, new int[5], CombatSide.Defender);
            target.Position = new Vector3(0, 0, 15);
            TacticalCombatGroup group = new(10, new[] { leader, wing }, Vector3.UnitZ);
            group.SetTarget(target);
            group.Refresh(new[] { leader, wing, target }, 0);
            group.Advance(50, 106, 0);
            wing.Position += traveledFraction * group.GetMemberMovement(wing, 106, null);
            Assert.Greater(wing.Position.Z, 1);

            if (restore)
            {
                string xml = SerializationHelper.Serialize(group.Formation.CaptureState());
                var state = SerializationHelper.Deserialize<ActiveBattle.FormationState>(xml);
                group.Formation.RestoreState(state, id => id == leader.InstanceID ? leader : wing);
            }
            target.Position += 25 * Vector3.UnitZ;
            group.Advance(50, 106, 0);
            Assert.Greater(group.Formation.Velocity.Z, 0);
            Assert.Less(group.Formation.GetMemberMovement(wing).Z, -1);
            Assert.That(group.GetMemberMovement(wing, 106, null), Is.EqualTo(Vector3.Zero));
            Assert.That(group.GetMemberHeading(wing), Is.EqualTo(Vector3.UnitZ));

            for (
                int step = 0;
                step < 200 && group.Formation.Position.Z < wing.Position.Z + 2;
                step++
            )
                group.Advance(50, 106, 0);

            Vector3 slotMovement = group.Formation.GetMemberMovement(wing);
            Assert.Greater(slotMovement.Z, 1);
            Assert.AreEqual(slotMovement, group.GetMemberMovement(wing, 106, null));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GetMemberMovement_PursuingNewTarget_UsesAssignedSlotEvenWhenWingIsAhead(
            bool advancedToFire
        )
        {
            CombatUnit leader = CreateCapital(1, new[] { 1, 1, 1, 1, 17 }, speed: 10);
            CombatUnit wing = CreateCapital(2, new[] { 1, 1, 1, 1, 17 }, speed: 10);
            wing.Position = new Vector3(-12, 0, 0);
            TacticalCombatGroup group = new(10, new[] { leader, wing }, Vector3.UnitZ);
            if (advancedToFire)
            {
                CombatUnit first = CreateCapital(1000001, new int[5], CombatSide.Defender);
                first.Position = new Vector3(0, 0, 15);
                group.SetTarget(first);
                wing.Position += group.GetMemberMovement(wing, 106, null);
            }
            else
                wing.Position += 4 * Vector3.UnitZ;
            CombatUnit next = CreateCapital(1000002, new int[5], CombatSide.Defender);
            next.Position = new Vector3(0, 0, 40);
            group.SetTarget(next);
            group.Refresh(new[] { leader, wing, next }, 0);
            group.Advance(50, 106, 0);

            Vector3 slotMovement = group.Formation.GetMemberMovement(wing);
            Assert.Greater(group.Formation.Velocity.Z, 0);
            Assert.Less(slotMovement.Z, -1);
            Assert.AreEqual(slotMovement, group.GetMemberMovement(wing, 106, null));
        }

        [Test]
        public void GetMemberMovement_LineAttack_RespectsOrdersAndTargetLoss()
        {
            CombatUnit leader = CreateCapital(1, new[] { 1, 1, 1, 1, 17 });
            CombatUnit member = CreateCapital(2, new[] { 1, 1, 1, 1, 17 });
            member.Position = new Vector3(-12, 0, 0);
            CombatUnit target = CreateCapital(1000001, new int[5], CombatSide.Defender);
            target.Position = new Vector3(0, 0, 15);
            TacticalCombatGroup group = new(10, new[] { leader, member }, Vector3.UnitZ);
            group.SetTarget(target);
            group.Refresh(new[] { leader, member, target }, 0);
            group.Advance(50, 106, 0);
            Vector3 movement = group.GetMemberMovement(member, 106, null);
            Assert.Greater(movement.Z, 0);
            member.Position += movement;

            group.ApplyOrder(TacticalCombatOrder.Stop);
            Assert.AreEqual(-movement, group.GetMemberMovement(member, 106, null));
            group.ApplyOrder(TacticalCombatOrder.None);
            Assert.AreEqual(Vector3.Zero, group.GetMemberMovement(member, 106, null));
            group.SetWaypoint(Vector3.UnitZ);
            Assert.AreEqual(-movement, group.GetMemberMovement(member, 106, null));
            group.RemoveWaypoint(Vector3.UnitZ, requested: false);
            target.Destroy();
            Assert.AreEqual(-movement, group.GetMemberMovement(member, 106, null));
        }

        [Test]
        public void GetMemberMovement_SlightlyWideOfFiringPosition_ClosesTheRemainingGap()
        {
            CombatUnit leader = CreateCapital(1, new[] { 1, 1, 1, 1, 17 });
            CombatUnit member = CreateCapital(2, new[] { 1, 1, 1, 1, 17 });
            CombatUnit target = CreateCapital(1000001, new int[5], CombatSide.Defender);
            target.Position = new Vector3(0, 0, 15);
            TacticalCombatGroup group = new(10, new[] { leader, member }, Vector3.UnitZ);
            group.SetTarget(target);
            member.Position = new Vector3(-12.5f, 0, 3.2f);

            Assert.Greater(Vector3.Distance(member.Position, target.Position), 17);
            Vector3 movement = group.GetMemberMovement(member, 106, null);
            Assert.Less(movement.Length(), 1);
            Assert.LessOrEqual(Vector3.Distance(member.Position + movement, target.Position), 17);
        }

        [Test]
        public void GetMemberMovement_WideLine_DoesNotCrossIntoAnotherShipsLane()
        {
            CombatUnit[] members = new CombatUnit[4];
            for (int index = 0; index < members.Length; index++)
                members[index] = CreateCapital(index, new[] { 1, 1, 1, 1, 17 });
            members[3].Position = new Vector3(-24, 0, 0);
            CombatUnit target = CreateCapital(1000001, new int[5], CombatSide.Defender);
            target.Position = new Vector3(0, 0, 15);
            TacticalCombatGroup group = new(10, members, Vector3.UnitZ);
            group.SetTarget(target);

            Assert.AreEqual(Vector3.Zero, group.GetMemberMovement(members[3], 106, null));
        }

        [Test]
        public void Advance_DistantCapitalEngagement_RetainsRangeScalarUntilStepStores()
        {
            CombatUnit[] members = new CombatUnit[6];
            for (int index = 0; index < members.Length; index++)
            {
                CapitalShip ship = new()
                {
                    InstanceID = "member-" + index,
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                    WeaponRecharge = 1,
                    MaximumVelocity = new Vector3(0, 0, float.Epsilon * 4),
                };
                ship.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 1, 1, 1, 1, 100 });
                members[index] = TacticalCombatDeployment.CreateUnit(
                    ship,
                    CombatSide.Attacker,
                    index + 1
                );
            }
            CombatUnit target = TacticalCombatDeployment.CreateUnit(
                new CapitalShip
                {
                    InstanceID = "target",
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                },
                CombatSide.Defender,
                1000001
            );
            target.Position = new Vector3(300, 400, 500);
            TacticalCombatGroup group = new(10, members, Vector3.UnitZ);
            group.SetTarget(target);
            group.Refresh(members, 0);

            group.Advance(1000, 100, 0);

            Assert.AreEqual(0x3ece5cb0, BitConverter.SingleToInt32Bits(group.Formation.Position.X));
            Assert.AreEqual(0x3e5c1e9a, BitConverter.SingleToInt32Bits(group.Formation.Position.Y));
            Assert.AreEqual(0x3f2bf7e9, BitConverter.SingleToInt32Bits(group.Formation.Position.Z));
        }

        [Test]
        public void ApplyTarget_Append_OrdersRequestedAndAppliedTargetsByUnsignedRegistration()
        {
            CombatUnit member = CreateFighter("fighter", CombatSide.Attacker);
            CombatUnit clickedFirst = CreateCapital(
                unchecked((int)0x80000000),
                new[] { 1, 1, 1, 1, 40 },
                CombatSide.Defender
            );
            CombatUnit earlier = CreateCapital(
                1000001,
                new[] { 1, 1, 1, 1, 40 },
                CombatSide.Defender
            );
            TacticalCombatGroup group = new(10, new[] { member }, Vector3.UnitZ);
            group.SetTarget(clickedFirst);

            group.RequestTarget(earlier, true);

            CollectionAssert.AreEqual(new[] { earlier, clickedFirst }, group.RequestedTargets);
            Assert.AreSame(clickedFirst, group.PrimaryTarget);

            group.ApplyTarget(earlier, true);

            CollectionAssert.AreEqual(new[] { earlier, clickedFirst }, group.Targets);
            Assert.AreSame(earlier, group.PrimaryTarget);
        }

        [Test]
        public void Advance_FighterArrivesAtWaypoint_KeepsHeadingToTheRemainingRoute()
        {
            CombatUnit member = CreateFighter("fighter", CombatSide.Attacker);
            CombatUnit target = CreateFighter("target", CombatSide.Defender);
            target.Position = new Vector3(30, 0, 0);
            Vector3 arrived = new(0, 0, 0.5f);
            Vector3 next = new(0, 0, 20);
            TacticalCombatGroup group = new(10, new[] { member }, Vector3.UnitZ);
            group.SetTarget(target);
            group.SetWaypoint(arrived);
            group.SetWaypoint(next, true);

            group.Advance(50, 100, 0);

            Assert.AreEqual(arrived, group.Formation.Position);
            Assert.AreEqual(next, group.PrimaryWaypoint);
            Assert.AreSame(target, group.PrimaryTarget);
        }

        [Test]
        public void Advance_FighterLosesTarget_KeepsAppliedOrderUntilRemoval()
        {
            CombatUnit fighter = CreateFighter("fighter", CombatSide.Attacker);
            CombatUnit target = CreateFighter("target", CombatSide.Defender);
            target.Position = new Vector3(15, 0, 25);
            TacticalCombatGroup group = new(10, new[] { fighter }, Vector3.UnitZ);
            group.SetTarget(target);
            group.Refresh(new[] { fighter, target }, 0);
            target.Status = CombatUnitStatus.Destroyed;
            int losses = 0;
            group.TargetLost += (_, _) => losses++;

            group.Advance(50, 100, 0);
            Vector3 position = group.Formation.Position;
            group.Advance(50, 100, 0);

            Assert.AreEqual(1, losses);
            Assert.AreSame(target, group.PrimaryTarget);
            Assert.AreEqual(position, group.Formation.Position);
            Assert.IsTrue(group.CaptureState(true).PrimaryTargetLost);

            group.RemoveTarget(target, false);

            Assert.IsNull(group.PrimaryTarget);
            Assert.IsFalse(group.CaptureState(true).PrimaryTargetLost);
        }

        [TestCase(1000f, unchecked((int)0xbef9c7d2))]
        [TestCase(10000f, 0x3fe0a3d4)]
        public void Advance_CloseFighterOrbit_RetainsPhaseComparisonAndStoresHorizontalOffset(
            float elapsed,
            int expectedX
        )
        {
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    LaserCannon = 1,
                    LaserRange = 1,
                },
                CombatSide.Attacker,
                1
            );
            CombatUnit target = CreateFighter("target", CombatSide.Defender);
            target.Position = new Vector3(-1.125f, 0, 0);
            TacticalCombatGroup group = new(10, new[] { fighter }, Vector3.UnitZ);
            group.SetTarget(target);
            group.Refresh(new[] { fighter, target }, 0);
            Assert.Less(group.Engagement.MovementDistance, 2);

            group.Advance(elapsed, 100, 0);

            Assert.AreEqual(expectedX, BitConverter.SingleToInt32Bits(group.Formation.Position.X));
        }

        [Test]
        public void GetMemberHeading_ThreeDimensionalFighterTarget_UsesRoundedDirectionScale()
        {
            CombatUnit fighter = CreateFighter("fighter", CombatSide.Attacker);
            CombatUnit target = CreateFighter("target", CombatSide.Defender);
            target.Position = new Vector3(3, 4, 5);
            TacticalCombatGroup group = new(10, new[] { fighter }, Vector3.UnitZ);
            group.SetTarget(target);

            Vector3 heading = group.GetMemberHeading(fighter);

            Assert.AreEqual(new Vector3(0.424264073f, 0.565685451f, 0.707106829f), heading);
        }

        [Test]
        public void GetMemberHeading_StationaryUntargetedFighter_PreservesFormationHeading()
        {
            CombatUnit fighter = CreateFighter("fighter", CombatSide.Attacker);
            Vector3 heading = new(0.57735026f, 0.57735026f, 0.57735026f);
            TacticalCombatGroup group = new(10, new[] { fighter }, heading);

            Assert.AreEqual(heading, group.GetMemberHeading(fighter));
        }

        [Test]
        public void GetMemberHeading_StationaryRearBattery_RetainsRotationBeforeComponentStores()
        {
            CombatUnit member = CreateCapital(1, new[] { 0, 1, 0, 0, 100 });
            TacticalCombatGroup group = CreateStationaryEngagement(
                member,
                new Vector3(93.9543686f, 0, 1.07471245e9f)
            );

            Vector3 heading = group.GetMemberHeading(member);

            Assert.That(heading.X, Is.LessThan(0));
            Assert.That(heading.X, Is.GreaterThan(-0.000001f));
            Assert.AreEqual(0, heading.Y);
            Assert.AreEqual(-1, heading.Z);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GetMemberHeading_NoPositiveBatteryBudget_AlignsForward(bool clearBattery)
        {
            CombatUnit member = CreateCapital(1, new[] { 0, 0, 0, 0, 100 });
            if (clearBattery)
                member.ClearBattery(TacticalWeaponArc.Starboard);
            TacticalCombatGroup group = CreateStationaryEngagement(member, new Vector3(3, 4, 0));

            Assert.AreEqual(Vector3.UnitX, group.GetMemberHeading(member));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GetMemberHeading_AuthoredRearArc_TurnsSoTheWeaponCanFire(bool blockedCenter)
        {
            CapitalShip ship = new() { InstanceID = "rear-weapon", MaxHullStrength = 1000 };
            Hardpoint hardpoint = new()
            {
                FiringArcs = new()
                {
                    new() { StartDegrees = 135, SweepDegrees = 90 },
                },
                Banks = new()
                {
                    new()
                    {
                        WeaponType = HardpointWeaponType.Turbolaser,
                        Range = 100,
                        Projectile = new() { Damage = 100 },
                    },
                },
            };
            if (blockedCenter)
                hardpoint.FiringArcs.Add(
                    new()
                    {
                        StartDegrees = 170,
                        SweepDegrees = 20,
                        Mode = FiringArcMode.Blocked,
                    }
                );
            ship.Components.Hardpoints.Add(hardpoint);
            CombatUnit member = TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, 1);
            member.Position = Vector3.Zero;
            member.Heading = Vector3.UnitZ;
            TacticalCombatGroup group = CreateStationaryEngagement(member, Vector3.UnitZ * 50);

            Vector3 heading = group.GetMemberHeading(member);
            Vector3 delta = group.PrimaryTarget.Position - member.Position;

            Assert.That(heading.Z, Is.LessThan(0));
            Assert.That(TacticalCombatGeometry.IsInFiringArc(hardpoint, heading, delta), Is.True);
        }

        [Test]
        public void GetMemberHeading_ClearedStrongestBattery_RetainsAuthoredAlignment()
        {
            CombatUnit member = CreateCapital(1, new[] { 0, 0, 0, 1, 100 });
            member.ClearBattery(TacticalWeaponArc.Starboard);
            TacticalCombatGroup group = CreateStationaryEngagement(member, Vector3.UnitZ);

            Assert.AreEqual(
                TacticalWeaponArc.Starboard,
                TacticalCombatFireControl.GetStrongestArc(member, false)
            );
            Assert.That(group.GetMemberHeading(member).X, Is.LessThan(-0.999f));
        }

        [Test]
        public void GetMemberHeading_UnorderedStationaryMovement_ResolvesCapitalTarget()
        {
            CombatUnit member = CreateCapital(1, new[] { 0, 0, 0, 0, 100 });
            TacticalCombatGroup group = CreateStationaryEngagement(member, Vector3.UnitX);
            member.DesiredMovement = new Vector3(float.NaN, 0, float.NaN);

            Assert.AreEqual(Vector3.UnitX, group.GetMemberHeading(member));
        }

        [Test]
        public void GetMemberHeading_UnorderedPlanarMovement_RetainsCurrentCapitalHeading()
        {
            CombatUnit member = CreateCapital(1, new[] { 0, 0, 0, 0, 100 });
            member.DesiredMovement = new Vector3(float.NaN, 4, float.NaN);
            TacticalCombatGroup group = new(10, new[] { member }, Vector3.UnitZ);

            Assert.AreEqual(Vector3.UnitZ, group.GetMemberHeading(member));
        }

        [Test]
        public void GetMemberHeading_UnorderedUntargetedFighter_PreservesFormationHeading()
        {
            CombatUnit fighter = CreateFighter("fighter", CombatSide.Attacker);
            fighter.DesiredMovement = new Vector3(float.NaN, 0, float.NaN);
            TacticalCombatGroup group = new(10, new[] { fighter }, Vector3.UnitZ);

            Assert.AreEqual(Vector3.UnitZ, group.GetMemberHeading(fighter));
        }

        [Test]
        public void GetAttackRate_ZeroHullActiveFighter_UpdatesItsRechargeSample()
        {
            CombatUnit fighter = CreateFighter("fighter", CombatSide.Attacker);
            CombatUnit target = CreateFighter("target", CombatSide.Defender);
            fighter.Destroy();
            TacticalCombatGroup group = new(10, new[] { fighter }, Vector3.UnitZ);

            group.GetAttackRate(target);

            Assert.AreEqual(0, TacticalCombatFireControl.GetWeaponRechargeRatio(fighter));
        }

        [Test]
        public void PrimaryWaypoint_RequestedOrderChanges_RetainsAppliedPoint()
        {
            TacticalCombatGroup group = new(
                10,
                new[] { CreateFighter("fighter", CombatSide.Attacker) },
                Vector3.UnitZ
            );
            Vector3 first = new(10, 20, 30);
            Vector3 next = new(40, 50, 60);
            Assert.IsNull(group.PrimaryWaypoint);
            group.SetWaypoint(first);

            group.SetOrder(TacticalCombatOrder.Stop);

            Assert.AreEqual(first, group.PrimaryWaypoint);
            Assert.IsEmpty(group.RequestedWaypoints);
            group.SetWaypoint(next);
            Assert.AreEqual(next, group.PrimaryWaypoint);
        }

        [Test]
        public void PrimaryWaypoint_AppliedRouteReplacedAndCleared_ReturnsNewPointThenAbsence()
        {
            TacticalCombatGroup group = new(
                10,
                new[] { CreateFighter("fighter", CombatSide.Attacker) },
                Vector3.UnitZ
            );
            Vector3 first = new(10, 20, 30);
            Vector3 next = new(40, 50, 60);
            group.SetWaypoint(first);
            group.SetWaypoint(next, true);

            group.SetWaypoint(next);
            Assert.AreEqual(next, group.PrimaryWaypoint);
            group.SetOrder(TacticalCombatOrder.Anvil);

            Assert.IsNull(group.PrimaryWaypoint);
        }

        /// <summary>
        /// Creates an active capital ship with authored laser battery strengths.
        /// </summary>
        /// <param name="id">The battle-local identifier.</param>
        /// <param name="weapons">The four strengths followed by their range.</param>
        /// <param name="side">The owning combat side.</param>
        /// <param name="speed">The ship's sublight speed.</param>
        /// <returns>The captured tactical capital ship.</returns>
        private static CombatUnit CreateCapital(
            int id,
            int[] weapons,
            CombatSide side = CombatSide.Attacker,
            int speed = 0
        )
        {
            CapitalShip ship = new()
            {
                InstanceID = "capital-" + id,
                SublightSpeed = speed,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.LaserCannon, weapons);
            return TacticalCombatDeployment.CreateUnit(ship, side, id);
        }

        /// <summary>
        /// Creates an engagement whose stationary marker has completed its stability interval.
        /// </summary>
        /// <param name="member">The member that will align its battery.</param>
        /// <param name="targetPosition">The stationary target position.</param>
        /// <returns>The targeted stationary group.</returns>
        private static TacticalCombatGroup CreateStationaryEngagement(
            CombatUnit member,
            Vector3 targetPosition
        )
        {
            CombatUnit target = CreateCapital(1000001, new[] { 0, 0, 0, 0, 0 });
            target.Position = targetPosition;
            TacticalCombatGroup group = new(10, new[] { member }, Vector3.UnitZ);
            group.SetTarget(target);
            for (int index = 0; index < 5; index++)
                group.Formation.Refresh(index);
            return group;
        }

        /// <summary>
        /// Captures an active fighter squadron for group heading behavior.
        /// </summary>
        /// <param name="id">The squadron identifier.</param>
        /// <param name="side">The owning combat side.</param>
        /// <returns>The captured tactical squadron.</returns>
        private static CombatUnit CreateFighter(string id, CombatSide side) =>
            TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = id,
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                },
                side,
                side == CombatSide.Attacker ? 1 : 1000001
            );
    }
}
