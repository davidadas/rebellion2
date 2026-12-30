using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Heals injured officers, repairs capital ships, and replenishes fighter squadrons each tick.
    /// </summary>
    internal sealed class RecoveryTickProcessor : ITickProcessor
    {
        /// <summary>
        /// Creates recovery tick processing.
        /// </summary>
        public RecoveryTickProcessor() { }

        /// <summary>
        /// Processes one tick of recovery for all officers, ships, and squadrons.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>Results emitted when a unit fully recovers.</returns>
        public IReadOnlyList<GameResult> ProcessTick(GameRoot game)
        {
            List<GameResult> results = new List<GameResult>();
            GameConfig.RecoveryConfig config = game.Config.Recovery;
            HashSet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations = null;

            HealOfficers(game, config, results);
            RepairShips(game, results, ref shipyardLocations);
            ReplaceSquadronLosses(game, results, ref shipyardLocations);

            return results;
        }

        /// <summary>
        /// Heals each injured, non-captured officer by the configured amount.
        /// Emits a result only when the officer is fully healed.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <param name="config">The recovery configuration.</param>
        /// <param name="results">Collection to append healing results to.</param>
        private static void HealOfficers(
            GameRoot game,
            GameConfig.RecoveryConfig config,
            List<GameResult> results
        )
        {
            foreach (Officer officer in game.GetSceneNodesByType<Officer>())
            {
                if (!officer.CanHeal())
                    continue;

                int amount = officer.HealsFast() ? config.FastHealAmount : config.NormalHealAmount;
                officer.RecoverInjury(amount);

                if (officer.InjuryPoints == 0)
                {
                    results.Add(
                        new OfficerInjuredResult
                        {
                            Officer = officer,
                            ParentAtInjury = officer.GetParent(),
                            Severity = 0,
                            Tick = game.CurrentTick,
                        }
                    );
                }
            }
        }

        /// <summary>
        /// Repairs hull and component damage when a capital ship's repair timer expires.
        /// Friendly operational shipyards shorten the interval between repair pulses.
        /// Emits a result only when the ship is fully repaired.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <param name="results">Collection to append repair results to.</param>
        /// <param name="shipyardLocations">The lazily built shipyard index shared by recovery phases.</param>
        private static void RepairShips(
            GameRoot game,
            List<GameResult> results,
            ref HashSet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations
        )
        {
            List<CapitalShip> ships = game.GetSceneNodesByType<CapitalShip>();
            if (!ships.Exists(CanRepairShip))
            {
                foreach (CapitalShip ship in ships)
                    ship.ClearRepairSchedule();
                return;
            }

            shipyardLocations ??= RecoveryLocationRules.BuildShipyardIndex(game);
            foreach (CapitalShip ship in ships)
            {
                if (!CanRepairShip(ship))
                {
                    ship.ClearRepairSchedule();
                    continue;
                }

                int interval = ShipRecoveryRules.GetRepairInterval(game, ship, shipyardLocations);
                if (ship.NextRepairTick <= 0 || ship.RepairIntervalTicks != interval)
                {
                    ship.ScheduleRepair(game.CurrentTick, interval);
                    continue;
                }

                if (game.CurrentTick < ship.NextRepairTick)
                    continue;

                int before = ship.CurrentHullStrength;
                if (ship.HasHullDamage)
                    ship.RepairHull(ShipRecoveryRules.GetRepairAmount(ship));

                bool hullReachedFullStrength =
                    before != ship.CurrentHullStrength && !ship.HasHullDamage;

                if (ship.HasDamagedComponents)
                    SpaceCombatComponentDamage.Repair(
                        ship.Components,
                        game.Random,
                        ship.DamageControl,
                        ShipRecoveryRules.ComponentRepairFraction
                    );

                if (hullReachedFullStrength)
                {
                    results.Add(
                        new ShipHullDamageResult
                        {
                            Ship = ship,
                            OldHull = before,
                            NewHull = ship.CurrentHullStrength,
                            Tick = game.CurrentTick,
                        }
                    );
                }

                if (ship.NeedsRepair)
                {
                    ship.ScheduleRepair(game.CurrentTick, interval);
                    continue;
                }

                ship.ClearRepairSchedule();
                results.Add(new CapitalShipRepairedResult { Ship = ship, Tick = game.CurrentTick });
            }
        }

        /// <summary>
        /// Determines whether a capital ship can advance its repair schedule this tick.
        /// </summary>
        /// <param name="ship">The capital ship being assessed.</param>
        /// <returns>Whether the ship is damaged, complete, and stationary.</returns>
        private static bool CanRepairShip(CapitalShip ship) =>
            ship.NeedsRepair
            && ship.ManufacturingStatus == ManufacturingStatus.Complete
            && ((IMovable)ship).GetTransitMovement() == null;

        /// <summary>
        /// Replaces one lost fighter when each depleted squadron's replacement timer expires.
        /// Friendly operational shipyards shorten the interval between replacement pulses.
        /// Emits a result only when the squadron is back to full strength.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <param name="results">Collection to append replacement results to.</param>
        /// <param name="shipyardLocations">The lazily built shipyard index shared by recovery phases.</param>
        private static void ReplaceSquadronLosses(
            GameRoot game,
            List<GameResult> results,
            ref HashSet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations
        )
        {
            List<Starfighter> squadrons = game.GetSceneNodesByType<Starfighter>();
            if (
                !squadrons.Any(squadron =>
                    squadron.HasLosses()
                    && squadron.ManufacturingStatus == ManufacturingStatus.Complete
                )
            )
            {
                foreach (Starfighter squadron in squadrons)
                    squadron.ClearReplacementSchedule();
                return;
            }

            shipyardLocations ??= RecoveryLocationRules.BuildShipyardIndex(game);
            foreach (Starfighter squadron in squadrons)
            {
                if (
                    !squadron.HasLosses()
                    || squadron.ManufacturingStatus != ManufacturingStatus.Complete
                )
                {
                    squadron.ClearReplacementSchedule();
                    continue;
                }

                int interval = FighterRecoveryRules.GetReplacementInterval(
                    game,
                    squadron,
                    shipyardLocations
                );
                if (
                    squadron.NextReplacementTick <= 0
                    || squadron.ReplacementIntervalTicks != interval
                )
                {
                    squadron.ScheduleReplacement(game.CurrentTick, interval);
                    continue;
                }

                if (game.CurrentTick < squadron.NextReplacementTick)
                    continue;

                int before = squadron.CurrentSquadronSize;
                squadron.ReplaceFighters(1);

                if (!squadron.HasLosses())
                {
                    squadron.ClearReplacementSchedule();
                    results.Add(
                        new FighterDamageResult
                        {
                            Fighter = squadron,
                            OldSize = before,
                            NewSize = squadron.CurrentSquadronSize,
                            Tick = game.CurrentTick,
                        }
                    );
                }
                else
                {
                    squadron.ScheduleReplacement(game.CurrentTick, interval);
                }
            }
        }
    }
}
