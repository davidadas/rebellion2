using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Returns survivors and diverts travelers after the loss of a ship or destination.
    /// </summary>
    internal sealed class MovementRecovery
    {
        private readonly GameRoot _game;
        private readonly MovementQueries _queries;
        private readonly MovementTransit _transit;
        private readonly MovementEvacuation _evacuation;
        private readonly PersonnelMovementEncounterResolver _encounters;

        /// <summary>
        /// Uses the campaign's movement and encounter services for recovery journeys.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="queries">Finds routes and destinations.</param>
        /// <param name="transit">Starts or redirects an existing journey.</param>
        /// <param name="evacuation">Handles injury and capture when there is no route home.</param>
        /// <param name="encounters">Resolves contact with hostile units.</param>
        internal MovementRecovery(
            GameRoot game,
            MovementQueries queries,
            MovementTransit transit,
            MovementEvacuation evacuation,
            PersonnelMovementEncounterResolver encounters
        )
        {
            _game = game;
            _queries = queries;
            _transit = transit;
            _evacuation = evacuation;
            _encounters = encounters;
        }

        /// <summary>
        /// Releases prisoners before resolving the danger to everyone aboard the lost ship.
        /// </summary>
        /// <param name="officer">The officer aboard the lost ship.</param>
        /// <param name="origin">The system where the ship was lost.</param>
        /// <param name="reason">The cause of the loss.</param>
        /// <param name="results">The collection receiving release, injury and death events.</param>
        internal void ResolveOfficerShipLoss(
            Officer officer,
            Planet origin,
            UnitDestructionReason reason,
            ICollection<GameResult> results
        ) => _encounters.ResolveOfficerShipLoss(officer, origin, reason, results);

        /// <summary>
        /// Routes the officers displaced from one surface after control or combat has settled.
        /// </summary>
        /// <param name="officers">Free officers stationed together at the origin.</param>
        /// <param name="origin">The planet that changed control.</param>
        /// <param name="occupier">The incoming owner, or null for neutral control.</param>
        /// <param name="results">The collection receiving movement, injury, and custody results.</param>
        /// <param name="tick">The control change or battle resolution tick for stranded officers.</param>
        internal void EvacuateOfficers(
            IReadOnlyList<Officer> officers,
            Planet origin,
            Faction occupier,
            ICollection<GameResult> results,
            int tick
        )
        {
            Lazy<List<Planet>> planets = new(_game.GetSceneNodesByType<Planet>);
            foreach (
                IGrouping<string, Officer> group in officers.GroupBy(officer =>
                    officer.OwnerInstanceID
                )
            )
            {
                // Free officers on the same surface have identical routes and no berth limit.
                List<Officer> party = group.ToList();
                Officer leader = PersonnelMovementEncounterResolver.SelectRecoveryLeader(party);
                ContainerNode destination = FindRefuge();
                foreach (Officer officer in party)
                    _transit.ResignRelocatedOfficer(officer, origin, results);

                if (destination != null && occupier != null)
                    ResolveCheckpoint(PersonnelMovementEncounterLocation.Surface);
                if (
                    destination != null
                    && MovementRules.RequireDestinationPlanet(destination) != origin
                )
                    ResolveCheckpoint(PersonnelMovementEncounterLocation.Orbit);
                if (party.Count == 0)
                    continue;

                if (destination == null)
                {
                    Faction captor = _queries.Destinations.FindStrandedCaptor(
                        occupier?.InstanceID,
                        party[0]
                    );
                    if (captor == null)
                        continue;

                    ContainerNode custody = null;
                    foreach (Officer officer in party)
                    {
                        _evacuation.CaptureStrandedOfficer(
                            officer,
                            origin,
                            captor,
                            results,
                            captureTick: tick
                        );
                        if (!officer.IsCaptured || occupier != null)
                            continue;
                        custody ??= FindCustodyDestination(officer, captor, origin, planets.Value);
                        TransferStrandedPrisoner(officer, origin, custody, results);
                    }
                    continue;
                }

                int transitTicks = _transit.CalculateGroupTransitTicks(
                    party,
                    Enumerable.Repeat(destination, party.Count).ToArray()
                );
                string groupID = _game.GenerateRuntimeIdentifier();
                foreach (Officer officer in party)
                {
                    _transit.ExecuteReturnMove(
                        officer,
                        destination,
                        results,
                        groupID,
                        transitTicks
                    );
                    if (officer.Movement != null)
                        officer.Movement.RecoveryLeaderInstanceID = leader.InstanceID;
                }

                ContainerNode FindRefuge() =>
                    MovementDestinations.FindRecoveryShip(origin, group.Key)
                    ?? _queries.Destinations.FindRemoteOfficerRecovery(
                        group.Key,
                        origin,
                        planets.Value,
                        party[0]
                    );

                void ResolveCheckpoint(PersonnelMovementEncounterLocation location)
                {
                    _encounters.ResolveRecoveryEncounter(party, leader, origin, location, results);
                    party.RemoveAll(officer =>
                        !PersonnelMovementEncounterResolver.CanFaceRecoveryEncounter(officer)
                        || officer.OwnerInstanceID != group.Key
                        || officer.GetParent() != origin
                        || officer.Movement != null
                    );
                    if (party.Count == 0)
                    {
                        destination = null;
                        return;
                    }

                    if (!party.Contains(leader))
                        leader = PersonnelMovementEncounterResolver.SelectRecoveryLeader(party);
                    // Duel actions can transfer or destroy the selected refuge.
                    destination =
                        _queries.ResolvePersonnelGroupDestination(party, destination)
                        ?? FindRefuge();
                }
            }
        }

        /// <summary>
        /// Resolves capture at the wreck and moves surviving prisoners into their captor's custody.
        /// </summary>
        /// <param name="officers">Stranded occupants of one faction.</param>
        /// <param name="origin">The system where the ship was removed.</param>
        /// <param name="results">The collection receiving injury, custody and movement results.</param>
        /// <param name="applyInjury">Whether these occupants were aboard at destruction.</param>
        /// <param name="planets">Systems already collected for the survivors' return search.</param>
        internal void SettleStrandedOfficers(
            IReadOnlyList<Officer> officers,
            Planet origin,
            ICollection<GameResult> results,
            bool applyInjury,
            IReadOnlyList<Planet> planets = null
        )
        {
            string ownerID = officers[0].OwnerInstanceID;
            Faction captor = _queries.Destinations.FindStrandedCaptor(
                origin.OwnerInstanceID,
                officers[0]
            );
            ContainerNode destination = null;
            foreach (Officer officer in officers)
            {
                officer.Movement = null;
                _game.RestoreShipSurvivor(officer, origin);
                if (origin.OwnerInstanceID == ownerID)
                {
                    if (officer.IsCaptured)
                        results.Add(
                            CaptiveStateTransition.Release(
                                officer,
                                origin,
                                _game.CurrentTick,
                                officer.CaptorInstanceID
                            )
                        );
                    continue;
                }
                if (captor == null)
                    continue;

                if (PersonnelMovementEncounterResolver.CanFaceRecoveryEncounter(officer))
                    _evacuation.CaptureStrandedOfficer(
                        officer,
                        origin,
                        captor,
                        results,
                        applyInjury
                    );
                if (!officer.IsCaptured || officer.CaptorInstanceID != captor.InstanceID)
                    continue;
                destination ??= FindCustodyDestination(officer, captor, origin, planets);
                TransferStrandedPrisoner(officer, origin, destination, results);
            }
        }

        /// <summary>
        /// Registers a retained child beneath a live destination.
        /// </summary>
        /// <param name="occupant">The retained scene node.</param>
        /// <param name="destination">The receiving container.</param>
        internal void RestoreOccupant(ISceneNode occupant, ContainerNode destination)
        {
            _game.DetachNode(occupant);
            _game.AttachNode(occupant, destination);
        }

        /// <summary>
        /// Reroutes inbound personnel after the loss of their receiving ship or surface.
        /// Passengers already aboard a ship follow the separate wreck recovery path.
        /// </summary>
        /// <param name="planet">The system where the destination was lost.</param>
        /// <param name="results">The collection receiving custody and journey changes.</param>
        /// <param name="occupants">The surviving occupants of a removed ship, or null for a surface.</param>
        /// <param name="fleet">The surviving fleet of the removed ship, if any.</param>
        internal void DivertInboundOfficers(
            Planet planet,
            ICollection<GameResult> results,
            IEnumerable<IMovable> occupants = null,
            Fleet fleet = null
        )
        {
            occupants ??= planet.GetChildren<IMissionParticipant>();
            var parties = occupants
                .OfType<IMissionParticipant>()
                .Where(unit =>
                    unit.Movement != null
                    && unit.IsActive()
                    && unit is not Officer { IsKilled: true } and not Officer { IsRetired: true }
                )
                .GroupBy(unit =>
                    string.IsNullOrEmpty(unit.Movement.MovementGroupID)
                        ? unit.GetInstanceID()
                        : unit.Movement.MovementGroupID
                )
                .Where(party => party.Any(unit => unit is Officer))
                .ToList();
            if (parties.Count == 0)
                return;

            IReadOnlyList<Planet> systems = _game.GetSceneNodesByType<Planet>();
            foreach (var party in parties)
            {
                var routes = party.ToDictionary(
                    unit => unit,
                    unit => _queries.Destinations.FindPersonnelReturn(unit, planet, systems, fleet)
                );
                foreach (Officer officer in party.OfType<Officer>())
                {
                    ContainerNode destination = routes[officer];
                    if (
                        officer.IsCaptured
                        && (
                            destination == null
                            || !MovementRules.HasEscortForCapturedOfficer(
                                officer,
                                party.Where(member => routes[member] == destination)
                            )
                        )
                    )
                    {
                        results.Add(
                            CaptiveStateTransition.Release(
                                officer,
                                planet,
                                _game.CurrentTick,
                                officer.CaptorInstanceID
                            )
                        );
                        destination = _queries.Destinations.FindPersonnelReturn(
                            officer,
                            planet,
                            systems,
                            fleet
                        );
                    }
                    if (
                        officer.GetParent() is CapitalShip removedShip
                        && (
                            destination is not CapitalShip
                            || destination.GetParentOfType<Fleet>() != fleet
                        )
                    )
                        _transit.ResignRelocatedOfficer(
                            officer,
                            removedShip.GetLastParent(),
                            results
                        );

                    routes[officer] =
                        destination ?? ResolveStrandedTraveler(officer, planet, systems, results);
                }

                foreach (SpecialForces escort in party.OfType<SpecialForces>())
                    if (routes[escort] == null)
                        _encounters.DestroySpecialForces(escort, planet, results);

                foreach (
                    var route in routes
                        .Where(entry => entry.Value != null)
                        .GroupBy(entry => entry.Value, entry => entry.Key)
                )
                    DivertOfficerParty(route.ToList(), planet, route.Key, results);
            }
        }

        /// <summary>
        /// Resolves capture when no friendly post remains, preserving the unfinished journey.
        /// </summary>
        /// <param name="officer">The traveler without a return route.</param>
        /// <param name="planet">The system where the destination was lost.</param>
        /// <param name="systems">The active systems in map order.</param>
        /// <param name="results">The collection receiving injuries and custody changes.</param>
        /// <returns>The new custody location, or null if no capture occurred.</returns>
        private ContainerNode ResolveStrandedTraveler(
            Officer officer,
            Planet planet,
            IReadOnlyList<Planet> systems,
            ICollection<GameResult> results
        )
        {
            Faction captor = _queries.Destinations.FindStrandedCaptor(
                planet.OwnerInstanceID,
                officer
            );
            if (captor == null)
                return null;

            if (officer.GetParent() is CapitalShip)
                _game.RestoreShipSurvivor(officer, planet);

            MovementState journey = officer.Movement;
            officer.Movement = null;
            try
            {
                _evacuation.CaptureStrandedOfficer(officer, planet, captor, results);
            }
            finally
            {
                if (!officer.IsKilled)
                    officer.Movement = journey;
            }

            return officer.IsCaptured
                ? FindCustodyDestination(officer, captor, planet, systems)
                : null;
        }

        /// <summary>
        /// Preserves the current leg and schedules a shared onward leg for the diversion.
        /// </summary>
        /// <param name="party">Personnel sharing a journey and a new destination.</param>
        /// <param name="planet">The lost destination.</param>
        /// <param name="destination">The new destination.</param>
        /// <param name="results">The collection receiving the new orders.</param>
        private void DivertOfficerParty(
            IReadOnlyList<IMovable> party,
            Planet planet,
            ContainerNode destination,
            ICollection<GameResult> results
        )
        {
            if (destination is not OffMapLocation)
                _transit.RetargetMovementGroup(
                    party,
                    planet,
                    MovementRules.RequireDestinationPlanet(destination),
                    0
                );

            foreach (IMovable unit in party)
            {
                MovementState journey = unit.Movement;
                if (destination is OffMapLocation)
                {
                    Planet endpoint = _queries.GetTransitLegDestination(journey, planet);
                    journey.Redirect(
                        new MovementLeg(
                            MovementTransit.OffMapTransitTicks,
                            endpoint.GetPosition(),
                            null
                        ),
                        endpoint.InstanceID,
                        journey.PreviousLocationInstanceID
                    );
                }

                // A removed ship's children have also been removed from the game registry.
                if (unit.GetParent() is CapitalShip)
                    RestoreOccupant(unit, destination);
                else
                    _transit.MoveNode(unit, destination, results);
                results.Add(
                    new GameObjectEnrouteResult
                    {
                        GameObject = unit,
                        PreviousPlanet = planet,
                        SourceEventInstanceID = journey.SourceEventInstanceID,
                        Tick = _game.CurrentTick,
                    }
                );
            }
        }

        /// <summary>
        /// Places a stranded prisoner in local custody or starts the trip to a remote holding site.
        /// </summary>
        /// <param name="officer">The captured officer.</param>
        /// <param name="origin">The capture system.</param>
        /// <param name="destination">The receiving location controlled by the captor.</param>
        /// <param name="results">The collection receiving movement results.</param>
        private void TransferStrandedPrisoner(
            Officer officer,
            Planet origin,
            ContainerNode destination,
            ICollection<GameResult> results
        )
        {
            if (destination == origin)
                return;
            if (destination is OffMapLocation)
            {
                _transit.StartOffMapMove(new[] { officer }, origin, destination, null, results);
                return;
            }
            _transit.MoveNode(officer, destination, results);
            if (MovementRules.RequireDestinationPlanet(destination) != origin)
                _transit.StartTransit(officer, origin, destination, results);
        }

        /// <summary>
        /// Finds a ship, world or prison that can hold a stranded prisoner.
        /// </summary>
        /// <param name="officer">The officer in custody.</param>
        /// <param name="captor">The faction holding the officer.</param>
        /// <param name="origin">The system where the route was lost.</param>
        /// <param name="systems">The available systems in map order.</param>
        /// <returns>The receiving location.</returns>
        private ContainerNode FindCustodyDestination(
            Officer officer,
            Faction captor,
            Planet origin,
            IReadOnlyList<Planet> systems
        )
        {
            if (
                !origin.IsDestroyed
                && origin.OwnerInstanceID == captor.InstanceID
                && origin.CanAcceptChild(officer)
            )
                return origin;

            return MovementDestinations.FindRecoveryShip(origin, captor.InstanceID)
                ?? _queries.Destinations.FindRemoteOfficerRecovery(
                    captor.InstanceID,
                    origin,
                    systems ?? _game.GetSceneNodesByType<Planet>(),
                    officer
                )
                ?? _game.GetOrCreatePrison(captor);
        }

        /// <summary>
        /// Starts the return journey for a prisoner who has a friendly destination again.
        /// </summary>
        /// <param name="officer">The officer leaving prison.</param>
        /// <param name="results">The collection receiving the release and departure results.</param>
        /// <param name="sourceEventInstanceID">The event requesting release, if any.</param>
        /// <returns>True when the officer was released and sent home.</returns>
        internal bool TryReturnFromPrison(
            Officer officer,
            ICollection<GameResult> results,
            string sourceEventInstanceID = null
        )
        {
            if (
                officer.GetParent() is not OffMapLocation { IsPrison: true } prison
                || !prison.CanAcceptChild(officer)
                || officer.IsKilled
                || !officer.IsActive()
                || officer.Movement != null
            )
                return false;

            ContainerNode destination = _queries.Destinations.FindRemoteOfficerRecovery(
                officer.OwnerInstanceID,
                null,
                _game.GetSceneNodesByType<Planet>()
            );
            if (destination == null)
                return false;

            results.Add(
                CaptiveStateTransition.Release(
                    officer,
                    prison,
                    _game.CurrentTick,
                    officer.CaptorInstanceID
                )
            );
            _transit.StartOffMapMove(
                new[] { officer },
                prison,
                destination,
                sourceEventInstanceID,
                results
            );
            return true;
        }

        /// <summary>
        /// Resolves the wreck encounter before survivors board another ship or travel together.
        /// </summary>
        /// <param name="party">Embarked officers sharing a faction and route.</param>
        /// <param name="origin">The system where the ship was lost.</param>
        /// <param name="destination">The receiving planet or carrier.</param>
        /// <param name="travels">Whether officers must leave the system independently.</param>
        /// <param name="results">The collection receiving encounters and departures.</param>
        internal void RecoverOfficers(
            List<Officer> party,
            Planet origin,
            ContainerNode destination,
            bool travels,
            ICollection<GameResult> results
        )
        {
            foreach (Officer officer in party)
                _game.RestoreShipSurvivor(officer, origin);

            Officer leader = _encounters.ResolveRecoveryDeparture(party, origin, travels, results);
            if (leader == null)
                return;

            string groupID = travels ? _game.GenerateRuntimeIdentifier() : null;
            int transitTicks = travels
                ? _transit.CalculateGroupTransitTicks(
                    party,
                    Enumerable.Repeat(destination, party.Count).ToArray()
                )
                : 0;
            foreach (Officer officer in party)
            {
                _game.MoveNode(officer, destination);
                if (travels)
                    _transit.StartTransit(
                        officer,
                        origin,
                        destination,
                        results,
                        groupID,
                        leader,
                        transitTicks
                    );
            }
        }
    }
}
