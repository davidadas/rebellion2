using System.Collections;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorModManagerViewTests : ContentEditorViewTestBase
    {
        [UnityTest]
        public IEnumerator RenderDetails_NewReleaseWhilePickerOpen_DismissesOutdatedOptions()
        {
            RenderLibraryChoices(true, "2.0.0", "1.0.0");
            yield return null;
            var picker = OpenPicker("versions");

            RenderLibraryChoices(true, "3.0.0", "2.0.0", "1.0.0");
            yield return null;

            Assert.That(picker.isActiveAndEnabled && !picker.IsExpanded, Is.True);
        }

        [UnityTest]
        public IEnumerator RenderActivePacks_PackRemovedWhilePickerOpen_DismissesOutdatedOptions()
        {
            RenderLibraryChoices(false, "2.0.0", "1.0.0");
            yield return null;
            var picker = OpenPicker("activePack");

            RenderLibraryChoices(false, "1.0.0");
            yield return null;

            Assert.That(picker.isActiveAndEnabled && !picker.IsExpanded, Is.True);
        }

        [UnityTest]
        public IEnumerator TryCancel_ActivePackPickerOpen_ClosesPickerFirst()
        {
            RenderLibraryChoices(false, "2.0.0", "1.0.0");
            yield return null;
            var picker = OpenPicker("activePack");

            view.GetComponentInChildren<ContentEditorModManagerView>().TryCancel();
            yield return new WaitForSecondsRealtime(picker.alphaFadeSpeed);
            yield return null;

            Assert.That(picker.isActiveAndEnabled && !picker.IsExpanded, Is.True);
        }

        /// <summary>
        /// Opens a live dropdown with the event system needed to select an option.
        /// </summary>
        /// <param name="name">The authored dropdown name.</param>
        /// <returns>The expanded picker.</returns>
        private TMP_Dropdown OpenPicker(string name)
        {
            if (EventSystem.current == null)
                new GameObject("Picker events", typeof(EventSystem)).transform.SetParent(
                    view.transform
                );
            var picker = ManagerControl<TMP_Dropdown>(name);
            picker.Show();
            Assert.That(picker.IsExpanded, Is.True);
            return picker;
        }
    }
}
