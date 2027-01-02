using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Missions
{
    /// <summary>
    /// Retains completion-time attribution until the transient result is no longer referenced.
    /// </summary>
    internal sealed class MissionCompletionStatisticsSnapshot
    {
        private static readonly ConditionalWeakTable<
            MissionCompletedResult,
            MissionCompletionStatisticsSnapshot
        > _snapshots = new();

        public string OwnerInstanceID { get; private set; }
        public HashSet<string> MainParticipantIDs { get; private set; }

        /// <summary>
        /// Captures the mission owner and roster before completion tears down the mission.
        /// </summary>
        /// <param name="result">The transient completion result.</param>
        /// <param name="mission">The mission producing the result.</param>
        internal static void Record(MissionCompletedResult result, Mission mission)
        {
            _snapshots.Add(
                result,
                new MissionCompletionStatisticsSnapshot
                {
                    OwnerInstanceID = mission.OwnerInstanceID,
                    MainParticipantIDs = mission
                        .GetMainParticipants(includeDisabled: true)
                        .Where(participant => !string.IsNullOrEmpty(participant?.InstanceID))
                        .Select(participant => participant.InstanceID)
                        .ToHashSet(),
                }
            );
        }

        /// <summary>
        /// Retrieves attribution captured for a completion.
        /// </summary>
        /// <param name="result">The completion result.</param>
        /// <param name="snapshot">The captured attribution, if available.</param>
        /// <returns>True when this result has a completion-time snapshot.</returns>
        internal static bool TryGet(
            MissionCompletedResult result,
            out MissionCompletionStatisticsSnapshot snapshot
        ) => _snapshots.TryGetValue(result, out snapshot);
    }

    /// <summary>
    /// Identifies a mission whose objective is a particular scene entity.
    /// </summary>
    internal interface IEntityTargetingMission
    {
        /// <summary>
        /// Gets the instance ID of the entity selected as the mission objective.
        /// </summary>
        string TargetEntityInstanceID { get; }

        /// <summary>
        /// Checks the actual target once the team can inspect it at the mission planet.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <returns>True when the selected entity remains a valid target.</returns>
        bool HasValidTarget(GameRoot game);
    }

    /// <summary>
    /// Identifies a mission encounter checkpoint.
    /// </summary>
    internal enum MissionEncounterPhase
    {
        DepartureStart,
        DepartureComplete,
        Arrival,
        PreObjective,
    }

    /// <summary>
    /// Base scene node for missions and their assigned participants.
    /// </summary>
    public abstract class Mission : ContainerNode
    {
        /// <summary>
        /// Supplies authoritative or observed state to mission-specific objective scoring.
        /// </summary>
        protected readonly struct MissionEvaluationContext
        {
            public GameRoot Game { get; }

            public Planet Planet { get; }

            public ISceneNode Target { get; }

            public MissionEvaluationState State { get; }

            /// <summary>
            /// Creates an objective-scoring context from authoritative and optional observed state.
            /// </summary>
            /// <param name="game">The authoritative game state.</param>
            /// <param name="planet">The optional observed planet.</param>
            /// <param name="target">The optional observed target.</param>
            /// <param name="state">The optional turn-scoped observed-planet assessment.</param>
            public MissionEvaluationContext(
                GameRoot game,
                Planet planet = null,
                ISceneNode target = null,
                MissionEvaluationState state = null
            )
            {
                Game = game;
                Planet = planet;
                Target = target;
                State = state;
            }
        }

        /// <summary>
        /// Reuses observed planetary facts while evaluating mission alternatives during one turn.
        /// A caller must create a fresh assessment when its observed planet state changes.
        /// </summary>
        protected internal sealed class MissionEvaluationState
        {
            private readonly GameRoot _game;
            private readonly Planet _planet;
            private Dictionary<string, int> _garrisonCounts;
            private string[] _garrisonOwners;
            private int _uprisingSuppression;
            private IReadOnlyList<Mission> _activeMissions;
            private Dictionary<Mission, int> _leadership;
            private Dictionary<(string TypeId, string OwnerId, int Adjustment), double> _outcomes;

            /// <summary>
            /// Creates an assessment of one observed planet without traversing the scene graph.
            /// </summary>
            /// <param name="game">The game supplying factions and configuration.</param>
            /// <param name="planet">The observed planet being evaluated.</param>
            public MissionEvaluationState(GameRoot game, Planet planet)
            {
                _game = game;
                _planet = planet;
            }

            /// <summary>
            /// Returns the cached completed, stationary regiment count for a faction.
            /// </summary>
            /// <param name="ownerId">The regiment owner's identifier.</param>
            /// <returns>The active regiment count.</returns>
            public int GetGarrisonCount(string ownerId)
            {
                if (string.IsNullOrEmpty(ownerId))
                    return 0;
                EnsureGarrisonCounts();
                return _garrisonCounts.TryGetValue(ownerId, out int count) ? count : 0;
            }

            /// <summary>
            /// Returns the distinct active regiment owners captured for this observed planet.
            /// </summary>
            /// <returns>The read-only owner snapshot.</returns>
            public IReadOnlyList<string> GetGarrisonOwners()
            {
                EnsureGarrisonCounts();
                return _garrisonOwners;
            }

            /// <summary>
            /// Returns uprising suppression from the observed garrison used for mission odds.
            /// </summary>
            /// <returns>The cached suppression from stationary, completed regiments.</returns>
            public int GetUprisingSuppression()
            {
                EnsureGarrisonCounts();
                return _uprisingSuppression;
            }

            /// <summary>
            /// Returns the observed missions whose participants have reached this planet.
            /// </summary>
            /// <returns>The active mission snapshot.</returns>
            public IReadOnlyList<Mission> GetActiveMissions()
            {
                return _activeMissions ??= _planet
                    .GetChildren<Mission>()
                    .Where(mission => mission.HasInitiated && !mission.IsWaitingForParticipants())
                    .ToArray();
            }

            /// <summary>
            /// Returns an active mission team's captured average leadership.
            /// </summary>
            /// <param name="mission">The observed active mission.</param>
            /// <returns>The integer average leadership rating.</returns>
            public int GetAverageLeadership(Mission mission)
            {
                _leadership ??= new Dictionary<Mission, int>();
                if (!_leadership.TryGetValue(mission, out int average))
                {
                    average = mission.GetAverageLeadership();
                    _leadership.Add(mission, average);
                }
                return average;
            }

            /// <summary>
            /// Looks up a conditional objective probability previously evaluated for this planet.
            /// </summary>
            /// <param name="typeId">The mission type identifier.</param>
            /// <param name="ownerId">The mission owner's identifier.</param>
            /// <param name="adjustment">The team's contribution to the objective calculation.</param>
            /// <param name="probability">The cached conditional probability when present.</param>
            /// <returns>True when the probability has already been evaluated.</returns>
            public bool TryGetOutcomeProbability(
                string typeId,
                string ownerId,
                int adjustment,
                out double probability
            )
            {
                probability = 0;
                return _outcomes != null
                    && _outcomes.TryGetValue((typeId, ownerId, adjustment), out probability);
            }

            /// <summary>
            /// Records a conditional objective probability for reuse during this assessment.
            /// </summary>
            /// <param name="typeId">The mission type identifier.</param>
            /// <param name="ownerId">The mission owner's identifier.</param>
            /// <param name="adjustment">The team's contribution to the objective calculation.</param>
            /// <param name="probability">The evaluated conditional probability.</param>
            public void CacheOutcomeProbability(
                string typeId,
                string ownerId,
                int adjustment,
                double probability
            )
            {
                _outcomes ??=
                    new Dictionary<(string TypeId, string OwnerId, int Adjustment), double>();
                _outcomes[(typeId, ownerId, adjustment)] = probability;
            }

            /// <summary>
            /// Indexes the observed garrison once for this planet assessment.
            /// </summary>
            private void EnsureGarrisonCounts()
            {
                if (_garrisonCounts != null)
                    return;
                _garrisonCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (Regiment regiment in _planet.GetAllRegiments())
                {
                    string owner = regiment.OwnerInstanceID;
                    if (!regiment.IsAtAssignedContainer() || string.IsNullOrEmpty(owner))
                        continue;
                    _garrisonCounts.TryGetValue(owner, out int count);
                    _garrisonCounts[owner] = count + 1;
                    if (regiment.SuppressesUprisings(_game.Config.Uprising))
                        _uprisingSuppression++;
                }
                _garrisonOwners = _garrisonCounts.Keys.ToArray();
            }
        }

        private string configKey;

        // Mission identity.
        public string ConfigKey
        {
            get => configKey;
            set
            {
                configKey = value;
                TypeID = value;
            }
        }

        public string LocationInstanceID { get; set; }

        /// <summary>
        /// Gets or sets the content event that authored this mission, when applicable.
        /// Results inherit this identity so data-defined reactions can replace or extend
        /// default presentation without coupling systems to particular event IDs.
        /// </summary>
        public string SourceEventInstanceID { get; set; }

        // Participants.
        [PersistableMember(Name = "MainParticipants")]
        private protected List<IMissionParticipant> _mainParticipants;

        [PersistableMember(Name = "DecoyParticipants")]
        private protected List<IMissionParticipant> _decoyParticipants;

        [PersistableMember(Name = "InitialMainParticipantIDs")]
        private HashSet<string> _mainParticipantInstanceIds;

        // Mission configuration.
        public SkillRating ParticipantRating { get; set; }

        [PersistableMember(Name = nameof(HasInitiated))]
        private bool _hasInitiated;

        [PersistableIgnore]
        public bool HasInitiated
        {
            get => _hasInitiated;
            set => _hasInitiated = value;
        }

        // Mission progress.
        public int MaxProgress { get; set; }
        public int CurrentProgress { get; set; }

        /// <summary>
        /// Whether the arrival encounter has cleared. This remains set between repeated attempts.
        /// </summary>
        public bool DetectionResolved { get; set; }
        public bool PreObjectiveEncounterResolved { get; set; }

        /// <summary>
        /// Gets or sets the instance ID of the participant whose objective attempt succeeded.
        /// </summary>
        public string SuccessfulParticipantInstanceID { get; set; }

        internal virtual bool AppliesFoiledParticipantConsequences => true;

        internal virtual bool SuccessfulParticipantsRemainAtLocation => false;

        /// <summary>
        /// Parameterless constructor for deserialization.
        /// </summary>
        protected Mission()
        {
            _mainParticipants = new List<IMissionParticipant>();
            _decoyParticipants = new List<IMissionParticipant>();
        }

        /// <summary>
        /// Initializes a mission with all required parameters.
        /// </summary>
        /// <param name="configKey">Mission configuration key.</param>
        /// <param name="ownerInstanceId">Faction that owns the mission.</param>
        /// <param name="locationInstanceId">Mission location instance ID.</param>
        /// <param name="mainParticipants">Primary mission participants.</param>
        /// <param name="decoyParticipants">Decoy mission participants.</param>
        /// <param name="participantRating">Rating used by primary participants.</param>
        /// <param name="displayName">Display name to show for this mission.</param>
        protected Mission(
            string configKey,
            string ownerInstanceId,
            string locationInstanceId,
            List<IMissionParticipant> mainParticipants,
            List<IMissionParticipant> decoyParticipants,
            SkillRating participantRating,
            string displayName = null
        )
        {
            ConfigKey = configKey ?? throw new ArgumentNullException(nameof(configKey));
            DisplayName = displayName ?? configKey;
            OwnerInstanceID = ownerInstanceId;
            LocationInstanceID = locationInstanceId;

            _mainParticipants =
                mainParticipants != null
                    ? new List<IMissionParticipant>(mainParticipants)
                    : new List<IMissionParticipant>();
            _decoyParticipants =
                decoyParticipants != null
                    ? new List<IMissionParticipant>(decoyParticipants)
                    : new List<IMissionParticipant>();
            ParticipantRating = participantRating;
        }

        /// <summary>
        /// Copies shared mission state into an empty mission destination.
        /// </summary>
        /// <param name="destination">The destination mission.</param>
        protected override void CopyStateTo(BaseSceneNode destination)
        {
            base.CopyStateTo(destination);
            Mission copy = (Mission)destination;
            copy.ConfigKey = ConfigKey;
            copy.LocationInstanceID = LocationInstanceID;
            copy.SourceEventInstanceID = SourceEventInstanceID;
            copy._mainParticipantInstanceIds =
                _mainParticipantInstanceIds == null
                    ? null
                    : new HashSet<string>(_mainParticipantInstanceIds, StringComparer.Ordinal);
            copy.ParticipantRating = ParticipantRating;
            copy.HasInitiated = HasInitiated;
            copy.MaxProgress = MaxProgress;
            copy.CurrentProgress = CurrentProgress;
            copy.DetectionResolved = DetectionResolved;
            copy.PreObjectiveEncounterResolved = PreObjectiveEncounterResolved;
            copy.SuccessfulParticipantInstanceID = SuccessfulParticipantInstanceID;
        }

        /// <summary>
        /// Attaches a copied participant to the same primary or decoy role as its source.
        /// </summary>
        /// <param name="destination">The copied mission receiving the participant.</param>
        /// <param name="sourceChild">The source participant.</param>
        /// <param name="copiedChild">The copied participant.</param>
        protected override void AttachCopiedChild(
            BaseSceneNode destination,
            ISceneNode sourceChild,
            ISceneNode copiedChild
        )
        {
            if (copiedChild is not IMissionParticipant participant)
                return;

            if (
                sourceChild is IMissionParticipant sourceParticipant
                && _decoyParticipants.Contains(sourceParticipant)
            )
                ((Mission)destination).AddDecoyParticipant(participant);
            else
                destination.AddChild(copiedChild);

            copiedChild.SetParent(destination);
        }

        /// <summary>
        /// Validates that <paramref name="target"/> is non-null and is a Planet, then returns it.
        /// Call at the top of each mission constructor before mission-specific validation.
        /// </summary>
        /// <param name="target">The scene node to validate as a Planet.</param>
        /// <param name="missionName">Human-readable mission name used in the error message.</param>
        /// <exception cref="ArgumentNullException">target is null.</exception>
        /// <exception cref="InvalidOperationException">target is not a Planet.</exception>
        /// <returns>The validated Planet instance.</returns>
        protected static Planet RequirePlanetTarget(ISceneNode target, string missionName)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (!(target is Planet planet))
                throw new InvalidOperationException(
                    $"{missionName} target must be a planet. Got: {target.GetType().Name}"
                );
            return planet;
        }

        /// <summary>
        /// Checks that the target is complete and neither it nor its carrier is in transit.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <returns>True when the target is available at its assigned location.</returns>
        internal static bool IsOperationalTarget(ISceneNode target) =>
            target != null && (target is not IMovable movable || movable.IsPresentAtDestination());

        /// <summary>
        /// Returns why this mission must stop before advancing.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <returns>The abort reason, or null when the mission may advance.</returns>
        public MissionCompletionReason? GetAbortReason(GameRoot game)
        {
            if (_mainParticipants.Count == 0 || HaveMainParticipantsChanged())
                return MissionCompletionReason.Failure;

            return GetMissionInvalidationReason(game);
        }

        /// <summary>
        /// Returns whether the mission should repeat after completing one execution.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <returns>True if the mission should repeat; false to finish the mission.</returns>
        public abstract bool ShouldRepeatAfterCompletion(GameRoot game);

        /// <summary>
        /// Produces mission-specific state changes when the mission ends before objective resolution.
        /// The execution runtime remains responsible for participant teardown.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="provider">The provider.</param>
        /// <returns>The resolved interruption.</returns>
        internal virtual List<GameResult> ResolveInterruption(
            GameRoot game,
            IRandomNumberProvider provider
        ) => new List<GameResult>();

        /// <summary>
        /// Starts the mission and chooses its duration.
        /// </summary>
        /// <param name="maxProgress">The rolled mission duration.</param>
        public void Initiate(int maxProgress)
        {
            CurrentProgress = 0;
            MaxProgress = maxProgress;
            DetectionResolved = false;
            PreObjectiveEncounterResolved = false;
            CaptureMainParticipantIDs();
            HasInitiated = true;
        }

        /// <summary>
        /// Starts another objective attempt without repeating the arrival encounter.
        /// </summary>
        /// <param name="maxProgress">The rolled duration of the next attempt.</param>
        internal virtual void Repeat(int maxProgress)
        {
            CurrentProgress = 0;
            MaxProgress = maxProgress;
            PreObjectiveEncounterResolved = false;
        }

        /// <summary>
        /// Increments progress by 1 unless any participant is in transit.
        /// </summary>
        public void IncrementProgress()
        {
            if (CurrentProgress < MaxProgress && !IsWaitingForParticipants())
                CurrentProgress++;
        }

        /// <summary>
        /// Returns true when CurrentProgress has reached or exceeded MaxProgress.
        /// </summary>
        /// <returns>True if the mission has completed.</returns>
        public bool IsComplete() => CurrentProgress >= MaxProgress;

        /// <summary>
        /// Returns all main and decoy participants as a single list.
        /// </summary>
        /// <param name="includeDisabled">Whether disabled participants may be returned.</param>
        /// <returns>Combined list of main and decoy participants.</returns>
        public List<IMissionParticipant> GetAllParticipants(bool includeDisabled = false) =>
            GetMainParticipants(includeDisabled)
                .Concat(GetDecoyParticipants(includeDisabled))
                .ToList();

        /// <summary>
        /// Gets the mission's primary participants.
        /// </summary>
        /// <returns>The primary participants.</returns>
        /// <param name="includeDisabled">Whether include disabled.</param>
        public IReadOnlyList<IMissionParticipant> GetMainParticipants(
            bool includeDisabled = false
        ) =>
            includeDisabled
                ? _mainParticipants
                : _mainParticipants.Where(participant => participant.IsActive()).ToList();

        /// <summary>
        /// Gets the mission's decoy participants.
        /// </summary>
        /// <returns>The decoy participants.</returns>
        /// <param name="includeDisabled">Whether include disabled.</param>
        public IReadOnlyList<IMissionParticipant> GetDecoyParticipants(
            bool includeDisabled = false
        ) =>
            includeDisabled
                ? _decoyParticipants
                : _decoyParticipants.Where(participant => participant.IsActive()).ToList();

        /// <summary>
        /// Returns the average leadership of the active primary and decoy teams.
        /// </summary>
        /// <param name="mainParticipants">An optional proposed primary team replacing the stored team.</param>
        /// <returns>The integer average leadership, or zero when both teams are empty.</returns>
        internal int GetAverageLeadership(
            IReadOnlyList<IMissionParticipant> mainParticipants = null
        )
        {
            IReadOnlyList<IMissionParticipant> main = mainParticipants ?? _mainParticipants;
            int total = 0;
            int count = 0;
            for (int index = 0; index < main.Count; index++)
            {
                IMissionParticipant participant = main[index];
                if (mainParticipants == null && !participant.IsActive())
                    continue;
                total += participant.GetEffectiveRating(SkillRating.Leadership);
                count++;
            }
            foreach (IMissionParticipant participant in _decoyParticipants)
            {
                if (!participant.IsActive())
                    continue;
                total += participant.GetEffectiveRating(SkillRating.Leadership);
                count++;
            }
            return count == 0 ? 0 : total / count;
        }

        /// <summary>
        /// Returns whether any mission participant is still travelling to the mission.
        /// </summary>
        /// <returns>True if any participant has active movement.</returns>
        public bool IsWaitingForParticipants() =>
            _mainParticipants.Exists(participant =>
                participant.IsActive() && participant.Movement != null
            )
            || _decoyParticipants.Exists(participant =>
                participant.IsActive() && participant.Movement != null
            );

        /// <summary>
        /// Captures the current required main-participant IDs.
        /// </summary>
        private void CaptureMainParticipantIDs()
        {
            _mainParticipantInstanceIds = GetMainParticipantIDs();
        }

        /// <summary>
        /// Accepts the current primary team after terminal participants are removed by the
        /// mission lifecycle.
        /// </summary>
        internal void AcceptCurrentParticipantRoster() => CaptureMainParticipantIDs();

        /// <summary>
        /// Returns whether the required main-participant list differs from mission start.
        /// </summary>
        /// <returns>True if a main participant was added or removed.</returns>
        private bool HaveMainParticipantsChanged()
        {
            if (_mainParticipantInstanceIds == null)
            {
                CaptureMainParticipantIDs();
                return false;
            }

            HashSet<string> currentParticipantIds = GetMainParticipantIDs();
            if (currentParticipantIds.Count != _mainParticipantInstanceIds.Count)
                return true;

            return currentParticipantIds.Any(id => !_mainParticipantInstanceIds.Contains(id));
        }

        /// <summary>
        /// Returns all current main-participant IDs.
        /// </summary>
        /// <returns>The current main-participant ID set.</returns>
        private HashSet<string> GetMainParticipantIDs() =>
            _mainParticipants
                .Where(participant => !string.IsNullOrEmpty(participant.InstanceID))
                .Select(participant => participant.InstanceID)
                .ToHashSet(StringComparer.Ordinal);

        /// <summary>
        /// Returns the participant's raw mission score before table lookup.
        /// </summary>
        /// <param name="agent">The participant whose rating is evaluated.</param>
        /// <param name="context">The authoritative or observed state used for evaluation.</param>
        /// <returns>The participant's raw mission score, or null when it cannot be resolved.</returns>
        protected virtual int? GetAgentScore(
            IMissionParticipant agent,
            MissionEvaluationContext context
        )
        {
            return agent?.GetEffectiveRating(ParticipantRating);
        }

        /// <summary>
        /// Returns the mission planet whether the mission is active or only being evaluated.
        /// </summary>
        /// <param name="context">The authoritative or observed state used for evaluation.</param>
        /// <returns>The mission planet, or null when it cannot be resolved.</returns>
        protected Planet GetMissionPlanet(MissionEvaluationContext context)
        {
            return context.Planet?.InstanceID == LocationInstanceID
                ? context.Planet
                : GetParent() as Planet
                    ?? context.Game?.GetSceneNodeByInstanceID<Planet>(LocationInstanceID);
        }

        /// <summary>
        /// Returns the participant's authoritative mission success probability.
        /// </summary>
        /// <param name="agent">The participant whose raw score is evaluated.</param>
        /// <param name="game">The current game state.</param>
        /// <returns>The configured success probability, or zero when no score can be resolved.</returns>
        protected double GetAgentProbability(IMissionParticipant agent, GameRoot game)
        {
            return GetAgentProbability(agent, new MissionEvaluationContext(game));
        }

        /// <summary>
        /// Returns a participant's mission success probability using authoritative or observed state.
        /// </summary>
        /// <param name="agent">The participant whose mission score is evaluated.</param>
        /// <param name="context">The state used to evaluate the participant.</param>
        /// <returns>The configured success probability, or zero when no score can be resolved.</returns>
        protected double GetAgentProbability(
            IMissionParticipant agent,
            MissionEvaluationContext context
        )
        {
            int? score = GetAgentScore(agent, context);
            if (!score.HasValue)
                return 0;

            double probability = LookupSuccessProbability(context.Game, score.Value);
            int modifier = context
                .Game.GetDifficultyModifier(OwnerInstanceID)
                .MissionSuccessChancePoints;
            return GetAdjustedSuccessChance(agent, probability, modifier);
        }

        /// <summary>
        /// Applies the participant's mission success trait and the mission's difficulty adjustment.
        /// </summary>
        /// <param name="participant">The participant making the objective roll.</param>
        /// <param name="probability">The unmodified objective probability.</param>
        /// <param name="difficultyModifier">The signed difficulty modifier in percentage points.</param>
        /// <returns>The adjusted success chance in percent.</returns>
        protected static double GetAdjustedSuccessChance(
            IMissionParticipant participant,
            double probability,
            int difficultyModifier = 0
        )
        {
            double traitModifier = participant is Officer officer
                ? officer.GetTraitChanceAdjustment(
                    OfficerTraitStat.OfficerMissionSuccessChance,
                    probability
                )
                : 0;
            return Math.Clamp(probability + difficultyModifier + traitModifier, 0, 100);
        }

        /// <summary>
        /// Calculates objective success probability for a participant set without resolving the mission.
        /// </summary>
        /// <param name="participants">The participants to evaluate.</param>
        /// <param name="game">The authoritative game state.</param>
        /// <param name="observedPlanet">Optional player-visible planet state used for planning.</param>
        /// <param name="observedTarget">Optional player-visible target state used for planning.</param>
        /// <param name="evaluationState">The optional turn-scoped observed-planet assessment.</param>
        /// <returns>The percentage chance that the next execution reports objective success if reached.</returns>
        internal double GetObjectiveSuccessProbability(
            IEnumerable<IMissionParticipant> participants,
            GameRoot game,
            Planet observedPlanet = null,
            ISceneNode observedTarget = null,
            MissionEvaluationState evaluationState = null
        ) =>
            GetObjectiveSuccessProbability(
                participants as IReadOnlyList<IMissionParticipant>
                    ?? participants?.ToArray()
                    ?? Array.Empty<IMissionParticipant>(),
                new MissionEvaluationContext(game, observedPlanet, observedTarget, evaluationState)
            );

        /// <summary>
        /// Calculates the player-visible objective-roll probability without resolving the mission.
        /// </summary>
        /// <param name="participants">The participants to evaluate.</param>
        /// <param name="game">The authoritative game state.</param>
        /// <param name="observedPlanet">Optional player-visible planet state used for planning.</param>
        /// <param name="observedTarget">Optional player-visible target state used for planning.</param>
        /// <param name="evaluationState">The optional turn-scoped observed-planet assessment.</param>
        /// <returns>The percentage chance that at least one participant passes the displayed objective roll.</returns>
        internal double GetDisplayedObjectiveSuccessProbability(
            IEnumerable<IMissionParticipant> participants,
            GameRoot game,
            Planet observedPlanet = null,
            ISceneNode observedTarget = null,
            MissionEvaluationState evaluationState = null
        ) =>
            GetDisplayedObjectiveSuccessProbability(
                participants as IReadOnlyList<IMissionParticipant>
                    ?? participants?.ToArray()
                    ?? Array.Empty<IMissionParticipant>(),
                new MissionEvaluationContext(game, observedPlanet, observedTarget, evaluationState)
            );

        /// <summary>
        /// Calculates the player-visible objective-roll probability against authoritative or observed state.
        /// </summary>
        /// <param name="participants">The participants to evaluate.</param>
        /// <param name="context">The state used for evaluation.</param>
        /// <returns>The percentage chance displayed for the next objective roll.</returns>
        protected virtual double GetDisplayedObjectiveSuccessProbability(
            IEnumerable<IMissionParticipant> participants,
            MissionEvaluationContext context
        ) => GetObjectiveSuccessProbability(participants, context);

        /// <summary>
        /// Calculates objective success probability against authoritative or observed state.
        /// </summary>
        /// <param name="participants">The participants to evaluate.</param>
        /// <param name="context">The state used for evaluation.</param>
        /// <returns>The percentage chance that the next execution reports objective success if reached.</returns>
        protected virtual double GetObjectiveSuccessProbability(
            IEnumerable<IMissionParticipant> participants,
            MissionEvaluationContext context
        )
        {
            double failureProbability = 1d;
            foreach (
                IMissionParticipant participant in participants
                    ?? Enumerable.Empty<IMissionParticipant>()
            )
            {
                if (participant == null)
                    continue;
                double probability =
                    Math.Clamp(GetAgentProbability(participant, context), 0, 100) / 100d;
                failureProbability *= 1d - probability;
            }
            return (1d - failureProbability) * 100d;
        }

        /// <summary>
        /// Combines independent success probabilities into one success chance.
        /// </summary>
        /// <param name="probabilities">The individual percentage probabilities.</param>
        /// <returns>The combined percentage probability.</returns>
        protected static double CombineSuccessProbabilities(IEnumerable<double> probabilities)
        {
            double failureProbability = 1d;
            foreach (double probability in probabilities ?? Enumerable.Empty<double>())
                failureProbability *= 1d - Math.Clamp(probability, 0, 100) / 100d;
            return (1d - failureProbability) * 100d;
        }

        /// <summary>
        /// Returns the success probability for this mission's configured table.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="score">The mission success score.</param>
        /// <returns>The configured success probability.</returns>
        protected double LookupSuccessProbability(GameRoot game, int score)
        {
            return LookupSuccessProbability(game, score, ConfigKey);
        }

        /// <summary>
        /// Returns the success probability from an explicitly selected mission table.
        /// </summary>
        /// <param name="game">The game state containing probability configuration.</param>
        /// <param name="score">The mission score to look up.</param>
        /// <param name="probabilityTableKey">The authored mission probability-table key.</param>
        /// <returns>The configured success probability.</returns>
        protected double LookupSuccessProbability(
            GameRoot game,
            int score,
            string probabilityTableKey
        )
        {
            GameConfig.MissionProbabilityTablesConfig missionTables = GetMissionTables(game);
            return missionTables.GetSuccessProbability(probabilityTableKey, score);
        }

        /// <summary>
        /// Returns the mission probability table config for the current game.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <returns>The configured mission probability tables.</returns>
        private static GameConfig.MissionProbabilityTablesConfig GetMissionTables(GameRoot game)
        {
            return game?.Config?.ProbabilityTables?.Mission
                ?? new GameConfig.MissionProbabilityTablesConfig();
        }

        /// <summary>
        /// Returns whether a participant can command a detector during a detection check.
        /// </summary>
        /// <param name="candidate">The support candidate.</param>
        /// <returns>True when the candidate can command a detector.</returns>
        private static bool IsEligibleDetectorCommander(IMissionParticipant candidate)
        {
            if (candidate is Officer officer)
            {
                return officer.Movement == null
                    && officer.GetParent() is not Mission
                    && !officer.IsCaptured
                    && !officer.IsKilled
                    && officer.InjuryPoints == 0;
            }

            return candidate is SpecialForces specialForces && specialForces.IsMovable();
        }

        /// <summary>
        /// Returns whether a probability roll succeeds.
        /// </summary>
        /// <param name="rolledValue">The rolled value.</param>
        /// <param name="successThreshold">The success threshold.</param>
        /// <returns>True if the roll succeeds.</returns>
        protected virtual bool IsSuccessfulProbabilityRoll(
            double rolledValue,
            double successThreshold
        )
        {
            return rolledValue < successThreshold;
        }

        /// <summary>
        /// Rolls the main participants' mission attempts until one succeeds.
        /// Officer probabilities are calculated before any attempts and ordered from lowest to
        /// highest, with stable participant identity breaking ties. Special forces then attempt
        /// in stable participant-identity order if every officer fails.
        /// </summary>
        /// <param name="provider">RNG provider for rolling against the success probability.</param>
        /// <param name="game">The current game state.</param>
        /// <returns>The first participant whose attempt succeeds, or null if every attempt fails.</returns>
        protected internal IMissionParticipant RollParticipantAttempts(
            IRandomNumberProvider provider,
            GameRoot game
        )
        {
            SuccessfulParticipantInstanceID = null;
            Planet planet = GetMissionPlanet(new MissionEvaluationContext(game));
            MissionEvaluationContext context = new MissionEvaluationContext(
                game,
                planet,
                state: new MissionEvaluationState(game, planet)
            );
            List<(Officer Participant, double Probability)> officerAttempts = GetMainParticipants()
                .OfType<Officer>()
                .Select(officer =>
                    (Participant: officer, Probability: GetAgentProbability(officer, context))
                )
                .OrderBy(attempt => attempt.Probability)
                .ThenBy(attempt => attempt.Participant.InstanceID, StringComparer.Ordinal)
                .ToList();
            foreach ((Officer participant, double probability) in officerAttempts)
            {
                if (!RollProbability(provider, probability))
                    continue;

                SuccessfulParticipantInstanceID = participant.InstanceID;
                return participant;
            }

            foreach (
                SpecialForces specialForces in GetMainParticipants()
                    .OfType<SpecialForces>()
                    .OrderBy(participant => participant.InstanceID, StringComparer.Ordinal)
            )
            {
                if (!RollProbability(provider, GetAgentProbability(specialForces, context)))
                    continue;

                SuccessfulParticipantInstanceID = specialForces.InstanceID;
                return specialForces;
            }

            return null;
        }

        /// <summary>
        /// Rolls the post-injury death check, which applies only to minor personnel.
        /// Main characters survive mission injuries regardless of the configured probability.
        /// </summary>
        /// <param name="officer">The injured officer.</param>
        /// <param name="provider">RNG provider for the percentage roll.</param>
        /// <param name="deathProbability">Configured probability that minor personnel die.</param>
        /// <returns>True when the injured minor officer dies.</returns>
        protected static bool RollPostInjuryDeath(
            Officer officer,
            IRandomNumberProvider provider,
            int deathProbability
        )
        {
            int probability = GetPostInjuryDeathProbability(officer, deathProbability);
            return probability > 0 && provider.NextInt(0, 100) < probability;
        }

        /// <summary>
        /// Returns the configured post-injury death probability for an officer.
        /// </summary>
        /// <param name="officer">The injured officer.</param>
        /// <param name="deathProbability">Configured probability that minor personnel die.</param>
        /// <returns>The clamped death probability, or zero for main characters.</returns>
        protected static int GetPostInjuryDeathProbability(Officer officer, int deathProbability) =>
            officer?.IsMain == false ? Math.Clamp(deathProbability, 0, 100) : 0;

        /// <summary>
        /// Returns the injury roll threshold for an officer confronted during evasion.
        /// </summary>
        /// <param name="officer">The officer exposed to injury.</param>
        /// <param name="config">The active encounter rules.</param>
        /// <returns>The injury threshold before percentage clamping.</returns>
        private static int GetEvasionInjuryChance(Officer officer, GameConfig config) =>
            Math.Max(
                config.DuelResolution.MinimumInjuryChance,
                config.DuelResolution.CaptureEvasionInjuryBaseChance
                    - officer.GetEffectiveRating(SkillRating.Combat)
            );

        /// <summary>
        /// Returns the chance that an evasion confrontation kills an officer, independently of escape.
        /// </summary>
        /// <param name="officer">The officer exposed to injury.</param>
        /// <param name="config">The active encounter rules.</param>
        /// <returns>The combined injury and death probability from zero to one.</returns>
        internal static double GetEvasionDeathProbability(Officer officer, GameConfig config) =>
            Math.Clamp(GetEvasionInjuryChance(officer, config) / 100d, 0, 1)
            * GetPostInjuryDeathProbability(officer, config.Assassination.KillProbability)
            / 100d;

        /// <summary>
        /// Applies combat-based injury and minor-officer death checks for encounters and ship losses.
        /// </summary>
        /// <param name="officer">The officer exposed to injury.</param>
        /// <param name="opponent">The opposing entity, or null for a ship loss.</param>
        /// <param name="planet">The planet where the confrontation occurs.</param>
        /// <param name="game">The current game state.</param>
        /// <param name="provider">RNG provider for injury and death rolls.</param>
        /// <param name="results">The result collection receiving injury or death results.</param>
        /// <returns>True when the injury kills the officer.</returns>
        internal static bool ApplyEvasionInjury(
            Officer officer,
            IGameEntity opponent,
            Planet planet,
            GameRoot game,
            IRandomNumberProvider provider,
            ICollection<GameResult> results
        )
        {
            int injuryChance = GetEvasionInjuryChance(officer, game.Config);
            if (provider.NextInt(0, 100) >= Math.Min(100, injuryChance))
                return false;

            int injury =
                game.Config.DuelResolution.InjuryBase
                + provider.NextInt(0, injuryChance + 1)
                + provider.NextInt(0, game.Config.DuelResolution.InjurySecondaryRollMaximum + 1);
            int previousInjury = officer.InjuryPoints;
            officer.ApplyInjury(injury, game.Config.Recovery.MaxInjuryPoints);
            results.Add(
                new OfficerInjuredResult
                {
                    Officer = officer,
                    ParentAtInjury = officer.GetParent(),
                    PreviousInjuryPoints = previousInjury,
                    Severity = injury,
                    Tick = game.CurrentTick,
                }
            );

            if (!RollPostInjuryDeath(officer, provider, game.Config.Assassination.KillProbability))
                return false;

            results.Add(
                new OfficerKilledResult
                {
                    TargetOfficer = officer,
                    Assassin = opponent,
                    Context = planet,
                    Tick = game.CurrentTick,
                }
            );
            return true;
        }

        /// <summary>
        /// Rolls one main participant against this mission's success probability.
        /// </summary>
        /// <param name="participant">The participant attempting the mission.</param>
        /// <param name="provider">The random number provider for the roll.</param>
        /// <param name="game">The current game state.</param>
        /// <returns>True when the participant succeeds.</returns>
        internal bool RollParticipantSuccess(
            IMissionParticipant participant,
            IRandomNumberProvider provider,
            GameRoot game
        )
        {
            double successThreshold = GetAgentProbability(participant, game);
            return RollProbability(provider, successThreshold);
        }

        /// <summary>
        /// Rolls once against a previously calculated success probability.
        /// </summary>
        /// <param name="provider">RNG provider for the percentage roll.</param>
        /// <param name="successThreshold">Probability required for success.</param>
        /// <returns>True when the roll succeeds.</returns>
        private bool RollProbability(IRandomNumberProvider provider, double successThreshold)
        {
            return IsSuccessfulProbabilityRoll(provider.NextDouble() * 100, successThreshold);
        }

        /// <summary>
        /// Returns whether a scene object may attempt to detect this mission.
        /// </summary>
        /// <param name="candidate">The potential hostile detector.</param>
        /// <returns>True for a completed, stationary hostile unit with a detection rating.</returns>
        internal bool IsEligibleDetector(ISceneNode candidate)
        {
            return IsEligibleDetectorForOwner(candidate, OwnerInstanceID);
        }

        /// <summary>
        /// Returns whether a scene object may detect a mission owned by the supplied faction.
        /// </summary>
        /// <param name="candidate">The potential hostile detector.</param>
        /// <param name="missionOwnerInstanceId">The mission owner's instance identifier.</param>
        /// <returns>True when the candidate is an eligible hostile detector.</returns>
        internal static bool IsEligibleDetectorForOwner(
            ISceneNode candidate,
            string missionOwnerInstanceId
        )
        {
            string candidateOwnerId = candidate?.GetOwnerInstanceID();
            if (
                string.IsNullOrEmpty(candidateOwnerId)
                || candidateOwnerId == missionOwnerInstanceId
                || candidate
                    is not IManufacturable { ManufacturingStatus: ManufacturingStatus.Complete }
                || candidate is IMovable movable && movable.GetTransitMovement() != null
                || candidate.GetParentOfType<CapitalShip>()
                    is IManufacturable { ManufacturingStatus: not ManufacturingStatus.Complete }
                || candidate.GetParentOfType<Fleet>() is IMovable fleet
                    && fleet.GetTransitMovement() != null
            )
                return false;

            return candidate is Regiment or Starfighter or CapitalShip;
        }

        /// <summary>
        /// Finds the commander type paired with the selected detector in its local container.
        /// </summary>
        /// <param name="detector">The selected hostile detector.</param>
        /// <param name="planet">The planet where the encounter occurs.</param>
        /// <returns>The matching commander, or null when none is assigned.</returns>
        internal Officer FindDetectorCommander(ISceneNode detector, Planet planet = null)
        {
            planet ??= GetParent() as Planet ?? detector?.GetParentOfType<Planet>();
            return GetDetectorCommander(detector, planet);
        }

        /// <summary>
        /// Returns the eligible ranked commander paired with a detector in its observed container.
        /// </summary>
        /// <param name="detector">The detector whose commander is required.</param>
        /// <param name="planet">The observed planet containing the detector.</param>
        /// <returns>The assigned commander, or null when no eligible commander is present.</returns>
        internal static Officer GetDetectorCommander(ISceneNode detector, Planet planet)
        {
            if (planet == null)
                return null;

            OfficerRank requiredRank = detector switch
            {
                Starfighter => OfficerRank.Commander,
                CapitalShip => OfficerRank.Admiral,
                Regiment => OfficerRank.General,
                _ => OfficerRank.None,
            };
            if (requiredRank == OfficerRank.None)
                return null;

            Fleet fleet = detector.GetParentOfType<Fleet>();
            IEnumerable<Officer> candidates =
                fleet != null ? fleet.GetOfficers() : planet.GetStationedUnits<Officer>();
            string defenderOwnerId = detector.GetOwnerInstanceID();
            return candidates.FirstOrDefault(officer =>
                officer.GetOwnerInstanceID() == defenderOwnerId
                && officer.CurrentRank == requiredRank
                && IsEligibleDetectorCommander(officer)
            );
        }

        /// <summary>
        /// Resolves the completed mission objective and returns its terminal results.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="provider">RNG provider for all probability rolls.</param>
        /// <returns>All objective results, with a MissionCompletedResult appended last.</returns>
        internal virtual List<GameResult> ResolveObjective(
            GameRoot game,
            IRandomNumberProvider provider
        )
        {
            List<GameResult> results = new List<GameResult>();
            MissionOutcome outcome;
            MissionCompletionReason completionReason;

            IMissionParticipant successfulParticipant = RollParticipantAttempts(provider, game);
            if (successfulParticipant != null)
            {
                outcome = MissionOutcome.Success;
                completionReason = MissionCompletionReason.Success;
                results.AddRange(OnSuccess(game, provider, successfulParticipant));
                ImproveMissionParticipantRating(successfulParticipant);
            }
            else
            {
                outcome = MissionOutcome.Failed;
                completionReason = GetFailedCompletionReason(game);
                results.AddRange(OnFailed(game, provider));
            }

            results.Add(
                BuildCompletedResult(outcome, completionReason, game, objectiveResults: results)
            );
            return results;
        }

        /// <summary>
        /// Supplies missing mission attribution while preserving another producer's mission ID.
        /// </summary>
        /// <param name="result">The result to attribute to this mission.</param>
        internal void SetResultMissionID(GameResult result)
        {
            switch (result)
            {
                case MissionCompletedResult completed
                    when string.IsNullOrEmpty(completed.MissionInstanceID):
                    completed.MissionInstanceID = InstanceID;
                    break;
                case PlanetsRevealedResult revealed
                    when string.IsNullOrEmpty(revealed.MissionInstanceID):
                    revealed.MissionInstanceID = InstanceID;
                    break;
                case OfficerInjuredResult injured
                    when string.IsNullOrEmpty(injured.MissionInstanceID):
                    injured.MissionInstanceID = InstanceID;
                    break;
                case OfficerCaptureStateResult capture
                    when string.IsNullOrEmpty(capture.MissionInstanceID):
                    capture.MissionInstanceID = InstanceID;
                    break;
            }
        }

        /// <summary>
        /// Returns the completion reason for a failed mission success roll.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <returns>The failed mission completion reason.</returns>
        protected virtual MissionCompletionReason GetFailedCompletionReason(GameRoot game) =>
            MissionCompletionReason.Failure;

        /// <summary>
        /// Builds a <see cref="MissionCompletedResult"/> for the supplied outcome.
        /// </summary>
        /// <param name="outcome">The resolved mission outcome.</param>
        /// <param name="game">The current game state.</param>
        /// <param name="participants">Optional participant snapshot to include in the result.</param>
        /// <param name="objectiveResults">The objective results awaiting system processing.</param>
        /// <returns>A populated MissionCompletedResult.</returns>
        protected internal MissionCompletedResult BuildCompletedResult(
            MissionOutcome outcome,
            GameRoot game,
            List<IMissionParticipant> participants = null,
            IReadOnlyList<GameResult> objectiveResults = null
        )
        {
            MissionCompletedResult result = new MissionCompletedResult
            {
                Mission = this,
                MissionInstanceID = InstanceID,
                MissionName = DisplayName,
                MissionTypeID = TypeID,
                TargetName = (GetParent() as Planet)?.GetDisplayName() ?? string.Empty,
                Location = GetParent() as Planet,
                Participants = participants ?? GetAllParticipants(),
                Outcome = outcome,
                CompletionReason = GetDefaultCompletionReason(outcome),
                CanContinue = ShouldRepeatAfterCompletion(game, objectiveResults),
                Tick = game.CurrentTick,
                SourceEventInstanceID = SourceEventInstanceID,
            };
            MissionCompletionStatisticsSnapshot.Record(result, this);
            return result;
        }

        /// <summary>
        /// Builds the <see cref="MissionCompletedResult"/> with an explicit completion reason.
        /// </summary>
        /// <param name="outcome">The resolved mission outcome.</param>
        /// <param name="completionReason">The completion reason to include.</param>
        /// <param name="game">The current game state.</param>
        /// <param name="participants">Optional participant snapshot to include in the result.</param>
        /// <param name="objectiveResults">The objective results awaiting system processing.</param>
        /// <returns>A populated MissionCompletedResult.</returns>
        protected internal MissionCompletedResult BuildCompletedResult(
            MissionOutcome outcome,
            MissionCompletionReason completionReason,
            GameRoot game,
            List<IMissionParticipant> participants = null,
            IReadOnlyList<GameResult> objectiveResults = null
        )
        {
            MissionCompletedResult result = BuildCompletedResult(
                outcome,
                game,
                participants,
                objectiveResults
            );
            result.CompletionReason = completionReason;
            return result;
        }

        /// <summary>
        /// Returns whether the mission should repeat after considering its unresolved objective results.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="objectiveResults">The objective results awaiting system processing.</param>
        /// <returns>True when the mission remains eligible to repeat.</returns>
        protected virtual bool ShouldRepeatAfterCompletion(
            GameRoot game,
            IReadOnlyList<GameResult> objectiveResults
        ) => ShouldRepeatAfterCompletion(game);

        /// <summary>
        /// Builds a terminal mission result that cannot repeat.
        /// </summary>
        /// <param name="outcome">The terminal mission outcome.</param>
        /// <param name="completionReason">The reason the mission terminated.</param>
        /// <param name="game">The current game state.</param>
        /// <param name="participants">The participants captured before terminal side effects.</param>
        /// <returns>A non-continuing mission completion result.</returns>
        internal MissionCompletedResult BuildTerminatingResult(
            MissionOutcome outcome,
            MissionCompletionReason completionReason,
            GameRoot game,
            List<IMissionParticipant> participants
        )
        {
            MissionCompletedResult result = BuildCompletedResult(
                outcome,
                completionReason,
                game,
                participants
            );
            result.CanContinue = false;
            return result;
        }

        /// <summary>
        /// Returns the default completion reason for a mission outcome.
        /// </summary>
        /// <param name="outcome">The mission outcome.</param>
        /// <returns>The default completion reason for the outcome.</returns>
        private static MissionCompletionReason GetDefaultCompletionReason(MissionOutcome outcome)
        {
            return outcome switch
            {
                MissionOutcome.Success => MissionCompletionReason.Success,
                MissionOutcome.Foiled => MissionCompletionReason.Foiled,
                _ => MissionCompletionReason.Failure,
            };
        }

        /// <summary>
        /// Improves an eligible officer's base rating after that participant succeeds.
        /// </summary>
        /// <param name="participant">The successful mission participant.</param>
        internal virtual void ImproveMissionParticipantRating(IMissionParticipant participant)
        {
            if (participant is Officer officer && participant.CanImproveMissionRating)
                officer.IncrementBaseRating(ParticipantRating);
        }

        /// <summary>
        /// Returns why the mission's current objective state prevents it from advancing.
        /// A destroyed planet ends the mission immediately. A team in transit still relies on
        /// the intelligence used to select its target until it reaches the planet.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <returns>The invalidation reason, or null while the mission may advance.</returns>
        protected virtual MissionCompletionReason? GetMissionInvalidationReason(GameRoot game)
        {
            if (GetParent() is not Planet { IsDestroyed: false })
                return MissionCompletionReason.TargetUnavailable;

            if (
                this is IEntityTargetingMission targeted
                && !IsWaitingForParticipants()
                && !targeted.HasValidTarget(game)
            )
                return MissionCompletionReason.TargetUnavailable;

            return null;
        }

        /// <summary>
        /// Applies successful mission effects.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="provider">RNG provider for any randomized effects.</param>
        /// <param name="successfulParticipant">The participant whose objective roll succeeded.</param>
        /// <returns>Results produced by the success outcome; empty by default.</returns>
        protected virtual List<GameResult> OnSuccess(
            GameRoot game,
            IRandomNumberProvider provider,
            IMissionParticipant successfulParticipant
        ) => new List<GameResult>();

        /// <summary>
        /// Applies failed mission effects.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="provider">RNG provider for any randomized effects.</param>
        /// <returns>Results produced by the failed outcome; empty by default.</returns>
        protected virtual List<GameResult> OnFailed(
            GameRoot game,
            IRandomNumberProvider provider
        ) => new List<GameResult>();

        /// <summary>
        /// Returns extra movable units that must travel with participants after a successful mission.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <returns>Additional units that must accompany the mission participants.</returns>
        internal virtual IEnumerable<IMovable> GetSuccessfulReturnPassengers(GameRoot game) =>
            Enumerable.Empty<IMovable>();

        /// <summary>
        /// Returns all mission participants as children of the mission.
        /// </summary>
        /// <returns>Assigned participants currently parented to the mission.</returns>
        protected override IEnumerable<ISceneNode> EnumerateChildren() =>
            EnumerateParticipants()
                .Where(participant => participant.ParentInstanceID == InstanceID);

        /// <summary>
        /// Enumerates all primary and decoy participants without applying lifecycle visibility.
        /// </summary>
        /// <returns>All primary and decoy participants.</returns>
        private IEnumerable<ISceneNode> EnumerateParticipants()
        {
            return _mainParticipants
                .Cast<ISceneNode>()
                .Concat(_decoyParticipants.Cast<ISceneNode>());
        }

        /// <summary>
        /// Only mission participants may be moved into a mission node.
        /// </summary>
        /// <param name="child">The node to test.</param>
        /// <returns>True if child is an IMissionParticipant.</returns>
        public override bool CanAcceptChild(ISceneNode child) => child is IMissionParticipant;

        /// <summary>
        /// Adds a mission participant to its authored primary or decoy collection.
        /// </summary>
        /// <param name="child">The participant to add.</param>
        public override void AddChild(ISceneNode child)
        {
            if (child is not IMissionParticipant participant)
                return;

            if (
                !_mainParticipants.Contains(participant)
                && !_decoyParticipants.Contains(participant)
            )
                _mainParticipants.Add(participant);
        }

        /// <summary>
        /// Adds a participant to the mission's decoy team.
        /// </summary>
        /// <param name="participant">The decoy participant to add.</param>
        internal void AddDecoyParticipant(IMissionParticipant participant)
        {
            if (
                participant != null
                && !_mainParticipants.Contains(participant)
                && !_decoyParticipants.Contains(participant)
            )
                _decoyParticipants.Add(participant);
        }

        /// <summary>
        /// Removes a decoy that separated from the mission before departure.
        /// </summary>
        /// <param name="participant">The decoy to remove.</param>
        internal void RemoveDecoyParticipant(IMissionParticipant participant) =>
            _decoyParticipants.Remove(participant);

        /// <summary>
        /// Removes a participant from the mission roster independently of physical containment.
        /// </summary>
        /// <param name="participant">The participant leaving the mission.</param>
        internal void RemoveParticipant(IMissionParticipant participant)
        {
            _mainParticipants.Remove(participant);
            _decoyParticipants.Remove(participant);
        }

        /// <summary>
        /// Removes the child from participant lists (called by GameRoot.MoveNode/DetachNode).
        /// </summary>
        /// <param name="child">The node to remove from participant lists.</param>
        public override void RemoveChild(ISceneNode child)
        {
            if (child is IMissionParticipant participant)
                RemoveParticipant(participant);
        }
    }
}
