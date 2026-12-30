using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Reconciles planetary support and ownership during a game tick.
    /// </summary>
    internal sealed class PlanetaryControlTickProcessor : ITickProcessor
    {
        private readonly PlanetaryControlCommands _commands;

        /// <summary>
        /// Creates planetary-control tick processing.
        /// </summary>
        /// <param name="commands">The planetary support and ownership operations.</param>
        public PlanetaryControlTickProcessor(PlanetaryControlCommands commands)
        {
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        }

        /// <summary>
        /// Advances support drift and applies ownership transitions.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>The planetary-control results produced during the tick.</returns>
        public IReadOnlyList<GameResult> ProcessTick(GameRoot game)
        {
            List<GameResult> results = new List<GameResult>();
            foreach (IReadOnlyList<GameResult> step in ProcessTickIncrementally(game))
                results.AddRange(step);
            return results;
        }

        /// <summary>
        /// Lets a planet's sector support changes settle before checking the next planet.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>Each nonempty support and ownership batch in planet order.</returns>
        internal IEnumerable<IReadOnlyList<GameResult>> ProcessTickIncrementally(GameRoot game)
        {
            List<GameResult> results = new();
            foreach (Planet planet in game.GetSceneNodesByType<Planet>())
            {
                _commands.ProcessPlanet(planet, results);
                if (results.Count == 0)
                    continue;

                yield return results;
                results = new();
            }
        }
    }
}
