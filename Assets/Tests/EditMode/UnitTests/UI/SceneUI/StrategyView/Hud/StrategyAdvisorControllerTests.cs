using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Messages;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Results;
using Rebellion.Game.UIState;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Hud
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class StrategyAdvisorControllerTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";
        private readonly List<GameSession> actionSessions = new List<GameSession>();

        /// <summary>
        /// Releases domain services owned by action-execution fixtures.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            foreach (GameSession session in actionSessions)
                session.Dispose();
            actionSessions.Clear();
        }

        [Test]
        public void ProcessPending_RepeatedTimedArrival_ExtendsPendingLifetimeWithoutDuplicatingPlayback()
        {
            int tick = 1;
            var fixture = CreateTimedNotificationFixture(() => tick);
            int started = 0;
            fixture.view.PlaybackStarted += _ => started++;
            try
            {
                fixture.controller.ProcessPending(true);
                fixture.controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.Maintenance),
                    true
                );
                fixture.controller.ProcessPending(true);
                fixture.controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.ChatReceived),
                    true
                );
                tick = 40;
                fixture.controller.ProcessPending(true);
                fixture.controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.ChatReceived),
                    true
                );
                tick = 80;
                fixture.controller.ProcessPending(true);
                fixture.view.AdvanceAnimation(fixture.theme.FrameIntervalSeconds);

                fixture.controller.ProcessPending(true);

                Assert.AreEqual(2, started);
                fixture.view.AdvanceAnimation(fixture.theme.FrameIntervalSeconds);
                fixture.controller.ProcessPending(true);
                Assert.AreEqual(2, started);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(fixture.root);
                UnityEngine.Object.DestroyImmediate(fixture.frame);
            }
        }

        [Test]
        public void Notify_TimedArrivalWhileTypeIsActive_CreatesSeparatePendingPresentation()
        {
            int tick = 1;
            var fixture = CreateTimedNotificationFixture(() => tick);
            int started = 0;
            fixture.view.PlaybackStarted += _ => started++;
            try
            {
                fixture.controller.ProcessPending(true);
                fixture.controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.ChatReceived),
                    true
                );
                fixture.controller.ProcessPending(true);
                tick = 62;
                fixture.controller.ProcessPending(true);

                fixture.controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.ChatReceived),
                    true
                );

                Assert.IsTrue(
                    new AdvisorNotificationTiming(fixture.state).HasPending(
                        AdvisorNotificationType.ChatReceived
                    )
                );
                fixture.view.AdvanceAnimation(fixture.theme.FrameIntervalSeconds);
                fixture.controller.ProcessPending(true);
                Assert.AreEqual(2, started);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(fixture.root);
                UnityEngine.Object.DestroyImmediate(fixture.frame);
            }
        }

        [Test]
        public void ProcessPending_RestoredTimedSlot_ResumesPendingPresentation()
        {
            PlayerUIState state = new PlayerUIState();
            AdvisorNotificationTiming savedTiming = new AdvisorNotificationTiming(state);
            savedTiming.SampleClock(10);
            savedTiming.RecordArrival(AdvisorNotificationType.ChatReceived, 50);
            var fixture = CreateTimedNotificationFixture(() => 20, state);
            int started = 0;
            fixture.view.PlaybackStarted += _ => started++;
            try
            {
                fixture.controller.ProcessPending(true);

                Assert.AreEqual(1, started);
                Assert.IsFalse(
                    new AdvisorNotificationTiming(state).HasPending(
                        AdvisorNotificationType.ChatReceived
                    )
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(fixture.root);
                UnityEngine.Object.DestroyImmediate(fixture.frame);
            }
        }

        [TestCase(StrategyMenuAction.AdvisorBuildShips, ManufacturingType.Ship)]
        [TestCase(StrategyMenuAction.AdvisorBuildTroops, ManufacturingType.Troop)]
        [TestCase(StrategyMenuAction.AdvisorBuildFacilities, ManufacturingType.Building)]
        public void ExecuteShortcut_PlayerFaction_RoutesRequestedCategory(
            StrategyMenuAction action,
            ManufacturingType expected
        )
        {
            StrategyAdvisorController controller = new StrategyAdvisorController(
                () => new Faction(),
                _ => null,
                _ => { },
                TestPlayerRequests.RejectAll()
            );
            TestActions actions = new TestActions();
            controller.Initialize(actions);

            controller.ExecuteShortcut(action);

            Assert.AreEqual(expected, actions.ConstructionType);
            Assert.AreEqual(Vector2Int.zero, actions.ConstructionSource);
        }

        [Test]
        public void ExecuteShortcut_WithoutPlayerFaction_DoesNotRouteRequest()
        {
            StrategyAdvisorController controller = new StrategyAdvisorController(
                () => null,
                _ => null,
                _ => { },
                TestPlayerRequests.RejectAll()
            );
            TestActions actions = new TestActions();
            controller.Initialize(actions);

            controller.ExecuteShortcut(StrategyMenuAction.AdvisorBuildShips);

            Assert.IsNull(actions.ConstructionType);
        }

        [Test]
        public void BuildCommandMenu_PlayerFaction_ReturnsAuthoredOrderAndDefaultChecks()
        {
            Faction faction = new Faction();

            IReadOnlyList<StrategyMenuCommand> commands =
                StrategyAdvisorController.BuildCommandMenu(faction);

            CollectionAssert.AreEqual(
                new[]
                {
                    "Build Ships",
                    "Build Troops",
                    "Build Facilities",
                    "Galaxy Overview",
                    "Objectives",
                    "Manage Garrisons",
                    "Manage Production",
                    "Manage Naming",
                    "Translate Counterpart",
                    "Agent Advice",
                },
                commands.Select(command => command.Text)
            );
            Assert.AreEqual(
                StrategyContextMenuIconKeys.CheckMark,
                commands.Single(command => command.Text == "Translate Counterpart").IconKey
            );
            Assert.AreEqual(
                StrategyContextMenuIconKeys.CheckMark,
                commands.Single(command => command.Text == "Agent Advice").IconKey
            );
            Assert.AreEqual(
                StrategyContextMenuIconKeys.None,
                commands.Single(command => command.Text == "Manage Garrisons").IconKey
            );
        }

        [Test]
        public void BuildCommandMenu_WithoutPlayerFaction_DisablesAllCommands()
        {
            IReadOnlyList<StrategyMenuCommand> commandMenu =
                StrategyAdvisorController.BuildCommandMenu(null);

            Assert.IsTrue(commandMenu.All(command => !command.Enabled));
        }

        [Test]
        public void BuildNotificationMenu_SavedCategorySetting_ReturnsAuthoredOrderAndChecks()
        {
            Faction faction = new Faction();
            faction.ToggleAdvisorMessageNotification(MessageType.Fleet);

            IReadOnlyList<StrategyMenuCommand> commands =
                StrategyAdvisorController.BuildNotificationMenu(faction);
            IReadOnlyList<StrategyMenuCommand> alerts = commands
                .Single(command => command.Text == "Message Alerts")
                .SubmenuCommands;

            CollectionAssert.AreEqual(
                new[] { "Messages", "Mark All Read", "Message Alerts" },
                commands.Select(command => command.Text)
            );
            CollectionAssert.AreEqual(
                new[]
                {
                    "Loyalty",
                    "Fleets",
                    "Mission",
                    "Resources",
                    "Manufacturing",
                    "Defense",
                    "Conflict",
                    "Advice",
                    "Story",
                },
                alerts.Select(command => command.Text)
            );
            Assert.AreEqual(
                StrategyContextMenuIconKeys.None,
                alerts.Single(command => command.Text == "Fleets").IconKey
            );
            Assert.AreEqual(
                StrategyContextMenuIconKeys.CheckMark,
                alerts.Single(command => command.Text == "Mission").IconKey
            );
            Assert.IsFalse(commands.Single(command => command.Text == "Mark All Read").Enabled);
        }

        [Test]
        public void BuildNotificationMenu_UnreadMessages_EnablesMarkAllRead()
        {
            Faction faction = new Faction();
            faction.AddMessage(
                new StatusMessage(MessageType.Fleet, "Fleet arrived", "Fleet arrived")
            );

            IReadOnlyList<StrategyMenuCommand> commands =
                StrategyAdvisorController.BuildNotificationMenu(faction);

            Assert.IsTrue(commands.Single(command => command.Text == "Mark All Read").Enabled);
        }

        [Test]
        public void BuildNotificationMenu_WithoutPlayerFaction_DisablesAllCommands()
        {
            IReadOnlyList<StrategyMenuCommand> notificationMenu =
                StrategyAdvisorController.BuildNotificationMenu(null);

            Assert.IsTrue(
                notificationMenu.All(command =>
                    !command.Enabled
                    && command.SubmenuCommands.All(submenuCommand => !submenuCommand.Enabled)
                )
            );
        }

        [Test]
        public void OnContextMenuCommandSelected_ManageProductionEnabled_SubmitsAndAppliesProductionToggle()
        {
            Faction faction = new Faction();
            TestActions actions = new TestActions();
            RecordingPlayerRequestDispatcher playerRequests = CreatePlayerActions(faction);
            StrategyAdvisorController controller = new StrategyAdvisorController(
                () => faction,
                _ => null,
                _ => { },
                playerRequests
            );
            controller.Initialize(actions);

            SelectCommand(controller, actions, StrategyMenuAction.AdvisorManageProduction);

            Assert.IsTrue(faction.ManageProduction);
            Assert.AreEqual(
                PlayerAdvisorOption.ManageProduction,
                ((ToggleAdvisorOptionRequest)playerRequests.Requests.Single()).Option
            );
        }

        [Test]
        public void OnContextMenuCommandSelected_ManageNamingEnabled_SubmitsAndAppliesNamingToggle()
        {
            Faction faction = new Faction();
            TestActions actions = new TestActions();
            RecordingPlayerRequestDispatcher playerRequests = CreatePlayerActions(faction);
            StrategyAdvisorController controller = new StrategyAdvisorController(
                () => faction,
                _ => null,
                _ => { },
                playerRequests
            );
            controller.Initialize(actions);

            SelectCommand(controller, actions, StrategyMenuAction.AdvisorManageNaming);

            Assert.IsTrue(faction.ManageNaming);
            Assert.AreEqual(
                PlayerAdvisorOption.ManageNaming,
                ((ToggleAdvisorOptionRequest)playerRequests.Requests.Single()).Option
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task OnContextMenuCommandSelected_OriginatingAdvisorReplaced_DoesNotPlayResponseAsync(
            bool replaceFaction
        )
        {
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            Faction faction = new() { ManageGarrisons = false };
            Texture2D frame = new(1, 1);
            StrategyAdvisorTheme theme = CreateTheme();
            theme.AudioRoot = "Audio";
            theme.PlanetaryGarrisonManagementDisabled = CreateResponse("Disabled", "disabled");
            List<string> playedAudio = new();
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            StrategyAdvisorController controller = new(
                () => faction,
                _ => frame,
                playedAudio.Add,
                dispatcher
            );
            TestActions actions = new();
            controller.Initialize(actions);
            try
            {
                StrategyAdvisorView view = root.GetComponentInChildren<StrategyAdvisorView>(true);
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                controller.BindView(view);
                controller.Render(theme);
                SelectCommand(controller, view, actions, StrategyMenuAction.AdvisorManageGarrisons);
                Assert.AreEqual(1, dispatcher.Requests.Count);
                if (replaceFaction)
                    faction = new Faction();
                else
                    UnityEngine.Object.DestroyImmediate(root);
                int responses = playedAudio.Count;

                completion.SetResult(new PlayerRequestOutcome(true));
                await Task.Yield();

                Assert.AreEqual(responses, playedAudio.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(frame);
            }
        }

        [Test]
        public void OnContextMenuCommandSelected_ManagementToggles_PlayAuthoredEnableAndDisableResponses()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            Faction faction = new Faction();
            StrategyAdvisorTheme advisorTheme = CreateTheme();
            advisorTheme.AudioRoot = "Audio";
            advisorTheme.PlanetaryGarrisonManagementEnabled = CreateResponse(
                "GarrisonEnabled",
                "garrison-enabled"
            );
            advisorTheme.PlanetaryGarrisonManagementDisabled = CreateResponse(
                "GarrisonDisabled",
                "garrison-disabled"
            );
            advisorTheme.ResourceProductionManagementEnabled = CreateResponse(
                "ProductionEnabled",
                "production-enabled"
            );
            advisorTheme.ResourceProductionManagementDisabled = CreateResponse(
                "ProductionDisabled",
                "production-disabled"
            );
            Texture2D frame = new Texture2D(1, 1);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [advisorTheme.GetFramePath("GarrisonEnabled", 0, false)] = frame,
                [advisorTheme.GetFramePath("GarrisonDisabled", 0, false)] = frame,
                [advisorTheme.GetFramePath("ProductionEnabled", 0, false)] = frame,
                [advisorTheme.GetFramePath("ProductionDisabled", 0, false)] = frame,
            };
            List<string> playedAudio = new List<string>();
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = new StrategyAdvisorController(
                    () => faction,
                    path => textures.TryGetValue(path, out Texture2D texture) ? texture : null,
                    playedAudio.Add,
                    CreatePlayerActions(faction)
                );
                TestActions actions = new TestActions();
                controller.Initialize(actions);
                controller.BindView(view);
                controller.Render(advisorTheme);

                SelectCommand(controller, view, actions, StrategyMenuAction.AdvisorManageGarrisons);
                SelectCommand(controller, view, actions, StrategyMenuAction.AdvisorManageGarrisons);
                SelectCommand(
                    controller,
                    view,
                    actions,
                    StrategyMenuAction.AdvisorManageProduction
                );
                SelectCommand(
                    controller,
                    view,
                    actions,
                    StrategyMenuAction.AdvisorManageProduction
                );

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "Audio/garrison-enabled",
                        "Audio/garrison-disabled",
                        "Audio/production-enabled",
                        "Audio/production-disabled",
                    },
                    playedAudio
                );
                Assert.IsFalse(faction.ManageGarrisons);
                Assert.IsFalse(faction.ManageProduction);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(frame);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [Test]
        public void OnContextMenuCommandSelected_RapidManagementToggles_StopPreviousResponseAudio()
        {
            DestroyAudioManagers();
            AudioManager audioManager = AudioManager.EnsureExists();
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            Faction faction = new Faction();
            StrategyAdvisorTheme advisorTheme = CreateTheme();
            advisorTheme.AudioRoot = "Audio";
            advisorTheme.PlanetaryGarrisonManagementEnabled = CreateResponse(
                "GarrisonEnabled",
                "garrison-enabled"
            );
            advisorTheme.PlanetaryGarrisonManagementDisabled = CreateResponse(
                "GarrisonDisabled",
                "garrison-disabled"
            );
            Texture2D frame = new Texture2D(1, 1);
            AudioClip enabledClip = AudioClip.Create("GarrisonEnabled", 1, 1, 44100, false);
            AudioClip disabledClip = AudioClip.Create("GarrisonDisabled", 1, 1, 44100, false);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [advisorTheme.GetFramePath("GarrisonEnabled", 0, false)] = frame,
                [advisorTheme.GetFramePath("GarrisonDisabled", 0, false)] = frame,
            };
            Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>
            {
                ["Audio/garrison-enabled"] = enabledClip,
                ["Audio/garrison-disabled"] = disabledClip,
            };
            List<AudioPlaybackHandle> playbacks = new List<AudioPlaybackHandle>();
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = new StrategyAdvisorController(
                    () => faction,
                    path => textures.TryGetValue(path, out Texture2D texture) ? texture : null,
                    _ => { },
                    CreatePlayerActions(faction),
                    playSfxInstance: path =>
                    {
                        AudioPlaybackHandle playback = audioManager.PlaySfxInstance(clips[path]);
                        playbacks.Add(playback);
                        return playback;
                    }
                );
                TestActions actions = new TestActions();
                controller.Initialize(actions);
                controller.BindView(view);
                controller.Render(advisorTheme);

                SelectCommand(controller, view, actions, StrategyMenuAction.AdvisorManageGarrisons);

                Assert.AreEqual(1, playbacks.Count);
                Assert.AreSame(enabledClip, playbacks[0].Source.clip);

                SelectCommand(controller, view, actions, StrategyMenuAction.AdvisorManageGarrisons);

                Assert.AreEqual(2, playbacks.Count);
                Assert.IsNull(playbacks[0].Source);
                Assert.AreSame(disabledClip, playbacks[1].Source.clip);
            }
            finally
            {
                audioManager.StopSfx();
                UnityEngine.Object.DestroyImmediate(enabledClip);
                UnityEngine.Object.DestroyImmediate(disabledClip);
                UnityEngine.Object.DestroyImmediate(frame);
                UnityEngine.Object.DestroyImmediate(rootObject);
                DestroyAudioManagers();
            }
        }

        [Test]
        public void OnContextMenuCommandSelected_ManagementResponse_HoldsAnimationForAudioDuration()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            Faction faction = new Faction();
            StrategyAdvisorTheme advisorTheme = CreateTheme();
            advisorTheme.AudioRoot = "Audio";
            advisorTheme.PlanetaryGarrisonManagementEnabled = CreateResponse(
                "GarrisonEnabled",
                "garrison-enabled"
            );
            Texture2D frame = new Texture2D(1, 1);
            bool playbackCompleted = false;
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = new StrategyAdvisorController(
                    () => faction,
                    _ => frame,
                    _ => { },
                    CreatePlayerActions(faction),
                    getAudioDuration: _ => 2f
                );
                TestActions actions = new TestActions();
                controller.Initialize(actions);
                controller.BindView(view);
                controller.Render(advisorTheme);
                view.PlaybackCompleted += () => playbackCompleted = true;

                SelectCommand(controller, view, actions, StrategyMenuAction.AdvisorManageGarrisons);
                view.AdvanceAnimation(advisorTheme.FrameIntervalSeconds);

                Assert.IsFalse(playbackCompleted);

                view.AdvanceAnimation(2f);

                Assert.IsTrue(playbackCompleted);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(frame);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessPending_UncachedVoice_WaitsForReleaseBeforeStartingNextRole(
            bool missingModel
        )
        {
            DestroyAudioManagers();
            AudioManager audioManager = AudioManager.EnsureExists();
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            Texture2D frame = new Texture2D(1, 1);
            AudioClip clip = AudioClip.Create("Alert", 88200, 1, 44100, false);
            try
            {
                var view = root.GetComponentInChildren<StrategyAdvisorView>(true);
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                var theme = CreateTheme();
                if (missingModel)
                    theme.DroidModelPath = "Pack/Missing";
                theme.Notifications.Add(
                    new StrategyAdvisorNotificationTheme
                    {
                        NotificationType = AdvisorNotificationType.PositivePopularSupport,
                        Droid = new StrategyAdvisorAnimationTheme
                        {
                            Animation = "Alert",
                            FrameCount = 1,
                            AudioPath = "Pack/Alert",
                        },
                        Protocol = new StrategyAdvisorAnimationTheme
                        {
                            Animation = "Report",
                            FrameCount = 1,
                        },
                    }
                );
                AudioPlaybackHandle voice = null;
                var controller = new StrategyAdvisorController(
                    () => new Faction(),
                    path => missingModel && path.Contains("/Alert/Alert/") ? null : frame,
                    _ => { },
                    TestPlayerRequests.RejectAll(),
                    playSfxInstance: _ => voice = audioManager.PlaySfxInstance(clip),
                    getAudioDuration: _ => 0f
                );
                controller.Initialize(new TestActions());
                controller.BindView(view);
                controller.Render(theme);
                var roles = new List<bool>();
                view.PlaybackStarted += data => roles.Add(data.UsesDroid);
                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.PositivePopularSupport),
                    true
                );
                controller.ProcessPending(true);
                view.AdvanceAnimation(theme.FrameIntervalSeconds);
                Assert.IsTrue(voice.IsActive);
                CollectionAssert.AreEqual(new[] { true }, roles);

                voice.Stop();
                view.AdvanceAnimation(0.01f);
                CollectionAssert.AreEqual(new[] { true, false }, roles);
            }
            finally
            {
                audioManager.StopSfx();
                UnityEngine.Object.DestroyImmediate(clip);
                UnityEngine.Object.DestroyImmediate(frame);
                UnityEngine.Object.DestroyImmediate(root);
                DestroyAudioManagers();
            }
        }

        [Test]
        public void ReplaceAnimation_CachedVoiceOutlastsTimer_DefersCompletionUntilRelease()
        {
            DestroyAudioManagers();
            AudioManager audioManager = AudioManager.EnsureExists();
            AudioClip clip = AudioClip.Create("Briefing", 44100, 1, 44100, false);
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            try
            {
                var view = root.GetComponentInChildren<StrategyAdvisorView>(true);
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                AudioPlaybackHandle voice = null;
                var controller = new StrategyAdvisorController(
                    () => new Faction(),
                    _ => Texture2D.whiteTexture,
                    _ => { },
                    TestPlayerRequests.RejectAll(),
                    playSfxInstance: _ => voice = audioManager.PlaySfxInstance(clip)
                );
                controller.Initialize(new TestActions());
                controller.BindView(view);
                controller.Render(CreateTheme());
                int completed = 0;
                controller.ReplaceAnimation(
                    new StrategyAdvisorAnimationViewData(
                        new[] { Texture2D.whiteTexture },
                        false,
                        "Pack/Briefing",
                        minimumPlaybackSeconds: clip.length,
                        holdFinalFrame: true
                    ),
                    null,
                    () => completed++
                );

                view.AdvanceAnimation(clip.length);

                Assert.IsTrue(voice.IsActive);
                Assert.AreEqual(0, completed);
                voice.Stop();
                view.AdvanceAnimation(0.01f);
                Assert.AreEqual(1, completed);
            }
            finally
            {
                audioManager.StopSfx();
                UnityEngine.Object.DestroyImmediate(clip);
                UnityEngine.Object.DestroyImmediate(root);
                DestroyAudioManagers();
            }
        }

        [Test]
        public void ReplaceAnimation_CancelledInStartCallback_DoesNotPlayAbandonedVoice()
        {
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            try
            {
                var view = root.GetComponentInChildren<StrategyAdvisorView>(true);
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                var voices = new List<string>();
                var controller = new StrategyAdvisorController(
                    () => new Faction(),
                    _ => Texture2D.whiteTexture,
                    voices.Add,
                    TestPlayerRequests.RejectAll()
                );
                controller.Initialize(new TestActions());
                controller.BindView(view);
                controller.Render(CreateTheme());
                controller.ReplaceAnimation(
                    new StrategyAdvisorAnimationViewData(
                        new[] { Texture2D.whiteTexture },
                        false,
                        "Pack/Cancelled",
                        0.5f
                    ),
                    controller.CancelAnimation,
                    null
                );
                view.AdvanceAnimation(0.5f);
                Assert.IsEmpty(voices);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void HandlePlaybackStarted_NextQueuedResponse_PreservesPreviousResponseAudio()
        {
            DestroyAudioManagers();
            AudioManager audioManager = AudioManager.EnsureExists();
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme advisorTheme = CreateTheme();
            Texture2D frame = new Texture2D(1, 1);
            AudioClip firstClip = AudioClip.Create("First", 44100, 1, 44100, false);
            AudioClip secondClip = AudioClip.Create("Second", 44100, 1, 44100, false);
            Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>
            {
                ["Audio/first"] = firstClip,
                ["Audio/second"] = secondClip,
            };
            List<AudioPlaybackHandle> playbacks = new List<AudioPlaybackHandle>();
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = new StrategyAdvisorController(
                    () => new Faction(),
                    _ => null,
                    _ => { },
                    TestPlayerRequests.RejectAll(),
                    playSfxInstance: path =>
                    {
                        AudioPlaybackHandle playback = audioManager.PlaySfxInstance(clips[path]);
                        playbacks.Add(playback);
                        return playback;
                    }
                );
                TestActions actions = new TestActions();
                controller.Initialize(actions);
                controller.BindView(view);
                controller.Render(advisorTheme);

                controller.ReplaceAnimation(
                    new StrategyAdvisorAnimationViewData(
                        new[] { frame },
                        false,
                        "Audio/first",
                        minimumPlaybackSeconds: 1f
                    ),
                    null,
                    null
                );
                view.EnqueuePlaybacks(
                    new[]
                    {
                        new StrategyAdvisorAnimationViewData(
                            new[] { frame },
                            false,
                            "Audio/second"
                        ),
                    }
                );

                Assert.AreEqual(1, playbacks.Count);
                Assert.AreSame(firstClip, playbacks[0].Source.clip);

                view.AdvanceAnimation(advisorTheme.FrameIntervalSeconds);

                Assert.AreEqual(1, playbacks.Count);
                Assert.AreSame(firstClip, playbacks[0].Source.clip);

                view.AdvanceAnimation(1f);

                Assert.AreEqual(2, playbacks.Count);
                Assert.AreSame(firstClip, playbacks[0].Source.clip);
                Assert.AreSame(secondClip, playbacks[1].Source.clip);
            }
            finally
            {
                audioManager.StopSfx();
                UnityEngine.Object.DestroyImmediate(firstClip);
                UnityEngine.Object.DestroyImmediate(secondClip);
                UnityEngine.Object.DestroyImmediate(frame);
                UnityEngine.Object.DestroyImmediate(rootObject);
                DestroyAudioManagers();
            }
        }

        [Test]
        public void Render_SameThemeAfterIdleFramesLoad_RefreshesAdvisorImages()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme theme = CreateTheme();
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
            Texture2D protocolIdleTexture = new Texture2D(20, 30);
            Texture2D droidIdleTexture = new Texture2D(20, 30);
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);

                controller.Render(theme);

                Assert.IsFalse(GetImage(rootObject, "ProtocolImage").enabled);
                Assert.IsFalse(GetImage(rootObject, "DroidImage").enabled);

                textures[theme.GetFramePath(theme.ProtocolIdleAnimation, 0, false)] =
                    protocolIdleTexture;
                textures[theme.GetFramePath(theme.DroidIdleAnimation, 0, true)] = droidIdleTexture;
                controller.Render(theme);

                Assert.AreSame(protocolIdleTexture, GetImage(rootObject, "ProtocolImage").texture);
                Assert.AreSame(droidIdleTexture, GetImage(rootObject, "DroidImage").texture);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(droidIdleTexture);
                UnityEngine.Object.DestroyImmediate(protocolIdleTexture);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ProcessPending_TimedNotificationFramesLoadLater_PreservesDispatchAnnouncementChoice(
            bool announcementsAtDispatch
        )
        {
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = root.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme theme = CreateTheme();
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.ChatReceived,
                    MaxPendingTicks = 50,
                    RepeatCooldownTicks = 60,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "DroidChat",
                        FrameCount = 1,
                    },
                    Protocol = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "ProtocolChat",
                        FrameCount = 1,
                        RequiresAnnouncementsEnabled = true,
                    },
                }
            );
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
            Texture2D frame = new Texture2D(1, 1);
            PlayerUIState state = new PlayerUIState();
            List<bool> playbackRoles = new List<bool>();
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindNotificationContext(() => state, () => 1);
                controller.BindView(view);
                controller.Render(theme);
                controller.ProcessPending(announcementsAtDispatch);
                view.PlaybackStarted += data => playbackRoles.Add(data.UsesDroid);
                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.ChatReceived),
                    true
                );
                controller.ProcessPending(announcementsAtDispatch);
                Assert.IsEmpty(playbackRoles);
                textures[theme.GetFramePath("DroidChat", 0, true)] = frame;
                textures[theme.GetFramePath("ProtocolChat", 0, false)] = frame;

                controller.ProcessPending(!announcementsAtDispatch);
                view.AdvanceAnimation(theme.FrameIntervalSeconds);

                CollectionAssert.AreEqual(
                    announcementsAtDispatch ? new[] { true, false } : new[] { true },
                    playbackRoles
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(frame);
            }
        }

        [Test]
        public void ProcessPending_FramesStillLoading_RetainsNotificationUntilPlaybackIsReady()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme theme = CreateTheme();
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.PositivePopularSupport,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "Alert",
                        FrameCount = 2,
                    },
                }
            );
            Texture2D protocolIdleTexture = new Texture2D(20, 30);
            Texture2D droidIdleTexture = new Texture2D(20, 30);
            Texture2D firstFrame = new Texture2D(20, 30);
            Texture2D secondFrame = new Texture2D(20, 30);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [theme.GetFramePath(theme.ProtocolIdleAnimation, 0, false)] = protocolIdleTexture,
                [theme.GetFramePath(theme.DroidIdleAnimation, 0, true)] = droidIdleTexture,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);
                controller.Render(theme);
                int playbackCount = 0;
                view.PlaybackStarted += _ => playbackCount++;
                controller.Notify(
                    new MessageDeliveredResult
                    {
                        Message = new StatusMessage(
                            MessageType.Fleet,
                            "Fleet arrived",
                            "Fleet arrived"
                        ),
                        NotificationType = AdvisorNotificationType.PositivePopularSupport,
                    },
                    true
                );

                controller.ProcessPending(true);

                Assert.AreEqual(0, playbackCount);
                Assert.AreSame(droidIdleTexture, GetImage(rootObject, "DroidImage").texture);

                textures[theme.GetFramePath("Alert", 0, true)] = firstFrame;
                textures[theme.GetFramePath("Alert", 1, true)] = secondFrame;
                controller.ProcessPending(true);

                Assert.AreEqual(1, playbackCount);
                Assert.AreSame(firstFrame, GetImage(rootObject, "DroidImage").texture);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(secondFrame);
                UnityEngine.Object.DestroyImmediate(firstFrame);
                UnityEngine.Object.DestroyImmediate(droidIdleTexture);
                UnityEngine.Object.DestroyImmediate(protocolIdleTexture);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [Test]
        public void ProcessPending_ActivePlayback_RetainsNextNotificationUntilNextProcessingPass()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme theme = CreateTheme();
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.PositivePopularSupport,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "First",
                        FrameCount = 1,
                    },
                }
            );
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.NegativePopularSupport,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "Second",
                        FrameCount = 1,
                    },
                }
            );
            Texture2D idle = new Texture2D(1, 1);
            Texture2D firstFrame = new Texture2D(1, 1);
            Texture2D secondFrame = new Texture2D(1, 1);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [theme.GetFramePath(theme.ProtocolIdleAnimation, 0, false)] = idle,
                [theme.GetFramePath(theme.DroidIdleAnimation, 0, true)] = idle,
                [theme.GetFramePath("First", 0, true)] = firstFrame,
                [theme.GetFramePath("Second", 0, true)] = secondFrame,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);
                controller.Render(theme);
                List<StrategyAdvisorAnimationViewData> started =
                    new List<StrategyAdvisorAnimationViewData>();
                view.PlaybackStarted += started.Add;

                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.PositivePopularSupport),
                    true
                );
                controller.ProcessPending(true);
                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.NegativePopularSupport),
                    true
                );
                controller.ProcessPending(true);

                Assert.AreEqual(1, started.Count);
                Assert.AreSame(firstFrame, started[0].Frames.Single());

                controller.ProcessPending(true);
                view.AdvanceAnimation(theme.FrameIntervalSeconds);
                controller.ProcessPending(true);

                Assert.AreEqual(2, started.Count);
                Assert.AreSame(secondFrame, started[1].Frames.Single());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(secondFrame);
                UnityEngine.Object.DestroyImmediate(firstFrame);
                UnityEngine.Object.DestroyImmediate(idle);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [Test]
        public void ProcessPending_MatchingGeneralNotificationDuringPlayback_CoalescesDelivery()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme theme = CreateTheme();
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.PositivePopularSupport,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "Support",
                        FrameCount = 1,
                    },
                }
            );
            Texture2D idle = new Texture2D(1, 1);
            Texture2D supportFrame = new Texture2D(1, 1);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [theme.GetFramePath(theme.ProtocolIdleAnimation, 0, false)] = idle,
                [theme.GetFramePath(theme.DroidIdleAnimation, 0, true)] = idle,
                [theme.GetFramePath("Support", 0, true)] = supportFrame,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);
                controller.Render(theme);
                int playbackCount = 0;
                view.PlaybackStarted += _ => playbackCount++;

                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.PositivePopularSupport),
                    true
                );
                controller.ProcessPending(true);
                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.PositivePopularSupport),
                    true
                );

                controller.ProcessPending(true);
                Assert.AreEqual(1, playbackCount);

                view.AdvanceAnimation(theme.FrameIntervalSeconds);
                Assert.AreEqual(1, playbackCount);

                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.PositivePopularSupport),
                    true
                );
                controller.ProcessPending(true);

                Assert.AreEqual(2, playbackCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(supportFrame);
                UnityEngine.Object.DestroyImmediate(idle);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [Test]
        public void ProcessPending_QueuedNotificationDuringPlaybackCompletion_RemainsCoalesced()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme theme = CreateTheme();
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.PositivePopularSupport,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "First",
                        FrameCount = 1,
                    },
                }
            );
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.NegativePopularSupport,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "Second",
                        FrameCount = 1,
                    },
                }
            );
            Texture2D idle = new Texture2D(1, 1);
            Texture2D firstFrame = new Texture2D(1, 1);
            Texture2D secondFrame = new Texture2D(1, 1);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [theme.GetFramePath(theme.ProtocolIdleAnimation, 0, false)] = idle,
                [theme.GetFramePath(theme.DroidIdleAnimation, 0, true)] = idle,
                [theme.GetFramePath("First", 0, true)] = firstFrame,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);
                controller.Render(theme);
                int playbackCount = 0;
                view.PlaybackStarted += _ => playbackCount++;

                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.PositivePopularSupport),
                    true
                );
                controller.ProcessPending(true);
                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.NegativePopularSupport),
                    true
                );
                controller.ProcessPending(true);

                view.AdvanceAnimation(theme.FrameIntervalSeconds);
                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.NegativePopularSupport),
                    true
                );
                textures[theme.GetFramePath("Second", 0, true)] = secondFrame;
                controller.ProcessPending(true);

                Assert.AreEqual(2, playbackCount);

                view.AdvanceAnimation(theme.FrameIntervalSeconds);
                controller.ProcessPending(true);

                Assert.AreEqual(2, playbackCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(secondFrame);
                UnityEngine.Object.DestroyImmediate(firstFrame);
                UnityEngine.Object.DestroyImmediate(idle);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [Test]
        public void ProcessPending_CustomNotification_UsesAuthoredAnimationAndAudioPaths()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme theme = CreateTheme();
            Texture2D protocolIdleTexture = new Texture2D(20, 30);
            Texture2D droidIdleTexture = new Texture2D(20, 30);
            Texture2D customFrame = new Texture2D(20, 30);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [theme.GetFramePath(theme.ProtocolIdleAnimation, 0, false)] = protocolIdleTexture,
                [theme.GetFramePath(theme.DroidIdleAnimation, 0, true)] = droidIdleTexture,
                ["Pack/Custom/Advisor/frame-000"] = customFrame,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);
                controller.Render(theme);
                StrategyAdvisorAnimationViewData playback = null;
                view.PlaybackStarted += data => playback = data;

                controller.Notify(
                    new MessageDeliveredResult
                    {
                        Message = new StatusMessage(MessageType.Advice, "Custom", "Custom"),
                        AdvisorNotification = new AdvisorNotification
                        {
                            Droid = new AdvisorAnimation
                            {
                                AnimationPath = "Pack/Custom/Advisor",
                                FrameCount = 1,
                                AudioPath = "Pack/Custom/Audio/advisor",
                            },
                        },
                    },
                    true
                );
                controller.ProcessPending(true);

                Assert.IsNotNull(playback);
                Assert.AreSame(customFrame, playback.Frames.Single());
                Assert.AreEqual("Pack/Custom/Audio/advisor", playback.AudioPath);
                Assert.AreEqual(0f, playback.DelayBeforeSeconds);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(customFrame);
                UnityEngine.Object.DestroyImmediate(droidIdleTexture);
                UnityEngine.Object.DestroyImmediate(protocolIdleTexture);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [TestCase("Pack/Portraits/Report/Motion", false, "Notifications__Report__Motion")]
        [TestCase("Pack/Portraits/Report/Motion", true, null)]
        [TestCase("Pack/Other/Report/Motion", false, null)]
        [TestCase("Unscoped/Report/Motion", false, null)]
        [TestCase(null, true, null)]
        [TestCase(null, false, null)]
        public async Task ProcessPending_ModelBackedRole_ResolvesArtworkAndAdvancesQueueAsync(
            string directory,
            bool hasFrames,
            string expectedClip
        )
        {
            StrategyAdvisorModelTests.RequireGraphics();
            string root = Path.Combine(
                Path.GetTempPath(),
                "advisor-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
            GameObject screen = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            try
            {
                StrategyAdvisorModelTests.WriteModel(root);
                string name = directory == null ? "Custom" : "Motion";
                if (hasFrames)
                {
                    string report = Path.Combine(root, "Portraits", "Report");
                    Directory.CreateDirectory(Path.Combine(report, name));
                    File.Copy(
                        Path.Combine(report, "Idle", "frame-000.png"),
                        Path.Combine(report, name, "frame-000.png")
                    );
                }
                using ContentAssets assets = new(new ContentFileResolver(root, root));
                using ContentModelCache cache = new(assets);
                var theme = CreateTheme();
                theme.AnimationImageRoot = "Pack/Portraits";
                theme.ProtocolModelPath = "Pack/triangle";
                var view = screen.GetComponentInChildren<StrategyAdvisorView>(true);
                List<string> audio = new();
                var controller = new StrategyAdvisorController(
                    () => new Faction(),
                    assets.GetTexture,
                    audio.Add,
                    TestPlayerRequests.RejectAll()
                );
                controller.Initialize(new TestActions());
                controller.BindView(view);
                await controller.PrepareAsync(theme, cache, assets, default);
                List<StrategyAdvisorAnimationViewData> starts = new();
                view.PlaybackStarted += starts.Add;
                var first = CreateAdvisorDelivery(AdvisorNotificationType.None);
                first.AdvisorNotification = new AdvisorNotification
                {
                    Protocol = new AdvisorAnimation
                    {
                        Animation = directory == null ? name : null,
                        AnimationPath = directory,
                        FrameCount = 1,
                        AudioPath = "Pack/First",
                    },
                };
                var second = CreateAdvisorDelivery(AdvisorNotificationType.None);
                second.AdvisorNotification = new AdvisorNotification
                {
                    Protocol = new AdvisorAnimation
                    {
                        Animation = "Motion",
                        FrameCount = 1,
                        AudioPath = "Pack/Next",
                    },
                };
                controller.Notify(first, true);
                controller.Notify(second, true);
                controller.ProcessPending(true);
                Assert.AreEqual(1, starts.Count);
                Assert.AreEqual(expectedClip, starts[0].ModelClip);
                Assert.AreEqual(hasFrames ? 1 : 0, starts[0].Frames.Count);
                Assert.AreEqual(1, starts[0].FrameCount);
                view.AdvanceAnimation(theme.FrameIntervalSeconds);
                controller.ProcessPending(true);
                Assert.AreEqual(2, starts.Count);
                Assert.AreEqual("Notifications__Report__Motion", starts[1].ModelClip);
                CollectionAssert.AreEqual(new[] { "Pack/First", "Pack/Next" }, audio);
                await controller.PrepareAsync(null, cache, assets, default);
                controller.UnbindView(view);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(screen);
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void PlayInvalidOrderRejected_AuthoredResponse_ReplacesPlayback()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme advisorTheme = CreateTheme();
            advisorTheme.AudioRoot = "Audio";
            advisorTheme.InvalidOrderRejected = new StrategyAdvisorAnimationTheme
            {
                Animation = "Rejected",
                FrameCount = 1,
                AudioOptions = new List<string> { "First", "Second" },
            };
            Texture2D idle = new Texture2D(1, 1);
            Texture2D rejectedFrame = new Texture2D(1, 1);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [advisorTheme.GetFramePath(advisorTheme.ProtocolIdleAnimation, 0, false)] = idle,
                [advisorTheme.GetFramePath(advisorTheme.DroidIdleAnimation, 0, true)] = idle,
                [advisorTheme.GetFramePath("Rejected", 0, false)] = rejectedFrame,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures, _ => 1);
                controller.BindView(view);
                controller.Render(advisorTheme);
                StrategyAdvisorAnimationViewData playback = null;
                view.PlaybackStarted += data => playback = data;

                controller.PlayInvalidOrderRejected();

                Assert.IsNotNull(playback);
                Assert.AreSame(rejectedFrame, playback.Frames.Single());
                Assert.AreEqual("Audio/Second", playback.AudioPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rejectedFrame);
                UnityEngine.Object.DestroyImmediate(idle);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [Test]
        public void ProcessPending_ReplacementInterruptsNotification_ReplaysNotificationAfterReplacement()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme theme = CreateTheme();
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.PositivePopularSupport,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "Notification",
                        FrameCount = 1,
                    },
                }
            );
            Texture2D idle = new Texture2D(1, 1);
            Texture2D notificationFrame = new Texture2D(1, 1);
            Texture2D replacementFrame = new Texture2D(1, 1);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [theme.GetFramePath(theme.ProtocolIdleAnimation, 0, false)] = idle,
                [theme.GetFramePath(theme.DroidIdleAnimation, 0, true)] = idle,
                [theme.GetFramePath("Notification", 0, true)] = notificationFrame,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);
                controller.Render(theme);
                List<Texture2D> startedFrames = new List<Texture2D>();
                view.PlaybackStarted += playback => startedFrames.Add(playback.Frames.Single());

                controller.Notify(
                    CreateAdvisorDelivery(AdvisorNotificationType.PositivePopularSupport),
                    true
                );
                controller.ProcessPending(true);
                controller.ReplaceAnimation(
                    new StrategyAdvisorAnimationViewData(new[] { replacementFrame }, false, null),
                    null,
                    null
                );
                view.AdvanceAnimation(theme.FrameIntervalSeconds);
                controller.ProcessPending(true);

                CollectionAssert.AreEqual(
                    new[] { notificationFrame, replacementFrame, notificationFrame },
                    startedFrames
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(replacementFrame);
                UnityEngine.Object.DestroyImmediate(notificationFrame);
                UnityEngine.Object.DestroyImmediate(idle);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [Test]
        public void ReplaceAnimation_ValidPlayback_InvokesPlaybackCallbacks()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme advisorTheme = CreateTheme();
            Texture2D idle = new Texture2D(1, 1);
            Texture2D frame = new Texture2D(1, 1);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [advisorTheme.GetFramePath(advisorTheme.ProtocolIdleAnimation, 0, false)] = idle,
                [advisorTheme.GetFramePath(advisorTheme.DroidIdleAnimation, 0, true)] = idle,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);
                controller.Render(advisorTheme);
                bool started = false;
                bool completed = false;

                controller.ReplaceAnimation(
                    new StrategyAdvisorAnimationViewData(new[] { frame }, false, null),
                    () => started = true,
                    () => completed = true
                );

                Assert.AreSame(frame, GetImage(rootObject, "ProtocolImage").texture);
                Assert.IsTrue(started);
                view.AdvanceAnimation(0.5f);

                Assert.IsTrue(completed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(frame);
                UnityEngine.Object.DestroyImmediate(idle);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [Test]
        public void ReplaceAnimation_EmptyPlayback_CancelsActivePlaybackAndCompletesReplacement()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme advisorTheme = CreateTheme();
            Texture2D idle = new Texture2D(1, 1);
            Texture2D frame = new Texture2D(1, 1);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [advisorTheme.GetFramePath(advisorTheme.ProtocolIdleAnimation, 0, false)] = idle,
                [advisorTheme.GetFramePath(advisorTheme.DroidIdleAnimation, 0, true)] = idle,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);
                controller.Render(advisorTheme);
                bool activeCompleted = false;
                bool replacementCompleted = false;
                controller.ReplaceAnimation(
                    new StrategyAdvisorAnimationViewData(new[] { frame }, false, null),
                    null,
                    () => activeCompleted = true
                );

                controller.ReplaceAnimation(null, null, () => replacementCompleted = true);

                Assert.AreSame(idle, GetImage(rootObject, "ProtocolImage").texture);
                Assert.IsFalse(activeCompleted);
                Assert.IsTrue(replacementCompleted);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(frame);
                UnityEngine.Object.DestroyImmediate(idle);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        [Test]
        public void CancelAnimation_ActivePlayback_DoesNotInvokeCompletion()
        {
            GameObject rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = rootObject.GetComponentInChildren<StrategyAdvisorView>(true);
            StrategyAdvisorTheme advisorTheme = CreateTheme();
            Texture2D idle = new Texture2D(1, 1);
            Texture2D frame = new Texture2D(1, 1);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>
            {
                [advisorTheme.GetFramePath(advisorTheme.ProtocolIdleAnimation, 0, false)] = idle,
                [advisorTheme.GetFramePath(advisorTheme.DroidIdleAnimation, 0, true)] = idle,
            };
            try
            {
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                StrategyAdvisorController controller = CreateController(textures);
                controller.BindView(view);
                controller.Render(advisorTheme);
                bool completed = false;
                controller.ReplaceAnimation(
                    new StrategyAdvisorAnimationViewData(new[] { frame }, false, null),
                    null,
                    () => completed = true
                );

                controller.CancelAnimation();

                Assert.IsFalse(completed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(frame);
                UnityEngine.Object.DestroyImmediate(idle);
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <param name="textures">The textures.</param>
        /// <param name="selectRandomIndex">The select random index.</param>
        /// <returns>The created controller.</returns>
        private static StrategyAdvisorController CreateController(
            IReadOnlyDictionary<string, Texture2D> textures,
            Func<int, int> selectRandomIndex = null
        )
        {
            StrategyAdvisorController controller = new StrategyAdvisorController(
                () => new Faction(),
                path => textures.TryGetValue(path, out Texture2D texture) ? texture : null,
                _ => { },
                TestPlayerRequests.RejectAll(),
                selectRandomIndex
            );
            TestActions actions = new TestActions();
            controller.Initialize(actions);
            return controller;
        }

        /// <summary>
        /// Creates a delivered message carrying one advisor notification type.
        /// </summary>
        /// <param name="notificationType">The advisor notification type.</param>
        /// <returns>The delivered message.</returns>
        private static MessageDeliveredResult CreateAdvisorDelivery(
            AdvisorNotificationType notificationType
        )
        {
            return new MessageDeliveredResult
            {
                Message = new StatusMessage(MessageType.Advice, "Advisor", "Advisor"),
                NotificationType = notificationType,
            };
        }

        /// <summary>
        /// Executes destroy audio managers.
        /// </summary>
        private static void DestroyAudioManagers()
        {
            foreach (
                AudioManager manager in UnityEngine.Object.FindObjectsByType<AudioManager>(
                    FindObjectsInactive.Include
                )
            )
            {
                UnityEngine.Object.DestroyImmediate(manager.gameObject);
            }
        }

        /// <summary>
        /// Creates a native advisor fixture with explicit timed notification state.
        /// </summary>
        /// <param name="getTick">Returns the simulation counter observed by the scheduler.</param>
        /// <param name="state">The player state to restore, or null for a fresh state.</param>
        /// <returns>The authored view, presentation resources, controller, and local player state.</returns>
        private static (
            GameObject root,
            Texture2D frame,
            StrategyAdvisorController controller,
            StrategyAdvisorView view,
            StrategyAdvisorTheme theme,
            PlayerUIState state
        ) CreateTimedNotificationFixture(Func<int> getTick, PlayerUIState state = null)
        {
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            StrategyAdvisorView view = root.GetComponentInChildren<StrategyAdvisorView>(true);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            Texture2D frame = new Texture2D(1, 1);
            StrategyAdvisorTheme theme = CreateTheme();
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.ChatReceived,
                    MaxPendingTicks = 50,
                    RepeatCooldownTicks = 60,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "Chat",
                        FrameCount = 1,
                    },
                }
            );
            theme.Notifications.Add(
                new StrategyAdvisorNotificationTheme
                {
                    NotificationType = AdvisorNotificationType.Maintenance,
                    Droid = new StrategyAdvisorAnimationTheme
                    {
                        Animation = "Maintenance",
                        FrameCount = 1,
                    },
                }
            );
            PlayerUIState playerState = state ?? new PlayerUIState();
            StrategyAdvisorController controller = new StrategyAdvisorController(
                () => new Faction(),
                _ => frame,
                _ => { },
                TestPlayerRequests.RejectAll()
            );
            controller.Initialize(new TestActions());
            controller.BindNotificationContext(() => playerState, getTick);
            controller.BindView(view);
            controller.Render(theme);
            return (root, frame, controller, view, theme, playerState);
        }

        /// <summary>
        /// Creates theme.
        /// </summary>
        /// <returns>The created theme.</returns>
        private static StrategyAdvisorTheme CreateTheme()
        {
            return new StrategyAdvisorTheme
            {
                AnimationImageRoot = "Art/Test/Advisors",
                ProtocolIdleAnimation = "Idle",
                DroidIdleAnimation = "Standard",
                FrameIntervalSeconds = 0.5f,
            };
        }

        /// <summary>
        /// Creates response.
        /// </summary>
        /// <param name="animation">The animation.</param>
        /// <param name="audio">The audio.</param>
        /// <returns>The created response.</returns>
        private static StrategyAdvisorAnimationTheme CreateResponse(string animation, string audio)
        {
            return new StrategyAdvisorAnimationTheme
            {
                Animation = animation,
                FrameCount = 1,
                Audio = audio,
            };
        }

        /// <summary>
        /// Creates an owned domain dispatcher that records the advisor's typed requests.
        /// </summary>
        /// <param name="faction">The same faction displayed by the advisor.</param>
        /// <returns>The recording boundary backed by real domain execution.</returns>
        private RecordingPlayerRequestDispatcher CreatePlayerActions(Faction faction)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(faction);
            GameSession session = TestContent.CreateGameSession(game);
            actionSessions.Add(session);
            var localActions = TestPlayerRequests.Create(session, () => faction.InstanceID);
            return new RecordingPlayerRequestDispatcher(localActions.ExecuteAsync);
        }

        /// <summary>
        /// Selects an advisor command through a temporary authored view's public pointer contract.
        /// </summary>
        /// <param name="controller">The initialized advisor controller.</param>
        /// <param name="actions">The fixture's context-menu receiver.</param>
        /// <param name="action">The requested advisor action.</param>
        private static void SelectCommand(
            StrategyAdvisorController controller,
            TestActions actions,
            StrategyMenuAction action
        )
        {
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            try
            {
                StrategyAdvisorView view = root.GetComponentInChildren<StrategyAdvisorView>(true);
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                controller.BindView(view);
                controller.Render(CreateTheme());
                SelectCommand(controller, view, actions, action);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Obtains the controller-owned menu through its view before selecting a public command.
        /// </summary>
        /// <param name="controller">The controller.</param>
        /// <param name="view">The initialized authored advisor view.</param>
        /// <param name="actions">The fixture's context-menu receiver.</param>
        /// <param name="action">The action.</param>
        private static void SelectCommand(
            StrategyAdvisorController controller,
            StrategyAdvisorView view,
            TestActions actions,
            StrategyMenuAction action
        )
        {
            UIRaycastArea input = view.GetComponentsInChildren<UIRaycastArea>(true)
                .Single(area => area.name == "ProtocolInput");
            Canvas.ForceUpdateCanvases();
            input.OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Right,
                    position = RectTransformUtility.WorldToScreenPoint(
                        null,
                        input.transform.position
                    ),
                }
            );
            ContextMenuRequest request = actions.CommandRequest;
            Assert.IsNotNull(request);
            StrategyMenuCommand command = request
                .Commands.OfType<StrategyMenuCommand>()
                .Single(item => item.Action == action);
            controller.OnContextMenuCommandSelected(request, command);
        }

        /// <summary>
        /// Gets image.
        /// </summary>
        /// <param name="rootObject">The root object.</param>
        /// <param name="name">The name.</param>
        /// <returns>The requested image.</returns>
        private static RawImage GetImage(GameObject rootObject, string name)
        {
            return rootObject
                .GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == name);
        }

        private sealed class TestActions : IStrategyHudActions
        {
            public ContextMenuRequest CommandRequest { get; private set; }

            public ManufacturingType? ConstructionType { get; private set; }

            public Vector2Int ConstructionSource { get; private set; }

            /// <summary>
            /// Executes begin advisor construction.
            /// </summary>
            /// <param name="manufacturingType">The manufacturing type.</param>
            /// <param name="sourceX">The source x.</param>
            /// <param name="sourceY">The source y.</param>
            public void BeginAdvisorConstruction(
                ManufacturingType manufacturingType,
                int sourceX,
                int sourceY
            )
            {
                ConstructionType = manufacturingType;
                ConstructionSource = new Vector2Int(sourceX, sourceY);
            }

            /// <summary>
            /// Opens advisor command context menu.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="sourceX">The source x.</param>
            /// <param name="sourceY">The source y.</param>
            public void OpenAdvisorCommandContextMenu(
                ContextMenuRequest request,
                int sourceX,
                int sourceY
            )
            {
                CommandRequest = request;
            }

            /// <summary>
            /// Opens advisor notification context menu.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="sourceX">The source x.</param>
            /// <param name="sourceY">The source y.</param>
            public void OpenAdvisorNotificationContextMenu(
                ContextMenuRequest request,
                int sourceX,
                int sourceY
            ) { }

            /// <summary>
            /// Opens advisor report.
            /// </summary>
            /// <param name="mode">The mode.</param>
            public void OpenAdvisorReport(AdvisorReportMode mode) { }

            /// <summary>
            /// Opens messages tab.
            /// </summary>
            /// <param name="tab">The tab.</param>
            public void OpenMessagesTab(MessagesTab tab) { }

            /// <summary>
            /// Opens speed context menu.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="sourceX">The source x.</param>
            /// <param name="sourceY">The source y.</param>
            public void OpenSpeedContextMenu(
                ContextMenuRequest request,
                int sourceX,
                int sourceY
            ) { }

            /// <summary>
            /// Executes release hud button.
            /// </summary>
            /// <param name="action">The action.</param>
            /// <param name="sourceX">The source x.</param>
            /// <param name="sourceY">The source y.</param>
            public void ReleaseHudButton(StrategyHudAction action, int sourceX, int sourceY) { }

            /// <summary>
            /// Receives the displayed proposal response for the fixture.
            /// </summary>
            /// <param name="requestingFactionID">The proposing faction.</param>
            /// <param name="speed">The displayed speed.</param>
            /// <param name="revision">The proposal revision.</param>
            /// <param name="accept">Whether the proposal is accepted.</param>
            public void RespondToSpeedRequest(
                string requestingFactionID,
                TickSpeed speed,
                long revision,
                bool accept
            ) { }

            /// <summary>
            /// Sets game speed.
            /// </summary>
            /// <param name="speed">The speed.</param>
            public void SetGameSpeed(TickSpeed speed) { }

            /// <summary>
            /// Executes request hud render.
            /// </summary>
            public void RequestHudRender() { }
        }
    }
}
