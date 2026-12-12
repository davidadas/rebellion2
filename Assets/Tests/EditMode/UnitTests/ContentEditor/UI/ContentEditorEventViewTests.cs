using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorEventViewTests : ContentEditorViewTestBase
    {
        [Test]
        public void Apply_NewMessageFromSimplifiedMode_WritesAnUndoableEvent()
        {
            ContentPackEditorCatalog catalog = OpenNewEvent();
            string blank = catalog.Document.Text;
            ButtonNamed("AddMessage").onClick.Invoke();
            ButtonNamed("EnterID").onClick.Invoke();
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "Recipient faction ID")
                .text = project.GetFactionOptions().Keys.First();
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "Subject")
                .text = "A new lead";
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "Message")
                .text = "The supply convoy is ready.";

            ButtonNamed("ApplyEvent").onClick.Invoke();

            XElement message = catalog
                .Records.Last()
                .Element.Element("Actions")
                .Element("SendMessage");
            Assert.That((string)message.Element("Subject"), Is.EqualTo("A new lead"));
            Assert.That((string)message.Element("Body"), Is.EqualTo("The supply convoy is ready."));
            Assert.That(project.Undo(), Is.True);
            Assert.That(catalog.Document.Text, Is.EqualTo(blank));
        }

        [Test]
        public void Apply_MessageWithoutRecipient_LeavesTheDocumentUnchanged()
        {
            ContentPackEditorCatalog catalog = OpenNewEvent();
            string blank = catalog.Document.Text;
            ButtonNamed("AddMessage").onClick.Invoke();

            ButtonNamed("ApplyEvent").onClick.Invoke();

            Assert.That(catalog.Document.Text, Is.EqualTo(blank));
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "EventFeedback")
                    .text,
                Is.EqualTo("Choose a recipient for each message.")
            );
        }

        [Test]
        public void Show_XmlTabFromSimplifiedMode_ExposesTheCompleteEvent()
        {
            ContentPackEditorCatalog catalog = OpenNewEvent();
            view.GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "XML")
                .onClick.Invoke();

            TMP_InputField xml = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "AdvancedXml");
            Assert.That(
                XNode.DeepEquals(XElement.Parse(xml.text), catalog.Records.Last().Element),
                Is.True
            );
        }

        [TestCase(0.205f, true)]
        [TestCase(0.60f, false)]
        public void Show_InspectorWidth_PositionsTheActionColumn(float split, bool sideBySide)
        {
            OpenNewEvent(split);
            Canvas.ForceUpdateCanvases();
            ContentEditorEventView eventView =
                view.GetComponentInChildren<ContentEditorEventView>();
            RectTransform[] sections = eventView.GetComponentsInChildren<RectTransform>();
            RectTransform activation = sections.Single(section => section.name == "When");
            RectTransform actions = sections.Single(section => section.name == "Then");

            Assert.That(actions.position.x > activation.position.x, Is.EqualTo(sideBySide));
        }

        /// <summary>
        /// Creates an event through the visible sidebar action in Simplified mode.
        /// </summary>
        /// <param name="split">The fraction of workspace width used for the sidebar.</param>
        /// <returns>The catalog that owns the new event.</returns>
        private ContentPackEditorCatalog OpenNewEvent(float split = 0.205f)
        {
            view.ApplySettings(
                new ContentEditorSettings { AdvancedEditing = false, Split = split }
            );
            view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(input => input.name == "Search")
                .text = "Add game event";
            view.GetComponentsInChildren<ContentEditorRecordRowView>()
                .Single(row => row.Node?.CreationCatalog?.CanAddEvent == true)
                .OnPointerDown(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );
            return project.GetCatalogs().Single(catalog => catalog.CanAddEvent);
        }

        /// <summary>
        /// Locates a visible event builder command.
        /// </summary>
        /// <param name="name">The authored control name.</param>
        /// <returns>The corresponding button.</returns>
        private Button ButtonNamed(string name) =>
            view.GetComponentsInChildren<Button>().Single(button => button.name == name);
    }
}
