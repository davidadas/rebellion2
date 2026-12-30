using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Schema;
using NUnit.Framework;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using UnityEngine;

namespace Rebellion.Tests.Game.GameEvents
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class GameEventSchemaTests
    {
        [Test]
        public void Validate_StandaloneResultFilters_OfferOnlySupportedEnumValues()
        {
            XmlSchemaSet schema = new();
            schema.Add(
                null,
                Path.Combine(
                    Application.dataPath,
                    "Content",
                    "Application",
                    "Schemas",
                    "game-events.xsd"
                )
            );
            schema.Compile();
            foreach (var contract in ResultContract.All.Values)
            {
                var type = (XmlSchemaComplexType)
                    schema.GlobalTypes[new XmlQualifiedName(contract.Name + "TriggerType")];
                foreach (var filter in contract.Filters)
                {
                    var valueType = filter.Value.Type;
                    if (!valueType.IsEnum)
                        continue;
                    var field = (XmlSchemaAttribute)
                        type.AttributeUses[new XmlQualifiedName(filter.Key)];
                    var restriction = (XmlSchemaSimpleTypeRestriction)
                        field.AttributeSchemaType.Content;
                    // Idle queues exist only for actual production categories.
                    var expected = Enum.GetNames(valueType)
                        .Where(name =>
                            valueType != typeof(ManufacturingType)
                            || name != nameof(ManufacturingType.None)
                        );
                    CollectionAssert.AreEquivalent(
                        expected,
                        restriction.Facets.OfType<XmlSchemaEnumerationFacet>().Select(f => f.Value),
                        contract.Name + "." + filter.Key
                    );
                }
            }
        }

        /// <summary>
        /// Verifies that the category is optional and accepts only supported classifications.
        /// </summary>
        /// <param name="attribute">The optional category attribute.</param>
        [TestCase("")]
        [TestCase(" Category=\"None\"")]
        [TestCase(" Category=\"Story\"")]
        [TestCase(" Category=\"Disaster\"")]
        public void Validate_OptionalEventCategory_AcceptsDocument(string attribute)
        {
            string xml =
                $"<GameEvents><GameEvent{attribute}><InstanceID>EVENT</InstanceID>"
                + "<Schedule><At Tick=\"1\"/></Schedule></GameEvent></GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        /// <summary>
        /// Verifies that invalid category names cannot enter authored content.
        /// </summary>
        /// <param name="category">The unsupported category.</param>
        [TestCase("Random")]
        [TestCase("story")]
        [TestCase("")]
        [TestCase("1")]
        public void Validate_UnknownEventCategory_RejectsDocument(string category)
        {
            string xml =
                $"<GameEvents><GameEvent Category=\"{category}\"><InstanceID>EVENT</InstanceID>"
                + "<Schedule><At Tick=\"1\"/></Schedule></GameEvent></GameEvents>";

            Assert.Throws<XmlSchemaValidationException>(() => Validate(xml));
        }

        [Test]
        public void Validate_MissionParticipantAndDuelSelectors_AcceptsDirectCollections()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>SELECTED_DUEL</InstanceID>
    <Triggers>
      <MissionStarted>
        <Participants>
          <SelectOfficers InstanceID=""OFFICER""/>
          <SelectSpecialForces InstanceID=""SPECIAL_FORCES""/>
        </Participants>
      </MissionStarted>
      <DuelCompleted SourceEventInstanceID=""SELECTED_DUEL"">
        <Bindings>
          <Bind Argument=""EncounteredParticipant"" As=""$participant""/>
          <Bind Argument=""OpposingParticipant"" As=""$opponent""/>
          <Bind Argument=""EncounteredParticipantDefeated"" As=""$participantDefeated""/>
          <Bind Argument=""OpposingParticipantDefeated"" As=""$opponentDefeated""/>
        </Bindings>
      </DuelCompleted>
    </Triggers>
    <Actions>
      <TriggerDuel>
        <Combatants>
          <SelectOfficers InstanceID=""OFFICER""/>
          <SelectSpecialForces InstanceID=""SPECIAL_FORCES""/>
        </Combatants>
      </TriggerDuel>
      <If>
        <Conditionals>
          <EvaluateBinding Binding=""$opponentDefeated"" Comparison=""Equal"" CompareTo=""true""/>
        </Conditionals>
        <Actions>
          <PlayVideo Path=""Story/duel-victory.mp4""/>
        </Actions>
      </If>
    </Actions>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_HeadquartersLostTrigger_AcceptsOutcomeAndBindings()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>HEADQUARTERS_DESTROYED</InstanceID>
    <Triggers>
      <HeadquartersLost DefenderFactionInstanceID=""FNEMP1"" Outcome=""Destroyed"">
        <Bindings>
          <Bind Argument=""Planet"" As=""$location""/>
          <Bind Argument=""Headquarters"" As=""$headquarters""/>
          <Bind Argument=""Defender"" As=""$defender""/>
        </Bindings>
      </HeadquartersLost>
    </Triggers>
    <Actions>
      <SendMessage RecipientFactionBinding=""$defender"" LocationBinding=""$location"">
        <Subject>Headquarters lost</Subject>
      </SendMessage>
    </Actions>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_DeprecatedMissionParticipantFields_RejectsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>LEGACY_PARTICIPANTS</InstanceID>
    <Triggers>
      <MissionStarted>
        <Participants>
          <Units>
            <Unit UnitInstanceID=""FIRST""/>
            <Unit UnitInstanceID=""SECOND""/>
          </Units>
        </Participants>
      </MissionStarted>
    </Triggers>
  </GameEvent>
</GameEvents>";

            Assert.Throws<XmlSchemaValidationException>(() => Validate(xml));
        }

        [Test]
        public void Validate_MissionParticipantMatch_RejectsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>UNSUPPORTED_PARTICIPANT_MATCH</InstanceID>
    <Triggers>
      <MissionStarted>
        <Participants Match=""Any"">
          <SelectOfficers InstanceID=""FIRST""/>
        </Participants>
      </MissionStarted>
    </Triggers>
  </GameEvent>
</GameEvents>";

            Assert.Throws<XmlSchemaValidationException>(() => Validate(xml));
        }

        [Test]
        public void Validate_LegacyFixedDuelPair_AcceptsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>FIXED_DUEL</InstanceID>
    <Schedule><At Tick=""1""/></Schedule>
    <Actions>
      <TriggerDuel FirstOfficerInstanceID=""FIRST"" SecondOfficerInstanceID=""SECOND""/>
    </Actions>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_ChangeEnergyCapacityWithOfficerSelector_RejectsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>EVENT</InstanceID>
    <Actions>
      <ChangeEnergyCapacity>
        <Amount>1</Amount>
        <SelectOfficers InstanceID=""OFFICER""/>
      </ChangeEnergyCapacity>
    </Actions>
  </GameEvent>
</GameEvents>";

            Assert.Throws<XmlSchemaValidationException>(() => Validate(xml));
        }

        [Test]
        public void Validate_ChangeOfficerRatingWithPlanetSelector_RejectsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>EVENT</InstanceID>
    <Actions>
      <ChangeOfficerRating Rating=""Combat"">
        <Amount>1</Amount>
        <SelectPlanets InstanceID=""PLANET""/>
      </ChangeOfficerRating>
    </Actions>
  </GameEvent>
</GameEvents>";

            Assert.Throws<XmlSchemaValidationException>(() => Validate(xml));
        }

        [Test]
        public void Validate_OpaqueBindingName_AcceptsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>EVENT</InstanceID>
    <Bindings>
      <Bind As=""#@$#@binding""><RollInteger Minimum=""1"" Maximum=""1""/></Bind>
    </Bindings>
    <Schedule><At Tick=""1""/></Schedule>
    <Conditionals>
      <EvaluateBinding Binding=""#@$#@binding"" Comparison=""Equal"" CompareTo=""1""/>
    </Conditionals>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_EventVariableComparisonTargetVariable_AcceptsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>EVENT</InstanceID>
    <Schedule><At Tick=""1""/></Schedule>
    <Conditionals>
      <EvaluateEventVariable Key=""bounty.roll"" Comparison=""LessThanOrEqual"" CompareToVariable=""bounty.chance""/>
    </Conditionals>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_TypedBindingsAndBindingComparison_AcceptsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>EVENT</InstanceID>
    <Bindings>
      <Bind As=""combat""><SkillRating OfficerInstanceID=""HAN_SOLO"" Rating=""Combat""/></Bind>
      <Bind As=""force""><OfficerForce OfficerInstanceID=""DARTH_VADER""/></Bind>
      <Bind As=""resources""><PlanetStat PlanetInstanceID=""NABOO"" Stat=""RawResourceNodes""/></Bind>
      <Bind As=""fleetCount"">
        <SelectionCount>
          <From><SelectFleets PlanetInstanceID=""CORUSCANT""/></From>
        </SelectionCount>
      </Bind>
    </Bindings>
    <Schedule><At Tick=""1""/></Schedule>
    <Conditionals>
      <EvaluateBinding Binding=""combat"" Comparison=""GreaterThan"" CompareToBinding=""force""/>
      <EvaluateBinding Binding=""resources"" Comparison=""GreaterThan"" CompareTo=""0""/>
      <EvaluateBinding Binding=""fleetCount"" Comparison=""Equal"" CompareTo=""0""/>
    </Conditionals>
    <Actions/>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_RandomAndSupportActions_AcceptsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>EVENT</InstanceID>
    <Bindings>
      <Bind As=""damage""><RollInteger Minimum=""1"" Maximum=""5""/></Bind>
      <Bind As=""chance""><RollDouble Minimum=""0.1"" Maximum=""0.9""/></Bind>
    </Bindings>
    <Schedule><At Tick=""1""/></Schedule>
    <Actions>
      <RollChance ProbabilityBinding=""chance"">
        <Actions>
          <ChangeRawResourceNodes PlanetInstanceID=""NABOO"">
            <AmountBinding>damage</AmountBinding>
          </ChangeRawResourceNodes>
          <SetPopularSupport PlanetInstanceID=""NABOO"" FactionInstanceID=""FNALL1"">
            <Support>20</Support>
          </SetPopularSupport>
          <ChangePopularSupport PlanetInstanceID=""NABOO"" FactionInstanceID=""FNEMP1"">
            <RollInteger Minimum=""-5"" Maximum=""-1""/>
          </ChangePopularSupport>
        </Actions>
      </RollChance>
      <RollOutcome>
        <Outcomes>
          <Outcome Weight=""3""><Actions/></Outcome>
          <Outcome Weight=""1""><Actions/></Outcome>
        </Outcomes>
      </RollOutcome>
    </Actions>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_ScopedCategoryReveal_AcceptsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>INFORMANTS</InstanceID>
    <ForEach As=""planet""><From><SelectPlanets IsOwned=""true""/></From></ForEach>
    <Schedule><RandomInterval MinimumTicks=""30"" MaximumTicks=""1000""/></Schedule>
    <Actions>
      <RevealToFaction FactionInstanceID=""FNALL1"" PlanetBinding=""planet"" Category=""Regiments"" IncludeDescendants=""false""/>
    </Actions>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [TestCase("<SelectRandom><From><SelectPlanets/></From></SelectRandom>")]
        [TestCase("<SelectBinding Binding=\"planet\"/>")]
        [TestCase("<SelectOfficers PlanetBinding=\"planet\"/>")]
        [TestCase("<SelectSpecialForces PlanetBinding=\"planet\"/>")]
        [TestCase("<SelectFleets PlanetBinding=\"planet\"/>")]
        [TestCase("<SelectMissions PlanetBinding=\"planet\"/>")]
        [TestCase("<SelectCapitalShips PlanetBinding=\"planet\"/>")]
        [TestCase("<SelectStarfighters PlanetBinding=\"planet\"/>")]
        [TestCase("<SelectRegiments PlanetBinding=\"planet\"/>")]
        [TestCase("<SelectBuildings PlanetBinding=\"planet\"/>")]
        [TestCase("<SelectManufacturingOrders PlanetBinding=\"planet\"/>")]
        public void Validate_UnsupportedScopeSelector_RejectsDocument(string selector)
        {
            string xml =
                "<GameEvents><GameEvent><InstanceID>SCOPED</InstanceID>"
                + $"<ForEach As=\"planet\"><From>{selector}</From></ForEach>"
                + "<Schedule><Every Ticks=\"10\"/></Schedule></GameEvent></GameEvents>";

            Assert.Throws<XmlSchemaValidationException>(() => Validate(xml));
        }

        [TestCase("SelectPlanets")]
        [TestCase("SelectOfficers")]
        [TestCase("SelectSpecialForces")]
        [TestCase("SelectFleets")]
        [TestCase("SelectMissions")]
        [TestCase("SelectCapitalShips")]
        [TestCase("SelectStarfighters")]
        [TestCase("SelectRegiments")]
        [TestCase("SelectBuildings")]
        [TestCase("SelectManufacturingOrders")]
        public void Validate_DeterministicScopeSelector_AcceptsDocument(string selector)
        {
            string xml =
                "<GameEvents><GameEvent><InstanceID>SCOPED</InstanceID>"
                + $"<ForEach As=\"target\"><From><{selector}/></From></ForEach>"
                + "<Schedule><Every Ticks=\"10\"/></Schedule></GameEvent></GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [TestCase("<Triggers><PlanetOwnershipChanged/></Triggers>")]
        public void Validate_ScopedResultTrigger_RejectsDocument(string activation)
        {
            string xml =
                "<GameEvents><GameEvent><InstanceID>SCOPED</InstanceID>"
                + "<ForEach As=\"planet\"><From><SelectPlanets/></From></ForEach>"
                + activation
                + "</GameEvent></GameEvents>";

            Assert.Throws<XmlSchemaValidationException>(() => Validate(xml));
        }

        [Test]
        public void Validate_NamedCompositeCategoryReveal_AcceptsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>INTELLIGENCE</InstanceID>
    <Schedule><At Tick=""1""/></Schedule>
    <Actions>
      <RevealToFaction FactionInstanceID=""FNALL1"" PlanetInstanceID=""CORUSCANT"" Category=""PlanetMilitaryProduction"" IncludeDescendants=""false""/>
    </Actions>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_SendMessageSubjectImageToggle_AcceptsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>EVENT</InstanceID>
    <Schedule><At Tick=""1""/></Schedule>
    <Actions>
      <SendMessage RecipientFactionInstanceID=""FACTION"" SubjectInstanceID=""OFFICER"" ShowSubjectImage=""true""/>
    </Actions>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_TriggerArgumentBinding_AcceptsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>EVENT</InstanceID>
    <Triggers>
      <ManufacturingOrderPlaced>
        <Bindings>
          <Bind Argument=""DeployedObject"" As=""unit""/>
          <Bind Argument=""Location"" As=""location""/>
        </Bindings>
      </ManufacturingOrderPlaced>
    </Triggers>
  </GameEvent>
</GameEvents>";

            Assert.DoesNotThrow(() => Validate(xml));
        }

        [Test]
        public void Validate_TriggerResultBinding_RejectsDocument()
        {
            const string xml =
                @"
<GameEvents>
  <GameEvent>
    <InstanceID>EVENT</InstanceID>
    <Triggers>
      <ManufacturingOrderPlaced As=""production""/>
    </Triggers>
  </GameEvent>
</GameEvents>";

            Assert.Throws<XmlSchemaValidationException>(() => Validate(xml));
        }

        /// <summary>
        /// Validates the requested operation.
        /// </summary>
        /// <param name="xml">The xml.</param>
        private static void Validate(string xml)
        {
            string schemaPath = Path.Combine(
                Application.dataPath,
                "Content",
                "Application",
                "Schemas",
                "game-events.xsd"
            );
            XmlReaderSettings settings = new XmlReaderSettings
            {
                ValidationType = ValidationType.Schema,
            };
            settings.Schemas.Add(null, schemaPath);
            using StringReader stringReader = new StringReader(xml);
            using XmlReader reader = XmlReader.Create(stringReader, settings);
            while (reader.Read()) { }
        }
    }
}
