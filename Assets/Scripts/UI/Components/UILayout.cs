using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Describes an editable window region and the artwork it displays.
/// </summary>
public readonly struct WindowLayoutRegion
{
    public RectInt Bounds { get; }
    public Graphic Artwork { get; }
    public RectTransform Control { get; }

    /// <summary>
    /// Associates a layout's source bounds with its rendered control.
    /// </summary>
    /// <param name="bounds">The region's source rectangle.</param>
    /// <param name="artwork">The optional artwork graphic inside that region.</param>
    /// <param name="control">The actual control laid out in the region.</param>
    public WindowLayoutRegion(RectInt bounds, Graphic artwork = null, RectTransform control = null)
    {
        Bounds = bounds;
        Artwork = artwork;
        Control = control;
    }
}

/// <summary>
/// Applies source-coordinate layout and presentation data to authored UGUI controls.
/// </summary>
public static class UILayout
{
    private static readonly ConditionalWeakTable<RectTransform, AuthoredSize> _pointSizes = new();

    private sealed class AuthoredSize
    {
        public Vector2 Delta { get; set; }
    }

    public const float HdPixelsPerSourceUnit = 4.5f;
    public const float MenuContentScale = 0.719f;
    public static readonly Vector2 MenuOverlayReferenceSize = new(853.33f, 480f);
    public static readonly Vector2 ContentEditorReferenceSize = new(1600, 900);

    /// <summary>
    /// Fits text to an overridden region while preserving its authored wrapping when unset.
    /// </summary>
    /// <param name="text">The text control being laid out.</param>
    /// <param name="layout">The optional content rectangle.</param>
    /// <param name="defaults">The owning view's authored rectangles.</param>
    /// <param name="textDefaults">The owning view's authored overflow and wrapping modes.</param>
    /// <param name="relativeTo">The optional window defining content coordinates.</param>
    /// <returns>The applied source rectangle.</returns>
    public static RectInt ApplyTextLayout(
        TMP_Text text,
        SourceRectLayout layout,
        IDictionary<RectTransform, RectInt> defaults,
        IDictionary<
            TMP_Text,
            (TextOverflowModes Overflow, TextWrappingModes Wrapping)
        > textDefaults,
        Transform relativeTo = null
    )
    {
        if (!textDefaults.TryGetValue(text, out var original))
        {
            original = (text.overflowMode, text.textWrappingMode);
            textDefaults.Add(text, original);
        }
        text.overflowMode = layout == null ? original.Overflow : TextOverflowModes.Ellipsis;
        text.textWrappingMode = layout == null ? original.Wrapping : TextWrappingModes.Normal;
        return ApplySourceLayout(text.rectTransform, layout, defaults, relativeTo);
    }

    /// <summary>
    /// Places a tab relative to its prefab slot and restores each unconfigured dimension.
    /// </summary>
    /// <param name="target">The tab's image and hit area.</param>
    /// <param name="slot">The original rectangle for this tab.</param>
    /// <param name="offset">The configured offset from the slot.</param>
    /// <param name="size">The configured dimensions in source units.</param>
    /// <returns>The displayed tab rectangle.</returns>
    internal static RectInt ApplyTabSlot(
        RectTransform target,
        RectInt slot,
        Vector2Int offset,
        Vector2Int size
    )
    {
        slot.position += offset;
        if (size.x > 0)
            slot.width = size.x;
        if (size.y > 0)
            slot.height = size.y;
        SetSourceRect(target, slot.x, slot.y, slot.width, slot.height);
        return slot;
    }

    /// <summary>
    /// Applies an optional source rectangle and restores the authored bounds when it is unset.
    /// </summary>
    /// <param name="target">The region being laid out.</param>
    /// <param name="layout">The optional content override.</param>
    /// <param name="defaults">The owning view's captured authored rectangles.</param>
    /// <param name="relativeTo">The optional window defining override coordinates.</param>
    /// <returns>The applied source rectangle.</returns>
    public static RectInt ApplySourceLayout(
        RectTransform target,
        SourceRectLayout layout,
        IDictionary<RectTransform, RectInt> defaults,
        Transform relativeTo = null
    )
    {
        RectInt original = GetAuthoredSourceRect(target, defaults);
        RectInt area =
            layout == null
                ? original
                : new RectInt(
                    layout.X,
                    layout.Y,
                    Mathf.Max(1, layout.Width),
                    Mathf.Max(1, layout.Height)
                );
        if (layout != null && relativeTo != null && target.parent != relativeTo)
            area.position -= GetSourceRect((RectTransform)target.parent, relativeTo).position;
        SetSourceRect(target, area.x, area.y, area.width, area.height);
        return relativeTo == null ? area : GetSourceRect(target, relativeTo);
    }

    /// <summary>
    /// Applies image bounds using the authored slot whenever the current theme has no override.
    /// </summary>
    /// <param name="image">The image occupying the layout slot.</param>
    /// <param name="bounds">The optional content override.</param>
    /// <param name="defaults">The owning view's authored rectangles.</param>
    /// <param name="rightAlignedTexture">The texture to fit against the slot's right edge, when applicable.</param>
    internal static void ApplyImageLayout(
        RawImage image,
        RectInt? bounds,
        IDictionary<RectTransform, RectInt> defaults,
        Texture rightAlignedTexture = null
    )
    {
        RectInt authored = GetAuthoredSourceRect(image.rectTransform, defaults);
        if (bounds == null && rightAlignedTexture != null)
        {
            SetRightAlignedImageSize(image, rightAlignedTexture, authored);
            return;
        }

        RectInt rect = bounds ?? authored;
        SetSourceRect(image.rectTransform, rect.x, rect.y, rect.width, rect.height);
    }

    /// <summary>
    /// Captures the slot before its first themed render and reuses its authored bounds thereafter.
    /// </summary>
    /// <param name="target">The layout slot.</param>
    /// <param name="defaults">The owning view's authored rectangles.</param>
    /// <returns>The original source rectangle.</returns>
    private static RectInt GetAuthoredSourceRect(
        RectTransform target,
        IDictionary<RectTransform, RectInt> defaults
    )
    {
        if (!defaults.TryGetValue(target, out RectInt authored))
            defaults.Add(target, authored = GetSourceRect(target));
        return authored;
    }

    /// <summary>
    /// Applies an artwork offset and optional dimensions using the authored anchors.
    /// </summary>
    /// <param name="image">The visual to position, when present.</param>
    /// <param name="offset">The optional displacement in source coordinates.</param>
    /// <param name="defaults">The original positions captured by the owning view.</param>
    internal static void ApplyImageOffset(
        RawImage image,
        SourcePointLayout offset,
        IDictionary<RectTransform, Vector2> defaults
    )
    {
        if (image == null)
            return;
        RectTransform rect = image.rectTransform;
        if (!defaults.TryGetValue(rect, out Vector2 original))
            defaults.Add(rect, original = rect.anchoredPosition);
        rect.anchoredPosition = original + new Vector2(offset?.X ?? 0, -(offset?.Y ?? 0));
        ApplyPointSize(rect, offset);
    }

    /// <summary>
    /// Applies the sized axes of a position-based layout while preserving its anchors.
    /// </summary>
    /// <param name="target">The control drawn in the source coordinate space.</param>
    /// <param name="layout">The position and optional dimensions.</param>
    internal static void ApplyPointSize(RectTransform target, SourcePointLayout layout) =>
        ApplySize(target, layout?.Width, layout?.Height);

    /// <summary>
    /// Applies optional dimensions relative to the control's current coordinate space.
    /// </summary>
    /// <param name="target">The control drawn in the source coordinate space.</param>
    /// <param name="width">The optional horizontal size.</param>
    /// <param name="height">The optional vertical size.</param>
    public static void ApplySize(RectTransform target, float? width, float? height)
    {
        bool hasWidth = width is > 0;
        bool hasHeight = height is > 0;
        if (!_pointSizes.TryGetValue(target, out AuthoredSize authored))
        {
            if (!hasWidth && !hasHeight)
                return;
            authored = new AuthoredSize { Delta = target.sizeDelta };
            _pointSizes.Add(target, authored);
        }
        target.sizeDelta = authored.Delta;
        if (hasWidth)
            target.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width.Value);
        if (hasHeight)
            target.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height.Value);
    }

    /// <summary>
    /// Reads an editable control's bounds and its authored image from the same object.
    /// </summary>
    /// <param name="control">The authored control.</param>
    /// <param name="window">The transform defining the layout's source coordinates.</param>
    /// <returns>The control's region and optional artwork.</returns>
    public static WindowLayoutRegion GetLayoutRegion(RectTransform control, Transform window)
    {
        Graphic graphic = control.GetComponent<Graphic>();
        return new WindowLayoutRegion(
            GetSourceRect(control, window),
            graphic is RawImage or Image ? graphic : null,
            control
        );
    }

    /// <summary>
    /// Resolves the screen scale of a control inside the game menu's content area.
    /// </summary>
    /// <param name="screenSize">The destination canvas size in screen pixels.</param>
    /// <returns>Screen pixels per menu content unit.</returns>
    public static float ScaleForMenuContent(Vector2 screenSize) =>
        MenuContentScale
        * Mathf.Min(
            screenSize.x / MenuOverlayReferenceSize.x,
            screenSize.y / MenuOverlayReferenceSize.y
        );

    /// <summary>
    /// Fits a centered dialog and its controls inside the available window.
    /// </summary>
    /// <param name="panel">The dialog panel with its authored logical dimensions.</param>
    /// <param name="margin">The minimum space on each side of the panel.</param>
    /// <param name="preferredScale">The requested scale when the window has enough space.</param>
    public static void FitPanel(RectTransform panel, float margin = 24, float preferredScale = 1)
    {
        Rect available = ((RectTransform)panel.parent).rect;
        panel.localScale =
            Vector3.one
            * Mathf.Min(
                preferredScale,
                Mathf.Max(1, available.width - 2 * margin) / panel.rect.width,
                Mathf.Max(1, available.height - 2 * margin) / panel.rect.height
            );
    }

    /// <summary>
    /// Places controls at their preferred widths, wrapping complete controls onto further rows.
    /// </summary>
    /// <param name="items">The ordered controls and their preferred widths.</param>
    /// <param name="availableWidth">The containing row width.</param>
    /// <param name="rowHeight">The height of each control.</param>
    /// <param name="gap">The spacing between controls and rows.</param>
    /// <returns>The occupied height.</returns>
    public static float ArrangeWrappingRow(
        IReadOnlyList<(RectTransform Rect, float Width)> items,
        float availableWidth,
        float rowHeight,
        float gap
    )
    {
        float x = 0,
            y = 0;
        foreach (var item in items)
        {
            float width = Mathf.Min(item.Width, Mathf.Max(1, availableWidth));
            if (x > 0 && x + width > availableWidth)
            {
                x = 0;
                y += rowHeight + gap;
            }
            SetSourceRect(
                item.Rect,
                Mathf.RoundToInt(x),
                Mathf.RoundToInt(y),
                Mathf.RoundToInt(width),
                Mathf.RoundToInt(rowHeight)
            );
            x += width + gap;
        }
        return items.Count == 0 ? 0 : y + rowHeight;
    }

    /// <summary>
    /// Applies the shared centered presentation used by editable menu numbers.
    /// </summary>
    /// <param name="input">The input field to configure.</param>
    /// <param name="color">The normal text color.</param>
    /// <param name="fontSize">The source-space font size.</param>
    /// <param name="horizontalInset">The horizontal viewport inset.</param>
    /// <param name="verticalInset">The vertical viewport inset.</param>
    public static void ConfigureCenteredNumericInput(
        TMP_InputField input,
        Color color,
        float fontSize,
        int horizontalInset,
        int verticalInset
    )
    {
        if (input == null)
            throw new ArgumentNullException(nameof(input));
        if (input.textViewport == null)
            throw new MissingReferenceException($"{input.name} is missing its text viewport.");

        RectTransform inputRect = (RectTransform)input.transform;
        if (
            inputRect.rect.width - horizontalInset * 2 <= 0f
            || inputRect.rect.height - verticalInset * 2 <= 0f
        )
            throw new ArgumentOutOfRangeException(
                nameof(horizontalInset),
                "Numeric-input insets must leave a positive viewport."
            );

        SetStretchRect(input.textViewport, horizontalInset, verticalInset);
        ConfigureCenteredInputText(input.textComponent, color, fontSize);
        if (input.placeholder is TMP_Text placeholder)
            ConfigureCenteredInputText(placeholder, color, fontSize);
    }

    /// <summary>
    /// Applies stable local geometry and typography to one input text component.
    /// </summary>
    /// <param name="text">The input text or placeholder.</param>
    /// <param name="color">The normal text color.</param>
    /// <param name="fontSize">The source-space font size.</param>
    private static void ConfigureCenteredInputText(TMP_Text text, Color color, float fontSize)
    {
        if (text == null)
            return;

        text.color = color;
        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        SetStretchRect(text.rectTransform, 0, 0);
    }

    /// <summary>
    /// Stretches a child rectangle inside its parent with symmetric source-space insets.
    /// </summary>
    /// <param name="rect">The child rectangle to configure.</param>
    /// <param name="horizontalInset">The left and right inset.</param>
    /// <param name="verticalInset">The top and bottom inset.</param>
    private static void SetStretchRect(RectTransform rect, int horizontalInset, int verticalInset)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(horizontalInset, verticalInset);
        rect.offsetMax = new Vector2(-horizontalInset, -verticalInset);
    }

    /// <summary>
    /// Applies the shared menu-section heading presentation to a text field.
    /// </summary>
    /// <param name="heading">The heading to style.</param>
    /// <param name="caption">The heading caption.</param>
    /// <param name="accent">The menu accent color.</param>
    public static void ConfigureMenuSectionHeading(TMP_Text heading, string caption, Color accent)
    {
        heading.text = caption;
        heading.color = accent;
        heading.fontSize = 13f;
        heading.fontStyle = FontStyles.Normal;
        heading.enableAutoSizing = false;
        heading.alignment = TextAlignmentOptions.MidlineLeft;
        heading.textWrappingMode = TextWrappingModes.NoWrap;
        heading.overflowMode = TextOverflowModes.Overflow;
    }

    /// <summary>
    /// Assigns an image texture and sizes it from the texture's source dimensions.
    /// </summary>
    /// <param name="image">The image to update.</param>
    /// <param name="texture">The texture to display.</param>
    /// <param name="x">The source-space horizontal position.</param>
    /// <param name="y">The source-space vertical position.</param>
    public static void SetImage(RawImage image, Texture texture, int x, int y)
    {
        Vector2Int size = GetTextureSourceSize(texture);
        int width = size.x;
        int height = size.y;
        SetImage(image, texture, x, y, width, height);
    }

    /// <summary>
    /// Assigns an image texture and explicit source-space bounds.
    /// </summary>
    /// <param name="image">The image to update.</param>
    /// <param name="texture">The texture to display.</param>
    /// <param name="x">The source-space horizontal position.</param>
    /// <param name="y">The source-space vertical position.</param>
    /// <param name="width">The source-space width.</param>
    /// <param name="height">The source-space height.</param>
    public static void SetImage(
        RawImage image,
        Texture texture,
        int x,
        int y,
        int width,
        int height
    )
    {
        SetImageTexture(image, texture);
        if (texture != null)
            SetSourceRect(image.rectTransform, x, y, width, height);
    }

    /// <summary>
    /// Assigns a noninteractive texture and synchronizes image visibility.
    /// </summary>
    /// <param name="image">The image to update.</param>
    /// <param name="texture">The texture to display.</param>
    public static void SetImageTexture(RawImage image, Texture texture)
    {
        image.texture = texture;
        image.enabled = texture != null;
        image.gameObject.SetActive(texture != null);
        image.raycastTarget = false;
    }

    /// <summary>
    /// Centers a texture region at the largest size that fits the slot, preserving its aspect ratio.
    /// </summary>
    /// <param name="image">The image to update.</param>
    /// <param name="texture">The texture to display.</param>
    /// <param name="crop">Visible pixels measured from the bottom left, or empty to fill the slot with the full texture.</param>
    /// <param name="slot">The available rectangle in source coordinates.</param>
    public static void SetCroppedImage(RawImage image, Texture texture, RectInt crop, RectInt slot)
    {
        Rect uv = new(0, 0, 1, 1);
        if (texture != null && crop.width > 0 && crop.height > 0)
        {
            uv = new Rect(
                crop.x / (float)texture.width,
                crop.y / (float)texture.height,
                crop.width / (float)texture.width,
                crop.height / (float)texture.height
            );
            float scale = Mathf.Min(
                slot.width / (float)crop.width,
                slot.height / (float)crop.height
            );
            int width = Mathf.Max(1, Mathf.RoundToInt(crop.width * scale));
            int height = Mathf.Max(1, Mathf.RoundToInt(crop.height * scale));
            slot = new RectInt(
                slot.x + (slot.width - width) / 2,
                slot.y + (slot.height - height) / 2,
                width,
                height
            );
        }
        image.uvRect = uv;
        SetImage(image, texture, slot.x, slot.y, slot.width, slot.height);
    }

    /// <summary>
    /// Fits and centers a texture within a source-space slot.
    /// </summary>
    /// <param name="image">The image to update.</param>
    /// <param name="texture">The texture to display.</param>
    /// <param name="slot">The available source-space slot.</param>
    public static void SetCenteredImage(RawImage image, Texture texture, RectInt slot)
    {
        SetImageTexture(image, texture);
        if (texture == null)
            return;

        RectInt rect = GetFittedImageRect(new Vector2Int(texture.width, texture.height), slot);
        SetSourceRect(image.rectTransform, rect.x, rect.y, rect.width, rect.height);
    }

    /// <summary>
    /// Fits and horizontally centers a texture while preserving the slot's top coordinate.
    /// </summary>
    /// <param name="image">The image to update.</param>
    /// <param name="texture">The texture to display.</param>
    /// <param name="slot">The available source-space slot.</param>
    public static void SetHorizontallyCenteredImage(RawImage image, Texture texture, RectInt slot)
    {
        SetImageTexture(image, texture);
        if (texture == null)
            return;

        Vector2Int size = GetFittedImageSize(texture, slot);
        SetSourceRect(
            image.rectTransform,
            slot.x + (slot.width - size.x) / 2,
            slot.y,
            size.x,
            size.y
        );
    }

    /// <summary>
    /// Assigns an interactive texture and synchronizes image visibility and raycasting.
    /// </summary>
    /// <param name="image">The image to update.</param>
    /// <param name="texture">The texture to display.</param>
    public static void SetInteractiveImageTexture(RawImage image, Texture texture)
    {
        image.texture = texture;
        image.enabled = texture != null;
        image.gameObject.SetActive(texture != null);
        image.raycastTarget = texture != null;
    }

    /// <summary>
    /// Preserves an image's authored right edge while resizing it to a texture.
    /// </summary>
    /// <param name="image">The image to resize.</param>
    /// <param name="texture">The displayed texture.</param>
    /// <param name="authoredBounds">The original slot bounds, when already captured by its view.</param>
    public static void SetRightAlignedImageSize(
        RawImage image,
        Texture texture,
        RectInt? authoredBounds = null
    )
    {
        if (image == null || texture == null)
            return;

        RectInt authoredRect = authoredBounds ?? GetSourceRect(image.rectTransform);
        Vector2Int size = GetTextureSourceSize(texture);
        if (size.x <= 0 || size.y <= 0)
            size = authoredRect.size;

        SetSourceRect(
            image.rectTransform,
            authoredRect.x + authoredRect.width - size.x,
            authoredRect.y,
            size.x,
            size.y
        );
    }

    /// <summary>
    /// Assigns dynamic text content without changing authored color, typography, or bounds.
    /// </summary>
    /// <param name="text">The text component to update.</param>
    /// <param name="value">The displayed value.</param>
    public static void SetTextContent(TextMeshProUGUI text, string value)
    {
        text.text = value ?? string.Empty;
        text.raycastTarget = false;
        text.gameObject.SetActive(true);
    }

    /// <summary>
    /// Assigns dynamic text content and color without changing authored typography or bounds.
    /// </summary>
    /// <param name="text">The text component to update.</param>
    /// <param name="value">The displayed value.</param>
    /// <param name="color">The displayed color.</param>
    public static void SetTextContent(TextMeshProUGUI text, string value, Color32 color)
    {
        SetTextContent(text, value);
        text.color = color;
    }

    /// <summary>
    /// Copies authored typography from a template and applies explicit source-space bounds.
    /// </summary>
    /// <param name="text">The text component to update.</param>
    /// <param name="template">The authored typography template.</param>
    /// <param name="value">The displayed value.</param>
    /// <param name="color">The displayed color.</param>
    /// <param name="rect">The displayed source-space bounds.</param>
    public static void SetTemplateText(
        TextMeshProUGUI text,
        TextMeshProUGUI template,
        string value,
        Color32 color,
        RectInt rect
    )
    {
        SetTextContent(text, value, color);
        text.fontSize = template.fontSize;
        text.textWrappingMode = template.textWrappingMode;
        text.overflowMode = template.overflowMode;
        text.maskable = template.maskable;
        text.alignment = template.alignment;
        SetSourceRect(text.rectTransform, rect.x, rect.y, rect.width, rect.height);
    }

    /// <summary>
    /// Copies authored typography and bounds from a template.
    /// </summary>
    /// <param name="text">The text component to update.</param>
    /// <param name="template">The authored typography and bounds template.</param>
    /// <param name="value">The displayed value.</param>
    /// <param name="color">The displayed color.</param>
    public static void SetTemplateText(
        TextMeshProUGUI text,
        TextMeshProUGUI template,
        string value,
        Color32 color
    )
    {
        SetTextContent(text, value, color);
        text.fontSize = template.fontSize;
        text.textWrappingMode = template.textWrappingMode;
        text.overflowMode = template.overflowMode;
        text.maskable = template.maskable;
        text.alignment = template.alignment;
        CopySourceRect(text.rectTransform, template.rectTransform);
    }

    /// <summary>
    /// Wraps multiline text at word boundaries using authored TextMesh Pro metrics.
    /// </summary>
    /// <param name="template">The authored typography used to measure each candidate line.</param>
    /// <param name="text">The source text to wrap.</param>
    /// <param name="maximumWidth">The maximum measured line width.</param>
    /// <returns>The normalized and wrapped display lines.</returns>
    public static List<string> WrapText(TextMeshProUGUI template, string text, int maximumWidth)
    {
        if (template == null)
            throw new ArgumentNullException(nameof(template));
        if (maximumWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumWidth));

        List<string> lines = new List<string>();
        if (string.IsNullOrEmpty(text))
            return lines;

        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] sourceLines = normalized.Split('\n');
        for (int index = 0; index < sourceLines.Length; index++)
            AppendWrappedLine(lines, template, sourceLines[index], maximumWidth);

        return lines;
    }

    /// <summary>
    /// Applies dynamic text content, typography, alignment, and source-space bounds.
    /// </summary>
    /// <param name="textField">The text component to update.</param>
    /// <param name="text">The displayed value.</param>
    /// <param name="x">The source-space horizontal reference position.</param>
    /// <param name="y">The source-space vertical position.</param>
    /// <param name="width">The source-space width.</param>
    /// <param name="height">The source-space height.</param>
    /// <param name="color">The displayed color.</param>
    /// <param name="fontSize">The source-space font size.</param>
    /// <param name="anchor">The text alignment.</param>
    public static void SetText(
        TextMeshProUGUI textField,
        string text,
        int x,
        int y,
        int width,
        int height,
        Color32 color,
        int fontSize,
        TextAnchor anchor
    )
    {
        textField.text = text ?? string.Empty;
        textField.color = color;
        textField.fontSize = fontSize;
        textField.textWrappingMode = TextWrappingModes.NoWrap;
        textField.overflowMode = TextOverflowModes.Overflow;
        textField.maskable = true;
        textField.raycastTarget = false;
        textField.alignment = GetTextAlignment(anchor);
        textField.gameObject.SetActive(true);
        SetSourceRect(textField.rectTransform, GetAlignedX(x, width, anchor), y, width, height);
    }

    /// <summary>
    /// Converts a horizontal alignment reference into a top-left rectangle coordinate.
    /// </summary>
    /// <param name="x">The horizontal reference position.</param>
    /// <param name="width">The rectangle width.</param>
    /// <param name="anchor">The requested text alignment.</param>
    /// <returns>The rectangle's left coordinate.</returns>
    public static int GetAlignedX(int x, int width, TextAnchor anchor)
    {
        return anchor is TextAnchor.UpperCenter or TextAnchor.MiddleCenter ? x - width / 2 : x;
    }

    /// <summary>
    /// Applies a fixed top-left source-space rectangle.
    /// </summary>
    /// <param name="rect">The transform to update.</param>
    /// <param name="x">The left coordinate.</param>
    /// <param name="y">The top coordinate.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    public static void SetSourceRect(RectTransform rect, int x, int y, int width, int height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        rect.localScale = Vector3.one;
        InterfaceLayerBinding.RecordSourceLayout(rect);
    }

    /// <summary>
    /// Applies a fixed top-left source-space position without changing size.
    /// </summary>
    /// <param name="rect">The transform to update.</param>
    /// <param name="x">The left coordinate.</param>
    /// <param name="y">The top coordinate.</param>
    public static void SetSourcePosition(RectTransform rect, int x, int y)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.localScale = Vector3.one;
        InterfaceLayerBinding.RecordSourceLayout(rect, resized: false);
    }

    /// <summary>
    /// Copies source-space anchors, pivot, position, and size between transforms.
    /// </summary>
    /// <param name="target">The transform to update.</param>
    /// <param name="source">The authored transform to copy.</param>
    public static void CopySourceRect(RectTransform target, RectTransform source)
    {
        target.anchorMin = source.anchorMin;
        target.anchorMax = source.anchorMax;
        target.pivot = source.pivot;
        target.anchoredPosition = source.anchoredPosition;
        target.sizeDelta = source.sizeDelta;
        target.localScale = Vector3.one;
        InterfaceLayerBinding.RecordSourceLayout(target);
    }

    /// <summary>
    /// Stretches a transform to all edges of its parent.
    /// </summary>
    /// <param name="rect">The transform to update.</param>
    public static void SetStretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
        InterfaceLayerBinding.RecordSourceLayout(rect);
    }

    /// <summary>
    /// Anchors a fixed-height rectangle to the parent's top edge.
    /// </summary>
    /// <param name="rect">The transform to update.</param>
    /// <param name="left">The left inset.</param>
    /// <param name="top">The top inset.</param>
    /// <param name="right">The right inset.</param>
    /// <param name="height">The height.</param>
    public static void SetTopStretchRect(
        RectTransform rect,
        int left,
        int top,
        int right,
        int height
    )
    {
        rect.anchorMin = Vector2.up;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(left, -top - height);
        rect.offsetMax = new Vector2(-right, -top);
        rect.localScale = Vector3.one;
        InterfaceLayerBinding.RecordSourceLayout(rect);
    }

    /// <summary>
    /// Anchors a fixed-height rectangle to the parent's bottom edge.
    /// </summary>
    /// <param name="rect">The transform to update.</param>
    /// <param name="left">The left inset.</param>
    /// <param name="bottom">The bottom inset.</param>
    /// <param name="right">The right inset.</param>
    /// <param name="height">The height.</param>
    public static void SetBottomStretchRect(
        RectTransform rect,
        int left,
        int bottom,
        int right,
        int height
    )
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.right;
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, bottom + height);
        rect.localScale = Vector3.one;
        InterfaceLayerBinding.RecordSourceLayout(rect);
    }

    /// <summary>
    /// Anchors a fixed-width rectangle to the parent's left edge.
    /// </summary>
    /// <param name="rect">The transform to update.</param>
    /// <param name="left">The left inset.</param>
    /// <param name="top">The top inset.</param>
    /// <param name="bottom">The bottom inset.</param>
    /// <param name="width">The width.</param>
    public static void SetLeftStretchRect(
        RectTransform rect,
        int left,
        int top,
        int bottom,
        int width
    )
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.up;
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(left + width, -top);
        rect.localScale = Vector3.one;
        InterfaceLayerBinding.RecordSourceLayout(rect);
    }

    /// <summary>
    /// Anchors a fixed-width rectangle to the parent's right edge.
    /// </summary>
    /// <param name="rect">The transform to update.</param>
    /// <param name="right">The right inset.</param>
    /// <param name="top">The top inset.</param>
    /// <param name="bottom">The bottom inset.</param>
    /// <param name="width">The width.</param>
    public static void SetRightStretchRect(
        RectTransform rect,
        int right,
        int top,
        int bottom,
        int width
    )
    {
        rect.anchorMin = Vector2.right;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(-right - width, bottom);
        rect.offsetMax = new Vector2(-right, -top);
        rect.localScale = Vector3.one;
        InterfaceLayerBinding.RecordSourceLayout(rect);
    }

    /// <summary>
    /// Anchors a fixed-size rectangle to the parent's top-right corner.
    /// </summary>
    /// <param name="rect">The transform to update.</param>
    /// <param name="right">The right inset.</param>
    /// <param name="top">The top inset.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    public static void SetTopRightRect(
        RectTransform rect,
        int right,
        int top,
        int width,
        int height
    )
    {
        rect.anchorMin = Vector2.one;
        rect.anchorMax = Vector2.one;
        rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(-right, -top);
        rect.sizeDelta = new Vector2(width, height);
        rect.localScale = Vector3.one;
        InterfaceLayerBinding.RecordSourceLayout(rect);
    }

    /// <summary>
    /// Reads a top-left source-space rectangle from an authored transform.
    /// </summary>
    /// <param name="rect">The transform to inspect.</param>
    /// <returns>The source-space rectangle.</returns>
    public static RectInt GetSourceRect(RectTransform rect)
    {
        return new RectInt(
            Mathf.RoundToInt(rect.anchoredPosition.x),
            Mathf.RoundToInt(-rect.anchoredPosition.y),
            Mathf.RoundToInt(rect.sizeDelta.x),
            Mathf.RoundToInt(rect.sizeDelta.y)
        );
    }

    /// <summary>
    /// Measures an authored source rectangle relative to an ancestor's coordinate space.
    /// </summary>
    /// <param name="rect">The authored rectangle.</param>
    /// <param name="ancestor">The ancestor defining the coordinate origin.</param>
    /// <returns>The rectangle in the ancestor's source coordinates.</returns>
    public static RectInt GetSourceRect(RectTransform rect, Transform ancestor)
    {
        RectInt bounds = GetSourceRect(rect);
        for (Transform parent = rect.parent; parent != ancestor; parent = parent.parent)
            bounds.position += GetSourceRect((RectTransform)parent).position;
        return bounds;
    }

    /// <summary>
    /// Computes the background region covered by an image in the same source coordinate space.
    /// </summary>
    /// <param name="image">The image bounds.</param>
    /// <param name="background">The background bounds.</param>
    /// <returns>The normalized background sample rectangle.</returns>
    public static Rect GetBackgroundUv(RectInt image, RectInt background) =>
        new(
            (image.x - background.x) / (float)background.width,
            1f - (image.yMax - background.y) / (float)background.height,
            image.width / (float)background.width,
            image.height / (float)background.height
        );

    /// <summary>
    /// Resolves the usable source-space dimensions of an authored transform.
    /// </summary>
    /// <param name="rect">The transform to measure.</param>
    /// <returns>The positive source-space dimensions, or zero for an invalid transform.</returns>
    public static Vector2Int GetSourceSize(RectTransform rect)
    {
        if (rect == null)
            return Vector2Int.zero;

        int width = Mathf.RoundToInt(rect.sizeDelta.x);
        int height = Mathf.RoundToInt(rect.sizeDelta.y);
        if (width <= 0)
            width = Mathf.RoundToInt(rect.rect.width);
        if (height <= 0)
            height = Mathf.RoundToInt(rect.rect.height);

        return width > 0 && height > 0 ? new Vector2Int(width, height) : Vector2Int.zero;
    }

    /// <summary>
    /// Converts a pointer event into top-left source-space coordinates within an authored surface.
    /// </summary>
    /// <param name="surface">The source-space surface.</param>
    /// <param name="eventData">The pointer event to convert.</param>
    /// <param name="sourcePosition">Receives the bounded source-space position.</param>
    /// <returns>True when the pointer lies within a surface with valid dimensions.</returns>
    public static bool TryGetSourcePosition(
        RectTransform surface,
        PointerEventData eventData,
        out Vector2Int sourcePosition
    )
    {
        sourcePosition = Vector2Int.zero;
        return eventData != null
            && TryGetSourcePosition(
                surface,
                eventData.position,
                eventData.pressEventCamera,
                out sourcePosition
            );
    }

    /// <summary>
    /// Converts a screen position into top-left source-space coordinates within an authored surface.
    /// </summary>
    /// <param name="surface">The source-space surface.</param>
    /// <param name="screenPosition">The screen-space position to convert.</param>
    /// <param name="camera">The camera associated with the pointer event.</param>
    /// <param name="sourcePosition">Receives the bounded source-space position.</param>
    /// <returns>True when the position lies within a surface with valid dimensions.</returns>
    public static bool TryGetSourcePosition(
        RectTransform surface,
        Vector2 screenPosition,
        Camera camera,
        out Vector2Int sourcePosition
    )
    {
        sourcePosition = Vector2Int.zero;
        if (
            surface == null
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                surface,
                screenPosition,
                camera,
                out Vector2 localPosition
            )
        )
            return false;

        Vector2Int size = GetSourceSize(surface);
        if (size == Vector2Int.zero)
            return false;

        sourcePosition = new Vector2Int(
            Mathf.RoundToInt(localPosition.x + size.x / 2f),
            Mathf.RoundToInt(size.y / 2f - localPosition.y)
        );
        return sourcePosition.x >= 0
            && sourcePosition.x < size.x
            && sourcePosition.y >= 0
            && sourcePosition.y < size.y;
    }

    /// <summary>
    /// Fits a texture within a source-space slot without enlarging it.
    /// </summary>
    /// <param name="texture">The texture to measure.</param>
    /// <param name="slot">The available source-space slot.</param>
    /// <returns>The fitted source-space size.</returns>
    public static Vector2Int GetFittedImageSize(Texture texture, RectInt slot)
    {
        if (texture == null)
            return Vector2Int.zero;
        return GetFittedImageSize(new Vector2Int(texture.width, texture.height), slot);
    }

    /// <summary>
    /// Fits authored or generated pixel dimensions within a source-space slot without enlarging them.
    /// </summary>
    /// <param name="pixels">The image's pixel dimensions.</param>
    /// <param name="slot">The available source-space slot.</param>
    /// <returns>The fitted source-space size.</returns>
    public static Vector2Int GetFittedImageSize(Vector2Int pixels, RectInt slot)
    {
        if (pixels.x <= 0 || pixels.y <= 0 || slot.width <= 0 || slot.height <= 0)
            return Vector2Int.zero;
        Vector2Int sourceSize = new(ToSourceUnits(pixels.x), ToSourceUnits(pixels.y));
        if (sourceSize.x <= 0 || sourceSize.y <= 0)
            return Vector2Int.zero;

        float scale = Mathf.Min(
            1f,
            slot.width / (float)sourceSize.x,
            slot.height / (float)sourceSize.y
        );
        return new Vector2Int(
            Mathf.Max(1, Mathf.RoundToInt(sourceSize.x * scale)),
            Mathf.Max(1, Mathf.RoundToInt(sourceSize.y * scale))
        );
    }

    /// <summary>
    /// Fits an image within its source-space slot and optionally centers it.
    /// </summary>
    /// <param name="pixels">The image's pixel dimensions.</param>
    /// <param name="slot">The available source-space slot.</param>
    /// <param name="center">Whether to center the image within the slot.</param>
    /// <returns>The image's source-space drawing rectangle.</returns>
    public static RectInt GetFittedImageRect(Vector2Int pixels, RectInt slot, bool center = true)
    {
        Vector2Int size = GetFittedImageSize(pixels, slot);
        return new RectInt(
            slot.x + (center ? (slot.width - size.x) / 2 : 0),
            slot.y + (center ? (slot.height - size.y) / 2 : 0),
            size.x,
            size.y
        );
    }

    /// <summary>
    /// Converts a texture's pixel dimensions into source-space units.
    /// </summary>
    /// <param name="texture">The texture to measure.</param>
    /// <returns>The source-space texture size.</returns>
    public static Vector2Int GetTextureSourceSize(Texture texture)
    {
        if (texture == null)
            return Vector2Int.zero;

        return new Vector2Int(ToSourceUnits(texture.width), ToSourceUnits(texture.height));
    }

    /// <summary>
    /// Converts a texture's pixel width into source-space units.
    /// </summary>
    /// <param name="texture">The texture to measure.</param>
    /// <returns>The source-space texture width.</returns>
    public static int GetTextureSourceWidth(Texture texture)
    {
        return texture == null ? 0 : ToSourceUnits(texture.width);
    }

    /// <summary>
    /// Converts a texture's pixel height into source-space units.
    /// </summary>
    /// <param name="texture">The texture to measure.</param>
    /// <returns>The source-space texture height.</returns>
    public static int GetTextureSourceHeight(Texture texture)
    {
        return texture == null ? 0 : ToSourceUnits(texture.height);
    }

    /// <summary>
    /// Converts HD texture pixels into source-space units.
    /// </summary>
    /// <param name="texturePixels">The texture dimension in pixels.</param>
    /// <returns>The corresponding source-space dimension.</returns>
    public static int ToSourceUnits(int texturePixels)
    {
        if (texturePixels <= 0)
            return 0;

        return Mathf.Max(1, Mathf.RoundToInt(texturePixels / HdPixelsPerSourceUnit));
    }

    /// <summary>
    /// Creates drag-preview geometry relative to the source rectangle under the pointer.
    /// </summary>
    /// <param name="texture">The preview texture.</param>
    /// <param name="sourceRect">The source-space preview rectangle.</param>
    /// <param name="sourceX">The source-space pointer x-coordinate.</param>
    /// <param name="sourceY">The source-space pointer y-coordinate.</param>
    /// <returns>The drag preview, or null when no drawable preview exists.</returns>
    public static DragPreview CreateDragPreview(
        Texture texture,
        RectInt sourceRect,
        int sourceX,
        int sourceY
    )
    {
        if (texture == null || sourceRect.width <= 0 || sourceRect.height <= 0)
            return null;

        return new DragPreview(
            new[] { new DragPreviewImage(texture, sourceRect) },
            sourceX,
            sourceY
        );
    }

    /// <summary>
    /// Creates drag-preview geometry from ordered source-space image layers.
    /// </summary>
    /// <param name="images">The candidate image layers in rendering order.</param>
    /// <param name="sourceX">The source-space pointer x-coordinate.</param>
    /// <param name="sourceY">The source-space pointer y-coordinate.</param>
    /// <returns>The drawable drag preview, or null when no valid image layer exists.</returns>
    public static DragPreview CreateDragPreview(
        IReadOnlyList<DragPreviewImage> images,
        int sourceX,
        int sourceY
    )
    {
        if (images == null)
            return null;

        List<DragPreviewImage> drawableImages = new List<DragPreviewImage>();
        for (int index = 0; index < images.Count; index++)
        {
            DragPreviewImage image = images[index];
            if (image.Texture != null && image.Bounds.width > 0 && image.Bounds.height > 0)
                drawableImages.Add(image);
        }

        return drawableImages.Count > 0 ? new DragPreview(drawableImages, sourceX, sourceY) : null;
    }

    /// <summary>
    /// Appends one measured source line while preserving tabular rows.
    /// </summary>
    /// <param name="lines">The destination display lines.</param>
    /// <param name="template">The authored typography used for measurement.</param>
    /// <param name="sourceLine">The source line to append.</param>
    /// <param name="maximumWidth">The maximum measured line width.</param>
    private static void AppendWrappedLine(
        List<string> lines,
        TextMeshProUGUI template,
        string sourceLine,
        int maximumWidth
    )
    {
        sourceLine ??= string.Empty;
        if (sourceLine.IndexOf('\t') >= 0)
        {
            lines.Add(sourceLine);
            return;
        }

        string[] words = sourceLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string normalizedLine = string.Join(" ", words);
        if (template.GetPreferredValues(normalizedLine).x <= maximumWidth)
        {
            lines.Add(normalizedLine);
            return;
        }

        string line = words[0];
        for (int index = 1; index < words.Length; index++)
        {
            string word = words[index];
            string candidate = line.Length == 0 ? word : line + " " + word;
            if (template.GetPreferredValues(candidate).x > maximumWidth)
            {
                lines.Add(line);
                line = word;
            }
            else
            {
                line = candidate;
            }
        }

        if (line.Length > 0)
            lines.Add(line);
    }

    /// <summary>
    /// Maps a Unity text anchor to its TextMesh Pro alignment.
    /// </summary>
    /// <param name="anchor">The Unity text anchor.</param>
    /// <returns>The corresponding TextMesh Pro alignment.</returns>
    private static TextAlignmentOptions GetTextAlignment(TextAnchor anchor)
    {
        return anchor switch
        {
            TextAnchor.UpperCenter => TextAlignmentOptions.Top,
            TextAnchor.MiddleCenter => TextAlignmentOptions.Center,
            TextAnchor.UpperRight => TextAlignmentOptions.TopRight,
            TextAnchor.MiddleRight => TextAlignmentOptions.Right,
            TextAnchor.LowerLeft => TextAlignmentOptions.BottomLeft,
            _ => TextAlignmentOptions.TopLeft,
        };
    }

    /// <summary>
    /// Fits a row and its label to the viewport while retaining the prefab's text margins.
    /// </summary>
    /// <param name="row">The row receiving pointer events.</param>
    /// <param name="label">The text whose right edge follows the row.</param>
    /// <param name="width">The available viewport width.</param>
    /// <param name="rightInset">The original right margin retained across resizes.</param>
    internal static void FitRowWidth(
        RectTransform row,
        RectTransform label,
        float width,
        ref float? rightInset
    )
    {
        RectInt rect = GetSourceRect(label);
        rightInset ??= row.rect.width - rect.xMax;
        row.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(1f, width));
        label.SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal,
            Mathf.Max(1f, width - rect.x - rightInset.Value)
        );
    }
}
