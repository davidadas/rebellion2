using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Reports blockade changes and evacuation losses.
    /// </summary>
    internal sealed class BlockadeMessages
    {
        private readonly MessageComposer _composer;

        /// <summary>
        /// Uses the message definitions for the current campaign.
        /// </summary>
        /// <param name="composer">Shared definition selection and message formatting.</param>
        internal BlockadeMessages(MessageComposer composer)
        {
            _composer = composer;
        }

        /// <summary>
        /// Adds blockade messages.
        /// </summary>
        /// <param name="blockadeResults">The blockade results.</param>
        /// <param name="evacuationResults">The evacuation results.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddBlockadeMessages(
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
                MessageDefinition definition = _composer.GetDefinition(
                    MessageResultType.EvacuationLosses
                );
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
                MessageComposer.AddDelivery(deliveries, result.Faction, message);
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

            MessageDefinition definition = _composer.GetDefinition(resultType);
            MessageDelivery message = BuildBlockadeMessage(
                definition,
                recipient,
                values,
                resultType == MessageResultType.BlockadeInitiated ? otherFaction : null
            );
            SetBlockadeLocation(message, result.Planet, result.BlockadingFleet);
            MessageComposer.AddDelivery(deliveries, recipient, message);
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
}
