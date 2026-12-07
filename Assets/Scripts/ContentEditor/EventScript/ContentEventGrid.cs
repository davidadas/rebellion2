using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Draws the dotted grid behind the event canvas.
/// </summary>
public sealed class ContentEventGrid : Graphic
{
    private const float _spacing = 28f;
    private const float _dotSize = 2f;

    /// <summary>
    /// Emits a small quad for every grid dot across the graphic's rect.
    /// </summary>
    /// <param name="vertexHelper">The mesh builder for this graphic.</param>
    protected override void OnPopulateMesh(VertexHelper vertexHelper)
    {
        vertexHelper.Clear();
        Rect area = rectTransform.rect;
        float half = _dotSize * 0.5f;
        for (float x = area.xMin + _spacing; x < area.xMax; x += _spacing)
        {
            for (float y = area.yMin + _spacing; y < area.yMax; y += _spacing)
            {
                Vector2 center = new Vector2(x, y);
                int index = vertexHelper.currentVertCount;
                vertexHelper.AddVert(center + new Vector2(-half, -half), color, Vector2.zero);
                vertexHelper.AddVert(center + new Vector2(-half, half), color, Vector2.zero);
                vertexHelper.AddVert(center + new Vector2(half, half), color, Vector2.zero);
                vertexHelper.AddVert(center + new Vector2(half, -half), color, Vector2.zero);
                vertexHelper.AddTriangle(index, index + 1, index + 2);
                vertexHelper.AddTriangle(index + 2, index + 3, index);
            }
        }
    }
}
