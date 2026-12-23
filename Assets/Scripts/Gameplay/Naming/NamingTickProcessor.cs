using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Assigns automated capital-ship names during a game tick.
    /// </summary>
    internal sealed class NamingTickProcessor : ITickProcessor
    {
        private readonly ShipNamingAutomation _naming;

        /// <summary>
        /// Creates naming tick processing.
        /// </summary>
        /// <param name="naming">The ship-naming operations.</param>
        public NamingTickProcessor(ShipNamingAutomation naming)
        {
            _naming = naming ?? throw new ArgumentNullException(nameof(naming));
        }

        /// <summary>
        /// Assigns names for factions whose naming is automated.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>No gameplay results.</returns>
        public IReadOnlyList<GameResult> ProcessTick(GameRoot game)
        {
            foreach (Faction faction in game.GetFactions())
            {
                _naming.AssignShipNames(faction);
            }

            return Array.Empty<GameResult>();
        }
    }
}
