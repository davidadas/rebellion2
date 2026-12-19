using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tactical;
using Rebellion.Tactical.Synchronization;
using Rebellion.UI;
using Rebellion.UI.SceneUI.TacticalCombat;
using Rebellion.Util.Random;
using TacticalCombatPlanner = global::Rebellion.AI.Tactical.TacticalCombatPlanner;

namespace Rebellion.Tests.Tactical
{
    [TestFixture]
    public sealed class TacticalCombatSessionTests
    {
        [TestCase(1, 1, TacticalWeaponArc.Forward)]
        [TestCase(1, -1, TacticalWeaponArc.Starboard)]
        [TestCase(0, -1, TacticalWeaponArc.Aft)]
        [TestCase(-1, -1, TacticalWeaponArc.Port)]
        [TestCase(-1, 1, TacticalWeaponArc.Forward)]
        [TestCase(0, 0, TacticalWeaponArc.Forward)]
        public void Advance_ExplicitStandardFiringArc_PreservesOriginalBearingRules(
            int x,
            int z,
            TacticalWeaponArc expected
        )
        {
            List<(TacticalWeaponArc? Arc, float Strength, int? Mount)> implicitShots = Shoot(
                explicitArc: false
            );
            List<(TacticalWeaponArc? Arc, float Strength, int? Mount)> explicitShots = Shoot(
                explicitArc: true
            );

            Assert.That(implicitShots, Is.Not.Empty);
            Assert.That(implicitShots[0].Arc, Is.EqualTo(expected));
            Assert.That(explicitShots, Is.EqualTo(implicitShots));

            List<(TacticalWeaponArc?, float, int?)> Shoot(bool explicitArc)
            {
                CapitalShip attacker = CreateShip("a", 1000, 20);
                CapitalShip defender = CreateShip("b", 1000, 0);
                attacker.SublightSpeed = defender.SublightSpeed = 0;
                attacker.Maneuverability = defender.Maneuverability = 0;
                if (explicitArc)
                    foreach (Hardpoint mount in attacker.GetHardpoints())
                        mount.FiringArcs = new() { mount.CreateStandardFiringArc() };

                TacticalCombatSession session = CreateSession(attacker, defender);
                CombatUnit source = session.GetUnit("a");
                session.GetUnit("b").Position = source.Position + new Vector3(30 * x, 20, 30 * z);
                List<(TacticalWeaponArc?, float, int?)> shots = new();
                session.ShotFired += shot =>
                {
                    if (shot.Source == source)
                        shots.Add((shot.Arc, shot.Strength, shot.HardpointIndex));
                };

                AdvanceSeconds(session, 20);
                return shots;
            }
        }

        [Test]
        public void Advance_AuthoredFiringArc_OnlyFiresMountWithUnrestrictedCoverage()
        {
            CapitalShip attacker = CreateShip("a", 1000, 0);
            CapitalShip defender = CreateShip("b", 1000, 0);
            attacker.SublightSpeed = defender.SublightSpeed = 0;
            attacker.Components.Hardpoints.Clear();
            foreach (
                List<FiringArcSector> arc in new List<FiringArcSector>[]
                {
                    new()
                    {
                        new()
                        {
                            StartDegrees = 255,
                            SweepDegrees = 30,
                            MinElevationDegrees = 10,
                            MaxElevationDegrees = 20,
                        },
                    },
                    new()
                    {
                        new()
                        {
                            StartDegrees = 255,
                            SweepDegrees = 30,
                            MaxElevationDegrees = 5,
                        },
                    },
                    new()
                    {
                        new(),
                        new() { Mode = FiringArcMode.TraverseOnly },
                    },
                    new() { new() { Mode = FiringArcMode.Blocked } },
                }
            )
                attacker.Components.Hardpoints.Add(
                    new Hardpoint
                    {
                        FacingDegrees = 90,
                        FiringArcs = arc,
                        Banks = new()
                        {
                            new()
                            {
                                WeaponType = HardpointWeaponType.Turbolaser,
                                Range = 150,
                                MinCooldownSeconds = 30,
                                Projectile = new()
                                {
                                    Damage = 12,
                                    DeliveryMode = WeaponDeliveryMode.Hitscan,
                                },
                            },
                        },
                    }
                );

            TacticalCombatSession session = CreateSession(attacker, defender);
            session.GetUnit("b").Position += 20 * Vector3.UnitY;
            List<TacticalCombatShot> shots = new();
            session.ShotFired += shots.Add;

            AdvanceSeconds(session, 20);

            Assert.That(shots.Select(shot => shot.HardpointIndex), Is.Not.Empty.And.All.EqualTo(0));
            Assert.That(session.GetUnit("b").Hull, Is.LessThan(1000));
        }

        [TestCase(HardpointWeaponType.LaserCannon)]
        [TestCase(HardpointWeaponType.Turbolaser)]
        [TestCase(HardpointWeaponType.TorpedoLauncher)]
        public void Advance_FreshArmedEncounter_RechargesAndFiresRepeatedly(
            HardpointWeaponType weapon
        )
        {
            TacticalCombatSession session = CreateDischargeSession(weapon);
            CombatUnit source = session.GetUnit("a");
            int shots = 0;
            session.ShotFired += shot =>
            {
                if (shot.Source == source && shot.Weapon == weapon)
                    shots++;
            };

            AdvanceSeconds(session, 30);

            Assert.GreaterOrEqual(shots, 2);
            Assert.Greater(source.GetBatteryCapacity(TacticalWeaponArc.Forward), 0);
        }

        [Test]
        public void Advance_AuthoredFiringSound_UsesTheDischargedBattery()
        {
            CapitalShip attacker = CreateShip("a", 1000, 0);
            attacker.WeaponRecharge = 10;
            attacker.Components.Hardpoints.Clear();
            foreach ((int facing, string sound) in new[] { (0, "bow-laser"), (180, "stern-laser") })
            {
                Hardpoint mount = SerializationHelper.Deserialize<Hardpoint>(
                    $"<Hardpoint><FacingDegrees>{facing}</FacingDegrees>"
                        + $"<Banks><Bank BankID='laser'><FiringSoundPaths><Path>test/{sound}</Path></FiringSoundPaths>"
                        + "<WeaponType>LaserCannon</WeaponType><Projectile><Damage>10</Damage></Projectile><Range>100</Range>"
                        + "</Bank></Banks></Hardpoint>"
                );

                attacker.Components.Hardpoints.Add(mount);
            }

            TacticalCombatSession session = CreateSession(attacker, CreateShip("b", 1000, 0));
            List<string> played = new();
            session.Audio.Playback = (clip, _) =>
            {
                played.Add(clip);
                return null;
            };

            AdvanceSeconds(session, 20);

            Assert.That(played, Is.Not.Empty.And.All.EqualTo("test/bow-laser"));
        }

        [Test]
        public void Advance_SeveralWeapons_DistributesTheBatteryStrengthAcrossProjectiles()
        {
            CapitalShip attacker = CreateShip("a", 1000, 0);
            attacker.Components.Hardpoints.Clear();
            attacker.Components.Hardpoints.Add(
                new()
                {
                    Banks = new()
                    {
                        new()
                        {
                            WeaponType = HardpointWeaponType.Turbolaser,
                            Range = 100,
                            ShotsPerVolley = 4,
                            FireIntervalSeconds = 0.2f,
                            Accuracy = 0,
                            Projectile = new() { Damage = 12.5 },
                        },
                    },
                }
            );
            attacker.Components.Hardpoints.Add(
                new()
                {
                    Banks = new()
                    {
                        new()
                        {
                            WeaponType = HardpointWeaponType.Turbolaser,
                            Range = 100,
                            Projectile = new() { Damage = 10 },
                        },
                    },
                }
            );
            TacticalCombatSession session = CreateSession(attacker, CreateShip("b", 1000, 0));
            List<TacticalCombatShot> fired = new();
            session.ShotFired += fired.Add;

            AdvanceSeconds(session, 20);

            Assert.That(fired.Select(shot => shot.HardpointIndex), Is.EqualTo(new int?[] { 0, 1 }));
            double total = fired.Sum(shot =>
                (double)shot.Strength * shot.MountedWeapon.VolleyShots
            );
            Assert.That(total, Is.EqualTo(16).Within(0.00001));
            Assert.That(session.GetUnit("b").Hull, Is.EqualTo(984).Within(0.00001));
            Assert.IsEmpty(session.GetUnit("a").GetWeaponTimers());
        }

        [Test]
        public void Advance_TimedHardpoints_KeepTheirOwnCooldowns()
        {
            CapitalShip source = CreateShip("a", 1000, 0);
            CapitalShip target = CreateShip("b", 1000, 0);
            source.SublightSpeed = target.SublightSpeed = 0;
            source.Components.Hardpoints.Clear();
            foreach ((int group, double cooldown) in new[] { (0, 1.0345), (0, 1.5), (1, 1.25) })
                source.Components.Hardpoints.Add(
                    new Hardpoint
                    {
                        Banks = new()
                        {
                            new()
                            {
                                WeaponType = HardpointWeaponType.Turbolaser,
                                Range = 100,
                                RandomCooldownSeconds = new CooldownRange { Min = cooldown },
                                ShotsPerVolley = 2,
                                FireIntervalSeconds = 0.125f,
                                Projectile = new ProjectileData
                                {
                                    Damage = 2,
                                    DeliveryMode = WeaponDeliveryMode.Hitscan,
                                },
                            },
                        },
                    }
                );

            TacticalCombatSession session = CreateSession(source, target);
            List<int>[] shots = { new(), new(), new() };
            int elapsed = 0;
            session.ShotFired += shot => shots[shot.HardpointIndex.Value].Add(elapsed);
            for (elapsed = 5; elapsed <= 6000; elapsed += 5)
                session.Advance(5);

            Assert.AreEqual(1035, shots[0][2] - shots[0][1]);
            Assert.That(shots[0].Count, Is.GreaterThanOrEqualTo(4));
            Assert.That(shots[2].Count, Is.GreaterThanOrEqualTo(4));
            Assert.AreEqual(1500, shots[1][2] - shots[1][1]);
            Assert.AreEqual(1250, shots[2][2] - shots[2][1]);
            Assert.AreEqual(1000 - 2 * shots.Sum(mount => mount.Count), session.GetUnit("b").Hull);
        }

        [Test]
        public void Advance_MixedMount_ChargesAndSchedulesBanksIndependently()
        {
            CapitalShip source = CreateShip("a", 1000, 0);
            CapitalShip target = CreateShip("b", 1000, 0);
            source.SublightSpeed = target.SublightSpeed = 0;
            source.WeaponRecharge = 0;
            source.Components.Hardpoints.Clear();
            source.Components.Hardpoints.Add(
                new Hardpoint
                {
                    Banks = new()
                    {
                        new()
                        {
                            BankID = "timed",
                            WeaponType = HardpointWeaponType.Turbolaser,
                            Range = 100,
                            MinCooldownSeconds = 1,
                            Projectile = new()
                            {
                                Damage = 2,
                                DeliveryMode = WeaponDeliveryMode.Hitscan,
                            },
                        },
                        new()
                        {
                            BankID = "charged",
                            WeaponType = HardpointWeaponType.Turbolaser,
                            Range = 100,
                            Projectile = new() { Damage = 8 },
                        },
                    },
                }
            );
            TacticalCombatSession session = CreateSession(source, target);
            CombatUnit shooter = session.GetUnit("a");
            List<TacticalCombatShot> shots = new();
            session.ShotFired += shots.Add;

            Assert.AreEqual("timed", shooter.GetWeaponTimers().Single().Bank.BankID);
            Assert.AreEqual(8, shooter.GetBatteryCapacity(TacticalWeaponArc.Forward));
            AdvanceSeconds(session, 12);

            Assert.AreEqual(1, shots.Count(shot => shot.BankID == "charged" && !shot.IsTimedFire));
            Assert.That(
                shots.Count(shot => shot.BankID == "timed" && shot.IsTimedFire),
                Is.GreaterThan(1)
            );
            Assert.AreEqual(0, shooter.GetBatteryCharge(TacticalWeaponArc.Forward));
        }

        [Test]
        public void Advance_PoweredHardpointsSharingAFacing_DischargeIndependently()
        {
            CapitalShip source = CreateShip("a", 1000, 0);
            CapitalShip target = CreateShip("b", 1000, 0);
            source.SublightSpeed = target.SublightSpeed = 0;
            source.WeaponRecharge = 0;
            source.Components.Hardpoints.Clear();
            foreach ((int group, int strength) in new[] { (0, 8), (1, 5) })
                source.Components.Hardpoints.Add(
                    new Hardpoint
                    {
                        Banks = new()
                        {
                            new()
                            {
                                WeaponType = HardpointWeaponType.Turbolaser,
                                Range = 100,
                                Projectile = new ProjectileData { Damage = strength },
                            },
                        },
                    }
                );

            TacticalCombatSession session = CreateSession(source, target);
            CombatUnit shooter = session.GetUnit("a");
            Assert.AreEqual(
                2,
                Enumerable
                    .Range(0, shooter.BatteryCount)
                    .Count(index => shooter.GetBatteryCapacity(index) > 0)
            );
            Assert.AreEqual(8, shooter.GetBatteryCharge(0));
            Assert.AreEqual(5, shooter.GetBatteryCharge(1));

            var mountsFired = new List<int?>();
            session.ShotFired += shot => mountsFired.Add(shot.HardpointIndex);
            AdvanceSeconds(session, 12);

            CollectionAssert.AreEqual(new int?[] { 0, 1 }, mountsFired);
            Assert.AreEqual(0, shooter.GetBatteryCharge(0));
            Assert.AreEqual(0, shooter.GetBatteryCharge(1));
        }

        [Test]
        public void Advance_IndependentlyTimedWeapons_UseTheCooldownAfterTheirOwnLastShot()
        {
            CapitalShip source = CreateShip("a", 1000, 0);
            CapitalShip target = CreateShip("b", 1000, 0);
            source.SublightSpeed = target.SublightSpeed = 0;
            source.Components.Hardpoints.Clear();
            foreach (double cooldown in new[] { 1.0345, 1.5 })
                source.Components.Hardpoints.Add(
                    new()
                    {
                        Banks = new()
                        {
                            new()
                            {
                                WeaponType = HardpointWeaponType.LaserCannon,
                                Range = 100,
                                MinCooldownSeconds = cooldown,
                                ShotsPerVolley = 2,
                                FireIntervalSeconds = 0.125f,
                                Projectile = new()
                                {
                                    Damage = 2,
                                    DeliveryMode = WeaponDeliveryMode.Hitscan,
                                },
                            },
                        },
                    }
                );

            TacticalCombatSession session = CreateSession(source, target);
            List<int>[] shots = { new(), new() };
            int elapsed = 0;
            session.ShotFired += shot => shots[shot.HardpointIndex.Value].Add(elapsed);

            for (elapsed = 5; elapsed <= 5300; elapsed += 5)
                session.Advance(5);

            Assert.That(shots[0].Count, Is.GreaterThanOrEqualTo(4));
            Assert.That(shots[1].Count, Is.GreaterThanOrEqualTo(4));
            Assert.AreEqual(0, session.GetUnit("a").GetBatteryCapacity(TacticalWeaponArc.Forward));
            Assert.AreEqual(125, shots[0][1] - shots[0][0]);
            Assert.AreEqual(125, shots[1][1] - shots[1][0]);
            Assert.AreEqual(1035, shots[0][2] - shots[0][1]);
            Assert.AreEqual(1500, shots[1][2] - shots[1][1]);
            Assert.AreEqual(
                1000 - 2 * shots.Sum(weapon => weapon.Count),
                session.GetUnit("b").Hull
            );

            TacticalCombatSession coarse = CreateSession(source, target);
            int[] coarseShots = new int[2];
            coarse.ShotFired += shot => coarseShots[shot.HardpointIndex.Value]++;
            coarse.Advance(5);
            for (int time = 5; time < 5300; )
            {
                int frame = Math.Min(250, 5300 - time);
                coarse.Advance(frame);
                time += frame;
            }
            CollectionAssert.AreEqual(shots.Select(weapon => weapon.Count), coarseShots);
            Assert.AreEqual(session.GetUnit("b").Hull, coarse.GetUnit("b").Hull);
        }

        [TestCase(0, 0)]
        [TestCase(1, 8)]
        public void Advance_AimedMissile_UsesAuthoredAccuracyDamageAndFlightTime(
            double accuracy,
            int expectedDamage
        )
        {
            CapitalShip source = CreateShip("a", 1000, 0);
            CapitalShip target = CreateShip("b", 1000, 0);
            source.SublightSpeed = target.SublightSpeed = 0;
            source.Components.Hardpoints.Clear();
            source.Components.Hardpoints.Add(
                new()
                {
                    Banks = new()
                    {
                        new()
                        {
                            WeaponType = HardpointWeaponType.MissileLauncher,
                            Range = 100,
                            MinCooldownSeconds = 30,
                            Accuracy = 1 - accuracy,
                            AccuracyByTarget = new() { [WeaponTargetClass.CapitalShip] = accuracy },
                            Projectile = new()
                            {
                                Damage = 4,
                                Speed = 80,
                                DamageMultiplierByTarget = new()
                                {
                                    [WeaponTargetClass.CapitalShip] = 2,
                                },
                            },
                        },
                    },
                }
            );

            TacticalCombatSession session = CreateSession(source, target);
            int fired = 0;
            session.ShotFired += _ => fired++;
            for (int frame = 0; fired == 0 && frame < 450; frame++)
                session.Advance(10);
            Assert.AreEqual(1, fired);

            for (int frame = 0; frame < 99; frame++)
                session.Advance(10);
            Assert.AreEqual(1000, session.GetUnit("b").Hull);
            session.Advance(10);
            Assert.AreEqual(1000 - expectedDamage, session.GetUnit("b").Hull);
        }

        [Test]
        public void AdvanceClocked_MissingClock_RejectsImplicitTimeProvider()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );

            Assert.Throws<InvalidOperationException>(() => session.AdvanceClocked(16));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RequestImmediateResult_QueuedWhilePausedOrRunning_CompletesOnce(bool paused)
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.IsPaused = paused;
            int completions = 0;
            session.Completed += () => completions++;

            Assert.IsTrue(session.RequestImmediateResult());
            Assert.IsTrue(session.RequestImmediateResult());
            Assert.IsFalse(session.IsComplete);
            session.Advance(0);

            Assert.IsTrue(session.IsComplete);
            Assert.IsTrue(session.ImmediateResultRequested);
            Assert.IsFalse(session.CanRequestImmediateResult);
            Assert.IsFalse(session.RequestImmediateResult());
            Assert.AreEqual(1, completions);
        }

        [Test]
        public void RequestImmediateResult_WithdrawalQueuedFirst_RechecksAdmissionAtDispatch()
        {
            TacticalCombatSession session = CreateMembershipSession(fighterHyperdrive: true);
            session.Selection.QueueWithdrawal();

            Assert.IsTrue(session.RequestImmediateResult());
            session.Advance(0);

            Assert.IsTrue(session.GetSide(session.PlayerSide).IsWithdrawing);
            Assert.IsFalse(session.IsComplete);
            Assert.IsFalse(session.ImmediateResultRequested);
            Assert.IsFalse(session.CanRequestImmediateResult);
        }

        [Test]
        public void ConfigureClockedAdvance_DeltaDrivenTimeAlreadyUsed_RejectsMixedOwners()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.Advance(16);

            Assert.Throws<InvalidOperationException>(() =>
                session.ConfigureClockedAdvance(() => 1000)
            );
        }

        [Test]
        public void Advance_ClockBoundEncounter_RejectsTimedLegacyAdvancement()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.ConfigureClockedAdvance(() => 1000);

            Assert.Throws<InvalidOperationException>(() => session.Advance(16));
        }

        [Test]
        public void AdvanceClocked_FrozenProvider_FrameMagnitudeCannotAdvanceSystemClock()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.ConfigureClockedAdvance(() => 1000);
            session.AdvanceClocked(0);
            session.AdvanceClocked(0);
            Assert.AreEqual(4, session.SystemTime);

            session.AdvanceClocked(5000);
            session.AdvanceClocked(5000);

            Assert.AreEqual(4, session.SystemTime);
        }

        [Test]
        public void AdvanceClocked_ZeroFrame_AdmitsWholeSecondClockPhase()
        {
            uint now = 1000;
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.ConfigureClockedAdvance(() => now);
            session.AdvanceClocked(0);
            session.AdvanceClocked(0);
            now += 1000;

            session.AdvanceClocked(0);
            session.AdvanceClocked(0);

            Assert.AreEqual(5, session.SystemTime);
        }

        [Test]
        public void AdvanceClocked_InitiallyPaused_InitializesOnlyAfterResume()
        {
            uint now = 1000;
            int reads = 0;
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.ConfigureClockedAdvance(() =>
            {
                reads++;
                return now;
            });
            session.IsPaused = true;
            session.AdvanceClocked(50);
            now += 5000;
            Assert.AreEqual(0, reads);

            session.IsPaused = false;
            session.AdvanceClocked(0);

            Assert.AreEqual(3, session.SystemTime);
            Assert.AreEqual(1, reads);
            session.AdvanceClocked(0);
            Assert.AreEqual(4, session.SystemTime);
        }

        [Test]
        public void AdvanceClocked_PausedAfterStartup_RetainsCoarseBaseAcrossResume()
        {
            uint now = 1000;
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.ConfigureClockedAdvance(() => now);
            session.AdvanceClocked(0);
            session.AdvanceClocked(0);
            session.IsPaused = true;
            now += 2500;
            session.AdvanceClocked(50);
            Assert.AreEqual(4, session.SystemTime);

            session.IsPaused = false;
            session.AdvanceClocked(0);
            session.AdvanceClocked(0);

            Assert.AreEqual(5, session.SystemTime);
        }

        [Test]
        public void AdvanceClocked_ArrivalOwnsFrameTime_DoesNotSampleSchedulerUntilEntryCompletes()
        {
            uint now = 1000;
            int reads = 0;
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.ConfigureClockedAdvance(() =>
            {
                reads++;
                return now;
            });
            session.BeginArrival(
                TacticalCombatArrival.CreateFor(session, new ArrivalPresentation())
            );
            for (int frame = 0; frame < 8; frame++)
            {
                now += 500;
                session.AdvanceClocked(500);
            }
            Assert.IsTrue(session.IsArriving);
            Assert.AreEqual(0, reads);

            now += 500;
            session.AdvanceClocked(500);

            Assert.IsFalse(session.IsArriving);
            Assert.AreEqual(3, session.SystemTime);
            Assert.Greater(reads, 0);
        }

        [Test]
        public void AdvanceClocked_LongFrame_UsesSameContinuousIntervalAsSmallerFrameAtSameClock()
        {
            TacticalCombatSession first = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatSession second = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            SchedulerClock firstClock = new(1000);
            SchedulerClock secondClock = new(1000);
            first.SetWaypoint(first.Groups[0], new Vector3(0, 0, -10));
            second.SetWaypoint(second.Groups[0], new Vector3(0, 0, -10));
            StartClockedSession(first, firstClock);
            StartClockedSession(second, secondClock);
            Vector3 before = first.Groups[0].Formation.Position;
            firstClock.Advance(2500);
            secondClock.Advance(2500);

            first.AdvanceClocked(2500);
            second.AdvanceClocked(500);

            Assert.AreNotEqual(before, first.Groups[0].Formation.Position);
            Assert.AreEqual(second.Units[0].Position, first.Units[0].Position);
            Assert.AreEqual(
                second.Groups[0].Formation.Position,
                first.Groups[0].Formation.Position
            );
        }

        [TestCase(CombatSide.Attacker, 0, false)]
        [TestCase(CombatSide.Defender, 1000000, false)]
        [TestCase(CombatSide.Attacker, 0, true)]
        [TestCase(CombatSide.Defender, 1000000, true)]
        public void BeginArrival_LocalPlayerSide_PresentsOnlyItsMembers(
            CombatSide playerSide,
            int expectedIndex,
            bool replica
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0),
                player: playerSide
            );
            if (replica)
                session.ConfigureSynchronizedReplica();
            ArrivalPresentation presentation = new();
            session.BeginArrival(TacticalCombatArrival.CreateFor(session, presentation));

            Action<float> advance = replica
                ? milliseconds => session.AdvanceSynchronizedArrival(milliseconds)
                : session.Advance;
            advance(50);
            Assert.IsEmpty(presentation.ResetIndices);
            advance(50);

            CollectionAssert.AreEqual(new[] { expectedIndex }, presentation.ResetIndices);
        }

        [Test]
        public void Advance_ArrivalInProgress_PreservesSimulationClockAndPositions()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            Vector3 before = session.Units[0].Position;
            session.BeginArrival(
                TacticalCombatArrival.CreateFor(session, new ArrivalPresentation())
            );

            for (int frame = 0; frame < 8; frame++)
                session.Advance(500);

            Assert.IsTrue(session.IsArriving);
            Assert.AreEqual(3, session.SystemTime);
            Assert.AreEqual(before, session.Units[0].Position);
        }

        [Test]
        public void Advance_ArrivalFinishes_ReleasesDirectControl()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            ArrivalPresentation presentation = new();
            session.BeginArrival(TacticalCombatArrival.CreateFor(session, presentation));
            Assert.IsFalse(session.IsDirectControlEnabled);

            for (int frame = 0; frame < 9; frame++)
                session.Advance(500);

            Assert.IsFalse(session.IsArriving);
            Assert.IsTrue(session.IsDirectControlEnabled);
            Assert.IsFalse(presentation.Strobe);
        }

        [Test]
        public void Advance_PausedDuringArrival_CompletesPresentationWhileRetainingPause()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.IsPaused = true;
            session.BeginArrival(
                TacticalCombatArrival.CreateFor(session, new ArrivalPresentation())
            );

            for (int frame = 0; frame < 9; frame++)
                session.Advance(500);

            Assert.IsFalse(session.IsArriving);
            Assert.IsTrue(session.IsPaused);
            Assert.AreEqual(3, session.SystemTime);
        }

        [TestCase(HardpointWeaponType.LaserCannon, true)]
        [TestCase(HardpointWeaponType.IonCannon, true)]
        [TestCase(HardpointWeaponType.Turbolaser, true)]
        [TestCase(HardpointWeaponType.TorpedoLauncher, true)]
        [TestCase(HardpointWeaponType.LaserCannon, false)]
        [TestCase(HardpointWeaponType.IonCannon, false)]
        [TestCase(HardpointWeaponType.Turbolaser, false)]
        [TestCase(HardpointWeaponType.TorpedoLauncher, false)]
        public void Advance_QueuedDischargeActorReachesZeroHull_StillAnnouncesFire(
            HardpointWeaponType weapon,
            bool sourceReachesZero
        )
        {
            TacticalCombatSession session = CreateDischargeSession(weapon);
            int shots = 0;
            session.ShotFired += shot =>
            {
                if (shot.Weapon == weapon)
                    shots++;
            };
            WaitForQueuedDischarge(session);
            Assert.AreEqual(0, shots);
            session.GetUnit(sourceReachesZero ? "a" : "b").Destroy();

            AdvanceSeconds(session, 12);

            Assert.That(shots, Is.GreaterThan(0));
        }

        [TestCase(0f)]
        [TestCase(-5f)]
        [TestCase(float.NaN)]
        public void Advance_QueuedImpactEntersWithNonpositiveHull_ClampsHullWithoutDeactivation(
            float entryHull
        )
        {
            TacticalCombatSession session = CreateDischargeSession(HardpointWeaponType.Turbolaser);
            CombatUnit target = session.GetUnit("b");
            int shots = 0;
            int effects = 0;
            int deaths = 0;
            session.ShotFired += _ =>
            {
                shots++;
                target.RestorePools(entryHull, 37);
            };
            session.ImpactApplied += (_, _, _, _) => effects++;
            session.UnitDestroyed += _ => deaths++;

            AdvanceSeconds(session, 20);

            Assert.That(shots, Is.GreaterThan(0));
            Assert.AreEqual(0, target.Hull);
            Assert.AreEqual(37, target.Shields);
            Assert.AreEqual(CombatUnitStatus.Active, target.Status);
            Assert.IsNotNull(session.GetGroup(target));
            Assert.AreEqual(0, effects);
            Assert.AreEqual(0, deaths);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Advance_QueuedDischargeActorEntersHyperspace_RejectsFire(bool sourceLeaves)
        {
            TacticalCombatSession session = CreateDischargeSession(HardpointWeaponType.Turbolaser);
            int shots = 0;
            session.ShotFired += _ => shots++;
            WaitForQueuedDischarge(session);
            session.GetUnit(sourceLeaves ? "a" : "b").Status = CombatUnitStatus.EnteringHyperspace;

            AdvanceSeconds(session, 12);

            Assert.AreEqual(0, shots);
        }

        [Test]
        public void Advance_QueuedImpactSourceLeavesAfterDischarge_StillDamagesActiveTarget()
        {
            TacticalCombatSession session = CreateDischargeSession(HardpointWeaponType.Turbolaser);
            CombatUnit source = session.GetUnit("a");
            CombatUnit target = session.GetUnit("b");
            session.ShotFired += _ => source.Status = CombatUnitStatus.Withdrawn;

            AdvanceSeconds(session, 20);

            Assert.That(target.Hull, Is.LessThan(1000));
        }

        [Test]
        public void Advance_InitialWeaponOnlyDamage_DoesNotApplyUnadmittedRepairs()
        {
            CapitalShip ship = CreateShip("a", 1000, 0);
            TacticalTestData.DamageComponents(ship, TacticalShipSystem.Weapons, 4);
            ship.DamageControl = 100;
            TacticalCombatSession session = CreateSession(ship, CreateShip("b", 1000, 0));
            CombatUnit target = session.GetUnit("a");
            int repairs = 0;
            session.SystemChanged += (unit, change) =>
            {
                if (ReferenceEquals(unit, target) && change.IsRepair)
                    repairs++;
            };

            AdvanceSeconds(session, 60);

            Assert.AreEqual(0, repairs);
            Assert.AreEqual(4, TacticalCombatDamage.GetDamage(target, TacticalShipSystem.Weapons));
        }

        [TestCase(CombatUnitStatus.Active)]
        [TestCase(CombatUnitStatus.EnteringHyperspace)]
        [TestCase(CombatUnitStatus.Destroyed)]
        public void Advance_QueuedComponentDamageAfterParticipationChanges_StillUpdatesRetainedUnit(
            CombatUnitStatus status
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0)
            );
            CombatUnit target = session.GetUnit("b");
            session.Damage.ApplyHit(
                target,
                HardpointWeaponType.Turbolaser,
                1,
                1,
                1,
                new FixedRandom(100),
                "a"
            );
            target.Status = status;
            target.Destroy();

            AdvanceSeconds(session, 6);

            Assert.AreEqual(
                1,
                TacticalCombatDamage.GetDamage(target, TacticalShipSystem.Hyperdrive)
            );
        }

        [Test, Combinatorial]
        public void Advance_QueuedIonDisruptionAfterParticipationChanges_AppliesEffectiveBatteryDisruption(
            [Values(
                CombatUnitStatus.Active,
                CombatUnitStatus.EnteringHyperspace,
                CombatUnitStatus.Destroyed
            )]
                CombatUnitStatus status,
            [Range(0, 9)] int componentOffset
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 1)
            );
            CombatUnit target = session.GetUnit("b");
            target.ApplyDisruption(11, 17);
            TacticalSystemEvent? applied = null;
            session.SystemChanged += (unit, change) =>
            {
                if (
                    ReferenceEquals(unit, target)
                    && change.Kind == TacticalSystemEventKind.Disruption
                )
                    applied = change;
            };
            session.Damage.ApplyHit(
                target,
                HardpointWeaponType.IonCannon,
                1,
                1,
                1,
                new FixedRandom(componentOffset),
                "a"
            );
            target.Status = status;
            target.Destroy();

            AdvanceSeconds(session, 6);

            Assert.IsTrue(applied.HasValue);
            Assert.AreEqual(0f, applied.Value.AttackDelay);
            Assert.Greater(applied.Value.MovementDelay.Value, 0f);
            Assert.AreEqual(11, target.AttackDelay);
            Assert.AreEqual(17, target.MovementDelay);
            TacticalWeaponArc? dischargedArc = componentOffset switch
            {
                2 or 3 => TacticalWeaponArc.Aft,
                4 or 5 => TacticalWeaponArc.Port,
                _ => null,
            };
            foreach (TacticalWeaponArc arc in Enum.GetValues(typeof(TacticalWeaponArc)))
                Assert.AreEqual(arc != dischargedArc, target.IsBatteryReady(arc), arc.ToString());
        }

        [TestCase(CombatUnitStatus.Active)]
        [TestCase(CombatUnitStatus.EnteringHyperspace)]
        [TestCase(CombatUnitStatus.Destroyed)]
        public void Advance_QueuedComponentRepairAfterParticipationChanges_StillUpdatesRetainedUnit(
            CombatUnitStatus status
        )
        {
            CapitalShip victim = CreateShip("b", 1000, 0);
            victim.DamageControl = 100;
            TacticalCombatSession session = CreateSession(CreateShip("a", 1000, 0), victim);
            CombatUnit target = session.GetUnit("b");
            TacticalCombatDamage.ApplyComponentEvent(target, TacticalShipSystem.Engines, false);
            session.Damage.AdvanceSystems(target, 1, new FixedRandom(0));
            target.Status = status;
            target.Destroy();

            AdvanceSeconds(session, 6);

            Assert.AreEqual(0, TacticalCombatDamage.GetDamage(target, TacticalShipSystem.Engines));
        }

        [Test]
        public void Advance_QueuedTractorRepairWithZeroHull_RetainsItsLock()
        {
            CapitalShip source = CreateShip("a", 1000, 1, tractorBeam: true);
            source.DamageControl = 100;
            TacticalCombatSession session = CreateSession(source, CreateShip("b", 1000000, 0));
            CombatUnit unit = session.GetUnit("a");
            AdvanceSeconds(session, 20);
            Assert.AreEqual("b", unit.TractorTargetID);
            TacticalCombatDamage.ApplyComponentEvent(unit, TacticalShipSystem.TractorBeam, false);
            session.Damage.AdvanceSystems(unit, 1, new FixedRandom(0));
            unit.Destroy();

            AdvanceSeconds(session, 12);

            Assert.AreEqual(
                0,
                TacticalCombatDamage.GetDamage(unit, TacticalShipSystem.TractorBeam)
            );
            Assert.AreEqual("b", unit.TractorTargetID);
        }

        [Test]
        public void Advance_RejectedTractorLock_KeepsTheSourcePending()
        {
            CapitalShip source = CreateShip("a", 1000, 1, tractorBeam: true);
            TacticalCombatSession session = CreateSession(source, CreateShip("b", 1000000, 0));
            CombatUnit contributor = session.GetUnit("a");
            CombatUnit target = session.GetUnit("b");

            for (int second = 0; second < 20 && !contributor.TractorCommandPending; second++)
                AdvanceSeconds(session, 1);
            Assert.IsTrue(contributor.TractorCommandPending);
            Assert.IsNull(contributor.TractorTargetID);
            target.Status = CombatUnitStatus.AwaitingWithdrawal;

            AdvanceSeconds(session, 6);
            Assert.IsTrue(contributor.TractorCommandPending);
            Assert.IsFalse(target.HasTractorSources);

            target.Status = CombatUnitStatus.Active;
            session.GetGroup(contributor).SetTarget(target);
            AdvanceSeconds(session, 15);

            Assert.IsNull(contributor.TractorTargetID);
            Assert.IsFalse(target.HasTractorSources);
        }

        [Test]
        public void Advance_FirstTractorSource_AnnouncesRetainedMembershipOnce()
        {
            CapitalShip source = CreateShip("a", 1000, 1, tractorBeam: true);
            TacticalCombatSession session = CreateSession(source, CreateShip("b", 1000000, 0));
            CombatUnit target = session.GetUnit("b");
            List<bool> transitions = new();
            session.TractorSourcesChanged += (unit, populated) =>
            {
                if (ReferenceEquals(unit, target))
                    transitions.Add(populated);
            };

            AdvanceSeconds(session, 20);

            Assert.IsTrue(target.HasTractorSources);
            Assert.Greater(target.TractorRestraint, 0);
            CollectionAssert.AreEqual(new[] { true }, transitions);
        }

        [Test]
        public void Advance_ZeroHullTractorContributor_RetainsMembershipWithZeroRestraint()
        {
            CapitalShip source = CreateShip("a", 1000, 1, tractorBeam: true);
            TacticalCombatSession session = CreateSession(source, CreateShip("b", 1000000, 0));
            CombatUnit target = session.GetUnit("b");
            List<bool> transitions = new();
            session.TractorSourcesChanged += (unit, populated) =>
            {
                if (ReferenceEquals(unit, target))
                    transitions.Add(populated);
            };
            AdvanceSeconds(session, 20);
            Assert.IsTrue(target.HasTractorSources);
            session.GetUnit("a").Destroy();

            AdvanceSeconds(session, 1);

            Assert.AreEqual(0, target.TractorRestraint);
            Assert.IsTrue(target.HasTractorSources);
            CollectionAssert.AreEqual(new[] { true }, transitions);
        }

        [Test]
        public void Advance_LastTractorSourceUnlocks_AnnouncesEmptyMembership()
        {
            CapitalShip source = CreateShip("a", 1000, 1, tractorBeam: true);
            TacticalCombatSession session = CreateSession(source, CreateShip("b", 1000000, 0));
            CombatUnit contributor = session.GetUnit("a");
            CombatUnit target = session.GetUnit("b");
            List<bool> transitions = new();
            session.TractorSourcesChanged += (unit, populated) =>
            {
                if (ReferenceEquals(unit, target))
                    transitions.Add(populated);
            };
            AdvanceSeconds(session, 20);
            Assert.IsTrue(target.HasTractorSources);
            for (int damage = 0; damage < 4; damage++)
                TacticalCombatDamage.ApplyComponentEvent(
                    contributor,
                    TacticalShipSystem.TractorBeam,
                    false
                );

            AdvanceSeconds(session, 12);

            Assert.IsFalse(target.HasTractorSources);
            Assert.IsNull(contributor.TractorTargetID);
            CollectionAssert.AreEqual(new[] { true, false }, transitions);
        }

        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        [TestCase(false, false, false)]
        public void Advance_GravityGeneratorPresentation_RequiresAdmittedActiveMovement(
            bool hasGravityWell,
            bool paused,
            bool expected
        )
        {
            CapitalShip source = CreateShip("a", 1000, 0);
            source.HasGravityWell = hasGravityWell;
            TacticalCombatSession session = CreateSession(source, CreateShip("b", 1000000, 0));
            int requests = 0;
            session.GravityWellPresentationRequested += unit =>
            {
                if (unit.InstanceID == "a")
                    requests++;
            };
            session.IsPaused = paused;

            AdvanceSeconds(session, 6);

            Assert.AreEqual(expected, requests > 0);
        }

        [Test]
        public void Advance_LethalQueuedWeaponImpact_ReportsRegisteredShooterBeforeExplosion()
        {
            CapitalShip source = CreateShip("a", 1000, 10000);
            foreach (Hardpoint hardpoint in source.GetHardpoints())
                hardpoint.Banks[0].Projectile.HullImpactSoundPaths = new() { "HeavyHullHit" };
            TacticalCombatSession session = CreateSession(
                source,
                CreateShip("b", 1000, 0),
                NotificationBank("TaskForce1TargetDestroyed", "SmallExplosion")
            );
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };
            session.ImpactApplied += (victim, weapon, impact, _) =>
            {
                Assert.AreSame(session.GetUnit("b"), victim);
                Assert.AreEqual(HardpointWeaponType.Turbolaser, weapon);
                Assert.AreEqual(TacticalCombatImpactKind.Destroyed, impact);
                Assert.AreEqual(0, victim.Hull);
                Assert.AreEqual(CombatUnitStatus.Active, victim.Status);
                output.Add("effect");
            };
            session.UnitDestroyed += _ => output.Add("destroyed");
            session.DestructionEffectRequested += _ =>
                Assert.Fail("A weapon impact already owns its destruction effect.");

            AdvanceSeconds(session, 20);

            Assert.AreEqual(CombatUnitStatus.Destroyed, session.GetUnit("b").Status);
            CollectionAssert.AreEqual(
                new[]
                {
                    "HeavyHullHit",
                    "TaskForce1TargetDestroyed",
                    "effect",
                    "SmallExplosion",
                    "destroyed",
                },
                output
            );
        }

        [TestCase(CombatSide.Attacker, "TaskForce1TargetDestroyed")]
        [TestCase(CombatSide.Defender, "TaskForce1TargetDestroyed")]
        public void Audio_PlayerKill_UsesFiringCapitalCategoryBeforeExplosion(
            CombatSide player,
            string reportID
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0),
                NotificationBank("SmallExplosion", "TaskForce1TargetDestroyed"),
                player
            );
            CombatUnit attacker =
                session.Units[0].Side == player ? session.Units[0] : session.Units[1];
            CombatUnit victim =
                session.Units[0].Side != player ? session.Units[0] : session.Units[1];
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            session.Damage.ApplyHit(
                victim,
                HardpointWeaponType.Turbolaser,
                2000,
                1,
                1,
                new SystemRandomProvider(1),
                attacker.InstanceID,
                impact =>
                {
                    if (impact == TacticalCombatImpactKind.Destroyed)
                        session.Audio.Enqueue(TacticalCombatSound.SmallExplosion);
                }
            );

            CollectionAssert.AreEqual(new[] { reportID, "SmallExplosion" }, output);
        }

        [TestCase(CombatSide.Attacker, "CrewAbandoningShip", "TaskForce1ShipLost")]
        [TestCase(CombatSide.Defender, "CrewAbandoningShip", "TaskForce1ShipLost")]
        public void Audio_PlayerCapitalLost_ReportsEveryCapturedPersonnelHostBeforeCategory(
            CombatSide player,
            string personnelID,
            string reportID
        )
        {
            string victimID = player == CombatSide.Attacker ? "a" : "b";
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0),
                NotificationBank("CrewAbandoningShip", "TaskForce1ShipLost"),
                player,
                new[] { victimID, "unrelated-host", victimID }
            );
            CombatUnit victim = session.GetUnit(victimID);
            CombatUnit attacker = session.GetUnit(victimID == "a" ? "b" : "a");
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            session.Damage.ApplyHit(
                victim,
                HardpointWeaponType.Turbolaser,
                2000,
                1,
                1,
                new SystemRandomProvider(1),
                attacker.InstanceID
            );

            CollectionAssert.AreEqual(new[] { personnelID, personnelID, reportID }, output);
        }

        [Test]
        public void Audio_PendingGroupTransfer_UsesAppliedOwnerAndCurrentPlayerSlot()
        {
            TacticalCombatSession session = CreateMembershipSession(
                NotificationBank(
                    "TaskForce1TargetDestroyed",
                    "TaskForce4TargetDestroyed",
                    "TaskForce6TargetDestroyed"
                )
            );
            CombatUnit attacker = session.GetUnit("first");
            TacticalCombatGroup applied = session.GetGroup(attacker);
            TacticalCombatGroup requested = session.CreateGroup(new[] { attacker });
            session.SetObjectGroup(CombatSide.Attacker, 0, null);
            session.SetObjectGroup(CombatSide.Attacker, 3, requested);
            session.SetObjectGroup(CombatSide.Attacker, 5, applied);
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            session.Damage.ApplyHit(
                session.GetUnit("enemy"),
                HardpointWeaponType.Turbolaser,
                200,
                1,
                1,
                new SystemRandomProvider(1),
                attacker.InstanceID
            );

            Assert.AreSame(applied, session.GetGroup(attacker));
            Assert.AreSame(requested, session.GetRequestedGroup(attacker));
            CollectionAssert.AreEqual(new[] { "TaskForce6TargetDestroyed" }, output);
        }

        [TestCase(0, "RedGroupTargetDestroyed")]
        [TestCase(3, "GoldGroupTargetDestroyed")]
        [TestCase(4, "ShipTargetDestroyed")]
        public void Audio_FighterCategorySlotCleared_UsesRetainedDeploymentCategory(
            int category,
            string reportID
        )
        {
            TacticalCombatSession session = CreateMembershipSession(
                NotificationBank(
                    "RedGroupTargetDestroyed",
                    "GoldGroupTargetDestroyed",
                    "ShipTargetDestroyed"
                ),
                fighterCategory: category
            );
            CombatUnit attacker = session.GetUnit("fighter");
            session.DeleteGroup(session.GetGroup(attacker));
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            session.Damage.ApplyHit(
                session.GetUnit("enemy"),
                HardpointWeaponType.Turbolaser,
                200,
                1,
                1,
                new SystemRandomProvider(1),
                attacker.InstanceID
            );

            CollectionAssert.AreEqual(new[] { reportID }, output);
        }

        [TestCase(null)]
        [TestCase("unregistered")]
        public void Audio_LethalHitWithoutRegisteredAttacker_DoesNotReportDestruction(
            string attackerID
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0),
                NotificationBank(
                    "ShipTargetDestroyed",
                    "TaskForce1TargetDestroyed",
                    "ShipDestroyed",
                    "TaskForce1ShipLost"
                )
            );
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            session.Damage.ApplyHit(
                session.GetUnit("b"),
                HardpointWeaponType.Turbolaser,
                2000,
                1,
                1,
                new SystemRandomProvider(1),
                attackerID
            );

            Assert.IsEmpty(output);
        }

        [Test]
        public void Audio_FiringUnitWithZeroHull_StillCreditsRegisteredShooter()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0),
                NotificationBank("TaskForce1TargetDestroyed")
            );
            session.GetUnit("a").Destroy();
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            session.Damage.ApplyHit(
                session.GetUnit("b"),
                HardpointWeaponType.Turbolaser,
                2000,
                1,
                1,
                new SystemRandomProvider(1),
                "a"
            );

            CollectionAssert.AreEqual(new[] { "TaskForce1TargetDestroyed" }, output);
        }

        [Test]
        public void Advance_WeaponImpacts_LeaveCampaignHullUnchanged()
        {
            CapitalShip attacker = CreateShip("attacker", 1000, 100);
            CapitalShip defender = CreateShip("defender", 1000, 0);
            TacticalCombatSession session = CreateSession(attacker, defender);
            AdvanceSeconds(session, 20);

            Assert.Less(session.GetUnit("defender").Hull, 1000);
            Assert.AreEqual(1000, defender.CurrentHullStrength);
        }

        [Test]
        public void Advance_SameSeedAndCommands_ProducesIdenticalBattleResults()
        {
            TacticalCombatSession first = CreateSession(
                CreateShip("a", 100, 100),
                CreateShip("b", 100, 100)
            );
            TacticalCombatSession second = CreateSession(
                CreateShip("a", 100, 100),
                CreateShip("b", 100, 100)
            );
            AdvanceSeconds(first, 60);
            AdvanceSeconds(second, 60);

            Assert.AreEqual(first.IsComplete, second.IsComplete);
            for (int index = 0; index < first.Units.Count; index++)
            {
                Assert.AreEqual(first.Units[index].Hull, second.Units[index].Hull);
                Assert.AreEqual(first.Units[index].Status, second.Units[index].Status);
                Assert.AreEqual(first.Units[index].Position, second.Units[index].Position);
            }
        }

        [Test]
        public void Advance_DischargeBeforeImpact_DelaysHullDamage()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 100),
                CreateShip("b", 1000, 0)
            );
            bool observedDischargeBeforeImpact = false;
            session.ShotFired += shot => observedDischargeBeforeImpact |= shot.Target.Hull == 1000;
            AdvanceSeconds(session, 20);

            Assert.IsTrue(observedDischargeBeforeImpact);
        }

        [Test]
        public void Advance_DestroyedSide_CompletesEncounter()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 1000),
                CreateShip("b", 10, 0)
            );
            AdvanceSeconds(session, 30);

            Assert.IsTrue(session.IsComplete);
            Assert.AreEqual(CombatUnitStatus.Destroyed, session.GetUnit("b").Status);
            Assert.IsNull(session.GetGroup(session.GetUnit("b")));
        }

        [Test]
        public void Advance_PausedEncounter_DoesNotAdvanceSystems()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 10),
                CreateShip("b", 100, 10)
            );
            session.IsPaused = true;
            AdvanceSeconds(session, 20);

            Assert.AreEqual(3, session.SystemTime);
            Assert.AreEqual(100, session.GetUnit("b").Hull);
        }

        [Test]
        public void CanWithdraw_OpposingGravityWell_PreventsDeparture()
        {
            CapitalShip interdictor = CreateShip("b", 100, 0);
            interdictor.HasGravityWell = true;
            TacticalCombatSession session = CreateSession(CreateShip("a", 100, 0), interdictor);

            Assert.IsFalse(session.CanWithdraw(CombatSide.Attacker));
        }

        [Test]
        public void CanWithdraw_DisabledHyperdrive_PreventsDeparture()
        {
            CapitalShip ship = CreateShip("a", 100, 0);
            ship.Components.GetDrive(0).CurrentHealth = 0;
            TacticalCombatSession session = CreateSession(ship, CreateShip("b", 100, 0));

            Assert.IsFalse(session.CanWithdraw(CombatSide.Attacker));
        }

        [Test]
        public void BeginWithdrawal_EligibleSide_StartsThirtySecondMinimumCountdown()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );

            Assert.IsTrue(session.BeginWithdrawal(CombatSide.Attacker));
            Assert.AreEqual(30000, session.GetSide(CombatSide.Attacker).WithdrawalMilliseconds);
            Assert.AreEqual(TacticalCombatOrder.Withdraw, session.Groups[0].Order);
        }

        [Test]
        public void Advance_WithdrawnShip_CompletesWithoutCampaignMutation()
        {
            CapitalShip ship = CreateShip("a", 100, 0);
            TacticalCombatSession session = CreateSession(ship, CreateShip("b", 100, 0));
            session.BeginWithdrawal(CombatSide.Attacker);
            AdvanceSeconds(session, 100);

            Assert.IsTrue(session.IsComplete);
            Assert.AreEqual(CombatUnitStatus.Withdrawn, session.GetUnit("a").Status);
            Assert.IsNull(session.GetGroup(session.GetUnit("a")));
            Assert.AreEqual(100, ship.CurrentHullStrength);
        }

        [Test]
        public void SetOrder_BeforeCommandDispatch_PreservesActiveBehavior()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            session.SetOrder(group, TacticalCombatOrder.HoldFire);
            Assert.AreEqual(TacticalCombatOrder.HoldFire, group.Order);
            Assert.AreEqual(TacticalCombatOrder.None, group.ActiveOrder);
        }

        [Test]
        public void SetOrder_AfterCommandDispatch_AppliesActiveBehavior()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            session.SetOrder(group, TacticalCombatOrder.HoldFire);
            AdvanceSeconds(session, 8);
            Assert.AreEqual(TacticalCombatOrder.HoldFire, group.ActiveOrder);
        }

        [Test]
        public void CreateGroup_DuplicateMember_LeavesPreviousFormationIntact()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            CombatUnit unit = session.GetUnit("a");
            TacticalCombatGroup group = session.GetGroup(unit);
            Assert.Throws<ArgumentException>(() => session.CreateGroup(new[] { unit, unit }));
            Assert.AreSame(group, session.GetGroup(unit));
            Assert.AreEqual(1, group.Members.Count);
        }

        [TestCase(CombatSide.Attacker)]
        [TestCase(CombatSide.Defender)]
        public void CreateGroup_LowInitialIDs_RetainsFactionRegistrationBase(
            CombatSide factionOneSide
        )
        {
            CombatSide factionZeroSide =
                factionOneSide == CombatSide.Attacker ? CombatSide.Defender : CombatSide.Attacker;
            CombatUnit first = TacticalCombatDeployment.CreateUnit(
                CreateShip("first", 100, 0),
                factionZeroSide,
                1
            );
            CombatUnit selected = TacticalCombatDeployment.CreateUnit(
                CreateShip("selected", 100, 0),
                factionOneSide,
                2
            );
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                },
                factionZeroSide,
                3
            );
            TacticalCombatGroup firstGroup = new(101, new[] { first }, Vector3.UnitZ);
            TacticalCombatGroup previous = new(104, new[] { selected }, -Vector3.UnitZ);
            TacticalCombatGroup fighterGroup = new(105, new[] { fighter }, Vector3.UnitZ);
            TacticalCombatSession session = new(
                new[] { first, selected, fighter },
                new[] { firstGroup, previous, fighterGroup },
                CreateSide(
                    CombatSide.Attacker,
                    factionOneSide == CombatSide.Attacker ? 1 : 0,
                    Vector3.UnitZ
                ),
                CreateSide(
                    CombatSide.Defender,
                    factionOneSide == CombatSide.Defender ? 1 : 0,
                    -Vector3.UnitZ
                ),
                factionOneSide,
                100,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach
            );

            TacticalCombatGroup requested = session.CreateGroup(new[] { selected });

            Assert.AreEqual(1000001, requested.ID);
            Assert.AreSame(previous, session.GetGroup(selected));
            Assert.AreSame(requested, session.GetRequestedGroup(selected));
            Assert.AreSame(fighterGroup, session.GetGroup(fighter));
            AdvanceSeconds(session, 8);
            Assert.AreSame(requested, session.GetGroup(selected));
            Assert.AreSame(fighterGroup, session.GetGroup(fighter));
            Assert.AreEqual(105, session.GetGroup(fighter)?.ID);
            Assert.IsEmpty(previous.Members);
            CollectionAssert.DoesNotContain(session.Groups, previous);
        }

        [Test]
        public void CreateGroup_QueuedOrderForReplacedGroup_DoesNotAffectReplacement()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            CombatUnit member = session.GetUnit("a");
            TacticalCombatGroup previous = session.GetGroup(member);
            session.SetOrder(previous, TacticalCombatOrder.Hammer);

            TacticalCombatGroup replacement = session.CreateGroup(new[] { member });
            AdvanceSeconds(session, 8);

            CollectionAssert.DoesNotContain(session.Groups, previous);
            Assert.AreSame(replacement, session.GetGroup(member));
            Assert.AreEqual(TacticalCombatOrder.None, replacement.ActiveOrder);
            Assert.IsEmpty(replacement.RequestedWaypoints);
        }

        [Test]
        public void CreateGroup_BeforeDispatch_PreservesAppliedOwnership()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit first = session.GetUnit("first");
            TacticalCombatGroup previous = session.GetGroup(first);

            TacticalCombatGroup requested = session.CreateGroup(new[] { first });

            Assert.AreSame(previous, session.GetGroup(first));
            Assert.AreSame(requested, session.GetRequestedGroup(first));
            CollectionAssert.AreEqual(new[] { first }, previous.Members);
            Assert.IsEmpty(previous.RequestedMembers);
            Assert.IsEmpty(requested.Members);
            CollectionAssert.DoesNotContain(session.Groups, requested);
        }

        [Test]
        public void CreateGroup_PausedCommands_PreservesAppliedRosterUntilResume()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit first = session.GetUnit("first");
            TacticalCombatGroup previous = session.GetGroup(first);
            session.IsPaused = true;
            TacticalCombatGroup requested = session.CreateGroup(new[] { first });

            AdvanceSeconds(session, 8);

            Assert.AreSame(previous, session.GetGroup(first));
            Assert.AreSame(requested, session.GetRequestedGroup(first));
            session.IsPaused = false;
            AdvanceSeconds(session, 8);
            Assert.AreSame(requested, session.GetGroup(first));
        }

        [Test]
        public void CreateGroup_OrderedMixedSelection_PreservesLeaderAndCommandGroupKind()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit[] ordered =
            {
                session.GetUnit("fighter"),
                session.GetUnit("first"),
                session.GetUnit("second"),
            };

            TacticalCombatGroup requested = session.CreateGroup(ordered);
            CombatUnit[] registryOrder = { ordered[2], ordered[0], ordered[1] };
            CollectionAssert.AreEqual(registryOrder, requested.RequestedMembers);
            Assert.AreSame(ordered[0], requested.RequestedLeader);
            AdvanceSeconds(session, 8);

            CollectionAssert.AreEqual(registryOrder, requested.Members);
            Assert.AreSame(ordered[0], requested.PrimaryMember);
            Assert.AreEqual(TacticalCombatGroupKind.Command, requested.Kind);
            Assert.AreEqual(TacticalCombatFormationKind.Line, requested.Formation.Kind);
        }

        [Test]
        public void CreateGroup_TwoReassignmentsBeforeDispatch_AppliesMembershipCommandsInOrder()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit first = session.GetUnit("first");
            TacticalCombatGroup transient = session.CreateGroup(new[] { first });
            TacticalCombatGroup final = session.CreateGroup(new[] { first });

            AdvanceSeconds(session, 8);

            Assert.AreSame(final, session.GetGroup(first));
            Assert.AreSame(final, session.GetRequestedGroup(first));
            CollectionAssert.DoesNotContain(session.Groups, transient);
            Assert.IsEmpty(transient.Members);
            Assert.IsEmpty(transient.RequestedMembers);
        }

        [Test]
        public void AddGroupMember_ExistingDestination_AppendsAfterDelayedRemoval()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit first = session.GetUnit("first");
            CombatUnit second = session.GetUnit("second");
            TacticalCombatGroup previous = session.GetGroup(second);
            TacticalCombatGroup destination = session.GetGroup(first);

            session.AddGroupMember(destination, second);
            Assert.AreSame(previous, session.GetGroup(second));
            CollectionAssert.AreEqual(new[] { second, first }, destination.RequestedMembers);
            AdvanceSeconds(session, 8);

            CollectionAssert.AreEqual(new[] { second, first }, destination.Members);
            Assert.AreSame(destination, session.GetGroup(second));
            CollectionAssert.DoesNotContain(session.Groups, previous);
        }

        [Test]
        public void SetTarget_FriendlyDesignation_PreservesRequestedAndAppliedLanes()
        {
            TacticalCombatSession session = CreateMembershipSession();
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("first"));
            CombatUnit friendly = session.GetUnit("second");
            session.SetTarget(group, friendly);
            session.SetOrder(group, TacticalCombatOrder.HoldFire);
            CollectionAssert.AreEqual(new[] { friendly }, group.RequestedTargets);
            Assert.IsNull(group.PrimaryTarget);

            AdvanceSeconds(session, 8);

            Assert.AreSame(friendly, group.PrimaryTarget);
            Assert.AreEqual(TacticalCombatOrder.HoldFire, group.ActiveOrder);
        }

        [Test]
        public void RemoveGroupMember_DesignatedLeader_PromotesFirstRemainingRegistryMember()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit first = session.GetUnit("first");
            CombatUnit second = session.GetUnit("second");
            CombatUnit fighter = session.GetUnit("fighter");
            TacticalCombatGroup group = session.CreateGroup(new[] { first, fighter, second });
            AdvanceSeconds(session, 8);

            session.RemoveGroupMember(group, first);
            Assert.AreSame(second, group.RequestedLeader);
            Assert.AreSame(first, group.PrimaryMember);
            AdvanceSeconds(session, 8);

            Assert.AreSame(second, group.PrimaryMember);
        }

        [Test]
        public void SetObjectGroup_PreviousOwnerRemoved_KeepsReplacementCategory()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit first = session.GetUnit("first");
            TacticalCombatGroup replacement = session.CreateGroup(new[] { first });
            Assert.IsNull(session.GetObjectGroup(CombatSide.Attacker, 0));
            session.SetObjectGroup(CombatSide.Attacker, 0, replacement);

            AdvanceSeconds(session, 8);

            Assert.AreSame(replacement, session.GetObjectGroup(CombatSide.Attacker, 0));
        }

        [TestCase(TacticalCombatFormationKind.Line)]
        [TestCase(TacticalCombatFormationKind.Surround)]
        public void SetFormation_FighterGroup_AppliesRequestedLayout(
            TacticalCombatFormationKind kind
        )
        {
            TacticalCombatSession session = CreateMembershipSession();
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("fighter"));

            session.SetFormation(group, kind);
            Assert.AreEqual(kind, group.RequestedFormation);
            Assert.AreEqual(TacticalCombatFormationKind.Direct, group.Formation.Kind);
            AdvanceSeconds(session, 8);

            Assert.AreEqual(kind, group.Formation.Kind);
            Assert.AreEqual(TacticalCombatGroupKind.Fighter, group.Kind);
        }

        [Test]
        public void SetFormation_CapitalDirectRequest_AppliesLineLayout()
        {
            TacticalCombatSession session = CreateMembershipSession();
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("first"));

            session.SetFormation(group, TacticalCombatFormationKind.Direct);
            AdvanceSeconds(session, 8);

            Assert.AreEqual(TacticalCombatFormationKind.Line, group.Formation.Kind);
        }

        [Test]
        public void DeleteGroup_BeforeDispatch_PreservesAppliedRoster()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit unit = session.GetUnit("first");
            TacticalCombatGroup previous = session.GetGroup(unit);

            session.DeleteGroup(previous);

            Assert.AreSame(previous, session.GetGroup(unit));
            Assert.IsNull(session.GetObjectGroup(CombatSide.Attacker, 0));
            AdvanceSeconds(session, 8);
            Assert.IsNull(session.GetGroup(unit));
            CollectionAssert.DoesNotContain(session.Groups, previous);
        }

        [Test]
        public void DeleteGroup_QueuedReplacement_PreservesNewRequestedOwner()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit unit = session.GetUnit("first");
            TacticalCombatGroup previous = session.GetGroup(unit);
            session.DeleteGroup(previous);
            TacticalCombatGroup replacement = session.CreateGroup(new[] { unit });

            AdvanceSeconds(session, 8);

            Assert.AreSame(replacement, session.GetGroup(unit));
            Assert.AreSame(replacement, session.GetRequestedGroup(unit));
        }

        [Test]
        public void AddGroupMember_AfterRemovingLastAppliedMember_PreservesIncomingMember()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit first = session.GetUnit("first");
            CombatUnit second = session.GetUnit("second");
            TacticalCombatGroup destination = session.GetGroup(first);
            session.RemoveGroupMember(destination, first);
            session.AddGroupMember(destination, second);

            AdvanceSeconds(session, 8);

            Assert.IsNull(session.GetGroup(first));
            Assert.AreSame(destination, session.GetGroup(second));
            Assert.AreSame(destination, session.GetRequestedGroup(second));
            CollectionAssert.AreEqual(new[] { second }, destination.Members);
        }

        [Test]
        public void DeleteGroup_WithRequestedIncomingMember_ReleasesBothRosters()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit first = session.GetUnit("first");
            CombatUnit second = session.GetUnit("second");
            TacticalCombatGroup destination = session.GetGroup(first);
            session.RemoveGroupMember(destination, first);
            session.AddGroupMember(destination, second);
            session.DeleteGroup(destination);

            AdvanceSeconds(session, 8);

            CollectionAssert.DoesNotContain(session.Groups, destination);
            Assert.IsNull(session.GetGroup(second));
            Assert.IsNull(session.GetRequestedGroup(second));
        }

        [Test]
        public void CaptureResult_UnfinishedEncounter_RejectsPrematureCommit()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            Assert.Throws<InvalidOperationException>(() => session.CaptureResult());
        }

        [Test]
        public void CaptureResult_CompletedEncounter_CapturesLossesWithoutChangingCampaignShips()
        {
            CapitalShip defender = CreateShip("b", 10, 0);
            TacticalCombatSession session = CreateSession(CreateShip("a", 1000, 1000), defender);
            AdvanceSeconds(session, 30);
            SpaceCombatResult result = session.CaptureResult();
            Assert.AreEqual(
                0,
                result
                    .ShipDamage.Single(damage => damage.Ship.InstanceID == defender.InstanceID)
                    .HullAfter
            );
            Assert.AreEqual(10, defender.CurrentHullStrength);
        }

        [Test]
        public void CaptureResult_ExportedComponentChanges_LeavesEncounterSystemsUnchanged()
        {
            TacticalCombatSession session = CreateCompletedExportSession();
            CombatUnit unit = session.GetUnit("exported");
            SpaceCombatResult outcome = session.CaptureResult();
            ShipDamageResult ship = outcome.ShipDamage.Single(item =>
                item.Ship.InstanceID == unit.InstanceID
            );
            uint previous = TacticalCombatDamage.GetDamage(unit, TacticalShipSystem.Engines);

            ComponentDamageResult component = ship.ComponentDamage.First();
            double? health = ((CapitalShip)unit.Unit)
                .GetInstalledComponents()
                .First(part => part.ComponentID == component.ComponentID)
                .Health;
            component.CurrentHealth = 0;
            Assert.AreEqual(
                health,
                ((CapitalShip)unit.Unit)
                    .GetInstalledComponents()
                    .First(part => part.ComponentID == component.ComponentID)
                    .Health
            );

            Assert.AreEqual(
                previous,
                TacticalCombatDamage.GetDamage(unit, TacticalShipSystem.Engines)
            );
        }

        [TestCase(0.5f, 1)]
        [TestCase(0f, 1)]
        [TestCase(-8f, 1)]
        [TestCase(1.9f, 1)]
        [TestCase(42.9f, 42)]
        [TestCase(float.NegativeInfinity, 1)]
        [TestCase(float.NaN, 0)]
        [TestCase(float.PositiveInfinity, 0)]
        [TestCase(2147483648f, int.MinValue)]
        [TestCase(4294967296f, 0)]
        [TestCase(9223372036854775808f, 0)]
        [TestCase(float.MaxValue, 0)]
        public void CaptureResult_RetainedCapital_ExportsHullThroughFinalSnapshotConversion(
            float hull,
            int expected
        )
        {
            TacticalCombatSession session = CreateCompletedExportSession();
            CombatUnit unit = session.GetUnit("exported");
            unit.RestorePools(hull, 0);

            SpaceCombatResult result = session.CaptureResult();

            Assert.AreEqual(
                expected,
                result
                    .ShipDamage.Single(damage => damage.Ship.InstanceID == unit.InstanceID)
                    .HullAfter
            );
            Assert.AreEqual(hull, unit.Hull);
        }

        [TestCase(0f)]
        [TestCase(0.5f)]
        [TestCase(50f)]
        [TestCase(float.NaN)]
        public void CaptureResult_DestroyedCapital_ExportsZeroRegardlessOfRetainedPool(float hull)
        {
            TacticalCombatSession session = CreateCompletedExportSession();
            CombatUnit unit = session.GetUnit("exported");
            unit.Status = CombatUnitStatus.Destroyed;
            unit.RestorePools(hull, 0);

            SpaceCombatResult result = session.CaptureResult();

            Assert.AreEqual(
                0,
                result
                    .ShipDamage.Single(damage => damage.Ship.InstanceID == unit.InstanceID)
                    .HullAfter
            );
            Assert.AreEqual(hull, unit.Hull);
        }

        [TestCase(0.5f, 1)]
        [TestCase(0f, 1)]
        [TestCase(-0.5f, 1)]
        [TestCase(-8f, -1)]
        [TestCase(7.9f, 1)]
        [TestCase(19.9f, 2)]
        [TestCase(float.NaN, 1)]
        [TestCase(float.PositiveInfinity, 1)]
        [TestCase(float.NegativeInfinity, 1)]
        [TestCase(17179869184f, int.MinValue)]
        [TestCase(34359738368f, 1)]
        public void CaptureResult_RetainedFighter_ExportsCountThroughFinalSnapshotConversion(
            float hull,
            int expected
        )
        {
            TacticalCombatSession session = CreateCompletedExportSession(fighter: true);
            CombatUnit unit = session.GetUnit("exported");
            unit.RestorePools(hull, 0);

            SpaceCombatResult result = session.CaptureResult();

            Assert.AreEqual(
                expected,
                result
                    .FighterLosses.Single(loss => loss.Fighter.InstanceID == unit.InstanceID)
                    .SquadsAfter
            );
            Assert.AreEqual(hull, unit.Hull);
        }

        [TestCase(0f)]
        [TestCase(4f)]
        [TestCase(96f)]
        [TestCase(float.NaN)]
        public void CaptureResult_DestroyedFighter_ExportsZeroRegardlessOfRetainedPool(float hull)
        {
            TacticalCombatSession session = CreateCompletedExportSession(fighter: true);
            CombatUnit unit = session.GetUnit("exported");
            unit.Status = CombatUnitStatus.Destroyed;
            unit.RestorePools(hull, 0);

            SpaceCombatResult result = session.CaptureResult();

            Assert.AreEqual(
                0,
                result
                    .FighterLosses.Single(loss => loss.Fighter.InstanceID == unit.InstanceID)
                    .SquadsAfter
            );
            Assert.AreEqual(hull, unit.Hull);
        }

        [TestCase(0.5f, 0)]
        [TestCase(0f, 0)]
        [TestCase(1.9f, 1)]
        [TestCase(float.NaN, 0)]
        [TestCase(float.PositiveInfinity, 0)]
        public void CaptureResult_BattleStation_ExportsStoredHullWithoutOrdinaryCapitalMinimum(
            float hull,
            int expected
        )
        {
            TacticalCombatSession session = CreateCompletedExportSession(station: true);
            CombatUnit unit = session.GetUnit("exported");
            unit.RestorePools(hull, 0);

            SpaceCombatResult result = session.CaptureResult();

            Assert.AreEqual(
                expected,
                result
                    .ShipDamage.Single(damage => damage.Ship.InstanceID == unit.InstanceID)
                    .HullAfter
            );
            Assert.AreEqual(hull, unit.Hull);
        }

        [Test]
        public void SetAttackMode_QueuedMode_LeavesActiveEngagementUntilCommandPhase()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0)
            );
            TacticalCombatGroup group = session.Groups[0];
            group.SetAttackMode(true);
            Assert.IsTrue(group.CloseAttack);
            Assert.IsFalse(group.ActiveCloseAttack);
            AdvanceSeconds(session, 5);
            Assert.IsTrue(group.ActiveCloseAttack);
        }

        [Test]
        public void SetFormation_QueuedFormation_ChangesOnlyDuringCommandPhase()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0)
            );
            TacticalCombatGroup group = session.Groups[0];
            session.SetFormation(group, TacticalCombatFormationKind.Surround);
            Assert.AreEqual(TacticalCombatFormationKind.Line, group.Formation.Kind);
            AdvanceSeconds(session, 5);
            Assert.AreEqual(TacticalCombatFormationKind.Surround, group.Formation.Kind);
        }

        [Test]
        public void RemoveTarget_BeforeDispatch_ChangesRequestedListOnly()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            session.RemoveTarget(group, session.GetUnit("b"));
            Assert.IsEmpty(group.RequestedTargets);
            Assert.AreSame(session.GetUnit("b"), group.PrimaryTarget);
        }

        [Test]
        public void RemoveTarget_AddThenRemoveBeforeDispatch_LeavesNoActiveTarget()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            session.SetTarget(group, session.GetUnit("b"), true);
            session.RemoveTarget(group, session.GetUnit("b"));
            AdvanceSeconds(session, 5);
            Assert.IsEmpty(group.RequestedTargets);
            Assert.IsEmpty(group.Targets);
        }

        [Test]
        public void RemoveTarget_RemoveThenAddBeforeDispatch_PreservesLatestRequest()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            CombatUnit target = session.GetUnit("b");
            session.RemoveTarget(group, target);
            session.SetTarget(group, target, true);
            AdvanceSeconds(session, 5);
            CollectionAssert.AreEqual(new[] { target }, group.RequestedTargets);
            CollectionAssert.AreEqual(new[] { target }, group.Targets);
        }

        [Test]
        public void RemoveWaypoint_AddThenRemoveBeforeDispatch_CancelsRoute()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            Vector3 waypoint = new(10000, 0, 0);
            session.SetWaypoint(group, waypoint, true);
            session.RemoveWaypoint(group, waypoint);
            AdvanceSeconds(session, 5);
            Assert.IsEmpty(group.RequestedWaypoints);
            Assert.IsFalse(group.HasWaypoints);
        }

        [Test]
        public void SetWaypoint_Append_UsesLatticeOrderForBothRoutes()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            Vector3 clickedFirst = session.Navigation.Waypoints[40];
            Vector3 earlier = session.Navigation.Waypoints[5];
            session.SetWaypoint(group, clickedFirst);
            session.SetWaypoint(group, earlier, true);

            CollectionAssert.AreEqual(new[] { earlier, clickedFirst }, group.RequestedWaypoints);
            Assert.IsNull(group.PrimaryWaypoint);

            AdvanceSeconds(session, 5);

            Assert.AreEqual(earlier, group.PrimaryWaypoint);
        }

        [Test]
        public void SetWaypoint_RepeatedAppend_StoresOneNavigationPoint()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            Vector3 waypoint = new(10000, 0, 0);
            session.SetWaypoint(group, waypoint, true);
            session.SetWaypoint(group, waypoint, true);
            AdvanceSeconds(session, 5);
            CollectionAssert.AreEqual(new[] { waypoint }, group.RequestedWaypoints);
        }

        [Test]
        public void AttackFighters_DestroyedTarget_ReassignsTheExistingOrder()
        {
            CombatUnit fighter = DeployFighter("fighter", CombatSide.Attacker, 1, 16);
            CombatUnit first = DeployFighter("first", CombatSide.Defender, 1000001, 12);
            CombatUnit reserve = DeployFighter("reserve", CombatSide.Defender, 1000002, 8);
            TacticalCombatGroup group = new(2, new[] { fighter }, Vector3.UnitZ)
            {
                FighterCategory = 0,
            };
            TacticalCombatSession session = new(
                new[] { fighter, first, reserve },
                new[]
                {
                    group,
                    new TacticalCombatGroup(1000003, new[] { first, reserve }, -Vector3.UnitZ),
                },
                CreateSide(CombatSide.Attacker, 0, Vector3.UnitZ),
                CreateSide(CombatSide.Defender, 1, -Vector3.UnitZ),
                CombatSide.Attacker,
                200,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach
            );

            session.Selection.QueueFighterCategory(0);
            session.Selection.ProcessPendingCommands();
            session.Selection.RequestOrder(TacticalCombatOrder.AttackFighters);
            for (
                int frame = 0;
                frame < 200 && group.ActiveOrder == TacticalCombatOrder.None;
                frame++
            )
                session.Advance(50);

            Assert.AreEqual(TacticalCombatOrder.AttackFighters, group.ActiveOrder);
            Assert.IsEmpty(group.RequestedTargets, "The systems tick has not run yet.");
            session.Advance(50);
            CollectionAssert.AreEqual(new[] { first }, group.RequestedTargets);

            AdvanceSeconds(session, 8);
            Assert.AreSame(first, group.PrimaryTarget);
            first.Destroy();
            first.Status = CombatUnitStatus.Destroyed;
            AdvanceSeconds(session, 8);

            Assert.AreSame(reserve, group.PrimaryTarget);
            Assert.AreEqual(TacticalCombatOrder.AttackFighters, group.ActiveOrder);

            static CombatUnit DeployFighter(string id, CombatSide side, int index, int laser)
            {
                CombatUnit unit = TacticalCombatDeployment.CreateUnit(
                    new Starfighter
                    {
                        InstanceID = id,
                        CurrentSquadronSize = 12,
                        MaxSquadronSize = 12,
                        LaserCannon = laser,
                        SublightSpeed = 4,
                    },
                    side,
                    index
                );
                unit.Position = new Vector3(0, 0, side == CombatSide.Attacker ? -80 : 80);
                return unit;
            }
        }

        [TestCase(CombatSide.Attacker)]
        [TestCase(CombatSide.Defender)]
        public void SynchronizedTargetLoss_EitherHostSide_FightersMoveOn(CombatSide host)
        {
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    SublightSpeed = 4,
                },
                CombatSide.Attacker,
                1
            );
            fighter.Position = new Vector3(0, 0, -80);
            CombatUnit first = TacticalCombatDeployment.CreateUnit(
                CreateShip("first", 100, 0),
                CombatSide.Defender,
                1000001
            );
            first.Position = new Vector3(-80, 0, 80);
            CombatUnit second = TacticalCombatDeployment.CreateUnit(
                CreateShip("second", 100, 0),
                CombatSide.Defender,
                1000002
            );
            second.Position = new Vector3(80, 0, 80);
            TacticalCombatGroup group = new(2, new[] { fighter }, Vector3.UnitZ)
            {
                FighterCategory = 0,
            };
            TacticalCombatSession session = new(
                new[] { fighter, first, second },
                new[]
                {
                    group,
                    new TacticalCombatGroup(1000003, new[] { first, second }, -Vector3.UnitZ),
                },
                CreateSide(CombatSide.Attacker, 0, Vector3.UnitZ),
                CreateSide(CombatSide.Defender, 1, -Vector3.UnitZ),
                host,
                400,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach
            );
            session.ConfigureSynchronizedAuthority();

            Apply(new() { Kind = TacticalCombatCommandKind.FighterCategory });
            Apply(new() { Kind = TacticalCombatCommandKind.Object, UnitID = first.InstanceID });
            Apply(
                new()
                {
                    Kind = TacticalCombatCommandKind.Object,
                    UnitID = second.InstanceID,
                    Extend = true,
                }
            );
            AdvanceSeconds(session, 10);
            CollectionAssert.AreEqual(new[] { first, second }, group.Targets);

            first.Destroy();
            first.Status = CombatUnitStatus.Destroyed;
            AdvanceSeconds(session, 10);

            CollectionAssert.AreEqual(new[] { second }, group.RequestedTargets);
            Assert.AreSame(second, group.PrimaryTarget);

            void Apply(TacticalCombatCommand command) =>
                Assert.IsTrue(session.ApplySynchronizedCommand(CombatSide.Attacker, command));
        }

        [Test]
        public void SetOrder_HoldFire_PreservesDesignatedTarget()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            session.SetOrder(group, TacticalCombatOrder.HoldFire);
            AdvanceSeconds(session, 5);
            CollectionAssert.AreEqual(new[] { session.GetUnit("b") }, group.RequestedTargets);
            Assert.AreSame(session.GetUnit("b"), group.PrimaryTarget);
        }

        [Test]
        public void SetOrder_None_ClearsRequestedTargetsBeforeDispatch()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("a"));
            session.SetOrder(group, TacticalCombatOrder.None);
            Assert.IsEmpty(group.RequestedTargets);
            Assert.AreSame(session.GetUnit("b"), group.PrimaryTarget);
        }

        [Test]
        public void ActiveAttackRun_SuccessMovie_RemovesStationBeforeLaunchAndResetsOrderAfterward()
        {
            TacticalCombatSession session = CreateAttackSession();
            TacticalCombatOrder? orderAtLaunch = null;
            CombatUnitStatus? stationAtLaunch = null;
            session.AttackRunMovieRequested += request =>
            {
                orderAtLaunch = request.AttackRun.Group.Order;
                stationAtLaunch = session.BattleStation.Unit.Status;
            };

            session.ActiveAttackRun.ApplyState(TacticalCombatAttackRunState.Succeeded);

            Assert.AreEqual(CombatUnitStatus.Destroyed, stationAtLaunch);
            Assert.AreEqual(TacticalCombatOrder.AttackBattleStation, orderAtLaunch);
            Assert.AreEqual(TacticalCombatOrder.None, session.ActiveAttackRun.Group.Order);
        }

        [Test]
        public void ActiveAttackRun_FailureMovie_DestroysSquadronAfterLaunch()
        {
            TacticalCombatSession session = CreateAttackSession();
            CombatUnitStatus? atLaunch = null;
            session.AttackRunMovieRequested += _ => atLaunch = session.GetUnit("fighter").Status;

            session.ActiveAttackRun.ApplyState(TacticalCombatAttackRunState.Failed);

            Assert.AreEqual(CombatUnitStatus.AttackingBattleStation, atLaunch);
            Assert.AreEqual(CombatUnitStatus.Destroyed, session.GetUnit("fighter").Status);
        }

        [Test]
        public void ActiveAttackRun_NotificationLifecycle_RoutesCuesOnceAndReleasesRemovedHelper()
        {
            TacticalCombatSession session = CreateAttackSession(
                definition: NotificationBank(
                    "RedGroupDeathStarAttackApproach",
                    "RedGroupDeathStarAttackCommencing",
                    "AttackRunAllWingsReportIn",
                    "RedGroupDeathStarAttackFailed"
                ),
                fighterCategory: 0,
                enterAttackSequence: false
            );
            TacticalCombatAttackRun run = session.ActiveAttackRun;
            List<string> messages = new();
            session.Audio.Playback = (clip, _) =>
            {
                messages.Add(clip);
                return null;
            };
            session.AttackRunMovieRequested += _ =>
                CollectionAssert.AreEqual(
                    new[]
                    {
                        "RedGroupDeathStarAttackApproach",
                        "RedGroupDeathStarAttackCommencing",
                        "AttackRunAllWingsReportIn",
                        "RedGroupDeathStarAttackFailed",
                    },
                    messages
                );

            run.Advance(0);
            run.ApplyState(TacticalCombatAttackRunState.Starting);
            run.Advance(0);
            run.ApplyState(TacticalCombatAttackRunState.Failed);
            TacticalCombatMovieRequest movie = session.PendingAttackRunMovie;
            CollectionAssert.DoesNotContain(session.Groups, run.Group);

            run.ApplyState(TacticalCombatAttackRunState.Failed);

            CollectionAssert.AreEqual(
                new[]
                {
                    "RedGroupDeathStarAttackApproach",
                    "RedGroupDeathStarAttackCommencing",
                    "AttackRunAllWingsReportIn",
                    "RedGroupDeathStarAttackFailed",
                },
                messages
            );
            Assert.AreSame(movie, session.PendingAttackRunMovie);
            movie.Complete();
            Assert.IsFalse(session.IsPaused);
        }

        [Test]
        public void ActiveAttackRun_ReplacedHelper_DoesNotRetainNotificationOrMovieOwnership()
        {
            TacticalCombatSession session = CreateAttackSession(
                definition: NotificationBank(
                    "RedGroupDeathStarAttackApproach",
                    "RedGroupDeathStarAttackCommencing",
                    "AttackRunAllWingsReportIn",
                    "RedGroupDeathStarAttackFailed"
                ),
                fighterCategory: 0
            );
            TacticalCombatAttackRun previous = session.ActiveAttackRun;
            TacticalCombatGroup group = previous.Group;
            session.SetOrder(group, TacticalCombatOrder.None);
            for (
                int frame = 0;
                frame < 200 && group.ActiveOrder != TacticalCombatOrder.None;
                frame++
            )
                session.Advance(50);
            Assert.AreEqual(TacticalCombatOrder.None, group.ActiveOrder);
            Assert.AreEqual(TacticalCombatAttackRunState.Cancelled, previous.State);
            session.SetOrder(group, TacticalCombatOrder.AttackBattleStation);
            for (
                int frame = 0;
                frame < 200 && ReferenceEquals(previous, session.ActiveAttackRun);
                frame++
            )
                session.Advance(50);
            TacticalCombatAttackRun current = session.ActiveAttackRun;
            Assert.AreNotSame(previous, current);
            List<string> messages = new();
            session.Audio.Playback = (clip, _) =>
            {
                messages.Add(clip);
                return null;
            };

            previous.ApplyState(TacticalCombatAttackRunState.Failed);

            Assert.IsEmpty(messages);
            Assert.IsNull(session.PendingAttackRunMovie);
            Assert.AreSame(current, group.AttackRun);
            Assert.AreNotEqual(CombatUnitStatus.Destroyed, session.GetUnit("fighter").Status);
        }

        [Test]
        public void SetOrder_FailedAttackGroupRemoved_AllowsNextEligibleAttack()
        {
            TacticalCombatSession session = CreateAttackSession(reserveFighter: true);
            TacticalCombatAttackRun failed = session.ActiveAttackRun;
            TacticalCombatGroup reserve = session.GetGroup(session.GetUnit("reserve"));

            failed.ApplyState(TacticalCombatAttackRunState.Failed);
            session.PendingAttackRunMovie.Complete();

            CollectionAssert.DoesNotContain(session.Groups, failed.Group);
            Assert.IsNull(session.GetGroup(session.GetUnit("fighter")));
            Assert.IsNull(session.GetGroup(session.GetUnit("fighter")));
            Assert.IsTrue(session.CanAttackBattleStation(CombatSide.Attacker));
            session.SetOrder(reserve, TacticalCombatOrder.AttackBattleStation);
            AdvanceSeconds(session, 5);

            Assert.AreNotSame(failed, session.ActiveAttackRun);
            Assert.AreSame(reserve, session.ActiveAttackRun.Group);
        }

        [Test]
        public void Advance_AttackConclusionQueuedAfterRegrouping_IgnoresRemovedRun()
        {
            TacticalCombatSession session = CreateAttackSession();
            TacticalCombatAttackRun removed = session.ActiveAttackRun;
            TacticalCombatGroup replacement = session.CreateGroup(
                new[] { session.GetUnit("fighter") }
            );
            removed.Advance(120000);

            AdvanceSeconds(session, 5);

            Assert.IsNull(session.PendingAttackRunMovie);
            Assert.IsTrue(session.BattleStation.IsOperational);
            Assert.AreSame(replacement, session.GetGroup(session.GetUnit("fighter")));
            Assert.AreEqual(TacticalCombatOrder.None, replacement.ActiveOrder);
        }

        [Test]
        public void Advance_MovieWithoutPresentationListener_RemainsPausedUntilAcknowledged()
        {
            TacticalCombatSession session = CreateAttackSession();
            session.ActiveAttackRun.ApplyState(TacticalCombatAttackRunState.Succeeded);
            int time = session.SystemTime;

            session.Advance(10000);

            Assert.AreEqual(time, session.SystemTime);
            Assert.IsFalse(session.PendingAttackRunMovie.IsComplete);
        }

        [Test]
        public void Advance_PausedElapsed_ResumesOneModuloReducedTick()
        {
            TacticalCombatSession session = CreateAttackSession();
            session.IsPaused = true;
            int before = session.SystemTime;
            session.Advance(20500);
            session.IsPaused = false;

            session.Advance(1);
            session.Advance(1);

            Assert.AreEqual(before + 1, session.SystemTime);
        }

        [Test]
        public void ActiveAttackRun_EnabledNotifications_SuspendsSchedulingOnlyDuringMovieLaunch()
        {
            TacticalCombatSession session = CreateAttackSession();
            bool? enabledDuringLaunch = null;
            session.AttackRunMovieRequested += _ =>
                enabledDuringLaunch = session.Audio.Notifications.Enabled;

            session.ActiveAttackRun.ApplyState(TacticalCombatAttackRunState.Succeeded);

            Assert.AreEqual(false, enabledDuringLaunch);
            Assert.IsTrue(session.Audio.Notifications.Enabled);
        }

        [Test]
        public void ActiveAttackRun_DisabledNotifications_PreservesDisabledSchedulingAfterLaunch()
        {
            TacticalCombatSession session = CreateAttackSession();
            session.Audio.Notifications.Enabled = false;

            session.ActiveAttackRun.ApplyState(TacticalCombatAttackRunState.Succeeded);

            Assert.IsFalse(session.Audio.Notifications.Enabled);
        }

        [TestCase(CombatSide.Attacker, true, false)]
        [TestCase(CombatSide.Defender, false, false)]
        [TestCase(CombatSide.Attacker, true, true)]
        [TestCase(CombatSide.Defender, false, true)]
        public void FireSuperlaser_LiveTarget_ReportsSoundAndPlayerAdvisorBeforeVisual(
            CombatSide player,
            bool allianceAdvisor,
            bool authoredSound
        )
        {
            CapitalShip station = CreateShip("station", 1000, 0);
            station.CanDestroyPlanets = true;
            const string clipPath = "Pack/Effects/station-fire";
            if (authoredSound)
                station.Superlaser = new Superlaser { FiringSoundPaths = new() { clipPath } };
            TacticalCombatSession session = CreateSession(
                CreateShip("target", 1000, 0),
                station,
                NotificationBank("Superlaser", "DeathStarFiringAtFleet"),
                player
            );
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };
            session.SuperlaserFired += (_, _) => output.Add("visual");
            Assert.IsTrue(session.FireSuperlaser(session.GetUnit("target")));
            AdvanceSeconds(session, 5);
            string expected = authoredSound ? clipPath : "Superlaser";
            CollectionAssert.Contains(
                session.Audio.GetClipPaths(session.InstalledWeapons),
                expected
            );
            CollectionAssert.AreEqual(
                allianceAdvisor
                    ? new[] { expected, "DeathStarFiringAtFleet", "visual" }
                    : new[] { expected, "visual" },
                output
            );
        }

        [Test]
        public void FireSuperlaser_TargetDestroyedBeforeDispatch_StillDispatchesVisualWithoutSound()
        {
            CapitalShip station = CreateShip("station", 1000, 0);
            station.CanDestroyPlanets = true;
            TacticalCombatSession session = CreateSession(
                CreateShip("target", 1000, 0),
                station,
                NotificationBank("Superlaser", "DeathStarFiringAtFleet")
            );
            CombatUnit target = session.GetUnit("target");
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };
            session.SuperlaserFired += (_, _) => output.Add("visual");
            Assert.IsTrue(session.FireSuperlaser(target));
            target.Destroy();
            AdvanceSeconds(session, 5);
            CollectionAssert.AreEqual(new[] { "visual" }, output);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FireSuperlaser_AdmittedTarget_RequestsExplosionThenEffectBeforeDeactivation(
            bool authoredEffect
        )
        {
            CapitalShip station = CreateShip("station", 1000, 0);
            station.CanDestroyPlanets = true;
            if (authoredEffect)
                station.Superlaser = new Superlaser
                {
                    FiringEffect = new CombatEffect { DurationSeconds = 0.2f },
                };
            TacticalCombatSession session = CreateSession(
                CreateShip("target", 1000, 0),
                station,
                NotificationBank(
                    "SmallExplosion",
                    "TaskForce1TargetDestroyed",
                    "TaskForce1ShipLost",
                    "CrewAbandoningShip"
                )
            );
            CombatUnit target = session.GetUnit("target");
            List<string> output = new();
            int firedAt = -1;
            int hitAt = -1;
            session.SuperlaserFired += (_, _) => firedAt = session.SystemTime;
            session.Audio.Playback = (clip, _) =>
            {
                Assert.AreEqual(1000, target.Hull);
                Assert.IsNotNull(session.GetGroup(target));
                output.Add(clip);
                return null;
            };
            session.DestructionEffectRequested += unit =>
            {
                Assert.AreSame(target, unit);
                Assert.AreEqual(1000, unit.Hull);
                Assert.AreEqual(CombatUnitStatus.Active, unit.Status);
                Assert.IsNotNull(session.GetGroup(unit));
                output.Add("effect");
            };
            session.UnitDestroyed += unit =>
            {
                Assert.AreSame(target, unit);
                Assert.AreEqual(0, unit.Hull);
                Assert.AreEqual(CombatUnitStatus.Destroyed, unit.Status);
                Assert.IsNull(session.GetGroup(unit));
                hitAt = session.SystemTime;
                output.Add("destroyed");
            };
            session.ImpactApplied += (_, _, _, _) =>
                Assert.Fail("A direct command does not apply a weapon impact.");

            Assert.IsTrue(session.FireSuperlaser(target));
            for (int frame = 0; frame < 420 && target.Status != CombatUnitStatus.Destroyed; frame++)
                session.Advance(1000f / 60);

            CollectionAssert.AreEqual(new[] { "SmallExplosion", "effect", "destroyed" }, output);
            Assert.That(hitAt - firedAt, Is.EqualTo(1));
        }

        [Test]
        public void BeginWithdrawal_NewlyUnreadyCapital_RequestsScuttleEffectBeforeDeactivation()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("target", 1000, 0),
                CreateShip("enemy", 1000, 0),
                NotificationBank(
                    "SmallExplosion",
                    "TaskForce1TargetDestroyed",
                    "TaskForce1ShipLost",
                    "CrewAbandoningShip"
                )
            );
            CombatUnit target = session.GetUnit("target");
            Assert.IsTrue(session.BeginWithdrawal(CombatSide.Attacker));
            TacticalCombatDamage.ApplyComponentEvent(target, TacticalShipSystem.Hyperdrive, false);
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                Assert.AreEqual(1000, target.Hull);
                Assert.IsTrue(target.IsActiveDisplayObject);
                output.Add(clip);
                return null;
            };
            session.DestructionEffectRequested += unit =>
            {
                Assert.AreSame(target, unit);
                Assert.AreEqual(1000, unit.Hull);
                Assert.IsTrue(unit.IsActiveDisplayObject);
                Assert.IsNotNull(session.GetGroup(unit));
                output.Add("effect");
            };
            session.UnitDestroyed += unit =>
            {
                Assert.AreSame(target, unit);
                Assert.AreEqual(0, unit.Hull);
                Assert.AreEqual(CombatUnitStatus.Destroyed, unit.Status);
                Assert.IsNull(session.GetGroup(unit));
                output.Add("destroyed");
            };

            for (
                int frame = 0;
                frame < 2400 && target.Status != CombatUnitStatus.Destroyed;
                frame++
            )
                session.Advance(50);

            CollectionAssert.AreEqual(new[] { "SmallExplosion", "effect", "destroyed" }, output);
        }

        [TestCase(CombatSide.Attacker, false)]
        [TestCase(CombatSide.Defender, true)]
        public void Advance_StationChargeCrossing_AnnouncesOnlyToEmpireBeforeChargeStore(
            CombatSide player,
            bool shouldAnnounce
        )
        {
            CapitalShip station = CreateShip("station", 1000, 0);
            station.CanDestroyPlanets = true;
            TacticalCombatSession session = CreateSession(
                CreateShip("target", 1000, 0),
                station,
                NotificationBank("DeathStarSuperlaserReady"),
                player
            );
            float announcedCharge = -1;
            session.Audio.Playback = (_, _) =>
            {
                announcedCharge = session.BattleStation.Charge;
                return null;
            };
            session.BattleStation.Fire();
            session.BattleStation.Advance(300000);
            Assert.AreEqual(shouldAnnounce ? 0 : -1, announcedCharge);
            Assert.AreEqual(100, session.BattleStation.Charge);
        }

        [TestCase(CombatSide.Attacker)]
        [TestCase(CombatSide.Defender)]
        public void Advance_EnteringHyperspace_RetainsPositionAndFacesOppositeSideLane(
            CombatSide side
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0)
            );
            SchedulerClock clock = new(0);
            StartClockedSession(session, clock);
            CombatUnit unit = session.Units[(int)side];
            Vector3 position = unit.Position;
            unit.Status = CombatUnitStatus.EnteringHyperspace;
            unit.Heading = Vector3.UnitX;

            clock.Advance(16);
            session.AdvanceClocked(16);

            Assert.AreEqual(-session.GetSide(side).Forward, unit.Heading);
            Assert.AreEqual(position, unit.Position);
            Assert.Greater(unit.HyperspaceMilliseconds, 0);
        }

        [Test]
        public void Advance_DepartureTimerCompletes_ResetsBeforeAwaitingWithdrawal()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0)
            );
            SchedulerClock clock = new(0);
            StartClockedSession(session, clock);
            CombatUnit unit = session.Units[0];
            unit.Status = CombatUnitStatus.EnteringHyperspace;
            unit.HyperspaceMilliseconds = 3990;

            clock.Advance(16);
            session.AdvanceClocked(16);

            Assert.AreEqual(CombatUnitStatus.AwaitingWithdrawal, unit.Status);
            Assert.AreEqual(0, unit.HyperspaceMilliseconds);
        }

        [TestCase(0f, true)]
        [TestCase(float.NaN, true)]
        [TestCase(1f, false)]
        public void Advance_EnteringHyperspaceTimer_AnnouncesOnlyAtZeroOrUnorderedValue(
            float elapsed,
            bool shouldAnnounce
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                CreateShip("b", 1000, 0),
                NotificationBank("CapitalShipRetreat")
            );
            SchedulerClock clock = new(0);
            StartClockedSession(session, clock);
            CombatUnit unit = session.GetUnit("a");
            unit.Status = CombatUnitStatus.EnteringHyperspace;
            unit.HyperspaceMilliseconds = elapsed;
            List<float> observedTimers = new();
            session.Audio.Playback = (_, _) =>
            {
                observedTimers.Add(unit.HyperspaceMilliseconds);
                return null;
            };
            clock.Advance(16);
            session.AdvanceClocked(16);
            Assert.AreEqual(shouldAnnounce ? 1 : 0, observedTimers.Count);
            if (shouldAnnounce)
                Assert.AreEqual(elapsed, observedTimers[0]);
        }

        [Test]
        public void Advance_EnteringHyperspaceFighter_UsesFighterAnimationSound()
        {
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                },
                CombatSide.Attacker,
                0
            );
            CombatUnit enemy = TacticalCombatDeployment.CreateUnit(
                CreateShip("enemy", 1000, 0),
                CombatSide.Defender,
                1000000
            );
            TacticalCombatSession session = CreateEncounter(
                fighter,
                enemy,
                NotificationBank("FighterRetreat"),
                CombatSide.Attacker
            );
            SchedulerClock clock = new(0);
            StartClockedSession(session, clock);
            fighter.Status = CombatUnitStatus.EnteringHyperspace;
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };
            clock.Advance(16);
            session.AdvanceClocked(16);
            CollectionAssert.AreEqual(new[] { "FighterRetreat" }, output);
        }

        [TestCase(CombatSide.Attacker, "FleetReady")]
        [TestCase(CombatSide.Defender, "FleetReady")]
        public void Advance_PausedStartup_QueuesSelectedFactionBriefing(
            CombatSide player,
            string messageID
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0),
                NotificationBank("FleetReady"),
                player
            );
            session.IsPaused = true;
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            session.Advance(16);

            CollectionAssert.AreEqual(new[] { messageID }, output);
            Assert.AreEqual(3, session.SystemTime);
        }

        [Test]
        public void Advance_ZeroHullActiveParticipant_DoesNotCaptureTerminalExtinction()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            AdvanceSeconds(session, 3);
            session.GetUnit("b").Destroy();

            session.Advance(16);

            Assert.IsTrue(session.IsDirectControlEnabled);
            Assert.IsFalse(session.IsComplete);
        }

        [TestCase(CombatSide.Attacker, "EnemyFleetDestroyed")]
        [TestCase(CombatSide.Defender, "FleetDestroyed")]
        public void Advance_EmpireExtinction_QueuesSelectedFactionTerminalCue(
            CombatSide player,
            string messageID
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0),
                NotificationBank("EnemyFleetDestroyed", "FleetDestroyed"),
                player
            );
            SchedulerClock clock = new(0);
            StartClockedSession(session, clock);
            session.GetUnit("b").Status = CombatUnitStatus.Destroyed;
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            clock.Advance(16);
            session.AdvanceClocked(16);

            CollectionAssert.AreEqual(new[] { messageID }, output);
            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Attacker, session.Winner);
        }

        [TestCase(CombatSide.Attacker, "FleetDestroyed", "EnemyFleetDestroyed")]
        [TestCase(CombatSide.Defender, "EnemyFleetDestroyed", "FleetDestroyed")]
        public void Advance_SynchronizedEnding_QueuesTheRemoteCueBeforeTheLocalCue(
            CombatSide player,
            string remoteMessage,
            string localMessage
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0),
                NotificationBank("EnemyFleetDestroyed", "FleetDestroyed"),
                player
            );
            session.ConfigureSynchronizedAuthority();
            SchedulerClock clock = new(0);
            StartClockedSession(session, clock);
            session.GetUnit("b").Status = CombatUnitStatus.Destroyed;

            clock.Advance(16);
            session.AdvanceClocked(16);

            TacticalCombatEvent[] cues = session
                .CaptureSnapshot(1)
                .Effects.Where(effect =>
                    effect.Kind == TacticalCombatEventKind.Notification
                    && effect.CueName is "EnemyFleetDestroyed" or "FleetDestroyed"
                )
                .ToArray();
            CollectionAssert.AreEqual(
                new[] { remoteMessage, localMessage },
                cues.Select(cue => cue.CueName)
            );
            Assert.IsTrue(cues.All(cue => cue.HasRecipient));
            Assert.AreNotEqual(player, cues[0].Recipient);
            Assert.AreEqual(player, cues[1].Recipient);
        }

        [Test]
        public void Advance_TerminalAssessment_SuspendsDirectCommandsBeforeCompletion()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            SchedulerClock clock = new(0);
            StartClockedSession(session, clock);
            Assert.IsTrue(session.IsDirectControlEnabled);
            session.GetUnit("b").Status = CombatUnitStatus.Destroyed;

            clock.Advance(16);
            session.AdvanceClocked(16);

            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Attacker, session.Winner);
            Assert.IsFalse(session.IsComplete);
            Assert.IsFalse(session.IsDirectControlEnabled);
        }

        [Test]
        public void Advance_MutualExtinction_CompletesAsADrawWithoutATerminalCue()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            AdvanceSeconds(session, 3);
            session.GetUnit("a").Status = CombatUnitStatus.Destroyed;
            session.GetUnit("b").Status = CombatUnitStatus.Destroyed;
            List<string> messages = new();
            session.Audio.CueRequested += (cue, _, _) => messages.Add(cue);

            AdvanceSeconds(session, 5);

            Assert.IsTrue(session.IsComplete);
            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Draw, session.Winner);
            Assert.IsFalse(
                messages.Any(message =>
                    message
                        is "WithdrawalComplete"
                            or "EnemyFleetWithdrawing"
                            or "EnemyFleetDestroyed"
                            or "FleetDestroyed"
                )
            );
        }

        [TestCase(1, "carrier")]
        [TestCase(0, "station")]
        public void Advance_RecoveryStationRegisteredFirst_UsesOrdinaryCapacityBeforeStationFallback(
            int carrierCapacity,
            string expectedCarrier
        )
        {
            TacticalCombatSession session = CreateLiveRecoverySession(carrierCapacity);
            CombatUnit fighter = session.GetUnit("fighter");
            TacticalCombatGroup group = session.GetGroup(fighter);
            session.SetOrder(group, TacticalCombatOrder.Recover);

            AdvanceSeconds(session, 12);

            Assert.AreEqual(expectedCarrier, fighter.CarrierID);
            Assert.AreEqual(TacticalCombatOrder.Recover, group.ActiveOrder);
        }

        [Test]
        public void Advance_RecoveryAssignedToOffsetBay_LandsAtItsEntrance()
        {
            TacticalCombatSession session = CreateLiveRecoverySession();
            CombatUnit carrier = session.GetUnit("carrier");
            CombatUnit fighter = session.GetUnit("fighter");
            ((CapitalShip)carrier.Unit)
                .Components.Items.OfType<StarfighterBay>()
                .Single()
                .Position = new Vector3(12, -carrier.HalfHeight, 5);
            session.SetOrder(session.GetGroup(fighter), TacticalCombatOrder.Recover);

            AdvanceSeconds(session, 60);

            Assert.AreEqual(CombatUnitStatus.Recovered, fighter.Status);
            Assert.AreEqual(carrier.InstanceID, fighter.CarrierID);
            Assert.That(Vector3.Distance(fighter.Position, carrier.Position), Is.GreaterThan(8));
        }

        [Test]
        public void Advance_RecoveryLinkedStation_RetainsOriginalCarrierPreference()
        {
            TacticalCombatSession session = CreateLiveRecoverySession(preferredStation: true);
            CombatUnit fighter = session.GetUnit("fighter");
            session.SetOrder(session.GetGroup(fighter), TacticalCombatOrder.Recover);

            AdvanceSeconds(session, 60);

            Assert.AreEqual("station", fighter.CarrierID);
            Assert.AreEqual(CombatUnitStatus.Recovered, fighter.Status);
        }

        [Test]
        public void Advance_RecoveryFactionZero_DoesNotUseStationFallback()
        {
            TacticalCombatSession session = CreateLiveRecoverySession(0, fighterFaction: 0);
            CombatUnit fighter = session.GetUnit("fighter");
            TacticalCombatGroup group = session.GetGroup(fighter);
            session.SetOrder(group, TacticalCombatOrder.Recover);

            AdvanceSeconds(session, 12);

            Assert.IsNull(fighter.CarrierID);
            Assert.AreEqual(TacticalCombatOrder.None, group.ActiveOrder);
        }

        [Test]
        public void Advance_RecoveryUnavailableStation_DoesNotReserveFallbackBerth()
        {
            TacticalCombatSession session = CreateLiveRecoverySession(0);
            CombatUnit fighter = session.GetUnit("fighter");
            session.BattleStation.Unit.Destroy();
            TacticalCombatGroup group = session.GetGroup(fighter);
            session.SetOrder(group, TacticalCombatOrder.Recover);

            AdvanceSeconds(session, 12);

            Assert.IsNull(fighter.CarrierID);
            Assert.AreEqual(TacticalCombatOrder.None, group.ActiveOrder);
        }

        [Test]
        public void Advance_TerminalAssignmentStationRegisteredFirst_PrefersOrdinaryCarrier()
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession();

            AdvanceSeconds(session, 10);

            Assert.IsTrue(session.IsComplete);
            Assert.AreEqual("carrier", session.GetUnit("fighter").CarrierID);
        }

        [Test]
        public void Advance_TerminalAssignmentUnsortedCarriers_ReleasesTheMovedFightersBerth()
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession(secondCarrier: true);

            AdvanceSeconds(session, 10);

            Assert.AreEqual("second-carrier", session.GetUnit("fighter").CarrierID);
            Assert.AreEqual("carrier", session.GetUnit("free-fighter").CarrierID);
        }

        [Test]
        public void Advance_TerminalAssignmentNoCapitalCapacity_FallsBackToStation()
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession(carrierCapacity: 0);

            AdvanceSeconds(session, 10);

            Assert.AreEqual("station", session.GetUnit("fighter").CarrierID);
        }

        [Test]
        public void Advance_TerminalAssignmentFactionZero_DoesNotUseStationFallback()
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession(
                carrierCapacity: 0,
                fighterFaction: 0
            );

            AdvanceSeconds(session, 10);

            Assert.IsNull(session.GetUnit("fighter").CarrierID);
        }

        [Test]
        public void Advance_TerminalAssignmentUnavailableStation_DoesNotUseStationFallback()
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession(carrierCapacity: 0);
            session.BattleStation.Unit.Destroy();

            AdvanceSeconds(session, 10);

            Assert.IsNull(session.GetUnit("fighter").CarrierID);
        }

        [Test]
        public void Advance_TerminalAssignmentDepartedStation_RetainsStationFallback()
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession(carrierCapacity: 0);
            Assert.IsTrue(session.BattleStation.TryWithdraw());
            session.BattleStation.Unit.Destroy();

            AdvanceSeconds(session, 10);

            Assert.AreEqual("station", session.GetUnit("fighter").CarrierID);
        }

        [TestCase(CombatUnitStatus.Docked, true)]
        [TestCase(CombatUnitStatus.UnderConstruction, false)]
        [TestCase(CombatUnitStatus.Active, true)]
        [TestCase(CombatUnitStatus.Recovered, true)]
        [TestCase(CombatUnitStatus.PreparingHyperspace, true)]
        [TestCase(CombatUnitStatus.EnteringHyperspace, false)]
        [TestCase(CombatUnitStatus.AwaitingWithdrawal, false)]
        [TestCase(CombatUnitStatus.Withdrawn, true)]
        [TestCase(CombatUnitStatus.Destroyed, false)]
        [TestCase(CombatUnitStatus.AttackingBattleStation, false)]
        public void Advance_TerminalAssignmentFighterParticipation_UsesRetainedState(
            CombatUnitStatus status,
            bool attached
        )
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession();
            session.GetUnit("fighter").Status = status;

            AdvanceSeconds(session, 10);

            Assert.AreEqual(attached ? "carrier" : null, session.GetUnit("fighter").CarrierID);
        }

        [TestCase("fighter")]
        [TestCase("carrier")]
        public void Advance_TerminalAssignmentZeroHull_DoesNotReplaceParticipationGate(string id)
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession();
            session.GetUnit(id).Destroy();

            AdvanceSeconds(session, 10);

            Assert.AreEqual("carrier", session.GetUnit("fighter").CarrierID);
        }

        [Test]
        public void CaptureResult_RetainedZeroHullFighter_ExportsFinalCarrier()
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession();
            CombatUnit fighter = session.GetUnit("fighter");
            fighter.Destroy();
            AdvanceSeconds(session, 10);

            var result = session.CaptureResult();

            Assert.AreEqual(
                session.GetUnit("carrier").InstanceID,
                result
                    .FighterRecovery.Single(recovery =>
                        recovery.Fighter.InstanceID == fighter.InstanceID
                    )
                    .Carrier?.InstanceID
            );
        }

        [Test]
        public void CaptureResult_DestroyedFighter_ExportsNoCarrier()
        {
            TacticalCombatSession session = CreateSurvivorAssignmentSession();
            AdvanceSeconds(session, 10);
            CombatUnit fighter = session.GetUnit("fighter");
            fighter.Status = CombatUnitStatus.Destroyed;

            var result = session.CaptureResult();

            Assert.IsNull(
                result
                    .FighterRecovery.Single(recovery =>
                        recovery.Fighter.InstanceID == fighter.InstanceID
                    )
                    .Carrier?.InstanceID
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CaptureResult_RetainedZeroHullDeparture_ExportsDeparture(bool fighter)
        {
            CombatUnit departed = fighter
                ? TacticalCombatDeployment.CreateUnit(
                    new Starfighter
                    {
                        InstanceID = "departed",
                        MaxSquadronSize = 12,
                        CurrentSquadronSize = 12,
                        Hyperdrive = 1,
                    },
                    CombatSide.Attacker,
                    1
                )
                : TacticalCombatDeployment.CreateUnit(
                    CreateShip("departed", 100, 0),
                    CombatSide.Attacker,
                    1
                );
            CombatUnit enemy = TacticalCombatDeployment.CreateUnit(
                CreateShip("enemy", 100, 0),
                CombatSide.Defender,
                1000001
            );
            TacticalCombatSession session = CreateEncounter(
                departed,
                enemy,
                null,
                CombatSide.Attacker
            );
            departed.Status = CombatUnitStatus.EnteringHyperspace;
            departed.HyperspaceMilliseconds = 3999;
            AdvanceSeconds(session, 20);
            Assert.IsTrue(session.IsComplete);
            Assert.IsTrue(session.HasDeparted(departed));
            departed.RestorePools(0, 0);

            var result = session.CaptureResult();

            Assert.IsTrue(
                result.WithdrawnUnits.Any(unit => unit.InstanceID == departed.InstanceID)
            );
        }

        [TestCase(CombatUnitStatus.Active, false)]
        [TestCase(CombatUnitStatus.PreparingHyperspace, false)]
        [TestCase(CombatUnitStatus.EnteringHyperspace, false)]
        [TestCase(CombatUnitStatus.AwaitingWithdrawal, false)]
        [TestCase(CombatUnitStatus.Withdrawn, true)]
        [TestCase(CombatUnitStatus.Destroyed, true)]
        public void CanWithdraw_OpposingGravityWellParticipation_UsesRetainedCapitalChain(
            CombatUnitStatus status,
            bool expected
        )
        {
            CapitalShip interdictor = CreateShip("b", 100, 0);
            interdictor.HasGravityWell = true;
            TacticalCombatSession session = CreateSession(CreateShip("a", 100, 0), interdictor);
            session.GetUnit("b").Status = status;

            Assert.AreEqual(expected, session.CanWithdraw(CombatSide.Attacker));
        }

        [Test]
        public void CanWithdraw_ZeroHullOpposingGravityWell_RetainsCapitalChainBlock()
        {
            CapitalShip interdictor = CreateShip("b", 100, 0);
            interdictor.HasGravityWell = true;
            TacticalCombatSession session = CreateSession(CreateShip("a", 100, 0), interdictor);
            session.GetUnit("b").Destroy();

            Assert.IsFalse(session.CanWithdraw(CombatSide.Attacker));
        }

        [Test]
        public void CanWithdraw_UnorderedMovementDelay_PreservesAvailableMovementBudget()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );
            session.GetUnit("a").ApplyDisruption(0, float.NaN);

            Assert.IsTrue(session.CanWithdraw(CombatSide.Attacker));
        }

        [Test]
        public void CanWithdraw_IncompleteZeroHullStation_AllowsEmpireDeparture()
        {
            CapitalShip station = CreateShip("station", 100, 0);
            station.CanDestroyPlanets = true;
            station.CurrentHullStrength = 0;
            station.ManufacturingStatus = ManufacturingStatus.Building;
            TacticalCombatSession session = CreateSession(CreateShip("a", 100, 0), station);

            Assert.IsTrue(session.CanWithdraw(CombatSide.Defender));
        }

        [TestCase(CombatSide.Attacker, "PreparingHyperspaceJump")]
        [TestCase(CombatSide.Defender, "PreparingHyperspaceJump")]
        public void BeginWithdrawal_PlayerSide_QueuesSelectedFactionWithdrawalCue(
            CombatSide side,
            string messageID
        )
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0),
                NotificationBank("PreparingHyperspaceJump"),
                side
            );
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            Assert.IsTrue(session.BeginWithdrawal(side));
            CollectionAssert.AreEqual(new[] { messageID }, output);
            Assert.AreEqual(CombatWithdrawalPhase.Waiting, session.GetSide(side).WithdrawalPhase);
        }

        [Test]
        public void BeginWithdrawal_OpposingSide_DoesNotQueuePlayerWithdrawalCue()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0),
                NotificationBank("PreparingHyperspaceJump")
            );
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            Assert.IsTrue(session.BeginWithdrawal(CombatSide.Defender));
            Assert.IsEmpty(output);
        }

        [Test]
        public void Advance_DestroyedTractorContributor_RetainsLinkUntilQueuedUnlock()
        {
            CapitalShip source = CreateShip("a", 100, 1, tractorBeam: true);
            source.MaxShieldStrength = 10000;
            TacticalCombatSession session = CreateSession(source, CreateShip("b", 1000, 1000));
            string targetAtDestruction = null;
            session.UnitDestroyed += unit =>
            {
                if (unit.InstanceID == "a")
                    targetAtDestruction = unit.TractorTargetID;
            };

            AdvanceSeconds(session, 120);

            Assert.AreEqual("b", targetAtDestruction);
        }

        [Test]
        public void PreparePlayerWithdrawal_UnreadyCapital_QueuesWarningWithoutStartingDeparture()
        {
            TacticalCombatSession session = CreateMembershipSession(
                NotificationBank("ShipsUnableToEnterHyperspace")
            );
            TacticalCombatDamage.ApplyComponentEvent(
                session.GetUnit("first"),
                TacticalShipSystem.Hyperdrive,
                false
            );
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            Assert.IsTrue(session.PreparePlayerWithdrawal());
            CollectionAssert.AreEqual(new[] { "ShipsUnableToEnterHyperspace" }, output);
            Assert.IsFalse(session.GetSide(session.PlayerSide).IsWithdrawing);
        }

        [Test]
        public void PreparePlayerWithdrawal_UnreadyFighter_DoesNotQueueCapitalWarning()
        {
            TacticalCombatSession session = CreateMembershipSession(
                NotificationBank("ShipsUnableToEnterHyperspace")
            );
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            Assert.IsTrue(session.PreparePlayerWithdrawal());
            Assert.IsEmpty(output);
        }

        [Test]
        public void PreparePlayerWithdrawal_GravityBlocked_ReturnsFalseWithoutWarning()
        {
            CapitalShip interdictor = CreateShip("b", 100, 0);
            interdictor.HasGravityWell = true;
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                interdictor,
                NotificationBank("ShipsUnableToEnterHyperspace")
            );
            List<string> output = new();
            session.Audio.Playback = (clip, _) =>
            {
                output.Add(clip);
                return null;
            };

            Assert.IsFalse(session.PreparePlayerWithdrawal());
            Assert.IsEmpty(output);
        }

        [Test]
        public void ConfirmPlayerWithdrawal_EligiblePlayer_QueuesDepartureUntilInputDrains()
        {
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 100, 0),
                CreateShip("b", 100, 0)
            );

            Assert.IsTrue(session.ConfirmPlayerWithdrawal());
            Assert.IsFalse(session.GetSide(session.PlayerSide).IsWithdrawing);
            session.Selection.ProcessPendingCommands();
            Assert.IsTrue(session.GetSide(session.PlayerSide).IsWithdrawing);
        }

        [Test]
        public void ConfirmPlayerWithdrawal_GravityBecomesBlocking_RejectsConfirmation()
        {
            CapitalShip interdictor = CreateShip("b", 100, 0);
            interdictor.HasGravityWell = true;
            TacticalCombatSession session = CreateSession(CreateShip("a", 100, 0), interdictor);
            session.GetUnit("b").Status = CombatUnitStatus.Withdrawn;
            Assert.IsTrue(session.PreparePlayerWithdrawal());
            session.GetUnit("b").Status = CombatUnitStatus.Active;

            Assert.IsFalse(session.ConfirmPlayerWithdrawal());
            session.Selection.ProcessPendingCommands();
            Assert.IsFalse(session.GetSide(session.PlayerSide).IsWithdrawing);
        }

        [Test]
        public void ConfirmPlayerWithdrawal_GravityBlocksBeforeDispatch_RejectsQueuedDeparture()
        {
            CapitalShip interdictor = CreateShip("b", 100, 0);
            interdictor.HasGravityWell = true;
            TacticalCombatSession session = CreateSession(CreateShip("a", 100, 0), interdictor);
            session.GetUnit("b").Status = CombatUnitStatus.Withdrawn;
            Assert.IsTrue(session.ConfirmPlayerWithdrawal());
            session.GetUnit("b").Status = CombatUnitStatus.Active;

            session.Selection.ProcessPendingCommands();

            Assert.IsFalse(session.GetSide(session.PlayerSide).IsWithdrawing);
        }

        [Test]
        public void BeginWithdrawal_GroupedCapitals_RequestsSeparateDepartureGroups()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit first = session.GetUnit("first");
            CombatUnit second = session.GetUnit("second");
            TacticalCombatGroup previous = session.CreateGroup(new[] { first, second });
            AdvanceSeconds(session, 5);

            Assert.IsTrue(session.BeginWithdrawal(CombatSide.Attacker));

            TacticalCombatGroup firstDeparture = session.GetRequestedGroup(first);
            TacticalCombatGroup secondDeparture = session.GetRequestedGroup(second);
            Assert.AreNotSame(firstDeparture, secondDeparture);
            CollectionAssert.AreEqual(new[] { first }, firstDeparture.RequestedMembers);
            CollectionAssert.AreEqual(new[] { second }, secondDeparture.RequestedMembers);
            Assert.AreSame(previous, session.GetGroup(first));
            Assert.AreSame(previous, session.GetGroup(second));
        }

        [Test]
        public void BeginWithdrawal_PlayerCapitalCategory_ClearsRequestedCategoryOwnership()
        {
            TacticalCombatSession session = CreateMembershipSession();
            Assert.IsNotNull(session.GetObjectGroup(session.PlayerSide, 0));

            Assert.IsTrue(session.BeginWithdrawal(session.PlayerSide));

            Assert.IsNull(session.GetObjectGroup(session.PlayerSide, 0));
        }

        [Test]
        public void BeginWithdrawal_ReadyFighterGroup_ClearsPlayerFighterCategory()
        {
            TacticalCombatSession session = CreateMembershipSession(
                fighterHyperdrive: true,
                fighterCategory: 0
            );
            Assert.IsNotNull(session.GetFighterGroup(session.PlayerSide, 0));

            Assert.IsTrue(session.BeginWithdrawal(session.PlayerSide));

            Assert.IsNull(session.GetFighterGroup(session.PlayerSide, 0));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BeginWithdrawal_MixedFighterHyperdriveReadiness_HealthySquadronEscapes(
            bool strandedLeads
        )
        {
            Starfighter healthyType = new()
            {
                InstanceID = "healthy",
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 80,
                SublightSpeed = 80,
            };
            Starfighter strandedType = (Starfighter)healthyType.CreateCopy();
            strandedType.InstanceID = "stranded";
            Hyperdrive drive = strandedType.Components.Items.OfType<Hyperdrive>().Single();
            drive.DisableBehavior = ComponentDisableBehavior.UntilRepaired;
            drive.CurrentHealth = 0;
            CombatUnit healthy = TacticalCombatDeployment.CreateUnit(
                healthyType,
                CombatSide.Attacker,
                1
            );
            CombatUnit stranded = TacticalCombatDeployment.CreateUnit(
                strandedType,
                CombatSide.Attacker,
                2
            );
            CombatUnit enemy = TacticalCombatDeployment.CreateUnit(
                CreateShip("enemy", 100, 0),
                CombatSide.Defender,
                1000001
            );
            CombatUnit[] members = strandedLeads
                ? new[] { stranded, healthy }
                : new[] { healthy, stranded };
            TacticalCombatSession session = new(
                new[] { healthy, stranded, enemy },
                new[]
                {
                    new TacticalCombatGroup(10, members, Vector3.UnitZ),
                    new TacticalCombatGroup(1000010, new[] { enemy }, -Vector3.UnitZ),
                },
                CreateSide(CombatSide.Attacker, 0, Vector3.UnitZ, hasWithdrawalDestination: true),
                CreateSide(CombatSide.Defender, 1, -Vector3.UnitZ, hasWithdrawalDestination: true),
                CombatSide.Attacker,
                100,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach
            );

            Assert.That(session.BeginWithdrawal(CombatSide.Attacker), Is.True);
            AdvanceSeconds(session, 120);

            Assert.That(healthy.Status, Is.EqualTo(CombatUnitStatus.Withdrawn));
        }

        [TestCase(ComponentDisableBehavior.BattleOnly)]
        [TestCase(ComponentDisableBehavior.UntilRepaired)]
        public void Advance_HyperdriveLostAfterFighterBeginsWithdrawal_RecoversOnMobileCarrier(
            ComponentDisableBehavior policy
        )
        {
            Starfighter type = new()
            {
                InstanceID = "fighter",
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 80,
                SublightSpeed = 80,
            };
            type.Components.Items.OfType<Hyperdrive>().Single().DisableBehavior = policy;
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(type, CombatSide.Attacker, 1);
            CapitalShip strandedType = CreateShip("stranded", 100, 0);
            strandedType.Components.Items.OfType<Hyperdrive>().Single().CurrentHealth = 0;
            strandedType.StarfighterCapacity = 1;
            CombatUnit stranded = TacticalCombatDeployment.CreateUnit(
                strandedType,
                CombatSide.Attacker,
                0
            );
            CapitalShip carrierType = CreateShip("carrier", 100, 0);
            carrierType.StarfighterCapacity = 1;
            CombatUnit carrier = TacticalCombatDeployment.CreateUnit(
                carrierType,
                CombatSide.Attacker,
                2
            );
            CombatUnit enemy = TacticalCombatDeployment.CreateUnit(
                CreateShip("enemy", 100, 0),
                CombatSide.Defender,
                1000001
            );
            TacticalCombatSession session = new(
                new[] { fighter, stranded, carrier, enemy },
                new[]
                {
                    new TacticalCombatGroup(10, new[] { fighter }, Vector3.UnitZ),
                    new TacticalCombatGroup(11, new[] { carrier }, Vector3.UnitZ),
                    new TacticalCombatGroup(12, new[] { stranded }, Vector3.UnitZ),
                    new TacticalCombatGroup(1000010, new[] { enemy }, -Vector3.UnitZ),
                },
                CreateSide(CombatSide.Attacker, 0, Vector3.UnitZ, hasWithdrawalDestination: true),
                CreateSide(CombatSide.Defender, 1, -Vector3.UnitZ, hasWithdrawalDestination: true),
                CombatSide.Attacker,
                100,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach
            );
            Assert.That(session.BeginWithdrawal(CombatSide.Attacker), Is.True);
            AdvanceSeconds(session, 4);
            fighter.CarrierID = stranded.InstanceID;

            fighter.RestorePools(fighter.Hull, 0);
            List<TacticalShipSystem> changed = new();
            List<string> recoveryHosts = new();
            session.FighterRecovered += unit => recoveryHosts.Add(unit.CarrierID);
            session.SystemChanged += (unit, change) =>
            {
                if (ReferenceEquals(unit, fighter))
                    changed.Add(change.System);
            };
            session.Damage.ApplyHit(
                fighter,
                HardpointWeaponType.LaserCannon,
                1,
                1,
                1,
                new FixedRandom(100),
                enemy.InstanceID
            );
            for (int second = 0; second < 25 && recoveryHosts.Count == 0; second++)
            {
                fighter.Position = carrier.Position - new Vector3(0, carrier.HalfHeight, 0);
                AdvanceSeconds(session, 1);
            }

            Assert.That(changed, Does.Contain(TacticalShipSystem.Hyperdrive));
            Assert.That(fighter.HasHyperdrive, Is.False);
            Assert.That(recoveryHosts, Is.EqualTo(new[] { carrier.InstanceID }));
        }

        [Test]
        public void BeginWithdrawal_PendingCapitalRegrouping_PreservesLatestDepartureOwnerAtDispatch()
        {
            TacticalCombatSession session = CreateMembershipSession();
            CombatUnit unit = session.GetUnit("first");
            session.CreateGroup(new[] { unit });
            Assert.IsTrue(session.BeginWithdrawal(session.PlayerSide));
            TacticalCombatGroup departure = session.GetRequestedGroup(unit);

            AdvanceSeconds(session, 5);

            Assert.AreSame(departure, session.GetGroup(unit));
            CollectionAssert.AreEqual(new[] { unit }, departure.Members);
            Assert.AreEqual(TacticalCombatOrder.Withdraw, departure.ActiveOrder);
        }

        [TestCase(true, false, TacticalCombatOrder.Withdraw)]
        [TestCase(true, true, TacticalCombatOrder.Withdraw)]
        [TestCase(false, false, TacticalCombatOrder.Withdraw)]
        [TestCase(false, true, TacticalCombatOrder.Recover)]
        public void SetOrder_ProtectedRequestedOrder_UsesLiveFactionControlPolicy(
            bool playerOwnsGroup,
            bool automated,
            TacticalCombatOrder expected
        )
        {
            TacticalCombatSession session = CreateMembershipSession(
                player: playerOwnsGroup ? CombatSide.Attacker : CombatSide.Defender
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("fighter"));
            session.SetOrder(group, TacticalCombatOrder.Recover);
            session.SetAutomated(CombatSide.Attacker, automated);

            session.SetOrder(group, TacticalCombatOrder.Withdraw);

            Assert.AreEqual(expected, group.Order);
        }

        [Test]
        public void SetOrder_ProtectedAppliedOrder_RejectsAutomatedOpponentNonzeroChange()
        {
            TacticalCombatSession session = CreateMembershipSession(player: CombatSide.Defender);
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("fighter"));
            session.SetOrder(group, TacticalCombatOrder.Recover);
            for (
                int frame = 0;
                frame < 100 && group.ActiveOrder != TacticalCombatOrder.Recover;
                frame++
            )
                session.Advance(50);
            Assert.AreEqual(TacticalCombatOrder.Recover, group.ActiveOrder);
            session.SetOrder(group, TacticalCombatOrder.None);
            session.SetAutomated(CombatSide.Attacker, true);

            session.SetOrder(group, TacticalCombatOrder.Withdraw);

            Assert.AreEqual(TacticalCombatOrder.None, group.Order);
        }

        [Test]
        public void SetOrder_ProtectedAutomatedOpponent_AllowsClearOrder()
        {
            TacticalCombatSession session = CreateMembershipSession(player: CombatSide.Defender);
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("fighter"));
            session.SetOrder(group, TacticalCombatOrder.Recover);
            session.SetAutomated(CombatSide.Attacker, true);

            session.SetOrder(group, TacticalCombatOrder.None);

            Assert.AreEqual(TacticalCombatOrder.None, group.Order);
        }

        [Test]
        public void ActiveAttackRun_CancelledAutomatedOpponent_UsesSharedOrderRequestGate()
        {
            TacticalCombatSession session = CreateAttackSession(player: CombatSide.Defender);
            session.SetAutomated(CombatSide.Attacker, true);

            session.ActiveAttackRun.ApplyState(TacticalCombatAttackRunState.Cancelled);

            Assert.AreEqual(
                TacticalCombatOrder.AttackBattleStation,
                session.ActiveAttackRun.Group.Order
            );
        }

        [Test]
        public void BeginWithdrawal_RecoveringAutomatedOpponent_RetainsProtectedFighterOrder()
        {
            TacticalCombatSession session = CreateMembershipSession(
                fighterHyperdrive: true,
                player: CombatSide.Defender
            );
            TacticalCombatGroup group = session.GetGroup(session.GetUnit("fighter"));
            session.SetOrder(group, TacticalCombatOrder.Recover);
            session.SetAutomated(CombatSide.Attacker, true);

            Assert.IsTrue(session.BeginWithdrawal(CombatSide.Attacker));

            Assert.AreEqual(TacticalCombatOrder.Recover, group.Order);
        }

        [Test]
        public void Advance_StationWithdrawalCrossing_ClosesStationControlsBeforeChargeCue()
        {
            CapitalShip station = CreateShip("station", 1000, 0);
            station.CanDestroyPlanets = true;
            TacticalCombatSession session = CreateSession(
                CreateShip("a", 1000, 0),
                station,
                NotificationBank("DeathStarSuperlaserReady"),
                CombatSide.Defender
            );
            TacticalCombatSide side = session.GetSide(CombatSide.Defender);
            Assert.IsTrue(session.BeginWithdrawal(side.Side));
            for (int frame = 0; frame < 4000 && side.WithdrawalMilliseconds > 1000; frame++)
                session.Advance(50);
            Assert.AreEqual(1000, side.WithdrawalMilliseconds);
            session.BattleStation.Fire();
            session.BattleStation.Advance(299000);
            List<string> effects = new();
            session.Selection.StationControlsClosed += () => effects.Add("close");
            session.Audio.Playback = (_, _) =>
            {
                effects.Add("charge");
                return null;
            };

            for (
                int frame = 0;
                frame < 100 && side.WithdrawalPhase == CombatWithdrawalPhase.Waiting;
                frame++
            )
                session.Advance(50);

            CollectionAssert.AreEqual(new[] { "close", "charge" }, effects);
        }

        /// <summary>
        /// Builds a fixture theme with the requested notification cues.
        /// </summary>
        /// <param name="names">The cue names to make available.</param>
        /// <returns>The faction themes used by the test.</returns>
        private static FactionThemes NotificationBank(params string[] names)
        {
            SpaceCombatTheme theme = new();
            foreach (string name in names)
            {
                TacticalCombatCue cue = new()
                {
                    Name = name,
                    Variants = new() { name },
                };
                if (Enum.TryParse(name, out TacticalCombatSound _))
                    theme.SoundEffects.Add(cue);
                else
                    theme.VoiceSet.Add(cue);
            }
            return TacticalTestData.CreateAudioTheme(theme, factionID: null);
        }

        /// <summary>
        /// Captures one designated weapon lane with a passive capital target.
        /// </summary>
        /// <param name="weapon">The queued discharge category to observe.</param>
        /// <returns>The targeted encounter with no automated orders.</returns>
        private static TacticalCombatSession CreateDischargeSession(HardpointWeaponType weapon)
        {
            if (weapon == HardpointWeaponType.TorpedoLauncher)
            {
                CombatUnit source = TacticalCombatDeployment.CreateUnit(
                    new Starfighter
                    {
                        InstanceID = "a",
                        MaxSquadronSize = 12,
                        CurrentSquadronSize = 12,
                        Hyperdrive = 1,
                        LaserCannon = 5,
                        LaserRange = 100,
                        Torpedoes = 3,
                        TorpedoRange = 100,
                        SublightSpeed = 4,
                        Agility = 1,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    CombatSide.Attacker,
                    0
                );
                source.Position = new Vector3(0, 0, -40);
                CombatUnit target = TacticalCombatDeployment.CreateUnit(
                    CreateShip("b", 1000, 0),
                    CombatSide.Defender,
                    1000000
                );
                target.Position = new Vector3(0, 0, 40);
                target.Heading = -Vector3.UnitZ;
                target.DesiredHeading = -Vector3.UnitZ;
                return CreateEncounter(source, target, null, CombatSide.Attacker);
            }
            CapitalShip ship = CreateShip("a", 1000, 0);
            ship.WeaponRecharge = 10;
            HardpointWeaponType lane = weapon switch
            {
                HardpointWeaponType.LaserCannon => HardpointWeaponType.LaserCannon,
                HardpointWeaponType.IonCannon => HardpointWeaponType.IonCannon,
                _ => HardpointWeaponType.Turbolaser,
            };
            ship.SetPrimaryWeapon(lane, new[] { 10, 10, 10, 10, 100 });
            return CreateSession(ship, CreateShip("b", 1000, 0));
        }

        /// <summary>
        /// Advances until a battery spends its captured charge while its animation command remains queued.
        /// </summary>
        /// <param name="session">The encounter with one armed firing unit.</param>
        private static void WaitForQueuedDischarge(TacticalCombatSession session)
        {
            CombatUnit unit = session.GetUnit("a");
            float[] initialCharge = new float[4];
            for (int arc = 0; arc < 4; arc++)
                initialCharge[arc] = unit.GetBatteryCharge((TacticalWeaponArc)arc);
            for (int frame = 0; frame < 1200; frame++)
            {
                session.Advance(1000f / 60);
                for (int arc = 0; arc < 4; arc++)
                    if (unit.GetBatteryCharge((TacticalWeaponArc)arc) < initialCharge[arc])
                        return;
            }
            Assert.Fail("The designated battery did not queue a discharge.");
        }

        /// <summary>
        /// Creates a live recovery encounter with a station registered before an ordinary carrier.
        /// </summary>
        /// <param name="carrierCapacity">The ordinary carrier's available berth count.</param>
        /// <param name="fighterFaction">The recovering side's authored faction index.</param>
        /// <param name="preferredStation">Whether the deployed fighter retains the station as its original carrier.</param>
        /// <returns>The unautomated encounter with both forces still present.</returns>
        private static TacticalCombatSession CreateLiveRecoverySession(
            int carrierCapacity = 1,
            int fighterFaction = 1,
            bool preferredStation = false
        )
        {
            CapitalShip stationSource = CreateShip("station", 1000, 0);
            stationSource.CanDestroyPlanets = true;
            stationSource.StarfighterCapacity = 2;
            CombatUnit station = TacticalCombatDeployment.CreateUnit(
                stationSource,
                CombatSide.Defender,
                1000000
            );
            CapitalShip carrierSource = CreateShip("carrier", 1000, 0);
            carrierSource.StarfighterCapacity = carrierCapacity;
            CombatUnit carrier = TacticalCombatDeployment.CreateUnit(
                carrierSource,
                CombatSide.Defender,
                1000001
            );
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    SublightSpeed = 9,
                    Agility = 5,
                },
                CombatSide.Defender,
                1000002
            );
            fighter.Position = new Vector3(10, 0, 0);
            fighter.CarrierID = preferredStation ? station.InstanceID : null;
            CombatUnit enemy = TacticalCombatDeployment.CreateUnit(
                CreateShip("enemy", 1000, 0),
                CombatSide.Attacker,
                1
            );
            enemy.Position = new Vector3(0, 0, 40);
            TacticalCombatSession session = new(
                new[] { enemy, station, carrier, fighter },
                new[]
                {
                    new TacticalCombatGroup(10, new[] { enemy }, Vector3.UnitZ),
                    new TacticalCombatGroup(1000010, new[] { carrier }, -Vector3.UnitZ),
                    new TacticalCombatGroup(1000011, new[] { fighter }, -Vector3.UnitZ),
                },
                CreateSide(CombatSide.Attacker, 1 - fighterFaction, Vector3.UnitZ),
                CreateSide(CombatSide.Defender, fighterFaction, -Vector3.UnitZ),
                CombatSide.Defender,
                100,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach
            );
            TacticalCombatBriefingSequence.Attach(session);
            return session;
        }

        /// <summary>
        /// Creates a terminal encounter with an early station and a retained fighter for carrier assignment.
        /// </summary>
        /// <param name="carrierCapacity">The ordinary carrier's configured berth count.</param>
        /// <param name="fighterFaction">The fighter side's explicit faction index.</param>
        /// <param name="secondCarrier">Whether to add an earlier carrier and two survivors competing for berths.</param>
        /// <returns>The unadvanced encounter with the opposing force already destroyed.</returns>
        private static TacticalCombatSession CreateSurvivorAssignmentSession(
            int carrierCapacity = 1,
            int fighterFaction = 1,
            bool secondCarrier = false
        )
        {
            CapitalShip stationSource = CreateShip("station", 100, 0);
            stationSource.CanDestroyPlanets = true;
            stationSource.StarfighterCapacity = 2;
            CombatUnit station = TacticalCombatDeployment.CreateUnit(
                stationSource,
                CombatSide.Defender,
                1000000
            );
            CapitalShip carrierSource = CreateShip("carrier", 100, 0);
            carrierSource.StarfighterCapacity = carrierCapacity;
            CombatUnit carrier = TacticalCombatDeployment.CreateUnit(
                carrierSource,
                CombatSide.Defender,
                1000002
            );
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    Hyperdrive = 1,
                },
                CombatSide.Defender,
                1000003
            );
            CombatUnit enemy = TacticalCombatDeployment.CreateUnit(
                CreateShip("enemy", 100, 0),
                CombatSide.Attacker,
                0
            );
            enemy.Status = CombatUnitStatus.Destroyed;
            List<CombatUnit> units = new() { station, carrier, fighter, enemy };
            if (secondCarrier)
            {
                fighter.Status = CombatUnitStatus.Docked;
                fighter.CarrierID = carrier.InstanceID;
                CapitalShip secondSource = CreateShip("second-carrier", 100, 0);
                secondSource.StarfighterCapacity = 1;
                units.Add(
                    TacticalCombatDeployment.CreateUnit(secondSource, CombatSide.Defender, 1000001)
                );
                units.Add(
                    TacticalCombatDeployment.CreateUnit(
                        new Starfighter
                        {
                            InstanceID = "free-fighter",
                            MaxSquadronSize = 12,
                            CurrentSquadronSize = 12,
                        },
                        CombatSide.Defender,
                        1000004
                    )
                );
            }
            TacticalCombatSession session = new(
                units,
                Array.Empty<TacticalCombatGroup>(),
                CreateSide(CombatSide.Attacker, 1 - fighterFaction, Vector3.UnitZ, true),
                CreateSide(CombatSide.Defender, fighterFaction, -Vector3.UnitZ, true),
                CombatSide.Defender,
                100,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach,
                presentationClock: () => 0
            );
            TacticalCombatBriefingSequence.Attach(session);
            return session;
        }

        /// <summary>
        /// Completes an unarmed encounter around a retained participant for final-pool export checks.
        /// </summary>
        /// <param name="fighter">Whether the retained participant is a fighter squadron.</param>
        /// <param name="station">Whether the retained capital is a battle station.</param>
        /// <returns>The completed encounter whose retained unit has identity exported.</returns>
        private static TacticalCombatSession CreateCompletedExportSession(
            bool fighter = false,
            bool station = false
        )
        {
            CombatUnit first;
            if (fighter)
                first = TacticalCombatDeployment.CreateUnit(
                    new Starfighter
                    {
                        InstanceID = "exported",
                        MaxSquadronSize = 12,
                        CurrentSquadronSize = 12,
                    },
                    CombatSide.Attacker,
                    1
                );
            else
            {
                CapitalShip ship = CreateShip("exported", 100, 0);
                ship.CanDestroyPlanets = station;
                first = TacticalCombatDeployment.CreateUnit(ship, CombatSide.Attacker, 1);
            }
            first.Status = CombatUnitStatus.Withdrawn;
            CombatUnit second = TacticalCombatDeployment.CreateUnit(
                CreateShip("enemy", 100, 0),
                CombatSide.Defender,
                1000001
            );
            second.Status = CombatUnitStatus.Destroyed;
            TacticalCombatSession session = CreateEncounter(
                first,
                second,
                null,
                CombatSide.Attacker
            );
            AdvanceSeconds(session, 10);
            Assert.IsTrue(session.IsComplete);
            return session;
        }

        /// <summary>
        /// Creates a completed armed or unarmed mobile capital ship.
        /// </summary>
        /// <param name="id">The campaign instance identifier.</param>
        /// <param name="hull">The initial hull strength.</param>
        /// <param name="strength">The forward turbolaser strength.</param>
        /// <param name="tractorBeam">Whether to install a tractor beam.</param>
        /// <returns>The campaign ship.</returns>
        private static CapitalShip CreateShip(
            string id,
            int hull,
            int strength,
            bool tractorBeam = false
        )
        {
            CapitalShip ship = tractorBeam
                ? SerializationHelper.Deserialize<CapitalShip>(
                    "<CapitalShip><Components><TractorBeam><Power>10</Power><Range>1000</Range></TractorBeam></Components></CapitalShip>"
                )
                : new CapitalShip();
            ship.InstanceID = id;
            ship.MaxHullStrength = hull;
            ship.CurrentHullStrength = hull;
            ship.ManufacturingStatus = ManufacturingStatus.Complete;
            ship.Hyperdrive = 1;
            ship.SublightSpeed = 4;
            ship.Maneuverability = 1;
            ship.WeaponRecharge = strength;
            ship.SetPrimaryWeapon(
                HardpointWeaponType.Turbolaser,
                new[] { strength, strength, strength, strength, 100 }
            );
            return ship;
        }

        /// <summary>
        /// Creates two opposing groups that target each other without tactical automation.
        /// </summary>
        /// <param name="attacker">The attacking campaign ship.</param>
        /// <param name="defender">The defending campaign ship.</param>
        /// <param name="definition">The optional authored notification bank.</param>
        /// <param name="player">The player-controlled side.</param>
        /// <param name="personnelHostInstanceIDs">The captured host identity for each available embarked officer.</param>
        /// <returns>The isolated tactical encounter.</returns>
        private static TacticalCombatSession CreateSession(
            CapitalShip attacker,
            CapitalShip defender,
            FactionThemes definition = null,
            CombatSide player = CombatSide.Attacker,
            IReadOnlyList<string> personnelHostInstanceIDs = null
        )
        {
            CombatUnit first = TacticalCombatDeployment.CreateUnit(
                attacker,
                CombatSide.Attacker,
                0
            );
            first.Position = new Vector3(0, 0, -40);
            CombatUnit second = TacticalCombatDeployment.CreateUnit(
                defender,
                CombatSide.Defender,
                1000000
            );
            second.Position = new Vector3(0, 0, 40);
            second.Heading = -Vector3.UnitZ;
            second.DesiredHeading = -Vector3.UnitZ;
            return CreateEncounter(first, second, definition, player, personnelHostInstanceIDs);
        }

        /// <summary>
        /// Creates two opposing groups around captured units and a controlled replay clock.
        /// </summary>
        /// <param name="first">The attacking captured unit.</param>
        /// <param name="second">The defending captured unit.</param>
        /// <param name="definition">The optional authored notification bank.</param>
        /// <param name="player">The player-controlled side.</param>
        /// <param name="personnelHostInstanceIDs">The captured host identity for each available embarked officer.</param>
        /// <returns>The isolated tactical encounter.</returns>
        private static TacticalCombatSession CreateEncounter(
            CombatUnit first,
            CombatUnit second,
            FactionThemes definition,
            CombatSide player,
            IReadOnlyList<string> personnelHostInstanceIDs = null
        )
        {
            TacticalCombatGroup firstGroup = new(1, new[] { first }, Vector3.UnitZ);
            TacticalCombatGroup secondGroup = new(2, new[] { second }, -Vector3.UnitZ);
            firstGroup.SetTarget(second);
            secondGroup.SetTarget(first);
            TacticalCombatSession session = new(
                new[] { first, second },
                new[] { firstGroup, secondGroup },
                new TacticalCombatSide(
                    CombatSide.Attacker,
                    0,
                    Vector3.UnitZ,
                    true,
                    0,
                    0,
                    null,
                    null,
                    0,
                    0,
                    false
                ),
                new TacticalCombatSide(
                    CombatSide.Defender,
                    1,
                    -Vector3.UnitZ,
                    true,
                    0,
                    0,
                    null,
                    null,
                    0,
                    0,
                    false
                ),
                player,
                100,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach,
                definition,
                presentationClock: () => 0,
                personnelHostInstanceIDs: personnelHostInstanceIDs
            );
            TacticalCombatBriefingSequence.Attach(session);
            return session;
        }

        /// <summary>
        /// Creates ordered friendly capital and fighter members with an unarmed opposing group.
        /// </summary>
        /// <param name="definition">The optional shared notification bank.</param>
        /// <param name="fighterHyperdrive">Whether the deployed fighter can leave independently.</param>
        /// <param name="fighterCategory">The deployed fighter's initial retained category.</param>
        /// <param name="player">The faction side controlled by the player.</param>
        /// <param name="definition">Optional command notification definitions.</param>
        /// <param name="fighterCategory">The attacking group's retained category.</param>
        /// <param name="enterAttackSequence">Whether to enter the two-minute sequence before returning.</param>
        /// <returns>The encounter used to observe membership command transitions.</returns>
        private static TacticalCombatSession CreateMembershipSession(
            FactionThemes definition = null,
            bool fighterHyperdrive = false,
            int fighterCategory = 4,
            CombatSide player = CombatSide.Attacker
        )
        {
            CombatUnit first = TacticalCombatDeployment.CreateUnit(
                CreateShip("first", 100, 0),
                CombatSide.Attacker,
                8
            );
            CombatUnit second = TacticalCombatDeployment.CreateUnit(
                CreateShip("second", 100, 0),
                CombatSide.Attacker,
                2
            );
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    Hyperdrive = fighterHyperdrive ? 1 : 0,
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                },
                CombatSide.Attacker,
                5
            );
            CombatUnit enemy = TacticalCombatDeployment.CreateUnit(
                CreateShip("enemy", 100, 0),
                CombatSide.Defender,
                1000001
            );
            TacticalCombatSession session = new(
                new[] { first, second, fighter, enemy },
                new[]
                {
                    new TacticalCombatGroup(10, new[] { first }, Vector3.UnitZ),
                    new TacticalCombatGroup(11, new[] { second }, Vector3.UnitZ),
                    new TacticalCombatGroup(12, new[] { fighter }, Vector3.UnitZ)
                    {
                        FighterCategory = fighterCategory,
                    },
                    new TacticalCombatGroup(1000010, new[] { enemy }, -Vector3.UnitZ),
                },
                CreateSide(CombatSide.Attacker, 0, Vector3.UnitZ, hasWithdrawalDestination: true),
                CreateSide(CombatSide.Defender, 1, -Vector3.UnitZ, hasWithdrawalDestination: true),
                player,
                100,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach,
                definition
            );
            TacticalCombatBriefingSequence.Attach(session);
            return session;
        }

        /// <summary>
        /// Advances at sixty presentation frames per second for a bounded battle duration.
        /// </summary>
        /// <param name="session">The encounter to advance.</param>
        /// <param name="seconds">The elapsed battle duration.</param>
        private static void AdvanceSeconds(TacticalCombatSession session, int seconds)
        {
            for (int frame = 0; frame < seconds * 60 && !session.IsComplete; frame++)
                session.Advance(1000f / 60);
        }

        private sealed class ArrivalPresentation : ITacticalCombatArrivalPresentation
        {
            public readonly List<int> ResetIndices = new();
            public bool Strobe;

            /// <summary>
            /// Records the requested arrival indicator state.
            /// </summary>
            /// <param name="active">Whether the indicator is active.</param>
            public void SetArrivalActive(bool active) => Strobe = active;

            /// <summary>
            /// Records each unit whose arrival presentation is reset.
            /// </summary>
            /// <param name="unitIndex">The registered unit index.</param>
            public void ResetArrival(int unitIndex) => ResetIndices.Add(unitIndex);

            /// <summary>
            /// Accepts an arrival pose without creating scene objects.
            /// </summary>
            /// <param name="unitIndex">The registered unit index.</param>
            /// <param name="position">The requested presentation position.</param>
            /// <param name="direction">The requested presentation direction.</param>
            public void SetTransform(int unitIndex, Vector4 position, Vector4 direction) { }

            /// <summary>
            /// Accepts a presentation refresh without creating scene objects.
            /// </summary>
            /// <param name="unitIndex">The registered unit index.</param>
            public void Refresh(int unitIndex) { }
        }

        /// <summary>
        /// Selects a repeatable offset within every requested random interval.
        /// </summary>
        private sealed class FixedRandom : IRandomNumberProvider
        {
            private readonly int _offset;

            /// <summary>
            /// Captures the deterministic interval offset.
            /// </summary>
            /// <param name="offset">The nonnegative offset reduced to the requested interval.</param>
            public FixedRandom(int offset) => _offset = offset;

            /// <summary>
            /// Supplies a deterministic fractional draw when requested.
            /// </summary>
            /// <returns>The fixed fractional value zero.</returns>
            public double NextDouble() => 0;

            /// <summary>
            /// Selects the fixed offset within the requested half-open interval.
            /// </summary>
            /// <param name="min">The inclusive lower bound.</param>
            /// <param name="max">The exclusive upper bound.</param>
            /// <returns>The selected value within the requested interval.</returns>
            public int NextInt(int min, int max) => min + _offset % (max - min);
        }

        /// <summary>
        /// Runs the explicit clock through its initial one-second progress intervals.
        /// </summary>
        /// <param name="session">The encounter that owns the scheduled operations.</param>
        /// <param name="clock">Its manually advanced millisecond provider.</param>
        private static void StartClockedSession(TacticalCombatSession session, SchedulerClock clock)
        {
            session.ConfigureClockedAdvance(clock.Read);
            session.AdvanceClocked(0);
            session.AdvanceClocked(0);
            for (int tick = 0; tick < 3; tick++)
            {
                clock.Advance(1000);
                session.AdvanceClocked(1);
                session.AdvanceClocked(0);
            }
        }

        private sealed class SchedulerClock
        {
            private uint _now;

            /// <summary>
            /// Starts at the explicitly provided millisecond epoch.
            /// </summary>
            /// <param name="now">The initial timestamp.</param>
            public SchedulerClock(uint now) => _now = now;

            /// <summary>
            /// Samples the controlled timestamp.
            /// </summary>
            /// <returns>The current wrapping timestamp.</returns>
            public uint Read() => _now;

            /// <summary>
            /// Advances time independently of the encounter's frame argument.
            /// </summary>
            /// <param name="elapsed">The unsigned elapsed milliseconds.</param>
            public void Advance(uint elapsed) => _now = unchecked(_now + elapsed);
        }

        /// <summary>
        /// Creates a registered station attack with one surviving fighter squadron.
        /// </summary>
        /// <param name="reserveFighter">Whether to deploy another eligible squadron in a separate group.</param>
        /// <param name="player">The faction side controlled by the player.</param>
        /// <param name="definition">Optional shared presentation and notification settings.</param>
        /// <param name="fighterCategory">The attacking squadron's command category.</param>
        /// <param name="enterAttackSequence">Whether to advance through attack entry before returning.</param>
        /// <returns>The battle after its attack run has entered the two-minute sequence.</returns>
        private static TacticalCombatSession CreateAttackSession(
            bool reserveFighter = false,
            CombatSide player = CombatSide.Attacker,
            FactionThemes definition = null,
            int fighterCategory = 4,
            bool enterAttackSequence = true
        )
        {
            CombatUnit fighter = TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = "fighter",
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    Agility = 20,
                    Torpedoes = 100,
                },
                CombatSide.Attacker,
                1
            );
            CombatUnit station = TacticalCombatDeployment.CreateUnit(
                new CapitalShip
                {
                    InstanceID = "station",
                    CanDestroyPlanets = true,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxHullStrength = 1000,
                    CurrentHullStrength = 1000,
                },
                CombatSide.Defender,
                1000001
            );
            TacticalCombatGroup group = new(2, new[] { fighter }, Vector3.UnitZ)
            {
                FighterCategory = fighterCategory,
            };
            List<CombatUnit> units = new() { fighter, station };
            List<TacticalCombatGroup> groups = new() { group };
            if (reserveFighter)
            {
                CombatUnit reserve = TacticalCombatDeployment.CreateUnit(
                    new Starfighter
                    {
                        InstanceID = "reserve",
                        MaxSquadronSize = 12,
                        CurrentSquadronSize = 12,
                        Agility = 20,
                        Torpedoes = 100,
                    },
                    CombatSide.Attacker,
                    2
                );
                units.Add(reserve);
                groups.Add(new TacticalCombatGroup(3, new[] { reserve }, Vector3.UnitZ));
            }
            TacticalCombatSession session = new(
                units,
                groups,
                CreateSide(CombatSide.Attacker, 0, Vector3.UnitZ),
                CreateSide(CombatSide.Defender, 1, -Vector3.UnitZ),
                player,
                100,
                new SystemRandomProvider(42),
                TacticalCombatPlanner.Attach,
                definition
            );
            session.SetOrder(group, TacticalCombatOrder.AttackBattleStation);
            for (int index = 0; index < 100 && session.ActiveAttackRun == null; index++)
                session.Advance(50);
            Assert.IsNotNull(session.ActiveAttackRun);
            if (enterAttackSequence)
                session.ActiveAttackRun.ApplyState(TacticalCombatAttackRunState.Starting);
            return session;
        }

        /// <summary>
        /// Captures an unautomated side without command officers and with an explicit retreat-route choice.
        /// </summary>
        /// <param name="side">The deployment side.</param>
        /// <param name="faction">The authored faction index.</param>
        /// <param name="forward">The deployment heading.</param>
        /// <param name="hasWithdrawalDestination">Whether the fixture captures a legal withdrawal route.</param>
        /// <returns>The side's command state.</returns>
        private static TacticalCombatSide CreateSide(
            CombatSide side,
            int faction,
            Vector3 forward,
            bool hasWithdrawalDestination = false
        )
        {
            return new TacticalCombatSide(
                side,
                faction,
                forward,
                hasWithdrawalDestination,
                0,
                0,
                null,
                null,
                0,
                0,
                false
            );
        }
    }
}
