using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Gameplay.Scripting;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;
using UnityEngine;

namespace Rebellion.Tests.Gameplay.Scripting
{
    [TestFixture]
    public class GameActionCommandsTests
    {
        private GameRoot _game;

        /// <summary>
        /// Creates a fresh game for each scripting case.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
        }

        [Test]
        public void Execute_AddOfficerWithModDataOnTemplate_StartsWithNoRuntimeValues()
        {
            GameRoot game = BuildGame(out _, out _);
            AddOfficerAction arrival = Arrival("pilot", "p1");
            ModData data = new("patrol");
            data.Set(arrival.Officer, "origin", "home");

            new GameActionCommands(game, game.Random).Execute(new[] { arrival }, null);

            Officer officer = game.GetSceneNodeByInstanceID<Officer>("pilot");
            Assert.That(data.TryGet(officer, "origin", out _), Is.False);
        }

        [Test]
        public void TryExecuteActions_PresentationActions_PublishesOneOrderedBatch()
        {
            GameActionCommands commands = new(_game, _game.Random);
            List<IReadOnlyList<GameResult>> batches = new();
            commands.ResultsProduced += batches.Add;
            PlayVideoAction[] actions =
            {
                new() { Path = "first.mp4" },
                new() { Path = "second.mp4" },
            };

            Assert.IsTrue(commands.TryExecuteActions(actions, null));

            CollectionAssert.AreEqual(
                actions.Select(action => action.Path),
                batches
                    .Single()
                    .OfType<VideoPlaybackRequestedResult>()
                    .Select(result => result.Path)
            );
        }

        [Test]
        public void Execute_ImmediateCondition_SeesInitializedOfficer()
        {
            GameRoot game = BuildGame(out _, out _);
            AddOfficerAction arrival = Arrival("pilot", "p1");
            arrival.Officer.IsKnownJedi = true;
            arrival.Officer.JediLevel = 50;
            IfAction check = new()
            {
                Conditionals = { new IsForceSensitiveConditional { OfficerInstanceID = "pilot" } },
                Actions =
                {
                    new SetEventVariableAction { Key = "seen", Operand = 1 },
                },
            };
            new GameActionCommands(game, game.Random).Execute(
                new GameAction[] { arrival, check },
                null
            );
            Assert.That(game.EventRuntime.GetVariable("seen"), Is.EqualTo(1));
        }

        [Test]
        public void Execute_NestedArrivalThenDuplicate_RollsBackWholeGroupAndAllowsRetry()
        {
            GameRoot game = BuildGame(out _, out _);
            GameActionCommands commands = new(game, game.Random);
            AddOfficerAction first = Arrival("first", "p1");
            IfAction branch = new() { Actions = { first } };
            long before = game.RandomIndex;
            commands.Execute(new GameAction[] { branch, first }, null);
            Assert.That(game.RegisteredOfficers, Is.Empty);
            Assert.That(game.RandomIndex, Is.EqualTo(before));
            commands.Execute(new[] { first }, null);
            Assert.That(game.RegisteredOfficers.Single().InstanceID, Is.EqualTo("first"));
            Assert.That(game.RandomIndex, Is.GreaterThan(before));
        }

        [Test]
        public void Execute_StandaloneArrival_DoesNotLeaveCheckpointOpen()
        {
            GameRoot game = BuildGame(out _, out _);
            Arrival("first", "p1").Execute(game);
            new GameActionCommands(game, game.Random).Execute(
                new[] { Arrival("second", "p1") },
                null
            );
            Assert.That(game.RegisteredOfficers.Count, Is.EqualTo(2));
        }

        [Test]
        public void Execute_RejectedOfficerGroup_PreservesRosterAndRandomIndex()
        {
            GameRoot game = BuildGame(out _, out _);
            GameActionCommands commands = new(game, game.Random);
            AddOfficerAction[] group = { Arrival("first", "p1"), Arrival("second", "p2") };
            game.Random.NextDouble();
            long before = game.RandomIndex;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                commands.Execute(group, null);
                Assert.That(game.GetSceneNodeByInstanceID<Officer>("first", true), Is.Null);
                Assert.That(game.GetSceneNodeByInstanceID<Officer>("second", true), Is.Null);
                Assert.That(game.RandomIndex, Is.EqualTo(before));
            }

            group[1].PlanetInstanceID = "p1";
            commands.Execute(group, null);
            Assert.That(game.GetSceneNodeByInstanceID<Officer>("first"), Is.Not.Null);
            Assert.That(game.GetSceneNodeByInstanceID<Officer>("second"), Is.Not.Null);
            Assert.That(game.RandomIndex, Is.GreaterThan(before));
            GameRoot control = BuildGame(out _, out _);
            control.Random = new Rebellion.Util.Random.SystemRandomProvider(
                game.Summary.Seed,
                before
            );
            new GameActionCommands(control, control.Random).Execute(group, null);
            Assert.That(game.Random.NextDouble(), Is.EqualTo(control.Random.NextDouble()));
        }

        [Test]
        public void Execute_MissingHeadquarters_UsesSameColonyAfterSceneRebuild()
        {
            GameRoot game = BuildGame(out Planet first, out Planet second);
            game.ChangeOwnership(second, "empire");
            game.ChangeOwnership(first, "rebels");
            game.ChangeOwnership(first, "empire");
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(game)
            );
            restored.SetConfig(TestConfig.Create());
            restored.RebuildSceneState();
            foreach (GameRoot campaign in new[] { game, restored })
            {
                new GameActionCommands(campaign, campaign.Random).Execute(
                    new[] { Arrival("pilot", null) },
                    null
                );
                Officer pilot = campaign.GetSceneNodeByInstanceID<Officer>("pilot");
                Assert.That(pilot.GetParent().InstanceID, Is.EqualTo(first.InstanceID));
            }
        }

        /// <summary>
        /// Creates an arrival that rolls a starting diplomacy rating.
        /// </summary>
        /// <param name="id">The test officer's identity.</param>
        /// <param name="planet">The destination ID, or null to use headquarters.</param>
        /// <returns>The configured arrival action.</returns>
        private static AddOfficerAction Arrival(string id, string planet) =>
            new()
            {
                PlanetInstanceID = planet,
                Officer = new Officer
                {
                    InstanceID = id,
                    TypeID = id,
                    OwnerInstanceID = "empire",
                    DiplomacyVariance = 75,
                },
            };

        [Test]
        public void Execute_AddOfficerFromXml_CreatesUniqueOfficerOnOwnedPlanet()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            GameEvent definition = SerializationHelper.Deserialize<GameEvent>(
                "<GameEvent><Actions><AddOfficer PlanetInstanceID='p1'><Officer>"
                    + "<InstanceID>agent</InstanceID><TypeID>OFF1</TypeID><DisplayName>Agent</DisplayName>"
                    + "<OwnerInstanceID>empire</OwnerInstanceID><IsKnownJedi>true</IsKnownJedi>"
                    + "<JediLevel>50</JediLevel></Officer></AddOfficer></Actions></GameEvent>"
            );
            Officer template = ((AddOfficerAction)definition.Actions.Single()).Officer;
            GameEvaluationContext context = new("arrival", sourceEventInstanceID: "arrival");
            new GameActionCommands(game, game.Random).Execute(definition.Actions, context);

            Officer officer = game.GetSceneNodeByInstanceID<Officer>("agent");
            Assert.That(officer, Is.Not.Null.And.Not.SameAs(template));
            Assert.That(officer.GetParent(), Is.SameAs(planet));
            Assert.That(officer.ForceRank, Is.EqualTo(50));
            Assert.That(game.GetUnrecruitedOfficers(), Is.Empty);
        }

        [Test]
        public void Execute_CreateOffMapLocationFromXml_RegistersLocationOutsideGalaxy()
        {
            const string xml =
                "<GameEvent><Actions>"
                + "<CreateOffMapLocation InstanceID=\"SAFEHOUSE\" DisplayName=\"Safehouse\" />"
                + "</Actions></GameEvent>";
            GameEvent gameEvent = SerializationHelper.Deserialize<GameEvent>(xml);

            gameEvent.Actions.Single().Execute(_game);

            OffMapLocation location = _game.GetSceneNodeByInstanceID<OffMapLocation>("SAFEHOUSE");
            Assert.That(location?.GetDisplayName(), Is.EqualTo("Safehouse"));
            Assert.That(_game.GetSceneNodesByType<OffMapLocation>(), Is.Empty);
        }

        [Test]
        public void Execute_PlayVideo_RecordsOrderedPresentationRequest()
        {
            PlayVideoAction action = new PlayVideoAction { Path = "Story/duel-victory.mp4" };

            VideoPlaybackRequestedResult result = new GameActionCommands(_game, _game.Random)
                .Execute(new[] { action }, null)
                .OfType<VideoPlaybackRequestedResult>()
                .Single();

            Assert.That(result.Path, Is.EqualTo("Story/duel-victory.mp4"));
            Assert.That(result.Tick, Is.EqualTo(_game.CurrentTick));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void Execute_PlayVideoWithoutPath_ThrowsInvalidOperationException(string path)
        {
            PlayVideoAction action = new PlayVideoAction { Path = path };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                action.Execute(_game)
            );

            Assert.That(exception.Message, Is.EqualTo("PlayVideo requires a non-empty Path."));
        }

        [Test]
        public void Execute_CreateOffMapLocationWithPlanetID_RejectsDuplicate()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            CreateOffMapLocationAction action = new CreateOffMapLocationAction
            {
                InstanceID = planet.InstanceID,
                DisplayName = "Safehouse",
            };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                action.Execute(game)
            );

            StringAssert.Contains("duplicate node", exception.Message);
            Assert.That(
                game.GetSceneNodeByInstanceID<Planet>(planet.InstanceID),
                Is.SameAs(planet)
            );
        }

        [Test]
        public void Execute_PlaceUnitsInactiveExistingUnit_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildGame(out Planet destination, out _);
            Officer officer = new Officer
            {
                InstanceID = "inactive-officer",
                OwnerInstanceID = "empire",
                IsEnabled = false,
            };
            game.AttachNode(officer, destination);
            PlaceUnitsAction action = new PlaceUnitsAction
            {
                UnitInstanceID = officer.InstanceID,
                DestinationInstanceID = destination.InstanceID,
            };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                action.Execute(game)
            );

            StringAssert.Contains("requires existing units to be active", exception.Message);
        }

        [Test]
        public void Execute_ChangeOwnerWithPlanetsAndUnits_RejectsAmbiguousRequest()
        {
            GameRoot game = BuildGame(out _, out _);
            ChangeOwnerAction action = new ChangeOwnerAction
            {
                FactionInstanceID = "rebels",
                Planets = new List<GameSelector> { new SelectPlanets() },
                Units = new List<GameSelector> { new SelectOfficers() },
            };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                action.Execute(game)
            );

            StringAssert.Contains("exactly one", exception.Message);
        }

        [Test]
        public void Execute_SetNodeStateInactive_DisablesOfficerWithoutDetachingIt()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            game.AttachNode(officer, rebelPlanet);

            new SetNodeStateAction
            {
                InstanceID = officer.InstanceID,
                State = SceneNodeState.Inactive,
            }.Execute(game);

            Assert.AreSame(rebelPlanet, officer.GetParent());
            Assert.IsFalse(officer.IsActive());
        }

        [Test]
        public void Execute_SetNodeStateInactiveMissionParticipant_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            DiplomacyMission mission = new DiplomacyMission
            {
                InstanceID = "mission",
                OwnerInstanceID = "rebels",
                LocationInstanceID = rebelPlanet.InstanceID,
            };
            game.AttachNode(officer, rebelPlanet);
            game.AttachNode(mission, rebelPlanet);
            game.MoveNode(officer, mission);
            mission.Initiate(100);

            TestDelegate execute = () =>
                new SetNodeStateAction
                {
                    InstanceID = officer.InstanceID,
                    State = SceneNodeState.Inactive,
                }.Execute(game);

            Assert.Throws<InvalidOperationException>(execute);
            Assert.AreSame(mission, officer.GetParent());
            Assert.IsTrue(officer.IsActive());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Execute_SetNodeStateOnMission_WithdrawsOfficerAndReevaluatesTeam(
            bool hasTeammate
        )
        {
            GameRoot game = BuildGame(out _, out Planet planet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            Officer teammate = EntityFactory.CreateOfficer("teammate", "rebels");
            StubMission mission = new("rebels", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.AttachNode(officer, mission);
            if (hasTeammate)
                game.AttachNode(teammate, mission);
            mission.Initiate(10);

            CreateMissionActionCommands(game)
                .Execute(
                    new[]
                    {
                        new SetNodeStateAction
                        {
                            InstanceID = officer.InstanceID,
                            State = SceneNodeState.Inactive,
                        },
                    },
                    evaluation: null
                );

            Assert.IsFalse(officer.IsActive());
            Assert.AreSame(planet, officer.GetParent());
            if (hasTeammate)
            {
                Assert.AreSame(planet, mission.GetParent());
                Assert.AreSame(mission, teammate.GetParent());
                Assert.IsNull(mission.GetAbortReason(game));
            }
            else
            {
                Assert.IsNull(mission.GetParent());
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Execute_SetCaptureStatusThenDeactivate_PreservesRemainingMissionTeam(
            bool isColonized
        )
        {
            GameRoot game = BuildGame(out _, out Planet planet);
            planet.IsColonized = isColonized;
            if (!isColonized)
                game.ChangeOwnership(planet, null);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            Officer teammate = EntityFactory.CreateOfficer("teammate", "rebels");
            StubMission mission = new("rebels", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.AttachNode(officer, mission);
            game.AttachNode(teammate, mission);
            mission.Initiate(10);

            CreateMissionActionCommands(game)
                .Execute(
                    new GameAction[]
                    {
                        new SetCaptureStatusAction
                        {
                            OfficerInstanceID = officer.InstanceID,
                            CaptorFactionInstanceID = "empire",
                            IsCaptured = true,
                            CanEscape = false,
                        },
                        new SetNodeStateAction
                        {
                            InstanceID = officer.InstanceID,
                            State = SceneNodeState.Inactive,
                        },
                    },
                    evaluation: null
                );

            Assert.IsTrue(officer.IsCaptured);
            Assert.IsFalse(officer.IsActive());
            Assert.AreSame(planet, officer.GetParent());
            Assert.AreSame(mission, teammate.GetParent());
            Assert.IsFalse(teammate.IsCaptured);
            Assert.IsNull(mission.GetAbortReason(game));
        }

        [Test]
        public void Execute_SetNodeStateAtHostileMission_ReturnsOfficerToValidLocation()
        {
            GameRoot game = BuildGame(out Planet target, out Planet origin);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            officer.MissionReturnParentInstanceID = origin.InstanceID;
            officer.MissionReturnLocationInstanceID = origin.InstanceID;
            StubMission mission = new("rebels", target.InstanceID);
            game.AttachNode(mission, target);
            game.AttachNode(officer, mission);
            mission.Initiate(10);

            CreateMissionActionCommands(game)
                .Execute(
                    new GameAction[]
                    {
                        new SetNodeStateAction
                        {
                            InstanceID = officer.InstanceID,
                            State = SceneNodeState.Inactive,
                        },
                        new SetNodeStateAction
                        {
                            InstanceID = officer.InstanceID,
                            State = SceneNodeState.Active,
                        },
                    },
                    evaluation: null
                );

            Assert.IsTrue(officer.IsActive());
            Assert.AreSame(origin, officer.GetParent());
            Assert.IsNull(mission.GetParent());
        }

        [Test]
        public void Execute_SetNodeStateSelector_DisablesEveryMatchingOfficer()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer first = EntityFactory.CreateOfficer("first", "rebels");
            Officer second = EntityFactory.CreateOfficer("second", "rebels");
            game.AttachNode(first, rebelPlanet);
            game.AttachNode(second, rebelPlanet);

            new SetNodeStateAction
            {
                State = SceneNodeState.Inactive,
                Selectors = new List<GameSelector>
                {
                    new SelectOfficers { PlanetInstanceID = rebelPlanet.InstanceID },
                },
            }.Execute(game);

            Assert.IsFalse(first.IsActive());
            Assert.IsFalse(second.IsActive());
        }

        [Test]
        public void Execute_SetNodeStateActive_EnablesOfficerAtExistingParent()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            game.AttachNode(officer, rebelPlanet);
            officer.IsEnabled = false;

            List<GameResult> results = new SetNodeStateAction
            {
                InstanceID = officer.InstanceID,
                State = SceneNodeState.Active,
            }.Execute(game);

            SceneNodeActivationChangedResult activation = results
                .OfType<SceneNodeActivationChangedResult>()
                .Single();
            Assert.AreSame(officer, activation.Node);
            Assert.IsTrue(activation.IsActive);
            Assert.AreSame(rebelPlanet, officer.GetParent());
            Assert.IsTrue(officer.IsActive());
        }

        [Test]
        public void Execute_SetNodeStatePlanet_DisablesNonMovableNode()
        {
            GameRoot game = BuildGame(out _, out Planet planet);

            new SetNodeStateAction
            {
                InstanceID = planet.InstanceID,
                State = SceneNodeState.Inactive,
            }.Execute(game);

            Assert.IsFalse(planet.IsActive());
        }

        [Test]
        public void Execute_SetNodeStateInactiveOfficerSelector_EnablesMatchingOfficer()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            officer.IsCaptured = true;
            game.AttachNode(officer, rebelPlanet);
            officer.IsEnabled = false;
            SetNodeStateAction action = new SetNodeStateAction
            {
                State = SceneNodeState.Active,
                Selectors = new List<GameSelector>
                {
                    new SelectOfficers
                    {
                        PlanetInstanceID = rebelPlanet.InstanceID,
                        IsCaptured = true,
                        IncludeInactive = true,
                    },
                },
            };

            action.Execute(game);

            Assert.AreSame(rebelPlanet, officer.GetParent());
            Assert.IsTrue(officer.IsActive());
        }

        [Test]
        public void Execute_RevealToFactionSelectedOfficer_EmitsConcreteObservation()
        {
            GameRoot game = BuildGame(out Planet empirePlanet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            game.AttachNode(officer, empirePlanet);
            RevealToFactionAction action = new RevealToFactionAction
            {
                FactionInstanceID = "rebels",
                Targets = new List<GameSelector>
                {
                    new SelectOfficers { InstanceID = officer.InstanceID },
                },
            };
            GameEvaluationContext context = new GameEvaluationContext(
                "INFORMANTS",
                sourceEventInstanceID: "INFORMANTS",
                sourceKind: "Event"
            );

            List<GameResult> results = action.Execute(game, game.Random, context);

            IntelligenceRevealedResult intelligence = results
                .OfType<IntelligenceRevealedResult>()
                .Single();
            Assert.AreEqual("rebels", intelligence.Recipient.InstanceID);
            CollectionAssert.AreEqual(new[] { officer }, intelligence.Observations);
        }

        [Test]
        public void Execute_RevealToFactionPlanetCategory_EmitsCategoryObservation()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            RevealToFactionAction action = new RevealToFactionAction
            {
                FactionInstanceID = "rebels",
                PlanetInstanceID = planet.InstanceID,
                Category = PlanetIntelligenceCategory.PlanetResources,
                IncludeDescendants = false,
            };

            List<GameResult> results = action.Execute(game);

            IntelligenceRevealedResult intelligence = results
                .OfType<IntelligenceRevealedResult>()
                .Single();
            Assert.AreEqual("rebels", intelligence.Recipient.InstanceID);
            Assert.AreSame(planet, intelligence.Observations.Single());
            Assert.AreEqual(PlanetIntelligenceCategory.PlanetResources, intelligence.Category);
            Assert.IsFalse(intelligence.IncludeDescendants);
        }

        [Test]
        public void Execute_SendMessageRecipientOmitted_ThrowsException()
        {
            GameRoot game = BuildGame(out _, out _);
            SendMessageAction action = new SendMessageAction();

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                action.Execute(game)
            );

            Assert.AreEqual(
                "SendMessage requires a recipient faction instance ID or binding.",
                exception.Message
            );
        }

        [Test]
        public void Execute_SendMessageBoundRecipientAndSubjects_ResolvesTriggerReferences()
        {
            GameRoot game = BuildGame(out Planet empirePlanet, out Planet rebelPlanet);
            Officer first = EntityFactory.CreateOfficer("first", "rebels");
            first.DisplayName = "First officer";
            Officer second = EntityFactory.CreateOfficer("second", "empire");
            second.DisplayName = "Second officer";
            game.AttachNode(first, rebelPlanet);
            game.AttachNode(second, empirePlanet);
            DuelCompletedTrigger trigger = new()
            {
                Bindings = new()
                {
                    new GameBinding { Argument = "FirstOfficer", As = "$subject" },
                    new GameBinding { Argument = "SecondOfficer", As = "$related" },
                    new GameBinding
                    {
                        Argument = "SecondOfficerOwnerInstanceID",
                        As = "$recipient",
                    },
                },
            };
            GameEvaluationContext evaluation = new(
                "report",
                new DuelResult { EncounteredOfficer = first, OpposingOfficer = second },
                trigger
            );
            SendMessageAction action = new()
            {
                RecipientFactionBinding = "$recipient",
                SubjectBinding = "$subject",
                RelatedSubjectBinding = "$related",
                Subject = "{subject} encounters {relatedSubject}",
            };

            MessageDeliveredResult delivered = ExecuteMessage(game, action, evaluation);

            Assert.AreEqual("empire", delivered.Recipient.InstanceID);
            Assert.AreEqual("First officer encounters Second officer", delivered.Message.Title);
        }

        [TestCase(false, false, "Opening. Escaped.")]
        [TestCase(false, true, "Opening. Injured.")]
        [TestCase(true, false, "Opening. Captured.")]
        [TestCase(true, true, "Opening. Captured.")]
        public void Execute_SendMessageSectionsFromXml_AppendsOnlyMatchingText(
            bool captured,
            bool injured,
            string expectedBody
        )
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            officer.IsCaptured = captured;
            officer.InjuryPoints = injured ? 10 : 0;
            game.AttachNode(officer, rebelPlanet);
            const string xml =
                "<SendMessage RecipientFactionInstanceID=\"rebels\" SubjectInstanceID=\"officer\">"
                + "<Subject>Report</Subject><Body>Opening.</Body><BodySections>"
                + "<Section><Conditionals><IsCaptured OfficerInstanceID=\"officer\"/></Conditionals><Text> Captured.</Text></Section>"
                + "<Section><Conditionals><Not><IsCaptured OfficerInstanceID=\"officer\"/></Not><IsInjured OfficerInstanceID=\"officer\"/></Conditionals><Text> Injured.</Text></Section>"
                + "<Section><Conditionals><Not><IsCaptured OfficerInstanceID=\"officer\"/><IsInjured OfficerInstanceID=\"officer\"/></Not></Conditionals><Text> Escaped.</Text></Section>"
                + "</BodySections></SendMessage>";
            SendMessageAction action = (SendMessageAction)
                new GameSerializer(typeof(SendMessageAction)).Deserialize(new StringReader(xml));

            MessageDeliveredResult delivered = ExecuteMessage(game, action);

            Assert.AreEqual(expectedBody, delivered.Message.Body);
        }

        [Test]
        public void Execute_SendMessageSeveralMatchingSections_PreservesAuthoredOrder()
        {
            GameRoot game = BuildGame(out _, out _);
            SendMessageAction action = new()
            {
                RecipientFactionInstanceID = "rebels",
                Body = "Opening.",
                BodySections = new()
                {
                    new MessageBodySection { Text = " First." },
                    new MessageBodySection { Text = " Second." },
                },
            };

            MessageDeliveredResult delivered = ExecuteMessage(game, action);

            Assert.AreEqual("Opening. First. Second.", delivered.Message.Body);
        }

        [Test]
        public void Execute_SendMessageMultipleBackgroundSources_ThrowsException()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", rebelPlanet.OwnerInstanceID);
            game.AttachNode(officer, rebelPlanet);
            SendMessageAction action = new SendMessageAction
            {
                RecipientFactionInstanceID = "rebels",
                SubjectInstanceID = officer.InstanceID,
                BackgroundImage = new MessageBackgroundImage
                {
                    Key = "advice",
                    Path = "custom-background",
                },
            };

            Assert.Throws<InvalidOperationException>(() => action.Execute(game));
        }

        [Test]
        public void Execute_SendUnitsValidReferences_DefersMovementUntilActivationCompletes()
        {
            GameRoot game = BuildGame(out Planet destination, out Planet origin);
            Officer officer = EntityFactory.CreateOfficer("traveler", "rebels");
            game.AttachNode(officer, origin);
            SendUnitsAction action = new SendUnitsAction
            {
                UnitInstanceID = officer.InstanceID,
                DestinationInstanceID = destination.InstanceID,
            };

            action.Execute(game);

            Assert.AreSame(origin, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void Execute_SendUnitsIncompatibleSelector_ThrowsPreciseError()
        {
            GameRoot game = BuildGame(out Planet destination, out _);
            SendUnitsAction action = new SendUnitsAction
            {
                DestinationInstanceID = destination.InstanceID,
                Units = new List<GameSelector>
                {
                    new SelectPlanets { InstanceID = destination.InstanceID },
                },
            };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                action.Execute(game)
            );

            StringAssert.Contains("only movable units", exception.Message);
        }

        [Test]
        public void Execute_SetCaptureStatusIncompatibleSelector_ThrowsPreciseError()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            SetCaptureStatusAction action = new SetCaptureStatusAction
            {
                IsCaptured = true,
                CaptorFactionInstanceID = "rebels",
                Selectors = new List<GameSelector>
                {
                    new SelectPlanets { InstanceID = planet.InstanceID },
                },
            };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                action.Execute(game)
            );

            StringAssert.Contains("only officers", exception.Message);
        }

        [Test]
        public void Execute_SetCaptureStatusNormalCapture_AllowsEscape()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", planet.OwnerInstanceID);
            game.AttachNode(officer, planet);
            SetCaptureStatusAction action = new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = true,
                CaptorFactionInstanceID = "empire",
            };

            OfficerCaptureStateResult result = action
                .Execute(game)
                .OfType<OfficerCaptureStateResult>()
                .Single();

            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual("empire", officer.CaptorInstanceID);
            Assert.IsTrue(officer.CanEscape);
            Assert.AreSame(officer, result.TargetOfficer);
        }

        [Test]
        public void Execute_SetCaptureStatusWithInjury_RecordsInjuryBeforeCapture()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", planet.OwnerInstanceID);
            officer.IsMain = true;
            game.AttachNode(officer, planet);
            game.Config.DuelResolution.MinimumInjuryChance = 1;
            game.Config.DuelResolution.InjuryBase = 1;
            SetCaptureStatusAction action = new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = true,
                CaptorFactionInstanceID = "empire",
                RollCaptureInjury = true,
            };

            List<GameResult> results = action.Execute(game, new FixedRandomProvider(new[] { 0.0 }));

            CollectionAssert.AreEqual(
                new[] { typeof(OfficerInjuredResult), typeof(OfficerCaptureStateResult) },
                results.Select(result => result.GetType())
            );
        }

        [Test]
        public void Execute_SetCaptureStatusOfficerInTransit_ReturnsNoResult()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", planet.OwnerInstanceID);
            officer.Movement = TestMovement.Create();
            game.AttachNode(officer, planet);
            SetCaptureStatusAction action = new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = true,
                CaptorFactionInstanceID = "empire",
            };

            List<GameResult> results = action.Execute(game);

            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
            Assert.IsEmpty(results);
        }

        [Test]
        public void Execute_SetCaptureStatusMissionParticipant_RecordsParentAtCapture()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", planet.OwnerInstanceID);
            DiplomacyMission mission = new DiplomacyMission { InstanceID = "mission" };
            game.AttachNode(mission, planet);
            game.AttachNode(officer, mission);
            SetCaptureStatusAction action = new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = true,
                CaptorFactionInstanceID = "empire",
            };

            OfficerCaptureStateResult result = action
                .Execute(game)
                .OfType<OfficerCaptureStateResult>()
                .Single();

            Assert.AreSame(mission, result.ParentAtCapture);
        }

        [Test]
        public void Execute_SetCaptureStatusAuthoredNonEscapingCapture_DisablesEscape()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", planet.OwnerInstanceID);
            game.AttachNode(officer, planet);
            SetCaptureStatusAction action = new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = true,
                CaptorFactionInstanceID = "empire",
                CanEscape = false,
            };

            action.Execute(game);

            Assert.IsFalse(officer.CanEscape);
        }

        [Test]
        public void Execute_SetCaptureStatusRelease_ClearsCaptorAndCaptureOnlyState()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", planet.OwnerInstanceID);
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "empire";
            officer.CanEscape = false;
            officer.NextEscapeAttemptTick = 100;
            game.AttachNode(officer, planet);
            officer.IsEnabled = false;
            SetCaptureStatusAction action = new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = false,
            };

            action.Execute(game);

            Assert.IsFalse(officer.IsCaptured);
            Assert.IsNull(officer.CaptorInstanceID);
            Assert.IsFalse(officer.CanEscape);
            Assert.AreEqual(0, officer.NextEscapeAttemptTick);
        }

        [Test]
        public void Execute_ReleaseFromFactionPrison_PreservesEventThroughArrival()
        {
            GameRoot game = BuildGame(out Planet home, out Planet enemy);
            var officer = EntityFactory.CreateOfficer("prisoner", home.OwnerInstanceID);
            officer.IsCaptured = true;
            officer.CaptorInstanceID = enemy.OwnerInstanceID;
            var prison = game.GetOrCreatePrison(
                game.GetFactionByOwnerInstanceID(enemy.OwnerInstanceID)
            );
            game.AttachNode(officer, prison);
            var action = new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = false,
            };
            var evaluation = new GameEvaluationContext(
                "release",
                sourceEventInstanceID: "release-1"
            );
            using var session = TestGameData.CreateSession(game);

            var results = session
                .GetService<GameActionCommands>()
                .Execute(new[] { action }, evaluation);

            var release = results.OfType<OfficerCaptureStateResult>().Single();
            Assert.AreEqual("release-1", release.SourceEventInstanceID);
            Assert.AreSame(prison, release.Context);
            Assert.AreEqual(enemy.OwnerInstanceID, release.CaptorInstanceID);
            Assert.IsFalse(officer.IsCaptured);
            Assert.AreSame(home, officer.GetParent());
            var arrivals = new MovementTickProcessor(
                session.GetService<MovementCommands>()
            ).ProcessTick(game);
            Assert.AreEqual(
                "release-1",
                arrivals.OfType<UnitArrivedResult>().Single().SourceEventInstanceID
            );
        }

        [Test]
        public void Execute_ReleaseFromStoryLocation_StillRequiresEscort()
        {
            GameRoot game = BuildGame(out Planet home, out _);
            var officer = EntityFactory.CreateOfficer("prisoner", home.OwnerInstanceID);
            officer.IsCaptured = true;
            var location = game.CreateOffMapLocation("story", "Story location");
            game.AttachNode(officer, location);
            var action = new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = false,
            };

            var error = Assert.Throws<InvalidOperationException>(() => action.Execute(game));
            StringAssert.Contains("Off-map captures", error.Message);
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreSame(location, officer.GetParent());
        }

        [Test]
        public void Execute_SetCaptureStatusRecaptureAfterRelease_RestoresDefaultEscapeState()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", planet.OwnerInstanceID);
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "empire";
            officer.CanEscape = false;
            game.AttachNode(officer, planet);
            new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = false,
            }.Execute(game);

            new SetCaptureStatusAction
            {
                OfficerInstanceID = officer.InstanceID,
                IsCaptured = true,
                CaptorFactionInstanceID = "empire",
            }.Execute(game);

            Assert.IsTrue(officer.IsCaptured);
            Assert.IsTrue(officer.CanEscape);
        }

        [Test]
        public void Execute_SetDisplayNameCapitalShip_MarksNameAsAssigned()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Fleet fleet = new Fleet
            {
                InstanceID = "fleet",
                OwnerInstanceID = planet.OwnerInstanceID,
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                DisplayName = "Generic Ship",
                OwnerInstanceID = planet.OwnerInstanceID,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            SetDisplayNameAction action = new SetDisplayNameAction
            {
                TargetInstanceID = ship.InstanceID,
                Name = "Named Ship",
            };

            action.Execute(game);

            Assert.AreEqual("Named Ship", ship.DisplayName);
            Assert.IsTrue(ship.HasAssignedName);
        }

        [Test]
        public void Execute_SetOfficerImagesConfiguredValues_UpdatesOfficer()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer luke = EntityFactory.CreateOfficer("luke", "rebels");
            game.AttachNode(luke, rebelPlanet);
            SetOfficerImagesAction action = new SetOfficerImagesAction
            {
                OfficerInstanceID = luke.InstanceID,
                DisplayImagePath = "jedi-display",
                SmallDisplayImagePath = "jedi-small-display",
                MessageImagePath = "jedi-message",
                EncyclopediaImagePath = "jedi-encyclopedia",
            };

            Assert.IsEmpty(action.Execute(game));

            Assert.AreEqual("jedi-display", luke.DisplayImagePath);
            Assert.AreEqual("jedi-small-display", luke.SmallDisplayImagePath);
            Assert.AreEqual("jedi-message", luke.MessageImagePath);
            Assert.AreEqual("jedi-encyclopedia", luke.EncyclopediaImagePath);
        }

        [Test]
        public void Execute_SetOfficerVoiceSetConfiguredValues_ReplacesSelectedVoicePools()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer luke = EntityFactory.CreateOfficer("luke", "rebels");
            luke.VoiceSet.PersonnelArrivedPaths.Add("old");
            game.AttachNode(luke, rebelPlanet);
            SetOfficerVoiceSetAction action = new SetOfficerVoiceSetAction
            {
                OfficerInstanceID = luke.InstanceID,
                PersonnelArrived = new List<string> { "jedi-arrived" },
            };

            Assert.IsEmpty(action.Execute(game));

            CollectionAssert.AreEqual(
                new[] { "jedi-arrived" },
                luke.VoiceSet.PersonnelArrivedPaths
            );
        }

        [Test]
        public void Execute_IncreaseForceRankPercentOfEffectiveRank_AdjustsForceRating()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer luke = EntityFactory.CreateOfficer("luke", "rebels");
            luke.ForceValue = 40;
            game.AttachNode(luke, rebelPlanet);
            IncreaseForceRankAction action = new IncreaseForceRankAction
            {
                OfficerInstanceID = luke.InstanceID,
                PercentOfEffective = 25,
            };

            List<GameResult> results = action.Execute(game);

            ForceExperienceResult growth = results.OfType<ForceExperienceResult>().Single();
            Assert.AreEqual(40, growth.PreviousForceRank);
            Assert.AreEqual(50, growth.CurrentForceRank);
            Assert.AreEqual(50, luke.ForceValue);
        }

        [TestCase(-32768, 13108)]
        [TestCase(-50, -80)]
        [TestCase(-1, -1)]
        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(32767, -13109)]
        public void Execute_IncreaseForceRankPercentageBoundary_PreservesSignedArithmetic(
            int initialForce,
            int expectedForce
        )
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            officer.ForceValue = initialForce;
            game.AttachNode(officer, rebelPlanet);
            IncreaseForceRankAction action = new IncreaseForceRankAction
            {
                OfficerInstanceID = officer.InstanceID,
                PercentOfEffective = 60,
            };

            List<GameResult> results = action.Execute(game);

            Assert.AreEqual(expectedForce, officer.ForceValue);
            Assert.AreEqual(initialForce == expectedForce ? 0 : 1, results.Count);
        }

        [Test]
        public void Execute_ChangeOfficerRatingAmount_AdjustsStoredRating()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer luke = EntityFactory.CreateOfficer("luke", "rebels");
            luke.SetBaseRating(SkillRating.Diplomacy, 40);
            game.AttachNode(luke, rebelPlanet);

            Assert.IsEmpty(
                new ChangeOfficerRatingAction
                {
                    OfficerInstanceID = luke.InstanceID,
                    Rating = SkillRating.Diplomacy,
                    Amount = 5,
                }.Execute(game)
            );

            Assert.AreEqual(45, luke.GetBaseRating(SkillRating.Diplomacy));
        }

        [Test]
        public void Execute_ChangeOfficerRatingPercentOfStoredRating_AdjustsStoredRating()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer luke = EntityFactory.CreateOfficer("luke", "rebels");
            luke.SetBaseRating(SkillRating.ShipResearch, 40);
            game.AttachNode(luke, rebelPlanet);

            new ChangeOfficerRatingAction
            {
                OfficerInstanceID = luke.InstanceID,
                Rating = SkillRating.ShipResearch,
                PercentOfStored = -25,
            }.Execute(game);

            Assert.AreEqual(30, luke.GetBaseRating(SkillRating.ShipResearch));
        }

        [Test]
        public void Execute_ChangeOfficerRatingMultipleAdjustmentModes_Throws()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer luke = EntityFactory.CreateOfficer("luke", "rebels");
            game.AttachNode(luke, rebelPlanet);

            Assert.Throws<InvalidOperationException>(() =>
                new ChangeOfficerRatingAction
                {
                    OfficerInstanceID = luke.InstanceID,
                    Rating = SkillRating.Combat,
                    Amount = 5,
                    PercentOfStored = 10,
                }.Execute(game)
            );
        }

        [Test]
        public void Execute_SetForceEligibleEligibilityTransition_InitializesForceOnce()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer leia = EntityFactory.CreateOfficer("leia", "rebels");
            leia.IsForceSensitive = false;
            leia.IsForceEligible = false;
            leia.JediLevel = 10;
            leia.JediLevelVariance = 5;
            game.AttachNode(leia, rebelPlanet);
            SetForceSensitiveAction sensitivity = new SetForceSensitiveAction
            {
                OfficerInstanceID = leia.InstanceID,
            };
            SetForceEligibleAction eligibility = new SetForceEligibleAction
            {
                OfficerInstanceID = leia.InstanceID,
            };

            sensitivity.Execute(game);
            List<GameResult> results = eligibility.Execute(
                game,
                new FixedRandomProvider(new[] { 0.5 })
            );

            Assert.IsTrue(leia.IsForceSensitive);
            Assert.IsTrue(leia.IsForceEligible);
            Assert.AreEqual(13, leia.ForceValue);
            Assert.AreSame(
                leia,
                results.OfType<OfficerForceEligibilityChangedResult>().Single().Officer
            );
            Assert.IsEmpty(eligibility.Execute(game, new FixedRandomProvider(new[] { 0.5 })));

            Assert.AreEqual(13, leia.ForceValue);
        }

        [TestCase(5)]
        [TestCase(25)]
        [TestCase(-1)]
        public void Execute_SetForceEligibleExistingExperience_PreservesValueWithoutRandomRoll(
            int forceValue
        )
        {
            GameRoot game = BuildGame(out _, out Planet planet);
            Officer officer = EntityFactory.CreateOfficer("student", "rebels");
            officer.IsForceSensitive = true;
            officer.IsForceEligible = false;
            officer.ForceValue = forceValue;
            officer.JediLevel = 10;
            game.AttachNode(officer, planet);

            new SetForceEligibleAction { OfficerInstanceID = officer.InstanceID }.Execute(
                game,
                new ThrowingRNG()
            );

            Assert.IsTrue(officer.IsForceEligible);
            Assert.AreEqual(forceValue, officer.ForceValue);
        }

        [TestCase(0)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void Execute_SetForceEligibleWithNonpositiveRandomBound_InitializesValueWithoutRandomRoll(
            int variance
        )
        {
            GameRoot game = BuildGame(out _, out Planet planet);
            Officer officer = EntityFactory.CreateOfficer("student", "rebels");
            officer.IsForceSensitive = true;
            officer.IsForceEligible = false;
            officer.ForceValue = 0;
            officer.JediLevel = 10;
            officer.JediLevelVariance = variance;
            game.AttachNode(officer, planet);

            new SetForceEligibleAction { OfficerInstanceID = officer.InstanceID }.Execute(
                game,
                new ThrowingRNG()
            );

            Assert.AreEqual(10, officer.ForceValue);
        }

        [TestCase(-5, 0.0, 10)]
        [TestCase(-5, 0.99, 5)]
        [TestCase(5, 0.99, 15)]
        public void Execute_SetForceEligibleWithSignedVariance_AppliesInclusiveOffset(
            int variance,
            double roll,
            int expectedForce
        )
        {
            GameRoot game = BuildGame(out _, out Planet planet);
            Officer officer = EntityFactory.CreateOfficer("student", "rebels");
            officer.IsForceSensitive = true;
            officer.IsForceEligible = false;
            officer.ForceValue = 0;
            officer.JediLevel = 10;
            officer.JediLevelVariance = variance;
            game.AttachNode(officer, planet);

            new SetForceEligibleAction { OfficerInstanceID = officer.InstanceID }.Execute(
                game,
                new FixedRandomProvider(new[] { roll })
            );

            Assert.AreEqual(expectedForce, officer.ForceValue);
        }

        [Test]
        public void Execute_ApplyOfficerInjuryInclusiveRange_AppliesRolledSeverity()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer luke = EntityFactory.CreateOfficer("luke", "rebels");
            game.AttachNode(luke, rebelPlanet);
            ApplyOfficerInjuryAction action = new ApplyOfficerInjuryAction
            {
                OfficerInstanceID = luke.InstanceID,
                MinimumInjury = 1,
                MaximumInjury = 100,
            };

            OfficerInjuredResult result = action
                .Execute(game, new FixedRandomProvider(new[] { 0.49 }))
                .OfType<OfficerInjuredResult>()
                .Single();

            Assert.AreEqual(50, result.Severity);
            Assert.AreEqual(50, luke.InjuryPoints);
        }

        [Test]
        public void Execute_ApplyOfficerInjuryBoundAmountAndSelectedOfficers_InjuresEveryOfficer()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer first = EntityFactory.CreateOfficer("first", "rebels");
            Officer second = EntityFactory.CreateOfficer("second", "rebels");
            game.AttachNode(first, rebelPlanet);
            game.AttachNode(second, rebelPlanet);
            GameEvaluationContext evaluation = new("injury");
            evaluation.Bind("$injury", 7);
            evaluation.Bind("$officers", new ISceneNode[] { first, second });

            List<OfficerInjuredResult> results = new ApplyOfficerInjuryAction
            {
                AmountBinding = "$injury",
                Selectors = new List<GameSelector> { new SelectBinding { Binding = "$officers" } },
            }
                .Execute(game, new SequenceRNG(), evaluation)
                .OfType<OfficerInjuredResult>()
                .ToList();

            Assert.AreEqual(7, first.InjuryPoints);
            Assert.AreEqual(7, second.InjuryPoints);
            Assert.AreEqual(2, results.Count);
            Assert.IsTrue(results.All(result => result.Severity == 7));
        }

        [Test]
        public void Execute_HealOfficerPartialRecovery_ReducesInjuryWithoutCompletionResult()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            officer.ApplyInjury(10, game.Config.Recovery.MaxInjuryPoints);
            game.AttachNode(officer, rebelPlanet);

            List<GameResult> results = new HealOfficerAction
            {
                OfficerInstanceID = officer.InstanceID,
                Amount = 4,
            }.Execute(game);

            Assert.AreEqual(6, officer.InjuryPoints);
            Assert.IsEmpty(results);
        }

        [Test]
        public void Execute_HealOfficerCompletedRecovery_ReportsRecovery()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            officer.ApplyInjury(10, game.Config.Recovery.MaxInjuryPoints);
            game.AttachNode(officer, rebelPlanet);
            GameEvaluationContext evaluation = new("healing");
            evaluation.Bind("$officer", officer);

            OfficerInjuredResult result = new HealOfficerAction
            {
                Selectors = new List<GameSelector> { new SelectBinding { Binding = "$officer" } },
                Amount = 10,
            }
                .Execute(game, new SequenceRNG(), evaluation)
                .OfType<OfficerInjuredResult>()
                .Single();

            Assert.AreEqual(0, officer.InjuryPoints);
            Assert.AreEqual(0, result.Severity);
            Assert.AreSame(officer, result.Officer);
        }

        [Test]
        public void Execute_HealOfficerNonpositiveAmount_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildGame(out _, out Planet rebelPlanet);
            Officer officer = EntityFactory.CreateOfficer("officer", "rebels");
            game.AttachNode(officer, rebelPlanet);

            Assert.Throws<InvalidOperationException>(() =>
                new HealOfficerAction
                {
                    OfficerInstanceID = officer.InstanceID,
                    Amount = 0,
                }.Execute(game)
            );
        }

        [Test]
        public void Execute_ChangeRawResourceNodesDefault_IncreasesExplicitAmount()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            planet.NumRawResourceNodes = 4;
            planet.EnergyCapacity = 8;
            ChangeRawResourceNodesAction action = new ChangeRawResourceNodesAction
            {
                PlanetBinding = "target",
                Amount = 1,
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("target", planet);

            List<GameResult> results = action.Execute(game, new SequenceRNG(), context);

            Assert.AreEqual(5, planet.NumRawResourceNodes);
            Assert.AreEqual(
                PlanetChangeCategory.RawMaterial,
                results.OfType<PlanetStatChangedResult>().Single().Category
            );
        }

        [Test]
        public void Execute_ChangeRawResourceNodesNeutralPlanet_ReportsNoFaction()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            planet.OwnerInstanceID = null;
            planet.NumRawResourceNodes = 4;
            planet.EnergyCapacity = 8;
            ChangeRawResourceNodesAction action = new ChangeRawResourceNodesAction
            {
                PlanetBinding = "target",
                Amount = 1,
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("target", planet);

            PlanetStatChangedResult result = action
                .Execute(game, new SequenceRNG(), context)
                .OfType<PlanetStatChangedResult>()
                .Single();

            Assert.IsNull(result.Faction);
            Assert.AreEqual(5, planet.NumRawResourceNodes);
        }

        [Test]
        public void Execute_ChangeRawResourceNodesBoundAmount_AppliesReusedInteger()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            planet.NumRawResourceNodes = 4;
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("change", -2);
            ChangeRawResourceNodesAction action = new ChangeRawResourceNodesAction
            {
                PlanetInstanceID = planet.InstanceID,
                AmountBinding = "change",
            };

            action.Execute(game, new ThrowingRNG(), context);

            Assert.AreEqual(2, planet.NumRawResourceNodes);
        }

        [Test]
        public void Execute_ChangeEnergyCapacityRolledAmount_AppliesInclusiveIntegerRoll()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            planet.EnergyCapacity = 8;
            ChangeEnergyCapacityAction action = new ChangeEnergyCapacityAction
            {
                PlanetInstanceID = planet.InstanceID,
                RollInteger = new RollInteger { Minimum = -3, Maximum = -1 },
            };

            action.Execute(game, new FixedRandomProvider(new[] { 0.5 }));

            Assert.AreEqual(6, planet.EnergyCapacity);
        }

        [Test]
        public void Execute_ChangePopularSupportIncrease_RebalancesOtherFaction()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            planet.SetPopularSupport("empire", 60);
            planet.SetPopularSupport("rebels", 40);
            ChangePopularSupportAction action = new ChangePopularSupportAction
            {
                PlanetInstanceID = planet.InstanceID,
                FactionInstanceID = "empire",
                Amount = 10,
            };

            List<GameResult> results = action.Execute(game);

            Assert.AreEqual(70, planet.GetPopularSupport("empire"));
            Assert.AreEqual(30, planet.GetPopularSupport("rebels"));
            Assert.AreEqual(2, results.OfType<PlanetStatChangedResult>().Count());
            Assert.IsTrue(
                results
                    .OfType<PlanetStatChangedResult>()
                    .All(result => result.Category == PlanetChangeCategory.Loyalty)
            );
        }

        [Test]
        public void Execute_SetPopularSupportAbsoluteValue_PreservesUnallocatedSupport()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            planet.SetPopularSupport("empire", 60);
            planet.SetPopularSupport("rebels", 40);
            SetPopularSupportAction action = new SetPopularSupportAction
            {
                PlanetInstanceID = planet.InstanceID,
                FactionInstanceID = "rebels",
                Support = 20,
            };

            action.Execute(game);

            Assert.AreEqual(60, planet.GetPopularSupport("empire"));
            Assert.AreEqual(20, planet.GetPopularSupport("rebels"));
        }

        [Test]
        public void Execute_DamagePlanetResourcesMinimumLoss_GuaranteesOnePointLoss()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            planet.NumRawResourceNodes = 3;
            planet.EnergyCapacity = 3;
            DamagePlanetResourcesAction action = new DamagePlanetResourcesAction
            {
                PlanetBinding = "target",
                LossProbabilityPerResource = 0,
                MinimumTotalLoss = 1,
            };
            GameEvent gameEvent = new GameEvent { InstanceID = "disaster" };
            GameEvaluationContext context = new GameEvaluationContext(
                gameEvent?.InstanceID,
                sourceEventInstanceID: gameEvent?.InstanceID,
                sourceKind: "Event"
            );
            context.Bind("target", planet);

            List<GameResult> results = action.Execute(game, new FixedRNG(0.99), context);

            Assert.AreEqual(2, planet.NumRawResourceNodes);
            Assert.AreEqual(3, planet.EnergyCapacity);
            Assert.AreEqual(1, results.OfType<PlanetStatChangedResult>().Count());
        }

        [Test]
        public void Execute_DamagePlanetResourcesNaNProbabilityWithNoResources_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            planet.NumRawResourceNodes = 0;
            planet.EnergyCapacity = 0;
            DamagePlanetResourcesAction action = new DamagePlanetResourcesAction
            {
                PlanetInstanceID = planet.InstanceID,
                LossProbabilityPerResource = double.NaN,
            };

            TestDelegate execute = () => action.Execute(game);

            Assert.Throws<InvalidOperationException>(execute);
        }

        [Test]
        public void Execute_DamagePlanetResourcesNegativeMinimumLossWithNoResources_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            planet.NumRawResourceNodes = 0;
            planet.EnergyCapacity = 0;
            DamagePlanetResourcesAction action = new DamagePlanetResourcesAction
            {
                PlanetInstanceID = planet.InstanceID,
                LossProbabilityPerResource = 0.5,
                MinimumTotalLoss = -1,
            };

            TestDelegate execute = () => action.Execute(game);

            Assert.Throws<InvalidOperationException>(execute);
        }

        [Test]
        public void Execute_DestroyUnitsSelectedUnit_DeletesUnitFromGame()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Regiment regiment = new Regiment
            {
                InstanceID = "regiment",
                OwnerInstanceID = planet.OwnerInstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(regiment, planet);
            DestroyUnitsAction action = new DestroyUnitsAction
            {
                Selectors = new List<GameSelector>
                {
                    new SelectRegiments { InstanceID = regiment.InstanceID },
                },
            };

            action.Execute(game, new FixedRNG(0), null);

            Assert.IsNull(regiment.GetParent());
            Assert.IsNull(game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID));
        }

        [Test]
        public void Execute_DestroyUnitsParentAndChildSelected_DestroysSubtreeOnce()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Fleet fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip { InstanceID = "ship", OwnerInstanceID = "empire" };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            DestroyUnitsAction action = new DestroyUnitsAction
            {
                Selectors = new List<GameSelector>
                {
                    new SelectFleets { InstanceID = fleet.InstanceID },
                    new SelectCapitalShips { InstanceID = ship.InstanceID },
                },
            };

            List<GameResult> results = action.Execute(game);

            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(ship.InstanceID));
            CollectionAssert.AreEquivalent(
                new ISceneNode[] { fleet, ship },
                results.OfType<GameObjectDestroyedResult>().Select(result => result.DestroyedObject)
            );
        }

        [Test]
        public void Execute_DestroyFleetWithIncomingShip_PreservesJourneyAndPassengers()
        {
            GameRoot game = BuildGame(out Planet home, out _);
            using GameSession session = new(game, TestGameData.Create(game.Config));
            CapitalShip carrier = AddCarrier(game, home);
            Fleet fleet = carrier.GetParentOfType<Fleet>();
            CapitalShip arriving = AddCarrier(game, home, fleet);
            MovementState journey = TestMovement.Create(
                transitTicks: 5,
                ticksElapsed: 2,
                destinationPlanetInstanceID: home.InstanceID
            );
            arriving.Movement = journey;
            Starfighter aboard = EntityFactory.CreateStarfighter("passenger", "empire");
            aboard.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(aboard, arriving);
            DestroyUnitsAction action = new()
            {
                Selectors = { new SelectFleets { InstanceID = fleet.InstanceID } },
            };

            List<GameResult> results = action.Execute(game);
            session.Results.Publish(results);

            CollectionAssert.AreEquivalent(
                new ISceneNode[] { fleet, carrier },
                results.OfType<GameObjectDestroyedResult>().Select(result => result.DestroyedObject)
            );
            Assert.AreSame(home.GetChildren<Fleet>().Single(), arriving.GetParent());
            Assert.AreSame(journey, arriving.Movement);
            Assert.AreSame(aboard, game.GetSceneNodeByInstanceID<Starfighter>(aboard.InstanceID));
            Assert.AreSame(arriving, aboard.GetParent());
        }

        [Test]
        public void Execute_DestroyFleetWithPendingOrders_RetainsOnlyIncomingUnits()
        {
            GameRoot game = BuildGame(out Planet home, out Planet reportLocation);
            game.ChangeOwnership(reportLocation, "empire");
            using GameSession session = new(game, TestGameData.Create(game.Config));
            CapitalShip carrier = AddCarrier(game, home);
            Fleet fleet = carrier.GetParentOfType<Fleet>();
            Starfighter building = EntityFactory.CreateStarfighter("building", "empire");
            building.ManufacturingStatus = ManufacturingStatus.Building;
            building.ProducerPlanetID = home.InstanceID;
            building.ManufacturingProgress = 5;
            game.AttachNode(building, carrier);
            home.AddToManufacturingQueue(building);
            Starfighter aboard = EntityFactory.CreateStarfighter("aboard", "empire");
            aboard.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(aboard, carrier);
            SpecialForces training = new()
            {
                InstanceID = "training",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
                ProducerPlanetID = home.InstanceID,
            };
            game.AttachNode(training, carrier);
            home.AddToManufacturingQueue(training);
            fleet.Movement = TestMovement.Create(transitTicks: 5);
            DestroyUnitsAction action = new()
            {
                PlanetInstanceID = reportLocation.InstanceID,
                Selectors = { new SelectFleets { InstanceID = fleet.InstanceID } },
            };

            List<GameResult> results = action.Execute(game);
            session.Results.Publish(results);

            CollectionAssert.AreEquivalent(
                new ISceneNode[] { fleet, carrier, aboard, training },
                results.OfType<GameObjectDestroyedResult>().Select(result => result.DestroyedObject)
            );
            Assert.AreSame(
                building,
                game.GetSceneNodeByInstanceID<Starfighter>(building.InstanceID)
            );
            Assert.AreSame(home, building.GetParent());
            Assert.AreEqual(5, building.ManufacturingProgress);
            Assert.AreSame(building, home.GetManufacturingQueue()[ManufacturingType.Ship].Single());
        }

        [TestCase(ManufacturingStatus.Complete)]
        [TestCase(ManufacturingStatus.Delivering)]
        public void Execute_DestroyCarrierWithIncomingFighter_ReroutesToSurvivingCarrier(
            ManufacturingStatus status
        )
        {
            GameRoot game = BuildGame(out Planet home, out _);
            using GameSession session = new(game, TestGameData.Create(game.Config));
            CapitalShip carrier = AddCarrier(game, home);
            CapitalShip survivor = AddCarrier(game, home, carrier.GetParentOfType<Fleet>());
            Starfighter fighter = EntityFactory.CreateStarfighter("incoming", "empire");
            fighter.ManufacturingStatus = status;
            MovementState journey = TestMovement.Create(
                transitTicks: 5,
                ticksElapsed: 2,
                destinationPlanetInstanceID: home.InstanceID
            );
            fighter.Movement = journey;
            game.AttachNode(fighter, carrier);
            DestroyUnitsAction action = new()
            {
                Selectors = { new SelectCapitalShips { InstanceID = carrier.InstanceID } },
            };

            List<GameResult> results = action.Execute(game);
            session.Results.Publish(results);

            Assert.AreSame(
                carrier,
                results.OfType<GameObjectDestroyedResult>().Single().DestroyedObject
            );
            Assert.AreSame(survivor, fighter.GetParent());
            Assert.AreSame(journey, fighter.Movement);
            Assert.AreEqual(2, journey.TicksElapsed);
        }

        [Test]
        public void Execute_DestroyCarrierAndExplicitlySelectedOrder_DestroysOrderOnce()
        {
            GameRoot game = BuildGame(out Planet home, out _);
            using GameSession session = new(game, TestGameData.Create(game.Config));
            CapitalShip carrier = AddCarrier(game, home);
            Starfighter fighter = EntityFactory.CreateStarfighter("order", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Building;
            fighter.ProducerPlanetID = home.InstanceID;
            game.AttachNode(fighter, carrier);
            home.AddToManufacturingQueue(fighter);
            DestroyUnitsAction action = new()
            {
                Selectors =
                {
                    new SelectCapitalShips { InstanceID = carrier.InstanceID },
                    new SelectStarfighters { InstanceID = fighter.InstanceID },
                },
            };

            List<GameResult> results = action.Execute(game);
            session.Results.Publish(results);

            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            CollectionAssert.AreEquivalent(
                new ISceneNode[] { carrier, fighter },
                results.OfType<GameObjectDestroyedResult>().Select(result => result.DestroyedObject)
            );
        }

        [Test]
        public void Execute_DestroyLastBlockadingFleet_ReportsBlockadeEnd()
        {
            GameRoot game = BuildGame(out Planet planet, out _);
            Fleet fleet = EntityFactory.CreateFleet("blockading-fleet", "rebels");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "blockading-ship",
                OwnerInstanceID = "rebels",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            DestroyUnitsAction action = new DestroyUnitsAction
            {
                Selectors = new List<GameSelector>
                {
                    new SelectFleets { InstanceID = fleet.InstanceID },
                },
            };

            List<GameResult> results = action.Execute(game);

            Assert.IsFalse(BlockadeQueries.IsBlockaded(null, planet));
            BlockadeChangedResult blockade = results.OfType<BlockadeChangedResult>().Single();
            Assert.AreSame(planet, blockade.Planet);
            Assert.IsNull(blockade.BlockadingFleet);
            Assert.IsFalse(blockade.Blockaded);
        }

        [Test]
        public void Execute_OfficerTraitActions_UseEventOwnedAssignment()
        {
            _game.GetFactions().Add(new Faction { InstanceID = "faction" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = new Planet { InstanceID = "planet", OwnerInstanceID = "faction" };
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            OfficerTraitDefinition trait = new OfficerTraitDefinition
            {
                ID = "leadership",
                Modifiers = new()
                {
                    new() { Stat = OfficerTraitStat.Leadership, Percent = 50 },
                },
            };
            officer.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
            officer.SetBaseRating(SkillRating.Leadership, 40);
            _game.AttachNode(sector, _game.GetGalaxyMap());
            _game.AttachNode(planet, sector);
            _game.AttachNode(officer, planet);
            GameEvent gameEvent = new GameEvent { InstanceID = "trait-event" };
            GameActionContext context = new GameActionContext(
                _game,
                _game.Random,
                new GameEvaluationContext(
                    gameEvent?.InstanceID,
                    sourceEventInstanceID: gameEvent?.InstanceID,
                    sourceKind: "Event"
                )
            );

            GameActionInterpreter.ExecuteAction(
                new ApplyOfficerTraitAction
                {
                    TraitID = trait.ID,
                    OfficerInstanceID = officer.InstanceID,
                },
                context,
                new GameActionCommands(context.Game, context.Random)
            );
            Assert.AreEqual(60, officer.GetEffectiveRating(SkillRating.Leadership));

            GameActionInterpreter.ExecuteAction(
                new RemoveOfficerTraitAction
                {
                    TraitID = trait.ID,
                    OfficerInstanceID = officer.InstanceID,
                },
                context,
                new GameActionCommands(context.Game, context.Random)
            );
            Assert.AreEqual(40, officer.GetEffectiveRating(SkillRating.Leadership));
        }

        /// <summary>
        /// Creates scripting commands with the mission lifecycle configured.
        /// </summary>
        /// <param name="game">The game hosting the missions.</param>
        /// <returns>The commands used to execute scripted mission changes.</returns>
        private static GameActionCommands CreateMissionActionCommands(GameRoot game)
        {
            MovementCommands movement = new(
                game,
                new FogOfWarCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            MissionCommands missions = TestSystems.CreateMissionCommands(
                game,
                game.Random,
                movement
            );
            return new GameActionCommands(
                game,
                game.Random,
                unitFactory: null,
                movement,
                planetaryControlCommands: null,
                duelCommands: null,
                messageCommands: null,
                missionParticipants: TestSystems.GetMissionParticipants(missions),
                blockadeTransitionResolver: null
            );
        }

        /// <summary>
        /// Executes an authored message through the shared message delivery operations.
        /// </summary>
        /// <param name="game">The game receiving the message.</param>
        /// <param name="action">The authored message to execute.</param>
        /// <param name="evaluation">The optional trigger bindings.</param>
        /// <returns>The delivered message and its receiving faction.</returns>
        private static MessageDeliveredResult ExecuteMessage(
            GameRoot game,
            SendMessageAction action,
            GameEvaluationContext evaluation = null
        )
        {
            MessageFactory factory = new(Array.Empty<MessageDefinition>());
            GameActionCommands commands = new(
                game,
                game.Random,
                messageCommands: new MessageCommands(game, factory)
            );
            return commands
                .Execute(new[] { action }, evaluation)
                .OfType<MessageDeliveredResult>()
                .Single();
        }

        /// <summary>
        /// Builds game.
        /// </summary>
        /// <param name="empirePlanet">Receives the empire planet.</param>
        /// <param name="rebelPlanet">Receives the rebel planet.</param>
        /// <returns>The constructed game.</returns>
        private GameRoot BuildGame(out Planet empirePlanet, out Planet rebelPlanet)
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector1" };
            game.AttachNode(sector, game.Galaxy);
            empirePlanet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
            };
            game.AttachNode(empirePlanet, sector);
            rebelPlanet = new Planet
            {
                InstanceID = "p2",
                OwnerInstanceID = "rebels",
                IsColonized = true,
            };
            game.AttachNode(rebelPlanet, sector);
            return game;
        }

        /// <summary>
        /// Adds a carrier with two fighter berths to a new or existing fleet.
        /// </summary>
        /// <param name="game">The game receiving the carrier.</param>
        /// <param name="planet">The location for a new fleet.</param>
        /// <param name="fleet">The existing fleet, if any.</param>
        /// <returns>The carrier attached to the fleet.</returns>
        private static CapitalShip AddCarrier(GameRoot game, Planet planet, Fleet fleet = null)
        {
            if (fleet == null)
            {
                fleet = EntityFactory.CreateFleet("fleet", "empire");
                game.AttachNode(fleet, planet);
            }

            CapitalShip ship = new()
            {
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                StarfighterCapacity = 2,
            };
            game.AttachNode(ship, fleet);
            return ship;
        }
    }
}
