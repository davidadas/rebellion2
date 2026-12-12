using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Draws the flow lines between event canvas nodes as a single mesh, so connections follow the
/// nodes without a separate object per link.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class ContentEventConnector : MaskableGraphic
{
    internal enum Kind
    {
        Sequence,
        Branch,
        Member,
    }

    /// <summary>
    /// One directed connection between two points in the connector's local space.
    /// </summary>
    public struct Link
    {
        public Vector2 From;
        public Vector2 To;
        internal Kind Kind;
        internal Vector2 InputNormal;
        internal Vector2 OutputNormal;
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
    /// Draws or clears the live wire on the canvas preview layer.
    /// </summary>
    /// <param name="link">The wire in local coordinates, or null to clear it.</param>
    /// <param name="tint">The current connection color.</param>
    internal void SetPreview(Link? link, Color tint)
    {
        _links.Clear();
        if (link is { } preview)
            _links.Add(preview);
        color = tint;
        SetVerticesDirty();
    }

    /// <summary>
    /// Draws arrows for execution flow and dashed lines for owned configuration or predicates.
    /// </summary>
    /// <param name="vertexHelper">The mesh builder for this graphic.</param>
    protected override void OnPopulateMesh(VertexHelper vertexHelper)
    {
        vertexHelper.Clear();
        foreach (Link link in _links)
        {
            if ((link.To - link.From).sqrMagnitude < 0.0001f)
                continue;

            Vector2 difference = link.To - link.From;
            bool sequence = link.Kind == Kind.Sequence;
            Vector2 handle = sequence
                ? Vector2.down * Mathf.Max(24f, Mathf.Abs(difference.y) * 0.47f)
                : Vector2.right
                    * (
                        Mathf.Sign(difference.x)
                        * Mathf.Clamp(Mathf.Abs(difference.x) * 0.5f, 10f, 100f)
                    );
            Vector2 c1 = link.From + handle;
            Vector2 c2 = link.To - handle;
            if (link.InputNormal != Vector2.zero)
            {
                c1 = link.From + difference * 0.3f;
                c2 = link.To + link.InputNormal * (difference.magnitude * 0.4f);
            }
            else if (link.OutputNormal != Vector2.zero)
            {
                c1 = link.From + link.OutputNormal * (difference.magnitude * 0.4f);
                c2 = link.To - difference * 0.3f;
            }
            bool member = link.Kind == Kind.Member;
            Color tint = member ? new Color(color.r, color.g, color.b, color.a * 0.65f) : color;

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
                if (!member || step % 3 != 0)
                    AddQuad(
                        vertexHelper,
                        previous + priorNormal,
                        point + normal,
                        point - normal,
                        previous - priorNormal,
                        tint
                    );
                last = previous;
                previous = point;
            }

            if (!member)
            {
                Vector2 tip = Bezier(link.From, c1, c2, link.To, 0.67f);
                Vector2 tipDirection = (tip - Bezier(link.From, c1, c2, link.To, 0.6f)).normalized;
                AddArrow(
                    vertexHelper,
                    tip,
                    tipDirection,
                    new Vector2(-tipDirection.y, tipDirection.x)
                );
            }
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
    /// <param name="tint">The color of the link.</param>
    private static void AddQuad(
        VertexHelper vertexHelper,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        Vector2 d,
        Color tint
    )
    {
        int index = vertexHelper.currentVertCount;
        vertexHelper.AddVert(a, tint, Vector2.zero);
        vertexHelper.AddVert(b, tint, Vector2.zero);
        vertexHelper.AddVert(c, tint, Vector2.zero);
        vertexHelper.AddVert(d, tint, Vector2.zero);
        vertexHelper.AddTriangle(index, index + 1, index + 2);
        vertexHelper.AddTriangle(index + 2, index + 3, index);
    }

    /// <summary>
    /// Appends a triangular arrowhead along a link before it reaches the socket.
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
