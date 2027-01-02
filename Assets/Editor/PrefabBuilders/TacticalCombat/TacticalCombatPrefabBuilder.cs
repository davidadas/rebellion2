using System.Collections.Generic;
using System.IO;
using Rebellion.Tactical.Rendering;
using Rebellion.UI.SceneUI.TacticalCombat;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Authors the tactical battle screen, isolated URP rig, and semantic command controls.
/// </summary>
public static class TacticalCombatPrefabBuilder
{
    public const string PrefabPath = "Assets/Prefabs/UI/StrategyView/TacticalCombat.prefab";

    /// <summary>
    /// Rebuilds the tactical view before the strategy root records its prefab reference.
    /// </summary>
    public static void Rebuild()
    {
        GameObject root = new GameObject("TacticalCombat", typeof(TacticalCombatView));
        TacticalCombatView view = root.GetComponent<TacticalCombatView>();
        GameObject canvasObject = new GameObject(
            "Canvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster)
        );
        canvasObject.transform.SetParent(root.transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 2000;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(640, 480);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        RectTransform frame = CreateRect("Frame", canvas.transform);
        frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
        frame.anchoredPosition = Vector2.zero;
        frame.sizeDelta = new Vector2(640, 480);
        RawImage frameImage = frame.gameObject.AddComponent<RawImage>();
        frameImage.raycastTarget = false;
        frameImage.enabled = false;
        RawImage background = CreateImage("Starfield", frame, TacticalCombatHudLayout.Viewport);
        background.color = Color.black;
        RawImage viewport = CreateImage("Viewport", frame, TacticalCombatHudLayout.Viewport);
        viewport.raycastTarget = true;
        viewport.color = Color.clear;
        RawImage objectHeader = CreateImage("Object header", frame, new RectInt(9, 1, 49, 19));
        RawImage fighterHeader = CreateImage("Fighter header", frame, new RectInt(296, 1, 49, 19));
        objectHeader.enabled = false;
        fighterHeader.enabled = false;
        RawImage panel = CreateImage("Right panel", frame, TacticalCombatHudLayout.RightPanel);
        RawImage diagram = CreateImage(
            "Illustration",
            panel.transform,
            new RectInt(14, 14, 124, 106)
        );
        panel.enabled = false;
        diagram.enabled = false;
        RawImage objectPreview = CreateImage(
            "Object preview",
            panel.transform,
            TacticalCombatHudLayout.ObjectPreview
        );
        RawImage fighterPreview = CreateImage(
            "Fighter preview",
            panel.transform,
            TacticalCombatHudLayout.FighterPreview
        );
        objectPreview.enabled = false;
        fighterPreview.enabled = false;
        TextMeshProUGUI selection = CreatePanelLabel(
            "Name",
            panel.transform,
            new RectInt(26, 7, 97, 9)
        );
        TextMeshProUGUI assignment = CreatePanelLabel(
            "Assignment",
            panel.transform,
            new RectInt(26, 52, 97, 9)
        );
        TextMeshProUGUI orders = CreatePanelLabel(
            "Orders",
            panel.transform,
            new RectInt(15, 182, 121, 9)
        );
        TextMeshProUGUI tactics = CreatePanelLabel(
            "Tactics",
            panel.transform,
            new RectInt(15, 193, 121, 9)
        );
        TextMeshProUGUI fighterCounts = CreatePanelLabel(
            "Fighter counts",
            panel.transform,
            new RectInt(23, 146, 102, 9)
        );
        fighterCounts.alignment = TextAlignmentOptions.Top;
        RawImage[] systemIcons = new RawImage[5];
        for (int index = 0; index < systemIcons.Length; index++)
        {
            RawImage icon = CreateImage(
                "System " + index,
                panel.transform,
                new RectInt(10 + index * 27, 103, 22, 15)
            );
            icon.enabled = false;
            icon.raycastTarget = true;
            icon.gameObject.AddComponent<HoverTooltipRegion>();
            systemIcons[index] = icon;
        }
        CreatePersonnelList(view, panel.transform);
        Image hull = CreateGauge("Hull", panel.transform, new RectInt(34, 81, 37, 10));
        Image shields = CreateGauge("Shields", panel.transform, new RectInt(103, 81, 37, 10));
        TextMeshProUGUI status = CreateLabel("Loading", viewport.transform, "Preparing battle…", 8);
        status.alignment = TextAlignmentOptions.Center;
        RawImage stationCharge = CreateImage("Station charge", frame, new RectInt(474, 0, 166, 25));
        stationCharge.enabled = false;
        Image stationChargeBar = CreateGauge(
            "Charge",
            stationCharge.transform,
            new RectInt(34, 9, 95, 6)
        );
        stationChargeBar.color = Color.green;
        stationChargeBar.transform.parent.GetComponent<Image>().color = Color.blue;
        BindControls(view, frame);
        TacticalCombatRenderer renderer = CreateRig(root.transform);
        Assign(view, "_frame", frame);
        Assign(view, "_frameImage", frameImage);
        Assign(view, "_objectHeader", objectHeader);
        Assign(view, "_fighterHeader", fighterHeader);
        Assign(view, "_panelImage", panel);
        Assign(view, "_diagram", diagram);
        Assign(view, "_objectPreview", objectPreview);
        Assign(view, "_fighterPreview", fighterPreview);
        Assign(view, "_assignment", assignment);
        Assign(view, "_orders", orders);
        Assign(view, "_tactics", tactics);
        Assign(view, "_fighterCounts", fighterCounts);
        SerializedObject iconOwner = new SerializedObject(view);
        SerializedProperty iconBindings = iconOwner.FindProperty("_systemIcons");
        iconBindings.arraySize = systemIcons.Length;
        for (int index = 0; index < systemIcons.Length; index++)
            iconBindings.GetArrayElementAtIndex(index).objectReferenceValue = systemIcons[index];
        iconOwner.ApplyModifiedPropertiesWithoutUndo();
        Assign(view, "_hullBar", hull);
        Assign(view, "_shieldBar", shields);
        Assign(view, "_stationCharge", stationCharge);
        Assign(view, "_stationChargeBar", stationChargeBar);
        Assign(view, "_viewport", viewport);
        Assign(view, "_background", background);
        Assign(view, "_status", status);
        Assign(view, "_selection", selection);
        Assign(view, "_battleRenderer", renderer);
        Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
        CommonUIPrefabBuilder.BindLocalizedLabels(root);
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
    }

    /// <summary>
    /// Authors the single row of embarked personnel and the slider below it.
    /// </summary>
    /// <param name="view">The owner of the shared ship inspection panel.</param>
    /// <param name="parent">The right panel containing the portrait recess.</param>
    private static void CreatePersonnelList(TacticalCombatView view, Transform parent)
    {
        RectTransform root = CreateRect("Personnel", parent);
        UILayout.SetSourceRect(root, 13, 126, 124, 45);
        RectTransform viewport = CreateRect("Viewport", root);
        // The blue grid starts two pixels inside the scrollbar's left edge.
        UILayout.SetSourceRect(viewport, 2, 0, 122, 32);
        viewport.gameObject.AddComponent<Image>().color = Color.clear;
        viewport.gameObject.AddComponent<RectMask2D>();
        RectTransform content = CreateRect("Portraits", viewport);
        UILayout.SetSourceRect(content, 0, 0, 0, 32);
        RawImage portrait = CreateImage("Portrait", content, new RectInt(0, 0, 32, 32));
        portrait.gameObject.SetActive(false);

        RectTransform bar = CreateRect("Scrollbar", root);
        UILayout.SetSourceRect(bar, 0, 33, 124, 12);
        RectTransform track = CreateRect("Track", bar);
        UILayout.SetSourceRect(track, 20, 2, 84, 9);
        track.gameObject.AddComponent<Image>().color = Color.black;
        RectTransform handle = CreateRect("Handle", track);
        handle.offsetMin = Vector2.up;
        Image grip = handle.gameObject.AddComponent<Image>();
        grip.type = Image.Type.Sliced;
        TacticalPersonnelScrollbar scrollbar =
            bar.gameObject.AddComponent<TacticalPersonnelScrollbar>();
        scrollbar.targetGraphic = grip;
        scrollbar.handleRect = handle;
        scrollbar.direction = Scrollbar.Direction.LeftToRight;
        scrollbar.transition = Selectable.Transition.None;
        scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };
        Assign(scrollbar, "_left", CreateScrollArrow("Left", bar, 0));
        Assign(scrollbar, "_right", CreateScrollArrow("Right", bar, 104));

        ScrollRect list = root.gameObject.AddComponent<ScrollRect>();
        Assign(scrollbar, "_row", list);
        list.viewport = viewport;
        list.content = content;
        list.vertical = false;
        list.inertia = false;
        list.movementType = ScrollRect.MovementType.Clamped;
        // Wheel-down must move the portraits left to reveal the next passenger.
        list.scrollSensitivity = -portrait.rectTransform.rect.width;
        list.horizontalScrollbar = scrollbar;
        list.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        Assign(view, "_personnel", list);
        Assign(view, "_portraitTemplate", portrait);
        root.gameObject.SetActive(false);
    }

    /// <summary>
    /// Places one end button beside the passenger scrollbar track.
    /// </summary>
    /// <param name="name">The arrow's direction.</param>
    /// <param name="parent">The scrollbar containing the button.</param>
    /// <param name="x">The left edge in panel coordinates.</param>
    /// <returns>The button's pointer target.</returns>
    private static Image CreateScrollArrow(string name, Transform parent, int x)
    {
        RectTransform arrow = CreateRect(name, parent);
        UILayout.SetSourceRect(arrow, x, 2, 20, 8);
        return arrow.gameObject.AddComponent<Image>();
    }

    /// <summary>
    /// Authors the frame's fixed categories, camera controls, and contextual right-panel buttons.
    /// </summary>
    /// <param name="view">The generated view.</param>
    /// <param name="frame">The fixed-aspect source-space frame.</param>
    private static void BindControls(TacticalCombatView view, RectTransform frame)
    {
        Dictionary<TacticalCombatHudPanel, Transform> parents = new()
        {
            [TacticalCombatHudPanel.Frame] = frame,
        };
        SerializedObject serialized = new SerializedObject(view);
        SerializedProperty panels = serialized.FindProperty("_panels");
        panels.arraySize = 8;
        for (int index = 0; index < 8; index++)
        {
            TacticalCombatHudPanel kind = (TacticalCombatHudPanel)(index + 1);
            RectTransform root = CreateRect(kind.ToString(), frame);
            UILayout.SetSourceRect(root, 482, 28, 149, 236);
            parents[kind] = root;
            SerializedProperty binding = panels.GetArrayElementAtIndex(index);
            binding.FindPropertyRelative("Panel").enumValueIndex = (int)kind;
            binding.FindPropertyRelative("Root").objectReferenceValue = root.gameObject;
        }
        Transform confirmation = parents[TacticalCombatHudPanel.WithdrawalConfirmation];
        CreateWithdrawalLabel(
            "Withdrawal title",
            confirmation,
            "Withdraw Confirmation",
            new Vector2Int(20, 28)
        );
        CreateWithdrawalLabel(
            "Withdrawal question",
            confirmation,
            "Are you sure you wish to\norder a fleet withdraw?",
            new Vector2Int(14, 92)
        );
        SerializedProperty controls = serialized.FindProperty("_controls");
        controls.arraySize = TacticalCombatHudLayout.Controls.Count;
        for (int index = 0; index < controls.arraySize; index++)
        {
            TacticalCombatHudControl definition = TacticalCombatHudLayout.Controls[index];
            RectTransform rect = CreateRect(
                definition.Control.ToString(),
                parents[definition.Panel]
            );
            RectInt bounds = definition.Bounds;
            UILayout.SetSourceRect(rect, bounds.x, bounds.y, bounds.width, bounds.height);
            Image image = rect.gameObject.AddComponent<Image>();
            image.enabled = false;
            TacticalCombatHudButton button =
                rect.gameObject.AddComponent<TacticalCombatHudButton>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.SpriteSwap;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.SetRepeatInterval(definition.RepeatMilliseconds);
            TextMeshProUGUI label = null;
            if (definition.Label != null)
            {
                label = CreateLabel("Label", rect, definition.Label, 8);
                label.alignment = TextAlignmentOptions.Center;
            }
            SerializedProperty binding = controls.GetArrayElementAtIndex(index);
            binding.FindPropertyRelative("Control").enumValueIndex = (int)definition.Control;
            binding.FindPropertyRelative("Panel").enumValueIndex = (int)definition.Panel;
            binding.FindPropertyRelative("Button").objectReferenceValue = button;
            binding.FindPropertyRelative("ArtworkKey").stringValue = definition.ArtworkKey;
            binding.FindPropertyRelative("BitmapHitTest").boolValue = definition.BitmapHitTest;
            binding.FindPropertyRelative("Label").objectReferenceValue = label;
            binding.FindPropertyRelative("Tooltip").stringValue = definition.Tooltip;
            if (definition.Panel != TacticalCombatHudPanel.Frame)
                bounds.position += new Vector2Int(482, 28);
            binding.FindPropertyRelative("SourceBounds").rectIntValue = bounds;
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Fits plain text within its authored panel bounds.
    /// </summary>
    /// <param name="name">The hierarchy name.</param>
    /// <param name="parent">The owning panel.</param>
    /// <param name="bounds">The fixed panel-space rectangle.</param>
    /// <param name="text">The initial label text.</param>
    /// <param name="size">The maximum font size.</param>
    /// <returns>The authored white panel text.</returns>
    private static TextMeshProUGUI CreatePanelLabel(
        string name,
        Transform parent,
        RectInt bounds,
        string text = "",
        float size = 12
    )
    {
        TextMeshProUGUI label = CreateLabel(name, parent, text, size);
        UILayout.SetSourceRect(
            label.rectTransform,
            bounds.x,
            bounds.y,
            bounds.width,
            bounds.height
        );
        label.alignment = TextAlignmentOptions.TopLeft;
        label.fontStyle = FontStyles.Normal;
        label.richText = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.enableAutoSizing = true;
        label.fontSizeMin = 7;
        label.fontSizeMax = size;
        label.overflowMode = TextOverflowModes.Truncate;
        return label;
    }

    /// <summary>
    /// Keeps the withdrawal text within the panel at its fixed origin.
    /// </summary>
    /// <param name="name">The hierarchy name.</param>
    /// <param name="parent">The confirmation surface.</param>
    /// <param name="text">The authored title or explicit two-line question.</param>
    /// <param name="origin">The text block's panel-space top-left coordinate.</param>
    private static void CreateWithdrawalLabel(
        string name,
        Transform parent,
        string text,
        Vector2Int origin
    )
    {
        CreatePanelLabel(
            name,
            parent,
            new RectInt(
                origin.x,
                origin.y,
                TacticalCombatHudLayout.RightPanel.width - origin.x,
                TacticalCombatHudLayout.RightPanel.height - origin.y
            ),
            text,
            14
        );
    }

    /// <summary>
    /// Authors an addressed image surface at a fixed source-space rectangle.
    /// </summary>
    /// <param name="name">The hierarchy name.</param>
    /// <param name="parent">The source-space parent.</param>
    /// <param name="bounds">The authored pixel rectangle.</param>
    /// <returns>The noninteractive image surface.</returns>
    private static RawImage CreateImage(string name, Transform parent, RectInt bounds)
    {
        RectTransform rect = CreateRect(name, parent);
        UILayout.SetSourceRect(rect, bounds.x, bounds.y, bounds.width, bounds.height);
        RawImage image = rect.gameObject.AddComponent<RawImage>();
        image.raycastTarget = false;
        return image;
    }

    /// <summary>
    /// Authors one horizontal blue status gauge over its red remainder inside the inspection panel.
    /// </summary>
    /// <param name="name">The gauge's hierarchy name.</param>
    /// <param name="parent">The owning panel.</param>
    /// <param name="bounds">The gauge's pixel bounds.</param>
    /// <returns>The current-value fill image.</returns>
    private static Image CreateGauge(string name, Transform parent, RectInt bounds)
    {
        RectTransform rect = CreateRect(name, parent);
        UILayout.SetSourceRect(rect, bounds.x, bounds.y, bounds.width, bounds.height);
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = Color.red;
        background.raycastTarget = false;
        RectTransform fill = CreateRect("Value", rect);
        Image image = fill.gameObject.AddComponent<Image>();
        image.color = Color.blue;
        image.raycastTarget = false;
        return image;
    }

    /// <summary>
    /// Authors world-space camera and lighting independently of the UI canvas scale.
    /// </summary>
    /// <param name="parent">The owned prefab root.</param>
    /// <returns>The configured battle renderer.</returns>
    private static TacticalCombatRenderer CreateRig(Transform parent)
    {
        GameObject rig = new GameObject("BattleRig", typeof(TacticalCombatRenderer));
        rig.transform.SetParent(parent, false);
        rig.transform.position = new Vector3(16000, 16000, 16000);
        GameObject models = new GameObject("Models");
        models.transform.SetParent(rig.transform, false);
        GameObject cameraObject = new GameObject("Camera", typeof(Camera));
        cameraObject.transform.SetParent(rig.transform, false);
        Camera camera = cameraObject.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0, 0, 0, 0);
        camera.cullingMask = 1 << PresentationLayers.TacticalCombat;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 3000;
        camera.fieldOfView = 45;
        UrpRenderTargetBuilder.ConfigureCamera(
            camera,
            ambientColor: new Color(0.212f, 0.227f, 0.259f).linear
        );
        GameObject lightObject = new GameObject("KeyLight", typeof(Light));
        lightObject.transform.SetParent(rig.transform, false);
        lightObject.transform.localRotation = Quaternion.Euler(35, -30, 0);
        Light light = lightObject.GetComponent<Light>();
        light.type = LightType.Directional;
        light.cullingMask = 1 << PresentationLayers.TacticalCombat;
        light.shadows = LightShadows.None;
        UrpRenderTargetBuilder.ConfigureLight(light, 0.75f);
        TacticalCombatRenderer renderer = rig.GetComponent<TacticalCombatRenderer>();
        Skybox backdrop = cameraObject.AddComponent<Skybox>();
        backdrop.enabled = false;
        backdrop.material = AssetDatabase.LoadAssetAtPath<Material>(
            "Assets/Settings/Rendering/BattleBackdrop.mat"
        );
        Assign(renderer, "_backdrop", backdrop);
        Assign(renderer, "_battleCamera", camera);
        Assign(renderer, "_modelRoot", models.transform);
        Assign(renderer, "_fighterShader", Shader.Find("Rebellion/Tactical fighter"));
        return renderer;
    }

    /// <summary>
    /// Creates a stretching UI rectangle.
    /// </summary>
    /// <param name="name">The object name.</param>
    /// <param name="parent">The owning UI parent.</param>
    /// <returns>The authored rectangle.</returns>
    private static RectTransform CreateRect(string name, Transform parent)
    {
        GameObject child = new GameObject(name, typeof(RectTransform));
        child.transform.SetParent(parent, false);
        RectTransform rect = child.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    /// <summary>
    /// Creates a sentence-case tactical label.
    /// </summary>
    /// <param name="name">The object name.</param>
    /// <param name="parent">The owning UI parent.</param>
    /// <param name="text">The authored text.</param>
    /// <param name="size">The reference font size.</param>
    /// <returns>The generated text component.</returns>
    private static TextMeshProUGUI CreateLabel(
        string name,
        Transform parent,
        string text,
        float size
    )
    {
        RectTransform rect = CreateRect(name, parent);
        TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = TMP_Settings.defaultFontAsset;
        label.text = text;
        label.fontSize = size;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.raycastTarget = false;
        return label;
    }

    /// <summary>
    /// Writes an explicit generated component reference.
    /// </summary>
    /// <param name="target">The generated component.</param>
    /// <param name="property">The serialized field name.</param>
    /// <param name="value">The authored reference.</param>
    private static void Assign(Object target, string property, Object value)
    {
        SerializedObject serialized = new SerializedObject(target);
        serialized.FindProperty(property).objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
}
