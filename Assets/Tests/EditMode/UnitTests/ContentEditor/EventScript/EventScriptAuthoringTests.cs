using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml.Schema;
using NUnit.Framework;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Scripting;
using Rebellion.Gameplay.GameEvents;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.ContentEditor.EventScript
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class EventScriptAuthoringTests
    {
        private XmlSchemaSet schemas;
        private EventScriptCatalog catalog;

        /// <summary>
        /// Loads the event definitions used to validate authored drafts.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            schemas = EventScriptCatalog.LoadSchemas(TestContent.Pack.ContentRootPath);
            catalog = new EventScriptCatalog(schemas);
        }

        [Test]
        public void LoadSchemas_MissingMissionDeclaration_PreservesParticipantsAndBindings()
        {
            var document = XDocument.Load(
                Path.Combine(
                    TestContent.Pack.ContentRootPath,
                    "Application",
                    "Schemas",
                    "game-events.xsd"
                )
            );
            XNamespace xs = XmlSchema.Namespace;
            document
                .Descendants(xs + "element")
                .Where(e => (string)e.Attribute("name") == "MissionStarted")
                .Remove();
            document
                .Descendants(xs + "complexType")
                .Where(e => (string)e.Attribute("name") == "MissionStartedTriggerType")
                .Remove();
            using var reader = document.CreateReader();
            var editor = new EventScriptCatalog(GameEventSchema.Load(reader));
            var triggers = editor.Child(editor.EventType, "Triggers");
            var mission = editor.Child(triggers.Type, "MissionStarted");
            CollectionAssert.AreEqual(
                new[] { "Participants", "Bindings" },
                editor.Fields(mission.Type).Where(f => !f.IsAttribute).Select(f => f.Name)
            );
        }

        [Test]
        public void LoadSchemas_OlderSchema_OffersPublishedResultsAndTypedFilters()
        {
            var document = XDocument.Load(
                Path.Combine(
                    TestContent.Pack.ContentRootPath,
                    "Application",
                    "Schemas",
                    "game-events.xsd"
                )
            );
            XNamespace xs = XmlSchema.Namespace;
            document
                .Descendants(xs + "element")
                .Where(e => (string)e.Attribute("name") == "ManufacturingIdle")
                .Remove();
            document
                .Descendants(xs + "complexType")
                .Where(e => (string)e.Attribute("name") == "ManufacturingIdleTriggerType")
                .Remove();
            document
                .Descendants(xs + "simpleType")
                .Single(e => (string)e.Attribute("name") == "TriggerArgumentType")
                .Descendants(xs + "enumeration")
                .Where(e => (string)e.Attribute("value") == "ManufacturingType")
                .Remove();
            using var reader = document.CreateReader();
            var updated = GameEventSchema.Load(reader);
            var editor = new EventScriptCatalog(updated);
            var triggers = editor.Child(editor.EventType, "Triggers");
            var idle = editor.Child(triggers.Type, "ManufacturingIdle");
            Assert.That(
                editor.Fields(idle.Type).Select(f => f.Name),
                Does.Contain("ManufacturingType")
            );
            var arguments = (XmlSchemaSimpleType)
                updated.GlobalTypes[new System.Xml.XmlQualifiedName("TriggerArgumentType")];
            Assert.That(
                ((XmlSchemaSimpleTypeRestriction)arguments.Content)
                    .Facets.OfType<XmlSchemaEnumerationFacet>()
                    .Select(f => f.Value),
                Does.Contain("ManufacturingType")
            );
        }

        [Test]
        public void Fields_EventSchema_ExposesAllRuntimeBindingsAndAcceptsRankArguments()
        {
            var triggers = catalog.Child(catalog.EventType, "Triggers");
            var argumentType = (XmlSchemaSimpleType)
                schemas.GlobalTypes[new System.Xml.XmlQualifiedName("TriggerArgumentType")];
            var names = ((XmlSchemaSimpleTypeRestriction)argumentType.Content)
                .Facets.OfType<XmlSchemaEnumerationFacet>()
                .Select(facet => facet.Value)
                .ToArray();
            var choices = catalog.Fields(triggers.Type);
            CollectionAssert.AreEquivalent(
                ResultContract.All.Keys,
                choices.Select(choice => choice.Name)
            );
            foreach (var choice in choices)
                CollectionAssert.IsSubsetOf(ResultContract.All[choice.Name].Arguments.Keys, names);

            var draft = MakeDraft(
                "<Triggers><OfficerRankChanged Rank='Admiral'><Bindings>"
                    + "<Bind Argument='Rank' As='$rank'/><Bind Argument='PreviousRank' As='$before'/>"
                    + "</Bindings></OfficerRankChanged></Triggers>"
            );
            Assert.That(Deserialize(draft).Triggers.Single().Bindings.Count, Is.EqualTo(2));
        }

        [Test]
        public void Add_RankTriggers_OffersBothAndPreservesSharedOfficerBinding()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<Conditionals><HasOfficerRank OfficerBinding='$officer' Rank='Admiral'/></Conditionals>"
                    + "<Actions><SetOfficerImages OfficerBinding='$officer'><DisplayImagePath>portrait</DisplayImagePath></SetOfficerImages></Actions>"
            );
            EventScriptField triggers = catalog.Child(catalog.EventType, "Triggers");
            foreach (string name in new[] { "ForceRankChanged", "OfficerRankChanged" })
            {
                draft.SetActivation(triggers, catalog.Child(triggers.Type, name));
                XElement trigger = draft.Event.Element("Triggers").Element(name);
                trigger.SetAttributeValue(
                    "Rank",
                    name == "ForceRankChanged" ? "ForceKnight" : "Admiral"
                );
                trigger.Add(
                    XElement.Parse("<Bindings><Bind Argument='Officer' As='$officer'/></Bindings>")
                );
            }

            GameEvent result = Deserialize(draft);
            Assert.That(result.Triggers.Count, Is.EqualTo(2));
            Assert.That(
                ((SetOfficerImagesAction)result.Actions.Single()).OfficerBinding,
                Is.EqualTo("$officer")
            );
        }

        [Test]
        public void Add_OfficerSettings_PreservesTheAuthoredValues()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<Schedule><At Tick='10'/></Schedule><Actions/>"
            );
            XElement arrival = Add(draft, draft.Event, "Actions", "AddOfficer");
            arrival.ReplaceNodes(
                XElement.Parse(
                    "<Officer><TypeID>OF1</TypeID><InstanceID>agent</InstanceID>"
                        + "<DisplayName>Agent</DisplayName><OwnerInstanceID>empire</OwnerInstanceID>"
                        + "<Traits><TraitID>command</TraitID></Traits><LeadershipVariance>7</LeadershipVariance>"
                        + "<InTransitSmallImagePath>small</InTransitSmallImagePath>"
                        + "<EncyclopediaStats><EncyclopediaEntryStat><Label>Role</Label><Value>Scout</Value></EncyclopediaEntryStat></EncyclopediaStats>"
                        + "<AIBehavior Type='HoldPosition'><Conditionals><IsOwned PlanetInstanceID='home' FactionInstanceID='empire'/></Conditionals></AIBehavior>"
                        + "<ForceDiscoveryConditionals><HasEventActivated EventInstanceID='prior'/></ForceDiscoveryConditionals></Officer>"
                )
            );
            var officer = ((AddOfficerAction)Deserialize(draft).Actions.Single()).Officer;
            Assert.That(officer.Traits.Single(), Is.EqualTo("command"));
            Assert.That(officer.LeadershipVariance, Is.EqualTo(7));
            Assert.That(officer.InTransitSmallImagePath, Is.EqualTo("small"));
            Assert.That(officer.EncyclopediaStats.Single().Value, Is.EqualTo("Scout"));
            Assert.That(officer.AIBehavior.Conditionals, Has.Count.EqualTo(1));
            Assert.That(officer.ForceDiscoveryConditionals, Has.Count.EqualTo(1));
        }

        [Test]
        public void Add_OfficerWithVoice_PreservesNestedDefinition()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<Schedule><At Tick='10'/></Schedule><Actions/>"
            );
            XElement arrival = Add(draft, draft.Event, "Actions", "AddOfficer");
            arrival.ReplaceNodes(
                XElement.Parse(
                    "<Officer><TypeID>OF1</TypeID><InstanceID>agent</InstanceID>"
                        + "<DisplayName>Agent</DisplayName><OwnerInstanceID>empire</OwnerInstanceID>"
                        + "<VoiceSet><Order><Path>accept</Path></Order></VoiceSet></Officer>"
                )
            );
            AddOfficerAction action = (AddOfficerAction)Deserialize(draft).Actions.Single();
            Assert.That(action.Officer.VoiceSet.OrderPaths.Single(), Is.EqualTo("accept"));
        }

        [Test]
        public void Add_IfBranchesAuthoredInReverseOrder_WritesTheRequiredSchemaOrder()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<Schedule><At Tick='10'/></Schedule><Actions><If/></Actions>"
            );
            XElement branch = draft.Event.Element("Actions").Element("If");
            Add(draft, branch, "Else", "SetNodeState")
                .ReplaceAttributes(
                    new XAttribute("State", "Active"),
                    new XAttribute("InstanceID", "OFFICER")
                );
            Add(draft, branch, "Actions", "SetNodeState")
                .ReplaceAttributes(
                    new XAttribute("State", "Inactive"),
                    new XAttribute("InstanceID", "OFFICER")
                );
            Add(draft, branch, "Conditionals", "IsActive")
                .SetAttributeValue("NodeInstanceID", "OFFICER");

            IfAction result = (IfAction)Deserialize(draft).Actions.Single();
            Assert.That(result.Actions.Single(), Is.TypeOf<SetNodeStateAction>());
        }

        [Test]
        public void SetActivation_ScopedScheduleSwitchedToTriggers_PreservesBindingsInSchemaOrder()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<ForEach As='planet'><From><SelectPlanets/></From></ForEach>"
                    + "<Bindings><Bind As='roll'><RollInteger Minimum='1' Maximum='2'/></Bind></Bindings>"
                    + "<Schedule><Every Ticks='5'/></Schedule><Actions/>"
            );
            EventScriptField triggers = catalog.Child(catalog.EventType, "Triggers");
            draft.SetActivation(triggers, catalog.Child(triggers.Type, "UnitArrived"));
            draft.SetActivation(triggers, catalog.Child(triggers.Type, "UnitCreated"));

            GameEvent result = Deserialize(draft);
            Assert.That(
                result.Triggers.Select(item => item.Contract.Name),
                Is.EqualTo(new[] { "UnitArrived", "UnitCreated" })
            );
            Assert.That(result.Bindings.Single().As, Is.EqualTo("roll"));
        }

        [Test]
        public void Remove_LastInlineCondition_KeepsTheOwningConditionGroup()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<Schedule><At Tick='10'/></Schedule><Conditionals><Not><Any/></Not></Conditionals>"
            );
            XElement group = draft.Event.Element("Conditionals").Element("Not");

            draft.Remove(group.Element("Any"));

            Assert.That(draft.Event.Element("Conditionals").Element("Not"), Is.SameAs(group));
        }

        [Test]
        public void Add_SelectorSlotWithOneConfiguredChoice_RejectsASecondSelector()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<ForEach As='target'><From><SelectPlanets/></From></ForEach>"
                    + "<Schedule><Every Ticks='5'/></Schedule>"
            );

            XElement added = Add(draft, draft.Event.Element("ForEach"), "From", "SelectOfficers");

            Assert.That(added, Is.Null);
        }

        [Test]
        public void Move_SecondActionEarlier_ReordersTheActionsInTheDraft()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<Schedule><At Tick='10'/></Schedule>"
                    + "<Actions><SendMessage RecipientFactionInstanceID='FACTION'/>"
                    + "<SetNodeState InstanceID='OFFICER' State='Inactive'/></Actions>"
            );

            draft.Move(draft.Event.Element("Actions").Element("SetNodeState"), -1);

            Assert.That(Deserialize(draft).Actions.First(), Is.TypeOf<SetNodeStateAction>());
        }

        [Test]
        public void Choose_NewIfBlock_CreatesItsRequiredConditionAndActionCollections()
        {
            EventScriptAuthoring draft = MakeDraft("<Schedule><At Tick='10'/></Schedule>");
            EventScriptSlot slot = draft.Slots(draft.Event).Single(item => item.Name == "Actions");

            XElement branch = draft.Choose(
                draft.Event,
                slot,
                slot.Options.Single(field => field.Name == "If")
            );

            Assert.That(
                branch.Elements().Select(child => child.Name.LocalName),
                Is.EqualTo(new[] { "Conditionals", "Actions" })
            );
        }

        [Test]
        public void Choose_FixedProbabilityChangedToRoll_ReplacesTheRuntimeSource()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<Schedule><At Tick='10'/></Schedule><Actions><RollChance Probability='0.5'><Actions/></RollChance></Actions>"
            );
            XElement chance = draft.Event.Descendants("RollChance").Single();
            EventScriptSlot slot = draft.Slots(chance).Single(item => item.IsChoice);

            XElement roll = draft.Choose(
                chance,
                slot,
                slot.Options.Single(field => field.Name == "RollDouble")
            );
            roll.SetAttributeValue("Minimum", "0.1");
            roll.SetAttributeValue("Maximum", "0.6");

            RollChanceAction action = (RollChanceAction)Deserialize(draft).Actions.Single();
            Assert.That(action.Probability, Is.Null);
        }

        [Test]
        public void Choose_FixedOperandChangedToBinding_HasOneOperandInTheRuntimeAction()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<Bindings><Bind As='score'><RollInteger Minimum='1' Maximum='2'/></Bind></Bindings>"
                    + "<Schedule><At Tick='10'/></Schedule><Actions><SetEventVariable><Key>score</Key><Operand>3</Operand></SetEventVariable></Actions>"
            );
            XElement action = draft.Event.Descendants("SetEventVariable").Single();
            EventScriptSlot slot = draft.Slots(action).Single(item => item.Name == "Operand");
            EventScriptField binding = slot.Options.Single(field => field.Name == "OperandBinding");

            draft.Choose(action, slot, binding);
            draft.SetValue(action, binding, "score");

            Assert.That(
                ((SetEventVariableAction)Deserialize(draft).Actions.Single()).OperandBinding,
                Is.EqualTo("score")
            );
        }

        [Test]
        public void Slots_DestinationSelectors_UseTheDeclarationForTheSpecificTransferSlot()
        {
            EventScriptAuthoring draft = MakeDraft(
                "<Schedule><At Tick='10'/></Schedule><Actions><PlaceUnits/><SendUnits/></Actions>"
            );
            XElement place = draft.Event.Descendants("PlaceUnits").Single();
            XElement send = draft.Event.Descendants("SendUnits").Single();

            Assert.That(
                draft
                    .Slots(place)
                    .Single(slot => slot.Name == "Units")
                    .Options.Select(field => field.Name)
                    .Except(
                        draft
                            .Slots(send)
                            .Single(slot => slot.Name == "Units")
                            .Options.Select(field => field.Name)
                    ),
                Is.EqualTo(new[] { "SpawnUnits" })
            );
        }

        /// <summary>
        /// Creates an independent draft with the supplied event sections.
        /// </summary>
        /// <param name="elements">The initial schedule, conditions, or actions.</param>
        /// <returns>The detached editable event.</returns>
        private EventScriptAuthoring MakeDraft(string elements) =>
            new(
                catalog,
                XElement.Parse(
                    "<GameEvent><InstanceID>EDITOR_EVENT</InstanceID>" + elements + "</GameEvent>"
                )
            );

        /// <summary>
        /// Inserts a block into a named slot on its owner.
        /// </summary>
        /// <param name="draft">The event being authored.</param>
        /// <param name="owner">The block containing the slot.</param>
        /// <param name="slot">The wrapper element name.</param>
        /// <param name="block">The element to insert.</param>
        /// <returns>The added element, or null when the slot is full.</returns>
        private XElement Add(EventScriptAuthoring draft, XElement owner, string slot, string block)
        {
            EventScriptField container = catalog.Child(draft.TypeOf(owner), slot);
            return draft.Add(owner, container, catalog.Child(container.Type, block));
        }

        /// <summary>
        /// Exercises the schema and runtime validator on an authored draft.
        /// </summary>
        /// <param name="draft">The authored event to validate.</param>
        /// <returns>The accepted event definition.</returns>
        private GameEvent Deserialize(EventScriptAuthoring draft)
        {
            using StringReader xml = new("<GameEvents>" + draft.Event + "</GameEvents>");
            GameEvent[] events = (GameEvent[])
                new GameSerializer(
                    typeof(GameEvent[]),
                    new GameSerializerSettings { RootName = "GameEvents", Schemas = schemas }
                ).Deserialize(xml);
            GameEventCommands.ValidateDefinition(events[0]);
            return events[0];
        }
    }
}
