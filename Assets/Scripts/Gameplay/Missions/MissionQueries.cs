using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Evaluates mission eligibility and odds without starting or advancing missions.
    /// </summary>
    public sealed class MissionQueries
    {
        private readonly GameRoot _game;
        private readonly MissionFactory _missionFactory;
        private readonly MissionDetection _detection;
        private readonly MissionEncounterCalculator _encounters;
        private readonly Dictionary<Planet, Mission.MissionEvaluationState> _evaluationStates;
        private readonly Dictionary<
            (IMissionParticipant Participant, Planet Departure),
            IMissionParticipant
        > _participantProjections;

        /// <summary>
        /// Creates mission queries for the supplied game state.
        /// </summary>
        /// <param name="game">The game used to resolve participants and mission rules.</param>
        public MissionQueries(GameRoot game)
            : this(game, Mission.GetDetectorCommander) { }

        /// <summary>
        /// Creates mission queries using the caller's encounter-commander assessment.
        /// </summary>
        /// <param name="game">The game used to resolve participants and mission rules.</param>
        /// <param name="detectorCommander">Resolves commanders from the caller's observed state.</param>
        internal MissionQueries(GameRoot game, Func<ISceneNode, Planet, Officer> detectorCommander)
            : this(game, detectorCommander, null) { }

        /// <summary>
        /// Creates queries with caller-scoped reuse of exact encounter calculations.
        /// </summary>
        /// <param name="game">The game whose current rules are evaluated.</param>
        /// <param name="detectorCommander">Resolves observed defending commanders.</param>
        /// <param name="encounterCache">Numerical results retained only for this planning scope.</param>
        /// <param name="reuseObservedState">Whether odds requests share one unchanged observed planning scope.</param>
        internal MissionQueries(
            GameRoot game,
            Func<ISceneNode, Planet, Officer> detectorCommander,
            MissionEncounterOdds.Cache encounterCache,
            bool reuseObservedState = false
        )
        {
            _game = game;
            _missionFactory = new MissionFactory(game);
            _detection = new MissionDetection(game, detectorCommander, reuseObservedState);
            _encounters = new MissionEncounterCalculator(
                game,
                _detection,
                encounterCache,
                reuseObservedState
            );
            _evaluationStates = reuseObservedState ? new() : null;
            _participantProjections = reuseObservedState ? new() : null;
        }

        /// <summary>
        /// Returns whether the supplied context can create a mission.
        /// </summary>
        /// <param name="context">The mission context to resolve and evaluate.</param>
        /// <returns>True when the mission can be created.</returns>
        public bool CanCreateMission(MissionContext context)
        {
            return TryBuildMission(context, out _);
        }

        /// <summary>
        /// Creates a mission from a context without starting it.
        /// </summary>
        /// <param name="context">The mission context to resolve.</param>
        /// <param name="mission">The created mission when successful.</param>
        /// <returns>True when the context creates a valid mission.</returns>
        internal bool TryBuildMission(MissionContext context, out Mission mission)
        {
            MissionContext resolvedContext = ResolveMissionContext(context);
            if (resolvedContext == null)
            {
                mission = null;
                return false;
            }

            return _missionFactory.TryCreateMission(resolvedContext, out mission);
        }

        /// <summary>
        /// Assesses mission eligibility after a team has finished arriving at a common departure planet.
        /// </summary>
        /// <param name="context">The observed objective and live participant identities.</param>
        /// <param name="departure">The owned planet receiving the team.</param>
        /// <param name="mission">Receives an unstarted mission containing detached participant projections.</param>
        /// <returns>True when all participants are present or already traveling to the departure planet.</returns>
        internal bool TryCreateMissionAfterArrival(
            MissionContext context,
            Planet departure,
            out Mission mission
        )
        {
            return TryCreateProjectedDepartureMission(
                context,
                departure,
                requireArrival: true,
                out mission
            );
        }

        /// <summary>
        /// Assesses mission eligibility for a team after its proposed relocation to one departure
        /// planet, without changing the live participants.
        /// </summary>
        /// <param name="context">The observed objective and live participant identities.</param>
        /// <param name="departure">The proposed common departure planet.</param>
        /// <returns>True when the projected co-located team can create the mission.</returns>
        internal bool CanCreateMissionFromDeparture(MissionContext context, Planet departure)
        {
            return TryCreateMissionFromDeparture(context, departure, out _);
        }

        /// <summary>
        /// Creates a projected mission after relocating its complete team to one departure planet.
        /// </summary>
        /// <param name="context">The observed objective and live participant identities.</param>
        /// <param name="departure">The proposed common departure planet.</param>
        /// <param name="mission">Receives an unstarted mission containing detached participant projections.</param>
        /// <returns>True when the projected co-located team can create the mission.</returns>
        internal bool TryCreateMissionFromDeparture(
            MissionContext context,
            Planet departure,
            out Mission mission
        )
        {
            return TryCreateProjectedDepartureMission(
                context,
                departure,
                requireArrival: false,
                out mission
            );
        }

        /// <summary>
        /// Creates an unstarted forecast within the unchanged observed planning scope.
        /// Participant projections belong to this query; live assignment validation uses fresh copies.
        /// </summary>
        /// <param name="context">The observed objective and participant roles to assess.</param>
        /// <param name="departure">The proposed departure, or null for the current location.</param>
        /// <param name="requireArrival">Whether personnel must already be arriving at the departure.</param>
        /// <param name="mission">Receives the unstarted mission used only for forecasting.</param>
        /// <returns>True when the forecast passes mission creation validation.</returns>
        internal bool TryCreateForecastMission(
            MissionContext context,
            Planet departure,
            bool requireArrival,
            out Mission mission
        )
        {
            return departure == null
                ? TryBuildMission(context, out mission)
                : TryCreateProjectedDepartureMission(
                    context,
                    departure,
                    requireArrival,
                    out mission,
                    _participantProjections
                );
        }

        /// <summary>
        /// Projects mission participants onto one departure planet and validates the resulting
        /// mission without moving the live scene nodes.
        /// </summary>
        /// <param name="context">The mission context whose participants are projected.</param>
        /// <param name="departure">The common departure planet used by every projection.</param>
        /// <param name="requireArrival">Whether every live participant must already be at the departure.</param>
        /// <param name="mission">Receives the unstarted mission containing projected participants.</param>
        /// <param name="participantProjections">Optional copies retained only in an unchanged planning scope.</param>
        /// <returns>True when the projected context creates a valid mission.</returns>
        private bool TryCreateProjectedDepartureMission(
            MissionContext context,
            Planet departure,
            bool requireArrival,
            out Mission mission,
            Dictionary<
                (IMissionParticipant Participant, Planet Departure),
                IMissionParticipant
            > participantProjections = null
        )
        {
            mission = null;
            MissionContext resolved = ResolveMissionContext(context);
            if (resolved == null || departure?.GetOwnerInstanceID() != resolved.OwnerInstanceId)
                return false;
            Dictionary<IMissionParticipant, IMissionParticipant> projections = new();
            foreach (
                IMissionParticipant participant in resolved.MainParticipants.Concat(
                    resolved.DecoyParticipants
                )
            )
            {
                if (
                    participant.GetParentOfType<Planet>() == null
                    || requireArrival && participant.GetParent()?.InstanceID != departure.InstanceID
                    || participant.IsOnMission()
                    || participant is not BaseSceneNode node
                )
                    return false;
                var key = (participant, departure);
                if (
                    participantProjections == null
                    || !participantProjections.TryGetValue(key, out IMissionParticipant projection)
                )
                {
                    projection = (IMissionParticipant)node.CreateCopy();
                    projection.SetParent(departure);
                    projection.Movement = null;
                    participantProjections?.Add(key, projection);
                }
                projections[participant] = projection;
            }
            resolved.MainParticipants = resolved.MainParticipants.ConvertAll(participant =>
                projections[participant]
            );
            resolved.DecoyParticipants = resolved.DecoyParticipants.ConvertAll(participant =>
                projections[participant]
            );
            return _missionFactory.TryCreateMission(resolved, out mission);
        }

        /// <summary>
        /// Estimates mission odds after currently inbound personnel have reached their departure planet.
        /// </summary>
        /// <param name="context">The objective and participant roles to assess.</param>
        /// <param name="departure">The team's current or recorded destination planet.</param>
        /// <param name="observedDetectorSource">Supplies observed encounter defenders.</param>
        /// <param name="includePersonnelLoss">Whether to calculate personnel-loss risk.</param>
        /// <param name="minimumOverallProbability">The required success floor.</param>
        /// <returns>The projected odds, or null when the team cannot assemble at that planet.</returns>
        internal MissionOdds GetMissionOddsAfterArrival(
            MissionContext context,
            Planet departure,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            bool includePersonnelLoss,
            double minimumOverallProbability = 0
        )
        {
            return TryCreateMissionAfterArrival(context, departure, out Mission mission)
                ? GetMissionOddsCore(
                    context,
                    observedDetectorSource,
                    includePersonnelLoss,
                    minimumOverallProbability,
                    projectedMission: mission
                )
                : null;
        }

        /// <summary>
        /// Evaluates detector odds for a mission validated and created in the current synchronous query.
        /// </summary>
        /// <param name="context">The context used to create the mission.</param>
        /// <param name="mission">The mission created by this query instance for the same current context.</param>
        /// <param name="observedDetectorSource">Supplies detector candidates from the caller's observed state.</param>
        /// <param name="includePersonnelLoss">Whether to calculate detailed personnel-loss odds.</param>
        /// <param name="minimumOverallProbability">The required success floor, or zero for an unbounded evaluation.</param>
        /// <param name="reusableDecoys">Whether decoys may be reused to calculate an optimistic success bound.</param>
        /// <returns>The calculated mission odds, or null when the requested floor is unreachable.</returns>
        internal MissionOdds GetMissionOddsForValidatedMission(
            MissionContext context,
            Mission mission,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            bool includePersonnelLoss,
            double minimumOverallProbability = 0,
            bool reusableDecoys = false
        )
        {
            if (mission == null)
                throw new ArgumentNullException(nameof(mission));
            if (observedDetectorSource == null)
                throw new ArgumentNullException(nameof(observedDetectorSource));

            return GetMissionOddsCore(
                context,
                observedDetectorSource,
                includePersonnelLoss,
                minimumOverallProbability,
                reusableDecoys,
                projectedMission: mission
            );
        }

        /// <summary>
        /// Returns the mission options available for the supplied context.
        /// </summary>
        /// <param name="context">The mission context to resolve and evaluate.</param>
        /// <returns>The mission options that can be created from the resolved context.</returns>
        public List<MissionOption> GetAvailableMissionOptions(MissionContext context)
        {
            MissionContext resolvedContext = ResolveMissionContext(context);
            return resolvedContext != null
                ? _missionFactory.GetAvailableMissionOptions(resolvedContext)
                : new List<MissionOption>();
        }

        /// <summary>
        /// Calculates the objective success probability without resolving an outcome.
        /// </summary>
        /// <param name="mission">The mission whose probability rules apply.</param>
        /// <param name="participants">The participants to evaluate.</param>
        /// <returns>The chance that at least one participant succeeds if the objective is reached.</returns>
        public double GetObjectiveSuccessProbability(
            Mission mission,
            IEnumerable<IMissionParticipant> participants
        )
        {
            if (mission == null)
                throw new ArgumentNullException(nameof(mission));

            return mission.GetObjectiveSuccessProbability(participants, _game);
        }

        /// <summary>
        /// Estimates execution duration from configured mission timing and faction difficulty.
        /// </summary>
        /// <param name="missionTypeId">The mission type to estimate.</param>
        /// <param name="factionId">The faction carrying out the mission.</param>
        /// <returns>The expected ticks spent executing after the team arrives.</returns>
        public double EstimateExecutionTicks(string missionTypeId, string factionId)
        {
            GameConfig.MissionTickConfig duration =
                _game.Config.ProbabilityTables.Mission.TickRanges.GetTickConfig(missionTypeId);
            int speedIncrease = Math.Max(
                0,
                _game.GetDifficultyModifier(factionId).MissionExecutionSpeedIncreasePercent
            );
            return ((duration?.Base ?? 0) + (duration?.Spread ?? 0) / 2d)
                / (1 + speedIncrease / 100d);
        }

        /// <summary>
        /// Lists the faction's active missions in processing order.
        /// </summary>
        /// <param name="faction">The faction whose assignments to list.</param>
        /// <returns>The current assignments, or an empty list for an unknown faction.</returns>
        public IReadOnlyList<Mission> GetActiveMissions(Faction faction) =>
            GetActiveMissions(_game, faction);

        /// <summary>
        /// Returns the faction's active missions in the same order as mission processing.
        /// </summary>
        /// <param name="game">The current campaign.</param>
        /// <param name="faction">The faction whose missions to return.</param>
        /// <returns>Active missions belonging to the faction.</returns>
        internal static List<Mission> GetActiveMissions(GameRoot game, Faction faction)
        {
            if (game == null || faction == null)
                return new List<Mission>();

            return game.GetSceneNodesByType<Mission>()
                .Where(mission => mission.GetOwnerInstanceID() == faction.InstanceID)
                .ToList();
        }

        /// <summary>
        /// Estimates a mission's visible objective-roll and foiling chances without resolving an
        /// outcome. Hidden betrayal and state changes produced during uprising resolution are
        /// intentionally excluded.
        /// </summary>
        /// <param name="context">The participants, observed destination and observed objective.</param>
        /// <param name="getObservedPlanet">Looks up observed departure planets. Unknown origins contribute no defenders.</param>
        /// <param name="includePersonnelLoss">Whether to calculate personnel-loss risk.</param>
        /// <returns>The complete mission odds, or null when the request cannot create a mission.</returns>
        public MissionOdds GetDisplayedMissionOdds(
            MissionContext context,
            Func<string, Planet> getObservedPlanet = null,
            bool includePersonnelLoss = true
        )
        {
            return GetMissionOddsCore(
                context,
                MissionDetection.CreateObservedDetectorSource(
                    context?.Location as Planet,
                    getObservedPlanet
                ),
                includePersonnelLoss,
                useDisplayedObjectiveProbability: true
            );
        }

        /// <summary>
        /// Estimates the objective and foiling chances used to compare mission alternatives.
        /// </summary>
        /// <param name="context">The mission configuration to evaluate.</param>
        /// <returns>
        /// The operational mission odds with personnel loss left at zero, or null when the request
        /// cannot create a mission.
        /// </returns>
        internal MissionOdds GetOperationalMissionOdds(MissionContext context)
        {
            return GetMissionOddsCore(context, null, false);
        }

        /// <summary>
        /// Estimates mission odds from detector snapshots supplied for every encounter planet.
        /// </summary>
        /// <param name="context">The mission configuration to evaluate.</param>
        /// <param name="observedDetectorSource">
        /// Supplies detector candidates from the caller's observed state for a planet.
        /// </param>
        /// <param name="includePersonnelLoss">Whether to calculate personnel-loss risk.</param>
        /// <param name="evaluationState">Optional turn-scoped objective assessment.</param>
        /// <returns>The complete mission odds, or null when the request cannot create a mission.</returns>
        internal MissionOdds GetMissionOdds(
            MissionContext context,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            bool includePersonnelLoss = true,
            Mission.MissionEvaluationState evaluationState = null
        )
        {
            if (observedDetectorSource == null)
                throw new ArgumentNullException(nameof(observedDetectorSource));

            return GetMissionOddsCore(
                context,
                observedDetectorSource,
                includePersonnelLoss,
                evaluationState: evaluationState
            );
        }

        /// <summary>
        /// Estimates objective and foiling chances from detector snapshots for every encounter planet.
        /// </summary>
        /// <param name="context">The mission configuration to evaluate.</param>
        /// <param name="observedDetectorSource">Supplies observed detector candidates by planet.</param>
        /// <returns>The operational mission odds, or null when the request cannot create a mission.</returns>
        internal MissionOdds GetOperationalMissionOdds(
            MissionContext context,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource
        )
        {
            if (observedDetectorSource == null)
                throw new ArgumentNullException(nameof(observedDetectorSource));

            return GetMissionOddsCore(context, observedDetectorSource, false);
        }

        /// <summary>
        /// Returns exact operational odds only when the team's success floor remains reachable.
        /// </summary>
        /// <param name="context">The team and objective to evaluate.</param>
        /// <param name="observedDetectorSource">The caller's observed encounter defenders.</param>
        /// <param name="minimumOverallProbability">The required overall success percentage.</param>
        /// <param name="odds">The complete operational odds when the team meets the floor.</param>
        /// <returns>True when the team meets the floor; otherwise false without partial odds.</returns>
        internal bool TryGetOperationalMissionOdds(
            MissionContext context,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            double minimumOverallProbability,
            out MissionOdds odds
        )
        {
            odds = GetMissionOddsCore(
                context,
                observedDetectorSource,
                false,
                minimumOverallProbability
            );
            if (odds != null && odds.OverallSuccessProbability >= minimumOverallProbability)
                return true;
            odds = null;
            return false;
        }

        /// <summary>
        /// Bounds success by allowing the best present decoy to divert every defender without exhaustion.
        /// </summary>
        /// <param name="context">The fixed primary team and complete candidate-decoy pool.</param>
        /// <param name="observedDetectorSource">The observed encounter defenders.</param>
        /// <param name="minimumOverallProbability">The floor below which evaluation may stop.</param>
        /// <param name="departure">Optional assembly planet for personnel already traveling there.</param>
        /// <returns>The optimistic success percentage, or null when even that bound misses the floor.</returns>
        internal double? GetMissionSuccessUpperBound(
            MissionContext context,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            double minimumOverallProbability,
            Planet departure = null
        )
        {
            Mission projectedMission = null;
            if (
                departure != null
                && !TryCreateMissionAfterArrival(context, departure, out projectedMission)
            )
                return null;
            return GetMissionOddsCore(
                context,
                observedDetectorSource,
                false,
                minimumOverallProbability,
                true,
                projectedMission: projectedMission
            )?.OverallSuccessProbability;
        }

        /// <summary>
        /// Calculates objective and encounter odds without mutating the mission or its participants.
        /// </summary>
        /// <param name="context">The mission configuration to evaluate.</param>
        /// <param name="observedDetectorSource">
        /// Optional source of detector candidates from the caller's observed state.
        /// </param>
        /// <param name="includePersonnelLoss">
        /// Whether to retain the additional encounter history required for personnel-loss odds.
        /// </param>
        /// <param name="minimumOverallProbability">The required success floor, or zero for an unbounded query.</param>
        /// <param name="reusableDecoys">Whether to calculate an optimistic bound rather than actual odds.</param>
        /// <param name="evaluationState">Optional turn-scoped objective assessment.</param>
        /// <param name="projectedMission">Optional validated mission using detached arrival-time personnel projections.</param>
        /// <param name="useDisplayedObjectiveProbability">Whether to report the player-visible objective roll instead of complete resolution odds.</param>
        /// <returns>The complete mission odds, or null when the request cannot create a mission.</returns>
        private MissionOdds GetMissionOddsCore(
            MissionContext context,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            bool includePersonnelLoss,
            double minimumOverallProbability = 0,
            bool reusableDecoys = false,
            Mission.MissionEvaluationState evaluationState = null,
            Mission projectedMission = null,
            bool useDisplayedObjectiveProbability = false
        )
        {
            using var evaluation = _detection.BeginEvaluation();
            Mission mission = projectedMission;
            if (mission == null && !TryBuildMission(context, out mission))
                return null;

            // Creation has already validated every member's active state for this synchronous evaluation.
            IReadOnlyList<IMissionParticipant> mainParticipants = mission.GetMainParticipants(
                includeDisabled: true
            );
            if (
                evaluationState == null
                && _evaluationStates != null
                && context.Location is Planet observedPlanet
            )
            {
                if (!_evaluationStates.TryGetValue(observedPlanet, out evaluationState))
                {
                    evaluationState = new Mission.MissionEvaluationState(_game, observedPlanet);
                    _evaluationStates.Add(observedPlanet, evaluationState);
                }
            }
            double objectiveSuccessProbability = useDisplayedObjectiveProbability
                ? mission.GetDisplayedObjectiveSuccessProbability(
                    mainParticipants,
                    _game,
                    context.Location as Planet,
                    context.SelectedTarget,
                    evaluationState
                )
                : mission.GetObjectiveSuccessProbability(
                    mainParticipants,
                    _game,
                    context.Location as Planet,
                    context.SelectedTarget,
                    evaluationState
                );
            if (objectiveSuccessProbability < minimumOverallProbability)
                return null;
            IReadOnlyList<IMissionParticipant> decoyParticipants = mission.GetDecoyParticipants(
                includeDisabled: true
            );
            observedDetectorSource ??= MissionDetection.CreateObservedDetectorSource(
                context.Location as Planet,
                null
            );
            double foilProbability;
            double personnelLossProbability;
            if (includePersonnelLoss)
            {
                (foilProbability, personnelLossProbability) = _encounters.EstimateEncounterOdds(
                    mission,
                    context.Location as Planet,
                    context.SelectedTarget ?? context.Location,
                    observedDetectorSource,
                    mainParticipants,
                    decoyParticipants
                );
            }
            else
            {
                double? estimatedFoil = _encounters.EstimateFoilProbability(
                    mission,
                    context.Location as Planet,
                    context.SelectedTarget ?? context.Location,
                    observedDetectorSource,
                    minimumOverallProbability,
                    objectiveSuccessProbability,
                    reusableDecoys,
                    mainParticipants,
                    decoyParticipants
                );
                if (!estimatedFoil.HasValue)
                    return null;
                foilProbability = estimatedFoil.Value;
                personnelLossProbability = 0;
            }
            return new MissionOdds(
                objectiveSuccessProbability,
                foilProbability,
                personnelLossProbability
            );
        }

        /// <summary>
        /// Resolves mission participants while preserving the caller's observed target state.
        /// </summary>
        /// <param name="context">The mission context to resolve.</param>
        /// <returns>The resolved mission context, or null when any required object is missing.</returns>
        private MissionContext ResolveMissionContext(MissionContext context)
        {
            if (
                context == null
                || context.MainParticipants == null
                || context.MainParticipants.Count == 0
                || context.Location == null
            )
                return null;

            List<IMissionParticipant> mainParticipants = ResolveMissionParticipants(
                context.MainParticipants
            );
            List<IMissionParticipant> decoyParticipants = ResolveMissionParticipants(
                context.DecoyParticipants ?? new List<IMissionParticipant>()
            );

            if (mainParticipants == null || decoyParticipants == null)
                return null;

            return new MissionContext
            {
                Game = _game,
                MissionTypeID = context.MissionTypeID,
                OwnerInstanceId = mainParticipants[0].GetOwnerInstanceID(),
                Location = context.Location,
                SelectedTarget = context.SelectedTarget,
                MainParticipants = mainParticipants,
                DecoyParticipants = decoyParticipants,
                Discipline = context.Discipline,
                IsRepeating = context.IsRepeating,
            };
        }

        /// <summary>
        /// Resolves mission participants to their live scene graph instances.
        /// </summary>
        /// <param name="participants">The participant references to resolve.</param>
        /// <returns>Resolved participants, or null if any participant cannot be resolved.</returns>
        private List<IMissionParticipant> ResolveMissionParticipants(
            List<IMissionParticipant> participants
        )
        {
            List<IMissionParticipant> resolvedParticipants = new List<IMissionParticipant>();

            foreach (IMissionParticipant participant in participants)
            {
                ISceneNode node = participant;
                IMissionParticipant resolvedParticipant =
                    ResolveSceneNode(node) as IMissionParticipant;
                if (resolvedParticipant == null)
                    return null;

                resolvedParticipants.Add(resolvedParticipant);
            }

            return resolvedParticipants;
        }

        /// <summary>
        /// Resolves a scene node reference to its live scene graph instance.
        /// </summary>
        /// <param name="node">The scene node reference to resolve.</param>
        /// <returns>The live scene node, or null if it cannot be resolved.</returns>
        internal ISceneNode ResolveSceneNode(ISceneNode node)
        {
            if (node == null)
                return null;

            return _game.GetSceneNodeByInstanceID<ISceneNode>(node.InstanceID);
        }

        /// <summary>
        /// Returns one detector's configured chance to foil a mission.
        /// </summary>
        /// <param name="mission">The mission attempting to remain undetected.</param>
        /// <param name="detector">The hostile detector.</param>
        /// <returns>The foiling percentage.</returns>
        internal double GetFoilProbability(Mission mission, ISceneNode detector) =>
            _detection.GetFoilProbability(mission, detector);

        /// <summary>
        /// Returns the probability that one decoy diverts one detector.
        /// </summary>
        /// <param name="mission">The mission assigning the decoy.</param>
        /// <param name="decoy">The decoy participant to evaluate.</param>
        /// <param name="detector">The detector being diverted.</param>
        /// <param name="encounterPlanet">The planet where the encounter occurs.</param>
        /// <returns>The decoy success probability.</returns>
        internal int GetDecoyProbability(
            Mission mission,
            IMissionParticipant decoy,
            ISceneNode detector,
            Planet encounterPlanet = null
        ) => _detection.GetDecoyProbability(mission, decoy, detector, encounterPlanet);

        /// <summary>
        /// Combines difficulty with the average foil-chance adjustment of the primary officers.
        /// </summary>
        /// <param name="mission">The mission receiving the adjustments.</param>
        /// <param name="participants">The primary participants taking the foil check.</param>
        /// <returns>The signed flat and relative adjustments to the foil chance.</returns>
        internal (double Points, double Percent) GetFoilChanceModifier(
            Mission mission,
            IReadOnlyList<IMissionParticipant> participants
        ) => _detection.GetFoilChanceModifier(mission, participants);

        /// <summary>
        /// Returns one detector's configured chance to foil a mission using a resolved adjustment.
        /// </summary>
        /// <param name="mission">The mission attempting to remain undetected.</param>
        /// <param name="detector">The hostile detector.</param>
        /// <param name="foilChanceModifier">The flat and relative chance adjustments.</param>
        /// <param name="participants">The primary team present at this encounter.</param>
        /// <param name="encounterPlanet">The planet where the encounter occurs.</param>
        /// <returns>The adjusted foiling percentage.</returns>
        internal double GetFoilProbability(
            Mission mission,
            ISceneNode detector,
            (double Points, double Percent) foilChanceModifier,
            IReadOnlyList<IMissionParticipant> participants = null,
            Planet encounterPlanet = null
        ) =>
            _detection.GetFoilProbability(
                mission,
                detector,
                foilChanceModifier,
                participants,
                encounterPlanet
            );

        /// <summary>
        /// Returns hostile detector units for a mission lifecycle checkpoint.
        /// </summary>
        /// <param name="mission">The mission being checked for detection.</param>
        /// <param name="planet">The planet where the mission is operating.</param>
        /// <param name="phase">The mission lifecycle checkpoint being evaluated.</param>
        /// <param name="scope">The Force encounter scope using these same location facts.</param>
        /// <returns>The ordered detector units.</returns>
        internal List<ISceneNode> GetDetectors(
            Mission mission,
            Planet planet,
            MissionEncounterPhase phase,
            out MissionForceEncounterScope scope
        ) => _detection.GetDetectors(mission, planet, phase, out scope);

        /// <summary>
        /// Returns the configured evasion probability for a confronted participant.
        /// </summary>
        /// <param name="participant">The participant attempting to evade capture.</param>
        /// <param name="defenderCombat">The defending commander's effective Combat rating.</param>
        /// <returns>The configured evasion probability.</returns>
        internal double GetEvasionProbability(
            IMissionParticipant participant,
            int defenderCombat
        ) => _detection.GetEvasionProbability(participant, defenderCombat);
    }
}
