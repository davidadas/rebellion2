using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.Video;
using InputSystemMouseState = UnityEngine.InputSystem.LowLevel.MouseState;
using Object = UnityEngine.Object;

namespace Rebellion.Tests.UI.Input
{
    [TestFixture]
    [Category("Integration")]
    public sealed class QueuedMouseInputModuleTests
    {
        private GameObject _root;
        private GameObject _chatRoot;
        private QueuedMouseTestEventSystem _events;
        private QueuedMouseTestInput _legacyInput;
        private InputTestFixture _inputFixture;
        private Mouse _mouse;
        private ContentAssets _assets;
        private ushort _buttons;

        private ContentAssets Assets =>
            _assets ??= new ContentAssets(TestContent.Pack.FileResolver);

        /// <summary>
        /// Creates an isolated runtime input system and raycastable canvas.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _inputFixture = new InputTestFixture();
            _inputFixture.Setup();
            InputSystem.settings.disableRedundantEventsMerging = AssetDatabase
                .LoadAssetAtPath<InputSettings>(
                    "Assets/Input/InputSystemSettings.inputsettings.asset"
                )
                .disableRedundantEventsMerging;
            _mouse = InputSystem.AddDevice<Mouse>();
            _buttons = 0;
            _root = new GameObject("Canvas", typeof(Canvas), typeof(GraphicRaycaster));
            _root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            GameObject eventRoot = new GameObject("Events");
            eventRoot.transform.SetParent(_root.transform);
            _events = eventRoot.AddComponent<QueuedMouseTestEventSystem>();
            _legacyInput = eventRoot.AddComponent<QueuedMouseTestInput>();
            StandaloneInputModule module = eventRoot.AddComponent<QueuedMouseInputModule>();
            module.inputOverride = _legacyInput;
            _events.SetFocus(true);
            ProcessFrame();
            ProcessFrame();
        }

        /// <summary>
        /// Releases the runtime controls and restores the input system.
        /// </summary>
        /// <returns>The play-mode cleanup sequence.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_chatRoot);
            Object.Destroy(_root);
            yield return null;
            _assets?.Dispose();
            _assets = null;
            _inputFixture?.TearDown();
        }

        [UnityTest]
        public IEnumerator Process_CycleFocus_EnterDoesNotReactivateThePreviousWindow()
        {
            var manager = _root.AddComponent<UIWindowManager>();
            UIWindow CreateWindow(int id)
            {
                var panel = new GameObject(
                    "Window",
                    typeof(RectTransform),
                    typeof(CanvasGroup),
                    typeof(UIWindow)
                );
                panel.transform.SetParent(_root.transform, false);
                var window = panel.GetComponent<UIWindow>();
                window.Configure(id, 0, 0, 200, 100, modal: false, canFocus: true, canMove: false);
                manager.Register(window, behind: false);
                return window;
            }

            UIWindow first = CreateWindow(1);
            UIWindow second = CreateWindow(2);
            Button tab = CreateButton("Personnel", 30);
            tab.transform.SetParent(first.transform, false);
            int presses = 0;
            tab.onClick.AddListener(() =>
            {
                first.RequestFocus();
                presses++;
            });
            yield return null;
            QueueMouse(Position(tab), true);
            QueueMouse(Position(tab), false);
            ProcessFrame();
            Assert.AreSame(first, manager.ActiveWindow);
            Assert.AreSame(tab.gameObject, _events.currentSelectedGameObject);
            Assert.AreEqual(1, presses);

            manager.Focus(first);
            Assert.AreSame(tab.gameObject, _events.currentSelectedGameObject);
            manager.CycleFocus(true);
            Assert.AreSame(second, manager.ActiveWindow);
            _legacyInput.Submit = true;
            ProcessFrame();

            Assert.AreEqual(1, presses);
            Assert.AreSame(second, manager.ActiveWindow);
        }

        [UnityTest]
        [Category("RequiresMedia")]
        public IEnumerator Process_DefenseTabsWithOverlappingClickFrames_DeliversEveryClick()
        {
            GameObject window = Instantiate("DefenseWindow");
            DefenseWindowView view = window.GetComponent<DefenseWindowView>();
            Button first = FindButton(window, "PersonnelTabButtonImage");
            Button second = FindButton(window, "RegimentsTabButtonImage");
            const string faction = "Pack/Factions/Alliance/Strategy/UI/Windows/Defense/";
            const string shared = "Pack/Shared/Strategy/UI/Windows/Defense/";
            string[] normalPaths =
            {
                faction + "defense-tab",
                faction + "defense-window-tab-troop-available-tab",
                faction + "defense-window-tab-fighter-available-tab",
                shared + "defense-window-tab-shield-available-tab",
                shared + "defense-window-tab-battery-available-tab",
            };
            string[] activePaths =
            {
                faction + "defense-window-tab-personnel-active-tab",
                faction + "defense-window-tab-troop-active-tab",
                faction + "defense-window-tab-fighter-active-tab",
                shared + "defense-window-tab-shield-active-tab",
                shared + "defense-window-tab-battery-active-tab",
            };
            Texture[] normal = normalPaths.Select(Assets.GetTexture).ToArray();
            Texture[] active = activePaths.Select(Assets.GetTexture).ToArray();
            List<DefenseWindowTab> actions = new List<DefenseWindowTab>();
            void Render(DefenseWindowTab selected)
            {
                view.Render(
                    new DefenseWindowRenderData(
                        10,
                        10,
                        active[0],
                        "Test",
                        selected,
                        selected.ToString(),
                        string.Empty,
                        DefenseWindowRenderData
                            .OrderedTabs.Select(tab => new DefenseWindowTabRenderData(
                                tab,
                                tab == selected ? active[(int)tab] : normal[(int)tab],
                                active[(int)tab]
                            ))
                            .ToArray(),
                        Array.Empty<StrategyUnitCardRenderData>()
                    )
                );
            }
            Render(DefenseWindowTab.Personnel);
            view.TabRequested += (_, tab) =>
            {
                actions.Add(tab);
                Render(tab);
            };
            yield return null;
            AssertHit(first);
            AssertHit(second);

            RepeatOverlappingClicks(first, second, 100);

            CollectionAssert.AreEqual(
                Enumerable
                    .Range(0, 100)
                    .SelectMany(_ =>
                        new[] { DefenseWindowTab.Personnel, DefenseWindowTab.Regiments }
                    ),
                actions
            );
        }

        [UnityTest]
        [Category("RequiresMedia")]
        public IEnumerator Process_MessageSelectionAndDeletionInOneFrame_PreservesActionOrder()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/StrategyView/MessagesWindow.prefab"
            );
            GameObject panel = Object.Instantiate(
                prefab.GetComponentInChildren<MessagesIndexPanelView>(true).gameObject,
                _root.transform
            );
            UILayout.SetSourcePosition((RectTransform)panel.transform, 10, 10);
            panel.SetActive(true);
            ContentBindings.Apply(panel, Assets);
            MessagesIndexPanelView view = panel.GetComponent<MessagesIndexPanelView>();
            view.Initialize(() => true, panel.transform);
            Texture texture = Assets.GetTexture(
                "Application/Strategy/UI/Windows/ui_strategyview_messages_window_select_all_button_up"
            );
            MessagesIndexPanelRenderData data = new MessagesIndexPanelRenderData(
                MessagesTab.All,
                "Messages",
                MessagesTabCatalog
                    .OrderedTabs.Select(tab => new MessagesTabRenderData(tab, texture, texture))
                    .ToArray(),
                Array.Empty<MessageWindowRowRenderData>()
            );
            view.Render(data);
            List<string> actions = new List<string>();
            view.SelectAllRequested += () =>
            {
                actions.Add("Select");
                view.Render(data);
            };
            view.RemoveSelectedRequested += () =>
            {
                actions.Add("Delete");
                view.Render(data);
            };
            Button select = FindButton(panel, "SelectAllButtonImage");
            Button delete = FindButton(panel, "RemoveSelectedButtonImage");
            yield return null;
            AssertHit(select);
            AssertHit(delete);

            for (int i = 0; i < 100; i++)
            {
                QueueMouse(Position(select), true);
                QueueMouse(Position(select), false);
                QueueMouse(Position(delete), true);
                QueueMouse(Position(delete), false);
            }
            ProcessFrame();

            CollectionAssert.AreEqual(
                Enumerable.Range(0, 100).SelectMany(_ => new[] { "Select", "Delete" }),
                actions
            );
        }

        [UnityTest]
        [Category("RequiresMedia")]
        public IEnumerator Process_PressedMessageButtonMovesWithinBounds_PreservesClick()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/StrategyView/MessagesWindow.prefab"
            );
            GameObject panel = Object.Instantiate(
                prefab.GetComponentInChildren<MessagesIndexPanelView>(true).gameObject,
                _root.transform
            );
            UILayout.SetSourcePosition((RectTransform)panel.transform, 10, 10);
            panel.SetActive(true);
            ContentBindings.Apply(panel, Assets);
            MessagesIndexPanelView view = panel.GetComponent<MessagesIndexPanelView>();
            view.Initialize(() => true, panel.transform);
            Texture texture = Assets.GetTexture(
                "Application/Strategy/UI/Windows/ui_strategyview_messages_window_select_all_button_up"
            );
            view.Render(
                new MessagesIndexPanelRenderData(
                    MessagesTab.All,
                    "Messages",
                    MessagesTabCatalog
                        .OrderedTabs.Select(tab => new MessagesTabRenderData(tab, texture, texture))
                        .ToArray(),
                    Array.Empty<MessageWindowRowRenderData>()
                )
            );
            int clicks = 0;
            view.SelectAllRequested += () => clicks++;
            Button select = FindButton(panel, "SelectAllButtonImage");
            QueuedMouseTestPointer parentDrag = _root.AddComponent<QueuedMouseTestPointer>();
            _events.pixelDragThreshold = 1;
            yield return null;
            AssertHit(select);
            Vector2 heldPosition = Position(select) + Vector2.right * 2;

            QueueMouse(Position(select), true);
            ProcessFrame();
            QueueMouse(heldPosition, true);
            ProcessFrame();
            QueueMouse(heldPosition, false);
            ProcessFrame();

            Assert.AreEqual(1, clicks);
            Assert.AreEqual(0, parentDrag.Drags);
        }

        [UnityTest]
        public IEnumerator Process_OrdinaryClick_InvokesButtonOnce()
        {
            Button button = CreateButton("Button", 30);
            int clicks = 0;
            button.onClick.AddListener(() => clicks++);
            yield return null;

            QueueMouse(Position(button), true);
            ProcessFrame();
            QueueMouse(Position(button), false);
            ProcessFrame();

            Assert.AreEqual(1, clicks);
        }

        [UnityTest]
        public IEnumerator Process_ReleaseOverAnotherButton_DoesNotClickEitherButton()
        {
            Button first = CreateButton("First", 30);
            Button second = CreateButton("Second", 160);
            int clicks = 0;
            first.onClick.AddListener(() => clicks++);
            second.onClick.AddListener(() => clicks++);
            yield return null;

            QueueMouse(Position(first), true);
            ProcessFrame();
            QueueMouse(Position(second), false);
            ProcessFrame();

            Assert.AreEqual(0, clicks);
        }

        [UnityTest]
        public IEnumerator Process_QueuedDragAcrossButtons_EndsWithOneDrop()
        {
            Button first = CreateButton("First", 30);
            Button second = CreateButton("Second", 160);
            QueuedMouseTestPointer source = first.gameObject.AddComponent<QueuedMouseTestPointer>();
            QueuedMouseTestPointer target =
                second.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            QueueMouse(Position(first), true);
            QueueMouse(Position(second), true);
            QueueMouse(Position(second), false);
            ProcessFrame();

            Assert.AreEqual(1, source.DragStarts);
            Assert.AreEqual(1, source.DragEnds);
            Assert.AreEqual(1, target.Drops);
            Assert.IsNotNull(source.DragEndTarget);
            Assert.IsEmpty(source.ClickCounts);
        }

        [UnityTest]
        public IEnumerator Process_ImmediateDragWithinOneFrame_PreservesFirstMoveAndDrop()
        {
            Button first = CreateButton("First", 30);
            Button second = CreateButton("Second", 160);
            var source = first.gameObject.AddComponent<QueuedMouseTestPointer>();
            source.StartImmediately = true;
            var target = second.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            Vector2 origin = Position(first);
            Vector2 initial = origin + Vector2.right;
            Vector2 release = Position(second);
            QueueMouse(origin, true);
            QueueMouse(initial, true);
            QueueMouse(origin + Vector2.right * 10, true);
            QueueMouse(release, true);
            QueueMouse(release, false);
            ProcessFrame();

            Assert.AreEqual(initial, source.DragOrigin);
            Assert.AreEqual(3, source.Drags);
            Assert.AreEqual(1, source.DragEnds);
            Assert.AreEqual(1, target.Drops);
        }

        [UnityTest]
        [Category("RequiresMedia")]
        public IEnumerator Process_ManufacturingDragWithinOneFrame_PreservesFirstMoveAndDrop()
        {
            Button first = CreateButton("First", 30);
            Button second = CreateButton("Second", 160);
            var target = second.gameObject.AddComponent<QueuedMouseTestPointer>();
            var template = AssetDatabase
                .LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/StrategyView/FacilityWindow.prefab")
                .GetComponentInChildren<ManufacturingLaneCardView>(true);
            var card = Object.Instantiate(template, first.transform, false);
            card.gameObject.SetActive(true);
            var rect = (RectTransform)card.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * 0.5f;
            var hit = (RectTransform)card.transform.Find("HitAreaImage");
            rect.anchoredPosition = -(Vector2)
                rect.InverseTransformPoint(hit.TransformPoint(hit.rect.center));
            List<Vector2> moves = new();
            card.Dragged += (_, data) => moves.Add(data.position);
            int ends = 0;
            card.DragEnded += (_, _) => ends++;
            yield return null;

            Vector2 origin = Position(first);
            Vector2 initial = origin + Vector2.right;
            Vector2 release = Position(second);
            QueueMouse(origin, true);
            QueueMouse(initial, true);
            QueueMouse(origin + Vector2.right * 10, true);
            QueueMouse(release, true);
            QueueMouse(release, false);
            ProcessFrame();

            Assert.AreEqual(1, ends);
            Assert.AreEqual(1, target.Drops);
            var surface = (RectTransform)new GameObject("Surface", typeof(RectTransform)).transform;
            surface.SetParent(_root.transform, false);
            surface.sizeDelta = new Vector2(400, 400);
            surface.position = origin;
            surface.localScale = Vector3.one * 3f;

            Vector2Int Project(Vector2 point)
            {
                Assert.IsTrue(
                    UILayout.TryGetSourcePosition(surface, point, null, out Vector2Int result)
                );
                return result;
            }

            Vector2Int press = Project(origin);
            Assert.AreEqual(press, Project(initial));
            Vector2Int firstMove = moves.Select(Project).First(point => point != press);
            Assert.AreEqual(Project(origin + Vector2.right * 10), firstMove);
            Assert.Greater(Math.Abs(Project(release).x - firstMove.x), 3);
            Assert.AreEqual(release, moves.Last());
        }

        [UnityTest]
        public IEnumerator Process_FocusLostDuringDrag_ClearsDestinationBeforeEndDrag()
        {
            Button first = CreateButton("First", 30);
            Button second = CreateButton("Second", 160);
            QueuedMouseTestPointer source = first.gameObject.AddComponent<QueuedMouseTestPointer>();
            QueuedMouseTestPointer target =
                second.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            QueueMouse(Position(first), true);
            QueueMouse(Position(second), true);
            ProcessFrame();
            Assert.AreEqual(1, source.DragStarts);
            _events.SetFocus(false);
            QueueMouse(Position(second), false);
            ProcessFrame();
            _events.SetFocus(true);
            ProcessFrame();

            Assert.AreEqual(1, source.DragEnds);
            Assert.IsNull(source.DragEndTarget);
            Assert.AreEqual(0, target.Drops);
        }

        [UnityTest]
        public IEnumerator Process_QuickClicksWithinOneFrame_PreservesDoubleClickCount()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            double start = _inputFixture.currentTime;
            QueueMouse(Position(button), true, start);
            QueueMouse(Position(button), false, start + 0.01);
            QueueMouse(Position(button), true, start + 0.1);
            QueueMouse(Position(button), false, start + 0.11);
            _inputFixture.currentTime = start + 0.2;
            ProcessFrame();

            CollectionAssert.AreEqual(new[] { 1, 2 }, pointer.ClickCounts);
        }

        [UnityTest]
        public IEnumerator Process_SlowClicksDeliveredWithinOneFrame_RemainSingleClicks()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            double start = _inputFixture.currentTime;
            QueueMouse(Position(button), true, start);
            QueueMouse(Position(button), false, start + 0.01);
            QueueMouse(Position(button), true, start + 0.5);
            QueueMouse(Position(button), false, start + 0.51);
            _inputFixture.currentTime = start + 0.6;
            ProcessFrame();

            CollectionAssert.AreEqual(new[] { 1, 1 }, pointer.ClickCounts);
        }

        [UnityTest]
        public IEnumerator Process_RightAndMiddleClicks_PreservesButtonIdentity()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            QueueButtons(Position(button), 2);
            QueueButtons(Position(button), 0);
            QueueButtons(Position(button), 4);
            QueueButtons(Position(button), 0);
            ProcessFrame();

            CollectionAssert.AreEqual(
                new[] { PointerEventData.InputButton.Right, PointerEventData.InputButton.Middle },
                pointer.ClickButtons
            );
        }

        [UnityTest]
        public IEnumerator Process_FocusLostAfterPress_CancelsClick()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            QueueMouse(Position(button), true);
            ProcessFrame();
            _events.SetFocus(false);
            QueueMouse(Position(button), false);
            ProcessFrame();
            _events.SetFocus(true);
            ProcessFrame();

            Assert.IsEmpty(pointer.ClickCounts);
            Assert.AreEqual(1, pointer.Releases);
        }

        [UnityTest]
        public IEnumerator Process_DeviceResetAfterPress_CancelsClickAndAcceptsNextClick()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            QueueMouse(Position(button), true);
            ProcessFrame();
            InputSystem.ResetDevice(_mouse);
            ProcessFrame();
            Assert.IsEmpty(pointer.ClickCounts);
            Assert.AreEqual(1, pointer.Releases);

            QueueMouse(Position(button), true);
            QueueMouse(Position(button), false);
            ProcessFrame();

            CollectionAssert.AreEqual(new[] { 1 }, pointer.ClickCounts);
        }

        [UnityTest]
        public IEnumerator Process_DisabledModule_DiscardsPendingClicks()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            QueueMouse(Position(button), true);
            QueueMouse(Position(button), false);
            InputSystem.Update();
            _events.GetComponent<QueuedMouseInputModule>().enabled = false;
            ProcessFrame();
            _events.GetComponent<QueuedMouseInputModule>().enabled = true;
            ProcessFrame();

            Assert.IsEmpty(pointer.ClickCounts);
        }

        [UnityTest]
        public IEnumerator Process_ClickDisablesModule_DiscardsRemainingClicks()
        {
            Button first = CreateButton("First", 30);
            Button second = CreateButton("Second", 160);
            int firstClicks = 0;
            int secondClicks = 0;
            first.onClick.AddListener(() =>
            {
                firstClicks++;
                _events.GetComponent<QueuedMouseInputModule>().enabled = false;
            });
            second.onClick.AddListener(() => secondClicks++);
            yield return null;

            QueueMouse(Position(first), true);
            QueueMouse(Position(first), false);
            QueueMouse(Position(second), true);
            QueueMouse(Position(second), false);
            ProcessFrame();

            Assert.AreEqual(1, firstClicks);
            Assert.AreEqual(0, secondClicks);
        }

        [UnityTest]
        public IEnumerator Process_ClickStartsMovie_DiscardsLaterClicksInSameFrame()
        {
            CutsceneManager movies = _root.AddComponent<CutsceneManager>();
            movies.Initialize(CutscenePlayerFixture.Create(_root.transform));
            VideoClip clip = AssetDatabase.LoadAssetAtPath<VideoClip>(
                "Assets/Tests/EditMode/UnitTests/UI/SceneUI/Cutscenes/CutsceneTestClip.webm"
            );
            Button credits = CreateButton("Credits", 30);
            Button settings = CreateButton("Settings", 160);
            int starts = 0;
            int changes = 0;
            credits.onClick.AddListener(() => movies.Play(clip, null));
            movies.PlaybackStarting += () => starts++;
            settings.onClick.AddListener(() => changes++);
            yield return null;

            // A long frame can collect a double click and another menu action before dispatch.
            QueueMouse(Position(credits), true);
            QueueMouse(Position(credits), false);
            QueueMouse(Position(credits), true);
            QueueMouse(Position(credits), false);
            QueueMouse(Position(settings), true);
            QueueMouse(Position(settings), false);
            ProcessFrame();

            Assert.AreEqual(1, starts);
            Assert.AreEqual(0, changes);
            movies.Play((VideoClip)null, null);
            ProcessFrame();
            Assert.AreEqual(0, changes);
            QueueMouse(Position(settings), true);
            QueueMouse(Position(settings), false);
            ProcessFrame();
            Assert.AreEqual(1, changes);
        }

        [UnityTest]
        public IEnumerator Process_ClickResetsMouse_DiscardsRemainingClicks()
        {
            Button first = CreateButton("First", 30);
            Button second = CreateButton("Second", 160);
            int secondClicks = 0;
            first.onClick.AddListener(() => InputSystem.ResetDevice(_mouse));
            second.onClick.AddListener(() => secondClicks++);
            yield return null;

            QueueMouse(Position(first), true);
            QueueMouse(Position(first), false);
            QueueMouse(Position(second), true);
            QueueMouse(Position(second), false);
            ProcessFrame();

            Assert.AreEqual(0, secondClicks);
        }

        [UnityTest]
        public IEnumerator Process_WheelShortcut_LeavesOnlyUnassignedMotionForTheList()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            InputSystem.AddDevice<Keyboard>();
            var manager = _root.AddComponent<InputManager>();
            InputActionMap strategy = manager.Asset.FindActionMap("Strategy", true);
            InputAction page = strategy.FindAction("ScrollPageDown", true);
            page.ApplyBindingOverride(0, "<Mouse>/scroll/up");
            int pages = 0;
            manager.ShortcutInput += (action, control, complete) =>
            {
                if (action == page)
                {
                    if (complete)
                        pages++;
                    UIInputFocus.ConsumeShortcut(control);
                }
            };
            strategy.Enable();
            Scroll(0.5f);
            Scroll(0.5f);
            Scroll(1);
            Assert.AreEqual(2, pages);
            Assert.IsEmpty(pointer.Scrolls);

            page.RemoveAllBindingOverrides();
            Scroll(1);
            Assert.AreEqual(2, pages);
            CollectionAssert.AreEqual(new[] { Vector2.up }, pointer.Scrolls);

            void Scroll(float delta)
            {
                _legacyInput.Scroll = Vector2.up * delta;
                InputSystem.QueueStateEvent(
                    _mouse,
                    new InputSystemMouseState
                    {
                        position = Position(button),
                        scroll = _legacyInput.Scroll,
                    }
                );
                ProcessFrame();
            }
        }

        [UnityTest]
        public IEnumerator Process_PauseShortcut_DoesNotAlsoSubmitSelectedRow()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;
            _events.SetSelectedGameObject(button.gameObject);

            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var manager = _root.AddComponent<InputManager>();
            InputActionMap strategy = manager.Asset.FindActionMap("Strategy", true);
            InputAction pause = strategy.FindAction("PauseGame", true);
            int pauses = 0;
            manager.ShortcutInput += (action, control, _) =>
            {
                if (action == pause)
                {
                    pauses++;
                    UIInputFocus.ConsumeShortcut(control);
                }
            };
            strategy.Enable();
            _legacyInput.Submit = true;
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                    InputSystem.RemoveDevice(_mouse);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                ProcessFrame();
                Assert.AreEqual(pass + 1, pauses);
                Assert.AreEqual(pass, pointer.Submits);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
                ProcessFrame();
                Assert.AreEqual(pass + 1, pointer.Submits);
            }
        }

        [UnityTest]
        public IEnumerator Process_HeldShortcut_DoesNotMoveSelectionUntilAnotherPress()
        {
            Button start = CreateButton("Start", 30);
            Button next = CreateButton("Next", 90);
            start.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnDown = next,
            };
            yield return null;
            _events.SetSelectedGameObject(start.gameObject);
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.DownArrow));
            InputSystem.Update();
            UIInputFocus.ConsumeShortcut(keyboard.downArrowKey);
            _legacyInput.Vertical = -1;
            _events.ProcessFrame();
            Assert.AreSame(start.gameObject, _events.currentSelectedGameObject);
            ProcessFrame();
            Assert.AreSame(start.gameObject, _events.currentSelectedGameObject);

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.DownArrow));
            ProcessFrame();
            Assert.AreSame(next.gameObject, _events.currentSelectedGameObject);
        }

        [UnityTest]
        public IEnumerator Process_MultipleMouseEvents_DispatchesKeyboardSubmitOnce()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;
            _events.SetSelectedGameObject(button.gameObject);

            for (int i = 0; i < 10; i++)
            {
                QueueMouse(Position(button), true);
                QueueMouse(Position(button), false);
            }
            _legacyInput.Submit = true;
            ProcessFrame();

            Assert.AreEqual(1, pointer.Submits);
            Assert.AreEqual(1, pointer.SelectedUpdates);
            Assert.AreEqual(10, pointer.ClickCounts.Count);
        }

        [UnityTest]
        public IEnumerator Process_MultipleMouseEvents_DispatchesScrollOnce()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            QueueMouse(Position(button), true);
            QueueMouse(Position(button), false);
            _legacyInput.Scroll = Vector2.up;
            ProcessFrame();

            CollectionAssert.AreEqual(new[] { Vector2.up }, pointer.Scrolls);
        }

        [UnityTest]
        public IEnumerator Process_PartialMouseUpdates_PreservesHeldButtonAndPosition()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;

            InputSystem.QueueDeltaStateEvent(_mouse.position, Position(button));
            InputSystem.QueueDeltaStateEvent(_mouse.leftButton, (byte)1);
            InputSystem.QueueDeltaStateEvent(_mouse.leftButton, (byte)0);
            ProcessFrame();

            CollectionAssert.AreEqual(new[] { 1 }, pointer.ClickCounts);
        }

        [UnityTest]
        public IEnumerator Process_HighFrequencyHeldMovement_DispatchesOneDragPerFrame()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestPointer pointer =
                button.gameObject.AddComponent<QueuedMouseTestPointer>();
            yield return null;
            Vector2 origin = Position(button);
            QueueMouse(origin, true);
            ProcessFrame();

            for (int i = 1; i <= 1000; i++)
                QueueMouse(origin + Vector2.right * (i % 40 + 10), true);
            ProcessFrame();

            Assert.AreEqual(1, pointer.DragStarts);
            Assert.AreEqual(1, pointer.Drags);
        }

        [UnityTest]
        public IEnumerator Process_PenThenMouse_PreservesClicksAcrossInputSources()
        {
            Button button = CreateButton("Button", 30);
            int clicks = 0;
            button.onClick.AddListener(() => clicks++);
            yield return null;
            InputSystem.AddDevice<Pen>();

            _legacyInput.Position = Position(button);
            _legacyInput.Down = true;
            ProcessFrame();
            _legacyInput.Up = true;
            ProcessFrame();
            Assert.AreEqual(1, clicks);

            QueueMouse(Position(button), true);
            QueueMouse(Position(button), false);
            ProcessFrame();

            Assert.AreEqual(2, clicks);
        }

        [UnityTest]
        public IEnumerator Process_NoInputSystemMouse_PreservesLegacyClicks()
        {
            Button button = CreateButton("Button", 30);
            int clicks = 0;
            button.onClick.AddListener(() => clicks++);
            yield return null;
            InputSystem.RemoveDevice(_mouse);

            _legacyInput.Position = Position(button);
            _legacyInput.Down = true;
            ProcessFrame();
            _legacyInput.Up = true;
            ProcessFrame();

            Assert.AreEqual(1, clicks);
        }

        [UnityTest]
        public IEnumerator Process_QueuedClick_RestoresExistingInputOverride()
        {
            Button button = CreateButton("Button", 30);
            yield return null;

            QueueMouse(Position(button), true);
            QueueMouse(Position(button), false);
            ProcessFrame();

            Assert.AreSame(
                _legacyInput,
                _events.GetComponent<QueuedMouseInputModule>().inputOverride
            );
        }

        [UnityTest]
        public IEnumerator Process_ClickCallback_ReceivesExistingInputOverride()
        {
            Button button = CreateButton("Button", 30);
            BaseInput observedInput = null;
            button.onClick.AddListener(() =>
                observedInput = _events.GetComponent<QueuedMouseInputModule>().inputOverride
            );
            yield return null;

            QueueMouse(Position(button), true);
            QueueMouse(Position(button), false);
            ProcessFrame();

            Assert.AreSame(_legacyInput, observedInput);
        }

        [UnityTest]
        public IEnumerator Process_RaycastFailure_RestoresExistingInputOverride()
        {
            Button button = CreateButton("Button", 30);
            QueuedMouseTestRaycastFilter filter =
                button.gameObject.AddComponent<QueuedMouseTestRaycastFilter>();
            yield return null;
            filter.ThrowOnRaycast = true;
            QueueMouse(Position(button), true);

            Assert.Throws<InvalidOperationException>(() => ProcessFrame());

            Assert.AreSame(
                _legacyInput,
                _events.GetComponent<QueuedMouseInputModule>().inputOverride
            );
        }

        [UnityTest]
        public IEnumerator OnEnable_ReenabledModule_ReusesRequiredSnapshotInput()
        {
            QueuedMouseInputModule module = _events.GetComponent<QueuedMouseInputModule>();
            MouseSnapshotInput initial = _events.GetComponent<MouseSnapshotInput>();
            yield return null;

            for (int i = 0; i < 3; i++)
            {
                module.enabled = false;
                module.enabled = true;
                ProcessFrame();
            }

            CollectionAssert.AreEqual(
                new[] { initial },
                _events.GetComponents<MouseSnapshotInput>()
            );
        }

        [UnityTest]
        [Category("RequiresMedia")]
        public IEnumerator Process_ChatOverlappingPanel_OpensInput()
        {
            Button otherPanel = CreateButton("Other panel", 0);
            RectTransform panelRect = (RectTransform)otherPanel.transform;
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
            GameChatView view = CreateChat();
            MenuChatPanelView panel = _chatRoot.GetComponentInChildren<MenuChatPanelView>(true);
            view.ToggleMinimized();
            Button header = FindButton(_chatRoot, "ChatHeader");
            yield return null;
            ProcessFrame();
            AssertHit(header);
            QueueMouse(Position(header), true);
            ProcessFrame();
            QueueMouse(Position(header), false);
            ProcessFrame();
            yield return null;

            Assert.IsTrue(panel.MessageInput.gameObject.activeInHierarchy);
            Assert.IsTrue(panel.MessageInput.isFocused);
        }

        [UnityTest]
        [Category("RequiresMedia")]
        public IEnumerator Process_CollapsedChatDrag_MovesWithoutOpening()
        {
            GameChatView view = CreateChat();
            MenuChatPanelView panel = _chatRoot.GetComponentInChildren<MenuChatPanelView>(true);
            view.ToggleMinimized();
            Button header = FindButton(_chatRoot, "ChatHeader");
            yield return null;
            ProcessFrame();
            Vector2 position = Position(header);
            Vector2 before = ((RectTransform)panel.transform).anchoredPosition;
            QueueMouse(position, true);
            ProcessFrame();
            QueueMouse(position + new Vector2(100, -50), true);
            ProcessFrame();
            QueueMouse(position + new Vector2(150, -75), true);
            ProcessFrame();
            QueueMouse(position + new Vector2(150, -75), false);
            ProcessFrame();
            yield return null;

            Assert.IsFalse(panel.MessageInput.gameObject.activeInHierarchy);
            Assert.AreNotEqual(before, ((RectTransform)panel.transform).anchoredPosition);
        }

        [UnityTest]
        [Category("RequiresMedia")]
        public IEnumerator Process_ExpandedChatDoubleClick_CollapsesChat()
        {
            GameChatView view = CreateChat();
            MenuChatPanelView panel = _chatRoot.GetComponentInChildren<MenuChatPanelView>(true);
            view.FocusInput();
            yield return null;
            Button header = FindButton(_chatRoot, "ChatHeader");
            yield return null;
            ProcessFrame();
            Vector2 position = Position(header);
            for (int i = 0; i < 2; i++)
            {
                QueueMouse(position, true);
                ProcessFrame();
                QueueMouse(position, false);
                ProcessFrame();
            }
            yield return null;

            Assert.IsFalse(panel.MessageInput.gameObject.activeInHierarchy);
        }

        [UnityTest]
        [Category("RequiresMedia")]
        public IEnumerator Process_ChatCornerResize_ReflowsConversation()
        {
            CreateChat();
            MenuChatPanelView panel = _chatRoot.GetComponentInChildren<MenuChatPanelView>(true);
            UIResizeHandle grip = _chatRoot.GetComponentInChildren<UIResizeHandle>();
            yield return null;
            ProcessFrame();
            RectTransform rect = (RectTransform)grip.transform;
            Vector3 start = rect.TransformPoint(rect.rect.center);
            Vector3 delta = _chatRoot.transform.TransformVector(80, -60, 0);
            QueueMouse(RectTransformUtility.WorldToScreenPoint(null, start), true);
            ProcessFrame();
            QueueMouse(RectTransformUtility.WorldToScreenPoint(null, start + delta), true);
            ProcessFrame();
            QueueMouse(RectTransformUtility.WorldToScreenPoint(null, start + delta), false);
            ProcessFrame();
            yield return null;

            Assert.That(((RectTransform)panel.transform).rect.width, Is.EqualTo(480).Within(0.01f));
            Assert.That(
                ((RectTransform)panel.transform).rect.height,
                Is.EqualTo(292).Within(0.01f)
            );
            Assert.That(panel.ScrollArea.ViewportWidth, Is.EqualTo(437).Within(0.01f));
        }

        /// <summary>
        /// Instantiates the authored chat overlay with a local submission handler.
        /// </summary>
        /// <returns>The initialized conversation view.</returns>
        private GameChatView CreateChat()
        {
            _chatRoot = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Prefabs/UI/Common/GameChat.prefab"
                )
            );
            GameChatView view = _chatRoot.GetComponent<GameChatView>();
            view.Initialize(new FactionTheme(), _ => Task.FromResult(true), new CancelStack());
            return view;
        }

        /// <summary>
        /// Creates a raycastable button beneath the test canvas.
        /// </summary>
        /// <param name="name">The object name.</param>
        /// <param name="x">The horizontal position in source coordinates.</param>
        /// <returns>The button receiving routed pointer events.</returns>
        private Button CreateButton(string name, int x)
        {
            GameObject button = new GameObject(
                name,
                typeof(RectTransform),
                typeof(Image),
                typeof(Button)
            );
            button.transform.SetParent(_root.transform, false);
            UILayout.SetSourceRect((RectTransform)button.transform, x, 30, 100, 40);
            return button.GetComponent<Button>();
        }

        /// <summary>
        /// Instantiates an authored strategy window and binds its content.
        /// </summary>
        /// <param name="name">The prefab name.</param>
        /// <returns>The active window instance.</returns>
        private GameObject Instantiate(string name)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Assets/Prefabs/UI/StrategyView/{name}.prefab"
            );
            GameObject window = Object.Instantiate(prefab, _root.transform);
            window.SetActive(true);
            ContentBindings.Apply(window, Assets);
            return window;
        }

        /// <summary>
        /// Alternates buttons while sharing one frame between release and the next press.
        /// </summary>
        /// <param name="first">The first button.</param>
        /// <param name="second">The second button.</param>
        /// <param name="count">The number of click pairs.</param>
        private void RepeatOverlappingClicks(Button first, Button second, int count)
        {
            for (int i = 0; i < count; i++)
            {
                QueueMouse(Position(first), true);
                ProcessFrame();
                QueueMouse(Position(first), false);
                QueueMouse(Position(second), true);
                ProcessFrame();
                QueueMouse(Position(second), false);
                ProcessFrame();
            }
        }

        /// <summary>
        /// Queues a primary-button sample through the input system.
        /// </summary>
        /// <param name="position">The mouse position in screen pixels.</param>
        /// <param name="held">Whether the primary button is held.</param>
        /// <param name="time">The event time, or negative to use the input runtime clock.</param>
        private void QueueMouse(Vector2 position, bool held, double time = -1)
        {
            QueueButtons(position, held ? (ushort)1 : (ushort)0, time);
        }

        /// <summary>
        /// Queues mouse state and exposes the equivalent frame-polled primary-button edges.
        /// </summary>
        /// <param name="position">The mouse position in screen pixels.</param>
        /// <param name="buttons">The held mouse button mask.</param>
        /// <param name="time">The event time, or negative to use the input runtime clock.</param>
        private void QueueButtons(Vector2 position, ushort buttons, double time = -1)
        {
            _legacyInput.Down |= (_buttons & 1) == 0 && (buttons & 1) != 0;
            _legacyInput.Up |= (_buttons & 1) != 0 && (buttons & 1) == 0;
            _legacyInput.Position = position;
            _buttons = buttons;
            InputSystem.QueueStateEvent(
                _mouse,
                new InputSystemMouseState { position = position, buttons = buttons },
                time
            );
        }

        /// <summary>
        /// Processes native input samples and one complete event-system frame.
        /// </summary>
        private void ProcessFrame()
        {
            InputSystem.Update();
            Canvas.ForceUpdateCanvases();
            _events.ProcessFrame();
            _legacyInput.Down = false;
            _legacyInput.Up = false;
        }

        /// <summary>
        /// Verifies that the button is the first click handler at its screen position.
        /// </summary>
        /// <param name="button">The expected click target.</param>
        private void AssertHit(Button button)
        {
            PointerEventData pointer = new PointerEventData(_events)
            {
                position = Position(button),
            };
            List<RaycastResult> hits = new List<RaycastResult>();
            _events.RaycastAll(pointer, hits);
            Assert.IsNotEmpty(hits, button.name);
            Assert.AreEqual(
                button.gameObject,
                ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject),
                $"Wrong raycast target for {button.name}: {hits[0].gameObject.name}"
            );
        }

        /// <summary>
        /// Finds the screen-space center of a button.
        /// </summary>
        /// <param name="button">The button to locate.</param>
        /// <returns>The center in screen pixels.</returns>
        private static Vector2 Position(Button button)
        {
            RectTransform rect = (RectTransform)button.transform;
            return RectTransformUtility.WorldToScreenPoint(
                null,
                rect.TransformPoint(rect.rect.center)
            );
        }

        /// <summary>
        /// Finds an authored button beneath a window.
        /// </summary>
        /// <param name="window">The window instance.</param>
        /// <param name="name">The button object name.</param>
        /// <returns>The unique matching button.</returns>
        private static Button FindButton(GameObject window, string name)
        {
            return window
                .GetComponentsInChildren<Button>(true)
                .Single(button => button.name == name);
        }
    }

    public sealed class QueuedMouseTestEventSystem : EventSystem
    {
        /// <summary>
        /// Leaves frame processing under explicit test control.
        /// </summary>
        protected override void Update() { }

        /// <summary>
        /// Runs one event-system update, including its active input module.
        /// </summary>
        public void ProcessFrame()
        {
            base.Update();
        }

        /// <summary>
        /// Sets application focus without depending on the editor window.
        /// </summary>
        /// <param name="focus">Whether pointer input may be processed.</param>
        public void SetFocus(bool focus)
        {
            base.OnApplicationFocus(focus);
        }
    }

    public sealed class QueuedMouseTestRaycastFilter : MonoBehaviour, ICanvasRaycastFilter
    {
        public bool ThrowOnRaycast;

        /// <summary>
        /// Allows the test target to fail while Unity builds pointer event data.
        /// </summary>
        /// <param name="screenPoint">The tested position in screen pixels.</param>
        /// <param name="eventCamera">The camera used for the pointer raycast.</param>
        /// <returns>True when the pointer hit is accepted.</returns>
        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        {
            if (ThrowOnRaycast)
                throw new InvalidOperationException("Raycast probe failure.");
            return true;
        }
    }

    public sealed class QueuedMouseTestInput : BaseInput
    {
        public Vector2 Position;
        public bool Down;
        public bool Up;
        public bool Submit;
        public float Vertical;
        public Vector2 Scroll;
        public override bool mousePresent => true;
        public override Vector2 mousePosition => Position;
        public override Vector2 mouseScrollDelta => Scroll;
        public override int touchCount => 0;

        /// <summary>
        /// Reports the primary press edge for the simulated frame.
        /// </summary>
        /// <param name="button">The mouse button index.</param>
        /// <returns>Whether the primary button was pressed.</returns>
        public override bool GetMouseButtonDown(int button) => button == 0 && Down;

        /// <summary>
        /// Reports the primary release edge for the simulated frame.
        /// </summary>
        /// <param name="button">The mouse button index.</param>
        /// <returns>Whether the primary button was released.</returns>
        public override bool GetMouseButtonUp(int button) => button == 0 && Up;

        /// <summary>
        /// Leaves held-button state to the queued input device.
        /// </summary>
        /// <param name="button">The mouse button index.</param>
        /// <returns>False for every frame-polled button.</returns>
        public override bool GetMouseButton(int button) => false;

        /// <summary>
        /// Supplies the simulated vertical axis for keyboard navigation tests.
        /// </summary>
        /// <param name="axisName">The requested axis.</param>
        /// <returns>The requested vertical value, or zero for another axis.</returns>
        public override float GetAxisRaw(string axisName) => axisName == "Vertical" ? Vertical : 0;

        /// <summary>
        /// Reports an explicitly requested keyboard submit.
        /// </summary>
        /// <param name="buttonName">The requested navigation button.</param>
        /// <returns>Whether Submit is requested for this frame.</returns>
        public override bool GetButtonDown(string buttonName) => Submit && buttonName == "Submit";
    }

    public sealed class QueuedMouseTestPointer
        : MonoBehaviour,
            IPointerClickHandler,
            IPointerUpHandler,
            IInitializePotentialDragHandler,
            IBeginDragHandler,
            IDragHandler,
            IEndDragHandler,
            IDropHandler,
            ISubmitHandler,
            IUpdateSelectedHandler,
            IScrollHandler
    {
        public readonly List<int> ClickCounts = new List<int>();
        public readonly List<PointerEventData.InputButton> ClickButtons =
            new List<PointerEventData.InputButton>();
        public readonly List<Vector2> Scrolls = new List<Vector2>();
        public int Releases;
        public bool StartImmediately;
        public Vector2 DragOrigin;
        public int DragStarts;
        public int Drags;
        public int DragEnds;
        public GameObject DragEndTarget;
        public int Drops;
        public int Submits;
        public int SelectedUpdates;

        /// <summary>
        /// Records routed click counts and button identities.
        /// </summary>
        /// <param name="eventData">The routed pointer event.</param>
        public void OnPointerClick(PointerEventData eventData)
        {
            ClickCounts.Add(eventData.clickCount);
            ClickButtons.Add(eventData.button);
        }

        /// <summary>
        /// Counts routed pointer releases.
        /// </summary>
        /// <param name="eventData">The routed pointer event.</param>
        public void OnPointerUp(PointerEventData eventData)
        {
            Releases++;
        }

        /// <summary>
        /// Models controls that begin dragging on the first movement.
        /// </summary>
        /// <param name="eventData">The potential drag.</param>
        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            if (StartImmediately)
                eventData.useDragThreshold = false;
        }

        /// <summary>
        /// Counts drag starts.
        /// </summary>
        /// <param name="eventData">The routed pointer event.</param>
        public void OnBeginDrag(PointerEventData eventData)
        {
            DragOrigin = eventData.position;
            DragStarts++;
        }

        /// <summary>
        /// Counts drag updates.
        /// </summary>
        /// <param name="eventData">The routed pointer event.</param>
        public void OnDrag(PointerEventData eventData)
        {
            Drags++;
        }

        /// <summary>
        /// Counts completed or canceled drags.
        /// </summary>
        /// <param name="eventData">The routed pointer event.</param>
        public void OnEndDrag(PointerEventData eventData)
        {
            DragEnds++;
            DragEndTarget = eventData.pointerCurrentRaycast.gameObject;
        }

        /// <summary>
        /// Counts drops received by this target.
        /// </summary>
        /// <param name="eventData">The routed pointer event.</param>
        public void OnDrop(PointerEventData eventData)
        {
            Drops++;
        }

        /// <summary>
        /// Counts keyboard submit events.
        /// </summary>
        /// <param name="eventData">The routed navigation event.</param>
        public void OnSubmit(BaseEventData eventData)
        {
            Submits++;
        }

        /// <summary>
        /// Counts updates of the selected control.
        /// </summary>
        /// <param name="eventData">The routed selection event.</param>
        public void OnUpdateSelected(BaseEventData eventData)
        {
            SelectedUpdates++;
        }

        /// <summary>
        /// Records scroll deltas received by this target.
        /// </summary>
        /// <param name="eventData">The routed scroll event.</param>
        public void OnScroll(PointerEventData eventData)
        {
            Scrolls.Add(eventData.scrollDelta);
        }
    }
}
