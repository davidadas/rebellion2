using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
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
    /// Looks up message definitions and applies shared presentation and delivery rules.
    /// </summary>
    internal sealed class MessageComposer
    {
        private readonly MessageDefinition[] _definitions;
        internal MessageTemplateBuilder Templates { get; } = new MessageTemplateBuilder();

        /// <summary>
        /// Takes a stable snapshot of the available message definitions.
        /// </summary>
        /// <param name="definitions">The authored message definitions.</param>
        internal MessageComposer(IEnumerable<MessageDefinition> definitions)
        {
            _definitions = definitions?.ToArray() ?? Array.Empty<MessageDefinition>();
        }

        /// <summary>
        /// Adds a non-null message delivery for a non-null faction.
        /// </summary>
        /// <param name="deliveries">The delivery list to append to.</param>
        /// <param name="faction">The faction that should receive the message.</param>
        /// <param name="message">The message to deliver.</param>
        internal static void AddDelivery(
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
        /// <returns>The created message, or null when the definition is missing.</returns>
        internal MessageDelivery CreateMessage(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values,
            Faction imageFaction = null,
            string imageOverride = null,
            string overlayImagePath = null,
            string officerVoicePath = null,
            string subjectTemplate = null,
            string bodyTemplate = null
        )
        {
            return WithAdvisorNotification(
                Templates.Build(
                    definition,
                    faction,
                    values,
                    imageFaction,
                    imageOverride,
                    definition?.ShowSubjectImage == true ? overlayImagePath : null,
                    officerVoicePath,
                    subjectTemplate,
                    bodyTemplate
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
        internal static MessageDelivery WithAdvisorNotification(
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
        internal static MessageDelivery WithAdvisorSubject(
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
        internal static MessageDelivery WithEventLocation(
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
        internal MessageDefinition GetDefinition(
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
        internal MessageDefinition GetMissionDefinition(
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
        /// Gets the officer instance ID associated with a mission report. Recruitment reports
        /// use the recruited officer outcome; officer-targeting missions use their objective.
        /// </summary>
        /// <param name="mission">The mission to inspect.</param>
        /// <returns>The related officer instance ID, or null when none is available.</returns>
        internal static string GetMissionRelatedOfficerInstanceID(Mission mission)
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
        internal static string GetMissionTargetOfficerInstanceID(Mission mission)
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
        /// Gets the display name for a game entity.
        /// </summary>
        /// <param name="entity">The entity whose display name should be returned.</param>
        /// <returns>The entity display name, or an empty string when none is available.</returns>
        internal static string GetDisplayName(IGameEntity entity)
        {
            return entity?.GetDisplayName() ?? string.Empty;
        }

        /// <summary>
        /// Gets the configured message image path for a game entity.
        /// </summary>
        /// <param name="entity">The entity whose message image path should be returned.</param>
        /// <returns>The message image path, or null when none is configured.</returns>
        internal static string GetMessageImagePath(IGameEntity entity)
        {
            return string.IsNullOrEmpty(entity?.MessageImagePath) ? null : entity.MessageImagePath;
        }

        /// <summary>
        /// Gets the owner instance ID for a game entity.
        /// </summary>
        /// <param name="entity">The entity whose owner should be returned.</param>
        /// <returns>The owner instance ID, or null when none is available.</returns>
        internal static string GetOwnerInstanceID(IGameEntity entity)
        {
            return entity is ISceneNode sceneNode ? sceneNode.GetOwnerInstanceID() : null;
        }

        /// <summary>
        /// Finds a faction by owner instance ID.
        /// </summary>
        /// <param name="game">The game state containing factions.</param>
        /// <param name="ownerInstanceID">The owner instance ID to match.</param>
        /// <returns>The matching faction, or null when none is found.</returns>
        internal static Faction GetFaction(GameRoot game, string ownerInstanceID)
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
        internal static Faction GetOwnerFaction(GameRoot game, IGameEntity entity)
        {
            return GetFaction(game, GetOwnerInstanceID(entity));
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
        internal MessageDefinition FindStrategicDefinition(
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
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="selector">The selector.</param>
        /// <param name="value">The value.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(string selector, string value) =>
            string.IsNullOrWhiteSpace(selector)
            || string.Equals(selector, value, StringComparison.Ordinal);
    }
}
