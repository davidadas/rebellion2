using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    public sealed class InterfaceLayerBindingTests
    {
        [Test]
        public void Apply_FactionOrderOverridesSharedOrder_RestoresTheAuthoredOrderWhenCleared()
        {
            GameObject root = new("Window");
            try
            {
                Transform backdrop = Bind(root.transform, "Backdrop");
                Transform text = Bind(root.transform, "Text");
                Transform button = Bind(root.transform, "Button");
                InterfaceLayer[] shared =
                {
                    new() { ID = "Backdrop", Order = 4 },
                };
                InterfaceLayer[] faction =
                {
                    new() { ID = "Backdrop", Order = -1 },
                };

                InterfaceLayerBinding.Apply(root, shared);
                Assert.That(
                    root.transform.Cast<Transform>(),
                    Is.EqualTo(new[] { text, button, backdrop })
                );

                InterfaceLayerBinding.Apply(root, shared, faction);
                Assert.That(
                    root.transform.Cast<Transform>(),
                    Is.EqualTo(new[] { backdrop, text, button })
                );

                InterfaceLayerBinding.Apply(root, shared);
                InterfaceLayerBinding.Apply(root, null, restoreDefaults: true);
                Assert.That(
                    root.transform.Cast<Transform>(),
                    Is.EqualTo(new[] { backdrop, text, button })
                );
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
