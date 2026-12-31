using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Identifies the active Options menu page.
/// </summary>
public enum OptionsMenuTab
{
    Gameplay,
    Graphics,
    UserInterface,
    Audio,
    Controls,
    Mods,
    SaveLoad,
}

/// <summary>
/// Represents one installed mod or installation issue in the Mods menu.
/// </summary>
public sealed class OptionsModRow
{
    public string ID { get; }
    public string Version { get; }
    public string DisplayName { get; }
    public bool Enabled { get; }
    public bool Loaded { get; }
    public string ErrorMessage { get; }
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool CanToggle { get; }
    public int LoadOrder { get; }
    public string Details { get; }

    /// <summary>
    /// Creates a mod row.
    /// </summary>
    /// <param name="id">The stable mod identifier.</param>
    /// <param name="version">The loaded mod version.</param>
    /// <param name="displayName">The player-facing mod name.</param>
    /// <param name="enabled">Whether the player wants the mod enabled after applying.</param>
    /// <param name="loaded">Whether the mod is loaded in the current process.</param>
    /// <param name="errorMessage">The reason the mod could not be loaded, if any.</param>
    /// <param name="loadOrder">The one-based position in the pending priority, or zero for unresolved entries.</param>
    /// <param name="details">Overrides from other enabled mods.</param>
    /// <param name="canToggleWithoutVersion">Whether the row manages an ambiguous installed ID.</param>
    public OptionsModRow(
        string id,
        string version,
        string displayName,
        bool enabled = true,
        bool loaded = true,
        string errorMessage = "",
        int loadOrder = 0,
        string details = "",
        bool canToggleWithoutVersion = false
    )
    {
        ID = id ?? string.Empty;
        Version = version ?? string.Empty;
        CanToggle = canToggleWithoutVersion || Version.Length != 0;
        DisplayName = displayName ?? string.Empty;
        Enabled = enabled;
        Loaded = loaded;
        ErrorMessage = errorMessage ?? string.Empty;
        LoadOrder = loadOrder;
        Details = details ?? string.Empty;
    }
}

/// <summary>
/// Represents one binding row in the Controls menu.
/// </summary>
public sealed class OptionsBindingRow
{
    public string MapName { get; }
    public string Action { get; }
    public string Primary { get; }
    public string Secondary { get; }
    public bool PrimaryEditable { get; }
    internal string Section { get; }
    internal bool Customized { get; }

    /// <summary>
    /// Creates a binding row.
    /// </summary>
    /// <param name="mapName">The authored input action map.</param>
    /// <param name="action">The human-readable action name.</param>
    /// <param name="primary">The primary bound keys.</param>
    /// <param name="secondary">The secondary bound keys, if any.</param>
    /// <param name="primaryEditable">Whether the primary binding can be changed.</param>
    /// <param name="section">The heading for related commands.</param>
    /// <param name="customized">Whether resetting would change either key.</param>
    public OptionsBindingRow(
        string mapName,
        string action,
        string primary,
        string secondary = "",
        bool primaryEditable = true,
        string section = "",
        bool customized = false
    )
    {
        MapName = mapName;
        Action = action ?? string.Empty;
        Primary = primary ?? string.Empty;
        Secondary = secondary ?? string.Empty;
        PrimaryEditable = primaryEditable;
        Section = section ?? string.Empty;
        Customized = customized;
    }
}

/// <summary>
/// Represents the displayed value and runtime availability of one graphics setting.
/// </summary>
public readonly struct OptionsGraphicsValue
{
    public string Label { get; }
    public bool Available { get; }

    /// <summary>
    /// Creates one graphics-setting presentation value.
    /// </summary>
    /// <param name="label">The player-facing setting value.</param>
    /// <param name="available">Whether the active hardware can change the setting.</param>
    public OptionsGraphicsValue(string label, bool available)
    {
        Label = label ?? string.Empty;
        Available = available;
    }
}

/// <summary>
/// Represents one row in the Save/Load menu.
/// </summary>
public sealed class OptionsSaveSlot
{
    public string Name { get; }
    public string Date { get; }
    public string Difficulty { get; }
    public int? Turn { get; }
    public Texture2D FactionIcon { get; }
    public bool IsCreateNew { get; }
    public string FileName { get; }

    /// <summary>
    /// Creates a save row.
    /// </summary>
    /// <param name="name">The row display name.</param>
    /// <param name="date">The save date line (empty for the create-new row).</param>
    /// <param name="factionIcon">The saved faction's icon, or null.</param>
    /// <param name="isCreateNew">Whether this row creates a new save.</param>
    /// <param name="fileName">The save file name, or null for the create-new row.</param>
    /// <param name="difficulty">The saved game difficulty, or an empty string.</param>
    /// <param name="turn">The saved turn number, or null.</param>
    public OptionsSaveSlot(
        string name,
        string date,
        Texture2D factionIcon,
        bool isCreateNew,
        string fileName,
        string difficulty = "",
        int? turn = null
    )
    {
        Name = name ?? string.Empty;
        Date = date ?? string.Empty;
        Difficulty = difficulty ?? string.Empty;
        Turn = turn;
        FactionIcon = factionIcon;
        IsCreateNew = isCreateNew;
        FileName = fileName ?? string.Empty;
    }

    /// <summary>
    /// Formats saved-game metadata consistently for every host of the shared save list.
    /// </summary>
    /// <param name="entry">The persistence service's save entry.</param>
    /// <param name="factionIcon">The active theme's saved-faction icon.</param>
    /// <returns>The canonical saved-game row.</returns>
    public static OptionsSaveSlot FromSave(SaveGameEntry entry, Texture2D factionIcon)
    {
        if (entry == null)
            throw new ArgumentNullException(nameof(entry));
        return new OptionsSaveSlot(
            string.IsNullOrEmpty(entry.Metadata?.SaveDisplayName)
                ? entry.FileName
                : entry.Metadata.SaveDisplayName,
            entry.Metadata != null
                ? entry.Metadata.LastSavedUtc.ToLocalTime().ToString("g")
                : string.Empty,
            factionIcon,
            false,
            entry.FileName,
            entry.Metadata?.IsCustomGame == true
                ? "Custom"
                : entry.Metadata?.Difficulty?.ToString(),
            entry.Metadata?.CurrentTick
        );
    }
}

/// <summary>
/// Contains the data displayed by the Options menu.
/// </summary>
public sealed class OptionsMenuRenderData
{
    public int X { get; }
    public int Y { get; }

    public OptionsMenuTab ActiveTab { get; }
    public int SelectedSlot { get; }
    public int ListeningRow { get; }
    public bool ListeningSecondary { get; }

    public string ResolutionLabel { get; }
    public string FullScreenLabel { get; }
    public IReadOnlyDictionary<UserGraphicsSetting, OptionsGraphicsValue> GraphicsValues { get; }
    public IReadOnlyDictionary<UserTacticalOption, bool> TacticalStates { get; }
    public IReadOnlyDictionary<UserGameplayOption, bool> GameplayStates { get; }
    public IReadOnlyDictionary<UserInterfaceOption, bool> UserInterfaceStates { get; }
    public IdleBarLocation IdleBarLocation { get; }
    public GameLaunchSpeed GameLaunchSpeed { get; }
    public int AutosaveIntervalTicks { get; }
    public int AutosavesToKeep { get; }
    public bool AnalyticsEnabled { get; }

    public bool ChatSoundsEnabled { get; }

    public IReadOnlyList<float> Volumes { get; }
    public UserInputSettings InputSettings { get; }
    public bool InTacticalCombat { get; }

    public IReadOnlyList<OptionsBindingRow> Bindings { get; }
    public IReadOnlyList<OptionsSaveSlot> SaveSlots { get; }
    public IReadOnlyList<OptionsModRow> Mods { get; }
    public string ContentPackLabel { get; }
    public bool ShowModsTab { get; }
    public bool HasCodeApprovals { get; }
    public string StatusMessage { get; }
    public bool StatusIsError { get; }

    public bool HasActiveGame { get; }
    public bool CanSave { get; }
    public bool CanLoad { get; }

    /// <summary>
    /// Creates the Options menu data.
    /// </summary>
    /// <param name="x">The source-space horizontal window position.</param>
    /// <param name="y">The source-space vertical window position.</param>
    /// <param name="activeTab">The currently visible page.</param>
    /// <param name="resolutionLabel">The current resolution value text.</param>
    /// <param name="fullScreenLabel">The current display-mode value text.</param>
    /// <param name="tacticalStates">The current detail-toggle states keyed by option.</param>
    /// <param name="volumes">The five normalized volume values in channel order.</param>
    /// <param name="bindings">The read-only key-binding rows.</param>
    /// <param name="saveSlots">The save-slot rows.</param>
    /// <param name="selectedSlot">The selected save-slot index, or -1.</param>
    /// <param name="hasActiveGame">Whether a game is currently active.</param>
    /// <param name="canSave">Whether the active game is at a stable save boundary.</param>
    /// <param name="listeningRow">The binding row awaiting a key press, or -1.</param>
    /// <param name="listeningSecondary">Whether the secondary column is awaiting a key press.</param>
    /// <param name="gameplayStates">The current gameplay-toggle states keyed by option.</param>
    /// <param name="autosaveIntervalTicks">The number of ticks between autosaves.</param>
    /// <param name="autosavesToKeep">The maximum number of autosaves to retain.</param>
    /// <param name="userInterfaceStates">The current user-interface toggle states.</param>
    /// <param name="idleBarLocation">The selected idle-bar corner.</param>
    /// <param name="gameLaunchSpeed">The speed applied when entering the galaxy view.</param>
    /// <param name="mods">The loaded mods in load order.</param>
    /// <param name="contentPackLabel">The selected content pack's display name.</param>
    /// <param name="showModsTab">Whether the host exposes content management.</param>
    /// <param name="graphicsValues">The current graphics values keyed by setting.</param>
    /// <param name="analyticsEnabled">Whether analytics collection is enabled.</param>
    /// <param name="statusMessage">The result of the most recent settings action.</param>
    /// <param name="statusIsError">Whether the settings status represents an error.</param>
    /// <param name="canLoad">Whether the owning interaction permits saved-game loading.</param>
    /// <param name="inputSettings">The current user input settings.</param>
    /// <param name="inTacticalCombat">Whether this menu belongs to a space battle.</param>
    /// <param name="chatSoundsEnabled">Whether incoming chat messages play a sound.</param>
    /// <param name="hasCodeApprovals">Whether the player has remembered executable choices.</param>
    public OptionsMenuRenderData(
        int x,
        int y,
        OptionsMenuTab activeTab,
        string resolutionLabel,
        string fullScreenLabel,
        IReadOnlyDictionary<UserTacticalOption, bool> tacticalStates,
        IReadOnlyList<float> volumes,
        IReadOnlyList<OptionsBindingRow> bindings,
        IReadOnlyList<OptionsSaveSlot> saveSlots,
        int selectedSlot,
        bool hasActiveGame,
        bool canSave,
        int listeningRow,
        bool listeningSecondary,
        IReadOnlyDictionary<UserGameplayOption, bool> gameplayStates = null,
        int autosaveIntervalTicks = UserGameplaySettings.DefaultAutosaveIntervalTicks,
        int autosavesToKeep = UserGameplaySettings.DefaultAutosavesToKeep,
        IReadOnlyDictionary<UserInterfaceOption, bool> userInterfaceStates = null,
        IdleBarLocation idleBarLocation = IdleBarLocation.TopRight,
        GameLaunchSpeed gameLaunchSpeed = GameLaunchSpeed.Unchanged,
        IReadOnlyList<OptionsModRow> mods = null,
        string contentPackLabel = "",
        bool showModsTab = true,
        IReadOnlyDictionary<UserGraphicsSetting, OptionsGraphicsValue> graphicsValues = null,
        bool analyticsEnabled = false,
        string statusMessage = "",
        bool statusIsError = false,
        bool canLoad = true,
        UserInputSettings inputSettings = null,
        bool inTacticalCombat = false,
        bool chatSoundsEnabled = true,
        bool hasCodeApprovals = false
    )
    {
        X = x;
        Y = y;
        InputSettings = inputSettings ?? new UserInputSettings();
        InTacticalCombat = inTacticalCombat;
        ActiveTab = activeTab;
        ResolutionLabel = resolutionLabel ?? string.Empty;
        FullScreenLabel = fullScreenLabel ?? string.Empty;
        GraphicsValues =
            graphicsValues ?? new Dictionary<UserGraphicsSetting, OptionsGraphicsValue>();
        TacticalStates = tacticalStates ?? new Dictionary<UserTacticalOption, bool>();
        GameplayStates = gameplayStates ?? new Dictionary<UserGameplayOption, bool>();
        UserInterfaceStates = userInterfaceStates ?? new Dictionary<UserInterfaceOption, bool>();
        IdleBarLocation = idleBarLocation;
        GameLaunchSpeed = gameLaunchSpeed;
        AutosaveIntervalTicks = autosaveIntervalTicks;
        AutosavesToKeep = autosavesToKeep;
        AnalyticsEnabled = analyticsEnabled;
        ChatSoundsEnabled = chatSoundsEnabled;
        Volumes = volumes ?? Array.Empty<float>();
        Bindings = bindings ?? Array.Empty<OptionsBindingRow>();
        SaveSlots = saveSlots ?? Array.Empty<OptionsSaveSlot>();
        Mods = mods ?? Array.Empty<OptionsModRow>();
        ContentPackLabel = contentPackLabel ?? string.Empty;
        ShowModsTab = showModsTab;
        HasCodeApprovals = hasCodeApprovals;
        StatusMessage = statusMessage ?? string.Empty;
        StatusIsError = statusIsError;
        SelectedSlot = selectedSlot;
        HasActiveGame = hasActiveGame;
        CanSave = canSave;
        CanLoad = canLoad;
        ListeningRow = listeningRow;
        ListeningSecondary = listeningSecondary;
    }
}
