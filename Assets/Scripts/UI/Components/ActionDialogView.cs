using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents a focused confirmation with up to two actions and a cancel path.
/// </summary>
public sealed class ActionDialogView : MonoBehaviour, ICancelable
{
    [SerializeField]
    private TextMeshProUGUI message;

    [SerializeField]
    private TextMeshProUGUI heading;

    [SerializeField]
    private TextMeshProUGUI note;

    [SerializeField]
    private Button primaryButton;

    [SerializeField]
    private Button secondaryButton;

    [SerializeField]
    private Button cancelButton;
    private bool canCancel = true;
    private bool bound;

    /// <summary>
    /// Occurs when an action or cancellation dismisses the dialog.
    /// </summary>
    internal event Action Dismissed;

    /// <summary>
    /// Binds cancel without retaining operation callbacks after dismissal.
    /// </summary>
    private void Awake() => BindControls();

    /// <summary>
    /// Connects cancel once for both runtime activation and direct dialog presentation.
    /// </summary>
    private void BindControls()
    {
        if (bound)
            return;
        if (
            message == null
            || primaryButton == null
            || secondaryButton == null
            || cancelButton == null
        )
            throw new MissingReferenceException(name + " has incomplete action-dialog references.");
        cancelButton.onClick.AddListener(Hide);
        bound = true;
    }

    /// <summary>
    /// Opens the confirmation with explicit semantic actions.
    /// </summary>
    /// <param name="text">The decision to present.</param>
    /// <param name="primaryText">The main action label.</param>
    /// <param name="primary">The main action.</param>
    /// <param name="secondaryText">The optional alternate action label.</param>
    /// <param name="secondary">The optional alternate action.</param>
    /// <param name="allowCancel">Whether the prompt may be dismissed without choosing an action.</param>
    /// <param name="title">The optional attention banner above the message.</param>
    /// <param name="cancelText">The visible label for dismissing the prompt.</param>
    /// <param name="noteText">Optional emphasis below the main message.</param>
    /// <param name="focusCancel">Whether to give Cancel the initial keyboard focus.</param>
    /// <param name="plainText">Whether to display external names and errors literally within the window.</param>
    public void Show(
        string text,
        string primaryText,
        Action primary,
        string secondaryText = null,
        Action secondary = null,
        bool allowCancel = true,
        string title = null,
        string cancelText = "Cancel",
        string noteText = null,
        bool focusCancel = false,
        bool plainText = false
    )
    {
        BindControls();
        message.richText = !plainText;
        message.overflowMode = plainText ? TextOverflowModes.Truncate : TextOverflowModes.Overflow;
        message.text = text;
        bool showHeading = heading != null && !string.IsNullOrEmpty(title);
        if (heading != null)
        {
            heading.text = title ?? string.Empty;
            heading.transform.parent.gameObject.SetActive(showHeading);
        }
        float headerHeight = showHeading ? 64 : 0;
        canCancel = allowCancel;
        cancelButton.gameObject.SetActive(allowCancel);
        cancelButton.GetComponentInChildren<TextMeshProUGUI>(true).text = GameText.Label(
            cancelText
        );
        Bind(primaryButton, primaryText, primary);
        Bind(secondaryButton, secondaryText, secondary);
        RectTransform panel = (RectTransform)message.transform.parent;
        Canvas canvas = GetComponentInParent<Canvas>()?.rootCanvas;
        float availableHeight =
            canvas == null ? 600 : ((RectTransform)canvas.transform).rect.height - 32;
        float maximumTextHeight = Mathf.Max(44, availableHeight - headerHeight - 132);
        float textWidth = panel.rect.width - 40;
        float height = Mathf.Max(
            44,
            message.GetPreferredValues(text, textWidth, float.PositiveInfinity).y
        );
        if (plainText)
            height = Mathf.Min(height, maximumTextHeight);
        message.rectTransform.sizeDelta = new Vector2(textWidth, height);
        message.rectTransform.anchoredPosition = new Vector2(20, -18 - headerHeight);
        if (note != null)
        {
            bool showNote = !string.IsNullOrEmpty(noteText);
            note.gameObject.SetActive(showNote);
            if (showNote)
            {
                const int noteGap = 8;
                note.richText = !plainText;
                note.overflowMode = plainText
                    ? TextOverflowModes.Truncate
                    : TextOverflowModes.Overflow;
                note.text = noteText;
                float noteHeight = note.GetPreferredValues(
                    noteText,
                    textWidth,
                    float.PositiveInfinity
                ).y;
                if (plainText)
                {
                    noteHeight = Mathf.Min(noteHeight, maximumTextHeight * 0.25f);
                    height = Mathf.Min(height, maximumTextHeight - noteGap - noteHeight);
                    message.rectTransform.SetSizeWithCurrentAnchors(
                        RectTransform.Axis.Vertical,
                        height
                    );
                }
                note.rectTransform.sizeDelta = new Vector2(textWidth, noteHeight);
                note.rectTransform.anchoredPosition = new Vector2(
                    20,
                    -18 - headerHeight - height - noteGap
                );
                height += noteGap + noteHeight;
            }
        }
        panel.sizeDelta = new Vector2(panel.rect.width, height + headerHeight + 92);
        float right = panel.rect.width - 20;
        int buttonCount = 1 + (secondary != null ? 1 : 0) + (allowCancel ? 1 : 0);
        float maximumWidth = (panel.rect.width - 40 - (buttonCount - 1) * 8) / buttonCount;
        foreach (Button button in new[] { primaryButton, secondaryButton, cancelButton })
        {
            if (!button.gameObject.activeSelf)
                continue;
            RectTransform rect = (RectTransform)button.transform;
            TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>(true);
            float width = Mathf.Clamp(label.preferredWidth + 24, 104, maximumWidth);
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            rect.anchoredPosition = new Vector2(right - width, -height - headerHeight - 38);
            right -= width + 8;
        }
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        (focusCancel && allowCancel ? cancelButton : primaryButton).Select();
    }

    /// <summary>
    /// Clears retained actions when the user dismisses the prompt.
    /// </summary>
    private void Hide()
    {
        primaryButton.onClick.RemoveAllListeners();
        secondaryButton.onClick.RemoveAllListeners();
        gameObject.SetActive(false);
        Dismissed?.Invoke();
    }

    /// <summary>
    /// Handles cancellation, dismissing only prompts that permit an unconfirmed exit.
    /// </summary>
    /// <returns>True when a visible prompt handled the request.</returns>
    public bool TryCancel()
    {
        if (!gameObject.activeSelf)
            return false;
        if (!canCancel)
            return true;
        Hide();
        return true;
    }

    /// <summary>
    /// Rebinds one action without accumulating listeners from previous prompts.
    /// </summary>
    /// <param name="button">The authored action button.</param>
    /// <param name="text">The action label.</param>
    /// <param name="action">The selected action.</param>
    private void Bind(Button button, string text, Action action)
    {
        button.onClick.RemoveAllListeners();
        button.gameObject.SetActive(action != null);
        button.GetComponentInChildren<TextMeshProUGUI>(true).text = text ?? string.Empty;
        if (action != null)
            button.onClick.AddListener(() =>
            {
                Hide();
                action();
            });
    }
}
