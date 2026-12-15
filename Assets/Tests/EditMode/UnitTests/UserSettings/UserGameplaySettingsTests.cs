using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests.UserSettings
{
    [TestFixture]
    public sealed class UserGameplaySettingsTests
    {
        [Test]
        public void JsonUtility_GameplayOptions_RoundTripState()
        {
            global::UserSettings settings = new global::UserSettings();
            settings.Gameplay.PauseAfterEnemyBombardment = true;
            settings.Gameplay.DisableBriefings = true;
            settings.Gameplay.PauseWhenSpaceBattleBegins = true;
            settings.Gameplay.EnableTacticalCombat = true;
            settings.UserInterface.ShowIdleBar = true;
            settings.UserInterface.KeepIdleBarOpen = true;
            settings.UserInterface.ShowUnitCardStats = true;
            settings.UserInterface.ShowFrameRate = true;
            settings.UserInterface.KeepIdleBarAboveWindows = true;
            settings.UserInterface.QuickOpenMapItems = true;
            settings.Gameplay.GameLaunchSpeed = GameLaunchSpeed.Fast;
            settings.Gameplay.ShowMissionOdds = false;
            settings.Gameplay.FiniteStarfighterTorpedoes = true;

            string json = JsonUtility.ToJson(settings);
            global::UserSettings restored = JsonUtility.FromJson<global::UserSettings>(json);
            restored.Normalize();

            Assert.IsTrue(restored.Gameplay.PauseAfterEnemyBombardment);
            Assert.IsTrue(restored.Gameplay.DisableBriefings);
            Assert.IsTrue(restored.Gameplay.PauseWhenSpaceBattleBegins);
            Assert.IsTrue(restored.Gameplay.EnableTacticalCombat);
            Assert.IsTrue(restored.UserInterface.ShowIdleBar);
            Assert.IsTrue(restored.UserInterface.KeepIdleBarOpen);
            Assert.IsTrue(restored.UserInterface.ShowUnitCardStats);
            Assert.IsTrue(restored.UserInterface.ShowFrameRate);
            Assert.IsTrue(restored.UserInterface.KeepIdleBarAboveWindows);
            Assert.IsTrue(restored.UserInterface.QuickOpenMapItems);
            Assert.AreEqual(GameLaunchSpeed.Fast, restored.Gameplay.GameLaunchSpeed);
            Assert.IsFalse(restored.Gameplay.ShowMissionOdds);
            Assert.IsTrue(restored.Gameplay.FiniteStarfighterTorpedoes);
        }

        [Test]
        public void DisableBriefings_DefaultAndRestore_RemainsDisabledOnlyWhenSelected()
        {
            UserGameplaySettings settings = new UserGameplaySettings();

            Assert.IsFalse(settings.DisableBriefings);

            settings.SetEnabled(UserGameplayOption.DisableBriefings, true);
            Assert.IsTrue(settings.IsEnabled(UserGameplayOption.DisableBriefings));

            settings.RestoreDefaults();
            Assert.IsFalse(settings.DisableBriefings);
        }

        [Test]
        public void FiniteTorpedoes_DefaultAndRestore_DisablesTheOption()
        {
            UserGameplaySettings settings = JsonUtility.FromJson<UserGameplaySettings>("{}");
            Assert.IsFalse(settings.IsEnabled(UserGameplayOption.FiniteStarfighterTorpedoes));
            settings.SetEnabled(UserGameplayOption.FiniteStarfighterTorpedoes, true);
            Assert.IsTrue(settings.IsEnabled(UserGameplayOption.FiniteStarfighterTorpedoes));
            settings.RestoreDefaults();
            Assert.IsFalse(settings.FiniteStarfighterTorpedoes);
        }

        [Test]
        public void GameplayPauseOptions_Defaults_AreEnabled()
        {
            UserGameplaySettings settings = new UserGameplaySettings();

            Assert.IsTrue(settings.PauseAfterEnemyBombardment);
            Assert.IsTrue(settings.PauseWhenSpaceBattleBegins);
            Assert.IsTrue(settings.ShowMissionOdds);

            settings.PauseAfterEnemyBombardment = false;
            settings.PauseWhenSpaceBattleBegins = false;
            settings.ShowMissionOdds = false;
            settings.GameLaunchSpeed = GameLaunchSpeed.Fast;
            settings.RestoreDefaults();

            Assert.IsTrue(settings.PauseAfterEnemyBombardment);
            Assert.IsTrue(settings.PauseWhenSpaceBattleBegins);
            Assert.IsTrue(settings.ShowMissionOdds);
            Assert.AreEqual(GameLaunchSpeed.Unchanged, settings.GameLaunchSpeed);
        }

        [Test]
        public void JsonUtility_OmittedGameplayPreferences_UseDefaults()
        {
            UserGameplaySettings settings = JsonUtility.FromJson<UserGameplaySettings>("{}");

            Assert.IsTrue(settings.ShowMissionOdds);
            Assert.IsFalse(settings.IsEnabled(UserGameplayOption.EnableTacticalCombat));
        }

        [Test]
        public void UserInterfaceOptions_DefaultsAndRestore_AreApplied()
        {
            UserInterfaceSettings settings = new UserInterfaceSettings
            {
                ShowIdleBar = false,
                KeepIdleBarOpen = true,
                ShowUnitCardStats = true,
                ShowFrameRate = true,
                KeepIdleBarAboveWindows = true,
                QuickOpenMapItems = true,
                IdleBarLocation = IdleBarLocation.BottomLeft,
            };

            settings.RestoreDefaults();

            Assert.IsTrue(settings.ShowIdleBar);
            Assert.IsFalse(settings.KeepIdleBarOpen);
            Assert.IsFalse(settings.ShowUnitCardStats);
            Assert.IsFalse(settings.ShowFrameRate);
            Assert.IsFalse(settings.KeepIdleBarAboveWindows);
            Assert.IsFalse(settings.QuickOpenMapItems);
            Assert.AreEqual(IdleBarLocation.TopRight, settings.IdleBarLocation);
        }

        [Test]
        public void UserInterfaceOptions_InvalidIdleBarLocation_NormalizesToTopRight()
        {
            UserInterfaceSettings settings = new UserInterfaceSettings
            {
                IdleBarLocation = (IdleBarLocation)int.MaxValue,
            };

            settings.Normalize();

            Assert.AreEqual(IdleBarLocation.TopRight, settings.IdleBarLocation);
        }

        [Test]
        public void GameplayOptions_InvalidGameLaunchSpeed_NormalizesToUnchanged()
        {
            UserGameplaySettings settings = new UserGameplaySettings
            {
                GameLaunchSpeed = (GameLaunchSpeed)int.MaxValue,
            };

            settings.Normalize();

            Assert.AreEqual(GameLaunchSpeed.Unchanged, settings.GameLaunchSpeed);
        }

        [Test]
        public void GameplayAutosaveOptions_DefaultsAndNormalization_AreApplied()
        {
            UserGameplaySettings settings = new UserGameplaySettings();

            Assert.IsTrue(settings.AutosaveEnabled);
            Assert.AreEqual(100, settings.AutosaveIntervalTicks);
            Assert.AreEqual(5, settings.AutosavesToKeep);

            settings.SetAutosaveIntervalTicks(5);
            settings.SetAutosavesToKeep(int.MinValue);

            Assert.AreEqual(5, settings.AutosaveIntervalTicks);
            Assert.AreEqual(UserGameplaySettings.MinimumAutosavesToKeep, settings.AutosavesToKeep);
        }
    }
}
