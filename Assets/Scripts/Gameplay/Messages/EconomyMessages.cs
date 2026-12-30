using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Reports production, smuggling, maintenance, repairs and research.
    /// </summary>
    internal sealed class EconomyMessages
    {
        private readonly MessageComposer _composer;

        /// <summary>
        /// Uses the message definitions for the current campaign.
        /// </summary>
        /// <param name="composer">Shared definition selection and message formatting.</param>
        internal EconomyMessages(MessageComposer composer)
        {
            _composer = composer;
        }

        /// <summary>
        /// Adds smuggling messages.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddSmugglingMessages(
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
        internal void AddManufacturingMessages(
            IEnumerable<ManufacturingIdleResult> results,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (ManufacturingIdleResult result in results)
            {
                if (result.ManufacturingType == ManufacturingType.None)
                    continue;

                MessageDelivery message = BuildEconomyMessage(
                    _composer.GetDefinition(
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
                MessageComposer.WithAdvisorNotification(
                    message,
                    AdvisorNotificationType.Manufacturing
                );
                MessageComposer.AddDelivery(deliveries, result.Faction, message);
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
                _composer.GetDefinition(resultType),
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
            MessageComposer.AddDelivery(deliveries, recipient, message);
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
            MessageDelivery message = _composer.Templates.Build(definition, faction, values);
            return MessageComposer.WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Adds maintenance messages.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddMaintenanceMessages(
            IEnumerable<GameObjectAutoscrappedResult> results,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            MessageDefinition definition = _composer.GetDefinition(
                MessageResultType.MaintenanceAutoscrap
            );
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
                MessageDelivery message = _composer.Templates.Build(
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
                MessageComposer.WithAdvisorNotification(
                    message,
                    AdvisorNotificationPolicy.GetDefault(definition.ResultType)
                );
                MessageComposer.AddDelivery(deliveries, first.Faction, message);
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

        /// <summary>
        /// Adds repair messages.
        /// </summary>
        /// <param name="shipResults">The ship results.</param>
        /// <param name="fighterResults">The fighter results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddRepairMessages(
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
            MessageDefinition definition = _composer.GetDefinition(resultType);
            ISceneNode attachment = unit.GetParent();
            MessageDelivery message = _composer.Templates.Build(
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
            MessageComposer.WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
            MessageComposer.AddDelivery(deliveries, faction, message);
        }

        /// <summary>
        /// Adds research messages.
        /// </summary>
        /// <param name="completedResults">The completed results.</param>
        /// <param name="exhaustedResults">The exhausted results.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddResearchMessages(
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
                    _composer.GetDefinition(
                        MessageResultType.ResearchComplete,
                        discipline: result.Discipline
                    ),
                    result.Faction,
                    new Dictionary<string, string>
                    {
                        { "item", GetResearchDisplayName(result.Technology.GetReference()) },
                    }
                );
                MessageComposer.AddDelivery(deliveries, result.Faction, message);
            }

            foreach (ResearchExhaustedResult result in exhaustedResults)
            {
                if (result == null)
                    continue;

                MessageDelivery message = BuildResearchMessage(
                    _composer.GetDefinition(
                        MessageResultType.ResearchExhausted,
                        discipline: result.Discipline
                    ),
                    result.Faction,
                    new Dictionary<string, string>()
                );
                MessageComposer.AddDelivery(deliveries, result.Faction, message);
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
            MessageDelivery message = _composer.Templates.Build(definition, faction, values);
            return MessageComposer.WithAdvisorNotification(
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
}
