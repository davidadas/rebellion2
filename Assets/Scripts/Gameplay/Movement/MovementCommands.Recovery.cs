using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    public partial class MovementCommands
    {
        /// <summary>
        /// Checks whether an officer may take part in evacuation or ship recovery encounters.
        /// </summary>
        /// <param name="officer">The officer being relocated.</param>
        /// <returns>True for active, free officers still in service.</returns>
        private static bool CanFaceRecoveryEncounter(Officer officer) =>
            officer.IsActive() && !officer.IsRetired && !officer.IsKilled && !officer.IsCaptured;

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
        )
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

            if (reason is UnitDestructionReason.Combat or UnitDestructionReason.Sabotage)
                ApplyRecoveryInjury(officer, origin, results);
        }

        /// <summary>
        /// Rolls separately for injury from ship destruction and from capture without an escape route.
        /// </summary>
        /// <param name="officer">The officer aboard the lost ship.</param>
        /// <param name="origin">The system where the ship was lost.</param>
        /// <param name="results">The collection receiving injuries and deaths.</param>
        private void ApplyRecoveryInjury(
            Officer officer,
            Planet origin,
            ICollection<GameResult> results
        )
        {
            if (Mission.ApplyEvasionInjury(officer, null, origin, _game, _movementRandom, results))
                _personnelCommands.KillOfficer(officer);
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
            Faction captor = _queries.FindStrandedCaptor(origin.OwnerInstanceID, officers[0]);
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

                if (CanFaceRecoveryEncounter(officer))
                    CaptureStrandedOfficer(officer, origin, captor, results, applyInjury);
                if (!officer.IsCaptured || officer.CaptorInstanceID != captor.InstanceID)
                    continue;
                destination ??= FindCustodyDestination(officer, captor, origin, planets);
                TransferStrandedPrisoner(officer, origin, destination, results);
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
                StartOffMapMove(new[] { officer }, origin, destination, null, results);
                return;
            }
            MoveNode(officer, destination, results);
            if (MovementQueries.RequireDestinationPlanet(destination) != origin)
                StartTransit(officer, origin, destination, results);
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
            occupants ??= planet.GetAssignedUnits<IMissionParticipant>();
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
                    unit => _queries.FindPersonnelReturn(unit, planet, systems, fleet)
                );
                foreach (Officer officer in party.OfType<Officer>())
                {
                    ContainerNode destination = routes[officer];
                    if (
                        officer.IsCaptured
                        && (
                            destination == null
                            || !MovementQueries.HasEscortForCapturedOfficer(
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
                        destination = _queries.FindPersonnelReturn(officer, planet, systems, fleet);
                    }
                    if (
                        officer.GetParent() is CapitalShip removedShip
                        && (
                            destination is not CapitalShip
                            || destination.GetParentOfType<Fleet>() != fleet
                        )
                    )
                        ResignRelocatedOfficer(officer, removedShip.GetLastParent(), results);

                    routes[officer] =
                        destination ?? ResolveStrandedTraveler(officer, planet, systems, results);
                }

                foreach (SpecialForces escort in party.OfType<SpecialForces>())
                    if (routes[escort] == null)
                        DestroySpecialForces(escort, planet, results);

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
            Faction captor = _queries.FindStrandedCaptor(planet.OwnerInstanceID, officer);
            if (captor == null)
                return null;

            if (officer.GetParent() is CapitalShip)
                _game.RestoreShipSurvivor(officer, planet);

            MovementState journey = officer.Movement;
            officer.Movement = null;
            try
            {
                CaptureStrandedOfficer(officer, planet, captor, results);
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
                RetargetMovementGroup(
                    party,
                    planet,
                    MovementQueries.RequireDestinationPlanet(destination),
                    0
                );

            foreach (IMovable unit in party)
            {
                MovementState journey = unit.Movement;
                if (destination is OffMapLocation)
                {
                    Planet endpoint = _queries.GetTransitLegDestination(journey, planet);
                    journey.Redirect(
                        new MovementLeg(_offMapTransitTicks, endpoint.GetPosition(), null),
                        endpoint.InstanceID,
                        journey.PreviousLocationInstanceID
                    );
                }

                // A removed ship's children have also been removed from the game registry.
                if (unit.GetParent() is CapitalShip)
                    RestoreOccupant(unit, destination);
                else
                    MoveNode(unit, destination, results);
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

            return MovementQueries.FindRecoveryShip(origin, captor.InstanceID)
                ?? _queries.FindRemoteOfficerRecovery(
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

            ContainerNode destination = _queries.FindRemoteOfficerRecovery(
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
            StartOffMapMove(new[] { officer }, prison, destination, sourceEventInstanceID, results);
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

            Officer leader = SelectRecoveryLeader(party);
            // Survivors boarding locally are still on the planet during the orbital pass.
            var contact = travels
                ? ResolveRecoveryEncounter(
                    party,
                    leader,
                    origin,
                    PersonnelMovementEncounterLocation.Orbit,
                    results
                )
                : RecoveryContact.None;
            party.RemoveAll(officer =>
                !CanFaceRecoveryEncounter(officer) || officer.GetParent() != origin
            );
            if (party.Count == 0)
                return;

            if (contact != RecoveryContact.Resolved && party.Contains(leader))
            {
                ResolveRecoveryEncounter(
                    party,
                    leader,
                    origin,
                    !string.IsNullOrEmpty(origin.OwnerInstanceID)
                    && origin.OwnerInstanceID != leader.OwnerInstanceID
                        ? PersonnelMovementEncounterLocation.SurfaceAndOrbit
                        : PersonnelMovementEncounterLocation.Orbit,
                    results,
                    contact == RecoveryContact.Detected
                );
                party.RemoveAll(officer =>
                    !CanFaceRecoveryEncounter(officer) || officer.GetParent() != origin
                );
                if (party.Count == 0)
                    return;
            }

            if (!party.Contains(leader))
                leader = SelectRecoveryLeader(party);
            string groupID = travels ? _game.GenerateRuntimeIdentifier() : null;
            int transitTicks = travels
                ? CalculateGroupTransitTicks(
                    party,
                    Enumerable.Repeat(destination, party.Count).ToArray()
                )
                : 0;
            foreach (Officer officer in party)
            {
                _game.MoveNode(officer, destination);
                if (travels)
                    StartTransit(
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

        /// <summary>
        /// Restores the party's roles at arrival, replacing its leader only if absent.
        /// </summary>
        /// <param name="officers">The officers reaching the same destination together.</param>
        /// <param name="leaderID">The officer selected at departure.</param>
        /// <param name="planet">The receiving system.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        private void ResolveRecoveryArrival(
            IEnumerable<Officer> officers,
            string leaderID,
            Planet planet,
            ICollection<GameResult> results
        )
        {
            List<Officer> party = officers.Where(CanFaceRecoveryEncounter).ToList();
            if (party.Count == 0)
                return;

            Officer leader =
                party.FirstOrDefault(officer => officer.InstanceID == leaderID)
                ?? SelectRecoveryLeader(party);
            ResolveRecoveryEncounter(
                party,
                leader,
                planet,
                PersonnelMovementEncounterLocation.Orbit,
                results
            );
        }

        /// <summary>
        /// Selects the primary officer for a travel party. Other officers serve as decoys.
        /// </summary>
        /// <param name="officers">The remaining free officers.</param>
        /// <returns>The highest-priority officer, breaking ties by leadership and roster order.</returns>
        private static Officer SelectRecoveryLeader(IEnumerable<Officer> officers) =>
            officers
                .OrderByDescending(officer => officer.IsMain)
                .ThenByDescending(officer => officer.GetEffectiveRating(SkillRating.Leadership))
                .ThenBy(officer => officer.RosterOrder)
                .First();

        /// <summary>
        /// Pairs Force users before decoys try to divert detectors from the party leader.
        /// </summary>
        /// <param name="party">The free officers at this checkpoint.</param>
        /// <param name="leader">The officer exposed to ordinary detection.</param>
        /// <param name="planet">The encounter system.</param>
        /// <param name="location">The orbital or surface checkpoint.</param>
        /// <param name="results">The collection receiving duel, injury and capture results.</param>
        /// <param name="alreadyDetected">Whether the first pass exposed the party leader.</param>
        /// <returns>The leader's contact state at the end of the pass.</returns>
        private RecoveryContact ResolveRecoveryEncounter(
            List<Officer> party,
            Officer leader,
            Planet planet,
            PersonnelMovementEncounterLocation location,
            ICollection<GameResult> results,
            bool alreadyDetected = false
        )
        {
            if (ResolveRecoveryDuels(party, leader, planet, location, results))
                return RecoveryContact.Resolved;

            // A duel can remove the officer commanding a detector.
            var encounter = _queries.GetPersonnelEncounterOdds(party, planet, location, leader);
            if (encounter.Detectors.Count == 0)
                return RecoveryContact.None;
            if (alreadyDetected)
            {
                ResolveRecoveryContact(leader, encounter.Detectors, planet, results);
                return RecoveryContact.Resolved;
            }

            var decoys = party.Where(officer => officer != leader).ToList();
            List<PersonnelMovementDetectorOdds> detectors = encounter.Detectors.ToList();
            IEnumerable<PersonnelMovementDetectorOdds> attempts = encounter.Detectors;
            if (location == PersonnelMovementEncounterLocation.SurfaceAndOrbit)
            {
                // A mixed search visits all defenders before revisiting undiverted ships and fighters.
                attempts = attempts.Concat(
                    encounter
                        .Detectors.Where(candidate =>
                            candidate.Detector is CapitalShip or Starfighter
                        )
                        .OrderBy(candidate => candidate.Detector is Starfighter)
                );
            }
            else
                attempts = attempts.OrderBy(candidate => candidate.Detector is Starfighter);

            foreach (var detector in attempts)
            {
                if (decoys.Count == 0)
                    break;
                if (!detectors.Contains(detector))
                    continue;
                Officer decoy = decoys[_movementRandom.NextInt(0, decoys.Count)];
                if (RollMovementPercent(_queries.GetRecoveryDecoyProbability(decoy, detector)))
                {
                    detectors.Remove(detector);
                    continue;
                }

                ResolveDetectedPersonnel(decoy, detector, planet, results, leader);
                if (!CanFaceRecoveryEncounter(decoy))
                    decoys.Remove(decoy);
            }

            if (!detectors.Any(detector => RollMovementPercent(detector.DetectionProbability)))
                return RecoveryContact.None;
            ResolveRecoveryContact(leader, detectors, planet, results);
            return RecoveryContact.Detected;
        }

        /// <summary>
        /// Resolves evasion against one of the available defenders after the leader is exposed.
        /// </summary>
        /// <param name="leader">The surviving officer facing interception.</param>
        /// <param name="detectors">The defenders available during this pass.</param>
        /// <param name="planet">The system where the officer was spotted.</param>
        /// <param name="results">The collection receiving evasion and custody changes.</param>
        private void ResolveRecoveryContact(
            Officer leader,
            IReadOnlyList<PersonnelMovementDetectorOdds> detectors,
            Planet planet,
            ICollection<GameResult> results
        )
        {
            ResolveDetectedPersonnel(
                leader,
                detectors[_movementRandom.NextInt(0, detectors.Count)],
                planet,
                results,
                leader
            );
        }

        /// <summary>
        /// Resolves matched decoys before the leader and keeps only the officers still traveling
        /// together. A surviving decoy remains available to divert ordinary detectors.
        /// </summary>
        /// <param name="party">The officers remaining at this checkpoint.</param>
        /// <param name="leader">The officer exposed to ordinary detection.</param>
        /// <param name="planet">The encounter system.</param>
        /// <param name="location">The orbital or surface checkpoint.</param>
        /// <param name="results">The collection receiving duel consequences.</param>
        /// <returns>True when the leader was matched or left the party.</returns>
        private bool ResolveRecoveryDuels(
            List<Officer> party,
            Officer leader,
            Planet planet,
            PersonnelMovementEncounterLocation location,
            ICollection<GameResult> results
        )
        {
            var opponents = GetRecoveryOpponents(party, planet, location);
            if (opponents.Count == 0)
                return false;

            // A completion action can move or transfer any member before the next duel.
            string owner = leader.OwnerInstanceID;
            MovementState arrival = leader.Movement;
            bool StillTravelingTogether(Officer officer) =>
                CanFaceRecoveryEncounter(officer)
                && officer.OwnerInstanceID == owner
                && (
                    arrival == null
                        ? officer.GetParent() == planet && officer.Movement == null
                        : officer.GetParentOfType<Planet>() == planet
                            && officer.Movement?.IsComplete() == true
                            && officer.Movement.MovementGroupID == arrival.MovementGroupID
                );

            List<(OfficerCaptureStateResult Capture, MovementState Arrival)> captures = new();
            Officer opponent = null;
            foreach (var pair in opponents)
            {
                if (pair.Participant == leader)
                    opponent = pair.Defender;
                else if (
                    StillTravelingTogether(pair.Participant)
                    && CanFaceRecoveryEncounter(pair.Defender)
                )
                    ResolveRecoveryDuel(pair.Participant, pair.Defender, results, captures);
            }
            if (
                opponent != null
                && StillTravelingTogether(leader)
                && CanFaceRecoveryEncounter(opponent)
            )
                ResolveRecoveryDuel(leader, opponent, results, captures);

            // A later duel can sink the patrol while earlier prisoners are still awaiting custody.
            var currentCaptures =
                captures.Count == 0 ? null : CaptiveStateTransition.GetCurrentCaptures(results);
            foreach (var (capture, leg) in captures)
            {
                Officer prisoner = capture.TargetOfficer;
                if (
                    prisoner.IsKilled
                    || prisoner.GetParent() != capture.ParentAtCapture
                    || prisoner.Movement != null
                )
                    continue;
                if (
                    prisoner.IsCaptured
                    && prisoner.CaptorInstanceID == capture.CaptorInstanceID
                    && capture.InterceptingShip is CapitalShip ship
                    && currentCaptures.GetValueOrDefault(prisoner.InstanceID) == capture
                    && results
                        .OfType<GameObjectDestroyedResult>()
                        .FirstOrDefault(loss => loss.DestroyedObject == ship)
                        is { } destroyed
                )
                    ResolveOfficerShipLoss(prisoner, planet, destroyed.Reason, results);
                if (leg != null && CanFaceRecoveryEncounter(prisoner))
                    prisoner.Movement = leg;
            }

            party.RemoveAll(officer => !StillTravelingTogether(officer));
            return opponent != null || !party.Contains(leader);
        }

        /// <summary>
        /// Finds the eligible opponents for this checkpoint and assigns each one at most once.
        /// </summary>
        /// <param name="party">The officers crossing the checkpoint.</param>
        /// <param name="planet">The current system.</param>
        /// <param name="location">The orbital or surface checkpoint.</param>
        /// <returns>Matched travelers and defenders.</returns>
        private IReadOnlyList<(Officer Participant, Officer Defender)> GetRecoveryOpponents(
            IReadOnlyList<Officer> party,
            Planet planet,
            PersonnelMovementEncounterLocation location
        )
        {
            var config = _game.Config.Jedi;
            var travelers = party
                .Where(officer => officer.ForceRank >= config.MissionParticipantEncounterMinimum)
                .ToList();
            if (travelers.Count == 0)
                return Array.Empty<(Officer, Officer)>();
            var defenders = _queries.GetRecoveryForceDefenders(
                party[0].OwnerInstanceID,
                planet,
                location
            );
            return new MissionForceEncounterSelector(config, _movementRandom).SelectPairs(
                travelers,
                defenders
            );
        }

        /// <summary>
        /// Resolves a local duel after travel finishes, retaining the completed leg only for a
        /// survivor who still needs the normal arrival and notification steps.
        /// </summary>
        /// <param name="traveler">The recovering officer.</param>
        /// <param name="defender">The matched opponent.</param>
        /// <param name="results">The collection receiving the confrontation results.</param>
        /// <param name="captures">Interceptions to settle after the final duel.</param>
        private void ResolveRecoveryDuel(
            Officer traveler,
            Officer defender,
            ICollection<GameResult> results,
            ICollection<(OfficerCaptureStateResult, MovementState)> captures
        )
        {
            MovementState arrival = traveler.Movement;
            ISceneNode destination = traveler.GetParent();
            CapitalShip ship = defender.GetParentOfType<CapitalShip>();
            traveler.Movement = null;
            try
            {
                List<GameResult> duel =
                    _duelCommands?.Resolve(traveler, defender)
                    ?? new DuelResolver(_game, _movementRandom, _jediCommands).Resolve(
                        traveler,
                        defender
                    );
                foreach (GameResult result in duel)
                {
                    results.Add(result);
                    if (
                        result is OfficerCaptureStateResult { IsCaptured: true } taken
                        && taken.TargetOfficer == traveler
                        && taken.CapturingUnit == defender
                    )
                    {
                        taken.InterceptingShip = ship;
                        captures.Add((taken, arrival));
                    }
                }
            }
            finally
            {
                if (
                    arrival != null
                    && CanFaceRecoveryEncounter(traveler)
                    && traveler.GetParent() == destination
                )
                    traveler.Movement ??= arrival;
            }
        }

        private enum RecoveryContact
        {
            None,
            Detected,
            Resolved,
        }
    }
}
