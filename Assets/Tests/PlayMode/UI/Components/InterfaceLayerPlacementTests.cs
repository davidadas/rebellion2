using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    public sealed class InterfaceLayerPlacementTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void Apply_ClonedRows_UseLocalBoundsAndKeepTheirAnchorsAfterReset(
            bool cloneVisibleRow
        )
        {
            GameObject root = new("Window", typeof(RectTransform));
            try
            {
                Transform first = Bind(root.transform, "First row");
                Transform second = Bind(root.transform, "Second row");
                UILayout.SetSourceRect((RectTransform)first, 0, 10, 180, 30);
                UILayout.SetSourceRect((RectTransform)second, 0, 40, 220, 30);
                RectTransform template = (RectTransform)Bind(first, "Row/Name");
                template.anchorMin = Vector2.zero;
                template.anchorMax = Vector2.one;
                template.anchoredPosition = new Vector2(3, 1);
                template.sizeDelta = new Vector2(-20, -8);

                template.gameObject.SetActive(cloneVisibleRow);
                var shared = new[]
                {
                    new InterfaceLayer
                    {
                        ID = "Row/Name",
                        Order = 2,
                        X = 15,
                        Width = 90,
                    },
                };
                var faction = new[]
                {
                    new InterfaceLayer
                    {
                        ID = "Row/Name",
                        Y = 3,
                        Height = 18,
                    },
                };
                InterfaceLayerBinding.Apply(root, shared, faction);
                RectTransform copy = Object.Instantiate(template, second, false);
                copy.gameObject.SetActive(true);
                template.gameObject.SetActive(true);
                Assert.That(
                    template.GetComponent<InterfaceLayerBinding>().AppliedOrder,
                    Is.EqualTo(2)
                );
                Assert.That(template.rect.size, Is.EqualTo(new Vector2(90, 18)));
                Assert.That(copy.rect.size, Is.EqualTo(new Vector2(90, 18)));
                var templateBinding = template.GetComponent<InterfaceLayerBinding>();
                var copyBinding = copy.GetComponent<InterfaceLayerBinding>();
                RectInt expected = new(15, 3, 90, 18);
                Assert.That(templateBinding.GetLayoutRect(), Is.EqualTo(expected));
                Assert.That(copyBinding.GetLayoutRect(), Is.EqualTo(expected));
                InterfaceLayerBinding.Apply(root, null, restoreDefaults: true);
                Assert.That(template.anchoredPosition, Is.EqualTo(new Vector2(3, 1)));
                Assert.That(copy.anchorMax, Is.EqualTo(Vector2.one));
                Assert.That(copy.sizeDelta, Is.EqualTo(new Vector2(-20, -8)));
                Assert.That(copy.anchoredPosition, Is.EqualTo(new Vector2(3, 1)));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(null)]
        [TestCase(0)]
        [TestCase(-1)]
        public void Apply_WindowRelayoutAndFactionResize_PreserveTheSharedAxesAndRestoreTheLatestLayout(
            int? factionWidth
        )
        {
            GameObject window = new("Window", typeof(RectTransform));
            try
            {
                var control = (RectTransform)Bind(window.transform, "Frame");
                var binding = control.GetComponent<InterfaceLayerBinding>();
                UILayout.SetSourceRect(control, 20, 10, 100, 50);
                var shared = new[]
                {
                    new InterfaceLayer
                    {
                        ID = "Frame",
                        X = 30,
                        Width = 180,
                    },
                };
                var faction = new[]
                {
                    new InterfaceLayer
                    {
                        ID = "Frame",
                        Height = 40,
                        Width = factionWidth,
                    },
                };
                InterfaceLayerBinding.Apply(window, shared, faction);
                Assert.That(binding.GetLayoutRect(), Is.EqualTo(new RectInt(30, 10, 180, 40)));
                UILayout.SetSourceRect(control, 30, 16, 110, 55);
                Canvas.ForceUpdateCanvases();
                Assert.That(binding.GetLayoutRect(), Is.EqualTo(new RectInt(30, 16, 180, 40)));
                InterfaceLayerBinding.Apply(window, null, restoreDefaults: true);
                Assert.That(binding.GetLayoutRect(), Is.EqualTo(new RectInt(30, 16, 110, 55)));
                InterfaceLayerBinding.Apply(window, shared, faction);
                UILayout.SetSourceRect(control, 43, 17, 111, 56);
                InterfaceLayerBinding.Apply(window, shared, faction);
                Assert.That(binding.GetLayoutRect(), Is.EqualTo(new RectInt(30, 17, 180, 40)));
                InterfaceLayerBinding.Apply(window, null, restoreDefaults: true);
                Assert.That(binding.GetLayoutRect(), Is.EqualTo(new RectInt(43, 17, 111, 56)));
            }
            finally
            {
                Object.DestroyImmediate(window);
            }
        }

        /// <summary>
        /// Creates a test control with its authored draw order.
        /// </summary>
        /// <param name="parent">The test window.</param>
        /// <param name="name">The control identity and object name.</param>
        /// <returns>The registered control.</returns>
        private static Transform Bind(Transform parent, string name)
        {
            GameObject element = new(name, typeof(RectTransform));
            element.transform.SetParent(parent, false);
            element.AddComponent<InterfaceLayerBinding>().Configure(name);
            return element.transform;
        }
    }
}
