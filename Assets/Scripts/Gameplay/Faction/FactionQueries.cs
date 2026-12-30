using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Factions;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Looks up live factions belonging to the current campaign.
    /// </summary>
    public sealed class FactionQueries
    {
        private readonly GameRoot _game;
        private readonly IReadOnlyList<Faction> _factions;

        /// <summary>
        /// Creates the faction lookup for one campaign.
        /// </summary>
        /// <param name="game">The campaign that owns the faction roster.</param>
        public FactionQueries(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _factions = game.GetFactions().AsReadOnly();
        }

        /// <summary>
        /// Gets the current roster in campaign order.
        /// </summary>
        /// <returns>A read-only list containing the live faction objects.</returns>
        public IReadOnlyList<Faction> GetFactions() => _factions;

        /// <summary>
        /// Gets the faction controlled by the local player.
        /// </summary>
        /// <returns>The configured local faction or the first human faction.</returns>
        /// <exception cref="InvalidOperationException">The campaign has no valid player faction.</exception>
        public Faction GetPlayerFaction() => _game.GetPlayerFaction();

        /// <summary>
        /// Looks up a faction by its campaign instance identifier.
        /// </summary>
        /// <param name="factionId">The exact instance identifier.</param>
        /// <param name="faction">The live faction when found, otherwise null.</param>
        /// <returns>True when the identifier belongs to this campaign.</returns>
        public bool TryGetFaction(string factionId, out Faction faction)
        {
            if (!string.IsNullOrEmpty(factionId))
            {
                for (int i = 0; i < _factions.Count; i++)
                {
                    Faction candidate = _factions[i];
                    if (candidate != null && candidate.InstanceID == factionId)
                    {
                        faction = candidate;
                        return true;
                    }
                }
            }

            faction = null;
            return false;
        }
    }
}
