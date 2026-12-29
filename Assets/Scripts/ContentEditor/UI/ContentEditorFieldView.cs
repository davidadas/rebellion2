using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.ShipComponents;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Presents one validated property with the shared input or checkbox control.
/// </summary>
public sealed class ContentEditorFieldView : MonoBehaviour
{
    [SerializeField]
    private TextMeshProUGUI label;

    [SerializeField]
    private TMP_InputField input;

    [SerializeField]
    private TextMeshProUGUI selectedMedia;

    [SerializeField]
    private UICheckboxView checkbox;

    [SerializeField]
    private TextMeshProUGUI error;

    [SerializeField]
    private Button importButton;

    [SerializeField]
    private Button revertButton;

    [SerializeField]
    private Button selectItemsButton;

    [SerializeField]
    private TMP_Dropdown choiceDropdown;

    [SerializeField]
    private Button previewButton;

    [SerializeField]
    private HelpTooltipView help;
    private ContentPackEditorField field;
    private ContentPackEditorFieldRenderData presentation;
    private string renderedMediaValue;
    private bool mediaNameVisible = true;
    private Action changed;
    private Action<ContentPackEditorField> importRequested;
    private readonly List<UICheckboxView> choices = new List<UICheckboxView>();
    private string builtInPreviewAddress;
    private Action<ContentPackEditorField, string, Vector2Int?> previewRequested;
    private string videoPreviewAddress;
    private IReadOnlyList<Vector2Int> videoResolutions;
    private Action editArtwork;
    private bool bound;
    private bool rendering;
    private float lastLabelWidth;
    private IReadOnlyList<string> choiceValues = Array.Empty<string>();
    private IReadOnlyList<string> mediaFiles = Array.Empty<string>();
    private ContentEditorColorRole backgroundRole = ContentEditorColorRole.Input;
    private bool canRevertError;
    private bool hasRejectedDraft;

    public event Action<ContentPackEditorField, IReadOnlyList<string>> Submitted;
    public event Action<ContentPackEditorField> ValidationRequested;
    public event Action<ContentPackEditorField> SelectionRequested;
    internal event Action<ContentPackEditorField> MediaReplacementRequested;
    internal event Action<ContentPackEditorField, int> AudioClipRemovalRequested;
    internal event Action<ContentPackEditorField, string> TextDraftChanged;

    public int Height =>
        presentation?.MediaChoices != null || IsAudioList(this.field)
            ? Mathf.CeilToInt(((RectTransform)transform).rect.height)
            : PreferredHeight(((RectTransform)transform).rect.width, lastLabelWidth);

    public bool HasError => error != null && !string.IsNullOrEmpty(error.text);
    public bool HasRejectedDraft => hasRejectedDraft;
    public bool HasOpenChoice => choiceDropdown.IsExpanded;
    public ContentPackEditorField Field => this.field;
    internal bool NeedsMediaRefresh =>
        (presentation?.MediaChoices != null || IsAudioList(this.field))
        && this.field.Value != renderedMediaValue;

    /// <summary>
    /// Opens a choice of replacements from the field's import button.
    /// </summary>
    /// <param name="open">The menu presenter anchored to the button.</param>
    internal void SetImportMenu(Action<Button> open) => importRequested = _ => open(importButton);

    /// <summary>
    /// Shows the default asset and makes the effective file available for preview.
    /// </summary>
    /// <param name="assetName">The display name of the default asset.</param>
    /// <param name="address">The default file available for preview.</param>
    internal void ShowBuiltInArtwork(string assetName, string address = null)
    {
        selectedMedia.text = assetName;
        builtInPreviewAddress = address;
        previewButton.interactable = !string.IsNullOrWhiteSpace(address);
        if (previewButton.interactable)
            previewButton.gameObject.SetActive(true);
    }

    /// <summary>
    /// Applies the owning form's background palette to the editable value.
    /// </summary>
    /// <param name="role">The background's semantic palette role.</param>
    public void SetBackgroundRole(ContentEditorColorRole role)
    {
        backgroundRole = role;
        ApplyBackgroundRole();
    }

    /// <summary>
    /// Distinguishes an authored override from the owning form's normal input background.
    /// </summary>
    private void ApplyBackgroundRole()
    {
        bool overridden = field?.CanInherit == true && !field.IsInherited;
        ContentEditorColorRole role =
            overridden && input.gameObject.activeSelf
                ? ContentEditorColorRole.OverrideInput
                : backgroundRole;
        input.GetComponent<ContentEditorColorBinding>().SetRole(role);
        label
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(
                overridden && !input.gameObject.activeSelf
                    ? ContentEditorColorRole.Accent
                    : ContentEditorColorRole.Text
            );
    }

    /// <summary>
    /// Centers a compact numeric control and its text within the owning table cell.
    /// </summary>
    public void SetCellLayout()
    {
        RectTransform value = (RectTransform)input.transform;
        UILayout.SetSourceRect(
            value,
            4,
            6,
            Mathf.RoundToInt(((RectTransform)transform).rect.width - 8),
            32
        );
        UILayout.ConfigureCenteredNumericInput(
            input,
            input.textComponent.color,
            input.textComponent.fontSize,
            10,
            6
        );
    }

    /// <summary>
    /// Fits one shared field into a compact unit form or a full-width configuration form.
    /// </summary>
    /// <param name="bounds">The content-space field bounds.</param>
    /// <param name="labelWidth">The space reserved for its label, or zero for a skill value cell.</param>
    /// <param name="showMediaName">Whether a media row needs its filename beside the preview controls.</param>
    /// <param name="compact">Whether the row is part of a grouped inspector.</param>
    /// <returns>The row height, including the complete wrapped caption.</returns>
    public int SetLayout(
        Rect bounds,
        float labelWidth,
        bool showMediaName = true,
        bool compact = false
    )
    {
        mediaNameVisible = showMediaName;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        if (presentation.MediaChoices != null || IsAudioList(field))
            return SetMediaSelectorLayout(bounds, labelWidth);
        if (
            field.MemberName == nameof(ShipComponent.ModelPath)
            && typeof(ShipComponent).IsAssignableFrom(field.ContainerType)
        )
            return SetComponentModelLayout(bounds);
        Rect value = PlaceCaption(bounds, labelWidth, compact);
        int bodyHeight = Mathf.RoundToInt(value.yMax);
        int height = bodyHeight + PlaceFeedback(value, compact);
        UILayout.SetSourceRect(
            (RectTransform)transform,
            Mathf.RoundToInt(bounds.x),
            Mathf.RoundToInt(bounds.y),
            Mathf.RoundToInt(bounds.width),
            height
        );

        bool stackActions =
            field.IsMedia
            && field.IsList
            && !field.IsMediaDirectory
            && bounds.width < ContentEditorInspectorLayout.MinInlineMediaWidth;
        int importWidth = field.IsMedia
            ? Mathf.Max(
                86,
                Mathf.CeilToInt(importButton.GetComponentInChildren<TMP_Text>().preferredWidth) + 24
            )
            : 0;
        if (input.gameObject.activeSelf)
            PlaceInput(value, compact, stackActions, importWidth);
        if (choiceDropdown.gameObject.activeSelf)
            PlaceDropdown(value);
        if (selectItemsButton.gameObject.activeSelf)
            UILayout.SetSourceRect(
                (RectTransform)selectItemsButton.transform,
                Mathf.RoundToInt(value.x),
                Mathf.RoundToInt(value.y),
                Mathf.Max(1, Mathf.RoundToInt(value.width)),
                32
            );
        if (checkbox.gameObject.activeSelf || choices.Any(choice => choice.gameObject.activeSelf))
            PlaceCheckboxes(value);
        if (IsCompactMedia(field))
            PlaceFileActions(bounds.width, value.x, value.y, importWidth);
        else if (field.IsMedia)
            PlaceMediaListActions(bounds.width, value.y, bodyHeight, importWidth, stackActions);
        return height;
    }

    /// <summary>
    /// Fits the caption beside the control, moving it above a long reference when necessary.
    /// </summary>
    /// <param name="bounds">The requested row bounds.</param>
    /// <param name="labelWidth">The width reserved for the caption.</param>
    /// <param name="compact">Whether the row is in a compact column.</param>
    /// <returns>The remaining value area in row coordinates, excluding validation feedback.</returns>
    private Rect PlaceCaption(Rect bounds, float labelWidth, bool compact)
    {
        bool hasHelp = labelWidth > 0 && !string.IsNullOrWhiteSpace(field.HelpText);
        RectTransform helpRect = (RectTransform)help.transform;
        int helpWidth = hasHelp ? Mathf.RoundToInt(helpRect.rect.width) + 4 : 0;
        bool leadingCheck = labelWidth > 0 && checkbox.gameObject.activeSelf;
        int captionLeft = leadingCheck ? 38 : 4;
        bool above = compact && FitReferenceCaption(bounds.width, helpWidth, ref labelWidth);
        float captionRight = leadingCheck || above ? bounds.width : labelWidth;
        float captionWidth = Mathf.Max(0, captionRight - captionLeft - 8 - helpWidth);
        float valueLeft = leadingCheck || above ? 4 : Mathf.Max(4, labelWidth);
        int minimumLabelHeight = compact ? 34 : 32;
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Overflow;
        int labelHeight =
            labelWidth > 0
                ? Mathf.Max(
                    minimumLabelHeight,
                    Mathf.CeilToInt(
                        label
                            .GetPreferredValues(
                                label.text,
                                Mathf.Max(1, captionWidth),
                                float.PositiveInfinity
                            )
                            .y
                    ) + 2
                )
                : 0;
        float labelExtra = above
            ? labelHeight
            : Mathf.Max(0, labelHeight - minimumLabelHeight) * 0.5f;
        lastLabelWidth = labelWidth;
        label.gameObject.SetActive(labelWidth > 0);
        UILayout.SetSourceRect(
            label.rectTransform,
            captionLeft,
            4,
            Mathf.RoundToInt(captionWidth),
            labelHeight
        );
        help.gameObject.SetActive(hasHelp);
        int markerInset = 0;
        if (hasHelp)
        {
            help.PositionBeside(label, captionLeft, 4);
            markerInset = Mathf.Max(0, -UILayout.GetSourceRect(helpRect).yMin);
            if (markerInset > 0)
            {
                UILayout.SetSourceRect(
                    label.rectTransform,
                    captionLeft,
                    4 + markerInset,
                    Mathf.RoundToInt(captionWidth),
                    labelHeight
                );
                help.PositionBeside(label, captionLeft, 4 + markerInset);
            }
        }

        int requested = bounds.height > 0 ? Mathf.CeilToInt(bounds.height) : 0;
        if (requested == 0 || IsCompactMedia(field))
            requested = Mathf.Max(requested, PreferredHeight(bounds.width, labelWidth));
        int height = Mathf.Max(
            requested + Mathf.CeilToInt(labelExtra),
            labelHeight + (compact ? 10 : 24)
        );
        return Rect.MinMaxRect(
            valueLeft,
            4 + labelExtra + markerInset,
            bounds.width - 8,
            height + markerInset
        );
    }

    /// <summary>
    /// Shrinks the label column only when a reference name needs the extra space.
    /// </summary>
    /// <param name="width">The full row width.</param>
    /// <param name="helpWidth">The caption's help marker and gap.</param>
    /// <param name="labelWidth">The reserved label width, reduced if necessary.</param>
    /// <returns>Whether the caption needs its own line.</returns>
    private bool FitReferenceCaption(float width, int helpWidth, ref float labelWidth)
    {
        if (
            labelWidth <= 0
            || field.IsList
            || !choiceDropdown.gameObject.activeSelf
            || presentation.ReferenceLabels == null
        )
            return false;

        TMP_Text selection = choiceDropdown.captionText;
        float needed = Mathf.Ceil(selection.GetPreferredValues(selection.text).x) + 60;
        if (width - labelWidth >= needed)
            return false;

        float caption = Mathf.Ceil(label.GetPreferredValues(label.text).x) + helpWidth + 20;
        labelWidth = Mathf.Min(labelWidth, caption);
        return width - labelWidth < needed;
    }

    /// <summary>
    /// Places the draft error and wraps Revert below it in narrow columns.
    /// </summary>
    /// <param name="value">The space occupied by the field's value.</param>
    /// <param name="compact">Whether the compact row has less bottom padding.</param>
    /// <returns>The extra height occupied by validation.</returns>
    private int PlaceFeedback(Rect value, bool compact)
    {
        error.gameObject.SetActive(true);
        revertButton.gameObject.SetActive(HasError && canRevertError);
        if (!HasError)
            return 0;

        bool narrowFeedback = compact && value.width < 180;
        float errorWidth = Mathf.Max(1, value.width - (narrowFeedback ? 0 : 80));
        int errorHeight = Mathf.Max(
            32,
            Mathf.CeilToInt(
                error.GetPreferredValues(error.text, errorWidth, float.PositiveInfinity).y
            )
        );
        int errorTop = Mathf.RoundToInt(value.yMax) - (compact ? 0 : 8);
        UILayout.SetSourceRect(
            error.rectTransform,
            Mathf.RoundToInt(value.x),
            errorTop,
            Mathf.RoundToInt(errorWidth),
            errorHeight
        );
        UILayout.SetSourceRect(
            (RectTransform)revertButton.transform,
            Mathf.RoundToInt(narrowFeedback ? value.x : value.xMax - 68),
            narrowFeedback ? errorTop + errorHeight + 4 : errorTop,
            narrowFeedback ? Mathf.Min(68, Mathf.RoundToInt(errorWidth)) : 68,
            32
        );
        return errorHeight + 8 + (narrowFeedback && canRevertError ? 36 : 0);
    }

    /// <summary>
    /// Sizes text editors and right-aligns numbers in a bounded cell.
    /// </summary>
    /// <param name="area">The space available below or beside the caption.</param>
    /// <param name="compact">Whether this is a compact inspector row.</param>
    /// <param name="stackedMedia">Whether to keep room below the input for file actions.</param>
    /// <param name="importWidth">The measured width of the import action.</param>
    private void PlaceInput(Rect area, bool compact, bool stackedMedia, int importWidth)
    {
        bool multiline = field.IsMultiline || field.IsList;
        float valueTop = stackedMedia ? 0 : area.y;
        float valueHeight =
            field.IsMediaDirectory ? (field.IsList ? 48 : 32)
            : multiline ? area.yMax - valueTop - (stackedMedia ? 48 : 20)
            : 34;
        RectTransform value = (RectTransform)input.transform;
        value.anchorMin = new Vector2(0, 1);
        value.anchorMax = Vector2.one;
        value.pivot = Vector2.up;
        value.offsetMin = new Vector2(area.x, -valueTop - valueHeight);
        float valueRight =
            field.IsMedia && !field.IsMediaDirectory && !stackedMedia ? importWidth + 104 : 8;
        value.offsetMax = new Vector2(-valueRight, -valueTop);
        bool numericCell = field.IsNumber && !multiline && (!compact || lastLabelWidth == 0);
        if (numericCell)
        {
            value.anchorMin = value.anchorMax = value.pivot = Vector2.up;
            value.anchoredPosition = new Vector2(area.x, -valueTop);
            float maximumWidth = 120;
            if (field.Record.Kind == "CapitalShip")
            {
                float textWidth = input.textComponent.GetPreferredValues(input.text).x;
                float padding = input.textViewport.offsetMin.x - input.textViewport.offsetMax.x;
                maximumWidth = Mathf.Max(maximumWidth, Mathf.Ceil(textWidth + padding + 4));
            }
            value.sizeDelta = new Vector2(
                Mathf.Min(maximumWidth, Mathf.Max(1, area.width - (valueRight - 8))),
                valueHeight
            );
        }
        input.textComponent.alignment =
            multiline ? TextAlignmentOptions.TopLeft
            : numericCell ? TextAlignmentOptions.MidlineRight
            : TextAlignmentOptions.MidlineLeft;
    }

    /// <summary>
    /// Places a directory choice below its path, or a regular dropdown alongside the label.
    /// </summary>
    /// <param name="area">The space available to the control.</param>
    private void PlaceDropdown(Rect area)
    {
        RectTransform choice = (RectTransform)choiceDropdown.transform;
        choice.anchorMin = new Vector2(0, 1);
        choice.anchorMax = Vector2.one;
        float choiceTop = DropdownTop(area.y);
        choice.offsetMin = new Vector2(area.x, -choiceTop - 32);
        choice.offsetMax = new Vector2(field.IsMediaDirectory ? -104 : -8, -choiceTop);
    }

    /// <summary>
    /// Keeps a directory dropdown and its preview aligned below the input.
    /// </summary>
    /// <param name="top">The first line of the value area.</param>
    /// <returns>The top of the dropdown.</returns>
    private float DropdownTop(float top) =>
        field.IsMediaDirectory ? top + (field.IsList ? 56 : 40) : top;

    /// <summary>
    /// Centers a single checkbox against its caption or lays out a grid of labelled choices.
    /// </summary>
    /// <param name="area">The space available to the control.</param>
    private void PlaceCheckboxes(Rect area)
    {
        const int checkboxHeight = 24;
        if (checkbox.gameObject.activeSelf)
        {
            RectInt caption = UILayout.GetSourceRect(label.rectTransform);
            float checkboxTop =
                caption.height == 0
                    ? area.y + 4
                    : caption.y + (caption.height - checkboxHeight) * 0.5f;
            UILayout.SetSourceRect(
                (RectTransform)checkbox.transform,
                Mathf.RoundToInt(area.x),
                Mathf.RoundToInt(checkboxTop),
                Mathf.RoundToInt(area.width),
                checkboxHeight
            );
            checkbox.GetComponentInChildren<TextMeshProUGUI>(true).text = string.Empty;
            return;
        }

        int columns = ChoiceColumns(area.width);
        float choiceWidth = area.width / columns;
        for (int i = 0; i < choiceValues.Count; i++)
            UILayout.SetSourceRect(
                (RectTransform)choices[i].transform,
                Mathf.RoundToInt(area.x + i % columns * choiceWidth),
                Mathf.RoundToInt(area.y + 4) + i / columns * 32,
                Mathf.RoundToInt(choiceWidth - 8),
                checkboxHeight
            );
    }

    /// <summary>
    /// Fits preview and import actions to the right of the input or below a narrow list.
    /// </summary>
    /// <param name="width">The available row width.</param>
    /// <param name="valueTop">The first line of the value area.</param>
    /// <param name="bodyHeight">The row height before feedback.</param>
    /// <param name="importWidth">The measured import button width.</param>
    /// <param name="stacked">Whether actions fit only below the list.</param>
    private void PlaceMediaListActions(
        float width,
        float valueTop,
        int bodyHeight,
        int importWidth,
        bool stacked
    )
    {
        RectTransform preview = (RectTransform)previewButton.transform;
        RectTransform import = (RectTransform)importButton.transform;
        if (stacked)
        {
            int actionTop = bodyHeight - 40;
            int previewWidth = Mathf.Clamp(Mathf.FloorToInt(width * 0.42f), 1, 90);
            int importLeft = previewWidth + 10;
            UILayout.SetSourceRect(preview, 4, actionTop, previewWidth, 32);
            UILayout.SetSourceRect(
                import,
                importLeft,
                actionTop,
                Mathf.Clamp(Mathf.FloorToInt(width) - importLeft - 4, 1, importWidth),
                32
            );
            return;
        }

        preview.anchorMin = preview.anchorMax = preview.pivot = new Vector2(1, 1);
        preview.anchoredPosition = field.IsMediaDirectory
            ? new Vector2(-4, -DropdownTop(valueTop))
            : new Vector2(-importWidth - 10, -valueTop);
        preview.sizeDelta = new Vector2(86, 32);
        import.anchorMin = import.anchorMax = import.pivot = new Vector2(1, 1);
        import.anchoredPosition = new Vector2(-4, -valueTop);
        import.sizeDelta = new Vector2(importWidth, 32);
    }

    /// <summary>
    /// Keeps the file actions beside the artwork, wrapping the file name below them when needed.
    /// </summary>
    /// <param name="width">The available row width.</param>
    /// <param name="left">The start of the value column.</param>
    /// <param name="top">The top of the value column.</param>
    /// <param name="importWidth">The measured width of the file picker button.</param>
    private void PlaceFileActions(float width, float left, float top, int importWidth)
    {
        int x = Mathf.RoundToInt(left);
        int y = Mathf.RoundToInt(top);
        int available = Mathf.Max(1, Mathf.FloorToInt(width) - x - 4);
        int previewWidth = previewButton.gameObject.activeSelf
            ? Mathf.Min(86, Mathf.FloorToInt(available * 0.42f))
            : 0;
        int offset = previewWidth > 0 ? previewWidth + 8 : 0;
        importWidth = Mathf.Clamp(available - offset, 1, importWidth);
        UILayout.SetSourceRect((RectTransform)previewButton.transform, x, y, previewWidth, 32);
        UILayout.SetSourceRect(
            (RectTransform)importButton.transform,
            x + offset,
            y,
            importWidth,
            32
        );
        selectedMedia.gameObject.SetActive(mediaNameVisible);
        if (!mediaNameVisible)
            return;
        int nameOffset = offset + importWidth + 12;
        bool wrap = WrapFileName(width, left);
        UILayout.SetSourceRect(
            selectedMedia.rectTransform,
            wrap ? x : x + nameOffset,
            wrap ? y + 36 : y,
            wrap ? available : Mathf.Max(1, available - nameOffset),
            32
        );
    }

    /// <summary>
    /// Reserves room for a readable file name next to Preview and Change.
    /// </summary>
    /// <param name="width">The row width.</param>
    /// <param name="left">The beginning of the value column.</param>
    /// <returns>Whether the file name needs its own line.</returns>
    private static bool WrapFileName(float width, float left) => width - left < 380;

    /// <summary>
    /// Fits a shared media selector and its file, preview, and removal or replacement actions.
    /// </summary>
    /// <param name="bounds">The available content-space row bounds.</param>
    /// <param name="labelWidth">The width reserved for the field caption.</param>
    /// <returns>The full height, including wrapped actions and validation feedback.</returns>
    private int SetMediaSelectorLayout(Rect bounds, float labelWidth)
    {
        lastLabelWidth = labelWidth;
        bool stacked = labelWidth > 0 && bounds.width - labelWidth < 280;
        bool hasHelp = labelWidth > 0 && !string.IsNullOrWhiteSpace(field.HelpText);
        float helpWidth = hasHelp ? ((RectTransform)help.transform).rect.width + 4 : 0;
        int captionWidth = Mathf.Max(
            1,
            Mathf.RoundToInt((stacked ? bounds.width : labelWidth) - 12 - helpWidth)
        );
        int captionHeight =
            labelWidth > 0
                ? Mathf.CeilToInt(
                    label.GetPreferredValues(label.text, captionWidth, float.PositiveInfinity).y
                )
                : 0;
        int top = stacked ? Mathf.Max(32, captionHeight) + 8 : 4;
        int left = stacked ? 4 : Mathf.CeilToInt(Mathf.Max(4, labelWidth));
        int available = Mathf.Max(1, Mathf.FloorToInt(bounds.width) - left - 4);
        Button[] actions = { previewButton, importButton, selectItemsButton };
        int[] widths = actions
            .Select(button =>
                Mathf.CeilToInt(button.GetComponentInChildren<TMP_Text>().preferredWidth) + 20
            )
            .ToArray();
        int actionWidth = widths.Sum() + 8 * (actions.Length - 1);
        bool inline = available >= actionWidth + 8 + 180;
        int chooserWidth = inline ? Mathf.Min(360, available - actionWidth - 8) : available;
        UILayout.SetSourceRect(
            (RectTransform)choiceDropdown.transform,
            left,
            top,
            chooserWidth,
            32
        );
        int x = inline ? left + chooserWidth + 8 : left;
        int y = inline ? top : top + 40;
        for (int index = 0; index < actions.Length; index++)
        {
            int width = Mathf.Min(available, widths[index]);
            if (x > left && x + width > bounds.width - 4)
            {
                x = left;
                y += 40;
            }
            UILayout.SetSourceRect((RectTransform)actions[index].transform, x, y, width, 32);
            x += width + 8;
        }
        int height = Mathf.Max(y + 44, captionHeight + 8);
        int feedbackHeight = HasError
            ? Mathf.Max(
                32,
                Mathf.CeilToInt(
                    error.GetPreferredValues(error.text, available, float.PositiveInfinity).y
                )
            )
            : 0;
        if (HasError)
        {
            UILayout.SetSourceRect(error.rectTransform, left, height, available, feedbackHeight);
            height += feedbackHeight + 8;
        }
        PrepareMediaRow(bounds, height, showChoice: true);
        label.gameObject.SetActive(labelWidth > 0);
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Overflow;
        UILayout.SetSourceRect(
            label.rectTransform,
            4,
            4,
            captionWidth,
            Mathf.Max(32, captionHeight)
        );
        help.gameObject.SetActive(hasHelp);
        if (hasHelp)
            help.PositionBeside(label, 4, 4);
        importButton.gameObject.SetActive(true);
        previewButton.gameObject.SetActive(true);
        selectItemsButton.gameObject.SetActive(true);
        error.gameObject.SetActive(HasError);
        return height;
    }

    /// <summary>
    /// Fits the model import control and filename in the mount inspector.
    /// </summary>
    /// <param name="bounds">The available field rectangle.</param>
    /// <returns>The height including any validation message.</returns>
    private int SetComponentModelLayout(Rect bounds)
    {
        int width = Mathf.FloorToInt(bounds.width);
        bool assigned = !string.IsNullOrWhiteSpace(field.Value);
        TMP_Text buttonLabel = importButton.GetComponentInChildren<TMP_Text>();
        buttonLabel.text = assigned ? "Change model..." : "Choose GLB...";
        int buttonWidth = Mathf.CeilToInt(buttonLabel.GetPreferredValues().x) + 24;
        bool hasHelp = !string.IsNullOrWhiteSpace(field.HelpText);
        int helpWidth = hasHelp
            ? Mathf.RoundToInt(((RectTransform)help.transform).rect.width) + 4
            : 0;
        bool stacked = label.GetPreferredValues().x + helpWidth + buttonWidth + 18 > width;
        int captionWidth = Mathf.Max(
            1,
            (stacked ? width - 8 : width - buttonWidth - 14) - helpWidth
        );
        int captionHeight = Mathf.Max(
            28,
            Mathf.CeilToInt(
                label.GetPreferredValues(label.text, captionWidth, float.PositiveInfinity).y
            )
        );
        int buttonTop = stacked ? captionHeight + 4 : 4;
        int mediaTop = buttonTop + 38;
        int height = assigned ? mediaTop + 26 : buttonTop + 38;
        int feedbackHeight = HasError
            ? Mathf.CeilToInt(
                error
                    .GetPreferredValues(
                        error.text,
                        Mathf.Max(1, width - 12),
                        float.PositiveInfinity
                    )
                    .y
            ) + 8
            : 0;
        PrepareMediaRow(bounds, height + feedbackHeight, showChoice: false);
        label.gameObject.SetActive(true);
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Overflow;
        UILayout.SetSourceRect(label.rectTransform, 4, 4, captionWidth, captionHeight);
        help.gameObject.SetActive(hasHelp);
        if (hasHelp)
            help.PositionBeside(label, 4, 4);
        importButton.gameObject.SetActive(true);
        UILayout.SetSourceRect(
            (RectTransform)importButton.transform,
            stacked ? 4 : width - buttonWidth - 4,
            buttonTop,
            Mathf.Min(buttonWidth, width - 8),
            32
        );
        previewButton.gameObject.SetActive(false);
        selectedMedia.gameObject.SetActive(assigned);
        if (assigned)
            UILayout.SetSourceRect(
                selectedMedia.rectTransform,
                4,
                mediaTop,
                Mathf.Max(1, width - 8),
                22
            );
        if (HasError)
        {
            error.gameObject.SetActive(true);
            UILayout.SetSourceRect(
                error.rectTransform,
                4,
                height,
                Mathf.Max(1, width - 8),
                feedbackHeight
            );
        }
        return height + feedbackHeight;
    }

    /// <summary>
    /// Places the image import and optional layer editor below an artwork preview.
    /// </summary>
    /// <param name="bounds">The content-space action bounds.</param>
    /// <param name="edit">Opens the layer editor for a gameplay effect, when supported.</param>
    /// <param name="hasEffectArtwork">Whether the associated effect image could be loaded.</param>
    /// <returns>The compact action-row height.</returns>
    public int SetArtworkActionLayout(
        Rect bounds,
        Action edit = null,
        bool hasEffectArtwork = false
    )
    {
        bool stacked = edit != null && bounds.width < 200;
        int height = stacked ? 76 : 40;
        bounds.height = height;
        PrepareMediaRow(bounds, height, showChoice: false);
        editArtwork = edit;
        previewButton.gameObject.SetActive(edit != null);
        importButton.gameObject.SetActive(true);
        bool background = field.MemberName == "BackgroundImagePath";
        string artwork =
            ContentEditorUnitArtworkLayout.GetOfficerStatusArtworkName(field) != null ? "effect"
            : field.Record.Kind == "Officer" && ContentEditorUnitArtworkLayout.IsCutSource(field)
                ? "portrait"
            : "image";
        importButton.GetComponentInChildren<TextMeshProUGUI>().text = background
            ? string.IsNullOrWhiteSpace(field.Value)
                ? "Override background..."
                : "Change background..."
            : string.IsNullOrWhiteSpace(field.Value)
                ? $"Choose {artwork}..."
                : $"Change {artwork}...";
        RectTransform import = (RectTransform)importButton.transform;
        import.anchorMin = import.anchorMax = import.pivot = new Vector2(0, 1);
        import.anchoredPosition = new Vector2(0, -4);
        import.sizeDelta = new Vector2(Mathf.Min(bounds.width, background ? 156 : 120), 32);
        if (edit != null)
        {
            int actionWidth = Mathf.Max(
                1,
                Mathf.RoundToInt(stacked ? bounds.width : (bounds.width - 6) * 0.5f)
            );
            previewButton.interactable = true;
            importButton.GetComponentInChildren<TextMeshProUGUI>().text =
                hasEffectArtwork ? "Edit layers"
                : field.MemberName.StartsWith("InTransit", StringComparison.Ordinal)
                || field.MemberName == "BattleResultInTransitImagePath"
                    ? "Generate travel art"
                : "Create artwork";
            previewButton.GetComponentInChildren<TextMeshProUGUI>().text = "Import image...";
            UILayout.SetSourceRect(import, 0, 4, actionWidth, 32);
            UILayout.SetSourceRect(
                (RectTransform)previewButton.transform,
                stacked ? 0 : actionWidth + 6,
                stacked ? 40 : 4,
                actionWidth,
                32
            );
        }
        return height;
    }

    /// <summary>
    /// Places the shared file and preview buttons beneath a cutscene still.
    /// </summary>
    /// <param name="bounds">The content-space action bounds.</param>
    /// <param name="address">The installed video address or an empty slot.</param>
    /// <param name="resolutions">The fullscreen sizes supported on the current display.</param>
    /// <returns>The height of the action row.</returns>
    internal int SetVideoActionLayout(
        Rect bounds,
        string address,
        IReadOnlyList<Vector2Int> resolutions
    )
    {
        const int height = 40;
        PrepareMediaRow(bounds, height, showChoice: true);
        if (!ReferenceEquals(videoResolutions, resolutions))
        {
            choiceDropdown.ClearOptions();
            choiceDropdown.AddOptions(
                new[] { "Preview" }
                    .Concat(resolutions.Select(size => $"{size.x} × {size.y}"))
                    .ToList()
            );
            choiceDropdown.SetValueWithoutNotify(0);
            videoResolutions = resolutions;
        }
        videoPreviewAddress = address;
        editArtwork = null;
        bool hasVideo = !string.IsNullOrWhiteSpace(address);
        importButton.GetComponentInChildren<TextMeshProUGUI>().text = hasVideo
            ? "Replace..."
            : "Choose video...";
        int width = Mathf.Max(1, Mathf.Min(146, Mathf.FloorToInt((bounds.width - 6) / 2)));
        UILayout.SetSourceRect(
            (RectTransform)importButton.transform,
            0,
            4,
            Mathf.Min(116, width),
            32
        );
        UILayout.SetSourceRect(
            (RectTransform)choiceDropdown.transform,
            Mathf.Min(116, width) + 6,
            4,
            width,
            32
        );
        importButton.gameObject.SetActive(true);
        previewButton.gameObject.SetActive(false);
        choiceDropdown.interactable = hasVideo && !LaunchArguments.DisableVideos;
        return height;
    }

    /// <summary>
    /// Hides ordinary field controls for a compact action row beneath a media preview.
    /// </summary>
    /// <param name="bounds">The available action rectangle.</param>
    /// <param name="height">The action row height.</param>
    /// <param name="showChoice">Whether the row needs the shared dropdown.</param>
    private void PrepareMediaRow(Rect bounds, int height, bool showChoice)
    {
        UILayout.SetSourceRect(
            (RectTransform)transform,
            Mathf.RoundToInt(bounds.x),
            Mathf.RoundToInt(bounds.y),
            Mathf.RoundToInt(bounds.width),
            height
        );
        label.gameObject.SetActive(false);
        help.gameObject.SetActive(false);
        input.gameObject.SetActive(false);
        selectedMedia.gameObject.SetActive(false);
        checkbox.gameObject.SetActive(false);
        error.gameObject.SetActive(false);
        revertButton.gameObject.SetActive(false);
        selectItemsButton.gameObject.SetActive(false);
        choiceDropdown.gameObject.SetActive(showChoice);
    }

    /// <summary>
    /// Measures the field's content at its actual available width before placing a row.
    /// </summary>
    /// <param name="width">The full row width.</param>
    /// <param name="labelWidth">The caption column width.</param>
    /// <returns>The unadorned field height.</returns>
    private int PreferredHeight(float width, float labelWidth) =>
        field == null || selectItemsButton.gameObject.activeSelf ? 56
        : field.IsMediaDirectory ? (field.IsList ? 104 : 80)
        : IsCompactMedia(field)
            ? mediaNameVisible && WrapFileName(width, Mathf.Max(4, labelWidth)) ? 84
                : 44
        : field.IsList
        && (choiceValues.Count > 0 || field.IsFactionReference || field.IsTraitReference)
            ? Math.Max(
                56,
                Mathf.CeilToInt(
                    (float)choiceValues.Count / ChoiceColumns(width - Mathf.Max(4, labelWidth) - 8)
                ) * 32
                    + 20
            )
        : field.IsMultiline || field.IsList ? 152
        : 56;

    /// <summary>
    /// Packs set-valued choices into columns wide enough for their actual captions.
    /// </summary>
    /// <param name="width">The available width after caption and padding.</param>
    /// <returns>The number of readable choice columns.</returns>
    private int ChoiceColumns(float width)
    {
        float minimum = Mathf.Max(
            180,
            choices
                .Where(choice => choice.gameObject.activeSelf)
                .Select(choice => choice.GetComponentInChildren<TMP_Text>().preferredWidth + 40)
                .DefaultIfEmpty(180)
                .Max()
        );
        return Mathf.Clamp(Mathf.FloorToInt(width / minimum), 1, 4);
    }

    /// <summary>
    /// Restores the last accepted value without undoing other project changes.
    /// </summary>
    public void RevertDraft()
    {
        if (field == null)
            return;
        input.SetTextWithoutNotify(GetEditorText(field));
        PublishTextDraft(null);
        input.GetComponent<TextInputHistory>()?.ClearHistory();
        error.text = string.Empty;
        canRevertError = false;
        hasRejectedDraft = false;
        revertButton.gameObject.SetActive(false);
        changed?.Invoke();
    }

    /// <summary>
    /// Restores a rejected draft through text history so it can still be redone.
    /// </summary>
    /// <returns>The history that handled the revision, or null when nothing changed.</returns>
    internal TextInputHistory UndoRejectedDraft()
    {
        TextInputHistory history = input.GetComponent<TextInputHistory>();
        return HasRejectedDraft && history?.Undo(GetEditorText(field)) == true ? history : null;
    }

    /// <summary>
    /// Selects the active control representing this field.
    /// </summary>
    public void Focus()
    {
        GameObject checklist = choices
            .FirstOrDefault(choice => choice.gameObject.activeSelf)
            ?.gameObject;
        GameObject target =
            input.gameObject.activeSelf ? input.gameObject
            : choiceDropdown.gameObject.activeSelf ? choiceDropdown.gameObject
            : checkbox.gameObject.activeSelf ? checkbox.gameObject
            : selectItemsButton.gameObject.activeSelf ? selectItemsButton.gameObject
            : checklist ?? gameObject;
        EventSystem.current?.SetSelectedGameObject(target);
        if (target == input.gameObject)
            input.ActivateInputField();
    }

    /// <summary>
    /// Displays a validation failure for the field's currently authored value.
    /// </summary>
    /// <param name="message">The concise validation failure.</param>
    public void ShowValidationError(string message)
    {
        error.text = message ?? string.Empty;
        canRevertError = false;
        hasRejectedDraft = false;
        revertButton.gameObject.SetActive(false);
        changed?.Invoke();
    }

    /// <summary>
    /// Binds the authored controls once.
    /// </summary>
    private void Awake()
    {
        BindControls();
    }

    /// <summary>
    /// Connects authored controls once for runtime and native preview rendering.
    /// </summary>
    private void BindControls()
    {
        if (bound)
            return;
        if (
            label == null
            || input == null
            || selectedMedia == null
            || checkbox == null
            || error == null
            || importButton == null
            || revertButton == null
            || selectItemsButton == null
            || choiceDropdown == null
            || previewButton == null
            || help == null
        )
            throw new MissingReferenceException(name + " has incomplete field references.");
        revertButton.onClick.AddListener(RevertDraft);
        selectItemsButton.onClick.AddListener(RequestSelection);
        bound = true;
        input.onEndEdit.AddListener(ApplyText);
        input.onValueChanged.AddListener(PublishTextDraft);
        importButton.onClick.AddListener(InvokePrimaryMediaAction);
        choiceDropdown.onValueChanged.AddListener(SelectDropdownValue);
        previewButton.onClick.AddListener(PreviewSelectedMedia);
        checkbox.ValueChanged += ApplyBoolean;
    }

    /// <summary>
    /// Applies a form choice or starts a video at the resolution chosen in its Preview menu.
    /// </summary>
    /// <param name="index">The selected option index.</param>
    private void SelectDropdownValue(int index)
    {
        if (rendering)
            return;
        if (IsAudioList(field))
            return;
        if (videoPreviewAddress != null)
        {
            if (
                index > 0
                && index <= videoResolutions.Count
                && !string.IsNullOrEmpty(videoPreviewAddress)
            )
            {
                choiceDropdown.SetValueWithoutNotify(0);
                choiceDropdown.Hide();
                previewRequested?.Invoke(field, videoPreviewAddress, videoResolutions[index - 1]);
            }
            return;
        }
        if (field?.IsMediaDirectory == false && index < choiceValues.Count)
            ApplyText(choiceValues[index]);
    }

    /// <summary>
    /// Releases the shared checkbox listener.
    /// </summary>
    private void OnDestroy()
    {
        if (revertButton != null)
            revertButton.onClick.RemoveListener(RevertDraft);
        if (selectItemsButton != null)
            selectItemsButton.onClick.RemoveListener(RequestSelection);
        if (bound)
            checkbox.ValueChanged -= ApplyBoolean;
    }

    /// <summary>
    /// Displays the selected member and configures its input type.
    /// </summary>
    /// <param name="value">The member and its display choices.</param>
    /// <param name="onChanged">The notification after a valid edit.</param>
    /// <param name="onImport">The media-file selection request.</param>
    /// <param name="onPreview">The media preview request.</param>
    public void Render(
        ContentPackEditorFieldRenderData value,
        Action onChanged,
        Action<ContentPackEditorField> onImport,
        Action<ContentPackEditorField, string, Vector2Int?> onPreview
    )
    {
        rendering = true;
        try
        {
            BindControls();
            int selectedClip =
                IsAudioList(field)
                && field.Record.Key == value.Field.Record.Key
                && field.Name == value.Field.Name
                    ? choiceDropdown.value
                    : 0;
            presentation = value;
            field = value.Field;
            renderedMediaValue = field.Value;
            mediaNameVisible = true;
            backgroundRole = ContentEditorColorRole.Input;
            help.Configure(field.HelpText, input, label.font);
            IReadOnlyDictionary<string, string> referenceLabels =
                value.MediaChoices ?? value.ReferenceLabels;
            choiceValues =
                referenceLabels != null
                    ? referenceLabels
                        .Keys.Concat(field.Values.Where(item => !string.IsNullOrWhiteSpace(item)))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray()
                : field.IsList && field.Choices.Count > 0
                    ? field.Choices.Concat(field.Values).Distinct(StringComparer.Ordinal).ToArray()
                : field.Choices;
            changed = onChanged;
            importRequested = onImport;
            previewRequested = onPreview;
            builtInPreviewAddress = null;
            videoPreviewAddress = null;
            videoResolutions = null;
            editArtwork = null;
            ((MenuDropdown)choiceDropdown).SetOptions(new List<TMP_Dropdown.OptionData>());
            ((MenuDropdown)choiceDropdown).CanSelectOption = null;
            previewButton.GetComponentInChildren<TextMeshProUGUI>().text =
                field.MediaType == ContentPackEditorMediaType.Audio ? "Play/stop" : "Preview";
            string mediaName =
                field.MediaType == ContentPackEditorMediaType.Image
                && (
                    field.MemberName == "EncyclopediaImagePath"
                    || field.Record.Kind == "EncyclopediaEntry"
                )
                    ? " image"
                    : string.Empty;
            importButton.GetComponentInChildren<TextMeshProUGUI>().text =
                field.IsList ? "Add..."
                : string.IsNullOrWhiteSpace(field.Value) ? $"Choose{mediaName}..."
                : $"Change{mediaName}...";
            label.text = field.Caption;
            error.text = string.Empty;
            error.gameObject.SetActive(true);
            canRevertError = false;
            hasRejectedDraft = false;
            revertButton.gameObject.SetActive(false);
            importButton.gameObject.SetActive(field.IsMedia && !field.IsMediaDirectory);
            previewButton.gameObject.SetActive(
                field.MediaType
                    is ContentPackEditorMediaType.Image
                        or ContentPackEditorMediaType.Audio
                        or ContentPackEditorMediaType.Model
            );
            previewButton.interactable = field.Values.Any(address =>
                !string.IsNullOrWhiteSpace(address)
            );
            bool isChoice = !field.IsList && choiceValues.Count > 0;
            if (isChoice && !choiceValues.Contains(field.Value))
                choiceValues = new[] { field.Value }.Concat(choiceValues).ToArray();
            bool isPicker =
                field.IsList
                && referenceLabels != null
                && field.Choices.Count == 0
                && !field.IsFactionReference
                && !field.IsTraitReference;
            bool isChecklist =
                !isPicker && field.IsList && (choiceValues.Count > 0 || referenceLabels != null);
            bool booleanValue = false;
            bool showBoolean =
                !isChoice && field.IsBoolean && bool.TryParse(field.Value, out booleanValue);
            bool emptyReference = referenceLabels != null && choiceValues.Count == 0;
            choiceDropdown.gameObject.SetActive(
                isChoice || field.IsMediaDirectory || emptyReference
            );
            choiceDropdown.interactable = true;
            if (emptyReference)
            {
                choiceDropdown.ClearOptions();
                choiceDropdown.AddOptions(
                    new List<string>
                    {
                        field.IsTraitReference ? "No traits defined" : "No factions defined",
                    }
                );
                choiceDropdown.SetValueWithoutNotify(0);
                choiceDropdown.RefreshShownValue();
                choiceDropdown.interactable = false;
            }
            if (isChoice)
            {
                bool requiresRole = field.IsRequiredShipRole;
                if (requiresRole)
                    ((MenuDropdown)choiceDropdown).CanSelectOption = index =>
                        index >= 0
                        && index < choiceValues.Count
                        && field.Choices.Contains(choiceValues[index]);
                ((MenuDropdown)choiceDropdown).SetOptions(
                    choiceValues
                        .Select(choice => new TMP_Dropdown.OptionData(
                            requiresRole && string.IsNullOrWhiteSpace(choice) ? "Choose a role"
                                : referenceLabels == null
                                    ? ContentPackEditorField.FormatName(choice)
                                : referenceLabels.TryGetValue(choice, out string caption) ? caption
                                : "Missing: " + choice,
                            value.MediaImages != null
                            && value.MediaImages.TryGetValue(choice, out Sprite image)
                                ? image
                                : null,
                            Color.white
                        ))
                        .ToList()
                );
                choiceDropdown.SetValueWithoutNotify(
                    Array.IndexOf(choiceValues.ToArray(), field.Value)
                );
                choiceDropdown.RefreshShownValue();
            }
            bool compactMedia = IsCompactMedia(field);
            input.gameObject.SetActive(
                !showBoolean && !isChoice && !isChecklist && !isPicker && !compactMedia
            );
            selectedMedia.text = GetMediaDisplayName(field.Value);
            selectedMedia.gameObject.SetActive(compactMedia && value.MediaChoices == null);
            selectItemsButton.gameObject.SetActive(isPicker || value.MediaChoices != null);
            selectItemsButton.interactable = value.MediaChoices == null || value.CanReplaceMedia;
            if (value.MediaChoices != null)
            {
                importButton.GetComponentInChildren<TMP_Text>().text = "Add image...";
                selectItemsButton.GetComponentInChildren<TMP_Text>().text =
                    "Replace shared image...";
            }
            if (isPicker)
                selectItemsButton.GetComponentInChildren<TMP_Text>().text =
                    field.Values.Count == 0
                        ? "Choose..."
                        : field.Values.Distinct().Count() + " selected: choose...";
            checkbox.gameObject.SetActive(showBoolean);
            foreach (UICheckboxView choice in choices)
                choice.gameObject.SetActive(false);
            if (isChecklist)
            {
                for (int i = 0; i < choiceValues.Count; i++)
                {
                    int index = i;
                    if (choices.Count <= i)
                    {
                        UICheckboxView choice = Instantiate(checkbox, transform);
                        choices.Add(choice);
                        choice.ValueChanged += enabled => ApplyChoice(index, enabled);
                    }
                    UICheckboxView control = choices[i];
                    control.GetComponentInChildren<TextMeshProUGUI>(true).text =
                        referenceLabels != null
                            ? (
                                referenceLabels.TryGetValue(
                                    choiceValues[i],
                                    out string referenceName
                                )
                                    ? referenceName
                                    : (
                                        field.IsTraitReference ? "Unknown trait: "
                                        : field.IsFactionReference ? "Unknown faction: "
                                        : string.Empty
                                    ) + choiceValues[i]
                            )
                            : ContentPackEditorField.FormatName(choiceValues[i]);
                    UILayout.SetSourceRect(
                        (RectTransform)control.transform,
                        244,
                        9 + i * 32,
                        300,
                        26
                    );
                    control.SetIsCheckedWithoutNotify(field.Values.Contains(choiceValues[i]));
                    control.gameObject.SetActive(true);
                }
            }
            if (showBoolean)
                checkbox.SetIsCheckedWithoutNotify(booleanValue);
            else
            {
                input.contentType = TMP_InputField.ContentType.Standard;
                input.characterValidation = TMP_InputField.CharacterValidation.None;
                input.lineType =
                    field.IsMultiline || field.IsList
                        ? TMP_InputField.LineType.MultiLineNewline
                        : TMP_InputField.LineType.SingleLine;
                bool multilineInput = input.lineType != TMP_InputField.LineType.SingleLine;
                Scrollbar verticalScrollbar = input.GetComponentInChildren<Scrollbar>(true);
                verticalScrollbar.gameObject.SetActive(multilineInput);
                input.verticalScrollbar = multilineInput ? verticalScrollbar : null;
                RectTransform viewport = input.textViewport;
                viewport.offsetMin = new Vector2(10, 6);
                viewport.offsetMax = new Vector2(multilineInput ? -28 : -10, -6);
                input.textComponent.textWrappingMode =
                    field.IsMultiline || field.IsList
                        ? TextWrappingModes.Normal
                        : TextWrappingModes.NoWrap;
                input.textComponent.alignment =
                    field.IsMultiline || field.IsList
                        ? TextAlignmentOptions.TopLeft
                        : TextAlignmentOptions.MidlineLeft;
                input.stringPosition = 0;
                input.selectionStringAnchorPosition = 0;
                input.selectionStringFocusPosition = 0;
                input.caretPosition = 0;
                input.selectionAnchorPosition = 0;
                input.selectionFocusPosition = 0;
                input.textComponent.rectTransform.anchoredPosition = Vector2.zero;
                verticalScrollbar.SetValueWithoutNotify(0);
                input.SetTextWithoutNotify(GetEditorText(field));
                input.ForceLabelUpdate();
                RectTransform rect = (RectTransform)input.transform;
                rect.offsetMin = new Vector2(244, 22);
                rect.offsetMax = new Vector2(field.IsMedia ? -190 : -14, -8);
            }
            if (field.IsMediaDirectory)
                RenderMediaFiles();
            if (IsAudioList(field))
                RenderAudioClips(selectedClip);
            input.GetComponent<TextInputHistory>()?.ClearHistory();
            ApplyBackgroundRole();
            gameObject.SetActive(true);
        }
        finally
        {
            rendering = false;
        }
    }

    /// <summary>
    /// Releases bindings before a pooled field is hidden or assigned to another project.
    /// </summary>
    public void Clear()
    {
        field = null;
        presentation = null;
        renderedMediaValue = null;
        changed = null;
        importRequested = null;
        previewRequested = null;
        videoPreviewAddress = null;
        videoResolutions = null;
        editArtwork = null;
        choiceValues = mediaFiles = Array.Empty<string>();
        ((MenuDropdown)choiceDropdown).SetOptions(new List<TMP_Dropdown.OptionData>());
        help.Configure(null, input);
        help.gameObject.SetActive(false);
        input.GetComponent<TextInputHistory>()?.ClearHistory();
        selectedMedia.gameObject.SetActive(false);
        gameObject.SetActive(false);
    }

    /// <summary>
    /// Commits a pending text edit before an operation changes selection.
    /// </summary>
    public void Commit()
    {
        if (field != null && input.gameObject.activeSelf)
            ApplyText(input.text);
    }

    /// <summary>
    /// Updates a retained control's XML binding while keeping its input draft.
    /// </summary>
    /// <param name="value">The field from the current form projection.</param>
    /// <param name="onChanged">The notification after a valid edit.</param>
    internal void Rebind(ContentPackEditorField value, Action onChanged)
    {
        field = value;
        changed = onChanged;
    }

    /// <summary>
    /// Keeps a direct-edit gesture in sync with its existing validated field.
    /// </summary>
    /// <param name="text">The value shown by the input.</param>
    /// <param name="complete">Whether to apply the complete gesture.</param>
    internal void EditFromPreview(string text, bool complete)
    {
        input.SetTextWithoutNotify(text);
        if (complete)
            ApplyText(text);
        else
            PublishTextDraft(text);
    }

    /// <summary>
    /// Validates the accepted value for an explicit validation or save operation.
    /// </summary>
    public void ValidateCurrent()
    {
        try
        {
            ValidationRequested?.Invoke(field);
            error.text = string.Empty;
            canRevertError = false;
            hasRejectedDraft = false;
            revertButton.gameObject.SetActive(false);
        }
        catch (ArgumentException exception)
        {
            ShowError(exception, false);
        }
    }

    /// <summary>
    /// Offers the current text to inspectors that can preview it before a commit.
    /// </summary>
    /// <param name="text">The proposed text, or null when the draft ends.</param>
    private void PublishTextDraft(string text)
    {
        if (!rendering && field != null)
            TextDraftChanged?.Invoke(field, text);
    }

    /// <summary>
    /// Validates a text edit and keeps any error beside the responsible field.
    /// </summary>
    /// <param name="text">The proposed value.</param>
    private void ApplyText(string text)
    {
        if (field == null || rendering || IsAudioList(field))
            return;
        try
        {
            bool modified = text != GetEditorText(field);
            if (!modified)
            {
                bool hadError = HasError;
                error.text = string.Empty;
                canRevertError = false;
                hasRejectedDraft = false;
                revertButton.gameObject.SetActive(false);
                if (hadError)
                    changed?.Invoke();
                return;
            }
            if (field.IsList)
                Submitted?.Invoke(field, GetSubmittedListValues(text));
            else
                Submitted?.Invoke(field, new[] { text });
            input.GetComponent<TextInputHistory>()?.ClearHistory();
            error.text = string.Empty;
            canRevertError = false;
            hasRejectedDraft = false;
            if (field.IsMediaDirectory)
                RenderMediaFiles();
            ApplyBackgroundRole();
            if (modified)
                changed?.Invoke();
        }
        catch (ArgumentException exception)
        {
            ShowError(exception, input.gameObject.activeSelf);
        }
        finally
        {
            PublishTextDraft(null);
        }
    }

    /// <summary>
    /// Applies a checkbox state through the same validated field contract.
    /// </summary>
    /// <param name="value">The checked state.</param>
    private void ApplyBoolean(bool value)
    {
        ApplyText(value ? "true" : "false");
    }

    /// <summary>
    /// Applies one enum checklist choice while preserving declaration order.
    /// </summary>
    /// <param name="index">The changed option.</param>
    /// <param name="enabled">Whether the option is enabled.</param>
    private void ApplyChoice(int index, bool enabled)
    {
        if (field == null || rendering)
            return;
        HashSet<string> selected = new HashSet<string>(field.Values);
        if (enabled)
            selected.Add(choiceValues[index]);
        else
            selected.Remove(choiceValues[index]);
        try
        {
            Submitted?.Invoke(field, choiceValues.Where(selected.Contains).ToArray());
            error.text = string.Empty;
            canRevertError = false;
            hasRejectedDraft = false;
            ApplyBackgroundRole();
            changed?.Invoke();
        }
        catch (ArgumentException exception)
        {
            choices[index].SetIsCheckedWithoutNotify(field.Values.Contains(choiceValues[index]));
            ShowError(exception, false);
        }
    }

    /// <summary>
    /// Lists files inside an authored media directory using the shared selector.
    /// </summary>
    private void RenderMediaFiles()
    {
        try
        {
            mediaFiles = presentation.GetMediaFiles();
        }
        catch (ArgumentException)
        {
            mediaFiles = Array.Empty<string>();
            error.text = "Check the folder path.";
            canRevertError = false;
            hasRejectedDraft = false;
        }
        choiceDropdown.ClearOptions();
        string root = field.Value.TrimEnd('/') + "/";
        choiceDropdown.AddOptions(
            mediaFiles
                .Select(address =>
                    address.StartsWith(root, StringComparison.Ordinal)
                        ? address[root.Length..]
                        : address
                )
                .ToList()
        );
        choiceDropdown.SetValueWithoutNotify(0);
        choiceDropdown.RefreshShownValue();
        previewButton.interactable = mediaFiles.Count > 0;
        choiceDropdown.interactable = mediaFiles.Count > 0;
    }

    /// <summary>
    /// Shows assigned clips as read-only file choices with explicit add, play, and remove actions.
    /// </summary>
    /// <param name="selected">The selected nonempty clip index to retain when possible.</param>
    private void RenderAudioClips(int selected)
    {
        string[] clips = field.Values.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
        input.gameObject.SetActive(false);
        selectedMedia.gameObject.SetActive(false);
        choiceDropdown.gameObject.SetActive(true);
        ((MenuDropdown)choiceDropdown).SetOptions(
            clips
                .Select(GetMediaDisplayName)
                .DefaultIfEmpty("No clips")
                .Select(name => new TMP_Dropdown.OptionData(name, null, Color.white))
                .ToList()
        );
        choiceDropdown.SetValueWithoutNotify(
            Mathf.Clamp(selected, 0, Mathf.Max(0, clips.Length - 1))
        );
        choiceDropdown.interactable = clips.Length > 0;
        label.text = field.Caption + (clips.Length > 0 ? " (" + clips.Length + ")" : string.Empty);
        importButton.GetComponentInChildren<TMP_Text>().text = "Add clip...";
        previewButton.GetComponentInChildren<TMP_Text>().text = "Play/stop";
        selectItemsButton.GetComponentInChildren<TMP_Text>().text = "Remove";
        importButton.gameObject.SetActive(true);
        previewButton.gameObject.SetActive(true);
        selectItemsButton.gameObject.SetActive(true);
        previewButton.interactable = selectItemsButton.interactable = clips.Length > 0;
    }

    /// <summary>
    /// Removes exactly the selected stored clip, preserving duplicate clips and other responses.
    /// </summary>
    private void RemoveSelectedAudioClip()
    {
        int[] indices = field
            .Values.Select((value, index) => (value, index))
            .Where(item => !string.IsNullOrWhiteSpace(item.value))
            .Select(item => item.index)
            .ToArray();
        int selected = choiceDropdown.value;
        if (selected < 0 || selected >= indices.Length)
            return;
        try
        {
            AudioClipRemovalRequested?.Invoke(field, indices[selected]);
            error.text = string.Empty;
            RenderAudioClips(selected);
            changed?.Invoke();
        }
        catch (ArgumentException exception)
        {
            ShowError(exception, false);
        }
    }

    /// <summary>
    /// Presents the error beside the field and offers to restore its accepted value.
    /// </summary>
    /// <param name="exception">The rejected edit or accepted-value failure.</param>
    /// <param name="rejectedDraft">Whether an uncommitted text draft caused the failure.</param>
    private void ShowError(ArgumentException exception, bool rejectedDraft)
    {
        error.text = exception.Message.Split('\n')[0];
        canRevertError = rejectedDraft;
        hasRejectedDraft = rejectedDraft;
        revertButton.gameObject.SetActive(rejectedDraft);
        changed?.Invoke();
    }

    /// <summary>
    /// Opens the visible primary action for the current media field.
    /// </summary>
    internal void InvokePrimaryMediaAction()
    {
        if (editArtwork != null)
            editArtwork();
        else
            importRequested?.Invoke(field);
    }

    /// <summary>
    /// Previews the media line containing the caret, retaining punctuation within file names.
    /// </summary>
    private void PreviewSelectedMedia()
    {
        if (editArtwork != null)
        {
            importRequested?.Invoke(field);
            return;
        }
        if (field?.IsMedia != true)
            return;
        if (IsAudioList(field))
        {
            string clip = field
                .Values.Where(value => !string.IsNullOrWhiteSpace(value))
                .ElementAtOrDefault(choiceDropdown.value);
            if (clip != null)
                previewRequested?.Invoke(field, clip, null);
            return;
        }
        Commit();
        if (HasError)
            return;
        try
        {
            ValidationRequested?.Invoke(field);
        }
        catch (ArgumentException exception)
        {
            ShowError(exception, false);
            return;
        }
        if (field.IsMediaDirectory)
        {
            string selected = mediaFiles.ElementAtOrDefault(choiceDropdown.value);
            if (selected != null)
                previewRequested?.Invoke(field, selected, null);
            return;
        }
        int line = field.IsList
            ? input
                .text.Take(Math.Min(input.caretPosition, input.text.Length))
                .Count(character => character == '\n')
            : 0;
        string address = field.Values.ElementAtOrDefault(line) ?? field.Values.FirstOrDefault();
        previewRequested?.Invoke(
            field,
            string.IsNullOrWhiteSpace(address) ? builtInPreviewAddress : address,
            null
        );
    }

    /// <summary>
    /// Requests named selection without exposing reference identifiers as free text.
    /// </summary>
    private void RequestSelection()
    {
        if (IsAudioList(field))
        {
            RemoveSelectedAudioClip();
            return;
        }
        if (presentation?.MediaChoices != null)
        {
            if (presentation.CanReplaceMedia)
                MediaReplacementRequested?.Invoke(field);
        }
        else
            SelectionRequested?.Invoke(field);
    }

    /// <summary>
    /// Reports whether one media field can use the compact chooser instead of an editable address.
    /// </summary>
    /// <param name="value">The field being presented.</param>
    /// <returns>True for scalar media files whose address is owned by the importer.</returns>
    private static bool IsCompactMedia(ContentPackEditorField value) =>
        value?.IsMedia == true && !value.IsMediaDirectory && !value.IsList;

    /// <summary>
    /// Reports whether a field owns a list of audio clips selected through file controls.
    /// </summary>
    /// <param name="value">The field being presented.</param>
    /// <returns>True for audio clip lists.</returns>
    private static bool IsAudioList(ContentPackEditorField value) =>
        value?.MediaType == ContentPackEditorMediaType.Audio
        && value.IsList
        && !value.IsMediaDirectory;

    /// <summary>
    /// Produces editable text without exposing importer-owned content addresses.
    /// </summary>
    /// <param name="value">The field being presented.</param>
    /// <returns>The value displayed by the text control.</returns>
    private static string GetEditorText(ContentPackEditorField value)
    {
        if (!value.IsList)
            return value.Value;
        return string.Join("\n", value.Values);
    }

    /// <summary>
    /// Reads the line-oriented draft for ordinary scalar lists.
    /// </summary>
    /// <param name="text">The visible line-oriented draft.</param>
    /// <returns>The stored values represented by the draft.</returns>
    private static IReadOnlyList<string> GetSubmittedListValues(string text)
    {
        string[] submitted = text.Split('\n')
            .Select(item => item.TrimEnd('\r'))
            .Where(item => item.Length > 0)
            .ToArray();
        return submitted;
    }

    /// <summary>
    /// Reduces a stored content address to the selected asset name shown in a compact chooser.
    /// </summary>
    /// <param name="address">The stored content address.</param>
    /// <returns>The selected asset name, or a concise empty state.</returns>
    private static string GetMediaDisplayName(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return "No file selected";
        string normalized = address.Replace('\\', '/').TrimEnd('/');
        int separator = normalized.LastIndexOf('/');
        return separator >= 0 ? normalized[(separator + 1)..] : normalized;
    }
}
