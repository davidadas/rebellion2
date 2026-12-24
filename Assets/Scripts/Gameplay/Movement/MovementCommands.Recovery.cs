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
        /// Checks whether a surviving officer may take part in ship recovery encounters.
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
            Faction captor = _queries.FindStrandedCaptor(origin, officers[0]);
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
                if (
                    !origin.IsDestroyed
                    && origin.OwnerInstanceID == captor.InstanceID
                    && origin.CanAcceptChild(officer)
                )
                    continue;

                destination ??=
                    MovementQueries.FindRecoveryShip(origin, captor.InstanceID)
                    ?? _queries.FindRemoteOfficerRecovery(
                        captor.InstanceID,
                        origin,
                        planets ?? GetReturnSystems(captor),
                        officer
                    )
                    ?? _game.GetOrCreatePrison(captor);
                if (destination is OffMapLocation)
                {
                    StartOffMapMove(new[] { officer }, origin, destination, null, results);
                    continue;
                }
                MoveNode(officer, destination, results);
                if (MovementQueries.RequireDestinationPlanet(destination) != origin)
                    StartTransit(officer, origin, destination, results);
            }
        }

        /// <summary>
        /// Finds systems that can receive returning personnel using the faction's registered units.
        /// </summary>
        /// <param name="faction">The faction receiving the officer.</param>
        /// <returns>Owned worlds and systems hosting friendly fleets.</returns>
        private static IEnumerable<Planet> GetReturnSystems(Faction faction) =>
            faction
                .GetOwnedUnitsByType<Planet>()
                .Concat(
                    faction
                        .GetOwnedUnitsByType<Fleet>()
                        .Select(fleet => fleet.GetParentOfType<Planet>())
                )
                .Where(planet => planet != null)
                .Distinct();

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

            Faction owner = _game.GetFactionByOwnerInstanceID(officer.OwnerInstanceID);
            ContainerNode destination = _queries.FindRemoteOfficerRecovery(
                owner.InstanceID,
                null,
                GetReturnSystems(owner)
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
            IReadOnlyList<Officer> party,
            Officer leader,
            Planet planet,
            PersonnelMovementEncounterLocation location,
            ICollection<GameResult> results,
            bool alreadyDetected = false
        )
        {
            var opponents = GetRecoveryOpponents(party, planet, location);
            foreach (var pair in opponents.Where(pair => pair.Participant != leader))
                ResolveRecoveryDuel(pair.Participant, pair.Defender, results);

            if (!CanFaceRecoveryEncounter(leader))
                return RecoveryContact.Resolved;
            Officer opponent = opponents
                .FirstOrDefault(pair => pair.Participant == leader)
                .Defender;
            if (opponent != null)
            {
                ResolveRecoveryDuel(leader, opponent, results);
                return RecoveryContact.Resolved;
            }

            // A duel can remove the officer commanding a detector.
            var encounter = _queries.GetPersonnelEncounterOdds(party, planet, location, leader);
            if (encounter.Detectors.Count == 0)
                return RecoveryContact.None;
            if (alreadyDetected)
            {
                ResolveRecoveryContact(leader, encounter.Detectors, planet, results);
                return RecoveryContact.Resolved;
            }

            var decoys = party
                .Where(officer =>
                    officer != leader
                    && CanFaceRecoveryEncounter(officer)
                    && !opponents.Any(pair => pair.Participant == officer)
                )
                .ToList();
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

                ResolveDetectedPersonnel(decoy, detector, planet, results);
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
                results
            );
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
        private void ResolveRecoveryDuel(
            Officer traveler,
            Officer defender,
            ICollection<GameResult> results
        )
        {
            MovementState arrival = traveler.Movement;
            ISceneNode destination = traveler.GetParent();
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
                    results.Add(result);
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
