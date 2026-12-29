using System.Collections.Generic;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorGameplayArtworkOrderTests
    {
        [Test]
        public void AlignWithPlacement_ForegroundEffect_PlacesSubjectBeforeVisibleEffects()
        {
            var layers = Layers();

            ContentEditorGameplayArtworkOrder.AlignWithPlacement(layers, true);

            Assert.IsTrue(ContentEditorGameplayArtworkOrder.HasForegroundContent(layers));
            CollectionAssert.AreEqual(
                new[]
                {
                    ContentEditorArtworkLayerRole.Background,
                    ContentEditorArtworkLayerRole.Subject,
                    ContentEditorArtworkLayerRole.Effect,
                },
                Roles(layers)
            );
        }

        [Test]
        public void AlignWithPlacement_MixedForegroundEffects_RetainsLayersOnBothSides()
        {
            var layers = Layers();
            layers.Add(
                new ContentEditorArtworkLayer { Role = ContentEditorArtworkLayerRole.Effect }
            );
            var authored = layers.ToArray();

            ContentEditorGameplayArtworkOrder.AlignWithPlacement(layers, true);

            CollectionAssert.AreEqual(authored, layers);
        }

        [Test]
        public void AlignWithPlacement_BackgroundEffect_PlacesSubjectAfterEveryEffect()
        {
            var layers = Layers();
            (layers[1], layers[2]) = (layers[2], layers[1]);

            ContentEditorGameplayArtworkOrder.AlignWithPlacement(layers, false);

            Assert.IsFalse(ContentEditorGameplayArtworkOrder.HasForegroundContent(layers));
            CollectionAssert.AreEqual(
                new[]
                {
                    ContentEditorArtworkLayerRole.Background,
                    ContentEditorArtworkLayerRole.Effect,
                    ContentEditorArtworkLayerRole.Subject,
                },
                Roles(layers)
            );
        }

        [Test]
        public void AlignWithPlacement_HiddenEffect_DoesNotCreateForegroundContent()
        {
            var layers = Layers(hidden: true);

            ContentEditorGameplayArtworkOrder.AlignWithPlacement(layers, true);

            Assert.IsFalse(ContentEditorGameplayArtworkOrder.HasForegroundContent(layers));
            CollectionAssert.AreEqual(
                new[]
                {
                    ContentEditorArtworkLayerRole.Background,
                    ContentEditorArtworkLayerRole.Subject,
                    ContentEditorArtworkLayerRole.Effect,
                },
                Roles(layers)
            );
            Assert.IsTrue(ContentEditorGameplayArtworkOrder.HasForegroundPlacement(layers));
        }

        [Test]
        public void GetEffectInsertionIndex_BackgroundPlacement_InsertsBeforeSubject()
        {
            var layers = Layers();
            ContentEditorGameplayArtworkOrder.AlignWithPlacement(layers, false);

            int insertion = ContentEditorGameplayArtworkOrder.GetEffectInsertionIndex(
                layers,
                false
            );
            layers.Insert(insertion, new ContentEditorArtworkLayer());

            Assert.IsFalse(ContentEditorGameplayArtworkOrder.HasForegroundPlacement(layers));
            Assert.AreEqual(2, insertion);
        }

        [Test]
        public void GetEffectInsertionIndex_ForegroundPlacement_InsertsAfterExistingEffects()
        {
            var layers = Layers();
            ContentEditorGameplayArtworkOrder.AlignWithPlacement(layers, true);

            int insertion = ContentEditorGameplayArtworkOrder.GetEffectInsertionIndex(layers, true);
            layers.Insert(insertion, new ContentEditorArtworkLayer());

            Assert.IsTrue(ContentEditorGameplayArtworkOrder.HasForegroundPlacement(layers));
            Assert.AreEqual(3, insertion);
        }

        /// <summary>
        /// Creates one background, effect, and subject stack.
        /// </summary>
        /// <param name="hidden">Whether the effect is hidden.</param>
        /// <returns>The editable test stack.</returns>
        private static List<ContentEditorArtworkLayer> Layers(bool hidden = false) =>
            new()
            {
                new ContentEditorArtworkLayer { Role = ContentEditorArtworkLayerRole.Background },
                new ContentEditorArtworkLayer
                {
                    Role = ContentEditorArtworkLayerRole.Effect,
                    Hidden = hidden,
                },
                new ContentEditorArtworkLayer { Role = ContentEditorArtworkLayerRole.Subject },
            };

        /// <summary>
        /// Reads only the semantic roles from an editable stack.
        /// </summary>
        /// <param name="layers">The layers to inspect.</param>
        /// <returns>The roles in back-to-front order.</returns>
        private static ContentEditorArtworkLayerRole[] Roles(
            IEnumerable<ContentEditorArtworkLayer> layers
        ) =>
            System.Linq.Enumerable.ToArray(
                System.Linq.Enumerable.Select(layers, layer => layer.Role)
            );
    }
}
