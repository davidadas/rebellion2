using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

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
