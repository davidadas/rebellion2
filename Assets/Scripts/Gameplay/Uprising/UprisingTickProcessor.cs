using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Advances planetary uprisings during a game tick.
    /// </summary>
    internal sealed class UprisingTickProcessor : ITickProcessor
    {
        private readonly UprisingLifecycle _lifecycle;

        /// <summary>
        /// Creates uprising tick processing.
        /// </summary>
        /// <param name="lifecycle">The uprising lifecycle and garrison state.</param>
        public UprisingTickProcessor(UprisingLifecycle lifecycle)
        {
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
        }

        /// <summary>
        /// Reconciles garrisons and resolves active uprisings.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>The uprising results produced during the tick.</returns>
        public IReadOnlyList<GameResult> ProcessTick(GameRoot game)
        {
            List<GameResult> results = new List<GameResult>();
            foreach (Planet planet in game.GetSceneNodesByType<Planet>())
                _lifecycle.ProcessPlanet(planet, results);

            return results;
        }
    }
}
