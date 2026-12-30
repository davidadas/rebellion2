using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Scripting;

namespace Rebellion.Tests.Game.Scripting
{
    [TestFixture]
    public class GameTriggerTests
    {
        [TestCase("UprisingStarted", "PlanetUprisingStarted")]
        [TestCase("UprisingEnded", "PlanetUprisingEnded")]
        [TestCase("ResearchAdvanced", "ResearchOrdered")]
        [TestCase("ForceDiscoveryChanged", "ForceDiscovery")]
        [TestCase("OfficerCaptureChanged", "OfficerCaptureState")]
        [TestCase("UnitCreated", "GameObjectCreated")]
        [TestCase("UnitDestroyed", "GameObjectDestroyed")]
        [TestCase("DuelCompleted", "Duel")]
        [TestCase("SpaceCombatCompleted", "SpaceCombat")]
        [TestCase("BombardmentCompleted", "Bombardment")]
        [TestCase("PlanetaryAssaultCompleted", "PlanetaryAssault")]
        [TestCase("ManufacturingCompleted", "ManufacturingDeployed")]
        public void Deserialize_DeprecatedName_WritesCanonicalName(string oldName, string name)
        {
            var definition = SerializationHelper.Deserialize<GameEvent>(
                $"<GameEvent><Triggers><{oldName} SourceEventInstanceID='origin'/></Triggers></GameEvent>"
            );
            Assert.IsTrue(ResultContract.IsDeprecated(oldName));
            Assert.IsFalse(ResultContract.IsDeprecated(name));
            var trigger = definition.Triggers.Single();
            Assert.AreEqual(ResultContract.All[name].ResultType, trigger.ResultType);
            Assert.AreEqual("origin", trigger.SourceEventInstanceID);
            var xml = SerializationHelper.Serialize(definition);
            StringAssert.Contains("<" + name + " ", xml);
            StringAssert.DoesNotContain("<" + oldName + " ", xml);
        }

        [TestCase("<GameResult/>")]
        [TestCase("<ManufacturingIdle MinCount='1'/>")]
        [TestCase("<OfficerRankChanged Tick='2'/>")]
        public void Deserialize_UnpublishedResultOrFilter_RejectsSubscription(string subscription)
        {
            Assert.Throws<InvalidOperationException>(() =>
                SerializationHelper.Deserialize<GameEvent>(
                    $"<GameEvent><Triggers>{subscription}</Triggers></GameEvent>"
                )
            );
        }

        [TestCase("1", "true")]
        [TestCase("0", "false")]
        [TestCase("True", "true")]
        [TestCase("False", "false")]
        public void Deserialize_BooleanFilter_RoundTripsSchemaValue(string input, string expected)
        {
            var definition = SerializationHelper.Deserialize<GameEvent>(
                $"<GameEvent><Triggers><BlockadeChanged IsBlockaded='{input}'/></Triggers></GameEvent>"
            );
            Assert.AreEqual(
                bool.Parse(expected),
                definition.Triggers.Single().Filters["IsBlockaded"]
            );
            StringAssert.Contains(
                $"IsBlockaded=\"{expected}\"",
                SerializationHelper.Serialize(definition)
            );
        }

        [Test]
        public void Triggers_AllPublishedFilters_PreserveTypedValuesAfterSerialization()
        {
            foreach (var contract in ResultContract.All.Values)
            {
                var trigger = new GameTrigger(contract.Name);
                foreach (var filter in contract.Filters)
                {
                    var type = filter.Value.Type;
                    trigger.Filters.Add(
                        filter.Key,
                        type == typeof(string) ? "id & <other>"
                            : type == typeof(bool) ? false
                            : type.IsEnum ? Enum.GetValues(type).GetValue(0)
                            : Activator.CreateInstance(type)
                    );
                }
                var definition = new GameEvent { Triggers = { trigger } };
                var restored = SerializationHelper
                    .Deserialize<GameEvent>(SerializationHelper.Serialize(definition))
                    .Triggers.Single();
                Assert.AreEqual(trigger.ResultType, restored.ResultType, contract.Name);
                CollectionAssert.AreEquivalent(trigger.Filters, restored.Filters, contract.Name);
            }
        }

        [Test]
        public void Triggers_AuthoredContracts_RoundTripConcreteTypesAndBindings()
        {
            GameEvent gameEvent = new GameEvent
            {
                Triggers = new List<GameTrigger>
                {
                    new GameTrigger("PlanetOwnershipChanged"),
                    new GameTrigger("IntelligenceRevealed"),
                    new GameTrigger("MaintenanceRequired"),
                    new GameTrigger("HeadquartersLost")
                    {
                        Filters = { ["Outcome"] = HeadquartersLossOutcome.Destroyed },
                    },
                    new GameTrigger("ResearchOrdered"),
                    new GameTrigger("MissionStarted"),
                    new GameTrigger("MissionCompleted"),
                    new GameTrigger("OfficerCaptureState"),
                    new GameTrigger("ForceDiscovery"),
                    new GameTrigger("UnitOwnershipChanged"),
                    new GameTrigger("GameObjectDestroyed"),
                    new GameTrigger("SpaceCombat"),
                    new GameTrigger("ManufacturingDeployed")
                    {
                        Bindings = new List<GameBinding>
                        {
                            new GameBinding { Argument = "DeployedObject", As = "unit" },
                        },
                    },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            CollectionAssert.AreEqual(
                gameEvent.Triggers.Select(trigger => trigger.ResultType),
                restored.Triggers.Select(trigger => trigger.ResultType)
            );
            GameBinding binding = restored.Triggers.Last().Bindings.Single();
            Assert.AreEqual("DeployedObject", binding.Argument);
            Assert.AreEqual("unit", binding.As);
            Assert.IsFalse(xml.Contains("Trigger>"));
        }

        [Test]
        public void Triggers_MissionParticipantSelectors_RoundTripConcreteTypes()
        {
            GameEvent gameEvent = new GameEvent
            {
                Triggers = new List<GameTrigger>
                {
                    new GameTrigger("MissionCompleted")
                    {
                        Participants = new MissionParticipantFilter
                        {
                            Selectors = new List<GameSelector>
                            {
                                new SelectOfficers { InstanceID = "LUKE_SKYWALKER" },
                                new SelectSpecialForces { OwnerFactionInstanceID = "FNALL1" },
                            },
                        },
                    },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            GameTrigger trigger = restored.Triggers.Single();
            Assert.IsNotNull(trigger);
            Assert.AreEqual(
                "LUKE_SKYWALKER",
                ((SelectOfficers)trigger.Participants.Selectors[0]).InstanceID
            );
            Assert.AreEqual(
                "FNALL1",
                ((SelectSpecialForces)trigger.Participants.Selectors[1]).OwnerFactionInstanceID
            );
            StringAssert.DoesNotContain("Match=", xml);
            StringAssert.DoesNotContain("<Units>", xml);
        }

        [Test]
        public void Deserialize_DeprecatedMissionParticipantList_RejectsTheEvent()
        {
            const string xml =
                "<GameEvent><Triggers><MissionStarted><Participants><Units><Unit UnitInstanceID='FIRST'/></Units></Participants></MissionStarted></Triggers></GameEvent>";

            Assert.Throws<InvalidOperationException>(() =>
                SerializationHelper.Deserialize<GameEvent>(xml)
            );
        }
    }
}
