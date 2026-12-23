using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Updates recovery schedules when movement changes shipyard eligibility.
    /// </summary>
    internal sealed class RecoveryObserver : IResultObserver, IDisposable
    {
        private readonly GameRoot _game;
        private IDisposable _arrivalSubscription;

        /// <summary>
        /// Creates recovery transition observation for one game.
        /// </summary>
        /// <param name="game">The active game state.</param>
        public RecoveryObserver(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
        }

        /// <summary>
        /// Registers the recovery transition callback.
        /// </summary>
        /// <param name="results">The bus that delivers completed arrivals.</param>
        public void Connect(GameResultBus results)
        {
            if (_arrivalSubscription != null)
                throw new InvalidOperationException("Recovery observer is already connected.");
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            _arrivalSubscription = results.Subscribe<UnitArrivedResult>(HandleResults);
        }

        /// <summary>
        /// Stops receiving movement transitions.
        /// </summary>
        public void Dispose()
        {
            _arrivalSubscription?.Dispose();
            _arrivalSubscription = null;
        }

        /// <summary>
        /// Reschedules damaged ships and depleted squadrons when arrival changes eligibility.
        /// </summary>
        /// <param name="results">The completed unit arrivals.</param>
        /// <returns>No additional results because scheduling only changes recovery state.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<UnitArrivedResult> results)
        {
            Dictionary<Starfighter, int> fighterArrivals = new Dictionary<Starfighter, int>();
            Dictionary<CapitalShip, int> shipArrivals = new Dictionary<CapitalShip, int>();
            foreach (UnitArrivedResult result in results ?? Array.Empty<UnitArrivedResult>())
            {
                foreach (Starfighter squadron in GetArrivingSquadrons(result?.Unit))
                {
                    if (
                        squadron.HasLosses()
                        && squadron.ManufacturingStatus == ManufacturingStatus.Complete
                    )
                        fighterArrivals[squadron] = result.Tick;
                }

                foreach (CapitalShip ship in GetArrivingShips(result?.Unit))
                {
                    if (
                        ShipRecoveryRules.HasRepairableDamage(ship)
                        && ship.ManufacturingStatus == ManufacturingStatus.Complete
                    )
                        shipArrivals[ship] = result.Tick;
                }
            }

            if (fighterArrivals.Count == 0 && shipArrivals.Count == 0)
                return new List<GameResult>();

            HashSet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations =
                RecoveryLocationRules.BuildShipyardIndex(_game);
            foreach ((Starfighter squadron, int arrivalTick) in fighterArrivals)
            {
                int interval = FighterRecoveryRules.GetReplacementInterval(
                    _game,
                    squadron,
                    shipyardLocations
                );
                if (
                    squadron.NextReplacementTick <= 0
                    || squadron.ReplacementIntervalTicks != interval
                )
                    squadron.ScheduleReplacement(arrivalTick, interval);
            }

            foreach ((CapitalShip ship, int arrivalTick) in shipArrivals)
            {
                int interval = ShipRecoveryRules.GetRepairInterval(_game, ship, shipyardLocations);
                if (ship.NextRepairTick <= 0 || ship.RepairIntervalTicks != interval)
                    ship.ScheduleRepair(arrivalTick, interval);
            }

            return new List<GameResult>();
        }

        /// <summary>
        /// Enumerates depleted squadrons carried by one arriving unit.
        /// </summary>
        /// <param name="unit">The unit that completed transit.</param>
        /// <returns>The arriving fighter squadrons.</returns>
        private static IEnumerable<Starfighter> GetArrivingSquadrons(IGameEntity unit)
        {
            if (unit is Starfighter squadron)
                return new[] { squadron };
            if (unit is ContainerNode container)
                return container.GetChildren<Starfighter>(recursive: true);
            return Array.Empty<Starfighter>();
        }

        /// <summary>
        /// Enumerates damaged capital ships contained by one arriving unit.
        /// </summary>
        /// <param name="unit">The unit that completed transit.</param>
        /// <returns>The arriving capital ships.</returns>
        private static IEnumerable<CapitalShip> GetArrivingShips(IGameEntity unit)
        {
            if (unit is CapitalShip ship)
                return new[] { ship };
            if (unit is ContainerNode container)
                return container.GetChildren<CapitalShip>(recursive: true);
            return Array.Empty<CapitalShip>();
        }
    }
}
