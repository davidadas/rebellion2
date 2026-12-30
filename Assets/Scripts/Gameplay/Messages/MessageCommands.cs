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
    /// Sends campaign messages and manages faction inboxes.
    /// </summary>
    public class MessageCommands : IImmediateResultSource
    {
        private readonly GameRoot _game;
        private readonly MessageFactory _messageFactory;

        /// <summary>
        /// Raised once for each completed immediate operation that produced results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Creates message delivery operations for the supplied game and shared message factory.
        /// </summary>
        /// <param name="game">The game state used to resolve message context.</param>
        /// <param name="messageFactory">The factory that resolves authored message templates.</param>
        public MessageCommands(GameRoot game, MessageFactory messageFactory)
        {
            _game = game;
            _messageFactory = messageFactory;
        }

        /// <summary>
        /// Formats and delivers an authored message to a registered faction.
        /// </summary>
        /// <param name="recipient">The faction that receives the message.</param>
        /// <param name="definition">The message template.</param>
        /// <param name="subject">Optional primary subject.</param>
        /// <param name="relatedSubject">Optional secondary subject.</param>
        /// <param name="location">Optional event location.</param>
        /// <param name="overlayImagePath">Optional display image.</param>
        /// <param name="notification">Optional advisor notification.</param>
        /// <returns>True if the message was delivered.</returns>
        public bool TrySendMessage(
            Faction recipient,
            MessageDefinition definition,
            ISceneNode subject = null,
            ISceneNode relatedSubject = null,
            Planet location = null,
            string overlayImagePath = null,
            AdvisorNotification notification = null
        )
        {
            if (definition == null || !IsRegistered(recipient))
                return false;
            List<GameResult> results = DeliverAuthored(
                definition,
                recipient,
                subject,
                relatedSubject,
                location,
                overlayImagePath,
                notification
            );
            if (results.Count == 0)
                return false;
            ResultsProduced?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Marks selected reports as read in the recipient's inbox.
        /// </summary>
        /// <param name="recipient">The faction that owns the inbox.</param>
        /// <param name="messageIds">The selected message identifiers.</param>
        /// <returns>The number of matching messages, including those already read.</returns>
        public int MarkMessagesRead(Faction recipient, IReadOnlyList<string> messageIds)
        {
            List<Message> messages = FindMessages(recipient, messageIds);
            foreach (Message message in messages)
                message.Read = true;
            return messages.Count;
        }

        /// <summary>
        /// Marks every message in a registered faction's inbox as read.
        /// </summary>
        /// <param name="recipient">The faction that owns the inbox.</param>
        /// <returns>True when the inbox belongs to this campaign, even if it was empty.</returns>
        public bool TryMarkAllMessagesRead(Faction recipient)
        {
            if (!IsRegistered(recipient))
                return false;

            recipient.MarkAllMessagesRead();
            return true;
        }

        /// <summary>
        /// Removes selected messages that belong to this faction.
        /// </summary>
        /// <param name="recipient">The faction that owns the inbox.</param>
        /// <param name="messageIds">The selected message identifiers.</param>
        /// <returns>The number of matching messages removed.</returns>
        public int RemoveMessages(Faction recipient, IReadOnlyList<string> messageIds)
        {
            List<Message> messages = FindMessages(recipient, messageIds);
            foreach (Message message in messages)
                recipient.RemoveMessage(message);
            return messages.Count;
        }

        /// <summary>
        /// Acknowledges selected notifications while preserving each message's read state.
        /// </summary>
        /// <param name="recipient">The faction that owns the inbox.</param>
        /// <param name="messageIds">The selected message identifiers.</param>
        /// <returns>The number of newly acknowledged notifications.</returns>
        public int AcknowledgeMessages(Faction recipient, IReadOnlyList<string> messageIds)
        {
            int changed = 0;
            foreach (Message message in FindMessages(recipient, messageIds))
            {
                if (message.NotificationAcknowledged)
                    continue;
                message.NotificationAcknowledged = true;
                changed++;
            }
            return changed;
        }

        /// <summary>
        /// Toggles one advisor message category or the global preference.
        /// </summary>
        /// <param name="recipient">The faction whose preferences should change.</param>
        /// <param name="messageType">The selected category, or null to toggle all and clear category overrides.</param>
        /// <returns>True when the faction and category were valid.</returns>
        public bool TryToggleMessageNotifications(
            Faction recipient,
            MessageType? messageType = null
        )
        {
            if (!IsRegistered(recipient))
                return false;
            if (!messageType.HasValue)
                recipient.ToggleAllAdvisorMessageNotifications();
            else if (Enum.IsDefined(typeof(MessageType), messageType.Value))
                recipient.ToggleAdvisorMessageNotification(messageType.Value);
            else
                return false;
            return true;
        }

        /// <summary>
        /// Consumes the pending mission choice attached to one report.
        /// </summary>
        /// <param name="recipient">The faction that owns the report.</param>
        /// <param name="messageId">The report's message identifier.</param>
        /// <returns>True if this call consumed a pending choice.</returns>
        public bool TryConsumeMissionContinuation(Faction recipient, string messageId)
        {
            Message message = FindMessages(recipient, new[] { messageId }).FirstOrDefault();
            if (message?.MissionContinuationPending != true)
                return false;
            message.MissionContinuationPending = false;
            return true;
        }

        /// <summary>
        /// Resolves and delivers authored text through the same durable path as automatic messages.
        /// </summary>
        /// <param name="definition">The authored text and resolved background and voice assets.</param>
        /// <param name="recipient">The faction receiving the message.</param>
        /// <param name="subject">The subject used for text and navigation.</param>
        /// <param name="relatedSubject">The related subject used for text.</param>
        /// <param name="location">The selected event location.</param>
        /// <param name="overlayImagePath">The resolved subject overlay.</param>
        /// <param name="notification">The authored advisor presentation.</param>
        /// <param name="sourceEventInstanceID">The event that authored the message.</param>
        /// <returns>The factual delivery results.</returns>
        internal List<GameResult> DeliverAuthored(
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
            return Deliver(
                new[]
                {
                    _messageFactory.CreateAuthoredMessage(
                        definition,
                        recipient,
                        subject,
                        relatedSubject,
                        location,
                        overlayImagePath,
                        notification,
                        sourceEventInstanceID
                    ),
                }
            );
        }

        /// <summary>
        /// Prepares the complete input batch before attaching messages in order and reporting delivery.
        /// </summary>
        /// <param name="deliveries">The prepared messages, which may resolve lazily during enumeration.</param>
        /// <returns>The factual delivery results.</returns>
        internal List<GameResult> Deliver(IEnumerable<MessageDelivery> deliveries)
        {
            List<MessageDelivery> batch = deliveries.ToList();
            List<GameResult> deliveredResults = new List<GameResult>();
            foreach (MessageDelivery delivery in batch)
            {
                if (delivery?.Recipient == null)
                    continue;

                Message message = _messageFactory.CreateMessage(delivery);
                _game.EnsureRuntimeIdentifier(message);
                message.CreatedTick = _game.CurrentTick;
                delivery.Recipient.AddMessage(message);
                MessageDeliveredResult delivered = new MessageDeliveredResult
                {
                    Recipient = delivery.Recipient,
                    Message = message,
                    NotificationType = delivery.NotificationType,
                    AdvisorSubjectNotification = delivery.AdvisorSubjectNotification,
                    AdvisorSubjectTypeID = delivery.AdvisorSubjectTypeID,
                    AdvisorNotification = delivery.AdvisorNotification,
                    SourceEventInstanceID = delivery.SourceEventInstanceID,
                    Tick = _game.CurrentTick,
                };
                deliveredResults.Add(delivered);
            }
            return deliveredResults;
        }

        /// <summary>
        /// Checks that the supplied recipient is a live member of this campaign.
        /// </summary>
        /// <param name="recipient">The faction to check.</param>
        /// <returns>True when the faction belongs to this game.</returns>
        private bool IsRegistered(Faction recipient) =>
            recipient != null && _game.GetFactions().Contains(recipient);

        /// <summary>
        /// Resolves selected reports only in the registered recipient's inbox.
        /// </summary>
        /// <param name="recipient">The faction that owns the inbox.</param>
        /// <param name="messageIds">The selected message identifiers.</param>
        /// <returns>The matching reports in inbox order, ignoring missing and duplicate identifiers.</returns>
        private List<Message> FindMessages(Faction recipient, IReadOnlyList<string> messageIds)
        {
            if (
                !IsRegistered(recipient)
                || recipient.Messages == null
                || messageIds == null
                || messageIds.Count == 0
            )
                return new List<Message>();

            HashSet<string> selected = new HashSet<string>(
                messageIds.Where(id => !string.IsNullOrEmpty(id)),
                StringComparer.Ordinal
            );
            return recipient
                .Messages.Values.Where(bucket => bucket != null)
                .SelectMany(bucket => bucket)
                .Where(message => message != null && selected.Contains(message.InstanceID))
                .ToList();
        }
    }
}
