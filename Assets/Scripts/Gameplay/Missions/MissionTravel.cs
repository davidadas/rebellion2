using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Moves mission participants to and from their assignment.
    /// </summary>
    internal sealed class MissionTravel
    {
        private readonly GameRoot _game;
        private readonly MovementCommands _movementManager;
        private readonly MissionCasualties _casualties;

        /// <summary>
        /// Moves mission participants to and from their assignment.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="movement">The movement commands for this campaign.</param>
        /// <param name="casualties">Applies deaths, captures and unit losses.</param>
        public MissionTravel(GameRoot game, MovementCommands movement, MissionCasualties casualties)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _movementManager = movement ?? throw new ArgumentNullException(nameof(movement));
            _casualties = casualties ?? throw new ArgumentNullException(nameof(casualties));
        }

        /// <summary>
        /// Sends all participants to the mission.
        /// RequestMove immediately reparents each participant to the mission node
        /// and marks them in transit for the physical journey.
        /// </summary>
        /// <param name="mission">The mission to begin.</param>
        internal void BeginMissionTravel(Mission mission)
        {
            _movementManager.SendToMission(
                mission
                    .GetAllParticipants()
                    .Where(participant => participant.GetParent() != mission)
                    .ToList(),
                mission
            );
        }

        /// <summary>
        /// Moves remaining participants and any additional passengers after the mission.
        /// </summary>
        /// <param name="mission">The mission to tear down and clean up.</param>
        /// <param name="completedResult">The completed mission result, or null for pre-execution teardown.</param>
        /// <param name="results">The result batch receiving teardown outcomes.</param>
        /// <returns>The participants released by this mission.</returns>
        internal List<IMissionParticipant> ReturnParticipants(
            Mission mission,
            MissionCompletedResult completedResult,
            List<GameResult> results
        )
        {
            int resultStart = results.Count;
            Planet missionPlanet = mission.GetParent() as Planet;
            List<IMissionParticipant> freeParticipants = GetFreeMissionParticipants(mission)
                .Distinct()
                .ToList();
            List<IMovable> additionalPassengers = GetAdditionalReturnPassengers(
                    mission,
                    completedResult
                )
                .Except(freeParticipants.Cast<IMovable>())
                .Distinct()
                .ToList();
            List<IMissionParticipant> localParticipants = freeParticipants
                .Where(participant =>
                    (
                        mission.SuccessfulParticipantsRemainAtLocation
                        && completedResult?.Outcome == MissionOutcome.Success
                    ) || CanRemainAtMissionLocation(participant, missionPlanet)
                )
                .ToList();
            List<IMovable> localPassengers = new List<IMovable>();
            if (additionalPassengers.Count > 0)
            {
                List<IMovable> localGroup = freeParticipants
                    .Cast<IMovable>()
                    .Concat(additionalPassengers)
                    .ToList();
                bool canRemainTogether =
                    localParticipants.Count == freeParticipants.Count
                    && localGroup.All(unit => CanRemainAtMissionLocation(unit, missionPlanet))
                    && MovementRules.HasRequiredCapturedOfficerEscorts(localGroup, out _);
                if (canRemainTogether)
                    localPassengers.AddRange(additionalPassengers);
                else
                    localParticipants.Clear();
            }
            List<IMissionParticipant> returnParticipants = freeParticipants
                .Except(localParticipants)
                .ToList();
            List<IMovable> returnPassengers = additionalPassengers.Except(localPassengers).ToList();

            MoveNonReturningParticipantsToPlanet(mission, missionPlanet, results);
            List<IMovable> strandedUnits = _movementManager.CompleteMissionAtLocation(
                localParticipants.Cast<IMovable>().Concat(localPassengers).ToList(),
                missionPlanet,
                results
            );
            List<IMovable> failedReturns = _movementManager.ReturnFromMission(
                returnParticipants,
                returnPassengers,
                out Planet returnLocation,
                results,
                mission.SuccessfulParticipantInstanceID
            );
            strandedUnits.AddRange(failedReturns);
            if (completedResult != null)
            {
                completedResult.ReturnDestination =
                    localParticipants.Count > 0 ? missionPlanet : returnLocation;
            }
            ResolveStrandedMissionUnits(strandedUnits, missionPlanet, results);

            foreach (GameResult result in results.Skip(resultStart))
                mission.SetResultMissionID(result);

            return freeParticipants;
        }

        /// <summary>
        /// Returns whether a stationary participant may remain at its friendly mission planet.
        /// </summary>
        /// <param name="participant">The participant whose destination is being resolved.</param>
        /// <param name="missionPlanet">The planet where the mission ended.</param>
        /// <returns>True when the participant has arrived and the intact friendly planet can accept it.</returns>
        internal static bool CanRemainAtMissionLocation(IMovable participant, Planet missionPlanet)
        {
            if (
                participant == null
                || missionPlanet?.IsDestroyed != false
                || participant.GetTransitMovement() != null
                || participant.GetParentOfType<Planet>() != missionPlanet
            )
                return false;

            string ownerInstanceID = MovementRules.GetMovementControlOwner(participant);
            return !string.IsNullOrEmpty(ownerInstanceID)
                && missionPlanet.GetOwnerInstanceID() == ownerInstanceID
                && (missionPlanet.IsColonized || participant is Officer { IsCaptured: false })
                && missionPlanet.CanAcceptChild(participant);
        }

        /// <summary>
        /// Removes an escaped decoy from the active mission and starts its independent return.
        /// </summary>
        /// <param name="decoy">The decoy that escaped its confrontation.</param>
        /// <param name="planet">The planet where the confrontation occurred.</param>
        /// <param name="results">The result collection receiving stranded-unit consequences.</param>
        internal void ReturnEscapedDecoy(
            IMissionParticipant decoy,
            Planet planet,
            List<GameResult> results
        )
        {
            List<IMovable> stranded = _movementManager.ReturnFromMission(
                new[] { decoy },
                Array.Empty<IMovable>(),
                out _,
                results
            );
            ResolveStrandedMissionUnits(stranded, planet, results);
        }

        /// <summary>
        /// Resolves units that have no friendly destination when a mission ends.
        /// </summary>
        /// <param name="units">The units that could not return.</param>
        /// <param name="missionPlanet">The planet where the mission ended.</param>
        /// <param name="results">The result batch receiving capture or destruction outcomes.</param>
        internal void ResolveStrandedMissionUnits(
            IEnumerable<IMovable> units,
            Planet missionPlanet,
            List<GameResult> results
        )
        {
            foreach (IMovable unit in units)
            {
                unit.Movement = null;
                if (unit is Officer officer)
                {
                    if (!officer.IsCaptured)
                        _casualties.CaptureOfficer(
                            officer,
                            missionPlanet?.GetOwnerInstanceID(),
                            missionPlanet,
                            results
                        );

                    if (missionPlanet != null)
                        _movementManager.RequestMove(officer, missionPlanet);
                }
                else if (unit is SpecialForces specialForces)
                {
                    _casualties.DestroySpecialForces(specialForces, missionPlanet, results);
                }
            }
        }

        /// <summary>
        /// Moves retained participants that cannot return from the mission to its planet.
        /// </summary>
        /// <param name="mission">The mission being torn down.</param>
        /// <param name="missionPlanet">The planet that hosts the mission.</param>
        /// <param name="results">The mission results receiving placement changes.</param>
        private void MoveNonReturningParticipantsToPlanet(
            Mission mission,
            Planet missionPlanet,
            List<GameResult> results
        )
        {
            if (missionPlanet == null)
                return;

            List<IMissionParticipant> participants = mission
                .GetAllParticipants(includeDisabled: true)
                .Where(participant => !IsFreeParticipant(participant))
                .Where(participant =>
                    participant.GetParent() == mission && missionPlanet.CanAcceptChild(participant)
                )
                .ToList();

            _movementManager.CompleteMissionAtLocation(participants, missionPlanet, results);
        }

        /// <summary>
        /// Returns mission participants that need a post-mission location.
        /// </summary>
        /// <param name="mission">The mission being torn down.</param>
        /// <returns>The movable participants that are neither killed nor captured.</returns>
        private IEnumerable<IMissionParticipant> GetFreeMissionParticipants(Mission mission)
        {
            return mission.GetAllParticipants().Where(IsFreeParticipant).Distinct();
        }

        /// <summary>
        /// Returns extra units that must travel with a successful mission's participants.
        /// </summary>
        /// <param name="mission">The mission being torn down.</param>
        /// <param name="completedResult">The completed mission result, or null before execution.</param>
        /// <returns>The additional movable units that should return with the mission.</returns>
        private IEnumerable<IMovable> GetAdditionalReturnPassengers(
            Mission mission,
            MissionCompletedResult completedResult
        )
        {
            if (completedResult?.Outcome != MissionOutcome.Success)
                yield break;

            foreach (IMovable passenger in mission.GetSuccessfulReturnPassengers(_game))
                yield return passenger;
        }

        /// <summary>
        /// Returns whether a movable participant can be relocated after mission teardown.
        /// </summary>
        /// <param name="participant">The participant to inspect.</param>
        /// <returns>True when the participant is not a killed or captured officer.</returns>
        internal static bool IsFreeParticipant(IMovable participant)
        {
            return participant is not Officer officer || (!officer.IsKilled && !officer.IsCaptured);
        }
    }
}
