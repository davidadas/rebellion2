using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A non-interactive cue anchored to the picture, including for letterboxed movies.
/// Geometry is in 1080p units so the ring, button glyph and type scale together.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
internal sealed class CutsceneSkipPrompt : MaskableGraphic
{
    private static readonly Color32 _backdrop = new(6, 11, 19, 216);
    private static readonly Color32 _track = new(166, 186, 203, 110);
    private static readonly Color32 _highlight = new(255, 211, 93, 255);

    private CanvasGroup _group;
    private TextMeshProUGUI _label;
    private KeyCode _control;
    private float _progress;

    /// <summary>
    /// Creates the overlay on the first press without requiring a new movie prefab.
    /// </summary>
    /// <param name="picture">The video display inside the letterbox.</param>
    /// <returns>The movie's initially empty prompt.</returns>
    internal static CutsceneSkipPrompt Create(RectTransform picture)
    {
        GameObject root = new GameObject(
            "Hold to skip",
            typeof(RectTransform),
            typeof(CanvasGroup),
            typeof(CutsceneSkipPrompt)
        );
        root.transform.SetParent(picture, false);
        CutsceneSkipPrompt prompt = root.GetComponent<CutsceneSkipPrompt>();
        prompt.raycastTarget = false;
        prompt._group = root.GetComponent<CanvasGroup>();
        prompt._group.blocksRaycasts = false;
        prompt._group.interactable = false;
        prompt.rectTransform.anchorMin =
            prompt.rectTransform.anchorMax =
            prompt.rectTransform.pivot =
                Vector2.right;

        GameObject label = new GameObject("Label", typeof(TextMeshProUGUI));
        label.transform.SetParent(root.transform, false);
        TextMeshProUGUI text = label.GetComponent<TextMeshProUGUI>();
        text.raycastTarget = false;
        text.fontSize = 20f;
        text.fontStyle = FontStyles.Bold;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = new Vector2(62f, 0f);
        text.rectTransform.offsetMax = Vector2.zero;
        prompt._label = text;
        return prompt;
    }

    /// <summary>
    /// Shows the active control and its live hold progress, or hides the expired hint.
    /// </summary>
    /// <param name="hold">The gesture currently being tracked by this player.</param>
    internal void Render(CutsceneSkipHold hold)
    {
        bool visible = hold.Opacity > 0f;
        if (gameObject.activeSelf != visible)
            gameObject.SetActive(visible);
        if (!visible)
            return;

        if (_control != hold.Control)
        {
            _control = hold.Control;
            _label.text = _control switch
            {
                KeyCode.Escape => GameText.Label("Hold Esc to skip"),
                KeyCode.Space => GameText.Label("Hold Space to skip"),
                _ => GameText.Label("Hold to skip"),
            };
            rectTransform.sizeDelta = new Vector2(86f + Mathf.Ceil(_label.preferredWidth), 58f);
            SetVerticesDirty();
        }

        Rect picture = ((RectTransform)transform.parent).rect;
        float scale = Mathf.Max(0.75f, Mathf.Min(picture.width / 1920f, picture.height / 1080f));
        scale = Mathf.Min(scale, picture.width / (rectTransform.rect.width + 80f));
        if (rectTransform.localScale.x != scale || rectTransform.anchoredPosition == Vector2.zero)
        {
            rectTransform.localScale = Vector3.one * scale;
            rectTransform.anchoredPosition = new Vector2(-40f, 36f) * scale;
            SetVerticesDirty();
        }
        _group.alpha = hold.Opacity;
        if (_progress != hold.Progress)
        {
            _progress = hold.Progress;
            SetVerticesDirty();
        }
    }

    /// <summary>
    /// Draws the dark backing, clockwise timer and the current input glyph.
    /// </summary>
    /// <param name="mesh">The overlay mesh.</param>
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect rect = rectTransform.rect;
        float radius = rect.height / 2f;
        Vector2 center = new Vector2(rect.xMin + radius, rect.center.y);
        Vector2 end = new Vector2(rect.xMax - radius, center.y);
        Box(mesh, center, 0f, -radius, end.x - center.x, rect.height, _backdrop);
        Arc(mesh, center, 0f, radius, 0.5f, 0.5f, _backdrop);
        Arc(mesh, end, 0f, radius, 0f, 0.5f, _backdrop);
        Arc(mesh, center, 18.5f, 21.5f, 0f, 1f, _track);
        Arc(mesh, center, 18.5f, 21.5f, 0f, _progress, _highlight);
        if (_control == KeyCode.Mouse0)
            DrawMouse(mesh, center);
        else
        {
            for (int i = 0; i < 2; i++)
            {
                Vector2 edge = center + Vector2.right * (i * 9f - 8f);
                int first = mesh.currentVertCount;
                mesh.AddVert(edge + Vector2.up * 6.5f, Color.white, Vector2.zero);
                mesh.AddVert(edge + Vector2.right * 9f, Color.white, Vector2.zero);
                mesh.AddVert(edge - Vector2.up * 6.5f, Color.white, Vector2.zero);
                mesh.AddTriangle(first, first + 1, first + 2);
            }
        }
    }

    /// <summary>
    /// Highlights the left button of an outlined mouse.
    /// </summary>
    /// <param name="mesh">The overlay mesh.</param>
    /// <param name="center">Center of the progress ring.</param>
    private void DrawMouse(VertexHelper mesh, Vector2 center)
    {
        Vector2 top = center + Vector2.up * 4.5f;
        Arc(mesh, top, 5f, 7f, -0.25f, 0.5f, Color.white);
        Arc(mesh, center - Vector2.up * 4.5f, 5f, 7f, 0.25f, 0.5f, Color.white);
        Box(mesh, center, -7f, -4.5f, 2f, 9f, Color.white);
        Box(mesh, center, 5f, -4.5f, 2f, 9f, Color.white);
        Box(mesh, center, -5f, 1f, 10f, 1.5f, Color.white);
        Box(mesh, center, -0.75f, 2.5f, 1.5f, 7f, Color.white);
        Arc(mesh, top, 0f, 5f, -0.25f, 0.25f, _highlight);
        Box(mesh, center, -5f, 2.5f, 5f, 2f, _highlight);
    }

    /// <summary>
    /// Appends a filled rectangle relative to the supplied origin.
    /// </summary>
    /// <param name="mesh">The overlay mesh.</param>
    /// <param name="origin">Local reference point.</param>
    /// <param name="x">Left edge offset.</param>
    /// <param name="y">Bottom edge offset.</param>
    /// <param name="width">Rectangle width.</param>
    /// <param name="height">Rectangle height.</param>
    /// <param name="tint">Fill color.</param>
    private static void Box(
        VertexHelper mesh,
        Vector2 origin,
        float x,
        float y,
        float width,
        float height,
        Color32 tint
    )
    {
        Vector2 corner = origin + new Vector2(x, y);
        int first = mesh.currentVertCount;
        mesh.AddVert(corner, tint, Vector2.zero);
        mesh.AddVert(corner + Vector2.up * height, tint, Vector2.zero);
        mesh.AddVert(corner + new Vector2(width, height), tint, Vector2.zero);
        mesh.AddVert(corner + Vector2.right * width, tint, Vector2.zero);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first, first + 2, first + 3);
    }

    /// <summary>
    /// Appends a circular sector or ring segment in clockwise turns from twelve o'clock.
    /// </summary>
    /// <param name="mesh">The overlay mesh.</param>
    /// <param name="center">Local center of the circle.</param>
    /// <param name="inner">Inner radius, zero for a solid sector.</param>
    /// <param name="outer">Outer radius.</param>
    /// <param name="start">Starting turn.</param>
    /// <param name="turns">Fraction of the circumference to draw.</param>
    /// <param name="tint">Fill color.</param>
    private void Arc(
        VertexHelper mesh,
        Vector2 center,
        float inner,
        float outer,
        float start,
        float turns,
        Color32 tint
    )
    {
        int count = Mathf.CeilToInt(turns * 96f);
        if (count == 0)
            return;

        // Overlay canvases do not get camera MSAA. Fade each curved edge over one screen pixel.
        float edge = 0.55f / Mathf.Max(0.65f, rectTransform.localScale.x);
        Color32 clear = new Color32(tint.r, tint.g, tint.b, 0);
        int stride = inner > 0f ? 4 : 3;
        for (int i = 0; i <= count; i++)
        {
            float angle = (start + turns * i / count) * Mathf.PI * 2f;
            Vector2 radial = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            int first = mesh.currentVertCount;
            if (inner > 0f)
            {
                mesh.AddVert(center + radial * (inner - edge), clear, Vector2.zero);
                mesh.AddVert(center + radial * (inner + edge), tint, Vector2.zero);
            }
            else
                mesh.AddVert(center, tint, Vector2.zero);
            mesh.AddVert(center + radial * (outer - edge), tint, Vector2.zero);
            mesh.AddVert(center + radial * (outer + edge), clear, Vector2.zero);
            if (i == 0)
                continue;
            for (int j = first; j < first + stride - 1; j++)
            {
                mesh.AddTriangle(j - stride, j - stride + 1, j + 1);
                mesh.AddTriangle(j - stride, j + 1, j);
            }
        }
    }
}
