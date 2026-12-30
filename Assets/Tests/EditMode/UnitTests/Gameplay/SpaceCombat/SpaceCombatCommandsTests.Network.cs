using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tactical;
using Planet = global::Rebellion.Game.Galaxy.Planet;

namespace Rebellion.Tests.Gameplay
{
    public partial class SpaceCombatCommandsTests
    {
        private const string _networkBattleID = "812c65952335497dbe914570589edc44";

        [TestCase("FNEMP1")]
        [TestCase("FNALL1")]
        public void TrySubmitTacticalResponse_FirstHuman_RetainsDecisionWithoutStartingBattle(
            string factionID
        )
        {
            (_, SpaceCombatCommands commands, _) = CreateNetworkEncounter();

            Assert.IsTrue(
                commands.TrySubmitTacticalResponse(
                    factionID,
                    _networkBattleID,
                    42,
                    123,
                    out List<GameResult> results
                )
            );

            Assert.IsNull(results);
            Assert.IsNull(commands.ActiveTacticalCombat);
            Assert.IsNull(commands.ActiveTacticalBattleID);
            Assert.IsTrue(commands.TryGetPendingCombat(out PendingCombatResult pending));
            Assert.IsTrue(pending.RequiresBothResponses);
            Assert.IsTrue(
                pending.AttackerOwnerInstanceID == factionID
                    ? pending.AttackerHasResponded
                    : pending.DefenderHasResponded
            );
        }

        [Test]
        public void TrySubmitTacticalResponse_BothManual_UsesFirstEntryIdentityAndTwoCommanders()
        {
            (_, SpaceCombatCommands commands, _) = CreateNetworkEncounter();
            Assert.IsTrue(
                commands.TrySubmitTacticalResponse("FNALL1", _networkBattleID, 42, 123, out _)
            );

            Assert.IsTrue(
                commands.TrySubmitTacticalResponse(
                    "FNEMP1",
                    "5e62a708c5094e35ba5b197042ca0ff1",
                    99,
                    456,
                    out List<GameResult> results
                )
            );

            Assert.IsNull(results);
            Assert.AreEqual(_networkBattleID, commands.ActiveTacticalBattleID);
            TacticalCombatSession battle = commands.ActiveTacticalCombat;
            Assert.IsNotNull(battle);
            Assert.IsTrue(battle.IsSynchronized);
            Assert.IsFalse(battle.IsReplica);
            Assert.IsFalse(battle.GetSide(CombatSide.Attacker).IsAutomated);
            Assert.IsFalse(battle.GetSide(CombatSide.Defender).IsAutomated);
            Assert.IsTrue(commands.HasPendingDecision);
        }

        [TestCase("FNEMP1", true)]
        [TestCase("FNEMP1", false)]
        [TestCase("FNALL1", true)]
        [TestCase("FNALL1", false)]
        public void TrySubmitTacticalResponse_ManualAndAutomatic_AutoResolves(
            string manualFaction,
            bool manualFirst
        )
        {
            (_, SpaceCombatCommands commands, _) = CreateNetworkEncounter();
            string automaticFaction = manualFaction == "FNEMP1" ? "FNALL1" : "FNEMP1";
            List<GameResult> results;
            if (manualFirst)
            {
                Assert.IsTrue(
                    commands.TrySubmitTacticalResponse(
                        manualFaction,
                        _networkBattleID,
                        42,
                        123,
                        out results
                    )
                );
                Assert.IsNull(results);
                Assert.IsTrue(commands.TrySubmitResponse(automaticFaction, false, out results));
            }
            else
            {
                Assert.IsTrue(commands.TrySubmitResponse(automaticFaction, false, out results));
                Assert.IsNull(results);
                Assert.IsTrue(
                    commands.TrySubmitTacticalResponse(
                        manualFaction,
                        _networkBattleID,
                        42,
                        123,
                        out results
                    )
                );
            }

            Assert.IsNotEmpty(results);
            Assert.IsFalse(commands.HasPendingDecision);
            Assert.IsNull(commands.ActiveTacticalCombat);
        }

        [Test]
        public void ResolvePending_ActiveManualBattle_RejectsCompetingResolution()
        {
            (_, SpaceCombatCommands commands, _) = CreateNetworkEncounter();
            AdmitNetworkBattle(commands);

            Assert.Throws<InvalidOperationException>(() => commands.ResolvePending(true));
            Assert.Throws<InvalidOperationException>(() =>
                commands.ResolvePendingRetreat("FNEMP1")
            );
            Assert.IsFalse(commands.TrySubmitResponse("FNALL1", true, out _));
            Assert.AreEqual(_networkBattleID, commands.ActiveTacticalBattleID);
            Assert.IsTrue(commands.HasPendingDecision);
        }

        [Test]
        public void TryCompleteNetworkTacticalCombat_FinalOutcome_ImportsOnceAndPreservesEntryReport()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateNetworkEncounter();
            attacker.SublightEngine = new SublightEngine { ComponentID = "main-engine" };
            TacticalCombatSession battle = AdmitNetworkBattle(commands);
            CombatUnit combatant = battle.GetUnit(attacker.InstanceID);
            combatant.ApplyHullLoss(100);
            TacticalCombatDamage.ApplyComponentEvent(combatant, TacticalShipSystem.Engines, false);
            SpaceCombatCompletedResult outcome = FinishNetworkBattle(game, battle);
            Assert.AreEqual(1000, attacker.CurrentHullStrength);
            Assert.Zero(TacticalTestData.ComponentDamage(attacker, TacticalShipSystem.Engines));

            Assert.IsTrue(
                commands.TryCompleteNetworkTacticalCombat(
                    _networkBattleID,
                    outcome,
                    out List<GameResult> results
                )
            );

            SpaceCombatCompletedResult result = results
                .OfType<SpaceCombatCompletedResult>()
                .Single();
            ShipDamageResult damage = result.ShipDamage.Single(item => item.Ship == attacker);
            Assert.AreEqual(1000, damage.HullBefore);
            Assert.AreEqual(
                outcome
                    .ShipDamage.Single(item => item.ShipInstanceID == attacker.InstanceID)
                    .HullAfter,
                damage.HullAfter
            );
            Assert.AreEqual(damage.HullAfter, attacker.CurrentHullStrength);
            Assert.AreEqual(
                1,
                TacticalTestData.ComponentDamage(attacker, TacticalShipSystem.Engines)
            );
            Assert.IsFalse(commands.HasPendingDecision);
            Assert.IsNull(commands.ActiveTacticalCombat);
            Assert.IsNull(commands.ActiveTacticalBattleID);
            Assert.AreSame(
                attacker,
                game.GetSceneNodeByInstanceID<CapitalShip>(attacker.InstanceID)
            );
            Assert.IsFalse(
                commands.TryCompleteNetworkTacticalCombat(_networkBattleID, outcome, out _)
            );
        }

        [Test]
        public void TryCompleteNetworkTacticalCombat_StrandedCarrier_LosesEmbarkedSquadron()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip carrier) =
                CreateNetworkEncounter();
            CreatePlanet(game, "network-home", "FNEMP1");
            carrier.ClearPrimaryWeaponDamage();
            carrier.StarfighterCapacity = 1;
            Starfighter fighter = TacticalTestData.CreateFighter();
            fighter.InstanceID = "departing-fighter";
            fighter.OwnerInstanceID = carrier.OwnerInstanceID;
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
            fighter.Hyperdrive = 0;
            game.AttachNode(fighter, carrier);
            TacticalCombatSession battle = AdmitNetworkBattle(commands);
            Assert.IsTrue(battle.BeginWithdrawal(battle.PlayerSide));
            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);
            SpaceCombatCompletedResult outcome = battle.CaptureSynchronizedResult();
            Assert.AreEqual(carrier.InstanceID, outcome.FighterRecovery.Single().CarrierInstanceID);
            Assert.That(outcome.WithdrawnUnitInstanceIDs, Does.Contain(fighter.InstanceID));
            string driveId = carrier.Hyperdrives.Single().ComponentID;
            outcome
                .ShipDamage.Single(damage => damage.ShipInstanceID == carrier.InstanceID)
                .ComponentDamage.Single(component => component.ComponentID == driveId)
                .CurrentHealth = 0;

            Assert.IsTrue(
                commands.TryCompleteNetworkTacticalCombat(
                    _networkBattleID,
                    outcome,
                    out List<GameResult> results
                )
            );

            SpaceCombatCompletedResult result = results
                .OfType<SpaceCombatCompletedResult>()
                .Single();
            Assert.AreEqual(
                SpaceCombatCompletedResult.SideOutcome.Destroyed,
                result.GetOutcome(battle.PlayerSide)
            );
            Assert.IsEmpty(result.WithdrawnUnits);
            Assert.IsEmpty(result.WithdrawnUnitInstanceIDs);
            Assert.Zero(result.FighterLosses.Single().SquadsAfter);
            Assert.IsNull(result.FighterRecovery.Single().CarrierInstanceID);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(carrier.InstanceID));
            CollectionAssert.AreEquivalent(
                new object[] { carrier, fighter },
                results.OfType<UnitDestroyedResult>().Select(item => item.DestroyedObject)
            );
        }

        [TestCase("missing")]
        [TestCase("duplicate")]
        [TestCase("unknown")]
        [TestCase("hull")]
        [TestCase("components")]
        [TestCase("squadron")]
        [TestCase("carrier")]
        [TestCase("battle")]
        public void TryCompleteNetworkTacticalCombat_InvalidOutcome_RejectsBeforeCampaignMutation(
            string invalidField
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateNetworkEncounter();
            CreateDeploymentFighter(
                game,
                attacker.GetParentOfType<Planet>(),
                "FNEMP1",
                "network-fighter",
                "SFEM01"
            );
            TacticalCombatSession battle = AdmitNetworkBattle(commands);
            SpaceCombatCompletedResult outcome = FinishNetworkBattle(game, battle);
            string battleID = _networkBattleID;
            switch (invalidField)
            {
                case "missing":
                    outcome.ShipDamage = outcome.ShipDamage.Take(1).ToList();
                    break;
                case "duplicate":
                    outcome.ShipDamage[1].ShipInstanceID = outcome.ShipDamage[0].ShipInstanceID;
                    break;
                case "unknown":
                    outcome.ShipDamage[0].ShipInstanceID = "another-encounter-ship";
                    break;
                case "hull":
                    outcome.ShipDamage[0].HullAfter = int.MaxValue;
                    break;
                case "components":
                    outcome.ShipDamage[0].ComponentDamage[0].CurrentHealth = -1;
                    break;
                case "squadron":
                    outcome.FighterLosses[0].SquadsAfter = int.MaxValue;
                    break;
                case "carrier":
                    outcome.FighterRecovery[0].CarrierInstanceID = battle
                        .Units.Single(unit =>
                            game.NodesByInstanceID[unit.InstanceID] is CapitalShip ship
                            && ship.OwnerInstanceID == "FNALL1"
                        )
                        .InstanceID;
                    break;
                case "battle":
                    battleID = "a381ad6c94af496fb8981cd8315bfe88";
                    break;
            }

            Assert.IsFalse(commands.TryCompleteNetworkTacticalCombat(battleID, outcome, out _));

            Assert.AreEqual(1000, attacker.CurrentHullStrength);
            Assert.AreSame(
                attacker,
                game.GetSceneNodeByInstanceID<CapitalShip>(attacker.InstanceID)
            );
            Assert.IsTrue(commands.HasPendingDecision);
            Assert.AreSame(battle, commands.ActiveTacticalCombat);
            Assert.AreEqual(
                12,
                game.GetSceneNodeByInstanceID<Starfighter>("network-fighter").CurrentSquadronSize
            );
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void TryCompleteNetworkTacticalCombat_UnavailableCarrier_RejectsBeforeApplyingSquadronLoss(
            bool carrierDestroyed,
            bool carrierStranded
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateNetworkEncounter();
            attacker.StarfighterCapacity = carrierDestroyed ? 1 : 0;
            Planet planet = attacker.GetParentOfType<Planet>();
            CreateDeploymentFighter(game, planet, "FNEMP1", "landing-fighter", "SFEM01");
            Starfighter fighter = game.GetSceneNodeByInstanceID<Starfighter>("landing-fighter");
            if (carrierStranded)
            {
                CreatePlanet(game, "network-home", "FNEMP1");
                fighter.Hyperdrive = 60;
            }
            TacticalCombatSession battle = AdmitNetworkBattle(commands);
            SpaceCombatCompletedResult outcome;
            if (carrierStranded)
            {
                Assert.IsTrue(battle.BeginWithdrawal(battle.PlayerSide));
                for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                    battle.Advance(50);
                Assert.IsTrue(battle.IsComplete);
                outcome = battle.CaptureSynchronizedResult();
                Assert.That(outcome.WithdrawnUnitInstanceIDs, Does.Contain(attacker.InstanceID));
                Assert.That(outcome.WithdrawnUnitInstanceIDs, Does.Contain(fighter.InstanceID));
                string driveId = attacker.Hyperdrives.Single().ComponentID;
                outcome
                    .ShipDamage.Single(row => row.ShipInstanceID == attacker.InstanceID)
                    .ComponentDamage.Single(component => component.ComponentID == driveId)
                    .CurrentHealth = 0;
            }
            else
            {
                outcome = FinishNetworkBattle(game, battle);
            }
            var landing = outcome.FighterLosses.Single(row =>
                row.FighterInstanceID == fighter.InstanceID
            );
            landing.SquadsAfter = 11;
            outcome
                .FighterRecovery.Single(row => row.FighterInstanceID == fighter.InstanceID)
                .CarrierInstanceID = attacker.InstanceID;
            if (carrierDestroyed)
                outcome
                    .ShipDamage.Single(row => row.ShipInstanceID == attacker.InstanceID)
                    .HullAfter = 0;

            Assert.IsFalse(
                commands.TryCompleteNetworkTacticalCombat(_networkBattleID, outcome, out _)
            );
            Assert.AreEqual(12, fighter.CurrentSquadronSize);
            Assert.AreEqual(1000, attacker.CurrentHullStrength);
            Assert.IsTrue(commands.HasPendingDecision);
            Assert.AreSame(planet, fighter.GetParent());
        }

        /// <summary>
        /// Binds both human commanders to the existing content-backed pending encounter.
        /// </summary>
        /// <returns>The campaign, command owner, and Empire ship.</returns>
        private (
            GameRoot Game,
            SpaceCombatCommands Commands,
            CapitalShip Attacker
        ) CreateNetworkEncounter()
        {
            var encounter = CreateTacticalEncounter();
            encounter.Game.Metadata.MultiplayerCampaign = new MultiplayerCampaignIdentity
            {
                HostUserID = "host-user",
                GuestUserID = "guest-user",
                HostFactionID = "FNEMP1",
                GuestFactionID = "FNALL1",
            };
            encounter.Game.LocalPlayerFactionID = "FNEMP1";
            encounter.Game.SetFactionController("FNALL1", "guest", PlayerControllerType.Human);
            return encounter;
        }

        /// <summary>
        /// Admits both explicit manual preferences before accessing the authoritative encounter.
        /// </summary>
        /// <param name="commands">The pending campaign combat owner.</param>
        /// <returns>The authoritative battle.</returns>
        private static TacticalCombatSession AdmitNetworkBattle(SpaceCombatCommands commands)
        {
            Assert.IsTrue(
                commands.TrySubmitTacticalResponse("FNEMP1", _networkBattleID, 42, 123, out _)
            );
            Assert.IsTrue(
                commands.TrySubmitTacticalResponse("FNALL1", _networkBattleID, 99, 456, out _)
            );
            Assert.IsNotNull(commands.ActiveTacticalCombat);
            return commands.ActiveTacticalCombat;
        }

        /// <summary>
        /// Runs actual weapon and terminal phases before capturing the authoritative outcome.
        /// </summary>
        /// <param name="game">The campaign containing the admitted participants.</param>
        /// <param name="battle">The admitted authoritative encounter.</param>
        /// <returns>The completed encounter's detached outcome.</returns>
        private static SpaceCombatCompletedResult FinishNetworkBattle(
            GameRoot game,
            TacticalCombatSession battle
        )
        {
            CombatUnit target = battle.Units.Single(unit =>
                game.NodesByInstanceID[unit.InstanceID] is CapitalShip ship
                && ship.OwnerInstanceID == "FNALL1"
            );
            CombatUnit attacker = battle.Units.Single(unit =>
                game.NodesByInstanceID[unit.InstanceID] is CapitalShip ship
                && ship.OwnerInstanceID == "FNEMP1"
            );
            battle.SetTarget(battle.GetRequestedGroup(attacker), target);
            for (int frame = 0; frame < 12000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(
                battle.IsComplete,
                "The authoritative encounter must finish through normal combat."
            );
            return battle.CaptureSynchronizedResult();
        }
    }
}
