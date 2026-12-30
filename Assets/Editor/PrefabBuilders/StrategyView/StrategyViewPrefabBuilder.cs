using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rebellion.UI.SceneUI.TacticalCombat;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Authors the generated Strategy View and related window prefabs.
/// </summary>
public static class StrategyViewPrefabBuilder
{
    private const string _fallbackPreviewThemeId = "DEFAULT";
    private const string _prefabPath = "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";
    private const string _galacticInformationDisplayPrefabPath =
        "Assets/Prefabs/UI/StrategyView/GalacticInformationDisplay.prefab";
    private const string _planetSectorWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/PlanetSectorWindow.prefab";
    private const string _planetSectorPlanetPrefabPath =
        "Assets/Prefabs/UI/StrategyView/PlanetSectorPlanet.prefab";
    private const string _confirmDialogWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/ConfirmDialogWindow.prefab";
    private const string _battleAlertWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/BattleAlertWindow.prefab";
    private const string _facilityWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/FacilityWindow.prefab";
    private const string _constructionWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/ConstructionWindow.prefab";
    private const string _defenseWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/DefenseWindow.prefab";
    private const string _fleetWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/FleetWindow.prefab";
    private const string _missionsWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/MissionsWindow.prefab";
    private const string _missionsParticipantRowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/Missions/MissionsParticipantRow.prefab";
    private const string _missionCreateWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/MissionCreateWindow.prefab";
    private const string _missionCreateParticipantRowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/Missions/MissionCreateParticipantRow.prefab";
    private const string _statusWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/StatusWindow.prefab";
    private const string _advisorReportWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/AdvisorReportWindow.prefab";
    private const string _finderWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/FinderWindow.prefab";
    private const string _messagesWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/MessagesWindow.prefab";
    private const string _encyclopediaWindowPrefabPath =
        "Assets/Prefabs/UI/StrategyView/EncyclopediaWindow.prefab";
    private const string _optionsMenuWindowPrefabPath =
        "Assets/Prefabs/UI/OptionsMenu/OptionsMenu.prefab";
    private const string _planetSectorClusterPrefabPath =
        "Assets/Prefabs/UI/StrategyView/PlanetSectorCluster.prefab";
    private const string _commonScrollAreaPrefabPath = "Assets/Prefabs/UI/Common/ScrollArea.prefab";
    private const string _commonTextInputPrefabPath = "Assets/Prefabs/UI/Common/TextInput.prefab";
    private const string _strategyScenePath = "Assets/Scenes/StrategyView.unity";
    private const string _sceneInstanceName = "StrategyViewRoot";
    private const string _surfaceName = "Viewport";
    private const string _galaxyMapName = "GalaxyMap";
    private const string _hudName = "StrategyHud";
    private const string _hudBackgroundImageName = "BackgroundImage";
    private const string _hudTextFieldsName = "HudTextFields";
    private const string _hudTickTextFieldName = "TickTextField";
    private const string _hudRawMaterialsTextFieldName = "RawMaterialsTextField";
    private const string _hudRefinedMaterialsTextFieldName = "RefinedMaterialsTextField";
    private const string _hudMaintenanceTextFieldName = "MaintenanceTextField";
    private const string _windowLayerName = "Windows";
    private const string _modelessWindowLayerName = "ModelessWindows";
    private const string _hudPopoverLayerName = "HudPopovers";
    private const string _modalWindowLayerName = "ModalWindows";
    private const string _modalInputBlockerName = "ModalInputBlocker";
    private const string _modalBackgroundDimName = "ModalBackgroundDim";
    private const string _overlayLayerName = "Overlay";
    private const string _contextMenuName = "ContextMenu";
    private const string _contextMenuPanelTemplateName = "PanelTemplate";
    private const string _contextMenuCommandTemplateName = "CommandTemplate";
    private const string _galaxyBackgroundImageName = "BackgroundImage";
    private const string _planetSectorClustersName = "PlanetSectorClusters";
    private const string _activeGalacticInformationFilterLabelName =
        "ActiveGalacticInformationFilterLabel";
    private const string _galaxyStarPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_galaxy_star_preview.png";
    private const string _planetPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_planetsector_planet_preview.png";
    private const int _planetWindowWidth = 235;
    private const int _planetWindowHeight = 304;
    private const string _windowOpenSectorPreviewPath =
        "Application/Strategy/UI/Shell/ui_strategyview_window_open_sector_button.png";
    private const string _windowOpenSectorDownPreviewPath =
        "Application/Strategy/UI/Shell/ui_strategyview_window_open_sector_button_pressed.png";
    private const string _windowSwapPreviewPath =
        "Application/Strategy/UI/Shell/ui_strategyview_window_swap_button.png";
    private const string _windowClosePreviewPath =
        "Application/Strategy/UI/Shell/ui_strategyview_window_close_button.png";
    private const string _windowCloseDownPreviewPath =
        "Application/Strategy/UI/Shell/ui_strategyview_window_close_button_pressed.png";
    private const string _windowMinimizePreviewPath =
        "Application/Strategy/UI/Shell/ui_strategyview_window_minimize_button.png";
    private const string _windowMinimizeDownPreviewPath =
        "Application/Strategy/UI/Shell/ui_strategyview_window_minimize_button_pressed.png";
    private const string _confirmButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_confirm_ok_button.png";
    private const string _confirmButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_confirm_ok_button_pressed.png";
    private const string _cancelButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_confirm_cancel_button.png";
    private const string _cancelButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_confirm_cancel_button_pressed.png";
    private const string _facilityWindowBackgroundPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_facility_window_background.png";
    private const string _facilityManufacturingStripPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_facility_manufacturing_strip.png";
    private const string _facilityManufacturingCardPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_facility_manufacturing_lane_card.png";
    private const string _facilityInventoryItemPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_facility_inventory_item.png";
    private const string _constructionWindowBackgroundPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_window_background.png";
    private const string _constructionOpenButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_open_button.png";
    private const string _constructionOpenButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_open_button_pressed.png";
    private const string _constructionInfoButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_info_button.png";
    private const string _constructionInfoButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_info_button_pressed.png";
    private const string _constructionOkButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_ok_button.png";
    private const string _constructionOkButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_ok_button_pressed.png";
    private const string _constructionOkButtonDisabledPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_ok_button_disabled.png";
    private const string _constructionCancelButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_cancel_button.png";
    private const string _constructionCancelButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_cancel_button_pressed.png";
    private const string _constructionIncrementButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_increment_button.png";
    private const string _constructionIncrementButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_increment_button_pressed.png";
    private const string _constructionDecrementButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_decrement_button.png";
    private const string _constructionDecrementButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_decrement_button_pressed.png";
    private const string _constructionDropdownBackgroundPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_construction_dropdown_background.png";
    private const string _contextMenuCheckMarkPreviewPath =
        "Pack/Shared/Strategy/UI/ContextMenus/context-menu-check-mark.png";
    private const string _checkboxFramePreviewPath =
        "Pack/Shared/Strategy/UI/Controls/checkbox-frame.png";
    private const string _defenseWindowBackgroundPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_defense_window_background.png";
    private const string _fleetWindowBackgroundPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_fleet_window_background.png";
    private const string _fleetTabPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_fleet_tab.png";
    private const string _missionsWindowBackgroundPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_missions_window_background.png";
    private const string _missionCreateMissionBackgroundPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_missioncreate_mission_background.png";
    private const string _missionCreatePersonnelBackgroundPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_missioncreate_personnel_background.png";
    private const string _missionCreateMoveRightButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_missioncreate_move_right_button.png";
    private const string _missionCreateMoveRightButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_missioncreate_move_right_button_pressed.png";
    private const string _missionCreateMoveLeftButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_missioncreate_move_left_button.png";
    private const string _missionCreateMoveLeftButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_missioncreate_move_left_button_pressed.png";
    private const string _statusInfoButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_status_info_button.png";
    private const string _statusInfoButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_status_info_button_pressed.png";
    private const string _statusInfoButtonDisabledPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_status_info_button_disabled.png";
    private const string _statusCloseButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_status_close_button.png";
    private const string _statusCloseButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_status_close_button_pressed.png";
    private const string _openLocationButtonPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_open_location_button.png";
    private const string _openLocationButtonDownPreviewPath =
        "Application/Strategy/UI/Windows/ui_strategyview_open_location_button_pressed.png";

    private const float _sourcePixelsPerUnit = UILayout.HdPixelsPerSourceUnit;
    private const float _screenWidth = 3840f / _sourcePixelsPerUnit;
    private const float _screenHeight = 2160f / _sourcePixelsPerUnit;
    private const int _contextMenuIconPreviewSize = 14;
    private const int _contextMenuIconPanelWidth = 25;
    private const int _contextMenuCommandHeight = 20;
    private const int _speedContextMenuWidth = 60;
    private const int _facilityContextMenuWidth = 89;
    private const int _planetSectorContextMenuWidth = 130;
    private const int _defenseContextMenuWidth = 110;
    private const int _missionsContextMenuWidth = 100;
    private const int _fallbackContextMenuWidth = 100;
    private const int _fleetContextMenuWidth = 100;
    private const int _fleetBombardmentContextMenuWidth = 140;
    private const int _destinationCursorSize = 22;
    private const int _destinationCursorRadius = 8;
    private const int _defaultGalaxyBackgroundX = 52;
    private const int _defaultGalaxyBackgroundY = 25;
    private const int _constructionWindowOffsetX = 15;
    private const int _constructionWindowOffsetY = 25;
    private const int _itemDragStartDistance = 5;
    private const float _sectorCoordinateRange = 1024f;
    private const float _sectorCoordinateScaleX = 13f;
    private const float _sectorCoordinateScaleY = 10f;
    private const float _galaxyProjectionSourceRange = 512f;
    private const float _galaxyProjectionWidth = 315f;
    private const float _galaxyProjectionHeight = 215f;
    private const int _planetPreviewWidth = 37;
    private const int _planetSectorGalacticInformationMarkerBottomOverhang = 4;
    private const int _planetSectorGalacticInformationMarkerHeight = 15;
    private const int _planetSectorGalacticInformationMarkerWidth = 15;
    private const int _planetSectorFacilityIconWidth = 27;
    private const int _planetSectorFacilityIconHeight = 18;
    private const int _planetSectorDefenseIconWidth = 27;
    private const int _planetSectorDefenseIconHeight = 19;
    private const int _planetSectorFleetIconWidth = 28;
    private const int _planetSectorFleetIconHeight = 18;
    private const int _planetSectorMissionIconWidth = 28;
    private const int _planetSectorMissionIconHeight = 19;
    private const int _defenseItemWidth = 61;
    private const int _defenseItemHeight = 70;
    private const int _defenseItemSpacing = 10;
    private const int _defenseItemImageHeight = 25;
    private const int _defenseItemLabelY = 30;
    private const int _defenseItemLabelWidth = 66;
    private const int _defenseItemLabelHeight = 30;
    private const int _windowChromeButtonWidth = 14;
    private const int _windowChromeButtonHeight = 14;
    private const int _fleetDetailBackgroundWidth = 132;
    private const int _fleetDetailBackgroundHeight = 266;
    private const int _fleetBannerWidth = 122;
    private const int _fleetBannerHeight = 50;
    private const int _fleetListSelectionWidth = 73;
    private const int _fleetListSelectionHeight = 47;
    private const int _fleetListIconWidth = 66;
    private const int _fleetListIconHeight = 25;
    private const int _fleetDetailSelectionWidth = 114;
    private const int _fleetDetailSelectionHeight = 37;
    private const int _facilityManufacturingStripWidth = 46;
    private const int _facilityManufacturingStripHeight = 226;
    private const int _facilityManufacturingCardWidth = 166;
    private const int _facilityManufacturingCardHeight = 79;
    private const int _facilityManufacturingCardStateWidth = 162;
    private const int _facilityManufacturingCardStateHeight = 13;
    private const int _missionListSelectionWidth = 73;
    private const int _missionListSelectionHeight = 48;
    private const int _missionCreateHeaderWidth = 108;
    private const int _missionCreateHeaderHeight = 27;
    private const int _missionCreateMoveButtonWidth = 16;
    private const int _missionCreateMoveButtonHeight = 16;
    private const int _constructionActionButtonWidth = 66;
    private const int _constructionActionButtonHeight = 33;
    private const int _constructionDropdownButtonWidth = 65;
    private const int _constructionDropdownButtonHeight = 18;
    private const int _constructionCountButtonWidth = 13;
    private const int _constructionCountButtonHeight = 8;
    private static readonly Color32 _sectorWindowBackgroundOverlay = new Color32(57, 57, 57, 230);
    private static readonly Color32 _modalBackgroundDimColor = new Color32(0, 0, 0, 204);

    private static FactionThemes _previewThemes;
    private static string _previewThemeId;

    /// <summary>
    /// Gets the preview theme.
    /// </summary>
    private static FactionTheme PreviewTheme => GetDefaultPreviewTheme();

    private static IReadOnlyList<FactionTheme> PreviewThemes
    {
        get
        {
            _previewThemes ??= ContentPackEditor.LoadGameData().FactionThemes;
            return _previewThemes;
        }
    }

    /// <summary>
    /// Gets the active scenario's default player-faction theme for prefab previews.
    /// </summary>
    /// <returns>The configured default preview theme.</returns>
    private static FactionTheme GetDefaultPreviewTheme()
    {
        _previewThemeId ??= ContentPackEditor.LoadActivePack().Scenario.DefaultPlayerFactionID;
        for (int index = 0; index < PreviewThemes.Count; index++)
        {
            FactionTheme theme = PreviewThemes[index];
            if (
                string.Equals(
                    theme?.FactionInstanceID,
                    _previewThemeId,
                    System.StringComparison.OrdinalIgnoreCase
                )
            )
            {
                return theme;
            }
        }

        throw new System.InvalidOperationException(
            $"Faction theme '{_previewThemeId}' is required for prefab authoring."
        );
    }

    /// <summary>
    /// Gets one deterministic playable-theme preview for a faction tab slot.
    /// </summary>
    /// <param name="index">The zero-based preview slot index.</param>
    /// <returns>The matching complete faction theme, or the default preview theme.</returns>
    private static FactionTheme GetFactionTabPreviewTheme(int index)
    {
        List<FactionTheme> themes = new List<FactionTheme>();
        for (int themeIndex = 0; themeIndex < PreviewThemes.Count; themeIndex++)
        {
            FactionTheme theme = PreviewThemes[themeIndex];
            if (
                theme?.TacticalHUDLayout != null
                && theme.StrategyWindows?.Finder?.SystemsButton != null
                && !string.Equals(
                    theme.FactionInstanceID,
                    _fallbackPreviewThemeId,
                    System.StringComparison.OrdinalIgnoreCase
                )
            )
            {
                themes.Add(theme);
            }
        }

        themes.Sort(
            (left, right) =>
                string.Compare(
                    left.FactionInstanceID,
                    right.FactionInstanceID,
                    System.StringComparison.Ordinal
                )
        );
        if (index < 0 || index >= themes.Count)
            return PreviewTheme;

        return themes[index];
    }

    /// <summary>
    /// Authors the themed HUD command-button views in their configured order.
    /// </summary>
    /// <param name="parent">The HUD button container.</param>
    /// <returns>The authored HUD button views.</returns>
    private static List<UIRaycastArea> CreateHudButtonViews(Transform parent)
    {
        List<UIRaycastArea> views = new List<UIRaycastArea>();
        List<StrategyHudButtonTheme> buttons = PreviewTheme?.TacticalHUDLayout?.Buttons;
        if (buttons == null)
            return views;

        for (int i = 0; i < buttons.Count; i++)
        {
            StrategyHudButtonTheme button = buttons[i];
            views.Add(CreateHudButtonView($"{button.Action}Button", parent, button));
        }

        return views;
    }

    /// <summary>
    /// Authors the themed HUD command-button image slots in their configured order.
    /// </summary>
    /// <param name="parent">The HUD button-image container.</param>
    /// <returns>The authored HUD button images.</returns>
    private static List<RawImage> CreateHudButtonImages(Transform parent)
    {
        List<RawImage> images = new List<RawImage>();
        List<StrategyHudButtonTheme> buttons = PreviewTheme?.TacticalHUDLayout?.Buttons;
        if (buttons == null)
            return images;

        for (int i = 0; i < buttons.Count; i++)
        {
            StrategyHudButtonTheme button = buttons[i];
            RawImage image = CreateRawImage(
                $"{button.Action}ButtonImage",
                parent,
                button.UpImagePath,
                button.PressedImageLayout ?? button.HitArea
            );
            image.raycastTarget = false;
            images.Add(image);
        }

        return images;
    }

    /// <summary>
    /// Authors the themed HUD message-notification image slots.
    /// </summary>
    /// <param name="parent">The HUD notification container.</param>
    /// <returns>The authored notification images.</returns>
    private static List<RawImage> CreateHudMessageNotificationImages(Transform parent)
    {
        List<RawImage> images = new List<RawImage>();
        List<StrategyHudMessageNotificationTheme> notifications = PreviewTheme
            ?.TacticalHUDLayout
            ?.MessageNotifications;
        if (notifications == null)
            return images;

        for (int i = 0; i < notifications.Count; i++)
        {
            StrategyHudMessageNotificationTheme notification = notifications[i];
            SourceRectLayout layout = notification?.SourceLayout;
            RawImage image = CreateRawButton(
                $"{notification.Tab}MessageNotificationButton",
                parent,
                notification?.HighlightedImagePath
            );
            SetSourceRect(
                image.rectTransform,
                layout?.X ?? 0,
                layout?.Y ?? 0,
                layout?.Width ?? 1,
                layout?.Height ?? 1
            );
            images.Add(image);
        }

        return images;
    }

    /// <summary>
    /// Authors the Strategy advisor hierarchy from the first complete faction preview theme.
    /// </summary>
    /// <param name="parent">The HUD transform that owns the advisor.</param>
    /// <returns>The configured advisor view.</returns>
    private static StrategyAdvisorView CreateStrategyAdvisorView(Transform parent)
    {
        GameObject root = new GameObject(
            "AdvisorView",
            typeof(RectTransform),
            typeof(StrategyAdvisorView)
        );
        root.transform.SetParent(parent, false);
        FillParent(root.GetComponent<RectTransform>());

        StrategyAdvisorTheme theme = GetFactionTabPreviewTheme(0)?.StrategyAdvisor;
        if (theme == null)
            throw new MissingReferenceException("Preview StrategyAdvisor theme is missing.");

        RawImage protocolImage = CreateRawImage(
            "ProtocolImage",
            root.transform,
            theme.GetFramePath(theme.ProtocolIdleAnimation, 0, false),
            theme.ProtocolSourceLayout
        );
        RawImage droidImage = CreateRawImage(
            "DroidImage",
            root.transform,
            theme.GetFramePath(theme.DroidIdleAnimation, 0, true),
            theme.DroidSourceLayout
        );
        UIRaycastArea protocolInput = CreateHudButtonView(
            "ProtocolInput",
            root.transform,
            theme.ProtocolSourceLayout
        );
        UIRaycastArea droidInput = CreateHudButtonView(
            "DroidInput",
            root.transform,
            theme.DroidSourceLayout
        );

        StrategyAdvisorView view = EnableRuntimeComponent(root.GetComponent<StrategyAdvisorView>());
        AssignReference(view, "protocolImage", protocolImage);
        AssignReference(view, "droidImage", droidImage);
        AssignReference(view, "protocolInput", protocolInput);
        AssignReference(view, "droidInput", droidInput);
        return view;
    }

    /// <summary>
    /// Authors one HUD input surface from a complete button theme.
    /// </summary>
    /// <param name="name">The input surface name.</param>
    /// <param name="parent">The owning HUD transform.</param>
    /// <param name="theme">The button theme supplying hit-area geometry.</param>
    /// <returns>The configured raycast area.</returns>
    private static UIRaycastArea CreateHudButtonView(
        string name,
        Transform parent,
        StrategyHudButtonTheme theme
    )
    {
        SourceRectLayout hitArea = theme?.HitArea;
        return CreateHudButtonView(name, parent, hitArea);
    }

    /// <summary>
    /// Authors one HUD input surface from source-space geometry.
    /// </summary>
    /// <param name="name">The input surface name.</param>
    /// <param name="parent">The owning HUD transform.</param>
    /// <param name="hitArea">The source-space hit-area geometry.</param>
    /// <returns>The configured raycast area.</returns>
    private static UIRaycastArea CreateHudButtonView(
        string name,
        Transform parent,
        SourceRectLayout hitArea
    )
    {
        GameObject button = new GameObject(name, typeof(RectTransform));
        button.SetActive(false);
        button.transform.SetParent(parent, false);
        SetSourceRect(
            button.GetComponent<RectTransform>(),
            hitArea?.X ?? 0,
            hitArea?.Y ?? 0,
            hitArea?.Width ?? 1,
            hitArea?.Height ?? 1
        );

        RawImage hitAreaImage = CreatePanelImage(
            "RaycastTargetImage",
            button.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        SetSourceRect(hitAreaImage.rectTransform, 0, 0, hitArea?.Width ?? 1, hitArea?.Height ?? 1);
        UIRaycastArea view = EnableRuntimeComponent(button.AddComponent<UIRaycastArea>());
        AssignReference(view, "raycastTargetImage", hitAreaImage);
        button.SetActive(true);
        return view;
    }

    /// <summary>
    /// Authors the reusable bookmark row template.
    /// </summary>
    /// <param name="parent">The bookmark-bar transform.</param>
    /// <param name="layout">The bookmark source-space layout.</param>
    /// <returns>The configured bookmark template.</returns>
    private static BookmarkSlotView CreateBookmarkSlotTemplate(
        Transform parent,
        StrategyBookmarkLayout layout
    )
    {
        GameObject slot = new GameObject(
            "BookmarkSlotTemplate",
            typeof(RectTransform),
            typeof(BookmarkSlotView)
        );
        slot.transform.SetParent(parent, false);
        BookmarkSlotView view = EnableRuntimeComponent(slot.GetComponent<BookmarkSlotView>());
        RectInt bounds = layout.GetSlotBounds(0);
        SetSourceRect(
            slot.GetComponent<RectTransform>(),
            bounds.x,
            bounds.y,
            bounds.width,
            bounds.height
        );

        RawImage hitArea = CreatePanelImage(
            "HitAreaImage",
            slot.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        SetSourceRect(hitArea.rectTransform, 0, 0, bounds.width, bounds.height);
        RawImage icon = CreateRawImage(
            "IconImage",
            slot.transform,
            PreviewTheme?.StrategyBookmarkIcons?.FacilityImagePath,
            0,
            0
        );
        SetSourceRect(
            icon.rectTransform,
            layout.IconOffsetX,
            Mathf.Max(0, (bounds.height - layout.IconHeight) / 2),
            layout.IconWidth,
            layout.IconHeight
        );
        TextMeshProUGUI label = CreateTextLabel("LabelTextField", slot.transform);
        label.text = "Corellia";
        label.color = Color.yellow;
        label.fontSize = 9;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        SetSourceRect(
            label.rectTransform,
            layout.LabelOffsetX,
            0,
            Mathf.Min(layout.LabelWidth, bounds.width - layout.LabelOffsetX),
            bounds.height
        );

        AssignReference(view, "hitAreaImage", hitArea);
        AssignReference(view, "iconImage", icon);
        AssignReference(view, "labelTextField", label);
        slot.SetActive(false);
        return view;
    }

    /// <summary>
    /// Rebuilds the authored Strategy View root prefab and its registered window references.
    /// </summary>
    public static void BuildStrategyViewRootPrefab()
    {
        TacticalCombatPrefabBuilder.Rebuild();
        Directory.CreateDirectory(Path.GetDirectoryName(_prefabPath));
        _previewThemes = null;
        _previewThemeId = null;
        PlanetSectorWindowView planetSectorWindowPrefab = LoadWindowPrefab<PlanetSectorWindowView>(
            _planetSectorWindowPrefabPath
        );
        ConfirmDialogWindowView confirmDialogWindowPrefab =
            LoadWindowPrefab<ConfirmDialogWindowView>(_confirmDialogWindowPrefabPath);
        BattleAlertWindowView battleAlertWindowPrefab = LoadWindowPrefab<BattleAlertWindowView>(
            _battleAlertWindowPrefabPath
        );
        FacilityWindowView facilityWindowPrefab = LoadWindowPrefab<FacilityWindowView>(
            _facilityWindowPrefabPath
        );
        ConstructionWindowView constructionWindowPrefab = LoadWindowPrefab<ConstructionWindowView>(
            _constructionWindowPrefabPath
        );
        DefenseWindowView defenseWindowPrefab = LoadWindowPrefab<DefenseWindowView>(
            _defenseWindowPrefabPath
        );
        FleetWindowView fleetWindowPrefab = LoadWindowPrefab<FleetWindowView>(
            _fleetWindowPrefabPath
        );
        MissionsWindowView missionsWindowPrefab = LoadWindowPrefab<MissionsWindowView>(
            _missionsWindowPrefabPath
        );
        MissionCreateWindowView missionCreateWindowPrefab =
            LoadWindowPrefab<MissionCreateWindowView>(_missionCreateWindowPrefabPath);
        StatusWindowView statusWindowPrefab = LoadWindowPrefab<StatusWindowView>(
            _statusWindowPrefabPath
        );
        AdvisorReportWindowView advisorReportWindowPrefab =
            LoadWindowPrefab<AdvisorReportWindowView>(_advisorReportWindowPrefabPath);
        FinderWindowView finderWindowPrefab = LoadWindowPrefab<FinderWindowView>(
            _finderWindowPrefabPath
        );
        MessagesWindowView messagesWindowPrefab = LoadWindowPrefab<MessagesWindowView>(
            _messagesWindowPrefabPath
        );
        EncyclopediaWindowView encyclopediaWindowPrefab = LoadWindowPrefab<EncyclopediaWindowView>(
            _encyclopediaWindowPrefabPath
        );
        OptionsMenuView optionsMenuWindowPrefab = LoadWindowPrefab<OptionsMenuView>(
            _optionsMenuWindowPrefabPath
        );
        PlanetSectorClusterView planetSectorClusterPrefab =
            LoadPrefabComponent<PlanetSectorClusterView>(_planetSectorClusterPrefabPath);
        GalacticInformationDisplayView galacticInformationDisplayPrefab =
            LoadPrefabComponent<GalacticInformationDisplayView>(
                _galacticInformationDisplayPrefabPath
            );

        GameObject sceneRoot = new GameObject(_sceneInstanceName);
        BuildSceneInfrastructure(sceneRoot);
        GameObject ui = new GameObject("UI");
        ui.transform.SetParent(sceneRoot.transform, false);
        GameObject canvasObject = CreateLayer("Canvas", ui.transform);
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        CanvasScaler canvasScaler = canvasObject.AddComponent<CanvasScaler>();
        canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        canvasScaler.referenceResolution = new Vector2(853.3333f, 480f);
        canvasScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasObject.AddComponent<GraphicRaycaster>();

        GameObject root = CreateLayer("StrategyView", canvasObject.transform);
        RectTransform rootRect = root.GetComponent<RectTransform>();
        FillParent(rootRect);
        AspectRatioFitter aspectRatio = root.AddComponent<AspectRatioFitter>();
        aspectRatio.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        aspectRatio.aspectRatio = 16f / 9f;
        CanvasGroup rootContentGroup = root.AddComponent<CanvasGroup>();

        StrategyController controller = EnableRuntimeComponent(
            root.AddComponent<StrategyController>()
        );
        GameChatPrefabBuilder.Build();
        GameObject chat = (GameObject)
            PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(GameChatPrefabBuilder.PrefabPath),
                ui.transform
            );
        AssignReference(controller, "gameChat", chat.GetComponent<GameChatView>());
        GameFlowController gameFlowController = EnableRuntimeComponent(
            root.AddComponent<GameFlowController>()
        );
        AssignReference(gameFlowController, "strategyController", controller);

        GameObject surface = CreateLayer(_surfaceName, root.transform);
        RectTransform surfaceRect = surface.GetComponent<RectTransform>();
        SetStrategySurfaceRect(surfaceRect);
        RawImage surfaceImage = surface.AddComponent<RawImage>();
        surfaceImage.enabled = true;
        surfaceImage.color = Color.clear;
        surfaceImage.raycastTarget = true;

        GameObject galaxyMap = CreateLayer(_galaxyMapName, root.transform);
        RectTransform galaxyMapRect = galaxyMap.GetComponent<RectTransform>();
        SetStrategySurfaceRect(galaxyMapRect);
        GalaxyMapView galaxyMapView = EnableRuntimeComponent(
            galaxyMap.AddComponent<GalaxyMapView>()
        );

        RectTransform background = CreateChildLayer(
            _galaxyBackgroundImageName,
            galaxyMap.transform
        );
        RawImage backgroundImage = background.gameObject.AddComponent<RawImage>();
        backgroundImage.raycastTarget = false;
        GalaxyBackground previewGalaxyBackground = PreviewTheme?.GalaxyBackground;
        Texture2D backgroundTexture = LoadTexture(previewGalaxyBackground?.ImagePath);
        backgroundImage.texture = backgroundTexture;
        if (backgroundTexture != null)
            SetSourceRect(
                background,
                previewGalaxyBackground?.SourcePosition?.X ?? _defaultGalaxyBackgroundX,
                previewGalaxyBackground?.SourcePosition?.Y ?? _defaultGalaxyBackgroundY,
                ToSourceUnits(backgroundTexture.width),
                ToSourceUnits(backgroundTexture.height)
            );

        RectTransform planetSectorClusters = CreateChildLayer(
            _planetSectorClustersName,
            galaxyMap.transform
        );
        GalacticInformationDisplayTheme galacticInformationTheme =
            PreviewTheme?.GalacticInformationDisplay
            ?? throw new MissingReferenceException(
                "Preview GalacticInformationDisplay theme is missing."
            );
        TextMeshProUGUI activeFilterLabel = CreateTextLabel(
            _activeGalacticInformationFilterLabelName,
            galaxyMap.transform
        );
        activeFilterLabel.text = string.Empty;
        activeFilterLabel.color = galacticInformationTheme.GetActiveFilterLabelColor();
        activeFilterLabel.fontSize = galacticInformationTheme.ActiveFilterLabelFontSize;
        activeFilterLabel.alignment = TextAlignmentOptions.Top;
        activeFilterLabel.raycastTarget = false;
        SourceRectLayout activeFilterLabelLayout =
            galacticInformationTheme.ActiveFilterLabelSourceLayout
            ?? throw new MissingReferenceException(
                "Preview GalacticInformationDisplay active filter label layout is missing."
            );
        SetSourceRect(
            activeFilterLabel.rectTransform,
            activeFilterLabelLayout.X,
            activeFilterLabelLayout.Y,
            activeFilterLabelLayout.Width,
            activeFilterLabelLayout.Height
        );
        activeFilterLabel.gameObject.SetActive(false);

        GameObject hud = CreateLayer(_hudName, root.transform);
        RectTransform hudRect = hud.GetComponent<RectTransform>();
        SetStrategySurfaceRect(hudRect);
        StrategyHudView hudView = EnableRuntimeComponent(hud.AddComponent<StrategyHudView>());

        RectTransform hudBackground = CreateChildLayer(_hudBackgroundImageName, hud.transform);
        RawImage hudBackgroundImage = hudBackground.gameObject.AddComponent<RawImage>();
        hudBackgroundImage.texture = LoadTexture(PreviewTheme?.TacticalHUDLayout?.ImagePath);
        hudBackgroundImage.enabled = hudBackgroundImage.texture != null;
        hudBackgroundImage.raycastTarget = false;

        GameObject bookmarks = CreateLayer("Bookmarks", hud.transform);
        RectTransform bookmarksRect = bookmarks.GetComponent<RectTransform>();
        SetStrategySurfaceRect(bookmarksRect);
        BookmarkBarView bookmarkBarView = EnableRuntimeComponent(
            bookmarks.AddComponent<BookmarkBarView>()
        );
        StrategyBookmarkLayout bookmarkLayout =
            PreviewTheme?.StrategyBookmarkLayout
            ?? throw new MissingReferenceException("Preview StrategyBookmarkLayout is missing.");
        BookmarkSlotView bookmarkSlotTemplate = CreateBookmarkSlotTemplate(
            bookmarks.transform,
            bookmarkLayout
        );

        StrategyAdvisorView advisorView = CreateStrategyAdvisorView(hud.transform);

        RectTransform hudTextFields = CreateChildLayer(_hudTextFieldsName, hud.transform);
        TacticalHUDLayout previewHudLayout = PreviewTheme?.TacticalHUDLayout;
        TextMeshProUGUI tickLabel = CreateHudLabel(
            _hudTickTextFieldName,
            "0",
            hudTextFields,
            previewHudLayout?.TickCounterSourceLayout,
            TextAlignmentOptions.Top
        );
        TextMeshProUGUI rawMaterialsLabel = CreateHudLabel(
            _hudRawMaterialsTextFieldName,
            "0",
            hudTextFields,
            previewHudLayout?.RawMaterialsSourceLayout,
            TextAlignmentOptions.TopRight
        );
        TextMeshProUGUI refinedMaterialsLabel = CreateHudLabel(
            _hudRefinedMaterialsTextFieldName,
            "0",
            hudTextFields,
            previewHudLayout?.RefinedMaterialsSourceLayout,
            TextAlignmentOptions.TopRight
        );
        TextMeshProUGUI maintenanceLabel = CreateHudLabel(
            _hudMaintenanceTextFieldName,
            "0",
            hudTextFields,
            previewHudLayout?.MaintenanceSourceLayout,
            TextAlignmentOptions.TopRight
        );
        RawImage speedIndicatorImage = CreateRawImage(
            "SpeedIndicatorImage",
            hud.transform,
            previewHudLayout?.SpeedIndicators?.MediumImagePath,
            previewHudLayout?.SpeedIndicatorSourceLayout
        );
        List<RawImage> messageNotificationImages = CreateHudMessageNotificationImages(
            hud.transform
        );
        List<Button> messageNotificationButtons = CreateButtons(messageNotificationImages);
        List<RawImage> mainButtonImages = CreateHudButtonImages(hud.transform);
        List<UIRaycastArea> hudButtonViews = CreateHudButtonViews(hud.transform);
        UIRaycastArea speedContextView = CreateHudButtonView(
            "GameSpeedButton",
            hud.transform,
            PreviewTheme?.TacticalHUDLayout?.SpeedContextSourceLayout
        );
        List<UIRaycastArea> resourceBreakdownHoverViews = new List<UIRaycastArea>
        {
            CreateHudButtonView("RawMaterialsHoverArea", hud.transform, (SourceRectLayout)null),
            CreateHudButtonView("RefinedMaterialsHoverArea", hud.transform, (SourceRectLayout)null),
            CreateHudButtonView("MaintenanceHoverArea", hud.transform, (SourceRectLayout)null),
        };
        RawImage pressedMainButtonImage = CreateRawImage(
            "PressedMainButtonImage",
            hud.transform,
            null,
            0,
            0
        );
        pressedMainButtonImage.enabled = false;
        pressedMainButtonImage.raycastTarget = false;
        pressedMainButtonImage.gameObject.SetActive(false);

        List<RectTransform> resourceBreakdownPanels = new List<RectTransform>();
        List<TextMeshProUGUI> resourceBreakdownTitles = new List<TextMeshProUGUI>();
        List<TextMeshProUGUI> resourceBreakdownPrimaryFields = new List<TextMeshProUGUI>();
        List<TextMeshProUGUI> resourceBreakdownForecastFields = new List<TextMeshProUGUI>();
        List<TextMeshProUGUI> resourceBreakdownLifecycleFields = new List<TextMeshProUGUI>();
        GameObject windows = CreateLayer(_windowLayerName, root.transform);
        RectTransform windowsRect = windows.GetComponent<RectTransform>();
        SetStrategySurfaceRect(windowsRect);
        UIWindowManager windowManager = EnableRuntimeComponent(
            windows.AddComponent<UIWindowManager>()
        );
        CommonUIPrefabBuilder.CreateSceneConfirmationLayer(ui.transform, windowManager, false);
        StrategyWindowLayerView windowsView = EnableRuntimeComponent(
            windows.AddComponent<StrategyWindowLayerView>()
        );
        RectTransform modelessWindowLayer = CreateChildLayer(
            _modelessWindowLayerName,
            windows.transform
        );
        IdleBarView idleBar = CreateIdleBarView(windows.transform);
        RectTransform hudPopoverLayer = CreateChildLayer(_hudPopoverLayerName, windows.transform);
        RectTransform noticeRoot = CreateChildLayer("SessionNotice", hudPopoverLayer);
        SetSourceRect(noticeRoot, 200, 38, 400, 28);
        UIRequestNoticeView notice = EnableRuntimeComponent(
            noticeRoot.gameObject.AddComponent<UIRequestNoticeView>()
        );
        TextMeshProUGUI noticeText = CreateResourceBreakdownText(
            "NoticeText",
            string.Empty,
            noticeRoot,
            0,
            0,
            348,
            28,
            TextAlignmentOptions.MidlineLeft,
            fontSize: 9f
        );
        noticeText.textWrappingMode = TextWrappingModes.Normal;
        RawImage acceptImage = CreateRawImage(
            "Accept",
            noticeRoot,
            _confirmButtonPreviewPath,
            354,
            5
        );
        SetSourceRect(acceptImage.rectTransform, 354, 5, 18, 18);
        Button accept = CreateButton(acceptImage);
        SetPressedBindingAddress(acceptImage, _confirmButtonDownPreviewPath);
        RawImage declineImage = CreateRawImage(
            "Decline",
            noticeRoot,
            _cancelButtonPreviewPath,
            378,
            5
        );
        SetSourceRect(declineImage.rectTransform, 378, 5, 18, 18);
        Button decline = CreateButton(declineImage);
        SetPressedBindingAddress(declineImage, _cancelButtonDownPreviewPath);
        HorizontalLayoutGroup noticeLayout =
            noticeRoot.gameObject.AddComponent<HorizontalLayoutGroup>();
        noticeLayout.spacing = 6;
        noticeLayout.childAlignment = TextAnchor.MiddleLeft;
        noticeLayout.childControlWidth = true;
        noticeLayout.childControlHeight = false;
        noticeLayout.childForceExpandWidth = false;
        noticeLayout.childForceExpandHeight = false;
        foreach (Button response in new[] { accept, decline })
        {
            LayoutElement size = response.gameObject.AddComponent<LayoutElement>();
            size.minWidth = size.preferredWidth = 18;
            size.minHeight = size.preferredHeight = 18;
        }
        AssignReference(notice, "messageText", noticeText);
        AssignReference(notice, "acceptButton", accept);
        AssignReference(notice, "declineButton", decline);
        noticeRoot.gameObject.SetActive(false);
        AssignReference(hudView, "sessionNotice", notice);
        RectTransform modalWindowLayer = CreateChildLayer(_modalWindowLayerName, windows.transform);
        AssignReference(
            windowsView,
            "tacticalLaunchDialogPrefab",
            CreateTacticalLaunchDialog(modalWindowLayer)
        );
        RectTransform sessionNoticeLayer = CreateChildLayer("SessionNotices", windows.transform);
        noticeRoot.SetParent(sessionNoticeLayer, false);
        resourceBreakdownPanels.Add(
            CreateResourceBreakdownPanel(
                "RawMaterialsPanel",
                "Mines",
                hudPopoverLayer,
                StrategyHudView.ResourceBreakdownPanelWidth,
                StrategyHudView.ResourceBreakdownPanelHeight,
                out TextMeshProUGUI rawMaterialsTitle,
                out TextMeshProUGUI rawMaterialsPrimary,
                out TextMeshProUGUI rawMaterialsForecast,
                out TextMeshProUGUI rawMaterialsLifecycle
            )
        );
        resourceBreakdownTitles.Add(rawMaterialsTitle);
        resourceBreakdownPrimaryFields.Add(rawMaterialsPrimary);
        resourceBreakdownForecastFields.Add(rawMaterialsForecast);
        resourceBreakdownLifecycleFields.Add(rawMaterialsLifecycle);
        resourceBreakdownPanels.Add(
            CreateResourceBreakdownPanel(
                "RefinedMaterialsPanel",
                "Refineries",
                hudPopoverLayer,
                StrategyHudView.ResourceBreakdownPanelWidth,
                StrategyHudView.ResourceBreakdownPanelHeight,
                out TextMeshProUGUI refinedMaterialsTitle,
                out TextMeshProUGUI refinedMaterialsPrimary,
                out TextMeshProUGUI refinedMaterialsForecast,
                out TextMeshProUGUI refinedMaterialsLifecycle
            )
        );
        resourceBreakdownTitles.Add(refinedMaterialsTitle);
        resourceBreakdownPrimaryFields.Add(refinedMaterialsPrimary);
        resourceBreakdownForecastFields.Add(refinedMaterialsForecast);
        resourceBreakdownLifecycleFields.Add(refinedMaterialsLifecycle);
        resourceBreakdownPanels.Add(
            CreateResourceBreakdownPanel(
                "MaintenancePanel",
                "Maintenance",
                hudPopoverLayer,
                StrategyHudView.ResourceBreakdownPanelWidth,
                StrategyHudView.ResourceBreakdownPanelHeight,
                out TextMeshProUGUI maintenanceTitle,
                out TextMeshProUGUI maintenancePrimary,
                out TextMeshProUGUI maintenanceForecast,
                out TextMeshProUGUI maintenanceLifecycle
            )
        );
        resourceBreakdownTitles.Add(maintenanceTitle);
        resourceBreakdownPrimaryFields.Add(maintenancePrimary);
        resourceBreakdownForecastFields.Add(maintenanceForecast);
        resourceBreakdownLifecycleFields.Add(maintenanceLifecycle);
        RawImage modalInputBlocker = CreatePanelImage(
            _modalInputBlockerName,
            modalWindowLayer,
            Color.clear
        );
        FillParent(modalInputBlocker.rectTransform);
        modalInputBlocker.raycastTarget = true;
        modalInputBlocker.gameObject.SetActive(false);
        RawImage modalBackgroundDim = CreatePanelImage(
            _modalBackgroundDimName,
            modalWindowLayer,
            _modalBackgroundDimColor
        );
        FillParent(modalBackgroundDim.rectTransform);
        modalBackgroundDim.raycastTarget = false;
        modalBackgroundDim.gameObject.SetActive(false);
        StrategyOverlayView overlayView = CreateStrategyOverlayView(root.transform);
        StrategyContextMenuPresenter contextMenu = CreateContextMenu(root.transform);
        ConfirmationDialogView briefingSkipConfirmation =
            CommonUIPrefabBuilder.InstantiateConfirmationDialog(root.transform);
        briefingSkipConfirmation.gameObject.name = "ConfirmDialog";
        RectTransform briefingConfirmationRect =
            briefingSkipConfirmation.transform as RectTransform;
        FillParent(briefingConfirmationRect);
        briefingSkipConfirmation.transform.SetAsLastSibling();

        AssignReference(
            controller,
            "tacticalCombatPrefab",
            AssetDatabase
                .LoadAssetAtPath<GameObject>(TacticalCombatPrefabBuilder.PrefabPath)
                .GetComponent<TacticalCombatView>()
        );
        AssignReference(controller, "contentGroup", rootContentGroup);
        AssignReference(controller, "strategySurface", surfaceRect);
        AssignReference(controller, "strategySurfaceImage", surfaceImage);
        AssignReference(controller, "strategyHud", hudView);
        AssignReference(controller, "strategyContextMenu", contextMenu);
        AssignReference(controller, "strategyOverlay", overlayView);
        AssignReference(controller, "strategyWindowLayerView", windowsView);
        AssignReference(controller, "idleBar", idleBar);
        AssignReference(controller, "strategyWindowManager", windowManager);
        AssignReference(
            controller,
            "galacticInformationDisplayPrefab",
            galacticInformationDisplayPrefab
        );
        AssignReference(windowsView, "modelessWindowLayer", modelessWindowLayer);
        AssignReference(windowsView, "idleBarLayer", idleBar.transform as RectTransform);
        AssignReference(windowsView, "modalWindowLayer", modalWindowLayer);
        AssignReference(windowsView, "modalInputBlockerImage", modalInputBlocker);
        AssignReference(windowsView, "modalBackgroundDimImage", modalBackgroundDim);
        AssignReference(controller, "galaxyMap", galaxyMapView);
        AssignReference(controller, "bookmarkBar", bookmarkBarView);
        AssignReference(controller, "briefingSkipConfirmation", briefingSkipConfirmation);
        AssignReference(bookmarkBarView, "slotTemplate", bookmarkSlotTemplate);
        AssignWindowPrefabs(
            windowsView,
            planetSectorWindowPrefab,
            facilityWindowPrefab,
            defenseWindowPrefab,
            fleetWindowPrefab,
            missionsWindowPrefab,
            constructionWindowPrefab,
            missionCreateWindowPrefab,
            statusWindowPrefab,
            advisorReportWindowPrefab,
            messagesWindowPrefab,
            confirmDialogWindowPrefab,
            battleAlertWindowPrefab,
            finderWindowPrefab,
            encyclopediaWindowPrefab,
            optionsMenuWindowPrefab
        );
        AssignWindowLayerLayout(windowsView);
        AssignReference(hudView, "backgroundImage", hudBackgroundImage);
        AssignReference(hudView, "tickTextField", tickLabel);
        CreateSaveIndicator(hudView, hud.transform);
        AssignReference(hudView, "rawMaterialsTextField", rawMaterialsLabel);
        AssignReference(hudView, "refinedMaterialsTextField", refinedMaterialsLabel);
        AssignReference(hudView, "maintenanceTextField", maintenanceLabel);
        AssignReference(hudView, "speedIndicatorImage", speedIndicatorImage);
        AssignReference(hudView, "pressedMainButtonImage", pressedMainButtonImage);
        AssignReferenceArray(hudView, "mainButtonImages", mainButtonImages);
        AssignReferenceArray(hudView, "messageNotificationImages", messageNotificationImages);
        AssignReferenceArray(hudView, "messageNotificationButtons", messageNotificationButtons);
        AssignReferenceArray(hudView, "buttonViews", hudButtonViews);
        AssignReference(hudView, "speedContextView", speedContextView);
        AssignReferenceArray(hudView, "resourceBreakdownHoverViews", resourceBreakdownHoverViews);
        AssignReferenceArray(hudView, "resourceBreakdownPanels", resourceBreakdownPanels);
        AssignReferenceArray(hudView, "resourceBreakdownTitleTextFields", resourceBreakdownTitles);
        AssignReferenceArray(
            hudView,
            "resourceBreakdownPrimaryTextFields",
            resourceBreakdownPrimaryFields
        );
        AssignReferenceArray(
            hudView,
            "resourceBreakdownForecastTextFields",
            resourceBreakdownForecastFields
        );
        AssignReferenceArray(
            hudView,
            "resourceBreakdownLifecycleTextFields",
            resourceBreakdownLifecycleFields
        );
        AssignReference(hudView, "advisorView", advisorView);
        AssignReference(galaxyMapView, "background", background);
        AssignReference(galaxyMapView, "backgroundImage", backgroundImage);
        AssignReference(galaxyMapView, "planetSectorClusters", planetSectorClusters);
        AssignReference(galaxyMapView, "activeFilterLabel", activeFilterLabel);
        AssignReference(galaxyMapView, "planetSectorClusterPrefab", planetSectorClusterPrefab);

        SaveGeneratedPrefabAsset(sceneRoot, _prefabPath);
        Object.DestroyImmediate(sceneRoot);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    /// <summary>
    /// Authors one compact resource-counter popover.
    /// </summary>
    /// <param name="name">The panel object name.</param>
    /// <param name="heading">The panel heading.</param>
    /// <param name="parent">The HUD popover layer above modeless strategy windows.</param>
    /// <param name="width">The source-space panel width.</param>
    /// <param name="height">The source-space panel height.</param>
    /// <param name="title">The authored panel title.</param>
    /// <param name="primary">The authored dominant current value.</param>
    /// <param name="forecast">The authored delivery and completion forecasts.</param>
    /// <param name="lifecycle">The authored lifecycle totals.</param>
    /// <returns>The authored panel root.</returns>
    private static RectTransform CreateResourceBreakdownPanel(
        string name,
        string heading,
        Transform parent,
        int width,
        int height,
        out TextMeshProUGUI title,
        out TextMeshProUGUI primary,
        out TextMeshProUGUI forecast,
        out TextMeshProUGUI lifecycle
    )
    {
        RawImage background = CreatePanelImage(name, parent, new Color(0.03f, 0.03f, 0.04f, 0.96f));
        background.raycastTarget = false;
        SetSourceRect(background.rectTransform, 0, 0, width, height);

        title = CreateResourceBreakdownText(
            "TitleTextField",
            heading,
            background.transform,
            6,
            3,
            width - 12,
            9,
            TextAlignmentOptions.Left,
            FontStyles.Bold,
            7.5f
        );

        RawImage headerDivider = CreatePanelImage(
            "HeaderDivider",
            background.transform,
            new Color(0.25f, 0.27f, 0.3f, 0.75f)
        );
        headerDivider.raycastTarget = false;
        SetSourceRect(headerDivider.rectTransform, 5, 15, width - 10, 1);

        primary = CreateResourceBreakdownText(
            "PrimaryTextField",
            string.Empty,
            background.transform,
            7,
            20,
            76,
            39,
            TextAlignmentOptions.TopLeft,
            FontStyles.Normal,
            7
        );
        forecast = CreateResourceBreakdownText(
            "ForecastTextField",
            string.Empty,
            background.transform,
            94,
            19,
            70,
            41,
            TextAlignmentOptions.TopLeft,
            FontStyles.Normal,
            7
        );
        lifecycle = CreateResourceBreakdownText(
            "LifecycleTextField",
            string.Empty,
            background.transform,
            6,
            68,
            width - 12,
            20,
            TextAlignmentOptions.TopLeft,
            FontStyles.Normal,
            7
        );

        CreateResourceBreakdownDivider(background.transform, 86, 20, 1, 39);
        CreateResourceBreakdownDivider(background.transform, 5, 64, width - 10, 1);
        CreateResourceBreakdownDivider(background.transform, 126, 68, 1, 19);

        CreateResourceBreakdownDivider(background.transform, 0, 0, width, 1);
        CreateResourceBreakdownDivider(background.transform, 0, height - 1, width, 1);
        CreateResourceBreakdownDivider(background.transform, 0, 0, 1, height);
        CreateResourceBreakdownDivider(background.transform, width - 1, 0, 1, height);
        background.gameObject.SetActive(false);
        return background.rectTransform;
    }

    /// <summary>
    /// Authors one subtle divider inside a resource summary card.
    /// </summary>
    /// <param name="parent">The card receiving the divider.</param>
    /// <param name="x">The source-space horizontal position.</param>
    /// <param name="y">The source-space vertical position.</param>
    /// <param name="width">The source-space divider width.</param>
    /// <param name="height">The source-space divider height.</param>
    private static void CreateResourceBreakdownDivider(
        Transform parent,
        int x,
        int y,
        int width,
        int height
    )
    {
        RawImage divider = CreatePanelImage("Divider", parent, new Color(0.3f, 0.31f, 0.32f, 0.8f));
        divider.raycastTarget = false;
        SetSourceRect(divider.rectTransform, x, y, width, height);
    }

    /// <summary>
    /// Authors one text field inside the resource-facility breakdown.
    /// </summary>
    /// <param name="name">The text object name.</param>
    /// <param name="text">The preview text.</param>
    /// <param name="parent">The panel transform.</param>
    /// <param name="x">The source-space horizontal position.</param>
    /// <param name="y">The source-space vertical position.</param>
    /// <param name="width">The source-space width.</param>
    /// <param name="height">The source-space height.</param>
    /// <param name="alignment">The text alignment.</param>
    /// <param name="fontStyle">The optional font style.</param>
    /// <param name="fontSize">The authored font size.</param>
    /// <returns>The authored text field.</returns>
    private static TextMeshProUGUI CreateResourceBreakdownText(
        string name,
        string text,
        Transform parent,
        int x,
        int y,
        int width,
        int height,
        TextAlignmentOptions alignment,
        FontStyles fontStyle = FontStyles.Normal,
        float fontSize = 8
    )
    {
        TextMeshProUGUI textField = CreateTextLabel(name, parent);
        textField.text = text;
        textField.color = Color.white;
        textField.fontSize = fontSize;
        textField.fontStyle = fontStyle;
        textField.alignment = alignment;
        textField.textWrappingMode = TextWrappingModes.NoWrap;
        textField.overflowMode = TextOverflowModes.Overflow;
        textField.raycastTarget = false;
        SetSourceRect(textField.rectTransform, x, y, width, height);
        return textField;
    }

    /// <summary>
    /// Authors the compact sprite animation and adjacent save label.
    /// </summary>
    /// <param name="hudView">The HUD that presents save state.</param>
    /// <param name="hudParent">The source-space HUD hierarchy.</param>
    private static void CreateSaveIndicator(StrategyHudView hudView, Transform hudParent)
    {
        RectTransform indicator = CreateChildLayer("SaveIndicator", hudParent);
        indicator.anchorMin = indicator.anchorMax = new Vector2(0f, 1f);
        indicator.pivot = new Vector2(0f, 1f);
        indicator.anchoredPosition = new Vector2(8f, -8f);
        indicator.sizeDelta = new Vector2(88f, 24f);
        indicator.gameObject.AddComponent<Canvas>();
        RawImage image = CreateRawImage("Medallion", indicator, null, 0, 0);
        SetSourceRect(image.rectTransform, 0, 0, 24, 24);
        image.enabled = false;
        image.raycastTarget = false;
        TextMeshProUGUI label = CreateResourceBreakdownText(
            "SavingLabel",
            "Saving...",
            indicator,
            25,
            0,
            63,
            24,
            TextAlignmentOptions.MidlineLeft,
            fontSize: 9f
        );
        label.enabled = false;

        SpriteSheetAnimationView animation =
            indicator.gameObject.AddComponent<SpriteSheetAnimationView>();
        animation.enabled = false;
        AssignReference(animation, "image", image);
        AssignReference(hudView, "saveMedallion", animation);
        AssignReference(hudView, "saveLabel", label);
    }

    /// <summary>
    /// Authors the compact idle-bar layer above modeless strategy windows and below modal UI.
    /// </summary>
    /// <param name="parent">The shared strategy-window hierarchy.</param>
    /// <returns>The authored idle-bar view.</returns>
    private static IdleBarView CreateIdleBarView(Transform parent)
    {
        GameObject layerObject = CreateLayer("IdleBar", parent);
        RectTransform layer = layerObject.GetComponent<RectTransform>();
        SetStrategySurfaceRect(layer);
        IdleBarView view = EnableRuntimeComponent(layer.gameObject.AddComponent<IdleBarView>());
        Sprite circleSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");

        GameObject shelfObject = new GameObject(
            "ShelfHitArea",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );
        shelfObject.transform.SetParent(layer, false);
        Image shelfHitArea = shelfObject.GetComponent<Image>();
        shelfHitArea.color = new Color(0.08f, 0.09f, 0.11f, 0.9f);
        shelfHitArea.raycastTarget = true;
        SetSourceRect(shelfHitArea.rectTransform, 0, 0, 1, 1);

        ScrollAreaView entriesScrollArea = CreateScrollAreaView(
            layer,
            "EntriesScrollArea",
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            13,
            28,
            out RectTransform entriesRoot
        );
        entriesScrollArea.gameObject.SetActive(false);

        GameObject slotObject = new GameObject(
            "SlotTemplate",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Button),
            typeof(IdleBarSlotView)
        );
        slotObject.transform.SetParent(entriesRoot, false);
        SetSourceRect(slotObject.GetComponent<RectTransform>(), 0, 0, 28, 28);
        Image hitArea = slotObject.GetComponent<Image>();
        hitArea.color = Color.clear;
        hitArea.raycastTarget = true;
        Button button = slotObject.GetComponent<Button>();
        IdleBarSlotView slotView = EnableRuntimeComponent(
            slotObject.GetComponent<IdleBarSlotView>()
        );

        GameObject frameObject = new GameObject(
            "CircleFrame",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );
        frameObject.transform.SetParent(slotObject.transform, false);
        Image frame = frameObject.GetComponent<Image>();
        frame.sprite = circleSprite;
        frame.color = Color.black;
        frame.preserveAspect = true;
        frame.raycastTarget = false;
        SetSourceRect(frame.rectTransform, 0, 0, 28, 28);
        button.targetGraphic = frame;
        button.transition = Selectable.Transition.None;

        GameObject maskObject = new GameObject(
            "PortraitMask",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Mask)
        );
        maskObject.transform.SetParent(slotObject.transform, false);
        Image maskImage = maskObject.GetComponent<Image>();
        maskImage.sprite = circleSprite;
        maskImage.color = Color.white;
        maskImage.preserveAspect = true;
        maskImage.raycastTarget = false;
        maskObject.GetComponent<Mask>().showMaskGraphic = false;
        SetSourceRect(maskImage.rectTransform, 2, 2, 24, 24);

        RawImage background = CreatePanelImage(
            "PortraitBackground",
            maskObject.transform,
            Color.black
        );
        FillParent(background.rectTransform);
        background.raycastTarget = false;

        RawImage portrait = CreatePanelImage("PortraitImage", maskObject.transform, Color.white);
        FillParent(portrait.rectTransform);
        portrait.raycastTarget = false;

        GameObject ignoreObject = new GameObject(
            "IgnoreButton",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Button)
        );
        ignoreObject.transform.SetParent(slotObject.transform, false);
        Image ignoreHitArea = ignoreObject.GetComponent<Image>();
        ignoreHitArea.color = Color.clear;
        Button ignoreButton = ignoreObject.GetComponent<Button>();
        ignoreButton.targetGraphic = ignoreHitArea;
        ignoreButton.transition = Selectable.Transition.None;
        SetSourceRect(ignoreHitArea.rectTransform, 18, 0, 10, 10);

        TextMeshProUGUI ignoreText = CreateTextLabel("IgnoreText", ignoreObject.transform);
        ignoreText.text = "×";
        ignoreText.color = new Color(0.9f, 0.12f, 0.12f, 1f);
        ignoreText.fontSize = 12;
        ignoreText.fontStyle = FontStyles.Bold;
        ignoreText.alignment = TextAlignmentOptions.Center;
        ignoreText.raycastTarget = false;
        FillParent(ignoreText.rectTransform);
        ignoreObject.SetActive(false);

        TextMeshProUGUI overflowText = CreateTextLabel("OverflowTextField", slotObject.transform);
        overflowText.text = string.Empty;
        overflowText.color = Color.white;
        overflowText.fontSize = 8;
        overflowText.fontStyle = FontStyles.Bold;
        overflowText.alignment = TextAlignmentOptions.Center;
        overflowText.raycastTarget = false;
        FillParent(overflowText.rectTransform);
        overflowText.gameObject.SetActive(false);

        AssignReference(slotView, "button", button);
        AssignReference(slotView, "frameImage", frame);
        AssignReference(slotView, "portraitMask", maskImage.rectTransform);
        AssignReference(slotView, "portraitBackground", background);
        AssignReference(slotView, "portraitImage", portrait);
        AssignReference(slotView, "ignoreButton", ignoreButton);
        AssignReference(slotView, "overflowTextField", overflowText);

        RawImage hoverLabelBackground = CreatePanelImage(
            "HoverLabel",
            layer,
            new Color(0.03f, 0.03f, 0.04f, 0.95f)
        );
        hoverLabelBackground.raycastTarget = false;
        SetSourceRect(hoverLabelBackground.rectTransform, 0, 0, 1, 1);
        TextMeshProUGUI hoverLabelText = CreateTextLabel("Text", hoverLabelBackground.transform);
        hoverLabelText.color = Color.white;
        hoverLabelText.fontSize = 8;
        hoverLabelText.alignment = TextAlignmentOptions.Center;
        hoverLabelText.raycastTarget = false;
        FillParent(hoverLabelText.rectTransform);
        hoverLabelBackground.gameObject.SetActive(false);

        AssignReference(view, "shelfHitArea", shelfHitArea);
        AssignReference(view, "entriesScrollArea", entriesScrollArea);
        AssignReference(view, "slotTemplate", slotView);
        AssignReference(view, "hoverLabelRoot", hoverLabelBackground.rectTransform);
        AssignReference(view, "hoverLabelText", hoverLabelText);
        slotObject.SetActive(false);
        layerObject.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors the persistent services, camera, and event system required by the Strategy scene.
    /// </summary>
    /// <param name="sceneRoot">The scene root.</param>
    private static void BuildSceneInfrastructure(GameObject sceneRoot)
    {
        GameObject services = new GameObject("Services");
        services.transform.SetParent(sceneRoot.transform, false);
        GameObject bootstrap = new GameObject("AppBootstrap");
        bootstrap.transform.SetParent(services.transform, false);
        bootstrap.AddComponent<AppBootstrap>();

        GameObject audioObject = new GameObject("AudioManager");
        audioObject.transform.SetParent(services.transform, false);
        AudioSource music = audioObject.AddComponent<AudioSource>();
        AudioSource sfx = audioObject.AddComponent<AudioSource>();
        AudioManager audio = audioObject.AddComponent<AudioManager>();
        AssignReference(audio, "musicSource", music);
        AssignReference(audio, "sfxSource", sfx);

        GameObject cameraObject = new GameObject("Main Camera");
        cameraObject.transform.SetParent(sceneRoot.transform, false);
        cameraObject.tag = "MainCamera";
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        cameraObject.AddComponent<AudioListener>();

        GameObject eventSystemObject = new GameObject("EventSystem");
        eventSystemObject.transform.SetParent(sceneRoot.transform, false);
        eventSystemObject.AddComponent<EventSystem>();
        eventSystemObject.AddComponent<QueuedMouseInputModule>();
    }

    /// <summary>
    /// Rebuilds every Strategy window and the Strategy View root in dependency order.
    /// </summary>
    public static void RebuildAllStrategyViewPrefabs()
    {
        _previewThemes = null;
        _previewThemeId = null;

        PlanetSectorPlanetView planetPrefab = BuildPlanetSectorPlanetPrefab();
        BuildPlanetSectorWindowPrefab(planetPrefab);
        BuildPlanetSectorClusterPrefab();
        BuildGalacticInformationDisplayPrefab();
        BuildConfirmDialogWindowPrefab();
        BuildBattleAlertWindowPrefab();
        BuildFacilityWindowPrefab();
        BuildConstructionWindowPrefab();
        BuildDefenseWindowPrefab();
        BuildFleetWindowPrefab();
        BuildMissionsWindowPrefab();
        BuildMissionCreateWindowPrefab();
        BuildStatusWindowPrefab();
        BuildAdvisorReportWindowPrefab();
        BuildFinderWindowPrefab();
        BuildMessagesWindowPrefab();
        BuildEncyclopediaWindowPrefab();
        BuildStrategyViewRootPrefab();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    /// <summary>
    /// Rebuilds the complete Strategy UI and installs it in its scene.
    /// </summary>
    public static void Rebuild()
    {
        RebuildAllStrategyViewPrefabs();
        InstallStrategyViewRootPrefabInScene();
    }

    /// <summary>
    /// Authors the Facility window prefab.
    /// </summary>
    /// <returns>The generated Facility window view.</returns>
    private static FacilityWindowView BuildFacilityWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_facilityWindowPrefabPath));
        const int windowWidth = 226;
        const int windowHeight = _planetWindowHeight;

        GameObject window = new GameObject(
            "FacilityWindow",
            typeof(RectTransform),
            typeof(UIWindow),
            typeof(FacilityWindowView)
        );
        FacilityWindowView view = EnableRuntimeComponent(window.GetComponent<FacilityWindowView>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, windowWidth, windowHeight);

        CreateBlackWindowUnderlay(window.transform, windowWidth, windowHeight);
        RawImage background = CreateRawImage(
            "BackgroundImage",
            window.transform,
            _facilityWindowBackgroundPreviewPath,
            0,
            0,
            windowWidth,
            windowHeight
        );
        background.GetComponent<ContentTextureBinding>().SetWindowBackground("Facilities");
        background.rectTransform.SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal,
            windowHeight * background.texture.width / (float)background.texture.height
        );
        background.raycastTarget = true;

        (RawImage title, TextMeshProUGUI caption) = CreatePlanetWindowHeader(
            window.GetComponent<UIWindow>(),
            windowWidth,
            windowHeight
        );

        RectTransform tabs = CreateSourceRectLayer(
            "Tabs",
            window.transform,
            windowWidth,
            windowHeight
        );
        List<RawImage> tabImages = new List<RawImage>();
        for (int i = 0; i < 6; i++)
        {
            RawImage tabImage = CreateRawButton(
                $"{FacilityWindowRenderData.OrderedTabs[i]}TabButtonImage",
                tabs,
                null
            );
            SetSourceRect(tabImage.rectTransform, i * 38, 20, 36, 33);
            tabImage.rectTransform.SetSizeWithCurrentAnchors(
                RectTransform.Axis.Vertical,
                36f * 149f / 162f
            );
            tabImages.Add(tabImage);
        }
        List<Button> tabButtons = CreateButtons(tabImages);
        List<RawImagePressVisual> tabPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < tabImages.Count; index++)
            tabPressVisuals.Add(tabImages[index].GetComponent<RawImagePressVisual>());

        RawImage strip = CreateRawImage(
            "ManufacturingStripImage",
            window.transform,
            _facilityManufacturingStripPreviewPath,
            6,
            72,
            _facilityManufacturingStripWidth,
            _facilityManufacturingStripHeight
        );

        List<ManufacturingLaneCardView> manufacturingCards = new List<ManufacturingLaneCardView>
        {
            CreateManufacturingLaneCardView(
                window.transform,
                "ShipyardsManufacturingLaneCard",
                56,
                120
            ),
            CreateManufacturingLaneCardView(
                window.transform,
                "TrainingManufacturingLaneCard",
                138,
                201
            ),
            CreateManufacturingLaneCardView(
                window.transform,
                "ConstructionManufacturingLaneCard",
                220,
                281
            ),
        };

        RectTransform inventory = CreateSourceRectLayer(
            "Inventory",
            window.transform,
            windowWidth,
            windowHeight
        );
        TextMeshProUGUI inventoryTitle = CreateTextLabel("InventoryTitleTextField", inventory);
        inventoryTitle.text = "Shipyards";
        inventoryTitle.color = Color.white;
        inventoryTitle.fontSize = 13;
        inventoryTitle.alignment = TextAlignmentOptions.Top;
        SetSourceRect(inventoryTitle.rectTransform, 10, 58, 206, 20);

        FacilityInventoryItemView inventoryItemTemplate = CreateFacilityInventoryItemTemplate(
            inventory
        );

        AssignReference(view, "titleImage", title);
        AssignReference(view, "captionTextField", caption);
        AssignReferenceArray(view, "tabImages", tabImages);
        AssignReferenceArray(view, "tabPressVisuals", tabPressVisuals);
        AssignReferenceArray(view, "tabButtons", tabButtons);
        AssignFacilityWindowTabTextures(view);
        AssignReference(view, "manufacturingStripImage", strip);
        AssignReferenceArray(view, "manufacturingCardViews", manufacturingCards);
        AssignReference(view, "inventoryRoot", inventory);
        AssignReference(view, "inventoryTitleTextField", inventoryTitle);
        AssignReference(view, "inventoryItemTemplate", inventoryItemTemplate);
        GameObject saved = SaveGeneratedPrefabAsset(window, _facilityWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<FacilityWindowView>();
    }

    /// <summary>
    /// Assigns the complete authored facility-tab texture set.
    /// </summary>
    /// <param name="view">The generated facility window.</param>
    private static void AssignFacilityWindowTabTextures(FacilityWindowView view)
    {
        AssignReference(
            view,
            "shipyardTabActiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_shipyard_tab_active")
        );
        AssignReference(
            view,
            "shipyardTabInactiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_shipyard_tab_inactive")
        );
        AssignReference(
            view,
            "shipyardTabDisabledTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_shipyard_tab_disabled")
        );
        AssignReference(
            view,
            "troopTabActiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_troop_tab_active")
        );
        AssignReference(
            view,
            "troopTabInactiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_troop_tab_inactive")
        );
        AssignReference(
            view,
            "troopTabDisabledTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_troop_tab_disabled")
        );
        AssignReference(
            view,
            "constructionTabActiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_construction_tab_active")
        );
        AssignReference(
            view,
            "constructionTabInactiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_construction_tab_inactive")
        );
        AssignReference(
            view,
            "constructionTabDisabledTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_construction_tab_disabled")
        );
        AssignReference(
            view,
            "refineryTabActiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_refinery_tab_active")
        );
        AssignReference(
            view,
            "refineryTabInactiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_refinery_tab_inactive")
        );
        AssignReference(
            view,
            "refineryTabDisabledTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_refinery_tab_disabled")
        );
        AssignReference(
            view,
            "mineTabActiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_mine_tab_active")
        );
        AssignReference(
            view,
            "mineTabInactiveTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_mine_tab_inactive")
        );
        AssignReference(
            view,
            "mineTabDisabledTexture",
            LoadStrategyViewTexture("ui_strategyview_facility_window_tab_mine_tab_disabled")
        );
    }

    /// <summary>
    /// Authors the Construction window prefab.
    /// </summary>
    /// <returns>The generated Construction window view.</returns>
    private static ConstructionWindowView BuildConstructionWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_constructionWindowPrefabPath));
        const int windowWidth = 210;
        const int windowHeight = 260;

        GameObject window = new GameObject(
            "ConstructionWindow",
            typeof(RectTransform),
            typeof(UIWindow),
            typeof(ConstructionWindowView)
        );
        ConstructionWindowView view = EnableRuntimeComponent(
            window.GetComponent<ConstructionWindowView>()
        );
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, windowWidth, windowHeight);

        RawImage background = CreateRawImage(
            "BackgroundImage",
            window.transform,
            _constructionWindowBackgroundPreviewPath,
            0,
            0,
            windowWidth,
            windowHeight
        );
        background.GetComponent<ContentTextureBinding>().SetWindowBackground("Construction");
        background.raycastTarget = true;

        RawImage title = CreateWindowTitleImage(window.GetComponent<UIWindow>(), windowWidth);
        TextMeshProUGUI caption = CreateTextLabel("CaptionTextField", window.transform);
        caption.text = "Build Selection";
        caption.color = Color.black;
        caption.fontSize = 12;
        caption.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(caption.rectTransform, 65, 4, 120, 16);

        RectTransform buttons = CreateSourceRectLayer(
            "Buttons",
            window.transform,
            windowWidth,
            windowHeight
        );
        List<RawImage> buttonImages = new List<RawImage>
        {
            CreateRawImage(
                "CloseButtonImage",
                buttons,
                _windowClosePreviewPath,
                windowWidth - 17,
                3,
                _windowChromeButtonWidth,
                _windowChromeButtonHeight
            ),
        };
        int[] buttonActions = { StrategyWindowButtonActions.CloseWindow };
        ConfigureWindowButtons(window.GetComponent<UIWindow>(), buttonImages, buttonActions);
        List<RawImagePressVisual> buttonPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < buttonImages.Count; index++)
            buttonPressVisuals.Add(buttonImages[index].GetComponent<RawImagePressVisual>());

        RawImage selectedItem = CreateRawImage("SelectedItemImage", window.transform, null, 42, 28);
        SetSourceRect(selectedItem.rectTransform, 42, 28, 122, 50);
        TextMeshProUGUI selectedName = CreateTextLabel("SelectedNameTextField", window.transform);
        selectedName.text = "Nebulon-B Frigate";
        selectedName.color = Color.white;
        selectedName.fontSize = 10;
        selectedName.alignment = TextAlignmentOptions.Top;
        SetSourceRect(selectedName.rectTransform, 6, 72, 195, 13);

        TextMeshProUGUI buildCountLabel = CreateTextLabel(
            "BuildCountLabelTextField",
            window.transform
        );
        buildCountLabel.text = "Number to build";
        buildCountLabel.color = Color.white;
        buildCountLabel.fontSize = 12;
        buildCountLabel.alignment = TextAlignmentOptions.TopRight;
        SetSourceRect(buildCountLabel.rectTransform, 20, 196, 118, 15);

        TMP_InputField buildCount = CreateTextInputField(
            "BuildCountInputField",
            window.transform,
            string.Empty,
            141,
            196,
            45,
            17
        );
        SetSourceRect(buildCount.textViewport, 0, 1, 45, 15);
        buildCount.contentType = TMP_InputField.ContentType.IntegerNumber;
        buildCount.characterValidation = TMP_InputField.CharacterValidation.Integer;
        buildCount.characterLimit = byte.MaxValue.ToString().Length;
        buildCount.textComponent.fontSize = 13;
        // TMP's geometry-based Midline alignment misplaces the caret before glyph
        // geometry exists. MiddleLeft centers from stable font metrics instead.
        buildCount.textComponent.alignment = TextAlignmentOptions.Left;
        if (buildCount.placeholder is TMP_Text buildCountPlaceholder)
            buildCountPlaceholder.alignment = TextAlignmentOptions.Left;
        SetSourceRect(buildCount.textComponent.rectTransform, 2, 0, 43, 15);
        SetSourceRect(buildCount.placeholder.rectTransform, 2, 0, 43, 15);
        buildCount.SetTextWithoutNotify("1");

        RawImage increment = CreateRawImage(
            "IncrementButtonImage",
            window.transform,
            _constructionIncrementButtonPreviewPath,
            189,
            196,
            _constructionCountButtonWidth,
            _constructionCountButtonHeight
        );
        Button incrementButton = CreateButton(increment);
        RawImage decrement = CreateRawImage(
            "DecrementButtonImage",
            window.transform,
            _constructionDecrementButtonPreviewPath,
            189,
            205,
            _constructionCountButtonWidth,
            _constructionCountButtonHeight
        );
        Button decrementButton = CreateButton(decrement);

        TextMeshProUGUI constructionCost = CreateTextLabel(
            "ConstructionCostTextField",
            window.transform
        );
        constructionCost.text = "100";
        constructionCost.color = Color.white;
        constructionCost.fontSize = 14;
        constructionCost.alignment = TextAlignmentOptions.Center;
        SetSourceRect(constructionCost.rectTransform, 35, 111, 68, 25);

        TextMeshProUGUI maintenanceCost = CreateTextLabel(
            "MaintenanceCostTextField",
            window.transform
        );
        maintenanceCost.text = "10";
        maintenanceCost.color = Color.white;
        maintenanceCost.fontSize = 14;
        maintenanceCost.alignment = TextAlignmentOptions.Center;
        SetSourceRect(maintenanceCost.rectTransform, 135, 111, 68, 25);

        TextMeshProUGUI completionLabel = CreateTextLabel(
            "CompletionLabelTextField",
            window.transform
        );
        completionLabel.text = "Best Time To Completion:";
        completionLabel.color = Color.white;
        completionLabel.fontSize = 11;
        completionLabel.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(completionLabel.rectTransform, 9, 148, 148, 18);

        TextMeshProUGUI completionValue = CreateTextLabel(
            "CompletionValueTextField",
            window.transform
        );
        completionValue.text = "N/A";
        completionValue.color = Color.white;
        completionValue.fontSize = 11;
        completionValue.alignment = TextAlignmentOptions.TopRight;
        SetSourceRect(completionValue.rectTransform, 139, 148, 61, 18);

        TextMeshProUGUI deploymentLabel = CreateTextLabel(
            "DeploymentLabelTextField",
            window.transform
        );
        deploymentLabel.text = "Best Time To Deployment:";
        deploymentLabel.color = Color.white;
        deploymentLabel.fontSize = 11;
        deploymentLabel.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(deploymentLabel.rectTransform, 9, 169, 148, 18);

        TextMeshProUGUI deploymentValue = CreateTextLabel(
            "DeploymentValueTextField",
            window.transform
        );
        deploymentValue.text = "N/A";
        deploymentValue.color = Color.white;
        deploymentValue.fontSize = 11;
        deploymentValue.alignment = TextAlignmentOptions.TopRight;
        SetSourceRect(deploymentValue.rectTransform, 139, 169, 61, 18);

        RawImage dropdownButton = CreateRawImage(
            "DropdownButtonImage",
            window.transform,
            _constructionOpenButtonPreviewPath,
            79,
            90,
            _constructionDropdownButtonWidth,
            _constructionDropdownButtonHeight
        );
        Button dropdownButtonComponent = CreateButton(dropdownButton);
        RawImage infoButton = CreateRawImage(
            "InfoButtonImage",
            window.transform,
            _constructionInfoButtonPreviewPath,
            5,
            224,
            _constructionActionButtonWidth,
            _constructionActionButtonHeight
        );
        Button infoButtonComponent = CreateButton(infoButton);
        RawImage okButton = CreateRawImage(
            "OkButtonImage",
            window.transform,
            _constructionOkButtonPreviewPath,
            73,
            224,
            _constructionActionButtonWidth,
            _constructionActionButtonHeight
        );
        Button okButtonComponent = CreateButton(okButton);
        RawImage cancelButton = CreateRawImage(
            "CancelButtonImage",
            window.transform,
            _constructionCancelButtonPreviewPath,
            141,
            224,
            _constructionActionButtonWidth,
            _constructionActionButtonHeight
        );
        Button cancelButtonComponent = CreateButton(cancelButton);

        RectTransform dropdown = CreateChildLayer("Dropdown", window.transform);
        SetSourceRect(dropdown, 6, 85, 195, 130);
        Image dropdownFill = CreateImage("DropdownFrameFillImage", dropdown);
        dropdownFill.color = new Color32(12, 15, 18, 255);
        SetSourceRect(dropdownFill.rectTransform, 1, 1, 193, 128);
        Image dropdownTop = CreateImage("DropdownFrameTopImage", dropdown);
        dropdownTop.color = Color.white;
        SetSourceRect(dropdownTop.rectTransform, 0, 0, 195, 1);
        Image dropdownBottom = CreateImage("DropdownFrameBottomImage", dropdown);
        dropdownBottom.color = Color.white;
        SetSourceRect(dropdownBottom.rectTransform, 0, 129, 195, 1);
        Image dropdownLeft = CreateImage("DropdownFrameLeftImage", dropdown);
        dropdownLeft.color = Color.white;
        SetSourceRect(dropdownLeft.rectTransform, 0, 0, 1, 130);
        Image dropdownRight = CreateImage("DropdownFrameRightImage", dropdown);
        dropdownRight.color = Color.white;
        SetSourceRect(dropdownRight.rectTransform, 194, 0, 1, 130);

        string[] dropdownBackgroundNames =
        {
            "TopDropdownBackgroundImage",
            "MiddleDropdownBackgroundImage",
            "BottomDropdownBackgroundImage",
        };
        List<RawImage> dropdownBackgrounds = new List<RawImage>();
        for (int i = 0; i < 3; i++)
        {
            RawImage dropdownBackground = CreateRawImage(
                dropdownBackgroundNames[i],
                dropdown,
                _constructionDropdownBackgroundPreviewPath,
                0,
                i * 61
            );
            SetSourceRect(dropdownBackground.rectTransform, 0, i * 61, 195, i == 2 ? 8 : 61);
            dropdownBackgrounds.Add(dropdownBackground);
        }

        ScrollAreaView dropdownScrollArea = CreateScrollAreaView(
            dropdown,
            "DropdownScrollArea",
            2,
            2,
            191,
            126,
            0,
            0,
            178,
            126,
            178,
            0,
            13,
            126,
            out RectTransform dropdownContent
        );
        ConfigureVerticalContent(dropdownContent);

        RectTransform layoutTemplates = CreateChildLayer("LayoutTemplates", window.transform);
        layoutTemplates.gameObject.SetActive(false);
        StrategyDropdownItemView dropdownItemRowTemplate = CreateStrategyDropdownItemTemplate(
            layoutTemplates,
            "DropdownItemRowTemplate",
            new RectInt(0, 0, 195, 63),
            new RectInt(36, 6, 122, 50),
            new RectInt(0, 50, 195, 13),
            null,
            "Nebulon-B Frigate",
            10,
            TextAlignmentOptions.Top,
            true
        );

        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "titleImage", title);
        AssignReference(view, "captionTextField", caption);
        AssignReferenceArray(view, "buttonImages", buttonImages);
        AssignReferenceArray(view, "buttonPressVisuals", buttonPressVisuals);
        AssignIntArray(view, "buttonActions", buttonActions);
        AssignReference(view, "selectedItemImage", selectedItem);
        AssignReference(view, "selectedNameTextField", selectedName);
        AssignReference(view, "buildCountLabelTextField", buildCountLabel);
        AssignReference(view, "buildCountInputField", buildCount);
        AssignReference(view, "incrementButtonImage", increment);
        AssignReference(
            view,
            "incrementButtonPressVisual",
            increment.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "decrementButtonImage", decrement);
        AssignReference(
            view,
            "decrementButtonPressVisual",
            decrement.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "constructionCostTextField", constructionCost);
        AssignReference(view, "maintenanceCostTextField", maintenanceCost);
        AssignReference(view, "completionLabelTextField", completionLabel);
        AssignReference(view, "completionValueTextField", completionValue);
        AssignReference(view, "deploymentLabelTextField", deploymentLabel);
        AssignReference(view, "deploymentValueTextField", deploymentValue);
        AssignReference(view, "dropdownButtonImage", dropdownButton);
        AssignReference(
            view,
            "dropdownButtonPressVisual",
            dropdownButton.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "infoButtonImage", infoButton);
        AssignReference(
            view,
            "infoButtonPressVisual",
            infoButton.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "okButtonImage", okButton);
        AssignReference(view, "okButtonPressVisual", okButton.GetComponent<RawImagePressVisual>());
        AssignReference(view, "cancelButtonImage", cancelButton);
        AssignReference(
            view,
            "cancelButtonPressVisual",
            cancelButton.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "incrementButton", incrementButton);
        AssignReference(view, "decrementButton", decrementButton);
        AssignReference(view, "dropdownButton", dropdownButtonComponent);
        AssignReference(view, "infoButton", infoButtonComponent);
        AssignReference(view, "okButton", okButtonComponent);
        AssignReference(view, "cancelButton", cancelButtonComponent);
        AssignReference(view, "dropdownRoot", dropdown);
        AssignReference(view, "dropdownFrameFillImage", dropdownFill);
        AssignReference(view, "dropdownFrameTopImage", dropdownTop);
        AssignReference(view, "dropdownFrameBottomImage", dropdownBottom);
        AssignReference(view, "dropdownFrameLeftImage", dropdownLeft);
        AssignReference(view, "dropdownFrameRightImage", dropdownRight);
        AssignReferenceArray(view, "dropdownBackgroundImages", dropdownBackgrounds);
        AssignReference(view, "dropdownScrollArea", dropdownScrollArea);
        AssignReference(view, "dropdownItemRowTemplate", dropdownItemRowTemplate);
        AssignReference(view, "closeButtonUpTexture", LoadTexture(_windowClosePreviewPath));
        AssignReference(
            view,
            "incrementButtonUpTexture",
            LoadTexture(_constructionIncrementButtonPreviewPath)
        );
        AssignReference(
            view,
            "incrementButtonDownTexture",
            LoadTexture(_constructionIncrementButtonDownPreviewPath)
        );
        AssignReference(
            view,
            "decrementButtonUpTexture",
            LoadTexture(_constructionDecrementButtonPreviewPath)
        );
        AssignReference(
            view,
            "decrementButtonDownTexture",
            LoadTexture(_constructionDecrementButtonDownPreviewPath)
        );
        AssignReference(
            view,
            "dropdownButtonUpTexture",
            LoadTexture(_constructionOpenButtonPreviewPath)
        );
        AssignReference(
            view,
            "dropdownButtonDownTexture",
            LoadTexture(_constructionOpenButtonDownPreviewPath)
        );
        AssignReference(
            view,
            "infoButtonUpTexture",
            LoadTexture(_constructionInfoButtonPreviewPath)
        );
        AssignReference(
            view,
            "infoButtonDownTexture",
            LoadTexture(_constructionInfoButtonDownPreviewPath)
        );
        AssignReference(view, "okButtonUpTexture", LoadTexture(_constructionOkButtonPreviewPath));
        AssignReference(
            view,
            "okButtonDownTexture",
            LoadTexture(_constructionOkButtonDownPreviewPath)
        );
        AssignReference(
            view,
            "okButtonDisabledTexture",
            LoadTexture(_constructionOkButtonDisabledPreviewPath)
        );
        AssignReference(
            view,
            "cancelButtonUpTexture",
            LoadTexture(_constructionCancelButtonPreviewPath)
        );
        AssignReference(
            view,
            "cancelButtonDownTexture",
            LoadTexture(_constructionCancelButtonDownPreviewPath)
        );

        dropdown.gameObject.SetActive(false);
        GameObject saved = SaveGeneratedPrefabAsset(window, _constructionWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<ConstructionWindowView>();
    }

    /// <summary>
    /// Authors the Defense window prefab.
    /// </summary>
    /// <returns>The generated Defense window view.</returns>
    private static DefenseWindowView BuildDefenseWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_defenseWindowPrefabPath));
        const int windowWidth = _planetWindowWidth;
        const int windowHeight = _planetWindowHeight;

        GameObject window = new GameObject(
            "DefenseWindow",
            typeof(RectTransform),
            typeof(UIWindow)
        );
        window.SetActive(false);
        DefenseWindowView view = EnableRuntimeComponent(window.AddComponent<DefenseWindowView>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, windowWidth, windowHeight);

        CreateBlackWindowUnderlay(window.transform, windowWidth, windowHeight);
        RawImage background = CreateRawImage(
            "BackgroundImage",
            window.transform,
            _defenseWindowBackgroundPreviewPath,
            0,
            0,
            windowWidth,
            windowHeight
        );
        background.GetComponent<ContentTextureBinding>().SetWindowBackground("Defense");
        background.rectTransform.SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal,
            windowHeight * background.texture.width / (float)background.texture.height
        );
        background.raycastTarget = true;

        (RawImage title, TextMeshProUGUI caption) = CreatePlanetWindowHeader(
            window.GetComponent<UIWindow>(),
            windowWidth,
            windowHeight
        );

        RectTransform tabs = CreateSourceRectLayer(
            "Tabs",
            window.transform,
            windowWidth,
            windowHeight
        );
        List<RawImage> tabImages = new List<RawImage>();
        for (int i = 0; i < DefenseWindowRenderData.TabCount; i++)
        {
            RawImage tabImage = CreateRawButton(
                $"{DefenseWindowRenderData.OrderedTabs[i]}TabButtonImage",
                tabs,
                null
            );
            SetSourceRect(tabImage.rectTransform, 28 + i * 36, 20, 36, 33);
            tabImage.rectTransform.SetSizeWithCurrentAnchors(
                RectTransform.Axis.Vertical,
                36f * 149f / 162f
            );
            tabImages.Add(tabImage);
        }
        List<Button> tabButtons = CreateButtons(tabImages);
        List<RawImagePressVisual> tabPressVisuals = new List<RawImagePressVisual>();
        foreach (RawImage tabImage in tabImages)
        {
            EnableRuntimeComponent(tabImage.gameObject.AddComponent<UIPointerGestureRelay>());
            tabPressVisuals.Add(tabImage.GetComponent<RawImagePressVisual>());
        }

        TextMeshProUGUI tabTitle = CreateTextLabel("TabTitleTextField", window.transform);
        tabTitle.text = "Trooper Regiments";
        tabTitle.color = Color.white;
        tabTitle.fontSize = 13;
        tabTitle.alignment = TextAlignmentOptions.Top;
        SetSourceRect(tabTitle.rectTransform, 2, 51, 231, 16);

        TextMeshProUGUI garrisonRequirement = CreateTextLabel(
            "GarrisonRequirementTextField",
            window.transform
        );
        garrisonRequirement.text = "Garrison Requirement: 0";
        garrisonRequirement.color = Color.white;
        garrisonRequirement.fontSize = 13;
        garrisonRequirement.alignment = TextAlignmentOptions.Top;
        SetSourceRect(garrisonRequirement.rectTransform, 2, 63, 228, 15);

        ScrollAreaView itemsScrollArea = CreateScrollAreaView(
            window.transform,
            "ItemsScrollArea",
            6,
            79,
            222,
            213,
            0,
            3,
            211,
            210,
            209,
            0,
            13,
            212,
            out RectTransform itemsContent
        );
        GridLayoutGroup itemsGridLayout = ConfigureGridContent(
            itemsContent,
            _defenseItemWidth + _defenseItemSpacing,
            _defenseItemHeight,
            3
        );

        StrategyUnitCardView itemCardTemplate = CreateDefenseUnitCardTemplate(itemsContent);

        AssignReference(view, "windowShell", window.GetComponent<UIWindow>());
        AssignReference(view, "titleImage", title);
        AssignReference(view, "captionTextField", caption);
        AssignReferenceArray(view, "tabImages", tabImages);
        AssignReferenceArray(view, "tabPressVisuals", tabPressVisuals);
        AssignReferenceArray(view, "tabButtons", tabButtons);
        AssignReference(view, "tabTitleTextField", tabTitle);
        AssignReference(view, "garrisonRequirementTextField", garrisonRequirement);
        AssignReference(view, "itemsScrollArea", itemsScrollArea);
        AssignReference(view, "itemsGridLayout", itemsGridLayout);
        AssignReference(view, "itemCardTemplate", itemCardTemplate);

        GameObject saved = SaveGeneratedPrefabAsset(window, _defenseWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<DefenseWindowView>();
    }

    /// <summary>
    /// Authors the Defense window's reusable unit-card template.
    /// </summary>
    /// <param name="parent">The card container transform.</param>
    /// <returns>The configured unit-card template.</returns>
    private static StrategyUnitCardView CreateDefenseUnitCardTemplate(Transform parent)
    {
        GameObject item = new GameObject(
            "ItemCardTemplate",
            typeof(RectTransform),
            typeof(UIPointerGestureRelay),
            typeof(StrategyUnitCardView)
        );
        item.transform.SetParent(parent, false);
        StrategyUnitCardView view = EnableRuntimeComponent(
            item.GetComponent<StrategyUnitCardView>()
        );
        SetSourceRect(
            item.GetComponent<RectTransform>(),
            0,
            0,
            _defenseItemWidth + _defenseItemSpacing,
            _defenseItemHeight
        );

        RawImage hitArea = CreatePanelImage(
            "HitAreaImage",
            item.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        hitArea.raycastTarget = true;
        hitArea.canvasRenderer.cullTransparentMesh = false;
        SetSourceRect(hitArea.rectTransform, 0, 0, _defenseItemWidth, _defenseItemHeight);
        RawImage background = CreateRawButton("BackgroundImage", item.transform, null);
        SetSourceRect(background.rectTransform, 0, 0, _defenseItemWidth, _defenseItemImageHeight);
        RawImage entity = CreateRawButton("EntityImage", item.transform, null);
        SetSourceRect(entity.rectTransform, 0, 0, _defenseItemWidth, _defenseItemImageHeight);
        RawImage statsOverlay = CreateRawButton("StatsOverlayImage", item.transform, null);
        SetSourceRect(statsOverlay.rectTransform, 0, 0, _defenseItemWidth, _defenseItemImageHeight);
        RawImage enrouteOverlay = CreateRawButton("EnrouteOverlayImage", item.transform, null);
        SetSourceRect(
            enrouteOverlay.rectTransform,
            0,
            0,
            _defenseItemWidth,
            _defenseItemImageHeight
        );
        RawImage damagedOverlay = CreateRawButton(
            "DamagedOverlayImage",
            item.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetListDamagedIconImagePath
        );
        SetSourceRect(
            damagedOverlay.rectTransform,
            0,
            0,
            _defenseItemWidth,
            _defenseItemImageHeight
        );
        RawImage capturedOverlay = CreateRawButton("CapturedOverlayImage", item.transform);
        SetSourceRect(
            capturedOverlay.rectTransform,
            0,
            0,
            _defenseItemWidth,
            _defenseItemImageHeight
        );
        RawImage selection = CreateRawButton("SelectionImage", item.transform, null);
        SetSourceRect(selection.rectTransform, 0, 0, _defenseItemWidth, _defenseItemImageHeight);

        TextMeshProUGUI nameText = CreateTextLabel("NameTextField", item.transform);
        nameText.text = "Mon Calamari Regiment";
        nameText.color = Color.white;
        nameText.fontSize = 10;
        nameText.alignment = TextAlignmentOptions.TopLeft;
        nameText.textWrappingMode = TextWrappingModes.Normal;
        nameText.overflowMode = TextOverflowModes.Truncate;
        nameText.maxVisibleLines = 2;
        SetSourceRect(
            nameText.rectTransform,
            0,
            _defenseItemLabelY,
            _defenseItemLabelWidth,
            _defenseItemLabelHeight
        );

        AssignUnitCardReferences(
            view,
            hitArea,
            background,
            enrouteOverlay,
            damagedOverlay,
            entity,
            statsOverlay,
            capturedOverlay,
            selection,
            null,
            null,
            null,
            nameText,
            null
        );
        AddTemplateLayoutElement(item.GetComponent<RectTransform>());
        item.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors the Fleet window prefab.
    /// </summary>
    /// <returns>The generated Fleet window view.</returns>
    private static FleetWindowView BuildFleetWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_fleetWindowPrefabPath));
        const int windowWidth = _planetWindowWidth;
        const int windowHeight = _planetWindowHeight;

        GameObject window = new GameObject("FleetWindow", typeof(RectTransform), typeof(UIWindow));
        window.SetActive(false);
        FleetWindowView view = EnableRuntimeComponent(window.AddComponent<FleetWindowView>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, windowWidth, windowHeight);

        RawImage background = CreateRawImage(
            "BackgroundImage",
            window.transform,
            _fleetWindowBackgroundPreviewPath,
            0,
            0,
            windowWidth,
            windowHeight
        );
        background.GetComponent<ContentTextureBinding>().SetWindowBackground("Fleet");
        background.raycastTarget = true;

        (RawImage title, TextMeshProUGUI caption) = CreatePlanetWindowHeader(
            window.GetComponent<UIWindow>(),
            windowWidth,
            windowHeight
        );

        ScrollAreaView fleetListScrollArea = CreateScrollAreaView(
            window.transform,
            "FleetListScrollArea",
            5,
            29,
            91,
            267,
            0,
            0,
            90,
            267,
            78,
            0,
            13,
            267,
            out RectTransform fleetListContent
        );
        ConfigureVerticalContent(fleetListContent);
        FleetListRowView listRowTemplate = CreateFleetListRowTemplate(fleetListContent);

        RectTransform layoutTemplates = CreateChildLayer("LayoutTemplates", window.transform);
        layoutTemplates.gameObject.SetActive(false);

        RawImage detailBackground = CreateRawImage(
            "DetailBackgroundImage",
            window.transform,
            null,
            97,
            29,
            _fleetDetailBackgroundWidth,
            _fleetDetailBackgroundHeight
        );
        RawImage banner = CreateRawImage(
            "BannerImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.Fleet?.BannerImagePath,
            103,
            40,
            _fleetBannerWidth,
            _fleetBannerHeight
        );
        RawImage bannerEnrouteOverlay = CreateRawImage(
            "BannerEnrouteOverlayImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.Status?.FleetBannerEnrouteImagePath,
            103,
            40,
            _fleetBannerWidth,
            _fleetBannerHeight
        );
        RawImage bannerDamagedOverlay = CreateRawImage(
            "BannerDamagedOverlayImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.Status?.FleetBannerDamagedImagePath,
            103,
            40,
            _fleetBannerWidth,
            _fleetBannerHeight
        );
        TextMeshProUGUI fleetName = CreateTextLabel("FleetNameTextField", window.transform);
        fleetName.text = "Fleet";
        fleetName.color = Color.yellow;
        fleetName.fontSize = 12;
        fleetName.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(fleetName.rectTransform, 100, 32, 126, 16);

        TMP_InputField renameInput = CreateTextInputField(
            "RenameInputField",
            window.transform,
            string.Empty,
            100,
            32,
            126,
            16
        );
        renameInput.gameObject.SetActive(false);

        TextMeshProUGUI capacityLeft = CreateTextLabel("CapacityLeftTextField", window.transform);
        capacityLeft.text = "0";
        capacityLeft.color = Color.white;
        capacityLeft.fontSize = 12;
        capacityLeft.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(capacityLeft.rectTransform, 100, 45, 30, 16);

        TextMeshProUGUI capacityRight = CreateTextLabel("CapacityRightTextField", window.transform);
        capacityRight.text = "0";
        capacityRight.color = Color.white;
        capacityRight.fontSize = 12;
        capacityRight.alignment = TextAlignmentOptions.TopRight;
        SetSourceRect(capacityRight.rectTransform, 195, 45, 30, 16);

        RectTransform tabs = CreateSourceRectLayer(
            "Tabs",
            window.transform,
            windowWidth,
            windowHeight
        );
        List<RawImage> tabImages = new List<RawImage>();
        string[] defaultTabTexturePaths =
        {
            _fleetTabPreviewPath,
            PreviewTheme?.StrategyWindows?.Fleet?.Tabs?.Starfighters?.InactiveImagePath,
            PreviewTheme?.StrategyWindows?.Fleet?.Tabs?.Regiments?.InactiveImagePath,
            PreviewTheme?.StrategyWindows?.Fleet?.Tabs?.Officers?.InactiveImagePath,
        };
        for (int i = 0; i < 4; i++)
        {
            RawImage tabImage = CreateRawButton(
                $"{FleetWindowRenderData.OrderedTabs[i]}TabButtonImage",
                tabs,
                defaultTabTexturePaths[i]
            );
            SetSourceRect(tabImage.rectTransform, 100 + i * 30, 96, 30, 29);
            tabImages.Add(tabImage);
        }
        List<Button> tabButtons = CreateButtons(tabImages);
        List<RawImagePressVisual> tabPressVisuals = new List<RawImagePressVisual>();
        for (int i = 0; i < tabImages.Count; i++)
        {
            EnableRuntimeComponent(tabImages[i].gameObject.AddComponent<UIPointerGestureRelay>());
            tabPressVisuals.Add(tabImages[i].GetComponent<RawImagePressVisual>());
        }

        ScrollAreaView detailItemsScrollArea = CreateScrollAreaView(
            window.transform,
            "DetailItemsScrollArea",
            104,
            125,
            131,
            166,
            0,
            0,
            125,
            166,
            118,
            2,
            13,
            164,
            out RectTransform detailItemsContent
        );
        ConfigureVerticalContent(detailItemsContent);
        StrategyUnitCardView detailItemTemplate = CreateFleetDetailUnitCardTemplate(
            detailItemsContent
        );
        RectTransform detailItemsScrollPaddingTemplate = CreateChildLayer(
            "DetailItemsScrollPaddingTemplate",
            layoutTemplates
        );
        SetSourceRect(detailItemsScrollPaddingTemplate, 0, 0, 125, 10);

        AssignReference(view, "titleImage", title);
        AssignReference(view, "captionTextField", caption);
        AssignReference(view, "fleetListScrollArea", fleetListScrollArea);
        AssignReference(view, "fleetListRowTemplate", listRowTemplate);
        AssignReference(view, "detailBackgroundImage", detailBackground);
        AssignReference(view, "bannerImage", banner);
        AssignReference(view, "bannerEnrouteOverlayImage", bannerEnrouteOverlay);
        AssignReference(view, "bannerDamagedOverlayImage", bannerDamagedOverlay);
        AssignReference(view, "fleetNameTextField", fleetName);
        AssignReference(view, "renameInputField", renameInput);
        AssignReference(view, "capacityLeftTextField", capacityLeft);
        AssignReference(view, "capacityRightTextField", capacityRight);
        AssignReference(view, "tabsRoot", tabs);
        AssignReferenceArray(view, "tabImages", tabImages);
        AssignReferenceArray(view, "tabPressVisuals", tabPressVisuals);
        AssignReferenceArray(view, "tabButtons", tabButtons);
        AssignReference(view, "detailItemsScrollArea", detailItemsScrollArea);
        AssignReference(view, "detailItemsScrollPaddingTemplate", detailItemsScrollPaddingTemplate);
        AssignReference(view, "detailItemTemplate", detailItemTemplate);

        window.SetActive(true);
        GameObject saved = SaveGeneratedPrefabAsset(window, _fleetWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<FleetWindowView>();
    }

    /// <summary>
    /// Authors the Fleet window's reusable list-row template.
    /// </summary>
    /// <param name="parent">The fleet-list content transform.</param>
    /// <returns>The configured fleet-list row template.</returns>
    private static FleetListRowView CreateFleetListRowTemplate(Transform parent)
    {
        GameObject row = new GameObject("FleetListRowTemplate", typeof(RectTransform));
        row.transform.SetParent(parent, false);
        row.SetActive(false);
        FleetListRowView view = EnableRuntimeComponent(row.AddComponent<FleetListRowView>());
        SetSourceRect(row.GetComponent<RectTransform>(), 0, 0, 90, 52);

        RawImage hitArea = CreatePanelImage(
            "HitAreaImage",
            row.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        SetSourceRect(hitArea.rectTransform, 0, 0, 90, 52);
        GameObject treeConnectorObject = new GameObject(
            "TreeConnectorView",
            typeof(RectTransform),
            typeof(CanvasRenderer)
        );
        treeConnectorObject.transform.SetParent(row.transform, false);
        FleetTreeConnectorView treeConnector = EnableRuntimeComponent(
            treeConnectorObject.AddComponent<FleetTreeConnectorView>()
        );
        treeConnector.color = Color.white;
        treeConnector.raycastTarget = false;
        SetSourceRect(treeConnector.rectTransform, 0, 0, 90, 52);
        RawImage selection = CreateRawImage(
            "SelectionImage",
            row.transform,
            null,
            0,
            0,
            _fleetListSelectionWidth,
            _fleetListSelectionHeight
        );
        RawImage icon = CreateRawImage(
            "IconImage",
            row.transform,
            null,
            5,
            5,
            _fleetListIconWidth,
            _fleetListIconHeight
        );
        RawImage enrouteOverlay = CreateRawImage(
            "EnrouteOverlayImage",
            row.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetListEnrouteIconImagePath,
            5,
            5
        );
        SetSourceRect(enrouteOverlay.rectTransform, 5, 5, 66, 25);
        RawImage damagedOverlay = CreateRawImage(
            "DamagedOverlayImage",
            row.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetListDamagedIconImagePath,
            5,
            5
        );
        SetSourceRect(damagedOverlay.rectTransform, 5, 5, 66, 25);
        RawImage disabledHyperdriveBadge = CreateRawImage(
            "DisabledHyperdriveBadgeImage",
            row.transform,
            null,
            8,
            33
        );
        SetSourceRect(disabledHyperdriveBadge.rectTransform, 8, 33, 15, 11);
        RawImage starfighterBadge = CreateRawImage(
            "StarfighterBadgeImage",
            row.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetStarfightersBadgeImagePath,
            24,
            33
        );
        SetSourceRect(starfighterBadge.rectTransform, 24, 33, 15, 11);
        RawImage troopBadge = CreateRawImage(
            "TroopBadgeImage",
            row.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetTroopsBadgeImagePath,
            40,
            33
        );
        SetSourceRect(troopBadge.rectTransform, 40, 33, 15, 11);
        RawImage personnelBadge = CreateRawImage(
            "PersonnelBadgeImage",
            row.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetPersonnelBadgeImagePath,
            56,
            33
        );
        SetSourceRect(personnelBadge.rectTransform, 56, 33, 15, 11);
        TextMeshProUGUI nameText = CreateTextLabel("NameTextField", row.transform);
        nameText.text = "Fleet";
        nameText.color = Color.white;
        nameText.fontSize = 11;
        nameText.alignment = TextAlignmentOptions.TopLeft;
        nameText.textWrappingMode = TextWrappingModes.NoWrap;
        nameText.overflowMode = TextOverflowModes.Ellipsis;
        SetSourceRect(nameText.rectTransform, 7, 5, 78, 14);

        AssignReference(view, "hitAreaImage", hitArea);
        AssignReference(view, "treeConnectorView", treeConnector);
        AssignReference(view, "iconImage", icon);
        AssignReference(view, "enrouteOverlayImage", enrouteOverlay);
        AssignReference(view, "damagedOverlayImage", damagedOverlay);
        AssignReference(view, "disabledHyperdriveBadgeImage", disabledHyperdriveBadge);
        AssignReference(view, "starfighterBadgeImage", starfighterBadge);
        AssignReference(view, "troopBadgeImage", troopBadge);
        AssignReference(view, "personnelBadgeImage", personnelBadge);
        AssignReference(view, "nameTextField", nameText);
        AssignReference(view, "selectionImage", selection);
        AddTemplateLayoutElement(row.GetComponent<RectTransform>());
        row.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors the Fleet detail panel's reusable unit-card template.
    /// </summary>
    /// <param name="parent">The detail-card container transform.</param>
    /// <returns>The configured unit-card template.</returns>
    private static StrategyUnitCardView CreateFleetDetailUnitCardTemplate(Transform parent)
    {
        GameObject item = new GameObject(
            "FleetDetailItemTemplate",
            typeof(RectTransform),
            typeof(UIPointerGestureRelay),
            typeof(StrategyUnitCardView)
        );
        item.transform.SetParent(parent, false);
        StrategyUnitCardView view = EnableRuntimeComponent(
            item.GetComponent<StrategyUnitCardView>()
        );
        SetSourceRect(item.GetComponent<RectTransform>(), 0, 3, 125, 50);

        RawImage hitArea = CreatePanelImage(
            "HitAreaImage",
            item.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        hitArea.raycastTarget = true;
        hitArea.canvasRenderer.cullTransparentMesh = false;
        SetSourceRect(hitArea.rectTransform, 0, 0, 125, 50);
        RawImage background = CreateRawImage("BackgroundImage", item.transform, null, 25, 5);
        SetSourceRect(background.rectTransform, 25, 5, 61, 25);
        RawImage entity = CreateRawImage("EntityImage", item.transform, null, 25, 5);
        SetSourceRect(entity.rectTransform, 25, 5, 61, 25);
        RawImage statsOverlay = CreateRawImage("StatsOverlayImage", item.transform, null, 25, 5);
        SetSourceRect(statsOverlay.rectTransform, 25, 5, 61, 25);
        RawImage enrouteOverlay = CreateRawImage(
            "EnrouteOverlayImage",
            item.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetListEnrouteIconImagePath,
            25,
            5
        );
        SetSourceRect(enrouteOverlay.rectTransform, 25, 5, 61, 25);
        RawImage damagedOverlay = CreateRawImage(
            "DamagedOverlayImage",
            item.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetListDamagedIconImagePath,
            25,
            5
        );
        SetSourceRect(damagedOverlay.rectTransform, 25, 5, 61, 25);
        RawImage capturedOverlay = CreateRawImage(
            "CapturedOverlayImage",
            item.transform,
            null,
            25,
            5
        );
        SetSourceRect(capturedOverlay.rectTransform, 25, 5, 61, 25);
        RawImage disabledHyperdriveBadge = CreateRawImage(
            "DisabledHyperdriveBadgeImage",
            item.transform,
            null,
            9,
            23
        );
        SetSourceRect(disabledHyperdriveBadge.rectTransform, 9, 23, 15, 11);
        RawImage starfighterBadge = CreateRawImage(
            "StarfighterBadgeImage",
            item.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetStarfightersBadgeImagePath,
            23,
            23
        );
        SetSourceRect(starfighterBadge.rectTransform, 23, 23, 15, 11);
        RawImage troopBadge = CreateRawImage(
            "TroopBadgeImage",
            item.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetTroopsBadgeImagePath,
            39,
            23
        );
        SetSourceRect(troopBadge.rectTransform, 39, 23, 15, 11);
        RawImage personnelBadge = CreateRawImage(
            "PersonnelBadgeImage",
            item.transform,
            PreviewTheme?.PlanetOverlayTheme?.UnitTileIcons?.FleetPersonnelBadgeImagePath,
            55,
            23
        );
        SetSourceRect(personnelBadge.rectTransform, 55, 23, 15, 11);
        RawImage selection = CreateRawImage(
            "SelectionImage",
            item.transform,
            null,
            2,
            0,
            _fleetDetailSelectionWidth,
            _fleetDetailSelectionHeight
        );
        TextMeshProUGUI nameText = CreateTextLabel("NameTextField", item.transform);
        nameText.text = "Capital Ship";
        nameText.color = Color.white;
        nameText.fontSize = 10;
        nameText.alignment = TextAlignmentOptions.Top;
        SetSourceRect(nameText.rectTransform, 2, 38, 116, 15);

        TextMeshProUGUI personnelNameText = CreateTextLabel(
            "PersonnelNameTextTemplate",
            item.transform
        );
        personnelNameText.text = "Personnel";
        personnelNameText.color = Color.white;
        personnelNameText.fontSize = 10;
        personnelNameText.alignment = TextAlignmentOptions.Top;
        SetSourceRect(personnelNameText.rectTransform, -2, 38, 116, 15);
        personnelNameText.gameObject.SetActive(false);

        AssignUnitCardReferences(
            view,
            hitArea,
            background,
            enrouteOverlay,
            damagedOverlay,
            entity,
            statsOverlay,
            capturedOverlay,
            selection,
            starfighterBadge,
            troopBadge,
            personnelBadge,
            nameText,
            personnelNameText,
            disabledHyperdriveBadge
        );
        AddTemplateLayoutElement(item.GetComponent<RectTransform>());
        item.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors the Missions window prefab.
    /// </summary>
    /// <returns>The generated Missions window view.</returns>
    private static MissionsWindowView BuildMissionsWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_missionsWindowPrefabPath));
        MissionParticipantRowView participantRowPrefab = BuildMissionsParticipantRowPrefab();
        const int windowWidth = _planetWindowWidth;
        const int windowHeight = _planetWindowHeight;
        const int detailX = 108;
        const int detailWidth = 117;

        GameObject window = new GameObject(
            "MissionsWindow",
            typeof(RectTransform),
            typeof(UIWindow),
            typeof(MissionsWindowView)
        );
        MissionsWindowView view = EnableRuntimeComponent(window.GetComponent<MissionsWindowView>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, windowWidth, windowHeight);

        RawImage background = CreateRawImage(
            "BackgroundImage",
            window.transform,
            _missionsWindowBackgroundPreviewPath,
            0,
            0,
            windowWidth,
            windowHeight
        );
        background.GetComponent<ContentTextureBinding>().SetWindowBackground("Missions");
        background.raycastTarget = true;

        (RawImage title, TextMeshProUGUI caption) = CreatePlanetWindowHeader(
            window.GetComponent<UIWindow>(),
            windowWidth,
            windowHeight
        );

        ScrollAreaView missionListScrollArea = CreateScrollAreaView(
            window.transform,
            "MissionListScrollArea",
            5,
            22,
            95,
            276,
            0,
            0,
            95,
            276,
            81,
            2,
            13,
            274,
            out RectTransform missionListContent
        );
        ConfigureVerticalContent(missionListContent);
        MissionListRowView listRowTemplate = CreateMissionListRowTemplate(missionListContent);

        RectTransform layoutTemplates = CreateChildLayer("LayoutTemplates", window.transform);
        layoutTemplates.gameObject.SetActive(false);
        RectTransform missionListContentPaddingTemplate = CreateChildLayer(
            "MissionListContentPaddingTemplate",
            layoutTemplates
        );
        SetSourceRect(missionListContentPaddingTemplate, 0, 0, 95, 5);

        TextMeshProUGUI targetTitle = CreateTextLabel("TargetTitleTextField", window.transform);
        targetTitle.text = "Target";
        targetTitle.color = Color.white;
        targetTitle.fontSize = 13;
        targetTitle.alignment = TextAlignmentOptions.Top;
        SetSourceRect(targetTitle.rectTransform, detailX, 24, detailWidth, 16);

        RawImage targetImage = CreateRawImage(
            "TargetImage",
            window.transform,
            null,
            detailX,
            37,
            detailWidth,
            50
        );

        TextMeshProUGUI targetName = CreateTextLabel("TargetNameTextField", window.transform);
        targetName.text = "Corellia";
        targetName.color = Color.white;
        targetName.fontSize = 13;
        targetName.alignment = TextAlignmentOptions.Top;
        targetName.overflowMode = TextOverflowModes.Ellipsis;
        SetSourceRect(targetName.rectTransform, detailX, 91, detailWidth, 18);

        RectTransform tabs = CreateSourceRectLayer(
            "Tabs",
            window.transform,
            windowWidth,
            windowHeight
        );
        List<RawImage> tabImages = new List<RawImage>();
        for (int i = 0; i < MissionsWindowRenderData.TabCount; i++)
        {
            RawImage tab = CreateRawButton(
                $"{MissionsWindowRenderData.OrderedRoles[i]}TabButtonImage",
                tabs,
                null
            );
            SetSourceRect(tab.rectTransform, 105 + i * 61, 127, 61, 16);
            tabImages.Add(tab);
        }
        List<Button> tabButtons = CreateButtons(tabImages);
        List<RawImagePressVisual> tabPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < tabImages.Count; index++)
            tabPressVisuals.Add(tabImages[index].GetComponent<RawImagePressVisual>());

        ScrollAreaView participantsScrollArea = CreateScrollAreaView(
            window.transform,
            "ParticipantsScrollArea",
            detailX,
            146,
            detailWidth,
            146,
            0,
            0,
            116,
            146,
            104,
            0,
            13,
            146,
            out RectTransform participantsContent
        );
        ConfigureVerticalContent(participantsContent);
        MissionParticipantRowView participantTemplate = InstantiateMissionParticipantRowTemplate(
            participantRowPrefab,
            participantsContent,
            "ParticipantRowTemplate"
        );

        AssignReference(view, "titleImage", title);
        AssignReference(view, "captionTextField", caption);
        AssignReference(view, "missionListScrollArea", missionListScrollArea);
        AssignReference(view, "missionListRowTemplate", listRowTemplate);
        AssignReference(
            view,
            "missionListContentPaddingTemplate",
            missionListContentPaddingTemplate
        );
        AssignReference(view, "targetTitleTextField", targetTitle);
        AssignReference(view, "targetImage", targetImage);
        AssignReference(view, "targetNameTextField", targetName);
        AssignReference(view, "tabsRoot", tabs);
        AssignReferenceArray(view, "tabImages", tabImages);
        AssignReferenceArray(view, "tabPressVisuals", tabPressVisuals);
        AssignReferenceArray(view, "tabButtons", tabButtons);
        AssignReference(view, "participantsScrollArea", participantsScrollArea);
        AssignReference(view, "participantRowTemplate", participantTemplate);

        GameObject saved = SaveGeneratedPrefabAsset(window, _missionsWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<MissionsWindowView>();
    }

    /// <summary>
    /// Authors the Mission Create window prefab.
    /// </summary>
    /// <returns>The generated Mission Create window view.</returns>
    private static MissionCreateWindowView BuildMissionCreateWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_missionCreateWindowPrefabPath));
        MissionParticipantRowView participantRowPrefab = BuildMissionCreateParticipantRowPrefab();
        const int windowWidth = 259;
        const int windowHeight = 355;

        GameObject window = new GameObject(
            "MissionCreateWindow",
            typeof(RectTransform),
            typeof(UIWindow)
        );
        window.SetActive(false);
        UIWindow windowShell = window.GetComponent<UIWindow>();
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, windowWidth, windowHeight);

        RawImage background = CreateRawImage(
            "BackgroundImage",
            window.transform,
            _missionCreateMissionBackgroundPreviewPath,
            0,
            0,
            windowWidth,
            windowHeight
        );
        background.GetComponent<ContentTextureBinding>().SetWindowBackground("CreateMission");
        RawImage personnelBackground = CreateRawImage(
            "PersonnelBackgroundImage",
            window.transform,
            _missionCreatePersonnelBackgroundPreviewPath,
            0,
            0,
            windowWidth,
            windowHeight
        );
        personnelBackground
            .GetComponent<ContentTextureBinding>()
            .SetWindowBackground(MissionCreateWindowView.PersonnelBackgroundID);
        personnelBackground.raycastTarget = true;
        personnelBackground.gameObject.SetActive(false);
        const int titleWidth = 240;
        const int titleHeight = 17;
        background.raycastTarget = true;

        List<RawImage> titleImages = new List<RawImage>
        {
            CreateRawImage(
                "LeftTitleImage",
                window.transform,
                PreviewTheme?.StrategyWindows?.MissionCreate?.TitleImagePath,
                2,
                2
            ),
            CreateRawImage(
                "RightTitleImage",
                window.transform,
                PreviewTheme?.StrategyWindows?.MissionCreate?.TitleImagePath,
                windowWidth - titleWidth - 2,
                2
            ),
        };
        for (int i = 0; i < titleImages.Count; i++)
        {
            titleImages[i].raycastTarget = true;
            ConfigureWindowDragHandle(titleImages[i].gameObject, windowShell);
        }

        for (int i = 0; i < titleImages.Count; i++)
            SetSourceRect(
                titleImages[i].rectTransform,
                i == 0 ? 2 : windowWidth - titleWidth - 2,
                2,
                titleWidth,
                titleHeight
            );

        TextMeshProUGUI title = CreateTextLabel("TitleTextField", window.transform);
        title.text = "Create Mission";
        title.color = Color.black;
        title.fontSize = 12;
        title.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(title.rectTransform, 4, 4, 160, 16);

        RectTransform buttons = CreateSourceRectLayer(
            "Buttons",
            window.transform,
            windowWidth,
            windowHeight
        );
        List<RawImage> buttonImages = new List<RawImage>
        {
            CreateRawImage(
                "CloseButtonImage",
                buttons,
                _windowClosePreviewPath,
                windowWidth - 17,
                3,
                _windowChromeButtonWidth,
                _windowChromeButtonHeight
            ),
        };
        int[] buttonActions = { StrategyWindowButtonActions.CloseWindow };
        ConfigureWindowButtons(window.GetComponent<UIWindow>(), buttonImages, buttonActions);

        RectTransform tabs = CreateSourceRectLayer(
            "Tabs",
            window.transform,
            windowWidth,
            windowHeight
        );
        List<RawImage> tabImages = new List<RawImage>();
        RawImage firstTab = CreateRawButton(
            "MissionTabButtonImage",
            tabs,
            PreviewTheme?.StrategyWindows?.MissionCreate?.MissionTab?.InactiveImagePath
        );
        SetSourceRect(firstTab.rectTransform, 8, 20, 116, 33);
        Button firstTabButton = CreateButton(firstTab);
        tabImages.Add(firstTab);
        RawImage secondTab = CreateRawButton(
            "PersonnelTabButtonImage",
            tabs,
            PreviewTheme?.StrategyWindows?.MissionCreate?.PersonnelTab?.InactiveImagePath
        );
        SetSourceRect(secondTab.rectTransform, 136, 20, 116, 33);
        Button secondTabButton = CreateButton(secondTab);
        tabImages.Add(secondTab);
        List<Button> tabButtons = new List<Button> { firstTabButton, secondTabButton };
        List<RawImagePressVisual> tabPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < tabImages.Count; index++)
            tabPressVisuals.Add(tabImages[index].GetComponent<RawImagePressVisual>());

        RawImage infoButton = CreateRawImage(
            "InfoButtonImage",
            window.transform,
            _constructionInfoButtonPreviewPath,
            33,
            320,
            _constructionActionButtonWidth,
            _constructionActionButtonHeight
        );
        Button infoButtonComponent = CreateButton(infoButton);
        infoButton
            .GetComponent<RawImagePressVisual>()
            .SetTextures(
                LoadTexture(_constructionInfoButtonPreviewPath),
                LoadTexture(_constructionInfoButtonDownPreviewPath)
            );
        SetPressedBindingAddress(infoButton, _constructionInfoButtonDownPreviewPath);
        RawImage okButton = CreateRawImage(
            "OkButtonImage",
            window.transform,
            _constructionOkButtonPreviewPath,
            102,
            320,
            _constructionActionButtonWidth,
            _constructionActionButtonHeight
        );
        Button okButtonComponent = CreateButton(okButton);
        okButtonComponent.interactable = false;
        RawImagePressVisual okButtonPressVisual = okButton.GetComponent<RawImagePressVisual>();
        okButtonPressVisual.SetTextures(
            LoadTexture(_constructionOkButtonDisabledPreviewPath),
            null
        );
        SetPressedBindingAddress(okButton, _constructionOkButtonDownPreviewPath);
        RawImage cancelButton = CreateRawImage(
            "CancelButtonImage",
            window.transform,
            _constructionCancelButtonPreviewPath,
            170,
            320,
            _constructionActionButtonWidth,
            _constructionActionButtonHeight
        );
        Button cancelButtonComponent = CreateButton(cancelButton);
        cancelButton
            .GetComponent<RawImagePressVisual>()
            .SetTextures(
                LoadTexture(_constructionCancelButtonPreviewPath),
                LoadTexture(_constructionCancelButtonDownPreviewPath)
            );
        SetPressedBindingAddress(cancelButton, _constructionCancelButtonDownPreviewPath);

        RectTransform missionSelection = CreateChildLayer("MissionSelection", window.transform);
        SetSourceRect(missionSelection, 0, 0, 259, 355);
        RawImage dropdownButton = CreateRawImage(
            "DropdownButtonImage",
            missionSelection,
            _constructionOpenButtonPreviewPath,
            101,
            167,
            _constructionDropdownButtonWidth,
            _constructionDropdownButtonHeight
        );
        Button dropdownButtonComponent = CreateButton(dropdownButton);
        RawImagePressVisual dropdownButtonPressVisual =
            dropdownButton.GetComponent<RawImagePressVisual>();
        dropdownButtonPressVisual.SetTextures(
            LoadTexture(_constructionOpenButtonPreviewPath),
            LoadTexture(_constructionOpenButtonDownPreviewPath)
        );
        SetPressedBindingAddress(dropdownButton, _constructionOpenButtonDownPreviewPath);
        TextMeshProUGUI targetLabel = CreateTextLabel("TargetLabelTextField", missionSelection);
        targetLabel.text = "Target";
        targetLabel.color = Color.white;
        targetLabel.fontSize = 13;
        targetLabel.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(targetLabel.rectTransform, 36, 197, 80, 16);
        RawImage selectedMission = CreateRawImage(
            "SelectedMissionImage",
            missionSelection,
            null,
            70,
            86
        );
        SetSourceRect(selectedMission.rectTransform, 70, 86, 130, 65);
        TextMeshProUGUI selectedMissionName = CreateTextLabel(
            "SelectedMissionNameTextField",
            missionSelection
        );
        selectedMissionName.text = "Espionage";
        selectedMissionName.color = Color.white;
        selectedMissionName.fontSize = 13;
        selectedMissionName.alignment = TextAlignmentOptions.Top;
        SetSourceRect(selectedMissionName.rectTransform, 60, 64, 150, 16);
        MissionOddsOverlayView selectedMissionOddsOverlay = CreateMissionOddsOverlay(
            selectedMission.rectTransform,
            selectedMissionName
        );
        UICheckboxView missionOddsCheckbox = CreateCheckbox(
            missionSelection,
            "MissionOddsCheckbox",
            "Show mission odds",
            80,
            185,
            130,
            16,
            true
        );
        RawImage targetPreview = CreateRawImage(
            "TargetPreviewImage",
            missionSelection,
            _planetPreviewPath,
            51,
            211
        );
        SetSourceRect(targetPreview.rectTransform, 51, 211, 165, 79);
        TextMeshProUGUI targetPreviewName = CreateTextLabel(
            "TargetPreviewNameTextField",
            missionSelection
        );
        targetPreviewName.text = "Corellia";
        targetPreviewName.color = Color.white;
        targetPreviewName.fontSize = 13;
        targetPreviewName.alignment = TextAlignmentOptions.Top;
        SetSourceRect(targetPreviewName.rectTransform, 50, 296, 166, 16);

        RectTransform dropdown = CreateChildLayer("Dropdown", missionSelection);
        SetSourceRect(dropdown, 36, 176, 197, 114);
        Image dropdownFill = CreateImage("DropdownFrameFillImage", dropdown);
        dropdownFill.color = new Color32(12, 15, 18, 255);
        UILayout.SetStretch(dropdownFill.rectTransform);
        dropdownFill.rectTransform.offsetMin = Vector2.one;
        dropdownFill.rectTransform.offsetMax = -Vector2.one;
        Image dropdownTop = CreateImage("DropdownFrameTopImage", dropdown);
        dropdownTop.color = Color.white;
        UILayout.SetTopStretchRect(dropdownTop.rectTransform, 0, 0, 0, 1);
        Image dropdownBottom = CreateImage("DropdownFrameBottomImage", dropdown);
        dropdownBottom.color = Color.white;
        UILayout.SetBottomStretchRect(dropdownBottom.rectTransform, 0, 0, 0, 1);
        Image dropdownLeft = CreateImage("DropdownFrameLeftImage", dropdown);
        dropdownLeft.color = Color.white;
        UILayout.SetLeftStretchRect(dropdownLeft.rectTransform, 0, 0, 0, 1);
        Image dropdownRight = CreateImage("DropdownFrameRightImage", dropdown);
        dropdownRight.color = Color.white;
        UILayout.SetRightStretchRect(dropdownRight.rectTransform, 0, 0, 0, 1);

        string[] dropdownBackgroundNames =
        {
            "TopDropdownBackgroundImage",
            "BottomDropdownBackgroundImage",
        };
        for (int i = 0; i < 2; i++)
        {
            RawImage dropdownBackground = CreateRawImage(
                dropdownBackgroundNames[i],
                dropdown,
                _constructionDropdownBackgroundPreviewPath,
                0,
                i * 61
            );
            RectTransform panel = dropdownBackground.rectTransform;
            const float split = 53f / 114f;
            panel.anchorMin = new Vector2(0, i == 0 ? split : 0);
            panel.anchorMax = new Vector2(1, i == 0 ? 1 : split);
            panel.offsetMin = panel.offsetMax = Vector2.zero;
        }

        ScrollAreaView dropdownScrollArea = CreateScrollAreaView(
            dropdown,
            "DropdownScrollArea",
            0,
            0,
            198,
            114,
            0,
            0,
            197,
            114,
            185,
            0,
            13,
            114,
            out RectTransform dropdownContent
        );
        ConfigureVerticalContent(dropdownContent);
        RectTransform personnel = CreateChildLayer("Personnel", window.transform);
        SetSourceRect(personnel, 0, 0, 259, 355);
        RawImage agentsHeader = CreateRawImage(
            "AgentsHeaderImage",
            personnel,
            PreviewTheme?.StrategyWindows?.MissionCreate?.AgentsHeaderImagePath,
            8,
            65,
            _missionCreateHeaderWidth,
            _missionCreateHeaderHeight
        );
        RawImage decoysHeader = CreateRawImage(
            "DecoysHeaderImage",
            personnel,
            PreviewTheme?.StrategyWindows?.MissionCreate?.DecoysHeaderImagePath,
            136,
            65,
            _missionCreateHeaderWidth,
            _missionCreateHeaderHeight
        );
        RawImage moveRight = CreateRawImage(
            "MoveRightButtonImage",
            personnel,
            _missionCreateMoveRightButtonPreviewPath,
            120,
            136,
            _missionCreateMoveButtonWidth,
            _missionCreateMoveButtonHeight
        );
        Button moveRightButton = CreateButton(moveRight);
        moveRight
            .GetComponent<RawImagePressVisual>()
            .SetTextures(
                LoadTexture(_missionCreateMoveRightButtonPreviewPath),
                LoadTexture(_missionCreateMoveRightButtonDownPreviewPath)
            );
        SetPressedBindingAddress(moveRight, _missionCreateMoveRightButtonDownPreviewPath);
        RawImage moveLeft = CreateRawImage(
            "MoveLeftButtonImage",
            personnel,
            _missionCreateMoveLeftButtonPreviewPath,
            120,
            221,
            _missionCreateMoveButtonWidth,
            _missionCreateMoveButtonHeight
        );
        Button moveLeftButton = CreateButton(moveLeft);
        moveLeft
            .GetComponent<RawImagePressVisual>()
            .SetTextures(
                LoadTexture(_missionCreateMoveLeftButtonPreviewPath),
                LoadTexture(_missionCreateMoveLeftButtonDownPreviewPath)
            );
        SetPressedBindingAddress(moveLeft, _missionCreateMoveLeftButtonDownPreviewPath);

        ScrollAreaView agentsScrollArea = CreateScrollAreaView(
            personnel,
            "AgentsScrollArea",
            9,
            93,
            108,
            214,
            0,
            0,
            107,
            214,
            95,
            0,
            13,
            214,
            out RectTransform agentsContent
        );
        ConfigureVerticalContent(agentsContent);
        RectTransform missionCreateLayoutTemplates = CreateChildLayer(
            "LayoutTemplates",
            window.transform
        );
        missionCreateLayoutTemplates.gameObject.SetActive(false);
        StrategyDropdownItemView dropdownItemRowTemplate = CreateStrategyDropdownItemTemplate(
            missionCreateLayoutTemplates,
            "DropdownItemRowTemplate",
            new RectInt(0, 0, 197, 110),
            new RectInt(2, 25, 197, 85),
            new RectInt(3, 3, 190, 16),
            null,
            "Espionage",
            13,
            TextAlignmentOptions.Top,
            false,
            true
        );
        RectTransform dropdownContentPaddingTemplate = CreateChildLayer(
            "DropdownContentPaddingTemplate",
            missionCreateLayoutTemplates
        );
        SetSourceRect(dropdownContentPaddingTemplate, 0, 0, 197, 5);
        MissionParticipantRowView agentTemplate = InstantiateMissionParticipantRowTemplate(
            participantRowPrefab,
            agentsContent,
            "AgentRowTemplate"
        );

        ScrollAreaView decoysScrollArea = CreateScrollAreaView(
            personnel,
            "DecoysScrollArea",
            137,
            93,
            108,
            214,
            0,
            0,
            107,
            214,
            95,
            0,
            13,
            214,
            out RectTransform decoysContent
        );
        ConfigureVerticalContent(decoysContent);
        MissionParticipantRowView decoyTemplate = InstantiateMissionParticipantRowTemplate(
            participantRowPrefab,
            decoysContent,
            "DecoyRowTemplate"
        );

        MissionCreateWindowView view = EnableRuntimeComponent(
            window.AddComponent<MissionCreateWindowView>()
        );
        AssignReference(view, "closeButtonImage", buttonImages[0]);
        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "personnelBackgroundImage", personnelBackground);
        AssignReference(view, "titleTextField", title);
        AssignReferenceArray(view, "titleImages", titleImages);
        AssignReferenceArray(view, "tabImages", tabImages);
        AssignReferenceArray(view, "tabPressVisuals", tabPressVisuals);
        AssignReferenceArray(view, "tabButtons", tabButtons);
        AssignReference(view, "infoButton", infoButtonComponent);
        AssignReference(view, "okButton", okButtonComponent);
        AssignReference(view, "okButtonPressVisual", okButtonPressVisual);
        AssignReference(view, "cancelButton", cancelButtonComponent);
        AssignReference(view, "missionSelectionRoot", missionSelection);
        AssignReference(view, "dropdownButtonImage", dropdownButton);
        AssignReference(view, "dropdownButtonPressVisual", dropdownButtonPressVisual);
        AssignReference(view, "dropdownButton", dropdownButtonComponent);
        AssignReference(view, "selectedMissionImage", selectedMission);
        AssignReference(view, "selectedMissionNameTextField", selectedMissionName);
        AssignReference(view, "selectedMissionOddsOverlay", selectedMissionOddsOverlay);
        AssignReference(view, "missionOddsCheckbox", missionOddsCheckbox);
        AssignReference(view, "targetLabelTextField", targetLabel);
        AssignReference(view, "targetPreviewImage", targetPreview);
        AssignReference(view, "targetPreviewNameTextField", targetPreviewName);
        AssignReference(view, "dropdownRoot", dropdown);
        AssignReference(view, "dropdownScrollArea", dropdownScrollArea);
        AssignReference(view, "dropdownItemRowTemplate", dropdownItemRowTemplate);
        AssignReference(view, "dropdownContentPaddingTemplate", dropdownContentPaddingTemplate);
        AssignReference(view, "personnelRoot", personnel);
        AssignReference(view, "agentsHeaderImage", agentsHeader);
        AssignReference(view, "decoysHeaderImage", decoysHeader);
        AssignReference(view, "moveRightButton", moveRightButton);
        AssignReference(view, "moveLeftButton", moveLeftButton);
        AssignReference(view, "agentsScrollArea", agentsScrollArea);
        AssignReference(view, "agentRowTemplate", agentTemplate);
        AssignReference(view, "decoysScrollArea", decoysScrollArea);
        AssignReference(view, "decoyRowTemplate", decoyTemplate);
        AssignReference(
            view,
            "dropdownButtonUpTexture",
            LoadTexture(_constructionOpenButtonPreviewPath)
        );
        AssignReference(
            view,
            "dropdownButtonDownTexture",
            LoadTexture(_constructionOpenButtonDownPreviewPath)
        );
        AssignReference(view, "okButtonUpTexture", LoadTexture(_constructionOkButtonPreviewPath));
        AssignReference(
            view,
            "okButtonDownTexture",
            LoadTexture(_constructionOkButtonDownPreviewPath)
        );
        AssignReference(
            view,
            "okButtonDisabledTexture",
            LoadTexture(_constructionOkButtonDisabledPreviewPath)
        );

        dropdown.gameObject.SetActive(false);
        personnel.gameObject.SetActive(false);
        view.enabled = true;
        window.SetActive(true);
        GameObject saved = SaveGeneratedPrefabAsset(window, _missionCreateWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<MissionCreateWindowView>();
    }

    /// <summary>
    /// Authors a compact dark checkbox using the shared context-menu check artwork.
    /// </summary>
    /// <param name="parent">The checkbox parent.</param>
    /// <param name="name">The checkbox object name.</param>
    /// <param name="label">The displayed checkbox label.</param>
    /// <param name="x">The source-space left position.</param>
    /// <param name="y">The source-space top position.</param>
    /// <param name="width">The source-space width.</param>
    /// <param name="height">The source-space height.</param>
    /// <param name="isChecked">Whether the checkbox starts checked.</param>
    /// <returns>The configured checkbox view.</returns>
    private static UICheckboxView CreateCheckbox(
        Transform parent,
        string name,
        string label,
        int x,
        int y,
        int width,
        int height,
        bool isChecked
    )
    {
        GameObject root = new GameObject(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Toggle),
            typeof(UICheckboxView)
        );
        root.transform.SetParent(parent, false);
        SetSourceRect(root.GetComponent<RectTransform>(), x, y, width, height);

        Image background = root.GetComponent<Image>();
        background.color = Color.clear;
        background.raycastTarget = true;
        background.canvasRenderer.cullTransparentMesh = false;

        RawImage frame = CreateRawImage(
            "CheckboxFrameImage",
            root.transform,
            _checkboxFramePreviewPath,
            2,
            1,
            14,
            14
        );
        frame.raycastTarget = false;

        RectTransform checkMarkClip = CreateChildLayer("CheckMarkClip", root.transform);
        SetSourceRect(checkMarkClip, 3, 2, 12, 12);
        checkMarkClip.gameObject.AddComponent<RectMask2D>();
        RawImage checkMark = CreateRawImage(
            "CheckMark",
            checkMarkClip,
            _contextMenuCheckMarkPreviewPath,
            -1,
            1,
            14,
            14
        );
        checkMark.raycastTarget = false;

        TextMeshProUGUI labelField = CreateTextLabel("LabelTextField", root.transform);
        labelField.text = label;
        labelField.color = new Color32(225, 235, 240, 255);
        labelField.fontSize = 9;
        labelField.alignment = TextAlignmentOptions.MidlineLeft;
        labelField.raycastTarget = false;
        SetSourceRect(labelField.rectTransform, 21, 0, width - 23, height);

        Toggle toggle = root.GetComponent<Toggle>();
        toggle.targetGraphic = background;
        toggle.graphic = null;
        toggle.transition = Selectable.Transition.None;
        toggle.isOn = isChecked;

        UICheckboxView view = EnableRuntimeComponent(root.GetComponent<UICheckboxView>());
        AssignReference(view, "toggle", toggle);
        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "frameImage", frame);
        AssignReference(view, "checkMarkImage", checkMark);
        AssignReference(view, "checkMarkRoot", checkMarkClip);
        AssignReference(view, "labelTextField", labelField);
        checkMarkClip.gameObject.SetActive(isChecked);
        return view;
    }

    /// <summary>
    /// Authors a reusable mission-odds overlay inside a mission icon.
    /// </summary>
    /// <param name="iconRoot">The mission icon receiving the overlay.</param>
    /// <param name="textStyleSource">The authored text component supplying the UI font.</param>
    /// <returns>The configured overlay view.</returns>
    private static MissionOddsOverlayView CreateMissionOddsOverlay(
        RectTransform iconRoot,
        TextMeshProUGUI textStyleSource
    )
    {
        GameObject overlayObject = new GameObject(
            "MissionOddsOverlay",
            typeof(RectTransform),
            typeof(Image),
            typeof(MissionOddsOverlayView)
        );
        RectTransform overlayRect = overlayObject.GetComponent<RectTransform>();
        overlayRect.SetParent(iconRoot, false);
        overlayRect.anchorMin = new Vector2(0, 1);
        overlayRect.anchorMax = new Vector2(1, 1);
        overlayRect.pivot = new Vector2(0.5f, 1);
        overlayRect.anchoredPosition = Vector2.zero;
        overlayRect.sizeDelta = new Vector2(0, 24);

        Image backdrop = overlayObject.GetComponent<Image>();
        backdrop.color = new Color32(0, 0, 0, 205);
        backdrop.raycastTarget = false;

        TextMeshProUGUI foilText = CreateMissionOddsTextField(
            "FoilOddsTextField",
            overlayRect,
            textStyleSource,
            new Vector2(0, 0),
            new Vector2(0.5f, 1),
            new Color32(255, 105, 85, 255)
        );
        TextMeshProUGUI overallSuccessText = CreateMissionOddsTextField(
            "OverallSuccessOddsTextField",
            overlayRect,
            textStyleSource,
            new Vector2(0.5f, 0),
            new Vector2(1, 1),
            new Color32(90, 255, 125, 255)
        );

        MissionOddsOverlayView overlay = EnableRuntimeComponent(
            overlayObject.GetComponent<MissionOddsOverlayView>()
        );
        AssignReference(overlay, "foilTextField", foilText);
        AssignReference(overlay, "overallSuccessTextField", overallSuccessText);
        overlayRect.SetAsLastSibling();
        overlayObject.SetActive(false);
        return overlay;
    }

    /// <summary>
    /// Authors one half of the mission-odds overlay using the mission label's font styling.
    /// </summary>
    /// <param name="objectName">The generated child object name.</param>
    /// <param name="parent">The overlay half receiving the text field.</param>
    /// <param name="styleSource">The authored label supplying the font material.</param>
    /// <param name="anchorMin">The lower normalized anchor.</param>
    /// <param name="anchorMax">The upper normalized anchor.</param>
    /// <param name="color">The semantic probability color.</param>
    /// <returns>The configured odds text field.</returns>
    private static TextMeshProUGUI CreateMissionOddsTextField(
        string objectName,
        RectTransform parent,
        TextMeshProUGUI styleSource,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Color32 color
    )
    {
        TextMeshProUGUI textField = CreateTextLabel(objectName, parent);
        RectTransform rect = textField.rectTransform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(-2, -2);

        textField.font = styleSource.font;
        textField.fontSharedMaterial = styleSource.fontSharedMaterial;
        textField.color = color;
        textField.alignment = TextAlignmentOptions.Center;
        textField.fontStyle = FontStyles.Bold;
        textField.enableAutoSizing = true;
        textField.fontSizeMin = 5;
        textField.fontSizeMax = 10;
        textField.textWrappingMode = TextWrappingModes.NoWrap;
        textField.overflowMode = TextOverflowModes.Overflow;
        textField.raycastTarget = false;
        return textField;
    }

    /// <summary>
    /// Authors the Missions window's reusable list-row template.
    /// </summary>
    /// <param name="parent">The mission-list content transform.</param>
    /// <returns>The configured mission-list row template.</returns>
    private static MissionListRowView CreateMissionListRowTemplate(Transform parent)
    {
        GameObject row = new GameObject(
            "MissionListRowTemplate",
            typeof(RectTransform),
            typeof(UIPointerGestureRelay),
            typeof(MissionListRowView)
        );
        row.transform.SetParent(parent, false);
        MissionListRowView view = EnableRuntimeComponent(row.GetComponent<MissionListRowView>());
        UIPointerGestureRelay pointerGestures = EnableRuntimeComponent(
            row.GetComponent<UIPointerGestureRelay>()
        );
        SetSourceRect(row.GetComponent<RectTransform>(), 0, 2, 95, 50);

        RawImage hitArea = CreatePanelImage(
            "HitAreaImage",
            row.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        SetSourceRect(hitArea.rectTransform, 0, 0, 95, 50);
        RawImage icon = CreateRawImage("IconImage", row.transform, null, 0, 0);
        SetSourceRect(icon.rectTransform, 0, 0, 73, 48);
        TextMeshProUGUI nameText = CreateTextLabel("NameTextField", row.transform);
        nameText.text = "Espionage";
        nameText.color = Color.white;
        nameText.fontSize = 10;
        nameText.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(nameText.rectTransform, 0, 0, 90, 42);
        RawImage selection = CreateRawImage(
            "SelectionImage",
            row.transform,
            PreviewTheme?.StrategyWindows?.Missions?.SelectionImagePath,
            0,
            0,
            _missionListSelectionWidth,
            _missionListSelectionHeight
        );

        AssignReference(view, "hitAreaImage", hitArea);
        AssignReference(view, "pointerGestures", pointerGestures);
        AssignReference(view, "iconImage", icon);
        AssignReference(view, "nameTextField", nameText);
        AssignReference(view, "selectionImage", selection);
        AddTemplateLayoutElement(row.GetComponent<RectTransform>());
        row.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors a reusable dropdown item with fixed image and text slots.
    /// </summary>
    /// <param name="parent">The dropdown content transform.</param>
    /// <param name="name">The template object name.</param>
    /// <param name="rowRect">The row source-space rectangle.</param>
    /// <param name="imageRect">The image source-space rectangle.</param>
    /// <param name="textRect">The text source-space rectangle.</param>
    /// <param name="previewImagePath">The preview image path.</param>
    /// <param name="previewText">The preview label.</param>
    /// <param name="fontSize">The preview font size.</param>
    /// <param name="alignment">The preview text alignment.</param>
    /// <param name="preserveImageRect">Whether rendering preserves the authored image rectangle.</param>
    /// <param name="includeMissionOddsOverlay">Whether the row includes a mission-odds overlay.</param>
    /// <returns>The configured dropdown item template.</returns>
    private static StrategyDropdownItemView CreateStrategyDropdownItemTemplate(
        Transform parent,
        string name,
        RectInt rowRect,
        RectInt imageRect,
        RectInt textRect,
        string previewImagePath,
        string previewText,
        float fontSize,
        TextAlignmentOptions alignment,
        bool preserveImageRect,
        bool includeMissionOddsOverlay = false
    )
    {
        GameObject row = new GameObject(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Button),
            typeof(StrategyDropdownItemView)
        );
        row.transform.SetParent(parent, false);
        SetSourceRect(
            row.GetComponent<RectTransform>(),
            rowRect.x,
            rowRect.y,
            rowRect.width,
            rowRect.height
        );

        Image hitArea = row.GetComponent<Image>();
        hitArea.color = Color.clear;
        hitArea.raycastTarget = true;
        Button button = row.GetComponent<Button>();
        button.targetGraphic = hitArea;
        button.transition = Selectable.Transition.None;

        RawImage itemImage = CreateRawImage(
            "ItemImage",
            row.transform,
            previewImagePath,
            imageRect.x,
            imageRect.y
        );
        SetSourceRect(
            itemImage.rectTransform,
            imageRect.x,
            imageRect.y,
            imageRect.width,
            imageRect.height
        );
        TextMeshProUGUI itemText = CreateTextLabel("ItemTextField", row.transform);
        itemText.text = previewText;
        itemText.color = Color.white;
        itemText.fontSize = fontSize;
        itemText.alignment = alignment;
        SetSourceRect(
            itemText.rectTransform,
            textRect.x,
            textRect.y,
            textRect.width,
            textRect.height
        );
        MissionOddsOverlayView missionOddsOverlay = includeMissionOddsOverlay
            ? CreateMissionOddsOverlay(itemImage.rectTransform, itemText)
            : null;

        StrategyDropdownItemView view = EnableRuntimeComponent(
            row.GetComponent<StrategyDropdownItemView>()
        );
        AssignReference(view, "button", button);
        AssignReference(view, "itemImage", itemImage);
        AssignReference(view, "itemTextField", itemText);
        if (missionOddsOverlay != null)
            AssignReference(view, "missionOddsOverlay", missionOddsOverlay);
        AssignBool(view, "preserveAuthoredImageRect", preserveImageRect);
        AddTemplateLayoutElement(row.GetComponent<RectTransform>());
        row.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors the Missions participant-row prefab variant.
    /// </summary>
    /// <returns>The generated participant-row prefab view.</returns>
    private static MissionParticipantRowView BuildMissionsParticipantRowPrefab()
    {
        MissionParticipantRowView view = CreateMissionParticipantRowTemplate(
            "MissionsParticipantRow",
            116,
            42,
            5,
            27,
            0,
            61,
            25,
            4,
            28,
            108,
            14
        );
        GameObject saved = SaveGeneratedPrefabAsset(
            view.gameObject,
            _missionsParticipantRowPrefabPath
        );
        Object.DestroyImmediate(view.gameObject);
        return saved.GetComponent<MissionParticipantRowView>();
    }

    /// <summary>
    /// Authors the Mission Create participant-row prefab variant.
    /// </summary>
    /// <returns>The generated participant-row prefab view.</returns>
    private static MissionParticipantRowView BuildMissionCreateParticipantRowPrefab()
    {
        MissionParticipantRowView view = CreateMissionParticipantRowTemplate(
            "MissionCreateParticipantRow",
            107,
            60,
            16,
            23,
            2,
            61,
            25,
            0,
            29,
            95,
            30
        );
        GameObject saved = SaveGeneratedPrefabAsset(
            view.gameObject,
            _missionCreateParticipantRowPrefabPath
        );
        Object.DestroyImmediate(view.gameObject);
        return saved.GetComponent<MissionParticipantRowView>();
    }

    /// <summary>
    /// Instantiates an authored mission-participant row prefab as a nested list template.
    /// </summary>
    /// <param name="prefab">The authored participant-row prefab.</param>
    /// <param name="parent">The participant-list transform.</param>
    /// <param name="name">The nested template object name.</param>
    /// <returns>The nested participant-row template.</returns>
    private static MissionParticipantRowView InstantiateMissionParticipantRowTemplate(
        MissionParticipantRowView prefab,
        Transform parent,
        string name
    )
    {
        GameObject instance = (GameObject)
            PrefabUtility.InstantiatePrefab(prefab.gameObject, parent);
        instance.name = name;
        MissionParticipantRowView view = instance.GetComponent<MissionParticipantRowView>();
        if (view == null)
            throw new MissingReferenceException(
                $"{prefab.name} is missing {nameof(MissionParticipantRowView)}."
            );

        view.enabled = true;
        return view;
    }

    /// <summary>
    /// Authors one mission-participant row prefab variant.
    /// </summary>
    /// <param name="name">The prefab root name.</param>
    /// <param name="width">The row width.</param>
    /// <param name="height">The row height.</param>
    /// <param name="rowY">The row source-space y-coordinate.</param>
    /// <param name="entityX">The entity image x-coordinate.</param>
    /// <param name="entityY">The entity image y-coordinate.</param>
    /// <param name="entityWidth">The entity image width.</param>
    /// <param name="entityHeight">The entity image height.</param>
    /// <param name="nameX">The name label x-coordinate.</param>
    /// <param name="nameY">The name label y-coordinate.</param>
    /// <param name="nameWidth">The name label width.</param>
    /// <param name="nameHeight">The name label height.</param>
    /// <returns>The configured participant-row template.</returns>
    private static MissionParticipantRowView CreateMissionParticipantRowTemplate(
        string name,
        int width,
        int height,
        int rowY,
        int entityX,
        int entityY,
        int entityWidth,
        int entityHeight,
        int nameX,
        int nameY,
        int nameWidth,
        int nameHeight
    )
    {
        GameObject row = new GameObject(
            name,
            typeof(RectTransform),
            typeof(UIPointerGestureRelay),
            typeof(MissionParticipantRowView)
        );
        UIPointerGestureRelay pointerGestures = EnableRuntimeComponent(
            row.GetComponent<UIPointerGestureRelay>()
        );
        MissionParticipantRowView view = EnableRuntimeComponent(
            row.GetComponent<MissionParticipantRowView>()
        );
        SetSourceRect(row.GetComponent<RectTransform>(), 0, rowY, width, height);
        AddTemplateLayoutElement(row.GetComponent<RectTransform>());
        row.SetActive(false);

        RawImage background = CreateRawImage(
            "BackgroundImage",
            row.transform,
            null,
            entityX,
            entityY
        );
        SetSourceRect(background.rectTransform, entityX, entityY, entityWidth, entityHeight);
        RawImage entity = CreateRawImage("EntityImage", row.transform, null, entityX, entityY);
        SetSourceRect(entity.rectTransform, entityX, entityY, entityWidth, entityHeight);
        RawImage statusOverlay = CreateRawImage(
            "StatusOverlayImage",
            row.transform,
            null,
            entityX,
            entityY
        );
        SetSourceRect(statusOverlay.rectTransform, entityX, entityY, entityWidth, entityHeight);
        TextMeshProUGUI nameText = CreateTextLabel("NameTextField", row.transform);
        nameText.text = "Leia Organa";
        nameText.color = Color.white;
        nameText.fontSize = 10;
        nameText.alignment = TextAlignmentOptions.Top;
        nameText.textWrappingMode = TextWrappingModes.NoWrap;
        nameText.overflowMode = TextOverflowModes.Overflow;
        SetSourceRect(nameText.rectTransform, nameX, nameY, nameWidth, nameHeight);

        AssignReference(view, "pointerGestures", pointerGestures);
        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "entityImage", entity);
        AssignReference(view, "statusOverlayImage", statusOverlay);
        AssignReference(view, "nameTextField", nameText);
        view.enabled = true;
        return view;
    }

    /// <summary>
    /// Loads a required generated window component from its prefab asset.
    /// </summary>
    /// <typeparam name="T">The window component type.</typeparam>
    /// <param name="path">The prefab asset path.</param>
    /// <returns>The required window component.</returns>
    private static T LoadWindowPrefab<T>(string path)
        where T : MonoBehaviour
    {
        return LoadPrefabComponent<T>(path);
    }

    /// <summary>
    /// Loads a required root component from a prefab asset.
    /// </summary>
    /// <typeparam name="T">The required component type.</typeparam>
    /// <param name="path">The prefab asset path.</param>
    /// <returns>The required root component.</returns>
    private static T LoadPrefabComponent<T>(string path)
        where T : MonoBehaviour
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            throw new MissingReferenceException($"Prefab asset is missing at {path}.");

        T component = prefab.GetComponent<T>();
        if (component == null)
            throw new MissingReferenceException(
                $"Prefab asset at {path} is missing {typeof(T).Name}."
            );

        return component;
    }

    /// <summary>
    /// Instantiates a required nested prefab component below an authored parent.
    /// </summary>
    /// <typeparam name="T">The required root component type.</typeparam>
    /// <param name="path">The nested prefab asset path.</param>
    /// <param name="parent">The generated parent transform.</param>
    /// <returns>The required component on the nested prefab instance.</returns>
    private static T InstantiatePrefabComponent<T>(string path, Transform parent)
        where T : MonoBehaviour
    {
        T prefabComponent = LoadPrefabComponent<T>(path);
        GameObject instance = (GameObject)
            PrefabUtility.InstantiatePrefab(prefabComponent.gameObject, parent);
        T component = instance.GetComponent<T>();
        if (component == null)
            throw new MissingReferenceException(
                $"Nested prefab instance from {path} is missing {typeof(T).Name}."
            );

        component.enabled = true;
        return component;
    }

    /// <summary>
    /// Applies the explicit enabled state required for an authored runtime component.
    /// </summary>
    /// <typeparam name="T">The runtime MonoBehaviour type.</typeparam>
    /// <param name="component">The authored component.</param>
    /// <returns>The enabled component.</returns>
    private static T EnableRuntimeComponent<T>(T component)
        where T : MonoBehaviour
    {
        if (component == null)
            throw new System.ArgumentNullException(nameof(component));

        component.enabled = true;
        return component;
    }

    /// <summary>
    /// Authors the Status window prefab.
    /// </summary>
    /// <returns>The generated Status window view.</returns>
    private static StatusWindowView BuildStatusWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_statusWindowPrefabPath));

        GameObject window = new GameObject(
            "StatusWindow",
            typeof(RectTransform),
            typeof(UIWindow),
            typeof(StatusWindowView)
        );
        StatusWindowView view = EnableRuntimeComponent(window.GetComponent<StatusWindowView>());
        ConfigureWindowRoot(window.GetComponent<UIWindow>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, 379, 272);

        RawImage background = CreateRawImage(
            "BackgroundImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.Status?.BackgroundImagePath,
            0,
            0
        );

        TextMeshProUGUI header = CreateTextLabel("HeaderTextField", window.transform);
        header.text = "Planet Status";
        header.color = Color.white;
        header.fontSize = 14;
        header.alignment = TextAlignmentOptions.Top;
        SetSourceRect(header.rectTransform, 20, 21, 200, 18);

        RectTransform images = CreateChildLayer("Images", window.transform);
        SetSourceRect(images, 0, 0, 379, 272);
        RectTransform statusImageAreaTemplate = CreateSourceRectLayer(
            "StatusImageAreaTemplate",
            images,
            126,
            88
        );
        SetSourceRect(statusImageAreaTemplate, 244, 20, 126, 88);
        statusImageAreaTemplate.gameObject.SetActive(false);
        background.raycastTarget = true;

        RawImage statusImageTemplate = CreateRawButton("StatusImageTemplate", images, null);
        SetSourceRect(statusImageTemplate.rectTransform, 244, 20, 61, 25);
        statusImageTemplate.gameObject.SetActive(false);

        TextMeshProUGUI labelTemplate = CreateTextLabel("LabelTextTemplate", window.transform);
        labelTemplate.text = "Corellia";
        labelTemplate.color = Color.white;
        labelTemplate.fontSize = 14;
        labelTemplate.alignment = TextAlignmentOptions.Top;
        labelTemplate.textWrappingMode = TextWrappingModes.Normal;
        SetSourceRect(labelTemplate.rectTransform, 242, 140, 126, 17);
        labelTemplate.gameObject.SetActive(false);

        ScrollAreaView rowsScrollArea = CreateScrollAreaView(
            window.transform,
            "RowsScrollArea",
            15,
            45,
            211,
            205,
            0,
            0,
            198,
            205,
            198,
            0,
            13,
            205,
            out RectTransform rowsContent
        );

        TextMeshProUGUI leftRowTemplate = CreateTextLabel("LeftRowTextTemplate", rowsContent);
        leftRowTemplate.text = "Location:";
        leftRowTemplate.color = Color.white;
        leftRowTemplate.fontSize = 10;
        leftRowTemplate.enableAutoSizing = true;
        leftRowTemplate.fontSizeMin = 7;
        leftRowTemplate.fontSizeMax = 10;
        leftRowTemplate.textWrappingMode = TextWrappingModes.NoWrap;
        leftRowTemplate.overflowMode = TextOverflowModes.Ellipsis;
        leftRowTemplate.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(leftRowTemplate.rectTransform, 0, 0, 99, 14);
        leftRowTemplate.gameObject.SetActive(false);

        TextMeshProUGUI rightRowTemplate = CreateTextLabel("RightRowTextTemplate", rowsContent);
        rightRowTemplate.text = "Corellia";
        rightRowTemplate.color = Color.white;
        rightRowTemplate.fontSize = 10;
        rightRowTemplate.enableAutoSizing = true;
        rightRowTemplate.fontSizeMin = 7;
        rightRowTemplate.fontSizeMax = 10;
        rightRowTemplate.textWrappingMode = TextWrappingModes.NoWrap;
        rightRowTemplate.overflowMode = TextOverflowModes.Ellipsis;
        rightRowTemplate.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(rightRowTemplate.rectTransform, 104, 0, 89, 14);
        rightRowTemplate.gameObject.SetActive(false);

        RawImage manufacturingSourceButton = CreateRawImage(
            "ManufacturingSourceButtonImage",
            rowsContent,
            _openLocationButtonPreviewPath,
            0,
            0,
            10,
            10
        );
        Button manufacturingSourceButtonComponent = CreateButton(manufacturingSourceButton);
        ConfigureLocationLinkButton(manufacturingSourceButtonComponent);
        manufacturingSourceButton.gameObject.SetActive(false);

        RawImage infoButton = CreateRawImage(
            "InfoButtonImage",
            window.transform,
            _statusInfoButtonPreviewPath,
            258,
            218
        );
        Button infoButtonComponent = CreateButton(infoButton);
        RawImage closeButton = CreateRawImage(
            "CloseButtonImage",
            window.transform,
            _statusCloseButtonPreviewPath,
            322,
            217
        );
        Button closeButtonComponent = CreateButton(closeButton);

        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "headerTextField", header);
        AssignReference(view, "imagesRoot", images);
        AssignReference(view, "statusImageTemplate", statusImageTemplate);
        AssignReference(view, "statusImageAreaTemplate", statusImageAreaTemplate);
        AssignReference(view, "labelTextTemplate", labelTemplate);
        AssignReference(view, "rowsScrollArea", rowsScrollArea);
        AssignReference(view, "leftRowTextTemplate", leftRowTemplate);
        AssignReference(view, "rightRowTextTemplate", rightRowTemplate);
        AssignReference(view, "infoButtonImage", infoButton);
        AssignReference(
            view,
            "infoButtonPressVisual",
            infoButton.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "closeButtonImage", closeButton);
        AssignReference(
            view,
            "closeButtonPressVisual",
            closeButton.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "infoButton", infoButtonComponent);
        AssignReference(view, "closeButton", closeButtonComponent);
        AssignReference(view, "manufacturingSourceButtonImage", manufacturingSourceButton);
        AssignReference(
            view,
            "manufacturingSourceButtonPressVisual",
            manufacturingSourceButton.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "manufacturingSourceButton", manufacturingSourceButtonComponent);
        AssignReference(view, "infoButtonUpTexture", LoadTexture(_statusInfoButtonPreviewPath));
        AssignReference(
            view,
            "infoButtonDownTexture",
            LoadTexture(_statusInfoButtonDownPreviewPath)
        );
        AssignReference(
            view,
            "infoButtonDisabledTexture",
            LoadTexture(_statusInfoButtonDisabledPreviewPath)
        );
        AssignReference(view, "closeButtonUpTexture", LoadTexture(_statusCloseButtonPreviewPath));
        AssignReference(
            view,
            "closeButtonDownTexture",
            LoadTexture(_statusCloseButtonDownPreviewPath)
        );
        AssignReference(
            view,
            "manufacturingSourceButtonUpTexture",
            LoadTexture(_openLocationButtonPreviewPath)
        );
        AssignReference(
            view,
            "manufacturingSourceButtonDownTexture",
            LoadTexture(_openLocationButtonDownPreviewPath)
        );

        GameObject saved = SaveGeneratedPrefabAsset(window, _statusWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<StatusWindowView>();
    }

    /// <summary>
    /// Authors the advisor-report window prefab.
    /// </summary>
    /// <returns>The generated advisor-report window view.</returns>
    private static AdvisorReportWindowView BuildAdvisorReportWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_advisorReportWindowPrefabPath));

        GameObject window = new GameObject(
            "AdvisorReportWindow",
            typeof(RectTransform),
            typeof(UIWindow),
            typeof(AdvisorReportWindowView)
        );
        AdvisorReportWindowView view = EnableRuntimeComponent(
            window.GetComponent<AdvisorReportWindowView>()
        );
        ConfigureWindowRoot(window.GetComponent<UIWindow>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, 379, 272);

        RawImage background = CreateRawImage(
            "BackgroundImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.AdvisorReport?.BackgroundImagePath,
            0,
            0
        );
        background.raycastTarget = true;
        RawImage galaxy = CreateRawImage("GalaxyImage", window.transform, null, 244, 20, 126, 88);

        TextMeshProUGUI title = CreateTextLabel("TitleTextField", window.transform);
        title.text = "Galaxy Overview";
        title.color = Color.white;
        title.fontSize = 14;
        title.alignment = TextAlignmentOptions.Top;
        SetSourceRect(title.rectTransform, 242, 140, 126, 34);

        ScrollAreaView rowsScrollArea = CreateScrollAreaView(
            window.transform,
            "RowsScrollArea",
            15,
            40,
            211,
            210,
            0,
            0,
            198,
            210,
            198,
            7,
            13,
            203,
            out RectTransform rowsContent
        );
        ConfigureVerticalContent(rowsContent);
        AdvisorReportRowView overviewRowTemplate = CreateAdvisorReportRowTemplate(
            rowsContent,
            "OverviewRowTemplate",
            0,
            64,
            80,
            30,
            110,
            80
        );
        AdvisorReportRowView objectiveRowTemplate = CreateAdvisorReportRowTemplate(
            rowsContent,
            "ObjectiveRowTemplate",
            0,
            50,
            50,
            150,
            0,
            0
        );
        RectTransform rowsPaddingTemplate = CreateSourceRectLayer(
            "RowsPaddingTemplate",
            rowsContent,
            198,
            5
        );
        rowsPaddingTemplate.gameObject.SetActive(false);

        RawImage infoButton = CreateRawImage(
            "InfoButtonImage",
            window.transform,
            _statusInfoButtonDisabledPreviewPath,
            257,
            217
        );
        RawImage closeButton = CreateRawImage(
            "CloseButtonImage",
            window.transform,
            _statusCloseButtonPreviewPath,
            322,
            217
        );
        Button closeButtonComponent = CreateButton(closeButton);

        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "galaxyImage", galaxy);
        AssignReference(view, "titleTextField", title);
        AssignReference(view, "rowsScrollArea", rowsScrollArea);
        AssignReference(view, "overviewRowTemplate", overviewRowTemplate);
        AssignReference(view, "objectiveRowTemplate", objectiveRowTemplate);
        AssignReference(view, "rowsPaddingTemplate", rowsPaddingTemplate);
        AssignReference(view, "infoButtonImage", infoButton);
        AssignReference(view, "closeButtonImage", closeButton);
        AssignReference(
            view,
            "closeButtonPressVisual",
            closeButton.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "closeButton", closeButtonComponent);
        AssignReference(
            view,
            "infoButtonDisabledTexture",
            LoadTexture(_statusInfoButtonDisabledPreviewPath)
        );
        AssignReference(view, "closeButtonUpTexture", LoadTexture(_statusCloseButtonPreviewPath));
        AssignReference(
            view,
            "closeButtonDownTexture",
            LoadTexture(_statusCloseButtonDownPreviewPath)
        );

        GameObject saved = SaveGeneratedPrefabAsset(window, _advisorReportWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<AdvisorReportWindowView>();
    }

    /// <summary>
    /// Authors a reusable advisor-report row template.
    /// </summary>
    /// <param name="parent">The report-list transform.</param>
    /// <param name="name">The template object name.</param>
    /// <param name="imageX">The image-slot x-coordinate.</param>
    /// <param name="imageWidth">The image-slot width.</param>
    /// <param name="primaryX">The primary label x-coordinate.</param>
    /// <param name="primaryWidth">The primary label width.</param>
    /// <param name="secondaryX">The secondary label x-coordinate.</param>
    /// <param name="secondaryWidth">The secondary label width.</param>
    /// <returns>The configured advisor-report row template.</returns>
    private static AdvisorReportRowView CreateAdvisorReportRowTemplate(
        Transform parent,
        string name,
        int imageX,
        int imageWidth,
        int primaryX,
        int primaryWidth,
        int secondaryX,
        int secondaryWidth
    )
    {
        GameObject row = new GameObject(name, typeof(RectTransform), typeof(AdvisorReportRowView));
        row.transform.SetParent(parent, false);
        SetSourceRect(row.GetComponent<RectTransform>(), 0, 0, 198, 35);
        AdvisorReportRowView view = EnableRuntimeComponent(
            row.GetComponent<AdvisorReportRowView>()
        );

        RectTransform imageSlot = CreateSourceRectLayer("ImageSlot", row.transform, imageWidth, 35);
        SetSourceRect(imageSlot, imageX, 0, imageWidth, 35);
        RawImage image = CreateRawImage("Image", row.transform, null, imageX, 0);
        SetSourceRect(image.rectTransform, imageX, 0, imageWidth, 35);

        TextMeshProUGUI primary = CreateTextLabel("PrimaryTextField", row.transform);
        primary.text = "000";
        primary.color = Color.white;
        primary.fontSize = 13;
        primary.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(primary.rectTransform, primaryX, 13, primaryWidth, 17);

        TextMeshProUGUI secondary = null;
        if (secondaryWidth > 0)
        {
            secondary = CreateTextLabel("SecondaryTextField", row.transform);
            secondary.text = "0000";
            secondary.color = Color.white;
            secondary.fontSize = 13;
            secondary.alignment = TextAlignmentOptions.TopLeft;
            SetSourceRect(secondary.rectTransform, secondaryX, 13, secondaryWidth, 17);
        }

        AssignReference(view, "imageSlot", imageSlot);
        AssignReference(view, "image", image);
        AssignReference(view, "primaryTextField", primary);
        AssignReference(view, "secondaryTextField", secondary);
        AddTemplateLayoutElement(row.GetComponent<RectTransform>());
        row.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors the Finder window prefab.
    /// </summary>
    /// <returns>The generated Finder window view.</returns>
    private static FinderWindowView BuildFinderWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_finderWindowPrefabPath));

        GameObject window = new GameObject(
            "FinderWindow",
            typeof(RectTransform),
            typeof(UIWindow),
            typeof(FinderWindowView)
        );
        FinderWindowView view = EnableRuntimeComponent(window.GetComponent<FinderWindowView>());
        ConfigureWindowRoot(window.GetComponent<UIWindow>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, 470, 331);

        RawImage background = CreateRawButton(
            "BackgroundImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.Finder?.SystemFinderBackgroundImagePath
        );
        SetSourceRect(background.rectTransform, 12, 13, 400, 306);

        RawImage overlay = CreateRawButton(
            "OverlayFrameImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.Finder?.OverlayFrameImagePath
        );
        SetSourceRect(overlay.rectTransform, 0, 0, 470, 331);
        RawImage strip = CreateRawButton(
            "ButtonStripImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.Finder?.TwoButtonStripImagePath
        );
        SetSourceRect(strip.rectTransform, 412, 0, 58, 330);

        RectTransform buttons = CreateSourceRectLayer("Buttons", window.transform, 470, 331);
        List<RawImage> upperButtonImages = CreateUtilityDialogButtonSlots(
            buttons,
            "UpperLayout",
            true,
            true
        );
        List<Button> upperButtons = CreateButtons(upperButtonImages);
        List<RawImagePressVisual> upperButtonPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < upperButtonImages.Count; index++)
        {
            upperButtonPressVisuals.Add(
                upperButtonImages[index].GetComponent<RawImagePressVisual>()
            );
        }
        List<RawImage> twoButtonImages = CreateUtilityDialogButtonSlots(
            buttons,
            "TwoButtonLayout",
            false,
            false
        );
        List<Button> twoButtons = CreateButtons(twoButtonImages);
        List<RawImagePressVisual> twoButtonPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < twoButtonImages.Count; index++)
        {
            twoButtonPressVisuals.Add(twoButtonImages[index].GetComponent<RawImagePressVisual>());
        }
        List<RawImage> fourButtonImages = CreateUtilityDialogButtonSlots(
            buttons,
            "FourButtonLayout",
            false,
            true
        );
        List<Button> fourButtons = CreateButtons(fourButtonImages);
        List<RawImagePressVisual> fourButtonPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < fourButtonImages.Count; index++)
        {
            fourButtonPressVisuals.Add(fourButtonImages[index].GetComponent<RawImagePressVisual>());
        }

        TextMeshProUGUI title = CreateTextLabel("TitleTextField", window.transform);
        title.text = "Planetary System Finder";
        title.color = Color.white;
        title.fontSize = 13;
        title.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(title.rectTransform, 23, 13, 260, 17);

        TextMeshProUGUI label = CreateTextLabel("LabelTextField", window.transform);
        label.text = "System Name";
        label.color = Color.white;
        label.fontSize = 12;
        label.alignment = TextAlignmentOptions.TopLeft;
        label.overflowMode = TextOverflowModes.Ellipsis;
        SetSourceRect(label.rectTransform, 37, 48, 96, 16);

        TMP_InputField labelInput = CreateTextInputField(
            "LabelInputField",
            window.transform,
            string.Empty,
            141,
            45,
            249,
            17
        );

        int tabViewportWidth = UILayout.GetSourceRect(strip.rectTransform).x;
        RectTransform tabsViewport = CreateSourceRectLayer(
            "TabsViewport",
            window.transform,
            tabViewportWidth,
            331
        );
        RectMask2D tabsMask = tabsViewport.gameObject.AddComponent<RectMask2D>();
        tabsMask.enabled = false;
        ScrollRect tabScroll = tabsViewport.gameObject.AddComponent<ScrollRect>();
        tabScroll.enabled = false;
        tabScroll.horizontal = true;
        tabScroll.vertical = false;
        tabScroll.movementType = ScrollRect.MovementType.Clamped;
        tabScroll.inertia = false;
        tabScroll.scrollSensitivity = 52;
        tabScroll.viewport = tabsViewport;
        RectTransform tabs = CreateSourceRectLayer("Tabs", tabsViewport, tabViewportWidth, 331);
        tabScroll.content = tabs;
        tabScroll.horizontalScrollbar = CreateFinderTabScrollbar(tabsViewport);
        string[] finderTabPreviewPaths =
        {
            PreviewTheme?.StrategyWindows?.Finder?.AllSystemsButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Finder?.SystemsButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Finder?.SystemsButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Finder?.NeutralSystemsButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Finder?.UnexploredSystemsButton?.UpImagePath,
        };
        List<RawImage> tabSlots = new List<RawImage>();
        for (int i = 0; i < finderTabPreviewPaths.Length; i++)
        {
            RawImage image = CreateRawButton(
                $"TabSlot{i}ButtonImage",
                tabs,
                finderTabPreviewPaths[i]
            );
            SetSourceRect(image.rectTransform, 36 + i * 52, 78, 49, 41);
            tabSlots.Add(image);
        }
        List<Button> tabButtons = CreateButtons(tabSlots);
        List<RawImagePressVisual> tabPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < tabSlots.Count; index++)
            tabPressVisuals.Add(tabSlots[index].GetComponent<RawImagePressVisual>());

        RectTransform layoutTemplates = CreateChildLayer("LayoutTemplates", window.transform);
        layoutTemplates.gameObject.SetActive(false);
        List<RectTransform> defaultTabSlotTemplates = CreateFinderTabSlotTemplates(
            layoutTemplates,
            "Default",
            78
        );
        List<RectTransform> compactTabSlotTemplates = CreateFinderTabSlotTemplates(
            layoutTemplates,
            "Compact",
            72
        );

        TextMeshProUGUI tabTitle = CreateTextLabel("TabTitleTextField", window.transform);
        tabTitle.text = "All Systems";
        tabTitle.color = Color.white;
        tabTitle.fontSize = 12;
        tabTitle.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(tabTitle.rectTransform, 40, 120, 250, 16);

        TextMeshProUGUI defaultTabTitle = CreateTextLabel(
            "DefaultTabTitleTextTemplate",
            layoutTemplates
        );
        defaultTabTitle.text = "All Systems";
        defaultTabTitle.color = Color.white;
        defaultTabTitle.fontSize = 12;
        defaultTabTitle.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(defaultTabTitle.rectTransform, 40, 120, 250, 16);
        defaultTabTitle.gameObject.SetActive(false);

        TextMeshProUGUI compactTabTitle = CreateTextLabel(
            "CompactTabTitleTextTemplate",
            layoutTemplates
        );
        compactTabTitle.text = "All Personnel";
        compactTabTitle.color = Color.white;
        compactTabTitle.fontSize = 12;
        compactTabTitle.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(compactTabTitle.rectTransform, 40, 115, 250, 16);
        compactTabTitle.gameObject.SetActive(false);

        RectTransform defaultRowsClipTemplate = CreateChildLayer(
            "DefaultRowsClipTemplate",
            layoutTemplates
        );
        SetSourceRect(defaultRowsClipTemplate, 38, 137, 330, 167);
        RectTransform troopRowsClipTemplate = CreateChildLayer(
            "TroopRowsClipTemplate",
            layoutTemplates
        );
        SetSourceRect(troopRowsClipTemplate, 38, 143, 330, 161);
        RectTransform personnelRowsClipTemplate = CreateChildLayer(
            "PersonnelRowsClipTemplate",
            layoutTemplates
        );
        SetSourceRect(personnelRowsClipTemplate, 38, 132, 330, 172);
        RectTransform personnelPanelRowsClipTemplate = CreateChildLayer(
            "PersonnelPanelRowsClipTemplate",
            layoutTemplates
        );
        SetSourceRect(personnelPanelRowsClipTemplate, 38, 142, 330, 162);

        RectTransform rowsScrollPaddingTemplate = CreateChildLayer(
            "RowsScrollPaddingTemplate",
            layoutTemplates
        );
        SetSourceRect(rowsScrollPaddingTemplate, 0, 0, 330, 5);

        ScrollAreaView rowsScrollArea = CreateScrollAreaView(
            window.transform,
            "RowsScrollArea",
            38,
            137,
            348,
            167,
            0,
            0,
            330,
            167,
            335,
            1,
            13,
            165,
            out RectTransform rowsContent
        );
        ConfigureVerticalContent(rowsContent);

        FinderWindowRowView rowTemplate = CreateFinderRowTemplate(
            rowsContent,
            "RowTemplate",
            "Corellia",
            13,
            4,
            17,
            188
        );
        FinderWindowRowView personnelRowTemplate = CreateFinderRowTemplate(
            rowsContent,
            "PersonnelRowTemplate",
            "Leia - Corellia",
            11,
            6,
            15,
            188
        );
        FinderWindowRowView personnelPanelRowTemplate = CreateFinderRowTemplate(
            rowsContent,
            "PersonnelPanelRowTemplate",
            "Leia - Corellia",
            13,
            4,
            17,
            216
        );

        RectTransform defaultScrollbarTemplate = CreateChildLayer(
            "DefaultScrollbarTemplate",
            layoutTemplates
        );
        SetSourceRect(defaultScrollbarTemplate, 373, 138, 13, 165);
        RectTransform compactScrollbarTemplate = CreateChildLayer(
            "CompactScrollbarTemplate",
            layoutTemplates
        );
        SetSourceRect(compactScrollbarTemplate, 373, 143, 13, 160);
        RectTransform personnelScrollbarTemplate = CreateChildLayer(
            "PersonnelScrollbarTemplate",
            layoutTemplates
        );
        SetSourceRect(personnelScrollbarTemplate, 373, 132, 13, 172);
        RectTransform personnelPanelScrollbarTemplate = CreateChildLayer(
            "PersonnelPanelScrollbarTemplate",
            layoutTemplates
        );
        SetSourceRect(personnelPanelScrollbarTemplate, 373, 142, 13, 162);

        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "overlayFrameImage", overlay);
        AssignReference(view, "buttonStripImage", strip);
        AssignReferenceArray(view, "upperButtonImages", upperButtonImages);
        AssignReferenceArray(view, "upperButtonPressVisuals", upperButtonPressVisuals);
        AssignReferenceArray(view, "upperButtons", upperButtons);
        AssignReferenceArray(view, "twoButtonImages", twoButtonImages);
        AssignReferenceArray(view, "twoButtonPressVisuals", twoButtonPressVisuals);
        AssignReferenceArray(view, "twoButtons", twoButtons);
        AssignReferenceArray(view, "fourButtonImages", fourButtonImages);
        AssignReferenceArray(view, "fourButtonPressVisuals", fourButtonPressVisuals);
        AssignReferenceArray(view, "fourButtons", fourButtons);
        AssignReference(view, "titleTextField", title);
        AssignReference(view, "labelTextField", label);
        AssignReference(view, "labelInputField", labelInput);
        AssignReference(view, "tabScroll", tabScroll);
        AssignReference(view, "tabMask", tabsMask);
        AssignReferenceArray(view, "tabImageSlots", tabSlots);
        AssignReferenceArray(view, "tabPressVisuals", tabPressVisuals);
        AssignReferenceArray(view, "tabButtons", tabButtons);
        AssignReferenceArray(view, "defaultTabSlotTemplates", defaultTabSlotTemplates);
        AssignReferenceArray(view, "compactTabSlotTemplates", compactTabSlotTemplates);
        AssignReference(view, "tabTitleTextField", tabTitle);
        AssignReference(view, "defaultTabTitleTextTemplate", defaultTabTitle);
        AssignReference(view, "compactTabTitleTextTemplate", compactTabTitle);
        AssignReference(view, "rowsScrollArea", rowsScrollArea);
        AssignReference(view, "defaultRowsClipTemplate", defaultRowsClipTemplate);
        AssignReference(view, "troopRowsClipTemplate", troopRowsClipTemplate);
        AssignReference(view, "personnelRowsClipTemplate", personnelRowsClipTemplate);
        AssignReference(view, "personnelPanelRowsClipTemplate", personnelPanelRowsClipTemplate);
        AssignReference(view, "rowsScrollPaddingTemplate", rowsScrollPaddingTemplate);
        AssignReference(view, "rowTemplate", rowTemplate);
        AssignReference(view, "personnelRowTemplate", personnelRowTemplate);
        AssignReference(view, "personnelPanelRowTemplate", personnelPanelRowTemplate);
        AssignInt(view, "troopRowPitch", 25);
        AssignReference(view, "defaultScrollbarTemplate", defaultScrollbarTemplate);
        AssignReference(view, "compactScrollbarTemplate", compactScrollbarTemplate);
        AssignReference(view, "personnelScrollbarTemplate", personnelScrollbarTemplate);
        AssignReference(view, "personnelPanelScrollbarTemplate", personnelPanelScrollbarTemplate);
        buttons.SetAsLastSibling();
        GameObject saved = SaveGeneratedPrefabAsset(window, _finderWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<FinderWindowView>();
    }

    /// <summary>
    /// Authors the horizontal scrollbar shown when Finder tabs overflow.
    /// </summary>
    /// <param name="parent">The viewport that owns the scrollbar.</param>
    /// <returns>The configured scrollbar.</returns>
    private static Scrollbar CreateFinderTabScrollbar(RectTransform parent)
    {
        RectTransform track = CreateChildLayer("TabScrollbar", parent);
        SetSourceRect(track, 36, 64, (int)parent.rect.width - 72, 6);
        Image trackImage = track.gameObject.AddComponent<Image>();
        trackImage.color = new Color(0f, 0f, 0f, 0.75f);
        RectTransform handle = CreateChildLayer("Handle", track);
        Image handleImage = handle.gameObject.AddComponent<Image>();
        handleImage.color = new Color(0.72f, 0.72f, 0.72f);
        FillParent(handle);
        Scrollbar scrollbar = track.gameObject.AddComponent<Scrollbar>();
        scrollbar.direction = Scrollbar.Direction.LeftToRight;
        scrollbar.transition = Selectable.Transition.None;
        scrollbar.targetGraphic = handleImage;
        scrollbar.handleRect = handle;
        track.gameObject.SetActive(false);
        return scrollbar;
    }

    /// <summary>
    /// Authors the first two positions used to lay out a row of Finder tabs.
    /// </summary>
    /// <param name="parent">The Finder window transform.</param>
    /// <param name="layoutName">The tab layout name.</param>
    /// <param name="y">The source-space y-coordinate.</param>
    /// <returns>The authored tab slots.</returns>
    private static List<RectTransform> CreateFinderTabSlotTemplates(
        Transform parent,
        string layoutName,
        int y
    )
    {
        List<RectTransform> slots = new List<RectTransform>();
        for (int i = 0; i < 2; i++)
        {
            RectTransform slot = CreateChildLayer($"{layoutName}TabSlot{i}Template", parent);
            SetSourceRect(slot, 36 + i * 52, y, 49, 41);
            slots.Add(slot);
        }

        return slots;
    }

    /// <summary>
    /// Authors a reusable Finder result-row template.
    /// </summary>
    /// <param name="parent">The Finder list transform.</param>
    /// <param name="name">The template object name.</param>
    /// <param name="previewName">The preview result name.</param>
    /// <param name="nameFontSize">The result-name font size.</param>
    /// <param name="nameY">The result-name y-coordinate.</param>
    /// <param name="nameHeight">The result-name height.</param>
    /// <param name="firstCountX">The first count-column x-coordinate.</param>
    /// <returns>The configured Finder row template.</returns>
    private static FinderWindowRowView CreateFinderRowTemplate(
        Transform parent,
        string name,
        string previewName,
        int nameFontSize,
        int nameY,
        int nameHeight,
        int firstCountX
    )
    {
        RawImage hitArea = CreateRawButton(name, parent);
        hitArea.color = Color.clear;
        hitArea.raycastTarget = true;
        SetSourceRect(hitArea.rectTransform, 0, 0, 330, 20);
        FinderWindowRowView row = EnableRuntimeComponent(
            hitArea.gameObject.AddComponent<FinderWindowRowView>()
        );

        TextMeshProUGUI nameText = CreateTextLabel("NameTextField", hitArea.transform);
        nameText.text = previewName;
        nameText.color = Color.gray;
        nameText.fontSize = nameFontSize;
        nameText.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(nameText.rectTransform, 5, nameY, 320, nameHeight);

        List<TextMeshProUGUI> countTextFields = new List<TextMeshProUGUI>();
        for (int i = 0; i < 5; i++)
        {
            TextMeshProUGUI countText = CreateTextLabel(
                $"CountColumnSlot{i}TextField",
                hitArea.transform
            );
            countText.text = "1";
            countText.color = Color.white;
            countText.fontSize = 11;
            countText.alignment = TextAlignmentOptions.TopRight;
            SetSourceRect(countText.rectTransform, firstCountX + i * 28, 6, 22, 15);
            countTextFields.Add(countText);
        }

        AssignReference(row, "hitAreaImage", hitArea);
        AssignReference(row, "nameTextField", nameText);
        AssignReferenceArray(row, "countTextFields", countTextFields);
        AddTemplateLayoutElement(row);
        AssignReference(row, "layoutElement", row.GetComponent<LayoutElement>());
        row.gameObject.SetActive(false);
        return row;
    }

    /// <summary>
    /// Authors the Messages window prefab, including its final static draw order.
    /// </summary>
    /// <returns>The generated Messages window view.</returns>
    private static MessagesWindowView BuildMessagesWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_messagesWindowPrefabPath));

        GameObject window = new GameObject(
            "MessagesWindow",
            typeof(RectTransform),
            typeof(UIWindow),
            typeof(MessagesWindowView)
        );
        MessagesWindowView view = EnableRuntimeComponent(window.GetComponent<MessagesWindowView>());
        UIWindow windowShell = window.GetComponent<UIWindow>();
        ConfigureWindowRoot(windowShell);
        MessagesWindowTheme messagesTheme = PreviewTheme?.StrategyWindows?.Messages;
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, 470, 331);

        RectTransform indexPanelTransform = CreateSourceRectLayer(
            "IndexPanel",
            window.transform,
            470,
            331
        );
        MessagesIndexPanelView indexPanel = EnableRuntimeComponent(
            indexPanelTransform.gameObject.AddComponent<MessagesIndexPanelView>()
        );

        RawImage background = CreateRawButton(
            "BackgroundImage",
            indexPanelTransform,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_background"
        );
        background
            .GetComponent<ContentTextureBinding>()
            .SetWindowBackground(ContentEditorArtworkWindowPreview.MessagesIndexPanelName);
        SetSourceRect(background.rectTransform, 12, 13, 400, 306);
        background.raycastTarget = true;

        RawImage overlay = CreateRawButton(
            "OverlayFrameImage",
            window.transform,
            messagesTheme?.OverlayFrameImagePath
        );
        SetSourceRect(overlay.rectTransform, 0, 0, 470, 331);

        RectTransform commandBarTransform = CreateSourceRectLayer(
            "CommandBar",
            window.transform,
            470,
            331
        );
        MessagesCommandBarView commandBar = EnableRuntimeComponent(
            commandBarTransform.gameObject.AddComponent<MessagesCommandBarView>()
        );
        RawImage buttonStrip = CreateRawButton(
            "ButtonStripImage",
            commandBarTransform,
            messagesTheme?.ButtonStripImagePath
        );
        SetSourceRect(buttonStrip.rectTransform, 412, 0, 58, 330);
        RawImage closeButtonImage = CreateRawButton(
            "CloseButtonImage",
            commandBarTransform,
            messagesTheme?.CloseButton?.UpImagePath
        );
        SetSourceRect(
            closeButtonImage.rectTransform,
            messagesTheme?.CloseButton?.SourceLayout,
            423,
            25,
            32,
            31
        );
        Button closeButton = CreateButton(closeButtonImage);
        RawImage displayButtonImage = CreateRawButton(
            "DisplayButtonImage",
            commandBarTransform,
            messagesTheme?.DisplayButton?.UpImagePath
        );
        SetSourceRect(
            displayButtonImage.rectTransform,
            messagesTheme?.DisplayButton?.SourceLayout,
            423,
            93,
            32,
            31
        );
        Button displayButton = CreateButton(displayButtonImage);
        RawImage indexButtonImage = CreateRawButton(
            "IndexButtonImage",
            commandBarTransform,
            messagesTheme?.IndexButton?.UpImagePath
        );
        SetSourceRect(
            indexButtonImage.rectTransform,
            messagesTheme?.IndexButton?.SourceLayout,
            423,
            93,
            32,
            31
        );
        Button indexButton = CreateButton(indexButtonImage);
        RawImage signalButtonImage = CreateRawButton(
            "SignalButtonImage",
            commandBarTransform,
            messagesTheme?.SignalButton?.UpImagePath
        );
        SetSourceRect(
            signalButtonImage.rectTransform,
            messagesTheme?.SignalButton?.SourceLayout,
            423,
            147,
            32,
            31
        );
        Button signalButton = CreateButton(signalButtonImage);
        RawImage signalTargetButtonImage = CreateRawButton(
            "SignalTargetButtonImage",
            commandBarTransform,
            messagesTheme?.SignalTargetButton?.UpImagePath
        );
        SetSourceRect(
            signalTargetButtonImage.rectTransform,
            messagesTheme?.SignalTargetButton?.SourceLayout,
            423,
            201,
            32,
            31
        );
        Button signalTargetButton = CreateButton(signalTargetButtonImage);
        RectTransform tabs = CreateSourceRectLayer("Tabs", indexPanelTransform, 470, 331);
        string[] messageTabPreviewPaths =
        {
            messagesTheme?.AllButton?.UpImagePath,
            messagesTheme?.SupportButton?.UpImagePath,
            messagesTheme?.FleetButton?.UpImagePath,
            messagesTheme?.MissionsButton?.UpImagePath,
            messagesTheme?.ResourceButton?.UpImagePath,
            messagesTheme?.ManufacturingButton?.UpImagePath,
            messagesTheme?.DefenseButton?.UpImagePath,
            messagesTheme?.ConflictButton?.UpImagePath,
            messagesTheme?.StoryButton?.UpImagePath,
            messagesTheme?.AdviceButton?.UpImagePath,
        };
        int[] messageTabSourceX = { 0, 38, 76, 114, 151, 189, 227, 264, 301, 338 };
        int[] messageTabSourceWidth = { 36, 36, 36, 36, 36, 36, 36, 36, 36, 37 };
        List<RawImage> tabSlots = new List<RawImage>();
        for (int i = 0; i < messageTabPreviewPaths.Length; i++)
        {
            RawImage image = CreateRawButton(
                $"{(MessagesTab)i}TabButtonImage",
                tabs,
                messageTabPreviewPaths[i]
            );
            SetSourceRect(
                image.rectTransform,
                22 + messageTabSourceX[i],
                46,
                messageTabSourceWidth[i],
                41
            );
            tabSlots.Add(image);
        }
        List<Button> tabButtons = CreateButtons(tabSlots);
        List<RawImagePressVisual> tabPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < tabSlots.Count; index++)
            tabPressVisuals.Add(tabSlots[index].GetComponent<RawImagePressVisual>());

        TextMeshProUGUI tabTitle = CreateTextLabel("TitleTextField", indexPanelTransform);
        tabTitle.text = "All Messages";
        tabTitle.color = Color.white;
        tabTitle.fontSize = 14;
        tabTitle.alignment = TextAlignmentOptions.BottomLeft;
        SetSourceRect(tabTitle.rectTransform, 35, 88, 240, 18);

        ScrollAreaView rowsScrollArea = CreateScrollAreaView(
            indexPanelTransform,
            "RowsScrollArea",
            25,
            108,
            369,
            194,
            0,
            0,
            356,
            194,
            356,
            0,
            13,
            194,
            out RectTransform rowsContent
        );
        ConfigureVerticalContent(rowsContent);

        RawImage rowHitArea = CreateRawButton("RowTemplate", rowsContent);
        rowHitArea.color = Color.clear;
        rowHitArea.raycastTarget = true;
        SetSourceRect(rowHitArea.rectTransform, 0, 0, 373, 21);
        MessageWindowRowView rowTemplate = EnableRuntimeComponent(
            rowHitArea.gameObject.AddComponent<MessageWindowRowView>()
        );
        RawImage rowSelection = CreateRawButton("SelectionImage", rowHitArea.transform);
        SetSourceRect(rowSelection.rectTransform, 0, 0, 356, 21);
        RawImage rowIcon = CreateRawButton("IconImage", rowHitArea.transform);
        SetSourceRect(rowIcon.rectTransform, 1, 1, 15, 16);
        TextMeshProUGUI rowHeader = CreateTextLabel("HeaderTextField", rowHitArea.transform);
        rowHeader.text = "Message";
        rowHeader.color = Color.gray;
        rowHeader.fontSize = 11;
        rowHeader.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(rowHeader.rectTransform, 22, 3, 330, 16);
        AssignReference(rowTemplate, "hitAreaImage", rowHitArea);
        AssignReference(rowTemplate, "selectionImage", rowSelection);
        AssignReference(rowTemplate, "iconImage", rowIcon);
        AssignReference(rowTemplate, "headerTextField", rowHeader);
        AddTemplateLayoutElement(rowTemplate);
        rowTemplate.gameObject.SetActive(false);

        RawImage selectAll = CreateRawButton("SelectAllButtonImage", indexPanelTransform);
        SetSourceRect(selectAll.rectTransform, 282, 87, 56, 20);
        Button selectAllButton = CreateButton(selectAll);
        RawImage removeSelected = CreateRawButton("RemoveSelectedButtonImage", indexPanelTransform);
        SetSourceRect(removeSelected.rectTransform, 340, 87, 56, 20);
        Button removeSelectedButton = CreateButton(removeSelected);

        RectTransform detailPanelTransform = CreateSourceRectLayer(
            "DetailPanel",
            window.transform,
            470,
            331
        );
        MessagesDetailPanelView detailPanel = EnableRuntimeComponent(
            detailPanelTransform.gameObject.AddComponent<MessagesDetailPanelView>()
        );
        detailPanelTransform.gameObject.AddComponent<RectMask2D>();
        RawImage detailBacking = CreatePanelImage(
            "DetailSurfaceBackingImage",
            detailPanelTransform,
            Color.black
        );
        SetSourceRect(detailBacking.rectTransform, 12, 13, 400, 306);
        RawImage detailStrip = CreateRawButton("DetailStripImage", detailPanelTransform);
        SetSourceRect(detailStrip.rectTransform, 12, 13, 400, 18);
        RawImage detailCard = CreateRawButton("DetailCardImage", detailPanelTransform);
        SetSourceRect(detailCard.rectTransform, 12, 33, 400, 200);
        RawImage detailOverlay = CreateRawButton("DetailOverlayImage", detailPanelTransform);
        SetSourceRect(detailOverlay.rectTransform, 12, 33, 400, 200);
        detailOverlay.raycastTarget = false;
        RawImage detailBody = CreateRawButton("DetailBodyImage", detailPanelTransform);
        SetSourceRect(detailBody.rectTransform, 12, 230, 400, 87);
        RawImage detailIcon = CreateRawButton("DetailIconImage", detailPanelTransform);
        SetSourceRect(detailIcon.rectTransform, 19, 15, 15, 16);
        TextMeshProUGUI detailHeader = CreateTextLabel(
            "DetailHeaderTextField",
            detailPanelTransform
        );
        detailHeader.text = "Message";
        detailHeader.color = Color.white;
        detailHeader.fontSize = 13;
        detailHeader.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(detailHeader.rectTransform, 40, 13, 320, 18);
        RawImage detailNext = CreateRawButton("DetailNextButtonImage", detailPanelTransform);
        SetSourceRect(detailNext.rectTransform, 367, 15, 19, 15);
        Button detailNextButton = CreateButton(detailNext);
        RawImage detailPrevious = CreateRawButton(
            "DetailPreviousButtonImage",
            detailPanelTransform
        );
        SetSourceRect(detailPrevious.rectTransform, 390, 15, 19, 15);
        Button detailPreviousButton = CreateButton(detailPrevious);

        ScrollAreaView detailLinesScrollArea = CreateScrollAreaView(
            detailPanelTransform,
            "DetailLinesScrollArea",
            17,
            234,
            395,
            80,
            0,
            0,
            382,
            80,
            382,
            0,
            13,
            80,
            out RectTransform detailLinesContent
        );
        TextMeshProUGUI detailLineTemplate = CreateTextLabel(
            "DetailLineTextTemplate",
            detailLinesContent
        );
        detailLineTemplate.text = "Message text";
        detailLineTemplate.color = Color.white;
        detailLineTemplate.fontSize = 13;
        detailLineTemplate.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(detailLineTemplate.rectTransform, 0, 0, 382, 15);
        detailLineTemplate.gameObject.SetActive(false);

        RawImage missionContinueImage = CreateRawButton(
            "MissionContinueButton",
            detailPanelTransform
        );
        SetSourceRect(missionContinueImage.rectTransform, 355, 244, 51, 35);
        Button missionContinueButton = CreateButton(missionContinueImage);

        RawImage missionAbortImage = CreateRawButton("MissionAbortButton", detailPanelTransform);
        SetSourceRect(missionAbortImage.rectTransform, 355, 281, 51, 35);
        Button missionAbortButton = CreateButton(missionAbortImage);

        Transform[] detailLayerOrder =
        {
            detailBacking.transform,
            detailCard.transform,
            detailOverlay.transform,
            detailStrip.transform,
            detailBody.transform,
            detailLinesScrollArea.transform,
            missionContinueImage.transform,
            missionAbortImage.transform,
            detailIcon.transform,
            detailHeader.transform,
            detailNext.transform,
            detailPrevious.transform,
        };
        for (int index = 0; index < detailLayerOrder.Length; index++)
            detailLayerOrder[index].SetAsLastSibling();

        Transform[] windowLayerOrder =
        {
            indexPanelTransform,
            detailPanelTransform,
            overlay.transform,
            commandBarTransform,
        };
        for (int index = 0; index < windowLayerOrder.Length; index++)
            windowLayerOrder[index].SetAsLastSibling();

        AssignReference(view, "windowShell", windowShell);
        AssignReference(view, "overlayFrameImage", overlay);
        AssignReference(view, "commandBar", commandBar);
        AssignReference(view, "indexPanel", indexPanel);
        AssignReference(view, "detailPanel", detailPanel);

        AssignReference(commandBar, "buttonStripImage", buttonStrip);
        AssignReference(commandBar, "closeButtonImage", closeButtonImage);
        AssignReference(
            commandBar,
            "closeButtonPressVisual",
            closeButtonImage.GetComponent<RawImagePressVisual>()
        );
        AssignReference(commandBar, "closeButton", closeButton);
        AssignReference(commandBar, "displayButtonImage", displayButtonImage);
        AssignReference(
            commandBar,
            "displayButtonPressVisual",
            displayButtonImage.GetComponent<RawImagePressVisual>()
        );
        AssignReference(commandBar, "displayButton", displayButton);
        AssignReference(commandBar, "indexButtonImage", indexButtonImage);
        AssignReference(
            commandBar,
            "indexButtonPressVisual",
            indexButtonImage.GetComponent<RawImagePressVisual>()
        );
        AssignReference(commandBar, "indexButton", indexButton);
        AssignReference(commandBar, "signalButtonImage", signalButtonImage);
        AssignReference(
            commandBar,
            "signalButtonPressVisual",
            signalButtonImage.GetComponent<RawImagePressVisual>()
        );
        AssignReference(commandBar, "signalButton", signalButton);
        AssignReference(commandBar, "signalTargetButtonImage", signalTargetButtonImage);
        AssignReference(
            commandBar,
            "signalTargetButtonPressVisual",
            signalTargetButtonImage.GetComponent<RawImagePressVisual>()
        );
        AssignReference(commandBar, "signalTargetButton", signalTargetButton);
        AssignReference(indexPanel, "backgroundImage", background);
        AssignReferenceArray(indexPanel, "tabImages", tabSlots);
        AssignReferenceArray(indexPanel, "tabPressVisuals", tabPressVisuals);
        AssignReferenceArray(indexPanel, "tabButtons", tabButtons);
        AssignReference(indexPanel, "titleTextField", tabTitle);
        AssignReference(indexPanel, "rowsScrollArea", rowsScrollArea);
        AssignReference(indexPanel, "rowTemplate", rowTemplate);
        AssignInt(indexPanel, "rowsContentPadding", 5);
        AssignReference(indexPanel, "selectAllButtonImage", selectAll);
        AssignReference(
            indexPanel,
            "selectAllButtonPressVisual",
            selectAll.GetComponent<RawImagePressVisual>()
        );
        AssignReference(indexPanel, "selectAllButton", selectAllButton);
        AssignReference(indexPanel, "removeSelectedButtonImage", removeSelected);
        AssignReference(
            indexPanel,
            "removeSelectedButtonPressVisual",
            removeSelected.GetComponent<RawImagePressVisual>()
        );
        AssignReference(indexPanel, "removeSelectedButton", removeSelectedButton);

        AssignReference(detailPanel, "stripImage", detailStrip);
        AssignReference(detailPanel, "cardImage", detailCard);
        AssignReference(detailPanel, "overlayImage", detailOverlay);
        AssignReference(detailPanel, "bodyImage", detailBody);
        AssignReference(detailPanel, "iconImage", detailIcon);
        AssignReference(detailPanel, "headerTextField", detailHeader);
        AssignReference(detailPanel, "nextButtonImage", detailNext);
        AssignReference(
            detailPanel,
            "nextButtonPressVisual",
            detailNext.GetComponent<RawImagePressVisual>()
        );
        AssignReference(detailPanel, "nextButton", detailNextButton);
        AssignReference(detailPanel, "previousButtonImage", detailPrevious);
        AssignReference(
            detailPanel,
            "previousButtonPressVisual",
            detailPrevious.GetComponent<RawImagePressVisual>()
        );
        AssignReference(detailPanel, "previousButton", detailPreviousButton);
        AssignReference(detailPanel, "linesScrollArea", detailLinesScrollArea);
        AssignReference(detailPanel, "lineTextTemplate", detailLineTemplate);
        AssignReference(detailPanel, "missionContinueButtonImage", missionContinueImage);
        AssignReference(
            detailPanel,
            "missionContinueButtonPressVisual",
            missionContinueImage.GetComponent<RawImagePressVisual>()
        );
        AssignReference(detailPanel, "missionContinueButton", missionContinueButton);
        AssignReference(detailPanel, "missionAbortButtonImage", missionAbortImage);
        AssignReference(
            detailPanel,
            "missionAbortButtonPressVisual",
            missionAbortImage.GetComponent<RawImagePressVisual>()
        );
        AssignReference(detailPanel, "missionAbortButton", missionAbortButton);
        AssignInt(detailPanel, "linesContentPadding", 4);

        AssignVector2Int(rowTemplate, "normalIconOffset", new Vector2Int(-1, -1));
        AssignReference(
            indexPanel,
            "selectAllButtonUpTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_select_all_button_up")
        );
        AssignReference(
            indexPanel,
            "selectAllButtonDownTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_select_all_button_pressed")
        );
        AssignReference(
            indexPanel,
            "removeSelectedButtonUpTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_remove_selected_button_up")
        );
        AssignReference(
            indexPanel,
            "removeSelectedButtonDownTexture",
            LoadStrategyViewTexture(
                "ui_strategyview_messages_window_remove_selected_button_pressed"
            )
        );
        AssignReference(
            detailPanel,
            "previousButtonUpTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_previous_button_up")
        );
        AssignReference(
            detailPanel,
            "previousButtonDownTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_previous_button_pressed")
        );
        AssignReference(
            detailPanel,
            "previousButtonDisabledTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_previous_button_disabled")
        );
        AssignReference(
            detailPanel,
            "bodyTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_detail_body")
        );
        AssignReference(
            detailPanel,
            "stripTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_detail_strip")
        );
        AssignReference(
            detailPanel,
            "nextButtonUpTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_next_button_up")
        );
        AssignReference(
            detailPanel,
            "nextButtonDownTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_next_button_pressed")
        );
        AssignReference(
            detailPanel,
            "nextButtonDisabledTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_next_button_disabled")
        );
        AssignReference(
            detailPanel,
            "missionContinueButtonUpTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_mission_continue_button_up")
        );
        AssignReference(
            detailPanel,
            "missionContinueButtonDownTexture",
            LoadStrategyViewTexture(
                "ui_strategyview_messages_window_mission_continue_button_pressed"
            )
        );
        AssignReference(
            detailPanel,
            "missionAbortButtonUpTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_mission_abort_button_up")
        );
        AssignReference(
            detailPanel,
            "missionAbortButtonDownTexture",
            LoadStrategyViewTexture("ui_strategyview_messages_window_mission_abort_button_pressed")
        );
        GameObject saved = SaveGeneratedPrefabAsset(window, _messagesWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<MessagesWindowView>();
    }

    /// <summary>
    /// Authors the Encyclopedia window prefab.
    /// </summary>
    /// <returns>The generated Encyclopedia window view.</returns>
    private static EncyclopediaWindowView BuildEncyclopediaWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_encyclopediaWindowPrefabPath));

        GameObject window = new GameObject(
            "EncyclopediaWindow",
            typeof(RectTransform),
            typeof(UIWindow),
            typeof(EncyclopediaWindowView)
        );
        EncyclopediaWindowView view = EnableRuntimeComponent(
            window.GetComponent<EncyclopediaWindowView>()
        );
        ConfigureWindowRoot(window.GetComponent<UIWindow>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, 470, 331);

        RawImage background = CreateRawButton(
            "BackgroundImage",
            window.transform,
            "Application/Strategy/UI/Windows/ui_strategyview_encyclopedia_window_background"
        );
        background.GetComponent<ContentTextureBinding>().SetWindowBackground("EncyclopediaWindow");
        SetSourceRect(background.rectTransform, 12, 13, 400, 306);
        background.raycastTarget = true;

        RawImage overlay = CreateRawButton(
            "OverlayFrameImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.OverlayFrameImagePath
        );
        SetSourceRect(overlay.rectTransform, 0, 0, 470, 331);
        RawImage strip = CreateRawButton(
            "ButtonStripImage",
            window.transform,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.ButtonStripImagePath
        );
        SetSourceRect(strip.rectTransform, 412, 0, 58, 330);

        RectTransform buttons = CreateSourceRectLayer("Buttons", window.transform, 470, 331);
        List<RawImage> upperButtonImages = CreateEncyclopediaDialogButtonSlots(
            buttons,
            "UpperLayout",
            true
        );
        List<Button> upperButtons = CreateButtons(upperButtonImages);
        List<RawImagePressVisual> upperButtonPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < upperButtonImages.Count; index++)
        {
            upperButtonPressVisuals.Add(
                upperButtonImages[index].GetComponent<RawImagePressVisual>()
            );
        }
        List<RawImage> lowerButtonImages = CreateEncyclopediaDialogButtonSlots(
            buttons,
            "LowerLayout",
            false
        );
        List<Button> lowerButtons = CreateButtons(lowerButtonImages);
        List<RawImagePressVisual> lowerButtonPressVisuals = new List<RawImagePressVisual>();
        for (int index = 0; index < lowerButtonImages.Count; index++)
        {
            lowerButtonPressVisuals.Add(
                lowerButtonImages[index].GetComponent<RawImagePressVisual>()
            );
        }

        RectTransform indexPanelRoot = CreateSourceRectLayer(
            "IndexPanel",
            window.transform,
            470,
            331
        );
        EncyclopediaIndexPanelView indexPanel = EnableRuntimeComponent(
            indexPanelRoot.gameObject.AddComponent<EncyclopediaIndexPanelView>()
        );

        TextMeshProUGUI title = CreateTextLabel("TitleTextField", indexPanelRoot);
        title.text = "Galactic Encyclopedia";
        title.color = Color.white;
        title.fontSize = 13;
        title.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(title.rectTransform, 100, 14, 260, 17);
        TextMeshProUGUI topic = CreateTextLabel("TopicLabelTextField", indexPanelRoot);
        topic.text = "Topic";
        topic.color = Color.white;
        topic.fontSize = 12;
        topic.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(topic.rectTransform, 37, 48, 220, 16);
        TMP_InputField entryName = CreateTextInputField(
            "EntryNameInputField",
            indexPanelRoot,
            string.Empty,
            143,
            45,
            245,
            18
        );

        RectTransform tabs = CreateSourceRectLayer("Tabs", indexPanelRoot, 470, 331);
        string[] encyclopediaTabPreviewPaths =
        {
            PreviewTheme?.StrategyWindows?.Encyclopedia?.AllDatabasesButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.SystemsButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.ShipButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.FacilityButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.MissionsButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.TroopButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.PersonnelButton?.UpImagePath,
        };
        string[] encyclopediaTabPreviewDownPaths =
        {
            PreviewTheme?.StrategyWindows?.Encyclopedia?.AllDatabasesButton?.DownImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.SystemsButton?.DownImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.ShipButton?.DownImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.FacilityButton?.DownImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.MissionsButton?.DownImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.TroopButton?.DownImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.PersonnelButton?.DownImagePath,
        };
        List<RawImage> tabSlots = new List<RawImage>();
        for (int i = 0; i < encyclopediaTabPreviewPaths.Length; i++)
        {
            RawImage image = CreateRawButton(
                $"{EncyclopediaWindowTabCatalog.GetTab(i)}TabButtonImage",
                tabs,
                encyclopediaTabPreviewPaths[i]
            );
            Texture upTexture = image.texture;
            Texture downTexture =
                LoadOptionalTexture(encyclopediaTabPreviewDownPaths[i]) ?? upTexture;
            int upWidth = GetTextureSourceWidthOrDefault(upTexture, 49);
            int downWidth = GetTextureSourceWidthOrDefault(downTexture, 49);
            int upHeight = GetTextureSourceHeightOrDefault(upTexture, 41);
            int downHeight = GetTextureSourceHeightOrDefault(downTexture, 41);
            int width = Mathf.Max(upWidth, downWidth);
            int height = Mathf.Max(upHeight, downHeight);
            SetSourceRect(image.rectTransform, 36 + i * 52, 78, width, height);
            tabSlots.Add(image);
        }
        List<Button> tabButtons = CreateButtons(tabSlots);
        TextMeshProUGUI tabTitle = CreateTextLabel("TabTitleTextField", indexPanelRoot);
        tabTitle.text = "All Databases";
        tabTitle.color = Color.white;
        tabTitle.fontSize = 12;
        tabTitle.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(tabTitle.rectTransform, 40, 120, 330, 16);

        ScrollAreaView rowsScrollArea = CreateScrollAreaView(
            indexPanelRoot,
            "RowsScrollArea",
            38,
            137,
            348,
            167,
            0,
            0,
            330,
            167,
            335,
            1,
            13,
            165,
            out RectTransform rowsContent
        );
        ConfigureVerticalContent(rowsContent);
        RawImage rowHitArea = CreateRawButton("RowTemplate", rowsContent);
        rowHitArea.color = Color.clear;
        rowHitArea.raycastTarget = true;
        SetSourceRect(rowHitArea.rectTransform, 0, 0, 330, 20);
        EncyclopediaWindowRowView rowTemplate = EnableRuntimeComponent(
            rowHitArea.gameObject.AddComponent<EncyclopediaWindowRowView>()
        );
        TextMeshProUGUI rowName = CreateTextLabel("NameTextField", rowHitArea.transform);
        rowName.text = "Database Entry";
        rowName.color = Color.gray;
        rowName.fontSize = 13;
        rowName.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(rowName.rectTransform, 5, 4, 320, 16);
        AssignReference(rowTemplate, "hitAreaImage", rowHitArea);
        AssignReference(rowTemplate, "nameTextField", rowName);
        AddTemplateLayoutElement(rowTemplate);
        rowTemplate.gameObject.SetActive(false);
        TextMeshProUGUI rowTextTemplate = CreateTextLabel("RowTextTemplate", rowsContent);
        rowTextTemplate.text = "Database Entry";
        rowTextTemplate.color = Color.gray;
        rowTextTemplate.fontSize = 13;
        rowTextTemplate.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(rowTextTemplate.rectTransform, 5, 4, 320, 16);
        rowTextTemplate.gameObject.SetActive(false);

        RectTransform detailPanelRoot = CreateSourceRectLayer(
            "DetailPanel",
            window.transform,
            470,
            331
        );
        EncyclopediaDetailPanelView detailPanel = EnableRuntimeComponent(
            detailPanelRoot.gameObject.AddComponent<EncyclopediaDetailPanelView>()
        );

        RawImage detailBackground = CreateRawButton(
            "DetailBackgroundImage",
            detailPanelRoot,
            "Application/Strategy/UI/Windows/ui_strategyview_encyclopedia_window_topic_background"
        );
        detailBackground
            .GetComponent<ContentTextureBinding>()
            .SetWindowBackground(ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName);
        SetSourceRect(detailBackground.rectTransform, 12, 13, 400, 306);
        RawImage detailCardBackground = CreateRawButton(
            "DetailCardBackgroundImage",
            detailPanelRoot
        );
        SetSourceRect(detailCardBackground.rectTransform, 12, 31, 400, 200);
        detailCardBackground.gameObject.SetActive(false);
        RawImage detailCard = CreateRawButton("DetailCardImage", detailPanelRoot);
        SetSourceRect(detailCard.rectTransform, 12, 31, 400, 200);
        RawImage detailPrevious = CreateRawButton(
            "DetailPreviousButtonImage",
            detailPanelRoot,
            "Application/Strategy/UI/Windows/ui_strategyview_encyclopedia_window_previous_button_up"
        );
        SetSourceRect(detailPrevious.rectTransform, 31, 13, 21, 17);
        Button detailPreviousButton = CreateButton(detailPrevious);
        RawImage detailNext = CreateRawButton(
            "DetailNextButtonImage",
            detailPanelRoot,
            "Application/Strategy/UI/Windows/ui_strategyview_encyclopedia_window_next_button_up"
        );
        SetSourceRect(detailNext.rectTransform, 380, 13, 21, 17);
        Button detailNextButton = CreateButton(detailNext);
        TextMeshProUGUI detailTitle = CreateTextLabel("DetailTitleTextField", detailPanelRoot);
        detailTitle.text = "Database Entry";
        detailTitle.color = Color.white;
        detailTitle.fontSize = 13;
        detailTitle.alignment = TextAlignmentOptions.Top;
        SetSourceRect(detailTitle.rectTransform, 46, 14, 220, 17);

        ScrollAreaView detailLinesScrollArea = CreateScrollAreaView(
            detailPanelRoot,
            "DetailLinesScrollArea",
            17,
            234,
            395,
            80,
            0,
            0,
            382,
            80,
            382,
            0,
            13,
            80,
            out RectTransform detailLinesContent
        );
        TextMeshProUGUI detailLineTemplate = CreateTextLabel(
            "DetailLineTextTemplate",
            detailLinesContent
        );
        detailLineTemplate.text = "Entry text";
        detailLineTemplate.color = Color.white;
        detailLineTemplate.fontSize = 13;
        detailLineTemplate.alignment = TextAlignmentOptions.TopLeft;
        detailLineTemplate.textWrappingMode = TextWrappingModes.NoWrap;
        detailLineTemplate.overflowMode = TextOverflowModes.Overflow;
        SetSourceRect(detailLineTemplate.rectTransform, 0, 0, 382, 16);
        detailLineTemplate.gameObject.SetActive(false);

        AssignReference(view, "overlayFrameImage", overlay);
        AssignReference(view, "buttonStripImage", strip);
        AssignReferenceArray(view, "upperButtonImages", upperButtonImages);
        AssignReferenceArray(view, "upperButtonPressVisuals", upperButtonPressVisuals);
        AssignReferenceArray(view, "upperButtons", upperButtons);
        AssignReferenceArray(view, "lowerButtonImages", lowerButtonImages);
        AssignReferenceArray(view, "lowerButtonPressVisuals", lowerButtonPressVisuals);
        AssignReferenceArray(view, "lowerButtons", lowerButtons);
        AssignReference(view, "indexPanel", indexPanel);
        AssignReference(view, "detailPanel", detailPanel);

        AssignReference(indexPanel, "backgroundImage", background);
        AssignReference(indexPanel, "entryNameInputField", entryName);
        AssignReferenceArray(indexPanel, "tabImageSlots", tabSlots);
        AssignReferenceArray(indexPanel, "tabButtons", tabButtons);
        AssignReference(indexPanel, "tabTitleTextField", tabTitle);
        AssignReference(indexPanel, "rowsScrollArea", rowsScrollArea);
        AssignReference(indexPanel, "rowTemplate", rowTemplate);
        AssignReference(indexPanel, "rowTextTemplate", rowTextTemplate);
        AssignReference(indexPanel, "navigationScope", window.GetComponent<RectTransform>());
        AssignInt(indexPanel, "contentBottomPadding", 1);

        AssignReference(detailPanel, "cardImage", detailCard);
        AssignReference(detailPanel, "cardBackgroundImage", detailCardBackground);
        AssignReference(detailPanel, "previousButtonImage", detailPrevious);
        AssignReference(detailPanel, "previousButton", detailPreviousButton);
        AssignReference(detailPanel, "nextButtonImage", detailNext);
        AssignReference(detailPanel, "nextButton", detailNextButton);
        AssignReference(detailPanel, "titleTextField", detailTitle);
        AssignReference(detailPanel, "linesScrollArea", detailLinesScrollArea);
        AssignReference(detailPanel, "lineTextTemplate", detailLineTemplate);
        AssignInt(detailPanel, "indentationWidth", 25);
        AssignInt(detailPanel, "columnGap", 20);
        AssignInt(detailPanel, "contentBottomPadding", 4);
        AssignInt(detailPanel, "scrollStepOverlap", 1);
        AssignReference(
            detailPanel,
            "nextButtonUpTexture",
            LoadStrategyViewTexture("ui_strategyview_encyclopedia_window_next_button_up")
        );
        AssignReference(
            detailPanel,
            "nextButtonDisabledTexture",
            LoadStrategyViewTexture("ui_strategyview_encyclopedia_window_next_button_disabled")
        );
        AssignReference(
            detailPanel,
            "previousButtonUpTexture",
            LoadStrategyViewTexture("ui_strategyview_encyclopedia_window_previous_button_up")
        );
        AssignReference(
            detailPanel,
            "previousButtonDisabledTexture",
            LoadStrategyViewTexture("ui_strategyview_encyclopedia_window_previous_button_disabled")
        );

        buttons.SetAsLastSibling();
        GameObject saved = SaveGeneratedPrefabAsset(window, _encyclopediaWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<EncyclopediaWindowView>();
    }

    /// <summary>
    /// Authors a reusable manufacturing-lane card.
    /// </summary>
    /// <param name="parent">The Facility window transform.</param>
    /// <param name="name">The card object name.</param>
    /// <param name="cardY">The card source-space y-coordinate.</param>
    /// <param name="countTextY">The facility-count label y-coordinate.</param>
    /// <returns>The configured manufacturing-lane card.</returns>
    private static ManufacturingLaneCardView CreateManufacturingLaneCardView(
        Transform parent,
        string name,
        int cardY,
        int countTextY
    )
    {
        GameObject card = new GameObject(
            name,
            typeof(RectTransform),
            typeof(ManufacturingLaneCardView)
        );
        card.transform.SetParent(parent, false);
        ManufacturingLaneCardView view = EnableRuntimeComponent(
            card.GetComponent<ManufacturingLaneCardView>()
        );
        SetSourceRect(card.GetComponent<RectTransform>(), 0, 0, 226, 304);

        RawImage hitArea = CreatePanelImage(
            "HitAreaImage",
            card.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        hitArea.raycastTarget = true;
        SetSourceRect(hitArea.rectTransform, 55, cardY, 163, 74);
        CreateRawImage(
            "BaseCardImage",
            card.transform,
            _facilityManufacturingCardPreviewPath,
            55,
            cardY,
            _facilityManufacturingCardWidth,
            _facilityManufacturingCardHeight
        );
        RawImage stateCard = CreateRawImage(
            "StateCardImage",
            card.transform,
            null,
            55,
            cardY,
            _facilityManufacturingCardStateWidth,
            _facilityManufacturingCardStateHeight
        );
        RectTransform entitySlot = CreateChildLayer("EntitySlot", card.transform);
        SetSourceRect(entitySlot, 150, cardY + 16, 67, 48);
        RawImage entity = CreateRightCenteredRawImage("EntityImage", entitySlot, null);
        Image progress = CreateImage("ProgressFillImage", card.transform);
        progress.color = new Color32(255, 255, 84, 255);
        SetSourceRect(progress.rectTransform, 56, cardY + 70, 161, 4);

        TextMeshProUGUI title = CreateTextLabel("TitleTextField", card.transform);
        title.text = "Ship Construction";
        title.color = Color.black;
        title.fontSize = 11;
        title.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(title.rectTransform, 60, cardY, 150, 16);

        TextMeshProUGUI currentName = CreateTextLabel("CurrentNameTextField", card.transform);
        currentName.text = "Nebulon-B Frigate";
        currentName.color = Color.white;
        currentName.fontSize = 11;
        currentName.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(currentName.rectTransform, 60, cardY + 18, 130, 16);

        TextMeshProUGUI currentCount = CreateTextLabel("CurrentCountTextField", card.transform);
        currentCount.text = "Building 1";
        currentCount.color = Color.white;
        currentCount.fontSize = 11;
        currentCount.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(currentCount.rectTransform, 60, cardY + 48, 130, 16);

        TextMeshProUGUI empty = CreateTextLabel("EmptyTextField", card.transform);
        empty.text = "No Ships are being built";
        empty.color = Color.white;
        empty.fontSize = 11;
        empty.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(empty.rectTransform, 60, cardY + 18, 150, 16);

        TextMeshProUGUI destination = CreateTextLabel("DestinationTextField", card.transform);
        destination.text = "Destination: Corellia";
        destination.color = Color.white;
        destination.fontSize = 11;
        destination.alignment = TextAlignmentOptions.TopLeft;
        destination.overflowMode = TextOverflowModes.Ellipsis;
        SetSourceRect(destination.rectTransform, 60, cardY + 58, 150, 16);

        RawImage destinationLink = CreateRawImage(
            "DestinationLinkImage",
            card.transform,
            _openLocationButtonPreviewPath,
            200,
            cardY + 58,
            10,
            10
        );
        Button destinationLinkButton = CreateButton(destinationLink);
        ConfigureLocationLinkButton(destinationLinkButton);

        TextMeshProUGUI facilityCount = CreateTextLabel("FacilityCountTextField", card.transform);
        facilityCount.text = "1:3";
        facilityCount.color = Color.white;
        facilityCount.fontSize = 14;
        facilityCount.alignment = TextAlignmentOptions.Center;
        SetSourceRect(facilityCount.rectTransform, 6, countTextY, 46, 16);

        AssignReference(view, "hitAreaImage", hitArea);
        AssignReference(view, "stateCardImage", stateCard);
        AssignReference(view, "entityImage", entity);
        AssignReference(view, "progressFillImage", progress);
        AssignReference(view, "titleTextField", title);
        AssignReference(view, "currentNameTextField", currentName);
        AssignReference(view, "currentCountTextField", currentCount);
        AssignReference(view, "emptyTextField", empty);
        AssignReference(view, "destinationTextField", destination);
        AssignReference(view, "destinationLinkImage", destinationLink);
        AssignReference(
            view,
            "destinationLinkPressVisual",
            destinationLink.GetComponent<RawImagePressVisual>()
        );
        AssignReference(view, "destinationLinkButton", destinationLinkButton);
        AssignReference(
            view,
            "destinationLinkUpTexture",
            LoadTexture(_openLocationButtonPreviewPath)
        );
        AssignReference(
            view,
            "destinationLinkDownTexture",
            LoadTexture(_openLocationButtonDownPreviewPath)
        );
        AssignReference(view, "facilityCountTextField", facilityCount);
        card.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors the Facility window's reusable inventory item template.
    /// </summary>
    /// <param name="parent">The inventory container transform.</param>
    /// <returns>The configured inventory item template.</returns>
    private static FacilityInventoryItemView CreateFacilityInventoryItemTemplate(Transform parent)
    {
        GameObject item = new GameObject(
            "InventoryItemTemplate",
            typeof(RectTransform),
            typeof(FacilityInventoryItemView)
        );
        item.transform.SetParent(parent, false);
        FacilityInventoryItemView view = EnableRuntimeComponent(
            item.GetComponent<FacilityInventoryItemView>()
        );
        SetSourceRect(item.GetComponent<RectTransform>(), 10, 82, 67, 40);

        RawImage hitArea = CreatePanelImage(
            "HitAreaImage",
            item.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        hitArea.raycastTarget = true;
        SetSourceRect(hitArea.rectTransform, 0, 0, 67, 40);
        RawImage itemImage = CreateRawButton(
            "ItemImage",
            item.transform,
            _facilityInventoryItemPreviewPath
        );
        SetSourceRect(itemImage.rectTransform, 0, 0, 67, 40);
        RawImage selectionImage = CreateRawButton("SelectionImage", item.transform, null);
        SetSourceRect(selectionImage.rectTransform, 0, 0, 67, 40);

        AssignReference(view, "hitAreaImage", hitArea);
        AssignReference(view, "itemImage", itemImage);
        AssignReference(view, "selectionImage", selectionImage);
        AddTemplateLayoutElement(item.GetComponent<RectTransform>());
        item.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors the reusable confirmation window prefab.
    /// </summary>
    /// <returns>The generated confirmation window view.</returns>
    private static ConfirmDialogWindowView BuildConfirmDialogWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_confirmDialogWindowPrefabPath));

        GameObject window = new GameObject(
            "ConfirmDialogWindow",
            typeof(RectTransform),
            typeof(UIWindow)
        );
        window.SetActive(false);
        UIWindow windowShell = window.GetComponent<UIWindow>();
        ConfirmDialogWindowView view = EnableRuntimeComponent(
            window.AddComponent<ConfirmDialogWindowView>()
        );
        ConfigureWindowRoot(windowShell);
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, 424, 331);

        RawImage background = CreateRawImage(
            "BackgroundImage",
            window.transform,
            PreviewTheme?.ConfirmDialogTheme?.BackgroundImagePath,
            0,
            0
        );
        background.raycastTarget = true;

        RawImage title = CreateRawImage(
            "TitleImage",
            window.transform,
            PreviewTheme?.ConfirmDialogTheme?.MoveTitleImagePath,
            12,
            30
        );
        title.raycastTarget = true;
        ConfigureWindowDragHandle(title.gameObject, windowShell);

        RawImage confirmButton = CreateRawImage(
            "ConfirmButtonImage",
            window.transform,
            _confirmButtonPreviewPath,
            355,
            244
        );
        Button confirmButtonComponent = CreateButton(confirmButton);
        RawImagePressVisual confirmButtonPressVisual =
            confirmButton.GetComponent<RawImagePressVisual>();
        RawImage cancelButton = CreateRawImage(
            "CancelButtonImage",
            window.transform,
            _cancelButtonPreviewPath,
            355,
            281
        );
        Button cancelButtonComponent = CreateButton(cancelButton);
        RawImagePressVisual cancelButtonPressVisual =
            cancelButton.GetComponent<RawImagePressVisual>();

        ScrollAreaView linesScrollArea = CreateScrollAreaView(
            window.transform,
            "LinesScrollArea",
            30,
            242,
            317,
            72,
            0,
            2,
            300,
            70,
            304,
            0,
            13,
            70,
            out RectTransform linesContent
        );

        TextMeshProUGUI lineTemplate = CreateTextLabel("LineTemplate", linesContent);
        lineTemplate.text = "ConfirmLine";
        lineTemplate.color = Color.white;
        lineTemplate.fontSize = 13;
        lineTemplate.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(lineTemplate.rectTransform, 0, 5, 300, 15);
        lineTemplate.gameObject.SetActive(false);

        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "titleImage", title);
        AssignReference(view, "confirmButtonImage", confirmButton);
        AssignReference(view, "cancelButtonImage", cancelButton);
        AssignReference(view, "confirmButton", confirmButtonComponent);
        AssignReference(view, "cancelButton", cancelButtonComponent);
        AssignReference(view, "confirmButtonPressVisual", confirmButtonPressVisual);
        AssignReference(view, "cancelButtonPressVisual", cancelButtonPressVisual);
        AssignReference(view, "linesScrollArea", linesScrollArea);
        AssignReference(view, "lineTemplate", lineTemplate);
        AssignReference(view, "confirmButtonUpTexture", LoadTexture(_confirmButtonPreviewPath));
        AssignReference(
            view,
            "confirmButtonDownTexture",
            LoadTexture(_confirmButtonDownPreviewPath)
        );
        AssignReference(view, "cancelButtonUpTexture", LoadTexture(_cancelButtonPreviewPath));
        AssignReference(view, "cancelButtonDownTexture", LoadTexture(_cancelButtonDownPreviewPath));

        window.SetActive(true);
        GameObject saved = SaveGeneratedPrefabAsset(window, _confirmDialogWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<ConfirmDialogWindowView>();
    }

    /// <summary>
    /// Authors the battle-alert and battle-result window prefab.
    /// </summary>
    /// <returns>The generated battle-alert window view.</returns>
    private static BattleAlertWindowView BuildBattleAlertWindowPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_battleAlertWindowPrefabPath));

        GameObject window = new GameObject(
            "BattleAlertWindow",
            typeof(RectTransform),
            typeof(UIWindow)
        );
        window.SetActive(false);
        BattleAlertWindowView view = EnableRuntimeComponent(
            window.AddComponent<BattleAlertWindowView>()
        );
        ConfigureWindowRoot(window.GetComponent<UIWindow>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, 470, 331);
        BattleAlertWindowTheme theme = PreviewTheme?.StrategyWindows?.BattleAlert;

        RawImage panelBackground = CreateRawImage(
            "PanelBackgroundImage",
            window.transform,
            theme?.SummaryBackgroundImagePath,
            12,
            13
        );

        RawImage frame = CreateRawImage(
            "FrameImage",
            window.transform,
            theme?.FrameImagePath,
            0,
            0
        );
        frame.raycastTarget = true;

        TextMeshProUGUI title = CreateTextLabel("TitleTextField", window.transform);
        title.text = "Battle at System";
        title.color = Color.white;
        title.fontSize = 18;
        title.fontStyle = FontStyles.Bold;
        title.alignment = TextAlignmentOptions.Top;
        title.textWrappingMode = TextWrappingModes.NoWrap;
        title.overflowMode = TextOverflowModes.Overflow;
        SetSourceRect(title.rectTransform, 32, 28, 358, 22);

        TextMeshProUGUI header = CreateTextLabel("HeaderTextField", window.transform);
        header.text = "Battle Summary";
        header.color = Color.white;
        header.fontSize = 18;
        header.fontStyle = FontStyles.Bold;
        header.alignment = TextAlignmentOptions.Top;
        header.textWrappingMode = TextWrappingModes.NoWrap;
        header.overflowMode = TextOverflowModes.Overflow;
        SetSourceRect(header.rectTransform, 32, 54, 358, 20);

        TextMeshProUGUI summary = CreateTextLabel("SummaryTextField", window.transform);
        summary.text = "The attacking fleet has entered the system.";
        summary.color = Color.white;
        summary.fontSize = 12;
        summary.fontStyle = FontStyles.Bold;
        summary.alignment = TextAlignmentOptions.Top;
        summary.textWrappingMode = TextWrappingModes.Normal;
        summary.overflowMode = TextOverflowModes.Overflow;
        SetSourceRect(summary.rectTransform, 42, 232, 338, 60);

        ScrollAreaView rowsScrollArea = CreateScrollAreaView(
            window.transform,
            "RowsScrollArea",
            32,
            70,
            358,
            186,
            0,
            6,
            358,
            180,
            316,
            0,
            13,
            180,
            out RectTransform rowsContent
        );
        rowsScrollArea.gameObject.SetActive(false);
        ConfigureVerticalContent(rowsContent);
        BattleAlertRowView rowTemplate = CreateBattleAlertRowTemplate(rowsContent);

        const int standardColumnWidth = 165;
        const int personnelColumnWidth = 110;
        const int scrollbarWidth = 13;
        RectInt resultTable = new RectInt(37, 136, 347, 166);
        TextMeshProUGUI resultPlanetaryTitle = CreateBattleResultText(
            "ResultPlanetaryTitleTextField",
            window.transform,
            "Battle at System",
            new RectInt(12, 13, 400, 28),
            24,
            TextAlignmentOptions.Top
        );
        resultPlanetaryTitle.GetComponent<Shadow>().enabled = false;
        TextMeshProUGUI resultFleetTitle = CreateBattleResultText(
            "ResultFleetTitleTextField",
            window.transform,
            "Battle at System",
            new RectInt(12, 17, 400, 28),
            24,
            TextAlignmentOptions.Top
        );
        resultFleetTitle.GetComponent<Shadow>().enabled = false;
        const int summaryWidth = 374;
        const int summaryHeight = 97;
        ScrollAreaView resultSummaryScrollArea = CreateScrollAreaView(
            window.transform,
            "ResultSummaryScrollArea",
            25,
            212,
            summaryWidth,
            summaryHeight,
            0,
            0,
            summaryWidth - scrollbarWidth,
            summaryHeight,
            summaryWidth - scrollbarWidth,
            0,
            scrollbarWidth,
            summaryHeight,
            out RectTransform resultSummaryContent
        );
        resultSummaryScrollArea.gameObject.SetActive(false);
        TextMeshProUGUI resultSummary = CreateBattleResultText(
            "ResultSummaryTextField",
            resultSummaryContent,
            "Battle summary",
            new RectInt(0, 0, summaryWidth - scrollbarWidth - 2, summaryHeight),
            16,
            TextAlignmentOptions.TopLeft
        );
        resultSummary.textWrappingMode = TextWrappingModes.Normal;
        resultSummary.overflowMode = TextOverflowModes.Overflow;
        TextMeshProUGUI resultDirectPrompt = CreateBattleResultText(
            "ResultDirectPromptTextField",
            window.transform,
            "Select one of the following buttons to close this display and go directly to...",
            new RectInt(29, 128, 366, 48),
            16,
            TextAlignmentOptions.BottomLeft
        );
        resultDirectPrompt.textWrappingMode = TextWrappingModes.Normal;
        TextMeshProUGUI resultPlanetaryForceHeader = CreateBattleResultText(
            "ResultPlanetaryForceHeaderTextField",
            window.transform,
            "Forces",
            new RectInt(12, 38, 400, 19),
            16,
            TextAlignmentOptions.Center
        );
        TextMeshProUGUI resultFleetForceHeader = CreateBattleResultText(
            "ResultFleetForceHeaderTextField",
            window.transform,
            "Forces",
            new RectInt(12, 40, 400, 19),
            16,
            TextAlignmentOptions.Center
        );
        TextMeshProUGUI resultFleetFilters = CreateBattleResultText(
            "ResultFleetFiltersTextField",
            window.transform,
            "Filters",
            new RectInt(82, 69, 44, 18),
            14,
            TextAlignmentOptions.Left
        );
        TextMeshProUGUI resultPlanetaryTableTitle = CreateBattleResultText(
            "ResultPlanetaryTableTitleTextField",
            window.transform,
            "Capital Ships",
            new RectInt(resultTable.x + 2, 100, resultTable.width - 4, 17),
            14,
            TextAlignmentOptions.Left
        );
        TextMeshProUGUI resultFleetTableTitle = CreateBattleResultText(
            "ResultFleetTableTitleTextField",
            window.transform,
            "Capital Ships",
            new RectInt(resultTable.x + 2, 100, resultTable.width - 4, 17),
            14,
            TextAlignmentOptions.Left
        );
        RectInt standardHeader = new RectInt(resultTable.x, 118, standardColumnWidth, 16);
        RectInt personnelHeader = new RectInt(resultTable.x, 118, personnelColumnWidth, 16);
        TextMeshProUGUI[] resultPlanetaryStandardColumnHeaders = CreateBattleResultColumnHeaders(
            "ResultPlanetary",
            window.transform,
            standardHeader,
            "Operational",
            "Destroyed"
        );
        TextMeshProUGUI[] resultFleetStandardColumnHeaders = CreateBattleResultColumnHeaders(
            "ResultFleet",
            window.transform,
            standardHeader,
            "Operational",
            "Destroyed"
        );
        TextMeshProUGUI[] resultPlanetaryPersonnelColumnHeaders = CreateBattleResultColumnHeaders(
            "ResultPlanetary",
            window.transform,
            personnelHeader,
            "Survivors",
            "Captured",
            "Killed"
        );
        TextMeshProUGUI[] resultFleetPersonnelColumnHeaders = CreateBattleResultColumnHeaders(
            "ResultFleet",
            window.transform,
            personnelHeader,
            "Survivors",
            "Captured",
            "Killed"
        );
        TextMeshProUGUI[] resultDetailTextFields =
        {
            resultPlanetaryForceHeader,
            resultFleetForceHeader,
            resultFleetFilters,
            resultPlanetaryTableTitle,
            resultFleetTableTitle,
        };
        foreach (TextMeshProUGUI textField in resultDetailTextFields)
            textField.GetComponent<Shadow>().enabled = false;

        ScrollAreaView resultRowsScrollArea = CreateScrollAreaView(
            window.transform,
            "ResultRowsScrollArea",
            resultTable.x,
            resultTable.y,
            resultTable.width,
            resultTable.height,
            0,
            0,
            resultTable.width,
            resultTable.height,
            resultTable.width - scrollbarWidth,
            0,
            scrollbarWidth,
            resultTable.height,
            out RectTransform resultRowsContent
        );
        resultRowsScrollArea.gameObject.SetActive(false);
        RectTransform resultStandardOperationalColumn = CreateSourceRectLayer(
            "ResultStandardOperationalColumn",
            resultRowsContent,
            standardColumnWidth,
            resultTable.height
        );
        RectTransform resultStandardDestroyedColumn = CreateSourceRectLayer(
            "ResultStandardDestroyedColumn",
            resultRowsContent,
            standardColumnWidth,
            resultTable.height
        );
        SetSourceRect(
            resultStandardDestroyedColumn,
            standardColumnWidth,
            0,
            standardColumnWidth,
            resultTable.height
        );
        RectTransform resultPersonnelOperationalColumn = CreateSourceRectLayer(
            "ResultPersonnelOperationalColumn",
            resultRowsContent,
            personnelColumnWidth,
            resultTable.height
        );
        RectTransform resultPersonnelDestroyedColumn = CreateSourceRectLayer(
            "ResultPersonnelDestroyedColumn",
            resultRowsContent,
            personnelColumnWidth,
            resultTable.height
        );
        SetSourceRect(
            resultPersonnelDestroyedColumn,
            personnelColumnWidth * 2,
            0,
            personnelColumnWidth,
            resultTable.height
        );

        RectTransform resultLayoutTemplates = CreateChildLayer(
            "ResultLayoutTemplates",
            window.transform
        );
        resultLayoutTemplates.gameObject.SetActive(false);
        RectTransform resultItemsScrollPaddingTemplate = CreateChildLayer(
            "ResultItemsScrollPaddingTemplate",
            resultLayoutTemplates
        );
        SetSourceRect(resultItemsScrollPaddingTemplate, 0, 0, 1, 18);
        BattleResultItemView resultStandardItemTemplate = CreateBattleResultItemTemplate(
            resultLayoutTemplates,
            "ResultStandardItemTemplate",
            new RectInt(0, 0, standardColumnWidth, 70),
            new RectInt(21, 4, standardColumnWidth - 42, 50),
            14
        );
        BattleResultItemView resultPersonnelItemTemplate = CreateBattleResultItemTemplate(
            resultLayoutTemplates,
            "ResultPersonnelItemTemplate",
            new RectInt(0, 0, personnelColumnWidth, 50),
            new RectInt(0, 2, personnelColumnWidth, 32),
            12
        );

        WindowButtonImageTheme[] viewButtonThemes =
        {
            theme?.SummaryButton,
            theme?.FirstForcesButton,
            theme?.SecondForcesButton,
            theme?.SystemAssetsButton,
        };
        string[] viewButtonNames =
        {
            "SummaryButtonImage",
            "FirstForcesButtonImage",
            "SecondForcesButtonImage",
            "SystemAssetsButtonImage",
        };
        List<RawImage> viewButtonImages = new List<RawImage>();
        List<RawImagePressVisual> viewButtonPressVisuals = new List<RawImagePressVisual>();
        List<Button> viewButtons = new List<Button>();
        for (int i = 0; i < viewButtonThemes.Length; i++)
        {
            RawImage image = CreateBattleAlertButtonImage(
                viewButtonNames[i],
                window.transform,
                viewButtonThemes[i],
                418,
                21 + i * 60,
                41,
                41
            );
            viewButtonImages.Add(image);
            viewButtons.Add(CreateButton(image));
            viewButtonPressVisuals.Add(image.GetComponent<RawImagePressVisual>());
        }

        WindowButtonImageTheme[] commandButtonThemes =
        {
            theme?.RetreatButton,
            theme?.AutoResolveButton,
            theme?.TakeCommandButton,
        };
        string[] commandButtonNames =
        {
            "RetreatButtonImage",
            "AutoResolveButtonImage",
            "TakeCommandButtonImage",
        };
        int[] commandButtonFallbackXs = { 12, 146, 280 };
        string[] commandButtonLabels = { "Retreat", "Run Simulation", "Take Command" };
        List<RawImage> commandButtonImages = new List<RawImage>();
        List<RawImagePressVisual> commandButtonPressVisuals = new List<RawImagePressVisual>();
        List<Button> commandButtons = new List<Button>();
        List<TextMeshProUGUI> commandButtonFallbackLabels = new List<TextMeshProUGUI>();
        for (int i = 0; i < commandButtonThemes.Length; i++)
        {
            RawImage image = CreateBattleAlertButtonImage(
                commandButtonNames[i],
                window.transform,
                commandButtonThemes[i],
                commandButtonFallbackXs[i],
                296,
                134,
                27
            );
            commandButtonImages.Add(image);
            Button commandButton = CreateButton(image);
            CommonUIPrefabBuilder.CreateSelectionFrame(image.rectTransform);
            commandButtons.Add(commandButton);
            commandButtonPressVisuals.Add(image.GetComponent<RawImagePressVisual>());
            TextMeshProUGUI fallbackLabel = CreateTextLabel("FallbackLabel", image.transform);
            fallbackLabel.text = commandButtonLabels[i];
            fallbackLabel.fontSize = 14;
            fallbackLabel.alignment = TextAlignmentOptions.Center;
            fallbackLabel.raycastTarget = false;
            UILayout.SetStretch(fallbackLabel.rectTransform);
            fallbackLabel.gameObject.SetActive(false);
            commandButtonFallbackLabels.Add(fallbackLabel);
        }

        RawImage unavailableBackground = CreatePanelImage(
            "TakeCommandUnavailable",
            window.transform,
            new Color(0f, 0f, 0f, 0.82f)
        );
        SetSourceRect(unavailableBackground.rectTransform, 144, 276, 268, 17);
        TextMeshProUGUI unavailableText = CreateTextLabel(
            "TakeCommandUnavailableText",
            unavailableBackground.transform
        );
        unavailableText.fontSize = 11;
        unavailableText.color = Color.white;
        unavailableText.richText = false;
        unavailableText.alignment = TextAlignmentOptions.MidlineRight;
        unavailableText.textWrappingMode = TextWrappingModes.NoWrap;
        unavailableText.overflowMode = TextOverflowModes.Ellipsis;
        SetSourceRect(unavailableText.rectTransform, 6, 0, 256, 17);
        unavailableBackground.gameObject.SetActive(false);

        RawImage resultCloseButtonImage = CreateBattleAlertButtonImage(
            "ResultCloseButtonImage",
            window.transform,
            theme?.ResultCloseButton,
            423,
            25,
            32,
            31
        );
        Button resultCloseButton = CreateButton(resultCloseButtonImage);
        RawImagePressVisual resultCloseButtonPressVisual =
            resultCloseButtonImage.GetComponent<RawImagePressVisual>();
        resultCloseButtonImage.gameObject.SetActive(false);

        WindowButtonImageTheme[] resultCategoryButtonThemes =
        {
            theme?.ResultCapitalShipsButton,
            theme?.ResultStarfightersButton,
            theme?.ResultManufacturingButton,
            theme?.ResultDefenseButton,
            theme?.ResultTroopsButton,
            theme?.ResultPersonnelButton,
        };
        SourceRectLayout[] resultCategoryButtonLayouts =
        {
            theme?.PlanetaryResultCapitalShipsLayout,
            theme?.PlanetaryResultStarfightersLayout,
            theme?.PlanetaryResultManufacturingLayout,
            theme?.PlanetaryResultDefenseLayout,
            theme?.PlanetaryResultTroopsLayout,
            theme?.PlanetaryResultPersonnelLayout,
        };
        string[] resultCategoryButtonNames =
        {
            "ResultCapitalShipsButtonImage",
            "ResultStarfightersButtonImage",
            "ResultManufacturingButtonImage",
            "ResultDefenseButtonImage",
            "ResultTroopsButtonImage",
            "ResultPersonnelButtonImage",
        };
        List<RawImage> resultCategoryButtonImages = new List<RawImage>();
        List<RawImagePressVisual> resultCategoryButtonPressVisuals =
            new List<RawImagePressVisual>();
        List<Button> resultCategoryButtons = new List<Button>();
        for (int i = 0; i < resultCategoryButtonThemes.Length; i++)
        {
            RectInt bounds = BattleResultCategoryCatalog.GetDefaultButtonBounds(true, i);
            SourceRectLayout layout = resultCategoryButtonLayouts[i];
            string path = resultCategoryButtonThemes[i]?.UpImagePath;
            RawImage image =
                layout != null
                    ? CreateRawImage(resultCategoryButtonNames[i], window.transform, path, layout)
                    : CreateRawImage(
                        resultCategoryButtonNames[i],
                        window.transform,
                        path,
                        bounds.x,
                        bounds.y,
                        bounds.width,
                        bounds.height
                    );
            resultCategoryButtonImages.Add(image);
            resultCategoryButtons.Add(CreateButton(image));
            resultCategoryButtonPressVisuals.Add(image.GetComponent<RawImagePressVisual>());
            image.gameObject.SetActive(false);
        }

        WindowButtonImageTheme[] resultDirectButtonThemes =
        {
            theme?.ResultDirectSectorButton,
            theme?.ResultDirectFleetButton,
        };
        string[] resultDirectButtonNames =
        {
            "ResultDirectSectorButtonImage",
            "ResultDirectFleetButtonImage",
        };
        int[] resultDirectButtonFallbackXs = { 29, 226 };
        List<RawImage> resultDirectButtonImages = new List<RawImage>();
        List<RawImagePressVisual> resultDirectButtonPressVisuals = new List<RawImagePressVisual>();
        List<Button> resultDirectButtons = new List<Button>();
        for (int i = 0; i < resultDirectButtonThemes.Length; i++)
        {
            RawImage image = CreateBattleAlertButtonImage(
                resultDirectButtonNames[i],
                window.transform,
                resultDirectButtonThemes[i],
                resultDirectButtonFallbackXs[i],
                182,
                169,
                96
            );
            resultDirectButtonImages.Add(image);
            resultDirectButtons.Add(CreateButton(image));
            resultDirectButtonPressVisuals.Add(image.GetComponent<RawImagePressVisual>());
            image.gameObject.SetActive(false);
        }

        AssignReference(view, "panelBackgroundImage", panelBackground);
        AssignReference(view, "frameImage", frame);
        AssignReference(view, "titleTextField", title);
        AssignReference(view, "headerTextField", header);
        AssignReference(view, "summaryTextField", summary);
        AssignReference(view, "rowsScrollArea", rowsScrollArea);
        AssignReference(view, "rowTemplate", rowTemplate);
        AssignReference(view, "resultPlanetaryTitleTextField", resultPlanetaryTitle);
        AssignReference(view, "resultFleetTitleTextField", resultFleetTitle);
        AssignReference(view, "resultSummaryScrollArea", resultSummaryScrollArea);
        AssignReference(view, "resultSummaryTextField", resultSummary);
        AssignReference(view, "resultDirectPromptTextField", resultDirectPrompt);
        AssignReference(view, "resultPlanetaryForceHeaderTextField", resultPlanetaryForceHeader);
        AssignReference(view, "resultFleetForceHeaderTextField", resultFleetForceHeader);
        AssignReference(view, "resultFleetFiltersTextField", resultFleetFilters);
        AssignReference(view, "resultPlanetaryTableTitleTextField", resultPlanetaryTableTitle);
        AssignReference(view, "resultFleetTableTitleTextField", resultFleetTableTitle);
        AssignReferenceArray(
            view,
            "resultPlanetaryStandardColumnHeaderTextFields",
            resultPlanetaryStandardColumnHeaders
        );
        AssignReferenceArray(
            view,
            "resultFleetStandardColumnHeaderTextFields",
            resultFleetStandardColumnHeaders
        );
        AssignReferenceArray(
            view,
            "resultPlanetaryPersonnelColumnHeaderTextFields",
            resultPlanetaryPersonnelColumnHeaders
        );
        AssignReferenceArray(
            view,
            "resultFleetPersonnelColumnHeaderTextFields",
            resultFleetPersonnelColumnHeaders
        );
        AssignReference(view, "resultRowsScrollArea", resultRowsScrollArea);
        AssignReference(view, "resultStandardOperationalColumn", resultStandardOperationalColumn);
        AssignReference(view, "resultStandardDestroyedColumn", resultStandardDestroyedColumn);
        AssignReference(view, "resultPersonnelOperationalColumn", resultPersonnelOperationalColumn);
        AssignReference(view, "resultPersonnelDestroyedColumn", resultPersonnelDestroyedColumn);
        AssignReference(view, "resultStandardItemTemplate", resultStandardItemTemplate);
        AssignReference(view, "resultPersonnelItemTemplate", resultPersonnelItemTemplate);
        AssignReference(view, "resultItemsScrollPaddingTemplate", resultItemsScrollPaddingTemplate);
        AssignReferenceArray(view, "viewButtonImages", viewButtonImages);
        AssignReferenceArray(view, "viewButtonPressVisuals", viewButtonPressVisuals);
        AssignReferenceArray(view, "viewButtons", viewButtons);
        AssignReferenceArray(view, "commandButtonImages", commandButtonImages);
        AssignReferenceArray(view, "commandButtonPressVisuals", commandButtonPressVisuals);
        AssignReferenceArray(view, "commandButtons", commandButtons);
        AssignReferenceArray(view, "commandButtonFallbackLabels", commandButtonFallbackLabels);
        AssignReference(view, "takeCommandUnavailableTextField", unavailableText);
        AssignReference(view, "resultCloseButtonImage", resultCloseButtonImage);
        AssignReference(view, "resultCloseButtonPressVisual", resultCloseButtonPressVisual);
        AssignReference(view, "resultCloseButton", resultCloseButton);
        AssignReferenceArray(view, "resultCategoryButtonImages", resultCategoryButtonImages);
        AssignReferenceArray(
            view,
            "resultCategoryButtonPressVisuals",
            resultCategoryButtonPressVisuals
        );
        AssignReferenceArray(view, "resultCategoryButtons", resultCategoryButtons);
        AssignReferenceArray(view, "resultDirectButtonImages", resultDirectButtonImages);
        AssignReferenceArray(
            view,
            "resultDirectButtonPressVisuals",
            resultDirectButtonPressVisuals
        );
        AssignReferenceArray(view, "resultDirectButtons", resultDirectButtons);

        window.SetActive(true);
        GameObject saved = SaveGeneratedPrefabAsset(window, _battleAlertWindowPrefabPath);
        Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<BattleAlertWindowView>();
    }

    /// <summary>
    /// Authors the shared action prompt used when tactical artwork cannot load.
    /// </summary>
    /// <param name="parent">The strategy modal window layer.</param>
    /// <returns>The hidden window template for battle entry recovery.</returns>
    private static ActionDialogView CreateTacticalLaunchDialog(Transform parent)
    {
        GameObject root = new GameObject(
            "TacticalLaunchDialogTemplate",
            typeof(RectTransform),
            typeof(UIWindow)
        );
        root.SetActive(false);
        root.transform.SetParent(parent, false);
        SetSourceRect((RectTransform)root.transform, 0, 0, 392, 150);
        ConfigureWindowRoot(root.GetComponent<UIWindow>());
        ActionDialogView view = EnableRuntimeComponent(root.AddComponent<ActionDialogView>());
        RawImage panel = CreatePanelImage("Panel", root.transform, new Color32(25, 30, 42, 255));
        RectTransform rect = panel.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(392, 150);
        panel.raycastTarget = true;
        TextMeshProUGUI message = CreateTextLabel("Message", panel.transform);
        message.fontSize = 15;
        message.alignment = TextAlignmentOptions.TopLeft;
        message.textWrappingMode = TextWrappingModes.Normal;
        AssignReference(view, "message", message);
        AssignReference(
            view,
            "primaryButton",
            CreateChoice("Primary", new Color32(54, 81, 112, 255))
        );
        AssignReference(
            view,
            "secondaryButton",
            CreateChoice("Secondary", new Color32(52, 58, 71, 255))
        );
        AssignReference(view, "cancelButton", CreateChoice("Cancel", new Color32(52, 58, 71, 255)));
        return view;

        Button CreateChoice(string name, Color32 color)
        {
            RawImage image = CreatePanelImage(name, panel.transform, color);
            SetSourceRect(image.rectTransform, 0, 0, 120, 32);
            image.raycastTarget = true;
            Button button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            TextMeshProUGUI label = CreateTextLabel("Label", image.transform);
            label.fontSize = 13;
            label.alignment = TextAlignmentOptions.Center;
            UILayout.SetStretch(label.rectTransform);
            CommonUIPrefabBuilder.CreateSelectionFrame(image.rectTransform);
            return button;
        }
    }

    /// <summary>
    /// Authors one battle-alert button image from themed or fallback source bounds.
    /// </summary>
    /// <param name="name">The authored image object name.</param>
    /// <param name="parent">The authored image parent.</param>
    /// <param name="theme">The applicable button theme.</param>
    /// <param name="fallbackX">The fallback horizontal source coordinate.</param>
    /// <param name="fallbackY">The fallback vertical source coordinate.</param>
    /// <param name="fallbackWidth">The fallback source width.</param>
    /// <param name="fallbackHeight">The fallback source height.</param>
    /// <returns>The authored button image.</returns>
    private static RawImage CreateBattleAlertButtonImage(
        string name,
        Transform parent,
        WindowButtonImageTheme theme,
        int fallbackX,
        int fallbackY,
        int fallbackWidth,
        int fallbackHeight
    )
    {
        if (theme?.SourceLayout != null)
            return CreateRawImage(name, parent, theme.UpImagePath, theme.SourceLayout);

        return CreateRawImage(
            name,
            parent,
            theme?.UpImagePath,
            fallbackX,
            fallbackY,
            fallbackWidth,
            fallbackHeight
        );
    }

    /// <summary>
    /// Authors the battle-alert list's reusable row template.
    /// </summary>
    /// <param name="parent">The battle-alert row container.</param>
    /// <returns>The configured battle-alert row template.</returns>
    private static BattleAlertRowView CreateBattleAlertRowTemplate(Transform parent)
    {
        GameObject row = new GameObject(
            "RowTemplate",
            typeof(RectTransform),
            typeof(BattleAlertRowView)
        );
        row.transform.SetParent(parent, false);
        SetSourceRect(row.GetComponent<RectTransform>(), 0, 0, 358, 34);
        RectTransform iconSlot = CreateSourceRectLayer("IconSlot", row.transform, 165, 34);
        SetSourceRect(iconSlot, 0, 0, 165, 34);
        RawImage icon = CreateRawImage("IconImage", row.transform, null, 0, 0);
        SetSourceRect(icon.rectTransform, 0, 0, 165, 34);
        TextMeshProUGUI text = CreateTextLabel("TextField", row.transform);
        text.text = "Combat row";
        text.color = Color.white;
        text.fontSize = 12;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        SetSourceRect(text.rectTransform, 0, 9, 358, 16);

        BattleAlertRowView view = EnableRuntimeComponent(row.GetComponent<BattleAlertRowView>());
        AssignReference(view, "iconSlot", iconSlot);
        AssignReference(view, "iconImage", icon);
        AssignReference(view, "textField", text);
        AssignFloat(view, "iconTextGap", 5);
        AddTemplateLayoutElement(row.GetComponent<RectTransform>());
        row.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors one initially hidden battle-result text element.
    /// </summary>
    /// <param name="name">The text object name.</param>
    /// <param name="parent">The owning result transform.</param>
    /// <param name="previewText">The preview text.</param>
    /// <param name="rect">The source-space text rectangle.</param>
    /// <param name="fontSize">The authored font size.</param>
    /// <param name="alignment">The authored text alignment.</param>
    /// <returns>The configured text element.</returns>
    private static TextMeshProUGUI CreateBattleResultText(
        string name,
        Transform parent,
        string previewText,
        RectInt rect,
        float fontSize,
        TextAlignmentOptions alignment
    )
    {
        TextMeshProUGUI text = CreateTextLabel(name, parent);
        text.text = previewText;
        text.color = Color.white;
        text.fontSize = fontSize;
        text.fontStyle = FontStyles.Normal;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        SetSourceRect(text.rectTransform, rect.x, rect.y, rect.width, rect.height);
        text.gameObject.SetActive(false);
        return text;
    }

    /// <summary>
    /// Authors the headers for equal-width columns in a battle-result table.
    /// </summary>
    /// <param name="prefix">The result layout's object name prefix.</param>
    /// <param name="parent">The owning result transform.</param>
    /// <param name="bounds">The first column header rectangle.</param>
    /// <param name="labels">The preview labels in column order.</param>
    /// <returns>The header text elements in column order.</returns>
    private static TextMeshProUGUI[] CreateBattleResultColumnHeaders(
        string prefix,
        Transform parent,
        RectInt bounds,
        params string[] labels
    )
    {
        TextMeshProUGUI[] headers = new TextMeshProUGUI[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            TextMeshProUGUI header = CreateBattleResultText(
                $"{prefix}{labels[i]}HeaderTextField",
                parent,
                labels[i],
                bounds,
                14,
                TextAlignmentOptions.Center
            );
            header.GetComponent<Shadow>().enabled = false;
            headers[i] = header;
            bounds.x += bounds.width;
        }

        return headers;
    }

    /// <summary>
    /// Authors a reusable battle-result item template.
    /// </summary>
    /// <param name="parent">The result-list transform.</param>
    /// <param name="name">The template object name.</param>
    /// <param name="itemRect">The item source-space rectangle.</param>
    /// <param name="imageRect">The result-image source-space rectangle.</param>
    /// <param name="nameFontSize">The font size supported by the column width.</param>
    /// <returns>The configured battle-result item template.</returns>
    private static BattleResultItemView CreateBattleResultItemTemplate(
        Transform parent,
        string name,
        RectInt itemRect,
        RectInt imageRect,
        int nameFontSize
    )
    {
        GameObject item = new GameObject(name, typeof(RectTransform), typeof(BattleResultItemView));
        item.transform.SetParent(parent, false);
        SetSourceRect(
            item.GetComponent<RectTransform>(),
            itemRect.x,
            itemRect.y,
            itemRect.width,
            itemRect.height
        );
        RectTransform imageSlot = CreateSourceRectLayer(
            "ImageSlot",
            item.transform,
            imageRect.width,
            imageRect.height
        );
        SetSourceRect(imageSlot, imageRect.x, imageRect.y, imageRect.width, imageRect.height);
        RawImage baseImage = CreateRawImage("BaseImage", item.transform, null, 0, 0);
        SetSourceRect(
            baseImage.rectTransform,
            imageRect.x,
            imageRect.y,
            imageRect.width,
            imageRect.height
        );
        RawImage withdrawingOverlay = CreateRawImage(
            "WithdrawingOverlayImage",
            item.transform,
            null,
            0,
            0
        );
        SetSourceRect(
            withdrawingOverlay.rectTransform,
            imageRect.x,
            imageRect.y,
            imageRect.width,
            imageRect.height
        );
        RawImage damagedOverlay = CreateRawImage("DamagedOverlayImage", item.transform, null, 0, 0);
        SetSourceRect(
            damagedOverlay.rectTransform,
            imageRect.x,
            imageRect.y,
            imageRect.width,
            imageRect.height
        );
        RawImage capturedOverlay = CreateRawImage(
            "CapturedOverlayImage",
            item.transform,
            null,
            0,
            0
        );
        SetSourceRect(
            capturedOverlay.rectTransform,
            imageRect.x,
            imageRect.y,
            imageRect.width,
            imageRect.height
        );

        TextMeshProUGUI nameText = CreateTextLabel("NameTextField", item.transform);
        nameText.text = "Corellian Corvette";
        nameText.color = Color.white;
        nameText.fontSize = nameFontSize;
        nameText.fontStyle = FontStyles.Normal;
        nameText.alignment = TextAlignmentOptions.Top;
        nameText.textWrappingMode = TextWrappingModes.NoWrap;
        nameText.overflowMode = TextOverflowModes.Ellipsis;
        nameText.GetComponent<Shadow>().enabled = false;
        SetSourceRect(
            nameText.rectTransform,
            0,
            imageRect.yMax,
            itemRect.width,
            itemRect.height - imageRect.yMax
        );
        TextMeshProUGUI emptyText = CreateTextLabel("EmptyTextField", item.transform);
        emptyText.text = "None";
        emptyText.color = Color.white;
        emptyText.fontSize = 14;
        emptyText.fontStyle = FontStyles.Normal;
        emptyText.alignment = TextAlignmentOptions.Center;
        emptyText.textWrappingMode = TextWrappingModes.NoWrap;
        emptyText.overflowMode = TextOverflowModes.Ellipsis;
        emptyText.GetComponent<Shadow>().enabled = false;
        SetSourceRect(emptyText.rectTransform, 0, 0, itemRect.width, itemRect.height);

        BattleResultItemView view = EnableRuntimeComponent(
            item.GetComponent<BattleResultItemView>()
        );
        AssignReference(view, "imageSlot", imageSlot);
        AssignReference(view, "baseImage", baseImage);
        AssignReference(view, "withdrawingOverlayImage", withdrawingOverlay);
        AssignReference(view, "damagedOverlayImage", damagedOverlay);
        AssignReference(view, "capturedOverlayImage", capturedOverlay);
        AssignReference(view, "nameTextField", nameText);
        AssignReference(view, "emptyTextField", emptyText);
        AddTemplateLayoutElement(item.GetComponent<RectTransform>());
        item.SetActive(false);
        return view;
    }

    /// <summary>
    /// Instantiates and configures a nested shared scroll-area prefab.
    /// </summary>
    /// <param name="parent">The generated parent transform.</param>
    /// <param name="name">The instance name.</param>
    /// <param name="x">The source-space root x-coordinate.</param>
    /// <param name="y">The source-space root y-coordinate.</param>
    /// <param name="width">The source-space root width.</param>
    /// <param name="height">The source-space root height.</param>
    /// <param name="viewportX">The source-space viewport x-coordinate.</param>
    /// <param name="viewportY">The source-space viewport y-coordinate.</param>
    /// <param name="viewportWidth">The source-space viewport width.</param>
    /// <param name="viewportHeight">The source-space viewport height.</param>
    /// <param name="scrollbarX">The source-space scrollbar x-coordinate.</param>
    /// <param name="scrollbarY">The source-space scrollbar y-coordinate.</param>
    /// <param name="scrollbarWidth">The source-space scrollbar width.</param>
    /// <param name="scrollbarHeight">The source-space scrollbar height.</param>
    /// <param name="contentRoot">The configured content root.</param>
    /// <returns>The nested shared scroll-area view.</returns>
    private static ScrollAreaView CreateScrollAreaView(
        Transform parent,
        string name,
        int x,
        int y,
        int width,
        int height,
        int viewportX,
        int viewportY,
        int viewportWidth,
        int viewportHeight,
        int scrollbarX,
        int scrollbarY,
        int scrollbarWidth,
        int scrollbarHeight,
        out RectTransform contentRoot
    )
    {
        return CommonUIPrefabBuilder.CreateScrollAreaView(
            _commonScrollAreaPrefabPath,
            parent,
            name,
            new RectInt(x, y, width, height),
            new RectInt(viewportX, viewportY, viewportWidth, viewportHeight),
            new RectInt(scrollbarX, scrollbarY, scrollbarWidth, scrollbarHeight),
            out contentRoot
        );
    }

    /// <summary>
    /// Adds fixed vertical-list layout behavior to generated content.
    /// </summary>
    /// <param name="contentRoot">The content transform.</param>
    /// <param name="spacing">The source-space spacing between children.</param>
    private static void ConfigureVerticalContent(RectTransform contentRoot, int spacing = 0)
    {
        VerticalLayoutGroup layout = contentRoot.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(0, 0, 0, 0);
        layout.spacing = spacing;
        layout.childControlWidth = false;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
    }

    /// <summary>
    /// Adds a fixed-column grid layout to generated content.
    /// </summary>
    /// <param name="contentRoot">The content transform.</param>
    /// <param name="cellWidth">The source-space cell width.</param>
    /// <param name="cellHeight">The source-space cell height.</param>
    /// <param name="columns">The fixed column count.</param>
    /// <returns>The configured grid layout.</returns>
    private static GridLayoutGroup ConfigureGridContent(
        RectTransform contentRoot,
        int cellWidth,
        int cellHeight,
        int columns
    )
    {
        GridLayoutGroup layout = contentRoot.gameObject.AddComponent<GridLayoutGroup>();
        layout.padding = new RectOffset(0, 0, 0, 0);
        layout.cellSize = new Vector2(cellWidth, cellHeight);
        layout.spacing = Vector2.zero;
        layout.startCorner = GridLayoutGroup.Corner.UpperLeft;
        layout.startAxis = GridLayoutGroup.Axis.Horizontal;
        layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        layout.constraintCount = columns;
        return layout;
    }

    /// <summary>
    /// Adds fixed preferred dimensions for a generated list template.
    /// </summary>
    /// <param name="template">The template component.</param>
    private static void AddTemplateLayoutElement(Component template)
    {
        RectTransform rect = template.transform as RectTransform;
        LayoutElement layoutElement = template.gameObject.AddComponent<LayoutElement>();
        layoutElement.minWidth = rect.sizeDelta.x;
        layoutElement.minHeight = rect.sizeDelta.y;
        layoutElement.preferredWidth = rect.sizeDelta.x;
        layoutElement.preferredHeight = rect.sizeDelta.y;
        layoutElement.flexibleWidth = 0f;
        layoutElement.flexibleHeight = 0f;
    }

    /// <summary>
    /// Authors the reusable planet-sector cluster prefab.
    /// </summary>
    /// <returns>The generated planet-sector cluster view.</returns>
    private static PlanetSectorClusterView BuildPlanetSectorClusterPrefab()
    {
        GameObject root = CreatePlanetSectorClusterObject();
        GameObject saved = SaveGeneratedPrefabAsset(root, _planetSectorClusterPrefabPath);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<PlanetSectorClusterView>();
    }

    /// <summary>
    /// Authors a planet-sector cluster hierarchy without writing a shared prefab asset.
    /// </summary>
    /// <returns>The generated cluster hierarchy root.</returns>
    private static GameObject CreatePlanetSectorClusterObject()
    {
        GameObject root = new GameObject("PlanetSectorCluster", typeof(RectTransform));
        PlanetSectorClusterView view = EnableRuntimeComponent(
            root.AddComponent<PlanetSectorClusterView>()
        );
        SetSourceRect(root.GetComponent<RectTransform>(), 0, 0, 50, 50);

        RawImage hitArea = CreatePanelImage(
            "HitAreaImage",
            root.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        SetSourceRect(hitArea.rectTransform, 0, 0, 50, 50);
        hitArea.raycastTarget = true;
        RawImage starTemplate = CreateRawImage(
            "StarImageTemplate",
            root.transform,
            _galaxyStarPreviewPath,
            17,
            17
        );
        RawImage headquartersTemplate = CreateRawImage(
            "HeadquartersImageTemplate",
            root.transform,
            PreviewTheme?.PlanetOverlayTheme?.GalaxyHeadquartersImagePath,
            17,
            17
        );
        TextMeshProUGUI sectorNameTextField = CreateTextLabel(
            "SectorNameTextField",
            root.transform
        );
        sectorNameTextField.text = "SectorName";
        sectorNameTextField.color = new Color32(231, 243, 83, 255);
        sectorNameTextField.fontSize = 13;
        sectorNameTextField.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(sectorNameTextField.rectTransform, 0, 0, 100, 32);

        AssignReference(view, "hitAreaImage", hitArea);
        AssignReference(view, "sectorNameTextField", sectorNameTextField);
        AssignReference(view, "starImageTemplate", starTemplate);
        AssignReference(view, "headquartersImageTemplate", headquartersTemplate);

        return root;
    }

    /// <summary>
    /// Installs the generated Strategy root beneath the authored scene host.
    /// </summary>
    public static void InstallStrategyViewRootPrefabInScene()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath) == null)
            BuildStrategyViewRootPrefab();

        SceneBuilder.Build(_strategyScenePath, _prefabPath, _sceneInstanceName);
    }

    /// <summary>
    /// Creates one RectTransform layer beneath a generated parent.
    /// </summary>
    /// <param name="name">The layer name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <returns>The generated layer.</returns>
    private static GameObject CreateLayer(string name, Transform parent)
    {
        GameObject layer = new GameObject(name, typeof(RectTransform));
        layer.transform.SetParent(parent, false);
        return layer;
    }

    /// <summary>
    /// Creates one child layer stretched across its parent.
    /// </summary>
    /// <param name="name">The layer name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <returns>The stretched layer transform.</returns>
    private static RectTransform CreateChildLayer(string name, Transform parent)
    {
        GameObject layer = CreateLayer(name, parent);
        RectTransform rect = layer.GetComponent<RectTransform>();
        FillParent(rect);
        return rect;
    }

    /// <summary>
    /// Creates one top-left source-space layer with fixed dimensions.
    /// </summary>
    /// <param name="name">The layer name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <param name="width">The source-space width.</param>
    /// <param name="height">The source-space height.</param>
    /// <returns>The configured layer transform.</returns>
    private static RectTransform CreateSourceRectLayer(
        string name,
        Transform parent,
        int width,
        int height
    )
    {
        GameObject layer = CreateLayer(name, parent);
        RectTransform rect = layer.GetComponent<RectTransform>();
        SetSourceRect(rect, 0, 0, width, height);
        return rect;
    }

    /// <summary>
    /// Saves a generated hierarchy as a prefab asset without changing authored component state.
    /// </summary>
    /// <param name="root">The generated hierarchy root.</param>
    /// <param name="path">The destination prefab asset path.</param>
    /// <returns>The saved prefab asset root.</returns>
    private static GameObject SaveGeneratedPrefabAsset(GameObject root, string path)
    {
        InterfaceLayerPrefabBuilder.BindChildren(
            root.transform,
            Path.GetFileNameWithoutExtension(path)
        );
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
        if (!success || saved == null)
            throw new System.InvalidOperationException(
                $"Failed to save generated prefab at {path}."
            );
        return saved;
    }

    /// <summary>
    /// Authors the Strategy overlay and its targeting input surface.
    /// </summary>
    /// <param name="parent">The Strategy root transform.</param>
    /// <returns>The configured Strategy overlay view.</returns>
    private static StrategyOverlayView CreateStrategyOverlayView(Transform parent)
    {
        GameObject overlay = CreateLayer(_overlayLayerName, parent);
        RectTransform overlayRect = overlay.GetComponent<RectTransform>();
        SetStrategySurfaceRect(overlayRect);
        StrategyOverlayView view = EnableRuntimeComponent(
            overlay.AddComponent<StrategyOverlayView>()
        );
        RawImage targetingInput = overlay.AddComponent<RawImage>();
        targetingInput.color = Color.clear;
        targetingInput.canvasRenderer.cullTransparentMesh = false;
        targetingInput.enabled = false;
        targetingInput.raycastTarget = false;

        Image top = CreateImage("DragFrameTopImage", overlay.transform);
        Image bottom = CreateImage("DragFrameBottomImage", overlay.transform);
        Image left = CreateImage("DragFrameLeftImage", overlay.transform);
        Image right = CreateImage("DragFrameRightImage", overlay.transform);
        RawImage cursor = CreateRawButton("DestinationCursorImage", overlay.transform);

        top.color = Color.white;
        bottom.color = Color.white;
        left.color = Color.white;
        right.color = Color.white;
        SetSourceRect(top.rectTransform, 0, 0, 1, 1);
        SetSourceRect(bottom.rectTransform, 0, 0, 1, 1);
        SetSourceRect(left.rectTransform, 0, 0, 1, 1);
        SetSourceRect(right.rectTransform, 0, 0, 1, 1);
        SetSourceRect(cursor.rectTransform, 0, 0, 22, 22);
        top.gameObject.SetActive(false);
        bottom.gameObject.SetActive(false);
        left.gameObject.SetActive(false);
        right.gameObject.SetActive(false);
        cursor.gameObject.SetActive(false);

        AssignReference(view, "targetingInputImage", targetingInput);
        AssignReference(view, "dragFrameTopImage", top);
        AssignReference(view, "dragFrameBottomImage", bottom);
        AssignReference(view, "dragFrameLeftImage", left);
        AssignReference(view, "dragFrameRightImage", right);
        AssignReference(view, "destinationCursorImage", cursor);
        AssignInt(view, "destinationCursorSize", _destinationCursorSize);
        AssignInt(view, "destinationCursorRadius", _destinationCursorRadius);
        return view;
    }

    /// <summary>
    /// Authors the galactic-information selector and its nested submenu prefabs.
    /// </summary>
    /// <param name="parent">The Strategy root transform.</param>
    /// <returns>The configured galactic-information display view.</returns>
    private static GalacticInformationDisplayView CreateGalacticInformationDisplayView(
        Transform parent
    )
    {
        GalacticInformationDisplayTheme theme = PreviewTheme?.GalacticInformationDisplay;
        if (theme == null)
            throw new MissingReferenceException(
                "Preview GalacticInformationDisplay theme is missing."
            );

        GameObject root = CreateLayer("GalacticInformationDisplay", parent);
        root.SetActive(false);
        SetStrategySurfaceRect(root.GetComponent<RectTransform>());
        GalacticInformationDisplayView view = EnableRuntimeComponent(
            root.AddComponent<GalacticInformationDisplayView>()
        );
        UIRaycastArea dismissHitArea = CreateStretchRaycastArea("DismissHitArea", root.transform);

        GameObject selector = CreateLayer("SelectorPanel", root.transform);
        RectTransform selectorRect = selector.GetComponent<RectTransform>();
        SetSourceRect(
            selectorRect,
            theme.SelectorSourceLayout.X,
            theme.SelectorSourceLayout.Y,
            theme.SelectorSourceLayout.Width,
            theme.SelectorSourceLayout.Height
        );
        RawImage background = CreateRawButton("BackgroundImage", selector.transform);
        background.color = theme.GetBackgroundColor();
        FillParent(background.rectTransform);
        GalacticInformationFrameView frame = CreateGalacticInformationFrameView(selector.transform);

        List<RawImage> categoryIcons = new List<RawImage>();
        List<RawImage> categoryArrows = new List<RawImage>();
        List<TextMeshProUGUI> categoryLabels = new List<TextMeshProUGUI>();
        List<UIRaycastArea> categoryHitAreas = new List<UIRaycastArea>();
        List<GalacticInformationSubmenuView> submenus = new List<GalacticInformationSubmenuView>();
        for (int i = 0; i < theme.Categories.Count; i++)
        {
            GalacticInformationCategoryTheme category = theme.Categories[i];
            string categoryName = category.Label.Replace(" ", string.Empty);
            RawImage arrow = CreateRawImage(
                $"{categoryName}CategoryArrowImage",
                selector.transform,
                theme.SubmenuArrowInactiveImagePath,
                0,
                0
            );
            RawImage icon = CreateRawImage(
                $"{categoryName}CategoryIconImage",
                selector.transform,
                category.IconImagePath,
                0,
                0
            );
            TextMeshProUGUI label = CreateGalacticInformationLabel(
                $"{categoryName}CategoryTextField",
                selector.transform,
                category.Label
            );
            UIRaycastArea hitArea = CreateHudButtonView(
                $"{categoryName}CategoryHitArea",
                selector.transform,
                category.RowSourceLayout
            );
            GalacticInformationSubmenuView submenu = CreateGalacticInformationSubmenuView(
                selector.transform,
                theme,
                category,
                categoryName
            );
            categoryArrows.Add(arrow);
            categoryIcons.Add(icon);
            categoryLabels.Add(label);
            categoryHitAreas.Add(hitArea);
            submenus.Add(submenu);
        }

        RawImage displayOffCheckMark = CreateRawImage(
            "DisplayOffCheckMarkImage",
            selector.transform,
            null,
            0,
            0
        );
        TextMeshProUGUI displayOffText = CreateGalacticInformationLabel(
            "DisplayOffText",
            selector.transform,
            theme.DisplayOffLabel
        );
        UIRaycastArea displayOffHitArea = CreateHudButtonView(
            "DisplayOffHitArea",
            selector.transform,
            theme.DisplayOffRowSourceLayout
        );

        AssignReference(view, "dismissHitArea", dismissHitArea);
        AssignReference(view, "selectorPanel", selectorRect);
        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "frameView", frame);
        AssignReferenceArray(view, "categoryIconImages", categoryIcons);
        AssignReferenceArray(view, "categoryArrowImages", categoryArrows);
        AssignReferenceArray(view, "categoryTextFields", categoryLabels);
        AssignReferenceArray(view, "categoryHitAreas", categoryHitAreas);
        AssignReferenceArray(view, "submenuViews", submenus);
        AssignReference(view, "displayOffCheckMarkImage", displayOffCheckMark);
        AssignReference(view, "displayOffTextField", displayOffText);
        AssignReference(view, "displayOffHitArea", displayOffHitArea);
        root.SetActive(false);
        return view;
    }

    /// <summary>
    /// Builds the selector as an independent prefab so the strategy scene can create it on demand.
    /// </summary>
    /// <returns>The saved selector prefab component.</returns>
    private static GalacticInformationDisplayView BuildGalacticInformationDisplayPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_galacticInformationDisplayPrefabPath));
        GalacticInformationDisplayView view = CreateGalacticInformationDisplayView(null);
        GameObject saved = SaveGeneratedPrefabAsset(
            view.gameObject,
            _galacticInformationDisplayPrefabPath
        );
        Object.DestroyImmediate(view.gameObject);
        return saved.GetComponent<GalacticInformationDisplayView>();
    }

    /// <summary>
    /// Authors one galactic-information category submenu.
    /// </summary>
    /// <param name="parent">The display host transform.</param>
    /// <param name="theme">The complete display theme.</param>
    /// <param name="category">The category theme.</param>
    /// <param name="categoryName">The category hierarchy name.</param>
    /// <returns>The configured submenu view.</returns>
    private static GalacticInformationSubmenuView CreateGalacticInformationSubmenuView(
        Transform parent,
        GalacticInformationDisplayTheme theme,
        GalacticInformationCategoryTheme category,
        string categoryName
    )
    {
        GameObject root = CreateLayer($"{categoryName}Submenu", parent);
        GalacticInformationSubmenuView view = EnableRuntimeComponent(
            root.AddComponent<GalacticInformationSubmenuView>()
        );
        SourceRectLayout layout = category.SubmenuSourceLayout;
        SetSourceRect(
            root.GetComponent<RectTransform>(),
            layout.X,
            layout.Y,
            layout.Width,
            layout.Height
        );
        RawImage background = CreateRawButton("BackgroundImage", root.transform);
        background.color = theme.GetBackgroundColor();
        FillParent(background.rectTransform);
        GalacticInformationFrameView frame = CreateGalacticInformationFrameView(root.transform);
        List<RawImage> checkMarks = new List<RawImage>();
        List<RawImage> icons = new List<RawImage>();
        List<TextMeshProUGUI> labels = new List<TextMeshProUGUI>();
        List<UIRaycastArea> hitAreas = new List<UIRaycastArea>();
        for (int i = 0; i < category.Filters.Count; i++)
        {
            GalacticInformationFilterTheme filter = category.Filters[i];
            checkMarks.Add(
                CreateRawImage($"{filter.Mode}FilterCheckMarkImage", root.transform, null, 0, 0)
            );
            icons.Add(
                CreateRawImage(
                    $"{filter.Mode}FilterIconImage",
                    root.transform,
                    filter.IconImagePath,
                    0,
                    0
                )
            );
            labels.Add(
                CreateGalacticInformationLabel(
                    $"{filter.Mode}FilterTextField",
                    root.transform,
                    filter.Label
                )
            );
            hitAreas.Add(
                CreateHudButtonView(
                    $"{filter.Mode}FilterHitArea",
                    root.transform,
                    filter.RowSourceLayout
                )
            );
        }

        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "frameView", frame);
        AssignReferenceArray(view, "checkMarkImages", checkMarks);
        AssignReferenceArray(view, "iconImages", icons);
        AssignReferenceArray(view, "textFields", labels);
        AssignReferenceArray(view, "hitAreas", hitAreas);
        root.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors the galactic-information display frame.
    /// </summary>
    /// <param name="parent">The display host transform.</param>
    /// <returns>The configured frame view.</returns>
    private static GalacticInformationFrameView CreateGalacticInformationFrameView(Transform parent)
    {
        string[] names =
        {
            "TopLeftImage",
            "TopRightImage",
            "BottomLeftImage",
            "BottomRightImage",
            "TopImage",
            "LeftImage",
            "RightImage",
            "BottomImage",
        };
        GameObject root = CreateLayer("Frame", parent);
        FillParent(root.GetComponent<RectTransform>());
        GalacticInformationFrameView view = EnableRuntimeComponent(
            root.AddComponent<GalacticInformationFrameView>()
        );
        List<RawImage> images = new List<RawImage>();
        for (int i = 0; i < names.Length; i++)
            images.Add(CreateRawImage(names[i], root.transform, null, 0, 0));

        AssignReferenceArray(view, "frameImages", images);
        return view;
    }

    /// <summary>
    /// Authors one galactic-information display label.
    /// </summary>
    /// <param name="name">The label object name.</param>
    /// <param name="parent">The owning display transform.</param>
    /// <param name="value">The preview text.</param>
    /// <returns>The configured label.</returns>
    private static TextMeshProUGUI CreateGalacticInformationLabel(
        string name,
        Transform parent,
        string value
    )
    {
        TextMeshProUGUI label = CreateTextLabel(name, parent);
        label.text = value ?? string.Empty;
        label.color = Color.white;
        label.fontSize = 12;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        SetSourceRect(label.rectTransform, 0, 0, 1, 1);
        return label;
    }

    /// <summary>
    /// Authors a transparent raycast area stretched across its parent.
    /// </summary>
    /// <param name="name">The raycast-area object name.</param>
    /// <param name="parent">The owning transform.</param>
    /// <returns>The configured raycast area.</returns>
    private static UIRaycastArea CreateStretchRaycastArea(string name, Transform parent)
    {
        GameObject root = CreateLayer(name, parent);
        FillParent(root.GetComponent<RectTransform>());
        RawImage target = CreatePanelImage(
            "RaycastTargetImage",
            root.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        FillParent(target.rectTransform);
        target.raycastTarget = true;
        UIRaycastArea area = EnableRuntimeComponent(root.AddComponent<UIRaycastArea>());
        AssignReference(area, "raycastTargetImage", target);
        return area;
    }

    /// <summary>
    /// Authors the complete Strategy context-menu hierarchy.
    /// </summary>
    /// <param name="parent">The Strategy root transform.</param>
    /// <returns>The configured context-menu presenter.</returns>
    private static StrategyContextMenuPresenter CreateContextMenu(Transform parent)
    {
        GameObject contextMenu = CreateLayer(_contextMenuName, parent);
        SetStrategySurfaceRect(contextMenu.GetComponent<RectTransform>());
        ContextMenuView contextMenuView = EnableRuntimeComponent(
            contextMenu.AddComponent<ContextMenuView>()
        );
        StrategyContextMenuPresenter presenter = EnableRuntimeComponent(
            contextMenu.AddComponent<StrategyContextMenuPresenter>()
        );

        RawImage dismissHitArea = CreatePanelImage(
            "DismissHitAreaImage",
            contextMenu.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        FillParent(dismissHitArea.rectTransform);
        dismissHitArea.raycastTarget = true;
        dismissHitArea.canvasRenderer.cullTransparentMesh = false;
        ContextMenuDismissBoundary dismissBoundary = EnableRuntimeComponent(
            dismissHitArea.gameObject.AddComponent<ContextMenuDismissBoundary>()
        );

        GameObject panel = CreateLayer(_contextMenuPanelTemplateName, contextMenu.transform);
        ContextMenuPanelView panelView = EnableRuntimeComponent(
            panel.AddComponent<ContextMenuPanelView>()
        );
        SetSourceRect(panel.GetComponent<RectTransform>(), 120, 120, 120, 62);

        Image background = CreateImage("BackgroundImage", panel.transform);
        background.color = new Color(0f, 0f, 0f, 0.8f);
        FillParent(background.rectTransform);

        Image borderTop = CreateImage("BorderTopImage", panel.transform);
        borderTop.color = Color.white;
        SetSourceRect(borderTop.rectTransform, 0, 0, 120, 1);

        Image borderBottom = CreateImage("BorderBottomImage", panel.transform);
        borderBottom.color = Color.white;
        SetSourceRect(borderBottom.rectTransform, 0, 61, 120, 1);

        Image borderLeft = CreateImage("BorderLeftImage", panel.transform);
        borderLeft.color = Color.white;
        SetSourceRect(borderLeft.rectTransform, 0, 0, 1, 62);

        Image borderRight = CreateImage("BorderRightImage", panel.transform);
        borderRight.color = Color.white;
        SetSourceRect(borderRight.rectTransform, 119, 0, 1, 62);

        GameObject command = CreateLayer(_contextMenuCommandTemplateName, panel.transform);
        ContextMenuCommandView commandView = EnableRuntimeComponent(
            command.AddComponent<ContextMenuCommandView>()
        );
        SetSourceRect(command.GetComponent<RectTransform>(), 0, 0, 120, _contextMenuCommandHeight);

        RawImage commandHitArea = CreatePanelImage(
            "HitAreaImage",
            command.transform,
            new Color(1f, 1f, 1f, 0f)
        );
        SetSourceRect(commandHitArea.rectTransform, 0, 0, 120, _contextMenuCommandHeight);
        commandHitArea.raycastTarget = true;
        RectTransform iconPanel = CreateSourceRectLayer(
            "IconPanel",
            command.transform,
            _contextMenuIconPanelWidth,
            _contextMenuCommandHeight
        );
        RawImage iconImage = CreateRawButton("IconImage", iconPanel);
        SetSourceRect(
            iconImage.rectTransform,
            4,
            7,
            _contextMenuIconPreviewSize,
            _contextMenuIconPreviewSize
        );
        iconImage.gameObject.SetActive(false);
        TextMeshProUGUI commandTextField = CreateTextLabel("CommandTextField", command.transform);
        commandTextField.text = "MenuItem";
        commandTextField.color = Color.white;
        commandTextField.fontSize = 12;
        commandTextField.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(commandTextField.rectTransform, 6, 5, 110, 18);

        AssignReference(presenter, "contextMenuView", contextMenuView);
        AssignReference(contextMenuView, "panelPrefab", panelView);
        AssignReference(contextMenuView, "dismissHitAreaImage", dismissHitArea);
        AssignReference(contextMenuView, "dismissBoundary", dismissBoundary);
        AssignColor(contextMenuView, "_enabledCommandColor", Color.white);
        AssignColor(contextMenuView, "_disabledCommandColor", new Color32(128, 128, 128, 255));
        AssignReference(panelView, "borderTopImage", borderTop);
        AssignReference(panelView, "borderBottomImage", borderBottom);
        AssignReference(panelView, "borderLeftImage", borderLeft);
        AssignReference(panelView, "borderRightImage", borderRight);
        AssignReference(panelView, "commandPrefab", commandView);
        AssignReference(commandView, "hitAreaImage", commandHitArea);
        AssignReference(commandView, "iconPanel", iconPanel);
        AssignReference(commandView, "iconImage", iconImage);
        AssignReference(commandView, "commandTextField", commandTextField);
        AssignReference(
            commandView,
            "selectionFrame",
            CommonUIPrefabBuilder.CreateSelectionFrame(command.GetComponent<RectTransform>())
        );
        AssignInt(presenter, "speedMenuWidth", _speedContextMenuWidth);
        AssignInt(presenter, "facilityMenuWidth", _facilityContextMenuWidth);
        AssignInt(presenter, "fleetMenuWidth", _fleetContextMenuWidth);
        AssignInt(presenter, "fleetBombardmentMenuWidth", _fleetBombardmentContextMenuWidth);
        AssignInt(presenter, "planetSectorMenuWidth", _planetSectorContextMenuWidth);
        AssignInt(presenter, "defenseMenuWidth", _defenseContextMenuWidth);
        AssignInt(presenter, "missionsMenuWidth", _missionsContextMenuWidth);
        AssignInt(presenter, "fallbackMenuWidth", _fallbackContextMenuWidth);
        command.SetActive(false);
        panel.SetActive(false);
        dismissHitArea.gameObject.SetActive(false);
        return presenter;
    }

    /// <summary>
    /// Authors one themed HUD text field.
    /// </summary>
    /// <param name="name">The label object name.</param>
    /// <param name="text">The preview text.</param>
    /// <param name="parent">The HUD text container.</param>
    /// <param name="layout">The authored source-space layout.</param>
    /// <param name="alignment">The text alignment.</param>
    /// <returns>The configured HUD label.</returns>
    private static TextMeshProUGUI CreateHudLabel(
        string name,
        string text,
        Transform parent,
        SourceRectLayout layout,
        TextAlignmentOptions alignment
    )
    {
        if (layout == null)
            throw new MissingReferenceException($"{name} layout is missing.");

        GameObject labelObject = new GameObject(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(TextMeshProUGUI)
        );
        labelObject.transform.SetParent(parent, false);

        RectTransform rect = labelObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(layout.X, -layout.Y);
        rect.sizeDelta = new Vector2(layout.Width, layout.Height);
        rect.localScale = Vector3.one;

        TextMeshProUGUI label = labelObject.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.color = Color.red;
        label.fontSize = 10;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
        label.alignment = alignment;
        return label;
    }

    /// <summary>
    /// Authors the reusable planet-sector planet prefab.
    /// </summary>
    /// <returns>The generated planet-sector planet view.</returns>
    private static PlanetSectorPlanetView BuildPlanetSectorPlanetPrefab()
    {
        GameObject root = CreatePlanetSectorPlanetObject();
        GameObject saved = SaveGeneratedPrefabAsset(root, _planetSectorPlanetPrefabPath);
        Object.DestroyImmediate(root);
        return saved.GetComponent<PlanetSectorPlanetView>();
    }

    /// <summary>
    /// Authors a planet view hierarchy without writing a shared prefab asset.
    /// </summary>
    /// <returns>The generated planet hierarchy root.</returns>
    private static GameObject CreatePlanetSectorPlanetObject()
    {
        GameObject root = new GameObject("PlanetSectorPlanet", typeof(RectTransform));
        root.SetActive(false);
        PlanetSectorPlanetView planetView = EnableRuntimeComponent(
            root.AddComponent<PlanetSectorPlanetView>()
        );
        const int rootWidth = _planetPreviewWidth + 19;
        const int rootHeight = 98;
        SetSourceRect(root.GetComponent<RectTransform>(), 0, 0, rootWidth, rootHeight);

        RawImage hitArea = CreateRawButton("HitAreaImage", root.transform);
        hitArea.color = Color.clear;
        hitArea.raycastTarget = false;
        hitArea.canvasRenderer.cullTransparentMesh = false;
        UILayout.SetStretch(hitArea.rectTransform);
        RawImage planet = CreateRawImage(
            "PlanetImage",
            root.transform,
            _planetPreviewPath,
            10,
            1,
            GameplayArtworkLayout.PlanetIconSize,
            GameplayArtworkLayout.PlanetIconSize
        );
        RawImage shipyard = CreateRawImage(
            "ShipyardImage",
            root.transform,
            PreviewTheme?.PlanetOverlayTheme?.PlanetSectorShipyardOverlays?.Level1ImagePath,
            10,
            1,
            GameplayArtworkLayout.PlanetIconSize,
            GameplayArtworkLayout.PlanetIconSize
        );
        shipyard.raycastTarget = false;
        RawImage uprising = CreateRawImage(
            "UprisingImage",
            root.transform,
            PreviewTheme?.PlanetOverlayTheme?.PlanetSectorUprisingImagePath,
            10,
            1,
            GameplayArtworkLayout.PlanetIconSize,
            GameplayArtworkLayout.PlanetIconSize
        );
        uprising.raycastTarget = false;
        RawImage galacticInformation = CreateRawImage(
            "GalacticInformationImage",
            root.transform,
            PreviewTheme?.GalaxyBackground?.PlanetIcons?.Small,
            10,
            1
                + GameplayArtworkLayout.PlanetIconSize
                + _planetSectorGalacticInformationMarkerBottomOverhang
                - _planetSectorGalacticInformationMarkerHeight,
            _planetSectorGalacticInformationMarkerWidth,
            _planetSectorGalacticInformationMarkerHeight
        );
        galacticInformation.raycastTarget = false;
        RawImage facility = CreateRawImage(
            "FacilityImage",
            root.transform,
            PreviewTheme?.PlanetOverlayTheme?.PlanetOverlayIcons?.Buildings?.NormalImagePath,
            0,
            0,
            _planetSectorFacilityIconWidth,
            _planetSectorFacilityIconHeight
        );
        RawImage defense = CreateRawImage(
            "DefenseImage",
            root.transform,
            PreviewTheme?.PlanetOverlayTheme?.PlanetOverlayIcons?.Defenses?.NormalImagePath,
            0,
            20,
            _planetSectorDefenseIconWidth,
            _planetSectorDefenseIconHeight
        );
        RawImage fleet = CreateRawImage(
            "FleetImage",
            root.transform,
            PreviewTheme?.PlanetOverlayTheme?.PlanetOverlayIcons?.Fleets?.NormalImagePath,
            29,
            0,
            _planetSectorFleetIconWidth,
            _planetSectorFleetIconHeight
        );
        RawImage mission = CreateRawImage(
            "MissionImage",
            root.transform,
            PreviewTheme?.PlanetOverlayTheme?.PlanetOverlayIcons?.Missions?.NormalImagePath,
            28,
            20,
            _planetSectorMissionIconWidth,
            _planetSectorMissionIconHeight
        );
        RawImage headquarters = CreateRawImage(
            "HeadquartersImage",
            root.transform,
            PreviewTheme?.PlanetOverlayTheme?.PlanetSectorHeadquartersImagePath,
            10,
            1,
            GameplayArtworkLayout.PlanetIconSize,
            GameplayArtworkLayout.PlanetIconSize
        );
        int segmentedBarCellCount = PlanetSectorPlanetRenderData.ResourceBarCellLimit;
        BarPrefabParts energyBar = CreateBar(
            "EnergyBar",
            root.transform,
            39,
            segmentedBarCellCount,
            Color.white,
            Color.blue
        );
        BarPrefabParts rawBar = CreateBar(
            "RawBar",
            root.transform,
            43,
            segmentedBarCellCount,
            Color.yellow,
            Orange()
        );
        BarPrefabParts supportBar = CreateFillBar("SupportBar", root.transform, 47, Color.red);
        int resourceValueWidth = _planetPreviewWidth / 2;
        TextMeshProUGUI energyValue = CreateResourceValue(
            "EnergyValueTextField",
            root.transform,
            10,
            resourceValueWidth,
            Color.white
        );
        TextMeshProUGUI rawValue = CreateResourceValue(
            "RawValueTextField",
            root.transform,
            10 + _planetPreviewWidth - resourceValueWidth,
            resourceValueWidth,
            new Color32(255, 255, 84, 255)
        );
        TextMeshProUGUI planetNameTextField = CreateTextLabel(
            "PlanetNameTextField",
            root.transform
        );
        planetNameTextField.text = "PlanetName";
        planetNameTextField.color = Color.cyan;
        planetNameTextField.fontSize = 11;
        SetSourceRect(
            planetNameTextField.rectTransform,
            10 + _planetPreviewWidth / 2 - 50,
            50,
            100,
            11
        );

        AssignReference(planetView, "hitAreaImage", hitArea);
        AssignReference(planetView, "galacticInformationImage", galacticInformation);
        AssignReference(planetView, "planetImage", planet);
        AssignReference(planetView, "shipyardImage", shipyard);
        AssignReference(planetView, "uprisingImage", uprising);
        AssignReference(planetView, "facilityImage", facility);
        AssignReference(planetView, "defenseImage", defense);
        AssignReference(planetView, "fleetImage", fleet);
        AssignReference(planetView, "missionImage", mission);
        AssignReference(planetView, "headquartersImage", headquarters);
        AssignReference(planetView, "planetNameTextField", planetNameTextField);
        AssignReference(planetView, "energyValueTextField", energyValue);
        AssignReference(planetView, "rawValueTextField", rawValue);
        AssignReference(planetView, "energyBarRoot", energyBar.Root);
        AssignReference(planetView, "rawBarRoot", rawBar.Root);
        AssignReference(planetView, "supportBarRoot", supportBar.Root);
        AssignReference(planetView, "energyBarBackgroundImage", energyBar.Background);
        AssignReference(planetView, "energyBarFillImage", energyBar.Fill);
        AssignReferenceArray(planetView, "energyBarCellImages", energyBar.Cells);
        AssignReference(planetView, "rawBarBackgroundImage", rawBar.Background);
        AssignReference(planetView, "rawBarFillImage", rawBar.Fill);
        AssignReferenceArray(planetView, "rawBarCellImages", rawBar.Cells);
        AssignReference(planetView, "supportBarBackgroundImage", supportBar.Background);
        AssignReference(planetView, "supportBarFillImage", supportBar.Fill);

        root.SetActive(true);
        return root;
    }

    /// <summary>
    /// Authors the Planet Sector window prefab around its nested planet prefab.
    /// </summary>
    /// <param name="planetPrefab">The reusable planet view prefab.</param>
    /// <returns>The generated Planet Sector window view.</returns>
    private static PlanetSectorWindowView BuildPlanetSectorWindowPrefab(
        PlanetSectorPlanetView planetPrefab
    )
    {
        GameObject window = CreatePlanetSectorWindowObject("PlanetSectorWindow", planetPrefab);
        GameObject saved = SaveGeneratedPrefabAsset(window, _planetSectorWindowPrefabPath);
        Object.DestroyImmediate(window);
        return saved.GetComponent<PlanetSectorWindowView>();
    }

    /// <summary>
    /// Creates a star-cluster preview from the gameplay view's authored geometry.
    /// </summary>
    /// <param name="parent">The editor's source map.</param>
    /// <returns>The reusable star-cluster view.</returns>
    internal static PlanetSectorClusterView CreateGalaxyClusterPreview(Transform parent)
    {
        GameObject root = CreatePlanetSectorClusterObject();
        root.transform.SetParent(parent, false);
        return root.GetComponent<PlanetSectorClusterView>();
    }

    /// <summary>
    /// Creates an authoring preview using the same window geometry and planet controls as gameplay.
    /// </summary>
    /// <param name="parent">The editor map surface.</param>
    /// <param name="includeWindowControls">Whether to retain the shared header button artwork.</param>
    /// <returns>The self-contained preview without gameplay window actions.</returns>
    internal static PlanetSectorWindowView CreateSectorPreview(
        Transform parent,
        bool includeWindowControls = false
    )
    {
        PlanetSectorPlanetView planetPrefab = LoadPrefabComponent<PlanetSectorPlanetView>(
            _planetSectorPlanetPrefabPath
        );
        GameObject window = CreatePlanetSectorWindowObject("SectorPreview", planetPrefab);
        window.transform.SetParent(parent, false);
        InterfaceLayerPrefabBuilder.BindChildren(
            window.transform,
            Path.GetFileNameWithoutExtension(_planetSectorWindowPrefabPath)
        );
        Object.DestroyImmediate(window.GetComponent<UIWindow>());
        if (!includeWindowControls)
        {
            Object.DestroyImmediate(window.transform.Find("SwapButtonImage").gameObject);
            Object.DestroyImmediate(window.transform.Find("CloseButtonImage").gameObject);
        }
        return window.GetComponent<PlanetSectorWindowView>();
    }

    /// <summary>
    /// Authors a blank shell with the shared planet window header for the Interfaces editor.
    /// </summary>
    /// <param name="parent">The surface receiving the header preview.</param>
    internal static void CreatePlanetWindowHeaderPreview(Transform parent)
    {
        GameObject shell = new GameObject(
            ContentEditorArtworkWindowPreview.PlanetHeaderWindowName,
            typeof(RectTransform),
            typeof(UIWindow)
        );
        shell.SetActive(false);
        shell.transform.SetParent(parent, false);
        SetSourceRect(
            (RectTransform)shell.transform,
            0,
            0,
            _planetWindowWidth,
            _planetWindowHeight
        );
        RawImage backdrop = shell.AddComponent<RawImage>();
        backdrop.color = Color.black;
        backdrop.raycastTarget = false;
        (RawImage _, TextMeshProUGUI caption) = CreatePlanetWindowHeader(
            shell.GetComponent<UIWindow>(),
            _planetWindowWidth,
            _planetWindowHeight
        );
        caption.text = "Header Text";
    }

    /// <summary>
    /// Authors inactive, connected instances of the exact gameplay-window prefabs used by the
    /// content editor's faction-artwork browser.
    /// </summary>
    /// <param name="parent">The preview surface that owns every copied window.</param>
    internal static void CreateArtworkWindowPreviews(Transform parent)
    {
        if (parent == null)
            throw new System.ArgumentNullException(nameof(parent));

        CreateArtworkWindowPreview(
            _defenseWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.Defense,
            "StrategyWindows.Defense"
        );
        CreateArtworkWindowPreview(
            _fleetWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.Fleet,
            "StrategyWindows.Fleet"
        );
        CreateArtworkWindowPreview(
            _missionsWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.Missions,
            "StrategyWindows.Missions"
        );
        CreateArtworkWindowPreview(
            _missionCreateWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.MissionCreate,
            "StrategyWindows.MissionCreate"
        );
        CreateArtworkWindowPreview(
            _facilityWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.Facility,
            "StrategyWindows.Facility"
        );
        CreateArtworkWindowPreview(_constructionWindowPrefabPath, parent, null, null);
        CreateArtworkWindowPreview(_confirmDialogWindowPrefabPath, parent, null, null);
        CreateArtworkWindowPreview(_galacticInformationDisplayPrefabPath, parent, null, null);
        CreateArtworkWindowPreview(
            _statusWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.Status,
            "StrategyWindows.Status"
        );
        CreateArtworkWindowPreview(
            _messagesWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.Messages,
            "StrategyWindows.Messages"
        );
        CreateArtworkWindowPreview(
            _battleAlertWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.BattleAlert,
            "StrategyWindows.BattleAlert"
        );
        CreateArtworkWindowPreview(
            _encyclopediaWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.Encyclopedia,
            "StrategyWindows.Encyclopedia"
        );
        CreateArtworkWindowPreview(
            _encyclopediaWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.Encyclopedia,
            "StrategyWindows.Encyclopedia",
            ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName
        );
        CreateArtworkWindowPreview(
            _finderWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.Finder,
            "StrategyWindows.Finder"
        );
        CreateArtworkWindowPreview(
            _advisorReportWindowPrefabPath,
            parent,
            PreviewTheme?.StrategyWindows?.AdvisorReport,
            "StrategyWindows.AdvisorReport"
        );
        CreateArtworkStrategyViewPreview(parent);
    }

    /// <summary>
    /// Extracts the generated strategy backdrop, HUD, and its external view dependencies into a
    /// clipped source-sized preview surface.
    /// </summary>
    /// <param name="parent">The preview surface that owns the strategy view.</param>
    private static void CreateArtworkStrategyViewPreview(Transform parent)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath);
        if (prefab == null)
            throw new System.InvalidOperationException(
                $"Artwork preview source prefab is missing: {_prefabPath}"
            );

        GameObject wrapper = new GameObject(
            "StrategyView",
            typeof(RectTransform),
            typeof(RectMask2D)
        );
        wrapper.transform.SetParent(parent, false);
        SetSourceRect(
            wrapper.GetComponent<RectTransform>(),
            0,
            0,
            Mathf.RoundToInt(_screenWidth),
            Mathf.RoundToInt(_screenHeight)
        );
        GameObject source = (GameObject)PrefabUtility.InstantiatePrefab(prefab, wrapper.transform);
        source.name = "StrategyHudSource";
        source.transform.localPosition = Vector3.zero;
        source.transform.localRotation = Quaternion.identity;
        source.transform.localScale = Vector3.one;
        PrefabUtility.UnpackPrefabInstance(
            source,
            PrefabUnpackMode.Completely,
            InteractionMode.AutomatedAction
        );
        StrategyHudView hud = source.GetComponentInChildren<StrategyHudView>(true);
        if (hud == null)
            throw new System.InvalidOperationException("Strategy HUD preview source is missing.");
        GalaxyMapView galaxyMap = source.GetComponentInChildren<GalaxyMapView>(true);
        if (galaxyMap == null)
            throw new System.InvalidOperationException(
                "Strategy galaxy-map preview source is missing."
            );
        RawImage galaxyBackground = galaxyMap
            .GetComponentsInChildren<RawImage>(true)
            .SingleOrDefault(image => image.name == "BackgroundImage");
        if (galaxyBackground == null)
            throw new System.InvalidOperationException(
                "Strategy view preview galaxy background is missing."
            );
        ContextMenuView contextMenu = source.GetComponentInChildren<ContextMenuView>(true);
        if (contextMenu == null)
            throw new System.InvalidOperationException(
                "Strategy view preview context menu is missing."
            );

        UIRequestNoticeView sessionNotice = source.GetComponentInChildren<UIRequestNoticeView>(
            true
        );
        if (sessionNotice == null)
            throw new System.InvalidOperationException(
                "Strategy HUD preview session notice is missing."
            );
        string[] resourcePanelNames =
        {
            "RawMaterialsPanel",
            "RefinedMaterialsPanel",
            "MaintenancePanel",
        };
        RectTransform[] resourcePanels = resourcePanelNames
            .Select(name =>
                source
                    .GetComponentsInChildren<RectTransform>(true)
                    .Single(transform => transform.name == name)
            )
            .ToArray();

        galaxyMap.transform.SetParent(wrapper.transform, false);
        galaxyMap.transform.SetAsFirstSibling();
        galaxyBackground.enabled = true;
        galaxyBackground.raycastTarget = false;
        hud.transform.SetParent(wrapper.transform, false);
        sessionNotice.transform.SetParent(wrapper.transform, false);
        contextMenu.transform.SetParent(wrapper.transform, false);
        foreach (RectTransform resourcePanel in resourcePanels)
            resourcePanel.SetParent(wrapper.transform, false);
        Object.DestroyImmediate(source);

        Dictionary<string, string> themePaths = new Dictionary<string, string>(
            System.StringComparer.Ordinal
        );
        CollectThemeTexturePaths(
            PreviewTheme?.TacticalHUDLayout,
            "TacticalHUDLayout",
            themePaths,
            0
        );
        AttachThemeTextureBindings(hud.gameObject, themePaths);
        SetThemeTextureBinding(
            FindRequiredRawImage(hud.transform, "SpeedIndicatorImage"),
            "TacticalHUDLayout.SpeedIndicators.MediumImagePath"
        );
        SetThemeTextureBinding(galaxyBackground, "GalaxyBackground.ImagePath");
        foreach (MonoBehaviour behaviour in wrapper.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (
                behaviour.transform != hud.transform
                && !behaviour.transform.IsChildOf(hud.transform)
                && behaviour.transform != galaxyMap.transform
                && !behaviour.transform.IsChildOf(galaxyMap.transform)
                && behaviour.transform != contextMenu.transform
                && !behaviour.transform.IsChildOf(contextMenu.transform)
                && behaviour is not UIBehaviour
            )
                behaviour.enabled = false;
        }
        StrategyContextMenuPresenter contextMenuPresenter =
            contextMenu.GetComponent<StrategyContextMenuPresenter>();
        if (contextMenuPresenter != null)
            contextMenuPresenter.enabled = false;
        wrapper.SetActive(false);
    }

    /// <summary>
    /// Nests one generated gameplay-window prefab and adds selected-faction texture bindings as
    /// prefab-instance overrides.
    /// </summary>
    /// <param name="prefabPath">The generated window-prefab path.</param>
    /// <param name="parent">The preview surface that receives the copy.</param>
    /// <param name="theme">The window-specific preview-theme branch.</param>
    /// <param name="themePath">The dotted member path to the window-specific branch.</param>
    /// <param name="instanceName">The optional name of this preview instance.</param>
    private static void CreateArtworkWindowPreview(
        string prefabPath,
        Transform parent,
        object theme,
        string themePath,
        string instanceName = null
    )
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
            throw new System.InvalidOperationException(
                $"Artwork preview window prefab is missing: {prefabPath}"
            );

        Dictionary<string, string> themePaths = new Dictionary<string, string>(
            System.StringComparer.Ordinal
        );
        CollectThemeTexturePaths(PreviewTheme?.WindowTitleTheme, "WindowTitleTheme", themePaths, 0);
        CollectThemeTexturePaths(theme, themePath, themePaths, 0);
        if (prefabPath == _fleetWindowPrefabPath)
        {
            CollectThemeTexturePaths(
                PreviewTheme?.StrategyWindows?.Status,
                "StrategyWindows.Status",
                themePaths,
                0
            );
        }
        if (prefabPath == _facilityWindowPrefabPath)
        {
            CollectThemeTexturePaths(
                PreviewTheme?.PlanetWindowTheme?.BuildingsPane?.ManufacturingLaneState,
                "PlanetWindowTheme.BuildingsPane.ManufacturingLaneState",
                themePaths,
                0
            );
        }

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        instance.name = instanceName ?? prefab.name;
        AttachThemeTextureBindings(instance, themePaths);
        AttachDynamicThemeTextureBindings(instance);
        foreach (CanvasGroup group in instance.GetComponentsInChildren<CanvasGroup>(true))
        {
            group.interactable = true;
            group.blocksRaycasts = true;
        }
        instance.SetActive(false);
    }

    /// <summary>
    /// Adds semantic faction-theme bindings to images whose preview addresses identify a theme
    /// member.
    /// </summary>
    /// <param name="root">The copied gameplay window.</param>
    /// <param name="themePaths">Preview-theme texture addresses mapped to member paths.</param>
    private static void AttachThemeTextureBindings(
        GameObject root,
        IReadOnlyDictionary<string, string> themePaths
    )
    {
        foreach (RawImage image in root.GetComponentsInChildren<RawImage>(true))
        {
            string address = image.GetComponent<ContentTextureBinding>()?.Address;
            if (string.IsNullOrWhiteSpace(address))
                address = image.GetComponent<ContentPressVisualBinding>()?.UpAddress;
            if (
                !string.IsNullOrWhiteSpace(address)
                && themePaths.TryGetValue(ToContentAddress(address), out string memberPath)
            )
            {
                SetThemeTextureBinding(image, memberPath);
            }
        }
    }

    /// <summary>
    /// Binds theme images that are assigned only when a live window receives render data and are
    /// therefore blank in its generated prefab.
    /// </summary>
    /// <param name="root">The copied gameplay window.</param>
    private static void AttachDynamicThemeTextureBindings(GameObject root)
    {
        if (root.name == "FleetWindow")
        {
            SetThemeTextureBinding(
                FindRequiredRawImage(root.transform, "DetailBackgroundImage"),
                "StrategyWindows.Fleet.DetailBackgroundImagePath"
            );
        }
        else if (root.name == "FacilityWindow")
        {
            SetThemeTextureBinding(
                FindRequiredRawImage(root.transform, "ManufacturingTabButtonImage"),
                "StrategyWindows.Facility.ControlTab.ActiveImagePath"
            );
            RawImage[] stateImages = root.GetComponentsInChildren<RawImage>(true)
                .Where(image => image.name == "StateCardImage")
                .ToArray();
            for (int index = 0; index < stateImages.Length; index++)
            {
                SetThemeTextureBinding(
                    stateImages[index],
                    index == 0
                        ? "PlanetWindowTheme.BuildingsPane.ManufacturingLaneState.ActiveImagePath"
                        : "PlanetWindowTheme.BuildingsPane.ManufacturingLaneState.InactiveImagePath"
                );
            }
        }
    }

    /// <summary>
    /// Adds or updates one semantic faction-theme binding on a preview image.
    /// </summary>
    /// <param name="image">The image receiving the selected faction's texture.</param>
    /// <param name="memberPath">The dotted member path from <see cref="FactionTheme"/>.</param>
    private static void SetThemeTextureBinding(RawImage image, string memberPath)
    {
        ContentEditorThemeTextureBinding binding =
            image.GetComponent<ContentEditorThemeTextureBinding>()
            ?? image.gameObject.AddComponent<ContentEditorThemeTextureBinding>();
        binding.SetMemberPath(memberPath);
    }

    /// <summary>
    /// Finds one named image anywhere in an authored gameplay window.
    /// </summary>
    /// <param name="root">The window root.</param>
    /// <param name="name">The exact image-object name.</param>
    /// <returns>The required raw image.</returns>
    private static RawImage FindRequiredRawImage(Transform root, string name)
    {
        foreach (RawImage image in root.GetComponentsInChildren<RawImage>(true))
        {
            if (image.name == name)
                return image;
        }
        throw new System.InvalidOperationException($"{root.name}/{name} is missing.");
    }

    /// <summary>
    /// Flattens the preview faction theme into stable content-address-to-member-path mappings.
    /// </summary>
    /// <param name="value">The current theme object.</param>
    /// <param name="path">The current dotted member path.</param>
    /// <param name="paths">The collected address mappings.</param>
    /// <param name="depth">The current traversal depth.</param>
    private static void CollectThemeTexturePaths(
        object value,
        string path,
        IDictionary<string, string> paths,
        int depth
    )
    {
        if (value == null || depth > 12)
            return;

        foreach (
            System.Reflection.PropertyInfo property in value
                .GetType()
                .GetProperties(
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                )
        )
        {
            if (!property.CanRead || property.GetIndexParameters().Length != 0)
                continue;
            object child = property.GetValue(value);
            string childPath = string.IsNullOrEmpty(path)
                ? property.Name
                : path + "." + property.Name;
            if (child is string address)
            {
                if (
                    (
                        address.StartsWith("Application/", System.StringComparison.Ordinal)
                        || address.StartsWith("Pack/", System.StringComparison.Ordinal)
                    ) && !paths.ContainsKey(ToContentAddress(address))
                )
                {
                    paths.Add(ToContentAddress(address), childPath);
                }
                continue;
            }
            if (
                child == null
                || child is System.Collections.IEnumerable
                || property.PropertyType.IsPrimitive
                || property.PropertyType.IsEnum
            )
            {
                continue;
            }
            CollectThemeTexturePaths(child, childPath, paths, depth + 1);
        }
    }

    /// <summary>
    /// Authors a Planet Sector window hierarchy before prefab serialization.
    /// </summary>
    /// <param name="name">The window object name.</param>
    /// <param name="planetPrefab">The reusable planet view prefab.</param>
    /// <returns>The generated window hierarchy root.</returns>
    private static GameObject CreatePlanetSectorWindowObject(
        string name,
        PlanetSectorPlanetView planetPrefab
    )
    {
        const int windowWidth = 226;
        const int windowHeight = 349;
        GameObject window = new GameObject(name, typeof(RectTransform), typeof(UIWindow));
        window.SetActive(false);
        PlanetSectorWindowView view = EnableRuntimeComponent(
            window.AddComponent<PlanetSectorWindowView>()
        );
        RectTransform rect = window.GetComponent<RectTransform>();
        SetSourceRect(rect, 59, 36, windowWidth, windowHeight);

        RawImage dim = CreatePanelImage(
            "DimPanelImage",
            window.transform,
            _sectorWindowBackgroundOverlay
        );
        dim.raycastTarget = true;
        UILayout.SetStretch(dim.rectTransform);
        RawImage borderTop = CreatePanelImage("BorderTopImage", window.transform, Color.white);
        UILayout.SetTopStretchRect(borderTop.rectTransform, 0, 0, 0, 1);
        RawImage borderBottom = CreatePanelImage(
            "BorderBottomImage",
            window.transform,
            Color.white
        );
        UILayout.SetBottomStretchRect(borderBottom.rectTransform, 0, 0, 0, 1);
        RawImage borderLeft = CreatePanelImage("BorderLeftImage", window.transform, Color.white);
        UILayout.SetLeftStretchRect(borderLeft.rectTransform, 0, 0, 0, 1);
        RawImage borderRight = CreatePanelImage("BorderRightImage", window.transform, Color.white);
        UILayout.SetRightStretchRect(borderRight.rectTransform, 0, 0, 0, 1);
        TextMeshProUGUI sectorNameTextField = CreateTextLabel(
            "SectorNameTextField",
            window.transform
        );
        sectorNameTextField.text = "SectorName";
        sectorNameTextField.color = new Color32(231, 243, 83, 255);
        sectorNameTextField.fontSize = 13;
        sectorNameTextField.alignment = TextAlignmentOptions.Top;
        UILayout.SetTopStretchRect(sectorNameTextField.rectTransform, 0, 5, 0, 13);
        RawImage swapButton = CreateRawButton(
            "SwapButtonImage",
            window.transform,
            _windowSwapPreviewPath
        );
        UILayout.SetTopRightRect(swapButton.rectTransform, 17, 3, 14, 14);
        RawImage closeButton = CreateRawButton(
            "CloseButtonImage",
            window.transform,
            _windowClosePreviewPath
        );
        UILayout.SetTopRightRect(closeButton.rectTransform, 3, 3, 14, 14);
        ConfigureWindowButtons(
            window.GetComponent<UIWindow>(),
            new[] { swapButton, closeButton },
            new[]
            {
                StrategyWindowButtonActions.SwapWindow,
                StrategyWindowButtonActions.CloseWindow,
            }
        );
        AssignReference(view, "background", dim);
        AssignReference(view, "swapButton", swapButton.rectTransform);
        AssignReference(view, "closeButton", closeButton.rectTransform);

        GameObject planets = new GameObject("Planets", typeof(RectTransform), typeof(RectMask2D));
        planets.transform.SetParent(window.transform, false);
        UILayout.SetStretch(planets.GetComponent<RectTransform>());
        swapButton.transform.SetAsLastSibling();
        closeButton.transform.SetAsLastSibling();

        AssignReference(view, "sectorNameTextField", sectorNameTextField);
        AssignReference(view, "planetsRoot", planets.GetComponent<RectTransform>());
        GameObject template = (GameObject)
            PrefabUtility.InstantiatePrefab(planetPrefab.gameObject, window.transform);
        template.SetActive(false);
        AssignReference(view, "planetPrefab", template.GetComponent<PlanetSectorPlanetView>());
        AssignFloat(view, "sectorCoordinateRange", _sectorCoordinateRange);
        AssignFloat(view, "sectorCoordinateScaleX", _sectorCoordinateScaleX);
        AssignFloat(view, "sectorCoordinateScaleY", _sectorCoordinateScaleY);
        AssignFloat(view, "galaxyProjectionSourceRange", _galaxyProjectionSourceRange);
        AssignFloat(view, "galaxyProjectionWidth", _galaxyProjectionWidth);
        AssignFloat(view, "galaxyProjectionHeight", _galaxyProjectionHeight);
        AssignInt(view, "planetPositionOffsetY", -1);
        return window;
    }

    /// <summary>
    /// Authors the opaque surface used by the original window renderer beneath its bitmap.
    /// </summary>
    /// <param name="parent">The window transform.</param>
    /// <param name="width">The window width.</param>
    /// <param name="height">The window height.</param>
    private static void CreateBlackWindowUnderlay(Transform parent, int width, int height)
    {
        RawImage underlay = CreatePanelImage("BlackWindowUnderlayImage", parent, Color.black);
        SetSourceRect(underlay.rectTransform, 0, 0, width, height);
    }

    /// <summary>
    /// Authors one solid-color RawImage panel.
    /// </summary>
    /// <param name="name">The panel object name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <param name="color">The panel color.</param>
    /// <returns>The configured panel image.</returns>
    private static RawImage CreatePanelImage(string name, Transform parent, Color color)
    {
        GameObject imageObject = new GameObject(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(RawImage)
        );
        imageObject.transform.SetParent(parent, false);
        RawImage image = imageObject.GetComponent<RawImage>();
        image.color = color;
        if (color.a <= 0f)
            image.canvasRenderer.cullTransparentMesh = false;
        image.raycastTarget = false;
        return image;
    }

    /// <summary>
    /// Authors one RawImage slot with an optional initial texture.
    /// </summary>
    /// <param name="name">The image object name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <param name="texturePath">The optional texture asset path.</param>
    /// <returns>The configured RawImage.</returns>
    private static RawImage CreateRawButton(
        string name,
        Transform parent,
        string texturePath = null
    )
    {
        GameObject button = new GameObject(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(RawImage)
        );
        button.transform.SetParent(parent, false);
        RawImage image = button.GetComponent<RawImage>();
        image.texture = string.IsNullOrEmpty(texturePath) ? null : LoadTexture(texturePath);
        image.raycastTarget = false;
        if (!string.IsNullOrEmpty(texturePath) && texturePath.StartsWith("Application/"))
            AttachTextureBinding(image, texturePath);
        if (image.texture != null)
        {
            Vector2Int size = UILayout.GetTextureSourceSize(image.texture);
            SetSourceRect(image.rectTransform, 0, 0, size.x, size.y);
        }
        return image;
    }

    /// <summary>
    /// Authors one RawImage at a source-space position using its texture dimensions.
    /// </summary>
    /// <param name="name">The image object name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <param name="texturePath">The optional texture asset path.</param>
    /// <param name="x">The source-space x-coordinate.</param>
    /// <param name="y">The source-space y-coordinate.</param>
    /// <returns>The configured RawImage.</returns>
    private static RawImage CreateRawImage(
        string name,
        Transform parent,
        string texturePath,
        int x,
        int y
    )
    {
        RawImage image = CreateRawButton(name, parent, texturePath);
        Texture texture = image.texture;
        int width = GetTextureSourceWidthOrDefault(texture, 14);
        int height = GetTextureSourceHeightOrDefault(texture, 14);
        SetSourceRect(image.rectTransform, x, y, width, height);
        return image;
    }

    /// <summary>
    /// Authors one RawImage with an explicit source-space rectangle.
    /// </summary>
    /// <param name="name">The image object name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <param name="texturePath">The optional texture asset path.</param>
    /// <param name="x">The source-space x-coordinate.</param>
    /// <param name="y">The source-space y-coordinate.</param>
    /// <param name="width">The source-space width.</param>
    /// <param name="height">The source-space height.</param>
    /// <returns>The configured RawImage.</returns>
    private static RawImage CreateRawImage(
        string name,
        Transform parent,
        string texturePath,
        int x,
        int y,
        int width,
        int height
    )
    {
        RawImage image = CreateRawButton(name, parent, texturePath);
        SetSourceRect(image.rectTransform, x, y, width, height);
        return image;
    }

    /// <summary>
    /// Authors one RawImage from a complete source-space layout.
    /// </summary>
    /// <param name="name">The image object name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <param name="texturePath">The optional texture asset path.</param>
    /// <param name="layout">The required source-space layout.</param>
    /// <returns>The configured RawImage.</returns>
    private static RawImage CreateRawImage(
        string name,
        Transform parent,
        string texturePath,
        SourceRectLayout layout
    )
    {
        if (layout == null)
            throw new MissingReferenceException($"{name} layout is missing.");

        return CreateRawImage(
            name,
            parent,
            texturePath,
            layout.X,
            layout.Y,
            layout.Width,
            layout.Height
        );
    }

    /// <summary>
    /// Authors a button and explicitly wired pressed-state visual on a RawImage.
    /// </summary>
    /// <param name="image">The button target image.</param>
    /// <returns>The configured button.</returns>
    private static Button CreateButton(RawImage image)
    {
        image.raycastTarget = true;
        Button button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.None;
        RawImagePressVisual pressVisual = EnableRuntimeComponent(
            image.gameObject.AddComponent<RawImagePressVisual>()
        );
        AssignReference(pressVisual, "image", image);
        AssignReference(pressVisual, "button", button);
        pressVisual.SetTextures(image.texture, null);
        ConvertToPressVisualBinding(image.gameObject);
        return button;
    }

    /// <summary>
    /// Adds subdued pointer feedback to a location-link glyph.
    /// </summary>
    /// <param name="button">The location-link button to configure.</param>
    private static void ConfigureLocationLinkButton(Button button)
    {
        button.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 1f, 1f, 0.72f);
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = new Color(1f, 1f, 1f, 0.55f);
        colors.fadeDuration = 0.05f;
        button.colors = colors;
    }

    /// <summary>
    /// Converts an authored texture asset path to its stable runtime content address.
    /// </summary>
    /// <param name="texturePath">The authored texture asset path.</param>
    /// <returns>The extension-free content address.</returns>
    private static string ToContentAddress(string texturePath)
    {
        int separatorIndex = texturePath.LastIndexOf('/');
        int extensionIndex = texturePath.LastIndexOf('.');
        return extensionIndex > separatorIndex ? texturePath[..extensionIndex] : texturePath;
    }

    /// <summary>
    /// Attaches a runtime binding that restores a raw image texture from installation content.
    /// </summary>
    /// <param name="image">The raw image restored at runtime.</param>
    /// <param name="texturePath">The authored content texture asset path.</param>
    private static void AttachTextureBinding(RawImage image, string texturePath)
    {
        string address = ToContentAddress(texturePath);
        if (image.TryGetComponent(out RawImagePressVisual _))
        {
            ContentTextureBinding textureBinding = image.GetComponent<ContentTextureBinding>();
            if (textureBinding != null)
                Object.DestroyImmediate(textureBinding);

            ContentPressVisualBinding pressBinding =
                image.GetComponent<ContentPressVisualBinding>()
                ?? image.gameObject.AddComponent<ContentPressVisualBinding>();
            pressBinding.SetAddresses(address, null);
            return;
        }

        ContentTextureBinding binding = image.GetComponent<ContentTextureBinding>();
        if (binding == null)
            binding = image.gameObject.AddComponent<ContentTextureBinding>();
        binding.SetAddress(address);
    }

    /// <summary>
    /// Replaces an image's static texture binding with a press-visual binding when the image
    /// becomes a button, so the press visual (which owns the image's texture at runtime) is
    /// restored instead of being clobbered by the stripped static binding.
    /// </summary>
    /// <param name="target">The button object carrying the image, press visual, and binding.</param>
    private static void ConvertToPressVisualBinding(GameObject target)
    {
        ContentTextureBinding textureBinding = target.GetComponent<ContentTextureBinding>();
        if (textureBinding == null)
            return;

        ContentPressVisualBinding pressBinding = target.AddComponent<ContentPressVisualBinding>();
        pressBinding.SetAddresses(textureBinding.Address, null);
        Object.DestroyImmediate(textureBinding);
    }

    /// <summary>
    /// Authors one button for each RawImage in stable input order.
    /// </summary>
    /// <param name="images">The ordered target images.</param>
    /// <returns>The authored buttons.</returns>
    private static List<Button> CreateButtons(IReadOnlyList<RawImage> images)
    {
        List<Button> buttons = new List<Button>();
        for (int i = 0; i < images.Count; i++)
            buttons.Add(CreateButton(images[i]));

        return buttons;
    }

    /// <summary>
    /// Authors a draggable window title image.
    /// </summary>
    /// <param name="window">The owning window.</param>
    /// <param name="windowWidth">The authored window width.</param>
    /// <returns>The configured title image.</returns>
    private static RawImage CreateWindowTitleImage(UIWindow window, int windowWidth)
    {
        RawImage title = CreateRawImage(
            "TitleImage",
            window.transform,
            PreviewTheme?.WindowTitleTheme?.ActiveImagePath,
            2,
            2
        );
        int height = GetTextureSourceHeightOrDefault(title.texture, 14);
        SetSourceRect(title.rectTransform, 2, 2, windowWidth - 4, height);
        title.raycastTarget = true;
        ConfigureWindowDragHandle(title.gameObject, window);
        return title;
    }

    /// <summary>
    /// Builds the shared title and action controls for the four planet windows.
    /// </summary>
    /// <param name="window">The window shell owning the header.</param>
    /// <param name="windowWidth">The source width of the window.</param>
    /// <param name="windowHeight">The source height of the window.</param>
    /// <returns>The title artwork and caption used by the window's render data.</returns>
    private static (RawImage Title, TextMeshProUGUI Caption) CreatePlanetWindowHeader(
        UIWindow window,
        int windowWidth,
        int windowHeight
    )
    {
        RawImage title = CreateWindowTitleImage(window, windowWidth);
        TextMeshProUGUI caption = CreateTextLabel("CaptionTextField", window.transform);
        caption.text = "Corellia";
        caption.color = Color.black;
        caption.fontSize = 12;
        caption.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(caption.rectTransform, 19, 4, 150, 16);

        RectTransform buttons = CreateSourceRectLayer(
            "Buttons",
            window.transform,
            windowWidth,
            windowHeight
        );
        List<RawImage> buttonImages = new List<RawImage>
        {
            CreateRawImage(
                "OpenSectorButtonImage",
                buttons,
                _windowOpenSectorPreviewPath,
                3,
                3,
                _windowChromeButtonWidth,
                _windowChromeButtonHeight
            ),
            CreateRawImage(
                "MinimizeButtonImage",
                buttons,
                _windowMinimizePreviewPath,
                windowWidth - 31,
                3,
                _windowChromeButtonWidth,
                _windowChromeButtonHeight
            ),
            CreateRawImage(
                "CloseButtonImage",
                buttons,
                _windowClosePreviewPath,
                windowWidth - 17,
                3,
                _windowChromeButtonWidth,
                _windowChromeButtonHeight
            ),
        };
        int[] buttonActions =
        {
            StrategyWindowButtonActions.OpenSector,
            StrategyWindowButtonActions.MinimizeWindow,
            StrategyWindowButtonActions.CloseWindow,
        };
        ConfigureWindowButtons(window, buttonImages, buttonActions);
        PlanetWindowHeader header = window.gameObject.AddComponent<PlanetWindowHeader>();
        AssignReference(header, "title", title);
        AssignReference(header, "caption", caption);
        AssignReference(header, "openSector", buttonImages[0].GetComponent<RawImagePressVisual>());
        AssignReference(header, "minimize", buttonImages[1].GetComponent<RawImagePressVisual>());
        AssignReference(header, "close", buttonImages[2].GetComponent<RawImagePressVisual>());
        foreach (Graphic control in new Graphic[] { title, caption }.Concat(buttonImages))
            control
                .gameObject.AddComponent<InterfaceLayerBinding>()
                .Configure("PlanetWindowHeader/" + control.name);
        return (title, caption);
    }

    /// <summary>
    /// Adds a drag handle with an explicit reference to its authored owning window.
    /// </summary>
    /// <param name="handleObject">The generated drag-surface GameObject.</param>
    /// <param name="window">The authored owning window.</param>
    private static void ConfigureWindowDragHandle(GameObject handleObject, UIWindow window)
    {
        if (window == null)
            throw new MissingReferenceException($"{handleObject.name} has no owning UIWindow.");
        if (!handleObject.transform.IsChildOf(window.transform))
            throw new System.InvalidOperationException(
                $"{handleObject.name} is not a child of {window.name}."
            );

        UIWindowDragHandle dragHandle = EnableRuntimeComponent(
            handleObject.AddComponent<UIWindowDragHandle>()
        );
        AssignReference(dragHandle, "window", window);
    }

    /// <summary>
    /// Authors a UIWindow's ordered action-button mapping.
    /// </summary>
    /// <param name="window">The generated window shell.</param>
    /// <param name="images">The ordered command images.</param>
    /// <param name="actions">The ordered command identifiers.</param>
    private static void ConfigureWindowButtons(
        UIWindow window,
        IReadOnlyList<RawImage> images,
        IReadOnlyList<int> actions
    )
    {
        if (window == null || images == null || actions == null)
            return;

        ConfigureWindowRoot(window);

        List<Button> buttons = new List<Button>();
        List<int> assignedActions = new List<int>();
        int count = Mathf.Min(images.Count, actions.Count);
        for (int i = 0; i < count; i++)
        {
            Button button = ConfigureWindowButton(images[i], actions[i]);
            if (button == null)
                continue;

            buttons.Add(button);
            assignedActions.Add(actions[i]);
        }

        AssignReferenceArray(window, "actionButtons", buttons);
        AssignIntArray(window, "buttonActions", assignedActions);
    }

    /// <summary>
    /// Authors the shared UIWindow interaction group and its explicit default state.
    /// </summary>
    /// <param name="window">The generated window shell.</param>
    private static void ConfigureWindowRoot(UIWindow window)
    {
        EnableRuntimeComponent(window);
        CanvasGroup inputGroup = window.GetComponent<CanvasGroup>();
        if (inputGroup == null)
            inputGroup = window.gameObject.AddComponent<CanvasGroup>();

        inputGroup.alpha = 1f;
        inputGroup.interactable = true;
        inputGroup.blocksRaycasts = true;
        inputGroup.ignoreParentGroups = false;
        AssignReference(window, "inputGroup", inputGroup);
    }

    /// <summary>
    /// Authors one window action button when its image and action are valid.
    /// </summary>
    /// <param name="image">The target image.</param>
    /// <param name="action">The semantic window action.</param>
    /// <returns>The configured button, or null when no control is required.</returns>
    private static Button ConfigureWindowButton(RawImage image, int action)
    {
        if (image == null || action == 0)
            return null;

        Button button = CreateButton(image);
        string pressedTexturePath = GetWindowButtonPressedTexturePath(action);
        image
            .GetComponent<RawImagePressVisual>()
            .SetTextures(
                image.texture,
                string.IsNullOrEmpty(pressedTexturePath) ? null : LoadTexture(pressedTexturePath)
            );
        SetPressedBindingAddress(image, pressedTexturePath);
        return button;
    }

    /// <summary>
    /// Stores a shared window button's pressed-state address in its runtime binding.
    /// </summary>
    /// <param name="image">The button image carrying the press-visual binding.</param>
    /// <param name="pressedTexturePath">The authored pressed-state texture path.</param>
    private static void SetPressedBindingAddress(RawImage image, string pressedTexturePath)
    {
        if (string.IsNullOrEmpty(pressedTexturePath))
            return;

        ContentPressVisualBinding binding = image.GetComponent<ContentPressVisualBinding>();
        if (binding == null)
            throw new MissingReferenceException($"{image.name} press-visual binding is missing.");

        binding.SetAddresses(binding.UpAddress, ToContentAddress(pressedTexturePath));
    }

    /// <summary>
    /// Resolves the authored pressed texture path for one shared window-shell action.
    /// </summary>
    /// <param name="action">The semantic window-shell action.</param>
    /// <returns>The pressed texture path, or null when the action has no authored pressed state.</returns>
    private static string GetWindowButtonPressedTexturePath(int action)
    {
        return action switch
        {
            StrategyWindowButtonActions.OpenSector => _windowOpenSectorDownPreviewPath,
            StrategyWindowButtonActions.MinimizeWindow => _windowMinimizeDownPreviewPath,
            StrategyWindowButtonActions.CloseWindow => _windowCloseDownPreviewPath,
            StrategyWindowButtonActions.SwapWindow =>
                "Application/Strategy/UI/Windows/ui_strategyview_planetsector_window_swap_button_pressed.png",
            _ => null,
        };
    }

    /// <summary>
    /// Authors the fixed utility-window command image slots.
    /// </summary>
    /// <param name="parent">The window transform.</param>
    /// <param name="layoutName">The command layout name.</param>
    /// <param name="useUpperLayout">Whether to use the upper command layout.</param>
    /// <param name="fourButtons">Whether to author four command slots.</param>
    /// <returns>The authored command images.</returns>
    private static List<RawImage> CreateUtilityDialogButtonSlots(
        Transform parent,
        string layoutName,
        bool useUpperLayout,
        bool fourButtons
    )
    {
        string[] texturePaths =
        {
            PreviewTheme?.StrategyWindows?.Finder?.CloseButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Finder?.TargetButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Finder?.ShipButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Finder?.FleetButton?.UpImagePath,
        };
        string[] commandNames = { "Close", "Target", "Ship", "Fleet" };
        int[] yPositions = useUpperLayout ? new[] { 21, 89, 143, 197 } : new[] { 25, 93, 147, 201 };
        int count = fourButtons ? 4 : 2;
        List<RawImage> images = new List<RawImage>();
        for (int i = 0; i < count; i++)
        {
            RawImage image = CreateRawButton(
                $"{layoutName}{commandNames[i]}ButtonImage",
                parent,
                texturePaths[i]
            );
            Texture texture = image.texture;
            int width = GetTextureSourceWidthOrDefault(texture, 44);
            int height = GetTextureSourceHeightOrDefault(texture, 41);
            int sideOffset =
                useUpperLayout ? 0
                : fourButtons ? 15
                : 12;
            SetSourceRect(
                image.rectTransform,
                470 - width - sideOffset,
                yPositions[i],
                width,
                height
            );
            images.Add(image);
        }

        return images;
    }

    /// <summary>
    /// Authors the fixed encyclopedia command image slots.
    /// </summary>
    /// <param name="parent">The encyclopedia window transform.</param>
    /// <param name="layoutName">The command layout name.</param>
    /// <param name="useUpperLayout">Whether to use the upper command layout.</param>
    /// <returns>The authored command images.</returns>
    private static List<RawImage> CreateEncyclopediaDialogButtonSlots(
        Transform parent,
        string layoutName,
        bool useUpperLayout
    )
    {
        string[] texturePaths =
        {
            PreviewTheme?.StrategyWindows?.Encyclopedia?.CloseButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.TopicButton?.UpImagePath,
            PreviewTheme?.StrategyWindows?.Encyclopedia?.IndexButton?.UpImagePath,
        };
        string[] commandNames = { "Close", "Topic", "Index" };
        int[] yPositions = useUpperLayout ? new[] { 21, 89, 143 } : new[] { 25, 93, 147 };
        List<RawImage> images = new List<RawImage>();
        for (int i = 0; i < texturePaths.Length; i++)
        {
            RawImage image = CreateRawButton(
                $"{layoutName}{commandNames[i]}ButtonImage",
                parent,
                texturePaths[i]
            );
            Texture texture = image.texture;
            int width = GetTextureSourceWidthOrDefault(texture, 44);
            int height = GetTextureSourceHeightOrDefault(texture, 41);
            int sideOffset = useUpperLayout ? 0 : 15;
            SetSourceRect(
                image.rectTransform,
                470 - width - sideOffset,
                yPositions[i],
                width,
                height
            );
            images.Add(image);
        }

        return images;
    }

    /// <summary>
    /// Authors one RawImage anchored to its parent's right center.
    /// </summary>
    /// <param name="name">The image object name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <param name="texturePath">The texture asset path.</param>
    /// <returns>The configured RawImage.</returns>
    private static RawImage CreateRightCenteredRawImage(
        string name,
        Transform parent,
        string texturePath
    )
    {
        RawImage image = CreateRawButton(name, parent, texturePath);
        Texture texture = image.texture;
        int width = GetTextureSourceWidthOrDefault(texture, 14);
        int height = GetTextureSourceHeightOrDefault(texture, 14);
        SetRightCenteredRect(image.rectTransform, width, height);
        return image;
    }

    /// <summary>
    /// Authors one consistently styled TMP label.
    /// </summary>
    /// <param name="name">The label object name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <returns>The configured label.</returns>
    private static TextMeshProUGUI CreateTextLabel(string name, Transform parent)
    {
        GameObject labelObject = new GameObject(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(TextMeshProUGUI),
            typeof(Shadow)
        );
        labelObject.transform.SetParent(parent, false);

        TextMeshProUGUI label = labelObject.GetComponent<TextMeshProUGUI>();
        label.text = "Corellian";
        label.color = Color.yellow;
        label.fontSize = 13;
        label.alignment = TextAlignmentOptions.Top;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;

        Shadow shadow = labelObject.GetComponent<Shadow>();
        shadow.effectColor = Color.black;
        shadow.effectDistance = new Vector2(1f, -1f);
        return label;
    }

    /// <summary>
    /// Instantiates and configures a nested shared single-line TMP input prefab.
    /// </summary>
    /// <param name="name">The input instance name.</param>
    /// <param name="parent">The generated parent transform.</param>
    /// <param name="placeholderText">The initial placeholder text.</param>
    /// <param name="x">The source-space x-coordinate.</param>
    /// <param name="y">The source-space y-coordinate.</param>
    /// <param name="width">The source-space width.</param>
    /// <param name="height">The source-space height.</param>
    /// <returns>The nested TMP input instance.</returns>
    private static TMP_InputField CreateTextInputField(
        string name,
        Transform parent,
        string placeholderText,
        int x,
        int y,
        int width,
        int height
    )
    {
        TMP_InputField input = InstantiatePrefabComponent<TMP_InputField>(
            _commonTextInputPrefabPath,
            parent
        );
        GameObject inputObject = input.gameObject;
        inputObject.name = name;
        RectTransform rect = input.transform as RectTransform;
        SetSourceRect(rect, x, y, width, height);

        Image image = input.GetComponent<Image>();
        image.color = Color.clear;
        image.raycastTarget = true;

        TextMeshProUGUI text = input.textComponent as TextMeshProUGUI;
        if (text == null)
            throw new MissingReferenceException($"{name}/Text is missing.");
        text.text = string.Empty;
        text.color = Color.white;
        text.fontSize = 12;
        text.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(text.rectTransform, 2, 1, width - 2, height - 2);

        TextMeshProUGUI placeholder = input.placeholder as TextMeshProUGUI;
        if (placeholder == null)
            throw new MissingReferenceException($"{name}/Placeholder is missing.");
        placeholder.text = placeholderText;
        placeholder.color = Color.white;
        placeholder.fontSize = 12;
        placeholder.alignment = TextAlignmentOptions.TopLeft;
        SetSourceRect(placeholder.rectTransform, 2, 1, width - 2, height - 2);

        input.enabled = true;
        input.targetGraphic = image;
        input.transition = Selectable.Transition.None;
        input.lineType = TMP_InputField.LineType.SingleLine;
        if (input.textViewport == null || input.textViewport == rect)
            throw new MissingReferenceException($"{name}/TextViewport is missing or invalid.");
        input.textComponent = text;
        input.placeholder = placeholder;
        return input;
    }

    /// <summary>
    /// Authors one segmented planet-sector status bar.
    /// </summary>
    /// <param name="name">The bar object name.</param>
    /// <param name="parent">The planet view transform.</param>
    /// <param name="y">The source-space y-coordinate.</param>
    /// <param name="cellCount">The number of authored segmented cells.</param>
    /// <param name="fillColor">The occupied-cell color.</param>
    /// <param name="emptyColor">The unoccupied-cell color.</param>
    /// <returns>The authored bar parts.</returns>
    private static BarPrefabParts CreateBar(
        string name,
        Transform parent,
        int y,
        int cellCount,
        Color fillColor,
        Color emptyColor
    )
    {
        RectTransform root = CreateChildLayer(name, parent);
        SetSourceRect(root, 10, y, _planetPreviewWidth, 3);
        Image background = CreateImage("BackgroundImage", root);
        background.color = new Color32(160, 160, 160, 255);
        SetSourceRect(background.rectTransform, 0, 0, _planetPreviewWidth, 3);

        Image fill = CreateImage("FillImage", root);
        SetSourceRect(fill.rectTransform, 0, 0, _planetPreviewWidth, 3);
        fill.gameObject.SetActive(false);

        List<Image> cells = new List<Image>();
        for (int i = 0; i < cellCount; i++)
        {
            Image cell = CreateImage($"Segment{i}Image", root);
            cell.color = i < 7 ? fillColor : emptyColor;
            SetSourceRect(cell.rectTransform, 1 + i * 3, 0, 2, 3);
            cells.Add(cell);
        }

        return new BarPrefabParts(root, background, fill, cells);
    }

    /// <summary>
    /// Authors a compact used/total readout for a planet with oversized resource bars.
    /// </summary>
    /// <param name="name">The resource value name.</param>
    /// <param name="parent">The planet view transform.</param>
    /// <param name="x">The source-space horizontal position.</param>
    /// <param name="width">The portion of the planet width reserved for this resource.</param>
    /// <param name="color">The resource text color.</param>
    /// <returns>The initially hidden resource value label.</returns>
    private static TextMeshProUGUI CreateResourceValue(
        string name,
        Transform parent,
        int x,
        int width,
        Color color
    )
    {
        TextMeshProUGUI value = CreateTextLabel(name, parent);
        value.text = "0/0";
        value.color = color;
        value.fontSize = 7;
        value.alignment = TextAlignmentOptions.Center;
        value.overflowMode = TextOverflowModes.Ellipsis;
        int height = Mathf.CeilToInt(value.GetPreferredValues(value.text).y);
        SetSourceRect(value.rectTransform, x, 39, width, height);
        value.gameObject.SetActive(false);
        return value;
    }

    /// <summary>
    /// Authors one continuous planet-sector status bar.
    /// </summary>
    /// <param name="name">The bar object name.</param>
    /// <param name="parent">The planet view transform.</param>
    /// <param name="y">The source-space y-coordinate.</param>
    /// <param name="color">The fill color.</param>
    /// <returns>The authored bar parts.</returns>
    private static BarPrefabParts CreateFillBar(string name, Transform parent, int y, Color color)
    {
        RectTransform root = CreateChildLayer(name, parent);
        SetSourceRect(root, 10, y, _planetPreviewWidth, 3);
        Image background = CreateImage("BackgroundImage", root);
        background.color = Color.green;
        SetSourceRect(background.rectTransform, 0, 0, _planetPreviewWidth, 3);

        Image fill = CreateImage("FillImage", root);
        fill.color = color;
        SetSourceRect(fill.rectTransform, 0, 0, 24, 3);
        return new BarPrefabParts(root, background, fill, new List<Image>());
    }

    /// <summary>
    /// Authors one non-raycasting UGUI Image.
    /// </summary>
    /// <param name="name">The image object name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <returns>The configured image.</returns>
    private static Image CreateImage(string name, Transform parent)
    {
        GameObject imageObject = new GameObject(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    /// <summary>
    /// Gets the authored orange status color.
    /// </summary>
    /// <returns>The status color.</returns>
    private static Color Orange()
    {
        return new Color32(236, 106, 46, 255);
    }

    /// <summary>
    /// Stretches a RectTransform across its parent without offsets.
    /// </summary>
    /// <param name="rect">The target transform.</param>
    private static void FillParent(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
    }

    /// <summary>
    /// Applies the fixed Strategy source surface rectangle.
    /// </summary>
    /// <param name="rect">The target transform.</param>
    private static void SetStrategySurfaceRect(RectTransform rect)
    {
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(_screenWidth, _screenHeight);
        rect.anchoredPosition = Vector2.zero;
    }

    /// <summary>
    /// Applies one top-left source-space rectangle.
    /// </summary>
    /// <param name="rect">The target transform.</param>
    /// <param name="x">The source-space x-coordinate.</param>
    /// <param name="y">The source-space y-coordinate.</param>
    /// <param name="width">The source-space width.</param>
    /// <param name="height">The source-space height.</param>
    private static void SetSourceRect(RectTransform rect, int x, int y, int width, int height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        rect.localScale = Vector3.one;
    }

    /// <summary>
    /// Converts imported texture pixels to source-space units.
    /// </summary>
    /// <param name="texturePixels">The imported texture dimension.</param>
    /// <returns>The rounded source-space dimension.</returns>
    private static int ToSourceUnits(int texturePixels)
    {
        return Mathf.RoundToInt(texturePixels / _sourcePixelsPerUnit);
    }

    /// <summary>
    /// Gets a texture's source width or a fallback when the texture is unavailable.
    /// </summary>
    /// <param name="texture">The optional texture.</param>
    /// <param name="fallback">The fallback source width.</param>
    /// <returns>The resolved source width.</returns>
    private static int GetTextureSourceWidthOrDefault(Texture texture, int fallback)
    {
        int width = UILayout.GetTextureSourceWidth(texture);
        return width > 0 ? width : fallback;
    }

    /// <summary>
    /// Gets a texture's source height or a fallback when the texture is unavailable.
    /// </summary>
    /// <param name="texture">The optional texture.</param>
    /// <param name="fallback">The fallback source height.</param>
    /// <returns>The resolved source height.</returns>
    private static int GetTextureSourceHeightOrDefault(Texture texture, int fallback)
    {
        int height = UILayout.GetTextureSourceHeight(texture);
        return height > 0 ? height : fallback;
    }

    /// <summary>
    /// Applies a source layout with explicit fallback dimensions.
    /// </summary>
    /// <param name="rect">The target transform.</param>
    /// <param name="layout">The optional source layout.</param>
    /// <param name="fallbackX">The fallback x-coordinate.</param>
    /// <param name="fallbackY">The fallback y-coordinate.</param>
    /// <param name="fallbackWidth">The fallback width.</param>
    /// <param name="fallbackHeight">The fallback height.</param>
    private static void SetSourceRect(
        RectTransform rect,
        SourceRectLayout layout,
        int fallbackX,
        int fallbackY,
        int fallbackWidth,
        int fallbackHeight
    )
    {
        SetSourceRect(
            rect,
            layout?.X ?? fallbackX,
            layout?.Y ?? fallbackY,
            layout?.Width ?? fallbackWidth,
            layout?.Height ?? fallbackHeight
        );
    }

    /// <summary>
    /// Applies a right-centered rectangle with fixed dimensions.
    /// </summary>
    /// <param name="rect">The target transform.</param>
    /// <param name="width">The source-space width.</param>
    /// <param name="height">The source-space height.</param>
    private static void SetRightCenteredRect(RectTransform rect, int width, int height)
    {
        rect.anchorMin = new Vector2(1f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(width, height);
        rect.localScale = Vector3.one;
    }

    /// <summary>
    /// Loads an optional application texture.
    /// </summary>
    /// <param name="path">The optional Unity asset path.</param>
    /// <returns>The loaded texture, or null.</returns>
    private static Texture2D LoadTexture(string path)
    {
        if (
            string.IsNullOrEmpty(path)
            || !path.StartsWith("Application/", System.StringComparison.Ordinal)
                && !path.StartsWith("Pack/", System.StringComparison.Ordinal)
        )
        {
            return null;
        }

        return ContentPackEditor.Assets.GetTexture(path);
    }

    /// <summary>
    /// Loads an optional application texture.
    /// </summary>
    /// <param name="path">The optional Unity asset path.</param>
    /// <returns>The loaded texture, or null.</returns>
    private static Texture2D LoadOptionalTexture(string path)
    {
        return LoadTexture(path);
    }

    /// <summary>
    /// Loads one texture from the Strategy View HD art root.
    /// </summary>
    /// <param name="assetName">The texture asset name.</param>
    /// <returns>The loaded texture, or null.</returns>
    private static Texture2D LoadStrategyViewTexture(string assetName)
    {
        return LoadTexture("Application/Strategy/UI/Windows/" + assetName + ".png");
    }

    /// <summary>
    /// Assigns one required serialized object reference.
    /// </summary>
    /// <param name="target">The serialized target.</param>
    /// <param name="propertyName">The serialized property name.</param>
    /// <param name="value">The object reference value.</param>
    private static void AssignReference(Object target, string propertyName, Object value)
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = FindRequiredProperty(target, serializedObject, propertyName);
        property.objectReferenceValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns the complete serialized visual graph for a unit-card template.
    /// </summary>
    /// <param name="view">The generated unit-card view.</param>
    /// <param name="hitAreaImage">The card hit-area image.</param>
    /// <param name="backgroundImage">The card background image.</param>
    /// <param name="enrouteOverlayImage">The enroute overlay image.</param>
    /// <param name="damagedOverlayImage">The damaged overlay image.</param>
    /// <param name="entityImage">The entity image.</param>
    /// <param name="statsOverlayImage">The generated stat-graph overlay image.</param>
    /// <param name="capturedOverlayImage">The captured overlay image.</param>
    /// <param name="selectionImage">The selection image.</param>
    /// <param name="starfighterBadgeImage">The starfighter badge image.</param>
    /// <param name="troopBadgeImage">The troop badge image.</param>
    /// <param name="personnelBadgeImage">The personnel badge image.</param>
    /// <param name="nameTextField">The primary name field.</param>
    /// <param name="alternateNameTextTemplate">The alternate-name template.</param>
    /// <param name="disabledHyperdriveBadgeImage">The optional disabled hyperdrive badge.</param>
    private static void AssignUnitCardReferences(
        StrategyUnitCardView view,
        RawImage hitAreaImage,
        RawImage backgroundImage,
        RawImage enrouteOverlayImage,
        RawImage damagedOverlayImage,
        RawImage entityImage,
        RawImage statsOverlayImage,
        RawImage capturedOverlayImage,
        RawImage selectionImage,
        RawImage starfighterBadgeImage,
        RawImage troopBadgeImage,
        RawImage personnelBadgeImage,
        TextMeshProUGUI nameTextField,
        TextMeshProUGUI alternateNameTextTemplate,
        RawImage disabledHyperdriveBadgeImage = null
    )
    {
        AssignReference(view, "hitAreaImage", hitAreaImage);
        AssignReference(view, "backgroundImage", backgroundImage);
        AssignReference(view, "enrouteOverlayImage", enrouteOverlayImage);
        AssignReference(view, "damagedOverlayImage", damagedOverlayImage);
        AssignReference(view, "entityImage", entityImage);
        AssignReference(view, "statsOverlayImage", statsOverlayImage);
        AssignReference(view, "capturedOverlayImage", capturedOverlayImage);
        AssignReference(view, "selectionImage", selectionImage);
        AssignReference(view, "disabledHyperdriveBadgeImage", disabledHyperdriveBadgeImage);
        AssignReference(view, "starfighterBadgeImage", starfighterBadgeImage);
        AssignReference(view, "troopBadgeImage", troopBadgeImage);
        AssignReference(view, "personnelBadgeImage", personnelBadgeImage);
        AssignReference(view, "nameTextField", nameTextField);
        AssignReference(view, "alternateNameTextTemplate", alternateNameTextTemplate);
    }

    /// <summary>
    /// Assigns one required serialized Vector2Int value.
    /// </summary>
    /// <param name="target">The serialized target.</param>
    /// <param name="propertyName">The serialized property name.</param>
    /// <param name="value">The value to assign.</param>
    private static void AssignVector2Int(Object target, string propertyName, Vector2Int value)
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = FindRequiredProperty(target, serializedObject, propertyName);
        property.vector2IntValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns one required serialized floating-point value.
    /// </summary>
    /// <param name="target">The serialized target.</param>
    /// <param name="propertyName">The serialized property name.</param>
    /// <param name="value">The value to assign.</param>
    private static void AssignFloat(Object target, string propertyName, float value)
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = FindRequiredProperty(target, serializedObject, propertyName);
        property.floatValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns one required serialized Boolean value.
    /// </summary>
    /// <param name="target">The serialized target.</param>
    /// <param name="propertyName">The serialized property name.</param>
    /// <param name="value">The value to assign.</param>
    private static void AssignBool(Object target, string propertyName, bool value)
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = FindRequiredProperty(target, serializedObject, propertyName);
        property.boolValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns one required serialized color value.
    /// </summary>
    /// <param name="target">The serialized target.</param>
    /// <param name="propertyName">The serialized property name.</param>
    /// <param name="value">The value to assign.</param>
    private static void AssignColor(Object target, string propertyName, Color value)
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = FindRequiredProperty(target, serializedObject, propertyName);
        property.colorValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns one required serialized integer value.
    /// </summary>
    /// <param name="target">The serialized target.</param>
    /// <param name="propertyName">The serialized property name.</param>
    /// <param name="value">The value to assign.</param>
    private static void AssignInt(Object target, string propertyName, int value)
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = FindRequiredProperty(target, serializedObject, propertyName);
        property.intValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns the authored default offsets for generated Strategy windows.
    /// </summary>
    /// <param name="windowsView">The generated window layer.</param>
    private static void AssignWindowLayerLayout(StrategyWindowLayerView windowsView)
    {
        AssignVector2Int(
            windowsView,
            "constructionWindowOffset",
            new Vector2Int(_constructionWindowOffsetX, _constructionWindowOffsetY)
        );
        AssignInt(windowsView, "itemDragStartDistance", _itemDragStartDistance);
    }

    /// <summary>
    /// Assigns one required serialized array of Unity object references.
    /// </summary>
    /// <typeparam name="T">The Unity object reference type.</typeparam>
    /// <param name="target">The serialized target.</param>
    /// <param name="propertyName">The serialized array property name.</param>
    /// <param name="values">The ordered reference values.</param>
    private static void AssignReferenceArray<T>(
        Object target,
        string propertyName,
        IReadOnlyList<T> values
    )
        where T : Object
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = FindRequiredProperty(target, serializedObject, propertyName);
        property.arraySize = values.Count;
        for (int i = 0; i < values.Count; i++)
            property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];

        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns one required serialized integer array.
    /// </summary>
    /// <param name="target">The serialized target.</param>
    /// <param name="propertyName">The serialized array property name.</param>
    /// <param name="values">The ordered integer values.</param>
    private static void AssignIntArray(
        Object target,
        string propertyName,
        IReadOnlyList<int> values
    )
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = FindRequiredProperty(target, serializedObject, propertyName);
        property.arraySize = values.Count;
        for (int i = 0; i < values.Count; i++)
            property.GetArrayElementAtIndex(i).intValue = values[i];

        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns every generated Strategy window prefab to the root registry.
    /// </summary>
    /// <param name="target">The generated Strategy window layer.</param>
    /// <param name="planetSectorWindowPrefab">The planet-sector window prefab.</param>
    /// <param name="facilityWindowPrefab">The facility window prefab.</param>
    /// <param name="defenseWindowPrefab">The defense window prefab.</param>
    /// <param name="fleetWindowPrefab">The fleet window prefab.</param>
    /// <param name="missionsWindowPrefab">The missions window prefab.</param>
    /// <param name="constructionWindowPrefab">The construction window prefab.</param>
    /// <param name="missionCreateWindowPrefab">The mission-creation window prefab.</param>
    /// <param name="statusWindowPrefab">The status window prefab.</param>
    /// <param name="advisorReportWindowPrefab">The advisor-report window prefab.</param>
    /// <param name="messagesWindowPrefab">The messages window prefab.</param>
    /// <param name="confirmDialogWindowPrefab">The confirmation-dialog window prefab.</param>
    /// <param name="battleAlertWindowPrefab">The battle-alert window prefab.</param>
    /// <param name="finderWindowPrefab">The Finder window prefab.</param>
    /// <param name="encyclopediaWindowPrefab">The encyclopedia window prefab.</param>
    /// <param name="optionsMenuWindowPrefab">The shared Options window prefab.</param>
    private static void AssignWindowPrefabs(
        StrategyWindowLayerView target,
        PlanetSectorWindowView planetSectorWindowPrefab,
        FacilityWindowView facilityWindowPrefab,
        DefenseWindowView defenseWindowPrefab,
        FleetWindowView fleetWindowPrefab,
        MissionsWindowView missionsWindowPrefab,
        ConstructionWindowView constructionWindowPrefab,
        MissionCreateWindowView missionCreateWindowPrefab,
        StatusWindowView statusWindowPrefab,
        AdvisorReportWindowView advisorReportWindowPrefab,
        MessagesWindowView messagesWindowPrefab,
        ConfirmDialogWindowView confirmDialogWindowPrefab,
        BattleAlertWindowView battleAlertWindowPrefab,
        FinderWindowView finderWindowPrefab,
        EncyclopediaWindowView encyclopediaWindowPrefab,
        OptionsMenuView optionsMenuWindowPrefab
    )
    {
        AssignWindowPrefab(target, "planetSectorWindowPrefab", planetSectorWindowPrefab);
        AssignWindowPrefab(target, "facilityWindowPrefab", facilityWindowPrefab);
        AssignWindowPrefab(target, "defenseWindowPrefab", defenseWindowPrefab);
        AssignWindowPrefab(target, "fleetWindowPrefab", fleetWindowPrefab);
        AssignWindowPrefab(target, "missionsWindowPrefab", missionsWindowPrefab);
        AssignWindowPrefab(target, "constructionWindowPrefab", constructionWindowPrefab);
        AssignWindowPrefab(target, "missionCreateWindowPrefab", missionCreateWindowPrefab);
        AssignWindowPrefab(target, "statusWindowPrefab", statusWindowPrefab);
        AssignWindowPrefab(target, "advisorReportWindowPrefab", advisorReportWindowPrefab);
        AssignWindowPrefab(target, "messagesWindowPrefab", messagesWindowPrefab);
        AssignWindowPrefab(target, "confirmDialogWindowPrefab", confirmDialogWindowPrefab);
        AssignWindowPrefab(target, "battleAlertWindowPrefab", battleAlertWindowPrefab);
        AssignWindowPrefab(target, "finderWindowPrefab", finderWindowPrefab);
        AssignWindowPrefab(target, "encyclopediaWindowPrefab", encyclopediaWindowPrefab);
        AssignWindowPrefab(target, "_optionsMenuWindowPrefab", optionsMenuWindowPrefab);
    }

    /// <summary>
    /// Validates and assigns one generated window prefab.
    /// </summary>
    /// <param name="target">The generated Strategy window layer.</param>
    /// <param name="fieldName">The serialized registry field name.</param>
    /// <param name="prefab">The window prefab component.</param>
    private static void AssignWindowPrefab(
        StrategyWindowLayerView target,
        string fieldName,
        MonoBehaviour prefab
    )
    {
        ValidateWindowPrefab(fieldName, prefab);

        AssignReference(target, fieldName, prefab);
    }

    /// <summary>
    /// Validates one generated window prefab's required root dimensions.
    /// </summary>
    /// <param name="fieldName">The serialized registry field name.</param>
    /// <param name="prefab">The window prefab component.</param>
    private static void ValidateWindowPrefab(string fieldName, MonoBehaviour prefab)
    {
        if (prefab == null)
            throw new MissingReferenceException($"{fieldName} is missing.");

        if (prefab.transform is not RectTransform rect)
            throw new System.InvalidOperationException(
                $"{fieldName} does not use a RectTransform root."
            );

        if (rect.sizeDelta.x <= 0 || rect.sizeDelta.y <= 0)
            throw new System.InvalidOperationException($"{fieldName} has no fixed prefab size.");
    }

    /// <summary>
    /// Groups the authored visual references for one planet-sector status bar.
    /// </summary>
    private readonly struct BarPrefabParts
    {
        public RectTransform Root { get; }

        public Image Background { get; }

        public Image Fill { get; }

        public IReadOnlyList<Image> Cells { get; }

        /// <summary>
        /// Creates one complete status-bar reference set.
        /// </summary>
        /// <param name="root">The bar root.</param>
        /// <param name="background">The background image.</param>
        /// <param name="fill">The fill image.</param>
        /// <param name="cells">The optional segmented cell images.</param>
        public BarPrefabParts(
            RectTransform root,
            Image background,
            Image fill,
            IReadOnlyList<Image> cells
        )
        {
            Root = root;
            Background = background;
            Fill = fill;
            Cells = cells;
        }
    }

    /// <summary>
    /// Finds one required serialized property on an authoring target.
    /// </summary>
    /// <param name="target">The serialized target.</param>
    /// <param name="serializedObject">The serialized object wrapper.</param>
    /// <param name="propertyName">The required property name.</param>
    /// <returns>The required serialized property.</returns>
    private static SerializedProperty FindRequiredProperty(
        Object target,
        SerializedObject serializedObject,
        string propertyName
    )
    {
        SerializedProperty property = serializedObject.FindProperty(propertyName);
        if (property == null)
            throw new System.MissingMemberException(target.GetType().Name, propertyName);

        return property;
    }
}
