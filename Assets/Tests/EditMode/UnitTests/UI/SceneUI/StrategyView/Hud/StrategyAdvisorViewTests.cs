using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Hud
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class StrategyAdvisorViewTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private Texture2D _droidIdleTexture;
        private Texture2D _droidPlaybackTexture;
        private Texture2D _protocolFirstTexture;
        private Texture2D _protocolIdleTexture;
        private Texture2D _protocolSecondTexture;
        private GameObject _rootObject;
        private StrategyAdvisorView _view;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _view = _rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            _protocolIdleTexture = new Texture2D(20, 30);
            _droidIdleTexture = new Texture2D(20, 30);
            _protocolFirstTexture = new Texture2D(20, 30);
            _protocolSecondTexture = new Texture2D(20, 30);
            _droidPlaybackTexture = new Texture2D(20, 30);
            UIComponentTestHelper.InvokeLifecycle(_view, "Awake");
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_droidPlaybackTexture);
            UnityEngine.Object.DestroyImmediate(_protocolSecondTexture);
            UnityEngine.Object.DestroyImmediate(_protocolFirstTexture);
            UnityEngine.Object.DestroyImmediate(_droidIdleTexture);
            UnityEngine.Object.DestroyImmediate(_protocolIdleTexture);
            UnityEngine.Object.DestroyImmediate(_rootObject);
        }

        /// <summary>
        /// Loads the requested portrait pair for this view.
        /// </summary>
        /// <param name="theme">The test faction's advisor settings.</param>
        /// <param name="models">The test model cache.</param>
        /// <param name="assets">The test portrait source.</param>
        /// <returns>The view's loading task.</returns>
        private Task PrepareModelsAsync(
            StrategyAdvisorTheme theme,
            ContentModelCache models,
            ContentAssets assets
        ) =>
            _view.PrepareModelsAsync(
                droid =>
                    StrategyAdvisorModel.TryLoadAsync(
                        theme,
                        droid,
                        models,
                        assets,
                        _view.transform,
                        default
                    ),
                default
            );

        [Test]
        public async Task AdvanceAnimation_MixedRoles_HoldsThePoseThroughTheVoiceAsync()
        {
            StrategyAdvisorModelTests.RequireGraphics();
            string root = Path.Combine(
                Path.GetTempPath(),
                "advisor-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
            try
            {
                StrategyAdvisorModelTests.WriteModel(root);
                using ContentAssets assets = new ContentAssets(new ContentFileResolver(root, root));
                using ContentModelCache models = new ContentModelCache(assets);
                var theme = new StrategyAdvisorTheme
                {
                    ProtocolModelPath = "Pack/triangle",
                    AnimationImageRoot = "Pack/Portraits",
                    ProtocolIdleAnimation = "Idle",
                };
                _view.Render(CreatePresentation(true));
                Task ready = PrepareModelsAsync(theme, models, assets);
                int starts = 0;
                int completed = 0;
                _view.PlaybackStarted += _ => starts++;
                _view.PlaybackCompleted += () => completed++;
                _view.EnqueuePlaybacks(
                    new[]
                    {
                        new StrategyAdvisorAnimationViewData(
                            "Notifications__Report__Motion",
                            2,
                            false,
                            "Pack/Voice",
                            .25f,
                            1.5f,
                            true
                        ),
                        new StrategyAdvisorAnimationViewData(
                            new[] { _droidPlaybackTexture },
                            true,
                            null
                        ),
                    }
                );

                await ready;
                var portrait = GetField<RawImage>("protocolImage").texture as RenderTexture;
                Assert.IsNotNull(portrait);
                _view.AdvanceAnimation(.24f);
                Assert.AreEqual(0, starts);
                _view.AdvanceAnimation(.01f);
                _view.AdvanceAnimation(.35f);
                _view.PausePlayback();
                portrait.Release();
                _view.AdvanceAnimation(8f);
                Assert.IsTrue(
                    portrait.IsCreated(),
                    "The paused portrait must survive target loss."
                );
                _view.ResumePlayback();
                _view.AdvanceAnimation(.9f);
                _view.RefreshIdleFrames(_protocolIdleTexture, _droidIdleTexture);
                Assert.AreEqual(1, starts);
                Assert.AreSame(portrait, GetField<RawImage>("protocolImage").texture);
                Assert.AreSame(_droidIdleTexture, GetField<RawImage>("droidImage").texture);
                _view.AdvanceAnimation(.26f);
                Assert.AreSame(_droidPlaybackTexture, GetField<RawImage>("droidImage").texture);
                _view.AdvanceAnimation(.5f);
                Assert.AreEqual(2, starts);
                Assert.AreEqual(1, completed);
                await PrepareModelsAsync(null, models, assets);
                Assert.IsTrue(portrait == null);
                Assert.AreSame(_protocolIdleTexture, GetField<RawImage>("protocolImage").texture);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public async Task PrepareModelsAsync_SupersededFaction_PreservesTheNewerPortraitsAsync()
        {
            StrategyAdvisorModelTests.RequireGraphics();
            string root = Path.Combine(
                Path.GetTempPath(),
                "advisor-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
            try
            {
                StrategyAdvisorModelTests.WriteModel(root);
                using ContentAssets assets = new(new ContentFileResolver(root, root));
                using ContentModelCache models = new(assets);
                var outgoing = new StrategyAdvisorTheme
                {
                    ProtocolModelPath = "Pack/triangle",
                    AnimationImageRoot = "Pack/Portraits",
                    ProtocolIdleAnimation = "Idle",
                };
                _view.Render(CreatePresentation(true));
                Task first = PrepareModelsAsync(outgoing, models, assets);
                await PrepareModelsAsync(new StrategyAdvisorTheme(), models, assets);
                await first;

                Assert.AreSame(_protocolIdleTexture, GetField<RawImage>("protocolImage").texture);
                Assert.AreSame(_droidIdleTexture, GetField<RawImage>("droidImage").texture);
                Assert.IsEmpty(_view.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task PrepareModelsAsync_OneMissingModel_KeepsOtherRoleAndCompletesBothCuesAsync(
            bool validDroid
        )
        {
            StrategyAdvisorModelTests.RequireGraphics();
            string root = Path.Combine(
                Path.GetTempPath(),
                "advisor-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
            try
            {
                StrategyAdvisorModelTests.WriteModel(root, validDroid);
                using ContentAssets assets = new(new ContentFileResolver(root, root));
                using ContentModelCache models = new(assets);
                var theme = new StrategyAdvisorTheme
                {
                    AnimationImageRoot = "Pack/Portraits",
                    ProtocolModelPath = validDroid ? "Pack/Missing" : "Pack/triangle",
                    DroidModelPath = validDroid ? "Pack/triangle" : "Pack/Missing",
                    ProtocolIdleAnimation = "Idle",
                    DroidIdleAnimation = "Idle",
                };
                _view.Render(CreatePresentation(true));
                await PrepareModelsAsync(theme, models, assets);
                var good = GetField<RawImage>(validDroid ? "droidImage" : "protocolImage");
                var missing = GetField<RawImage>(validDroid ? "protocolImage" : "droidImage");
                Assert.IsInstanceOf<RenderTexture>(good.texture);
                Assert.AreSame(
                    validDroid ? _protocolIdleTexture : _droidIdleTexture,
                    missing.texture
                );
                List<string> starts = new();
                int completed = 0;
                _view.PlaybackStarted += cue => starts.Add(cue.AudioPath);
                _view.PlaybackCompleted += () => completed++;
                _view.EnqueuePlaybacks(
                    new[]
                    {
                        new StrategyAdvisorAnimationViewData(
                            "Notifications__Alert__Motion",
                            1,
                            true,
                            "alert",
                            0f,
                            0f
                        ),
                        new StrategyAdvisorAnimationViewData(
                            "Notifications__Report__Motion",
                            1,
                            false,
                            "report",
                            .25f,
                            1f
                        ),
                    }
                );
                _view.AdvanceAnimation(.5f);
                _view.AdvanceAnimation(.25f);
                _view.AdvanceAnimation(.75f);
                Assert.AreEqual(0, completed);
                _view.AdvanceAnimation(.25f);
                Assert.AreEqual(1, completed);
                CollectionAssert.AreEqual(new[] { "alert", "report" }, starts);
                Assert.AreEqual(1, _view.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length);
                await PrepareModelsAsync(null, models, assets);
                Assert.IsEmpty(_view.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void EnqueuePlaybacks_WhilePaused_DefersStartUntilResume()
        {
            _view.Render(CreatePresentation(true));
            int starts = 0;
            _view.PlaybackStarted += _ => starts++;
            _view.PausePlayback();
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _protocolFirstTexture },
                        false,
                        "voice"
                    ),
                }
            );
            _view.AdvanceAnimation(1f);
            Assert.AreEqual(0, starts);
            _view.ResumePlayback();
            Assert.AreEqual(1, starts);
        }

        [Test]
        public void AdvanceAnimation_CancelledOnDelayedStart_LeavesNoActivePlayback()
        {
            _view.Render(CreatePresentation(true));
            int completed = 0;
            _view.PlaybackStarted += _ => _view.CancelPlayback();
            _view.PlaybackCompleted += () => completed++;
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _protocolFirstTexture },
                        false,
                        "voice",
                        .25f
                    ),
                }
            );
            _view.AdvanceAnimation(.5f);
            Assert.AreEqual(1, completed);
            Assert.AreSame(_protocolIdleTexture, GetField<RawImage>("protocolImage").texture);
        }

        [TestCase(0f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void AdvanceAnimation_InvalidInterval_HonorsVoiceAndReleasesPlayback(float interval)
        {
            _view.Render(
                new StrategyAdvisorViewData(
                    true,
                    _protocolIdleTexture,
                    _droidIdleTexture,
                    null,
                    null,
                    interval
                )
            );
            int completed = 0;
            _view.PlaybackCompleted += () => completed++;
            _view.EnqueuePlaybacks(
                new[] { new StrategyAdvisorAnimationViewData(10, false, "voice", .25f, 1f) }
            );
            _view.AdvanceAnimation(1f);
            Assert.AreEqual(0, completed);
            _view.AdvanceAnimation(.25f);
            Assert.AreEqual(0, completed);
            _view.AdvanceAnimation(.75f);
            Assert.AreEqual(1, completed);
        }

        [Test]
        public void Render_NullData_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _view.Render(null));
        }

        [Test]
        public void Render_VisiblePresentation_AppliesIdleFramesAndInputBounds()
        {
            StrategyAdvisorViewData data = CreatePresentation(true);

            _view.Render(data);

            RawImage protocolImage = GetField<RawImage>("protocolImage");
            RawImage droidImage = GetField<RawImage>("droidImage");
            UIRaycastArea protocolInput = GetField<UIRaycastArea>("protocolInput");
            UIRaycastArea droidInput = GetField<UIRaycastArea>("droidInput");
            Assert.AreSame(_protocolIdleTexture, protocolImage.texture);
            Assert.AreSame(_droidIdleTexture, droidImage.texture);
            Assert.IsTrue(protocolImage.enabled);
            Assert.IsTrue(droidImage.enabled);
            Assert.IsFalse(protocolImage.raycastTarget);
            Assert.IsFalse(droidImage.raycastTarget);
            Assert.AreEqual(new RectInt(100, 300, 40, 60), GetSourceRect(protocolImage.transform));
            Assert.AreEqual(new RectInt(700, 310, 45, 55), GetSourceRect(droidImage.transform));
            Assert.AreEqual(new RectInt(100, 300, 40, 60), GetSourceRect(protocolInput.transform));
            Assert.AreEqual(new RectInt(700, 310, 45, 55), GetSourceRect(droidInput.transform));
            Assert.IsTrue(protocolInput.gameObject.activeSelf);
            Assert.IsTrue(droidInput.gameObject.activeSelf);
        }

        [Test]
        public void Render_HiddenPresentation_HidesFramesAndInputs()
        {
            _view.Render(CreatePresentation(true));

            _view.Render(CreatePresentation(false));

            Assert.IsFalse(GetField<RawImage>("protocolImage").enabled);
            Assert.IsFalse(GetField<RawImage>("droidImage").enabled);
            Assert.IsFalse(GetField<UIRaycastArea>("protocolInput").gameObject.activeSelf);
            Assert.IsFalse(GetField<UIRaycastArea>("droidInput").gameObject.activeSelf);
        }

        [Test]
        public void Render_DuringPlayback_ClearsQueueAndAppliesNewIdlePresentation()
        {
            _view.Render(CreatePresentation(true));
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _protocolFirstTexture, _protocolSecondTexture },
                        false,
                        null
                    ),
                }
            );
            Texture2D replacementProtocol = new Texture2D(20, 30);
            Texture2D replacementDroid = new Texture2D(20, 30);
            StrategyAdvisorViewData replacement = new StrategyAdvisorViewData(
                true,
                replacementProtocol,
                replacementDroid,
                null,
                null,
                0.5f
            );

            _view.Render(replacement);
            _view.AdvanceAnimation(10f);

            Assert.AreSame(replacementProtocol, GetField<RawImage>("protocolImage").texture);
            Assert.AreSame(replacementDroid, GetField<RawImage>("droidImage").texture);

            UnityEngine.Object.DestroyImmediate(replacementDroid);
            UnityEngine.Object.DestroyImmediate(replacementProtocol);
        }

        [Test]
        public void RefreshIdleFrames_DuringPlayback_PreservesPlaybackAndUpdatesIdleFrames()
        {
            _view.Render(CreatePresentation(true));
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _protocolFirstTexture, _protocolSecondTexture },
                        false,
                        null
                    ),
                    new StrategyAdvisorAnimationViewData(
                        new[] { _droidPlaybackTexture },
                        true,
                        null
                    ),
                }
            );
            Texture2D replacementProtocol = new Texture2D(20, 30);
            Texture2D replacementDroid = new Texture2D(20, 30);
            try
            {
                _view.RefreshIdleFrames(replacementProtocol, replacementDroid);

                Assert.AreSame(_protocolFirstTexture, GetField<RawImage>("protocolImage").texture);
                Assert.AreSame(replacementDroid, GetField<RawImage>("droidImage").texture);

                _view.AdvanceAnimation(1f);

                Assert.AreSame(replacementProtocol, GetField<RawImage>("protocolImage").texture);
                Assert.AreSame(_droidPlaybackTexture, GetField<RawImage>("droidImage").texture);

                _view.AdvanceAnimation(0.5f);

                Assert.AreSame(replacementDroid, GetField<RawImage>("droidImage").texture);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(replacementDroid);
                UnityEngine.Object.DestroyImmediate(replacementProtocol);
            }
        }

        [Test]
        public void EnqueuePlaybacks_OrderedAnimations_PlaysFramesAndRestoresIdleImages()
        {
            _view.Render(CreatePresentation(true));
            StrategyAdvisorAnimationViewData protocolAnimation =
                new StrategyAdvisorAnimationViewData(
                    new[] { _protocolFirstTexture, _protocolSecondTexture },
                    false,
                    "protocol"
                );
            StrategyAdvisorAnimationViewData droidAnimation = new StrategyAdvisorAnimationViewData(
                new[] { _droidPlaybackTexture },
                true,
                "droid"
            );
            List<StrategyAdvisorAnimationViewData> started =
                new List<StrategyAdvisorAnimationViewData>();
            _view.PlaybackStarted += animation => started.Add(animation);

            _view.EnqueuePlaybacks(new[] { protocolAnimation, droidAnimation });

            Assert.AreSame(_protocolFirstTexture, GetField<RawImage>("protocolImage").texture);
            Assert.AreSame(_droidIdleTexture, GetField<RawImage>("droidImage").texture);
            CollectionAssert.AreEqual(new[] { protocolAnimation }, started);

            _view.AdvanceAnimation(0.5f);

            Assert.AreSame(_protocolSecondTexture, GetField<RawImage>("protocolImage").texture);
            CollectionAssert.AreEqual(new[] { protocolAnimation }, started);

            _view.AdvanceAnimation(0.5f);

            Assert.AreSame(_protocolIdleTexture, GetField<RawImage>("protocolImage").texture);
            Assert.AreSame(_droidPlaybackTexture, GetField<RawImage>("droidImage").texture);
            CollectionAssert.AreEqual(new[] { protocolAnimation, droidAnimation }, started);

            _view.AdvanceAnimation(0.5f);

            Assert.AreSame(_droidIdleTexture, GetField<RawImage>("droidImage").texture);
            CollectionAssert.AreEqual(new[] { protocolAnimation, droidAnimation }, started);
        }

        [Test]
        public void AdvanceAnimation_ListenerPaused_FreezesPlayingCueUntilAudioResumes()
        {
            bool previous = AudioListener.pause;
            try
            {
                AudioListener.pause = false;
                _view.Render(CreatePresentation(true));
                int completed = 0;
                _view.PlaybackCompleted += () => completed++;
                _view.EnqueuePlaybacks(
                    new[]
                    {
                        new StrategyAdvisorAnimationViewData(
                            new[] { _protocolFirstTexture, _protocolSecondTexture },
                            false,
                            "voice"
                        ),
                    }
                );
                _view.AdvanceAnimation(0.25f);
                AudioListener.pause = true;

                _view.AdvanceAnimation(8f);

                Assert.AreEqual(0, completed);
                Assert.AreSame(_protocolFirstTexture, GetField<RawImage>("protocolImage").texture);
                AudioListener.pause = false;
                _view.AdvanceAnimation(0.25f);
                Assert.AreSame(_protocolSecondTexture, GetField<RawImage>("protocolImage").texture);
                _view.AdvanceAnimation(0.5f);
                Assert.AreEqual(1, completed);
            }
            finally
            {
                AudioListener.pause = previous;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EnqueuePlaybacks_ListenerPaused_WaitsForAllPausesToEnd(bool manualPause)
        {
            bool previous = AudioListener.pause;
            try
            {
                _view.Render(CreatePresentation(true));
                int started = 0;
                _view.PlaybackStarted += _ => started++;
                AudioListener.pause = true;
                _view.EnqueuePlaybacks(
                    new[]
                    {
                        new StrategyAdvisorAnimationViewData(
                            new[] { _protocolFirstTexture },
                            false,
                            "voice"
                        ),
                    }
                );
                _view.AdvanceAnimation(1f);
                Assert.AreEqual(0, started);

                if (manualPause)
                    _view.PausePlayback();
                AudioListener.pause = false;
                _view.AdvanceAnimation(1f);
                if (manualPause)
                {
                    Assert.AreEqual(0, started);
                    _view.ResumePlayback();
                }
                Assert.AreEqual(1, started);
                Assert.AreSame(_protocolFirstTexture, GetField<RawImage>("protocolImage").texture);
            }
            finally
            {
                AudioListener.pause = previous;
            }
        }

        [Test]
        public void EnqueuePlaybacks_DelayedAnimation_WaitsBeforeStarting()
        {
            _view.Render(CreatePresentation(true));
            StrategyAdvisorAnimationViewData animation = new StrategyAdvisorAnimationViewData(
                new[] { _protocolFirstTexture },
                false,
                "briefing",
                2f
            );
            int startedCount = 0;
            _view.PlaybackStarted += _ => startedCount++;

            _view.EnqueuePlaybacks(new[] { animation });
            _view.AdvanceAnimation(1.9f);

            Assert.AreEqual(0, startedCount);
            Assert.AreSame(_protocolIdleTexture, GetField<RawImage>("protocolImage").texture);

            _view.AdvanceAnimation(0.1f);

            Assert.AreEqual(1, startedCount);
            Assert.AreSame(_protocolFirstTexture, GetField<RawImage>("protocolImage").texture);
        }

        [Test]
        public void AdvanceAnimation_FrameCrossesVoiceDelay_CountsDurationFromPlaybackStart()
        {
            _view.Render(CreatePresentation(true));
            bool started = false;
            bool completed = false;
            _view.PlaybackStarted += _ => started = true;
            _view.PlaybackCompleted += () => completed = true;
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _protocolFirstTexture, _protocolSecondTexture },
                        false,
                        "briefing",
                        delayBeforeSeconds: 0.25f,
                        minimumPlaybackSeconds: 2f
                    ),
                }
            );

            _view.AdvanceAnimation(1f);

            Assert.IsTrue(started);
            Assert.AreSame(_protocolFirstTexture, GetField<RawImage>("protocolImage").texture);
            _view.AdvanceAnimation(1.75f);
            Assert.IsFalse(completed);
            _view.AdvanceAnimation(0.25f);
            Assert.IsTrue(completed);
        }

        [Test]
        public void AdvanceAnimation_FrameCrossesSilentDelay_PreservesElapsedTime()
        {
            _view.Render(CreatePresentation(true));
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _protocolFirstTexture, _protocolSecondTexture },
                        false,
                        null,
                        delayBeforeSeconds: 0.25f
                    ),
                }
            );

            _view.AdvanceAnimation(1f);

            Assert.AreSame(_protocolSecondTexture, GetField<RawImage>("protocolImage").texture);
        }

        [Test]
        public void EnqueuePlaybacks_AudioOutlastsFrames_HoldsFinalFrameUntilAudioDuration()
        {
            _view.Render(CreatePresentation(true));
            bool completed = false;
            _view.PlaybackCompleted += () => completed = true;
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _protocolFirstTexture },
                        false,
                        "briefing",
                        0f,
                        2f
                    ),
                }
            );

            _view.AdvanceAnimation(0.5f);

            Assert.IsFalse(completed);
            Assert.AreSame(_protocolFirstTexture, GetField<RawImage>("protocolImage").texture);

            _view.AdvanceAnimation(1.5f);

            Assert.IsTrue(completed);
            Assert.AreSame(_protocolIdleTexture, GetField<RawImage>("protocolImage").texture);
        }

        [Test]
        public void EnqueuePlaybacks_NullAndEmptyAnimations_DoesNotStartPlayback()
        {
            _view.Render(CreatePresentation(true));
            int startedCount = 0;
            _view.PlaybackStarted += _ => startedCount++;

            _view.EnqueuePlaybacks(null);
            _view.EnqueuePlaybacks(
                new[]
                {
                    (StrategyAdvisorAnimationViewData)null,
                    new StrategyAdvisorAnimationViewData(null, false, null),
                }
            );
            _view.AdvanceAnimation(10f);

            Assert.AreEqual(0, startedCount);
            Assert.AreSame(_protocolIdleTexture, GetField<RawImage>("protocolImage").texture);
            Assert.AreSame(_droidIdleTexture, GetField<RawImage>("droidImage").texture);
        }

        [Test]
        public void PausePlayback_ActiveAnimation_FreezesAndResumesAtCurrentFrame()
        {
            _view.Render(CreatePresentation(true));
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _protocolFirstTexture, _protocolSecondTexture },
                        false,
                        "briefing"
                    ),
                }
            );

            _view.PausePlayback();
            _view.AdvanceAnimation(1f);

            Assert.AreSame(_protocolFirstTexture, GetField<RawImage>("protocolImage").texture);

            _view.ResumePlayback();
            _view.AdvanceAnimation(0.5f);

            Assert.AreSame(_protocolSecondTexture, GetField<RawImage>("protocolImage").texture);
        }

        [Test]
        public void CancelPlayback_PausedAnimation_AllowsSubsequentPlaybackToComplete()
        {
            _view.Render(CreatePresentation(true));
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _protocolFirstTexture, _protocolSecondTexture },
                        false,
                        "briefing"
                    ),
                }
            );
            _view.PausePlayback();

            _view.CancelPlayback();
            _view.EnqueuePlaybacks(
                new[]
                {
                    new StrategyAdvisorAnimationViewData(
                        new[] { _droidPlaybackTexture },
                        true,
                        "notification"
                    ),
                }
            );
            _view.AdvanceAnimation(0.5f);

            Assert.AreSame(_droidIdleTexture, GetField<RawImage>("droidImage").texture);
        }

        [Test]
        public void DroidInput_LeftClick_RaisesDroidClicked()
        {
            _view.Render(CreatePresentation(true));
            int clickCount = 0;
            _view.DroidClicked += () => clickCount++;

            GetField<UIRaycastArea>("droidInput")
                .OnPointerClick(CreatePointerEvent(PointerEventData.InputButton.Left));

            Assert.AreEqual(1, clickCount);
        }

        [Test]
        public void AdvisorInputs_RightPress_RaiseSourceCoordinates()
        {
            _view.Render(CreatePresentation(true));
            PointerEventData eventData = CreatePointerEvent(PointerEventData.InputButton.Right);
            UILayout.TryGetSourcePosition(
                _view.transform as RectTransform,
                eventData,
                out Vector2Int expectedPosition
            );
            Vector2Int protocolPosition = new Vector2Int(-1, -1);
            Vector2Int droidPosition = new Vector2Int(-1, -1);
            _view.ProtocolContextRequested += (x, y) => protocolPosition = new Vector2Int(x, y);
            _view.DroidContextRequested += (x, y) => droidPosition = new Vector2Int(x, y);

            GetField<UIRaycastArea>("protocolInput").OnPointerDown(eventData);
            GetField<UIRaycastArea>("droidInput").OnPointerDown(eventData);

            Assert.AreEqual(expectedPosition, protocolPosition);
            Assert.AreEqual(expectedPosition, droidPosition);
        }

        [Test]
        public void OnDestroy_InitializedView_UnbindsInputsAndRaisesDestroyedEvent()
        {
            _view.Render(CreatePresentation(true));
            StrategyAdvisorView destroyedView = null;
            int droidClickCount = 0;
            int contextCount = 0;
            _view.Destroyed += view => destroyedView = view;
            _view.DroidClicked += () => droidClickCount++;
            _view.ProtocolContextRequested += (_, _) => contextCount++;
            _view.DroidContextRequested += (_, _) => contextCount++;
            PointerEventData leftClick = CreatePointerEvent(PointerEventData.InputButton.Left);
            PointerEventData rightPress = CreatePointerEvent(PointerEventData.InputButton.Right);

            UIComponentTestHelper.InvokeLifecycle(_view, "OnDestroy");
            GetField<UIRaycastArea>("droidInput").OnPointerClick(leftClick);
            GetField<UIRaycastArea>("protocolInput").OnPointerDown(rightPress);
            GetField<UIRaycastArea>("droidInput").OnPointerDown(rightPress);

            Assert.AreSame(_view, destroyedView);
            Assert.AreEqual(0, droidClickCount);
            Assert.AreEqual(0, contextCount);
        }

        /// <summary>
        /// Creates presentation.
        /// </summary>
        /// <param name="visible">Whether visible.</param>
        /// <returns>The created presentation.</returns>
        private StrategyAdvisorViewData CreatePresentation(bool visible)
        {
            return new StrategyAdvisorViewData(
                visible,
                _protocolIdleTexture,
                _droidIdleTexture,
                new RectInt(100, 300, 40, 60),
                new RectInt(700, 310, 45, 55),
                0.5f
            );
        }

        /// <summary>
        /// Creates pointer event.
        /// </summary>
        /// <param name="button">The button.</param>
        /// <returns>The created pointer event.</returns>
        private PointerEventData CreatePointerEvent(PointerEventData.InputButton button)
        {
            return new PointerEventData(null)
            {
                button = button,
                position = RectTransformUtility.WorldToScreenPoint(null, _view.transform.position),
            };
        }

        /// <summary>
        /// Gets field.
        /// </summary>
        /// <param name="fieldName">The field name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested field.</returns>
        private T GetField<T>(string fieldName)
        {
            return (T)
                typeof(StrategyAdvisorView)
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(_view);
        }

        /// <summary>
        /// Gets source rect.
        /// </summary>
        /// <param name="transform">The transform.</param>
        /// <returns>The requested source rect.</returns>
        private static RectInt GetSourceRect(Transform transform)
        {
            return UILayout.GetSourceRect(transform as RectTransform);
        }
    }
}
