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
        private readonly UprisingResolver _resolver;

        /// <summary>
        /// Creates uprising tick processing.
        /// </summary>
        /// <param name="resolver">The uprising lifecycle resolver and garrison state.</param>
        public UprisingTickProcessor(UprisingResolver resolver)
        {
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        }

        /// <summary>
        /// Reconciles garrisons and resolves active uprisings.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>The uprising results produced during the tick.</returns>
        public IReadOnlyList<GameResult> ProcessTick(GameRoot game)
        {
            List<GameResult> results = new List<GameResult>();
            foreach (IReadOnlyList<GameResult> step in ProcessTickIncrementally(game))
                results.AddRange(step);
            return results;
        }

        /// <summary>
        /// Allows control changes from one planet's incidents to settle before the next planet.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>Each nonempty uprising batch in planet order.</returns>
        internal IEnumerable<IReadOnlyList<GameResult>> ProcessTickIncrementally(GameRoot game)
        {
            List<GameResult> results = new();
            foreach (Planet planet in game.GetSceneNodesByType<Planet>())
            {
                _resolver.ProcessPlanet(planet, results);
                if (results.Count == 0)
                    continue;

                yield return results;
                results = new();
            }
        }
    }
}
