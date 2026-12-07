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
        public void Show_EventHasMultipleTriggers_PresentsEveryTrigger()
        {
            OpenEvent();
            Click("EventXmlTab");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Element("Schedule")
                .ReplaceWith(
                    new XElement(
                        "Triggers",
                        new XElement("UnitArrived"),
                        new XElement("UnitCreated")
                    )
                );
            XmlInput.text = xml.ToString();
            Click("EventFlowTab");

            string[] blocks = Editor
                .GetComponentsInChildren<ContentEventCard>()
                .Select(card => card.name)
                .ToArray();
            CollectionAssert.IsSubsetOf(
                new[] { "EventBlock-UnitArrived", "EventBlock-UnitCreated" },
                blocks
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
        public void OnDrag_CardDragged_ChangesItsCanvasPosition()
        {
            OpenEvent();
            ContentEventCard card = Editor
                .GetComponentsInChildren<ContentEventCard>()
                .Single(item => item.name == "EventBlock-SendMessage");
            RectTransform rect = (RectTransform)card.transform;
            Vector2 before = rect.anchoredPosition;
            PointerEventData pointer = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, rect.position),
            };

            card.OnBeginDrag(pointer);
            pointer.position += new Vector2(40, 25);
            card.OnDrag(pointer);

            Assert.That(rect.anchoredPosition, Is.Not.EqualTo(before));
        }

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
