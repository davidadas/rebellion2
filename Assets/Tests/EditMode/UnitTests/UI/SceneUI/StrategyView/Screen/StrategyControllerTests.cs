using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Gameplay;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Screen
{
    [TestFixture]
    public sealed class StrategyControllerTests
    {
        private GameObject _gameObject;

        /// <summary>
        /// Destroys the test controller after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_gameObject);
        }

        [TestCase(Key.Delete, "<Keyboard>/delete")]
        [TestCase(Key.Backspace, "<Keyboard>/backspace")]
        [TestCase(Key.UpArrow, "<Keyboard>/upArrow")]
        [TestCase(Key.DownArrow, "<Keyboard>/downArrow")]
        [TestCase(Key.A, "<Keyboard>/a")]
        [Category("RequiresMedia")]
        public void QuickLoad_ReboundToMessageKey_OnlyRunsAfterClosingMessages(Key key, string path)
        {
            InputTestFixture fixture = new();
            fixture.Setup();
            try
            {
                _gameObject = UIComponentTestHelper.InstantiatePrefab(
                    "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab"
                );
                var manager = _gameObject.GetComponentInChildren<UIWindowManager>(true);
                var layer = _gameObject.GetComponentInChildren<StrategyWindowLayerView>(true);
                var controller = _gameObject.GetComponentInChildren<StrategyController>(true);
                var input = _gameObject.AddComponent<InputManager>();
                var app = _gameObject.AddComponent<AppInputController>();
                int loads = 0;
                app.Initialize(
                    input,
                    new CancelStack(),
                    null,
                    _ =>
                    {
                        loads++;
                        return Task.FromResult(true);
                    }
                );
                int commands = 0;
                MessagesWindowView view = null;
                UIWindow OpenMessages()
                {
                    var window = CreateMessagesWindow(manager, layer, out view);
                    view.MessageRemovalRequested += _ => commands++;
                    view.MessageSelectAllRequested += _ => commands++;
                    view.MessageNextRequested += _ => commands++;
                    view.MessagePreviousRequested += _ => commands++;
                    return window;
                }
                UIWindow window = OpenMessages();
                WireShortcuts(controller, input, app);
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                InputAction load = input.Asset.FindAction("Global/QuickLoad", true);
                if (key == Key.A)
                {
                    load.ApplyBindingOverride(0, string.Empty);
                    int chord = load.bindings.IndexOf(binding => binding.name == "PrimaryChord");
                    load.ApplyBindingOverride(chord + 1, path);
                    load.ApplyBindingOverride(chord + 2, "<Keyboard>/ctrl");
                }
                else
                    load.ApplyBindingOverride(0, path);
                input.LoadBindingOverrides(input.SaveBindingOverrides());
                KeyboardState state =
                    key == Key.A ? new KeyboardState(Key.LeftCtrl, key) : new KeyboardState(key);
                InputSystem.QueueStateEvent(keyboard, state);
                InputSystem.Update();
                UIComponentTestHelper.InvokeLifecycle(view, "Update");
                Assert.AreEqual(1, commands);
                Assert.Zero(loads);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                manager.DestroyWindow(window);
                InputSystem.QueueStateEvent(keyboard, state);
                InputSystem.Update();
                Assert.AreEqual(1, loads);
                OpenMessages();
                UIComponentTestHelper.InvokeLifecycle(view, "Update");
                Assert.AreEqual(1, commands, "The newly focused list must not reuse the shortcut.");
            }
            finally
            {
                Object.DestroyImmediate(_gameObject);
                fixture.TearDown();
            }
        }

        [ExecuteAlways]
        private sealed class ShortcutEventSystem : EventSystem { }

        [TestCase(Key.Enter)]
        [TestCase(Key.NumpadEnter)]
        [Category("RequiresMedia")]
        public void QuickLoad_ReboundToEnter_LeavesSubmitToTheFocusedRow(Key key)
        {
            InputTestFixture fixture = new();
            fixture.Setup();
            EventSystem previous = EventSystem.current;
            try
            {
                _gameObject = UIComponentTestHelper.InstantiatePrefab(
                    "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab"
                );
                var manager = _gameObject.GetComponentInChildren<UIWindowManager>(true);
                var layer = _gameObject.GetComponentInChildren<StrategyWindowLayerView>(true);
                var screen = _gameObject.GetComponentInChildren<StrategyController>(true);
                var input = _gameObject.AddComponent<InputManager>();
                var app = _gameObject.AddComponent<AppInputController>();
                var events = _gameObject.AddComponent<ShortcutEventSystem>();
                EventSystem.current = events;
                int loads = 0;
                app.Initialize(
                    input,
                    new CancelStack(),
                    null,
                    _ =>
                    {
                        loads++;
                        return Task.FromResult(true);
                    }
                );
                WireShortcuts(screen, input, app);
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var load = input.Asset.FindAction("Global/QuickLoad", true);
                load.ApplyBindingOverride(0, $"<Keyboard>/{keyboard[key].name}");
                input.LoadBindingOverrides(input.SaveBindingOverrides());

                CreateMessagesWindow(manager, layer, out var view);
                var template = view.GetComponentInChildren<MessageWindowRowView>(true);
                var row = Object.Instantiate(template, view.transform);
                row.gameObject.SetActive(true);
                row.FocusForNavigation();
                fixture.Press(keyboard[key]);
                Assert.Zero(loads);
                Assert.IsFalse(UIInputFocus.ConsumedSubmitOrCancel);

                fixture.Release(keyboard[key]);
                events.SetSelectedGameObject(null);
                fixture.Press(keyboard[key]);
                Assert.AreEqual(1, loads);
            }
            finally
            {
                Object.DestroyImmediate(_gameObject);
                if (previous != null)
                    EventSystem.current = previous;
                fixture.TearDown();
            }
        }

        [TestCase("NavigateUp", Key.K, 1)]
        [TestCase("NavigateDown", Key.K, -1)]
        [TestCase("NavigateUp", Key.DownArrow, 1)]
        [TestCase("NavigateDown", Key.UpArrow, -1)]
        [Category("RequiresMedia")]
        public void NavigateMessages_ReboundKey_MovesOnceInTheRequestedDirection(
            string command,
            Key key,
            int expected
        )
        {
            InputTestFixture fixture = new();
            fixture.Setup();
            try
            {
                _gameObject = UIComponentTestHelper.InstantiatePrefab(
                    "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab"
                );
                var manager = _gameObject.GetComponentInChildren<UIWindowManager>(true);
                var layer = _gameObject.GetComponentInChildren<StrategyWindowLayerView>(true);
                var controller = _gameObject.GetComponentInChildren<StrategyController>(true);
                var input = _gameObject.AddComponent<InputManager>();
                var app = _gameObject.AddComponent<AppInputController>();
                app.Initialize(input, new CancelStack(), null);
                CreateMessagesWindow(manager, layer, out MessagesWindowView view);
                int moves = 0;
                view.MessageNextRequested += _ => moves++;
                view.MessagePreviousRequested += _ => moves--;
                WireShortcuts(controller, input, app);
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                var action = input.Asset.FindAction($"Strategy/{command}", true);
                action.ApplyBindingOverride(0, $"<Keyboard>/{keyboard[key].name}");
                input.LoadBindingOverrides(input.SaveBindingOverrides());
                fixture.Press(keyboard[key]);
                UIComponentTestHelper.InvokeLifecycle(view, "Update");
                Assert.AreEqual(expected, moves);
            }
            finally
            {
                Object.DestroyImmediate(_gameObject);
                fixture.TearDown();
            }
        }

        [TestCase(Key.B)]
        [TestCase(Key.T)]
        [TestCase(Key.F)]
        public void AdvisorShortcut_WhileChoosingDestination_PreservesPendingOrder(Key key)
        {
            InputTestFixture fixture = new();
            fixture.Setup();
            try
            {
                _gameObject = new GameObject("StrategyControllerTest");
                var screen = _gameObject.AddComponent<StrategyController>();
                var input = _gameObject.AddComponent<InputManager>();
                var app = _gameObject.AddComponent<AppInputController>();
                var windows = _gameObject.AddComponent<UIWindowManager>();
                var targeting = new TargetingController();
                var faction = new Faction();
                var commands = new AdvisorCommandController(
                    () => faction,
                    targeting,
                    () => System.Array.Empty<GalaxyMapSector>(),
                    (_, _, _, _) => { }
                );
                var hud = new StrategyHudController(
                    () => faction,
                    () => new FactionTheme(),
                    _ => null,
                    _ => { },
                    TestPlayerRequests.RejectAll()
                );
                hud.Initialize(screen);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(StrategyController)
                    .GetField("strategyWindowManager", flags)
                    .SetValue(screen, windows);
                typeof(StrategyController)
                    .GetField("targetingController", flags)
                    .SetValue(screen, targeting);
                typeof(StrategyController)
                    .GetField("strategyHudController", flags)
                    .SetValue(screen, hud);
                typeof(StrategyController)
                    .GetField("advisorCommandController", flags)
                    .SetValue(screen, commands);
                InputSystem.settings.shortcutKeysConsumeInput = true;
                var keyboard = InputSystem.AddDevice<Keyboard>();
                WireShortcuts(screen, input, app);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftAlt, key));
                InputSystem.Update();
                TargetingRequest first = targeting.ActiveRequest;
                Assert.NotNull(first);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftAlt));
                InputSystem.Update();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftAlt, key));
                InputSystem.Update();
                Assert.AreSame(first, targeting.ActiveRequest);
            }
            finally
            {
                Object.DestroyImmediate(_gameObject);
                fixture.TearDown();
            }
        }

        [TestCase(Key.Enter, "<Keyboard>/enter")]
        [TestCase(Key.NumpadEnter, "<Keyboard>/numpadEnter")]
        public void WireStrategyInputActions_PauseReboundToSubmit_OnlyRunsOutsideSubmitContext(
            Key key,
            string path
        )
        {
            InputTestFixture fixture = new();
            fixture.Setup();
            try
            {
                _gameObject = new GameObject("StrategyControllerTest");
                var controller = _gameObject.AddComponent<StrategyController>();
                var input = _gameObject.AddComponent<InputManager>();
                var app = _gameObject.AddComponent<AppInputController>();
                app.Initialize(input, new CancelStack(), null);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                const string actionName = "Strategy/PauseGame";
                InputAction pause = input.Asset.FindAction(actionName, true);
                pause.ApplyBindingOverride(0, path);
                GameRoot game = TestGame.Create(TestConfig.Create());
                using GameSession session = new GameSession(game, TestGameData.Create(game.Config));
                GameManager manager = new GameManager(() => session.Game, session.Tick);
                manager.SetGameSpeed(TickSpeed.Fast);
                typeof(StrategyController)
                    .GetField("gameManager", flags)
                    .SetValue(controller, manager);
                WireShortcuts(controller, input, app);
                var targeting = new TargetingController();
                typeof(StrategyController)
                    .GetField("targetingController", flags)
                    .SetValue(controller, targeting);
                var commands = new AdvisorCommandController(
                    () => new Faction(),
                    targeting,
                    () => System.Array.Empty<GalaxyMapSector>(),
                    (_, _, _, _) => { }
                );
                commands.BeginConstruction(Rebellion.Game.Units.ManufacturingType.Ship, 0, 0);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                InputSystem.Update();
                Assert.AreEqual(TickSpeed.Fast, manager.GetGameSpeed());
                Assert.IsTrue(UIInputFocus.ConsumedSubmitOrCancel);
                Assert.IsTrue(
                    (bool)
                        typeof(StrategyController)
                            .GetField("submitRequested", flags)
                            .GetValue(controller)
                );
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                targeting.Cancel();
                app.PushContext(InputContext.Cutscene);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                InputSystem.Update();
                Assert.AreEqual(TickSpeed.Fast, manager.GetGameSpeed());
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                app.PopContext();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                InputSystem.Update();
                Assert.AreEqual(TickSpeed.Paused, manager.GetGameSpeed());
                Assert.IsFalse(UIInputFocus.WasPressed(keyboard[key]));
            }
            finally
            {
                Object.DestroyImmediate(_gameObject);
                fixture.TearDown();
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        [Category("RequiresMedia")]
        public void WireStrategyInputActions_Pause_RespectsPresetAndSession(
            bool original,
            bool replaceGame
        )
        {
            var fixture = new InputTestFixture();
            fixture.Setup();
            try
            {
                _gameObject = UIComponentTestHelper.InstantiatePrefab(
                    "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab"
                );
                var windows = _gameObject.GetComponentInChildren<UIWindowManager>(true);
                var layer = _gameObject.GetComponentInChildren<StrategyWindowLayerView>(true);
                var controller = _gameObject.GetComponentInChildren<StrategyController>(true);
                var input = _gameObject.AddComponent<InputManager>();
                var app = _gameObject.AddComponent<AppInputController>();
                app.Initialize(input, new CancelStack(), null);
                var host = new GameObject("Settings");
                host.transform.SetParent(_gameObject.transform);
                host.SetActive(false);
                var bootstrap = host.AddComponent<AppBootstrap>();
                var settings = new UserSettingsManager(null, new DisplayManager(), input);
                typeof(UserSettingsManager)
                    .GetProperty("Settings")
                    .SetValue(settings, new global::UserSettings());
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(AppBootstrap)
                    .GetField("_userSettingsManager", flags)
                    .SetValue(bootstrap, settings);
                using var bindings = new OptionsBindingSession(input);
                bindings.ApplyPreset(settings.Settings.Input, original);

                GameRoot game = TestGame.Create(TestConfig.Create());
                const string faction = "FNALL1";
                game.GetFactions().Add(new Faction { InstanceID = faction });
                game.Summary.PlayerFactionID = faction;
                game.SetFactionController(faction, "PLAYER1", PlayerControllerType.Human);
                using GameSession session = new GameSession(game, TestGameData.Create(game.Config));
                var manager = new GameManager(() => session.Game, session.Tick);
                manager.SetGameSpeed(TickSpeed.Fast);
                var theme = new FactionTheme
                {
                    FactionInstanceID = faction,
                    StrategyWindowPlacements = new StrategyWindowPlacements
                    {
                        WindowBounds = new SourceRectLayout { Width = 1024, Height = 768 },
                    },
                };
                var context = new UIContext(
                    game,
                    new FactionThemeLibrary(
                        new FactionThemes
                        {
                            new FactionTheme { FactionInstanceID = "DEFAULT" },
                            theme,
                        }
                    ),
                    new EncyclopediaCatalog(System.Array.Empty<EncyclopediaEntry>()),
                    _ => null
                );
                void Set(string name, object value) =>
                    typeof(StrategyController).GetField(name, flags).SetValue(controller, value);
                Set("_appBootstrap", bootstrap);
                Set("gameManager", manager);
                Set("session", session);
                Set(
                    "windowPlacementController",
                    new StrategyWindowPlacementController(context, layer, windows)
                );
                UIComponentTestHelper.InvokeLifecycle(controller, "SubscribeViewEvents");
                WireShortcuts(controller, input, app);
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                void Pause()
                {
                    InputSystem.QueueStateEvent(
                        keyboard,
                        original
                            ? new KeyboardState(Key.LeftAlt, Key.P)
                            : new KeyboardState(Key.Space)
                    );
                    InputSystem.Update();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                }

                Pause();
                Assert.AreEqual(TickSpeed.Paused, manager.GetGameSpeed());
                Assert.AreEqual(original, windows.HasModalWindow());
                Pause();
                if (!original)
                {
                    Assert.AreEqual(TickSpeed.Fast, manager.GetGameSpeed());
                    return;
                }
                Assert.IsTrue(app.ShortcutsSuppressed);
                Assert.AreEqual(TickSpeed.Paused, manager.GetGameSpeed());
                Assert.IsTrue(windows.TryCancel());
                Assert.IsTrue(windows.HasModalWindow());
                var dialog = (ActionDialogView)windows.ActiveWindow.Content;
                var button = dialog.GetComponentInChildren<UnityEngine.UI.Button>();
                if (replaceGame)
                {
                    GameRoot incoming = TestGame.Create(game.Config);
                    incoming.SetGameSpeed(TickSpeed.Slow);
                    session.ReplaceGame(incoming);
                }
                button.onClick.Invoke();
                Assert.AreEqual(
                    replaceGame ? TickSpeed.Slow : TickSpeed.Fast,
                    manager.GetGameSpeed()
                );
                Assert.IsFalse(windows.HasModalWindow());
                Assert.IsFalse(app.ShortcutsSuppressed);
            }
            finally
            {
                Object.DestroyImmediate(_gameObject);
                fixture.TearDown();
            }
        }

        [Test]
        public void CancelIdleBarItemDrag_PresentationNotActivated_DoesNothing()
        {
            _gameObject = new GameObject("StrategyControllerTest");
            StrategyController controller = _gameObject.AddComponent<StrategyController>();

            Assert.DoesNotThrow(() => ((IIdleBarActions)controller).CancelIdleBarItemDrag());
        }

        /// <summary>
        /// Opens a real Messages window without loading a campaign.
        /// </summary>
        /// <param name="manager">The active window manager.</param>
        /// <param name="layer">The screen's window layer.</param>
        /// <param name="view">The newly created message list.</param>
        /// <returns>The owning window.</returns>
        private static UIWindow CreateMessagesWindow(
            UIWindowManager manager,
            StrategyWindowLayerView layer,
            out MessagesWindowView view
        ) =>
            manager.CreateWindow(
                layer.MessagesWindowPrefab,
                layer.GetWindowParent(true),
                "MessagesWindow",
                0,
                0,
                layer.GetWindowSize(layer.MessagesWindowPrefab),
                true,
                true,
                false,
                false,
                out view
            );

        /// <summary>
        /// Connects the same command handlers and key reservations as the strategy screen.
        /// </summary>
        /// <param name="controller">The screen under test.</param>
        /// <param name="input">The test input actions.</param>
        /// <param name="app">The global shortcuts.</param>
        private static void WireShortcuts(
            StrategyController controller,
            InputManager input,
            AppInputController app
        )
        {
            typeof(StrategyController)
                .GetField("contentReady", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(controller, true);
            typeof(StrategyController)
                .GetMethod(
                    "WireStrategyInputActions",
                    BindingFlags.Instance | BindingFlags.NonPublic
                )
                .Invoke(controller, new object[] { input, app });
        }
    }
}
