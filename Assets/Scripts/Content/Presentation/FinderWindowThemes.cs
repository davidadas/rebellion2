using System.Collections.Generic;
using Rebellion.Util.Serialization;

/// <summary>
/// Defines Finder controls, result backgrounds, labels, and overlays.
/// </summary>
[PersistableObject]
public class FinderWindowTheme
{
    public FinderWindowLayout Layout { get; set; }

    public WindowButtonImageTheme AllSystemsButton { get; set; }

    public WindowButtonImageTheme SystemsButton { get; set; }

    public WindowButtonImageTheme NeutralSystemsButton { get; set; }

    public WindowButtonImageTheme UnexploredSystemsButton { get; set; }

    public WindowButtonImageTheme FleetButton { get; set; }

    public WindowButtonImageTheme ShipButton { get; set; }

    public WindowButtonImageTheme PersonnelButton { get; set; }

    public WindowButtonImageTheme SpecialForcesButton { get; set; }

    public WindowButtonImageTheme CloseButton { get; set; }

    public WindowButtonImageTheme TargetButton { get; set; }

    public string SystemFinderBackgroundImagePath { get; set; }

    public string ShipFinderBackgroundImagePath { get; set; }

    public string FleetFinderBackgroundImagePath { get; set; }

    public string PersonnelFinderBackgroundImagePath { get; set; }

    public string SpecialForcesFinderBackgroundImagePath { get; set; }

    public string TroopFinderBackgroundImagePath { get; set; }

    /// <summary>
    /// Gets or sets regiment type identifiers in the order of the Troop Finder columns.
    /// </summary>
    public List<string> TroopColumnTypeIDs { get; set; } = new List<string>();

    /// <summary>
    /// Gets or sets unit type identifiers in the order of the Special Forces Finder columns.
    /// </summary>
    public List<string> SpecialForcesColumnTypeIDs { get; set; } = new List<string>();

    public string SystemsText { get; set; }

    public string FleetsText { get; set; }

    public string ShipsText { get; set; }

    public string TroopsText { get; set; }

    public string PersonnelText { get; set; }

    public string OverlayFrameImagePath { get; set; }

    public string TwoButtonStripImagePath { get; set; }

    public string FourButtonStripImagePath { get; set; }
}

/// <summary>
/// Defines the Finder title, search controls, and results layout.
/// </summary>
[PersistableObject]
public class FinderWindowLayout
{
    public SourceRectLayout TitleArea { get; set; }
    public SourceRectLayout SearchLabelArea { get; set; }
    public SourceRectLayout SearchArea { get; set; }
    public SourceRectLayout TabTitleArea { get; set; }
    public SourceRectLayout ResultsArea { get; set; }
}

/// <summary>
/// Defines Encyclopedia controls and frame artwork.
/// </summary>
[PersistableObject]
public class EncyclopediaWindowTheme
{
    public EncyclopediaContentLayout Layout { get; set; }

    public WindowButtonImageTheme AllDatabasesButton { get; set; }

    public WindowButtonImageTheme SystemsButton { get; set; }

    public WindowButtonImageTheme FacilityButton { get; set; }

    public WindowButtonImageTheme PersonnelButton { get; set; }

    public WindowButtonImageTheme ShipButton { get; set; }

    public WindowButtonImageTheme TroopButton { get; set; }

    public WindowButtonImageTheme MissionsButton { get; set; }

    public WindowButtonImageTheme CloseButton { get; set; }

    public WindowButtonImageTheme TopicButton { get; set; }

    public WindowButtonImageTheme IndexButton { get; set; }

    public string OverlayFrameImagePath { get; set; }

    public string ButtonStripImagePath { get; set; }
}

/// <summary>
/// Defines editable index and article regions of the Encyclopedia window.
/// </summary>
[PersistableObject]
public class EncyclopediaContentLayout
{
    public SourceRectLayout SearchArea { get; set; }
    public SourceRectLayout IndexTitleArea { get; set; }
    public SourceRectLayout IndexListArea { get; set; }
    public SourceRectLayout ArticleTitleArea { get; set; }
    public SourceRectLayout ArticleTextArea { get; set; }
    public SourceRectLayout ArticleImageArea { get; set; }
}
