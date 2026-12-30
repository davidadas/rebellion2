using System;
using System.Collections.Generic;
using System.Linq;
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
    /// Selects eligible detectors and computes detection, evasion and decoy probabilities.
    /// </summary>
    internal sealed class MissionDetection
    {
        private readonly GameRoot _game;
        private readonly Func<ISceneNode, Planet, Officer> _detectorCommander;
        private readonly bool _reuseObservedState;
        private Lookups _current;
        private Lookups _buffer;

        /// <summary>
        /// Reads detection values from live state or a single observed planning snapshot.
        /// </summary>
        /// <param name="game">The campaign containing the detection rules.</param>
        /// <param name="detectorCommander">Finds the commander for an observed detector.</param>
        /// <param name="reuseObservedState">Whether values stay valid across estimates.</param>
        internal MissionDetection(
            GameRoot game,
            Func<ISceneNode, Planet, Officer> detectorCommander,
            bool reuseObservedState
        )
        {
            _game = game;
            _detectorCommander =
                detectorCommander ?? throw new ArgumentNullException(nameof(detectorCommander));
            _reuseObservedState = reuseObservedState;
        }

        /// <summary>
        /// Isolates nested estimates and restores the caller's lookups on every return path.
        /// </summary>
        /// <returns>The scope of a single mission odds calculation.</returns>
        internal EvaluationScope BeginEvaluation() => new EvaluationScope(this);

        /// <summary>
        /// Returns the chance that a mission participant evades a detector.
        /// </summary>
        /// <param name="participant">The participant attempting to evade detection.</param>
        /// <param name="defenderCombat">The opposing commander's effective Combat rating.</param>
        /// <returns>The evasion probability from zero to one.</returns>
        internal double GetParticipantEvasionProbability(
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
        internal int GetDecoyProbability(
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
        internal int GetDecoyProbability(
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
            int score = GetDecoyScore(decoy, defender.Commander, defender.Detection, missionTables);
            Dictionary<int, int> table = defender.Orbital
                ? missionTables.FleetDecoy
                : missionTables.PlanetaryDecoy;
            return LookupProbability(table, score);
        }

        /// <summary>
        /// Scores an attempt to divert a detector using the decoy and commander's espionage.
        /// </summary>
        /// <param name="decoy">The participant drawing attention.</param>
        /// <param name="commander">The officer directing the detector, if present.</param>
        /// <param name="detection">The detector's rating for this encounter.</param>
        /// <param name="missionTables">The configured defender scaling.</param>
        /// <returns>The score to look up in the fleet or planetary decoy table.</returns>
        internal static int GetDecoyScore(
            IMissionParticipant decoy,
            Officer commander,
            int detection,
            GameConfig.MissionProbabilityTablesConfig missionTables
        )
        {
            long score =
                (long)decoy.GetEffectiveRating(SkillRating.Espionage)
                - detection
                - GetScaledCommanderEspionage(commander, missionTables.DecoyDefenderScalingPercent);
            return IntegerMath.SaturateToInt(score);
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
        internal double GetFoilProbabilityForScore(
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
        internal int GetFoilParticipantScore(IReadOnlyList<IMissionParticipant> participants)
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
        internal (Officer Commander, int Detection, bool Orbital) GetEncounterDefender(
            ISceneNode detector,
            Planet planet
        )
        {
            var defenders = _current?.Defenders;
            var key = (detector, planet);
            if (defenders != null && defenders.TryGetValue(key, out var cached))
                return cached;

            var defender = (
                GetEncounterCommander(detector, planet),
                GetEffectiveDetectionRating(detector),
                detector?.GetParentOfType<Fleet>() != null
            );
            defenders?.Add(key, defender);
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
            var commanders = _current?.Commanders;
            Planet resolvedPlanet = planet ?? detector?.GetParentOfType<Planet>();
            ISceneNode scope = detector?.GetParentOfType<Fleet>();
            scope ??= resolvedPlanet;
            if (commanders == null || scope == null || detector == null)
                return _detectorCommander(detector, resolvedPlanet);

            var key = (scope, detector.GetType(), detector.GetOwnerInstanceID());
            if (!commanders.TryGetValue(key, out Officer commander))
            {
                commander = _detectorCommander(detector, resolvedPlanet);
                commanders.Add(key, commander);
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
        private bool IsPlanetaryObjective(Mission mission)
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
        private static bool HasDetectionBlocker(Mission mission, Planet planet)
        {
            return mission != null
                && planet
                    ?.GetChildren<Building>()
                    .Any(building =>
                        building.IsDetectionBlocker
                        && building.OwnerInstanceID == mission.OwnerInstanceID
                        && building.IsAtAssignedContainer()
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
            var probabilities = _current?.Probabilities;
            if (entries == null || entries.Count == 0)
                return defaultValue;

            var key = (entries, score, defaultValue);
            if (probabilities != null && probabilities.TryGetValue(key, out int cached))
                return cached;

            int probability = new ProbabilityTable(entries).Lookup(score);
            probabilities?.Add(key, probability);
            return probability;
        }

        /// <summary>
        /// Resolves defenders from the observed destination or the faction's view of the departure planet.
        /// </summary>
        /// <param name="target">The observed destination used for the objective calculation.</param>
        /// <param name="getObservedPlanet">The optional lookup for other observed planets.</param>
        /// <returns>A source of observed defenders for each encounter checkpoint.</returns>
        internal static Func<
            Mission,
            Planet,
            MissionEncounterPhase,
            ISceneNode,
            IReadOnlyList<ISceneNode>
        > CreateObservedDetectorSource(Planet target, Func<string, Planet> getObservedPlanet)
        {
            return (mission, planet, phase, objective) =>
            {
                if (planet == null)
                    return Array.Empty<ISceneNode>();

                Planet observed =
                    planet.InstanceID == target?.InstanceID
                        ? target
                        : getObservedPlanet?.Invoke(planet.InstanceID);
                return observed == null
                    ? Array.Empty<ISceneNode>()
                    : FilterEncounterDetectors(
                        mission,
                        observed,
                        phase,
                        objective,
                        GetDetectorCandidates(observed)
                    );
            };
        }

        /// <summary>
        /// Determines whether the observed planet can supply ground defenders.
        /// </summary>
        /// <param name="planet">The observed planet.</param>
        /// <param name="missionOwnerId">The faction undertaking the mission.</param>
        /// <returns>True when the planet has a known owner other than the mission faction.</returns>
        internal static bool CanUsePlanetaryDetectors(Planet planet, string missionOwnerId)
        {
            string owner = planet.GetOwnerInstanceID();
            return !string.IsNullOrEmpty(owner) && owner != missionOwnerId;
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
        internal static IReadOnlyList<ISceneNode> FilterEncounterDetectors(
            Mission mission,
            Planet planet,
            MissionEncounterPhase phase,
            ISceneNode objective,
            IReadOnlyList<ISceneNode> candidates
        )
        {
            if (UsesPlanetaryDetectors(phase, objective))
            {
                if (!CanUsePlanetaryDetectors(planet, mission.GetOwnerInstanceID()))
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
        /// Borrows lookup storage for one synchronous calculation, including recursive estimates.
        /// </summary>
        internal readonly struct EvaluationScope : IDisposable
        {
            private readonly MissionDetection _owner;
            private readonly Lookups _previous;

            /// <summary>
            /// Saves the outer estimate and checks out a distinct lookup set.
            /// </summary>
            /// <param name="owner">The detector providing the estimates.</param>
            internal EvaluationScope(MissionDetection owner)
            {
                _owner = owner;
                _previous = owner._current;
                owner._current = owner._buffer ?? new Lookups();
                owner._buffer = null;
            }

            /// <summary>
            /// Returns the lookup storage and discards any values derived from mutable live state.
            /// </summary>
            public void Dispose()
            {
                Lookups completed = _owner._current;
                _owner._current = _previous;
                if (!_owner._reuseObservedState)
                {
                    completed.Probabilities.Clear();
                    completed.Defenders.Clear();
                    completed.Commanders.Clear();
                }
                _owner._buffer ??= completed;
            }
        }

        private sealed class Lookups
        {
            internal readonly Dictionary<
                (Dictionary<int, int> Table, int Score, int Default),
                int
            > Probabilities = new();
            internal readonly Dictionary<
                (ISceneNode Detector, Planet Planet),
                (Officer Commander, int Detection, bool Orbital)
            > Defenders = new();
            internal readonly Dictionary<
                (ISceneNode Scope, Type Type, string Owner),
                Officer
            > Commanders = new();
        }
    }
}
