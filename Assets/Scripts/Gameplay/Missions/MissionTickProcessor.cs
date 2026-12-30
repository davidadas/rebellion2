using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Advances active missions during a game tick.
    /// </summary>
    internal sealed class MissionTickProcessor : ITickProcessor
    {
        private readonly MissionCommands _commands;
        private readonly MissionParticipants _participants;
        private readonly MissionEncounterResolver _encounters;

        /// <summary>
        /// Advances active missions during a game tick.
        /// </summary>
        /// <param name="commands">Mission lifecycle operations.</param>
        /// <param name="participants">Updates the roster when participants leave a mission.</param>
        /// <param name="encounters">Resolves encounters at mission checkpoints.</param>
        public MissionTickProcessor(
            MissionCommands commands,
            MissionParticipants participants,
            MissionEncounterResolver encounters
        )
        {
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _participants = participants ?? throw new ArgumentNullException(nameof(participants));
            _encounters = encounters ?? throw new ArgumentNullException(nameof(encounters));
        }

        /// <summary>
        /// Advances every active mission.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>The mission results produced during the tick.</returns>
        public IReadOnlyList<GameResult> ProcessTick(GameRoot game)
        {
            List<GameResult> results = new List<GameResult>();
            foreach (var step in ProcessTickIncrementally(game))
                results.AddRange(step.Results);

            return results;
        }

        /// <summary>
        /// Advances active missions in scene order and identifies the batches that must settle before
        /// the next mission observes the game state.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <param name="beginObjective">Optional handler for objectives that reach the participant roll.</param>
        /// <returns>Ordered settlement batches, suspending on an incomplete objective before applying it.</returns>
        internal IEnumerable<(
            IReadOnlyList<GameResult> Results,
            bool RequiresImmediateSettlement,
            Task Pending
        )> ProcessTickIncrementally(
            GameRoot game,
            Func<Mission, Task<MissionAttempt>> beginObjective = null
        )
        {
            List<GameResult> results = new List<GameResult>();
            Dictionary<string, bool> recruitmentAvailabilityBefore =
                GetRecruitmentAvailabilityByFaction(game);
            foreach (Mission mission in game.GetSceneNodesByType<Mission>())
            {
                if (mission.GetParent() == null)
                    continue;

                List<GameResult> missionResults = AdvanceMission(game, mission, out bool ready);
                if (ready)
                {
                    Task<MissionAttempt> attempt = beginObjective?.Invoke(mission);
                    if (attempt?.IsCompleted == false)
                        yield return (null, false, attempt);
                    _commands.CompleteObjective(
                        mission,
                        missionResults,
                        attempt?.GetAwaiter().GetResult()
                    );
                    CompleteStep(mission, missionResults);
                }
                if (missionResults.Count == 0)
                    continue;

                results.AddRange(missionResults);
                yield return (missionResults, true, null);
            }

            int resultCountBeforeRecruitment = results.Count;
            AddRecruitmentExhaustedResults(game, results, recruitmentAvailabilityBefore);
            if (results.Count > resultCountBeforeRecruitment)
            {
                yield return (
                    results.GetRange(
                        resultCountBeforeRecruitment,
                        results.Count - resultCountBeforeRecruitment
                    ),
                    false,
                    null
                );
            }
        }

        /// <summary>
        /// Advances one attached mission through its current lifecycle step.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <param name="mission">The mission to advance.</param>
        /// <param name="ready">True if the objective is due and has survived all interception checks.</param>
        /// <returns>The results produced while advancing the mission.</returns>
        private List<GameResult> AdvanceMission(GameRoot game, Mission mission, out bool ready)
        {
            ready = false;
            if (mission == null || mission.GetParent() == null)
                return new List<GameResult>();
            List<GameResult> results = new List<GameResult>();
            List<Officer> killedParticipants = null;
            foreach (IMissionParticipant participant in mission.GetMainParticipants(true))
            {
                if (participant is Officer { IsKilled: true } officer)
                    (killedParticipants ??= new List<Officer>()).Add(officer);
            }
            foreach (IMissionParticipant participant in mission.GetDecoyParticipants(true))
            {
                if (participant is Officer { IsKilled: true } officer)
                    (killedParticipants ??= new List<Officer>()).Add(officer);
            }
            if (killedParticipants != null)
            {
                _participants.RemoveUnavailableParticipants(mission, killedParticipants, results);
                if (mission.GetParent() == null)
                    return CompleteStep(mission, results);
            }

            MissionCompletionReason? abortReason = mission.GetAbortReason(game);
            if (abortReason.HasValue)
            {
                _commands.EndUnsuccessfulMission(
                    mission,
                    MissionOutcome.Failed,
                    abortReason.Value,
                    results
                );
                return CompleteStep(mission, results);
            }

            if (mission.IsWaitingForParticipants())
                return results;

            List<IMissionParticipant> participantsBeforeDetection = mission.GetAllParticipants();
            bool wasDetected = false;
            string foilingFactionInstanceID = null;
            if (!mission.DetectionResolved)
            {
                wasDetected = _encounters.ResolveEncounter(
                    mission,
                    MissionEncounterPhase.Arrival,
                    results,
                    out foilingFactionInstanceID
                );
                mission.DetectionResolved = !wasDetected;
                if (mission.GetParent() == null)
                    return CompleteStep(mission, results);
            }
            if (wasDetected)
            {
                _commands.EndUnsuccessfulMission(
                    mission,
                    MissionOutcome.Foiled,
                    MissionCompletionReason.Foiled,
                    results,
                    participantsBeforeDetection,
                    foilingFactionInstanceID
                );
                return CompleteStep(mission, results);
            }

            mission.IncrementProgress();
            if (!mission.IsComplete())
                return CompleteStep(mission, results);

            participantsBeforeDetection = mission.GetAllParticipants();
            if (!mission.PreObjectiveEncounterResolved)
            {
                mission.PreObjectiveEncounterResolved = true;
                wasDetected = _encounters.ResolveEncounter(
                    mission,
                    MissionEncounterPhase.PreObjective,
                    results,
                    out foilingFactionInstanceID
                );
                if (mission.GetParent() == null)
                    return CompleteStep(mission, results);
            }
            if (wasDetected)
            {
                _commands.EndUnsuccessfulMission(
                    mission,
                    MissionOutcome.Foiled,
                    MissionCompletionReason.Foiled,
                    results,
                    participantsBeforeDetection,
                    foilingFactionInstanceID
                );
                return CompleteStep(mission, results);
            }

            ready = true;
            return results;
        }

        /// <summary>
        /// Stamps every result with its mission before returning the completed lifecycle step.
        /// </summary>
        /// <param name="mission">The mission that produced the results.</param>
        /// <param name="results">The results produced during the lifecycle step.</param>
        /// <returns>The stamped result list.</returns>
        private static List<GameResult> CompleteStep(Mission mission, List<GameResult> results)
        {
            foreach (GameResult result in results)
                mission.SetResultMissionID(result);
            return results;
        }

        /// <summary>
        /// Captures whether each faction has officers available for recruitment.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <returns>Recruitment availability keyed by faction instance ID.</returns>
        private static Dictionary<string, bool> GetRecruitmentAvailabilityByFaction(GameRoot game)
        {
            return game.GetFactions()
                .ToDictionary(
                    faction => faction.InstanceID,
                    faction => HasRecruitmentCandidates(game, faction)
                );
        }

        /// <summary>
        /// Returns whether a faction has unrecruited officers available.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <param name="faction">The faction to inspect.</param>
        /// <returns>True when at least one unrecruited officer may join the faction.</returns>
        private static bool HasRecruitmentCandidates(GameRoot game, Faction faction)
        {
            return faction != null && game.GetUnrecruitedOfficers(faction.InstanceID).Count > 0;
        }

        /// <summary>
        /// Appends recruitment exhaustion results for factions that exhausted recruitment this tick.
        /// </summary>
        /// <param name="game">The game state being advanced.</param>
        /// <param name="results">The mission results produced this tick.</param>
        /// <param name="recruitmentAvailabilityBefore">Recruitment availability captured before missions advanced.</param>
        private static void AddRecruitmentExhaustedResults(
            GameRoot game,
            List<GameResult> results,
            Dictionary<string, bool> recruitmentAvailabilityBefore
        )
        {
            foreach (Faction faction in game.GetFactions())
            {
                bool hadCandidates =
                    recruitmentAvailabilityBefore != null
                    && recruitmentAvailabilityBefore.TryGetValue(faction.InstanceID, out bool had)
                    && had;
                bool hasCandidates = HasRecruitmentCandidates(game, faction);

                if (!hadCandidates || hasCandidates)
                    continue;

                results.Add(
                    new RecruitmentExhaustedResult
                    {
                        Faction = faction,
                        Planet = GetRecruitmentExhaustedPlanet(results, faction),
                        Tick = game.CurrentTick,
                    }
                );
            }
        }

        /// <summary>
        /// Returns the planet associated with the recruitment exhaustion message.
        /// </summary>
        /// <param name="results">The mission results produced this tick.</param>
        /// <param name="faction">The faction whose recruitment pool was exhausted.</param>
        /// <returns>The most relevant recruitment planet, or null if none can be resolved.</returns>
        private static Planet GetRecruitmentExhaustedPlanet(
            IEnumerable<GameResult> results,
            Faction faction
        )
        {
            Planet recruitedPlanet = results
                .OfType<OfficerRecruitedResult>()
                .Where(result => result.Faction?.InstanceID == faction.InstanceID)
                .Select(result => result.Planet)
                .LastOrDefault(planet => planet != null);
            if (recruitedPlanet != null)
                return recruitedPlanet;

            return results
                .OfType<MissionCompletedResult>()
                .Where(result =>
                    result.Outcome == MissionOutcome.Success
                    && IsRecruitmentMissionResult(result, faction)
                )
                .Select(result => result.Mission?.GetParent() as Planet)
                .LastOrDefault(planet => planet != null);
        }

        /// <summary>
        /// Returns whether the mission completion result belongs to a recruitment mission for the faction.
        /// </summary>
        /// <param name="result">The mission completion result to inspect.</param>
        /// <param name="faction">The faction whose recruitment mission is being matched.</param>
        /// <returns>True when the result is for the faction's recruitment mission.</returns>
        private static bool IsRecruitmentMissionResult(
            MissionCompletedResult result,
            Faction faction
        )
        {
            return result?.Mission?.OwnerInstanceID == faction.InstanceID
                && (
                    result.MissionTypeID == RecruitmentMission.MissionTypeID
                    || result.Mission.ConfigKey == RecruitmentMission.MissionTypeID
                );
        }
    }
}
