using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Independently selectable kinds of unit displayed in transit.
/// </summary>
[Flags]
public enum MapTransitType
{
    None = 0,
    Fleet = 1 << 0,
    Starfighter = 1 << 2,
    Officer = 1 << 3,
    SpecialForces = 1 << 4,
    Regiment = 1 << 5,
    Building = 1 << 6,
    All = Fleet | Starfighter | Officer | SpecialForces | Regiment | Building,
}

/// <summary>
/// One visible unit's remaining journey in galaxy coordinates, shared by both map scales.
/// </summary>
public readonly struct MapTransitRenderData
{
    public Vector2Int Position { get; }
    public Vector2Int Destination { get; }
    public Vector2Int? Via { get; }
    public Color Color { get; }
    public Texture2D Icon { get; }
    public RectInt IconBounds { get; }
    public MapTransitType Type { get; }
    public string OwnerInstanceID { get; }

    /// <summary>
    /// Captures the visible route and faction artwork without retaining a game object.
    /// </summary>
    /// <param name="position">The current or estimated position.</param>
    /// <param name="destination">The final receiving planet's position.</param>
    /// <param name="color">The unit owner's color.</param>
    /// <param name="icon">The compact marker mask.</param>
    /// <param name="iconBounds">The nontransparent part of the artwork.</param>
    /// <param name="via">The intermediate endpoint of a redirected journey.</param>
    /// <param name="type">The unit type used by the transit filters.</param>
    /// <param name="ownerInstanceID">The faction owning the travelling unit.</param>
    public MapTransitRenderData(
        Vector2Int position,
        Vector2Int destination,
        Color color,
        Texture2D icon,
        RectInt iconBounds,
        Vector2Int? via = null,
        MapTransitType type = MapTransitType.None,
        string ownerInstanceID = null
    )
    {
        Position = position;
        Destination = destination;
        Color = color;
        Icon = icon;
        IconBounds = iconBounds;
        Via = via;
        Type = type;
        OwnerInstanceID = ownerInstanceID;
    }
}

/// <summary>
/// Draws pooled, click-through journeys clipped to a strategy map's interior.
/// </summary>
internal sealed class MapTransitOverlay
{
    private const float _lineThickness = 0.5f;
    private static readonly Color _lineColor = new(0.8f, 0.8f, 0.8f, 0.65f);

    private readonly RectTransform _lineLayer;
    private readonly RectTransform _iconLayer;
    private readonly List<Image> _lines = new();
    private readonly List<RawImage> _icons = new();
    private readonly HashSet<(Vector2Int, Vector2Int)> _segments = new();
    private readonly List<(float Start, float End)> _visibleIntervals = new();

    /// <summary>
    /// Creates the two layers straddling the map's planet artwork.
    /// </summary>
    /// <param name="parent">The map's source-coordinate root.</param>
    internal MapTransitOverlay(RectTransform parent)
    {
        _lineLayer = WaypointRouteOverlay.CreateLayer(parent, "TransitLines");
        _iconLayer = WaypointRouteOverlay.CreateLayer(parent, "TransitIcons");
    }

    /// <summary>
    /// Projects remaining legs and lays out distinct co-located journeys as a compact group.
    /// </summary>
    /// <param name="transits">The faction-visible journeys.</param>
    /// <param name="project">Converts a galaxy position to a map marker center.</param>
    /// <param name="area">The drawable map interior in source coordinates.</param>
    /// <param name="size">The maximum icon dimension in source pixels.</param>
    /// <param name="occlusions">Source-space rectangles hiding lines behind other windows.</param>
    internal void Render(
        IReadOnlyList<MapTransitRenderData> transits,
        Func<Vector2Int, Vector2Int> project,
        Rect area,
        int size,
        IReadOnlyList<Rect> occlusions = null
    )
    {
        int lineCount = 0;
        int iconCount = 0;
        _segments.Clear();
        foreach (MapTransitRenderData transit in transits)
        {
            Vector2Int start = project(transit.Position);
            if (transit.Via is Vector2Int via)
            {
                Vector2Int turn = project(via);
                DrawSegment(start, turn, area, occlusions, ref lineCount);
                start = turn;
            }
            DrawSegment(start, project(transit.Destination), area, occlusions, ref lineCount);
        }

        foreach (
            IGrouping<Vector2Int, MapTransitRenderData> group in transits.GroupBy(t => t.Position)
        )
        {
            Vector2Int center = project(group.Key);
            if (!area.Contains(center))
                continue;

            MapTransitRenderData[] icons = group
                .GroupBy(transit =>
                    (
                        transit.Type,
                        transit.OwnerInstanceID,
                        transit.Destination,
                        transit.Via,
                        transit.Color,
                        transit.Icon,
                        transit.IconBounds
                    )
                )
                .Select(journeys => journeys.First())
                .ToArray();
            int count = icons.Length;
            int columns = Mathf.CeilToInt(Mathf.Sqrt(count));
            int rows = (count + columns - 1) / columns;
            int pitch = Mathf.Min(
                size + 1,
                Mathf.FloorToInt(Mathf.Min(area.width / columns, area.height / rows))
            );
            int iconSize = Mathf.Max(1, pitch - 1);
            int width = columns * pitch - 1;
            int height = rows * pitch - 1;
            int left = Mathf.RoundToInt(
                Mathf.Clamp(center.x - width / 2, area.xMin, area.xMax - width)
            );
            int top = Mathf.RoundToInt(
                Mathf.Clamp(center.y - height / 2, area.yMin, area.yMax - height)
            );
            int index = 0;
            foreach (MapTransitRenderData transit in icons)
            {
                RawImage icon = WaypointRouteOverlay.GetOrCreateGraphic(
                    _icons,
                    _iconLayer,
                    "TransitIcon",
                    iconCount++
                );
                int x = left + index % columns * pitch;
                int y = top + index / columns * pitch;
                index++;
                UILayout.SetCroppedImage(
                    icon,
                    transit.Icon != null ? transit.Icon : Texture2D.whiteTexture,
                    transit.IconBounds,
                    new RectInt(x, y, iconSize, iconSize)
                );
                icon.color = transit.Color;
            }
        }
        WaypointRouteOverlay.HideUnused(_lines, lineCount);
        WaypointRouteOverlay.HideUnused(_icons, iconCount);
        _lineLayer.SetAsFirstSibling();
        _iconLayer.SetAsLastSibling();
    }

    /// <summary>
    /// Clips the segment parametrically, including crossings with both endpoints off-map.
    /// </summary>
    /// <param name="start">The projected start.</param>
    /// <param name="end">The projected end.</param>
    /// <param name="area">The drawable map interior.</param>
    /// <param name="occlusions">Rectangles hiding portions of the line.</param>
    /// <param name="count">The number of lines in use.</param>
    private void DrawSegment(
        Vector2Int start,
        Vector2Int end,
        Rect area,
        IReadOnlyList<Rect> occlusions,
        ref int count
    )
    {
        if (start == end || !_segments.Add((start, end)))
            return;

        Vector2 delta = end - start;
        float enter = 0f;
        float exit = 1f;
        if (!ClipInterval(start, delta, area, ref enter, ref exit))
            return;

        _visibleIntervals.Clear();
        _visibleIntervals.Add((enter, exit));
        foreach (Rect occlusion in occlusions ?? Array.Empty<Rect>())
        {
            float hiddenStart = 0f;
            float hiddenEnd = 1f;
            if (!ClipInterval(start, delta, occlusion, ref hiddenStart, ref hiddenEnd))
                continue;

            for (int index = _visibleIntervals.Count - 1; index >= 0; index--)
            {
                (float visibleStart, float visibleEnd) = _visibleIntervals[index];
                if (hiddenEnd <= visibleStart || hiddenStart >= visibleEnd)
                    continue;

                _visibleIntervals.RemoveAt(index);
                if (hiddenEnd < visibleEnd)
                    _visibleIntervals.Insert(index, (hiddenEnd, visibleEnd));
                if (hiddenStart > visibleStart)
                    _visibleIntervals.Insert(index, (visibleStart, hiddenStart));
            }
        }

        foreach ((float visibleStart, float visibleEnd) in _visibleIntervals)
        {
            Image line = WaypointRouteOverlay.GetOrCreateGraphic(
                _lines,
                _lineLayer,
                "TransitLine",
                count++
            );
            line.color = _lineColor;
            WaypointRouteOverlay.RenderLine(
                line,
                (Vector2)start + visibleStart * delta,
                (Vector2)start + visibleEnd * delta,
                _lineThickness
            );
        }
    }

    /// <summary>
    /// Intersects a parametric segment interval with a source-space rectangle.
    /// </summary>
    /// <param name="start">The segment start point in source coordinates.</param>
    /// <param name="delta">The segment vector from start to end.</param>
    /// <param name="area">The clipping rectangle in source coordinates.</param>
    /// <param name="enter">The updated parametric entry value along the segment.</param>
    /// <param name="exit">The updated parametric exit value along the segment.</param>
    /// <returns>True if a non-empty portion of the segment intersects the rectangle.</returns>
    private static bool ClipInterval(
        Vector2 start,
        Vector2 delta,
        Rect area,
        ref float enter,
        ref float exit
    )
    {
        for (int axis = 0; axis < 2; axis++)
        {
            float min = area.min[axis];
            float max = area.max[axis];
            if (delta[axis] == 0)
            {
                if (start[axis] < min || start[axis] > max)
                    return false;
                continue;
            }
            float first = (min - start[axis]) / delta[axis];
            float last = (max - start[axis]) / delta[axis];
            enter = Mathf.Max(enter, Mathf.Min(first, last));
            exit = Mathf.Min(exit, Mathf.Max(first, last));
            if (exit <= enter)
                return false;
        }
        return true;
    }
}
