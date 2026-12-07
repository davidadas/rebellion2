using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents an inspector command or a palette category heading.
/// </summary>
public sealed class ContentEventEditorRow : MonoBehaviour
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
    private TextMeshProUGUI detail;

    [SerializeField]
    private ContentEditorColorBinding fill;

    /// <summary>
    /// Binds one heading or command in a scrolling pane.
    /// </summary>
    /// <param name="heading">The row caption.</param>
    /// <param name="description">An optional description.</param>
    /// <param name="height">The preferred row height.</param>
    /// <param name="onSelect">The callback for clicking the row, when applicable.</param>
    /// <param name="command">The optional command button.</param>
    internal void Bind(
        string heading,
        string description,
        float height,
        Action onSelect,
        (string Caption, Action Invoke) command
    )
    {
        title.text = heading;
        detail.text = description;
        bool hasDetail = !string.IsNullOrWhiteSpace(description);
        detail.gameObject.SetActive(hasDetail);
        layout.minHeight = layout.preferredHeight = height;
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
        title.rectTransform.offsetMax = new Vector2(right, -2);
        detail.rectTransform.offsetMax = new Vector2(right, detail.rectTransform.offsetMax.y);
    }
}
