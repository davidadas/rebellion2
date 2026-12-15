using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;

namespace Rebellion.Generation
{
    /// <summary>
    /// Seeds starting intelligence using the selected difficulty's exploration and category rules.
    /// Explicit <see cref="StartingPlanet.VisibleToFactionIDs"/> grants take precedence.
    /// </summary>
    public sealed class FogOfWarSeeder : IGameSeeder
    {
        /// <summary>
        /// Seeds initial fog-of-war visibility against the assembled game in the
        /// generation context.
        /// </summary>
        /// <param name="ctx">The generation context.</param>
        public void Seed(GenerationContext ctx)
        {
            SeedVisibility(
                ctx.Game,
                ctx.Config,
                ctx.Config.GetStartingIntelligence(ctx.Summary.Difficulty)
            );
        }

        /// <summary>
        /// Seeds initial fog-of-war visibility against an assembled game.
        /// </summary>
        /// <param name="game">The game whose visibility is seeded.</param>
        /// <param name="config">The generation config (read for visibility overrides).</param>
        /// <param name="profile">The selected difficulty's starting visibility rules.</param>
        private void SeedVisibility(
            GameRoot game,
            GameGenerationConfig config,
            StartingIntelligenceProfile profile
        )
        {
            const int startingTick = 0;
            FogOfWarRecorder fog = new FogOfWarRecorder();
            HashSet<(string PlanetID, string ViewerFactionID)> visibilityOverrides =
                CollectStartingVisibilityOverrides(game, config);
            PlanetIntelligenceCategory categories =
                PlanetIntelligenceCategory.Planet
                | PlanetIntelligenceCategory.Regiments
                | PlanetIntelligenceCategory.Starfighters;
            if (profile.RevealAgents)
                categories |=
                    PlanetIntelligenceCategory.Officers | PlanetIntelligenceCategory.SpecialForces;
            if (profile.RevealFleets)
                categories |= PlanetIntelligenceCategory.CapitalShips;
            if (profile.RevealBuildings)
                categories |= PlanetIntelligenceCategory.Buildings;

            foreach (PlanetSector sector in game.Galaxy.GetChildren<PlanetSector>())
            {
                foreach (Faction faction in game.GetFactions())
                {
                    foreach (Planet planet in sector.GetChildren<Planet>())
                    {
                        if (visibilityOverrides.Contains((planet.InstanceID, faction.InstanceID)))
                        {
                            fog.RecordPlanetSnapshot(faction, planet, sector, startingTick);
                            continue;
                        }

                        if (
                            profile.StartWithUnexploredPlanets
                            || !IsForeignCorePlanet(sector, planet, faction)
                        )
                            continue;

                        if (profile.RevealAgents && profile.RevealFleets && profile.RevealBuildings)
                        {
                            fog.RecordPlanetSnapshot(faction, planet, sector, startingTick);
                        }
                        else
                        {
                            fog.RecordIntelligenceSnapshot(
                                faction,
                                planet,
                                sector,
                                startingTick,
                                categories,
                                includeDescendants: false
                            );
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Returns true when the planet sits in a core sector and is owned by some
        /// faction other than the viewer.
        /// </summary>
        /// <param name="sector">The sector containing the planet.</param>
        /// <param name="planet">The candidate planet.</param>
        /// <param name="viewer">The faction whose visibility is being decided.</param>
        /// <returns>True when the viewer should see the planet as a foreign core planet.</returns>
        private bool IsForeignCorePlanet(PlanetSector sector, Planet planet, Faction viewer)
        {
            return sector.SectorType == PlanetSectorType.Core
                && planet.OwnerInstanceID != viewer.InstanceID;
        }

        /// <summary>
        /// Walks the configured faction setups and collects every (planet, viewer-faction)
        /// pair that should grant starting visibility regardless of sector type.
        /// </summary>
        /// <param name="game">The game containing the live planet instances.</param>
        /// <param name="config">The generation config.</param>
        /// <returns>The set of (planet, viewer) overrides used to seed fog of war.</returns>
        private HashSet<(
            string PlanetID,
            string ViewerFactionID
        )> CollectStartingVisibilityOverrides(GameRoot game, GameGenerationConfig config)
        {
            HashSet<(string, string)> overrides = new HashSet<(string, string)>();
            Dictionary<string, Planet> planetsByTypeId = game
                .Galaxy.GetChildren<PlanetSector>()
                .SelectMany(sector => sector.GetChildren<Planet>())
                .Where(planet => !string.IsNullOrEmpty(planet.TypeID))
                .ToDictionary(planet => planet.TypeID);

            foreach (FactionSetup factionSetup in config.GalaxyClassification.FactionSetups)
            {
                if (factionSetup.StartingPlanets == null)
                {
                    continue;
                }

                foreach (StartingPlanet startingPlanet in factionSetup.StartingPlanets)
                {
                    if (
                        string.IsNullOrEmpty(startingPlanet.PlanetTypeID)
                        || startingPlanet.VisibleToFactionIDs == null
                    )
                    {
                        continue;
                    }

                    if (
                        !planetsByTypeId.TryGetValue(
                            startingPlanet.PlanetTypeID,
                            out Planet visiblePlanet
                        )
                    )
                    {
                        continue;
                    }

                    foreach (string viewerFactionId in startingPlanet.VisibleToFactionIDs)
                    {
                        overrides.Add((visiblePlanet.InstanceID, viewerFactionId));
                    }
                }
            }
            return overrides;
        }
    }
}
