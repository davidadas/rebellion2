using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Gameplay.Scripting;
using Rebellion.SceneGraph;
using UnityEngine;

namespace Rebellion.Tests.Gameplay.Scripting
{
    [TestFixture]
    public class GameConditionEvaluatorTests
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

        [TestCase("ground", true)]
        [TestCase("ship", false)]
        [TestCase("other", false)]
        [TestCase("mission", false)]
        [TestCase("missing", false)]
        public void IsMet_HasParentBinding_RequiresImmediatePhysicalParent(
            string location,
            bool expected
        )
        {
            GameRoot game = BuildConditionGame(out Planet planet, out Planet otherPlanet);
            if (location != "missing")
            {
                Officer destinationUnit = EntityFactory.CreateOfficer("destination", "empire");
                ISceneNode parent = planet;
                if (location == "ship")
                {
                    Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
                    CapitalShip ship = new CapitalShip
                    {
                        InstanceID = "ship",
                        OwnerInstanceID = "empire",
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    };
                    game.AttachNode(fleet, planet);
                    game.AttachNode(ship, fleet);
                    parent = ship;
                }
                else if (location == "mission")
                {
                    StubMission assignment = new("empire", planet.InstanceID);
                    game.AttachNode(assignment, planet);
                    parent = assignment;
                }
                else if (location == "other")
                {
                    destinationUnit.OwnerInstanceID = otherPlanet.OwnerInstanceID;
                    parent = otherPlanet;
                }
                game.AttachNode(destinationUnit, parent);
            }

            GameEvaluationContext evaluation = new("parent-comparison");
            evaluation.Bind("$parent", planet);
            Assert.AreEqual(
                expected,
                GameConditionEvaluator.IsMet(
                    new HasParentConditional
                    {
                        UnitInstanceID = "destination",
                        ParentBinding = "$parent",
                    },
                    game,
                    evaluation
                )
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void IsMet_HasParentBinding_MissingOrNullBinding_ReturnsFalse(bool bindNull)
        {
            GameRoot game = BuildConditionGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            game.AttachNode(officer, planet);
            GameEvaluationContext evaluation = new("parent-comparison");
            if (bindNull)
                evaluation.Bind("$parent", null);

            Assert.IsFalse(
                GameConditionEvaluator.IsMet(
                    new HasParentConditional
                    {
                        UnitInstanceID = officer.InstanceID,
                        ParentBinding = "$parent",
                    },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_AssignedOfficer_MatchesMissionAssignment()
        {
            GameRoot game = BuildConditionGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            StubMission mission = new("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.AttachNode(officer, mission);

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new IsOnMissionConditional { UnitInstanceID = officer.InstanceID },
                    game
                )
            );
        }

        [Test]
        public void IsMet_UnassignedOfficerAtDestination_DoesNotMatchAssignment()
        {
            GameRoot game = BuildConditionGame(out Planet planet, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            game.AttachNode(officer, planet);

            Assert.IsFalse(
                GameConditionEvaluator.IsMet(
                    new IsOnMissionConditional { UnitInstanceID = officer.InstanceID },
                    game
                )
            );
        }

        [TestCase("All", false)]
        [TestCase("Any", true)]
        [TestCase("Not", true)]
        public void IsMet_DecisiveFirstOperand_DoesNotRollFollowingCondition(
            string operation,
            bool firstMatches
        )
        {
            GameRoot game = BuildConditionGame(out Planet planet, out _);
            planet.SetPopularSupport("empire", 50);
            game.Random = new QueueRNG(0.25, 0.75);
            List<GameConditional> conditions = new List<GameConditional>
            {
                new TickCountConditional { Ticks = firstMatches ? 0 : 1 },
                new RollAgainstPopularSupportConditional
                {
                    FactionInstanceID = "empire",
                    PlanetInstanceID = planet.InstanceID,
                },
            };
            GameConditional conditional = operation switch
            {
                "All" => new AllConditional { Conditionals = conditions },
                "Any" => new AnyConditional { Conditionals = conditions },
                "Not" => new NotConditional { Conditionals = conditions },
                _ => throw new ArgumentOutOfRangeException(nameof(operation)),
            };
            GameConditionEvaluator.IsMet(conditional, game);

            Assert.AreEqual(0.25, game.Random.NextDouble());
        }

        [Test]
        public void IsMet_XorAlreadyHasTwoMatches_StillRollsFollowingCondition()
        {
            GameRoot game = BuildConditionGame(out Planet planet, out _);
            planet.SetPopularSupport("empire", 50);
            game.Random = new QueueRNG(0.25, 0.75);
            XorConditional conditional = new XorConditional
            {
                Conditionals = new List<GameConditional>
                {
                    new TickCountConditional { Ticks = 0 },
                    new TickCountConditional { Ticks = 0 },
                    new RollAgainstPopularSupportConditional
                    {
                        FactionInstanceID = "empire",
                        PlanetInstanceID = planet.InstanceID,
                    },
                },
            };

            bool result = GameConditionEvaluator.IsMet(conditional, game);

            Assert.IsFalse(result);
            Assert.AreEqual(0.75, game.Random.NextDouble());
        }

        [Test]
        public void IsMet_EvaluateEventVariableVariableTarget_UsesCurrentVariableValues()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            game.EventRuntime.SetVariable("bounty.roll", 42);
            game.EventRuntime.SetVariable("bounty.chance", 50);
            EvaluateEventVariableConditional conditional = new EvaluateEventVariableConditional
            {
                Key = "bounty.roll",
                Comparison = ComparisonOperator.LessThanOrEqual,
                CompareToVariable = "bounty.chance",
            };

            bool result = GameConditionEvaluator.IsMet(conditional, game);

            Assert.IsTrue(result);
        }

        [Test]
        public void IsMet_EvaluateEventVariableMultipleTargets_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            EvaluateEventVariableConditional conditional = new EvaluateEventVariableConditional
            {
                Key = "bounty.roll",
                Comparison = ComparisonOperator.LessThanOrEqual,
                CompareTo = 30,
                CompareToVariable = "bounty.chance",
            };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                GameConditionEvaluator.IsMet(conditional, game)
            );

            StringAssert.Contains("exactly one CompareTo or CompareToVariable", exception.Message);
        }

        [Test]
        public void IsMet_EvaluateEventVariableMissingTarget_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            EvaluateEventVariableConditional conditional = new EvaluateEventVariableConditional
            {
                Key = "bounty.roll",
                Comparison = ComparisonOperator.LessThanOrEqual,
            };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                GameConditionEvaluator.IsMet(conditional, game)
            );

            StringAssert.Contains("exactly one CompareTo or CompareToVariable", exception.Message);
        }

        [Test]
        public void IsMet_EvaluateBindingNullBinding_ReturnsFalse()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            EvaluateBindingConditional conditional = new EvaluateBindingConditional
            {
                Binding = "sourceEventInstanceID",
                Comparison = ComparisonOperator.Equal,
                CompareTo = "expected-event",
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                triggerResult: null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("sourceEventInstanceID", null);

            bool result = GameConditionEvaluator.IsMet(conditional, game, context);

            Assert.IsFalse(result);
        }

        [Test]
        public void IsMet_EvaluateBindingObjectBinding_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildConditionGame(out Planet empirePlanet, out _);
            Officer emperor = EntityFactory.CreateOfficer("emperor", "empire");
            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip ship = new CapitalShip { InstanceID = "ship", OwnerInstanceID = "empire" };
            game.AttachNode(fleet, empirePlanet);
            game.AttachNode(ship, fleet);
            game.AttachNode(emperor, ship);
            EvaluateBindingConditional conditional = new EvaluateBindingConditional
            {
                Binding = "unit",
                Comparison = ComparisonOperator.Equal,
                CompareTo = emperor.InstanceID,
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                triggerResult: null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("unit", fleet);

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                GameConditionEvaluator.IsMet(conditional, game, context)
            );

            StringAssert.Contains("cannot be compared", exception.Message);
        }

        [Test]
        public void IsMet_EvaluateBindingDifferentObjectBinding_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildConditionGame(out Planet empirePlanet, out Planet rebelPlanet);
            EvaluateBindingConditional conditional = new EvaluateBindingConditional
            {
                Binding = "destination",
                Comparison = ComparisonOperator.Equal,
                CompareTo = empirePlanet.InstanceID,
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                triggerResult: null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("destination", rebelPlanet);

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                GameConditionEvaluator.IsMet(conditional, game, context)
            );

            StringAssert.Contains("cannot be compared", exception.Message);
        }

        [Test]
        public void IsMet_EvaluateBindingCompatibleBindingComparison_ReturnsTrue()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            EvaluateBindingConditional conditional = new EvaluateBindingConditional
            {
                Binding = "first",
                Comparison = ComparisonOperator.GreaterThan,
                CompareToBinding = "second",
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                triggerResult: null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("first", 80);
            context.Bind("second", 60);

            bool result = GameConditionEvaluator.IsMet(conditional, game, context);

            Assert.IsTrue(result);
        }

        [TestCase("empire", true)]
        [TestCase("rebels", false)]
        public void IsMet_FactionComparedWithBoundID_MatchesByInstanceID(
            string factionID,
            bool matches
        )
        {
            GameRoot game = BuildConditionGame(out _, out _);
            GameEvaluationContext context = new(null, sourceKind: "Event");
            context.Bind("recipient", game.GetFactionByOwnerInstanceID("empire"));
            context.Bind("id", factionID);
            EvaluateBindingConditional condition = new()
            {
                Binding = "id",
                Comparison = ComparisonOperator.Equal,
                CompareToBinding = "recipient",
            };

            Assert.AreEqual(matches, GameConditionEvaluator.IsMet(condition, game, context));
        }

        [Test]
        public void IsMet_EvaluateBindingIncompatibleBindingComparison_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            EvaluateBindingConditional conditional = new EvaluateBindingConditional
            {
                Binding = "first",
                Comparison = ComparisonOperator.Equal,
                CompareToBinding = "second",
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                triggerResult: null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("first", 80);
            context.Bind("second", "80");

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                GameConditionEvaluator.IsMet(conditional, game, context)
            );

            StringAssert.Contains("incompatible value types", exception.Message);
        }

        [Test]
        public void IsMet_EvaluateBindingEnumLiteralComparison_ReturnsTrue()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            EvaluateBindingConditional conditional = new EvaluateBindingConditional
            {
                Binding = "comparison",
                Comparison = ComparisonOperator.Equal,
                CompareTo = "GreaterThan",
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                triggerResult: null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("comparison", ComparisonOperator.GreaterThan);

            Assert.IsTrue(GameConditionEvaluator.IsMet(conditional, game, context));
        }

        [Test]
        public void IsMet_EvaluateBindingEnumAndStringBindings_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            EvaluateBindingConditional conditional = new EvaluateBindingConditional
            {
                Binding = "first",
                Comparison = ComparisonOperator.Equal,
                CompareToBinding = "second",
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                triggerResult: null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("first", ComparisonOperator.GreaterThan);
            context.Bind("second", "GreaterThan");

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                GameConditionEvaluator.IsMet(conditional, game, context)
            );

            StringAssert.Contains("incompatible value types", exception.Message);
        }

        [Test]
        public void IsMet_EvaluateBindingOrderedEnumComparison_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            EvaluateBindingConditional conditional = new EvaluateBindingConditional
            {
                Binding = "comparison",
                Comparison = ComparisonOperator.GreaterThan,
                CompareTo = "Equal",
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                triggerResult: null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("comparison", ComparisonOperator.GreaterThan);

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                GameConditionEvaluator.IsMet(conditional, game, context)
            );

            StringAssert.Contains("ordered comparisons only for numeric values", exception.Message);
        }

        [TestCase(ComparisonOperator.Equal, false)]
        [TestCase(ComparisonOperator.NotEqual, true)]
        [TestCase(ComparisonOperator.GreaterThan, false)]
        [TestCase(ComparisonOperator.GreaterThanOrEqual, false)]
        [TestCase(ComparisonOperator.LessThan, false)]
        [TestCase(ComparisonOperator.LessThanOrEqual, false)]
        public void IsMet_EvaluateBindingNullOptionalBinding_UsesPredicateSemantics(
            ComparisonOperator comparison,
            bool expected
        )
        {
            GameRoot game = BuildConditionGame(out _, out _);
            EvaluateBindingConditional conditional = new EvaluateBindingConditional
            {
                Binding = "sourceEventInstanceID",
                Comparison = comparison,
                CompareTo = "EXPECTED_SOURCE",
            };
            GameEvaluationContext context = new GameEvaluationContext(
                null,
                triggerResult: null,
                sourceEventInstanceID: null,
                sourceKind: "Event"
            );
            context.Bind("sourceEventInstanceID", null);

            Assert.AreEqual(expected, GameConditionEvaluator.IsMet(conditional, game, context));
        }

        [Test]
        public void IsMet_HasEventActivatedActivationRecorded_ReturnsTrue()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            game.EventRuntime.GetState("activated").ActivationCount = 1;
            HasEventActivatedConditional conditional = new HasEventActivatedConditional
            {
                EventInstanceID = "activated",
            };

            Assert.IsTrue(GameConditionEvaluator.IsMet(conditional, game));
        }

        [Test]
        public void IsMet_IsEventCompletePersistedCompletionState_ReturnsTrue()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            game.EventRuntime.GetState("limited").IsComplete = true;
            IsEventCompleteConditional conditional = new IsEventCompleteConditional
            {
                EventInstanceID = "limited",
            };

            bool isComplete = GameConditionEvaluator.IsMet(conditional, game);

            Assert.IsTrue(isComplete);
        }

        [Test]
        public void IsMet_IsEventCompleteLoadedUnlimitedEvent_ReturnsFalse()
        {
            GameRoot game = BuildConditionGame(out _, out _);
            game.GetEventPool().Add(new GameEvent { InstanceID = "unlimited" });
            game.EventRuntime.GetState("unlimited").ActivationCount = 10;
            IsEventCompleteConditional conditional = new IsEventCompleteConditional
            {
                EventInstanceID = "unlimited",
            };

            bool isComplete = GameConditionEvaluator.IsMet(conditional, game);

            Assert.IsFalse(isComplete);
        }

        [Test]
        public void IsMet_RollAgainstPopularSupportRollBelowSupport_ReturnsTrue()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            planet.PopularSupport["faction"] = 20;
            game.Random = new FixedRandomProvider(new[] { 0.19 });
            RollAgainstPopularSupportConditional conditional =
                new RollAgainstPopularSupportConditional
                {
                    FactionInstanceID = "faction",
                    PlanetBinding = "target",
                };
            GameEvaluationContext context = new GameEvaluationContext(
                "INFORMANTS",
                sourceEventInstanceID: "INFORMANTS",
                sourceKind: "Event"
            );
            context.Bind("target", planet);

            bool result = GameConditionEvaluator.IsMet(
                conditional,
                new GameConditionContext(game, context)
            );

            Assert.IsTrue(result);
        }

        [Test]
        public void IsMet_ShareParentDifferentImmediateParents_DoesNotMatch()
        {
            GameRoot game = BuildHierarchy(
                out Planet planet,
                out Fleet fleet,
                out CapitalShip ship
            );
            Officer planetOfficer = EntityFactory.CreateOfficer("planet-officer", "faction");
            Officer shipOfficer = EntityFactory.CreateOfficer("ship-officer", "faction");
            game.AttachNode(planetOfficer, planet);
            game.AttachNode(shipOfficer, ship);
            ShareParentConditional condition = new ShareParentConditional
            {
                Units = References(planetOfficer, shipOfficer),
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsFalse(isMet);
            Assert.AreSame(planet, fleet.GetParent());
        }

        [Test]
        public void IsMet_ShareAncestorSamePlanetWithDifferentImmediateParents_Matches()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out CapitalShip ship);
            Officer planetOfficer = EntityFactory.CreateOfficer("planet-officer", "faction");
            Officer shipOfficer = EntityFactory.CreateOfficer("ship-officer", "faction");
            game.AttachNode(planetOfficer, planet);
            game.AttachNode(shipOfficer, ship);
            ShareAncestorConditional condition = new ShareAncestorConditional
            {
                Type = SceneAncestorType.Planet,
                Units = References(planetOfficer, shipOfficer),
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_HasParent_MatchingImmediateParent_ReturnsTrue()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            game.AttachNode(officer, planet);
            HasParentConditional condition = new HasParentConditional
            {
                UnitInstanceID = officer.InstanceID,
                ParentInstanceID = planet.InstanceID,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_HasParent_NestedUnderCapitalShip_ReturnsFalse()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out CapitalShip ship);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            game.AttachNode(officer, ship);
            HasParentConditional condition = new HasParentConditional
            {
                UnitInstanceID = officer.InstanceID,
                ParentInstanceID = planet.InstanceID,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsFalse(isMet);
        }

        [Test]
        public void IsMet_HasParent_MissingReferences_ReturnsFalse()
        {
            HasParentConditional condition = new HasParentConditional
            {
                UnitInstanceID = "missing-unit",
                ParentInstanceID = "missing-parent",
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, _game);

            Assert.IsFalse(isMet);
        }

        [Test]
        public void IsMet_IsCapturedWithCaptor_UncapturedOfficerWithStaleCaptorDoesNotMatch()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            officer.IsCaptured = false;
            officer.CaptorInstanceID = "captor";
            game.AttachNode(officer, planet);
            IsCapturedConditional condition = new IsCapturedConditional
            {
                OfficerInstanceID = officer.InstanceID,
                CaptorFactionInstanceID = "captor",
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsFalse(isMet);
        }

        [Test]
        public void IsMet_IsCapturedOptionalCaptor_QualifiesCapturedOfficerWhenProvided()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "captor";
            game.AttachNode(officer, planet);

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new IsCapturedConditional { OfficerInstanceID = officer.InstanceID },
                    game
                )
            );
            Assert.IsFalse(
                GameConditionEvaluator.IsMet(
                    new IsCapturedConditional
                    {
                        OfficerInstanceID = officer.InstanceID,
                        CaptorFactionInstanceID = "other",
                    },
                    game
                )
            );
        }

        [Test]
        public void IsMet_IsKilledInactiveKilledOfficer_MatchesByRegisteredIdentity()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            game.AttachNode(officer, planet);
            new PersonnelCommands(game, new PersonnelQueries(game)).MarkOfficerKilled(officer);
            IsKilledConditional condition = new IsKilledConditional
            {
                OfficerInstanceID = officer.InstanceID,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_IsActiveInactiveOfficer_ReturnsFalseWithoutLosingIdentity()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            game.AttachNode(officer, planet);
            officer.IsEnabled = false;
            IsActiveConditional condition = new IsActiveConditional
            {
                NodeInstanceID = officer.InstanceID,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsFalse(isMet);
            Assert.AreSame(
                officer,
                game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID, includeDisabled: true)
            );
        }

        [Test]
        public void IsMet_IsActiveActiveOfficer_ReturnsTrue()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            game.AttachNode(officer, planet);
            IsActiveConditional condition = new IsActiveConditional
            {
                NodeInstanceID = officer.InstanceID,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_IsInTransitOfficerCarriedByMovingFleet_ReturnsTrue()
        {
            GameRoot game = BuildHierarchy(out _, out Fleet fleet, out CapitalShip ship);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            game.AttachNode(officer, ship);
            fleet.Movement = TestMovement.Create();
            IsInTransitConditional condition = new IsInTransitConditional
            {
                UnitInstanceID = officer.InstanceID,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsTrue(isMet);
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void IsMet_SquadronsOnCarrier_RequiresStationaryFleet(bool moving, bool expected)
        {
            GameRoot game = BuildHierarchy(
                out Planet planet,
                out Fleet fleet,
                out CapitalShip ship
            );
            ship.StarfighterCapacity = 1;
            if (moving)
                fleet.Movement = TestMovement.Create();
            game.AttachNode(
                new Starfighter
                {
                    InstanceID = "squadron",
                    OwnerInstanceID = "faction",
                    TypeID = "fighter",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                ship
            );
            HasStarfighterTypesConditional condition = new()
            {
                PlanetInstanceID = planet.InstanceID,
                OwnerFactionInstanceID = "faction",
                TypeIDs = { "fighter" },
            };

            Assert.That(GameConditionEvaluator.IsMet(condition, game), Is.EqualTo(expected));
        }

        [TestCase(ManufacturingStatus.Complete, true)]
        [TestCase(ManufacturingStatus.Building, false)]
        public void IsMet_HasStarfighterTypes_RequiresCompletedSquadrons(
            ManufacturingStatus status,
            bool expected
        )
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            game.AttachNode(
                new Starfighter
                {
                    InstanceID = "squadron",
                    OwnerInstanceID = "faction",
                    TypeID = "fighter",
                    ManufacturingStatus = status,
                },
                planet
            );
            HasStarfighterTypesConditional condition = new()
            {
                PlanetInstanceID = planet.InstanceID,
                OwnerFactionInstanceID = "faction",
                TypeIDs = { "fighter" },
            };

            Assert.That(GameConditionEvaluator.IsMet(condition, game), Is.EqualTo(expected));
        }

        [Test]
        public void IsMet_HasBuildingTypeInactivePlanetWithEnabledBuilding_ReturnsTrue()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            planet.EnergyCapacity = 1;
            Building building = new Building
            {
                InstanceID = "building",
                OwnerInstanceID = "faction",
                BuildingType = BuildingType.Defense,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(building, planet);
            planet.IsEnabled = false;
            HasBuildingTypeConditional condition = new HasBuildingTypeConditional
            {
                PlanetInstanceID = planet.InstanceID,
                Type = BuildingType.Defense,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_HasBuildingTypeDisabledBuilding_ReturnsFalse()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            planet.EnergyCapacity = 1;
            Building building = new Building
            {
                InstanceID = "building",
                OwnerInstanceID = "faction",
                BuildingType = BuildingType.Defense,
                ManufacturingStatus = ManufacturingStatus.Complete,
                IsEnabled = false,
            };
            game.AttachNode(building, planet);
            HasBuildingTypeConditional condition = new HasBuildingTypeConditional
            {
                PlanetInstanceID = planet.InstanceID,
                Type = BuildingType.Defense,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsFalse(isMet);
        }

        [Test]
        public void IsMet_HasForceRankConfiguredSemanticRank_UsesConfiguredMinimum()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            officer.ForceValue = game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight);
            game.AttachNode(officer, planet);
            HasForceRankConditional condition = new HasForceRankConditional
            {
                OfficerInstanceID = officer.InstanceID,
                Comparison = ComparisonOperator.GreaterThanOrEqual,
                Rank = ForceRankLabel.ForceKnight,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_HasForceRankInactiveOfficer_UsesConfiguredMinimum()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            officer.ForceValue = game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight);
            game.AttachNode(officer, planet);
            officer.IsEnabled = false;
            HasForceRankConditional condition = new HasForceRankConditional
            {
                OfficerInstanceID = officer.InstanceID,
                Comparison = ComparisonOperator.GreaterThanOrEqual,
                Rank = ForceRankLabel.ForceKnight,
            };

            bool isMet = GameConditionEvaluator.IsMet(condition, game);

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_HasForceRankBoundOfficer_UsesConfiguredMinimum()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            officer.ForceValue = game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceKnight);
            game.AttachNode(officer, planet);
            GameEvaluationContext evaluation = new("force-rank");
            evaluation.Bind("$officer", officer);

            bool isMet = GameConditionEvaluator.IsMet(
                new HasForceRankConditional
                {
                    OfficerBinding = "$officer",
                    Comparison = ComparisonOperator.GreaterThanOrEqual,
                    Rank = ForceRankLabel.ForceKnight,
                },
                game,
                evaluation
            );

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_HasOfficerTraitBoundOfficerWithAuthoredTrait_ReturnsTrue()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            officer.Traits = new List<string> { "DUELIST" };
            game.AttachNode(officer, planet);
            GameEvaluationContext evaluation = new("trait-condition");
            evaluation.Bind("$officer", officer);

            bool isMet = GameConditionEvaluator.IsMet(
                new HasOfficerTraitConditional { OfficerBinding = "$officer", TraitID = "DUELIST" },
                game,
                evaluation
            );

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_HasOfficerTraitGrantedTrait_ReturnsTrue()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            OfficerTraitDefinition trait = new OfficerTraitDefinition { ID = "DUELIST" };
            officer.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
            game.AttachNode(officer, planet);
            GameEvaluationContext evaluation = new("trait-source");
            new ApplyOfficerTraitAction
            {
                OfficerInstanceID = officer.InstanceID,
                TraitID = "DUELIST",
            }.Execute(game, game.Random, evaluation);

            bool isMet = GameConditionEvaluator.IsMet(
                new HasOfficerTraitConditional
                {
                    OfficerInstanceID = officer.InstanceID,
                    TraitID = "DUELIST",
                },
                game
            );

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_HasOfficerTraitWithIdentifierAndBinding_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            game.AttachNode(officer, planet);
            GameEvaluationContext evaluation = new("trait-condition");
            evaluation.Bind("$officer", officer);

            Assert.Throws<InvalidOperationException>(() =>
                GameConditionEvaluator.IsMet(
                    new HasOfficerTraitConditional
                    {
                        OfficerInstanceID = officer.InstanceID,
                        OfficerBinding = "$officer",
                        TraitID = "DUELIST",
                    },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_IsForceSensitiveOfficer_ReturnsTrue()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            officer.IsForceSensitive = true;
            game.AttachNode(officer, planet);

            bool isMet = GameConditionEvaluator.IsMet(
                new IsForceSensitiveConditional { OfficerInstanceID = officer.InstanceID },
                game
            );

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_IsForceSensitiveBoundOfficer_ReturnsTrue()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            officer.IsForceSensitive = true;
            game.AttachNode(officer, planet);
            GameEvaluationContext evaluation = new("force-sensitive");
            evaluation.Bind("$officer", officer);

            bool isMet = GameConditionEvaluator.IsMet(
                new IsForceSensitiveConditional { OfficerBinding = "$officer" },
                game,
                evaluation
            );

            Assert.IsTrue(isMet);
        }

        [Test]
        public void IsMet_IsActiveWithIdentifierAndBinding_ThrowsInvalidOperationException()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            GameEvaluationContext evaluation = new("activity-condition");
            evaluation.Bind("$planet", planet);

            Assert.Throws<InvalidOperationException>(() =>
                GameConditionEvaluator.IsMet(
                    new IsActiveConditional
                    {
                        NodeInstanceID = planet.InstanceID,
                        NodeBinding = "$planet",
                    },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_IsOnMissionWithBinding_ResolvesBoundUnit()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            StubMission mission = new("faction", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.AttachNode(officer, mission);
            GameEvaluationContext evaluation = new("mission-condition");
            evaluation.Bind("$officer", officer);

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new IsOnMissionConditional { UnitBinding = "$officer" },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_IsActiveWithBinding_ResolvesBoundNode()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            game.AttachNode(officer, planet);
            GameEvaluationContext evaluation = new("activity-condition");
            evaluation.Bind("$officer", officer);

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new IsActiveConditional { NodeBinding = "$officer" },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_IsInTransitWithBinding_ResolvesBoundUnit()
        {
            GameRoot game = BuildHierarchy(out _, out Fleet fleet, out CapitalShip ship);
            fleet.Movement = TestMovement.Create();
            GameEvaluationContext evaluation = new("transit-condition");
            evaluation.Bind("$ship", ship);

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new IsInTransitConditional { UnitBinding = "$ship" },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_IsAtLocationWithBindings_ResolvesBoundUnitAndLocation()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out CapitalShip ship);
            GameEvaluationContext evaluation = new("location-condition");
            evaluation.Bind("$ship", ship);
            evaluation.Bind("$planet", planet);

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new IsAtLocationConditional
                    {
                        UnitBinding = "$ship",
                        LocationBinding = "$planet",
                    },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_HasParentWithBindings_ResolvesBoundUnitAndParent()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out _);
            Officer officer = EntityFactory.CreateOfficer("officer", "faction");
            game.AttachNode(officer, planet);
            GameEvaluationContext evaluation = new("parent-condition");
            evaluation.Bind("$officer", officer);
            evaluation.Bind("$planet", planet);

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new HasParentConditional
                    {
                        UnitBinding = "$officer",
                        ParentBinding = "$planet",
                    },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_ShareParentWithBindingSelector_ResolvesSelectedNodes()
        {
            GameRoot game = BuildConditionGame(out Planet empirePlanet, out _);
            Officer first = EntityFactory.CreateOfficer("first", "empire");
            Officer second = EntityFactory.CreateOfficer("second", "empire");
            game.AttachNode(first, empirePlanet);
            game.AttachNode(second, empirePlanet);
            GameEvaluationContext evaluation = new("relationship-conditions");
            evaluation.Bind("$allies", new ISceneNode[] { first, second });

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new ShareParentConditional
                    {
                        Selectors = new List<GameSelector>
                        {
                            new SelectBinding { Binding = "$allies" },
                        },
                    },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_ShareAncestorWithBindingSelector_ResolvesSelectedNodes()
        {
            GameRoot game = BuildHierarchy(out Planet planet, out _, out CapitalShip ship);
            Officer first = EntityFactory.CreateOfficer("first", "faction");
            Officer second = EntityFactory.CreateOfficer("second", "faction");
            game.AttachNode(first, planet);
            game.AttachNode(second, ship);
            GameEvaluationContext evaluation = new("relationship-conditions");
            evaluation.Bind("$allies", new ISceneNode[] { first, second });

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new ShareAncestorConditional
                    {
                        Type = SceneAncestorType.Planet,
                        Selectors = new List<GameSelector>
                        {
                            new SelectBinding { Binding = "$allies" },
                        },
                    },
                    game,
                    evaluation
                )
            );
        }

        [Test]
        public void IsMet_OpposingFactionsWithBindingSelector_ResolvesSelectedNodes()
        {
            GameRoot game = BuildConditionGame(out Planet empirePlanet, out Planet rebelPlanet);
            Officer first = EntityFactory.CreateOfficer("first", "empire");
            Officer opponent = EntityFactory.CreateOfficer("opponent", "rebels");
            game.AttachNode(first, empirePlanet);
            game.AttachNode(opponent, rebelPlanet);
            GameEvaluationContext evaluation = new("relationship-conditions");
            evaluation.Bind("$opponents", new ISceneNode[] { first, opponent });

            Assert.IsTrue(
                GameConditionEvaluator.IsMet(
                    new AreOnOpposingFactionsConditional
                    {
                        Selectors = new List<GameSelector>
                        {
                            new SelectBinding { Binding = "$opponents" },
                        },
                    },
                    game,
                    evaluation
                )
            );
        }

        /// <summary>
        /// Builds game.
        /// </summary>
        /// <param name="empirePlanet">Receives the empire planet.</param>
        /// <param name="rebelPlanet">Receives the rebel planet.</param>
        /// <returns>The constructed game.</returns>
        private static GameRoot BuildConditionGame(out Planet empirePlanet, out Planet rebelPlanet)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            game.AttachNode(sector, game.Galaxy);
            empirePlanet = new Planet
            {
                InstanceID = "empire-planet",
                OwnerInstanceID = "empire",
                IsColonized = true,
            };
            rebelPlanet = new Planet
            {
                InstanceID = "rebel-planet",
                OwnerInstanceID = "rebels",
                IsColonized = true,
            };
            game.AttachNode(empirePlanet, sector);
            game.AttachNode(rebelPlanet, sector);
            return game;
        }

        /// <summary>
        /// Builds hierarchy.
        /// </summary>
        /// <param name="planet">Receives the planet.</param>
        /// <param name="fleet">Receives the fleet.</param>
        /// <param name="ship">Receives the ship.</param>
        /// <returns>The constructed hierarchy.</returns>
        private static GameRoot BuildHierarchy(
            out Planet planet,
            out Fleet fleet,
            out CapitalShip ship
        )
        {
            GameConfig config = new GameConfig();
            config.Jedi.RankLabelByMinimumForceRank[100] = (int)ForceRankLabel.ForceKnight;
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "faction" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = "faction",
                IsColonized = true,
            };
            fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = "faction" };
            ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "faction",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            return game;
        }

        /// <summary>
        /// Executes references.
        /// </summary>
        /// <param name="nodes">The nodes.</param>
        /// <returns>The result of references.</returns>
        private static List<GameUnitReference> References(params ISceneNode[] nodes) =>
            new List<GameUnitReference>(
                Array.ConvertAll(
                    nodes,
                    node => new GameUnitReference { UnitInstanceID = node.InstanceID }
                )
            );
    }
}
