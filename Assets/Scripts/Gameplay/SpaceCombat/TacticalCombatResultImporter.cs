using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Applies tactical outcomes, including any automatic continuation of a manual encounter.
    /// </summary>
    internal sealed class TacticalCombatResultImporter
    {
        private readonly GameRoot _game;
        private readonly SpaceCombatQueries _queries;
        private readonly SpaceCombatEncounterResolver _encounters;
        private readonly SpaceCombatResultApplier _results;
        private readonly SpaceCombatFighterRecovery _fighters;
        private readonly SpaceCombatLossApplier _losses;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;

        /// <summary>
        /// Creates the tactical combat result importer for a campaign.
        /// </summary>
        /// <param name="game">The campaign containing the combatants.</param>
        /// <param name="queries">The active encounter and withdrawal queries.</param>
        /// <param name="encounters">Resolves continuing engagements.</param>
        /// <param name="results">Applies the combat results to the campaign.</param>
        /// <param name="fighters">Handles fighter losses and landing assignments.</param>
        /// <param name="losses">Applies damage and removes destroyed units.</param>
        /// <param name="blockadeTransitionResolver">Tracks changes to the blockade at the battle location.</param>
        internal TacticalCombatResultImporter(
            GameRoot game,
            SpaceCombatQueries queries,
            SpaceCombatEncounterResolver encounters,
            SpaceCombatResultApplier results,
            SpaceCombatFighterRecovery fighters,
            SpaceCombatLossApplier losses,
            BlockadeTransitionResolver blockadeTransitionResolver
        )
        {
            _game = game;
            _queries = queries;
            _encounters = encounters;
            _results = results;
            _fighters = fighters;
            _losses = losses;
            _blockadeTransitionResolver = blockadeTransitionResolver;
        }

        /// <summary>
        /// Applies captured tactical pools through the shared campaign loss and withdrawal boundary.
        /// </summary>
        /// <param name="decision">The campaign encounter being resolved.</param>
        /// <param name="attackingUnits">The attacking roster captured at deployment.</param>
        /// <param name="defendingUnits">The defending roster captured at deployment.</param>
        /// <param name="result">The completed encounter's result using local campaign references.</param>
        /// <param name="immediateResult">Whether surviving forces require automatic continuation.</param>
        /// <param name="recoveryMoves">The landings already validated for a network outcome.</param>
        /// <returns>The final campaign result including the events produced by combat.</returns>
        internal SpaceCombatResult Import(
            SpaceCombatDecision decision,
            List<CombatUnitSnapshot> attackingUnits,
            List<CombatUnitSnapshot> defendingUnits,
            SpaceCombatResult result,
            bool immediateResult,
            IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> recoveryMoves = null
        )
        {
            List<Fleet> attackers = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenders = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            Planet planet = _queries.ResolveCombatPlanet(decision);
            result.AttackerFleet = SpaceCombatQueries.GetRepresentativeFleet(attackers);
            result.DefenderFleet = SpaceCombatQueries.GetRepresentativeFleet(defenders);
            result.Planet = planet;
            result.PlanetOwnerInstanceID = planet.OwnerInstanceID;
            result.Tick = _game.CurrentTick;
            result.AttackingUnits = attackingUnits;
            result.DefendingUnits = defendingUnits;
            bool wasBlockaded = BlockadeQueries.IsBlockaded(_game, planet.InstanceID);
            List<GameResult> events = _fighters.ApplyFighterResults(result, recoveryMoves);
            HashSet<Starfighter> airborne = result
                .FighterRecovery.Where(recovery =>
                    recovery.Carrier == null
                    && (immediateResult || !planet.CanAcceptChild(recovery.Fighter))
                    && SpaceCombatQueries.IsActiveStarfighter(recovery.Fighter)
                )
                .Select(recovery => recovery.Fighter)
                .ToHashSet();
            HashSet<ISceneNode> launchCarriers = airborne
                .Select(fighter => fighter.GetParent())
                .ToHashSet();
            List<ShipDamageResult> deferredDestructions = result
                .ShipDamage.Where(damage =>
                    damage.HullAfter <= 0 && launchCarriers.Contains(damage.Ship)
                )
                .ToList();
            foreach (ShipDamageResult damage in deferredDestructions)
                damage.Ship.CurrentHullStrength = 0;
            events.AddRange(
                _losses.ApplyShipDamage(result.ShipDamage.Except(deferredDestructions), planet)
            );
            _losses.RemoveEmptyFleets(attackers, defenders);
            if (immediateResult)
                result = ResolveImmediateTacticalContinuation(
                    decision,
                    result,
                    wasBlockaded,
                    events,
                    airborne,
                    deferredDestructions
                );
            else
            {
                CompleteTacticalWithdrawals(
                    decision,
                    result,
                    attackers,
                    defenders,
                    airborne,
                    deferredDestructions,
                    wasBlockaded,
                    events
                );
            }
            result.AttackingUnits = attackingUnits;
            result.DefendingUnits = defendingUnits;
            RecordUnitOutcomes(result);
            result.IsTacticalCombat = true;
            _encounters.ClearCombatFlags(decision);
            return result;
        }

        /// <summary>
        /// Resolves both sides' withdrawals before destroying carriers that still have fighters in flight.
        /// </summary>
        /// <param name="decision">The factions participating in the encounter.</param>
        /// <param name="result">The tactical outcome to complete.</param>
        /// <param name="attackers">The attacking fleets.</param>
        /// <param name="defenders">The defending fleets.</param>
        /// <param name="airborne">The fighters that still need a landing site.</param>
        /// <param name="deferredDestructions">The carriers awaiting fighter recovery.</param>
        /// <param name="wasBlockaded">Whether the planet was blockaded before combat.</param>
        /// <param name="events">The campaign events already produced by this engagement.</param>
        private void CompleteTacticalWithdrawals(
            SpaceCombatDecision decision,
            SpaceCombatResult result,
            List<Fleet> attackers,
            List<Fleet> defenders,
            HashSet<Starfighter> airborne,
            IReadOnlyList<ShipDamageResult> deferredDestructions,
            bool wasBlockaded,
            List<GameResult> events
        )
        {
            Planet planet = result.Planet;
            HashSet<ISceneNode> departures = result.WithdrawnUnits.ToHashSet();
            SpaceCombatWithdrawalPlan attackerPlan = _queries.GetTacticalWithdrawalPlan(
                attackers,
                planet,
                decision.AttackerOwnerInstanceID,
                departures,
                result.FighterRecovery
            );
            SpaceCombatWithdrawalPlan defenderPlan = _queries.GetTacticalWithdrawalPlan(
                defenders,
                planet,
                decision.DefenderOwnerInstanceID,
                departures,
                result.FighterRecovery
            );
            _fighters.CompleteFighterWithdrawal(result, attackerPlan, events);
            _fighters.CompleteFighterWithdrawal(result, defenderPlan, events);
            if (
                _results.ApplyUnreservedTacticalWithdrawalLosses(
                    result,
                    attackerPlan,
                    defenderPlan,
                    events
                )
            )
                _losses.RemoveEmptyFleets(attackers, defenders);
            result.AttackerRetreatPlanetInstanceID = attackerPlan.GetRetreatPlanetInstanceID();
            result.DefenderRetreatPlanetInstanceID = defenderPlan.GetRetreatPlanetInstanceID();
            if (
                !attackerPlan.CanWithdraw
                && result.AttackerOutcome == SpaceCombatResult.SideOutcome.Withdrawn
            )
                result.AttackerOutcome = SpaceCombatResult.SideOutcome.Destroyed;
            if (
                !defenderPlan.CanWithdraw
                && result.DefenderOutcome == SpaceCombatResult.SideOutcome.Withdrawn
            )
                result.DefenderOutcome = SpaceCombatResult.SideOutcome.Destroyed;
            if (airborne.Count != 0)
            {
                _fighters.RecoverAirborneFighters(
                    result,
                    airborne,
                    attackers,
                    defenders,
                    attackerPlan,
                    defenderPlan,
                    events
                );
            }
            _fighters.RecordFinalFighterRecovery(result);
            if (deferredDestructions.Count != 0)
            {
                events.AddRange(_losses.ApplyShipDamage(deferredDestructions, planet));
                _losses.RemoveEmptyFleets(attackers, defenders);
            }
            result.Events = _results.CompleteCombatResult(
                result,
                attackerPlan,
                defenderPlan,
                wasBlockaded,
                events
            );
        }

        /// <summary>
        /// Applies final damage and destruction to the rosters captured before deployment.
        /// </summary>
        /// <param name="result">The completed encounter, including any automatic continuation.</param>
        private static void RecordUnitOutcomes(SpaceCombatResult result)
        {
            IEnumerable<ISceneNode> destroyed = result
                .Events.OfType<GameObjectDestroyedResult>()
                .Select(destruction => destruction.DestroyedObject)
                .OfType<ISceneNode>();
            IEnumerable<ISceneNode> damaged = result
                .ShipDamage.Where(damage => ShipRecoveryRules.HasRepairableDamage(damage.Ship))
                .Select(damage => (ISceneNode)damage.Ship)
                .Concat(
                    result
                        .FighterLosses.Where(loss =>
                            loss.SquadsAfter < loss.Fighter.MaxSquadronSize
                        )
                        .Select(loss => (ISceneNode)loss.Fighter)
                );
            CombatUnitSnapshot.RecordOutcomes(result.AttackingUnits, damaged, destroyed);
            CombatUnitSnapshot.RecordOutcomes(result.DefendingUnits, damaged, destroyed);
        }

        /// <summary>
        /// Imports the current losses before automatically resolving survivors through the shared encounter path.
        /// </summary>
        /// <param name="decision">The encounter being continued.</param>
        /// <param name="tactical">The already-applied tactical damage snapshot.</param>
        /// <param name="wasBlockaded">The blockade state before either resolution phase.</param>
        /// <param name="events">The events produced while importing tactical losses.</param>
        /// <param name="airborne">Squadrons that still need their final placement.</param>
        /// <param name="deferredDestructions">Destroyed launch carriers still holding campaign references to airborne fighters.</param>
        /// <returns>The single result spanning both resolution phases.</returns>
        private SpaceCombatResult ResolveImmediateTacticalContinuation(
            SpaceCombatDecision decision,
            SpaceCombatResult tactical,
            bool wasBlockaded,
            List<GameResult> events,
            HashSet<Starfighter> airborne,
            IReadOnlyList<ShipDamageResult> deferredDestructions
        )
        {
            SpaceCombatResult result = _encounters
                .ResolveAutomaticFleetEncounter(decision, airborne)
                .OfType<SpaceCombatResult>()
                .SingleOrDefault();
            List<Fleet> attackers = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenders = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            if (result == null)
            {
                result = tactical;
                _fighters.RecoverAirborneFighters(
                    result,
                    airborne,
                    attackers,
                    defenders,
                    null,
                    null,
                    events
                );
            }
            else
                MergeTacticalLosses(result, tactical);

            if (deferredDestructions.Count != 0)
            {
                events.AddRange(_losses.ApplyShipDamage(deferredDestructions, result.Planet));
                _losses.RemoveEmptyFleets(attackers, defenders);
            }
            _fighters.RecordFinalFighterRecovery(result);
            _encounters.UpdateCombatEncounterResultOutcomes(result, decision);

            result.Events = events
                .Concat(result.Events)
                .Where(resultEvent => resultEvent is not BlockadeChangedResult)
                .ToList();
            BlockadeChangedResult blockade = _blockadeTransitionResolver.Resolve(
                result.Planet,
                wasBlockaded
            );
            if (blockade != null)
                result.Events.Add(blockade);
            return result;
        }

        /// <summary>
        /// Retains original hull and squadron counts and participants lost before automatic continuation.
        /// </summary>
        /// <param name="result">The automatic continuation's result.</param>
        /// <param name="tactical">The previously imported tactical losses.</param>
        private static void MergeTacticalLosses(
            SpaceCombatResult result,
            SpaceCombatResult tactical
        )
        {
            Dictionary<CapitalShip, ShipDamageResult> ships = result.ShipDamage.ToDictionary(
                damage => damage.Ship
            );
            foreach (ShipDamageResult previous in tactical.ShipDamage)
                if (ships.TryGetValue(previous.Ship, out ShipDamageResult damage))
                {
                    damage.HullBefore = previous.HullBefore;
                    damage.ComponentDamage = MergeComponentChanges(
                        previous.ComponentDamage,
                        damage.ComponentDamage
                    );
                }
                else
                    result.ShipDamage.Add(previous);

            Dictionary<Starfighter, FighterLossResult> fighters = result.FighterLosses.ToDictionary(
                loss => loss.Fighter
            );
            foreach (FighterLossResult previous in tactical.FighterLosses)
                if (fighters.TryGetValue(previous.Fighter, out FighterLossResult loss))
                    loss.SquadsBefore = previous.SquadsBefore;
                else
                    result.FighterLosses.Add(previous);
        }

        /// <summary>
        /// Combines component states from both phases of a continued battle.
        /// </summary>
        /// <param name="first">The changes from tactical combat.</param>
        /// <param name="last">The changes from automatic continuation.</param>
        /// <returns>The latest condition reported for each part.</returns>
        private static ComponentDamageResult[] MergeComponentChanges(
            ComponentDamageResult[] first,
            ComponentDamageResult[] last
        )
        {
            if (first == null || last == null)
                return last ?? first;

            var byId = first.ToDictionary(change => change.ComponentID, StringComparer.Ordinal);
            foreach (ComponentDamageResult change in last)
                byId[change.ComponentID] = change;
            return byId.Values.ToArray();
        }
    }
}
