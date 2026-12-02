using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Content;
using Rebellion.Game.ShipComponents;
using Rebellion.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ArcHandle = ContentEditorHardpointMarkers.ArcHandle;
using Object = UnityEngine.Object;
using ShipPosition = System.Numerics.Vector3;

/// <summary>
/// Loads a selected GLB into the editor's isolated preview rig.
/// </summary>
public sealed class ContentEditorModelPreview
    : MonoBehaviour,
        IDragHandler,
        IScrollHandler,
        IPointerDownHandler,
        IPointerUpHandler,
        IPointerMoveHandler,
        IPointerExitHandler
{
    private const int _maxTextureDimension = 1920;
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
    private string address;
    private CancellationTokenSource pending;
    private ContentModelCache cache;
    private ContentModelInstance instance;
    private GameObject modelMount;
    private RenderTexture texture;

    private float? appliedModelScale;
    private ContentEditorHardpointMarkers markers;
    private FiringArcSector shownArc;
    private IReadOnlyList<ShipComponent> components = Array.Empty<ShipComponent>();
    private int selectedHardpoint = -1;
    private int draggedHardpoint = -1;
    private int dragPointer;
    private ArcDrag arcDrag;
    private (double Original, double Value, float PointerX)? rangeDrag;
    private Vector3 dragOffset;
    private ShipPosition draggedPosition;
    private Action<int> selectHardpoint;
    private Action<int, ShipPosition> moveHardpoint;
    private MeshFilter[] hullMeshes = Array.Empty<MeshFilter>();
    private MeshCollider[] hullColliders;
    private bool hullTransformsDirty;

    internal Texture Texture => texture;
    internal bool CanPlaceOnHull =>
        modelMount != null && selectedHardpoint >= 0 && hullMeshes.Length > 0;
    internal bool PlacingOnHull { get; private set; }
    internal event Action PlacementChanged;
    internal bool LoadFailed { get; private set; }
    internal float Zoom => zoom;
    internal bool FramingCombatMap => framingCombatMap;

    internal readonly struct ViewState
    {
        internal readonly Vector2 Angles;
        internal readonly float Zoom;
        internal readonly bool CombatMap;

        internal ViewState(Vector2 angles, float zoom, bool combatMap)
        {
            Angles = angles;
            Zoom = zoom;
            CombatMap = combatMap;
        }
    }

    internal ViewState? CurrentView =>
        modelMount != null ? new ViewState(viewAngles, zoom, framingCombatMap) : null;
    internal event Action ViewChanged;
    internal event Action<FiringArcSector, bool> ArcDragged;
    internal event Action<double, bool> RangeEdited;

    private double AuthoredWeaponRange =>
        (uint)selectedHardpoint < (uint)components.Count
        && components[selectedHardpoint] is Hardpoint { Weapon: { } weapon }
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
        if (modelMount == null || eventData.button != PointerEventData.InputButton.Left)
            return;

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
                    draggedHardpoint,
                    camera.ViewportToWorldPoint(new Vector3(cursor.x, cursor.y, 0f) + dragOffset)
                );
                UpdateMarkers();
            }
            return;
        }

        viewAngles.x = Mathf.Clamp(viewAngles.x - eventData.delta.y * 0.25f, -80f, 80f);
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
        if (modelMount == null || draggedHardpoint >= 0 || arcDrag != null || rangeDrag != null)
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

        framingCombatMap = false;
        viewAngles = _initialViewAngles;
        RotateModel(modelMount.transform);
        SetZoom(1f);
    }

    internal void RestoreView(ViewState view)
    {
        framingCombatMap = view.CombatMap;
        viewAngles = view.Angles;
        RotateModel(modelMount.transform);
        SetZoom(view.Zoom);
    }

    /// <summary>
    /// Frames the centered ship, the battlefield, and weapon reach in the main viewport.
    /// </summary>
    internal void FitCombatMap()
    {
        if (modelMount == null)
            return;

        SetHullPlacement(false);
        framingCombatMap = true;
        viewAngles = _mapViewAngles;
        RotateModel(modelMount.transform);
        SetZoom(1f);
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
            CreateTexture();
            UpdateMarkers();
        }
    }

    /// <summary>
    /// Replaces the camera target for the current viewport.
    /// </summary>
    private void CreateTexture()
    {
        ReleaseTexture(camera, ref texture);
        texture = new RenderTexture(viewport.x, viewport.y, 24) { name = "Content model preview" };
        camera.targetTexture = texture;
        camera.aspect = (float)viewport.x / viewport.y;
        UpdateCameraZoom();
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
        camera.transform.position = center - Vector3.forward * (modelRadius * 3f + 1f);
        camera.orthographicSize = Mathf.Max(0.01f, fit / zoom);
    }

    /// <summary>
    /// Releases the render target before changing the viewport or closing the preview.
    /// </summary>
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
    /// Displays the chosen model once it is loaded. An empty address clears the preview.
    /// </summary>
    /// <param name="assets">The working pack's asset resolver.</param>
    /// <param name="modelAddress">The resolved content address of the GLB.</param>
    /// <param name="ready">Reflows the form when the preview becomes visible.</param>
    /// <param name="reportError">Reports a load error while the selection is current.</param>
    /// <param name="modelScale">The authored scale of the model in the battle.</param>
    internal void Show(
        ContentAssets assets,
        string modelAddress,
        Action ready,
        Action<string> reportError,
        float? modelScale = null
    )
    {
        if (
            ReferenceEquals(source, assets)
            && address == modelAddress
            && appliedModelScale == modelScale
        )
            return;

        Clear();
        if (assets == null || string.IsNullOrWhiteSpace(modelAddress))
            return;

        source = assets;
        address = modelAddress;
        appliedModelScale = modelScale;
        pending = new CancellationTokenSource();
        _ = LoadAsync(assets, modelAddress, pending.Token, ready, reportError);
    }

    /// <summary>
    /// Cancels the current selection and releases its scene and render resources.
    /// </summary>
    internal void Clear()
    {
        pending?.Cancel();
        pending?.Dispose();
        pending = null;
        LoadFailed = false;
        ClearHardpoints();
        hullMeshes = Array.Empty<MeshFilter>();
        hullColliders = null;
        appliedModelScale = null;
        if (TryGetComponent(out RawImage preview))
            preview.raycastTarget = false;
        if (camera != null)
            camera.enabled = false;
        ReleaseTexture(camera, ref texture);
        instance?.Dispose();
        instance = null;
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
        address = null;
    }

    /// <summary>
    /// Releases rendering and model resources when the preview control is destroyed.
    /// </summary>
    private void OnDestroy() => Clear();

    /// <summary>
    /// Frames the model and retains it only when this request is still current.
    /// </summary>
    /// <param name="assets">The selected pack's assets.</param>
    /// <param name="modelAddress">The GLB address.</param>
    /// <param name="cancellation">The token invalidated when the selection changes.</param>
    /// <param name="ready">The callback that reveals the rendered texture.</param>
    /// <param name="reportError">The callback that reports a GLB load failure.</param>
    /// <returns>The model load and framing task.</returns>
    private async Task LoadAsync(
        ContentAssets assets,
        string modelAddress,
        CancellationToken cancellation,
        Action ready,
        Action<string> reportError
    )
    {
        ContentModelCache loading = new(assets);
        ContentModelInstance loaded = null;
        GameObject mount = null;
        try
        {
            mount = new GameObject("Preview model");
            mount.transform.SetParent(camera.transform.parent, false);
            // Keep the preview pivot separate from a scene root reused by glTFast.
            Transform geometry = new GameObject("Geometry").transform;
            geometry.SetParent(mount.transform, false);
            loaded = await loading.InstantiateAsync(modelAddress, geometry, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (appliedModelScale is float scale)
                loaded.ModelRoot.localScale = Vector3.one * scale;
            if (!Frame(loaded.ModelRoot, mount.transform))
                throw new InvalidOperationException("The GLB has no renderable model.");

            CreateTexture();
            camera.enabled = true;
            GetComponent<RawImage>().raycastTarget = true;
            cache = loading;
            instance = loaded;
            modelMount = mount;
            hullMeshes = loaded
                .ModelRoot.GetComponentsInChildren<MeshFilter>()
                .Where(filter =>
                    filter.sharedMesh != null && filter.GetComponent<Renderer>()?.enabled == true
                )
                .ToArray();
            UpdateMarkers();
            mount = null;
            loaded = null;
            loading = null;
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
            loading?.Dispose();
        }
    }

    /// <summary>
    /// Binds the installed components to the interactive model overlay.
    /// </summary>
    internal void ShowComponents(
        IReadOnlyList<ShipComponent> installed,
        int selected,
        Action<int> select,
        Action<int, ShipPosition> move
    )
    {
        if (
            selectedHardpoint != selected
            || installed.Count != components.Count
            || !installed
                .Zip(
                    components,
                    (next, previous) =>
                        next.Position == previous.Position
                        && next.ModelNodePath == previous.ModelNodePath
                )
                .All(matches => matches)
        )
        {
            draggedHardpoint = -1;
            arcDrag = null;
            rangeDrag = null;
            SetHullPlacement(false);
        }
        components = installed;
        selectedHardpoint = selected;
        selectHardpoint = select;
        moveHardpoint = move;
        UpdateMarkers();
    }

    internal void ClearHardpoints()
    {
        draggedHardpoint = -1;
        arcDrag = null;
        selectedHardpoint = -1;
        components = Array.Empty<ShipComponent>();
        selectHardpoint = null;
        moveHardpoint = null;
        shownArc = null;
        weaponRangeDraft = null;
        rangeDrag = null;
        SetHullPlacement(false);
        if (framingCombatMap)
            ResetView();
        SetCombatMapBackground(null);
        if (rangeReadout != null)
            rangeReadout.gameObject.SetActive(false);
        if (markers != null)
            markers.gameObject.SetActive(false);
    }

    /// <summary>
    /// Enables hull placement at the model's close-up scale.
    /// </summary>
    internal void ToggleHullPlacement()
    {
        if (PlacingOnHull)
            SetHullPlacement(false);
        else
            BeginHullPlacement();
    }

    internal void BeginHullPlacement()
    {
        if (!CanPlaceOnHull)
            return;
        if (framingCombatMap)
            ResetView();
        else if (zoom < 1f)
            SetZoom(1f);
        SetHullPlacement(true);
    }

    /// <summary>
    /// Highlights the chart's selected arc at the weapon mount.
    /// </summary>
    /// <param name="arc">The highlighted arc, if selected.</param>
    internal void ShowFiringArc(FiringArcSector arc)
    {
        shownArc = arc;
        UpdateMarkers();
    }

    private void SetHullPlacement(bool active)
    {
        if (PlacingOnHull == active)
            return;
        PlacingOnHull = active;
        markers?.ShowPlacementPreview(null);
        UpdateMarkers();
        PlacementChanged?.Invoke();
    }

    public void OnPointerMove(PointerEventData eventData)
    {
        if (!PlacingOnHull || markers == null)
            return;
        Vector3? point =
            TryGetPreviewPoint(eventData, out Vector2 cursor)
            && TryGetHullPoint(cursor, out Vector3 hit)
                ? camera.WorldToViewportPoint(hit)
                : null;
        markers.ShowPlacementPreview(point);
    }

    public void OnPointerExit(PointerEventData eventData) => markers?.ShowPlacementPreview(null);

    /// <summary>
    /// Grabs a visible marker while retaining its view depth and the pointer offset.
    /// </summary>
    public void OnPointerDown(PointerEventData eventData)
    {
        if (
            eventData.button != PointerEventData.InputButton.Left
            || PlacingOnHull
            || modelMount == null
            || markers == null
            || rangeDrag != null
            || !TryGetPreviewPoint(eventData, out Vector2 cursor)
        )
            return;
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
        draggedPosition = components[draggedHardpoint].Position.GetValueOrDefault();
        dragOffset =
            Project(draggedHardpoint, draggedPosition) - new Vector3(cursor.x, cursor.y, 0f);
        UpdateMarkers();
    }

    /// <summary>
    /// Commits one placement for the whole gesture or selects a clicked marker.
    /// </summary>
    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;
        if (rangeDrag is { } range && eventData.pointerId == dragPointer)
        {
            rangeDrag = null;
            double value = Math.Round(range.Value, 4);
            if (range.Value != range.Original && value != range.Original)
                RangeEdited?.Invoke(value, true);
            UpdateMarkers();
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
            if (draggedPosition != components[index].Position.GetValueOrDefault())
                moveHardpoint?.Invoke(index, draggedPosition);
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
            int index = selectedHardpoint;
            ShipPosition position = FromPreviewWorld(index, hit);
            SetHullPlacement(false);
            moveHardpoint?.Invoke(index, position);
        }
    }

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

    private Transform ComponentNode(int index) =>
        TacticalCombatUnitDefinition.FindComponentNode(
            instance?.ModelRoot,
            components[index].ModelNodePath
        );

    /// <summary>
    /// Projects a component point into the model viewport.
    /// </summary>
    /// <param name="index">The installed component.</param>
    /// <param name="position">The point in its authored coordinate frame.</param>
    /// <returns>The normalized viewport point and its depth.</returns>
    private Vector3 Project(int index, ShipPosition position)
    {
        return camera.WorldToViewportPoint(GetComponentWorldPosition(index, position));
    }

    /// <summary>
    /// Resolves an authored component point in the preview rig.
    /// </summary>
    /// <param name="index">The installed component.</param>
    /// <param name="position">The point relative to its hull or model node.</param>
    /// <returns>The point in preview world coordinates.</returns>
    private Vector3 GetComponentWorldPosition(int index, ShipPosition position)
    {
        Vector3 offset = TacticalCombatUnitDefinition.ToModelPosition(position);
        Transform node = ComponentNode(index);
        return node != null
            ? node.TransformPoint(offset)
            : modelMount.transform.TransformPoint(offset * (appliedModelScale ?? 1f));
    }

    private ShipPosition FromPreviewWorld(int index, Vector3 worldPoint)
    {
        Transform node = ComponentNode(index);
        Vector3 offset =
            node != null
                ? node.InverseTransformPoint(worldPoint)
                : modelMount.transform.InverseTransformPoint(worldPoint)
                    / (appliedModelScale ?? 1f);
        return TacticalCombatUnitDefinition.ToShipPosition(offset);
    }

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
        Hardpoint mount =
            (uint)selectedHardpoint < (uint)components.Count
                ? components[selectedHardpoint] as Hardpoint
                : null;
        markers ??= CreateHardpointOverlay(transform);
        markers.gameObject.SetActive(true);
        if (framingCombatMap && rangeDrag == null)
            UpdateCameraZoom();

        Vector3[] points = new Vector3[components.Count];
        for (int index = 0; index < points.Length; index++)
        {
            ShipPosition? position = components[index].Position;
            if (index == draggedHardpoint)
                position = draggedPosition;
            if (position.HasValue || ComponentNode(index) != null)
                points[index] = Project(index, position.GetValueOrDefault());
        }
        var (outline, handles, area) =
            !PlacingOnHull && shownArc != null && mount != null
                ? ProjectFiringArc(mount, shownArc)
                : (Array.Empty<Vector3>(), Array.Empty<Vector3>(), default);
        Vector3[] boundary = null;
        Vector3? smallShip = null;
        if (framingCombatMap)
        {
            var (reachOutline, mapBoundary, reachArea) = ProjectCombatMap(mount, shownArc);
            outline = outline.Concat(reachOutline).ToArray();
            boundary = mapBoundary;
            area = reachArea;
            if (modelRadius * ((RectTransform)transform).rect.height < 20 * camera.orthographicSize)
                smallShip = camera.WorldToViewportPoint(modelCenter);
        }
        bool showRange =
            framingCombatMap && mount != null && shownArc != null && RangeEdited != null;
        if (rangeReadout != null)
        {
            rangeReadout.gameObject.SetActive(showRange);
            if (showRange)
            {
                double range = AuthoredWeaponRange;
                string format = range >= 1e9 ? "G4" : "#,0.####";
                rangeReadout.text = "Range " + range.ToString(format, CultureInfo.InvariantCulture);
            }
        }
        markers.Render(
            points,
            draggedHardpoint >= 0 ? draggedHardpoint : selectedHardpoint,
            outline,
            shownArc?.Mode != FiringArcMode.Fire,
            handles,
            smallShip,
            boundary,
            area,
            showRange ? ProjectRangeGuide() : null
        );
    }

    internal void SetCombatMapBackground(Texture2D background)
    {
        if (combatMapBackground == null)
            return;
        combatMapBackground.texture = background;
        combatMapBackground.gameObject.SetActive(background != null);
    }

    private (
        Vector3[] Outline,
        Vector3[] Boundary,
        (Vector3 Origin, Vector3[] Perimeter, float InnerFraction) Area
    ) ProjectCombatMap(Hardpoint mount, FiringArcSector arc)
    {
        float half = 0.5f * _mapDepth;
        Transform ship = modelMount.transform;
        Vector3 origin = ship.position;
        Vector3 center = camera.WorldToViewportPoint(origin);
        Vector3 bottomLeft = ProjectMapPoint(half, half);
        Vector3 bottomRight = ProjectMapPoint(-half, half);
        Vector3 topRight = ProjectMapPoint(-half, -half);
        Vector3 topLeft = ProjectMapPoint(half, -half);
        Vector3[] boundary =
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

        Rect bounds = mount != null && arc != null ? GetArcBounds(mount, arc) : default;
        float range = SelectedWeaponRange;
        // Project the furthest horizontal reach at any allowed elevation.
        float el = Mathf.Clamp(0, bounds.yMin, bounds.yMax);
        List<Vector3> outline = new();
        Vector3[] perimeter = Array.Empty<Vector3>();
        if (range > 0 && bounds.width > 0 && float.IsFinite(bounds.xMax))
        {
            perimeter = SampleBearingArc(bounds, ProjectReach);
            for (int index = 1; index < perimeter.Length; index++)
            {
                outline.Add(perimeter[index - 1]);
                outline.Add(perimeter[index]);
            }
            if (bounds.width < 360)
            {
                outline.Add(center);
                outline.Add(perimeter[0]);
                outline.Add(center);
                outline.Add(perimeter[^1]);
            }
        }

        return (outline.ToArray(), boundary, (center, perimeter, 0));

        Vector3 ProjectMapPoint(float x, float z) =>
            camera.WorldToViewportPoint(ship.TransformPoint(new Vector3(x, 0, z)));

        Vector3 ProjectReach(float yaw) => ProjectArcDirection(origin, range, yaw, el);
    }

    /// <summary>
    /// Projects range horizontally from the ship at the current battlefield scale.
    /// </summary>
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
    /// <param name="mount">The selected mount.</param>
    /// <returns>The aiming origin and the length of its guides.</returns>
    private (Vector3 Origin, float Distance) GetAngularFrame(Hardpoint mount)
    {
        ShipPosition position =
            draggedHardpoint == selectedHardpoint
                ? draggedPosition
                : mount.Position.GetValueOrDefault();
        Vector3 muzzle = GetComponentWorldPosition(selectedHardpoint, position);
        Vector3 point = camera.WorldToViewportPoint(muzzle);
        float margin =
            2
            * camera.orthographicSize
            * Mathf.Min(
                Mathf.Min(point.x, 1 - point.x) * camera.aspect,
                Mathf.Min(point.y, 1 - point.y)
            );
        float guideRadius = modelRadius * 0.75f;
        if (framingCombatMap)
        {
            float height = ((RectTransform)transform).rect.height;
            // Give the arc grips room to move even when the hull spans only a few pixels.
            if (height > 0)
                guideRadius = Mathf.Max(
                    guideRadius,
                    2 * camera.orthographicSize * Mathf.Min(88f / height, 0.23f)
                );
        }
        return (muzzle, Mathf.Clamp(margin * 0.84f, 0, guideRadius));
    }

    /// <summary>
    /// Projects the mount's bearing and elevation controls.
    /// </summary>
    /// <param name="mount">The selected weapon mount.</param>
    /// <param name="arc">The highlighted bearing and elevation bounds.</param>
    /// <returns>The projected guides and colored arc.</returns>
    private (
        Vector3[] Outline,
        Vector3[] Handles,
        (Vector3 Origin, Vector3[] Perimeter, float InnerFraction) Area
    ) ProjectFiringArc(Hardpoint mount, FiringArcSector arc)
    {
        if (!float.IsFinite(arc.StartDegrees + arc.SweepDegrees))
            return (Array.Empty<Vector3>(), Array.Empty<Vector3>(), default);

        Rect bounds = GetArcBounds(mount, arc);
        float left = bounds.xMin;
        float right = bounds.xMax;
        float bottom = bounds.yMin;
        float top = bounds.yMax;
        Vector3[] handles = new Vector3[(int)ArcHandle.MaxElevation + 1];

        List<Vector3> segments = new();
        (Vector3 aimOrigin, float angularDistance) = GetAngularFrame(mount);
        Vector3 aimCenter = camera.WorldToViewportPoint(aimOrigin);
        Vector3[] perimeter = Array.Empty<Vector3>();
        if (angularDistance > 0)
        {
            if (!framingCombatMap)
                perimeter = SampleBearingArc(
                    bounds,
                    yaw => ProjectArcDirection(aimOrigin, angularDistance, yaw, bounds.center.y)
                );
            AddAimRay(ArcHandle.StartBearing, left, bounds.center.y);
            if (bounds.width < 360)
                AddAimRay(ArcHandle.EndBearing, right, bounds.center.y);
            AddAimRay(ArcHandle.MinElevation, bounds.center.x, bottom);
            AddAimRay(ArcHandle.MaxElevation, bounds.center.x, top);
        }
        return (segments.ToArray(), handles, (aimCenter, perimeter, 0.64f));

        void AddAimRay(ArcHandle handle, float yaw, float pitch)
        {
            Vector3 end = ProjectArcDirection(aimOrigin, angularDistance, yaw, pitch);
            end.z = aimCenter.z;
            segments.Add(aimCenter);
            segments.Add(end);
            if (ArcDragged != null)
                handles[(int)handle] = end;
        }
    }

    private static Vector3[] SampleBearingArc(Rect bounds, Func<float, Vector3> project)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(bounds.width / 5f));
        Vector3[] perimeter = new Vector3[steps + 1];
        for (int index = 0; index <= steps; index++)
            perimeter[index] = project(Mathf.Lerp(bounds.xMin, bounds.xMax, (float)index / steps));
        return perimeter;
    }

    /// <summary>
    /// Converts a mount-relative arc to the ship-relative angles shown in the model view.
    /// </summary>
    /// <param name="mount">The weapon mount.</param>
    /// <param name="arc">The selected coverage.</param>
    /// <returns>The unwrapped bearing and elevation limits.</returns>
    private static Rect GetArcBounds(Hardpoint mount, FiringArcSector arc)
    {
        float left = mount.FacingDegrees + arc.StartDegrees;
        float bottom = Mathf.Clamp(arc.MinElevationDegrees, -90, 90);
        return Rect.MinMaxRect(
            left,
            bottom,
            left + Mathf.Clamp(arc.SweepDegrees, 0, 360),
            Mathf.Clamp(arc.MaxElevationDegrees, bottom, 90)
        );
    }

    /// <summary>
    /// Projects a point on the arc given its ship-relative angles.
    /// </summary>
    /// <param name="origin">The scene origin of the coverage.</param>
    /// <param name="radius">The drawn distance from the origin.</param>
    /// <param name="yaw">The bearing in degrees.</param>
    /// <param name="pitch">The elevation in degrees.</param>
    /// <returns>The position within the preview viewport.</returns>
    private Vector3 ProjectArcDirection(Vector3 origin, float radius, float yaw, float pitch)
    {
        float elevation = pitch * Mathf.Deg2Rad;
        float bearing = yaw * Mathf.Deg2Rad;
        float level = Mathf.Abs(pitch) >= 90 ? 0 : Mathf.Cos(elevation);
        Vector3 direction = new(
            -Mathf.Sin(bearing) * level,
            Mathf.Sin(elevation),
            -Mathf.Cos(bearing) * level
        );
        return camera.WorldToViewportPoint(
            origin + modelMount.transform.TransformDirection(direction) * radius
        );
    }

    /// <summary>
    /// Converts a viewport displacement into the preview's UI dimensions for hit testing.
    /// </summary>
    /// <param name="value">A position or displacement in normalized viewport coordinates.</param>
    /// <returns>The same value in the viewport's UI units.</returns>
    private Vector2 InViewportPixels(Vector2 value) =>
        Vector2.Scale(value, ((RectTransform)transform).rect.size);

    /// <summary>
    /// Captures a handle's position and the bounds that must stay fixed for its gesture.
    /// </summary>
    /// <param name="cursor">The pointer position in the model viewport.</param>
    /// <returns>Whether the pointer started an arc edit.</returns>
    private bool TryGrabArcHandle(Vector2 cursor)
    {
        if (
            shownArc == null
            || (uint)selectedHardpoint >= (uint)components.Count
            || components[selectedHardpoint] is not Hardpoint mount
            || !markers.TryPickHandle(cursor, out ArcHandle handle, out Vector2 anchor)
        )
            return false;

        (Vector3 origin, float angularDistance) = GetAngularFrame(mount);
        Rect bounds = GetArcBounds(mount, shownArc);
        float angle = handle switch
        {
            ArcHandle.StartBearing => bounds.xMin,
            ArcHandle.EndBearing => bounds.xMax,
            ArcHandle.MinElevation => bounds.yMin,
            _ => bounds.yMax,
        };
        arcDrag = new ArcDrag
        {
            Handle = handle,
            Original = shownArc,
            Bounds = bounds,
            Facing = mount.FacingDegrees,
            Origin = origin,
            Radius = angularDistance,
            Offset = cursor - anchor,
            InitialAngle = angle,
            Angle = angle,
        };
        return true;
    }

    /// <summary>
    /// Previews the grabbed limit without writing the pack during the gesture.
    /// </summary>
    /// <param name="cursor">The current pointer position in the viewport.</param>
    private void DragArcHandle(Vector2 cursor)
    {
        ArcDrag drag = arcDrag;
        Vector2 target = cursor - drag.Offset;
        float angle = FindHandleAngle(drag, target);
        if (angle == drag.Angle)
            return;
        drag.Angle = angle;
        FiringArcSector coverage = new()
        {
            StartDegrees = drag.Original.StartDegrees,
            SweepDegrees = drag.Original.SweepDegrees,
            MinElevationDegrees = drag.Original.MinElevationDegrees,
            MaxElevationDegrees = drag.Original.MaxElevationDegrees,
            Mode = drag.Original.Mode,
        };
        switch (drag.Handle)
        {
            case ArcHandle.StartBearing:
                coverage.StartDegrees = Mathf.Repeat(angle - drag.Facing, 360);
                coverage.SweepDegrees = drag.Bounds.xMax - angle;
                break;
            case ArcHandle.EndBearing:
                coverage.SweepDegrees = angle - drag.Bounds.xMin;
                break;
            case ArcHandle.MinElevation:
                coverage.MinElevationDegrees = angle;
                break;
            case ArcHandle.MaxElevation:
                coverage.MaxElevationDegrees = angle;
                break;
        }
        drag.Coverage = angle == drag.InitialAngle ? null : coverage;
        ArcDragged?.Invoke(drag.Coverage, false);
    }

    /// <summary>
    /// Finds the point on one angular boundary's projected path closest to the cursor.
    /// </summary>
    /// <param name="drag">The fixed bounds and preceding angle.</param>
    /// <param name="target">The desired handle position in viewport coordinates.</param>
    /// <returns>The updated angle in degrees.</returns>
    private float FindHandleAngle(ArcDrag drag, Vector2 target)
    {
        Rect bounds = drag.Bounds;
        (float min, float max) = drag.Handle switch
        {
            ArcHandle.StartBearing => (bounds.xMax - 360, bounds.xMax - 1),
            ArcHandle.EndBearing => (bounds.xMin + 1, bounds.xMin + 360),
            ArcHandle.MinElevation => (-90, bounds.yMax),
            _ => (bounds.yMin, 90),
        };
        bool bearing = drag.Handle is ArcHandle.StartBearing or ArcHandle.EndBearing;
        float best = drag.Angle;
        float error = Distance(best);
        Check(drag.InitialAngle);
        float lo = Mathf.Max(min, drag.Angle - 70);
        float hi = Mathf.Min(max, drag.Angle + 70);
        for (int index = 0; index <= 32; index++)
            Check(Mathf.Lerp(lo, hi, index / 32f));
        float closest = best;
        for (int step = -5; step <= 5; step++)
            Check(closest + step);
        return best;

        void Check(float candidate)
        {
            if (candidate != drag.InitialAngle)
                candidate = Mathf.Clamp(Mathf.Round(candidate), min, max);
            float distance = Distance(candidate);
            if (distance < error)
            {
                best = candidate;
                error = distance;
            }
        }

        float Distance(float angle)
        {
            Vector2 point = ProjectArcDirection(
                drag.Origin,
                drag.Radius,
                bearing ? angle : bounds.center.x,
                bearing ? bounds.center.y : angle
            );
            return InViewportPixels(point - target).sqrMagnitude
                + 0.02f * Mathf.Abs(angle - drag.Angle);
        }
    }

    /// <summary>
    /// Holds the fixed arc and the current draft for one model-view gesture.
    /// </summary>
    private sealed class ArcDrag
    {
        public ArcHandle Handle;
        public FiringArcSector Original;
        public Rect Bounds;
        public float Facing;
        public Vector3 Origin;
        public float Radius;
        public Vector2 Offset;
        public float InitialAngle;
        public float Angle;
        public FiringArcSector Coverage;
    }

    /// <summary>
    /// Creates the graphic that draws the mount markers and firing arc.
    /// </summary>
    /// <returns>The configured preview overlay.</returns>
    private static ContentEditorHardpointMarkers CreateHardpointOverlay(Transform parent)
    {
        GameObject overlay = new(
            "Hardpoint markers",
            typeof(RectTransform),
            typeof(ContentEditorHardpointMarkers)
        );
        RectTransform rect = (RectTransform)overlay.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        ContentEditorHardpointMarkers graphic =
            overlay.GetComponent<ContentEditorHardpointMarkers>();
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
    /// <returns>True when there is an enabled renderer to preview.</returns>
    private bool Frame(Transform model, Transform mount)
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
