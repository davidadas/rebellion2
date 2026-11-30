using System;
using System.Collections.Generic;
using Rebellion.Game.ShipComponents;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Edits complete yaw and elevation ranges on the selected hardpoint.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
internal sealed class ContentEditorFiringArc
    : MaskableGraphic,
        IPointerDownHandler,
        IPointerUpHandler,
        IDragHandler
{
    private static readonly Color32 _fire = new(70, 196, 210, 136);
    private static readonly Color32 _block = new(229, 102, 119, 164);
    private static readonly Color32 _grid = new(143, 156, 175, 62);
    private static readonly Color32 _axis = new(143, 156, 175, 132);
    private static readonly Color32 _selected = new(255, 207, 110, 255);

    [SerializeField]
    private TMP_Text readout;

    [SerializeField]
    private Button addFire;

    [SerializeField]
    private Button addBlock;

    [SerializeField]
    private Button remove;

    [SerializeField]
    private Button reset;

    [SerializeField]
    private Button combatMap;

    private IReadOnlyList<FiringArcSector> arcs = Array.Empty<FiringArcSector>();
    private Action<IReadOnlyList<FiringArcSector>> submit;
    private Action<FiringArcSector> showArc;
    private Action fitCombatMap;
    private bool authored;
    private int selected;
    private int pointer;
    private bool pointerHeld;
    private bool blockDrag;
    private Vector2 start;
    private int editingIndex;
    private Rect original;
    private Vector2Int edge;
    private List<FiringArcSector> draft;

    private IReadOnlyList<FiringArcSector> VisibleArcs => draft ?? arcs;

    /// <summary>
    /// Connects the arc actions in the inspector.
    /// </summary>
    protected override void Awake()
    {
        base.Awake();
        addFire?.onClick.AddListener(() => AddArc(FiringArcMode.Fire));
        addBlock?.onClick.AddListener(() => AddArc(FiringArcMode.Blocked));
        remove?.onClick.AddListener(RemoveSelected);
        reset?.onClick.AddListener(() => submit?.Invoke(null));
        combatMap?.onClick.AddListener(() => fitCombatMap?.Invoke());
    }

    /// <summary>
    /// Drops a draft when the inspector closes or switches to another hardpoint.
    /// </summary>
    protected override void OnDisable()
    {
        pointerHeld = false;
        draft = null;
        base.OnDisable();
    }

    /// <summary>
    /// Displays the selected mount's editable angular ranges.
    /// </summary>
    /// <param name="mount">The selected weapon mount.</param>
    /// <param name="newMount">Whether the inspector selected a different mount.</param>
    /// <param name="apply">The receiver for a completed edit.</param>
    /// <param name="preview">The receiver for the highlighted range on the model.</param>
    /// <param name="fitMap">The action that frames the combat map.</param>
    internal void Bind(
        Hardpoint mount,
        bool newMount,
        Action<IReadOnlyList<FiringArcSector>> apply,
        Action<FiringArcSector> preview,
        Action fitMap = null
    )
    {
        authored = mount.FiringArc?.Count > 0;
        arcs = GetCoverage(mount);
        submit = apply;
        showArc = preview;
        fitCombatMap = fitMap;
        pointerHeld = false;
        draft = null;
        if (newMount || selected >= arcs.Count)
            selected = 0;
        RefreshChart();
    }

    /// <summary>
    /// Shares the selected arc with the model handles and the same undoable commit.
    /// </summary>
    /// <param name="coverage">The edited region, or null to restore the selected arc.</param>
    /// <param name="complete">Whether the handle gesture is complete.</param>
    internal void EditFromModel(FiringArcSector coverage, bool complete)
    {
        if ((uint)selected >= (uint)arcs.Count)
            return;
        draft = coverage == null ? null : new List<FiringArcSector>(arcs);
        if (draft != null)
        {
            draft[selected] = coverage;
            if (complete)
            {
                List<FiringArcSector> edited = draft;
                draft = null;
                submit?.Invoke(edited);
            }
        }
        RefreshChart();
    }

    /// <summary>
    /// Reads explicit coverage or derives the stock battery's visible range.
    /// </summary>
    /// <param name="mount">The selected weapon mount.</param>
    /// <returns>The regions to draw on the chart.</returns>
    private static IReadOnlyList<FiringArcSector> GetCoverage(Hardpoint mount)
    {
        if (mount.FiringArc?.Count > 0)
            return mount.FiringArc;
        bool independent = mount.Weapon?.FiresIndependently == true;
        float width =
            independent && float.IsFinite(mount.FiringArcDegrees) && mount.FiringArcDegrees > 0
                ? Mathf.Min(mount.FiringArcDegrees, 360)
                : 90;
        float center = independent ? 0 : (int)mount.BatteryArc * 90 - mount.FacingDegrees;
        return new[]
        {
            new FiringArcSector { StartDegrees = center - width / 2, SweepDegrees = width },
        };
    }

    /// <summary>
    /// Hits a range or its resize edges in the bearing and elevation chart.
    /// </summary>
    /// <param name="eventData">The pointer beginning the gesture.</param>
    public void OnPointerDown(PointerEventData eventData)
    {
        if (
            pointerHeld
            || eventData.button == PointerEventData.InputButton.Middle
            || !TryAngles(eventData, out start)
        )
            return;

        pointerHeld = true;
        pointer = eventData.pointerId;
        blockDrag = eventData.button == PointerEventData.InputButton.Right;
        editingIndex = blockDrag ? -1 : FindAt(start, cycle: false);
        edge = Vector2Int.zero;
        if (editingIndex >= 0)
        {
            original = BoundsNear(arcs[editingIndex], start.x);
            Rect plot = rectTransform.rect;
            edge = new Vector2Int(
                PickEdge(start.x, original.xMin, original.xMax, 2500 / Mathf.Max(1, plot.width)),
                PickEdge(start.y, original.yMin, original.yMax, 1250 / Mathf.Max(1, plot.height))
            );
        }
    }

    /// <summary>
    /// Previews a drawn range, a translated range, or adjusted edges.
    /// </summary>
    /// <param name="eventData">The pointer dragging across the chart.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (
            !pointerHeld
            || pointer != eventData.pointerId
            || !TryAngles(eventData, out Vector2 angles)
        )
            return;
        Rect bounds;
        FiringArcMode mode;
        selected = editingIndex < 0 ? arcs.Count : editingIndex;
        if (editingIndex < 0)
        {
            Vector2 end = new(
                Mathf.Clamp(Mathf.Round(angles.x), -180, 180),
                Mathf.Clamp(Mathf.Round(angles.y), -90, 90)
            );
            Vector2 from = new(Mathf.Round(start.x), Mathf.Round(start.y));
            bounds = Rect.MinMaxRect(
                Mathf.Min(from.x, end.x),
                Mathf.Min(from.y, end.y),
                Mathf.Max(from.x, end.x),
                Mathf.Max(from.y, end.y)
            );
            mode = blockDrag ? FiringArcMode.Blocked : FiringArcMode.Fire;
        }
        else
        {
            Vector2 delta = angles - start;
            delta = new(Mathf.Round(delta.x), Mathf.Round(delta.y));
            bounds = original;
            mode = arcs[editingIndex].Mode;
            if (edge == Vector2Int.zero)
            {
                if (bounds.width < 360)
                    bounds.x += delta.x;
                bounds.y += Mathf.Clamp(delta.y, -90 - bounds.yMin, 90 - bounds.yMax);
            }
            else
            {
                if (edge.x < 0)
                    bounds.xMin = Mathf.Clamp(
                        original.xMin + delta.x,
                        original.xMax - 360,
                        original.xMax - 1
                    );
                if (edge.x > 0)
                    bounds.xMax = Mathf.Clamp(
                        original.xMax + delta.x,
                        original.xMin + 1,
                        original.xMin + 360
                    );
                if (edge.y < 0)
                    bounds.yMin = Mathf.Clamp(original.yMin + delta.y, -90, original.yMax);
                if (edge.y > 0)
                    bounds.yMax = Mathf.Clamp(original.yMax + delta.y, original.yMin, 90);
            }
        }

        draft = null;
        if (editingIndex < 0 ? bounds.width > 0 && bounds.height > 0 : bounds != original)
        {
            FiringArcSector arc = FromBounds(bounds, mode);
            draft = new List<FiringArcSector>(arcs);
            if (editingIndex < 0)
                draft.Add(arc);
            else
            {
                FiringArcSector previous = arcs[editingIndex];
                if (bounds.xMin == original.xMin && bounds.xMax == original.xMax)
                {
                    arc.StartDegrees = previous.StartDegrees;
                    arc.SweepDegrees = previous.SweepDegrees;
                }
                if (bounds.yMin == original.yMin)
                    arc.MinElevationDegrees = previous.MinElevationDegrees;
                if (bounds.yMax == original.yMax)
                    arc.MaxElevationDegrees = previous.MaxElevationDegrees;
                draft[editingIndex] = arc;
            }
        }
        RefreshChart();
    }

    /// <summary>
    /// Commits one gesture or selects an arc without writing content.
    /// </summary>
    /// <param name="eventData">The pointer ending the gesture.</param>
    public void OnPointerUp(PointerEventData eventData)
    {
        if (!pointerHeld || pointer != eventData.pointerId)
            return;
        pointerHeld = false;
        List<FiringArcSector> edited = draft;
        draft = null;
        if (edited != null)
            submit?.Invoke(edited);
        else if (!blockDrag)
            selected = FindAt(start, cycle: !eventData.dragging);
        if (selected >= arcs.Count)
            selected = arcs.Count - 1;
        RefreshChart();
    }

    /// <summary>
    /// Inserts a small range at the selected region so it can be moved or resized.
    /// </summary>
    /// <param name="mode">Whether the new region allows or blocks fire.</param>
    private void AddArc(FiringArcMode mode)
    {
        Vector2 center =
            (uint)selected < (uint)arcs.Count ? BoundsNear(arcs[selected], 0).center : Vector2.zero;
        center.y = Mathf.Clamp(center.y, -75, 75);
        List<FiringArcSector> edited = new(arcs)
        {
            FromBounds(new Rect(center.x - 15, center.y - 15, 30, 30), mode),
        };
        selected = edited.Count - 1;
        submit?.Invoke(edited);
    }

    /// <summary>
    /// Removes the selected region or restores the stock arc when it is the last region.
    /// </summary>
    private void RemoveSelected()
    {
        if ((uint)selected >= (uint)arcs.Count)
            return;
        List<FiringArcSector> edited = new(arcs);
        edited.RemoveAt(selected);
        selected = Mathf.Max(0, Mathf.Min(selected, edited.Count - 1));
        submit?.Invoke(edited.Count == 0 ? null : edited);
    }

    /// <summary>
    /// Updates the range readout and the highlighted coverage in the ship viewer.
    /// </summary>
    private void RefreshChart()
    {
        IReadOnlyList<FiringArcSector> visible = VisibleArcs;
        FiringArcSector arc = (uint)selected < (uint)visible.Count ? visible[selected] : null;
        if (readout != null)
        {
            if (arc == null)
                readout.text = "Select an arc";
            else
            {
                Rect bounds = BoundsNear(arc, 0);
                string mode =
                    !authored && draft == null ? "Stock"
                    : arc.Mode == FiringArcMode.Fire ? "Fire"
                    : "Blocked";
                readout.text =
                    $"{mode}  ·  Turn {bounds.xMin:0.##}° to {bounds.xMax:0.##}°  ·  Elev. {bounds.yMin:0.##}° to {bounds.yMax:0.##}°";
            }
        }
        if (remove != null)
            remove.interactable = authored && arc != null;
        if (reset != null)
            reset.interactable = authored;
        if (combatMap != null)
            combatMap.interactable = arc != null && fitCombatMap != null;
        showArc?.Invoke(arc);
        SetVerticesDirty();
    }

    /// <summary>
    /// Finds a region under the pointer, cycling through overlapping regions on repeat clicks.
    /// </summary>
    /// <param name="point">The bearing and elevation being selected.</param>
    /// <param name="cycle">Whether to start behind the selected region.</param>
    /// <returns>The region's index, or minus one.</returns>
    private int FindAt(Vector2 point, bool cycle)
    {
        if (
            !cycle
            && (uint)selected < (uint)arcs.Count
            && BoundsNear(arcs[selected], point.x).Contains(point)
        )
            return selected;
        int anchor = cycle && selected >= 0 ? selected : arcs.Count;
        for (int offset = 1; offset <= arcs.Count; offset++)
        {
            int index = (anchor + arcs.Count - offset) % arcs.Count;
            Rect bounds = BoundsNear(arcs[index], point.x);
            if (bounds.Contains(point))
                return index;
        }
        return -1;
    }

    /// <summary>
    /// Returns one unwrapped copy of an arc near the pointer.
    /// </summary>
    /// <param name="arc">The arc being drawn or edited.</param>
    /// <param name="yaw">The reference bearing.</param>
    /// <returns>The angular bounds in the nearest revolution.</returns>
    private static Rect BoundsNear(FiringArcSector arc, float yaw)
    {
        float start = Mathf.Repeat(arc.StartDegrees + 180, 360) - 180;
        float sweep = Mathf.Clamp(arc.SweepDegrees, 0, 360);
        start = sweep == 360 ? -180 : start + Mathf.Round((yaw - start - sweep / 2) / 360) * 360;
        return Rect.MinMaxRect(
            start,
            arc.MinElevationDegrees,
            start + sweep,
            arc.MaxElevationDegrees
        );
    }

    /// <summary>
    /// Converts edited bounds into a single authored region.
    /// </summary>
    /// <param name="bounds">The unwrapped angles.</param>
    /// <param name="mode">The region's fire permission.</param>
    /// <returns>The new region.</returns>
    private static FiringArcSector FromBounds(Rect bounds, FiringArcMode mode) =>
        new()
        {
            StartDegrees = Mathf.Repeat(bounds.xMin, 360),
            SweepDegrees = bounds.width,
            MinElevationDegrees = bounds.yMin,
            MaxElevationDegrees = bounds.yMax,
            Mode = mode,
        };

    /// <summary>
    /// Identifies the closest resize edge within the pointer tolerance.
    /// </summary>
    /// <param name="value">The angle under the pointer.</param>
    /// <param name="low">The lower edge.</param>
    /// <param name="high">The upper edge.</param>
    /// <param name="tolerance">The hit region in degrees.</param>
    /// <returns>Minus one for the lower edge, one for the upper edge, or zero.</returns>
    private static int PickEdge(float value, float low, float high, float tolerance)
    {
        float lowDistance = Mathf.Abs(value - low);
        float highDistance = Mathf.Abs(value - high);
        return Mathf.Min(lowDistance, highDistance) > tolerance ? 0
            : lowDistance <= highDistance ? -1
            : 1;
    }

    /// <summary>
    /// Maps pointer position onto the chart's bearing and elevation axes.
    /// </summary>
    /// <param name="eventData">The pointer in screen coordinates.</param>
    /// <param name="angles">The corresponding angles.</param>
    /// <returns>Whether the chart has a usable coordinate system.</returns>
    private bool TryAngles(PointerEventData eventData, out Vector2 angles)
    {
        Rect plot = rectTransform.rect;
        angles = default;
        if (
            plot.width <= 0
            || plot.height <= 0
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rectTransform,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 local
            )
        )
            return false;
        angles = new Vector2(
            (local.x - plot.xMin) / plot.width * 360 - 180,
            (local.y - plot.yMin) / plot.height * 180 - 90
        );
        return true;
    }

    /// <summary>
    /// Draws the angular grid, every authored range, and the selection handles.
    /// </summary>
    /// <param name="mesh">The chart's UI mesh.</param>
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect plot = rectTransform.rect;
        Fill(mesh, plot, new Color32(24, 28, 36, 255));
        for (int step = 0; step <= 8; step++)
        {
            float x = plot.xMin + plot.width * step / 8;
            Fill(mesh, new Rect(x, plot.yMin, 1, plot.height), step == 4 ? _axis : _grid);
        }
        for (int step = 0; step <= 4; step++)
        {
            float y = plot.yMin + plot.height * step / 4;
            Fill(mesh, new Rect(plot.xMin, y, plot.width, 1), step == 2 ? _axis : _grid);
        }
        IReadOnlyList<FiringArcSector> visible = VisibleArcs;
        for (int index = 0; index < visible.Count && mesh.currentVertCount < 59000; index++)
            DrawArc(visible[index], highlight: false);
        if ((uint)selected < (uint)visible.Count)
            DrawArc(visible[selected], highlight: true);

        void DrawArc(FiringArcSector arc, bool highlight)
        {
            Rect bounds = BoundsNear(arc, 0);
            for (int copy = -1; copy <= 1; copy++)
            {
                float left = bounds.xMin + copy * 360;
                float right = bounds.xMax + copy * 360;
                if (right <= -180 || left >= 180)
                    continue;
                float lx = Mathf.Lerp(plot.xMin, plot.xMax, (left + 180) / 360);
                float rx = Mathf.Lerp(plot.xMin, plot.xMax, (right + 180) / 360);
                float low = Mathf.Lerp(plot.yMin, plot.yMax, (bounds.yMin + 90) / 180);
                float high = Mathf.Lerp(plot.yMin, plot.yMax, (bounds.yMax + 90) / 180);
                if (!highlight)
                {
                    Fill(
                        mesh,
                        new Rect(lx, low, rx - lx, Mathf.Max(1, high - low)),
                        arc.Mode == FiringArcMode.Fire ? _fire : _block
                    );
                    continue;
                }
                Fill(mesh, new Rect(lx, low, rx - lx, 2), _selected);
                Fill(mesh, new Rect(lx, high - 2, rx - lx, 2), _selected);
                if (left >= -180)
                    Fill(mesh, new Rect(lx, low, 2, high - low), _selected);
                if (right <= 180)
                    Fill(mesh, new Rect(rx - 2, low, 2, high - low), _selected);
                float middle = (low + high) * 0.5f;
                if (left >= -180)
                    Fill(mesh, new Rect(lx, middle - 3, 6, 6), _selected);
                if (right <= 180)
                    Fill(mesh, new Rect(rx - 6, middle - 3, 6, 6), _selected);
                float center = (lx + rx) * 0.5f;
                Fill(mesh, new Rect(center - 3, low, 6, 6), _selected);
                Fill(mesh, new Rect(center - 3, high - 6, 6, 6), _selected);
            }
        }
    }

    /// <summary>
    /// Adds a filled rectangular patch to the chart.
    /// </summary>
    /// <param name="mesh">The chart mesh.</param>
    /// <param name="bounds">The patch's local bounds.</param>
    /// <param name="color">Its display color.</param>
    private static void Fill(VertexHelper mesh, Rect bounds, Color32 color)
    {
        int offset = mesh.currentVertCount;
        mesh.AddVert(bounds.min, color, Vector2.zero);
        mesh.AddVert(new Vector2(bounds.xMin, bounds.yMax), color, Vector2.zero);
        mesh.AddVert(bounds.max, color, Vector2.zero);
        mesh.AddVert(new Vector2(bounds.xMax, bounds.yMin), color, Vector2.zero);
        mesh.AddTriangle(offset, offset + 1, offset + 2);
        mesh.AddTriangle(offset, offset + 2, offset + 3);
    }
}
