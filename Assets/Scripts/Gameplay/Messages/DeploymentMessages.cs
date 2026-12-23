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
    /// Creates delivery, construction and facility loss reports.
    /// </summary>
    internal sealed class DeploymentMessages
    {
        private readonly MessageComposer _composer;

        /// <summary>
        /// Uses the message definitions for the current campaign.
        /// </summary>
        /// <param name="composer">Shared definition selection and message formatting.</param>
        internal DeploymentMessages(MessageComposer composer)
        {
            _composer = composer;
        }

        /// <summary>
        /// Adds deployment messages.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddDeploymentMessages(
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
                MessageComposer.AddDelivery(deliveries, faction, message);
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
                        Definition = _composer.GetDefinition(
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
                MessageComposer.AddDelivery(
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
        internal void AddFacilityLossMessages(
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
                MessageDefinition definition = _composer.GetDefinition(
                    MessageResultType.FacilityLost
                );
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
                MessageComposer.AddDelivery(deliveries, faction, message);
            }
        }

        /// <summary>
        /// Reports squadrons lost during save restoration to their owning faction.
        /// </summary>
        /// <param name="results">The stranded squadrons that could not be recovered.</param>
        /// <param name="game">The restored game used to resolve each recipient.</param>
        /// <param name="deliveries">The delivery list to append messages to.</param>
        internal void AddStrandedStarfighterLossMessages(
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
                MessageComposer.AddDelivery(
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
        internal MessageDelivery CreateFacilityMessage(
            Faction faction,
            Building building,
            Planet destination
        )
        {
            BuildingType buildingType = building?.BuildingType ?? BuildingType.None;
            if (buildingType == BuildingType.None)
                return null;
            MessageDefinition definition = _composer.GetDefinition(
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
            MessageDefinition definition = _composer.GetDefinition(
                resultType,
                gameObjectTypeId: unit.TypeID
            );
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
            MessageDelivery message = _composer.Templates.Build(
                definition,
                faction,
                values,
                imageOverride: imageOverride,
                messageType: messageType
            );
            return MessageComposer.WithAdvisorNotification(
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
}
