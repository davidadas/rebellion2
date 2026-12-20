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
    /// Builds mission reports and sabotage messages for the affected factions.
    /// </summary>
    internal sealed class MissionMessages
    {
        private readonly MessageComposer _composer;

        /// <summary>
        /// Uses the message definitions for the current campaign.
        /// </summary>
        /// <param name="composer">Shared definition selection and message formatting.</param>
        internal MissionMessages(MessageComposer composer)
        {
            _composer = composer;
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
                && killedOfficerIDs.Contains(
                    MessageComposer.GetMissionTargetOfficerInstanceID(result.Mission)
                );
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
                    ? _composer.GetMissionDefinition(
                        MessageResultType.MissionReport,
                        alternativeOutcome,
                        missionTypeID,
                        completionReason,
                        faction?.InstanceID
                    )
                    : null;
            definition ??= _composer.GetMissionDefinition(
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
                MessageComposer.GetFaction(game, target?.GetOwnerInstanceID())?.GetDisplayName()
                ?? string.Empty;
            string targetChange = GetMissionTargetChange(
                definition,
                target?.GetOwnerInstanceID(),
                targetOwnerName
            );
            // Keep the voice selection roll in the game's random sequence.
            string officerVoicePath = reporter?.GetVoicePath(voiceLineType, game?.Random);

            MessageDelivery message = MessageComposer.WithEventLocation(
                _composer.CreateMessage(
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
                        : MessageComposer.GetMessageImagePath(reporter),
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
                ? MessageComposer.WithAdvisorNotification(
                    message,
                    AdvisorNotificationType.FieldPersonnel
                )
                : MessageComposer.WithAdvisorSubject(
                    message,
                    AdvisorSubjectNotification.Report,
                    reporter
                );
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

            MessageDelivery message = MessageComposer.WithEventLocation(
                _composer.CreateMessage(
                    _composer.GetMissionDefinition(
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
            return MessageComposer.WithAdvisorNotification(
                message,
                AdvisorNotificationType.AgentReport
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

            return MessageComposer.WithEventLocation(
                _composer.CreateMessage(
                    definition,
                    faction,
                    new Dictionary<string, string>
                    {
                        {
                            "item",
                            string.Join(
                                "\n",
                                resultArray.Select(result =>
                                    MessageComposer.GetDisplayName(result.DestroyedObject)
                                )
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
        /// Adds messages for completed missions.
        /// </summary>
        /// <param name="results">The completed mission results to process.</param>
        /// <param name="killedResults">The officer death results in the current batch.</param>
        /// <param name="sabotageResults">The sabotage results in the current batch.</param>
        /// <param name="planetIntelligenceResults">Additional-planet intelligence results.</param>
        /// <param name="game">The game state used to resolve recipient factions.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        internal void AddMissionMessages(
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
                Faction actorFaction = MessageComposer.GetFaction(
                    game,
                    result.Mission?.OwnerInstanceID
                );
                planetIntelligenceByMission.TryGetValue(
                    result.MissionInstanceID ?? string.Empty,
                    out PlanetsRevealedResult planetIntelligence
                );
                MessageComposer.AddDelivery(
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

                Faction foilingFaction = MessageComposer.GetFaction(
                    game,
                    result.FoilingFactionInstanceID
                );

                MessageComposer.AddDelivery(
                    deliveries,
                    foilingFaction,
                    CreateEnemyMissionFoiled(foilingFaction, result, target)
                );
            }
        }

        /// <summary>
        /// Adds messages for sabotaged game objects.
        /// </summary>
        /// <param name="results">The sabotage results to process.</param>
        /// <param name="game">The game state used to resolve recipient factions.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        internal void AddSabotageMessages(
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
                    string ownerInstanceID = MessageComposer.GetOwnerInstanceID(
                        result.DestroyedObject
                    );
                    if (string.IsNullOrEmpty(ownerInstanceID))
                        ownerInstanceID = target?.OwnerInstanceID;

                    return new
                    {
                        Result = result,
                        Target = target,
                        Faction = MessageComposer.GetFaction(game, ownerInstanceID),
                        Definition = _composer.GetDefinition(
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
                MessageComposer.AddDelivery(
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
                .Select(MessageComposer.GetDisplayName)
                .FirstOrDefault(name => !string.IsNullOrEmpty(name));
        }

        /// <summary>
        /// Gets the preferred reporting officer from a participant collection.
        /// Main characters take priority, followed by the first officer with matching audio.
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
            Officer[] officers = (participants ?? Enumerable.Empty<IMissionParticipant>())
                .OfType<Officer>()
                .Where(officer => IsAvailableReporter(officer, killedOfficerIDs))
                .ToArray();
            return officers.FirstOrDefault(officer => officer.IsMain)
                ?? officers.FirstOrDefault(officer => officer.HasVoicePath(voiceLineType));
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
            string officerID = MessageComposer.GetMissionRelatedOfficerInstanceID(result?.Mission);
            if (string.IsNullOrEmpty(officerID))
                return string.Empty;

            string sceneName = MessageComposer.GetDisplayName(
                game?.GetSceneNodeByInstanceID<Officer>(officerID)
            );
            if (!string.IsNullOrEmpty(sceneName))
                return sceneName;

            return MessageComposer.GetDisplayName(
                (killedResults ?? Enumerable.Empty<OfficerKilledResult>())
                    .Select(killedResult => killedResult.TargetOfficer)
                    .FirstOrDefault(officer => officer?.InstanceID == officerID)
            );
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
            string targetName = MessageComposer.GetDisplayName(target);
            if (!string.IsNullOrEmpty(targetName))
                return targetName;

            return MessageComposer.GetDisplayName(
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

            return killedOfficerIDs.Contains(
                MessageComposer.GetMissionTargetOfficerInstanceID(result.Mission)
            )
                ? "has been eliminated"
                : "has been injured";
        }

        /// <summary>
        /// Gets the overlay image path for the first mission participant with a message image.
        /// </summary>
        /// <param name="result">The completed mission result.</param>
        /// <returns>The participant image path, or null when none is available.</returns>
        private static string GetMissionParticipantOverlayImagePath(MissionCompletedResult result)
        {
            string imagePath = GetFirstParticipantImagePath(result?.Participants);
            if (!string.IsNullOrEmpty(imagePath))
                return imagePath;

            return GetFirstParticipantImagePath(result?.Mission?.GetAllParticipants());
        }

        /// <summary>
        /// Gets the first configured message image path from a participant collection.
        /// </summary>
        /// <param name="participants">The mission participants to inspect.</param>
        /// <returns>The first message image path, or null when none is available.</returns>
        private static string GetFirstParticipantImagePath(
            IEnumerable<IMissionParticipant> participants
        )
        {
            return (participants ?? Enumerable.Empty<IMissionParticipant>())
                .OfType<IGameEntity>()
                .Select(MessageComposer.GetMessageImagePath)
                .FirstOrDefault(path => !string.IsNullOrEmpty(path));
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
    }
}
