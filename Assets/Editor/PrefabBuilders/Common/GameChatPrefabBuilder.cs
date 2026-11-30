using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static MenuPrefabBuilder;

/// <summary>
/// Places the shared chat panel in a draggable gameplay overlay.
/// </summary>
public static class GameChatPrefabBuilder
{
    public const string PrefabPath = "Assets/Prefabs/UI/Common/GameChat.prefab";

    /// <summary>
    /// Authors a chat button, shared conversation panel, and draggable title bar.
    /// </summary>
    public static void Build()
    {
        GameObject root = new(
            "GameChat",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster),
            typeof(GameChatView)
        );
        root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        root.GetComponent<Canvas>().sortingOrder = 80;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600, 900);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        Button launcher = CreateMenuActionButton(
            root.transform,
            "ChatLauncher",
            "Chat",
            128,
            Color.white,
            80,
            MenuControlStyle.Flat
        );
        SetSourceRect((RectTransform)launcher.transform, 128, 84, 80, 28);
        launcher.GetComponentInChildren<TMP_Text>().fontSize = 14;
        launcher.GetComponent<Image>().color = new Color(0.12f, 0.14f, 0.17f, 1);
        GameObject panelRoot = (GameObject)
            PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(MenuControlPrefabBuilder.ChatPanelPath),
                root.transform
            );
        PrefabUtility.UnpackPrefabInstance(
            panelRoot,
            PrefabUnpackMode.Completely,
            InteractionMode.AutomatedAction
        );
        MenuChatPanelView panel = panelRoot.GetComponent<MenuChatPanelView>();
        SetSourceRect((RectTransform)panelRoot.transform, 128, 120, 400, 232);
        panel.SetLayout("Chat", 400, 232);
        panelRoot.transform.Find("Heading").GetComponent<TMP_Text>().fontSize = 14;
        Flat(panelRoot.GetComponent<Image>(), new Color(0.04f, 0.05f, 0.065f, 1));
        panelRoot.GetComponent<Image>().raycastTarget = true;
        Flat(
            panelRoot.transform.Find("InputFrame").GetComponent<Image>(),
            new Color(0.12f, 0.14f, 0.17f, 1)
        );
        Flat(panel.SendButton.GetComponent<Image>(), new Color(0.11f, 0.31f, 0.35f, 1));
        panel.SendButton.GetComponentInChildren<TMP_Text>().text = "Send";
        panel.SendButton.navigation = launcher.navigation = new Navigation
        {
            mode = Navigation.Mode.None,
        };
        Image header = CreateStyledImage(
            "ChatHeader",
            panelRoot.transform,
            null,
            Vector4.zero,
            0,
            0,
            400,
            28,
            new Color(0.12f, 0.14f, 0.17f, 1),
            MenuControlStyle.Flat
        );
        header.transform.SetAsFirstSibling();
        header.gameObject.AddComponent<UIDragHandle>();
        Button hide = CreateMenuActionButton(
            panelRoot.transform,
            "HideChat",
            "×",
            364,
            Color.white,
            30,
            MenuControlStyle.Flat
        );
        SetSourceRect((RectTransform)hide.transform, 364, 2, 30, 24);
        hide.GetComponentInChildren<TMP_Text>().fontSize = 18;
        hide.GetComponent<Image>().color = new Color(0.12f, 0.14f, 0.17f, 1);
        hide.navigation = new Navigation { mode = Navigation.Mode.None };
        panelRoot.SetActive(false);
        GameChatView view = root.GetComponent<GameChatView>();
        AssignReference(view, "panel", panel);
        AssignReference(view, "launcher", launcher);
        AssignReference(view, "hide", hide);
        SaveGeneratedPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
    }

    /// <summary>
    /// Gives a shared control a flat background without retaining its texture binding.
    /// </summary>
    /// <param name="image">The background being restyled.</param>
    /// <param name="color">The flat background color.</param>
    private static void Flat(Image image, Color color)
    {
        Object.DestroyImmediate(image.GetComponent<ContentSpriteBinding>());
        image.sprite = null;
        image.color = color;
    }
}
