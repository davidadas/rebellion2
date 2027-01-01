using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.OptionsMenu
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class OptionsMenuControllerTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/OptionsMenu/OptionsMenu.prefab";

        private GameObject _bootstrapObject;
        private GameObject _windowRoot;
        private AppBootstrap _bootstrap;
        private UIWindowManager _windowManager;
        private OptionsMenuController _controller;
        private SaveGameManager _saveGameManager;
        private string _saveDirectoryPath;
        private int _dirtyCount;
        private bool _failNextDirty;
        private bool _loadResult;
        private bool _menuOpenWhenLoadCalled;
        private string _loadedFileName;
        private string _testModDirectoryPath;
        private TaskCompletionSource<bool> _saveCompletion;
        private TaskCompletionSource<bool> _loadCompletion;
        private int _saveRequests;
        private string _testPackDirectoryPath;
        private string _approvalsPath;
        private byte[] _previousApprovals;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dirtyCount = 0;
            _failNextDirty = false;
            _loadResult = false;
            _menuOpenWhenLoadCalled = false;
            _loadedFileName = null;
            _saveCompletion = null;
            _loadCompletion = null;
            _saveRequests = 0;
            _loadResult = false;
            _menuOpenWhenLoadCalled = false;
            _loadedFileName = null;
            DestroyAudioManagers();
            GameLaunchContext.Reset(TestContent.Pack);
            _saveDirectoryPath = Path.Combine(
                Path.GetTempPath(),
                nameof(OptionsMenuControllerTests),
                Guid.NewGuid().ToString("N")
            );
            _saveGameManager = new SaveGameManager(_saveDirectoryPath);

            _bootstrapObject = new GameObject("OptionsBootstrapUnderTest");
            _bootstrapObject.SetActive(false);
            _bootstrap = _bootstrapObject.AddComponent<AppBootstrap>();
            UIComponentTestHelper.InvokeLifecycle(_bootstrap, "InitializeRuntimeCore");

            _windowRoot = new GameObject(
                "OptionsWindowRootUnderTest",
                typeof(RectTransform),
                typeof(UIWindowManager)
            );
            _windowManager = _windowRoot.GetComponent<UIWindowManager>();
            _windowManager.SetContentSource(_bootstrap.GetContentAssets());
            _controller = CreateController(GetPrefab());
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_approvalsPath != null)
            {
                if (_previousApprovals == null)
                    File.Delete(_approvalsPath);
                else
                    File.WriteAllBytes(_approvalsPath, _previousApprovals);
                _approvalsPath = null;
            }
            _controller?.Dispose();
            LoadingScreenController loadingController =
                UnityEngine.Object.FindAnyObjectByType<LoadingScreenController>(
                    FindObjectsInactive.Include
                );
            if (loadingController != null)
                UnityEngine.Object.DestroyImmediate(loadingController.gameObject);
            if (_bootstrap != null)
                UIComponentTestHelper.InvokeLifecycle(_bootstrap, "ReleaseRuntimeServices");
            if (_windowRoot != null)
                UnityEngine.Object.DestroyImmediate(_windowRoot);
            if (_bootstrapObject != null)
                UnityEngine.Object.DestroyImmediate(_bootstrapObject);

            DestroyAudioManagers();
            if (Directory.Exists(_saveDirectoryPath))
                Directory.Delete(_saveDirectoryPath, true);
            if (Directory.Exists(_testModDirectoryPath))
                Directory.Delete(_testModDirectoryPath, true);
            if (Directory.Exists(_testPackDirectoryPath))
                Directory.Delete(_testPackDirectoryPath, true);
            GameLaunchContext.Reset(TestContent.Pack);
        }

        [Test]
        public void HandleBackToGame_DiscardDuringCapture_RestoresAllBindings()
        {
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            var view = OpenStrategyControls();
            var manager = _bootstrap.GetInputManager();
            var speed = manager.Asset.FindAction("Strategy/IncreaseGameSpeed", true);
            string CurrentBindings() =>
                string.Join(";", speed.bindings.Select(b => b.effectivePath));
            string original = CurrentBindings();
            var preset = view.Controls.GetComponentInChildren<TMP_Dropdown>(true);
            var dialog = GetField<ConfirmationDialogView>(view, "_confirmDialog");
            var yes = GetField<Button>(dialog, "confirmButton");
            preset.value = 1;
            yes.onClick.Invoke();
            _controller.RenderWindows();
            Assert.AreNotEqual(original, CurrentBindings());
            GetRebindBadge(view, "Increase Game Speed").onClick.Invoke();
            GetField<Button>(view, "_backToGameButton").onClick.Invoke();
            Assert.IsTrue(dialog.gameObject.activeSelf);
            yes.onClick.Invoke();
            Assert.IsFalse(_controller.IsOpen);
            Assert.AreEqual(original, CurrentBindings());
        }

        [Test]
        public void HandleQuitRequested_ConfirmWhileListening_DoesNotRebind()
        {
            var fixture = new InputTestFixture();
            fixture.Setup();
            try
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var view = OpenStrategyControls();
                var manager = _bootstrap.GetInputManager();
                string original = manager.SaveBindingOverrides();
                GetRebindBadge(view, "Increase Game Speed").onClick.Invoke();
                GetField<Button>(view, "_quitButton").onClick.Invoke();
                Assert.IsTrue(
                    GetField<ConfirmationDialogView>(view, "_confirmDialog").gameObject.activeSelf
                );
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.K));
                InputSystem.Update();
                fixture.currentTime += 0.15;
                InputSystem.Update();
                Assert.AreEqual(original, manager.SaveBindingOverrides());
            }
            finally
            {
                _controller.Close();
                fixture.TearDown();
            }
        }

        [TestCase(0, false, false, false, false)]
        [TestCase(0, false, true, false, false)]
        [TestCase(0, true, false, false, false)]
        [TestCase(0, true, true, false, false)]
        [TestCase(1, false, false, false, false)]
        [TestCase(1, false, true, false, false)]
        [TestCase(1, true, false, false, false)]
        [TestCase(1, true, true, false, false)]
        [TestCase(2, false, false, false, false)]
        [TestCase(2, false, true, false, false)]
        [TestCase(2, true, false, false, false)]
        [TestCase(2, true, true, false, false)]
        [TestCase(0, true, false, true, false)]
        [TestCase(2, false, true, true, false)]
        [TestCase(0, true, false, false, true)]
        public void HandleModMove_MissingRelease_PreservesItsSelectionAndPriority(
            int missingIndex,
            bool pinned,
            bool earlier,
            bool newlyEnabled,
            bool disabled
        )
        {
            PrepareReleaseMembership(true, additionalRelease: false);
            var pack = _bootstrap.GetContentPack();
            string modsRoot = ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath);
            _testPackDirectoryPath = Path.Combine(
                modsRoot,
                "ordering-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_testPackDirectoryPath);
            File.WriteAllText(
                Path.Combine(_testPackDirectoryPath, "pack.xml"),
                "<ContentPackage Type='Mod'><ID>healthy-second</ID><DisplayName>Healthy second</DisplayName><Version>1.0.0</Version><BasePackID>"
                    + pack.Definition.ID
                    + "</BasePackID><BasePackVersion>"
                    + pack.Definition.Version
                    + "</BasePackVersion></ContentPackage>"
            );
            var order = new List<string> { "versioned-selection", "healthy-second" };
            order.Insert(missingIndex, "missing-selection");
            if (newlyEnabled)
                order.Remove("healthy-second");
            int savedMissingIndex = order.IndexOf("missing-selection");
            var selection = _bootstrap.GetUserSettingsManager().Settings.Content;
            selection.SetModLoadOrder(
                pack.Definition.ID,
                order,
                order.Select(id =>
                    id == "missing-selection"
                        ? pinned
                            ? "2.0.0"
                            : null
                        : "1.0.0"
                ),
                pack.Definition.Version
            );
            if (disabled)
                selection.SetModLoadOrder(
                    pack.Definition.ID,
                    new[] { "missing-selection" },
                    new string[] { pinned ? "2.0.0" : null },
                    pack.Definition.Version,
                    preferredModIDs: order
                );
            selection.DisabledModIDs = Array.Empty<string>();
            _controller.Dispose();
            _controller = CreateController(GetPrefab());
            var window = OpenAndRender(OptionsMenuTab.Mods);
            if (newlyEnabled)
            {
                window
                    .GetComponentsInChildren<SortableRowView>()
                    .Single(row => row.ItemID == "healthy-second")
                    .Trailing.GetComponentInChildren<Button>()
                    .onClick.Invoke();
                _controller.RenderWindows();
            }
            SortableRowView[] cards = window.GetComponentsInChildren<SortableRowView>();
            var source = cards.Single(row =>
                row.ItemID == (earlier ? "healthy-second" : "versioned-selection")
            );
            var target = cards.Single(row =>
                row.ItemID == (earlier ? "versioned-selection" : "healthy-second")
            );
            var pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    source.Rect.TransformPoint(source.Rect.rect.center)
                ),
                pointerPressRaycast = new RaycastResult { gameObject = source.gameObject },
            };
            source.OnBeginDrag(pointer);
            Vector2 dropPoint = target.Rect.rect.center;
            dropPoint.y += (earlier ? 0.25f : -0.25f) * target.Rect.rect.height;
            pointer.position = RectTransformUtility.WorldToScreenPoint(
                null,
                target.Rect.TransformPoint(dropPoint)
            );
            source.OnDrag(pointer);
            source.OnEndDrag(pointer);
            _controller.RenderWindows();
            var missing = window
                .GetComponentsInChildren<SortableRowView>()
                .Single(row => row.ItemID == "missing-selection");
            Assert.That(missing.Trailing.GetComponentInChildren<HelpTooltipView>(), Is.Not.Null);
            Assert.That(
                selection.GetModLoadOrder(pack.Definition.ID, pack.Definition.Version),
                Is.EqualTo(disabled ? new[] { "missing-selection" } : order.ToArray())
            );
            string restored = Path.Combine(modsRoot, "restored-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(restored);
                File.WriteAllText(
                    Path.Combine(restored, "pack.xml"),
                    "<ContentPackage Type='Mod'><ID>missing-selection</ID><DisplayName>Restored selection</DisplayName><Version>"
                        + (pinned ? "2.0.0" : "1.0.0")
                        + "</Version><BasePackID>"
                        + pack.Definition.ID
                        + "</BasePackID><BasePackVersion>"
                        + pack.Definition.Version
                        + "</BasePackVersion></ContentPackage>"
                );
                for (int toggle = 0; toggle < 2; toggle++)
                {
                    window
                        .GetComponentsInChildren<SortableRowView>()
                        .Single(row => row.ItemID == "versioned-selection")
                        .Trailing.GetComponentInChildren<Button>()
                        .onClick.Invoke();
                    _controller.RenderWindows();
                }
                string[] expected = savedMissingIndex switch
                {
                    0 => new[] { "missing-selection", "healthy-second", "versioned-selection" },
                    1 => new[] { "healthy-second", "missing-selection", "versioned-selection" },
                    _ => new[] { "healthy-second", "versioned-selection", "missing-selection" },
                };
                Assert.That(
                    window.GetComponentsInChildren<SortableRowView>().Select(row => row.ItemID),
                    Is.EqualTo(expected)
                );
            }
            finally
            {
                if (Directory.Exists(restored))
                    Directory.Delete(restored, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Open_MissingRememberedMod_KeepsOtherModsAndAllowsDisablingTheMissingSelection(
            bool versioned
        )
        {
            PrepareReleaseMembership(true, additionalRelease: false);
            var pack = _bootstrap.GetContentPack();
            var selection = _bootstrap.GetUserSettingsManager().Settings.Content;
            selection.SetModLoadOrder(
                pack.Definition.ID,
                new[] { "missing-selection", "versioned-selection" },
                new string[] { versioned ? "2.0.0" : null, "1.0.0" },
                pack.Definition.Version
            );
            selection.DisabledModIDs = new[] { "missing-selection" };
            _controller.Dispose();
            _controller = CreateController(GetPrefab());
            var window = OpenAndRender(OptionsMenuTab.Mods);
            var rows = window.GetComponentsInChildren<SortableRowView>();
            Assert.That(rows.Select(row => row.ItemID), Does.Contain("versioned-selection"));
            var missing = rows.Single(row => row.ItemID == "missing-selection");
            var toggle = missing.Trailing.GetComponentInChildren<Button>();
            Assert.That(toggle.interactable, Is.True);
            Assert.That(
                missing.GetComponentsInChildren<TMP_Text>().Select(text => text.text),
                Has.Some.Contains("ON")
            );
            toggle.onClick.Invoke();
            _controller.RenderWindows();
            missing = window
                .GetComponentsInChildren<SortableRowView>()
                .Single(row => row.ItemID == "missing-selection");
            Assert.That(
                missing.GetComponentsInChildren<TMP_Text>().Select(text => text.text),
                Has.Some.Contains("OFF")
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Open_ArchivedPackRelease_OffersOnlyReleasesStillRecordedAsInstalled(
            bool installed
        )
        {
            _controller.Dispose();
            var pack = _bootstrap.GetContentPack();
            string registryPath = ContentInstallationRegistry.GetPath(pack.ContentRootPath);
            string previousRegistry = File.Exists(registryPath)
                ? File.ReadAllText(registryPath)
                : null;
            _testPackDirectoryPath = Path.Combine(
                ContentInstallationRegistry.GetStateRoot(pack.ContentRootPath),
                "retained",
                "options-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_testPackDirectoryPath);
            var old = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                Path.Combine(pack.PackRootPath, "pack.xml")
            );
            old.DisplayName = "Archived options fixture";
            old.Version = "8.0.0";
            ContentDefinitionSerializer.Serialize(
                Path.Combine(_testPackDirectoryPath, "pack.xml"),
                old
            );
            try
            {
                if (installed)
                {
                    var registry = ContentInstallationRegistry.Read(pack.ContentRootPath);
                    registry.Packages = registry
                        .Packages.Append(
                            new InstalledModPackage
                            {
                                PackageID = "Fixture-Archived",
                                Version = old.Version,
                                Content = new[]
                                {
                                    new InstalledModContent
                                    {
                                        ID = old.ID,
                                        Version = old.Version,
                                        IsPack = true,
                                    },
                                },
                            }
                        )
                        .ToArray();
                    registry.Write(pack.ContentRootPath);
                }
                _bootstrap
                    .GetUserSettingsManager()
                    .Settings.Content.SetActivePack(
                        pack.Definition.ID,
                        pack.Definition.Version,
                        null
                    );
                _controller = CreateController(GetPrefab());
                var window = OpenAndRender(OptionsMenuTab.Mods);
                var caption = GetField<TextMeshProUGUI>(window, "_contentPackValueField");
                var next = GetField<Button>(window, "_contentPackNextButton");
                int packCount = ContentPackLoader
                    .DiscoverInstalledPacks(pack.ContentRootPath, includeInstalledReleases: true)
                    .Count;
                var labels = new List<string>();
                for (int index = 0; index < packCount; index++)
                {
                    next.onClick.Invoke();
                    _controller.RenderWindows();
                    labels.Add(caption.text);
                }

                string archivedLabel = $"{old.DisplayName} {old.Version}";
                Assert.That(
                    labels,
                    installed ? Does.Contain(archivedLabel) : Does.Not.Contain(archivedLabel)
                );
            }
            finally
            {
                if (previousRegistry == null)
                    File.Delete(registryPath);
                else
                    File.WriteAllText(registryPath, previousRegistry);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Open_SelectedPackRetained_ShowsItsMods(bool managed)
        {
            _controller.Dispose();
            ContentPack pack = _bootstrap.GetContentPack();
            string originalVersion = pack.Definition.Version;
            string selectedVersion = "8.0.0";
            string modID = "retained-selection-" + Guid.NewGuid().ToString("N");
            try
            {
                pack.Definition.Version = selectedVersion;
                _testPackDirectoryPath = managed
                    ? Path.Combine(
                        ContentInstallationRegistry.GetStateRoot(pack.ContentRootPath),
                        "retained",
                        modID
                    )
                    : Path.Combine(
                        ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                        ".versions",
                        modID
                    );
                Directory.CreateDirectory(_testPackDirectoryPath);
                ContentDefinitionSerializer.Serialize(
                    Path.Combine(_testPackDirectoryPath, "pack.xml"),
                    pack.Definition
                );
                _testModDirectoryPath = Path.Combine(
                    ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                    modID
                );
                Directory.CreateDirectory(_testModDirectoryPath);
                File.WriteAllText(
                    Path.Combine(_testModDirectoryPath, "mod.xml"),
                    $"<ContentModDefinition><ID>{modID}</ID><DisplayName>Retained selection</DisplayName><Version>1.0.0</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{selectedVersion}</BasePackVersion></ContentModDefinition>"
                );
                var selection = _bootstrap.GetUserSettingsManager().Settings.Content;
                selection.ActivePackID = pack.Definition.ID;
                selection.ActivePackVersion = selectedVersion;
                selection.SetModLoadOrder(
                    pack.Definition.ID,
                    new[] { modID },
                    new[] { "1.0.0" },
                    selectedVersion
                );
                _controller = CreateController(GetPrefab());

                OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);

                Assert.That(
                    GetField<TextMeshProUGUI>(view, "_contentPackValueField").text,
                    Does.Contain(selectedVersion)
                );
                Assert.That(
                    view.GetComponentsInChildren<SortableRowView>().Select(row => row.ItemID),
                    Does.Contain(modID)
                );
            }
            finally
            {
                pack.Definition.Version = originalVersion;
            }
        }

        [Test]
        public void HandleTabSelected_ListeningForShortcut_ReleasesKeyboardBeforeLeavingControls()
        {
            InputTestFixture fixture = new();
            fixture.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                OptionsMenuView view = OpenStrategyControls();
                InputManager manager = _bootstrap.GetInputManager();
                string previous = manager.SaveBindingOverrides();
                GetRebindBadge(view, "Increase Game Speed").onClick.Invoke();
                _controller.RenderWindows();
                Button reset = GetField<Button>(view, "_defaultsButton");
                Assert.IsFalse(reset.interactable);
                GetField<Button[]>(view, "_tabButtons")[(int)OptionsMenuTab.Graphics]
                    .onClick.Invoke();
                _controller.RenderWindows();
                Assert.IsTrue(GetField<GameObject>(view, "_graphicsPage").activeSelf);
                Assert.IsTrue(reset.interactable);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.K));
                InputSystem.Update();
                fixture.currentTime += 0.1;
                InputSystem.Update();
                Assert.AreEqual(previous, manager.SaveBindingOverrides());
                Assert.IsFalse(manager.AreApplicationShortcutsSuppressed);
            }
            finally
            {
                _controller.Close();
                fixture.TearDown();
            }
        }

        [Test]
        public void HandleDefaults_SearchResults_DisablesTabResetUntilCleared()
        {
            OptionsMenuView view = OpenStrategyControls();
            Button reset = GetField<Button>(view, "_defaultsButton");
            var search = view.Controls.GetComponentInChildren<TMP_InputField>(true);
            var confirmation = view.GetComponentInChildren<ConfirmationDialogView>(true);
            Assert.IsTrue(reset.interactable);
            search.text = "quick save";
            Assert.IsFalse(reset.interactable);
            reset.onClick.Invoke();
            Assert.IsFalse(confirmation.gameObject.activeSelf);
            search.text = string.Empty;
            Assert.IsTrue(reset.interactable);
            reset.onClick.Invoke();
            Assert.IsTrue(confirmation.gameObject.activeSelf);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Close_UnappliedPreset_RestoresShortcutsBeforeReopening(bool windowDestroyed)
        {
            OptionsMenuView view = OpenStrategyControls();
            var input = _bootstrap.GetInputManager();
            string previous = input.SaveBindingOverrides();
            var preset = view.Controls.GetComponentInChildren<TMP_Dropdown>(true);
            int selected = preset.value;
            preset.value = 1 - selected;
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ConfirmButtonImage")
                .onClick.Invoke();
            _controller.RenderWindows();
            Assert.AreNotEqual(selected, preset.value);
            Assert.AreNotEqual(previous, input.SaveBindingOverrides());

            if (windowDestroyed)
                _windowManager.DestroyWindow(view.GetComponent<UIWindow>());
            else
                _controller.Close();

            Assert.AreEqual(previous, input.SaveBindingOverrides());
            OptionsMenuView reopened = OpenStrategyControls();
            Assert.AreEqual(
                selected,
                reopened.Controls.GetComponentInChildren<TMP_Dropdown>(true).value
            );
        }

        [Test]
        public void ApplyPreset_ConfirmedChoice_RestoresChosenKeysOnTabReset()
        {
            OptionsMenuView view = OpenStrategyControls();
            Button ButtonNamed(string name) =>
                view.GetComponentsInChildren<Button>(true).Single(button => button.name == name);
            InputAction quickSave = _bootstrap
                .GetInputManager()
                .Asset.FindAction("Global/QuickSave", true);
            string previous = quickSave.bindings[0].effectivePath;
            TMP_Dropdown preset = view.Controls.GetComponentInChildren<TMP_Dropdown>(true);
            preset.value = 1;
            ButtonNamed("CancelButtonImage").onClick.Invoke();
            Assert.AreEqual(previous, quickSave.bindings[0].effectivePath);
            Assert.AreEqual(0, preset.value);
            preset.value = 1;
            ButtonNamed("ConfirmButtonImage").onClick.Invoke();
            _controller.RenderWindows();
            Assert.AreEqual("<Keyboard>/s", quickSave.bindings[2].effectivePath);
            ButtonNamed("GeneralControlsTab").onClick.Invoke();
            ButtonNamed("DefaultsButton").onClick.Invoke();
            ButtonNamed("ConfirmButtonImage").onClick.Invoke();
            Assert.AreEqual("<Keyboard>/s", quickSave.bindings[2].effectivePath);
            Assert.AreEqual(1, preset.value);
            preset.value = 0;
            ButtonNamed("ConfirmButtonImage").onClick.Invoke();
            Assert.AreEqual("<Keyboard>/f4", quickSave.bindings[0].effectivePath);
        }

        [Test]
        public void RenderWindows_FailedRebind_ShowsRecoveryMessageAndAllowsRetry()
        {
            OptionsMenuView view = CreateFailedRebindView();
            TextMeshProUGUI error = view.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == "SettingsStatusTextField");

            Assert.AreEqual(
                "Couldn't change this shortcut. Your previous bindings were restored. Try again.",
                error.text
            );
            Assert.Greater(error.color.r, error.color.g);
            Assert.IsFalse(_bootstrap.GetInputManager().AreApplicationShortcutsSuppressed);
            Button badge = GetRebindBadge(view, "Increase Game Speed");
            badge.onClick.Invoke();
            _controller.RenderWindows();
            Assert.IsTrue(
                view.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Any(text => text.text == "Press key")
            );
            Assert.IsTrue(_controller.TryCancel());
            Assert.IsTrue(_controller.IsOpen);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RenderWindows_RebindConflict_RefreshesCaptionAndAllowsNextRebind(bool accept)
        {
            InputTestFixture fixture = new();
            fixture.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                InputAction oldAction = _bootstrap
                    .GetInputManager()
                    .Asset.FindAction("Strategy/ShowTroopers", true);
                oldAction.ApplyBindingOverride(0, "<Keyboard>/t");
                OptionsMenuView view = OpenStrategyControls();
                TextMeshProUGUI label = view.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Single(text => text.text == "Increase Game Speed");
                string row = label.name.Substring("BindingAction".Length);
                Button badge = view.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "BindingPrimaryBadge" + row);
                badge.onClick.Invoke();
                _controller.RenderWindows();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                InputSystem.Update();
                fixture.currentTime += 0.1;
                InputSystem.Update();
                ConfirmationDialogView confirmation =
                    view.GetComponentInChildren<ConfirmationDialogView>(true);

                _controller.RenderWindows();

                Assert.IsTrue(confirmation.gameObject.activeSelf);
                Assert.AreEqual(
                    "T",
                    view.GetComponentsInChildren<TextMeshProUGUI>(true)
                        .Single(text => text.name == "BindingPrimaryKey" + row)
                        .text
                );
                confirmation
                    .GetComponentsInChildren<Button>(true)
                    .Single(button =>
                        button.name == (accept ? "ConfirmButtonImage" : "CancelButtonImage")
                    )
                    .onClick.Invoke();
                Assert.IsFalse(confirmation.gameObject.activeSelf);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                badge.onClick.Invoke();
                _controller.RenderWindows();
                Assert.AreEqual(
                    "Press key",
                    view.GetComponentsInChildren<TextMeshProUGUI>(true)
                        .Single(text => text.name == "BindingPrimaryKey" + row)
                        .text
                );
                Assert.IsTrue(_controller.TryCancel());
                Assert.IsTrue(_controller.IsOpen);
            }
            finally
            {
                _controller.Close();
                fixture.TearDown();
            }
        }

        [Test]
        public void Open_ClosedController_CreatesAndRendersSingleWindow()
        {
            _controller.Open();
            _controller.RenderWindows();
            OptionsMenuView view = GetOpenView();

            _controller.Open();

            Assert.IsTrue(_controller.IsOpen);
            Assert.AreEqual(1, _windowManager.Windows.Count);
            Assert.IsTrue(view.gameObject.activeSelf);
            Assert.GreaterOrEqual(_dirtyCount, 1);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Open_SavedGamePermission_ControlsLoadingFromTheWindow(bool allowSaveLoad)
        {
            _saveGameManager.SaveGameData(CreateGame(), "existing_save", "Existing Save");
            _controller.Dispose();
            _controller = CreateController(GetPrefab(), allowSaveLoad: allowSaveLoad);
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow0")
                .onClick.Invoke();
            _controller.RenderWindows();

            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "LoadIcon")
                .onClick.Invoke();

            Assert.AreEqual(allowSaveLoad ? "existing_save" : null, _loadedFileName);
        }

        [Test]
        public void Open_SaveLoadUnavailable_PreventsSavedGameMutations()
        {
            _saveGameManager.SaveGameData(CreateGame(), "existing_save", "Existing Save");
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            _controller.Dispose();
            _controller = CreateController(GetPrefab(), allowSaveLoad: false);
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            Button load = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "LoadIcon");
            Button save = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SaveIcon");
            Button row = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow0");
            Button delete = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotDelete0");
            TMP_InputField rename = view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(field => field.name == "SlotRenameField");

            row.onClick.Invoke();
            delete.onClick.Invoke();
            rename.onEndEdit.Invoke("Changed Save");
            load.onClick.Invoke();
            save.onClick.Invoke();

            Assert.IsFalse(load.interactable);
            Assert.IsFalse(save.interactable);
            Assert.IsFalse(delete.interactable);
            Assert.IsNull(_loadedFileName);
            Assert.AreEqual(
                "Existing Save",
                _saveGameManager.GetSavedGames().Single().Metadata.SaveDisplayName
            );
        }

        [Test]
        public void Open_MissingPrefab_LeavesControllerClosed()
        {
            using OptionsMenuController controller = CreateController(null);

            controller.Open();

            Assert.IsFalse(controller.IsOpen);
        }

        [Test]
        public void Open_ModsUnavailable_UsesGameplayAndOmitsModsTab()
        {
            _controller.Dispose();
            _controller = CreateController(GetPrefab(), showModsTab: false);

            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
            Button[] tabs = GetField<Button[]>(view, "_tabButtons");

            Assert.IsTrue(GetField<GameObject>(view, "_gameplayPage").activeSelf);
            Assert.IsFalse(tabs[(int)OptionsMenuTab.Mods].gameObject.activeSelf);
            Assert.IsTrue(tabs[(int)OptionsMenuTab.SaveLoad].gameObject.activeSelf);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Open_LoadedPackNotInstalled_UsesLoadedContent(bool showModsTab)
        {
            _controller.Dispose();
            ContentPack contentPack = _bootstrap.GetContentPack();
            string installedID = contentPack.Definition.ID;
            try
            {
                contentPack.Definition.ID = "uninstalled-pack-" + Guid.NewGuid().ToString("N");
                _bootstrap.GetUserSettingsManager().Settings.Content.ActivePackID = contentPack
                    .Definition
                    .ID;
                _controller = CreateController(GetPrefab(), showModsTab);

                OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);

                Assert.IsTrue(_controller.IsOpen);
                Assert.AreEqual(
                    showModsTab,
                    GetField<Button[]>(view, "_tabButtons")[
                        (int)OptionsMenuTab.Mods
                    ].gameObject.activeSelf
                );
            }
            finally
            {
                contentPack.Definition.ID = installedID;
            }
        }

        [Test]
        public void TryCancel_OpenWindow_ClosesWindow()
        {
            Assert.IsFalse(_controller.TryCancel());
            _controller.Open();

            bool canceled = _controller.TryCancel();

            Assert.IsTrue(canceled);
            Assert.IsFalse(_controller.IsOpen);
            Assert.IsEmpty(_windowManager.Windows);
        }

        [Test]
        public void RenderWindows_ClosedController_DoesNotCreateWindow()
        {
            _controller.Close();
            _controller.RenderWindows();

            Assert.IsFalse(_controller.IsOpen);
            Assert.IsEmpty(_windowManager.Windows);
        }

        [Test]
        public void HandleTabSelected_CleanSettings_SwitchesAllTabs()
        {
            OptionsMenuView view = OpenAndRender();
            Button[] tabs = GetField<Button[]>(view, "_tabButtons");
            int initialDirtyCount = _dirtyCount;

            Assert.IsTrue(GetField<GameObject>(view, "_gameplayPage").activeSelf);
            tabs[(int)OptionsMenuTab.Gameplay].onClick.Invoke();
            Assert.AreEqual(initialDirtyCount, _dirtyCount);

            tabs[(int)OptionsMenuTab.UserInterface].onClick.Invoke();
            _controller.RenderWindows();
            Assert.IsTrue(GetField<GameObject>(view, "_userInterfacePage").activeSelf);

            tabs[(int)OptionsMenuTab.Graphics].onClick.Invoke();
            tabs[(int)OptionsMenuTab.Audio].onClick.Invoke();
            _controller.RenderWindows();
            Assert.IsTrue(GetField<GameObject>(view, "_audioPage").activeSelf);

            tabs[(int)OptionsMenuTab.Controls].onClick.Invoke();
            _controller.RenderWindows();
            Assert.IsTrue(view.Controls.gameObject.activeSelf);

            tabs[(int)OptionsMenuTab.Mods].onClick.Invoke();
            _controller.RenderWindows();
            Assert.IsTrue(GetField<GameObject>(view, "_modsPage").activeSelf);

            tabs[(int)OptionsMenuTab.SaveLoad].onClick.Invoke();
            _controller.RenderWindows();
            Assert.IsTrue(GetField<GameObject>(view, "_saveLoadPage").activeSelf);
        }

        [TestCase(true, false, true)]
        [TestCase(false, false, true)]
        [TestCase(true, true, true)]
        [TestCase(true, false, false)]
        [TestCase(false, false, false)]
        [TestCase(true, true, false)]
        public void Open_SavedPackRelease_RestoresSelectedReleaseMembership(
            bool enabled,
            bool retained,
            bool additionalRelease
        )
        {
            const string modID = "versioned-selection";
            PrepareReleaseMembership(enabled, retained, additionalRelease);

            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);

            SortableRowView row = view.GetComponentsInChildren<SortableRowView>()
                .Single(candidate => candidate.ItemID == modID);
            Assert.That(
                row.Trailing.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain(enabled ? "ON" : "OFF")
            );
        }

        [Test]
        public void RenderWindows_EditorSelectsDifferentReleaseWithoutMods_ShowsPendingApply()
        {
            var game = UseTemporarySettings();
            var pack = _bootstrap.GetContentPack();
            game.Settings.Content.SetActivePack(
                pack.Definition.ID,
                pack.Definition.Version,
                pack.Scenario.ID
            );
            game.SaveActiveSettings();
            var view = OpenAndRender(OptionsMenuTab.Gameplay);
            CreateNewerRelease(pack);
            var editor = LoadEditorSettings(game);
            editor.Settings.Content.SetPackVersion(pack.Definition.ID, "9.0.0");
            editor.SaveActiveSettings();

            GetField<Button>(view, "_applyButton").onClick.Invoke();
            GetField<Button[]>(view, "_tabButtons")[(int)OptionsMenuTab.Mods].onClick.Invoke();
            _controller.RenderWindows();

            StringAssert.StartsWith(
                "Newer release",
                GetField<TextMeshProUGUI>(view, "_contentPackValueField").text
            );
            Assert.AreEqual(
                "Pending Apply",
                GetField<TextMeshProUGUI>(view, "_settingsStatusTextField").text
            );
        }

        [Test]
        public void RenderWindows_EnabledModIsNotLoaded_ShowsPendingApply()
        {
            PrepareReleaseMembership(true, additionalRelease: false);

            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);

            Assert.That(
                GetField<TextMeshProUGUI>(view, "_settingsStatusTextField").text,
                Is.EqualTo("Pending Apply")
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleContentPackStep_PendingModToggle_RequiresExplicitDiscard(bool discard)
        {
            PrepareReleaseMembership(true);
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
            var row = view.GetComponentsInChildren<SortableRowView>()
                .Single(item => item.ItemID == "versioned-selection");
            row.Trailing.GetComponentInChildren<Button>().onClick.Invoke();
            string original = GetField<TextMeshProUGUI>(view, "_contentPackValueField").text;

            GetField<Button>(view, "_contentPackNextButton").onClick.Invoke();
            _controller.RenderWindows();

            var dialog = view.GetComponentInChildren<ConfirmationDialogView>(true);
            Assert.That(dialog.gameObject.activeSelf, Is.True);
            if (discard)
                dialog
                    .GetComponentsInChildren<Button>()
                    .Single(button => button.name == "ConfirmButtonImage")
                    .onClick.Invoke();
            else
                dialog.TryCancel();
            _controller.RenderWindows();
            Assert.That(
                GetField<TextMeshProUGUI>(view, "_contentPackValueField").text,
                discard ? Is.Not.EqualTo(original) : Is.EqualTo(original)
            );
        }

        [Test]
        public void HandleContentPackStep_BrowsingReleasesAndReturning_DoesNotCreateUnsavedChanges()
        {
            PrepareReleaseMembership(true);
            string secondMod = _testModDirectoryPath + "-new";
            try
            {
                var pack = _bootstrap.GetContentPack();
                Directory.CreateDirectory(secondMod);
                File.WriteAllText(
                    Path.Combine(secondMod, "mod.xml"),
                    $"<ContentModDefinition><ID>new-release-mod</ID><DisplayName>New release mod</DisplayName><Version>1.0.0</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>9.0.0</BasePackVersion></ContentModDefinition>"
                );
                _bootstrap
                    .GetUserSettingsManager()
                    .Settings.Content.SetModLoadOrder(
                        pack.Definition.ID,
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        "9.0.0"
                    );
                _controller.Dispose();
                _controller = CreateController(GetPrefab());
                OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
                TMP_Text caption = GetField<TextMeshProUGUI>(view, "_contentPackValueField");
                string initial = caption.text;
                Button next = GetField<Button>(view, "_contentPackNextButton");
                int count = ContentPackLoader.DiscoverInstalledPacks(pack.ContentRootPath).Count;
                for (
                    int index = 0;
                    index < count
                        && !caption.text.StartsWith("Newer release", StringComparison.Ordinal);
                    index++
                )
                {
                    next.onClick.Invoke();
                    _controller.RenderWindows();
                }
                Assert.That(caption.text, Does.StartWith("Newer release"));
                for (int index = 0; index < count && caption.text != initial; index++)
                {
                    next.onClick.Invoke();
                    _controller.RenderWindows();
                }
                Assert.That(caption.text, Is.EqualTo(initial));

                GetField<Button[]>(view, "_tabButtons")[(int)OptionsMenuTab.Audio].onClick.Invoke();
                _controller.RenderWindows();

                Assert.That(GetField<GameObject>(view, "_audioPage").activeSelf, Is.True);
                Assert.That(
                    view.GetComponentInChildren<ConfirmationDialogView>(true).gameObject.activeSelf,
                    Is.False
                );
            }
            finally
            {
                if (Directory.Exists(secondMod))
                    Directory.Delete(secondMod, true);
            }
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void HandleTabSelected_RestoredReleaseMembership_PromptsOnlyAfterAnEdit(
            bool enabled,
            bool edited
        )
        {
            PrepareReleaseMembership(enabled);
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
            if (edited)
                view.GetComponentsInChildren<SortableRowView>()
                    .Single(row => row.ItemID == "versioned-selection")
                    .Trailing.GetComponentInChildren<Button>()
                    .onClick.Invoke();

            GetField<Button[]>(view, "_tabButtons")[(int)OptionsMenuTab.Audio].onClick.Invoke();
            _controller.RenderWindows();

            Assert.That(
                view.GetComponentInChildren<ConfirmationDialogView>(true).gameObject.activeSelf,
                Is.EqualTo(edited)
            );
            Assert.That(GetField<GameObject>(view, "_audioPage").activeSelf, Is.EqualTo(!edited));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleMainMenuRequested_RestoredReleaseMembership_ClosesWithoutConfirmation(
            bool enabled
        )
        {
            PrepareReleaseMembership(enabled);
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);

            GetField<Button>(view, "_mainMenuButton").onClick.Invoke();

            Assert.That(_controller.IsOpen, Is.False);
        }

        [Test]
        public void HandleModToggle_CodeMod_ShowsTwoLineWarningAtNormalSize()
        {
            _windowRoot.AddComponent<Canvas>();
            OpenCodeMod(out Button toggle, out var dialog);
            var text = dialog.MessageAreaTransform.GetComponent<TextMeshProUGUI>();
            float originalSize = text.fontSize;
            toggle.onClick.Invoke();
            Canvas.ForceUpdateCanvases();
            text.ForceMeshUpdate();

            Assert.AreEqual(
                "\u201cPatrol\u201d contains executable code.\nDo you want to enable it?",
                text.text
            );
            Assert.AreEqual(2, text.textInfo.lineCount);
            Assert.AreEqual(originalSize, text.fontSize);
        }

        [Test]
        public void HandleModToggle_NewInstallWhileOpen_RequiresExplicitEnablement()
        {
            PrepareReleaseMembership(false, additionalRelease: false);
            var view = OpenAndRender(OptionsMenuTab.Mods);
            var toggle = view.GetComponentsInChildren<SortableRowView>()
                .Single(row => row.ItemID == "versioned-selection")
                .Trailing.GetComponentInChildren<Button>();
            string added = _testModDirectoryPath + "-new";
            try
            {
                Directory.CreateDirectory(added);
                File.WriteAllText(
                    Path.Combine(added, "pack.xml"),
                    File.ReadAllText(Path.Combine(_testModDirectoryPath, "pack.xml"))
                        .Replace("versioned-selection", "new-selection")
                );
                toggle.onClick.Invoke();
                _controller.RenderWindows();

                var row = view.GetComponentsInChildren<SortableRowView>()
                    .Single(item => item.ItemID == "new-selection");
                AssertToggleState(
                    row.Trailing.GetComponentInChildren<OptionsToggleRowView>(),
                    false
                );
                row.Trailing.GetComponentInChildren<Button>().onClick.Invoke();
                _controller.RenderWindows();
                var enabled = view.GetComponentsInChildren<SortableRowView>()
                    .Single(item => item.ItemID == "new-selection");
                AssertToggleState(
                    enabled.Trailing.GetComponentInChildren<OptionsToggleRowView>(),
                    true
                );
            }
            finally
            {
                if (Directory.Exists(added))
                    Directory.Delete(added, true);
            }
        }

        [Test]
        public void HandleModToggle_CodeMod_DecliningKeepsItDisabledAndApprovalStagesIt()
        {
            OptionsMenuView view = OpenCodeMod(out Button toggle, out var dialog);
            toggle.onClick.Invoke();
            Assert.IsTrue(dialog.gameObject.activeSelf);
            GetField<Button>(dialog, "cancelButton").onClick.Invoke();
            toggle.onClick.Invoke();
            Assert.IsTrue(dialog.gameObject.activeSelf);
            GetField<Button>(dialog, "confirmButton").onClick.Invoke();
            _controller.RenderWindows();
            Assert.IsFalse(dialog.gameObject.activeSelf);
            Assert.IsTrue(GetField<Button>(view, "_applyButton").interactable);
            toggle.onClick.Invoke();
            toggle.onClick.Invoke();
            Assert.IsFalse(dialog.gameObject.activeSelf);
        }

        [Test]
        public void HandleApply_EnablingLastMod_KeepsDisabledRowsInPlace()
        {
            var game = UseTemporarySettings();
            PrepareReleaseMembership(false, additionalRelease: false);
            var pack = _bootstrap.GetContentPack().Definition;
            _testPackDirectoryPath = _testModDirectoryPath + "-earlier";
            Directory.CreateDirectory(_testPackDirectoryPath);
            File.WriteAllText(
                Path.Combine(_testPackDirectoryPath, "pack.xml"),
                File.ReadAllText(Path.Combine(_testModDirectoryPath, "pack.xml"))
                    .Replace("versioned-selection", "earlier-selection")
            );
            game.SaveActiveSettings();
            var view = OpenAndRender(OptionsMenuTab.Mods);
            var rows = view.GetComponentsInChildren<SortableRowView>();
            var expected = rows.Select(row => row.ItemID).ToArray();
            rows.Single(row => row.ItemID == "versioned-selection")
                .Trailing.GetComponentInChildren<Button>()
                .onClick.Invoke();
            _controller.RenderWindows();
            GetField<Button>(view, "_applyButton").onClick.Invoke();

            var loading = UnityEngine.Object.FindAnyObjectByType<LoadingScreenController>(
                FindObjectsInactive.Include
            );
            var operation = GetField<ContentLoadOperation>(loading, "_operation");
            operation.Complete(operation.Pack, game);
            var saved = LoadEditorSettings(game).Settings.Content;
            CollectionAssert.AreEqual(expected, saved.GetPreferredModOrder(pack.ID, pack.Version));
            CollectionAssert.AreEqual(
                new[] { "versioned-selection" },
                saved.GetModLoadOrder(pack.ID, pack.Version)
            );
        }

        [Test]
        public void HandleApply_ChangedCode_CancelKeepsStagedSelectionWithoutStartingLoad()
        {
            OptionsMenuView view = OpenCodeMod(out Button toggle, out var dialog);
            toggle.onClick.Invoke();
            GetField<Button>(dialog, "confirmButton").onClick.Invoke();
            var apply = GetField<Button>(view, "_applyButton");
            apply.onClick.Invoke();

            Assert.IsTrue(_controller.IsOpen);
            Assert.IsTrue(dialog.gameObject.activeSelf);
            StringAssert.Contains(
                "Save changes and quit?",
                dialog.MessageAreaTransform.GetComponent<TMP_Text>().text
            );
            Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
            GetField<Button>(dialog, "cancelButton").onClick.Invoke();
            Assert.IsFalse(dialog.gameObject.activeSelf);
            var selection = _bootstrap.GetUserSettingsManager().Settings.Content;
            Assert.IsEmpty(selection.GetModLoadOrder(_bootstrap.GetContentPack().Definition.ID));
            apply.onClick.Invoke();
            Assert.IsTrue(dialog.gameObject.activeSelf);
            Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
        }

        [Test]
        [Timeout(30000)]
        public async Task HandleApply_CodeReplacedDuringRestartPrompt_LeavesMenuAndSettingsIntactAsync()
        {
            OptionsMenuView view = OpenCodeMod(out Button toggle, out var dialog);
            toggle.onClick.Invoke();
            Button accept = GetField<Button>(dialog, "confirmButton");
            accept.onClick.Invoke();
            GetField<Button>(view, "_applyButton").onClick.Invoke();
            File.AppendAllText(
                Path.Combine(_testModDirectoryPath, "Assemblies", "Mod.dll"),
                "changed"
            );
            accept.onClick.Invoke();

            while (dialog.gameObject.activeSelf)
                await Task.Yield();
            _controller.RenderWindows();
            StringAssert.Contains(
                "code changed",
                GetField<TextMeshProUGUI>(view, "_settingsStatusTextField").text
            );
            var selection = _bootstrap.GetUserSettingsManager().Settings.Content;
            Assert.IsEmpty(selection.GetModLoadOrder(_bootstrap.GetContentPack().Definition.ID));
            Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
            Assert.IsTrue(_controller.IsOpen);
        }

        [Test]
        [Timeout(30000)]
        public async Task HandleApply_ModUpdatedDuringRestartPrompt_RetryRequestsApprovalForNewVersionAsync()
        {
            var view = OpenCodeMod(out Button toggle, out var dialog);
            var accept = GetField<Button>(dialog, "confirmButton");
            var apply = GetField<Button>(view, "_applyButton");
            toggle.onClick.Invoke();
            accept.onClick.Invoke();
            apply.onClick.Invoke();

            string manifest = Path.Combine(_testModDirectoryPath, "mod.xml");
            string updated = File.ReadAllText(manifest)
                .Replace("<Version>1.0.0</Version>", "<Version>1.0.1</Version>")
                .Replace("Patrol", "Updated patrol");
            File.WriteAllText(manifest, updated);
            _testPackDirectoryPath = _testModDirectoryPath + "-new";
            Directory.CreateDirectory(_testPackDirectoryPath);
            File.WriteAllText(
                Path.Combine(_testPackDirectoryPath, "mod.xml"),
                updated.Replace("approval-test", "new-install")
            );
            accept.onClick.Invoke();
            while (dialog.gameObject.activeSelf)
                await Task.Yield();

            _controller.RenderWindows();
            var added = view.GetComponentsInChildren<SortableRowView>()
                .Single(row => row.ItemID == "new-install");
            AssertToggleState(added.Trailing.GetComponentInChildren<OptionsToggleRowView>(), false);
            apply.onClick.Invoke();
            StringAssert.Contains(
                "Updated patrol\u201d contains executable code",
                dialog.MessageAreaTransform.GetComponent<TMP_Text>().text
            );
        }

        [Test]
        [Timeout(30000)]
        public async Task HandleApply_EditorSwitchesPackDuringRestartPrompt_RefreshesSelectionAsync()
        {
            var game = UseTemporarySettings();
            ContentPack pack = _bootstrap.GetContentPack();
            game.Settings.Content.SetActivePack(
                pack.Definition.ID,
                pack.Definition.Version,
                pack.Scenario.ID
            );
            OptionsMenuView view = OpenCodeMod(out Button toggle, out var dialog);
            game.SaveActiveSettings();
            toggle.onClick.Invoke();
            Button accept = GetField<Button>(dialog, "confirmButton");
            accept.onClick.Invoke();
            GetField<Button>(view, "_applyButton").onClick.Invoke();

            CreateNewerRelease(pack);
            var editor = LoadEditorSettings(game);
            editor.Settings.Content.SetPackVersion(pack.Definition.ID, "9.0.0");
            editor.SaveActiveSettings();
            accept.onClick.Invoke();
            while (dialog.gameObject.activeSelf)
                await Task.Yield();

            _controller.RenderWindows();
            Assert.IsTrue(_controller.IsOpen);
            Assert.IsFalse(LoadingScreenController.IsLoadInProgress);
            StringAssert.Contains(
                "Mods changed",
                GetField<TextMeshProUGUI>(view, "_settingsStatusTextField").text
            );
            StringAssert.StartsWith(
                "Newer release",
                GetField<TextMeshProUGUI>(view, "_contentPackValueField").text
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        [Timeout(30000)]
        public async Task HandleApply_CanceledModCheck_AllowsImmediateRetryAsync(bool escape)
        {
            OptionsMenuView view = OpenCodeMod(out Button toggle, out var dialog);
            var accept = GetField<Button>(dialog, "confirmButton");
            var apply = GetField<Button>(view, "_applyButton");
            toggle.onClick.Invoke();
            accept.onClick.Invoke();
            apply.onClick.Invoke();
            accept.onClick.Invoke();

            StringAssert.Contains(
                "Checking mods",
                dialog.MessageAreaTransform.GetComponent<TMP_Text>().text
            );
            if (escape)
                Assert.IsTrue(_controller.TryCancel());
            else
                accept.onClick.Invoke();
            Assert.IsFalse(dialog.gameObject.activeSelf);

            apply.onClick.Invoke();
            Assert.IsTrue(dialog.gameObject.activeSelf);
            File.AppendAllText(
                Path.Combine(_testModDirectoryPath, "Assemblies", "Mod.dll"),
                "changed"
            );
            accept.onClick.Invoke();
            while (dialog.gameObject.activeSelf)
                await Task.Yield();

            _controller.RenderWindows();
            StringAssert.Contains(
                "code changed",
                GetField<TextMeshProUGUI>(view, "_settingsStatusTextField").text
            );
            Assert.IsTrue(_controller.IsOpen);
            Assert.IsEmpty(
                _bootstrap
                    .GetUserSettingsManager()
                    .Settings.Content.GetModLoadOrder(_bootstrap.GetContentPack().Definition.ID)
            );
        }

        [Test]
        public void HandleModToggle_CompatibleMod_PreservesDisabledModsForOtherPacks()
        {
            const string compatibleModID = "compatible-mod";
            const string otherPackModID = "other-pack-mod";
            ContentPack contentPack = _bootstrap.GetContentPack();
            _testModDirectoryPath = Path.Combine(
                Directory.GetParent(contentPack.ContentRootPath).FullName,
                "Mods",
                nameof(HandleModToggle_CompatibleMod_PreservesDisabledModsForOtherPacks)
                    + "-"
                    + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_testModDirectoryPath);
            File.WriteAllText(
                Path.Combine(_testModDirectoryPath, "mod.xml"),
                $"<ContentModDefinition><ID>{compatibleModID}</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Compatible Mod</DisplayName>"
                    + $"<BasePackID>{contentPack.Definition.ID}</BasePackID>"
                    + $"<BasePackVersion>{contentPack.Definition.Version}</BasePackVersion>"
                    + "</ContentModDefinition>"
            );
            _bootstrap.GetUserSettingsManager().Settings.Content.DisabledModIDs = new[]
            {
                otherPackModID,
            };
            _controller.Dispose();
            _controller = CreateController(GetPrefab());
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
            SortableRowView row = view.GetComponentsInChildren<SortableRowView>()
                .Single(candidate => candidate.ItemID == compatibleModID);

            row.Trailing.GetComponentInChildren<Button>().onClick.Invoke();

            CollectionAssert.AreEqual(
                new[] { otherPackModID },
                _bootstrap.GetUserSettingsManager().Settings.Content.DisabledModIDs
            );
            GetField<Button>(view, "_applyButton").onClick.Invoke();

            Assert.IsFalse(_controller.IsOpen);
            Assert.IsTrue(LoadingScreenController.IsLoadInProgress);
            CollectionAssert.AreEqual(
                new[] { otherPackModID },
                _bootstrap.GetUserSettingsManager().Settings.Content.DisabledModIDs
            );
        }

        [Test]
        public void HandleApply_InvalidMod_RemainsDisabledAndDoesNotBlockReload()
        {
            ContentPack contentPack = _bootstrap.GetContentPack();
            _testModDirectoryPath = Path.Combine(
                Directory.GetParent(contentPack.ContentRootPath).FullName,
                "Mods",
                nameof(HandleApply_InvalidMod_RemainsDisabledAndDoesNotBlockReload)
                    + "-"
                    + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_testModDirectoryPath);
            File.WriteAllText(
                Path.Combine(_testModDirectoryPath, "mod.xml"),
                "<ContentModDefinition><ID>broken-mod</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Broken Mod</DisplayName>"
                    + $"<BasePackID>{contentPack.Definition.ID}</BasePackID>"
                    + "</ContentModDefinition>"
            );
            _controller.Dispose();
            _controller = CreateController(GetPrefab());
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
            OptionsToggleRowView row = view.GetComponentsInChildren<OptionsToggleRowView>(true)
                .Single(candidate =>
                    GetField<TextMeshProUGUI>(candidate, "_labelTextField").text == "Broken Mod"
                );

            Assert.AreEqual("ERROR", GetField<TextMeshProUGUI>(row, "_stateTextField").text);
            Assert.IsFalse(GetField<Button>(row, "_button").interactable);
            GetField<Button>(view, "_applyButton").onClick.Invoke();

            Assert.IsFalse(_controller.IsOpen);
            Assert.IsTrue(LoadingScreenController.IsLoadInProgress);
        }

        [Test]
        public void HandleApply_InvalidContentPack_ShowsNamedFailureAndKeepsMenuOpen()
        {
            ContentPack contentPack = _bootstrap.GetContentPack();
            const string brokenPackName = "Broken Content Pack";
            _testPackDirectoryPath = Path.Combine(
                contentPack.ContentRootPath,
                "Packs",
                brokenPackName
            );
            Directory.CreateDirectory(_testPackDirectoryPath);
            File.WriteAllText(
                Path.Combine(_testPackDirectoryPath, "pack.xml"),
                "<ContentPack><ID>broken-pack</ID>"
            );
            _controller.Dispose();
            _controller = CreateController(GetPrefab());
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
            Button nextPack = GetField<Button>(view, "_contentPackNextButton");
            TextMeshProUGUI packName = GetField<TextMeshProUGUI>(view, "_contentPackValueField");
            int availablePackCount = GetField<IReadOnlyList<InstalledContentPack>>(
                _controller,
                "_availablePacks"
            ).Count;
            for (int attempt = 0; attempt < availablePackCount; attempt++)
            {
                if (packName.text == brokenPackName)
                    break;
                nextPack.onClick.Invoke();
                _controller.RenderWindows();
            }

            Assert.AreEqual(brokenPackName, packName.text);
            GetField<Button>(view, "_applyButton").onClick.Invoke();
            _controller.RenderWindows();

            Assert.IsTrue(_controller.IsOpen);
            string status = GetField<TextMeshProUGUI>(view, "_settingsStatusTextField").text;
            Assert.AreEqual("Game pack could not be loaded. See Player.log for details.", status);
        }

        [Test]
        public void HandleContentPackStep_InstallationsSharingPackID_AdvancesPastMalformedEntry()
        {
            string duplicatePackID = "Duplicate-" + Guid.NewGuid().ToString("N");
            string[] packDirectories = CreatePackSelectionCollision(duplicatePackID);
            try
            {
                _controller.Dispose();
                _controller = CreateController(GetPrefab());
                OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
                Button nextPack = GetField<Button>(view, "_contentPackNextButton");
                TextMeshProUGUI packName = GetField<TextMeshProUGUI>(
                    view,
                    "_contentPackValueField"
                );
                int packCount = ContentPackLoader
                    .DiscoverInstalledPacks(_bootstrap.GetContentPack().ContentRootPath)
                    .Count;

                for (
                    int attempt = 0;
                    attempt < packCount && packName.text != duplicatePackID;
                    attempt++
                )
                {
                    nextPack.onClick.Invoke();
                    _controller.RenderWindows();
                }
                Assert.AreEqual(duplicatePackID, packName.text);

                for (
                    int attempt = 0;
                    attempt < packCount && packName.text != "Healthy Duplicate";
                    attempt++
                )
                {
                    nextPack.onClick.Invoke();
                    _controller.RenderWindows();
                }
                Assert.AreEqual("Healthy Duplicate", packName.text);
            }
            finally
            {
                foreach (string directory in packDirectories)
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void HandleContentPackStep_DuplicateDeclaredPackIDs_AdvancesBetweenInstallations()
        {
            string duplicatePackID = "Shared-" + Guid.NewGuid().ToString("N");
            string[] packDirectories = CreateReadablePackDuplicates(duplicatePackID);
            try
            {
                _controller.Dispose();
                _controller = CreateController(GetPrefab());
                OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
                Button nextPack = GetField<Button>(view, "_contentPackNextButton");
                TextMeshProUGUI packName = GetField<TextMeshProUGUI>(
                    view,
                    "_contentPackValueField"
                );

                nextPack.onClick.Invoke();
                _controller.RenderWindows();
                Assert.AreEqual("First Duplicate", packName.text);

                nextPack.onClick.Invoke();
                _controller.RenderWindows();
                Assert.AreEqual("Second Duplicate", packName.text);
            }
            finally
            {
                foreach (string directory in packDirectories)
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void Open_SavedPackIDSharedByMalformedAndHealthyInstallations_SelectsHealthyEntry()
        {
            string duplicatePackID = "Duplicate-" + Guid.NewGuid().ToString("N");
            string[] packDirectories = CreatePackSelectionCollision(duplicatePackID);
            string previousPackID = _bootstrap
                .GetUserSettingsManager()
                .Settings.Content.ActivePackID;
            try
            {
                _bootstrap.GetUserSettingsManager().Settings.Content.ActivePackID = duplicatePackID;
                _controller.Dispose();
                _controller = CreateController(GetPrefab());

                OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);

                Assert.AreEqual(
                    "Healthy Duplicate",
                    GetField<TextMeshProUGUI>(view, "_contentPackValueField").text
                );
            }
            finally
            {
                _bootstrap.GetUserSettingsManager().Settings.Content.ActivePackID = previousPackID;
                foreach (string directory in packDirectories)
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void RenderWindows_ChatSoundToggle_UpdatesPreferenceAndDisplayedState()
        {
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Audio);
            OptionsToggleRowView row = view.GetComponentsInChildren<OptionsToggleRowView>(true)
                .Single(candidate => candidate.name == "ChatSoundsRow");

            row.GetComponentInChildren<Button>(true).onClick.Invoke();
            _controller.RenderWindows();

            Assert.IsTrue(_bootstrap.GetUserSettingsManager().Settings.Audio.ChatSoundsEnabled);
            AssertToggleState(row, false);
        }

        [Test]
        public void HandleApply_Settings_ShowsAppliedStatus()
        {
            OptionsMenuView view = OpenAndRender();

            GetField<Button>(view, "_applyButton").onClick.Invoke();
            _controller.RenderWindows();

            Assert.AreEqual(
                "Settings applied.",
                GetField<TextMeshProUGUI>(view, "_settingsStatusTextField").text
            );
        }

        [Test]
        public void HandleApply_EditorInstallsPackWhileSavingGameplay_ApplyingModsKeepsNewPack()
        {
            var game = UseTemporarySettings();
            ContentPack pack = _bootstrap.GetContentPack();
            game.Settings.Content.SetActivePack(
                pack.Definition.ID,
                pack.Definition.Version,
                pack.Scenario.ID
            );
            game.SaveActiveSettings();
            var view = OpenAndRender(OptionsMenuTab.Gameplay);
            _testPackDirectoryPath = Path.Combine(
                pack.ContentRootPath,
                "Packs",
                "new-pack-" + Guid.NewGuid().ToString("N")
            );
            FileUtil.CopyFileOrDirectory(TestPackFixture.SourceRoot, _testPackDirectoryPath);
            var editor = LoadEditorSettings(game);
            editor.Settings.Content.SetActivePack("editor-fixture", "1.0.0", "standard");
            editor.SaveActiveSettings();

            var apply = GetField<Button>(view, "_applyButton");
            apply.onClick.Invoke();
            GetField<Button[]>(view, "_tabButtons")[(int)OptionsMenuTab.Mods].onClick.Invoke();
            _controller.RenderWindows();
            apply.onClick.Invoke();
            var loading = UnityEngine.Object.FindAnyObjectByType<LoadingScreenController>(
                FindObjectsInactive.Include
            );
            var operation = GetField<ContentLoadOperation>(loading, "_operation");
            operation.Complete(operation.Pack, game);
            Assert.AreEqual(
                "editor-fixture",
                LoadEditorSettings(game).Settings.Content.ActivePackID
            );
        }

        [Test]
        public void HandleApply_EditorDisablesModWhileSavingGameplay_ShowsUpdatedToggle()
        {
            var game = UseTemporarySettings();
            PrepareReleaseMembership(true, additionalRelease: false);
            game.SaveActiveSettings();
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Gameplay);
            var pack = _bootstrap.GetContentPack().Definition;
            var editor = LoadEditorSettings(game);
            editor.Settings.Content.SetModLoadOrder(
                pack.ID,
                Array.Empty<string>(),
                packVersion: pack.Version
            );
            editor.SaveActiveSettings();

            GetField<Button>(view, "_applyButton").onClick.Invoke();
            GetField<Button[]>(view, "_tabButtons")[(int)OptionsMenuTab.Mods].onClick.Invoke();
            _controller.RenderWindows();

            Assert.IsEmpty(game.Settings.Content.GetModLoadOrder(pack.ID, pack.Version));
            var mod = view.GetComponentsInChildren<SortableRowView>()
                .Single(row => row.ItemID == "versioned-selection");
            Assert.That(
                mod.Trailing.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain("OFF")
            );
        }

        [Test]
        public void HandleApply_SettingsFileLocked_ReportsFailureAndAllowsRetry()
        {
            var settings = UseTemporarySettings();
            string path = settings.GetSettingsFilePath();
            settings.SaveActiveSettings();
            OptionsMenuView view = OpenStrategyControls();
            var preset = view.Controls.GetComponentInChildren<TMP_Dropdown>(true);
            preset.value = 1 - preset.value;
            var confirm = GetField<ConfirmationDialogView>(view, "_confirmDialog");
            GetField<Button>(confirm, "confirmButton").onClick.Invoke();
            _controller.RenderWindows();

            var apply = GetField<Button>(view, "_applyButton");
            var status = GetField<TextMeshProUGUI>(view, "_settingsStatusTextField");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                apply.onClick.Invoke();
            _controller.RenderWindows();

            Assert.That(status.text, Does.Contain("Could not save"));
            Assert.IsTrue(apply.interactable);
            Assert.IsFalse(settings.Settings.Input.OriginalControls);
            apply.onClick.Invoke();
            _controller.RenderWindows();
            Assert.AreEqual("Settings applied.", status.text);
            Assert.IsTrue(settings.Settings.Input.OriginalControls);
        }

        [Test]
        public void HandleTabSelected_AppliedStatus_ClearsFeedback()
        {
            OptionsMenuView view = OpenAndRender();
            GetField<Button>(view, "_applyButton").onClick.Invoke();
            _controller.RenderWindows();
            Assert.IsNotEmpty(GetField<TextMeshProUGUI>(view, "_settingsStatusTextField").text);

            GetField<Button[]>(view, "_tabButtons")[(int)OptionsMenuTab.Audio].onClick.Invoke();
            _controller.RenderWindows();

            Assert.IsEmpty(GetField<TextMeshProUGUI>(view, "_settingsStatusTextField").text);
        }

        [Test]
        public void HandleDefaults_ModsConfirmed_RestoresCatalogPackAndEnablesAllMods()
        {
            _bootstrap.GetUserSettingsManager().Settings.Content.DisabledModIDs = new[]
            {
                "disabled-mod",
            };
            _controller.Dispose();
            _controller = CreateController(GetPrefab());
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);

            GetField<Button>(view, "_defaultsButton").onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();
            _controller.RenderWindows();

            string defaultPackID = ContentPackLoader.GetDefaultPackID(
                _bootstrap.GetContentPack().ContentRootPath
            );
            string defaultPackName = ContentPackLoader
                .DiscoverInstalledPacks(_bootstrap.GetContentPack().ContentRootPath)
                .First(pack =>
                    pack.Definition != null
                    && string.Equals(pack.ID, defaultPackID, StringComparison.Ordinal)
                )
                .DisplayName;

            Assert.AreEqual(
                defaultPackName,
                GetField<TextMeshProUGUI>(view, "_contentPackValueField").text
            );
            Assert.IsEmpty(GetField<HashSet<string>>(_controller, "_selectedDisabledModIDs"));
        }

        [TestCase(UserGameplayOption.PauseAfterEnemyBombardment)]
        [TestCase(UserGameplayOption.PauseWhenSpaceBattleBegins)]
        [TestCase(UserGameplayOption.RunInBackground)]
        public void HandleGameplayToggle_OptionClicked_TogglesOption(UserGameplayOption option)
        {
            OptionsMenuView view = OpenAndRender();
            UserGameplaySettings gameplay = _bootstrap.GetUserSettingsManager().Settings.Gameplay;
            bool wasEnabled = gameplay.IsEnabled(option);
            OptionsToggleRowView gameplayRow = GetField<OptionsToggleRowView[]>(
                    view,
                    "_gameplayRows"
                )
                .Single(row => row.OptionIndex == (int)option);

            GetField<Button>(gameplayRow, "_button").onClick.Invoke();
            _controller.RenderWindows();

            Assert.AreEqual(wasEnabled, gameplay.IsEnabled(option));
            AssertToggleState(gameplayRow, !wasEnabled);
        }

        [Test]
        public void HandleGameplayToggle_DisableBriefingsClicked_TogglesOption()
        {
            OptionsMenuView view = OpenAndRender();
            OptionsToggleRowView[] gameplayRows = GetField<OptionsToggleRowView[]>(
                view,
                "_gameplayRows"
            );
            bool initiallyDisabled = _bootstrap
                .GetUserSettingsManager()
                .Settings.Gameplay.DisableBriefings;

            Assert.AreEqual((int)UserGameplayOption.DisableBriefings, gameplayRows[0].OptionIndex);

            GetField<Button>(gameplayRows[0], "_button").onClick.Invoke();
            _controller.RenderWindows();

            Assert.AreEqual(
                initiallyDisabled,
                _bootstrap.GetUserSettingsManager().Settings.Gameplay.DisableBriefings
            );
            AssertToggleState(gameplayRows[0], !initiallyDisabled);
        }

        [Test]
        public void HandleUserInterfaceToggle_InterfaceOptionsClicked_TogglesOptions()
        {
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.UserInterface);
            bool initiallyVisible = _bootstrap
                .GetUserSettingsManager()
                .Settings.UserInterface.ShowIdleBar;
            bool initiallyAlwaysOpen = _bootstrap
                .GetUserSettingsManager()
                .Settings.UserInterface.KeepIdleBarOpen;
            bool initiallyAboveWindows = _bootstrap
                .GetUserSettingsManager()
                .Settings.UserInterface.KeepIdleBarAboveWindows;
            bool initiallyShowingStats = _bootstrap
                .GetUserSettingsManager()
                .Settings.UserInterface.ShowUnitCardStats;
            bool initiallyShowingFrameRate = _bootstrap
                .GetUserSettingsManager()
                .Settings.UserInterface.ShowFrameRate;
            bool initiallyQuickOpening = _bootstrap
                .GetUserSettingsManager()
                .Settings.UserInterface.QuickOpenMapItems;
            OptionsToggleRowView[] rows = GetField<OptionsToggleRowView[]>(
                view,
                "_userInterfaceRows"
            );
            OptionsToggleRowView showRow = rows.Single(row =>
                row.OptionIndex == (int)UserInterfaceOption.ShowIdleBar
            );
            OptionsToggleRowView pinRow = rows.Single(row =>
                row.OptionIndex == (int)UserInterfaceOption.KeepIdleBarOpen
            );
            OptionsToggleRowView layerRow = rows.Single(row =>
                row.OptionIndex == (int)UserInterfaceOption.KeepIdleBarAboveWindows
            );
            OptionsToggleRowView statsRow = rows.Single(row =>
                row.OptionIndex == (int)UserInterfaceOption.ShowUnitCardStats
            );
            OptionsToggleRowView frameRateRow = rows.Single(row =>
                row.OptionIndex == (int)UserInterfaceOption.ShowFrameRate
            );
            OptionsToggleRowView quickOpenRow = rows.Single(row =>
                row.OptionIndex == (int)UserInterfaceOption.QuickOpenMapItems
            );

            GetField<Button>(quickOpenRow, "_button").onClick.Invoke();
            GetField<Button>(showRow, "_button").onClick.Invoke();
            GetField<Button>(pinRow, "_button").onClick.Invoke();
            GetField<Button>(layerRow, "_button").onClick.Invoke();
            GetField<Button>(statsRow, "_button").onClick.Invoke();
            GetField<Button>(frameRateRow, "_button").onClick.Invoke();
            _controller.RenderWindows();

            UserInterfaceSettings active = _bootstrap
                .GetUserSettingsManager()
                .Settings.UserInterface;
            Assert.AreEqual(initiallyQuickOpening, active.QuickOpenMapItems);
            Assert.AreEqual(initiallyVisible, active.ShowIdleBar);
            Assert.AreEqual(initiallyAlwaysOpen, active.KeepIdleBarOpen);
            Assert.AreEqual(initiallyAboveWindows, active.KeepIdleBarAboveWindows);
            Assert.AreEqual(initiallyShowingStats, active.ShowUnitCardStats);
            Assert.AreEqual(initiallyShowingFrameRate, active.ShowFrameRate);
            AssertToggleState(quickOpenRow, !initiallyQuickOpening);
            AssertToggleState(showRow, !initiallyVisible);
            AssertToggleState(pinRow, !initiallyAlwaysOpen);
            AssertToggleState(layerRow, !initiallyAboveWindows);
            AssertToggleState(statsRow, !initiallyShowingStats);
            AssertToggleState(frameRateRow, !initiallyShowingFrameRate);
        }

        [Test]
        public void HandleIdleBarLocationChanged_DropdownSelection_StagesLocation()
        {
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.UserInterface);
            TMP_Dropdown dropdown = GetField<TMP_Dropdown>(view, "_idleBarLocationDropdown");
            IdleBarLocation activeLocation = _bootstrap
                .GetUserSettingsManager()
                .Settings.UserInterface.IdleBarLocation;

            dropdown.value = (int)IdleBarLocation.BottomLeft;
            _controller.RenderWindows();

            Assert.AreEqual((int)IdleBarLocation.BottomLeft, dropdown.value);
            Assert.AreEqual(
                activeLocation,
                _bootstrap.GetUserSettingsManager().Settings.UserInterface.IdleBarLocation
            );
        }

        [Test]
        public void HandleGameLaunchSpeedChanged_DropdownSelection_StagesSpeed()
        {
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Gameplay);
            TMP_Dropdown dropdown = GetField<TMP_Dropdown>(view, "_gameLaunchSpeedDropdown");
            GameLaunchSpeed activeSpeed = _bootstrap
                .GetUserSettingsManager()
                .Settings.Gameplay.GameLaunchSpeed;

            dropdown.value = (int)GameLaunchSpeed.Fast;
            _controller.RenderWindows();

            Assert.AreEqual((int)GameLaunchSpeed.Fast, dropdown.value);
            Assert.AreEqual(
                activeSpeed,
                _bootstrap.GetUserSettingsManager().Settings.Gameplay.GameLaunchSpeed
            );
        }

        [Test]
        public void HandleDefaults_ModifiedGraphicsConfirmed_ClosesPromptAndMarksSettingsDirty()
        {
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Graphics);
            int initialDirtyCount = _dirtyCount;

            GetField<Button>(view, "_resolutionNextButton").onClick.Invoke();
            GetField<Button>(view, "_fullScreenNextButton").onClick.Invoke();
            GetField<Button>(view, "_defaultsButton").onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            Assert.IsTrue(confirmation.gameObject.activeSelf);

            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();

            Assert.IsFalse(confirmation.gameObject.activeSelf);
            Assert.Greater(_dirtyCount, initialDirtyCount);
        }

        [Test]
        public void Close_AfterReplacingTheActiveGame_RetainsTheIncomingGameSpeed()
        {
            GameSessionManager sessions = _bootstrap.GetGameSessionManager();
            sessions.StartGame(CreateGame());
            GameManager manager = sessions.GetActiveGameManager();
            manager.SetGameSpeed(TickSpeed.Fast);
            OptionsMenuView view = OpenAndRender();
            Assert.AreEqual(TickSpeed.Paused, manager.GetGameSpeed());

            GameRoot incoming = CreateGame();
            incoming.SetGameSpeed(TickSpeed.Slow);
            sessions.GameReplaced += _ =>
                _windowManager.DestroyWindow(view.GetComponent<UIWindow>());
            sessions.ReplaceGame(incoming);

            Assert.IsFalse(_controller.IsOpen);
            Assert.AreEqual(TickSpeed.Slow, manager.GetGameSpeed());
        }

        [Test]
        public void HandleBackToGame_ActiveGame_RestoresSpeedAndClosesWindow()
        {
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            GameManager gameManager = _bootstrap.GetGameSessionManager().GetActiveGameManager();
            gameManager.SetGameSpeed(TickSpeed.Fast);

            OptionsMenuView view = OpenAndRender();

            Assert.AreEqual(TickSpeed.Paused, gameManager.GetGameSpeed());
            GetField<Button>(view, "_backToGameButton").onClick.Invoke();
            Assert.IsFalse(_controller.IsOpen);
            Assert.AreEqual(TickSpeed.Fast, gameManager.GetGameSpeed());
        }

        [TestCase(TickSpeed.Paused, TickSpeed.Paused)]
        [TestCase(TickSpeed.VerySlow, TickSpeed.VerySlow)]
        public void HandleBackToGame_DifferentOtherSelection_RestoresOnlyLocalPreference(
            TickSpeed otherSpeed,
            TickSpeed effectiveAfterClosing
        )
        {
            GameRoot game = CreateGame();
            ContentScenarioDefinition scenario = _bootstrap.GetContentPack().Scenario;
            string hostFactionID = scenario.DefaultPlayerFactionID;
            string localFactionID = scenario.PlayableFactionIDs.First(id => id != hostFactionID);
            game.GetFactions()
                .AddRange(
                    new[]
                    {
                        new Faction { InstanceID = hostFactionID },
                        new Faction { InstanceID = localFactionID },
                    }
                );
            game.SetFactionController(hostFactionID, "first-player", PlayerControllerType.Human);
            game.SetFactionController(localFactionID, "second-player", PlayerControllerType.Human);
            game.LocalPlayerFactionID = localFactionID;
            _bootstrap.GetGameSessionManager().StartGame(game);
            GameManager gameManager = _bootstrap.GetGameSessionManager().GetActiveGameManager();
            gameManager.SetGameSpeed(TickSpeed.Fast);
            gameManager.EnableCoordinatedSpeeds();
            gameManager.ApplyPlayerGameSpeed(hostFactionID, otherSpeed);
            gameManager.BindSpeedRequests(speed =>
                gameManager.ApplyPlayerGameSpeed(localFactionID, speed)
            );

            OptionsMenuView view = OpenAndRender();

            Assert.AreEqual(TickSpeed.Paused, gameManager.GetGameSpeed());
            Assert.AreEqual(
                TickSpeed.Paused,
                game.GetFactionPlayer(localFactionID).RequestedGameSpeed
            );
            Assert.AreEqual(otherSpeed, game.GetFactionPlayer(hostFactionID).RequestedGameSpeed);

            GetField<Button>(view, "_backToGameButton").onClick.Invoke();

            Assert.IsFalse(_controller.IsOpen);
            Assert.AreEqual(
                TickSpeed.Fast,
                game.GetFactionPlayer(localFactionID).RequestedGameSpeed
            );
            Assert.AreEqual(otherSpeed, game.GetFactionPlayer(hostFactionID).RequestedGameSpeed);
            Assert.AreEqual(effectiveAfterClosing, gameManager.GetGameSpeed());

            gameManager.ApplyPlayerGameSpeed(hostFactionID, TickSpeed.Fast);

            Assert.AreEqual(TickSpeed.Fast, gameManager.GetGameSpeed());
        }

        [Test]
        public void HandleBackToGame_UnavailableSavedPack_ClosesWindow()
        {
            _bootstrap.GetUserSettingsManager().Settings.Content.ActivePackID = "missing-pack";
            _controller.Dispose();
            _controller = CreateController(GetPrefab());
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            OptionsMenuView view = OpenAndRender();

            GetField<Button>(view, "_backToGameButton").onClick.Invoke();

            Assert.IsFalse(_controller.IsOpen);
        }

        [Test]
        public void HandleMainMenuRequested_ActiveGame_WarnsAboutUnsavedProgress()
        {
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            OptionsMenuView view = OpenAndRender();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );

            GetField<Button>(view, "_mainMenuButton").onClick.Invoke();

            Assert.IsTrue(confirmation.gameObject.activeSelf);
            Assert.AreEqual(
                "Return to the Main Menu? Any unsaved progress will be lost.",
                GetField<TextMeshProUGUI>(confirmation, "messageTextField").text
            );
        }

        [Test]
        public void RequestQuit_DeclinedFromCampaign_ResumesWithoutLeavingOptionsOpen()
        {
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            GameManager gameManager = _bootstrap.GetGameSessionManager().GetActiveGameManager();
            gameManager.SetGameSpeed(TickSpeed.Fast);

            _controller.RequestQuit();
            OptionsMenuView view = RenderOpenMenu();
            var confirmation = GetField<ConfirmationDialogView>(view, "_confirmDialog");
            Assert.IsTrue(confirmation.gameObject.activeSelf);
            Assert.AreEqual(TickSpeed.Paused, gameManager.GetGameSpeed());

            Assert.IsTrue(_controller.TryCancel());

            Assert.IsFalse(_controller.IsOpen);
            Assert.AreEqual(TickSpeed.Fast, gameManager.GetGameSpeed());
        }

        [Test]
        public void HandleQuitRequested_ActiveGame_WarnsAboutUnsavedProgress()
        {
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            OptionsMenuView view = OpenAndRender();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );

            GetField<Button>(view, "_quitButton").onClick.Invoke();

            Assert.IsTrue(confirmation.gameObject.activeSelf);
            Assert.AreEqual(
                "Quit to desktop? Any unsaved progress will be lost.",
                GetField<TextMeshProUGUI>(confirmation, "messageTextField").text
            );
        }

        [Test]
        public void HandleTabSelected_DirtyAudioSettingsDeclined_KeepsAudioTabOpen()
        {
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Audio);
            NormalizedSliderView slider = GetField<NormalizedSliderView[]>(view, "_volumeSliders")
                .First();
            GetField<Slider>(slider, "slider").onValueChanged.Invoke(0.37f);

            GetField<Button[]>(view, "_tabButtons")[(int)OptionsMenuTab.Graphics].onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            Assert.IsTrue(confirmation.gameObject.activeSelf);

            GetField<Button>(confirmation, "cancelButton").onClick.Invoke();

            Assert.IsFalse(confirmation.gameObject.activeSelf);
            Assert.IsTrue(GetField<GameObject>(view, "_audioPage").activeSelf);
        }

        [Test]
        public void TryCancel_ActiveRebind_CancelsRebindWithoutClosingWindow()
        {
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Controls);
            Button restore = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "BindingRestore0");
            Button badge = view.GetComponentsInChildren<Button>(true)
                .First(button =>
                    button.interactable
                    && button.name.StartsWith("BindingPrimaryBadge", StringComparison.Ordinal)
                );

            badge.onClick.Invoke();
            bool canceled = _controller.TryCancel();
            restore.onClick.Invoke();

            Assert.IsTrue(canceled);
            Assert.IsTrue(_controller.IsOpen);
        }

        [Test]
        public void HandleLoadRequested_NoSelection_LeavesWindowOpen()
        {
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");

            GetField<Button>(saveList, "_saveButton").onClick.Invoke();
            GetField<Button>(saveList, "_loadButton").onClick.Invoke();

            Assert.IsTrue(_controller.IsOpen);
        }

        [Test]
        public void HandleLoadRequested_SelectedSaveAfterOverwrite_WaitsForConfirmation()
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            _saveGameManager.SaveGameData(game, "existing_save", "Existing Save");
            _loadResult = true;
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");

            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow1")
                .onClick.Invoke();
            _controller.RenderWindows();
            GetField<Button>(saveList, "_saveButton").onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();
            GetField<Button>(saveList, "_loadButton").onClick.Invoke();

            Assert.IsTrue(confirmation.gameObject.activeSelf);
            Assert.AreEqual(
                "Load game? Any unsaved progress will be lost.",
                confirmation.GetComponentInChildren<TextMeshProUGUI>().text
            );
            Assert.IsNull(_loadedFileName);
            Assert.IsTrue(_controller.IsOpen);
        }

        [Test]
        public void HandleConfirmAccepted_LoadSave_LoadsThroughHostAndClosesWindow()
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            _saveGameManager.SaveGameData(game, "existing_save", "Existing Save");
            _loadResult = true;
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");

            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow1")
                .onClick.Invoke();
            _controller.RenderWindows();
            GetField<Button>(saveList, "_loadButton").onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();

            Assert.AreEqual("existing_save", _loadedFileName);
            Assert.IsTrue(_menuOpenWhenLoadCalled);
            Assert.IsFalse(_controller.IsOpen);
            Assert.AreEqual(
                "Existing Save",
                _saveGameManager.GetSavedGames().Single().Metadata.SaveDisplayName
            );
        }

        [Test]
        public void HandleConfirmDeclined_LoadSave_LeavesCurrentGameAndWindowOpen()
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            _saveGameManager.SaveGameData(game, "existing_save", "Existing Save");
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");

            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow1")
                .onClick.Invoke();
            _controller.RenderWindows();
            GetField<Button>(saveList, "_loadButton").onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            GetField<Button>(confirmation, "cancelButton").onClick.Invoke();

            Assert.IsNull(_loadedFileName);
            Assert.IsTrue(_controller.IsOpen);
            Assert.IsFalse(confirmation.gameObject.activeSelf);
        }

        [Test]
        public void HandleLoadRequested_NoActiveGame_LoadsImmediatelyWithoutConfirmation()
        {
            _saveGameManager.SaveGameData(CreateGame(), "existing_save", "Existing Save");
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");

            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow0")
                .onClick.Invoke();
            _controller.RenderWindows();
            GetField<Button>(saveList, "_loadButton").onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );

            Assert.IsFalse(confirmation.gameObject.activeSelf);
            Assert.AreEqual("existing_save", _loadedFileName);
            Assert.IsTrue(_menuOpenWhenLoadCalled);
            Assert.IsTrue(_controller.IsOpen);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleSaveRequested_ExistingSave_WaitsForConfirmation(bool submitName)
        {
            OptionsMenuView view = RequestExistingSaveOverwrite(submitName);
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );

            Assert.IsTrue(confirmation.gameObject.activeSelf);
            StringAssert.Contains(
                "Overwrite \"Existing Save\"?",
                confirmation.GetComponentInChildren<TextMeshProUGUI>().text
            );
            Assert.AreEqual(7, _saveGameManager.GetSavedGames().Single().Metadata.CurrentTick);
            Assert.AreEqual(
                "Existing Save",
                _saveGameManager.GetSavedGames().Single().Metadata.SaveDisplayName
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleConfirmAccepted_SaveOverwrite_WritesRequestedSave(bool submitName)
        {
            OptionsMenuView view = RequestExistingSaveOverwrite(submitName);
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );

            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();

            SaveGameEntry saved = _saveGameManager.GetSavedGames().Single();
            Assert.AreEqual("existing_save", saved.FileName);
            Assert.AreEqual(42, saved.Metadata.CurrentTick);
            Assert.AreEqual(
                submitName ? "Updated Save" : "Existing Save",
                saved.Metadata.SaveDisplayName
            );
            Assert.IsFalse(confirmation.gameObject.activeSelf);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleConfirmDeclined_SaveOverwrite_PreservesStoredGame(bool submitName)
        {
            OptionsMenuView view = RequestExistingSaveOverwrite(submitName);
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            string path = _saveGameManager.GetSaveFilePath("existing_save");
            byte[] before = File.ReadAllBytes(path);

            GetField<Button>(confirmation, "cancelButton").onClick.Invoke();
            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();

            CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
            Assert.AreEqual(7, _saveGameManager.GetSavedGames().Single().Metadata.CurrentTick);
            Assert.IsFalse(confirmation.gameObject.activeSelf);
        }

        [Test]
        public void TryCancel_SaveOverwrite_DismissesWithoutWriting()
        {
            OptionsMenuView view = RequestExistingSaveOverwrite(false);
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );

            Assert.IsTrue(_controller.TryCancel());
            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();

            Assert.IsTrue(_controller.IsOpen);
            Assert.IsFalse(confirmation.gameObject.activeSelf);
            Assert.AreEqual(7, _saveGameManager.GetSavedGames().Single().Metadata.CurrentTick);
        }

        [Test]
        public void HandleSaveRequested_ConsecutiveNewSaves_KeepsBothSaves()
        {
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");
            TMP_InputField rename = GetField<TMP_InputField>(saveList, "_renameField");

            foreach (string name in new[] { "First Save", "Second Save" })
            {
                view.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "SlotRow0")
                    .onClick.Invoke();
                rename.text = name;
                GetField<Button>(saveList, "_saveButton").onClick.Invoke();
                _controller.RenderWindows();
            }

            CollectionAssert.AreEquivalent(
                new[] { "First Save", "Second Save" },
                _saveGameManager.GetSavedGames().Select(entry => entry.Metadata.SaveDisplayName)
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task HandleLoadRequested_PendingOwner_ClosesOnlyAfterAcceptedCompletionAsync(
            bool accepted
        )
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            _saveGameManager.SaveGameData(game, "existing_save", "Existing Save");
            _loadCompletion = new TaskCompletionSource<bool>();
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow1")
                .onClick.Invoke();
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");

            GetField<Button>(saveList, "_loadButton").onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();

            Assert.IsTrue(_controller.IsOpen);
            Assert.IsTrue(_menuOpenWhenLoadCalled);
            Assert.AreSame(view, GetOpenView());
            _loadCompletion.SetResult(accepted);
            await _loadCompletion.Task;
            await Task.Yield();

            Assert.AreEqual(!accepted, _controller.IsOpen);
            if (!accepted)
                Assert.AreSame(view, GetOpenView());
        }

        [Test]
        public async Task HandleLoadRequested_CanceledOwner_LeavesViewOpenAndAllowsRetryAsync()
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            _saveGameManager.SaveGameData(game, "existing_save", "Existing Save");
            _loadCompletion = new TaskCompletionSource<bool>();
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow1")
                .onClick.Invoke();
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");
            Button load = GetField<Button>(saveList, "_loadButton");
            load.onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();

            _loadCompletion.SetCanceled();
            await Task.Yield();

            Assert.IsTrue(_controller.IsOpen);
            Assert.AreSame(view, GetOpenView());
            _loadCompletion = new TaskCompletionSource<bool>();
            load.onClick.Invoke();
            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();
            _loadCompletion.SetResult(true);
            await _loadCompletion.Task;
            await Task.Yield();

            Assert.IsFalse(_controller.IsOpen);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task HandleSaveRequested_PendingOwner_RefreshesOnlyAfterAcceptedCompletionAsync(
            bool accepted
        )
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            _saveGameManager.SaveGameData(game, "existing_save", "Existing Save");
            _saveCompletion = new TaskCompletionSource<bool>();
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow1")
                .onClick.Invoke();
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");
            Button save = GetField<Button>(saveList, "_saveButton");
            int dirtyCount = _dirtyCount;

            save.onClick.Invoke();
            GetField<Button>(
                GetField<ConfirmationDialogView>(view, "_confirmDialog"),
                "confirmButton"
            )
                .onClick.Invoke();
            save.onClick.Invoke();

            Assert.AreEqual(1, _saveRequests);
            Assert.AreEqual(dirtyCount, _dirtyCount);
            Assert.AreEqual(
                "Existing Save",
                _saveGameManager.GetSavedGames().Single().Metadata.SaveDisplayName
            );
            _saveCompletion.SetResult(accepted);
            await _saveCompletion.Task;
            await Task.Yield();

            Assert.AreEqual(dirtyCount + (accepted ? 1 : 0), _dirtyCount);
            Assert.IsTrue(_controller.IsOpen);
        }

        [Test]
        public async Task HandleSlotRenamed_PendingNewSave_DoesNotReportSuccessBeforeCompletionAsync()
        {
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            _saveCompletion = new TaskCompletionSource<bool>();
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow0")
                .onClick.Invoke();
            int dirtyCount = _dirtyCount;

            GetField<TMP_InputField>(saveList, "_renameField").onSubmit.Invoke("Pending Save");

            Assert.AreEqual(1, _saveRequests);
            Assert.AreEqual(dirtyCount, _dirtyCount);
            Assert.IsEmpty(_saveGameManager.GetSavedGames());
            _saveCompletion.SetResult(false);
            await _saveCompletion.Task;
            await Task.Yield();

            Assert.AreEqual(dirtyCount, _dirtyCount);
            Assert.IsEmpty(_saveGameManager.GetSavedGames());
        }

        [Test]
        public async Task HandleSaveRequested_WindowReopened_DoesNotRefreshReplacementViewAsync()
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            _saveGameManager.SaveGameData(game, "existing_save", "Existing Save");
            _saveCompletion = new TaskCompletionSource<bool>();
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow1")
                .onClick.Invoke();
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");
            GetField<Button>(saveList, "_saveButton").onClick.Invoke();
            GetField<Button>(
                GetField<ConfirmationDialogView>(view, "_confirmDialog"),
                "confirmButton"
            )
                .onClick.Invoke();
            _controller.Close();
            OptionsMenuView replacement = OpenAndRender();
            int dirtyCount = _dirtyCount;

            _saveCompletion.SetResult(true);
            await _saveCompletion.Task;
            await Task.Yield();

            Assert.AreSame(replacement, GetOpenView());
            Assert.AreEqual(dirtyCount, _dirtyCount);
        }

        [Test]
        public void RefreshSaveSlots_SavedDetails_RendersDifficultyAndTurn()
        {
            GameRoot game = CreateGame();
            game.Summary.Difficulty = GameDifficulty.Hard;
            game.CurrentTick = 42;
            _saveGameManager.SaveGameData(game, "hard_save", "Hard Save");

            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);

            TextMeshProUGUI metadata = view.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == "SlotMetadata0");
            Assert.AreEqual("Hard • Turn 42", metadata.text);
        }

        [Test]
        public void RefreshSaveSlots_CustomGame_RendersCustomAndTurn()
        {
            GameRoot game = CreateGame();
            game.Summary.Difficulty = GameDifficulty.Hard;
            game.Summary.GalaxySize = GameSize.Small;
            game.Summary.CustomSettings = new CustomGameSettings
            {
                GenerationConfig = new GameGenerationConfig(),
            };
            game.CurrentTick = 42;
            _saveGameManager.SaveGameData(game, "custom_save", "Custom Save");

            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);

            TextMeshProUGUI metadata = view.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == "SlotMetadata0");
            Assert.AreEqual("Custom • Turn 42", metadata.text);
        }

        [Test]
        public void HandleSaveRequested_ValidNewSaveName_EnablesButtonAndCreatesSave()
        {
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");
            Button saveButton = GetField<Button>(saveList, "_saveButton");
            RawImage disabledImage = GetField<RawImage>(saveList, "_saveDisabledImage");
            TMP_InputField rename = GetField<TMP_InputField>(saveList, "_renameField");

            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow0")
                .onClick.Invoke();
            Assert.IsFalse(saveButton.interactable);

            rename.text = "Created Save";
            Assert.IsTrue(saveButton.interactable);
            Assert.IsTrue(saveButton.targetGraphic.enabled);
            Assert.IsFalse(disabledImage.gameObject.activeSelf);

            saveButton.onClick.Invoke();

            Assert.AreEqual(
                "Created Save",
                _saveGameManager.GetSavedGames().Single().Metadata.SaveDisplayName
            );
        }

        [Test]
        public void RenderWindows_SaveDraftLosesFocus_PreservesDraftUntilExplicitSave()
        {
            _bootstrap.GetGameSessionManager().StartGame(CreateGame());
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = view.GetComponentInChildren<OptionsSaveListView>(true);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow0")
                .onClick.Invoke();
            TMP_InputField field = saveList.GetComponentInChildren<TMP_InputField>(true);
            field.text = "Campaign draft";

            field.onEndEdit.Invoke(field.text);
            _controller.RenderWindows();

            Assert.IsTrue(field.gameObject.activeSelf);
            Assert.AreEqual("Campaign draft", field.text);
            Assert.IsEmpty(_saveGameManager.GetSavedGames());
            saveList.transform.Find("SaveIcon").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual(
                "Campaign draft",
                _saveGameManager.GetSavedGames().Single().Metadata.SaveDisplayName
            );
            Assert.IsFalse(field.gameObject.activeSelf);
        }

        [Test]
        public void RefreshSaveSlots_PersistedSlotChanges_ReflectRenameCreationAndDeletion()
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            _saveGameManager.SaveGameData(game, "existing_save", "Existing Save");
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");
            TMP_InputField rename = GetField<TMP_InputField>(saveList, "_renameField");
            Button existingRow = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow1");

            existingRow.onClick.Invoke();
            existingRow.onClick.Invoke();
            rename.onSubmit.Invoke("Renamed Save");
            GetField<Button>(
                GetField<ConfirmationDialogView>(view, "_confirmDialog"),
                "confirmButton"
            )
                .onClick.Invoke();
            _controller.RenderWindows();
            Assert.AreEqual(
                "Renamed Save",
                _saveGameManager.GetSavedGames().Single().Metadata.SaveDisplayName
            );

            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow0")
                .onClick.Invoke();
            rename.onSubmit.Invoke("Created Save");
            _controller.RenderWindows();
            Assert.AreEqual(2, _saveGameManager.GetSavedGames().Count);

            view.GetComponentsInChildren<Button>(true)
                .First(button =>
                    button.name.StartsWith("SlotDelete", StringComparison.Ordinal)
                    && button.gameObject.activeSelf
                )
                .onClick.Invoke();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );
            GetField<Button>(confirmation, "confirmButton").onClick.Invoke();

            Assert.AreEqual(1, _saveGameManager.GetSavedGames().Count);
        }

        [Test]
        public void HandleMainMenuRequested_NoActiveGame_ClosesWindow()
        {
            OptionsMenuView view = OpenAndRender();

            GetField<Button>(view, "_mainMenuButton").onClick.Invoke();

            Assert.IsFalse(_controller.IsOpen);
        }

        [Test]
        public void HandleQuitRequested_NoActiveGameDeclined_KeepsWindowOpen()
        {
            OptionsMenuView view = OpenAndRender();
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                view,
                "_confirmDialog"
            );

            GetField<Button>(view, "_quitButton").onClick.Invoke();
            Assert.IsTrue(confirmation.gameObject.activeSelf);
            Assert.AreEqual(
                "Quit to desktop?",
                GetField<TextMeshProUGUI>(confirmation, "messageTextField").text
            );
            GetField<Button>(confirmation, "cancelButton").onClick.Invoke();

            Assert.IsFalse(confirmation.gameObject.activeSelf);
            Assert.IsTrue(_controller.IsOpen);
        }

        [Test]
        public void HandleViewDestroyed_DestroyedWindow_ClearsControllerState()
        {
            OptionsMenuView view = OpenAndRender();

            UnityEngine.Object.DestroyImmediate(view.gameObject);

            Assert.IsFalse(_controller.IsOpen);
        }

        [Test]
        public void Dispose_ThenOpen_ThrowsObjectDisposedException()
        {
            _controller.Open();
            _controller.Dispose();

            Assert.Throws<ObjectDisposedException>(() => _controller.Open());
        }

        [Test]
        public void RefreshSaveSlots_InjectedRoleQuery_UsesVisibleOwnerCopiesAndSinglePlayerSources()
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            _saveGameManager.SaveGameData(game, "single-player-source", "Single-player source");
            game.Metadata.MultiplayerCampaign = new MultiplayerCampaignIdentity
            {
                HostUserID = "host-account",
                GuestUserID = "guest-account",
                HostFactionID = "FNALL1",
                GuestFactionID = "FNEMP1",
            };
            string hostName = SaveGameManager.GetMultiplayerSaveFileName(
                game.Metadata.CampaignID,
                true,
                "checkpoint"
            );
            string guestName = SaveGameManager.GetMultiplayerSaveFileName(
                game.Metadata.CampaignID,
                false,
                "checkpoint"
            );
            _saveGameManager.SaveGameData(game, hostName, "Host checkpoint");
            _saveGameManager.SaveGameData(game, guestName, "Guest checkpoint");
            _controller.Dispose();
            _controller = CreateController(
                GetPrefab(),
                getSavedGames: () => _saveGameManager.GetSavedGames(true)
            );

            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);

            Assert.AreEqual(
                3,
                view.GetComponentsInChildren<Button>()
                    .Count(button => button.name.StartsWith("SlotRow", StringComparison.Ordinal))
            );
        }

        /// <summary>
        /// Opens the controller with a private settings file for this test.
        /// </summary>
        /// <returns>The settings manager used by the game.</returns>
        private UserSettingsManager UseTemporarySettings()
        {
            _controller.Dispose();
            var settings = new UserSettingsManager(
                _bootstrap.GetAudioManager(),
                _bootstrap.GetDisplayManager(),
                _bootstrap.GetInputManager(),
                Path.Combine(_saveDirectoryPath, "user-settings.json")
            );
            settings.Load();
            typeof(AppBootstrap)
                .GetField("_userSettingsManager", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_bootstrap, settings);
            _controller = CreateController(GetPrefab());
            return settings;
        }

        /// <summary>
        /// Opens the same settings file as the game with a separate in-memory selection.
        /// </summary>
        /// <param name="game">The game window's settings manager.</param>
        /// <returns>The editor window's copy of the saved settings.</returns>
        private UserSettingsManager LoadEditorSettings(UserSettingsManager game)
        {
            var editor = new UserSettingsManager(
                null,
                _bootstrap.GetDisplayManager(),
                null,
                game.GetSettingsFilePath()
            );
            editor.Load();
            return editor;
        }

        /// <summary>
        /// Opens Mods with a disabled release that has never been approved.
        /// </summary>
        /// <param name="toggle">The test mod's enable button.</param>
        /// <param name="dialog">The menu's shared confirmation dialog.</param>
        /// <returns>The displayed Options view.</returns>
        private OptionsMenuView OpenCodeMod(out Button toggle, out ConfirmationDialogView dialog)
        {
            _approvalsPath = Path.Combine(UserDataPaths.GameRoot, "approved-gameplay-code.txt");
            _previousApprovals = File.Exists(_approvalsPath)
                ? File.ReadAllBytes(_approvalsPath)
                : null;
            const string id = "approval-test";
            ContentPack pack = _bootstrap.GetContentPack();
            _testModDirectoryPath = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                id + Guid.NewGuid().ToString("N")
            );
            string assemblies = Path.Combine(_testModDirectoryPath, "Assemblies");
            Directory.CreateDirectory(assemblies);
            TestPackFixture.WriteAssembly(
                Path.Combine(assemblies, "Mod.dll"),
                Guid.NewGuid().ToString("N")
            );
            File.WriteAllText(
                Path.Combine(_testModDirectoryPath, "mod.xml"),
                $"<ContentModDefinition><ID>{id}</ID><DisplayName>Patrol</DisplayName><Version>1.0.0</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion></ContentModDefinition>"
            );
            _bootstrap
                .GetUserSettingsManager()
                .Settings.Content.SetModLoadOrder(
                    pack.Definition.ID,
                    Array.Empty<string>(),
                    packVersion: pack.Definition.Version
                );
            _controller.Dispose();
            _controller = CreateController(GetPrefab());
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Mods);
            dialog = GetField<ConfirmationDialogView>(view, "_confirmDialog");
            toggle = view.GetComponentsInChildren<SortableRowView>()
                .Single(row => row.ItemID == id)
                .Trailing.GetComponentInChildren<Button>();
            return view;
        }

        /// <summary>
        /// Opens an existing save and requests its replacement through the authored controls.
        /// </summary>
        /// <param name="submitName">Whether to submit an edited name with Return.</param>
        /// <returns>The open Options view.</returns>
        private OptionsMenuView RequestExistingSaveOverwrite(bool submitName)
        {
            GameRoot game = CreateGame();
            _bootstrap.GetGameSessionManager().StartGame(game);
            game.CurrentTick = 7;
            _saveGameManager.SaveGameData(game, "existing_save", "Existing Save");
            game.CurrentTick = 42;
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.SaveLoad);
            OptionsSaveListView saveList = GetField<OptionsSaveListView>(view, "_saveListView");
            Button row = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "SlotRow1");
            row.onClick.Invoke();
            _controller.RenderWindows();
            if (submitName)
            {
                row.onClick.Invoke();
                GetField<TMP_InputField>(saveList, "_renameField").onSubmit.Invoke("Updated Save");
            }
            else
                GetField<Button>(saveList, "_saveButton").onClick.Invoke();
            return view;
        }

        /// <summary>
        /// Creates a controller using the test's isolated save directory.
        /// </summary>
        /// <param name="prefab">The Options prefab.</param>
        /// <param name="showModsTab">Whether the controller exposes content management.</param>
        /// <param name="allowSaveLoad">Whether the owning interaction permits saved-game operations.</param>
        /// <param name="getSavedGames">The injected save visibility query.</param>
        /// <returns>The created controller.</returns>
        private OptionsMenuController CreateController(
            OptionsMenuView prefab,
            bool showModsTab = true,
            bool allowSaveLoad = true,
            Func<IReadOnlyList<SaveGameEntry>> getSavedGames = null
        )
        {
            return new OptionsMenuController(
                prefab,
                _windowRoot.transform,
                _windowManager,
                () => new Vector2Int(12, 34),
                _windowManager.DestroyWindow,
                _bootstrap,
                (fileName, displayName) =>
                {
                    GameRoot game = _bootstrap.GetGameSessionManager().GetActiveGame();
                    if (game == null)
                        return Task.FromResult(false);

                    _saveRequests++;
                    if (_saveCompletion != null)
                        return _saveCompletion.Task;
                    _saveGameManager.SaveGameData(game, fileName, displayName);
                    return Task.FromResult(true);
                },
                fileName =>
                {
                    _menuOpenWhenLoadCalled = _controller.IsOpen;
                    _loadedFileName = fileName;
                    return _loadCompletion?.Task ?? Task.FromResult(_loadResult);
                },
                () =>
                {
                    _dirtyCount++;
                    if (_failNextDirty)
                    {
                        _failNextDirty = false;
                        throw new InvalidOperationException("Injected menu refresh failure.");
                    }
                },
                _saveGameManager,
                showModsTab,
                getSavedGames,
                allowSaveLoad
            );
        }

        /// <summary>
        /// Opens and render.
        /// </summary>
        /// <param name="initialTab">The initial tab.</param>
        /// <returns>The result of open and render.</returns>
        private OptionsMenuView OpenAndRender(OptionsMenuTab initialTab = OptionsMenuTab.Gameplay)
        {
            _controller.Open(initialTab);
            return RenderOpenMenu();
        }

        /// <summary>
        /// Initializes and renders a menu opened by a button or a keyboard shortcut.
        /// </summary>
        /// <returns>The active menu view.</returns>
        private OptionsMenuView RenderOpenMenu()
        {
            OptionsMenuView view = GetOpenView();
            UIComponentTestHelper.InvokeLifecycle(
                GetField<OptionsSaveListView>(view, "_saveListView"),
                "Awake"
            );
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindows();
            return view;
        }

        /// <summary>
        /// Gets open view.
        /// </summary>
        /// <returns>The requested open view.</returns>
        private OptionsMenuView GetOpenView()
        {
            return (OptionsMenuView)_windowManager.Windows.Single().Content;
        }

        /// <summary>
        /// Adds another release of the current pack to the Mods picker.
        /// </summary>
        /// <param name="pack">The pack whose ID the new release shares.</param>
        private void CreateNewerRelease(ContentPack pack)
        {
            _testPackDirectoryPath = Path.Combine(
                pack.ContentRootPath,
                "Packs",
                "newer-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_testPackDirectoryPath);
            File.WriteAllText(
                Path.Combine(_testPackDirectoryPath, "pack.xml"),
                $"<ContentPack><ID>{pack.Definition.ID}</ID><Version>9.0.0</Version><DisplayName>Newer release</DisplayName></ContentPack>"
            );
        }

        /// <summary>
        /// Sets up a saved pack-release selection that differs from the global disabled list.
        /// </summary>
        /// <param name="enabled">Whether this release includes the installed add-on.</param>
        /// <param name="retained">Whether only an archived installation remains.</param>
        /// <param name="additionalRelease">Whether another pack release is also installed.</param>
        private void PrepareReleaseMembership(
            bool enabled,
            bool retained = false,
            bool additionalRelease = true
        )
        {
            ContentPack pack = _bootstrap.GetContentPack();
            const string modID = "versioned-selection";
            _testModDirectoryPath = Path.Combine(
                Directory.GetParent(pack.ContentRootPath).FullName,
                "Mods",
                "selection-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_testModDirectoryPath);
            File.WriteAllText(
                Path.Combine(_testModDirectoryPath, "pack.xml"),
                $"<ContentPackage Type='Mod'><ID>{modID}</ID><Version>1.0.0</Version><DisplayName>Versioned selection</DisplayName><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion></ContentPackage>"
            );
            if (additionalRelease)
                CreateNewerRelease(pack);
            if (retained)
            {
                string archive = Path.Combine(
                    Directory.GetParent(_testModDirectoryPath).FullName,
                    ".versions"
                );
                Directory.CreateDirectory(archive);
                string target = Path.Combine(archive, Path.GetFileName(_testModDirectoryPath));
                Directory.Move(_testModDirectoryPath, target);
                _testModDirectoryPath = target;
            }
            UserContentSettings preferences = _bootstrap.GetUserSettingsManager().Settings.Content;
            preferences.ActivePackID = pack.Definition.ID;
            preferences.ActivePackVersion = pack.Definition.Version;
            preferences.SetModLoadOrder(
                pack.Definition.ID,
                enabled ? new[] { modID } : Array.Empty<string>(),
                enabled ? new[] { "1.0.0" } : Array.Empty<string>(),
                pack.Definition.Version
            );
            preferences.DisabledModIDs = enabled ? new[] { modID } : Array.Empty<string>();
            _controller.Dispose();
            _controller = CreateController(GetPrefab());
        }

        /// <summary>
        /// Gets prefab.
        /// </summary>
        /// <returns>The requested prefab.</returns>
        private static OptionsMenuView GetPrefab()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath);
            OptionsMenuView view = prefab == null ? null : prefab.GetComponent<OptionsMenuView>();
            if (view == null)
                throw new InvalidOperationException($"Missing OptionsMenuView at {_prefabPath}.");

            return view;
        }

        /// <summary>
        /// Creates one malformed installation whose directory fallback collides with a healthy
        /// pack's declared ID.
        /// </summary>
        /// <param name="packID">The shared discovered pack ID.</param>
        /// <returns>The installation directories to remove after the test.</returns>
        private string[] CreatePackSelectionCollision(string packID)
        {
            string packsRoot = Path.Combine(_bootstrap.GetContentPack().ContentRootPath, "Packs");
            string malformedDirectory = Path.Combine(packsRoot, packID);
            string healthyDirectory = Path.Combine(
                packsRoot,
                "ZZZ-Healthy-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(malformedDirectory);
            Directory.CreateDirectory(healthyDirectory);
            File.WriteAllText(
                Path.Combine(malformedDirectory, "pack.xml"),
                $"<ContentPack><ID>{packID}</ID>"
            );
            File.WriteAllText(
                Path.Combine(healthyDirectory, "pack.xml"),
                $"<ContentPack><ID>{packID}</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Healthy Duplicate</DisplayName></ContentPack>"
            );
            return new[] { malformedDirectory, healthyDirectory };
        }

        /// <summary>
        /// Creates two readable installations that declare the same pack ID.
        /// </summary>
        /// <param name="packID">The duplicated declared pack ID.</param>
        /// <returns>The installation directories to remove after the test.</returns>
        private string[] CreateReadablePackDuplicates(string packID)
        {
            string packsRoot = Path.Combine(_bootstrap.GetContentPack().ContentRootPath, "Packs");
            string firstDirectory = Path.Combine(
                packsRoot,
                "Duplicate-A-" + Guid.NewGuid().ToString("N")
            );
            string secondDirectory = Path.Combine(
                packsRoot,
                "Duplicate-B-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(firstDirectory);
            Directory.CreateDirectory(secondDirectory);
            File.WriteAllText(
                Path.Combine(firstDirectory, "pack.xml"),
                $"<ContentPack><ID>{packID}</ID><Version>1.0.0</Version>"
                    + "<DisplayName>First Duplicate</DisplayName></ContentPack>"
            );
            File.WriteAllText(
                Path.Combine(secondDirectory, "pack.xml"),
                $"<ContentPack><ID>{packID}</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Second Duplicate</DisplayName></ContentPack>"
            );
            return new[] { firstDirectory, secondDirectory };
        }

        /// <summary>
        /// Fails one real rebind startup through the controller's injected refresh callback.
        /// </summary>
        /// <returns>The settings view after recovery has rendered.</returns>
        private OptionsMenuView CreateFailedRebindView()
        {
            OptionsMenuView view = OpenStrategyControls();
            _failNextDirty = true;
            LogAssert.Expect(LogType.Error, new Regex("Shortcut rebinding failed:"));
            GetRebindBadge(view, "Increase Game Speed").onClick.Invoke();
            InputSystem.Update();
            _controller.RenderWindows();
            return view;
        }

        /// <summary>
        /// Opens strategy bindings through the Controls scope button.
        /// </summary>
        /// <returns>The active Options view.</returns>
        private OptionsMenuView OpenStrategyControls()
        {
            OptionsMenuView view = OpenAndRender(OptionsMenuTab.Controls);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "StrategyControlsTab")
                .onClick.Invoke();
            return view;
        }

        /// <summary>
        /// Verifies the rendered state text for one toggle row.
        /// </summary>
        /// <param name="row">The toggle row.</param>
        /// <param name="enabled">The expected staged state.</param>
        private static void AssertToggleState(OptionsToggleRowView row, bool enabled)
        {
            Assert.That(
                row.GetComponentsInChildren<TMP_Text>(true).Select(text => text.text),
                Does.Contain(enabled ? "ON" : "OFF")
            );
        }

        /// <summary>
        /// Finds one action's editable primary shortcut in the rendered controls table.
        /// </summary>
        /// <param name="view">The rendered options view.</param>
        /// <param name="action">The action caption.</param>
        /// <returns>The primary binding button.</returns>
        private static Button GetRebindBadge(OptionsMenuView view, string action)
        {
            TextMeshProUGUI label = view.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.text == action);
            string row = label.name.Substring("BindingAction".Length);
            return view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "BindingPrimaryBadge" + row);
        }

        /// <summary>
        /// Gets field.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <param name="fieldName">The field name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested field.</returns>
        private static T GetField<T>(object target, string fieldName)
        {
            return (T)
                target
                    .GetType()
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(target);
        }

        /// <summary>
        /// Creates game.
        /// </summary>
        /// <returns>The created game.</returns>
        private GameRoot CreateGame()
        {
            ContentPack contentPack = _bootstrap.GetContentPack();
            return new GameRoot
            {
                Summary = new GameSummary
                {
                    PackID = contentPack.Definition.ID,
                    PackVersion = contentPack.Definition.Version,
                    ScenarioID = contentPack.Scenario.ID,
                    PlayerFactionID = contentPack.Scenario.DefaultPlayerFactionID,
                },
                Galaxy = new GalaxyMap(),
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
    }
}
