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
                    new GameTrigger("ResearchAdvanced"),
                    new GameTrigger("MissionStarted"),
                    new GameTrigger("MissionCompleted"),
                    new GameTrigger("OfficerCaptureChanged"),
                    new GameTrigger("ForceDiscoveryChanged"),
                    new GameTrigger("UnitOwnershipChanged"),
                    new GameTrigger("UnitDestroyed"),
                    new GameTrigger("SpaceCombatCompleted"),
                    new GameTrigger("ManufacturingCompleted")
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
