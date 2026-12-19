using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    public sealed class InterfaceLayerPlacementTests
    {
        [Test]
        public void Apply_ClonedRows_UseLocalBoundsAndKeepTheirAnchorsAfterReset()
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

                template.gameObject.SetActive(false);
                var shared = new[]
                {
                    new InterfaceLayer { ID = "Row/Name", Order = 2 },
                };
                var faction = new[]
                {
                    new InterfaceLayer
                    {
                        ID = "Row/Name",
                        PositionOffset = new SourcePointLayout
                        {
                            X = 15,
                            Y = 3,
                            Width = 90,
                            Height = 18,
                        },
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
                var initialPosition = copy.anchoredPosition;
                copy.anchoredPosition = new Vector2(initialPosition.x, 30);
                Canvas.ForceUpdateCanvases();
                Assert.That(copy.anchoredPosition.x, Is.EqualTo(initialPosition.x));
                Assert.That(copy.anchoredPosition.y - initialPosition.y, Is.EqualTo(29));
                InterfaceLayerBinding.Apply(root, shared);
                Assert.That(template.anchoredPosition, Is.EqualTo(new Vector2(3, 1)));
                Assert.That(copy.anchorMax, Is.EqualTo(Vector2.one));
                Assert.That(copy.sizeDelta, Is.EqualTo(new Vector2(-20, -8)));
                Assert.That(copy.anchoredPosition, Is.EqualTo(new Vector2(3, 30)));
            }
            finally
            {
                Object.DestroyImmediate(root);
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
