using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay.Scripting;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Gameplay.Scripting
{
    [TestFixture]
    public class GameTriggerMatcherTests
    {
        [Test]
        public void GetBindingArguments_PublishedRoles_ExcludeUnmarkedAndFilterOnlyProperties()
        {
            var combat = ResultContract.All["SpaceCombatCompleted"];
            Assert.IsTrue(combat.Filters.ContainsKey("AttackerFactionInstanceID"));
            Assert.IsFalse(combat.Arguments.ContainsKey("AttackerFactionInstanceID"));
            Assert.IsFalse(
                combat.Arguments.ContainsKey(nameof(SpaceCombatCompletedResult.ShipDamage))
            );
            Assert.IsFalse(
                combat.Filters.ContainsKey(nameof(SpaceCombatCompletedResult.ShipDamage))
            );
            Assert.IsTrue(
                combat.Arguments.ContainsKey(nameof(SpaceCombatCompletedResult.AttackerFleet))
            );
            Assert.IsFalse(combat.Filters.ContainsKey("AttackerFleetInstanceID"));
        }

        [Test]
        public void Matches_OfficerRankChanged_UsesTypedRanksForMatchingAndBinding()
        {
            var trigger = SerializationHelper
                .Deserialize<GameEvent>(
                    "<GameEvent><Triggers><OfficerRankChanged OfficerInstanceID='pilot' PreviousRank='General' Rank='Admiral'/></Triggers></GameEvent>"
                )
                .Triggers.Single();
            var result = new OfficerRankChangedResult
            {
                Officer = new Officer { InstanceID = "pilot" },
                PreviousRank = OfficerRank.General,
                Rank = OfficerRank.Admiral,
            };
            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            Assert.AreEqual(
                OfficerRank.General,
                trigger.Contract.Argument("PreviousRank").GetValue(result)
            );
            Assert.AreEqual(
                OfficerRank.Admiral,
                trigger.Contract.Argument("Rank").GetValue(result)
            );
            result.PreviousRank = OfficerRank.None;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void GetBindingArguments_DeclaredFields_DeriveNamesWithoutPublishingInheritedFieldsAgain()
        {
            foreach (var contract in ResultContract.All.Values)
                Assert.AreEqual(contract.Name + "Result", contract.ResultType.Name);
            Assert.AreEqual(
                typeof(OfficerRankChangedResult),
                ResultContract.All["OfficerRankChanged"].ResultType
            );
            Assert.AreEqual(
                typeof(SpaceCombatCompletedResult),
                ResultContract.All["SpaceCombatCompleted"].ResultType
            );
            Assert.IsFalse(ResultContract.All.ContainsKey("ForceTraining"));
            Assert.IsFalse(ResultContract.All.ContainsKey("HeadquartersCaptured"));
        }

        [Test]
        public void Matches_OfficerCommandChanged_PreservesPostOnRelief()
        {
            var trigger = SerializationHelper
                .Deserialize<GameEvent>(
                    "<GameEvent><Triggers><OfficerCommandChanged OfficerInstanceID='officer'/></Triggers></GameEvent>"
                )
                .Triggers.Single();
            var post = new Planet { InstanceID = "post" };
            var result = new OfficerCommandChangedResult
            {
                Officer = new Officer { InstanceID = "officer" },
                CommandTarget = post,
                Context = post,
            };
            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            Assert.AreSame(post, trigger.Contract.Argument("CommandTarget").GetValue(result));
            result.CommandTarget = null;
            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            Assert.IsNull(trigger.Contract.Argument("CommandTarget").GetValue(result));
            Assert.AreSame(post, trigger.Contract.Argument("Context").GetValue(result));
            result.Officer = new Officer { InstanceID = "other" };
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void GetBindingArguments_PublishedResults_RoundTripAndOmitPrivateFields()
        {
            GameEvent definition = new()
            {
                Triggers = ResultContract.All.Keys.Select(name => new GameTrigger(name)).ToList(),
            };
            foreach (GameTrigger trigger in definition.Triggers)
                trigger.SourceEventInstanceID = "origin";

            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(
                SerializationHelper.Serialize(definition)
            );

            CollectionAssert.AreEqual(
                definition.Triggers.Select(trigger => trigger.ResultType),
                restored.Triggers.Select(trigger => trigger.ResultType)
            );
            foreach (GameTrigger trigger in restored.Triggers)
            {
                Assert.AreEqual("origin", trigger.SourceEventInstanceID);
                Assert.IsTrue(typeof(GameResult).IsAssignableFrom(trigger.ResultType));
                var arguments = trigger.Contract.Arguments;
                Assert.IsFalse(arguments.ContainsKey(nameof(GameResult.ReportContext)));
                Assert.IsFalse(arguments.ContainsKey(nameof(GameResult.Tick)));
            }
        }

        [Test]
        public void Matches_ManufacturingIdle_FiltersSourceAndEntityAndResolvesTypedArguments()
        {
            var trigger = new GameTrigger("ManufacturingQueueEmptied")
            {
                Filters =
                {
                    ["ProductionPlanetInstanceID"] = "base",
                    ["ManufacturingType"] = ManufacturingType.Troop,
                },
                SourceEventInstanceID = "order",
            };
            var result = new ManufacturingQueueEmptiedResult
            {
                ProductionPlanet = new Planet { InstanceID = "base" },
                ManufacturingType = ManufacturingType.Troop,
                SourceEventInstanceID = "order",
            };
            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.SourceEventInstanceID = "other";
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
            result.SourceEventInstanceID = "order";
            result.ManufacturingType = ManufacturingType.Ship;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
            trigger.Filters.Remove("ManufacturingType");
            result.ProductionPlanet = null;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
            Assert.IsFalse(
                GameTriggerMatcher.Matches(trigger, new ManufacturingOrderPlacedResult())
            );
            var arguments = ResultContract.All["ManufacturingQueueEmptied"].Arguments;
            Assert.AreEqual(typeof(Planet), arguments["ProductionPlanet"]);
            Assert.AreEqual(typeof(ManufacturingType), arguments["ManufacturingType"]);
            Assert.AreEqual(
                ManufacturingType.Ship,
                trigger.Contract.Argument("ManufacturingType").GetValue(result)
            );
            Assert.IsFalse(ResultContract.All.ContainsKey("GameResult"));
        }

        [Test]
        public void Matches_PlanetOwnershipChangedTrigger_AppliesOwnershipFilters()
        {
            GameTrigger trigger = new GameTrigger("PlanetOwnershipChanged")
            {
                Filters =
                {
                    ["PlanetInstanceID"] = "planet",
                    ["NewOwnerFactionInstanceID"] = "alliance",
                    ["Reason"] = PlanetOwnershipChangeReason.PopularSupport,
                },
            };
            PlanetOwnershipChangedResult result = new PlanetOwnershipChangedResult
            {
                Planet = new Planet { InstanceID = "planet" },
                NewOwner = new Faction { InstanceID = "alliance" },
                Reason = PlanetOwnershipChangeReason.PopularSupport,
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.Reason = PlanetOwnershipChangeReason.None;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_IntelligenceRevealedTrigger_AppliesRecipientAndObservationFilters()
        {
            GameTrigger trigger = new GameTrigger("IntelligenceRevealed")
            {
                Filters =
                {
                    ["RecipientFactionInstanceID"] = "alliance",
                    ["ObservationInstanceID"] = "planet",
                },
            };
            IntelligenceRevealedResult result = new IntelligenceRevealedResult
            {
                Recipient = new Faction { InstanceID = "alliance" },
                Observations = new List<ISceneNode> { new Planet { InstanceID = "planet" } },
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.Observations.Clear();
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_MaintenanceRequiredTrigger_AppliesFactionFilter()
        {
            GameTrigger trigger = new GameTrigger("MaintenanceRequired")
            {
                Filters = { ["FactionInstanceID"] = "alliance" },
            };
            MaintenanceRequiredResult result = new MaintenanceRequiredResult
            {
                Faction = new Faction { InstanceID = "alliance" },
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.Faction.InstanceID = "empire";
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_HeadquartersLostTrigger_AppliesOutcomeAndFactionFilters()
        {
            GameTrigger trigger = new GameTrigger("HeadquartersLost")
            {
                Filters =
                {
                    ["PlanetInstanceID"] = "planet",
                    ["DefenderFactionInstanceID"] = "alliance",
                    ["AttackerFactionInstanceID"] = "empire",
                    ["Outcome"] = HeadquartersLossOutcome.Destroyed,
                },
                SourceEventInstanceID = "event",
            };
            HeadquartersDestroyedResult result = new HeadquartersDestroyedResult
            {
                Planet = new Planet { InstanceID = "planet" },
                Defender = new Faction { InstanceID = "alliance" },
                Attacker = new Faction { InstanceID = "empire" },
                SourceEventInstanceID = "event",
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            trigger.Filters["Outcome"] = HeadquartersLossOutcome.Captured;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void GetBindingArguments_HeadquartersLostTrigger_ExposesLossContext()
        {
            IReadOnlyDictionary<string, Type> arguments = ResultContract
                .All["HeadquartersLost"]
                .Arguments;

            Assert.AreEqual(typeof(Planet), arguments["Planet"]);
            Assert.AreEqual(typeof(Faction), arguments["Defender"]);
            Assert.AreEqual(typeof(Faction), arguments["Attacker"]);
            Assert.AreEqual(typeof(Building), arguments["Headquarters"]);
            Assert.AreEqual(typeof(HeadquartersLossOutcome), arguments["Outcome"]);
        }

        [Test]
        public void Matches_MissionStartedTrigger_AppliesTypeAndParticipantFilters()
        {
            Officer officer = new Officer { InstanceID = "officer" };
            GameTrigger trigger = new GameTrigger("MissionStarted")
            {
                Filters = { ["MissionTypeID"] = DiplomacyMission.MissionTypeID },
                Participants = new MissionParticipantFilter
                {
                    Selectors = new List<GameSelector>
                    {
                        new SelectOfficers { InstanceID = officer.InstanceID },
                    },
                },
            };
            MissionStartedResult result = new MissionStartedResult
            {
                MissionTypeID = DiplomacyMission.MissionTypeID,
                Participants = new List<IMissionParticipant> { officer },
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.Participants.Clear();
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_MissionStartedSpecialForcesSelector_AppliesActualParticipantFilter()
        {
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                OwnerInstanceID = "alliance",
            };
            GameTrigger trigger = new GameTrigger("MissionStarted")
            {
                Participants = new MissionParticipantFilter
                {
                    Selectors = new List<GameSelector>
                    {
                        new SelectSpecialForces { InstanceID = specialForces.InstanceID },
                    },
                },
            };
            MissionStartedResult result = new MissionStartedResult
            {
                Location = new Planet { InstanceID = "planet" },
                Participants = new List<IMissionParticipant> { specialForces },
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            trigger.Participants.Selectors[0] = new SelectSpecialForces
            {
                InstanceID = specialForces.InstanceID,
                PlanetInstanceID = "planet",
            };
            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            trigger.Participants.Selectors[0] = new SelectSpecialForces { InstanceID = "other" };
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_OfficerCaptureChangedTrigger_AppliesOfficerAndStateFilters()
        {
            GameTrigger trigger = new GameTrigger("OfficerCaptureChanged")
            {
                Filters = { ["OfficerInstanceID"] = "han", ["IsCaptured"] = true },
            };
            OfficerCaptureChangedResult result = new OfficerCaptureChangedResult
            {
                TargetOfficer = new Officer { InstanceID = "han" },
                IsCaptured = true,
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.IsCaptured = false;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_ForceDiscoveryChangedTrigger_AppliesOfficerAndEventTypeFilters()
        {
            GameTrigger trigger = new GameTrigger("ForceDiscoveryChanged")
            {
                Filters =
                {
                    ["OfficerInstanceID"] = "luke",
                    ["EventType"] = ForceEventType.ForceUserDiscovered,
                },
            };
            ForceDiscoveryChangedResult result = new ForceDiscoveryChangedResult
            {
                Officer = new Officer { InstanceID = "luke" },
                EventType = ForceEventType.ForceUserDiscovered,
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.EventType = ForceEventType.DiscoveringForceUser;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_UnitArrivedTrigger_AppliesIdentityAndDestinationFilters()
        {
            GameTrigger trigger = new GameTrigger("UnitArrived")
            {
                Filters = { ["UnitInstanceID"] = "officer", ["DestinationInstanceID"] = "planet" },
            };
            UnitArrivedResult result = new UnitArrivedResult
            {
                Unit = new Officer { InstanceID = "officer" },
                Destination = new Planet { InstanceID = "planet" },
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.Destination.InstanceID = "elsewhere";
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [TestCaseSource(nameof(UnitDestructionResults))]
        public void Matches_UnitDestroyedTrigger_CoversEveryDestructionPath(
            UnitDestroyedResult result,
            UnitDestructionReason reason
        )
        {
            GameTrigger trigger = new GameTrigger("UnitDestroyed")
            {
                Filters = { ["UnitInstanceID"] = "unit", ["Reason"] = reason },
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_DuelCompletedTrigger_AppliesOfficerAndSourceFilters()
        {
            GameTrigger trigger = new GameTrigger("DuelCompleted")
            {
                Filters =
                {
                    ["FirstOfficerInstanceID"] = "luke",
                    ["SecondOfficerInstanceID"] = "vader",
                },
                SourceEventInstanceID = "encounter",
            };
            DuelCompletedResult result = new DuelCompletedResult
            {
                EncounteredOfficer = new Officer { InstanceID = "luke" },
                OpposingOfficer = new Officer { InstanceID = "vader" },
                SourceEventInstanceID = "encounter",
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.SourceEventInstanceID = "other";
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_BombardmentCompletedTrigger_AppliesOutcomeFilters()
        {
            GameTrigger trigger = new GameTrigger("BombardmentCompleted")
            {
                Filters =
                {
                    ["PlanetInstanceID"] = "planet",
                    ["Type"] = BombardmentType.DestroyPlanet,
                    ["PlanetDestroyed"] = true,
                },
            };
            BombardmentCompletedResult result = new BombardmentCompletedResult
            {
                Planet = new Planet { InstanceID = "planet" },
                Type = BombardmentType.DestroyPlanet,
                PlanetDestroyed = true,
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            result.PlanetDestroyed = false;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        /// <summary>
        /// Executes unit destruction results.
        /// </summary>
        /// <returns>The result of unit destruction results.</returns>
        private static IEnumerable<TestCaseData> UnitDestructionResults()
        {
            Officer unit = new Officer { InstanceID = "unit" };
            yield return new TestCaseData(
                new UnitDestroyedResult
                {
                    DestroyedObject = unit,
                    Reason = UnitDestructionReason.Direct,
                },
                UnitDestructionReason.Direct
            );
            yield return new TestCaseData(
                new GameObjectDestroyedOnArrivalResult { DestroyedObject = unit },
                UnitDestructionReason.Arrival
            );
            yield return new TestCaseData(
                new GameObjectAutoscrappedResult { DestroyedObject = unit },
                UnitDestructionReason.Maintenance
            );
            yield return new TestCaseData(
                new GameObjectSabotagedResult { DestroyedObject = unit },
                UnitDestructionReason.Sabotage
            );
        }
    }
}
