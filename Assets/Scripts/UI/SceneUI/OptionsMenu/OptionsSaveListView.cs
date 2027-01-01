using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Displays and edits the save list in the Options menu.
/// </summary>
public sealed class OptionsSaveListView : MonoBehaviour, IContentInitializable
{
    private const float _renameTextBaselineOffset = -2f;

    private static readonly Color _accentColor = new Color(0.373f, 0.659f, 0.925f);
    private static readonly Color _metaColor = new Color(0.573f, 0.635f, 0.706f);
    private static readonly Color _textColor = new Color(0.875f, 0.910f, 0.941f);

    [SerializeField]
    private Button _saveButton;

    [SerializeField]
    private Button _loadButton;

    [SerializeField]
    private TMP_Text _heading;

    [SerializeField]
    private RawImage _saveDisabledImage;

    [SerializeField]
    private RawImage _loadDisabledImage;

    [SerializeField]
    private ScrollAreaView _scrollArea;

    [SerializeField]
    private Image _rowTemplate;

    [SerializeField]
    private RawImage _iconTemplate;

    [SerializeField]
    private TextMeshProUGUI _nameTemplate;

    [SerializeField]
    private TextMeshProUGUI _metaTemplate;

    [SerializeField]
    private Button _deleteTemplate;

    [SerializeField]
    private TMP_InputField _renameField;

    [SerializeField]
    private Sprite _rowIdleSprite;

    [SerializeField]
    private string _rowIdleSpriteAddress;

    [SerializeField]
    private Sprite _rowActiveSprite;

    [SerializeField]
    private string _rowActiveSpriteAddress;

    private readonly List<Image> _rowImages = new List<Image>();
    private readonly List<RawImage> _iconImages = new List<RawImage>();
    private readonly List<TextMeshProUGUI> _nameFields = new List<TextMeshProUGUI>();
    private readonly List<TextMeshProUGUI> _metaFields = new List<TextMeshProUGUI>();
    private readonly List<TextMeshProUGUI> _dateFields = new List<TextMeshProUGUI>();
    private readonly List<Button> _deleteButtons = new List<Button>();
    private readonly Dictionary<Button, float> _lastClickTimes = new Dictionary<Button, float>();
    private readonly List<int> _rowTops = new List<int>();
    private readonly List<OptionsSaveSlot> _slots = new List<OptionsSaveSlot>();

    private int _rowWidth;
    private int _rowHeight;
    private int _renameRow = -1;
    private bool _suppressRenameCommit;
    private bool _pendingRenameFocus;
    private bool _loadOnly;

    [SerializeField]
    private bool _showToolbar = true;
    private bool _canSaveGame;
    private bool _canLoadGame;
    private bool _existingSaveSelected;
    private bool _controlsBound;

    /// <summary>
    /// Raised when the Save command is requested.
    /// </summary>
    public event Action SaveRequested;

    /// <summary>
    /// Raised when the Load command is requested.
    /// </summary>
    public event Action LoadRequested;

    /// <summary>
    /// Raised when a save row is selected.
    /// </summary>
    public event Action<int> SlotSelected;

    /// <summary>
    /// Raised when a save name edit completes.
    /// </summary>
    public event Action<int, string, bool> SlotRenamed;

    /// <summary>
    /// Raised when a save row requests deletion.
    /// </summary>
    public event Action<int> SlotDeleteRequested;

    /// <summary>
    /// Raised when save-name text editing starts or stops.
    /// </summary>
    public event Action<bool> RenameEditingChanged;

    /// <summary>
    /// Loads content-backed row sprites.
    /// </summary>
    /// <param name="contentAssets">The active content asset source.</param>
    public void InitializeContent(IContentAssetSource contentAssets)
    {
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
    /// Verifies authored references and binds semantic control events.
    /// </summary>
    private void Awake()
    {
        BindControls();
    }

    /// <summary>
    /// Initializes authored controls once, including when an inactive clone is rendered first.
    /// </summary>
    private void BindControls()
    {
        if (_controlsBound)
            return;

        VerifyReferences();
        AlignRenameInput();
        _saveButton.onClick.AddListener(HandleSaveRequested);
        _loadButton.onClick.AddListener(HandleLoadRequested);
        _renameField.onValueChanged.AddListener(HandleRenameValueChanged);
        _renameField.onSubmit.AddListener(HandleRenameSubmitted);
        _controlsBound = true;
    }

    /// <summary>
    /// Applies deferred text-field focus after the layout pass.
    /// </summary>
    private void Update()
    {
        UpdateFocus();
    }

    /// <summary>
    /// Removes listeners installed by this view.
    /// </summary>
    private void OnDestroy()
    {
        if (!_controlsBound)
            return;

        _saveButton.onClick.RemoveListener(HandleSaveRequested);
        _loadButton.onClick.RemoveListener(HandleLoadRequested);
        _renameField.onValueChanged.RemoveListener(HandleRenameValueChanged);
        _renameField.onSubmit.RemoveListener(HandleRenameSubmitted);
    }

    /// <summary>
    /// Renders the current save slots, selection, and available save actions.
    /// </summary>
    /// <param name="data">The current Options menu render state.</param>
    /// <param name="resetScroll">Whether to show the top of the rebuilt list.</param>
    public void Render(OptionsMenuRenderData data, bool resetScroll)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        Render(data.SaveSlots, data.SelectedSlot, data.CanSave, resetScroll, data.CanLoad);
    }

    /// <summary>
    /// Renders reusable save-list rows for a host-specific collection.
    /// </summary>
    /// <param name="slots">The rows to display.</param>
    /// <param name="selected">The selected row index, or -1.</param>
    /// <param name="canSaveState">Whether the host can save its current state.</param>
    /// <param name="resetScroll">Whether to show the top of the rebuilt list.</param>
    /// <param name="canLoadState">Whether the host permits loading saved games.</param>
    public void Render(
        IReadOnlyList<OptionsSaveSlot> slots,
        int selected,
        bool canSaveState,
        bool resetScroll,
        bool canLoadState = true
    )
    {
        BindControls();
        slots ??= Array.Empty<OptionsSaveSlot>();
        bool existingSelected =
            selected >= 0 && selected < slots.Count && !slots[selected].IsCreateNew;
        _canSaveGame = canSaveState;
        _canLoadGame = canLoadState;
        _existingSaveSelected = existingSelected;
        bool canSave = CanSaveCurrentEntry();
        bool canLoad = canLoadState && existingSelected;
        _saveButton.interactable = canSave;
        _loadButton.interactable = canLoad;
        SetButtonDisabledVisual(_saveButton, _saveDisabledImage, canSave);
        SetButtonDisabledVisual(_loadButton, _loadDisabledImage, canLoad);
        if (_loadOnly)
        {
            _saveButton.gameObject.SetActive(false);
            _saveDisabledImage.gameObject.SetActive(false);
        }

        if (!_showToolbar)
        {
            _heading.gameObject.SetActive(false);
            _saveButton.gameObject.SetActive(false);
            _loadButton.gameObject.SetActive(false);
            _saveDisabledImage.gameObject.SetActive(false);
            _loadDisabledImage.gameObject.SetActive(false);
        }
        RectInt rowRect = UILayout.GetSourceRect(_rowTemplate.rectTransform);
        RectInt iconRect = UILayout.GetSourceRect(_iconTemplate.rectTransform);
        RectInt nameRect = UILayout.GetSourceRect(_nameTemplate.rectTransform);
        RectInt metaRect = UILayout.GetSourceRect(_metaTemplate.rectTransform);
        _rowWidth = rowRect.width;
        _rowHeight = rowRect.height;
        _slots.Clear();
        _rowTops.Clear();
        const int gap = 6;
        int contentHeight = 0;
        for (int index = 0; index < slots.Count; index++)
        {
            OptionsSaveSlot slot = slots[index];
            int top = contentHeight;
            _slots.Add(slot);
            _rowTops.Add(top);

            Image row = GetRow(index);
            UILayout.SetSourceRect(
                row.rectTransform,
                rowRect.x,
                top,
                rowRect.width,
                rowRect.height
            );
            row.sprite = index == selected ? _rowActiveSprite : _rowIdleSprite;
            row.color = Color.white;
            if (row.TryGetComponent(out Button rowButton))
                rowButton.interactable = canSaveState || canLoadState;

            RawImage icon = GetIcon(index);
            icon.texture = slot.FactionIcon;
            icon.enabled = !slot.IsCreateNew && slot.FactionIcon != null;
            RectInt fittedIcon = FitPreservingAspect(slot.FactionIcon, iconRect);
            UILayout.SetSourceRect(
                icon.rectTransform,
                fittedIcon.x,
                top + fittedIcon.y,
                fittedIcon.width,
                fittedIcon.height
            );

            TextMeshProUGUI name = GetField(_nameFields, _nameTemplate, "SlotName", index);
            RectInt renderedNameRect = slot.IsCreateNew
                ? new RectInt(0, top, rowRect.width, rowRect.height)
                : new RectInt(
                    nameRect.x,
                    top + nameRect.y,
                    rowRect.width - nameRect.x - 32,
                    nameRect.height
                );
            UILayout.SetTemplateText(
                name,
                _nameTemplate,
                slot.Name,
                slot.IsCreateNew ? _accentColor : _textColor,
                renderedNameRect
            );
            if (slot.IsCreateNew)
                name.alignment = TextAlignmentOptions.Midline;

            string turn = slot.Turn.HasValue
                ? GameText.Format("Options.Turn", $"Turn {slot.Turn.Value}")
                : string.Empty;
            string metadata =
                string.IsNullOrEmpty(slot.Difficulty) ? turn
                : string.IsNullOrEmpty(turn) ? slot.Difficulty
                : $"{slot.Difficulty} • {turn}";
            int availableMetadataWidth = rowRect.width - metaRect.x - 32;
            int metadataWidth = Mathf.RoundToInt(availableMetadataWidth * 0.58f);
            TextMeshProUGUI metadataField = GetField(
                _metaFields,
                _metaTemplate,
                "SlotMetadata",
                index
            );
            UILayout.SetTemplateText(
                metadataField,
                _metaTemplate,
                slot.IsCreateNew ? string.Empty : metadata,
                _metaColor,
                new RectInt(metaRect.x, top + metaRect.y, metadataWidth, metaRect.height)
            );
            metadataField.fontStyle = FontStyles.Bold;
            TextMeshProUGUI date = GetField(_dateFields, _metaTemplate, "SlotDate", index);
            UILayout.SetTemplateText(
                date,
                _metaTemplate,
                slot.IsCreateNew ? string.Empty : slot.Date,
                _metaColor,
                new RectInt(
                    metaRect.x + metadataWidth,
                    top + metaRect.y,
                    availableMetadataWidth - metadataWidth,
                    metaRect.height
                )
            );
            date.alignment = TextAlignmentOptions.TopRight;

            Button delete = GetDelete(index);
            delete.interactable = canSaveState || canLoadState;
            delete.gameObject.SetActive(!_loadOnly && !slot.IsCreateNew);
            UILayout.SetSourceRect(
                (RectTransform)delete.transform,
                rowRect.width - 24,
                top + (rowRect.height - 16) / 2,
                16,
                16
            );
            contentHeight += rowRect.height + gap;
        }

        _scrollArea.SetContentHeight(contentHeight, rowRect.height + gap, resetScroll);
        HideFrom(_rowImages, slots.Count);
        HideFrom(_iconImages, slots.Count);
        HideFrom(_nameFields, slots.Count);
        HideFrom(_metaFields, slots.Count);
        HideFrom(_dateFields, slots.Count);
        HideFrom(_deleteButtons, slots.Count);
        SetRowNameVisible(_renameRow, false);
    }

    /// <summary>
    /// Applies deferred focus to an active rename field after layout completes.
    /// </summary>
    private void UpdateFocus()
    {
        if (!_pendingRenameFocus)
            return;

        _pendingRenameFocus = false;
        if (!_renameField.gameObject.activeInHierarchy)
            return;
        _renameField.Select();
        _renameField.ActivateInputField();
        _renameField.caretPosition = _renameField.text?.Length ?? 0;
        _renameField.selectionAnchorPosition = _renameField.caretPosition;
        _renameField.selectionFocusPosition = _renameField.caretPosition;
        _renameField.ForceLabelUpdate();
    }

    /// <summary>
    /// Restricts the reusable list to selection and loading while retaining the canonical row presentation.
    /// </summary>
    /// <param name="loadOnly">Whether saving, renaming, and deleting are unavailable in this host.</param>
    public void SetLoadOnly(bool loadOnly)
    {
        _loadOnly = loadOnly;
        _saveButton.gameObject.SetActive(!loadOnly);
        CancelRename();
    }

    /// <summary>
    /// Fits the reusable save rows to a dialog whose heading and actions belong to its host.
    /// </summary>
    /// <param name="width">The container width.</param>
    /// <param name="height">The container height.</param>
    public void SetLoadOnlyLayout(int width, int height)
    {
        SetLoadOnly(true);
        _showToolbar = false;
        _heading.gameObject.SetActive(false);
        _loadButton.gameObject.SetActive(false);
        _loadDisabledImage.gameObject.SetActive(false);
        UILayout.SetSourceRect((RectTransform)transform, 0, 0, width, height);
        UILayout.SetSourceRect(
            (RectTransform)_scrollArea.transform,
            10,
            10,
            width - 20,
            height - 20
        );
        _scrollArea.SetLayout(
            Vector2Int.zero,
            new Vector2Int(width - 20, height - 20),
            new Vector2Int(width - 33, 0),
            new Vector2Int(13, height - 20)
        );
        UILayout.SetSourceRect(_rowTemplate.rectTransform, 0, 0, width - 20, 34);
        UILayout.SetSourceRect(_iconTemplate.rectTransform, 8, 7, 20, 20);
        UILayout.SetSourceRect(_nameTemplate.rectTransform, 34, 3, width - 86, 18);
        UILayout.SetSourceRect(_metaTemplate.rectTransform, 34, 20, width - 86, 10);
    }

    /// <summary>
    /// Cancels the current rename without committing its text.
    /// </summary>
    public void CancelRename()
    {
        if (_renameRow < 0)
            return;

        SetRowNameVisible(_renameRow, true);
        _renameRow = -1;
        _suppressRenameCommit = true;
        _pendingRenameFocus = false;
        _renameField.gameObject.SetActive(false);
        RenderSaveButton();
        RenameEditingChanged?.Invoke(false);
    }

    /// <summary>
    /// Aligns the rename text and caret within the authored input rectangle.
    /// </summary>
    internal void AlignRenameInput()
    {
        if (_renameField.textComponent is TextMeshProUGUI text)
        {
            text.alignment = TextAlignmentOptions.Left;
            StretchRenameText(text.rectTransform);
        }
        if (_renameField.placeholder is TextMeshProUGUI placeholder)
        {
            placeholder.alignment = TextAlignmentOptions.Left;
            StretchRenameText(placeholder.rectTransform);
        }

        _renameField.customCaretColor = true;
        _renameField.caretColor = Color.white;
        _renameField.caretWidth = 2;
        _renameField.caretBlinkRate = 0.85f;
        _renameField.characterLimit = SaveGameManager.MaxDisplayNameLength;
        _renameField.onFocusSelectAll = false;
        _renameField.ForceLabelUpdate();
    }

    /// <summary>
    /// Gets or creates the visual row for a save-list index.
    /// </summary>
    /// <param name="index">The index.</param>
    /// <returns>The requested row.</returns>
    private Image GetRow(int index)
    {
        while (_rowImages.Count <= index)
        {
            int slotIndex = _rowImages.Count;
            Image image = UnityEngine.Object.Instantiate(_rowTemplate, _scrollArea.ContentRoot);
            image.name = $"SlotRow{slotIndex}";
            image.gameObject.SetActive(true);
            if (image.TryGetComponent(out Button rowButton))
                rowButton.onClick.AddListener(() => HandleSlotClick(rowButton, slotIndex));
            _rowImages.Add(image);
        }

        Image row = _rowImages[index];
        row.gameObject.SetActive(true);
        return row;
    }

    /// <summary>
    /// Gets or creates the faction icon for a save-list index.
    /// </summary>
    /// <param name="index">The index.</param>
    /// <returns>The requested icon.</returns>
    private RawImage GetIcon(int index)
    {
        while (_iconImages.Count <= index)
        {
            RawImage icon = UnityEngine.Object.Instantiate(_iconTemplate, _scrollArea.ContentRoot);
            icon.name = $"SlotIcon{_iconImages.Count}";
            icon.gameObject.SetActive(true);
            _iconImages.Add(icon);
        }

        RawImage iconImage = _iconImages[index];
        iconImage.gameObject.SetActive(true);
        return iconImage;
    }

    /// <summary>
    /// Gets or creates a text field from an authored row template.
    /// </summary>
    /// <param name="fields">The fields.</param>
    /// <param name="template">The template.</param>
    /// <param name="prefix">The prefix.</param>
    /// <param name="index">The index.</param>
    /// <returns>The requested field.</returns>
    private TextMeshProUGUI GetField(
        List<TextMeshProUGUI> fields,
        TextMeshProUGUI template,
        string prefix,
        int index
    )
    {
        while (fields.Count <= index)
        {
            TextMeshProUGUI field = UnityEngine.Object.Instantiate(
                template,
                _scrollArea.ContentRoot
            );
            field.name = $"{prefix}{fields.Count}";
            field.gameObject.SetActive(true);
            fields.Add(field);
        }

        TextMeshProUGUI textField = fields[index];
        textField.gameObject.SetActive(true);
        return textField;
    }

    /// <summary>
    /// Gets or creates the delete button for a save-list index.
    /// </summary>
    /// <param name="index">The index.</param>
    /// <returns>The requested delete.</returns>
    private Button GetDelete(int index)
    {
        while (_deleteButtons.Count <= index)
        {
            int slotIndex = _deleteButtons.Count;
            Button button = UnityEngine.Object.Instantiate(
                _deleteTemplate,
                _scrollArea.ContentRoot
            );
            button.name = $"SlotDelete{slotIndex}";
            button.gameObject.SetActive(true);
            button.transform.SetAsLastSibling();
            button.onClick.AddListener(() => SlotDeleteRequested?.Invoke(slotIndex));
            _deleteButtons.Add(button);
        }

        Button deleteButton = _deleteButtons[index];
        deleteButton.gameObject.SetActive(true);
        return deleteButton;
    }

    /// <summary>
    /// Selects a clicked slot, refreshes its commands, and starts renaming on a qualifying double-click.
    /// </summary>
    /// <param name="button">The button.</param>
    /// <param name="index">The index.</param>
    private void HandleSlotClick(Button button, int index)
    {
        if (index < 0 || index >= _slots.Count)
            return;

        bool existing = !_slots[index].IsCreateNew;
        _existingSaveSelected = existing;
        _loadButton.interactable = _canLoadGame && existing;
        if (_showToolbar)
            SetButtonDisabledVisual(_loadButton, _loadDisabledImage, _loadButton.interactable);
        if (_showToolbar && !_loadOnly)
            RenderSaveButton();
        float now = Time.unscaledTime;
        if (
            !_loadOnly
            && existing
            && _lastClickTimes.TryGetValue(button, out float last)
            && now - last < 0.35f
        )
        {
            _lastClickTimes[button] = 0f;
            CancelRename();
            SlotSelected?.Invoke(index);
            BeginRename(index);
            return;
        }

        _lastClickTimes[button] = now;
        CancelRename();
        SlotSelected?.Invoke(index);
        if (!existing && !_loadOnly)
            BeginRename(index);
    }

    /// <summary>
    /// Positions and opens the rename field for a save-list index.
    /// </summary>
    /// <param name="index">The index.</param>
    private void BeginRename(int index)
    {
        if (index < 0 || index >= _slots.Count)
            return;

        _renameRow = index;
        _suppressRenameCommit = false;
        int width = _slots[index].IsCreateNew ? _rowWidth - 44 : _rowWidth - 62;
        const int fieldHeight = 18;
        int fieldTop = _rowTops[index] + (_rowHeight - fieldHeight) / 2;
        UILayout.SetSourceRect(
            (RectTransform)_renameField.transform,
            32,
            fieldTop,
            width,
            fieldHeight
        );
        AlignRenameInput();
        _renameField.transform.SetAsLastSibling();
        _renameField.gameObject.SetActive(true);
        _renameField.SetTextWithoutNotify(
            _slots[index].IsCreateNew ? string.Empty : _slots[index].Name
        );
        RenderSaveButton();
        SetRowNameVisible(index, false);
        _pendingRenameFocus = true;
        RenameEditingChanged?.Invoke(true);
    }

    /// <summary>
    /// Completes editing as an explicit keyboard submission.
    /// </summary>
    /// <param name="value">The value.</param>
    private void HandleRenameSubmitted(string value) => CompleteRename(value, true);

    /// <summary>
    /// Refreshes the Save command as the active save name becomes valid or invalid.
    /// </summary>
    /// <param name="value">The current save-name text.</param>
    private void HandleRenameValueChanged(string value)
    {
        RenderSaveButton();
    }

    /// <summary>
    /// Closes the rename field and forwards a committed name to the controller.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="submitted">Whether submitted.</param>
    private void CompleteRename(string value, bool submitted)
    {
        if (_renameRow < 0)
        {
            _suppressRenameCommit = false;
            return;
        }

        int row = _renameRow;
        SetRowNameVisible(row, true);
        _renameRow = -1;
        _pendingRenameFocus = false;
        RenameEditingChanged?.Invoke(false);
        _renameField.gameObject.SetActive(false);
        RenderSaveButton();
        if (_suppressRenameCommit)
        {
            _suppressRenameCommit = false;
            return;
        }
        SlotRenamed?.Invoke(row, value, submitted);
    }

    /// <summary>
    /// Shows or hides the static name beneath the active inline editor.
    /// </summary>
    /// <param name="index">The save-row index.</param>
    /// <param name="visible">Whether the static name should be visible.</param>
    private void SetRowNameVisible(int index, bool visible)
    {
        if (index < 0 || index >= _nameFields.Count)
            return;

        _nameFields[index].gameObject.SetActive(visible);
    }

    /// <summary>
    /// Forwards the authored Save button request.
    /// </summary>
    private void HandleSaveRequested()
    {
        if (_renameRow >= 0)
        {
            CompleteRename(_renameField.text, true);
            return;
        }

        SaveRequested?.Invoke();
    }

    /// <summary>
    /// Returns whether the Save command can act on the current selection or new-save editor.
    /// </summary>
    /// <returns>True when the current save operation is valid.</returns>
    private bool CanSaveCurrentEntry()
    {
        return _canSaveGame && (_existingSaveSelected || IsCreatingNamedSave());
    }

    /// <summary>
    /// Returns whether a valid name is being entered for the Create New Save row.
    /// </summary>
    /// <returns>True when a valid new-save name is being entered.</returns>
    private bool IsCreatingNamedSave()
    {
        return _renameRow >= 0
            && _renameRow < _slots.Count
            && _slots[_renameRow].IsCreateNew
            && !string.IsNullOrWhiteSpace(_renameField.text);
    }

    /// <summary>
    /// Applies the current Save command availability to its control and disabled artwork.
    /// </summary>
    private void RenderSaveButton()
    {
        bool canSave = CanSaveCurrentEntry();
        _saveButton.interactable = canSave;
        SetButtonDisabledVisual(_saveButton, _saveDisabledImage, canSave);
    }

    /// <summary>
    /// Forwards the authored Load button request.
    /// </summary>
    private void HandleLoadRequested()
    {
        if (!_canLoadGame || !_existingSaveSelected)
            return;
        LoadRequested?.Invoke();
    }

    /// <summary>
    /// Stretches rename text within the input field while retaining horizontal padding.
    /// </summary>
    /// <param name="rect">The rect.</param>
    private static void StretchRenameText(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = new Vector2(6f, _renameTextBaselineOffset);
        rect.offsetMax = new Vector2(-6f, _renameTextBaselineOffset);
    }

    /// <summary>
    /// Switches a button between its enabled control and disabled artwork.
    /// </summary>
    /// <param name="button">The button.</param>
    /// <param name="disabledImage">The disabled image.</param>
    /// <param name="enabled">Whether enabled.</param>
    private static void SetButtonDisabledVisual(Button button, RawImage disabledImage, bool enabled)
    {
        if (disabledImage != null)
            disabledImage.gameObject.SetActive(!enabled);
        if (button?.targetGraphic != null)
            button.targetGraphic.enabled = enabled;
    }

    /// <summary>
    /// Fits a texture within a source rectangle without changing its aspect ratio.
    /// </summary>
    /// <param name="texture">The texture.</param>
    /// <param name="box">The box.</param>
    /// <returns>The result of fit preserving aspect.</returns>
    private static RectInt FitPreservingAspect(Texture texture, RectInt box)
    {
        if (texture == null || texture.width <= 0 || texture.height <= 0)
            return box;

        float aspect = (float)texture.width / texture.height;
        int width =
            aspect >= (float)box.width / box.height
                ? box.width
                : Mathf.RoundToInt(box.height * aspect);
        int height =
            aspect >= (float)box.width / box.height
                ? Mathf.RoundToInt(box.width / aspect)
                : box.height;
        return new RectInt(
            box.x + (box.width - width) / 2,
            box.y + (box.height - height) / 2,
            width,
            height
        );
    }

    /// <summary>
    /// Hides pooled row components after the last currently rendered item.
    /// </summary>
    /// <param name="items">The items.</param>
    /// <param name="firstHiddenIndex">The first hidden index.</param>
    /// <typeparam name="T">The pooled Unity component type to hide.</typeparam>
    private static void HideFrom<T>(List<T> items, int firstHiddenIndex)
        where T : Component
    {
        for (int index = firstHiddenIndex; index < items.Count; index++)
            items[index].gameObject.SetActive(false);
    }

    /// <summary>
    /// Verifies that the generated save-list subview contains every required reference.
    /// </summary>
    private void VerifyReferences()
    {
        if (_saveButton == null || _loadButton == null)
            throw new MissingReferenceException($"{name} is missing a save command button.");
        if (_saveDisabledImage == null || _loadDisabledImage == null)
            throw new MissingReferenceException($"{name} is missing a disabled command image.");
        if (
            _scrollArea == null
            || _rowTemplate == null
            || _iconTemplate == null
            || _nameTemplate == null
            || _metaTemplate == null
            || _deleteTemplate == null
            || _renameField == null
        )
            throw new MissingReferenceException($"{name} is missing a save-row reference.");
        if (
            _renameField.textViewport == null
            || _renameField.textViewport.GetComponent<RectMask2D>() == null
        )
            throw new MissingReferenceException(
                $"{name} rename field has no masked text viewport."
            );
        if (
            string.IsNullOrWhiteSpace(_rowIdleSpriteAddress)
            || string.IsNullOrWhiteSpace(_rowActiveSpriteAddress)
        )
            throw new MissingReferenceException($"{name} is missing a row sprite address.");

        _rowTemplate.gameObject.SetActive(false);
        _iconTemplate.gameObject.SetActive(false);
        _nameTemplate.gameObject.SetActive(false);
        _metaTemplate.gameObject.SetActive(false);
        _deleteTemplate.gameObject.SetActive(false);
        _renameField.gameObject.SetActive(false);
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
