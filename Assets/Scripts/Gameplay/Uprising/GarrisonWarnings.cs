using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Tracks garrison thresholds so notifications fire once per change.
    /// </summary>
    internal sealed class GarrisonWarnings
    {
        private readonly Dictionary<Planet, int> _garrisonSurplusByPlanet = new();
        private readonly GameRoot _game;
        private readonly GarrisonRules _rules;

        /// <summary>
        /// Tracks garrison thresholds so notifications fire once per change.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="rules">Garrison strength and control rules.</param>
        public GarrisonWarnings(GameRoot game, GarrisonRules rules)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            InitializeGarrisonSurplus();
        }

        /// <summary>
        /// Captures the initial garrison surplus for every planet.
        /// </summary>
        private void InitializeGarrisonSurplus()
        {
            foreach (Planet planet in _game.GetSceneNodesByType<Planet>())
            {
                Faction faction = _rules.GetControllingFaction(planet);
                _garrisonSurplusByPlanet[planet] =
                    faction == null ? 0 : _rules.CalculateGarrisonSurplus(planet, faction);
            }
        }

        /// <summary>
        /// Records a near-uprising warning only when an observed change crosses the garrison threshold.
        /// Loading a world establishes a silent baseline instead of replaying earlier notifications.
        /// </summary>
        /// <param name="planet">The planet affected by a completed change.</param>
        /// <param name="results">The collection receiving a new warning.</param>
        internal void RecordGarrisonWarning(Planet planet, List<GameResult> results)
        {
            if (!planet.IsActive())
            {
                _garrisonSurplusByPlanet[planet] = 0;
                return;
            }
            Faction faction = _rules.GetControllingFaction(planet);
            int current = faction == null ? 0 : _rules.CalculateGarrisonSurplus(planet, faction);
            int previous = _garrisonSurplusByPlanet.TryGetValue(planet, out int stored)
                ? stored
                : current;
            _garrisonSurplusByPlanet[planet] = current;
            if (
                faction != null
                && !planet.IsInUprising
                && current == 0
                && previous != 0
                && GarrisonRules.CountControllingRegiments(planet, faction) > 0
            )
                results.Add(
                    new PlanetNearUprisingResult { Planet = planet, Tick = _game.CurrentTick }
                );
        }

        /// <summary>
        /// Clears the warning baseline when a planet loses its controller.
        /// </summary>
        /// <param name="planet">The uncontrolled planet.</param>
        internal void Reset(Planet planet) => _garrisonSurplusByPlanet[planet] = 0;
    }
}
