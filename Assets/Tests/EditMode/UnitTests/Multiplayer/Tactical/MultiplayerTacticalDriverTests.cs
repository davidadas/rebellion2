using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Multiplayer;
using Rebellion.Multiplayer.Tactical;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using Rebellion.UI;
using Rebellion.UI.SceneUI.TacticalCombat;
using Rebellion.Util.Random;
using Encoding = global::System.Text.Encoding;
using JsonUtility = global::UnityEngine.JsonUtility;
using Vector4 = global::System.Numerics.Vector4;

namespace Rebellion.Tests.Multiplayer.Tactical
{
    [TestFixture]
    public sealed partial class MultiplayerTacticalDriverTests
    {
        [TestCase(0.0, 300, false)]
        [TestCase(0.5, 0, false)]
        [TestCase(0.5, 300, true)]
        [Category("RequiresMedia")]
        public void Begin_FractionalFighterLaser_UsesUnroundedHullDamage(
            double laserDamage,
            int laserRange,
            bool canTakeCommand
        )
        {
            const string fighterID = "fractional-laser-fighter";
            using PeerPair peers = new("FNALL1");
            foreach (var simulation in peers.Simulations)
            {
                var game = simulation.Game;
                foreach (string owner in new[] { "FNALL1", "FNEMP1" })
                {
                    Fleet fleet = game.GetSceneNodeByInstanceID<Fleet>("fleet-0-" + owner);
                    CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
                    foreach (Starfighter squadron in ship.GetChildren<Starfighter>().ToArray())
                        game.DeleteNode(squadron);
                    ship.Components.Hardpoints.Clear();
                    foreach (Hyperdrive drive in ship.Hyperdrives)
                        drive.CurrentHealth = 0;
                }

                Starfighter fighter = TacticalTestData
                    .CreateUnitFactory(game.Config)
                    .Create<Starfighter>("SFAL02", "FNALL1");
                fighter.InstanceID = fighterID;
                fighter.MaxSquadronSize = 1;
                fighter.CurrentSquadronSize = 1;
                fighter.Hyperdrive = 0;
                fighter.BackupHyperdrive = 0;
                fighter.Components.Hardpoints.Clear();
                fighter.LaserCannon = 1;
                fighter.LaserRange = laserRange;
                fighter.Components.Hardpoints.Single().CurrentHealth = 0;
                fighter.Components.Hardpoints.Single().Banks.Single().Projectile.Damage =
                    laserDamage;
                game.AttachNode(fighter, game.GetSceneNodeByInstanceID<Planet>("battle-0"));
            }

            peers.StartDay();

            Assert.IsTrue(peers.HostCommands.TryGetPendingCombat(out var pending));
            Assert.IsFalse(pending.AttackerCanRetreat || pending.DefenderCanRetreat);
            Assert.AreEqual(canTakeCommand, peers.HostCommands.CanTakeCommand);
            Assert.AreEqual(canTakeCommand, peers.GuestCommands.CanTakeCommand);
            if (canTakeCommand)
            {
                peers.Begin(MultiplayerRole.Host);
                CombatUnit deployed = peers.HostDriver.Session.GetUnit(fighterID);
                Assert.AreEqual(
                    laserDamage,
                    deployed.GetWeaponStrength(
                        TacticalWeaponArc.Forward,
                        HardpointWeaponType.LaserCannon
                    )
                );
            }
        }

        [TestCase(1, 1, true)]
        [TestCase(1, 0, false)]
        [TestCase(0, 1, false)]
        public void Begin_TimedGunsWithOnlyCapitalTargets_RequiresEffectiveDamage(
            double accuracy,
            double multiplier,
            bool allowed
        )
        {
            using PeerPair peers = new("FNALL1");
            foreach (var simulation in peers.Simulations)
            {
                foreach (string owner in new[] { "FNALL1", "FNEMP1" })
                {
                    var game = simulation.Game;
                    Fleet fleet = game.GetSceneNodeByInstanceID<Fleet>("fleet-0-" + owner);
                    CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
                    foreach (Starfighter squadron in ship.GetChildren<Starfighter>().ToArray())
                        game.DeleteNode(squadron);
                    ship.Components.Hardpoints.Clear();
                    foreach (Hyperdrive drive in ship.Hyperdrives)
                        drive.CurrentHealth = 0;
                    if (owner == "FNALL1")
                        continue;
                    ship.SetPrimaryWeaponStrength(
                        HardpointWeaponType.Turbolaser,
                        TacticalWeaponArc.Forward,
                        10
                    );
                    ship.SetPrimaryWeaponRange(HardpointWeaponType.Turbolaser, 300);
                    foreach (
                        WeaponBank bank in ship.Components.Hardpoints.SelectMany(mount =>
                            mount.Banks
                        )
                    )
                    {
                        bank.RandomCooldownSeconds = new CooldownRange { Min = 1, Max = 1 };
                        bank.AccuracyByTarget = new()
                        {
                            [WeaponTargetClass.CapitalShip] = accuracy,
                        };
                        bank.Projectile.DamageMultiplierByTarget = new()
                        {
                            [WeaponTargetClass.CapitalShip] = multiplier,
                        };
                    }
                }
            }
            peers.StartDay();
            Assert.AreEqual(allowed, peers.HostCommands.CanTakeCommand);
            Assert.AreEqual(allowed, peers.GuestCommands.CanTakeCommand);
        }

        [TestCase(2)]
        [TestCase(4)]
        [TestCase(5)]
        public void Advance_LastArmedSquadronsDestroyed_EndsTrappedEncounter(int seed)
        {
            using PeerPair peers = new("FNALL1");
            TacticalCombatSession host = StartFighterDuel(peers, seed, blockade: true);
            List<bool> losses = new();
            host.UnitDestroyed += unit => losses.Add(unit.IsFighter);
            AdvanceFighterDuel(host);
            CollectionAssert.AreEqual(new[] { true, true, false, false }, losses);
            Assert.IsTrue(host.IsComplete);
            Assert.IsTrue(host.Units.All(unit => !unit.IsAlive));
        }

        [TestCase(2)]
        [TestCase(4)]
        [TestCase(5)]
        public void Advance_OpposingGravityWellsTrapUnarmedSurvivors_EndsEncounter(int seed)
        {
            using PeerPair peers = new("FNALL1");
            var host = StartFighterDuel(
                peers,
                seed,
                blockade: false,
                ship => ship.HasGravityWell = true
            );
            Assert.IsTrue(host.GetSide(CombatSide.Attacker).HasWithdrawalDestination);
            Assert.IsTrue(host.GetSide(CombatSide.Defender).HasWithdrawalDestination);

            AdvanceFighterDuel(host);

            Assert.IsTrue(host.IsComplete);
            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Draw, host.Winner);
            Assert.IsFalse(host.Units.Any(unit => unit.IsAlive));
        }

        [TestCase("FNALL1")]
        [TestCase("FNEMP1")]
        public void Advance_OnlyOneGravityWell_PreservesTheAvailableWithdrawal(string owner)
        {
            using PeerPair peers = new("FNALL1");
            var host = StartFighterDuel(
                peers,
                2,
                blockade: false,
                ship => ship.HasGravityWell = ship.OwnerInstanceID == owner
            );

            AdvanceFighterDuel(host);

            Assert.IsFalse(host.IsComplete);
            Assert.AreEqual(2, host.Units.Count(unit => unit.IsAlive && !unit.IsFighter));
            Assert.IsFalse(host.Units.Any(unit => unit.IsFighter && unit.IsAlive));
            CombatUnit departing = host.Units.Single(unit => unit.HasGravityWell);
            Assert.IsFalse(
                host.CanWithdraw(
                    departing.Side == CombatSide.Attacker
                        ? CombatSide.Defender
                        : CombatSide.Attacker
                )
            );
            Assert.IsTrue(host.BeginWithdrawal(departing.Side));
            for (int frame = 0; frame < 3000 && !host.IsComplete; frame++)
                host.Advance(50);
            Assert.IsTrue(host.HasDeparted(departing));
            Assert.IsTrue(departing.IsAlive);
        }

        [TestCase(2)]
        [TestCase(3)]
        public void Advance_FinalRepairLeavesAnUnmatchedHit_EndsTrappedEncounter(int seed)
        {
            using PeerPair peers = new("FNALL1");
            var host = StartFighterDuel(
                peers,
                seed,
                blockade: true,
                ship =>
                {
                    ship.MaxShieldStrength = 10;
                    ship.DamageControl = 100;
                }
            );
            CombatUnit carrier = host.Units.First(unit => !unit.IsFighter);
            bool repaired = false;
            host.SystemChanged += (unit, change) =>
            {
                if (unit == carrier && change.IsRepair)
                    repaired = true;
            };
            host.UnitDestroyed += unit =>
            {
                if (!unit.IsFighter || host.Units.Any(other => other.IsFighter && other.IsAlive))
                    return;
                // A hit on an empty mount leaves one more event than the shield can repair.
                TacticalCombatDamage.ApplyComponentEvent(
                    carrier,
                    TacticalShipSystem.Weapons,
                    false
                );
                TacticalCombatDamage.ApplyComponentEvent(
                    carrier,
                    TacticalShipSystem.Shields,
                    false
                );
            };

            AdvanceFighterDuel(host, maxFrames: 12000);

            Assert.IsTrue(repaired);
            Assert.AreEqual(1, carrier.DamageEventCount);
            Assert.IsTrue(host.IsComplete);
        }

        [Test]
        public void Advance_OneArmedSquadronSurvives_KeepsEncounterOpen()
        {
            using PeerPair peers = new("FNALL1");
            var host = StartFighterDuel(peers, 11, blockade: true);

            AdvanceFighterDuel(host);

            Assert.AreEqual(1, host.Units.Count(unit => unit.IsAlive && unit.IsFighter));
            Assert.IsFalse(host.IsComplete);
        }

        [Test]
        public void Advance_NoDamageControl_EndsTrappedEncounterDespiteShieldDamage()
        {
            using PeerPair peers = new("FNALL1");
            var host = StartFighterDuel(
                peers,
                2,
                blockade: true,
                ship =>
                {
                    ship.DamageControl = 0;
                    ship.MaxShieldStrength = 10;
                    ship.Components.Items.OfType<ShieldGenerator>().Single().CurrentHealth = 75;
                }
            );
            Assert.IsTrue(host.Units.Any(unit => unit.DamageEventCount > 0));

            AdvanceFighterDuel(host);

            Assert.IsTrue(host.IsComplete);
        }

        [TestCase(0, false, true, null, false, false)]
        [TestCase(1, false, true, null, false, false)]
        [TestCase(2, false, false, null, false, false)]
        [TestCase(0, true, false, null, false, false)]
        [TestCase(0, true, false, HardpointWeaponType.None, false, false)]
        [TestCase(0, false, true, HardpointWeaponType.None, false, false)]
        [TestCase(0, true, false, HardpointWeaponType.IonCannon, false, false)]
        [TestCase(0, false, true, HardpointWeaponType.IonCannon, false, false)]
        [TestCase(0, true, true, HardpointWeaponType.Turbolaser, false, false)]
        [TestCase(0, true, false, HardpointWeaponType.Turbolaser, true, false)]
        [TestCase(0, false, false, null, false, true)]
        [Category("RequiresMedia")]
        public void Begin_WithoutHullDamage_RequiresAnExitForManualCombat(
            int disabledFleets,
            bool blockade,
            bool canTakeCommand,
            HardpointWeaponType? warshipWeapon,
            bool weaponsAtMinimumHealth,
            bool enginesFullyDamaged
        )
        {
            var data = TestContent.Data;
            var units = new UnitFactory(
                data.Buildings,
                data.CapitalShips,
                data.Starfighters,
                data.Regiments,
                data.SpecialForces
            );
            using PeerPair peers = new("FNALL1");
            foreach (var simulation in peers.Simulations)
            {
                string[] owners = { "FNALL1", "FNEMP1" };
                for (int index = 0; index < owners.Length; index++)
                {
                    string id = owners[index];
                    var game = simulation.Game;
                    var fleet = game.GetSceneNodeByInstanceID<Fleet>("fleet-0-" + id);
                    var original = fleet.GetChildren<CapitalShip>().Single();
                    bool hasWarship = warshipWeapon.HasValue && id == "FNEMP1";
                    string shipType =
                        id == "FNALL1" ? "ALCS004"
                        : hasWarship ? "CSEM006"
                        : "CSEM002";
                    var ship = units.Create<CapitalShip>(shipType, id);
                    ship.InstanceID = fleet.InstanceID + "-ship";
                    ship.CurrentHullStrength = ship.MaxHullStrength;
                    Assert.AreEqual(hasWarship, ship.GetHardpoints().Count > 0);
                    if (hasWarship)
                    {
                        foreach (var mount in ship.GetHardpoints())
                            if (!mount.Banks.Any(bank => bank.WeaponType == warshipWeapon))
                                mount.CurrentHealth = 0;
                        HardpointWeaponType[] expectedWeapons =
                            warshipWeapon == HardpointWeaponType.None
                                ? Array.Empty<HardpointWeaponType>()
                                : new[] { warshipWeapon.Value };
                        CollectionAssert.AreEqual(
                            expectedWeapons,
                            ship.Components.EnumerateWeaponBanks()
                                .Select(pair => pair.Bank.WeaponType)
                                .Distinct()
                        );
                    }
                    if (index < disabledFleets)
                        foreach (var drive in ship.Hyperdrives)
                            drive.CurrentHealth = 0;
                    Assert.AreEqual(index >= disabledFleets, ship.GetOperationalHyperdrive() > 0);
                    if (hasWarship && weaponsAtMinimumHealth)
                        foreach (
                            var mount in ship.Components.Hardpoints.Where(mount =>
                                mount.IsOperational
                            )
                        )
                            mount.CurrentHealth = mount.Health / 20;
                    if (enginesFullyDamaged)
                    {
                        ship.Components.Items.RemoveAll(part => part is SublightEngine);
                        ship.Components.Items.Add(
                            new SublightEngine
                            {
                                ComponentID = "disabled-engine",
                                CurrentHealth = 0,
                            }
                        );
                    }

                    if (blockade)
                    {
                        var home = game.GetSceneNodeByInstanceID<Planet>("home-" + id);
                        string enemy = id == "FNALL1" ? "FNEMP1" : "FNALL1";
                        var invaders = EntityFactory.CreateFleet("blockaders-" + id, enemy);
                        game.AttachNode(invaders, home);
                        var patrol = units.Create<CapitalShip>(
                            enemy == "FNALL1" ? "ALCS008" : "CSEM006",
                            enemy
                        );
                        patrol.InstanceID = "patrol-" + id;
                        patrol.CurrentHullStrength = patrol.MaxHullStrength;
                        game.AttachNode(patrol, invaders);
                        Assert.IsTrue(BlockadeQueries.IsBlockadedFor(game, home, id));
                    }
                    game.AttachNode(ship, fleet);
                    game.DeleteNode(original);
                }
            }
            peers.StartDay();
            Assert.AreEqual(canTakeCommand, peers.HostCommands.CanTakeCommand);
            Assert.AreEqual(canTakeCommand, peers.GuestCommands.CanTakeCommand);
            if (canTakeCommand)
            {
                peers.Begin(MultiplayerRole.Host);
                var battle = peers.HostDriver.Session;
                Assert.AreEqual(
                    !blockade && disabledFleets < 2,
                    battle.CanWithdraw(CombatSide.Attacker)
                        || battle.CanWithdraw(CombatSide.Defender)
                );
                return;
            }

            PlayerRequestOutcome result = peers.SubmitResponses(MultiplayerRole.Host, false, false);
            Assert.IsNotNull(result.SpaceCombatResult);
            Assert.IsNull(peers.HostDriver);
            Assert.IsNull(peers.GuestDriver);
            Assert.IsFalse(peers.HostCommands.HasPendingDecision);
            Assert.IsFalse(peers.GuestCommands.HasPendingDecision);
            Assert.AreEqual(1, peers.HostResults);
            Assert.AreEqual(1, peers.GuestResults);
            Assert.IsNull(peers.Host.Failure);
            Assert.IsNull(peers.Guest.Failure);
            peers.AssertSharedCampaign();
        }

        [TestCase("FNALL1", MultiplayerRole.Host)]
        [TestCase("FNALL1", MultiplayerRole.Guest)]
        [TestCase("FNEMP1", MultiplayerRole.Host)]
        [TestCase("FNEMP1", MultiplayerRole.Guest)]
        public void Begin_BothPlayersTakeCommand_OpensOneSharedBattle(
            string hostFaction,
            MultiplayerRole firstCommander
        )
        {
            using PeerPair peers = new(hostFaction);
            peers.StartDay();

            peers.Begin(firstCommander);
            for (int frame = 0; frame < 12; frame++)
                peers.Step(0.5f);

            foreach (GameSession simulation in peers.Simulations)
                Assert.IsFalse(simulation.Tick.IsSettled);
            Assert.IsFalse(peers.HostDriver.Session.IsReplica);
            Assert.IsTrue(peers.GuestDriver.Session.IsReplica);
            Assert.AreNotEqual(
                peers.HostDriver.Session.PlayerSide,
                peers.GuestDriver.Session.PlayerSide
            );
            Assert.AreEqual(
                peers.HostCommands.ActiveTacticalBattleID,
                peers.GuestCommands.ActiveTacticalBattleID
            );
            foreach (MultiplayerRole role in new[] { MultiplayerRole.Host, MultiplayerRole.Guest })
            {
                TacticalCombatSession battle = peers.Driver(role).Session;
                Assert.IsFalse(battle.IsArriving);
                Assert.IsTrue(battle.IsPaused);
                Assert.IsFalse(battle.GetSide(battle.PlayerSide).IsAutomated);
            }
            Assert.Throws<InvalidOperationException>(() => peers.GuestDriver.Session.Advance(50));
            Assert.IsNull(peers.Host.Failure);
            Assert.IsNull(peers.Guest.Failure);
        }

        [TestCase(MultiplayerRole.Host)]
        [TestCase(MultiplayerRole.Guest)]
        public void Advance_ResumeRequestedDuringArrival_KeepsBothPlayersPaused(
            MultiplayerRole player
        )
        {
            using PeerPair peers = new("FNALL1");
            peers.StartDay();
            peers.Begin(MultiplayerRole.Host);
            peers.Step(0.5f);
            TacticalCombatSession battle = peers.Driver(player).Session;
            Assert.IsTrue(battle.IsArriving);

            battle.IsPaused = false;
            for (int frame = 0; frame < 12; frame++)
                peers.Step(0.5f);

            Assert.IsFalse(peers.HostDriver.Session.IsArriving);
            Assert.IsFalse(peers.GuestDriver.Session.IsArriving);
            Assert.IsTrue(peers.HostDriver.Session.IsPaused);
            Assert.IsTrue(peers.GuestDriver.Session.IsPaused);
        }

        [TestCase(MultiplayerRole.Host, true)]
        [TestCase(MultiplayerRole.Host, false)]
        [TestCase(MultiplayerRole.Guest, true)]
        [TestCase(MultiplayerRole.Guest, false)]
        public void Respond_EitherPlayerChoosesAutoResolve_ResolvesOnBothPeers(
            MultiplayerRole firstPlayer,
            bool firstTakesCommand
        )
        {
            using PeerPair peers = new("FNALL1");
            peers.StartDay();

            PlayerRequestOutcome outcome = peers.SubmitResponses(
                firstPlayer,
                firstTakesCommand,
                !firstTakesCommand
            );

            Assert.IsNotNull(outcome.SpaceCombatResult);
            Assert.IsNull(peers.HostDriver);
            Assert.IsNull(peers.GuestDriver);
            Assert.IsFalse(peers.HostCommands.HasPendingDecision);
            Assert.IsFalse(peers.GuestCommands.HasPendingDecision);
            Assert.AreEqual(1, peers.HostResults);
            Assert.AreEqual(1, peers.GuestResults);
            Assert.IsNull(peers.Host.Failure);
            Assert.IsNull(peers.Guest.Failure);
            peers.AssertSharedCampaign();
        }

        [TestCase("FNALL1")]
        [TestCase("FNEMP1")]
        public void Advance_CarrierBattle_ProjectsNaturalCombatAndCommitsOneSharedResult(
            string hostFaction
        )
        {
            using PeerPair peers = new(hostFaction, carriedRegiments: true);
            peers.StartDay();
            peers.Begin(MultiplayerRole.Guest);
            TacticalCombatSession host = peers.HostDriver.Session;
            TacticalCombatSession guest = peers.GuestDriver.Session;
            Dictionary<string, int> shots = host.Units.ToDictionary(
                unit => unit.InstanceID,
                _ => 0
            );
            int projectedShots = 0;
            host.ShotFired += shot => shots[shot.Source.InstanceID]++;
            guest.ShotFired += _ => projectedShots++;
            long hostRandom = ((SystemRandomProvider)peers.HostSimulation.Game.Random).CallCount;
            long guestRandom = ((SystemRandomProvider)peers.GuestSimulation.Game.Random).CallCount;

            for (int frame = 0; frame < 60000 && !host.IsComplete; frame++)
            {
                if (frame % 20 == 0)
                    peers.ResumeAndTargetManualForces();
                peers.AdvanceViews(0.1f);
                if (!host.IsComplete)
                    peers.Flush();
            }

            Assert.IsTrue(host.IsComplete, Describe(host, shots));
            foreach (CombatSide side in new[] { CombatSide.Attacker, CombatSide.Defender })
            {
                Assert.Greater(
                    host.Units.Where(unit => unit.Side == side && !unit.IsFighter)
                        .Sum(unit => shots[unit.InstanceID]),
                    0,
                    "A capital side never fired."
                );
                Assert.Greater(
                    host.Units.Where(unit => unit.Side == side && unit.IsFighter)
                        .Sum(unit => shots[unit.InstanceID]),
                    0,
                    "A fighter side never fired."
                );
            }
            Assert.Greater(projectedShots, 0);
            Assert.AreEqual(
                hostRandom,
                ((SystemRandomProvider)peers.HostSimulation.Game.Random).CallCount
            );
            Assert.AreEqual(
                guestRandom,
                ((SystemRandomProvider)peers.GuestSimulation.Game.Random).CallCount
            );
            peers.AssertCampaignParticipantsUnchanged();
            Assert.Zero(peers.HostResults);
            Assert.Zero(peers.GuestResults);
            MultiplayerPacket terminalSnapshot = peers.ToGuest.Single(packet =>
                packet.Type == MultiplayerMessageType.TacticalCheckpoint
                && MultiplayerTacticalSnapshotCodec.Decode(packet.Payload).Complete
            );

            peers.AdvanceViews(1);
            peers.Host.Pump();
            Assert.Zero(peers.CompletionActions);
            Assert.IsNull(peers.HostDriver.CommittedResult);
            peers.DeliverToGuest();
            Assert.IsTrue(guest.IsComplete);
            Assert.IsFalse(peers.GuestDriver.CompletionReady);
            Assert.Zero(peers.CompletionActions);
            peers.GuestDriver.Advance(0.2f);
            peers.DeliverToHost();
            peers.HostDriver.Advance(0);
            peers.Host.Pump();
            Assert.IsNull(peers.Host.Failure, peers.Host.Failure?.ToString());
            Assert.IsNotNull(
                peers.HostCompletionOutcome,
                $"No host completion outcome: victory={peers.Host.HasDeclaredVictory}, "
                    + $"writable={peers.HostSimulation.CanExecuteCommands}, settled={peers.HostSimulation.Tick.IsSettled}, "
                    + $"pending={peers.HostCommands.HasPendingDecision}, active={peers.HostCommands.ActiveTacticalBattleID}."
            );
            Assert.IsTrue(
                peers.HostCompletionOutcome.Accepted,
                peers.HostCompletionOutcome.RejectionReason
            );
            Assert.IsNotNull(peers.HostDriver.CommittedResult);
            Assert.IsFalse(peers.HostDriver.CompletionReady);
            peers.Flush();

            Assert.IsTrue(peers.HostDriver.CompletionReady);
            Assert.IsTrue(peers.GuestDriver.CompletionReady);
            peers.AssertResultsEqual();
            peers.AssertAcceptedLosses();
            Assert.AreEqual(1, peers.HostResults);
            Assert.AreEqual(1, peers.GuestResults);
            Assert.AreEqual(1, peers.HostTicks);
            Assert.AreEqual(1, peers.GuestTicks);
            Assert.AreEqual(1, peers.HostResumptions);
            Assert.AreEqual(1, peers.GuestResumptions);
            peers.AssertSharedCampaign();

            peers.GuestDriver.Receive(terminalSnapshot);
            peers.GuestDriver.Pump();
            peers.Guest.Receive(peers.LastCompletionCommit);
            peers.Guest.Pump();
            peers.Flush();
            Assert.AreEqual(1, peers.HostResults);
            Assert.AreEqual(1, peers.GuestResults);
            Assert.AreEqual(1, peers.GuestTicks);
            Assert.AreEqual(1, peers.GuestResumptions);
            peers.AssertAcceptedLosses();
            peers.AssertSharedCampaign();
        }

        [Test]
        public void Advance_TwoWithdrawnEncounters_ClosesEachBattleAndResumesSuspendedDayOnce()
        {
            using PeerPair peers = new("FNEMP1", encounterCount: 2);
            peers.StartDay();
            string previousID = null;
            for (int encounter = 0; encounter < 2; encounter++)
            {
                peers.Begin(encounter == 0 ? MultiplayerRole.Host : MultiplayerRole.Guest);
                string battleID = peers.HostCommands.ActiveTacticalBattleID;
                Assert.AreNotEqual(previousID, battleID);
                previousID = battleID;
                for (int frame = 0; frame < 100 && peers.HostDriver.Session.IsArriving; frame++)
                    peers.Step(0.1f);
                peers.HostDriver.Session.Selection.QueueWithdrawal();
                peers.HostDriver.Session.IsPaused = false;
                peers.Flush();
                for (int frame = 0; frame < 10000 && !peers.HostDriver.CompletionReady; frame++)
                    peers.Step(0.1f);
                Assert.IsTrue(
                    peers.HostDriver.CompletionReady,
                    Describe(peers.HostDriver.Session, null)
                );
                Assert.IsTrue(peers.GuestDriver.CompletionReady);
                peers.AssertResultsEqual();
                peers.AssertSharedCampaign();
                Assert.AreEqual(encounter + 1, peers.HostResults);
                Assert.AreEqual(encounter + 1, peers.GuestResults);
                Assert.AreEqual(encounter == 0 ? 0 : 1, peers.HostTicks);
                Assert.AreEqual(encounter == 0 ? 0 : 1, peers.HostResumptions);
                peers.HostDriver.Dispose();
                peers.GuestDriver.Dispose();
            }
            Assert.AreEqual(1, peers.GuestTicks);
            Assert.AreEqual(1, peers.GuestResumptions);
        }

        [Test]
        public void Dispose_UnfinishedPeerPresentation_StopsBothDriversBeforeCampaignMutation()
        {
            using PeerPair peers = new("FNALL1");
            peers.StartDay();
            peers.Begin(MultiplayerRole.Host);
            int hostTime = peers.HostDriver.Session.SystemTime;

            peers.GuestDriver.Dispose();
            peers.DeliverToHost();
            peers.AdvanceViews(10);

            Assert.IsNotNull(peers.Host.Failure);
            Assert.IsNotNull(peers.Guest.Failure);
            Assert.AreEqual(hostTime, peers.HostDriver.Session.SystemTime);
            Assert.IsFalse(peers.HostSimulation.CanCaptureSettledState);
            Assert.IsFalse(peers.GuestSimulation.CanCaptureSettledState);
            Assert.Zero(peers.HostResults);
            Assert.Zero(peers.GuestResults);
            peers.AssertCampaignParticipantsUnchanged();
        }

        [TestCase(100)]
        [TestCase(400)]
        public void Advance_SlowGuestPreparation_StartsSharedBattle(int delayFrames)
        {
            using PeerPair peers = new("FNALL1") { UseGuestRenderer = true };
            peers.StartDay();
            peers.Begin(MultiplayerRole.Host);
            for (int frame = 0; frame < delayFrames; frame++)
                peers.Step(0.1f);
            Assert.IsNull(peers.Host.Failure, peers.Host.Failure?.ToString());
            Assert.IsNull(peers.Guest.Failure, peers.Guest.Failure?.ToString());
            var guest = peers.GuestDriver;
            guest.Prepare(TacticalCombatArrival.CreateFor(guest.Session, new Arrival()));
            for (int frame = 0; frame < 100; frame++)
            {
                peers.Step(0.1f);
                Assert.IsNull(peers.Guest.Failure, peers.Guest.Failure?.ToString());
                Assert.IsNull(peers.Host.Failure, peers.Host.Failure?.ToString());
            }
            Assert.IsFalse(guest.Session.IsArriving);
            Assert.IsFalse(peers.HostDriver.Session.IsArriving);
        }

        [Test]
        public void Advance_DelayedProjectionReceipt_ContinuesBriefingWithoutWaitingForGuest()
        {
            using PeerPair peers = new("FNALL1", station: true);
            peers.StartDay();
            peers.Begin(MultiplayerRole.Host);
            _ = TacticalCombatBriefingSequence.Attach(peers.HostDriver.Session);
            List<string> messages = new();
            peers.HostDriver.Session.Audio.CueRequested += (message, _, _) => messages.Add(message);
            for (int frame = 0; frame < 100 && !messages.Contains("FleetReady"); frame++)
                peers.Step(0.1f);
            Assert.Contains("FleetReady", messages);
            peers.AdvanceViews(0.1f);
            Assert.IsTrue(
                peers.ToGuest.Any(packet => packet.Type == MultiplayerMessageType.TacticalSnapshot)
            );
            for (int frame = 0; frame < 70; frame++)
                peers.AdvanceViews(0.1f);
            Assert.Contains("DeathStarApproaching", messages);

            peers.Flush();
            peers.HostDriver.Advance(0);

            Assert.Contains("DeathStarApproaching", messages);
            Assert.IsNull(peers.Host.Failure);
        }

        /// <summary>
        /// Starts a shared battle in which only the two squadrons can damage hulls.
        /// </summary>
        /// <param name="peers">The two campaign replicas.</param>
        /// <param name="seed">The battle seed.</param>
        /// <param name="blockade">Whether to block both fallback planets.</param>
        /// <param name="configure">Optional changes to each carrier before deployment.</param>
        /// <returns>The host session controlling combat.</returns>
        private static TacticalCombatSession StartFighterDuel(
            PeerPair peers,
            int seed,
            bool blockade,
            Action<CapitalShip> configure = null
        )
        {
            foreach (var simulation in peers.Simulations)
            {
                var game = simulation.Game;
                foreach (string owner in new[] { "FNALL1", "FNEMP1" })
                {
                    Fleet fleet = game.GetSceneNodeByInstanceID<Fleet>("fleet-0-" + owner);
                    CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
                    ship.Components.Hardpoints.Clear();
                    configure?.Invoke(ship);
                    ship.Components.AssignMissingComponentIDs();
                    var home = game.GetSceneNodeByInstanceID<Planet>("home-" + owner);
                    if (blockade)
                    {
                        string enemy = owner == "FNALL1" ? "FNEMP1" : "FNALL1";
                        var invaders = EntityFactory.CreateFleet("blockaders-" + owner, enemy);
                        game.AttachNode(invaders, home);
                        CapitalShip patrol = TacticalTestData
                            .CreateUnitFactory(game.Config)
                            .Create<CapitalShip>(enemy == "FNALL1" ? "ALCS008" : "CSEM006", enemy);
                        patrol.InstanceID = "patrol-" + owner;
                        patrol.StarfighterCapacity = 0;
                        game.AttachNode(patrol, invaders);
                        Assert.IsTrue(BlockadeQueries.IsBlockadedFor(game, home, owner));
                    }
                    else
                        home.PositionX = owner == "FNALL1" ? 60 : 40;
                    game.DeleteNode(ship.GetChildren<Starfighter>().Last());
                    Starfighter fighter = ship.GetChildren<Starfighter>().Single();
                    fighter.MaxSquadronSize = 1;
                    fighter.CurrentSquadronSize = 1;
                    fighter.Hyperdrive = 0;
                    fighter.BackupHyperdrive = 0;
                    fighter.Components.Hardpoints.Clear();
                    fighter.LaserCannon = 1000;
                    fighter.LaserRange = 300;
                }
            }
            peers.StartDay();
            string battleID = Guid.NewGuid().ToString("N");
            foreach (string owner in new[] { "FNALL1", "FNEMP1" })
                Assert.IsTrue(
                    peers.HostCommands.TrySubmitTacticalResponse(
                        owner,
                        battleID,
                        (uint)seed,
                        42,
                        out _
                    )
                );
            return peers.HostCommands.ActiveTacticalCombat;
        }

        /// <summary>
        /// Targets the opposing squadron after arrival and advances the host through combat.
        /// </summary>
        /// <param name="host">The authoritative battle.</param>
        /// <param name="maxFrames">The maximum number of 50 ms steps to advance.</param>
        private static void AdvanceFighterDuel(TacticalCombatSession host, int maxFrames = 3000)
        {
            CombatUnit[] fighters = host.Units.Where(unit => unit.IsFighter).ToArray();
            bool targeted = false;
            for (int frame = 0; frame < maxFrames && !host.IsComplete; frame++)
            {
                if (
                    !targeted
                    && !host.IsArriving
                    && fighters.All(unit => unit.IsTargetable && host.GetGroup(unit) != null)
                )
                {
                    host.SetTarget(host.GetGroup(fighters[0]), fighters[1]);
                    host.SetTarget(host.GetGroup(fighters[1]), fighters[0]);
                    targeted = true;
                }
                host.Advance(50);
            }
            Assert.IsTrue(targeted);
        }

        /// <summary>
        /// Describes a bounded natural battle when its real participants fail to finish.
        /// </summary>
        /// <param name="session">The battle whose current participants are described.</param>
        /// <param name="shots">The recorded shot counts, or null when firing is not being observed.</param>
        /// <returns>The current battle time and participant state.</returns>
        private static string Describe(
            TacticalCombatSession session,
            IReadOnlyDictionary<string, int> shots
        ) =>
            $"System time {session.SystemTime}; "
            + string.Join(
                "; ",
                session.Units.Select(unit =>
                    $"{unit.InstanceID}: {unit.Status}, hull={unit.Hull}, position={unit.Position}, "
                    + $"order={session.GetGroup(unit)?.ActiveOrder}, target={session.GetGroup(unit)?.PrimaryTarget?.InstanceID}, shots={shots?.GetValueOrDefault(unit.InstanceID)}"
                )
            );

        /// <summary>
        /// Owns independent authored campaign sessions and their real ordered combat drivers.
        /// </summary>
        internal sealed class PeerPair : IDisposable
        {
            private readonly string _hostFaction;
            private readonly string _guestFaction;
            private readonly string _initialization = Guid.NewGuid().ToString("N");
            private readonly List<IDisposable> _observations = new();
            private readonly Dictionary<string, (int Hull, int Squads, string Parent)> _entry =
                new();
            private uint _now;
            public GameSession HostSimulation { get; }
            public GameSession GuestSimulation { get; }
            public IEnumerable<GameSession> Simulations =>
                new[] { HostSimulation, GuestSimulation };
            public MultiplayerTurnProtocol Host { get; }
            public MultiplayerTurnProtocol Guest { get; }
            public MultiplayerTacticalDriver HostDriver { get; private set; }
            public MultiplayerTacticalDriver GuestDriver { get; private set; }
            public bool UseGuestRenderer { get; set; }
            public SpaceCombatCommands HostCommands =>
                HostSimulation.GetService<SpaceCombatCommands>();
            public SpaceCombatCommands GuestCommands =>
                GuestSimulation.GetService<SpaceCombatCommands>();
            public Queue<MultiplayerPacket> ToHost { get; } = new();
            public Queue<MultiplayerPacket> ToGuest { get; } = new();
            public int HostResults { get; private set; }
            public int GuestResults { get; private set; }
            public int HostTicks { get; private set; }
            public int GuestTicks { get; private set; }
            public int HostResumptions { get; private set; }
            public int GuestResumptions { get; private set; }
            public int CompletionActions { get; private set; }
            public PlayerRequestOutcome HostCompletionOutcome { get; private set; }
            public MultiplayerPacket LastCompletionCommit { get; private set; }

            /// <summary>
            /// Restores two owned campaigns from one fixture graph before attaching replay boundaries.
            /// </summary>
            /// <param name="hostFaction">The faction controlled by the authoritative host.</param>
            /// <param name="encounterCount">The number of independent contested systems to create.</param>
            /// <param name="station">Whether to include a defending battle station.</param>
            /// <param name="carriedRegiments">Whether each carrier holds a complete stationary regiment.</param>
            public PeerPair(
                string hostFaction,
                int encounterCount = 1,
                bool station = false,
                bool carriedRegiments = false
            )
            {
                _hostFaction = hostFaction;
                _guestFaction = hostFaction == "FNALL1" ? "FNEMP1" : "FNALL1";
                GameRoot source = CreateSource(
                    hostFaction,
                    encounterCount,
                    station,
                    carriedRegiments
                );
                MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(source);
                GameRoot hostGame = MultiplayerSnapshotCodec.Restore(
                    snapshot.Payload,
                    snapshot.Hash
                );
                GameRoot guestGame = MultiplayerSnapshotCodec.Restore(
                    snapshot.Payload,
                    snapshot.Hash
                );
                hostGame.UseDeterministicRuntimeIdentifiers = true;
                guestGame.UseDeterministicRuntimeIdentifiers = true;
                hostGame.LocalPlayerFactionID = _hostFaction;
                guestGame.LocalPlayerFactionID = _guestFaction;
                GameDataCatalog data = TacticalTestData.CreateCatalog(source.Config);
                HostSimulation = new GameSession(hostGame, data);
                GuestSimulation = new GameSession(guestGame, data);
                Host = new MultiplayerTurnProtocol(
                    MultiplayerRole.Host,
                    _hostFaction,
                    _guestFaction,
                    HostSimulation,
                    new GameManager(() => hostGame, HostSimulation.Tick),
                    ToGuest.Enqueue,
                    _initialization
                );
                Guest = new MultiplayerTurnProtocol(
                    MultiplayerRole.Guest,
                    _hostFaction,
                    _guestFaction,
                    GuestSimulation,
                    new GameManager(() => guestGame, GuestSimulation.Tick),
                    ToHost.Enqueue,
                    _initialization
                );
                Host.ActionApplied += (request, outcome) =>
                    HandleApplied(MultiplayerRole.Host, request, outcome);
                Guest.ActionApplied += (request, outcome) =>
                    HandleApplied(MultiplayerRole.Guest, request, outcome);
                HostSimulation.Tick.TickCompleted += () => HostTicks++;
                GuestSimulation.Tick.TickCompleted += () => GuestTicks++;
                HostSimulation.Tick.CombatResumed += () => HostResumptions++;
                GuestSimulation.Tick.CombatResumed += () => GuestResumptions++;
                _observations.Add(
                    HostSimulation.Results.Observe<SpaceCombatResult>(results =>
                        HostResults += results.Count
                    )
                );
                _observations.Add(
                    GuestSimulation.Results.Observe<SpaceCombatResult>(results =>
                        GuestResults += results.Count
                    )
                );
            }

            /// <summary>
            /// Starts the shared day and leaves both real tick processors suspended at combat admission.
            /// </summary>
            public void StartDay()
            {
                Assert.IsTrue(Host.TryBeginTick(true));
                DeliverToGuest();
                Assert.IsTrue(Guest.TryBeginTick(false));
                HostSimulation.Tick.ProcessTick();
                GuestSimulation.Tick.ProcessTick();
                Flush();
                Assert.IsTrue(HostCommands.TryGetPendingCombat(out _));
                Assert.IsTrue(GuestCommands.TryGetPendingCombat(out _));
            }

            /// <summary>
            /// Admits a shared battle and records its starting campaign forces.
            /// </summary>
            /// <param name="firstCommander">The participant who first requests manual combat.</param>
            public void Begin(MultiplayerRole firstCommander)
            {
                SubmitResponses(firstCommander, true, true);
                Assert.IsNotNull(HostDriver);
                Assert.IsNotNull(GuestDriver);
                _entry.Clear();
                foreach (CombatUnit unit in HostDriver.Session.Units)
                    _entry.Add(
                        unit.InstanceID,
                        (
                            HostSimulation.Game.NodesByInstanceID[unit.InstanceID]
                                is CapitalShip ship
                                ? ship.CurrentHullStrength
                                : 0,
                            HostSimulation.Game.NodesByInstanceID[unit.InstanceID]
                                is Starfighter fighter
                                ? fighter.CurrentSquadronSize
                                : 0,
                            HostSimulation.Game.NodesByInstanceID[unit.InstanceID].ParentInstanceID
                        )
                    );
            }

            /// <summary>
            /// Sends the pending battle choices through both ordered campaign request owners.
            /// </summary>
            /// <param name="firstPlayer">The participant who responds first.</param>
            /// <param name="firstTakesCommand">Whether the first response requests 3D combat.</param>
            /// <param name="secondTakesCommand">Whether the second response requests 3D combat.</param>
            /// <returns>The resolved outcome of the second response.</returns>
            public PlayerRequestOutcome SubmitResponses(
                MultiplayerRole firstPlayer,
                bool firstTakesCommand,
                bool secondTakesCommand
            )
            {
                Assert.IsTrue(HostCommands.TryGetPendingCombat(out PendingCombatResult pending));
                PlayerRequestOutcome first = SubmitResponse(
                    firstPlayer,
                    pending,
                    firstTakesCommand
                );
                Assert.IsNull(first.SpaceCombatResult);
                Assert.IsNull(HostCommands.ActiveTacticalCombat);
                Assert.IsNull(GuestCommands.ActiveTacticalCombat);
                MultiplayerRole second =
                    firstPlayer == MultiplayerRole.Host
                        ? MultiplayerRole.Guest
                        : MultiplayerRole.Host;
                return SubmitResponse(second, pending, secondTakesCommand);
            }

            /// <summary>
            /// Applies one battle choice and completes its ordered replay.
            /// </summary>
            /// <param name="player">The participant sending the request.</param>
            /// <param name="pending">The battle decision the player is responding to.</param>
            /// <param name="takeCommand">Whether the player chooses interactive combat.</param>
            /// <returns>The outcome after both participants have applied the request.</returns>
            private PlayerRequestOutcome SubmitResponse(
                MultiplayerRole player,
                PendingCombatResult pending,
                bool takeCommand
            )
            {
                PlayerRequest request = takeCommand
                    ? new BeginTacticalCombatRequest
                    {
                        PlanetID = pending.PlanetInstanceID,
                        Tick = pending.Tick,
                    }
                    : new ResolveCombatRequest
                    {
                        PlanetID = pending.PlanetInstanceID,
                        Tick = pending.Tick,
                    };
                var response = Turns(player).ExecuteAsync(request);
                Flush();
                Assert.IsTrue(response.Result.Accepted, response.Result.RejectionReason);
                return response.Result;
            }

            /// <summary>
            /// Returns the selected authenticated campaign request owner.
            /// </summary>
            /// <param name="role">The participant whose request protocol is required.</param>
            /// <returns>The participant's ordered campaign request protocol.</returns>
            private MultiplayerTurnProtocol Turns(MultiplayerRole role) =>
                role == MultiplayerRole.Host ? Host : Guest;

            /// <summary>
            /// Returns the selected participant's real presentation driver.
            /// </summary>
            /// <param name="role">The participant whose presentation driver is required.</param>
            /// <returns>The participant's current battle presentation driver.</returns>
            public MultiplayerTacticalDriver Driver(MultiplayerRole role) =>
                role == MultiplayerRole.Host ? HostDriver : GuestDriver;

            /// <summary>
            /// Advances the independent monotonic host clock and both local presentation drivers.
            /// </summary>
            /// <param name="seconds">The elapsed presentation time in seconds.</param>
            public void AdvanceViews(float seconds)
            {
                _now = unchecked(_now + (uint)(seconds * 1000));
                HostDriver.Advance(seconds);
                GuestDriver.Advance(seconds);
            }

            /// <summary>
            /// Completes one real view frame and its delayed reliable packet exchange.
            /// </summary>
            /// <param name="seconds">The elapsed presentation time in seconds.</param>
            public void Step(float seconds)
            {
                AdvanceViews(seconds);
                Flush();
            }

            /// <summary>
            /// Receives campaign packets and tactical packets without replaying tactical commands on the guest.
            /// </summary>
            public void DeliverToGuest()
            {
                while (ToGuest.Count != 0)
                {
                    MultiplayerPacket packet = ToGuest.Dequeue();
                    if (
                        packet.Type >= MultiplayerMessageType.TacticalReady
                        && packet.Type <= MultiplayerMessageType.TacticalResync
                    )
                        GuestDriver.Receive(packet);
                    else
                    {
                        if (packet.Type == MultiplayerMessageType.PlayerActionCommit)
                        {
                            var metadata = JsonUtility.FromJson<CommitMetadata>(packet.Metadata);
                            if (metadata.kind == PlayerRequestKind.CompleteTacticalCombat)
                                LastCompletionCommit = packet;
                        }
                        Guest.Receive(packet);
                    }
                }
                Guest.Pump();
                GuestDriver?.Pump();
            }

            /// <summary>
            /// Receives guest traffic before invoking either authoritative command pump.
            /// </summary>
            public void DeliverToHost()
            {
                while (ToHost.Count != 0)
                {
                    MultiplayerPacket packet = ToHost.Dequeue();
                    if (
                        packet.Type >= MultiplayerMessageType.TacticalReady
                        && packet.Type <= MultiplayerMessageType.TacticalResync
                    )
                        HostDriver.Receive(packet);
                    else
                        Host.Receive(packet);
                }
                Host.Pump();
                HostDriver?.Pump();
            }

            /// <summary>
            /// Drains a bounded reliable exchange and exposes synchronization failures immediately.
            /// </summary>
            public void Flush()
            {
                for (int pass = 0; pass < 32; pass++)
                {
                    DeliverToHost();
                    DeliverToGuest();
                    Assert.IsNull(Host.Failure, Host.Failure?.ToString());
                    Assert.IsNull(Guest.Failure, Guest.Failure?.ToString());
                    if (ToHost.Count == 0 && ToGuest.Count == 0)
                        return;
                }
                Assert.Fail("The real driver pair did not settle its ordered packet exchange.");
            }

            /// <summary>
            /// Releases the opening pause and targets active opponents through each local view.
            /// </summary>
            public void ResumeAndTargetManualForces()
            {
                if (!HostDriver.Session.IsArriving && HostDriver.Session.IsPaused)
                    HostDriver.Session.IsPaused = false;
                foreach (MultiplayerTacticalDriver driver in new[] { HostDriver, GuestDriver })
                {
                    TacticalCombatSession session = driver.Session;
                    if (session.IsArriving || session.IsComplete)
                        continue;
                    for (int category = 0; category < 12; category++)
                    {
                        TacticalCombatGroup group =
                            category < 8
                                ? session.GetObjectGroup(session.PlayerSide, category)
                                : session.GetFighterGroup(session.PlayerSide, category - 8);
                        if (
                            group?.RequestedMembers.Any(unit => unit.IsTargetable) != true
                            || group.PrimaryTarget?.IsTargetable == true
                            || group.RequestedTargets.Any(unit => unit.IsTargetable)
                        )
                            continue;
                        CombatUnit target =
                            session.Units.FirstOrDefault(unit =>
                                unit.Side != session.PlayerSide
                                && unit.IsTargetable
                                && unit.IsFighter == group.IsFighterGroup
                            )
                            ?? session.Units.FirstOrDefault(unit =>
                                unit.Side != session.PlayerSide && unit.IsTargetable
                            );
                        if (target == null)
                            continue;
                        session.Selection.QueueClear();
                        if (category < 8)
                            session.Selection.QueueObjectCategory(category);
                        else
                            session.Selection.QueueFighterCategory(category - 8);
                        session.Selection.QueueObject(target, false);
                    }
                }
            }

            /// <summary>
            /// Verifies projection and simulation leave all live campaign participants untouched until commit.
            /// </summary>
            public void AssertCampaignParticipantsUnchanged()
            {
                foreach (GameSession simulation in Simulations)
                foreach (var item in _entry)
                {
                    var node = simulation.Game.GetSceneNodeByInstanceID<ISceneNode>(item.Key);
                    Assert.IsNotNull(node);
                    Assert.AreEqual(item.Value.Parent, node.ParentInstanceID);
                    if (node is CapitalShip ship)
                        Assert.AreEqual(item.Value.Hull, ship.CurrentHullStrength);
                    if (node is Starfighter fighter)
                        Assert.AreEqual(item.Value.Squads, fighter.CurrentSquadronSize);
                }
            }

            /// <summary>
            /// Compares full imported hull, component, squadron and host assignments from both local campaign results.
            /// </summary>
            public void AssertResultsEqual()
            {
                SpaceCombatResult host = HostDriver.CommittedResult;
                SpaceCombatResult guest = GuestDriver.CommittedResult;
                Assert.AreEqual(host.Winner, guest.Winner);
                Assert.AreEqual(host.AttackerOutcome, guest.AttackerOutcome);
                Assert.AreEqual(host.DefenderOutcome, guest.DefenderOutcome);
                CollectionAssert.AreEqual(
                    host.ShipDamage.OrderBy(item => item.Ship.InstanceID)
                        .Select(item =>
                            (
                                item.Ship.InstanceID,
                                item.HullBefore,
                                item.HullAfter,
                                string.Join(
                                    ",",
                                    (item.ComponentDamage ?? Array.Empty<ComponentDamageResult>())
                                        .OrderBy(part => part.ComponentID)
                                        .Select(part => (part.ComponentID, part.CurrentHealth))
                                )
                            )
                        ),
                    guest
                        .ShipDamage.OrderBy(item => item.Ship.InstanceID)
                        .Select(item =>
                            (
                                item.Ship.InstanceID,
                                item.HullBefore,
                                item.HullAfter,
                                string.Join(
                                    ",",
                                    (item.ComponentDamage ?? Array.Empty<ComponentDamageResult>())
                                        .OrderBy(part => part.ComponentID)
                                        .Select(part => (part.ComponentID, part.CurrentHealth))
                                )
                            )
                        )
                );
                CollectionAssert.AreEqual(
                    host.FighterLosses.OrderBy(item => item.Fighter.InstanceID)
                        .Select(item =>
                            (item.Fighter.InstanceID, item.SquadsBefore, item.SquadsAfter)
                        ),
                    guest
                        .FighterLosses.OrderBy(item => item.Fighter.InstanceID)
                        .Select(item =>
                            (item.Fighter.InstanceID, item.SquadsBefore, item.SquadsAfter)
                        )
                );
                CollectionAssert.AreEqual(
                    host.FighterRecovery.OrderBy(item => item.Fighter.InstanceID)
                        .Select(item => (item.Fighter.InstanceID, item.Carrier?.InstanceID)),
                    guest
                        .FighterRecovery.OrderBy(item => item.Fighter.InstanceID)
                        .Select(item => (item.Fighter.InstanceID, item.Carrier?.InstanceID))
                );
            }

            /// <summary>
            /// Requires independent imports to retain whole destroyed-unit values after graph removal and replay.
            /// </summary>
            public void AssertAcceptedLosses()
            {
                SpaceCombatResult host = HostDriver.CommittedResult;
                SpaceCombatResult guest = GuestDriver.CommittedResult;
                ISceneNode[] hostDestroyed = host
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Select(result => result.DestroyedObject)
                    .OfType<ISceneNode>()
                    .ToArray();
                ISceneNode[] guestDestroyed = guest
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Select(result => result.DestroyedObject)
                    .OfType<ISceneNode>()
                    .ToArray();
                Assert.IsTrue(hostDestroyed.OfType<CapitalShip>().Any());
                Assert.IsTrue(hostDestroyed.OfType<Starfighter>().Any());
                Assert.IsTrue(hostDestroyed.OfType<Regiment>().Any());
                CollectionAssert.AreEquivalent(
                    hostDestroyed.Select(unit => unit.InstanceID),
                    guestDestroyed.Select(unit => unit.InstanceID)
                );
                foreach (ISceneNode destroyed in hostDestroyed)
                {
                    ISceneNode guestUnit = guestDestroyed.Single(unit =>
                        unit.InstanceID == destroyed.InstanceID
                    );
                    Assert.AreNotSame(destroyed, guestUnit);
                    Assert.IsNull(
                        HostSimulation.Game.GetSceneNodeByInstanceID<ISceneNode>(
                            destroyed.InstanceID
                        )
                    );
                    Assert.IsNull(
                        GuestSimulation.Game.GetSceneNodeByInstanceID<ISceneNode>(
                            destroyed.InstanceID
                        )
                    );
                }
                foreach (string faction in new[] { _hostFaction, _guestFaction })
                {
                    int expected = hostDestroyed
                        .Where(unit => unit.OwnerInstanceID == faction)
                        .Sum(unit =>
                            unit switch
                            {
                                CapitalShip ship => ship.UprisingDefense,
                                Starfighter fighter => fighter.UprisingDefense,
                                Regiment regiment => regiment.UprisingDefense,
                                _ => throw new InvalidOperationException(
                                    "Unexpected carried unit."
                                ),
                            }
                        );
                    Assert.AreEqual(
                        expected,
                        SpaceCombatAftermath
                            .CaptureLostMilitaryValues(host.Events, faction, null)
                            .FirstSide
                    );
                    Assert.AreEqual(
                        expected,
                        SpaceCombatAftermath
                            .CaptureLostMilitaryValues(guest.Events, faction, null)
                            .FirstSide
                    );
                }
            }

            /// <summary>
            /// Requires both production replay owners to retain the same final campaign graph.
            /// </summary>
            public void AssertSharedCampaign()
            {
                Assert.IsTrue(HostSimulation.Game.UseDeterministicRuntimeIdentifiers);
                Assert.IsTrue(GuestSimulation.Game.UseDeterministicRuntimeIdentifiers);
                Assert.AreEqual(HostSimulation.Game.IDCounter, GuestSimulation.Game.IDCounter);
                string host = MultiplayerSnapshotCodec.ComputeStateFingerprint(HostSimulation.Game);
                string guest = MultiplayerSnapshotCodec.ComputeStateFingerprint(
                    GuestSimulation.Game
                );
                Assert.AreEqual(host, guest, host == guest ? null : DescribeCampaignDifference());
            }

            /// <summary>
            /// Reports the first serialized model difference while retaining the complete fingerprint assertion.
            /// </summary>
            /// <returns>The independent peers' first differing XML region.</returns>
            private string DescribeCampaignDifference()
            {
                string host = Encoding.UTF8.GetString(
                    MultiplayerSnapshotCodec.Serialize(typeof(GameRoot), HostSimulation.Game)
                );
                string guest = Encoding.UTF8.GetString(
                    MultiplayerSnapshotCodec.Serialize(typeof(GameRoot), GuestSimulation.Game)
                );
                int index = 0;
                while (index < host.Length && index < guest.Length && host[index] == guest[index])
                    index++;
                int start = Math.Max(0, index - 160);
                return $"First serialized difference at {index}. Host: {host.Substring(start, Math.Min(420, host.Length - start))}; "
                    + $"guest: {guest.Substring(start, Math.Min(420, guest.Length - start))}";
            }

            /// <summary>
            /// Creates the same driver the coordinator creates after an accepted ordered human response.
            /// </summary>
            /// <param name="role">The participant whose campaign applied the request.</param>
            /// <param name="request">The ordered campaign request that was applied.</param>
            /// <param name="outcome">The local request execution outcome.</param>
            private void HandleApplied(
                MultiplayerRole role,
                PlayerRequest request,
                PlayerRequestOutcome outcome
            )
            {
                if (request is CompleteTacticalCombatRequest)
                {
                    CompletionActions++;
                    if (role == MultiplayerRole.Host)
                        HostCompletionOutcome = outcome;
                    return;
                }
                if (
                    !outcome.Accepted
                    || request is not (BeginTacticalCombatRequest or ResolveCombatRequest)
                )
                    return;
                bool host = role == MultiplayerRole.Host;
                GameSession simulation = host ? HostSimulation : GuestSimulation;
                SpaceCombatCommands commands = simulation.GetService<SpaceCombatCommands>();
                if (
                    commands.ActiveTacticalCombat == null
                    || ReferenceEquals(Driver(role)?.Session, commands.ActiveTacticalCombat)
                )
                    return;
                Driver(role)?.Release();
                MultiplayerTacticalDriver driver = new(
                    role,
                    _initialization,
                    commands.ActiveTacticalBattleID,
                    commands.ActiveTacticalCombat,
                    commands,
                    Turns(role),
                    host ? ToGuest.Enqueue : ToHost.Enqueue,
                    () => _now
                );
                if (host)
                    HostDriver = driver;
                else
                    GuestDriver = driver;
                if (host || !UseGuestRenderer)
                    driver.Prepare(TacticalCombatArrival.CreateFor(driver.Session, new Arrival()));
            }

            /// <summary>
            /// Releases connection callbacks before independent campaign sessions and result subscriptions.
            /// </summary>
            public void Dispose()
            {
                HostDriver?.Release();
                GuestDriver?.Release();
                Host.Dispose();
                Guest.Dispose();
                foreach (IDisposable observation in _observations)
                    observation.Dispose();
                HostSimulation.Dispose();
                GuestSimulation.Dispose();
            }

            /// <summary>
            /// Creates operational test carriers and squadrons in independent contested systems.
            /// </summary>
            /// <param name="hostFaction">The faction controlled by the authoritative host.</param>
            /// <param name="encounterCount">The number of independent contested systems to create.</param>
            /// <param name="station">Whether to include a defending battle station.</param>
            /// <param name="carriedRegiments">Whether each carrier holds a complete stationary regiment.</param>
            /// <returns>The campaign graph shared by both participants at admission.</returns>
            private static GameRoot CreateSource(
                string hostFaction,
                int encounterCount,
                bool station,
                bool carriedRegiments
            )
            {
                GameRoot game = TestGame.Create(
                    new GameSummary
                    {
                        Seed = 314159,
                        PlayerFactionID = hostFaction,
                        VictoryCondition = GameVictoryCondition.Conquest,
                    },
                    TacticalTestData.ConfigureCampaignRules(TestConfig.Create())
                );
                game.Metadata.CampaignID = Guid.NewGuid().ToString("N");
                game.SetGameSpeed(TickSpeed.Fast);
                game.Metadata.MultiplayerCampaign = new MultiplayerCampaignIdentity
                {
                    HostUserID = "host-user",
                    GuestUserID = "guest-user",
                    HostFactionID = hostFaction,
                    GuestFactionID = hostFaction == "FNALL1" ? "FNEMP1" : "FNALL1",
                };
                game.UseDeterministicRuntimeIdentifiers = true;
                PlanetSector sector = new()
                {
                    InstanceID = "combat-sector",
                    SectorType = PlanetSectorType.Core,
                };
                game.AttachNode(sector, game.Galaxy);
                foreach (string id in new[] { "FNALL1", "FNEMP1" })
                {
                    Faction faction = new() { InstanceID = id, HQInstanceID = "home-" + id };
                    faction.Settings.BattleLossLoyaltyDivisor =
                        TacticalTestData.BattleLossLoyaltyDivisor;
                    game.GetFactions().Add(faction);
                    game.SetFactionController(id, id + "-player", PlayerControllerType.Human);
                    Planet home = new()
                    {
                        InstanceID = "home-" + id,
                        OwnerInstanceID = id,
                        IsColonized = true,
                        IsHeadquarters = true,
                        PositionX = id == "FNALL1" ? -300 : 300,
                    };
                    home.SetPopularSupport(id, 100);
                    game.AttachNode(home, sector);
                }
                UnitFactory units = TacticalTestData.CreateUnitFactory(game.Config);
                for (int encounter = 0; encounter < encounterCount; encounter++)
                {
                    Planet planet = new()
                    {
                        InstanceID = "battle-" + encounter,
                        OwnerInstanceID = "FNALL1",
                        IsColonized = true,
                        PositionX = encounter * 20,
                    };
                    planet.SetPopularSupport("FNALL1", 100);
                    game.AttachNode(planet, sector);
                    foreach (string id in new[] { "FNALL1", "FNEMP1" })
                    {
                        Fleet fleet = EntityFactory.CreateFleet($"fleet-{encounter}-{id}", id);
                        game.AttachNode(fleet, planet);
                        CapitalShip carrier = units.Create<CapitalShip>(
                            id == "FNEMP1" ? "CSEM006" : "ALCS008",
                            id
                        );
                        carrier.InstanceID = fleet.InstanceID + "-carrier";
                        game.AttachNode(carrier, fleet);
                        for (int squadron = 0; squadron < 2; squadron++)
                        {
                            Starfighter fighter = units.Create<Starfighter>(
                                id == "FNEMP1" ? "SFEM01" : "SFAL02",
                                id
                            );
                            fighter.InstanceID = fleet.InstanceID + "-fighter-" + squadron;
                            game.AttachNode(fighter, carrier);
                        }
                        if (carriedRegiments)
                        {
                            Regiment regiment = units.Create<Regiment>(
                                id == "FNEMP1" ? "REEM001" : "REAL001",
                                id
                            );
                            regiment.InstanceID = fleet.InstanceID + "-regiment";
                            game.AttachNode(regiment, carrier);
                        }
                        if (station && id == "FNEMP1")
                        {
                            CapitalShip battleStation = units.Create<CapitalShip>(
                                TacticalTestData.StationTypeID,
                                id
                            );
                            battleStation.InstanceID = fleet.InstanceID + "-station";
                            game.AttachNode(battleStation, fleet);
                        }
                    }
                }
                return game;
            }
        }

        private sealed class Arrival : ITacticalCombatArrivalPresentation
        {
            /// <summary>
            /// Accepts pause presentation changes without requiring a renderer.
            /// </summary>
            /// <param name="active">Whether the pause strobe is active.</param>
            public void SetArrivalActive(bool active) { }

            /// <summary>
            /// Accepts a unit presentation reset without requiring a renderer.
            /// </summary>
            /// <param name="unitIndex">The index of the unit being reset.</param>
            public void ResetArrival(int unitIndex) { }

            /// <summary>
            /// Accepts an arrival transform without requiring a renderer.
            /// </summary>
            /// <param name="unitIndex">The index of the unit whose transform changed.</param>
            /// <param name="position">The unit's arrival position.</param>
            /// <param name="direction">The unit's arrival direction.</param>
            public void SetTransform(int unitIndex, Vector4 position, Vector4 direction) { }

            /// <summary>
            /// Accepts a unit presentation refresh without requiring a renderer.
            /// </summary>
            /// <param name="unitIndex">The index of the unit being refreshed.</param>
            public void Refresh(int unitIndex) { }
        }

        [Serializable]
        private sealed class CommitMetadata
        {
            public PlayerRequestKind kind;
        }
    }
}
