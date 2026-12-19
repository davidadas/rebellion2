using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Applies authored layout and draw order to a generated interface control.
/// </summary>
[ExecuteAlways]
public sealed class InterfaceLayerBinding : MonoBehaviour
{
    [SerializeField]
    private string id;

    [SerializeField]
    private int defaultOrder;

    // Templates are cloned after their owning window has received its theme.
    [SerializeField, HideInInspector]
    private bool hasPlacement;

    [SerializeField, HideInInspector]
    private RectInt placement;

    private bool subscribed;
    private bool previewDragging;
    private bool appliedBounds;
    private Vector2 previousPosition;
    private Vector2 previousSize;
    private Vector2 placedPosition;
    private Vector2 placedSize;

    public string ID => id;
    public int DefaultOrder => defaultOrder;
    public int? AppliedOrder { get; private set; }

    /// <summary>
    /// Captures a stable control identity and its authored position relative to its siblings.
    /// </summary>
    /// <param name="elementID">The generated identity shared by the editor and game.</param>
    public void Configure(string elementID)
    {
        id = elementID;
        defaultOrder = transform.GetSiblingIndex();
    }

    /// <summary>
    /// Applies inherited placement when an instance of a pooled template becomes visible.
    /// </summary>
    private void OnEnable()
    {
        if (hasPlacement)
            ApplyBounds();
    }

    /// <summary>
    /// Releases the canvas listener and restores the underlying layout for recycling.
    /// </summary>
    private void OnDisable() => ReleaseBounds();

    /// <summary>
    /// Restores the responsive placement supplied by the owning window.
    /// </summary>
    private void ReleaseBounds()
    {
        if (subscribed)
        {
            Canvas.willRenderCanvases -= EnforceBounds;
            subscribed = false;
        }
        if (!appliedBounds)
            return;
        var rect = (RectTransform)transform;
        rect.anchoredPosition = ReadSource(rect.anchoredPosition, placedPosition, previousPosition);
        SetSize(rect, ReadSource(rect.sizeDelta, placedSize, previousSize));
        appliedBounds = false;
    }

    /// <summary>
    /// Sets or clears an override, including on templates that will be instantiated later.
    /// </summary>
    /// <param name="layout">Optional offsets and dimensions in source coordinates.</param>
    private void SetBounds(SourcePointLayout layout)
    {
        hasPlacement = layout != null;
        if (hasPlacement)
        {
            placement = new RectInt(layout.X, layout.Y, layout.Width ?? 0, layout.Height ?? 0);
            if (isActiveAndEnabled)
                ApplyBounds();
        }
        else
            ReleaseBounds();
    }

    /// <summary>
    /// Captures the current rectangle and applies placement after Unity lays out the canvas.
    /// </summary>
    private void ApplyBounds()
    {
        if (!appliedBounds)
        {
            var rect = (RectTransform)transform;
            previousPosition = rect.anchoredPosition;
            previousSize = rect.sizeDelta;
            appliedBounds = true;
        }
        if (!subscribed)
        {
            // Layout groups finish before the authored overrides are applied.
            _ = UnityEngine.UI.CanvasUpdateRegistry.instance;
            Canvas.willRenderCanvases += EnforceBounds;
            subscribed = true;
        }
        EnforceBounds();
    }

    /// <summary>
    /// Allows an editor drag to show a tentative rectangle before the authored edit is committed.
    /// </summary>
    /// <param name="dragging">Whether the preview currently owns the transform.</param>
    public void SetPreviewDragging(bool dragging) => previewDragging = dragging;

    /// <summary>
    /// Applies offsets relative to the control?s current layout and preserves its anchors.
    /// </summary>
    private void EnforceBounds()
    {
        if (previewDragging)
            return;
        RectTransform rect = (RectTransform)transform;
        previousPosition = ReadSource(rect.anchoredPosition, placedPosition, previousPosition);
        previousSize = ReadSource(rect.sizeDelta, placedSize, previousSize);
        Vector2 stretch = rect.rect.size - rect.sizeDelta;
        Vector2 size = new(
            placement.width > 0 ? placement.width - stretch.x : previousSize.x,
            placement.height > 0 ? placement.height - stretch.y : previousSize.y
        );
        Vector2 position =
            previousPosition
            + new Vector2(placement.x, -placement.y)
            + Vector2.Scale(size - previousSize, new Vector2(rect.pivot.x, rect.pivot.y - 1));
        SetSize(rect, size);
        if (rect.anchoredPosition != position)
            rect.anchoredPosition = position;
        placedPosition = rect.anchoredPosition;
        placedSize = rect.sizeDelta;
    }

    /// <summary>
    /// Resizes an authored control and lets a scroll area fit its viewport and scrollbar.
    /// </summary>
    /// <param name="rect">The control being resized.</param>
    /// <param name="size">The new size relative to its anchors.</param>
    private static void SetSize(RectTransform rect, Vector2 size)
    {
        if (rect.sizeDelta == size)
            return;
        if (rect.TryGetComponent(out ScrollAreaView scroll))
            scroll.FitSourceContents(Vector2Int.RoundToInt(rect.rect.size + size - rect.sizeDelta));
        rect.sizeDelta = size;
    }

    /// <summary>
    /// Retains each axis driven by the parent layout, including rows recycled while scrolling.
    /// </summary>
    /// <param name="current">The current position or size.</param>
    /// <param name="lastPlaced">The value last written by the override.</param>
    /// <param name="source">The last value from the underlying layout.</param>
    /// <returns>The current underlying layout on each axis.</returns>
    private static Vector2 ReadSource(Vector2 current, Vector2 lastPlaced, Vector2 source) =>
        new(
            current.x == lastPlaced.x ? source.x : current.x,
            current.y == lastPlaced.y ? source.y : current.y
        );

    /// <summary>
    /// Orders the supplied surface's controls, keeping masks, layout groups and parents intact.
    /// </summary>
    /// <param name="root">The scene subtree or instantiated window to apply.</param>
    /// <param name="shared">Pack-wide overrides in authored order.</param>
    /// <param name="faction">Faction overrides, which take precedence for the same control.</param>
    /// <param name="restoreDefaults">Whether the preview is reusing a surface with previous overrides.</param>
    public static void Apply(
        GameObject root,
        IReadOnlyList<InterfaceLayer> shared,
        IReadOnlyList<InterfaceLayer> faction = null,
        bool restoreDefaults = false
    )
    {
        if (!restoreDefaults && shared is not { Count: > 0 } && faction is not { Count: > 0 })
            return;
        Dictionary<string, int> overrides = new(StringComparer.Ordinal);
        Dictionary<string, SourcePointLayout> placements = new(StringComparer.Ordinal);
        foreach (
            InterfaceLayer entry in (shared ?? Array.Empty<InterfaceLayer>()).Concat(
                faction ?? Array.Empty<InterfaceLayer>()
            )
        )
        {
            if (string.IsNullOrEmpty(entry?.ID))
                continue;
            if (entry.Order is int order)
                overrides[entry.ID] = order;
            if (entry.PositionOffset != null)
                placements[entry.ID] = entry.PositionOffset;
        }

        var groups = new HashSet<Transform>();
        foreach (
            InterfaceLayerBinding binding in root.GetComponentsInChildren<InterfaceLayerBinding>(
                true
            )
        )
        {
            placements.TryGetValue(binding.ID, out SourcePointLayout layout);
            if (layout != null || binding.hasPlacement)
                binding.SetBounds(layout);
            int? next = overrides.TryGetValue(binding.ID, out int order) ? order : null;
            if (next == null && binding.AppliedOrder == null)
                continue;
            binding.AppliedOrder = next;
            if (binding.transform.parent != null)
                groups.Add(binding.transform.parent);
        }
        foreach (Transform parent in groups)
        {
            Transform[] desired = parent.Cast<Transform>().ToArray();
            var slots = desired
                .Select(
                    (child, index) =>
                        (Index: index, Binding: child.GetComponent<InterfaceLayerBinding>())
                )
                .Where(slot => slot.Binding != null)
                .ToArray();
            InterfaceLayerBinding[] ordered = slots
                .Select(slot => slot.Binding)
                .OrderBy(binding => binding.AppliedOrder ?? binding.DefaultOrder)
                .ThenBy(binding => binding.AppliedOrder.HasValue)
                .ThenBy(binding => binding.DefaultOrder)
                .ToArray();
            for (int index = 0; index < slots.Length; index++)
                desired[slots[index].Index] = ordered[index].transform;
            for (int index = 0; index < desired.Length; index++)
                if (desired[index].GetSiblingIndex() != index)
                    desired[index].SetSiblingIndex(index);
        }
    }
}
