using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Reconciles maintenance capacity during a game tick.
    /// </summary>
    internal sealed class MaintenanceTickProcessor : ITickProcessor
    {
        private readonly MaintenanceCommands _commands;

        /// <summary>
        /// Creates maintenance tick processing.
        /// </summary>
        /// <param name="commands">The maintenance operations and shortfall state.</param>
        public MaintenanceTickProcessor(MaintenanceCommands commands)
        {
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        }

        /// <summary>
        /// Applies maintenance shortfalls and scheduled automatic scrapping.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>The maintenance results produced during the tick.</returns>
        public IReadOnlyList<GameResult> ProcessTick(GameRoot game)
        {
            List<GameResult> results = new List<GameResult>();
            foreach (IReadOnlyList<GameResult> step in ProcessTickIncrementally(game))
                results.AddRange(step);
            return results;
        }

        /// <summary>
        /// Yields each faction's maintenance losses so their effects settle before the next check.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>Each nonempty maintenance batch in faction order.</returns>
        internal IEnumerable<IReadOnlyList<GameResult>> ProcessTickIncrementally(GameRoot game)
        {
            List<GameResult> results = new();
            foreach (Faction faction in game.GetFactions())
            {
                _commands.ProcessFactionMaintenance(faction, results);
                if (results.Count == 0)
                    continue;

                yield return results;
                results = new();
            }
        }
    }
}
