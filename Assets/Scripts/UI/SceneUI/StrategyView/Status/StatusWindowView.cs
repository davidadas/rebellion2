using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Renders an authored status window and emits semantic window commands.
/// </summary>
public sealed class StatusWindowView : MonoBehaviour, IContentInitializable
{
    private const int _minimumRowColumnWidth = 24;
    private const int _rowActionGap = 2;

    private readonly List<TextMeshProUGUI> labelTextFields = new List<TextMeshProUGUI>();
    private readonly List<TextMeshProUGUI> leftRowTextFields = new List<TextMeshProUGUI>();
    private readonly List<TextMeshProUGUI> rightRowTextFields = new List<TextMeshProUGUI>();
    private readonly List<StatusWindowRowRenderData> renderedRows =
        new List<StatusWindowRowRenderData>();
    private readonly List<RawImage> statusImageViews = new List<RawImage>();

    [Header("Frame")]
    [SerializeField]
    private RawImage backgroundImage;

    [SerializeField]
    private TextMeshProUGUI headerTextField;

    [Header("Images")]
    [SerializeField]
    private RectTransform imagesRoot;

    [SerializeField]
    private RawImage statusImageTemplate;

    [SerializeField]
    private RectTransform statusImageAreaTemplate;

    [SerializeField]
    private TextMeshProUGUI labelTextTemplate;

    [Header("Rows")]
    [SerializeField]
    private ScrollAreaView rowsScrollArea;

    [SerializeField]
    private TextMeshProUGUI leftRowTextTemplate;

    [SerializeField]
    private TextMeshProUGUI rightRowTextTemplate;

    [Header("Commands")]
    [SerializeField]
    private RawImage infoButtonImage;

    [SerializeField]
    private RawImage closeButtonImage;

    [SerializeField]
    private RawImagePressVisual infoButtonPressVisual;

    [SerializeField]
    private RawImagePressVisual closeButtonPressVisual;

    [SerializeField]
    private Button infoButton;

    [SerializeField]
    private Button closeButton;

    [SerializeField]
    private RawImage manufacturingSourceButtonImage;

    [SerializeField]
    private RawImagePressVisual manufacturingSourceButtonPressVisual;

    [SerializeField]
    private Button manufacturingSourceButton;

    [SerializeField]
    private Texture2D infoButtonUpTexture;

    [SerializeField]
    private Texture2D infoButtonDownTexture;

    [SerializeField]
    private Texture2D infoButtonDisabledTexture;

    [SerializeField]
    private Texture2D closeButtonUpTexture;

    [SerializeField]
    private Texture2D closeButtonDownTexture;

    [SerializeField]
    private Texture2D manufacturingSourceButtonUpTexture;

    [SerializeField]
    private Texture2D manufacturingSourceButtonDownTexture;

    private bool renderedAnyRows;
    private float? textViewportWidth;
    private bool boundNameArea;
    private TextOverflowModes? headerOverflow;
    private TextOverflowModes? labelOverflow;

    private readonly Dictionary<RectTransform, RectInt> layoutDefaults = new();

    /// <summary>
    /// Gets the named source rectangles that define the window's editable regions.
    /// </summary>
    public IReadOnlyDictionary<string, WindowLayoutRegion> LayoutRegions =>
        new Dictionary<string, WindowLayoutRegion>
        {
            [nameof(StatusWindowLayout.HeaderArea)] = UILayout.GetLayoutRegion(
                headerTextField.rectTransform,
                transform
            ),
            [nameof(StatusWindowLayout.NameArea)] = UILayout.GetLayoutRegion(
                !boundNameArea
                && labelTextFields.Find(text => text.gameObject.activeSelf) is { } renderedName
                    ? renderedName.rectTransform
                    : labelTextTemplate.rectTransform,
                transform
            ),
            [nameof(StatusWindowLayout.ImageArea)] = UILayout.GetLayoutRegion(
                statusImageAreaTemplate,
                transform
            ),
            [nameof(StatusWindowLayout.TextArea)] = UILayout.GetLayoutRegion(
                (RectTransform)rowsScrollArea.transform,
                transform
            ),
            [nameof(StatusWindowLayout.InfoButtonArea)] = UILayout.GetLayoutRegion(
                infoButtonImage.rectTransform,
                transform
            ),
            [nameof(StatusWindowLayout.CloseButtonArea)] = UILayout.GetLayoutRegion(
                closeButtonImage.rectTransform,
                transform
            ),
        };

    /// <summary>
    /// Occurs when a close request is raised.
    /// </summary>
    public event Action<StatusWindowView> CloseRequested;

    /// <summary>
    /// Occurs when the view is destroyed.
    /// </summary>
    public event Action<StatusWindowView> Destroyed;

    /// <summary>
    /// Occurs when an info request is raised.
    /// </summary>
    public event Action<StatusWindowView> InfoRequested;

    /// <summary>
    /// Occurs when the represented item's manufacturing source is requested.
    /// </summary>
    public event Action<StatusWindowView> ManufacturingSourceRequested;

    /// <summary>
    /// Raised when an authored status control enters its pressed state.
    /// </summary>
    internal event Action<StatusWindowView> ControlPressed;

    /// <summary>
    /// Gets the built-in artwork for a Status window button.
    /// </summary>
    /// <param name="info">Whether to get the Info button artwork.</param>
    /// <returns>The normal, pressed and, when available, disabled textures.</returns>
    public (Texture2D Normal, Texture2D Pressed, Texture2D Disabled) GetDefaultButtonArtwork(
        bool info
    ) =>
        info
            ? (infoButtonUpTexture, infoButtonDownTexture, infoButtonDisabledTexture)
            : (closeButtonUpTexture, closeButtonDownTexture, null);

    /// <summary>
    /// Verifies the authored hierarchy and binds command listeners.
    /// </summary>
    private void Awake()
    {
        VerifyReferences(false);
        infoButtonPressVisual.Pressed += RequestControlPress;
        closeButtonPressVisual.Pressed += RequestControlPress;
        manufacturingSourceButtonPressVisual.Pressed += RequestControlPress;
        infoButton.onClick.AddListener(RequestInfo);
        closeButton.onClick.AddListener(RequestClose);
        manufacturingSourceButton.onClick.AddListener(RequestManufacturingSource);
    }

    /// <summary>
    /// Removes local listeners and notifies the feature controller of destruction.
    /// </summary>
    private void OnDestroy()
    {
        if (infoButtonPressVisual != null)
            infoButtonPressVisual.Pressed -= RequestControlPress;
        if (closeButtonPressVisual != null)
            closeButtonPressVisual.Pressed -= RequestControlPress;
        if (manufacturingSourceButtonPressVisual != null)
            manufacturingSourceButtonPressVisual.Pressed -= RequestControlPress;
        if (infoButton != null)
            infoButton.onClick.RemoveListener(RequestInfo);
        if (closeButton != null)
            closeButton.onClick.RemoveListener(RequestClose);
        if (manufacturingSourceButton != null)
            manufacturingSourceButton.onClick.RemoveListener(RequestManufacturingSource);
        Destroyed?.Invoke(this);
    }

    /// <summary>
    /// Restores every content-sourced state texture from installation content.
    /// </summary>
    /// <param name="contentAssets">The active content asset source.</param>
    public void InitializeContent(IContentAssetSource contentAssets)
    {
        infoButtonUpTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_status_info_button"
        );
        infoButtonDownTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_status_info_button_pressed"
        );
        infoButtonDisabledTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_status_info_button_disabled"
        );
        closeButtonUpTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_status_close_button"
        );
        closeButtonDownTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_status_close_button_pressed"
        );
        manufacturingSourceButtonUpTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_open_location_button"
        );
        manufacturingSourceButtonDownTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_open_location_button_pressed"
        );
    }

    /// <summary>
    /// Applies optional region bounds while retaining authored defaults for unset regions.
    /// </summary>
    /// <param name="layout">The faction's optional window layout.</param>
    /// <param name="infoFallback">The optional layout from the Info artwork settings.</param>
    /// <param name="closeFallback">The optional layout from the Close artwork settings.</param>
    public void ApplyLayout(
        StatusWindowLayout layout,
        SourceRectLayout infoFallback = null,
        SourceRectLayout closeFallback = null
    )
    {
        VerifyReferences();
        headerOverflow ??= headerTextField.overflowMode;
        labelOverflow ??= labelTextTemplate.overflowMode;
        headerTextField.overflowMode =
            layout?.HeaderArea == null ? headerOverflow.Value : TextOverflowModes.Ellipsis;
        labelTextTemplate.overflowMode =
            layout?.NameArea == null ? labelOverflow.Value : TextOverflowModes.Ellipsis;
        UILayout.ApplySourceLayout(
            headerTextField.rectTransform,
            layout?.HeaderArea,
            layoutDefaults
        );
        UILayout.ApplySourceLayout(
            labelTextTemplate.rectTransform,
            layout?.NameArea,
            layoutDefaults
        );
        UILayout.ApplySourceLayout(statusImageAreaTemplate, layout?.ImageArea, layoutDefaults);
        textViewportWidth ??= rowsScrollArea.ViewportWidth;
        boundNameArea = layout?.NameArea != null;
        rowsScrollArea.ApplySourceLayout(layout?.TextArea);
        UILayout.ApplySourceLayout(
            infoButtonImage.rectTransform,
            layout?.InfoButtonArea ?? infoFallback,
            layoutDefaults
        );
        UILayout.ApplySourceLayout(
            closeButtonImage.rectTransform,
            layout?.CloseButtonArea ?? closeFallback,
            layoutDefaults
        );
        RectInt left = UILayout.ApplySourceLayout(
            leftRowTextTemplate.rectTransform,
            null,
            layoutDefaults
        );
        RectInt right = UILayout.ApplySourceLayout(
            rightRowTextTemplate.rectTransform,
            null,
            layoutDefaults
        );
        int gap = right.x - left.xMax;
        int available = Mathf.Max(
            _minimumRowColumnWidth * 2,
            Mathf.FloorToInt(rowsScrollArea.ViewportWidth)
                - left.x
                - gap
                - Mathf.RoundToInt(textViewportWidth.Value - right.xMax)
        );
        int leftWidth = Mathf.Clamp(
            Mathf.RoundToInt(available * (float)left.width / (left.width + right.width)),
            _minimumRowColumnWidth,
            available - _minimumRowColumnWidth
        );
        UILayout.SetSourceRect(
            leftRowTextTemplate.rectTransform,
            left.x,
            left.y,
            leftWidth,
            left.height
        );
        UILayout.SetSourceRect(
            rightRowTextTemplate.rectTransform,
            left.x + leftWidth + gap,
            right.y,
            available - leftWidth,
            right.height
        );
    }

    /// <summary>
    /// Applies a complete status-window presentation to the authored hierarchy.
    /// </summary>
    /// <param name="data">The immutable presentation snapshot.</param>
    /// <param name="theme">Optional faction overrides for the button textures.</param>
    /// <param name="resolveTexture">Resolves configured button artwork.</param>
    public void Render(
        StatusWindowRenderData data,
        StatusWindowTheme theme = null,
        Func<string, Texture2D> resolveTexture = null
    )
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        VerifyReferences();
        UILayout.SetSourcePosition(transform as RectTransform, data.X, data.Y);
        UILayout.SetImage(backgroundImage, data.BackgroundTexture, 0, 0);
        RenderHeader(data.Header);
        RenderImages(data.ImageTextures, data.CenterImage, data.SharedImagePixelSize);
        RenderLabel(data.Label);
        RenderRows(data.Rows);
        Texture2D infoTexture = data.InfoDisabled
            ? resolveTexture?.Invoke(theme?.InfoButton?.DisabledImagePath)
                ?? infoButtonDisabledTexture
            : resolveTexture?.Invoke(theme?.InfoButton?.UpImagePath) ?? infoButtonUpTexture;
        UILayout.SetInteractiveImageTexture(infoButtonImage, infoTexture);
        infoButton.interactable = !data.InfoDisabled;
        infoButtonPressVisual.SetTextures(
            infoTexture,
            data.InfoDisabled
                ? null
                : resolveTexture?.Invoke(theme?.InfoButton?.DownImagePath) ?? infoButtonDownTexture
        );
        closeButtonPressVisual.SetInteractiveTextures(
            resolveTexture?.Invoke(theme?.CloseButton?.UpImagePath) ?? closeButtonUpTexture,
            resolveTexture?.Invoke(theme?.CloseButton?.DownImagePath) ?? closeButtonDownTexture
        );
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Emits a semantic request to open Encyclopedia information for this status target.
    /// </summary>
    internal void RequestInfo()
    {
        InfoRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits a semantic request to close this status window.
    /// </summary>
    internal void RequestClose()
    {
        CloseRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits a semantic request to open the represented item's manufacturing source.
    /// </summary>
    internal void RequestManufacturingSource()
    {
        ManufacturingSourceRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits a semantic control-press event for the owning status controller.
    /// </summary>
    private void RequestControlPress()
    {
        ControlPressed?.Invoke(this);
    }

    /// <summary>
    /// Applies the projected status title.
    /// </summary>
    /// <param name="header">The displayed title.</param>
    private void RenderHeader(string header)
    {
        bool visible = !string.IsNullOrEmpty(header);
        headerTextField.gameObject.SetActive(visible);
        if (visible)
            UILayout.SetTextContent(headerTextField, header);
    }

    /// <summary>
    /// Returns the background region behind centered unit artwork in the status image area.
    /// </summary>
    /// <param name="pixels">The artwork's pixel dimensions.</param>
    /// <param name="background">The background texture whose native size defines the window.</param>
    /// <returns>The normalized region of the status background.</returns>
    public Rect GetArtworkBackgroundUv(Vector2Int pixels, Texture background)
    {
        VerifyReferences(false);
        RectInt image = UILayout.GetFittedImageRect(
            pixels,
            UILayout.GetSourceRect(statusImageAreaTemplate, transform)
        );
        return UILayout.GetBackgroundUv(
            image,
            new RectInt(Vector2Int.zero, UILayout.GetTextureSourceSize(background))
        );
    }

    /// <summary>
    /// Fits projected images into the authored status-image slot.
    /// </summary>
    /// <param name="textures">The images to render in stacking order.</param>
    /// <param name="centerImage">Whether each image is centered within the slot.</param>
    /// <param name="sharedImagePixelSize">The fitting size to use for every layer in a shared image.</param>
    private void RenderImages(
        IReadOnlyList<Texture2D> textures,
        bool centerImage,
        Vector2Int? sharedImagePixelSize
    )
    {
        IReadOnlyList<Texture2D> safeTextures = textures ?? Array.Empty<Texture2D>();
        RectInt imageArea = UILayout.GetSourceRect(statusImageAreaTemplate);
        RectInt? sharedImageRect = sharedImagePixelSize is Vector2Int size
            ? UILayout.GetFittedImageRect(size, imageArea, centerImage)
            : null;
        int visibleIndex = 0;
        foreach (Texture2D texture in safeTextures)
        {
            if (texture == null)
                continue;

            RawImage image = GetStatusImage(visibleIndex++);
            RectInt rect =
                sharedImageRect
                ?? UILayout.GetFittedImageRect(
                    new Vector2Int(texture.width, texture.height),
                    imageArea,
                    centerImage
                );
            UILayout.SetImage(image, texture, rect.x, rect.y, rect.width, rect.height);
        }

        HideImagesFrom(visibleIndex);
    }

    /// <summary>
    /// Applies one label using the authored field and TextMesh Pro font metrics.
    /// </summary>
    /// <param name="label">The displayed label.</param>
    private void RenderLabel(string label)
    {
        RectInt template = UILayout.GetSourceRect(labelTextTemplate.rectTransform);
        if (string.IsNullOrEmpty(label))
        {
            HideTextFieldsFrom(labelTextFields, 0);
            return;
        }

        TextMeshProUGUI textField = GetLabelTextField(0);
        int height = GetPreferredTextHeight(labelTextTemplate, label, template);
        if (boundNameArea)
            height = Mathf.Min(height, template.height);
        UILayout.SetTemplateText(
            textField,
            labelTextTemplate,
            label,
            Color.white,
            new RectInt(template.x, template.y, template.width, height)
        );
        if (boundNameArea)
            textField.overflowMode = TextOverflowModes.Ellipsis;
        HideTextFieldsFrom(labelTextFields, 1);
    }

    /// <summary>
    /// Applies projected detail rows and reconciles the local scroll position.
    /// </summary>
    /// <param name="rows">The projected visual rows.</param>
    private void RenderRows(IReadOnlyList<StatusWindowRowRenderData> rows)
    {
        IReadOnlyList<StatusWindowRowRenderData> safeRows =
            rows ?? Array.Empty<StatusWindowRowRenderData>();
        RectInt leftTemplate = UILayout.GetSourceRect(leftRowTextTemplate.rectTransform);
        RectInt rightTemplate = UILayout.GetSourceRect(rightRowTextTemplate.rectTransform);
        RectInt actionTemplate = UILayout.GetSourceRect(
            manufacturingSourceButtonImage.rectTransform
        );
        int contentHeight = 0;
        bool renderedManufacturingSourceButton = false;
        for (int i = 0; i < safeRows.Count; i++)
        {
            StatusWindowRowRenderData row = safeRows[i];
            GetRowRects(
                leftRowTextTemplate,
                rightRowTextTemplate,
                leftTemplate,
                rightTemplate,
                row,
                row.OpensManufacturingSource ? actionTemplate.width + _rowActionGap : 0,
                out RectInt leftRect,
                out RectInt rightRect
            );
            int leftHeight = GetPreferredTextHeight(leftRowTextTemplate, row.Left, leftRect);
            int rightHeight = GetPreferredTextHeight(rightRowTextTemplate, row.Right, rightRect);
            int rowHeight = Mathf.Max(leftHeight, rightHeight);
            UILayout.SetTemplateText(
                GetLeftRowTextField(i),
                leftRowTextTemplate,
                row.Left,
                Color.white,
                new RectInt(
                    leftRect.x,
                    leftRect.y + contentHeight + rowHeight - leftHeight,
                    leftRect.width,
                    leftHeight
                )
            );
            UILayout.SetTemplateText(
                GetRightRowTextField(i),
                rightRowTextTemplate,
                row.Right,
                Color.white,
                new RectInt(
                    rightRect.x,
                    rightRect.y + contentHeight + rowHeight - rightHeight,
                    rightRect.width,
                    rightHeight
                )
            );
            if (row.OpensManufacturingSource)
            {
                int textWidth = Mathf.Min(
                    rightRect.width,
                    Mathf.CeilToInt(
                        rightRowTextTemplate.GetPreferredValues(row.Right ?? string.Empty).x
                    )
                );
                int buttonX = Mathf.Min(
                    rightRect.x + textWidth + _rowActionGap,
                    rightTemplate.xMax - actionTemplate.width
                );
                int buttonY =
                    rightRect.y
                    + contentHeight
                    + Mathf.Max(0, (rowHeight - actionTemplate.height) / 2)
                    - 1;
                UILayout.SetImage(
                    manufacturingSourceButtonImage,
                    manufacturingSourceButtonUpTexture,
                    buttonX,
                    buttonY,
                    actionTemplate.width,
                    actionTemplate.height
                );
                manufacturingSourceButtonImage.raycastTarget = true;
                manufacturingSourceButtonPressVisual.SetInteractiveTextures(
                    manufacturingSourceButtonUpTexture,
                    manufacturingSourceButtonDownTexture
                );
                manufacturingSourceButton.interactable = true;
                renderedManufacturingSourceButton = true;
            }
            contentHeight += rowHeight;
        }

        if (!renderedManufacturingSourceButton)
            manufacturingSourceButtonImage.gameObject.SetActive(false);

        rowsScrollArea.SetContentHeight(
            contentHeight,
            Mathf.Max(leftTemplate.height, rightTemplate.height),
            RowsChanged(safeRows)
        );
        HideTextFieldsFrom(leftRowTextFields, safeRows.Count);
        HideTextFieldsFrom(rightRowTextFields, safeRows.Count);
        StoreRenderedRows(safeRows);
    }

    /// <summary>
    /// Allocates unused row width to whichever column needs it while preserving the authored gap.
    /// </summary>
    /// <param name="leftTemplate">The authored left-column text field.</param>
    /// <param name="rightTemplate">The authored right-column text field.</param>
    /// <param name="leftRect">The authored left-column bounds.</param>
    /// <param name="rightRect">The authored right-column bounds.</param>
    /// <param name="row">The row content to fit.</param>
    /// <param name="reservedRightWidth">The width reserved for an optional row action.</param>
    /// <param name="resolvedLeftRect">The allocated left-column bounds.</param>
    /// <param name="resolvedRightRect">The allocated right-column bounds.</param>
    private static void GetRowRects(
        TextMeshProUGUI leftTemplate,
        TextMeshProUGUI rightTemplate,
        RectInt leftRect,
        RectInt rightRect,
        StatusWindowRowRenderData row,
        int reservedRightWidth,
        out RectInt resolvedLeftRect,
        out RectInt resolvedRightRect
    )
    {
        int gap = rightRect.x - leftRect.xMax;
        int availableWidth = rightRect.xMax - leftRect.x - gap - reservedRightWidth;
        int preferredLeftWidth = Mathf.Max(
            _minimumRowColumnWidth,
            Mathf.CeilToInt(leftTemplate.GetPreferredValues(row.Left ?? string.Empty).x)
        );
        int preferredRightWidth = Mathf.Max(
            _minimumRowColumnWidth,
            Mathf.CeilToInt(rightTemplate.GetPreferredValues(row.Right ?? string.Empty).x)
        );
        int leftWidth;
        if (preferredLeftWidth + preferredRightWidth <= availableWidth)
        {
            leftWidth = Mathf.Clamp(
                leftRect.width,
                preferredLeftWidth,
                availableWidth - preferredRightWidth
            );
        }
        else
        {
            float leftShare =
                (float)preferredLeftWidth / (preferredLeftWidth + preferredRightWidth);
            leftWidth = Mathf.Clamp(
                Mathf.RoundToInt(availableWidth * leftShare),
                _minimumRowColumnWidth,
                availableWidth - _minimumRowColumnWidth
            );
        }

        resolvedLeftRect = new RectInt(leftRect.x, leftRect.y, leftWidth, leftRect.height);
        resolvedRightRect = new RectInt(
            leftRect.x + leftWidth + gap,
            rightRect.y,
            availableWidth - leftWidth,
            rightRect.height
        );
    }

    /// <summary>
    /// Gets or creates a reusable status-image instance.
    /// </summary>
    /// <param name="index">The required image index.</param>
    /// <returns>The reusable image.</returns>
    private RawImage GetStatusImage(int index)
    {
        while (statusImageViews.Count <= index)
        {
            RawImage image = Instantiate(statusImageTemplate, imagesRoot);
            image.name = $"StatusImage{statusImageViews.Count}";
            statusImageViews.Add(image);
        }

        return statusImageViews[index];
    }

    /// <summary>
    /// Gets or creates a reusable label field.
    /// </summary>
    /// <param name="index">The required label-line index.</param>
    /// <returns>The reusable label field.</returns>
    private TextMeshProUGUI GetLabelTextField(int index)
    {
        while (labelTextFields.Count <= index)
        {
            TextMeshProUGUI textField = Instantiate(labelTextTemplate, transform);
            textField.name = $"LabelTextField{labelTextFields.Count}";
            labelTextFields.Add(textField);
        }

        return labelTextFields[index];
    }

    /// <summary>
    /// Gets or creates a reusable left-column row field.
    /// </summary>
    /// <param name="index">The required row index.</param>
    /// <returns>The reusable left-column field.</returns>
    private TextMeshProUGUI GetLeftRowTextField(int index)
    {
        return GetRowTextField(leftRowTextFields, leftRowTextTemplate, "LeftRowTextField", index);
    }

    /// <summary>
    /// Gets or creates a reusable right-column row field.
    /// </summary>
    /// <param name="index">The required row index.</param>
    /// <returns>The reusable right-column field.</returns>
    private TextMeshProUGUI GetRightRowTextField(int index)
    {
        return GetRowTextField(
            rightRowTextFields,
            rightRowTextTemplate,
            "RightRowTextField",
            index
        );
    }

    /// <summary>
    /// Gets or creates a reusable field in one row-column cache.
    /// </summary>
    /// <param name="fields">The row-column cache.</param>
    /// <param name="template">The authored row-column template.</param>
    /// <param name="namePrefix">The instance-name prefix.</param>
    /// <param name="index">The required row index.</param>
    /// <returns>The reusable row field.</returns>
    private TextMeshProUGUI GetRowTextField(
        List<TextMeshProUGUI> fields,
        TextMeshProUGUI template,
        string namePrefix,
        int index
    )
    {
        while (fields.Count <= index)
        {
            TextMeshProUGUI textField = Instantiate(template, rowsScrollArea.ContentRoot);
            textField.name = $"{namePrefix}{fields.Count}";
            fields.Add(textField);
        }

        return fields[index];
    }

    /// <summary>
    /// Determines whether a new row snapshot requires scroll reconciliation.
    /// </summary>
    /// <param name="rows">The next visual row snapshot.</param>
    /// <returns>True when row content or count changed.</returns>
    private bool RowsChanged(IReadOnlyList<StatusWindowRowRenderData> rows)
    {
        if (!renderedAnyRows || renderedRows.Count != rows.Count)
            return true;

        for (int i = 0; i < rows.Count; i++)
        {
            if (
                renderedRows[i].Left != rows[i].Left
                || renderedRows[i].Right != rows[i].Right
                || renderedRows[i].OpensManufacturingSource != rows[i].OpensManufacturingSource
            )
                return true;
        }

        return false;
    }

    /// <summary>
    /// Stores the most recently rendered rows for scroll reconciliation.
    /// </summary>
    /// <param name="rows">The rendered visual rows.</param>
    private void StoreRenderedRows(IReadOnlyList<StatusWindowRowRenderData> rows)
    {
        renderedAnyRows = true;
        renderedRows.Clear();
        for (int i = 0; i < rows.Count; i++)
            renderedRows.Add(rows[i]);
    }

    /// <summary>
    /// Hides cached images beginning at the supplied index.
    /// </summary>
    /// <param name="firstHiddenIndex">The first image to hide.</param>
    private void HideImagesFrom(int firstHiddenIndex)
    {
        for (int i = firstHiddenIndex; i < statusImageViews.Count; i++)
            statusImageViews[i].gameObject.SetActive(false);
    }

    /// <summary>
    /// Hides cached text fields beginning at the supplied index.
    /// </summary>
    /// <param name="fields">The field cache to update.</param>
    /// <param name="firstHiddenIndex">The first field to hide.</param>
    private static void HideTextFieldsFrom(
        IReadOnlyList<TextMeshProUGUI> fields,
        int firstHiddenIndex
    )
    {
        for (int i = firstHiddenIndex; i < fields.Count; i++)
            fields[i].gameObject.SetActive(false);
    }

    /// <summary>
    /// Measures text using the authored TextMesh Pro field and width.
    /// </summary>
    /// <param name="template">The authored text field.</param>
    /// <param name="text">The displayed text.</param>
    /// <param name="rect">The authored field bounds.</param>
    /// <returns>The source-space height required by the text.</returns>
    private static int GetPreferredTextHeight(TextMeshProUGUI template, string text, RectInt rect)
    {
        float preferredHeight = template.GetPreferredValues(text ?? string.Empty, rect.width, 0f).y;
        return Mathf.Max(rect.height, Mathf.CeilToInt(preferredHeight));
    }

    /// <summary>
    /// Verifies every authored reference required by the status presentation.
    /// </summary>
    /// <param name="verifyContent">Whether verify content.</param>
    private void VerifyReferences(bool verifyContent = true)
    {
        if (backgroundImage == null)
            throw new MissingReferenceException($"{name}/BackgroundImage is missing.");
        if (headerTextField == null)
            throw new MissingReferenceException($"{name}/HeaderTextField is missing.");
        if (imagesRoot == null)
            throw new MissingReferenceException($"{name}/Images is missing.");
        if (statusImageTemplate == null)
            throw new MissingReferenceException($"{name}/StatusImageTemplate is missing.");
        if (statusImageAreaTemplate == null)
            throw new MissingReferenceException($"{name}/StatusImageAreaTemplate is missing.");
        if (labelTextTemplate == null)
            throw new MissingReferenceException($"{name}/LabelTextTemplate is missing.");
        if (rowsScrollArea == null)
            throw new MissingReferenceException($"{name}/RowsScrollArea is missing.");
        if (leftRowTextTemplate == null)
            throw new MissingReferenceException($"{name}/LeftRowTextTemplate is missing.");
        if (rightRowTextTemplate == null)
            throw new MissingReferenceException($"{name}/RightRowTextTemplate is missing.");
        if (infoButtonImage == null)
            throw new MissingReferenceException($"{name}/InfoButtonImage is missing.");
        if (infoButtonPressVisual == null)
            throw new MissingReferenceException($"{name}/InfoButtonPressVisual is missing.");
        if (closeButtonImage == null)
            throw new MissingReferenceException($"{name}/CloseButtonImage is missing.");
        if (closeButtonPressVisual == null)
            throw new MissingReferenceException($"{name}/CloseButtonPressVisual is missing.");
        if (infoButton == null)
            throw new MissingReferenceException($"{name}/InfoButton is missing.");
        if (closeButton == null)
            throw new MissingReferenceException($"{name}/CloseButton is missing.");
        if (manufacturingSourceButtonImage == null)
            throw new MissingReferenceException(
                $"{name}/ManufacturingSourceButtonImage is missing."
            );
        if (manufacturingSourceButtonPressVisual == null)
            throw new MissingReferenceException(
                $"{name}/ManufacturingSourceButtonPressVisual is missing."
            );
        if (manufacturingSourceButton == null)
            throw new MissingReferenceException($"{name}/ManufacturingSourceButton is missing.");
        if (verifyContent && infoButtonUpTexture == null)
            throw new MissingReferenceException($"{name}/InfoButtonUpTexture is missing.");
        if (verifyContent && infoButtonDownTexture == null)
            throw new MissingReferenceException($"{name}/InfoButtonDownTexture is missing.");
        if (verifyContent && infoButtonDisabledTexture == null)
            throw new MissingReferenceException($"{name}/InfoButtonDisabledTexture is missing.");
        if (verifyContent && closeButtonUpTexture == null)
            throw new MissingReferenceException($"{name}/CloseButtonUpTexture is missing.");
        if (verifyContent && closeButtonDownTexture == null)
            throw new MissingReferenceException($"{name}/CloseButtonDownTexture is missing.");
        if (verifyContent && manufacturingSourceButtonUpTexture == null)
            throw new MissingReferenceException(
                $"{name}/ManufacturingSourceButtonUpTexture is missing."
            );
        if (verifyContent && manufacturingSourceButtonDownTexture == null)
            throw new MissingReferenceException(
                $"{name}/ManufacturingSourceButtonDownTexture is missing."
            );

        statusImageTemplate.gameObject.SetActive(false);
        statusImageAreaTemplate.gameObject.SetActive(false);
        labelTextTemplate.gameObject.SetActive(false);
        leftRowTextTemplate.gameObject.SetActive(false);
        rightRowTextTemplate.gameObject.SetActive(false);
    }
}
