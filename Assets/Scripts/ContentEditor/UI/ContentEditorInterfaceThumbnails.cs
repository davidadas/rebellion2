using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Util.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

/// <summary>
/// Captures the actual interface previews as small images for the project sidebar.
/// </summary>
internal sealed class ContentEditorInterfaceThumbnails
{
    private const int _previewSize = 160;
    private const float _canvasScale = 0.01f;
    private readonly Dictionary<string, Texture2D> images = new();

    internal static bool CanCapture => SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

    /// <summary>
    /// Checks whether this sidebar entry represents an interface that can be rendered.
    /// </summary>
    /// <param name="page">The bound sidebar page.</param>
    /// <returns>True for individual interface pages.</returns>
    internal static bool Supports(ContentEditorTreeNode page) =>
        page?.Key.StartsWith("interfaces/", StringComparison.Ordinal) == true
        && (
            page.InterfaceCategory != null
            || page.Key
                is ContentEditorMainMenuSettings.PageKey
                    or ContentEditorContentSections.ConfirmationWindowPageKey
                    or ContentEditorContentSections.PlanetWindowHeaderPageKey
                    or ContentEditorContentSections.PlanetSectorWindowPageKey
        );

    /// <summary>
    /// Looks up the image captured for one sidebar page.
    /// </summary>
    /// <param name="page">The interface page.</param>
    /// <param name="image">The resulting thumbnail, if the window could be rendered.</param>
    /// <returns>True once the preview has been processed.</returns>
    internal bool TryGet(ContentEditorTreeNode page, out Texture2D image) =>
        images.TryGetValue(page.Key, out image);

    /// <summary>
    /// Renders one visible sidebar preview to a cached thumbnail.
    /// </summary>
    /// <param name="page">The represented interface page.</param>
    /// <param name="createSurface">Creates the window inside the offscreen canvas.</param>
    /// <returns>The captured image, or null if the preview is unavailable.</returns>
    internal Texture2D Capture(
        ContentEditorTreeNode page,
        Func<Transform, RectTransform> createSurface
    )
    {
        GameObject root = new("Interface thumbnail camera", typeof(Camera));
        root.transform.position = new Vector3(0, 0, -10000);
        Camera camera = root.GetComponent<Camera>();
        camera.enabled = false;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        camera.orthographic = true;
        camera.farClipPlane = 32;
        int layer = LayerMask.NameToLayer("UI");
        camera.cullingMask = 1 << layer;

        GameObject canvasObject = new(
            "Interface thumbnail canvas",
            typeof(RectTransform),
            typeof(Canvas)
        );
        RectTransform canvasRect = (RectTransform)canvasObject.transform;
        canvasRect.SetParent(root.transform, false);
        canvasRect.localPosition = Vector3.forward * 8;
        canvasRect.localScale = Vector3.one * _canvasScale;
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = camera;

        Texture2D image = null;
        try
        {
            RectTransform surface = createSurface(canvasRect);
            if (surface != null)
            {
                Vector2 size = surface.rect.size;
                canvasRect.sizeDelta = size;
                surface.anchorMin = surface.anchorMax = surface.pivot = Vector2.one * 0.5f;
                surface.anchoredPosition = Vector2.zero;
                surface.localScale = Vector3.one;
                foreach (Transform child in canvasRect.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = layer;
                Canvas.ForceUpdateCanvases();
                image = Draw(camera, size);
            }
        }
        catch (Exception exception)
        {
            GameLogger.Warning(
                $"Could not render the {page.Caption} thumbnail. {exception.Message}"
            );
        }
        finally
        {
            root.SetActive(false);
            Destroy(root);
        }
        images[page.Key] = image;
        return image;
    }

    /// <summary>
    /// Invalidates an edited interface and other modes that share its layout.
    /// </summary>
    /// <param name="page">The edited page.</param>
    internal void Invalidate(ContentEditorTreeNode page)
    {
        if (!Supports(page))
            return;

        string key =
            page.InterfaceCategory == ContentEditorContentSections.FinderCategory
                ? ContentEditorContentSections.GetInterfacePageKey(page.InterfaceCategory)
                : page.Key;
        foreach (
            string cachedKey in images
                .Keys.Where(candidate =>
                    candidate == key || candidate.StartsWith(key + "/", StringComparison.Ordinal)
                )
                .ToArray()
        )
        {
            Texture2D image = images[cachedKey];
            images.Remove(cachedKey);
            Destroy(image);
        }
    }

    /// <summary>
    /// Releases thumbnails when their project or underlying assets change.
    /// </summary>
    internal void Clear()
    {
        foreach (Texture2D image in images.Values)
            Destroy(image);
        images.Clear();
    }

    /// <summary>
    /// Draws a window with the game's rendering pipeline and preserves its aspect ratio.
    /// </summary>
    /// <param name="camera">The isolated preview camera.</param>
    /// <param name="size">The authored window dimensions.</param>
    /// <returns>The captured image.</returns>
    private static Texture2D Draw(Camera camera, Vector2 size)
    {
        float scale = _previewSize / Mathf.Max(1, Mathf.Max(size.x, size.y));
        int width = Mathf.Max(1, Mathf.RoundToInt(size.x * scale));
        int height = Mathf.Max(1, Mathf.RoundToInt(size.y * scale));
        camera.aspect = (float)width / height;
        camera.orthographicSize = Mathf.Max(size.y, size.x / camera.aspect) * _canvasScale * 0.52f;

        RenderTexture previous = RenderTexture.active;
        RenderTexture target = RenderTexture.GetTemporary(
            width,
            height,
            24,
            RenderTextureFormat.ARGB32
        );
        Texture2D image = null;
        try
        {
            RenderPipeline.StandardRequest request = new() { destination = target };
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture.active = target;
            image = new(width, height, TextureFormat.RGBA32, false);
            image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            image.Apply(false, true);
            return image;
        }
        catch
        {
            Destroy(image);
            throw;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
        }
    }

    /// <summary>
    /// Releases an owned scene object or captured texture.
    /// </summary>
    /// <param name="value">The optional object to release.</param>
    private static void Destroy(Object value)
    {
        if (value == null)
            return;
        if (Application.isPlaying)
            Object.Destroy(value);
        else
            Object.DestroyImmediate(value);
    }
}
