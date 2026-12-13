using Rebellion.Util.Serialization;
using UnityEngine;

/// <summary>
/// Defines source-resolution placements for strategy windows.
/// </summary>
[PersistableObject]
public class StrategyWindowPlacements
{
    public SourceRectLayout WindowBounds { get; set; }

    public SourcePointLayout SectorLeftPosition { get; set; }

    public SourcePointLayout SectorMiddlePosition { get; set; }

    public SourcePointLayout SectorRightPosition { get; set; }

    public SourcePointLayout UtilityWindowPosition { get; set; }

    public SourcePointLayout MissionCreateOffset { get; set; }
}

/// <summary>
/// Defines strategy window lifecycle sound paths.
/// </summary>
[PersistableObject]
public class StrategyWindowSoundTheme
{
    public string PlanetWindowOpenSoundPath { get; set; }

    public string PlanetWindowExpandSoundPath { get; set; }

    public string PlanetWindowCollapseSoundPath { get; set; }

    public string PlanetWindowMinimizeSoundPath { get; set; }
}

/// <summary>
/// Defines the bookmark-list source layout.
/// </summary>
[PersistableObject]
public class StrategyBookmarkLayout
{
    public int StartX { get; set; }

    public float StartY { get; set; }

    public int Width { get; set; }

    public int ListHeight { get; set; }

    public float ItemHeight { get; set; }

    /// <summary>
    /// Gets or sets the vertical gap between bookmark rows in source pixels.
    /// </summary>
    public float ItemSpacing { get; set; }

    public int IconOffsetX { get; set; }

    public int IconOffsetY { get; set; }

    public int IconWidth { get; set; }

    public int IconHeight { get; set; }

    public int LabelOffsetX { get; set; }

    public int LabelOffsetY { get; set; }

    public int LabelWidth { get; set; }

    private float ItemPitch => ItemHeight + ItemSpacing;

    /// <summary>
    /// Gets the number of full bookmark rows that fit in the list.
    /// </summary>
    /// <returns>The non-negative number of bookmark slots.</returns>
    public int GetSlotCount()
    {
        if (ItemHeight <= 0f || ItemPitch <= 0f)
            return 0;

        return Mathf.Max(0, Mathf.FloorToInt((ListHeight + ItemSpacing) / ItemPitch));
    }

    /// <summary>
    /// Rounds each edge of a bookmark row to a source pixel.
    /// </summary>
    /// <param name="index">The zero-based bookmark slot index.</param>
    /// <returns>The rectangle used to lay out and activate the bookmark.</returns>
    public RectInt GetSlotBounds(int index)
    {
        float top = StartY + index * ItemPitch;
        int y = Mathf.RoundToInt(top);
        int bottom = Mathf.RoundToInt(top + ItemHeight);
        return new RectInt(StartX, y, Width, bottom - y);
    }
}

/// <summary>
/// Defines bookmark artwork for supported strategy window categories.
/// </summary>
[PersistableObject]
public class StrategyBookmarkIcons
{
    public string FacilityImagePath { get; set; }

    public string DefenseImagePath { get; set; }

    public string FleetImagePath { get; set; }

    public string MissionImagePath { get; set; }
}

/// <summary>
/// Defines confirmation-dialog artwork and audio.
/// </summary>
[PersistableObject]
public class ConfirmDialogTheme
{
    public string BackgroundImagePath { get; set; }

    public string MoveTitleImagePath { get; set; }

    public string ScrapTitleImagePath { get; set; }

    public string RetireTitleImagePath { get; set; }

    public string StopConstructionTitleImagePath { get; set; }

    public string MissionAbortTitleImagePath { get; set; }

    public string ScrapRetireSoundPath { get; set; }

    public string StopConstructionSoundPath { get; set; }
}

/// <summary>
/// Defines submenu and checked-state artwork for strategy context menus.
/// </summary>
[PersistableObject]
public class StrategyContextMenuTheme
{
    public string ArrowOnImagePath { get; set; }

    public string ArrowOffImagePath { get; set; }

    public string CheckMarkImagePath { get; set; }
}

/// <summary>
/// Defines the shared frame and checked-state artwork for strategy checkboxes.
/// </summary>
[PersistableObject]
public class StrategyCheckboxTheme
{
    public string FrameImagePath { get; set; }

    public string CheckMarkImagePath { get; set; }
}

/// <summary>
/// Groups the presentation themes for all strategy windows.
/// </summary>
[PersistableObject]
public class StrategyWindowsTheme
{
    public FacilityWindowTheme Facility { get; set; }

    public DefenseWindowTheme Defense { get; set; }

    public FleetWindowTheme Fleet { get; set; }

    public MissionsWindowTheme Missions { get; set; }

    public MissionCreateWindowTheme MissionCreate { get; set; }

    public StatusWindowTheme Status { get; set; }

    public AdvisorReportWindowTheme AdvisorReport { get; set; }

    public BattleAlertWindowTheme BattleAlert { get; set; }

    public MessagesWindowTheme Messages { get; set; }

    public FinderWindowTheme Finder { get; set; }

    public EncyclopediaWindowTheme Encyclopedia { get; set; }
}
