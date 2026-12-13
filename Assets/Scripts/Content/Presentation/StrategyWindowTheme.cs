using System;
using System.Collections.Generic;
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

    public int StartY { get; set; }

    public int Width { get; set; }

    public int ListHeight { get; set; }

    public int ItemHeight { get; set; }

    public int IconOffsetX { get; set; }

    public int IconOffsetY { get; set; }

    public int IconWidth { get; set; }

    public int IconHeight { get; set; }

    public int LabelOffsetX { get; set; }

    public int LabelOffsetY { get; set; }

    public int LabelWidth { get; set; }

    /// <summary>
    /// Gets or sets the optional source rectangles in bookmark slot order.
    /// </summary>
    public List<SourceRectLayout> SlotBounds { get; set; }

    /// <summary>
    /// Gets the number of authored bookmark slots.
    /// </summary>
    /// <returns>The rectangle count or the number of uniform rows that fit in the list.</returns>
    public int GetSlotCount()
    {
        if (SlotBounds is { Count: > 0 } slots)
            return slots.Count;

        return ItemHeight > 0 ? Math.Max(0, ListHeight / ItemHeight) : 0;
    }

    /// <summary>
    /// Resolves a bookmark slot's explicit or uniform source rectangle.
    /// </summary>
    /// <param name="index">The zero-based bookmark slot index.</param>
    /// <returns>The rectangle used to lay out and activate the bookmark.</returns>
    public RectInt GetSlotBounds(int index)
    {
        if (SlotBounds is { Count: > 0 } slots)
        {
            SourceRectLayout bounds = slots[index];
            return new RectInt(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }

        return new RectInt(StartX, StartY + index * ItemHeight, Width, ItemHeight);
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
