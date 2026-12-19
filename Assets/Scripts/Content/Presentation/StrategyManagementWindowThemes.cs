using System.Collections.Generic;
using Rebellion.Util.Serialization;

/// <summary>
/// Defines facility-window tabs, selection artwork, and construction artwork.
/// </summary>
[PersistableObject]
public class FacilityWindowTheme
{
    public ConstructionWindowLayout ConstructionLayout { get; set; }

    public FacilityWindowLayout Layout { get; set; }

    public WindowTabImageTheme ControlTab { get; set; }

    public string SelectionImagePath { get; set; }

    public string RawResourceNodeImagePath { get; set; }

    public List<FacilityConstructionImageTheme> ConstructionImages { get; set; } =
        new List<FacilityConstructionImageTheme>();

    /// <summary>
    /// Gets the construction image path for a facility type.
    /// </summary>
    /// <param name="typeId">The facility type identifier.</param>
    /// <returns>The configured image path, or <see langword="null"/>.</returns>
    public string GetConstructionImagePath(string typeId)
    {
        if (string.IsNullOrEmpty(typeId))
            return null;

        foreach (FacilityConstructionImageTheme image in ConstructionImages)
        {
            if (image?.TypeID == typeId)
                return image.ImagePath;
        }

        return null;
    }
}

/// <summary>
/// Maps a facility type to its construction image.
/// </summary>
[PersistableObject]
public class FacilityConstructionImageTheme
{
    public string TypeID { get; set; }

    public string ImagePath { get; set; }
}

/// <summary>
/// Defines defense-window tabs, card backgrounds, and selection artwork.
/// </summary>
[PersistableObject]
public class DefenseWindowTheme
{
    public DefenseWindowLayout Layout { get; set; }

    public WindowTabImageTheme PersonnelTab { get; set; }

    public WindowTabImageTheme TroopTab { get; set; }

    public WindowTabImageTheme FighterTab { get; set; }

    public WindowTabImageTheme ShieldTab { get; set; }

    public WindowTabImageTheme BatteryTab { get; set; }

    public string SelectionImagePath { get; set; }

    public string PersonnelBackgroundImagePath { get; set; }

    public string EnrouteBackgroundImagePath { get; set; }
}

/// <summary>
/// Defines fleet-window backgrounds, banner, and tabs.
/// </summary>
[PersistableObject]
public class FleetWindowTheme
{
    public FleetWindowLayout Layout { get; set; }

    public string DetailBackgroundImagePath { get; set; }

    public string BannerImagePath { get; set; }

    public string PersonnelBackgroundImagePath { get; set; }

    public string PersonnelEnrouteBackgroundImagePath { get; set; }

    public FleetWindowTabsTheme Tabs { get; set; }
}

/// <summary>
/// Defines artwork for each fleet-window unit tab.
/// </summary>
[PersistableObject]
public class FleetWindowTabsTheme
{
    public WindowTabImageTheme CapitalShips { get; set; }

    public WindowTabImageTheme Starfighters { get; set; }

    public WindowTabImageTheme Regiments { get; set; }

    public WindowTabImageTheme Officers { get; set; }
}

/// <summary>
/// Defines mission-window tabs and selection artwork.
/// </summary>
[PersistableObject]
public class MissionsWindowTheme
{
    public MissionsWindowLayout Layout { get; set; }

    public WindowTabImageTheme AgentsTab { get; set; }

    public WindowTabImageTheme DecoysTab { get; set; }

    public string SelectionImagePath { get; set; }
}

/// <summary>
/// Defines mission-creation title, tabs, and participant headers.
/// </summary>
[PersistableObject]
public class MissionCreateWindowTheme
{
    public MissionCreateWindowLayout Layout { get; set; }

    public string TitleImagePath { get; set; }

    public WindowTabImageTheme MissionTab { get; set; }

    public WindowTabImageTheme PersonnelTab { get; set; }

    public string AgentsHeaderImagePath { get; set; }

    public string DecoysHeaderImagePath { get; set; }
}

/// <summary>
/// Defines the positions of the controls used to set up a mission.
/// </summary>
[PersistableObject]
public class MissionCreateWindowLayout
{
    public SourceRectLayout LeftTitleArea { get; set; }
    public SourceRectLayout RightTitleArea { get; set; }
    public SourceRectLayout CaptionArea { get; set; }
    public SourceRectLayout MissionImageArea { get; set; }
    public SourceRectLayout MissionOddsArea { get; set; }
    public SourceRectLayout MissionDropdownArea { get; set; }
    public SourceRectLayout MissionNameArea { get; set; }
    public SourceRectLayout TargetTitleArea { get; set; }
    public SourceRectLayout TargetNameArea { get; set; }
    public SourceRectLayout AgentsHeaderArea { get; set; }
    public SourceRectLayout DecoysHeaderArea { get; set; }
    public SourceRectLayout TargetImageArea { get; set; }
    public SourceRectLayout AgentsListArea { get; set; }
    public SourceRectLayout DecoysListArea { get; set; }
    public SourceRectLayout CloseButtonArea { get; set; }
    public SourceRectLayout MissionTabArea { get; set; }
    public SourceRectLayout PersonnelTabArea { get; set; }
    public SourceRectLayout InfoButtonArea { get; set; }
    public SourceRectLayout ConfirmButtonArea { get; set; }
    public SourceRectLayout CancelButtonArea { get; set; }
    public SourceRectLayout MissionDropdownButtonArea { get; set; }
    public SourceRectLayout MissionOddsCheckboxArea { get; set; }
    public SourceRectLayout MoveToDecoysButtonArea { get; set; }
    public SourceRectLayout MoveToAgentsButtonArea { get; set; }
}

/// <summary>
/// Defines status-window backgrounds and unit-state artwork.
/// </summary>
[PersistableObject]
public class StatusWindowTheme
{
    public StatusWindowLayout Layout { get; set; }

    public WindowButtonImageTheme InfoButton { get; set; }

    public WindowButtonImageTheme CloseButton { get; set; }

    public string BackgroundImagePath { get; set; }

    public string FleetBannerImagePath { get; set; }

    public string FleetBannerEnrouteImagePath { get; set; }

    public string FleetBannerDamagedImagePath { get; set; }

    public string ShipyardImagePath { get; set; }

    public string ConstructionImagePath { get; set; }

    public string TrainingImagePath { get; set; }

    public string EnrouteImagePath { get; set; }
}

/// <summary>
/// Defines the source rectangles of the Status window's content and commands.
/// </summary>
[PersistableObject]
public class StatusWindowLayout
{
    public SourceRectLayout HeaderArea { get; set; }
    public SourceRectLayout NameArea { get; set; }
    public SourceRectLayout ImageArea { get; set; }
    public SourceRectLayout TextArea { get; set; }
    public SourceRectLayout InfoButtonArea { get; set; }
    public SourceRectLayout CloseButtonArea { get; set; }
}

/// <summary>
/// Defines the source rectangles of the Missions window's lists, target, and tabs.
/// </summary>
[PersistableObject]
public class MissionsWindowLayout
{
    public SourceRectLayout TitleArea { get; set; }
    public SourceRectLayout CaptionArea { get; set; }
    public SourceRectLayout MissionListArea { get; set; }
    public SourceRectLayout ParticipantListArea { get; set; }
    public SourceRectLayout TargetImageArea { get; set; }
    public SourceRectLayout TargetNameArea { get; set; }
    public SourceRectLayout TargetTitleArea { get; set; }
    public SourceRectLayout AgentsTabArea { get; set; }
    public SourceRectLayout DecoysTabArea { get; set; }
}

/// <summary>
/// Identifies the condition used to select advisor objective text.
/// </summary>
public enum AdvisorObjectiveCondition
{
    PlanetOwnedByFaction,
    HeadquartersOwnedByFaction,
    OfficerCaptured,
}

/// <summary>
/// Defines one advisor-report objective and its conditional presentation.
/// </summary>
[PersistableObject]
public class AdvisorObjectiveTheme
{
    public AdvisorObjectiveCondition Condition { get; set; }

    public string TargetInstanceID { get; set; }

    public string TargetFactionInstanceID { get; set; }

    public string TrueText { get; set; }

    public string FalseText { get; set; }

    public string ImagePath { get; set; }

    public bool ConquestOnly { get; set; }
}

/// <summary>
/// Defines advisor-report backgrounds and objective presentation.
/// </summary>
[PersistableObject]
public class AdvisorReportWindowTheme
{
    public AdvisorReportWindowLayout Layout { get; set; }

    public string BackgroundImagePath { get; set; }

    public string GalaxyImagePath { get; set; }

    /// <summary>
    /// Gets or sets the objectives.
    /// </summary>
    public List<AdvisorObjectiveTheme> Objectives { get; set; } = new List<AdvisorObjectiveTheme>();
}

/// <summary>
/// Defines editable content regions for the advisorreport window.
/// </summary>
[PersistableObject]
public class AdvisorReportWindowLayout
{
    public SourceRectLayout HeaderArea { get; set; }
    public SourceRectLayout ReportArea { get; set; }
    public SourceRectLayout GalaxyImageArea { get; set; }
    public SourceRectLayout InfoButtonArea { get; set; }
    public SourceRectLayout CloseButtonArea { get; set; }
}

/// <summary>
/// Defines editable content regions for the fleet window.
/// </summary>
[PersistableObject]
public class FleetWindowLayout
{
    public SourceRectLayout FleetListArea { get; set; }
    public SourceRectLayout UnitListArea { get; set; }
    public SourceRectLayout NameArea { get; set; }
    public SourceRectLayout CapacityLeftArea { get; set; }
    public SourceRectLayout CapacityRightArea { get; set; }
    public SourceRectLayout BannerArea { get; set; }
    public SourceRectLayout DetailBackgroundArea { get; set; }
    public SourceRectLayout CapitalShipsTabArea { get; set; }
    public SourceRectLayout StarfightersTabArea { get; set; }
    public SourceRectLayout RegimentsTabArea { get; set; }
    public SourceRectLayout PersonnelTabArea { get; set; }
    public SourcePointLayout ListIconOffset { get; set; }
    public SourcePointLayout ListEnrouteOverlayOffset { get; set; }
    public SourcePointLayout ListDamagedOverlayOffset { get; set; }
    public SourcePointLayout ListSelectionOffset { get; set; }
    public SourcePointLayout ListStarfighterBadgeOffset { get; set; }
    public SourcePointLayout ListTroopBadgeOffset { get; set; }
    public SourcePointLayout ListPersonnelBadgeOffset { get; set; }
    public SourcePointLayout DetailCardSelectionOffset { get; set; }
    public SourcePointLayout DetailCardBackgroundOffset { get; set; }
}

/// <summary>
/// Defines editable content regions for the facility window.
/// </summary>
[PersistableObject]
public class FacilityWindowLayout
{
    public SourceRectLayout InventoryArea { get; set; }
    public SourceRectLayout InventoryTitleArea { get; set; }
    public SourceRectLayout ControlTabArea { get; set; }
    public SourceRectLayout ShipyardTabArea { get; set; }
    public SourceRectLayout TroopTabArea { get; set; }
    public SourceRectLayout ConstructionTabArea { get; set; }
    public SourceRectLayout RefineryTabArea { get; set; }
    public SourceRectLayout MineTabArea { get; set; }
    public SourceRectLayout ShipyardLaneArea { get; set; }
    public SourceRectLayout TrainingLaneArea { get; set; }
    public SourceRectLayout ConstructionLaneArea { get; set; }
}

/// <summary>
/// Defines editable content regions for the construction window.
/// </summary>
[PersistableObject]
public class ConstructionWindowLayout
{
    public SourceRectLayout ItemImageArea { get; set; }
    public SourceRectLayout NameArea { get; set; }
    public SourceRectLayout CountLabelArea { get; set; }
    public SourceRectLayout CountInputArea { get; set; }
    public SourceRectLayout IncrementButtonArea { get; set; }
    public SourceRectLayout DecrementButtonArea { get; set; }
    public SourceRectLayout ConstructionCostArea { get; set; }
    public SourceRectLayout MaintenanceCostArea { get; set; }
    public SourceRectLayout CompletionLabelArea { get; set; }
    public SourceRectLayout CompletionValueArea { get; set; }
    public SourceRectLayout DeploymentLabelArea { get; set; }
    public SourceRectLayout DeploymentValueArea { get; set; }
    public SourceRectLayout DropdownButtonArea { get; set; }
    public SourceRectLayout InfoButtonArea { get; set; }
    public SourceRectLayout OkButtonArea { get; set; }
    public SourceRectLayout CancelButtonArea { get; set; }
}

/// <summary>
/// Defines editable content regions for the battlealert window.
/// </summary>
[PersistableObject]
public class BattleAlertWindowLayout
{
    public SourceRectLayout TitleArea { get; set; }
    public SourceRectLayout HeaderArea { get; set; }
    public SourceRectLayout SummaryArea { get; set; }
    public SourceRectLayout ForcesArea { get; set; }
}

/// <summary>
/// Defines editable content regions of the Defense window.
/// </summary>
[PersistableObject]
public class DefenseWindowLayout
{
    public SourceRectLayout UnitListArea { get; set; }
    public SourceRectLayout TabTitleArea { get; set; }
    public SourceRectLayout GarrisonTextArea { get; set; }
    public SourceRectLayout PersonnelTabArea { get; set; }
    public SourceRectLayout TroopTabArea { get; set; }
    public SourceRectLayout FighterTabArea { get; set; }
    public SourceRectLayout ShieldTabArea { get; set; }
    public SourceRectLayout BatteryTabArea { get; set; }
}
