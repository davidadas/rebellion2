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
        [TestCase("UnitCreated", "UnitQueuedForProduction")]
        [TestCase("ManufacturingCompleted", "ManufacturingOrderPlaced")]
        [TestCase("OfficerInjured", "OfficerInjuryChanged")]
        [TestCase("ManufacturingIdle", "ManufacturingQueueEmptied")]
        public void Deserialize_DeprecatedName_WritesCanonicalName(string oldName, string name)
        {
            var definition = SerializationHelper.Deserialize<GameEvent>(
                $"<GameEvent><Triggers><{oldName} SourceEventInstanceID='origin'/></Triggers></GameEvent>"
            );
            var trigger = definition.Triggers.Single();
            Assert.AreEqual("origin", trigger.SourceEventInstanceID);
            var xml = SerializationHelper.Serialize(definition);
            StringAssert.Contains("<" + name + " ", xml);
            StringAssert.DoesNotContain("<" + oldName + " ", xml);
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
                ((BlockadeChangedTrigger)definition.Triggers.Single()).IsBlockaded
            );
            StringAssert.Contains(
                $"IsBlockaded=\"{expected}\"",
                SerializationHelper.Serialize(definition)
            );
        }

        [Test]
        public void Triggers_AuthoredContracts_RoundTripConcreteTypesAndBindings()
        {
            GameEvent gameEvent = new GameEvent
            {
                Triggers = new List<GameTrigger>
                {
                    new PlanetOwnershipChangedTrigger(),
                    new IntelligenceRevealedTrigger(),
                    new MaintenanceRequiredTrigger(),
                    new HeadquartersLostTrigger { Outcome = HeadquartersLossOutcome.Destroyed },
                    new ResearchAdvancedTrigger(),
                    new MissionStartedTrigger(),
                    new MissionCompletedTrigger(),
                    new OfficerCaptureChangedTrigger(),
                    new ForceDiscoveryChangedTrigger(),
                    new UnitOwnershipChangedTrigger(),
                    new UnitDestroyedTrigger(),
                    new SpaceCombatCompletedTrigger(),
                    new ManufacturingCompletedTrigger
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
                gameEvent.Triggers.Select(trigger => trigger.GetType()),
                restored.Triggers.Select(trigger => trigger.GetType())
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
                    new MissionCompletedTrigger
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

            MissionCompletedTrigger trigger = restored.Triggers.Single() as MissionCompletedTrigger;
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
