using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents each input context's shortcuts and the camera settings used in space combat.
/// </summary>
public sealed class OptionsControlsView : MonoBehaviour
{
    private static readonly string[] _maps = { "Tactical", "Strategy", "Global" };
    private static readonly Color _textColor = new(0.875f, 0.910f, 0.941f);
    private static readonly Color _mutedColor = new(0.65f, 0.70f, 0.76f);
    private static readonly Color _keyColor = new(0.38f, 0.46f, 0.58f);
    private static readonly Color _listeningColor = new(0.373f, 0.659f, 0.925f);

    [SerializeField]
    private ScrollAreaView _scrollArea;

    [SerializeField]
    private int _maximumViewportHeight;

    [SerializeField]
    private Button[] _scopeButtons;

    [SerializeField]
    private Image[] _scopeSurfaces;

    [SerializeField]
    private RectTransform _cameraSection;

    [SerializeField]
    private RectTransform _bindingsHeader;

    [SerializeField]
    private Button _jumpToBindings;

    [SerializeField]
    private Button _jumpToCamera;

    [SerializeField]
    private NormalizedSliderView[] _speedSliders;

    [SerializeField]
    private TextMeshProUGUI[] _speedValues;

    [SerializeField]
    private OptionsToggleRowView[] _inversionRows;

    [SerializeField]
    private RectTransform _bindingRowTemplate;

    private readonly List<BindingRow> _rows = new();
    private OptionsMenuRenderData _data;
    private int _scope;
    private Sprite _idleTab;
    private Sprite _activeTab;

    private int CameraSectionHeight => UILayout.GetSourceRect(_cameraSection).height;
    internal string ActiveMap => _maps[_scope];
    internal event Action<int, bool> RebindRequested;
    internal event Action<int> BindingRestoreRequested;
    internal event Action<CameraSpeedSetting, float> CameraSpeedChanged;
    internal event Action<CameraInversionSetting> CameraInversionRequested;

    /// <summary>
    /// Refreshes the selected scope while retaining the player's place in its scroll area.
    /// </summary>
    /// <param name="data">The options and key bindings.</param>
    /// <param name="idleTab">The default navigation surface.</param>
    /// <param name="activeTab">The selected navigation surface.</param>
    /// <param name="resetScroll">Whether the page was just entered.</param>
    internal void Render(
        OptionsMenuRenderData data,
        Sprite idleTab,
        Sprite activeTab,
        bool resetScroll
    )
    {
        if (_data == null)
        {
            _scope =
                data.InTacticalCombat ? 0
                : data.HasActiveGame ? 1
                : 2;
            BindControls();
        }
        _data = data;
        _idleTab = idleTab;
        _activeTab = activeTab;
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

        _jumpToBindings.onClick.AddListener(() => _scrollArea.AlignContentTop(CameraSectionHeight));
        _jumpToCamera.onClick.AddListener(() => _scrollArea.AlignContentTop(0f));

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
        if (_scope == scope || _data.ListeningRow >= 0)
            return;
        _scope = scope;
        RenderScope(true);
    }

    /// <summary>
    /// Shows the controls for the selected input context.
    /// </summary>
    /// <param name="resetScroll">Whether to move to the top.</param>
    private void RenderScope(bool resetScroll)
    {
        bool hasCamera = ActiveMap == "Tactical";
        bool listening = _data.ListeningRow >= 0;
        for (int index = 0; index < _scopeButtons.Length; index++)
        {
            bool selected = index == _scope;
            Button tab = _scopeButtons[index];
            tab.interactable = !listening;
            _scopeSurfaces[index].gameObject.SetActive(!selected);
            tab.GetComponent<Image>().sprite = selected ? _activeTab : _idleTab;
        }
        _cameraSection.gameObject.SetActive(hasCamera);
        _jumpToCamera.gameObject.SetActive(hasCamera);
        _jumpToCamera.interactable = !listening;
        _jumpToBindings.interactable = !listening;

        if (hasCamera)
            RenderCamera(_data.InputSettings);

        int bindingsTop = hasCamera ? CameraSectionHeight : 0;
        int top = bindingsTop + UILayout.GetSourceRect(_bindingsHeader).height;
        UILayout.SetSourcePosition(_bindingsHeader, 0, bindingsTop);
        RectInt rowBounds = UILayout.GetSourceRect(_bindingRowTemplate);
        int rowStride = rowBounds.height + 3;
        int visibleCount = 0;
        for (int index = 0; index < _data.Bindings.Count; index++)
        {
            OptionsBindingRow binding = _data.Bindings[index];
            if (binding.MapName != ActiveMap)
                continue;

            if (visibleCount == _rows.Count)
                _rows.Add(CreateRow(visibleCount));
            BindingRow row = _rows[visibleCount++];
            row.Render(binding, index, index == _data.ListeningRow, _data.ListeningSecondary);
            UILayout.SetSourcePosition(row.Root, 0, top);
            top += rowStride;
        }
        for (int index = visibleCount; index < _rows.Count; index++)
            _rows[index].Root.gameObject.SetActive(false);

        int contentHeight = visibleCount == 0 ? top : top - (rowStride - rowBounds.height);
        _scrollArea.SetViewportHeight(Mathf.Min(contentHeight, _maximumViewportHeight));
        _scrollArea.SetContentHeight(contentHeight, rowStride, resetScroll);
        int bottom = UILayout.GetSourceRect((RectTransform)_scrollArea.transform).yMax;
        RectTransform page = (RectTransform)transform;
        if (!Mathf.Approximately(page.rect.height, bottom))
        {
            page.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, bottom);
            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)page.parent);
        }
    }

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
            bool unbound = string.IsNullOrEmpty(key) || key == "UNBOUND";
            button.interactable = editable;
            SetButtonColor(button, listening ? _listeningColor : _keyColor);
            UILayout.SetTextContent(
                field,
                listening ? "Press key"
                    : unbound ? "Add"
                    : key,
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
            colors.normalColor = color;
            colors.highlightedColor = Color.Lerp(color, Color.white, 0.35f);
            colors.pressedColor = Color.Lerp(color, Color.white, 0.6f);
            button.colors = colors;
        }
    }
}
