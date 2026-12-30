using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class MessageObserverTests
    {
        [Test]
        public void ProcessResults_ConsequenceWithReportContext_DoesNotDeliverSeparateMessage()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new() { InstanceID = "faction" };
            game.GetFactions().Add(faction);
            Fleet fleet = new() { InstanceID = "fleet", OwnerInstanceID = faction.InstanceID };
            MessageObserver observer = CreateObserver(
                game,
                new[]
                {
                    new MessageDefinition
                    {
                        ResultType = MessageResultType.FleetArrived,
                        MessageType = MessageType.Fleet,
                        Subject = "Arrived",
                    },
                }
            );

            Assert.IsEmpty(
                observer.ProcessResults(
                    new[]
                    {
                        new UnitArrivedResult
                        {
                            Unit = fleet,
                            Destination = new Planet { InstanceID = "planet" },
                            ReportContext = new DuelCompletedResult(),
                        },
                    }
                )
            );
            Assert.IsTrue(faction.Messages.Values.All(messages => messages.Count == 0));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessResults_DuelConsequences_DeliversCaptureAndFinalHealthReports(
            bool killed
        )
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new() { InstanceID = "owner" };
            Faction captor = new() { InstanceID = "captor" };
            game.GetFactions().AddRange(new[] { owner, captor });
            Officer officer = EntityFactory.CreateOfficer("officer", owner.InstanceID);
            officer.CaptorInstanceID = captor.InstanceID;
            officer.IsCaptured = true;
            officer.IsKilled = killed;
            MessageObserver observer = CreateObserver(
                game,
                new[]
                {
                    MessageResultType.OfficerCaptured,
                    MessageResultType.EnemyOfficerCaptured,
                    MessageResultType.OfficerInjured,
                    MessageResultType.OfficerKilled,
                }.Select(type => new MessageDefinition
                {
                    ResultType = type,
                    MessageType = MessageType.Mission,
                    Subject = type.ToString(),
                })
            );
            DuelCompletedResult duel = new() { EncounteredParticipant = officer };
            List<GameResult> results = new()
            {
                new OfficerCaptureChangedResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    ReportContext = duel,
                },
                new OfficerInjuryChangedResult
                {
                    Officer = officer,
                    Severity = 1,
                    ReportContext = duel,
                },
                new OfficerInjuryChangedResult
                {
                    Officer = officer,
                    Severity = 1,
                    ReportContext = duel,
                    SourceEventInstanceID = "story",
                },
            };
            if (killed)
                results.Add(
                    new OfficerKilledResult { TargetOfficer = officer, ReportContext = duel }
                );

            observer.ProcessResults(results);

            CollectionAssert.AreEquivalent(
                new[]
                {
                    MessageResultType.OfficerCaptured,
                    killed ? MessageResultType.OfficerKilled : MessageResultType.OfficerInjured,
                },
                owner
                    .Messages.Values.SelectMany(messages => messages)
                    .Select(message => message.ResultType)
            );
            Assert.AreEqual(
                MessageResultType.EnemyOfficerCaptured,
                captor.Messages.Values.SelectMany(messages => messages).Single().ResultType
            );
        }

        [Test]
        public void ProcessResults_LaterTemplateFails_DoesNotDeliverEarlierMessage()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new Faction { InstanceID = "faction" };
            game.GetFactions().Add(faction);
            Planet planet = new Planet { InstanceID = "planet" };
            Fleet fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = faction.InstanceID };
            MessageObserver observer = CreateObserver(
                game,
                new[]
                {
                    new MessageDefinition
                    {
                        ResultType = MessageResultType.FleetArrived,
                        MessageType = MessageType.Fleet,
                        Subject = "Arrived",
                    },
                    new MessageDefinition
                    {
                        ResultType = MessageResultType.ManufacturingIdle,
                        ManufacturingType = ManufacturingType.Ship,
                        MessageType = MessageType.Manufacturing,
                        Subject = "{unknown}",
                    },
                }
            );

            Assert.Throws<InvalidOperationException>(() =>
                observer.ProcessResults(
                    new GameResult[]
                    {
                        new UnitArrivedResult { Unit = fleet, Destination = planet },
                        new ManufacturingQueueEmptiedResult
                        {
                            Faction = faction,
                            ProductionPlanet = planet,
                            ManufacturingType = ManufacturingType.Ship,
                        },
                    }
                )
            );

            Assert.IsTrue(faction.Messages.Values.All(messages => messages.Count == 0));
        }

        [Test]
        public void ProcessResults_MixedAuthoredAndAutomaticResults_DeliversOnlyAutomaticMessage()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new Faction { InstanceID = "faction" };
            game.GetFactions().Add(faction);
            Planet planet = new Planet { InstanceID = "planet", DisplayName = "Destination" };
            Fleet automaticFleet = new Fleet
            {
                InstanceID = "automatic",
                DisplayName = "Automatic",
                OwnerInstanceID = faction.InstanceID,
            };
            Fleet authoredFleet = new Fleet
            {
                InstanceID = "authored",
                DisplayName = "Authored",
                OwnerInstanceID = faction.InstanceID,
            };
            MessageObserver system = CreateObserver(
                game,
                new[]
                {
                    new MessageDefinition
                    {
                        ResultType = MessageResultType.FleetArrived,
                        MessageType = MessageType.Fleet,
                        Subject = "{fleet}",
                        Body = "{system}",
                    },
                }
            );

            List<GameResult> results = system.ProcessResults(
                new GameResult[]
                {
                    null,
                    new UnitArrivedResult
                    {
                        Unit = authoredFleet,
                        Destination = planet,
                        SourceEventInstanceID = "event",
                    },
                    new UnitArrivedResult { Unit = automaticFleet, Destination = planet },
                }
            );

            MessageDeliveredResult delivery = (MessageDeliveredResult)results.Single();
            Assert.AreEqual("Automatic", delivery.Message.Title);
            Assert.AreSame(delivery.Message, faction.Messages[MessageType.Fleet].Single());
        }

        [Test]
        public void ProcessResults_WithFleetArrival_AddsMessageToFaction()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(faction);

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector",
                DisplayName = "Sumitra",
            };
            Planet planet = new Planet { InstanceID = "planet", DisplayName = "Yavin" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet fleet = new Fleet
            {
                InstanceID = "fleet",
                DisplayName = "Fleet 1",
                OwnerInstanceID = faction.InstanceID,
            };
            game.AttachNode(fleet, planet);

            MessageObserver messageSystem = CreateObserver(
                game,
                new[]
                {
                    new MessageDefinition
                    {
                        ResultType = MessageResultType.FleetArrived,
                        MessageType = MessageType.Fleet,
                        Subject = "{fleet} arrived",
                        Body = "{system}",
                    },
                }
            );

            messageSystem.ProcessResults(
                new[]
                {
                    new UnitArrivedResult { Unit = fleet, Destination = planet },
                }
            );

            Message message = faction.Messages[MessageType.Fleet].Single();
            Assert.IsInstanceOf<StatusMessage>(message);
            Assert.AreEqual("Fleet 1 arrived", message.Title);
            Assert.AreEqual("Yavin", message.Body);
            Assert.AreEqual(game.CurrentTick, message.CreatedTick);
        }

        [Test]
        public void ProcessResults_WithoutMatchingDefinition_DoesNotCreateMessageBucket()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction faction = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(faction);

            Fleet fleet = new Fleet
            {
                InstanceID = "fleet",
                DisplayName = "Fleet 1",
                OwnerInstanceID = faction.InstanceID,
            };
            Planet destination = new Planet { InstanceID = "planet" };

            MessageObserver messageSystem = CreateObserver(game, new List<MessageDefinition>());

            messageSystem.ProcessResults(
                new[]
                {
                    new UnitArrivedResult { Unit = fleet, Destination = destination },
                }
            );

            Assert.IsTrue(faction.Messages.Values.All(messages => messages.Count == 0));
        }

        [Test]
        public void ProcessResults_MessagesOlderThanRetention_DoesNotExpireMessages()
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
            MessageObserver messageSystem = CreateObserver(game, new List<MessageDefinition>());

            messageSystem.ProcessResults(new List<GameResult>());

            CollectionAssert.AreEqual(
                new[] { expired, retained },
                faction.Messages[MessageType.Conflict]
            );
        }

        /// <summary>
        /// Creates message observation with its shared factory and delivery operations.
        /// </summary>
        /// <param name="game">The game containing the recipient factions.</param>
        /// <param name="definitions">The definitions used to resolve automatic messages.</param>
        /// <returns>The observer that selects and delivers messages for result batches.</returns>
        private static MessageObserver CreateObserver(
            GameRoot game,
            IEnumerable<MessageDefinition> definitions
        )
        {
            MessageFactory factory = new MessageFactory(definitions);
            return new MessageObserver(game, factory, new MessageCommands(game, factory));
        }
    }
}
