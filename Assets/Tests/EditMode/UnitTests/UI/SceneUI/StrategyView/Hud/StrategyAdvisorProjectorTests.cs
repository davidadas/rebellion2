using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Hud
{
    [TestFixture]
    public sealed class StrategyAdvisorProjectorTests
    {
        private Texture2D frame;

        /// <summary>
        /// Creates one reusable image for the frame lookup.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            frame = new Texture2D(1, 1);
        }

        /// <summary>
        /// Releases the frame owned by this fixture.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(frame);
        }

        [Test]
        public void TryProjectNotification_PendingAlert_RequestsBothRolesWithoutSubmittingPartialBatch()
        {
            var theme = new StrategyAdvisorTheme { AnimationImageRoot = "Pack/Frames" };
            var notification = new StrategyAdvisorNotificationTheme
            {
                Droid = new StrategyAdvisorAnimationTheme { Animation = "AlertA", FrameCount = 1 },
                Protocol = new StrategyAdvisorAnimationTheme
                {
                    Animation = "ReportA",
                    FrameCount = 1,
                },
            };
            bool pending = true;
            var requests = new List<string>();
            var projector = new StrategyAdvisorProjector(
                path =>
                {
                    requests.Add(path);
                    return pending && path.Contains("/Alert/") ? null : frame;
                },
                _ => throw new AssertionException("These cues are silent.")
            );

            Assert.IsFalse(
                projector.TryProjectNotification(theme, notification, true, out var batch)
            );
            Assert.IsEmpty(batch);
            CollectionAssert.AreEqual(
                new[]
                {
                    "Pack/Frames/Alert/AlertA/frame-000",
                    "Pack/Frames/Report/ReportA/frame-000",
                },
                requests
            );

            pending = false;
            Assert.IsTrue(projector.TryProjectNotification(theme, notification, true, out batch));
            Assert.AreEqual(2, batch.Count);
            Assert.IsTrue(batch[0].UsesDroid);
            Assert.IsFalse(batch[1].UsesDroid);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TryProjectAnimation_ExplicitFrames_UsesClipOnlyWhenArtworkIsMissing(
            bool complete
        )
        {
            var theme = new StrategyAdvisorTheme
            {
                ProtocolModelPath = "Pack/Protocol",
                AnimationImageRoot = "Pack/Frames",
            };
            var animation = new StrategyAdvisorAnimationTheme
            {
                AnimationPath = "Pack/Frames/Report/Signal/",
                FrameCount = 2,
                AudioPath = "Pack/Voices/Override",
                DelayBeforeSeconds = .25f,
            };
            var projector = new StrategyAdvisorProjector(
                path => complete || path.EndsWith("000", StringComparison.Ordinal) ? frame : null,
                path => path == animation.AudioPath ? 3f : 0f,
                _ => true
            );

            Assert.IsTrue(projector.TryProjectAnimation(theme, animation, false, out var cue));
            Assert.AreEqual(complete ? null : "Notifications__Report__Signal", cue.ModelClip);
            Assert.AreEqual(complete ? 2 : 0, cue.Frames.Count);
            Assert.AreEqual(2, cue.FrameCount);
            Assert.AreEqual(.25f, cue.DelayBeforeSeconds);
            Assert.AreEqual(3f, cue.MinimumPlaybackSeconds);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ProjectBriefing_ModelAndFrames_KeepTheSameVoiceAndTiming(bool useModel)
        {
            var theme = new StrategyBriefingTheme
            {
                UseProtocolModel = useModel,
                AnimationImageRoot = "Pack/Briefings",
                AudioRoot = "Pack/Voices",
            };
            var segment = new StrategyBriefingSegmentTheme
            {
                Animation = "Intro",
                FrameCount = 2,
                Audio = "Greeting",
                DelayBeforeSeconds = .5f,
            };
            var requests = new List<string>();
            var projector = new StrategyAdvisorProjector(
                path =>
                {
                    requests.Add(path);
                    return frame;
                },
                _ => 2f
            );

            var cue = projector.ProjectBriefing(theme, segment, holdFinalFrame: false);
            if (useModel)
            {
                Assert.AreEqual("Briefings__Intro", cue.ModelClip);
                Assert.IsEmpty(requests);
                cue = cue.ResolveMissingClip();
            }

            CollectionAssert.AreEqual(
                new[] { "Pack/Briefings/Intro/frame-000", "Pack/Briefings/Intro/frame-001" },
                requests
            );
            Assert.IsNull(cue.ModelClip);
            Assert.AreEqual(2, cue.Frames.Count);
            Assert.AreEqual("Pack/Voices/Greeting", cue.AudioPath);
            Assert.AreEqual(.5f, cue.DelayBeforeSeconds);
            Assert.AreEqual(2f, cue.MinimumPlaybackSeconds);
            Assert.IsFalse(cue.HoldFinalFrame);
        }
    }
}
