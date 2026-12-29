using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Game.FogOfWar
{
    /// <summary>
    /// Records faction views of observed planets.
    /// </summary>
    public sealed class FogOfWarRecorder
    {
        /// <summary>
        /// Default constructor.
        /// </summary>
        public FogOfWarRecorder() { }

        /// <summary>
        /// Records the current state of a planet for a faction.
        /// </summary>
        /// <param name="faction">The faction receiving the observation.</param>
        /// <param name="planet">The observed planet.</param>
        /// <param name="sector">The sector containing the planet.</param>
        /// <param name="currentTick">The tick when the observation is recorded.</param>
        public void RecordPlanetSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick
        )
        {
            if (RecordPlanetSnapshot(faction, planet, sector, currentTick, false, true, false))
                RemoveUnrepresentedEntityLocations(faction);
        }

        /// <summary>
        /// Records an ordered refresh through the shared transient observation index.
        /// </summary>
        /// <param name="faction">The faction receiving the observations.</param>
        /// <param name="planets">The distinct planets in observation order.</param>
        /// <param name="currentTick">The observation tick.</param>
        internal void RecordPlanetSnapshots(
            Faction faction,
            IEnumerable<Planet> planets,
            int currentTick
        )
        {
            RecordPlanetSnapshots(
                planets.Select(planet =>
                    (faction, planet, planet.GetParentOfType<PlanetSector>(), currentTick)
                )
            );
        }

        /// <summary>
        /// Records an ordered group of planet observations with one transient entity-location index.
        /// </summary>
        /// <param name="observations">The lazily resolved faction, planet, sector, and tick for each observation.</param>
        /// <param name="activeChildren">The optional occupancy lookup for this observation group.</param>
        internal void RecordPlanetSnapshots(
            IEnumerable<(
                Faction Faction,
                Planet Planet,
                PlanetSector Sector,
                int Tick
            )> observations,
            Func<Planet, IReadOnlyList<ISceneNode>> activeChildren = null
        )
        {
            if (observations == null)
                return;

            Dictionary<Faction, ObservationBatch> batches = new();
            HashSet<Faction> recordedFactions = new();
            foreach (
                (Faction faction, Planet planet, PlanetSector sector, int tick) in observations
            )
            {
                if (faction == null)
                    continue;
                if (!batches.TryGetValue(faction, out ObservationBatch batch))
                {
                    batch = new ObservationBatch();
                    batches.Add(faction, batch);
                }
                if (
                    RecordPlanetSnapshot(
                        faction,
                        planet,
                        sector,
                        tick,
                        false,
                        true,
                        false,
                        batch,
                        activeChildren
                    )
                )
                    recordedFactions.Add(faction);
            }
            foreach (Faction faction in recordedFactions)
                RemoveUnrepresentedEntityLocations(faction);
        }

        /// <summary>
        /// Records the complete planet intelligence revealed by successful espionage.
        /// </summary>
        /// <param name="faction">The faction receiving the intelligence.</param>
        /// <param name="planet">The observed planet.</param>
        /// <param name="sector">The sector containing the planet.</param>
        /// <param name="currentTick">The tick when the observation is recorded.</param>
        public void RecordEspionageSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick
        )
        {
            if (RecordPlanetSnapshot(faction, planet, sector, currentTick, true, true, true))
                RemoveUnrepresentedEntityLocations(faction);
        }

        /// <summary>
        /// Records reconnaissance intelligence without exposing personnel.
        /// </summary>
        /// <param name="faction">The faction receiving the intelligence.</param>
        /// <param name="planet">The observed planet.</param>
        /// <param name="sector">The sector containing the planet.</param>
        /// <param name="currentTick">The tick when the observation is recorded.</param>
        public void RecordReconnaissanceSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick
        )
        {
            if (RecordPlanetSnapshot(faction, planet, sector, currentTick, false, false, true))
                RemoveUnrepresentedEntityLocations(faction);
        }

        /// <summary>
        /// Records current information about explicitly selected scene objects.
        /// </summary>
        /// <param name="game">The authoritative game state.</param>
        /// <param name="faction">The faction receiving the observations.</param>
        /// <param name="observations">The scene objects to record.</param>
        /// <param name="currentTick">The tick when the objects were observed.</param>
        public void RecordSelectedObservations(
            GameRoot game,
            Faction faction,
            IEnumerable<ISceneNode> observations,
            int currentTick
        )
        {
            if (game == null || faction == null || observations == null)
                return;

            bool recordedAny = false;
            foreach (ISceneNode observation in observations.Where(node => node != null).Distinct())
            {
                if (observation is PlanetSector selectedSector)
                {
                    foreach (Planet planet in selectedSector.GetChildren<Planet>())
                        recordedAny |= RecordObservation(game, faction, planet, currentTick);
                    continue;
                }

                recordedAny |= RecordObservation(game, faction, observation, currentTick);
            }
            if (recordedAny)
                RemoveUnrepresentedEntityLocations(faction);
        }

        /// <summary>
        /// Records only the attacking forces present when the defender lost the planet.
        /// </summary>
        /// <param name="defender">The faction that witnessed the landing.</param>
        /// <param name="planet">The site of the assault.</param>
        /// <param name="attackingFleets">The fleets that participated in the assault.</param>
        /// <param name="landedRegiments">The regiments that landed on the planet.</param>
        /// <param name="currentTick">The tick of the assault.</param>
        internal void RecordAssaultLanding(
            Faction defender,
            Planet planet,
            IEnumerable<Fleet> attackingFleets,
            IEnumerable<Regiment> landedRegiments,
            int currentTick
        )
        {
            PlanetSector sector = planet?.GetParentOfType<PlanetSector>();
            if (defender == null || sector == null)
                return;

            PlanetSnapshot snapshot = GetOrCreateObservedPlanetSnapshot(
                defender,
                planet,
                sector,
                currentTick
            );
            foreach (Fleet fleet in attackingFleets)
            {
                Fleet sighting = CopyObservedFleetForSnapshot(
                    fleet,
                    defender.InstanceID,
                    observedAtTick: currentTick
                );
                if (sighting != null)
                    RecordEntityObservation(defender, snapshot, planet.InstanceID, sighting);
            }
            foreach (Regiment regiment in landedRegiments)
                RecordEntityObservation(defender, snapshot, planet.InstanceID, regiment);

            RemoveUnrepresentedEntityLocations(defender);
        }

        /// <summary>
        /// Records one selected object in the snapshot for its containing or producing planet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="observation">The observation.</param>
        /// <param name="currentTick">The current tick.</param>
        /// <returns>True when the object has a containing planet and its observation was recorded.</returns>
        private bool RecordObservation(
            GameRoot game,
            Faction faction,
            ISceneNode observation,
            int currentTick
        )
        {
            Planet planet = GetContainingOrProducingPlanet(game, observation);
            PlanetSector sector = planet?.GetParentOfType<PlanetSector>();
            if (planet == null || sector == null)
                return false;

            PlanetSnapshot snapshot = GetOrCreateObservedPlanetSnapshot(
                faction,
                planet,
                sector,
                currentTick
            );
            if (observation is Planet)
            {
                UpdatePlanetState(snapshot, planet, currentTick);
                return true;
            }

            if (RecordManufacturingObservation(snapshot, planet, observation))
            {
                return true;
            }

            if (observation is Fleet fleet)
                observation = CopyFleetForObservation(fleet, currentTick);
            RecordEntityObservation(faction, snapshot, planet.InstanceID, observation);
            return true;
        }

        /// <summary>
        /// Updates remembered locations using only the entities included in the report.
        /// </summary>
        /// <param name="faction">The faction receiving the report.</param>
        /// <param name="snapshot">The planet receiving the observation.</param>
        /// <param name="planetID">The observed planet's instance ID.</param>
        /// <param name="observation">The reported unit, mission, or detached fleet sighting.</param>
        private void RecordEntityObservation(
            Faction faction,
            PlanetSnapshot snapshot,
            string planetID,
            ISceneNode observation
        )
        {
            CapitalShip carrier =
                observation as CapitalShip ?? observation.GetParentOfType<CapitalShip>();
            if (carrier != null)
                ReparentRememberedCarrier(faction, snapshot, carrier);

            IEnumerable<ISceneNode> descendants = observation switch
            {
                Fleet fleet => fleet.GetChildren<ISceneNode>(
                    includeDisabled: true,
                    recursive: true
                ),
                Mission mission => mission.GetChildren<ISceneNode>(
                    includeDisabled: true,
                    recursive: true
                ),
                _ => Enumerable.Empty<ISceneNode>(),
            };
            foreach (ISceneNode observed in descendants.Prepend(observation))
            {
                if (string.IsNullOrEmpty(observed.InstanceID))
                    continue;

                if (observed is not CapitalShip || observation is Fleet)
                    RemoveEntityFromSnapshotState(faction, observed.InstanceID);
                InvalidateEntityFromOtherSnapshots(faction, observed.InstanceID, planetID);
            }

            StoreEntityObservation(snapshot, observation);
            foreach (string entityID in GetSnapshotEntityIDs(snapshot))
                InvalidateEntityFromOtherSnapshots(faction, entityID, planetID);
        }

        /// <summary>
        /// Stores an entity in the snapshot collection appropriate to its type.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="observation">The reported entity.</param>
        private static void StoreEntityObservation(PlanetSnapshot snapshot, ISceneNode observation)
        {
            switch (observation)
            {
                case Officer officer:
                    RecordUnitIntelligence(snapshot, officer);
                    break;
                case Fleet fleet:
                    Upsert(snapshot.Fleets, fleet);
                    break;
                case CapitalShip capitalShip:
                    AddCapitalShipObservation(snapshot, capitalShip);
                    break;
                case Regiment regiment:
                    RecordUnitIntelligence(snapshot, regiment);
                    break;
                case SpecialForces specialForces:
                    RecordUnitIntelligence(snapshot, specialForces);
                    break;
                case Starfighter starfighter:
                    RecordUnitIntelligence(snapshot, starfighter);
                    break;
                case Building building:
                    Upsert(
                        snapshot.Buildings,
                        CopyEntityForObservation(building, snapshot.TickCaptured)
                    );
                    break;
                case Mission mission:
                    Upsert(
                        snapshot.Missions,
                        CopyEntityForObservation(mission, snapshot.TickCaptured)
                    );
                    break;
            }
        }

        /// <summary>
        /// Gets the planet snapshot that receives one selected observation.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="sector">The sector.</param>
        /// <param name="currentTick">The tick of this selected observation.</param>
        /// <returns>The requested or create observed planet snapshot.</returns>
        private PlanetSnapshot GetOrCreateObservedPlanetSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick
        )
        {
            planet.AddVisitor(faction.InstanceID);
            PlanetSectorSnapshot sectorSnapshot = GetOrCreatePlanetSectorSnapshot(faction, sector);
            faction.Fog.PlanetToSector[planet.InstanceID] = sector.InstanceID;
            if (!sectorSnapshot.Planets.TryGetValue(planet.InstanceID, out PlanetSnapshot snapshot))
            {
                snapshot = new PlanetSnapshot { FullyObservedAtTick = -1 };
                sectorSnapshot.Planets[planet.InstanceID] = snapshot;
            }

            int fullyObservedAtTick = snapshot.FullyObservedAtTick;
            snapshot.TickCaptured = currentTick;
            snapshot.FullyObservedAtTick = fullyObservedAtTick;
            return snapshot;
        }

        /// <summary>
        /// Records a selected item from the planet's active manufacturing queue.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="observation">The observation.</param>
        /// <returns>True when the observation was a queued item and was recorded; otherwise false.</returns>
        private static bool RecordManufacturingObservation(
            PlanetSnapshot snapshot,
            Planet planet,
            ISceneNode observation
        )
        {
            if (
                observation is not IManufacturable queuedItem
                || queuedItem.ManufacturingStatus != ManufacturingStatus.Building
                || !planet.ManufacturingQueue.Values.Any(queue => queue.Contains(queuedItem))
            )
                return false;

            snapshot.HasManufacturingIntelligence = true;
            Upsert(
                snapshot.ManufacturingQueueItems,
                CopyEntityForObservation(queuedItem, snapshot.TickCaptured)
            );
            return true;
        }

        /// <summary>
        /// Gets the planet containing an active object or producing an object under construction.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="observation">The observation.</param>
        /// <returns>The requested containing or producing planet.</returns>
        private static Planet GetContainingOrProducingPlanet(GameRoot game, ISceneNode observation)
        {
            if (observation is Planet planet)
                return planet;

            Planet ancestor = observation.GetParentOfType<Planet>();
            if (ancestor != null)
                return ancestor;

            return
                observation is IManufacturable manufacturable
                && !string.IsNullOrEmpty(manufacturable.ProducerPlanetID)
                ? game.GetSceneNodeByInstanceID<Planet>(manufacturable.ProducerPlanetID)
                : null;
        }

        /// <summary>
        /// Records one capital ship without exposing any unselected embarked units.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="capitalShip">The capital ship.</param>
        private static void AddCapitalShipObservation(
            PlanetSnapshot snapshot,
            CapitalShip capitalShip
        )
        {
            Fleet sourceFleet = capitalShip.GetParentOfType<Fleet>();
            if (sourceFleet == null)
                return;

            Fleet fleet = GetOrCreatePartialFleetSnapshot(snapshot, sourceFleet);
            CapitalShip remembered = fleet
                .GetChildren<CapitalShip>()
                .FirstOrDefault(ship => ship.InstanceID == capitalShip.InstanceID);
            CapitalShip copy = CopyEntityForObservation(capitalShip, snapshot.TickCaptured);
            RemoveUnobservedCargo(copy);
            if (remembered != null)
            {
                PreserveShipChildren(copy, remembered.GetChildren<Officer>());
                PreserveShipChildren(copy, remembered.GetChildren<Regiment>());
                PreserveShipChildren(copy, remembered.GetChildren<SpecialForces>());
                PreserveShipChildren(copy, remembered.GetChildren<Starfighter>());
            }
            UpsertChild(fleet, copy);
            copy.SetParent(fleet);
        }

        /// <summary>
        /// Records a unit directly at a planet or within a partial ship and fleet snapshot.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="source">The source.</param>
        /// <param name="copy">The copy.</param>
        /// <typeparam name="T">The carried scene-node type being copied.</typeparam>
        private static void RecordCarriedUnitSnapshot<T>(PlanetSnapshot snapshot, T source, T copy)
            where T : class, ISceneNode
        {
            CapitalShip sourceShip = source.GetParentOfType<CapitalShip>();
            if (sourceShip != null)
            {
                Fleet sourceFleet = sourceShip.GetParentOfType<Fleet>();
                if (sourceFleet == null)
                    return;

                Fleet fleet = GetOrCreatePartialFleetSnapshot(snapshot, sourceFleet);
                CapitalShip ship = GetOrCreatePartialCapitalShipSnapshot(
                    fleet,
                    sourceShip,
                    snapshot.TickCaptured
                );
                RemoveAbsentCapacityCargo(ship, sourceShip, copy);
                AddCapitalShipChild(ship, copy);
                return;
            }

            if (copy is Officer officer)
                Upsert(snapshot.Officers, officer);
            else if (copy is Regiment regiment)
                Upsert(snapshot.Regiments, regiment);
            else if (copy is SpecialForces specialForces)
                Upsert(snapshot.SpecialForces, specialForces);
            else if (copy is Starfighter starfighter)
                Upsert(snapshot.Starfighters, starfighter);
        }

        /// <summary>
        /// Removes absent remembered cargo only when a newly observed unit requires its capacity.
        /// </summary>
        /// <param name="ship">The partial ship snapshot receiving the observation.</param>
        /// <param name="sourceShip">The authoritative ship containing the observed unit.</param>
        /// <param name="unit">The newly observed carried unit.</param>
        private static void RemoveAbsentCapacityCargo(
            CapitalShip ship,
            CapitalShip sourceShip,
            ISceneNode unit
        )
        {
            if (unit is Regiment && ship.GetExcessRegimentCapacity() <= 0)
                RemoveOneAbsentCargo<Regiment>(ship, sourceShip);
            else if (unit is Starfighter && ship.GetExcessStarfighterCapacity() <= 0)
                RemoveOneAbsentCargo<Starfighter>(ship, sourceShip);
        }

        /// <summary>
        /// Removes one remembered unit that is no longer aboard the authoritative ship.
        /// </summary>
        /// <param name="ship">The partial ship snapshot receiving the observation.</param>
        /// <param name="sourceShip">The authoritative ship containing the observed unit.</param>
        /// <typeparam name="T">The capacity-constrained cargo type.</typeparam>
        private static void RemoveOneAbsentCargo<T>(CapitalShip ship, CapitalShip sourceShip)
            where T : class, ISceneNode
        {
            HashSet<string> currentUnitIDs = sourceShip
                .GetChildren<T>(includeDisabled: true)
                .Select(unit => unit.InstanceID)
                .ToHashSet();
            T staleUnit = ship.GetChildren<T>(includeDisabled: true)
                .FirstOrDefault(unit => !currentUnitIDs.Contains(unit.InstanceID));
            if (staleUnit != null)
                ship.RemoveChild(staleUnit);
        }

        /// <summary>
        /// Gets a detached fleet snapshot containing only explicitly observed ships and cargo.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="source">The source.</param>
        /// <returns>The requested or create partial fleet snapshot.</returns>
        private static Fleet GetOrCreatePartialFleetSnapshot(PlanetSnapshot snapshot, Fleet source)
        {
            Fleet existing = snapshot.Fleets.FirstOrDefault(fleet =>
                fleet.InstanceID == source.InstanceID
            );
            if (existing != null)
                return existing;

            Fleet partialSnapshot = CopyFleetForObservation(source, snapshot.TickCaptured);
            partialSnapshot.RemoveAllChildren();
            snapshot.Fleets.Add(partialSnapshot);
            return partialSnapshot;
        }

        /// <summary>
        /// Gets a detached ship snapshot containing only explicitly observed cargo.
        /// </summary>
        /// <param name="fleet">The fleet.</param>
        /// <param name="source">The source.</param>
        /// <param name="observedAtTick">The tick when the state was observed.</param>
        /// <returns>The requested or create partial capital ship snapshot.</returns>
        private static CapitalShip GetOrCreatePartialCapitalShipSnapshot(
            Fleet fleet,
            CapitalShip source,
            int observedAtTick
        )
        {
            CapitalShip existing = fleet
                .GetChildren<CapitalShip>()
                .FirstOrDefault(ship => ship.InstanceID == source.InstanceID);
            if (existing != null)
                return existing;

            CapitalShip partialSnapshot = CopyEntityForObservation(source, observedAtTick);
            RemoveUnobservedCargo(partialSnapshot);
            fleet.AddChild(partialSnapshot);
            partialSnapshot.SetParent(fleet);
            return partialSnapshot;
        }

        /// <summary>
        /// Removes copied cargo that was not part of the current intelligence selection.
        /// </summary>
        /// <param name="ship">The ship.</param>
        private static void RemoveUnobservedCargo(CapitalShip ship)
        {
            ship.RemoveAllChildren();
        }

        /// <summary>
        /// Adds one observed carried unit to the matching collection on a detached ship snapshot.
        /// </summary>
        /// <param name="ship">The ship.</param>
        /// <param name="child">The child.</param>
        private static void AddCapitalShipChild(CapitalShip ship, ISceneNode child)
        {
            UpsertChild(ship, child);

            child.SetParent(ship);
        }

        /// <summary>
        /// Replaces a prior snapshot with the same instance ID or appends a newly observed item.
        /// </summary>
        /// <param name="items">The items.</param>
        /// <param name="item">The item.</param>
        /// <typeparam name="T">The scene-node type stored by the snapshot collection.</typeparam>
        private static void Upsert<T>(List<T> items, T item)
            where T : class, ISceneNode
        {
            items.RemoveAll(existing => existing.InstanceID == item.InstanceID);
            items.Add(item);
        }

        /// <summary>
        /// Replaces a matching detached child snapshot or adds a newly observed child.
        /// </summary>
        /// <param name="container">The container.</param>
        /// <param name="item">The item.</param>
        /// <typeparam name="T">The detached child scene-node type.</typeparam>
        private static void UpsertChild<T>(ContainerNode container, T item)
            where T : class, ISceneNode
        {
            T existing = container
                .GetChildren(includeDisabled: true)
                .OfType<T>()
                .FirstOrDefault(child => child.InstanceID == item.InstanceID);
            if (existing != null)
                container.RemoveChild(existing);
            container.AddChild(item);
        }

        /// <summary>
        /// Records current intelligence for only the requested planet categories.
        /// </summary>
        /// <param name="faction">The faction receiving intelligence.</param>
        /// <param name="planet">The observed planet.</param>
        /// <param name="sector">The planet's containing sector.</param>
        /// <param name="currentTick">The observation tick.</param>
        /// <param name="categories">The categories revealed by this observation.</param>
        /// <param name="includeDescendants">Whether descendants of matching planet children are included.</param>
        public void RecordIntelligenceSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick,
            PlanetIntelligenceCategory categories,
            bool includeDescendants = true
        )
        {
            if (
                faction == null
                || planet == null
                || sector == null
                || categories == PlanetIntelligenceCategory.None
            )
                return;

            planet.AddVisitor(faction.InstanceID);
            PlanetSectorSnapshot sectorSnapshot = GetOrCreatePlanetSectorSnapshot(faction, sector);
            faction.Fog.PlanetToSector[planet.InstanceID] = sector.InstanceID;
            PlanetSnapshot snapshot = GetOrCreatePlanetSnapshot(sectorSnapshot, planet);
            UpdateSelectedIntelligence(
                faction,
                planet,
                snapshot,
                currentTick,
                categories,
                includeDescendants
            );

            ReconcileEntityLocations(faction, planet.InstanceID, snapshot);
            RemoveUnrepresentedEntityLocations(faction);
        }

        /// <summary>
        /// Records local control, orbital forces, and command personnel observed by a mission.
        /// Surface forces, facilities, resources, and unranked personnel retain their previous observations.
        /// </summary>
        /// <param name="faction">The faction receiving the information.</param>
        /// <param name="planet">The mission's location.</param>
        /// <param name="sector">The containing sector.</param>
        /// <param name="currentTick">The observation tick.</param>
        public void RecordMissionSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick
        )
        {
            if (faction == null || planet == null || sector == null)
                return;

            planet.AddVisitor(faction.InstanceID);
            PlanetSectorSnapshot sectorSnapshot = GetOrCreatePlanetSectorSnapshot(faction, sector);
            faction.Fog.PlanetToSector[planet.InstanceID] = sector.InstanceID;
            PlanetSnapshot snapshot = GetOrCreatePlanetSnapshot(sectorSnapshot, planet);
            Dictionary<string, Officer> localOfficers = planet
                .GetChildren<Officer>()
                .Concat(
                    planet
                        .GetChildren<Fleet>()
                        .SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                        .SelectMany(ship => ship.GetChildren<Officer>())
                )
                .Where(officer => IsObservableAtPlanet(officer, faction.InstanceID))
                .ToDictionary(officer => officer.InstanceID);
            Officer[] rememberedCommanders = snapshot
                .Officers.Concat(
                    snapshot.Fleets.SelectMany(fleet => fleet.GetChildren<Officer>(recursive: true))
                )
                .Where(officer => officer.CurrentRank != OfficerRank.None)
                .ToArray();
            UpdatePlanetControlState(snapshot, planet, currentTick);
            snapshot.IsInUprising = planet.IsInUprising;
            snapshot.RevealedCategories |=
                PlanetIntelligenceCategory.PlanetControl | PlanetIntelligenceCategory.CapitalShips;
            snapshot.FleetsObservedAtTick = currentTick;
            UpdateFleetIntelligence(
                faction,
                planet,
                snapshot,
                PlanetIntelligenceCategory.CapitalShips | PlanetIntelligenceCategory.Starfighters,
                includeInTransit: false
            );
            foreach (Officer remembered in rememberedCommanders)
            {
                localOfficers.TryGetValue(remembered.InstanceID, out Officer current);
                RemoveEntityFromSnapshot(snapshot, remembered.InstanceID);
                if (
                    current != null
                    && current.ParentInstanceID
                        == (remembered.ParentInstanceID ?? planet.InstanceID)
                    && (current.OwnerInstanceID != faction.InstanceID || current.IsCaptured)
                )
                    RecordUnitIntelligence(snapshot, current);
            }
            foreach (
                Officer officer in localOfficers.Values.Where(officer =>
                    officer.CurrentRank != OfficerRank.None
                )
            )
            {
                if (officer.OwnerInstanceID != faction.InstanceID || officer.IsCaptured)
                    RecordUnitIntelligence(snapshot, officer);
            }
            ReconcileEntityLocations(faction, planet.InstanceID, snapshot);
            RemoveUnrepresentedEntityLocations(faction);
        }

        /// <summary>
        /// Returns the existing planet snapshot or creates its initial strategic state.
        /// </summary>
        /// <param name="sectorSnapshot">The sector snapshot.</param>
        /// <param name="planet">The planet.</param>
        /// <returns>The requested or create planet snapshot.</returns>
        private static PlanetSnapshot GetOrCreatePlanetSnapshot(
            PlanetSectorSnapshot sectorSnapshot,
            Planet planet
        )
        {
            if (sectorSnapshot.Planets.TryGetValue(planet.InstanceID, out PlanetSnapshot snapshot))
                return snapshot;

            snapshot = new PlanetSnapshot { FullyObservedAtTick = -1 };
            sectorSnapshot.Planets[planet.InstanceID] = snapshot;
            return snapshot;
        }

        /// <summary>
        /// Refreshes only the intelligence categories revealed by this observation.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="currentTick">The current tick.</param>
        /// <param name="categories">The categories.</param>
        /// <param name="includeDescendants">Whether descendants of matching planet children are included.</param>
        private void UpdateSelectedIntelligence(
            Faction faction,
            Planet planet,
            PlanetSnapshot snapshot,
            int currentTick,
            PlanetIntelligenceCategory categories,
            bool includeDescendants
        )
        {
            snapshot.FullyObservedAtTick =
                categories == PlanetIntelligenceCategory.All
                    ? currentTick
                    : snapshot.FullyObservedAtTick;
            UpdatePlanetStatusState(snapshot, planet, currentTick);
            PlanetIntelligenceCategory accumulatedCategories =
                snapshot.RevealedCategories | categories;
            categories = PlanetSnapshot.ExpandCategories(categories);
            if (categories.HasFlag(PlanetIntelligenceCategory.PlanetControl))
                UpdatePlanetControlState(snapshot, planet, currentTick);
            if (categories.HasFlag(PlanetIntelligenceCategory.PlanetResources))
                UpdatePlanetResourceState(snapshot, planet, currentTick);
            if (categories.HasFlag(PlanetIntelligenceCategory.Planet))
                UpdatePlanetDetailState(snapshot, planet);
            snapshot.RevealedCategories = accumulatedCategories;
            if (
                categories.HasFlag(PlanetIntelligenceCategory.Starfighters)
                && (
                    categories
                    & (PlanetIntelligenceCategory.CapitalShips | PlanetIntelligenceCategory.Fleets)
                ) != 0
            )
                snapshot.FleetsObservedAtTick = currentTick;
            UpdateOfficerIntelligence(faction, planet, snapshot, categories, includeDescendants);
            UpdateFleetIntelligence(faction, planet, snapshot, categories, includeInTransit: true);
            UpdateGroundForceIntelligence(
                faction,
                planet,
                snapshot,
                categories,
                includeDescendants
            );
            UpdateStarfighterIntelligence(
                faction,
                planet,
                snapshot,
                categories,
                includeDescendants
            );
            UpdateBuildingIntelligence(faction, planet, snapshot, categories);
            UpdateMissionIntelligence(faction, planet, snapshot, categories);
            UpdateManufacturingIntelligence(planet, snapshot, categories);
        }

        /// <summary>
        /// Replaces the directly stationed officer intelligence when that category is revealed.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="categories">The categories.</param>
        /// <param name="includeDescendants">Whether officers below direct planet children are included.</param>
        private static void UpdateOfficerIntelligence(
            Faction faction,
            Planet planet,
            PlanetSnapshot snapshot,
            PlanetIntelligenceCategory categories,
            bool includeDescendants
        )
        {
            if (!categories.HasFlag(PlanetIntelligenceCategory.Officers))
                return;

            snapshot.Officers.Clear();
            foreach (
                Officer officer in PrepareUnitIntelligence<Officer>(
                    faction,
                    planet,
                    snapshot,
                    includeDescendants
                )
            )
                RecordUnitIntelligence(snapshot, officer);
        }

        /// <summary>
        /// Updates fleet intelligence while retaining cargo categories not refreshed by the
        /// current observation.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="categories">The categories.</param>
        /// <param name="includeInTransit">Whether fleets still traveling to the planet are observable.</param>
        private void UpdateFleetIntelligence(
            Faction faction,
            Planet planet,
            PlanetSnapshot snapshot,
            PlanetIntelligenceCategory categories,
            bool includeInTransit
        )
        {
            bool revealsFleets = categories.HasFlag(PlanetIntelligenceCategory.Fleets);
            if (revealsFleets)
            {
                snapshot.Fleets.Clear();
                AddFleetsToSnapshot(
                    faction,
                    planet.GetChildren<Fleet>(),
                    snapshot,
                    includeEspionageIntelligence: true,
                    includeInTransit: includeInTransit
                );
                ReconcileFleetPlacements(snapshot);
                return;
            }

            if (categories.HasFlag(PlanetIntelligenceCategory.CapitalShips))
            {
                List<Fleet> previousFleets = snapshot
                    .Fleets.Concat(
                        faction
                            .Fog.Snapshots.Values.SelectMany(sector => sector.Planets.Values)
                            .Where(other => other != snapshot)
                            .SelectMany(other => other.Fleets)
                    )
                    .ToList();
                snapshot.Fleets.Clear();
                AddFleetsToSnapshot(
                    faction,
                    planet.GetChildren<Fleet>(),
                    snapshot,
                    includeEspionageIntelligence: true,
                    includeInTransit: includeInTransit
                );
                FilterFleetIntelligence(snapshot.Fleets, categories);
                PreserveUnrevealedFleetCargo(previousFleets, snapshot.Fleets, categories);
                ReconcileFleetPlacements(snapshot);
                return;
            }
        }

        /// <summary>
        /// Replaces stationed regiment and special-forces intelligence when revealed.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="categories">The categories.</param>
        /// <param name="includeDescendants">Whether forces below direct planet children are included.</param>
        private void UpdateGroundForceIntelligence(
            Faction faction,
            Planet planet,
            PlanetSnapshot snapshot,
            PlanetIntelligenceCategory categories,
            bool includeDescendants
        )
        {
            if (categories.HasFlag(PlanetIntelligenceCategory.Regiments))
            {
                snapshot.Regiments.Clear();
                foreach (
                    Regiment unit in PrepareUnitIntelligence<Regiment>(
                        faction,
                        planet,
                        snapshot,
                        includeDescendants
                    )
                )
                    RecordUnitIntelligence(snapshot, unit);
            }
            if (categories.HasFlag(PlanetIntelligenceCategory.SpecialForces))
            {
                snapshot.SpecialForces.Clear();
                foreach (
                    SpecialForces unit in PrepareUnitIntelligence<SpecialForces>(
                        faction,
                        planet,
                        snapshot,
                        includeDescendants
                    )
                )
                    RecordUnitIntelligence(snapshot, unit);
            }
        }

        /// <summary>
        /// Replaces stationed starfighter intelligence when revealed.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="categories">The categories.</param>
        /// <param name="includeDescendants">Whether starfighters below direct planet children are included.</param>
        private void UpdateStarfighterIntelligence(
            Faction faction,
            Planet planet,
            PlanetSnapshot snapshot,
            PlanetIntelligenceCategory categories,
            bool includeDescendants
        )
        {
            if (!categories.HasFlag(PlanetIntelligenceCategory.Starfighters))
                return;

            snapshot.Starfighters.Clear();
            foreach (
                Starfighter unit in PrepareUnitIntelligence<Starfighter>(
                    faction,
                    planet,
                    snapshot,
                    includeDescendants
                )
            )
                RecordUnitIntelligence(snapshot, unit);
        }

        /// <summary>
        /// Relocates remembered carriers before replacing the observed unit family in their contents.
        /// </summary>
        /// <typeparam name="T">The unit family included in the observation.</typeparam>
        /// <param name="faction">The faction receiving the intelligence.</param>
        /// <param name="planet">The observed planet.</param>
        /// <param name="snapshot">The destination snapshot.</param>
        /// <param name="includeDescendants">Whether carried and mission units are included.</param>
        /// <returns>The units whose current state is included in this observation.</returns>
        private static T[] PrepareUnitIntelligence<T>(
            Faction faction,
            Planet planet,
            PlanetSnapshot snapshot,
            bool includeDescendants
        )
            where T : class, ISceneNode
        {
            T[] units = planet
                .GetChildren<T>(recursive: includeDescendants)
                .Where(unit =>
                    unit.OwnerInstanceID != faction.InstanceID
                    || unit is Officer { IsCaptured: true }
                )
                .ToArray();
            if (includeDescendants)
            {
                foreach (
                    CapitalShip ship in units
                        .Select(unit => unit.GetParentOfType<CapitalShip>())
                        .Where(ship => ship != null)
                        .Distinct()
                )
                    ReparentRememberedCarrier(faction, snapshot, ship);
                ClearNestedUnitIntelligence<T>(snapshot, planet);
            }
            return units;
        }

        /// <summary>
        /// Relocates a remembered fleet and any transferred carrier without refreshing unreported contents.
        /// </summary>
        /// <param name="faction">The faction whose remembered locations are consulted.</param>
        /// <param name="snapshot">The destination snapshot.</param>
        /// <param name="source">The observed carrier.</param>
        private static void ReparentRememberedCarrier(
            Faction faction,
            PlanetSnapshot snapshot,
            CapitalShip source
        )
        {
            Fleet sourceFleet = source.GetParentOfType<Fleet>();
            if (sourceFleet == null || string.IsNullOrEmpty(source.InstanceID))
                return;

            PlanetSnapshot fleetSnapshot = GetRememberedSnapshot(faction, sourceFleet.InstanceID);
            Fleet rememberedFleet = fleetSnapshot?.Fleets.FirstOrDefault(fleet =>
                fleet.InstanceID == sourceFleet.InstanceID
            );
            if (rememberedFleet != null && fleetSnapshot != snapshot)
            {
                Fleet destinationFleet = GetOrCreatePartialFleetSnapshot(snapshot, sourceFleet);
                HashSet<string> existingShipIDs = destinationFleet
                    .GetChildren<CapitalShip>(includeDisabled: true)
                    .Select(ship => ship.InstanceID)
                    .ToHashSet(StringComparer.Ordinal);
                foreach (
                    CapitalShip ship in rememberedFleet
                        .GetChildren<CapitalShip>(includeDisabled: true)
                        .ToArray()
                )
                {
                    rememberedFleet.RemoveChild(ship);
                    if (!existingShipIDs.Add(ship.InstanceID))
                        continue;
                    destinationFleet.AddChild(ship);
                    ship.SetParent(destinationFleet);
                }
                fleetSnapshot.Fleets.Remove(rememberedFleet);
            }

            Fleet currentFleet = snapshot.Fleets.FirstOrDefault(fleet =>
                fleet.InstanceID == sourceFleet.InstanceID
            );
            if (
                currentFleet
                    ?.GetChildren<CapitalShip>()
                    .Any(ship => ship.InstanceID == source.InstanceID) == true
            )
                return;
            PlanetSnapshot previousSnapshot = GetRememberedSnapshot(faction, source.InstanceID);
            if (previousSnapshot == null)
                return;

            foreach (Fleet previousFleet in previousSnapshot.Fleets)
            {
                CapitalShip remembered = previousFleet
                    .GetChildren<CapitalShip>()
                    .FirstOrDefault(ship => ship.InstanceID == source.InstanceID);
                if (remembered == null)
                    continue;

                previousFleet.RemoveChild(remembered);
                if (previousFleet.GetChildren<CapitalShip>().Count == 0)
                    previousSnapshot.Fleets.Remove(previousFleet);
                Fleet destinationFleet = GetOrCreatePartialFleetSnapshot(snapshot, sourceFleet);
                destinationFleet.AddChild(remembered);
                remembered.SetParent(destinationFleet);
                return;
            }
        }

        /// <summary>
        /// Looks up an entity's remembered planet without reading its current scene-graph location.
        /// </summary>
        /// <param name="faction">The faction whose remembered locations are consulted.</param>
        /// <param name="entityID">The entity whose last-known planet is requested.</param>
        /// <returns>The remembered planet snapshot, or null when its location is unknown.</returns>
        private static PlanetSnapshot GetRememberedSnapshot(Faction faction, string entityID)
        {
            if (
                string.IsNullOrEmpty(entityID)
                || !faction.Fog.EntityLastSeenAt.TryGetValue(entityID, out string planetID)
                || !faction.Fog.PlanetToSector.TryGetValue(planetID, out string sectorID)
                || !faction.Fog.Snapshots.TryGetValue(sectorID, out PlanetSectorSnapshot sector)
                || !sector.Planets.TryGetValue(planetID, out PlanetSnapshot snapshot)
            )
                return null;

            return snapshot;
        }

        /// <summary>
        /// Replaces building intelligence when revealed.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="categories">The categories.</param>
        private void UpdateBuildingIntelligence(
            Faction faction,
            Planet planet,
            PlanetSnapshot snapshot,
            PlanetIntelligenceCategory categories
        )
        {
            bool revealsAll = categories.HasFlag(PlanetIntelligenceCategory.Buildings);
            bool revealsDefenses = categories.HasFlag(PlanetIntelligenceCategory.PlanetaryDefenses);
            bool revealsProduction = categories.HasFlag(
                PlanetIntelligenceCategory.ProductionFacilities
            );
            if (!revealsAll && !revealsDefenses && !revealsProduction)
                return;

            if (revealsAll)
                snapshot.Buildings.Clear();
            else
                snapshot.Buildings.RemoveAll(building =>
                    revealsDefenses && IsPlanetaryDefense(building)
                    || revealsProduction && IsProductionFacility(building)
                );
            AddEntityCopiesToSnapshot(
                planet
                    .GetChildren<Building>()
                    .Where(building =>
                        revealsAll
                        || revealsDefenses && IsPlanetaryDefense(building)
                        || revealsProduction && IsProductionFacility(building)
                    ),
                snapshot.Buildings,
                faction,
                true,
                snapshot.TickCaptured
            );
        }

        /// <summary>
        /// Returns whether a building is a planetary defense installation.
        /// </summary>
        /// <param name="building">The building to classify.</param>
        /// <returns>True for shield and weapon defenses.</returns>
        private static bool IsPlanetaryDefense(Building building) =>
            building.BuildingType is BuildingType.Defense or BuildingType.Weapon;

        /// <summary>
        /// Returns whether a building contributes to manufacturing or resource production.
        /// </summary>
        /// <param name="building">The building to classify.</param>
        /// <returns>True for manufacturing, mining, and refining facilities.</returns>
        private static bool IsProductionFacility(Building building) =>
            building.BuildingType
                is BuildingType.Shipyard
                    or BuildingType.TrainingFacility
                    or BuildingType.ConstructionFacility
                    or BuildingType.Mine
                    or BuildingType.Refinery;

        /// <summary>
        /// Replaces enemy mission intelligence when revealed.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="categories">The categories.</param>
        private void UpdateMissionIntelligence(
            Faction faction,
            Planet planet,
            PlanetSnapshot snapshot,
            PlanetIntelligenceCategory categories
        )
        {
            if (!categories.HasFlag(PlanetIntelligenceCategory.Missions))
                return;

            snapshot.Missions.Clear();
            AddEnemyMissionsToSnapshot(faction, planet, snapshot);
            foreach (Mission mission in snapshot.Missions)
            foreach (
                ISceneNode participant in mission.GetChildren<ISceneNode>(includeDisabled: true)
            )
            {
                snapshot.Officers.RemoveAll(item => item.InstanceID == participant.InstanceID);
                snapshot.SpecialForces.RemoveAll(item => item.InstanceID == participant.InstanceID);
                foreach (Fleet fleet in snapshot.Fleets)
                    RemoveEntityFromFleet(fleet, participant.InstanceID);
            }
        }

        /// <summary>
        /// Removes fleet cargo categories not included by an intelligence result.
        /// </summary>
        /// <param name="fleets">The copied fleets to filter.</param>
        /// <param name="categories">The revealed intelligence categories.</param>
        private static void FilterFleetIntelligence(
            IEnumerable<Fleet> fleets,
            PlanetIntelligenceCategory categories
        )
        {
            foreach (
                CapitalShip ship in fleets.SelectMany(fleet => fleet.GetChildren<CapitalShip>())
            )
            {
                if (!categories.HasFlag(PlanetIntelligenceCategory.Officers))
                    ship.RemoveChildren<Officer>(_ => true);
                if (!categories.HasFlag(PlanetIntelligenceCategory.Regiments))
                    ship.RemoveChildren<Regiment>(_ => true);
                if (!categories.HasFlag(PlanetIntelligenceCategory.SpecialForces))
                    ship.RemoveChildren<SpecialForces>(_ => true);
                if (!categories.HasFlag(PlanetIntelligenceCategory.Starfighters))
                    ship.RemoveChildren<Starfighter>(_ => true);
            }
        }

        /// <summary>
        /// Carries forward previously observed ship cargo that the current intelligence does not
        /// refresh.
        /// </summary>
        /// <param name="previousFleets">The previously observed fleets.</param>
        /// <param name="currentFleets">The fleets refreshed by the current intelligence.</param>
        /// <param name="categories">The categories refreshed by the current intelligence.</param>
        private static void PreserveUnrevealedFleetCargo(
            IEnumerable<Fleet> previousFleets,
            IEnumerable<Fleet> currentFleets,
            PlanetIntelligenceCategory categories
        )
        {
            Dictionary<string, CapitalShip> previousShips = previousFleets
                .SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                .Where(ship => !string.IsNullOrEmpty(ship.InstanceID))
                .GroupBy(ship => ship.InstanceID)
                .ToDictionary(group => group.Key, group => group.First());
            foreach (
                CapitalShip currentShip in currentFleets.SelectMany(fleet =>
                    fleet.GetChildren<CapitalShip>()
                )
            )
            {
                if (
                    string.IsNullOrEmpty(currentShip.InstanceID)
                    || !previousShips.TryGetValue(
                        currentShip.InstanceID,
                        out CapitalShip previousShip
                    )
                )
                    continue;

                if (!categories.HasFlag(PlanetIntelligenceCategory.Officers))
                    PreserveShipChildren(currentShip, previousShip.GetChildren<Officer>());
                if (!categories.HasFlag(PlanetIntelligenceCategory.Regiments))
                    PreserveShipChildren(currentShip, previousShip.GetChildren<Regiment>());
                if (!categories.HasFlag(PlanetIntelligenceCategory.SpecialForces))
                    PreserveShipChildren(currentShip, previousShip.GetChildren<SpecialForces>());
                if (!categories.HasFlag(PlanetIntelligenceCategory.Starfighters))
                    PreserveShipChildren(currentShip, previousShip.GetChildren<Starfighter>());
            }
        }

        /// <summary>
        /// Copies remembered children into a refreshed ship without reading their live state.
        /// </summary>
        /// <typeparam name="T">The remembered child type.</typeparam>
        /// <param name="destination">The refreshed ship.</param>
        /// <param name="rememberedChildren">The previously observed children.</param>
        private static void PreserveShipChildren<T>(
            CapitalShip destination,
            IEnumerable<T> rememberedChildren
        )
            where T : class, ISceneNode
        {
            foreach (T rememberedChild in rememberedChildren)
            {
                T copy = CopyEntityForSnapshot(rememberedChild);
                copy.SetParent(destination);
                destination.AddChild(copy);
            }
        }

        /// <summary>
        /// Replaces a unit's remembered placement with its currently observed hierarchy.
        /// Queue records remain independent of the unit's physical location.
        /// </summary>
        /// <typeparam name="T">The observed unit type.</typeparam>
        /// <param name="snapshot">The snapshot receiving the observation.</param>
        /// <param name="unit">The currently observed unit.</param>
        private static void RecordUnitIntelligence<T>(PlanetSnapshot snapshot, T unit)
            where T : class, ISceneNode
        {
            RemoveEntityFromSnapshot(snapshot, unit.InstanceID);
            T copy = CopyEntityForObservation(unit, snapshot.TickCaptured);
            Mission sourceMission = unit.GetParentOfType<Mission>();
            if (sourceMission != null)
            {
                Mission mission = snapshot.Missions.FirstOrDefault(item =>
                    item.InstanceID == sourceMission.InstanceID
                );
                if (mission == null)
                {
                    mission = CopyEntityForObservation(sourceMission, snapshot.TickCaptured);
                    foreach (
                        ISceneNode participant in mission
                            .GetChildren<ISceneNode>(includeDisabled: true)
                            .ToArray()
                    )
                        mission.RemoveChild(participant);
                    snapshot.Missions.Add(mission);
                }
                if (
                    sourceMission
                        .GetDecoyParticipants(includeDisabled: true)
                        .Any(item => item.InstanceID == unit.InstanceID)
                )
                    mission.AddDecoyParticipant((IMissionParticipant)copy);
                else
                    mission.AddChild(copy);
                copy.SetParent(mission);
                return;
            }
            RecordCarriedUnitSnapshot(snapshot, unit, copy);
        }

        /// <summary>
        /// Clears one recursively observed unit family before replacing its complete selection.
        /// </summary>
        /// <typeparam name="T">The observed unit family.</typeparam>
        /// <param name="snapshot">The snapshot being refreshed.</param>
        /// <param name="planet">The planet whose current container contents are observed.</param>
        private static void ClearNestedUnitIntelligence<T>(PlanetSnapshot snapshot, Planet planet)
            where T : class, ISceneNode
        {
            HashSet<string> observedParentIDs = planet
                .GetChildren<Fleet>()
                .SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                .Cast<ISceneNode>()
                .Concat(planet.GetChildren<Mission>())
                .Select(parent => parent.InstanceID)
                .ToHashSet();
            foreach (
                CapitalShip ship in snapshot
                    .Fleets.SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                    .Where(ship => observedParentIDs.Contains(ship.InstanceID))
            )
                ship.RemoveChildren<T>(_ => true);
            foreach (
                Mission mission in snapshot.Missions.Where(mission =>
                    observedParentIDs.Contains(mission.InstanceID)
                )
            )
            foreach (T participant in mission.GetChildren<T>(includeDisabled: true).ToArray())
                mission.RemoveChild(participant);
        }

        /// <summary>
        /// Removes stale alternate placements of freshly revealed fleet entities.
        /// </summary>
        /// <param name="snapshot">The snapshot containing the refreshed fleet hierarchy.</param>
        private static void ReconcileFleetPlacements(PlanetSnapshot snapshot)
        {
            ISceneNode[] observed = snapshot
                .Fleets.SelectMany(fleet => fleet.GetChildren<ISceneNode>(recursive: true))
                .ToArray();
            foreach (ISceneNode entity in observed)
            {
                snapshot.Officers.RemoveAll(item => item.InstanceID == entity.InstanceID);
                snapshot.Regiments.RemoveAll(item => item.InstanceID == entity.InstanceID);
                snapshot.SpecialForces.RemoveAll(item => item.InstanceID == entity.InstanceID);
                snapshot.Starfighters.RemoveAll(item => item.InstanceID == entity.InstanceID);
                foreach (Mission mission in snapshot.Missions)
                foreach (
                    ISceneNode participant in mission
                        .GetChildren<ISceneNode>(includeDisabled: true)
                        .Where(item => item.InstanceID == entity.InstanceID)
                        .ToArray()
                )
                    mission.RemoveChild(participant);
            }
        }

        /// <summary>
        /// Updates a faction's recorded owner for a planet and its already-known buildings without
        /// revealing other current state.
        /// </summary>
        /// <param name="faction">The faction receiving the ownership observation.</param>
        /// <param name="planet">The observed planet.</param>
        /// <param name="sector">The sector containing the planet.</param>
        /// <param name="currentTick">The tick when ownership was observed.</param>
        public void RecordPlanetOwnershipSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick
        )
        {
            if (faction == null || planet == null || sector == null)
                return;

            PlanetSectorSnapshot sectorSnapshot = GetOrCreatePlanetSectorSnapshot(faction, sector);
            faction.Fog.PlanetToSector[planet.InstanceID] = sector.InstanceID;
            if (!sectorSnapshot.Planets.TryGetValue(planet.InstanceID, out PlanetSnapshot snapshot))
            {
                snapshot = new PlanetSnapshot
                {
                    TickCaptured = currentTick,
                    FullyObservedAtTick = -1,
                    IsColonized = planet.IsColonized,
                    IsDestroyed = planet.IsDestroyed,
                };
                sectorSnapshot.Planets[planet.InstanceID] = snapshot;
            }

            UpdatePlanetOwnership(planet, snapshot);
        }

        /// <summary>
        /// Records the durable planet knowledge retained by a faction that just lost control.
        /// </summary>
        /// <param name="faction">The faction that lost control.</param>
        /// <param name="planet">The planet whose control changed.</param>
        /// <param name="sector">The sector containing the planet.</param>
        /// <param name="currentTick">The tick when control changed.</param>
        public void RecordPlanetLossSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick
        )
        {
            if (faction == null || planet == null || sector == null)
                return;

            planet.AddVisitor(faction.InstanceID);
            PlanetSectorSnapshot sectorSnapshot = GetOrCreatePlanetSectorSnapshot(faction, sector);
            faction.Fog.PlanetToSector[planet.InstanceID] = sector.InstanceID;
            sectorSnapshot.Planets.TryGetValue(
                planet.InstanceID,
                out PlanetSnapshot previousSnapshot
            );

            PlanetSnapshot snapshot = CreatePlanetSnapshot(planet, currentTick);
            PlanetIntelligenceCategory discardedCategories =
                PlanetIntelligenceCategory.CapitalShips
                | PlanetIntelligenceCategory.Starfighters
                | PlanetIntelligenceCategory.GroundForces
                | PlanetIntelligenceCategory.Regiments
                | PlanetIntelligenceCategory.SpecialForces
                | PlanetIntelligenceCategory.Officers
                | PlanetIntelligenceCategory.Fleets;
            snapshot.RevealedCategories =
                (previousSnapshot?.RevealedCategories ?? PlanetIntelligenceCategory.None)
                & ~discardedCategories;
            snapshot.Buildings.AddRange(
                planet
                    .GetChildren<Building>(includeDisabled: true)
                    .Where(building => building.ManufacturingStatus == ManufacturingStatus.Complete)
                    .Select(building => CopyEntityForObservation(building, currentTick))
            );
            CarryForwardMissionIntelligence(previousSnapshot, snapshot);
            PreserveManufacturingQueue(previousSnapshot, snapshot);

            ReconcileEntityLocations(faction, planet.InstanceID, snapshot);
            sectorSnapshot.Planets[planet.InstanceID] = snapshot;
            RemoveUnrepresentedEntityLocations(faction);
        }

        /// <summary>
        /// Updates ownership on a known planet and its known buildings.
        /// </summary>
        /// <param name="planet">The authoritative planet containing the current ownership.</param>
        /// <param name="snapshot">The existing snapshot to update.</param>
        private static void UpdatePlanetOwnership(Planet planet, PlanetSnapshot snapshot)
        {
            snapshot.OwnerInstanceID = planet.OwnerInstanceID;
            UpdateKnownBuildingOwnership(planet, snapshot);
            RemoveInvalidatedResearchMissions(snapshot);
        }

        /// <summary>
        /// Removes remembered research missions that cannot continue under the known owner.
        /// </summary>
        /// <param name="snapshot">The snapshot whose ownership and missions are known.</param>
        private static void RemoveInvalidatedResearchMissions(PlanetSnapshot snapshot)
        {
            snapshot.Missions.RemoveAll(mission =>
                mission is ResearchMission
                && mission.GetOwnerInstanceID() != snapshot.OwnerInstanceID
            );
        }

        /// <summary>
        /// Updates ownership on buildings already present in a planet snapshot without adding
        /// buildings the faction has not observed.
        /// </summary>
        /// <param name="planet">The authoritative planet containing the current buildings.</param>
        /// <param name="snapshot">The snapshot containing previously observed buildings.</param>
        private static void UpdateKnownBuildingOwnership(Planet planet, PlanetSnapshot snapshot)
        {
            Dictionary<string, string> currentOwners = planet
                .GetChildren<Building>(includeDisabled: true)
                .Where(building => !string.IsNullOrEmpty(building.InstanceID))
                .ToDictionary(
                    building => building.InstanceID,
                    building => building.OwnerInstanceID
                );
            foreach (Building building in snapshot.Buildings)
            {
                if (
                    !string.IsNullOrEmpty(building.InstanceID)
                    && currentOwners.TryGetValue(building.InstanceID, out string ownerInstanceID)
                )
                    building.SetOwnerInstanceID(ownerInstanceID);
            }
        }

        /// <summary>
        /// Replaces a faction's planet snapshot with the currently observable state.
        /// </summary>
        /// <param name="faction">The faction receiving the observation.</param>
        /// <param name="planet">The observed planet.</param>
        /// <param name="sector">The sector containing the planet.</param>
        /// <param name="currentTick">The tick when the observation is recorded.</param>
        /// <param name="includeEspionageIntelligence">Whether complete espionage intelligence is observable.</param>
        /// <param name="includePersonnel">Whether officers and special forces are observable.</param>
        /// <param name="includeManufacturingIntelligence">Whether current manufacturing queues are observable.</param>
        /// <param name="batch">The optional index shared only by this synchronous observation group.</param>
        /// <param name="activeChildrenAt">The optional occupancy lookup shared with visibility checks.</param>
        /// <returns>True when a planet snapshot was recorded.</returns>
        private bool RecordPlanetSnapshot(
            Faction faction,
            Planet planet,
            PlanetSector sector,
            int currentTick,
            bool includeEspionageIntelligence,
            bool includePersonnel,
            bool includeManufacturingIntelligence,
            ObservationBatch batch = null,
            Func<Planet, IReadOnlyList<ISceneNode>> activeChildrenAt = null
        )
        {
            if (faction == null || planet == null || sector == null)
                return false;

            planet.AddVisitor(faction.InstanceID);

            PlanetSectorSnapshot sectorSnapshot = GetOrCreatePlanetSectorSnapshot(faction, sector);
            faction.Fog.PlanetToSector[planet.InstanceID] = sector.InstanceID;
            sectorSnapshot.Planets.TryGetValue(
                planet.InstanceID,
                out PlanetSnapshot previousSnapshot
            );

            PlanetSnapshot planetSnapshot = CreatePlanetSnapshot(planet, currentTick);
            planetSnapshot.FleetsObservedAtTick = currentTick;
            IReadOnlyList<ISceneNode> activeChildren =
                activeChildrenAt?.Invoke(planet) ?? planet.GetChildren();
            batch?.GroupChildren(activeChildren);
            if (includePersonnel)
            {
                AddOfficersToSnapshot(
                    faction,
                    batch?.Officers ?? activeChildren.OfType<Officer>(),
                    planetSnapshot,
                    includeEspionageIntelligence
                );
            }
            AddFleetsToSnapshot(
                faction,
                batch?.Fleets ?? activeChildren.OfType<Fleet>(),
                planetSnapshot,
                includeEspionageIntelligence,
                includeInTransit: includeEspionageIntelligence,
                includePersonnel: includePersonnel
            );
            AddEntityCopiesToSnapshot(
                batch?.Regiments ?? activeChildren.OfType<Regiment>(),
                planetSnapshot.Regiments,
                faction,
                includeEspionageIntelligence,
                currentTick
            );
            if (includePersonnel)
            {
                AddEntityCopiesToSnapshot(
                    batch?.SpecialForces ?? activeChildren.OfType<SpecialForces>(),
                    planetSnapshot.SpecialForces,
                    faction,
                    includeEspionageIntelligence,
                    currentTick
                );
            }
            AddBuildingCopiesToSnapshot(
                planet.DirectBuildings,
                planetSnapshot.Buildings,
                faction,
                planet.InstanceID,
                previousSnapshot,
                includeEspionageIntelligence,
                currentTick,
                batch?.ReplacedBuildings
            );
            AddEntityCopiesToSnapshot(
                batch?.Starfighters ?? activeChildren.OfType<Starfighter>(),
                planetSnapshot.Starfighters,
                faction,
                includeEspionageIntelligence,
                currentTick
            );

            if (includeEspionageIntelligence)
            {
                planetSnapshot.RevealedCategories = PlanetIntelligenceCategory.All;
                foreach (Starfighter fighter in planetSnapshot.Starfighters)
                {
                    if (
                        IsIncomingRaidObservation(fighter, planet.InstanceID)
                        && !string.IsNullOrEmpty(fighter.Movement.MovementGroupID)
                        && fighter.Movement.DestinationPlanetInstanceID == planet.InstanceID
                    )
                        planetSnapshot.EspionageRaidMovementGroups[fighter.InstanceID] = fighter
                            .Movement
                            .MovementGroupID;
                }
                AddEnemyMissionsToSnapshot(faction, planet, planetSnapshot);
                AddManufacturingQueueToSnapshot(planet, planetSnapshot);
            }
            else
            {
                planetSnapshot.RevealedCategories =
                    previousSnapshot?.RevealedCategories ?? PlanetIntelligenceCategory.None;
                if (previousSnapshot?.Missions.Count > 0)
                {
                    HashSet<string> observedIDs = GetSnapshotEntityIDs(planetSnapshot);
                    CarryForwardMissionIntelligence(previousSnapshot, planetSnapshot);
                    foreach (Mission mission in planetSnapshot.Missions)
                    foreach (
                        ISceneNode participant in mission
                            .GetChildren<ISceneNode>(includeDisabled: true)
                            .Where(item => observedIDs.Contains(item.InstanceID))
                            .ToArray()
                    )
                        mission.RemoveChild(participant);
                }
                PreserveIncomingFleetIntelligence(previousSnapshot, planetSnapshot);
                PreserveIncomingRaidIntelligence(
                    previousSnapshot,
                    planetSnapshot,
                    activeChildren.OfType<Starfighter>(),
                    planet.InstanceID
                );
                if (includeManufacturingIntelligence)
                    AddManufacturingQueueToSnapshot(planet, planetSnapshot);
                else
                    PreserveManufacturingIntelligence(previousSnapshot, planetSnapshot, planet);
            }

            if (!includePersonnel)
            {
                RemovePersonnelFromFleets(planetSnapshot.Fleets);
                PreservePersonnelIntelligence(previousSnapshot, planetSnapshot);
            }

            ReconcileEntityLocations(faction, planet.InstanceID, planetSnapshot, batch);
            sectorSnapshot.Planets[planet.InstanceID] = planetSnapshot;
            return true;
        }

        /// <summary>
        /// Carries remembered personnel through an observation that cannot reveal their presence or
        /// absence, retaining their previous placement and observation age.
        /// </summary>
        /// <param name="previousSnapshot">The prior intelligence containing personnel records.</param>
        /// <param name="snapshot">The replacement snapshot receiving remembered personnel.</param>
        private static void PreservePersonnelIntelligence(
            PlanetSnapshot previousSnapshot,
            PlanetSnapshot snapshot
        )
        {
            if (previousSnapshot == null)
                return;

            snapshot.FullyObservedAtTick = previousSnapshot.FullyObservedAtTick;
            snapshot.Officers.AddRange(previousSnapshot.Officers.Select(CopyEntityForSnapshot));
            snapshot.SpecialForces.AddRange(
                previousSnapshot.SpecialForces.Select(CopyEntityForSnapshot)
            );
            PreserveUnrevealedFleetCargo(
                previousSnapshot.Fleets,
                snapshot.Fleets,
                PlanetIntelligenceCategory.Regiments | PlanetIntelligenceCategory.Starfighters
            );
        }

        /// <summary>
        /// Records enemy missions exposed by a successful espionage observation.
        /// </summary>
        /// <param name="faction">The faction receiving the intelligence.</param>
        /// <param name="planet">The planet whose missions were observed.</param>
        /// <param name="snapshot">The snapshot receiving mission copies.</param>
        private static void AddEnemyMissionsToSnapshot(
            Faction faction,
            Planet planet,
            PlanetSnapshot snapshot
        )
        {
            snapshot.Missions.AddRange(
                planet
                    .GetChildren<Mission>()
                    .Where(mission => mission.GetOwnerInstanceID() != faction.InstanceID)
                    .Select(mission => CopyEntityForObservation(mission, snapshot.TickCaptured))
            );
        }

        /// <summary>
        /// Retains previously gathered full and selective mission intelligence.
        /// </summary>
        /// <param name="previousSnapshot">The prior intelligence snapshot.</param>
        /// <param name="snapshot">The replacement snapshot.</param>
        private static void CarryForwardMissionIntelligence(
            PlanetSnapshot previousSnapshot,
            PlanetSnapshot snapshot
        )
        {
            if (previousSnapshot == null)
                return;

            snapshot.Missions.AddRange(
                previousSnapshot.Missions.Select(mission => CopyEntityForSnapshot(mission))
            );
        }

        /// <summary>
        /// Retains incoming fleets learned through espionage during an ordinary observation.
        /// </summary>
        /// <param name="previousSnapshot">The prior intelligence snapshot.</param>
        /// <param name="snapshot">The replacement snapshot.</param>
        private static void PreserveIncomingFleetIntelligence(
            PlanetSnapshot previousSnapshot,
            PlanetSnapshot snapshot
        )
        {
            if (
                previousSnapshot?.Fleets is { Count: 0 }
                || (
                    previousSnapshot?.HasIntelligence(PlanetIntelligenceCategory.CapitalShips)
                        != true
                    && previousSnapshot?.HasIntelligence(PlanetIntelligenceCategory.Fleets) != true
                )
            )
                return;

            foreach (
                Fleet fleet in previousSnapshot.Fleets.Where(fleet =>
                    fleet.Movement != null
                    && snapshot.Fleets.All(current => current.InstanceID != fleet.InstanceID)
                )
            )
            {
                snapshot.Fleets.Add(CopyFleetForSnapshot(fleet));
            }
        }

        /// <summary>
        /// Retains espionage observations of incoming raids that remain current.
        /// </summary>
        /// <param name="previousSnapshot">The previous intelligence snapshot.</param>
        /// <param name="snapshot">The replacement snapshot.</param>
        /// <param name="currentStarfighters">The currently observed fighters.</param>
        /// <param name="planetId">The observed planet instance ID.</param>
        private static void PreserveIncomingRaidIntelligence(
            PlanetSnapshot previousSnapshot,
            PlanetSnapshot snapshot,
            IEnumerable<Starfighter> currentStarfighters,
            string planetId
        )
        {
            if (
                previousSnapshot?.HasIntelligence(PlanetIntelligenceCategory.Starfighters) != true
                || previousSnapshot.EspionageRaidMovementGroups.Count == 0
            )
                return;

            Dictionary<string, Starfighter> currentById = currentStarfighters.ToDictionary(
                fighter => fighter.InstanceID
            );
            foreach (Starfighter observed in previousSnapshot.Starfighters)
            {
                if (
                    currentById.TryGetValue(observed.InstanceID, out Starfighter current)
                    && HasEspionageRaidObservation(previousSnapshot, observed, planetId)
                    && IsSameIncomingRaidObservation(observed, current, planetId)
                )
                {
                    snapshot.Starfighters.Add(CopyEntityForSnapshot(observed));
                    snapshot.EspionageRaidMovementGroups[observed.InstanceID] = observed
                        .Movement
                        .MovementGroupID;
                }
            }
        }

        /// <summary>
        /// Checks whether a fighter represents an incoming raid at the observed planet.
        /// </summary>
        /// <param name="fighter">The observed fighter.</param>
        /// <param name="planetId">The observed planet instance ID.</param>
        /// <returns>True when the fighter is in transit from another raid origin.</returns>
        internal static bool IsIncomingRaidObservation(Starfighter fighter, string planetId)
        {
            return fighter?.Movement != null
                && !string.IsNullOrEmpty(fighter.RaidOriginPlanetInstanceID)
                && fighter.RaidOriginPlanetInstanceID != planetId;
        }

        /// <summary>
        /// Checks whether a snapshot records the incoming raid through espionage.
        /// </summary>
        /// <param name="snapshot">The intelligence snapshot.</param>
        /// <param name="observed">The observed fighter.</param>
        /// <param name="planetId">The observed planet instance ID.</param>
        /// <returns>True when the recorded movement group matches the incoming raid.</returns>
        internal static bool HasEspionageRaidObservation(
            PlanetSnapshot snapshot,
            Starfighter observed,
            string planetId
        )
        {
            return IsIncomingRaidObservation(observed, planetId)
                && observed.Movement.DestinationPlanetInstanceID == planetId
                && snapshot.EspionageRaidMovementGroups.TryGetValue(
                    observed.InstanceID,
                    out string groupId
                )
                && groupId == observed.Movement.MovementGroupID;
        }

        /// <summary>
        /// Checks whether an observed raid still matches a current incoming movement.
        /// </summary>
        /// <param name="observed">The previously observed fighter.</param>
        /// <param name="current">The current fighter.</param>
        /// <param name="planetId">The observed planet instance ID.</param>
        /// <returns>True when both observations represent the same incoming raid.</returns>
        internal static bool IsSameIncomingRaidObservation(
            Starfighter observed,
            Starfighter current,
            string planetId
        )
        {
            return IsIncomingRaidObservation(observed, planetId)
                && IsIncomingRaidObservation(current, planetId)
                && !string.IsNullOrEmpty(observed.Movement.MovementGroupID)
                && observed.Movement.DestinationPlanetInstanceID == planetId
                && current.Movement.DestinationPlanetInstanceID == planetId
                && observed.RaidOriginPlanetInstanceID == current.RaidOriginPlanetInstanceID
                && observed.Movement.MovementGroupID == current.Movement.MovementGroupID;
        }

        /// <summary>
        /// Reconciles the entity-location index with every entity represented by a new snapshot.
        /// </summary>
        /// <param name="faction">The faction whose fog state is being updated.</param>
        /// <param name="planetId">The observed planet instance ID.</param>
        /// <param name="snapshot">The replacement snapshot for the observed planet.</param>
        /// <param name="batch">The optional candidate index owned by the current observation group.</param>
        private void ReconcileEntityLocations(
            Faction faction,
            string planetId,
            PlanetSnapshot snapshot,
            ObservationBatch batch = null
        )
        {
            HashSet<string> snapshotEntityIds = GetSnapshotEntityIDs(snapshot, batch?.ObservedIds);
            List<string> absentEntityIds =
                batch == null || faction.Fog.EntityLastSeenAt == null
                    ? FindAbsentEntityIDs(faction.Fog.EntityLastSeenAt, planetId, snapshotEntityIds)
                    : batch.FindAbsentEntityIDs(
                        faction.Fog.EntityLastSeenAt,
                        planetId,
                        snapshotEntityIds
                    );

            foreach (string entityId in absentEntityIds)
                faction.Fog.EntityLastSeenAt.Remove(entityId);

            foreach (string entityId in snapshotEntityIds)
                InvalidateEntityFromOtherSnapshots(faction, entityId, planetId);
        }

        /// <summary>
        /// Selects absent entries from the current forward index in its existing enumeration order.
        /// </summary>
        /// <param name="locations">The authoritative entity-to-planet index.</param>
        /// <param name="planetId">The planet whose absent entries are requested.</param>
        /// <param name="snapshotEntityIds">The entities represented by its replacement snapshot.</param>
        /// <returns>The current entries that are no longer represented at that planet.</returns>
        private static List<string> FindAbsentEntityIDs(
            Dictionary<string, string> locations,
            string planetId,
            HashSet<string> snapshotEntityIds
        )
        {
            return locations
                .Where(entry => entry.Value == planetId && !snapshotEntityIds.Contains(entry.Key))
                .Select(entry => entry.Key)
                .ToList();
        }

        /// <summary>
        /// Removes orphaned location entries after all snapshots in an observation batch are settled.
        /// </summary>
        /// <param name="faction">The faction whose retained intelligence is reconciled.</param>
        private static void RemoveUnrepresentedEntityLocations(Faction faction)
        {
            Dictionary<string, HashSet<string>> retainedEntityIDs = faction
                .Fog.Snapshots.Values.SelectMany(sector => sector.Planets)
                .ToDictionary(entry => entry.Key, entry => GetSnapshotEntityIDs(entry.Value));
            List<string> stale = null;
            foreach (KeyValuePair<string, string> entry in faction.Fog.EntityLastSeenAt)
                if (
                    entry.Value == null
                    || !retainedEntityIDs.TryGetValue(entry.Value, out HashSet<string> retainedIDs)
                    || !retainedIDs.Contains(entry.Key)
                )
                    (stale ??= new List<string>()).Add(entry.Key);
            if (stale != null)
                foreach (string id in stale)
                    faction.Fog.EntityLastSeenAt.Remove(id);
        }

        /// <summary>
        /// Collects every entity instance ID represented by a planet snapshot.
        /// </summary>
        /// <param name="snapshot">The snapshot to inspect.</param>
        /// <param name="buffer">Optional scratch set reused only within a synchronous batch.</param>
        /// <returns>The represented entity instance IDs.</returns>
        private static HashSet<string> GetSnapshotEntityIDs(
            PlanetSnapshot snapshot,
            HashSet<string> buffer = null
        )
        {
            List<Fleet> fleets = snapshot.Fleets ?? throw new ArgumentNullException("source");
            List<Mission> missions = snapshot.Missions ?? throw new ArgumentNullException("source");
            List<Officer> officers = snapshot.Officers ?? throw new ArgumentNullException("source");
            List<Regiment> regiments =
                snapshot.Regiments ?? throw new ArgumentNullException("second");
            List<SpecialForces> specialForces =
                snapshot.SpecialForces ?? throw new ArgumentNullException("second");
            List<Building> buildings =
                snapshot.Buildings ?? throw new ArgumentNullException("second");
            List<Starfighter> starfighters =
                snapshot.Starfighters ?? throw new ArgumentNullException("second");
            HashSet<string> entityIds =
                buffer
                ?? new HashSet<string>(
                    officers.Count
                        + fleets.Count
                        + missions.Count
                        + regiments.Count
                        + specialForces.Count
                        + buildings.Count
                        + starfighters.Count
                );
            entityIds.Clear();
            foreach (Officer officer in officers)
                AddSnapshotEntityID(entityIds, officer);
            foreach (Fleet fleet in fleets)
            {
                IReadOnlyList<ISceneNode> descendants = fleet.GetChildren<ISceneNode>(
                    recursive: true
                );
                AddSnapshotEntityID(entityIds, fleet);
                foreach (ISceneNode descendant in descendants)
                    AddSnapshotEntityID(entityIds, descendant);
            }
            foreach (Mission mission in missions)
            {
                IReadOnlyList<ISceneNode> descendants = mission.GetChildren<ISceneNode>(
                    recursive: true
                );
                AddSnapshotEntityID(entityIds, mission);
                foreach (ISceneNode descendant in descendants)
                    AddSnapshotEntityID(entityIds, descendant);
            }
            foreach (Regiment regiment in regiments)
                AddSnapshotEntityID(entityIds, regiment);
            foreach (SpecialForces unit in specialForces)
                AddSnapshotEntityID(entityIds, unit);
            foreach (Building building in buildings)
                AddSnapshotEntityID(entityIds, building);
            foreach (Starfighter starfighter in starfighters)
                AddSnapshotEntityID(entityIds, starfighter);
            return entityIds;
        }

        /// <summary>
        /// Adds one represented entity's nonempty identifier to the snapshot's independent set.
        /// </summary>
        /// <param name="entityIds">The identifiers already collected for this snapshot.</param>
        /// <param name="entity">The next entity in snapshot traversal order.</param>
        private static void AddSnapshotEntityID(HashSet<string> entityIds, ISceneNode entity)
        {
            string entityId = entity.InstanceID;
            if (!string.IsNullOrEmpty(entityId))
                entityIds.Add(entityId);
        }

        /// <summary>
        /// Removes an entity from all saved planet snapshots for a faction.
        /// </summary>
        /// <param name="faction">The faction whose snapshots are updated.</param>
        /// <param name="entityId">The entity instance ID to remove.</param>
        public void RemoveEntityFromSnapshots(Faction faction, string entityId)
        {
            if (faction == null || string.IsNullOrEmpty(entityId))
                return;

            foreach (PlanetSectorSnapshot sectorSnapshot in faction.Fog.Snapshots.Values)
            {
                foreach (PlanetSnapshot planetSnapshot in sectorSnapshot.Planets.Values)
                {
                    RemoveEntityFromSnapshot(planetSnapshot, entityId);
                    planetSnapshot.ManufacturingQueueItems.RemoveAll(item =>
                        item.InstanceID == entityId
                    );
                }
            }

            faction.Fog.EntityLastSeenAt.Remove(entityId);
        }

        /// <summary>
        /// Removes an entity from one remembered planet without discarding a newer location.
        /// </summary>
        /// <param name="faction">The faction whose snapshot is updated.</param>
        /// <param name="entityId">The entity instance ID to remove.</param>
        /// <param name="planetId">The planet where the entity is no longer present.</param>
        internal void RemoveEntityFromPlanetSnapshot(
            Faction faction,
            string entityId,
            string planetId
        )
        {
            if (faction == null || string.IsNullOrEmpty(entityId) || string.IsNullOrEmpty(planetId))
                return;

            RemoveEntityFromOldSnapshot(faction, entityId, planetId);
            if (
                faction.Fog.EntityLastSeenAt.TryGetValue(entityId, out string lastSeenPlanetId)
                && lastSeenPlanetId == planetId
            )
            {
                faction.Fog.EntityLastSeenAt.Remove(entityId);
            }
        }

        /// <summary>
        /// Repairs the entity-location index and removes duplicate remembered entities.
        /// Existing save data can contain the same entity in more than one planet snapshot when
        /// live visibility exposed a newer location without recording a new observation.
        /// </summary>
        /// <param name="faction">The faction whose remembered state is repaired.</param>
        public void ReconcileEntityLocations(Faction faction)
        {
            if (faction?.Fog == null)
                return;

            Dictionary<string, List<SnapshotEntityLocation>> locationsByEntityId =
                new Dictionary<string, List<SnapshotEntityLocation>>();
            foreach (
                KeyValuePair<string, PlanetSectorSnapshot> sectorEntry in faction.Fog.Snapshots
            )
            {
                foreach (
                    KeyValuePair<string, PlanetSnapshot> planetEntry in sectorEntry.Value.Planets
                )
                {
                    faction.Fog.PlanetToSector[planetEntry.Key] = sectorEntry.Key;
                    foreach (string entityId in GetSnapshotEntityIDs(planetEntry.Value))
                    {
                        if (
                            !locationsByEntityId.TryGetValue(
                                entityId,
                                out List<SnapshotEntityLocation> locations
                            )
                        )
                        {
                            locations = new List<SnapshotEntityLocation>();
                            locationsByEntityId[entityId] = locations;
                        }

                        locations.Add(
                            new SnapshotEntityLocation(
                                planetEntry.Key,
                                planetEntry.Value,
                                planetEntry.Value.TickCaptured
                            )
                        );
                    }
                }
            }

            Dictionary<string, string> repairedLocations = new Dictionary<string, string>();
            foreach (
                KeyValuePair<
                    string,
                    List<SnapshotEntityLocation>
                > entityEntry in locationsByEntityId
            )
            {
                SnapshotEntityLocation retainedLocation = SelectRetainedLocation(
                    faction,
                    entityEntry.Key,
                    entityEntry.Value
                );
                repairedLocations[entityEntry.Key] = retainedLocation.PlanetId;

                foreach (
                    SnapshotEntityLocation staleLocation in entityEntry.Value.Where(location =>
                        !ReferenceEquals(location.Snapshot, retainedLocation.Snapshot)
                    )
                )
                {
                    RemoveEntityFromSnapshot(staleLocation.Snapshot, entityEntry.Key);
                }
            }

            faction.Fog.EntityLastSeenAt.Clear();
            foreach (
                KeyValuePair<string, string> repairedLocation in repairedLocations.Where(entry =>
                    SnapshotContainsEntity(faction, entry.Value, entry.Key)
                )
            )
            {
                faction.Fog.EntityLastSeenAt[repairedLocation.Key] = repairedLocation.Value;
            }
        }

        /// <summary>
        /// Selects the authoritative remembered location for one entity.
        /// </summary>
        /// <param name="faction">The faction whose location index is being repaired.</param>
        /// <param name="entityId">The entity instance identifier.</param>
        /// <param name="locations">Every snapshot currently containing the entity.</param>
        /// <returns>The retained snapshot location.</returns>
        private static SnapshotEntityLocation SelectRetainedLocation(
            Faction faction,
            string entityId,
            IReadOnlyList<SnapshotEntityLocation> locations
        )
        {
            if (faction.Fog.EntityLastSeenAt.TryGetValue(entityId, out string indexedPlanetId))
            {
                SnapshotEntityLocation indexedLocation = locations.FirstOrDefault(location =>
                    location.PlanetId == indexedPlanetId
                );
                if (indexedLocation != null)
                    return indexedLocation;
            }

            return locations
                .OrderByDescending(location => location.TickCaptured)
                .ThenBy(location => location.PlanetId, StringComparer.Ordinal)
                .First();
        }

        /// <summary>
        /// Returns whether a remembered planet still contains an entity after duplicate cleanup.
        /// </summary>
        /// <param name="faction">The faction whose snapshots are inspected.</param>
        /// <param name="planetId">The remembered planet identifier.</param>
        /// <param name="entityId">The entity instance identifier.</param>
        /// <returns>True when the entity remains in the requested planet snapshot.</returns>
        private static bool SnapshotContainsEntity(
            Faction faction,
            string planetId,
            string entityId
        )
        {
            if (
                !faction.Fog.PlanetToSector.TryGetValue(planetId, out string sectorId)
                || !faction.Fog.Snapshots.TryGetValue(
                    sectorId,
                    out PlanetSectorSnapshot sectorSnapshot
                )
                || !sectorSnapshot.Planets.TryGetValue(planetId, out PlanetSnapshot planetSnapshot)
            )
                return false;

            return GetSnapshotEntityIDs(planetSnapshot).Contains(entityId);
        }

        /// <summary>
        /// Returns the sector snapshot for a faction, creating it when needed.
        /// </summary>
        /// <param name="faction">The faction that owns the fog state.</param>
        /// <param name="sector">The sector being observed.</param>
        /// <returns>The snapshot for the observed sector.</returns>
        private PlanetSectorSnapshot GetOrCreatePlanetSectorSnapshot(
            Faction faction,
            PlanetSector sector
        )
        {
            if (
                !faction.Fog.Snapshots.TryGetValue(
                    sector.InstanceID,
                    out PlanetSectorSnapshot snapshot
                )
            )
            {
                snapshot = new PlanetSectorSnapshot();
                faction.Fog.Snapshots[sector.InstanceID] = snapshot;
            }

            return snapshot;
        }

        /// <summary>
        /// Creates a planet snapshot from the current planet state.
        /// </summary>
        /// <param name="planet">The observed planet.</param>
        /// <param name="currentTick">The tick when the observation is recorded.</param>
        /// <returns>The planet snapshot.</returns>
        private PlanetSnapshot CreatePlanetSnapshot(Planet planet, int currentTick)
        {
            return new PlanetSnapshot
            {
                TickCaptured = currentTick,
                FullyObservedAtTick = currentTick,
                OwnerInstanceID = planet.OwnerInstanceID,
                IsColonized = planet.IsColonized,
                IsInUprising = planet.IsInUprising,
                IsDestroyed = planet.IsDestroyed,
                IsHeadquarters = planet.IsHeadquarters,
                NumRawResourceNodes = planet.NumRawResourceNodes,
                EnergyCapacity = planet.EnergyCapacity,
                AllocatedEnergy = planet.AllocatedEnergy,
                PopularSupport = new Dictionary<string, int>(planet.PopularSupport),
            };
        }

        /// <summary>
        /// Copies current strategic planet state into an existing snapshot.
        /// </summary>
        /// <param name="snapshot">The snapshot to update.</param>
        /// <param name="planet">The live planet state.</param>
        /// <param name="currentTick">The observation tick.</param>
        private static void UpdatePlanetState(
            PlanetSnapshot snapshot,
            Planet planet,
            int currentTick
        )
        {
            UpdatePlanetControlState(snapshot, planet, currentTick);
            UpdatePlanetResourceState(snapshot, planet, currentTick);
            UpdatePlanetDetailState(snapshot, planet);
        }

        /// <summary>
        /// Copies current ownership and popular-support information into a planet snapshot.
        /// </summary>
        /// <param name="snapshot">The snapshot to update.</param>
        /// <param name="planet">The live planet state.</param>
        /// <param name="currentTick">The observation tick.</param>
        private static void UpdatePlanetControlState(
            PlanetSnapshot snapshot,
            Planet planet,
            int currentTick
        )
        {
            UpdatePlanetStatusState(snapshot, planet, currentTick);
            snapshot.PopularSupport = new Dictionary<string, int>(planet.PopularSupport);
        }

        /// <summary>
        /// Copies the basic planet status supplied with every category observation.
        /// </summary>
        /// <param name="snapshot">The snapshot to update.</param>
        /// <param name="planet">The live planet state.</param>
        /// <param name="currentTick">The observation tick.</param>
        private static void UpdatePlanetStatusState(
            PlanetSnapshot snapshot,
            Planet planet,
            int currentTick
        )
        {
            snapshot.TickCaptured = currentTick;
            snapshot.OwnerInstanceID = planet.OwnerInstanceID;
            snapshot.IsColonized = planet.IsColonized;
            snapshot.IsDestroyed = planet.IsDestroyed;
        }

        /// <summary>
        /// Copies current energy and raw-material information into a planet snapshot.
        /// </summary>
        /// <param name="snapshot">The snapshot to update.</param>
        /// <param name="planet">The live planet state.</param>
        /// <param name="currentTick">The observation tick.</param>
        private static void UpdatePlanetResourceState(
            PlanetSnapshot snapshot,
            Planet planet,
            int currentTick
        )
        {
            snapshot.TickCaptured = currentTick;
            snapshot.NumRawResourceNodes = planet.NumRawResourceNodes;
            snapshot.EnergyCapacity = planet.EnergyCapacity;
        }

        /// <summary>
        /// Copies planet details omitted from narrower control and resource intelligence.
        /// </summary>
        /// <param name="snapshot">The snapshot to update.</param>
        /// <param name="planet">The live planet state.</param>
        private static void UpdatePlanetDetailState(PlanetSnapshot snapshot, Planet planet)
        {
            snapshot.IsInUprising = planet.IsInUprising;
            snapshot.IsHeadquarters = planet.IsHeadquarters;
            snapshot.AllocatedEnergy = planet.AllocatedEnergy;
        }

        /// <summary>
        /// Adds visible officers to a planet snapshot.
        /// </summary>
        /// <param name="faction">The faction receiving the snapshot.</param>
        /// <param name="officers">The active officers at the observed planet.</param>
        /// <param name="snapshot">The snapshot being populated.</param>
        /// <param name="includeInTransit">Whether moving officers should be included.</param>
        private void AddOfficersToSnapshot(
            Faction faction,
            IEnumerable<Officer> officers,
            PlanetSnapshot snapshot,
            bool includeInTransit
        )
        {
            foreach (Officer officer in officers)
            {
                if (officer.OwnerInstanceID == faction.InstanceID && !officer.IsCaptured)
                {
                    RemoveEntityFromSnapshotState(faction, officer.InstanceID);
                    continue;
                }

                if (!includeInTransit && !IsObservableAtPlanet(officer, faction.InstanceID))
                    continue;

                snapshot.Officers.Add(CopyEntityForObservation(officer, snapshot.TickCaptured));
            }
        }

        /// <summary>
        /// Adds visible fleets to a planet snapshot.
        /// </summary>
        /// <param name="faction">The faction receiving the snapshot.</param>
        /// <param name="fleets">The active fleets at the observed planet.</param>
        /// <param name="snapshot">The snapshot being populated.</param>
        /// <param name="includeEspionageIntelligence">Whether hidden intelligence should be included.</param>
        /// <param name="includeInTransit">Whether fleets still traveling to the planet are observable.</param>
        /// <param name="includePersonnel">Whether personnel aboard observed fleets should be included.</param>
        private void AddFleetsToSnapshot(
            Faction faction,
            IEnumerable<Fleet> fleets,
            PlanetSnapshot snapshot,
            bool includeEspionageIntelligence,
            bool includeInTransit,
            bool includePersonnel = true
        )
        {
            foreach (Fleet fleet in fleets)
            {
                if (fleet.GetChildren<CapitalShip>().Count == 0)
                    continue;
                if (fleet.OwnerInstanceID == faction.InstanceID)
                {
                    RemoveEntityFromSnapshotState(faction, fleet.InstanceID);
                    continue;
                }

                if (!includeInTransit && !IsObservableAtPlanet(fleet, faction.InstanceID))
                    continue;

                Fleet fleetCopy = CopyObservedFleetForSnapshot(
                    fleet,
                    faction.InstanceID,
                    includeEspionageIntelligence,
                    includeInTransit,
                    snapshot.TickCaptured
                );
                if (fleetCopy == null)
                    continue;

                if (!includePersonnel)
                    RemovePersonnelFromFleet(fleetCopy);

                snapshot.Fleets.Add(fleetCopy);
            }
        }

        /// <summary>
        /// Removes officers and special forces from observed fleets.
        /// </summary>
        /// <param name="fleets">The observed fleet copies to filter.</param>
        private static void RemovePersonnelFromFleets(IEnumerable<Fleet> fleets)
        {
            foreach (Fleet fleet in fleets)
                RemovePersonnelFromFleet(fleet);
        }

        /// <summary>
        /// Removes officers and special forces from one observed fleet.
        /// </summary>
        /// <param name="fleet">The observed fleet copy to filter.</param>
        private static void RemovePersonnelFromFleet(Fleet fleet)
        {
            foreach (CapitalShip ship in fleet.GetChildren<CapitalShip>())
            {
                ship.RemoveChildren<Officer>(_ => true);
                ship.RemoveChildren<SpecialForces>(_ => true);
            }
        }

        /// <summary>
        /// Adds observable buildings while retaining completed facilities owned by the observer.
        /// </summary>
        /// <param name="source">The live buildings.</param>
        /// <param name="destination">The snapshot building list.</param>
        /// <param name="faction">The faction receiving the snapshot.</param>
        /// <param name="planetId">The planet where the buildings were observed.</param>
        /// <param name="previousSnapshot">The observation being replaced.</param>
        /// <param name="includeEspionageIntelligence">Whether hidden intelligence should be included.</param>
        /// <param name="observedAtTick">The tick when the state was observed.</param>
        /// <param name="replacedBuildingIds">Optional batch scratch set for clearing prior building observations.</param>
        private void AddBuildingCopiesToSnapshot(
            IEnumerable<Building> source,
            List<Building> destination,
            Faction faction,
            string planetId,
            PlanetSnapshot previousSnapshot,
            bool includeEspionageIntelligence,
            int observedAtTick,
            HashSet<string> replacedBuildingIds
        )
        {
            replacedBuildingIds?.Clear();
            foreach (Building building in source)
            {
                if (building.OwnerInstanceID == faction.InstanceID)
                {
                    string id = building.InstanceID;
                    if (
                        previousSnapshot != null
                        && !string.IsNullOrEmpty(id)
                        && faction.Fog.EntityLastSeenAt.TryGetValue(id, out string formerPlanetId)
                        && formerPlanetId == planetId
                    )
                    {
                        (replacedBuildingIds ??= new HashSet<string>(StringComparer.Ordinal)).Add(
                            id
                        );
                        faction.Fog.EntityLastSeenAt.Remove(id);
                    }
                    else
                    {
                        RemoveEntityFromSnapshotState(faction, id);
                    }
                    if (building.ManufacturingStatus == ManufacturingStatus.Complete)
                        destination.Add(CopyEntityForObservation(building, observedAtTick));
                    continue;
                }

                if (!building.IsEnabled)
                    continue;
                if (
                    !includeEspionageIntelligence
                    && !IsObservableAtPlanet(building, faction.InstanceID)
                )
                    continue;
                if (!includeEspionageIntelligence && IsManufacturingInProgress(building))
                    continue;

                destination.Add(CopyEntityForObservation(building, observedAtTick));
            }

            if (replacedBuildingIds is { Count: > 0 })
                RemoveEntitiesFromSnapshot(
                    previousSnapshot,
                    entity => replacedBuildingIds.Contains(entity.InstanceID)
                );
        }

        /// <summary>
        /// Adds visible entities to a planet snapshot list.
        /// </summary>
        /// <typeparam name="T">The entity type to copy.</typeparam>
        /// <param name="source">The live entities to copy.</param>
        /// <param name="destination">The snapshot list to populate.</param>
        /// <param name="faction">The faction receiving the snapshot.</param>
        /// <param name="includeEspionageIntelligence">Whether hidden intelligence should be included.</param>
        /// <param name="observedAtTick">The tick when the state was observed.</param>
        private void AddEntityCopiesToSnapshot<T>(
            IEnumerable<T> source,
            List<T> destination,
            Faction faction,
            bool includeEspionageIntelligence,
            int observedAtTick
        )
            where T : class, ISceneNode
        {
            foreach (T entity in source)
            {
                if (entity.GetOwnerInstanceID() == faction.InstanceID)
                {
                    RemoveEntityFromSnapshotState(faction, entity.InstanceID);
                    continue;
                }

                if (
                    !includeEspionageIntelligence
                    && !IsObservableAtPlanet(entity, faction.InstanceID)
                )
                    continue;

                if (
                    !includeEspionageIntelligence
                    && entity is IManufacturable manufacturable
                    && IsManufacturingInProgress(manufacturable)
                )
                    continue;

                destination.Add(CopyEntityForObservation(entity, observedAtTick));
            }
        }

        /// <summary>
        /// Copies the planet's current manufacturing queues into a snapshot.
        /// </summary>
        /// <param name="planet">The planet supplying queue contents.</param>
        /// <param name="snapshot">The snapshot receiving the copied queue contents.</param>
        private static void AddManufacturingQueueToSnapshot(Planet planet, PlanetSnapshot snapshot)
        {
            snapshot.HasManufacturingIntelligence = true;
            foreach (List<IManufacturable> queue in planet.ManufacturingQueue.Values)
            {
                foreach (IManufacturable item in queue)
                    snapshot.ManufacturingQueueItems.Add(
                        CopyEntityForObservation(item, snapshot.TickCaptured)
                    );
            }
        }

        /// <summary>
        /// Replaces manufacturing intelligence when that category is revealed.
        /// </summary>
        /// <param name="planet">The planet supplying current manufacturing queues.</param>
        /// <param name="snapshot">The snapshot receiving manufacturing intelligence.</param>
        /// <param name="categories">The intelligence categories revealed by the observation.</param>
        private static void UpdateManufacturingIntelligence(
            Planet planet,
            PlanetSnapshot snapshot,
            PlanetIntelligenceCategory categories
        )
        {
            if (!categories.HasFlag(PlanetIntelligenceCategory.Manufacturing))
                return;

            snapshot.ManufacturingQueueItems.Clear();
            AddManufacturingQueueToSnapshot(planet, snapshot);
        }

        /// <summary>
        /// Carries previously observed manufacturing state into a snapshot without current access.
        /// </summary>
        /// <param name="previousSnapshot">The snapshot containing prior manufacturing intelligence.</param>
        /// <param name="snapshot">The new snapshot receiving preserved intelligence.</param>
        /// <param name="planet">The currently observed planet.</param>
        private static void PreserveManufacturingIntelligence(
            PlanetSnapshot previousSnapshot,
            PlanetSnapshot snapshot,
            Planet planet
        )
        {
            if (previousSnapshot?.HasManufacturingIntelligence != true)
                return;

            PreserveManufacturingQueue(previousSnapshot, snapshot);
            HashSet<string> observedIds = new();
            HashSet<string> liveEntityIds = planet
                .GetChildren<ISceneNode>(recursive: true)
                .Select(entity => entity.InstanceID)
                .Concat(
                    planet.ManufacturingQueue.Values.SelectMany(queue =>
                        queue.Select(item => item.InstanceID)
                    )
                )
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet();

            MergeManufacturingEntities(
                snapshot.Regiments,
                previousSnapshot.Regiments.Where(item => liveEntityIds.Contains(item.InstanceID)),
                observedIds
            );
            MergeManufacturingEntities(
                snapshot.SpecialForces,
                previousSnapshot.SpecialForces.Where(item =>
                    liveEntityIds.Contains(item.InstanceID)
                ),
                observedIds
            );
            MergeManufacturingEntities(
                snapshot.Buildings,
                previousSnapshot.Buildings.Where(item => liveEntityIds.Contains(item.InstanceID)),
                observedIds
            );
            MergeManufacturingEntities(
                snapshot.Starfighters,
                previousSnapshot.Starfighters.Where(item =>
                    liveEntityIds.Contains(item.InstanceID)
                ),
                observedIds
            );
            MergeManufacturingFleets(snapshot.Fleets, previousSnapshot.Fleets, liveEntityIds);
        }

        /// <summary>
        /// Retains the last observed production records until production itself is observed again.
        /// </summary>
        /// <param name="previousSnapshot">The previous production knowledge.</param>
        /// <param name="snapshot">The replacement snapshot.</param>
        private static void PreserveManufacturingQueue(
            PlanetSnapshot previousSnapshot,
            PlanetSnapshot snapshot
        )
        {
            if (previousSnapshot?.HasManufacturingIntelligence != true)
                return;
            snapshot.HasManufacturingIntelligence = true;
            snapshot.ManufacturingQueueItems.AddRange(
                previousSnapshot.ManufacturingQueueItems.Select(CopyManufacturableForSnapshot)
            );
        }

        /// <summary>
        /// Adds unfinished entities that are absent from the destination snapshot list.
        /// </summary>
        /// <typeparam name="T">The manufacturable scene-node type.</typeparam>
        /// <param name="destination">The snapshot list receiving unfinished entities.</param>
        /// <param name="source">The previously observed entities to inspect.</param>
        internal static void MergeManufacturingEntities<T>(
            List<T> destination,
            IEnumerable<T> source
        )
            where T : class, IManufacturable
        {
            MergeManufacturingEntities(destination, source, new HashSet<string>());
        }

        /// <summary>
        /// Adds unfinished entities using an existing identifier set as temporary workspace.
        /// </summary>
        /// <typeparam name="T">The manufacturable scene-node type.</typeparam>
        /// <param name="destination">The snapshot list receiving unfinished entities.</param>
        /// <param name="source">The previously observed entities to inspect.</param>
        /// <param name="existingIds">Temporary identifier storage cleared before inspecting the destination.</param>
        private static void MergeManufacturingEntities<T>(
            List<T> destination,
            IEnumerable<T> source,
            HashSet<string> existingIds
        )
            where T : class, IManufacturable
        {
            existingIds.Clear();
            foreach (string instanceID in destination.Select(item => item.InstanceID))
                existingIds.Add(instanceID);
            foreach (T item in source.Where(IsManufacturingInProgress))
            {
                if (existingIds.Add(item.InstanceID))
                    destination.Add(CopyEntityForSnapshot(item));
            }
        }

        /// <summary>
        /// Adds unfinished entities that are absent from a detached container snapshot. Entities
        /// the snapshot container cannot accept (for example a building on a view planet already
        /// at energy capacity) are skipped rather than failing view construction.
        /// </summary>
        /// <param name="destination">The destination.</param>
        /// <param name="source">The source.</param>
        /// <typeparam name="T">The manufacturable scene-node type being merged.</typeparam>
        internal static void MergeManufacturingEntities<T>(
            ContainerNode destination,
            IEnumerable<T> source
        )
            where T : class, ISceneNode, IManufacturable
        {
            HashSet<string> existingIds = destination
                .GetChildren(includeDisabled: true)
                .OfType<T>()
                .Select(item => item.InstanceID)
                .ToHashSet();
            foreach (T item in source.Where(IsManufacturingInProgress))
            {
                if (!existingIds.Add(item.InstanceID))
                    continue;

                T copy = CopyEntityForSnapshot(item);
                if (destination.CanAcceptChild(copy))
                    destination.AddChild(copy);
            }
        }

        /// <summary>
        /// Preserves unfinished ships and their cargo within previously observed fleets.
        /// </summary>
        /// <param name="destination">The current snapshot fleets.</param>
        /// <param name="source">The previously observed fleets to merge.</param>
        /// <param name="liveEntityIds">The entities still present at the observed planet.</param>
        private static void MergeManufacturingFleets(
            List<Fleet> destination,
            IEnumerable<Fleet> source,
            HashSet<string> liveEntityIds
        )
        {
            foreach (
                Fleet sourceFleet in source.Where(fleet => liveEntityIds.Contains(fleet.InstanceID))
            )
            {
                Fleet destinationFleet = destination.FirstOrDefault(fleet =>
                    fleet.InstanceID == sourceFleet.InstanceID
                );
                if (destinationFleet == null)
                {
                    Fleet manufacturingFleet = CopyManufacturingFleetForSnapshot(
                        sourceFleet,
                        liveEntityIds
                    );
                    if (manufacturingFleet != null)
                        destination.Add(manufacturingFleet);
                    continue;
                }

                MergeManufacturingShips(destinationFleet, sourceFleet, liveEntityIds);
            }
        }

        /// <summary>
        /// Preserves unfinished ships and cargo from one previously observed fleet.
        /// </summary>
        /// <param name="destination">The current fleet snapshot.</param>
        /// <param name="source">The previously observed fleet.</param>
        /// <param name="liveEntityIds">The entities still present at the observed planet.</param>
        private static void MergeManufacturingShips(
            Fleet destination,
            Fleet source,
            HashSet<string> liveEntityIds
        )
        {
            HashSet<string> existingShipIds = destination
                .GetChildren<CapitalShip>()
                .Select(ship => ship.InstanceID)
                .ToHashSet();

            foreach (CapitalShip sourceShip in source.GetChildren<CapitalShip>())
            {
                CapitalShip destinationShip = destination
                    .GetChildren<CapitalShip>()
                    .FirstOrDefault(ship => ship.InstanceID == sourceShip.InstanceID);
                if (destinationShip != null)
                {
                    MergeManufacturingEntities(
                        destinationShip,
                        sourceShip
                            .GetChildren<Regiment>()
                            .Where(item => liveEntityIds.Contains(item.InstanceID))
                    );
                    MergeManufacturingEntities(
                        destinationShip,
                        sourceShip
                            .GetChildren<SpecialForces>()
                            .Where(item => liveEntityIds.Contains(item.InstanceID))
                    );
                    MergeManufacturingEntities(
                        destinationShip,
                        sourceShip
                            .GetChildren<Starfighter>()
                            .Where(item => liveEntityIds.Contains(item.InstanceID))
                    );
                    continue;
                }

                if (
                    !liveEntityIds.Contains(sourceShip.InstanceID)
                    || !IsManufacturingInProgress(sourceShip)
                    || !existingShipIds.Add(sourceShip.InstanceID)
                )
                    continue;

                CapitalShip shipCopy = CopyEntityForSnapshot(sourceShip);
                RemoveAbsentShipChildren(shipCopy, liveEntityIds);
                shipCopy.SetParent(destination);
                destination.AddChild(shipCopy);
            }
        }

        /// <summary>
        /// Removes previously observed ship occupants that are no longer at the observed planet.
        /// </summary>
        /// <param name="ship">The copied ship whose occupants should be reconciled.</param>
        /// <param name="liveEntityIds">The entities still present at the observed planet.</param>
        private static void RemoveAbsentShipChildren(
            CapitalShip ship,
            HashSet<string> liveEntityIds
        )
        {
            ship.RemoveChildren<Officer>(officer => !liveEntityIds.Contains(officer.InstanceID));
            ship.RemoveChildren<Regiment>(regiment => !liveEntityIds.Contains(regiment.InstanceID));
            ship.RemoveChildren<SpecialForces>(specialForces =>
                !liveEntityIds.Contains(specialForces.InstanceID)
            );
            ship.RemoveChildren<Starfighter>(starfighter =>
                !liveEntityIds.Contains(starfighter.InstanceID)
            );
        }

        /// <summary>
        /// Returns whether an item is still being manufactured.
        /// </summary>
        /// <param name="item">The manufacturable item to inspect.</param>
        /// <returns>True when the item is currently building.</returns>
        private static bool IsManufacturingInProgress(IManufacturable item)
        {
            return item?.GetManufacturingStatus() == ManufacturingStatus.Building;
        }

        /// <summary>
        /// Creates a detached snapshot copy of a manufacturable item.
        /// </summary>
        /// <param name="item">The manufacturable item to copy.</param>
        /// <returns>The detached manufacturable copy.</returns>
        private static IManufacturable CopyManufacturableForSnapshot(IManufacturable item)
        {
            return CopyEntityForSnapshot(item) as IManufacturable;
        }

        /// <summary>
        /// Copies newly observed state and records movement timing during the existing copy traversal.
        /// </summary>
        /// <typeparam name="T">The scene-node type to copy.</typeparam>
        /// <param name="entity">The currently observed entity.</param>
        /// <param name="observedAtTick">The tick when this state was observed.</param>
        /// <returns>The detached observation with independently timed movement state.</returns>
        private static T CopyEntityForObservation<T>(T entity, int observedAtTick)
            where T : class, ISceneNode
        {
            if (entity is LeafNode && entity is not IMovable { Movement: not null })
                return CopyEntityForSnapshot(entity);

            return entity?.CreateCopy(
                    recursive: entity is not LeafNode,
                    includeDisabled: entity is Mission,
                    configureCopy: copy =>
                    {
                        if (copy is IMovable { Movement: { } movement })
                        {
                            movement.MarkObserved(observedAtTick);
                        }
                    }
                ) as T;
        }

        /// <summary>
        /// Copies a newly observed fleet without retaining orders or waypoints.
        /// </summary>
        /// <param name="fleet">The currently observed fleet.</param>
        /// <param name="observedAtTick">The tick when this state was observed.</param>
        /// <returns>The detached fleet observation.</returns>
        private static Fleet CopyFleetForObservation(Fleet fleet, int observedAtTick)
        {
            Fleet copy = CopyEntityForObservation(fleet, observedAtTick);
            if (copy != null)
            {
                copy.Order = null;
                copy.Waypoints.Clear();
            }
            return copy;
        }

        /// <summary>
        /// Copies stored intelligence for display while preserving known and unknown observation times.
        /// </summary>
        /// <typeparam name="T">The stored scene-node type.</typeparam>
        /// <param name="entity">The stored intelligence to display.</param>
        /// <returns>The detached observation view.</returns>
        internal static T CopySnapshotForView<T>(T entity)
            where T : class, ISceneNode
        {
            return entity?.CreateCopy(
                    recursive: entity is not LeafNode,
                    includeDisabled: entity is Mission,
                    configureCopy: copy =>
                    {
                        if (copy is IMovable { Movement: { } movement })
                            movement.MarkObserved();
                        if (copy is Fleet fleet)
                        {
                            fleet.Order = null;
                            fleet.Waypoints.Clear();
                        }
                    }
                ) as T;
        }

        /// <summary>
        /// Copies a visible scene node without retaining mutable runtime or parent state.
        /// </summary>
        /// <typeparam name="T">The scene-node type to copy.</typeparam>
        /// <param name="entity">The scene node to copy.</param>
        /// <returns>The detached snapshot copy.</returns>
        internal static T CopyEntityForSnapshot<T>(T entity)
            where T : class, ISceneNode
        {
            return entity?.CreateCopy(
                    recursive: entity is not LeafNode,
                    includeDisabled: entity is Mission
                ) as T;
        }

        /// <summary>
        /// Copies an officer for storage in fog state.
        /// </summary>
        /// <param name="officer">The officer to copy.</param>
        /// <returns>The copied officer.</returns>
        internal static Officer CopyOfficerForSnapshot(Officer officer)
        {
            return officer?.CreateCopy() as Officer;
        }

        /// <summary>
        /// Copies a fleet and its complete ship hierarchy for storage in fog state.
        /// </summary>
        /// <param name="fleet">The fleet to copy.</param>
        /// <returns>The detached fleet snapshot, or null when no fleet was supplied.</returns>
        internal static Fleet CopyFleetForSnapshot(Fleet fleet)
        {
            if (fleet == null)
                return null;

            Fleet copy = fleet.CreateCopy(recursive: true) as Fleet;
            copy.Order = null;
            copy.Waypoints.Clear();
            return copy;
        }

        /// <summary>
        /// Copies the completed portion of an observed fleet for fog state.
        /// </summary>
        /// <param name="fleet">The observed fleet to copy.</param>
        /// <param name="observerFactionInstanceID">The faction receiving the observation.</param>
        /// <param name="includeManufacturing">Whether unfinished units should be retained.</param>
        /// <param name="includeInTransit">Whether moving fleets and their contents should be retained.</param>
        /// <param name="observedAtTick">The tick when the state was observed.</param>
        /// <returns>The detached fleet copy, or null when no completed ships remain.</returns>
        internal static Fleet CopyObservedFleetForSnapshot(
            Fleet fleet,
            string observerFactionInstanceID,
            bool includeManufacturing = false,
            bool includeInTransit = false,
            int? observedAtTick = null
        )
        {
            if (!includeInTransit && !IsObservableAtPlanet(fleet, observerFactionInstanceID))
                return null;

            Fleet copy = observedAtTick.HasValue
                ? CopyFleetForObservation(fleet, observedAtTick.Value)
                : CopySnapshotForView(fleet);
            if (copy == null)
                return null;

            // Espionage can reveal production orders or movements independently.
            bool IsHidden(IMovable unit)
            {
                if (
                    !includeInTransit
                    && !includeManufacturing
                    && unit.OwnerInstanceID != observerFactionInstanceID
                )
                    return !unit.IsAtAssignedContainer();

                if (!includeInTransit && !IsObservableAtPlanet(unit, observerFactionInstanceID))
                    return true;

                return !includeManufacturing
                    && unit is IManufacturable item
                    && item.ManufacturingStatus != ManufacturingStatus.Complete;
            }

            copy.RemoveChildren<CapitalShip>(IsHidden);
            foreach (CapitalShip ship in copy.GetChildren<CapitalShip>())
                ship.RemoveChildren<IMovable>(IsHidden);

            return copy.GetChildren<CapitalShip>().Count > 0 ? copy : null;
        }

        /// <summary>
        /// Returns whether a faction can observe an entity at its current scene-graph location.
        /// </summary>
        /// <param name="entity">The entity whose presence is being evaluated.</param>
        /// <param name="observerFactionInstanceID">The faction receiving the observation.</param>
        /// <returns>True for owned entities and enemy entities that are not in transit.</returns>
        internal static bool IsObservableAtPlanet(
            ISceneNode entity,
            string observerFactionInstanceID
        )
        {
            return entity != null
                && (
                    entity.GetOwnerInstanceID() == observerFactionInstanceID
                    || entity is not IMovable movable
                    || movable.GetTransitMovement() == null
                );
        }

        /// <summary>
        /// Copies only unfinished ships from a previously observed fleet.
        /// </summary>
        /// <param name="fleet">The previously observed fleet.</param>
        /// <param name="liveEntityIds">The entities still present at the observed planet.</param>
        /// <returns>The detached fleet copy, or null when no unfinished ships remain.</returns>
        private static Fleet CopyManufacturingFleetForSnapshot(
            Fleet fleet,
            HashSet<string> liveEntityIds
        )
        {
            Fleet copy = CopyFleetForSnapshot(fleet);
            if (copy == null)
                return null;

            copy.RemoveChildren<CapitalShip>(ship =>
                !liveEntityIds.Contains(ship.InstanceID) || !IsManufacturingInProgress(ship)
            );
            foreach (CapitalShip ship in copy.GetChildren<CapitalShip>())
                RemoveAbsentShipChildren(ship, liveEntityIds);
            return copy.GetChildren<CapitalShip>().Count > 0 ? copy : null;
        }

        /// <summary>
        /// Reconciles an entity's last known planet across existing snapshots.
        /// </summary>
        /// <param name="faction">The faction that owns the fog state.</param>
        /// <param name="entityId">The observed entity instance ID.</param>
        /// <param name="currentPlanetId">The current planet instance ID.</param>
        private void InvalidateEntityFromOtherSnapshots(
            Faction faction,
            string entityId,
            string currentPlanetId
        )
        {
            if (!faction.Fog.EntityLastSeenAt.TryGetValue(entityId, out string oldPlanetId))
            {
                faction.Fog.EntityLastSeenAt[entityId] = currentPlanetId;
                return;
            }

            if (oldPlanetId != currentPlanetId)
                RemoveEntityFromOldSnapshot(faction, entityId, oldPlanetId);

            faction.Fog.EntityLastSeenAt[entityId] = currentPlanetId;
        }

        /// <summary>
        /// Removes a faction-owned entity from tracked snapshot state.
        /// </summary>
        /// <param name="faction">The faction that owns the fog state.</param>
        /// <param name="entityId">The entity instance ID to remove.</param>
        private void RemoveEntityFromSnapshotState(Faction faction, string entityId)
        {
            if (string.IsNullOrEmpty(entityId))
                return;

            if (faction.Fog.EntityLastSeenAt.TryGetValue(entityId, out string oldPlanetId))
                RemoveEntityFromOldSnapshot(faction, entityId, oldPlanetId);

            faction.Fog.EntityLastSeenAt.Remove(entityId);
        }

        /// <summary>
        /// Removes an entity from the snapshot where it was previously seen.
        /// </summary>
        /// <param name="faction">The faction that owns the fog state.</param>
        /// <param name="entityId">The observed entity instance ID.</param>
        /// <param name="oldPlanetId">The previous planet instance ID.</param>
        private void RemoveEntityFromOldSnapshot(
            Faction faction,
            string entityId,
            string oldPlanetId
        )
        {
            if (
                !faction.Fog.PlanetToSector.TryGetValue(oldPlanetId, out string oldSectorId)
                || !faction.Fog.Snapshots.TryGetValue(
                    oldSectorId,
                    out PlanetSectorSnapshot sectorSnapshot
                )
                || !sectorSnapshot.Planets.TryGetValue(
                    oldPlanetId,
                    out PlanetSnapshot oldPlanetSnapshot
                )
            )
                return;

            RemoveEntityFromSnapshot(oldPlanetSnapshot, entityId);
        }

        /// <summary>
        /// Removes an entity from every retained collection in a planet snapshot.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="entityId">The entity id.</param>
        private static void RemoveEntityFromSnapshot(PlanetSnapshot snapshot, string entityId) =>
            RemoveEntitiesFromSnapshot(snapshot, entity => entity.InstanceID == entityId);

        /// <summary>
        /// Removes matching entities in one pass over a retained snapshot.
        /// </summary>
        /// <param name="snapshot">The snapshot to update.</param>
        /// <param name="matchesEntity">Identifies the entities to remove.</param>
        private static void RemoveEntitiesFromSnapshot(
            PlanetSnapshot snapshot,
            Predicate<ISceneNode> matchesEntity
        )
        {
            snapshot.Officers.RemoveAll(matchesEntity);
            snapshot.Fleets.RemoveAll(matchesEntity);
            snapshot.Regiments.RemoveAll(matchesEntity);
            snapshot.SpecialForces.RemoveAll(matchesEntity);
            snapshot.Buildings.RemoveAll(matchesEntity);
            snapshot.Starfighters.RemoveAll(matchesEntity);
            snapshot.Missions.RemoveAll(matchesEntity);
            foreach (Mission mission in snapshot.Missions)
            foreach (
                ISceneNode participant in mission
                    .GetChildren<ISceneNode>(includeDisabled: true)
                    .Where(item => matchesEntity(item))
                    .ToArray()
            )
                mission.RemoveChild(participant);

            Func<ISceneNode, bool> matches = matchesEntity.Invoke;
            foreach (Fleet fleet in snapshot.Fleets)
                RemoveEntitiesFromFleet(fleet, matches);

            snapshot.Fleets.RemoveAll(f => f.GetChildren<CapitalShip>().Count == 0);
        }

        /// <summary>
        /// Removes an entity from a retained fleet and its nested capital ships.
        /// </summary>
        /// <param name="fleet">The fleet.</param>
        /// <param name="entityId">The entity id.</param>
        private static void RemoveEntityFromFleet(Fleet fleet, string entityId) =>
            RemoveEntitiesFromFleet(fleet, entity => entity.InstanceID == entityId);

        /// <summary>
        /// Removes matching entities from a retained fleet and its nested capital ships.
        /// </summary>
        /// <param name="fleet">The fleet to update.</param>
        /// <param name="matchesEntity">Identifies the entities to remove.</param>
        private static void RemoveEntitiesFromFleet(
            Fleet fleet,
            Func<ISceneNode, bool> matchesEntity
        )
        {
            foreach (CapitalShip ship in fleet.GetChildren<CapitalShip>())
            {
                ship.RemoveChildren<Officer>(matchesEntity);
                ship.RemoveChildren<Regiment>(matchesEntity);
                ship.RemoveChildren<SpecialForces>(matchesEntity);
                ship.RemoveChildren<Starfighter>(matchesEntity);
            }
            fleet.RemoveChildren<CapitalShip>(matchesEntity);
        }

        /// <summary>
        /// Indexes candidate locations only for one synchronous sequence of full planet observations.
        /// </summary>
        private sealed class ObservationBatch
        {
            private readonly HashSet<string> _visitedPlanets = new HashSet<string>(
                System.StringComparer.Ordinal
            );
            private Dictionary<string, List<string>> _candidatesByPlanet;
            private Dictionary<string, string> _indexedLocations;
            private readonly List<string> _absent = new();
            public HashSet<string> ObservedIds { get; } = new(StringComparer.Ordinal);
            public HashSet<string> ReplacedBuildings { get; } = new(StringComparer.Ordinal);

            public List<Officer> Officers { get; } = new();
            public List<Fleet> Fleets { get; } = new();
            public List<Regiment> Regiments { get; } = new();
            public List<SpecialForces> SpecialForces { get; } = new();
            public List<Starfighter> Starfighters { get; } = new();

            /// <summary>
            /// Groups one planet's occupancy in a single pass while preserving observation order within each category.
            /// </summary>
            /// <param name="children">Active children in their existing order.</param>
            public void GroupChildren(IReadOnlyList<ISceneNode> children)
            {
                Officers.Clear();
                Fleets.Clear();
                Regiments.Clear();
                SpecialForces.Clear();
                Starfighters.Clear();
                for (int i = 0; i < children.Count; i++)
                    switch (children[i])
                    {
                        case Officer officer:
                            Officers.Add(officer);
                            break;
                        case Fleet fleet:
                            Fleets.Add(fleet);
                            break;
                        case Regiment regiment:
                            Regiments.Add(regiment);
                            break;
                        case SpecialForces unit:
                            SpecialForces.Add(unit);
                            break;
                        case Starfighter fighter:
                            Starfighters.Add(fighter);
                            break;
                    }
            }

            /// <summary>
            /// Starts an empty observation index that is populated at its first reconciliation.
            /// </summary>
            public ObservationBatch() { }

            /// <summary>
            /// Selects first-visit candidates against their current locations, rescanning revisited planets.
            /// Earlier observations can only remove entries or assign them to their own planet, so
            /// first-visit buckets remain complete. Revisits use the current forward index to include
            /// new entries and preserve its enumeration order after removals and insertions.
            /// </summary>
            /// <param name="locations">The authoritative entity-to-planet index.</param>
            /// <param name="planetId">The planet whose replacement snapshot is being reconciled.</param>
            /// <param name="snapshotEntityIds">The entities represented by the replacement snapshot.</param>
            /// <returns>The absent entries that still belong to the observed planet.</returns>
            public List<string> FindAbsentEntityIDs(
                Dictionary<string, string> locations,
                string planetId,
                HashSet<string> snapshotEntityIds
            )
            {
                if (!ReferenceEquals(_indexedLocations, locations))
                {
                    BuildCandidates(locations);
                    _indexedLocations = locations;
                    _visitedPlanets.Clear();
                }
                if (!_visitedPlanets.Add(planetId))
                    return FogOfWarRecorder.FindAbsentEntityIDs(
                        locations,
                        planetId,
                        snapshotEntityIds
                    );

                _absent.Clear();
                if (!_candidatesByPlanet.TryGetValue(planetId, out List<string> candidates))
                    return _absent;
                foreach (string entityId in candidates)
                {
                    if (
                        locations.TryGetValue(entityId, out string currentPlanetId)
                        && currentPlanetId == planetId
                        && !snapshotEntityIds.Contains(entityId)
                    )
                        _absent.Add(entityId);
                }
                return _absent;
            }

            /// <summary>
            /// Groups current index entries without changing their order or persisted membership.
            /// </summary>
            /// <param name="locations">The forward index at the first reconciliation boundary.</param>
            private void BuildCandidates(Dictionary<string, string> locations)
            {
                _candidatesByPlanet = new Dictionary<string, List<string>>(
                    System.StringComparer.Ordinal
                );
                foreach (KeyValuePair<string, string> location in locations)
                {
                    if (location.Value == null)
                        continue;
                    if (
                        !_candidatesByPlanet.TryGetValue(
                            location.Value,
                            out List<string> candidates
                        )
                    )
                    {
                        candidates = new List<string>();
                        _candidatesByPlanet.Add(location.Value, candidates);
                    }
                    candidates.Add(location.Key);
                }
            }
        }

        /// <summary>
        /// Identifies one planet snapshot containing a remembered entity.
        /// </summary>
        private sealed class SnapshotEntityLocation
        {
            public string PlanetId { get; }

            public PlanetSnapshot Snapshot { get; }

            public int TickCaptured { get; }

            /// <summary>
            /// Creates a remembered entity location.
            /// </summary>
            /// <param name="planetId">The containing planet identifier.</param>
            /// <param name="snapshot">The containing planet snapshot.</param>
            /// <param name="tickCaptured">The tick when the snapshot was captured.</param>
            public SnapshotEntityLocation(
                string planetId,
                PlanetSnapshot snapshot,
                int tickCaptured
            )
            {
                PlanetId = planetId;
                Snapshot = snapshot;
                TickCaptured = tickCaptured;
            }
        }
    }
}
