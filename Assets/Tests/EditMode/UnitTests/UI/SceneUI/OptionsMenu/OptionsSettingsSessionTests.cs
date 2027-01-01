using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Rebellion.Tests.UI.SceneUI.OptionsMenu
{
    [TestFixture]
    public sealed class OptionsSettingsSessionTests
    {
        private AudioManager _audioManager;
        private DisplayManager _displayManager;
        private int _displayApplicationCount;
        private Vector2Int _appliedResolution;
        private FullScreenMode _appliedFullScreenMode;
        private bool _previousRunInBackground;
        private GameObject _inputRoot;
        private InputManager _inputManager;
        private string _settingsPath;
        private OptionsSettingsSession _session;
        private UserSettingsManager _userSettings;

        /// <summary>
        /// Creates a settings session backed by deterministic display and input services.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _previousRunInBackground = Application.runInBackground;
            DestroyAudioManagers();
            _audioManager = AudioManager.EnsureExists();
            _inputRoot = new GameObject("OptionsSettingsSessionTests.InputManager");
            _inputManager = _inputRoot.AddComponent<InputManager>();
            _displayManager = new DisplayManager(
                () =>
                    new List<Vector2Int> { new Vector2Int(1280, 720), new Vector2Int(1920, 1080) },
                () => new Vector2Int(1920, 1080),
                (width, height, mode) =>
                {
                    _displayApplicationCount++;
                    _appliedResolution = new Vector2Int(width, height);
                    _appliedFullScreenMode = mode;
                }
            );
            _settingsPath = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-options-session-{Guid.NewGuid():N}.json"
            );
            _userSettings = new UserSettingsManager(
                _audioManager,
                _displayManager,
                _inputManager,
                _settingsPath
            );
            _userSettings.Load();
            _session = new OptionsSettingsSession(
                _userSettings,
                _displayManager,
                _audioManager,
                _inputManager
            );
            _session.Begin();
            _displayApplicationCount = 0;
        }

        /// <summary>
        /// Removes the runtime owners and temporary settings files created by each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Application.runInBackground = _previousRunInBackground;
            if (_inputRoot != null)
                UnityEngine.Object.DestroyImmediate(_inputRoot);
            DestroyAudioManagers();
            DeleteIfPresent(_settingsPath);
            DeleteIfPresent(_settingsPath + ".tmp");
        }

        [Test]
        public void SetLanguage_RevertedChoice_PreservesAppliedLanguage()
        {
            _session.SetLanguage("pl");
            Assert.IsTrue(_session.IsDirty);
            _session.Revert();
            Assert.AreEqual("en", _session.UserInterface.Language);
        }

        [Test]
        public void Commit_ChangedLanguage_RetainsSelectionWhenReopened()
        {
            _session.SetLanguage("pl");
            _session.Commit();
            _session.Begin();
            Assert.AreEqual("pl", _session.UserInterface.Language);
        }

        [Test]
        public void ApplyPreset_RevertAndCommit_PreservesCustomKeysAndSelectedDefaults()
        {
            InputAction pause = _inputManager.Asset.FindAction("Strategy/PauseGame", true);
            pause.ApplyBindingOverride(0, "<Keyboard>/j");
            _session.Begin();
            using OptionsBindingSession bindings = new(_inputManager);
            bindings.Changed += _session.MarkInputChanged;
            bindings.ApplyPreset(_session.Input, true);
            Assert.IsTrue(_session.IsDirty);
            _session.Revert();
            Assert.IsFalse(_session.Input.OriginalControls);
            Assert.AreEqual("<Keyboard>/j", pause.bindings[0].effectivePath);
            bindings.ApplyPreset(_session.Input, true);
            _session.Commit();
            Assert.IsTrue(_userSettings.Settings.Input.OriginalControls);
            bindings.ApplyPreset(_session.Input, false);
            _session.Revert();
            Assert.IsTrue(_session.Input.OriginalControls);
            Assert.AreEqual("<Keyboard>/p", pause.bindings[2].effectivePath);
            Assert.IsFalse(_session.IsDirty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Commit_SettingsFileLocked_DiscardKeepsLastAppliedControls(bool original)
        {
            using var bindings = new OptionsBindingSession(_inputManager);
            bindings.Changed += _session.MarkInputChanged;
            bindings.ApplyPreset(_session.Input, original);
            _session.Commit();
            string previous = _inputManager.SaveBindingOverrides();
            UserInputSettings camera = _userSettings.Settings.Input;

            bindings.ApplyPreset(_session.Input, !original);
            _session.ToggleTacticalCameraInversion(CameraInversionSetting.Zoom);
            using (File.Open(_settingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<IOException>(_session.Commit);

            Assert.IsTrue(_session.IsDirty);
            Assert.AreEqual(original, camera.OriginalControls);
            Assert.IsFalse(camera.TacticalInvertZoom);
            _session.Revert();
            Assert.AreEqual(previous, _inputManager.SaveBindingOverrides());

            // Shutdown saves the active settings again, even after the player chose Discard.
            _userSettings.SaveActiveSettings();
            UserInputSettings saved = _userSettings.Load().Input;
            Assert.AreEqual(original, saved.OriginalControls);
            Assert.AreEqual(previous, saved.BindingOverridesJson);
            Assert.IsFalse(saved.TacticalInvertZoom);
        }

        [Test]
        public void Commit_SettingsFileLocked_RetryAppliesThePendingChanges()
        {
            _userSettings.SaveActiveSettings();
            using var bindings = new OptionsBindingSession(_inputManager);
            bindings.Changed += _session.MarkInputChanged;
            bindings.ApplyPreset(_session.Input, true);
            _session.SetVolume(0, 0.25f);
            string expected = _inputManager.SaveBindingOverrides();

            using (File.Open(_settingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<IOException>(_session.Commit);

            Assert.AreEqual(1f, _userSettings.Settings.Audio.MasterVolume);
            _session.Commit();
            Assert.IsFalse(_session.IsDirty);
            var saved = _userSettings.Load();
            Assert.IsTrue(saved.Input.OriginalControls);
            Assert.AreEqual(expected, saved.Input.BindingOverridesJson);
            Assert.AreEqual(0.25f, saved.Audio.MasterVolume);
        }

        [Test]
        public void Commit_ContentChangedWhileOptionsOpen_KeepsTheNewSelection()
        {
            _userSettings.Settings.Content.SetActivePack("other", "1.0.0", "scenario");
            _session.ToggleTacticalCameraInversion(CameraInversionSetting.Zoom);

            _session.Commit();

            Assert.AreEqual("other", _userSettings.Settings.Content.ActivePackID);
            var saved = _userSettings.Load();
            Assert.AreEqual("other", saved.Content.ActivePackID);
            Assert.AreEqual("scenario", saved.Content.ActiveScenarioID);
            Assert.IsTrue(saved.Input.TacticalInvertZoom);
        }

        [Test]
        public void Commit_RunningBattle_UpdatesCameraSettingsInPlace()
        {
            UserInputSettings battle = _userSettings.Settings.Input;
            _session.SetTacticalCameraSpeed(CameraSpeedSetting.Zoom, 0);
            _session.ToggleTacticalCameraInversion(CameraInversionSetting.Zoom);
            Assert.AreEqual(1f, battle.TacticalZoomSpeed);
            Assert.IsFalse(battle.TacticalInvertZoom);

            _session.Commit();

            Assert.AreSame(battle, _userSettings.Settings.Input);
            Assert.AreEqual(0.25f, battle.TacticalZoomSpeed);
            Assert.IsTrue(battle.TacticalInvertZoom);
            _session.RestoreDefaults(OptionsMenuTab.Controls);
            _session.Revert();
            Assert.AreEqual(0.25f, battle.TacticalZoomSpeed);
            Assert.IsTrue(battle.TacticalInvertZoom);
            _session.RestoreDefaults(OptionsMenuTab.Controls);
            _session.Commit();
            Assert.AreEqual(1f, battle.TacticalZoomSpeed);
            Assert.IsFalse(battle.TacticalInvertZoom);
        }

        [Test]
        public void TacticalCameraSettings_Changed_RevertSaveAndReset()
        {
            _session.SetTacticalCameraSpeed(CameraSpeedSetting.Pan, 1);
            _session.SetTacticalCameraSpeed(CameraSpeedSetting.Orbit, 0);
            _session.SetTacticalCameraSpeed(CameraSpeedSetting.Boost, 1);
            _session.SetTacticalCameraSpeed(CameraSpeedSetting.Zoom, 0);
            _session.ToggleTacticalCameraInversion(CameraInversionSetting.OrbitX);
            _session.ToggleTacticalCameraInversion(CameraInversionSetting.OrbitY);
            _session.ToggleTacticalCameraInversion(CameraInversionSetting.Zoom);
            Assert.IsTrue(_session.IsDirty);
            Assert.AreEqual((2.5f, 0.25f, 4f, 0.25f), ReadCameraSpeeds());

            _session.Revert();
            Assert.AreEqual((1f, 1f, 2f, 1f), ReadCameraSpeeds());
            Assert.IsFalse(_session.Input.TacticalInvertOrbitX);
            Assert.IsFalse(_session.Input.TacticalInvertOrbitY);
            Assert.IsFalse(_session.Input.TacticalInvertZoom);
            Assert.IsFalse(_session.IsDirty);

            _session.SetTacticalCameraSpeed(CameraSpeedSetting.Boost, 1);
            _session.SetTacticalCameraSpeed(CameraSpeedSetting.Zoom, 0);
            _session.ToggleTacticalCameraInversion(CameraInversionSetting.OrbitX);
            _session.ToggleTacticalCameraInversion(CameraInversionSetting.OrbitY);
            _session.ToggleTacticalCameraInversion(CameraInversionSetting.Zoom);
            _session.Commit();
            _userSettings.Load();

            Assert.AreEqual(4f, _userSettings.Settings.Input.TacticalPanBoost);
            Assert.AreEqual(0.25f, _userSettings.Settings.Input.TacticalZoomSpeed);
            Assert.IsTrue(_userSettings.Settings.Input.TacticalInvertOrbitX);
            Assert.IsTrue(_userSettings.Settings.Input.TacticalInvertOrbitY);
            Assert.IsTrue(_userSettings.Settings.Input.TacticalInvertZoom);

            _session.RestoreDefaults(OptionsMenuTab.Controls);
            Assert.AreEqual((1f, 1f, 2f, 1f), ReadCameraSpeeds());
            Assert.IsFalse(_session.Input.TacticalInvertOrbitX);
            Assert.IsFalse(_session.Input.TacticalInvertOrbitY);
            Assert.IsFalse(_session.Input.TacticalInvertZoom);
        }

        /// <summary>
        /// Reads the current camera multipliers from the settings owner.
        /// </summary>
        /// <returns>The four camera speed multipliers.</returns>
        private (float Pan, float Orbit, float Boost, float Zoom) ReadCameraSpeeds()
        {
            UserInputSettings settings = _session.Input;
            return (
                settings.TacticalPanSpeed,
                settings.TacticalOrbitSpeed,
                settings.TacticalPanBoost,
                settings.TacticalZoomSpeed
            );
        }

        [Test]
        public void ToggleChatSounds_Disabled_MarksSessionDirty()
        {
            _session.ToggleChatSounds();

            Assert.IsFalse(_session.Audio.ChatSoundsEnabled);
            Assert.IsTrue(_session.IsDirty);
        }

        [Test]
        public void ToggleChatSounds_ReturnedToSnapshot_ClearsDirtyState()
        {
            _session.ToggleChatSounds();
            _session.ToggleChatSounds();

            Assert.IsFalse(_session.IsDirty);
        }

        [Test]
        public void Revert_ChatSoundsChanged_RestoresPreference()
        {
            _session.ToggleChatSounds();

            _session.Revert();

            Assert.IsTrue(_session.Audio.ChatSoundsEnabled);
            Assert.IsFalse(_session.IsDirty);
        }

        [Test]
        public void Commit_ChatSoundsDisabled_PersistsPreferenceWithRuntimeVolumes()
        {
            _session.ToggleChatSounds();

            _session.Commit();

            UserSettingsManager reopened = new(null, _displayManager, null, _settingsPath);
            Assert.IsFalse(reopened.Load().Audio.ChatSoundsEnabled);
            Assert.IsFalse(_session.Audio.ChatSoundsEnabled);
            Assert.IsFalse(_session.IsDirty);
        }

        [Test]
        public void RestoreDefaults_AudioSelected_EnablesChatSounds()
        {
            _session.ToggleChatSounds();
            _session.Commit();

            _session.RestoreDefaults(OptionsMenuTab.Audio);

            Assert.IsTrue(_session.Audio.ChatSoundsEnabled);
            Assert.IsTrue(_session.IsDirty);
        }

        [Test]
        public void MarkInputChanged_UnrecoverableInput_DoesNotMarkInputDirty()
        {
            InputAction action = _inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
            action.ApplyBindingOverride(0, "<Keyboard>/v");
            _inputManager.RequireInputRestart();

            _session.MarkInputChanged();

            Assert.IsFalse(_session.IsDirty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Commit_UnrecoverableInput_PreservesSavedBindingsAndPreset(bool original)
        {
            using var bindings = new OptionsBindingSession(_inputManager);
            bindings.Changed += _session.MarkInputChanged;
            bindings.ApplyPreset(_session.Input, original);
            InputAction action = _inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
            action.ApplyBindingOverride(0, "<Keyboard>/v");
            _session.Commit();
            string saved = _userSettings.Settings.Input.BindingOverridesJson;
            bindings.ApplyPreset(_session.Input, !original);
            _inputManager.RequireInputRestart();
            _session.MarkInputChanged();
            bool inputDirty = _session.IsDirty;
            _session.SetVolume(2, 0.25f);

            Assert.DoesNotThrow(_session.Commit);

            global::UserSettings persisted = JsonUtility.FromJson<global::UserSettings>(
                File.ReadAllText(_settingsPath)
            );
            Assert.AreEqual(saved, persisted.Input.BindingOverridesJson);
            Assert.AreEqual(original, persisted.Input.OriginalControls);
            Assert.IsFalse(inputDirty);
            Assert.IsFalse(_session.IsDirty);
        }

        [Test]
        public void SetVolume_ReturnedToSnapshot_ClearsDirtyState()
        {
            _session.SetVolume(2, 0.25f);
            Assert.IsTrue(_session.IsDirty);

            _session.SetVolume(2, 1f);

            Assert.IsFalse(_session.IsDirty);
        }

        [Test]
        public void GraphicsChanges_ReturnedToSnapshot_ClearDirtyState()
        {
            _session.StepResolution(-1);
            Assert.IsTrue(_session.IsDirty);
            _session.StepResolution(1);
            Assert.IsFalse(_session.IsDirty);

            _session.StepFullScreen(1);
            Assert.IsTrue(_session.IsDirty);
            _session.StepFullScreen(-1);
            Assert.IsFalse(_session.IsDirty);

            _session.ToggleTactical(UserTacticalOption.Starfield);
            Assert.IsTrue(_session.IsDirty);
            _session.ToggleTactical(UserTacticalOption.Starfield);
            Assert.IsFalse(_session.IsDirty);
        }

        /// <summary>
        /// Verifies returning a graphics setting to its snapshot clears the dirty state.
        /// </summary>
        [Test]
        public void StepGraphics_ReturnedToSnapshot_ClearsDirtyState()
        {
            _session.StepGraphics(UserGraphicsSetting.AntiAliasing, 1);
            Assert.IsTrue(_session.IsDirty);

            _session.StepGraphics(UserGraphicsSetting.AntiAliasing, -1);

            Assert.IsFalse(_session.IsDirty);
        }

        /// <summary>
        /// Verifies stepping the quality preset updates all preset-owned settings.
        /// </summary>
        [Test]
        public void StepGraphics_QualityPreset_UpdatesPresetOwnedSettings()
        {
            _session.StepGraphics(UserGraphicsSetting.QualityPreset, -1);

            Assert.AreEqual(4, _session.Video.QualityLevel);
            Assert.AreEqual((int)UserAntiAliasingMode.Taa, _session.Video.AntiAliasingMode);
            Assert.IsTrue(_session.Video.AmbientOcclusion);
            Assert.IsTrue(_session.Video.Bloom);
            Assert.IsFalse(_session.Video.MotionBlur);
            Assert.IsFalse(_session.Video.GraphicsPresetCustomized);
        }

        /// <summary>
        /// Verifies editing a preset-owned setting changes the preset label to Custom.
        /// </summary>
        [Test]
        public void StepGraphics_PresetOwnedSetting_MarksPresetCustom()
        {
            _session.StepGraphics(UserGraphicsSetting.AntiAliasing, -1);

            Assert.IsTrue(_session.Video.GraphicsPresetCustomized);
            Assert.AreEqual(
                "Custom",
                _session.GetGraphicsValues()[UserGraphicsSetting.QualityPreset].Label
            );
        }

        /// <summary>
        /// Verifies that VSync communicates and enforces its ownership of frame pacing.
        /// </summary>
        [Test]
        public void GetGraphicsValues_VSyncEnabled_DisablesFrameRateLimitControl()
        {
            OptionsGraphicsValue value = _session.GetGraphicsValues()[
                UserGraphicsSetting.FrameRateLimit
            ];

            Assert.IsFalse(value.Available);
            Assert.AreEqual("Controlled by VSync", value.Label);

            _session.StepGraphics(UserGraphicsSetting.FrameRateLimit, 1);

            Assert.AreEqual(0, _session.Video.FrameRateLimit);

            _session.StepGraphics(UserGraphicsSetting.VerticalSync, 1);
            value = _session.GetGraphicsValues()[UserGraphicsSetting.FrameRateLimit];

            Assert.IsTrue(value.Available);
            Assert.AreEqual("Unlimited", value.Label);
        }

        /// <summary>
        /// Verifies that changing a setting outside preset ownership preserves the preset label.
        /// </summary>
        [Test]
        public void StepGraphics_VerticalSyncChanged_PreservesPresetSelection()
        {
            _session.StepGraphics(UserGraphicsSetting.VerticalSync, 1);

            Assert.IsFalse(_session.Video.GraphicsPresetCustomized);
            Assert.AreEqual(
                "Ultra",
                _session.GetGraphicsValues()[UserGraphicsSetting.QualityPreset].Label
            );
        }

        /// <summary>
        /// Verifies settings that require runtime hardware support expose availability separately
        /// from their player-facing value.
        /// </summary>
        [Test]
        public void GetGraphicsValues_RuntimeManagerUnavailable_MarksHardwareOptionsUnavailable()
        {
            Dictionary<UserGraphicsSetting, OptionsGraphicsValue> values =
                _session.GetGraphicsValues();

            Assert.IsFalse(values[UserGraphicsSetting.HdrOutput].Available);
            Assert.AreEqual("Unavailable", values[UserGraphicsSetting.HdrOutput].Label);
            Assert.IsTrue(values[UserGraphicsSetting.Bloom].Available);

            Assert.IsFalse(_session.IsDirty);
        }

        /// <summary>
        /// Verifies Graphics-page defaults restore the complete default graphics profile.
        /// </summary>
        [Test]
        public void RestoreDefaults_GraphicsSelected_RestoresGraphicsDefaults()
        {
            _session.StepGraphics(UserGraphicsSetting.AntiAliasing, 1);
            _session.StepGraphics(UserGraphicsSetting.VerticalSync, 1);
            _session.StepGraphics(UserGraphicsSetting.FrameRateLimit, 1);

            _session.RestoreDefaults(OptionsMenuTab.Graphics);

            Assert.AreEqual((int)UserAntiAliasingMode.Taa, _session.Video.AntiAliasingMode);
            Assert.AreEqual(0, _session.Video.FrameRateLimit);
            Assert.IsTrue(_session.Video.VerticalSync);
            Assert.AreEqual((int)FullScreenMode.FullScreenWindow, _session.Video.FullScreenMode);
        }

        [Test]
        public void DisplayChanges_Default_ApplyOnlyWhenCommitted()
        {
            _session.StepResolution(-1);
            _session.StepFullScreen(1);

            Assert.AreEqual(0, _displayApplicationCount);

            _session.Revert();

            Assert.AreEqual(0, _displayApplicationCount);

            _session.StepResolution(-1);
            _session.StepFullScreen(1);
            _session.Commit();

            Assert.AreEqual(1, _displayApplicationCount);
            Assert.AreEqual(new Vector2Int(1280, 720), _appliedResolution);
            Assert.AreEqual(FullScreenMode.Windowed, _appliedFullScreenMode);
        }

        [TestCase(UserGameplayOption.PauseAfterEnemyBombardment)]
        [TestCase(UserGameplayOption.PauseWhenSpaceBattleBegins)]
        [TestCase(UserGameplayOption.RunInBackground)]
        public void GameplayChanges_ReturnedToSnapshot_ClearDirtyState(UserGameplayOption option)
        {
            _session.ToggleGameplay(option);
            Assert.IsTrue(_session.IsDirty);

            _session.ToggleGameplay(option);

            Assert.IsFalse(_session.IsDirty);
        }

        [Test]
        public void ToggleAnalytics_ChangedThenReverted_RestoresUndecidedChoice()
        {
            _session.ToggleAnalytics();
            Assert.IsTrue(_session.IsDirty);
            Assert.AreEqual(UserAnalyticsConsent.Granted, _session.Analytics.Consent);

            _session.Revert();

            Assert.IsFalse(_session.IsDirty);
            Assert.AreEqual(UserAnalyticsConsent.Undecided, _session.Analytics.Consent);
        }

        [Test]
        public void RestoreDefaults_GameplaySelected_RestoresGameplayAndPreservesUserInterfaceSettings()
        {
            _session.ToggleUserInterface(UserInterfaceOption.ShowUnitCardStats);
            _session.SetGameLaunchSpeed(GameLaunchSpeed.Fast);
            _session.ToggleGameplay(UserGameplayOption.PauseWhenSpaceBattleBegins);
            _session.ToggleGameplay(UserGameplayOption.RunInBackground);

            _session.RestoreDefaults(OptionsMenuTab.Gameplay);

            Assert.IsTrue(_session.UserInterface.ShowUnitCardStats);
            Assert.AreEqual(GameLaunchSpeed.Unchanged, _session.Gameplay.GameLaunchSpeed);
            Assert.IsTrue(_session.Gameplay.PauseWhenSpaceBattleBegins);
            Assert.IsFalse(_session.Gameplay.RunInBackground);
        }

        [Test]
        public void RunInBackground_ChangedBeforeCommit_AppliesOnlyWhenCommitted()
        {
            Assert.IsFalse(Application.runInBackground);
            _session.ToggleGameplay(UserGameplayOption.RunInBackground);
            Assert.IsFalse(Application.runInBackground);

            _session.Revert();
            Assert.IsFalse(_session.Gameplay.RunInBackground);
            Assert.IsFalse(Application.runInBackground);

            _session.ToggleGameplay(UserGameplayOption.RunInBackground);
            _session.Commit();
            Assert.IsTrue(Application.runInBackground);
            Assert.IsTrue(_userSettings.Settings.Gameplay.RunInBackground);
        }

        [Test]
        public void ToggleGameplay_BeforeCommit_DoesNotPersistDraft()
        {
            _session.ToggleGameplay(UserGameplayOption.DisableBriefings);
            _session.ToggleGameplay(UserGameplayOption.RunInBackground);

            _userSettings.SaveActiveSettings();

            UserSettingsManager reopened = new(null, _displayManager, null, _settingsPath);
            global::UserSettings persisted = reopened.Load();
            Assert.IsTrue(_session.Gameplay.DisableBriefings);
            Assert.IsTrue(_session.Gameplay.RunInBackground);
            Assert.IsFalse(persisted.Gameplay.DisableBriefings);
            Assert.IsFalse(persisted.Gameplay.RunInBackground);
        }

        [Test]
        public void SetVolume_BeforeCommit_DoesNotPersistPreviewOnShutdown()
        {
            _session.SetVolume(0, 0.25f);

            _userSettings.SaveActiveSettings();

            UserSettingsManager reopened = new(null, _displayManager, null, _settingsPath);
            global::UserSettings persisted = reopened.Load();
            Assert.AreEqual(0.25f, _session.Audio.MasterVolume);
            Assert.AreEqual(1f, persisted.Audio.MasterVolume);
        }

        [Test]
        public void RestoreDefaults_UserInterfaceSelected_RestoresUserInterfaceAndPreservesGameplaySettings()
        {
            _session.ToggleUserInterface(UserInterfaceOption.QuickOpenMapItems);
            _session.ToggleUserInterface(UserInterfaceOption.ShowIdleBar);
            _session.ToggleUserInterface(UserInterfaceOption.KeepIdleBarOpen);
            _session.ToggleUserInterface(UserInterfaceOption.KeepIdleBarAboveWindows);
            _session.ToggleUserInterface(UserInterfaceOption.ShowUnitCardStats);
            _session.ToggleUserInterface(UserInterfaceOption.ShowFrameRate);
            _session.SetIdleBarLocation(IdleBarLocation.BottomLeft);
            _session.SetGameLaunchSpeed(GameLaunchSpeed.Fast);

            _session.RestoreDefaults(OptionsMenuTab.UserInterface);

            Assert.IsFalse(_session.UserInterface.QuickOpenMapItems);
            Assert.IsTrue(_session.UserInterface.ShowIdleBar);
            Assert.IsFalse(_session.UserInterface.KeepIdleBarOpen);
            Assert.IsFalse(_session.UserInterface.KeepIdleBarAboveWindows);
            Assert.IsFalse(_session.UserInterface.ShowUnitCardStats);
            Assert.IsFalse(_session.UserInterface.ShowFrameRate);
            Assert.AreEqual(IdleBarLocation.TopRight, _session.UserInterface.IdleBarLocation);
            Assert.AreEqual(GameLaunchSpeed.Fast, _session.Gameplay.GameLaunchSpeed);
        }

        [Test]
        public void IdleBarLocation_ReturnedToSnapshot_ClearsDirtyState()
        {
            _session.SetIdleBarLocation(IdleBarLocation.BottomRight);
            Assert.IsTrue(_session.IsDirty);

            _session.SetIdleBarLocation(IdleBarLocation.TopRight);

            Assert.IsFalse(_session.IsDirty);
        }

        [Test]
        public void GameLaunchSpeed_ReturnedToSnapshot_ClearsDirtyState()
        {
            _session.SetGameLaunchSpeed(GameLaunchSpeed.Medium);
            Assert.IsTrue(_session.IsDirty);

            _session.SetGameLaunchSpeed(GameLaunchSpeed.Unchanged);

            Assert.IsFalse(_session.IsDirty);
        }

        [Test]
        public void AutosaveChanges_ReturnedToSnapshot_ClearDirtyState()
        {
            _session.SetAutosaveInterval(125);
            Assert.IsTrue(_session.IsDirty);
            _session.SetAutosaveInterval(UserGameplaySettings.DefaultAutosaveIntervalTicks);
            Assert.IsFalse(_session.IsDirty);

            _session.SetAutosavesToKeep(6);
            Assert.IsTrue(_session.IsDirty);
            _session.SetAutosavesToKeep(UserGameplaySettings.DefaultAutosavesToKeep);
            Assert.IsFalse(_session.IsDirty);
        }

        [Test]
        public void BindingOverride_ReturnedToSnapshot_ClearsDirtyState()
        {
            InputAction action = _inputManager.Asset.FindAction("Strategy/ShowTroopers", true);
            int bindingIndex = FindBinding(action, "Primary");
            action.ApplyBindingOverride(bindingIndex, "<Keyboard>/n");
            _session.MarkInputChanged();
            Assert.IsTrue(_session.IsDirty);

            action.RemoveBindingOverride(bindingIndex);
            _session.MarkInputChanged();

            Assert.IsFalse(_session.IsDirty);
        }

        /// <summary>
        /// Finds one authored top-level binding by name.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="name">The name.</param>
        /// <returns>The matching binding.</returns>
        private static int FindBinding(InputAction action, string name)
        {
            for (int index = 0; index < action.bindings.Count; index++)
            {
                if (
                    !action.bindings[index].isPartOfComposite
                    && action.bindings[index].name == name
                )
                    return index;
            }

            Assert.Fail($"Binding '{name}' was not found on {action}.");
            return -1;
        }

        /// <summary>
        /// Removes all AudioManager instances so singleton state cannot leak between tests.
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
        /// Deletes a test file when it exists.
        /// </summary>
        /// <param name="path">The path.</param>
        private static void DeleteIfPresent(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                File.Delete(path);
        }
    }
}
