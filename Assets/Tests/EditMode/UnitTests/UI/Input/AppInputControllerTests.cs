using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using IDisposable = global::System.IDisposable;
using LogAssert = global::UnityEngine.TestTools.LogAssert;

namespace Rebellion.Tests.UI.Input
{
    [TestFixture]
    public class AppInputControllerTests
    {
        [Test]
        public void CancelOrSettings_Unhandled_DoesNotRaiseOptionsMenuRequest()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject root = new("AppInputControllerUnderTest");
            InputManager inputManager = root.AddComponent<InputManager>();
            AppInputController controller = root.AddComponent<AppInputController>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            int requestCount = 0;
            TestCancelable cancelable = new();
            CancelStack cancelStack = new();
            cancelStack.Register(cancelable);
            controller.OptionsMenuRequested += () => requestCount++;

            try
            {
                controller.Initialize(inputManager, cancelStack, null);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                InputSystem.Update();

                Assert.AreEqual(0, requestCount);
                Assert.AreEqual(1, cancelable.CancelCount);
            }
            finally
            {
                Object.DestroyImmediate(root);
                inputFixture.TearDown();
            }
        }

        [Test]
        public void CancelOrSettings_AlternateShiftChord_ReachesCancelStack()
        {
            using var input = new ShortcutFixture();
            var target = new TestCancelable();
            input.CancelStack.Register(target);
            var manager = input.Controller.GetComponent<InputManager>();
            var action = manager.Asset.FindAction("Global/CancelOrSettings", true);
            int chord = action.bindings.IndexOf(binding => binding.name == "SecondaryChord");
            action.ApplyBindingOverride(chord + 2, "<Keyboard>/shift");
            action.ApplyBindingOverride(chord + 1, "<Keyboard>/k");
            input.Press(Key.LeftShift, Key.K);
            Assert.AreEqual(1, target.CancelCount);
            Assert.AreEqual(0, input.MenuShortcutPerformances);
        }

        [TestCase(Key.LeftCtrl)]
        [TestCase(Key.RightAlt)]
        [TestCase(Key.LeftMeta)]
        [TestCase(Key.RightMeta)]
        public void CancelOrSettings_UnassignedModifiedEscape_IgnoresPress(Key modifier)
        {
            using var input = new ShortcutFixture();
            var target = new TestCancelable();
            input.CancelStack.Register(target);
            input.Press(modifier, Key.Escape);
            Assert.AreEqual(0, target.CancelCount);
            input.Press(Key.Escape);
            Assert.AreEqual(1, target.CancelCount);
        }

        [Test]
        public void CancelOrSettings_ExplicitAlternateEscapeChord_RequiresMatchingModifiers()
        {
            using var input = new ShortcutFixture();
            var target = new TestCancelable();
            input.CancelStack.Register(target);
            var manager = input.Controller.GetComponent<InputManager>();
            var action = manager.Asset.FindAction("Global/CancelOrSettings", true);
            int chord = action.bindings.IndexOf(binding => binding.name == "SecondaryChord");
            action.ApplyBindingOverride(chord + 2, "<Keyboard>/ctrl");
            action.ApplyBindingOverride(chord + 1, "<Keyboard>/escape");

            input.Press(Key.LeftCtrl, Key.LeftAlt, Key.Escape);
            Assert.AreEqual(0, target.CancelCount);
            input.Press(Key.RightCtrl, Key.Escape);
            Assert.AreEqual(1, target.CancelCount);
        }

        [TestCase(Key.LeftShift, "<Keyboard>/shift")]
        [TestCase(Key.LeftCtrl, "<Keyboard>/ctrl")]
        public void OpenGameMenu_ModifiedEscape_RaisesOnlyOptionsMenuRequest(
            Key modifier,
            string path
        )
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            InputSystem.settings.shortcutKeysConsumeInput = true;
            GameObject root = new("AppInputControllerUnderTest");
            InputManager inputManager = root.AddComponent<InputManager>();
            AppInputController controller = root.AddComponent<AppInputController>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            int requestCount = 0;
            TestCancelable cancelable = new();
            CancelStack cancelStack = new();
            cancelStack.Register(cancelable);
            controller.OptionsMenuRequested += () => requestCount++;

            try
            {
                controller.Initialize(inputManager, cancelStack, null);
                if (modifier != Key.LeftShift)
                {
                    var menu = inputManager.Asset.FindAction("Global/OpenGameMenu", true);
                    menu.ApplyBindingOverride(
                        menu.bindings.IndexOf(binding => binding.name == "PrimaryChord") + 2,
                        path
                    );
                }
                inputFixture.currentTime += 1;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(modifier, Key.Escape));
                InputSystem.Update();

                Assert.AreEqual(1, requestCount);
                Assert.AreEqual(0, cancelable.CancelCount);
            }
            finally
            {
                Object.DestroyImmediate(root);
                inputFixture.TearDown();
            }
        }

        [Test]
        public void CancelOrSettings_ShortcutsSuppressed_DoesNotCancel()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject root = new("AppInputControllerUnderTest");
            InputManager inputManager = root.AddComponent<InputManager>();
            AppInputController controller = root.AddComponent<AppInputController>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            TestCancelable cancelable = new();
            CancelStack cancelStack = new();
            cancelStack.Register(cancelable);

            try
            {
                controller.Initialize(inputManager, cancelStack, null);
                inputManager.SetApplicationShortcutsSuppressed(true);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                InputSystem.Update();

                Assert.AreEqual(0, cancelable.CancelCount);
            }
            finally
            {
                Object.DestroyImmediate(root);
                inputFixture.TearDown();
            }
        }

        [TestCase(Key.LeftAlt)]
        [TestCase(Key.RightShift)]
        [TestCase(Key.LeftMeta)]
        public void QuickLoad_ExtraModifier_DoesNotLoadWithEitherPreset(Key extra)
        {
            using ShortcutFixture input = new();
            InputSystem.settings.shortcutKeysConsumeInput = true;
            input.Press(extra, Key.F9);
            Assert.Zero(input.LoadRequests);
            var manager = input.Controller.GetComponent<InputManager>();
            using OptionsBindingSession session = new(manager);
            session.ApplyPreset(new UserInputSettings(), true);
            var modifier = manager
                .Asset.FindAction("Global/QuickLoad", true)
                .bindings.Any(binding => binding.effectivePath == "<Keyboard>/leftMeta")
                ? Key.LeftMeta
                : Key.LeftCtrl;
            input.Press(extra == modifier ? Key.LeftCtrl : extra, modifier, Key.L);
            Assert.Zero(input.LoadRequests);
            input.Press(modifier, Key.L);
            Assert.AreEqual(1, input.LoadRequests);
        }

        [Test]
        public void QuickLoad_WheelWithExtraModifier_DoesNotLoad()
        {
            using ShortcutFixture input = new();
            Mouse mouse = input.BindWheelToQuickLoad();
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.LeftAlt));
            InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up });
            InputSystem.Update();
            Assert.Zero(input.LoadRequests);
        }

        [TestCase(Key.Enter, "<Keyboard>/enter")]
        [TestCase(Key.NumpadEnter, "<Keyboard>/numpadEnter")]
        public void QuickLoad_EnterRebound_RespectsContextualSubmit(Key key, string path)
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject root = new("AppInputControllerUnderTest");
            try
            {
                InputManager input = root.AddComponent<InputManager>();
                AppInputController controller = root.AddComponent<AppInputController>();
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                int loads = 0;
                controller.Initialize(
                    input,
                    new CancelStack(),
                    null,
                    _ =>
                    {
                        loads++;
                        return Task.FromResult(true);
                    }
                );
                input.Asset.FindAction("Global/QuickLoad", true).ApplyBindingOverride(0, path);
                bool reserved = true;
                controller.IsKeyReserved = _ => reserved;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                InputSystem.Update();
                Assert.AreEqual(0, loads);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                reserved = false;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                InputSystem.Update();
                Assert.AreEqual(1, loads);
            }
            finally
            {
                Object.DestroyImmediate(root);
                inputFixture.TearDown();
            }
        }

        [TestCase(1, 4)]
        [TestCase(2, 2)]
        [TestCase(4, 1)]
        public void QuickLoad_OneWheelStep_RequestsOneLoad(int updates, int packets)
        {
            using ShortcutFixture input = new();
            Mouse mouse = input.BindWheelToQuickLoad();
            for (int frame = 0; frame < updates; frame++)
            {
                for (int packet = 0; packet < packets; packet++)
                    InputSystem.QueueStateEvent(
                        mouse,
                        new MouseState { scroll = Vector2.up * 0.25f }
                    );
                InputSystem.Update();
                Assert.AreEqual((frame + 1) / updates, input.LoadRequests);
            }
        }

        [Test]
        public void QuickLoad_PartialWheelCrossesButtonThresholdInSameUpdate_RequestsOneLoad()
        {
            using ShortcutFixture input = new();
            Mouse mouse = input.BindWheelToQuickLoad();
            MouseState quarter = new() { scroll = Vector2.up * 0.25f };
            for (int frame = 0; frame < 3; frame++)
            {
                InputSystem.QueueStateEvent(mouse, quarter);
                InputSystem.Update();
            }
            Assert.Zero(input.LoadRequests);
            // Interleave a keyboard event so Unity delivers two distinct mouse packets.
            InputSystem.QueueStateEvent(mouse, quarter);
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            InputSystem.QueueStateEvent(mouse, quarter);
            InputSystem.Update();
            Assert.AreEqual(1, input.LoadRequests);
        }

        [TestCase(0.75f, 0)]
        [TestCase(1.75f, 1)]
        public void QuickLoad_UnassignedReverseScroll_DiscardsPartialStep(
            float initial,
            int expected
        )
        {
            using ShortcutFixture input = new();
            Mouse mouse = input.BindWheelToQuickLoad();
            InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up * initial });
            // Keep the opposite packets distinct even when the device merges adjacent motion.
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.down });
            InputSystem.Update();
            InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up * 0.25f });
            InputSystem.Update();
            Assert.AreEqual(expected, input.LoadRequests);
        }

        [Test]
        public void QuickLoad_MenuOpensDuringScroll_DiscardsPendingWheelCommand()
        {
            using ShortcutFixture input = new();
            Mouse mouse = input.BindWheelToQuickLoad();
            input.Controller.OptionsMenuRequested += () =>
                input.Controller.PushContext(InputContext.Menu);
            InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up });
            InputSystem.QueueStateEvent(
                Keyboard.current,
                new KeyboardState(Key.LeftShift, Key.Escape)
            );
            InputSystem.Update();
            Assert.AreEqual(1, input.MenuShortcutPerformances);
            Assert.Zero(input.LoadRequests);
        }

        [Test]
        public void QuickLoad_ContextChangesInEarlierUpdateCallback_CancelsPendingLoad()
        {
            using ShortcutFixture input = new();
            Mouse mouse = input.BindWheelToQuickLoad();
            void OpenMenu() => input.Controller.PushContext(InputContext.Menu);
            InputSystem.onAfterUpdate += OpenMenu;
            try
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up });
                InputSystem.Update();
                Assert.Zero(input.LoadRequests);
            }
            finally
            {
                InputSystem.onAfterUpdate -= OpenMenu;
            }
        }

        [Test]
        public void QuickLoad_Performed_RoutesThroughSavedGameTransition()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject root = new("AppInputControllerUnderTest");
            InputManager inputManager = root.AddComponent<InputManager>();
            AppInputController controller = root.AddComponent<AppInputController>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            string requestedSave = null;

            try
            {
                controller.Initialize(
                    inputManager,
                    new CancelStack(),
                    null,
                    fileName =>
                    {
                        requestedSave = fileName;
                        return Task.FromResult(true);
                    }
                );
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F9));
                InputSystem.Update();

                Assert.AreEqual(SaveGameManager.QuickSaveFileName, requestedSave);
            }
            finally
            {
                Object.DestroyImmediate(root);
                inputFixture.TearDown();
            }
        }

        [Test]
        public async Task QuickLoad_CanceledPersistenceRequest_DoesNotEscapeInputCallbackAsync()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject root = new("AppInputControllerUnderTest");
            InputManager inputManager = root.AddComponent<InputManager>();
            AppInputController controller = root.AddComponent<AppInputController>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            TaskCompletionSource<bool> completion = new();
            int requestCount = 0;

            try
            {
                controller.Initialize(
                    inputManager,
                    new CancelStack(),
                    null,
                    _ =>
                    {
                        requestCount++;
                        return completion.Task;
                    }
                );
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F9));
                InputSystem.Update();
                Assert.AreEqual(1, requestCount);
                Assert.IsFalse(completion.Task.IsCompleted);

                completion.SetCanceled();
                await Task.Yield();

                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                Object.DestroyImmediate(root);
                inputFixture.TearDown();
            }
        }

        [TestCase("QuickLoad", Key.Enter, "<Keyboard>/enter")]
        [TestCase("QuickSave", Key.Space, "<Keyboard>/space")]
        public void GameplayShortcut_WhileInMenu_LeavesSubmitAvailable(
            string action,
            Key key,
            string path
        )
        {
            using var input = new ShortcutFixture();
            InputManager manager = input.Controller.GetComponent<InputManager>();
            manager.Asset.FindAction("Global/" + action, true).ApplyBindingOverride(0, path);
            input.Controller.PushContext(InputContext.Menu);
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
            InputSystem.Update();
            Assert.AreEqual(0, input.LoadRequests);
            Assert.IsFalse(UIInputFocus.ConsumedSubmitOrCancel);

            input.Controller.PopContext();
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            InputSystem.Update();
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
            InputSystem.Update();
            Assert.IsTrue(UIInputFocus.ConsumedSubmitOrCancel);
        }

        [Test]
        public void QuickLoad_MenuContext_BlocksLoadingUntilPreviousContextIsRestored()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject root = new("AppInputControllerUnderTest");
            InputManager inputManager = root.AddComponent<InputManager>();
            AppInputController controller = root.AddComponent<AppInputController>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            int loads = 0;
            try
            {
                controller.Initialize(
                    inputManager,
                    new CancelStack(),
                    null,
                    _ =>
                    {
                        loads++;
                        return Task.FromResult(true);
                    }
                );
                controller.SetContext(InputContext.Strategy);
                controller.PushContext(InputContext.Menu);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F9));
                InputSystem.Update();

                Assert.AreEqual(0, loads);
                controller.PopContext();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F9));
                InputSystem.Update();
                Assert.AreEqual(1, loads);
            }
            finally
            {
                Object.DestroyImmediate(root);
                inputFixture.TearDown();
            }
        }

        [Test]
        public void SuppressApplicationShortcuts_SameChordInBattle_OnlyActiveMapConsumesInput()
        {
            using var input = new ShortcutFixture();
            InputSystem.settings.shortcutKeysConsumeInput = true;
            var manager = input.Controller.GetComponent<InputManager>();
            var menu = manager.Asset.FindAction("Global/OpenGameMenu", true);
            int chord = menu.bindings.IndexOf(binding => binding.name == "PrimaryChord");
            menu.ApplyBindingOverride(chord + 1, "<Keyboard>/tab");
            var tactical = manager.Asset.FindActionMap("Tactical", true);
            int previous = 0;
            tactical.FindAction("PreviousShip", true).performed += _ => previous++;
            var target = new TestCancelable();
            input.CancelStack.Register(target);
            using (manager.SuppressApplicationShortcuts())
            {
                tactical.Enable();
                input.Press(Key.LeftShift, Key.Tab);
                tactical.Disable();
            }
            Assert.AreEqual(1, previous);
            Assert.Zero(input.MenuShortcutPerformances);
            input.Press(Key.Escape);
            input.Press(Key.LeftShift, Key.Tab);
            Assert.AreEqual(1, target.CancelCount);
            Assert.AreEqual(1, input.MenuShortcutPerformances);
        }

        [Test]
        public void SuppressApplicationShortcuts_ControllerDetached_DoesNotResurrectGlobalActions()
        {
            using var input = new ShortcutFixture();
            var manager = input.Controller.GetComponent<InputManager>();
            using (manager.SuppressApplicationShortcuts())
                input.Controller.Initialize(null, input.CancelStack, null);
            Assert.IsFalse(manager.Asset.FindActionMap("Global", true).enabled);
            input.Controller.Initialize(manager, input.CancelStack, null);
            Assert.IsTrue(manager.Asset.FindActionMap("Global", true).enabled);
        }

        [Test]
        public void QuickLoad_OverlappingShortcutOwners_BlocksUntilBothRelease()
        {
            InputTestFixture inputFixture = new();
            inputFixture.Setup();
            GameObject root = new("AppInputControllerUnderTest");
            InputManager inputManager = root.AddComponent<InputManager>();
            AppInputController controller = root.AddComponent<AppInputController>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            int loads = 0;
            IDisposable first = null;
            IDisposable second = null;
            try
            {
                controller.Initialize(
                    inputManager,
                    new CancelStack(),
                    null,
                    _ =>
                    {
                        loads++;
                        return Task.FromResult(true);
                    }
                );
                first = inputManager.SuppressApplicationShortcuts();
                second = inputManager.SuppressApplicationShortcuts();
                first.Dispose();
                first.Dispose();

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F9));
                InputSystem.Update();

                Assert.AreEqual(0, loads);
                second.Dispose();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F9));
                InputSystem.Update();
                Assert.AreEqual(1, loads);
            }
            finally
            {
                first?.Dispose();
                second?.Dispose();
                Object.DestroyImmediate(root);
                inputFixture.TearDown();
            }
        }

        [Test]
        public void GetSlowerGameSpeed_SupportedSpeeds_StepsTowardPaused()
        {
            Assert.AreEqual(
                TickSpeed.Medium,
                AppInputController.GetSlowerGameSpeed(TickSpeed.Fast)
            );
            Assert.AreEqual(
                TickSpeed.Slow,
                AppInputController.GetSlowerGameSpeed(TickSpeed.Medium)
            );
            Assert.AreEqual(
                TickSpeed.VerySlow,
                AppInputController.GetSlowerGameSpeed(TickSpeed.Slow)
            );
            Assert.AreEqual(
                TickSpeed.Paused,
                AppInputController.GetSlowerGameSpeed(TickSpeed.VerySlow)
            );
            Assert.AreEqual(
                TickSpeed.Paused,
                AppInputController.GetSlowerGameSpeed(TickSpeed.Paused)
            );
        }

        [Test]
        public void GetFasterGameSpeed_SupportedSpeeds_StepsTowardFast()
        {
            Assert.AreEqual(
                TickSpeed.VerySlow,
                AppInputController.GetFasterGameSpeed(TickSpeed.Paused)
            );
            Assert.AreEqual(
                TickSpeed.Slow,
                AppInputController.GetFasterGameSpeed(TickSpeed.VerySlow)
            );
            Assert.AreEqual(
                TickSpeed.Medium,
                AppInputController.GetFasterGameSpeed(TickSpeed.Slow)
            );
            Assert.AreEqual(
                TickSpeed.Fast,
                AppInputController.GetFasterGameSpeed(TickSpeed.Medium)
            );
            Assert.AreEqual(TickSpeed.Fast, AppInputController.GetFasterGameSpeed(TickSpeed.Fast));
        }

        [Test]
        [Category("RequiresMedia")]
        public void ShortcutsSuppressed_LoadingScreen_BlocksCampaignAndGlobalKeysUntilHandoff()
        {
            using ShortcutFixture input = new();
            try
            {
                LoadingScreenController.ShowStartupFailure(
                    new System.IO.IOException("Test failure")
                );
                UnityEngine.Object.FindAnyObjectByType<LoadingScreenView>().ShowReady();
                Assert.IsTrue(input.Controller.ShortcutsSuppressed);
                input.Press(Key.F9);
                Assert.Zero(input.LoadRequests);
            }
            finally
            {
                var loading = UnityEngine.Object.FindAnyObjectByType<LoadingScreenController>();
                if (loading != null)
                    UnityEngine.Object.DestroyImmediate(loading.gameObject);
            }
            Assert.IsFalse(input.Controller.ShortcutsSuppressed);
            input.Press(Key.F9);
            Assert.AreEqual(1, input.LoadRequests);
        }

        [Test]
        public void SuppressShortcuts_MenuShortcut_WaitsForLeaseRelease()
        {
            using ShortcutFixture input = new();
            int requests = 0;
            input.Controller.OptionsMenuRequested += () => requests++;
            IDisposable lease = input.Controller.SuppressShortcuts();

            input.Press(Key.LeftShift, Key.Escape);
            Assert.AreEqual(1, input.MenuShortcutPerformances);
            Assert.Zero(requests);
            lease.Dispose();
            Assert.IsFalse(input.Controller.ShortcutsSuppressed);
            Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
            input.Press(Key.LeftShift, Key.Escape);

            Assert.AreEqual(2, input.MenuShortcutPerformances);
            Assert.AreEqual(1, requests);
        }

        [Test]
        public void SuppressShortcuts_ConcurrentLeases_ReleasingOnePreservesOtherOwner()
        {
            using ShortcutFixture input = new();
            IDisposable first = input.Controller.SuppressShortcuts();
            IDisposable second = input.Controller.SuppressShortcuts();
            first.Dispose();
            first.Dispose();

            input.Press(Key.F9);
            Assert.Zero(input.LoadRequests);
            second.Dispose();
            input.Press(Key.F9);

            Assert.AreEqual(1, input.LoadRequests);
        }

        [Test]
        public void SuppressShortcuts_Cancel_StillReachesModalCancellationOwner()
        {
            using ShortcutFixture input = new();
            TestCancelable cancelable = new();
            input.CancelStack.Register(cancelable);
            using IDisposable lease = input.Controller.SuppressShortcuts();

            input.Press(Key.Escape);

            Assert.AreEqual(1, cancelable.CancelCount);
        }

        [Test]
        public void SuppressShortcuts_ContextReplaced_DoesNotRestoreObsoleteContext()
        {
            using ShortcutFixture input = new();
            IDisposable lease = input.Controller.SuppressShortcuts();
            input.Controller.SetContext(InputContext.Menu);

            lease.Dispose();
            input.Press(Key.F9);

            Assert.Zero(input.LoadRequests);
        }

        private sealed class ShortcutFixture : IDisposable
        {
            private readonly InputTestFixture _input = new();
            private readonly GameObject _root;
            private readonly Keyboard _keyboard;

            public AppInputController Controller { get; }
            public CancelStack CancelStack { get; } = new();
            public int LoadRequests { get; private set; }
            public int MenuShortcutPerformances { get; private set; }

            /// <summary>
            /// Creates an isolated keyboard and the application shortcut owner.
            /// </summary>
            public ShortcutFixture()
            {
                _input.Setup();
                _root = new GameObject("Shortcut suppression test");
                InputManager manager = _root.AddComponent<InputManager>();
                Controller = _root.AddComponent<AppInputController>();
                _keyboard = InputSystem.AddDevice<Keyboard>();
                Controller.Initialize(
                    manager,
                    CancelStack,
                    null,
                    _ =>
                    {
                        LoadRequests++;
                        return Task.FromResult(true);
                    }
                );
                manager.Asset.FindAction("Global/OpenGameMenu").performed += _ =>
                    MenuShortcutPerformances++;
            }

            /// <summary>
            /// Routes upward wheel gestures through the actual global load callback.
            /// </summary>
            /// <returns>The mouse sending the gestures.</returns>
            public Mouse BindWheelToQuickLoad()
            {
                InputSystem.settings.shortcutKeysConsumeInput = true;
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                _root
                    .GetComponent<InputManager>()
                    .Asset.FindAction("Global/QuickLoad", true)
                    .ApplyBindingOverride(0, "<Mouse>/scroll/up");
                return mouse;
            }

            /// <summary>
            /// Sends fresh, ordered key presses through the configured input action asset.
            /// </summary>
            /// <param name="keys">The keys to press together.</param>
            public void Press(params Key[] keys)
            {
                foreach (Key key in keys)
                {
                    _input.currentTime += 0.01;
                    _input.Press(_keyboard[key]);
                }
                for (int index = keys.Length - 1; index >= 0; index--)
                {
                    _input.currentTime += 0.01;
                    _input.Release(_keyboard[keys[index]]);
                }
            }

            /// <summary>
            /// Releases the owned input controller and restores the input test environment.
            /// </summary>
            public void Dispose()
            {
                Object.DestroyImmediate(_root);
                _input.TearDown();
            }
        }

        private sealed class TestCancelable : ICancelable
        {
            public int CancelCount { get; private set; }

            /// <summary>
            /// Attempts cancel.
            /// </summary>
            /// <returns>True when the operation succeeds; otherwise false.</returns>
            public bool TryCancel()
            {
                CancelCount++;
                return true;
            }
        }
    }
}
