using System.Linq;
using NUnit.Framework;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Missions
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class MissionParticipantRowViewTests
    {
        private const string _prefabPath =
            "Assets/Prefabs/UI/StrategyView/Missions/MissionsParticipantRow.prefab";

        private GameObject rowObject;
        private MissionParticipantRowView row;
        private Texture2D texture;

        /// <summary>
        /// Opens the authored participant row and creates its fixture texture.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            rowObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            row = rowObject.GetComponent<MissionParticipantRowView>();
            texture = new Texture2D(84, 42);
        }

        /// <summary>
        /// Releases the fixture texture and hierarchy.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(rowObject);
        }

        [Test]
        public void Render_OfficerArtworkOrder_DrawsTravelBehindPortrait()
        {
            row.Render(CreateData(GameplayArtworkOrder.OfficerDefault));

            Assert.Less(
                Image("StatusOverlayImage").transform.GetSiblingIndex(),
                Image("EntityImage").transform.GetSiblingIndex()
            );
        }

        [Test]
        public void Render_StandardArtworkOrder_DrawsTravelAboveUnit()
        {
            row.Render(CreateData(GameplayArtworkOrder.Resolve(null)));

            Assert.Greater(
                Image("StatusOverlayImage").transform.GetSiblingIndex(),
                Image("EntityImage").transform.GetSiblingIndex()
            );
        }

        /// <summary>
        /// Creates one participant presentation with the requested drawing order.
        /// </summary>
        /// <param name="order">The requested back-to-front artwork order.</param>
        /// <returns>The participant presentation.</returns>
        private MissionParticipantRowRenderData CreateData(
            System.Collections.Generic.IReadOnlyList<GameplayArtworkLayer> order
        ) => new("Participant", Color.white, null, texture, texture, order);

        [Test]
        public void SetAvailableWidth_NarrowThenRestore_PreservesThePortraitAndLabelMargins()
        {
            var root = (RectTransform)row.transform;
            var label = row.GetComponentInChildren<TMPro.TMP_Text>(true).rectTransform;
            var image = Image("EntityImage").rectTransform;
            RectInt original = UILayout.GetSourceRect(root);
            RectInt text = UILayout.GetSourceRect(label);
            RectInt portrait = UILayout.GetSourceRect(image);
            row.SetAvailableWidth(8);
            Assert.That(root.rect.width, Is.EqualTo(8));
            row.SetAvailableWidth(original.width);
            Assert.That(UILayout.GetSourceRect(label), Is.EqualTo(text));
            Assert.That(UILayout.GetSourceRect(image), Is.EqualTo(portrait));
        }

        /// <summary>
        /// Finds one authored row image.
        /// </summary>
        /// <param name="name">The image object name.</param>
        /// <returns>The matching image.</returns>
        private RawImage Image(string name) =>
            row.GetComponentsInChildren<RawImage>().Single(image => image.name == name);
    }
}
