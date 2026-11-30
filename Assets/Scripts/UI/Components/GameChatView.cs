using System;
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
    private Func<string, Task<bool>> send;
    private CancelStack cancellation;
    private bool sending;
    private bool initialized;
    private bool minimized;
    private int generation;
    private int focusedFrame;

    /// <summary>
    /// Starts a conversation using the session's existing send function.
    /// </summary>
    /// <param name="theme">The active faction's existing interface colors.</param>
    /// <param name="submit">The existing message submission function.</param>
    /// <param name="cancelStack">The gameplay cancellation stack.</param>
    public void Initialize(
        FactionTheme theme,
        Func<string, Task<bool>> submit,
        CancelStack cancelStack
    )
    {
        if (!initialized)
        {
            minimize.onClick.AddListener(ToggleMinimized);
            header.onClick.AddListener(FocusInput);
            panel.MessageInput.onSelect.AddListener(_ => cancellation?.Register(this));
            panel.SendButton.onClick.AddListener(Send);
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
        ReleaseInput();
        generation++;
        sending = false;
        send = submit;
        cancellation = cancelStack;
        panel.SetTranscript(string.Empty);
        panel.MessageInput.text = string.Empty;
        panel.MessageInput.readOnly = false;
        panel.SendButton.GetComponentInChildren<TMP_Text>().text = "Send";
        RefreshSendButton();
    }

    /// <summary>
    /// Expands the chat when needed and focuses message entry.
    /// </summary>
    public void FocusInput()
    {
        if (minimized)
            ToggleMinimized();
        focusedFrame = Time.frameCount;
        cancellation?.Register(this);
        panel.MessageInput.ActivateInputField();
    }

    /// <summary>
    /// Appends a plain-text line using the shared transcript renderer.
    /// </summary>
    /// <param name="sender">The displayed sender.</param>
    /// <param name="text">The unmodified message text.</param>
    public void AddMessage(string sender, string text)
    {
        panel.SetTranscript(panel.Transcript.text + sender + ": " + text + "\n");
    }

    /// <summary>
    /// Collapses the complete conversation into a draggable Chat button, preserving its contents.
    /// </summary>
    public void ToggleMinimized()
    {
        minimized = !minimized;
        RectTransform rect = (RectTransform)panel.transform;
        Vector2 size = minimized ? new Vector2(104, 28) : new Vector2(400, 232);
        rect.sizeDelta = size;
        ((RectTransform)header.transform).SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal,
            size.x
        );
        header.interactable = minimized;
        minimize.gameObject.SetActive(!minimized);
        panel.ScrollArea.gameObject.SetActive(!minimized);
        panel.MessageInput.gameObject.SetActive(!minimized);
        panel.SendButton.gameObject.SetActive(!minimized);
        panel.transform.Find("InputFrame").gameObject.SetActive(!minimized);
        Rect desktop = ((RectTransform)rect.parent).rect;
        Vector2 position = rect.anchoredPosition;
        position.x = Mathf.Clamp(position.x, 0, Mathf.Max(0, desktop.width - size.x));
        position.y = Mathf.Clamp(position.y, -Mathf.Max(0, desktop.height - size.y), 0);
        rect.anchoredPosition = position;
        if (minimized)
            ReleaseInput();
        else
            cancellation?.Register(this);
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
    /// Handles Escape while the chat field owns keyboard input.
    /// </summary>
    private void Update()
    {
        if (
            panel.gameObject.activeSelf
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
            minimized
            || sending
            || send == null
            || string.IsNullOrWhiteSpace(panel.MessageInput.text)
        )
            return;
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
        panel.SendButton.GetComponentInChildren<TMP_Text>().text = accepted ? "Send" : "Retry";
        if (accepted)
        {
            AddMessage("You", text);
            panel.MessageInput.text = string.Empty;
            panel.ScrollToBottom();
        }
        RefreshSendButton();
        if (!minimized)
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
    /// Releases keyboard ownership while gameplay is concealed.
    /// </summary>
    private void OnDisable() => ReleaseInput();
}
