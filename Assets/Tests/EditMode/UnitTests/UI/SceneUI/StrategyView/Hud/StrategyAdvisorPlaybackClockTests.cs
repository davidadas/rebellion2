using NUnit.Framework;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Hud
{
    [TestFixture]
    public sealed class StrategyAdvisorPlaybackClockTests
    {
        [Test]
        public void Step_StartingDuringLongFrame_ExcludesTimeBeforeCue()
        {
            var clock = new StrategyAdvisorPlaybackClock();
            clock.Start(100, 4.0);

            Assert.AreEqual(0f, clock.Step(100, 4.002, .02f));
            Assert.That(clock.Step(101, 4.014, 1.08f), Is.EqualTo(.014f).Within(.00001f));
            Assert.AreEqual(.1f, clock.Step(102, 4.11, .1f));
        }

        [Test]
        public void Step_ResumedDuringPauseFrame_DiscardsTheEarlierStart()
        {
            var clock = new StrategyAdvisorPlaybackClock();
            clock.Start(1, 0.0);
            clock.Start(5, 1.0);

            Assert.That(clock.Step(6, 1.012, .32f), Is.EqualTo(.012f).Within(.00001f));
        }

        [Test]
        public void Step_ViewPreviouslyHidden_UsesOnlyTheCurrentFrame()
        {
            var clock = new StrategyAdvisorPlaybackClock();
            clock.Start(1, 0.0);

            Assert.AreEqual(.02f, clock.Step(6, 1.12, .02f));
        }
    }
}
