using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Rebellion.Tests.UI.SceneUI.Cutscenes
{
    [TestFixture]
    public sealed class CutsceneSkipHoldTests : InputTestFixture
    {
        private CutsceneSkipHold _hold;
        private Keyboard _keyboard;
        private Mouse _mouse;

        /// <summary>
        /// Creates isolated devices and samples one neutral frame.
        /// </summary>
        [SetUp]
        public override void Setup()
        {
            base.Setup();
            _mouse = InputSystem.AddDevice<Mouse>();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _hold = new CutsceneSkipHold();
            Sample(0);
        }

        [TestCase(KeyCode.Mouse0)]
        [TestCase(KeyCode.Space)]
        [TestCase(KeyCode.Escape)]
        public void Advance_UninterruptedHold_SkipsAfterTwoSeconds(KeyCode key)
        {
            ButtonControl button = key switch
            {
                KeyCode.Mouse0 => _mouse.leftButton,
                KeyCode.Space => _keyboard.spaceKey,
                _ => _keyboard.escapeKey,
            };

            Press(button);

            Assert.IsFalse(Sample(7));
            Assert.AreEqual(key, _hold.Control);
            Assert.AreEqual(1f, _hold.Opacity);
            Assert.AreEqual(0f, _hold.Progress);
            Assert.IsFalse(Sample(8));
            Assert.AreEqual(0.5f, _hold.Progress);
            Assert.IsFalse(Sample(8.999));
            Assert.IsTrue(Sample(9));
            Assert.AreEqual(1f, _hold.Progress);
        }

        [Test]
        public void Advance_RepeatedShortPresses_ResetProgressEveryTime()
        {
            for (int i = 0; i < 4; i++)
            {
                Press(_mouse.leftButton);
                Assert.IsFalse(Sample(i * 2));
                Assert.AreEqual(0f, _hold.Progress);
                Assert.IsFalse(Sample(i * 2 + 1.9));
                Release(_mouse.leftButton);
                Assert.IsFalse(Sample(i * 2 + 1.99));
                Assert.AreEqual(0f, _hold.Progress);
            }
        }

        [Test]
        public void Advance_Tap_ShowsThenFadesTheHint()
        {
            Press(_mouse.leftButton);
            Sample(1);
            Release(_mouse.leftButton);

            Assert.IsFalse(Sample(1.1));
            Assert.AreEqual(1f, _hold.Opacity);
            Assert.IsFalse(Sample(2.6));
            Assert.That(_hold.Opacity, Is.InRange(0.1f, 0.9f));
            Assert.IsFalse(Sample(3));
            Assert.AreEqual(0f, _hold.Opacity);
        }

        [Test]
        public void Advance_ReleaseAndRepressBetweenFrames_RestartsTimer()
        {
            Press(_keyboard.spaceKey);
            Sample(1);
            Release(_keyboard.spaceKey, queueEventOnly: true);
            Press(_keyboard.spaceKey);

            Assert.IsFalse(Sample(2.99));
            Assert.AreEqual(0f, _hold.Progress);
            Assert.IsFalse(Sample(3.1));
        }

        [Test]
        public void Advance_OverlappingControls_DoesNotTransferTime()
        {
            Press(_mouse.leftButton);
            Sample(1);
            Press(_keyboard.escapeKey);
            Sample(2.8);
            Release(_mouse.leftButton);

            Assert.IsFalse(Sample(2.9));
            Assert.IsFalse(Sample(6));
            Assert.AreEqual(0f, _hold.Progress);
        }

        [Test]
        public void Advance_HeldWhenNextMovieStarts_RequiresFreshPress()
        {
            Press(_mouse.leftButton);
            Sample(1);
            Assert.IsTrue(Sample(3));
            _hold = new CutsceneSkipHold();

            Assert.IsFalse(Sample(4));
            Assert.IsFalse(Sample(7));
            Assert.AreEqual(0f, _hold.Opacity);
            Release(_mouse.leftButton);
            Sample(7.1);
            Press(_mouse.leftButton);
            Assert.IsFalse(Sample(8));
            Assert.IsTrue(Sample(10));
        }

        [Test]
        public void Reset_InterruptedHold_RequiresReleaseAfterFocusReturns()
        {
            Press(_keyboard.escapeKey);
            Sample(1);
            Sample(2.9);
            _hold.Reset();

            Assert.AreEqual(0f, _hold.Progress);
            Assert.AreEqual(0f, _hold.Opacity);
            Assert.IsFalse(Sample(35));
            Assert.IsFalse(Sample(38));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Advance_UnrelatedControl_ShowsHintWithoutSkipping(bool mouse)
        {
            if (mouse)
                Press(_mouse.rightButton);
            else
                Press(_keyboard.enterKey);

            Assert.IsFalse(Sample(1));
            Assert.AreEqual(1f, _hold.Opacity);
            Assert.IsFalse(Sample(4));
            Assert.AreEqual(0f, _hold.Progress);
        }

        [Test]
        public void Advance_TacticalMovie_IgnoresHeldSpace()
        {
            Press(_keyboard.spaceKey);

            Assert.IsFalse(Sample(1, CutsceneSkipInput.EscapeOrPrimaryPointer));
            Assert.IsFalse(Sample(4, CutsceneSkipInput.EscapeOrPrimaryPointer));
            Assert.AreEqual(0f, _hold.Progress);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Advance_TacticalMovie_RequiresHoldOnAllowedButton(bool mouse)
        {
            ButtonControl button = mouse ? _mouse.leftButton : _keyboard.escapeKey;
            Press(button);
            Assert.IsFalse(Sample(1, CutsceneSkipInput.EscapeOrPrimaryPointer));
            Assert.IsFalse(Sample(2.99, CutsceneSkipInput.EscapeOrPrimaryPointer));
            Assert.IsTrue(Sample(3, CutsceneSkipInput.EscapeOrPrimaryPointer));
        }

        [Test]
        public void Advance_DeviceRemoved_CancelsGesture()
        {
            Press(_mouse.leftButton);
            Sample(1);
            InputSystem.RemoveDevice(_mouse);

            Assert.IsFalse(Sample(4));
            Assert.AreEqual(0f, _hold.Progress);
        }

        /// <summary>
        /// Samples one movie frame, then advances input edge tracking.
        /// </summary>
        /// <param name="now">Unscaled playback time.</param>
        /// <param name="mode">The movie's skip policy.</param>
        /// <returns>Whether to finish playback.</returns>
        private bool Sample(double now, CutsceneSkipInput mode = CutsceneSkipInput.HoldToSkip)
        {
            bool completed = _hold.Advance(mode, now);
            InputSystem.Update();
            return completed;
        }
    }
}
