using System;
using System.Collections.Generic;
using System.IO;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Tactical.Rendering;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Rebellion.UI.SceneUI.TacticalCombat
{
    /// <summary>
    /// Identifies a player action exposed by the tactical battle HUD.
    /// </summary>
    public enum TacticalCombatControl
    {
        Pause,
        AttackFighters,
        AttackCapitalShips,
        HoldFire,
        Stop,
        Recover,
        Withdraw,
        CloseAttack,
        RangedAttack,
        LineFormation,
        SurroundFormation,
        LeftHook,
        RightHook,
        Hammer,
        Anvil,
        AttackBattleStation,
        Superlaser,
        Group,
        Continue,
        NavigationRing1,
        NavigationRing2,
        NavigationRing3,
        NavigationRing4,
        SaveCamera,
        RestoreCamera,
        FocusCamera,
        ObjectGroup1,
        ObjectGroup2,
        ObjectGroup3,
        ObjectGroup4,
        ObjectGroup5,
        ObjectGroup6,
        ObjectGroup7,
        ObjectGroup8,
        FighterGroup1,
        FighterGroup2,
        FighterGroup3,
        FighterGroup4,
        ToggleAutomation,
        CameraZoomIn,
        CameraZoomOut,
        CameraRotateLeft,
        CameraRotateRight,
        CameraTiltUp,
        CameraTiltDown,
        OpenMenu,
        CloseMenu,
        ResolveImmediately,
        OpenOptions,
        OpenOrders,
        OpenTactics,
        ConfirmPanel,
        CancelPanel,
        PreviousObject,
        NextObject,
        HighlightAlliance,
        HighlightEmpire,
        ConfirmWithdrawal,
        CancelWithdrawal,
    }

    /// <summary>
    /// Exposes authored tactical controls and viewport input without owning battle rules.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TacticalCombatView
        : MonoBehaviour,
            IPointerUpHandler,
            IPointerClickHandler,
            IScrollHandler,
            IInitializePotentialDragHandler,
            IDragHandler
    {
        [Serializable]
        public sealed class ControlBinding
        {
            public TacticalCombatControl Control;
            public TacticalCombatHudButton Button;
            public TacticalCombatHudPanel Panel;
            public string ArtworkKey;
            public bool BitmapHitTest;
            public TextMeshProUGUI Label;
            public string Tooltip;
            public RectInt SourceBounds;

            [NonSerialized]
            public Sprite Up;

            [NonSerialized]
            public Sprite Down;

            [NonSerialized]
            public Sprite Disabled;

            [NonSerialized]
            public bool Selected;

            [NonSerialized]
            public bool Occupied = true;
        }

        [Serializable]
        public sealed class PanelBinding
        {
            public TacticalCombatHudPanel Panel;
            public GameObject Root;
        }

        [SerializeField]
        private RectTransform _frame;

        [SerializeField]
        private RawImage _frameImage;

        [SerializeField]
        private RawImage _objectHeader;

        [SerializeField]
        private RawImage _fighterHeader;

        [SerializeField]
        private RawImage _panelImage;

        [SerializeField]
        private RawImage _diagram;

        [SerializeField]
        private RawImage _objectPreview;

        [SerializeField]
        private RawImage _fighterPreview;
        private TacticalCombatHudPanel _panel;

        [SerializeField]
        private TextMeshProUGUI _assignment;

        [SerializeField]
        private TextMeshProUGUI _orders;

        [SerializeField]
        private TextMeshProUGUI _tactics;

        [SerializeField]
        private TextMeshProUGUI _fighterCounts;

        [SerializeField]
        private RawImage[] _systemIcons;

        [SerializeField]
        private ScrollRect _personnel;

        [SerializeField]
        private RawImage _portraitTemplate;
        private readonly List<RawImage> _portraits = new();
        private IReadOnlyList<Texture2D> _displayedPersonnel;
        private string _singleTactics = string.Empty;
        private string _groupTactics = string.Empty;

        [SerializeField]
        private Image _hullBar;

        [SerializeField]
        private Image _shieldBar;

        [SerializeField]
        private RawImage _stationCharge;

        [SerializeField]
        private Image _stationChargeBar;

        [SerializeField]
        private PanelBinding[] _panels;
        private readonly Dictionary<string, TacticalCombatHudImage> _images = new(
            StringComparer.Ordinal
        );
        private ContentAssets _assets;
        private HoverTooltip _tooltip;

        [SerializeField]
        private RawImage _viewport;

        private RectTransform _selectionBox;
        private bool _selectingInViewport;

        [SerializeField]
        private RawImage _background;

        [SerializeField]
        private TextMeshProUGUI _status;

        [SerializeField]
        private TextMeshProUGUI _selection;

        [SerializeField]
        private TacticalCombatRenderer _battleRenderer;

        [SerializeField]
        private ControlBinding[] _controls;

        public RectTransform Viewport => _viewport.rectTransform;
        public Vector2Int PixelSize =>
            new Vector2Int(
                Mathf.RoundToInt(Viewport.rect.width * _viewport.canvas.scaleFactor),
                Mathf.RoundToInt(Viewport.rect.height * _viewport.canvas.scaleFactor)
            );
        public TacticalCombatRenderer Renderer => _battleRenderer;
        public event Action<TacticalCombatControl> ControlRequested;
        internal event Action<PointerEventData> ViewportClicked;
        internal event Action<Rect> ViewportBoxSelected;
        internal event Action<PointerEventData> ViewportScrolled;
        internal event Action<PointerEventData> ViewportDragged;
        public event Func<KeyCode, bool, bool> KeyboardRequested;

        /// <summary>
        /// Verifies authored references and subscribes each semantic control exactly once.
        /// </summary>
        private void Awake()
        {
            if (
                _viewport == null
                || _status == null
                || _selection == null
                || _personnel == null
                || _portraitTemplate == null
                || _battleRenderer == null
                || _controls == null
            )
                throw new MissingReferenceException(
                    $"{name} is missing tactical presentation references."
                );
            _tooltip = new HoverTooltip(_frame, "Tactical tooltip", 200, true);
            string[] systemTooltips =
            {
                GameText.Label("Shield Recharge"),
                GameText.Label("Weapon Recharge"),
                GameText.Label("Tractor Beam Power"),
                GameText.Label("Engines"),
                GameText.Label("Hyperspace Engines"),
            };
            for (int index = 0; index < _systemIcons.Length; index++)
                _systemIcons[index]
                    .GetComponent<HoverTooltipRegion>()
                    .Configure(
                        _tooltip,
                        systemTooltips[index],
                        new RectInt(492 + index * 27, 131, 22, 15)
                    );
            foreach (ControlBinding binding in _controls)
            {
                if (binding.Button == null)
                    throw new MissingReferenceException($"{name} has an unbound tactical control.");
                TacticalCombatControl control = binding.Control;
                binding.Button.onClick.AddListener(() => ControlRequested?.Invoke(control));
                binding.Button.HoverChanged += hovering =>
                {
                    if (hovering)
                        _tooltip.Begin(
                            () => new HoverTooltipContent(binding.Tooltip, binding.SourceBounds),
                            Time.unscaledTime
                        );
                    else
                        _tooltip.Cancel();
                };
            }
            SetPanel(TacticalCombatHudPanel.Empty);
            _stationCharge.gameObject.SetActive(false);
        }

        /// <summary>
        /// Presents loading, battle progress, or completion without changing encounter state.
        /// </summary>
        /// <param name="value">The status text, or an empty value to hide the overlay.</param>
        public void SetStatus(string value)
        {
            _status.text = value;
            _status.gameObject.SetActive(!string.IsNullOrEmpty(value));
        }

        /// <summary>
        /// Presents the selected units' current condition and orders.
        /// </summary>
        /// <param name="value">The selection text.</param>
        public void SetSelection(string value) => _selection.text = value;

        /// <summary>
        /// Routes an inspection key transition through the panel that is currently displayed.
        /// </summary>
        /// <param name="key">The key whose state changed.</param>
        /// <param name="keyDown">Whether this is a press rather than a release.</param>
        /// <param name="shiftDown">Whether Shift is down at this transition.</param>
        public void HandleInspectionKey(Key key, bool keyDown, bool shiftDown)
        {
            if (
                TacticalCombatKeyboard.TryGetPanelControl(
                    _panel,
                    key,
                    keyDown,
                    shiftDown,
                    out TacticalCombatControl control
                )
            )
                ApplyKeyboardActivation(control, keyDown);
        }

        /// <summary>
        /// Activates or releases an inspection image belonging to the currently displayed panel.
        /// </summary>
        /// <param name="control">The addressed previous or next image.</param>
        /// <param name="activate">Whether to complete a click rather than clear its pending press.</param>
        private void ApplyKeyboardActivation(TacticalCombatControl control, bool activate)
        {
            foreach (ControlBinding binding in _controls)
                if (binding.Panel == _panel && binding.Control == control)
                {
                    binding.Button.ApplyKeyboardActivation(activate);
                    return;
                }
        }

        /// <summary>
        /// Presents a native keyboard press or release on its frame-level image button.
        /// </summary>
        /// <param name="control">The addressed frame image.</param>
        /// <param name="pressed">Whether this is a key press rather than a release.</param>
        public void ApplyFrameKeyboardActivation(TacticalCombatControl control, bool pressed) =>
            GetFrameButton(control)?.ApplyKeyboardActivation(pressed);

        /// <summary>
        /// Forwards held keyboard input to its camera frame button.
        /// </summary>
        /// <param name="control">Camera frame control.</param>
        /// <param name="pressed">Whether the shortcut is currently held.</param>
        internal void SetFrameKeyboardHeld(TacticalCombatControl control, bool pressed) =>
            GetFrameButton(control)?.SetKeyboardHeld(pressed);

        /// <summary>
        /// Reads one held camera control for the current frame.
        /// </summary>
        /// <param name="elapsedSeconds">Elapsed presentation time in seconds.</param>
        /// <param name="control">Control with pending repeat input.</param>
        /// <param name="steps">Steps produced by the held control.</param>
        /// <returns>Whether a frame control produced input.</returns>
        internal bool TryConsumeCameraHold(
            float elapsedSeconds,
            out TacticalCombatControl control,
            out float steps
        )
        {
            foreach (ControlBinding binding in _controls)
            {
                if (binding.Panel != TacticalCombatHudPanel.Frame)
                    continue;
                steps = binding.Button.ConsumeHold(elapsedSeconds);
                if (steps == 0)
                    continue;
                control = binding.Control;
                return true;
            }
            control = default;
            steps = 0;
            return false;
        }

        /// <summary>
        /// Finds the button bound to a camera frame control.
        /// </summary>
        /// <param name="control">Frame control to look up.</param>
        /// <returns>The corresponding button, if bound.</returns>
        private TacticalCombatHudButton GetFrameButton(TacticalCombatControl control)
        {
            foreach (ControlBinding binding in _controls)
                if (binding.Panel == TacticalCombatHudPanel.Frame && binding.Control == control)
                    return binding.Button;
            return null;
        }

        /// <summary>
        /// Clears the two category strips before a new direct category activation.
        /// </summary>
        public void ClearCategoryKeyboardState()
        {
            foreach (ControlBinding binding in _controls)
                if (
                    binding.Control
                    is >= TacticalCombatControl.ObjectGroup1
                        and <= TacticalCombatControl.ObjectGroup8
                        or >= TacticalCombatControl.FighterGroup1
                        and <= TacticalCombatControl.FighterGroup4
                )
                {
                    binding.Button.ClearKeyboardArtwork();
                    binding.Selected = false;
                    if (_assets != null)
                        SetButtonState(binding);
                }
        }

        /// <summary>
        /// Admits native frame and direct-command keys, including repeated key-down events, while the controller owns them.
        /// </summary>
        /// <param name="key">The native GUI event.</param>
        /// <returns>Whether the battle consumed the keyboard transition.</returns>
        public bool HandleKeyboardEvent(Event key)
        {
            if (
                !isActiveAndEnabled
                || key?.alt != false
                || key.type is not EventType.KeyDown and not EventType.KeyUp
            )
                return false;
            bool camera = TacticalCombatKeyboard.TryGetCameraControl(key.keyCode, out _);
            bool category =
                key.type == EventType.KeyDown
                && TacticalCombatKeyboard.TryGetCameraCategory(key.keyCode, out _);
            bool direct =
                key.keyCode is KeyCode.Space or KeyCode.Tab or KeyCode.Escape
                || TacticalCombatKeyboard.TryGetObjectCategoryControl(key.keyCode, out _);
            if (
                (!camera && !category && !direct)
                || KeyboardRequested?.Invoke(key.keyCode, key.type == EventType.KeyDown) != true
            )
                return false;
            key.Use();
            return true;
        }

        /// <summary>
        /// Forwards native battle keyboard events without synthesizing operating-system repeat intervals.
        /// </summary>
        private void OnGUI() => HandleKeyboardEvent(Event.current);

        /// <summary>
        /// Enables one semantic control according to the controller's live encounter assessment.
        /// </summary>
        /// <param name="control">The authored control.</param>
        /// <param name="enabled">Whether the action is available.</param>
        public void SetControlEnabled(TacticalCombatControl control, bool enabled)
        {
            foreach (ControlBinding binding in _controls)
                if (binding.Control == control)
                    binding.Button.interactable = enabled;
        }

        /// <summary>
        /// Resolves the frame and image-button states through the selected content pack.
        /// </summary>
        /// <param name="neutral">The shared space combat artwork.</param>
        /// <param name="faction">The player's image overrides.</param>
        /// <param name="assets">The content owner retaining the loaded textures and sprites.</param>
        public void PrepareArtwork(FactionTheme neutral, FactionTheme faction, ContentAssets assets)
        {
            _assets = assets ?? throw new ArgumentNullException(nameof(assets));
            _images.Clear();
            AddImages(neutral.SpaceCombat?.Hud);
            AddImages(faction.SpaceCombat?.Hud);
            _frameImage.texture = Texture("frame");
            _frameImage.enabled = true;
            _objectHeader.enabled = true;
            _fighterHeader.enabled = true;
            _panelImage.enabled = true;
            _stationCharge.enabled = true;
            _objectHeader.texture = Texture("object-header");
            _fighterHeader.texture = Texture("fighter-header");
            _stationCharge.texture = Texture("station-charge");
            var scrollbar = (TacticalPersonnelScrollbar)_personnel.horizontalScrollbar;
            if (_images.ContainsKey("personnel-grip"))
                scrollbar.SetArtwork(
                    Sprite("personnel-left-up"),
                    Sprite("personnel-left-down"),
                    Sprite("personnel-right-up"),
                    Sprite("personnel-right-down"),
                    Sprite("personnel-grip", new Vector4(5, 0, 5, 0))
                );
            else
                scrollbar.UsePlainTrack();
            foreach (ControlBinding binding in _controls)
            {
                binding.Up = Sprite(binding.ArtworkKey + "-up");
                if (binding.BitmapHitTest)
                    binding.Button.SetHitMask(
                        _assets.GetReadableTexture(ImagePath(binding.ArtworkKey + "-up"))
                            ?? throw new InvalidDataException(
                                $"Tactical control mask '{binding.ArtworkKey}' could not be loaded."
                            )
                    );
                binding.Down = Sprite(binding.ArtworkKey + "-down");
                binding.Disabled = Sprite(binding.ArtworkKey + "-disabled");
                binding.Button.transition = Selectable.Transition.SpriteSwap;
                SetButtonState(binding);
            }
            SetStatus(string.Empty);
            SetPanel(TacticalCombatHudPanel.Empty);
        }

        /// <summary>
        /// Displays one right-panel context while preserving its fixed source-space bounds.
        /// </summary>
        /// <param name="panel">The selected inspection, editor, or command panel.</param>
        public void SetPanel(TacticalCombatHudPanel panel)
        {
            if (_panel == panel && _panelImage.texture != null)
                return;
            _panel = panel;
            _objectPreview.gameObject.SetActive(
                panel is TacticalCombatHudPanel.SingleObject or TacticalCombatHudPanel.ObjectGroup
            );
            _fighterPreview.gameObject.SetActive(
                panel == TacticalCombatHudPanel.FighterGroup && _fighterPreview.texture != null
            );
            foreach (PanelBinding binding in _panels)
                binding.Root.SetActive(binding.Panel == panel);
            bool inspection =
                panel
                is TacticalCombatHudPanel.SingleObject
                    or TacticalCombatHudPanel.ObjectGroup
                    or TacticalCombatHudPanel.FighterGroup;
            _selection.gameObject.SetActive(inspection);
            UILayout.SetSourceRect(
                _selection.rectTransform,
                26,
                panel == TacticalCombatHudPanel.FighterGroup ? 9 : 7,
                97,
                panel == TacticalCombatHudPanel.ObjectGroup ? 13 : 9
            );
            _selection.alignment =
                panel == TacticalCombatHudPanel.FighterGroup
                    ? TextAlignmentOptions.Top
                    : TextAlignmentOptions.TopLeft;
            bool capital =
                panel is TacticalCombatHudPanel.SingleObject or TacticalCombatHudPanel.ObjectGroup;
            _assignment.gameObject.SetActive(capital);
            _personnel.gameObject.SetActive(capital);
            if (!capital)
                _displayedPersonnel = null;
            _orders.gameObject.SetActive(inspection);
            _tactics.gameObject.SetActive(inspection);
            _fighterCounts.gameObject.SetActive(panel == TacticalCombatHudPanel.FighterGroup);
            foreach (RawImage icon in _systemIcons)
                icon.gameObject.SetActive(capital);
            bool fighter = panel == TacticalCombatHudPanel.FighterGroup;
            UILayout.SetSourceRect(
                _orders.rectTransform,
                fighter ? 20 : 15,
                fighter ? 20 : 182,
                fighter ? 102 : 121,
                panel == TacticalCombatHudPanel.ObjectGroup ? 13 : 9
            );
            UILayout.SetSourceRect(
                _tactics.rectTransform,
                fighter ? 20 : 15,
                fighter ? 31 : 193,
                fighter ? 102 : 121,
                9
            );
            _hullBar.transform.parent.gameObject.SetActive(capital);
            _shieldBar.transform.parent.gameObject.SetActive(capital);
            if (_assets == null)
                return;
            string key = panel switch
            {
                TacticalCombatHudPanel.SingleObject => "single-panel",
                TacticalCombatHudPanel.ObjectGroup => "object-panel",
                TacticalCombatHudPanel.FighterGroup => "fighter-panel",
                TacticalCombatHudPanel.Orders => "orders-panel",
                TacticalCombatHudPanel.Tactics => "tactics-panel",
                TacticalCombatHudPanel.Commands => "commands-panel",
                TacticalCombatHudPanel.WithdrawalConfirmation => "withdrawal-panel",
                _ => "empty-panel",
            };
            _panelImage.texture = Texture(key);
            _diagram.gameObject.SetActive(false);
        }

        /// <summary>
        /// Presents the addressed order or maneuver illustration inside the active editor.
        /// </summary>
        /// <param name="key">The semantic illustration key, or null to leave the panel's backing visible.</param>
        public void SetDiagram(string key)
        {
            _diagram.gameObject.SetActive(key != null);
            if (key != null)
            {
                _diagram.enabled = true;
                _diagram.texture = Texture(key);
            }
        }

        /// <summary>
        /// Presents the addressed participant's image, status rows, system levels, and current pools.
        /// </summary>
        /// <param name="unit">The inspected participant.</param>
        /// <param name="data">The formatted update from the encounter's inspection owner.</param>
        public void SetInspection(CombatUnit unit, TacticalCombatInspectionData data)
        {
            _selection.text = data.Name;
            _assignment.text = data.Assignment;
            SetPersonnel(data.Personnel);
            _orders.text = data.Orders;
            if (_panel == TacticalCombatHudPanel.ObjectGroup)
            {
                if (data.Tactics != null)
                    _groupTactics = data.Tactics;
                _tactics.text = _groupTactics;
            }
            else
            {
                if (data.Tactics != null)
                    _singleTactics = data.Tactics;
                _tactics.text = _singleTactics;
            }
            if (_assets != null)
            {
                SetPreview(
                    _objectPreview,
                    TacticalCombatHudLayout.ObjectPreview,
                    "unit-preview-",
                    data.PreviewTypeID
                );
                SetSystemIcon(0, "shield", data.Shields);
                SetSystemIcon(1, "weapon", data.Weapons);
                SetSystemIcon(2, "tractor", data.Tractor);
                SetSystemIcon(3, "engine", data.Movement);
                SetSystemIcon(4, "hyperdrive", data.Hyperdrive);
            }
            SetInspectionGauge(_hullBar, unit.HullFraction);
            SetInspectionGauge(_shieldBar, unit.GetShieldFraction());
        }

        /// <summary>
        /// Reuses portrait slots and preserves the scroll position while the same ship is inspected.
        /// </summary>
        /// <param name="personnel">The selected ship's personnel in display order.</param>
        private void SetPersonnel(IReadOnlyList<Texture2D> personnel)
        {
            if (ReferenceEquals(_displayedPersonnel, personnel))
                return;

            ((TacticalPersonnelScrollbar)_personnel.horizontalScrollbar).CancelPress();
            RectInt slot = UILayout.GetSourceRect(_portraitTemplate.rectTransform);
            while (_portraits.Count < personnel.Count)
                _portraits.Add(Instantiate(_portraitTemplate, _personnel.content));
            for (int index = 0; index < _portraits.Count; index++)
            {
                Texture2D texture = index < personnel.Count ? personnel[index] : null;
                slot.x = index * slot.width;
                UILayout.SetCroppedImage(
                    _portraits[index],
                    texture,
                    _assets?.GetTextureContentBounds(texture) ?? default,
                    slot
                );
            }
            _personnel.content.SetSizeWithCurrentAnchors(
                RectTransform.Axis.Horizontal,
                personnel.Count * slot.width
            );
            _personnel.content.anchoredPosition = Vector2.zero;
            _displayedPersonnel = personnel;
        }

        /// <summary>
        /// Paints the original whole-percent gauge through the last filled source pixel.
        /// </summary>
        /// <param name="fill">The blue portion of the gauge.</param>
        /// <param name="fraction">The current fraction of hull or shield strength.</param>
        private static void SetInspectionGauge(Image fill, double fraction)
        {
            RectTransform rect = fill.rectTransform;
            int width = (int)((RectTransform)rect.parent).rect.width;
            int percent = fraction > 0 ? (int)Math.Min(fraction * 100, 100) : 0;
            int filled = percent == 0 ? 0 : Math.Min(width, width * percent / 100 + 1);
            rect.anchorMax = new Vector2(width > 0 ? (float)filled / width : 0, 1);
        }

        /// <summary>
        /// Displays the fighter category's title, routing, tactics, and requested and applied counts.
        /// </summary>
        /// <param name="data">The current category details, including optional retained preview and count updates.</param>
        public void SetFighterInspection(TacticalCombatInspectionData data)
        {
            _selection.text = data.Name;
            _orders.text = data.Orders;
            _tactics.text = data.Tactics;
            if (data.FighterCounts != null)
                _fighterCounts.text = data.FighterCounts;
            if (data.PreviewTypeID != null && _assets != null)
                SetPreview(
                    _fighterPreview,
                    TacticalCombatHudLayout.FighterPreview,
                    "fighter-preview-",
                    data.PreviewTypeID
                );
        }

        /// <summary>
        /// Resolves one system's current five-state image through the retained content owner.
        /// </summary>
        /// <param name="index">The fixed system slot.</param>
        /// <param name="key">The semantic system image prefix.</param>
        /// <param name="level">The current image level from zero through four.</param>
        private void SetSystemIcon(int index, string key, int level)
        {
            _systemIcons[index].enabled = true;
            _systemIcons[index].texture = Texture("status-" + key + "-" + level);
        }

        /// <summary>
        /// Updates the owning faction's battle-station charge header and its target control.
        /// </summary>
        /// <param name="visible">Whether this encounter owns the charge header.</param>
        /// <param name="charge">The current charge percentage.</param>
        public void SetStationCharge(bool visible, float charge)
        {
            _stationCharge.gameObject.SetActive(visible);
            _stationChargeBar.rectTransform.anchorMax = new Vector2(
                Mathf.Clamp01(charge * 0.01f),
                1
            );
            foreach (ControlBinding binding in _controls)
                if (binding.Control == TacticalCombatControl.Superlaser)
                    binding.Button.gameObject.SetActive(visible);
        }

        /// <summary>
        /// Projects persistent selection independently of transient pointer-press state.
        /// </summary>
        /// <param name="control">The semantic control.</param>
        /// <param name="selected">Whether the control is selected.</param>
        /// <param name="occupied">Whether an object-category slot has an assigned group.</param>
        public void SetControlSelected(
            TacticalCombatControl control,
            bool selected,
            bool occupied = true
        )
        {
            foreach (ControlBinding binding in _controls)
                if (binding.Control == control)
                {
                    binding.Selected = selected;
                    binding.Occupied = occupied;
                    if (_assets != null)
                        SetButtonState(binding);
                }
        }

        /// <summary>
        /// Assigns one control's normal, selected, pressed, and disabled sprites.
        /// </summary>
        /// <param name="binding">The authored control.</param>
        private static void SetButtonState(ControlBinding binding)
        {
            bool empty = binding.ArtworkKey == "object-slot" && !binding.Occupied;
            Sprite normal =
                empty ? binding.Disabled
                : binding.Selected ? binding.Down
                : binding.Up;
            if (binding.Label != null)
            {
                binding.Label.gameObject.SetActive(!empty);
                binding.Label.color = binding.Selected ? Color.white : Color.black;
            }
            binding.Button.targetGraphic.enabled = true;
            ((Image)binding.Button.targetGraphic).sprite = normal;
            binding.Button.spriteState = new SpriteState
            {
                highlightedSprite = normal,
                selectedSprite = normal,
                pressedSprite = empty ? binding.Disabled : binding.Down,
                disabledSprite = binding.Disabled,
            };
        }

        /// <summary>
        /// Registers semantic image addresses, allowing the faction to override common artwork.
        /// </summary>
        /// <param name="images">The authored image records.</param>
        private void AddImages(IEnumerable<TacticalCombatHudImage> images)
        {
            if (images == null)
                return;
            foreach (TacticalCombatHudImage image in images)
                _images[image.Key] = image;
        }

        /// <summary>
        /// Looks up the fighter count label in the HUD artwork.
        /// </summary>
        /// <param name="typeID">The fighter type being displayed.</param>
        /// <returns>The authored label, when present.</returns>
        internal string GetFighterLabel(string typeID) =>
            _images.TryGetValue("fighter-preview-" + typeID, out TacticalCombatHudImage image)
                ? GameText.Label(image.Label)
                : null;

        /// <summary>
        /// Fits the unit portrait or panel fallback between the inspection panel's text rows.
        /// </summary>
        /// <param name="preview">The ship or fighter image to update.</param>
        /// <param name="slot">The available area in panel coordinates.</param>
        /// <param name="prefix">The panel-specific artwork key prefix.</param>
        /// <param name="typeID">The selected unit type.</param>
        private void SetPreview(RawImage preview, RectInt slot, string prefix, string typeID)
        {
            if (!_images.TryGetValue(prefix + typeID, out TacticalCombatHudImage image))
                _images.TryGetValue(prefix + "default", out image);
            Texture2D texture = image == null ? null : _assets.GetSmoothTexture(image.Path);
            UILayout.SetCroppedImage(
                preview,
                texture,
                _assets.GetTextureContentBounds(texture),
                slot
            );
        }

        /// <summary>
        /// Resolves a required authored image address with an actionable content error.
        /// </summary>
        /// <param name="key">The semantic image key.</param>
        /// <returns>The required content address.</returns>
        private string ImagePath(string key) =>
            _images.TryGetValue(key, out TacticalCombatHudImage image)
                ? image.Path
                : throw new InvalidDataException(
                    $"Tactical combat HUD image '{key}' is not configured."
                );

        /// <summary>
        /// Resolves a required texture through the active content owner.
        /// </summary>
        /// <param name="key">The semantic image key.</param>
        /// <returns>The retained texture.</returns>
        private Texture2D Texture(string key) =>
            _assets.GetTexture(ImagePath(key))
            ?? throw new InvalidDataException(
                $"Tactical combat HUD image '{key}' could not be loaded."
            );

        /// <summary>
        /// Resolves a required sprite through the active content owner.
        /// </summary>
        /// <param name="key">The semantic image key.</param>
        /// <param name="border">The edges to keep fixed when resizing a sliced sprite.</param>
        /// <returns>The retained image sprite.</returns>
        private Sprite Sprite(string key, Vector4 border = default) =>
            _assets.GetSprite(ImagePath(key), border)
            ?? throw new InvalidDataException(
                $"Tactical combat HUD image '{key}' could not be loaded."
            );

        /// <summary>
        /// Advances the shared tooltip using unscaled presentation time.
        /// </summary>
        private void Update() => _tooltip?.Advance(Time.unscaledTime);

        /// <summary>
        /// Releases the view-owned shared tooltip hierarchy.
        /// </summary>
        private void OnDestroy() => _tooltip?.Destroy();

        /// <summary>
        /// Assigns the camera's owned render target to the authored viewport.
        /// </summary>
        /// <param name="texture">The current render target.</param>
        public void SetViewportTexture(RenderTexture texture)
        {
            _viewport.texture = texture;
            _viewport.color = texture != null ? Color.white : Color.clear;
        }

        /// <summary>
        /// Displays the addressed starfield behind the transparent battle camera.
        /// </summary>
        /// <param name="texture">The selected pack's starfield.</param>
        public void SetBackgroundTexture(Texture2D texture)
        {
            _background.texture = texture;
            _background.color = texture != null ? Color.white : Color.black;
        }

        /// <summary>
        /// Converts a screen position to normalized viewport coordinates.
        /// </summary>
        /// <param name="position">Screen position of the pointer.</param>
        /// <param name="eventCamera">Camera associated with the pointer event.</param>
        /// <returns>The point relative to the viewport rectangle.</returns>
        internal Vector2 GetViewportPoint(Vector2 position, Camera eventCamera)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                Viewport,
                position,
                eventCamera,
                out Vector2 local
            );
            Rect rect = Viewport.rect;
            return (local - rect.min) / rect.size;
        }

        /// <summary>
        /// Completes a left-button selection when the viewport press is released.
        /// </summary>
        /// <param name="eventData">Pointer release event.</param>
        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            // The input module clears click eligibility before releasing a canceled press.
            bool complete = _selectingInViewport && eventData.eligibleForClick;
            CancelViewportSelection();
            if (!complete)
                return;

            if (IsDrag(eventData))
                ViewportBoxSelected?.Invoke(GetSelectionBounds(eventData));
            else if (eventData.pointerCurrentRaycast.gameObject == _viewport.gameObject)
                ViewportClicked?.Invoke(eventData);
        }

        /// <summary>
        /// Routes a right click originating and ending in the combat viewport.
        /// </summary>
        /// <param name="eventData">Pointer click event.</param>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (
                eventData.button != PointerEventData.InputButton.Right
                || eventData.pointerPressRaycast.gameObject != _viewport.gameObject
                || eventData.pointerCurrentRaycast.gameObject != _viewport.gameObject
                || IsDrag(eventData)
            )
                return;

            ViewportClicked?.Invoke(eventData);
        }

        /// <summary>
        /// Routes wheel input over the combat viewport.
        /// </summary>
        /// <param name="eventData">Pointer scroll event.</param>
        public void OnScroll(PointerEventData eventData)
        {
            if (eventData.pointerCurrentRaycast.gameObject == _viewport.gameObject)
                ViewportScrolled?.Invoke(eventData);
        }

        /// <summary>
        /// Starts selection tracking for a left press originating in the viewport.
        /// </summary>
        /// <param name="eventData">Pointer data at the start of the gesture.</param>
        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            bool viewportPress = eventData.pointerPressRaycast.gameObject == _viewport.gameObject;
            if (
                !viewportPress
                || (
                    eventData.button == PointerEventData.InputButton.Middle
                    && Mouse.current is Mouse mouse
                    && UIInputFocus.WasConsumed(mouse.middleButton)
                )
            )
                eventData.pointerDrag = null;
            if (eventData.button == PointerEventData.InputButton.Left)
                _selectingInViewport = viewportPress;
        }

        /// <summary>
        /// Forwards drags originating in the viewport.
        /// </summary>
        /// <param name="eventData">Pointer drag event.</param>
        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerPressRaycast.gameObject == _viewport.gameObject)
                ViewportDragged?.Invoke(eventData);
        }

        /// <summary>
        /// Draws the active selection rectangle over the viewport.
        /// </summary>
        /// <param name="eventData">Pointer data for the current drag.</param>
        internal void ShowSelectionBox(PointerEventData eventData)
        {
            if (!_selectingInViewport)
                return;
            if (_selectionBox == null)
            {
                Image fill = new GameObject("Selection Box", typeof(Image)).GetComponent<Image>();
                _selectionBox = fill.rectTransform;
                _selectionBox.SetParent(Viewport, false);
                _selectionBox.sizeDelta = Vector2.zero;
                fill.raycastTarget = false;
                fill.color = new Color(0.3f, 0.8f, 1f, 0.12f);
                AddSelectionEdge(Vector2.zero, Vector2.right, new Vector2(0, 1.5f));
                AddSelectionEdge(Vector2.up, Vector2.one, new Vector2(0, 1.5f));
                AddSelectionEdge(Vector2.zero, Vector2.up, new Vector2(1.5f, 0));
                AddSelectionEdge(Vector2.right, Vector2.one, new Vector2(1.5f, 0));
            }

            Rect bounds = GetSelectionBounds(eventData);
            _selectionBox.anchorMin = bounds.min;
            _selectionBox.anchorMax = bounds.max;
            _selectionBox.anchoredPosition = Vector2.zero;
            _selectionBox.gameObject.SetActive(true);
        }

        /// <summary>
        /// Clears the active selection gesture and hides its rectangle.
        /// </summary>
        internal void CancelViewportSelection()
        {
            _selectingInViewport = false;
            if (_selectionBox != null)
                _selectionBox.gameObject.SetActive(false);
        }

        /// <summary>
        /// Clears the selection gesture when the Unity view is disabled.
        /// </summary>
        private void OnDisable() => CancelViewportSelection();

        /// <summary>
        /// Adds one stretched border to the selection rectangle.
        /// </summary>
        /// <param name="min">Minimum normalized anchor.</param>
        /// <param name="max">Maximum normalized anchor.</param>
        /// <param name="size">Border size adjustment.</param>
        private void AddSelectionEdge(Vector2 min, Vector2 max, Vector2 size)
        {
            Image edge = new GameObject("Border", typeof(Image)).GetComponent<Image>();
            RectTransform rect = edge.rectTransform;
            rect.SetParent(_selectionBox, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.pivot = min;
            rect.sizeDelta = size;
            rect.anchoredPosition = Vector2.zero;
            edge.color = new Color(0.4f, 0.85f, 1f, 0.9f);
            edge.raycastTarget = false;
        }

        /// <summary>
        /// Clips the current drag rectangle to the viewport.
        /// </summary>
        /// <param name="eventData">Pointer data carrying the press and current positions.</param>
        /// <returns>The rectangle in normalized viewport coordinates.</returns>
        private Rect GetSelectionBounds(PointerEventData eventData)
        {
            Camera camera = eventData.pressEventCamera;
            Vector2 start = GetViewportPoint(eventData.pressPosition, camera);
            Vector2 end = GetViewportPoint(eventData.position, camera);
            return Rect.MinMaxRect(
                Mathf.Clamp01(Mathf.Min(start.x, end.x)),
                Mathf.Clamp01(Mathf.Min(start.y, end.y)),
                Mathf.Clamp01(Mathf.Max(start.x, end.x)),
                Mathf.Clamp01(Mathf.Max(start.y, end.y))
            );
        }

        /// <summary>
        /// Checks if the gesture exceeded the event system's drag threshold.
        /// </summary>
        /// <param name="eventData">Pointer data for the gesture.</param>
        /// <returns>Whether the gesture qualifies as a drag.</returns>
        private static bool IsDrag(PointerEventData eventData)
        {
            // The final position change can arrive in the same sample as the release.
            float threshold = EventSystem.current?.pixelDragThreshold ?? 10;
            float distanceSquared = (eventData.position - eventData.pressPosition).sqrMagnitude;
            return eventData.dragging
                || distanceSquared > 0 && distanceSquared >= threshold * threshold;
        }
    }
}
