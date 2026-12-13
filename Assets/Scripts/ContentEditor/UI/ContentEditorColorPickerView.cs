using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Edits one authored color through a live sample, hexadecimal input, and color wheel.
/// </summary>
public sealed class ContentEditorColorPickerView : MonoBehaviour
{
    [SerializeField]
    private TextMeshProUGUI title;

    [SerializeField]
    private TextMeshProUGUI description;

    [SerializeField]
    private HelpTooltipView help;

    [SerializeField]
    private RawImage sample;

    [SerializeField]
    private TMP_InputField hexInput;

    [SerializeField]
    private ContentEditorColorWheel colorWheel;

    [SerializeField]
    private Slider brightnessSlider;

    [SerializeField]
    private TextMeshProUGUI brightnessValue;

    [SerializeField]
    private TextMeshProUGUI error;

    [SerializeField]
    private UICheckboxView primaryColorLink;

    private ContentPackEditorField field;
    private Action<ContentPackEditorField, string> submitted;
    private Action changed;
    private Texture2D artwork;
    private Texture2D tintMask;
    private Color? fallbackColor;
    private Color? previewColor;
    private string acceptedHex;
    private Color primaryColor;
    private bool linked;
    private bool bound;
    private bool rendering;

    /// <summary>
    /// Gets the authored color represented by this card.
    /// </summary>
    public ContentPackEditorField Field => this.field;
    internal ContentPackEditorField LinkField { get; private set; }
    internal bool HasDraft =>
        isActiveAndEnabled && field != null && !linked && hexInput.text != acceptedHex;

    private bool RetainsOpacity =>
        this.field.IsProjectileColor
        || this.field.IsFactionColor
        || this.field.Container?.Name == nameof(FactionTheme.GalacticInformationDisplay)
            && this.field.MemberName == nameof(GalacticInformationDisplayTheme.BackgroundColorHex);

    /// <summary>
    /// Connects the authored controls before the first render.
    /// </summary>
    private void Awake() => BindControls();

    /// <summary>
    /// Displays one color and its representative tinted interface mask.
    /// </summary>
    /// <param name="value">The color field.</param>
    /// <param name="sampleTextures">The source artwork and its alpha mask for tint previews.</param>
    /// <param name="defaultColor">The effective fallback tint, or null to use the artwork colors.</param>
    /// <param name="link">The optional link field and its effective state and color.</param>
    /// <param name="onSubmitted">The validated color submission.</param>
    /// <param name="onChanged">The notification after a successful change.</param>
    public void Render(
        ContentPackEditorField value,
        (Texture2D Artwork, Texture2D Mask) sampleTextures,
        Color? defaultColor,
        (ContentPackEditorField Field, bool Linked, Color Primary) link,
        Action<ContentPackEditorField, string> onSubmitted,
        Action onChanged
    )
    {
        string draft =
            field != null
            && field.Record == value?.Record
            && field.MemberName == value.MemberName
            && hexInput.text != acceptedHex
                ? hexInput.text
                : null;
        string draftError = draft == null ? null : error.text;
        field = value ?? throw new ArgumentNullException(nameof(value));
        submitted = onSubmitted ?? throw new ArgumentNullException(nameof(onSubmitted));
        changed = onChanged;
        (artwork, tintMask) = sampleTextures;
        fallbackColor = defaultColor;
        LinkField = link.Field;
        primaryColor = link.Primary;
        linked = link.Linked;
        BindControls();
        title.text = field.Caption;
        description.text = field.HelpText;
        help.Configure(description.text, hexInput, title.font);
        RenderLink();
        RenderAcceptedValue();
        if (draft != null && !linked)
        {
            hexInput.SetTextWithoutNotify(draft);
            PreviewHexColor(draft);
            error.text = draftError;
        }
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Places the preview and controls together, stacking fields in a narrow card.
    /// </summary>
    /// <param name="x">The card's left edge in form coordinates.</param>
    /// <param name="y">The card's top edge in form coordinates.</param>
    /// <param name="width">The available card width.</param>
    /// <returns>The height occupied by the card.</returns>
    public int SetLayout(float x, float y, float width)
    {
        const int inset = 16;
        const int gap = 16;
        const int linkWidth = 180;
        bool compact = field.IsProjectileColor;
        int cardWidth = Mathf.RoundToInt(width);
        int innerWidth = Mathf.Max(1, cardWidth - 2 * inset);
        bool linkBesideTitle = LinkField != null && innerWidth >= 400;
        int titleWidth = linkBesideTitle ? innerWidth - linkWidth - gap : innerWidth;
        bool showHelp = compact && !string.IsNullOrWhiteSpace(description.text);
        if (showHelp)
            titleWidth -= Mathf.CeilToInt(((RectTransform)help.transform).rect.width) + 4;
        int titleHeight = Mathf.Max(
            26,
            Mathf.CeilToInt(title.GetPreferredValues(titleWidth, float.PositiveInfinity).y)
        );
        int top = 10;
        UILayout.SetSourceRect(title.rectTransform, inset, top, titleWidth, titleHeight);
        help.gameObject.SetActive(showHelp);
        if (showHelp)
            help.PositionBeside(title, inset, top);
        if (LinkField != null)
            UILayout.SetSourceRect(
                (RectTransform)primaryColorLink.transform,
                linkBesideTitle ? cardWidth - inset - linkWidth : inset,
                linkBesideTitle ? top : top + titleHeight + 4,
                Mathf.Min(linkWidth, innerWidth),
                26
            );
        top += titleHeight + 6;
        if (LinkField != null && !linkBesideTitle)
            top += 30;

        description.gameObject.SetActive(!compact && !string.IsNullOrWhiteSpace(description.text));
        if (description.gameObject.activeSelf)
        {
            int height = Mathf.Max(
                26,
                Mathf.CeilToInt(
                    description.GetPreferredValues(innerWidth, float.PositiveInfinity).y
                ) + 2
            );
            UILayout.SetSourceRect(description.rectTransform, inset, top, innerWidth, height);
            top += height;
        }
        top += 6;

        int tile = Mathf.Clamp((innerWidth - gap) / 2, 1, compact ? 96 : 112);
        int tilesWidth = compact ? tile : 2 * tile + gap;
        int fieldsLeft = inset + tilesWidth + gap;
        bool fieldsBesideWheel = cardWidth - inset - fieldsLeft >= (compact ? 150 : 184);
        int fieldsTop = fieldsBesideWheel ? top : top + tile + gap;
        if (!fieldsBesideWheel)
            fieldsLeft = inset;
        int fieldsWidth = Mathf.Max(1, cardWidth - inset - fieldsLeft);
        int tilesLeft = fieldsBesideWheel ? inset : (cardWidth - tilesWidth) / 2;
        int swatchWidth = compact ? 34 : tile;
        UILayout.SetSourceRect(
            (RectTransform)sample.transform.parent,
            compact ? fieldsLeft + fieldsWidth - swatchWidth : tilesLeft,
            compact ? fieldsTop : top,
            swatchWidth,
            swatchWidth
        );
        UILayout.SetSourceRect(
            (RectTransform)colorWheel.transform,
            compact ? tilesLeft : tilesLeft + tile + gap,
            top,
            tile,
            tile
        );
        UILayout.SetSourceRect(
            (RectTransform)hexInput.transform,
            fieldsLeft,
            fieldsTop,
            compact ? Mathf.Max(1, fieldsWidth - swatchWidth - 8) : fieldsWidth,
            34
        );
        UILayout.SetSourceRect(
            (RectTransform)brightnessSlider.transform,
            fieldsLeft,
            fieldsTop + 42,
            fieldsWidth,
            28
        );
        UILayout.SetSourceRect(error.rectTransform, fieldsLeft, fieldsTop + 74, fieldsWidth, 36);
        int cardHeight = Mathf.Max(top + tile, fieldsTop + 110) + inset;
        UILayout.SetSourceRect(
            (RectTransform)transform,
            Mathf.RoundToInt(x),
            Mathf.RoundToInt(y),
            cardWidth,
            cardHeight
        );
        return cardHeight;
    }

    /// <summary>
    /// Releases project references before the pooled card is hidden.
    /// </summary>
    public void Clear()
    {
        field = null;
        LinkField = null;
        submitted = null;
        changed = null;
        artwork = null;
        tintMask = null;
        sample.texture = null;
        gameObject.SetActive(false);
    }

    /// <summary>
    /// Binds wheel, slider, input, and commit listeners once.
    /// </summary>
    private void BindControls()
    {
        if (bound)
            return;
        if (
            title == null
            || description == null
            || help == null
            || sample == null
            || hexInput == null
            || colorWheel == null
            || brightnessSlider == null
            || brightnessValue == null
            || error == null
            || primaryColorLink == null
        )
            throw new MissingReferenceException(name + " has incomplete color-picker references.");

        colorWheel.Configure(PreviewWheelColor, CommitControlColor);
        brightnessSlider.onValueChanged.AddListener(PreviewBrightnessColor);
        hexInput.onValueChanged.AddListener(PreviewHexColor);
        hexInput.onEndEdit.AddListener(CommitHexColor);
        primaryColorLink.ValueChanged += ChangePrimaryColorLink;
        ContentEditorSliderCommit relay =
            brightnessSlider.GetComponent<ContentEditorSliderCommit>();
        if (relay == null)
            throw new MissingReferenceException(name + " has no brightness commit relay.");
        relay.Configure(CommitControlColor);
        bound = true;
    }

    /// <summary>
    /// Restores the committed field value and synchronizes every picker control.
    /// </summary>
    private void RenderAcceptedValue()
    {
        rendering = true;
        try
        {
            string authored = field.Value?.Trim() ?? string.Empty;
            bool parsed = field.IsProjectileColor
                ? ColorUtility.TryParseHtmlString(field.Value, out Color configured)
                : TryParseColor(authored, out configured);
            bool invalid = !linked && authored.Length > 0 && !parsed;
            Color? color =
                linked ? primaryColor
                : parsed ? configured
                : fallbackColor;
            Color.RGBToHSV(
                color ?? Color.white,
                out float hue,
                out float saturation,
                out float brightness
            );
            colorWheel.SetValueWithoutNotify(hue, saturation, color.HasValue);
            brightnessSlider.SetValueWithoutNotify(brightness);
            acceptedHex =
                invalid ? authored
                : color.HasValue ? FormatColor(color.Value)
                : string.Empty;
            hexInput.SetTextWithoutNotify(acceptedHex);
            if (hexInput.placeholder is TMP_Text placeholder)
                placeholder.text =
                    color.HasValue ? "Hex color"
                    : field.IsProjectileColor ? "Automatic"
                    : "Artwork colors";
            ApplyPreview(color);
            if (invalid)
                error.text = "Invalid hex color.";
        }
        finally
        {
            rendering = false;
        }
    }

    /// <summary>
    /// Shows the link checkbox and makes linked color controls read-only.
    /// </summary>
    private void RenderLink()
    {
        primaryColorLink.gameObject.SetActive(LinkField != null);
        primaryColorLink.SetIsCheckedWithoutNotify(linked);
        colorWheel.enabled = !linked;
        colorWheel.GetComponent<RawImage>().color = linked ? new Color(1, 1, 1, 0.4f) : Color.white;
        brightnessSlider.interactable = !linked;
        hexInput.interactable = !linked;
    }

    /// <summary>
    /// Commits one explicit primary-color link choice and refreshes the card.
    /// </summary>
    /// <param name="value">Whether the card should follow the primary color.</param>
    private void ChangePrimaryColorLink(bool value)
    {
        if (LinkField == null)
            return;
        try
        {
            submitted(LinkField, value ? "true" : "false");
            linked = value;
            RenderLink();
            RenderAcceptedValue();
            changed?.Invoke();
        }
        catch (ArgumentException exception)
        {
            RenderLink();
            ShowError(exception.Message);
        }
    }

    /// <summary>
    /// Previews a valid hexadecimal draft without committing project data.
    /// </summary>
    /// <param name="value">The draft hexadecimal value.</param>
    private void PreviewHexColor(string value)
    {
        if (rendering || !TryParseColor(value, out Color color))
            return;
        rendering = true;
        try
        {
            Color.RGBToHSV(color, out float hue, out float saturation, out float brightness);
            colorWheel.SetValueWithoutNotify(hue, saturation);
            brightnessSlider.SetValueWithoutNotify(brightness);
            ApplyPreview(color);
        }
        finally
        {
            rendering = false;
        }
    }

    /// <summary>
    /// Previews the color represented by the wheel and current brightness.
    /// </summary>
    /// <param name="hue">The normalized wheel hue.</param>
    /// <param name="saturation">The normalized wheel saturation.</param>
    private void PreviewWheelColor(float hue, float saturation)
    {
        if (rendering)
            return;
        Color color = Color.HSVToRGB(hue, saturation, brightnessSlider.value);
        rendering = true;
        try
        {
            color.a = previewColor?.a ?? 1f;
            hexInput.SetTextWithoutNotify(FormatColor(color));
            ApplyPreview(color);
        }
        finally
        {
            rendering = false;
        }
    }

    /// <summary>
    /// Previews the color represented by the current wheel selection and brightness.
    /// </summary>
    /// <param name="brightness">The normalized brightness.</param>
    private void PreviewBrightnessColor(float brightness)
    {
        if (rendering)
            return;
        Color color = Color.HSVToRGB(colorWheel.Hue, colorWheel.Saturation, brightness);
        rendering = true;
        try
        {
            color.a = previewColor?.a ?? 1f;
            colorWheel.SetValueWithoutNotify(colorWheel.Hue, colorWheel.Saturation);
            hexInput.SetTextWithoutNotify(FormatColor(color));
            ApplyPreview(color);
        }
        finally
        {
            rendering = false;
        }
    }

    /// <summary>
    /// Commits the current control draft after a wheel or brightness gesture finishes.
    /// </summary>
    private void CommitControlColor() => CommitColor(hexInput.text);

    /// <summary>
    /// Commits a hexadecimal draft after editing ends.
    /// </summary>
    /// <param name="value">The proposed hexadecimal value.</param>
    private void CommitHexColor(string value) => CommitColor(value);

    /// <summary>
    /// Commits any draft still in the picker when the editor leaves or saves the form.
    /// </summary>
    /// <returns>Whether the color is valid and accepted.</returns>
    internal bool Commit() => CommitColor(hexInput.text);

    /// <summary>
    /// Restores the accepted color and clears the local edit history.
    /// </summary>
    internal void RevertDraft()
    {
        RenderAcceptedValue();
        hexInput.GetComponent<TextInputHistory>()?.ClearHistory();
    }

    /// <summary>
    /// Submits a valid tint or clears the authored color when the draft is blank.
    /// </summary>
    /// <param name="value">The proposed color.</param>
    /// <returns>Whether the color is valid and accepted.</returns>
    private bool CommitColor(string value)
    {
        if (field == null || rendering || linked)
            return true;
        if (field.IsProjectileColor && value == acceptedHex)
        {
            RenderAcceptedValue();
            return true;
        }

        string normalized;
        if (string.IsNullOrWhiteSpace(value))
            normalized = string.Empty;
        else if (TryParseColor(value, out Color color))
            normalized = FormatColor(color);
        else
        {
            ShowError(
                field.IsProjectileColor
                    ? "Enter a color such as #FF0000."
                    : "Enter a hexadecimal color such as FF0000."
            );
            return false;
        }

        string currentValue = normalized.Length == 0 ? field.Value : acceptedHex;
        if (string.Equals(normalized, currentValue, StringComparison.OrdinalIgnoreCase))
        {
            RenderAcceptedValue();
            return true;
        }

        try
        {
            submitted?.Invoke(field, normalized);
            RenderAcceptedValue();
            changed?.Invoke();
            return true;
        }
        catch (ArgumentException exception)
        {
            ShowError(exception.Message);
            return false;
        }
    }

    /// <summary>
    /// Shows the source artwork or applies the tint to its alpha mask.
    /// </summary>
    /// <param name="color">The color currently being previewed.</param>
    private void ApplyPreview(Color? color)
    {
        previewColor = color;
        Texture2D texture =
            (color.HasValue ? tintMask ?? artwork : artwork) ?? Texture2D.whiteTexture;
        if (sample.texture != texture)
        {
            sample.texture = texture;
            sample.GetComponent<AspectRatioFitter>().aspectRatio =
                (float)texture.width / texture.height;
        }
        sample.enabled = artwork != null || color.HasValue;
        Color tint = color ?? Color.white;
        if (!RetainsOpacity)
            tint.a = fallbackColor?.a ?? 1f;
        sample.color = tint;
        brightnessValue.text = color.HasValue
            ? Mathf.RoundToInt(brightnessSlider.value * 100f) + "%"
            : string.Empty;
        error.text = string.Empty;
    }

    /// <summary>
    /// Shows a validation error while leaving the draft available for correction.
    /// </summary>
    /// <param name="message">The validation failure.</param>
    internal void ShowError(string message) => error.text = message;

    /// <summary>
    /// Reads color input before normalizing it for storage.
    /// </summary>
    /// <param name="value">The authored color text.</param>
    /// <param name="color">The parsed color.</param>
    /// <returns>True when the value is a supported color.</returns>
    private bool TryParseColor(string value, out Color color)
    {
        string normalized = value?.Trim() ?? string.Empty;
        if (
            field?.IsProjectileColor == true
            && ColorUtility.TryParseHtmlString(normalized, out color)
        )
            return true;
        if (!normalized.StartsWith("#", StringComparison.Ordinal))
            normalized = "#" + normalized;
        return ColorUtility.TryParseHtmlString(normalized, out color);
    }

    /// <summary>
    /// Formats the selected color using its stored channels.
    /// </summary>
    /// <param name="color">The color being displayed or saved.</param>
    /// <returns>The hexadecimal value.</returns>
    private string FormatColor(Color color)
    {
        string hex =
            RetainsOpacity && ((Color32)color).a < byte.MaxValue
                ? ColorUtility.ToHtmlStringRGBA(color)
                : ColorUtility.ToHtmlStringRGB(color);
        return field.IsProjectileColor ? "#" + hex : hex;
    }
}
