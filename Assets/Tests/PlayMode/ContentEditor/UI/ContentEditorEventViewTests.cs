using System.Collections;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorEventViewTests : ContentEditorViewTestBase
    {
        [UnityTest]
        public IEnumerator Apply_ChangingTheNamedRecipient_UsesOnlyTheLastSelectedFaction()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.CanAddEvent);
            ContentPackEditorRecord gameEvent = project.AddEvent(catalog);
            workspace.RenderProject(project, assets);
            view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(input => input.name == "Search")
                .text = gameEvent.ID;
            view.GetComponentsInChildren<ContentEditorRecordRowView>()
                .Single(row => row.Node?.Record?.Key == gameEvent.Key)
                .OnPointerDown(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "AddMessage")
                .onClick.Invoke();
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ChooseValue")
                .onClick.Invoke();
            yield return null;

            SelectionDialogView dialog = view.GetComponentInChildren<SelectionDialogView>();
            var factions = project.GetFactionOptions().Take(2).ToArray();
            foreach (var faction in factions)
                dialog
                    .GetComponentsInChildren<SelectionOptionView>()
                    .Single(row =>
                        row.GetComponentInChildren<UICheckboxView>()
                            .GetComponentInChildren<TMP_Text>()
                            .text == faction.Value
                    )
                    .GetComponentInChildren<Toggle>()
                    .isOn = true;
            dialog
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "Apply")
                .onClick.Invoke();
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ApplyEvent")
                .onClick.Invoke();

            XElement message = XDocument
                .Parse(catalog.Document.Text)
                .Root.Elements("GameEvent")
                .Single(element => (string)element.Element("InstanceID") == gameEvent.ID)
                .Element("Actions")
                .Element("SendMessage");
            Assert.That(
                (string)message.Attribute("RecipientFactionInstanceID"),
                Is.EqualTo(factions[1].Key)
            );
        }
    }
}
