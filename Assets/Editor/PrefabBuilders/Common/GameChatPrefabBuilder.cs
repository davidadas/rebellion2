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
    /// Authors the shared conversation panel with a draggable, minimizable title bar.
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
        SetSourceRect((RectTransform)panelRoot.transform, 128, 84, 400, 232);
        ScrollAreaView menuScroll = panel.ScrollArea;
        RectTransform transcript = panel.Transcript.rectTransform;
        transcript.SetParent(panelRoot.transform, false);
        Object.DestroyImmediate(menuScroll.gameObject);
        ScrollAreaView scroll = CommonUIPrefabBuilder.CreateScrollAreaView(
            "Assets/Prefabs/UI/Common/ScrollArea.prefab",
            panelRoot.transform,
            "Transcript",
            new RectInt(13, 33, 374, 154),
            new RectInt(0, 0, 357, 154),
            new RectInt(360, 0, 13, 154),
            out RectTransform content
        );
        transcript.SetParent(content, false);
        AssignReference(panel, "scrollArea", scroll);
        panel.SetLayout("Chat", 400, 232);
        panelRoot.transform.Find("Heading").GetComponent<TMP_Text>().fontSize = 14;
        Flat(panelRoot.GetComponent<Image>(), new Color(0, 0, 0, 0.65f));
        panelRoot.GetComponent<Image>().raycastTarget = true;
        Flat(
            panelRoot.transform.Find("InputFrame").GetComponent<Image>(),
            new Color(0.15f, 0.15f, 0.15f, 0.9f)
        );
        Object.DestroyImmediate(panel.SendButton.gameObject);
        Button send = CreateMenuActionButton(
            panelRoot.transform,
            "Send",
            "Send",
            299,
            Color.white,
            88,
            MenuControlStyle.Flat
        );
        SetSourceRect((RectTransform)send.transform, 299, 196, 88, 26);
        send.GetComponent<Image>().color = new Color(0.15f, 0.15f, 0.15f, 0.9f);
        send.GetComponentInChildren<TMP_Text>().fontSize = 14;
        send.navigation = new Navigation { mode = Navigation.Mode.None };
        AssignReference(panel, "sendButton", send);
        Image header = CreateStyledImage(
            "ChatHeader",
            panelRoot.transform,
            null,
            Vector4.zero,
            0,
            0,
            400,
            28,
            new Color(0.15f, 0.15f, 0.15f, 0.9f),
            MenuControlStyle.Flat
        );
        header.transform.SetAsFirstSibling();
        header.gameObject.AddComponent<UIDragHandle>();
        Button headerButton = header.gameObject.AddComponent<Button>();
        headerButton.targetGraphic = header;
        headerButton.transition = Selectable.Transition.None;
        headerButton.navigation = new Navigation { mode = Navigation.Mode.None };
        headerButton.interactable = false;
        Button minimize = CreateMenuActionButton(
            panelRoot.transform,
            "MinimizeChat",
            "−",
            364,
            Color.white,
            30,
            MenuControlStyle.Flat
        );
        SetSourceRect((RectTransform)minimize.transform, 364, 2, 30, 24);
        minimize.GetComponentInChildren<TMP_Text>().fontSize = 18;
        minimize.GetComponent<Image>().color = new Color(0.15f, 0.15f, 0.15f, 0.9f);
        minimize.navigation = new Navigation { mode = Navigation.Mode.None };
        Image resizeGrip = CreateStyledImage(
            "ResizeChat",
            panelRoot.transform,
            null,
            Vector4.zero,
            388,
            220,
            12,
            12,
            Color.clear,
            MenuControlStyle.Flat
        );
        resizeGrip.raycastTarget = true;
        UIResizeHandle resizeHandle = resizeGrip.gameObject.AddComponent<UIResizeHandle>();
        resizeHandle.Configure((RectTransform)panelRoot.transform, new Vector2(280, 160));
        for (int row = 0; row < 3; row++)
        for (int column = 0; column <= row; column++)
        {
            Image dot = CreateStyledImage(
                $"Grip{row}{column}",
                resizeGrip.transform,
                null,
                Vector4.zero,
                9 - column * 3,
                3 + row * 3,
                2,
                2,
                new Color(0.7f, 0.7f, 0.7f, 0.8f),
                MenuControlStyle.Flat
            );
            dot.raycastTarget = false;
        }
        GameChatView view = root.GetComponent<GameChatView>();
        AssignReference(view, "panel", panel);
        AssignReference(view, "minimize", minimize);
        AssignReference(view, "header", headerButton);
        AssignReference(view, "resizeHandle", resizeHandle);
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
