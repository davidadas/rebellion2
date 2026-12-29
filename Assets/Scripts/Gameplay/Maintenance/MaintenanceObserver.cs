using System;
using System.Collections.Generic;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves deferred maintenance requests when travel ends, including local transfers.
    /// </summary>
    internal sealed class MaintenanceObserver : IResultObserver, IDisposable
    {
        private readonly MaintenanceCommands _commands;
        private IDisposable _arrivals;
        private IDisposable _placements;

        /// <summary>
        /// Creates the maintenance observer.
        /// </summary>
        /// <param name="commands">The session's maintenance operations.</param>
        public MaintenanceObserver(MaintenanceCommands commands)
        {
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        }

        /// <summary>
        /// Subscribes to movement completion and placement results.
        /// </summary>
        /// <param name="results">The session result bus.</param>
        public void Connect(GameResultBus results)
        {
            if (_arrivals != null)
                throw new InvalidOperationException("Maintenance observer is already connected.");
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            _arrivals = results.Subscribe<UnitArrivedResult>(batch =>
            {
                List<GameResult> reactions = new();
                foreach (UnitArrivedResult arrival in batch)
                    _commands.CompletePendingAutoscraps(arrival.Unit as IMovable, reactions);
                return reactions;
            });
            _placements = results.Subscribe<UnitPlacedResult>(batch =>
            {
                List<GameResult> reactions = new();
                foreach (UnitPlacedResult placement in batch)
                    _commands.CompletePendingAutoscraps(placement.Unit, reactions);
                return reactions;
            });
        }

        /// <summary>
        /// Stops observing movement results.
        /// </summary>
        public void Dispose()
        {
            _arrivals?.Dispose();
            _placements?.Dispose();
            _arrivals = null;
            _placements = null;
        }
    }
}
