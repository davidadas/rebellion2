using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Resizes a top-left anchored panel from its bottom-right corner within its desktop.
/// </summary>
public sealed class UIResizeHandle
    : MonoBehaviour,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler,
        IPointerEnterHandler,
        IPointerExitHandler
{
    [SerializeField]
    private RectTransform target;

    [SerializeField]
    private Vector2 minimumSize;
    private Vector2 pointerStart;
    private Vector2 sizeStart;
    private bool dragging;
    private bool hovered;
    private Texture2D resizeCursor;

    public event Action<Vector2> SizeChanged;

    /// <summary>
    /// Associates the handle with its panel and smallest usable dimensions.
    /// </summary>
    /// <param name="panel">The top-left anchored panel.</param>
    /// <param name="minimum">The minimum width and height in desktop units.</param>
    public void Configure(RectTransform panel, Vector2 minimum)
    {
        target = panel ?? throw new ArgumentNullException(nameof(panel));
        minimumSize = Vector2.Max(Vector2.one, minimum);
    }

    /// <summary>
    /// Captures the initial panel size and pointer for a left-button resize.
    /// </summary>
    /// <param name="eventData">The initiating pointer event.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        dragging =
            target != null
            && eventData.button == PointerEventData.InputButton.Left
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                (RectTransform)target.parent,
                eventData.pressPosition,
                eventData.pressEventCamera,
                out pointerStart
            );
        if (!dragging)
            return;
        sizeStart = target.rect.size;
        eventData.eligibleForClick = false;
        ShowResizeCursor();
    }

    /// <summary>
    /// Fits the requested size between the usable minimum and the remaining desktop space.
    /// </summary>
    /// <param name="eventData">The current pointer position.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (!dragging || eventData.button != PointerEventData.InputButton.Left || target == null)
            return;
        RectTransform desktop = (RectTransform)target.parent;
        if (
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                desktop,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 pointer
            )
        )
            return;
        Vector2 delta = pointer - pointerStart;
        Vector2 requested = sizeStart + new Vector2(delta.x, -delta.y);
        Vector2 maximum = Vector2.Max(
            Vector2.one,
            desktop.rect.size - new Vector2(target.anchoredPosition.x, -target.anchoredPosition.y)
        );
        Vector2 minimum = Vector2.Min(minimumSize, maximum);
        Vector2 size = new(
            Mathf.Clamp(requested.x, minimum.x, maximum.x),
            Mathf.Clamp(requested.y, minimum.y, maximum.y)
        );
        if (target.sizeDelta == size)
            return;
        target.sizeDelta = size;
        SizeChanged?.Invoke(size);
    }

    /// <summary>
    /// Ends the active resize and restores the pointer when outside the handle.
    /// </summary>
    /// <param name="eventData">The released pointer.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        dragging = false;
        if (!hovered)
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    }

    /// <summary>
    /// Shows the diagonal resize cursor over the corner grip.
    /// </summary>
    /// <param name="eventData">The entering pointer.</param>
    public void OnPointerEnter(PointerEventData eventData)
    {
        hovered = true;
        ShowResizeCursor();
    }

    /// <summary>
    /// Restores the normal cursor after leaving an idle handle.
    /// </summary>
    /// <param name="eventData">The departing pointer.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        hovered = false;
        if (!dragging)
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    }

    /// <summary>
    /// Releases drag and cursor ownership when the panel is hidden.
    /// </summary>
    private void OnDisable()
    {
        if (hovered || dragging)
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        hovered = dragging = false;
    }

    /// <summary>
    /// Releases the cursor texture owned by the handle.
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
    /// Draws a small outlined diagonal arrow for the platform cursor.
    /// </summary>
    private void ShowResizeCursor()
    {
        if (resizeCursor == null)
        {
            const int size = 32;
            bool[] shape = new bool[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                shape[y * size + x] =
                    x >= 6 && x <= 25 && Mathf.Abs(x + y - 31) <= 1
                    || x >= 5 && x <= 13 && y >= 24 && y <= 26
                    || x >= 5 && x <= 7 && y >= 18 && y <= 26
                    || x >= 18 && x <= 26 && y >= 5 && y <= 7
                    || x >= 24 && x <= 26 && y >= 5 && y <= 13;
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
                name = "Diagonal resize cursor",
                filterMode = FilterMode.Point,
            };
            resizeCursor.SetPixels32(pixels);
            resizeCursor.Apply();
        }
        Cursor.SetCursor(resizeCursor, new Vector2(15, 15), CursorMode.Auto);
    }
}
