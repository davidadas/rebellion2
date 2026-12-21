using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rebellion.Util.Logging;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Displays the authored main menu and translates launch-button drags into layout edits.
/// </summary>
public sealed class ContentEditorMainMenuPreview
    : UIBehaviour,
        IContentEditorArtworkDragPreview,
        IPointerMoveHandler,
        IPointerExitHandler,
        IPointerClickHandler
{
    [SerializeField]
    private RectTransform viewport;

    [SerializeField]
    private Transform renderWorld;

    [SerializeField]
    private Vector2 referenceResolution;

    [SerializeField]
    private RectTransform[] controls;

    [SerializeField]
    private ContentModelBinding[] medallions;

    [SerializeField]
    private ModelPreviewAtlas atlas;

    private Vector2[] authoredPositions;
    private ContentAssets contentAssets;
    private string[] currentMediaAddresses;
    private MainMenuArtwork artwork;
    private RectTransform[] targets;
    private Image[] selections;
    private Texture2D[] selectionTextures;
    private Image cockpitImage;
    private Texture2D cockpitPixels;
    private RawImage planetImage;
    private Texture2D planetOverridePixels;
    private Camera planetCamera;
    private MeshRenderer[] planetRenderers;
    private MeshRenderer planetSurfaceRenderer;
    private ContentEditorArtworkEditTarget[] hotspots;
    private int hoveredSlot = -1;
    private int selectedSlot = -1;
    private ContentModelCache modelCache;
    private Camera[] renderCameras;
    private AutoRotate[] animations;
    private UISpriteAnimation exitAnimation;
    private IReadOnlyList<ContentEditorArtworkPlacement> placements;
    private int draggingSlot = -1;
    private Vector2 dragOrigin;
    private Rect dragBounds;
    private Vector2Int dragOffset;
    private Texture2D resizeCursor;

    /// <summary>
    /// Raised when the pointer releases a launch slot at a new position.
    /// </summary>
    public event Action<IReadOnlyList<ContentEditorArtworkPlacementChange>> PlacementChanged;

    internal event Action ArtworkReady;

    /// <summary>
    /// Gets whether the preview animates continuously.
    /// </summary>
    internal bool IsPlaying { get; private set; }

    internal IReadOnlyList<MainMenuArtwork.Control> EditableControls =>
        viewport.GetComponent<MainMenuArtwork>().Controls;

    internal IReadOnlyList<RectTransform> LaunchControls => controls;

    /// <summary>
    /// Gets the cockpit image displaying a launch medallion.
    /// </summary>
    /// <param name="slot">The launch control in scenario faction order.</param>
    /// <returns>The image displaying the medallion's shared atlas crop.</returns>
    internal RawImage GetMedallionImage(int slot) =>
        controls[slot].Find("Icon3D").GetComponent<RawImage>();

    /// <summary>
    /// Binds the shared menu viewport, launch controls, and render atlas authored by the builder.
    /// </summary>
    /// <param name="surface">The actual gameplay viewport.</param>
    /// <param name="world">The isolated world-space rigs and volumes.</param>
    /// <param name="resolution">The gameplay reference size in source pixels.</param>
    /// <param name="launchControls">The two faction launch controls in slot order.</param>
    /// <param name="launchMedallions">The two models attached to those launch controls.</param>
    /// <param name="iconAtlas">The renderer shared by the menu's model previews.</param>
    public void Configure(
        RectTransform surface,
        Transform world,
        Vector2 resolution,
        RectTransform[] launchControls,
        ContentModelBinding[] launchMedallions,
        ModelPreviewAtlas iconAtlas
    )
    {
        viewport = surface;
        renderWorld = world;
        referenceResolution = resolution;
        controls = launchControls;
        medallions = launchMedallions;
        atlas = iconAtlas;
    }

    /// <summary>
    /// Creates a still of the authored cockpit and two-dimensional menu artwork.
    /// </summary>
    /// <param name="parent">The offscreen thumbnail canvas.</param>
    /// <param name="assets">The working pack's artwork.</param>
    /// <param name="layout">The pack's menu artwork and placement settings.</param>
    /// <returns>The copied cockpit surface with its model layers hidden.</returns>
    internal RectTransform CreateStill(
        Transform parent,
        ContentAssets assets,
        MainMenuLayout layout
    )
    {
        ContentEditorMainMenuPreview still = Instantiate(this, parent, false);
        still.renderWorld.gameObject.SetActive(false);
        RectTransform root = (RectTransform)still.transform;
        root.sizeDelta = referenceResolution;
        still.viewport.GetComponent<AspectRatioFitter>().enabled = false;
        still.viewport.anchorMin =
            still.viewport.anchorMax =
            still.viewport.pivot =
                Vector2.one * 0.5f;
        still.viewport.anchoredPosition = Vector2.zero;
        still.viewport.sizeDelta = referenceResolution;
        MainMenuArtwork menuArtwork = still.viewport.GetComponent<MainMenuArtwork>();
        ContentBindings.Apply(still.viewport.gameObject, assets);
        menuArtwork.Prepare(layout);
        menuArtwork.SetLightingPlayback(false);
        menuArtwork.ApplyImages(assets);
        still.artwork = menuArtwork;
        still.ConfigureExitPresentation(assets, layout);
        foreach (RawImage image in still.viewport.GetComponentsInChildren<RawImage>(true))
            if (image.texture is RenderTexture)
                image.enabled = false;
        root.gameObject.SetActive(true);
        return root;
    }

    /// <summary>
    /// Reports whether the current rendered scene can be reused for the requested artwork.
    /// </summary>
    /// <param name="assets">The working content source.</param>
    /// <param name="addresses">The media address of each editable target.</param>
    /// <returns>True if the scene already uses the same source and artwork.</returns>
    internal bool Matches(ContentAssets assets, string[] addresses) =>
        ReferenceEquals(contentAssets, assets)
        && currentMediaAddresses?.SequenceEqual(addresses, StringComparer.Ordinal) == true;

    /// <summary>
    /// Initializes this preview instance with artwork from the working content pack.
    /// </summary>
    /// <param name="assets">The current content source, including unsaved media imports.</param>
    /// <param name="addresses">The replacement medallion address per playable faction.</param>
    /// <param name="controlArtwork">The configured media for the other menu controls.</param>
    /// <param name="mediaAddresses">All the currently configured asset addresses.</param>
    internal void Initialize(
        ContentAssets assets,
        string[] addresses,
        MainMenuLayout controlArtwork,
        string[] mediaAddresses
    )
    {
        contentAssets = assets;
        currentMediaAddresses = mediaAddresses;
        artwork = viewport.GetComponent<MainMenuArtwork>();
        MainMenuArtwork.Control[] selectionControls = artwork
            .Controls.Where(control => control.Selection != null)
            .ToArray();
        selections = selectionControls.Select(control => control.Selection).ToArray();
        selectionTextures = selectionControls
            .Select(control =>
            {
                string replacement = controlArtwork.FindControl(control.ID)?.SelectionImagePath;
                string address = string.IsNullOrWhiteSpace(replacement)
                    ? control.Selection.GetComponent<ContentSpriteBinding>().Address
                    : replacement;
                return assets.GetReadableTexture(address);
            })
            .ToArray();
        targets = controls
            .Concat(artwork.Controls.Select(control => control.Target))
            .Concat(selections.Select(selection => selection.rectTransform))
            .ToArray();
        authoredPositions = targets.Select(control => control.anchoredPosition).ToArray();
        hotspots = new ContentEditorArtworkEditTarget[targets.Length];
        viewport.GetComponent<AspectRatioFitter>().enabled = false;
        viewport.anchorMin = viewport.anchorMax = viewport.pivot = new Vector2(0.5f, 0.5f);
        viewport.anchoredPosition = Vector2.zero;
        viewport.sizeDelta = referenceResolution;
        artwork.Prepare(controlArtwork, applyLayoutPositions: false);
        artwork.SetLightingPlayback(false);
        if (!Application.isPlaying)
            ConfigureExitPresentation(assets, controlArtwork);
        foreach (Graphic graphic in viewport.GetComponentsInChildren<Graphic>(true))
            graphic.raycastTarget = false;
        foreach (Selectable selectable in viewport.GetComponentsInChildren<Selectable>(true))
            selectable.enabled = false;
        foreach (Image selection in selections)
        {
            selection.gameObject.SetActive(true);
            selection.CrossFadeAlpha(1f, 0f, true);
        }

        for (int slot = 0; slot < controls.Length; slot++)
        {
            bool populated = slot < addresses.Length;
            controls[slot].gameObject.SetActive(populated);
            if (populated && !string.IsNullOrWhiteSpace(addresses[slot]))
                medallions[slot].SetAddress(addresses[slot], normalize: true);
        }
        FitViewport();
        Camera[] cameras = renderWorld.GetComponentsInChildren<Camera>(true);
        var cockpit = artwork.Controls.First(control => control.ID == "Cockpit");
        cockpitImage = (Image)cockpit.Graphic;
        string cockpitPath = controlArtwork.FindControl(cockpit.ID)?.ImagePath;
        cockpitPixels = assets.GetReadableTexture(
            string.IsNullOrWhiteSpace(cockpitPath)
                ? cockpitImage.GetComponent<ContentSpriteBinding>().Address
                : cockpitPath
        );
        planetImage = (RawImage)artwork.Controls.First(control => control.ID == "Planet").Graphic;
        string planetPath = controlArtwork.FindControl("Planet")?.ImagePath;
        if (!string.IsNullOrWhiteSpace(planetPath))
            planetOverridePixels = assets.GetReadableTexture(planetPath);
        planetCamera = cameras.FirstOrDefault(camera =>
            camera.targetTexture != null && camera.targetTexture == planetImage.texture
        );
        planetRenderers =
            planetCamera == null
                ? Array.Empty<MeshRenderer>()
                : planetCamera.transform.parent.GetComponentsInChildren<MeshRenderer>();
        planetSurfaceRenderer = planetRenderers
            .Where(renderer => renderer.enabled)
            .OrderByDescending(renderer => renderer.bounds.size.sqrMagnitude)
            .FirstOrDefault();
        Camera[] authoredCameras = cameras.Where(camera => camera.enabled).ToArray();
        foreach (Camera camera in authoredCameras)
            camera.enabled = false;
        animations = renderWorld
            .GetComponentsInChildren<AutoRotate>(true)
            .Where(animation => animation.enabled)
            .ToArray();
        foreach (AutoRotate animation in animations)
            animation.enabled = false;
        if (Application.isPlaying)
        {
            renderWorld.SetParent(null, false);
            _ = LoadArtworkAsync(assets, controlArtwork, cameras, authoredCameras);
        }
    }

    /// <summary>
    /// Enables live rendering and animation, or keeps the last rendered still frame.
    /// </summary>
    /// <param name="playing">Whether the preview should update continuously.</param>
    internal void SetPlayback(bool playing)
    {
        IsPlaying = playing;
        artwork?.SetLightingPlayback(playing);
        if (exitAnimation != null)
            exitAnimation.enabled = playing;
        if (renderCameras == null)
            return;
        foreach (Camera camera in renderCameras)
            camera.enabled = playing;
        foreach (AutoRotate animation in animations)
            animation.enabled = playing;
    }

    /// <summary>
    /// Places each menu item and binds its rendered hotspot to its inspector field.
    /// </summary>
    /// <param name="fields">The editable coordinate pair for each target.</param>
    /// <param name="media">The media field for each target that supports replacement.</param>
    /// <param name="openField">The callback that reveals the selected inspector field.</param>
    internal void Render(
        IReadOnlyList<ContentEditorArtworkPlacement> fields,
        IReadOnlyList<ContentPackEditorField> media,
        Action<ContentPackEditorField> openField
    )
    {
        SetHoveredSlot(-1);
        placements = fields;
        for (int slot = 0; slot < targets.Length; slot++)
        {
            Place(slot, ContentEditorMainMenuSettings.GetOffset(placements[slot]));
            ContentEditorArtworkPlacement size = placements[slot].Size;
            float? width = GetAuthoredDimension(size?.XField);
            float? height = GetAuthoredDimension(size?.YField);
            int controlIndex = slot - controls.Length;
            if (controlIndex >= 0 && controlIndex < artwork.Controls.Count)
                artwork.Controls[controlIndex].Resize(width, height);
            else
                UILayout.ApplySize(targets[slot], width, height);
            hotspots[slot] ??= CreateHotspot(targets[slot]);
            ContentPackEditorField field = media[slot] ?? placements[slot].XField;
            hotspots[slot]
                .Bind(field, field, openField, default, default, null, new[] { placements[slot] });
            hotspots[slot].GetComponent<RawImage>().raycastTarget = false;
        }
    }

    /// <summary>
    /// Reads a saved dimension while leaving absent dimensions responsive to their anchors.
    /// </summary>
    /// <param name="field">The optional width or height field.</param>
    /// <returns>The authored size, or null for the prefab size.</returns>
    private static float? GetAuthoredDimension(ContentPackEditorField field) =>
        field?.XmlElement.Parent != null && int.TryParse(field.Value, out int size) ? size : null;

    /// <summary>
    /// Highlights the artwork under the preview pointer.
    /// </summary>
    /// <param name="eventData">The current pointer position.</param>
    public void OnPointerMove(PointerEventData eventData)
    {
        if (!ContentEditorArtworkEditTarget.IsPreviewDragging)
        {
            int slot = FindHotspot(eventData.position, eventData.enterEventCamera);
            SetHoveredSlot(slot);
            SetResizeCursor(
                slot < 0
                    ? Vector2Int.zero
                    : hotspots[slot].GetResizeEdges(eventData.position, eventData.enterEventCamera)
            );
        }
    }

    /// <summary>
    /// Clears the highlight when the pointer leaves the preview.
    /// </summary>
    /// <param name="eventData">The pointer-exit event.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        SetHoveredSlot(-1);
        if (draggingSlot < 0)
            SetResizeCursor(Vector2Int.zero);
    }

    /// <summary>
    /// Shows the arrow matching the edges being edited in the cockpit preview.
    /// </summary>
    /// <param name="edges">The hovered or grabbed resize edges.</param>
    private void SetResizeCursor(Vector2Int edges)
    {
        if (!Application.isPlaying)
            return;
        Texture2D cursor = ContentEditorHandCursor.GetResizeCursor(edges);
        if (cursor == resizeCursor)
            return;
        resizeCursor = cursor;
        Cursor.SetCursor(
            cursor,
            cursor == null ? Vector2.zero : new Vector2(16, 16),
            CursorMode.Auto
        );
    }

    /// <summary>
    /// Opens the exact artwork field under a double click.
    /// </summary>
    /// <param name="eventData">The pointer click.</param>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (
            eventData.button != PointerEventData.InputButton.Left
            || ContentEditorArtworkEditTarget.IsPreviewDragging
        )
            return;
        int slot = FindHotspot(eventData.position, eventData.pressEventCamera);
        SetSelectedSlot(slot);
        if (slot >= 0 && hotspots[slot].Field.MediaType != ContentPackEditorMediaType.None)
            hotspots[slot].TryOpen(eventData);
    }

    /// <summary>
    /// Preserves the selected placement independently of transient event-system focus.
    /// </summary>
    /// <param name="slot">The selected hotspot index, or -1 to clear the selection.</param>
    private void SetSelectedSlot(int slot)
    {
        selectedSlot = slot;
        if (hotspots != null)
            for (int index = 0; index < hotspots.Length; index++)
                hotspots[index]?.SetEditorSelection(index == selectedSlot);
        ContentEditorArtworkEditTarget.Select(slot < 0 ? null : hotspots[slot]);
    }

    /// <summary>
    /// Resolves controls ahead of the cockpit backdrop.
    /// </summary>
    /// <param name="position">The pointer's screen position.</param>
    /// <param name="camera">The canvas event camera, when one is used.</param>
    /// <returns>The target index, or -1 outside the artwork.</returns>
    private int FindHotspot(Vector2 position, Camera camera)
    {
        if (hotspots == null)
            return -1;
        int best = -1;
        int depth = int.MinValue;
        for (int slot = hotspots.Length - 1; slot >= 0; slot--)
        {
            ContentEditorArtworkEditTarget hotspot = hotspots[slot];
            if (
                hotspot?.isActiveAndEnabled != true
                || !hotspot.ContainsScreenPoint(position, camera)
            )
                continue;
            if (
                hotspot.IsSelectedForPlacement
                && hotspot.GetResizeEdges(position, camera) != Vector2Int.zero
            )
                return slot;
            int selectionIndex = slot - controls.Length - artwork.Controls.Count;
            if (
                selectionIndex >= 0
                && !HitsImagePixel(
                    selections[selectionIndex],
                    selectionTextures[selectionIndex],
                    position,
                    camera
                )
            )
                continue;
            if (
                targets[slot] == cockpitImage.rectTransform
                && !HitsImagePixel(cockpitImage, cockpitPixels, position, camera)
            )
                continue;
            if (targets[slot] == planetImage.rectTransform && !HitsPlanet(position, camera))
                continue;
            int candidateDepth = targets[slot].name switch
            {
                "Starfield" => int.MinValue,
                "Cockpit" => int.MinValue + 2,
                "Planet" => int.MinValue + 1,
                _ => hotspot.GetComponent<Graphic>().depth,
            };
            if (best < 0 || candidateDepth > depth)
            {
                best = slot;
                depth = candidateDepth;
            }
        }
        return best;
    }

    /// <summary>
    /// Tests the planet scene in the render camera's coordinates, including the preview's rotation.
    /// </summary>
    /// <param name="position">The screen position of the pointer.</param>
    /// <param name="camera">The canvas event camera.</param>
    /// <returns>Whether the pointer crosses a rendered body.</returns>
    private bool HitsPlanet(Vector2 position, Camera camera)
    {
        RectTransform rect = planetImage.rectTransform;
        if (
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rect,
                position,
                camera,
                out Vector2 point
            )
        )
            return false;
        Vector2 normalized = Rect.PointToNormalized(rect.rect, point);
        Vector2 uv = Rect.NormalizedToPoint(planetImage.uvRect, normalized);
        if (planetOverridePixels != null)
            return planetOverridePixels.GetPixelBilinear(uv.x, uv.y).a > 1f / 255f;
        if (planetCamera == null)
            return false;
        Ray ray = planetCamera.ViewportPointToRay(uv);
        return planetRenderers.Any(renderer =>
            renderer.enabled
            && (
                renderer == planetSurfaceRenderer
                    ? HitsBoundingSphere(renderer.bounds, ray)
                    : renderer.bounds.IntersectRay(ray)
            )
        );
    }

    /// <summary>
    /// Tests a renderer's spherical silhouette instead of its rectangular world-space bounds.
    /// </summary>
    /// <param name="bounds">The renderer bounds that enclose the globe.</param>
    /// <param name="ray">The pointer ray in the render camera's world space.</param>
    /// <returns>Whether the ray intersects the visible globe.</returns>
    private static bool HitsBoundingSphere(Bounds bounds, Ray ray)
    {
        float radius = Mathf.Max(bounds.extents.x, bounds.extents.y, bounds.extents.z);
        Vector3 toCenter = bounds.center - ray.origin;
        float projection = Vector3.Dot(toCenter, ray.direction);
        float discriminant = projection * projection - (toCenter.sqrMagnitude - radius * radius);
        return discriminant >= 0f && projection + Mathf.Sqrt(discriminant) >= 0f;
    }

    /// <summary>
    /// Lets pointer gestures through the transparent parts of the displayed image.
    /// </summary>
    /// <param name="selection">The displayed image.</param>
    /// <param name="texture">The readable artwork used for alpha testing.</param>
    /// <param name="position">The pointer's screen position.</param>
    /// <param name="camera">The canvas event camera, when one is used.</param>
    /// <returns>True when the pointer intersects visible artwork.</returns>
    private static bool HitsImagePixel(
        Image selection,
        Texture2D texture,
        Vector2 position,
        Camera camera
    )
    {
        if (
            texture == null
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                selection.rectTransform,
                position,
                camera,
                out Vector2 point
            )
        )
            return false;
        Rect bounds = selection.GetPixelAdjustedRect();
        if (selection.preserveAspect)
        {
            Vector2 size = new(texture.width, texture.height);
            float scale = Mathf.Min(bounds.width / size.x, bounds.height / size.y);
            Vector2 fitted = size * scale;
            bounds.position += Vector2.Scale(bounds.size - fitted, selection.rectTransform.pivot);
            bounds.size = fitted;
        }
        if (!bounds.Contains(point))
            return false;
        Vector2 uv = (point - bounds.min) / bounds.size;
        return texture.GetPixelBilinear(uv.x, uv.y).a > 1f / 255f;
    }

    /// <summary>
    /// Updates the border for the artwork under the pointer.
    /// </summary>
    /// <param name="slot">The target index, or -1 to clear the border.</param>
    private void SetHoveredSlot(int slot)
    {
        if (hoveredSlot == slot)
            return;
        if (hoveredSlot >= 0)
            hotspots[hoveredSlot].SetHovered(false);
        hoveredSlot = slot;
        if (slot >= 0)
            hotspots[slot].SetHovered(true);
    }

    /// <summary>
    /// Creates an artwork target for a sprite or model without changing its gameplay graphic.
    /// </summary>
    /// <param name="target">The authored bounds of the artwork and its clickable control.</param>
    /// <returns>The inspector target drawn over the gameplay item.</returns>
    private static ContentEditorArtworkEditTarget CreateHotspot(RectTransform target)
    {
        GameObject overlay = new("Artwork edit target", typeof(RectTransform), typeof(RawImage));
        RectTransform rect = (RectTransform)overlay.transform;
        rect.SetParent(target, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        overlay.GetComponent<RawImage>().color = Color.clear;
        return overlay.AddComponent<ContentEditorArtworkEditTarget>();
    }

    /// <summary>
    /// Refits the 16:9 authored viewport when the inspector width changes.
    /// </summary>
    protected override void OnRectTransformDimensionsChange()
    {
        base.OnRectTransformDimensionsChange();
        if (authoredPositions != null)
            FitViewport();
    }

    /// <summary>
    /// Restores the detached render world when the authoring surface becomes visible.
    /// </summary>
    protected override void OnEnable()
    {
        base.OnEnable();
        if (renderWorld != null && renderWorld.parent == null)
        {
            renderWorld.gameObject.SetActive(true);
            if (!IsPlaying && renderCameras?.Any(camera => camera.enabled) == true)
                StartCoroutine(PauseAfterFirstFrame());
        }
    }

    /// <summary>
    /// Suspends the world when its owning authoring surface is hidden.
    /// </summary>
    protected override void OnDisable()
    {
        ContentEditorArtworkEditTarget.SetPreviewDragging(this, false);
        if (draggingSlot >= 0)
        {
            hotspots[draggingSlot].CancelMove();
            Place(draggingSlot, dragOffset);
            draggingSlot = -1;
        }
        SetResizeCursor(Vector2Int.zero);
        if (renderWorld != null && renderWorld.parent == null)
            renderWorld.gameObject.SetActive(false);
        base.OnDisable();
    }

    /// <summary>
    /// Releases the model resources used by this preview instance.
    /// </summary>
    protected override void OnDestroy()
    {
        if (renderWorld != null && renderWorld.parent == null)
        {
            if (Application.isPlaying)
                Destroy(renderWorld.gameObject);
            else
                DestroyImmediate(renderWorld.gameObject);
        }
        modelCache?.Dispose();
        base.OnDestroy();
    }

    /// <summary>
    /// Finds the artwork under the initial left-button pointer.
    /// </summary>
    /// <param name="eventData">The current pointer gesture.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        if (placements == null || eventData.button != PointerEventData.InputButton.Left)
            return;
        int slot = FindHotspot(eventData.pressPosition, eventData.pressEventCamera);
        if (
            slot < 0
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                viewport,
                eventData.pressPosition,
                eventData.pressEventCamera,
                out dragOrigin
            )
        )
            return;
        bool resizing =
            hotspots[slot].GetResizeEdges(eventData.pressPosition, eventData.pressEventCamera)
                != Vector2Int.zero
            && hotspots[slot].BeginMove(eventData, targets[slot]);
        draggingSlot = slot;
        ContentEditorArtworkEditTarget.SetPreviewDragging(this, true);
        SetHoveredSlot(-1);
        SetSelectedSlot(slot);
        dragOffset = ContentEditorMainMenuSettings.GetOffset(placements[slot]);
        dragBounds = GetMovementBounds(slot);
        if (resizing)
            SetResizeCursor(hotspots[slot].ActiveResizeEdges);
    }

    /// <summary>
    /// Measures the available motion for a menu element in the preview's source coordinates.
    /// </summary>
    /// <param name="slot">The menu element index.</param>
    /// <returns>The permitted displacement from the current position.</returns>
    private Rect GetMovementBounds(int slot)
    {
        RectTransform control = targets[slot];
        Vector2 pivot = viewport.InverseTransformPoint(control.position);
        Rect bounds = viewport.rect;
        Rect button = control.rect;
        Rect movement = Rect.MinMaxRect(
            bounds.xMin - pivot.x - button.xMin,
            bounds.yMin - pivot.y - button.yMin,
            bounds.xMax - pivot.x - button.xMax,
            bounds.yMax - pivot.y - button.yMax
        );
        return movement.width <= 0 || movement.height <= 0 ? bounds : movement;
    }

    /// <summary>
    /// Moves the launch button and its model together within the visible viewport.
    /// </summary>
    /// <param name="eventData">The current pointer gesture.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (draggingSlot < 0)
            return;
        if (hotspots[draggingSlot].ActiveResizeEdges != Vector2Int.zero)
            hotspots[draggingSlot].PreviewMove(GetResizeDelta(eventData));
        else
            Place(draggingSlot, GetDraggedOffset(eventData));
    }

    /// <summary>
    /// Publishes two source-coordinate changes as one undoable move.
    /// </summary>
    /// <param name="eventData">The pointer release.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        if (draggingSlot < 0)
            return;
        int slot = draggingSlot;
        draggingSlot = -1;
        ContentEditorArtworkEditTarget.SetPreviewDragging(this, false);
        SetResizeCursor(Vector2Int.zero);
        if (hotspots[slot].ActiveResizeEdges != Vector2Int.zero)
        {
            IReadOnlyList<ContentEditorArtworkPlacementChange> changes = hotspots[slot]
                .CompleteMove(GetResizeDelta(eventData));
            if (changes.Count > 0)
                PlacementChanged?.Invoke(changes);
            return;
        }
        Vector2Int offset = GetDraggedOffset(eventData);
        CommitPlacement(slot, dragOffset, offset);
    }

    /// <summary>
    /// Applies a keyboard move using the same source pixels and bounds as dragging.
    /// </summary>
    /// <param name="target">The selected menu artwork.</param>
    /// <param name="delta">The source-pixel displacement, with positive Y down.</param>
    /// <returns>True when the selected menu artwork can move.</returns>
    bool IContentEditorArtworkDragPreview.NudgeArtwork(
        ContentEditorArtworkEditTarget target,
        Vector2Int delta
    )
    {
        if (draggingSlot >= 0 || hotspots == null)
            return false;
        int slot = Array.IndexOf(hotspots, target);
        if (slot < 0)
            return false;
        Vector2Int origin = ContentEditorMainMenuSettings.GetOffset(placements[slot]);
        CommitPlacement(
            slot,
            origin,
            origin + ConstrainMovement(new Vector2(delta.x, -delta.y), GetMovementBounds(slot))
        );
        return true;
    }

    /// <summary>
    /// Submits the resulting offset as one undoable layout edit.
    /// </summary>
    /// <param name="slot">The menu element index.</param>
    /// <param name="origin">The authored offset before the move.</param>
    /// <param name="offset">The new authored offset.</param>
    private void CommitPlacement(int slot, Vector2Int origin, Vector2Int offset)
    {
        Place(slot, offset);
        if (offset == origin)
            return;
        ContentEditorArtworkPlacement fields = placements[slot];
        PlacementChanged?.Invoke(
            new[]
            {
                new ContentEditorArtworkPlacementChange(fields.XField, offset.x),
                new ContentEditorArtworkPlacementChange(fields.YField, offset.y),
            }
        );
    }

    /// <summary>
    /// Loads the authored backdrop and models, then activates the shared atlas.
    /// </summary>
    /// <param name="assets">The working content source.</param>
    /// <param name="controlArtwork">The current main-menu artwork overrides.</param>
    /// <param name="cameras">Every camera in the preview.</param>
    /// <param name="authoredCameras">Cameras that render before atlas initialization.</param>
    /// <returns>A task that completes when the model framing is ready.</returns>
    private async Task LoadArtworkAsync(
        ContentAssets assets,
        MainMenuLayout controlArtwork,
        Camera[] cameras,
        Camera[] authoredCameras
    )
    {
        try
        {
            ContentBindings.Apply(gameObject, assets);
            ContentBindings.Apply(renderWorld.gameObject, assets);
            artwork.ApplyImages(assets);
            ConfigureExitPresentation(assets, controlArtwork);
            modelCache = new ContentModelCache(assets);
            await Task.WhenAll(
                renderWorld
                    .GetComponentsInChildren<ContentModelBinding>(true)
                    .Select(binding => binding.LoadAsync(modelCache))
            );
            if (this == null)
                return;
            foreach (Camera camera in authoredCameras)
                camera.enabled = true;
            atlas.Initialize();
            ArtworkReady?.Invoke();
            renderCameras = cameras.Where(camera => camera.enabled).ToArray();
            if (IsPlaying)
                SetPlayback(true);
            else if (isActiveAndEnabled)
                StartCoroutine(PauseAfterFirstFrame());
        }
        catch (Exception exception)
        {
            if (this != null)
                GameLogger.Warning($"Main menu preview could not render: {exception.Message}");
        }
    }

    /// <summary>
    /// Applies the same Exit artwork and frame sequence used by the playable main menu.
    /// </summary>
    /// <param name="assets">The working content source.</param>
    /// <param name="controlArtwork">The current main-menu artwork overrides.</param>
    private void ConfigureExitPresentation(
        IContentAssetSource assets,
        MainMenuLayout controlArtwork
    )
    {
        MainMenuArtwork.Control exit = artwork.Controls.Single(control =>
            control.ID == "ExitButton"
        );
        if (exit.Graphic is not Image image)
            throw new InvalidOperationException("The Exit control requires an image graphic.");
        exitAnimation = MainMenuExitPresentation.Configure(
            image,
            assets,
            controlArtwork?.FindControl(exit.ID)
        );
        if (exitAnimation != null)
            exitAnimation.enabled = IsPlaying;
    }

    /// <summary>
    /// Stops the render cameras after they have filled the preview textures for the first time.
    /// </summary>
    /// <returns>A coroutine that waits until the still frame is rendered.</returns>
    private IEnumerator PauseAfterFirstFrame()
    {
        yield return new WaitForEndOfFrame();
        if (!IsPlaying)
            SetPlayback(false);
    }

    /// <summary>
    /// Translates the pointer position to a clamped reference-pixel offset.
    /// </summary>
    /// <param name="eventData">The pointer event in screen coordinates.</param>
    /// <returns>The launch slot offset with positive Y down.</returns>
    private Vector2Int GetDraggedOffset(PointerEventData eventData)
    {
        if (
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                viewport,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 point
            )
        )
            return dragOffset;
        return dragOffset + ConstrainMovement(point - dragOrigin, dragBounds);
    }

    /// <summary>
    /// Keeps menu artwork within its movement bounds.
    /// </summary>
    /// <param name="delta">The proposed displacement in local coordinates.</param>
    /// <param name="bounds">The permissible displacement.</param>
    /// <returns>The constrained source displacement, with positive Y down.</returns>
    private static Vector2Int ConstrainMovement(Vector2 delta, Rect bounds) =>
        new(
            Mathf.RoundToInt(Mathf.Clamp(delta.x, bounds.xMin, bounds.xMax)),
            -Mathf.RoundToInt(Mathf.Clamp(delta.y, bounds.yMin, bounds.yMax))
        );

    /// <summary>
    /// Translates the pointer displacement into source coordinates for edge resizing.
    /// </summary>
    /// <param name="eventData">The active drag or release event.</param>
    /// <returns>The pointer movement in reference pixels.</returns>
    private Vector2Int GetResizeDelta(PointerEventData eventData) =>
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            viewport,
            eventData.position,
            eventData.pressEventCamera,
            out Vector2 point
        )
            ? Vector2Int.RoundToInt(new Vector2(point.x - dragOrigin.x, dragOrigin.y - point.y))
            : Vector2Int.zero;

    /// <summary>
    /// Applies an authored offset to one slot relative to its generated position.
    /// </summary>
    /// <param name="slot">The launch slot index.</param>
    /// <param name="offset">The source offset, with positive Y down.</param>
    private void Place(int slot, Vector2Int offset)
    {
        Vector2 position = new(offset.x, -offset.y);
        int controlIndex = slot - controls.Length;
        if (controlIndex >= 0 && controlIndex < artwork.Controls.Count)
            artwork.Controls[controlIndex].Move(position);
        else
            targets[slot].anchoredPosition = authoredPositions[slot] + position;
    }

    /// <summary>
    /// Scales the exact gameplay layout into the editor's current preview area.
    /// </summary>
    private void FitViewport()
    {
        Vector2 size = ((RectTransform)transform).rect.size;
        float scale = Mathf.Min(size.x / referenceResolution.x, size.y / referenceResolution.y);
        viewport.localScale = new Vector3(scale, scale, 1f);
    }
}
