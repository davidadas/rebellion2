using System;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Units
{
    [TestFixture]
    public sealed class OfficerTraitDefinitionTests
    {
        [TestCase("LeadershipBonusPercent", "50")]
        [TestCase("PersonnelTravelTimePercent", "50")]
        [TestCase("SharesPersonnelTravelTimeModifier", "true")]
        public void Deserialize_RetiredTraitElement_RejectsTheDefinition(string field, string value)
        {
            string xml = $"<Trait ID=\"test\"><{field}>{value}</{field}></Trait>";

            Assert.Throws<InvalidOperationException>(() =>
                SerializationHelper.Deserialize<OfficerTraitDefinition>(xml)
            );
        }

        [Test]
        public void SerializeDeserialize_TravelModifier_PreservesSignedChanges()
        {
            OfficerTraitDefinition trait = new()
            {
                ID = "travel",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.PersonnelTravelTime,
                        Amount = -3,
                        Percent = 25,
                        Scope = OfficerTraitModifierScope.Group,
                    },
                },
            };

            OfficerTraitDefinition restored =
                SerializationHelper.Deserialize<OfficerTraitDefinition>(
                    SerializationHelper.Serialize(trait)
                );

            OfficerTraitModifier travel = restored.Modifiers.Single();
            Assert.AreEqual(-3, travel.Amount);
            Assert.AreEqual(25, travel.Percent);
            Assert.AreEqual(OfficerTraitModifierScope.Group, travel.Scope);
        }

        [Test]
        public void SerializeDeserialize_SignedModifiers_PreservesValues()
        {
            OfficerTraitDefinition trait = new()
            {
                ID = "veteran",
                Description = "An experienced officer.",
                DisplayImagePath = "Pack/Shared/Artwork/veteran.png",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.Combat,
                        Amount = 10,
                        Percent = -25,
                    },
                    new() { Stat = OfficerTraitStat.Diplomacy, Amount = -10 },
                },
            };

            OfficerTraitDefinition restored =
                SerializationHelper.Deserialize<OfficerTraitDefinition>(
                    SerializationHelper.Serialize(trait)
                );

            Assert.AreEqual("veteran", restored.ID);
            Assert.AreEqual(trait.Description, restored.Description);
            Assert.AreEqual(trait.DisplayImagePath, restored.DisplayImagePath);
            Assert.AreEqual(2, restored.Modifiers.Count);
            Assert.AreEqual(10, restored.Modifiers[0].Amount);
            Assert.AreEqual(-25, restored.Modifiers[0].Percent);
            Assert.AreEqual(-10, restored.Modifiers[1].Amount);
            Assert.IsNull(restored.Modifiers[1].Percent);
        }
    }
}
