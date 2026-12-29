using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Rebellion.Tests.UI.Audio
{
    [TestFixture]
    public sealed class AudioManagerTests
    {
        private const string _trackAddress = "Pack/tone";

        private AudioManager manager;
        private ContentAssets assets;
        private AudioSource track;
        private bool previousRunInBackground;

        /// <summary>
        /// Creates an audio manager with a playing test track.
        /// </summary>
        /// <returns>The setup sequence.</returns>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            previousRunInBackground = Application.runInBackground;
            Application.runInBackground = false;
            string fixtureRoot = Path.Combine(
                Application.dataPath,
                "Tests/EditMode/UnitTests/Content/AudioFixtures"
            );
            assets = new ContentAssets(new ContentFileResolver(fixtureRoot, fixtureRoot));
            manager = AudioManager.EnsureExists();
            manager.InitializeContent(assets);
            manager.SendMessage("OnApplicationFocus", true);
            manager.PlayTrack(_trackAddress, true);

            AudioSource[] sources = manager.GetComponents<AudioSource>();
            float timeout = Time.realtimeSinceStartup + 10f;
            while (
                !sources.Any(source => source.loop && source.isPlaying)
                && Time.realtimeSinceStartup < timeout
            )
                yield return null;
            track = sources.SingleOrDefault(source => source.loop && source.isPlaying);
            Assert.IsNotNull(track, "The test music track did not start.");
        }

        /// <summary>
        /// Restores the background setting and releases the test audio manager.
        /// </summary>
        /// <returns>The cleanup sequence.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Application.runInBackground = previousRunInBackground;
            if (manager != null)
                Object.Destroy(manager.gameObject);
            yield return null;

            assets?.Dispose();
        }

        [UnityTest]
        public IEnumerator PlaySfxInstance_ListenerPaused_KeepsVoiceForResume()
        {
            bool previous = AudioListener.pause;
            AudioPlaybackHandle voice = manager.PlaySfxInstance(track.clip, true);
            try
            {
                yield return null;
                Assert.IsTrue(voice.Source.isPlaying);
                AudioListener.pause = true;
                yield return null;
                yield return null;
                Assert.IsTrue(voice.IsActive);

                AudioListener.pause = false;
                yield return null;
                Assert.IsTrue(voice.Source.isPlaying);
            }
            finally
            {
                AudioListener.pause = previous;
                voice.Stop();
            }
        }

        [UnityTest]
        public IEnumerator PauseSfx_VoiceStillLoading_DefersPlaybackUntilResume()
        {
            const string path = "Pack/tone.wav";
            AudioPlaybackHandle voice = manager.PlaySfxInstance(path);
            Assert.IsNotNull(voice.LoadCoroutine);
            manager.PauseSfx();
            var load = assets.LoadAudioAsync(path);
            float timeout = Time.realtimeSinceStartup + 10f;
            while (!load.IsCompleted && Time.realtimeSinceStartup < timeout)
                yield return null;
            Assert.IsTrue(load.IsCompletedSuccessfully, load.Exception?.ToString());
            yield return null;

            Assert.IsTrue(voice.IsActive);
            Assert.IsNull(voice.Source);
            Assert.IsTrue(track.isPlaying);

            manager.ResumeSfx();
            timeout = Time.realtimeSinceStartup + 10f;
            while (voice.Source == null && voice.IsActive && Time.realtimeSinceStartup < timeout)
                yield return null;
            Assert.IsNotNull(voice.Source);
            Assert.AreSame(load.Result, voice.Source.clip);
            Assert.IsTrue(voice.Source.isPlaying);
            voice.Stop();
        }

        [UnityTest]
        public IEnumerator StopSfx_PausedVoiceStillLoading_DoesNotStartOnResume()
        {
            const string path = "Pack/tone.wav";
            AudioPlaybackHandle voice = manager.PlaySfxInstance(path);
            manager.PauseSfx();
            manager.StopSfx();
            manager.ResumeSfx();

            var load = assets.LoadAudioAsync(path);
            float timeout = Time.realtimeSinceStartup + 10f;
            while (!load.IsCompleted && Time.realtimeSinceStartup < timeout)
                yield return null;
            Assert.IsTrue(load.IsCompletedSuccessfully, load.Exception?.ToString());
            yield return null;

            Assert.IsFalse(voice.IsActive);
            Assert.IsNull(voice.LoadCoroutine);
            Assert.IsNull(voice.Source);
            Assert.IsTrue(track.isPlaying);
        }

        [UnityTest]
        public IEnumerator PauseSfx_MissingVoice_ReleasesHandleWithoutResume()
        {
            AudioPlaybackHandle voice = manager.PlaySfxInstance("Pack/MissingVoice");
            manager.PauseSfx();
            float timeout = Time.realtimeSinceStartup + 10f;
            while (voice.IsActive && Time.realtimeSinceStartup < timeout)
                yield return null;

            Assert.IsFalse(voice.IsActive);
            Assert.IsNull(voice.LoadCoroutine);
            Assert.IsNull(voice.Source);
        }

        [UnityTest]
        public IEnumerator PlaySfxInstance_InvalidContentAddress_ReleasesHandleWithoutStartingSource()
        {
            AudioPlaybackHandle voice = manager.PlaySfxInstance("/Invalid/Voice");
            yield return null;

            Assert.IsFalse(voice.IsActive);
            Assert.IsNull(voice.LoadCoroutine);
            Assert.IsNull(voice.Source);
            Assert.IsTrue(track.isPlaying);
        }

        [UnityTest]
        public IEnumerator FocusLost_BackgroundEnabled_MusicAndAlertContinue()
        {
            Application.runInBackground = true;
            manager.SendMessage("OnApplicationFocus", false);
            AudioPlaybackHandle alert = manager.PlaySfxInstance(track.clip, true);
            yield return null;

            Assert.IsTrue(
                track.isPlaying,
                "Music should continue while running in the background."
            );
            Assert.IsTrue(alert.IsActive);
            Assert.IsTrue(alert.Source.isPlaying, "Alerts should play without focus.");

            manager.SendMessage("HandleAudioConfigurationChanged", true);
            yield return null;
            yield return null;
            Assert.IsTrue(
                track.isPlaying,
                "Music should recover from device changes in the background."
            );
            alert.Stop();
        }

        [UnityTest]
        public IEnumerator FocusLost_BackgroundDisabled_MusicResumesWhenFocusReturns()
        {
            manager.SendMessage("OnApplicationFocus", false);
            Assert.IsFalse(track.isPlaying);

            manager.SendMessage("OnApplicationFocus", true);
            yield return null;
            yield return null;
            Assert.IsTrue(track.isPlaying);
        }

        [UnityTest]
        public IEnumerator BackgroundEnabledAfterFocusLoss_ResumesInterruptedMusic()
        {
            manager.SendMessage("OnApplicationFocus", false);
            Assert.IsFalse(track.isPlaying);
            Application.runInBackground = true;
            yield return null;
            yield return null;
            Assert.IsTrue(track.isPlaying);
        }

        [UnityTest]
        public IEnumerator BackgroundDisabledAfterFocusLoss_SuspendsMusic()
        {
            Application.runInBackground = true;
            manager.SendMessage("OnApplicationFocus", false);
            Application.runInBackground = false;
            yield return null;
            yield return null;
            Assert.IsFalse(track.isPlaying);
        }

        [UnityTest]
        public IEnumerator FadeOutMusic_InterruptedTrack_DoesNotResumeAfterFocusReturns()
        {
            manager.SendMessage("OnApplicationFocus", false);
            manager.FadeOutMusic(0f);
            manager.SendMessage("OnApplicationFocus", true);
            yield return null;

            Assert.IsFalse(track.isPlaying);
        }
    }
}
