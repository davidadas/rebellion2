using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Projects the galaxy and evaluates visibility using a faction's permitted information.
    /// </summary>
    public class FogOfWarQueries
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Creates visibility queries for the game.
        /// </summary>
        /// <param name="game">The authoritative game supplying the view.</param>
        public FogOfWarQueries(GameRoot game)
        {
            _game = game;
        }

        /// <summary>
        /// Determines if a faction currently has real-time visibility of a planet.
        /// </summary>
        /// <param name="planet">The planet to check visibility for.</param>
        /// <param name="faction">The faction whose visibility to evaluate.</param>
        /// <returns>True if the faction owns the planet or has an arrived fleet with ships present.</returns>
        public bool IsPlanetVisible(Planet planet, Faction faction)
        {
            return IsPlanetVisible(planet, faction, out _);
        }

        /// <summary>
        /// Determines whether a faction can observe current political changes on a planet.
        /// Core politics are public. Other planets require current ownership or fleet visibility.
        /// </summary>
        /// <param name="planet">The planet whose political state changed.</param>
        /// <param name="faction">The faction receiving the political information.</param>
        /// <returns>True when the political change is public or currently visible to the faction.</returns>
        public bool IsPlanetControlVisible(Planet planet, Faction faction)
        {
            return planet.GetParentOfType<PlanetSector>()?.SectorType == PlanetSectorType.Core
                || IsPlanetVisible(planet, faction);
        }

        /// <summary>
        /// Determines visibility while retaining the first active child snapshot for the current
        /// synchronous planet projection.
        /// </summary>
        /// <param name="planet">The planet to check visibility for.</param>
        /// <param name="faction">The faction whose visibility to evaluate.</param>
        /// <param name="activeChildren">
        /// The active authoritative children when visibility requires a fleet query; otherwise null.
        /// </param>
        /// <returns>True if the faction owns the planet or has an arrived fleet with ships present.</returns>
        private static bool IsPlanetVisible(
            Planet planet,
            Faction faction,
            out IReadOnlyList<ISceneNode> activeChildren
        )
        {
            activeChildren = null;
            if (planet.OwnerInstanceID == faction.InstanceID)
                return true;

            activeChildren = planet.GetChildren();
            return activeChildren
                .OfType<Fleet>()
                .Any(f =>
                    f.OwnerInstanceID == faction.InstanceID
                    && f.Movement == null
                    && f.HasOperationalCapitalShips()
                );
        }

        /// <summary>
        /// Builds a faction-specific galaxy view.
        /// Creates new sectors and planets. Owned visible entities remain live references;
        /// hidden and snapshotted entities are copied for display.
        /// </summary>
        /// <param name="faction">The faction to build a view for.</param>
        /// <returns>A galaxy map filtered by the faction's fog of war state.</returns>
        public GalaxyMap BuildFactionView(Faction faction)
        {
            GalaxyMap factionView = new GalaxyMap();
            IReadOnlyList<Faction> factions = _game.GetFactions();

            foreach (PlanetSector masterSector in _game.Galaxy.GetChildren<PlanetSector>())
            {
                PlanetSector viewSector = (PlanetSector)masterSector.CreateCopy();
                viewSector.SetProjectedSectorSuppression(
                    masterSector.GetSectorSuppressionDivisor()
                );
                foreach (Faction sectorFaction in factions)
                    viewSector.SetProjectedSectorSuppression(
                        sectorFaction.InstanceID,
                        masterSector.GetSectorSuppressionDivisor(sectorFaction.InstanceID)
                    );
                viewSector.SetPlanets(Enumerable.Empty<Planet>());
                viewSector.SetParent(factionView);

                faction.Fog.Snapshots.TryGetValue(
                    masterSector.InstanceID,
                    out PlanetSectorSnapshot sectorSnapshot
                );

                foreach (Planet masterPlanet in masterSector.GetChildren<Planet>())
                {
                    PlanetSnapshot planetSnapshot = null;
                    sectorSnapshot?.Planets.TryGetValue(
                        masterPlanet.InstanceID,
                        out planetSnapshot
                    );

                    bool planetIsVisible = IsPlanetVisible(
                        masterPlanet,
                        faction,
                        out IReadOnlyList<ISceneNode> activeMasterChildren
                    );
                    Planet viewPlanet;
                    if (planetIsVisible)
                    {
                        viewPlanet = BlankPlanetView(masterPlanet);
                        ApplyRealTimeView(
                            viewPlanet,
                            masterPlanet,
                            faction,
                            planetSnapshot,
                            ref activeMasterChildren
                        );
                    }
                    else
                    {
                        viewPlanet =
                            planetSnapshot == null
                                ? UnexploredPlanetView(masterPlanet)
                                : BlankPlanetView(masterPlanet);
                        ApplyKnownState(viewPlanet, masterPlanet, masterSector, planetSnapshot);
                    }

                    viewPlanet.VisitingFactionIDs = masterPlanet.WasVisitedBy(faction.InstanceID)
                        ? new List<string> { faction.InstanceID }
                        : new List<string>();

                    MergeFactionControlledUnits(viewPlanet, activeMasterChildren, faction);

                    AddObservedMissions(viewPlanet, planetSnapshot);

                    foreach (
                        Mission mission in activeMasterChildren
                            .OfType<Mission>()
                            .Where(mission => mission.GetOwnerInstanceID() == faction.InstanceID)
                    )
                    {
                        Mission viewMission = (Mission)
                            mission.CreateCopy(recursive: true, includeDisabled: true);
                        viewMission.SetParent(viewPlanet);
                        viewPlanet.AddChild(viewMission);
                    }

                    AttachDetachedChildrenToView(viewPlanet);
                    viewPlanet.SetParent(viewSector);
                    viewSector.AddChild(viewPlanet);
                }

                factionView.AddChild(viewSector);
            }

            ApplyObservedArrivals(factionView, faction);
            return factionView;
        }

        /// <summary>
        /// Projects dated arrivals on copied intelligence without advancing live units or stored reports.
        /// </summary>
        /// <param name="view">The completed faction view.</param>
        /// <param name="faction">The faction receiving the projected arrivals.</param>
        private void ApplyObservedArrivals(GalaxyMap view, Faction faction)
        {
            Dictionary<string, Planet> planets = view.GetChildren<Planet>(recursive: true)
                .ToDictionary(planet => planet.InstanceID);
            IMovable[] arrivals = view.GetChildren<IMovable>(recursive: true, includeDisabled: true)
                .Where(unit => unit.Movement?.HasObservedArrival(_game.CurrentTick) == true)
                .ToArray();
            foreach (IMovable unit in arrivals)
            {
                MovementState movement = unit.Movement;
                string destinationID =
                    movement.NextLeg?.DestinationPlanetInstanceID
                    ?? movement.DestinationPlanetInstanceID;
                if (
                    destinationID != null
                    && planets.TryGetValue(destinationID, out Planet destination)
                    && !destination.IsUnexploredView
                    && unit.GetParent() is Planet previous
                    && previous.InstanceID != destinationID
                )
                {
                    previous.RemoveChild(unit);
                    unit.SetParent(null);
                    Planet liveDestination = _game.GetSceneNodeByInstanceID<Planet>(destinationID);
                    if (
                        !IsPlanetVisible(liveDestination, faction)
                        && !destination
                            .GetChildren<ISceneNode>(recursive: true, includeDisabled: true)
                            .Any(existing => existing.InstanceID == unit.InstanceID)
                    )
                    {
                        ISceneNode[] children = destination
                            .GetChildren(includeDisabled: true)
                            .Append(unit)
                            .ToArray();
                        destination.SetChildren(
                            children.OfType<Fleet>(),
                            children.OfType<Officer>(),
                            children.OfType<Regiment>(),
                            children.OfType<SpecialForces>(),
                            children.OfType<Starfighter>(),
                            children.OfType<Mission>(),
                            children.OfType<Building>()
                        );
                        unit.SetParent(destination);
                    }
                }
                unit.Movement = null;
                if (
                    unit is IManufacturable
                    {
                        ManufacturingStatus: ManufacturingStatus.Delivering
                    } delivered
                )
                    delivered.ManufacturingStatus = ManufacturingStatus.Complete;
            }
        }

        /// <summary>
        /// Builds the officer roster the faction is entitled to inspect, without exposing officer
        /// locations that are absent from its galaxy view.
        /// </summary>
        /// <param name="factionInstanceId">The faction whose known officer roster is requested.</param>
        /// <returns>Detached copies of every officer owned by the faction.</returns>
        public IReadOnlyList<Officer> BuildKnownOfficerRoster(string factionInstanceId)
        {
            Faction faction = _game.GetFactionByOwnerInstanceID(factionInstanceId);
            if (faction == null)
                return Array.Empty<Officer>();

            return faction
                .GetOwnedUnitsByType<Officer>(includeDisabled: true)
                .Select(FogOfWarRecorder.CopyOfficerForSnapshot)
                .ToArray();
        }

        /// <summary>
        /// Adds stored mission intelligence with at least one known participant.
        /// </summary>
        /// <param name="viewPlanet">The faction-view planet receiving mission copies.</param>
        /// <param name="snapshot">The latest intelligence snapshot, if any.</param>
        private static void AddObservedMissions(Planet viewPlanet, PlanetSnapshot snapshot)
        {
            if (snapshot == null)
                return;

            foreach (Mission mission in snapshot.Missions)
            {
                if (
                    mission.GetMainParticipants(includeDisabled: true).Count == 0
                    && mission.GetDecoyParticipants(includeDisabled: true).Count == 0
                )
                    continue;

                Mission viewMission = FogOfWarRecorder.CopySnapshotForView(mission);
                viewMission.SetParent(viewPlanet);
                viewPlanet.AddChild(viewMission);
            }
        }

        /// <summary>
        /// Attaches copied child nodes to their faction-view planet.
        /// </summary>
        /// <param name="viewPlanet">The faction-view planet receiving detached children.</param>
        private static void AttachDetachedChildrenToView(Planet viewPlanet)
        {
            foreach (ISceneNode child in viewPlanet.GetChildren())
            {
                if (child.GetParent() == null)
                    child.SetParent(viewPlanet);
            }
        }

        /// <summary>
        /// Returns whether a scene node is owned by a faction.
        /// </summary>
        /// <param name="unit">The scene node to inspect.</param>
        /// <param name="faction">The faction to compare against.</param>
        /// <returns>True if the scene node owner matches the faction.</returns>
        private static bool IsOwnedBy(ISceneNode unit, Faction faction)
        {
            return unit.GetOwnerInstanceID() == faction.InstanceID;
        }

        /// <summary>
        /// Adds faction-controlled units to a planet view without duplicating existing entries.
        /// Owned units remain live references, while enemy officers held by the faction are
        /// detached copies.
        /// </summary>
        /// <param name="viewPlanet">The planet view being populated.</param>
        /// <param name="masterChildren">The active authoritative children for this planet projection.</param>
        /// <param name="faction">The faction whose view is being built.</param>
        private static void MergeFactionControlledUnits(
            Planet viewPlanet,
            IReadOnlyList<ISceneNode> masterChildren,
            Faction faction
        )
        {
            string factionId = faction.InstanceID;
            IReadOnlyList<ISceneNode> viewChildren = viewPlanet.GetChildren(includeDisabled: true);
            IEnumerable<Officer> controlledOfficers = masterChildren
                .OfType<Officer>()
                .Where(officer =>
                    officer.OwnerInstanceID == factionId && !officer.IsCaptured
                    || officer.IsCaptured && officer.CaptorInstanceID == factionId
                )
                .Select(officer =>
                    officer.OwnerInstanceID == factionId && !officer.IsCaptured
                        ? officer
                        : FogOfWarRecorder.CopyOfficerForSnapshot(officer)
                );

            HashSet<string> instanceIds = new();
            viewPlanet.SetChildren(
                MergeMissingByInstanceID(
                    viewChildren.OfType<Fleet>(),
                    masterChildren
                        .OfType<Fleet>()
                        .Where(fleet =>
                            fleet.OwnerInstanceID == factionId
                            && fleet.GetChildren<CapitalShip>().Count > 0
                        ),
                    instanceIds
                ),
                MergeMissingByInstanceID(
                    viewChildren.OfType<Officer>(),
                    controlledOfficers,
                    instanceIds
                ),
                MergeMissingByInstanceID(
                    viewChildren.OfType<Regiment>(),
                    masterChildren
                        .OfType<Regiment>()
                        .Where(unit => unit.OwnerInstanceID == factionId),
                    instanceIds
                ),
                MergeMissingByInstanceID(
                    viewChildren.OfType<SpecialForces>(),
                    masterChildren
                        .OfType<SpecialForces>()
                        .Where(unit => unit.OwnerInstanceID == factionId),
                    instanceIds
                ),
                MergeMissingByInstanceID(
                    viewChildren.OfType<Starfighter>(),
                    masterChildren
                        .OfType<Starfighter>()
                        .Where(unit => unit.OwnerInstanceID == factionId),
                    instanceIds
                ),
                viewChildren.OfType<Mission>(),
                viewChildren.OfType<Building>()
            );
        }

        /// <summary>
        /// Appends nodes whose instance IDs are not already represented in a projected collection.
        /// </summary>
        /// <param name="existing">The existing.</param>
        /// <param name="additions">The additions.</param>
        /// <param name="instanceIds">Membership workspace cleared for this entity category.</param>
        /// <typeparam name="T">The scene-node type being merged.</typeparam>
        /// <returns>The existing nodes followed by additions with previously unseen instance IDs.</returns>
        private static IEnumerable<T> MergeMissingByInstanceID<T>(
            IEnumerable<T> existing,
            IEnumerable<T> additions,
            HashSet<string> instanceIds
        )
            where T : ISceneNode
        {
            List<T> merged = existing.ToList();
            instanceIds.Clear();
            foreach (T node in merged)
                instanceIds.Add(node.InstanceID);
            merged.AddRange(additions.Where(node => instanceIds.Add(node.InstanceID)));
            return merged;
        }

        /// <summary>
        /// Selects the visible representation for a unit in a faction view.
        /// </summary>
        /// <typeparam name="T">The scene node type being viewed.</typeparam>
        /// <param name="unit">The source unit.</param>
        /// <param name="faction">The faction whose view is being built.</param>
        /// <returns>The live unit for owned nodes, otherwise a copied view.</returns>
        private static T ViewUnit<T>(T unit, Faction faction)
            where T : class, ISceneNode
        {
            return IsOwnedBy(unit, faction) ? unit : FogOfWarRecorder.CopyEntityForSnapshot(unit);
        }

        /// <summary>
        /// Returns whether a unit is visible without access to manufacturing intelligence.
        /// </summary>
        /// <param name="unit">The unit to inspect.</param>
        /// <param name="faction">The faction whose visibility is being evaluated.</param>
        /// <returns>True for owned units and units no longer under construction.</returns>
        private static bool IsVisibleWithoutManufacturingIntelligence(
            ISceneNode unit,
            Faction faction
        )
        {
            return IsOwnedBy(unit, faction)
                || (
                    FogOfWarRecorder.IsObservableAtPlanet(unit, faction.InstanceID)
                    && (
                        unit is not IManufacturable manufacturable
                        || manufacturable.GetManufacturingStatus() != ManufacturingStatus.Building
                    )
                );
        }

        /// <summary>
        /// Returns whether an incoming facility reserves capacity at a planet owned by the viewer.
        /// </summary>
        /// <param name="building">The facility to inspect.</param>
        /// <param name="destination">The planet containing the incoming facility.</param>
        /// <param name="faction">The faction whose planet view is being built.</param>
        /// <returns>True when the facility is currently being delivered to the faction's planet.</returns>
        private static bool IsInboundFacilityAtOwnedPlanet(
            Building building,
            Planet destination,
            Faction faction
        )
        {
            return building.ManufacturingStatus == ManufacturingStatus.Delivering
                && building.Movement != null
                && string.Equals(
                    destination.GetOwnerInstanceID(),
                    faction.InstanceID,
                    StringComparison.Ordinal
                );
        }

        /// <summary>
        /// Creates a planet view shell with all entity lists cleared, ready to be populated
        /// by one of the three visibility branches.
        /// </summary>
        /// <param name="masterPlanet">The source planet to copy structure from.</param>
        /// <returns>A blank planet view with empty entity lists.</returns>
        private Planet BlankPlanetView(Planet masterPlanet)
        {
            Planet viewPlanet = (Planet)masterPlanet.CreateCopy();
            viewPlanet.SetChildren(
                Enumerable.Empty<Fleet>(),
                Enumerable.Empty<Officer>(),
                Enumerable.Empty<Regiment>(),
                Enumerable.Empty<SpecialForces>(),
                Enumerable.Empty<Starfighter>(),
                Enumerable.Empty<Mission>(),
                Enumerable.Empty<Building>()
            );
            viewPlanet.ManufacturingQueue =
                new Dictionary<ManufacturingType, List<IManufacturable>>();
            viewPlanet.VisitingFactionIDs = new List<string>();
            viewPlanet.PopularSupport = new Dictionary<string, int>();
            return viewPlanet;
        }

        /// <summary>
        /// Populates a view planet from live master state. The faction has direct visibility
        /// because it owns the planet or has a fleet present.
        /// </summary>
        /// <param name="viewPlanet">The view planet to populate.</param>
        /// <param name="masterPlanet">The authoritative planet data source.</param>
        /// <param name="faction">The faction whose view is being built.</param>
        /// <param name="planetSnapshot">The prior snapshot for the planet, if any.</param>
        /// <param name="activeMasterChildren">
        /// The active authoritative children already read for visibility, or null when the owner
        /// fast path did not need them.
        /// </param>
        private void ApplyRealTimeView(
            Planet viewPlanet,
            Planet masterPlanet,
            Faction faction,
            PlanetSnapshot planetSnapshot,
            ref IReadOnlyList<ISceneNode> activeMasterChildren
        )
        {
            activeMasterChildren ??= masterPlanet.GetChildren();
            viewPlanet.OwnerInstanceID = masterPlanet.OwnerInstanceID;
            viewPlanet.PopularSupport = new Dictionary<string, int>(masterPlanet.PopularSupport);
            viewPlanet.NumRawResourceNodes = masterPlanet.NumRawResourceNodes;
            viewPlanet.AllocatedEnergy = masterPlanet.GetEnergyUsed();

            IEnumerable<Officer> officers = activeMasterChildren
                .OfType<Officer>()
                .Where(officer =>
                    FogOfWarRecorder.IsObservableAtPlanet(officer, faction.InstanceID)
                )
                .Select(officer =>
                    IsOwnedBy(officer, faction) && !officer.IsCaptured
                        ? officer
                        : FogOfWarRecorder.CopyOfficerForSnapshot(officer)
                );
            IEnumerable<Fleet> fleets = activeMasterChildren
                .OfType<Fleet>()
                .Where(fleet =>
                    fleet.GetChildren<CapitalShip>().Count > 0
                    && FogOfWarRecorder.IsObservableAtPlanet(fleet, faction.InstanceID)
                )
                .Select(fleet =>
                    IsOwnedBy(fleet, faction)
                        ? fleet
                        : FogOfWarRecorder.CopyObservedFleetForSnapshot(fleet, faction.InstanceID)
                )
                .Where(fleet => fleet != null);
            IEnumerable<Regiment> regiments = activeMasterChildren
                .OfType<Regiment>()
                .Where(regiment => IsVisibleWithoutManufacturingIntelligence(regiment, faction))
                .Select(regiment => ViewUnit(regiment, faction));
            IEnumerable<SpecialForces> specialForces = activeMasterChildren
                .OfType<SpecialForces>()
                .Where(unit => IsVisibleWithoutManufacturingIntelligence(unit, faction))
                .Select(unit => ViewUnit(unit, faction));
            IEnumerable<Starfighter> starfighters = activeMasterChildren
                .OfType<Starfighter>()
                .Where(starfighter =>
                    IsVisibleWithoutManufacturingIntelligence(starfighter, faction)
                )
                .Select(starfighter => ViewUnit(starfighter, faction));
            IEnumerable<Building> buildings = activeMasterChildren
                .OfType<Building>()
                .Where(building =>
                    IsVisibleWithoutManufacturingIntelligence(building, faction)
                    || IsInboundFacilityAtOwnedPlanet(building, masterPlanet, faction)
                )
                .Select(building => ViewUnit(building, faction));

            viewPlanet.SetChildren(
                fleets,
                officers,
                regiments,
                specialForces,
                starfighters,
                viewPlanet.GetChildren<Mission>(includeDisabled: true),
                buildings
            );

            if (masterPlanet.OwnerInstanceID == faction.InstanceID)
                viewPlanet.ManufacturingQueue = CopyLiveManufacturingQueue(masterPlanet);
            else
                ApplyManufacturingIntelligence(viewPlanet, planetSnapshot);

            ApplyIncomingFleetIntelligence(viewPlanet, planetSnapshot, faction);
        }

        /// <summary>
        /// Applies public Core politics and any previously observed intelligence outside live visibility.
        /// </summary>
        /// <param name="viewPlanet">The view planet to populate.</param>
        /// <param name="masterPlanet">The authoritative planet data source.</param>
        /// <param name="masterSector">The sector containing the planet.</param>
        /// <param name="planetSnapshot">The prior snapshot, or null for an unexplored world.</param>
        private void ApplyKnownState(
            Planet viewPlanet,
            Planet masterPlanet,
            PlanetSector masterSector,
            PlanetSnapshot planetSnapshot
        )
        {
            if (masterSector.SectorType == PlanetSectorType.Core)
            {
                viewPlanet.IsInUprising = masterPlanet.IsInUprising;
                viewPlanet.PopularSupport = new Dictionary<string, int>(
                    masterPlanet.PopularSupport
                );
            }
            else if (planetSnapshot != null)
            {
                viewPlanet.IsInUprising = planetSnapshot.IsInUprising;
                viewPlanet.PopularSupport = new Dictionary<string, int>(
                    planetSnapshot.PopularSupport
                );
            }

            if (planetSnapshot == null)
                return;

            viewPlanet.OwnerInstanceID = planetSnapshot.OwnerInstanceID;
            viewPlanet.IsColonized = planetSnapshot.IsColonized;
            viewPlanet.IsDestroyed = planetSnapshot.IsDestroyed;
            viewPlanet.IsHeadquarters = planetSnapshot.IsHeadquarters;
            viewPlanet.EnergyCapacity = planetSnapshot.EnergyCapacity;
            viewPlanet.AllocatedEnergy = planetSnapshot.AllocatedEnergy;
            viewPlanet.NumRawResourceNodes = planetSnapshot.NumRawResourceNodes;

            viewPlanet.SetChildren(
                planetSnapshot.Fleets.Select(FogOfWarRecorder.CopySnapshotForView),
                planetSnapshot.Officers.Select(FogOfWarRecorder.CopySnapshotForView),
                planetSnapshot.Regiments.Select(FogOfWarRecorder.CopySnapshotForView),
                planetSnapshot.SpecialForces.Select(FogOfWarRecorder.CopySnapshotForView),
                planetSnapshot.Starfighters.Select(FogOfWarRecorder.CopySnapshotForView),
                viewPlanet.GetChildren<Mission>(includeDisabled: true),
                planetSnapshot.Buildings.Select(FogOfWarRecorder.CopySnapshotForView)
            );
            ApplyManufacturingQueue(viewPlanet, planetSnapshot);
        }

        /// <summary>
        /// Adds incoming enemy fleets revealed by espionage to an otherwise live planet view.
        /// </summary>
        /// <param name="viewPlanet">The faction-view planet receiving known incoming fleets.</param>
        /// <param name="snapshot">The latest intelligence snapshot, if any.</param>
        /// <param name="faction">The faction whose view is being built.</param>
        private void ApplyIncomingFleetIntelligence(
            Planet viewPlanet,
            PlanetSnapshot snapshot,
            Faction faction
        )
        {
            if (
                snapshot == null
                || (
                    !snapshot.HasIntelligence(PlanetIntelligenceCategory.CapitalShips)
                    && !snapshot.HasIntelligence(PlanetIntelligenceCategory.Fleets)
                )
            )
                return;

            foreach (
                Fleet fleet in snapshot.Fleets.Where(fleet =>
                    fleet.Movement != null
                    && !fleet.Movement.HasObservedArrival(_game.CurrentTick)
                    && viewPlanet
                        .GetChildren<Fleet>(includeDisabled: true)
                        .All(current => current.InstanceID != fleet.InstanceID)
                )
            )
            {
                Fleet fleetCopy = FogOfWarRecorder.CopyObservedFleetForSnapshot(
                    fleet,
                    faction.InstanceID,
                    includeManufacturing: true,
                    includeInTransit: true
                );
                if (fleetCopy != null)
                    viewPlanet.AddChild(fleetCopy);
            }
        }

        /// <summary>
        /// Copies a planet's live manufacturing queue collections for a faction view.
        /// </summary>
        /// <param name="planet">The planet supplying the live queues.</param>
        /// <returns>A copied queue dictionary containing the live item references.</returns>
        private static Dictionary<
            ManufacturingType,
            List<IManufacturable>
        > CopyLiveManufacturingQueue(Planet planet)
        {
            return planet.ManufacturingQueue.ToDictionary(
                entry => entry.Key,
                entry => new List<IManufacturable>(entry.Value)
            );
        }

        /// <summary>
        /// Applies previously observed unfinished units and queue contents to a planet view.
        /// </summary>
        /// <param name="viewPlanet">The faction-view planet to update.</param>
        /// <param name="snapshot">The snapshot containing manufacturing intelligence.</param>
        private static void ApplyManufacturingIntelligence(
            Planet viewPlanet,
            PlanetSnapshot snapshot
        )
        {
            if (snapshot?.HasManufacturingIntelligence != true)
                return;

            FogOfWarRecorder.MergeManufacturingEntities(viewPlanet, snapshot.Regiments);
            FogOfWarRecorder.MergeManufacturingEntities(viewPlanet, snapshot.SpecialForces);
            FogOfWarRecorder.MergeManufacturingEntities(viewPlanet, snapshot.Buildings);
            FogOfWarRecorder.MergeManufacturingEntities(viewPlanet, snapshot.Starfighters);
            ApplyManufacturingQueue(viewPlanet, snapshot);
        }

        /// <summary>
        /// Rebuilds a faction-view manufacturing queue from observed snapshot items.
        /// </summary>
        /// <param name="planet">The faction-view planet to update.</param>
        /// <param name="snapshot">The snapshot containing observed queue items.</param>
        private static void ApplyManufacturingQueue(Planet planet, PlanetSnapshot snapshot)
        {
            if (snapshot?.HasManufacturingIntelligence != true)
                return;

            planet.ManufacturingQueue = snapshot
                .ManufacturingQueueItems.Select(item =>
                    FogOfWarRecorder.CopySnapshotForView(item) as IManufacturable
                )
                .Where(item => item != null)
                .GroupBy(item => item.GetManufacturingType())
                .ToDictionary(group => group.Key, group => group.ToList());
        }

        /// <summary>
        /// Creates a view planet for a completely unexplored location. No ownership or
        /// entity data is surfaced.
        /// </summary>
        /// <param name="masterPlanet">The authoritative planet data source.</param>
        /// <returns>A planet view containing only the data visible for an unexplored planet.</returns>
        private Planet UnexploredPlanetView(Planet masterPlanet)
        {
            Planet viewPlanet = new Planet
            {
                TypeID = masterPlanet.TypeID,
                InstanceID = masterPlanet.InstanceID,
                DisplayName = masterPlanet.DisplayName,
                PlanetDataId = masterPlanet.PlanetDataId,
                PositionX = masterPlanet.PositionX,
                PositionY = masterPlanet.PositionY,
                PlanetIconPath = masterPlanet.PlanetIconPath,
                IsUnexploredView = true,
            };

            viewPlanet.SetChildren(
                Enumerable.Empty<Fleet>(),
                Enumerable.Empty<Officer>(),
                Enumerable.Empty<Regiment>(),
                Enumerable.Empty<SpecialForces>(),
                Enumerable.Empty<Starfighter>(),
                Enumerable.Empty<Mission>(),
                Enumerable.Empty<Building>()
            );

            return viewPlanet;
        }
    }
}
