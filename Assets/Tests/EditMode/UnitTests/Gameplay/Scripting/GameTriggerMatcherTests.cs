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
                GameTriggerArguments.Get(trigger.ResultType, "PreviousRank").Resolve(result)
            );
            Assert.AreEqual(
                OfficerRank.Admiral,
                GameTriggerArguments.Get(trigger.ResultType, "Rank").Resolve(result)
            );
            result.PreviousRank = OfficerRank.None;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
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
            Assert.AreSame(
                post,
                GameTriggerArguments.Get(trigger.ResultType, "CommandTarget").Resolve(result)
            );
            result.CommandTarget = null;
            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
            Assert.IsNull(
                GameTriggerArguments.Get(trigger.ResultType, "CommandTarget").Resolve(result)
            );
            Assert.AreSame(
                post,
                GameTriggerArguments.Get(trigger.ResultType, "Context").Resolve(result)
            );
            result.Officer = new Officer { InstanceID = "other" };
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_ManufacturingIdle_FiltersSourceAndEntityAndResolvesTypedArguments()
        {
            var trigger = new ManufacturingQueueEmptiedTrigger
            {
                ProductionPlanetInstanceID = "base",
                ManufacturingType = ManufacturingType.Troop,
                SourceEventInstanceID = "order",
            };
            var result = new ManufacturingIdleResult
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
            trigger.ManufacturingType = null;
            result.ProductionPlanet = null;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, new ManufacturingDeployedResult()));
            var arguments = GameTriggerMatcher.GetBindingArguments(trigger);
            Assert.AreEqual(typeof(Planet), arguments["ProductionPlanet"]);
            Assert.AreEqual(typeof(ManufacturingType), arguments["ManufacturingType"]);
            Assert.AreEqual(
                ManufacturingType.Ship,
                GameTriggerArguments.Get(trigger.ResultType, "ManufacturingType").Resolve(result)
            );
        }

        [Test]
        public void Matches_PlanetOwnershipChangedTrigger_AppliesOwnershipFilters()
        {
            PlanetOwnershipChangedTrigger trigger = new PlanetOwnershipChangedTrigger
            {
                PlanetInstanceID = "planet",
                NewOwnerFactionInstanceID = "alliance",
                Reason = PlanetOwnershipChangeReason.PopularSupport,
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
            IntelligenceRevealedTrigger trigger = new IntelligenceRevealedTrigger
            {
                RecipientFactionInstanceID = "alliance",
                ObservationInstanceID = "planet",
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
            MaintenanceRequiredTrigger trigger = new MaintenanceRequiredTrigger
            {
                FactionInstanceID = "alliance",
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
            HeadquartersLostTrigger trigger = new HeadquartersLostTrigger
            {
                PlanetInstanceID = "planet",
                DefenderFactionInstanceID = "alliance",
                AttackerFactionInstanceID = "empire",
                Outcome = HeadquartersLossOutcome.Destroyed,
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
            trigger.Outcome = HeadquartersLossOutcome.Captured;
            Assert.IsFalse(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void GetBindingArguments_HeadquartersLostTrigger_ExposesLossContext()
        {
            IReadOnlyDictionary<string, Type> arguments = GameTriggerMatcher.GetBindingArguments(
                new HeadquartersLostTrigger()
            );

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
            MissionStartedTrigger trigger = new MissionStartedTrigger
            {
                MissionTypeID = DiplomacyMission.MissionTypeID,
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
            MissionStartedTrigger trigger = new MissionStartedTrigger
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
            OfficerCaptureChangedTrigger trigger = new OfficerCaptureChangedTrigger
            {
                OfficerInstanceID = "han",
                IsCaptured = true,
            };
            OfficerCaptureStateResult result = new OfficerCaptureStateResult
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
            ForceDiscoveryChangedTrigger trigger = new ForceDiscoveryChangedTrigger
            {
                OfficerInstanceID = "luke",
                EventType = ForceEventType.ForceUserDiscovered,
            };
            ForceDiscoveryResult result = new ForceDiscoveryResult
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
            UnitArrivedTrigger trigger = new UnitArrivedTrigger
            {
                UnitInstanceID = "officer",
                DestinationInstanceID = "planet",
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
            GameObjectDestroyedResult result,
            UnitDestructionReason reason
        )
        {
            UnitDestroyedTrigger trigger = new UnitDestroyedTrigger
            {
                UnitInstanceID = "unit",
                Reason = reason,
            };

            Assert.IsTrue(GameTriggerMatcher.Matches(trigger, result));
        }

        [Test]
        public void Matches_DuelCompletedTrigger_AppliesOfficerAndSourceFilters()
        {
            DuelCompletedTrigger trigger = new DuelCompletedTrigger
            {
                FirstOfficerInstanceID = "luke",
                SecondOfficerInstanceID = "vader",
                SourceEventInstanceID = "encounter",
            };
            DuelResult result = new DuelResult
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
            BombardmentCompletedTrigger trigger = new BombardmentCompletedTrigger
            {
                PlanetInstanceID = "planet",
                Type = BombardmentType.DestroyPlanet,
                PlanetDestroyed = true,
            };
            BombardmentResult result = new BombardmentResult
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
                new GameObjectDestroyedResult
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
