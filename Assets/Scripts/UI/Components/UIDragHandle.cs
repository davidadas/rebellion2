using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Drags a parent panel authored with top-left anchors, keeping it inside its desktop.
/// </summary>
public sealed class UIDragHandle
    : MonoBehaviour,
        IBeginDragHandler,
        IDragHandler,
        IPointerClickHandler
{
    private Vector2 pointerStart;
    private Vector2 panelStart;
    private bool dragging;

    /// <summary>
    /// Occurs when the handle receives a left click without a drag.
    /// </summary>
    public event Action<PointerEventData> Clicked;

    /// <summary>
    /// Forwards clicks with their platform-provided click count.
    /// </summary>
    /// <param name="eventData">The completed pointer click.</param>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && eventData.eligibleForClick)
            Clicked?.Invoke(eventData);
    }

    /// <summary>
    /// Captures the initial pointer and parent-panel position for a left-button drag.
    /// </summary>
    /// <param name="eventData">The initial pointer event.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        RectTransform panel = (RectTransform)transform.parent;
        dragging =
            eventData.button == PointerEventData.InputButton.Left
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                (RectTransform)panel.parent,
                eventData.position,
                eventData.pressEventCamera,
                out pointerStart
            );
        panelStart = panel.anchoredPosition;
        if (dragging)
            eventData.eligibleForClick = false;
    }

    /// <summary>
    /// Moves the panel with the pointer and clamps it to its desktop.
    /// </summary>
    /// <param name="eventData">The current pointer event.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (!dragging || eventData.button != PointerEventData.InputButton.Left)
            return;
        RectTransform panel = (RectTransform)transform.parent;
        RectTransform desktop = (RectTransform)panel.parent;
        if (
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                desktop,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 pointer
            )
        )
            return;
        Vector2 position = panelStart + pointer - pointerStart;
        position.x = Mathf.Clamp(
            position.x,
            0,
            Mathf.Max(0, desktop.rect.width - panel.rect.width)
        );
        position.y = Mathf.Clamp(
            position.y,
            -Mathf.Max(0, desktop.rect.height - panel.rect.height),
            0
        );
        panel.anchoredPosition = position;
    }
}
