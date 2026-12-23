using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Reports uprisings, ownership changes and strategic objectives.
    /// </summary>
    internal sealed class PlanetMessages
    {
        private readonly MessageComposer _composer;

        /// <summary>
        /// Uses the message definitions for the current campaign.
        /// </summary>
        /// <param name="composer">Shared definition selection and message formatting.</param>
        internal PlanetMessages(MessageComposer composer)
        {
            _composer = composer;
        }

        /// <summary>
        /// Adds uprising messages.
        /// </summary>
        /// <param name="nearResults">The near results.</param>
        /// <param name="startedResults">The started results.</param>
        /// <param name="endedResults">The ended results.</param>
        /// <param name="incidentResults">The incidents that supplied informant intelligence.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddUprisingMessages(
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
        internal void AddOwnershipMessages(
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
            MessageDefinition definition = _composer.GetDefinition(resultType);
            MessageDelivery message = _composer.Templates.Build(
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
        ) => MessageComposer.AddDelivery(deliveries, faction, message);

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

        /// <summary>
        /// Adds objective messages.
        /// </summary>
        /// <param name="ownershipResults">The ownership results.</param>
        /// <param name="headquartersResults">The headquarters results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddObjectiveMessages(
            IEnumerable<PlanetOwnershipChangedResult> ownershipResults,
            IEnumerable<HeadquartersDestroyedResult> headquartersResults,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (PlanetOwnershipChangedResult result in ownershipResults)
            {
                MessageDefinition definition = _composer.FindStrategicDefinition(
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
                    MessageComposer.AddDelivery(deliveries, recipient, message);
                }
            }

            foreach (HeadquartersDestroyedResult result in headquartersResults)
            {
                MessageDefinition definition = _composer.FindStrategicDefinition(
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
                    MessageComposer.AddDelivery(deliveries, recipient, message);
                }
            }
        }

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
            MessageDelivery message = _composer.Templates.Build(
                definition,
                recipient,
                values,
                imageFaction
            );
            return MessageComposer.WithAdvisorNotification(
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
    }
}
