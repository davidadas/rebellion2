using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class MessageCommandsTests
    {
        [Test]
        public void TrySendMessage_Subject_FormatsAndLinksTheSelectedEntity()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction recipient = new() { InstanceID = "recipient", DisplayName = "Alliance" };
            game.GetFactions().Add(recipient);
            MessageCommands commands = new(game, new MessageFactory(null));
            Planet subject = new() { InstanceID = "planet", DisplayName = "Alderaan" };
            MessageDefinition template = new()
            {
                MessageType = MessageType.Mission,
                Subject = "{subject} report",
                Body = "For {faction}",
            };

            Assert.IsTrue(commands.TrySendMessage(recipient, template, subject));

            Message sent = recipient.Messages[MessageType.Mission].Single();
            Assert.AreEqual("Alderaan report", sent.Title);
            Assert.AreEqual("For Alliance", sent.Body);
            Assert.AreEqual(subject.InstanceID, sent.NavigationTargetInstanceID);
        }

        [Test]
        public void MarkMessagesRead_RepeatedAndUnknownIds_CountsOnlyMatchingReports()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction recipient = new() { InstanceID = "recipient" };
            game.GetFactions().Add(recipient);
            MessageCommands commands = new(game, new MessageFactory(null));
            Message message = new StatusMessage(MessageType.Advice, "Advice", "Body")
            {
                InstanceID = "known",
            };
            recipient.AddMessage(message);

            Assert.AreEqual(
                1,
                commands.MarkMessagesRead(recipient, new[] { "known", "unknown", "known" })
            );
            Assert.IsTrue(message.Read);
            Assert.AreEqual(1, commands.MarkMessagesRead(recipient, new[] { "known" }));
        }

        [Test]
        public void AcknowledgeMessages_RepeatedSelection_CountsOnlyNewAcknowledgements()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction recipient = new() { InstanceID = "recipient" };
            game.GetFactions().Add(recipient);
            MessageCommands commands = new(game, new MessageFactory(null));
            Message report = new StatusMessage(MessageType.Mission, "Mission", "Body")
            {
                InstanceID = "report",
            };
            recipient.AddMessage(report);

            Assert.AreEqual(1, commands.AcknowledgeMessages(recipient, new[] { "report" }));
            Assert.AreEqual(0, commands.AcknowledgeMessages(recipient, new[] { "report" }));
            Assert.IsFalse(report.Read);
        }

        [Test]
        public void TryConsumeMissionContinuation_SameReportTwice_ConsumesOnlyOnce()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction recipient = new() { InstanceID = "recipient" };
            game.GetFactions().Add(recipient);
            MessageCommands commands = new(game, new MessageFactory(null));
            recipient.AddMessage(
                new StatusMessage(MessageType.Mission, "Mission", "Body")
                {
                    InstanceID = "report",
                    MissionContinuationPending = true,
                }
            );

            Assert.IsTrue(commands.TryConsumeMissionContinuation(recipient, "report"));
            Assert.IsFalse(commands.TryConsumeMissionContinuation(recipient, "report"));
        }

        [Test]
        public void TryToggleMessageNotifications_InvalidCategory_PreservesPreferences()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction recipient = new() { InstanceID = "recipient" };
            game.GetFactions().Add(recipient);
            MessageCommands commands = new(game, new MessageFactory(null));
            Assert.IsFalse(commands.TryToggleMessageNotifications(recipient, (MessageType)999));
            Assert.IsTrue(recipient.AdvisorMessageNotificationsEnabled);
            Assert.IsEmpty(recipient.AdvisorMessageNotifications);
        }

        [Test]
        public void RemoveMessages_ForeignRecipientWithSameId_PreservesBothInboxes()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction live = new() { InstanceID = "recipient" };
            Faction foreign = new() { InstanceID = live.InstanceID };
            game.GetFactions().Add(live);
            MessageCommands commands = new(game, new MessageFactory(null));
            foreach (Faction recipient in new[] { live, foreign })
                recipient.AddMessage(
                    new StatusMessage(MessageType.Fleet, "Fleet", "Body") { InstanceID = "same" }
                );

            Assert.AreEqual(0, commands.RemoveMessages(foreign, new[] { "same" }));
            Assert.AreEqual(1, live.Messages[MessageType.Fleet].Count);
            Assert.AreEqual(1, foreign.Messages[MessageType.Fleet].Count);
        }

        [Test]
        public void TrySendMessage_RegisteredRecipient_PublishesOneFormattedMessage()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction recipient = new() { InstanceID = "recipient" };
            game.GetFactions().Add(recipient);
            MessageCommands commands = new(game, new MessageFactory(null));
            List<GameResult> results = new();
            commands.ResultsProduced += results.AddRange;
            MessageDefinition definition = new()
            {
                MessageType = MessageType.Mission,
                Subject = "Authored",
            };

            Assert.IsFalse(commands.TrySendMessage(recipient, null));
            Assert.IsTrue(commands.TrySendMessage(recipient, definition));

            MessageDeliveredResult delivered = results.OfType<MessageDeliveredResult>().Single();
            Assert.AreSame(recipient, delivered.Recipient);
            Assert.AreSame(recipient.Messages[MessageType.Mission].Single(), delivered.Message);
        }

        [Test]
        public void Deliver_DeterministicRuntimeIdentities_AssignsBeforePresentationReadsMessage()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.UseDeterministicRuntimeIdentifiers = true;
            Faction faction = new Faction { InstanceID = "owner" };
            Message message = new StatusMessage(MessageType.Advice, "Advice", "Body");
            MessageCommands commands = new MessageCommands(game, new MessageFactory(null));

            commands.Deliver(
                new[]
                {
                    new MessageDelivery { Recipient = faction, Message = message },
                }
            );

            Assert.AreEqual(1, game.IDCounter);
            Assert.IsTrue(Guid.TryParseExact(message.InstanceID, "N", out _));
            Assert.AreEqual(1, game.IDCounter);
        }

        [Test]
        public void Deliver_ReportWithExistingIdentity_DoesNotReplaceIdentity()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.UseDeterministicRuntimeIdentifiers = true;
            Faction faction = new Faction { InstanceID = "owner" };
            CombatReport report = new CombatReport { InstanceID = "saved-report" };
            MessageFactory factory = new MessageFactory(null);
            MessageCommands commands = new MessageCommands(game, factory);

            commands.Deliver(CreateDeliveries(factory, (faction, "Battle", "Result", report)));

            Assert.AreEqual("saved-report", report.InstanceID);
            Assert.Zero(game.IDCounter);
        }

        [Test]
        public void Deliver_NewReport_AssignsReportIdentity()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.UseDeterministicRuntimeIdentifiers = true;
            Faction faction = new Faction { InstanceID = "owner" };
            CombatReport report = new CombatReport();
            MessageFactory factory = new MessageFactory(null);
            MessageCommands commands = new MessageCommands(game, factory);

            commands.Deliver(CreateDeliveries(factory, (faction, "Battle", "Result", report)));

            Assert.AreEqual(1, game.IDCounter);
            Assert.IsTrue(Guid.TryParseExact(report.InstanceID, "N", out _));
        }

        [Test]
        public void Deliver_NullBatch_ThrowsArgumentNullException()
        {
            MessageCommands commands = new(
                TestGame.Create(TestConfig.Create()),
                new MessageFactory(null)
            );

            Assert.Throws<ArgumentNullException>(() => commands.Deliver(null));
        }

        [Test]
        public void Deliver_LaterTemplateFails_DoesNotDeliverEarlierMessage()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new() { InstanceID = "faction" };
            game.GetFactions().Add(faction);
            MessageFactory factory = new(null);
            MessageCommands commands = new(game, factory);

            Assert.Throws<InvalidOperationException>(() =>
                commands.Deliver(
                    CreateDeliveries(
                        factory,
                        (faction, "Valid", null, null),
                        (faction, "{unknown}", null, null)
                    )
                )
            );

            Assert.IsTrue(faction.Messages.Values.All(messages => messages.Count == 0));
        }

        [Test]
        public void Deliver_LaterTemplateFails_PreservesSuppliedReport()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new() { InstanceID = "faction" };
            game.GetFactions().Add(faction);
            CombatReport report = new() { Title = "Before", Body = "Original" };
            MessageFactory factory = new(null);
            MessageCommands commands = new(game, factory);

            Assert.Throws<InvalidOperationException>(() =>
                commands.Deliver(
                    CreateDeliveries(
                        factory,
                        (faction, "After", "Replacement", report),
                        (faction, "{unknown}", null, null)
                    )
                )
            );

            Assert.AreEqual("Before", report.Title);
            Assert.AreEqual("Original", report.Body);
        }

        [Test]
        public void Deliver_FirstAttachmentFails_PreservesLaterReport()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction firstRecipient = new() { InstanceID = "first" };
            firstRecipient.Messages[MessageType.Conflict] = null;
            Faction secondRecipient = new() { InstanceID = "second" };
            CombatReport report = new()
            {
                Title = "Before",
                Body = "Original",
                CreatedTick = 17,
            };
            MessageFactory factory = new(null);
            MessageCommands commands = new(game, factory);

            Assert.Throws<NullReferenceException>(() =>
                commands.Deliver(
                    CreateDeliveries(
                        factory,
                        (firstRecipient, "First", null, null),
                        (secondRecipient, "After", "Replacement", report)
                    )
                )
            );

            Assert.AreEqual("Before", report.Title);
            Assert.AreEqual("Original", report.Body);
            Assert.AreEqual(17, report.CreatedTick);
        }

        [Test]
        public void DeliverAuthored_AuthoredMessage_PreservesSourceAndCurrentTick()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.CurrentTick = 42;
            Faction faction = new() { InstanceID = "faction" };
            game.GetFactions().Add(faction);
            MessageCommands commands = new(game, new MessageFactory(null));

            MessageDeliveredResult delivery = (MessageDeliveredResult)
                commands
                    .DeliverAuthored(
                        new MessageDefinition
                        {
                            MessageType = MessageType.Mission,
                            Subject = "Authored",
                        },
                        faction,
                        sourceEventInstanceID: "event"
                    )
                    .Single();

            Assert.AreEqual("event", delivery.SourceEventInstanceID);
            Assert.AreEqual(42, delivery.Tick);
            Assert.AreEqual(42, delivery.Message.CreatedTick);
        }

        [Test]
        public void Deliver_WithCombatReport_DeliversReportAsMessage()
        {
            GameRoot game = TestGame.Create(new GameConfig());
            game.CurrentTick = 42;
            Faction faction = new() { InstanceID = "alliance" };
            game.GetFactions().Add(faction);
            CombatReport report = new()
            {
                CombatType = CombatReportType.SpaceBattle,
                PlanetName = "Yavin",
            };
            MessageFactory factory = new(null);
            MessageCommands commands = new(game, factory);

            List<GameResult> results = commands.Deliver(
                CreateDeliveries(factory, (faction, "Battle at Yavin", "Victory", report))
            );

            Message deliveredMessage = faction.Messages[MessageType.Conflict].Single();
            Assert.AreSame(report, deliveredMessage);
            Assert.AreSame(report, ((MessageDeliveredResult)results.Single()).Message);
            Assert.AreEqual("Battle at Yavin", report.Title);
            Assert.AreEqual("Victory", report.Body);
            Assert.AreEqual(42, report.CreatedTick);
        }

        [Test]
        public void ProcessTick_MessagesOlderThanRetention_RemovesExpiredMessages()
        {
            GameConfig config = TestConfig.Create();
            config.Messages.RetentionTicks = 300;
            GameRoot game = TestGame.Create(config);
            game.CurrentTick = 401;
            Faction faction = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(faction);
            Message expired = new StatusMessage(MessageType.Conflict, "Expired", "Expired")
            {
                CreatedTick = 100,
            };
            Message retained = new StatusMessage(MessageType.Conflict, "Retained", "Retained")
            {
                CreatedTick = 101,
            };
            faction.AddMessage(expired);
            faction.AddMessage(retained);
            MessageCommands messageSystem = new MessageCommands(
                game,
                new MessageFactory(new List<MessageDefinition>())
            );

            new MessageTickProcessor().ProcessTick(game);

            CollectionAssert.AreEqual(new[] { retained }, faction.Messages[MessageType.Conflict]);
        }

        /// <summary>
        /// Prepares authored deliveries lazily so commands must finish enumeration before attachment.
        /// </summary>
        /// <param name="factory">The production template factory.</param>
        /// <param name="items">The recipients, text, and optional reports to prepare.</param>
        /// <returns>The prepared deliveries in input order.</returns>
        private static IEnumerable<MessageDelivery> CreateDeliveries(
            MessageFactory factory,
            params (Faction Recipient, string Subject, string Body, Message Report)[] items
        )
        {
            foreach (var item in items)
            {
                MessageDelivery delivery = factory.CreateAuthoredMessage(
                    new MessageDefinition
                    {
                        MessageType = MessageType.Conflict,
                        Subject = item.Subject,
                        Body = item.Body,
                    },
                    item.Recipient
                );
                delivery.ExistingMessage = item.Report;
                yield return delivery;
            }
        }
    }
}
