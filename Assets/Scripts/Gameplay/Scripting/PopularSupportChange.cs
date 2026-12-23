using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Applies faction support changes and records every value affected by rebalancing.
    /// </summary>
    internal static class PopularSupportChange
    {
        /// <summary>
        /// Resolves an explicitly authored faction.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="factionInstanceID">The authored faction instance ID.</param>
        /// <param name="actionName">The XML action name used in validation errors.</param>
        /// <returns>The resolved faction.</returns>
        internal static Faction ResolveFaction(
            GameRoot game,
            string factionInstanceID,
            string actionName
        ) =>
            game.GetFactions().FirstOrDefault(faction => faction.InstanceID == factionInstanceID)
            ?? throw new InvalidOperationException(
                $"{actionName} could not resolve faction '{factionInstanceID}'."
            );

        /// <summary>
        /// Applies support while recording every faction value changed by rebalancing.
        /// </summary>
        /// <param name="context">The current action execution context.</param>
        /// <param name="planet">The planet whose support is changing.</param>
        /// <param name="targetFaction">The faction receiving the authored support value.</param>
        /// <param name="support">The requested support value.</param>
        internal static void Apply(
            GameActionContext context,
            Planet planet,
            Faction targetFaction,
            int support
        )
        {
            Dictionary<string, int> previous = context
                .Game.GetFactions()
                .ToDictionary(
                    faction => faction.InstanceID,
                    faction => planet.GetPopularSupport(faction.InstanceID)
                );
            planet.SetPopularSupport(targetFaction.InstanceID, support);
            foreach (Faction faction in context.Game.GetFactions())
            {
                int oldValue = previous[faction.InstanceID];
                int newValue = planet.GetPopularSupport(faction.InstanceID);
                context.Record(
                    PlanetActionResults.Create(
                        context.Game,
                        planet,
                        PlanetChangeCategory.Loyalty,
                        oldValue,
                        newValue,
                        faction
                    )
                );
            }
        }
    }
}
