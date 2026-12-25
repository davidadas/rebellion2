using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorPackRecoveryViewTests : ContentEditorViewTestBase
    {
        [Test]
        public void Show_ScrollableList_KeepsArchiveButtonsInsideViewportWidth()
        {
            var review = view.ModManager.PackRecovery;
            var sources = Enumerable
                .Range(0, 12)
                .Select(index => new ContentEditorPackRecoveryView.Source
                {
                    Required = new ContentPackDependency { ID = $"Pack{index}", Version = "1.0.0" },
                })
                .ToArray();
            review.Show(sources, Array.Empty<ThunderstorePackage>(), null, null);
            Canvas.ForceUpdateCanvases();

            var viewport = review
                .GetComponentInChildren<ScrollAreaLayout>()
                .ScrollArea.ViewportRoot;
            var archive = review.GetComponentsInChildren<Button>().First(b => b.name == "Archive");
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                viewport,
                archive.transform
            );
            Assert.That(bounds.max.x, Is.LessThanOrEqualTo(viewport.rect.xMax));
        }
    }
}
