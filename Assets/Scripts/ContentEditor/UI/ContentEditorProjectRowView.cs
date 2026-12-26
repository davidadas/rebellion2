using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents a local working folder or a published package with explicit actions.
/// </summary>
public sealed class ContentEditorProjectRowView : MonoBehaviour
{
    internal const int Height = 92;
    internal const int Gap = 12;

    [SerializeField]
    private TMP_Text title;

    [SerializeField]
    private TMP_Text summary;

    [SerializeField]
    private TMP_Text detail;

    [SerializeField]
    private Button primary;

    [SerializeField]
    private Button secondary;

    [SerializeField]
    private Button extra;

    internal Button More => extra;

    private TMP_Text primaryCaption;
    private TMP_Text secondaryCaption;
    private TMP_Text extraCaption;
    private Action primaryAction;
    private Action secondaryAction;
    private Action extraAction;
    private bool bound;
    private string subtitle;

    /// <summary>
    /// Reuses a row for its current metadata and available actions.
    /// </summary>
    /// <param name="name">The readable project or package name.</param>
    /// <param name="status">The authored or published version and state.</param>
    /// <param name="location">The publication or availability state.</param>
    /// <param name="primaryLabel">The primary action label.</param>
    /// <param name="onPrimary">The primary action, or null when unavailable.</param>
    /// <param name="secondaryLabel">The optional second action label.</param>
    /// <param name="onSecondary">The optional second action.</param>
    /// <param name="extraLabel">The optional action label next to the project location.</param>
    /// <param name="onExtra">The optional action next to the project location.</param>
    /// <param name="showError">Highlights a missing or unreadable project.</param>
    /// <param name="published">Whether a current release was returned by Thunderstore.</param>
    internal void Render(
        string name,
        string status,
        string location,
        string primaryLabel,
        Action onPrimary,
        string secondaryLabel = null,
        Action onSecondary = null,
        string extraLabel = null,
        Action onExtra = null,
        bool showError = false,
        bool published = false
    )
    {
        if (!bound)
        {
            primaryCaption = primary.GetComponentInChildren<TMP_Text>(true);
            secondaryCaption = secondary.GetComponentInChildren<TMP_Text>(true);
            extraCaption = extra.GetComponentInChildren<TMP_Text>(true);
            extraCaption.fontSize = 24;
            primary.onClick.AddListener(InvokePrimary);
            secondary.onClick.AddListener(InvokeSecondary);
            extra.onClick.AddListener(InvokeExtra);
            bound = true;
        }
        title.text = name;
        subtitle = status;
        summary.text = status;
        summary
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(showError ? ContentEditorColorRole.Error : ContentEditorColorRole.Muted);
        detail.text = location;
        detail
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(published ? ContentEditorColorRole.Success : ContentEditorColorRole.Muted);
        primaryCaption.text = primaryLabel;
        secondaryCaption.text = secondaryLabel ?? string.Empty;
        primaryAction = onPrimary;
        secondaryAction = onSecondary;
        extraAction = onExtra;
        extraCaption.text = extraLabel ?? string.Empty;
        extra.gameObject.SetActive(onExtra != null);
        primary.interactable = onPrimary != null;
        secondary.interactable = onSecondary != null;
        secondary.gameObject.SetActive(onSecondary != null);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Fits reused controls to the current scroll viewport.
    /// </summary>
    /// <param name="top">The row's vertical position.</param>
    /// <param name="width">The available viewport width.</param>
    internal void SetLayout(int top, int width)
    {
        UILayout.SetSourceRect((RectTransform)transform, 0, top, width, Height);
        int actionWidth = Mathf.Max(108, Mathf.CeilToInt(primaryCaption.preferredWidth) + 28);
        int actionLeft = width - 76 - actionWidth;
        int available = actionLeft - (secondaryAction != null ? 132 : 20);
        int stateX = Mathf.Min(available - 116, Mathf.RoundToInt(width * .49f));
        bool hasDetail = !string.IsNullOrEmpty(detail.text);
        bool compact = !hasDetail || stateX < 316;
        int textWidth = Mathf.Max(1, (compact ? available : stateX) - 40);
        UILayout.SetSourceRect(title.rectTransform, 24, 18, textWidth, 26);
        UILayout.SetSourceRect(summary.rectTransform, 24, 49, textWidth, 24);
        detail.gameObject.SetActive(!compact);
        summary.text = compact && hasDetail ? detail.text + "  ·  " + subtitle : subtitle;
        summary
            .GetComponent<HelpTooltipView>()
            .Configure(
                summary.preferredWidth > textWidth ? summary.text : null,
                captionFont: summary.font
            );
        UILayout.SetSourceRect(detail.rectTransform, stateX, 30, 134, 32);
        UILayout.SetSourceRect((RectTransform)extra.transform, width - 64, 20, 48, 44);
        UILayout.SetSourceRect((RectTransform)primary.transform, actionLeft, 24, actionWidth, 44);
        UILayout.SetSourceRect((RectTransform)secondary.transform, actionLeft - 124, 24, 112, 44);
    }

    /// <summary>
    /// Invokes the current primary action.
    /// </summary>
    private void InvokePrimary() => primaryAction?.Invoke();

    /// <summary>
    /// Invokes the current secondary action.
    /// </summary>
    private void InvokeSecondary() => secondaryAction?.Invoke();

    /// <summary>
    /// Invokes the action beside the working folder or distribution link.
    /// </summary>
    private void InvokeExtra() => extraAction?.Invoke();

    /// <summary>
    /// Releases the row's owned subscriptions.
    /// </summary>
    private void OnDestroy()
    {
        if (!bound)
            return;
        primary.onClick.RemoveListener(InvokePrimary);
        secondary.onClick.RemoveListener(InvokeSecondary);
        extra.onClick.RemoveListener(InvokeExtra);
    }
}
