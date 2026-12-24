using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Renders an authored Mission Create window and emits semantic mission-creation gestures.
/// </summary>
public sealed class MissionCreateWindowView
    : MonoBehaviour,
        IPointerClickHandler,
        IContentInitializable
{
    private const int _planetTargetPreviewSize = 37;
    private const int _titleImageCount = 2;

    private readonly List<MissionParticipantRowView> agentRowViews =
        new List<MissionParticipantRowView>();
    private readonly List<MissionParticipantRowView> decoyRowViews =
        new List<MissionParticipantRowView>();
    private readonly List<StrategyDropdownItemView> dropdownItemRows =
        new List<StrategyDropdownItemView>();
    private readonly List<string> renderedAgentNames = new List<string>();
    private readonly List<string> renderedDecoyNames = new List<string>();
    private readonly List<string> renderedDropdownItemNames = new List<string>();

    [Header("Window")]
    [SerializeField]
    private RawImage backgroundImage;

    [SerializeField]
    private RawImage personnelBackgroundImage;

    public const string PersonnelBackgroundID = "CreateMissionPersonnel";

    [SerializeField]
    private TextMeshProUGUI titleTextField;

    [SerializeField]
    private RawImage[] titleImages = Array.Empty<RawImage>();

    [Header("Tabs")]
    [SerializeField]
    private RawImage[] tabImages = Array.Empty<RawImage>();

    [SerializeField]
    private RawImagePressVisual[] tabPressVisuals = Array.Empty<RawImagePressVisual>();

    [SerializeField]
    private Button[] tabButtons = Array.Empty<Button>();

    [Header("Actions")]
    [SerializeField]
    private RawImage closeButtonImage;

    [SerializeField]
    private Button infoButton;

    [SerializeField]
    private Button okButton;

    [SerializeField]
    private RawImagePressVisual okButtonPressVisual;

    [SerializeField]
    private Button cancelButton;

    [Header("Mission Selection")]
    [SerializeField]
    private RectTransform missionSelectionRoot;

    [SerializeField]
    private RawImage dropdownButtonImage;

    [SerializeField]
    private RawImagePressVisual dropdownButtonPressVisual;

    [SerializeField]
    private Button dropdownButton;

    [SerializeField]
    private RawImage selectedMissionImage;

    [SerializeField]
    private TextMeshProUGUI selectedMissionNameTextField;

    [SerializeField]
    private MissionOddsOverlayView selectedMissionOddsOverlay;

    [SerializeField]
    private UICheckboxView missionOddsCheckbox;

    [SerializeField]
    private TextMeshProUGUI targetLabelTextField;

    [SerializeField]
    private RawImage targetPreviewImage;

    [SerializeField]
    private TextMeshProUGUI targetPreviewNameTextField;

    [SerializeField]
    private RectTransform dropdownRoot;

    [SerializeField]
    private ScrollAreaView dropdownScrollArea;

    [SerializeField]
    private StrategyDropdownItemView dropdownItemRowTemplate;

    [SerializeField]
    private RectTransform dropdownContentPaddingTemplate;

    [Header("Personnel")]
    [SerializeField]
    private RectTransform personnelRoot;

    [SerializeField]
    private RawImage agentsHeaderImage;

    [SerializeField]
    private RawImage decoysHeaderImage;

    [SerializeField]
    private Button moveRightButton;

    [SerializeField]
    private Button moveLeftButton;

    [SerializeField]
    private ScrollAreaView agentsScrollArea;

    [SerializeField]
    private MissionParticipantRowView agentRowTemplate;

    [SerializeField]
    private ScrollAreaView decoysScrollArea;

    [SerializeField]
    private MissionParticipantRowView decoyRowTemplate;

    [Header("Authored Assets")]
    [SerializeField]
    private Texture2D dropdownButtonUpTexture;

    [SerializeField]
    private Texture2D dropdownButtonDownTexture;

    [SerializeField]
    private Texture2D okButtonUpTexture;

    [SerializeField]
    private Texture2D okButtonDownTexture;

    [SerializeField]
    private Texture2D okButtonDisabledTexture;

    private UnityAction cancelListener;
    private UnityAction dropdownListener;
    private bool dropdownOpen;
    private bool hasTargetPreviewSlotRect;
    private UnityAction infoListener;
    private UnityAction moveLeftListener;
    private UnityAction moveRightListener;
    private UnityAction okListener;
    private bool renderedAnyAgents;
    private bool renderedAnyDecoys;
    private bool renderedAnyDropdownItems;
    private readonly UnityAction[] tabListeners = new UnityAction[
        MissionCreateWindowRenderData.TabCount
    ];
    private RectInt targetPreviewSlotRect;
    private SourceRectLayout targetImageArea;
    private int? authoredOddsHeight;
    private RectInt? authoredDropdownScrollArea;
    private readonly Dictionary<RectTransform, RectInt> layoutDefaults = new();

    /// <summary>
    /// Gets the source rectangles and graphics for the window's editable controls.
    /// </summary>
    public IReadOnlyDictionary<string, WindowLayoutRegion> LayoutRegions
    {
        get
        {
            var regions = GetControlLayouts(null)
                .ToDictionary(
                    control => control.Member,
                    control => UILayout.GetLayoutRegion(control.Rect, transform)
                );
            RectTransform odds = (RectTransform)selectedMissionOddsOverlay.transform;
            RectInt oddsBounds = UILayout.GetSourceRect(odds, transform);
            // The default odds strip stretches across the mission icon.
            if (odds.anchorMin.x != odds.anchorMax.x)
                oddsBounds = new RectInt(
                    UILayout.GetSourceRect(selectedMissionImage.rectTransform, transform).position,
                    Vector2Int.RoundToInt(odds.rect.size)
                );
            regions[nameof(MissionCreateWindowLayout.MissionOddsArea)] = new(
                oddsBounds,
                control: odds
            );
            regions[nameof(MissionCreateWindowLayout.MissionDropdownArea)] =
                UILayout.GetLayoutRegion(dropdownRoot, transform);
            regions[nameof(MissionCreateWindowLayout.TargetImageArea)] = new(
                GetTargetImageSlot(),
                control: targetPreviewImage.rectTransform
            );
            regions[nameof(MissionCreateWindowLayout.AgentsListArea)] = UILayout.GetLayoutRegion(
                (RectTransform)agentsScrollArea.transform,
                transform
            );
            regions[nameof(MissionCreateWindowLayout.DecoysListArea)] = UILayout.GetLayoutRegion(
                (RectTransform)decoysScrollArea.transform,
                transform
            );
            return regions;
        }
    }

    /// <summary>
    /// Occurs when a cancel request is raised.
    /// </summary>
    internal event Action<MissionCreateWindowView> CancelRequested;

    /// <summary>
    /// Occurs when a confirm request is raised.
    /// </summary>
    internal event Action<MissionCreateWindowView> ConfirmRequested;

    /// <summary>
    /// Occurs when the view is destroyed.
    /// </summary>
    internal event Action<MissionCreateWindowView> Destroyed;

    /// <summary>
    /// Occurs when a dropdown dismiss request is raised.
    /// </summary>
    internal event Action<MissionCreateWindowView> DropdownDismissRequested;

    /// <summary>
    /// Occurs when a dropdown item request is raised.
    /// </summary>
    internal event Action<MissionCreateWindowView, int> DropdownItemRequested;

    /// <summary>
    /// Occurs when a dropdown toggle request is raised.
    /// </summary>
    internal event Action<MissionCreateWindowView> DropdownToggleRequested;

    /// <summary>
    /// Occurs when an info request is raised.
    /// </summary>
    internal event Action<MissionCreateWindowView> InfoRequested;

    /// <summary>
    /// Occurs when the user changes whether mission odds are visible.
    /// </summary>
    internal event Action<MissionCreateWindowView, bool> MissionOddsVisibilityChanged;

    /// <summary>
    /// Occurs when a move participants request is raised.
    /// </summary>
    internal event Action<
        MissionCreateWindowView,
        MissionParticipantRole
    > MoveParticipantsRequested;

    /// <summary>
    /// Occurs when the participant is clicked.
    /// </summary>
    internal event Action<
        MissionCreateWindowView,
        MissionParticipantRole,
        int,
        PointerEventData
    > ParticipantClicked;

    /// <summary>
    /// Occurs when the participant is pressed.
    /// </summary>
    internal event Action<
        MissionCreateWindowView,
        MissionParticipantRole,
        int,
        PointerEventData
    > ParticipantPressed;

    /// <summary>
    /// Occurs when a tab request is raised.
    /// </summary>
    internal event Action<MissionCreateWindowView, MissionCreateWindowTab> TabRequested;

    private Texture planetTargetPreviewTexture;

    /// <summary>
    /// Verifies the authored hierarchy and binds local controls.
    /// </summary>
    private void Awake()
    {
        VerifyReferences();
        BindControls();
    }

    /// <summary>
    /// Releases local subscriptions and notifies the feature controller.
    /// </summary>
    private void OnDestroy()
    {
        UnbindControls();
        UnbindDropdownRows();
        UnbindParticipantRows(agentRowViews);
        UnbindParticipantRows(decoyRowViews);
        Destroyed?.Invoke(this);
    }

    /// <summary>
    /// Dismisses an open mission dropdown when the pointer lands outside its authored controls.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (
            eventData?.button == PointerEventData.InputButton.Left
            && dropdownOpen
            && !IsDropdownInteraction(eventData)
        )
            DropdownDismissRequested?.Invoke(this);
    }

    /// <summary>
    /// Restores every content-sourced state texture from installation content.
    /// </summary>
    /// <param name="contentAssets">The active content asset source.</param>
    public void InitializeContent(IContentAssetSource contentAssets)
    {
        dropdownButtonUpTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_construction_open_button"
        );
        dropdownButtonDownTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_construction_open_button_pressed"
        );
        okButtonUpTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_construction_ok_button"
        );
        okButtonDownTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_construction_ok_button_pressed"
        );
        okButtonDisabledTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_construction_ok_button_disabled"
        );
        VerifyContentReferences();
    }

    /// <summary>
    /// Reports whether the current workflow pane contains the given editable control.
    /// Empty artwork and personnel slots remain available in their pane.
    /// </summary>
    /// <param name="control">The control from this window's layout regions.</param>
    /// <returns>Whether the region belongs on the visible pane.</returns>
    public bool IsRegionVisible(RectTransform control)
    {
        var (tab, requiresDropdown) = GetControlPane(control);
        if (requiresDropdown)
            return dropdownRoot.gameObject.activeInHierarchy;
        return tab switch
        {
            MissionCreateWindowTab.Mission => missionSelectionRoot.gameObject.activeSelf,
            MissionCreateWindowTab.Personnel => personnelRoot.gameObject.activeSelf,
            _ => true,
        };
    }

    /// <summary>
    /// Identifies the tab and dropdown state needed to display a control or its row template.
    /// </summary>
    /// <param name="control">The control in this window.</param>
    /// <returns>The required tab and whether its dropdown must open. Shared controls have no required tab.</returns>
    public (MissionCreateWindowTab? Tab, bool RequiresDropdown) GetControlPane(Transform control)
    {
        if (control.IsChildOf(dropdownRoot) || control.IsChildOf(dropdownItemRowTemplate.transform))
            return (MissionCreateWindowTab.Mission, true);
        if (control.IsChildOf(missionSelectionRoot) || control == backgroundImage.transform)
            return (MissionCreateWindowTab.Mission, false);
        if (control.IsChildOf(personnelRoot) || control == personnelBackgroundImage.transform)
            return (MissionCreateWindowTab.Personnel, false);
        return (null, false);
    }

    /// <summary>
    /// Applies the faction's control positions and keeps the dropdown with its button.
    /// </summary>
    /// <param name="layout">The optional faction layout.</param>
    public void ApplyLayout(MissionCreateWindowLayout layout)
    {
        foreach (var control in GetControlLayouts(layout))
            UILayout.ApplySourceLayout(control.Rect, control.Area, layoutDefaults, transform);

        targetImageArea = layout?.TargetImageArea;
        agentsScrollArea.ApplySourceLayout(layout?.AgentsListArea);
        decoysScrollArea.ApplySourceLayout(layout?.DecoysListArea);
        RectTransform odds = (RectTransform)selectedMissionOddsOverlay.transform;
        authoredOddsHeight ??= Mathf.RoundToInt(odds.rect.height);
        if (layout?.MissionOddsArea != null)
            UILayout.ApplySourceLayout(odds, layout.MissionOddsArea, layoutDefaults, transform);
        else
            UILayout.SetTopStretchRect(odds, 0, 0, 0, authoredOddsHeight.Value);

        ApplyDropdownLayout(layout?.MissionDropdownArea);
    }

    /// <summary>
    /// Keeps the popup attached to its button until a pack places it independently.
    /// </summary>
    /// <param name="layout">The popup's optional bounds in the window.</param>
    private void ApplyDropdownLayout(SourceRectLayout layout)
    {
        authoredDropdownScrollArea ??= UILayout.GetSourceRect(
            (RectTransform)dropdownScrollArea.transform
        );
        RectInt dropdown = UILayout.ApplySourceLayout(
            dropdownRoot,
            layout,
            layoutDefaults,
            transform
        );
        if (layout == null)
        {
            RectTransform button = dropdownButtonImage.rectTransform;
            Vector2Int offset =
                UILayout.GetSourceRect(button).position - layoutDefaults[button].position;
            UILayout.SetSourcePosition(dropdownRoot, dropdown.x + offset.x, dropdown.y + offset.y);
            dropdownScrollArea.ApplySourceLayout(null);
            return;
        }
        RectInt scroll = authoredDropdownScrollArea.Value;
        scroll.size += dropdown.size - layoutDefaults[dropdownRoot].size;
        dropdownScrollArea.ApplySourceLayout(
            new SourceRectLayout
            {
                X = scroll.x,
                Y = scroll.y,
                Width = scroll.width,
                Height = scroll.height,
            }
        );
    }

    /// <summary>
    /// Pairs each named layout setting with the control used by the window.
    /// </summary>
    /// <param name="layout">The optional faction layout.</param>
    /// <returns>The controls in window order and their configured bounds.</returns>
    private IEnumerable<(
        string Member,
        RectTransform Rect,
        SourceRectLayout Area
    )> GetControlLayouts(MissionCreateWindowLayout layout)
    {
        yield return (
            nameof(MissionCreateWindowLayout.LeftTitleArea),
            titleImages[0].rectTransform,
            layout?.LeftTitleArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.RightTitleArea),
            titleImages[1].rectTransform,
            layout?.RightTitleArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.CaptionArea),
            titleTextField.rectTransform,
            layout?.CaptionArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.MissionImageArea),
            selectedMissionImage.rectTransform,
            layout?.MissionImageArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.MissionNameArea),
            selectedMissionNameTextField.rectTransform,
            layout?.MissionNameArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.TargetTitleArea),
            targetLabelTextField.rectTransform,
            layout?.TargetTitleArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.TargetNameArea),
            targetPreviewNameTextField.rectTransform,
            layout?.TargetNameArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.AgentsHeaderArea),
            agentsHeaderImage.rectTransform,
            layout?.AgentsHeaderArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.DecoysHeaderArea),
            decoysHeaderImage.rectTransform,
            layout?.DecoysHeaderArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.CloseButtonArea),
            closeButtonImage.rectTransform,
            layout?.CloseButtonArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.MissionTabArea),
            tabImages[0].rectTransform,
            layout?.MissionTabArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.PersonnelTabArea),
            tabImages[1].rectTransform,
            layout?.PersonnelTabArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.InfoButtonArea),
            (RectTransform)infoButton.transform,
            layout?.InfoButtonArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.ConfirmButtonArea),
            (RectTransform)okButton.transform,
            layout?.ConfirmButtonArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.CancelButtonArea),
            (RectTransform)cancelButton.transform,
            layout?.CancelButtonArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.MissionDropdownButtonArea),
            dropdownButtonImage.rectTransform,
            layout?.MissionDropdownButtonArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.MissionOddsCheckboxArea),
            (RectTransform)missionOddsCheckbox.transform,
            layout?.MissionOddsCheckboxArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.MoveToDecoysButtonArea),
            (RectTransform)moveRightButton.transform,
            layout?.MoveToDecoysButtonArea
        );
        yield return (
            nameof(MissionCreateWindowLayout.MoveToAgentsButtonArea),
            (RectTransform)moveLeftButton.transform,
            layout?.MoveToAgentsButtonArea
        );
    }

    /// <summary>
    /// Applies one complete Mission Create presentation snapshot.
    /// </summary>
    /// <param name="data">The immutable Mission Create snapshot.</param>
    public void Render(MissionCreateWindowRenderData data)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        VerifyReferences();
        VerifyContentReferences();
        dropdownOpen = data.DropdownOpen;
        UILayout.SetSourcePosition(transform as RectTransform, data.X, data.Y);
        bool selectingMission = data.ActiveTab == MissionCreateWindowTab.Mission;
        backgroundImage.gameObject.SetActive(selectingMission);
        personnelBackgroundImage.gameObject.SetActive(!selectingMission);
        RenderTitle(data.TitleTexture, data.ActiveTab);
        RenderTabs(data.Tabs);
        okButtonPressVisual.SetInteractiveTextures(
            data.CanConfirm ? okButtonUpTexture : okButtonDisabledTexture,
            data.CanConfirm ? okButtonDownTexture : null
        );
        okButton.interactable = data.CanConfirm;

        if (data.ActiveTab == MissionCreateWindowTab.Mission)
        {
            RenderMissionSelectionPane(data);
            HidePersonnelPane();
        }
        else
        {
            HideMissionSelectionPane();
            RenderPersonnelPane(data);
        }

        gameObject.SetActive(true);
    }

    /// <summary>
    /// Calculates dropdown content height from authored row geometry.
    /// </summary>
    /// <param name="itemCount">The number of visible mission choices.</param>
    /// <returns>The required source-space content height.</returns>
    internal int GetDropdownScrollContentHeight(int itemCount)
    {
        return UILayout.GetSourceRect(dropdownContentPaddingTemplate).height
            + itemCount * GetDropdownItemHeight();
    }

    /// <summary>
    /// Gets the authored dropdown scroll step.
    /// </summary>
    /// <returns>The source-space row height.</returns>
    internal int GetDropdownScrollStep()
    {
        return GetDropdownItemHeight();
    }

    /// <summary>
    /// Calculates participant-list content height from authored row geometry.
    /// </summary>
    /// <param name="participantCount">The number of rendered participants.</param>
    /// <returns>The required source-space content height.</returns>
    internal int GetParticipantScrollContentHeight(int participantCount)
    {
        return UILayout.GetSourceRect(agentRowTemplate.transform as RectTransform).y
            + participantCount * GetParticipantRowHeight();
    }

    /// <summary>
    /// Gets the authored participant-list scroll step.
    /// </summary>
    /// <returns>The source-space row height.</returns>
    internal int GetParticipantScrollStep()
    {
        return GetParticipantRowHeight();
    }

    /// <summary>
    /// Binds authored controls in stable visual order.
    /// </summary>
    private void BindControls()
    {
        for (int index = 0; index < tabButtons.Length; index++)
        {
            MissionCreateWindowTab tab = MissionCreateWindowRenderData.OrderedTabs[index];
            UnityAction listener = () => TabRequested?.Invoke(this, tab);
            tabListeners[index] = listener;
            tabButtons[index].onClick.AddListener(listener);
        }

        dropdownListener = () => DropdownToggleRequested?.Invoke(this);
        moveRightListener = () =>
            MoveParticipantsRequested?.Invoke(this, MissionParticipantRole.Agent);
        moveLeftListener = () =>
            MoveParticipantsRequested?.Invoke(this, MissionParticipantRole.Decoy);
        infoListener = () => InfoRequested?.Invoke(this);
        okListener = () => ConfirmRequested?.Invoke(this);
        cancelListener = () => CancelRequested?.Invoke(this);
        dropdownButton.onClick.AddListener(dropdownListener);
        moveRightButton.onClick.AddListener(moveRightListener);
        moveLeftButton.onClick.AddListener(moveLeftListener);
        infoButton.onClick.AddListener(infoListener);
        okButton.onClick.AddListener(okListener);
        cancelButton.onClick.AddListener(cancelListener);
        missionOddsCheckbox.ValueChanged += HandleMissionOddsVisibilityChanged;
    }

    /// <summary>
    /// Removes only the control listeners owned by this view.
    /// </summary>
    private void UnbindControls()
    {
        for (int index = 0; index < tabButtons.Length && index < tabListeners.Length; index++)
        {
            if (tabButtons[index] != null && tabListeners[index] != null)
                tabButtons[index].onClick.RemoveListener(tabListeners[index]);
        }

        if (dropdownButton != null && dropdownListener != null)
            dropdownButton.onClick.RemoveListener(dropdownListener);
        if (moveRightButton != null && moveRightListener != null)
            moveRightButton.onClick.RemoveListener(moveRightListener);
        if (moveLeftButton != null && moveLeftListener != null)
            moveLeftButton.onClick.RemoveListener(moveLeftListener);
        if (infoButton != null && infoListener != null)
            infoButton.onClick.RemoveListener(infoListener);
        if (okButton != null && okListener != null)
            okButton.onClick.RemoveListener(okListener);
        if (cancelButton != null && cancelListener != null)
            cancelButton.onClick.RemoveListener(cancelListener);
        if (missionOddsCheckbox != null)
            missionOddsCheckbox.ValueChanged -= HandleMissionOddsVisibilityChanged;
    }

    /// <summary>
    /// Applies faction title art and the tab-specific title text color.
    /// </summary>
    /// <param name="texture">The resolved title texture.</param>
    /// <param name="activeTab">The active workflow tab.</param>
    private void RenderTitle(Texture texture, MissionCreateWindowTab activeTab)
    {
        foreach (RawImage titleImage in titleImages)
            UILayout.SetInteractiveImageTexture(titleImage, texture);

        titleTextField.color =
            activeTab == MissionCreateWindowTab.Mission ? Color.black : Color.white;
    }

    /// <summary>
    /// Applies ordered faction tab textures.
    /// </summary>
    /// <param name="tabs">The ordered tab snapshots.</param>
    private void RenderTabs(IReadOnlyList<MissionCreateTabRenderData> tabs)
    {
        if (tabs == null || tabs.Count != tabImages.Length)
            throw new ArgumentException(
                "Mission Create tab presentation count does not match the prefab."
            );

        for (int index = 0; index < tabImages.Length; index++)
        {
            MissionCreateTabRenderData tab = tabs[index];
            if (tab.Tab != MissionCreateWindowRenderData.OrderedTabs[index])
                throw new ArgumentException(
                    "Mission Create tab presentation order does not match the prefab."
                );

            tabImages[index].gameObject.SetActive(true);
            tabPressVisuals[index].SetTextures(tab.Texture, tab.PressedTexture);
        }
    }

    /// <summary>
    /// Renders the mission-selection workflow pane.
    /// </summary>
    /// <param name="data">The complete Mission Create snapshot.</param>
    private void RenderMissionSelectionPane(MissionCreateWindowRenderData data)
    {
        missionSelectionRoot.gameObject.SetActive(true);
        dropdownButtonPressVisual.SetTextures(
            data.DropdownOpen ? dropdownButtonDownTexture : dropdownButtonUpTexture,
            dropdownButtonDownTexture
        );
        selectedMissionImage.gameObject.SetActive(data.SelectedMissionTexture != null);
        if (data.SelectedMissionTexture != null)
            UILayout.SetImageTexture(selectedMissionImage, data.SelectedMissionTexture);
        missionOddsCheckbox.SetTextures(data.CheckboxFrameTexture, data.CheckboxCheckMarkTexture);
        missionOddsCheckbox.SetIsCheckedWithoutNotify(data.ShowMissionOdds);
        RenderSelectedMissionOdds(data.SelectedMissionOdds);

        selectedMissionNameTextField.gameObject.SetActive(!string.IsNullOrEmpty(data.MissionName));
        if (!string.IsNullOrEmpty(data.MissionName))
            UILayout.SetTextContent(selectedMissionNameTextField, data.MissionName);

        Texture targetTexture =
            data.TargetTexture ?? (data.UsePlanetTargetPreview ? planetTargetPreviewTexture : null);
        targetPreviewImage.gameObject.SetActive(targetTexture != null);
        if (targetTexture != null)
        {
            RectInt slot = GetTargetImageSlot();
            if (data.UsePlanetTargetPreview)
            {
                float scale = Mathf.Min(
                    1f,
                    (float)_planetTargetPreviewSize
                        / Mathf.Max(
                            1,
                            Mathf.Min(targetPreviewSlotRect.width, targetPreviewSlotRect.height)
                        )
                );
                int size = Mathf.Max(
                    1,
                    Mathf.RoundToInt(Mathf.Min(slot.width, slot.height) * scale)
                );
                slot = new RectInt(
                    slot.x + (slot.width - size) / 2,
                    slot.y + (slot.height - size) / 2,
                    size,
                    size
                );
                UILayout.SetCroppedImage(
                    targetPreviewImage,
                    targetTexture,
                    new RectInt(0, 0, targetTexture.width, targetTexture.height),
                    slot
                );
            }
            else
                UILayout.SetCenteredImage(targetPreviewImage, targetTexture, slot);
        }

        targetPreviewNameTextField.gameObject.SetActive(!string.IsNullOrEmpty(data.TargetName));
        if (!string.IsNullOrEmpty(data.TargetName))
            UILayout.SetTextContent(targetPreviewNameTextField, data.TargetName);

        RenderDropdown(data.DropdownOpen, data.DropdownItems);
    }

    /// <summary>
    /// Resolves the target slot before fitting the current portrait into it.
    /// </summary>
    /// <returns>The editable target rectangle in the mission pane.</returns>
    private RectInt GetTargetImageSlot()
    {
        if (targetImageArea != null)
            return new RectInt(
                targetImageArea.X,
                targetImageArea.Y,
                Mathf.Max(1, targetImageArea.Width),
                Mathf.Max(1, targetImageArea.Height)
            );
        return targetPreviewSlotRect;
    }

    /// <summary>
    /// Renders mission-planning odds over the selected mission icon.
    /// </summary>
    /// <param name="odds">The selected mission estimate, or null when unavailable.</param>
    private void RenderSelectedMissionOdds(MissionOddsRenderData odds)
    {
        selectedMissionOddsOverlay.Render(odds);
    }

    /// <summary>
    /// Forwards a mission-odds visibility change to the feature controller.
    /// </summary>
    /// <param name="visible">Whether mission odds should be visible.</param>
    private void HandleMissionOddsVisibilityChanged(bool visible)
    {
        MissionOddsVisibilityChanged?.Invoke(this, visible);
    }

    /// <summary>
    /// Hides the mission-selection workflow pane and all reusable dropdown rows.
    /// </summary>
    private void HideMissionSelectionPane()
    {
        missionSelectionRoot.gameObject.SetActive(false);
        dropdownRoot.gameObject.SetActive(false);
        HideDropdownItems();
    }

    /// <summary>
    /// Renders or hides the mission dropdown and its reusable rows.
    /// </summary>
    /// <param name="open">Whether the dropdown is visible.</param>
    /// <param name="items">The ordered dropdown-row snapshots.</param>
    private void RenderDropdown(bool open, IReadOnlyList<StrategyDropdownItemRenderData> items)
    {
        dropdownRoot.gameObject.SetActive(open);
        if (!open)
        {
            HideDropdownItems();
            return;
        }

        bool resetScroll = DropdownItemsChanged(items);
        dropdownScrollArea.SetContentHeight(
            GetDropdownScrollContentHeight(items.Count),
            GetDropdownScrollStep(),
            resetScroll
        );
        for (int index = 0; index < items.Count; index++)
        {
            StrategyDropdownItemView row = GetDropdownItemRow(index);
            row.SetAvailableWidth(dropdownScrollArea.ViewportWidth);
            row.Render(items[index]);
        }

        for (int index = items.Count; index < dropdownItemRows.Count; index++)
            dropdownItemRows[index].gameObject.SetActive(false);

        renderedAnyDropdownItems = true;
        StoreRenderedNames(renderedDropdownItemNames, items);
    }

    /// <summary>
    /// Hides every instantiated dropdown row.
    /// </summary>
    private void HideDropdownItems()
    {
        foreach (StrategyDropdownItemView row in dropdownItemRows)
            row.gameObject.SetActive(false);
    }

    /// <summary>
    /// Renders the agent and decoy personnel workflow pane.
    /// </summary>
    /// <param name="data">The complete Mission Create snapshot.</param>
    private void RenderPersonnelPane(MissionCreateWindowRenderData data)
    {
        personnelRoot.gameObject.SetActive(true);
        UILayout.SetImageTexture(agentsHeaderImage, data.AgentsHeaderTexture);
        UILayout.SetImageTexture(decoysHeaderImage, data.DecoysHeaderTexture);
        RenderParticipantRows(
            data.AgentRows,
            agentRowViews,
            agentRowTemplate,
            agentsScrollArea,
            MissionParticipantRole.Agent
        );
        RenderParticipantRows(
            data.DecoyRows,
            decoyRowViews,
            decoyRowTemplate,
            decoysScrollArea,
            MissionParticipantRole.Decoy
        );
    }

    /// <summary>
    /// Hides the personnel workflow pane and all reusable participant rows.
    /// </summary>
    private void HidePersonnelPane()
    {
        personnelRoot.gameObject.SetActive(false);
        HideRows(agentRowViews);
        HideRows(decoyRowViews);
    }

    /// <summary>
    /// Renders one participant role list while preserving compatible scroll state.
    /// </summary>
    /// <param name="rows">The ordered participant-row snapshots.</param>
    /// <param name="views">The reusable row instances for this role.</param>
    /// <param name="template">The authored role-specific row template.</param>
    /// <param name="scrollArea">The authored role-specific scroll area.</param>
    /// <param name="role">The semantic participant role.</param>
    private void RenderParticipantRows(
        IReadOnlyList<MissionParticipantRowRenderData> rows,
        List<MissionParticipantRowView> views,
        MissionParticipantRowView template,
        ScrollAreaView scrollArea,
        MissionParticipantRole role
    )
    {
        bool resetScroll = ParticipantRowsChanged(rows, role);
        scrollArea.SetContentHeight(
            GetParticipantScrollContentHeight(rows.Count),
            GetParticipantScrollStep(),
            resetScroll
        );
        for (int index = 0; index < rows.Count; index++)
        {
            MissionParticipantRowView row = GetParticipantRowView(
                index,
                views,
                template,
                scrollArea.ContentRoot,
                role
            );
            row.SetPosition(role, index);
            row.SetAvailableWidth(scrollArea.ViewportWidth);
            row.Render(rows[index]);
        }

        for (int index = rows.Count; index < views.Count; index++)
            views[index].gameObject.SetActive(false);

        List<string> renderedNames =
            role == MissionParticipantRole.Agent ? renderedAgentNames : renderedDecoyNames;
        StoreRenderedNames(renderedNames, rows);
        if (role == MissionParticipantRole.Agent)
            renderedAnyAgents = true;
        else
            renderedAnyDecoys = true;
    }

    /// <summary>
    /// Hides every row in one reusable participant-row collection.
    /// </summary>
    /// <param name="rows">The participant rows to hide.</param>
    private static void HideRows(IEnumerable<MissionParticipantRowView> rows)
    {
        foreach (MissionParticipantRowView row in rows)
            row.gameObject.SetActive(false);
    }

    /// <summary>
    /// Gets or creates one mission dropdown row from the authored template.
    /// </summary>
    /// <param name="index">The requested visual index.</param>
    /// <returns>The reusable dropdown row.</returns>
    private StrategyDropdownItemView GetDropdownItemRow(int index)
    {
        while (dropdownItemRows.Count <= index)
        {
            StrategyDropdownItemView row = Instantiate(
                dropdownItemRowTemplate,
                dropdownScrollArea.ContentRoot
            );
            row.name = $"DropdownItemRow{dropdownItemRows.Count}";
            row.SetIndex(dropdownItemRows.Count);
            row.Clicked += HandleDropdownItemClicked;
            dropdownItemRows.Add(row);
        }

        return dropdownItemRows[index];
    }

    /// <summary>
    /// Gets or creates one participant row from the authored role template.
    /// </summary>
    /// <param name="index">The requested visual index.</param>
    /// <param name="views">The reusable role-specific row instances.</param>
    /// <param name="template">The authored role-specific row template.</param>
    /// <param name="parent">The role-specific scroll content root.</param>
    /// <param name="role">The semantic participant role.</param>
    /// <returns>The reusable participant row.</returns>
    private MissionParticipantRowView GetParticipantRowView(
        int index,
        List<MissionParticipantRowView> views,
        MissionParticipantRowView template,
        RectTransform parent,
        MissionParticipantRole role
    )
    {
        while (views.Count <= index)
        {
            MissionParticipantRowView row = Instantiate(template, parent);
            row.name = $"MissionParticipantRow{views.Count}";
            row.SetPosition(role, views.Count);
            row.Released += HandleParticipantRowReleased;
            row.Pressed += HandleParticipantRowPressed;
            views.Add(row);
        }

        return views[index];
    }

    /// <summary>
    /// Forwards one mission-dropdown selection by stable visual index.
    /// </summary>
    /// <param name="row">The selected dropdown row.</param>
    private void HandleDropdownItemClicked(StrategyDropdownItemView row)
    {
        if (row != null)
            DropdownItemRequested?.Invoke(this, row.Index);
    }

    /// <summary>
    /// Forwards one participant click with its semantic role and stable visual index.
    /// </summary>
    /// <param name="row">The clicked participant row.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleParticipantRowReleased(
        MissionParticipantRowView row,
        PointerEventData eventData
    )
    {
        if (row != null)
            ParticipantClicked?.Invoke(this, row.Role, row.Index, eventData);
    }

    /// <summary>
    /// Forwards one participant press with its semantic role and stable visual index.
    /// </summary>
    /// <param name="row">The pressed participant row.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleParticipantRowPressed(
        MissionParticipantRowView row,
        PointerEventData eventData
    )
    {
        if (row != null)
            ParticipantPressed?.Invoke(this, row.Role, row.Index, eventData);
    }

    /// <summary>
    /// Removes event subscriptions from instantiated dropdown rows.
    /// </summary>
    private void UnbindDropdownRows()
    {
        foreach (StrategyDropdownItemView row in dropdownItemRows)
        {
            if (row != null)
                row.Clicked -= HandleDropdownItemClicked;
        }
    }

    /// <summary>
    /// Removes event subscriptions from instantiated participant rows.
    /// </summary>
    /// <param name="rows">The participant rows to unbind.</param>
    private void UnbindParticipantRows(IEnumerable<MissionParticipantRowView> rows)
    {
        foreach (MissionParticipantRowView row in rows)
        {
            if (row == null)
                continue;

            row.Released -= HandleParticipantRowReleased;
            row.Pressed -= HandleParticipantRowPressed;
        }
    }

    /// <summary>
    /// Reports whether the ordered dropdown names changed since the previous render.
    /// </summary>
    /// <param name="items">The current dropdown rows.</param>
    /// <returns>True when the scroll position should reset.</returns>
    private bool DropdownItemsChanged(IReadOnlyList<StrategyDropdownItemRenderData> items)
    {
        return !renderedAnyDropdownItems || NamesChanged(renderedDropdownItemNames, items);
    }

    /// <summary>
    /// Reports whether one participant role's ordered names changed since the previous render.
    /// </summary>
    /// <param name="rows">The current participant rows.</param>
    /// <param name="role">The semantic participant role.</param>
    /// <returns>True when the scroll position should reset.</returns>
    private bool ParticipantRowsChanged(
        IReadOnlyList<MissionParticipantRowRenderData> rows,
        MissionParticipantRole role
    )
    {
        bool renderedAny =
            role == MissionParticipantRole.Agent ? renderedAnyAgents : renderedAnyDecoys;
        IReadOnlyList<string> renderedNames =
            role == MissionParticipantRole.Agent ? renderedAgentNames : renderedDecoyNames;
        return !renderedAny || NamesChanged(renderedNames, rows);
    }

    /// <summary>
    /// Compares stored names against dropdown rows in stable order.
    /// </summary>
    /// <param name="renderedNames">The names stored after the previous render.</param>
    /// <param name="rows">The current dropdown rows.</param>
    /// <returns>True when count or content changed.</returns>
    private static bool NamesChanged(
        IReadOnlyList<string> renderedNames,
        IReadOnlyList<StrategyDropdownItemRenderData> rows
    )
    {
        if (renderedNames.Count != rows.Count)
            return true;

        for (int index = 0; index < rows.Count; index++)
        {
            if (renderedNames[index] != rows[index].Label)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Compares stored names against participant rows in stable order.
    /// </summary>
    /// <param name="renderedNames">The names stored after the previous render.</param>
    /// <param name="rows">The current participant rows.</param>
    /// <returns>True when count or content changed.</returns>
    private static bool NamesChanged(
        IReadOnlyList<string> renderedNames,
        IReadOnlyList<MissionParticipantRowRenderData> rows
    )
    {
        if (renderedNames.Count != rows.Count)
            return true;

        for (int index = 0; index < rows.Count; index++)
        {
            if (renderedNames[index] != rows[index].Name)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Stores ordered dropdown names after a successful render.
    /// </summary>
    /// <param name="destination">The reusable name buffer.</param>
    /// <param name="rows">The rendered dropdown rows.</param>
    private static void StoreRenderedNames(
        ICollection<string> destination,
        IReadOnlyList<StrategyDropdownItemRenderData> rows
    )
    {
        destination.Clear();
        for (int index = 0; index < rows.Count; index++)
            destination.Add(rows[index].Label);
    }

    /// <summary>
    /// Stores ordered participant names after a successful render.
    /// </summary>
    /// <param name="destination">The reusable name buffer.</param>
    /// <param name="rows">The rendered participant rows.</param>
    private static void StoreRenderedNames(
        ICollection<string> destination,
        IReadOnlyList<MissionParticipantRowRenderData> rows
    )
    {
        destination.Clear();
        for (int index = 0; index < rows.Count; index++)
            destination.Add(rows[index].Name);
    }

    /// <summary>
    /// Gets the authored mission-dropdown row height.
    /// </summary>
    /// <returns>The source-space row height.</returns>
    private int GetDropdownItemHeight()
    {
        return dropdownItemRowTemplate.Height;
    }

    /// <summary>
    /// Gets the authored participant row height.
    /// </summary>
    /// <returns>The source-space row height.</returns>
    private int GetParticipantRowHeight()
    {
        return UILayout.GetSourceRect(agentRowTemplate.transform as RectTransform).height;
    }

    /// <summary>
    /// Reports whether a pointer event belongs to the dropdown or its toggle button.
    /// </summary>
    /// <param name="eventData">The pointer event to inspect.</param>
    /// <returns>True when the event belongs to a dropdown control.</returns>
    private bool IsDropdownInteraction(PointerEventData eventData)
    {
        return IsRaycastTargetUnder(eventData.pointerCurrentRaycast.gameObject, dropdownRoot)
            || IsRaycastTargetUnder(eventData.pointerPressRaycast.gameObject, dropdownRoot)
            || IsRaycastTargetUnder(eventData.pointerCurrentRaycast.gameObject, dropdownButtonImage)
            || IsRaycastTargetUnder(eventData.pointerPressRaycast.gameObject, dropdownButtonImage);
    }

    /// <summary>
    /// Reports whether a raycast object belongs to one authored component hierarchy.
    /// </summary>
    /// <param name="target">The raycast object.</param>
    /// <param name="root">The authored hierarchy root.</param>
    /// <returns>True when the target is a descendant of the root.</returns>
    private static bool IsRaycastTargetUnder(GameObject target, Component root)
    {
        return target != null && root != null && target.transform.IsChildOf(root.transform);
    }

    /// <summary>
    /// Ensures every authored Mission Create reference is assigned.
    /// </summary>
    private void VerifyReferences()
    {
        if (backgroundImage == null || personnelBackgroundImage == null)
            throw new MissingReferenceException($"{name}/BackgroundImage is missing.");
        if (titleTextField == null)
            throw new MissingReferenceException($"{name}/TitleTextField is missing.");
        VerifyReferenceArray(titleImages, _titleImageCount, "TitleImages");
        VerifyReferenceArray(tabImages, MissionCreateWindowRenderData.TabCount, "TabImages");
        VerifyReferenceArray(
            tabPressVisuals,
            MissionCreateWindowRenderData.TabCount,
            "TabPressVisuals"
        );
        VerifyReferenceArray(tabButtons, MissionCreateWindowRenderData.TabCount, "TabButtons");
        if (closeButtonImage == null)
            throw new MissingReferenceException($"{name}/CloseButtonImage is missing.");
        if (infoButton == null)
            throw new MissingReferenceException($"{name}/InfoButton is missing.");
        if (okButton == null)
            throw new MissingReferenceException($"{name}/OkButton is missing.");
        if (okButtonPressVisual == null)
            throw new MissingReferenceException($"{name}/OkButtonPressVisual is missing.");
        if (cancelButton == null)
            throw new MissingReferenceException($"{name}/CancelButton is missing.");
        if (missionSelectionRoot == null)
            throw new MissingReferenceException($"{name}/MissionSelection is missing.");
        if (dropdownButtonImage == null)
            throw new MissingReferenceException($"{name}/DropdownButtonImage is missing.");
        if (dropdownButtonPressVisual == null)
            throw new MissingReferenceException($"{name}/DropdownButtonPressVisual is missing.");
        if (dropdownButton == null)
            throw new MissingReferenceException($"{name}/DropdownButton is missing.");
        if (selectedMissionImage == null)
            throw new MissingReferenceException($"{name}/SelectedMissionImage is missing.");
        if (selectedMissionNameTextField == null)
            throw new MissingReferenceException($"{name}/SelectedMissionNameTextField is missing.");
        if (selectedMissionOddsOverlay == null)
            throw new MissingReferenceException($"{name}/SelectedMissionOddsOverlay is missing.");
        if (missionOddsCheckbox == null)
            throw new MissingReferenceException($"{name}/MissionOddsCheckbox is missing.");
        if (targetLabelTextField == null)
            throw new MissingReferenceException($"{name}/TargetLabelTextField is missing.");
        if (targetPreviewImage == null)
            throw new MissingReferenceException($"{name}/TargetPreviewImage is missing.");
        if (targetPreviewNameTextField == null)
            throw new MissingReferenceException($"{name}/TargetPreviewNameTextField is missing.");
        if (dropdownRoot == null)
            throw new MissingReferenceException($"{name}/Dropdown is missing.");
        if (dropdownScrollArea == null)
            throw new MissingReferenceException($"{name}/DropdownScrollArea is missing.");
        if (dropdownItemRowTemplate == null)
            throw new MissingReferenceException($"{name}/DropdownItemRowTemplate is missing.");
        if (dropdownContentPaddingTemplate == null)
            throw new MissingReferenceException(
                $"{name}/DropdownContentPaddingTemplate is missing."
            );
        if (personnelRoot == null)
            throw new MissingReferenceException($"{name}/Personnel is missing.");
        if (agentsHeaderImage == null)
            throw new MissingReferenceException($"{name}/AgentsHeaderImage is missing.");
        if (decoysHeaderImage == null)
            throw new MissingReferenceException($"{name}/DecoysHeaderImage is missing.");
        if (moveRightButton == null)
            throw new MissingReferenceException($"{name}/MoveRightButton is missing.");
        if (moveLeftButton == null)
            throw new MissingReferenceException($"{name}/MoveLeftButton is missing.");
        if (agentsScrollArea == null)
            throw new MissingReferenceException($"{name}/AgentsScrollArea is missing.");
        if (agentRowTemplate == null)
            throw new MissingReferenceException($"{name}/AgentRowTemplate is missing.");
        if (decoysScrollArea == null)
            throw new MissingReferenceException($"{name}/DecoysScrollArea is missing.");
        if (decoyRowTemplate == null)
            throw new MissingReferenceException($"{name}/DecoyRowTemplate is missing.");
        dropdownItemRowTemplate.gameObject.SetActive(false);
        dropdownContentPaddingTemplate.gameObject.SetActive(false);
        agentRowTemplate.gameObject.SetActive(false);
        decoyRowTemplate.gameObject.SetActive(false);
        planetTargetPreviewTexture ??= targetPreviewImage.texture;
        if (hasTargetPreviewSlotRect)
            return;

        targetPreviewSlotRect = UILayout.GetSourceRect(targetPreviewImage.rectTransform);
        hasTargetPreviewSlotRect = true;
    }

    /// <summary>
    /// Verifies textures that are restored after instantiation from external content.
    /// </summary>
    private void VerifyContentReferences()
    {
        if (dropdownButtonUpTexture == null)
            throw new MissingReferenceException($"{name}/DropdownButtonUpTexture is missing.");
        if (dropdownButtonDownTexture == null)
            throw new MissingReferenceException($"{name}/DropdownButtonDownTexture is missing.");
        if (okButtonUpTexture == null)
            throw new MissingReferenceException($"{name}/OkButtonUpTexture is missing.");
        if (okButtonDownTexture == null)
            throw new MissingReferenceException($"{name}/OkButtonDownTexture is missing.");
        if (okButtonDisabledTexture == null)
            throw new MissingReferenceException($"{name}/OkButtonDisabledTexture is missing.");
    }

    /// <summary>
    /// Ensures an authored component or texture array has the required assigned entries.
    /// </summary>
    /// <typeparam name="T">The Unity object type.</typeparam>
    /// <param name="items">The serialized array.</param>
    /// <param name="count">The required entry count.</param>
    /// <param name="fieldName">The field name used in failures.</param>
    private void VerifyReferenceArray<T>(T[] items, int count, string fieldName)
        where T : UnityEngine.Object
    {
        if (items == null || items.Length != count)
            throw new MissingReferenceException($"{name}/{fieldName} is missing.");
        for (int index = 0; index < items.Length; index++)
        {
            if (items[index] == null)
                throw new MissingReferenceException($"{name}/{fieldName}[{index}] is missing.");
        }
    }
}
