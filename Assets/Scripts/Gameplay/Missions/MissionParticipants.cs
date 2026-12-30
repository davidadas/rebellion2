using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Reconciles mission rosters after injury, removal, capture or scripted withdrawal.
    /// </summary>
    internal sealed class MissionParticipants
    {
        private readonly GameRoot _game;
        private readonly MovementCommands _movementManager;
        private readonly MissionCommands _commands;
        private readonly MissionTravel _travel;

        /// <summary>
        /// Reconciles mission rosters after injury, removal, capture or scripted withdrawal.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="movement">The movement commands for this campaign.</param>
        /// <param name="commands">Mission lifecycle operations.</param>
        /// <param name="travel">Moves mission participants and returning passengers.</param>
        public MissionParticipants(
            GameRoot game,
            MovementCommands movement,
            MissionCommands commands,
            MissionTravel travel
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _movementManager = movement ?? throw new ArgumentNullException(nameof(movement));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _travel = travel ?? throw new ArgumentNullException(nameof(travel));
        }

        /// <summary>
        /// Removes captured or killed officers from an attached mission and reevaluates the remaining team.
        /// </summary>
        /// <param name="mission">The mission that contained the officers when they became unavailable.</param>
        /// <param name="officers">The captured or killed officers to remove from the mission.</param>
        /// <param name="results">The batch receiving relocation or interruption results.</param>
        internal void RemoveUnavailableParticipants(
            Mission mission,
            IReadOnlyCollection<Officer> officers,
            List<GameResult> results
        )
        {
            if (mission?.GetParent() is not Planet missionPlanet || officers == null)
                return;
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            List<IMissionParticipant> attachedOfficers = officers
                .Where(officer =>
                    officer != null
                    && (officer.IsKilled || officer.IsCaptured)
                    && officer.GetParent() == mission
                )
                .Distinct()
                .Cast<IMissionParticipant>()
                .ToList();
            _movementManager.CompleteMissionAtLocation(attachedOfficers, missionPlanet, results);
            ReevaluateRemainingParticipants(mission, attachedOfficers, results);
        }

        /// <summary>
        /// Deactivates and withdraws participants from their assigned missions.
        /// </summary>
        /// <param name="participants">The participants to withdraw from their attached missions.</param>
        /// <returns>The relocation and mission interruption results.</returns>
        internal List<GameResult> DeactivateAssignedParticipants(
            IReadOnlyList<IMissionParticipant> participants
        )
        {
            List<(
                Mission Mission,
                IMissionParticipant Participant,
                ContainerNode Destination
            )> withdrawals = new();
            foreach (IMissionParticipant participant in participants)
            {
                Mission mission = (Mission)participant.GetParent();
                if (
                    mission.GetParent() is not Planet { IsDestroyed: false } planet
                    || participant.GetTransitMovement() != null
                )
                    throw new InvalidOperationException(
                        $"Participant '{participant.InstanceID}' must be at an intact mission location before deactivation."
                    );
                ContainerNode destination = _movementManager.ResolveScriptedWithdrawalDestination(
                    participant,
                    planet
                );
                if (destination == null)
                    throw new InvalidOperationException(
                        $"No valid withdrawal destination for mission participant '{participant.InstanceID}'."
                    );
                withdrawals.Add((mission, participant, destination));
            }

            List<GameResult> results = new();
            foreach (var withdrawal in withdrawals)
            {
                _game.SetNodeEnabled(withdrawal.Participant, false);
                _movementManager.CompleteMissionAtLocation(
                    new[] { withdrawal.Participant },
                    withdrawal.Destination,
                    results
                );
            }
            foreach (
                var missionWithdrawals in withdrawals.GroupBy(withdrawal => withdrawal.Mission)
            )
            {
                Mission mission = missionWithdrawals.Key;
                List<IMissionParticipant> departed = missionWithdrawals
                    .Select(withdrawal => withdrawal.Participant)
                    .ToList();
                _commands.RecordOfficersReleased(mission, departed, results);
                ReevaluateRemainingParticipants(mission, departed, results);
            }
            return results;
        }

        /// <summary>
        /// Reconciles the mission after an event orders its participants to another location.
        /// </summary>
        /// <param name="mission">The mission that lost participants.</param>
        /// <param name="participants">The departed participants.</param>
        /// <param name="results">The collection receiving mission consequences.</param>
        internal void ReconcileMissionDeparture(
            Mission mission,
            IReadOnlyList<IMissionParticipant> participants,
            List<GameResult> results
        )
        {
            _commands.RecordOfficersReleased(mission, participants, results);
            ReevaluateRemainingParticipants(mission, participants, results);
        }

        /// <summary>
        /// Reevaluates the mission with its remaining roster after participants leave.
        /// </summary>
        /// <param name="mission">The mission losing participants.</param>
        /// <param name="participants">The participants leaving the mission.</param>
        /// <param name="results">The batch receiving relocation and interruption results.</param>
        private void ReevaluateRemainingParticipants(
            Mission mission,
            IReadOnlyList<IMissionParticipant> participants,
            List<GameResult> results
        )
        {
            mission.AcceptCurrentParticipantRoster();
            if (mission.GetAbortReason(_game).HasValue)
                _commands.InterruptMission(mission, results, participants);
        }

        /// <summary>
        /// Removes newly captured officers and interrupts only missions whose remaining team is invalid.
        /// </summary>
        /// <param name="officers">The newly captured officers.</param>
        /// <returns>The participant relocation and mission interruption results.</returns>
        internal List<GameResult> ReconcileMissionsForCapturedOfficers(
            IReadOnlyList<Officer> officers
        )
        {
            List<GameResult> results = new List<GameResult>();
            List<IGrouping<Mission, Officer>> missions = (officers ?? Array.Empty<Officer>())
                .Where(officer => officer?.IsCaptured == true && officer.GetParent() is Mission)
                .GroupBy(officer => (Mission)officer.GetParent())
                .Where(group => group.Key.GetParent() != null)
                .ToList();

            foreach (IGrouping<Mission, Officer> mission in missions)
                RemoveUnavailableParticipants(mission.Key, mission.ToList(), results);

            return results;
        }

        /// <summary>
        /// Reconciles a mission after its directly contained special-forces participants have
        /// been removed from the scene and interrupts it when the remaining primary team is invalid.
        /// </summary>
        /// <param name="mission">The mission that directly contained the units before deletion.</param>
        /// <param name="destroyedParticipants">The destroyed units attributed to the mission.</param>
        /// <param name="results">The batch receiving interruption and teardown results.</param>
        internal void ReconcileDestroyedSpecialForces(
            Mission mission,
            IReadOnlyCollection<SpecialForces> destroyedParticipants,
            List<GameResult> results
        )
        {
            if (mission == null)
                throw new ArgumentNullException(nameof(mission));
            if (destroyedParticipants == null)
                throw new ArgumentNullException(nameof(destroyedParticipants));
            if (results == null)
                throw new ArgumentNullException(nameof(results));
            if (destroyedParticipants.Count == 0 || mission.GetParent() == null)
                return;

            List<IMissionParticipant> removed = destroyedParticipants
                .Where(participant => ReferenceEquals(participant.GetLastParent(), mission))
                .Distinct()
                .Cast<IMissionParticipant>()
                .ToList();
            if (removed.Count == 0)
                return;

            ReevaluateRemainingParticipants(mission, removed, results);
        }

        /// <summary>
        /// Withdraws injured officers from their recorded mission while preserving a valid remaining team.
        /// Officers on friendly ground remain there; others follow the shared mission return policy.
        /// </summary>
        /// <param name="mission">The mission that contained the officers when they were injured.</param>
        /// <param name="officers">The officers whose injury requires withdrawal.</param>
        /// <param name="results">The batch receiving withdrawal and interruption consequences.</param>
        internal void WithdrawInjuredParticipants(
            Mission mission,
            IReadOnlyCollection<Officer> officers,
            List<GameResult> results
        )
        {
            if (mission?.GetParent() is not Planet missionPlanet || officers == null)
                return;
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            List<IMissionParticipant> attachedOfficers = officers
                .Where(officer =>
                    officer != null
                    && MissionTravel.IsFreeParticipant(officer)
                    && officer.GetParent() == mission
                )
                .Distinct()
                .Cast<IMissionParticipant>()
                .ToList();
            List<IMissionParticipant> local = attachedOfficers
                .Where(officer => MissionTravel.CanRemainAtMissionLocation(officer, missionPlanet))
                .ToList();
            List<GameResult> withdrawalResults = new();
            List<IMovable> stranded = _movementManager.CompleteMissionAtLocation(
                local,
                missionPlanet,
                withdrawalResults
            );
            stranded.AddRange(
                _movementManager.ReturnFromMission(
                    attachedOfficers.Except(local).ToList(),
                    Array.Empty<IMovable>(),
                    out _,
                    withdrawalResults
                )
            );
            _travel.ResolveStrandedMissionUnits(stranded, missionPlanet, withdrawalResults);
            _commands.RecordOfficersReleased(mission, attachedOfficers, withdrawalResults);
            MissionCommands.AddMissionResults(mission, withdrawalResults, results);

            ReevaluateRemainingParticipants(mission, attachedOfficers, results);
        }
    }
}
