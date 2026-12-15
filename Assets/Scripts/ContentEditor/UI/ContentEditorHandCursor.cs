using UnityEngine;

/// <summary>
/// Draws high-contrast pointer cursors used by interface previews.
/// </summary>
internal static class ContentEditorHandCursor
{
    private static readonly Texture2D[] _resizeCursors = new Texture2D[4];
    private static readonly string[] _openHand =
    {
        "......xx.........",
        "......xx.xx......",
        "......xx.xx.xx...",
        "......xx.xx.xx...",
        "......xx.xx.xx.xx",
        "......xx.xx.xx.xx",
        ".xx...xx.xx.xx.xx",
        ".xxx..xxxxxxxxxxx",
        "..xxx.xxxxxxxxxxx",
        "...xxxxxxxxxxxxx.",
        "....xxxxxxxxxxxx.",
        ".....xxxxxxxxxx..",
        "......xxxxxxxxx..",
        ".......xxxxxxxx..",
        ".......xxxxxxxx..",
    };

    private static readonly string[] _closedHand =
    {
        "......xx.xx......",
        "....xxxxxxxxxx...",
        "...xxxxxxxxxxxx..",
        "...xx.xx.xx.xxxx.",
        "..xxx.xx.xx.xxxx.",
        ".xxxxxxxxxxxxxxx.",
        ".xxxxxx.xxxxxxxx.",
        "..xxxxxxxxxxxxx..",
        "...xxxxxxxxxxxx..",
        "....xxxxxxxxxx...",
        ".....xxxxxxxxx...",
        ".....xxxxxxxxx...",
    };

    /// <summary>
    /// Rasterizes a high-contrast hand with a dark outline for both light and dark artwork.
    /// </summary>
    /// <param name="closed">Whether to depict an active grab.</param>
    /// <returns>A readable cursor texture with the palm at its center.</returns>
    internal static Texture2D Create(bool closed)
    {
        const int size = 32;
        string[] rows = closed ? _closedHand : _openHand;
        bool[] silhouette = new bool[size * size];
        int top = (size + rows.Length) / 2;
        for (int row = 0; row < rows.Length; row++)
        {
            int left = (size - rows[row].Length) / 2;
            for (int x = 0; x < rows[row].Length; x++)
                silhouette[(top - row) * size + left + x] = rows[row][x] == 'x';
        }
        return DrawCursor(silhouette, size, closed ? "Grabbing hand" : "Open hand");
    }

    /// <summary>
    /// Gets the shared cursor that matches the editable edges under the pointer.
    /// </summary>
    /// <param name="edges">The selected horizontal and vertical edges in source coordinates.</param>
    /// <returns>A resize cursor, or null when no edge is selected.</returns>
    internal static Texture2D GetResizeCursor(Vector2Int edges)
    {
        if (edges == Vector2Int.zero)
            return null;
        int direction =
            edges.y == 0 ? 0
            : edges.x == 0 ? 1
            : edges.x != edges.y ? 2
            : 3;
        return _resizeCursors[direction] ??= CreateResize(new Vector2(edges.x, -edges.y));
    }

    /// <summary>
    /// Rasterizes a double-ended arrow pointing along a resize axis.
    /// </summary>
    /// <param name="direction">A direction vector along the arrow's axis.</param>
    /// <returns>The outlined resize cursor texture.</returns>
    private static Texture2D CreateResize(Vector2 direction)
    {
        const int size = 32;
        const float halfLength = 10f;
        const float shaftRadius = 1.25f;
        const float arrowheadLength = 5f;
        Vector2 axis = direction.normalized;
        Vector2 perpendicular = new(-axis.y, axis.x);
        bool[] silhouette = new bool[size * size];
        for (int y = 1; y < size - 1; y++)
        for (int x = 1; x < size - 1; x++)
        {
            Vector2 offset = new(x - size * 0.5f, y - size * 0.5f);
            float length = Mathf.Abs(Vector2.Dot(offset, axis));
            float width = Mathf.Abs(Vector2.Dot(offset, perpendicular));
            silhouette[y * size + x] =
                length <= halfLength
                && (
                    width <= shaftRadius
                    || length >= halfLength - arrowheadLength && width <= halfLength - length
                );
        }
        return DrawCursor(silhouette, size, "Resize arrow");
    }

    /// <summary>
    /// Outlines a white pointer silhouette in black for legibility over any preview.
    /// </summary>
    /// <param name="silhouette">The filled silhouette pixels.</param>
    /// <param name="size">The square texture size.</param>
    /// <param name="name">The descriptive texture name.</param>
    /// <returns>The cursor texture accepted by Unity.</returns>
    private static Texture2D DrawCursor(bool[] silhouette, int size, string name)
    {
        Color32[] pixels = new Color32[silhouette.Length];
        for (int y = 1; y < size - 1; y++)
        for (int x = 1; x < size - 1; x++)
        {
            int index = y * size + x;
            if (silhouette[index])
                pixels[index] = Color.white;
            else if (
                silhouette[index - 1]
                || silhouette[index + 1]
                || silhouette[index - size]
                || silhouette[index + size]
            )
                pixels[index] = Color.black;
        }
        Texture2D texture = new(size, size, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Point,
            hideFlags = HideFlags.HideAndDontSave,
        };
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    /// <summary>
    /// Releases a cursor owned by the desktop preview or an editor fixture.
    /// </summary>
    /// <param name="texture">The generated cursor texture.</param>
    internal static void Release(Texture2D texture)
    {
        if (texture == null)
            return;
        if (Application.isPlaying)
            Object.Destroy(texture);
        else
            Object.DestroyImmediate(texture);
    }
}
