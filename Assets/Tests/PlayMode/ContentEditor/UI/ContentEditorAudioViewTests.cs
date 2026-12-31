using System.Collections;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorAudioViewTests : ContentEditorAudioViewTestBase
    {
        [UnityTest]
        public IEnumerator ZoomContent_TacticalVoiceFilters_KeepTheSelectedGroupAndSeparateControls()
        {
            var layout = view.GetComponentInChildren<ContentEditorWorkbenchLayout>(true);
            SelectPage(AudioPage("tactical"));
            ShowTab("Voice lines");
            ChooseGroup("Task force 4");
            yield return null;

            Vector2[] sizes =
            {
                new(1600, 900),
                new(850, 900),
                new(1200, 750),
                new(1750, 740),
                new(1800, 1000),
            };
            (float Zoom, float Split)[] settings =
            {
                (0.65f, 0.2f),
                (1f, 0.2f),
                (1.75f, 0.65f),
                (1f, 0.4f),
            };
            foreach (Vector2 size in sizes)
            {
                ((RectTransform)view.transform).sizeDelta = size;
                foreach (var (zoom, split) in settings)
                {
                    layout.SetSplit(split);
                    view.ZoomContent(zoom - layout.Zoom);
                    yield return null;

                    Assert.That(layout.Zoom, Is.EqualTo(zoom).Within(0.001f));
                    Assert.That(Rows(), Is.Not.Empty);
                    AssertVoiceControls();
                    AssertColumnControls();
                }
            }
        }

        /// <summary>
        /// Verifies the column labels fit their controls at the current pane width and zoom.
        /// </summary>
        private void AssertColumnControls()
        {
            var strip = view.GetComponentsInChildren<ContentEditorAudioRowView>()
                .Select(row => (RectTransform)row.transform.Find("ColumnHeaders"))
                .Single(control => control.gameObject.activeInHierarchy);
            var buttons = strip.GetComponentsInChildren<Button>();
            Assert.That(buttons.Length, Is.GreaterThanOrEqualTo(2));
            var previous = 0;
            foreach (var button in buttons)
            {
                var rect = UILayout.GetSourceRect((RectTransform)button.transform);
                var label = (TMP_Text)button.targetGraphic;
                Assert.That(rect.xMin, Is.AtLeast(previous), label.text);
                Assert.That(rect.xMax, Is.AtMost(strip.rect.width + 0.5f), label.text);
                Assert.That(
                    label.GetPreferredValues(label.text).x,
                    Is.AtMost(rect.width + 0.5f),
                    label.text
                );
                previous = rect.xMax;
            }
        }

        /// <summary>
        /// Verifies that the selected group and the toolbar still fit after the deferred layout pass.
        /// </summary>
        private void AssertVoiceControls()
        {
            var choices = Library.GetComponentsInChildren<TMP_Dropdown>();
            var group = choices.Single(choice => choice.name == "Group");
            Assert.That(group.options[group.value].text, Is.EqualTo("Task force 4"));
            var scope = (RectTransform)
                choices.Single(choice => choice.name == "InterfaceScope").transform;
            var toolbar = new Transform[]
            {
                scope.parent,
                group.transform,
                Library.GetComponentInChildren<TMP_InputField>().transform,
                Library.GetComponentInChildren<UICheckboxView>().transform,
            };
            var pane = Library.GetComponentInParent<ScrollAreaLayout>();
            float width = pane.AvailableWidth;
            Assert.That(pane.ScrollArea.ViewportWidth, Is.EqualTo(width).Within(1));
            Assert.That(scope.anchoredPosition.x + scope.rect.width, Is.AtMost(width + 0.5f));
            foreach (Transform control in toolbar)
            {
                RectInt bounds = UILayout.GetSourceRect((RectTransform)control);
                Assert.That(bounds.xMin, Is.AtLeast(0), control.name);
                Assert.That(bounds.xMax, Is.AtMost(Mathf.RoundToInt(width)), control.name);
                foreach (Transform other in toolbar.Where(item => item != control))
                    Assert.IsFalse(
                        bounds.Overlaps(UILayout.GetSourceRect((RectTransform)other)),
                        control.name + " and " + other.name
                    );
            }
        }
    }
}
