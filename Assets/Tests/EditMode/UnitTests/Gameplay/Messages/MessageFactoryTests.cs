using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class MessageFactoryTests
    {
        private static readonly Dictionary<Message, MessageDelivery> _deliveriesByMessage =
            new Dictionary<Message, MessageDelivery>();
        private static readonly Dictionary<MessageDelivery, Message> _messagesByDelivery =
            new Dictionary<MessageDelivery, Message>();

        [Test]
        public void CreateMessage_ResolvedPresentation_CopiesMessageFields()
        {
            Message content = new StatusMessage(MessageType.Conflict, "Captured", "Resolved report")
            {
                ResultType = MessageResultType.OfficerCaptured,
                BackgroundImageKey = "mission_report",
                DisplayImagePath = "background",
                OverlayImagePath = "officer",
                BackgroundAudioPath = "audio",
                OfficerVoicePath = "voice",
                EventLocationInstanceID = "planet",
                NavigationTargetInstanceID = "target",
                NavigationSecondaryTargetInstanceID = "secondary",
                MissionInstanceID = "mission",
                MissionContinuationPending = true,
            };
            MessageDelivery delivery = new()
            {
                Message = content,
                ExistingMessage = new CombatReport(),
            };

            Message message = new MessageFactory(null).CreateMessage(delivery);

            Assert.AreSame(delivery.ExistingMessage, message);
            Assert.AreEqual(content.Type, message.Type);
            Assert.AreEqual(content.ResultType, message.ResultType);
            Assert.AreEqual(content.Title, message.Title);
            Assert.AreEqual(content.Title, message.DisplayName);
            Assert.AreEqual(content.Body, message.Body);
            Assert.AreEqual(content.BackgroundImageKey, message.BackgroundImageKey);
            Assert.AreEqual(content.DisplayImagePath, message.DisplayImagePath);
            Assert.AreEqual(content.OverlayImagePath, message.OverlayImagePath);
            Assert.AreEqual(content.BackgroundAudioPath, message.BackgroundAudioPath);
            Assert.AreEqual(content.OfficerVoicePath, message.OfficerVoicePath);
            Assert.AreEqual(content.EventLocationInstanceID, message.EventLocationInstanceID);
            Assert.AreEqual(content.NavigationTargetInstanceID, message.NavigationTargetInstanceID);
            Assert.AreEqual(
                content.NavigationSecondaryTargetInstanceID,
                message.NavigationSecondaryTargetInstanceID
            );
            Assert.AreEqual(content.MissionInstanceID, message.MissionInstanceID);
            Assert.IsTrue(message.MissionContinuationPending);
        }

        [Test]
        public void CreateMessage_NoSuppliedReport_ReturnsPreparedMessage()
        {
            Message content = new StatusMessage(MessageType.Mission, "Prepared", "Report");

            Message message = new MessageFactory(null).CreateMessage(
                new MessageDelivery { Message = content }
            );

            Assert.AreSame(content, message);
        }

        [Test]
        public void CreateMessage_RecipientProvided_DoesNotAttachMessage()
        {
            Faction recipient = new() { InstanceID = "recipient" };
            MessageDelivery delivery = new()
            {
                Recipient = recipient,
                Message = new StatusMessage(MessageType.Mission, "Report", "Report"),
            };

            new MessageFactory(null).CreateMessage(delivery);

            Assert.IsTrue(recipient.Messages.Values.All(messages => messages.Count == 0));
        }

        [Test]
        public void CreateMessage_SuppliedReport_PreservesCombatData()
        {
            CombatReportUnit unit = new() { InstanceID = "ship", Destroyed = true };
            CombatReport report = new()
            {
                InstanceID = "report",
                CombatType = CombatReportType.SpaceBattle,
                PlanetName = "Yavin",
                AttackingUnits = new List<CombatReportUnit> { unit },
            };

            Message message = new MessageFactory(null).CreateMessage(
                new MessageDelivery
                {
                    ExistingMessage = report,
                    Message = new StatusMessage(MessageType.Conflict, "Resolved", "Resolved"),
                }
            );

            Assert.AreSame(report, message);
            Assert.AreEqual("report", report.InstanceID);
            Assert.AreEqual(CombatReportType.SpaceBattle, report.CombatType);
            Assert.AreEqual("Yavin", report.PlanetName);
            CollectionAssert.AreEqual(new[] { unit }, report.AttackingUnits);
        }

        [Test]
        public void CreateMessage_ExistingTimestamp_LeavesDeliveryTickUnchanged()
        {
            CombatReport report = new() { CreatedTick = 17 };

            new MessageFactory(null).CreateMessage(
                new MessageDelivery { ExistingMessage = report, Message = new StatusMessage() }
            );

            Assert.AreEqual(17, report.CreatedTick);
        }

        [Test]
        public void CreateMessage_EmptyPresentation_ClearsSuppliedReportFields()
        {
            CombatReport report = new()
            {
                Title = "Old title",
                Body = "Old body",
                DisplayName = "Old display name",
                BackgroundImageKey = "old-key",
                DisplayImagePath = "old-image",
                OverlayImagePath = "old-overlay",
                BackgroundAudioPath = "old-audio",
                OfficerVoicePath = "old-voice",
                EventLocationInstanceID = "old-location",
                NavigationTargetInstanceID = "old-target",
                NavigationSecondaryTargetInstanceID = "old-secondary",
                MissionInstanceID = "old-mission",
                MissionContinuationPending = true,
            };

            new MessageFactory(null).CreateMessage(
                new MessageDelivery { ExistingMessage = report, Message = new StatusMessage() }
            );

            Assert.IsNull(report.Title);
            Assert.IsNull(report.Body);
            Assert.IsNull(report.DisplayName);
            Assert.IsNull(report.BackgroundImageKey);
            Assert.IsNull(report.DisplayImagePath);
            Assert.IsNull(report.OverlayImagePath);
            Assert.IsNull(report.BackgroundAudioPath);
            Assert.IsNull(report.OfficerVoicePath);
            Assert.IsNull(report.EventLocationInstanceID);
            Assert.IsNull(report.NavigationTargetInstanceID);
            Assert.IsNull(report.NavigationSecondaryTargetInstanceID);
            Assert.IsNull(report.MissionInstanceID);
            Assert.IsFalse(report.MissionContinuationPending);
        }

        [Test]
        public void CreateAuthoredMessage_TemplatePreparation_DoesNotConsumeInstanceIdentifiers()
        {
            try
            {
                BaseGameEntity.SetInstanceIdSeed(53);
                string expected = new StatusMessage().InstanceID;
                BaseGameEntity.SetInstanceIdSeed(53);
                MessageFactory factory = new(null);

                factory.CreateAuthoredMessage(
                    new MessageDefinition { Subject = "Prepared" },
                    new Faction { InstanceID = "recipient" }
                );

                Assert.AreEqual(expected, new StatusMessage().InstanceID);
            }
            finally
            {
                BaseGameEntity.SetInstanceIdSeed(null);
            }
        }

        [Test]
        public void CreateAuthoredMessage_ExplicitContext_UsesDataDefinedPresentation()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Officer luke = EntityFactory.CreateOfficer("luke", alliance.InstanceID);
            luke.DisplayName = "Luke Skywalker";
            Officer vader = EntityFactory.CreateOfficer("vader", "empire");
            vader.DisplayName = "Darth Vader";
            game.AttachNode(luke, destination);

            MessageFactory factory = new MessageFactory(new MessageDefinition[0]);
            MessageDelivery delivery = factory.CreateAuthoredMessage(
                new MessageDefinition
                {
                    MessageType = MessageType.Advice,
                    Subject = "{subject} at {location}",
                    Body = "{subject} confronts {relatedSubject} for {faction}",
                    BackgroundImage = new MessageBackgroundImage { Path = "Story/image" },
                    BackgroundAudioPath = "Story/dialogue",
                    OfficerVoicePath = "Officers/luke/dialogue",
                },
                alliance,
                luke,
                vader,
                destination,
                "Officers/luke",
                new AdvisorNotification { Preset = AdvisorNotificationPreset.SubjectReport },
                "STORY_EVENT"
            );
            Message message = AsMessage(delivery);

            Assert.AreEqual("Luke Skywalker at Yavin", message.Title);
            Assert.AreEqual("Luke Skywalker confronts Darth Vader for Alliance", message.Body);
            Assert.AreEqual("Story/image", message.DisplayImagePath);
            Assert.IsNull(message.BackgroundImageKey);
            Assert.AreEqual("Officers/luke", message.OverlayImagePath);
            Assert.AreEqual("Story/dialogue", message.BackgroundAudioPath);
            Assert.AreEqual("Officers/luke/dialogue", message.OfficerVoicePath);
            Assert.AreEqual(luke.InstanceID, message.NavigationTargetInstanceID);
            Assert.AreEqual(destination.InstanceID, message.EventLocationInstanceID);
            Assert.AreEqual(AdvisorSubjectNotification.Report, delivery.AdvisorSubjectNotification);
        }

        [Test]
        public void CreateMessages_GameplayResult_ProducesAutomaticMessage()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer { OwnerInstanceID = alliance.InstanceID };
            game.AttachNode(officer, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.OfficerCaptured,
                        MessageType.Mission,
                        "Captured",
                        "Captured"
                    ),
                },
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    Context = origin,
                }
            );

            Assert.AreEqual("Captured", AsMessage(deliveries.Single()).Title);
        }

        [Test]
        public void CreateMessages_AuthoredEventResult_DoesNotApplyDeliveryPolicy()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer { OwnerInstanceID = alliance.InstanceID };
            game.AttachNode(officer, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.OfficerCaptured,
                        MessageType.Mission,
                        "Captured",
                        "Captured"
                    ),
                },
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    Context = origin,
                    SourceEventInstanceID = "CAPTURE_EVENT",
                }
            );

            Assert.AreEqual("Captured", AsMessage(deliveries.Single()).Title);
        }

        [Test]
        public void CreateMessages_FleetArrival_InterpolatesFleetAndDestination()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Fleet fleet = new Fleet
            {
                DisplayName = "Fleet 1",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(fleet, destination);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.FleetArrived,
                            MessageType.Fleet,
                            "arrived:{fleet}:{system}",
                            "body:{fleet}:{system}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new UnitArrivedResult { Unit = fleet, Destination = destination }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Fleet, message.Type);
            Assert.AreEqual("arrived:Fleet 1:Yavin", message.Title);
            Assert.AreEqual("body:Fleet 1:Yavin", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
            Assert.AreEqual(fleet.InstanceID, message.NavigationTargetInstanceID);
            Assert.AreEqual(destination.InstanceID, message.EventLocationInstanceID);
        }

        [Test]
        public void CreateMessages_FleetWaypointsCompleted_InterpolatesFleetAndLocation()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Fleet fleet = new Fleet
            {
                InstanceID = "FLEET1",
                DisplayName = "Fleet 1",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(fleet, destination);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.FleetWaypointsCompleted,
                            MessageType.Fleet,
                            "{fleet} Completes Waypoints",
                            "{fleet} has completed all assigned waypoints."
                        ),
                    },
                    new FleetWaypointsCompletedResult { Fleet = fleet, Destination = destination }
                ),
                alliance
            );

            Assert.AreEqual("Fleet 1 Completes Waypoints", message.Title);
            Assert.AreEqual("Fleet 1 has completed all assigned waypoints.", message.Body);
            Assert.AreEqual(fleet.InstanceID, message.NavigationTargetInstanceID);
            Assert.AreEqual(destination.InstanceID, message.EventLocationInstanceID);
        }

        [Test]
        public void CreateMessages_WithDefinitionVoicePath_StoresMessageAudioData()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Fleet fleet = new Fleet
            {
                DisplayName = "Fleet 1",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(fleet, destination);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.FleetArrived,
                            MessageType.Fleet,
                            "arrived:{fleet}:{system}",
                            "body:{fleet}:{system}",
                            voicePath: "Audio/SFX/StrategyView/Messages/test_voice"
                        ),
                    },
                    new UnitArrivedResult { Unit = fleet, Destination = destination }
                ),
                alliance
            );

            Assert.AreEqual(
                "Audio/SFX/StrategyView/Messages/test_voice",
                message.BackgroundAudioPath
            );
        }

        [Test]
        public void CreateMessages_WithDefinitionVoicePaths_UsesFactionAudioData()
        {
            (GameRoot game, _, Faction empire, _, Planet destination) =
                BuildTwoFactionMessageScene();
            Fleet fleet = new Fleet
            {
                DisplayName = "Fleet 1",
                OwnerInstanceID = empire.InstanceID,
            };
            game.AttachNode(fleet, destination);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.FleetArrived,
                            MessageType.Fleet,
                            "arrived:{fleet}:{system}",
                            "body:{fleet}:{system}",
                            voicePaths: new Dictionary<string, string>
                            {
                                { "FNALL1", "alliance-voice" },
                                { "FNEMP1", "empire-voice" },
                            }
                        ),
                    },
                    new UnitArrivedResult { Unit = fleet, Destination = destination }
                ),
                empire
            );

            Assert.AreEqual("empire-voice", message.BackgroundAudioPath);
        }

        [Test]
        public void CreateMessages_DetachedFleetArrival_CreatesArrivalDelivery()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Fleet fleet = new Fleet
            {
                DisplayName = "Fleet 1",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(fleet, destination);
            game.DetachNode(fleet);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.FleetArrived,
                            MessageType.Fleet,
                            "arrived:{fleet}:{system}",
                            "body:{fleet}:{system}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new UnitArrivedResult { Unit = fleet, Destination = destination }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Fleet, message.Type);
            Assert.AreEqual("arrived:Fleet 1:Yavin", message.Title);
            Assert.AreEqual("body:Fleet 1:Yavin", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_ShipArrivalsWithSameMovementGroup_GroupsShips()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            CapitalShip firstShip = new CapitalShip
            {
                DisplayName = "Nebulon-B Frigate",
                OwnerInstanceID = alliance.InstanceID,
            };
            CapitalShip secondShip = new CapitalShip
            {
                DisplayName = "Corellian Corvette",
                OwnerInstanceID = alliance.InstanceID,
            };
            Fleet fleet = new Fleet
            {
                InstanceID = "FLEET1",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(fleet, destination);
            game.AttachNode(firstShip, fleet);
            game.AttachNode(secondShip, fleet);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.ShipsArrived,
                            MessageType.Fleet,
                            "ships:{system}",
                            "body:{ships}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new UnitArrivedResult
                    {
                        Unit = firstShip,
                        Destination = destination,
                        MovementGroupID = "group-1",
                    },
                    new UnitArrivedResult
                    {
                        Unit = secondShip,
                        Destination = destination,
                        MovementGroupID = "group-1",
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Fleet, message.Type);
            Assert.AreEqual("ships:Yavin", message.Title);
            Assert.AreEqual("body:Nebulon-B Frigate\nCorellian Corvette", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
            Assert.AreEqual(firstShip.InstanceID, message.NavigationTargetInstanceID);
        }

        [Test]
        public void CreateMessages_PersonnelArrival_UsesReportingOfficerVoiceAndGroupsPersonnel()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Officer reporter = new Officer
            {
                TypeID = "OFAL003",
                DisplayName = "Reporter",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "reporter-image",
                VoiceSet = new OfficerVoiceSet
                {
                    PersonnelArrivedPaths = new List<string> { "arrival-voice" },
                },
            };
            Officer passenger = new Officer
            {
                DisplayName = "Passenger",
                OwnerInstanceID = alliance.InstanceID,
            };

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.PersonnelArrivedByOfficerWithCompany,
                            MessageType.Mission,
                            "{officer}:{system}",
                            "{personnel}",
                            showSubjectImage: true
                        ),
                    },
                    new UnitArrivedResult
                    {
                        Unit = reporter,
                        Destination = destination,
                        MovementGroupID = "group-1",
                    },
                    new UnitArrivedResult
                    {
                        Unit = passenger,
                        Destination = destination,
                        MovementGroupID = "group-1",
                    }
                ),
                alliance
            );

            Assert.AreEqual("Reporter:Yavin", message.Title);
            Assert.AreEqual("Passenger", message.Body);
            Assert.AreEqual("reporter-image", message.OverlayImagePath);
            Assert.AreEqual("arrival-voice", message.OfficerVoicePath);
            Assert.AreEqual(
                AdvisorSubjectNotification.Report,
                DeliveryFor(message).AdvisorSubjectNotification
            );
            Assert.AreEqual(reporter.TypeID, DeliveryFor(message).AdvisorSubjectTypeID);
            Assert.AreEqual(reporter.InstanceID, message.NavigationTargetInstanceID);
        }

        [TestCase(80)]
        [TestCase(100)]
        [Category("RequiresMedia")]
        public void CreateMessages_LeiaDiscovery_UsesSingleAuthoredReport(int discovererRank)
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer discoverer = new Officer
            {
                InstanceID = "LUKE_SKYWALKER",
                OwnerInstanceID = alliance.InstanceID,
                IsForceSensitive = true,
                IsForceEligible = true,
                IsJediTrainer = true,
                ForceValue = discovererRank,
                MessageImagePath = "luke-card",
            };
            Officer leia = new Officer
            {
                TypeID = "OFAL002",
                InstanceID = "LEIA_ORGANA",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(discoverer, origin);
            game.AttachNode(leia, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                TestContent.Data.MessageDefinitions,
                new ForceDiscoveryResult
                {
                    EventType = ForceEventType.ForceUserDiscovered,
                    Officer = leia,
                    Discoverer = discoverer,
                }
            );

            Assert.AreEqual(1, deliveries.Count);
            Message message = FirstMessageFor(deliveries, alliance);
            Assert.AreEqual("Leia uses Force", message.Title);
            Assert.AreEqual(
                "Pack/Factions/Alliance/Units/Officers/OFAL002/message",
                message.OverlayImagePath
            );
        }

        [TestCase(true, "luke-card")]
        [TestCase(false, null)]
        public void CreateMessages_PersonnelArrivalsWithSameMovementGroup_RespectsSubjectImageSetting(
            bool showSubjectImage,
            string expectedOverlayImagePath
        )
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Officer firstOfficer = new Officer
            {
                InstanceID = "officer-1",
                DisplayName = "Luke Skywalker",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "luke-card",
            };
            Officer secondOfficer = new Officer
            {
                InstanceID = "officer-2",
                DisplayName = "Han Solo",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "han-card",
            };
            game.AttachNode(firstOfficer, destination);
            game.AttachNode(secondOfficer, destination);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.PersonnelArrived,
                        MessageType.Mission,
                        "personnel:{system}",
                        "body:{personnel}",
                        imageKey: "mission_report",
                        showSubjectImage: showSubjectImage
                    ),
                },
                new UnitArrivedResult
                {
                    Unit = firstOfficer,
                    Destination = destination,
                    MovementGroupID = "group-1",
                },
                new UnitArrivedResult
                {
                    Unit = secondOfficer,
                    Destination = destination,
                    MovementGroupID = "group-1",
                }
            );

            Message message = FirstMessageFor(deliveries, alliance);
            Assert.AreEqual(1, deliveries.Count);
            Assert.AreEqual(MessageType.Mission, message.Type);
            Assert.AreEqual("personnel:Yavin", message.Title);
            Assert.AreEqual("body:Luke Skywalker\nHan Solo", message.Body);
            Assert.AreEqual("mission_report", message.BackgroundImageKey);
            Assert.AreEqual(expectedOverlayImagePath, message.OverlayImagePath);
        }

        [Test]
        public void CreateMessages_CapturedOfficerArrival_DoesNotCreateDelivery()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Officer captive = new Officer
            {
                InstanceID = "captured-officer",
                DisplayName = "Captured Officer",
                OwnerInstanceID = alliance.InstanceID,
                IsCaptured = true,
                CaptorInstanceID = "empire",
            };
            game.AttachNode(captive, destination);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.PersonnelArrived,
                        MessageType.Mission,
                        "personnel:{system}",
                        "body:{personnel}"
                    ),
                },
                new UnitArrivedResult { Unit = captive, Destination = destination }
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_MissionParticipantArrival_DoesNotCreateDelivery()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            ResearchMission mission = new ResearchMission
            {
                InstanceID = "research-mission",
                OwnerInstanceID = alliance.InstanceID,
            };
            Officer participant = new Officer
            {
                InstanceID = "mission-participant",
                DisplayName = "Mission Participant",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, destination);
            game.AttachNode(participant, mission);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.PersonnelArrived,
                        MessageType.Mission,
                        "personnel:{system}",
                        "body:{personnel}"
                    ),
                },
                new UnitArrivedResult { Unit = participant, Destination = destination }
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_SpecialForcesArrival_GroupsWithReportingOfficer()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Officer reporter = new Officer
            {
                TypeID = "OFAL003",
                DisplayName = "Luke Skywalker",
                OwnerInstanceID = alliance.InstanceID,
                VoiceSet = new OfficerVoiceSet
                {
                    PersonnelArrivedPaths = new List<string> { "arrival-voice" },
                },
            };
            SpecialForces infiltrators = new SpecialForces
            {
                DisplayName = "Infiltrators",
                OwnerInstanceID = alliance.InstanceID,
            };

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.PersonnelArrivedByOfficerWithCompany,
                            MessageType.Mission,
                            "{officer} Arrives",
                            "Personnel:\n{personnel}"
                        ),
                    },
                    new UnitArrivedResult
                    {
                        Unit = reporter,
                        Destination = destination,
                        MovementGroupID = "group-1",
                    },
                    new UnitArrivedResult
                    {
                        Unit = infiltrators,
                        Destination = destination,
                        MovementGroupID = "group-1",
                    }
                ),
                alliance
            );

            Assert.AreEqual("Luke Skywalker Arrives", message.Title);
            Assert.AreEqual("Personnel:\nInfiltrators", message.Body);
            Assert.AreEqual("arrival-voice", message.OfficerVoicePath);
        }

        [Test]
        public void CreateMessages_CombatUnitArrivalsWithSameMovementGroup_UseGroupedUnitsReport()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Regiment regiment = new Regiment
            {
                DisplayName = "Infantry Regiment",
                OwnerInstanceID = alliance.InstanceID,
            };
            Starfighter fighters = new Starfighter
            {
                DisplayName = "X-wing Squadron",
                OwnerInstanceID = alliance.InstanceID,
            };

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.UnitsArrived,
                        MessageType.Fleet,
                        "Units Arrive at {system}",
                        "Units:\n{units}"
                    ),
                },
                new UnitArrivedResult
                {
                    Unit = regiment,
                    Destination = destination,
                    MovementGroupID = "group-1",
                },
                new UnitArrivedResult
                {
                    Unit = fighters,
                    Destination = destination,
                    MovementGroupID = "group-1",
                }
            );

            Assert.AreEqual(1, deliveries.Count);
            Assert.AreEqual("Units Arrive at Yavin", AsMessage(deliveries[0]).Title);
            Assert.AreEqual(
                "Units:\nInfantry Regiment\nX-wing Squadron",
                AsMessage(deliveries[0]).Body
            );
            Assert.AreEqual(AdvisorNotificationType.UnitsArrived, deliveries[0].NotificationType);
        }

        [Test]
        public void CreateMessages_GroupedUnitsWithDifferentCategories_ReturnsSeparateReports()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Fleet fleet = new Fleet { OwnerInstanceID = alliance.InstanceID };
            CapitalShip carrier = new CapitalShip
            {
                OwnerInstanceID = alliance.InstanceID,
                StarfighterCapacity = 1,
            };
            Regiment regiment = new Regiment
            {
                DisplayName = "Infantry Regiment",
                OwnerInstanceID = alliance.InstanceID,
            };
            Starfighter fighter = new Starfighter
            {
                DisplayName = "X-wing Squadron",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(fleet, destination);
            game.AttachNode(carrier, fleet);
            game.AttachNode(regiment, destination);
            game.AttachNode(fighter, carrier);
            MessageDefinition definition = Definition(
                MessageResultType.UnitsArrived,
                MessageType.Defense,
                "Units Arrive at {system}",
                "{units}"
            );
            definition.AboardShipMessageType = MessageType.Fleet;

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[] { definition },
                new UnitArrivedResult
                {
                    Unit = regiment,
                    Destination = destination,
                    MovementGroupID = "group-1",
                },
                new UnitArrivedResult
                {
                    Unit = fighter,
                    Destination = destination,
                    MovementGroupID = "group-1",
                }
            );

            CollectionAssert.AreEquivalent(
                new[]
                {
                    (MessageType.Defense, "Infantry Regiment"),
                    (MessageType.Fleet, "X-wing Squadron"),
                },
                deliveries.Select(delivery => (delivery.Message.Type, delivery.Message.Body))
            );
        }

        [Test]
        public void CreateMessages_HeadquartersArrival_UsesSpecialReport()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Building headquarters = new Building
            {
                InstanceID = "headquarters-1",
                DisplayName = "Alliance Headquarters",
                OwnerInstanceID = alliance.InstanceID,
                BuildingType = BuildingType.Headquarters,
            };

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.HeadquartersArrived,
                            MessageType.Fleet,
                            "Headquarters Arrives",
                            "The Alliance Headquarters has arrived at {system}"
                        ),
                    },
                    new UnitArrivedResult { Unit = headquarters, Destination = destination }
                ),
                alliance
            );

            Assert.AreEqual("Headquarters Arrives", message.Title);
            Assert.AreEqual("The Alliance Headquarters has arrived at Yavin", message.Body);
            Assert.AreEqual(headquarters.InstanceID, message.NavigationTargetInstanceID);
        }

        [Test]
        public void CreateMessages_HeadquartersArrival_RequiresMatchingFactionDefinition()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet destination) =
                BuildTwoFactionMessageScene();
            MessageDefinition allianceHeadquarters = Definition(
                MessageResultType.HeadquartersArrived,
                MessageType.Fleet,
                "Headquarters Arrives",
                "The Alliance Headquarters has arrived at {system}"
            );
            allianceHeadquarters.FactionInstanceID = alliance.InstanceID;
            Building imperialHeadquarters = new Building
            {
                InstanceID = "imperial-headquarters",
                DisplayName = "Imperial Headquarters",
                OwnerInstanceID = empire.InstanceID,
                BuildingType = BuildingType.Headquarters,
            };

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[] { allianceHeadquarters },
                new UnitArrivedResult { Unit = imperialHeadquarters, Destination = destination }
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_DetachedShipArrival_CreatesArrivalDelivery()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Fleet fleet = new Fleet
            {
                InstanceID = "FLEET1",
                OwnerInstanceID = alliance.InstanceID,
            };
            CapitalShip ship = new CapitalShip
            {
                DisplayName = "Nebulon-B Frigate",
                OwnerInstanceID = alliance.InstanceID,
                EncyclopediaImagePath = "ship-encyclopedia-image",
            };
            game.AttachNode(fleet, destination);
            game.AttachNode(ship, fleet);
            game.DetachNode(ship);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.ShipsArrived,
                            MessageType.Fleet,
                            "ships:{system}",
                            "body:{ships}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new UnitArrivedResult
                    {
                        Unit = ship,
                        Destination = destination,
                        MovementGroupID = "group-1",
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Fleet, message.Type);
            Assert.AreEqual("ships:Yavin", message.Title);
            Assert.AreEqual("body:Nebulon-B Frigate", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_ShipArrivalsWithDifferentMovementGroups_ReturnsSeparateMessages()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            CapitalShip firstShip = new CapitalShip
            {
                DisplayName = "Nebulon-B Frigate",
                OwnerInstanceID = alliance.InstanceID,
            };
            CapitalShip secondShip = new CapitalShip
            {
                DisplayName = "Corellian Corvette",
                OwnerInstanceID = alliance.InstanceID,
            };
            Fleet fleet = new Fleet
            {
                InstanceID = "FLEET1",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(fleet, destination);
            game.AttachNode(firstShip, fleet);
            game.AttachNode(secondShip, fleet);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.ShipsArrived,
                        MessageType.Fleet,
                        "ships:{system}",
                        "body:{ships}",
                        imagePaths: FactionImages()
                    ),
                },
                new UnitArrivedResult
                {
                    Unit = firstShip,
                    Destination = destination,
                    MovementGroupID = "group-1",
                },
                new UnitArrivedResult
                {
                    Unit = secondShip,
                    Destination = destination,
                    MovementGroupID = "group-2",
                }
            );

            List<Message> messages = deliveries.ConvertAll(AsMessage);

            Assert.AreEqual(2, messages.Count);
            Assert.IsTrue(messages.Any(message => message.Body == "body:Nebulon-B Frigate"));
            Assert.IsTrue(messages.Any(message => message.Body == "body:Corellian Corvette"));
        }

        [Test]
        public void CreateMessages_ShipArrivalsWithoutMovementGroup_ReturnsSeparateMessages()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            CapitalShip firstShip = new CapitalShip
            {
                DisplayName = "Nebulon-B Frigate",
                OwnerInstanceID = alliance.InstanceID,
            };
            CapitalShip secondShip = new CapitalShip
            {
                DisplayName = "Corellian Corvette",
                OwnerInstanceID = alliance.InstanceID,
            };
            Fleet fleet = new Fleet
            {
                InstanceID = "FLEET1",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(fleet, destination);
            game.AttachNode(firstShip, fleet);
            game.AttachNode(secondShip, fleet);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.ShipsArrived,
                        MessageType.Fleet,
                        "ships:{system}",
                        "body:{ships}",
                        imagePaths: FactionImages()
                    ),
                },
                new UnitArrivedResult { Unit = firstShip, Destination = destination },
                new UnitArrivedResult { Unit = secondShip, Destination = destination }
            );

            Assert.AreEqual(2, deliveries.Count);
        }

        [Test]
        public void CreateMessages_CapitalShipRepaired_ReportsShipAndAttachment()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Fleet fleet = new Fleet
            {
                DisplayName = "Fleet 1",
                OwnerInstanceID = alliance.InstanceID,
            };
            CapitalShip ship = new CapitalShip
            {
                DisplayName = "Corellian Corvette",
                OwnerInstanceID = alliance.InstanceID,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                DisplayImagePath = "ship-card",
            };
            game.AttachNode(fleet, origin);
            game.AttachNode(ship, fleet);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.CapitalShipRepaired,
                            MessageType.Fleet,
                            "repaired",
                            "body:{item}:{attachment}",
                            imageKey: "capital_ship_repaired"
                        ),
                    },
                    new CapitalShipRepairedResult { Ship = ship }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Fleet, message.Type);
            Assert.AreEqual("repaired", message.Title);
            Assert.AreEqual("body:Corellian Corvette:Fleet 1", message.Body);
            Assert.AreEqual("capital_ship_repaired", message.BackgroundImageKey);
            Assert.IsNull(message.DisplayImagePath);
            Assert.IsNull(message.OverlayImagePath);
        }

        [Test]
        public void CreateMessages_CapitalShipRepaired_UsesUnitEncyclopediaImage()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Fleet fleet = new Fleet
            {
                DisplayName = "Fleet 1",
                OwnerInstanceID = alliance.InstanceID,
            };
            CapitalShip ship = new CapitalShip
            {
                TypeID = "SHIP_TYPE",
                DisplayName = "Corellian Corvette",
                OwnerInstanceID = alliance.InstanceID,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                DisplayImagePath = "unit-card",
                EncyclopediaImagePath = "unit-message-image",
            };
            game.AttachNode(fleet, origin);
            game.AttachNode(ship, fleet);

            MessageFactory factory = new MessageFactory(
                new[]
                {
                    Definition(
                        MessageResultType.CapitalShipRepaired,
                        MessageType.Fleet,
                        "repaired",
                        "body:{item}:{attachment}",
                        imagePath: DefaultImage("repair-background")
                    ),
                }
            );

            Message message = FirstMessageFor(
                factory.CreateMessages(
                    new GameResult[] { new CapitalShipRepairedResult { Ship = ship } },
                    game
                ),
                alliance
            );

            Assert.AreEqual("unit-message-image", message.DisplayImagePath);
            Assert.IsNull(message.OverlayImagePath);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreateMessages_StarfighterRepaired_ReportsSquadronAndAttachment(bool aboardShip)
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Fleet fleet = new Fleet
            {
                DisplayName = "Fleet 1",
                OwnerInstanceID = alliance.InstanceID,
            };
            CapitalShip carrier = new CapitalShip
            {
                DisplayName = "Carrier",
                OwnerInstanceID = alliance.InstanceID,
                StarfighterCapacity = 2,
            };
            Starfighter fighter = new Starfighter
            {
                DisplayName = "X-Wing Squadron",
                OwnerInstanceID = alliance.InstanceID,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                DisplayImagePath = "fighter-card",
                EncyclopediaImagePath = "fighter-message-image",
            };
            game.AttachNode(fleet, origin);
            game.AttachNode(carrier, fleet);
            game.AttachNode(fighter, aboardShip ? (ISceneNode)carrier : origin);
            MessageDefinition definition = Definition(
                MessageResultType.StarfighterRepaired,
                MessageType.Defense,
                "full",
                "body:{item}:{attachment}",
                imageKey: "starfighter_repaired"
            );
            definition.AboardShipMessageType = MessageType.Fleet;

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[] { definition },
                    new FighterDamageResult
                    {
                        Fighter = fighter,
                        OldSize = 6,
                        NewSize = 12,
                    }
                ),
                alliance
            );

            Assert.AreEqual(aboardShip ? MessageType.Fleet : MessageType.Defense, message.Type);
            Assert.AreEqual("full", message.Title);
            string attachmentName = aboardShip ? carrier.DisplayName : origin.DisplayName;
            Assert.AreEqual($"body:X-Wing Squadron:{attachmentName}", message.Body);
            Assert.AreEqual("starfighter_repaired", message.BackgroundImageKey);
            Assert.AreEqual("fighter-message-image", message.DisplayImagePath);
            Assert.IsNull(message.OverlayImagePath);
        }

        [Test]
        public void CreateMessages_DeployedFacility_UsesBuildingSpecificDefinition()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Building mine = new Building
            {
                DisplayName = "Mine",
                OwnerInstanceID = alliance.InstanceID,
                BuildingType = BuildingType.Mine,
                MessageImagePath = "mine-specific-image",
            };
            game.AttachNode(mine, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.FacilityDeployed,
                            MessageType.Resource,
                            "mine:{item}:{system}",
                            "body:{item}:{system}",
                            DefaultImage("mine-image"),
                            buildingType: BuildingType.Mine
                        ),
                    },
                    new GameObjectDeployedResult { GameObject = mine }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Resource, message.Type);
            Assert.AreEqual("mine:Mine:Coruscant", message.Title);
            Assert.AreEqual("body:Mine:Coruscant", message.Body);
            Assert.AreEqual("mine-specific-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_DeployedUnitArrival_ReturnsDeploymentInsteadOfArrival()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Regiment regiment = new Regiment
            {
                InstanceID = "regiment",
                DisplayName = "Infantry Regiment",
                OwnerInstanceID = alliance.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(regiment, destination);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.UnitsArrived,
                        MessageType.Fleet,
                        "Units Arrive at {system}",
                        "Units:\n{units}"
                    ),
                    Definition(
                        MessageResultType.RegimentDeployed,
                        MessageType.Manufacturing,
                        "{item} Deployed to {system}",
                        "The following units have been deployed to {system}:\n{items}"
                    ),
                },
                new UnitArrivedResult { Unit = regiment, Destination = destination },
                new GameObjectDeployedResult { GameObject = regiment }
            );

            Assert.AreEqual(1, deliveries.Count);
            Assert.AreEqual("Infantry Regiment Deployed to Yavin", AsMessage(deliveries[0]).Title);
        }

        [Test]
        public void CreateMessages_DeployedFacilityWithoutMatchingDefinition_ReturnsNoDelivery()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Building shipyard = new Building
            {
                DisplayName = "Shipyard",
                OwnerInstanceID = alliance.InstanceID,
                BuildingType = BuildingType.Shipyard,
            };
            game.AttachNode(shipyard, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.FacilityDeployed,
                        MessageType.Resource,
                        "mine:{item}:{system}",
                        "body:{item}:{system}",
                        DefaultImage("mine-image"),
                        buildingType: BuildingType.Mine
                    ),
                },
                new GameObjectDeployedResult { GameObject = shipyard }
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_DeployedCombatUnits_UseUnitSpecificReports()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Fleet fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = alliance.InstanceID };
            game.AttachNode(fleet, origin);
            CapitalShip ship = new CapitalShip
            {
                DisplayName = "Nebulon-B Frigate",
                OwnerInstanceID = alliance.InstanceID,
                EncyclopediaImagePath = "ship-encyclopedia-image",
            };
            CapitalShip deathStar = new CapitalShip
            {
                DisplayName = "Death Star Alpha",
                TypeID = "DEATH_STAR",
                CanDestroyPlanets = true,
                OwnerInstanceID = alliance.InstanceID,
                EncyclopediaImagePath = "death-star-encyclopedia-image",
            };
            Starfighter fighter = new Starfighter
            {
                DisplayName = "X-wing",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "fighter-message-image",
                EncyclopediaImagePath = "fighter-encyclopedia-image",
            };
            Regiment regiment = new Regiment
            {
                DisplayName = "Mon Calamari Regiment",
                OwnerInstanceID = alliance.InstanceID,
                EncyclopediaImagePath = "regiment-encyclopedia-image",
            };
            Regiment secondRegiment = new Regiment
            {
                DisplayName = "Wookiee Regiment",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(ship, fleet);
            game.AttachNode(deathStar, fleet);
            game.AttachNode(fighter, origin);
            game.AttachNode(regiment, origin);
            game.AttachNode(secondRegiment, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.CapitalShipDeployed,
                        MessageType.Manufacturing,
                        "{type} Deployed at {system}",
                        "The new {type}, {item}, has been deployed at {system}."
                    ),
                    Definition(
                        MessageResultType.DeathStarDeployed,
                        MessageType.Manufacturing,
                        "New Death Star Deployed at {system}",
                        "The new Death Star, {item}, has been deployed at {system}."
                    ),
                    Definition(
                        MessageResultType.StarfighterDeployed,
                        MessageType.Manufacturing,
                        "{item} Squadron Deployed at {system}",
                        "A new {item} squadron has been deployed to {system}.",
                        voicePaths: new Dictionary<string, string>
                        {
                            { alliance.InstanceID, "fighter-voice" },
                        }
                    ),
                    Definition(
                        MessageResultType.RegimentDeployed,
                        MessageType.Manufacturing,
                        "{item} Deployed to {system}",
                        "The following units have been deployed to {system}:\n{items}"
                    ),
                },
                new GameObjectDeployedResult { GameObject = ship },
                new GameObjectDeployedResult { GameObject = deathStar },
                new GameObjectDeployedResult { GameObject = fighter },
                new GameObjectDeployedResult { GameObject = regiment },
                new GameObjectDeployedResult { GameObject = secondRegiment }
            );

            Message[] messages = deliveries.Select(AsMessage).ToArray();
            Assert.AreEqual(4, messages.Length);
            Assert.AreEqual("Nebulon-B Frigate Deployed at Coruscant", messages[0].Title);
            Assert.AreEqual(
                "The new Nebulon-B Frigate, Nebulon-B Frigate, has been deployed at Coruscant.",
                messages[0].Body
            );
            Assert.AreEqual("ship-encyclopedia-image", messages[0].DisplayImagePath);
            Assert.AreEqual("New Death Star Deployed at Coruscant", messages[1].Title);
            Assert.AreEqual(
                "The new Death Star, Death Star Alpha, has been deployed at Coruscant.",
                messages[1].Body
            );
            Assert.AreEqual("death-star-encyclopedia-image", messages[1].DisplayImagePath);
            Assert.AreEqual("X-wing Squadron Deployed at Coruscant", messages[2].Title);
            Assert.AreEqual("fighter-voice", messages[2].BackgroundAudioPath);
            Assert.AreEqual("fighter-encyclopedia-image", messages[2].DisplayImagePath);
            Assert.AreEqual(
                AdvisorNotificationType.None,
                DeliveryFor(messages[2]).NotificationType
            );
            Assert.AreEqual("Mon Calamari Regiment Deployed to Coruscant", messages[3].Title);
            Assert.AreEqual(
                "The following units have been deployed to Coruscant:\n"
                    + "Mon Calamari Regiment\nWookiee Regiment",
                messages[3].Body
            );
            Assert.AreEqual("regiment-encyclopedia-image", messages[3].DisplayImagePath);
            Assert.AreEqual(
                AdvisorNotificationType.None,
                DeliveryFor(messages[3]).NotificationType
            );
        }

        [Test]
        public void CreateMessages_DeploymentsWithDifferentCategories_ReturnsSeparateReports()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Fleet fleet = new Fleet { OwnerInstanceID = alliance.InstanceID };
            CapitalShip carrier = new CapitalShip
            {
                OwnerInstanceID = alliance.InstanceID,
                RegimentCapacity = 1,
                StarfighterCapacity = 1,
            };
            Regiment garrison = new Regiment
            {
                DisplayName = "Planet Regiment",
                OwnerInstanceID = alliance.InstanceID,
            };
            Regiment embarked = new Regiment
            {
                DisplayName = "Ship Regiment",
                OwnerInstanceID = alliance.InstanceID,
            };
            Starfighter fighter = new Starfighter
            {
                DisplayName = "Ship Squadron",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(fleet, origin);
            game.AttachNode(carrier, fleet);
            game.AttachNode(garrison, origin);
            game.AttachNode(embarked, carrier);
            game.AttachNode(fighter, carrier);
            MessageDefinition regimentDefinition = Definition(
                MessageResultType.RegimentDeployed,
                MessageType.Defense,
                "Regiments deployed",
                "{items}"
            );
            regimentDefinition.AboardShipMessageType = MessageType.Fleet;
            MessageDefinition fighterDefinition = Definition(
                MessageResultType.StarfighterDeployed,
                MessageType.Defense,
                "Squadron deployed",
                "{item}"
            );
            fighterDefinition.AboardShipMessageType = MessageType.Fleet;

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[] { regimentDefinition, fighterDefinition },
                new GameObjectDeployedResult { GameObject = garrison },
                new GameObjectDeployedResult { GameObject = embarked },
                new GameObjectDeployedResult { GameObject = fighter }
            );

            CollectionAssert.AreEquivalent(
                new[]
                {
                    (MessageType.Defense, "Planet Regiment"),
                    (MessageType.Fleet, "Ship Regiment"),
                    (MessageType.Fleet, "Ship Squadron"),
                },
                deliveries.Select(delivery => (delivery.Message.Type, delivery.Message.Body))
            );
        }

        [Test]
        public void CreateMessages_FacilityDestroyedOnArrival_ReturnsFacilityLostReport()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Building shipyard = new Building
            {
                DisplayName = "Shipyard",
                OwnerInstanceID = alliance.InstanceID,
                BuildingType = BuildingType.Shipyard,
            };

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.FacilityLost,
                            MessageType.Manufacturing,
                            "Facility Lost",
                            "New {item} could not be deployed to {system}.  The facility has been scrapped.",
                            imagePaths: FactionImages()
                        ),
                    },
                    new GameObjectDestroyedOnArrivalResult
                    {
                        DestroyedObject = shipyard,
                        Context = destination,
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Manufacturing, message.Type);
            Assert.AreEqual("Facility Lost", message.Title);
            Assert.AreEqual(
                "New Shipyard could not be deployed to Yavin.  The facility has been scrapped.",
                message.Body
            );
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
            Assert.AreEqual(destination.InstanceID, message.NavigationTargetInstanceID);
            Assert.AreEqual(destination.InstanceID, message.EventLocationInstanceID);
            Assert.AreEqual(
                AdvisorNotificationType.Maintenance,
                DeliveryFor(message).NotificationType
            );
        }

        [Test]
        public void CreateMessages_RelocatingHeadquartersAndNewFacilityLost_ReportsEachLossOnce()
        {
            var (game, alliance, empire, destination, _) = BuildTwoFactionMessageScene();
            Building headquarters = new Building
            {
                DisplayName = "Headquarters",
                OwnerInstanceID = alliance.InstanceID,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Building shipyard = new Building
            {
                DisplayName = "Shipyard",
                OwnerInstanceID = alliance.InstanceID,
                BuildingType = BuildingType.Shipyard,
                ManufacturingStatus = ManufacturingStatus.Delivering,
            };
            MessageDefinition[] definitions =
            {
                Definition(
                    MessageResultType.FacilityLost,
                    MessageType.Manufacturing,
                    "Lost",
                    "{item}"
                ),
                Definition(
                    MessageResultType.HeadquartersDestroyed,
                    MessageType.Mission,
                    "HQ",
                    "Headquarters destroyed"
                ),
            };

            List<MessageDelivery> messages = CreateMessages(
                game,
                definitions,
                new GameObjectDestroyedOnArrivalResult
                {
                    DestroyedObject = headquarters,
                    Context = destination,
                },
                new GameObjectDestroyedOnArrivalResult
                {
                    DestroyedObject = shipyard,
                    Context = destination,
                },
                new HeadquartersDestroyedResult
                {
                    Headquarters = headquarters,
                    Planet = destination,
                    Defender = alliance,
                    Attacker = empire,
                }
            );

            CollectionAssert.AreEquivalent(
                new[] { "Headquarters destroyed", "Shipyard" },
                messages
                    .Where(delivery => delivery.Recipient == alliance)
                    .Select(delivery => delivery.Message.Body)
            );
            Assert.AreEqual(
                "Headquarters destroyed",
                messages.Single(delivery => delivery.Recipient == empire).Message.Body
            );
        }

        [Test]
        public void CreateMessages_RegimentDestroyedOnArrival_DoesNotReturnFacilityLostReport()
        {
            (GameRoot game, Faction alliance, _, Planet destination) = BuildMessageScene();
            Regiment regiment = new Regiment
            {
                DisplayName = "Army Regiment",
                OwnerInstanceID = alliance.InstanceID,
            };

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.FacilityLost,
                        MessageType.Manufacturing,
                        "Facility Lost",
                        "lost"
                    ),
                },
                new GameObjectDestroyedOnArrivalResult
                {
                    DestroyedObject = regiment,
                    Context = destination,
                }
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_SmugglingStarted_ReturnsLossAndBenefitReports()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                SmugglingDefinitions(),
                new SmugglingChangedResult
                {
                    Planet = target,
                    Controller = empire,
                    Beneficiary = alliance,
                    OldPercent = 0,
                    NewPercent = 50,
                }
            );

            Message loss = FirstMessageFor(deliveries, empire);
            Assert.AreEqual(MessageType.Resource, loss.Type);
            Assert.AreEqual("Smuggling Losses", loss.Title);
            Assert.AreEqual(
                "Dissention among the population has allowed smugglers to begin operations on Yavin.  As a result, valuable resources are being lost.",
                loss.Body
            );
            Assert.AreEqual("empire-smuggling-voice", loss.BackgroundAudioPath);
            Assert.AreEqual(target.InstanceID, loss.NavigationTargetInstanceID);

            Message benefit = FirstMessageFor(deliveries, alliance);
            Assert.AreEqual("Smuggling Benefits", benefit.Title);
            Assert.AreEqual(
                "Smugglers from Yavin are providing us with additional resources.",
                benefit.Body
            );
            Assert.AreEqual("alliance-smuggling-voice", benefit.BackgroundAudioPath);
            Assert.AreEqual(target.InstanceID, benefit.EventLocationInstanceID);
        }

        [Test]
        public void CreateMessages_SmugglingEnded_ReturnsLossAndBenefitEndReports()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                SmugglingDefinitions(),
                new SmugglingChangedResult
                {
                    Planet = target,
                    Controller = empire,
                    Beneficiary = alliance,
                    OldPercent = 50,
                    NewPercent = 0,
                }
            );

            Message lossEnd = FirstMessageFor(deliveries, empire);
            Assert.AreEqual("Smuggling Losses End", lossEnd.Title);
            Assert.AreEqual(
                "Increasing support on Yavin has put an end to the smuggling losses there.",
                lossEnd.Body
            );
            Assert.IsNull(lossEnd.BackgroundAudioPath);

            Message benefitEnd = FirstMessageFor(deliveries, alliance);
            Assert.AreEqual("Smuggling Benefits End", benefitEnd.Title);
            Assert.AreEqual(
                "Popular opinion on Yavin has caused smugglers from that system to withdraw their support.",
                benefitEnd.Body
            );
            Assert.IsNull(benefitEnd.BackgroundAudioPath);
        }

        [Test]
        public void CreateMessages_SmugglingEndedByOwnershipChange_OmitsEndReports()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            target.OwnerInstanceID = alliance.InstanceID;

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                SmugglingDefinitions(),
                new SmugglingChangedResult
                {
                    Planet = target,
                    Controller = empire,
                    Beneficiary = alliance,
                    OldPercent = 50,
                    NewPercent = 0,
                    EndedByOwnershipChange = true,
                }
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_ManufacturingIdle_UsesQueueTypeDefinition()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.ManufacturingIdle,
                            MessageType.Manufacturing,
                            "construction:{system}",
                            "body:{system}",
                            DefaultImage("construction-image"),
                            manufacturingType: ManufacturingType.Building
                        ),
                    },
                    new ManufacturingIdleResult
                    {
                        Faction = alliance,
                        ManufacturingType = ManufacturingType.Building,
                        ProductionPlanet = origin,
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Manufacturing, message.Type);
            Assert.AreEqual("construction:Coruscant", message.Title);
            Assert.AreEqual("body:Coruscant", message.Body);
            Assert.AreEqual("construction-image", message.DisplayImagePath);
            Assert.AreEqual(
                AdvisorNotificationType.Manufacturing,
                DeliveryFor(message).NotificationType
            );
        }

        [Test]
        public void CreateMessages_MissionSuccess_UsesSuccessReportForActor()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "success:{mission}:{system}",
                            "body:{mission}:{system}",
                            imagePaths: FactionImages(),
                            outcome: MessageResultOutcome.Success
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Sabotage",
                        Outcome = MissionOutcome.Success,
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Mission, message.Type);
            Assert.AreEqual("success:Sabotage:Yavin", message.Title);
            Assert.AreEqual("body:Sabotage:Yavin", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_EspionageSuccess_AppendsConfiguredAdditionalSystems()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new EspionageMission
            {
                InstanceID = "espionage-mission",
                DisplayName = "Espionage",
                ConfigKey = EspionageMission.MissionTypeID,
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);
            Planet corellia = new Planet { DisplayName = "Corellia" };
            Planet sullust = new Planet { DisplayName = "Sullust" };
            MessageDefinition definition = Definition(
                MessageResultType.MissionReport,
                MessageType.Mission,
                "title",
                "Successful.  {details}",
                outcome: MessageResultOutcome.Success,
                missionTypeId: EspionageMission.MissionTypeID
            );
            definition.DetailListHeaderTemplate = "Additional systems:";
            definition.DetailListItemTemplate = "\n     {system}";

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[] { definition },
                    new PlanetsRevealedResult
                    {
                        MissionInstanceID = mission.InstanceID,
                        AdditionalPlanets = new List<Planet> { corellia, sullust },
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionInstanceID = mission.InstanceID,
                        MissionName = "Espionage",
                        MissionTypeID = EspionageMission.MissionTypeID,
                        Outcome = MissionOutcome.Success,
                    }
                ),
                alliance
            );

            Assert.AreEqual(
                "Successful.  Additional systems:\n     Corellia\n     Sullust",
                message.Body
            );
        }

        [Test]
        public void CreateMessages_EspionageSuccessWithSectorDetailTemplate_AppendsPlanets()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new EspionageMission
            {
                InstanceID = "espionage-mission",
                DisplayName = "Espionage",
                ConfigKey = MissionTypeIDs.Espionage,
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);
            MessageDefinition definition = Definition(
                MessageResultType.MissionReport,
                MessageType.Mission,
                "title",
                "Successful.  {details}",
                outcome: MessageResultOutcome.Success,
                missionTypeId: MissionTypeIDs.Espionage
            );
            definition.DetailListHeaderTemplate = "Additional sectors:";
            definition.DetailListItemTemplate = "\n     {sector}";

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[] { definition },
                    new PlanetsRevealedResult
                    {
                        MissionInstanceID = mission.InstanceID,
                        AdditionalPlanets = new List<Planet>
                        {
                            new Planet { DisplayName = "Corellia" },
                        },
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionInstanceID = mission.InstanceID,
                        MissionName = "Espionage",
                        MissionTypeID = MissionTypeIDs.Espionage,
                        Outcome = MissionOutcome.Success,
                    }
                ),
                alliance
            );

            Assert.AreEqual("Successful.  Additional sectors:\n     Corellia", message.Body);
        }

        [Test]
        public void CreateMessages_EspionageSuccessWithoutAdditionalSystems_OmitsDetails()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new EspionageMission
            {
                InstanceID = "espionage-mission",
                DisplayName = "Espionage",
                ConfigKey = EspionageMission.MissionTypeID,
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "title",
                            "Successful.  {details}",
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: EspionageMission.MissionTypeID
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionInstanceID = mission.InstanceID,
                        MissionName = "Espionage",
                        MissionTypeID = EspionageMission.MissionTypeID,
                        Outcome = MissionOutcome.Success,
                    }
                ),
                alliance
            );

            Assert.AreEqual("Successful.  ", message.Body);
        }

        [Test]
        public void CreateMessages_RecruitmentSuccess_UsesRecruiterVoiceAndAdvisorSubject()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer recruiter = new Officer
            {
                TypeID = "OFAL004",
                DisplayName = "Recruiter",
                OwnerInstanceID = alliance.InstanceID,
                VoiceSet = new OfficerVoiceSet
                {
                    MissionSuccessPaths = new List<string> { "success-voice" },
                },
            };
            Officer recruit = new Officer
            {
                InstanceID = "RECRUIT",
                DisplayName = "Recruit",
                OwnerInstanceID = alliance.InstanceID,
            };
            RecruitmentMission mission = new RecruitmentMission
            {
                OwnerInstanceID = alliance.InstanceID,
                RecruitedOfficerInstanceID = recruit.InstanceID,
            };
            game.AttachNode(recruit, origin);
            game.AttachNode(mission, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "{participant} recruits {officer}",
                            "body",
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: RecruitmentMission.MissionTypeID
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Success,
                        Participants = new List<IMissionParticipant> { recruiter },
                    }
                ),
                alliance
            );

            Assert.AreEqual("Recruiter recruits Recruit", message.Title);
            Assert.AreEqual("success-voice", message.OfficerVoicePath);
            Assert.AreEqual(
                AdvisorSubjectNotification.Report,
                DeliveryFor(message).AdvisorSubjectNotification
            );
            Assert.AreEqual(recruiter.TypeID, DeliveryFor(message).AdvisorSubjectTypeID);
        }

        [Test]
        public void CreateMessages_RecruitmentSuccess_NavigatesToRecruitedOfficer()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer recruiter = new Officer
            {
                InstanceID = "RECRUITER",
                OwnerInstanceID = alliance.InstanceID,
            };
            Officer recruit = new Officer
            {
                InstanceID = "RECRUIT",
                OwnerInstanceID = alliance.InstanceID,
            };
            RecruitmentMission mission = new RecruitmentMission
            {
                OwnerInstanceID = alliance.InstanceID,
                RecruitedOfficerInstanceID = recruit.InstanceID,
            };
            game.AttachNode(recruit, origin);
            game.AttachNode(mission, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "title",
                            "body",
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: RecruitmentMission.MissionTypeID
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Success,
                        Participants = new List<IMissionParticipant> { recruiter },
                    }
                ),
                alliance
            );

            Assert.AreEqual(recruit.InstanceID, message.NavigationTargetInstanceID);
        }

        [Test]
        public void CreateMessages_MissionFailure_UsesReporterVoiceAndAdvisorSubject()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Officer reporter = new Officer
            {
                TypeID = "OFAL003",
                OwnerInstanceID = alliance.InstanceID,
                VoiceSet = new OfficerVoiceSet
                {
                    MissionFailurePaths = new List<string> { "failure-voice" },
                },
            };
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "failed",
                            "body",
                            outcome: MessageResultOutcome.Failed
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Failed,
                        Participants = new List<IMissionParticipant> { reporter },
                    }
                ),
                alliance
            );

            Assert.AreEqual("failure-voice", message.OfficerVoicePath);
            Assert.AreEqual(
                AdvisorSubjectNotification.Report,
                DeliveryFor(message).AdvisorSubjectNotification
            );
            Assert.AreEqual(reporter.TypeID, DeliveryFor(message).AdvisorSubjectTypeID);
        }

        [TestCase(
            false,
            true,
            true,
            TestName = "CreateMessages_MissionReport_MainCharacterFirst_UsesMainCharacter"
        )]
        [TestCase(
            false,
            false,
            true,
            TestName = "CreateMessages_MissionReport_VoicedOfficerBeforeMainCharacter_UsesVoicedOfficer"
        )]
        [TestCase(
            true,
            false,
            true,
            TestName = "CreateMessages_MissionReport_VoicedMainTeamOfficerBeforeMainCharacterDecoy_UsesVoicedOfficer"
        )]
        [TestCase(
            false,
            false,
            false,
            TestName = "CreateMessages_MissionReport_UnvoicedOfficerBeforeMainCharacter_UsesMainCharacter"
        )]
        public void CreateMessages_MissionReport_EligibleReporters_UsesFirstParticipant(
            bool mainCharacterIsDecoy,
            bool mainCharacterFirst,
            bool supportingOfficerHasAudio
        )
        {
            GameRoot game = TestGame.Create(new GameConfig());
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);
            PlanetSector sector = new PlanetSector { InstanceID = "CORE" };
            Planet target = new Planet
            {
                InstanceID = "YAVIN",
                DisplayName = "Yavin",
                OwnerInstanceID = "FNEMP1",
                IsColonized = true,
            };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(target, sector);
            Officer supportingOfficer = new Officer
            {
                TypeID = "supporting-officer",
                DisplayName = "Supporting Officer",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "supporting-officer-card",
                VoiceSet = new OfficerVoiceSet
                {
                    MissionSuccessPaths = supportingOfficerHasAudio
                        ? new List<string> { "supporting-officer-success" }
                        : new List<string>(),
                },
            };
            Officer mainCharacter = new Officer
            {
                TypeID = "main-character",
                DisplayName = "Main Character",
                OwnerInstanceID = alliance.InstanceID,
                IsMain = true,
                MessageImagePath = "main-character-card",
                VoiceSet = new OfficerVoiceSet
                {
                    MissionSuccessPaths = new List<string> { "main-character-success" },
                },
            };
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);
            if (mainCharacterIsDecoy)
            {
                game.AttachNode(supportingOfficer, mission);
                mission.AddDecoyParticipant(mainCharacter);
                game.AttachNode(mainCharacter, mission);
            }
            else if (mainCharacterFirst)
            {
                game.AttachNode(mainCharacter, mission);
                game.AttachNode(supportingOfficer, mission);
            }
            else
            {
                game.AttachNode(supportingOfficer, mission);
                game.AttachNode(mainCharacter, mission);
            }
            Assert.AreEqual(
                mainCharacterIsDecoy,
                mission.GetDecoyParticipants().Contains(mainCharacter)
            );
            Assert.AreEqual(
                !mainCharacterIsDecoy,
                mission.GetMainParticipants().Contains(mainCharacter)
            );

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "report:{participant}",
                            "body",
                            outcome: MessageResultOutcome.Success,
                            imageKey: "mission_report",
                            showSubjectImage: true
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Success,
                        Participants = mission.GetAllParticipants().ToList(),
                    }
                ),
                alliance
            );

            Officer expectedReporter =
                mainCharacterFirst || !supportingOfficerHasAudio
                    ? mainCharacter
                    : supportingOfficer;
            Assert.AreEqual($"report:{expectedReporter.DisplayName}", message.Title);
            Assert.AreEqual(expectedReporter.MessageImagePath, message.OverlayImagePath);
            Assert.AreEqual(
                expectedReporter.VoiceSet.MissionSuccessPaths[0],
                message.OfficerVoicePath
            );
            Assert.AreEqual(expectedReporter.TypeID, DeliveryFor(message).AdvisorSubjectTypeID);
        }

        [Test]
        public void CreateMessages_AutomaticallyCanceledMission_UsesFailureVoice()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Officer reporter = new Officer
            {
                OwnerInstanceID = alliance.InstanceID,
                VoiceSet = new OfficerVoiceSet
                {
                    MissionFailurePaths = new List<string> { "failure-voice" },
                    MissionAbortPaths = new List<string> { "abort-voice" },
                },
            };
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "aborted",
                            "body",
                            outcome: MessageResultOutcome.Failed,
                            missionCompletionReason: MissionCompletionReason.TargetUnavailable
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Failed,
                        CompletionReason = MissionCompletionReason.TargetUnavailable,
                        Participants = new List<IMissionParticipant> { reporter },
                    }
                ),
                alliance
            );

            Assert.AreEqual("failure-voice", message.OfficerVoicePath);
        }

        [Test]
        public void CreateMessages_NeutralMissionTarget_DoesNotRequireOwner()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            target.OwnerInstanceID = null;
            Mission mission = new DiplomacyMission
            {
                ConfigKey = MissionTypeIDs.Diplomacy,
                DisplayName = "Diplomacy",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "failed:{system}",
                            "no effect",
                            outcome: MessageResultOutcome.Failed,
                            missionTypeId: MissionTypeIDs.Diplomacy
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Diplomacy",
                        MissionTypeID = MissionTypeIDs.Diplomacy,
                        Location = target,
                        Outcome = MissionOutcome.Failed,
                        CompletionReason = MissionCompletionReason.Failure,
                    }
                ),
                alliance
            );

            Assert.AreEqual("failed:Yavin", message.Title);
            Assert.AreEqual("no effect", message.Body);
        }

        [TestCase("FNALL1", MissionOutcome.Failed, MissionCompletionReason.Failure)]
        [TestCase("FNEMP1", MissionOutcome.Failed, MissionCompletionReason.Failure)]
        [TestCase("FNALL1", MissionOutcome.Success, MissionCompletionReason.Success)]
        [TestCase("FNEMP1", MissionOutcome.Success, MissionCompletionReason.Success)]
        [TestCase("FNALL1", MissionOutcome.Failed, MissionCompletionReason.UprisingProgress)]
        [TestCase("FNEMP1", MissionOutcome.Failed, MissionCompletionReason.UprisingProgress)]
        [Category("RequiresMedia")]
        public void CreateMessages_InciteReport_UsesRecipientThemeBackground(
            string owner,
            MissionOutcome outcome,
            MissionCompletionReason reason
        )
        {
            var (game, alliance, empire, _, target) = BuildTwoFactionMessageScene();
            Mission mission = new InciteUprisingMission { OwnerInstanceID = owner };
            game.AttachNode(mission, target);
            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    TestContent.Data.MessageDefinitions,
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionTypeID = mission.ConfigKey,
                        Location = target,
                        Outcome = outcome,
                        CompletionReason = reason,
                    }
                ),
                owner == alliance.InstanceID ? alliance : empire
            );

            Assert.AreEqual("mission_report", message.BackgroundImageKey);
        }

        [TestCase(MissionCompletionReason.Failure, true)]
        [TestCase(MissionCompletionReason.UprisingProgress, false)]
        [Category("RequiresMedia")]
        public void CreateMessages_InciteSupportReduced_ReportsProgress(
            MissionCompletionReason reason,
            bool hasOfficerReporter
        )
        {
            var (game, alliance, _, _, target) = BuildTwoFactionMessageScene();
            Mission mission = new InciteUprisingMission { OwnerInstanceID = alliance.InstanceID };
            game.AttachNode(mission, target);
            List<IMissionParticipant> participants = new List<IMissionParticipant>();
            if (hasOfficerReporter)
                participants.Add(
                    new Officer
                    {
                        TypeID = "OFAL003",
                        OwnerInstanceID = alliance.InstanceID,
                        VoiceSet = new OfficerVoiceSet
                        {
                            MissionFailurePaths = new List<string> { "failure-voice" },
                        },
                    }
                );
            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    TestContent.Data.MessageDefinitions,
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionTypeID = mission.ConfigKey,
                        Location = target,
                        Outcome = MissionOutcome.Failed,
                        CompletionReason = reason,
                        ReducedEnemySupport = true,
                        CanContinue = true,
                        Participants = participants,
                    }
                ),
                alliance
            );

            StringAssert.StartsWith(
                $"Enemy support has fallen. The enemy still controls {target.GetDisplayName()}.",
                message.Body
            );
            Assert.IsTrue(message.MissionContinuationPending);
            Assert.IsNull(message.OfficerVoicePath);
        }

        [TestCase("FNALL1", "Alliance")]
        [TestCase("FNEMP1", "Empire")]
        [Category("RequiresMedia")]
        public void CreateMessages_SubdueSuccess_UsesRestoredOrderArtwork(
            string owner,
            string faction
        )
        {
            var (game, alliance, empire, _, target) = BuildTwoFactionMessageScene();
            Mission mission = new SubdueUprisingMission { OwnerInstanceID = owner };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    TestContent.Data.MessageDefinitions,
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionTypeID = mission.ConfigKey,
                        Location = target,
                        Outcome = MissionOutcome.Success,
                        CompletionReason = MissionCompletionReason.Success,
                    }
                ),
                owner == alliance.InstanceID ? alliance : empire
            );

            Assert.AreEqual(
                $"Pack/Factions/{faction}/Strategy/Messages/Images/uprising-ended",
                message.DisplayImagePath
            );
        }

        [TestCase(InciteUprisingMission.MissionTypeID, MissionCompletionReason.TargetChangedSides)]
        [TestCase(SubdueUprisingMission.MissionTypeID, MissionCompletionReason.TargetChangedSides)]
        [TestCase(SubdueUprisingMission.MissionTypeID, MissionCompletionReason.TargetUnavailable)]
        [TestCase(SabotageMission.MissionTypeID, MissionCompletionReason.TargetUnavailable)]
        [Category("RequiresMedia")]
        public void CreateMessages_InterruptedMission_UsesRecipientThemeBackground(
            string missionType,
            MissionCompletionReason reason
        )
        {
            var (game, alliance, _, _, target) = BuildTwoFactionMessageScene();
            Mission mission = missionType switch
            {
                InciteUprisingMission.MissionTypeID => new InciteUprisingMission(),
                SubdueUprisingMission.MissionTypeID => new SubdueUprisingMission(),
                _ => new SabotageMission(),
            };
            mission.OwnerInstanceID = alliance.InstanceID;
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    TestContent.Data.MessageDefinitions,
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionTypeID = mission.ConfigKey,
                        Location = target,
                        Outcome = MissionOutcome.Failed,
                        CompletionReason = reason,
                    }
                ),
                alliance
            );

            Assert.That(message.BackgroundImageKey, Is.EqualTo("mission_report"));
        }

        [Test]
        [Category("RequiresMedia")]
        public void CreateMessages_UprisingIncident_ReportsIntelligenceOnlyToTheRecipient()
        {
            var (game, alliance, empire, _, target) = BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                TestContent.Data.MessageDefinitions,
                new PlanetUprisingIncidentResult
                {
                    Planet = target,
                    Faction = empire,
                    Recipient = alliance,
                }
            );

            Assert.That(deliveries, Has.Count.EqualTo(1));
            Assert.That(deliveries[0].Recipient, Is.SameAs(alliance));
            Assert.That(
                deliveries[0].AdvisorSubjectNotification,
                Is.EqualTo(AdvisorSubjectNotification.Report)
            );
            Assert.That(deliveries[0].Message.BackgroundImageKey, Is.EqualTo("informants"));
            Assert.That(
                deliveries[0].Message.NavigationTargetInstanceID,
                Is.EqualTo(target.InstanceID)
            );
        }

        [Test]
        public void CreateMessages_UprisingProgressWithoutSpecificDefinition_FallsBackToMissionReport()
        {
            var (game, alliance, _, _, target) = BuildTwoFactionMessageScene();
            Mission mission = new InciteUprisingMission { OwnerInstanceID = alliance.InstanceID };
            game.AttachNode(mission, target);
            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "report",
                            "progress",
                            outcome: MessageResultOutcome.Failed,
                            missionTypeId: mission.ConfigKey
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionTypeID = mission.ConfigKey,
                        Outcome = MissionOutcome.Failed,
                        CompletionReason = MissionCompletionReason.UprisingProgress,
                    }
                ),
                alliance
            );

            Assert.AreEqual("progress", message.Body);
        }

        [Test]
        public void CreateMessages_ContinuingMissionReport_CarriesMissionInstanceID()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new SabotageMission
            {
                InstanceID = "mission-1",
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "success",
                            "body{personnel_status}",
                            outcome: MessageResultOutcome.Success,
                            personnelReturningTemplate: "Personnel are returning.",
                            personnelLostTemplate: "All personnel failed to return."
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionInstanceID = mission.InstanceID,
                        MissionName = "Sabotage",
                        Outcome = MissionOutcome.Success,
                        CanContinue = true,
                    }
                ),
                alliance
            );

            Assert.AreEqual(mission.InstanceID, message.MissionInstanceID);
            Assert.IsTrue(message.MissionContinuationPending);
            Assert.AreEqual("body", message.Body);
        }

        [Test]
        public void CreateMessages_MissionReport_UsesCompletionReasonSpecificDefinition()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new SabotageMission
            {
                ConfigKey = SabotageMission.MissionTypeID,
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "failed:{mission}:{system}",
                            "body:{mission}:{system}",
                            imagePaths: FactionImages(),
                            outcome: MessageResultOutcome.Failed,
                            missionTypeId: SabotageMission.MissionTypeID
                        ),
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "missing:{mission}:{system}",
                            "missing-body:{mission}:{system}",
                            imagePaths: FactionImages(),
                            outcome: MessageResultOutcome.Failed,
                            missionTypeId: SabotageMission.MissionTypeID,
                            missionCompletionReason: MissionCompletionReason.TargetUnavailable
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Sabotage",
                        Outcome = MissionOutcome.Failed,
                        CompletionReason = MissionCompletionReason.TargetUnavailable,
                    }
                ),
                alliance
            );

            Assert.AreEqual("missing:Sabotage:Yavin", message.Title);
            Assert.AreEqual("missing-body:Sabotage:Yavin", message.Body);
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void CreateMessages_EspionageReport_UsesOverrideOnlyForItsRecipient(
            bool sendToOverrideRecipient,
            bool sharedFirst
        )
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Faction recipient = sendToOverrideRecipient ? alliance : empire;
            Mission mission = new EspionageMission
            {
                ConfigKey = EspionageMission.MissionTypeID,
                DisplayName = "Espionage",
                OwnerInstanceID = recipient.InstanceID,
            };
            game.AttachNode(mission, target);
            MessageDefinition shared = Definition(
                MessageResultType.MissionReport,
                MessageType.Mission,
                "Espionage",
                "Shared report for {system}",
                outcome: MessageResultOutcome.Success,
                missionTypeId: EspionageMission.MissionTypeID
            );
            MessageDefinition custom = Definition(
                MessageResultType.MissionReport,
                MessageType.Mission,
                "Espionage",
                "Faction report for {system}",
                outcome: MessageResultOutcome.Success,
                missionTypeId: EspionageMission.MissionTypeID
            );
            custom.FactionInstanceID = alliance.InstanceID;

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    sharedFirst ? new[] { shared, custom } : new[] { custom, shared },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Success,
                    }
                ),
                recipient
            );

            Assert.AreEqual(
                sendToOverrideRecipient ? "Faction report for Yavin" : "Shared report for Yavin",
                message.Body
            );
        }

        [Test]
        public void CreateMessages_MissionReportWithReturningPersonnel_AppendsDestinationStatus()
        {
            (GameRoot game, Faction alliance, _, Planet origin, Planet target) =
                BuildTwoFactionMessageScene();
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "report",
                            "complete {personnel_status}",
                            outcome: MessageResultOutcome.Success,
                            personnelReturningTemplate: "Personnel are returning to {destination}.",
                            personnelLostTemplate: "All personnel failed to return."
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Success,
                        ReturnDestination = origin,
                    }
                ),
                alliance
            );

            Assert.AreEqual("complete Personnel are returning to Coruscant.", message.Body);
        }

        [Test]
        public void CreateMessages_MissionReportWithNoReturningPersonnel_AppendsLossStatus()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "report",
                            "complete {personnel_status}",
                            outcome: MessageResultOutcome.Failed,
                            personnelReturningTemplate: "Personnel are returning to {destination}.",
                            personnelLostTemplate: "All personnel assigned to the mission have failed to return."
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Failed,
                    }
                ),
                alliance
            );

            Assert.AreEqual(
                "complete All personnel assigned to the mission have failed to return.",
                message.Body
            );
        }

        [Test]
        public void CreateMessages_MissionReportWithoutOfficer_UsesUnattributedTemplates()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "officer subject",
                            "officer body",
                            outcome: MessageResultOutcome.Success,
                            unattributedSubject: "unit subject",
                            unattributedBody: "unit body"
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Success,
                    }
                ),
                alliance
            );

            Assert.AreEqual("unit subject", message.Title);
            Assert.AreEqual("unit body", message.Body);
        }

        [Test]
        public void CreateMessages_MissionReportWithCapturedOfficer_UsesUnattributedTemplates()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Officer officer = new Officer
            {
                InstanceID = "captured-officer",
                DisplayName = "Captured Officer",
                OwnerInstanceID = alliance.InstanceID,
                IsCaptured = true,
                IsMain = true,
            };
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "officer subject",
                            "officer body",
                            outcome: MessageResultOutcome.Foiled,
                            unattributedSubject: "unit subject",
                            unattributedBody: "unit body"
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Participants = new List<IMissionParticipant> { officer },
                        Outcome = MissionOutcome.Foiled,
                    }
                ),
                alliance
            );

            Assert.AreEqual("unit subject", message.Title);
            Assert.AreEqual("unit body", message.Body);
        }

        [TestCase(
            SabotageMission.MissionTypeID,
            MissionCompletionReason.TargetUnavailable,
            MissionOutcome.Failed,
            "failed because the target was not found"
        )]
        [TestCase(
            ResearchMission.MissionTypeID,
            MissionCompletionReason.NoResearchFacilities,
            MissionOutcome.Failed,
            "failed because we have no research facilities"
        )]
        [TestCase(
            ResearchMission.MissionTypeID,
            MissionCompletionReason.ResearchProgress,
            MissionOutcome.Success,
            "is making progress"
        )]
        [TestCase(
            DiplomacyMission.MissionTypeID,
            MissionCompletionReason.TargetChangedSides,
            MissionOutcome.Failed,
            "has joined the Empire"
        )]
        [TestCase(
            InciteUprisingMission.MissionTypeID,
            MissionCompletionReason.UprisingProgress,
            MissionOutcome.Failed,
            "uprising on Yavin is continuing"
        )]
        [TestCase(
            SubdueUprisingMission.MissionTypeID,
            MissionCompletionReason.TargetUnavailable,
            MissionOutcome.Failed,
            "target is no longer available"
        )]
        [TestCase(
            SubdueUprisingMission.MissionTypeID,
            MissionCompletionReason.TargetChangedSides,
            MissionOutcome.Failed,
            "has joined the Empire"
        )]
        [Category("RequiresMedia")]
        public void CreateMessages_AuthoredCompletionReason_ReturnsExpectedReport(
            string missionTypeId,
            MissionCompletionReason completionReason,
            MissionOutcome outcome,
            string expectedBodyText
        )
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = missionTypeId switch
            {
                ResearchMission.MissionTypeID => new ResearchMission(),
                DiplomacyMission.MissionTypeID => new DiplomacyMission(),
                InciteUprisingMission.MissionTypeID => new InciteUprisingMission(),
                SubdueUprisingMission.MissionTypeID => new SubdueUprisingMission(),
                _ => new SabotageMission(),
            };
            mission.DisplayName = missionTypeId;
            mission.OwnerInstanceID = alliance.InstanceID;
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    TestContent.Data.MessageDefinitions,
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = missionTypeId,
                        MissionTypeID = missionTypeId,
                        Outcome = outcome,
                        CompletionReason = completionReason,
                    }
                ),
                alliance
            );

            StringAssert.Contains(expectedBodyText, message.Body);
        }

        [Test]
        [Category("RequiresMedia")]
        public void CreateMessages_DiplomacyTargetDeclaredNeutrality_ReturnsNeutralityReport()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new DiplomacyMission
            {
                DisplayName = "Diplomacy",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);
            target.OwnerInstanceID = null;
            Assert.IsNull(target.GetOwnerInstanceID());
            Assert.AreSame(target, mission.GetParent());
            MessageDefinition definition = TestContent.Data.MessageDefinitions.Single(item =>
                item.ResultType == MessageResultType.MissionReport
                && item.MissionCompletionReason == MissionCompletionReason.TargetChangedSides
            );
            Assert.AreEqual("the system has declared neutrality", definition.TargetNeutralTemplate);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    TestContent.Data.MessageDefinitions,
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Diplomacy",
                        MissionTypeID = DiplomacyMission.MissionTypeID,
                        Outcome = MissionOutcome.Failed,
                        CompletionReason = MissionCompletionReason.TargetChangedSides,
                    }
                ),
                alliance
            );

            StringAssert.Contains("system has declared neutrality", message.Body);
        }

        [Test]
        public void CreateMessages_MissionReport_DoesNotFallbackForDetailOnlyReports()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new SabotageMission
            {
                ConfigKey = SabotageMission.MissionTypeID,
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.MissionReport,
                        MessageType.Mission,
                        "failed:{mission}:{system}",
                        "body:{mission}:{system}",
                        imagePaths: FactionImages(),
                        outcome: MessageResultOutcome.Failed,
                        missionTypeId: SabotageMission.MissionTypeID
                    ),
                },
                new MissionCompletedResult
                {
                    Mission = mission,
                    MissionName = "Sabotage",
                    Outcome = MissionOutcome.Failed,
                    CompletionReason = MissionCompletionReason.TargetUnavailable,
                }
            );

            Assert.IsFalse(deliveries.Any(delivery => delivery.Recipient == alliance));
        }

        [Test]
        public void CreateMessages_MissionSuccess_UsesMissionSpecificImage()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new DiplomacyMission
            {
                ConfigKey = DiplomacyMission.MissionTypeID,
                DisplayName = "Diplomacy",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "success:{mission}:{system}",
                            "body:{mission}:{system}",
                            imagePaths: FactionImages(),
                            outcome: MessageResultOutcome.Success
                        ),
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "success:{mission}:{system}",
                            "body:{mission}:{system}",
                            DefaultImage("diplomacy-image"),
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: DiplomacyMission.MissionTypeID
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Diplomacy",
                        Outcome = MissionOutcome.Success,
                    }
                ),
                alliance
            );

            Assert.AreEqual("diplomacy-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_AssassinationReportWithKilledTarget_UsesKilledResultOfficerName()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Officer targetOfficer = new Officer
            {
                DisplayName = "Target Officer",
                InstanceID = "target-officer",
                OwnerInstanceID = empire.InstanceID,
            };
            Mission mission = new AssassinationMission
            {
                ConfigKey = AssassinationMission.MissionTypeID,
                DisplayName = "Assassination",
                OwnerInstanceID = alliance.InstanceID,
                TargetOfficerInstanceID = targetOfficer.InstanceID,
            };
            game.AttachNode(targetOfficer, target);
            game.AttachNode(mission, target);
            game.DetachNode(targetOfficer);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "title:{officer}",
                            "body:{officer}:{assassination_result}",
                            DefaultImage("mission-image"),
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: AssassinationMission.MissionTypeID
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Assassination",
                        Outcome = MissionOutcome.Success,
                    },
                    new OfficerAssassinatedResult
                    {
                        TargetOfficer = targetOfficer,
                        Context = target,
                    }
                ),
                alliance
            );

            Assert.AreEqual("title:Target Officer", message.Title);
            Assert.AreEqual("body:Target Officer:has been eliminated", message.Body);
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void CreateMessages_AbductionTargetState_UsesMatchingReport(
            bool officerReports,
            bool targetKilled
        )
        {
            Message message = CreateAbductionReport(officerReports, targetKilled);

            Assert.AreEqual(
                officerReports ? "Leia Mission Report" : "Abduction Mission Report",
                message.Title
            );
            if (targetKilled)
            {
                string attempt = officerReports ? "my" : "the";
                Assert.AreEqual(
                    $"Ackbar was killed during {attempt} abduction attempt at Drall.\n"
                        + "Personnel are returning to Coruscant.",
                    message.Body
                );
            }
            else
            {
                StringAssert.Contains(
                    officerReports ? "was a success." : "succeeded.",
                    message.Body
                );
                StringAssert.DoesNotContain("was killed", message.Body);
                StringAssert.EndsWith("Personnel are returning to Coruscant.", message.Body);
            }
        }

        [TestCase(MissionOutcome.Failed, "failed")]
        [TestCase(MissionOutcome.Foiled, "foiled")]
        public void CreateMessages_UnsuccessfulAbductionWithKilledTarget_UsesFailureReport(
            MissionOutcome outcome,
            string expected
        )
        {
            Message message = CreateAbductionReport(false, true, outcome);

            StringAssert.Contains(expected, message.Body);
            StringAssert.DoesNotContain("was killed", message.Body);
        }

        [Test]
        public void CreateMessages_AbductionReportWithKilledTarget_ReportsTargetDeath()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Officer targetOfficer = new Officer
            {
                DisplayName = "Target Officer",
                InstanceID = "target-officer",
                OwnerInstanceID = empire.InstanceID,
                IsKilled = true,
            };
            Mission mission = new AbductionMission
            {
                ConfigKey = AbductionMission.MissionTypeID,
                DisplayName = "Abduction",
                OwnerInstanceID = alliance.InstanceID,
                TargetOfficerInstanceID = targetOfficer.InstanceID,
            };
            game.AttachNode(targetOfficer, target);
            game.AttachNode(mission, target);
            game.DetachNode(targetOfficer);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "title:{officer}",
                            "body:{officer}:{abduction_result}",
                            DefaultImage("mission-image"),
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: AbductionMission.MissionTypeID
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Abduction",
                        Outcome = MissionOutcome.Success,
                    },
                    new OfficerKilledResult { TargetOfficer = targetOfficer, Context = target }
                ),
                alliance
            );

            Assert.AreEqual(
                "body:Target Officer:Target Officer was killed during the attempt.",
                message.Body
            );
        }

        [Test]
        public void CreateMessages_AssassinationReportWithInjuredTarget_UsesLiveOfficerName()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Officer targetOfficer = new Officer
            {
                DisplayName = "Target Officer",
                InstanceID = "target-officer",
                OwnerInstanceID = empire.InstanceID,
            };
            Mission mission = new AssassinationMission
            {
                ConfigKey = AssassinationMission.MissionTypeID,
                DisplayName = "Assassination",
                OwnerInstanceID = alliance.InstanceID,
                TargetOfficerInstanceID = targetOfficer.InstanceID,
            };
            game.AttachNode(targetOfficer, target);
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "title:{officer}",
                            "body:{officer}:{assassination_result}",
                            DefaultImage("mission-image"),
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: AssassinationMission.MissionTypeID
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Assassination",
                        Outcome = MissionOutcome.Success,
                    },
                    new OfficerInjuredResult { Officer = targetOfficer, Severity = 1 }
                ),
                alliance
            );

            Assert.AreEqual("title:Target Officer", message.Title);
            Assert.AreEqual("body:Target Officer:has been injured", message.Body);
        }

        [Test]
        public void CreateMessages_ReconnaissanceReportWithSpecialForces_UsesReconUnitImageOverlay()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new ReconnaissanceMission
            {
                ConfigKey = ReconnaissanceMission.MissionTypeID,
                DisplayName = "Reconnaissance",
                OwnerInstanceID = alliance.InstanceID,
            };
            SpecialForces reconUnit = new SpecialForces
            {
                DisplayName = "Longprobe Y-wing Recon Team",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "recon-unit-image",
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "success:{mission}:{system}",
                            "body:{mission}:{system}",
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: ReconnaissanceMission.MissionTypeID,
                            imageKey: "mission_report",
                            showSubjectImage: true
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Reconnaissance",
                        MissionTypeID = ReconnaissanceMission.MissionTypeID,
                        Outcome = MissionOutcome.Success,
                        Participants = new List<IMissionParticipant> { reconUnit },
                    }
                ),
                alliance
            );

            Assert.AreEqual("mission_report", message.BackgroundImageKey);
            Assert.AreEqual("recon-unit-image", message.OverlayImagePath);
        }

        [TestCase(MissionOutcome.Failed)]
        [TestCase(MissionOutcome.Foiled)]
        public void CreateMessages_UnsuccessfulReconnaissanceMission_NavigatesToMissionPlanet(
            MissionOutcome outcome
        )
        {
            (GameRoot game, Faction alliance, _, Planet origin, Planet target) =
                BuildTwoFactionMessageScene();
            Mission mission = new ReconnaissanceMission
            {
                ConfigKey = ReconnaissanceMission.MissionTypeID,
                DisplayName = "Reconnaissance",
                OwnerInstanceID = alliance.InstanceID,
            };
            SpecialForces reconUnit = new SpecialForces
            {
                InstanceID = "RECON-UNIT",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);
            game.AttachNode(reconUnit, origin);
            MessageResultOutcome messageOutcome =
                outcome == MissionOutcome.Foiled
                    ? MessageResultOutcome.Foiled
                    : MessageResultOutcome.Failed;

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "title",
                            "body",
                            outcome: messageOutcome,
                            missionTypeId: ReconnaissanceMission.MissionTypeID
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Reconnaissance",
                        MissionTypeID = ReconnaissanceMission.MissionTypeID,
                        Outcome = outcome,
                        Participants = new List<IMissionParticipant> { reconUnit },
                    }
                ),
                alliance
            );

            Assert.AreEqual(target.InstanceID, message.EventLocationInstanceID);
            Assert.AreEqual(target.InstanceID, message.NavigationTargetInstanceID);
        }

        [Test]
        public void CreateMessages_JediTrainingReport_UsesTrainerAsReporter()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Officer student = new Officer
            {
                InstanceID = "student",
                DisplayName = "Student",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "student-card",
                VoiceSet = new OfficerVoiceSet
                {
                    MissionSuccessPaths = new List<string> { "student-success" },
                },
            };
            Officer trainer = new Officer
            {
                InstanceID = "trainer",
                DisplayName = "Trainer",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "trainer-card",
                VoiceSet = new OfficerVoiceSet
                {
                    MissionSuccessPaths = new List<string> { "trainer-success" },
                },
            };
            JediTrainingMission mission = new JediTrainingMission
            {
                ConfigKey = JediTrainingMission.MissionTypeID,
                DisplayName = "Jedi Training",
                OwnerInstanceID = alliance.InstanceID,
                TrainerInstanceID = trainer.InstanceID,
            };
            mission.AddChildren(new IMissionParticipant[] { student, trainer });
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "report:{participant}",
                            "body:{participant}",
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: JediTrainingMission.MissionTypeID,
                            imageKey: "mission_report",
                            showSubjectImage: true
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Jedi Training",
                        MissionTypeID = JediTrainingMission.MissionTypeID,
                        Outcome = MissionOutcome.Success,
                        Participants = new List<IMissionParticipant> { student, trainer },
                    }
                ),
                alliance
            );

            Assert.AreEqual("report:Trainer", message.Title);
            Assert.AreEqual("body:Trainer", message.Body);
            Assert.AreEqual("mission_report", message.BackgroundImageKey);
            Assert.AreEqual("trainer-card", message.OverlayImagePath);
            Assert.AreEqual("trainer-success", message.OfficerVoicePath);
        }

        [Test]
        public void CreateMessages_RecruitmentMissionSuccess_UsesParticipantImageOverlay()
        {
            (GameRoot game, Faction alliance, _, Planet origin, _) = BuildTwoFactionMessageScene();
            Mission mission = new RecruitmentMission
            {
                ConfigKey = RecruitmentMission.MissionTypeID,
                DisplayName = "Recruitment",
                OwnerInstanceID = alliance.InstanceID,
                RecruitedOfficerInstanceID = "target-officer",
            };
            Officer participant = new Officer
            {
                DisplayName = "Recruiter",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "participant-card",
            };
            Officer targetOfficer = new Officer
            {
                InstanceID = "target-officer",
                DisplayName = "Target",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "target-card",
            };
            game.AttachNode(mission, origin);
            game.AttachNode(targetOfficer, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "recruited:{participant}:{officer}:{system}",
                            "body:{participant}:{officer}:{system}",
                            DefaultImage("recruitment-image"),
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: RecruitmentMission.MissionTypeID,
                            showSubjectImage: true
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Recruitment",
                        Outcome = MissionOutcome.Success,
                        Participants = new List<IMissionParticipant> { participant },
                    }
                ),
                alliance
            );

            Assert.AreEqual("recruitment-image", message.DisplayImagePath);
            Assert.AreEqual("participant-card", message.OverlayImagePath);
        }

        [Test]
        public void CreateMessages_RecruitmentMissionExhausted_ReturnsRecruitmentDoneReport()
        {
            (GameRoot game, Faction alliance, _, Planet origin, _) = BuildTwoFactionMessageScene();

            List<Message> messages = CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "mission-report",
                            "mission-body",
                            DefaultImage("recruitment-image"),
                            outcome: MessageResultOutcome.Success,
                            missionTypeId: RecruitmentMission.MissionTypeID
                        ),
                        Definition(
                            MessageResultType.RecruitmentExhausted,
                            MessageType.Mission,
                            "recruitment-done",
                            "recruitment-exhausted",
                            DefaultImage("recruitment-done-image")
                        ),
                    },
                    new RecruitmentExhaustedResult { Faction = alliance, Planet = origin }
                )
                .Where(delivery => delivery.Recipient == alliance)
                .Select(AsMessage)
                .ToList();

            Assert.AreEqual(1, messages.Count);
            Assert.AreEqual("recruitment-done", messages[0].Title);
            Assert.AreEqual("recruitment-exhausted", messages[0].Body);
            Assert.IsNull(messages[0].OverlayImagePath);
        }

        [Test]
        public void CreateMessages_MissionReportWithoutParticipantImages_UsesMissionReportImage()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            Mission mission = new DiplomacyMission
            {
                ConfigKey = DiplomacyMission.MissionTypeID,
                DisplayName = "Diplomacy",
                OwnerInstanceID = alliance.InstanceID,
            };
            Officer participant = new Officer
            {
                DisplayName = "Agent",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.MissionReport,
                            MessageType.Mission,
                            "failed:{mission}:{system}",
                            "body:{mission}:{system}",
                            DefaultImage("diplomacy-image"),
                            outcome: MessageResultOutcome.Failed,
                            missionTypeId: DiplomacyMission.MissionTypeID
                        ),
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Diplomacy",
                        Outcome = MissionOutcome.Failed,
                        Participants = new List<IMissionParticipant> { participant },
                    }
                ),
                alliance
            );

            Assert.AreEqual("diplomacy-image", message.DisplayImagePath);
            Assert.IsNull(message.OverlayImagePath);
        }

        [Test]
        public void CreateMessages_FoiledByFaction_ReturnsActorAndFoilingFactionReports()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            Officer participant = new Officer
            {
                DisplayName = "Agent",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "agent-card",
            };
            game.AttachNode(mission, target);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.MissionReport,
                        MessageType.Mission,
                        "actor-foiled:{mission}:{system}",
                        "body:{mission}:{system}",
                        imagePaths: FactionImages(),
                        outcome: MessageResultOutcome.Foiled,
                        showSubjectImage: true
                    ),
                    Definition(
                        MessageResultType.EnemyMissionFoiled,
                        MessageType.Mission,
                        "foiled:{mission}:{system}",
                        "body:{mission}:{system}",
                        imagePaths: FactionImages(),
                        outcome: MessageResultOutcome.Foiled
                    ),
                },
                new MissionCompletedResult
                {
                    Mission = mission,
                    MissionName = "Sabotage",
                    Outcome = MissionOutcome.Foiled,
                    FoilingFactionInstanceID = empire.InstanceID,
                    Participants = new List<IMissionParticipant> { participant },
                }
            );

            Assert.AreEqual(
                "actor-foiled:Sabotage:Yavin",
                FirstMessageFor(deliveries, alliance).Title
            );
            Assert.AreEqual("foiled:Sabotage:Yavin", FirstMessageFor(deliveries, empire).Title);
            Assert.AreEqual(
                "alliance-image",
                FirstMessageFor(deliveries, alliance).DisplayImagePath
            );
            Assert.AreEqual("empire-image", FirstMessageFor(deliveries, empire).DisplayImagePath);
            Assert.AreEqual("agent-card", FirstMessageFor(deliveries, alliance).OverlayImagePath);
            Assert.IsNull(FirstMessageFor(deliveries, empire).OverlayImagePath);
            Assert.AreEqual(
                AdvisorNotificationType.AgentReport,
                FirstDeliveryFor(deliveries, empire).NotificationType
            );
        }

        [Test]
        public void CreateMessages_InternallyFoiledMissionAtNeutralTarget_ReturnsActorReportOnly()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            target.OwnerInstanceID = null;
            Mission mission = new SabotageMission
            {
                DisplayName = "Sabotage",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.MissionReport,
                        MessageType.Mission,
                        "actor-foiled",
                        "actor-body",
                        outcome: MessageResultOutcome.Foiled
                    ),
                    Definition(
                        MessageResultType.EnemyMissionFoiled,
                        MessageType.Mission,
                        "enemy-foiled",
                        "enemy-body",
                        outcome: MessageResultOutcome.Foiled
                    ),
                },
                new MissionCompletedResult
                {
                    Mission = mission,
                    MissionName = "Sabotage",
                    Outcome = MissionOutcome.Foiled,
                }
            );

            Assert.AreEqual("actor-foiled", FirstMessageFor(deliveries, alliance).Title);
            Assert.AreEqual(1, deliveries.Count);
        }

        [Test]
        public void CreateMessages_OfficerRecruited_UsesOfficerImageOverride()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer
            {
                DisplayName = "Agent",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "agent-card",
            };
            game.AttachNode(officer, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.OfficerRecruited,
                            MessageType.Mission,
                            "recruited:{officer}:{system}",
                            "body:{officer}:{system}",
                            DefaultImage("fallback-card"),
                            showSubjectImage: true
                        ),
                    },
                    new OfficerRecruitedResult
                    {
                        Officer = officer,
                        Faction = alliance,
                        Planet = origin,
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Mission, message.Type);
            Assert.AreEqual("recruited:Agent:Coruscant", message.Title);
            Assert.AreEqual("body:Agent:Coruscant", message.Body);
            Assert.AreEqual("fallback-card", message.DisplayImagePath);
            Assert.AreEqual("agent-card", message.OverlayImagePath);
        }

        [Test]
        public void CreateMessages_OfficerCapture_DoesNotOverlayTargetOfficerImage()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer target = new Officer
            {
                DisplayName = "Target",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "target-card",
            };
            Officer linked = new Officer
            {
                DisplayName = "Linked",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "linked-card",
            };
            game.AttachNode(target, origin);
            game.AttachNode(linked, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.OfficerCaptured,
                            MessageType.Mission,
                            "captured:{officer}:{system}",
                            "body:{officer}:{system}",
                            DefaultImage("fallback-card")
                        ),
                    },
                    new OfficerCaptureStateResult
                    {
                        TargetOfficer = target,
                        LinkedOfficer = linked,
                        IsCaptured = true,
                        Context = origin,
                    }
                ),
                alliance
            );

            Assert.AreEqual("captured:Target:Coruscant", message.Title);
            Assert.AreEqual("fallback-card", message.DisplayImagePath);
            Assert.IsNull(message.OverlayImagePath);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreateMessages_OfficerCapture_NotifiesOwnerAndCaptor(bool alreadyReleased)
        {
            (GameRoot game, Faction alliance, Faction empire, Planet origin, _) =
                BuildTwoFactionMessageScene();
            Officer target = new Officer
            {
                TypeID = "OFAL001",
                DisplayName = "Target",
                OwnerInstanceID = alliance.InstanceID,
                CaptorInstanceID = alreadyReleased ? null : empire.InstanceID,
                MessageImagePath = "target-card",
            };
            game.AttachNode(target, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.OfficerCaptured,
                        MessageType.Mission,
                        "owner:{officer}",
                        "owner:{officer}:{captor}:{system}",
                        imagePaths: FactionImages()
                    ),
                    Definition(
                        MessageResultType.EnemyOfficerCaptured,
                        MessageType.Mission,
                        "captor:{officer}",
                        "captor:{officer}:{system}",
                        imagePaths: FactionImages()
                    ),
                },
                new OfficerCaptureStateResult
                {
                    TargetOfficer = target,
                    IsCaptured = true,
                    CaptorInstanceID = alreadyReleased ? empire.InstanceID : null,
                    Context = origin,
                }
            );

            Message ownerMessage = FirstMessageFor(deliveries, alliance);
            Message captorMessage = FirstMessageFor(deliveries, empire);

            Assert.AreEqual(2, deliveries.Count);
            Assert.AreEqual("owner:Target:Empire:Coruscant", ownerMessage.Body);
            Assert.AreEqual("captor:Target:Coruscant", captorMessage.Body);
            Assert.IsNull(ownerMessage.OverlayImagePath);
            Assert.IsNull(captorMessage.OverlayImagePath);
            Assert.AreEqual(
                AdvisorSubjectNotification.Captured,
                DeliveryFor(captorMessage).AdvisorSubjectNotification
            );
            Assert.AreEqual(target.TypeID, DeliveryFor(captorMessage).AdvisorSubjectTypeID);
        }

        [Test]
        public void CreateMessages_OfficerCapture_UsesCapturedOfficerFactionImageForBothRecipients()
        {
            (GameRoot game, Faction alliance, Faction empire, Planet origin, _) =
                BuildTwoFactionMessageScene();
            Officer target = new Officer
            {
                DisplayName = "Target",
                OwnerInstanceID = alliance.InstanceID,
                CaptorInstanceID = empire.InstanceID,
            };
            game.AttachNode(target, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.OfficerCaptured,
                        MessageType.Mission,
                        "owner",
                        "owner",
                        imagePaths: FactionImages()
                    ),
                    Definition(
                        MessageResultType.EnemyOfficerCaptured,
                        MessageType.Mission,
                        "captor",
                        "captor",
                        imagePaths: FactionImages()
                    ),
                },
                new OfficerCaptureStateResult
                {
                    TargetOfficer = target,
                    IsCaptured = true,
                    Context = origin,
                }
            );

            Assert.AreEqual(
                "alliance-image",
                FirstMessageFor(deliveries, alliance).DisplayImagePath
            );
            Assert.AreEqual("alliance-image", FirstMessageFor(deliveries, empire).DisplayImagePath);
        }

        [Test]
        public void CreateMessages_OfficerRelease_NotifiesOwnerAndFormerCaptor()
        {
            (GameRoot game, Faction alliance, Faction empire, Planet origin, _) =
                BuildTwoFactionMessageScene();
            Officer target = new Officer
            {
                TypeID = "OFAL001",
                DisplayName = "Target",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(target, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.OfficerReleased,
                        MessageType.Mission,
                        "owner:{officer}",
                        "owner:{officer}:{system}"
                    ),
                    Definition(
                        MessageResultType.EnemyOfficerReleased,
                        MessageType.Mission,
                        "captor:{officer}",
                        "captor:{officer}:{system}"
                    ),
                },
                new OfficerCaptureStateResult
                {
                    TargetOfficer = target,
                    IsCaptured = false,
                    CaptorInstanceID = empire.InstanceID,
                    Context = origin,
                }
            );

            Assert.AreEqual(2, deliveries.Count);
            Message ownerMessage = FirstMessageFor(deliveries, alliance);
            Assert.AreEqual("owner:Target:Coruscant", ownerMessage.Body);
            Assert.AreEqual(
                AdvisorSubjectNotification.Released,
                DeliveryFor(ownerMessage).AdvisorSubjectNotification
            );
            Message captorMessage = FirstMessageFor(deliveries, empire);
            Assert.AreEqual("captor:Target:Coruscant", captorMessage.Body);
            Assert.AreEqual(
                AdvisorSubjectNotification.None,
                DeliveryFor(captorMessage).AdvisorSubjectNotification
            );
            Assert.AreEqual(
                AdvisorNotificationType.PrisonerEscaped,
                DeliveryFor(captorMessage).NotificationType
            );
        }

        [Test]
        public void CreateMessages_OfficerRecovered_UsesBackgroundAndSubjectImage()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer
            {
                DisplayName = "Agent",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "agent-card",
                VoiceSet = new OfficerVoiceSet
                {
                    RecoveredPaths = new List<string> { "recovered-voice" },
                },
            };
            game.AttachNode(officer, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.OfficerRecovered,
                            MessageType.Mission,
                            "recovered:{officer}:{system}",
                            "body:{officer}:{system}",
                            DefaultImage("fallback-card"),
                            showSubjectImage: true
                        ),
                    },
                    new OfficerInjuredResult { Officer = officer, Severity = 0 }
                ),
                alliance
            );

            Assert.AreEqual("recovered:Agent:Coruscant", message.Title);
            Assert.AreEqual("fallback-card", message.DisplayImagePath);
            Assert.AreEqual("agent-card", message.OverlayImagePath);
            Assert.AreEqual("recovered-voice", message.OfficerVoicePath);
        }

        [Test]
        public void CreateMessages_OfficerKilled_SuppressesSameBatchInjury()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer
            {
                DisplayName = "Agent",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "agent-card",
            };
            game.AttachNode(officer, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.OfficerInjured,
                        MessageType.Mission,
                        "injured:{officer}:{system}",
                        "body:{officer}:{system}",
                        DefaultImage("injury-card")
                    ),
                    Definition(
                        MessageResultType.OfficerKilled,
                        MessageType.Mission,
                        "killed:{officer}:{system}",
                        "body:{officer}:{system}",
                        DefaultImage("killed-card")
                    ),
                },
                new OfficerInjuredResult { Officer = officer, Severity = 1 },
                new OfficerKilledResult { TargetOfficer = officer, Context = origin }
            );

            List<Message> messages = deliveries
                .Where(delivery => delivery.Recipient == alliance)
                .Select(AsMessage)
                .ToList();
            Assert.AreEqual(1, messages.Count);
            Assert.AreEqual("killed:Agent:Coruscant", messages[0].Title);
            Assert.AreEqual("killed-card", messages[0].DisplayImagePath);
            Assert.IsNull(messages[0].OverlayImagePath);
        }

        [Test]
        public void CreateMessages_AssassinatedOfficer_ReturnsAssassinationReport()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Officer victim = new Officer
            {
                InstanceID = "victim",
                DisplayName = "Mon Mothma",
                OwnerInstanceID = alliance.InstanceID,
            };
            Officer assassin = new Officer
            {
                InstanceID = "assassin",
                DisplayName = "Menndo",
                OwnerInstanceID = empire.InstanceID,
            };
            AssassinationMission mission = new AssassinationMission
            {
                OwnerInstanceID = empire.InstanceID,
                TargetOfficerInstanceID = victim.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.OfficerAssassinated,
                            MessageType.Mission,
                            "{officer} Killed",
                            "{officer} was assassinated at {system}.",
                            imagePaths: FactionImages()
                        ),
                    },
                    new OfficerAssassinatedResult
                    {
                        TargetOfficer = victim,
                        Assassin = assassin,
                        Context = target,
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Success,
                    }
                ),
                alliance
            );

            Assert.AreEqual("Mon Mothma Killed", message.Title);
            Assert.AreEqual("Mon Mothma was assassinated at Yavin.", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
            Assert.AreEqual(target.InstanceID, message.EventLocationInstanceID);
            Assert.AreEqual(victim.InstanceID, message.NavigationTargetInstanceID);
        }

        [Test]
        public void CreateMessages_CaptureEvasionDeath_UsesGenericKilledReport()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Officer victim = new Officer
            {
                InstanceID = "victim",
                DisplayName = "Agent",
                OwnerInstanceID = alliance.InstanceID,
            };
            Officer opponent = new Officer
            {
                InstanceID = "opponent",
                OwnerInstanceID = empire.InstanceID,
            };
            DiplomacyMission mission = new DiplomacyMission
            {
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(mission, target);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.OfficerKilled,
                            MessageType.Mission,
                            "{officer} Killed",
                            "{officer} has been killed.",
                            imagePaths: FactionImages()
                        ),
                        Definition(
                            MessageResultType.OfficerAssassinated,
                            MessageType.Mission,
                            "{officer} Assassinated",
                            "{officer} was assassinated.",
                            imagePaths: FactionImages()
                        ),
                    },
                    new OfficerKilledResult
                    {
                        TargetOfficer = victim,
                        Assassin = opponent,
                        Context = target,
                    },
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        Outcome = MissionOutcome.Foiled,
                    }
                ),
                alliance
            );

            Assert.AreEqual("Agent Killed", message.Title);
            Assert.AreEqual("Agent has been killed.", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_ForceExperience_ReturnsForceGrowthMessage()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer
            {
                DisplayName = "Student",
                OwnerInstanceID = alliance.InstanceID,
                IsForceSensitive = true,
                ForceValue = game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight),
                MessageImagePath = "student-card",
            };
            game.AttachNode(officer, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.ForceGrowth,
                            MessageType.Mission,
                            "force",
                            "body:{rank}",
                            showSubjectImage: true
                        ),
                    },
                    new ForceExperienceResult
                    {
                        Officer = officer,
                        ExperienceGained = 1,
                        PreviousForceRank =
                            game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight) - 1,
                        CurrentForceRank = game.Config.Jedi.GetMinimumRank(
                            ForceRankLabel.ForceKnight
                        ),
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Mission, message.Type);
            Assert.AreEqual("force", message.Title);
            Assert.AreEqual("body:Jedi Knight", message.Body);
            Assert.AreEqual("student-card", message.OverlayImagePath);
        }

        [Test]
        public void CreateMessages_ForceExperienceWithoutRankLabelChange_ReturnsForceGrowthMessage()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer
            {
                DisplayName = "Student",
                OwnerInstanceID = alliance.InstanceID,
                IsForceSensitive = true,
                ForceValue = game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight) + 1,
            };
            game.AttachNode(officer, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(MessageResultType.ForceGrowth, MessageType.Mission, "force", "body"),
                },
                new ForceExperienceResult
                {
                    Officer = officer,
                    ExperienceGained = 1,
                    PreviousForceRank = game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight),
                    CurrentForceRank =
                        game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight) + 1,
                }
            );

            Assert.AreEqual(1, deliveries.Count);
        }

        [Test]
        public void CreateMessages_ForceExperience_ReachesRankThreshold_ReturnsForceGrowthMessage()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer
            {
                OwnerInstanceID = alliance.InstanceID,
                IsForceSensitive = true,
                ForceValue = game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight),
            };
            game.AttachNode(officer, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(MessageResultType.ForceGrowth, MessageType.Mission, "force", "body"),
                },
                new ForceExperienceResult
                {
                    Officer = officer,
                    PreviousForceRank =
                        game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight) - 1,
                    CurrentForceRank = game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight),
                }
            );

            Assert.AreEqual(1, deliveries.Count);
        }

        [TestCase(0, 10, 0)]
        [TestCase(10, 0, 0)]
        [TestCase(10, 10, 0)]
        [TestCase(10, 11, 1)]
        [TestCase(32767, -32768, 1)]
        public void CreateMessages_ForceProgression_ReportsChangedNonzeroRanks(
            int previous,
            int current,
            int expectedCount
        )
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer
            {
                OwnerInstanceID = alliance.InstanceID,
                IsForceSensitive = true,
                ForceValue = current,
            };
            game.AttachNode(officer, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(MessageResultType.ForceGrowth, MessageType.Mission, "force", "body"),
                },
                new ForceExperienceResult
                {
                    Officer = officer,
                    PreviousForceRank = previous,
                    CurrentForceRank = current,
                }
            );

            Assert.AreEqual(expectedCount, deliveries.Count);
        }

        [Test]
        public void CreateMessages_ForceTrainingWithinRankLabel_ReturnsForceGrowthMessage()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer officer = new Officer
            {
                OwnerInstanceID = alliance.InstanceID,
                IsForceSensitive = true,
                ForceValue = 10,
                ForceTrainingAdjustment = 1,
            };
            game.AttachNode(officer, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(MessageResultType.ForceGrowth, MessageType.Mission, "force", "body"),
                },
                new ForceTrainingResult
                {
                    Officer = officer,
                    Progress = 1,
                    PreviousForceRank = 10,
                    CurrentForceRank = 11,
                }
            );

            Assert.AreEqual(1, deliveries.Count);
        }

        [TestCase(true, 0, "qualified")]
        [TestCase(true, -1, "student")]
        [TestCase(false, 0, "student")]
        public void CreateMessages_ForceUserDiscovered_SelectsReportByTrainerQualification(
            bool isJediTrainer,
            int rankOffset,
            string expectedTitle
        )
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer discoverer = new Officer
            {
                DisplayName = "Discoverer",
                InstanceID = "discoverer",
                OwnerInstanceID = alliance.InstanceID,
                IsForceSensitive = true,
                IsForceEligible = true,
                IsJediTrainer = isJediTrainer,
                ForceValue = game.Config.Jedi.ForceQualifiedThreshold + rankOffset,
                MessageImagePath = "discoverer-card",
            };
            Officer candidate = new Officer
            {
                DisplayName = "Student",
                InstanceID = "student",
                OwnerInstanceID = alliance.InstanceID,
                IsForceSensitive = true,
                ForceValue = game.Config.Jedi.GetMinimumRank(ForceRankLabel.Trainee),
                MessageImagePath = "student-card",
            };
            game.AttachNode(discoverer, origin);
            game.AttachNode(candidate, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.ForceGrowth,
                            MessageType.Mission,
                            "force",
                            "growth"
                        ),
                        Definition(
                            MessageResultType.ForceUserDiscovered,
                            MessageType.Mission,
                            "qualified",
                            "discovered:{officer}",
                            showSubjectImage: true
                        ),
                        Definition(
                            MessageResultType.ForceUserDiscoveredByStudent,
                            MessageType.Mission,
                            "student",
                            "discovered:{officer}",
                            showSubjectImage: true
                        ),
                    },
                    new ForceExperienceResult { Officer = candidate, ExperienceGained = 5 },
                    new ForceDiscoveryResult
                    {
                        EventType = ForceEventType.ForceUserDiscovered,
                        Officer = candidate,
                        Discoverer = discoverer,
                    }
                ),
                alliance
            );

            Assert.AreEqual(expectedTitle, message.Title);
            Assert.AreEqual("discovered:Student", message.Body);
            Assert.AreEqual("discoverer-card", message.OverlayImagePath);
        }

        [TestCase(true, "luke-card")]
        [TestCase(false, null)]
        public void CreateMessages_TraitorDiscovered_RespectsSubjectImageSetting(
            bool showSubjectImage,
            string expectedOverlayImagePath
        )
        {
            (GameRoot game, Faction alliance, _, Planet origin, _) = BuildTwoFactionMessageScene();
            Officer discoverer = new Officer
            {
                DisplayName = "Luke Skywalker",
                InstanceID = "discoverer",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "luke-card",
                VoiceSet = new OfficerVoiceSet
                {
                    TraitorDiscoveredPaths = new List<string> { "luke-discovers-traitor" },
                },
            };
            Officer traitor = new Officer
            {
                DisplayName = "Lando Calrissian",
                InstanceID = "traitor",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(discoverer, origin);
            game.AttachNode(traitor, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.TraitorDiscovered,
                        MessageType.Mission,
                        "{discoverer} Discovers Traitor",
                        "Through the use of the Force, I have discovered that {traitor} has betrayed us to the {enemy}.",
                        showSubjectImage: showSubjectImage
                    ),
                },
                new TraitorDiscoveredResult
                {
                    Officer = traitor,
                    DiscoveredBy = discoverer,
                    Context = origin,
                }
            );

            Assert.AreEqual(1, deliveries.Count);
            Assert.AreSame(alliance, deliveries[0].Recipient);
            Message message = AsMessage(deliveries[0]);
            Assert.AreEqual("Luke Skywalker Discovers Traitor", message.Title);
            Assert.AreEqual(
                "Through the use of the Force, I have discovered that Lando Calrissian has betrayed us to the Empire.",
                message.Body
            );
            Assert.AreEqual(expectedOverlayImagePath, message.OverlayImagePath);
            Assert.AreEqual("luke-discovers-traitor", message.OfficerVoicePath);
            Assert.AreEqual(origin.InstanceID, message.EventLocationInstanceID);
            Assert.AreEqual(traitor.InstanceID, message.NavigationTargetInstanceID);
            Assert.AreEqual(discoverer.InstanceID, message.NavigationSecondaryTargetInstanceID);
            Assert.AreEqual(discoverer.TypeID, DeliveryFor(message).AdvisorSubjectTypeID);
            Assert.AreEqual(
                AdvisorSubjectNotification.Report,
                DeliveryFor(message).AdvisorSubjectNotification
            );
        }

        [Test]
        public void CreateMessages_ForceDiscoveryReport_UsesDiscovererVoice()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer discoverer = new Officer
            {
                OwnerInstanceID = alliance.InstanceID,
                VoiceSet = new OfficerVoiceSet
                {
                    ForceDiscoveryReportPaths = new List<string> { "discovery" },
                },
            };
            Officer candidate = new Officer { OwnerInstanceID = alliance.InstanceID };
            game.AttachNode(discoverer, origin);
            game.AttachNode(candidate, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.ForceUserDiscoveredByStudent,
                            MessageType.Mission,
                            "discovery",
                            "discovered:{officer}"
                        ),
                    },
                    new ForceDiscoveryResult
                    {
                        EventType = ForceEventType.ForceUserDiscovered,
                        Officer = candidate,
                        Discoverer = discoverer,
                    }
                ),
                alliance
            );

            Assert.That(message.OfficerVoicePath, Is.EqualTo("discovery"));
        }

        [Test]
        public void CreateMessages_ForceUserDiscovered_DoesNotUseDialog()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Officer discoverer = new Officer
            {
                TypeID = "OFAL003",
                OwnerInstanceID = alliance.InstanceID,
                IsForceSensitive = true,
                IsForceEligible = true,
                IsJediTrainer = true,
                ForceValue = game.Config.Jedi.ForceQualifiedThreshold,
                MessageImagePath = "discoverer-image",
                VoiceSet = new OfficerVoiceSet
                {
                    ForceUserDiscoveredPaths = new List<string> { "discovery-voice" },
                },
            };
            Officer candidate = new Officer
            {
                DisplayName = "Candidate",
                OwnerInstanceID = alliance.InstanceID,
                MessageImagePath = "candidate-image",
            };
            game.AttachNode(discoverer, origin);
            game.AttachNode(candidate, origin);

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.ForceUserDiscovered,
                            MessageType.Mission,
                            "future jedi",
                            "body:{officer}",
                            showSubjectImage: true
                        ),
                    },
                    new ForceDiscoveryResult
                    {
                        EventType = ForceEventType.ForceUserDiscovered,
                        Officer = candidate,
                        Discoverer = discoverer,
                    }
                ),
                alliance
            );

            Assert.AreEqual("body:Candidate", message.Body);
            Assert.AreEqual("discoverer-image", message.OverlayImagePath);
            Assert.IsNull(message.OfficerVoicePath);
            Assert.AreEqual(AdvisorNotificationType.None, DeliveryFor(message).NotificationType);
            Assert.AreEqual(
                AdvisorSubjectNotification.None,
                DeliveryFor(message).AdvisorSubjectNotification
            );
            Assert.IsNull(DeliveryFor(message).AdvisorSubjectTypeID);
        }

        [Test]
        public void CreateMessages_SabotageResult_ReportsDestroyedObjectToOwner()
        {
            (GameRoot game, _, Faction empire, _, Planet target) = BuildTwoFactionMessageScene();
            Building shieldGenerator = new Building
            {
                DisplayName = "Shield Generator",
                OwnerInstanceID = empire.InstanceID,
            };

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.SabotageStrike,
                            MessageType.Mission,
                            "sabotage:{item}:{system}",
                            "body:{item}:{system}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new GameObjectSabotagedResult
                    {
                        DestroyedObject = shieldGenerator,
                        Context = target,
                    }
                ),
                empire
            );

            Assert.AreEqual(MessageType.Mission, message.Type);
            Assert.AreEqual("sabotage:Shield Generator:Yavin", message.Title);
            Assert.AreEqual("body:Shield Generator:Yavin", message.Body);
            Assert.AreEqual("empire-image", message.DisplayImagePath);
            Assert.AreEqual(
                AdvisorNotificationType.Maintenance,
                DeliveryFor(message).NotificationType
            );
        }

        [Test]
        public void CreateMessages_SabotageResultsAtSameSector_UseOneCombinedReport()
        {
            (GameRoot game, _, Faction empire, _, Planet target) = BuildTwoFactionMessageScene();
            Building shield = new Building
            {
                DisplayName = "Shield Generator",
                OwnerInstanceID = empire.InstanceID,
            };
            Regiment regiment = new Regiment
            {
                DisplayName = "Stormtrooper Regiment",
                OwnerInstanceID = empire.InstanceID,
            };

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.SabotageStrike,
                        MessageType.Mission,
                        "Saboteurs Strike at {system}",
                        "Destroyed at {system}:\n{item}"
                    ),
                },
                new GameObjectSabotagedResult { DestroyedObject = shield, Context = target },
                new GameObjectSabotagedResult { DestroyedObject = regiment, Context = target }
            );

            Assert.AreEqual(1, deliveries.Count);
            Assert.AreEqual("Saboteurs Strike at Yavin", AsMessage(deliveries[0]).Title);
            Assert.AreEqual(
                "Destroyed at Yavin:\nShield Generator\nStormtrooper Regiment",
                AsMessage(deliveries[0]).Body
            );
        }

        [Test]
        public void CreateMessages_SabotageResultsWithSpecificPresentation_StayInSeparateReports()
        {
            (GameRoot game, _, Faction empire, _, Planet target) = BuildTwoFactionMessageScene();
            CapitalShip deathStar = new CapitalShip
            {
                TypeID = "CSEM015",
                DisplayName = "Death Star",
                OwnerInstanceID = empire.InstanceID,
            };
            Building shield = new Building
            {
                DisplayName = "Shield Generator",
                OwnerInstanceID = empire.InstanceID,
            };
            MessageDefinition generic = Definition(
                MessageResultType.SabotageStrike,
                MessageType.Mission,
                "generic",
                "generic:{item}"
            );
            MessageDefinition specific = Definition(
                MessageResultType.SabotageStrike,
                MessageType.Mission,
                "Death Star Sabotaged",
                "death-star"
            );
            specific.GameObjectTypeID = deathStar.TypeID;

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[] { generic, specific },
                new GameObjectSabotagedResult { DestroyedObject = deathStar, Context = target },
                new GameObjectSabotagedResult { DestroyedObject = shield, Context = target }
            );

            Assert.AreEqual(2, deliveries.Count);
            Assert.IsTrue(
                deliveries.Any(delivery => AsMessage(delivery).Title == "Death Star Sabotaged")
            );
            Assert.IsTrue(
                deliveries.Any(delivery => AsMessage(delivery).Body == "generic:Shield Generator")
            );
        }

        [Test]
        public void CreateMessages_SabotagedConfiguredUnitType_UsesSpecificDefinition()
        {
            (GameRoot game, _, Faction empire, _, Planet target) = BuildTwoFactionMessageScene();
            CapitalShip deathStar = new CapitalShip
            {
                TypeID = "CSEM015",
                DisplayName = "Death Star",
                OwnerInstanceID = empire.InstanceID,
            };
            MessageDefinition generic = Definition(
                MessageResultType.SabotageStrike,
                MessageType.Mission,
                "generic",
                "generic"
            );
            MessageDefinition specific = Definition(
                MessageResultType.SabotageStrike,
                MessageType.Mission,
                "Death Star Sabotaged",
                "The Rebel Alliance has sabotaged the Death Star at {system}."
            );
            specific.GameObjectTypeID = deathStar.TypeID;

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[] { generic, specific },
                    new GameObjectSabotagedResult { DestroyedObject = deathStar, Context = target }
                ),
                empire
            );

            Assert.AreEqual("Death Star Sabotaged", message.Title);
            Assert.AreEqual(
                "The Rebel Alliance has sabotaged the Death Star at Yavin.",
                message.Body
            );
        }

        [Test]
        public void CreateMessages_ResearchCompleted_UsesDisciplineDefinition()
        {
            (GameRoot game, Faction alliance, _, _) = BuildMessageScene();

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.ResearchComplete,
                            MessageType.Manufacturing,
                            "ship:{item}",
                            "body:{item}",
                            DefaultImage("research-image"),
                            researchDiscipline: ResearchDiscipline.ShipDesign
                        ),
                    },
                    new ResearchOrderedResult
                    {
                        Faction = alliance,
                        Discipline = ResearchDiscipline.ShipDesign,
                        Technology = new Technology(
                            new CapitalShip { DisplayName = "Nebulon-B Frigate" }
                        ),
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Manufacturing, message.Type);
            Assert.AreEqual("ship:Nebulon-B Frigate", message.Title);
            Assert.AreEqual("body:Nebulon-B Frigate", message.Body);
            Assert.AreEqual("research-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_ResearchExhausted_UsesDisciplineDefinition()
        {
            (GameRoot game, Faction alliance, _, _) = BuildMessageScene();

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.ResearchExhausted,
                            MessageType.Manufacturing,
                            "exhausted",
                            "body",
                            DefaultImage("research-image"),
                            researchDiscipline: ResearchDiscipline.FacilityDesign
                        ),
                    },
                    new ResearchExhaustedResult
                    {
                        Faction = alliance,
                        Discipline = ResearchDiscipline.FacilityDesign,
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Manufacturing, message.Type);
            Assert.AreEqual("exhausted", message.Title);
            Assert.AreEqual("body", message.Body);
            Assert.AreEqual("research-image", message.DisplayImagePath);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreateMessages_UprisingStartedOnCorePlanet_NotifiesBothFactions(
            bool hasInstigator
        )
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            target.BeginUprising();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.UprisingStarted,
                        MessageType.PopularSupport,
                        "started:{faction}:{system}",
                        "body:{faction}:{system}",
                        imagePaths: FactionImages()
                    ),
                },
                new PlanetUprisingStartedResult
                {
                    Planet = target,
                    InstigatorFaction = hasInstigator ? alliance : null,
                }
            );

            Assert.AreEqual(2, deliveries.Count);
            Assert.AreEqual("started:Empire:Yavin", FirstMessageFor(deliveries, empire).Title);
            Assert.AreEqual("started:Empire:Yavin", FirstMessageFor(deliveries, alliance).Title);
        }

        [Test]
        public void CreateMessages_UprisingAlreadyEnded_SkipsStartReport()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            target.BeginUprising();
            PlanetUprisingStartedResult started = new()
            {
                Planet = target,
                InstigatorFaction = alliance,
            };
            target.EndUprising();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.UprisingStarted,
                        MessageType.PopularSupport,
                        "started:{system}",
                        "body:{system}"
                    ),
                },
                started
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_NearUprising_ReturnsControllerPopularSupportReport()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.NearUprising,
                        MessageType.PopularSupport,
                        "{system} Near Uprising",
                        "Unrest has pushed {system} close to uprising.",
                        imagePaths: FactionImages(),
                        voicePaths: new Dictionary<string, string>
                        {
                            { "FNALL1", "alliance-unrest" },
                            { "FNEMP1", "empire-unrest" },
                        }
                    ),
                },
                new PlanetNearUprisingResult { Planet = target }
            );

            Assert.AreEqual(1, deliveries.Count);
            Assert.AreEqual(empire, deliveries[0].Recipient);
            Assert.AreNotEqual(alliance, deliveries[0].Recipient);
            Assert.AreEqual(MessageType.PopularSupport, AsMessage(deliveries[0]).Type);
            Assert.AreEqual("Yavin Near Uprising", AsMessage(deliveries[0]).Title);
            Assert.AreEqual(
                "Unrest has pushed Yavin close to uprising.",
                AsMessage(deliveries[0]).Body
            );
            Assert.AreEqual("empire-image", AsMessage(deliveries[0]).DisplayImagePath);
            Assert.AreEqual("empire-unrest", AsMessage(deliveries[0]).BackgroundAudioPath);
            Assert.AreEqual(
                AdvisorNotificationType.NegativePopularSupport,
                deliveries[0].NotificationType
            );
            Assert.AreEqual(target.InstanceID, AsMessage(deliveries[0]).EventLocationInstanceID);
        }

        [Test]
        public void CreateMessages_UprisingEnded_UsesControllerImage()
        {
            (GameRoot game, _, Faction empire, _, Planet target) = BuildTwoFactionMessageScene();

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.UprisingEnded,
                            MessageType.PopularSupport,
                            "ended:{faction}:{system}",
                            "body:{faction}:{system}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new PlanetUprisingEndedResult { Planet = target }
                ),
                empire
            );

            Assert.AreEqual(MessageType.PopularSupport, message.Type);
            Assert.AreEqual("ended:Empire:Yavin", message.Title);
            Assert.AreEqual("body:Empire:Yavin", message.Body);
            Assert.AreEqual("empire-image", message.DisplayImagePath);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void CreateMessages_UprisingEndedOnCorePlanet_NotifiesBothFactions(
            bool allianceControlsPlanet,
            bool opponentKnowsPlanet
        )
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Faction controller = allianceControlsPlanet ? alliance : empire;
            Faction opponent = allianceControlsPlanet ? empire : alliance;
            target.OwnerInstanceID = controller.InstanceID;
            if (opponentKnowsPlanet)
                target.AddVisitor(opponent.InstanceID);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.UprisingEnded,
                        MessageType.PopularSupport,
                        "ended:{faction}:{system}",
                        "body:{faction}:{system}",
                        imagePaths: FactionImages(),
                        voicePaths: new Dictionary<string, string>
                        {
                            { alliance.InstanceID, "alliance-audio" },
                            { empire.InstanceID, "empire-audio" },
                        }
                    ),
                },
                new PlanetUprisingEndedResult { Planet = target, Faction = controller }
            );

            Assert.AreEqual(2, deliveries.Count);
            MessageDelivery friendly = deliveries.Single(item => item.Recipient == controller);
            Assert.AreEqual(
                AdvisorNotificationType.PositivePopularSupport,
                friendly.NotificationType
            );
            MessageDelivery enemy = deliveries.Single(item => item.Recipient == opponent);
            Assert.AreEqual(AdvisorNotificationType.NegativePopularSupport, enemy.NotificationType);
            Assert.AreEqual($"ended:{controller.DisplayName}:Yavin", enemy.Message.Title);
            Assert.AreEqual($"body:{controller.DisplayName}:Yavin", enemy.Message.Body);
            Assert.AreEqual(FactionImages()[controller.InstanceID], enemy.Message.DisplayImagePath);
            Assert.AreEqual(
                allianceControlsPlanet ? "empire-audio" : "alliance-audio",
                enemy.Message.BackgroundAudioPath
            );
            Assert.AreEqual(target.InstanceID, enemy.Message.EventLocationInstanceID);
            Assert.AreEqual(target.InstanceID, enemy.Message.NavigationTargetInstanceID);
        }

        [TestCase(MessageResultType.UprisingStarted, false, false, false, 1)]
        [TestCase(MessageResultType.UprisingStarted, true, false, false, 1)]
        [TestCase(MessageResultType.UprisingStarted, true, true, true, 1)]
        [TestCase(MessageResultType.UprisingStarted, true, true, false, 2)]
        [TestCase(MessageResultType.UprisingEnded, false, false, false, 1)]
        [TestCase(MessageResultType.UprisingEnded, true, false, false, 1)]
        [TestCase(MessageResultType.UprisingEnded, true, true, true, 1)]
        [TestCase(MessageResultType.UprisingEnded, true, true, false, 2)]
        public void CreateMessages_UprisingOnOuterRimPlanet_OnlyNotifiesCurrentObservers(
            MessageResultType type,
            bool hasFleet,
            bool hasShip,
            bool moving,
            int expectedReports
        )
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            target.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            target.AddVisitor(alliance.InstanceID);
            if (type == MessageResultType.UprisingStarted)
                target.BeginUprising();

            if (hasFleet)
            {
                Fleet fleet = new()
                {
                    InstanceID = "observing-fleet",
                    OwnerInstanceID = alliance.InstanceID,
                    Movement = moving ? new MovementState() : null,
                };
                game.AttachNode(fleet, target);
                if (hasShip)
                    game.AttachNode(
                        new CapitalShip
                        {
                            InstanceID = "observing-ship",
                            OwnerInstanceID = alliance.InstanceID,
                            ManufacturingStatus = ManufacturingStatus.Complete,
                        },
                        fleet
                    );
            }

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        type,
                        MessageType.PopularSupport,
                        "uprising:{system}",
                        "body:{system}"
                    ),
                },
                type == MessageResultType.UprisingStarted
                    ? new PlanetUprisingStartedResult
                    {
                        Planet = target,
                        InstigatorFaction = alliance,
                    }
                    : new PlanetUprisingEndedResult { Planet = target, Faction = empire }
            );

            Assert.AreEqual(expectedReports, deliveries.Count);
            Assert.AreEqual(1, deliveries.Count(item => item.Recipient == empire));
            Assert.AreEqual(
                expectedReports - 1,
                deliveries.Count(item => item.Recipient == alliance)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreateMessages_UprisingEndedWithoutController_ReturnsNoReports(
            bool hasFormerOwner
        )
        {
            (GameRoot game, _, Faction empire, _, Planet target) = BuildTwoFactionMessageScene();
            target.OwnerInstanceID = null;

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.UprisingEnded,
                        MessageType.PopularSupport,
                        "ended:{system}",
                        "body:{system}"
                    ),
                },
                new PlanetUprisingEndedResult
                {
                    Planet = target,
                    Faction = hasFormerOwner ? empire : null,
                }
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_UprisingEndedWithOwnershipChange_SuppressesJoinedCauseMessage()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            target.OwnerInstanceID = alliance.InstanceID;
            IReadOnlyList<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.UprisingEnded,
                        MessageType.PopularSupport,
                        "uprising ended:{system}",
                        "ended:{faction}:{system}",
                        imagePaths: FactionImages()
                    ),
                    Definition(
                        MessageResultType.PlanetJoinedBySupport,
                        MessageType.PopularSupport,
                        "joined:{system}",
                        "joined:{faction}:{system}",
                        imagePaths: FactionImages()
                    ),
                },
                new PlanetOwnershipChangedResult
                {
                    Planet = target,
                    PreviousOwner = empire,
                    NewOwner = alliance,
                    Reason = PlanetOwnershipChangeReason.GarrisonRemoved,
                },
                new PlanetUprisingEndedResult { Planet = target, Faction = alliance }
            );

            Message message = FirstMessageFor(deliveries, alliance);
            Assert.AreEqual(2, deliveries.Count);
            Assert.IsTrue(
                deliveries.All(item => item.Message.ResultType == MessageResultType.UprisingEnded)
            );
            Assert.AreEqual("uprising ended:Yavin", message.Title);
            Assert.AreEqual("ended:Alliance:Yavin", message.Body);
        }

        [TestCase(PlanetOwnershipChangeReason.PopularSupport)]
        [TestCase(PlanetOwnershipChangeReason.GarrisonRemoved)]
        public void CreateMessages_PoliticalOwnershipChange_ReportsNewOwner(
            PlanetOwnershipChangeReason reason
        )
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            target.OwnerInstanceID = null;

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.PlanetJoinedBySupport,
                            MessageType.PopularSupport,
                            "{system} joins",
                            "support:{system}:{faction}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new PlanetOwnershipChangedResult
                    {
                        Planet = target,
                        PreviousOwner = null,
                        NewOwner = alliance,
                        Reason = reason,
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.PopularSupport, message.Type);
            Assert.AreEqual("Yavin joins", message.Title);
            Assert.AreEqual("support:Yavin:Alliance", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_PlanetJoinedEnemyBySupport_ReportsPreviousOwner()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.PlanetJoinedBySupport,
                            MessageType.PopularSupport,
                            "{system} joins",
                            "support:{system}:{faction}",
                            imagePaths: FactionImages()
                        ),
                        Definition(
                            MessageResultType.PlanetJoinedEnemyBySupport,
                            MessageType.PopularSupport,
                            "{system} joins enemy",
                            "dissent:{system}:{faction}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new PlanetOwnershipChangedResult
                    {
                        Planet = target,
                        PreviousOwner = empire,
                        NewOwner = alliance,
                        Reason = PlanetOwnershipChangeReason.PopularSupport,
                    }
                ),
                empire
            );

            Assert.AreEqual(MessageType.PopularSupport, message.Type);
            Assert.AreEqual("Yavin joins enemy", message.Title);
            Assert.AreEqual("dissent:Yavin:Alliance", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_PlanetJoinedEnemyBySupport_ReportsObserver()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.PlanetJoinedBySupport,
                            MessageType.PopularSupport,
                            "{system} joins",
                            "support:{system}:{faction}",
                            imagePaths: FactionImages()
                        ),
                        Definition(
                            MessageResultType.PlanetJoinedEnemyBySupport,
                            MessageType.PopularSupport,
                            "{system} joins enemy",
                            "dissent:{system}:{faction}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new PlanetOwnershipChangedResult
                    {
                        Planet = target,
                        PreviousOwner = null,
                        NewOwner = empire,
                        Reason = PlanetOwnershipChangeReason.PopularSupport,
                        ObserverFactionInstanceIDs = new List<string>
                        {
                            alliance.InstanceID,
                            empire.InstanceID,
                        },
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.PopularSupport, message.Type);
            Assert.AreEqual("Yavin joins enemy", message.Title);
            Assert.AreEqual("dissent:Yavin:Empire", message.Body);
            Assert.AreEqual("empire-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_PlanetDeclaredNeutralityBySupport_ReportsPreviousOwner()
        {
            (GameRoot game, _, Faction empire, _, Planet target) = BuildTwoFactionMessageScene();

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.PlanetDeclaredNeutralityBySupport,
                            MessageType.PopularSupport,
                            "{system} neutral",
                            "neutral:{system}:{faction}",
                            imagePath: "support-image",
                            voicePath: "neutral-audio"
                        ),
                    },
                    new PlanetOwnershipChangedResult
                    {
                        Planet = target,
                        PreviousOwner = empire,
                        NewOwner = null,
                        Reason = PlanetOwnershipChangeReason.PopularSupport,
                    }
                ),
                empire
            );

            Assert.AreEqual(MessageType.PopularSupport, message.Type);
            Assert.AreEqual("Yavin neutral", message.Title);
            Assert.AreEqual("neutral:Yavin:Empire", message.Body);
            Assert.AreEqual("support-image", message.DisplayImagePath);
            Assert.AreEqual("neutral-audio", message.BackgroundAudioPath);
            Assert.AreEqual(AdvisorNotificationType.None, DeliveryFor(message).NotificationType);
        }

        [Test]
        public void CreateMessages_PlanetNeutralityObservedByOpponent_UsesNoAdvisorNotification()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.PlanetDeclaredNeutralityBySupport,
                        MessageType.PopularSupport,
                        "{system} neutral",
                        "neutral:{system}:{faction}"
                    ),
                },
                new PlanetOwnershipChangedResult
                {
                    Planet = target,
                    PreviousOwner = empire,
                    NewOwner = null,
                    Reason = PlanetOwnershipChangeReason.PopularSupport,
                    ObserverFactionInstanceIDs = new List<string> { alliance.InstanceID },
                }
            );

            MessageDelivery delivery = FirstDeliveryFor(deliveries, alliance);

            Assert.AreEqual(AdvisorNotificationType.None, delivery.NotificationType);
        }

        [Test]
        public void CreateMessages_ObservedPlanetNeutralityWithoutSupportReason_ReportsObserver()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.PlanetDeclaredNeutralityBySupport,
                            MessageType.PopularSupport,
                            "{system} neutral",
                            "neutral:{system}:{faction}"
                        ),
                    },
                    new PlanetOwnershipChangedResult
                    {
                        Planet = target,
                        PreviousOwner = empire,
                        NewOwner = null,
                        ObserverFactionInstanceIDs = new List<string> { alliance.InstanceID },
                    }
                ),
                alliance
            );

            Assert.AreEqual("Yavin neutral", message.Title);
            Assert.AreEqual("neutral:Yavin:Empire", message.Body);
        }

        [Test]
        public void CreateMessages_UncolonizedPlanetLosesOwnership_DoesNotReportNeutrality()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            target.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            target.IsColonized = false;
            target.OwnerInstanceID = null;

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.PlanetDeclaredNeutralityBySupport,
                        MessageType.PopularSupport,
                        "{system} neutral",
                        "neutral:{system}:{faction}"
                    ),
                },
                new PlanetOwnershipChangedResult
                {
                    Planet = target,
                    PreviousOwner = empire,
                    NewOwner = null,
                    ObserverFactionInstanceIDs = new List<string>
                    {
                        alliance.InstanceID,
                        empire.InstanceID,
                    },
                }
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_PlanetOwnershipChangeWithoutSupportReason_DoesNotReportJoin()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            target.OwnerInstanceID = null;

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.PlanetJoinedBySupport,
                        MessageType.PopularSupport,
                        "{system} joins",
                        "support:{system}:{faction}"
                    ),
                },
                new PlanetOwnershipChangedResult
                {
                    Planet = target,
                    PreviousOwner = null,
                    NewOwner = alliance,
                }
            );

            Assert.IsEmpty(deliveries);
        }

        [TestCase(true)]
        [TestCase(false)]
        [Category("RequiresMedia")]
        public void CreateMessages_AllianceTakesCoruscant_ReportsCapture(bool wasNeutral)
        {
            var (game, alliance, empire, capital, _) = BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                TestContent.Data.MessageDefinitions,
                new PlanetOwnershipChangedResult
                {
                    Planet = capital,
                    PreviousOwner = wasNeutral ? null : empire,
                    NewOwner = alliance,
                }
            );

            Assert.That(
                deliveries.Count(delivery =>
                    delivery.Recipient == alliance
                    && delivery.Message.ResultType == MessageResultType.PlanetCaptured
                ),
                Is.EqualTo(1)
            );
        }

        [Test]
        public void CreateMessages_SelectedStrategicPlanetCapture_ReportsToBothFactions()
        {
            (GameRoot game, Faction alliance, Faction empire, Planet coruscant, _) =
                BuildTwoFactionMessageScene();
            MessageDefinition definition = Definition(
                MessageResultType.PlanetCaptured,
                MessageType.Mission,
                "captured:{system}",
                "{newFaction} seized {system} from {previousFaction}",
                imagePaths: FactionImages()
            );
            definition.PlanetInstanceID = coruscant.InstanceID;
            definition.PreviousOwnerInstanceID = empire.InstanceID;
            definition.NewOwnerInstanceID = alliance.InstanceID;

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[] { definition },
                new PlanetOwnershipChangedResult
                {
                    Planet = coruscant,
                    PreviousOwner = empire,
                    NewOwner = alliance,
                }
            );

            Assert.AreEqual("captured:Coruscant", FirstMessageFor(deliveries, alliance).Title);
            Assert.AreEqual(
                "Alliance seized Coruscant from Empire",
                FirstMessageFor(deliveries, empire).Body
            );
        }

        [Test]
        public void CreateMessages_SelectedHeadquartersLoss_ReportsToBothFactions()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Building headquarters = new Building
            {
                InstanceID = "ALLIANCE_HQ",
                DisplayName = "Alliance Headquarters",
                OwnerInstanceID = alliance.InstanceID,
            };
            MessageDefinition definition = Definition(
                MessageResultType.HeadquartersDestroyed,
                MessageType.Mission,
                "headquarters destroyed",
                "{attacker} destroyed the {defender} headquarters at {system}"
            );
            definition.FactionInstanceID = alliance.InstanceID;

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[] { definition },
                new HeadquartersDestroyedResult
                {
                    Headquarters = headquarters,
                    Planet = target,
                    Defender = alliance,
                    Attacker = empire,
                }
            );

            Assert.AreEqual(
                "Empire destroyed the Alliance headquarters at Yavin",
                FirstMessageFor(deliveries, alliance).Body
            );
            Assert.AreEqual("headquarters destroyed", FirstMessageFor(deliveries, empire).Title);
        }

        [Test]
        public void CreateMessages_BlockadeStarted_UsesTargetImageForBlockaderReport()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            Fleet fleet = new Fleet
            {
                DisplayName = "Fleet 1",
                OwnerInstanceID = alliance.InstanceID,
            };

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.BlockadeInitiated,
                            MessageType.Fleet,
                            "initiated:{faction}:{target}:{fleet}:{system}",
                            "body:{faction}:{target}:{fleet}:{system}",
                            imagePaths: FactionImages()
                        ),
                        Definition(
                            MessageResultType.BlockadeDetected,
                            MessageType.Fleet,
                            "detected:{faction}:{fleet}:{system}",
                            "body:{faction}:{fleet}:{system}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new BlockadeChangedResult
                    {
                        Planet = target,
                        BlockadingFleet = fleet,
                        Blockaded = true,
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Fleet, message.Type);
            Assert.AreEqual("initiated:Alliance:Empire:Fleet 1:Yavin", message.Title);
            Assert.AreEqual("empire-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_NeutralPlanetBlockade_DoesNotCreateMessages()
        {
            (GameRoot game, Faction alliance, _, _, Planet target) = BuildTwoFactionMessageScene();
            target.OwnerInstanceID = null;
            Fleet fleet = new Fleet { OwnerInstanceID = alliance.InstanceID };

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.BlockadeInitiated,
                        MessageType.Fleet,
                        "initiated",
                        "initiated",
                        imagePaths: FactionImages()
                    ),
                    Definition(
                        MessageResultType.BlockadeDetected,
                        MessageType.Fleet,
                        "detected",
                        "detected",
                        imagePaths: FactionImages()
                    ),
                },
                new BlockadeChangedResult
                {
                    Planet = target,
                    BlockadingFleet = fleet,
                    Blockaded = true,
                }
            );

            Assert.IsEmpty(deliveries);
        }

        [Test]
        public void CreateMessages_EvacuationLosses_JoinsLostUnitNames()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();

            Message message = FirstMessageFor(
                CreateMessages(
                    game,
                    new[]
                    {
                        Definition(
                            MessageResultType.EvacuationLosses,
                            MessageType.Fleet,
                            "losses:{system}",
                            "body:{units}",
                            imagePaths: FactionImages()
                        ),
                    },
                    new EvacuationLossesResult
                    {
                        Faction = alliance,
                        Location = origin,
                        LostShips = { new CapitalShip { DisplayName = "Nebulon-B Frigate" } },
                        LostStarfighters = { new Starfighter { DisplayName = "X-wing Squadron" } },
                        LostRegiments = { new Regiment { DisplayName = "Infantry Regiment" } },
                    }
                ),
                alliance
            );

            Assert.AreEqual(MessageType.Fleet, message.Type);
            Assert.AreEqual("losses:Coruscant", message.Title);
            Assert.AreEqual(
                "body:Nebulon-B Frigate\nX-wing Squadron\nInfantry Regiment",
                message.Body
            );
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_MaintenanceAutoscrap_ReportsDestroyedObject()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Building shipyard = new Building
            {
                DisplayName = "Shipyard",
                OwnerInstanceID = alliance.InstanceID,
            };
            Regiment regiment = new Regiment
            {
                DisplayName = "Infantry Regiment",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(shipyard, origin);
            game.AttachNode(regiment, origin);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.MaintenanceAutoscrap,
                        MessageType.Resource,
                        "maintenance:{item}:{system}",
                        "body:{items}:{system}",
                        imagePaths: FactionImages()
                    ),
                },
                new GameObjectAutoscrappedResult { DestroyedObject = shipyard, Context = origin },
                new GameObjectAutoscrappedResult { DestroyedObject = regiment, Context = origin }
            );
            Message message = FirstMessageFor(deliveries, alliance);

            Assert.AreEqual(1, deliveries.Count);
            Assert.AreEqual(MessageType.Resource, message.Type);
            Assert.AreEqual("maintenance:Shipyard:Coruscant", message.Title);
            Assert.AreEqual("body:Shipyard\nInfantry Regiment:Coruscant", message.Body);
            Assert.AreEqual("alliance-image", message.DisplayImagePath);
        }

        [Test]
        public void CreateMessages_MaintenanceAutoscrapAtDifferentSystems_UsesSeparateReports()
        {
            (GameRoot game, Faction alliance, Planet origin, _) = BuildMessageScene();
            Planet second = new Planet
            {
                InstanceID = "second",
                DisplayName = "Corellia",
                OwnerInstanceID = alliance.InstanceID,
                EnergyCapacity = 10,
            };
            game.AttachNode(second, origin.GetParent());
            Building firstShipyard = new Building
            {
                DisplayName = "First Shipyard",
                OwnerInstanceID = alliance.InstanceID,
            };
            Building secondShipyard = new Building
            {
                DisplayName = "Second Shipyard",
                OwnerInstanceID = alliance.InstanceID,
            };
            game.AttachNode(firstShipyard, origin);
            game.AttachNode(secondShipyard, second);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[]
                {
                    Definition(
                        MessageResultType.MaintenanceAutoscrap,
                        MessageType.Resource,
                        "maintenance:{system}",
                        "body:{items}"
                    ),
                },
                new GameObjectAutoscrappedResult
                {
                    DestroyedObject = firstShipyard,
                    Context = origin,
                },
                new GameObjectAutoscrappedResult
                {
                    DestroyedObject = secondShipyard,
                    Context = second,
                }
            );

            Assert.AreEqual(2, deliveries.Count);
            CollectionAssert.AreEquivalent(
                new[] { "maintenance:Coruscant", "maintenance:Corellia" },
                deliveries.Select(delivery => AsMessage(delivery).Title)
            );
        }

        [Test]
        public void CreateMessages_SpaceBattle_UsesWinnerPerspective()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                SpaceBattleDefinitions(),
                new SpaceCombatResult
                {
                    AttackerFleet = new Fleet { OwnerInstanceID = alliance.InstanceID },
                    DefenderFleet = new Fleet { OwnerInstanceID = empire.InstanceID },
                    Planet = target,
                    Winner = SpaceCombatResult.BattleOutcome.Attacker,
                }
            );

            Assert.AreEqual(
                "victory:Alliance:Empire:Yavin",
                FirstMessageFor(deliveries, alliance).Title
            );
            Assert.AreEqual(
                "defeat:Empire:Alliance:Yavin",
                FirstMessageFor(deliveries, empire).Title
            );
            Assert.AreEqual(
                "alliance-victory-image",
                FirstMessageFor(deliveries, alliance).DisplayImagePath
            );
            Assert.AreEqual(
                "empire-defeat-image",
                FirstMessageFor(deliveries, empire).DisplayImagePath
            );
        }

        [Test]
        public void CreateMessages_SpaceBattle_RendersRecordedFleetOutcomes()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                SpaceBattleOutcomeDefinitions(),
                new SpaceCombatResult
                {
                    AttackerFleet = new Fleet { OwnerInstanceID = alliance.InstanceID },
                    DefenderFleet = new Fleet { OwnerInstanceID = empire.InstanceID },
                    AttackerOwnerInstanceID = alliance.InstanceID,
                    DefenderOwnerInstanceID = empire.InstanceID,
                    Planet = target,
                    Winner = SpaceCombatResult.BattleOutcome.Attacker,
                    AttackerOutcome = SpaceCombatResult.SideOutcome.Active,
                    DefenderOutcome = SpaceCombatResult.SideOutcome.Destroyed,
                }
            );

            Assert.AreEqual("Active|Destroyed||", FirstMessageFor(deliveries, alliance).Body);
            Assert.AreEqual("Destroyed|Active||", FirstMessageFor(deliveries, empire).Body);
        }

        [Test]
        public void CreateMessages_SpaceBattle_RetainsDetachedCompletedOutcome()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "attacker-ship",
                DisplayName = "Test Cruiser",
                OwnerInstanceID = alliance.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                BattleResultImagePath = "battle-result-cruiser",
            };
            CombatUnitSnapshot snapshot = new CombatUnitSnapshot(ship) { Damaged = true };

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                SpaceBattleDefinitions(),
                new SpaceCombatResult
                {
                    AttackerOwnerInstanceID = alliance.InstanceID,
                    DefenderOwnerInstanceID = empire.InstanceID,
                    Planet = target,
                    Winner = SpaceCombatResult.BattleOutcome.Attacker,
                    AttackerOutcome = SpaceCombatResult.SideOutcome.Active,
                    DefenderOutcome = SpaceCombatResult.SideOutcome.Destroyed,
                    AttackingUnits = { snapshot },
                }
            );

            CombatReport report = FirstMessageFor(deliveries, alliance) as CombatReport;

            Assert.IsNotNull(report);
            Assert.AreEqual(CombatReportType.SpaceBattle, report.CombatType);
            Assert.AreEqual(target.InstanceID, report.PlanetInstanceID);
            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Attacker, report.Winner);
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Destroyed, report.DefenderOutcome);
            Assert.AreEqual("Test Cruiser", report.AttackingUnits.Single().DisplayName);
            Assert.AreEqual(
                "battle-result-cruiser",
                report.AttackingUnits.Single().ResultImagePath
            );
            Assert.IsTrue(report.AttackingUnits.Single().Damaged);
        }

        [Test]
        public void CreateMessages_SpaceBattle_RendersRecordedRetreatDestination()
        {
            (GameRoot game, Faction alliance, Faction empire, Planet retreat, Planet target) =
                BuildTwoFactionMessageScene();
            Fleet attacker = new Fleet { OwnerInstanceID = alliance.InstanceID };
            Fleet defender = new Fleet { OwnerInstanceID = empire.InstanceID };
            game.AttachNode(attacker, retreat);
            game.AttachNode(defender, target);

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                SpaceBattleOutcomeDefinitions(),
                new SpaceCombatResult
                {
                    AttackerFleet = attacker,
                    DefenderFleet = defender,
                    AttackerOwnerInstanceID = alliance.InstanceID,
                    DefenderOwnerInstanceID = empire.InstanceID,
                    Planet = target,
                    Winner = SpaceCombatResult.BattleOutcome.Defender,
                    AttackerOutcome = SpaceCombatResult.SideOutcome.Withdrawn,
                    DefenderOutcome = SpaceCombatResult.SideOutcome.Active,
                    AttackerRetreatPlanetInstanceID = retreat.InstanceID,
                }
            );

            Assert.AreEqual(
                "Withdrawn|Active|Coruscant|",
                FirstMessageFor(deliveries, alliance).Body
            );
            Assert.AreEqual(
                "Active|Withdrawn||Coruscant",
                FirstMessageFor(deliveries, empire).Body
            );
        }

        [Test]
        public void CreateMessages_SpaceBattleWithPlanetaryStarfighters_DeliversToDefender()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            game.AttachNode(
                new Starfighter
                {
                    InstanceID = "planetary-defender",
                    OwnerInstanceID = empire.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    CurrentSquadronSize = 12,
                },
                target
            );

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                SpaceBattleDefinitions(),
                new SpaceCombatResult
                {
                    AttackerFleet = new Fleet { OwnerInstanceID = alliance.InstanceID },
                    AttackerOwnerInstanceID = alliance.InstanceID,
                    DefenderOwnerInstanceID = empire.InstanceID,
                    Planet = target,
                    Winner = SpaceCombatResult.BattleOutcome.Attacker,
                }
            );

            Assert.AreEqual(
                "victory:Alliance:Empire:Yavin",
                FirstMessageFor(deliveries, alliance).Title
            );
            Assert.AreEqual(
                "defeat:Empire:Alliance:Yavin",
                FirstMessageFor(deliveries, empire).Title
            );
        }

        [Test]
        public void CreateMessages_Bombardment_UsesOwnershipAndLossSelectors()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                BombardmentDefinitions(),
                new BombardmentResult
                {
                    AttackingFaction = alliance,
                    AttackerOwnerInstanceID = alliance.InstanceID,
                    DefenderOwnerInstanceID = empire.InstanceID,
                    Planet = target,
                    DestroyedBuildings = { new Building { DisplayName = "Shield Generator" } },
                }
            );
            Message message = FirstMessageFor(deliveries, alliance);
            Message defendingMessage = FirstMessageFor(deliveries, empire);

            Assert.AreEqual(MessageType.Conflict, message.Type);
            Assert.AreEqual(MessageResultType.Bombardment, message.ResultType);
            Assert.AreEqual("owned-target:Alliance:Empire:Yavin", message.Title);
            Assert.AreEqual("target-losses-image", message.DisplayImagePath);
            Assert.AreEqual(AdvisorNotificationType.None, DeliveryFor(message).NotificationType);
            Assert.AreEqual(
                AdvisorNotificationType.Bombardment,
                DeliveryFor(defendingMessage).NotificationType
            );
            CombatReport report = defendingMessage as CombatReport;
            Assert.AreEqual(CombatReportType.Bombardment, report.CombatType);
            Assert.AreEqual(target.InstanceID, report.PlanetInstanceID);
            Assert.AreEqual(alliance.InstanceID, report.AttackerOwnerInstanceID);
            Assert.AreEqual(empire.InstanceID, report.DefenderOwnerInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreateMessages_DestroyedPlanet_UsesPlanetDestructionDefinition(
            bool releaseControl
        )
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();
            if (releaseControl)
            {
                target.IsDestroyed = true;
                game.NeutralizeDestroyedPlanet(target);
            }
            MessageDefinition generic = Definition(
                MessageResultType.Bombardment,
                MessageType.Conflict,
                "generic",
                "generic",
                outcome: MessageResultOutcome.TargetLosses,
                planetOwnership: MessagePlanetOwnership.Owned
            );
            MessageDefinition planetDestroyed = Definition(
                MessageResultType.Bombardment,
                MessageType.Conflict,
                "{system} Destroyed!",
                "The Death Star has destroyed the {target} system {system}.",
                outcome: MessageResultOutcome.TargetLosses,
                planetOwnership: MessagePlanetOwnership.Owned,
                planetDestroyed: true
            );

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                new[] { generic, planetDestroyed },
                new BombardmentResult
                {
                    AttackingFaction = alliance,
                    AttackerOwnerInstanceID = alliance.InstanceID,
                    DefenderOwnerInstanceID = empire.InstanceID,
                    Planet = target,
                    PlanetDestroyed = true,
                }
            );

            foreach (Faction recipient in new[] { alliance, empire })
            {
                Message message = FirstMessageFor(deliveries, recipient);
                Assert.AreEqual("Yavin Destroyed!", message.Title);
                Assert.AreEqual(
                    "The Death Star has destroyed the Empire system Yavin.",
                    message.Body
                );
                Assert.AreEqual(empire.InstanceID, ((CombatReport)message).DefenderOwnerInstanceID);
            }
        }

        [Test]
        public void CreateMessages_PlanetaryAssault_UsesOwnershipAndOutcomeSelectors()
        {
            (GameRoot game, Faction alliance, Faction empire, _, Planet target) =
                BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                AssaultDefinitions(),
                new PlanetaryAssaultResult
                {
                    AttackingFaction = alliance,
                    AttackerOwnerInstanceID = alliance.InstanceID,
                    DefenderOwnerInstanceID = empire.InstanceID,
                    Planet = target,
                    Success = false,
                }
            );
            Message attackerMessage = FirstMessageFor(deliveries, alliance);
            Message defenderMessage = FirstMessageFor(deliveries, empire);

            Assert.AreEqual(MessageType.Conflict, defenderMessage.Type);
            Assert.AreEqual(MessageResultType.PlanetaryAssault, defenderMessage.ResultType);
            Assert.AreEqual("owned-failed:Alliance:Empire:Yavin", defenderMessage.Title);
            Assert.AreEqual("alliance-image", defenderMessage.DisplayImagePath);
            Assert.AreEqual(
                AdvisorNotificationType.None,
                DeliveryFor(attackerMessage).NotificationType
            );
            Assert.AreEqual(
                AdvisorNotificationType.PlanetaryAssault,
                DeliveryFor(defenderMessage).NotificationType
            );
            CombatReport report = defenderMessage as CombatReport;
            Assert.AreEqual(CombatReportType.PlanetaryAssault, report.CombatType);
            Assert.AreEqual(target.InstanceID, report.PlanetInstanceID);
            Assert.AreEqual(alliance.InstanceID, report.AttackerOwnerInstanceID);
            Assert.AreEqual(empire.InstanceID, report.DefenderOwnerInstanceID);
            Assert.IsFalse(report.Success);
        }

        [Test]
        public void CreateMessages_InvalidPlanetaryCombatResults_DoNotCreateMessages()
        {
            (GameRoot game, _, _, _, Planet target) = BuildTwoFactionMessageScene();

            List<MessageDelivery> deliveries = CreateMessages(
                game,
                BombardmentDefinitions().Concat(AssaultDefinitions()).ToArray(),
                new BombardmentResult { Planet = target },
                new BombardmentResult(),
                new PlanetaryAssaultResult { Planet = target },
                new PlanetaryAssaultResult()
            );

            Assert.IsEmpty(deliveries);
        }

        /// <summary>
        /// Creates messages.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="definitions">The definitions.</param>
        /// <param name="results">The results.</param>
        /// <returns>The created messages.</returns>
        private static List<MessageDelivery> CreateMessages(
            GameRoot game,
            MessageDefinition[] definitions,
            params GameResult[] results
        )
        {
            MessageFactory factory = new MessageFactory(definitions);
            List<MessageDelivery> deliveries = factory.CreateMessages(results, game);
            foreach (MessageDelivery delivery in deliveries)
                _deliveriesByMessage[AsMessage(delivery)] = delivery;
            return deliveries;
        }

        /// <summary>
        /// Executes first message for.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="faction">The faction.</param>
        /// <returns>The result of first message for.</returns>
        private static Message FirstMessageFor(
            IEnumerable<MessageDelivery> deliveries,
            Faction faction
        )
        {
            return AsMessage(deliveries.First(delivery => delivery.Recipient == faction));
        }

        /// <summary>
        /// Executes first delivery for.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="faction">The faction.</param>
        /// <returns>The result of first delivery for.</returns>
        private static MessageDelivery FirstDeliveryFor(
            IEnumerable<MessageDelivery> deliveries,
            Faction faction
        ) => deliveries.First(delivery => delivery.Recipient == faction);

        /// <summary>
        /// Executes delivery for.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <returns>The result of delivery for.</returns>
        private static MessageDelivery DeliveryFor(Message message) =>
            _deliveriesByMessage[message];

        /// <summary>
        /// Materializes each prepared delivery once through the production factory.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The result of as message.</returns>
        private static Message AsMessage(MessageDelivery request)
        {
            if (_messagesByDelivery.TryGetValue(request, out Message existing))
                return existing;

            Message message = new MessageFactory(null).CreateMessage(request);
            _messagesByDelivery.Add(request, message);
            return message;
        }

        /// <summary>
        /// Executes definition.
        /// </summary>
        /// <param name="resultType">The result type.</param>
        /// <param name="messageType">The message type.</param>
        /// <param name="titleTemplate">The title template.</param>
        /// <param name="bodyTemplate">The body template.</param>
        /// <param name="imagePath">The image path.</param>
        /// <param name="outcome">The outcome.</param>
        /// <param name="planetOwnership">The planet ownership.</param>
        /// <param name="buildingType">The building type.</param>
        /// <param name="manufacturingType">The manufacturing type.</param>
        /// <param name="researchDiscipline">The research discipline.</param>
        /// <param name="missionTypeId">The mission type id.</param>
        /// <param name="missionCompletionReason">The mission completion reason.</param>
        /// <param name="imageKey">The image key.</param>
        /// <param name="voicePath">The voice path.</param>
        /// <param name="imagePaths">The image paths.</param>
        /// <param name="voicePaths">The voice paths.</param>
        /// <param name="showSubjectImage">Whether show subject image.</param>
        /// <param name="planetDestroyed">Whether planet destroyed.</param>
        /// <param name="personnelReturningTemplate">The returning-personnel template.</param>
        /// <param name="personnelLostTemplate">The lost-personnel template.</param>
        /// <param name="targetJoinedTemplate">The joined-faction target template.</param>
        /// <param name="targetNeutralTemplate">The neutral-target template.</param>
        /// <param name="unattributedSubject">The subject used when no officer reports.</param>
        /// <param name="unattributedBody">The body used when no officer reports.</param>
        /// <returns>The result of definition.</returns>
        private static MessageDefinition Definition(
            MessageResultType resultType,
            MessageType messageType,
            string titleTemplate,
            string bodyTemplate,
            string imagePath = null,
            MessageResultOutcome outcome = MessageResultOutcome.None,
            MessagePlanetOwnership planetOwnership = MessagePlanetOwnership.None,
            BuildingType buildingType = BuildingType.None,
            ManufacturingType manufacturingType = ManufacturingType.None,
            ResearchDiscipline? researchDiscipline = null,
            string missionTypeId = null,
            MissionCompletionReason missionCompletionReason = MissionCompletionReason.None,
            string imageKey = null,
            string voicePath = null,
            Dictionary<string, string> imagePaths = null,
            Dictionary<string, string> voicePaths = null,
            bool showSubjectImage = false,
            bool planetDestroyed = false,
            string personnelReturningTemplate = null,
            string personnelLostTemplate = null,
            string targetJoinedTemplate = null,
            string targetNeutralTemplate = null,
            string unattributedSubject = null,
            string unattributedBody = null
        )
        {
            MessageDefinition definition = new MessageDefinition
            {
                ResultType = resultType,
                MessageType = messageType,
                Outcome = outcome,
                PlanetOwnership = planetOwnership,
                MissionTypeID = missionTypeId,
                MissionCompletionReason = missionCompletionReason,
                BuildingType = buildingType,
                ManufacturingType = manufacturingType,
                Subject = titleTemplate,
                Body = bodyTemplate,
                UnattributedSubject = unattributedSubject,
                UnattributedBody = unattributedBody,
                PersonnelReturningTemplate = personnelReturningTemplate,
                PersonnelLostTemplate = personnelLostTemplate,
                TargetJoinedTemplate = targetJoinedTemplate,
                TargetNeutralTemplate = targetNeutralTemplate,
                ShowSubjectImage = showSubjectImage,
                BackgroundImage =
                    string.IsNullOrWhiteSpace(imageKey) && string.IsNullOrWhiteSpace(imagePath)
                        ? null
                        : new MessageBackgroundImage { Key = imageKey, Path = imagePath },
                ImagePaths = imagePaths ?? new Dictionary<string, string>(),
                BackgroundAudioPath = voicePath,
                BackgroundAudioPaths = voicePaths ?? new Dictionary<string, string>(),
                PlanetDestroyed = planetDestroyed,
            };

            if (researchDiscipline.HasValue)
                definition.ResearchDiscipline = researchDiscipline.Value;

            return definition;
        }

        /// <summary>
        /// Executes space battle definitions.
        /// </summary>
        /// <returns>The result of space battle definitions.</returns>
        private static MessageDefinition[] SpaceBattleDefinitions()
        {
            return new[]
            {
                Definition(
                    MessageResultType.SpaceBattle,
                    MessageType.Conflict,
                    "victory:{faction}:{opponent}:{system}",
                    "body:{faction}:{opponent}:{system}",
                    imagePaths: new Dictionary<string, string>
                    {
                        { "FNALL1", "alliance-victory-image" },
                        { "FNEMP1", "empire-victory-image" },
                    },
                    outcome: MessageResultOutcome.Victory
                ),
                Definition(
                    MessageResultType.SpaceBattle,
                    MessageType.Conflict,
                    "defeat:{faction}:{opponent}:{system}",
                    "body:{faction}:{opponent}:{system}",
                    imagePaths: new Dictionary<string, string>
                    {
                        { "FNALL1", "alliance-defeat-image" },
                        { "FNEMP1", "empire-defeat-image" },
                    },
                    outcome: MessageResultOutcome.Defeat
                ),
                Definition(
                    MessageResultType.SpaceBattle,
                    MessageType.Conflict,
                    "draw:{faction}:{opponent}:{system}",
                    "body:{faction}:{opponent}:{system}",
                    imagePaths: FactionImages(),
                    outcome: MessageResultOutcome.Stalemate
                ),
            };
        }

        /// <summary>
        /// Executes space battle outcome definitions.
        /// </summary>
        /// <returns>The result of space battle outcome definitions.</returns>
        private static MessageDefinition[] SpaceBattleOutcomeDefinitions()
        {
            MessageDefinition[] definitions = SpaceBattleDefinitions();
            foreach (MessageDefinition definition in definitions)
                definition.Body =
                    "{factionOutcome}|{opponentOutcome}|{retreatSystem}|{opponentRetreatSystem}";
            return definitions;
        }

        /// <summary>
        /// Executes smuggling definitions.
        /// </summary>
        /// <returns>The result of smuggling definitions.</returns>
        private static MessageDefinition[] SmugglingDefinitions()
        {
            Dictionary<string, string> voices = new Dictionary<string, string>
            {
                { "FNALL1", "alliance-smuggling-voice" },
                { "FNEMP1", "empire-smuggling-voice" },
            };
            return new[]
            {
                Definition(
                    MessageResultType.SmugglingLosses,
                    MessageType.Resource,
                    "Smuggling Losses",
                    "Dissention among the population has allowed smugglers to begin operations on {system}.  As a result, valuable resources are being lost.",
                    voicePaths: voices
                ),
                Definition(
                    MessageResultType.SmugglingLossesEnded,
                    MessageType.Resource,
                    "Smuggling Losses End",
                    "Increasing support on {system} has put an end to the smuggling losses there."
                ),
                Definition(
                    MessageResultType.SmugglingBenefits,
                    MessageType.Resource,
                    "Smuggling Benefits",
                    "Smugglers from {system} are providing us with additional resources.",
                    voicePaths: voices
                ),
                Definition(
                    MessageResultType.SmugglingBenefitsEnded,
                    MessageType.Resource,
                    "Smuggling Benefits End",
                    "Popular opinion on {system} has caused smugglers from that system to withdraw their support."
                ),
            };
        }

        /// <summary>
        /// Executes bombardment definitions.
        /// </summary>
        /// <returns>The result of bombardment definitions.</returns>
        private static MessageDefinition[] BombardmentDefinitions()
        {
            return new[]
            {
                Definition(
                    MessageResultType.Bombardment,
                    MessageType.Conflict,
                    "owned-none:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    DefaultImage("no-losses-image"),
                    outcome: MessageResultOutcome.NoLosses,
                    planetOwnership: MessagePlanetOwnership.Owned
                ),
                Definition(
                    MessageResultType.Bombardment,
                    MessageType.Conflict,
                    "owned-target:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    DefaultImage("target-losses-image"),
                    outcome: MessageResultOutcome.TargetLosses,
                    planetOwnership: MessagePlanetOwnership.Owned
                ),
                Definition(
                    MessageResultType.Bombardment,
                    MessageType.Conflict,
                    "owned-attacker:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    DefaultImage("attacker-losses-image"),
                    outcome: MessageResultOutcome.AttackerLosses,
                    planetOwnership: MessagePlanetOwnership.Owned
                ),
                Definition(
                    MessageResultType.Bombardment,
                    MessageType.Conflict,
                    "neutral-none:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    DefaultImage("no-losses-image"),
                    outcome: MessageResultOutcome.NoLosses,
                    planetOwnership: MessagePlanetOwnership.Neutral
                ),
                Definition(
                    MessageResultType.Bombardment,
                    MessageType.Conflict,
                    "neutral-target:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    DefaultImage("target-losses-image"),
                    outcome: MessageResultOutcome.TargetLosses,
                    planetOwnership: MessagePlanetOwnership.Neutral
                ),
                Definition(
                    MessageResultType.Bombardment,
                    MessageType.Conflict,
                    "neutral-attacker:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    DefaultImage("attacker-losses-image"),
                    outcome: MessageResultOutcome.AttackerLosses,
                    planetOwnership: MessagePlanetOwnership.Neutral
                ),
            };
        }

        /// <summary>
        /// Executes assault definitions.
        /// </summary>
        /// <returns>The result of assault definitions.</returns>
        private static MessageDefinition[] AssaultDefinitions()
        {
            return new[]
            {
                Definition(
                    MessageResultType.PlanetaryAssault,
                    MessageType.Conflict,
                    "owned-success:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    imagePaths: FactionImages(),
                    outcome: MessageResultOutcome.Success,
                    planetOwnership: MessagePlanetOwnership.Owned
                ),
                Definition(
                    MessageResultType.PlanetaryAssault,
                    MessageType.Conflict,
                    "owned-failed:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    imagePaths: FactionImages(),
                    outcome: MessageResultOutcome.Failed,
                    planetOwnership: MessagePlanetOwnership.Owned
                ),
                Definition(
                    MessageResultType.PlanetaryAssault,
                    MessageType.Conflict,
                    "neutral-success:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    imagePaths: FactionImages(),
                    outcome: MessageResultOutcome.Success,
                    planetOwnership: MessagePlanetOwnership.Neutral
                ),
                Definition(
                    MessageResultType.PlanetaryAssault,
                    MessageType.Conflict,
                    "neutral-failed:{faction}:{target}:{system}",
                    "body:{faction}:{target}:{system}",
                    imagePaths: FactionImages(),
                    outcome: MessageResultOutcome.Failed,
                    planetOwnership: MessagePlanetOwnership.Neutral
                ),
            };
        }

        /// <summary>
        /// Executes faction images.
        /// </summary>
        /// <returns>The result of faction images.</returns>
        private static Dictionary<string, string> FactionImages()
        {
            return new Dictionary<string, string>
            {
                { "FNALL1", "alliance-image" },
                { "FNEMP1", "empire-image" },
            };
        }

        /// <summary>
        /// Executes default image.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <returns>The result of default image.</returns>
        private static string DefaultImage(string path)
        {
            return path;
        }

        /// <summary>
        /// Builds message scene.
        /// </summary>
        /// <returns>The constructed message scene.</returns>
        private static (
            GameRoot game,
            Faction alliance,
            Planet origin,
            Planet destination
        ) BuildMessageScene()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            game.GetFactions().Add(alliance);
            PlanetSector sector = new PlanetSector { InstanceID = "CORE", DisplayName = "Core" };
            game.AttachNode(sector, game.Galaxy);
            Planet origin = new Planet
            {
                InstanceID = "CORUSCANT",
                DisplayName = "Coruscant",
                OwnerInstanceID = alliance.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            Planet destination = new Planet
            {
                InstanceID = "YAVIN",
                DisplayName = "Yavin",
                OwnerInstanceID = alliance.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(destination, sector);

            return (game, alliance, origin, destination);
        }

        /// <summary>
        /// Creates an abduction report using the content pack's authored message definitions.
        /// </summary>
        /// <param name="officerReports">Whether a main officer personally reports the outcome.</param>
        /// <param name="targetKilled">Whether the target or an unrelated officer was killed.</param>
        /// <param name="outcome">The mission's gameplay outcome.</param>
        /// <returns>The abduction report delivered to the mission owner.</returns>
        private static Message CreateAbductionReport(
            bool officerReports,
            bool targetKilled,
            MissionOutcome outcome = MissionOutcome.Success
        )
        {
            (GameRoot game, Faction alliance, Faction empire, Planet origin, Planet target) =
                BuildTwoFactionMessageScene();
            target.DisplayName = "Drall";
            Officer targetOfficer = new Officer
            {
                DisplayName = "Ackbar",
                InstanceID = "target-officer",
                OwnerInstanceID = empire.InstanceID,
                IsKilled = targetKilled,
            };
            Mission mission = new AbductionMission
            {
                DisplayName = "Abduction",
                OwnerInstanceID = alliance.InstanceID,
                TargetOfficerInstanceID = targetOfficer.InstanceID,
            };
            IMissionParticipant participant = officerReports
                ? new Officer
                {
                    DisplayName = "Leia",
                    InstanceID = "reporter",
                    OwnerInstanceID = alliance.InstanceID,
                    IsMain = true,
                }
                : new SpecialForces
                {
                    DisplayName = "Commandos",
                    InstanceID = "reporter",
                    OwnerInstanceID = alliance.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
            game.AttachNode(targetOfficer, target);
            game.AttachNode(mission, target);
            game.AttachNode((ISceneNode)participant, origin);
            if (targetKilled)
                game.DetachNode(targetOfficer);

            return FirstMessageFor(
                CreateMessages(
                    game,
                    AbductionDefinitions(),
                    new MissionCompletedResult
                    {
                        Mission = mission,
                        MissionName = "Abduction",
                        Participants = new List<IMissionParticipant> { participant },
                        Outcome = outcome,
                        ReturnDestination = origin,
                    },
                    new OfficerKilledResult
                    {
                        TargetOfficer = targetKilled
                            ? targetOfficer
                            : new Officer
                            {
                                DisplayName = "Another officer",
                                InstanceID = "another-officer",
                                OwnerInstanceID = empire.InstanceID,
                                IsKilled = true,
                            },
                        Context = target,
                    }
                ),
                alliance
            );
        }

        /// <summary>
        /// Creates the complete set of report selectors exercised by the abduction scenarios.
        /// </summary>
        /// <returns>Self-contained abduction report definitions.</returns>
        private static MessageDefinition[] AbductionDefinitions()
        {
            const string returning = "Personnel are returning to {destination}.";
            return new[]
            {
                Definition(
                    MessageResultType.MissionReport,
                    MessageType.Mission,
                    "{participant} Mission Report",
                    "My mission to abduct {officer} from {system} was a success. {abduction_result}\n{personnel_status}",
                    outcome: MessageResultOutcome.Success,
                    missionTypeId: AbductionMission.MissionTypeID,
                    personnelReturningTemplate: returning,
                    unattributedSubject: "Abduction Mission Report",
                    unattributedBody: "The mission to abduct {officer} from {system} succeeded. {abduction_result}\n{personnel_status}"
                ),
                Definition(
                    MessageResultType.MissionReport,
                    MessageType.Mission,
                    "{participant} Mission Report",
                    "{officer} was killed during my abduction attempt at {system}.\n{personnel_status}",
                    outcome: MessageResultOutcome.TargetKilled,
                    missionTypeId: AbductionMission.MissionTypeID,
                    personnelReturningTemplate: returning,
                    unattributedSubject: "Abduction Mission Report",
                    unattributedBody: "{officer} was killed during the abduction attempt at {system}.\n{personnel_status}"
                ),
                Definition(
                    MessageResultType.MissionReport,
                    MessageType.Mission,
                    "{participant} Mission Report",
                    "My mission to abduct {officer} from {system} failed. {personnel_status}",
                    outcome: MessageResultOutcome.Failed,
                    missionTypeId: AbductionMission.MissionTypeID,
                    personnelReturningTemplate: returning,
                    unattributedSubject: "Abduction Mission Report",
                    unattributedBody: "The mission to abduct {officer} from {system} failed.\n{personnel_status}"
                ),
                Definition(
                    MessageResultType.MissionReport,
                    MessageType.Mission,
                    "{participant} Mission Foiled",
                    "My {mission} mission to {system} has been foiled by opposing forces.  {personnel_status}",
                    outcome: MessageResultOutcome.Foiled,
                    personnelReturningTemplate: returning,
                    unattributedSubject: "{mission} Mission Foiled",
                    unattributedBody: "The {mission} mission to {system} has been foiled by opposing forces.  {personnel_status}"
                ),
            };
        }

        /// <summary>
        /// Builds two faction message scene.
        /// </summary>
        /// <returns>The constructed two faction message scene.</returns>
        private static (
            GameRoot game,
            Faction alliance,
            Faction empire,
            Planet origin,
            Planet target
        ) BuildTwoFactionMessageScene()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);
            PlanetSector sector = new PlanetSector { InstanceID = "CORE", DisplayName = "Core" };
            game.AttachNode(sector, game.Galaxy);
            Planet origin = new Planet
            {
                InstanceID = "CORUSCANT",
                DisplayName = "Coruscant",
                OwnerInstanceID = alliance.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            Planet target = new Planet
            {
                InstanceID = "YAVIN",
                DisplayName = "Yavin",
                OwnerInstanceID = empire.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(target, sector);

            return (game, alliance, empire, origin, target);
        }
    }
}
