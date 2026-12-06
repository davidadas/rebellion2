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
                        Participants = new List<GameSelector>
                        {
                            new SelectOfficers { InstanceID = "LUKE_SKYWALKER" },
                            new SelectSpecialForces { OwnerFactionInstanceID = "FNALL1" },
                        },
                    },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            MissionCompletedTrigger trigger = restored.Triggers.Single() as MissionCompletedTrigger;
            Assert.IsNotNull(trigger);
            Assert.AreEqual("LUKE_SKYWALKER", ((SelectOfficers)trigger.Participants[0]).InstanceID);
            Assert.AreEqual(
                "FNALL1",
                ((SelectSpecialForces)trigger.Participants[1]).OwnerFactionInstanceID
            );
        }
    }
}
