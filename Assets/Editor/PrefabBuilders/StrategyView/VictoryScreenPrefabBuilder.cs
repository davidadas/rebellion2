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
    private const string BackgroundPath = "Assets/Art/VictoryScreen/victory-background.png";

    internal static VictoryScreenView Build(Transform parent)
    {
        GameObject root = CreateRect("VictoryScreen", parent);
        root.SetActive(false);
        Fill(root.GetComponent<RectTransform>());
        VictoryScreenView view = root.AddComponent<VictoryScreenView>();

        RawImage background = CreateRect("Background", root.transform).AddComponent<RawImage>();
        Fill(background.rectTransform);
        background.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(BackgroundPath);
        if (background.texture == null)
            throw new MissingReferenceException(
                "Victory placeholder artwork is missing: " + BackgroundPath
            );
        background.raycastTarget = true;

        Image shade = CreateRect("Shade", root.transform).AddComponent<Image>();
        Fill(shade.rectTransform);
        shade.color = new Color(0.01f, 0.02f, 0.04f, 0.36f);
        shade.raycastTarget = false;

        Image panel = CreateRect("SummaryPanel", root.transform).AddComponent<Image>();
        Center(panel.rectTransform, 0, 0, 640, 430);
        panel.color = new Color(0.01f, 0.035f, 0.07f, 0.88f);
        panel.raycastTarget = false;

        TextMeshProUGUI title = Text("Title", panel.transform, "VICTORY", 32);
        Center(title.rectTransform, 0, 176, 600, 42);
        title.alignment = TextAlignmentOptions.Center;
        title.fontStyle = FontStyles.Bold;
        title.characterSpacing = 5;
        title.color = new Color(0.82f, 0.92f, 1f);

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
            "Captive officers (ours / theirs)",
        };
        TextMeshProUGUI[] values = new TextMeshProUGUI[captions.Length];
        for (int index = 0; index < captions.Length; index++)
        {
            float y = 110 - index * 25;
            TextMeshProUGUI label = Text("Label" + index, panel.transform, captions[index], 17);
            Center(label.rectTransform, -145, y, 245, 24);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.color = new Color(0.66f, 0.81f, 0.9f);
            label.enableAutoSizing = true;
            label.fontSizeMin = 12;
            label.fontSizeMax = 17;

            values[index] = Text("Value" + index, panel.transform, string.Empty, 17);
            Center(values[index].rectTransform, 105, y, 245, 24);
            values[index].alignment = TextAlignmentOptions.MidlineLeft;
            values[index].enableAutoSizing = true;
            values[index].fontSizeMin = 12;
            values[index].fontSizeMax = 17;
        }

        Image buttonImage = CreateRect("ContinueButton", panel.transform).AddComponent<Image>();
        Center(buttonImage.rectTransform, 0, -180, 230, 40);
        buttonImage.color = new Color(0.09f, 0.27f, 0.38f, 1f);
        Button button = buttonImage.gameObject.AddComponent<Button>();
        button.targetGraphic = buttonImage;
        TextMeshProUGUI buttonText = Text("Label", button.transform, "CONTINUE", 16);
        Fill(buttonText.rectTransform);
        buttonText.alignment = TextAlignmentOptions.Center;
        buttonText.characterSpacing = 2;

        Assign(view, "background", background);
        Assign(view, "title", title);
        SerializedObject serializedView = new SerializedObject(view);
        SerializedProperty valueFields = serializedView.FindProperty("values");
        if (valueFields == null)
            throw new MissingMemberException(nameof(VictoryScreenView), "values");
        valueFields.arraySize = values.Length;
        for (int index = 0; index < values.Length; index++)
            valueFields.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
        serializedView.ApplyModifiedPropertiesWithoutUndo();
        Assign(view, "continueButton", button);
        return view;
    }

    private static GameObject CreateRect(string name, Transform parent)
    {
        GameObject result = new GameObject(name, typeof(RectTransform));
        result.transform.SetParent(parent, false);
        return result;
    }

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

    private static void Center(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void Fill(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static void Assign(UnityEngine.Object target, string name, UnityEngine.Object value)
    {
        SerializedObject serialized = new SerializedObject(target);
        SerializedProperty property = serialized.FindProperty(name);
        if (property == null)
            throw new MissingMemberException(target.GetType().Name, name);
        property.objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
}
