using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// Displays a rotatable GLB in the editor's shared artwork viewer.
/// </summary>
[RequireComponent(typeof(RawImage))]
public sealed class ContentEditorModelPreview
    : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler
{
    private CancellationTokenSource loading;
    private ContentModelCache models;
    private ContentModelInstance model;
    private Camera previewCamera;
    private Transform pivot;
    private RenderTexture target;
    private RawImage image;
    private Texture2D openHand;
    private Texture2D closedHand;
    private bool hovering;
    private bool dragging;
    private bool cursorSet;

    /// <summary>
    /// Loads the selected GLB and renders it on demand while the shared overlay is open.
    /// </summary>
    /// <param name="viewer">The shared artwork viewer.</param>
    /// <param name="assets">The working project's content assets.</param>
    /// <param name="address">The model's scoped content address.</param>
    /// <param name="openLocation">The source folder action.</param>
    /// <returns>The model preview loading operation.</returns>
    internal async Task ShowAsync(
        ImagePreviewView viewer,
        ContentAssets assets,
        string address,
        Action openLocation
    )
    {
        viewer.TryCancel();
        image = GetComponent<RawImage>();
        target = new RenderTexture(768, 768, 24) { name = "Model preview" };
        viewer.ShowSurface(target, "Loading model…", openLocation, Clear);
        loading = new CancellationTokenSource();
        CancellationToken cancellation = loading.Token;
        models = new ContentModelCache(assets);
        try
        {
            CreateStage();
            ContentModelInstance loaded = await models.InstantiateAsync(
                address,
                pivot,
                cancellation
            );
            if (cancellation.IsCancellationRequested)
            {
                loaded.Dispose();
                return;
            }
            model = loaded;
            FrameModel();
            previewCamera.gameObject.SetActive(true);
            Draw();
            viewer.SetCaption(address);
            image.raycastTarget = true;
        }
        catch (Exception) when (cancellation.IsCancellationRequested)
        {
            // The viewer was dismissed or replaced before loading finished.
        }
        catch
        {
            viewer.TryCancel();
            throw;
        }
    }

    /// <summary>
    /// Creates an isolated preview camera and local lighting for the model.
    /// </summary>
    private void CreateStage()
    {
        GameObject stage = new("Model preview camera", typeof(Camera))
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        stage.SetActive(false);
        previewCamera = stage.GetComponent<Camera>();
        previewCamera.enabled = false;
        previewCamera.transform.position = new Vector3(0, -1000, -5);
        previewCamera.clearFlags = CameraClearFlags.SolidColor;
        previewCamera.backgroundColor = new Color(0.06f, 0.07f, 0.09f, 1);
        previewCamera.orthographic = true;
        previewCamera.orthographicSize = 1.25f;
        previewCamera.farClipPlane = 12f;
        previewCamera.cullingMask = 1 << LayerMask.NameToLayer("MainMenuPlanet");
        pivot = new GameObject("Model pivot").transform;
        pivot.SetParent(stage.transform, false);
        pivot.localPosition = Vector3.forward * 5f;

        foreach (Vector3 location in new[] { new Vector3(-2, 3, 2), new Vector3(2, 1, 7) })
        {
            Light light = new GameObject(
                "Model preview light",
                typeof(Light)
            ).GetComponent<Light>();
            light.transform.SetParent(stage.transform, false);
            light.transform.localPosition = location;
            light.type = LightType.Point;
            light.range = 9f;
            light.intensity = 3f;
            light.cullingMask = previewCamera.cullingMask;
        }
    }

    /// <summary>
    /// Centers the visible geometry and fits its full rotation inside the preview.
    /// </summary>
    private void FrameModel()
    {
        Transform root = model.ModelRoot;
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            throw new InvalidOperationException("The model has no visible geometry.");
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer renderer in renderers)
            bounds.Encapsulate(renderer.bounds);
        float radius = bounds.extents.magnitude;
        if (radius <= 0f || !float.IsFinite(radius))
            throw new InvalidOperationException("The model has invalid dimensions.");

        root.position += pivot.position - bounds.center;
        pivot.localScale = Vector3.one / radius;
        foreach (Transform part in root.GetComponentsInChildren<Transform>(true))
            part.gameObject.layer = LayerMask.NameToLayer("MainMenuPlanet");
        foreach (Camera embedded in root.GetComponentsInChildren<Camera>(true))
            embedded.enabled = false;
        pivot.localRotation = Quaternion.Euler(18f, -30f, 0f);
    }

    /// <summary>
    /// Draws the rotated model without keeping a preview camera active each frame.
    /// </summary>
    private void Draw() =>
        RenderPipeline.SubmitRenderRequest(
            previewCamera,
            new RenderPipeline.StandardRequest { destination = target }
        );

    /// <summary>
    /// Shows the grab hand when the pointer enters the model.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    public void OnPointerEnter(PointerEventData eventData)
    {
        hovering = true;
        UpdateCursor();
    }

    /// <summary>
    /// Restores the normal cursor when the pointer leaves the model.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        hovering = false;
        UpdateCursor();
    }

    /// <summary>
    /// Begins rotating the model with the primary pointer button.
    /// </summary>
    /// <param name="eventData">The pointer gesture.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        dragging = model != null && eventData.button == PointerEventData.InputButton.Left;
        UpdateCursor();
    }

    /// <summary>
    /// Rotates around the preview's two screen axes.
    /// </summary>
    /// <param name="eventData">The pointer movement.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (!dragging)
            return;
        Vector2 delta = eventData.delta * 0.4f;
        pivot.rotation = Quaternion.Euler(delta.y, -delta.x, 0f) * pivot.rotation;
        Draw();
    }

    /// <summary>
    /// Ends the model rotation gesture.
    /// </summary>
    /// <param name="eventData">The completed pointer gesture.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        dragging = false;
        UpdateCursor();
    }

    /// <summary>
    /// Applies the appropriate shared hand cursor for the current gesture.
    /// </summary>
    private void UpdateCursor()
    {
        if (model == null || (!hovering && !dragging))
        {
            if (cursorSet)
                Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            cursorSet = false;
            return;
        }
        Texture2D cursor = dragging
            ? closedHand ??= ContentEditorHandCursor.Create(true)
            : openHand ??= ContentEditorHandCursor.Create(false);
        Cursor.SetCursor(cursor, new Vector2(16f, 16f), CursorMode.Auto);
        cursorSet = true;
    }

    /// <summary>
    /// Cancels stale loading and releases the model, render target, camera and cursors.
    /// </summary>
    private void Clear()
    {
        loading?.Cancel();
        loading?.Dispose();
        loading = null;
        model?.Dispose();
        model = null;
        models?.Dispose();
        models = null;
        hovering = dragging = false;
        UpdateCursor();
        ContentEditorHandCursor.Release(openHand);
        ContentEditorHandCursor.Release(closedHand);
        openHand = closedHand = null;
        if (image != null)
            image.raycastTarget = false;
        if (previewCamera != null)
            Release(previewCamera.gameObject);
        if (target != null)
            Release(target);
        previewCamera = null;
        target = null;
    }

    /// <summary>
    /// Disposes a Unity preview object in the active editor or player mode.
    /// </summary>
    /// <param name="resource">The owned Unity object.</param>
    private static void Release(UnityEngine.Object resource)
    {
        if (Application.isPlaying)
            Destroy(resource);
        else
            DestroyImmediate(resource);
    }
}
