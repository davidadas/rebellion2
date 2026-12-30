using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Hud
{
    [TestFixture]
    public class StrategyAdvisorViewDataTests
    {
        [Test]
        public void AnimationData_ModelCue_PreservesSourceTimingWithoutAllocatingFrames()
        {
            var data = new StrategyAdvisorAnimationViewData(
                "Briefings__Opening",
                71,
                false,
                "Pack/Voices/Opening",
                .3f,
                6f,
                true
            );

            Assert.IsEmpty(data.Frames);
            Assert.AreEqual(71, data.FrameCount);
            Assert.AreEqual("Briefings__Opening", data.ModelClip);
            Assert.AreEqual(.3f, data.DelayBeforeSeconds);
            Assert.AreEqual(6f, data.MinimumPlaybackSeconds);
            Assert.IsTrue(data.HoldFinalFrame);
        }

        [Test]
        public void AnimationData_ModelCueWithZeroDuration_RejectsInvalidCount()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new StrategyAdvisorAnimationViewData("Idle", 0, false, null, 0f, 0f)
            );
        }

        [Test]
        public void AnimationData_NullFrames_UsesEmptySnapshot()
        {
            StrategyAdvisorAnimationViewData data = new StrategyAdvisorAnimationViewData(
                null,
                true,
                "Audio/Advisor",
                -1f,
                -2f
            );

            Assert.IsEmpty(data.Frames);
            Assert.IsTrue(data.UsesDroid);
            Assert.AreEqual("Audio/Advisor", data.AudioPath);
            Assert.AreEqual(0f, data.DelayBeforeSeconds);
            Assert.AreEqual(0f, data.MinimumPlaybackSeconds);
        }

        [Test]
        public void AnimationData_SourceFrames_CopiesIntoReadOnlySnapshot()
        {
            Texture2D first = new Texture2D(4, 4);
            Texture2D second = new Texture2D(4, 4);
            List<Texture2D> source = new List<Texture2D> { first, second };

            StrategyAdvisorAnimationViewData data = new StrategyAdvisorAnimationViewData(
                source,
                false,
                null
            );
            source[0] = second;

            CollectionAssert.AreEqual(new[] { first, second }, data.Frames);
            Assert.AreEqual(2, data.FrameCount);
            Assert.IsNull(data.ModelClip);
            Assert.IsFalse(data.UsesDroid);
            Assert.IsNull(data.AudioPath);
            Assert.Throws<NotSupportedException>(() => ((IList<Texture2D>)data.Frames).Add(first));

            UnityEngine.Object.DestroyImmediate(second);
            UnityEngine.Object.DestroyImmediate(first);
        }
    }
}
