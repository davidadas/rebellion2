using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorArtworkEditTargetTests
    {
        private GameObject canvas;
        private GameObject events;
        private ContentPackEditorProject project;
        private TMP_Dropdown dropdown;
        private ContentEditorArtworkEditTarget target;

        /// <summary>
        /// Creates a selection target beside the editor's authored dropdown.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            events = new GameObject("Selection events", typeof(EventSystem));
            canvas = new GameObject("Selection canvas", typeof(RectTransform), typeof(Canvas));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            GameObject region = new GameObject("Region", typeof(RectTransform), typeof(RawImage));
            region.transform.SetParent(canvas.transform, false);
            target = region.AddComponent<ContentEditorArtworkEditTarget>();
            project = ContentPackEditorStorage.OpenFolder(
                Path.Combine(Application.dataPath, "Content"),
                Path.Combine(
                    Application.dataPath,
                    "Tests/EditMode/UnitTests/ContentEditor/Fixtures/EditorPack"
                )
            );
            ContentPackEditorField field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.GetFields())
                .First(item => item.IsMedia);
            target.Bind(field, _ => { }, new RectInt(0, 0, 100, 100));
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/ContentPackEditor/ContentPackEditorRoot.prefab"
            );
            TMP_Dropdown template = prefab
                .GetComponentsInChildren<TMP_Dropdown>(true)
                .First(control => control.name == "InterfaceElement");
            dropdown = Object.Instantiate(template, canvas.transform);
            dropdown.gameObject.SetActive(true);
            dropdown.ClearOptions();
            dropdown.AddOptions(new System.Collections.Generic.List<string> { "First", "Second" });
            dropdown.alphaFadeSpeed = 0;
        }

        /// <summary>
        /// Releases the popup, selection target, and input system.
        /// </summary>
        /// <returns>The runtime cleanup sequence.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            project?.Dispose();
            Object.Destroy(canvas);
            Object.Destroy(events);
            yield return null;
        }

        [UnityTest]
        public IEnumerator OnPointerEnter_OpenDropdown_KeepsSelectionBelowPopupAndBlocker()
        {
            target.OnPointerEnter(new PointerEventData(EventSystem.current));
            yield return null;
            dropdown.Show();
            Canvas popup = dropdown
                .GetComponentsInChildren<Canvas>()
                .Single(item => item.name == "Dropdown List");
            Canvas blocker = canvas
                .GetComponentsInChildren<Canvas>()
                .Single(item => item.name == "Blocker");
            Canvas outline = target.GetComponentInChildren<Canvas>();

            Assert.That(outline.sortingOrder, Is.LessThan(popup.sortingOrder));
            Assert.That(outline.sortingOrder, Is.LessThan(blocker.sortingOrder));
        }
    }
}
