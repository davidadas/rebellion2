using System.Collections;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.OptionsMenu
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class OptionsMenuViewTests
    {
        private GameObject _parent;

        /// <summary>
        /// Creates an inactive parent so the test can configure the menu before activation.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _parent = new GameObject("Options test parent");
            _parent.SetActive(false);
        }

        /// <summary>
        /// Destroys the menu and its parent.
        /// </summary>
        /// <returns>The frame after the objects have been destroyed.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_parent);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ChangePreset_SubmitAgain_ConfirmsTheNewPreset()
        {
            EventSystem events = _parent.AddComponent<EventSystem>();
            Canvas canvas = _parent.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            OptionsMenuView prefab = AssetDatabase.LoadAssetAtPath<OptionsMenuView>(
                "Assets/Prefabs/UI/OptionsMenu/OptionsMenu.prefab"
            );
            OptionsMenuView view = Object.Instantiate(prefab, canvas.transform);
            _parent.SetActive(true);
            view.gameObject.SetActive(true);
            view.Render(
                new OptionsMenuRenderData(
                    0,
                    0,
                    OptionsMenuTab.Controls,
                    string.Empty,
                    string.Empty,
                    tacticalStates: null,
                    volumes: null,
                    bindings: null,
                    saveSlots: null,
                    selectedSlot: -1,
                    hasActiveGame: false,
                    canSave: false,
                    listeningRow: -1,
                    listeningSecondary: false
                )
            );
            bool accepted = false;
            view.Controls.PresetRequested += _ => view.ShowConfirm("Replace shortcuts?");
            view.ConfirmAccepted += () => accepted = true;
            yield return null;

            TMP_Dropdown preset = view.Controls.GetComponentInChildren<TMP_Dropdown>();
            preset.Show();
            yield return null;
            Toggle[] choices = preset.GetComponentsInChildren<Toggle>();
            Assert.That(choices, Has.Length.EqualTo(2));
            choices[1].OnSubmit(new BaseEventData(events));
            yield return null;
            ExecuteEvents.Execute(
                events.currentSelectedGameObject,
                new BaseEventData(events),
                ExecuteEvents.submitHandler
            );

            Assert.IsTrue(accepted);
        }

        [Test]
        public void Awake_ObsoleteGameplayRow_DisablesTheRow()
        {
            OptionsMenuView prefab = AssetDatabase.LoadAssetAtPath<OptionsMenuView>(
                "Assets/Prefabs/UI/OptionsMenu/OptionsMenu.prefab"
            );
            OptionsMenuView view = Object.Instantiate(prefab, _parent.transform);
            using SerializedObject serializedView = new(view);
            SerializedProperty rows = serializedView.FindProperty("_gameplayRows");
            OptionsToggleRowView source = (OptionsToggleRowView)
                rows.GetArrayElementAtIndex(0).objectReferenceValue;
            OptionsToggleRowView obsolete = OptionsToggleRowView.Clone(
                source,
                source.transform.parent,
                "Obsolete gameplay setting",
                int.MaxValue,
                x: 0,
                y: 0,
                width: 160
            );
            int index = rows.arraySize;
            rows.InsertArrayElementAtIndex(index);
            rows.GetArrayElementAtIndex(index).objectReferenceValue = obsolete;
            serializedView.ApplyModifiedPropertiesWithoutUndo();

            _parent.SetActive(true);

            Assert.IsFalse(obsolete.gameObject.activeSelf);
        }
    }
}
