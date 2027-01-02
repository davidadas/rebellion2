using System;

/// <summary>
/// Identifies a persisted user-interface presentation option.
/// </summary>
public enum UserInterfaceOption
{
    ShowIdleBar,
    KeepIdleBarOpen,
    ShowUnitCardStats,
    ShowFrameRate,
    KeepIdleBarAboveWindows,
    QuickOpenMapItems,
}

/// <summary>
/// Identifies the strategy-desktop corner occupied by the idle bar.
/// </summary>
public enum IdleBarLocation
{
    TopRight,
    TopLeft,
    BottomRight,
    BottomLeft,
}

/// <summary>
/// Stores user-configurable interface presentation settings.
/// </summary>
[Serializable]
public sealed class UserInterfaceSettings
{
    public string Language = "en";
    public bool QuickOpenMapItems;
    public bool ShowIdleBar = true;
    public bool KeepIdleBarOpen;
    public bool ShowUnitCardStats;
    public bool ShowFrameRate;
    public bool KeepIdleBarAboveWindows;
    public IdleBarLocation IdleBarLocation = IdleBarLocation.TopRight;

    /// <summary>
    /// Replaces unsupported persisted values with interface defaults.
    /// </summary>
    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Language))
            Language = "en";
        if (!Enum.IsDefined(typeof(IdleBarLocation), IdleBarLocation))
            IdleBarLocation = IdleBarLocation.TopRight;
    }

    /// <summary>
    /// Gets whether a user-interface presentation option is enabled.
    /// </summary>
    /// <param name="option">The user-interface option.</param>
    /// <returns>True when the option is enabled.</returns>
    public bool IsEnabled(UserInterfaceOption option)
    {
        return option switch
        {
            UserInterfaceOption.QuickOpenMapItems => QuickOpenMapItems,
            UserInterfaceOption.ShowIdleBar => ShowIdleBar,
            UserInterfaceOption.KeepIdleBarOpen => KeepIdleBarOpen,
            UserInterfaceOption.ShowUnitCardStats => ShowUnitCardStats,
            UserInterfaceOption.ShowFrameRate => ShowFrameRate,
            UserInterfaceOption.KeepIdleBarAboveWindows => KeepIdleBarAboveWindows,
            _ => throw new ArgumentOutOfRangeException(nameof(option), option, null),
        };
    }

    /// <summary>
    /// Sets whether a user-interface presentation option is enabled.
    /// </summary>
    /// <param name="option">The user-interface option.</param>
    /// <param name="enabled">Whether the option is enabled.</param>
    public void SetEnabled(UserInterfaceOption option, bool enabled)
    {
        switch (option)
        {
            case UserInterfaceOption.QuickOpenMapItems:
                QuickOpenMapItems = enabled;
                break;
            case UserInterfaceOption.ShowIdleBar:
                ShowIdleBar = enabled;
                break;
            case UserInterfaceOption.KeepIdleBarOpen:
                KeepIdleBarOpen = enabled;
                break;
            case UserInterfaceOption.ShowUnitCardStats:
                ShowUnitCardStats = enabled;
                break;
            case UserInterfaceOption.ShowFrameRate:
                ShowFrameRate = enabled;
                break;
            case UserInterfaceOption.KeepIdleBarAboveWindows:
                KeepIdleBarAboveWindows = enabled;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(option), option, null);
        }
    }

    /// <summary>
    /// Restores interface options to their defaults.
    /// </summary>
    public void RestoreDefaults()
    {
        Language = "en";
        QuickOpenMapItems = false;
        ShowIdleBar = true;
        KeepIdleBarOpen = false;
        ShowUnitCardStats = false;
        ShowFrameRate = false;
        KeepIdleBarAboveWindows = false;
        IdleBarLocation = IdleBarLocation.TopRight;
    }
}
