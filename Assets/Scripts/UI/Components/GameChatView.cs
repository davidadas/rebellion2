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
    private Button launcher;

    [SerializeField]
    private Button hide;
    private Func<string, Task<bool>> send;
    private CancelStack cancellation;
    private string title;
    private bool sending;
    private bool initialized;
    private int generation;
    private int focusedFrame;

    /// <summary>
    /// Starts a conversation using the session's existing send function.
    /// </summary>
    /// <param name="preview">Whether messages are local single-player previews.</param>
    /// <param name="submit">The existing message submission function.</param>
    /// <param name="cancelStack">The gameplay cancellation stack.</param>
    public void Initialize(bool preview, Func<string, Task<bool>> submit, CancelStack cancelStack)
    {
        if (!initialized)
        {
            launcher.onClick.AddListener(Open);
            hide.onClick.AddListener(() => TryCancel());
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
        TryCancel();
        generation++;
        sending = false;
        send = submit;
        cancellation = cancelStack;
        title = preview ? "Chat · Local preview" : "Chat";
        panel.SetTranscript(string.Empty);
        panel.SetTitle(title);
        panel.MessageInput.text = string.Empty;
        panel.MessageInput.readOnly = false;
        RefreshSendButton();
    }

    /// <summary>
    /// Opens the chat at its last position and focuses the input.
    /// </summary>
    public void Open()
    {
        panel.gameObject.SetActive(true);
        panel.SetTitle(title);
        launcher.GetComponentInChildren<TMP_Text>().text = "Chat";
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
        if (!panel.gameObject.activeSelf)
            launcher.GetComponentInChildren<TMP_Text>().text = "Chat •";
    }

    /// <summary>
    /// Collapses chat without losing the input or its dragged position.
    /// </summary>
    /// <returns>True when chat was open.</returns>
    public bool TryCancel()
    {
        if (!panel.gameObject.activeSelf)
            return false;
        panel.MessageInput.DeactivateInputField();
        if (EventSystem.current?.currentSelectedGameObject == panel.MessageInput.gameObject)
            EventSystem.current.SetSelectedGameObject(null);
        panel.gameObject.SetActive(false);
        cancellation?.Unregister(this);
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
        panel.SetTitle(accepted ? title : "Chat · Message not sent");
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
    /// Releases text focus and cancellation when gameplay is concealed.
    /// </summary>
    private void OnDisable() => TryCancel();
}
