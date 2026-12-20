using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    public sealed partial class MissionQueries
    {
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
    }
}
