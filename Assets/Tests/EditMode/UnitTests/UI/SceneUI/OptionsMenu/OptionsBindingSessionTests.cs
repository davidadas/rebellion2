using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Rebellion.Tests.UI.SceneUI.OptionsMenu
{
    [TestFixture]
    public sealed class OptionsBindingSessionTests
    {
        private GameObject _root;
        private InputManager _inputManager;

        /// <summary>
        /// Creates the generated input asset used by each binding-schema test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("InputManager");
            _inputManager = _root.AddComponent<InputManager>();
        }

        /// <summary>
        /// Destroys the generated input asset after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void Rebind_CompetingBattleShortcuts_OnlyRunsAUniqueMatch()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputSystem.settings.shortcutKeysConsumeInput = true;
                    var mouse = InputSystem.AddDevice<Mouse>();
                    var map = manager.Asset.FindActionMap("Tactical", true);
                    session.Rebuild();

                    void Bind(string caption, Key modifier, bool wheel)
                    {
                        session.BeginRebind(FindRow(session, caption), true);
                        fixture.Press(keyboard[modifier]);
                        if (wheel)
                            InputSystem.QueueStateEvent(
                                mouse,
                                new MouseState { scroll = Vector2.up }
                            );
                        else
                            InputSystem.QueueStateEvent(
                                keyboard,
                                new KeyboardState(modifier, Key.K)
                            );
                        InputSystem.Update();
                        FinishCapture(fixture);
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                        InputSystem.Update();
                    }

                    Bind("Pan Forward", Key.LeftShift, false);
                    Bind("Pan Backward", Key.LeftCtrl, false);
                    Bind("Next Ship", Key.LeftShift, true);
                    Bind("Previous Ship", Key.LeftCtrl, true);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    var forward = map.FindAction("PanForward", true);
                    var backward = map.FindAction("PanBackward", true);
                    int commands = 0;
                    manager.ShortcutInput += (action, _, complete) =>
                    {
                        if (complete && action.name != "PanBoost")
                            commands++;
                    };
                    map.Enable();
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.LeftCtrl, Key.LeftShift, Key.K)
                    );
                    InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up });
                    InputSystem.Update();

                    Assert.AreEqual(0, commands);
                    Assert.IsFalse(InputManager.IsShortcutHeld(forward));
                    Assert.IsFalse(InputManager.IsShortcutHeld(backward));
                    Assert.IsNull(InputManager.GetScrollAction(map, true));

                    fixture.Release(keyboard.leftCtrlKey);
                    Assert.IsFalse(InputManager.IsShortcutHeld(forward));
                    Assert.AreEqual("NextShip", InputManager.GetScrollAction(map, true));
                    fixture.Release(keyboard.kKey);
                    fixture.Press(keyboard.kKey);
                    Assert.IsTrue(InputManager.IsShortcutHeld(forward));
                    fixture.Release(keyboard.kKey);
                    fixture.Release(keyboard.leftShiftKey);
                    fixture.Press(keyboard.leftCtrlKey);
                    fixture.Press(keyboard.kKey);
                    Assert.IsTrue(InputManager.IsShortcutHeld(backward));
                    Assert.AreEqual("PreviousShip", InputManager.GetScrollAction(map, true));
                    Assert.AreEqual(2, commands);
                }
            );
        }

        [TestCase(0.25f, 4)]
        [TestCase(0.5f, 2)]
        [TestCase(1f, 1)]
        public void Scroll_StrategyChord_OverridesPlainGlobalBinding(float amount, int steps)
        {
            WithKeyboard(
                (_, manager, keyboard, fixture) =>
                {
                    InputSystem.settings.shortcutKeysConsumeInput = true;
                    var mouse = InputSystem.AddDevice<Mouse>();
                    var global = manager.Asset.FindActionMap("Global", true);
                    var strategy = manager.Asset.FindActionMap("Strategy", true);
                    global
                        .FindAction("QuickLoad", true)
                        .ApplyBindingOverride(0, "<Mouse>/scroll/up");
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    var triggered = new System.Collections.Generic.List<string>();
                    manager.ShortcutInput += (action, _, complete) =>
                    {
                        if (complete)
                            triggered.Add(action.name);
                    };
                    global.Enable();
                    strategy.Enable();
                    fixture.Press(
                        strategy
                            .FindAction("IncreaseGameSpeed")
                            .bindings.Any(b => b.path == "<Keyboard>/leftMeta")
                            ? keyboard.leftMetaKey
                            : keyboard.leftCtrlKey
                    );
                    triggered.Clear();
                    for (int n = 0; n < steps; n++)
                    {
                        fixture.currentTime += 0.02;
                        InputSystem.QueueStateEvent(
                            mouse,
                            new MouseState { scroll = Vector2.up * amount },
                            fixture.currentTime
                        );
                        InputSystem.Update();
                    }
                    CollectionAssert.AreEqual(new[] { "IncreaseGameSpeed" }, triggered);
                }
            );
        }

        [TestCase(true, 1f, 0.25f, "IncreaseGameSpeed")]
        [TestCase(false, 1f, 0.25f, "QuickLoad")]
        [TestCase(true, 0.75f, 0.25f, null)]
        [TestCase(false, 0.75f, 0.25f, null)]
        [TestCase(true, 0.75f, 1f, "QuickLoad")]
        [TestCase(false, 0.75f, 1f, "IncreaseGameSpeed")]
        public void Scroll_ModifierChangesBetweenPackets_KeepsEachCommandsOwnTravel(
            bool modified,
            float first,
            float second,
            string expected
        )
        {
            WithKeyboard(
                (_, manager, keyboard, fixture) =>
                {
                    InputSystem.settings.shortcutKeysConsumeInput = true;
                    var mouse = InputSystem.AddDevice<Mouse>();
                    var load = manager.Asset.FindAction("Global/QuickLoad", true);
                    var speed = manager.Asset.FindAction("Strategy/IncreaseGameSpeed", true);
                    load.ApplyBindingOverride(0, "<Mouse>/scroll/up");
                    var modifier = speed.bindings.Any(b => b.path == "<Keyboard>/leftMeta")
                        ? Key.LeftMeta
                        : Key.LeftCtrl;
                    var commands = new System.Collections.Generic.List<string>();
                    manager.ShortcutInput += (action, _, complete) =>
                    {
                        if (complete && (action == load || action == speed))
                            commands.Add(action.name);
                    };
                    load.actionMap.Enable();
                    speed.actionMap.Enable();
                    if (modified)
                        fixture.Press(keyboard[modifier]);
                    InputSystem.QueueStateEvent(
                        mouse,
                        new MouseState { scroll = Vector2.up * first }
                    );
                    InputSystem.QueueStateEvent(
                        keyboard,
                        modified ? new KeyboardState() : new KeyboardState(modifier)
                    );
                    InputSystem.QueueStateEvent(
                        mouse,
                        new MouseState { scroll = Vector2.up * second }
                    );
                    InputSystem.Update();
                    CollectionAssert.AreEqual(
                        expected == null ? Array.Empty<string>() : new[] { expected },
                        commands
                    );
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplyPreset_OriginalFunctionKeys_RespectControlAndDialogs(bool dialogOpen)
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputSystem.settings.shortcutKeysConsumeInput = true;
                    session.ApplyPreset(new UserInputSettings(), true);
                    var app = manager.gameObject.AddComponent<AppInputController>();
                    app.Initialize(manager, null, null);
                    app.IsKeyReserved = _ => dialogOpen;
                    int opened = 0;
                    app.OptionsMenuRequested += () => opened++;
                    var strategy = manager.Asset.FindActionMap("Strategy", true);
                    manager.ShortcutInput += (action, control, _) =>
                    {
                        if (
                            action.actionMap == strategy
                            && control
                                is UnityEngine.InputSystem.Controls.KeyControl
                                {
                                    keyCode: >= Key.F1 and <= Key.F7
                                }
                            && !app.IsShortcutReserved(action, control)
                        )
                            opened++;
                    };
                    var finder = strategy.FindAction("OpenSystemFinder", true);
                    int alternate = FindBinding(finder, "SecondaryChord");
                    finder.ApplyBindingOverride(
                        FindPart(finder, alternate, "Modifier"),
                        "<Keyboard>/ctrl"
                    );
                    finder.ApplyBindingOverride(
                        FindPart(finder, alternate, "Binding"),
                        "<Keyboard>/f2"
                    );
                    strategy.Enable();
                    if (!dialogOpen)
                        fixture.Press(keyboard.leftCtrlKey);
                    for (Key key = Key.F1; key <= Key.F7; key++)
                    {
                        fixture.Press(keyboard[key]);
                        fixture.Release(keyboard[key]);
                    }
                    Assert.AreEqual(
                        dialogOpen ? 0 : 1,
                        opened,
                        "Only the explicit Ctrl+F2 should run."
                    );
                    app.IsKeyReserved = null;
                    fixture.Release(keyboard.leftCtrlKey);
                    opened = 0;
                    for (Key key = Key.F1; key <= Key.F7; key++)
                    {
                        fixture.Press(keyboard[key]);
                        fixture.Release(keyboard[key]);
                    }
                    Assert.AreEqual(7, opened);
                    fixture.Press(keyboard.leftShiftKey);
                    fixture.Press(keyboard.f2Key);
                    Assert.AreEqual(
                        8,
                        opened,
                        "Shift still reaches the original window function key."
                    );
                    fixture.Release(keyboard.f2Key);
                    fixture.Release(keyboard.leftShiftKey);
                }
            );
        }

        [TestCase("Toggle Selection Modifier")]
        [TestCase("Pan & Orbit Boost")]
        [TestCase("Pan Left")]
        [TestCase("Orbit Up")]
        public void BeginRebind_HeldAction_IgnoresWheelPulses(string caption)
        {
            WithKeyboard(
                (session, _, _, fixture) =>
                {
                    var mouse = InputSystem.AddDevice<Mouse>();
                    session.Rebuild();
                    int row = FindRow(session, caption);
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up });
                    InputSystem.Update();
                    FinishCapture(fixture);
                    Assert.AreEqual(row, session.ListeningRow);
                }
            );
        }

        [TestCase(Key.LeftShift, true)]
        [TestCase(Key.RightShift, true)]
        [TestCase(Key.LeftShift, false)]
        public void ResolveConflict_SpecificShiftOverlapsEitherShift_AfterReloadOnlyOneSelectionMode(
            Key key,
            bool accept
        )
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Toggle Selection Modifier"), false);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    InputSystem.Update();
                    FinishCapture(fixture);
                    Assert.IsTrue(session.HasPendingConflict);
                    session.ResolveConflict(accept);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    manager.Asset.FindActionMap("Strategy", true).Enable();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    InputSystem.Update();
                    var modifiers = manager.GetSelectionModifierState();
                    Assert.AreEqual(accept, modifiers.MultiSelect);
                    Assert.AreEqual(!accept, modifiers.RangeSelect);
                }
            );
        }

        [Test]
        public void LoadBindingOverrides_SeparateLeftAndRightShift_DoNotDisplaceEachOther()
        {
            WithKeyboard(
                (_, manager, keyboard, fixture) =>
                {
                    var map = manager.Asset.FindActionMap("Strategy", true);
                    map.FindAction("MultiSelectModifier", true)
                        .ApplyBindingOverride(0, "<Keyboard>/leftShift");
                    map.FindAction("RangeSelectModifier", true)
                        .ApplyBindingOverride(0, "<Keyboard>/rightShift");
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    map.Enable();
                    fixture.Press(keyboard.leftShiftKey);
                    Assert.IsTrue(manager.GetSelectionModifierState().MultiSelect);
                    Assert.IsFalse(manager.GetSelectionModifierState().RangeSelect);
                    fixture.Release(keyboard.leftShiftKey);
                    fixture.Press(keyboard.rightShiftKey);
                    Assert.IsFalse(manager.GetSelectionModifierState().MultiSelect);
                    Assert.IsTrue(manager.GetSelectionModifierState().RangeSelect);
                }
            );
        }

        [TestCase(Key.LeftArrow, "OrbitLeft", "PanLeft")]
        [TestCase(Key.RightArrow, "OrbitRight", "PanRight")]
        [TestCase(Key.UpArrow, "OrbitUp", "PanForward")]
        [TestCase(Key.DownArrow, "OrbitDown", "PanBackward")]
        public void ApplyPreset_BattleArrowsAfterReload_RouteOnlyToSelectedCameraMode(
            Key key,
            string orbitName,
            string panName
        )
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    var settings = new UserInputSettings();
                    var map = manager.Asset.FindActionMap("Tactical", true);
                    map.Enable();
                    foreach (bool original in new[] { true, false })
                    {
                        session.ApplyPreset(settings, original);
                        manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                        session.Rebuild(settings);
                        Assert.IsFalse(session.Rows.Any(row => row.Customized));
                        fixture.Press(keyboard[key]);
                        Assert.AreEqual(
                            original,
                            InputManager.IsShortcutHeld(map.FindAction(orbitName, true))
                        );
                        Assert.AreEqual(
                            !original,
                            InputManager.IsShortcutHeld(map.FindAction(panName, true))
                        );
                        fixture.Release(keyboard[key]);
                    }
                }
            );
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void BeginRebind_FractionalWheel_ReplaysOneStepInTheBoundDirection(int sign)
        {
            WithKeyboard(
                (session, manager, _, fixture) =>
                {
                    var mouse = InputSystem.AddDevice<Mouse>();
                    void Scroll(float y)
                    {
                        fixture.currentTime += 0.02;
                        InputSystem.QueueStateEvent(
                            mouse,
                            new MouseState { scroll = new Vector2(0, y) },
                            fixture.currentTime
                        );
                        InputSystem.Update();
                    }
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Next Ship"), false);
                    Scroll(sign * 0.25f);
                    FinishCapture(fixture);
                    Assert.IsTrue(session.HasPendingConflict);
                    session.ResolveConflict(true);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    var map = manager.Asset.FindActionMap("Tactical", true);
                    int commands = 0;
                    manager.ShortcutInput += (action, _, complete) =>
                    {
                        if (complete && action.name == "NextShip")
                            commands++;
                    };
                    map.Enable();
                    for (int n = 0; n < 4; n++)
                    {
                        Scroll(sign * 0.25f);
                        Assert.AreEqual((n + 1) / 4, commands);
                    }
                    Scroll(-sign);
                    Assert.AreEqual(1, commands);
                    Scroll(sign);
                    Assert.AreEqual(2, commands);
                }
            );
        }

        [TestCase(0, 1, true)]
        [TestCase(0, 1, false)]
        [TestCase(0, -120, true)]
        [TestCase(0, -1, false)]
        [TestCase(0, -0.25f, true)]
        [TestCase(1, -3, true)]
        public void ResolveConflict_WheelAssignedToNextShip_RespectsChoiceAndReset(
            float x,
            float y,
            bool accept
        )
        {
            WithKeyboard(
                (session, manager, _, fixture) =>
                {
                    Mouse mouse = InputSystem.AddDevice<Mouse>();
                    var map = manager.Asset.FindActionMap("Tactical", true);
                    session.Rebuild();
                    bool up = y > 0;
                    string zoom = up ? "ZoomIn" : "ZoomOut";
                    int zoomRow = FindRow(session, up ? "Zoom In" : "Zoom Out");
                    Assert.That(
                        session.Rows[zoomRow].Secondary,
                        Does.Contain(up ? "WHEEL UP" : "WHEEL DOWN")
                    );
                    session.BeginRebind(FindRow(session, "Next Ship"), false);
                    InputSystem.QueueStateEvent(
                        mouse,
                        new MouseState { scroll = new Vector2(x, y) }
                    );
                    InputSystem.Update();
                    FinishCapture(fixture);
                    Assert.IsTrue(session.HasPendingConflict);
                    session.ResolveConflict(accept);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    Assert.AreEqual(
                        accept ? "NextShip" : zoom,
                        InputManager.GetScrollAction(map, up)
                    );
                    Assert.AreEqual(
                        up ? "ZoomOut" : "ZoomIn",
                        InputManager.GetScrollAction(map, !up)
                    );
                    session.RestoreDefault(zoomRow);
                    Assert.AreEqual(accept, session.HasPendingConflict);
                    session.ResolveConflict(true);
                    Assert.AreEqual(zoom, InputManager.GetScrollAction(map, up));
                }
            );
        }

        [Test]
        public void BeginRebind_NonKeyboardAndMouseAxes_KeepsListeningForShortcut()
        {
            WithKeyboard(
                (session, _, keyboard, fixture) =>
                {
                    var pad = InputSystem.AddDevice<Gamepad>();
                    var pen = InputSystem.AddDevice<Pen>();
                    session.Rebuild();
                    int row = session
                        .Rows.Select((binding, index) => (binding, index))
                        .First(item => item.binding.Action == "Show Troopers")
                        .index;
                    session.BeginRebind(row, false);

                    fixture.Set(pad.leftStick, Vector2.right);
                    fixture.Set(pen.pressure, 0.9f);
                    FinishCapture(fixture);
                    Assert.AreEqual(row, session.ListeningRow);

                    fixture.Press(keyboard.jKey);
                    FinishCapture(fixture);
                    Assert.AreEqual("J", session.Rows[row].Primary);
                }
            );
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void BeginRebind_HorizontalScroll_KeepsListeningForVerticalWheel(float x)
        {
            WithKeyboard(
                (session, _, _, fixture) =>
                {
                    Mouse mouse = InputSystem.AddDevice<Mouse>();
                    session.Rebuild();
                    int row = FindRow(session, "Next Ship");
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(
                        mouse,
                        new MouseState { scroll = new Vector2(x, 0) }
                    );
                    InputSystem.Update();
                    FinishCapture(fixture);
                    Assert.AreEqual(row, session.ListeningRow);
                    InputSystem.QueueDeltaStateEvent(mouse.scroll, Vector2.down);
                    InputSystem.Update();
                    FinishCapture(fixture);
                    Assert.IsTrue(session.HasPendingConflict);
                    session.ResolveConflict(true);
                    Assert.AreEqual("WHEEL DOWN", session.Rows[row].Primary);
                }
            );
        }

        [Test]
        public void BeginRebind_RightCommand_ReplaysUsingSameKeys()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Quick Save"), false);
                    void Press(params Key[] keys)
                    {
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
                        InputSystem.Update();
                    }
                    Press(Key.RightMeta);
                    Press(Key.RightMeta, Key.K);
                    Press();
                    FinishCapture(fixture);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    var action = manager.Asset.FindAction("Global/QuickSave", true);
                    int fired = 0;
                    action.performed += _ => fired++;
                    action.Enable();
                    Press(Key.RightMeta);
                    Press(Key.RightMeta, Key.K);
                    Assert.AreEqual(1, fired, session.Rows[FindRow(session, "Quick Save")].Primary);
                }
            );
        }

        [Test]
        public void ResolveConflict_ReplaceZoomKey_OtherKeyStillWorks()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.Rebuild();
                    var zoom = manager.Asset.FindAction("Tactical/ZoomIn", true);
                    session.BeginRebind(FindRow(session, "Attack Nearest"), false);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Equals));
                    InputSystem.Update();
                    FinishCapture(fixture);
                    Assert.IsTrue(session.HasPendingConflict);
                    session.ResolveConflict(true);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    session.Rebuild();
                    Assert.AreNotEqual(
                        "UNBOUND",
                        session.Rows[FindRow(session, "Zoom In")].Primary
                    );
                    int zooms = 0;
                    zoom.performed += _ => zooms++;
                    zoom.Enable();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Equals));
                    InputSystem.Update();
                    Assert.AreEqual(0, zooms);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.NumpadPlus));
                    InputSystem.Update();
                    Assert.AreEqual(1, zooms);
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Rebind_ChatAlternate_ReplacesBothEnterKeysAcrossReload(bool original)
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.ApplyPreset(new UserInputSettings(), original);
                    int row = FindRow(session, "Open Chat");
                    InputAction chat = manager.Asset.FindAction("Strategy/OpenChat", true);
                    int opened = 0;
                    chat.performed += _ => opened++;
                    chat.Enable();

                    void Press(params Key[] keys)
                    {
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
                        InputSystem.Update();
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                        InputSystem.Update();
                    }

                    Press(Key.Enter);
                    Press(Key.NumpadEnter);
                    Assert.AreEqual(2, opened);
                    session.BeginRebind(row, true);
                    Press(Key.K);
                    FinishCapture(fixture);
                    Assert.IsFalse(session.HasPendingConflict);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    Press(Key.Enter);
                    Press(Key.NumpadEnter);
                    Assert.AreEqual(2, opened);
                    Press(Key.K);
                    Assert.AreEqual(3, opened);
                    session.RestoreDefault(row, original);
                    Press(Key.Enter);
                    Press(Key.NumpadEnter);
                    Assert.AreEqual(5, opened);
                }
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ApplyPreset_AllActiveBindings_AreUniqueWithinContext(bool original)
        {
            using OptionsBindingSession session = new(_inputManager);
            session.ApplyPreset(new UserInputSettings(), original);
            var shortcuts = _inputManager
                .ActiveShortcuts()
                .Select(binding => binding.signature)
                .ToArray();
            CollectionAssert.AllItemsAreUnique(shortcuts);
            _inputManager.LoadBindingOverrides(_inputManager.SaveBindingOverrides());
            CollectionAssert.AreEqual(
                shortcuts,
                _inputManager.ActiveShortcuts().Select(binding => binding.signature)
            );
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void RestoreDefaults_ConflictsWithAnotherPage_RequiresConfirmation(
            bool wholePage,
            bool accept
        )
        {
            using OptionsBindingSession session = new(_inputManager);
            var input = new UserInputSettings();
            session.ApplyPreset(input, true);
            InputAction save = _inputManager.Asset.FindAction("Global/QuickSave", true);
            save.RemoveAllBindingOverrides();
            var finder = _inputManager.Asset.FindAction("Strategy/OpenPlanetFinder", true);
            finder.ApplyBindingOverride(FindBinding(finder, "Primary"), string.Empty);
            session.Rebuild();
            int finderRow = FindRow(session, "Open Troop Finder");
            string prompt = null;
            session.ConflictRequested += message => prompt = message;
            if (wholePage)
                session.RestoreMapDefaults("Strategy", true);
            else
                session.RestoreDefault(finderRow, true);
            Assert.IsTrue(session.HasPendingConflict);
            StringAssert.Contains("Quick Save", prompt);
            Assert.AreEqual("F4", session.Rows[FindRow(session, "Quick Save")].Primary);
            session.ResolveConflict(accept);
            Assert.IsFalse(session.HasPendingConflict);
            Assert.AreEqual(accept ? "F4" : "UNBOUND", session.Rows[finderRow].Primary);
            Assert.AreEqual(
                accept ? "UNBOUND" : "F4",
                session.Rows[FindRow(session, "Quick Save")].Primary
            );
        }

        [Test]
        public void LoadBindingOverrides_SavedChord_TakesPrecedenceOverNewMissionDefault()
        {
            var save = _inputManager.Asset.FindAction("Global/QuickSave", true);
            int alternate = FindBinding(save, "SecondaryChord");
            save.ApplyBindingOverride(FindPart(save, alternate, "Modifier"), "<Keyboard>/alt");
            save.ApplyBindingOverride(FindPart(save, alternate, "Binding"), "<Keyboard>/m");
            _inputManager.LoadBindingOverrides(_inputManager.SaveBindingOverrides());
            using OptionsBindingSession session = new(_inputManager);
            session.Rebuild();
            Assert.AreEqual("ALT+M", session.Rows[FindRow(session, "Quick Save")].Secondary);
            Assert.AreEqual(
                "UNBOUND",
                session.Rows[FindRow(session, "Open Mission Setup")].Primary
            );
        }

        [Test]
        public void SetShortcutModifier_Mac_KeepsWindowCyclingOnControl()
        {
            InputManager.SetShortcutModifier(_inputManager.Asset, true);
            using OptionsBindingSession session = new(_inputManager);
            session.Rebuild();
            Assert.AreEqual("CTRL+TAB", session.Rows[FindRow(session, "Next Window")].Primary);
            Assert.AreEqual(
                "CTRL+SHIFT+TAB",
                session.Rows[FindRow(session, "Previous Window")].Primary
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Rebind_TwoModifiers_MovePreviousWindowShortcutAndReload(bool secondary)
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.Rebuild();
                    int row = FindRow(session, "Quick Save");
                    session.BeginRebind(row, secondary);
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.RightShift, Key.LeftCtrl, Key.Tab)
                    );
                    InputSystem.Update();
                    FinishCapture(fixture);
                    Assert.IsTrue(session.HasPendingConflict);
                    session.ResolveConflict(true);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    session.Rebuild();
                    Assert.AreEqual(
                        "CTRL+SHIFT+TAB",
                        secondary ? session.Rows[row].Secondary : session.Rows[row].Primary
                    );
                    Assert.AreEqual(
                        "UNBOUND",
                        session.Rows[FindRow(session, "Previous Window")].Primary
                    );
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    var save = manager.Asset.FindAction("Global/QuickSave", true);
                    int performed = 0;
                    save.performed += _ => performed++;
                    save.Enable();
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.LeftCtrl, Key.LeftShift)
                    );
                    InputSystem.Update();
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.LeftCtrl, Key.LeftShift, Key.Tab)
                    );
                    InputSystem.Update();
                    Assert.AreEqual(1, performed);
                }
            );
        }

        [Test]
        public void Rebind_ThreeModifiers_DoesNotAssignPlainKey()
        {
            WithKeyboard(
                (session, _, keyboard, fixture) =>
                {
                    session.Rebuild();
                    string error = null;
                    session.Failed += message => error = message;
                    session.PresentationChanged += () => error = null;
                    int row = FindRow(session, "Quick Save");
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.LeftCtrl, Key.LeftAlt, Key.LeftShift, Key.K)
                    );
                    InputSystem.Update();
                    FinishCapture(fixture);
                    StringAssert.Contains("two modifier", error);
                    Assert.AreEqual("F4", session.Rows[row].Primary);
                    Assert.IsFalse(session.HasPendingConflict);
                }
            );
        }

        [TestCase("PreviousTab", "leftArrow")]
        [TestCase("NextTab", "rightArrow")]
        [TestCase("NavigateUp", "upArrow")]
        [TestCase("NavigateDown", "downArrow")]
        [TestCase("SelectFirstRow", "home")]
        [TestCase("SelectLastRow", "end")]
        [TestCase("IncreaseBuildQuantity", "numpadPlus")]
        [TestCase("DecreaseBuildQuantity", "numpadMinus")]
        public void ApplyPreset_WindowNavigation_UsesOriginalDefaultsOnly(
            string command,
            string key
        )
        {
            using OptionsBindingSession session = new(_inputManager);
            var settings = new UserInputSettings();
            var action = _inputManager.Asset.FindAction($"Strategy/{command}", true);
            session.ApplyPreset(settings, true);
            Assert.AreEqual($"<Keyboard>/{key}", action.bindings[0].effectivePath);
            session.ApplyPreset(settings, false);
            Assert.IsTrue(string.IsNullOrEmpty(action.bindings[0].effectivePath));
        }

        [Test]
        public void OriginalDefaults_SaveReloadAndRestore_KeepWindowFinderAndMissionKeys()
        {
            using OptionsBindingSession session = new(_inputManager);
            UserInputSettings input = new() { TacticalPanSpeed = 1.5f };
            session.ApplyPreset(input, true);
            Assert.IsTrue(input.OriginalControls);
            CollectionAssert.IsEmpty(
                session.Rows.Where(row => row.Customized).Select(row => row.Action)
            );
            Assert.AreEqual(1.5f, input.TacticalPanSpeed);
            Assert.AreEqual("F1", session.Rows[FindRow(session, "Open Game Menu")].Secondary);
            Assert.AreEqual("F4", session.Rows[FindRow(session, "Open Troop Finder")].Primary);
            Assert.AreEqual("ALT+M", session.Rows[FindRow(session, "Open Mission Setup")].Primary);
            Assert.AreEqual("ALT+P", session.Rows[FindRow(session, "Pause")].Primary);
            Assert.AreEqual(
                (Application.platform == RuntimePlatform.OSXEditor ? "CMD" : "CTRL") + "+X",
                session.Rows[FindRow(session, "Quit to Desktop")].Primary
            );
            Assert.AreEqual(
                "ALT+9",
                session.Rows[FindRow(session, "Idle Construction Yards")].Primary
            );
            StringAssert.EndsWith(
                "+SHIFT+TAB",
                session.Rows[FindRow(session, "Previous Window")].Primary
            );
            string saved = _inputManager.SaveBindingOverrides();
            session.ApplyPreset(input, false);
            Assert.IsFalse(input.OriginalControls);
            Assert.AreEqual("F4", session.Rows[FindRow(session, "Quick Save")].Primary);
            Assert.AreEqual("P", session.Rows[FindRow(session, "Open Troop Finder")].Primary);
            _inputManager.LoadBindingOverrides(saved);
            session.Rebuild();
            Assert.AreEqual("F4", session.Rows[FindRow(session, "Open Troop Finder")].Primary);
            session.RestoreMapDefaults("Strategy", true);
            Assert.AreEqual("F7", session.Rows[FindRow(session, "Open Encyclopedia")].Primary);
            session.RestoreDefault(FindRow(session, "Open Fleet Finder"), true);
            Assert.AreEqual("F3", session.Rows[FindRow(session, "Open Fleet Finder")].Primary);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DefaultShortcuts_AltAndShiftChords_DoNotAlsoFirePlainCommands(bool together)
        {
            WithKeyboard(
                (_, manager, keyboard, fixture) =>
                {
                    InputSystem.settings.shortcutKeysConsumeInput = true;
                    var strategy = manager.Asset.FindActionMap("Strategy", true);
                    var tactical = manager.Asset.FindActionMap("Tactical", true);
                    var performed = new System.Collections.Generic.List<string>();
                    manager.ShortcutInput += (action, _, _) =>
                    {
                        if (
                            action.name
                            is not ("RangeSelectModifier" or "MultiSelectModifier" or "PanBoost")
                        )
                            performed.Add(action.name);
                    };
                    void Press(params Key[] keys)
                    {
                        fixture.currentTime += 0.01;
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
                        InputSystem.Update();
                    }
                    strategy.Enable();
                    if (!together)
                        Press(Key.LeftAlt);
                    Press(Key.LeftAlt, Key.M);
                    Press();
                    if (!together)
                        Press(Key.LeftAlt);
                    Press(Key.LeftAlt, Key.Digit1);
                    Press();
                    const Key control = Key.LeftCtrl;
                    if (!together)
                        Press(control, Key.LeftShift);
                    Press(control, Key.LeftShift, Key.Tab);
                    Press();
                    if (!together)
                        Press(control, Key.LeftAlt);
                    Press(control, Key.LeftAlt, Key.M);
                    Press();
                    Press(Key.LeftAlt, Key.LeftShift, Key.Digit1);
                    Press();
                    CollectionAssert.AreEqual(
                        new[] { "OpenMissionSetup", "ShowPopularSupport", "PreviousWindow" },
                        performed
                    );
                    strategy.Disable();
                    performed.Clear();
                    tactical.Enable();
                    if (!together)
                        Press(Key.LeftShift);
                    Press(Key.LeftShift, Key.Tab);
                    Press();
                    Press(Key.Tab);
                    Press(Key.Tab, Key.LeftShift);
                    Press();
                    Press(Key.Space);
                    Press();
                    Press(Key.F4);
                    Press();
                    CollectionAssert.AreEqual(
                        new[] { "PreviousShip", "NextShip", "AttackNearest", "FollowTaskForce4" },
                        performed
                    );
                    tactical.Disable();
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BeginRebind_PresentationFailure_ReleasesInputAndAllowsRetry(
            bool failNotification
        )
        {
            WithKeyboard(
                (session, manager, _, _) =>
                {
                    session.Rebuild();
                    int row = FindRow(session, "Increase Game Speed");
                    Action fail = () =>
                        throw new InvalidOperationException("Injected presentation failure.");
                    session.PresentationChanged += fail;
                    string error = null;
                    session.Failed += message => error = message;
                    ExpectRebindFailure();
                    if (failNotification)
                    {
                        session.Failed += _ =>
                            throw new InvalidOperationException(
                                "Injected error notification failure."
                            );
                        LogAssert.Expect(
                            LogType.Error,
                            new Regex("Shortcut error notification failed:")
                        );
                    }

                    Assert.DoesNotThrow(() => session.BeginRebind(row, false));

                    session.PresentationChanged -= fail;
                    InputSystem.Update();
                    Assert.AreEqual(-1, session.ListeningRow);
                    Assert.IsFalse(session.HasPendingConflict);
                    Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
                    Assert.IsFalse(manager.RequiresInputRestart);
                    StringAssert.Contains("restored", error);
                    session.BeginRebind(row, false);
                    Assert.AreEqual(row, session.ListeningRow);
                    session.CancelRebind();
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BeginRebind_PresentationFailureAfterCapture_RestoresBindingsWithoutRestart(
            bool conflict
        )
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputAction oldAction = manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    oldAction.ApplyBindingOverride(
                        FindBinding(oldAction, "Primary"),
                        "<Keyboard>/t"
                    );
                    string original = manager.SaveBindingOverrides();
                    session.Rebuild();
                    int row = FindRow(session, "Increase Game Speed");
                    Action fail = () =>
                    {
                        if (session.ListeningRow < 0)
                            throw new InvalidOperationException(
                                "Injected capture presentation failure."
                            );
                    };
                    session.PresentationChanged += fail;
                    ExpectRebindFailure();
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(conflict ? Key.T : Key.RightBracket)
                    );
                    InputSystem.Update();

                    FinishCapture(fixture);
                    InputSystem.Update();

                    Assert.IsFalse(manager.RequiresInputRestart);
                    Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
                    Assert.IsFalse(session.HasPendingConflict);
                    Assert.AreEqual(original, manager.SaveBindingOverrides());
                    session.PresentationChanged -= fail;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    session.BeginRebind(row, true);
                    Assert.AreEqual(row, session.ListeningRow);
                    session.CancelRebind();
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResolveConflict_PresentationFailure_RestoresBindingsWithoutRestart(bool accept)
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputAction oldAction = manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    oldAction.ApplyBindingOverride(
                        FindBinding(oldAction, "Primary"),
                        "<Keyboard>/t"
                    );
                    string original = manager.SaveBindingOverrides();
                    session.Rebuild();
                    int row = FindRow(session, "Increase Game Speed");
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                    InputSystem.Update();
                    FinishCapture(fixture);
                    InputSystem.Update();
                    Assert.IsTrue(session.HasPendingConflict);
                    Action fail = () =>
                        throw new InvalidOperationException(
                            "Injected conflict presentation failure."
                        );
                    session.PresentationChanged += fail;
                    ExpectRebindFailure();

                    Assert.DoesNotThrow(() => session.ResolveConflict(accept));

                    Assert.IsFalse(manager.RequiresInputRestart);
                    Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
                    Assert.IsFalse(session.HasPendingConflict);
                    Assert.AreEqual(original, manager.SaveBindingOverrides());
                    session.PresentationChanged -= fail;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    session.BeginRebind(row, true);
                    Assert.AreEqual(row, session.ListeningRow);
                    session.CancelRebind();
                }
            );
        }

        [Test]
        public void BeginRebind_ChangeNotificationFailure_RestoresCompleteBindingOverrides()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    int primary = FindBinding(action, "Primary");
                    action.ApplyBindingOverride(
                        primary,
                        new InputBinding
                        {
                            overridePath = "<Keyboard>/v",
                            overrideInteractions = "press(behavior=1)",
                            overrideProcessors = "scale(factor=0.5)",
                        }
                    );
                    string original = manager.SaveBindingOverrides();
                    session.Rebuild();
                    int row = FindRow(session, "Increase Game Speed");
                    session.Changed += () =>
                        throw new InvalidOperationException("Injected change failure.");
                    ExpectRebindFailure();
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightBracket));
                    InputSystem.Update();

                    FinishCapture(fixture);
                    InputSystem.Update();

                    Assert.AreEqual(original, manager.SaveBindingOverrides());
                    Assert.AreEqual(-1, session.ListeningRow);
                    Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
                    session.BeginRebind(row, true);
                    Assert.AreEqual(row, session.ListeningRow);
                    session.CancelRebind();
                }
            );
        }

        [Test]
        public void BeginRebind_ConflictPromptFailure_RestoresBindingAndClearsConflict()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputAction oldAction = manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    oldAction.ApplyBindingOverride(
                        FindBinding(oldAction, "Primary"),
                        "<Keyboard>/t"
                    );
                    string original = manager.SaveBindingOverrides();
                    session.Rebuild();
                    session.ConflictRequested += _ =>
                        throw new InvalidOperationException("Injected conflict prompt failure.");
                    ExpectRebindFailure();
                    session.BeginRebind(FindRow(session, "Increase Game Speed"), false);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                    InputSystem.Update();

                    FinishCapture(fixture);
                    InputSystem.Update();

                    Assert.AreEqual(original, manager.SaveBindingOverrides());
                    Assert.IsFalse(session.HasPendingConflict);
                    Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
                    session.BeginRebind(FindRow(session, "Increase Game Speed"), true);
                    Assert.GreaterOrEqual(session.ListeningRow, 0);
                    session.CancelRebind();
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResolveConflict_ChangeNotificationFailure_RestoresBothBindings(bool sameAction)
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    InputAction oldAction = sameAction
                        ? action
                        : manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    oldAction.ApplyBindingOverride(
                        FindBinding(oldAction, sameAction ? "Secondary" : "Primary"),
                        "<Keyboard>/t"
                    );
                    string original = manager.SaveBindingOverrides();
                    session.Rebuild();
                    int row = FindRow(session, "Increase Game Speed");
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                    InputSystem.Update();
                    FinishCapture(fixture);
                    InputSystem.Update();
                    Assert.IsTrue(session.HasPendingConflict);
                    session.Changed += () =>
                        throw new InvalidOperationException(
                            "Injected conflict acceptance failure."
                        );
                    ExpectRebindFailure();

                    Assert.DoesNotThrow(() => session.ResolveConflict(true));

                    Assert.AreEqual(original, manager.SaveBindingOverrides());
                    Assert.IsFalse(session.HasPendingConflict);
                    Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
                    session.BeginRebind(row, true);
                    Assert.AreEqual(row, session.ListeningRow);
                    session.CancelRebind();
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResolveConflict_RollbackFailure_ReportsRestartAndReleasesInput(
            bool replaceBinding
        )
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    InputAction oldAction = manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    oldAction.ApplyBindingOverride(
                        FindBinding(oldAction, "Primary"),
                        "<Keyboard>/t"
                    );
                    int originalCount = action.bindings.Count;
                    session.Rebuild();
                    int row = FindRow(session, "Increase Game Speed");
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                    InputSystem.Update();
                    FinishCapture(fixture);
                    InputSystem.Update();
                    session.Changed += () =>
                    {
                        action.ChangeBinding(0).Erase();
                        if (replaceBinding)
                            action.AddBinding("<Keyboard>/z").WithName("Primary");
                        throw new InvalidOperationException(
                            "Injected schema change during conflict acceptance."
                        );
                    };
                    string error = null;
                    session.Failed += message => error = message;
                    ExpectRebindFailure();

                    Assert.DoesNotThrow(() => session.ResolveConflict(true));

                    Assert.AreEqual(-1, session.ListeningRow);
                    Assert.IsFalse(session.HasPendingConflict);
                    Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
                    StringAssert.Contains("Restart the game", error);
                    Assert.IsTrue(manager.RequiresInputRestart);
                    Assert.IsFalse(manager.TrySaveBindingOverrides(out _));
                    session.BeginRebind(row, true);
                    session.RestoreDefault(row);
                    session.RestoreMapDefaults("Strategy");
                    Assert.AreEqual(-1, session.ListeningRow);
                    Assert.DoesNotThrow(session.Rebuild);
                    Assert.AreEqual(
                        "<Keyboard>/t",
                        oldAction.bindings[FindBinding(oldAction, "Primary")].effectivePath
                    );
                    Assert.AreEqual(
                        originalCount - (replaceBinding ? 0 : 1),
                        action.bindings.Count
                    );
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Dispose_UnfinishedEdit_RestoresPreviousBinding(bool conflict)
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputAction oldAction = manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    oldAction.ApplyBindingOverride(
                        FindBinding(oldAction, "Primary"),
                        "<Keyboard>/t"
                    );
                    string original = manager.SaveBindingOverrides();
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Increase Game Speed"), false);
                    if (conflict)
                    {
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                        InputSystem.Update();
                        FinishCapture(fixture);
                        InputSystem.Update();
                    }

                    session.Dispose();

                    Assert.AreEqual(original, manager.SaveBindingOverrides());
                    Assert.IsFalse(session.HasPendingConflict);
                    Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
                }
            );
        }

        [TestCase(Key.Escape, "\u001b", "ESC")]
        [TestCase(Key.Enter, "\r", "ENTER")]
        [TestCase(Key.Tab, "\t", "TAB")]
        [TestCase(Key.Backspace, "\b", "BKSP")]
        [TestCase(Key.Delete, "\u007f", "DEL")]
        [TestCase(Key.Space, " ", "SPACE")]
        public void Rebuild_UnreadablePlatformKeyName_UsesSymbolicCaption(
            Key key,
            string displayName,
            string expected
        )
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    fixture.SetKeyInfo(key, displayName);
                    InputAction action = manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    action.ApplyBindingOverride(
                        FindBinding(action, "Primary"),
                        "<Keyboard>/" + keyboard[key].name
                    );

                    session.Rebuild();

                    Assert.AreEqual(
                        expected,
                        session.Rows.Single(row => row.Action == "Show Troopers").Primary
                    );
                }
            );
        }

        [Test]
        public void Rebuild_EscapeControlCharacter_ShowsReadableGlobalShortcuts()
        {
            WithKeyboard(
                (session, _, _, fixture) =>
                {
                    fixture.SetKeyInfo(Key.Escape, "\u001b");

                    session.Rebuild();

                    Assert.AreEqual(
                        "ESC",
                        session.Rows.Single(row => row.Action == "Cancel").Primary
                    );
                    Assert.AreEqual(
                        "SHIFT+ESC",
                        session.Rows.Single(row => row.Action == "Open Game Menu").Primary
                    );
                }
            );
        }

        [TestCase(Key.Minus, "[")]
        [TestCase(Key.Equals, "]")]
        [TestCase(Key.RightBracket, "=")]
        [TestCase(Key.Quote, "-")]
        [TestCase(Key.T, "y")]
        public void Rebuild_DvorakKeyboard_ShowsActiveKeyName(Key key, string displayName)
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    fixture.SetKeyInfo(key, displayName);
                    InputAction action = manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    action.ApplyBindingOverride(
                        FindBinding(action, "Primary"),
                        "<Keyboard>/" + keyboard[key].name
                    );

                    session.Rebuild();

                    Assert.AreEqual(
                        displayName.ToUpperInvariant(),
                        session.Rows.Single(row => row.Action == "Show Troopers").Primary
                    );
                }
            );
        }

        [Test]
        public void Rebuild_DvorakChord_ShowsActiveKeyName()
        {
            WithKeyboard(
                (session, _, _, fixture) =>
                {
                    fixture.SetKeyInfo(Key.Equals, "]");

                    session.Rebuild();

                    string modifier =
                        Application.platform == RuntimePlatform.OSXEditor ? "CMD" : "CTRL";
                    Assert.AreEqual(
                        modifier + "+]",
                        session.Rows.Single(row => row.Action == "Increase Game Speed").Primary
                    );
                }
            );
        }

        [TestCase(Key.LeftShift, "<Keyboard>/shift")]
        [TestCase(Key.RightShift, "<Keyboard>/shift")]
        [TestCase(Key.LeftCtrl, "<Keyboard>/ctrl")]
        [TestCase(Key.RightCtrl, "<Keyboard>/ctrl")]
        [TestCase(Key.LeftAlt, "<Keyboard>/alt")]
        [TestCase(Key.RightAlt, "<Keyboard>/alt")]
        [TestCase(Key.LeftMeta, "<Keyboard>/leftMeta")]
        [TestCase(Key.RightMeta, "<Keyboard>/rightMeta")]
        public void BeginRebind_ReleasedModifier_PreservesCapturedChord(
            Key modifier,
            string expectedPath
        )
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Increase Game Speed"), false);
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(modifier, Key.RightBracket)
                    );
                    InputSystem.Update();
                    fixture.currentTime += 0.01;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();

                    FinishCapture(fixture);

                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    Assert.AreEqual(
                        expectedPath + "+<Keyboard>/rightBracket",
                        InputManager.GetBindingSignature(
                            action,
                            FindBinding(action, "PrimaryChord")
                        )
                    );
                }
            );
        }

        [Test]
        public void BeginRebind_PressAndReleaseInOneUpdate_PreservesCapturedChord()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Increase Game Speed"), false);
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.LeftShift, Key.RightBracket)
                    );
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();

                    FinishCapture(fixture);

                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    Assert.AreEqual(
                        "<Keyboard>/shift+<Keyboard>/rightBracket",
                        InputManager.GetBindingSignature(
                            action,
                            FindBinding(action, "PrimaryChord")
                        )
                    );
                }
            );
        }

        [Test]
        public void BeginRebind_ModifierPressedAfterKey_KeepsPlainBinding()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Increase Game Speed"), false);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightBracket));
                    InputSystem.Update();
                    fixture.currentTime += 0.01;
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.RightBracket, Key.LeftShift)
                    );
                    InputSystem.Update();

                    FinishCapture(fixture);

                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    Assert.AreEqual(
                        "<Keyboard>/rightBracket",
                        action.bindings[FindBinding(action, "Primary")].effectivePath
                    );
                }
            );
        }

        [Test]
        public void BeginRebind_SecondCandidateWithoutModifier_KeepsFirstCandidateChord()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Increase Game Speed"), false);
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.LeftShift, Key.RightBracket)
                    );
                    InputSystem.Update();
                    fixture.currentTime += 0.01;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftBracket));
                    InputSystem.Update();

                    FinishCapture(fixture);

                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    Assert.AreEqual(
                        "<Keyboard>/shift+<Keyboard>/rightBracket",
                        InputManager.GetBindingSignature(
                            action,
                            FindBinding(action, "PrimaryChord")
                        )
                    );
                }
            );
        }

        [Test]
        public void BeginRebind_DeltaMouseEvent_UsesHeldModifier()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    Mouse mouse = InputSystem.AddDevice<Mouse>();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftShift));
                    InputSystem.Update();
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Increase Game Speed"), true);
                    InputSystem.QueueDeltaStateEvent(mouse.scroll, Vector2.up);
                    InputSystem.Update();
                    fixture.currentTime += 0.01;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();

                    FinishCapture(fixture);

                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    Assert.AreEqual(
                        "<Keyboard>/shift+<Mouse>/scroll/up",
                        InputManager.GetBindingSignature(
                            action,
                            FindBinding(action, "SecondaryChord")
                        )
                    );
                }
            );
        }

        [Test]
        public void BeginRebind_ModifiedMouseWheel_PreservesReleasedModifier()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    Mouse mouse = InputSystem.AddDevice<Mouse>();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftShift));
                    InputSystem.Update();
                    session.Rebuild();
                    session.BeginRebind(FindRow(session, "Increase Game Speed"), true);
                    InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up });
                    InputSystem.Update();
                    fixture.currentTime += 0.01;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();

                    FinishCapture(fixture);

                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    Assert.AreEqual(
                        "<Keyboard>/shift+<Mouse>/scroll/up",
                        InputManager.GetBindingSignature(
                            action,
                            FindBinding(action, "SecondaryChord")
                        )
                    );
                }
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ResolveConflict_DuplicateBinding_AllowsSubsequentRebind(bool accept)
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    session.Rebuild();
                    int row = FindRow(session, "Increase Game Speed");
                    InputAction action = manager.Asset.FindAction(
                        "Strategy/IncreaseGameSpeed",
                        true
                    );
                    InputAction oldAction = manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    oldAction.ApplyBindingOverride(
                        FindBinding(oldAction, "Primary"),
                        "<Keyboard>/t"
                    );
                    string oldPath = oldAction
                        .bindings[FindBinding(oldAction, "Primary")]
                        .effectivePath;
                    int presentationChanges = 0;
                    session.PresentationChanged += () => presentationChanges++;
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                    InputSystem.Update();
                    FinishCapture(fixture);

                    Assert.IsTrue(session.HasPendingConflict);
                    Assert.AreEqual(-1, session.ListeningRow);
                    Assert.AreEqual(
                        2,
                        presentationChanges,
                        "Capture completion must refresh the listening indicator before the conflict is resolved."
                    );

                    session.ResolveConflict(accept);

                    Assert.IsFalse(session.HasPendingConflict);
                    if (accept)
                    {
                        Assert.AreEqual(
                            oldPath,
                            action.bindings[FindBinding(action, "Primary")].effectivePath
                        );
                        Assert.AreEqual(
                            string.Empty,
                            oldAction.bindings[FindBinding(oldAction, "Primary")].effectivePath
                        );
                    }
                    else
                        Assert.AreEqual(
                            oldPath,
                            oldAction.bindings[FindBinding(oldAction, "Primary")].effectivePath
                        );
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    session.BeginRebind(row, true);
                    Assert.AreEqual(row, session.ListeningRow);
                    session.CancelRebind();
                }
            );
        }

        [Test]
        public void CompositeSignatures_Default_UsePlatformModifierAndAuthoredBindingParts()
        {
            InputAction decrease = _inputManager.Asset.FindAction(
                "Strategy/DecreaseGameSpeed",
                true
            );
            InputAction increase = _inputManager.Asset.FindAction(
                "Strategy/IncreaseGameSpeed",
                true
            );

            string decreaseSignature = InputManager.GetBindingSignature(
                decrease,
                FindBinding(decrease, "PrimaryChord")
            );
            string increaseSignature = InputManager.GetBindingSignature(
                increase,
                FindBinding(increase, "PrimaryChord")
            );

            StringAssert.Contains(GetPlatformModifierPath(), decreaseSignature);
            StringAssert.Contains("<Keyboard>/minus", decreaseSignature);
            Assert.AreNotEqual(decreaseSignature, increaseSignature);
        }

        [Test]
        public void Rebuild_GameSpeedBindings_ShowsDirectionalMouseWheelDefaults()
        {
            using OptionsBindingSession session = new OptionsBindingSession(_inputManager);

            session.Rebuild();

            OptionsBindingRow decrease = session.Rows.Single(row =>
                row.Action == "Decrease Game Speed"
            );
            OptionsBindingRow increase = session.Rows.Single(row =>
                row.Action == "Increase Game Speed"
            );
            string modifier = Application.platform == RuntimePlatform.OSXEditor ? "CMD" : "CTRL";
            Assert.AreEqual($"{modifier}+WHEEL DOWN", decrease.Secondary);
            Assert.AreEqual($"{modifier}+WHEEL UP", increase.Secondary);
        }

        [Test]
        public void Rebuild_CloseAllWindowsBinding_ShowsPlatformShortcut()
        {
            using OptionsBindingSession session = new OptionsBindingSession(_inputManager);

            session.Rebuild();

            OptionsBindingRow row = session.Rows.Single(candidate =>
                candidate.Action == "Close All Windows"
            );
            string modifier = Application.platform == RuntimePlatform.OSXEditor ? "CMD" : "CTRL";
            Assert.AreEqual($"{modifier}+W", row.Primary);
        }

        [Test]
        public void CompositeSignatures_EquivalentChordOverrides_Match()
        {
            InputAction expected = _inputManager.Asset.FindAction(
                "Strategy/DecreaseGameSpeed",
                true
            );
            InputAction rebound = _inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
            int expectedChord = FindBinding(expected, "PrimaryChord");
            int reboundChord = FindBinding(rebound, "PrimaryChord");
            rebound.ApplyBindingOverride(
                FindPart(rebound, reboundChord, "Modifier"),
                GetPlatformModifierPath()
            );
            rebound.ApplyBindingOverride(
                FindPart(rebound, reboundChord, "Binding"),
                "<Keyboard>/minus"
            );

            Assert.AreEqual(
                InputManager.GetBindingSignature(expected, expectedChord),
                InputManager.GetBindingSignature(rebound, reboundChord)
            );
        }

        [Test]
        public void BindingSignatures_PlainAndModifiedKeys_DistinguishSignatures()
        {
            InputAction plain = _inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
            InputAction chord = _inputManager.Asset.FindAction(
                "Strategy/ShowFighterSquadrons",
                true
            );
            int plainIndex = FindBinding(plain, "Primary");
            int chordIndex = FindBinding(chord, "PrimaryChord");
            plain.ApplyBindingOverride(plainIndex, "<Keyboard>/b");
            chord.ApplyBindingOverride(FindPart(chord, chordIndex, "Modifier"), "<Keyboard>/ctrl");
            chord.ApplyBindingOverride(FindPart(chord, chordIndex, "Binding"), "<Keyboard>/b");

            Assert.AreNotEqual(
                InputManager.GetBindingSignature(plain, plainIndex),
                InputManager.GetBindingSignature(chord, chordIndex)
            );
        }

        [Test]
        public void ProjectInputSettings_ShortcutConsumption_IsEnabled()
        {
            Assert.IsTrue(InputSystem.settings.shortcutKeysConsumeInput);
        }

        [Test]
        public void Rebuild_GlobalBindings_IncludesOpenGameMenu()
        {
            using OptionsBindingSession session = new OptionsBindingSession(_inputManager);
            InputAction openGameMenu = _inputManager.Asset.FindAction("Global/OpenGameMenu", true);

            session.Rebuild();

            OptionsBindingRow row = session.Rows.Single(row => row.Action == "Open Game Menu");
            Assert.AreEqual("Global", row.MapName);
            Assert.AreEqual("SHIFT+ESC", row.Primary);
            Assert.IsTrue(row.PrimaryEditable);
            int chord = FindBinding(openGameMenu, "PrimaryChord");
            Assert.AreEqual("<Keyboard>/shift", openGameMenu.bindings[chord + 2].effectivePath);
            Assert.AreEqual("<Keyboard>/escape", openGameMenu.bindings[chord + 1].effectivePath);
        }

        [Test]
        public void Rebuild_TacticalBoost_IdentifiesBothCameraControls()
        {
            using OptionsBindingSession session = new(_inputManager);
            session.Rebuild();

            Assert.IsTrue(
                session.Rows.Any(row =>
                    row.MapName == "Tactical" && row.Action == "Pan & Orbit Boost"
                )
            );
        }

        [Test]
        public void Rebuild_SelectionModifiers_ExposeToggleAndRangeOnly()
        {
            using OptionsBindingSession session = new OptionsBindingSession(_inputManager);
            session.Rebuild();

            string[] labels = session.Rows.Select(row => row.Action).ToArray();

            CollectionAssert.Contains(labels, "Toggle Selection Modifier");
            CollectionAssert.Contains(labels, "Range Selection Modifier");
            CollectionAssert.DoesNotContain(labels, "Alternate Select Modifier");
        }

        [Test]
        public void BeginRebind_CancelPrimary_DoesNotStartCapture()
        {
            using OptionsBindingSession session = new(_inputManager);
            session.Rebuild();
            int row = FindRow(session, "Cancel");

            Assert.IsFalse(session.Rows[row].PrimaryEditable);
            session.BeginRebind(row, false);
            Assert.AreEqual(-1, session.ListeningRow);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BeginRebind_OpenGameMenuPrimary_ReplacesShortcutUntilReset(bool original)
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputSystem.settings.shortcutKeysConsumeInput = true;
                    var controller = manager.gameObject.AddComponent<AppInputController>();
                    CountingCancelable target = new();
                    CancelStack stack = new();
                    stack.Register(target);
                    controller.Initialize(manager, stack, null);
                    int opened = 0;
                    controller.OptionsMenuRequested += () => opened++;

                    void Press(params Key[] keys)
                    {
                        if (keys.Length > 1)
                        {
                            InputSystem.QueueStateEvent(
                                keyboard,
                                new KeyboardState(keys.Take(keys.Length - 1).ToArray())
                            );
                            InputSystem.Update();
                        }
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
                        InputSystem.Update();
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                        InputSystem.Update();
                    }

                    session.ApplyPreset(new UserInputSettings(), original);
                    int row = FindRow(session, "Open Game Menu");
                    session.BeginRebind(row, false);
                    Press(Key.LeftCtrl, Key.LeftShift, Key.K);
                    FinishCapture(fixture);
                    Assert.AreEqual(-1, session.ListeningRow);
                    Assert.IsFalse(session.HasPendingConflict);
                    InputSystem.Update();
                    Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());

                    session.Rebuild();
                    Assert.AreEqual("CTRL+SHIFT+K", session.Rows[row].Primary);
                    Press(Key.Escape);
                    Assert.AreEqual(1, target.CancelCount);
                    Press(Key.LeftShift, Key.Escape);
                    Assert.AreEqual(1, target.CancelCount);
                    Assert.AreEqual(0, opened);
                    Press(Key.LeftCtrl, Key.LeftShift, Key.K);
                    Assert.AreEqual(1, opened);
                    session.RestoreDefault(row, original);
                    Press(Key.LeftCtrl, Key.LeftShift, Key.K);
                    Assert.AreEqual(1, opened);
                    int canceled = target.CancelCount;
                    Press(Key.RightShift, Key.Escape);
                    Assert.AreEqual(2, opened);
                    Assert.AreEqual(canceled, target.CancelCount);
                    Press(Key.F1);
                    Assert.AreEqual(original ? 3 : 2, opened);
                }
            );
        }

        [Test]
        public void BeginRebind_ShiftEscape_CanMoveFromMenuToAnotherAction()
        {
            WithKeyboard(
                (session, manager, keyboard, fixture) =>
                {
                    InputSystem.settings.shortcutKeysConsumeInput = true;
                    session.Rebuild();
                    int row = FindRow(session, "Show Troopers");
                    session.BeginRebind(row, false);
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.LeftShift, Key.Escape)
                    );
                    InputSystem.Update();
                    FinishCapture(fixture);
                    Assert.IsTrue(session.HasPendingConflict);
                    session.ResolveConflict(true);
                    manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                    session.Rebuild();
                    Assert.AreEqual("SHIFT+ESC", session.Rows[row].Primary);
                    Assert.AreEqual(
                        "UNBOUND",
                        session.Rows[FindRow(session, "Open Game Menu")].Primary
                    );

                    int fired = 0;
                    int canceled = 0;
                    var action = manager.Asset.FindAction("Strategy/ShowTroopers", true);
                    var cancel = manager.Asset.FindAction("Global/CancelOrSettings", true);
                    action.performed += _ => fired++;
                    cancel.performed += _ => canceled++;
                    action.Enable();
                    cancel.Enable();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightShift));
                    InputSystem.Update();
                    InputSystem.QueueStateEvent(
                        keyboard,
                        new KeyboardState(Key.RightShift, Key.Escape)
                    );
                    InputSystem.Update();
                    Assert.AreEqual(1, fired);
                    Assert.AreEqual(0, canceled);
                }
            );
        }

        [Test]
        public void BeginRebind_UnboundSecondarySlot_StartsInteractiveCapture()
        {
            using OptionsBindingSession session = new OptionsBindingSession(_inputManager);
            session.Rebuild();
            int row = session
                .Rows.Select((binding, index) => (binding, index))
                .First(item => item.binding.Action == "Show Troopers")
                .index;

            Assert.AreEqual("UNBOUND", session.Rows[row].Secondary);
            Assert.DoesNotThrow(() => session.BeginRebind(row, true));

            Assert.AreEqual(row, session.ListeningRow);
            Assert.IsTrue(session.ListeningSecondary);
            session.CancelRebind();
            Assert.AreEqual(-1, session.ListeningRow);
        }

        [Test]
        public void BeginRebind_MouseWheelUp_BindsDirectionalWheelControl()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject inputRoot = new("IsolatedInputManager");
            InputManager inputManager = inputRoot.AddComponent<InputManager>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();

            try
            {
                using OptionsBindingSession session = new OptionsBindingSession(inputManager);
                session.Rebuild();
                int row = session
                    .Rows.Select((binding, index) => (binding, index))
                    .Single(item => item.binding.Action == "Show Troopers")
                    .index;
                session.BeginRebind(row, false);
                InputSystem.Update();
                InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up });
                InputSystem.Update();
                inputFixture.currentTime += 0.1;
                InputSystem.Update();

                InputAction action = inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
                Assert.AreEqual(-1, session.ListeningRow);
                Assert.AreEqual(
                    "<Mouse>/scroll/up",
                    action.bindings[FindBinding(action, "Primary")].effectivePath
                );
                Assert.AreEqual("WHEEL UP", session.Rows[row].Primary);
            }
            finally
            {
                Object.DestroyImmediate(inputRoot);
                inputFixture.TearDown();
            }
        }

        [Test]
        public void BeginRebind_MouseMovementThenBackButton_BindsMouseButton()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject inputRoot = new("IsolatedInputManager");
            InputManager inputManager = inputRoot.AddComponent<InputManager>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();

            try
            {
                using OptionsBindingSession session = new OptionsBindingSession(inputManager);
                session.Rebuild();
                int row = session
                    .Rows.Select((binding, index) => (binding, index))
                    .First(item => item.binding.Action == "Show Troopers")
                    .index;
                session.BeginRebind(row, false);

                InputSystem.QueueStateEvent(
                    mouse,
                    new MouseState { position = new Vector2(100f, 100f), delta = Vector2.one }
                );
                InputSystem.Update();

                Assert.AreEqual(row, session.ListeningRow);

                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Back));
                InputSystem.Update();
                inputFixture.currentTime += 0.1;
                InputSystem.Update();

                InputAction action = inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
                Assert.AreEqual(-1, session.ListeningRow);
                Assert.AreEqual(
                    "<Mouse>/backButton",
                    action.bindings[FindBinding(action, "Primary")].effectivePath
                );
                Assert.AreEqual("BACK", session.Rows[row].Primary);
            }
            finally
            {
                Object.DestroyImmediate(inputRoot);
                inputFixture.TearDown();
            }
        }

        [TestCase(MouseButton.Left)]
        [TestCase(MouseButton.Right)]
        public void BeginRebind_ReservedMouseButton_KeepsCaptureActive(MouseButton button)
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject inputRoot = new("IsolatedInputManager");
            InputManager inputManager = inputRoot.AddComponent<InputManager>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();

            try
            {
                using OptionsBindingSession session = new OptionsBindingSession(inputManager);
                session.Rebuild();
                int row = session
                    .Rows.Select((binding, index) => (binding, index))
                    .First(item => item.binding.Action == "Show Troopers")
                    .index;
                InputAction action = inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
                string originalPath = action.bindings[FindBinding(action, "Primary")].effectivePath;
                session.BeginRebind(row, false);

                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(button));
                InputSystem.Update();
                inputFixture.currentTime += 0.1;
                InputSystem.Update();

                Assert.AreEqual(row, session.ListeningRow);
                Assert.AreEqual(
                    originalPath,
                    action.bindings[FindBinding(action, "Primary")].effectivePath
                );
                session.CancelRebind();
            }
            finally
            {
                Object.DestroyImmediate(inputRoot);
                inputFixture.TearDown();
            }
        }

        [Test]
        public void BeginRebind_Escape_CancelsCaptureBeforeSubsequentApplicationCancellation()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject inputRoot = new("IsolatedInputManager");
            InputManager inputManager = inputRoot.AddComponent<InputManager>();
            AppInputController controller = inputRoot.AddComponent<AppInputController>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            InputAction cancel = inputManager.Asset.FindAction("Global/CancelOrSettings", true);
            CountingCancelable cancelable = new();
            CancelStack cancelStack = new();
            cancelStack.Register(cancelable);
            controller.Initialize(inputManager, cancelStack, null);

            try
            {
                using OptionsBindingSession session = new OptionsBindingSession(inputManager);
                session.Rebuild();
                int row = session
                    .Rows.Select((binding, index) => (binding, index))
                    .First(item => item.binding.Action == "Show Troopers")
                    .index;
                session.BeginRebind(row, false);

                Assert.IsTrue(cancel.enabled);
                Assert.IsTrue(inputManager.AreApplicationShortcutsSuppressed);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                InputSystem.Update();

                Assert.AreEqual(-1, session.ListeningRow);
                Assert.AreEqual(0, cancelable.CancelCount);
                Assert.IsTrue(cancel.enabled);
                Assert.IsFalse(inputManager.AreApplicationShortcutsSuppressed);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                InputSystem.Update();

                Assert.AreEqual(1, cancelable.CancelCount);
                Assert.IsTrue(cancel.enabled);
            }
            finally
            {
                Object.DestroyImmediate(inputRoot);
                inputFixture.TearDown();
            }
        }

        [Test]
        public void SetTextEntryActive_Inactive_ReleasesSuppressionWithoutDisablingActions()
        {
            InputAction cancel = _inputManager.Asset.FindAction("Global/CancelOrSettings", true);
            cancel.actionMap.Enable();

            try
            {
                using OptionsBindingSession session = new OptionsBindingSession(_inputManager);

                session.SetTextEntryActive(true);

                Assert.IsTrue(cancel.enabled);
                Assert.IsTrue(_inputManager.AreApplicationShortcutsSuppressed);

                session.SetTextEntryActive(false);

                Assert.IsTrue(cancel.enabled);
                Assert.IsFalse(_inputManager.AreApplicationShortcutsSuppressed);
            }
            finally
            {
                cancel.actionMap.Disable();
            }
        }

        [Test]
        public void RestoreDefault_OneBinding_RestoresOnlySelectedAction()
        {
            InputAction troopers = _inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
            InputAction fighters = _inputManager.Asset.FindAction(
                "Strategy/ShowFighterSquadrons",
                true
            );
            troopers.ApplyBindingOverride(FindBinding(troopers, "Primary"), "<Keyboard>/n");
            fighters.ApplyBindingOverride(FindBinding(fighters, "Primary"), "<Keyboard>/m");
            using OptionsBindingSession session = new OptionsBindingSession(_inputManager);
            session.Rebuild();
            int row = session
                .Rows.Select((binding, index) => (binding, index))
                .Single(item => item.binding.Action == "Show Troopers")
                .index;

            session.RestoreDefault(row);

            Assert.IsNull(troopers.bindings[FindBinding(troopers, "Primary")].overridePath);
            Assert.AreEqual(
                "<Keyboard>/m",
                fighters.bindings[FindBinding(fighters, "Primary")].overridePath
            );
        }

        [Test]
        public void RestoreMapDefaults_Strategy_LeavesOverridesOnOtherPages()
        {
            InputAction troopers = _inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
            InputAction quickSave = _inputManager.Asset.FindAction("Global/QuickSave", true);
            troopers.ApplyBindingOverride(FindBinding(troopers, "Primary"), "<Keyboard>/n");
            quickSave.ApplyBindingOverride(FindBinding(quickSave, "Primary"), "<Keyboard>/k");
            using OptionsBindingSession session = new OptionsBindingSession(_inputManager);
            session.Rebuild();

            session.RestoreMapDefaults("Strategy");

            Assert.IsFalse(troopers.bindings.Any(binding => binding.hasOverrides));
            Assert.AreEqual(
                "<Keyboard>/k",
                quickSave.bindings[FindBinding(quickSave, "Primary")].effectivePath
            );
        }

        [Test]
        public void AuthoredChord_ModifierHeld_ConsumesPlainBaseKeyAction()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject inputRoot = new("IsolatedInputManager");
            InputManager inputManager = inputRoot.AddComponent<InputManager>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            InputAction chord = inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
            InputAction plain = inputManager.Asset.FindAction(
                "Strategy/ShowFighterSquadrons",
                true
            );
            InputActionMap strategy = chord.actionMap;
            int chordComposite = FindBinding(chord, "PrimaryChord");
            chord.ApplyBindingOverride(FindBinding(chord, "Primary"), string.Empty);
            chord.ApplyBindingOverride(
                FindPart(chord, chordComposite, "Modifier"),
                "<Keyboard>/ctrl"
            );
            chord.ApplyBindingOverride(FindPart(chord, chordComposite, "Binding"), "<Keyboard>/b");
            plain.ApplyBindingOverride(FindBinding(plain, "Primary"), "<Keyboard>/b");
            int chordCount = 0;
            int plainCount = 0;
            chord.performed += _ => chordCount++;
            plain.performed += _ => plainCount++;

            try
            {
                InputSystem.settings.shortcutKeysConsumeInput = true;
                strategy.Enable();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftCtrl));
                InputSystem.Update();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftCtrl, Key.B));
                InputSystem.Update();

                Assert.AreEqual(1, chordCount);
                Assert.AreEqual(0, plainCount);
            }
            finally
            {
                strategy.Disable();
                Object.DestroyImmediate(inputRoot);
                inputFixture.TearDown();
            }
        }

        /// <summary>
        /// Runs one capture scenario with an isolated keyboard and input asset.
        /// </summary>
        /// <param name="exercise">The scenario to exercise.</param>
        private static void WithKeyboard(
            Action<OptionsBindingSession, InputManager, Keyboard, InputTestFixture> exercise
        )
        {
            InputTestFixture fixture = new();
            fixture.Setup();
            GameObject root = new("IsolatedInputManager");
            InputManager manager = root.AddComponent<InputManager>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                using OptionsBindingSession session = new(manager);
                exercise(session, manager, keyboard, fixture);
            }
            finally
            {
                Object.DestroyImmediate(root);
                fixture.TearDown();
            }
        }

        /// <summary>
        /// Advances past Unity's interactive-rebind candidate settling interval.
        /// </summary>
        /// <param name="fixture">The isolated input clock.</param>
        private static void FinishCapture(InputTestFixture fixture)
        {
            fixture.currentTime += 0.1;
            InputSystem.Update();
        }

        /// <summary>
        /// Finds one visible binding row by its action caption.
        /// </summary>
        /// <param name="session">The binding session.</param>
        /// <param name="caption">The action caption.</param>
        /// <returns>The matching row index.</returns>
        private static int FindRow(OptionsBindingSession session, string caption)
        {
            return session
                .Rows.Select((row, index) => (row, index))
                .Single(item => item.row.Action == caption)
                .index;
        }

        /// <summary>
        /// Expects the game's logger to record a failed shortcut edit.
        /// </summary>
        private static void ExpectRebindFailure()
        {
            LogAssert.Expect(LogType.Error, new Regex("Shortcut rebinding failed:"));
        }

        private sealed class CountingCancelable : ICancelable
        {
            public int CancelCount { get; private set; }

            /// <summary>
            /// Records one application cancellation.
            /// </summary>
            /// <returns>True because the test cancellation is handled.</returns>
            public bool TryCancel()
            {
                CancelCount++;
                return true;
            }
        }

        /// <summary>
        /// Returns the default desktop shortcut modifier for the current test platform.
        /// </summary>
        /// <returns>The native keyboard modifier path.</returns>
        private static string GetPlatformModifierPath()
        {
            return Application.platform == RuntimePlatform.OSXEditor
                ? "<Keyboard>/leftMeta"
                : "<Keyboard>/ctrl";
        }

        /// <summary>
        /// Finds a top-level authored binding by name.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="name">The name.</param>
        /// <returns>The matching binding.</returns>
        private static int FindBinding(InputAction action, string name)
        {
            for (int index = 0; index < action.bindings.Count; index++)
            {
                InputBinding binding = action.bindings[index];
                if (!binding.isPartOfComposite && binding.name == name)
                    return index;
            }
            Assert.Fail($"Binding '{name}' was not found on {action}.");
            return -1;
        }

        /// <summary>
        /// Finds a named part belonging to one authored composite.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="compositeIndex">The composite index.</param>
        /// <param name="name">The name.</param>
        /// <returns>The matching part.</returns>
        private static int FindPart(InputAction action, int compositeIndex, string name)
        {
            for (int index = compositeIndex + 1; index < action.bindings.Count; index++)
            {
                InputBinding binding = action.bindings[index];
                if (!binding.isPartOfComposite)
                    break;
                if (binding.name == name)
                    return index;
            }
            Assert.Fail($"Composite part '{name}' was not found on {action}.");
            return -1;
        }
    }
}
