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
    /// Resolves detection, decoys, duels and evasion at mission checkpoints.
    /// </summary>
    internal sealed class MissionEncounterResolver
    {
        private readonly MissionForceEncounterSelector _forceEncounters;
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;
        private readonly MissionQueries _queries;
        private readonly MissionBetrayalResolver _betrayalResolver;
        private readonly DuelCommands _duelCommands;
        private readonly JediCommands _jediCommands;
        private readonly MissionTravel _travel;
        private readonly MissionCasualties _casualties;

        /// <summary>
        /// Resolves detection, decoys, duels and evasion at mission checkpoints.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="provider">The campaign random number provider.</param>
        /// <param name="queries">Mission eligibility and encounter probabilities.</param>
        /// <param name="betrayal">Checks for betrayal before the objective.</param>
        /// <param name="duels">Resolves confrontations between Force users.</param>
        /// <param name="jedi">Applies Force growth after evasion.</param>
        /// <param name="travel">Moves mission participants and returning passengers.</param>
        /// <param name="casualties">Applies deaths, captures and unit losses.</param>
        public MissionEncounterResolver(
            GameRoot game,
            IRandomNumberProvider provider,
            MissionQueries queries,
            MissionBetrayalResolver betrayal,
            DuelCommands duels,
            JediCommands jedi,
            MissionTravel travel,
            MissionCasualties casualties
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _betrayalResolver = betrayal ?? throw new ArgumentNullException(nameof(betrayal));
            _duelCommands = duels ?? throw new ArgumentNullException(nameof(duels));
            _jediCommands = jedi ?? throw new ArgumentNullException(nameof(jedi));
            _travel = travel ?? throw new ArgumentNullException(nameof(travel));
            _casualties = casualties ?? throw new ArgumentNullException(nameof(casualties));
            _forceEncounters = new MissionForceEncounterSelector(game.Config.Jedi, provider);
        }

        /// <summary>
        /// Resolves both departure encounter checkpoints at every participant origin.
        /// </summary>
        /// <param name="mission">The mission preparing to depart.</param>
        /// <param name="startingParticipants">The participant snapshot taken before encounters.</param>
        /// <param name="results">The result collection receiving encounter consequences.</param>
        /// <param name="foilingFactionInstanceID">The faction whose forces foiled the mission, or null when no encounter foils it.</param>
        /// <returns>True when a departure encounter foils the mission.</returns>
        internal bool ResolveDepartureEncounters(
            Mission mission,
            IReadOnlyList<IMissionParticipant> startingParticipants,
            List<GameResult> results,
            out string foilingFactionInstanceID
        )
        {
            foilingFactionInstanceID = null;
            List<Planet> origins = startingParticipants
                .Select(participant => participant.GetParentOfType<Planet>())
                .Where(planet => planet != null)
                .Distinct()
                .ToList();

            foreach (
                MissionEncounterPhase phase in MissionEncounterCalculator.DepartureEncounterPhases
            )
            {
                foreach (Planet origin in origins)
                {
                    List<IMissionParticipant> mainParticipants = mission
                        .GetMainParticipants()
                        .Where(participant =>
                            MissionEncounterCalculator.IsAtDepartureCheckpoint(
                                participant,
                                origin,
                                phase
                            )
                        )
                        .ToList();
                    if (mainParticipants.Count == 0)
                        continue;

                    List<IMissionParticipant> decoys = mission
                        .GetDecoyParticipants()
                        .Where(participant =>
                            MissionEncounterCalculator.IsAtDepartureCheckpoint(
                                participant,
                                origin,
                                phase
                            )
                        )
                        .ToList();
                    bool foiled = ResolveEncounter(
                        mission,
                        phase,
                        origin,
                        mainParticipants,
                        decoys,
                        results,
                        out foilingFactionInstanceID
                    );
                    if (foiled || mission.GetParent() == null)
                        return foiled;
                }
            }

            return false;
        }

        /// <summary>
        /// Resolves one mission encounter through the mission system's external services.
        /// </summary>
        /// <param name="mission">The mission executing its lifecycle.</param>
        /// <param name="phase">The encounter checkpoint being resolved.</param>
        /// <param name="results">The result collection receiving detection consequences.</param>
        /// <param name="foilingFactionInstanceID">The faction whose forces foiled the mission, or null when the foil was internal.</param>
        /// <returns>True when detection foils the mission.</returns>
        internal bool ResolveEncounter(
            Mission mission,
            MissionEncounterPhase phase,
            List<GameResult> results,
            out string foilingFactionInstanceID
        )
        {
            Planet planet = mission?.GetParent() as Planet;
            return ResolveEncounter(
                mission,
                phase,
                planet,
                mission?.GetMainParticipants(),
                mission?.GetDecoyParticipants(),
                results,
                out foilingFactionInstanceID
            );
        }

        /// <summary>
        /// Resolves one encounter for the participant group present at a planet.
        /// </summary>
        /// <param name="mission">The mission reaching an encounter checkpoint.</param>
        /// <param name="phase">The checkpoint being resolved.</param>
        /// <param name="planet">The planet where the encounter occurs.</param>
        /// <param name="mainParticipants">The primary team present at the encounter.</param>
        /// <param name="decoys">The decoy team present at the encounter.</param>
        /// <param name="results">The result collection receiving consequences.</param>
        /// <param name="foilingFactionInstanceID">The faction whose forces foiled the mission, or null when the foil was internal.</param>
        /// <returns>True when the encounter foils the mission.</returns>
        private bool ResolveEncounter(
            Mission mission,
            MissionEncounterPhase phase,
            Planet planet,
            IReadOnlyList<IMissionParticipant> mainParticipants,
            IReadOnlyList<IMissionParticipant> decoys,
            List<GameResult> results,
            out string foilingFactionInstanceID
        )
        {
            foilingFactionInstanceID = null;
            if (mission == null || planet == null || mainParticipants == null || decoys == null)
                return false;

            List<ISceneNode> detectors = _queries.GetDetectors(
                mission,
                planet,
                phase,
                out MissionForceEncounterScope scope
            );
            Dictionary<Officer, Officer> opponents = _forceEncounters
                .SelectPairs(
                    scope.GetParticipants(mainParticipants, decoys, _game.Config.Jedi),
                    scope.GetDefenders(_game.RegisteredOfficers, _game.Config.Jedi)
                )
                .ToDictionary(pair => pair.Participant, pair => pair.Defender);
            HashSet<Officer> primaryOfficers = mainParticipants.OfType<Officer>().ToHashSet();
            Officer foilingDefender = opponents
                .FirstOrDefault(pair => primaryOfficers.Contains(pair.Key))
                .Value;
            bool foiled = foilingDefender != null;
            foilingFactionInstanceID = foilingDefender?.GetOwnerInstanceID();
            if (!foiled && phase == MissionEncounterPhase.PreObjective)
            {
                foiled = _betrayalResolver.TryResolve(
                    mission,
                    out List<GameResult> betrayalResults
                );
                results.AddRange(betrayalResults);
            }

            ResolveForceEncounters(mission, decoys, opponents, results);
            if (mission.GetParent() == null)
            {
                _casualties.ApplyOfficerDeaths(results);
                return foiled;
            }
            if (
                phase
                is MissionEncounterPhase.DepartureStart
                    or MissionEncounterPhase.DepartureComplete
            )
            {
                foreach (IMissionParticipant decoy in decoys)
                {
                    if (
                        decoy is Officer officer
                        && opponents.ContainsKey(officer)
                        && (!MissionTravel.IsFreeParticipant(officer) || officer.InjuryPoints != 0)
                    )
                        mission.RemoveDecoyParticipant(officer);
                }
            }
            if (!foiled && detectors.Count > 0)
            {
                List<IMissionParticipant> availableDecoys = decoys
                    .Where(participant =>
                        MissionTravel.IsFreeParticipant(participant)
                        && (participant is not Officer officer || !opponents.ContainsKey(officer))
                    )
                    .ToList();
                List<IMissionParticipant> escapedDecoys = new();
                ResolveDecoys(
                    mission,
                    availableDecoys,
                    detectors,
                    planet,
                    phase
                        is MissionEncounterPhase.DepartureStart
                            or MissionEncounterPhase.DepartureComplete,
                    escapedDecoys,
                    results
                );
                var modifier = _queries.GetFoilChanceModifier(mission, mainParticipants);
                ISceneNode detector = detectors.FirstOrDefault(candidate =>
                    DoesDetectorFoilMission(mission, candidate, modifier, mainParticipants, planet)
                );
                if (detector != null)
                {
                    foiled = true;
                    foilingFactionInstanceID = detector.GetOwnerInstanceID();
                }
                foreach (IMissionParticipant decoy in escapedDecoys)
                    if (
                        (!foiled || MissionTravel.CanRemainAtMissionLocation(decoy, planet))
                        && decoy.GetParent() == mission
                        && mission.GetParent() != null
                    )
                        _travel.ReturnEscapedDecoy(decoy, planet, results);
            }

            if (foiled)
            {
                ResolveForceEncounters(mission, mainParticipants, opponents, results);
                if (mission.GetParent() != null)
                    ResolveFoiledParticipants(
                        mission,
                        mainParticipants,
                        opponents,
                        detectors,
                        planet,
                        results
                    );
            }
            _casualties.ApplyOfficerDeaths(results);
            return foiled;
        }

        /// <summary>
        /// Resolves the selected pairs for one participant role in major-officer and roster order.
        /// Paired officers do not take an additional ordinary detector confrontation.
        /// Stops when synchronous authored reactions remove the mission.
        /// </summary>
        /// <param name="mission">The mission that reached the checkpoint.</param>
        /// <param name="participants">The primary or decoy role being resolved.</param>
        /// <param name="opponents">The pairs selected before any consequences were applied.</param>
        /// <param name="results">The collection receiving completed encounter consequences.</param>
        private void ResolveForceEncounters(
            Mission mission,
            IReadOnlyList<IMissionParticipant> participants,
            IReadOnlyDictionary<Officer, Officer> opponents,
            List<GameResult> results
        )
        {
            foreach (
                Officer officer in participants
                    .OfType<Officer>()
                    .OrderBy(officer => officer.IsMain ? 0 : 1)
                    .ThenBy(officer => officer.RosterOrder)
            )
            {
                if (mission.GetParent() == null)
                    return;
                if (opponents.TryGetValue(officer, out Officer defender))
                    results.AddRange(
                        _duelCommands.Resolve(
                            officer,
                            defender,
                            sourceEventInstanceID: mission.SourceEventInstanceID
                        )
                    );
            }
        }

        /// <summary>
        /// Applies escape or capture consequences to a foiled mission's primary team.
        /// </summary>
        /// <param name="mission">The mission that was foiled.</param>
        /// <param name="mainParticipants">The primary participants exposed by the encounter.</param>
        /// <param name="opponents">The participants whose Force encounter replaces ordinary evasion.</param>
        /// <param name="detectors">The hostile detectors available for confrontations.</param>
        /// <param name="planet">The planet where the mission was foiled.</param>
        /// <param name="results">The result collection receiving encounter consequences.</param>
        private void ResolveFoiledParticipants(
            Mission mission,
            IReadOnlyList<IMissionParticipant> mainParticipants,
            IReadOnlyDictionary<Officer, Officer> opponents,
            IReadOnlyList<ISceneNode> detectors,
            Planet planet,
            List<GameResult> results
        )
        {
            if (!mission.AppliesFoiledParticipantConsequences)
                return;

            foreach (
                IMissionParticipant participant in mainParticipants
                    .Where(participant =>
                        participant is not Officer officer || !opponents.ContainsKey(officer)
                    )
                    .OrderBy(participant =>
                        participant is Officer { IsMain: true } ? 0
                        : participant is Officer ? 1
                        : 2
                    )
                    .ThenBy(participant => (participant as Officer)?.RosterOrder ?? 0)
                    .ToList()
            )
            {
                ResolveFoiledParticipant(mission, participant, detectors, planet, results);
            }
        }

        /// <summary>
        /// Rolls one hostile unit's attempt to foil a mission.
        /// </summary>
        /// <param name="mission">The mission attempting to remain undetected.</param>
        /// <param name="detector">The hostile unit making the detection attempt.</param>
        /// <param name="foilChanceModifier">The combined difficulty and officer trait adjustment.</param>
        /// <param name="mainParticipants">The primary team present at the encounter.</param>
        /// <param name="planet">The planet where detection occurs.</param>
        /// <returns>True when the detector foils the mission.</returns>
        private bool DoesDetectorFoilMission(
            Mission mission,
            ISceneNode detector,
            (double Points, double Percent) foilChanceModifier,
            IReadOnlyList<IMissionParticipant> mainParticipants,
            Planet planet
        )
        {
            if (mission == null || detector == null)
                return false;

            return RollProbability(
                _queries.GetFoilProbability(
                    mission,
                    detector,
                    foilChanceModifier,
                    mainParticipants,
                    planet
                )
            );
        }

        /// <summary>
        /// Rolls against a percentage probability.
        /// </summary>
        /// <param name="probability">The percentage chance of success.</param>
        /// <returns>True when the random roll succeeds.</returns>
        private bool RollProbability(double probability)
        {
            return probability > 0 && _provider.NextDouble() * 100 < probability;
        }

        /// <summary>
        /// Lets mission decoys confront detectors before any detector can foil the mission.
        /// A successful decoy removes that detector from this tick's remaining traversal.
        /// </summary>
        /// <param name="mission">The mission being checked.</param>
        /// <param name="availableDecoys">The mutable pool of decoys still participating in this encounter.</param>
        /// <param name="activeDetectors">The detectors that have not been diverted.</param>
        /// <param name="planet">The planet where detection occurs.</param>
        /// <param name="isDeparture">Whether the encounter occurs before travel begins.</param>
        /// <param name="escapedDecoys">Escaped decoys awaiting the encounter outcome.</param>
        /// <param name="results">The result collection receiving confrontation outcomes.</param>
        private void ResolveDecoys(
            Mission mission,
            List<IMissionParticipant> availableDecoys,
            List<ISceneNode> activeDetectors,
            Planet planet,
            bool isDeparture,
            List<IMissionParticipant> escapedDecoys,
            List<GameResult> results
        )
        {
            foreach (ISceneNode detector in activeDetectors.ToList())
            {
                if (availableDecoys.Count == 0)
                    return;

                IMissionParticipant decoy = availableDecoys[
                    _provider.NextInt(0, availableDecoys.Count)
                ];
                if (RollProbability(_queries.GetDecoyProbability(mission, decoy, detector, planet)))
                {
                    activeDetectors.Remove(detector);
                    continue;
                }

                availableDecoys.Remove(decoy);
                if (ResolveEvasion(mission, decoy, detector, planet, results))
                {
                    if (isDeparture)
                        mission.RemoveDecoyParticipant(decoy);
                    else
                        escapedDecoys.Add(decoy);
                }
            }
        }

        /// <summary>
        /// Applies the post-foil confrontation to one mission participant.
        /// </summary>
        /// <param name="mission">The mission whose participant was detected.</param>
        /// <param name="participant">The exposed participant.</param>
        /// <param name="detectors">The detectors that were not diverted.</param>
        /// <param name="planet">The mission planet.</param>
        /// <param name="results">Collection to append generated results to.</param>
        private void ResolveFoiledParticipant(
            Mission mission,
            IMissionParticipant participant,
            IReadOnlyList<ISceneNode> detectors,
            Planet planet,
            List<GameResult> results
        )
        {
            if (!MissionTravel.IsFreeParticipant(participant))
                return;

            ISceneNode detector =
                detectors.Count == 0 ? null : detectors[_provider.NextInt(0, detectors.Count)];
            if (detector != null)
                ResolveEvasion(mission, participant, detector, planet, results);
        }

        /// <summary>
        /// Resolves whether a participant evades the detector that confronted them.
        /// </summary>
        /// <param name="mission">The mission whose participant was detected.</param>
        /// <param name="participant">The participant attempting to evade.</param>
        /// <param name="detector">The detector confronting the participant.</param>
        /// <param name="planet">The planet where the confrontation occurs.</param>
        /// <param name="results">The result collection receiving capture or destruction outcomes.</param>
        /// <returns>True when the participant escaped the confrontation.</returns>
        private bool ResolveEvasion(
            Mission mission,
            IMissionParticipant participant,
            ISceneNode detector,
            Planet planet,
            List<GameResult> results
        )
        {
            Officer commander = mission.FindDetectorCommander(detector, planet);
            int defenderCombat = commander?.GetEffectiveRating(SkillRating.Combat) ?? 0;
            double evasionChance = _queries.GetEvasionProbability(participant, defenderCombat);
            bool evaded = _provider.NextDouble() * 100 < evasionChance;
            if (participant is SpecialForces specialForces)
            {
                if (!evaded)
                {
                    mission.RemoveParticipant(specialForces);
                    _casualties.DestroySpecialForces(specialForces, planet, results);
                }
                return evaded;
            }

            if (participant is not Officer officer || officer.IsCaptured || officer.IsKilled)
                return false;

            ISceneNode opposingUnit = commander ?? detector;
            bool killed = Mission.ApplyEvasionInjury(
                officer,
                opposingUnit,
                planet,
                _game,
                _provider,
                results
            );
            if (evaded)
            {
                ForceExperienceResult growth = _jediCommands.ApplyCaptureEvasionGrowth(
                    officer,
                    mission.SourceEventInstanceID
                );
                if (growth != null)
                    results.Add(growth);
            }
            if (killed)
                return false;
            if (evaded)
            {
                return true;
            }

            _casualties.CaptureOfficer(
                officer,
                opposingUnit.GetOwnerInstanceID(),
                planet,
                results,
                opposingUnit
            );
            return false;
        }
    }
}
