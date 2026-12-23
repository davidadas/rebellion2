using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Mathematics;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Evaluates mission eligibility and odds without starting or advancing missions.
    /// </summary>
    public sealed class MissionQueries
    {
        internal static readonly IReadOnlyList<MissionEncounterPhase> DepartureEncounterPhases =
            new[] { MissionEncounterPhase.DepartureStart, MissionEncounterPhase.DepartureComplete };

        private static readonly MissionEncounterPhase[] _unprotectedPhases =
        {
            MissionEncounterPhase.DepartureStart,
            MissionEncounterPhase.DepartureComplete,
            MissionEncounterPhase.Arrival,
            MissionEncounterPhase.PreObjective,
        };
        private readonly GameRoot _game;
        private readonly MissionFactory _missionFactory;
        private readonly Func<ISceneNode, Planet, Officer> _detectorCommander;
        private readonly MissionEncounterOdds.Cache _encounterCache;
        private readonly bool _reuseObservedState;
        private readonly Dictionary<Planet, Mission.MissionEvaluationState> _evaluationStates;
        private readonly Dictionary<
            (IMissionParticipant Participant, Planet Departure),
            IMissionParticipant
        > _participantProjections;
        private readonly Dictionary<IReadOnlyList<ISceneNode>, bool> _encounterNeedsFallback;
        private readonly Dictionary<
            (
                IReadOnlyList<ISceneNode> Detectors,
                Planet Planet,
                int Score,
                (double Points, double Percent) Modifier,
                double Incoming,
                double Minimum,
                double Objective
            ),
            Dictionary<BigInteger, double>
        > _noDecoyEncounters;
        private Dictionary<
            (Dictionary<int, int> Table, int Score, int Default),
            int
        > _probabilityLookups;
        private Dictionary<
            (ISceneNode Detector, Planet Planet),
            (Officer Commander, int Detection, bool Orbital)
        > _encounterDefenders;
        private Dictionary<(ISceneNode Scope, Type Type, string Owner), Officer> _commanders;
        private Dictionary<
            (Dictionary<int, int> Table, int Score, int Default),
            int
        > _probabilityLookupBuffer;
        private Dictionary<
            (ISceneNode Detector, Planet Planet),
            (Officer Commander, int Detection, bool Orbital)
        > _encounterDefenderBuffer;
        private Dictionary<(ISceneNode Scope, Type Type, string Owner), Officer> _commanderBuffer;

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
            _detectorCommander =
                detectorCommander ?? throw new ArgumentNullException(nameof(detectorCommander));
            _encounterCache = encounterCache;
            _reuseObservedState = reuseObservedState;
            _noDecoyEncounters = reuseObservedState ? new() : null;
            _evaluationStates = reuseObservedState ? new() : null;
            _participantProjections = reuseObservedState ? new() : null;
            _encounterNeedsFallback = reuseObservedState ? new() : null;
        }

        /// <summary>
        /// Returns whether the supplied context can create a mission.
        /// </summary>
        /// <param name="context">The mission context to resolve and evaluate.</param>
        /// <returns>True when the mission can be created.</returns>
        public bool CanCreateMission(MissionContext context)
        {
            MissionContext resolvedContext = ResolveMissionContext(context);
            return resolvedContext != null
                && _missionFactory.TryCreateMission(resolvedContext, out _);
        }

        /// <summary>
        /// Creates a mission from a context without starting it.
        /// </summary>
        /// <param name="context">The mission context to resolve.</param>
        /// <param name="mission">The created mission when successful.</param>
        /// <returns>True when the context creates a valid mission.</returns>
        public bool TryCreateMission(MissionContext context, out Mission mission)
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
                ? TryCreateMission(context, out mission)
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
        /// Estimates a mission's visible objective-roll and foiling chances without resolving an
        /// outcome. Hidden betrayal and state changes produced during uprising resolution are
        /// intentionally excluded. Foiling uses the caller's observed destination state.
        /// </summary>
        /// <param name="context">The mission configuration to evaluate.</param>
        /// <param name="observedDetectors">
        /// Optional detector snapshot already filtered for the mission owner.
        /// </param>
        /// <param name="includePersonnelLoss">Whether to calculate personnel-loss risk.</param>
        /// <returns>The complete mission odds, or null when the request cannot create a mission.</returns>
        public MissionOdds GetMissionOdds(
            MissionContext context,
            IReadOnlyList<ISceneNode> observedDetectors = null,
            bool includePersonnelLoss = true
        )
        {
            Planet target = context?.Location as Planet;
            return GetMissionOddsCore(
                context,
                observedDetectors == null
                    ? null
                    : (mission, planet, phase, objective) =>
                        planet?.InstanceID == target?.InstanceID
                            ? FilterEncounterDetectors(
                                mission,
                                planet,
                                phase,
                                objective,
                                observedDetectors
                            )
                            : Array.Empty<ISceneNode>(),
                includePersonnelLoss,
                useDisplayedObjectiveProbability: true
            );
        }

        /// <summary>
        /// Estimates displayed odds using only the player's observed planets at every checkpoint.
        /// </summary>
        /// <param name="context">The mission configuration with an observed destination and target.</param>
        /// <param name="getObservedPlanet">Resolves a planet from the player's current view; missing planets contribute no known defenders.</param>
        /// <param name="includePersonnelLoss">Whether to calculate personnel-loss risk.</param>
        /// <returns>The displayed odds, or null when the request cannot create a mission.</returns>
        public MissionOdds GetPlayerMissionOdds(
            MissionContext context,
            Func<string, Planet> getObservedPlanet,
            bool includePersonnelLoss = true
        )
        {
            if (getObservedPlanet == null)
                throw new ArgumentNullException(nameof(getObservedPlanet));

            Planet target = context?.Location as Planet;
            return GetMissionOddsCore(
                context,
                (mission, planet, phase, objective) =>
                {
                    Planet observed =
                        planet?.InstanceID == target?.InstanceID
                            ? target
                            : getObservedPlanet(planet?.InstanceID);
                    return observed == null
                        ? Array.Empty<ISceneNode>()
                        : FilterEncounterDetectors(
                            mission,
                            observed,
                            phase,
                            objective,
                            GetDetectorCandidates(observed)
                        );
                },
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
            var previousLookups = _probabilityLookups;
            var previousDefenders = _encounterDefenders;
            var previousCommanders = _commanders;
            var probabilityLookups = _probabilityLookupBuffer ?? new();
            _probabilityLookupBuffer = null;
            _probabilityLookups = probabilityLookups;
            var encounterDefenders = _encounterDefenderBuffer ?? new();
            _encounterDefenderBuffer = null;
            _encounterDefenders = encounterDefenders;
            var commanders = _commanderBuffer ?? new();
            _commanderBuffer = null;
            _commanders = commanders;
            try
            {
                Mission mission = projectedMission;
                if (mission == null && !TryCreateMission(context, out mission))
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
                double foilProbability;
                double personnelLossProbability;
                if (includePersonnelLoss)
                {
                    (foilProbability, personnelLossProbability) = EstimateEncounterOdds(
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
                    double? estimatedFoil = EstimateFoilProbability(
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
            finally
            {
                _probabilityLookups = previousLookups;
                _encounterDefenders = previousDefenders;
                _commanders = previousCommanders;
                if (!_reuseObservedState)
                {
                    probabilityLookups.Clear();
                    encounterDefenders.Clear();
                    commanders.Clear();
                }
                _probabilityLookupBuffer ??= probabilityLookups;
                _encounterDefenderBuffer ??= encounterDefenders;
                _commanderBuffer ??= commanders;
            }
        }

        /// <summary>
        /// Estimates cumulative foil probability without retaining defender-history states.
        /// </summary>
        /// <param name="mission">The unstarted mission to evaluate.</param>
        /// <param name="target">The mission destination.</param>
        /// <param name="objective">The observed objective whose container determines detector scope.</param>
        /// <param name="observedDetectorSource">Optional observed detector candidates by planet.</param>
        /// <param name="minimumOverallProbability">The required success percentage, or zero for an unbounded query.</param>
        /// <param name="objectiveSuccessProbability">The team's objective success percentage.</param>
        /// <param name="reusableDecoys">Whether decoys may be reused to calculate an optimistic bound.</param>
        /// <param name="mainParticipants">The active primary roster captured for this synchronous evaluation.</param>
        /// <param name="allDecoys">The active decoy roster captured for this synchronous evaluation.</param>
        /// <returns>The cumulative foil percentage, or null when the requested floor is unreachable.</returns>
        private double? EstimateFoilProbability(
            Mission mission,
            Planet target,
            ISceneNode objective,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            double minimumOverallProbability,
            double objectiveSuccessProbability,
            bool reusableDecoys,
            IReadOnlyList<IMissionParticipant> mainParticipants,
            IReadOnlyList<IMissionParticipant> allDecoys
        )
        {
            if (mission == null || target == null)
                return 0;
            if (!reusableDecoys && allDecoys.Count == 0 && mainParticipants.Count == 1)
                return EstimateSoloFoilProbability(
                    mission,
                    target,
                    objective,
                    observedDetectorSource,
                    minimumOverallProbability,
                    objectiveSuccessProbability,
                    mainParticipants
                );

            double reusableSurvival = 1d;
            Dictionary<BigInteger, double> survivingByDecoyPool = null;
            if (!reusableDecoys)
            {
                BigInteger availableDecoys =
                    allDecoys.Count == 0
                        ? BigInteger.Zero
                        : (BigInteger.One << allDecoys.Count) - BigInteger.One;
                survivingByDecoyPool = new Dictionary<BigInteger, double>
                {
                    { availableDecoys, 1d },
                };
            }

            List<Planet> origins = new List<Planet>();
            HashSet<Planet> seenOrigins = new HashSet<Planet>();
            AddMissionOrigins(mainParticipants, seenOrigins, origins);
            AddMissionOrigins(allDecoys, seenOrigins, origins);
            foreach (Planet origin in origins)
            {
                foreach (MissionEncounterPhase phase in DepartureEncounterPhases)
                {
                    List<IMissionParticipant> departingParticipants = new();
                    foreach (IMissionParticipant participant in mainParticipants)
                    {
                        if (IsAtDepartureCheckpoint(participant, origin, phase))
                            departingParticipants.Add(participant);
                    }
                    if (
                        !ApplyFoilEncounterOdds(
                            mission,
                            origin,
                            objective,
                            phase,
                            departingParticipants,
                            allDecoys,
                            GetDepartureDecoyIndexes(allDecoys, origin, phase),
                            observedDetectorSource,
                            ref survivingByDecoyPool,
                            ref reusableSurvival,
                            minimumOverallProbability,
                            objectiveSuccessProbability,
                            reusableDecoys
                        )
                    )
                        return null;
                }
            }

            IReadOnlyList<int> allDecoyIndexes = Enumerable.Range(0, allDecoys.Count).ToList();
            if (
                !ApplyFoilEncounterOdds(
                    mission,
                    target,
                    objective,
                    MissionEncounterPhase.Arrival,
                    mainParticipants,
                    allDecoys,
                    allDecoyIndexes,
                    observedDetectorSource,
                    ref survivingByDecoyPool,
                    ref reusableSurvival,
                    minimumOverallProbability,
                    objectiveSuccessProbability,
                    reusableDecoys
                )
            )
                return null;
            if (
                !ApplyFoilEncounterOdds(
                    mission,
                    target,
                    objective,
                    MissionEncounterPhase.PreObjective,
                    mainParticipants,
                    allDecoys,
                    allDecoyIndexes,
                    observedDetectorSource,
                    ref survivingByDecoyPool,
                    ref reusableSurvival,
                    minimumOverallProbability,
                    objectiveSuccessProbability,
                    reusableDecoys
                )
            )
                return null;

            double survivalProbability;
            if (reusableDecoys)
            {
                survivalProbability = 0d;
                survivalProbability += reusableSurvival;
            }
            else
                survivalProbability = survivingByDecoyPool.Values.Sum();
            return Math.Clamp((1d - survivalProbability) * 100d, 0, 100);
        }

        /// <summary>
        /// Appends first-seen participant origins while preserving the complete roster's order.
        /// </summary>
        /// <param name="participants">The ordered, non-null validated roster whose origins are inspected.</param>
        /// <param name="seenOrigins">The origins already found in this evaluation.</param>
        /// <param name="origins">The distinct, ordered origins collected so far.</param>
        private static void AddMissionOrigins(
            IReadOnlyList<IMissionParticipant> participants,
            HashSet<Planet> seenOrigins,
            List<Planet> origins
        )
        {
            foreach (IMissionParticipant participant in participants)
            {
                Planet origin = participant.GetParentOfType<Planet>();
                if (origin != null && seenOrigins.Add(origin))
                    origins.Add(origin);
            }
        }

        /// <summary>
        /// Advances exact no-foil probability through one encounter checkpoint.
        /// </summary>
        /// <param name="mission">The mission being estimated.</param>
        /// <param name="planet">The encounter planet.</param>
        /// <param name="objective">The observed mission objective.</param>
        /// <param name="phase">The encounter checkpoint.</param>
        /// <param name="mainParticipants">The primary participants present.</param>
        /// <param name="allDecoys">Every decoy assigned to the mission.</param>
        /// <param name="encounterDecoyIndexes">Indexes of decoys present at this encounter.</param>
        /// <param name="observedDetectorSource">Optional observed detector candidates by planet.</param>
        /// <param name="survivingByDecoyPool">No-foil probability by available decoy pool.</param>
        /// <param name="reusableSurvival">The surviving probability when decoys remain available after every encounter.</param>
        /// <param name="minimumOverallProbability">The required overall success percentage.</param>
        /// <param name="objectiveSuccessProbability">The team's objective success percentage.</param>
        /// <param name="reusableDecoys">Whether decoys may be reused to calculate an optimistic bound.</param>
        /// <returns>True when the required floor remains reachable.</returns>
        private bool ApplyFoilEncounterOdds(
            Mission mission,
            Planet planet,
            ISceneNode objective,
            MissionEncounterPhase phase,
            IReadOnlyList<IMissionParticipant> mainParticipants,
            IReadOnlyList<IMissionParticipant> allDecoys,
            IReadOnlyList<int> encounterDecoyIndexes,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            ref Dictionary<BigInteger, double> survivingByDecoyPool,
            ref double reusableSurvival,
            double minimumOverallProbability = 0,
            double objectiveSuccessProbability = 100,
            bool reusableDecoys = false
        )
        {
            if (!reusableDecoys && survivingByDecoyPool.Count == 0)
                return minimumOverallProbability <= 0;
            if (mainParticipants.Count == 0)
                return true;

            IReadOnlyList<ISceneNode> detectors = GetEncounterDetectors(
                mission,
                planet,
                phase,
                objective,
                observedDetectorSource
            );
            if (detectors.Count == 0)
                return true;

            int participantScore = GetFoilParticipantScore(mainParticipants);
            if (reusableDecoys)
            {
                double incoming = 0d;
                incoming += reusableSurvival;
                double survival = 1d;
                var modifier = GetFoilChanceModifier(mission, mainParticipants);
                IMissionParticipant[] distinctDecoys = GetFirstDecoysByEspionage(
                    allDecoys,
                    encounterDecoyIndexes
                );
                foreach (ISceneNode detector in detectors)
                {
                    Planet defenderPlanet = detector.GetParentOfType<Planet>() ?? planet;
                    (Officer Commander, int Detection, bool Orbital)? defender = null;
                    double diversion = 0;
                    foreach (IMissionParticipant decoy in distinctDecoys)
                    {
                        int probability;
                        if (defender.HasValue)
                        {
                            probability = GetDecoyProbability(
                                mission,
                                decoy,
                                detector,
                                defender.Value
                            );
                        }
                        else
                        {
                            probability = GetDecoyProbability(
                                mission,
                                decoy,
                                detector,
                                defenderPlanet,
                                out defender
                            );
                        }
                        diversion = Math.Max(diversion, Math.Clamp(probability / 100d, 0, 1));
                    }
                    var foilDefender = defender ?? GetEncounterDefender(detector, defenderPlanet);
                    double unfoiled =
                        1d
                        - Math.Clamp(
                            GetFoilProbabilityForScore(foilDefender, modifier, participantScore)
                                / 100d,
                            0,
                            1
                        );
                    survival *= diversion + (1d - diversion) * unfoiled;
                    if (
                        MissionOdds.CalculateOverallSuccessProbability(
                            objectiveSuccessProbability,
                            (1d - incoming * survival) * 100d
                        ) < minimumOverallProbability
                    )
                        return false;
                }
                reusableSurvival *= survival;
                return true;
            }

            if ((BigInteger.One << encounterDecoyIndexes.Count) <= detectors.Count + 1)
            {
                survivingByDecoyPool = AccumulateFoilEncounterOdds(
                    mission,
                    planet,
                    mainParticipants,
                    allDecoys,
                    encounterDecoyIndexes,
                    detectors,
                    survivingByDecoyPool,
                    minimumOverallProbability,
                    objectiveSuccessProbability
                );
                return survivingByDecoyPool != null;
            }

            var foilChanceModifier = GetFoilChanceModifier(mission, mainParticipants);
            double[] foilSurvivalProbabilities = new double[detectors.Count];
            double[,] diversionProbabilities = new double[allDecoys.Count, detectors.Count];
            for (int detectorIndex = 0; detectorIndex < detectors.Count; detectorIndex++)
            {
                ISceneNode detector = detectors[detectorIndex];
                Planet defenderPlanet = detector.GetParentOfType<Planet>() ?? planet;
                var defender = GetEncounterDefender(detector, defenderPlanet);
                foilSurvivalProbabilities[detectorIndex] =
                    1d
                    - Math.Clamp(
                        GetFoilProbabilityForScore(defender, foilChanceModifier, participantScore)
                            / 100d,
                        0,
                        1
                    );
                foreach (int decoyIndex in encounterDecoyIndexes)
                {
                    diversionProbabilities[decoyIndex, detectorIndex] = Math.Clamp(
                        GetDecoyProbability(mission, allDecoys[decoyIndex], detector, defender)
                            / 100d,
                        0,
                        1
                    );
                }
            }

            for (int detectorIndex = 0; detectorIndex < detectors.Count; detectorIndex++)
            {
                Dictionary<BigInteger, double> nextStates = new Dictionary<BigInteger, double>();
                foreach ((BigInteger decoyPool, double probability) in survivingByDecoyPool)
                {
                    int selectableDecoyCount = 0;
                    foreach (int decoyIndex in encounterDecoyIndexes)
                    {
                        if (IsBitSet(decoyPool, decoyIndex))
                            selectableDecoyCount++;
                    }

                    if (selectableDecoyCount == 0)
                    {
                        AddProbability(
                            nextStates,
                            decoyPool,
                            probability * foilSurvivalProbabilities[detectorIndex]
                        );
                        continue;
                    }

                    double selectedProbability = probability / selectableDecoyCount;
                    foreach (int decoyIndex in encounterDecoyIndexes)
                    {
                        if (!IsBitSet(decoyPool, decoyIndex))
                            continue;

                        double diversionProbability = diversionProbabilities[
                            decoyIndex,
                            detectorIndex
                        ];
                        AddProbability(
                            nextStates,
                            decoyPool,
                            selectedProbability * diversionProbability
                        );
                        AddProbability(
                            nextStates,
                            ClearBit(decoyPool, decoyIndex),
                            selectedProbability
                                * (1d - diversionProbability)
                                * foilSurvivalProbabilities[detectorIndex]
                        );
                    }
                }

                survivingByDecoyPool = nextStates;
                if (
                    minimumOverallProbability > 0
                    && MissionOdds.CalculateOverallSuccessProbability(
                        objectiveSuccessProbability,
                        (1d - nextStates.Values.Sum()) * 100d
                    ) < minimumOverallProbability
                )
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Evaluates a single unprotected participant using scalar survival between checkpoints.
        /// </summary>
        /// <param name="mission">The validated unstarted mission.</param>
        /// <param name="target">The mission destination.</param>
        /// <param name="objective">The observed objective used to select detector scope.</param>
        /// <param name="observedDetectorSource">An optional source of observed defenders.</param>
        /// <param name="minimumOverallProbability">The required success percentage.</param>
        /// <param name="objectiveSuccessProbability">The objective success percentage.</param>
        /// <param name="participants">The single validated primary participant.</param>
        /// <returns>The cumulative foil percentage, or null when the success floor cannot be met.</returns>
        private double? EstimateSoloFoilProbability(
            Mission mission,
            Planet target,
            ISceneNode objective,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            double minimumOverallProbability,
            double objectiveSuccessProbability,
            IReadOnlyList<IMissionParticipant> participants
        )
        {
            Planet origin = participants[0].GetParentOfType<Planet>();
            double probability = 1d;
            foreach (MissionEncounterPhase phase in _unprotectedPhases)
            {
                if (
                    phase == MissionEncounterPhase.DepartureStart
                    && !IsAtDepartureCheckpoint(participants[0], origin, phase)
                )
                    continue;
                if (probability <= 0)
                {
                    if (minimumOverallProbability <= 0)
                        continue;
                    return null;
                }
                Planet planet = phase
                    is MissionEncounterPhase.DepartureStart
                        or MissionEncounterPhase.DepartureComplete
                    ? origin
                    : target;
                IReadOnlyList<ISceneNode> detectors = GetEncounterDetectors(
                    mission,
                    planet,
                    phase,
                    objective,
                    observedDetectorSource
                );
                if (detectors.Count == 0)
                    continue;
                Dictionary<BigInteger, double> surviving = AccumulateUnprotectedEncounterOdds(
                    mission,
                    planet,
                    participants,
                    detectors,
                    probability,
                    minimumOverallProbability,
                    objectiveSuccessProbability
                );
                if (surviving == null)
                    return null;
                surviving.TryGetValue(BigInteger.Zero, out probability);
            }
            return Math.Clamp((1d - probability) * 100d, 0, 100);
        }

        /// <summary>
        /// Advances unprotected survival in detector order without introducing decoy states.
        /// </summary>
        /// <param name="mission">The mission whose foil modifier applies.</param>
        /// <param name="encounterPlanet">The fallback planet for detached defenders.</param>
        /// <param name="mainParticipants">The primary roster present at this checkpoint.</param>
        /// <param name="detectors">The ordered defending units.</param>
        /// <param name="incoming">The incoming survival probability.</param>
        /// <param name="minimumOverallProbability">The required success percentage.</param>
        /// <param name="objectiveSuccessProbability">The objective success percentage.</param>
        /// <returns>The surviving scalar state, or null when the success floor is unreachable.</returns>
        private Dictionary<BigInteger, double> AccumulateUnprotectedEncounterOdds(
            Mission mission,
            Planet encounterPlanet,
            IReadOnlyList<IMissionParticipant> mainParticipants,
            IReadOnlyList<ISceneNode> detectors,
            double incoming,
            double minimumOverallProbability,
            double objectiveSuccessProbability
        )
        {
            var foilChanceModifier = GetFoilChanceModifier(mission, mainParticipants);
            int participantScore = GetFoilParticipantScore(mainParticipants);
            Planet fallback = encounterPlanet;
            if (
                _encounterNeedsFallback != null
                && _encounterNeedsFallback.TryGetValue(detectors, out bool needsFallback)
                && !needsFallback
            )
                fallback = null;
            var cacheKey = (
                detectors,
                Fallback: fallback,
                participantScore,
                foilChanceModifier,
                incoming,
                minimumOverallProbability > 0 ? minimumOverallProbability : 0d,
                minimumOverallProbability > 0 ? objectiveSuccessProbability : 0d
            );
            if (
                _noDecoyEncounters != null
                && _noDecoyEncounters.TryGetValue(cacheKey, out var cached)
            )
                return cached;
            double probability = incoming;
            bool usesFallback = false;
            for (int detector = 0; detector < detectors.Count; detector++)
            {
                ISceneNode node = detectors[detector];
                Planet parent = node.GetParentOfType<Planet>();
                usesFallback |= parent == null;
                Planet planet = parent ?? encounterPlanet;
                var defender = GetEncounterDefender(node, planet);
                double survival =
                    1d
                    - Math.Clamp(
                        GetFoilProbabilityForScore(defender, foilChanceModifier, participantScore)
                            / 100d,
                        0,
                        1
                    );
                probability = probability <= 0 ? 0d : probability * survival;
                if (
                    minimumOverallProbability > 0
                    && MissionOdds.CalculateOverallSuccessProbability(
                        objectiveSuccessProbability,
                        (1d - probability) * 100d
                    ) < minimumOverallProbability
                )
                {
                    _noDecoyEncounters?.Add(cacheKey, null);
                    return null;
                }
            }
            Dictionary<BigInteger, double> undiverted = new();
            if (probability > 0)
                undiverted.Add(BigInteger.Zero, probability);
            if (_encounterNeedsFallback != null)
            {
                _encounterNeedsFallback[detectors] = usesFallback;
                if (!usesFallback)
                    cacheKey.Fallback = null;
            }
            _noDecoyEncounters?.Add(cacheKey, undiverted);
            return undiverted;
        }

        /// <summary>
        /// Accumulates encounter probabilities using compact indexes for the reachable decoy pools.
        /// </summary>
        /// <param name="mission">The mission being evaluated.</param>
        /// <param name="encounterPlanet">The fallback location for detached observed defenders.</param>
        /// <param name="mainParticipants">The primary team at this checkpoint.</param>
        /// <param name="allDecoys">The complete decoy roster.</param>
        /// <param name="encounterDecoyIndexes">The decoys present at this checkpoint.</param>
        /// <param name="detectors">The observed defending units.</param>
        /// <param name="incoming">The incoming no-foil probabilities by remaining decoys.</param>
        /// <param name="minimumOverallProbability">The required overall success percentage.</param>
        /// <param name="objectiveSuccessProbability">The team's objective success percentage.</param>
        /// <returns>The surviving probabilities, or null when the required floor is unreachable.</returns>
        private Dictionary<BigInteger, double> AccumulateFoilEncounterOdds(
            Mission mission,
            Planet encounterPlanet,
            IReadOnlyList<IMissionParticipant> mainParticipants,
            IReadOnlyList<IMissionParticipant> allDecoys,
            IReadOnlyList<int> encounterDecoyIndexes,
            IReadOnlyList<ISceneNode> detectors,
            Dictionary<BigInteger, double> incoming,
            double minimumOverallProbability,
            double objectiveSuccessProbability
        )
        {
            if (allDecoys.Count == 0)
                return AccumulateUnprotectedEncounterOdds(
                    mission,
                    encounterPlanet,
                    mainParticipants,
                    detectors,
                    incoming[BigInteger.Zero],
                    minimumOverallProbability,
                    objectiveSuccessProbability
                );
            var foilChanceModifier = GetFoilChanceModifier(mission, mainParticipants);
            int participantScore = GetFoilParticipantScore(mainParticipants);

            var (pools, remainingPools, selectableCounts) = GetDecoyPoolTransitions(
                incoming.Keys,
                allDecoys.Count,
                encounterDecoyIndexes
            );
            double[] states = new double[pools.Count];
            double[] next = new double[pools.Count];
            for (int index = 0; index < pools.Count; index++)
                incoming.TryGetValue(pools[index], out states[index]);
            double[] diversions = new double[allDecoys.Count];
            for (int detector = 0; detector < detectors.Count; detector++)
            {
                ISceneNode node = detectors[detector];
                Planet planet = node.GetParentOfType<Planet>() ?? encounterPlanet;
                var defender = GetEncounterDefender(node, planet);
                double survival =
                    1d
                    - Math.Clamp(
                        GetFoilProbabilityForScore(defender, foilChanceModifier, participantScore)
                            / 100d,
                        0,
                        1
                    );
                foreach (int decoy in encounterDecoyIndexes)
                    diversions[decoy] = Math.Clamp(
                        GetDecoyProbability(mission, allDecoys[decoy], node, defender) / 100d,
                        0,
                        1
                    );
                Array.Clear(next, 0, next.Length);
                for (int pool = 0; pool < pools.Count; pool++)
                {
                    double probability = states[pool];
                    if (probability <= 0)
                        continue;
                    int selectable = selectableCounts[pool];
                    if (selectable == 0)
                    {
                        next[pool] += probability * survival;
                        continue;
                    }
                    double selected = probability / selectable;
                    foreach (int decoy in encounterDecoyIndexes)
                    {
                        int remaining = remainingPools[pool, decoy];
                        if (remaining == pool)
                            continue;
                        double diversion = diversions[decoy];
                        next[pool] += selected * diversion;
                        next[remaining] += selected * (1d - diversion) * survival;
                    }
                }
                (states, next) = (next, states);
                if (
                    minimumOverallProbability > 0
                    && MissionOdds.CalculateOverallSuccessProbability(
                        objectiveSuccessProbability,
                        (1d - states.Sum()) * 100d
                    ) < minimumOverallProbability
                )
                {
                    return null;
                }
            }
            Dictionary<BigInteger, double> result = new();
            for (int index = 0; index < pools.Count; index++)
                if (states[index] > 0)
                    result.Add(pools[index], states[index]);
            return result;
        }

        /// <summary>
        /// Indexes reachable decoy pools and the transition caused by confronting each decoy.
        /// </summary>
        /// <param name="incoming">The initial available-decoy pools.</param>
        /// <param name="decoyCount">The complete decoy roster size.</param>
        /// <param name="encounterDecoyIndexes">The decoys that can be confronted here.</param>
        /// <returns>The indexed pools, confrontation destinations, and available-decoy counts.</returns>
        private static (
            List<BigInteger> Pools,
            int[,] Remaining,
            int[] Selectable
        ) GetDecoyPoolTransitions(
            IEnumerable<BigInteger> incoming,
            int decoyCount,
            IReadOnlyList<int> encounterDecoyIndexes
        )
        {
            List<BigInteger> pools = incoming.ToList();
            Dictionary<BigInteger, int> poolIndexes = new();
            for (int poolIndex = 0; poolIndex < pools.Count; poolIndex++)
                poolIndexes.Add(pools[poolIndex], poolIndex);
            for (int poolIndex = 0; poolIndex < pools.Count; poolIndex++)
                foreach (int index in encounterDecoyIndexes)
                {
                    BigInteger remaining = ClearBit(pools[poolIndex], index);
                    if (!poolIndexes.ContainsKey(remaining))
                    {
                        poolIndexes.Add(remaining, pools.Count);
                        pools.Add(remaining);
                    }
                }
            int[,] remainingPools = new int[pools.Count, decoyCount];
            int[] selectableCounts = new int[pools.Count];
            for (int poolIndex = 0; poolIndex < pools.Count; poolIndex++)
                foreach (int index in encounterDecoyIndexes)
                {
                    remainingPools[poolIndex, index] = poolIndexes[
                        ClearBit(pools[poolIndex], index)
                    ];
                    if (remainingPools[poolIndex, index] != poolIndex)
                        selectableCounts[poolIndex]++;
                }
            return (pools, remainingPools, selectableCounts);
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
        /// Estimates cumulative foil and personnel-loss chances across mission encounters.
        /// </summary>
        /// <param name="mission">The unstarted mission to evaluate.</param>
        /// <param name="target">The mission destination.</param>
        /// <param name="objective">The observed mission objective.</param>
        /// <param name="observedDetectorSource">
        /// Optional source of detector candidates from the caller's observed state.
        /// </param>
        /// <param name="mainParticipants">The active primary roster captured for this synchronous evaluation.</param>
        /// <param name="allDecoys">The active decoy roster captured for this synchronous evaluation.</param>
        /// <returns>The cumulative foil and personnel-loss percentages.</returns>
        private (double FoilProbability, double PersonnelLossProbability) EstimateEncounterOdds(
            Mission mission,
            Planet target,
            ISceneNode objective,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            IReadOnlyList<IMissionParticipant> mainParticipants,
            IReadOnlyList<IMissionParticipant> allDecoys
        )
        {
            if (mission == null || target == null)
                return (0, 0);

            BigInteger availableDecoys =
                allDecoys.Count == 0
                    ? BigInteger.Zero
                    : (BigInteger.One << allDecoys.Count) - BigInteger.One;
            Dictionary<
                BigInteger,
                (double Probability, double NoOfficerLossProbability)
            > survivingByDecoyPool = new() { { availableDecoys, (1d, 1d) } };
            double foilProbability = 0;
            double personnelLossProbability = 0;

            List<Planet> origins = mainParticipants
                .Concat(allDecoys)
                .Select(participant => participant.GetParentOfType<Planet>())
                .Where(planet => planet != null)
                .Distinct()
                .ToList();
            foreach (Planet origin in origins)
            {
                foreach (MissionEncounterPhase phase in DepartureEncounterPhases)
                {
                    IReadOnlyList<IMissionParticipant> departingParticipants = mainParticipants
                        .Where(participant => IsAtDepartureCheckpoint(participant, origin, phase))
                        .ToList();
                    ApplyEncounterOdds(
                        mission,
                        origin,
                        objective,
                        phase,
                        departingParticipants,
                        allDecoys,
                        GetDepartureDecoyIndexes(allDecoys, origin, phase),
                        observedDetectorSource,
                        ref survivingByDecoyPool,
                        ref foilProbability,
                        ref personnelLossProbability
                    );
                }
            }

            IReadOnlyList<int> allDecoyIndexes = Enumerable.Range(0, allDecoys.Count).ToList();
            ApplyEncounterOdds(
                mission,
                target,
                objective,
                MissionEncounterPhase.Arrival,
                mainParticipants,
                allDecoys,
                allDecoyIndexes,
                observedDetectorSource,
                ref survivingByDecoyPool,
                ref foilProbability,
                ref personnelLossProbability
            );
            ApplyEncounterOdds(
                mission,
                target,
                objective,
                MissionEncounterPhase.PreObjective,
                mainParticipants,
                allDecoys,
                allDecoyIndexes,
                observedDetectorSource,
                ref survivingByDecoyPool,
                ref foilProbability,
                ref personnelLossProbability
            );

            return (foilProbability * 100d, personnelLossProbability * 100d);
        }

        /// <summary>
        /// Applies one encounter checkpoint to the surviving probability distribution.
        /// </summary>
        /// <param name="mission">The mission being estimated.</param>
        /// <param name="planet">The encounter planet.</param>
        /// <param name="objective">The observed mission objective.</param>
        /// <param name="phase">The encounter checkpoint.</param>
        /// <param name="mainParticipants">The primary participants present.</param>
        /// <param name="allDecoys">Every decoy assigned to the mission.</param>
        /// <param name="encounterDecoyIndexes">Indexes of decoys present at this encounter.</param>
        /// <param name="observedDetectorSource">Optional observed detector source.</param>
        /// <param name="survivingByDecoyPool">Unfoiled probability by available decoy pool.</param>
        /// <param name="foilProbability">Accumulated foil probability.</param>
        /// <param name="personnelLossProbability">Accumulated personnel-loss probability.</param>
        private void ApplyEncounterOdds(
            Mission mission,
            Planet planet,
            ISceneNode objective,
            MissionEncounterPhase phase,
            IReadOnlyList<IMissionParticipant> mainParticipants,
            IReadOnlyList<IMissionParticipant> allDecoys,
            IReadOnlyList<int> encounterDecoyIndexes,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource,
            ref Dictionary<
                BigInteger,
                (double Probability, double NoOfficerLossProbability)
            > survivingByDecoyPool,
            ref double foilProbability,
            ref double personnelLossProbability
        )
        {
            if (survivingByDecoyPool.Count == 0 || mainParticipants.Count == 0)
                return;

            IReadOnlyList<ISceneNode> detectors = GetEncounterDetectors(
                mission,
                planet,
                phase,
                objective,
                observedDetectorSource
            );
            if (detectors.Count == 0)
                return;

            Officer[] officers = mission.AppliesFoiledParticipantConsequences
                ? mainParticipants.OfType<Officer>().ToArray()
                : Array.Empty<Officer>();
            double[] survivalModifiers = officers
                .Select(officer => 1d - Mission.GetEvasionDeathProbability(officer, _game.Config))
                .ToArray();
            var foilModifier = GetFoilChanceModifier(mission, mainParticipants);
            int participantScore = GetFoilParticipantScore(mainParticipants);
            List<MissionEncounterOdds.DefenderProbabilities> probabilities = new(detectors.Count);
            foreach (ISceneNode detector in detectors)
            {
                Planet defenderPlanet = detector.GetParentOfType<Planet>() ?? planet;
                var defender = GetEncounterDefender(detector, defenderPlanet);
                double noFoil =
                    1d
                    - Math.Clamp(
                        GetFoilProbabilityForScore(defender, foilModifier, participantScore) / 100d,
                        0,
                        1
                    );
                double[] diversions = new double[allDecoys.Count];
                double[] decoyLosses = new double[allDecoys.Count];
                bool hasEvasionDefender = false;
                int defenderCombat = 0;
                foreach (int index in encounterDecoyIndexes)
                {
                    diversions[index] = Math.Clamp(
                        GetDecoyProbability(mission, allDecoys[index], detector, defender) / 100d,
                        0,
                        1
                    );
                    if (allDecoys[index] is Officer decoy)
                    {
                        if (!hasEvasionDefender)
                        {
                            Officer commander = GetEncounterDefender(
                                detector,
                                mission.GetParent() as Planet
                            ).Commander;
                            defenderCombat = commander?.GetEffectiveRating(SkillRating.Combat) ?? 0;
                            hasEvasionDefender = true;
                        }
                        decoyLosses[index] = GetOfficerEncounterLossProbability(
                            decoy,
                            defenderCombat
                        );
                    }
                }
                if (!hasEvasionDefender)
                {
                    Officer commander = GetEncounterDefender(
                        detector,
                        mission.GetParent() as Planet
                    ).Commander;
                    defenderCombat = commander?.GetEffectiveRating(SkillRating.Combat) ?? 0;
                }
                int[] evasionBasisPoints = new int[officers.Length];
                for (int index = 0; index < officers.Length; index++)
                {
                    double chance = GetEvasionProbability(officers[index], defenderCombat);
                    evasionBasisPoints[index] = (int)
                        Math.Round(chance * MissionEncounterOdds.BasisPointsPerPercent);
                }
                probabilities.Add(
                    new MissionEncounterOdds.DefenderProbabilities(
                        noFoil,
                        diversions,
                        evasionBasisPoints,
                        decoyLosses,
                        survivalModifiers
                    )
                );
            }
            var survivors = survivingByDecoyPool.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.Probability
            );
            var noLossSurvivors = survivingByDecoyPool.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.NoOfficerLossProbability
            );
            MissionEncounterOdds.Result result =
                _encounterCache == null
                    ? MissionEncounterOdds.Apply(
                        probabilities,
                        encounterDecoyIndexes,
                        survivors,
                        noLossSurvivors
                    )
                    : _encounterCache.Evaluate(
                        probabilities,
                        encounterDecoyIndexes,
                        survivors,
                        noLossSurvivors
                    );
            survivingByDecoyPool = result.Survivors.ToDictionary(
                entry => entry.Key,
                entry => (entry.Value, result.NoLossSurvivors[entry.Key])
            );
            foilProbability += result.FoilProbability;
            personnelLossProbability += result.PersonnelLossProbability;
        }

        /// <summary>
        /// Returns the chance that a confrontation kills or captures one officer.
        /// </summary>
        /// <param name="officer">The officer exposed to the confrontation.</param>
        /// <param name="defenderCombat">The opposing commander's effective Combat rating.</param>
        /// <returns>The probability of death or capture from zero to one.</returns>
        private double GetOfficerEncounterLossProbability(Officer officer, int defenderCombat) =>
            1d
            - GetParticipantEvasionProbability(officer, defenderCombat)
                * (1d - Mission.GetEvasionDeathProbability(officer, _game.Config));

        /// <summary>
        /// Keeps the first decoy for each effective Espionage rating in encounter order.
        /// </summary>
        /// <param name="decoys">The complete validated decoy roster.</param>
        /// <param name="encounterIndexes">The ordered indexes of decoys present at this encounter.</param>
        /// <returns>The first representative of each distinct rating, in first-occurrence order.</returns>
        private static IMissionParticipant[] GetFirstDecoysByEspionage(
            IReadOnlyList<IMissionParticipant> decoys,
            IReadOnlyList<int> encounterIndexes
        )
        {
            HashSet<int> seenRatings = new HashSet<int>();
            List<IMissionParticipant> representatives = new List<IMissionParticipant>();
            foreach (int index in encounterIndexes)
            {
                IMissionParticipant decoy = decoys[index];
                int rating = decoy.GetEffectiveRating(SkillRating.Espionage);
                if (seenRatings.Add(rating))
                    representatives.Add(decoy);
            }
            return representatives.ToArray();
        }

        /// <summary>
        /// Checks whether a participant is physically present at a departure checkpoint.
        /// </summary>
        /// <param name="participant">The participant preparing to depart.</param>
        /// <param name="planet">The origin system.</param>
        /// <param name="phase">The departure checkpoint.</param>
        /// <returns>True for surface participants at the ground checkpoint or any participant in the system at the orbital checkpoint.</returns>
        internal static bool IsAtDepartureCheckpoint(
            IMissionParticipant participant,
            Planet planet,
            MissionEncounterPhase phase
        ) =>
            planet != null
            && (
                phase == MissionEncounterPhase.DepartureStart
                    ? participant.GetParent() == planet
                    : participant.GetParentOfType<Planet>() == planet
            );

        /// <summary>
        /// Returns the indexes of decoys present at a departure checkpoint.
        /// </summary>
        /// <param name="decoys">Every mission decoy.</param>
        /// <param name="planet">The planet to match.</param>
        /// <param name="phase">The departure checkpoint.</param>
        /// <returns>The matching indexes.</returns>
        private static IReadOnlyList<int> GetDepartureDecoyIndexes(
            IReadOnlyList<IMissionParticipant> decoys,
            Planet planet,
            MissionEncounterPhase phase
        )
        {
            int count = decoys.Count;
            List<int> indexes = new List<int>();
            for (int index = 0; index < count; index++)
            {
                if (IsAtDepartureCheckpoint(decoys[index], planet, phase))
                    indexes.Add(index);
            }
            return indexes;
        }

        /// <summary>
        /// Returns the detector set for one estimated encounter.
        /// </summary>
        /// <param name="mission">The mission being estimated.</param>
        /// <param name="planet">The encounter planet.</param>
        /// <param name="phase">The encounter checkpoint.</param>
        /// <param name="objective">The observed mission objective.</param>
        /// <param name="observedDetectorSource">Optional observed detector source.</param>
        /// <returns>The eligible detector units in traversal order.</returns>
        private IReadOnlyList<ISceneNode> GetEncounterDetectors(
            Mission mission,
            Planet planet,
            MissionEncounterPhase phase,
            ISceneNode objective,
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > observedDetectorSource
        )
        {
            if (observedDetectorSource != null)
                return observedDetectorSource(mission, planet, phase, objective);

            IReadOnlyList<ISceneNode> candidates = GetDetectorCandidates(planet);
            return FilterEncounterDetectors(mission, planet, phase, objective, candidates);
        }

        /// <summary>
        /// Filters observed detector candidates for one encounter checkpoint.
        /// </summary>
        /// <param name="mission">The mission being estimated.</param>
        /// <param name="planet">The encounter planet.</param>
        /// <param name="phase">The encounter checkpoint.</param>
        /// <param name="objective">The observed mission objective.</param>
        /// <param name="candidates">The observed detector candidates.</param>
        /// <returns>The eligible detector units in traversal order.</returns>
        private static IReadOnlyList<ISceneNode> FilterEncounterDetectors(
            Mission mission,
            Planet planet,
            MissionEncounterPhase phase,
            ISceneNode objective,
            IReadOnlyList<ISceneNode> candidates
        )
        {
            if (UsesPlanetaryDetectors(phase, objective))
            {
                if (
                    string.IsNullOrEmpty(planet.GetOwnerInstanceID())
                    || planet.GetOwnerInstanceID() == mission.GetOwnerInstanceID()
                )
                    return Array.Empty<ISceneNode>();
                return candidates
                    .Where(candidate =>
                        candidate is Regiment or Starfighter
                        && candidate.GetParent() is Planet
                        && mission.IsEligibleDetector(candidate)
                    )
                    .ToList();
            }

            bool hasHostileFleet = planet
                .GetChildren<Fleet>()
                .Any(fleet =>
                    fleet.GetOwnerInstanceID() != mission.GetOwnerInstanceID()
                    && fleet.Movement == null
                );
            if (!hasHostileFleet && phase != MissionEncounterPhase.PreObjective)
                return Array.Empty<ISceneNode>();

            if (phase != MissionEncounterPhase.PreObjective && HasDetectionBlocker(mission, planet))
                return Array.Empty<ISceneNode>();

            return candidates
                .Where(candidate =>
                    mission.IsEligibleDetector(candidate)
                    && candidate is CapitalShip or Starfighter
                    && candidate.GetParentOfType<Fleet>() != null
                )
                .ToList();
        }

        /// <summary>
        /// Returns whether a checkpoint checks planetary rather than orbital defenders.
        /// </summary>
        /// <param name="phase">The encounter checkpoint.</param>
        /// <param name="objective">The authoritative or observed mission objective.</param>
        /// <returns>True when the checkpoint uses planetary defenders.</returns>
        internal static bool UsesPlanetaryDetectors(
            MissionEncounterPhase phase,
            ISceneNode objective
        ) =>
            phase == MissionEncounterPhase.DepartureStart
            || phase == MissionEncounterPhase.PreObjective
                && objective != null
                && objective is not Fleet
                && objective.GetParentOfType<Fleet>() == null;

        /// <summary>
        /// Returns all direct and fleet-contained detector candidates at a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The detector candidates in scene traversal order.</returns>
        private static IReadOnlyList<ISceneNode> GetDetectorCandidates(Planet planet)
        {
            if (planet == null)
                return Array.Empty<ISceneNode>();

            List<ISceneNode> candidates = new List<ISceneNode>();
            candidates.AddRange(planet.GetChildren<Regiment>());
            candidates.AddRange(planet.GetChildren<Starfighter>());
            foreach (Fleet fleet in planet.GetChildren<Fleet>())
            {
                foreach (CapitalShip capitalShip in fleet.GetChildren<CapitalShip>())
                {
                    candidates.Add(capitalShip);
                    candidates.AddRange(capitalShip.GetChildren<Starfighter>());
                }
            }

            return candidates;
        }

        /// <summary>
        /// Adds probability to an existing or new state outcome.
        /// </summary>
        /// <param name="probabilities">The probabilities.</param>
        /// <param name="state">The state key.</param>
        /// <param name="probability">The probability.</param>
        /// <typeparam name="T">The probability-state key type.</typeparam>
        private static void AddProbability<T>(
            Dictionary<T, double> probabilities,
            T state,
            double probability
        )
        {
            if (probability <= 0)
                return;

            probabilities.TryGetValue(state, out double existingProbability);
            probabilities[state] = existingProbability + probability;
        }

        /// <summary>
        /// Returns whether the specified bit is set.
        /// </summary>
        /// <param name="value">The bit set.</param>
        /// <param name="index">The zero-based bit index.</param>
        /// <returns>True when the bit is set.</returns>
        private static bool IsBitSet(BigInteger value, int index) =>
            (value & (BigInteger.One << index)) != BigInteger.Zero;

        /// <summary>
        /// Returns a bit set with the specified bit disabled.
        /// </summary>
        /// <param name="value">The bit set.</param>
        /// <param name="index">The zero-based bit index.</param>
        /// <returns>The updated bit set.</returns>
        private static BigInteger ClearBit(BigInteger value, int index) =>
            value & ~(BigInteger.One << index);

        /// <summary>
        /// Returns the chance that a mission participant evades a detector.
        /// </summary>
        /// <param name="participant">The participant attempting to evade detection.</param>
        /// <param name="defenderCombat">The opposing commander's effective Combat rating.</param>
        /// <returns>The evasion probability from zero to one.</returns>
        private double GetParticipantEvasionProbability(
            IMissionParticipant participant,
            int defenderCombat
        )
        {
            if (participant is not Officer && participant is not SpecialForces)
                return 1d;

            return Math.Clamp(GetEvasionProbability(participant, defenderCombat) / 100d, 0, 1);
        }

        /// <summary>
        /// Returns one detector's configured chance to foil a mission.
        /// </summary>
        /// <param name="mission">The mission attempting to remain undetected.</param>
        /// <param name="detector">The hostile detector.</param>
        /// <returns>The foiling percentage.</returns>
        internal double GetFoilProbability(Mission mission, ISceneNode detector)
        {
            if (mission == null)
                return 0;
            IReadOnlyList<IMissionParticipant> participants = mission.GetMainParticipants();
            return GetFoilProbability(
                mission,
                detector,
                GetFoilChanceModifier(mission, participants),
                participants
            );
        }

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
        )
        {
            return GetDecoyProbability(mission, decoy, detector, encounterPlanet, out _);
        }

        /// <summary>
        /// Returns one decoy's diversion probability and the defender inputs resolved for the encounter.
        /// </summary>
        /// <param name="mission">The mission assigning the decoy.</param>
        /// <param name="decoy">The decoy participant to evaluate.</param>
        /// <param name="detector">The detector being diverted.</param>
        /// <param name="encounterPlanet">The planet where the encounter occurs.</param>
        /// <param name="defender">The resolved defender inputs, or null when the request is invalid.</param>
        /// <returns>The decoy success probability.</returns>
        private int GetDecoyProbability(
            Mission mission,
            IMissionParticipant decoy,
            ISceneNode detector,
            Planet encounterPlanet,
            out (Officer Commander, int Detection, bool Orbital)? defender
        )
        {
            defender = null;
            if (mission == null || decoy == null || detector == null)
                return 0;

            GameConfig.MissionProbabilityTablesConfig missionTables = GetMissionTables();
            defender = GetEncounterDefender(
                detector,
                encounterPlanet ?? mission.GetParent() as Planet
            );
            return CalculateDecoyProbability(decoy, defender.Value, missionTables);
        }

        /// <summary>
        /// Returns one decoy's diversion probability using defender inputs already resolved for the current encounter.
        /// </summary>
        /// <param name="mission">The mission assigning the decoy.</param>
        /// <param name="decoy">The decoy participant to evaluate.</param>
        /// <param name="detector">The detector being diverted.</param>
        /// <param name="defender">The defender inputs resolved for the current encounter.</param>
        /// <returns>The decoy success probability.</returns>
        private int GetDecoyProbability(
            Mission mission,
            IMissionParticipant decoy,
            ISceneNode detector,
            (Officer Commander, int Detection, bool Orbital) defender
        )
        {
            if (mission == null || decoy == null || detector == null)
                return 0;

            return CalculateDecoyProbability(decoy, defender, GetMissionTables());
        }

        /// <summary>
        /// Applies the configured decoy table to already resolved defender inputs.
        /// </summary>
        /// <param name="decoy">The decoy participant to evaluate.</param>
        /// <param name="defender">The defender inputs resolved for the current encounter.</param>
        /// <param name="missionTables">The configured mission probability tables.</param>
        /// <returns>The decoy success probability.</returns>
        private int CalculateDecoyProbability(
            IMissionParticipant decoy,
            (Officer Commander, int Detection, bool Orbital) defender,
            GameConfig.MissionProbabilityTablesConfig missionTables
        )
        {
            long score =
                (long)decoy.GetEffectiveRating(SkillRating.Espionage)
                - defender.Detection
                - GetScaledCommanderEspionage(
                    defender.Commander,
                    missionTables.DecoyDefenderScalingPercent
                );
            Dictionary<int, int> table = defender.Orbital
                ? missionTables.FleetDecoy
                : missionTables.PlanetaryDecoy;
            return LookupProbability(table, IntegerMath.SaturateToInt(score));
        }

        /// <summary>
        /// Combines difficulty with the average foil-chance adjustment of the primary officers.
        /// </summary>
        /// <param name="mission">The mission receiving the adjustments.</param>
        /// <param name="participants">The primary participants taking the foil check.</param>
        /// <returns>The signed flat and relative adjustments to the foil chance.</returns>
        internal (double Points, double Percent) GetFoilChanceModifier(
            Mission mission,
            IReadOnlyList<IMissionParticipant> participants
        )
        {
            int difficultyPoints = _game
                .GetDifficultyModifier(mission.GetOwnerInstanceID())
                .MissionFoilChancePoints;
            int officerCount = 0;
            long points = 0;
            long percent = 0;
            for (int index = 0; index < participants.Count; index++)
            {
                if (participants[index] is not Officer officer)
                    continue;
                (int officerPoints, int officerPercent) = officer.GetTraitModifiers(
                    OfficerTraitStat.MissionFoilChance
                );
                officerCount++;
                points += officerPoints;
                percent += officerPercent;
            }
            if (officerCount == 0)
                return (difficultyPoints, 0);
            return (
                difficultyPoints + (double)points / officerCount,
                (double)percent / officerCount
            );
        }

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
        )
        {
            if (mission == null || detector == null)
                return 0;

            return GetFoilProbabilityForScore(
                detector,
                foilChanceModifier,
                GetFoilParticipantScore(participants ?? mission.GetMainParticipants()),
                encounterPlanet
            );
        }

        /// <summary>
        /// Resolves foiling from one unchanged team's score and one defender's strength.
        /// </summary>
        /// <param name="detector">The defending unit.</param>
        /// <param name="foilChanceModifier">The flat and relative chance adjustments.</param>
        /// <param name="participantScore">The main team's concealment contribution.</param>
        /// <param name="encounterPlanet">The observed encounter location.</param>
        /// <returns>The configured, adjusted foiling percentage.</returns>
        private double GetFoilProbabilityForScore(
            ISceneNode detector,
            (double Points, double Percent) foilChanceModifier,
            int participantScore,
            Planet encounterPlanet
        )
        {
            return GetFoilProbabilityForScore(
                GetEncounterDefender(detector, encounterPlanet),
                foilChanceModifier,
                participantScore
            );
        }

        /// <summary>
        /// Resolves foiling from one unchanged team's score and already resolved defender inputs.
        /// </summary>
        /// <param name="defender">The defender inputs resolved for the current encounter.</param>
        /// <param name="foilChanceModifier">The flat and relative chance adjustments.</param>
        /// <param name="participantScore">The main team's concealment contribution.</param>
        /// <returns>The configured, adjusted foiling percentage.</returns>
        private double GetFoilProbabilityForScore(
            (Officer Commander, int Detection, bool Orbital) defender,
            (double Points, double Percent) foilChanceModifier,
            int participantScore
        )
        {
            int score = IntegerMath.SaturateToInt(
                (long)participantScore - GetMissionDetectorStrength(defender)
            );
            int probability = LookupProbability(GetMissionTables().Foil, score);
            return Math.Clamp(
                probability
                    + foilChanceModifier.Points
                    + probability * foilChanceModifier.Percent / 100d,
                0,
                100
            );
        }

        /// <summary>
        /// Calculates the concealment contribution shared across a team's defender checks.
        /// </summary>
        /// <param name="participants">The primary team present at this encounter.</param>
        /// <returns>The team's contribution before subtracting a defender's strength.</returns>
        private int GetFoilParticipantScore(IReadOnlyList<IMissionParticipant> participants)
        {
            GameConfig.MissionProbabilityTablesConfig missionTables = GetMissionTables();
            int average = GetAverageEspionage(participants);
            int specialForcesCount = 0;
            for (int index = 0; index < participants.Count; index++)
                if (participants[index] is SpecialForces)
                    specialForcesCount++;
            return average - specialForcesCount - missionTables.FoilFlatScoreAdjustment;
        }

        /// <summary>
        /// Returns a detector's effective rating plus its commander's contribution to foiling.
        /// </summary>
        /// <param name="detector">The observed detector to evaluate.</param>
        /// <param name="planet">Optional observed encounter planet.</param>
        /// <returns>The defender contribution subtracted from a mission team's Espionage rating.</returns>
        internal int GetMissionDetectorStrength(ISceneNode detector, Planet planet = null)
        {
            return GetMissionDetectorStrength(GetEncounterDefender(detector, planet));
        }

        /// <summary>
        /// Returns the effective foiling strength from already resolved defender inputs.
        /// </summary>
        /// <param name="defender">The defender inputs resolved for the current encounter.</param>
        /// <returns>The defender contribution subtracted from a mission team's Espionage rating.</returns>
        private int GetMissionDetectorStrength(
            (Officer Commander, int Detection, bool Orbital) defender
        )
        {
            return IntegerMath.SaturateToInt(
                (long)defender.Detection
                    + GetScaledCommanderEspionage(
                        defender.Commander,
                        GetMissionTables().FoilDefenderScalingPercent
                    )
            );
        }

        /// <summary>
        /// Reuses defender context within the current evaluation or unchanged observed assessment.
        /// </summary>
        /// <param name="detector">The observed defending unit.</param>
        /// <param name="planet">The explicit encounter planet, or null to use its container.</param>
        /// <returns>The commander, effective detection rating, and orbital detector scope.</returns>
        private (Officer Commander, int Detection, bool Orbital) GetEncounterDefender(
            ISceneNode detector,
            Planet planet
        )
        {
            var key = (detector, planet);
            if (_encounterDefenders != null && _encounterDefenders.TryGetValue(key, out var cached))
                return cached;

            var defender = (
                GetEncounterCommander(detector, planet),
                GetEffectiveDetectionRating(detector),
                detector?.GetParentOfType<Fleet>() != null
            );
            _encounterDefenders?.Add(key, defender);
            return defender;
        }

        /// <summary>
        /// Reuses commander resolution for defenders sharing a container, category, and owner.
        /// </summary>
        /// <param name="detector">The observed defending unit.</param>
        /// <param name="planet">The explicit encounter planet, or null to use its container.</param>
        /// <returns>The eligible defending commander, or null.</returns>
        private Officer GetEncounterCommander(ISceneNode detector, Planet planet)
        {
            Planet resolvedPlanet = planet ?? detector?.GetParentOfType<Planet>();
            ISceneNode scope = detector?.GetParentOfType<Fleet>();
            scope ??= resolvedPlanet;
            if (_commanders == null || scope == null || detector == null)
                return _detectorCommander(detector, resolvedPlanet);

            var key = (scope, detector.GetType(), detector.GetOwnerInstanceID());
            if (!_commanders.TryGetValue(key, out Officer commander))
            {
                commander = _detectorCommander(detector, resolvedPlanet);
                _commanders.Add(key, commander);
            }
            return commander;
        }

        /// <summary>
        /// Returns a detector's authored rating after applying its faction's difficulty modifier.
        /// </summary>
        /// <param name="detector">The detector whose effective rating is requested.</param>
        /// <returns>The difficulty-adjusted detection rating.</returns>
        private int GetEffectiveDetectionRating(ISceneNode detector)
        {
            int authoredRating = detector switch
            {
                Regiment regiment => regiment.DetectionRating,
                Starfighter starfighter => starfighter.DetectionRating,
                CapitalShip capitalShip => capitalShip.DetectionRating,
                _ => 0,
            };
            double multiplier = _game
                .GetDifficultyModifier(detector?.GetOwnerInstanceID())
                .DetectionRatingMultiplier;
            double scaledRating = Math.Round(
                authoredRating * multiplier,
                MidpointRounding.AwayFromZero
            );
            if (scaledRating >= int.MaxValue)
                return int.MaxValue;
            if (scaledRating <= int.MinValue)
                return int.MinValue;
            return (int)scaledRating;
        }

        /// <summary>
        /// Returns the mission team's average effective Espionage rating.
        /// </summary>
        /// <param name="participants">The mission's main participants.</param>
        /// <returns>The average rating, or zero when the mission has no participants.</returns>
        private static int GetAverageEspionage(IReadOnlyList<IMissionParticipant> participants)
        {
            int total = 0;
            for (int index = 0; index < participants.Count; index++)
                total = checked(
                    total + participants[index].GetEffectiveRating(SkillRating.Espionage)
                );
            return participants.Count == 0 ? 0 : total / participants.Count;
        }

        /// <summary>
        /// Returns the configured portion of a detector commander's Espionage rating.
        /// </summary>
        /// <param name="commander">The detector commander, if one is assigned.</param>
        /// <param name="scalingPercent">The percentage of the rating applied to detection.</param>
        /// <returns>The scaled commander contribution.</returns>
        private static long GetScaledCommanderEspionage(Officer commander, int scalingPercent)
        {
            return (long)(commander?.GetEffectiveRating(SkillRating.Espionage) ?? 0)
                * scalingPercent
                / 100;
        }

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
        )
        {
            scope = default;
            List<ISceneNode> detectors = new List<ISceneNode>();
            if (mission == null || planet == null)
                return detectors;

            bool planetaryObjective =
                phase == MissionEncounterPhase.PreObjective && IsPlanetaryObjective(mission);
            if (phase == MissionEncounterPhase.DepartureStart || planetaryObjective)
            {
                scope = new MissionForceEncounterScope(
                    mission,
                    planet,
                    phase,
                    planetaryObjective,
                    false,
                    false
                );
                if (
                    !string.IsNullOrEmpty(planet.GetOwnerInstanceID())
                    && planet.GetOwnerInstanceID() != mission.GetOwnerInstanceID()
                )
                {
                    AddEligibleDetectors(mission, planet.GetChildren<Regiment>(), detectors);
                    AddEligibleDetectors(mission, planet.GetChildren<Starfighter>(), detectors);
                }
                return detectors;
            }

            List<Fleet> hostileFleets = planet
                .GetChildren<Fleet>()
                .Where(fleet =>
                    fleet.GetOwnerInstanceID() != mission.GetOwnerInstanceID()
                    && fleet.Movement == null
                )
                .ToList();
            bool blocksFleetDetection =
                hostileFleets.Count > 0
                && phase != MissionEncounterPhase.PreObjective
                && HasDetectionBlocker(mission, planet);
            scope = new MissionForceEncounterScope(
                mission,
                planet,
                phase,
                planetaryObjective,
                hostileFleets.Count > 0,
                blocksFleetDetection
            );
            if (hostileFleets.Count == 0 || blocksFleetDetection)
                return detectors;

            foreach (Fleet fleet in hostileFleets)
            {
                foreach (CapitalShip capitalShip in fleet.GetChildren<CapitalShip>())
                {
                    if (mission.IsEligibleDetector(capitalShip))
                        detectors.Add(capitalShip);
                    AddEligibleDetectors(
                        mission,
                        capitalShip.GetChildren<Starfighter>(),
                        detectors
                    );
                }
            }

            return detectors;
        }

        /// <summary>
        /// Returns whether the mission's objective is on a planet rather than aboard a fleet.
        /// </summary>
        /// <param name="mission">The mission whose current target is evaluated.</param>
        /// <returns>True for a planetary objective.</returns>
        internal bool IsPlanetaryObjective(Mission mission)
        {
            string targetID = mission is IEntityTargetingMission targetedMission
                ? targetedMission.TargetEntityInstanceID
                : mission.LocationInstanceID;
            ISceneNode target = _game.GetSceneNodeByInstanceID<ISceneNode>(targetID);
            return UsesPlanetaryDetectors(MissionEncounterPhase.PreObjective, target);
        }

        /// <summary>
        /// Returns whether a completed friendly building suppresses approach encounters.
        /// </summary>
        /// <param name="mission">The mission whose owner receives protection.</param>
        /// <param name="planet">The planet containing candidate buildings.</param>
        /// <returns>True when an eligible building is present.</returns>
        internal static bool HasDetectionBlocker(Mission mission, Planet planet)
        {
            return mission != null
                && planet
                    ?.GetChildren<Building>()
                    .Any(building =>
                        building.IsDetectionBlocker
                        && building.OwnerInstanceID == mission.OwnerInstanceID
                        && building.ManufacturingStatus == ManufacturingStatus.Complete
                        && building.Movement == null
                    ) == true;
        }

        /// <summary>
        /// Appends eligible detector units without changing their scene order.
        /// </summary>
        /// <param name="mission">The mission being checked for detection.</param>
        /// <param name="candidates">The candidate detector units.</param>
        /// <param name="detectors">The collection receiving eligible detectors.</param>
        private static void AddEligibleDetectors(
            Mission mission,
            IEnumerable<ISceneNode> candidates,
            ICollection<ISceneNode> detectors
        )
        {
            foreach (ISceneNode candidate in candidates)
            {
                if (mission.IsEligibleDetector(candidate))
                    detectors.Add(candidate);
            }
        }

        /// <summary>
        /// Returns the configured evasion probability for a confronted participant.
        /// </summary>
        /// <param name="participant">The participant attempting to evade capture.</param>
        /// <param name="defenderCombat">The defending commander's effective Combat rating.</param>
        /// <returns>The configured evasion probability.</returns>
        internal double GetEvasionProbability(IMissionParticipant participant, int defenderCombat)
        {
            GameConfig.MissionProbabilityTablesConfig missionTables = GetMissionTables();
            int score = participant.GetEffectiveRating(SkillRating.Combat) - defenderCombat;
            int probability = LookupProbability(
                missionTables.Evasion,
                score,
                missionTables.DefaultEvasionProbability
            );
            return participant is Officer officer
                ? officer.GetCaptureEvasionChance(probability)
                : probability;
        }

        /// <summary>
        /// Returns the mission probability table config for the current game.
        /// </summary>
        /// <returns>The configured mission probability tables.</returns>
        private GameConfig.MissionProbabilityTablesConfig GetMissionTables()
        {
            return _game.Config?.ProbabilityTables?.Mission
                ?? new GameConfig.MissionProbabilityTablesConfig();
        }

        /// <summary>
        /// Returns the configured probability for a score.
        /// </summary>
        /// <param name="entries">The configured probability table entries.</param>
        /// <param name="score">The score to look up.</param>
        /// <param name="defaultValue">The value returned when the table is empty.</param>
        /// <returns>The configured probability value.</returns>
        private int LookupProbability(Dictionary<int, int> entries, int score, int defaultValue = 0)
        {
            if (entries == null || entries.Count == 0)
                return defaultValue;

            var key = (entries, score, defaultValue);
            if (_probabilityLookups != null && _probabilityLookups.TryGetValue(key, out int cached))
                return cached;

            int probability = new ProbabilityTable(entries).Lookup(score);
            _probabilityLookups?.Add(key, probability);
            return probability;
        }
    }
}
