using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Applies hull and squadron losses to campaign units and records destruction.
    /// </summary>
    internal sealed class SpaceCombatLossApplier
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Creates the space combat loss applier for a campaign.
        /// </summary>
        /// <param name="game">The campaign containing the combatants.</param>
        internal SpaceCombatLossApplier(GameRoot game)
        {
            _game = game;
        }

        /// <summary>
        /// Removes fleet containers left without capital ships.
        /// </summary>
        /// <param name="attackerFleets">The attacking fleets to clean up.</param>
        /// <param name="defenderFleets">The defending fleets to clean up.</param>
        internal void RemoveEmptyFleets(
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets
        )
        {
            foreach (
                Fleet fleet in attackerFleets
                    .Concat(defenderFleets)
                    .Where(fleet =>
                        fleet?.GetParent() != null && fleet.GetChildren<CapitalShip>().Count == 0
                    )
                    .ToList()
            )
            {
                RemoveFleetFromScene(fleet);
            }
        }

        /// <summary>
        /// Writes hull damage back to each ship and records destroyed ships for post-combat
        /// relocation reactions.
        /// </summary>
        /// <param name="damageResults">Ship damage entries produced by the battle.</param>
        /// <param name="planet">The planet where combat occurred.</param>
        /// <param name="useCurrentHull">Whether earlier damage has already been applied to these ships.</param>
        /// <returns>A GameObjectDamagedResult per damaged ship.</returns>
        internal List<GameResult> ApplyShipDamage(
            IEnumerable<ShipDamageResult> damageResults,
            Planet planet,
            bool useCurrentHull = false
        )
        {
            List<GameResult> events = new List<GameResult>();
            HashSet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations = null;

            foreach (ShipDamageResult damage in damageResults)
            {
                CapitalShip ship = damage.Ship;
                if (ship == null)
                    continue;

                int hullBefore = useCurrentHull ? ship.CurrentHullStrength : damage.HullBefore;
                bool wasDamaged = ship.NeedsRepair;
                if (damage.HullAfter > 0 && damage.ComponentDamage is { Length: > 0 } changes)
                {
                    var installed = ship.GetInstalledComponents()
                        .Where(part => !string.IsNullOrEmpty(part.ComponentID))
                        .ToDictionary(part => part.ComponentID, StringComparer.Ordinal);
                    List<ComponentDamageResult> changedHealth = null;
                    foreach (ComponentDamageResult change in changes)
                    {
                        ShipComponent part = installed[change.ComponentID];
                        if (change.CurrentHealth == (part.CurrentHealth ?? part.Health))
                            continue;
                        part.CurrentHealth =
                            change.CurrentHealth == part.Health ? null : change.CurrentHealth;
                        (changedHealth ??= new()).Add(change);
                    }
                    damage.ComponentDamage = changedHealth?.ToArray();
                }

                ship.CurrentHullStrength = damage.HullAfter;
                if (hullBefore > damage.HullAfter)
                    events.Add(
                        new GameObjectDamagedResult
                        {
                            GameObject = ship,
                            DamageValue = hullBefore - damage.HullAfter,
                            Tick = _game.CurrentTick,
                        }
                    );

                if (damage.HullAfter <= 0)
                {
                    foreach (
                        ISceneNode unit in ship.GetEmbarkedUnits<Regiment>(includeDisabled: true)
                            .Cast<ISceneNode>()
                            .Concat(ship.GetEmbarkedUnits<SpecialForces>(includeDisabled: true))
                    )
                    {
                        events.Add(CreateCombatDestructionResult(unit, planet, _game.CurrentTick));
                    }

                    _game.DeleteNode(ship);
                    events.Add(CreateCombatDestructionResult(ship, planet, _game.CurrentTick));
                    GameLogger.Log($"Ship destroyed: {ship.GetDisplayName()}");
                }
                else if (!wasDamaged && ship.NeedsRepair)
                {
                    shipyardLocations ??= RecoveryLocationRules.BuildShipyardIndex(_game);
                    ship.ScheduleRepair(
                        _game.CurrentTick,
                        ShipRecoveryRules.GetRepairInterval(_game, ship, shipyardLocations)
                    );
                }
                else if (wasDamaged && !ship.NeedsRepair)
                {
                    ship.ClearRepairSchedule();
                    events.Add(
                        new CapitalShipRepairedResult { Ship = ship, Tick = _game.CurrentTick }
                    );
                }
            }

            return events;
        }

        /// <summary>
        /// Writes squadron-size losses back to each squadron and detaches any that are wiped out.
        /// </summary>
        /// <param name="lossResults">Fighter loss entries produced by the battle.</param>
        /// <param name="planet">The planet where combat occurred.</param>
        /// <returns>Destruction results for eliminated squadrons.</returns>
        internal List<GameResult> ApplyFighterSquadronLosses(
            List<FighterLossResult> lossResults,
            Planet planet
        )
        {
            List<GameResult> events = new List<GameResult>();
            bool needsReplacementSchedule = lossResults.Any(loss =>
                loss.Fighter is Starfighter fighter
                && !fighter.HasLosses()
                && loss.SquadsAfter > 0
                && loss.SquadsAfter < fighter.MaxSquadronSize
            );
            HashSet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations =
                needsReplacementSchedule
                    ? RecoveryLocationRules.BuildShipyardIndex(_game)
                    : new HashSet<(string PlanetInstanceId, string OwnerInstanceId)>();
            foreach (FighterLossResult loss in lossResults)
            {
                Starfighter fighter = loss.Fighter;
                if (fighter == null)
                    continue;

                bool hadLosses = fighter.HasLosses();
                fighter.CurrentSquadronSize = loss.SquadsAfter;

                if (loss.SquadsAfter <= 0)
                {
                    _game.DeleteNode(fighter);
                    events.Add(CreateCombatDestructionResult(fighter, planet, _game.CurrentTick));
                    GameLogger.Log($"Fighter squadron destroyed: {fighter.GetDisplayName()}");
                }
                else if (!hadLosses && fighter.HasLosses())
                {
                    fighter.ScheduleReplacement(
                        _game.CurrentTick,
                        FighterRecoveryRules.GetReplacementInterval(
                            _game,
                            fighter,
                            shipyardLocations
                        )
                    );
                }
            }

            return events;
        }

        /// <summary>
        /// Records a participant destruction and the military loss it contributes.
        /// </summary>
        /// <param name="unit">The battle participant being evaluated or updated.</param>
        /// <param name="planet">The campaign planet where the battle takes place.</param>
        /// <param name="tick">The campaign tick at which destruction takes effect.</param>
        /// <returns>The destruction result for publication with the completed battle.</returns>
        internal static GameObjectDestroyedResult CreateCombatDestructionResult(
            ISceneNode unit,
            Planet planet,
            int tick
        ) =>
            new()
            {
                DestroyedObject = unit,
                Context = planet,
                Reason = UnitDestructionReason.Combat,
                Tick = tick,
                CountsAsMilitaryLoss =
                    unit is CapitalShip or Starfighter
                    || unit is Regiment regiment && regiment.IsAtAssignedContainer(),
            };

        /// <summary>
        /// Removes a fleet with no remaining capital ships from the scene graph.
        /// </summary>
        /// <param name="fleet">Empty fleet to remove.</param>
        private void RemoveFleetFromScene(Fleet fleet)
        {
            _game.DeleteNode(fleet);
            GameLogger.Log($"Fleet destroyed: {fleet.GetDisplayName()}");
        }
    }
}
