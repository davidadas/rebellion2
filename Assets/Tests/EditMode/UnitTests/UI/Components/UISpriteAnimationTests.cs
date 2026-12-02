using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.Components
{
    [TestFixture]
    public class UISpriteAnimationTests
    {
        private GameObject gameObject;
        private Image image;
        private UISpriteAnimation animation;
        private Texture2D animationTexture;
        private Texture2D firstTexture;
        private Texture2D secondTexture;
        private Texture2D pressedTexture;
        private Sprite firstSprite;
        private Sprite secondSprite;
        private Sprite pressedSprite;

        /// <summary>
        /// Creates the image, animation behavior, and test sprites.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            gameObject = new GameObject(
                "SpriteAnimation",
                typeof(Image),
                typeof(UISpriteAnimation)
            );
            image = gameObject.GetComponent<Image>();
            animation = gameObject.GetComponent<UISpriteAnimation>();
            animationTexture = new Texture2D(2, 1);
            firstSprite = CreateSprite(out firstTexture);
            secondSprite = CreateSprite(out secondTexture);
            pressedSprite = CreateSprite(out pressedTexture);
        }

        /// <summary>
        /// Releases the test object and generated sprite resources.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(gameObject);
            UnityEngine.Object.DestroyImmediate(firstSprite);
            UnityEngine.Object.DestroyImmediate(secondSprite);
            UnityEngine.Object.DestroyImmediate(pressedSprite);
            UnityEngine.Object.DestroyImmediate(animationTexture);
            UnityEngine.Object.DestroyImmediate(firstTexture);
            UnityEngine.Object.DestroyImmediate(secondTexture);
            UnityEngine.Object.DestroyImmediate(pressedTexture);
        }

        [Test]
        public void Configure_MultipleFrames_InstallsFirstFrameAndReportsAnimated()
        {
            animation.Configure(animationTexture, 2, 2, 0.1f);

            Assert.AreSame(animationTexture, image.sprite.texture);
            Assert.AreEqual(new Rect(0f, 0f, 1f, 1f), image.sprite.rect);
            Assert.IsTrue(animation.IsAnimated);
        }

        [Test]
        public void Configure_AnimatedFramesWithInvalidInterval_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                animation.Configure(animationTexture, 2, 2, 0f)
            );
        }

        [Test]
        public void OnPointerDown_RepeatedPrimaryPress_SwapsAndRestoresOriginalSprite()
        {
            image.sprite = firstSprite;
            animation.Configure(null, 0, 0, 0f, pressedSprite);
            PointerEventData eventData = new(null) { button = PointerEventData.InputButton.Left };

            animation.OnPointerDown(eventData);
            animation.OnPointerDown(eventData);
            Assert.AreSame(pressedSprite, image.sprite);

            animation.OnPointerUp(eventData);
            Assert.AreSame(firstSprite, image.sprite);
        }

        /// <summary>
        /// Creates a one-pixel sprite and exposes its owned texture for cleanup.
        /// </summary>
        /// <param name="texture">Receives the generated texture.</param>
        /// <returns>The generated sprite.</returns>
        private static Sprite CreateSprite(out Texture2D texture)
        {
            texture = new Texture2D(1, 1);
            return Sprite.Create(texture, new Rect(0, 0, 1, 1), Vector2.zero);
        }
    }
}
