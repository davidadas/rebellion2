using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves detection, evasion and capture for personnel crossing a checkpoint.
    /// </summary>
    internal sealed class PersonnelMovementEncounterResolver
    {
        private readonly GameRoot _game;
        private readonly MovementQueries _queries;
        private readonly IRandomNumberProvider _movementRandom;
        private readonly PersonnelCommands _personnelCommands;
        private readonly JediCommands _jediCommands;
        private readonly DuelCommands _duelCommands;

        /// <summary>
        /// Uses the same random stream and officer operations as the rest of movement.
        /// </summary>
        /// <param name="game">The active game.</param>
        /// <param name="queries">The shared movement rules.</param>
        /// <param name="random">The movement random stream.</param>
        /// <param name="personnel">The officer lifecycle operations.</param>
        /// <param name="jedi">The Force progression operations.</param>
        /// <param name="duels">Resolves Force encounters during officer recovery.</param>
        internal PersonnelMovementEncounterResolver(
            GameRoot game,
            MovementQueries queries,
            IRandomNumberProvider random,
            PersonnelCommands personnel,
            JediCommands jedi,
            DuelCommands duels
        )
        {
            _game = game;
            _queries = queries;
            _movementRandom = random;
            _personnelCommands = personnel;
            _jediCommands = jedi;
            _duelCommands = duels;
        }

        /// <summary>
        /// Returns whether a unit is free personnel eligible for a transit encounter.
        /// </summary>
        /// <param name="movable">The unit to inspect.</param>
        /// <returns>True for an active, uncaptured officer or special-forces unit.</returns>
        internal static bool IsFreePersonnel(IMovable movable)
        {
            return movable switch
            {
                Officer officer => !officer.IsKilled && !officer.IsCaptured,
                SpecialForces specialForces => specialForces.IsActive(),
                _ => false,
            };
        }

        /// <summary>
        /// Resolves one arrival encounter for each completed personnel movement group.
        /// </summary>
        /// <param name="arrivals">The units that completed transit this tick.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        internal void ResolveArrivals(
            IReadOnlyList<IMovable> arrivals,
            ICollection<GameResult> results
        )
        {
            // A duel can replace or cancel another traveler's trip during this pass.
            var personnel = arrivals
                .Where(movable =>
                    IsFreePersonnel(movable)
                    && movable.GetParent() is not Mission
                    && movable.Movement?.ResolveEncounterOnArrival == true
                    && movable.Movement.IsComplete()
                )
                .Select(unit => (Unit: unit, Leg: unit.Movement))
                .ToList();
            foreach (
                var group in personnel
                    .Where(member => !string.IsNullOrEmpty(member.Leg.MovementGroupID))
                    .GroupBy(member =>
                        (
                            member.Leg.MovementGroupID,
                            Destination: member.Unit.GetParentOfType<Planet>()
                        )
                    )
            )
            {
                ResolveEncounters(
                    group
                        .Where(member => member.Unit.Movement == member.Leg)
                        .Select(member => member.Unit)
                        .ToList(),
                    group.Key.Destination,
                    results
                );
            }

            foreach (var (movable, leg) in personnel)
            {
                if (!string.IsNullOrEmpty(leg.MovementGroupID) || movable.Movement != leg)
                    continue;
                ResolveEncounters(new[] { movable }, movable.GetParentOfType<Planet>(), results);
            }
        }

        /// <summary>
        /// Resolves hostile detection against personnel crossing one planetary system.
        /// </summary>
        /// <param name="movables">The personnel crossing together.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        internal void ResolveEncounters(
            IReadOnlyList<IMovable> movables,
            Planet planet,
            ICollection<GameResult> results
        )
        {
            if (movables == null || planet == null || results == null)
                return;

            foreach (
                IGrouping<string, IMissionParticipant> group in movables
                    .OfType<IMissionParticipant>()
                    .Where(IsFreePersonnel)
                    .GroupBy(participant => participant.GetOwnerInstanceID())
            )
            {
                if (group.First().Movement?.RecoveryLeaderInstanceID is string leaderID)
                    ResolveRecoveryArrival(group.OfType<Officer>(), leaderID, planet, results);
                else
                    ResolveGroup(group.ToList(), planet, results);
            }
        }

        /// <summary>
        /// Resolves detection and confrontation for one faction's personnel.
        /// </summary>
        /// <param name="participants">The personnel crossing together.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        /// <param name="location">The local area the personnel are crossing.</param>
        internal void ResolveGroup(
            IReadOnlyList<IMissionParticipant> participants,
            Planet planet,
            ICollection<GameResult> results,
            PersonnelMovementEncounterLocation location = PersonnelMovementEncounterLocation.Orbit
        )
        {
            PersonnelMovementEncounterOdds encounter = _queries.GetPersonnelEncounterOdds(
                participants,
                planet,
                location
            );
            bool detected = encounter.Detectors.Any(detector =>
                RollMovementPercent(detector.DetectionProbability)
            );
            if (!detected)
                return;

            foreach (
                IMissionParticipant participant in participants
                    .OrderBy(participant =>
                        participant is Officer { IsMain: true } ? 0
                        : participant is Officer ? 1
                        : 2
                    )
                    .ToList()
            )
            {
                if (!IsFreePersonnel(participant))
                    continue;
                PersonnelMovementDetectorOdds detector = encounter.Detectors[
                    _movementRandom.NextInt(0, encounter.Detectors.Count)
                ];
                ResolveDetectedPersonnel(participant, detector, planet, results);
            }
        }

        /// <summary>
        /// Resolves one detected participant's confrontation.
        /// </summary>
        /// <param name="participant">The detected participant.</param>
        /// <param name="encounter">The hostile detector and calculated probabilities.</param>
        /// <param name="planet">The planetary system where the encounter occurs.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        /// <param name="recoveryLeader">The selected leader of a forced return, if any.</param>
        private void ResolveDetectedPersonnel(
            IMissionParticipant participant,
            PersonnelMovementDetectorOdds encounter,
            Planet planet,
            ICollection<GameResult> results,
            Officer recoveryLeader = null
        )
        {
            // An earlier failed diversion can wound a decoy before the next check.
            bool evaded = RollMovementPercent(
                recoveryLeader != null && participant != recoveryLeader
                    ? _queries.Encounters.GetPersonnelEvasionProbability(
                        participant,
                        encounter.Commander
                    )
                    : encounter.GetEvasionProbability(participant)
            );
            if (participant is SpecialForces specialForces)
            {
                if (!evaded)
                    DestroySpecialForces(specialForces, planet, results);
                return;
            }

            if (participant is not Officer officer)
                return;

            bool killed = Mission.ApplyEvasionInjury(
                officer,
                encounter.Commander ?? encounter.Detector as IGameEntity,
                planet,
                _game,
                _movementRandom,
                results
            );

            if (evaded)
            {
                ForceExperienceResult growth = _jediCommands.ApplyCaptureEvasionGrowth(officer);
                if (growth != null)
                    results.Add(growth);
            }
            if (killed)
            {
                _personnelCommands.MarkOfficerKilled(officer);
                return;
            }
            if (evaded)
            {
                return;
            }

            ISceneNode capturingUnit = encounter.Commander ?? encounter.Detector;
            MovementState interruptedMovement = officer.Movement;
            officer.Movement = null;
            if (
                !officer.TryCapture(
                    capturingUnit.GetOwnerInstanceID(),
                    _game.Config?.Captive?.EscapeAttemptInterval,
                    _game.CurrentTick,
                    _movementRandom
                )
            )
            {
                officer.Movement = interruptedMovement;
                return;
            }

            results.Add(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    CaptorInstanceID = capturingUnit.GetOwnerInstanceID(),
                    ParentAtCapture = officer.GetParent(),
                    CapturingUnit = capturingUnit,
                    InterceptingShip =
                        recoveryLeader == null
                            ? null
                            : capturingUnit as CapitalShip
                                ?? capturingUnit.GetParentOfType<CapitalShip>(),
                    Context = planet,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Removes special forces that failed to evade or have no return route.
        /// </summary>
        /// <param name="specialForces">The unit to remove.</param>
        /// <param name="planet">The planetary system where the unit was destroyed.</param>
        /// <param name="results">The collection receiving the destruction result.</param>
        internal void DestroySpecialForces(
            SpecialForces specialForces,
            Planet planet,
            ICollection<GameResult> results
        )
        {
            string sourceEventInstanceID = specialForces.Movement?.SourceEventInstanceID;
            specialForces.Movement = null;
            _game.DeleteNode(specialForces);
            results.Add(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = specialForces,
                    Context = planet,
                    SourceEventInstanceID = sourceEventInstanceID,
                    Reason = UnitDestructionReason.Detection,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Rolls against a movement encounter percentage.
        /// </summary>
        /// <param name="probability">The percentage chance of success.</param>
        /// <returns>True when the roll succeeds.</returns>
        private bool RollMovementPercent(double probability)
        {
            return probability > 0 && _movementRandom.NextDouble() * 100 < probability;
        }

        /// <summary>
        /// Checks whether a surviving officer may take part in ship recovery encounters.
        /// </summary>
        /// <param name="officer">The officer being relocated.</param>
        /// <returns>True for active, free officers still in service.</returns>
        internal static bool CanFaceRecoveryEncounter(Officer officer) =>
            officer.IsActive() && !officer.IsRetired && !officer.IsKilled && !officer.IsCaptured;

        /// <summary>
        /// Resolves the encounters at a wreck and selects the leader of the surviving party.
        /// </summary>
        /// <param name="party">Officers still able to leave together after each encounter.</param>
        /// <param name="origin">The system where their ship was lost.</param>
        /// <param name="travels">Whether they must travel to another system.</param>
        /// <param name="results">The collection receiving the encounter outcomes.</param>
        /// <returns>The surviving leader, or null if nobody can depart.</returns>
        internal Officer ResolveRecoveryDeparture(
            List<Officer> party,
            Planet origin,
            bool travels,
            ICollection<GameResult> results
        )
        {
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
                return null;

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
                    return null;
            }

            if (!party.Contains(leader))
                leader = SelectRecoveryLeader(party);
            return leader;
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
        internal static Officer SelectRecoveryLeader(IEnumerable<Officer> officers) =>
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
        internal RecoveryContact ResolveRecoveryEncounter(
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
                if (
                    RollMovementPercent(
                        _queries.Encounters.GetRecoveryDecoyProbability(decoy, detector)
                    )
                )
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
            var defenders = _queries.Encounters.GetRecoveryForceDefenders(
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
        internal void ApplyRecoveryInjury(
            Officer officer,
            Planet origin,
            ICollection<GameResult> results
        )
        {
            if (Mission.ApplyEvasionInjury(officer, null, origin, _game, _movementRandom, results))
                _personnelCommands.MarkOfficerKilled(officer);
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

        internal enum RecoveryContact
        {
            None,
            Detected,
            Resolved,
        }
    }
}
