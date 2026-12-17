using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.Video;

/// <summary>
/// Generates the boot scene and the runtime cutscene presentation assets it consumes.
/// </summary>
public static class BootPrefabBuilder
{
    private const string _bootPrefabPath = "Assets/Prefabs/UI/Boot/BootRoot.prefab";
    private const string _bootScenePath = "Assets/Scenes/BootScene.unity";
    private const string _cutscenePrefabPath = "Assets/Resources/UI/CutscenePlayer.prefab";

    /// <summary>
    /// Rebuilds the complete boot asset graph from code.
    /// </summary>
    public static void Rebuild()
    {
        BuildCutscenePrefab();
        BuildBootPrefab();
        SceneBuilder.Build(_bootScenePath, _bootPrefabPath, "BootRoot");
    }

    /// <summary>
    /// Authors the self-contained overlay used for one cutscene playback request.
    /// </summary>
    private static void BuildCutscenePrefab()
    {
        GameObject root = new GameObject(
            "CutscenePlayer",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(VideoPlayer),
            typeof(AudioSource),
            typeof(CutscenePlayer)
        );
        try
        {
            RectTransform rootRect = root.GetComponent<RectTransform>();
            FillParent(rootRect);

            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;

            Image background = root.GetComponent<Image>();
            background.color = Color.black;
            background.raycastTarget = false;

            VideoPlayer videoPlayer = root.GetComponent<VideoPlayer>();
            videoPlayer.playOnAwake = false;
            videoPlayer.isLooping = false;
            videoPlayer.skipOnDrop = true;
            videoPlayer.waitForFirstFrame = true;
            videoPlayer.renderMode = VideoRenderMode.APIOnly;
            videoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;

            AudioSource audioSource = root.GetComponent<AudioSource>();
            audioSource.playOnAwake = false;

            GameObject screenObject = new GameObject(
                "VideoScreenImage",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(RawImage),
                typeof(AspectRatioFitter)
            );
            RectTransform screenRect = screenObject.GetComponent<RectTransform>();
            screenRect.SetParent(rootRect, false);
            FillParent(screenRect);
            RawImage screen = screenObject.GetComponent<RawImage>();
            screen.color = Color.white;
            screen.raycastTarget = true;
            AspectRatioFitter screenAspect = screen.GetComponent<AspectRatioFitter>();
            screenAspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;

            CutscenePlayer player = root.GetComponent<CutscenePlayer>();
            AssignReference(player, "screen", screen);
            AssignReference(player, "videoPlayer", videoPlayer);
            AssignReference(player, "audioSource", audioSource);

            SavePrefab(root, _cutscenePrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// Authors the complete root used by the generated boot scene.
    /// </summary>
    private static void BuildBootPrefab()
    {
        GameObject root = new GameObject("BootRoot");
        try
        {
            GameObject controllers = new GameObject("Controllers");
            controllers.transform.SetParent(root.transform, false);
            BootController controller = controllers.AddComponent<BootController>();
            GameObject consent = new GameObject(
                "CodeConsent",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster)
            );
            consent.transform.SetParent(root.transform, false);
            consent.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = consent.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(853.3333f, 480f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            ConfirmationDialogView prompt = CommonUIPrefabBuilder.InstantiateConfirmationDialog(
                consent.transform
            );
            prompt.gameObject.SetActive(false);
            AssignReference(controller, "codeConsent", prompt);

            GameObject cameraObject = new GameObject(
                "Main Camera",
                typeof(Camera),
                typeof(AudioListener)
            );
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(root.transform, false);
            cameraObject.transform.localPosition = new Vector3(0f, 0f, -10f);
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.orthographic = true;
            camera.depth = -1f;

            GameObject eventSystem = new GameObject(
                "EventSystem",
                typeof(EventSystem),
                typeof(QueuedMouseInputModule)
            );
            eventSystem.transform.SetParent(root.transform, false);

            SavePrefab(root, _bootPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// Assigns one private serialized object reference.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <param name="propertyName">The property name.</param>
    /// <param name="value">The value.</param>
    private static void AssignReference(
        UnityEngine.Object target,
        string propertyName,
        UnityEngine.Object value
    )
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = serializedObject.FindProperty(propertyName);
        if (property == null)
            throw new InvalidOperationException(
                $"{target.GetType().Name}.{propertyName} is not serialized."
            );

        property.objectReferenceValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Makes a generated rectangle cover its parent canvas.
    /// </summary>
    /// <param name="rect">The rect.</param>
    private static void FillParent(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
    }

    /// <summary>
    /// Saves one generated prefab and verifies the result.
    /// </summary>
    /// <param name="root">The root.</param>
    /// <param name="path">The path.</param>
    /// <returns>The result of save prefab.</returns>
    private static GameObject SavePrefab(GameObject root, string path)
    {
        EnsureDirectory(path);
        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
        if (!success || saved == null)
            throw new IOException($"Could not generate prefab: {path}");

        return saved;
    }

    /// <summary>
    /// Creates the destination directory for a generated asset when needed.
    /// </summary>
    /// <param name="assetPath">The asset path.</param>
    private static void EnsureDirectory(string assetPath)
    {
        string directory = Path.GetDirectoryName(assetPath);
        if (string.IsNullOrEmpty(directory))
            throw new InvalidOperationException($"Asset path has no directory: {assetPath}");

        Directory.CreateDirectory(directory);
    }
}
