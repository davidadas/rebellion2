using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Builds faction message deliveries from game results and configured message definitions.
    /// </summary>
    public class MessageFactory
    {
        private readonly MessageComposer _composer;
        private readonly DeploymentMessages _deployments;
        private readonly ArrivalMessages _arrivals;
        private readonly BlockadeMessages _blockades;
        private readonly CombatMessages _combat;
        private readonly EconomyMessages _economy;
        private readonly PlanetMessages _planets;
        private readonly OfficerMessages _officers;
        private readonly MissionMessages _missions;

        /// <summary>
        /// Creates a message factory backed by the supplied message definitions.
        /// </summary>
        /// <param name="definitions">Shared, read-only definitions used to select templates and images.</param>
        public MessageFactory(IEnumerable<MessageDefinition> definitions)
        {
            _composer = new MessageComposer(definitions);
            _deployments = new DeploymentMessages(_composer);
            _arrivals = new ArrivalMessages(_composer, _deployments);
            _blockades = new BlockadeMessages(_composer);
            _combat = new CombatMessages(_composer);
            _economy = new EconomyMessages(_composer);
            _planets = new PlanetMessages(_composer);
            _officers = new OfficerMessages(_composer);
            _missions = new MissionMessages(_composer);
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

            _arrivals.AddArrivalMessages(
                batch.OfType<UnitArrivedResult>(),
                batch.OfType<GameObjectDeployedResult>(),
                game,
                deliveries
            );
            _arrivals.AddFleetWaypointCompletionMessages(
                batch.OfType<FleetWaypointsCompletedResult>(),
                game,
                deliveries
            );
            _deployments.AddFacilityLossMessages(
                batch.OfType<GameObjectDestroyedOnArrivalResult>(),
                game,
                deliveries
            );
            _deployments.AddStrandedStarfighterLossMessages(
                batch.OfType<StrandedStarfighterLostResult>(),
                game,
                deliveries
            );
            _economy.AddSmugglingMessages(batch.OfType<SmugglingChangedResult>(), deliveries);
            _missions.AddMissionMessages(
                missionResults,
                killedResults,
                sabotageResults,
                planetIntelligenceResults,
                game,
                deliveries
            );
            _officers.AddRecruitmentMessages(
                batch.OfType<RecruitmentExhaustedResult>(),
                deliveries
            );
            _officers.AddOfficerMessages(
                batch.OfType<OfficerRecruitedResult>(),
                batch.OfType<OfficerCaptureStateResult>(),
                batch.OfType<OfficerInjuredResult>(),
                killedResults,
                missionResults,
                game,
                deliveries
            );
            _officers.AddTraitorDiscoveryMessages(
                batch.OfType<TraitorDiscoveredResult>(),
                game,
                deliveries
            );
            _officers.AddForceMessages(
                batch.OfType<ForceProgressionResult>(),
                forceDiscoveryResults,
                game,
                deliveries
            );
            _missions.AddSabotageMessages(sabotageResults, game, deliveries);
            _economy.AddResearchMessages(
                batch.OfType<ResearchOrderedResult>(),
                batch.OfType<ResearchExhaustedResult>(),
                deliveries
            );
            _planets.AddUprisingMessages(
                batch.OfType<PlanetNearUprisingResult>(),
                batch.OfType<PlanetUprisingStartedResult>(),
                batch.OfType<PlanetUprisingEndedResult>(),
                batch.OfType<PlanetUprisingIncidentResult>(),
                game,
                deliveries
            );
            _planets.AddOwnershipMessages(
                batch.OfType<PlanetOwnershipChangedResult>(),
                batch.OfType<PlanetUprisingEndedResult>(),
                game,
                deliveries
            );
            _planets.AddObjectiveMessages(
                batch.OfType<PlanetOwnershipChangedResult>(),
                batch.OfType<HeadquartersDestroyedResult>(),
                game,
                deliveries
            );
            _blockades.AddBlockadeMessages(
                batch.OfType<BlockadeChangedResult>(),
                batch.OfType<EvacuationLossesResult>(),
                game,
                deliveries
            );
            _economy.AddMaintenanceMessages(
                batch.OfType<GameObjectAutoscrappedResult>(),
                game,
                deliveries
            );
            _economy.AddRepairMessages(
                batch.OfType<CapitalShipRepairedResult>(),
                batch.OfType<FighterDamageResult>(),
                game,
                deliveries
            );
            _combat.AddCombatMessages(
                batch.OfType<SpaceCombatResult>(),
                batch.OfType<BombardmentResult>(),
                batch.OfType<PlanetaryAssaultResult>(),
                game,
                deliveries
            );
            _deployments.AddDeploymentMessages(
                batch.OfType<GameObjectDeployedResult>(),
                game,
                deliveries
            );
            _economy.AddManufacturingMessages(batch.OfType<ManufacturingIdleResult>(), deliveries);

            return deliveries;
        }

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
        internal MessageDelivery CreateAuthoredMessage(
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

            MessageDelivery message = _composer.Templates.Build(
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
        ) => _deployments.CreateFacilityMessage(faction, building, destination);
    }
}
