using System;
using System.Collections.Generic;
using Rebellion.Game.ShipComponents;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ArcHandle = ContentEditorHardpointMarkers.ArcHandle;

/// <summary>
/// Unwraps a full turn around the selected mount onto the model viewport for direct editing.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
internal sealed class ContentEditorFiringArcPlot : MaskableGraphic
{
    private static readonly string[] _bearingNames = { "Bow", "Starboard", "Stern", "Port" };
    private static readonly string[] _elevationNames = { "−90°", "−45°", "Level", "+45°", "+90°" };
    private static readonly Color32 _background = new(12, 21, 31, 145);
    private static readonly Color32 _grid = new(145, 165, 184, 48);
    private static readonly Color32 _limit = new(207, 222, 236, 130);
    private static readonly Color32 _pointer = new(255, 208, 111, 255);
    private static readonly Color32 _sweepHandle = new(92, 222, 248, 255);
    private static readonly Color32 _elevationHandle = new(202, 171, 255, 255);
    private static readonly ArcHandle[] _boundaries =
    {
        ArcHandle.StartBearing,
        ArcHandle.EndBearing,
        ArcHandle.MinElevation,
        ArcHandle.MaxElevation,
    };
    private TMP_Text[] bearingLabels;
    private TMP_Text[] elevationLabels;
    private TMP_Text coordinates;
    private Button lowerLimit;
    private Button upperLimit;
    private Vector2? pointerAngles;
    private ArcHandle? hoveredHandle;
    private IReadOnlyList<FiringArcSector> arcs = Array.Empty<FiringArcSector>();
    private float firstBearing;
    private float mountFacing;
    private int selection;

    /// <summary>
    /// Gets the plot bounds in viewport coordinates, leaving room for the axis labels.
    /// </summary>
    internal Rect PlotBounds
    {
        get
        {
            Vector2 size = rectTransform.rect.size;
            return Rect.MinMaxRect(
                Mathf.Min(0.2f, 57f / size.x),
                Mathf.Min(0.2f, 35f / size.y),
                1f - Mathf.Min(0.12f, 26f / size.x),
                1f - Mathf.Min(0.18f, 35f / size.y)
            );
        }
    }

    internal void InitializeLabels(TMP_Text template, Action<ArcHandle> setLimit)
    {
        if (template == null)
            return;
        bearingLabels = Array.ConvertAll(_bearingNames, text => MakeLabel(template, text, 17));
        elevationLabels = Array.ConvertAll(_elevationNames, text => MakeLabel(template, text, 16));
        lowerLimit = MakeLimitButton(
            elevationLabels[0],
            "Set lower elevation to -90 degrees",
            () => setLimit(ArcHandle.MinElevation)
        );
        upperLimit = MakeLimitButton(
            elevationLabels[^1],
            "Set upper elevation to 90 degrees",
            () => setLimit(ArcHandle.MaxElevation)
        );
        coordinates = MakeLabel(template, string.Empty, 16);
        coordinates.color = _pointer;
        coordinates.alignment = TextAlignmentOptions.MidlineRight;
        RectTransform readout = coordinates.rectTransform;
        readout.anchorMin = readout.anchorMax = readout.pivot = Vector2.one;
        readout.anchoredPosition = new Vector2(-18f, -5f);
        readout.sizeDelta = new Vector2(320f, 24f);
    }

    internal void Begin(float centerBearing)
    {
        gameObject.SetActive(true);
        CenterOn(centerBearing);
    }

    internal void CenterOn(float bearing)
    {
        firstBearing = bearing - 180f;
        TrackPointer(null);
        PositionLabels();
        SetVerticesDirty();
    }

    internal void Show(float facing, IReadOnlyList<FiringArcSector> regions, int selected)
    {
        mountFacing = facing;
        arcs = regions;
        selection = selected;
        if (lowerLimit != null)
        {
            FiringArcSector arc = (uint)selection < (uint)arcs.Count ? arcs[selection] : null;
            lowerLimit.interactable = arc?.MinElevationDegrees > -90f;
            upperLimit.interactable = arc?.MaxElevationDegrees < 90f;
        }
        SetVerticesDirty();
    }

    internal bool CanStart(Vector2 point)
    {
        Rect bounds = PlotBounds;
        Vector2 size = rectTransform.rect.size;
        return point.x >= bounds.xMin - 10f / size.x
            && point.x <= bounds.xMax + 10f / size.x
            && point.y >= bounds.yMin - 10f / size.y
            && point.y <= bounds.yMax + 10f / size.y;
    }

    internal ArcHandle? PickHandle(Vector2 point)
    {
        Vector2 size = rectTransform.rect.size;
        ArcHandle? best = null;
        float nearest = 13f * 13f;
        foreach (ArcHandle handle in _boundaries)
        {
            if (HandlePosition(handle) is not { } anchor)
                continue;
            float distance = Vector2.Scale(anchor - point, size).sqrMagnitude;
            if (distance >= nearest)
                continue;
            nearest = distance;
            best = handle;
        }
        if (best != null || (uint)selection >= (uint)arcs.Count)
            return best;

        Rect plot = PlotBounds;
        FiringArcSector arc = arcs[selection];
        float bearing = firstBearing + 360f * Mathf.InverseLerp(plot.xMin, plot.xMax, point.x);
        float fromStart = Mathf.Repeat(bearing - mountFacing - arc.StartDegrees, 360f);
        if (fromStart > arc.SweepDegrees)
            return null;

        float lower = Mathf.Abs(point.y - ElevationPosition(plot, arc.MinElevationDegrees));
        float upper = Mathf.Abs(point.y - ElevationPosition(plot, arc.MaxElevationDegrees));
        if (Mathf.Min(lower, upper) * size.y > 10f)
            return null;
        return lower < upper ? ArcHandle.MinElevation : ArcHandle.MaxElevation;
    }

    internal Vector2? HandlePosition(ArcHandle handle)
    {
        if ((uint)selection >= (uint)arcs.Count)
            return null;
        FiringArcSector arc = arcs[selection];
        Rect plot = PlotBounds;
        float start = mountFacing + arc.StartDegrees;
        float sweep = Mathf.Clamp(arc.SweepDegrees, 0f, 360f);
        float lower = ElevationPosition(plot, arc.MinElevationDegrees);
        float upper = ElevationPosition(plot, arc.MaxElevationDegrees);
        float center = sweep >= 360f ? plot.center.x : BearingPosition(plot, start + sweep / 2f);
        float midHeight = (upper + lower) / 2f;
        return handle switch
        {
            ArcHandle.StartBearing when sweep < 360f => new(
                BearingPosition(plot, start),
                midHeight
            ),
            ArcHandle.EndBearing when sweep < 360f => new(
                BearingPosition(plot, start + sweep),
                midHeight
            ),
            ArcHandle.MinElevation => new(center, lower),
            ArcHandle.MaxElevation => new(center, upper),
            _ => null,
        };
    }

    internal Vector2 ReadAngles(Vector2 point)
    {
        Rect bounds = PlotBounds;
        Vector2 size = rectTransform.rect.size;
        float x = ReadAxis(point.x, bounds.xMin, bounds.xMax, size.x);
        float y = ReadAxis(point.y, bounds.yMin, bounds.yMax, size.y);
        return new Vector2(
            ToDegrees(x, firstBearing, 360f, bounds.width * size.x),
            ToDegrees(y, -90f, 180f, bounds.height * size.y)
        );
    }

    /// <summary>
    /// Marks the exact direction under the pointer, including snapped limits.
    /// </summary>
    internal void TrackPointer(Vector2? point)
    {
        Vector2? angles = point is { } position ? ReadAngles(position) : null;
        ArcHandle? handle = point is { } cursor ? PickHandle(cursor) : null;
        if (angles == pointerAngles && handle == hoveredHandle)
            return;
        pointerAngles = angles;
        hoveredHandle = handle;
        if (coordinates != null)
            coordinates.text = angles is { } value
                ? $"Bearing {Mathf.Repeat(value.x, 360f):0.#}°  ·  Elevation {value.y:+0.#;-0.#;0}°"
                : string.Empty;
        SetVerticesDirty();
    }

    private static float ToDegrees(float fraction, float min, float span, float pixels)
    {
        float angle = min + fraction * span;
        float guide = Mathf.Round(angle / 45f) * 45f;
        return
            fraction is > 0f and < 1f
            && guide > min
            && guide < min + span
            && Mathf.Abs(guide - angle) <= 3f * span / pixels
            ? guide
            : angle;
    }

    private static float ReadAxis(float point, float min, float max, float pixels)
    {
        float snap = Mathf.Min((max - min) * 0.05f, 7f / pixels);
        if (point <= min + snap)
            return 0f;
        if (point >= max - snap)
            return 1f;
        return Mathf.InverseLerp(min, max, point);
    }

    protected override void OnRectTransformDimensionsChange()
    {
        base.OnRectTransformDimensionsChange();
        if (isActiveAndEnabled)
            PositionLabels();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect plot = PlotBounds;
        AddBox(mesh, new Rect(0f, 0f, 1f, 1f), _background);
        for (int step = 0; step < 8; step++)
        {
            float x = BearingPosition(plot, step * 45f);
            AddVertical(mesh, x, plot.yMin, plot.yMax, step % 2 == 0 ? _limit : _grid);
        }
        for (int step = 0; step <= 4; step++)
        {
            float y = plot.yMin + step * plot.height / 4f;
            AddHorizontal(mesh, y, plot.xMin, plot.xMax, step % 2 == 0 ? _limit : _grid);
        }
        AddVertical(mesh, plot.xMin, plot.yMin, plot.yMax, _limit);
        AddVertical(mesh, plot.xMax, plot.yMin, plot.yMax, _limit);

        for (int index = 0; index < arcs.Count; index++)
            if (arcs[index].Mode == FiringArcMode.Fire)
                DrawRegion(mesh, plot, arcs[index], index == selection);
        for (int index = 0; index < arcs.Count; index++)
            if (arcs[index].Mode != FiringArcMode.Fire)
                DrawRegion(mesh, plot, arcs[index], index == selection);

        Vector2 size = rectTransform.rect.size;
        Vector2 handleSize = new(12f / size.x, 12f / size.y);
        foreach (ArcHandle handle in _boundaries)
        {
            if (HandlePosition(handle) is not { } position)
                continue;
            bool bearing = handle is ArcHandle.StartBearing or ArcHandle.EndBearing;
            AddBox(mesh, new Rect(position - handleSize * 0.65f, handleSize * 1.3f), _background);
            AddBox(
                mesh,
                new Rect(position - handleSize / 2f, handleSize),
                bearing ? _sweepHandle : _elevationHandle
            );
        }

        if (pointerAngles is { } pointer)
        {
            float x = Mathf.Lerp(plot.xMin, plot.xMax, (pointer.x - firstBearing) / 360f);
            float y = Mathf.Lerp(plot.yMin, plot.yMax, (pointer.y + 90f) / 180f);
            float horizontal = 7f / rectTransform.rect.width;
            float vertical = 7f / rectTransform.rect.height;
            AddHorizontal(mesh, y, x - horizontal, x + horizontal, _pointer);
            AddVertical(mesh, x, y - vertical, y + vertical, _pointer);
        }
    }

    private void DrawRegion(VertexHelper mesh, Rect plot, FiringArcSector arc, bool selected)
    {
        float width = Mathf.Clamp01(arc.SweepDegrees / 360f) * plot.width;
        float start =
            width >= plot.width ? plot.xMin : BearingPosition(plot, mountFacing + arc.StartDegrees);
        float lower = ElevationPosition(plot, arc.MinElevationDegrees);
        float upper = ElevationPosition(plot, arc.MaxElevationDegrees);
        Color32 stroke =
            arc.Mode == FiringArcMode.Fire
                ? new Color32(107, 227, 238, 255)
                : new Color32(250, 141, 150, 255);
        Color32 fill = stroke;
        fill.a = selected ? (byte)65 : (byte)37;
        stroke.a = selected ? (byte)245 : (byte)138;
        float end = start + width;
        DrawSegment(start, Mathf.Min(end, plot.xMax), start > plot.xMin, end <= plot.xMax);
        if (end > plot.xMax)
            DrawSegment(plot.xMin, plot.xMin + end - plot.xMax, false, true);

        void DrawSegment(float left, float right, bool startsHere, bool endsHere)
        {
            AddBox(mesh, Rect.MinMaxRect(left, lower, right, upper), fill);
            AddHorizontal(
                mesh,
                lower,
                left,
                right,
                selected && hoveredHandle == ArcHandle.MinElevation ? _elevationHandle : stroke
            );
            AddHorizontal(
                mesh,
                upper,
                left,
                right,
                selected && hoveredHandle == ArcHandle.MaxElevation ? _elevationHandle : stroke
            );
            if (startsHere)
                AddVertical(mesh, left, lower, upper, stroke);
            if (endsHere)
                AddVertical(mesh, right, lower, upper, stroke);
        }
    }

    private float BearingPosition(Rect plot, float bearing) =>
        plot.xMin + plot.width * (Mathf.Repeat(bearing - firstBearing, 360f) / 360f);

    private static float ElevationPosition(Rect plot, float degrees) =>
        Mathf.Lerp(plot.yMin, plot.yMax, (degrees + 90f) / 180f);

    private Button MakeLimitButton(TMP_Text label, string name, Action setLimit)
    {
        GameObject control = new(name, typeof(RectTransform), typeof(Image), typeof(Button));
        control.transform.SetParent(transform, false);
        Button button = control.GetComponent<Button>();
        button.targetGraphic = control.GetComponent<Image>();
        ColorBlock colors = button.colors;
        colors.normalColor = new Color32(57, 49, 79, 255);
        colors.highlightedColor = colors.selectedColor = new Color32(90, 70, 124, 255);
        colors.pressedColor = new Color32(112, 90, 151, 255);
        colors.disabledColor = new Color32(28, 33, 47, 255);
        button.colors = colors;
        button.onClick.AddListener(() => setLimit());

        RectTransform text = label.rectTransform;
        text.SetParent(control.transform, false);
        text.anchorMin = Vector2.zero;
        text.anchorMax = Vector2.one;
        text.offsetMin = text.offsetMax = Vector2.zero;
        label.alignment = TextAlignmentOptions.Center;
        return button;
    }

    private TMP_Text MakeLabel(TMP_Text template, string text, float fontSize)
    {
        TMP_Text label = Instantiate(template, transform);
        label.text = text;
        label.color = new Color32(225, 233, 241, 255);
        label.fontSize = fontSize;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        label.gameObject.SetActive(true);
        return label;
    }

    private void PositionLabels()
    {
        if (bearingLabels == null)
            return;
        Rect plot = PlotBounds;
        float width = Mathf.Max(1f, rectTransform.rect.width);
        float labelInset = Mathf.Min(0.22f, 44f / width);
        for (int index = 0; index < bearingLabels.Length; index++)
        {
            TMP_Text label = bearingLabels[index];
            label.text = index == 1 && width < 480f ? "Stbd" : _bearingNames[index];
            Place(
                label.rectTransform,
                new Vector2(
                    Mathf.Clamp(BearingPosition(plot, index * 90f), labelInset, 1f - labelInset),
                    plot.yMin
                ),
                new Vector2(0, -18),
                new Vector2(92f, 22f)
            );
        }
        for (int index = 0; index < elevationLabels.Length; index++)
        {
            Vector2 point = new(plot.xMin, plot.yMin + index * plot.height / 4f);
            Button limit =
                index == 0 ? lowerLimit
                : index == elevationLabels.Length - 1 ? upperLimit
                : null;
            if (limit != null)
                Place(
                    (RectTransform)limit.transform,
                    point,
                    new Vector2(-29f, 0),
                    new Vector2(52, 29)
                );
            else
                Place(
                    elevationLabels[index].rectTransform,
                    point,
                    new Vector2(-29f, 0),
                    new Vector2(92f, 22f)
                );
        }

        static void Place(RectTransform rect, Vector2 point, Vector2 offset, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = point;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = offset;
            rect.sizeDelta = size;
        }
    }

    private void AddVertical(VertexHelper mesh, float x, float low, float high, Color32 color) =>
        AddBox(mesh, new Rect(x, low, 1.5f / rectTransform.rect.width, high - low), color);

    private void AddHorizontal(
        VertexHelper mesh,
        float y,
        float left,
        float right,
        Color32 color
    ) => AddBox(mesh, new Rect(left, y, right - left, 1.5f / rectTransform.rect.height), color);

    private void AddBox(VertexHelper mesh, Rect area, Color32 color)
    {
        Rect local = rectTransform.rect;
        Vector2 min = local.min + Vector2.Scale(local.size, area.min);
        Vector2 max = local.min + Vector2.Scale(local.size, area.max);
        int first = mesh.currentVertCount;
        mesh.AddVert(min, color, Vector2.zero);
        mesh.AddVert(new Vector2(min.x, max.y), color, Vector2.zero);
        mesh.AddVert(max, color, Vector2.zero);
        mesh.AddVert(new Vector2(max.x, min.y), color, Vector2.zero);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first, first + 2, first + 3);
    }
}
