using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Starts, interrupts and completes missions for the active campaign.
    /// </summary>
    public class MissionCommands : IImmediateResultSource
    {
        private const double _percentScale = 100.0;
        private readonly FogOfWarRecorder _intelligence = new();
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;
        private readonly MissionQueries _queries;
        private readonly PersonnelCommands _personnelCommands;
        private readonly UprisingLifecycle _uprisings;
        private readonly MissionEncounterResolver _encounters;
        private readonly MissionTravel _travel;
        private readonly MissionCasualties _casualties;

        /// <summary>
        /// Raised when an immediate mission operation produces results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Starts, interrupts and completes missions for the active campaign.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="provider">The campaign random number provider.</param>
        /// <param name="queries">Mission eligibility and encounter probabilities.</param>
        /// <param name="personnel">Officer state changes.</param>
        /// <param name="uprisings">Handles incite and subdue objectives.</param>
        /// <param name="encounters">Resolves encounters at mission checkpoints.</param>
        /// <param name="travel">Moves mission participants and returning passengers.</param>
        /// <param name="casualties">Applies deaths, captures and unit losses.</param>
        internal MissionCommands(
            GameRoot game,
            IRandomNumberProvider provider,
            MissionQueries queries,
            PersonnelCommands personnel,
            UprisingLifecycle uprisings,
            MissionEncounterResolver encounters,
            MissionTravel travel,
            MissionCasualties casualties
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _personnelCommands = personnel ?? throw new ArgumentNullException(nameof(personnel));
            _uprisings = uprisings ?? throw new ArgumentNullException(nameof(uprisings));
            _encounters = encounters ?? throw new ArgumentNullException(nameof(encounters));
            _travel = travel ?? throw new ArgumentNullException(nameof(travel));
            _casualties = casualties ?? throw new ArgumentNullException(nameof(casualties));
        }

        /// <summary>
        /// Creates, attaches, and starts a mission from the supplied context.
        /// </summary>
        /// <param name="context">The mission context to resolve and start.</param>
        /// <returns>True when the mission was started.</returns>
        public bool TryInitiateMission(MissionContext context)
        {
            if (!_queries.TryBuildMission(context, out Mission mission))
                return false;

            ISceneNode liveLocation = _queries.ResolveSceneNode(context.Location);
            Planet planet = liveLocation is Planet p ? p : liveLocation?.GetParentOfType<Planet>();
            if (planet == null)
                return false;

            _game.AttachNode(mission, planet);
            List<IMissionParticipant> startingParticipants = mission.GetAllParticipants();
            foreach (Officer officer in startingParticipants.OfType<Officer>())
                _personnelCommands.TryToggleOfficerRank(
                    officer.InstanceID,
                    OfficerRank.None,
                    officer.GetOwnerInstanceID()
                );
            List<GameResult> results = new List<GameResult>();
            results.Add(
                new MissionStartedResult
                {
                    Mission = mission,
                    MissionTypeID = mission.ConfigKey,
                    Location = planet,
                    Participants = mission.GetAllParticipants(),
                    SourceEventInstanceID = mission.SourceEventInstanceID,
                    Tick = _game.CurrentTick,
                }
            );

            BeginMission(mission, startingParticipants, results);
            ResultsProduced?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Aborts an active mission and resolves its participants' post-mission location.
        /// </summary>
        /// <param name="missionInstanceID">The instance ID of the mission to abort.</param>
        /// <returns>True when the mission was found and aborted.</returns>
        public bool TryAbortMission(string missionInstanceID)
        {
            return TryAbortMissions(new[] { missionInstanceID });
        }

        /// <summary>
        /// Aborts a complete mission selection after resolving every persistent identity.
        /// </summary>
        /// <param name="missionInstanceIDs">The instance IDs of the missions to abort.</param>
        /// <returns>True when every mission was found and aborted.</returns>
        public bool TryAbortMissions(IReadOnlyList<string> missionInstanceIDs)
        {
            if (missionInstanceIDs == null || missionInstanceIDs.Count == 0)
                return false;

            List<Mission> missions = new List<Mission>();
            HashSet<string> resolvedInstanceIDs = new HashSet<string>(StringComparer.Ordinal);
            foreach (string missionInstanceID in missionInstanceIDs)
            {
                if (string.IsNullOrEmpty(missionInstanceID))
                    return false;
                if (!resolvedInstanceIDs.Add(missionInstanceID))
                    continue;

                Mission mission = _game.GetSceneNodeByInstanceID<Mission>(missionInstanceID);
                if (mission == null)
                    return false;

                missions.Add(mission);
            }

            if (missions.Count == 0)
                return false;

            List<GameResult> results = new List<GameResult>();
            foreach (Mission mission in missions)
                InterruptMission(mission, results);
            ResultsProduced?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Resolves departure encounters and begins participant travel for an attached mission.
        /// </summary>
        /// <param name="mission">The mission being started.</param>
        /// <param name="startingParticipants">The participants assigned before departure.</param>
        /// <param name="results">The result collection receiving departure outcomes.</param>
        private void BeginMission(
            Mission mission,
            List<IMissionParticipant> startingParticipants,
            List<GameResult> results
        )
        {
            Planet target = mission.GetParent() as Planet;
            bool startsAtTarget = startingParticipants.Any(participant =>
                participant.GetParentOfType<Planet>() == target
            );
            List<GameResult> departureResults = new List<GameResult>();
            bool departureFoiled = _encounters.ResolveDepartureEncounters(
                mission,
                startingParticipants,
                departureResults,
                out string foilingFactionInstanceID
            );
            AddMissionResults(mission, departureResults, results);
            if (
                target != null
                && startsAtTarget
                && (departureFoiled || mission.GetParent() == null)
            )
                RecordMissionIntelligence(mission.OwnerInstanceID, target);
            if (mission.GetParent() == null)
            {
                RecordOfficersReleased(
                    mission,
                    startingParticipants.Where(MissionTravel.IsFreeParticipant),
                    results
                );
                return;
            }
            if (departureFoiled)
            {
                AddMissionResults(mission, mission.ResolveInterruption(_game, _provider), results);
                MissionCompletedResult completed = mission.BuildTerminatingResult(
                    MissionOutcome.Foiled,
                    MissionCompletionReason.Foiled,
                    _game,
                    startingParticipants
                );
                completed.FoilingFactionInstanceID = foilingFactionInstanceID;
                completed.ReturnDestination = startingParticipants
                    .Where(MissionTravel.IsFreeParticipant)
                    .Select(participant => participant.GetParentOfType<Planet>())
                    .FirstOrDefault(planet => planet != null);
                mission.SetResultMissionID(completed);
                results.Add(completed);
                _game.DetachNode(mission);
                RecordOfficersReleased(
                    mission,
                    startingParticipants.Where(MissionTravel.IsFreeParticipant),
                    results
                );
                return;
            }

            _travel.BeginMissionTravel(mission);
            mission.Initiate(RollMissionDuration(mission));
        }

        /// <summary>
        /// Interrupts a selected mission and appends its teardown consequences.
        /// </summary>
        /// <param name="mission">The mission selected while its participants still belong to it.</param>
        /// <param name="results">The batch receiving interruption and teardown results.</param>
        /// <param name="departingParticipants">Participants removed while resolving this interruption.</param>
        internal void InterruptMission(
            Mission mission,
            List<GameResult> results,
            IEnumerable<IMissionParticipant> departingParticipants = null
        )
        {
            RecordMissionIntelligence(mission, departingParticipants);
            AddMissionResults(mission, mission.ResolveInterruption(_game, _provider), results);
            TearDownMission(mission, null, results);
        }

        /// <summary>
        /// Applies the completed objective and settles any resulting mission completion.
        /// </summary>
        /// <param name="mission">The mission that reached its objective.</param>
        /// <param name="results">The mission's current tick results, including earlier encounters.</param>
        /// <param name="attempt">The validated participant result, or null to roll normally.</param>
        internal void CompleteObjective(
            Mission mission,
            List<GameResult> results,
            MissionAttempt attempt = null
        )
        {
            if (!_uprisings.TryExecuteMission(mission, out List<GameResult> objective, attempt))
                objective = mission.ResolveObjective(_game, _provider, attempt);

            _casualties.ApplyOfficerDeaths(objective);
            results.AddRange(objective);
            MissionCompletedResult completion = results
                .OfType<MissionCompletedResult>()
                .LastOrDefault();
            if (completion != null)
                FinishMission(mission, completion, results);
        }

        /// <summary>
        /// Repeats or tears down a mission after its lifecycle reaches a terminal state.
        /// </summary>
        /// <param name="mission">The mission to finish.</param>
        /// <param name="completedResult">The terminal result, or null for an invalid mission.</param>
        /// <param name="results">Results produced by this mission tick.</param>
        private void FinishMission(
            Mission mission,
            MissionCompletedResult completedResult,
            List<GameResult> results
        )
        {
            if (completedResult == null)
            {
                RecordMissionIntelligence(mission, null);
                TearDownMission(mission, null, results);
            }
            else if (completedResult.CanContinue)
            {
                RecordMissionIntelligence(mission, completedResult.Participants);
                mission.Repeat(RollMissionDuration(mission));
            }
            else
            {
                Planet intelligencePlanet = mission.GetParent() as Planet;
                bool shouldRecordIntelligence = ShouldRecordMissionIntelligence(
                    mission,
                    intelligencePlanet,
                    completedResult.Participants
                );
                TearDownMission(mission, completedResult, results);
                if (shouldRecordIntelligence)
                    RecordMissionIntelligence(mission.OwnerInstanceID, intelligencePlanet);
            }
        }

        /// <summary>
        /// Records the interruption and completes a failed or foiled mission in its tick batch.
        /// </summary>
        /// <param name="mission">The active mission.</param>
        /// <param name="outcome">The outcome at this checkpoint.</param>
        /// <param name="reason">Why the mission ended.</param>
        /// <param name="results">The current tick results.</param>
        /// <param name="participants">The roster before detection, when applicable.</param>
        /// <param name="foilingFactionInstanceID">The faction responsible for detection.</param>
        internal void EndUnsuccessfulMission(
            Mission mission,
            MissionOutcome outcome,
            MissionCompletionReason reason,
            List<GameResult> results,
            List<IMissionParticipant> participants = null,
            string foilingFactionInstanceID = null
        )
        {
            AddMissionResults(mission, mission.ResolveInterruption(_game, _provider), results);
            MissionCompletedResult completed = mission.BuildTerminatingResult(
                outcome,
                reason,
                _game,
                participants ?? mission.GetAllParticipants()
            );
            if (outcome == MissionOutcome.Foiled)
                completed.FoilingFactionInstanceID = foilingFactionInstanceID;
            results.Add(completed);
            FinishMission(mission, completed, results);
        }

        /// <summary>
        /// Resolves participant capture state and post-mission travel, then detaches the mission.
        /// </summary>
        /// <param name="mission">The mission to tear down and clean up.</param>
        /// <param name="completedResult">The completed mission result, or null for pre-execution teardown.</param>
        /// <param name="results">The result batch receiving teardown outcomes.</param>
        private void TearDownMission(
            Mission mission,
            MissionCompletedResult completedResult,
            List<GameResult> results
        )
        {
            List<IMissionParticipant> released = _travel.ReturnParticipants(
                mission,
                completedResult,
                results
            );
            _game.DetachNode(mission);
            RecordOfficersReleased(mission, released, results);
        }

        /// <summary>
        /// Records local intelligence when an arrived mission finishes or repeats.
        /// Participants still travelling do not supply information about their destination.
        /// </summary>
        /// <param name="mission">The mission reaching its finalization boundary.</param>
        /// <param name="departingParticipants">Participants removed before finalization observes the roster.</param>
        private void RecordMissionIntelligence(
            Mission mission,
            IEnumerable<IMissionParticipant> departingParticipants = null
        )
        {
            Planet planet = mission.GetParent() as Planet;
            if (!ShouldRecordMissionIntelligence(mission, planet, departingParticipants))
                return;

            RecordMissionIntelligence(mission.OwnerInstanceID, planet);
        }

        /// <summary>
        /// Determines whether participants reached the mission planet and can report its state.
        /// </summary>
        /// <param name="mission">The mission reaching a reporting boundary.</param>
        /// <param name="planet">The mission planet before any teardown occurs.</param>
        /// <param name="departingParticipants">Participants removed before the reporting boundary.</param>
        /// <returns>True when the mission owner should receive a current planet snapshot.</returns>
        private static bool ShouldRecordMissionIntelligence(
            Mission mission,
            Planet planet,
            IEnumerable<IMissionParticipant> departingParticipants
        )
        {
            if (!mission.HasInitiated || planet == null)
                return false;
            if (
                !mission.DetectionResolved
                && !mission
                    .GetAllParticipants(includeDisabled: true)
                    .Concat(departingParticipants ?? Enumerable.Empty<IMissionParticipant>())
                    .Any(participant =>
                        participant.MissionReturnLocationInstanceID == planet.InstanceID
                    )
            )
                return false;

            return true;
        }

        /// <summary>
        /// Records the current state of a mission planet for the owning faction.
        /// </summary>
        /// <param name="ownerInstanceId">The faction receiving the intelligence.</param>
        /// <param name="planet">The mission planet to record.</param>
        private void RecordMissionIntelligence(string ownerInstanceId, Planet planet)
        {
            _intelligence.RecordMissionSnapshot(
                _game.GetFactionByOwnerInstanceID(ownerInstanceId),
                planet,
                planet.GetParentOfType<PlanetSector>(),
                _game.CurrentTick
            );
        }

        /// <summary>
        /// Rolls the configured duration for a mission.
        /// </summary>
        /// <param name="mission">The mission whose duration should be rolled.</param>
        /// <returns>The mission duration in ticks.</returns>
        private int RollMissionDuration(Mission mission)
        {
            GameConfig.MissionTickConfig tickConfig =
                _game.Config?.ProbabilityTables?.Mission?.TickRanges?.GetTickConfig(
                    mission.ConfigKey
                );
            int baseTicks = tickConfig?.Base ?? 0;
            int spreadTicks = tickConfig?.Spread ?? 0;
            int rolledTicks = baseTicks + _provider.NextInt(0, spreadTicks + 1);
            int increasePercent = _game
                .GetDifficultyModifier(mission.GetOwnerInstanceID())
                .MissionExecutionSpeedIncreasePercent;
            if (increasePercent <= 0 || rolledTicks <= 0)
                return rolledTicks;

            long denominator = (long)_percentScale + increasePercent;
            return (int)Math.Ceiling(rolledTicks * (double)_percentScale / denominator);
        }

        /// <summary>
        /// Records the officers whose mission assignment actually ended.
        /// </summary>
        /// <param name="mission">The mission the officers were assigned to.</param>
        /// <param name="participants">The participants before their locations changed.</param>
        /// <param name="results">The batch receiving the assignment change.</param>
        internal void RecordOfficersReleased(
            Mission mission,
            IEnumerable<IMissionParticipant> participants,
            ICollection<GameResult> results
        )
        {
            List<Officer> officers = participants
                .OfType<Officer>()
                .Where(officer => officer.GetParent() != mission)
                .ToList();
            if (officers.Count == 0)
                return;
            results.Add(
                new MissionOfficersReleasedResult
                {
                    MissionInstanceID = mission.InstanceID,
                    Officers = officers,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Adds the originating mission to interruption results before returning them to the pipeline.
        /// </summary>
        /// <param name="mission">The mission producing the results.</param>
        /// <param name="source">The results to stamp.</param>
        /// <param name="destination">The collection receiving stamped results.</param>
        internal static void AddMissionResults(
            Mission mission,
            IEnumerable<GameResult> source,
            ICollection<GameResult> destination
        )
        {
            if (source == null)
                return;

            foreach (GameResult result in source.Where(result => result != null))
            {
                mission.SetResultMissionID(result);
                if (string.IsNullOrEmpty(result.SourceEventInstanceID))
                    result.SourceEventInstanceID = mission.SourceEventInstanceID;
                destination.Add(result);
            }
        }
    }
}
