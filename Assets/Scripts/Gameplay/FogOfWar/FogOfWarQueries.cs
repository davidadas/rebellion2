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
        /// Evaluates current visibility using the active children captured for this observation.
        /// </summary>
        /// <param name="planet">The authoritative planet being evaluated.</param>
        /// <param name="faction">The observing faction.</param>
        /// <param name="activeChildren">The planet's active children for the current refresh.</param>
        /// <returns>Whether the faction owns the planet or has an operational fleet present.</returns>
        internal bool IsPlanetVisible(
            Planet planet,
            Faction faction,
            IReadOnlyList<ISceneNode> activeChildren
        )
        {
            return planet.OwnerInstanceID == faction.InstanceID
                || HasVisibleFleet(activeChildren, faction.InstanceID);
        }

        /// <summary>
        /// Checks whether the last report still puts a unit or its carrier en route.
        /// </summary>
        /// <param name="faction">The faction holding the report.</param>
        /// <param name="planet">The location checked by the mission.</param>
        /// <param name="entityId">The selected target's instance ID.</param>
        /// <returns>True if the report predicts an arrival after the current tick.</returns>
        internal bool HasPendingArrival(Faction faction, Planet planet, string entityId)
        {
            PlanetSnapshot snapshot = faction?.Fog.GetPlanetSnapshot(planet.InstanceID);
            if (snapshot == null)
                return false;

            // Stored reports have child lists but no parent links after a save is loaded.
            bool ContainsIncomingTarget(ISceneNode node, bool inTransit)
            {
                if (
                    node is IMovable
                    {
                        Movement: { IsObservation: true, ObservedAtTick: not null } movement
                    }
                )
                    inTransit |= !movement.HasObservedArrival(_game.CurrentTick);

                if (node.InstanceID == entityId)
                    return inTransit;
                if (node is ContainerNode)
                {
                    foreach (ISceneNode child in node.GetChildren(includeDisabled: true))
                        if (ContainsIncomingTarget(child, inTransit))
                            return true;
                }
                return false;
            }

            bool IsIncoming(ISceneNode node) => ContainsIncomingTarget(node, false);
            return snapshot.Officers.Exists(IsIncoming)
                || snapshot.Regiments.Exists(IsIncoming)
                || snapshot.SpecialForces.Exists(IsIncoming)
                || snapshot.Starfighters.Exists(IsIncoming)
                || snapshot.Buildings.Exists(IsIncoming)
                || snapshot.Missions.Exists(IsIncoming)
                || snapshot.Fleets.Exists(IsIncoming);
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
            return HasVisibleFleet(activeChildren, faction.InstanceID);
        }

        /// <summary>
        /// Finds an arrived, operational fleet among a planet's active children.
        /// </summary>
        /// <param name="activeChildren">The captured active children.</param>
        /// <param name="factionId">The observing faction identifier.</param>
        /// <returns>Whether a fleet grants the faction visibility.</returns>
        private static bool HasVisibleFleet(
            IReadOnlyList<ISceneNode> activeChildren,
            string factionId
        )
        {
            foreach (ISceneNode child in activeChildren)
            {
                if (
                    child is Fleet fleet
                    && fleet.OwnerInstanceID == factionId
                    && fleet.Movement == null
                    && fleet.HasOperationalCapitalShips()
                )
                    return true;
            }
            return false;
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
            HashSet<string> projectedUnitIds = new(StringComparer.Ordinal);
            List<(Planet View, bool Visible)> planets = new();
            List<IMovable> reportedMovements = new();

            foreach (PlanetSector masterSector in _game.Galaxy.GetChildren<PlanetSector>())
            {
                PlanetSector viewSector = (PlanetSector)
                    masterSector.CreateCopy(includeModData: false);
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
                            reportedMovements,
                            ref activeMasterChildren
                        );
                    }
                    else
                    {
                        viewPlanet =
                            planetSnapshot == null
                                ? UnexploredPlanetView(masterPlanet)
                                : BlankPlanetView(masterPlanet);
                        ApplyKnownState(
                            viewPlanet,
                            masterPlanet,
                            masterSector,
                            planetSnapshot,
                            reportedMovements
                        );
                    }

                    if (masterPlanet.OwnerInstanceID != faction.InstanceID)
                        viewPlanet.ClearManufacturingDestinations();

                    if (masterPlanet.WasVisitedBy(faction.InstanceID))
                        viewPlanet.VisitingFactionIDs.Add(faction.InstanceID);

                    MergeFactionControlledUnits(
                        viewPlanet,
                        activeMasterChildren,
                        faction,
                        projectedUnitIds
                    );

                    AddObservedMissions(viewPlanet, planetSnapshot, reportedMovements);

                    foreach (
                        Mission mission in activeMasterChildren
                            .OfType<Mission>()
                            .Where(mission => mission.GetOwnerInstanceID() == faction.InstanceID)
                    )
                    {
                        Mission viewMission = (Mission)
                            mission.CreateCopy(
                                recursive: true,
                                includeDisabled: true,
                                includeModData: false
                            );
                        viewMission.SetParent(viewPlanet);
                        viewPlanet.AddChild(viewMission);
                    }

                    AttachDetachedChildrenToView(viewPlanet);
                    viewPlanet.SetParent(viewSector);
                    viewSector.AddChild(viewPlanet);
                    planets.Add((viewPlanet, planetIsVisible));
                }

                factionView.AddChild(viewSector);
            }

            ApplyObservedArrivals(reportedMovements, planets);
            return factionView;
        }

        /// <summary>
        /// Projects dated arrivals on copied intelligence without advancing live units or stored reports.
        /// </summary>
        /// <param name="reportedMovements">Moving units collected while copying reports for this view.</param>
        /// <param name="planets">Projected planets and their visibility when the view was built.</param>
        private void ApplyObservedArrivals(
            List<IMovable> reportedMovements,
            List<(Planet View, bool Visible)> planets
        )
        {
            Dictionary<string, (Planet View, bool Visible)> destinations = null;
            List<(Planet Destination, IMovable Unit)> transfers = null;
            foreach (IMovable unit in reportedMovements)
            {
                MovementState movement = unit.Movement;
                if (movement?.HasObservedArrival(_game.CurrentTick) != true)
                    continue;

                unit.Movement = null;
                if (
                    unit is IManufacturable
                    {
                        ManufacturingStatus: ManufacturingStatus.Delivering
                    } delivered
                )
                    delivered.ManufacturingStatus = ManufacturingStatus.Complete;

                string destinationID =
                    movement.NextLeg?.DestinationPlanetInstanceID
                    ?? movement.DestinationPlanetInstanceID;
                if (
                    destinationID == null
                    || unit.GetParent() is not Planet previous
                    || previous.InstanceID == destinationID
                )
                    continue;

                // Only a redirected arrival needs a lookup across completed planet views.
                destinations ??= planets.ToDictionary(
                    p => p.View.InstanceID,
                    StringComparer.Ordinal
                );
                if (
                    !destinations.TryGetValue(destinationID, out var destination)
                    || destination.View.IsUnexploredView
                )
                    continue;

                previous.RemoveChild(unit);
                unit.SetParent(null);
                if (!destination.Visible)
                    (transfers ??= new()).Add((destination.View, unit));
            }

            if (transfers == null)
                return;

            // A redirected group can arrive together. Merge its reports once per destination.
            foreach (var group in transfers.GroupBy(transfer => transfer.Destination))
            {
                Planet destination = group.Key;
                HashSet<string> present = destination
                    .GetChildren<ISceneNode>(recursive: true, includeDisabled: true)
                    .Select(child => child.InstanceID)
                    .ToHashSet(StringComparer.Ordinal);
                List<IMovable> children = destination
                    .GetAssignedUnits<IMovable>(includeDisabled: true)
                    .ToList();
                foreach (var transfer in group)
                {
                    if (!present.Add(transfer.Unit.InstanceID))
                        continue;
                    children.Add(transfer.Unit);
                    transfer.Unit.SetParent(destination);
                }
                destination.SetChildren(
                    children.OfType<Fleet>(),
                    children.OfType<Officer>(),
                    children.OfType<Regiment>(),
                    children.OfType<SpecialForces>(),
                    children.OfType<Starfighter>(),
                    destination.GetChildren<Mission>(includeDisabled: true),
                    children.OfType<Building>()
                );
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
        /// <param name="reportedMovements">Moving participants collected from copied missions.</param>
        private static void AddObservedMissions(
            Planet viewPlanet,
            PlanetSnapshot snapshot,
            List<IMovable> reportedMovements
        )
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

                Mission viewMission = FogOfWarRecorder.CopySnapshotForView(
                    mission,
                    reportedMovements
                );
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
        /// <param name="instanceIds">The membership workspace for this projection.</param>
        private static void MergeFactionControlledUnits(
            Planet viewPlanet,
            IReadOnlyList<ISceneNode> masterChildren,
            Faction faction,
            HashSet<string> instanceIds
        )
        {
            string factionId = faction.InstanceID;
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

            viewPlanet.MergeProjectedUnits(
                masterChildren
                    .OfType<Fleet>()
                    .Where(fleet =>
                        fleet.OwnerInstanceID == factionId
                        && fleet.GetAssignedUnits<CapitalShip>().Count > 0
                    ),
                controlledOfficers,
                masterChildren.OfType<Regiment>().Where(unit => unit.OwnerInstanceID == factionId),
                masterChildren
                    .OfType<SpecialForces>()
                    .Where(unit => unit.OwnerInstanceID == factionId),
                masterChildren
                    .OfType<Starfighter>()
                    .Where(unit => unit.OwnerInstanceID == factionId),
                instanceIds
            );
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
            if (masterPlanet.GetType() == typeof(Planet))
                return masterPlanet.CreateProjection();

            Planet viewPlanet = (Planet)masterPlanet.CreateCopy(includeModData: false);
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
        /// <param name="reportedMovements">Moving units collected from intelligence that supplements live sightings.</param>
        /// <param name="activeMasterChildren">
        /// The active authoritative children already read for visibility, or null when the owner
        /// fast path did not need them.
        /// </param>
        private void ApplyRealTimeView(
            Planet viewPlanet,
            Planet masterPlanet,
            Faction faction,
            PlanetSnapshot planetSnapshot,
            List<IMovable> reportedMovements,
            ref IReadOnlyList<ISceneNode> activeMasterChildren
        )
        {
            activeMasterChildren ??= masterPlanet.GetChildren();
            viewPlanet.OwnerInstanceID = masterPlanet.OwnerInstanceID;
            viewPlanet.PopularSupport = new Dictionary<string, int>(masterPlanet.PopularSupport);
            viewPlanet.NumRawResourceNodes = masterPlanet.NumRawResourceNodes;
            viewPlanet.AllocatedEnergy = activeMasterChildren.Count(child => child is Building);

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
                    fleet.GetAssignedUnits<CapitalShip>().Count > 0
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
                ApplyManufacturingIntelligence(viewPlanet, planetSnapshot, reportedMovements);

            ApplyIncomingFleetIntelligence(
                viewPlanet,
                masterPlanet,
                planetSnapshot,
                faction,
                reportedMovements
            );
        }

        /// <summary>
        /// Applies public Core politics and any previously observed intelligence outside live visibility.
        /// </summary>
        /// <param name="viewPlanet">The view planet to populate.</param>
        /// <param name="masterPlanet">The authoritative planet data source.</param>
        /// <param name="masterSector">The sector containing the planet.</param>
        /// <param name="planetSnapshot">The prior snapshot, or null for an unexplored world.</param>
        /// <param name="reportedMovements">Moving units collected from detached reports.</param>
        private void ApplyKnownState(
            Planet viewPlanet,
            Planet masterPlanet,
            PlanetSector masterSector,
            PlanetSnapshot planetSnapshot,
            List<IMovable> reportedMovements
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

            IEnumerable<T> CopyReports<T>(List<T> reports)
                where T : class, ISceneNode =>
                reports.Count == 0
                    ? Array.Empty<T>()
                    : reports.Select(unit =>
                        FogOfWarRecorder.CopySnapshotForView(unit, reportedMovements)
                    );

            viewPlanet.SetChildren(
                CopyReports(planetSnapshot.Fleets),
                CopyReports(planetSnapshot.Officers),
                CopyReports(planetSnapshot.Regiments),
                CopyReports(planetSnapshot.SpecialForces),
                CopyReports(planetSnapshot.Starfighters),
                viewPlanet.GetChildren<Mission>(includeDisabled: true),
                CopyReports(planetSnapshot.Buildings)
            );
            ApplyManufacturingQueue(viewPlanet, planetSnapshot);
        }

        /// <summary>
        /// Adds incoming enemy fleets revealed by espionage to an otherwise live planet view.
        /// </summary>
        /// <param name="viewPlanet">The faction-view planet receiving known incoming fleets.</param>
        /// <param name="masterPlanet">The currently visible planet.</param>
        /// <param name="snapshot">The latest intelligence snapshot, if any.</param>
        /// <param name="faction">The faction whose view is being built.</param>
        /// <param name="reportedMovements">Incoming fleets and their moving passengers in this view.</param>
        private void ApplyIncomingFleetIntelligence(
            Planet viewPlanet,
            Planet masterPlanet,
            PlanetSnapshot snapshot,
            Faction faction,
            List<IMovable> reportedMovements
        )
        {
            if (
                snapshot == null
                || snapshot.Fleets.Count == 0
                || (
                    !snapshot.HasIntelligence(PlanetIntelligenceCategory.CapitalShips)
                    && !snapshot.HasIntelligence(PlanetIntelligenceCategory.Fleets)
                )
            )
                return;

            HashSet<string> visible = null;
            bool AlreadyVisible(ISceneNode unit)
            {
                visible ??= viewPlanet
                    .GetChildren<ISceneNode>(recursive: true, includeDisabled: true)
                    .Select(child => child.InstanceID)
                    .ToHashSet(StringComparer.Ordinal);
                return visible.Contains(unit.InstanceID);
            }

            foreach (
                Fleet fleet in FogOfWarRecorder.CopyIncomingFleetReports(
                    masterPlanet,
                    snapshot.Fleets,
                    _game.CurrentTick,
                    AlreadyVisible,
                    reportedMovements
                )
            )
            {
                if (!IsOwnedBy(fleet, faction))
                    viewPlanet.AddChild(fleet);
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
        /// <param name="reportedMovements">Moving units copied from production reports.</param>
        private static void ApplyManufacturingIntelligence(
            Planet viewPlanet,
            PlanetSnapshot snapshot,
            List<IMovable> reportedMovements
        )
        {
            if (snapshot?.HasManufacturingIntelligence != true)
                return;

            void Merge<T>(List<T> reports)
                where T : class, IManufacturable
            {
                if (reports.Count > 0)
                    FogOfWarRecorder.MergeManufacturingEntities(
                        viewPlanet,
                        reports,
                        reportedMovements
                    );
            }

            Merge(snapshot.Regiments);
            Merge(snapshot.SpecialForces);
            Merge(snapshot.Buildings);
            Merge(snapshot.Starfighters);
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
            return new Planet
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
        }
    }
}
