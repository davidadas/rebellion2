using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Content;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using ArcHandle = ContentEditorHardpointMarkers.ArcHandle;
using ArcVolume = ContentEditorHardpointMarkers.ArcVolume;
using Object = UnityEngine.Object;
using ShipPosition = System.Numerics.Vector3;

/// <summary>
/// Loads a selected GLB into the editor's isolated preview rig.
/// </summary>
public sealed partial class ContentEditorShipModelPreview
    : MonoBehaviour,
        IDragHandler,
        IScrollHandler,
        IPointerDownHandler,
        IPointerUpHandler,
        IPointerMoveHandler,
        IPointerExitHandler
{
    private const int _maxTextureDimension = 1920;
    private const float _arcGestureThreshold = 5f;
    private static readonly Vector2 _initialViewAngles = new(25f, 65f);
    private static readonly Vector2 _mapViewAngles = new(55f, 180f);
    private static readonly float _mapDepth = TacticalCombatFactory.GetBattleDepth(largestSide: 1);

    [SerializeField]
    private Camera camera;

    [SerializeField]
    private RawImage combatMapBackground;

    [SerializeField]
    private TMP_Text rangeReadout;

    [SerializeField]
    private Shader previewShader;

    private readonly Dictionary<Material, Material> previewMaterials = new();
    private Vector3 modelCenter;
    private Vector3 modelCenterInMount;
    private float modelRadius;
    private Vector2 placementViewExtents;
    private Vector2Int viewport = new(960, 600);
    private Vector2 viewAngles;
    private float zoom = 1;
    private bool framingCombatMap;
    private double? weaponRangeDraft;
    private ContentAssets source;
    private ShipModel artwork;
    private int detailLevel;
    private bool allowSprites;
    private string billboardAddress;
    private bool renderSprite;
    private CancellationTokenSource pending;
    private ContentModelCache cache;
    private ContentModelInstance instance;
    private GameObject modelMount;
    private RenderTexture texture;
    private readonly Dictionary<
        int,
        (Transform Mount, ContentModelInstance Model)
    > componentModels = new();
    private (int Index, string Address)[] componentAssets = Array.Empty<(int, string)>();
    private CancellationTokenSource pendingComponentModels;
    private IReadOnlyList<string> modelNodePaths = Array.Empty<string>();

    private float? appliedModelScale;
    private ContentEditorHardpointMarkers markers;
    private ContentEditorFiringArcPlot firingArcPlot;
    private IReadOnlyList<FiringArcSector> shownArcs = Array.Empty<FiringArcSector>();
    private int selectedArc = -1;
    private IReadOnlyList<ShipComponent> components = Array.Empty<ShipComponent>();
    private int selectedHardpoint = -1;
    private int selectedWeaponBank;
    private int draggedHardpoint = -1;
    private int dragPointer;
    private int? cancelledPointer;
    private ArcDrag arcDrag;
    private ViewState? viewBeforeDrawing;
    private ViewState? shipViewBeforeMap;
    private (Vector2 Press, FiringArcSector Original, ArcHandle? Handle)? arcDrawing;
    private FiringArcSector drawnArc;
    private (double Original, double Value, float PointerX)? rangeDrag;
    private Vector3 dragOffset;
    private ShipPosition draggedPosition;
    private Action<int> selectHardpoint;
    private Action<int, ShipPosition, bool> moveHardpoint;
    private Action<ShipPosition> placeNewHardpoint;
    private MeshFilter[] hullMeshes = Array.Empty<MeshFilter>();
    private MeshCollider[] hullColliders;
    private bool hullTransformsDirty;

    internal Texture Texture => texture;
    internal string SpriteAddress { get; private set; }
    internal IReadOnlyList<string> ModelNodePaths => modelNodePaths;
    private bool HasPreviewHull => modelMount != null && hullMeshes.Length > 0;
    internal bool CanPlaceOnHull =>
        HasPreviewHull && (selectedHardpoint >= 0 || PlacingNewHardpoint);
    internal bool PlacingNewHardpoint => placeNewHardpoint != null;
    internal bool PlacingOnHull { get; private set; }
    internal event Action PlacementChanged;
    internal bool LoadFailed { get; private set; }
    internal float Zoom => zoom;
    internal bool FramingCombatMap => framingCombatMap;
    internal bool RangeViewSelected => viewBeforeDrawing?.CombatMap ?? framingCombatMap;
    internal bool DrawingArc => viewBeforeDrawing.HasValue;
    internal bool CanDrawArc => modelMount != null && SelectedArc != null && !PlacingOnHull;
    private bool HasPreviewDrag =>
        boundsDrag.HasValue
        || arcDrawing.HasValue
        || arcDrag != null
        || rangeDrag.HasValue
        || draggedHardpoint >= 0;

    private Hardpoint SelectedMount =>
        (uint)selectedHardpoint < (uint)components.Count
            ? components[selectedHardpoint] as Hardpoint
            : null;

    private FiringArcSector SelectedArc =>
        (uint)selectedArc < (uint)shownArcs.Count ? shownArcs[selectedArc] : null;

    internal readonly struct ViewState
    {
        internal readonly Vector2 Angles;
        internal readonly float Zoom;
        internal readonly bool CombatMap;

        /// <summary>
        /// Captures the camera framing so it can be restored after a tool change.
        /// </summary>
        /// <param name="angles">The preview camera orbit angles.</param>
        /// <param name="zoom">The preview magnification.</param>
        /// <param name="combatMap">Whether the preview is framed at battle scale.</param>
        internal ViewState(Vector2 angles, float zoom, bool combatMap)
        {
            Angles = angles;
            Zoom = zoom;
            CombatMap = combatMap;
        }
    }

    internal ViewState? CurrentView =>
        viewBeforeDrawing
        ?? (modelMount != null ? new ViewState(viewAngles, zoom, framingCombatMap) : null);
    internal event Action ViewChanged;
    internal event Action<FiringArcSector, bool> ArcDragged;
    internal event Action<double, bool> RangeEdited;

    private double AuthoredWeaponRange =>
        (uint)selectedHardpoint < (uint)components.Count
        && (components[selectedHardpoint] as Hardpoint)?.Banks?.ElementAtOrDefault(
            selectedWeaponBank
        )
            is { } weapon
            ? Math.Max(0, weaponRangeDraft ?? weapon.Range)
            : 0;

    private float SelectedWeaponRange =>
        (float)Math.Min(AuthoredWeaponRange, float.MaxValue / (8d * _maxTextureDimension));

    private double ViewWidth => 2d * camera.orthographicSize * camera.aspect;

    /// <summary>
    /// Rotates the loaded model around its center while dragging the preview.
    /// </summary>
    /// <param name="eventData">The left-button movement over the preview.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (
            modelMount == null
            || authoredCamera != null
            || previewBillboard != null
            || eventData.button != PointerEventData.InputButton.Left
            || eventData.pointerId == cancelledPointer
        )
            return;

        if (boundsDrag.HasValue)
        {
            if (eventData.pointerId == dragPointer && TryGetPreviewPoint(eventData, out var cursor))
                DragBounds(cursor);
            return;
        }

        if (DrawingArc)
        {
            if (
                arcDrawing.HasValue
                && eventData.pointerId == dragPointer
                && TryGetPreviewPoint(eventData, out var point)
            )
                DraftArc(point);
            return;
        }

        if (rangeDrag != null)
        {
            if (eventData.pointerId == dragPointer && TryGetPreviewPoint(eventData, out var point))
                DragRangeHandle(point.x);
            return;
        }

        if (arcDrag != null && dragPointer == eventData.pointerId)
        {
            if (TryGetPreviewPoint(eventData, out Vector2 point))
                DragArcHandle(point);
            return;
        }

        if (draggedHardpoint >= 0 && dragPointer == eventData.pointerId)
        {
            if (TryGetPreviewPoint(eventData, out Vector2 cursor))
            {
                draggedPosition = FromPreviewWorld(
                    camera.ViewportToWorldPoint(new Vector3(cursor.x, cursor.y, 0f) + dragOffset)
                );
                UpdateMarkers();
            }
            return;
        }

        viewAngles.x = Mathf.Clamp(viewAngles.x - eventData.delta.y * 0.25f, -90f, 90f);
        viewAngles.y = Mathf.Repeat(viewAngles.y + eventData.delta.x * 0.25f, 360f);
        RotateModel(modelMount.transform);
        UpdateMarkers();
        OnPointerMove(eventData);
    }

    /// <summary>
    /// Zooms the model while leaving its orientation and authored scale unchanged.
    /// </summary>
    /// <param name="eventData">The wheel movement over the preview.</param>
    public void OnScroll(PointerEventData eventData)
    {
        if (modelMount == null || authoredCamera != null || DrawingArc || HasPreviewDrag)
            return;

        float steps = Mathf.Clamp(eventData.scrollDelta.y, -1f, 1f);
        SetZoom(zoom * Mathf.Pow(1.05f, steps));
        OnPointerMove(eventData);
    }

    /// <summary>
    /// Restores the fitted model and its starting pose.
    /// </summary>
    internal void ResetView()
    {
        if (modelMount == null)
            return;

        CancelArcDrawing();
        if (authoredCamera != null)
        {
            cameraDropdown.SetValueWithoutNotify(0);
            SelectAuthoredCamera(0);
        }
        RestoreShipView(new ViewState(_initialViewAngles, 1f, false));
    }

    /// <summary>
    /// Applies the saved camera angles, zoom, and map framing.
    /// </summary>
    /// <param name="view">The preview state to restore.</param>
    internal void RestoreView(ViewState view)
    {
        framingCombatMap = view.CombatMap;
        viewAngles = view.Angles;
        if (previewBillboard == null)
            RotateModel(modelMount.transform);
        SetZoom(view.Zoom);
    }

    /// <summary>
    /// Shows the full bearing and elevation grid over the selected ship.
    /// </summary>
    internal void ToggleArcDrawing()
    {
        if (CancelArcDrawing() || !CanDrawArc || SelectedMount is not { } mount)
            return;

        viewBeforeDrawing = CurrentView;
        draggedHardpoint = -1;
        arcDrag = null;
        rangeDrag = null;
        if (firingArcPlot == null)
        {
            firingArcPlot = CreateOverlay<ContentEditorFiringArcPlot>(transform, "Firing arc plot");
            firingArcPlot.InitializeLabels(rangeReadout, SetPlottedElevationLimit);
        }
        firingArcPlot.Begin(GetArcBounds(mount, SelectedArc).center.x);
        if (framingCombatMap)
            RestoreView(shipViewBeforeMap ?? new ViewState(_initialViewAngles, 1f, false));
        else
        {
            UpdateMarkers();
            ViewChanged?.Invoke();
        }
    }

    /// <summary>
    /// Cancels the active drawing gesture and restores the previous view.
    /// </summary>
    /// <returns>Whether an arc-drawing gesture was canceled.</returns>
    internal bool CancelArcDrawing()
    {
        if (viewBeforeDrawing is not { } previous)
            return false;
        viewBeforeDrawing = null;
        arcDrawing = null;
        drawnArc = null;
        firingArcPlot.gameObject.SetActive(false);
        RestoreView(previous);
        ArcDragged?.Invoke(null, false);
        return true;
    }

    /// <summary>
    /// Extends one selected elevation edge to its vertical limit.
    /// </summary>
    /// <param name="handle">The boundary or aim grip being edited.</param>
    private void SetPlottedElevationLimit(ArcHandle handle)
    {
        if (
            !DrawingArc
            || arcDrawing.HasValue
            || SelectedMount is not { } mount
            || SelectedArc is not { } arc
        )
            return;

        float elevation = handle == ArcHandle.MinElevation ? -90f : 90f;
        FiringArcSector edit = AdjustArc(
            arc,
            GetArcBounds(mount, arc),
            mount.FacingDegrees,
            handle,
            new Vector2(0, elevation)
        );
        if (edit != null)
            ArcDragged?.Invoke(edit, true);
    }

    /// <summary>
    /// Switches between the battlefield scale and the last close-up camera pose.
    /// </summary>
    internal void ToggleRangeView()
    {
        if (modelMount == null)
            return;

        CancelArcDrawing();
        SetHullPlacement(false);
        if (framingCombatMap)
        {
            RestoreShipView();
            return;
        }
        shipViewBeforeMap = CurrentView;
        RestoreView(new ViewState(_mapViewAngles, 1f, true));
    }

    /// <summary>
    /// Returns from the map to the previous inspection view.
    /// </summary>
    /// <param name="view">The preview state to restore.</param>
    private void RestoreShipView(ViewState? view = null)
    {
        ViewState closeUp =
            view ?? shipViewBeforeMap ?? new ViewState(_initialViewAngles, 1f, false);
        shipViewBeforeMap = null;
        RestoreView(closeUp);
    }

    /// <summary>
    /// Refreshes the viewport using the current range draft.
    /// </summary>
    /// <param name="value">The draft distance, or null to use the saved distance.</param>
    internal void PreviewWeaponRange(double? value)
    {
        if (weaponRangeDraft == value)
            return;
        weaponRangeDraft = value;
        UpdateMarkers();
    }

    /// <summary>
    /// Adjusts the fixed camera's magnification and updates the viewer readout.
    /// </summary>
    /// <param name="value">The requested magnification relative to fit.</param>
    private void SetZoom(float value)
    {
        zoom = Mathf.Clamp(value, 0.45f, 3f);
        if (!framingCombatMap)
            UpdateCameraZoom();
        UpdateMarkers();
        ViewChanged?.Invoke();
    }

    /// <summary>
    /// Matches the preview's aspect ratio to its allocated space while retaining the current view.
    /// </summary>
    /// <param name="width">The viewport width.</param>
    /// <param name="height">The viewport height.</param>
    internal void ResizeViewport(int width, int height)
    {
        float scale = Mathf.Min(1f, (float)_maxTextureDimension / Mathf.Max(1, width, height));
        Vector2Int next = new(
            Mathf.Max(1, Mathf.RoundToInt(width * scale)),
            Mathf.Max(1, Mathf.RoundToInt(height * scale))
        );
        if (viewport == next)
            return;

        viewport = next;
        if (modelMount != null)
        {
            CreateTexture(instance?.UsesAuthoredMaterials == true);
            UpdateMarkers();
        }
    }

    /// <summary>
    /// Includes the preview backdrop in the HDR target so bloom extends beyond the hull.
    /// </summary>
    /// <param name="color">The inspector's viewport surface color.</param>
    internal void SetViewportBackground(Color color)
    {
        if (camera != null && instance?.UsesAuthoredMaterials == true)
            camera.backgroundColor = color;
    }

    /// <summary>
    /// Replaces the camera target for the current viewport.
    /// </summary>
    /// <param name="hdr">Whether the model requires an HDR target for its authored materials.</param>
    private void CreateTexture(bool hdr = false)
    {
        ReleaseTexture(camera, ref texture);
        RenderTextureFormat format =
            hdr && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                ? RenderTextureFormat.ARGBHalf
                : RenderTextureFormat.ARGB32;
        texture = new RenderTexture(viewport.x, viewport.y, 24, format)
        {
            name = "Content model preview",
        };
        camera.targetTexture = texture;
        camera.aspect = (float)viewport.x / viewport.y;
        if (authoredCamera == null)
            UpdateCameraZoom();
        else
            UpdateAuthoredCamera();
    }

    /// <summary>
    /// Fits the model on both screen axes at the current magnification.
    /// </summary>
    private void UpdateCameraZoom()
    {
        float safeAspect = Mathf.Min(1f, camera.aspect);
        float fit = modelRadius * 1.05f / safeAspect;
        if (appliedModelScale.HasValue)
            fit = Mathf.Max(
                modelRadius * 0.65f / safeAspect,
                1.16f * Mathf.Max(placementViewExtents.y, placementViewExtents.x / camera.aspect)
            );
        Vector3 center = modelCenter;
        if (framingCombatMap && modelMount != null)
        {
            center = modelMount.transform.position;
            float mapRadius = _mapDepth * Mathf.Sqrt(0.5f);
            fit = Mathf.Max(fit, 1.12f * Mathf.Max(mapRadius, SelectedWeaponRange) / safeAspect);
        }
        camera.transform.position = center - camera.transform.forward * (modelRadius * 3f + 1f);
        camera.orthographicSize = Mathf.Max(0.01f, fit / zoom);
    }

    /// <summary>
    /// Releases the render target before changing the viewport or closing the preview.
    /// </summary>
    /// <param name="owner">The camera holding the render target.</param>
    /// <param name="target">The target position of the grip.</param>
    private static void ReleaseTexture(Camera owner, ref RenderTexture target)
    {
        if (owner != null)
            owner.targetTexture = null;
        if (target == null)
            return;

        target.Release();
        if (Application.isPlaying)
            Object.Destroy(target);
        else
            Object.DestroyImmediate(target);
        target = null;
    }

    /// <summary>
    /// Displays the selected detail level from the ship's authored artwork.
    /// </summary>
    /// <param name="assets">The working pack's asset resolver.</param>
    /// <param name="model">The model address and authored sprites.</param>
    /// <param name="level">The requested detail level.</param>
    /// <param name="useSprites">Whether the ship supports fighter sprites.</param>
    /// <param name="ready">Reflows the form when the preview is available.</param>
    /// <param name="reportError">Reports a load error while the selection is current.</param>
    /// <param name="modelScale">The authored scale of the model in the battle.</param>
    /// <param name="billboard">The station image shown beside the superlaser preview.</param>
    /// <param name="renderSpriteInScene">Renders fighter art into the camera for a weapon preview.</param>
    internal void Show(
        ContentAssets assets,
        ShipModel model,
        int level,
        bool useSprites,
        Action ready,
        Action<string> reportError,
        float? modelScale = null,
        string billboard = null,
        bool renderSpriteInScene = false
    )
    {
        bool sameFile = ReferenceEquals(source, assets) && artwork?.ModelPath == model?.ModelPath;
        if (
            sameFile
            && detailLevel == level
            && allowSprites == useSprites
            && appliedModelScale == modelScale
            && billboardAddress == billboard
            && renderSprite == renderSpriteInScene
            && (!useSprites || SameSprites(artwork, model))
        )
            return;

        ContentModelCache retainedCache = sameFile ? cache : null;
        ViewState? retainedView = sameFile && appliedModelScale == modelScale ? CurrentView : null;
        if (retainedCache != null)
            cache = null;
        Clear();
        if (assets == null || model == null)
        {
            retainedCache?.Dispose();
            return;
        }

        source = assets;
        artwork = model;
        detailLevel = level;
        allowSprites = useSprites;
        appliedModelScale = modelScale;
        billboardAddress = billboard;
        renderSprite = renderSpriteInScene;
        cache = retainedCache;
        if (cache == null && !string.IsNullOrWhiteSpace(model.ModelPath))
            cache = new ContentModelCache(assets);
        pending = new CancellationTokenSource();
        _ = LoadAsync(pending.Token, retainedView, ready, reportError);
    }

    /// <summary>
    /// Checks whether two preview requests use the same authored sprite paths.
    /// </summary>
    /// <param name="first">The previous preview artwork.</param>
    /// <param name="second">The requested preview artwork.</param>
    /// <returns>Whether the sprite lists agree at all three levels.</returns>
    private static bool SameSprites(ShipModel first, ShipModel second) =>
        Paths(first?.HighDetailSpritePaths).SequenceEqual(Paths(second?.HighDetailSpritePaths))
        && Paths(first?.MediumDetailSpritePaths)
            .SequenceEqual(Paths(second?.MediumDetailSpritePaths))
        && Paths(first?.LowDetailSpritePaths).SequenceEqual(Paths(second?.LowDetailSpritePaths));

    /// <summary>
    /// Reads a detail level's ordered sprite paths.
    /// </summary>
    /// <param name="paths">The authored sprite paths for this level.</param>
    /// <returns>The supplied paths, or an empty sequence.</returns>
    private static IEnumerable<string> Paths(IReadOnlyList<string> paths) =>
        paths ?? Array.Empty<string>();

    /// <summary>
    /// Cancels the current selection and releases its scene and render resources.
    /// </summary>
    internal void Clear()
    {
        StopWeaponPreview();
        ClearPreviewBillboard();
        pending?.Cancel();
        pending?.Dispose();
        pending = null;
        LoadFailed = false;
        SpriteAddress = null;
        billboardAddress = null;
        renderSprite = false;
        previewBounds = null;
        boundsDrag = null;
        ClearHardpoints();
        hullMeshes = Array.Empty<MeshFilter>();
        hullColliders = null;
        appliedModelScale = null;
        if (TryGetComponent(out RawImage preview))
            preview.raycastTarget = false;
        ClearNativeControls();
        if (camera != null)
            camera.backgroundColor = Color.clear;
        if (camera != null)
        {
            camera.enabled = false;
            camera.GetUniversalAdditionalCameraData().requiresColorOption =
                CameraOverrideOption.Off;
        }
        ReleaseTexture(camera, ref texture);
        instance?.Dispose();
        instance = null;
        modelNodePaths = Array.Empty<string>();
        DestroyMount(modelMount);
        modelMount = null;
        foreach (Material material in previewMaterials.Values)
        {
            if (Application.isPlaying)
                Object.Destroy(material);
            else
                Object.DestroyImmediate(material);
        }
        previewMaterials.Clear();
        cache?.Dispose();
        cache = null;
        source = null;
        artwork = null;
    }

    /// <summary>
    /// Releases rendering and model resources when the preview control is destroyed.
    /// </summary>
    private void OnDestroy() => Clear();

    /// <summary>
    /// Loads the scene or sprite chosen for the current preview request.
    /// </summary>
    /// <param name="cancellation">The token invalidated when the selection changes.</param>
    /// <param name="retainedView">The existing camera framing when switching details.</param>
    /// <param name="ready">The callback that reveals the loaded artwork.</param>
    /// <param name="reportError">The callback that reports a GLB load failure.</param>
    /// <returns>The preview load and framing task.</returns>
    private async Task LoadAsync(
        CancellationToken cancellation,
        ViewState? retainedView,
        Action ready,
        Action<string> reportError
    )
    {
        ContentModelCache loading = cache;
        ShipModel model = artwork;
        int level = detailLevel;
        bool useSprites = allowSprites;
        float? scale = appliedModelScale;
        ContentModelInstance loaded = null;
        GameObject mount = null;
        try
        {
            await Task.Yield();
            cancellation.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(billboardAddress))
            {
                ShowPreviewBillboard(billboardAddress, _mapDepth * 0.5f);
                ready();
                return;
            }
            var details = await ShipModelArtwork.ResolveAsync(
                model,
                loading,
                useSprites,
                cancellation
            );
            cancellation.ThrowIfCancellationRequested();
            var detail = details[level];
            if (detail.SceneIndex is not int sceneIndex)
            {
                SpriteAddress = detail.Sprites?.FirstOrDefault(path =>
                    !string.IsNullOrWhiteSpace(path)
                );
                if (SpriteAddress != null)
                {
                    if (renderSprite)
                        ShowPreviewBillboard(SpriteAddress, 0.3f);
                    ready();
                }
                return;
            }

            mount = new GameObject("Preview model");
            mount.transform.SetParent(camera.transform.parent, false);
            // Keep the preview pivot separate from a scene root reused by glTFast.
            Transform geometry = new GameObject("Geometry").transform;
            geometry.SetParent(mount.transform, false);
            loaded = await loading.InstantiateAsync(
                model.ModelPath,
                geometry,
                cancellation,
                sceneIndex
            );
            cancellation.ThrowIfCancellationRequested();
            if (scale is float authoredScale)
                loaded.ModelRoot.localScale = Vector3.one * authoredScale;
            if (
                !Frame(
                    loaded.ModelRoot,
                    mount.transform,
                    loaded.UsesAuthoredMaterials || loaded.MaterialVariants.Count > 0
                )
            )
                throw new InvalidOperationException("The GLB has no renderable model.");

            camera.orthographic = true;
            camera.GetUniversalAdditionalCameraData().requiresColorOption = loaded.UsesTransmission
                ? CameraOverrideOption.On
                : CameraOverrideOption.Off;
            CreateTexture(loaded.UsesAuthoredMaterials);
            camera.enabled = true;
            GetComponent<RawImage>().raycastTarget = true;
            instance = loaded;
            modelMount = mount;
            LoadNativeControls(loaded);
            foreach (LODGroup group in loaded.GetDetailGroups())
                group.ForceLOD(Mathf.Min(level, group.lodCount - 1));
            modelNodePaths = GetModelNodePaths(loaded.ModelRoot, "")
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Prepend(".")
                .ToArray();
            hullMeshes = loaded
                .ModelRoot.GetComponentsInChildren<MeshFilter>()
                .Where(filter =>
                    filter.sharedMesh != null && filter.GetComponent<Renderer>()?.enabled == true
                )
                .ToArray();
            if (retainedView is { } view)
                RestoreView(view);
            else
                UpdateMarkers();
            mount = null;
            loaded = null;
            ready();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                LoadFailed = true;
                reportError($"Model preview could not load. {exception.Message}");
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            loaded?.Dispose();
            DestroyMount(mount);
        }
    }

    /// <summary>
    /// Binds the installed components to the interactive model overlay.
    /// </summary>
    /// <param name="installed">The components available for preview.</param>
    /// <param name="selected">The active selection index, or minus one.</param>
    /// <param name="select">The action that selects a component.</param>
    /// <param name="move">Applies a position and indicates whether it was placed on the hull.</param>
    /// <param name="bankIndex">The weapon bank whose range is displayed.</param>
    /// <param name="reportError">Reports a component model that could not be previewed.</param>
    internal void ShowComponents(
        IReadOnlyList<ShipComponent> installed,
        int selected,
        Action<int> select,
        Action<int, ShipPosition, bool> move,
        int bankIndex = 0,
        Action<string> reportError = null
    )
    {
        if (
            selectedHardpoint != selected
            || selectedWeaponBank != bankIndex
            || installed.Count != components.Count
            || !installed
                .Zip(
                    components,
                    (next, previous) =>
                        next.Position == previous.Position
                        && next.ModelNodePath == previous.ModelNodePath
                        && (next as Hardpoint)?.FacingDegrees
                            == (previous as Hardpoint)?.FacingDegrees
                )
                .All(matches => matches)
        )
        {
            StopWeaponPreview();
            CancelArcDrawing();
            draggedHardpoint = -1;
            arcDrag = null;
            rangeDrag = null;
            weaponRangeDraft = null;
            SetHullPlacement(false);
        }
        components = installed;
        selectedHardpoint = selected;
        selectedWeaponBank = bankIndex;
        selectHardpoint = select;
        moveHardpoint = move;
        if (framingCombatMap && SelectedMount == null)
            RestoreShipView();
        ShowComponentModels(reportError);
        UpdateMarkers();
    }

    /// <summary>
    /// Clears the selected model's hardpoint markers and placement state.
    /// </summary>
    internal void ClearHardpoints()
    {
        if (selectedHardpoint >= 0)
            StopWeaponPreview();
        ClearComponentModels();
        ViewState? previous = viewBeforeDrawing;
        viewBeforeDrawing = null;
        arcDrawing = null;
        drawnArc = null;
        if (firingArcPlot != null)
            firingArcPlot.gameObject.SetActive(false);
        draggedHardpoint = -1;
        arcDrag = null;
        selectedHardpoint = -1;
        selectedWeaponBank = 0;
        components = Array.Empty<ShipComponent>();
        selectHardpoint = null;
        moveHardpoint = null;
        shownArcs = Array.Empty<FiringArcSector>();
        selectedArc = -1;
        weaponRangeDraft = null;
        rangeDrag = null;
        SetHullPlacement(false);
        if (previous is { } view && modelMount != null)
            RestoreView(view);
        if (framingCombatMap && modelMount != null)
            RestoreShipView();
        shipViewBeforeMap = null;
        SetCombatMapBackground(null);
        if (rangeReadout != null)
            rangeReadout.gameObject.SetActive(false);
        if (markers != null)
            markers.gameObject.SetActive(false);
    }

    /// <summary>
    /// Enumerates the addressable nodes in a model hierarchy.
    /// </summary>
    /// <param name="root">The current node in the hierarchy.</param>
    /// <param name="path">Its path relative to the model root.</param>
    /// <returns>Paths for the addressable descendants.</returns>
    private static IEnumerable<string> GetModelNodePaths(Transform root, string path)
    {
        foreach (Transform child in root)
        {
            if (string.IsNullOrWhiteSpace(child.name) || child.name.Contains('/'))
                continue;
            string childPath = path.Length == 0 ? child.name : $"{path}/{child.name}";
            yield return childPath;
            foreach (string descendant in GetModelNodePaths(child, childPath))
                yield return descendant;
        }
    }

    /// <summary>
    /// Resolves a model attachment point in authored ship coordinates.
    /// </summary>
    /// <param name="path">The node path relative to the model root.</param>
    /// <returns>The point on the ship, or null when the node is unavailable.</returns>
    internal ShipPosition? GetModelNodePosition(string path)
    {
        Transform node = ContentModelInstance.FindNode(instance?.ModelRoot, path);
        return node == null ? null : FromPreviewWorld(node.position);
    }

    /// <summary>
    /// Resolves the position used by the component marker, model, and arc preview.
    /// </summary>
    /// <param name="index">The index of the installed component.</param>
    /// <returns>The dragged, authored, or attached position when available.</returns>
    private ShipPosition? ComponentPosition(int index) =>
        index == draggedHardpoint
            ? draggedPosition
            : components[index].Position ?? GetModelNodePosition(components[index].ModelNodePath);

    /// <summary>
    /// Loads component previews when the requested assets change.
    /// </summary>
    /// <param name="reportError">The action that reports a model load failure.</param>
    private void ShowComponentModels(Action<string> reportError)
    {
        if (modelMount == null || cache == null)
            return;
        var requested = components
            .Select((component, index) => (Index: index, Address: component.ModelPath))
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Address))
            .ToArray();
        if (componentAssets.SequenceEqual(requested))
            return;

        ClearComponentModels();
        componentAssets = requested;
        if (requested.Length == 0)
            return;
        pendingComponentModels = new CancellationTokenSource();
        foreach (var (index, address) in requested)
            _ = LoadComponentModelAsync(index, address, pendingComponentModels.Token, reportError);
    }

    /// <summary>
    /// Instantiates one component preview and registers its resources for cleanup.
    /// </summary>
    /// <param name="index">The index of the installed component.</param>
    /// <param name="address">The component's GLB address.</param>
    /// <param name="cancellation">The token for the current preview request.</param>
    /// <param name="reportError">The action that reports a model load failure.</param>
    /// <returns>The asynchronous preview load.</returns>
    private async Task LoadComponentModelAsync(
        int index,
        string address,
        CancellationToken cancellation,
        Action<string> reportError
    )
    {
        ContentModelInstance loaded = null;
        GameObject mount = new("Component model");
        mount.transform.SetParent(modelMount.transform, false);
        try
        {
            loaded = await cache.InstantiateAsync(address, mount.transform, cancellation);
            cancellation.ThrowIfCancellationRequested();
            foreach (Transform node in loaded.ModelRoot.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = camera.gameObject.layer;
            foreach (Renderer renderer in loaded.ModelRoot.GetComponentsInChildren<Renderer>(true))
                UsePreviewMaterials(renderer);
            UpdateComponentModelPose(index, mount.transform);
            componentModels.Add(index, (mount.transform, loaded));
            loaded = null;
            mount = null;
        }
        catch (Exception exception)
        {
            if (!cancellation.IsCancellationRequested)
                reportError?.Invoke(
                    $"Could not preview component model '{address}'. {exception.Message}"
                );
        }
        finally
        {
            loaded?.Dispose();
            DestroyMount(mount);
        }
    }

    /// <summary>
    /// Positions a component preview at its authored point and attachment orientation.
    /// </summary>
    /// <param name="index">The index of the installed component.</param>
    /// <param name="mount">The transform holding the component model.</param>
    private void UpdateComponentModelPose(int index, Transform mount)
    {
        ShipPosition? position = ComponentPosition(index);
        if (position is not { } point)
        {
            mount.gameObject.SetActive(false);
            return;
        }
        Transform node = ContentModelInstance.FindNode(
            instance.ModelRoot,
            components[index].ModelNodePath
        );
        mount.SetPositionAndRotation(
            GetComponentWorldPosition(point),
            node == null ? modelMount.transform.rotation : node.rotation
        );
        mount.localScale = Vector3.one * (appliedModelScale ?? 1f);
        mount.gameObject.SetActive(true);
    }

    /// <summary>
    /// Cancels pending component loads and releases the preview instances.
    /// </summary>
    private void ClearComponentModels()
    {
        pendingComponentModels?.Cancel();
        pendingComponentModels?.Dispose();
        pendingComponentModels = null;
        foreach (var (mount, model) in componentModels.Values)
        {
            model.Dispose();
            DestroyMount(mount.gameObject);
        }
        componentModels.Clear();
        componentAssets = Array.Empty<(int, string)>();
    }

    /// <summary>
    /// Starts a placement gesture for a new or existing hardpoint. The callback receives a point only on a hull hit.
    /// </summary>
    /// <param name="placeNew">The action that places a new mount, when requested.</param>
    /// <returns>Whether the preview could start a surface placement.</returns>
    internal bool BeginHullPlacement(Action<ShipPosition> placeNew = null)
    {
        if (!HasPreviewHull || (placeNew == null && selectedHardpoint < 0))
            return false;
        CancelArcDrawing();
        CancelHullPlacement();
        if (framingCombatMap)
            RestoreShipView();
        if (zoom < 1f)
            SetZoom(1f);
        placeNewHardpoint = placeNew;
        SetHullPlacement(true);
        return true;
    }

    /// <summary>
    /// Leaves hull placement and clears the pending action.
    /// </summary>
    /// <returns>Whether hull placement was active.</returns>
    internal bool CancelHullPlacement()
    {
        if (!PlacingOnHull)
            return false;
        SetHullPlacement(false);
        return true;
    }

    /// <summary>
    /// Discards a pending placement or drag without writing to the project.
    /// </summary>
    /// <returns>Whether an active preview tool was canceled.</returns>
    internal bool CancelHardpointTool()
    {
        bool dragging = HasPreviewDrag;
        if (dragging)
            cancelledPointer = dragPointer;
        if (CancelArcDrawing() || CancelHullPlacement())
            return true;
        if (!dragging)
            return false;

        boundsDrag = null;
        if (arcDrag != null)
        {
            arcDrag = null;
            ArcDragged?.Invoke(null, false);
        }
        if (rangeDrag is { } range)
        {
            rangeDrag = null;
            RangeEdited?.Invoke(range.Original, false);
        }
        draggedHardpoint = -1;
        UpdateMarkers();
        return true;
    }

    /// <summary>
    /// Cancels an unfinished gesture when the application loses focus.
    /// </summary>
    /// <param name="focused">Whether the application has focus.</param>
    private void OnApplicationFocus(bool focused)
    {
        if (!focused && HasPreviewDrag)
            CancelHardpointTool();
    }

    /// <summary>
    /// Highlights the chart's selected arc at the weapon mount.
    /// </summary>
    /// <param name="arcs">The regions to display at the selected mount.</param>
    /// <param name="selection">The highlighted region index, or minus one.</param>
    internal void ShowFiringArcs(IReadOnlyList<FiringArcSector> arcs, int selection)
    {
        shownArcs = arcs;
        selectedArc = selection;
        UpdateMarkers();
    }

    /// <summary>
    /// Switches hull placement on or off and updates its controls.
    /// </summary>
    /// <param name="active">Whether hull placement is active.</param>
    private void SetHullPlacement(bool active)
    {
        if (PlacingOnHull == active)
            return;
        PlacingOnHull = active;
        if (!active)
            placeNewHardpoint = null;
        markers?.ShowPlacementPreview(null);
        UpdateMarkers();
        PlacementChanged?.Invoke();
    }

    /// <summary>
    /// Tracks the hull cursor or the arc being edited.
    /// </summary>
    /// <param name="eventData">The input event for the preview.</param>
    public void OnPointerMove(PointerEventData eventData)
    {
        if (markers == null || !TryGetPreviewPoint(eventData, out Vector2 cursor))
            return;
        if (DrawingArc)
            firingArcPlot.TrackPointer(firingArcPlot.CanStart(cursor) ? cursor : null);
        else if (PlacingOnHull)
            markers.ShowPlacementPreview(
                TryGetHullPoint(cursor, out Vector3 hit) ? camera.WorldToViewportPoint(hit) : null
            );
        else
            markers.Highlight(cursor);
    }

    /// <summary>
    /// Clears the transient hover state when the pointer leaves.
    /// </summary>
    /// <param name="eventData">The input event for the preview.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        markers?.ShowPlacementPreview(null);
        markers?.Highlight(null);
        if (DrawingArc)
            firingArcPlot.TrackPointer(null);
    }

    /// <summary>
    /// Grabs a visible marker while retaining its view depth and the pointer offset.
    /// </summary>
    /// <param name="eventData">The input event for the preview.</param>
    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.pointerId == cancelledPointer)
            cancelledPointer = null;
        if (
            eventData.button != PointerEventData.InputButton.Left
            || PlacingOnHull
            || modelMount == null
            || markers == null
            || rangeDrag != null
            || !TryGetPreviewPoint(eventData, out Vector2 cursor)
        )
            return;
        if (TryGrabBoundsHandle(cursor))
        {
            dragPointer = eventData.pointerId;
            return;
        }
        if (DrawingArc)
        {
            if (SelectedArc is not { } original || !firingArcPlot.CanStart(cursor))
                return;
            arcDrawing = (cursor, original, firingArcPlot.PickHandle(cursor));
            drawnArc = null;
            dragPointer = eventData.pointerId;
            return;
        }
        if (markers.PickRangeHandle(cursor))
        {
            double range = AuthoredWeaponRange;
            rangeDrag = (range, range, Mathf.Clamp01(cursor.x));
            dragPointer = eventData.pointerId;
            return;
        }
        if (TryGrabArcHandle(cursor))
        {
            dragPointer = eventData.pointerId;
            return;
        }
        draggedHardpoint = markers.Pick(cursor);
        if (draggedHardpoint < 0)
            return;
        dragPointer = eventData.pointerId;
        draggedPosition = (
            components[draggedHardpoint].Position
            ?? GetModelNodePosition(components[draggedHardpoint].ModelNodePath)
        ).GetValueOrDefault();
        dragOffset = Project(draggedPosition) - new Vector3(cursor.x, cursor.y, 0f);
        UpdateMarkers();
    }

    /// <summary>
    /// Commits one placement for the whole gesture or selects a clicked marker.
    /// </summary>
    /// <param name="eventData">The input event for the preview.</param>
    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;
        if (eventData.pointerId == cancelledPointer)
        {
            cancelledPointer = null;
            return;
        }
        if (boundsDrag is { } box && eventData.pointerId == dragPointer)
        {
            boundsDrag = null;
            UpdateMarkers();
            if (box.Value.Center != box.Original.Center || box.Value.Size != box.Original.Size)
                applyBounds?.Invoke(box.Value);
            return;
        }
        if (rangeDrag is { } range && eventData.pointerId == dragPointer)
        {
            rangeDrag = null;
            double value = Math.Round(range.Value, 4);
            if (range.Value != range.Original && value != range.Original)
                RangeEdited?.Invoke(value, true);
            UpdateMarkers();
            return;
        }
        if (DrawingArc)
        {
            if (arcDrawing is { } gesture && eventData.pointerId == dragPointer)
            {
                if (TryGetPreviewPoint(eventData, out Vector2 release))
                {
                    DraftArc(release);
                    if (
                        drawnArc == null
                        && gesture.Handle == null
                        && PixelTravel(gesture.Press, release).sqrMagnitude
                            < _arcGestureThreshold * _arcGestureThreshold
                    )
                        firingArcPlot.CenterOn(firingArcPlot.ReadAngles(release).x);
                }
                arcDrawing = null;
                FiringArcSector edit = drawnArc;
                drawnArc = null;
                if (edit != null)
                    ArcDragged?.Invoke(edit, true);
            }
            return;
        }
        if (arcDrag != null && eventData.pointerId == dragPointer)
        {
            ArcDrag finished = arcDrag;
            arcDrag = null;
            if (finished.Coverage != null)
                ArcDragged?.Invoke(finished.Coverage, true);
            return;
        }
        if (draggedHardpoint >= 0 && eventData.pointerId == dragPointer)
        {
            int index = draggedHardpoint;
            draggedHardpoint = -1;
            if (draggedPosition != ComponentPosition(index).GetValueOrDefault())
                moveHardpoint?.Invoke(index, draggedPosition, false);
            else
                selectHardpoint?.Invoke(index);
            UpdateMarkers();
        }
        else if (
            PlacingOnHull
            && !eventData.dragging
            && TryGetPreviewPoint(eventData, out Vector2 cursor)
            && TryGetHullPoint(cursor, out Vector3 hit)
        )
        {
            Action<ShipPosition> add = placeNewHardpoint;
            int index = add == null ? selectedHardpoint : -1;
            ShipPosition position = FromPreviewWorld(hit);
            SetHullPlacement(false);
            if (add != null)
                add(position);
            else
                moveHardpoint?.Invoke(index, position, true);
        }
    }

    /// <summary>
    /// Maps the input event into the normalized model viewport.
    /// </summary>
    /// <param name="eventData">The input event for the preview.</param>
    /// <param name="point">The normalized pointer position.</param>
    /// <returns>Whether the event could be mapped to the preview.</returns>
    private bool TryGetPreviewPoint(PointerEventData eventData, out Vector2 point)
    {
        RectTransform image = (RectTransform)transform;
        Rect bounds = image.rect;
        point = default;
        if (
            bounds.width <= 0f
            || bounds.height <= 0f
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                image,
                eventData.position,
                eventData.pressEventCamera ?? eventData.enterEventCamera,
                out Vector2 local
            )
        )
            return false;
        point = new Vector2(
            (local.x - bounds.xMin) / bounds.width,
            (local.y - bounds.yMin) / bounds.height
        );
        return true;
    }

    /// <summary>
    /// Projects a component point into the model viewport.
    /// </summary>
    /// <param name="position">The point in ship coordinates.</param>
    /// <returns>The normalized viewport point and its depth.</returns>
    private Vector3 Project(ShipPosition position) =>
        camera.WorldToViewportPoint(GetComponentWorldPosition(position));

    /// <summary>
    /// Resolves an authored component point in the preview rig.
    /// </summary>
    /// <param name="position">The point in ship coordinates.</param>
    /// <returns>The point in preview world coordinates.</returns>
    private Vector3 GetComponentWorldPosition(ShipPosition position) =>
        modelMount.transform.TransformPoint(
            ContentModelInstance.ToModelPosition(position) * (appliedModelScale ?? 1f)
        );

    /// <summary>
    /// Converts a preview point into the ship coordinates used for hardpoint placement.
    /// </summary>
    /// <param name="worldPoint">The position in the preview scene.</param>
    /// <returns>The point in ship coordinates.</returns>
    private ShipPosition FromPreviewWorld(Vector3 worldPoint) =>
        ContentModelInstance.ToShipPosition(
            modelMount.transform.InverseTransformPoint(worldPoint) / (appliedModelScale ?? 1f)
        );

    /// <summary>
    /// Finds the nearest model surface under the pointer.
    /// </summary>
    /// <param name="cursor">The pointer in normalized preview coordinates.</param>
    /// <param name="position">The intersected point in preview-world coordinates.</param>
    /// <returns>Whether the pointer intersects the preview hull.</returns>
    private bool TryGetHullPoint(Vector2 cursor, out Vector3 position)
    {
        position = default;
        if (!CanPlaceOnHull || cursor.x < 0f || cursor.x > 1f || cursor.y < 0f || cursor.y > 1f)
            return false;
        hullColliders ??= hullMeshes
            .Select(filter =>
            {
                MeshCollider collider = filter.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = filter.sharedMesh;
                return collider;
            })
            .ToArray();
        if (hullTransformsDirty)
        {
            Physics.SyncTransforms();
            hullTransformsDirty = false;
        }
        Ray ray = camera.ViewportPointToRay(new Vector3(cursor.x, cursor.y));
        float distance = camera.farClipPlane;
        bool found = false;
        foreach (MeshCollider collider in hullColliders)
            if (collider.Raycast(ray, out RaycastHit hit, distance))
            {
                distance = hit.distance;
                position = hit.point;
                found = true;
            }
        return found;
    }

    /// <summary>
    /// Projects mount markers and the selected arc into the preview viewport.
    /// </summary>
    private void UpdateMarkers()
    {
        if (modelMount == null)
        {
            if (markers != null)
                markers.gameObject.SetActive(false);
            return;
        }
        Hardpoint mount = SelectedMount;
        markers ??= CreateOverlay<ContentEditorHardpointMarkers>(transform, "Hardpoint markers");
        markers.gameObject.SetActive(true);
        if (framingCombatMap && rangeDrag == null)
            UpdateCameraZoom();

        Vector3[] points = new Vector3[components.Count];
        for (int index = 0; index < points.Length; index++)
        {
            ShipPosition? position = ComponentPosition(index);
            if (position is { } point)
                points[index] = Project(point);
        }
        foreach (var component in componentModels)
            UpdateComponentModelPose(component.Key, component.Value.Mount);
        bool showingBounds = ProjectBounds();
        ArcVolume[] volumes = Array.Empty<ArcVolume>();
        Vector3[] handles = Array.Empty<Vector3>();
        Vector3? handleOrigin = null;
        Vector3[] boundary = framingCombatMap ? ProjectMapBoundary() : null;
        Vector3? smallShip = null;
        if (
            framingCombatMap
            && modelRadius * ((RectTransform)transform).rect.height < 20 * camera.orthographicSize
        )
            smallShip = camera.WorldToViewportPoint(modelCenter);

        if (DrawingArc && mount != null)
            firingArcPlot.Show(mount.FacingDegrees, shownArcs, selectedArc);
        else if (!showingBounds && !PlacingOnHull && mount != null && SelectedArc is { } arc)
        {
            (Vector3 muzzle, float guideRadius) = GetAngularFrame();
            Vector3 origin = framingCombatMap ? modelMount.transform.position : muzzle;
            float radius = framingCombatMap ? SelectedWeaponRange : guideRadius;
            if (radius > 0)
                volumes = ProjectVolumes(mount, origin, radius);
            if (!framingCombatMap && guideRadius > 0)
            {
                handles = ProjectLimits(mount, arc, muzzle, guideRadius);
                handleOrigin = camera.WorldToViewportPoint(muzzle);
            }
        }

        bool showRange =
            framingCombatMap && mount != null && SelectedArc != null && RangeEdited != null;
        if (rangeReadout != null)
        {
            rangeReadout.gameObject.SetActive(showRange);
            if (showRange)
            {
                double range = AuthoredWeaponRange;
                string format = range >= 1e9 ? "G4" : "#,0.####";
                rangeReadout.text =
                    $"Range {range.ToString(format, CultureInfo.InvariantCulture)}  ·  Duel map {_mapDepth:0} wide";
            }
        }
        markers.Render(
            points,
            draggedHardpoint >= 0 ? draggedHardpoint : selectedHardpoint,
            volumes,
            handles,
            handleOrigin,
            smallShip,
            boundary,
            showRange ? ProjectRangeGuide() : null
        );
    }

    /// <summary>
    /// Sets the background shown in the battle-scale preview.
    /// </summary>
    /// <param name="background">The battlefield background texture.</param>
    internal void SetCombatMapBackground(Texture2D background)
    {
        if (combatMapBackground == null)
            return;
        combatMapBackground.texture = background;
        combatMapBackground.gameObject.SetActive(background != null);
    }

    /// <summary>
    /// Projects the battlefield boundary through the current preview camera.
    /// </summary>
    /// <returns>The visible perimeter points in viewport coordinates.</returns>
    private Vector3[] ProjectMapBoundary()
    {
        float half = 0.5f * _mapDepth;
        Transform ship = modelMount.transform;
        Vector3 bottomLeft = ProjectMapPoint(half, half);
        Vector3 bottomRight = ProjectMapPoint(-half, half);
        Vector3 topRight = ProjectMapPoint(-half, -half);
        Vector3 topLeft = ProjectMapPoint(half, -half);
        return new[]
        {
            bottomLeft,
            bottomRight,
            bottomRight,
            topRight,
            topRight,
            topLeft,
            topLeft,
            bottomLeft,
        };

        Vector3 ProjectMapPoint(float x, float z) =>
            camera.WorldToViewportPoint(ship.TransformPoint(new Vector3(x, 0, z)));
    }

    /// <summary>
    /// Projects range horizontally from the ship at the current battlefield scale.
    /// </summary>
    /// <returns>The projected origin and grip of the range guide.</returns>
    private (Vector3 Origin, Vector3 Grip) ProjectRangeGuide()
    {
        Vector3 origin = camera.WorldToViewportPoint(modelMount.transform.position);
        float width = ((RectTransform)transform).rect.width;
        Vector3 grip = origin;
        // Retain room to grab the handle at zero range and at the edge of a zoomed view.
        float inset = 16f / Mathf.Max(64f, width);
        grip.x = Mathf.Clamp(
            origin.x + (float)(SelectedWeaponRange / ViewWidth),
            origin.x + inset,
            1f - inset
        );
        return (origin, grip);
    }

    /// <summary>
    /// Updates weapon range using the current pointer position.
    /// </summary>
    /// <param name="cursorX">The pointer's horizontal coordinate in the viewport.</param>
    private void DragRangeHandle(float cursorX)
    {
        if (rangeDrag is not { } range)
            return;
        float x = Mathf.Clamp01(cursorX);
        double scale =
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 0.1d : 1d;
        double next = Math.Max(0d, range.Value + (x - range.PointerX) * ViewWidth * scale);
        rangeDrag = (range.Original, next, x);
        double value = Math.Round(next, 4);
        if (value != AuthoredWeaponRange)
            RangeEdited?.Invoke(value, false);
    }

    /// <summary>
    /// Anchors close-up aiming controls to the authored muzzle, keeping their endpoints in view.
    /// </summary>
    /// <returns>The aiming origin and the length of its guides.</returns>
    private (Vector3 Origin, float Distance) GetAngularFrame()
    {
        Vector3 muzzle = GetComponentWorldPosition(
            ComponentPosition(selectedHardpoint).GetValueOrDefault()
        );
        Vector3 point = camera.WorldToViewportPoint(muzzle);
        float margin =
            2
            * camera.orthographicSize
            * Mathf.Min(
                Mathf.Min(point.x, 1 - point.x) * camera.aspect,
                Mathf.Min(point.y, 1 - point.y)
            );
        return (muzzle, Mathf.Clamp(margin * 0.86f, 0, modelRadius));
    }

    /// <summary>
    /// Projects the outer surface and limits of each angular volume through the ship camera.
    /// </summary>
    /// <param name="mount">The hardpoint being edited.</param>
    /// <param name="origin">The world-space origin of the firing region.</param>
    /// <param name="radius">The distance from the marker or arc origin.</param>
    /// <returns>The projected regions in their authored order.</returns>
    private ArcVolume[] ProjectVolumes(Hardpoint mount, Vector3 origin, float radius)
    {
        var regions = shownArcs
            .Select(arc =>
                (Bounds: GetArcBounds(mount, arc), Blocked: arc.Mode != FiringArcMode.Fire)
            )
            .ToArray();
        Rect[] blocked = regions
            .Where(region => region.Blocked)
            .Select(region => region.Bounds)
            .ToArray();
        ArcVolume[] volumes = new ArcVolume[regions.Length];
        for (int index = 0; index < regions.Length; index++)
        {
            var region = regions[index];
            volumes[index] = ProjectVolume(
                origin,
                radius,
                region.Bounds,
                region.Blocked ? Array.Empty<Rect>() : blocked,
                region.Blocked,
                index == selectedArc
            );
        }
        return volumes;
    }

    /// <summary>
    /// Projects one region into a mesh and removes its blocked portions.
    /// </summary>
    /// <param name="origin">The world-space origin of the firing region.</param>
    /// <param name="radius">The distance from the marker or arc origin.</param>
    /// <param name="bounds">The angular bounds of the volume.</param>
    /// <param name="blocked">The angular regions omitted from the fill.</param>
    /// <param name="restricted">Whether the region restricts firing.</param>
    /// <param name="selected">Whether the region is selected.</param>
    /// <returns>The projected fill and edge data.</returns>
    private ArcVolume ProjectVolume(
        Vector3 origin,
        float radius,
        Rect bounds,
        IReadOnlyList<Rect> blocked,
        bool restricted,
        bool selected
    )
    {
        // Split the shell exactly at blocked boundaries, including arcs across zero bearing.
        SortedSet<float> bearingCuts = new() { bounds.xMin, bounds.center.x, bounds.xMax };
        SortedSet<float> elevationCuts = new() { bounds.yMin, bounds.center.y, bounds.yMax };
        List<Rect> exclusions = new();
        foreach (Rect block in blocked)
        {
            for (int turn = -1; turn <= 1; turn++)
            {
                float left = Mathf.Max(bounds.xMin, block.xMin + turn * 360f);
                float right = Mathf.Min(bounds.xMax, block.xMax + turn * 360f);
                float bottom = Mathf.Max(bounds.yMin, block.yMin);
                float top = Mathf.Min(bounds.yMax, block.yMax);
                if (left >= right || bottom >= top)
                    continue;
                exclusions.Add(Rect.MinMaxRect(left, bottom, right, top));
                bearingCuts.Add(left);
                bearingCuts.Add(right);
                elevationCuts.Add(bottom);
                elevationCuts.Add(top);
            }
        }

        float[] bearings = SampleAngles(bearingCuts);
        float[] elevations = SampleAngles(elevationCuts);
        int columns = bearings.Length;
        int lastRow = (elevations.Length - 1) * columns;
        int pivot = columns * elevations.Length;
        Vector3[] vertices = new Vector3[pivot + 1];
        vertices[pivot] = camera.WorldToViewportPoint(origin);
        for (int y = 0; y < elevations.Length; y++)
        for (int x = 0; x < columns; x++)
            vertices[y * columns + x] = ProjectArcDirection(
                origin,
                radius,
                bearings[x],
                elevations[y]
            );
        List<int> triangles = new();
        int rows = elevations.Length - 1;
        int cells = columns - 1;
        bool[,] covered = new bool[rows, cells];
        for (int y = 1; y < elevations.Length; y++)
        {
            for (int x = 1; x < columns; x++)
            {
                Vector2 center = new(
                    (bearings[x - 1] + bearings[x]) * 0.5f,
                    (elevations[y - 1] + elevations[y]) * 0.5f
                );
                if (exclusions.Exists(block => block.Contains(center)))
                    continue;
                covered[y - 1, x - 1] = true;
                int end = y * columns + x;
                AddTriangle(end - columns - 1, end - columns, end);
                AddTriangle(end - columns - 1, end, end - 1);
            }
        }

        // Close the volume back to the gun along the outside and the blocked cutouts.
        bool wraps = bounds.width >= 360f;
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cells; x++)
            {
                if (!covered[y, x])
                    continue;
                int first = y * columns + x;
                if (y == 0 || !covered[y - 1, x])
                    AddTriangle(pivot, first, first + 1);
                if (y == rows - 1 || !covered[y + 1, x])
                    AddTriangle(pivot, first + columns, first + columns + 1);
                if (x == 0 ? !wraps || !covered[y, cells - 1] : !covered[y, x - 1])
                    AddTriangle(pivot, first, first + columns);
                if (x == cells - 1 ? !wraps || !covered[y, 0] : !covered[y, x + 1])
                    AddTriangle(pivot, first + 1, first + columns + 1);
            }
        }

        List<Vector3> outline = new();
        for (int x = 1; x < columns; x++)
        {
            AddEdge(x - 1, x);
            AddEdge(lastRow + x - 1, lastRow + x);
        }
        if (bounds.width < 360f)
        {
            for (int y = 1; y < elevations.Length; y++)
            {
                AddEdge((y - 1) * columns, y * columns);
                AddEdge(y * columns - 1, (y + 1) * columns - 1);
            }
            AddRay(0);
            AddRay(columns - 1);
            AddRay(lastRow);
            AddRay(pivot - 1);

            void AddRay(int corner)
            {
                outline.Add(vertices[pivot]);
                outline.Add(vertices[corner]);
            }
        }

        return new ArcVolume(
            vertices,
            triangles.ToArray(),
            outline.ToArray(),
            restricted,
            selected
        );

        void AddTriangle(int a, int b, int c)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }

        void AddEdge(int from, int to)
        {
            outline.Add(vertices[from]);
            outline.Add(vertices[to]);
        }
    }

    /// <summary>
    /// Subdivides angular intervals for the firing-region mesh.
    /// </summary>
    /// <param name="cuts">The ordered angle boundaries to retain.</param>
    /// <returns>The ordered angle samples, including the supplied boundaries.</returns>
    private static float[] SampleAngles(SortedSet<float> cuts)
    {
        List<float> points = new();
        foreach (float end in cuts)
        {
            if (points.Count > 0)
            {
                float start = points[^1];
                int steps = Mathf.CeilToInt((end - start) / 10f);
                for (int step = 1; step < steps; step++)
                    points.Add(Mathf.Lerp(start, end, (float)step / steps));
            }
            points.Add(end);
        }
        return points.ToArray();
    }

    /// <summary>
    /// Projects each editable boundary grip to the model viewport.
    /// </summary>
    /// <param name="mount">The hardpoint being edited.</param>
    /// <param name="arc">The region being displayed or edited.</param>
    /// <param name="origin">The world-space origin of the firing region.</param>
    /// <param name="radius">The distance from the marker or arc origin.</param>
    /// <returns>The projected positions indexed by grip.</returns>
    private Vector3[] ProjectLimits(
        Hardpoint mount,
        FiringArcSector arc,
        Vector3 origin,
        float radius
    )
    {
        Rect bounds = GetArcBounds(mount, arc);
        Vector3[] handles = new Vector3[(int)ArcHandle.Aim + 1];
        for (int index = 0; index < handles.Length; index++)
        {
            ArcHandle handle = (ArcHandle)index;
            if (handle == ArcHandle.EndBearing && bounds.width >= 360f)
                continue;
            Vector2 angles = GripAngles(handle, bounds);
            handles[index] = ProjectArcDirection(origin, radius, angles.x, angles.y);
        }
        return handles;
    }

    /// <summary>
    /// Finds the bearing and elevation of a grip on the region.
    /// </summary>
    /// <param name="handle">The boundary or aim grip being edited.</param>
    /// <param name="bounds">The bounds of the region being edited.</param>
    /// <returns>The grip's bearing and elevation.</returns>
    private static Vector2 GripAngles(ArcHandle handle, Rect bounds) =>
        handle switch
        {
            ArcHandle.StartBearing => new Vector2(bounds.xMin, bounds.center.y),
            ArcHandle.EndBearing => new Vector2(bounds.xMax, bounds.center.y),
            ArcHandle.MinElevation => new Vector2(bounds.center.x, bounds.yMin),
            ArcHandle.MaxElevation => new Vector2(bounds.center.x, bounds.yMax),
            _ => bounds.center,
        };

    /// <summary>
    /// Converts authored coverage to clamped ship-relative angular bounds.
    /// </summary>
    /// <param name="mount">The mount that supplies the facing.</param>
    /// <param name="arc">The region being displayed or edited.</param>
    /// <returns>The bearing and elevation bounds in degrees.</returns>
    private static Rect GetArcBounds(Hardpoint mount, FiringArcSector arc)
    {
        float left = Mathf.Repeat(mount.FacingDegrees + arc.StartDegrees, 360f);
        float bottom = Mathf.Clamp(arc.MinElevationDegrees, -90f, 90f);
        return Rect.MinMaxRect(
            left,
            bottom,
            left + Mathf.Clamp(arc.SweepDegrees, 0f, 360f),
            Mathf.Clamp(arc.MaxElevationDegrees, bottom, 90f)
        );
    }

    /// <summary>
    /// Projects one direction at a given distance from the mount.
    /// </summary>
    /// <param name="origin">The world-space origin of the firing region.</param>
    /// <param name="radius">The distance from the marker or arc origin.</param>
    /// <param name="yaw">The bearing in degrees.</param>
    /// <param name="pitch">The elevation in degrees.</param>
    /// <returns>The projected point in viewport coordinates.</returns>
    private Vector3 ProjectArcDirection(Vector3 origin, float radius, float yaw, float pitch) =>
        camera.WorldToViewportPoint(
            origin + modelMount.transform.TransformDirection(ArcDirection(yaw, pitch)) * radius
        );

    /// <summary>
    /// Converts ship-relative bearing and elevation to a model direction.
    /// </summary>
    /// <param name="yaw">The bearing in degrees.</param>
    /// <param name="pitch">The elevation in degrees.</param>
    /// <returns>The direction vector in the preview model's coordinates.</returns>
    private static Vector3 ArcDirection(float yaw, float pitch)
    {
        float elevation = pitch * Mathf.Deg2Rad;
        float bearing = yaw * Mathf.Deg2Rad;
        float level = Mathf.Abs(pitch) >= 90f ? 0f : Mathf.Cos(elevation);
        return new Vector3(
            -Mathf.Sin(bearing) * level,
            Mathf.Sin(elevation),
            -Mathf.Cos(bearing) * level
        );
    }

    /// <summary>
    /// Captures a handle's position and the bounds that must stay fixed for its gesture.
    /// </summary>
    /// <param name="cursor">The pointer position in the model viewport.</param>
    /// <returns>Whether the pointer started an arc edit.</returns>
    private bool TryGrabArcHandle(Vector2 cursor)
    {
        if (
            SelectedArc is not { } arc
            || SelectedMount is not { } mount
            || !markers.TryPickHandle(cursor, out ArcHandle handle, out Vector2 anchor)
        )
            return false;

        (Vector3 origin, float radius) = GetAngularFrame();
        Rect bounds = GetArcBounds(mount, arc);
        Vector2 angles = GripAngles(handle, bounds);
        Vector3 direction = modelMount.transform.TransformDirection(
            ArcDirection(angles.x, angles.y)
        );
        arcDrag = new ArcDrag
        {
            Handle = handle,
            Original = arc,
            Bounds = bounds,
            Facing = mount.FacingDegrees,
            Origin = origin,
            Radius = radius,
            Offset = cursor - anchor,
            NearSide = Vector3.Dot(direction, camera.transform.forward) <= 0f,
            PointerBearing = angles.x,
        };
        return true;
    }

    /// <summary>
    /// Updates the draft region from the pointer's drawing gesture.
    /// </summary>
    /// <param name="cursor">The pointer in normalized preview coordinates.</param>
    private void DraftArc(Vector2 cursor)
    {
        if (SelectedMount is not { } mount || arcDrawing is not { } gesture)
            return;
        (Vector2 press, FiringArcSector arc, ArcHandle? handle) = gesture;
        firingArcPlot.TrackPointer(cursor);
        Vector2 travel = PixelTravel(press, cursor);
        Vector2 start = firingArcPlot.ReadAngles(press);
        Vector2 next = firingArcPlot.ReadAngles(cursor);
        bool setBearing =
            Mathf.Abs(travel.x) >= _arcGestureThreshold && Mathf.Abs(next.x - start.x) >= 0.5f;
        bool setElevation =
            Mathf.Abs(travel.y) >= _arcGestureThreshold && Mathf.Abs(next.y - start.y) >= 0.5f;
        if (!setBearing && !setElevation)
        {
            if (drawnArc != null)
                ArcDragged?.Invoke(null, false);
            drawnArc = null;
            return;
        }
        drawnArc = handle is { } grip
            ? AdjustPlottedArc(
                mount,
                arc,
                grip,
                new Vector2(setBearing ? next.x - start.x : 0, setElevation ? next.y - start.y : 0),
                next.y
            )
            : new FiringArcSector
            {
                StartDegrees = setBearing
                    ? Mathf.Repeat(
                        RoundAngle(Mathf.Min(start.x, next.x)) - mount.FacingDegrees,
                        360f
                    )
                    : arc.StartDegrees,
                SweepDegrees = setBearing
                    ? RoundAngle(Mathf.Abs(start.x - next.x))
                    : arc.SweepDegrees,
                MinElevationDegrees = setElevation
                    ? RoundAngle(Mathf.Min(start.y, next.y))
                    : arc.MinElevationDegrees,
                MaxElevationDegrees = setElevation
                    ? RoundAngle(Mathf.Max(start.y, next.y))
                    : arc.MaxElevationDegrees,
                Mode = arc.Mode,
            };
        ArcDragged?.Invoke(drawnArc, false);
    }

    /// <summary>
    /// Converts movement in the model viewport to pixel distance.
    /// </summary>
    /// <param name="start">The starting position.</param>
    /// <param name="end">The ending position.</param>
    /// <returns>The pointer movement in preview pixels.</returns>
    private Vector2 PixelTravel(Vector2 start, Vector2 end) =>
        Vector2.Scale(end - start, ((RectTransform)transform).rect.size);

    /// <summary>
    /// Applies chart movement to an authored firing boundary.
    /// </summary>
    /// <param name="mount">The hardpoint being edited.</param>
    /// <param name="arc">The region being displayed or edited.</param>
    /// <param name="handle">The boundary or aim grip being edited.</param>
    /// <param name="delta">The change in bearing and elevation during the gesture.</param>
    /// <param name="pointerElevation">The current pointer elevation in the chart.</param>
    /// <returns>The region with the selected boundary adjusted.</returns>
    private static FiringArcSector AdjustPlottedArc(
        Hardpoint mount,
        FiringArcSector arc,
        ArcHandle handle,
        Vector2 delta,
        float pointerElevation
    )
    {
        Rect bounds = GetArcBounds(mount, arc);
        Vector2 angles = GripAngles(handle, bounds) + delta;
        if (
            delta.y != 0f
            && (
                handle == ArcHandle.MinElevation && pointerElevation == -90f
                || handle == ArcHandle.MaxElevation && pointerElevation == 90f
            )
        )
            angles.y = pointerElevation;
        return AdjustArc(arc, bounds, mount.FacingDegrees, handle, angles);
    }

    /// <summary>
    /// Updates the selected firing boundary from the pointer gesture.
    /// </summary>
    /// <param name="cursor">The pointer in normalized preview coordinates.</param>
    private void DragArcHandle(Vector2 cursor)
    {
        ArcDrag drag = arcDrag;
        Rect bounds = drag.Bounds;
        Vector2 target = cursor - drag.Offset;
        Vector2 angles = AnglesAt(target, drag.Origin, drag.Radius, drag.NearSide);
        drag.PointerBearing += Mathf.DeltaAngle(drag.PointerBearing, angles.x);
        angles.x = drag.PointerBearing;
        if (drag.Handle == ArcHandle.MinElevation && AtElevationStop(drag, target, -90f))
            angles.y = -90f;
        else if (drag.Handle == ArcHandle.MaxElevation && AtElevationStop(drag, target, 90f))
            angles.y = 90f;
        drag.Coverage = AdjustArc(drag.Original, bounds, drag.Facing, drag.Handle, angles);
        ArcDragged?.Invoke(drag.Coverage, false);
    }

    /// <summary>
    /// Moves a region boundary while keeping the region within the supported angle limits.
    /// </summary>
    /// <param name="original">The region at the start of the drag.</param>
    /// <param name="bounds">The bounds of the region being edited.</param>
    /// <param name="facing">The mount's ship-relative bearing in degrees.</param>
    /// <param name="handle">The boundary or aim grip being edited.</param>
    /// <param name="angles">The bearing and elevation values.</param>
    /// <returns>The adjusted firing region.</returns>
    private static FiringArcSector AdjustArc(
        FiringArcSector original,
        Rect bounds,
        float facing,
        ArcHandle handle,
        Vector2 angles
    )
    {
        float start = bounds.xMin;
        float end = bounds.xMax;
        float bottom = bounds.yMin;
        float top = bounds.yMax;
        switch (handle)
        {
            case ArcHandle.StartBearing:
                start = Mathf.Clamp(RoundAngle(angles.x), end - 360f, end - 0.5f);
                break;
            case ArcHandle.EndBearing:
                end = Mathf.Clamp(RoundAngle(angles.x), start + 0.5f, start + 360f);
                break;
            case ArcHandle.MinElevation:
                bottom = Mathf.Clamp(RoundAngle(angles.y), -90f, top);
                break;
            case ArcHandle.MaxElevation:
                top = Mathf.Clamp(RoundAngle(angles.y), bottom, 90f);
                break;
            case ArcHandle.Aim:
                float yaw = RoundAngle(angles.x - bounds.center.x);
                float pitch = Mathf.Clamp(
                    RoundAngle(angles.y - bounds.center.y),
                    -90f - bottom,
                    90f - top
                );
                start += yaw;
                end += yaw;
                bottom += pitch;
                top += pitch;
                break;
        }
        return
            Mathf.Abs(start - bounds.xMin) < 0.05f
            && Mathf.Abs(end - bounds.xMax) < 0.05f
            && Mathf.Abs(bottom - bounds.yMin) < 0.05f
            && Mathf.Abs(top - bounds.yMax) < 0.05f
            ? null
            : new FiringArcSector
            {
                StartDegrees =
                    start == bounds.xMin
                        ? original.StartDegrees
                        : Mathf.Repeat(start - facing, 360f),
                SweepDegrees = handle is ArcHandle.StartBearing or ArcHandle.EndBearing
                    ? end - start
                    : original.SweepDegrees,
                MinElevationDegrees = bottom,
                MaxElevationDegrees = top,
                Mode = original.Mode,
            };
    }

    /// <summary>
    /// Checks whether the pointer has reached a vertical limit during a drag.
    /// </summary>
    /// <param name="drag">The active grip gesture.</param>
    /// <param name="target">The target position of the grip.</param>
    /// <param name="elevation">The elevation limit in degrees.</param>
    /// <returns>Whether the pointer should snap to the requested limit.</returns>
    private bool AtElevationStop(ArcDrag drag, Vector2 target, float elevation)
    {
        Vector2 pole = ProjectArcDirection(
            drag.Origin,
            drag.Radius,
            drag.Bounds.center.x,
            elevation
        );
        Vector2 preceding = ProjectArcDirection(
            drag.Origin,
            drag.Radius,
            drag.Bounds.center.x,
            elevation - 15f * Mathf.Sign(elevation)
        );
        Vector2 size = ((RectTransform)transform).rect.size;
        Vector2 pull = Vector2.Scale(target - pole, size);
        if (pull.sqrMagnitude <= 10f * 10f)
            return true;

        Vector2 outward = Vector2.Scale(pole - preceding, size).normalized;
        float past = Vector2.Dot(pull, outward);
        return past > 0f && Mathf.Abs(pull.x * outward.y - pull.y * outward.x) <= 24f;
    }

    /// <summary>
    /// Maps the pointer to the plane through an arc's origin.
    /// </summary>
    /// <param name="cursor">The pointer in normalized preview coordinates.</param>
    /// <param name="origin">The world-space origin of the firing region.</param>
    /// <returns>The displacement from the origin in the camera plane.</returns>
    private Vector3 OffsetInView(Vector2 cursor, Vector3 origin) =>
        camera.ViewportToWorldPoint(
            new Vector3(cursor.x, cursor.y, camera.WorldToViewportPoint(origin).z)
        ) - origin;

    /// <summary>
    /// Finds the bearing and elevation at the pointer on the firing sphere.
    /// </summary>
    /// <param name="cursor">The pointer in normalized preview coordinates.</param>
    /// <param name="origin">The world-space origin of the firing region.</param>
    /// <param name="radius">The distance from the marker or arc origin.</param>
    /// <param name="nearSide">Whether to use the near intersection with the firing sphere.</param>
    /// <returns>The angles for the selected side of the sphere.</returns>
    private Vector2 AnglesAt(Vector2 cursor, Vector3 origin, float radius, bool nearSide)
    {
        Vector3 flat = Vector3.ClampMagnitude(OffsetInView(cursor, origin), radius);
        float depth = Mathf.Sqrt(Mathf.Max(0f, radius * radius - flat.sqrMagnitude));
        Vector3 direction = modelMount.transform.InverseTransformDirection(
            flat + camera.transform.forward * (nearSide ? -depth : depth)
        );
        float horizontal = new Vector2(direction.x, direction.z).magnitude;
        return new Vector2(
            Mathf.Atan2(-direction.x, -direction.z) * Mathf.Rad2Deg,
            Mathf.Atan2(direction.y, horizontal) * Mathf.Rad2Deg
        );
    }

    /// <summary>
    /// Rounds an edited angle to the preview's supported precision.
    /// </summary>
    /// <param name="angle">The edited angle in degrees.</param>
    /// <returns>The rounded angle in degrees.</returns>
    private static float RoundAngle(float angle) => Mathf.Round(angle * 10f) / 10f;

    private sealed class ArcDrag
    {
        public ArcHandle Handle;
        public FiringArcSector Original;
        public Rect Bounds;
        public float Facing;
        public Vector3 Origin;
        public float Radius;
        public Vector2 Offset;
        public bool NearSide;
        public float PointerBearing;
        public FiringArcSector Coverage;
    }

    /// <summary>
    /// Creates the graphic that draws the mount markers and firing arc.
    /// </summary>
    /// <typeparam name="T">The graphic component used for the overlay.</typeparam>
    /// <param name="parent">The transform that owns the overlay.</param>
    /// <param name="name">The generated object's name.</param>
    /// <returns>The configured preview overlay.</returns>
    private static T CreateOverlay<T>(Transform parent, string name)
        where T : MaskableGraphic
    {
        GameObject overlay = new(name, typeof(RectTransform), typeof(T));
        RectTransform rect = (RectTransform)overlay.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        T graphic = overlay.GetComponent<T>();
        graphic.raycastTarget = false;
        return graphic;
    }

    /// <summary>
    /// Removes a request's scene parent and hides its geometry immediately.
    /// </summary>
    /// <param name="mount">The model's private scene parent.</param>
    private static void DestroyMount(GameObject mount)
    {
        if (mount == null)
            return;
        mount.SetActive(false);
        if (Application.isPlaying)
            Object.Destroy(mount);
        else
            Object.DestroyImmediate(mount);
    }

    /// <summary>
    /// Fits the entire model once and sets its initial three-quarter pose.
    /// </summary>
    /// <param name="model">The instantiated GLB hierarchy.</param>
    /// <param name="mount">The model's scene parent used for rotation.</param>
    /// <param name="keepMaterials">Whether to preview the imported shaders without substitution.</param>
    /// <returns>True when there is an enabled renderer to preview.</returns>
    private bool Frame(Transform model, Transform mount, bool keepMaterials = false)
    {
        foreach (Transform node in model.GetComponentsInChildren<Transform>(true))
            node.gameObject.layer = camera.gameObject.layer;

        Renderer[] renderers = model
            .GetComponentsInChildren<Renderer>()
            .Where(renderer => renderer.enabled)
            .ToArray();
        Bounds? combinedBounds = null;
        foreach (Renderer renderer in renderers)
        {
            if (!keepMaterials)
                UsePreviewMaterials(renderer);
            Bounds bounds = combinedBounds ?? renderer.bounds;
            bounds.Encapsulate(renderer.bounds);
            combinedBounds = bounds;
        }
        if (combinedBounds == null)
            return false;

        Bounds modelBounds = combinedBounds.Value;
        modelCenter = modelBounds.center;
        modelCenterInMount = mount.InverseTransformPoint(modelCenter);
        modelRadius = Mathf.Max(modelBounds.extents.magnitude, 0.01f);
        camera.transform.SetPositionAndRotation(
            modelCenter - Vector3.forward * (modelRadius * 3f + 1f),
            Quaternion.identity
        );
        camera.farClipPlane = modelRadius * 5f + 2f;
        viewAngles = _initialViewAngles;
        zoom = 1;
        RotateModel(mount);
        placementViewExtents = Vector2.zero;
        if (appliedModelScale.HasValue)
            foreach (Renderer renderer in renderers)
            {
                Bounds bounds = renderer.bounds;
                Vector2 center = bounds.center - modelCenter;
                placementViewExtents = Vector2.Max(
                    placementViewExtents,
                    new Vector2(Mathf.Abs(center.x), Mathf.Abs(center.y)) + (Vector2)bounds.extents
                );
            }
        return true;
    }

    /// <summary>
    /// Displays the imported base color with consistent visibility from every angle.
    /// </summary>
    /// <param name="renderer">The renderer owned by this preview's model cache.</param>
    private void UsePreviewMaterials(Renderer renderer)
    {
        if (previewShader == null)
            return;

        Material[] materials = renderer.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
        {
            Material sourceMaterial = materials[i];
            if (sourceMaterial == null || sourceMaterial.shader == previewShader)
                continue;
            if (!previewMaterials.TryGetValue(sourceMaterial, out Material material))
            {
                material = new Material(sourceMaterial);
                previewMaterials.Add(sourceMaterial, material);
                material.shader = previewShader;
                if (sourceMaterial.HasProperty("diffuseFactor"))
                {
                    material.SetVector(
                        "baseColorFactor",
                        sourceMaterial.GetVector("diffuseFactor")
                    );
                    material.SetTexture(
                        "baseColorTexture",
                        sourceMaterial.GetTexture("diffuseTexture")
                    );
                    material.SetVector(
                        "baseColorTexture_ST",
                        sourceMaterial.GetVector("diffuseTexture_ST")
                    );
                    material.SetFloat(
                        "baseColorTexture_Rotation",
                        sourceMaterial.GetFloat("diffuseTexture_Rotation")
                    );
                    material.SetFloat(
                        "baseColorTexture_texCoord",
                        sourceMaterial.GetFloat("diffuseTexture_texCoord")
                    );
                }
            }
            materials[i] = material;
        }
        renderer.sharedMaterials = materials;
    }

    /// <summary>
    /// Applies the view angles to the model while holding its center in place.
    /// </summary>
    /// <param name="mount">The model's scene parent.</param>
    private void RotateModel(Transform mount)
    {
        mount.rotation = Quaternion.Inverse(Quaternion.Euler(viewAngles.x, viewAngles.y, 0));
        mount.position = modelCenter - mount.TransformVector(modelCenterInMount);
        hullTransformsDirty = true;
    }
}
