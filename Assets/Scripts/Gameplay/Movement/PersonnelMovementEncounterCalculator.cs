using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Evaluates personnel detection and evasion without rolling an encounter.
    /// </summary>
    internal sealed class PersonnelMovementEncounterCalculator
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Reads encounter probabilities from the current campaign settings.
        /// </summary>
        /// <param name="game">The game containing the mission tables.</param>
        internal PersonnelMovementEncounterCalculator(GameRoot game)
        {
            _game = game;
        }

        /// <summary>
        /// Calculates the encounter odds at one checkpoint in a personnel movement route.
        /// </summary>
        /// <param name="participants">The active personnel crossing together for one faction.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <param name="location">The local area the personnel are crossing.</param>
        /// <param name="leader">The officer facing detection when the party uses decoys.</param>
        /// <returns>The complete encounter odds in scene traversal order.</returns>
        internal PersonnelMovementEncounterOdds Calculate(
            IReadOnlyList<IMissionParticipant> participants,
            Planet planet,
            PersonnelMovementEncounterLocation location,
            Officer leader = null
        )
        {
            if (participants == null || participants.Count == 0 || planet == null)
                return new PersonnelMovementEncounterOdds(
                    Array.Empty<PersonnelMovementDetectorOdds>()
                );

            string ownerInstanceId = participants[0]?.GetOwnerInstanceID();
            if (
                string.IsNullOrEmpty(ownerInstanceId)
                || participants.Any(participant =>
                    participant?.GetOwnerInstanceID() != ownerInstanceId
                )
            )
                throw new ArgumentException(
                    "Personnel encounter queries require active participants from one faction.",
                    nameof(participants)
                );

            bool ground = location != PersonnelMovementEncounterLocation.Orbit;
            List<Fleet> fleets =
                location != PersonnelMovementEncounterLocation.Surface
                && !HasPersonnelDetectionBlocker(ownerInstanceId, planet)
                    ? GetHostileStationaryFleets(ownerInstanceId, planet)
                    : null;
            List<ISceneNode> detectors = new();
            if (ground)
            {
                if (fleets?.Count > 0)
                    AddEligiblePersonnelDetectors(
                        ownerInstanceId,
                        planet.GetChildren<Starfighter>(),
                        detectors
                    );
                AddEligiblePersonnelDetectors(
                    ownerInstanceId,
                    planet.GetChildren<Regiment>(),
                    detectors
                );
            }
            if (fleets?.Count > 0)
                AddFleetPersonnelDetectors(ownerInstanceId, fleets, ground, detectors);
            IReadOnlyList<IMissionParticipant> team =
                leader == null ? participants : new[] { leader };
            List<PersonnelMovementDetectorOdds> odds = detectors.ConvertAll(detector =>
            {
                Officer commander = Mission.GetDetectorCommander(detector, planet);
                return new PersonnelMovementDetectorOdds(
                    detector,
                    commander,
                    GetPersonnelDetectionProbability(team, detector, commander),
                    participants.ToDictionary(
                        participant => participant,
                        participant => GetPersonnelEvasionProbability(participant, commander)
                    )
                );
            });
            return new PersonnelMovementEncounterOdds(odds);
        }

        /// <summary>
        /// Adds eligible defenders aboard each ship in encounter order.
        /// </summary>
        /// <param name="ownerInstanceId">The faction moving through the system.</param>
        /// <param name="hostileFleets">Stationary enemy fleets above the planet.</param>
        /// <param name="includeRegiments">Whether the search also includes troops.</param>
        /// <param name="detectors">The ordered list of defenders.</param>
        private static void AddFleetPersonnelDetectors(
            string ownerInstanceId,
            IReadOnlyList<Fleet> hostileFleets,
            bool includeRegiments,
            List<ISceneNode> detectors
        )
        {
            foreach (Fleet fleet in hostileFleets)
            {
                foreach (CapitalShip capitalShip in fleet.GetChildren<CapitalShip>())
                {
                    if (Mission.IsEligibleDetectorForOwner(capitalShip, ownerInstanceId))
                        detectors.Add(capitalShip);
                    AddEligiblePersonnelDetectors(
                        ownerInstanceId,
                        capitalShip.GetChildren<Starfighter>(),
                        detectors
                    );
                    if (includeRegiments)
                        AddEligiblePersonnelDetectors(
                            ownerInstanceId,
                            capitalShip.GetChildren<Regiment>(),
                            detectors
                        );
                }
            }
        }

        /// <summary>
        /// Returns stationary hostile fleets in scene traversal order.
        /// </summary>
        /// <param name="ownerInstanceId">The traveling personnel's faction identifier.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <returns>The stationary hostile fleets.</returns>
        private static List<Fleet> GetHostileStationaryFleets(string ownerInstanceId, Planet planet)
        {
            return planet
                .GetChildren<Fleet>()
                .Where(fleet =>
                    fleet.GetOwnerInstanceID() != ownerInstanceId && fleet.Movement == null
                )
                .ToList();
        }

        /// <summary>
        /// Returns whether a completed friendly building suppresses the encounter.
        /// </summary>
        /// <param name="ownerInstanceId">The faction receiving protection.</param>
        /// <param name="planet">The planet containing candidate buildings.</param>
        /// <returns>True when an eligible building is present.</returns>
        private static bool HasPersonnelDetectionBlocker(string ownerInstanceId, Planet planet)
        {
            return planet
                .GetChildren<Building>()
                .Any(building =>
                    building.IsDetectionBlocker
                    && building.OwnerInstanceID == ownerInstanceId
                    && building.IsAtAssignedContainer()
                );
        }

        /// <summary>
        /// Appends eligible hostile detectors without changing scene order.
        /// </summary>
        /// <param name="ownerInstanceId">The faction attempting to avoid detection.</param>
        /// <param name="candidates">The candidate detector units.</param>
        /// <param name="detectors">The collection receiving eligible detectors.</param>
        private static void AddEligiblePersonnelDetectors(
            string ownerInstanceId,
            IEnumerable<ISceneNode> candidates,
            ICollection<ISceneNode> detectors
        )
        {
            foreach (ISceneNode candidate in candidates)
            {
                if (Mission.IsEligibleDetectorForOwner(candidate, ownerInstanceId))
                    detectors.Add(candidate);
            }
        }

        /// <summary>
        /// Finds the opposing Force users present at a ship recovery checkpoint.
        /// </summary>
        /// <param name="ownerInstanceID">The faction of the surviving officers.</param>
        /// <param name="planet">The system being crossed.</param>
        /// <param name="location">The orbital or surface checkpoint.</param>
        /// <returns>Eligible defenders, excluding fleets screened by a detection blocker.</returns>
        internal IReadOnlyList<Officer> GetRecoveryForceDefenders(
            string ownerInstanceID,
            Planet planet,
            PersonnelMovementEncounterLocation location
        )
        {
            List<Officer> defenders =
                location != PersonnelMovementEncounterLocation.Orbit
                    ? MissionForceEncounterScope.GetDefenders(
                        _game.RegisteredOfficers,
                        _game.Config.Jedi,
                        ownerInstanceID,
                        planet,
                        true
                    )
                    : new();
            if (
                location != PersonnelMovementEncounterLocation.Surface
                && !HasPersonnelDetectionBlocker(ownerInstanceID, planet)
                && GetHostileStationaryFleets(ownerInstanceID, planet).Count != 0
            )
                defenders.AddRange(
                    MissionForceEncounterScope.GetDefenders(
                        _game.RegisteredOfficers,
                        _game.Config.Jedi,
                        ownerInstanceID,
                        planet,
                        false
                    )
                );
            return defenders;
        }

        /// <summary>
        /// Looks up a recovery decoy's chance of diverting an orbital or surface detector.
        /// </summary>
        /// <param name="decoy">The officer attempting to divert the detector.</param>
        /// <param name="detector">The opposing unit and its commander.</param>
        /// <returns>The configured diversion percentage.</returns>
        internal int GetRecoveryDecoyProbability(
            Officer decoy,
            PersonnelMovementDetectorOdds detector
        )
        {
            GameConfig.MissionProbabilityTablesConfig config = GetMissionProbabilityTables();
            int score = MissionDetection.GetDecoyScore(
                decoy,
                detector.Commander,
                GetAuthoredDetectionRating(detector.Detector),
                config
            );
            return LookupProbability(
                detector.Detector.GetParent() is Planet ? config.PlanetaryDecoy : config.FleetDecoy,
                score
            );
        }

        /// <summary>
        /// Returns one detector's chance to detect a personnel movement group.
        /// </summary>
        /// <param name="participants">The personnel crossing together.</param>
        /// <param name="detector">The hostile detector making the attempt.</param>
        /// <param name="commander">The eligible officer supporting the detector.</param>
        /// <returns>The detection percentage.</returns>
        private int GetPersonnelDetectionProbability(
            IReadOnlyList<IMissionParticipant> participants,
            ISceneNode detector,
            Officer commander
        )
        {
            GameConfig.MissionProbabilityTablesConfig config = GetMissionProbabilityTables();
            int averageEspionage =
                participants.Sum(participant =>
                    participant.GetEffectiveRating(SkillRating.Espionage)
                ) / participants.Count;
            int commanderEspionage =
                (commander?.GetEffectiveRating(SkillRating.Espionage) ?? 0)
                * config.FoilDefenderScalingPercent
                / 100;
            int score =
                averageEspionage
                - commanderEspionage
                - GetAuthoredDetectionRating(detector)
                - participants.OfType<SpecialForces>().Count()
                - config.FoilFlatScoreAdjustment;
            return Math.Clamp(LookupProbability(config.Foil, score), 0, 100);
        }

        /// <summary>
        /// Returns a detector's authored rating.
        /// </summary>
        /// <param name="detector">The detector whose rating is requested.</param>
        /// <returns>The stored detection rating.</returns>
        private static int GetAuthoredDetectionRating(ISceneNode detector)
        {
            return detector switch
            {
                Regiment regiment => regiment.DetectionRating,
                Starfighter starfighter => starfighter.DetectionRating,
                CapitalShip capitalShip => capitalShip.DetectionRating,
                _ => 0,
            };
        }

        /// <summary>
        /// Returns one participant's chance to evade a detector.
        /// </summary>
        /// <param name="participant">The participant attempting to evade.</param>
        /// <param name="commander">The eligible officer supporting the detector.</param>
        /// <returns>The evasion percentage.</returns>
        private double GetPersonnelEvasionProbability(
            IMissionParticipant participant,
            Officer commander
        )
        {
            int defenderCombat = commander?.GetEffectiveRating(SkillRating.Combat) ?? 0;
            int score = participant.GetEffectiveRating(SkillRating.Combat) - defenderCombat;
            GameConfig.MissionProbabilityTablesConfig config = GetMissionProbabilityTables();
            int probability = LookupProbability(
                config.Evasion,
                score,
                config.DefaultEvasionProbability
            );
            return participant is Officer officer
                ? officer.GetCaptureEvasionChance(probability)
                : probability;
        }

        /// <summary>
        /// Returns the active mission probability-table configuration.
        /// </summary>
        /// <returns>The configured probability tables.</returns>
        private GameConfig.MissionProbabilityTablesConfig GetMissionProbabilityTables()
        {
            return _game.Config?.ProbabilityTables?.Mission
                ?? new GameConfig.MissionProbabilityTablesConfig();
        }

        /// <summary>
        /// Returns the configured probability for a score.
        /// </summary>
        /// <param name="entries">The configured probability entries.</param>
        /// <param name="score">The score to look up.</param>
        /// <param name="defaultValue">The value returned when no entries exist.</param>
        /// <returns>The configured percentage.</returns>
        private static int LookupProbability(
            Dictionary<int, int> entries,
            int score,
            int defaultValue = 0
        )
        {
            return entries == null || entries.Count == 0
                ? defaultValue
                : new ProbabilityTable(entries).Lookup(score);
        }
    }
}
