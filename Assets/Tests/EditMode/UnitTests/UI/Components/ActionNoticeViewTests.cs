using System.Linq;
using NUnit.Framework;
using Rebellion.Tests.ContentEditor.UI;
using TMPro;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ActionNoticeViewTests : ContentEditorViewTestBase
    {
        private ActionNoticeView notice;

        /// <summary>
        /// Uses an authored notice so tests exercise its real text and button references.
        /// </summary>
        [SetUp]
        public void OpenNotice()
        {
            view.ModManager.Show();
            notice = view
                .ModManager.GetComponentsInChildren<ActionNoticeView>(true)
                .Single(item => item.name == "ManagerStatus");
        }

        [Test]
        public void Show_NewError_ReplacesThePreviousCorrection()
        {
            int first = 0;
            int second = 0;
            notice.Show("First error.", "First correction", () => first++);
            notice.Show("Second error.", "Second correction", () => second++);

            notice.GetComponent<Button>().onClick.Invoke();

            Assert.That(first, Is.Zero);
            Assert.That(second, Is.EqualTo(1));
        }

        [Test]
        public void Show_OrdinaryStatus_RemovesThePreviousCorrection()
        {
            int selected = 0;
            notice.Show("Error.", "Retry", () => selected++);

            notice.Show("Downloading.");
            notice.GetComponent<Button>().onClick.Invoke();

            Assert.That(selected, Is.Zero);
            Assert.That(notice.GetComponent<Button>().interactable, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SetInteractable_OperationState_ControlsTheCorrection(bool interactable)
        {
            int selected = 0;
            notice.Show("Error.", "Retry", () => selected++);

            notice.SetInteractable(interactable);
            notice.GetComponent<Button>().onClick.Invoke();

            Assert.That(selected, Is.EqualTo(interactable ? 1 : 0));
        }

        [Test]
        public void Show_ErrorContainsMarkup_DisplaysLiteralText()
        {
            const string text = "<size=0>Unavailable pack</size>";
            notice.Show(text, "Retry operation", () => { });
            TMP_Text label = notice.GetComponent<TMP_Text>();
            Assert.That(label.richText, Is.False);
            Assert.That(label.text, Is.EqualTo(text));
        }
    }
}
