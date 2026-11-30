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
    /// <param name="submit">The existing message submission function.</param>
    /// <param name="cancelStack">The gameplay cancellation stack.</param>
    public void Initialize(Func<string, Task<bool>> submit, CancelStack cancelStack)
    {
        if (!initialized)
        {
            minimize.onClick.AddListener(ToggleMinimized);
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
    /// Focuses message entry without changing the history visibility or panel position.
    /// </summary>
    public void FocusInput()
    {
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
    /// Collapses only the message history, leaving message entry available.
    /// </summary>
    public void ToggleMinimized()
    {
        minimized = !minimized;
        RectTransform rect = (RectTransform)panel.transform;
        float height = minimized ? 78 : 232;
        float offset = rect.rect.height - height;
        rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        foreach (
            RectTransform control in new[]
            {
                (RectTransform)panel.MessageInput.transform,
                (RectTransform)panel.SendButton.transform,
                (RectTransform)panel.transform.Find("InputFrame"),
            }
        )
            control.anchoredPosition += Vector2.up * offset;
        panel.ScrollArea.gameObject.SetActive(!minimized);
        minimize.GetComponentInChildren<TMP_Text>().text = minimized ? "+" : "−";
        Vector2 position = rect.anchoredPosition;
        position.y = Mathf.Clamp(
            position.y,
            -Mathf.Max(0, ((RectTransform)rect.parent).rect.height - height),
            0
        );
        rect.anchoredPosition = position;
        if (minimized)
            cancellation?.Unregister(this);
        else
            cancellation?.Register(this);
    }

    /// <summary>
    /// Minimizes history and releases text input while preserving the draft.
    /// </summary>
    /// <returns>True when chat owned text focus or had expanded history.</returns>
    public bool TryCancel()
    {
        bool focused =
            EventSystem.current?.currentSelectedGameObject == panel.MessageInput.gameObject;
        if (minimized && !focused)
            return false;
        if (!minimized)
            ToggleMinimized();
        ReleaseInput();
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
        if (sending || send == null || string.IsNullOrWhiteSpace(panel.MessageInput.text))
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
        if (panel.gameObject.activeSelf)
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
