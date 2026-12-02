using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Reports horizontal divider drags relative to an authored container.
/// </summary>
public sealed class SplitterView
    : MonoBehaviour,
        IDragHandler,
        IPointerEnterHandler,
        IPointerExitHandler,
        IBeginDragHandler,
        IEndDragHandler
{
    [SerializeField]
    private RectTransform container;
    private Texture2D resizeCursor;
    private bool hovered;
    private bool dragging;

    public event Action<float> PositionChanged;
    public event Action DragCompleted;

    /// <summary>
    /// Selects the container used to normalize subsequent divider gestures.
    /// </summary>
    /// <param name="dragContainer">The authored container being divided.</param>
    public void Configure(RectTransform dragContainer) =>
        container = dragContainer ?? throw new ArgumentNullException(nameof(dragContainer));

    /// <summary>
    /// Shows horizontal resize feedback while the pointer is over the divider.
    /// </summary>
    /// <param name="eventData">The entering pointer.</param>
    public void OnPointerEnter(PointerEventData eventData)
    {
        hovered = true;
        ShowResizeCursor();
    }

    /// <summary>
    /// Restores the normal pointer after leaving a divider that is not being dragged.
    /// </summary>
    /// <param name="eventData">The leaving pointer.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        hovered = false;
        if (!dragging)
            AppBootstrap.RestoreDefaultCursor();
    }

    /// <summary>
    /// Retains resize feedback for the duration of a left-button drag.
    /// </summary>
    /// <param name="eventData">The initiating pointer.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;
        dragging = true;
        ShowResizeCursor();
    }

    /// <summary>
    /// Releases resize feedback after a drag leaves the divider.
    /// </summary>
    /// <param name="eventData">The released pointer.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        if (dragging)
            DragCompleted?.Invoke();
        dragging = false;
        if (!hovered)
            AppBootstrap.RestoreDefaultCursor();
    }

    /// <summary>
    /// Restores the application pointer when an active divider is hidden.
    /// </summary>
    private void OnDisable()
    {
        if (hovered || dragging)
            AppBootstrap.RestoreDefaultCursor();
        hovered = dragging = false;
    }

    /// <summary>
    /// Releases the cursor texture owned by this divider.
    /// </summary>
    private void OnDestroy()
    {
        if (resizeCursor == null)
            return;
        if (Application.isPlaying)
            Destroy(resizeCursor);
        else
            DestroyImmediate(resizeCursor);
    }

    /// <summary>
    /// Creates a high-contrast double arrow once and uses Unity's platform cursor support.
    /// </summary>
    private void ShowResizeCursor()
    {
        if (resizeCursor == null)
        {
            const int size = 24;
            bool[] shape = new bool[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                shape[y * size + x] =
                    x >= 4 && x <= 19 && Mathf.Abs(y - 11) <= 1
                    || x >= 2 && x <= 7 && Mathf.Abs(y - 11) <= x - 2
                    || x >= 16 && x <= 21 && Mathf.Abs(y - 11) <= 21 - x;
            Color32[] pixels = new Color32[shape.Length];
            for (int y = 1; y < size - 1; y++)
            for (int x = 1; x < size - 1; x++)
            {
                if (shape[y * size + x])
                    pixels[y * size + x] = Color.white;
                else
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (shape[(y + dy) * size + x + dx])
                            pixels[y * size + x] = Color.black;
            }
            resizeCursor = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Horizontal resize cursor",
                filterMode = FilterMode.Point,
            };
            resizeCursor.SetPixels32(pixels);
            resizeCursor.Apply();
        }
        Cursor.SetCursor(resizeCursor, new Vector2(11, 11), CursorMode.Auto);
    }

    /// <summary>
    /// Reports the pointer position without owning the target panes or their size limits.
    /// </summary>
    /// <param name="eventData">The divider drag.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;
        RectTransform parent = container;
        if (parent == null || parent.rect.width <= 0)
            return;
        if (
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parent,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 point
            )
        )
            PositionChanged?.Invoke((point.x - parent.rect.xMin) / parent.rect.width);
    }
}
