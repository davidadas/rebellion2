using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Presents an inspector command or a palette category heading.
/// </summary>
public sealed class ContentEventEditorRow : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField]
    private LayoutElement layout;

    [SerializeField]
    private Button select;

    [SerializeField]
    private Button primary;

    [SerializeField]
    private TextMeshProUGUI title;

    [SerializeField]
    private HelpTooltipView help;

    [SerializeField]
    private TextMeshProUGUI detail;

    [SerializeField]
    private ContentEditorColorBinding fill;

    [SerializeField]
    private Image accent;

    private Action<bool> hover;

    /// <summary>
    /// Binds one heading or command in a scrolling pane.
    /// </summary>
    /// <param name="heading">The row caption.</param>
    /// <param name="description">An optional description.</param>
    /// <param name="height">The preferred row height.</param>
    /// <param name="onSelect">The callback for clicking the row, when applicable.</param>
    /// <param name="command">The optional command button.</param>
    /// <param name="onHover">The callback for entering or leaving the row.</param>
    /// <param name="section">Whether the row labels a list of child blocks.</param>
    /// <param name="guidance">Optional help displayed beside the row title.</param>
    internal void Bind(
        string heading,
        string description,
        float height,
        Action onSelect,
        (string Caption, Action Invoke) command,
        Action<bool> onHover = null,
        bool section = false,
        string guidance = null
    )
    {
        title.text = heading;
        bool hasHelp = !string.IsNullOrWhiteSpace(guidance);
        if (hasHelp)
            help.Configure(guidance, captionFont: title.font);
        help.gameObject.SetActive(hasHelp);
        if (section)
            title.fontStyle |= FontStyles.Bold;
        detail.text = description;
        hover = onHover;
        bool hasDetail = !string.IsNullOrWhiteSpace(description);
        detail.gameObject.SetActive(hasDetail);
        layout.minHeight = layout.preferredHeight = height;
        select.targetGraphic.enabled = accent.enabled = !section;
        select.enabled = select.targetGraphic.raycastTarget = onSelect != null;
        if (onSelect != null)
            select.onClick.AddListener(() => onSelect());
        fill.SetRole(
            onSelect != null ? ContentEditorColorRole.Input : ContentEditorColorRole.Panel
        );
        primary.gameObject.SetActive(command.Invoke != null);
        if (command.Invoke != null)
        {
            primary.GetComponentInChildren<TMP_Text>().text = command.Caption;
            primary.onClick.AddListener(() => command.Invoke());
        }
        float right = command.Invoke == null ? -14f : -132f;
        title.rectTransform.offsetMin = new Vector2(12, hasDetail ? 22 : 2);
        title.rectTransform.offsetMax = new Vector2(hasHelp ? right - 20 : right, -2);
        detail.rectTransform.offsetMax = new Vector2(right, detail.rectTransform.offsetMax.y);
    }

    /// <summary>
    /// Reports when the pointer enters the inspector row.
    /// </summary>
    /// <param name="eventData">The entering pointer.</param>
    public void OnPointerEnter(PointerEventData eventData) => hover?.Invoke(true);

    /// <summary>
    /// Reports when the pointer leaves the inspector row.
    /// </summary>
    /// <param name="eventData">The departing pointer.</param>
    public void OnPointerExit(PointerEventData eventData) => hover?.Invoke(false);
}
