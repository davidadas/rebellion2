using System;

/// <summary>
/// Identifies a persisted gameplay option.
/// </summary>
public enum UserGameplayOption
{
    DisableBriefings,
    PauseAfterEnemyBombardment,
    PauseWhenSpaceBattleBegins,
    AutosaveEnabled,
    EnableTacticalCombat,
    FiniteStarfighterTorpedoes,
}

/// <summary>
/// Identifies the game speed applied when entering the galaxy view.
/// </summary>
public enum GameLaunchSpeed
{
    Unchanged,
    Paused,
    VerySlow,
    Slow,
    Medium,
    Fast,
}

/// <summary>
/// Stores user-configurable gameplay behavior.
/// </summary>
[Serializable]
public sealed class UserGameplaySettings
{
    public const int DefaultAutosaveIntervalTicks = 100;
    public const int DefaultAutosavesToKeep = 5;
    public const int MinimumAutosaveIntervalTicks = 1;
    public const int MinimumAutosavesToKeep = 1;
    public const int MaximumAutosavesToKeep = 10;

    public bool AutosaveEnabled = true;
    public bool DisableBriefings;
    public int AutosaveIntervalTicks = DefaultAutosaveIntervalTicks;
    public int AutosavesToKeep = DefaultAutosavesToKeep;
    public bool PauseAfterEnemyBombardment = true;
    public bool PauseWhenSpaceBattleBegins = true;
    public bool EnableTacticalCombat;
    public bool ShowMissionOdds = true;
    public bool FiniteStarfighterTorpedoes;
    public GameLaunchSpeed GameLaunchSpeed = GameLaunchSpeed.Unchanged;

    /// <summary>
    /// Gets whether a gameplay option is enabled.
    /// </summary>
    /// <param name="option">The gameplay option.</param>
    /// <returns>True when the option is enabled.</returns>
    public bool IsEnabled(UserGameplayOption option)
    {
        return option switch
        {
            UserGameplayOption.DisableBriefings => DisableBriefings,
            UserGameplayOption.PauseAfterEnemyBombardment => PauseAfterEnemyBombardment,
            UserGameplayOption.PauseWhenSpaceBattleBegins => PauseWhenSpaceBattleBegins,
            UserGameplayOption.AutosaveEnabled => AutosaveEnabled,
            UserGameplayOption.EnableTacticalCombat => EnableTacticalCombat,
            UserGameplayOption.FiniteStarfighterTorpedoes => FiniteStarfighterTorpedoes,
            _ => throw new ArgumentOutOfRangeException(nameof(option), option, null),
        };
    }

    /// <summary>
    /// Sets whether a gameplay option is enabled.
    /// </summary>
    /// <param name="option">The gameplay option.</param>
    /// <param name="enabled">Whether the option is enabled.</param>
    public void SetEnabled(UserGameplayOption option, bool enabled)
    {
        switch (option)
        {
            case UserGameplayOption.DisableBriefings:
                DisableBriefings = enabled;
                break;
            case UserGameplayOption.PauseAfterEnemyBombardment:
                PauseAfterEnemyBombardment = enabled;
                break;
            case UserGameplayOption.PauseWhenSpaceBattleBegins:
                PauseWhenSpaceBattleBegins = enabled;
                break;
            case UserGameplayOption.AutosaveEnabled:
                AutosaveEnabled = enabled;
                break;
            case UserGameplayOption.EnableTacticalCombat:
                EnableTacticalCombat = enabled;
                break;
            case UserGameplayOption.FiniteStarfighterTorpedoes:
                FiniteStarfighterTorpedoes = enabled;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(option), option, null);
        }
    }

    /// <summary>
    /// Constrains persisted autosave values to valid runtime ranges.
    /// </summary>
    public void Normalize()
    {
        AutosaveIntervalTicks = Math.Max(MinimumAutosaveIntervalTicks, AutosaveIntervalTicks);
        AutosavesToKeep = Math.Max(
            MinimumAutosavesToKeep,
            Math.Min(MaximumAutosavesToKeep, AutosavesToKeep)
        );
        if (!Enum.IsDefined(typeof(GameLaunchSpeed), GameLaunchSpeed))
            GameLaunchSpeed = GameLaunchSpeed.Unchanged;
    }

    /// <summary>
    /// Sets the autosave interval after constraining it to the supported range.
    /// </summary>
    /// <param name="ticks">The requested number of ticks between autosaves.</param>
    public void SetAutosaveIntervalTicks(int ticks)
    {
        AutosaveIntervalTicks = ticks;
        Normalize();
    }

    /// <summary>
    /// Sets the retained autosave count after constraining it to the supported range.
    /// </summary>
    /// <param name="count">The requested number of autosaves to retain.</param>
    public void SetAutosavesToKeep(int count)
    {
        AutosavesToKeep = count;
        Normalize();
    }

    /// <summary>
    /// Restores gameplay options to their defaults.
    /// </summary>
    public void RestoreDefaults()
    {
        AutosaveEnabled = true;
        DisableBriefings = false;
        AutosaveIntervalTicks = DefaultAutosaveIntervalTicks;
        AutosavesToKeep = DefaultAutosavesToKeep;
        PauseAfterEnemyBombardment = true;
        PauseWhenSpaceBattleBegins = true;
        EnableTacticalCombat = false;
        ShowMissionOdds = true;
        FiniteStarfighterTorpedoes = false;
        GameLaunchSpeed = GameLaunchSpeed.Unchanged;
    }
}
