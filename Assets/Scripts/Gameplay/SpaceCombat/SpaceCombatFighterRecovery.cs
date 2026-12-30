using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Plans landings and recovers displaced, withdrawing and airborne fighters.
    /// </summary>
    internal sealed class SpaceCombatFighterRecovery
    {
        private readonly GameRoot _game;
        private readonly MovementCommands _movement;
        private readonly SpaceCombatLossApplier _losses;

        /// <summary>
        /// Creates the space combat fighter recovery for a campaign.
        /// </summary>
        /// <param name="game">The campaign containing the combatants.</param>
        /// <param name="movement">Movement operations for combat survivors.</param>
        /// <param name="losses">Applies damage and removes destroyed units.</param>
        internal SpaceCombatFighterRecovery(
            GameRoot game,
            MovementCommands movement,
            SpaceCombatLossApplier losses
        )
        {
            _game = game;
            _movement = movement;
            _losses = losses;
        }

        /// <summary>
        /// Commits fighter counts and final carrier assignments before departure destinations are applied.
        /// </summary>
        /// <param name="result">The combat result containing fighter losses and recovery assignments.</param>
        /// <param name="recoveryMoves">The landings already validated for a network outcome.</param>
        /// <returns>The fighter destruction and placement results.</returns>
        internal List<GameResult> ApplyFighterResults(
            SpaceCombatResult result,
            IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> recoveryMoves = null
        )
        {
            recoveryMoves ??= PlanFighterRecovery(result, result.Planet);
            List<GameResult> events = _losses.ApplyFighterSquadronLosses(
                result.FighterLosses,
                result.Planet
            );
            events.AddRange(_movement.RecoverStarfighters(recoveryMoves));
            return events;
        }

        /// <summary>
        /// Validates all fighter landings before either losses or parent changes are committed.
        /// </summary>
        /// <param name="result">The pending battle result.</param>
        /// <param name="planet">The campaign planet holding the battle.</param>
        /// <returns>The ordered parent changes.</returns>
        internal static IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> PlanFighterRecovery(
            SpaceCombatResult result,
            Planet planet
        ) =>
            StarfighterRecoveryPlanner.Plan(
                planet,
                result
                    .FighterRecovery.Where(recovery =>
                        planet == null
                        || recovery?.Fighter == null
                        || recovery.Carrier != null
                        || !MovementRules.HasStarfighterOwnerConflict(
                            recovery.Fighter,
                            planet,
                            planet
                        )
                    )
                    .ToList(),
                result.FighterLosses,
                result.ShipDamage
            );

        /// <summary>
        /// Moves withdrawn fighters to their reserved destinations after losses are applied.
        /// </summary>
        /// <param name="result">The encounter result receiving any failed departures.</param>
        /// <param name="plan">The reserved withdrawal plan.</param>
        /// <param name="events">The committed combat events.</param>
        internal void CompleteFighterWithdrawal(
            SpaceCombatResult result,
            SpaceCombatWithdrawalPlan plan,
            List<GameResult> events
        )
        {
            List<FighterLossResult> failed = null;
            foreach (
                KeyValuePair<Starfighter, ContainerNode> assignment in plan.FighterDestinations
            )
            {
                if (!_movement.TryRequestMove(assignment.Key, assignment.Value))
                    (failed ??= new()).Add(
                        SpaceCombatWithdrawalResolver.RecordDestroyedFighter(result, assignment.Key)
                    );
            }
            if (failed != null)
            {
                foreach (FighterLossResult loss in failed)
                {
                    plan.RemoveFighterDestination(loss.Fighter);
                    result.WithdrawnUnits.Remove(loss.Fighter);
                    result.WithdrawnUnitInstanceIDs.Remove(loss.Fighter.InstanceID);
                }
                events.AddRange(_losses.ApplyFighterSquadronLosses(failed, result.Planet));
            }

            _movement.ApplyStarfighterCarrierAssignments(plan.FighterRecoveryAssignments);
        }

        /// <summary>
        /// Places airborne survivors after withdrawals and before removing destroyed ships.
        /// </summary>
        /// <param name="result">The result receiving any unrecoverable squadron losses.</param>
        /// <param name="airborne">The squadrons that require final placement.</param>
        /// <param name="attackers">The attacking fleets.</param>
        /// <param name="defenders">The defending fleets.</param>
        /// <param name="attackerPlan">The attacking withdrawal plan when available.</param>
        /// <param name="defenderPlan">The defending withdrawal plan when available.</param>
        /// <param name="events">The combat events receiving the carrier placements.</param>
        internal void RecoverAirborneFighters(
            SpaceCombatResult result,
            ISet<Starfighter> airborne,
            IReadOnlyList<Fleet> attackers,
            IReadOnlyList<Fleet> defenders,
            SpaceCombatWithdrawalPlan attackerPlan,
            SpaceCombatWithdrawalPlan defenderPlan,
            List<GameResult> events
        )
        {
            if (airborne == null || airborne.Count == 0)
                return;
            Planet planet = result.Planet;
            var airborneByOwner = airborne
                .Where(fighter =>
                {
                    if (
                        !SpaceCombatQueries.IsActiveStarfighter(fighter)
                        || attackerPlan?.FighterRecoveryAssignments.ContainsKey(fighter) == true
                        || defenderPlan?.FighterRecoveryAssignments.ContainsKey(fighter) == true
                    )
                        return false;

                    if (fighter.GetParent() != null)
                        return true;

                    GameLogger.Warning(
                        $"Airborne squadron '{fighter.InstanceID}' has no host for combat recovery."
                    );
                    return false;
                })
                .ToLookup(fighter => fighter.OwnerInstanceID);
            if (airborneByOwner.Count == 0)
                return;

            HashSet<CapitalShip> destroyed = result
                .ShipDamage.Where(damage => damage.HullAfter <= 0)
                .Select(damage => damage.Ship)
                .ToHashSet();
            var carriersByOwner = attackers
                .Concat(defenders)
                .Where(fleet => fleet.Movement == null && fleet.GetParentOfType<Planet>() == planet)
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Where(ship =>
                    !destroyed.Contains(ship)
                    && attackerPlan?.Contains(ship) != true
                    && defenderPlan?.Contains(ship) != true
                )
                .ToLookup(ship => ship.OwnerInstanceID);
            List<FighterRecoveryResult> landings = new();
            List<FighterLossResult> losses = new();
            foreach (var side in airborneByOwner)
            {
                List<CapitalShip> carriers = carriersByOwner[side.Key].Distinct().ToList();
                Dictionary<CapitalShip, int> freeBays = carriers.ToDictionary(
                    carrier => carrier,
                    carrier => carrier.GetExcessStarfighterCapacity()
                );
                foreach (Starfighter fighter in side)
                    if (fighter.GetParent() is CapitalShip carrier && freeBays.ContainsKey(carrier))
                        freeBays[carrier]++;

                foreach (
                    Starfighter fighter in side.OrderBy(fighter =>
                        fighter.GetOperationalHyperdrive() > 0
                    )
                )
                {
                    CapitalShip carrier = fighter.GetParent() as CapitalShip;
                    if (carrier == null || freeBays.GetValueOrDefault(carrier) <= 0)
                        carrier = carriers.FirstOrDefault(candidate => freeBays[candidate] > 0);
                    if (carrier != null)
                        freeBays[carrier]--;
                    if (carrier != null || planet.CanAcceptChild(fighter))
                        landings.Add(
                            new FighterRecoveryResult { Fighter = fighter, Carrier = carrier }
                        );
                    else if (
                        fighter.GetOperationalHyperdrive() <= 0
                        || !_movement.TryEvacuateToNearestFriendlyPlanet(
                            fighter,
                            events,
                            leaveOriginPlanet: true,
                            noDestinationLogLevel: GameLogger.LogLevel.Debug
                        )
                    )
                        losses.Add(
                            new FighterLossResult
                            {
                                Fighter = fighter,
                                SquadsBefore = fighter.CurrentSquadronSize,
                                SquadsAfter = 0,
                            }
                        );
                }
            }
            foreach (FighterLossResult loss in losses)
            {
                result.WithdrawnUnits.Remove(loss.Fighter);
                result.WithdrawnUnitInstanceIDs.Remove(loss.Fighter.InstanceID);
                FighterLossResult recorded = result.FighterLosses.FirstOrDefault(item =>
                    item.Fighter == loss.Fighter
                );
                if (recorded == null)
                    result.FighterLosses.Add(loss);
                else
                    recorded.SquadsAfter = 0;
            }
            events.AddRange(_losses.ApplyFighterSquadronLosses(losses, planet));
            events.AddRange(_movement.RecoverStarfighters(planet, landings));
        }

        /// <summary>
        /// Records the carriers that actually hold the surviving squadrons at the end of combat.
        /// </summary>
        /// <param name="result">The result spanning the tactical battle and its automatic continuation.</param>
        internal void RecordFinalFighterRecovery(SpaceCombatResult result)
        {
            HashSet<Starfighter> independentDepartures = result
                .FighterRecovery.Where(recovery => recovery.DepartedIndependently)
                .Select(recovery => recovery.Fighter)
                .ToHashSet();
            result.FighterRecovery.Clear();
            foreach (FighterLossResult loss in result.FighterLosses)
            {
                Starfighter fighter = loss.Fighter;
                CapitalShip carrier = null;
                if (
                    loss.SquadsAfter > 0
                    && ReferenceEquals(
                        _game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID),
                        fighter
                    )
                )
                {
                    CapitalShip parent = fighter.GetParent() as CapitalShip;
                    if (
                        parent != null
                        && ReferenceEquals(
                            _game.GetSceneNodeByInstanceID<CapitalShip>(parent.InstanceID),
                            parent
                        )
                    )
                        carrier = parent;
                }
                result.FighterRecovery.Add(
                    new FighterRecoveryResult
                    {
                        Fighter = fighter,
                        FighterInstanceID = fighter.InstanceID,
                        Carrier = carrier,
                        CarrierInstanceID = carrier?.InstanceID,
                        DepartedIndependently = independentDepartures.Contains(fighter),
                    }
                );
            }
        }

        /// <summary>
        /// Moves surviving fighter squadrons away from carriers that combat destroyed before those
        /// carrier subtrees are removed. Surviving fleets supply berths first, then a victorious
        /// squadron can land on its own planet or evacuate to another friendly planet.
        /// </summary>
        /// <param name="result">The combat result whose losses identify destroyed carriers.</param>
        /// <param name="attackerFleets">The attacking fleets that participated.</param>
        /// <param name="defenderFleets">The defending fleets that participated.</param>
        /// <returns>Movement and destruction events produced while settling displaced squadrons.</returns>
        internal List<GameResult> RecoverFightersFromDestroyedCarriers(
            SpaceCombatResult result,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets
        )
        {
            HashSet<CapitalShip> destroyedCarriers = result
                .ShipDamage.Where(damage => damage?.Ship != null && damage.HullAfter <= 0)
                .Select(damage => damage.Ship)
                .ToHashSet();
            if (destroyedCarriers.Count == 0)
                return new List<GameResult>();

            List<GameResult> events = new List<GameResult>();
            List<FighterLossResult> unrecoverableLosses = new List<FighterLossResult>();
            RecoverFightersFromDestroyedCarriers(
                attackerFleets,
                destroyedCarriers,
                result.DefenderOutcome == SpaceCombatResult.SideOutcome.Active,
                result.AttackerOutcome == SpaceCombatResult.SideOutcome.Active
                    ? result.Planet
                    : null,
                unrecoverableLosses,
                events
            );
            RecoverFightersFromDestroyedCarriers(
                defenderFleets,
                destroyedCarriers,
                result.AttackerOutcome == SpaceCombatResult.SideOutcome.Active,
                result.DefenderOutcome == SpaceCombatResult.SideOutcome.Active
                    ? result.Planet
                    : null,
                unrecoverableLosses,
                events
            );
            foreach (FighterLossResult unrecoverableLoss in unrecoverableLosses)
            {
                FighterLossResult recordedLoss = result.FighterLosses.FirstOrDefault(loss =>
                    ReferenceEquals(loss.Fighter, unrecoverableLoss.Fighter)
                );
                if (recordedLoss == null)
                    result.FighterLosses.Add(unrecoverableLoss);
                else
                    recordedLoss.SquadsAfter = 0;
            }
            events.AddRange(_losses.ApplyFighterSquadronLosses(unrecoverableLosses, result.Planet));
            return events;
        }

        /// <summary>
        /// Recovers one side's surviving squadrons from destroyed carriers in stable fleet order.
        /// </summary>
        /// <param name="fleets">The side's participating fleets.</param>
        /// <param name="destroyedCarriers">The carriers that will be removed.</param>
        /// <param name="opposingForceRemains">Whether the opposing force still blocks departure.</param>
        /// <param name="battlePlanet">The local landing site for a side that remains active.</param>
        /// <param name="unrecoverableLosses">Receives squadrons that cannot leave their carrier.</param>
        /// <param name="events">Receives movement results from independent evacuation.</param>
        private void RecoverFightersFromDestroyedCarriers(
            IReadOnlyList<Fleet> fleets,
            ISet<CapitalShip> destroyedCarriers,
            bool opposingForceRemains,
            Planet battlePlanet,
            ICollection<FighterLossResult> unrecoverableLosses,
            ICollection<GameResult> events
        )
        {
            List<CapitalShip> participatingShips = (fleets ?? Array.Empty<Fleet>())
                .Where(fleet => fleet != null)
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Distinct()
                .ToList();
            List<Starfighter> displacedFighters = participatingShips
                .Where(destroyedCarriers.Contains)
                .SelectMany(ship => ship.GetChildren<Starfighter>(includeDisabled: true))
                .Where(SpaceCombatQueries.IsActiveStarfighter)
                .Distinct()
                .OrderBy(fighter => fighter.GetOperationalHyperdrive() > 0 ? 1 : 0)
                .ToList();
            if (displacedFighters.Count == 0)
                return;

            List<CapitalShip> survivingCarriers = participatingShips
                .Where(ship => !destroyedCarriers.Contains(ship) && ship.StarfighterCapacity > 0)
                .ToList();
            Dictionary<Starfighter, CapitalShip> recoveryAssignments =
                SpaceCombatWithdrawalPlanner.GetRecoveryAssignments(
                    survivingCarriers,
                    displacedFighters,
                    displacedFighters.ToHashSet()
                );

            _movement.ApplyStarfighterCarrierAssignments(recoveryAssignments);
            List<FighterRecoveryResult> landings = new();
            foreach (Starfighter fighter in displacedFighters)
            {
                if (recoveryAssignments.ContainsKey(fighter))
                    continue;

                if (
                    !opposingForceRemains
                    && battlePlanet != null
                    && battlePlanet.GetOwnerInstanceID() == fighter.GetOwnerInstanceID()
                    && battlePlanet.CanAcceptChild(fighter)
                )
                {
                    landings.Add(new FighterRecoveryResult { Fighter = fighter });
                    continue;
                }

                if (
                    fighter.GetOperationalHyperdrive() > 0
                    && _movement.TryEvacuateToNearestFriendlyPlanet(
                        fighter,
                        events,
                        opposingBlockadeAtDeparture: opposingForceRemains
                    )
                )
                    continue;

                unrecoverableLosses.Add(
                    new FighterLossResult
                    {
                        Fighter = fighter,
                        SquadsBefore = fighter.CurrentSquadronSize,
                        SquadsAfter = 0,
                    }
                );
            }
            if (landings.Count > 0)
                foreach (GameResult result in _movement.RecoverStarfighters(battlePlanet, landings))
                    events.Add(result);
        }
    }
}
