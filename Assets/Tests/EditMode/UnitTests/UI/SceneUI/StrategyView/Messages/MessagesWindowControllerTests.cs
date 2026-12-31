using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.PlayerRequests;
using Rebellion.PlayerRequests;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Messages
{
    [TestFixture]
    public class MessagesWindowControllerTests
    {
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        [TestCase(false)]
        [TestCase(true)]
        [Category("RequiresMedia")]
        public void NavigateRows_MissionDetail_OnlyOriginalArrowsScrollTheOpenReport(bool original)
        {
            Message other = CreateMessage("older");
            var report = new StatusMessage(
                MessageType.Fleet,
                "Report",
                string.Join("\n", Enumerable.Repeat("A long report", 45))
            )
            {
                InstanceID = "report",
                MissionInstanceID = "mission",
                MissionContinuationPending = true,
            };
            var (root, _, controller, view) = OpenMessagesWindow(
                new Message[] { other, report },
                () => default,
                AddWorkingMission,
                originalControls: original
            );
            try
            {
                controller.OpenDetail(report, MessagesTab.Fleet);
                controller.RenderWindows();
                ScrollAreaView text = view.GetComponentInChildren<ScrollAreaView>();
                view.NavigateRows(ListNavigation.Down);
                for (int frame = 0; frame < 30; frame++)
                    text.AdvanceScroll(0.04f);
                Assert.AreEqual(original, report.MissionContinuationPending);
                Assert.AreEqual(!original, other.Read);
                if (original)
                {
                    Assert.Greater(text.ContentRoot.anchoredPosition.y, 0f);
                    view.NavigateRows(ListNavigation.Up);
                    for (int frame = 0; frame < 30; frame++)
                        text.AdvanceScroll(0.04f);
                    Assert.AreEqual(0f, text.ContentRoot.anchoredPosition.y, 0.1f);
                    Assert.IsTrue(controller.OwnsSubmit);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void ChangeTab_MissionDetail_DoesNotChooseContinueForThePlayer()
        {
            Message report = CreateMessage("report");
            report.MissionInstanceID = "mission";
            report.MissionContinuationPending = true;
            var (root, _, controller, view) = OpenMessagesWindow(
                new[] { report },
                () => default,
                AddWorkingMission,
                originalControls: true
            );
            try
            {
                controller.OpenDetail(report, MessagesTab.Fleet);
                controller.RenderWindows();
                controller.ChangeTab(view, true);
                Assert.IsTrue(report.MissionContinuationPending);
                Assert.IsTrue(controller.IsDetailVisible(view));
                Assert.AreEqual(MessagesTab.Fleet, controller.GetActiveTab(view));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void NavigateRows_OriginalControls_OnlyDisplayingTheSubjectMarksTheReportRead()
        {
            Message first = CreateMessage("first");
            first.NavigationTargetInstanceID = "target";
            Message second = CreateMessage("second");
            var actions = new TestActions();
            var (root, _, controller, view) = OpenMessagesWindow(
                new[] { first, second },
                () => default,
                actions: actions,
                originalControls: true
            );
            try
            {
                view.NavigateRows(ListNavigation.Last);
                controller.RenderWindows();
                Assert.IsFalse(first.Read);
                Assert.IsFalse(second.Read);
                Button target = view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "SignalTargetButtonImage");
                Assert.IsTrue(target.interactable);
                target.onClick.Invoke();
                Assert.AreEqual("target", actions.OpenedTarget);
                Assert.IsTrue(first.Read);
                Assert.IsFalse(second.Read);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        [Category("RequiresMedia")]
        public void Delete_FromDisplayedReport_LeavesTheOtherSelectedReportsAlone(bool original)
        {
            Message oldest = CreateMessage("oldest");
            Message middle = CreateMessage("middle");
            Message newest = CreateMessage("newest");
            var (root, faction, controller, view) = OpenMessagesWindow(
                new[] { oldest, middle, newest },
                () => default,
                originalControls: original
            );
            var input = new UnityEngine.InputSystem.InputTestFixture();
            input.Setup();
            try
            {
                var keyboard =
                    UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
                Button Find(string name) =>
                    view.GetComponentsInChildren<Button>(true)
                        .Single(button => button.name == name);
                SelectMessage(view, middle.InstanceID);
                controller.RenderWindows();
                Find("SelectAllButtonImage").onClick.Invoke();
                controller.RenderWindows();
                Find("DisplayButtonImage").onClick.Invoke();
                controller.RenderWindows();
                Assert.IsTrue(controller.IsDetailVisible(view));
                Assert.IsTrue(middle.Read);

                input.Press(keyboard.deleteKey);
                UIComponentTestHelper.InvokeLifecycle(view, "Update");
                controller.RenderWindows();

                CollectionAssert.AreEqual(
                    new[] { oldest, newest },
                    faction.Messages[MessageType.Fleet]
                );
                Assert.AreEqual(original, controller.IsDetailVisible(view));
                Assert.AreEqual(original, oldest.Read);
                Assert.AreEqual(!original, newest.Read);
            }
            finally
            {
                input.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public async Task MessageRemovalRequested_DelayedDeletion_LeavesTheNewSelectionAloneAsync()
        {
            Message oldest = CreateMessage("oldest");
            Message middle = CreateMessage("middle");
            Message newest = CreateMessage("newest");
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            var (root, faction, controller, view) = OpenMessagesWindow(
                new[] { oldest, middle, newest },
                () => default,
                dispatcher: dispatcher,
                originalControls: true
            );
            try
            {
                RemoveSelectedMessages(view);
                Assert.AreEqual(1, dispatcher.Requests.Count);
                SelectMessage(view, oldest.InstanceID);
                controller.RenderWindows();
                faction.Messages[MessageType.Fleet].Remove(newest);
                completion.SetResult(new PlayerRequestOutcome(true));
                await Task.Yield();
                controller.RenderWindows();

                RemoveSelectedMessages(view);
                Assert.AreEqual(2, dispatcher.Requests.Count);
                Assert.IsInstanceOf<RemoveMessagesRequest>(dispatcher.Requests[1]);
                var removal = (RemoveMessagesRequest)dispatcher.Requests[1];
                CollectionAssert.AreEqual(new[] { oldest.InstanceID }, removal.MessageIDs);
            }
            finally
            {
                completion.TrySetResult(new PlayerRequestOutcome(false));
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase(MessagesTab.All)]
        [TestCase(MessagesTab.Fleet)]
        [Category("RequiresMedia")]
        public void TryCancel_MessageDetail_ReturnsToIndexBeforeClosingWindow(MessagesTab tab)
        {
            Message message = CreateMessage("report");
            (GameObject root, _, MessagesWindowController controller, MessagesWindowView view) =
                OpenMessagesWindow(new[] { message }, () => default);

            try
            {
                UIWindowManager windowManager = root.GetComponentInChildren<UIWindowManager>(true);
                windowManager.WindowCloseRequested += windowManager.DestroyWindow;
                CancelStack cancelStack = new CancelStack();
                cancelStack.Register(windowManager);
                controller.OpenDetail(message, tab);
                controller.RenderWindows();

                bool returnedToIndex = cancelStack.TryCancel();

                Assert.IsTrue(returnedToIndex);
                Assert.IsTrue(controller.IsOpen);
                controller.RenderWindows();
                AssertMessageIndexVisible(controller, view, message.InstanceID);

                bool closedWindow = cancelStack.TryCancel();

                Assert.IsTrue(closedWindow);
                Assert.IsFalse(controller.IsOpen);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void GetDetailAudioPaths_MessageAndOfficerPaths_ReturnsBothPaths()
        {
            Message message = new StatusMessage(MessageType.Fleet, "Fleet Arrived", "Fleet Arrived")
            {
                BackgroundAudioPath = "Audio/SFX/StrategyView/Messages/fleet",
                OfficerVoicePath = "Audio/Voices/Officers/officer",
            };

            IReadOnlyList<string> paths = MessagesWindowController.GetDetailAudioPaths(message);

            CollectionAssert.AreEqual(
                new[] { "Audio/SFX/StrategyView/Messages/fleet", "Audio/Voices/Officers/officer" },
                paths
            );
        }

        [Test]
        public void GetDetailAudioPaths_MissingMessage_ReturnsEmptyCollection()
        {
            IReadOnlyList<string> paths = MessagesWindowController.GetDetailAudioPaths(null);

            Assert.IsEmpty(paths);
        }

        [Test]
        public void GetDetailAudioPaths_EmptyPaths_ReturnsEmptyCollection()
        {
            Message message = new StatusMessage(
                MessageType.Fleet,
                "Fleet Arrived",
                "Fleet Arrived"
            );

            IReadOnlyList<string> paths = MessagesWindowController.GetDetailAudioPaths(message);

            Assert.IsEmpty(paths);
        }

        [Test]
        public void PlayMessageDetailAudio_NewMessage_StopsPreviousAudioAndStartsCurrentAudio()
        {
            DestroyAudioManagers();
            AudioManager audioManager = AudioManager.EnsureExists();
            AudioClip firstBackground = AudioClip.Create("FirstBackground", 1, 1, 44100, false);
            AudioClip firstVoice = AudioClip.Create("FirstVoice", 1, 1, 44100, false);
            AudioClip secondBackground = AudioClip.Create("SecondBackground", 1, 1, 44100, false);
            Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>
            {
                ["first-background"] = firstBackground,
                ["first-voice"] = firstVoice,
                ["second-background"] = secondBackground,
            };
            List<AudioPlaybackHandle> playbacks = new List<AudioPlaybackHandle>();
            GameObject dependencies = new GameObject("MessagesDependencies");

            try
            {
                MessagesWindowController controller = new MessagesWindowController(
                    TestPlayerRequests.RejectAll(),
                    _ => { },
                    path =>
                    {
                        AudioPlaybackHandle playback = audioManager.PlaySfxInstance(clips[path]);
                        playbacks.Add(playback);
                        return playback;
                    },
                    () => null,
                    dependencies.AddComponent<StrategyWindowLayerView>(),
                    dependencies.AddComponent<UIWindowManager>(),
                    () => Vector2Int.zero,
                    _ => { },
                    () => { },
                    () => default
                );
                Message firstMessage = new StatusMessage(MessageType.Fleet, "First", "First")
                {
                    BackgroundAudioPath = "first-background",
                    OfficerVoicePath = "first-voice",
                };
                Message secondMessage = new StatusMessage(MessageType.Fleet, "Second", "Second")
                {
                    BackgroundAudioPath = "second-background",
                };

                controller.PlayMessageDetailAudio(firstMessage);

                Assert.AreEqual(2, playbacks.Count);
                Assert.AreSame(firstBackground, playbacks[0].Source.clip);
                Assert.AreSame(firstVoice, playbacks[1].Source.clip);
                Assert.AreNotSame(playbacks[0].Source, playbacks[1].Source);

                controller.PlayMessageDetailAudio(secondMessage);

                Assert.IsNull(playbacks[0].Source);
                Assert.IsNull(playbacks[1].Source);
                Assert.AreEqual(3, playbacks.Count);
                Assert.AreSame(secondBackground, playbacks[2].Source.clip);
            }
            finally
            {
                audioManager.StopSfx();
                UnityEngine.Object.DestroyImmediate(firstBackground);
                UnityEngine.Object.DestroyImmediate(firstVoice);
                UnityEngine.Object.DestroyImmediate(secondBackground);
                UnityEngine.Object.DestroyImmediate(dependencies);
                DestroyAudioManagers();
            }
        }

        [ExecuteAlways]
        private sealed class ReportEventSystem : EventSystem { }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        [Category("RequiresMedia")]
        public void NavigateRows_FocusedReport_TracksTheTargetOfRemoval(bool page, bool original)
        {
            Message oldest = CreateMessage("oldest");
            Message middle = CreateMessage("middle");
            Message newest = CreateMessage("newest");
            var (root, faction, controller, view) = OpenMessagesWindow(
                new[] { oldest, middle, newest },
                () => default,
                originalControls: original
            );
            EventSystem previous = EventSystem.current;
            var host = new GameObject("Report input", typeof(ReportEventSystem));
            EventSystem events = host.GetComponent<EventSystem>();
            EventSystem.current = events;
            try
            {
                SelectMessage(view, newest.InstanceID);
                controller.RenderWindows();
                view.NavigateRows(page ? ListNavigation.PageDown : ListNavigation.Down);
                controller.RenderWindows();
                var focused = events.currentSelectedGameObject.GetComponent<MessageWindowRowView>();
                Assert.AreEqual(page ? oldest.InstanceID : middle.InstanceID, focused.MessageId);
                RemoveSelectedMessages(view);
                controller.RenderWindows();

                var remaining =
                    events.currentSelectedGameObject.GetComponent<MessageWindowRowView>();
                Message expected =
                    page ? middle
                    : original ? oldest
                    : newest;
                Assert.AreEqual(expected.InstanceID, remaining.MessageId);
                Assert.AreEqual(!original, expected.Read);
                CollectionAssert.AreEqual(
                    new[] { page ? middle : oldest, newest },
                    faction.Messages[MessageType.Fleet]
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(host);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void MessageRemovalRequested_SelectedMiddleRow_SelectsDisplayedRowAbove()
        {
            Message oldest = CreateMessage("oldest");
            Message middle = CreateMessage("middle");
            Message newest = CreateMessage("newest");
            (
                GameObject root,
                Faction faction,
                MessagesWindowController controller,
                MessagesWindowView view
            ) = OpenMessagesWindow(new[] { oldest, middle, newest }, () => default);

            try
            {
                SelectMessage(view, middle.InstanceID);
                RemoveSelectedMessages(view);
                controller.RenderWindows();

                RemoveSelectedMessages(view);

                CollectionAssert.AreEqual(new[] { oldest }, faction.Messages[MessageType.Fleet]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void MessageRowSelected_MultiSelectModifier_RemovesToggledMessagesTogether()
        {
            Message oldest = CreateMessage("oldest");
            Message middle = CreateMessage("middle");
            Message newest = CreateMessage("newest");
            SelectionModifierState modifiers = default;
            (
                GameObject root,
                Faction faction,
                MessagesWindowController _,
                MessagesWindowView view
            ) = OpenMessagesWindow(new[] { oldest, middle, newest }, () => modifiers);

            try
            {
                SelectMessage(view, newest.InstanceID);
                modifiers = new SelectionModifierState(true, false);
                SelectMessage(view, oldest.InstanceID);
                modifiers = default;

                RemoveSelectedMessages(view);

                CollectionAssert.AreEqual(new[] { middle }, faction.Messages[MessageType.Fleet]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void MessageRowSelected_RangeSelectModifier_RemovesContiguousMessagesTogether()
        {
            Message oldest = CreateMessage("oldest");
            Message middle = CreateMessage("middle");
            Message newest = CreateMessage("newest");
            SelectionModifierState modifiers = default;
            (
                GameObject root,
                Faction faction,
                MessagesWindowController _,
                MessagesWindowView view
            ) = OpenMessagesWindow(new[] { oldest, middle, newest }, () => modifiers);

            try
            {
                SelectMessage(view, newest.InstanceID);
                modifiers = new SelectionModifierState(false, true);
                SelectMessage(view, oldest.InstanceID);
                modifiers = default;

                RemoveSelectedMessages(view);

                Assert.IsEmpty(faction.Messages[MessageType.Fleet]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void CanChooseMissionContinuation_PendingOwnedWorkingMission_ReturnsTrue()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            DiplomacyMission mission = new DiplomacyMission
            {
                InstanceID = "mission",
                OwnerInstanceID = "player",
            };
            mission.Initiate(1);
            game.AddSceneNodeByInstanceID(mission);
            Message message = new StatusMessage
            {
                MissionInstanceID = mission.InstanceID,
                MissionContinuationPending = true,
            };

            bool available = MessagesWindowController.CanChooseMissionContinuation(
                game,
                "player",
                message
            );

            Assert.IsTrue(available);
        }

        [Test]
        [Category("RequiresMedia")]
        public void CanChooseMissionContinuation_NonPendingMissionMessage_ReturnsFalse()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            DiplomacyMission mission = new DiplomacyMission
            {
                InstanceID = "mission",
                OwnerInstanceID = "player",
            };
            mission.Initiate(1);
            game.AddSceneNodeByInstanceID(mission);
            Message message = new StatusMessage { MissionInstanceID = mission.InstanceID };

            bool available = MessagesWindowController.CanChooseMissionContinuation(
                game,
                "player",
                message
            );

            Assert.IsFalse(available);
        }

        [Test]
        [Category("RequiresMedia")]
        public void TryCancel_MissionContinuationDetail_ReturnsToIndexWithoutAbortingMission()
        {
            Message message = CreateMessage("report");
            message.MissionInstanceID = "mission";
            message.MissionContinuationPending = true;
            TestActions actions = new TestActions();
            (GameObject root, _, MessagesWindowController controller, MessagesWindowView view) =
                OpenMessagesWindow(new[] { message }, () => default, AddWorkingMission, actions);

            try
            {
                UIWindowManager windowManager = root.GetComponentInChildren<UIWindowManager>(true);
                CancelStack cancelStack = new CancelStack();
                cancelStack.Register(windowManager);
                controller.OpenDetail(message, MessagesTab.Fleet);
                controller.RenderWindows();

                bool handled = cancelStack.TryCancel();

                Assert.IsTrue(handled);
                controller.RenderWindows();
                Assert.IsFalse(message.MissionContinuationPending);
                Assert.IsNull(actions.AbortedMissionInstanceId);
                AssertMessageIndexVisible(controller, view, message.InstanceID);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void TrySubmitActiveWindow_ActiveDetail_OpensItsTarget()
        {
            Message message = CreateMessage("report");
            message.NavigationTargetInstanceID = "target";
            var actions = new TestActions();
            var (root, _, controller, view) = OpenMessagesWindow(
                new[] { message },
                () => default,
                actions: actions
            );
            try
            {
                SelectMessage(view, message.InstanceID);
                Assert.IsFalse(controller.OwnsSubmit);
                Assert.IsFalse(controller.TrySubmitActiveWindow());
                Assert.IsNull(actions.OpenedTarget);
                controller.OpenDetail(message, MessagesTab.Fleet);
                controller.RenderWindows();
                Assert.IsTrue(controller.OwnsSubmit);
                Assert.IsTrue(controller.TrySubmitActiveWindow());
                Assert.AreEqual("target", actions.OpenedTarget);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        [Category("RequiresMedia")]
        public void MissionContinueRequested_PendingReport_ReturnsToIndexWithoutAbortingMission(
            bool submit
        )
        {
            Message message = CreateMessage("report");
            message.MissionInstanceID = "mission";
            message.NavigationTargetInstanceID = "target";
            message.MissionContinuationPending = true;
            TestActions actions = new TestActions();
            (GameObject root, _, MessagesWindowController controller, MessagesWindowView view) =
                OpenMessagesWindow(new[] { message }, () => default, AddWorkingMission, actions);

            try
            {
                controller.OpenDetail(message, MessagesTab.Fleet);
                controller.RenderWindows();

                Button continueButton = view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "MissionContinueButton");
                Assert.IsTrue(continueButton.interactable);
                if (submit)
                    Assert.IsTrue(controller.TrySubmitActiveWindow());
                else
                    continueButton.onClick.Invoke();
                controller.RenderWindows();

                Assert.IsFalse(message.MissionContinuationPending);
                Assert.IsNull(actions.AbortedMissionInstanceId);
                Assert.IsNull(actions.OpenedTarget);
                AssertMessageIndexVisible(controller, view, message.InstanceID);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void MissionAbortRequested_PendingReport_AbortsMissionAndReturnsToIndex()
        {
            Message message = CreateMessage("report");
            message.MissionInstanceID = "mission";
            message.MissionContinuationPending = true;
            TestActions actions = new TestActions();
            (GameObject root, _, MessagesWindowController controller, MessagesWindowView view) =
                OpenMessagesWindow(new[] { message }, () => default, AddWorkingMission, actions);

            try
            {
                controller.OpenDetail(message, MessagesTab.Fleet);
                controller.RenderWindows();

                view.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "MissionAbortButton")
                    .onClick.Invoke();
                controller.RenderWindows();

                Assert.AreEqual("mission", actions.AbortedMissionInstanceId);
                Assert.IsFalse(message.MissionContinuationPending);
                AssertMessageIndexVisible(controller, view, message.InstanceID);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void OpenTab_OriginalControls_FollowsTheReportAcrossFiltersWithoutReadingIt()
        {
            EventSystem previous = EventSystem.current;
            var host = new GameObject("Report input", typeof(ReportEventSystem));
            EventSystem events = host.GetComponent<EventSystem>();
            EventSystem.current = events;
            GameObject root = null;
            try
            {
                Message first = CreateMessage("first");
                Message second = CreateMessage("second");
                var window = OpenMessagesWindow(
                    new[] { first, second },
                    () => default,
                    originalControls: true
                );
                root = window.root;
                string FocusedReport() =>
                    events
                        .currentSelectedGameObject?.GetComponent<MessageWindowRowView>()
                        ?.MessageId;

                Assert.AreEqual(second.InstanceID, FocusedReport());
                Assert.IsFalse(second.Read);
                var mission = new StatusMessage(MessageType.Mission, "mission", "mission")
                {
                    InstanceID = "mission",
                    CreatedTick = 1,
                };
                window.faction.Messages[MessageType.Mission] = new List<Message> { mission };

                window.controller.OpenTab(window.view, MessagesTab.All);
                window.controller.RenderWindows();
                Assert.AreEqual(second.InstanceID, FocusedReport());
                Assert.IsFalse(second.Read);

                window.controller.OpenTab(window.view, MessagesTab.Mission);
                window.controller.RenderWindows();
                Assert.AreEqual(mission.InstanceID, FocusedReport());
                Assert.IsFalse(mission.Read);

                ExecuteEvents.Execute(
                    events.currentSelectedGameObject,
                    new BaseEventData(events),
                    ExecuteEvents.submitHandler
                );
                Assert.IsTrue(window.controller.IsDetailVisible(window.view));
                Assert.IsTrue(mission.Read);
                Assert.IsFalse(second.Read);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(host);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void Open_CategoryTab_PreservesIndividualUnreadState()
        {
            Message first = CreateMessage("first");
            Message second = CreateMessage("second");
            (GameObject root, Faction faction, _, _) = OpenMessagesWindow(
                new[] { first, second },
                () => default
            );

            try
            {
                Assert.IsFalse(first.Read);
                Assert.IsFalse(second.Read);
                Assert.IsFalse(first.NotificationAcknowledged);
                Assert.IsFalse(second.NotificationAcknowledged);
                Assert.IsTrue(faction.HasUnreadMessages());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public async Task ReturnToIndex_WhileAlreadyOnList_PreservesPendingTabChangeAsync()
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            var (root, _, controller, view) = OpenMessagesWindow(
                new[] { CreateMessage("unread") },
                () => default,
                dispatcher: dispatcher
            );
            try
            {
                controller.ChangeTab(view, true);
                Assert.AreEqual(1, dispatcher.Requests.Count);
                Assert.AreEqual(MessagesTab.Fleet, controller.GetActiveTab(view));
                controller.HandleIndexRequested(view);
                completion.SetResult(new PlayerRequestOutcome(true));
                await Task.Yield();
                Assert.AreEqual(MessagesTab.Mission, controller.GetActiveTab(view));
            }
            finally
            {
                completion.TrySetResult(new PlayerRequestOutcome(false));
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void ChangeTab_LeavingFleetMessages_AcknowledgesWithoutReading()
        {
            Message message = CreateMessage("unread");
            var (root, _, controller, view) = OpenMessagesWindow(new[] { message }, () => default);
            try
            {
                controller.ChangeTab(view, true);
                Assert.AreEqual(MessagesTab.Mission, controller.GetActiveTab(view));
                Assert.IsTrue(message.NotificationAcknowledged);
                Assert.IsFalse(message.Read);
                controller.ChangeTab(view, false);
                Assert.AreEqual(MessagesTab.Fleet, controller.GetActiveTab(view));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void OpenTab_DifferentTab_AcknowledgesPreviousTabWithoutMarkingMessagesRead()
        {
            Message first = CreateMessage("first");
            Message second = CreateMessage("second");
            (
                GameObject root,
                Faction faction,
                MessagesWindowController controller,
                MessagesWindowView view
            ) = OpenMessagesWindow(new[] { first, second }, () => default);

            try
            {
                controller.OpenTab(view, MessagesTab.Mission);

                Assert.IsTrue(first.NotificationAcknowledged);
                Assert.IsTrue(second.NotificationAcknowledged);
                Assert.IsFalse(first.Read);
                Assert.IsFalse(second.Read);
                Assert.IsTrue(faction.HasUnreadMessages());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void DestroyWindow_PresentedMessages_ClearsNotifications()
        {
            Message first = CreateMessage("first");
            Message second = CreateMessage("second");
            (GameObject root, _, _, _) = OpenMessagesWindow(new[] { first, second }, () => default);

            try
            {
                UIWindowManager windowManager = root.GetComponentInChildren<UIWindowManager>(true);
                windowManager.DestroyWindow(windowManager.Windows.Single());

                Assert.IsTrue(first.NotificationAcknowledged);
                Assert.IsTrue(second.NotificationAcknowledged);
                Assert.IsFalse(first.Read);
                Assert.IsFalse(second.Read);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void HasNavigationTarget_AnyNavigationIdentifier_ReturnsTrue()
        {
            Message primary = new StatusMessage { NavigationTargetInstanceID = "primary" };
            Message secondary = new StatusMessage
            {
                NavigationSecondaryTargetInstanceID = "secondary",
            };
            Message location = new StatusMessage { EventLocationInstanceID = "location" };

            Assert.IsTrue(MessagesWindowController.HasNavigationTarget(primary));
            Assert.IsTrue(MessagesWindowController.HasNavigationTarget(secondary));
            Assert.IsTrue(MessagesWindowController.HasNavigationTarget(location));
            Assert.IsFalse(MessagesWindowController.HasNavigationTarget(new StatusMessage()));
            Assert.IsFalse(MessagesWindowController.HasNavigationTarget(null));
        }

        [Test]
        public void GetRows_NullFaction_ReturnsEmptyList()
        {
            List<Message> rows = MessagesWindowController.GetRows(null, MessagesTab.All);

            Assert.IsEmpty(rows);
        }

        [Test]
        public void GetRows_AllMessages_ReturnsNonAdviceMessagesInChronologicalOrder()
        {
            Message fleet = new StatusMessage(MessageType.Fleet, "Fleet", "Fleet")
            {
                CreatedTick = 20,
            };
            Message mission = new StatusMessage(MessageType.Mission, "Mission", "Mission")
            {
                CreatedTick = 30,
            };
            Message advice = new StatusMessage(MessageType.Advice, "Advice", "Advice")
            {
                CreatedTick = 10,
            };
            Message uncategorized = new StatusMessage(MessageType.Uncategorized, "Notice", "Notice")
            {
                CreatedTick = 25,
            };
            Faction faction = new Faction();
            faction.AddMessage(mission);
            faction.AddMessage(advice);
            faction.AddMessage(uncategorized);
            faction.AddMessage(fleet);

            List<Message> rows = MessagesWindowController.GetRows(faction, MessagesTab.All);

            CollectionAssert.AreEqual(new[] { fleet, uncategorized, mission }, rows);
            CollectionAssert.AreEqual(
                new[] { advice },
                MessagesWindowController.GetRows(faction, MessagesTab.Advice)
            );
        }

        [TestCase(MessagesTab.Fleet, MessageType.Fleet)]
        [TestCase(MessagesTab.Story, MessageType.Story)]
        public void GetRows_CategoryTab_ReturnsStoredCategoryOrEmptyList(
            MessagesTab tab,
            MessageType type
        )
        {
            Message message = new StatusMessage(type, "Report", "Report");
            Faction faction = new Faction();
            faction.Messages[type] = new List<Message> { message };

            List<Message> rows = MessagesWindowController.GetRows(faction, tab);
            List<Message> missingRows = MessagesWindowController.GetRows(
                faction,
                MessagesTab.Mission
            );
            List<Message> unsupportedRows = MessagesWindowController.GetRows(
                faction,
                (MessagesTab)20
            );

            CollectionAssert.AreEqual(new[] { message }, rows);
            Assert.IsEmpty(missingRows);
            Assert.IsEmpty(unsupportedRows);
        }

        [Test]
        [Category("RequiresMedia")]
        public void Open_AdviceTab_OpensMessageIndexOnAgentAdvice()
        {
            Faction faction = new Faction { InstanceID = "FNALL1" };
            faction.Messages[MessageType.Advice] = new List<Message>
            {
                new StatusMessage(MessageType.Advice, "Agent Advice", "Agent Advice"),
            };
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(faction);
            game.Summary.PlayerFactionID = faction.InstanceID;
            game.SetFactionController(faction.InstanceID, "PLAYER1", PlayerControllerType.Human);
            UIContext uiContext = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);

            try
            {
                StrategyWindowLayerView windowLayer =
                    root.GetComponentInChildren<StrategyWindowLayerView>(true);
                UIWindowManager windowManager = root.GetComponentInChildren<UIWindowManager>(true);
                MessagesWindowController controller = new MessagesWindowController(
                    TestPlayerRequests.Create(game, () => faction.InstanceID),
                    _ => { },
                    _ => null,
                    () => uiContext,
                    windowLayer,
                    windowManager,
                    () => Vector2Int.zero,
                    windowManager.DestroyWindow,
                    () => { },
                    () => default
                );
                controller.Initialize(new TestActions());

                controller.Open(MessagesTab.Advice);

                UIWindow window = windowManager.Windows.Single();
                Assert.IsTrue(windowManager.TryGetWindowView(window, out MessagesWindowView view));
                Assert.AreEqual(MessagesTab.Advice, controller.GetActiveTab(view));
                Assert.IsFalse(controller.IsDetailVisible(view));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void NotificationOperations_NullFaction_ReturnDisabledWithoutThrowing()
        {
            Assert.IsFalse(
                MessagesWindowController.IsMessageNotificationEnabled(null, MessagesTab.All)
            );
        }

        [Test]
        [Category("RequiresMedia")]
        public void OpenDetail_CombatReport_OpensBattleResultInsteadOfGenericDetail()
        {
            CombatReport report = new CombatReport
            {
                Type = MessageType.Conflict,
                CombatType = CombatReportType.SpaceBattle,
                Title = "Battle at Test",
                InstanceID = "combat-message",
            };
            Faction faction = new Faction { InstanceID = "player" };
            faction.AddMessage(report);
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(faction);
            game.Summary.PlayerFactionID = faction.InstanceID;
            game.SetFactionController(faction.InstanceID, "PLAYER1", PlayerControllerType.Human);
            UIContext uiContext = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);

            try
            {
                StrategyWindowLayerView windowLayer =
                    root.GetComponentInChildren<StrategyWindowLayerView>(true);
                UIWindowManager windowManager = root.GetComponentInChildren<UIWindowManager>(true);
                MessagesWindowController controller = new MessagesWindowController(
                    TestPlayerRequests.Create(game, () => faction.InstanceID),
                    _ => { },
                    _ => null,
                    () => uiContext,
                    windowLayer,
                    windowManager,
                    () => Vector2Int.zero,
                    windowManager.DestroyWindow,
                    () => { },
                    () => default
                );
                TestActions actions = new TestActions();
                controller.Initialize(actions);

                controller.OpenDetail(report, MessagesTab.All);

                Assert.AreSame(report, actions.OpenedCombatReport);
                Assert.AreEqual(MessagesTab.All, actions.CombatReportReturnTab);
                Assert.IsTrue(report.Read);
                Assert.IsFalse(controller.IsOpen);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void TabClick_FromMessageDetail_LoadsRequestedTabRows()
        {
            Message fleetMessage = new StatusMessage(MessageType.Fleet, "Fleet", "Fleet")
            {
                InstanceID = "fleet-message",
            };
            Message missionMessage = new StatusMessage(MessageType.Mission, "Mission", "Mission")
            {
                InstanceID = "mission-message",
            };
            Faction faction = new Faction { InstanceID = "FNALL1" };
            faction.Messages[MessageType.Fleet] = new List<Message> { fleetMessage };
            faction.Messages[MessageType.Mission] = new List<Message> { missionMessage };
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(faction);
            game.Summary.PlayerFactionID = faction.InstanceID;
            game.SetFactionController(faction.InstanceID, "PLAYER1", PlayerControllerType.Human);
            UIContext uiContext = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);

            try
            {
                StrategyWindowLayerView windowLayer =
                    root.GetComponentInChildren<StrategyWindowLayerView>(true);
                UIWindowManager windowManager = root.GetComponentInChildren<UIWindowManager>(true);
                MessagesWindowController controller = new MessagesWindowController(
                    TestPlayerRequests.Create(game, () => faction.InstanceID),
                    _ => { },
                    _ => null,
                    () => uiContext,
                    windowLayer,
                    windowManager,
                    () => Vector2Int.zero,
                    windowManager.DestroyWindow,
                    () => { },
                    () => default
                );
                controller.Initialize(new TestActions());
                controller.OpenDetail(fleetMessage, MessagesTab.Fleet);
                UIWindow window = windowManager.Windows.Single();
                Assert.IsTrue(windowManager.TryGetWindowView(window, out MessagesWindowView view));
                Assert.IsTrue(controller.IsDetailVisible(view));
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");

                Button missionTabButton = view.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "MissionTabButtonImage");
                missionTabButton.onClick.Invoke();
                controller.RenderWindows();

                Assert.AreEqual(MessagesTab.Mission, controller.GetActiveTab(view));
                Assert.IsFalse(controller.IsDetailVisible(view));
                MessageWindowRowView row = view.GetComponentsInChildren<MessageWindowRowView>(true)
                    .Single(candidate => candidate.gameObject.activeSelf);
                Assert.AreEqual(missionMessage.InstanceID, row.MessageId);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Executes destroy audio managers.
        /// </summary>
        private static void DestroyAudioManagers()
        {
            foreach (AudioManager manager in UnityEngine.Object.FindObjectsByType<AudioManager>())
            {
                UnityEngine.Object.DestroyImmediate(manager.gameObject);
            }
        }

        /// <summary>
        /// Verifies that resolving a mission choice restores the message index.
        /// </summary>
        /// <param name="controller">The Messages controller under test.</param>
        /// <param name="view">The rendered Messages view.</param>
        /// <param name="expectedMessageId">The message expected to remain in the index.</param>
        private static void AssertMessageIndexVisible(
            MessagesWindowController controller,
            MessagesWindowView view,
            string expectedMessageId
        )
        {
            IReadOnlyList<Button> buttons = view.GetComponentsInChildren<Button>(true);

            Assert.IsFalse(controller.IsDetailVisible(view));
            Assert.IsTrue(
                view.GetComponentInChildren<MessagesIndexPanelView>(true).gameObject.activeSelf
            );
            Assert.IsFalse(
                view.GetComponentInChildren<MessagesDetailPanelView>(true).gameObject.activeSelf
            );
            Assert.IsFalse(
                buttons
                    .Single(button => button.name == "MissionContinueButton")
                    .gameObject.activeInHierarchy
            );
            Assert.IsFalse(
                buttons
                    .Single(button => button.name == "MissionAbortButton")
                    .gameObject.activeInHierarchy
            );
            MessageWindowRowView row = view.GetComponentsInChildren<MessageWindowRowView>(true)
                .Single(candidate => candidate.gameObject.activeSelf);
            Assert.AreEqual(expectedMessageId, row.MessageId);
        }

        /// <summary>
        /// Creates a message with a stable identity.
        /// </summary>
        /// <param name="instanceId">The message identity and title.</param>
        /// <returns>The created message.</returns>
        private static Message CreateMessage(string instanceId)
        {
            return new StatusMessage(MessageType.Fleet, instanceId, instanceId)
            {
                InstanceID = instanceId,
            };
        }

        /// <summary>
        /// Attaches the mission to a planet so session initialization retains it.
        /// </summary>
        /// <param name="game">The game that owns the continuing mission.</param>
        private static void AddWorkingMission(GameRoot game)
        {
            var sector = new Rebellion.Game.Galaxy.PlanetSector { InstanceID = "sector" };
            Planet planet = new() { InstanceID = "target" };
            DiplomacyMission mission = new()
            {
                InstanceID = "mission",
                OwnerInstanceID = game.GetPlayerFaction().InstanceID,
            };
            mission.Initiate(1);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(mission, planet);
        }

        /// <summary>
        /// Opens a rendered Messages window around a player faction and modifier source.
        /// </summary>
        /// <param name="messages">The messages to display in source order.</param>
        /// <param name="getSelectionModifiers">Returns the active selection modifiers.</param>
        /// <param name="configureGame">Optionally configures the game before UI creation.</param>
        /// <param name="actions">Optional test actions used by the controller.</param>
        /// <param name="dispatcher">An optional dispatcher for delayed multiplayer replies.</param>
        /// <param name="originalControls">Whether to use the original keyboard navigation.</param>
        /// <returns>The created view fixture.</returns>
        private static (
            GameObject root,
            Faction faction,
            MessagesWindowController controller,
            MessagesWindowView view
        ) OpenMessagesWindow(
            IReadOnlyList<Message> messages,
            Func<SelectionModifierState> getSelectionModifiers,
            Action<GameRoot> configureGame = null,
            TestActions actions = null,
            IPlayerRequestDispatcher dispatcher = null,
            bool originalControls = false
        )
        {
            Faction faction = new Faction { InstanceID = "FNALL1" };
            faction.Messages[MessageType.Fleet] = messages.ToList();
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(faction);
            game.Summary.PlayerFactionID = faction.InstanceID;
            game.SetFactionController(faction.InstanceID, "PLAYER1", PlayerControllerType.Human);
            configureGame?.Invoke(game);
            UIContext uiContext = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            StrategyWindowLayerView windowLayer =
                root.GetComponentInChildren<StrategyWindowLayerView>(true);
            UIWindowManager windowManager = root.GetComponentInChildren<UIWindowManager>(true);
            MessagesWindowController controller = new MessagesWindowController(
                dispatcher ?? TestPlayerRequests.Create(game, () => faction.InstanceID),
                _ => { },
                _ => null,
                () => uiContext,
                windowLayer,
                windowManager,
                () => Vector2Int.zero,
                windowManager.DestroyWindow,
                () => { },
                getSelectionModifiers,
                () => originalControls
            );
            controller.Initialize(actions ?? new TestActions());
            controller.Open(MessagesTab.Fleet);
            controller.RenderWindows();
            UIWindow window = windowManager.Windows.Single();
            Assert.IsTrue(windowManager.TryGetWindowView(window, out MessagesWindowView view));
            return (root, faction, controller, view);
        }

        /// <summary>
        /// Selects one rendered message row through its pointer contract.
        /// </summary>
        /// <param name="view">The rendered Messages view.</param>
        /// <param name="messageId">The message identity to select.</param>
        private static void SelectMessage(MessagesWindowView view, string messageId)
        {
            MessageWindowRowView row = view.GetComponentsInChildren<MessageWindowRowView>(true)
                .Single(candidate =>
                    candidate.gameObject.activeSelf && candidate.MessageId == messageId
                );
            row.OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                }
            );
        }

        /// <summary>
        /// Invokes the rendered remove-selected control.
        /// </summary>
        /// <param name="view">The rendered Messages view.</param>
        private static void RemoveSelectedMessages(MessagesWindowView view)
        {
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "RemoveSelectedButtonImage")
                .onClick.Invoke();
        }

        private sealed class TestActions : IMessagesWindowActions
        {
            public string AbortedMissionInstanceId { get; private set; }

            public string OpenedTarget { get; private set; }

            public CombatReport OpenedCombatReport { get; private set; }

            public MessagesTab CombatReportReturnTab { get; private set; }

            /// <summary>
            /// Opens combat report.
            /// </summary>
            /// <param name="report">The report.</param>
            /// <param name="returnTab">The Messages tab restored after closing the report.</param>
            public void OpenCombatReport(CombatReport report, MessagesTab returnTab)
            {
                OpenedCombatReport = report;
                CombatReportReturnTab = returnTab;
            }

            /// <summary>
            /// Opens message target.
            /// </summary>
            /// <param name="targetInstanceId">The target instance id.</param>
            /// <param name="secondaryTargetInstanceId">The secondary target instance id.</param>
            /// <param name="locationInstanceId">The location instance id.</param>
            /// <returns>True when the operation succeeds; otherwise false.</returns>
            public bool OpenMessageTarget(
                string targetInstanceId,
                string secondaryTargetInstanceId,
                string locationInstanceId
            )
            {
                OpenedTarget = targetInstanceId;
                return true;
            }

            /// <summary>
            /// Aborts mission.
            /// </summary>
            /// <param name="missionInstanceId">The mission instance id.</param>
            /// <returns>True when the mission id is present.</returns>
            public Task<bool> TryAbortMissionAsync(string missionInstanceId)
            {
                AbortedMissionInstanceId = missionInstanceId;
                return Task.FromResult(!string.IsNullOrEmpty(missionInstanceId));
            }
        }
    }
}
