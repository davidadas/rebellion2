using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Reports officer status, recruitment, betrayal and Force events.
    /// </summary>
    internal sealed class OfficerMessages
    {
        private readonly MessageComposer _composer;

        /// <summary>
        /// Uses the message definitions for the current campaign.
        /// </summary>
        /// <param name="composer">Shared definition selection and message formatting.</param>
        internal OfficerMessages(MessageComposer composer)
        {
            _composer = composer;
        }

        /// <summary>
        /// Adds Force-assisted traitor discovery reports.
        /// </summary>
        /// <param name="results">The traitor discovery results to process.</param>
        /// <param name="game">The game state used to resolve recipients and opposing factions.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        internal void AddTraitorDiscoveryMessages(
            IEnumerable<TraitorDiscoveredResult> results,
            GameRoot game,
            List<MessageDelivery> deliveries
        )
        {
            foreach (TraitorDiscoveredResult result in results)
            {
                Faction faction = MessageComposer.GetOwnerFaction(
                    game,
                    result.DiscoveredBy ?? result.Officer
                );
                Faction opposingFaction = game
                    ?.GetFactions()
                    .FirstOrDefault(candidate => candidate.InstanceID != faction?.InstanceID);
                Planet planet = GetOfficerPlanet(result.Officer, result.Context);
                Officer discoverer = result.DiscoveredBy as Officer;
                MessageDelivery message = MessageComposer.WithAdvisorSubject(
                    MessageComposer.WithEventLocation(
                        _composer.CreateMessage(
                            _composer.GetDefinition(MessageResultType.TraitorDiscovered),
                            faction,
                            new Dictionary<string, string>
                            {
                                {
                                    "discoverer",
                                    MessageComposer.GetDisplayName(result.DiscoveredBy)
                                        ?? string.Empty
                                },
                                { "traitor", result.Officer?.GetDisplayName() ?? string.Empty },
                                { "enemy", opposingFaction?.GetDisplayName() ?? string.Empty },
                            },
                            overlayImagePath: MessageComposer.GetMessageImagePath(discoverer),
                            officerVoicePath: discoverer?.GetVoicePath(
                                OfficerVoiceLineType.TraitorDiscovered,
                                game?.Random
                            )
                        ),
                        planet,
                        result.Officer,
                        discoverer
                    ),
                    AdvisorSubjectNotification.Report,
                    discoverer
                );
                MessageComposer.AddDelivery(deliveries, faction, message);
            }
        }

        /// <summary>
        /// Creates an officer status message.
        /// </summary>
        /// <param name="resultType">The message result type to use.</param>
        /// <param name="faction">The faction that should receive the message.</param>
        /// <param name="officer">The officer described by the message.</param>
        /// <param name="planet">The planet associated with the officer state.</param>
        /// <param name="game">The game state used for voice selection randomness.</param>
        /// <param name="captor">The captor at the time the reported event occurred.</param>
        /// <returns>The officer status message, or null when no matching definition exists.</returns>
        private MessageDelivery CreateOfficerMessage(
            MessageResultType resultType,
            Faction faction,
            Officer officer,
            Planet planet,
            GameRoot game,
            Faction captor = null
        )
        {
            if (officer == null)
                return null;

            MessageDefinition definition = _composer.GetDefinition(resultType);
            MessageDelivery message = MessageComposer.WithEventLocation(
                _composer.CreateMessage(
                    definition,
                    faction,
                    new Dictionary<string, string>
                    {
                        { "officer", officer.GetDisplayName() ?? string.Empty },
                        {
                            "captor",
                            (
                                captor ?? MessageComposer.GetFaction(game, officer.CaptorInstanceID)
                            )?.GetDisplayName() ?? string.Empty
                        },
                        { "system", planet?.GetDisplayName() ?? string.Empty },
                    },
                    imageFaction: MessageComposer.GetOwnerFaction(game, officer),
                    overlayImagePath: MessageComposer.GetMessageImagePath(officer),
                    officerVoicePath: GetOfficerMessageVoicePath(resultType, officer, game)
                ),
                planet,
                officer
            );
            AdvisorSubjectNotification notification = resultType switch
            {
                MessageResultType.OfficerCaptured => AdvisorSubjectNotification.Captured,
                MessageResultType.EnemyOfficerCaptured => AdvisorSubjectNotification.Captured,
                MessageResultType.OfficerReleased => AdvisorSubjectNotification.Released,
                MessageResultType.OfficerRecruited => AdvisorSubjectNotification.Report,
                MessageResultType.OfficerInjured => AdvisorSubjectNotification.Report,
                MessageResultType.OfficerRecovered => AdvisorSubjectNotification.Report,
                MessageResultType.OfficerKilled => AdvisorSubjectNotification.Report,
                MessageResultType.OfficerAssassinated => AdvisorSubjectNotification.Report,
                _ => AdvisorSubjectNotification.None,
            };
            message = MessageComposer.WithAdvisorSubject(message, notification, officer);
            return resultType == MessageResultType.EnemyOfficerReleased
                ? MessageComposer.WithAdvisorNotification(
                    message,
                    AdvisorNotificationType.PrisonerEscaped
                )
                : message;
        }

        /// <summary>
        /// Creates a force growth message for an officer.
        /// </summary>
        /// <param name="faction">The faction that owns the officer.</param>
        /// <param name="result">The force experience result.</param>
        /// <param name="game">The game state used to resolve rank labels.</param>
        /// <returns>The force growth message, or null when no matching definition exists.</returns>
        private MessageDelivery CreateForceGrowth(
            Faction faction,
            ForceProgressionResult result,
            GameRoot game
        )
        {
            if (result?.Officer == null)
                return null;

            return MessageComposer.WithAdvisorSubject(
                MessageComposer.WithEventLocation(
                    _composer.CreateMessage(
                        _composer.GetDefinition(MessageResultType.ForceGrowth),
                        faction,
                        new Dictionary<string, string>
                        {
                            {
                                "rank",
                                GetForceRankText(
                                    result.CurrentForceRank,
                                    result.Officer.IsForceSensitive,
                                    game
                                )
                            },
                        },
                        overlayImagePath: MessageComposer.GetMessageImagePath(result.Officer),
                        officerVoicePath: result.Officer.GetVoicePath(
                            OfficerVoiceLineType.ForceGrowth,
                            game?.Random
                        )
                    ),
                    result.Officer.GetParentOfType<Planet>(),
                    result.Officer
                ),
                AdvisorSubjectNotification.Report,
                result.Officer
            );
        }

        /// <summary>
        /// Creates a report identifying an officer whose Force potential was discovered.
        /// </summary>
        /// <param name="faction">The faction receiving the report.</param>
        /// <param name="result">The Force discovery result.</param>
        /// <param name="game">The game state used to evaluate the discoverer's training rank.</param>
        /// <returns>The Force discovery message, or null when the result is incomplete.</returns>
        private MessageDelivery CreateForceUserDiscovered(
            Faction faction,
            ForceDiscoveryResult result,
            GameRoot game
        )
        {
            if (result?.Officer == null || result.Discoverer == null)
                return null;

            bool canTrain = JediTrainingMission.CanLeadTraining(result.Discoverer, game);
            MessageResultType resultType = canTrain
                ? MessageResultType.ForceUserDiscovered
                : MessageResultType.ForceUserDiscoveredByStudent;

            return MessageComposer.WithEventLocation(
                _composer.CreateMessage(
                    _composer.GetDefinition(resultType, gameObjectTypeId: result.Officer.TypeID),
                    faction,
                    new Dictionary<string, string>
                    {
                        { "officer", result.Officer.GetDisplayName() ?? string.Empty },
                    },
                    overlayImagePath: MessageComposer.GetMessageImagePath(result.Discoverer),
                    officerVoicePath: result.Discoverer.GetVoicePath(
                        OfficerVoiceLineType.ForceDiscoveryReport,
                        game?.Random
                    )
                ),
                GetOfficerPlanet(result.Officer),
                result.Officer
            );
        }

        /// <summary>
        /// Creates a message when recruitment can no longer continue because no candidates remain.
        /// </summary>
        /// <param name="result">The recruitment exhausted result.</param>
        /// <returns>The recruitment exhausted message, or null when the result does not match.</returns>
        private MessageDelivery CreateRecruitmentExhausted(RecruitmentExhaustedResult result)
        {
            if (result?.Faction == null)
                return null;

            return MessageComposer.WithEventLocation(
                _composer.CreateMessage(
                    _composer.GetDefinition(MessageResultType.RecruitmentExhausted),
                    result.Faction,
                    new Dictionary<string, string>()
                ),
                result.Planet
            );
        }

        /// <summary>
        /// Adds messages for side-level recruitment exhaustion results.
        /// </summary>
        /// <param name="results">The recruitment exhausted results to process.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        internal void AddRecruitmentMessages(
            IEnumerable<RecruitmentExhaustedResult> results,
            List<MessageDelivery> deliveries
        )
        {
            foreach (RecruitmentExhaustedResult result in results)
                MessageComposer.AddDelivery(
                    deliveries,
                    result.Faction,
                    CreateRecruitmentExhausted(result)
                );
        }

        /// <summary>
        /// Adds messages for officer recruitment, capture, injury, recovery, and death results.
        /// </summary>
        /// <param name="recruitedResults">The officer recruitment results to process.</param>
        /// <param name="captureResults">The officer capture state results to process.</param>
        /// <param name="injuredResults">The officer injury results to process.</param>
        /// <param name="killedResults">The officer death results to process.</param>
        /// <param name="missionResults">The mission results in the current batch.</param>
        /// <param name="game">The game state used to resolve recipient factions.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        internal void AddOfficerMessages(
            IEnumerable<OfficerRecruitedResult> recruitedResults,
            IEnumerable<OfficerCaptureStateResult> captureResults,
            IEnumerable<OfficerInjuredResult> injuredResults,
            IEnumerable<OfficerKilledResult> killedResults,
            IEnumerable<MissionCompletedResult> missionResults,
            GameRoot game,
            List<MessageDelivery> deliveries
        )
        {
            OfficerKilledResult[] killedArray =
                killedResults?.ToArray() ?? Array.Empty<OfficerKilledResult>();
            HashSet<string> killedOfficerIDs = killedArray
                .Select(result => result.TargetOfficer?.InstanceID)
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet();
            HashSet<string> reportedRecruitmentOfficerIDs = (
                missionResults ?? Enumerable.Empty<MissionCompletedResult>()
            )
                .Where(result =>
                    result.Outcome == MissionOutcome.Success
                    && result.Mission?.ConfigKey == RecruitmentMission.MissionTypeID
                )
                .Select(result =>
                    MessageComposer.GetMissionRelatedOfficerInstanceID(result.Mission)
                )
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet();
            foreach (OfficerRecruitedResult result in recruitedResults)
            {
                if (
                    reportedRecruitmentOfficerIDs.Contains(
                        result.Officer?.InstanceID ?? string.Empty
                    )
                )
                {
                    continue;
                }

                Planet planet = result.Planet ?? GetOfficerPlanet(result.Officer);
                MessageComposer.AddDelivery(
                    deliveries,
                    result.Faction,
                    CreateOfficerMessage(
                        MessageResultType.OfficerRecruited,
                        result.Faction,
                        result.Officer,
                        planet,
                        game
                    )
                );
            }

            foreach (OfficerCaptureStateResult result in captureResults)
            {
                Officer officer = GetCaptureStateOfficer(result);
                Faction ownerFaction = MessageComposer.GetOwnerFaction(game, officer);
                // Custody can change again before this batch is delivered.
                Faction captorFaction = MessageComposer.GetFaction(
                    game,
                    result.CaptorInstanceID
                        ?? (result.IsCaptured ? officer?.CaptorInstanceID : null)
                );
                Planet planet = GetOfficerPlanet(officer, result.Context);
                MessageComposer.AddDelivery(
                    deliveries,
                    ownerFaction,
                    CreateOfficerMessage(
                        result.IsCaptured
                            ? MessageResultType.OfficerCaptured
                            : MessageResultType.OfficerReleased,
                        ownerFaction,
                        officer,
                        planet,
                        game,
                        captorFaction
                    )
                );

                if (captorFaction?.InstanceID == ownerFaction?.InstanceID)
                    continue;

                MessageComposer.AddDelivery(
                    deliveries,
                    captorFaction,
                    CreateOfficerMessage(
                        result.IsCaptured
                            ? MessageResultType.EnemyOfficerCaptured
                            : MessageResultType.EnemyOfficerReleased,
                        captorFaction,
                        officer,
                        planet,
                        game,
                        captorFaction
                    )
                );
            }

            foreach (OfficerInjuredResult result in injuredResults)
            {
                if (
                    result.Severity > 0
                    && (
                        result.PreviousInjuryPoints > 0
                        || killedOfficerIDs.Contains(result.Officer?.InstanceID ?? string.Empty)
                    )
                )
                {
                    continue;
                }

                Faction faction = MessageComposer.GetOwnerFaction(game, result.Officer);
                Planet planet =
                    (result.ReportContext as DuelResult)?.Location
                    ?? GetOfficerPlanet(result.Officer, result.ParentAtInjury);
                MessageComposer.AddDelivery(
                    deliveries,
                    faction,
                    CreateOfficerMessage(
                        result.Severity > 0
                            ? MessageResultType.OfficerInjured
                            : MessageResultType.OfficerRecovered,
                        faction,
                        result.Officer,
                        planet,
                        game
                    )
                );
            }

            foreach (OfficerKilledResult result in killedArray)
            {
                Faction faction = MessageComposer.GetOwnerFaction(game, result.TargetOfficer);
                Planet planet = GetOfficerPlanet(result.TargetOfficer, result.Context);
                MessageComposer.AddDelivery(
                    deliveries,
                    faction,
                    CreateOfficerMessage(
                        result is OfficerAssassinatedResult
                            ? MessageResultType.OfficerAssassinated
                            : MessageResultType.OfficerKilled,
                        faction,
                        result.TargetOfficer,
                        planet,
                        game
                    )
                );
            }
        }

        /// <summary>
        /// Adds Force progression messages for initialized ranks not covered by discovery messages.
        /// </summary>
        /// <param name="experienceResults">The force experience results to process.</param>
        /// <param name="discoveryResults">The force discovery results in the current batch.</param>
        /// <param name="game">The game state used to resolve recipient factions and rank labels.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        internal void AddForceMessages(
            IEnumerable<ForceProgressionResult> experienceResults,
            IEnumerable<ForceDiscoveryResult> discoveryResults,
            GameRoot game,
            List<MessageDelivery> deliveries
        )
        {
            ForceDiscoveryResult[] discoveryArray = (
                discoveryResults ?? Enumerable.Empty<ForceDiscoveryResult>()
            ).ToArray();
            HashSet<string> discoveredOfficerIDs = discoveryArray
                .Where(result => result.EventType == ForceEventType.ForceUserDiscovered)
                .Select(result => result.Officer?.InstanceID)
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet();

            foreach (
                ForceDiscoveryResult result in discoveryArray.Where(result =>
                    result.EventType == ForceEventType.ForceUserDiscovered
                )
            )
            {
                Faction faction = MessageComposer.GetOwnerFaction(game, result.Discoverer);
                MessageComposer.AddDelivery(
                    deliveries,
                    faction,
                    CreateForceUserDiscovered(faction, result, game)
                );
            }

            foreach (ForceProgressionResult result in experienceResults)
            {
                if (discoveredOfficerIDs.Contains(result.Officer?.InstanceID ?? string.Empty))
                    continue;

                if (!ShouldCreateForceGrowthMessage(result))
                    continue;

                Faction faction = MessageComposer.GetOwnerFaction(game, result.Officer);
                MessageComposer.AddDelivery(
                    deliveries,
                    faction,
                    CreateForceGrowth(faction, result, game)
                );
            }
        }

        /// <summary>
        /// Resolves officer audio for a personnel message result.
        /// </summary>
        /// <param name="resultType">The personnel message result type.</param>
        /// <param name="officer">The officer represented by the message.</param>
        /// <param name="game">The game state used to select officer audio.</param>
        /// <returns>The matching voice path, or null when no line applies.</returns>
        private static string GetOfficerMessageVoicePath(
            MessageResultType resultType,
            Officer officer,
            GameRoot game
        )
        {
            OfficerVoiceLineType? voiceLineType = resultType switch
            {
                MessageResultType.OfficerRecruited => OfficerVoiceLineType.PersonnelArrived,
                MessageResultType.OfficerReleased => OfficerVoiceLineType.Released,
                MessageResultType.OfficerRecovered => OfficerVoiceLineType.Recovered,
                _ => null,
            };
            return voiceLineType.HasValue
                ? officer?.GetVoicePath(voiceLineType.Value, game?.Random)
                : null;
        }

        /// <summary>
        /// Gets the display label for a force rank.
        /// </summary>
        /// <param name="forceRank">The numeric force rank to label.</param>
        /// <param name="isJedi">Whether the officer is a Jedi.</param>
        /// <param name="game">The game state containing Jedi rank configuration.</param>
        /// <returns>The force rank label.</returns>
        private static string GetForceRankText(int forceRank, bool isJedi, GameRoot game)
        {
            GameConfig.JediConfig config = game?.Config?.Jedi;
            if (config == null || !isJedi)
                return "None";

            return config.GetRankLabel(forceRank) switch
            {
                ForceRankLabel.ForceMaster => "Jedi Master",
                ForceRankLabel.ForceKnight => "Jedi Knight",
                ForceRankLabel.ForceStudent => "Jedi Student",
                ForceRankLabel.Trainee => "Trainee",
                ForceRankLabel.Novice => "Novice",
                _ => "None",
            };
        }

        /// <summary>
        /// Checks whether a force experience result should produce a rank-change message.
        /// </summary>
        /// <param name="result">The force experience result.</param>
        /// <returns>True when one nonzero effective rank changes to another; otherwise false.</returns>
        private static bool ShouldCreateForceGrowthMessage(ForceProgressionResult result)
        {
            if (result?.Officer == null)
                return false;

            int previousRank = result.PreviousForceRank;
            int currentRank = result.CurrentForceRank;
            return previousRank != 0 && currentRank != 0 && previousRank != currentRank;
        }

        /// <summary>
        /// Gets the officer whose capture state changed.
        /// </summary>
        /// <param name="result">The capture state result.</param>
        /// <returns>The officer whose capture state changed, or null when none is available.</returns>
        private static Officer GetCaptureStateOfficer(OfficerCaptureStateResult result)
        {
            return result?.TargetOfficer ?? result?.CapturedOfficer ?? result?.LinkedOfficer;
        }

        /// <summary>
        /// Gets the planet associated with an officer result.
        /// </summary>
        /// <param name="officer">The officer to locate.</param>
        /// <param name="context">The optional result context.</param>
        /// <returns>The associated planet, or null when none can be resolved.</returns>
        private static Planet GetOfficerPlanet(Officer officer, IGameEntity context = null)
        {
            return GetResultPlanet(context)
                ?? officer?.GetParentOfType<Planet>()
                ?? officer?.GetLastParent() as Planet;
        }

        /// <summary>
        /// Gets the planet associated with a result entity.
        /// </summary>
        /// <param name="entity">The entity to resolve to a planet.</param>
        /// <returns>The associated planet, or null when none can be resolved.</returns>
        private static Planet GetResultPlanet(IGameEntity entity)
        {
            if (entity is Planet planet)
                return planet;

            if (entity is ISceneNode sceneNode)
                return sceneNode.GetParentOfType<Planet>() ?? sceneNode.GetLastParent() as Planet;

            return null;
        }
    }
}
