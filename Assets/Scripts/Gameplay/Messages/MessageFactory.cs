using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Holds resolved message content and its transient delivery context.
    /// A supplied report receives the content only when delivery reaches this item.
    /// </summary>
    public sealed class MessageDelivery
    {
        public Faction Recipient { get; set; }
        public Message Message { get; set; }
        public Message ExistingMessage { get; set; }
        public AdvisorNotification AdvisorNotification { get; set; }
        public AdvisorNotificationType NotificationType { get; set; }
        public AdvisorSubjectNotification AdvisorSubjectNotification { get; set; }
        public string AdvisorSubjectTypeID { get; set; }
        public string SourceEventInstanceID { get; set; }
    }

    #region Core
    /// <summary>
    /// Builds faction message deliveries from game results and configured message definitions.
    /// </summary>
    public partial class MessageFactory
    {
        private readonly MessageDefinition[] _definitions;
        private readonly MessageTemplateBuilder _templateBuilder = new MessageTemplateBuilder();

        /// <summary>
        /// Creates a message factory backed by the supplied message definitions.
        /// </summary>
        /// <param name="definitions">Shared, read-only definitions used to select templates and images.</param>
        public MessageFactory(IEnumerable<MessageDefinition> definitions)
        {
            _definitions = definitions?.ToArray() ?? Array.Empty<MessageDefinition>();
        }

        /// <summary>
        /// Constructs a resolved message or applies its presentation to a supplied report.
        /// This does not attach the message to a faction or assign its delivery tick.
        /// </summary>
        /// <param name="delivery">The resolved text, presentation, and optional report.</param>
        /// <returns>The message ready for delivery.</returns>
        public Message CreateMessage(MessageDelivery delivery)
        {
            Message content = delivery.Message;
            Message message = delivery.ExistingMessage ?? content;
            message.Type = content.Type;
            message.ResultType = content.ResultType;
            message.Title = content.Title;
            message.Body = content.Body;
            message.DisplayName = content.Title;
            message.BackgroundImageKey = content.BackgroundImageKey;
            message.DisplayImagePath = content.DisplayImagePath;
            message.OverlayImagePath = content.OverlayImagePath;
            message.OverlayImageFallbackPath = content.OverlayImageFallbackPath;
            message.BackgroundAudioPath = content.BackgroundAudioPath;
            message.OfficerVoicePath = content.OfficerVoicePath;
            message.EventLocationInstanceID = content.EventLocationInstanceID;
            message.NavigationTargetInstanceID = content.NavigationTargetInstanceID;
            message.NavigationSecondaryTargetInstanceID =
                content.NavigationSecondaryTargetInstanceID;
            message.MissionInstanceID = content.MissionInstanceID;
            message.MissionContinuationPending = content.MissionContinuationPending;
            return message;
        }

        /// <summary>
        /// Creates messages for the factions affected by the supplied game results.
        /// </summary>
        /// <param name="results">The game results to translate into message deliveries.</param>
        /// <param name="game">The game state used to resolve affected factions and display names.</param>
        /// <returns>The messages to add to each recipient faction.</returns>
        public List<MessageDelivery> CreateMessages(IEnumerable<GameResult> results, GameRoot game)
        {
            GameResult[] batch =
                results?.Where(result => result != null).ToArray() ?? Array.Empty<GameResult>();
            MissionCompletedResult[] missionResults = batch
                .OfType<MissionCompletedResult>()
                .ToArray();
            OfficerKilledResult[] killedResults = batch.OfType<OfficerKilledResult>().ToArray();
            ForceDiscoveryResult[] forceDiscoveryResults = batch
                .OfType<ForceDiscoveryResult>()
                .ToArray();
            GameObjectSabotagedResult[] sabotageResults = batch
                .OfType<GameObjectSabotagedResult>()
                .ToArray();
            PlanetsRevealedResult[] planetIntelligenceResults = batch
                .OfType<PlanetsRevealedResult>()
                .ToArray();
            List<MessageDelivery> deliveries = new List<MessageDelivery>();

            AddArrivalMessages(
                batch.OfType<UnitArrivedResult>(),
                batch.OfType<GameObjectDeployedResult>(),
                game,
                deliveries
            );
            AddFleetWaypointCompletionMessages(
                batch.OfType<FleetWaypointsCompletedResult>(),
                game,
                deliveries
            );
            AddFacilityLossMessages(
                batch.OfType<GameObjectDestroyedOnArrivalResult>(),
                game,
                deliveries
            );
            AddStrandedStarfighterLossMessages(
                batch.OfType<StrandedStarfighterLostResult>(),
                game,
                deliveries
            );
            AddSmugglingMessages(batch.OfType<SmugglingChangedResult>(), deliveries);
            AddMissionMessages(
                missionResults,
                killedResults,
                sabotageResults,
                planetIntelligenceResults,
                game,
                deliveries
            );
            AddRecruitmentMessages(batch.OfType<RecruitmentExhaustedResult>(), deliveries);
            AddOfficerMessages(
                batch.OfType<OfficerRecruitedResult>(),
                batch.OfType<OfficerCaptureStateResult>(),
                batch.OfType<OfficerInjuredResult>(),
                killedResults,
                missionResults,
                game,
                deliveries
            );
            AddTraitorDiscoveryMessages(batch.OfType<TraitorDiscoveredResult>(), game, deliveries);
            AddForceMessages(
                batch.OfType<ForceProgressionResult>(),
                forceDiscoveryResults,
                game,
                deliveries
            );
            AddSabotageMessages(sabotageResults, game, deliveries);
            AddResearchMessages(
                batch.OfType<ResearchOrderedResult>(),
                batch.OfType<ResearchExhaustedResult>(),
                deliveries
            );
            AddUprisingMessages(
                batch.OfType<PlanetNearUprisingResult>(),
                batch.OfType<PlanetUprisingStartedResult>(),
                batch.OfType<PlanetUprisingEndedResult>(),
                batch.OfType<PlanetUprisingIncidentResult>(),
                game,
                deliveries
            );
            AddOwnershipMessages(
                batch.OfType<PlanetOwnershipChangedResult>(),
                batch.OfType<PlanetUprisingEndedResult>(),
                game,
                deliveries
            );
            AddObjectiveMessages(
                batch.OfType<PlanetOwnershipChangedResult>(),
                batch.OfType<HeadquartersDestroyedResult>(),
                game,
                deliveries
            );
            AddBlockadeMessages(
                batch.OfType<BlockadeChangedResult>(),
                batch.OfType<EvacuationLossesResult>(),
                game,
                deliveries
            );
            AddMaintenanceMessages(batch.OfType<GameObjectAutoscrappedResult>(), game, deliveries);
            AddRepairMessages(
                batch.OfType<CapitalShipRepairedResult>(),
                batch.OfType<FighterDamageResult>(),
                game,
                deliveries
            );
            AddCombatMessages(
                batch.OfType<SpaceCombatResult>(),
                batch.OfType<BombardmentResult>(),
                batch.OfType<PlanetaryAssaultResult>(),
                game,
                deliveries
            );
            AddDeploymentMessages(batch.OfType<GameObjectDeployedResult>(), game, deliveries);
            AddManufacturingMessages(batch.OfType<ManufacturingIdleResult>(), deliveries);

            return deliveries;
        }

        /// <summary>
        /// Adds Force-assisted traitor discovery reports.
        /// </summary>
        /// <param name="results">The traitor discovery results to process.</param>
        /// <param name="game">The game state used to resolve recipients and opposing factions.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        private void AddTraitorDiscoveryMessages(
            IEnumerable<TraitorDiscoveredResult> results,
            GameRoot game,
            List<MessageDelivery> deliveries
        )
        {
            foreach (TraitorDiscoveredResult result in results)
            {
                Faction faction = GetOwnerFaction(game, result.DiscoveredBy ?? result.Officer);
                Faction opposingFaction = game
                    ?.GetFactions()
                    .FirstOrDefault(candidate => candidate.InstanceID != faction?.InstanceID);
                Planet planet = GetOfficerPlanet(result.Officer, result.Context);
                Officer discoverer = result.DiscoveredBy as Officer;
                MessageDelivery message = WithAdvisorSubject(
                    WithEventLocation(
                        CreateMessage(
                            GetDefinition(MessageResultType.TraitorDiscovered),
                            faction,
                            new Dictionary<string, string>
                            {
                                {
                                    "discoverer",
                                    GetDisplayName(result.DiscoveredBy) ?? string.Empty
                                },
                                { "traitor", result.Officer?.GetDisplayName() ?? string.Empty },
                                { "enemy", opposingFaction?.GetDisplayName() ?? string.Empty },
                            },
                            overlayImagePath: GetMessageImagePath(discoverer),
                            overlayImageFallbackPath: GetMessageImageFallbackPath(discoverer),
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
                AddDelivery(deliveries, faction, message);
            }
        }

        /// <summary>
        /// Creates the mission report for the acting faction.
        /// </summary>
        /// <param name="faction">The faction that launched the mission.</param>
        /// <param name="result">The completed mission result.</param>
        /// <param name="target">The mission target planet.</param>
        /// <param name="game">The game state used to resolve mission-specific targets.</param>
        /// <param name="killedOfficerIDs">Officer ids killed by results in the current batch.</param>
        /// <param name="killedResults">Officer death results in the current batch.</param>
        /// <param name="sabotageResults">Sabotage results in the current batch.</param>
        /// <param name="planetIntelligence">Additional planets revealed by this mission.</param>
        /// <returns>The mission report message, or null when no matching definition exists.</returns>
        private MessageDelivery CreateMissionReport(
            Faction faction,
            MissionCompletedResult result,
            Planet target,
            GameRoot game,
            HashSet<string> killedOfficerIDs,
            IEnumerable<OfficerKilledResult> killedResults,
            IEnumerable<GameObjectSabotagedResult> sabotageResults,
            PlanetsRevealedResult planetIntelligence
        )
        {
            if (result == null)
                return null;

            MessageResultOutcome outcome = result.Outcome switch
            {
                MissionOutcome.Success => MessageResultOutcome.Success,
                MissionOutcome.Foiled => MessageResultOutcome.Foiled,
                _ => MessageResultOutcome.Failed,
            };
            MissionCompletionReason completionReason = GetMissionCompletionReason(result);
            string missionName = GetMissionName(result);
            Officer jediTrainer = (result.Mission as JediTrainingMission)?.Trainer;
            OfficerVoiceLineType voiceLineType = GetMissionVoiceLineType(result);
            Officer reporter = IsAvailableReporter(jediTrainer, killedOfficerIDs)
                ? jediTrainer
                : GetMissionReporter(result, voiceLineType, killedOfficerIDs);
            string participantName =
                reporter?.GetDisplayName() ?? GetMissionParticipantName(result);
            string officerName = GetMissionOfficerName(result, game, killedResults);
            string targetName = GetMissionObjectTargetName(result, game, sabotageResults);
            bool abductionTargetKilled =
                result.Outcome == MissionOutcome.Success
                && result.Mission?.ConfigKey == AbductionMission.MissionTypeID
                && killedOfficerIDs.Contains(GetMissionTargetOfficerInstanceID(result.Mission));
            string abductionResult = GetAbductionResultText(abductionTargetKilled, officerName);
            string assassinationResult = GetAssassinationResultText(result, killedOfficerIDs);
            MessageResultOutcome alternativeOutcome = MessageResultOutcome.None;
            if (abductionTargetKilled)
                alternativeOutcome = MessageResultOutcome.TargetKilled;
            else if (result.ReducedEnemySupport)
                alternativeOutcome = MessageResultOutcome.Progress;

            string missionTypeID = GetMissionTypeID(result);
            MessageDefinition definition =
                alternativeOutcome != MessageResultOutcome.None
                    ? GetMissionDefinition(
                        MessageResultType.MissionReport,
                        alternativeOutcome,
                        missionTypeID,
                        completionReason,
                        faction?.InstanceID
                    )
                    : null;
            definition ??= GetMissionDefinition(
                MessageResultType.MissionReport,
                outcome,
                missionTypeID,
                completionReason,
                faction?.InstanceID
            );
            string missionDetails = BuildMissionDetailList(
                definition,
                planetIntelligence?.AdditionalPlanets
            );
            string personnelStatus = GetMissionPersonnelStatus(definition, result);
            string targetOwnerName =
                GetFaction(game, target?.GetOwnerInstanceID())?.GetDisplayName() ?? string.Empty;
            string targetChange = GetMissionTargetChange(
                definition,
                target?.GetOwnerInstanceID(),
                targetOwnerName
            );
            // Keep the voice selection roll in the game's random sequence.
            string officerVoicePath = reporter?.GetVoicePath(voiceLineType, game?.Random);

            MessageDelivery message = WithEventLocation(
                CreateMessage(
                    definition,
                    faction,
                    new Dictionary<string, string>
                    {
                        { "mission", missionName },
                        { "system", GetTargetName(result, target) },
                        {
                            "participant",
                            string.IsNullOrEmpty(participantName) ? missionName : participantName
                        },
                        { "officer", string.IsNullOrEmpty(officerName) ? "target" : officerName },
                        { "target", string.IsNullOrEmpty(targetName) ? "target" : targetName },
                        { "abduction_result", abductionResult },
                        { "assassination_result", assassinationResult },
                        { "details", missionDetails },
                        { "personnel_status", personnelStatus },
                        { "target_owner", targetOwnerName },
                        { "target_change", targetChange },
                    },
                    overlayImagePath: reporter == null
                        ? GetMissionParticipantOverlayImagePath(result)
                        : GetMessageImagePath(reporter),
                    overlayImageFallbackPath: reporter == null
                        ? GetMessageImageFallbackPath(GetMissionParticipantOverlayEntity(result))
                        : GetMessageImageFallbackPath(reporter),
                    officerVoicePath: definition?.Outcome == MessageResultOutcome.Progress
                        ? null
                        : officerVoicePath,
                    subjectTemplate: reporter == null ? definition?.UnattributedSubject : null,
                    bodyTemplate: reporter == null ? definition?.UnattributedBody : null
                ),
                target,
                GetMissionNavigationTarget(result, target, game),
                result.Mission
            );

            if (message != null && result.CanContinue)
            {
                message.Message.MissionInstanceID = result.MissionInstanceID;
                message.Message.MissionContinuationPending = true;
            }

            return reporter == null
                ? WithAdvisorNotification(message, AdvisorNotificationType.FieldPersonnel)
                : WithAdvisorSubject(message, AdvisorSubjectNotification.Report, reporter);
        }

        /// <summary>
        /// Builds the configured explanation for a diplomacy target's ownership change.
        /// </summary>
        /// <param name="definition">The selected mission message definition.</param>
        /// <param name="targetOwnerInstanceId">The target's current owner instance ID.</param>
        /// <param name="targetOwnerName">The target owner's display name.</param>
        /// <returns>The configured ownership-change explanation.</returns>
        private static string GetMissionTargetChange(
            MessageDefinition definition,
            string targetOwnerInstanceId,
            string targetOwnerName
        )
        {
            if (definition == null)
                return string.Empty;

            string template = string.IsNullOrEmpty(targetOwnerInstanceId)
                ? definition.TargetNeutralTemplate
                : definition.TargetJoinedTemplate;
            return MessageTemplateBuilder.Interpolate(
                template,
                new Dictionary<string, string> { { "target_owner", targetOwnerName } }
            );
        }

        /// <summary>
        /// Builds the configured post-mission personnel status.
        /// </summary>
        /// <param name="definition">The selected mission message definition.</param>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The personnel status text, or an empty string when no travel status applies.</returns>
        private static string GetMissionPersonnelStatus(
            MessageDefinition definition,
            MissionCompletedResult result
        )
        {
            if (definition == null || result?.CanContinue != false)
                return string.Empty;

            if (result.ReturnDestination != null)
            {
                return MessageTemplateBuilder.Interpolate(
                    definition.PersonnelReturningTemplate,
                    new Dictionary<string, string>
                    {
                        {
                            "destination",
                            result.ReturnDestination.GetDisplayName() ?? string.Empty
                        },
                    }
                );
            }

            return definition.PersonnelLostTemplate ?? string.Empty;
        }

        /// <summary>
        /// Builds a configured mission-detail list for planets revealed beyond the primary target.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="planets">The planets.</param>
        /// <returns>The constructed mission detail list.</returns>
        private static string BuildMissionDetailList(
            MessageDefinition definition,
            IEnumerable<Planet> planets
        )
        {
            Planet[] planetArray = planets?.Where(planet => planet != null).ToArray();
            if (definition == null || planetArray == null || planetArray.Length == 0)
                return string.Empty;

            string items = string.Concat(
                planetArray.Select(planet =>
                    MessageTemplateBuilder.Interpolate(
                        definition.DetailListItemTemplate,
                        new Dictionary<string, string>
                        {
                            { "system", planet.GetDisplayName() },
                            { "sector", planet.GetDisplayName() },
                        }
                    )
                )
            );
            return (definition.DetailListHeaderTemplate ?? string.Empty) + items;
        }

        /// <summary>
        /// Creates the target-faction report for a foiled enemy mission.
        /// </summary>
        /// <param name="faction">The faction that owned the mission target.</param>
        /// <param name="result">The completed mission result.</param>
        /// <param name="target">The mission target planet.</param>
        /// <returns>The enemy mission foiled message, or null when the result is not foiled or no definition exists.</returns>
        private MessageDelivery CreateEnemyMissionFoiled(
            Faction faction,
            MissionCompletedResult result,
            Planet target
        )
        {
            if (
                result == null
                || result.Outcome != MissionOutcome.Foiled
                || faction == null
                || faction.InstanceID != result.FoilingFactionInstanceID
            )
                return null;

            MessageDelivery message = WithEventLocation(
                CreateMessage(
                    GetMissionDefinition(
                        MessageResultType.EnemyMissionFoiled,
                        MessageResultOutcome.Foiled,
                        GetMissionTypeID(result),
                        MissionCompletionReason.Foiled
                    ),
                    faction,
                    new Dictionary<string, string>
                    {
                        { "mission", GetMissionName(result) },
                        { "system", GetTargetName(result, target) },
                    }
                ),
                target
            );
            return WithAdvisorNotification(message, AdvisorNotificationType.AgentReport);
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

            MessageDefinition definition = GetDefinition(resultType);
            MessageDelivery message = WithEventLocation(
                CreateMessage(
                    definition,
                    faction,
                    new Dictionary<string, string>
                    {
                        { "officer", officer.GetDisplayName() ?? string.Empty },
                        {
                            "captor",
                            (captor ?? GetFaction(game, officer.CaptorInstanceID))?.GetDisplayName()
                                ?? string.Empty
                        },
                        { "system", planet?.GetDisplayName() ?? string.Empty },
                    },
                    imageFaction: GetOwnerFaction(game, officer),
                    overlayImagePath: GetMessageImagePath(officer),
                    overlayImageFallbackPath: GetMessageImageFallbackPath(officer),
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
            message = WithAdvisorSubject(message, notification, officer);
            return resultType == MessageResultType.EnemyOfficerReleased
                ? WithAdvisorNotification(message, AdvisorNotificationType.PrisonerEscaped)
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

            return WithAdvisorSubject(
                WithEventLocation(
                    CreateMessage(
                        GetDefinition(MessageResultType.ForceGrowth),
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
                        overlayImagePath: GetMessageImagePath(result.Officer),
                        overlayImageFallbackPath: GetMessageImageFallbackPath(result.Officer),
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

            return WithEventLocation(
                CreateMessage(
                    GetDefinition(resultType, gameObjectTypeId: result.Officer.TypeID),
                    faction,
                    new Dictionary<string, string>
                    {
                        { "officer", result.Officer.GetDisplayName() ?? string.Empty },
                    },
                    overlayImagePath: GetMessageImagePath(result.Discoverer),
                    overlayImageFallbackPath: GetMessageImageFallbackPath(result.Discoverer),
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
        /// Creates a sabotage strike message for the owner of the destroyed object.
        /// </summary>
        /// <param name="faction">The faction that owned the sabotaged object.</param>
        /// <param name="results">The sabotage results grouped into this report.</param>
        /// <param name="target">The planet where sabotage occurred.</param>
        /// <param name="definition">The content-defined presentation selected for the group.</param>
        /// <returns>The sabotage strike message, or null when no matching definition exists.</returns>
        private MessageDelivery CreateSabotageStrike(
            Faction faction,
            IEnumerable<GameObjectSabotagedResult> results,
            Planet target,
            MessageDefinition definition
        )
        {
            GameObjectSabotagedResult[] resultArray = results
                ?.Where(result => result != null)
                .ToArray();
            if (resultArray == null || resultArray.Length == 0)
                return null;

            return WithEventLocation(
                CreateMessage(
                    definition,
                    faction,
                    new Dictionary<string, string>
                    {
                        {
                            "item",
                            string.Join(
                                "\n",
                                resultArray.Select(result => GetDisplayName(result.DestroyedObject))
                            )
                        },
                        { "system", target?.GetDisplayName() ?? string.Empty },
                    }
                ),
                target,
                resultArray[0].DestroyedObject as ISceneNode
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

            return WithEventLocation(
                CreateMessage(
                    GetDefinition(MessageResultType.RecruitmentExhausted),
                    result.Faction,
                    new Dictionary<string, string>()
                ),
                result.Planet
            );
        }

        /// <summary>
        /// Adds messages for completed missions.
        /// </summary>
        /// <param name="results">The completed mission results to process.</param>
        /// <param name="killedResults">The officer death results in the current batch.</param>
        /// <param name="sabotageResults">The sabotage results in the current batch.</param>
        /// <param name="planetIntelligenceResults">Additional-planet intelligence results.</param>
        /// <param name="game">The game state used to resolve recipient factions.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        private void AddMissionMessages(
            IEnumerable<MissionCompletedResult> results,
            IEnumerable<OfficerKilledResult> killedResults,
            IEnumerable<GameObjectSabotagedResult> sabotageResults,
            IEnumerable<PlanetsRevealedResult> planetIntelligenceResults,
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
            Dictionary<string, PlanetsRevealedResult> planetIntelligenceByMission = (
                planetIntelligenceResults ?? Array.Empty<PlanetsRevealedResult>()
            )
                .Where(result => !string.IsNullOrEmpty(result.MissionInstanceID))
                .GroupBy(result => result.MissionInstanceID)
                .ToDictionary(group => group.Key, group => group.Last());

            foreach (MissionCompletedResult result in results)
            {
                Planet target = GetMissionTarget(result);
                Faction actorFaction = GetFaction(game, result.Mission?.OwnerInstanceID);
                planetIntelligenceByMission.TryGetValue(
                    result.MissionInstanceID ?? string.Empty,
                    out PlanetsRevealedResult planetIntelligence
                );
                AddDelivery(
                    deliveries,
                    actorFaction,
                    CreateMissionReport(
                        actorFaction,
                        result,
                        target,
                        game,
                        killedOfficerIDs,
                        killedArray,
                        sabotageResults,
                        planetIntelligence
                    )
                );

                Faction foilingFaction = GetFaction(game, result.FoilingFactionInstanceID);

                AddDelivery(
                    deliveries,
                    foilingFaction,
                    CreateEnemyMissionFoiled(foilingFaction, result, target)
                );
            }
        }

        /// <summary>
        /// Adds messages for side-level recruitment exhaustion results.
        /// </summary>
        /// <param name="results">The recruitment exhausted results to process.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        private void AddRecruitmentMessages(
            IEnumerable<RecruitmentExhaustedResult> results,
            List<MessageDelivery> deliveries
        )
        {
            foreach (RecruitmentExhaustedResult result in results)
                AddDelivery(deliveries, result.Faction, CreateRecruitmentExhausted(result));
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
        private void AddOfficerMessages(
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
                .Select(result => GetMissionRelatedOfficerInstanceID(result.Mission))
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
                AddDelivery(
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
                Faction ownerFaction = GetOwnerFaction(game, officer);
                // Custody can change again before this batch is delivered.
                Faction captorFaction = GetFaction(
                    game,
                    result.CaptorInstanceID
                        ?? (result.IsCaptured ? officer?.CaptorInstanceID : null)
                );
                Planet planet = GetOfficerPlanet(officer, result.Context);
                AddDelivery(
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

                AddDelivery(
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

                Faction faction = GetOwnerFaction(game, result.Officer);
                Planet planet =
                    (result.ReportContext as DuelResult)?.Location
                    ?? GetOfficerPlanet(result.Officer, result.ParentAtInjury);
                AddDelivery(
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
                Faction faction = GetOwnerFaction(game, result.TargetOfficer);
                Planet planet = GetOfficerPlanet(result.TargetOfficer, result.Context);
                AddDelivery(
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
        private void AddForceMessages(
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
                Faction faction = GetOwnerFaction(game, result.Discoverer);
                AddDelivery(deliveries, faction, CreateForceUserDiscovered(faction, result, game));
            }

            foreach (ForceProgressionResult result in experienceResults)
            {
                if (discoveredOfficerIDs.Contains(result.Officer?.InstanceID ?? string.Empty))
                    continue;

                if (!ShouldCreateForceGrowthMessage(result))
                    continue;

                Faction faction = GetOwnerFaction(game, result.Officer);
                AddDelivery(deliveries, faction, CreateForceGrowth(faction, result, game));
            }
        }

        /// <summary>
        /// Adds messages for sabotaged game objects.
        /// </summary>
        /// <param name="results">The sabotage results to process.</param>
        /// <param name="game">The game state used to resolve recipient factions.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        private void AddSabotageMessages(
            IEnumerable<GameObjectSabotagedResult> results,
            GameRoot game,
            List<MessageDelivery> deliveries
        )
        {
            var reportItems = (results ?? Enumerable.Empty<GameObjectSabotagedResult>())
                .Where(result => result != null)
                .Select(result =>
                {
                    Planet target = GetSabotageTarget(result);
                    string ownerInstanceID = GetOwnerInstanceID(result.DestroyedObject);
                    if (string.IsNullOrEmpty(ownerInstanceID))
                        ownerInstanceID = target?.OwnerInstanceID;

                    return new
                    {
                        Result = result,
                        Target = target,
                        Faction = GetFaction(game, ownerInstanceID),
                        Definition = GetDefinition(
                            MessageResultType.SabotageStrike,
                            gameObjectTypeId: result.DestroyedObject?.GetTypeID()
                        ),
                    };
                })
                .Where(item => item.Faction != null && item.Definition != null);

            foreach (
                var group in reportItems.GroupBy(item =>
                    (
                        item.Faction.InstanceID,
                        TargetInstanceID: item.Target?.InstanceID,
                        item.Definition
                    )
                )
            )
            {
                var first = group.First();
                AddDelivery(
                    deliveries,
                    first.Faction,
                    CreateSabotageStrike(
                        first.Faction,
                        group.Select(item => item.Result),
                        first.Target,
                        first.Definition
                    )
                );
            }
        }

        /// <summary>
        /// Adds a non-null message delivery for a non-null faction.
        /// </summary>
        /// <param name="deliveries">The delivery list to append to.</param>
        /// <param name="faction">The faction that should receive the message.</param>
        /// <param name="message">The message to deliver.</param>
        private void AddDelivery(
            ICollection<MessageDelivery> deliveries,
            Faction faction,
            MessageDelivery message
        )
        {
            if (faction == null || message == null)
                return;

            message.Recipient = faction;
            deliveries.Add(message);
        }

        /// <summary>
        /// Creates a message from a definition and interpolation values.
        /// </summary>
        /// <param name="definition">The message definition that supplies the template and image map.</param>
        /// <param name="faction">The faction that should receive the message.</param>
        /// <param name="values">The values to substitute into the templates.</param>
        /// <param name="imageFaction">The faction used for faction-specific image selection.</param>
        /// <param name="imageOverride">The explicit image path to use before definition image lookup.</param>
        /// <param name="overlayImagePath">The subject image candidate used when the definition enables it.</param>
        /// <param name="officerVoicePath">The optional officer voice line to play for this message.</param>
        /// <param name="subjectTemplate">The optional subject template override.</param>
        /// <param name="bodyTemplate">The optional body template override.</param>
        /// <param name="overlayImageFallbackPath">The original subject image if trained artwork is missing.</param>
        /// <returns>The created message, or null when the definition is missing.</returns>
        private MessageDelivery CreateMessage(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values,
            Faction imageFaction = null,
            string imageOverride = null,
            string overlayImagePath = null,
            string officerVoicePath = null,
            string subjectTemplate = null,
            string bodyTemplate = null,
            string overlayImageFallbackPath = null
        )
        {
            return WithAdvisorNotification(
                _templateBuilder.Build(
                    definition,
                    faction,
                    values,
                    imageFaction,
                    imageOverride,
                    definition?.ShowSubjectImage == true ? overlayImagePath : null,
                    officerVoicePath,
                    subjectTemplate,
                    bodyTemplate,
                    overlayImageFallbackPath: definition?.ShowSubjectImage == true
                        ? overlayImageFallbackPath
                        : null
                ),
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Assigns an advisor notification code to a message.
        /// </summary>
        /// <param name="message">The message to update.</param>
        /// <param name="notification">The advisor notification code.</param>
        /// <returns>The updated message, or null when no message was supplied.</returns>
        private MessageDelivery WithAdvisorNotification(
            MessageDelivery message,
            AdvisorNotificationType notification
        )
        {
            if (message != null)
                message.NotificationType = notification;
            return message;
        }

        /// <summary>
        /// Assigns an officer-specific advisor notification to a message.
        /// </summary>
        /// <param name="message">The message to update.</param>
        /// <param name="notification">The officer notification kind.</param>
        /// <param name="officer">The officer represented by the notification.</param>
        /// <returns>The updated message.</returns>
        private MessageDelivery WithAdvisorSubject(
            MessageDelivery message,
            AdvisorSubjectNotification notification,
            Officer officer
        )
        {
            if (
                message == null
                || notification == AdvisorSubjectNotification.None
                || officer == null
            )
                return message;

            message.AdvisorSubjectNotification = notification;
            message.AdvisorSubjectTypeID = officer.TypeID;
            return message;
        }

        /// <summary>
        /// Assigns a planet location to a message.
        /// </summary>
        /// <param name="message">The message to update.</param>
        /// <param name="planet">The planet associated with the event.</param>
        /// <param name="target">The primary navigation target.</param>
        /// <param name="secondaryTarget">The optional secondary navigation target.</param>
        /// <returns>The same message instance after the event location is assigned.</returns>
        private static MessageDelivery WithEventLocation(
            MessageDelivery message,
            Planet planet,
            ISceneNode target = null,
            ISceneNode secondaryTarget = null
        )
        {
            if (message != null)
            {
                message.Message.EventLocationInstanceID = planet?.GetInstanceID();
                message.Message.NavigationTargetInstanceID = (target ?? planet)?.GetInstanceID();
                message.Message.NavigationSecondaryTargetInstanceID =
                    secondaryTarget?.GetInstanceID();
            }

            return message;
        }

        /// <summary>
        /// Finds the configured message definition for a result selector.
        /// </summary>
        /// <param name="resultType">The message result type to match.</param>
        /// <param name="outcome">The result outcome to match.</param>
        /// <param name="planetOwnership">The planet ownership selector to match.</param>
        /// <param name="buildingType">The building type selector to match.</param>
        /// <param name="manufacturingType">The manufacturing type selector to match.</param>
        /// <param name="discipline">The research discipline selector to match.</param>
        /// <param name="gameObjectTypeId">The affected game object's type selector to match.</param>
        /// <param name="planetDestroyed">Whether the result destroyed its target planet.</param>
        /// <param name="factionInstanceId">The recipient faction selector to match.</param>
        /// <returns>The matching message definition, or null when none exists.</returns>
        private MessageDefinition GetDefinition(
            MessageResultType resultType,
            MessageResultOutcome outcome = MessageResultOutcome.None,
            MessagePlanetOwnership planetOwnership = MessagePlanetOwnership.None,
            BuildingType buildingType = BuildingType.None,
            ManufacturingType manufacturingType = ManufacturingType.None,
            ResearchDiscipline? discipline = null,
            string gameObjectTypeId = null,
            bool planetDestroyed = false,
            string factionInstanceId = null
        )
        {
            return _definitions
                .Where(definition =>
                    definition.ResultType == resultType
                    && definition.Outcome == outcome
                    && definition.PlanetOwnership == planetOwnership
                    && definition.BuildingType == buildingType
                    && definition.ManufacturingType == manufacturingType
                    && string.IsNullOrEmpty(definition.MissionTypeID)
                    && definition.MissionCompletionReason == MissionCompletionReason.None
                    && (!discipline.HasValue || definition.ResearchDiscipline == discipline.Value)
                    && Matches(definition.GameObjectTypeID, gameObjectTypeId)
                    && definition.PlanetDestroyed == planetDestroyed
                    && Matches(definition.FactionInstanceID, factionInstanceId)
                )
                .OrderByDescending(definition =>
                    !string.IsNullOrWhiteSpace(definition.GameObjectTypeID)
                )
                .ThenByDescending(definition =>
                    !string.IsNullOrWhiteSpace(definition.FactionInstanceID)
                )
                .FirstOrDefault();
        }

        /// <summary>
        /// Finds the best message definition for a completed mission selector.
        /// </summary>
        /// <param name="resultType">The message result type to match.</param>
        /// <param name="outcome">The mission outcome selector to match.</param>
        /// <param name="missionTypeID">The mission type selector to match.</param>
        /// <param name="completionReason">The completion reason selector to match.</param>
        /// <param name="factionInstanceID">The recipient faction whose Espionage report may be customized.</param>
        /// <returns>The matching mission definition, or null when none exists.</returns>
        private MessageDefinition GetMissionDefinition(
            MessageResultType resultType,
            MessageResultOutcome outcome,
            string missionTypeID,
            MissionCompletionReason completionReason,
            string factionInstanceID = null
        )
        {
            MessageDefinition definition = FindMissionDefinition(
                resultType,
                outcome,
                missionTypeID,
                completionReason,
                factionInstanceID
            );
            if (definition != null)
                return definition;

            bool canUseGenericDefinition = CanUseGenericMissionDefinition(completionReason);
            if (completionReason != MissionCompletionReason.None && canUseGenericDefinition)
            {
                definition = FindMissionDefinition(
                    resultType,
                    outcome,
                    missionTypeID,
                    MissionCompletionReason.None,
                    factionInstanceID
                );
            }
            if (definition != null || string.IsNullOrEmpty(missionTypeID))
                return definition;

            definition = FindMissionDefinition(
                resultType,
                outcome,
                null,
                completionReason,
                factionInstanceID
            );
            if (definition != null || completionReason == MissionCompletionReason.None)
                return definition;

            return canUseGenericDefinition
                ? FindMissionDefinition(
                    resultType,
                    outcome,
                    null,
                    MissionCompletionReason.None,
                    factionInstanceID
                )
                : null;
        }

        /// <summary>
        /// Selects the first matching report or the recipient's configured Espionage variant.
        /// </summary>
        /// <param name="resultType">The result type.</param>
        /// <param name="outcome">The outcome.</param>
        /// <param name="missionTypeID">The mission type id.</param>
        /// <param name="completionReason">The completion reason.</param>
        /// <param name="factionInstanceID">The recipient faction instance ID.</param>
        /// <returns>The matching mission definition.</returns>
        private MessageDefinition FindMissionDefinition(
            MessageResultType resultType,
            MessageResultOutcome outcome,
            string missionTypeID,
            MissionCompletionReason completionReason,
            string factionInstanceID
        )
        {
            bool supportsOverride =
                resultType == MessageResultType.MissionReport
                && missionTypeID == MissionTypeIDs.Espionage;
            MessageDefinition shared = null;
            foreach (MessageDefinition candidate in _definitions)
            {
                if (
                    candidate.ResultType != resultType
                    || candidate.Outcome != outcome
                    || candidate.PlanetOwnership != MessagePlanetOwnership.None
                    || candidate.BuildingType != BuildingType.None
                    || candidate.ManufacturingType != ManufacturingType.None
                    || !string.Equals(
                        candidate.MissionTypeID ?? string.Empty,
                        missionTypeID ?? string.Empty,
                        StringComparison.Ordinal
                    )
                    || candidate.MissionCompletionReason != completionReason
                )
                    continue;
                if (!supportsOverride)
                    return candidate;
                if (string.IsNullOrWhiteSpace(candidate.FactionInstanceID))
                    shared ??= candidate;
                else if (Matches(candidate.FactionInstanceID, factionInstanceID))
                    return candidate;
            }
            return shared;
        }

        /// <summary>
        /// Checks whether the completion reason can use a generic mission definition.
        /// </summary>
        /// <param name="completionReason">The completion reason.</param>
        /// <returns>True when a generic mission definition supports the reason; otherwise false.</returns>
        private static bool CanUseGenericMissionDefinition(
            MissionCompletionReason completionReason
        ) =>
            completionReason
                is MissionCompletionReason.None
                    or MissionCompletionReason.Success
                    or MissionCompletionReason.Failure
                    or MissionCompletionReason.Foiled
                    or MissionCompletionReason.ResearchBreakthrough
                    or MissionCompletionReason.UprisingProgress;

        /// <summary>
        /// Gets the display name for a completed mission result.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The mission display name, or an empty string when none is available.</returns>
        private static string GetMissionName(MissionCompletedResult result)
        {
            return result.MissionName ?? result.Mission?.GetDisplayName() ?? string.Empty;
        }

        /// <summary>
        /// Gets the display name of the first mission participant.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The participant display name, or an empty string when none is available.</returns>
        private static string GetMissionParticipantName(MissionCompletedResult result)
        {
            string name =
                GetFirstParticipantDisplayName(result?.Participants)
                ?? GetFirstParticipantDisplayName(result?.Mission?.GetAllParticipants());
            return name ?? string.Empty;
        }

        /// <summary>
        /// Finds the preferred officer to present a mission report.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <param name="voiceLineType">The requested voice line when no main character is present.</param>
        /// <param name="killedOfficerIDs">Officers killed while resolving the result batch.</param>
        /// <returns>The preferred reporting officer, or null when none is available.</returns>
        private static Officer GetMissionReporter(
            MissionCompletedResult result,
            OfficerVoiceLineType voiceLineType,
            ISet<string> killedOfficerIDs
        )
        {
            return GetPreferredParticipantOfficer(
                    result?.Participants,
                    voiceLineType,
                    killedOfficerIDs
                )
                ?? GetPreferredParticipantOfficer(
                    result?.Mission?.GetAllParticipants(),
                    voiceLineType,
                    killedOfficerIDs
                );
        }

        /// <summary>
        /// Resolves the scene node opened from a completed mission message.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <param name="missionTarget">The planet where the mission was performed.</param>
        /// <param name="game">The game state used to resolve mission-specific targets.</param>
        /// <returns>The mission-specific target, first participant, or mission itself.</returns>
        private static ISceneNode GetMissionNavigationTarget(
            MissionCompletedResult result,
            Planet missionTarget,
            GameRoot game
        )
        {
            if (
                result?.Outcome == MissionOutcome.Success
                && result.Mission is RecruitmentMission recruitment
                && !string.IsNullOrEmpty(recruitment.RecruitedOfficerInstanceID)
            )
            {
                Officer recruitedOfficer = game?.GetSceneNodeByInstanceID<Officer>(
                    recruitment.RecruitedOfficerInstanceID
                );
                if (recruitedOfficer != null)
                    return recruitedOfficer;
            }

            if (
                result?.Outcome != MissionOutcome.Success
                && result?.Mission is ReconnaissanceMission
                && missionTarget != null
            )
            {
                return missionTarget;
            }

            return (result?.Participants ?? Enumerable.Empty<IMissionParticipant>())
                    .OfType<ISceneNode>()
                    .FirstOrDefault()
                ?? (
                    result?.Mission?.GetAllParticipants() ?? Enumerable.Empty<IMissionParticipant>()
                )
                    .OfType<ISceneNode>()
                    .FirstOrDefault()
                ?? result?.Mission;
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
        /// Gets the voice line type for a completed mission result.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The voice line type that matches the mission outcome.</returns>
        private static OfficerVoiceLineType GetMissionVoiceLineType(MissionCompletedResult result)
        {
            return result?.Outcome == MissionOutcome.Success
                ? OfficerVoiceLineType.MissionSuccess
                : OfficerVoiceLineType.MissionFailure;
        }

        /// <summary>
        /// Gets the first display name from a mission participant collection.
        /// </summary>
        /// <param name="participants">The mission participants to inspect.</param>
        /// <returns>The first participant display name, or null when none is available.</returns>
        private static string GetFirstParticipantDisplayName(
            IEnumerable<IMissionParticipant> participants
        )
        {
            return (participants ?? Enumerable.Empty<IMissionParticipant>())
                .OfType<IGameEntity>()
                .Select(GetDisplayName)
                .FirstOrDefault(name => !string.IsNullOrEmpty(name));
        }

        /// <summary>
        /// Gets the first available reporting officer who is a main character or has matching audio.
        /// </summary>
        /// <param name="participants">The mission participants to inspect.</param>
        /// <param name="voiceLineType">The voice line type to require.</param>
        /// <param name="killedOfficerIDs">Officers killed while resolving the result batch.</param>
        /// <returns>The preferred reporting officer, or null when none is available.</returns>
        private static Officer GetPreferredParticipantOfficer(
            IEnumerable<IMissionParticipant> participants,
            OfficerVoiceLineType voiceLineType,
            ISet<string> killedOfficerIDs
        )
        {
            return (participants ?? Enumerable.Empty<IMissionParticipant>())
                .OfType<Officer>()
                .Where(officer => IsAvailableReporter(officer, killedOfficerIDs))
                .FirstOrDefault(officer => officer.IsMain || officer.HasVoicePath(voiceLineType));
        }

        /// <summary>
        /// Returns whether an officer can personally deliver a mission report.
        /// </summary>
        /// <param name="officer">The candidate reporting officer.</param>
        /// <param name="killedOfficerIDs">Officers killed while resolving the result batch.</param>
        /// <returns>True when the officer remains free and alive.</returns>
        private static bool IsAvailableReporter(Officer officer, ISet<string> killedOfficerIDs) =>
            officer is { IsCaptured: false, IsKilled: false }
            && !(killedOfficerIDs?.Contains(officer.InstanceID) ?? false);

        /// <summary>
        /// Gets the mission type identifier from a completed mission result.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The mission type identifier, or null when none is available.</returns>
        private static string GetMissionTypeID(MissionCompletedResult result)
        {
            if (result == null)
                return null;

            if (!string.IsNullOrEmpty(result.MissionTypeID))
                return result.MissionTypeID;

            return result.Mission?.ConfigKey;
        }

        /// <summary>
        /// Gets the completion reason selector for a completed mission result.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The completion reason selector.</returns>
        private static MissionCompletionReason GetMissionCompletionReason(
            MissionCompletedResult result
        )
        {
            if (result == null)
                return MissionCompletionReason.None;

            if (result.CompletionReason != MissionCompletionReason.None)
                return result.CompletionReason;

            return result.Outcome switch
            {
                MissionOutcome.Success => MissionCompletionReason.Success,
                MissionOutcome.Foiled => MissionCompletionReason.Foiled,
                _ => MissionCompletionReason.Failure,
            };
        }

        /// <summary>
        /// Gets the display name for a mission target.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <param name="target">The resolved target planet.</param>
        /// <returns>The target display name, or an empty string when none is available.</returns>
        private static string GetTargetName(MissionCompletedResult result, Planet target)
        {
            return target?.GetDisplayName() ?? result.TargetName ?? string.Empty;
        }

        /// <summary>
        /// Gets the display name for the officer targeted by a mission.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <param name="game">The game state used to resolve live officers.</param>
        /// <param name="killedResults">Officer death results in the current batch.</param>
        /// <returns>The target officer display name, or an empty string when none is available.</returns>
        private static string GetMissionOfficerName(
            MissionCompletedResult result,
            GameRoot game,
            IEnumerable<OfficerKilledResult> killedResults
        )
        {
            string officerID = GetMissionRelatedOfficerInstanceID(result?.Mission);
            if (string.IsNullOrEmpty(officerID))
                return string.Empty;

            string sceneName = GetDisplayName(game?.GetSceneNodeByInstanceID<Officer>(officerID));
            if (!string.IsNullOrEmpty(sceneName))
                return sceneName;

            return GetDisplayName(
                (killedResults ?? Enumerable.Empty<OfficerKilledResult>())
                    .Select(killedResult => killedResult.TargetOfficer)
                    .FirstOrDefault(officer => officer?.InstanceID == officerID)
            );
        }

        /// <summary>
        /// Gets the officer instance ID associated with a mission report. Recruitment reports
        /// use the recruited officer outcome; officer-targeting missions use their objective.
        /// </summary>
        /// <param name="mission">The mission to inspect.</param>
        /// <returns>The related officer instance ID, or null when none is available.</returns>
        private static string GetMissionRelatedOfficerInstanceID(Mission mission)
        {
            return mission switch
            {
                RecruitmentMission recruitment => recruitment.RecruitedOfficerInstanceID,
                AbductionMission or AssassinationMission or RescueMission =>
                    GetMissionTargetOfficerInstanceID(mission),
                _ => null,
            };
        }

        /// <summary>
        /// Gets the stored target officer instance ID from an officer-targeting mission.
        /// </summary>
        /// <param name="mission">The mission to inspect.</param>
        /// <returns>The target officer instance ID, or null when none is available.</returns>
        private static string GetMissionTargetOfficerInstanceID(Mission mission)
        {
            return mission switch
            {
                AbductionMission abduction => abduction.TargetOfficerInstanceID,
                AssassinationMission assassination => assassination.TargetOfficerInstanceID,
                RescueMission rescue => rescue.TargetOfficerInstanceID,
                _ => null,
            };
        }

        /// <summary>
        /// Gets the display name for the object targeted by a sabotage mission.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <param name="game">The game state used to resolve live objects.</param>
        /// <param name="sabotageResults">Sabotage results in the current batch.</param>
        /// <returns>The sabotage target display name, or an empty string when none is available.</returns>
        private static string GetMissionObjectTargetName(
            MissionCompletedResult result,
            GameRoot game,
            IEnumerable<GameObjectSabotagedResult> sabotageResults
        )
        {
            if (result?.Mission?.ConfigKey != SabotageMission.MissionTypeID)
                return string.Empty;

            string targetInstanceID = result.Mission is SabotageMission sabotage
                ? sabotage.SabotageTargetInstanceID
                : null;
            IGameEntity target = game?.GetSceneNodeByInstanceID<IGameEntity>(targetInstanceID);
            string targetName = GetDisplayName(target);
            if (!string.IsNullOrEmpty(targetName))
                return targetName;

            return GetDisplayName(
                (sabotageResults ?? Enumerable.Empty<GameObjectSabotagedResult>())
                    .Select(sabotageResult => sabotageResult.DestroyedObject)
                    .FirstOrDefault(sabotagedObject =>
                        sabotagedObject?.GetInstanceID() == targetInstanceID
                    )
            );
        }

        /// <summary>
        /// Gets the target status for a successful abduction that killed its target.
        /// </summary>
        /// <param name="targetKilled">Whether the successful abduction killed its target.</param>
        /// <param name="officerName">The resolved target officer display name.</param>
        /// <returns>The target-death status, or an empty string when the target survived.</returns>
        private static string GetAbductionResultText(bool targetKilled, string officerName)
        {
            if (!targetKilled)
                return string.Empty;

            string targetName = string.IsNullOrEmpty(officerName) ? "The target" : officerName;
            return $"{targetName} was killed during the attempt.";
        }

        /// <summary>
        /// Gets the assassination result phrase for a successful assassination mission.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <param name="killedOfficerIDs">Officer ids killed by results in the current batch.</param>
        /// <returns>The assassination result phrase, or an empty string when not applicable.</returns>
        private static string GetAssassinationResultText(
            MissionCompletedResult result,
            HashSet<string> killedOfficerIDs
        )
        {
            if (
                result?.Outcome != MissionOutcome.Success
                || result.Mission?.ConfigKey != AssassinationMission.MissionTypeID
            )
            {
                return string.Empty;
            }

            return killedOfficerIDs.Contains(GetMissionTargetOfficerInstanceID(result.Mission))
                ? "has been eliminated"
                : "has been injured";
        }

        /// <summary>
        /// Gets the display name for a game entity.
        /// </summary>
        /// <param name="entity">The entity whose display name should be returned.</param>
        /// <returns>The entity display name, or an empty string when none is available.</returns>
        private static string GetDisplayName(IGameEntity entity)
        {
            return entity?.GetDisplayName() ?? string.Empty;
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
        /// Gets the configured message image path for a game entity.
        /// </summary>
        /// <param name="entity">The entity whose message image path should be returned.</param>
        /// <returns>The message image path, or null when none is configured.</returns>
        private static string GetMessageImagePath(IGameEntity entity)
        {
            string path =
                entity is Officer officer
                    ? officer.GetImagePath(OfficerArtworkSlot.Message)
                    : entity?.MessageImagePath;
            return string.IsNullOrEmpty(path) ? null : path;
        }

        /// <summary>
        /// Gets the original subject image for a trained officer.
        /// </summary>
        /// <param name="entity">The message subject.</param>
        /// <returns>The original image address, when the subject uses trained artwork.</returns>
        private static string GetMessageImageFallbackPath(IGameEntity entity) =>
            (entity as Officer)?.GetFallbackImagePath(OfficerArtworkSlot.Message);

        /// <summary>
        /// Gets the overlay image path for the first mission participant with a message image.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The participant image path, or null when none is available.</returns>
        private static string GetMissionParticipantOverlayImagePath(MissionCompletedResult result)
        {
            return GetMessageImagePath(GetMissionParticipantOverlayEntity(result));
        }

        /// <summary>
        /// Gets the first mission participant with a configured message image.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The participant, or null when no image is available.</returns>
        private static IGameEntity GetMissionParticipantOverlayEntity(
            MissionCompletedResult result
        ) =>
            GetFirstParticipantWithImage(result?.Participants)
            ?? GetFirstParticipantWithImage(result?.Mission?.GetAllParticipants());

        /// <summary>
        /// Gets the first participant with a configured message image.
        /// </summary>
        /// <param name="participants">The mission participants to inspect.</param>
        /// <returns>The first participant, or null when none is available.</returns>
        private static IGameEntity GetFirstParticipantWithImage(
            IEnumerable<IMissionParticipant> participants
        )
        {
            return (participants ?? Enumerable.Empty<IMissionParticipant>())
                .OfType<IGameEntity>()
                .FirstOrDefault(entity => !string.IsNullOrEmpty(GetMessageImagePath(entity)));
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
        /// Gets the planet targeted by a completed mission.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The target planet, or null when the target cannot be resolved.</returns>
        private static Planet GetMissionTarget(MissionCompletedResult result)
        {
            return result?.Mission?.GetParent() as Planet
                ?? result?.Mission?.GetLastParent() as Planet;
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
        /// Gets the planet where sabotage occurred.
        /// </summary>
        /// <param name="result">The sabotage result.</param>
        /// <returns>The sabotage target planet, or null when the target cannot be resolved.</returns>
        private static Planet GetSabotageTarget(GameObjectSabotagedResult result)
        {
            if (result?.Context is Planet contextPlanet)
                return contextPlanet;

            if (result?.DestroyedObject is ISceneNode sceneNode)
                return sceneNode.GetParentOfType<Planet>() ?? sceneNode.GetLastParent() as Planet;

            return null;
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

        /// <summary>
        /// Gets the owner instance ID for a game entity.
        /// </summary>
        /// <param name="entity">The entity whose owner should be returned.</param>
        /// <returns>The owner instance ID, or null when none is available.</returns>
        private static string GetOwnerInstanceID(IGameEntity entity)
        {
            return entity is ISceneNode sceneNode ? sceneNode.GetOwnerInstanceID() : null;
        }

        /// <summary>
        /// Finds a faction by owner instance ID.
        /// </summary>
        /// <param name="game">The game state containing factions.</param>
        /// <param name="ownerInstanceID">The owner instance ID to match.</param>
        /// <returns>The matching faction, or null when none is found.</returns>
        private static Faction GetFaction(GameRoot game, string ownerInstanceID)
        {
            return string.IsNullOrEmpty(ownerInstanceID)
                ? null
                : game
                    ?.GetFactions()
                    .FirstOrDefault(faction => faction.InstanceID == ownerInstanceID);
        }

        /// <summary>
        /// Finds the owning faction for a game entity.
        /// </summary>
        /// <param name="game">The game state containing factions.</param>
        /// <param name="entity">The entity whose owner should be resolved.</param>
        /// <returns>The owning faction, or null when none is found.</returns>
        private static Faction GetOwnerFaction(GameRoot game, IGameEntity entity)
        {
            return GetFaction(game, GetOwnerInstanceID(entity));
        }
    }
    #endregion
    #region MessageFactory.Arrivals
    /// <summary>
    /// Groups completed movement arrivals and translates them into faction reports.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds arrival messages.
        /// </summary>
        /// <param name="arrivals">The arrivals.</param>
        /// <param name="deployments">The deployments.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddArrivalMessages(
            IEnumerable<UnitArrivedResult> arrivals,
            IEnumerable<GameObjectDeployedResult> deployments,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            HashSet<string> deployedUnitIds = deployments
                .Where(deployment => deployment?.GameObject != null)
                .Select(deployment => deployment.GameObject.GetInstanceID())
                .ToHashSet();
            UnitArrivedResult[] arrivalResults = arrivals
                .Where(arrival =>
                    arrival?.Unit != null
                    && arrival.Destination != null
                    && arrival.Unit is not Officer { IsCaptured: true }
                    && (arrival.Unit as ISceneNode)?.GetParent() is not Mission
                    && !deployedUnitIds.Contains(arrival.Unit.GetInstanceID())
                )
                .ToArray();
            var shipGroups =
                new Dictionary<
                    (string Owner, string Destination, string Group),
                    List<CapitalShip>
                >();
            var shipDestinations =
                new Dictionary<(string Owner, string Destination, string Group), Planet>();
            var personnelGroups =
                new Dictionary<
                    (string Owner, string Destination, string Group),
                    List<IGameEntity>
                >();
            var personnelDestinations =
                new Dictionary<(string Owner, string Destination, string Group), Planet>();
            List<UnitArrivedResult> unitArrivals = new List<UnitArrivedResult>();

            HashSet<Fleet> reportedFleets = new HashSet<Fleet>();
            foreach (UnitArrivedResult arrival in arrivalResults)
            {
                Fleet fleet = arrival.ArrivedFleet ?? arrival.Unit as Fleet;
                if (fleet != null)
                {
                    if (!reportedFleets.Add(fleet))
                        continue;
                    Faction faction = GetArrivalFaction(game, fleet.GetOwnerInstanceID());
                    AddArrivalDelivery(
                        deliveries,
                        faction,
                        CreateFleet(faction, fleet, arrival.Destination)
                    );
                    continue;
                }
                if (arrival.Unit is CapitalShip ship)
                {
                    var key = Key(ship, arrival);
                    AddGroup(shipGroups, shipDestinations, key, ship, arrival.Destination);
                    continue;
                }
                if (arrival.Unit is Officer or SpecialForces)
                {
                    IGameEntity personnel = arrival.Unit;
                    var key = Key(personnel, arrival);
                    AddGroup(
                        personnelGroups,
                        personnelDestinations,
                        key,
                        personnel,
                        arrival.Destination
                    );
                    continue;
                }
                if (arrival.Unit is Regiment or Starfighter)
                {
                    unitArrivals.Add(arrival);
                    continue;
                }
                if (arrival.Unit is Building building)
                {
                    Faction faction = GetArrivalFaction(game, building.GetOwnerInstanceID());
                    MessageDelivery message =
                        building.BuildingType == BuildingType.Headquarters
                            ? CreateHeadquarters(faction, building, arrival.Destination)
                            : this.CreateFacilityMessage(faction, building, arrival.Destination);
                    AddArrivalDelivery(deliveries, faction, message);
                }
            }

            foreach (var group in shipGroups)
            {
                Faction faction = GetArrivalFaction(game, group.Key.Owner);
                AddArrivalDelivery(
                    deliveries,
                    faction,
                    CreateShips(faction, group.Value, shipDestinations[group.Key])
                );
            }
            foreach (var group in personnelGroups)
            {
                Faction faction = GetArrivalFaction(game, group.Key.Owner);
                AddArrivalDelivery(
                    deliveries,
                    faction,
                    CreatePersonnel(faction, group.Value, personnelDestinations[group.Key], game)
                );
            }
            if (unitArrivals.Count == 0)
                return;

            MessageDefinition unitsDefinition = GetDefinition(MessageResultType.UnitsArrived);
            if (unitsDefinition == null)
                return;

            foreach (
                var group in unitArrivals.GroupBy(arrival =>
                    (
                        Arrival: Key(arrival.Unit, arrival),
                        Type: unitsDefinition.GetMessageType(
                            (arrival.Unit as ISceneNode)?.GetParent()
                        )
                    )
                )
            )
            {
                Faction faction = GetArrivalFaction(game, group.Key.Arrival.Owner);
                AddArrivalDelivery(
                    deliveries,
                    faction,
                    CreateUnits(
                        faction,
                        group.Select(arrival => arrival.Unit),
                        group.First().Destination,
                        unitsDefinition,
                        group.Key.Type
                    )
                );
            }
        }

        /// <summary>
        /// Creates fleet.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="fleet">The fleet.</param>
        /// <param name="destination">The destination.</param>
        /// <returns>The created fleet.</returns>
        private MessageDelivery CreateFleet(Faction faction, Fleet fleet, Planet destination)
        {
            MessageDelivery message = BuildArrivalMessage(
                MessageResultType.FleetArrived,
                faction,
                new Dictionary<string, string>
                {
                    { "fleet", fleet?.GetDisplayName() ?? string.Empty },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                }
            );
            SetArrivalLocation(message, destination, fleet);
            return WithAdvisorNotification(message, AdvisorNotificationType.FleetArrived);
        }

        /// <summary>
        /// Creates a delivery for each fleet that completed its assigned waypoint route.
        /// </summary>
        /// <param name="results">The completed fleet waypoint results.</param>
        /// <param name="game">The active game used to resolve receiving factions.</param>
        /// <param name="deliveries">The collection receiving prepared messages.</param>
        private void AddFleetWaypointCompletionMessages(
            IEnumerable<FleetWaypointsCompletedResult> results,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (FleetWaypointsCompletedResult result in results)
            {
                if (result?.Fleet == null)
                    continue;

                Faction faction = GetArrivalFaction(game, result.Fleet.GetOwnerInstanceID());
                MessageDelivery message = BuildArrivalMessage(
                    MessageResultType.FleetWaypointsCompleted,
                    faction,
                    new Dictionary<string, string>
                    {
                        { "fleet", result.Fleet.GetDisplayName() ?? string.Empty },
                    }
                );
                SetArrivalLocation(message, result.Destination, result.Fleet);
                AddArrivalDelivery(deliveries, faction, message);
            }
        }

        /// <summary>
        /// Creates ships.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="ships">The ships.</param>
        /// <param name="destination">The destination.</param>
        /// <returns>The created ships.</returns>
        private MessageDelivery CreateShips(
            Faction faction,
            IEnumerable<CapitalShip> ships,
            Planet destination
        )
        {
            CapitalShip[] array =
                ships?.Where(ship => ship != null).ToArray() ?? Array.Empty<CapitalShip>();
            MessageDelivery message = BuildArrivalMessage(
                MessageResultType.ShipsArrived,
                faction,
                new Dictionary<string, string>
                {
                    { "ships", string.Join("\n", array.Select(ship => ship.GetDisplayName())) },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                }
            );
            SetArrivalLocation(message, destination, array.FirstOrDefault());
            return WithAdvisorNotification(message, AdvisorNotificationType.UnitsArrived);
        }

        /// <summary>
        /// Creates units.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="units">The units.</param>
        /// <param name="destination">The destination.</param>
        /// <param name="definition">The arrival message definition.</param>
        /// <param name="messageType">The category shared by the arriving units.</param>
        /// <returns>The created units.</returns>
        private MessageDelivery CreateUnits(
            Faction faction,
            IEnumerable<IGameEntity> units,
            Planet destination,
            MessageDefinition definition,
            MessageType messageType
        )
        {
            IGameEntity[] array = units?.Where(unit => unit != null).ToArray();
            if (array == null || array.Length == 0)
                return null;
            MessageDelivery message = BuildArrivalMessage(
                definition,
                faction,
                new Dictionary<string, string>
                {
                    { "units", string.Join("\n", array.Select(unit => unit.GetDisplayName())) },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                },
                messageType: messageType
            );
            SetArrivalLocation(message, destination, array[0] as ISceneNode);
            return WithAdvisorNotification(message, AdvisorNotificationType.UnitsArrived);
        }

        /// <summary>
        /// Creates personnel.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="personnel">The personnel.</param>
        /// <param name="destination">The destination.</param>
        /// <param name="game">The game.</param>
        /// <returns>The created personnel.</returns>
        private MessageDelivery CreatePersonnel(
            Faction faction,
            IEnumerable<IGameEntity> personnel,
            Planet destination,
            GameRoot game
        )
        {
            IGameEntity[] array =
                personnel?.Where(unit => unit != null).ToArray() ?? Array.Empty<IGameEntity>();
            if (array.Length == 0)
                return null;
            Officer reporter = array
                .OfType<Officer>()
                .FirstOrDefault(officer =>
                    officer.HasVoicePath(OfficerVoiceLineType.PersonnelArrived)
                );
            IGameEntity[] listed =
                reporter == null ? array : array.Where(unit => unit != reporter).ToArray();
            MessageResultType resultType =
                reporter == null ? MessageResultType.PersonnelArrived
                : listed.Length == 0 ? MessageResultType.PersonnelArrivedByOfficer
                : MessageResultType.PersonnelArrivedByOfficerWithCompany;
            MessageDelivery message = BuildArrivalMessage(
                resultType,
                faction,
                new Dictionary<string, string>
                {
                    { "officer", reporter?.GetDisplayName() ?? string.Empty },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                    {
                        "personnel",
                        string.Join("\n", listed.Select(unit => unit.GetDisplayName()))
                    },
                },
                overlayImagePath: GetMessageImagePath(reporter ?? array[0]),
                officerVoicePath: reporter?.GetVoicePath(
                    OfficerVoiceLineType.PersonnelArrived,
                    game.Random
                )
            );
            IGameEntity subject = reporter ?? array[0];
            string subjectImagePath = GetMessageImagePath(subject);
            if (
                message?.Message != null
                && !string.IsNullOrEmpty(subjectImagePath)
                && message.Message.OverlayImagePath == subjectImagePath
            )
                message.Message.OverlayImageFallbackPath = GetMessageImageFallbackPath(subject);
            SetArrivalLocation(message, destination, reporter ?? array[0] as ISceneNode);
            return reporter == null
                ? WithAdvisorNotification(message, AdvisorNotificationType.FieldPersonnel)
                : WithAdvisorSubject(message, AdvisorSubjectNotification.Report, reporter);
        }

        /// <summary>
        /// Creates headquarters.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="headquarters">The headquarters.</param>
        /// <param name="destination">The destination.</param>
        /// <returns>The created headquarters.</returns>
        private MessageDelivery CreateHeadquarters(
            Faction faction,
            Building headquarters,
            Planet destination
        )
        {
            MessageDefinition definition = GetDefinition(
                MessageResultType.HeadquartersArrived,
                factionInstanceId: faction?.InstanceID
            );
            MessageDelivery message = BuildArrivalMessage(
                definition,
                faction,
                new Dictionary<string, string>
                {
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                },
                imageOverride: headquarters?.MessageImagePath
            );
            SetArrivalLocation(message, destination, headquarters);
            return WithAdvisorNotification(message, AdvisorNotificationType.UnitsArrived);
        }

        /// <summary>
        /// Builds arrival message.
        /// </summary>
        /// <param name="resultType">The result type.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <param name="overlayImagePath">The overlay image path.</param>
        /// <param name="officerVoicePath">The officer voice path.</param>
        /// <returns>The constructed arrival message.</returns>
        private MessageDelivery BuildArrivalMessage(
            MessageResultType resultType,
            Faction faction,
            Dictionary<string, string> values,
            string overlayImagePath = null,
            string officerVoicePath = null
        ) =>
            BuildArrivalMessage(
                GetDefinition(resultType),
                faction,
                values,
                overlayImagePath: overlayImagePath,
                officerVoicePath: officerVoicePath
            );

        /// <summary>
        /// Builds arrival message.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <param name="imageOverride">The image override.</param>
        /// <param name="overlayImagePath">The overlay image path.</param>
        /// <param name="officerVoicePath">The officer voice path.</param>
        /// <param name="messageType">The category selected for this arrival, if specified.</param>
        /// <returns>The constructed arrival message.</returns>
        private MessageDelivery BuildArrivalMessage(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values,
            string imageOverride = null,
            string overlayImagePath = null,
            string officerVoicePath = null,
            MessageType? messageType = null
        )
        {
            MessageDelivery message = _templateBuilder.Build(
                definition,
                faction,
                values,
                imageOverride: imageOverride,
                overlayImagePath: definition?.ShowSubjectImage == true ? overlayImagePath : null,
                officerVoicePath: officerVoicePath,
                messageType: messageType
            );
            return WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Builds the grouping key for one arriving unit.
        /// </summary>
        /// <param name="unit">The unit.</param>
        /// <param name="arrival">The arrival.</param>
        /// <returns>The unit owner, destination, and arrival group.</returns>
        private static (string Owner, string Destination, string Group) Key(
            IGameEntity unit,
            UnitArrivedResult arrival
        ) =>
            (
                (unit as ISceneNode)?.GetOwnerInstanceID(),
                arrival.Destination?.InstanceID,
                string.IsNullOrEmpty(arrival.MovementGroupID)
                    ? unit.InstanceID
                    : arrival.MovementGroupID
            );

        /// <summary>
        /// Adds group.
        /// </summary>
        /// <param name="groups">The groups.</param>
        /// <param name="destinations">The destinations.</param>
        /// <param name="key">The key.</param>
        /// <param name="item">The item.</param>
        /// <param name="destination">The destination.</param>
        /// <typeparam name="T">The delivered scene-node type grouped for the message.</typeparam>
        private static void AddGroup<T>(
            IDictionary<(string Owner, string Destination, string Group), List<T>> groups,
            IDictionary<(string Owner, string Destination, string Group), Planet> destinations,
            (string Owner, string Destination, string Group) key,
            T item,
            Planet destination
        )
        {
            if (!groups.TryGetValue(key, out List<T> items))
            {
                items = new List<T>();
                groups.Add(key, items);
                destinations.Add(key, destination);
            }
            items.Add(item);
        }

        /// <summary>
        /// Sets arrival location.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="target">The target.</param>
        private static void SetArrivalLocation(
            MessageDelivery message,
            Planet planet,
            ISceneNode target
        )
        {
            if (message == null)
                return;
            message.Message.EventLocationInstanceID = planet?.InstanceID;
            message.Message.NavigationTargetInstanceID = (target ?? planet)?.InstanceID;
        }

        /// <summary>
        /// Adds arrival delivery.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="message">The message.</param>
        private void AddArrivalDelivery(
            ICollection<MessageDelivery> deliveries,
            Faction faction,
            MessageDelivery message
        ) => AddDelivery(deliveries, faction, message);

        /// <summary>
        /// Gets arrival faction.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="ownerID">The owner id.</param>
        /// <returns>The requested arrival faction.</returns>
        private static Faction GetArrivalFaction(GameRoot game, string ownerID) =>
            string.IsNullOrEmpty(ownerID)
                ? null
                : game.GetFactions().FirstOrDefault(faction => faction.InstanceID == ownerID);
    }
    #endregion
    #region MessageFactory.Blockades
    /// <summary>
    /// Translates blockade and evacuation results into faction reports.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds blockade messages.
        /// </summary>
        /// <param name="blockadeResults">The blockade results.</param>
        /// <param name="evacuationResults">The evacuation results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddBlockadeMessages(
            IEnumerable<BlockadeChangedResult> blockadeResults,
            IEnumerable<EvacuationLossesResult> evacuationResults,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (BlockadeChangedResult result in blockadeResults)
            {
                if (!result.Blockaded)
                    continue;
                Faction blockadingFaction = GetBlockadeFaction(
                    game,
                    result.BlockadingFleet?.GetOwnerInstanceID()
                );
                Faction targetFaction = GetBlockadeFaction(game, result.Planet?.OwnerInstanceID);
                if (targetFaction == null)
                    continue;
                AddBlockadeDelivery(
                    deliveries,
                    blockadingFaction,
                    result,
                    targetFaction,
                    MessageResultType.BlockadeInitiated
                );
                if (targetFaction?.InstanceID != blockadingFaction?.InstanceID)
                {
                    AddBlockadeDelivery(
                        deliveries,
                        targetFaction,
                        result,
                        blockadingFaction,
                        MessageResultType.BlockadeDetected
                    );
                }
            }

            foreach (EvacuationLossesResult result in evacuationResults)
            {
                if (result == null)
                    continue;
                MessageDefinition definition = GetDefinition(MessageResultType.EvacuationLosses);
                MessageDelivery message = BuildBlockadeMessage(
                    definition,
                    result.Faction,
                    new Dictionary<string, string>
                    {
                        { "system", result.Location?.GetDisplayName() ?? string.Empty },
                        { "units", FormatLostUnits(result) },
                    }
                );
                SetBlockadeLocation(message, result.Location, result.Location);
                AddDelivery(deliveries, result.Faction, message);
            }
        }

        /// <summary>
        /// Adds blockade delivery.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="recipient">The recipient.</param>
        /// <param name="result">The result.</param>
        /// <param name="otherFaction">The other faction.</param>
        /// <param name="resultType">The result type.</param>
        private void AddBlockadeDelivery(
            ICollection<MessageDelivery> deliveries,
            Faction recipient,
            BlockadeChangedResult result,
            Faction otherFaction,
            MessageResultType resultType
        )
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                {
                    "faction",
                    (
                        resultType == MessageResultType.BlockadeInitiated ? recipient : otherFaction
                    )?.GetDisplayName() ?? string.Empty
                },
                { "fleet", result.BlockadingFleet?.GetDisplayName() ?? string.Empty },
                { "system", result.Planet?.GetDisplayName() ?? string.Empty },
            };
            if (resultType == MessageResultType.BlockadeInitiated)
                values["target"] = otherFaction?.GetDisplayName() ?? string.Empty;

            MessageDefinition definition = GetDefinition(resultType);
            MessageDelivery message = BuildBlockadeMessage(
                definition,
                recipient,
                values,
                resultType == MessageResultType.BlockadeInitiated ? otherFaction : null
            );
            SetBlockadeLocation(message, result.Planet, result.BlockadingFleet);
            AddDelivery(deliveries, recipient, message);
        }

        /// <summary>
        /// Builds blockade message.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="recipient">The recipient.</param>
        /// <param name="values">The values.</param>
        /// <param name="imageFaction">The image faction.</param>
        /// <returns>The constructed blockade message.</returns>
        private MessageDelivery BuildBlockadeMessage(
            MessageDefinition definition,
            Faction recipient,
            Dictionary<string, string> values,
            Faction imageFaction = null
        )
        {
            MessageDelivery message = _templateBuilder.Build(
                definition,
                recipient,
                values,
                imageFaction
            );
            return WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Sets blockade location.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="target">The target.</param>
        private static void SetBlockadeLocation(
            MessageDelivery message,
            ISceneNode planet,
            ISceneNode target
        )
        {
            if (message == null)
                return;
            message.Message.EventLocationInstanceID = planet?.InstanceID;
            message.Message.NavigationTargetInstanceID = (target ?? planet)?.InstanceID;
        }

        /// <summary>
        /// Formats lost units.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The formatted lost units.</returns>
        private static string FormatLostUnits(EvacuationLossesResult result)
        {
            IEnumerable<IGameEntity> units = result
                .LostShips.Cast<IGameEntity>()
                .Concat(result.LostStarfighters)
                .Concat(result.LostRegiments);
            return string.Join(
                "\n",
                units
                    .Select(unit => unit?.GetDisplayName() ?? string.Empty)
                    .Where(name => name.Length > 0)
            );
        }

        /// <summary>
        /// Gets blockade faction.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="instanceID">The instance id.</param>
        /// <returns>The requested blockade faction.</returns>
        private static Faction GetBlockadeFaction(GameRoot game, string instanceID) =>
            string.IsNullOrEmpty(instanceID)
                ? null
                : game.GetFactions().FirstOrDefault(faction => faction.InstanceID == instanceID);
    }
    #endregion
    #region MessageFactory.Combat
    /// <summary>
    /// Translates space combat, bombardment, and planetary assault results into reports.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds combat messages.
        /// </summary>
        /// <param name="battles">The battles.</param>
        /// <param name="bombardments">The bombardments.</param>
        /// <param name="assaults">The assaults.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddCombatMessages(
            IEnumerable<SpaceCombatResult> battles,
            IEnumerable<BombardmentResult> bombardments,
            IEnumerable<PlanetaryAssaultResult> assaults,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (SpaceCombatResult result in battles)
            {
                Faction attacker = GetCombatFaction(game, GetOwnerID(result, CombatSide.Attacker));
                Faction defender = GetCombatFaction(game, GetOwnerID(result, CombatSide.Defender));
                AddCombatDelivery(
                    deliveries,
                    attacker,
                    CreateSpaceBattle(attacker, result, defender, game)
                );
                if (defender?.InstanceID != attacker?.InstanceID)
                    AddCombatDelivery(
                        deliveries,
                        defender,
                        CreateSpaceBattle(defender, result, attacker, game)
                    );
            }

            foreach (BombardmentResult result in bombardments)
            {
                if (result?.AttackingFaction == null || result.Planet == null)
                    continue;
                Faction defender = GetCombatFaction(game, GetBombardmentDefenderID(result));
                AddCombatDelivery(
                    deliveries,
                    result.AttackingFaction,
                    CreateBombardment(result.AttackingFaction, result, defender)
                );
                if (defender?.InstanceID != result.AttackingFaction.InstanceID)
                    AddCombatDelivery(
                        deliveries,
                        defender,
                        CreateBombardment(defender, result, defender)
                    );
            }

            foreach (PlanetaryAssaultResult result in assaults)
            {
                if (result?.AttackingFaction == null || result.Planet == null)
                    continue;
                Faction defender =
                    result.OwnershipChange?.PreviousOwner
                    ?? GetCombatFaction(game, result.Planet.OwnerInstanceID);
                AddCombatDelivery(
                    deliveries,
                    result.AttackingFaction,
                    CreateAssault(result.AttackingFaction, result, defender)
                );
                if (defender?.InstanceID != result.AttackingFaction.InstanceID)
                    AddCombatDelivery(
                        deliveries,
                        defender,
                        CreateAssault(defender, result, defender)
                    );
            }
        }

        /// <summary>
        /// Creates space battle.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <param name="opponent">The opponent.</param>
        /// <param name="game">The game.</param>
        /// <returns>The created space battle.</returns>
        private MessageDelivery CreateSpaceBattle(
            Faction faction,
            SpaceCombatResult result,
            Faction opponent,
            GameRoot game
        )
        {
            if (result == null)
                return null;
            MessageResultOutcome outcome = GetOutcome(faction, result);
            if (outcome == MessageResultOutcome.None)
                return null;

            MessageDefinition definition = GetDefinition(MessageResultType.SpaceBattle, outcome);
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "faction", faction?.GetDisplayName() ?? string.Empty },
                { "opponent", opponent?.GetDisplayName() ?? string.Empty },
                { "system", result.Planet?.GetDisplayName() ?? string.Empty },
                { "factionOutcome", GetSideOutcome(faction, result).ToString() },
                { "opponentOutcome", GetSideOutcome(opponent, result).ToString() },
                {
                    "retreatSystem",
                    GetPlanetName(game, GetRetreatPlanetInstanceID(faction, result))
                },
                {
                    "opponentRetreatSystem",
                    GetPlanetName(game, GetRetreatPlanetInstanceID(opponent, result))
                },
            };
            MessageDelivery message = BuildCombatMessage(definition, faction, values);
            SetCombatLocation(message, result.Planet, GetFleet(faction, result));
            SetCombatReport(message, result, faction);
            return message;
        }

        /// <summary>
        /// Creates bombardment.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <param name="targetFaction">The target faction.</param>
        /// <returns>The created bombardment.</returns>
        private MessageDelivery CreateBombardment(
            Faction faction,
            BombardmentResult result,
            Faction targetFaction
        )
        {
            MessageDefinition definition = GetDefinition(
                MessageResultType.Bombardment,
                GetBombardmentOutcome(result),
                GetBombardmentOwnership(result),
                planetDestroyed: result.PlanetDestroyed
            );
            MessageDelivery message = BuildCombatMessage(
                definition,
                faction,
                CombatValues(result.AttackingFaction, targetFaction, result.Planet)
            );
            WithAdvisorNotification(
                message,
                faction?.InstanceID == result.AttackingFaction?.InstanceID
                    ? AdvisorNotificationType.None
                    : AdvisorNotificationType.Bombardment
            );
            SetCombatLocation(message, result.Planet, result.Planet);
            SetCombatReport(message, result, faction);
            return message;
        }

        /// <summary>
        /// Creates assault.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <param name="targetFaction">The target faction.</param>
        /// <returns>The created assault.</returns>
        private MessageDelivery CreateAssault(
            Faction faction,
            PlanetaryAssaultResult result,
            Faction targetFaction
        )
        {
            MessageDefinition definition = GetDefinition(
                MessageResultType.PlanetaryAssault,
                result.Success ? MessageResultOutcome.Success : MessageResultOutcome.Failed,
                GetAssaultOwnership(result)
            );
            MessageDelivery message = BuildCombatMessage(
                definition,
                faction,
                CombatValues(result.AttackingFaction, targetFaction, result.Planet),
                result.AttackingFaction
            );
            WithAdvisorNotification(
                message,
                faction?.InstanceID == result.AttackingFaction?.InstanceID
                    ? AdvisorNotificationType.None
                    : AdvisorNotificationType.PlanetaryAssault
            );
            SetCombatLocation(message, result.Planet, result.Planet);
            SetCombatReport(message, result, faction);
            return message;
        }

        /// <summary>
        /// Builds combat message.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <param name="imageFaction">The image faction.</param>
        /// <returns>The constructed combat message.</returns>
        private MessageDelivery BuildCombatMessage(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values,
            Faction imageFaction = null
        )
        {
            MessageDelivery message = _templateBuilder.Build(
                definition,
                faction,
                values,
                imageFaction
            );
            return WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Gets outcome.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested outcome.</returns>
        private static MessageResultOutcome GetOutcome(Faction faction, SpaceCombatResult result)
        {
            if (result.Winner == SpaceCombatResult.BattleOutcome.Draw)
                return MessageResultOutcome.Stalemate;
            if (GetSide(faction, result) is not CombatSide side)
                return MessageResultOutcome.None;
            return result.WinningSide == side
                ? MessageResultOutcome.Victory
                : MessageResultOutcome.Defeat;
        }

        /// <summary>
        /// Gets side.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested side.</returns>
        private static CombatSide? GetSide(Faction faction, SpaceCombatResult result)
        {
            if (faction?.InstanceID == GetOwnerID(result, CombatSide.Attacker))
                return CombatSide.Attacker;
            if (faction?.InstanceID == GetOwnerID(result, CombatSide.Defender))
                return CombatSide.Defender;
            return null;
        }

        /// <summary>
        /// Gets side outcome.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested side outcome.</returns>
        private static SpaceCombatResult.SideOutcome GetSideOutcome(
            Faction faction,
            SpaceCombatResult result
        ) => result.GetOutcome(GetSide(faction, result));

        /// <summary>
        /// Returns the recorded withdrawal destination for one battle perspective.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested retreat planet instance id.</returns>
        private static string GetRetreatPlanetInstanceID(
            Faction faction,
            SpaceCombatResult result
        ) =>
            GetSide(faction, result) switch
            {
                CombatSide.Attacker => result.AttackerRetreatPlanetInstanceID,
                CombatSide.Defender => result.DefenderRetreatPlanetInstanceID,
                _ => null,
            };

        /// <summary>
        /// Resolves a recorded planet ID for display without inferring combat state.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planetInstanceID">The planet instance id.</param>
        /// <returns>The requested planet name.</returns>
        private static string GetPlanetName(GameRoot game, string planetInstanceID) =>
            game.GetSceneNodeByInstanceID<Planet>(planetInstanceID)?.GetDisplayName()
            ?? string.Empty;

        /// <summary>
        /// Gets fleet.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested fleet.</returns>
        private static Fleet GetFleet(Faction faction, SpaceCombatResult result) =>
            GetSide(faction, result) switch
            {
                CombatSide.Attacker => result.AttackerFleet,
                CombatSide.Defender => result.DefenderFleet,
                _ => null,
            };

        /// <summary>
        /// Gets owner id.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <param name="side">The side.</param>
        /// <returns>The requested owner id.</returns>
        private static string GetOwnerID(SpaceCombatResult result, CombatSide side)
        {
            string ownerID = result?.GetOwner(side);
            if (!string.IsNullOrEmpty(ownerID))
                return ownerID;

            Fleet fleet = side switch
            {
                CombatSide.Attacker => result?.AttackerFleet,
                CombatSide.Defender => result?.DefenderFleet,
                _ => null,
            };
            return fleet?.GetOwnerInstanceID();
        }

        /// <summary>
        /// Gets bombardment outcome.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The requested bombardment outcome.</returns>
        private static MessageResultOutcome GetBombardmentOutcome(BombardmentResult result)
        {
            if (
                result.PlanetDestroyed
                || result.HeadquartersDestroyed
                || result.EnergyCapacityDamage > 0
                || result.RawResourceDamage > 0
                || result.DestroyedBuildings.Any()
                || result.DestroyedRegiments.Any()
            )
                return MessageResultOutcome.TargetLosses;
            return result.DestroyedCapitalShips.Any() || result.AttackerShipDamage.Any()
                ? MessageResultOutcome.AttackerLosses
                : MessageResultOutcome.NoLosses;
        }

        /// <summary>
        /// Gets bombardment ownership.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The requested bombardment ownership.</returns>
        private static MessagePlanetOwnership GetBombardmentOwnership(BombardmentResult result) =>
            Ownership(GetBombardmentDefenderID(result));

        /// <summary>
        /// Resolves the defending owner captured before bombardment changed planetary control.
        /// </summary>
        /// <param name="result">The bombardment whose defending faction is required.</param>
        /// <returns>The captured defender ID, with ownership-state fallbacks for older results.</returns>
        private static string GetBombardmentDefenderID(BombardmentResult result) =>
            !string.IsNullOrEmpty(result?.DefenderOwnerInstanceID) ? result.DefenderOwnerInstanceID
            : result?.OwnershipChange != null ? result.OwnershipChange.PreviousOwner?.InstanceID
            : result?.Planet?.OwnerInstanceID;

        /// <summary>
        /// Gets assault ownership.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The requested assault ownership.</returns>
        private static MessagePlanetOwnership GetAssaultOwnership(PlanetaryAssaultResult result) =>
            result?.OwnershipChange != null
                ? Ownership(result.OwnershipChange.PreviousOwner?.InstanceID)
                : Ownership(result?.Planet?.OwnerInstanceID);

        /// <summary>
        /// Classifies a planet by whether it has an owner.
        /// </summary>
        /// <param name="ownerID">The owner id.</param>
        /// <returns>Owned when an owner ID is present; otherwise neutral.</returns>
        private static MessagePlanetOwnership Ownership(string ownerID) =>
            string.IsNullOrEmpty(ownerID)
                ? MessagePlanetOwnership.Neutral
                : MessagePlanetOwnership.Owned;

        /// <summary>
        /// Builds template values describing combat participants and location.
        /// </summary>
        /// <param name="attacker">The attacker.</param>
        /// <param name="target">The target.</param>
        /// <param name="planet">The planet.</param>
        /// <returns>The combat message template values.</returns>
        private static Dictionary<string, string> CombatValues(
            Faction attacker,
            Faction target,
            Planet planet
        ) =>
            new Dictionary<string, string>
            {
                { "faction", attacker?.GetDisplayName() ?? string.Empty },
                { "target", target?.GetDisplayName() ?? string.Empty },
                { "system", planet?.GetDisplayName() ?? string.Empty },
            };

        /// <summary>
        /// Sets combat location.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="target">The target.</param>
        private static void SetCombatLocation(
            MessageDelivery message,
            Planet planet,
            IGameEntity target
        )
        {
            if (message == null)
                return;
            message.Message.EventLocationInstanceID = planet?.InstanceID;
            message.Message.NavigationTargetInstanceID = target?.InstanceID ?? planet?.InstanceID;
        }

        /// <summary>
        /// Creates the combat report delivered by a combat-result delivery.
        /// </summary>
        /// <param name="delivery">The prepared delivery that receives the combat report.</param>
        /// <param name="result">The completed combat result to capture.</param>
        /// <param name="recipient">The faction whose perspective the report represents.</param>
        private static void SetCombatReport(
            MessageDelivery delivery,
            GameResult result,
            Faction recipient
        )
        {
            if (delivery == null)
                return;

            delivery.ExistingMessage = CombatReport.Capture(
                result,
                recipient?.InstanceID,
                delivery.Message.Title,
                delivery.Message.Body
            );
        }

        /// <summary>
        /// Adds combat delivery.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="message">The message.</param>
        private void AddCombatDelivery(
            ICollection<MessageDelivery> deliveries,
            Faction faction,
            MessageDelivery message
        ) => AddDelivery(deliveries, faction, message);

        /// <summary>
        /// Gets combat faction.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="instanceID">The instance id.</param>
        /// <returns>The requested combat faction.</returns>
        private static Faction GetCombatFaction(GameRoot game, string instanceID) =>
            string.IsNullOrEmpty(instanceID)
                ? null
                : game.GetFactions().FirstOrDefault(faction => faction.InstanceID == instanceID);
    }
    #endregion
    #region MessageFactory.Deployments
    /// <summary>
    /// Translates completed deployments and failed facility arrivals into unit reports.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds deployment messages.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddDeploymentMessages(
            IEnumerable<GameObjectDeployedResult> results,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            GameObjectDeployedResult[] deploymentResults = (
                results ?? Enumerable.Empty<GameObjectDeployedResult>()
            )
                .Where(result => result?.GameObject is IManufacturable)
                .ToArray();

            foreach (
                GameObjectDeployedResult result in deploymentResults.Where(result =>
                    result.GameObject is not Regiment
                )
            )
            {
                IManufacturable unit = (IManufacturable)result.GameObject;
                ISceneNode node = unit;
                Planet destination = node?.GetParentOfType<Planet>();
                Faction faction = GetDeploymentFaction(game, unit.GetOwnerInstanceID());
                MessageDelivery message = unit is Building building
                    ? building.Movement == null
                        ? CreateFacilityMessage(faction, building, destination)
                        : null
                    : CreateUnit(faction, unit as IGameEntity, destination);
                AddDelivery(deliveries, faction, message);
            }

            var regimentItems = deploymentResults
                .Where(result => result.GameObject is Regiment)
                .Select(result =>
                {
                    Regiment regiment = (Regiment)result.GameObject;
                    Planet destination = regiment.GetParentOfType<Planet>();
                    Faction faction = GetDeploymentFaction(game, regiment.GetOwnerInstanceID());
                    return new
                    {
                        Regiment = regiment,
                        Result = result,
                        Destination = destination,
                        Faction = faction,
                        Definition = GetDefinition(
                            MessageResultType.RegimentDeployed,
                            gameObjectTypeId: regiment.TypeID
                        ),
                    };
                })
                .Where(item => item.Faction != null && item.Definition != null);
            foreach (
                var group in regimentItems.GroupBy(item =>
                    (
                        item.Faction.InstanceID,
                        DestinationInstanceID: item.Destination?.InstanceID,
                        item.Definition,
                        Type: item.Definition.GetMessageType(item.Regiment.GetParent())
                    )
                )
            )
            {
                var first = group.First();
                AddDelivery(
                    deliveries,
                    first.Faction,
                    CreateRegiments(
                        first.Faction,
                        group.Select(item => item.Regiment),
                        first.Destination,
                        first.Definition,
                        group.Key.Type
                    )
                );
            }
        }

        /// <summary>
        /// Adds facility loss messages.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddFacilityLossMessages(
            IEnumerable<GameObjectDestroyedOnArrivalResult> results,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (GameObjectDestroyedOnArrivalResult result in results)
            {
                if (result.DestroyedObject is not Building building)
                    continue;
                Planet destination = GetDeploymentPlanet(result.Context ?? result.Ref);
                Faction faction = GetDeploymentFaction(game, building.GetOwnerInstanceID());
                MessageDefinition definition = GetDefinition(MessageResultType.FacilityLost);
                MessageDelivery message = BuildDeploymentMessage(
                    definition,
                    faction,
                    new Dictionary<string, string>
                    {
                        { "item", building.GetDisplayName() ?? string.Empty },
                        { "system", destination?.GetDisplayName() ?? string.Empty },
                    }
                );
                SetDeploymentLocation(message, destination, destination);
                AddDelivery(deliveries, faction, message);
            }
        }

        /// <summary>
        /// Reports squadrons lost during save restoration to their owning faction.
        /// </summary>
        /// <param name="results">The stranded squadrons that could not be recovered.</param>
        /// <param name="game">The restored game used to resolve each recipient.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        private void AddStrandedStarfighterLossMessages(
            IEnumerable<StrandedStarfighterLostResult> results,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (
                var losses in results.GroupBy(result =>
                    (result.Fighter.OwnerInstanceID, result.Planet)
                )
            )
            {
                Planet planet = losses.Key.Planet;
                string squadrons = string.Join(
                    "\n",
                    losses.Select(result => result.Fighter.GetDisplayName())
                );
                var message = new StatusMessage(
                    MessageType.Fleet,
                    "Stranded squadrons lost",
                    $"The following squadrons were lost at {planet.GetDisplayName()} when this save was loaded. They had no reachable recovery destination.\n\n{squadrons}"
                )
                {
                    EventLocationInstanceID = planet.InstanceID,
                    NavigationTargetInstanceID = planet.InstanceID,
                };
                AddDelivery(
                    deliveries,
                    game.GetFactionByOwnerInstanceID(losses.Key.OwnerInstanceID),
                    new MessageDelivery { Message = message }
                );
            }
        }

        /// <summary>
        /// Creates facility message.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="building">The building.</param>
        /// <param name="destination">The destination.</param>
        /// <returns>The created facility message.</returns>
        public MessageDelivery CreateFacilityMessage(
            Faction faction,
            Building building,
            Planet destination
        )
        {
            BuildingType buildingType = building?.BuildingType ?? BuildingType.None;
            if (buildingType == BuildingType.None)
                return null;
            MessageDefinition definition = GetDefinition(
                MessageResultType.FacilityDeployed,
                buildingType: buildingType
            );
            MessageDelivery message = BuildDeploymentMessage(
                definition,
                faction,
                new Dictionary<string, string>
                {
                    { "item", building.GetDisplayName() ?? string.Empty },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                },
                imageOverride: building.MessageImagePath
            );
            SetDeploymentLocation(message, destination, building);
            return message;
        }

        /// <summary>
        /// Creates unit.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="unit">The unit.</param>
        /// <param name="destination">The destination.</param>
        /// <returns>The created unit.</returns>
        private MessageDelivery CreateUnit(Faction faction, IGameEntity unit, Planet destination)
        {
            MessageResultType resultType = unit switch
            {
                CapitalShip { CanDestroyPlanets: true } => MessageResultType.DeathStarDeployed,
                CapitalShip => MessageResultType.CapitalShipDeployed,
                Starfighter => MessageResultType.StarfighterDeployed,
                Regiment => MessageResultType.RegimentDeployed,
                _ => MessageResultType.None,
            };
            if (resultType == MessageResultType.None)
                return null;
            string itemName = unit.GetDisplayName() ?? string.Empty;
            MessageDefinition definition = GetDefinition(resultType, gameObjectTypeId: unit.TypeID);
            ISceneNode node = unit as ISceneNode;
            MessageDelivery message = BuildDeploymentMessage(
                definition,
                faction,
                new Dictionary<string, string>
                {
                    { "item", itemName },
                    { "type", itemName },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                },
                imageOverride: (unit as IEncyclopediaSource)?.EncyclopediaImagePath,
                messageType: definition?.GetMessageType(node?.GetParent())
            );
            SetDeploymentLocation(message, destination, node);
            return message;
        }

        /// <summary>
        /// Creates regiments.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="regiments">The regiments.</param>
        /// <param name="destination">The destination.</param>
        /// <param name="definition">The definition.</param>
        /// <param name="messageType">The category shared by the deployed regiments.</param>
        /// <returns>The created regiments.</returns>
        private MessageDelivery CreateRegiments(
            Faction faction,
            IEnumerable<Regiment> regiments,
            Planet destination,
            MessageDefinition definition,
            MessageType messageType
        )
        {
            Regiment[] regimentArray = regiments?.Where(regiment => regiment != null).ToArray();
            if (regimentArray == null || regimentArray.Length == 0)
                return null;
            string firstName = regimentArray[0].GetDisplayName() ?? string.Empty;
            MessageDelivery message = BuildDeploymentMessage(
                definition,
                faction,
                new Dictionary<string, string>
                {
                    { "item", firstName },
                    {
                        "items",
                        string.Join(
                            "\n",
                            regimentArray.Select(regiment => regiment.GetDisplayName())
                        )
                    },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                },
                imageOverride: regimentArray[0].EncyclopediaImagePath,
                messageType: messageType
            );
            SetDeploymentLocation(message, destination, regimentArray[0]);
            return message;
        }

        /// <summary>
        /// Builds deployment message.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <param name="imageOverride">The image override.</param>
        /// <param name="messageType">The category selected for this deployment, if specified.</param>
        /// <returns>The constructed deployment message.</returns>
        private MessageDelivery BuildDeploymentMessage(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values,
            string imageOverride = null,
            MessageType? messageType = null
        )
        {
            MessageDelivery message = _templateBuilder.Build(
                definition,
                faction,
                values,
                imageOverride: imageOverride,
                messageType: messageType
            );
            return WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Gets deployment planet.
        /// </summary>
        /// <param name="entity">The entity.</param>
        /// <returns>The requested deployment planet.</returns>
        private static Planet GetDeploymentPlanet(IGameEntity entity) =>
            entity is Planet planet ? planet
            : entity is ISceneNode node
                ? node.GetParentOfType<Planet>() ?? node.GetLastParent() as Planet
            : null;

        /// <summary>
        /// Sets deployment location.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="target">The target.</param>
        private static void SetDeploymentLocation(
            MessageDelivery message,
            Planet planet,
            ISceneNode target
        )
        {
            if (message == null)
                return;
            message.Message.EventLocationInstanceID = planet?.InstanceID;
            message.Message.NavigationTargetInstanceID = (target ?? planet)?.InstanceID;
        }

        /// <summary>
        /// Gets deployment faction.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="instanceID">The instance id.</param>
        /// <returns>The requested deployment faction.</returns>
        private static Faction GetDeploymentFaction(GameRoot game, string instanceID) =>
            string.IsNullOrEmpty(instanceID)
                ? null
                : game.GetFactions().FirstOrDefault(faction => faction.InstanceID == instanceID);
    }
    #endregion
    #region MessageFactory.Economy
    /// <summary>
    /// Translates economic simulation results into faction message deliveries.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds smuggling messages.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddSmugglingMessages(
            IEnumerable<SmugglingChangedResult> results,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (SmugglingChangedResult result in results)
            {
                if (result.NewPercent == 0 && result.EndedByOwnershipChange)
                    continue;

                AddSmugglingDelivery(deliveries, result.Controller, result, false);
                AddSmugglingDelivery(deliveries, result.Beneficiary, result, true);
            }
        }

        /// <summary>
        /// Adds manufacturing messages.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddManufacturingMessages(
            IEnumerable<ManufacturingIdleResult> results,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (ManufacturingIdleResult result in results)
            {
                if (result.ManufacturingType == ManufacturingType.None)
                    continue;

                MessageDelivery message = BuildEconomyMessage(
                    GetDefinition(
                        MessageResultType.ManufacturingIdle,
                        manufacturingType: result.ManufacturingType
                    ),
                    result.Faction,
                    new Dictionary<string, string>
                    {
                        { "system", result.ProductionPlanet?.GetDisplayName() ?? string.Empty },
                    }
                );
                if (message != null)
                {
                    message.Message.EventLocationInstanceID = result.ProductionPlanet?.InstanceID;
                    message.Message.NavigationTargetInstanceID = result
                        .ProductionPlanet
                        ?.InstanceID;
                }
                WithAdvisorNotification(message, AdvisorNotificationType.Manufacturing);
                AddDelivery(deliveries, result.Faction, message);
            }
        }

        /// <summary>
        /// Adds smuggling delivery.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="recipient">The recipient.</param>
        /// <param name="result">The result.</param>
        /// <param name="receivesBenefits">Whether receives benefits.</param>
        private void AddSmugglingDelivery(
            ICollection<MessageDelivery> deliveries,
            Faction recipient,
            SmugglingChangedResult result,
            bool receivesBenefits
        )
        {
            bool active = result.NewPercent != 0;
            MessageResultType resultType = (receivesBenefits, active) switch
            {
                (false, true) => MessageResultType.SmugglingLosses,
                (false, false) => MessageResultType.SmugglingLossesEnded,
                (true, true) => MessageResultType.SmugglingBenefits,
                _ => MessageResultType.SmugglingBenefitsEnded,
            };
            MessageDelivery message = BuildEconomyMessage(
                GetDefinition(resultType),
                recipient,
                new Dictionary<string, string>
                {
                    { "system", result.Planet?.GetDisplayName() ?? string.Empty },
                }
            );
            if (message != null)
            {
                message.Message.EventLocationInstanceID = result.Planet?.InstanceID;
                message.Message.NavigationTargetInstanceID = result.Planet?.InstanceID;
            }
            AddDelivery(deliveries, recipient, message);
        }

        /// <summary>
        /// Builds economy message.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <returns>The constructed economy message.</returns>
        private MessageDelivery BuildEconomyMessage(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values
        )
        {
            MessageDelivery message = _templateBuilder.Build(definition, faction, values);
            return WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }
    }
    #endregion
    #region MessageFactory.Maintenance
    /// <summary>
    /// Groups maintenance losses and translates them into faction reports.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds maintenance messages.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddMaintenanceMessages(
            IEnumerable<GameObjectAutoscrappedResult> results,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            MessageDefinition definition = GetDefinition(MessageResultType.MaintenanceAutoscrap);
            var reportItems = (results ?? Enumerable.Empty<GameObjectAutoscrappedResult>())
                .Where(result => result != null)
                .Select(result =>
                {
                    Planet location = GetMaintenancePlanet(
                        result.Context ?? result.Ref ?? result.DestroyedObject
                    );
                    Faction faction =
                        GetOwner(game, result.DestroyedObject)
                        ?? GetOwner(game, result.Ref)
                        ?? GetMaintenanceFaction(game, location?.OwnerInstanceID);
                    return new
                    {
                        Result = result,
                        Location = location,
                        Faction = faction,
                    };
                })
                .Where(item => item.Faction != null && definition != null);

            foreach (
                var group in reportItems.GroupBy(item =>
                    (item.Faction.InstanceID, LocationInstanceID: item.Location?.InstanceID)
                )
            )
            {
                var first = group.First();
                GameObjectAutoscrappedResult[] groupedResults = group
                    .Select(item => item.Result)
                    .ToArray();
                MessageDelivery message = _templateBuilder.Build(
                    definition,
                    first.Faction,
                    new Dictionary<string, string>
                    {
                        {
                            "item",
                            groupedResults[0].DestroyedObject?.GetDisplayName() ?? string.Empty
                        },
                        {
                            "items",
                            string.Join(
                                "\n",
                                groupedResults.Select(result =>
                                    result.DestroyedObject?.GetDisplayName() ?? string.Empty
                                )
                            )
                        },
                        { "system", first.Location?.GetDisplayName() ?? string.Empty },
                    }
                );
                if (message != null)
                {
                    message.Message.EventLocationInstanceID = first.Location?.InstanceID;
                    message.Message.NavigationTargetInstanceID =
                        (groupedResults[0].DestroyedObject as ISceneNode)?.InstanceID
                        ?? first.Location?.InstanceID;
                }
                WithAdvisorNotification(
                    message,
                    AdvisorNotificationPolicy.GetDefault(definition.ResultType)
                );
                AddDelivery(deliveries, first.Faction, message);
            }
        }

        /// <summary>
        /// Gets maintenance planet.
        /// </summary>
        /// <param name="entity">The entity.</param>
        /// <returns>The requested maintenance planet.</returns>
        private static Planet GetMaintenancePlanet(IGameEntity entity)
        {
            if (entity is Planet planet)
                return planet;
            return entity is ISceneNode node
                ? node.GetParentOfType<Planet>() ?? node.GetLastParent() as Planet
                : null;
        }

        /// <summary>
        /// Gets owner.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="entity">The entity.</param>
        /// <returns>The requested owner.</returns>
        private static Faction GetOwner(GameRoot game, IGameEntity entity) =>
            entity is ISceneNode node
                ? GetMaintenanceFaction(game, node.GetOwnerInstanceID())
                : null;

        /// <summary>
        /// Gets maintenance faction.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="instanceID">The instance id.</param>
        /// <returns>The requested maintenance faction.</returns>
        private static Faction GetMaintenanceFaction(GameRoot game, string instanceID) =>
            string.IsNullOrEmpty(instanceID)
                ? null
                : game.GetFactions().FirstOrDefault(faction => faction.InstanceID == instanceID);
    }
    #endregion
    #region MessageFactory.Politics
    /// <summary>
    /// Translates uprising and popular-support ownership results into faction messages.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds uprising messages.
        /// </summary>
        /// <param name="nearResults">The near results.</param>
        /// <param name="startedResults">The started results.</param>
        /// <param name="endedResults">The ended results.</param>
        /// <param name="incidentResults">The incidents that supplied informant intelligence.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddUprisingMessages(
            IEnumerable<PlanetNearUprisingResult> nearResults,
            IEnumerable<PlanetUprisingStartedResult> startedResults,
            IEnumerable<PlanetUprisingEndedResult> endedResults,
            IEnumerable<PlanetUprisingIncidentResult> incidentResults,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (PlanetNearUprisingResult result in nearResults)
            {
                Faction controller = GetPoliticalFaction(game, result.Planet?.OwnerInstanceID);
                AddPoliticalDelivery(
                    deliveries,
                    controller,
                    CreateNearUprising(controller, result)
                );
            }

            foreach (PlanetUprisingStartedResult result in startedResults)
            {
                Faction controller = GetPoliticalFaction(game, result.Planet?.OwnerInstanceID);
                AddPoliticalDelivery(
                    deliveries,
                    controller,
                    CreateUprisingStarted(controller, result, controller)
                );
                if (result.InstigatorFaction?.InstanceID != controller?.InstanceID)
                {
                    AddPoliticalDelivery(
                        deliveries,
                        result.InstigatorFaction,
                        CreateUprisingStarted(result.InstigatorFaction, result, controller)
                    );
                }
            }

            foreach (PlanetUprisingEndedResult result in endedResults)
            {
                Faction controller =
                    GetPoliticalFaction(game, result.Planet?.OwnerInstanceID) ?? result.Faction;
                AddPoliticalDelivery(
                    deliveries,
                    controller,
                    CreateUprisingEnded(controller, result, controller)
                );
                if (controller == null || result.Planet == null)
                    continue;

                FogOfWarQueries visibility = new(game);
                foreach (Faction recipient in game.GetFactions())
                {
                    if (
                        recipient.InstanceID == controller.InstanceID
                        || !visibility.IsPlanetControlVisible(result.Planet, recipient)
                    )
                        continue;

                    AddPoliticalDelivery(
                        deliveries,
                        recipient,
                        CreateUprisingEnded(recipient, result, controller)
                    );
                }
            }

            foreach (PlanetUprisingIncidentResult result in incidentResults)
            {
                MessageDelivery message = BuildPoliticalMessage(
                    MessageResultType.InformantsReport,
                    result.Recipient,
                    new Dictionary<string, string> { { "system", result.Planet.GetDisplayName() } },
                    result.Planet.InstanceID,
                    AdvisorNotificationType.None
                );
                if (message != null)
                    message.AdvisorSubjectNotification = AdvisorSubjectNotification.Report;
                AddPoliticalDelivery(deliveries, result.Recipient, message);
            }
        }

        /// <summary>
        /// Adds political ownership messages for colonized planets.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="endedUprisings">Uprisings that ended during the same operation.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddOwnershipMessages(
            IEnumerable<PlanetOwnershipChangedResult> results,
            IEnumerable<PlanetUprisingEndedResult> endedUprisings,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            HashSet<Planet> endedUprisingPlanets = (
                endedUprisings ?? Array.Empty<PlanetUprisingEndedResult>()
            )
                .Where(result => result?.Planet != null)
                .Select(result => result.Planet)
                .ToHashSet();
            foreach (PlanetOwnershipChangedResult result in results)
            {
                if (
                    result.Planet?.IsColonized != true
                    || endedUprisingPlanets.Contains(result.Planet)
                )
                    continue;

                if (
                    result.NewOwner != null
                    && result.Reason != PlanetOwnershipChangeReason.PopularSupport
                    && result.Reason != PlanetOwnershipChangeReason.GarrisonRemoved
                )
                    continue;

                foreach (Faction recipient in GetRecipients(result, game))
                {
                    MessageDelivery message =
                        recipient == result.NewOwner ? CreateJoined(result)
                        : result.NewOwner != null ? CreateJoinedEnemy(result, recipient)
                        : CreateNeutrality(result, recipient);
                    AddPoliticalDelivery(deliveries, recipient, message);
                }
            }
        }

        /// <summary>
        /// Creates near uprising.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The created near uprising.</returns>
        private MessageDelivery CreateNearUprising(Faction faction, PlanetNearUprisingResult result)
        {
            if (result == null)
                return null;
            return BuildPoliticalMessage(
                MessageResultType.NearUprising,
                faction,
                new Dictionary<string, string>
                {
                    { "system", result.Planet?.GetDisplayName() ?? string.Empty },
                },
                result.Planet?.InstanceID,
                AdvisorNotificationType.NegativePopularSupport
            );
        }

        /// <summary>
        /// Creates uprising started.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <param name="controller">The controller.</param>
        /// <returns>The created uprising started.</returns>
        private MessageDelivery CreateUprisingStarted(
            Faction faction,
            PlanetUprisingStartedResult result,
            Faction controller
        )
        {
            if (result == null)
                return null;
            AdvisorNotificationType notification =
                faction?.InstanceID == controller?.InstanceID
                    ? AdvisorNotificationType.NegativePopularSupport
                    : AdvisorNotificationType.PositivePopularSupport;
            return BuildPoliticalMessage(
                MessageResultType.UprisingStarted,
                faction,
                new Dictionary<string, string>
                {
                    { "faction", controller?.GetDisplayName() ?? string.Empty },
                    { "system", result.Planet?.GetDisplayName() ?? string.Empty },
                },
                result.Planet?.InstanceID,
                notification
            );
        }

        /// <summary>
        /// Creates uprising ended.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <param name="controller">The controller.</param>
        /// <returns>The created uprising ended.</returns>
        private MessageDelivery CreateUprisingEnded(
            Faction faction,
            PlanetUprisingEndedResult result,
            Faction controller
        )
        {
            if (result == null)
                return null;
            return BuildPoliticalMessage(
                MessageResultType.UprisingEnded,
                faction,
                new Dictionary<string, string>
                {
                    { "faction", controller?.GetDisplayName() ?? string.Empty },
                    { "system", result.Planet?.GetDisplayName() ?? string.Empty },
                },
                result.Planet?.InstanceID,
                faction?.InstanceID == controller?.InstanceID
                    ? AdvisorNotificationType.PositivePopularSupport
                    : AdvisorNotificationType.NegativePopularSupport,
                controller
            );
        }

        /// <summary>
        /// Creates joined.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The created joined.</returns>
        private MessageDelivery CreateJoined(PlanetOwnershipChangedResult result)
        {
            if (result?.NewOwner == null)
                return null;
            return BuildPoliticalMessage(
                MessageResultType.PlanetJoinedBySupport,
                result.NewOwner,
                Values(result.NewOwner, result.Planet?.GetDisplayName()),
                result.Planet?.InstanceID,
                AdvisorNotificationType.PositivePopularSupport
            );
        }

        /// <summary>
        /// Creates joined enemy.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <param name="recipient">The recipient.</param>
        /// <returns>The created joined enemy.</returns>
        private MessageDelivery CreateJoinedEnemy(
            PlanetOwnershipChangedResult result,
            Faction recipient
        )
        {
            if (
                result?.NewOwner == null
                || recipient == null
                || recipient.InstanceID == result.NewOwner.InstanceID
            )
                return null;
            return BuildPoliticalMessage(
                MessageResultType.PlanetJoinedEnemyBySupport,
                recipient,
                Values(result.NewOwner, result.Planet?.GetDisplayName()),
                result.Planet?.InstanceID,
                AdvisorNotificationType.NegativePopularSupport,
                result.NewOwner
            );
        }

        /// <summary>
        /// Creates neutrality.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <param name="recipient">The recipient.</param>
        /// <returns>The created neutrality.</returns>
        private MessageDelivery CreateNeutrality(
            PlanetOwnershipChangedResult result,
            Faction recipient
        )
        {
            if (result?.PreviousOwner == null || result.NewOwner != null || recipient == null)
                return null;
            return BuildPoliticalMessage(
                MessageResultType.PlanetDeclaredNeutralityBySupport,
                recipient,
                Values(result.PreviousOwner, result.Planet?.GetDisplayName()),
                result.Planet?.InstanceID,
                AdvisorNotificationType.None
            );
        }

        /// <summary>
        /// Builds political message.
        /// </summary>
        /// <param name="resultType">The result type.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <param name="planetInstanceID">The planet instance id.</param>
        /// <param name="notification">The notification.</param>
        /// <param name="imageFaction">The image faction.</param>
        /// <returns>The constructed political message.</returns>
        private MessageDelivery BuildPoliticalMessage(
            MessageResultType resultType,
            Faction faction,
            Dictionary<string, string> values,
            string planetInstanceID,
            AdvisorNotificationType notification,
            Faction imageFaction = null
        )
        {
            MessageDefinition definition = GetDefinition(resultType);
            MessageDelivery message = _templateBuilder.Build(
                definition,
                faction,
                values,
                imageFaction
            );
            if (message != null)
            {
                message.Message.EventLocationInstanceID = planetInstanceID;
                message.Message.NavigationTargetInstanceID = planetInstanceID;
            }
            if (message != null)
                message.NotificationType = notification;
            return message;
        }

        /// <summary>
        /// Adds political delivery.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="message">The message.</param>
        private void AddPoliticalDelivery(
            ICollection<MessageDelivery> deliveries,
            Faction faction,
            MessageDelivery message
        ) => AddDelivery(deliveries, faction, message);

        /// <summary>
        /// Builds template values describing a faction and planet.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planetName">The planet name.</param>
        /// <returns>The political message template values.</returns>
        private static Dictionary<string, string> Values(Faction faction, string planetName) =>
            new Dictionary<string, string>
            {
                { "faction", faction?.GetDisplayName() ?? string.Empty },
                { "system", planetName ?? string.Empty },
            };

        /// <summary>
        /// Gets recipients.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <param name="game">The game.</param>
        /// <returns>The requested recipients.</returns>
        private static IEnumerable<Faction> GetRecipients(
            PlanetOwnershipChangedResult result,
            GameRoot game
        )
        {
            HashSet<string> recipientIds = new HashSet<string>(
                result.ObserverFactionInstanceIDs ?? Enumerable.Empty<string>()
            );
            if (result.PreviousOwner != null)
                recipientIds.Add(result.PreviousOwner.InstanceID);
            if (result.NewOwner != null)
                recipientIds.Add(result.NewOwner.InstanceID);
            return game.GetFactions().Where(faction => recipientIds.Contains(faction.InstanceID));
        }

        /// <summary>
        /// Gets political faction.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="instanceID">The instance id.</param>
        /// <returns>The requested political faction.</returns>
        private static Faction GetPoliticalFaction(GameRoot game, string instanceID) =>
            string.IsNullOrEmpty(instanceID)
                ? null
                : game.GetFactions().FirstOrDefault(faction => faction.InstanceID == instanceID);
    }
    #endregion
    #region MessageFactory.Repairs
    /// <summary>
    /// Translates completed ship repairs into faction message deliveries.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds repair messages.
        /// </summary>
        /// <param name="shipResults">The ship results.</param>
        /// <param name="fighterResults">The fighter results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddRepairMessages(
            IEnumerable<CapitalShipRepairedResult> shipResults,
            IEnumerable<FighterDamageResult> fighterResults,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (CapitalShipRepairedResult result in shipResults)
            {
                if (result?.Ship == null || result.Ship.NeedsRepair)
                    continue;
                AddRepairDelivery(
                    deliveries,
                    game,
                    result.Ship,
                    MessageResultType.CapitalShipRepaired
                );
            }

            foreach (FighterDamageResult result in fighterResults)
            {
                if (result?.Fighter == null || result.Fighter.HasLosses())
                    continue;
                AddRepairDelivery(
                    deliveries,
                    game,
                    result.Fighter,
                    MessageResultType.StarfighterRepaired
                );
            }
        }

        /// <summary>
        /// Adds repair delivery.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="game">The game.</param>
        /// <param name="unit">The unit.</param>
        /// <param name="resultType">The result type.</param>
        private void AddRepairDelivery(
            ICollection<MessageDelivery> deliveries,
            GameRoot game,
            ISceneNode unit,
            MessageResultType resultType
        )
        {
            Faction faction = game.GetFactions()
                .FirstOrDefault(candidate => candidate.InstanceID == unit.GetOwnerInstanceID());
            MessageDefinition definition = GetDefinition(resultType);
            ISceneNode attachment = unit.GetParent();
            MessageDelivery message = _templateBuilder.Build(
                definition,
                faction,
                new Dictionary<string, string>
                {
                    { "item", unit.GetDisplayName() ?? string.Empty },
                    { "attachment", attachment?.GetDisplayName() ?? string.Empty },
                },
                imageOverride: (unit as IEncyclopediaSource)?.EncyclopediaImagePath,
                messageType: definition?.GetMessageType(attachment)
            );
            if (message != null)
            {
                message.Message.EventLocationInstanceID =
                    unit.GetParentOfType<Planet>()?.InstanceID;
                message.Message.NavigationTargetInstanceID = unit.InstanceID;
            }
            WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
            AddDelivery(deliveries, faction, message);
        }
    }
    #endregion
    #region MessageFactory.Research
    /// <summary>
    /// Translates research results into faction message deliveries.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds research messages.
        /// </summary>
        /// <param name="completedResults">The completed results.</param>
        /// <param name="exhaustedResults">The exhausted results.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddResearchMessages(
            IEnumerable<ResearchOrderedResult> completedResults,
            IEnumerable<ResearchExhaustedResult> exhaustedResults,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (ResearchOrderedResult result in completedResults)
            {
                if (result?.Technology == null)
                    continue;

                MessageDelivery message = BuildResearchMessage(
                    GetDefinition(
                        MessageResultType.ResearchComplete,
                        discipline: result.Discipline
                    ),
                    result.Faction,
                    new Dictionary<string, string>
                    {
                        { "item", GetResearchDisplayName(result.Technology.GetReference()) },
                    }
                );
                AddDelivery(deliveries, result.Faction, message);
            }

            foreach (ResearchExhaustedResult result in exhaustedResults)
            {
                if (result == null)
                    continue;

                MessageDelivery message = BuildResearchMessage(
                    GetDefinition(
                        MessageResultType.ResearchExhausted,
                        discipline: result.Discipline
                    ),
                    result.Faction,
                    new Dictionary<string, string>()
                );
                AddDelivery(deliveries, result.Faction, message);
            }
        }

        /// <summary>
        /// Builds research message.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <returns>The constructed research message.</returns>
        private MessageDelivery BuildResearchMessage(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values
        )
        {
            MessageDelivery message = _templateBuilder.Build(definition, faction, values);
            return WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Gets research display name.
        /// </summary>
        /// <param name="entity">The entity.</param>
        /// <returns>The requested research display name.</returns>
        private static string GetResearchDisplayName(IGameEntity entity) =>
            entity?.GetDisplayName() ?? string.Empty;
    }
    #endregion
    #region MessageFactory.Strategy
    /// <summary>
    /// Translates strategic objectives and planet incidents into faction reports.
    /// </summary>
    public partial class MessageFactory
    {
        /// <summary>
        /// Adds objective messages.
        /// </summary>
        /// <param name="ownershipResults">The ownership results.</param>
        /// <param name="headquartersResults">The headquarters results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        private void AddObjectiveMessages(
            IEnumerable<PlanetOwnershipChangedResult> ownershipResults,
            IEnumerable<HeadquartersDestroyedResult> headquartersResults,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (PlanetOwnershipChangedResult result in ownershipResults)
            {
                MessageDefinition definition = Find(
                    MessageResultType.PlanetCaptured,
                    result.Planet?.InstanceID,
                    result.PreviousOwner?.InstanceID,
                    result.NewOwner?.InstanceID,
                    null
                );
                if (definition == null)
                    continue;

                foreach (Faction recipient in GetOwnershipRecipients(result, game))
                {
                    MessageDelivery message = BuildStrategicMessage(
                        definition,
                        recipient,
                        new Dictionary<string, string>
                        {
                            { "system", result.Planet?.GetDisplayName() ?? string.Empty },
                            {
                                "previousFaction",
                                result.PreviousOwner?.GetDisplayName() ?? string.Empty
                            },
                            { "newFaction", result.NewOwner?.GetDisplayName() ?? string.Empty },
                        },
                        result.NewOwner
                    );
                    SetStrategicLocation(message, result.Planet, result.Planet);
                    AddDelivery(deliveries, recipient, message);
                }
            }

            foreach (HeadquartersDestroyedResult result in headquartersResults)
            {
                MessageDefinition definition = Find(
                    MessageResultType.HeadquartersDestroyed,
                    result.Planet?.InstanceID,
                    null,
                    null,
                    result.Defender?.InstanceID
                );
                if (definition == null)
                    continue;

                foreach (
                    Faction recipient in new[] { result.Attacker, result.Defender }
                        .Where(faction => faction != null)
                        .Distinct()
                )
                {
                    MessageDelivery message = BuildStrategicMessage(
                        definition,
                        recipient,
                        new Dictionary<string, string>
                        {
                            { "system", result.Planet?.GetDisplayName() ?? string.Empty },
                            { "attacker", result.Attacker?.GetDisplayName() ?? string.Empty },
                            { "defender", result.Defender?.GetDisplayName() ?? string.Empty },
                        },
                        result.Attacker
                    );
                    SetStrategicLocation(message, result.Planet, result.Headquarters);
                    AddDelivery(deliveries, recipient, message);
                }
            }
        }

        /// <summary>
        /// Finds the requested operation.
        /// </summary>
        /// <param name="resultType">The result type.</param>
        /// <param name="planetInstanceID">The planet instance id.</param>
        /// <param name="previousOwnerInstanceID">The previous owner instance id.</param>
        /// <param name="newOwnerInstanceID">The new owner instance id.</param>
        /// <param name="factionInstanceID">The faction instance id.</param>
        /// <returns>The matching value.</returns>
        private MessageDefinition Find(
            MessageResultType resultType,
            string planetInstanceID,
            string previousOwnerInstanceID,
            string newOwnerInstanceID,
            string factionInstanceID
        ) =>
            _definitions.FirstOrDefault(definition =>
                definition.ResultType == resultType
                && Matches(definition.PlanetInstanceID, planetInstanceID)
                && Matches(definition.PreviousOwnerInstanceID, previousOwnerInstanceID)
                && Matches(definition.NewOwnerInstanceID, newOwnerInstanceID)
                && Matches(definition.FactionInstanceID, factionInstanceID)
            );

        /// <summary>
        /// Builds strategic message.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="recipient">The recipient.</param>
        /// <param name="values">The values.</param>
        /// <param name="imageFaction">The image faction.</param>
        /// <returns>The constructed strategic message.</returns>
        private MessageDelivery BuildStrategicMessage(
            MessageDefinition definition,
            Faction recipient,
            Dictionary<string, string> values,
            Faction imageFaction
        )
        {
            MessageDelivery message = _templateBuilder.Build(
                definition,
                recipient,
                values,
                imageFaction
            );
            return WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Sets strategic location.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="target">The target.</param>
        private static void SetStrategicLocation(
            MessageDelivery message,
            ISceneNode planet,
            ISceneNode target
        )
        {
            if (message == null)
                return;
            message.Message.EventLocationInstanceID = planet?.InstanceID;
            message.Message.NavigationTargetInstanceID = (target ?? planet)?.InstanceID;
        }

        /// <summary>
        /// Gets ownership recipients.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <param name="game">The game.</param>
        /// <returns>The requested ownership recipients.</returns>
        private static IEnumerable<Faction> GetOwnershipRecipients(
            PlanetOwnershipChangedResult result,
            GameRoot game
        )
        {
            HashSet<string> recipientIDs = new HashSet<string>(
                result.ObserverFactionInstanceIDs ?? Enumerable.Empty<string>()
            );
            if (result.PreviousOwner != null)
                recipientIDs.Add(result.PreviousOwner.InstanceID);
            if (result.NewOwner != null)
                recipientIDs.Add(result.NewOwner.InstanceID);
            return game.GetFactions().Where(faction => recipientIDs.Contains(faction.InstanceID));
        }

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="selector">The selector.</param>
        /// <param name="value">The value.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(string selector, string value) =>
            string.IsNullOrWhiteSpace(selector)
            || string.Equals(selector, value, StringComparison.Ordinal);

        /// <summary>
        /// Resolves authored text against the selected subjects and location without delivering it.
        /// </summary>
        /// <param name="definition">The authored text and resolved background and voice assets.</param>
        /// <param name="recipient">The faction receiving the message.</param>
        /// <param name="subject">The subject used for text and navigation.</param>
        /// <param name="relatedSubject">The related subject used for text.</param>
        /// <param name="location">The selected event location.</param>
        /// <param name="overlayImagePath">The resolved subject overlay.</param>
        /// <param name="notification">The authored advisor presentation.</param>
        /// <param name="sourceEventInstanceID">The event that authored the message.</param>
        /// <returns>The prepared delivery, or null when no recipient or definition is supplied.</returns>
        public MessageDelivery CreateAuthoredMessage(
            MessageDefinition definition,
            Faction recipient,
            ISceneNode subject = null,
            ISceneNode relatedSubject = null,
            Planet location = null,
            string overlayImagePath = null,
            AdvisorNotification notification = null,
            string sourceEventInstanceID = null
        )
        {
            if (recipient == null)
                return null;

            MessageDelivery message = _templateBuilder.Build(
                definition,
                recipient,
                new Dictionary<string, string>
                {
                    { "subject", subject?.GetDisplayName() ?? string.Empty },
                    { "relatedSubject", relatedSubject?.GetDisplayName() ?? string.Empty },
                    { "location", location?.GetDisplayName() ?? string.Empty },
                    { "faction", recipient.GetDisplayName() },
                },
                overlayImagePath: overlayImagePath
            );
            if (message == null)
                return null;

            if (
                subject is Officer officer
                && message.Message.OverlayImagePath
                    == officer.GetImagePath(OfficerArtworkSlot.Message)
            )
                message.Message.OverlayImageFallbackPath = GetMessageImageFallbackPath(officer);
            message.Message.EventLocationInstanceID = location?.InstanceID;
            message.Message.NavigationTargetInstanceID = subject?.InstanceID;
            message.AdvisorNotification = notification;
            message.AdvisorSubjectTypeID = subject?.TypeID;
            message.SourceEventInstanceID = sourceEventInstanceID;
            ApplyAdvisorPreset(message);
            return message;
        }

        /// <summary>
        /// Applies advisor preset.
        /// </summary>
        /// <param name="delivery">The delivery.</param>
        private static void ApplyAdvisorPreset(MessageDelivery delivery)
        {
            AdvisorNotification notification = delivery.AdvisorNotification;
            if (notification?.Preset.HasValue != true)
                return;

            switch (notification.Preset.Value)
            {
                case AdvisorNotificationPreset.SubjectReport:
                    delivery.AdvisorSubjectNotification = AdvisorSubjectNotification.Report;
                    break;
                case AdvisorNotificationPreset.SubjectCaptured:
                    delivery.AdvisorSubjectNotification = AdvisorSubjectNotification.Captured;
                    break;
                case AdvisorNotificationPreset.SubjectReleased:
                    delivery.AdvisorSubjectNotification = AdvisorSubjectNotification.Released;
                    break;
                default:
                    delivery.NotificationType = notification.Preset.Value.ToNotificationType();
                    break;
            }
        }
    }
    #endregion
}
