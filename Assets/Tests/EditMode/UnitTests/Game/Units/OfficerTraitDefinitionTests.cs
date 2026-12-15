using System.Linq;
using NUnit.Framework;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Units
{
    [TestFixture]
    public sealed class OfficerTraitDefinitionTests
    {
        [Test]
        public void Deserialize_DeprecatedLeadershipBonus_ConvertsToModifier()
        {
            OfficerTraitDefinition trait = SerializationHelper.Deserialize<OfficerTraitDefinition>(
                "<Trait ID=\"leadership\"><LeadershipBonusPercent>50</LeadershipBonusPercent></Trait>"
            );

            OfficerTraitModifier modifier = trait.Modifiers.Single();
            Assert.AreEqual(OfficerTraitStat.Leadership, modifier.Stat);
            Assert.AreEqual(50, modifier.Percent);
            Assert.IsNull(modifier.Amount);
        }

        [Test]
        public void Serialize_DeprecatedLeadershipBonus_WritesOnlyModifiers()
        {
            OfficerTraitDefinition trait = SerializationHelper.Deserialize<OfficerTraitDefinition>(
                "<Trait ID=\"leadership\"><LeadershipBonusPercent>50</LeadershipBonusPercent></Trait>"
            );

            string xml = SerializationHelper.Serialize(trait);
            OfficerTraitDefinition restored =
                SerializationHelper.Deserialize<OfficerTraitDefinition>(xml);

            StringAssert.DoesNotContain("LeadershipBonusPercent", xml);
            Assert.AreEqual(50, restored.Modifiers.Single().Percent);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Deserialize_MixedDefinitions_PreservesBothRegardlessOfOrder(bool legacyFirst)
        {
            const string legacy = "<LeadershipBonusPercent>50</LeadershipBonusPercent>";
            const string modifiers =
                "<Modifiers><Modifier Stat=\"Combat\" Amount=\"-10\" Percent=\"25\"/></Modifiers>";

            OfficerTraitDefinition trait = SerializationHelper.Deserialize<OfficerTraitDefinition>(
                "<Trait ID=\"mixed\">"
                    + (legacyFirst ? legacy + modifiers : modifiers + legacy)
                    + "</Trait>"
            );

            Assert.AreEqual(2, trait.Modifiers.Count);
            Assert.AreEqual(
                50,
                trait
                    .Modifiers.Single(modifier => modifier.Stat == OfficerTraitStat.Leadership)
                    .Percent
            );
            OfficerTraitModifier combat = trait.Modifiers.Single(modifier =>
                modifier.Stat == OfficerTraitStat.Combat
            );
            Assert.AreEqual(-10, combat.Amount);
            Assert.AreEqual(25, combat.Percent);
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void Deserialize_DeprecatedTravelFields_ConvertsRegardlessOfElementOrder(
            bool legacyFirst,
            bool sharingFirst
        )
        {
            const string percent = "<PersonnelTravelTimePercent>50</PersonnelTravelTimePercent>";
            const string sharing =
                "<SharesPersonnelTravelTimeModifier>true</SharesPersonnelTravelTimeModifier>";
            const string modifiers =
                "<Modifiers><Modifier Stat=\"Combat\" Amount=\"10\"/></Modifiers>";
            string legacy = sharingFirst ? sharing + percent : percent + sharing;

            OfficerTraitDefinition trait = SerializationHelper.Deserialize<OfficerTraitDefinition>(
                "<Trait ID=\"travel\">"
                    + (legacyFirst ? legacy + modifiers : modifiers + legacy)
                    + "</Trait>"
            );

            Assert.AreEqual(2, trait.Modifiers.Count);
            OfficerTraitModifier travel = trait.Modifiers.Single(modifier =>
                modifier.Stat == OfficerTraitStat.PersonnelTravelTime
            );
            Assert.AreEqual(-50, travel.Percent);
            Assert.AreEqual(OfficerTraitModifierScope.Group, travel.Scope);
        }

        [Test]
        public void Serialize_DeprecatedTravelFields_WritesOnlyModifierForm()
        {
            OfficerTraitDefinition trait = SerializationHelper.Deserialize<OfficerTraitDefinition>(
                "<Trait ID=\"travel\"><PersonnelTravelTimePercent>50</PersonnelTravelTimePercent>"
                    + "<SharesPersonnelTravelTimeModifier>true</SharesPersonnelTravelTimeModifier></Trait>"
            );

            string xml = SerializationHelper.Serialize(trait);
            OfficerTraitDefinition restored =
                SerializationHelper.Deserialize<OfficerTraitDefinition>(xml);

            StringAssert.DoesNotContain("PersonnelTravelTimePercent", xml);
            StringAssert.DoesNotContain("SharesPersonnelTravelTimeModifier", xml);
            StringAssert.DoesNotContain("AppliesToCompanions", xml);
            OfficerTraitModifier travel = restored.Modifiers.Single();
            Assert.AreEqual(OfficerTraitStat.PersonnelTravelTime, travel.Stat);
            Assert.AreEqual(-50, travel.Percent);
            Assert.AreEqual(OfficerTraitModifierScope.Group, travel.Scope);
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
