using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Owns the authored message-detail panel, text wrapping, repeated lines, and detail navigation.
/// </summary>
public sealed class MessagesDetailPanelView : MonoBehaviour, IContentInitializable
{
    private const int _missionChoiceLinesX = 24;
    private const int _missionChoiceLinesY = 242;
    private const int _missionChoiceLinesWidth = 322;
    private const int _missionChoiceLinesHeight = 70;

    private readonly List<TextMeshProUGUI> detailLineTextFields = new List<TextMeshProUGUI>();
    private readonly List<string> renderedDetailLines = new List<string>();

    [SerializeField]
    private RawImage stripImage;

    [SerializeField]
    private Texture2D stripTexture;

    [SerializeField]
    private RawImage cardImage;

    [SerializeField]
    private RawImage overlayImage;

    [SerializeField]
    private RawImage bodyImage;

    [SerializeField]
    private Texture2D bodyTexture;

    [SerializeField]
    private RawImage iconImage;

    [SerializeField]
    private TextMeshProUGUI headerTextField;

    [SerializeField]
    private RawImage nextButtonImage;

    [SerializeField]
    private RawImagePressVisual nextButtonPressVisual;

    [SerializeField]
    private Button nextButton;

    [SerializeField]
    private Texture2D nextButtonUpTexture;

    [SerializeField]
    private Texture2D nextButtonDownTexture;

    [SerializeField]
    private Texture2D nextButtonDisabledTexture;

    [SerializeField]
    private RawImage previousButtonImage;

    [SerializeField]
    private RawImagePressVisual previousButtonPressVisual;

    [SerializeField]
    private Button previousButton;

    [SerializeField]
    private Texture2D previousButtonUpTexture;

    [SerializeField]
    private Texture2D previousButtonDownTexture;

    [SerializeField]
    private Texture2D previousButtonDisabledTexture;

    [SerializeField]
    private ScrollAreaView linesScrollArea;

    [SerializeField]
    private TextMeshProUGUI lineTextTemplate;

    [SerializeField]
    private int linesContentPadding;

    [SerializeField]
    private RawImage missionContinueButtonImage;

    [SerializeField]
    private RawImagePressVisual missionContinueButtonPressVisual;

    [SerializeField]
    private Button missionContinueButton;

    [SerializeField]
    private Texture2D missionContinueButtonUpTexture;

    [SerializeField]
    private Texture2D missionContinueButtonDownTexture;

    [SerializeField]
    private RawImage missionAbortButtonImage;

    [SerializeField]
    private RawImagePressVisual missionAbortButtonPressVisual;

    [SerializeField]
    private Button missionAbortButton;

    [SerializeField]
    private Texture2D missionAbortButtonUpTexture;

    [SerializeField]
    private Texture2D missionAbortButtonDownTexture;

    private RectInt cardTemplateRect;
    private bool initialized;
    private bool headerTemplateRichText;
    private bool lineTemplateRichText;
    private RectInt linesScrollAreaTemplateRect;
    private RectInt linesViewportTemplateRect;
    private RectInt linesScrollbarTemplateRect;
    private RectInt lineTextTemplateRect;
    private bool renderedAnyDetailLines;
    private string renderedMessageId = string.Empty;
    private RectInt overlayTemplateRect;
    private readonly Dictionary<RectTransform, RectInt> layoutDefaults = new();
    private SourceRectLayout missionChoiceTextArea;
    private float? lineRightInset;
    private bool boundCardArea;
    private bool boundOverlayArea;
    private TextOverflowModes? headerOverflow;

    /// <summary>
    /// Gets the source rectangles defining message details and navigation.
    /// </summary>
    public IReadOnlyDictionary<string, WindowLayoutRegion> LayoutRegions =>
        new Dictionary<string, WindowLayoutRegion>
        {
            [nameof(MessagesWindowLayout.DetailImageArea)] = new(
                cardTemplateRect,
                cardImage,
                cardImage.rectTransform
            ),
            [nameof(MessagesWindowLayout.OverlayImageArea)] = new(
                overlayTemplateRect,
                overlayImage,
                overlayImage.rectTransform
            ),
            [nameof(MessagesWindowLayout.HeaderArea)] = UILayout.GetLayoutRegion(
                headerTextField.rectTransform,
                transform
            ),
            [nameof(MessagesWindowLayout.TextArea)] = new(
                linesScrollAreaTemplateRect,
                control: (RectTransform)linesScrollArea.transform
            ),
            [nameof(MessagesWindowLayout.IconArea)] = UILayout.GetLayoutRegion(
                iconImage.rectTransform,
                transform
            ),
            [nameof(MessagesWindowLayout.NextButtonArea)] = UILayout.GetLayoutRegion(
                nextButtonImage.rectTransform,
                transform
            ),
            [nameof(MessagesWindowLayout.PreviousButtonArea)] = UILayout.GetLayoutRegion(
                previousButtonImage.rectTransform,
                transform
            ),
            [nameof(MessagesWindowLayout.ContinueButtonArea)] = UILayout.GetLayoutRegion(
                missionContinueButtonImage.rectTransform,
                transform
            ),
            [nameof(MessagesWindowLayout.AbortButtonArea)] = UILayout.GetLayoutRegion(
                missionAbortButtonImage.rectTransform,
                transform
            ),
            [nameof(MessagesWindowLayout.MissionChoiceTextArea)] = new(
                missionChoiceTextArea == null
                    ? new RectInt(
                        _missionChoiceLinesX,
                        _missionChoiceLinesY,
                        _missionChoiceLinesWidth,
                        _missionChoiceLinesHeight
                    )
                    : new RectInt(
                        missionChoiceTextArea.X,
                        missionChoiceTextArea.Y,
                        missionChoiceTextArea.Width,
                        missionChoiceTextArea.Height
                    ),
                control: (RectTransform)linesScrollArea.transform
            ),
        };

    /// <summary>
    /// Raised when the next message is requested.
    /// </summary>
    public event Action NextRequested;

    /// <summary>
    /// Raised when the previous message is requested.
    /// </summary>
    public event Action PreviousRequested;

    /// <summary>
    /// Raised when the continuing mission should remain active.
    /// </summary>
    public event Action MissionContinueRequested;

    /// <summary>
    /// Raised when the continuing mission should be aborted.
    /// </summary>
    public event Action MissionAbortRequested;

    /// <summary>
    /// Raised when a mission-choice control is pressed.
    /// </summary>
    public event Action MissionChoiceControlPressed;

    /// <summary>
    /// Restores every content-sourced state texture from installation content.
    /// </summary>
    /// <param name="contentAssets">The active content asset source.</param>
    public void InitializeContent(IContentAssetSource contentAssets)
    {
        bodyTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_detail_body"
        );
        stripTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_detail_strip"
        );
        nextButtonUpTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_next_button_up"
        );
        nextButtonDownTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_next_button_pressed"
        );
        nextButtonDisabledTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_next_button_disabled"
        );
        previousButtonUpTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_previous_button_up"
        );
        previousButtonDownTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_previous_button_pressed"
        );
        previousButtonDisabledTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_previous_button_disabled"
        );
        missionContinueButtonUpTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_mission_continue_button_up"
        );
        missionContinueButtonDownTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_mission_continue_button_pressed"
        );
        missionAbortButtonUpTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_mission_abort_button_up"
        );
        missionAbortButtonDownTexture = ContentBindings.RequireTexture(
            contentAssets,
            "Application/Strategy/UI/Windows/ui_strategyview_messages_window_mission_abort_button_pressed"
        );
        VerifyReferences();
    }

    /// <summary>
    /// Reports whether a text or choice region is displayed for the selected message.
    /// </summary>
    /// <param name="member">The layout member to inspect.</param>
    /// <returns>Whether the corresponding controls are visible.</returns>
    public bool IsRegionVisible(string member) =>
        member switch
        {
            nameof(MessagesWindowLayout.TextArea) => !missionContinueButton.gameObject.activeSelf,
            nameof(MessagesWindowLayout.MissionChoiceTextArea)
            or nameof(MessagesWindowLayout.ContinueButtonArea)
            or nameof(MessagesWindowLayout.AbortButtonArea) => missionContinueButton
                .gameObject
                .activeSelf,
            _ => true,
        };

    /// <summary>
    /// Applies optional message-region bounds and updates the templates used by text and image fitting.
    /// </summary>
    /// <param name="layout">The faction's optional message layout.</param>
    public void ApplyLayout(MessagesWindowLayout layout)
    {
        EnsureInitialized();
        headerOverflow ??= headerTextField.overflowMode;
        headerTextField.overflowMode =
            layout?.HeaderArea == null ? headerOverflow.Value : TextOverflowModes.Ellipsis;
        RectInt previousTextArea = linesScrollAreaTemplateRect;
        int previousWrapWidth = lineTextTemplateRect.width;
        if (!layoutDefaults.ContainsKey(cardImage.rectTransform))
        {
            layoutDefaults.Add(cardImage.rectTransform, cardTemplateRect);
            layoutDefaults.Add(overlayImage.rectTransform, overlayTemplateRect);
        }
        cardTemplateRect = UILayout.ApplySourceLayout(
            cardImage.rectTransform,
            layout?.DetailImageArea,
            layoutDefaults
        );
        overlayTemplateRect = UILayout.ApplySourceLayout(
            overlayImage.rectTransform,
            layout?.OverlayImageArea,
            layoutDefaults
        );
        UILayout.ApplySourceLayout(
            headerTextField.rectTransform,
            layout?.HeaderArea,
            layoutDefaults
        );
        UILayout.ApplySourceLayout(iconImage.rectTransform, layout?.IconArea, layoutDefaults);
        UILayout.ApplySourceLayout(
            nextButtonImage.rectTransform,
            layout?.NextButtonArea,
            layoutDefaults
        );
        UILayout.ApplySourceLayout(
            previousButtonImage.rectTransform,
            layout?.PreviousButtonArea,
            layoutDefaults
        );
        UILayout.ApplySourceLayout(
            missionContinueButtonImage.rectTransform,
            layout?.ContinueButtonArea,
            layoutDefaults
        );
        UILayout.ApplySourceLayout(
            missionAbortButtonImage.rectTransform,
            layout?.AbortButtonArea,
            layoutDefaults
        );
        lineRightInset ??= linesViewportTemplateRect.width - lineTextTemplateRect.xMax;
        RectInt originalLine = UILayout.ApplySourceLayout(
            lineTextTemplate.rectTransform,
            null,
            layoutDefaults
        );
        linesScrollArea.ApplySourceLayout(layout?.TextArea);
        linesScrollAreaTemplateRect = UILayout.GetSourceRect(
            (RectTransform)linesScrollArea.transform
        );
        linesViewportTemplateRect = UILayout.GetSourceRect(linesScrollArea.ViewportRoot);
        linesScrollbarTemplateRect = UILayout.GetSourceRect(
            (RectTransform)linesScrollArea.GetComponentInChildren<Scrollbar>(true).transform
        );
        lineTextTemplateRect = new RectInt(
            originalLine.x,
            originalLine.y,
            Mathf.Max(
                1,
                Mathf.RoundToInt(
                    linesScrollArea.ViewportWidth - originalLine.x - lineRightInset.Value
                )
            ),
            originalLine.height
        );
        UILayout.SetSourceRect(
            lineTextTemplate.rectTransform,
            lineTextTemplateRect.x,
            lineTextTemplateRect.y,
            lineTextTemplateRect.width,
            lineTextTemplateRect.height
        );
        missionChoiceTextArea = layout?.MissionChoiceTextArea;
        boundCardArea = layout?.DetailImageArea != null;
        boundOverlayArea = layout?.OverlayImageArea != null;
        if (
            previousTextArea != linesScrollAreaTemplateRect
            || previousWrapWidth != lineTextTemplateRect.width
        )
            renderedAnyDetailLines = false;
    }

    /// <summary>
    /// Applies a complete message-detail presentation snapshot.
    /// </summary>
    /// <param name="data">The projected detail presentation.</param>
    public void Render(MessagesDetailPanelRenderData data)
    {
        EnsureInitialized();
        VerifyReferences();
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        SetImageAtAuthoredRect(stripImage, stripTexture);
        RenderScaledImage(cardImage, data.CardTexture, cardTemplateRect, boundCardArea);
        RenderScaledImage(overlayImage, data.OverlayTexture, overlayTemplateRect, boundOverlayArea);
        SetImageAtAuthoredRect(bodyImage, bodyTexture);
        SetImageAtAuthoredRect(iconImage, data.IconTexture);
        headerTextField.richText = !data.PlainText && headerTemplateRichText;
        lineTextTemplate.richText = !data.PlainText && lineTemplateRichText;
        UILayout.SetTextContent(headerTextField, data.Header);
        SetNavigationButton(
            nextButtonImage,
            nextButtonPressVisual,
            nextButton,
            data.NextDisabled,
            nextButtonUpTexture,
            nextButtonDownTexture,
            nextButtonDisabledTexture
        );
        SetNavigationButton(
            previousButtonImage,
            previousButtonPressVisual,
            previousButton,
            data.PreviousDisabled,
            previousButtonUpTexture,
            previousButtonDownTexture,
            previousButtonDisabledTexture
        );
        SetNavigationButton(
            missionContinueButtonImage,
            missionContinueButtonPressVisual,
            missionContinueButton,
            false,
            missionContinueButtonUpTexture,
            missionContinueButtonDownTexture,
            null
        );
        SetNavigationButton(
            missionAbortButtonImage,
            missionAbortButtonPressVisual,
            missionAbortButton,
            false,
            missionAbortButtonUpTexture,
            missionAbortButtonDownTexture,
            null
        );
        RenderMissionContinuationChoice(data.MissionContinuationChoiceVisible);
        RenderLines(data.MessageId, UILayout.WrapText(lineTextTemplate, data.Text, GetWrapWidth()));
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Scrolls the open text without navigating to another entry.
    /// </summary>
    /// <param name="down">Whether to move toward the end of the text.</param>
    internal void ScrollLine(bool down) => linesScrollArea.ScrollLine(down);

    /// <summary>
    /// Hides the complete detail panel without changing its local scroll history.
    /// </summary>
    public void Hide()
    {
        gameObject.SetActive(false);
    }

    /// <summary>
    /// Returns the authored detail-line wrap width.
    /// </summary>
    /// <returns>The wrap width in source-space units.</returns>
    private int GetWrapWidth()
    {
        EnsureInitialized();
        return UILayout.GetSourceRect(lineTextTemplate.rectTransform).width;
    }

    /// <summary>
    /// Returns the content height required for a wrapped line count.
    /// </summary>
    /// <param name="lineCount">The number of wrapped lines.</param>
    /// <returns>The required content height in source-space units.</returns>
    private int GetContentHeight(int lineCount)
    {
        EnsureInitialized();
        RectInt template = UILayout.GetSourceRect(lineTextTemplate.rectTransform);
        return template.y + linesContentPadding + lineCount * GetLinePitch();
    }

    /// <summary>
    /// Returns the authored line pitch in source-space units.
    /// </summary>
    /// <returns>The detail-line pitch.</returns>
    private int GetLinePitch()
    {
        EnsureInitialized();
        return UILayout.GetSourceRect(lineTextTemplate.rectTransform).height;
    }

    /// <summary>
    /// Calculates the displayed detail-art rectangle within its authored width.
    /// </summary>
    /// <param name="texture">The displayed artwork.</param>
    /// <param name="template">The authored artwork rectangle.</param>
    /// <returns>The aspect-preserving source-space rectangle.</returns>
    internal static RectInt GetScaledImageRect(Texture texture, RectInt template)
    {
        if (texture == null || texture.width <= 0 || texture.height <= 0 || template.width <= 0)
            return template;

        int height = Mathf.RoundToInt(texture.height / (texture.width / (float)template.width));
        return new RectInt(template.x, template.y, template.width, height);
    }

    /// <summary>
    /// Verifies authored references, captures artwork slots, and binds navigation.
    /// </summary>
    private void Awake()
    {
        EnsureInitialized();
    }

    /// <summary>
    /// Detaches the authored navigation listeners owned by this view.
    /// </summary>
    private void OnDestroy()
    {
        if (nextButton != null)
            nextButton.onClick.RemoveListener(RequestNext);
        if (previousButton != null)
            previousButton.onClick.RemoveListener(RequestPrevious);
        if (missionContinueButton != null)
            missionContinueButton.onClick.RemoveListener(RequestMissionContinue);
        if (missionAbortButton != null)
            missionAbortButton.onClick.RemoveListener(RequestMissionAbort);
    }

    /// <summary>
    /// Initializes authored presentation state exactly once.
    /// </summary>
    private void EnsureInitialized()
    {
        if (initialized)
            return;

        VerifyReferences(false);
        cardTemplateRect = UILayout.GetSourceRect(cardImage.rectTransform);
        overlayTemplateRect = UILayout.GetSourceRect(overlayImage.rectTransform);
        linesScrollAreaTemplateRect = UILayout.GetSourceRect(
            linesScrollArea.transform as RectTransform
        );
        linesViewportTemplateRect = UILayout.GetSourceRect(linesScrollArea.ViewportRoot);
        linesScrollbarTemplateRect = UILayout.GetSourceRect(
            linesScrollArea.GetComponentInChildren<Scrollbar>(true).transform as RectTransform
        );
        headerTemplateRichText = headerTextField.richText;
        lineTemplateRichText = lineTextTemplate.richText;
        lineTextTemplateRect = UILayout.GetSourceRect(lineTextTemplate.rectTransform);
        linesScrollArea.ApplySourceLayout(null);
        nextButton.onClick.AddListener(RequestNext);
        previousButton.onClick.AddListener(RequestPrevious);
        missionContinueButton.onClick.AddListener(RequestMissionContinue);
        missionAbortButton.onClick.AddListener(RequestMissionAbort);
        lineTextTemplate.gameObject.SetActive(false);
        initialized = true;
    }

    /// <summary>
    /// Raises the semantic next-message request.
    /// </summary>
    private void RequestNext()
    {
        NextRequested?.Invoke();
    }

    /// <summary>
    /// Raises the semantic previous-message request.
    /// </summary>
    private void RequestPrevious()
    {
        PreviousRequested?.Invoke();
    }

    /// <summary>
    /// Raises the semantic continue-mission choice.
    /// </summary>
    private void RequestMissionContinue()
    {
        MissionChoiceControlPressed?.Invoke();
        MissionContinueRequested?.Invoke();
    }

    /// <summary>
    /// Raises the semantic abort-mission choice.
    /// </summary>
    private void RequestMissionAbort()
    {
        MissionChoiceControlPressed?.Invoke();
        MissionAbortRequested?.Invoke();
    }

    /// <summary>
    /// Applies the continuing-mission choice visibility and reserves its detail-body width.
    /// </summary>
    /// <param name="visible">Whether the choice controls are available.</param>
    private void RenderMissionContinuationChoice(bool visible)
    {
        missionContinueButton.gameObject.SetActive(visible);
        missionAbortButton.gameObject.SetActive(visible);

        RectInt scrollAreaRect = linesScrollAreaTemplateRect;
        RectInt viewportRect = linesViewportTemplateRect;
        RectInt scrollbarRect = linesScrollbarTemplateRect;
        RectInt lineRect = lineTextTemplateRect;
        if (visible)
        {
            scrollAreaRect = LayoutRegions[
                nameof(MessagesWindowLayout.MissionChoiceTextArea)
            ].Bounds;
            int viewportWidth = Mathf.Max(
                1,
                scrollAreaRect.width - linesScrollbarTemplateRect.width
            );
            viewportRect = new RectInt(0, 0, viewportWidth, scrollAreaRect.height);
            scrollbarRect = new RectInt(
                viewportWidth,
                0,
                linesScrollbarTemplateRect.width,
                scrollAreaRect.height
            );
            lineRect = new RectInt(
                lineTextTemplateRect.x,
                lineTextTemplateRect.y,
                viewportWidth,
                lineTextTemplateRect.height
            );
        }

        UILayout.SetSourceRect(
            linesScrollArea.transform as RectTransform,
            scrollAreaRect.x,
            scrollAreaRect.y,
            scrollAreaRect.width,
            scrollAreaRect.height
        );
        linesScrollArea.SetLayout(
            new Vector2(viewportRect.x, viewportRect.y),
            new Vector2(viewportRect.width, viewportRect.height),
            new Vector2(scrollbarRect.x, scrollbarRect.y),
            new Vector2(scrollbarRect.width, scrollbarRect.height)
        );
        UILayout.SetSourceRect(
            lineTextTemplate.rectTransform,
            lineRect.x,
            lineRect.y,
            lineRect.width,
            lineRect.height
        );
    }

    /// <summary>
    /// Reconciles repeated text lines and detail scroll state.
    /// </summary>
    /// <param name="messageId">The selected source message identifier.</param>
    /// <param name="lines">The wrapped detail lines.</param>
    private void RenderLines(string messageId, IReadOnlyList<string> lines)
    {
        IReadOnlyList<string> safeLines = lines ?? Array.Empty<string>();
        bool resetScroll = LinesChanged(messageId, safeLines);
        linesScrollArea.SetContentHeight(
            GetContentHeight(safeLines.Count),
            GetLinePitch(),
            resetScroll
        );

        RectInt template = UILayout.GetSourceRect(lineTextTemplate.rectTransform);
        int linePitch = GetLinePitch();
        for (int index = 0; index < safeLines.Count; index++)
        {
            TextMeshProUGUI text = GetLineTextField(index);
            text.richText = lineTextTemplate.richText;
            UILayout.SetTemplateText(
                text,
                lineTextTemplate,
                safeLines[index],
                Color.white,
                new RectInt(
                    template.x,
                    template.y + index * linePitch,
                    template.width,
                    template.height
                )
            );
        }

        for (int index = safeLines.Count; index < detailLineTextFields.Count; index++)
            detailLineTextFields[index].gameObject.SetActive(false);

        renderedAnyDetailLines = true;
        renderedMessageId = messageId ?? string.Empty;
        renderedDetailLines.Clear();
        renderedDetailLines.AddRange(safeLines);
    }

    /// <summary>
    /// Returns whether selected detail or wrapped text changed since the previous render.
    /// </summary>
    /// <param name="messageId">The selected source message identifier.</param>
    /// <param name="lines">The current wrapped detail lines.</param>
    /// <returns><see langword="true"/> when scroll state should reset.</returns>
    private bool LinesChanged(string messageId, IReadOnlyList<string> lines)
    {
        if (
            !renderedAnyDetailLines
            || renderedMessageId != (messageId ?? string.Empty)
            || renderedDetailLines.Count != lines.Count
        )
            return true;

        for (int index = 0; index < lines.Count; index++)
        {
            if (renderedDetailLines[index] != lines[index])
                return true;
        }

        return false;
    }

    /// <summary>
    /// Returns or creates one repeated line text field from the authored template.
    /// </summary>
    /// <param name="index">The zero-based line index.</param>
    /// <returns>The repeated text field.</returns>
    private TextMeshProUGUI GetLineTextField(int index)
    {
        while (detailLineTextFields.Count <= index)
        {
            TextMeshProUGUI text = Instantiate(lineTextTemplate, linesScrollArea.ContentRoot);
            text.name = $"DetailLineTextField{detailLineTextFields.Count}";
            detailLineTextFields.Add(text);
        }

        return detailLineTextFields[index];
    }

    /// <summary>
    /// Applies an image texture while preserving its authored rectangle.
    /// </summary>
    /// <param name="image">The authored image.</param>
    /// <param name="texture">The displayed texture.</param>
    private static void SetImageAtAuthoredRect(RawImage image, Texture texture)
    {
        UILayout.SetImageTexture(image, texture);
    }

    /// <summary>
    /// Applies detail artwork with its source aspect ratio and authored width.
    /// </summary>
    /// <param name="image">The authored artwork image.</param>
    /// <param name="texture">The displayed artwork.</param>
    /// <param name="template">The authored artwork slot.</param>
    /// <param name="fitArea">Whether the complete configured rectangle bounds the fitted image.</param>
    private static void RenderScaledImage(
        RawImage image,
        Texture texture,
        RectInt template,
        bool fitArea = false
    )
    {
        if (texture == null)
        {
            image.gameObject.SetActive(false);
            return;
        }

        RectInt rect = fitArea
            ? UILayout.GetFittedImageRect(new Vector2Int(texture.width, texture.height), template)
            : GetScaledImageRect(texture, template);
        image.uvRect = new Rect(0f, 0f, 1f, 1f);
        UILayout.SetImage(image, texture, rect.x, rect.y, rect.width, rect.height);
    }

    /// <summary>
    /// Applies an enabled or disabled navigation-button presentation.
    /// </summary>
    /// <param name="image">The authored button image.</param>
    /// <param name="pressVisual">The authored pressed-state visual.</param>
    /// <param name="button">The authored button control.</param>
    /// <param name="disabled">Whether the control is disabled.</param>
    /// <param name="upTexture">The enabled normal texture.</param>
    /// <param name="downTexture">The enabled pressed texture.</param>
    /// <param name="disabledTexture">The disabled texture.</param>
    private static void SetNavigationButton(
        RawImage image,
        RawImagePressVisual pressVisual,
        Button button,
        bool disabled,
        Texture upTexture,
        Texture downTexture,
        Texture disabledTexture
    )
    {
        Texture texture = disabled ? disabledTexture : upTexture;
        pressVisual.SetInteractiveTextures(texture, disabled ? null : downTexture);
        button.interactable = !disabled && texture != null;
        image.raycastTarget = button.interactable;
    }

    /// <summary>
    /// Verifies every authored detail-panel reference before use.
    /// </summary>
    /// <param name="verifyContent">Whether verify content.</param>
    private void VerifyReferences(bool verifyContent = true)
    {
        if (stripImage == null || (verifyContent && stripTexture == null))
            throw new MissingReferenceException($"{name}/StripImage is missing.");
        if (cardImage == null || overlayImage == null)
            throw new MissingReferenceException($"{name}/DetailArtwork is missing.");
        if (bodyImage == null || (verifyContent && bodyTexture == null))
            throw new MissingReferenceException($"{name}/BodyImage is missing.");
        if (iconImage == null || headerTextField == null)
            throw new MissingReferenceException($"{name}/DetailHeader is missing.");
        if (nextButtonImage == null || nextButtonPressVisual == null || nextButton == null)
            throw new MissingReferenceException($"{name}/NextButton is missing.");
        if (
            previousButtonImage == null
            || previousButtonPressVisual == null
            || previousButton == null
        )
            throw new MissingReferenceException($"{name}/PreviousButton is missing.");
        if (linesScrollArea == null || lineTextTemplate == null)
            throw new MissingReferenceException($"{name}/DetailLines are missing.");
        if (
            missionContinueButtonImage == null
            || missionContinueButtonPressVisual == null
            || missionContinueButton == null
            || missionAbortButtonImage == null
            || missionAbortButtonPressVisual == null
            || missionAbortButton == null
        )
            throw new MissingReferenceException($"{name}/MissionContinuationChoice is missing.");
        if (
            verifyContent
            && (
                missionContinueButtonUpTexture == null
                || missionContinueButtonDownTexture == null
                || missionAbortButtonUpTexture == null
                || missionAbortButtonDownTexture == null
            )
        )
            throw new MissingReferenceException(
                $"{name}/MissionContinuationChoiceTextures are missing."
            );
    }
}
