using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Draws the flow lines between event canvas nodes as a single mesh, so connections follow the
/// nodes without a separate object per link.
/// </summary>
public sealed class ContentEventConnector : Graphic
{
    /// <summary>
    /// One directed connection between two points in the connector's local space.
    /// </summary>
    public struct Link
    {
        public Vector2 From;
        public Vector2 To;
    }

    private readonly List<Link> _links = new List<Link>();
    private const float _thickness = 2.4f;
    private const float _arrow = 10f;
    private const int _segments = 22;

    /// <summary>
    /// Replaces the drawn links and rebuilds the mesh.
    /// </summary>
    /// <param name="links">The connections to draw.</param>
    public void SetLinks(IReadOnlyList<Link> links)
    {
        _links.Clear();
        _links.AddRange(links);
        SetVerticesDirty();
    }

    /// <summary>
    /// Emits a smooth curved ribbon and an arrowhead for each link, matching the canvas's flow feel.
    /// </summary>
    /// <param name="vertexHelper">The mesh builder for this graphic.</param>
    protected override void OnPopulateMesh(VertexHelper vertexHelper)
    {
        vertexHelper.Clear();
        foreach (Link link in _links)
        {
            if ((link.To - link.From).sqrMagnitude < 0.0001f)
                continue;

            float drop = Mathf.Abs(link.From.y - link.To.y);
            float sway = Mathf.Max(30f, drop * 0.55f);
            Vector2 c1 = link.From + new Vector2(0f, -sway);
            Vector2 c2 = link.To + new Vector2(0f, sway);

            Vector2 previous = link.From;
            Vector2 last = link.From;
            for (int step = 1; step <= _segments; step++)
            {
                float t = step / (float)_segments;
                Vector2 point = Bezier(link.From, c1, c2, link.To, t);
                Vector2 unit = (point - previous).normalized;
                Vector2 normal = new Vector2(-unit.y, unit.x) * (_thickness * 0.5f);
                Vector2 priorNormal =
                    new Vector2(-(previous - last).normalized.y, (previous - last).normalized.x)
                    * (_thickness * 0.5f);
                if (step == 1)
                    priorNormal = normal;
                AddQuad(
                    vertexHelper,
                    previous + priorNormal,
                    point + normal,
                    point - normal,
                    previous - priorNormal
                );
                last = previous;
                previous = point;
            }

            Vector2 tipDirection = (link.To - Bezier(link.From, c1, c2, link.To, 0.92f)).normalized;
            AddArrow(
                vertexHelper,
                link.To,
                tipDirection,
                new Vector2(-tipDirection.y, tipDirection.x)
            );
        }
    }

    /// <summary>
    /// Evaluates a cubic Bézier curve at a parameter.
    /// </summary>
    /// <param name="p0">The start point.</param>
    /// <param name="p1">The first control point.</param>
    /// <param name="p2">The second control point.</param>
    /// <param name="p3">The end point.</param>
    /// <param name="t">The curve parameter in [0, 1].</param>
    /// <returns>The point on the curve.</returns>
    private static Vector2 Bezier(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        float u = 1f - t;
        return (u * u * u) * p0 + (3f * u * u * t) * p1 + (3f * u * t * t) * p2 + (t * t * t) * p3;
    }

    /// <summary>
    /// Appends a filled quad from four corners in order.
    /// </summary>
    /// <param name="vertexHelper">The mesh builder.</param>
    /// <param name="a">The first corner.</param>
    /// <param name="b">The second corner.</param>
    /// <param name="c">The third corner.</param>
    /// <param name="d">The fourth corner.</param>
    private void AddQuad(VertexHelper vertexHelper, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        int index = vertexHelper.currentVertCount;
        vertexHelper.AddVert(a, color, Vector2.zero);
        vertexHelper.AddVert(b, color, Vector2.zero);
        vertexHelper.AddVert(c, color, Vector2.zero);
        vertexHelper.AddVert(d, color, Vector2.zero);
        vertexHelper.AddTriangle(index, index + 1, index + 2);
        vertexHelper.AddTriangle(index + 2, index + 3, index);
    }

    /// <summary>
    /// Appends a triangular arrowhead at a link's destination.
    /// </summary>
    /// <param name="vertexHelper">The mesh builder.</param>
    /// <param name="point">The arrow tip position.</param>
    /// <param name="unit">The link's unit direction.</param>
    /// <param name="side">The unit normal to the link.</param>
    private void AddArrow(VertexHelper vertexHelper, Vector2 point, Vector2 unit, Vector2 side)
    {
        Vector2 back = point - unit * _arrow;
        int index = vertexHelper.currentVertCount;
        vertexHelper.AddVert(point, color, Vector2.zero);
        vertexHelper.AddVert(back + side * (_arrow * 0.5f), color, Vector2.zero);
        vertexHelper.AddVert(back - side * (_arrow * 0.5f), color, Vector2.zero);
        vertexHelper.AddTriangle(index, index + 1, index + 2);
    }
}
