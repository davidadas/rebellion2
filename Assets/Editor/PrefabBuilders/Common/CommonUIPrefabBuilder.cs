using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Authors reusable controls consumed by generated application UI.
/// </summary>
public static class CommonUIPrefabBuilder
{
    private const string _scrollAreaPrefabPath = "Assets/Prefabs/UI/Common/ScrollArea.prefab";
    private const string _textInputPrefabPath = "Assets/Prefabs/UI/Common/TextInput.prefab";
    private const string _confirmationDialogPrefabPath =
        "Assets/Prefabs/UI/Common/ConfirmationDialog.prefab";
    private const string _confirmationDialogTexturePath =
        "Application/Common/UI/ui_common_confirmation_dialog.png";
    private const string _acknowledgmentDialogTexturePath =
        "Application/Common/UI/ui_common_acknowledgment_dialog.png";
    private const string _confirmationYesTexturePath =
        "Application/Common/UI/ui_common_confirmation_yes_button.png";
    private const string _confirmationYesPressedTexturePath =
        "Application/Common/UI/ui_common_confirmation_yes_button_pressed.png";
    private const string _confirmationNoTexturePath =
        "Application/Common/UI/ui_common_confirmation_no_button.png";
    private const string _confirmationNoPressedTexturePath =
        "Application/Common/UI/ui_common_confirmation_no_button_pressed.png";
    private const string _scrollUpTexturePath =
        "Application/Strategy/UI/Controls/ui_strategyview_scrollbar_arrow_up.png";
    private const string _scrollDownTexturePath =
        "Application/Strategy/UI/Controls/ui_strategyview_scrollbar_arrow_pressed_2.png";
    private const string _scrollHandleTexturePath =
        "Application/Strategy/UI/Controls/ui_strategyview_scrollbar_middle.png";
    private const int _defaultScrollbarWidth = 13;
    private const int _defaultArrowHeight = 9;
    private const int _defaultInputWidth = 3;
    private const int _defaultControlHeight = 1;
    private const int _confirmationSurfaceWidth = 640;
    private const int _confirmationSurfaceHeight = 480;

    /// <summary>
    /// Captures prefab labels before presenters and players can supply runtime text.
    /// </summary>
    /// <param name="root">The generated control or screen to prepare.</param>
    internal static void BindLocalizedLabels(GameObject root)
    {
        foreach (TMP_Text label in root.GetComponentsInChildren<TMP_Text>(true))
        {
            if (string.IsNullOrWhiteSpace(label.text))
                continue;
            TMP_InputField input = label.GetComponentInParent<TMP_InputField>(true);
            if (input != null && input.textComponent == label)
                continue;
            TMP_Dropdown dropdown = label.GetComponentInParent<TMP_Dropdown>(true);
            if (dropdown != null && (dropdown.captionText == label || dropdown.itemText == label))
                continue;
            if (!label.TryGetComponent(out LocalizedLabel binding))
                binding = label.gameObject.AddComponent<LocalizedLabel>();
            binding.Bind(label);
        }
    }

    /// <summary>
    /// Rebuilds every reusable generated control prefab.
    /// </summary>
    public static void RebuildSharedControlPrefabs()
    {
        BuildScrollAreaPrefab();
        BuildTextInputPrefab();
        BuildConfirmationDialogPrefab();
        SortableRowPrefabBuilder.Rebuild();
        MenuPrefabBuilder.RebuildSharedPrefabs();
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(
            _textInputPrefabPath,
            ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate
        );
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    }

    /// <summary>
    /// Instantiates a shared scroll control and delegates its internal geometry to its view.
    /// </summary>
    /// <param name="prefabPath">The canonical control or a themed variant.</param>
    /// <param name="parent">The owning feature's transform.</param>
    /// <param name="name">The instance name.</param>
    /// <param name="bounds">The root rectangle in source units.</param>
    /// <param name="viewportBounds">The viewport rectangle relative to the root.</param>
    /// <param name="scrollbarBounds">The scrollbar rectangle relative to the root.</param>
    /// <param name="contentRoot">The container receiving feature content.</param>
    /// <returns>The configured shared control.</returns>
    internal static ScrollAreaView CreateScrollAreaView(
        string prefabPath,
        Transform parent,
        string name,
        RectInt bounds,
        RectInt viewportBounds,
        RectInt scrollbarBounds,
        out RectTransform contentRoot
    )
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
            throw new MissingReferenceException(prefabPath);

        GameObject root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        root.name = name;
        root.SetActive(false);
        ScrollAreaView view = root.GetComponent<ScrollAreaView>();
        if (view == null)
            throw new MissingReferenceException($"{prefabPath}/ScrollAreaView is missing.");

        SetSourceRect(
            root.GetComponent<RectTransform>(),
            bounds.x,
            bounds.y,
            bounds.width,
            bounds.height
        );
        view.enabled = true;
        view.SetLayout(
            viewportBounds.position,
            viewportBounds.size,
            scrollbarBounds.position,
            scrollbarBounds.size
        );
        contentRoot = view.ContentRoot;
        root.SetActive(true);
        return view;
    }

    /// <summary>
    /// Authors the canonical scroll-area hierarchy and serialized control references.
    /// </summary>
    /// <returns>The saved scroll-area prefab root.</returns>
    private static GameObject BuildScrollAreaPrefab()
    {
        int scrollbarHeight = _defaultArrowHeight * 2;
        GameObject root = CreateRectObject("ScrollArea");
        SetSourceRect(root.GetComponent<RectTransform>(), 0, 0, 1, 1);
        ScrollAreaView view = root.AddComponent<ScrollAreaView>();
        view.enabled = true;

        GameObject scrollObject = CreateRectObject("ScrollRect", root.transform);
        ScrollRect scrollRect = scrollObject.AddComponent<ScrollRect>();
        ScrollAreaDragRelay dragRelay = scrollObject.AddComponent<ScrollAreaDragRelay>();
        dragRelay.enabled = true;
        SetSourceRect(scrollObject.GetComponent<RectTransform>(), 0, 0, 1, 1);
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        scrollRect.inertia = false;

        GameObject viewport = CreateRectObject("Viewport", scrollObject.transform);
        viewport.AddComponent<RectMask2D>();
        Image viewportImage = viewport.AddComponent<Image>();
        RectTransform viewportRect = viewport.GetComponent<RectTransform>();
        SetSourceRect(viewportRect, 0, 0, 1, 1);
        viewportImage.color = Color.clear;
        viewportImage.raycastTarget = true;

        GameObject content = CreateRectObject("Content", viewport.transform);
        RectTransform contentRoot = content.GetComponent<RectTransform>();
        SetSourceRect(contentRoot, 0, 0, 1, 1);
        scrollRect.viewport = viewportRect;
        scrollRect.content = contentRoot;

        GameObject scrollbarObject = CreateRectObject("Scrollbar", root.transform);
        Image scrollbarBackground = scrollbarObject.AddComponent<Image>();
        Scrollbar scrollbar = scrollbarObject.AddComponent<Scrollbar>();
        SetSourceRect(
            scrollbarObject.GetComponent<RectTransform>(),
            0,
            0,
            _defaultScrollbarWidth,
            scrollbarHeight
        );
        scrollbarBackground.color = Color.clear;
        scrollbarBackground.raycastTarget = true;
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scrollbar.value = 1f;
        scrollbar.transition = Selectable.Transition.None;

        GameObject track = CreateRectObject("TrackBackgroundImage", scrollbarObject.transform);
        Image trackBackground = track.AddComponent<Image>();
        trackBackground.color = Color.black;
        SetSourceRect(
            track.GetComponent<RectTransform>(),
            0,
            _defaultArrowHeight,
            _defaultScrollbarWidth,
            0
        );

        RawImage scrollUpImage = CreateRawImage(
            "ScrollUpButtonImage",
            scrollbarObject.transform,
            _scrollUpTexturePath
        );
        AttachTextureBinding(scrollUpImage, _scrollUpTexturePath);
        SetSourceRect(
            scrollUpImage.rectTransform,
            0,
            0,
            _defaultScrollbarWidth,
            _defaultArrowHeight
        );
        scrollUpImage.raycastTarget = true;
        Button scrollUpButton = CreateButton(scrollUpImage);

        RawImage scrollDownImage = CreateRawImage(
            "ScrollDownButtonImage",
            scrollbarObject.transform,
            _scrollDownTexturePath
        );
        AttachTextureBinding(scrollDownImage, _scrollDownTexturePath);
        SetSourceRect(
            scrollDownImage.rectTransform,
            0,
            _defaultArrowHeight,
            _defaultScrollbarWidth,
            _defaultArrowHeight
        );
        scrollDownImage.raycastTarget = true;
        Button scrollDownButton = CreateButton(scrollDownImage);

        GameObject slidingArea = CreateRectObject("SlidingArea", scrollbarObject.transform);
        RectTransform slidingAreaRoot = slidingArea.GetComponent<RectTransform>();
        SetSourceRect(slidingAreaRoot, 0, _defaultArrowHeight, _defaultScrollbarWidth, 0);
        RawImage handleImage = CreateRawImage(
            "Handle",
            slidingArea.transform,
            _scrollHandleTexturePath
        );
        AttachTextureBinding(handleImage, _scrollHandleTexturePath);
        FillParent(handleImage.rectTransform);
        handleImage.raycastTarget = true;
        scrollbar.handleRect = handleImage.rectTransform;
        scrollbar.targetGraphic = handleImage;
        scrollRect.verticalScrollbar = scrollbar;
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        AssignReference(view, "scrollRect", scrollRect);
        AssignReference(view, "contentRoot", contentRoot);
        AssignReference(view, "scrollbar", scrollbar);
        AssignReference(view, "trackBackgroundRoot", track.transform as RectTransform);
        AssignReference(view, "slidingAreaRoot", slidingAreaRoot);
        AssignReference(view, "scrollUpButton", scrollUpButton);
        AssignReference(view, "scrollDownButton", scrollDownButton);
        AssignReference(view, "dragRelay", dragRelay);

        return SavePrefab(root, _scrollAreaPrefabPath);
    }

    /// <summary>
    /// Authors the canonical transparent single-line TMP input hierarchy.
    /// </summary>
    /// <returns>The saved text-input prefab root.</returns>
    private static GameObject BuildTextInputPrefab()
    {
        GameObject root = CreateRectObject("TextInput");
        root.AddComponent<CanvasRenderer>();
        Image image = root.AddComponent<Image>();
        TMP_InputField input = root.AddComponent<MenuInputField>();
        input.enabled = true;
        SetSourceRect(
            root.GetComponent<RectTransform>(),
            0,
            0,
            _defaultInputWidth,
            _defaultControlHeight
        );
        image.color = Color.clear;
        image.raycastTarget = true;

        GameObject viewportObject = CreateRectObject("TextViewport", root.transform);
        RectTransform viewport = viewportObject.GetComponent<RectTransform>();
        FillParent(viewport);
        viewportObject.AddComponent<RectMask2D>();

        TextMeshProUGUI text = CreateInputText("Text", viewport, string.Empty);
        TextMeshProUGUI placeholder = CreateInputText("Placeholder", viewport, string.Empty);
        SetSourceRect(text.rectTransform, 2, 1, 1, _defaultControlHeight - 2);
        SetSourceRect(placeholder.rectTransform, 2, 1, 1, _defaultControlHeight - 2);

        input.targetGraphic = image;
        input.transition = Selectable.Transition.None;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = placeholder;

        return SavePrefab(root, _textInputPrefabPath);
    }

    /// <summary>
    /// Creates a top-left anchored RectTransform GameObject.
    /// </summary>
    /// <param name="name">The GameObject name.</param>
    /// <param name="parent">The optional parent transform.</param>
    /// <returns>The created GameObject.</returns>
    private static GameObject CreateRectObject(string name, Transform parent = null)
    {
        GameObject gameObject = new GameObject(name, typeof(RectTransform));
        if (parent != null)
            gameObject.transform.SetParent(parent, false);
        return gameObject;
    }

    /// <summary>
    /// Creates a RawImage using one required texture asset.
    /// </summary>
    /// <param name="name">The image GameObject name.</param>
    /// <param name="parent">The image parent transform.</param>
    /// <param name="texturePath">The texture asset path.</param>
    /// <returns>The created RawImage.</returns>
    private static RawImage CreateRawImage(string name, Transform parent, string texturePath)
    {
        GameObject imageObject = CreateRectObject(name, parent);
        imageObject.AddComponent<CanvasRenderer>();
        RawImage image = imageObject.AddComponent<RawImage>();
        image.texture = LoadRequiredTexture(texturePath);
        image.raycastTarget = false;
        return image;
    }

    /// <summary>
    /// Attaches a runtime binding that restores a raw image from installation content.
    /// </summary>
    /// <param name="image">The raw image restored at runtime.</param>
    /// <param name="texturePath">The authored content texture path.</param>
    private static void AttachTextureBinding(RawImage image, string texturePath)
    {
        ContentTextureBinding binding = image.gameObject.AddComponent<ContentTextureBinding>();
        binding.SetAddress(ToContentAddress(texturePath));
    }

    /// <summary>
    /// Converts an authored texture path to the extension-free address used by runtime content.
    /// </summary>
    /// <param name="texturePath">The authored content texture path.</param>
    /// <returns>The corresponding runtime content address.</returns>
    private static string ToContentAddress(string texturePath)
    {
        int separatorIndex = texturePath.LastIndexOf('/');
        int extensionIndex = texturePath.LastIndexOf('.');
        return extensionIndex > separatorIndex ? texturePath[..extensionIndex] : texturePath;
    }

    /// <summary>
    /// Authors a RawImage-backed button and its explicitly serialized pressed-state visual.
    /// </summary>
    /// <param name="image">The button's target image.</param>
    /// <returns>The configured button.</returns>
    private static Button CreateButton(RawImage image)
    {
        image.raycastTarget = true;
        Button button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.None;

        RawImagePressVisual pressVisual = image.gameObject.AddComponent<RawImagePressVisual>();
        pressVisual.enabled = true;
        AssignReference(pressVisual, "image", image);
        AssignReference(pressVisual, "button", button);
        pressVisual.SetTextures(image.texture, null);
        ConvertToPressVisualBinding(image.gameObject);
        return button;
    }

    /// <summary>
    /// Transfers a button image's runtime texture address to its pressed-state visual.
    /// </summary>
    /// <param name="target">The button carrying the image and pressed-state visual.</param>
    private static void ConvertToPressVisualBinding(GameObject target)
    {
        ContentTextureBinding textureBinding = target.GetComponent<ContentTextureBinding>();
        if (textureBinding == null)
            return;

        ContentPressVisualBinding pressBinding =
            target.GetComponent<ContentPressVisualBinding>()
            ?? target.AddComponent<ContentPressVisualBinding>();
        pressBinding.SetAddresses(textureBinding.Address, null);
        UnityEngine.Object.DestroyImmediate(textureBinding);
    }

    /// <summary>
    /// Creates one input text child with the established TMP and shadow styling.
    /// </summary>
    /// <param name="name">The text GameObject name.</param>
    /// <param name="parent">The text parent transform.</param>
    /// <param name="content">The initial text content.</param>
    /// <returns>The created TMP component.</returns>
    private static TextMeshProUGUI CreateInputText(string name, Transform parent, string content)
    {
        GameObject textObject = CreateRectObject(name, parent);
        textObject.AddComponent<CanvasRenderer>();
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        Shadow shadow = textObject.AddComponent<Shadow>();

        text.text = content;
        text.color = Color.white;
        text.fontSize = 12;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        shadow.effectColor = Color.black;
        shadow.effectDistance = new Vector2(1f, -1f);
        return text;
    }

    /// <summary>
    /// Loads a required texture asset.
    /// </summary>
    /// <param name="path">The texture asset path.</param>
    /// <returns>The loaded texture.</returns>
    private static Texture2D LoadRequiredTexture(string path)
    {
        return ContentPackEditor.Assets.GetTexture(path);
    }

    /// <summary>
    /// Assigns one private serialized object reference without relying on runtime reflection.
    /// </summary>
    /// <param name="target">The serialized target.</param>
    /// <param name="propertyName">The serialized property name.</param>
    /// <param name="value">The object reference value.</param>
    private static void AssignReference(
        UnityEngine.Object target,
        string propertyName,
        UnityEngine.Object value
    )
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = serializedObject.FindProperty(propertyName);
        if (property == null)
            throw new MissingMemberException(target.GetType().Name, propertyName);
        property.objectReferenceValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Applies a source-space rectangle to a generated RectTransform.
    /// </summary>
    /// <param name="rect">The target RectTransform.</param>
    /// <param name="x">The source x-coordinate.</param>
    /// <param name="y">The source y-coordinate.</param>
    /// <param name="width">The source width.</param>
    /// <param name="height">The source height.</param>
    private static void SetSourceRect(RectTransform rect, int x, int y, int width, int height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        rect.localScale = Vector3.one;
    }

    /// <summary>
    /// Stretches a RectTransform across its parent without offsets.
    /// </summary>
    /// <param name="rect">The target RectTransform.</param>
    private static void FillParent(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
    }

    /// <summary>
    /// Saves one generated prefab and destroys its temporary authoring hierarchy.
    /// </summary>
    /// <param name="root">The temporary prefab root.</param>
    /// <param name="path">The destination prefab path.</param>
    /// <returns>The saved prefab asset root.</returns>
    private static GameObject SavePrefab(GameObject root, string path)
    {
        string directory = Path.GetDirectoryName(path);
        if (!Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
            AssetDatabase.Refresh();
        }
        CommonUIPrefabBuilder.BindLocalizedLabels(root);
        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
        UnityEngine.Object.DestroyImmediate(root);
        if (!success || saved == null)
            throw new InvalidOperationException($"Failed to save prefab at {path}.");
        return saved;
    }

    /// <summary>
    /// Creates a confirmation dialog under the supplied surface.
    /// </summary>
    /// <param name="parent">The surface that owns the modal dialog.</param>
    /// <returns>The configured confirmation dialog.</returns>
    internal static ConfirmationDialogView InstantiateConfirmationDialog(Transform parent)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            _confirmationDialogPrefabPath
        );
        if (prefab == null)
            throw new MissingReferenceException(_confirmationDialogPrefabPath);

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        ConfirmationDialogView view = instance.GetComponent<ConfirmationDialogView>();
        if (view == null)
            throw new MissingReferenceException("ConfirmationDialogView is missing.");
        return view;
    }

    /// <summary>
    /// Instantiates the shared confirmation window at its authored source size for inspection.
    /// </summary>
    /// <param name="parent">The editor's existing window preview surface.</param>
    internal static void CreateConfirmationArtworkPreview(Transform parent)
    {
        ConfirmationDialogView view = InstantiateConfirmationDialog(parent);
        RectTransform dialogSurface = (RectTransform)view.BackgroundArtwork.transform.parent;
        RectInt bounds = UILayout.GetSourceRect(view.BackgroundArtwork.rectTransform);
        SetSourceRect((RectTransform)view.transform, 0, 0, bounds.width, bounds.height);
        SetSourceRect(
            dialogSurface,
            -bounds.x,
            -bounds.y,
            _confirmationSurfaceWidth,
            _confirmationSurfaceHeight
        );
        view.transform.Find("InputBlocker").gameObject.SetActive(false);
        view.gameObject.SetActive(false);
    }

    /// <summary>
    /// Authors the full-screen confirmation layer shared by scene notices and modal requests.
    /// </summary>
    /// <param name="parent">The scene UI root outside presentation groups concealed during loading.</param>
    /// <param name="windowManager">The scene's existing window manager.</param>
    /// <param name="isMainMenu">Whether acknowledgment occurs after the scene has already returned to the menu.</param>
    /// <returns>The shared native confirmation template for the scene.</returns>
    internal static ConfirmationDialogView CreateSceneConfirmationLayer(
        Transform parent,
        UIWindowManager windowManager,
        bool isMainMenu
    )
    {
        GameObject root = CreateRectObject("SceneConfirmationCanvas", parent);
        FillParent(root.GetComponent<RectTransform>());
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 2000;
        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(853.3333f, 480f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        root.AddComponent<GraphicRaycaster>();
        ConfirmationDialogView template = InstantiateConfirmationDialog(root.transform);
        template.name = "ConfirmationDialogTemplate";
        template.gameObject.AddComponent<UIWindow>();
        SetSourceRect(
            template.GetComponent<RectTransform>(),
            0,
            0,
            _confirmationSurfaceWidth,
            _confirmationSurfaceHeight
        );
        template.gameObject.SetActive(false);

        MultiplayerSessionEndController controller =
            root.AddComponent<MultiplayerSessionEndController>();
        controller.enabled = true;
        AssignReference(controller, "windowManager", windowManager);
        AssignReference(controller, "dialogTemplate", template);
        SerializedObject serialized = new SerializedObject(controller);
        serialized.FindProperty("isMainMenu").boolValue = isMainMenu;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        SaveGameFailureNoticeController persistence =
            root.AddComponent<SaveGameFailureNoticeController>();
        AssignReference(persistence, "windowManager", windowManager);
        AssignReference(persistence, "dialogTemplate", template);
        return template;
    }

    /// <summary>
    /// Authors and saves the canonical confirmation dialog prefab.
    /// </summary>
    /// <returns>The saved confirmation dialog prefab root.</returns>
    private static GameObject BuildConfirmationDialogPrefab()
    {
        GameObject root = new GameObject(
            "ConfirmationDialog",
            typeof(RectTransform),
            typeof(ConfirmationDialogView)
        );
        FillParent(root.GetComponent<RectTransform>());
        ConfirmationDialogView view = root.GetComponent<ConfirmationDialogView>();
        view.enabled = true;

        GameObject blockerObject = CreateRectObject("InputBlocker", root.transform);
        blockerObject.AddComponent<CanvasRenderer>();
        Image blocker = blockerObject.AddComponent<Image>();
        blocker.color = new Color(0f, 0f, 0f, 0.8f);
        blocker.raycastTarget = true;
        FillParent(blocker.rectTransform);

        GameObject dialogSurface = CreateRectObject("DialogSurface", root.transform);
        RectTransform dialogSurfaceRect = dialogSurface.GetComponent<RectTransform>();
        dialogSurfaceRect.anchorMin = new Vector2(0.5f, 0.5f);
        dialogSurfaceRect.anchorMax = new Vector2(0.5f, 0.5f);
        dialogSurfaceRect.pivot = new Vector2(0.5f, 0.5f);
        dialogSurfaceRect.anchoredPosition = Vector2.zero;
        dialogSurfaceRect.sizeDelta = new Vector2(
            _confirmationSurfaceWidth,
            _confirmationSurfaceHeight
        );

        RawImage background = CreateRawImage(
            "BackgroundImage",
            dialogSurface.transform,
            _confirmationDialogTexturePath
        );
        SetSourceRect(background.rectTransform, 114, 150, 412, 176);

        RawImage confirmImage = CreateRawImage(
            "ConfirmButtonImage",
            dialogSurface.transform,
            _confirmationYesTexturePath
        );
        SetSourceRect(confirmImage.rectTransform, 252, 285, 57, 28);
        Button confirmButton = CreateConfirmationButton(
            confirmImage,
            _confirmationYesPressedTexturePath,
            out RawImagePressVisual confirmPressVisual
        );

        RawImage cancelImage = CreateRawImage(
            "CancelButtonImage",
            dialogSurface.transform,
            _confirmationNoTexturePath
        );
        SetSourceRect(cancelImage.rectTransform, 343, 285, 57, 28);
        Button cancelButton = CreateConfirmationButton(
            cancelImage,
            _confirmationNoPressedTexturePath,
            out RawImagePressVisual cancelPressVisual
        );

        TextMeshProUGUI message = CreateInputText(
            "MessageTextField",
            dialogSurface.transform,
            "Are you sure you want to quit?"
        );
        message.color = Color.white;
        message.fontSize = 13;
        message.alignment = TextAlignmentOptions.Center;
        message.textWrappingMode = TextWrappingModes.Normal;
        message.overflowMode = TextOverflowModes.Overflow;
        SetSourceRect(message.rectTransform, 160, 172, 320, 100);

        AssignReference(view, "backgroundImage", background);
        AssignReference(view, "confirmationBackgroundTexture", background.texture);
        AssignReference(
            view,
            "acknowledgmentBackgroundTexture",
            LoadRequiredTexture(_acknowledgmentDialogTexturePath)
        );
        SerializedObject serializedView = new SerializedObject(view);
        serializedView.FindProperty("confirmationButtonPosition").vector2Value = confirmImage
            .rectTransform
            .anchoredPosition;
        serializedView.FindProperty("acknowledgmentButtonPosition").vector2Value = new Vector2(
            290f,
            -284f
        );
        serializedView.ApplyModifiedPropertiesWithoutUndo();
        AssignColor(view, "messageTextColor", Color.white);
        AssignReference(view, "confirmButtonImage", confirmImage);
        AssignReference(view, "confirmButton", confirmButton);
        AssignReference(view, "confirmButtonPressVisual", confirmPressVisual);
        AssignReference(view, "confirmButtonUpTexture", confirmImage.texture);
        AssignReference(
            view,
            "confirmButtonDownTexture",
            LoadRequiredTexture(_confirmationYesPressedTexturePath)
        );
        AssignReference(view, "cancelButtonImage", cancelImage);
        AssignReference(view, "cancelButton", cancelButton);
        AssignReference(view, "cancelButtonPressVisual", cancelPressVisual);
        AssignReference(view, "cancelButtonUpTexture", cancelImage.texture);
        AssignReference(
            view,
            "cancelButtonDownTexture",
            LoadRequiredTexture(_confirmationNoPressedTexturePath)
        );
        AssignReference(view, "messageTextField", message);
        root.SetActive(false);
        InterfaceLayerPrefabBuilder.BindChildren(root.transform, "ConfirmationDialog");
        return SavePrefab(root, _confirmationDialogPrefabPath);
    }

    /// <summary>
    /// Adds the button and pressed-image behavior used by one confirmation choice.
    /// </summary>
    /// <param name="image">The authored image that receives pointer input.</param>
    /// <param name="pressedTexturePath">The project path of the pressed-state texture.</param>
    /// <param name="pressVisual">The configured pressed-image behavior.</param>
    /// <returns>The configured Unity button.</returns>
    private static Button CreateConfirmationButton(
        RawImage image,
        string pressedTexturePath,
        out RawImagePressVisual pressVisual
    )
    {
        image.raycastTarget = true;
        Button button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.None;

        pressVisual = image.gameObject.AddComponent<RawImagePressVisual>();
        pressVisual.enabled = true;
        AssignReference(pressVisual, "image", image);
        AssignReference(pressVisual, "button", button);
        pressVisual.SetTextures(image.texture, LoadRequiredTexture(pressedTexturePath));
        return button;
    }

    /// <summary>
    /// Assigns a serialized color field while authoring a generated prefab.
    /// </summary>
    /// <param name="target">The component containing the serialized field.</param>
    /// <param name="propertyName">The serialized field name.</param>
    /// <param name="value">The color to assign.</param>
    private static void AssignColor(UnityEngine.Object target, string propertyName, Color value)
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = serializedObject.FindProperty(propertyName);
        if (property == null)
            throw new MissingMemberException(target.GetType().Name, propertyName);
        property.colorValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Authors a reusable selection frame that follows its containing control's bounds.
    /// </summary>
    /// <param name="parent">The control to mark as selected.</param>
    /// <returns>The authored selection frame.</returns>
    public static UISelectionFrameView CreateSelectionFrame(RectTransform parent)
    {
        GameObject root = new GameObject("SelectionFrame", typeof(RectTransform));
        root.transform.SetParent(parent, false);
        FillParent(root.GetComponent<RectTransform>());
        UISelectionFrameView view = root.AddComponent<UISelectionFrameView>();
        Image[] edges = new Image[4];
        Vector2[] starts = { new(0, 1), new(0, 0), new(0, 0), new(1, 0) };
        Vector2[] ends = { new(1, 1), new(1, 0), new(0, 1), new(1, 1) };
        Vector2[] minimum = { new(0, -1), Vector2.zero, Vector2.zero, new(-1, 0) };
        Vector2[] maximum = { Vector2.zero, new(0, 1), new(1, 0), Vector2.zero };
        for (int i = 0; i < edges.Length; i++)
        {
            GameObject edge = new GameObject("Edge" + i, typeof(RectTransform), typeof(Image));
            edge.transform.SetParent(root.transform, false);
            RectTransform rect = edge.GetComponent<RectTransform>();
            rect.anchorMin = starts[i];
            rect.anchorMax = ends[i];
            rect.offsetMin = minimum[i];
            rect.offsetMax = maximum[i];
            edges[i] = edge.GetComponent<Image>();
            edges[i].raycastTarget = false;
        }
        SerializedObject serialized = new SerializedObject(view);
        SerializedProperty array = serialized.FindProperty("edges");
        array.arraySize = edges.Length;
        for (int i = 0; i < edges.Length; i++)
            array.GetArrayElementAtIndex(i).objectReferenceValue = edges[i];
        serialized.ApplyModifiedPropertiesWithoutUndo();
        root.SetActive(false);
        return view;
    }
}
