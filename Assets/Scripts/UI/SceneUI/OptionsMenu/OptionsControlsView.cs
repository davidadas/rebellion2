using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents each input context's shortcuts and the camera settings used in space combat.
/// </summary>
public sealed class OptionsControlsView : MonoBehaviour
{
    private static readonly string[] _maps = { "Global", "Strategy", "Tactical" };
    private static readonly Color _textColor = new(0.875f, 0.910f, 0.941f);
    private static readonly Color _mutedColor = new(0.65f, 0.70f, 0.76f);
    private static readonly Color _keyColor = new(0.65f, 0.78f, 0.92f);
    private static readonly Color _listeningColor = new(0.373f, 0.659f, 0.925f);

    [SerializeField]
    private ScrollAreaView _scrollArea;

    [SerializeField]
    private Button[] _scopeButtons;

    [SerializeField]
    private Image[] _indicators;

    [SerializeField]
    private RectTransform _cameraSection;

    [SerializeField]
    private RectTransform _bindingsHeader;

    [SerializeField]
    private NormalizedSliderView[] _speedSliders;

    [SerializeField]
    private TextMeshProUGUI[] _speedValues;

    [SerializeField]
    private OptionsToggleRowView[] _inversionRows;

    [SerializeField]
    private RectTransform _bindingRowTemplate;

    [SerializeField]
    private TMP_Dropdown _preset;

    [SerializeField]
    private TMP_InputField _search;

    [SerializeField]
    private Button _clearSearch;

    [SerializeField]
    private TextMeshProUGUI _sectionTemplate;

    [SerializeField]
    private TextMeshProUGUI _empty;

    private readonly List<TextMeshProUGUI> _sections = new();
    internal event Action<bool> PresetRequested;
    internal event Action<bool> SearchEditingChanged;
    internal event Action<bool> ResetAvailabilityChanged;
    private readonly List<BindingRow> _rows = new();
    private OptionsMenuRenderData _data;
    private int _scope;

    internal string ActiveMap => _maps[_scope];
    internal bool CanResetTab => string.IsNullOrWhiteSpace(_search.text) && _data.ListeningRow < 0;
    internal event Action<int, bool> RebindRequested;
    internal event Action<int> BindingRestoreRequested;
    internal event Action<CameraSpeedSetting, float> CameraSpeedChanged;
    internal event Action<CameraInversionSetting> CameraInversionRequested;

    /// <summary>
    /// Refreshes the selected scope while retaining the player's place in its scroll area.
    /// </summary>
    /// <param name="data">The options and key bindings.</param>
    /// <param name="resetScroll">Whether the page was just entered.</param>
    internal void Render(OptionsMenuRenderData data, bool resetScroll)
    {
        if (_data == null)
        {
            _scope =
                data.InTacticalCombat ? 2
                : data.HasActiveGame ? 1
                : 0;
            BindControls();
        }
        if (resetScroll)
            _search.SetTextWithoutNotify(string.Empty);
        _data = data;
        RenderScope(resetScroll);
    }

    /// <summary>
    /// Connects the authored controls to this view's requests.
    /// </summary>
    private void BindControls()
    {
        for (int index = 0; index < _scopeButtons.Length; index++)
        {
            int scope = index;
            _scopeButtons[index].onClick.AddListener(() => SelectScope(scope));
        }

        _preset.onValueChanged.AddListener(index =>
        {
            // Keep the applied preset visible until the player confirms replacement.
            _preset.SetValueWithoutNotify(_data.InputSettings.OriginalControls ? 1 : 0);
            // TMP selects the dropdown when it closes. Close it before the dialog takes focus.
            if (_preset.IsExpanded)
                _preset.Hide();
            PresetRequested?.Invoke(index == 1);
        });
        _search.onSelect.AddListener(_ => SearchEditingChanged?.Invoke(true));
        _search.onDeselect.AddListener(_ => SearchEditingChanged?.Invoke(false));
        _search.onValueChanged.AddListener(_ => RenderScope(true));
        _clearSearch.onClick.AddListener(() => _search.text = string.Empty);

        for (int index = 0; index < _speedSliders.Length; index++)
        {
            CameraSpeedSetting setting = (CameraSpeedSetting)index;
            _speedSliders[index].ValueChanged += value =>
                CameraSpeedChanged?.Invoke(setting, value);
        }
        foreach (OptionsToggleRowView row in _inversionRows)
            row.ToggleRequested += index =>
                CameraInversionRequested?.Invoke((CameraInversionSetting)index);
    }

    /// <summary>
    /// Shows a new action map and scrolls to its start.
    /// </summary>
    /// <param name="scope">The selected navigation button.</param>
    private void SelectScope(int scope)
    {
        if ((_scope == scope && _search.text.Length == 0) || _data.ListeningRow >= 0)
            return;
        _scope = scope;
        _search.SetTextWithoutNotify(string.Empty);
        RenderScope(true);
    }

    /// <summary>
    /// Shows the controls for the selected input context.
    /// </summary>
    /// <param name="resetScroll">Whether to move to the top.</param>
    private void RenderScope(bool resetScroll)
    {
        string query = _search.text.Trim();
        bool filtering = query.Length != 0;
        bool hasCamera = !filtering && ActiveMap == "Tactical";
        bool listening = _data.ListeningRow >= 0;
        ResetAvailabilityChanged?.Invoke(CanResetTab);
        _preset.interactable = _search.interactable = _clearSearch.interactable = !listening;
        _preset.SetValueWithoutNotify(_data.InputSettings.OriginalControls ? 1 : 0);
        _clearSearch.gameObject.SetActive(_search.text.Length > 0);
        for (int index = 0; index < _scopeButtons.Length; index++)
        {
            bool selected = !filtering && index == _scope;
            Button tab = _scopeButtons[index];
            tab.interactable = !listening;
            _indicators[index].gameObject.SetActive(selected);
            ColorBlock colors = tab.colors;
            colors.normalColor = selected
                ? new Color(0.13f, 0.23f, 0.34f)
                : new Color(0.09f, 0.12f, 0.16f);
            colors.selectedColor = colors.normalColor;
            colors.highlightedColor = new Color(0.18f, 0.29f, 0.41f);
            colors.pressedColor = new Color(0.21f, 0.36f, 0.52f);
            tab.colors = colors;
        }
        _cameraSection.gameObject.SetActive(hasCamera);
        if (hasCamera)
            RenderCamera(_data.InputSettings);

        int bindingsTop = hasCamera ? UILayout.GetSourceRect(_cameraSection).height : 0;
        int top = bindingsTop + UILayout.GetSourceRect(_bindingsHeader).height;
        UILayout.SetSourcePosition(_bindingsHeader, 0, bindingsTop);
        RectInt rowBounds = UILayout.GetSourceRect(_bindingRowTemplate);
        int rowStride = rowBounds.height + 1;
        int visibleCount = 0;
        int sectionCount = 0;
        string lastSection = string.Empty;
        for (int index = 0; index < _data.Bindings.Count; index++)
        {
            OptionsBindingRow binding = _data.Bindings[index];
            if (filtering ? !Matches(binding, query) : binding.MapName != ActiveMap)
                continue;
            string section = binding.Section;
            if (filtering)
            {
                string scope = binding.MapName switch
                {
                    "Global" => GameText.Label("General"),
                    "Tactical" => GameText.Label("Space combat"),
                    _ => GameText.Label("Strategy"),
                };
                section = string.IsNullOrEmpty(section) ? scope : $"{scope} / {section}";
            }
            if (section != lastSection)
            {
                if (sectionCount == _sections.Count)
                    _sections.Add(Instantiate(_sectionTemplate, _scrollArea.ContentRoot));
                TextMeshProUGUI heading = _sections[sectionCount++];
                heading.gameObject.SetActive(true);
                UILayout.SetTextContent(heading, section.ToUpperInvariant());
                UILayout.SetSourcePosition(heading.rectTransform, 9, top);
                top += UILayout.GetSourceRect(heading.rectTransform).height;
                lastSection = section;
            }

            if (visibleCount == _rows.Count)
                _rows.Add(CreateRow(visibleCount));
            BindingRow row = _rows[visibleCount++];
            row.Render(binding, index, index == _data.ListeningRow, _data.ListeningSecondary);
            UILayout.SetSourcePosition(row.Root, 0, top);
            top += rowStride;
        }
        for (int index = visibleCount; index < _rows.Count; index++)
            _rows[index].Root.gameObject.SetActive(false);

        for (int index = sectionCount; index < _sections.Count; index++)
            _sections[index].gameObject.SetActive(false);
        _empty.gameObject.SetActive(filtering && visibleCount == 0);
        _bindingsHeader.gameObject.SetActive(!filtering || visibleCount > 0);
        int contentHeight = visibleCount == 0 ? top : top - (rowStride - rowBounds.height);
        _scrollArea.SetContentHeight(
            contentHeight,
            rowStride,
            resetScroll,
            preserveScrollOffset: true
        );
    }

    /// <summary>
    /// Matches action names, section headings and displayed key combinations across all pages.
    /// </summary>
    /// <param name="row">The shortcut to search.</param>
    /// <param name="query">The trimmed search term.</param>
    /// <returns>Whether the row matches.</returns>
    private static bool Matches(OptionsBindingRow row, string query) =>
        row.Action.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
        || row.Section.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
        || row.Primary.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
        || row.Secondary.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>
    /// Displays the sensitivity and mouse direction values.
    /// </summary>
    /// <param name="input">The current user input settings.</param>
    private void RenderCamera(UserInputSettings input)
    {
        ShowSpeed(CameraSpeedSetting.Pan, input.TacticalPanSpeed);
        ShowSpeed(CameraSpeedSetting.Orbit, input.TacticalOrbitSpeed);
        ShowSpeed(CameraSpeedSetting.Boost, input.TacticalPanBoost);
        ShowSpeed(CameraSpeedSetting.Zoom, input.TacticalZoomSpeed);
        _inversionRows[(int)CameraInversionSetting.OrbitX].Render(input.TacticalInvertOrbitX);
        _inversionRows[(int)CameraInversionSetting.OrbitY].Render(input.TacticalInvertOrbitY);
        _inversionRows[(int)CameraInversionSetting.Zoom].Render(input.TacticalInvertZoom);
    }

    /// <summary>
    /// Synchronizes a slider and its multiplier label.
    /// </summary>
    /// <param name="setting">The camera speed control.</param>
    /// <param name="speed">The current multiplier.</param>
    private void ShowSpeed(CameraSpeedSetting setting, float speed)
    {
        bool boost = setting == CameraSpeedSetting.Boost;
        float minimum = boost ? 1f : UserInputSettings.MinimumTacticalCameraSpeed;
        float maximum = boost
            ? UserInputSettings.MaximumTacticalPanBoost
            : UserInputSettings.MaximumTacticalCameraSpeed;
        _speedSliders[(int)setting].Render(Mathf.InverseLerp(minimum, maximum, speed));
        UILayout.SetTextContent(_speedValues[(int)setting], $"{speed:0.00}\u00d7");
    }

    /// <summary>
    /// Creates and binds one complete shortcut row.
    /// </summary>
    /// <param name="index">The row's display position.</param>
    /// <returns>The instantiated shortcut row.</returns>
    private BindingRow CreateRow(int index)
    {
        RectTransform root = Instantiate(_bindingRowTemplate, _scrollArea.ContentRoot);
        root.name = $"BindingRow{index}";
        BindingRow row = new(root, index);
        row.Primary.onClick.AddListener(() => RebindRequested?.Invoke(row.Index, false));
        row.Alternate.onClick.AddListener(() => RebindRequested?.Invoke(row.Index, true));
        row.Restore.onClick.AddListener(() => BindingRestoreRequested?.Invoke(row.Index));
        return row;
    }

    private sealed class BindingRow
    {
        private readonly TextMeshProUGUI _caption;
        private readonly TextMeshProUGUI _primaryKey;
        private readonly TextMeshProUGUI _alternateKey;

        internal RectTransform Root { get; }
        internal Button Primary { get; }
        internal Button Alternate { get; }
        internal Button Restore { get; }
        internal int Index { get; private set; }

        /// <summary>
        /// Locates the controls in an instantiated shortcut row.
        /// </summary>
        /// <param name="root">The instantiated row.</param>
        /// <param name="index">The row's display position.</param>
        internal BindingRow(RectTransform root, int index)
        {
            Root = root;
            _caption = root.Find("Action").GetComponent<TextMeshProUGUI>();
            Primary = root.Find("Primary").GetComponent<Button>();
            Alternate = root.Find("Alternate").GetComponent<Button>();
            Restore = root.Find("Restore").GetComponent<Button>();
            _primaryKey = Primary.GetComponentInChildren<TextMeshProUGUI>(true);
            _alternateKey = Alternate.GetComponentInChildren<TextMeshProUGUI>(true);

            _caption.name = $"BindingAction{index}";
            Primary.name = $"BindingPrimaryBadge{index}";
            Alternate.name = $"BindingSecondaryBadge{index}";
            Restore.name = $"BindingRestore{index}";
            _primaryKey.name = $"BindingPrimaryKey{index}";
            _alternateKey.name = $"BindingSecondaryKey{index}";
            AttachTooltip(Primary, _primaryKey);
            AttachTooltip(Alternate, _alternateKey);
            SetButtonColor(Restore, _keyColor);
        }

        /// <summary>
        /// Displays the binding assigned to this row.
        /// </summary>
        /// <param name="binding">The displayed shortcut.</param>
        /// <param name="index">The binding's model position.</param>
        /// <param name="listening">Whether this row is capturing input.</param>
        /// <param name="alternateListening">Whether the alternate slot is capturing input.</param>
        internal void Render(
            OptionsBindingRow binding,
            int index,
            bool listening,
            bool alternateListening
        )
        {
            Index = index;
            Root.gameObject.SetActive(true);
            Restore.gameObject.SetActive(binding.Customized);
            UILayout.SetTextContent(_caption, binding.Action);
            ShowKey(
                Primary,
                _primaryKey,
                binding.Primary,
                binding.PrimaryEditable,
                listening && !alternateListening
            );
            ShowKey(
                Alternate,
                _alternateKey,
                binding.Secondary,
                true,
                listening && alternateListening
            );
        }

        /// <summary>
        /// Displays a binding caption or its input prompt.
        /// </summary>
        /// <param name="button">The binding button.</param>
        /// <param name="field">The caption.</param>
        /// <param name="key">The displayed binding.</param>
        /// <param name="editable">Whether the binding can be edited.</param>
        /// <param name="listening">Whether the slot is capturing input.</param>
        private static void ShowKey(
            Button button,
            TextMeshProUGUI field,
            string key,
            bool editable,
            bool listening
        )
        {
            bool unbound = string.IsNullOrEmpty(key) || key == GameText.Label("UNBOUND");
            button.interactable = editable;
            SetButtonColor(
                button,
                listening ? _listeningColor
                    : unbound ? Color.clear
                    : _keyColor
            );
            UILayout.SetTextContent(
                field,
                listening ? GameText.Label("Press key")
                    : unbound ? "+"
                    : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key.ToLowerInvariant()),
                listening || (editable && !unbound) ? _textColor : _mutedColor
            );
        }

        /// <summary>
        /// Reveals the full caption when a key name overflows.
        /// </summary>
        /// <param name="button">The hover target.</param>
        /// <param name="field">The caption to reveal.</param>
        private static void AttachTooltip(Button button, TextMeshProUGUI field)
        {
            OverflowTextTooltip tooltip = field.gameObject.AddComponent<OverflowTextTooltip>();
            tooltip.Configure(field, TextOverflowModes.Truncate);
            button.gameObject.AddComponent<OverflowTextTooltipTrigger>().Configure(tooltip);
        }

        /// <summary>
        /// Updates a key button's resting tint and pointer feedback.
        /// </summary>
        /// <param name="button">The button to style.</param>
        /// <param name="color">The resting tint.</param>
        private static void SetButtonColor(Button button, Color color)
        {
            ColorBlock colors = button.colors;
            colors.normalColor = colors.selectedColor = color;
            colors.highlightedColor = Color.Lerp(color, Color.white, 0.35f);
            colors.pressedColor = Color.Lerp(color, Color.white, 0.6f);
            button.colors = colors;
        }
    }
}
