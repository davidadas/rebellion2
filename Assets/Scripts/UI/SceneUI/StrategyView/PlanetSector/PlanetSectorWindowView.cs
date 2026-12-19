using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Renders an authored planet-sector window and reports semantic planet interaction.
/// </summary>
public sealed class PlanetSectorWindowView : MonoBehaviour
{
    [SerializeField]
    private RawImage background;

    public RawImage BackgroundArtwork => background;

    [SerializeField]
    private RectTransform swapButton;

    [SerializeField]
    private RectTransform closeButton;

    [SerializeField]
    private TextMeshProUGUI sectorNameTextField;

    [SerializeField]
    private RectTransform planetsRoot;

    [SerializeField]
    private PlanetSectorPlanetView planetPrefab;

    [SerializeField]
    private float sectorCoordinateRange;

    [SerializeField]
    private float sectorCoordinateScaleX;

    [SerializeField]
    private float sectorCoordinateScaleY;

    [SerializeField]
    private float galaxyProjectionSourceRange;

    [SerializeField]
    private float galaxyProjectionWidth;

    [SerializeField]
    private float galaxyProjectionHeight;

    [SerializeField]
    private int planetPositionOffsetY;

    private readonly List<PlanetSectorPlanetView> planetViews = new List<PlanetSectorPlanetView>();
    private HoverTooltip hoverTooltip;
    private PlanetSectorStatusBar hoveredStatusBar;
    private PlanetSectorPlanetView hoveredStatusBarView;
    private WaypointRouteOverlay waypointOverlay;
    private MapTransitOverlay transitOverlay;
    private Color? authoredBackgroundColor;
    private Vector2? authoredSwapPosition;
    private Vector2? authoredClosePosition;

    /// <summary>
    /// Gets the authored window background color before pack overrides.
    /// </summary>
    public Color DefaultBackgroundColor => authoredBackgroundColor ?? background.color;

    /// <summary>
    /// Occurs when the control is clicked.
    /// </summary>
    internal event Action<
        PlanetSectorWindowView,
        PlanetSectorWindowElement,
        PointerEventData
    > Clicked;

    /// <summary>
    /// Occurs when the view is destroyed.
    /// </summary>
    internal event Action<PlanetSectorWindowView> Destroyed;

    /// <summary>
    /// Occurs when the pointer hover is cleared.
    /// </summary>
    internal event Action<PlanetSectorWindowView> HoverCleared;

    /// <summary>
    /// Occurs when the pointer hovers over the control.
    /// </summary>
    internal event Action<
        PlanetSectorWindowView,
        PlanetSectorWindowElement,
        PointerEventData
    > Hovered;

    /// <summary>
    /// Occurs when the control is pressed.
    /// </summary>
    internal event Action<
        PlanetSectorWindowView,
        PlanetSectorWindowElement,
        PointerEventData
    > Pressed;

    /// <summary>
    /// Occurs when the control is released.
    /// </summary>
    internal event Action<
        PlanetSectorWindowView,
        PlanetSectorWindowElement,
        PointerEventData
    > Released;

    /// <summary>
    /// Applies pack-wide sector chrome and restores the prefab defaults for unset values.
    /// </summary>
    /// <param name="layout">The optional presentation overrides.</param>
    /// <param name="getTexture">The active content source's texture lookup.</param>
    public void ApplyLayout(
        PlanetSectorWindowLayout layout,
        Func<string, Texture2D> getTexture = null
    )
    {
        if (background != null)
        {
            authoredBackgroundColor ??= background.color;
            Color color = authoredBackgroundColor.Value;
            if (
                !string.IsNullOrWhiteSpace(layout?.BackgroundColorHex)
                && ColorUtility.TryParseHtmlString(
                    "#" + layout.BackgroundColorHex.Trim().TrimStart('#'),
                    out Color configured
                )
            )
                color = new Color(configured.r, configured.g, configured.b, color.a);
            Texture2D texture = LoadArtwork(getTexture, layout?.BackgroundImagePath);
            background.texture = texture;
            background.color = texture != null ? Color.white : color;
        }

        if (swapButton != null)
        {
            authoredSwapPosition ??= swapButton.anchoredPosition;
            swapButton.anchoredPosition =
                authoredSwapPosition.Value + GetButtonOffset(layout?.SwapButton);
            UILayout.ApplyPointSize(swapButton, layout?.SwapButton);
            if (
                getTexture != null
                && swapButton.TryGetComponent(out ContentPressVisualBinding binding)
            )
            {
                Texture2D released =
                    LoadArtwork(getTexture, layout?.SwapButtonImagePath)
                    ?? LoadArtwork(getTexture, binding.UpAddress);
                Texture2D pressed =
                    LoadArtwork(getTexture, layout?.SwapButtonPressedImagePath)
                    ?? LoadArtwork(getTexture, binding.DownAddress);
                swapButton.GetComponent<RawImagePressVisual>().SetTextures(released, pressed);
            }
        }
        if (closeButton != null)
        {
            authoredClosePosition ??= closeButton.anchoredPosition;
            closeButton.anchoredPosition =
                authoredClosePosition.Value + GetButtonOffset(layout?.CloseButton);
            UILayout.ApplyPointSize(closeButton, layout?.CloseButton);
        }
    }

    /// <summary>
    /// Loads optional sector artwork from the active content source.
    /// </summary>
    /// <param name="getTexture">The current texture lookup.</param>
    /// <param name="path">The optional content address.</param>
    /// <returns>The resolved texture, if supplied.</returns>
    private static Texture2D LoadArtwork(Func<string, Texture2D> getTexture, string path) =>
        string.IsNullOrWhiteSpace(path) ? null : getTexture?.Invoke(path);

    /// <summary>
    /// Converts an optional source-space placement to an anchored UI offset.
    /// </summary>
    /// <param name="placement">The authored placement, when set.</param>
    /// <returns>The horizontal and vertical offsets from the prefab position.</returns>
    private static Vector2 GetButtonOffset(SourcePointLayout placement) =>
        placement == null ? Vector2.zero : new Vector2(placement.X, -(float)placement.Y);

    /// <summary>
    /// Applies one complete planet-sector presentation.
    /// </summary>
    /// <param name="data">The immutable window presentation.</param>
    public void Render(PlanetSectorWindowRenderData data)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        VerifyReferences();
        EnsureWaypointOverlay();
        EnsureHoverTooltip();
        UILayout.SetTextContent(sectorNameTextField, data.Title);
        RectInt windowBounds = UILayout.GetSourceRect(transform as RectTransform);
        for (int index = 0; index < data.Planets.Count; index++)
        {
            PlanetSectorPlanetRenderData planet = data.Planets[index];
            GetPlanetView(index)
                .Render(
                    planet,
                    ProjectPlanetPosition(
                        planet.GalaxyOffset,
                        windowBounds.width,
                        windowBounds.height
                    )
                );
        }
        for (int index = data.Planets.Count; index < planetViews.Count; index++)
            planetViews[index].gameObject.SetActive(false);
        RenderWaypointRoutes(data.WaypointSegments, data.Waypoints);
        transitOverlay ??= new MapTransitOverlay(planetsRoot);
        Vector2Int halfPlanet =
            UILayout.GetSourceRect(planetPrefab.PlanetArtworkTransform).size / 2;
        transitOverlay.Render(
            data.Transits,
            position =>
                ProjectPlanetPosition(
                    position - data.SectorOrigin,
                    windowBounds.width,
                    windowBounds.height
                ) + halfPlanet,
            GetPlanetAreaSourceRect(),
            14
        );
        waypointOverlay.SetPresentationOrder();
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Renders route segments and numbered stops over the planets visible in this window.
    /// </summary>
    /// <param name="segments">The route segments to draw.</param>
    /// <param name="waypoints">The numbered route stops to draw.</param>
    internal void RenderWaypointRoutes(
        IReadOnlyList<PlanetSectorWaypointSegmentRenderData> segments,
        IReadOnlyList<PlanetSectorWaypointRenderData> waypoints
    )
    {
        EnsureWaypointOverlay();
        List<WaypointRouteLineRenderData> lines = new List<WaypointRouteLineRenderData>();
        foreach (
            PlanetSectorWaypointSegmentRenderData segment in segments
                ?? Array.Empty<PlanetSectorWaypointSegmentRenderData>()
        )
        {
            if (
                TryGetPlanetCenter(segment.StartPlanetIndex, out Vector2Int start)
                && TryGetPlanetCenter(segment.EndPlanetIndex, out Vector2Int end)
            )
            {
                lines.Add(new WaypointRouteLineRenderData(start, end));
            }
        }

        List<WaypointRouteMarkerRenderData> markers = new List<WaypointRouteMarkerRenderData>();
        foreach (
            PlanetSectorWaypointRenderData waypoint in waypoints
                ?? Array.Empty<PlanetSectorWaypointRenderData>()
        )
        {
            if (TryGetPlanetCenter(waypoint.PlanetIndex, out Vector2Int position))
                markers.Add(new WaypointRouteMarkerRenderData(waypoint.Order, position));
        }

        waypointOverlay.Render(lines, markers);
        waypointOverlay.SetPresentationOrder();
    }

    /// <summary>
    /// Gets the center of one rendered planet image in window source coordinates.
    /// </summary>
    /// <param name="planetIndex">The index of the rendered planet.</param>
    /// <param name="center">The rendered planet's center when found.</param>
    /// <returns>True when the planet is currently rendered.</returns>
    private bool TryGetPlanetCenter(int planetIndex, out Vector2Int center)
    {
        PlanetSectorPlanetView planetView = GetActivePlanetView(planetIndex);
        if (planetView == null)
        {
            center = default;
            return false;
        }

        RectInt bounds = planetView.GetRenderedPlanetImageSourceRect();
        center = new Vector2Int(bounds.x + bounds.width / 2, bounds.y + bounds.height / 2);
        return true;
    }

    /// <summary>
    /// Creates the shared non-interactive route presentation when needed.
    /// </summary>
    private void EnsureWaypointOverlay()
    {
        if (waypointOverlay == null)
            waypointOverlay = new WaypointRouteOverlay(planetsRoot, sectorNameTextField);
    }

    /// <summary>
    /// Creates the shared status-bar tooltip controller when needed.
    /// </summary>
    private void EnsureHoverTooltip()
    {
        if (hoverTooltip == null)
            hoverTooltip = new HoverTooltip(transform as RectTransform, "StatusBarHoverLabel");
    }

    /// <summary>
    /// Projects one galaxy offset through the prefab-authored window layout.
    /// </summary>
    /// <param name="galaxyOffset">The planet's projected galaxy offset.</param>
    /// <param name="windowWidth">The authored window width.</param>
    /// <param name="windowHeight">The authored window height.</param>
    /// <returns>The source-space planet image position.</returns>
    private Vector2Int ProjectPlanetPosition(
        Vector2Int galaxyOffset,
        int windowWidth,
        int windowHeight
    )
    {
        float localX = UnprojectGalaxyDelta(galaxyOffset.x, galaxyProjectionWidth);
        float localY = UnprojectGalaxyDelta(galaxyOffset.y, galaxyProjectionHeight);
        int x = Mathf.FloorToInt(
            localX / sectorCoordinateRange * sectorCoordinateScaleX * windowWidth
        );
        int y =
            Mathf.FloorToInt(localY / sectorCoordinateRange * sectorCoordinateScaleY * windowHeight)
            + planetPositionOffsetY;
        return new Vector2Int(x, y);
    }

    /// <summary>
    /// Converts a planet-image position in this window back into a galaxy-coordinate offset.
    /// </summary>
    /// <param name="position">The planet image's source-space top-left position.</param>
    /// <returns>The corresponding integer offset from the sector origin.</returns>
    public Vector2Int UnprojectPlanetPosition(Vector2 position)
    {
        Rect bounds = ((RectTransform)transform).rect;
        return new Vector2Int(
            Mathf.RoundToInt(
                position.x
                    * sectorCoordinateRange
                    / (sectorCoordinateScaleX * bounds.width)
                    * galaxyProjectionWidth
                    / galaxyProjectionSourceRange
            ),
            Mathf.RoundToInt(
                (position.y - planetPositionOffsetY)
                    * sectorCoordinateRange
                    / (sectorCoordinateScaleY * bounds.height)
                    * galaxyProjectionHeight
                    / galaxyProjectionSourceRange
            )
        );
    }

    /// <summary>
    /// Reverses one projected galaxy coordinate delta using authored projection geometry.
    /// </summary>
    /// <param name="delta">The projected coordinate delta.</param>
    /// <param name="projectedExtent">The authored projected coordinate extent.</param>
    /// <returns>The corresponding source-space coordinate delta.</returns>
    private float UnprojectGalaxyDelta(int delta, float projectedExtent)
    {
        return projectedExtent == 0f
            ? delta
            : delta * galaxyProjectionSourceRange / projectedExtent;
    }

    /// <summary>
    /// Gets the usable planet area below the title and inside the window frame.
    /// </summary>
    /// <returns>The source-space interior available to complete planet presentations.</returns>
    public Rect GetPlanetAreaSourceRect()
    {
        Rect bounds = ((RectTransform)transform).rect;
        float top =
            -sectorNameTextField.rectTransform.anchoredPosition.y
            - sectorNameTextField.rectTransform.rect.yMin
            + 2;
        return Rect.MinMaxRect(2, top, bounds.width - 2, bounds.height - 2);
    }

    /// <summary>
    /// Converts a source-space rectangle into continuous sector-relative coordinates.
    /// </summary>
    /// <param name="bounds">The window source-space rectangle.</param>
    /// <returns>The matching sector-relative rectangle before coordinate rounding.</returns>
    public Rect UnprojectPlanetBounds(Rect bounds)
    {
        Rect windowBounds = ((RectTransform)transform).rect;
        float xScale =
            sectorCoordinateRange
            / (sectorCoordinateScaleX * windowBounds.width)
            * galaxyProjectionWidth
            / galaxyProjectionSourceRange;
        float yScale =
            sectorCoordinateRange
            / (sectorCoordinateScaleY * windowBounds.height)
            * galaxyProjectionHeight
            / galaxyProjectionSourceRange;
        return new Rect(
            bounds.x * xScale,
            (bounds.y - planetPositionOffsetY) * yScale,
            bounds.width * xScale,
            bounds.height * yScale
        );
    }

    /// <summary>
    /// Tries to resolve a semantic planet hit from a pointer event.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    /// <param name="element">Receives the semantic presentation element.</param>
    /// <returns>True when an active planet view was hit.</returns>
    internal bool TryCreateElement(
        PointerEventData eventData,
        out PlanetSectorWindowElement element
    )
    {
        PlanetSectorPlanetView view = GetRaycastTarget(eventData)
            ?.GetComponentInParent<PlanetSectorPlanetView>();
        if (
            view != null
            && planetViews.Contains(view)
            && view.gameObject.activeInHierarchy
            && view.TryCreateElement(eventData, out element)
        )
            return true;

        element = null;
        return false;
    }

    /// <summary>
    /// Tries to create a fleet drag preview from a rendered planet icon.
    /// </summary>
    /// <param name="element">The selected fleet presentation element.</param>
    /// <param name="windowX">The source-space horizontal window position.</param>
    /// <param name="windowY">The source-space vertical window position.</param>
    /// <param name="sourceX">The source-space horizontal pointer position.</param>
    /// <param name="sourceY">The source-space vertical pointer position.</param>
    /// <param name="preview">Receives the drag preview.</param>
    /// <returns>True when a visible fleet icon produced a preview.</returns>
    internal bool TryGetFleetDragPreview(
        PlanetSectorWindowElement element,
        int windowX,
        int windowY,
        int sourceX,
        int sourceY,
        out DragPreview preview
    )
    {
        preview = null;
        return element?.Icon == PlanetIcon.Fleet
            && TryGetDragPreview(
                element.PlanetIndex,
                windowX,
                windowY,
                sourceX,
                sourceY,
                (PlanetSectorPlanetView view, out Texture texture, out RectTransform rect) =>
                    view.TryGetFleetDragImage(out texture, out rect),
                out preview
            );
    }

    /// <summary>
    /// Tries to create a mobile-headquarters drag preview from a rendered planet overlay.
    /// </summary>
    /// <param name="element">The selected headquarters presentation element.</param>
    /// <param name="windowX">The source-space horizontal window position.</param>
    /// <param name="windowY">The source-space vertical window position.</param>
    /// <param name="sourceX">The source-space horizontal pointer position.</param>
    /// <param name="sourceY">The source-space vertical pointer position.</param>
    /// <param name="preview">Receives the drag preview.</param>
    /// <returns>True when a visible headquarters overlay produced a preview.</returns>
    internal bool TryGetHeadquartersDragPreview(
        PlanetSectorWindowElement element,
        int windowX,
        int windowY,
        int sourceX,
        int sourceY,
        out DragPreview preview
    )
    {
        preview = null;
        return element?.PlanetImage == true
            && TryGetDragPreview(
                element.PlanetIndex,
                windowX,
                windowY,
                sourceX,
                sourceY,
                (PlanetSectorPlanetView view, out Texture texture, out RectTransform rect) =>
                    view.TryGetHeadquartersDragImage(out texture, out rect),
                out preview
            );
    }

    private delegate bool DragImageResolver(
        PlanetSectorPlanetView view,
        out Texture texture,
        out RectTransform rect
    );

    /// <summary>
    /// Creates a drag preview from one rendered child image.
    /// </summary>
    /// <param name="planetIndex">The source planet's render-data index.</param>
    /// <param name="windowX">The window's source-space horizontal offset.</param>
    /// <param name="windowY">The window's source-space vertical offset.</param>
    /// <param name="sourceX">The pointer's source-space horizontal position.</param>
    /// <param name="sourceY">The pointer's source-space vertical position.</param>
    /// <param name="tryGetImage">The resolver for the rendered child image.</param>
    /// <param name="preview">Receives the created drag preview.</param>
    /// <returns>True when a drag preview was created.</returns>
    private bool TryGetDragPreview(
        int planetIndex,
        int windowX,
        int windowY,
        int sourceX,
        int sourceY,
        DragImageResolver tryGetImage,
        out DragPreview preview
    )
    {
        preview = null;
        PlanetSectorPlanetView view = GetActivePlanetView(planetIndex);
        if (
            view == null
            || tryGetImage == null
            || !tryGetImage(view, out Texture texture, out RectTransform rect)
        )
            return false;

        RectInt planetRect = UILayout.GetSourceRect(view.transform as RectTransform);
        RectInt imageRect = UILayout.GetSourceRect(rect);
        RectInt sourceRect = new RectInt(
            windowX + planetRect.x + imageRect.x,
            windowY + planetRect.y + imageRect.y,
            imageRect.width,
            imageRect.height
        );
        preview = UILayout.CreateDragPreview(texture, sourceRect, sourceX, sourceY);
        return preview != null;
    }

    /// <summary>
    /// Verifies authored references when the prefab instance loads.
    /// </summary>
    private void Awake()
    {
        VerifyReferences();
        EnsureWaypointOverlay();
        EnsureHoverTooltip();
        hoverTooltip.Cancel();
    }

    /// <summary>
    /// Reveals a status-bar label after the pointer has rested on the same bar for half a second.
    /// </summary>
    private void Update()
    {
        hoverTooltip?.Advance(Time.unscaledTime);
    }

    /// <summary>
    /// Cancels a pending status-bar label when the window is hidden.
    /// </summary>
    private void OnDisable()
    {
        CancelHoverLabel();
    }

    /// <summary>
    /// Releases child subscriptions and notifies the owning controller.
    /// </summary>
    private void OnDestroy()
    {
        for (int index = 0; index < planetViews.Count; index++)
            UnbindPlanetView(planetViews[index]);
        hoverTooltip?.Destroy();
        Destroyed?.Invoke(this);
    }

    /// <summary>
    /// Advances the delayed status-bar hover using an explicit unscaled timestamp.
    /// </summary>
    /// <param name="unscaledTime">The current unscaled time.</param>
    internal void AdvanceStatusBarHover(float unscaledTime)
    {
        hoverTooltip?.Advance(unscaledTime);
    }

    /// <summary>
    /// Gets or creates a reusable authored planet view.
    /// </summary>
    /// <param name="index">The requested planet index.</param>
    /// <returns>The reusable planet view.</returns>
    private PlanetSectorPlanetView GetPlanetView(int index)
    {
        while (planetViews.Count <= index)
        {
            PlanetSectorPlanetView view = Instantiate(planetPrefab, planetsRoot);
            view.name = $"Planet{planetViews.Count}";
            BindPlanetView(view);
            planetViews.Add(view);
        }
        return planetViews[index];
    }

    /// <summary>
    /// Gets an active rendered planet view by its presentation index.
    /// </summary>
    /// <param name="index">The requested presentation index.</param>
    /// <returns>The matching active planet view, or null.</returns>
    private PlanetSectorPlanetView GetActivePlanetView(int index)
    {
        return
            index >= 0
            && index < planetViews.Count
            && planetViews[index].gameObject.activeInHierarchy
            ? planetViews[index]
            : null;
    }

    /// <summary>
    /// Subscribes to one dynamic planet view.
    /// </summary>
    /// <param name="view">The planet view to bind.</param>
    private void BindPlanetView(PlanetSectorPlanetView view)
    {
        view.Clicked += HandlePlanetClicked;
        view.HoverCleared += HandlePlanetHoverCleared;
        view.Hovered += HandlePlanetHovered;
        view.StatusBarHovered += HandlePlanetStatusBarHovered;
        view.Pressed += HandlePlanetPressed;
        view.Released += HandlePlanetReleased;
    }

    /// <summary>
    /// Releases subscriptions from one dynamic planet view.
    /// </summary>
    /// <param name="view">The planet view to unbind.</param>
    private void UnbindPlanetView(PlanetSectorPlanetView view)
    {
        if (view == null)
            return;

        view.Clicked -= HandlePlanetClicked;
        view.HoverCleared -= HandlePlanetHoverCleared;
        view.Hovered -= HandlePlanetHovered;
        view.StatusBarHovered -= HandlePlanetStatusBarHovered;
        view.Pressed -= HandlePlanetPressed;
        view.Released -= HandlePlanetReleased;
    }

    /// <summary>
    /// Forwards a semantic planet click.
    /// </summary>
    /// <param name="view">The clicked planet view.</param>
    /// <param name="element">The semantic presentation element.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePlanetClicked(
        PlanetSectorPlanetView view,
        PlanetSectorWindowElement element,
        PointerEventData eventData
    )
    {
        Clicked?.Invoke(this, element, eventData);
    }

    /// <summary>
    /// Forwards a semantic planet hover clear.
    /// </summary>
    /// <param name="view">The planet view that lost hover.</param>
    private void HandlePlanetHoverCleared(PlanetSectorPlanetView view)
    {
        CancelHoverLabel();
        HoverCleared?.Invoke(this);
    }

    /// <summary>
    /// Forwards a semantic planet hover.
    /// </summary>
    /// <param name="view">The hovered planet view.</param>
    /// <param name="element">The semantic presentation element.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePlanetHovered(
        PlanetSectorPlanetView view,
        PlanetSectorWindowElement element,
        PointerEventData eventData
    )
    {
        CancelHoverLabel();
        Hovered?.Invoke(this, element, eventData);
    }

    /// <summary>
    /// Shows the hover label for one planet status bar.
    /// </summary>
    /// <param name="view">The planet view containing the status bar.</param>
    /// <param name="statusBar">The hovered status bar.</param>
    private void HandlePlanetStatusBarHovered(
        PlanetSectorPlanetView view,
        PlanetSectorStatusBar statusBar
    )
    {
        if (view == null || statusBar == PlanetSectorStatusBar.None)
        {
            CancelHoverLabel();
            return;
        }

        if (hoveredStatusBarView == view && hoveredStatusBar == statusBar)
            return;

        EnsureHoverTooltip();
        hoveredStatusBarView = view;
        hoveredStatusBar = statusBar;
        hoverTooltip.Begin(GetHoveredStatusBarTooltipContent, Time.unscaledTime);
    }

    /// <summary>
    /// Resolves current content for the hovered planet status bar.
    /// </summary>
    /// <returns>Current tooltip content, or null when the hovered bar is unavailable.</returns>
    private HoverTooltipContent? GetHoveredStatusBarTooltipContent()
    {
        if (
            hoveredStatusBarView == null
            || hoveredStatusBar == PlanetSectorStatusBar.None
            || !hoveredStatusBarView.TryGetStatusBarTooltip(
                hoveredStatusBar,
                out string text,
                out RectInt barBounds
            )
        )
            return null;

        return new HoverTooltipContent(text, barBounds);
    }

    /// <summary>
    /// Hides the status-bar hover label and clears any pending delayed reveal.
    /// </summary>
    private void CancelHoverLabel()
    {
        hoveredStatusBarView = null;
        hoveredStatusBar = PlanetSectorStatusBar.None;
        hoverTooltip?.Cancel();
    }

    /// <summary>
    /// Forwards a semantic planet press.
    /// </summary>
    /// <param name="view">The pressed planet view.</param>
    /// <param name="element">The semantic presentation element.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePlanetPressed(
        PlanetSectorPlanetView view,
        PlanetSectorWindowElement element,
        PointerEventData eventData
    )
    {
        Pressed?.Invoke(this, element, eventData);
    }

    /// <summary>
    /// Forwards a semantic planet release or drop.
    /// </summary>
    /// <param name="view">The released planet view.</param>
    /// <param name="element">The semantic presentation element.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePlanetReleased(
        PlanetSectorPlanetView view,
        PlanetSectorWindowElement element,
        PointerEventData eventData
    )
    {
        Released?.Invoke(this, element, eventData);
    }

    /// <summary>
    /// Gets the current pointer raycast target.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    /// <returns>The current or pressed raycast target.</returns>
    private static GameObject GetRaycastTarget(PointerEventData eventData)
    {
        return eventData?.pointerCurrentRaycast.gameObject
            ?? eventData?.pointerPressRaycast.gameObject;
    }

    /// <summary>
    /// Verifies all authored references and projection values.
    /// </summary>
    private void VerifyReferences()
    {
        if (sectorNameTextField == null)
            throw new MissingReferenceException($"{name}/SectorNameTextField is missing.");
        if (planetsRoot == null)
            throw new MissingReferenceException($"{name}/Planets is missing.");
        if (planetPrefab == null)
            throw new MissingReferenceException($"{name}/PlanetSectorPlanet prefab is missing.");
        if (sectorCoordinateRange == 0f)
            throw new MissingReferenceException($"{name}/SectorCoordinateRange is invalid.");
    }
}
