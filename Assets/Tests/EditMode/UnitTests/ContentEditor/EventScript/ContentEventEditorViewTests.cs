using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Tests.ContentEditor.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.EventScript
{
    [TestFixture]
    [Category("Integration")]
    [Category("RequiresMedia")]
    public sealed class ContentEventEditorViewTests : ContentEditorViewTestBase
    {
        private ContentEventEditorView Editor =>
            view.GetComponentInChildren<ContentEventEditorView>();

        private TMP_InputField XmlInput =>
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "AdvancedXml");

        [Test]
        public void Show_ExpandingANestedConditionGroup_DisplaysItsChildren()
        {
            OpenEvent();
            Editor
                .GetComponentsInChildren<ContentEventCard>()
                .Single(row => row.name == "EventBlock-Any")
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "ToggleNestedBlocks")
                .onClick.Invoke();

            Assert.That(
                Editor.GetComponentsInChildren<ContentEventCard>().Select(card => card.name),
                Does.Contain("EventBlock-IsCaptured")
            );
        }

        [Test]
        public void Show_AddingTriggerInActivation_ListsItWithTheExistingTrigger()
        {
            OpenEvent();
            SelectActivation("Gameplay triggers");
            Choose("Add trigger");
            Choose("Unit arrives");
            Click("EventInspectorBack");
            Choose("Add trigger");
            Choose("Unit is created");
            Click("EventInspectorBack");

            CollectionAssert.IsSubsetOf(
                new[] { "Unit arrives", "Unit is created" },
                InspectorRows().Select(InspectorCaption).ToArray()
            );
        }

        [Test]
        public void Show_EditingScheduleInActivation_WritesTimingChange()
        {
            OpenEvent();
            ClickBlock("Activation");

            Field("MinimumTicks").onEndEdit.Invoke("123");
            Click("EventXmlTab");

            Assert.That(
                (string)
                    XElement
                        .Parse(XmlInput.text)
                        .Element("Schedule")
                        .Element("RandomDelay")
                        .Attribute("MinimumTicks"),
                Is.EqualTo("123")
            );
        }

        [Test]
        public void Show_RecurringActivationConfiguredForEach_WritesItsTargetAndAlias()
        {
            OpenEvent();
            SelectActivation("At a fixed interval");
            Field("Ticks").onEndEdit.Invoke("20");

            Choose("Run for each", "Add");
            Choose("Target selector", "Add");
            Choose("Select planets");
            Field("As").onEndEdit.Invoke("planet");
            Click("EventXmlTab");

            XElement scope = XElement.Parse(XmlInput.text).Element("ForEach");
            Assert.That(
                XNode.DeepEquals(
                    scope,
                    XElement.Parse("<ForEach As='planet'><From><SelectPlanets /></From></ForEach>")
                ),
                Is.True
            );
        }

        [Test]
        public void Show_SelectingAnotherBlock_KeepsThePaletteInPlace()
        {
            OpenEvent();
            Editor
                .GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "SearchPaletteBlocks")
                .text = "weighted";
            ContentEventPaletteButton item = Editor
                .GetComponentsInChildren<ContentEventPaletteButton>()
                .Single(button => button.name == "Palette-RollOutcome");

            ClickBlock("SendMessage");

            Assert.That(
                Editor.GetComponentsInChildren<ContentEventPaletteButton>().Single(),
                Is.SameAs(item)
            );
        }

        [Test]
        public void Show_WorkspaceIsNarrow_OpensBlockDetailsAndReturnsToCanvas()
        {
            view.ZoomContent(0.75f);
            OpenEvent();
            ClickBlock("SendMessage");
            Assert.That(Field("Subject").gameObject.activeInHierarchy, Is.True);

            Click("EventFlowTab");

            Assert.That(Editor.GetComponentInChildren<ContentEventCanvasViewport>(), Is.Not.Null);
        }

        [Test]
        public void Show_MessageHasAnUnlistedSubjectId_DisplaysTheStoredIdInItsPicker()
        {
            OpenEvent();
            Click("EventXmlTab");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Descendants("SendMessage")
                .Single()
                .SetAttributeValue("SubjectInstanceID", "CUSTOM_SUBJECT");
            XmlInput.text = xml.ToString();
            Click("EventFlowTab");
            ClickBlock("SendMessage");

            TMP_Dropdown picker = Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-SubjectInstanceID")
                .GetComponentInChildren<TMP_Dropdown>();
            Assert.That(picker.captionText.text, Is.EqualTo("CUSTOM_SUBJECT"));
        }

        [Test]
        public void ApplyEvent_EditingMessageTitle_WritesTheSharedDraftToTheProject()
        {
            ContentPackEditorRecord original = OpenEvent();
            ClickBlock("SendMessage");
            Field("Subject").onEndEdit.Invoke("A new report");
            Click("ApplyEvent");

            ContentPackEditorRecord accepted = original.Catalog.Records.Single(record =>
                record.ID == original.ID
            );
            Assert.That(
                (string)
                    accepted.Element.Element("Actions").Element("SendMessage").Element("Subject"),
                Is.EqualTo("A new report")
            );
        }

        [Test]
        public void Show_CanvasEditThenXmlView_DisplaysTheSameDraft()
        {
            OpenEvent();
            ClickBlock("SendMessage");
            Field("Body").onEndEdit.Invoke("First paragraph.\n\nSecond paragraph.");
            Click("EventXmlTab");

            Assert.That(
                (string)XElement.Parse(XmlInput.text).Descendants("Body").Single(),
                Is.EqualTo("First paragraph.\n\nSecond paragraph.")
            );
        }

        [Test]
        public void Show_XmlEditThenCanvasView_DisplaysTheEditedField()
        {
            OpenEvent();
            Click("EventXmlTab");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Descendants("Subject").Single().Value = "Updated from XML";
            XmlInput.text = xml.ToString();
            Click("EventFlowTab");
            ClickBlock("SendMessage");

            Assert.That(Field("Subject").text, Is.EqualTo("Updated from XML"));
        }

        [Test]
        public void UndoText_TwoCanvasEdits_RevertsOnlyTheMostRecentEdit()
        {
            ContentPackEditorRecord record = OpenEvent();
            ClickBlock("SendMessage");
            Field("Subject").onEndEdit.Invoke("New title");
            Field("Body").onEndEdit.Invoke("New body");

            Assert.That(view.UndoText(), Is.True);
            Assert.That(Field("Subject").text, Is.EqualTo("New title"));
            Assert.That(
                Field("Body").text,
                Is.EqualTo((string)record.Element.Descendants("Body").Single())
            );
        }

        [Test]
        public void Show_PaletteSearch_AddsTheChosenActionToTheCanvas()
        {
            OpenEvent();
            Editor
                .GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "SearchPaletteBlocks")
                .text = "weighted";
            Editor
                .GetComponentsInChildren<ContentEventPaletteButton>()
                .Single(item => item.name == "Palette-RollOutcome")
                .GetComponent<Button>()
                .onClick.Invoke();

            Assert.That(
                Editor.GetComponentsInChildren<ContentEventCard>().Select(card => card.name),
                Does.Contain("EventBlock-RollOutcome")
            );
        }

        [Test]
        public void Show_ElseSlotSelected_AddsTheBlockToTheFalseBranch()
        {
            OpenEvent();
            Click("EventXmlTab");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Element("Actions")
                .Add(new XElement("If", new XElement("Conditionals"), new XElement("Actions")));
            XmlInput.text = xml.ToString();
            Click("EventFlowTab");
            ClickBlock("If");
            Choose("Else · If false");
            Choose("Set node state");

            Click("EventXmlTab");
            Assert.That(
                XElement
                    .Parse(XmlInput.text)
                    .Descendants("If")
                    .Single()
                    .Element("Else")
                    ?.Element("SetNodeState"),
                Is.Not.Null
            );
        }

        [Test]
        public void Show_TriggerBinding_ListsArgumentsAllowedByItsSchemaAndResult()
        {
            OpenEvent();
            Click("EventXmlTab");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Element("Schedule")
                .ReplaceWith(
                    XElement.Parse(
                        "<Triggers><UnitArrived><Bindings><Bind As='destination' Argument='Destination'/></Bindings></UnitArrived></Triggers>"
                    )
                );
            XmlInput.text = xml.ToString();
            Click("EventFlowTab");
            Choose("Unit arrives");
            Choose("Capture result argument");

            TMP_Dropdown argument = Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-Argument")
                .GetComponentInChildren<TMP_Dropdown>();
            Assert.That(
                argument.options.Skip(1).Select(option => option.text.Split('·')[0].Trim()),
                Is.EquivalentTo(new[] { "Unit", "Destination", "Movement group ID" })
            );
        }

        [Test]
        public void OnDrag_CardDragged_ChangesItsCanvasPosition()
        {
            OpenEvent();
            (Vector2 before, Vector2 after) = DragCard("SendMessage");

            Assert.That(after, Is.Not.EqualTo(before));
        }

        [Test]
        public void OnDrag_ActivationCardDragged_StaysAtItsAuthoredPosition()
        {
            OpenEvent();
            (Vector2 before, Vector2 after) = DragCard("Activation");

            Assert.That(after, Is.EqualTo(before));
        }

        [Test]
        public void OnDrag_SelectedCardDragged_MovesTheOtherSelectedCardByTheSameAmount()
        {
            OpenEvent();
            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .SetSelection(Card("SendMessage").Node, Card("Any").Node);
            Vector2 peerBefore = ((RectTransform)Card("Any").transform).anchoredPosition;

            (Vector2 before, Vector2 after) = DragCard("SendMessage");

            Vector2 peerAfter = ((RectTransform)Card("Any").transform).anchoredPosition;
            Assert.That(
                Vector2.Distance(peerAfter, peerBefore + (after - before)),
                Is.LessThan(0.001f)
            );
        }

        [Test]
        public void Show_ReopeningAnEventAfterAGroupDrag_RestoresTheGroupPositions()
        {
            ContentPackEditorRecord record = OpenEvent();
            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .SetSelection(Card("SendMessage").Node, Card("Any").Node);
            DragCard("SendMessage");
            Vector2 message = ((RectTransform)Card("SendMessage").transform).anchoredPosition;
            Vector2 condition = ((RectTransform)Card("Any").transform).anchoredPosition;

            ReopenEvent(record);

            Assert.That(
                new[]
                {
                    ((RectTransform)Card("SendMessage").transform).anchoredPosition,
                    ((RectTransform)Card("Any").transform).anchoredPosition,
                },
                Is.EqualTo(new[] { message, condition })
            );
        }

        [Test]
        public void Show_ReopeningAnArrangedEvent_RestoresTheMovedCardPosition()
        {
            ContentPackEditorRecord record = OpenEvent();
            (_, Vector2 moved) = DragCard("SendMessage");

            ReopenEvent(record);

            Assert.That(
                ((RectTransform)Card("SendMessage").transform).anchoredPosition,
                Is.EqualTo(moved)
            );
        }

        [Test]
        public void OnEndDrag_PaletteBlockDropped_LeavesTheEventDraftUnchanged()
        {
            OpenEvent();
            Click("EventXmlTab");
            string original = XmlInput.text;
            Click("EventFlowTab");

            DropBlock("RollOutcome");
            Click("EventXmlTab");

            Assert.That(XmlInput.text, Is.EqualTo(original));
        }

        [Test]
        public void OnEndDrag_PaletteBlockPlaced_MatchesThePreviewBounds()
        {
            OpenEvent();
            ContentEventPaletteButton item = PaletteItem("RollOutcome");
            PointerEventData pointer = PalettePointer();
            item.OnBeginDrag(pointer);
            pointer.position += new Vector2(20, 25);
            item.OnDrag(pointer);
            RectTransform preview = (RectTransform)
                view.GetComponentsInChildren<ContentEventCard>()
                    .Single(card => card.name == "PaletteCardPreview")
                    .transform;
            Vector3[] previewCorners = new Vector3[4];
            preview.GetWorldCorners(previewCorners);

            item.OnEndDrag(pointer);

            Vector3[] cardCorners = new Vector3[4];
            ((RectTransform)Card("RollOutcome").transform).GetWorldCorners(cardCorners);
            Assert.That(cardCorners.Zip(previewCorners, Vector3.Distance), Is.All.LessThan(0.01f));
        }

        [Test]
        public void Show_ReopeningAnEventWithAnUnconnectedBlock_RestoresItsPlacement()
        {
            ContentPackEditorRecord record = OpenEvent();
            DropBlock("RollOutcome");
            Vector2 position = ((RectTransform)Card("RollOutcome").transform).anchoredPosition;

            ReopenEvent(record);

            ContentEventCard restored = Card("RollOutcome");
            Assert.That(
                restored
                    .GetComponentsInChildren<Button>()
                    .Any(button => button.name == "ConnectionSocket"),
                Is.True
            );
            Assert.That(((RectTransform)restored.transform).anchoredPosition, Is.EqualTo(position));
        }

        [Test]
        public void OnPointerClick_WireConnectedToAnAction_InsertsAfterThatAction()
        {
            OpenEvent();
            DropBlock("RollOutcome");

            StartWire("RollOutcome");
            ClickWireTarget("SendMessage");
            Click("EventXmlTab");

            XElement actions = XElement.Parse(XmlInput.text).Element("Actions");
            Assert.That(
                actions.Element("SendMessage").ElementsAfterSelf().First().Name.LocalName,
                Is.EqualTo("RollOutcome")
            );
        }

        [Test]
        public void OnPointerClick_WireConnectedToIf_AttachesToTheChosenBranch()
        {
            OpenEvent();
            Click("EventXmlTab");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Element("Actions")
                .Add(new XElement("If", new XElement("Conditionals"), new XElement("Actions")));
            XmlInput.text = xml.ToString();
            Click("EventFlowTab");
            DropBlock("RollOutcome");

            StartWire("RollOutcome");
            ClickWireTarget("If");
            Choose("Else · If false");
            Click("EventXmlTab");

            Assert.That(
                XElement
                    .Parse(XmlInput.text)
                    .Descendants("If")
                    .Single()
                    .Element("Else")
                    ?.Element("RollOutcome"),
                Is.Not.Null
            );
        }

        [TestCase("SendMessage", ContentEditorColorRole.Success)]
        [TestCase("Any", ContentEditorColorRole.Error)]
        public void OnPointerMove_WireOverACard_HighlightsItsCompatibility(
            string target,
            ContentEditorColorRole expectedRole
        )
        {
            OpenEvent();
            DropBlock("RollOutcome");
            StartWire("RollOutcome");
            ContentEditorColorMode mode =
                Editor.GetComponentInParent<ContentEditorAppearance>()?.Mode
                ?? ContentEditorColorMode.Dark;

            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .OnPointerMove(WirePointer(target));

            Assert.That(
                (Color32)Card(target).GetComponent<Outline>().effectColor,
                Is.EqualTo((Color32)ContentEditorAppearance.ColorFor(mode, expectedRole))
            );
        }

        [Test]
        public void OnPointerClick_IncompatibleCardClicked_KeepsTheWireActive()
        {
            OpenEvent();
            DropBlock("RollOutcome");
            StartWire("RollOutcome");

            ClickWireTarget("Any");

            Assert.That(WireSurface().activeInHierarchy, Is.True);
        }

        [Test]
        public void TryCancel_WireActive_ReleasesTheCanvasForSelection()
        {
            OpenEvent();
            DropBlock("RollOutcome");
            StartWire("RollOutcome");

            Editor.TryCancel();

            Assert.That(WireSurface().activeInHierarchy, Is.False);
        }

        private void ReopenEvent(ContentPackEditorRecord record)
        {
            SelectRecord(record.Catalog.Records.First(other => other.Key != record.Key));
            SelectRecord(record);
        }

        private ContentEventCard Card(string name) =>
            Editor
                .GetComponentsInChildren<ContentEventCard>()
                .Single(card => card.name == "EventBlock-" + name);

        private void DropBlock(string name)
        {
            ContentEventPaletteButton item = PaletteItem(name);
            PointerEventData pointer = PalettePointer();
            item.OnBeginDrag(pointer);
            item.OnEndDrag(pointer);
        }

        private ContentEventPaletteButton PaletteItem(string name) =>
            Editor
                .GetComponentsInChildren<ContentEventPaletteButton>()
                .Single(button => button.name == "Palette-" + name);

        private PointerEventData PalettePointer()
        {
            RectTransform viewport = (RectTransform)
                Editor.GetComponentInChildren<ContentEventCanvasViewport>().transform;
            return new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    viewport.TransformPoint(
                        new Vector2(viewport.rect.xMax - 100f, viewport.rect.yMin + 60f)
                    )
                ),
            };
        }

        private void StartWire(string source) =>
            Card(source)
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "ConnectionSocket")
                .onClick.Invoke();

        private void ClickWireTarget(string target) =>
            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .OnPointerClick(WirePointer(target));

        private GameObject WireSurface() =>
            Editor
                .GetComponentsInChildren<Image>(true)
                .Single(image => image.name == "ConnectionSurface")
                .gameObject;

        private PointerEventData WirePointer(string target)
        {
            RectTransform card = (RectTransform)Card(target).transform;
            return new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    card.TransformPoint(card.rect.center)
                ),
                pointerCurrentRaycast = new RaycastResult { gameObject = WireSurface() },
            };
        }

        /// <summary>
        /// Drags a canvas card and returns both positions.
        /// </summary>
        /// <param name="name">The displayed block's element name.</param>
        /// <returns>The initial and final graph positions.</returns>
        private (Vector2 Before, Vector2 After) DragCard(string name)
        {
            ContentEventCard card = Card(name);
            RectTransform rect = (RectTransform)card.transform;
            Vector2 before = rect.anchoredPosition;
            PointerEventData pointer = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, rect.position),
            };

            card.OnPointerDown(pointer);
            card.OnBeginDrag(pointer);
            pointer.position += new Vector2(40, 25);
            card.OnDrag(pointer);
            card.OnEndDrag(pointer);

            return (before, rect.anchoredPosition);
        }

        /// <summary>
        /// Finds rows in the right-side inspector.
        /// </summary>
        /// <returns>The active inspector rows.</returns>
        private ContentEventEditorRow[] InspectorRows() =>
            Editor
                .GetComponentsInChildren<ScrollAreaLayout>()
                .Single(scroll => scroll.name == "BlockFields")
                .GetComponentsInChildren<ContentEventEditorRow>();

        /// <summary>
        /// Reads the displayed title of one inspector row.
        /// </summary>
        /// <param name="row">The row carrying the title.</param>
        /// <returns>The visible caption.</returns>
        private static string InspectorCaption(ContentEventEditorRow row) =>
            row.GetComponentsInChildren<TMP_Text>().Single(text => text.name == "Title").text;

        /// <summary>
        /// Activates an inspector row or its command button.
        /// </summary>
        /// <param name="caption">The row's visible title.</param>
        /// <param name="buttonName">The row button to click.</param>
        private void Choose(string caption, string buttonName = "RowSurface") =>
            InspectorRows()
                .Single(row => InspectorCaption(row) == caption)
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == buttonName)
                .onClick.Invoke();

        /// <summary>
        /// Selects an authored event in the fixture project.
        /// </summary>
        /// <returns>The selected event.</returns>
        private ContentPackEditorRecord OpenEvent()
        {
            ContentPackEditorRecord record = project
                .GetCatalogs()
                .First(catalog => catalog.CanAddEvent)
                .Records.First();
            SelectRecord(record);
            return record;
        }

        /// <summary>
        /// Finds an editable text field in the selected block.
        /// </summary>
        /// <param name="name">The serialized field name.</param>
        /// <returns>The visible input.</returns>
        private TMP_InputField Field(string name) =>
            Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-" + name)
                .GetComponentInChildren<TMP_InputField>();

        /// <summary>
        /// Chooses a mode from the activation inspector's dropdown.
        /// </summary>
        /// <param name="caption">The visible activation type.</param>
        private void SelectActivation(string caption)
        {
            TMP_Dropdown dropdown = Editor
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "EventActivationType");
            int option = dropdown.options.FindIndex(item => item.text == caption);
            Assert.That(option, Is.GreaterThanOrEqualTo(0), caption);
            dropdown.value = option;
        }

        /// <summary>
        /// Invokes a visible event toolbar command.
        /// </summary>
        /// <param name="name">The authored button name.</param>
        private void Click(string name) =>
            Editor
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == name)
                .onClick.Invoke();

        /// <summary>
        /// Selects an event block through its canvas card.
        /// </summary>
        /// <param name="name">The block's element name.</param>
        private void ClickBlock(string name) =>
            Editor
                .GetComponentsInChildren<ContentEventCard>()
                .Single(card => card.name == "EventBlock-" + name)
                .OnPointerDown(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );
    }
}
