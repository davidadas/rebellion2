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

    [Flags]
    private enum Fields
    {
        None = 0,
        X = 1,
        Y = 2,
        Width = 4,
        Height = 8,
    }

    // Unity copies these with a live template, including the layout to restore on its clone.
    [SerializeField, HideInInspector]
    private Fields fields;

    [SerializeField, HideInInspector]
    private RectInt placement;

    [SerializeField, HideInInspector]
    private bool placed;

    [SerializeField, HideInInspector]
    private Vector2 sourcePosition;

    [SerializeField, HideInInspector]
    private Vector2 sourceSize;

    private static readonly Dictionary<RectTransform, InterfaceLayerBinding> _active = new();
    private bool previewDragging;

    public string ID => id;
    public int DefaultOrder => defaultOrder;
    public int? AppliedOrder { get; private set; }

    /// <summary>
    /// Gets whether the effective layer overrides any part of the control's source rectangle.
    /// </summary>
    public bool HasAppliedBounds => fields != Fields.None;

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
    private void OnEnable() => ApplyPlacement();

    /// <summary>
    /// Captures the window layout and keeps authored axes in place while the control is visible.
    /// </summary>
    private void ApplyPlacement()
    {
        if (fields == Fields.None)
            return;
        var rect = (RectTransform)transform;
        if (!placed)
        {
            sourcePosition = rect.anchoredPosition;
            sourceSize = rect.sizeDelta;
            placed = true;
        }
        _active.Add(rect, this);
        // Apply authored bounds after layout groups have positioned their children.
        _ = UnityEngine.UI.CanvasUpdateRegistry.instance;
        Canvas.willRenderCanvases += ApplyBounds;
        ApplyBounds();
    }

    /// <summary>
    /// Returns edited axes to the layout owner when a control is recycled or reset.
    /// </summary>
    private void OnDisable() => ReleasePlacement();

    /// <summary>
    /// Releases a placement without changing any unedited axes.
    /// </summary>
    private void ReleasePlacement()
    {
        if (!placed)
            return;
        var rect = (RectTransform)transform;
        _active.Remove(rect);
        Canvas.willRenderCanvases -= ApplyBounds;
        var size = rect.sizeDelta;
        if ((fields & Fields.Width) != 0)
            size.x = sourceSize.x;
        if ((fields & Fields.Height) != 0)
            size.y = sourceSize.y;
        SetSize(rect, size);
        var position = rect.anchoredPosition;
        if ((fields & Fields.X) != 0)
            position.x = sourcePosition.x;
        if ((fields & Fields.Y) != 0)
            position.y = sourcePosition.y;
        rect.anchoredPosition = position;
        placed = false;
        if (rect.drivenByObject != null && rect.parent is RectTransform parent)
            UnityEngine.UI.LayoutRebuilder.MarkLayoutForRebuild(parent);
    }

    /// <summary>
    /// Records the window's newly assigned bounds so removing an override restores its latest layout.
    /// </summary>
    /// <param name="rect">The control just positioned by the layout owner.</param>
    /// <param name="resized">Whether the owner also assigned the size.</param>
    internal static void RecordSourceLayout(RectTransform rect, bool resized = true)
    {
        if (
            _active.Count == 0
            || !_active.TryGetValue(rect, out var binding)
            || binding.previewDragging
        )
            return;
        binding.sourcePosition = rect.anchoredPosition;
        if (resized)
            binding.sourceSize = rect.sizeDelta;
    }

    /// <summary>
    /// Sets authored fields independently, leaving the other axes under the window's control.
    /// </summary>
    /// <param name="layout">The effective shared and faction settings for the control.</param>
    private void SetBounds(InterfaceLayer layout)
    {
        Fields next = Fields.None;
        if (layout?.X.HasValue == true)
            next |= Fields.X;
        if (layout?.Y.HasValue == true)
            next |= Fields.Y;
        if (layout?.Width > 0)
            next |= Fields.Width;
        if (layout?.Height > 0)
            next |= Fields.Height;
        RectInt bounds = new(
            layout?.X ?? 0,
            layout?.Y ?? 0,
            layout?.Width ?? 0,
            layout?.Height ?? 0
        );
        if (fields == next && placement == bounds)
        {
            if (placed)
                ApplyBounds();
            return;
        }
        ReleasePlacement();
        fields = next;
        placement = bounds;
        if (isActiveAndEnabled)
            ApplyPlacement();
    }

    /// <summary>
    /// Allows the editor to draw a tentative rectangle until a placement gesture is committed.
    /// </summary>
    /// <param name="dragging">Whether the preview currently owns the transform.</param>
    public void SetPreviewDragging(bool dragging) => previewDragging = dragging;

    /// <summary>
    /// Measures a control in parent coordinates, including the placement a hidden control will use on activation.
    /// </summary>
    /// <returns>The effective parent-local rectangle in source pixels.</returns>
    public RectInt GetLayoutRect()
    {
        var rect = (RectTransform)transform;
        RectInt bounds = new(
            Vector2Int.RoundToInt(GetTopLeft(rect)),
            Vector2Int.RoundToInt(rect.rect.size)
        );
        if (!isActiveAndEnabled)
        {
            // Hidden controls apply their inherited placement the next time the pane opens.
            if ((fields & Fields.X) != 0)
                bounds.x = placement.x;
            if ((fields & Fields.Y) != 0)
                bounds.y = placement.y;
            if ((fields & Fields.Width) != 0)
                bounds.width = placement.width;
            if ((fields & Fields.Height) != 0)
                bounds.height = placement.height;
        }
        return bounds;
    }

    /// <summary>
    /// Returns the unrounded top-left corner in the parent's source coordinates.
    /// </summary>
    /// <param name="rect">The control to measure.</param>
    /// <returns>The distance from the parent's top-left corner in source pixels.</returns>
    private static Vector2 GetTopLeft(RectTransform rect)
    {
        Vector2 parentSize = rect.parent is RectTransform parent ? parent.rect.size : Vector2.zero;
        return new Vector2(
            parentSize.x * rect.anchorMin.x
                + rect.anchoredPosition.x
                - rect.pivot.x * rect.sizeDelta.x,
            parentSize.y * (1 - rect.anchorMax.y)
                - rect.anchoredPosition.y
                - (1 - rect.pivot.y) * rect.sizeDelta.y
        );
    }

    /// <summary>
    /// Applies explicit sizes and parent-local coordinates after the owning window has laid out its controls.
    /// </summary>
    private void ApplyBounds()
    {
        if (previewDragging)
            return;
        var rect = (RectTransform)transform;
        Vector2 size = rect.sizeDelta;
        Vector2 stretch = rect.rect.size - size;
        if ((fields & Fields.Width) != 0)
            size.x = placement.width - stretch.x;
        if ((fields & Fields.Height) != 0)
            size.y = placement.height - stretch.y;
        SetSize(rect, size);
        Vector2 topLeft = GetTopLeft(rect);
        Vector2 position = rect.anchoredPosition;
        if ((fields & Fields.X) != 0)
            position.x += placement.x - topLeft.x;
        if ((fields & Fields.Y) != 0)
            position.y -= placement.y - topLeft.y;
        if (position != rect.anchoredPosition)
            rect.anchoredPosition = position;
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
        Vector2 delta = size - rect.sizeDelta;
        rect.sizeDelta = size;
        rect.anchoredPosition += new Vector2(delta.x * rect.pivot.x, delta.y * (rect.pivot.y - 1f));
    }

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
        Dictionary<string, InterfaceLayer> overrides = new(StringComparer.Ordinal);
        foreach (
            InterfaceLayer entry in (shared ?? Array.Empty<InterfaceLayer>()).Concat(
                faction ?? Array.Empty<InterfaceLayer>()
            )
        )
        {
            if (string.IsNullOrEmpty(entry?.ID))
                continue;
            if (!overrides.TryGetValue(entry.ID, out InterfaceLayer previous))
                overrides.Add(entry.ID, entry);
            else
                overrides[entry.ID] = new InterfaceLayer
                {
                    ID = entry.ID,
                    Order = entry.Order ?? previous.Order,
                    X = entry.X ?? previous.X,
                    Y = entry.Y ?? previous.Y,
                    Width = entry.Width is > 0 ? entry.Width : previous.Width,
                    Height = entry.Height is > 0 ? entry.Height : previous.Height,
                };
        }

        var groups = new HashSet<Transform>();
        foreach (
            InterfaceLayerBinding binding in root.GetComponentsInChildren<InterfaceLayerBinding>(
                true
            )
        )
        {
            overrides.TryGetValue(binding.ID, out InterfaceLayer layout);
            if (layout != null || binding.fields != Fields.None)
                binding.SetBounds(layout);
            int? next = layout?.Order;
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
