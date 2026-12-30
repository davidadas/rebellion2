using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Records and invalidates faction intelligence at the time an observation is made.
    /// </summary>
    public class FogOfWarCommands
    {
        private readonly GameRoot _game;
        private readonly FogOfWarRecorder _recorder;

        /// <summary>
        /// Creates a FogOfWarCommands for the given game instance.
        /// </summary>
        /// <param name="game">The game instance.</param>
        public FogOfWarCommands(GameRoot game)
            : this(game, new FogOfWarRecorder()) { }

        /// <summary>
        /// Creates fog-of-war operations using the supplied intelligence recorder.
        /// </summary>
        /// <param name="game">The active game graph.</param>
        /// <param name="recorder">The recorder shared with intelligence lifecycle handling.</param>
        internal FogOfWarCommands(GameRoot game, FogOfWarRecorder recorder)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
        }

        /// <summary>
        /// Records the current state of a registered planet for a registered faction.
        /// </summary>
        /// <param name="faction">The faction receiving the observation.</param>
        /// <param name="planet">The planet being observed.</param>
        /// <param name="observedAtTick">The tick represented by the observation, or the current tick.</param>
        /// <returns>True when the observation was recorded.</returns>
        public bool TryRecordPlanetSnapshot(
            Faction faction,
            Planet planet,
            int? observedAtTick = null
        )
        {
            Faction liveFaction = FindFaction(faction?.InstanceID);
            Planet livePlanet = string.IsNullOrEmpty(planet?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<Planet>(planet.InstanceID);
            PlanetSector sector = livePlanet?.GetParentOfType<PlanetSector>();
            if (liveFaction == null || livePlanet == null || sector == null)
                return false;

            CaptureSnapshot(liveFaction, livePlanet, sector, observedAtTick ?? _game.CurrentTick);
            return true;
        }

        /// <summary>
        /// Records registered planets in source order while sharing one transient observation index.
        /// </summary>
        /// <param name="faction">The registered faction receiving the observations.</param>
        /// <param name="planets">The planets selected by the caller's existing visibility rules.</param>
        /// <param name="observedAtTick">The observation tick, or the current game tick.</param>
        /// <returns>True when at least one planet was recorded. Unavailable planets are skipped.</returns>
        public bool TryRecordPlanetSnapshots(
            Faction faction,
            IEnumerable<Planet> planets,
            int? observedAtTick = null
        ) => RecordVisiblePlanets(faction, planets, observedAtTick);

        /// <summary>
        /// Records registered planets in source order while sharing one transient observation index.
        /// </summary>
        /// <param name="faction">The registered faction receiving the observations.</param>
        /// <param name="planets">The planets selected by the caller's existing visibility rules.</param>
        /// <param name="observedAtTick">The observation tick, or the current game tick.</param>
        /// <param name="activeChildren">The optional occupancy lookup for a synchronous visibility refresh.</param>
        /// <returns>True when at least one planet was recorded.</returns>
        internal bool RecordVisiblePlanets(
            Faction faction,
            IEnumerable<Planet> planets,
            int? observedAtTick = null,
            Func<Planet, IReadOnlyList<ISceneNode>> activeChildren = null
        )
        {
            if (planets == null)
                return false;

            return _recorder.RecordPlanetSnapshots(
                ResolvePlanetObservations(faction, planets, observedAtTick),
                activeChildren
            );
        }

        /// <summary>
        /// Resolves one registered observation only after the preceding observation has been recorded.
        /// </summary>
        /// <param name="faction">The requested observing faction.</param>
        /// <param name="planets">The lazily selected planets in source order.</param>
        /// <param name="observedAtTick">The fixed observation tick, or null to read the current tick per item.</param>
        /// <returns>The valid observations resolved in the same order as individual commands.</returns>
        private IEnumerable<(
            Faction Faction,
            Planet Planet,
            PlanetSector Sector,
            int Tick
        )> ResolvePlanetObservations(
            Faction faction,
            IEnumerable<Planet> planets,
            int? observedAtTick
        )
        {
            foreach (Planet planet in planets)
            {
                Faction liveFaction = FindFaction(faction?.InstanceID);
                Planet livePlanet = string.IsNullOrEmpty(planet?.InstanceID)
                    ? null
                    : _game.GetSceneNodeByInstanceID<Planet>(planet.InstanceID);
                PlanetSector sector = livePlanet?.GetParentOfType<PlanetSector>();
                if (liveFaction != null && livePlanet != null && sector != null)
                    yield return (
                        liveFaction,
                        livePlanet,
                        sector,
                        observedAtTick ?? _game.CurrentTick
                    );
            }
        }

        /// <summary>
        /// Records the planet knowledge retained when a registered faction loses control.
        /// </summary>
        /// <param name="faction">The faction that lost control.</param>
        /// <param name="planet">The planet whose control changed.</param>
        /// <param name="observedAtTick">The tick represented by the observation, or the current tick.</param>
        /// <returns>True when the observation was recorded.</returns>
        internal bool RecordPlanetLoss(Faction faction, Planet planet, int? observedAtTick = null)
        {
            Faction liveFaction = FindFaction(faction?.InstanceID);
            Planet livePlanet = string.IsNullOrEmpty(planet?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<Planet>(planet.InstanceID);
            PlanetSector sector = livePlanet?.GetParentOfType<PlanetSector>();
            if (liveFaction == null || livePlanet == null || sector == null)
                return false;

            _recorder.RecordPlanetLossSnapshot(
                liveFaction,
                livePlanet,
                sector,
                observedAtTick ?? _game.CurrentTick
            );
            return true;
        }

        /// <summary>
        /// Records one selected observation without revealing unrelated units on its planet.
        /// </summary>
        /// <param name="faction">The faction receiving the observation.</param>
        /// <param name="entity">The selected entity, including any observed manifest.</param>
        /// <param name="observedAtTick">The tick represented by the observation, or the current tick.</param>
        /// <returns>True when the selected observation was recorded.</returns>
        public bool TryRecordEntitySnapshot(
            Faction faction,
            ISceneNode entity,
            int? observedAtTick = null
        ) => TryRecordEntitySnapshots(faction, new[] { entity }, observedAtTick);

        /// <summary>
        /// Records selected registered entities for a registered faction.
        /// </summary>
        /// <param name="faction">The faction receiving the observations.</param>
        /// <param name="entities">The entities being observed.</param>
        /// <param name="observedAtTick">The tick represented by the observations, or the current tick.</param>
        /// <returns>True when at least one entity was recorded. Unavailable observations are skipped.</returns>
        public bool TryRecordEntitySnapshots(
            Faction faction,
            IEnumerable<ISceneNode> entities,
            int? observedAtTick = null
        )
        {
            Faction liveFaction = FindFaction(faction?.InstanceID);
            List<ISceneNode> observations = (entities ?? Enumerable.Empty<ISceneNode>())
                .Where(entity => entity != null && !string.IsNullOrEmpty(entity.InstanceID))
                .ToList();
            if (liveFaction == null || observations.Count == 0)
                return false;

            return _recorder.RecordSelectedObservations(
                _game,
                liveFaction,
                observations,
                observedAtTick ?? _game.CurrentTick
            );
        }

        /// <summary>
        /// Records current intelligence from one category at a registered planet.
        /// </summary>
        /// <param name="faction">The faction receiving the intelligence.</param>
        /// <param name="planet">The planet supplying current intelligence.</param>
        /// <param name="category">The category to refresh.</param>
        /// <param name="includeDescendants">Whether descendants of matching planet children are included.</param>
        /// <param name="observedAtTick">The tick represented by the intelligence, or the current tick.</param>
        /// <returns>True when the faction, planet, and category were valid.</returns>
        public bool TryRecordPlanetIntelligence(
            Faction faction,
            Planet planet,
            PlanetIntelligenceCategory category,
            bool includeDescendants = true,
            int? observedAtTick = null
        )
        {
            Faction liveFaction = FindFaction(faction?.InstanceID);
            Planet livePlanet = string.IsNullOrEmpty(planet?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<Planet>(planet.InstanceID);
            PlanetSector sector = livePlanet?.GetParentOfType<PlanetSector>();
            if (
                liveFaction == null
                || livePlanet == null
                || sector == null
                || category == PlanetIntelligenceCategory.None
            )
                return false;

            _recorder.RecordIntelligenceSnapshot(
                liveFaction,
                livePlanet,
                sector,
                observedAtTick ?? _game.CurrentTick,
                category,
                includeDescendants
            );
            return true;
        }

        /// <summary>
        /// Records a planet's current ownership for the factions observing it.
        /// </summary>
        /// <param name="planet">The planet whose ownership is observed.</param>
        /// <param name="observers">The factions receiving a current ownership observation.</param>
        /// <param name="observedAtTick">The tick represented by the observation, or the current tick.</param>
        /// <returns>True when ownership was recorded for at least one faction.</returns>
        public bool TryRecordPlanetOwnership(
            Planet planet,
            IEnumerable<Faction> observers,
            int? observedAtTick = null
        )
        {
            Planet livePlanet = string.IsNullOrEmpty(planet?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<Planet>(planet.InstanceID);
            PlanetSector sector = livePlanet?.GetParentOfType<PlanetSector>();
            if (livePlanet == null || sector == null)
                return false;

            HashSet<string> observerIds = new HashSet<string>(
                (observers ?? Enumerable.Empty<Faction>())
                    .Where(faction => faction != null)
                    .Select(faction => faction.InstanceID)
            );
            bool recorded = false;
            foreach (Faction faction in _game.GetFactions())
            {
                if (!observerIds.Contains(faction.InstanceID))
                    continue;

                recorded = true;
                _recorder.RecordPlanetOwnershipSnapshot(
                    faction,
                    livePlanet,
                    sector,
                    observedAtTick ?? _game.CurrentTick
                );
            }

            return recorded;
        }

        /// <summary>
        /// Removes a registered entity from one faction's remembered observations.
        /// </summary>
        /// <param name="faction">The faction whose observations are updated.</param>
        /// <param name="entityId">The registered entity identifier to forget.</param>
        /// <returns>True when the request identified a registered faction and entity.</returns>
        public bool TryForgetEntityIntel(Faction faction, string entityId)
        {
            Faction liveFaction = FindFaction(faction?.InstanceID);
            if (liveFaction == null || string.IsNullOrEmpty(entityId))
                return false;

            RemoveEntityFromSnapshots(liveFaction, entityId);
            return true;
        }

        /// <summary>
        /// Removes the remembered location of an entity when it is known to be absent there.
        /// </summary>
        /// <param name="faction">The faction whose observations are updated.</param>
        /// <param name="entityId">The registered entity identifier.</param>
        /// <param name="location">The registered planet where the entity is absent.</param>
        /// <returns>True when the faction and planet are registered and the entity identifier is valid.</returns>
        public bool TryForgetEntityIntelAtPlanet(Faction faction, string entityId, Planet location)
        {
            Faction liveFaction = FindFaction(faction?.InstanceID);
            Planet livePlanet = string.IsNullOrEmpty(location?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<Planet>(location.InstanceID);
            if (liveFaction == null || string.IsNullOrEmpty(entityId) || livePlanet == null)
                return false;

            _recorder.RemoveEntityFromPlanetSnapshot(liveFaction, entityId, livePlanet.InstanceID);
            return true;
        }

        /// <summary>
        /// Captures a snapshot of a planet for a faction.
        /// </summary>
        /// <param name="faction">The faction receiving the snapshot.</param>
        /// <param name="planet">The planet being observed.</param>
        /// <param name="sector">The sector containing the planet.</param>
        /// <param name="currentTick">The tick when the snapshot is captured.</param>
        private void CaptureSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick
        )
        {
            _recorder.RecordPlanetSnapshot(faction, planet, sector, currentTick);
        }

        /// <summary>
        /// Removes an entity from all saved planet snapshots for a faction.
        /// </summary>
        /// <param name="faction">The faction whose snapshots are updated.</param>
        /// <param name="entityId">The entity instance ID to remove.</param>
        private void RemoveEntityFromSnapshots(Faction faction, string entityId)
        {
            _recorder.RemoveEntityFromSnapshots(faction, entityId);
        }

        /// <summary>
        /// Resolves a faction without throwing when an optional owner identifier is absent.
        /// </summary>
        /// <param name="factionId">The faction identifier.</param>
        /// <returns>The matching faction, or null.</returns>
        private Faction FindFaction(string factionId)
        {
            if (!string.IsNullOrEmpty(factionId))
                foreach (Faction faction in _game.GetFactions())
                    if (faction.InstanceID == factionId)
                        return faction;
            return null;
        }
    }
}
