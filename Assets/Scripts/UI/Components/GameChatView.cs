using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Rebellion.Util.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Connects the shared chat panel to gameplay message delivery.
/// </summary>
public sealed class GameChatView : MonoBehaviour, ICancelable
{
    [SerializeField]
    private MenuChatPanelView panel;

    [SerializeField]
    private Button minimize;

    [SerializeField]
    private Button header;

    [SerializeField]
    private UIResizeHandle resizeHandle;
    private Vector2 expandedSize;
    private Func<string, Task<bool>> send;
    private CancelStack cancellation;
    private bool sending;
    private bool initialized;
    private bool minimized;
    private bool unread;
    private bool headerWasExpanded;
    private Color idleHeaderColor;
    private Color notificationColor;
    private int generation;
    private int focusedFrame;

    /// <summary>
    /// Starts an expanded conversation using the session's existing send function.
    /// </summary>
    /// <param name="theme">The active faction's existing interface colors.</param>
    /// <param name="submit">The existing message submission function.</param>
    /// <param name="cancelStack">The gameplay cancellation stack.</param>
    /// <param name="history">The complete plain-text conversation restored for this session.</param>
    public void Initialize(
        FactionTheme theme,
        Func<string, Task<bool>> submit,
        CancelStack cancelStack,
        string history = ""
    )
    {
        if (!initialized)
        {
            expandedSize = ((RectTransform)panel.transform).sizeDelta;
            resizeHandle.SizeChanged += HandleSizeChanged;
            idleHeaderColor = header.image.color;
            minimize.onClick.AddListener(ToggleMinimized);
            header.GetComponent<UIDragHandle>().Clicked += HandleHeaderClick;
            panel.MessageInput.onSelect.AddListener(_ => cancellation?.Register(this));
            panel.MessageInput.onDeselect.AddListener(_ => cancellation?.Unregister(this));
            panel.SendButton.onClick.AddListener(Send);
            ((MenuInputField)panel.MessageInput).RequireSelectionForFocus = true;
            panel.MessageInput.lineType = TMP_InputField.LineType.SingleLine;
            panel.MessageInput.restoreOriginalTextOnEscape = false;
            panel.MessageInput.onSubmit.AddListener(_ =>
            {
                if (Time.frameCount != focusedFrame)
                    Send();
            });
            panel.MessageInput.onValueChanged.AddListener(_ => RefreshSendButton());
            RefreshSendButton();
            initialized = true;
        }
        panel.transform.Find("Heading").GetComponent<TMP_Text>().color =
            theme.GetActiveWindowTitleColor();
        panel.SendButton.GetComponentInChildren<TMP_Text>().color = theme.GetHighlightTextColor();
        minimize.GetComponentInChildren<TMP_Text>().color = theme.GetHighlightTextColor();
        notificationColor = theme.GetPrimaryColor();
        unread = false;
        header.image.color = idleHeaderColor;
        ReleaseInput();
        generation++;
        sending = false;
        send = submit;
        cancellation = cancelStack;
        panel.SetTranscript(history);
        panel.MessageInput.text = string.Empty;
        panel.MessageInput.readOnly = false;
        panel.SendButton.GetComponentInChildren<TMP_Text>().text = GameText.Label("Send");
        RefreshSendButton();
        if (minimized)
            ToggleMinimized();
        else
            ApplyLayout();
    }

    /// <summary>
    /// Expands the chat when needed and focuses message entry.
    /// </summary>
    public void FocusInput()
    {
        if (!isActiveAndEnabled)
            return;
        if (minimized)
            ToggleMinimized();
        focusedFrame = Time.frameCount;
        cancellation?.Register(this);
        panel.MessageInput.Select();
        panel.MessageInput.ActivateInputField();
    }

    /// <summary>
    /// Appends a plain-text line using the shared transcript renderer.
    /// </summary>
    /// <param name="sender">The displayed sender.</param>
    /// <param name="text">The unmodified message text.</param>
    /// <param name="notify">Whether this received message marks collapsed chat unread.</param>
    public void AddMessage(string sender, string text, bool notify = true)
    {
        panel.SetTranscript(panel.Transcript.text + sender + ": " + text + "\n");
        if (notify && minimized)
            unread = true;
    }

    /// <summary>
    /// Collapses the complete conversation into a draggable Chat button, preserving its contents.
    /// </summary>
    public void ToggleMinimized()
    {
        if (!minimized)
            expandedSize = ((RectTransform)panel.transform).sizeDelta;
        minimized = !minimized;
        ApplyLayout();
        if (minimized)
            ReleaseInput();
        else
        {
            unread = false;
            header.image.color = idleHeaderColor;
        }
    }

    /// <summary>
    /// Reflows the transcript and fixed controls after a corner resize.
    /// </summary>
    /// <param name="size">The new expanded panel size.</param>
    private void HandleSizeChanged(Vector2 size)
    {
        expandedSize = size;
        ApplyLayout();
    }

    /// <summary>
    /// Fits the expanded conversation or collapsed button to its current desktop.
    /// </summary>
    private void ApplyLayout()
    {
        RectTransform rect = (RectTransform)panel.transform;
        TMP_Text title = panel.transform.Find("Heading").GetComponent<TMP_Text>();
        Rect desktop = ((RectTransform)rect.parent).rect;
        Vector2 size;
        if (minimized)
            size = new Vector2(Mathf.Ceil(title.GetPreferredValues(title.text).x) + 26, 28);
        else
        {
            if (desktop.width > 0 && desktop.height > 0)
                expandedSize = Vector2.Min(expandedSize, desktop.size);
            size = expandedSize;
            int width = Mathf.RoundToInt(size.x);
            int height = Mathf.RoundToInt(size.y);
            if (
                !Mathf.Approximately(panel.ScrollArea.ViewportWidth, width - 43)
                || !Mathf.Approximately(panel.ScrollArea.ViewportHeight, height - 78)
            )
            {
                bool followBottom = panel.ScrollArea.IsAtBottom;
                panel.SetLayout("Chat", width, height);
                panel.SetTranscript(panel.Transcript.text);
                if (followBottom)
                    panel.ScrollToBottom();
            }
        }
        rect.sizeDelta = size;
        title.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size.x - 26);
        ((RectTransform)header.transform).SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal,
            size.x
        );
        UILayout.SetSourceRect(
            (RectTransform)minimize.transform,
            Mathf.RoundToInt(size.x) - 36,
            2,
            30,
            24
        );
        UILayout.SetSourceRect(
            (RectTransform)resizeHandle.transform,
            Mathf.RoundToInt(size.x) - 12,
            Mathf.RoundToInt(size.y) - 12,
            12,
            12
        );
        header.interactable = minimized;
        minimize.gameObject.SetActive(!minimized);
        resizeHandle.gameObject.SetActive(!minimized);
        panel.ScrollArea.gameObject.SetActive(!minimized);
        panel.MessageInput.gameObject.SetActive(!minimized);
        panel.SendButton.gameObject.SetActive(!minimized);
        panel.transform.Find("InputFrame").gameObject.SetActive(!minimized);
        ClampPanelPosition();
    }

    /// <summary>
    /// Minimizes chat while preserving the draft and conversation.
    /// </summary>
    /// <returns>True when chat was expanded.</returns>
    public bool TryCancel()
    {
        if (minimized)
            return false;
        ToggleMinimized();
        return true;
    }

    /// <summary>
    /// Opens the collapsed button or minimizes an expanded header on a double-click.
    /// </summary>
    /// <param name="eventData">The completed header click.</param>
    private void HandleHeaderClick(PointerEventData eventData)
    {
        if (eventData.clickCount == 1)
            headerWasExpanded = !minimized;
        if (minimized || (eventData.clickCount == 2 && !headerWasExpanded))
            FocusInput();
        else if (eventData.clickCount == 2 && headerWasExpanded)
            ToggleMinimized();
    }

    /// <summary>
    /// Pulses unread chat using real time and handles Escape during text entry.
    /// </summary>
    private void Update()
    {
        if (minimized && unread)
            header.image.color = Color.Lerp(
                idleHeaderColor,
                notificationColor,
                0.3f * Mathf.PingPong(Time.unscaledTime * 2, 1)
            );
        if (
            !CutsceneManager.HasInputFocus
            && panel.gameObject.activeSelf
            && EventSystem.current?.currentSelectedGameObject == panel.MessageInput.gameObject
            && Input.GetKeyDown(KeyCode.Escape)
        )
            TryCancel();
    }

    /// <summary>
    /// Sends once, keeping rejected text available for retry.
    /// </summary>
    private async void Send()
    {
        if (
            !isActiveAndEnabled
            || minimized
            || sending
            || send == null
            || string.IsNullOrWhiteSpace(panel.MessageInput.text)
        )
            return;
        panel.MessageInput.Select();
        int version = generation;
        string text = panel.MessageInput.text;
        sending = panel.MessageInput.readOnly = true;
        RefreshSendButton();
        bool accepted = false;
        try
        {
            accepted = await send(text);
        }
        catch (Exception exception)
        {
            GameLogger.Warning("Could not send chat: " + exception.Message);
        }
        if (!this || version != generation)
            return;
        sending = panel.MessageInput.readOnly = false;
        panel.SendButton.GetComponentInChildren<TMP_Text>().text = accepted
            ? GameText.Label("Send")
            : GameText.Label("Retry");
        if (accepted)
        {
            AddMessage(GameText.Label("You"), text, notify: false);
            panel.MessageInput.text = string.Empty;
            panel.ScrollToBottom();
        }
        RefreshSendButton();
        if (
            !minimized
            && isActiveAndEnabled
            && EventSystem.current?.currentSelectedGameObject == panel.MessageInput.gameObject
        )
            panel.MessageInput.ActivateInputField();
    }

    /// <summary>
    /// Enables sending only for a nonempty draft with no pending submission.
    /// </summary>
    private void RefreshSendButton() =>
        panel.SendButton.interactable =
            !sending && !string.IsNullOrWhiteSpace(panel.MessageInput.text);

    /// <summary>
    /// Releases keyboard ownership without changing history visibility.
    /// </summary>
    private void ReleaseInput()
    {
        panel.MessageInput.DeactivateInputField();
        if (EventSystem.current?.currentSelectedGameObject == panel.MessageInput.gameObject)
            EventSystem.current.SetSelectedGameObject(null);
        cancellation?.Unregister(this);
    }

    /// <summary>
    /// Keeps the conversation reachable when its canvas changes size.
    /// </summary>
    [SuppressMessage("Roslynator", "RCS1213", Justification = "Invoked by Unity.")]
    private void OnRectTransformDimensionsChange()
    {
        if (initialized)
            ApplyLayout();
        else
            ClampPanelPosition();
    }

    /// <summary>
    /// Fits expanded or minimized chat inside its initialized desktop.
    /// </summary>
    private void ClampPanelPosition()
    {
        if (panel == null)
            return;
        RectTransform rect = (RectTransform)panel.transform;
        Rect desktop = ((RectTransform)rect.parent).rect;
        if (desktop.width <= 0 || desktop.height <= 0)
            return;
        Vector2 position = rect.anchoredPosition;
        position.x = Mathf.Clamp(position.x, 0, Mathf.Max(0, desktop.width - rect.rect.width));
        position.y = Mathf.Clamp(position.y, -Mathf.Max(0, desktop.height - rect.rect.height), 0);
        rect.anchoredPosition = position;
    }

    /// <summary>
    /// Releases keyboard ownership while gameplay is concealed.
    /// </summary>
    private void OnDisable() => ReleaseInput();
}
