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
    /// Commits campaign damage, withdrawals and blockade changes in encounter order.
    /// </summary>
    internal sealed class SpaceCombatResultApplier
    {
        private readonly GameRoot _game;
        private readonly MovementCommands _movement;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;
        private readonly SpaceCombatFighterRecovery _fighters;
        private readonly SpaceCombatLossApplier _losses;

        /// <summary>
        /// Creates the space combat result applier for a campaign.
        /// </summary>
        /// <param name="game">The campaign containing the combatants.</param>
        /// <param name="movement">Movement operations for combat survivors.</param>
        /// <param name="blockadeTransitionResolver">Tracks changes to the blockade at the battle location.</param>
        /// <param name="fighters">Handles fighter losses and landing assignments.</param>
        /// <param name="losses">Applies damage and removes destroyed units.</param>
        internal SpaceCombatResultApplier(
            GameRoot game,
            MovementCommands movement,
            BlockadeTransitionResolver blockadeTransitionResolver,
            SpaceCombatFighterRecovery fighters,
            SpaceCombatLossApplier losses
        )
        {
            _game = game;
            _movement = movement;
            _blockadeTransitionResolver = blockadeTransitionResolver;
            _fighters = fighters;
            _losses = losses;
        }

        /// <summary>
        /// Applies a space combat result to the game world: updates hull strength, removes
        /// destroyed ships and depleted fighter squadrons, cleans up empty fleets.
        /// </summary>
        /// <param name="result">The combat result to apply.</param>
        /// <param name="attackerFleets">The attacking fleets to clean up.</param>
        /// <param name="defenderFleets">The defending fleets to clean up.</param>
        /// <param name="attackerWithdrawalPlan">The attacking side's reserved withdrawal.</param>
        /// <param name="defenderWithdrawalPlan">The defending side's reserved withdrawal.</param>
        /// <param name="airborne">Squadrons continuing an interactive battle.</param>
        /// <returns>Events generated from ship damage and destruction.</returns>
        internal List<GameResult> ApplyCombatResult(
            SpaceCombatResult result,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets,
            SpaceCombatWithdrawalPlan attackerWithdrawalPlan,
            SpaceCombatWithdrawalPlan defenderWithdrawalPlan,
            ISet<Starfighter> airborne = null
        )
        {
            bool wasBlockaded = BlockadeQueries.IsBlockaded(_game, result.Planet);
            List<GameResult> events = _fighters.ApplyFighterResults(result);
            _fighters.CompleteFighterWithdrawal(result, attackerWithdrawalPlan, events);
            _fighters.CompleteFighterWithdrawal(result, defenderWithdrawalPlan, events);
            if (airborne is { Count: > 0 })
            {
                HashSet<Starfighter> displaced = airborne.ToHashSet();
                displaced.UnionWith(
                    result
                        .ShipDamage.Where(damage => damage.Ship != null && damage.HullAfter <= 0)
                        .SelectMany(damage => damage.Ship.GetEmbarkedUnits<Starfighter>())
                );
                _fighters.RecoverAirborneFighters(
                    result,
                    displaced,
                    attackerFleets,
                    defenderFleets,
                    attackerWithdrawalPlan,
                    defenderWithdrawalPlan,
                    events
                );
            }
            else
                events.AddRange(
                    _fighters.RecoverFightersFromDestroyedCarriers(
                        result,
                        attackerFleets,
                        defenderFleets
                    )
                );
            events.AddRange(ApplyShipResults(result, attackerFleets, defenderFleets));
            return CompleteCombatResult(
                result,
                attackerWithdrawalPlan,
                defenderWithdrawalPlan,
                wasBlockaded,
                events
            );
        }

        /// <summary>
        /// Commits the campaign losses for tactical departures with no strategic destination.
        /// </summary>
        /// <param name="result">The result whose departures must match the reserved routes.</param>
        /// <param name="attackerPlan">The surviving attacking withdrawal routes.</param>
        /// <param name="defenderPlan">The surviving defending withdrawal routes.</param>
        /// <param name="events">The committed combat events receiving these losses.</param>
        /// <returns>True when at least one destroyed ship can leave an empty fleet behind.</returns>
        internal bool ApplyUnreservedTacticalWithdrawalLosses(
            SpaceCombatResult result,
            SpaceCombatWithdrawalPlan attackerPlan,
            SpaceCombatWithdrawalPlan defenderPlan,
            List<GameResult> events
        )
        {
            HashSet<ISceneNode> unreserved = result
                .WithdrawnUnits.Where(unit =>
                    !attackerPlan.Contains(unit) && !defenderPlan.Contains(unit)
                )
                .ToHashSet();
            if (unreserved.Count == 0)
                return false;

            result.WithdrawnUnits.RemoveAll(unreserved.Contains);
            HashSet<string> unreservedIDs = unreserved.Select(unit => unit.InstanceID).ToHashSet();
            result.WithdrawnUnitInstanceIDs.RemoveAll(unreservedIDs.Contains);
            List<FighterLossResult> fighters = unreserved
                .OfType<Starfighter>()
                .Where(fighter => fighter.CurrentSquadronSize > 0)
                .Select(fighter =>
                    SpaceCombatWithdrawalResolver.RecordDestroyedFighter(result, fighter)
                )
                .ToList();
            if (fighters.Count != 0)
                events.AddRange(_losses.ApplyFighterSquadronLosses(fighters, result.Planet));
            List<ShipDamageResult> ships = unreserved
                .OfType<CapitalShip>()
                .Where(ship => ship.CurrentHullStrength > 0)
                .Select(ship => SpaceCombatWithdrawalResolver.RecordDestroyedShip(result, ship))
                .ToList();
            if (ships.Count != 0)
                events.AddRange(
                    _losses.ApplyShipDamage(ships, result.Planet, useCurrentHull: true)
                );
            return ships.Count != 0;
        }

        /// <summary>
        /// Applies fleet departures and blockade transitions, then records destroyed-unit outcomes.
        /// </summary>
        /// <param name="result">The combat result receiving final unit outcomes.</param>
        /// <param name="attackerWithdrawalPlan">The attacking side's reserved withdrawal.</param>
        /// <param name="defenderWithdrawalPlan">The defending side's reserved withdrawal.</param>
        /// <param name="wasBlockaded">Whether the combat planet was blockaded before unit results were committed.</param>
        /// <param name="events">The committed unit events receiving departure and blockade events.</param>
        /// <returns>The complete combat event collection.</returns>
        internal List<GameResult> CompleteCombatResult(
            SpaceCombatResult result,
            SpaceCombatWithdrawalPlan attackerWithdrawalPlan,
            SpaceCombatWithdrawalPlan defenderWithdrawalPlan,
            bool wasBlockaded,
            List<GameResult> events
        )
        {
            BlockadeChangedResult blockade = _blockadeTransitionResolver.Resolve(
                result.Planet,
                wasBlockaded
            );
            if (blockade != null)
                events.Add(blockade);
            CompleteFleetWithdrawal(attackerWithdrawalPlan, events);
            CompleteFleetWithdrawal(defenderWithdrawalPlan, events);

            List<ISceneNode> destroyedUnits = events
                .OfType<GameObjectDestroyedResult>()
                .Select(destruction => destruction.DestroyedObject)
                .OfType<ISceneNode>()
                .ToList();
            IEnumerable<CapitalShip> damagedComponents = result
                .ShipDamage.Where(damage => damage.ComponentDamage is { Length: > 0 })
                .Select(damage => damage.Ship);
            CombatUnitSnapshot.RecordOutcomes(
                result.AttackingUnits,
                damagedComponents,
                destroyedUnits
            );
            CombatUnitSnapshot.RecordOutcomes(
                result.DefendingUnits,
                damagedComponents,
                destroyedUnits
            );
            return events;
        }

        /// <summary>
        /// Commits capital-ship hull and component state and removes fleets left without survivors.
        /// </summary>
        /// <param name="result">The combat result containing final ship damage.</param>
        /// <param name="attackerFleets">The attacking fleets to clean up.</param>
        /// <param name="defenderFleets">The defending fleets to clean up.</param>
        /// <returns>The ship damage and destruction events.</returns>
        private List<GameResult> ApplyShipResults(
            SpaceCombatResult result,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets
        )
        {
            List<GameResult> events = _losses.ApplyShipDamage(result.ShipDamage, result.Planet);
            _losses.RemoveEmptyFleets(attackerFleets, defenderFleets);
            return events;
        }

        /// <summary>
        /// Moves withdrawing fleets to their reserved planets.
        /// </summary>
        /// <param name="plan">The reserved withdrawal plan.</param>
        /// <param name="results">The combat event collection receiving blockade transitions.</param>
        private void CompleteFleetWithdrawal(
            SpaceCombatWithdrawalPlan plan,
            ICollection<GameResult> results
        )
        {
            foreach (KeyValuePair<Fleet, Planet> assignment in plan.FleetDestinations)
            {
                Fleet fleet = assignment.Key;
                List<CapitalShip> escapingShips = fleet
                    .GetChildren<CapitalShip>()
                    .Where(ship => plan.Contains(ship))
                    .ToList();
                if (escapingShips.Count != fleet.GetChildren<CapitalShip>().Count)
                    fleet =
                        new FleetComposition(_game).CreateFleet(
                            escapingShips,
                            fleet.GetOwnerInstanceID()
                        )
                        ?? throw new InvalidOperationException(
                            "The withdrawing ships could not form a fleet."
                        );
                Planet originalPlanet = fleet.GetParentOfType<Planet>();
                if (
                    !_movement.TryRequestMoveWithImmediateBlockadeResults(
                        fleet,
                        assignment.Value,
                        results
                    )
                )
                    continue;

                if (
                    (
                        fleet.Order?.OrderType == FleetOrderType.Attack
                        || fleet.Order?.OrderType == FleetOrderType.Engage
                    )
                    && fleet.Order.TargetPlanetId == originalPlanet?.InstanceID
                )
                    fleet.Order = null;
            }
        }
    }
}
