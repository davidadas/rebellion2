using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Gameplay;
using Rebellion.Tactical;
using Rebellion.Util.Random;
using CueKind = Rebellion.Game.Combat.ActiveBattle.NotificationKind;

namespace Rebellion.Tests.Tactical.Audio
{
    [TestFixture]
    public sealed class TacticalCombatNotificationsTests
    {
        private uint _clock;
        private bool _paused;
        private SystemRandomProvider _random;
        private TacticalCombatNotifications _notifications;
        private readonly List<Playback> _played = new();

        /// <summary>
        /// Creates a controlled presentation clock and an authored bank spanning all scheduling groups.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _clock = 0;
            _paused = false;
            _played.Clear();
            _random = new SystemRandomProvider(42);
            _notifications = new TacticalCombatNotifications(
                new[] { Message("TargetLocked", 4), Message("SmallExplosion", 1) },
                new[]
                {
                    Message("FleetReady", 1),
                    Message("ManeuverAcknowledged", 1),
                    Message("AttackRunAllWingsReportIn", 1),
                    Message("AttackRunAttackSpeed", 1),
                    Message("SilentCommand", 1, true),
                },
                _random,
                () => _clock,
                () => _paused,
                Play
            );
        }

        /// <summary>
        /// Releases the owned notification playbacks between cases.
        /// </summary>
        [TearDown]
        public void TearDown() => _notifications.Dispose();

        [Test]
        public void Enqueue_FirstMessage_ReturnsIncrementedQueueHandle()
        {
            Assert.AreEqual(2u, _notifications.Enqueue("FleetReady", CueKind.Voice));
        }

        [Test]
        public void Enqueue_IndependentGroups_UsesSeparateActiveCapacities()
        {
            for (int index = 0; index < 5; index++)
                _notifications.Enqueue("TargetLocked");
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            _notifications.Enqueue("AttackRunAllWingsReportIn", CueKind.AttackRunVoice);
            Assert.AreEqual(7, _played.Count);
        }

        [Test]
        public void Enqueue_FullEffectCapacity_DrawsVariantBeforeDeferring()
        {
            for (int index = 0; index < 6; index++)
                _notifications.Enqueue("TargetLocked");
            Assert.AreEqual(6, _random.CallCount);
            Assert.AreEqual(5, _played.Count);
        }

        [Test]
        public void Update_DeferredEffectStarts_DrawsAnotherVariant()
        {
            for (int index = 0; index < 6; index++)
                _notifications.Enqueue("TargetLocked");
            _played[0].IsPlaying = false;
            _notifications.Update();
            Assert.AreEqual(7, _random.CallCount);
            Assert.AreEqual(6, _played.Count);
        }

        [TestCase(225u, true)]
        [TestCase(226u, false)]
        public void Update_EffectPendingLifetime_UsesStrictExpiry(uint elapsed, bool shouldStart)
        {
            for (int index = 0; index < 6; index++)
                _notifications.Enqueue("SmallExplosion");
            _clock = elapsed;
            _played[0].IsPlaying = false;
            _notifications.Update();
            Assert.AreEqual(shouldStart ? 6 : 5, _played.Count);
        }

        [TestCase(8000u, false, true)]
        [TestCase(8001u, false, false)]
        [TestCase(32000u, true, true)]
        [TestCase(32001u, true, false)]
        public void Update_AdvisorPendingLifetime_ExtendsOnlyWhileSimulationPaused(
            uint elapsed,
            bool paused,
            bool shouldStart
        )
        {
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            _notifications.Enqueue("ManeuverAcknowledged", CueKind.Voice);
            _clock = elapsed;
            _paused = paused;
            _played[0].IsPlaying = false;
            _notifications.Update();
            Assert.AreEqual(shouldStart ? 2 : 1, _played.Count);
        }

        [TestCase(3000u, true)]
        [TestCase(3001u, false)]
        public void Update_ThirdGroupPendingLifetime_UsesThreeSeconds(
            uint elapsed,
            bool shouldStart
        )
        {
            _notifications.Enqueue("AttackRunAllWingsReportIn", CueKind.AttackRunVoice);
            _notifications.Enqueue("AttackRunAttackSpeed", CueKind.AttackRunVoice);
            _clock = elapsed;
            _paused = true;
            _played[0].IsPlaying = false;
            _notifications.Update();
            Assert.AreEqual(shouldStart ? 2 : 1, _played.Count);
        }

        [Test]
        public void Update_DisabledScheduling_RemovesFinishedActiveWithoutStartingPending()
        {
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            _notifications.Enqueue("ManeuverAcknowledged", CueKind.Voice);
            _notifications.Enabled = false;
            _played[0].IsPlaying = false;
            _notifications.Update();
            Assert.AreEqual(1, _played.Count);
            _notifications.Enabled = true;
            _notifications.Update();
            Assert.AreEqual(2, _played.Count);
        }

        [Test]
        public void Enqueue_DisabledScheduling_ReturnsZeroAndDoesNotSelectVariant()
        {
            _notifications.Enabled = false;
            Assert.AreEqual(0u, _notifications.Enqueue("TargetLocked"));
            Assert.AreEqual(0, _random.CallCount);
            _notifications.Enabled = true;
            Assert.AreEqual(3u, _notifications.Enqueue("TargetLocked"));
        }

        [Test]
        public void Enqueue_LoopWithAvailableCapacity_PassesLoopToPlaybackOwner()
        {
            uint queueID = _notifications.Enqueue("FleetReady", CueKind.Voice, true);
            Assert.IsTrue(_played[0].Loop);
            _notifications.Stop(queueID);
            Assert.AreEqual(1, _played[0].StopCount);
        }

        [Test]
        public void Enqueue_LoopWithFullCapacity_DropsInsteadOfDeferring()
        {
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            Assert.AreEqual(
                0u,
                _notifications.Enqueue("ManeuverAcknowledged", CueKind.Voice, true)
            );
            _played[0].IsPlaying = false;
            _notifications.Update();
            Assert.AreEqual(1, _played.Count);
        }

        [Test]
        public void Stop_PendingHandle_LeavesPendingRequestOwnedByQueue()
        {
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            uint pending = _notifications.Enqueue("ManeuverAcknowledged", CueKind.Voice);
            _notifications.Stop(pending);
            _played[0].IsPlaying = false;
            _notifications.Update();
            Assert.AreEqual(2, _played.Count);
        }

        [Test]
        public void Update_MultiplePendingMessages_PreservesAscendingQueueHandleOrder()
        {
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            _notifications.Enqueue("ManeuverAcknowledged", CueKind.Voice);
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            _played[0].IsPlaying = false;
            _notifications.Update();
            _played[1].IsPlaying = false;
            _notifications.Update();
            Assert.That(
                _played.ConvertAll(playback => playback.Path),
                Is.EqualTo(new[] { "FleetReady-0", "ManeuverAcknowledged-0", "FleetReady-0" })
            );
        }

        [Test]
        public void Update_MissingResourceSlot_ReleasesFailedStartBeforeNextRequest()
        {
            uint missing = _notifications.Enqueue("SilentCommand", CueKind.Voice);
            Assert.AreEqual(2u, missing);
            Assert.IsEmpty(_played);
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            Assert.AreEqual(1, _played.Count);
        }

        [Test]
        public void Update_UnsignedClockWrap_PreservesElapsedPendingLifetime()
        {
            _clock = uint.MaxValue - 100;
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            _notifications.Enqueue("ManeuverAcknowledged", CueKind.Voice);
            _clock = 100;
            _played[0].IsPlaying = false;
            _notifications.Update();
            Assert.AreEqual(2, _played.Count);
        }

        [Test]
        public void Dispose_ActiveAndPendingMessages_StopsOnlyActiveOwnedPlayback()
        {
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            _notifications.Enqueue("ManeuverAcknowledged", CueKind.Voice);
            _notifications.Dispose();
            Assert.AreEqual(1, _played.Count);
            Assert.AreEqual(1, _played[0].StopCount);
        }

        [Test]
        public void ReleasePlaybacks_ActiveGroups_StopsResourcesBeforeRemovingQueueRecords()
        {
            uint effect = _notifications.Enqueue("TargetLocked");
            uint advisor = _notifications.Enqueue("FleetReady", CueKind.Voice);
            uint message = _notifications.Enqueue(
                "AttackRunAllWingsReportIn",
                CueKind.AttackRunVoice
            );

            _notifications.ReleasePlaybacks();

            Assert.AreEqual(3, _played.Count);
            foreach (Playback playback in _played)
            {
                Assert.AreEqual(1, playback.StopCount);
                Assert.IsFalse(playback.IsPlaying);
            }
            Assert.IsTrue(_notifications.IsActive(effect));
            Assert.IsTrue(_notifications.IsActive(advisor));
            Assert.IsTrue(_notifications.IsActive(message));
            _notifications.Update();
            Assert.IsFalse(_notifications.IsActive(effect));
            Assert.IsFalse(_notifications.IsActive(advisor));
            Assert.IsFalse(_notifications.IsActive(message));
        }

        [Test]
        public void ReleasePlaybacks_RepeatedRelease_DoesNotStopReleasedHandleTwice()
        {
            _notifications.Enqueue("FleetReady", CueKind.Voice);

            _notifications.ReleasePlaybacks();
            _notifications.ReleasePlaybacks();
            _notifications.Dispose();

            Assert.AreEqual(1, _played[0].StopCount);
        }

        [Test]
        public void ReleasePlaybacks_DeferredRequest_PreservesPendingQueueAndSchedulingState()
        {
            _notifications.Enqueue("FleetReady", CueKind.Voice);
            uint pending = _notifications.Enqueue("ManeuverAcknowledged", CueKind.Voice);
            _notifications.Enabled = false;

            _notifications.ReleasePlaybacks();
            _notifications.Update();

            Assert.AreEqual(1, _played.Count);
            Assert.IsFalse(_notifications.IsActive(pending));
            Assert.IsFalse(_notifications.Enabled);
            _notifications.Enabled = true;
            _notifications.Update();
            Assert.AreEqual(2, _played.Count);
            Assert.IsTrue(_notifications.IsActive(pending));
            StringAssert.StartsWith("ManeuverAcknowledged-", _played[1].Path);
        }

        [Test]
        public void Update_ReloadedQueue_PreservesActiveVariantsAndPendingDraws()
        {
            _clock = 500;
            List<string> clips = Message("weapon-discharge", 4).Variants;
            uint first = _notifications.EnqueueClips(clips);
            for (int index = 1; index < 5; index++)
                _notifications.EnqueueClips(clips);
            uint pending = _notifications.EnqueueClips(clips);
            _played[0].PositionSamples = 1234;
            string variant = _played[0].Path;
            ActiveBattle.NotificationQueue saved =
                SerializationHelper.Deserialize<ActiveBattle.NotificationQueue>(
                    SerializationHelper.Serialize(_notifications.CaptureState())
                );
            _notifications.Dispose();
            _played.Clear();

            _clock = 35000;
            _notifications = new TacticalCombatNotifications(
                System.Array.Empty<TacticalCombatCue>(),
                System.Array.Empty<TacticalCombatCue>(),
                _random,
                () => _clock,
                () => _paused,
                Play
            );
            _notifications.RestoreState(saved);
            _notifications.Update();

            Assert.AreEqual(6, _random.CallCount);
            Assert.AreEqual(5, _played.Count);
            Assert.AreEqual(variant, _played[0].Path);
            Assert.AreEqual(1234, _played[0].PositionSamples);
            Assert.IsTrue(_notifications.IsActive(first));
            Assert.IsFalse(_notifications.IsActive(pending));
            _played[0].IsPlaying = false;

            _notifications.Update();

            Assert.AreEqual(7, _random.CallCount);
            Assert.IsTrue(_notifications.IsActive(pending));
        }

        /// <summary>
        /// Starts and records an owned playback through the scheduler's public playback boundary.
        /// </summary>
        /// <param name="clip">The selected clip.</param>
        /// <param name="loop">Whether the playback repeats.</param>
        /// <returns>The playback activity handle.</returns>
        private ITacticalCombatNotificationPlayback Play(string clip, bool loop)
        {
            Playback playback = new(clip, loop);
            _played.Add(playback);
            return playback;
        }

        /// <summary>
        /// Creates a cue with ordered clip variants.
        /// </summary>
        /// <param name="name">The cue name.</param>
        /// <param name="count">The number of variants.</param>
        /// <param name="missing">Whether the source bank contains no resource in those slots.</param>
        /// <returns>The addressed message bank.</returns>
        private static TacticalCombatCue Message(string name, int count, bool missing = false)
        {
            TacticalCombatCue result = new() { Name = name };
            for (int index = 0; index < count; index++)
                result.Variants.Add(missing ? null : name + "-" + index);
            return result;
        }

        private sealed class Playback
            : ITacticalCombatNotificationPlayback,
                ITacticalCombatNotificationPosition
        {
            public string Path { get; }
            public bool Loop { get; }
            public bool IsPlaying { get; set; } = true;
            public int StopCount { get; private set; }
            public int PositionSamples { get; set; }

            /// <summary>
            /// Captures the playback request independently of the scheduler's active queue.
            /// </summary>
            /// <param name="path">The selected clip address.</param>
            /// <param name="loop">Whether playback repeats.</param>
            public Playback(string path, bool loop)
            {
                Path = path;
                Loop = loop;
            }

            /// <summary>
            /// Records stopping this owned playback.
            /// </summary>
            public void Stop()
            {
                StopCount++;
                IsPlaying = false;
            }
        }
    }
}
