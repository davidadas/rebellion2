using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Scripting;

namespace Rebellion.Tests.Game.GameEvents
{
    [TestFixture]
    public sealed class GameEventTests
    {
        /// <summary>
        /// Verifies that uncategorized in-memory events default to None.
        /// </summary>
        [Test]
        public void Category_NewEvent_DefaultsToNone()
        {
            Assert.AreEqual(GameEventCategory.None, new GameEvent().Category);
        }

        /// <summary>
        /// Verifies that definitions without a category remain valid.
        /// </summary>
        [Test]
        public void Category_OmittedAttribute_DefaultsToNone()
        {
            GameEvent gameEvent = SerializationHelper.Deserialize<GameEvent>(
                "<GameEvent><InstanceID>EVENT</InstanceID></GameEvent>"
            );

            Assert.AreEqual(GameEventCategory.None, gameEvent.Category);
        }

        /// <summary>
        /// Verifies that each supported category is preserved as an XML attribute.
        /// </summary>
        /// <param name="category">The category to persist.</param>
        [TestCase(GameEventCategory.None)]
        [TestCase(GameEventCategory.Story)]
        [TestCase(GameEventCategory.Disaster)]
        public void Category_AuthoredValue_RoundTripsAttribute(GameEventCategory category)
        {
            GameEvent gameEvent = new GameEvent { InstanceID = "EVENT", Category = category };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            Assert.AreEqual(category.ToString(), XElement.Parse(xml).Attribute("Category")?.Value);
            Assert.AreEqual(category, restored.Category);
        }

        [Test]
        public void Conditionals_AuthoredAliases_RoundTripConcreteTypes()
        {
            GameEvent gameEvent = new GameEvent
            {
                InstanceID = "EVENT_TEST",
                Conditionals = new List<GameConditional>
                {
                    new TickCountConditional
                    {
                        Ticks = 30,
                        Comparison = ComparisonOperator.GreaterThan,
                    },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            XElement serialized = XElement.Parse(xml).Descendants("TickCount").Single();
            Assert.AreEqual("GreaterThan", serialized.Attribute("Comparison")?.Value);
            Assert.AreEqual("30", serialized.Attribute("Ticks")?.Value);
            Assert.IsFalse(xml.Contains("<TickCountConditional"));
            TickCountConditional conditional =
                restored.Conditionals.Single() as TickCountConditional;
            Assert.IsNotNull(conditional);
            Assert.AreEqual(30, conditional.Ticks);
            Assert.AreEqual(ComparisonOperator.GreaterThan, conditional.Comparison);
        }

        [Test]
        public void IsActive_AuthoredNodeInstanceID_RoundTrips()
        {
            GameEvent gameEvent = new GameEvent
            {
                Conditionals = new List<GameConditional>
                {
                    new IsActiveConditional { NodeInstanceID = "DARTH_VADER" },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            XElement serialized = XElement.Parse(xml).Descendants("IsActive").Single();
            Assert.AreEqual("DARTH_VADER", serialized.Attribute("NodeInstanceID")?.Value);
            IsActiveConditional conditional = restored.Conditionals.Single() as IsActiveConditional;
            Assert.IsNotNull(conditional);
            Assert.AreEqual("DARTH_VADER", conditional.NodeInstanceID);
        }

        [Test]
        public void IsAtLocation_BindingValues_RoundTripAsChildElements()
        {
            GameEvent gameEvent = new GameEvent
            {
                Conditionals = new List<GameConditional>
                {
                    new IsAtLocationConditional
                    {
                        UnitBinding = "$unit",
                        LocationBinding = "$location",
                    },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            XElement isAtLocation = XElement.Parse(xml).Descendants("IsAtLocation").Single();
            Assert.AreEqual("$unit", isAtLocation.Element("UnitBinding")?.Value);
            Assert.AreEqual("$location", isAtLocation.Element("LocationBinding")?.Value);
            Assert.IsNull(isAtLocation.Attribute("UnitBinding"));
            Assert.IsNull(isAtLocation.Attribute("LocationBinding"));
            IsAtLocationConditional conditional =
                restored.Conditionals.Single() as IsAtLocationConditional;
            Assert.IsNotNull(conditional);
            Assert.AreEqual("$unit", conditional.UnitBinding);
            Assert.AreEqual("$location", conditional.LocationBinding);
        }

        [Test]
        public void RelationshipConditionals_SelectorBindings_RoundTripInline()
        {
            GameEvent gameEvent = new GameEvent
            {
                Conditionals = new List<GameConditional>
                {
                    new ShareParentConditional
                    {
                        Selectors = new List<GameSelector>
                        {
                            new SelectBinding { Binding = "$participants" },
                        },
                    },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            XElement shareParent = XElement.Parse(xml).Descendants("ShareParent").Single();
            Assert.AreEqual(
                "$participants",
                shareParent.Element("SelectBinding")?.Attribute("Binding")?.Value
            );
            ShareParentConditional conditional =
                restored.Conditionals.Single() as ShareParentConditional;
            Assert.IsNotNull(conditional);
            Assert.AreEqual(
                "$participants",
                ((SelectBinding)conditional.Selectors.Single()).Binding
            );
        }

        [Test]
        public void HasOfficerTrait_OfficerBinding_RoundTripsAttribute()
        {
            GameEvent gameEvent = new GameEvent
            {
                Conditionals = new List<GameConditional>
                {
                    new HasOfficerTraitConditional
                    {
                        OfficerBinding = "$officer",
                        TraitID = "DUELIST",
                    },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            XElement trait = XElement.Parse(xml).Descendants("HasOfficerTrait").Single();
            Assert.AreEqual("$officer", trait.Attribute("OfficerBinding")?.Value);
            Assert.AreEqual("DUELIST", trait.Attribute("TraitID")?.Value);
            HasOfficerTraitConditional conditional =
                restored.Conditionals.Single() as HasOfficerTraitConditional;
            Assert.IsNotNull(conditional);
            Assert.AreEqual("$officer", conditional.OfficerBinding);
            Assert.AreEqual("DUELIST", conditional.TraitID);
        }

        [Test]
        public void IsForceSensitive_OfficerBinding_RoundTripsAttribute()
        {
            GameEvent gameEvent = new GameEvent
            {
                Conditionals = new List<GameConditional>
                {
                    new IsForceSensitiveConditional { OfficerBinding = "$officer" },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            XElement forceSensitive = XElement.Parse(xml).Descendants("IsForceSensitive").Single();
            Assert.AreEqual("$officer", forceSensitive.Attribute("OfficerBinding")?.Value);
            IsForceSensitiveConditional conditional =
                restored.Conditionals.Single() as IsForceSensitiveConditional;
            Assert.IsNotNull(conditional);
            Assert.AreEqual("$officer", conditional.OfficerBinding);
        }

        [Test]
        public void EvaluateEventVariable_CompareToVariable_RoundTripsAttribute()
        {
            GameEvent gameEvent = new GameEvent
            {
                Conditionals = new List<GameConditional>
                {
                    new EvaluateEventVariableConditional
                    {
                        Key = "bounty.roll",
                        Comparison = ComparisonOperator.LessThanOrEqual,
                        CompareToVariable = "bounty.chance",
                    },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            StringAssert.Contains("CompareToVariable=\"bounty.chance\"", xml);
            EvaluateEventVariableConditional conditional =
                restored.Conditionals.Single() as EvaluateEventVariableConditional;
            Assert.IsNotNull(conditional);
            Assert.AreEqual("bounty.chance", conditional.CompareToVariable);
            Assert.IsFalse(conditional.CompareTo.HasValue);
        }

        [Test]
        public void CompositeConditionals_Default_RoundTripWithoutCollectionWrappers()
        {
            GameEvent gameEvent = new GameEvent
            {
                Conditionals = new List<GameConditional>
                {
                    new NotConditional
                    {
                        Conditionals = new List<GameConditional>
                        {
                            new AnyConditional
                            {
                                Conditionals = new List<GameConditional>
                                {
                                    new IsCapturedConditional
                                    {
                                        OfficerInstanceID = "LUKE_SKYWALKER",
                                    },
                                    new IsInTransitConditional
                                    {
                                        UnitInstanceID = "LUKE_SKYWALKER",
                                    },
                                },
                            },
                        },
                    },
                },
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            XElement root = XElement.Parse(xml);
            XElement notElement = root.Element("Conditionals")?.Element("Not");
            XElement anyElement = notElement?.Element("Any");
            Assert.IsNotNull(anyElement?.Element("IsCaptured"));
            Assert.IsNull(notElement?.Element("Conditionals"));
            Assert.IsNull(anyElement.Element("Conditionals"));
            NotConditional not = (NotConditional)restored.Conditionals.Single();
            AnyConditional any = (AnyConditional)not.Conditionals.Single();
            Assert.AreEqual(2, any.Conditionals.Count);
        }

        [Test]
        public void MaximumActivations_AuthoredValue_RoundTripsAttribute()
        {
            GameEvent gameEvent = new GameEvent
            {
                InstanceID = "LIMITED_EVENT",
                MaximumActivations = 5,
            };

            string xml = SerializationHelper.Serialize(gameEvent);
            GameEvent restored = SerializationHelper.Deserialize<GameEvent>(xml);

            Assert.AreEqual(5, restored.MaximumActivations);
        }
    }
}
