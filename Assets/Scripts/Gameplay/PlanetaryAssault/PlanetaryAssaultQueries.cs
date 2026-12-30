using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Evaluates whether fleets can assault a planet without resolving combat.
    /// </summary>
    public sealed class PlanetaryAssaultQueries
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Creates assault eligibility queries for the active game.
        /// </summary>
        /// <param name="game">The game supplying the current assault configuration.</param>
        public PlanetaryAssaultQueries(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
        }

        /// <summary>
        /// Determines whether the supplied fleets can execute a planetary assault.
        /// </summary>
        /// <param name="fleets">The fleets attempting the assault.</param>
        /// <param name="planet">The planet being assaulted.</param>
        /// <returns>True when the fleets contain ready troops and shields do not block them.</returns>
        public bool CanAssaultPlanet(IReadOnlyList<Fleet> fleets, Planet planet)
        {
            return TryResolveCommand(fleets, planet, out _, out _);
        }

        /// <summary>
        /// Resolves visible fleet and planet snapshots to the authoritative game graph.
        /// </summary>
        /// <param name="fleets">The requested attacking fleets.</param>
        /// <param name="planet">The requested target planet.</param>
        /// <param name="liveFleets">Receives the registered attacking fleets.</param>
        /// <param name="livePlanet">Receives the registered target planet.</param>
        /// <returns>True when every input resolves and the resulting command can begin.</returns>
        internal bool TryResolveCommand(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            out List<Fleet> liveFleets,
            out Planet livePlanet
        )
        {
            return FleetAttackRules.TryResolve(
                    _game,
                    fleets,
                    planet,
                    out liveFleets,
                    out livePlanet
                )
                && CanAssault(liveFleets, livePlanet)
                && CanLand(liveFleets, livePlanet, out _);
        }

        /// <summary>
        /// Requires control of the orbit by the live attacking fleets.
        /// </summary>
        /// <param name="fleets">The attacking fleets.</param>
        /// <param name="planet">The targeted planet.</param>
        /// <returns>Whether the fleets may attempt to land.</returns>
        internal bool CanAssault(IReadOnlyList<Fleet> fleets, Planet planet) =>
            FleetAttackRules.CanAttack(fleets, planet)
            && BlockadeQueries.IsBlockaded(_game, planet);

        /// <summary>
        /// Checks landing eligibility after establishing control of the orbit.
        /// </summary>
        /// <param name="fleets">The attacking fleets in orbit.</param>
        /// <param name="planet">The target of the landing.</param>
        /// <param name="blockedByShields">Whether shields prevented the landing.</param>
        /// <returns>Whether ready troops can land.</returns>
        internal bool CanLand(IReadOnlyList<Fleet> fleets, Planet planet, out bool blockedByShields)
        {
            blockedByShields = PlanetaryAssaultResolver.IsBlockedByShields(
                planet,
                _game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit
            );
            return !blockedByShields && PlanetaryAssaultResolver.HasReadyAttackers(fleets);
        }
    }
}
