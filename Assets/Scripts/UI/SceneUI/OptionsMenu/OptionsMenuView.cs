using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Displays the Options menu.
/// </summary>
public sealed partial class OptionsMenuView : MonoBehaviour, IContentInitializable
{
    private static readonly Color _activeTabColor = new Color(0.875f, 0.910f, 0.941f);
    private static readonly Color _inactiveTabColor = new Color(0.573f, 0.635f, 0.706f);
    private static readonly Color _accentColor = new Color(0.373f, 0.659f, 0.925f);
    private static readonly Color _textColor = new Color(0.875f, 0.910f, 0.941f);
    private static readonly Color _errorColor = new Color(0.95f, 0.30f, 0.26f);

    private readonly List<OptionsToggleRowView> _modRows = new List<OptionsToggleRowView>();
    private readonly List<SortableRowView> _modCards = new List<SortableRowView>();

    [Header("Frame")]
    [SerializeField]
    private RawImage _backgroundImage;

    [SerializeField]
    private TextMeshProUGUI _headerTextField;

    [SerializeField]
    private TextMeshProUGUI _pageTitleTextField;

    [Header("Navigation")]
    [SerializeField]
    private Sprite _rowIdleSprite;

    [SerializeField]
    private string _rowIdleSpriteAddress;

    [SerializeField]
    private Sprite _rowActiveSprite;

    [SerializeField]
    private string _rowActiveSpriteAddress;

    [SerializeField]
    private Button[] _tabButtons = Array.Empty<Button>();

    [SerializeField]
    private TextMeshProUGUI[] _tabLabelFields = Array.Empty<TextMeshProUGUI>();

    [SerializeField]
    private Image[] _tabSurfaceImages = Array.Empty<Image>();

    [SerializeField]
    private GameObject _gameplayPage;

    [SerializeField]
    private GameObject _userInterfacePage;

    [SerializeField]
    private GameObject _graphicsPage;

    [SerializeField]
    private GameObject _audioPage;

    [SerializeField]
    private GameObject _saveLoadPage;

    [SerializeField]
    private OptionsControlsView _controlsPage;

    [SerializeField]
    private GameObject _modsPage;

    [Header("Footer")]
    [SerializeField]
    private Button _backToGameButton;

    [SerializeField]
    private Button _mainMenuButton;

    [SerializeField]
    private Button _quitButton;

    [SerializeField]
    private Button _legalDocumentsButton;

    [SerializeField]
    private LegalDocumentsView _legalDocumentsView;

    [Header("Settings actions")]
    [SerializeField]
    private GameObject _settingsActions;

    [SerializeField]
    private TextMeshProUGUI _settingsStatusTextField;

    [SerializeField]
    private Button _applyButton;

    [SerializeField]
    private Button _defaultsButton;

    [SerializeField]
    private ConfirmationDialogView _confirmDialog;

    [Header("Graphics page")]
    [SerializeField]
    private OptionsToggleRowView[] _tacticalRows = Array.Empty<OptionsToggleRowView>();

    [SerializeField]
    private TextMeshProUGUI _resolutionValueField;

    [SerializeField]
    private Button _resolutionPrevButton;

    [SerializeField]
    private Button _resolutionNextButton;

    [SerializeField]
    private TextMeshProUGUI _fullScreenValueField;

    [SerializeField]
    private Button _fullScreenPrevButton;

    [SerializeField]
    private Button _fullScreenNextButton;

    [SerializeField]
    private TextMeshProUGUI[] _graphicsValueFields = Array.Empty<TextMeshProUGUI>();

    [SerializeField]
    private Button[] _graphicsPrevButtons = Array.Empty<Button>();

    [SerializeField]
    private Button[] _graphicsNextButtons = Array.Empty<Button>();

    [SerializeField]
    private ScrollAreaView _graphicsScrollArea;

    [SerializeField]
    private int _graphicsContentHeight;

    [SerializeField]
    private int _settingsScrollStep;

    [Header("Gameplay page")]
    [SerializeField]
    private ScrollAreaView _gameplayScrollArea;

    [SerializeField]
    private int _gameplayContentHeight;

    [SerializeField]
    private OptionsToggleRowView[] _gameplayRows = Array.Empty<OptionsToggleRowView>();

    [SerializeField]
    private TMP_Dropdown _gameLaunchSpeedDropdown;

    private string[] _speedLabels;
    private string[] _positionLabels;

    [SerializeField]
    private OptionsToggleRowView _analyticsRow;

    [Header("User Interface page")]
    [SerializeField]
    private TMP_Dropdown _idleBarLocationDropdown;

    [SerializeField]
    private TMP_Dropdown _languageDropdown;

    [SerializeField]
    private OptionsToggleRowView[] _userInterfaceRows = Array.Empty<OptionsToggleRowView>();

    [SerializeField]
    private TMP_InputField _autosaveIntervalInputField;

    [SerializeField]
    private Image _autosaveIntervalBadgeImage;

    [SerializeField]
    private TMP_InputField _autosavesToKeepInputField;

    [SerializeField]
    private Image _autosavesToKeepBadgeImage;

    [Header("Audio page")]
    [SerializeField]
    private OptionsToggleRowView _chatSoundsRow;

    [SerializeField]
    private NormalizedSliderView[] _volumeSliders = Array.Empty<NormalizedSliderView>();

    [SerializeField]
    private TextMeshProUGUI[] _volumeValueFields = Array.Empty<TextMeshProUGUI>();

    [Header("Save/Load page")]
    [SerializeField]
    private OptionsSaveListView _saveListView;

    [Header("Mods page")]
    [SerializeField]
    private ScrollAreaView _modsScrollArea;

    [SerializeField]
    private SortableRowView _modRowTemplate;

    [SerializeField]
    private TextMeshProUGUI _modsStatusTextField;

    [SerializeField]
    private TextMeshProUGUI _contentPackValueField;

    [SerializeField]
    private Button _contentPackPrevButton;

    [SerializeField]
    private Button _contentPackNextButton;

    private OptionsChoiceFieldView _resolutionChoice;
    private OptionsChoiceFieldView _fullScreenChoice;
    private OptionsChoiceFieldView _contentPackChoice;
    private bool _bound;
    private IContentAssetSource _contentAssets;
    private ContentAssets _approvalAssets;
    private Action _restoreConfirmation;
    private OptionsMenuTab? _previousTab;
    private RectInt[] _tabSourceRects = Array.Empty<RectInt>();

    public event Action<OptionsMenuTab> TabSelected;
    public event Action ResumeRequested;
    public event Action SaveRequested;
    public event Action LoadRequested;
    public event Action<int> SlotSelected;
    public event Action<int, string, bool> SlotRenamed;
    public event Action<int> SlotDeleteRequested;
    public event Action<bool> TextEditingChanged;
    public event Action ApplyRequested;
    public event Action DefaultsRequested;
    public event Action ConfirmAccepted;
    public event Action ConfirmDeclined;
    public event Action MainMenuRequested;
    public event Action QuitRequested;
    public event Action<UserTacticalOption> TacticalToggleRequested;
    public event Action<UserGameplayOption> GameplayToggleRequested;
    public event Action AnalyticsToggleRequested;

    public event Action ChatSoundsToggleRequested;
    public event Action<UserInterfaceOption> UserInterfaceToggleRequested;
    public event Action<string> LanguageRequested;
    public event Action<IdleBarLocation> IdleBarLocationRequested;
    public event Action<GameLaunchSpeed> GameLaunchSpeedRequested;
    public event Action<int> ModToggleRequested;
    internal event Action<string, int> ModMoveRequested;
    public event Action<int> ContentPackStepRequested;
    public event Action<string> AutosaveIntervalChanged;
    public event Action<string> AutosavesToKeepChanged;
    public event Action<int> ResolutionStepRequested;
    public event Action<int> FullScreenStepRequested;
    public event Action<UserGraphicsSetting, int> GraphicsStepRequested;
    public event Action<int, float> VolumeChanged;
    public event Action<OptionsMenuView> Destroyed;

    internal OptionsControlsView Controls => _controlsPage;

    /// <summary>
    /// Restores the state-swapped navigation sprites from installation content.
    /// </summary>
    /// <param name="contentAssets">The active content asset source.</param>
    public void InitializeContent(IContentAssetSource contentAssets)
    {
        _contentAssets = contentAssets ?? throw new ArgumentNullException(nameof(contentAssets));
        Vector4 border = new Vector4(7f, 7f, 7f, 7f);
        _rowIdleSprite = ContentBindings.RequireSprite(
            contentAssets,
            _rowIdleSpriteAddress,
            border
        );
        _rowActiveSprite = ContentBindings.RequireSprite(
            contentAssets,
            _rowActiveSpriteAddress,
            border
        );
        VerifyContentReferences();
    }

    /// <summary>
    /// Checks the menu references and adds its listeners.
    /// </summary>
    private void Awake()
    {
        RemoveObsoleteGameplayRows();
        VerifyReferences();
        EnsureChoiceFields();
        CaptureTabSourceRects();
        BindControls();
    }

    /// <summary>
    /// Removes the menu listeners.
    /// </summary>
    private void OnDestroy()
    {
        UnbindControls();
        _approvalAssets?.Dispose();
        Destroyed?.Invoke(this);
    }

    /// <summary>
    /// Displays the Options menu data.
    /// </summary>
    /// <param name="data">The Options menu data.</param>
    public void Render(OptionsMenuRenderData data)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        bool resetSaveLoadScroll =
            data.ActiveTab == OptionsMenuTab.SaveLoad && _previousTab != OptionsMenuTab.SaveLoad;
        bool resetGraphicsScroll =
            data.ActiveTab == OptionsMenuTab.Graphics && _previousTab != OptionsMenuTab.Graphics;
        bool resetGameplayScroll =
            data.ActiveTab == OptionsMenuTab.Gameplay && _previousTab != OptionsMenuTab.Gameplay;
        bool resetControlsScroll =
            data.ActiveTab == OptionsMenuTab.Controls && _previousTab != OptionsMenuTab.Controls;
        bool resetModsScroll =
            data.ActiveTab == OptionsMenuTab.Mods && _previousTab != OptionsMenuTab.Mods;
        UILayout.SetSourcePosition(transform as RectTransform, data.X, data.Y);
        UILayout.SetTextContent(_headerTextField, GameText.Label("OPTIONS"));
        UILayout.SetTextContent(_pageTitleTextField, GetTabTitle(data.ActiveTab));
        if (data.ActiveTab != OptionsMenuTab.SaveLoad)
            _saveListView.CancelRename();
        if (data.ActiveTab != OptionsMenuTab.UserInterface && _idleBarLocationDropdown.IsExpanded)
            _idleBarLocationDropdown.Hide();
        if (data.ActiveTab != OptionsMenuTab.UserInterface && _languageDropdown.IsExpanded)
            _languageDropdown.Hide();
        if (data.ActiveTab != OptionsMenuTab.Mods || !data.ShowModsTab)
            TryCancelModDrag();
        RenderTabs(data.ActiveTab, data.ShowModsTab);
        RenderFooter(data);
        switch (data.ActiveTab)
        {
            case OptionsMenuTab.Gameplay:
                RenderGameplayPage(data, resetGameplayScroll);
                break;
            case OptionsMenuTab.UserInterface:
                RenderUserInterfacePage(data);
                break;
            case OptionsMenuTab.Graphics:
                RenderGraphicsPage(data, resetGraphicsScroll);
                break;
            case OptionsMenuTab.Audio:
                RenderAudioPage(data);
                break;
            case OptionsMenuTab.SaveLoad:
                RenderSaveLoadPage(data, resetSaveLoadScroll);
                break;
            case OptionsMenuTab.Controls:
                _controlsPage.Render(data, resetControlsScroll);
                break;
            case OptionsMenuTab.Mods:
                RenderModsPage(data, resetModsScroll);
                break;
        }
        _previousTab = data.ActiveTab;
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Highlights the active tab and shows only its page.
    /// </summary>
    /// <param name="activeTab">The currently visible page.</param>
    /// <param name="showModsTab">Whether content management is available in this scene.</param>
    private void RenderTabs(OptionsMenuTab activeTab, bool showModsTab)
    {
        if (_tabSourceRects.Length != _tabButtons.Length)
            CaptureTabSourceRects();

        int visibleSlot = 0;
        for (int i = 0; i < _tabLabelFields.Length; i++)
        {
            bool visible = showModsTab || i != (int)OptionsMenuTab.Mods;
            Button tabButton = i < _tabButtons.Length ? _tabButtons[i] : null;
            if (tabButton != null)
            {
                tabButton.gameObject.SetActive(visible);
                if (visible)
                {
                    RectInt slot = _tabSourceRects[visibleSlot];
                    UILayout.SetSourcePosition(
                        tabButton.transform as RectTransform,
                        slot.x,
                        slot.y
                    );
                }
            }
            if (!visible)
                continue;

            visibleSlot++;
            bool active = i == (int)activeTab;
            if (_tabLabelFields[i] != null)
                _tabLabelFields[i].color = active ? _activeTabColor : _inactiveTabColor;
            if (i < _tabSurfaceImages.Length && _tabSurfaceImages[i] != null)
                _tabSurfaceImages[i].gameObject.SetActive(!active);
            if (tabButton?.GetComponent<Image>() is Image tabImage)
            {
                tabImage.sprite = active ? _rowActiveSprite : _rowIdleSprite;
            }
        }

        SetPageActive(_gameplayPage, activeTab == OptionsMenuTab.Gameplay);
        SetPageActive(_userInterfacePage, activeTab == OptionsMenuTab.UserInterface);
        SetPageActive(_graphicsPage, activeTab == OptionsMenuTab.Graphics);
        SetPageActive(_audioPage, activeTab == OptionsMenuTab.Audio);
        SetPageActive(_saveLoadPage, activeTab == OptionsMenuTab.SaveLoad);
        SetPageActive(_controlsPage.gameObject, activeTab == OptionsMenuTab.Controls);
        SetPageActive(_modsPage, showModsTab && activeTab == OptionsMenuTab.Mods);
        _settingsActions?.SetActive(activeTab != OptionsMenuTab.SaveLoad);
        if (_defaultsButton != null)
        {
            _defaultsButton.gameObject.SetActive(activeTab != OptionsMenuTab.SaveLoad);
            if (activeTab != OptionsMenuTab.Controls)
                _defaultsButton.interactable = true;
            UILayout.SetTextContent(
                _defaultsButton.GetComponentInChildren<TextMeshProUGUI>(true),
                activeTab == OptionsMenuTab.Controls
                    ? GameText.Label("RESET TAB")
                    : GameText.Label("APPLY DEFAULTS")
            );
        }
        _applyButton?.gameObject.SetActive(activeTab != OptionsMenuTab.SaveLoad);
    }

    /// <summary>
    /// Captures the authored navigation slots before host-specific tabs are hidden.
    /// </summary>
    private void CaptureTabSourceRects()
    {
        _tabSourceRects = _tabButtons
            .Select(button => UILayout.GetSourceRect(button.transform as RectTransform))
            .ToArray();
    }

    /// <summary>
    /// Applies behavior-toggle values to the Gameplay page.
    /// </summary>
    /// <param name="data">The data.</param>
    /// <param name="resetScroll">Whether the page was just entered.</param>
    private void RenderGameplayPage(OptionsMenuRenderData data, bool resetScroll)
    {
        _gameplayScrollArea.SetContentHeight(
            _gameplayContentHeight,
            _settingsScrollStep,
            resetScroll,
            preserveScrollOffset: true
        );
        _speedLabels ??= _gameLaunchSpeedDropdown.options.Select(option => option.text).ToArray();
        for (int i = 0; i < _speedLabels.Length; i++)
            _gameLaunchSpeedDropdown.options[i].text = GameText.Label(_speedLabels[i]);
        _gameLaunchSpeedDropdown.SetValueWithoutNotify((int)data.GameLaunchSpeed);
        _gameLaunchSpeedDropdown.RefreshShownValue();
        foreach (OptionsToggleRowView row in _gameplayRows)
        {
            if (row == null)
                continue;

            UserGameplayOption option = (UserGameplayOption)row.OptionIndex;
            bool enabled = data.GameplayStates.TryGetValue(option, out bool value) && value;
            row.Render(enabled);
        }
        _analyticsRow.Render(data.AnalyticsEnabled);

        bool autosaveEnabled =
            data.GameplayStates.TryGetValue(
                UserGameplayOption.AutosaveEnabled,
                out bool configuredAutosaveEnabled
            ) && configuredAutosaveEnabled;
        RenderAutosaveInputState(
            _autosaveIntervalInputField,
            _autosaveIntervalBadgeImage,
            autosaveEnabled
        );
        RenderAutosaveInputState(
            _autosavesToKeepInputField,
            _autosavesToKeepBadgeImage,
            autosaveEnabled
        );

        if (!_autosaveIntervalInputField.isFocused)
            _autosaveIntervalInputField.SetTextWithoutNotify(data.AutosaveIntervalTicks.ToString());
        if (!_autosavesToKeepInputField.isFocused)
            _autosavesToKeepInputField.SetTextWithoutNotify(data.AutosavesToKeep.ToString());
    }

    /// <summary>
    /// Applies user-interface toggle values to the User Interface page.
    /// </summary>
    /// <param name="data">The options state to present.</param>
    private void RenderUserInterfacePage(OptionsMenuRenderData data)
    {
        _positionLabels ??= _idleBarLocationDropdown
            .options.Select(option => option.text)
            .ToArray();
        for (int i = 0; i < _positionLabels.Length; i++)
            _idleBarLocationDropdown.options[i].text = GameText.Label(_positionLabels[i]);
        _idleBarLocationDropdown.SetValueWithoutNotify((int)data.IdleBarLocation);
        _idleBarLocationDropdown.RefreshShownValue();
        int selected = 0;
        for (int i = 0; i < GameText.Languages.Count; i++)
            if (
                string.Equals(
                    GameText.Languages[i].Name,
                    data.Language,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                selected = i;
        _languageDropdown.SetValueWithoutNotify(selected);
        _languageDropdown.RefreshShownValue();
        foreach (OptionsToggleRowView row in _userInterfaceRows)
        {
            if (row == null)
                continue;

            UserInterfaceOption option = (UserInterfaceOption)row.OptionIndex;
            bool enabled = data.UserInterfaceStates.TryGetValue(option, out bool value) && value;
            row.Render(enabled);
        }
    }

    /// <summary>
    /// Applies enabled and disabled presentation to one autosave numeric input.
    /// </summary>
    /// <param name="input">The numeric input.</param>
    /// <param name="badge">The input background.</param>
    /// <param name="enabled">Whether autosaving is enabled.</param>
    private static void RenderAutosaveInputState(TMP_InputField input, Image badge, bool enabled)
    {
        input.interactable = enabled;
        input.textComponent.color = enabled ? _textColor : _inactiveTabColor;
        badge.color = enabled ? Color.white : new Color(0.6f, 0.6f, 0.6f, 1f);
    }

    /// <summary>
    /// Updates footer actions and feedback.
    /// </summary>
    /// <param name="data">The Options menu data.</param>
    private void RenderFooter(OptionsMenuRenderData data)
    {
        _legalDocumentsButton.interactable = data.ListeningRow < 0;
        bool layoutChanged = _backToGameButton.gameObject.activeSelf != data.HasActiveGame;
        _backToGameButton.gameObject.SetActive(data.HasActiveGame);
        if (layoutChanged && _backToGameButton.transform.parent is RectTransform navigationRoot)
            LayoutRebuilder.ForceRebuildLayoutImmediate(navigationRoot);

        bool hasStatus = _settingsActions.activeSelf && !string.IsNullOrEmpty(data.StatusMessage);
        _settingsStatusTextField.text = data.StatusMessage;
        _settingsStatusTextField.color = data.StatusIsError ? _errorColor : _accentColor;
        _settingsStatusTextField.gameObject.SetActive(hasStatus);
    }

    /// <summary>
    /// Applies detail-toggle and display values to the Graphics page.
    /// </summary>
    /// <param name="data">The Options menu data.</param>
    /// <param name="resetScroll">Whether the page was just entered.</param>
    private void RenderGraphicsPage(OptionsMenuRenderData data, bool resetScroll)
    {
        _graphicsScrollArea.SetContentHeight(
            _graphicsContentHeight,
            _settingsScrollStep,
            resetScroll,
            preserveScrollOffset: true
        );
        foreach (OptionsToggleRowView row in _tacticalRows)
        {
            if (row == null)
                continue;

            UserTacticalOption option = (UserTacticalOption)row.OptionIndex;
            bool enabled = data.TacticalStates.TryGetValue(option, out bool value) && value;
            row.Render(enabled);
        }

        _resolutionChoice.Render(data.ResolutionLabel);
        _fullScreenChoice.Render(data.FullScreenLabel);
        for (int index = 0; index < _graphicsValueFields.Length; index++)
        {
            UserGraphicsSetting setting = (UserGraphicsSetting)index;
            OptionsGraphicsValue value = data.GraphicsValues.TryGetValue(
                setting,
                out OptionsGraphicsValue configuredValue
            )
                ? configuredValue
                : new OptionsGraphicsValue(string.Empty, false);
            UILayout.SetTextContent(_graphicsValueFields[index], value.Label);
            if (index < _graphicsPrevButtons.Length && _graphicsPrevButtons[index] != null)
                _graphicsPrevButtons[index].interactable = value.Available;
            if (index < _graphicsNextButtons.Length && _graphicsNextButtons[index] != null)
                _graphicsNextButtons[index].interactable = value.Available;
        }
    }

    /// <summary>
    /// Applies normalized volumes to the Audio page sliders and labels.
    /// </summary>
    /// <param name="data">The Options menu data.</param>
    private void RenderAudioPage(OptionsMenuRenderData data)
    {
        _chatSoundsRow.Render(data.ChatSoundsEnabled);
        for (int i = 0; i < _volumeSliders.Length; i++)
        {
            float value = i < data.Volumes.Count ? data.Volumes[i] : 0f;
            _volumeSliders[i]?.Render(value);
            if (i < _volumeValueFields.Length && _volumeValueFields[i] != null)
                UILayout.SetTextContent(
                    _volumeValueFields[i],
                    Mathf.RoundToInt(Mathf.Clamp01(value) * 100f).ToString()
                );
        }
    }

    /// <summary>
    /// Rebuilds the save-slot list and applies action availability.
    /// </summary>
    /// <param name="data">The Options menu data.</param>
    /// <param name="resetScroll">Whether the page was just entered.</param>
    private void RenderSaveLoadPage(OptionsMenuRenderData data, bool resetScroll)
    {
        _saveListView.Render(data, resetScroll);
    }

    /// <summary>
    /// Displays the active mods in deterministic load order.
    /// </summary>
    /// <param name="data">The Options menu data.</param>
    /// <param name="resetScroll">Whether the page was just entered.</param>
    private void RenderModsPage(OptionsMenuRenderData data, bool resetScroll)
    {
        _contentPackChoice.Render(data.ContentPackLabel);
        int errorCount = data.Mods.Count(mod => mod.HasError);
        int orderedCount = data.Mods.Count(mod => mod.LoadOrder > 0);
        string status =
            data.Mods.Count == 0 ? GameText.Label("NO COMPATIBLE MODS FOUND")
            : errorCount == 1 ? GameText.Label("1 ERROR")
            : errorCount > 1 ? GameText.Format("Options.ErrorCount", $"{errorCount} ERRORS")
            : string.Empty;
        UILayout.SetTextContent(_modsStatusTextField, status);
        _modsStatusTextField.gameObject.SetActive(status.Length != 0);

        TryCancelModDrag();
        _sortableModCount = orderedCount > 1 ? orderedCount : 0;
        RectInt template = UILayout.GetSourceRect(_modRowTemplate.Rect);
        int y =
            status.Length == 0
                ? 0
                : UILayout.GetSourceRect(_modsStatusTextField.rectTransform).height
                    + SortableRowView.Gap;
        int rowIndex = 0;
        foreach (
            var entry in data
                .Mods.Select((mod, index) => (Mod: mod, Index: index))
                .OrderBy(entry => entry.Mod.LoadOrder == 0 ? int.MaxValue : entry.Mod.LoadOrder)
        )
        {
            SortableRowView bar = GetModCard(rowIndex);
            OptionsToggleRowView toggle = _modRows[rowIndex++];
            OptionsModRow mod = entry.Mod;
            string details = string.Join(
                "\n",
                new[] { mod.ErrorMessage, mod.Details }.Where(text => !string.IsNullOrEmpty(text))
            );
            bar.Render(
                mod.ID,
                mod.DisplayName,
                mod.Version,
                string.Empty,
                mod.LoadOrder > 0 && orderedCount > 1
            );
            toggle.SetOptionIndex(entry.Index);
            toggle.ShowDetails(details, mod.HasError ? _errorColor : _accentColor);
            if (!mod.CanToggle && mod.HasError)
                toggle.RenderError(mod.DisplayName);
            else
                toggle.Render(mod.Enabled);

            y +=
                bar.Place(template.x, y, template.width, ModEnableWidth + ModInfoWidth)
                + SortableRowView.Gap;
            bar.gameObject.SetActive(true);
        }

        for (int index = rowIndex; index < _modCards.Count; index++)
            _modCards[index].gameObject.SetActive(false);

        _modsScrollArea.SetContentHeight(
            Mathf.Max(0, y - SortableRowView.Gap),
            SortableRowView.RowHeight + SortableRowView.Gap,
            resetScroll,
            preserveScrollOffset: true
        );
    }

    /// <summary>
    /// Gets or creates the shared bar and its Options enable control for a displayed index.
    /// </summary>
    /// <param name="index">The displayed mod index.</param>
    /// <returns>The reusable sortable bar.</returns>
    private SortableRowView GetModCard(int index)
    {
        if (index == _modCards.Count)
        {
            SortableRowView bar = Instantiate(_modRowTemplate, _modsScrollArea.ContentRoot);
            bar.name = $"ModRow{index + 1}";
            var toggle = bar.Trailing.GetComponentInChildren<OptionsToggleRowView>(true);
            if (_contentAssets != null)
                toggle.InitializeContent(_contentAssets);
            if (_bound)
                toggle.ToggleRequested += HandleModToggle;
            bar.SetArtwork(_rowIdleSprite, _rowActiveSprite);
            bar.DragStarted += input => BeginModDrag(bar, input);
            bar.Dragged += input => _modDrag?.PointAt(bar.Rect, input.position);
            bar.DragEnded += input => EndModDrag(bar, input);
            _modCards.Add(bar);
            _modRows.Add(toggle);
        }

        return _modCards[index];
    }

    /// <summary>
    /// Shows or hides a menu page.
    /// </summary>
    /// <param name="page">The menu page.</param>
    /// <param name="active">Whether the page should be visible.</param>
    private static void SetPageActive(GameObject page, bool active)
    {
        if (page != null && page.activeSelf != active)
            page.SetActive(active);
    }

    /// <summary>
    /// Resolves the display title for a page.
    /// </summary>
    /// <param name="tab">The page whose title is requested.</param>
    /// <returns>The page title.</returns>
    private static string GetTabTitle(OptionsMenuTab tab)
    {
        return tab switch
        {
            OptionsMenuTab.Gameplay => GameText.Label("GAMEPLAY"),
            OptionsMenuTab.UserInterface => GameText.Label("UI"),
            OptionsMenuTab.Graphics => GameText.Label("GRAPHICS"),
            OptionsMenuTab.Audio => GameText.Label("AUDIO"),
            OptionsMenuTab.SaveLoad => GameText.Label("SAVE / LOAD"),
            OptionsMenuTab.Controls => GameText.Label("CONTROLS"),
            OptionsMenuTab.Mods => GameText.Label("MODS"),
            _ => string.Empty,
        };
    }

    /// <summary>
    /// Opens the bundled documents for reading without changing agreement acceptance or analytics.
    /// </summary>
    private void ShowLegalDocuments()
    {
        _legalDocumentsView.Show(false);
    }

    /// <summary>
    /// Gives an open document reader the first opportunity to consume menu cancellation.
    /// </summary>
    /// <returns>Whether the document reader consumed cancellation.</returns>
    public bool TryCancelLegalDocuments()
    {
        return _legalDocumentsView.TryCancel();
    }

    /// <summary>
    /// Adds the Options menu listeners.
    /// </summary>
    private void BindControls()
    {
        if (_bound)
            return;

        for (int i = 0; i < _tabButtons.Length; i++)
        {
            OptionsMenuTab tab = (OptionsMenuTab)i;
            if (_tabButtons[i] != null)
                _tabButtons[i].onClick.AddListener(() => TabSelected?.Invoke(tab));
        }

        _backToGameButton.onClick.AddListener(() => ResumeRequested?.Invoke());
        _mainMenuButton.onClick.AddListener(() => MainMenuRequested?.Invoke());
        _quitButton.onClick.AddListener(() => QuitRequested?.Invoke());
        _legalDocumentsButton.onClick.AddListener(ShowLegalDocuments);
        _saveListView.SaveRequested += HandleSaveRequested;
        _saveListView.LoadRequested += HandleLoadRequested;
        _saveListView.SlotSelected += HandleSlotSelected;
        _saveListView.SlotRenamed += HandleSlotRenamed;
        _saveListView.SlotDeleteRequested += HandleSlotDeleteRequested;
        _saveListView.RenameEditingChanged += HandleTextEditingChanged;
        _applyButton.onClick.AddListener(HandleApplyClicked);
        _defaultsButton.onClick.AddListener(() => DefaultsRequested?.Invoke());
        _controlsPage.ResetAvailabilityChanged += SetResetAvailable;
        _confirmDialog.Confirmed += HandleConfirmAccepted;
        _confirmDialog.Canceled += HandleConfirmDeclined;

        foreach (OptionsToggleRowView row in _tacticalRows)
        {
            if (row != null)
                row.ToggleRequested += HandleTacticalToggle;
        }
        foreach (OptionsToggleRowView row in _gameplayRows)
        {
            if (row != null)
                row.ToggleRequested += HandleGameplayToggle;
        }
        _analyticsRow.ToggleRequested += HandleAnalyticsToggle;
        _chatSoundsRow.ToggleRequested += HandleChatSoundsToggle;
        foreach (OptionsToggleRowView row in _userInterfaceRows)
        {
            if (row != null)
                row.ToggleRequested += HandleUserInterfaceToggle;
        }
        _idleBarLocationDropdown.onValueChanged.AddListener(HandleIdleBarLocationChanged);
        _languageDropdown.ClearOptions();
        foreach (var language in GameText.Languages)
            _languageDropdown.options.Add(new TMP_Dropdown.OptionData(language.NativeName));
        _languageDropdown.RefreshShownValue();
        _languageDropdown.onValueChanged.AddListener(HandleLanguageChanged);
        _gameLaunchSpeedDropdown.onValueChanged.AddListener(HandleGameLaunchSpeedChanged);
        foreach (OptionsToggleRowView row in _modRows)
        {
            if (row != null)
                row.ToggleRequested += HandleModToggle;
        }

        _autosaveIntervalInputField.onEndEdit.AddListener(value =>
            AutosaveIntervalChanged?.Invoke(value)
        );
        _autosaveIntervalInputField.onSelect.AddListener(_ => TextEditingChanged?.Invoke(true));
        _autosaveIntervalInputField.onDeselect.AddListener(_ => TextEditingChanged?.Invoke(false));
        _autosavesToKeepInputField.onEndEdit.AddListener(value =>
            AutosavesToKeepChanged?.Invoke(value)
        );
        _autosavesToKeepInputField.onSelect.AddListener(_ => TextEditingChanged?.Invoke(true));
        _autosavesToKeepInputField.onDeselect.AddListener(_ => TextEditingChanged?.Invoke(false));

        _resolutionChoice.StepRequested += HandleResolutionStepRequested;
        _fullScreenChoice.StepRequested += HandleFullScreenStepRequested;
        _contentPackChoice.StepRequested += HandleContentPackStepRequested;
        for (int index = 0; index < _graphicsValueFields.Length; index++)
        {
            UserGraphicsSetting setting = (UserGraphicsSetting)index;
            if (index < _graphicsPrevButtons.Length && _graphicsPrevButtons[index] != null)
            {
                _graphicsPrevButtons[index]
                    .onClick.AddListener(() => GraphicsStepRequested?.Invoke(setting, -1));
            }
            if (index < _graphicsNextButtons.Length && _graphicsNextButtons[index] != null)
            {
                _graphicsNextButtons[index]
                    .onClick.AddListener(() => GraphicsStepRequested?.Invoke(setting, 1));
            }
        }

        for (int i = 0; i < _volumeSliders.Length; i++)
        {
            int channel = i;
            if (_volumeSliders[i] != null)
                _volumeSliders[i].ValueChanged += value =>
                {
                    if (channel < _volumeValueFields.Length && _volumeValueFields[channel] != null)
                        UILayout.SetTextContent(
                            _volumeValueFields[channel],
                            Mathf.RoundToInt(Mathf.Clamp01(value) * 100f).ToString()
                        );
                    VolumeChanged?.Invoke(channel, value);
                };
        }
        _bound = true;
    }

    /// <summary>
    /// Releases pointer focus before notifying an owner that may close the Options window.
    /// </summary>
    private void HandleApplyClicked()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem?.currentSelectedGameObject == _applyButton.gameObject)
            eventSystem.SetSelectedGameObject(null);
        ApplyRequested?.Invoke();
    }

    /// <summary>
    /// Disables tab reset while the shortcuts list spans tabs or captures input.
    /// </summary>
    /// <param name="available">Whether a single tab can be reset.</param>
    private void SetResetAvailable(bool available) => _defaultsButton.interactable = available;

    /// <summary>
    /// Removes tactical-row listeners that outlive the Unity button lifetime.
    /// </summary>
    private void UnbindControls()
    {
        _controlsPage.ResetAvailabilityChanged -= SetResetAvailable;
        _legalDocumentsButton.onClick.RemoveListener(ShowLegalDocuments);
        _saveListView.SaveRequested -= HandleSaveRequested;
        _saveListView.LoadRequested -= HandleLoadRequested;
        _saveListView.SlotSelected -= HandleSlotSelected;
        _saveListView.SlotRenamed -= HandleSlotRenamed;
        _saveListView.SlotDeleteRequested -= HandleSlotDeleteRequested;
        _saveListView.RenameEditingChanged -= HandleTextEditingChanged;
        if (_resolutionChoice != null)
            _resolutionChoice.StepRequested -= HandleResolutionStepRequested;
        if (_fullScreenChoice != null)
            _fullScreenChoice.StepRequested -= HandleFullScreenStepRequested;
        if (_contentPackChoice != null)
            _contentPackChoice.StepRequested -= HandleContentPackStepRequested;

        foreach (OptionsToggleRowView row in _tacticalRows)
        {
            if (row != null)
                row.ToggleRequested -= HandleTacticalToggle;
        }
        foreach (OptionsToggleRowView row in _gameplayRows)
        {
            if (row != null)
                row.ToggleRequested -= HandleGameplayToggle;
        }
        _analyticsRow.ToggleRequested -= HandleAnalyticsToggle;
        _chatSoundsRow.ToggleRequested -= HandleChatSoundsToggle;
        foreach (OptionsToggleRowView row in _userInterfaceRows)
        {
            if (row != null)
                row.ToggleRequested -= HandleUserInterfaceToggle;
        }
        _idleBarLocationDropdown.onValueChanged.RemoveListener(HandleIdleBarLocationChanged);
        _languageDropdown.onValueChanged.RemoveListener(HandleLanguageChanged);
        _gameLaunchSpeedDropdown.onValueChanged.RemoveListener(HandleGameLaunchSpeedChanged);
        foreach (OptionsToggleRowView row in _modRows)
        {
            if (row != null)
                row.ToggleRequested -= HandleModToggle;
        }
    }

    /// <summary>
    /// Clones the established content-pack selector into another Options-style page.
    /// </summary>
    /// <param name="contentAssets">The active content source applied to the cloned selector.</param>
    /// <param name="parent">The destination settings row.</param>
    /// <param name="name">The cloned selector name.</param>
    /// <param name="x">The destination left coordinate.</param>
    /// <param name="y">The destination top coordinate.</param>
    /// <param name="width">The space available for the destination selector.</param>
    /// <returns>The reusable cloned choice field.</returns>
    internal OptionsChoiceFieldView CloneContentPackChoice(
        IContentAssetSource contentAssets,
        Transform parent,
        string name,
        int x,
        int y,
        int width
    )
    {
        if (contentAssets == null)
            throw new ArgumentNullException(nameof(contentAssets));

        Transform sourceParent = _contentPackValueField.transform.parent;
        Image badge = sourceParent.Find("ContentPackBadge")?.GetComponent<Image>();
        if (badge == null)
            throw new MissingReferenceException("ContentPackBadge is missing.");

        OptionsChoiceFieldView choice = OptionsChoiceFieldView.Clone(
            parent,
            name,
            badge,
            _contentPackValueField,
            _contentPackPrevButton,
            _contentPackNextButton,
            x,
            y,
            width
        );
        ContentBindings.Apply(choice.gameObject, contentAssets);
        return choice;
    }

    /// <summary>
    /// Clones the established Boolean toggle into another Options-style page.
    /// </summary>
    /// <param name="parent">The destination settings row.</param>
    /// <param name="name">The cloned toggle name.</param>
    /// <param name="optionIndex">The semantic option index emitted when toggled.</param>
    /// <param name="x">The destination left coordinate.</param>
    /// <param name="y">The destination top coordinate.</param>
    /// <param name="width">The destination toggle width.</param>
    /// <returns>The reusable cloned toggle row.</returns>
    internal OptionsToggleRowView CloneToggleRow(
        Transform parent,
        string name,
        int optionIndex,
        int x,
        int y,
        int width
    )
    {
        OptionsToggleRowView source = _gameplayRows.FirstOrDefault(row => row != null);
        if (source == null)
            throw new MissingReferenceException("A gameplay toggle row is required.");

        return OptionsToggleRowView.Clone(source, parent, name, optionIndex, x, y, width);
    }

    /// <summary>
    /// Composes reusable choice fields over the authored Options controls.
    /// </summary>
    private void EnsureChoiceFields()
    {
        _resolutionChoice = GetOrCreateChoiceField(
            _resolutionValueField,
            _resolutionPrevButton,
            _resolutionNextButton
        );
        _fullScreenChoice = GetOrCreateChoiceField(
            _fullScreenValueField,
            _fullScreenPrevButton,
            _fullScreenNextButton
        );
        _contentPackChoice = GetOrCreateChoiceField(
            _contentPackValueField,
            _contentPackPrevButton,
            _contentPackNextButton
        );
    }

    /// <summary>
    /// Returns a reusable choice field for one set of authored controls.
    /// </summary>
    /// <param name="value">The selected-value label.</param>
    /// <param name="previous">The previous-value button.</param>
    /// <param name="next">The next-value button.</param>
    /// <returns>The configured choice field.</returns>
    private static OptionsChoiceFieldView GetOrCreateChoiceField(
        TextMeshProUGUI value,
        Button previous,
        Button next
    )
    {
        OptionsChoiceFieldView choice =
            value.GetComponent<OptionsChoiceFieldView>()
            ?? value.gameObject.AddComponent<OptionsChoiceFieldView>();
        choice.Configure(value, previous, next);
        return choice;
    }

    /// <summary>
    /// Forwards a resolution step from the reusable choice field.
    /// </summary>
    /// <param name="delta">The requested step direction.</param>
    private void HandleResolutionStepRequested(int delta) => ResolutionStepRequested?.Invoke(delta);

    /// <summary>
    /// Forwards a display-mode step from the reusable choice field.
    /// </summary>
    /// <param name="delta">The requested step direction.</param>
    private void HandleFullScreenStepRequested(int delta) => FullScreenStepRequested?.Invoke(delta);

    /// <summary>
    /// Forwards a content-pack step from the reusable choice field.
    /// </summary>
    /// <param name="delta">The requested step direction.</param>
    private void HandleContentPackStepRequested(int delta) =>
        ContentPackStepRequested?.Invoke(delta);

    /// <summary>
    /// Forwards a Save command from the save-list subview.
    /// </summary>
    private void HandleSaveRequested()
    {
        SaveRequested?.Invoke();
    }

    /// <summary>
    /// Forwards a Load command from the save-list subview.
    /// </summary>
    private void HandleLoadRequested()
    {
        LoadRequested?.Invoke();
    }

    /// <summary>
    /// Forwards save-row selection from the save-list subview.
    /// </summary>
    /// <param name="slot">The selected row index.</param>
    private void HandleSlotSelected(int slot)
    {
        SlotSelected?.Invoke(slot);
    }

    /// <summary>
    /// Forwards a completed save-name edit from the save-list subview.
    /// </summary>
    /// <param name="slot">The edited row index.</param>
    /// <param name="name">The entered save name.</param>
    /// <param name="submitted">Whether Return submitted the edit.</param>
    private void HandleSlotRenamed(int slot, string name, bool submitted)
    {
        SlotRenamed?.Invoke(slot, name, submitted);
    }

    /// <summary>
    /// Forwards a delete request from the save-list subview.
    /// </summary>
    /// <param name="slot">The row requested for deletion.</param>
    private void HandleSlotDeleteRequested(int slot)
    {
        SlotDeleteRequested?.Invoke(slot);
    }

    /// <summary>
    /// Forwards text-field editing state to the Options controller.
    /// </summary>
    /// <param name="editing">Whether the text field currently owns input.</param>
    private void HandleTextEditingChanged(bool editing)
    {
        TextEditingChanged?.Invoke(editing);
    }

    /// <summary>
    /// Forwards a detail-toggle request to subscribers.
    /// </summary>
    /// <param name="option">The toggled option.</param>
    private void HandleTacticalToggle(int option)
    {
        TacticalToggleRequested?.Invoke((UserTacticalOption)option);
    }

    /// <summary>
    /// Forwards a gameplay-toggle request to subscribers.
    /// </summary>
    /// <param name="option">The option.</param>
    private void HandleGameplayToggle(int option)
    {
        GameplayToggleRequested?.Invoke((UserGameplayOption)option);
    }

    /// <summary>
    /// Forwards a received-chat-sound toggle request to subscribers.
    /// </summary>
    /// <param name="option">The audio-page option index.</param>
    private void HandleChatSoundsToggle(int option) => ChatSoundsToggleRequested?.Invoke();

    /// <summary>
    /// Forwards an analytics-toggle request to subscribers.
    /// </summary>
    /// <param name="option">The unused row identifier.</param>
    private void HandleAnalyticsToggle(int option)
    {
        AnalyticsToggleRequested?.Invoke();
    }

    /// <summary>
    /// Forwards a User Interface toggle request with its typed option identifier.
    /// </summary>
    /// <param name="option">The toggled option identifier.</param>
    private void HandleUserInterfaceToggle(int option)
    {
        UserInterfaceToggleRequested?.Invoke((UserInterfaceOption)option);
    }

    /// <summary>
    /// Forwards the language code independently of the dropdown order.
    /// </summary>
    /// <param name="option">The selected language index.</param>
    private void HandleLanguageChanged(int option)
    {
        if (option >= 0 && option < GameText.Languages.Count)
            LanguageRequested?.Invoke(GameText.Languages[option].Name);
    }

    /// <summary>
    /// Forwards a valid idle-bar corner selection to subscribers.
    /// </summary>
    /// <param name="option">The selected dropdown index.</param>
    private void HandleIdleBarLocationChanged(int option)
    {
        IdleBarLocation location = (IdleBarLocation)option;
        if (Enum.IsDefined(typeof(IdleBarLocation), location))
            IdleBarLocationRequested?.Invoke(location);
    }

    /// <summary>
    /// Forwards a valid galaxy-view launch speed selection to subscribers.
    /// </summary>
    /// <param name="option">The selected dropdown index.</param>
    private void HandleGameLaunchSpeedChanged(int option)
    {
        GameLaunchSpeed speed = (GameLaunchSpeed)option;
        if (Enum.IsDefined(typeof(GameLaunchSpeed), speed))
            GameLaunchSpeedRequested?.Invoke(speed);
    }

    /// <summary>
    /// Forwards a mod-toggle request to subscribers.
    /// </summary>
    /// <param name="option">The displayed mod index.</param>
    private void HandleModToggle(int option)
    {
        ModToggleRequested?.Invoke(option);
    }

    /// <summary>
    /// Shows the confirmation prompt with a message.
    /// </summary>
    /// <param name="message">The prompt text.</param>
    public void ShowConfirm(string message)
    {
        _confirmDialog.Show(message);
    }

    /// <summary>
    /// Keeps the menu visible while the player can still cancel a pending operation.
    /// </summary>
    /// <param name="message">The operation in progress.</param>
    internal void ShowProgress(string message) => _confirmDialog.ShowProgress(message);

    /// <summary>
    /// Presents the code warning without focusing the affirmative button.
    /// </summary>
    /// <param name="message">The named mod's code warning.</param>
    /// <param name="contentRoot">The installed game content without mod overrides.</param>
    internal void ShowCodeApproval(string message, string contentRoot)
    {
        _approvalAssets ??= new ContentAssets(new ContentFileResolver(contentRoot, contentRoot));
        _confirmDialog.InitializeContent(_approvalAssets);
        var text = _confirmDialog.MessageAreaTransform.GetComponent<TextMeshProUGUI>();
        bool richText = text.richText;
        bool parse = text.parseCtrlCharacters;
        bool autoSize = text.enableAutoSizing;
        float minimum = text.fontSizeMin;
        float maximum = text.fontSizeMax;
        float size = text.fontSize;
        _restoreConfirmation = () =>
        {
            text.richText = richText;
            text.parseCtrlCharacters = parse;
            text.enableAutoSizing = autoSize;
            text.fontSizeMin = minimum;
            text.fontSizeMax = maximum;
            text.fontSize = size;
            _confirmDialog.InitializeContent(_contentAssets);
        };
        text.richText = false;
        text.parseCtrlCharacters = false;
        text.fontSizeMax = text.fontSize;
        text.fontSizeMin = 10;
        text.enableAutoSizing = true;
        _confirmDialog.Show(message, takeFocus: false);
    }

    /// <summary>
    /// Hides the confirmation prompt.
    /// </summary>
    public void HideConfirm()
    {
        _confirmDialog?.Hide();
        _restoreConfirmation?.Invoke();
        _restoreConfirmation = null;
    }

    /// <summary>
    /// Forwards the dialog's confirm response to subscribers.
    /// </summary>
    private void HandleConfirmAccepted()
    {
        ConfirmAccepted?.Invoke();
    }

    /// <summary>
    /// Forwards the dialog's decline response to subscribers.
    /// </summary>
    private void HandleConfirmDeclined()
    {
        ConfirmDeclined?.Invoke();
    }

    /// <summary>
    /// Hides rows for settings that have been removed since the prefab was generated.
    /// </summary>
    private void RemoveObsoleteGameplayRows()
    {
        List<OptionsToggleRowView> retainedRows = new(_gameplayRows.Length);
        foreach (OptionsToggleRowView row in _gameplayRows)
        {
            if (row != null && !Enum.IsDefined(typeof(UserGameplayOption), row.OptionIndex))
            {
                row.gameObject.SetActive(false);
                continue;
            }

            retainedRows.Add(row);
        }

        if (retainedRows.Count != _gameplayRows.Length)
            _gameplayRows = retainedRows.ToArray();
    }

    /// <summary>
    /// Checks the Options menu references.
    /// </summary>
    private void VerifyReferences()
    {
        if (_legalDocumentsButton == null || _legalDocumentsView == null)
            throw new MissingReferenceException($"{name} is missing its legal document controls.");
        if (_backgroundImage == null)
            throw new MissingReferenceException($"{name}/BackgroundImage is missing.");
        if (_headerTextField == null || _pageTitleTextField == null)
            throw new MissingReferenceException($"{name} is missing a title field.");
        if (
            string.IsNullOrWhiteSpace(_rowIdleSpriteAddress)
            || string.IsNullOrWhiteSpace(_rowActiveSpriteAddress)
        )
            throw new MissingReferenceException($"{name} is missing a row sprite address.");
        int tabCount = Enum.GetValues(typeof(OptionsMenuTab)).Length;
        if (
            _tabButtons.Length != tabCount
            || _tabLabelFields.Length != tabCount
            || _tabSurfaceImages.Length != tabCount
        )
            throw new MissingReferenceException($"{name} expects {tabCount} tabs.");
        if (
            _gameplayPage == null
            || _userInterfacePage == null
            || _graphicsPage == null
            || _audioPage == null
            || _chatSoundsRow == null
            || _saveLoadPage == null
            || _controlsPage == null
            || _modsPage == null
        )
            throw new MissingReferenceException($"{name} is missing a page container.");
        int gameplayOptionCount = Enum.GetValues(typeof(UserGameplayOption)).Length;
        if (
            _gameplayRows.Length != gameplayOptionCount
            || Array.Exists(_gameplayRows, row => row == null)
            || _gameLaunchSpeedDropdown == null
        )
            throw new MissingReferenceException(
                $"{name} expects {gameplayOptionCount} gameplay rows."
            );
        int userInterfaceOptionCount = Enum.GetValues(typeof(UserInterfaceOption)).Length;
        if (
            _userInterfaceRows.Length != userInterfaceOptionCount
            || Array.Exists(_userInterfaceRows, row => row == null)
            || _idleBarLocationDropdown == null
            || _languageDropdown == null
        )
            throw new MissingReferenceException(
                $"{name} expects {userInterfaceOptionCount} user-interface rows."
            );
        if (
            _modsStatusTextField == null
            || _contentPackValueField == null
            || _contentPackPrevButton == null
            || _contentPackNextButton == null
            || _modsScrollArea == null
            || _modRowTemplate == null
        )
            throw new MissingReferenceException($"{name} is missing Mods controls.");
        OptionsToggleRowView modToggleTemplate =
            _modRowTemplate.Trailing.GetComponentInChildren<OptionsToggleRowView>(true);
        if (modToggleTemplate == null)
            throw new MissingReferenceException($"{name} is missing its mod toggle.");
        modToggleTemplate.VerifyDetailsIcon();
        if (
            _autosaveIntervalInputField == null
            || _autosaveIntervalBadgeImage == null
            || _autosavesToKeepInputField == null
            || _autosavesToKeepBadgeImage == null
        )
            throw new MissingReferenceException($"{name} is missing an autosave input field.");
        if (_backToGameButton == null || _mainMenuButton == null || _quitButton == null)
            throw new MissingReferenceException($"{name} is missing a footer button.");
        if (
            _settingsActions == null
            || _settingsStatusTextField == null
            || _applyButton == null
            || _defaultsButton == null
        )
            throw new MissingReferenceException($"{name} is missing a settings-action button.");
        if (_confirmDialog == null)
            throw new MissingReferenceException($"{name} is missing the confirm dialog.");
        if (_resolutionValueField == null || _fullScreenValueField == null)
            throw new MissingReferenceException($"{name} is missing a Graphics value field.");
        if (_gameplayScrollArea == null || _gameplayContentHeight <= 0)
            throw new MissingReferenceException($"{name} is missing its Gameplay scroll content.");
        if (_graphicsScrollArea == null)
            throw new MissingReferenceException($"{name} is missing its Graphics scroll area.");
        if (_graphicsContentHeight <= 0 || _settingsScrollStep <= 0)
            throw new MissingReferenceException($"{name} has invalid Graphics layout metrics.");
        int graphicsSettingCount = Enum.GetValues(typeof(UserGraphicsSetting)).Length;
        if (
            _graphicsValueFields.Length != graphicsSettingCount
            || _graphicsPrevButtons.Length != graphicsSettingCount
            || _graphicsNextButtons.Length != graphicsSettingCount
            || Array.Exists(_graphicsValueFields, field => field == null)
            || Array.Exists(_graphicsPrevButtons, button => button == null)
            || Array.Exists(_graphicsNextButtons, button => button == null)
        )
            throw new MissingReferenceException(
                $"{name} expects {graphicsSettingCount} Graphics controls."
            );
        if (
            _resolutionPrevButton == null
            || _resolutionNextButton == null
            || _fullScreenPrevButton == null
            || _fullScreenNextButton == null
        )
            throw new MissingReferenceException($"{name} is missing a Graphics step button.");
        if (_saveListView == null)
            throw new MissingReferenceException($"{name} is missing its save-list view.");
        _modRowTemplate.gameObject.SetActive(false);
    }

    /// <summary>
    /// Verifies sprites restored after instantiation from external content.
    /// </summary>
    private void VerifyContentReferences()
    {
        if (_rowIdleSprite == null || _rowActiveSprite == null)
            throw new MissingReferenceException($"{name} is missing a row sprite.");
    }
}
