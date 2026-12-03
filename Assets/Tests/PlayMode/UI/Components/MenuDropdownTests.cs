using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class MenuDropdownTests
    {
        private GameObject canvas;
        private GameObject events;
        private MenuDropdown dropdown;
        private Texture2D texture;
        private Sprite sprite;

        /// <summary>
        /// Instantiates the authored dropdown on a runtime canvas.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            events = new GameObject("Dropdown input", typeof(EventSystem));
            canvas = new GameObject("Dropdown canvas", typeof(RectTransform), typeof(Canvas));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/Common/MenuDropdown.prefab"
            );
            dropdown = Object.Instantiate(prefab.GetComponent<MenuDropdown>(), canvas.transform);
            dropdown.alphaFadeSpeed = 0;
            texture = new Texture2D(8, 4);
            sprite = Sprite.Create(texture, new Rect(0, 0, 8, 4), Vector2.one * 0.5f);
        }

        /// <summary>
        /// Disposes the dropdown, its popup, and the test image.
        /// </summary>
        /// <returns>The frame after runtime objects have been destroyed.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(canvas);
            Object.Destroy(events);
            Object.Destroy(sprite);
            Object.Destroy(texture);
            yield return null;
        }

        [UnityTest]
        public IEnumerator LoadSelectedImage_PopupClosed_UpdatesTheCaption()
        {
            TaskCompletionSource<Sprite> image = new();
            dropdown.SetOptions(
                new List<TMP_Dropdown.OptionData> { new("Fleet artwork") },
                _ => image.Task
            );
            yield return null;

            dropdown.LoadSelectedImage();
            image.SetResult(sprite);
            yield return null;

            Assert.That(dropdown.captionImage.sprite, Is.SameAs(sprite));
        }

        [UnityTest]
        public IEnumerator Show_DeferredArtwork_PopulatesItsPopupRow()
        {
            TaskCompletionSource<Sprite> image = new();
            dropdown.SetOptions(
                new List<TMP_Dropdown.OptionData> { new("Search area"), new("Fleet artwork") },
                index => index == 1 ? image.Task : Task.FromResult<Sprite>(null)
            );
            yield return null;

            dropdown.Show();
            image.SetResult(sprite);
            yield return null;

            Image[] thumbnails = dropdown
                .GetComponentsInChildren<Image>()
                .Where(item => item.name == dropdown.itemImage.name)
                .ToArray();
            Assert.That(thumbnails.Select(item => item.sprite), Is.EqualTo(new[] { null, sprite }));
        }
    }
}
