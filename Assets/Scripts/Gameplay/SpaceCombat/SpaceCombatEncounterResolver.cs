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
    /// Resolves fleet engagements and retreats and records the final combat outcomes.
    /// </summary>
    internal sealed class SpaceCombatEncounterResolver
    {
        private readonly GameRoot _game;
        private readonly SpaceCombatQueries _queries;
        private readonly SpaceCombatAutoResolver _autoResolver;
        private readonly SpaceCombatWithdrawalResolver _withdrawalResolver;
        private readonly SpaceCombatResultApplier _results;

        /// <summary>
        /// Creates the space combat encounter resolver for a campaign.
        /// </summary>
        /// <param name="game">The campaign containing the combatants.</param>
        /// <param name="queries">The active encounter and withdrawal queries.</param>
        /// <param name="autoResolver">The automatic combat simulator.</param>
        /// <param name="withdrawalResolver">The withdrawal policy for both sides.</param>
        /// <param name="results">Applies the combat results to the campaign.</param>
        internal SpaceCombatEncounterResolver(
            GameRoot game,
            SpaceCombatQueries queries,
            SpaceCombatAutoResolver autoResolver,
            SpaceCombatWithdrawalResolver withdrawalResolver,
            SpaceCombatResultApplier results
        )
        {
            _game = game;
            _queries = queries;
            _autoResolver = autoResolver;
            _withdrawalResolver = withdrawalResolver;
            _results = results;
        }

        /// <summary>
        /// Resolves an entire fleet encounter through the shared automatic tactical resolver.
        /// </summary>
        /// <param name="decision">Encounter context to resolve.</param>
        /// <param name="airborne">Squadrons continuing an interactive battle.</param>
        /// <returns>The result for the encounter.</returns>
        internal List<GameResult> ResolveAutomaticFleetEncounter(
            SpaceCombatDecision decision,
            ISet<Starfighter> airborne = null
        )
        {
            List<GameResult> results = new List<GameResult>();
            List<Fleet> attackerFleets = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenderFleets = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            SpaceCombatResult combatResult = null;

            try
            {
                if (_queries.AreForcesContestingPlanet(decision, airborne))
                    combatResult = ResolveCombat(
                        decision,
                        attackerFleets,
                        defenderFleets,
                        airborne
                    );
            }
            finally
            {
                ClearCombatFlags(decision);
            }

            UpdateCombatEncounterResultOutcomes(combatResult, decision);

            if (combatResult != null)
            {
                results.Add(combatResult);
                results.AddRange(
                    combatResult.Events.Where(resultEvent =>
                        resultEvent is GameObjectDestroyedResult or BlockadeChangedResult
                    )
                );
            }

            return results;
        }

        /// <summary>
        /// Attempts to resolve a pending combat decision by withdrawing one side.
        /// </summary>
        /// <param name="decision">The pending combat decision.</param>
        /// <param name="retreatingFactionInstanceId">The faction requested to withdraw.</param>
        /// <param name="results">Receives the generated combat result.</param>
        /// <returns>True when the side withdrew successfully.</returns>
        internal bool TryResolveRetreat(
            SpaceCombatDecision decision,
            string retreatingFactionInstanceId,
            out List<GameResult> results
        )
        {
            Planet planet = _queries.ResolveCombatPlanet(decision);
            results = new List<GameResult>();

            List<Fleet> attackerFleets = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenderFleets = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            bool attackerRetreated =
                retreatingFactionInstanceId == decision.AttackerOwnerInstanceID;
            List<Fleet> retreatingFleets = attackerRetreated ? attackerFleets : defenderFleets;
            List<Fleet> opposingFleets = attackerRetreated ? defenderFleets : attackerFleets;

            SpaceCombatResult result = BuildRetreatResult(
                decision,
                attackerRetreated,
                attackerFleets,
                defenderFleets,
                planet
            );
            SpaceCombatWithdrawalPlan withdrawalPlan = _withdrawalResolver.ResolveManualWithdrawal(
                result,
                retreatingFleets,
                opposingFleets,
                retreatingFactionInstanceId,
                attackerRetreated,
                planet
            );
            if (withdrawalPlan == null)
                return false;

            result.ManualRetreatingFactionID = retreatingFactionInstanceId;
            result.Events = _results.ApplyCombatResult(
                result,
                attackerFleets,
                defenderFleets,
                attackerRetreated ? withdrawalPlan : new SpaceCombatWithdrawalPlan(),
                attackerRetreated ? new SpaceCombatWithdrawalPlan() : withdrawalPlan
            );
            string retreatPlanetInstanceId = withdrawalPlan.GetRetreatPlanetInstanceID();
            if (attackerRetreated)
                result.AttackerRetreatPlanetInstanceID = retreatPlanetInstanceId;
            else
                result.DefenderRetreatPlanetInstanceID = retreatPlanetInstanceId;

            results.Add(result);
            results.AddRange(
                result.Events.Where(resultEvent =>
                    resultEvent is GameObjectDestroyedResult or BlockadeChangedResult
                )
            );
            ClearCombatFlags(decision);
            return true;
        }

        /// <summary>
        /// Prepares both existing manual withdrawal plans before applying either side's movement.
        /// Both withdrawals produce a draw and retain each side's ordinary withdrawal eligibility and losses.
        /// </summary>
        /// <param name="decision">The encounter for which both participants selected withdrawal.</param>
        /// <returns>The combined result, or null if either withdrawal is unavailable.</returns>
        internal List<GameResult> ResolveBothWithdrawals(SpaceCombatDecision decision)
        {
            Planet planet = _queries.ResolveCombatPlanet(decision);
            List<Fleet> attackers = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenders = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            SpaceCombatResult result = BuildRetreatResult(
                decision,
                true,
                attackers,
                defenders,
                planet
            );
            SpaceCombatWithdrawalPlan attackerPlan = _withdrawalResolver.ResolveManualWithdrawal(
                result,
                attackers,
                defenders,
                decision.AttackerOwnerInstanceID,
                true,
                planet
            );
            SpaceCombatWithdrawalPlan defenderPlan = _withdrawalResolver.ResolveManualWithdrawal(
                result,
                defenders,
                attackers,
                decision.DefenderOwnerInstanceID,
                false,
                planet
            );
            if (attackerPlan == null || defenderPlan == null)
                return null;
            result.Winner = SpaceCombatResult.BattleOutcome.Draw;
            result.AttackerRetreatPlanetInstanceID = attackerPlan.GetRetreatPlanetInstanceID();
            result.DefenderRetreatPlanetInstanceID = defenderPlan.GetRetreatPlanetInstanceID();
            result.Events = _results.ApplyCombatResult(
                result,
                attackers,
                defenders,
                attackerPlan,
                defenderPlan
            );
            List<GameResult> results = new() { result };
            results.AddRange(
                result.Events.Where(resultEvent =>
                    resultEvent is GameObjectDestroyedResult or BlockadeChangedResult
                )
            );
            ClearCombatFlags(decision);
            return results;
        }

        /// <summary>
        /// Builds the combat result emitted after a successful force withdrawal.
        /// </summary>
        /// <param name="decision">The resolved combat decision.</param>
        /// <param name="attackerRetreated">Whether the attacking side withdrew.</param>
        /// <param name="attackerFleets">The attacking fleets.</param>
        /// <param name="defenderFleets">The defending fleets.</param>
        /// <param name="planet">The combat location.</param>
        /// <returns>The withdrawal combat result.</returns>
        private SpaceCombatResult BuildRetreatResult(
            SpaceCombatDecision decision,
            bool attackerRetreated,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets,
            Planet planet
        )
        {
            Fleet attacker = SpaceCombatQueries.GetRepresentativeFleet(attackerFleets);
            Fleet defender = SpaceCombatQueries.GetRepresentativeFleet(defenderFleets);
            SpaceCombatResult result = new SpaceCombatResult
            {
                AttackerFleet = attacker,
                DefenderFleet = defender,
                AttackerOwnerInstanceID = decision.AttackerOwnerInstanceID,
                DefenderOwnerInstanceID = decision.DefenderOwnerInstanceID,
                Planet = planet,
                PlanetOwnerInstanceID = planet.OwnerInstanceID,
                Winner = attackerRetreated
                    ? SpaceCombatResult.BattleOutcome.Defender
                    : SpaceCombatResult.BattleOutcome.Attacker,
                AttackerOutcome = attackerRetreated
                    ? SpaceCombatResult.SideOutcome.Withdrawn
                    : SpaceCombatResult.SideOutcome.Active,
                DefenderOutcome = attackerRetreated
                    ? SpaceCombatResult.SideOutcome.Active
                    : SpaceCombatResult.SideOutcome.Withdrawn,
                Tick = _game.CurrentTick,
            };

            result.AttackingUnits.AddRange(
                CaptureCombatUnits(attackerFleets, planet, decision.AttackerOwnerInstanceID)
            );
            result.DefendingUnits.AddRange(
                CaptureCombatUnits(defenderFleets, planet, decision.DefenderOwnerInstanceID)
            );

            return result;
        }

        /// <summary>
        /// Captures the current units on one side of a combat encounter without resolving damage.
        /// </summary>
        /// <param name="fleets">The participating fleets.</param>
        /// <param name="planet">The combat planet.</param>
        /// <param name="ownerInstanceId">The owner of planetary starfighters to include.</param>
        /// <param name="battleCopies">Detached participants already owned by the tactical battle.</param>
        /// <returns>The detached unit snapshots for the force.</returns>
        internal static List<CombatUnitSnapshot> CaptureCombatUnits(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId,
            IReadOnlyDictionary<string, ISceneNode> battleCopies = null
        )
        {
            List<CapitalShip> ships = (fleets ?? Array.Empty<Fleet>())
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Distinct()
                .ToList();
            List<Starfighter> fighters = ships
                .SelectMany(ship => ship.GetChildren<Starfighter>())
                .Concat(SpaceCombatQueries.GetActivePlanetStarfighters(planet, ownerInstanceId))
                .Where(SpaceCombatQueries.IsActiveStarfighter)
                .Distinct()
                .ToList();
            List<CombatUnitSnapshot> units = ships
                .SelectMany(ship =>
                    new[] { ship }
                        .Cast<ISceneNode>()
                        .Concat(ship.GetChildren<ISceneNode>(recursive: true))
                )
                .Concat(fighters)
                .Where(unit => unit != null)
                .Distinct()
                .Select(unit => new CombatUnitSnapshot(
                    unit,
                    unit.InstanceID == null
                        ? null
                        : battleCopies?.GetValueOrDefault(unit.InstanceID)
                ))
                .ToList();
            IEnumerable<ISceneNode> damagedUnits = ships
                .Where(ShipRecoveryRules.HasRepairableDamage)
                .Cast<ISceneNode>()
                .Concat(
                    fighters
                        .Where(fighter => fighter.CurrentSquadronSize < fighter.MaxSquadronSize)
                        .Cast<ISceneNode>()
                );
            CombatUnitSnapshot.RecordOutcomes(units, damagedUnits, Enumerable.Empty<ISceneNode>());
            return units;
        }

        /// <summary>
        /// Clears combat state from fleets that remain after an encounter.
        /// </summary>
        /// <param name="decision">Encounter identifying the affected fleets.</param>
        internal void ClearCombatFlags(SpaceCombatDecision decision)
        {
            foreach (
                Fleet fleet in _queries
                    .GetFleets(decision.AttackerFleetInstanceIDs)
                    .Concat(_queries.GetFleets(decision.DefenderFleetInstanceIDs))
            )
            {
                fleet.SetCombatState(false);
            }
        }

        /// <summary>
        /// Updates encounter outcomes from each fleet's final runtime state.
        /// </summary>
        /// <param name="result">The encounter result to update.</param>
        /// <param name="decision">The combat decision identifying both sides.</param>
        internal void UpdateCombatEncounterResultOutcomes(
            SpaceCombatResult result,
            SpaceCombatDecision decision
        )
        {
            if (result == null)
                return;

            List<Fleet> attackerFleets = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenderFleets = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            List<Starfighter> attackerFighters = GetLiveFighters(result.AttackingUnits);
            List<Starfighter> defenderFighters = GetLiveFighters(result.DefendingUnits);
            (result.AttackerOutcome, result.AttackerRetreatPlanetInstanceID) = GetCombatSideOutcome(
                attackerFleets,
                attackerFighters,
                result.AttackerOwnerInstanceID,
                result.Planet,
                result.AttackerOutcome
            );
            (result.DefenderOutcome, result.DefenderRetreatPlanetInstanceID) = GetCombatSideOutcome(
                defenderFleets,
                defenderFighters,
                result.DefenderOwnerInstanceID,
                result.Planet,
                result.DefenderOutcome
            );
            UpdateCombatEncounterWinner(result);
        }

        /// <summary>
        /// Resolves surviving fighter participants from detached combat snapshots.
        /// </summary>
        /// <param name="snapshots">The combat-side unit snapshots.</param>
        /// <returns>The participating fighters that remain in the live game.</returns>
        private List<Starfighter> GetLiveFighters(IEnumerable<CombatUnitSnapshot> snapshots)
        {
            return (snapshots ?? Enumerable.Empty<CombatUnitSnapshot>())
                .Select(snapshot => snapshot?.Unit?.GetInstanceID())
                .Where(instanceId => !string.IsNullOrEmpty(instanceId))
                .Select(instanceId => _game.GetSceneNodeByInstanceID<Starfighter>(instanceId))
                .Where(fighter => fighter != null)
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Aligns the encounter winner with the sides that remain active after resolution.
        /// </summary>
        /// <param name="result">The encounter result to update.</param>
        private static void UpdateCombatEncounterWinner(SpaceCombatResult result)
        {
            bool attackerActive = result.AttackerOutcome == SpaceCombatResult.SideOutcome.Active;
            bool defenderActive = result.DefenderOutcome == SpaceCombatResult.SideOutcome.Active;
            if (attackerActive == defenderActive)
                return;

            result.Winner = attackerActive
                ? SpaceCombatResult.BattleOutcome.Attacker
                : SpaceCombatResult.BattleOutcome.Defender;
        }

        /// <summary>
        /// Resolves a combat side's final outcome and retreat destination from its live units.
        /// </summary>
        /// <param name="fleets">The participating fleets.</param>
        /// <param name="fighters">The surviving participating fighter squadrons.</param>
        /// <param name="ownerInstanceId">The participating owner's identifier.</param>
        /// <param name="battlePlanet">The encounter location.</param>
        /// <param name="resolvedOutcome">The outcome recorded by the tactical resolver.</param>
        /// <returns>The outcome and the first retreat planet identifier when known.</returns>
        private static (
            SpaceCombatResult.SideOutcome Outcome,
            string RetreatPlanetInstanceID
        ) GetCombatSideOutcome(
            IReadOnlyList<Fleet> fleets,
            IReadOnlyList<Starfighter> fighters,
            string ownerInstanceId,
            Planet battlePlanet,
            SpaceCombatResult.SideOutcome resolvedOutcome
        )
        {
            if (resolvedOutcome == SpaceCombatResult.SideOutcome.Destroyed)
                return (SpaceCombatResult.SideOutcome.Destroyed, null);

            if (SpaceCombatQueries.HasActiveSpaceUnits(fleets, battlePlanet, ownerInstanceId))
                return (SpaceCombatResult.SideOutcome.Active, null);

            bool inTransit = false;
            bool hasPlanet = false;
            Planet retreatPlanet = null;
            foreach (IMovable participant in fleets.Concat<IMovable>(fighters))
            {
                inTransit |= participant.Movement != null;
                Planet planet = participant.GetParentOfType<Planet>();
                hasPlanet |= planet != null;
                if (planet != battlePlanet)
                    retreatPlanet ??= planet;

                if (retreatPlanet != null && (battlePlanet != null || inTransit))
                    return (SpaceCombatResult.SideOutcome.Withdrawn, retreatPlanet.InstanceID);
            }

            if (inTransit)
                return (SpaceCombatResult.SideOutcome.Withdrawn, null);
            return (
                hasPlanet
                    ? SpaceCombatResult.SideOutcome.Active
                    : SpaceCombatResult.SideOutcome.Destroyed,
                null
            );
        }

        /// <summary>
        /// Resolves one complete space-combat encounter and applies it to the game state.
        /// </summary>
        /// <param name="decision">The combat decision identifying both sides.</param>
        /// <param name="attackerFleets">Attacking fleets.</param>
        /// <param name="defenderFleets">Defending fleets.</param>
        /// <param name="airborne">Squadrons continuing an interactive battle.</param>
        /// <returns>The applied combat result, or null when the encounter is no longer valid.</returns>
        private SpaceCombatResult ResolveCombat(
            SpaceCombatDecision decision,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets,
            ISet<Starfighter> airborne
        )
        {
            Planet planet = _queries.ResolveCombatPlanet(decision);
            if (planet == null)
            {
                GameLogger.Warning("ResolveCombat: the combat planet no longer exists.");
                return null;
            }

            SpaceCombatResult result = ResolveSpace(
                attackerFleets,
                defenderFleets,
                decision.AttackerOwnerInstanceID,
                decision.DefenderOwnerInstanceID,
                planet,
                _game.CurrentTick,
                out SpaceCombatWithdrawalPlan attackerWithdrawalPlan,
                out SpaceCombatWithdrawalPlan defenderWithdrawalPlan,
                airborne
            );
            result.Events = _results.ApplyCombatResult(
                result,
                attackerFleets,
                defenderFleets,
                attackerWithdrawalPlan,
                defenderWithdrawalPlan,
                airborne
            );

            GameLogger.Log(
                $"Combat at {planet.GetDisplayName()}: "
                    + $"{decision.AttackerOwnerInstanceID} vs "
                    + $"{decision.DefenderOwnerInstanceID} - "
                    + $"Winner: {result.Winner}"
            );

            return result;
        }

        /// <summary>
        /// Resolves one battle with the headless tactical auto-resolver.
        /// </summary>
        /// <param name="attackerFleets">The attacking fleets.</param>
        /// <param name="defenderFleets">The defending fleets.</param>
        /// <param name="attackerOwnerInstanceId">The attacking owner identifier.</param>
        /// <param name="defenderOwnerInstanceId">The defending owner identifier.</param>
        /// <param name="planet">Planet where combat occurs.</param>
        /// <param name="tick">Current game tick (recorded on the result).</param>
        /// <param name="attackerWithdrawalPlan">Receives the attacking side's reserved withdrawal.</param>
        /// <param name="defenderWithdrawalPlan">Receives the defending side's reserved withdrawal.</param>
        /// <param name="airborne">Squadrons continuing an interactive battle.</param>
        /// <returns>The combat result with winner, per-ship damage, and fighter losses.</returns>
        private SpaceCombatResult ResolveSpace(
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets,
            string attackerOwnerInstanceId,
            string defenderOwnerInstanceId,
            Planet planet,
            int tick,
            out SpaceCombatWithdrawalPlan attackerWithdrawalPlan,
            out SpaceCombatWithdrawalPlan defenderWithdrawalPlan,
            ISet<Starfighter> airborne
        )
        {
            List<CapitalShip> attackerShips = attackerFleets
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Distinct()
                .ToList();
            List<CapitalShip> defenderShips = defenderFleets
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Distinct()
                .ToList();
            List<Starfighter> attackerPlanetaryFighters = SpaceCombatQueries
                .GetActivePlanetStarfighters(planet, attackerOwnerInstanceId)
                .ToList();
            List<Starfighter> defenderPlanetaryFighters = SpaceCombatQueries
                .GetActivePlanetStarfighters(planet, defenderOwnerInstanceId)
                .ToList();
            if (airborne != null)
            {
                attackerPlanetaryFighters.AddRange(
                    airborne.Where(fighter => fighter.OwnerInstanceID == attackerOwnerInstanceId)
                );
                defenderPlanetaryFighters.AddRange(
                    airborne.Where(fighter => fighter.OwnerInstanceID == defenderOwnerInstanceId)
                );
            }
            List<Starfighter> attackerFighters = attackerShips
                .SelectMany(ship => ship.GetChildren<Starfighter>())
                .Concat(attackerPlanetaryFighters)
                .Where(SpaceCombatQueries.IsActiveStarfighter)
                .Distinct()
                .ToList();
            List<Starfighter> defenderFighters = defenderShips
                .SelectMany(ship => ship.GetChildren<Starfighter>())
                .Concat(defenderPlanetaryFighters)
                .Where(SpaceCombatQueries.IsActiveStarfighter)
                .Distinct()
                .ToList();
            bool attackerCanWithdraw = _withdrawalResolver.CanAutomaticallyWithdraw(
                attackerFleets,
                planet,
                attackerOwnerInstanceId,
                airborne == null ? null : attackerFighters
            );
            bool defenderCanWithdraw = _withdrawalResolver.CanAutomaticallyWithdraw(
                defenderFleets,
                planet,
                defenderOwnerInstanceId,
                airborne == null ? null : defenderFighters
            );
            (Officer Admiral, Officer Commander) attackerCommandOfficers =
                SpaceCombatLeadership.GetCommandOfficers(
                    attackerFleets,
                    planet,
                    attackerOwnerInstanceId
                );
            (Officer Admiral, Officer Commander) defenderCommandOfficers =
                SpaceCombatLeadership.GetCommandOfficers(
                    defenderFleets,
                    planet,
                    defenderOwnerInstanceId
                );
            SpaceCombatCommandModifiers attackerCommand =
                SpaceCombatLeadership.CreateCommandModifiers(attackerCommandOfficers);
            SpaceCombatCommandModifiers defenderCommand =
                SpaceCombatLeadership.CreateCommandModifiers(defenderCommandOfficers);
            SpaceCombatResult result = _autoResolver.Resolve(
                attackerShips,
                attackerFighters,
                defenderShips,
                defenderFighters,
                attackerCanWithdraw,
                defenderCanWithdraw,
                attackerCommand,
                defenderCommand,
                attackerShips
                    .Concat(defenderShips)
                    .Where(ship => SpaceCombatQueries.IsPlanetDestroyerShielded(ship, planet))
                    .ToList(),
                attackerHasInitiative: _game
                    .GetFactions()
                    .FindIndex(faction => faction.InstanceID == attackerOwnerInstanceId)
                    > _game
                        .GetFactions()
                        .FindIndex(faction => faction.InstanceID == defenderOwnerInstanceId),
                attackerUsesRetreatThreshold: ShouldUseRetreatThreshold(
                    attackerOwnerInstanceId,
                    defenderOwnerInstanceId
                ),
                defenderUsesRetreatThreshold: ShouldUseRetreatThreshold(
                    defenderOwnerInstanceId,
                    attackerOwnerInstanceId
                ),
                airborneFighters: airborne
            );
            SpaceCombatLeadership.IncludeCommandOfficers(
                result.AttackingUnits,
                attackerCommandOfficers
            );
            SpaceCombatLeadership.IncludeCommandOfficers(
                result.DefendingUnits,
                defenderCommandOfficers
            );
            result.AttackerFleet = SpaceCombatQueries.GetRepresentativeFleet(attackerFleets);
            result.DefenderFleet = SpaceCombatQueries.GetRepresentativeFleet(defenderFleets);
            result.AttackerOwnerInstanceID = attackerOwnerInstanceId;
            result.DefenderOwnerInstanceID = defenderOwnerInstanceId;
            result.Planet = planet;
            result.PlanetOwnerInstanceID = planet.OwnerInstanceID;
            result.Tick = tick;
            HashSet<ISceneNode> tacticallyWithdrawnUnits = result.WithdrawnUnits.ToHashSet();
            attackerWithdrawalPlan =
                result.AttackerOutcome == SpaceCombatResult.SideOutcome.Withdrawn
                    ? _withdrawalResolver.ResolveAutomaticWithdrawal(
                        result,
                        attackerFleets,
                        attackerOwnerInstanceId,
                        attackerRetreated: true,
                        planet,
                        tacticallyWithdrawnUnits,
                        airborne == null ? null : attackerFighters
                    )
                    : new SpaceCombatWithdrawalPlan();
            defenderWithdrawalPlan =
                result.DefenderOutcome == SpaceCombatResult.SideOutcome.Withdrawn
                    ? _withdrawalResolver.ResolveAutomaticWithdrawal(
                        result,
                        defenderFleets,
                        defenderOwnerInstanceId,
                        attackerRetreated: false,
                        planet,
                        tacticallyWithdrawnUnits,
                        airborne == null ? null : defenderFighters
                    )
                    : new SpaceCombatWithdrawalPlan();
            return result;
        }

        /// <summary>
        /// Determines whether relative combat strength may trigger a participant's retreat.
        /// </summary>
        /// <param name="ownerInstanceID">The participant's faction.</param>
        /// <param name="opponentInstanceID">The opposing faction.</param>
        /// <returns>False for a human facing AI; true otherwise.</returns>
        private bool ShouldUseRetreatThreshold(string ownerInstanceID, string opponentInstanceID)
        {
            return !(
                _game.GetFactionPlayer(ownerInstanceID)?.ControllerType
                    == PlayerControllerType.Human
                && _game.GetFactionPlayer(opponentInstanceID)?.ControllerType
                    != PlayerControllerType.Human
            );
        }
    }
}
