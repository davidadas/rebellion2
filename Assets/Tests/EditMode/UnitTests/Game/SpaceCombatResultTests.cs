using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Results
{
    [TestFixture]
    public sealed class SpaceCombatResultTests
    {
        [Test]
        public void Serialize_Result_RoundTripsFinalStateWithoutCampaignReferences()
        {
            CapitalShip capital = new()
            {
                InstanceID = "capital",
                DisplayName = "Live capital details",
            };
            Starfighter fighter = new()
            {
                InstanceID = "fighter",
                DisplayName = "Live fighter details",
            };
            SpaceCombatResult result = new()
            {
                Winner = SpaceCombatResult.BattleOutcome.Attacker,
                AttackerOutcome = SpaceCombatResult.SideOutcome.Withdrawn,
                DefenderOutcome = SpaceCombatResult.SideOutcome.Destroyed,
                IterationsCompleted = 19,
                ShipDamage = new()
                {
                    new()
                    {
                        Ship = capital,
                        ShipInstanceID = capital.InstanceID,
                        HullBefore = 90,
                        HullAfter = 57,
                        SystemDamage = new() { Engines = 4 },
                        ComponentDamage = new[]
                        {
                            new ComponentDamageResult
                            {
                                ComponentID = "turret-instance",
                                CurrentHealth = 0.25,
                            },
                        },
                    },
                },
                FighterLosses = new()
                {
                    new()
                    {
                        Fighter = fighter,
                        FighterInstanceID = fighter.InstanceID,
                        SquadsAfter = 7,
                    },
                },
                FighterRecovery = new()
                {
                    new()
                    {
                        Fighter = fighter,
                        Carrier = capital,
                        FighterInstanceID = fighter.InstanceID,
                        CarrierInstanceID = capital.InstanceID,
                    },
                },
                WithdrawnUnits = new() { capital, fighter },
                WithdrawnUnitInstanceIDs = new() { capital.InstanceID, fighter.InstanceID },
            };
            result.ReportContext = result;

            string payload = SerializationHelper.Serialize(result);
            XElement xml = XElement.Parse(payload);

            Assert.That(
                xml.Element("ShipDamage")?.Elements().Single().Name.LocalName,
                Is.EqualTo("ShipDamageResult")
            );
            Assert.That(
                xml.Element("FighterLosses")?.Elements().Single().Name.LocalName,
                Is.EqualTo("FighterLossResult")
            );
            Assert.That(xml.Descendants("Ship"), Is.Empty);
            Assert.That(xml.Descendants("Fighter"), Is.Empty);
            Assert.That(xml.Descendants("Carrier"), Is.Empty);
            Assert.That(payload, Does.Not.Contain("Live capital details"));
            Assert.That(payload, Does.Not.Contain("Live fighter details"));

            SpaceCombatResult restored = SerializationHelper.Deserialize<SpaceCombatResult>(
                payload
            );
            ShipDamageResult damage = restored.ShipDamage.Single();
            Assert.AreEqual("capital", damage.ShipInstanceID);
            Assert.AreEqual(90, damage.HullBefore);
            Assert.AreEqual(57, damage.HullAfter);
            Assert.AreEqual(4, damage.SystemDamage.Engines);
            Assert.AreEqual("turret-instance", damage.ComponentDamage.Single().ComponentID);
            Assert.AreEqual(0.25, damage.ComponentDamage.Single().CurrentHealth);
            Assert.AreEqual("fighter", restored.FighterLosses.Single().FighterInstanceID);
            Assert.AreEqual(7, restored.FighterLosses.Single().SquadsAfter);
            Assert.AreEqual("capital", restored.FighterRecovery.Single().CarrierInstanceID);
            CollectionAssert.AreEqual(
                new[] { "capital", "fighter" },
                restored.WithdrawnUnitInstanceIDs
            );
        }
    }
}
