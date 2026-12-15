using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Shows a message with a corrective action while releasing actions from earlier messages.
/// </summary>
public sealed class ActionNoticeView : MonoBehaviour
{
    [SerializeField]
    private TMP_Text message;

    [SerializeField]
    private Button actionButton;
    private Action action;
    private bool bound;

    /// <summary>
    /// Connects the authored action control.
    /// </summary>
    private void Awake() => Bind();

    /// <summary>
    /// Validates the authored references and binds one listener.
    /// </summary>
    private void Bind()
    {
        if (bound)
            return;
        if (message == null || actionButton == null)
            throw new MissingReferenceException(name + " has incomplete action notice references.");
        actionButton.onClick.AddListener(Select);
        bound = true;
    }

    /// <summary>
    /// Replaces the message and its optional correction without interpreting message text as markup.
    /// </summary>
    /// <param name="text">The message to display.</param>
    /// <param name="actionLabel">The corrective action's accessible description.</param>
    /// <param name="selected">The correction to invoke, or null for ordinary status text.</param>
    public void Show(string text, string actionLabel = null, Action selected = null)
    {
        Bind();
        if (selected != null && string.IsNullOrWhiteSpace(actionLabel))
            throw new ArgumentException(
                "A correction needs an accessible action label.",
                nameof(actionLabel)
            );
        action = selected;
        message.richText = false;
        message.text = text ?? string.Empty;
        message.fontStyle =
            (message.fontStyle & ~FontStyles.Underline)
            | (selected == null ? FontStyles.Normal : FontStyles.Underline);
        actionButton.interactable = selected != null;
        actionButton.targetGraphic.raycastTarget = selected != null;
        HelpTooltipView tooltip = actionButton.GetComponent<HelpTooltipView>();
        if (tooltip != null)
        {
            tooltip.Configure(actionLabel ?? string.Empty, captionFont: message.font);
            tooltip.enabled = selected != null;
        }
        gameObject.SetActive(!string.IsNullOrEmpty(text));
    }

    /// <summary>
    /// Prevents correction actions while the owning operation is busy.
    /// </summary>
    /// <param name="enabled">Whether the owner currently accepts interaction.</param>
    public void SetInteractable(bool enabled) =>
        actionButton.interactable = enabled && action != null;

    /// <summary>
    /// Invokes only the currently displayed message's correction.
    /// </summary>
    private void Select()
    {
        if (actionButton.isActiveAndEnabled && actionButton.interactable)
            action?.Invoke();
    }

    /// <summary>
    /// Releases retained callbacks and the authored listener.
    /// </summary>
    private void OnDestroy()
    {
        action = null;
        if (bound)
            actionButton.onClick.RemoveListener(Select);
    }
}
