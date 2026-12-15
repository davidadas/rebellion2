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
        Aim,
    }

    internal readonly struct ArcVolume
    {
        internal readonly Vector3[] Vertices;
        internal readonly int[] Triangles;
        internal readonly Vector3[] Outline;
        internal readonly bool Restricted;
        internal readonly bool Selected;

        /// <summary>
        /// Stores the projected surfaces and edges of a firing region.
        /// </summary>
        /// <param name="vertices">The projected volume vertices.</param>
        /// <param name="triangles">The vertex indices of the fill triangles.</param>
        /// <param name="outline">The projected endpoints of the outline segments.</param>
        /// <param name="restricted">Whether the region restricts firing.</param>
        /// <param name="selected">Whether the region is selected.</param>
        internal ArcVolume(
            Vector3[] vertices,
            int[] triangles,
            Vector3[] outline,
            bool restricted,
            bool selected
        )
        {
            Vertices = vertices;
            Triangles = triangles;
            Outline = outline;
            Restricted = restricted;
            Selected = selected;
        }
    }

    private const float _pickRadius = 16f;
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
    private static readonly Color32[] _boundsColors =
    {
        new(255, 137, 118, 255),
        new(126, 233, 162, 255),
        new(124, 186, 255, 255),
        new(255, 223, 142, 255),
    };
    private Vector3[] points = Array.Empty<Vector3>();
    private ArcVolume[] volumes = Array.Empty<ArcVolume>();
    private Vector3[] arcHandles = Array.Empty<Vector3>();
    private Vector3[] boundsEdges = Array.Empty<Vector3>();
    private Vector3[] boundsHandles = Array.Empty<Vector3>();
    private Vector3? handleOrigin;
    private Vector3[] mapBoundary = Array.Empty<Vector3>();
    private Vector3? shipCenter;
    private Vector3? placementPreview;
    private Vector2? highlight;
    private (Vector3 Origin, Vector3 Grip)? rangeGuide;
    private int selected = -1;

    /// <summary>
    /// Displays mounted guns, their angular coverage, and the current view's controls.
    /// </summary>
    /// <param name="locations">The projected hardpoint positions.</param>
    /// <param name="selection">The selected mount index.</param>
    /// <param name="coverage">The projected firing regions to draw.</param>
    /// <param name="handles">The projected grips for the selected region.</param>
    /// <param name="guideOrigin">The origin of the active firing guide, if visible.</param>
    /// <param name="smallShip">The ship position when a map-scale bracket is needed.</param>
    /// <param name="boundary">The projected battlefield boundary.</param>
    /// <param name="range">The range guide endpoints, when shown.</param>
    internal void Render(
        Vector3[] locations,
        int selection,
        ArcVolume[] coverage,
        Vector3[] handles,
        Vector3? guideOrigin,
        Vector3? smallShip,
        Vector3[] boundary,
        (Vector3 Origin, Vector3 Grip)? range
    )
    {
        points = locations;
        selected = selection;
        volumes = coverage;
        arcHandles = handles;
        handleOrigin = guideOrigin;
        shipCenter = smallShip;
        mapBoundary = boundary ?? Array.Empty<Vector3>();
        rangeGuide = range;
        highlight = null;
        SetVerticesDirty();
    }

    /// <summary>
    /// Shows the projected box and its editing grips beside the model.
    /// </summary>
    /// <param name="edges">The projected endpoints of the box edges.</param>
    /// <param name="handles">The projected X, Y, Z, and center grips.</param>
    internal void ShowBounds(Vector3[] edges, Vector3[] handles)
    {
        boundsEdges = edges;
        boundsHandles = handles;
        SetVerticesDirty();
    }

    /// <summary>
    /// Finds the bounds grip nearest the pointer.
    /// </summary>
    /// <param name="viewPoint">The normalized pointer location.</param>
    /// <returns>The grip index, or null if none is in reach.</returns>
    internal int? PickBoundsHandle(Vector2 viewPoint) => PickGrip(boundsHandles, viewPoint);

    /// <summary>
    /// Shows the hull point that would receive the new mount.
    /// </summary>
    /// <param name="point">The projected landing point, or null to hide the preview.</param>
    internal void ShowPlacementPreview(Vector3? point)
    {
        if (placementPreview == point)
            return;
        placementPreview = point;
        SetVerticesDirty();
    }

    /// <summary>
    /// Checks whether the pointer reaches the visible range handle.
    /// </summary>
    /// <param name="viewPoint">The position in normalized viewport coordinates.</param>
    /// <returns>Whether the pointer is within reach of the grip.</returns>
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
        int? index = PickGrip(arcHandles, viewPoint);
        handle = index is int picked ? (ArcHandle)picked : default;
        anchor = index is int point ? arcHandles[point] : default;
        return index.HasValue;
    }

    /// <summary>
    /// Picks the closest visible grip in a projected tool overlay.
    /// </summary>
    /// <param name="grips">The tool's projected controls.</param>
    /// <param name="viewPoint">The normalized pointer location.</param>
    /// <returns>The closest grip within the pick radius when one is present.</returns>
    private int? PickGrip(Vector3[] grips, Vector2 viewPoint)
    {
        Vector2 pointer = ToLocal(viewPoint);
        float distance = _pickRadius * _pickRadius;
        int? found = null;
        for (int index = 0; index < grips.Length; index++)
        {
            Vector3 point = grips[index];
            if (!IsVisible(point))
                continue;
            float next = (ToLocal(point) - pointer).sqrMagnitude;
            if (next >= distance)
                continue;
            distance = next;
            found = index;
        }
        return found;
    }

    /// <summary>
    /// Finds the nearest selectable hardpoint marker.
    /// </summary>
    /// <param name="viewPoint">The position in normalized viewport coordinates.</param>
    /// <returns>The marker index, or minus one if none is in reach.</returns>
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

    /// <summary>
    /// Highlights the control that would receive a click at this point.
    /// </summary>
    /// <param name="viewPoint">The hovered position, or null to clear the highlight.</param>
    internal void Highlight(Vector2? viewPoint)
    {
        Vector2? next = null;
        if (viewPoint is { } cursor)
        {
            if (PickBoundsHandle(cursor) is int grip)
                next = boundsHandles[grip];
            else if (rangeGuide is { } range && PickRangeHandle(cursor))
                next = range.Grip;
            else if (TryPickHandle(cursor, out _, out Vector2 anchor))
                next = anchor;
            else
            {
                int index = Pick(cursor);
                if (index >= 0)
                    next = points[index];
            }
        }
        if (highlight == next)
            return;
        highlight = next;
        SetVerticesDirty();
    }

    /// <summary>
    /// Draws the hardpoint markers, coverage, and range guides.
    /// </summary>
    /// <param name="mesh">The target drawing mesh.</param>
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        foreach (ArcVolume volume in volumes)
            if (!volume.Restricted)
                DrawVolume(mesh, volume);
        foreach (ArcVolume volume in volumes)
            if (volume.Restricted)
                DrawVolume(mesh, volume);
        for (int index = 0; index + 1 < mapBoundary.Length; index += 2)
            DrawLine(
                mesh,
                mapBoundary[index],
                mapBoundary[index + 1],
                new Color32(92, 123, 212, 180)
            );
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
            if (handleOrigin is { } origin && (ArcHandle)index != ArcHandle.Aim)
            {
                Color32 guide = (ArcHandle)index is ArcHandle.MinElevation or ArcHandle.MaxElevation
                    ? _elevationHandle
                    : _bearingHandle;
                guide.a = 160;
                DrawLine(mesh, origin, arcHandles[index], guide);
            }
            switch ((ArcHandle)index)
            {
                case ArcHandle.Aim:
                    DrawPoint(mesh, center, 9f, _selectedColor);
                    AddDisk(mesh, center, 6f, _outline);
                    AddDisk(mesh, center, 2.5f, _selectedColor);
                    break;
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
        for (int index = 0; index + 1 < boundsEdges.Length; index += 2)
            DrawLine(mesh, boundsEdges[index], boundsEdges[index + 1], _boundsColors[3]);
        for (int index = 0; index < boundsHandles.Length; index++)
        {
            Vector3 point = boundsHandles[index];
            if (IsVisible(point))
                DrawPoint(mesh, ToLocal(point), 8f, _boundsColors[index]);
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
        if (highlight is { } hovered)
        {
            Vector2 center = ToLocal(hovered);
            const int sides = 24;
            const float radius = 12f;
            Vector2 from = center + Vector2.right * radius;
            for (int side = 1; side <= sides; side++)
            {
                float angle = side * (2f * Mathf.PI / sides);
                Vector2 to = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                AddLine(mesh, from, to, new Color32(255, 232, 174, 240));
                from = to;
            }
        }
    }

    /// <summary>
    /// Checks whether a marker lies outside the navigation bracket area.
    /// </summary>
    /// <param name="point">The normalized pointer position.</param>
    /// <returns>Whether the marker can be drawn clear of the ship bracket.</returns>
    private bool ClearsShipBrackets(Vector3 point) =>
        shipCenter is not { } ship
        || (ToLocal(point) - ToLocal(ship)).sqrMagnitude > _shipClearance * _shipClearance;

    /// <summary>
    /// Draws the visible fill and edges of one firing region.
    /// </summary>
    /// <param name="mesh">The target drawing mesh.</param>
    /// <param name="volume">The projected region to draw.</param>
    private void DrawVolume(VertexHelper mesh, ArcVolume volume)
    {
        Color32 stroke = volume.Restricted ? _blockedArc : _fireArc;
        Color32 fill = stroke;
        fill.a = volume.Selected ? (byte)46 : (byte)25;
        if (volume.Triangles.Length > 0)
        {
            int first = mesh.currentVertCount;
            foreach (Vector3 point in volume.Vertices)
                mesh.AddVert(ToLocal(point), fill, Vector2.zero);
            for (int index = 0; index < volume.Triangles.Length; index += 3)
                mesh.AddTriangle(
                    first + volume.Triangles[index],
                    first + volume.Triangles[index + 1],
                    first + volume.Triangles[index + 2]
                );
        }
        stroke.a = volume.Selected ? (byte)224 : (byte)126;
        for (int index = 0; index + 1 < volume.Outline.Length; index += 2)
            DrawLine(mesh, volume.Outline[index], volume.Outline[index + 1], stroke);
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

    /// <summary>
    /// Draws a position marker around the ship at map scale.
    /// </summary>
    /// <param name="mesh">The target drawing mesh.</param>
    /// <param name="center">The center of the marker.</param>
    private static void DrawShipBrackets(VertexHelper mesh, Vector2 center)
    {
        foreach (Vector2 direction in _bracketDirections)
        {
            Vector2 corner = center + direction * (_shipClearance + 1);
            AddLine(mesh, corner, corner - new Vector2(direction.x * 5f, 0), _selectedColor);
            AddLine(mesh, corner, corner - new Vector2(0, direction.y * 5f), _selectedColor);
        }
    }

    /// <summary>
    /// Adds a line between two overlay points.
    /// </summary>
    /// <param name="mesh">The target drawing mesh.</param>
    /// <param name="from">The starting point of the line.</param>
    /// <param name="to">The ending point of the line.</param>
    /// <param name="color">The fill or line color.</param>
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

    /// <summary>
    /// Converts a normalized viewport point to overlay coordinates.
    /// </summary>
    /// <param name="viewPoint">The position in normalized viewport coordinates.</param>
    /// <returns>The point in the overlay's local coordinates.</returns>
    private Vector2 ToLocal(Vector2 viewPoint)
    {
        Rect bounds = rectTransform.rect;
        return new Vector2(
            bounds.xMin + bounds.width * viewPoint.x,
            bounds.yMin + bounds.height * viewPoint.y
        );
    }

    /// <summary>
    /// Checks whether a projected point is in front of the camera and inside the viewport.
    /// </summary>
    /// <param name="point">The normalized pointer position.</param>
    /// <returns>Whether the projection can be drawn.</returns>
    private static bool IsVisible(Vector3 point) =>
        point.z > 0f && point.x >= 0f && point.x <= 1f && point.y >= 0f && point.y <= 1f;

    /// <summary>
    /// Draws the filled marker and its outline.
    /// </summary>
    /// <param name="mesh">The target drawing mesh.</param>
    /// <param name="center">The center of the marker.</param>
    /// <param name="radius">The distance from the marker or arc origin.</param>
    /// <param name="fill">The fill color.</param>
    private static void DrawPoint(VertexHelper mesh, Vector2 center, float radius, Color32 fill)
    {
        AddDisk(mesh, center, radius + 2f, _outline);
        AddDisk(mesh, center, radius, fill);
    }

    /// <summary>
    /// Adds a circular marker to the overlay mesh.
    /// </summary>
    /// <param name="mesh">The target drawing mesh.</param>
    /// <param name="center">The center of the marker.</param>
    /// <param name="radius">The distance from the marker or arc origin.</param>
    /// <param name="color">The fill or line color.</param>
    /// <param name="sides">The number of segments in the circle.</param>
    /// <param name="rotation">The marker rotation in degrees.</param>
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
