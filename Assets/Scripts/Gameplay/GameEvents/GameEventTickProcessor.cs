using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay.GameEvents
{
    /// <summary>
    /// Advances scheduled game events during their ordered tick phase.
    /// </summary>
    internal sealed class GameEventTickProcessor : ITickProcessor
    {
        private readonly GameEventProcessor _events;

        /// <summary>
        /// Creates scheduled game-event tick processing.
        /// </summary>
        /// <param name="events">The game-event operations for the active game.</param>
        public GameEventTickProcessor(GameEventProcessor events)
        {
            _events = events ?? throw new ArgumentNullException(nameof(events));
        }

        /// <summary>
        /// Applies scheduled events that are eligible during the current tick.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>The results produced by activated events.</returns>
        public IReadOnlyList<GameResult> ProcessTick(GameRoot game)
        {
            if (game == null)
                throw new ArgumentNullException(nameof(game));

            return _events.ProcessScheduledEvents(game.GetEventPool());
        }

        /// <summary>
        /// Releases reservations after scheduled events and their reactions have completed.
        /// </summary>
        internal void ReleaseOfficerReservations() => _events.ReleaseOfficerReservations();
    }
}
