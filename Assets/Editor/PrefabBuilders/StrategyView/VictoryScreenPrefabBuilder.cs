using System;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Authors the campaign victory overlay in the generated strategy scene.
/// </summary>
internal static class VictoryScreenPrefabBuilder
{
    private const string _backgroundPath = "Assets/Art/VictoryScreen/victory-background.png";

    /// <summary>
    /// Builds the victory overlay beneath the supplied parent.
    /// </summary>
    /// <param name="parent">The overlay's parent transform.</param>
    /// <returns>The authored victory screen.</returns>
    internal static VictoryScreenView Build(Transform parent)
    {
        GameObject root = CreateRect("VictoryScreen", parent);
        root.SetActive(false);
        Fill(root.GetComponent<RectTransform>());
        VictoryScreenView view = root.AddComponent<VictoryScreenView>();

        RawImage background = CreateRect("Background", root.transform).AddComponent<RawImage>();
        Fill(background.rectTransform);
        background.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(_backgroundPath);
        if (background.texture == null)
            throw new MissingReferenceException(
                "Victory placeholder artwork is missing: " + _backgroundPath
            );
        background.raycastTarget = true;

        Image shade = CreateRect("Shade", root.transform).AddComponent<Image>();
        Fill(shade.rectTransform);
        shade.color = new Color(0.01f, 0.02f, 0.04f, 0.36f);
        shade.raycastTarget = false;

        Image panel = CreateRect("SummaryPanel", root.transform).AddComponent<Image>();
        Center(panel.rectTransform, 0, 0, 800, 460);
        panel.color = new Color(0.01f, 0.035f, 0.07f, 0.88f);
        panel.raycastTarget = false;
        Outline panelFrame = Frame(panel);
        Image topTrim = Bar("TopTrim", panel.transform, 0, 226, 770, 3);
        Image bottomTrim = Bar("BottomTrim", panel.transform, 0, -226, 770, 3);

        TextMeshProUGUI title = Text("Title", panel.transform, "VICTORY", 25);
        Center(title.rectTransform, 0, 207, 780, 32);
        title.alignment = TextAlignmentOptions.Center;
        title.fontStyle = FontStyles.Bold;
        title.color = new Color(0.82f, 0.92f, 1f);

        Image snapshot = CreateRect("Snapshot", panel.transform).AddComponent<Image>();
        Center(snapshot.rectTransform, 0, 139, 776, 82);
        snapshot.color = new Color(0.04f, 0.08f, 0.11f, 0.72f);
        snapshot.raycastTarget = false;
        Outline snapshotFrame = Frame(snapshot);

        string[] captions =
        {
            "Base game pack",
            "Galaxy size",
            "Difficulty",
            "Day of victory",
            "Seed",
            "Owned planets",
            "Construction yards",
            "Training facilities",
            "Shipyards",
            "Captive officers now (ours / theirs)",
        };
        TextMeshProUGUI[] values = new TextMeshProUGUI[captions.Length];
        TextMeshProUGUI[] labels = new TextMeshProUGUI[captions.Length];
        for (int index = 0; index < captions.Length; index++)
        {
            float x = -306 + index % 5 * 153;
            float y = 154 - index / 5 * 31;
            TextMeshProUGUI label = Text("Label" + index, panel.transform, captions[index], 10);
            Center(label.rectTransform, x, y, 148, 14);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.color = new Color(0.66f, 0.81f, 0.9f);
            label.enableAutoSizing = true;
            label.fontSizeMin = 7;
            label.fontSizeMax = 10;
            labels[index] = label;

            values[index] = Text("Value" + index, panel.transform, string.Empty, 13);
            Center(values[index].rectTransform, x, y - 16, 148, 17);
            values[index].alignment = TextAlignmentOptions.MidlineLeft;
            values[index].enableAutoSizing = true;
            values[index].fontSizeMin = 9;
            values[index].fontSizeMax = 13;
        }

        Image buttonImage = CreateRect("ContinueButton", panel.transform).AddComponent<Image>();
        Center(buttonImage.rectTransform, 0, -207, 192, 28);
        buttonImage.color = new Color(0.09f, 0.27f, 0.38f, 1f);
        Outline buttonFrame = Frame(buttonImage);
        Button button = buttonImage.gameObject.AddComponent<Button>();
        button.targetGraphic = buttonImage;
        TextMeshProUGUI buttonText = Text("Label", button.transform, "CONTINUE", 13);
        Fill(buttonText.rectTransform);
        buttonText.alignment = TextAlignmentOptions.Center;
        ScrollRect historyScroll = Table(panel.transform, "History", "Campaign history", -202, 370);
        ScrollRect missionScroll = Table(
            panel.transform,
            "Missions",
            "Mission MVPs (successful missions)",
            185,
            394
        );
        Image historyPanel = historyScroll.transform.parent.GetComponent<Image>();
        Image missionPanel = missionScroll.transform.parent.GetComponent<Image>();

        Assign(view, "background", background);
        Assign(view, "title", title);
        Assign(view, "summaryPanel", panel);
        Assign(view, "snapshotPanel", snapshot);
        AssignArray(view, "tablePanels", historyPanel, missionPanel);
        AssignArray(
            view,
            "frameOutlines",
            panelFrame,
            snapshotFrame,
            buttonFrame,
            historyPanel.GetComponent<Outline>(),
            missionPanel.GetComponent<Outline>()
        );
        AssignArray(view, "accentBars", topTrim, bottomTrim);
        AssignArray(
            view,
            "headerBars",
            historyPanel.transform.Find("HeaderBar").GetComponent<Image>(),
            missionPanel.transform.Find("HeaderBar").GetComponent<Image>()
        );
        AssignArray(view, "labels", labels);
        AssignArray(
            view,
            "headings",
            historyPanel.transform.Find("Heading").GetComponent<TextMeshProUGUI>(),
            missionPanel.transform.Find("Heading").GetComponent<TextMeshProUGUI>()
        );
        Assign(view, "historyScroll", historyScroll);
        Assign(view, "missionScroll", missionScroll);
        AssignArray(view, "values", values);
        Assign(view, "continueButton", button);
        return view;
    }

    /// <summary>
    /// Creates a framed, scrollable statistics table.
    /// </summary>
    /// <param name="parent">The parent transform.</param>
    /// <param name="name">The table name.</param>
    /// <param name="heading">The visible heading.</param>
    /// <param name="x">The horizontal position.</param>
    /// <param name="width">The panel width.</param>
    /// <returns>The table scroll control.</returns>
    private static ScrollRect Table(
        Transform parent,
        string name,
        string heading,
        float x,
        float width
    )
    {
        Image panel = CreateRect(name + "Panel", parent).AddComponent<Image>();
        Center(panel.rectTransform, x, -45, width, 267);
        panel.color = new Color(0.04f, 0.08f, 0.11f, 0.72f);
        panel.raycastTarget = false;
        Frame(panel);
        Bar("HeaderBar", panel.transform, 0, 115, width - 8, 24);
        TextMeshProUGUI title = Text("Heading", panel.transform, heading, 14);
        Center(title.rectTransform, 0, 115, width - 22, 20);
        title.fontStyle = FontStyles.Bold;
        title.color = new Color(0.82f, 0.92f, 1f);
        title.alignment = TextAlignmentOptions.MidlineLeft;

        GameObject scrollObject = CreateRect("Scroll", panel.transform);
        Center(scrollObject.GetComponent<RectTransform>(), 0, -11, width - 18, 220);
        ScrollRect scroll = scrollObject.AddComponent<ScrollRect>();
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 25;

        Image viewport = CreateRect("Viewport", scrollObject.transform).AddComponent<Image>();
        Fill(viewport.rectTransform);
        viewport.rectTransform.offsetMax = new Vector2(-6, 0);
        viewport.rectTransform.offsetMin = new Vector2(0, 6);
        viewport.color = Color.clear;
        viewport.gameObject.AddComponent<RectMask2D>();
        scroll.viewport = viewport.rectTransform;

        RectTransform content = CreateRect("Content", viewport.transform)
            .GetComponent<RectTransform>();
        content.anchorMin = content.anchorMax = content.pivot = new Vector2(0, 1);
        content.anchoredPosition = Vector2.zero;
        scroll.content = content;

        scroll.verticalScrollbar = CreateScrollbar(scrollObject.transform, false);
        scroll.horizontalScrollbar = CreateScrollbar(scrollObject.transform, true);
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        scroll.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        return scroll;
    }

    /// <summary>
    /// Adds a tintable border to a panel.
    /// </summary>
    /// <param name="image">The image to frame.</param>
    /// <returns>The border effect.</returns>
    private static Outline Frame(Image image)
    {
        Outline outline = image.gameObject.AddComponent<Outline>();
        outline.effectDistance = new Vector2(1.5f, -1.5f);
        outline.useGraphicAlpha = false;
        return outline;
    }

    /// <summary>
    /// Creates a colored accent bar.
    /// </summary>
    /// <param name="name">The bar name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <param name="x">The horizontal position.</param>
    /// <param name="y">The vertical position.</param>
    /// <param name="width">The bar width.</param>
    /// <param name="height">The bar height.</param>
    /// <returns>The bar image.</returns>
    private static Image Bar(
        string name,
        Transform parent,
        float x,
        float y,
        float width,
        float height
    )
    {
        Image image = CreateRect(name, parent).AddComponent<Image>();
        Center(image.rectTransform, x, y, width, height);
        image.raycastTarget = false;
        return image;
    }

    /// <summary>
    /// Creates a horizontal or vertical table scrollbar.
    /// </summary>
    /// <param name="parent">The parent transform.</param>
    /// <param name="horizontal">Whether the scrollbar is horizontal.</param>
    /// <returns>The scrollbar.</returns>
    private static Scrollbar CreateScrollbar(Transform parent, bool horizontal)
    {
        Image track = CreateRect(horizontal ? "HorizontalScrollbar" : "VerticalScrollbar", parent)
            .AddComponent<Image>();
        track.rectTransform.anchorMin = horizontal ? Vector2.zero : new Vector2(1, 0);
        track.rectTransform.anchorMax = horizontal ? new Vector2(1, 0) : Vector2.one;
        track.rectTransform.pivot = horizontal ? Vector2.zero : new Vector2(1, 0);
        track.rectTransform.sizeDelta = horizontal ? new Vector2(-6, 5) : new Vector2(5, -6);
        track.rectTransform.anchoredPosition = Vector2.zero;
        track.color = new Color(0.05f, 0.12f, 0.18f);
        Scrollbar scrollbar = track.gameObject.AddComponent<Scrollbar>();
        scrollbar.direction = horizontal
            ? Scrollbar.Direction.LeftToRight
            : Scrollbar.Direction.BottomToTop;
        Image handle = CreateRect("Handle", track.transform).AddComponent<Image>();
        Fill(handle.rectTransform);
        handle.color = new Color(0.4f, 0.65f, 0.78f);
        scrollbar.handleRect = handle.rectTransform;
        scrollbar.targetGraphic = handle;
        return scrollbar;
    }

    /// <summary>
    /// Creates a UI object under the supplied parent.
    /// </summary>
    /// <param name="name">The object's name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <returns>The new UI object.</returns>
    private static GameObject CreateRect(string name, Transform parent)
    {
        GameObject result = new GameObject(name, typeof(RectTransform));
        result.transform.SetParent(parent, false);
        return result;
    }

    /// <summary>
    /// Creates a standard victory-screen text element.
    /// </summary>
    /// <param name="name">The object's name.</param>
    /// <param name="parent">The parent transform.</param>
    /// <param name="value">The initial text.</param>
    /// <param name="size">The font size.</param>
    /// <returns>The new text component.</returns>
    private static TextMeshProUGUI Text(string name, Transform parent, string value, int size)
    {
        TextMeshProUGUI text = CreateRect(name, parent).AddComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = size;
        text.color = Color.white;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.raycastTarget = false;
        return text;
    }

    /// <summary>
    /// Positions and sizes a centered rectangle.
    /// </summary>
    /// <param name="rect">The rectangle to configure.</param>
    /// <param name="x">The horizontal offset.</param>
    /// <param name="y">The vertical offset.</param>
    /// <param name="width">The rectangle width.</param>
    /// <param name="height">The rectangle height.</param>
    private static void Center(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);
    }

    /// <summary>
    /// Stretches a rectangle to fill its parent.
    /// </summary>
    /// <param name="rect">The rectangle to configure.</param>
    private static void Fill(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    /// <summary>
    /// Assigns a serialized object reference to the authored component.
    /// </summary>
    /// <param name="target">The component to configure.</param>
    /// <param name="name">The serialized field name.</param>
    /// <param name="value">The object to assign.</param>
    private static void Assign(UnityEngine.Object target, string name, UnityEngine.Object value)
    {
        SerializedObject serialized = new SerializedObject(target);
        SerializedProperty property = serialized.FindProperty(name);
        if (property == null)
            throw new MissingMemberException(target.GetType().Name, name);
        property.objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns serialized object references to an authored array.
    /// </summary>
    /// <typeparam name="T">The type of referenced object.</typeparam>
    /// <param name="target">The component to configure.</param>
    /// <param name="name">The serialized field name.</param>
    /// <param name="values">The objects to assign.</param>
    private static void AssignArray<T>(UnityEngine.Object target, string name, params T[] values)
        where T : UnityEngine.Object
    {
        SerializedObject serialized = new SerializedObject(target);
        SerializedProperty property = serialized.FindProperty(name);
        if (property == null)
            throw new MissingMemberException(target.GetType().Name, name);
        property.arraySize = values.Length;
        for (int index = 0; index < values.Length; index++)
            property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
}
