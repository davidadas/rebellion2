using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Draws and picks mount markers in the same viewport that displays the model.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
internal sealed class ContentEditorHardpointMarkers : MaskableGraphic
{
    internal enum ArcHandle
    {
        StartBearing,
        EndBearing,
        MinElevation,
        MaxElevation,
    }

    private const float _pickRadius = 13f;
    private const float _shipClearance = 10f;
    private static readonly Vector2[] _bracketDirections =
    {
        Vector2.one,
        new Vector2(1, -1),
        new Vector2(-1, 1),
        -Vector2.one,
    };
    private static readonly Color32 _outline = new(13, 20, 26, 255);
    private static readonly Color32 _mountColor = new(110, 211, 238, 255);
    private static readonly Color32 _selectedColor = new(255, 200, 85, 255);
    private static readonly Color32 _fireArc = new(93, 220, 229, 212);
    private static readonly Color32 _blockedArc = new(229, 102, 119, 212);
    private static readonly Color32 _bearingHandle = new(74, 217, 245, 255);
    private static readonly Color32 _elevationHandle = new(194, 151, 255, 255);
    private static readonly Color32 _rangeHandle = new(105, 231, 174, 255);
    private Vector3[] points = Array.Empty<Vector3>();
    private Vector3[] arc = Array.Empty<Vector3>();
    private Vector3[] arcHandles = Array.Empty<Vector3>();
    private (Vector3 Origin, Vector3[] Perimeter, float InnerFraction) arcArea;
    private Vector3[] mapBoundary = Array.Empty<Vector3>();
    private Vector3? shipCenter;
    private Vector3? placementPreview;
    private (Vector3 Origin, Vector3 Grip)? rangeGuide;
    private Color32 arcColor;
    private int selected = -1;

    /// <summary>
    /// Displays the mount locations with the selected region's projected coverage.
    /// </summary>
    /// <param name="locations">The marker positions.</param>
    /// <param name="selection">The selected marker.</param>
    /// <param name="coverage">Pairs of points forming the arc outline.</param>
    /// <param name="blocked">Whether that region blocks fire.</param>
    /// <param name="handles">The viewport position of each editable limit.</param>
    /// <param name="smallShip">The model center to mark when zoomed out.</param>
    /// <param name="boundary">The projected edges of a combat map.</param>
    /// <param name="area">The sector perimeter and its inner radius as a fraction of its reach.</param>
    /// <param name="range">The range line and its grip in viewport coordinates.</param>
    internal void Render(
        Vector3[] locations,
        int selection,
        Vector3[] coverage,
        bool blocked,
        Vector3[] handles,
        Vector3? smallShip = null,
        Vector3[] boundary = null,
        (Vector3 Origin, Vector3[] Perimeter, float InnerFraction) area = default,
        (Vector3 Origin, Vector3 Grip)? range = null
    )
    {
        points = locations;
        selected = selection;
        arc = coverage;
        arcColor = blocked ? _blockedArc : _fireArc;
        arcHandles = handles;
        shipCenter = smallShip;
        mapBoundary = boundary ?? Array.Empty<Vector3>();
        arcArea = area;
        rangeGuide = range;
        SetVerticesDirty();
    }

    internal void ShowPlacementPreview(Vector3? point)
    {
        if (placementPreview == point)
            return;
        placementPreview = point;
        SetVerticesDirty();
    }

    internal bool PickRangeHandle(Vector2 viewPoint) =>
        rangeGuide is { } range
        && IsVisible(range.Grip)
        && (ToLocal(viewPoint) - ToLocal(range.Grip)).sqrMagnitude < _pickRadius * _pickRadius;

    /// <summary>
    /// Picks the closest visible handle and returns its position before the drag.
    /// </summary>
    /// <param name="viewPoint">The pointer in viewport coordinates.</param>
    /// <param name="handle">The grabbed control.</param>
    /// <param name="anchor">The handle's position in viewport coordinates.</param>
    /// <returns>Whether the pointer hit a handle.</returns>
    internal bool TryPickHandle(Vector2 viewPoint, out ArcHandle handle, out Vector2 anchor)
    {
        Vector2 pointer = ToLocal(viewPoint);
        float distance = _pickRadius * _pickRadius;
        handle = default;
        anchor = default;
        bool found = false;
        for (int index = 0; index < arcHandles.Length; index++)
        {
            Vector3 point = arcHandles[index];
            if (!IsVisible(point))
                continue;
            float next = (ToLocal(point) - pointer).sqrMagnitude;
            if (next >= distance)
                continue;
            distance = next;
            found = true;
            handle = (ArcHandle)index;
            anchor = point;
        }
        return found;
    }

    internal int Pick(Vector2 viewPoint)
    {
        Vector2 pointer = ToLocal(viewPoint);
        int nearest = -1;
        float radius = _pickRadius * _pickRadius;
        for (int index = 0; index < points.Length; index++)
        {
            if (!IsVisible(points[index]))
                continue;
            float distance = (ToLocal(points[index]) - pointer).sqrMagnitude;
            if (distance < radius || distance == radius && index == selected)
            {
                radius = distance;
                nearest = index;
            }
        }
        return nearest;
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        DrawArcArea(mesh);
        for (int index = 0; index + 1 < mapBoundary.Length; index += 2)
            DrawLine(
                mesh,
                mapBoundary[index],
                mapBoundary[index + 1],
                new Color32(92, 123, 212, 180)
            );
        for (int index = 0; index + 1 < arc.Length; index += 2)
            DrawLine(mesh, arc[index], arc[index + 1], arcColor);
        if (rangeGuide is { } range)
            DrawLine(mesh, range.Origin, range.Grip, _rangeHandle);
        if (shipCenter is { } ship && IsVisible(ship))
            DrawShipBrackets(mesh, ToLocal(ship));
        for (int index = 0; index < points.Length; index++)
            if (index != selected && IsVisible(points[index]) && ClearsShipBrackets(points[index]))
                DrawPoint(mesh, ToLocal(points[index]), 5f, _mountColor);
        if (
            selected >= 0
            && selected < points.Length
            && IsVisible(points[selected])
            && ClearsShipBrackets(points[selected])
        )
            DrawPoint(mesh, ToLocal(points[selected]), 8f, _selectedColor);
        for (int index = 0; index < arcHandles.Length; index++)
        {
            if (!IsVisible(arcHandles[index]))
                continue;
            Vector2 center = ToLocal(arcHandles[index]);
            switch ((ArcHandle)index)
            {
                case ArcHandle.MinElevation:
                case ArcHandle.MaxElevation:
                    AddDisk(mesh, center, 9f, _outline, sides: 4, rotation: Mathf.PI / 4);
                    AddDisk(mesh, center, 7f, _elevationHandle, sides: 4, rotation: Mathf.PI / 4);
                    break;
                default:
                    DrawPoint(mesh, center, 7f, _bearingHandle);
                    AddDisk(mesh, center, 3f, _outline);
                    break;
            }
        }
        if (rangeGuide is { Grip: var grip } && IsVisible(grip))
        {
            Vector2 center = ToLocal(grip);
            AddDisk(mesh, center, 10f, _outline, sides: 4);
            AddDisk(mesh, center, 7f, _rangeHandle, sides: 4);
        }
        if (placementPreview is { } placement && IsVisible(placement))
        {
            Vector2 center = ToLocal(placement);
            DrawPoint(mesh, center, 7f, _selectedColor);
            AddDisk(mesh, center, 2f, Color.white);
        }
    }

    private bool ClearsShipBrackets(Vector3 point) =>
        shipCenter is not { } ship
        || (ToLocal(point) - ToLocal(ship)).sqrMagnitude > _shipClearance * _shipClearance;

    private void DrawArcArea(VertexHelper mesh)
    {
        if (arcArea.Perimeter is not { Length: > 1 } perimeter)
            return;

        Color32 fill = arcColor;
        fill.a = 88;
        Vector2 origin = ToLocal(arcArea.Origin);
        int first = mesh.currentVertCount;
        if (arcArea.InnerFraction == 0)
        {
            mesh.AddVert(origin, fill, Vector2.zero);
            for (int index = 0; index < perimeter.Length; index++)
            {
                mesh.AddVert(ToLocal(perimeter[index]), fill, Vector2.zero);
                if (index > 0)
                    mesh.AddTriangle(first, first + index, first + index + 1);
            }
            return;
        }

        for (int index = 0; index < perimeter.Length; index++)
        {
            Vector2 edge = ToLocal(perimeter[index]);
            mesh.AddVert(
                Vector2.LerpUnclamped(origin, edge, arcArea.InnerFraction),
                fill,
                Vector2.zero
            );
            mesh.AddVert(edge, fill, Vector2.zero);
            if (index > 0)
            {
                int inner = first + 2 * index;
                mesh.AddTriangle(inner - 2, inner - 1, inner + 1);
                mesh.AddTriangle(inner - 2, inner + 1, inner);
            }
        }
    }

    /// <summary>
    /// Draws the visible portion of a projected guideline.
    /// </summary>
    /// <param name="mesh">The active overlay mesh.</param>
    /// <param name="from">The line's projected origin.</param>
    /// <param name="to">The line's projected endpoint.</param>
    /// <param name="color">The line's role color.</param>
    private void DrawLine(VertexHelper mesh, Vector2 from, Vector2 to, Color32 color)
    {
        if (!ClipToViewport(ref from, ref to))
            return;
        from = ToLocal(from);
        to = ToLocal(to);
        if (shipCenter is { } ship && IsVisible(ship))
        {
            Vector2 corner = ToLocal(ship) - Vector2.one * _shipClearance;
            float size = 2 * _shipClearance;
            Vector2 entry = (from - corner) / size;
            Vector2 exit = (to - corner) / size;
            if (ClipToViewport(ref entry, ref exit))
            {
                AddLine(mesh, from, corner + entry * size, color);
                AddLine(mesh, corner + exit * size, to, color);
                return;
            }
        }
        AddLine(mesh, from, to, color);
    }

    private static void DrawShipBrackets(VertexHelper mesh, Vector2 center)
    {
        foreach (Vector2 direction in _bracketDirections)
        {
            Vector2 corner = center + direction * (_shipClearance + 1);
            AddLine(mesh, corner, corner - new Vector2(direction.x * 5f, 0), _selectedColor);
            AddLine(mesh, corner, corner - new Vector2(0, direction.y * 5f), _selectedColor);
        }
    }

    private static void AddLine(VertexHelper mesh, Vector2 from, Vector2 to, Color32 color)
    {
        Vector2 direction = (to - from).normalized;
        if (direction == Vector2.zero)
            return;
        Vector2 normal = new(-direction.y, direction.x);
        int start = mesh.currentVertCount;
        mesh.AddVert(from + normal, color, Vector2.zero);
        mesh.AddVert(to + normal, color, Vector2.zero);
        mesh.AddVert(to - normal, color, Vector2.zero);
        mesh.AddVert(from - normal, color, Vector2.zero);
        mesh.AddTriangle(start, start + 1, start + 2);
        mesh.AddTriangle(start, start + 2, start + 3);
    }

    /// <summary>
    /// Trims a projected segment to the viewport while preserving the ray's direction.
    /// </summary>
    /// <param name="from">The segment's start.</param>
    /// <param name="to">The segment's end.</param>
    /// <returns>Whether any portion of the segment is visible.</returns>
    private static bool ClipToViewport(ref Vector2 from, ref Vector2 to)
    {
        double x = from.x;
        double y = from.y;
        double dx = (double)to.x - x;
        double dy = (double)to.y - y;
        if (!double.IsFinite(dx) || !double.IsFinite(dy))
            return false;

        double start = 0;
        double end = 1;
        if (!Clip(-dx, x) || !Clip(dx, 1 - x) || !Clip(-dy, y) || !Clip(dy, 1 - y))
            return false;

        from = new Vector2(
            Mathf.Clamp01((float)(x + start * dx)),
            Mathf.Clamp01((float)(y + start * dy))
        );
        to = new Vector2(
            Mathf.Clamp01((float)(x + end * dx)),
            Mathf.Clamp01((float)(y + end * dy))
        );
        return true;

        bool Clip(double direction, double offset)
        {
            if (direction == 0)
                return offset >= 0;
            double position = offset / direction;
            if (direction < 0)
                start = Math.Max(start, position);
            else
                end = Math.Min(end, position);
            return start <= end;
        }
    }

    private Vector2 ToLocal(Vector2 viewPoint)
    {
        Rect bounds = rectTransform.rect;
        return new Vector2(
            bounds.xMin + bounds.width * viewPoint.x,
            bounds.yMin + bounds.height * viewPoint.y
        );
    }

    private static bool IsVisible(Vector3 point) =>
        point.z > 0f && point.x >= 0f && point.x <= 1f && point.y >= 0f && point.y <= 1f;

    private static void DrawPoint(VertexHelper mesh, Vector2 center, float radius, Color32 fill)
    {
        AddDisk(mesh, center, radius + 2f, _outline);
        AddDisk(mesh, center, radius, fill);
    }

    private static void AddDisk(
        VertexHelper mesh,
        Vector2 center,
        float radius,
        Color32 color,
        int sides = 16,
        float rotation = 0f
    )
    {
        int start = mesh.currentVertCount;
        mesh.AddVert(center, color, Vector2.zero);
        for (int index = 0; index <= sides; index++)
        {
            float angle = 2f * Mathf.PI * index / sides + rotation;
            Vector2 offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            mesh.AddVert(center + offset, color, Vector2.zero);
            if (index > 0)
                mesh.AddTriangle(start, start + index, start + index + 1);
        }
    }
}
