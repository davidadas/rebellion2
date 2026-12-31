using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Outlines one rendered image on hover and opens its exact authored field on double click.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public sealed class ContentEditorArtworkEditTarget
    : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerClickHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler,
        ISelectHandler,
        IDeselectHandler,
        ICanvasRaycastFilter
{
    private const int _outlineSortingOrder = 29998;
    private static readonly Color _accentColor = new(1f, 0.72f, 0.15f, 1f);
    private static Component previewDragOwner;

    /// <summary>
    /// Gets whether a preview currently owns a pointer drag.
    /// </summary>
    internal static bool IsPreviewDragging => previewDragOwner != null;

    private Action<ContentPackEditorField> opened;
    private Vector2 frameAnchorMax = Vector2.one;
    private Vector2 frameAnchorMin = Vector2.zero;
    private Vector2 hoverFrameAnchorMax = Vector2.one;
    private Vector2 hoverFrameAnchorMin = Vector2.zero;
    private RectTransform hoverFrame;
    private RectTransform resizeGrips;
    private RectMask2D hoverClip;
    private TMP_Text placementText;
    private bool hasTextInk;
    private bool textGeometryChanged;
    private readonly List<RectMask2D> enclosingMasks = new();
    private ContentPackEditorField hoverField;
    private Texture hoverTexture;
    private RectTransform interactionArea;
    private bool? originalRaycastTarget;
    private bool hovered;
    private bool requiresPress;
    private bool selectionOnly;
    private bool editorSelected;
    private bool guidesVisible = true;

    private bool positionsUseTopLeft;
    private InterfaceLayerBinding draggedLayer;
    private bool moving;
    private Vector2 movementOrigin;
    private Vector2 sizeOrigin;
    private Vector2Int visibleSizeOrigin;
    private RectTransform dragTarget;
    private Vector2Int resizeEdges;
    private Vector2Int previewDelta;
    private bool previewAspectLocked;
    private ContentEditorArtworkPlacement dimensions;
    private RectInt? movementBounds;
    private IReadOnlyList<ContentEditorArtworkPlacement> dragPlacements;
    private IReadOnlyList<Vector2Int> placementOrigins = Array.Empty<Vector2Int>();
    private IReadOnlyList<ContentEditorArtworkPlacement> placements =
        Array.Empty<ContentEditorArtworkPlacement>();
    private ContentPackEditorField releasedField;
    private Texture releasedTexture;

    /// <summary>
    /// Gets the exact authored field represented by the hover frame.
    /// </summary>
    internal ContentPackEditorField Field =>
        hovered && !requiresPress ? hoverField ?? releasedField : releasedField ?? hoverField;

    /// <summary>
    /// Gets every authored image state represented by this rendered target.
    /// </summary>
    internal IReadOnlyList<ContentPackEditorField> Fields =>
        new[] { releasedField, hoverField }.Where(value => value != null).Distinct().ToArray();

    /// <summary>
    /// Gets whether this image has authored source coordinates that can be moved.
    /// </summary>
    internal bool CanMove => placements.Count > 0;
    internal bool CanResize => dimensions != null;

    internal bool IsLayerPlacement => positionsUseTopLeft;
    internal bool IsTextPlacement => placementText != null;
    internal bool HasSeparateHitArea => interactionArea != null;

    internal bool IsEditorSelected => editorSelected;

    internal bool IsSelectedForPlacement => editorSelected || IsSelected;

    internal bool IsContentRegion { get; set; }

    internal Vector2Int ActiveResizeEdges => moving ? resizeEdges : Vector2Int.zero;

    internal IReadOnlyList<ContentEditorArtworkPlacement> Placements => placements;

    private bool IsSelected => EventSystem.current?.currentSelectedGameObject == gameObject;
    private bool UsesAuthoredHitArea => placementText != null || interactionArea != null;
    private static bool IsAspectModifierHeld =>
        Application.isPlaying
        && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));

    internal bool IsBackdrop =>
        IsGalaxyBackdrop
        || releasedField?.Container?.Name == nameof(WindowBackgroundArtwork)
        || name == "BlackWindowUnderlayImage";

    internal bool IsGalaxyBackdrop =>
        releasedField?.MemberName == nameof(GalaxyBackground.ImagePath)
        && releasedField.Group == nameof(FactionTheme.GalaxyBackground);

    /// <summary>
    /// Checks the coordinate instances emitted by this target when moved or resized.
    /// </summary>
    /// <param name="field">A coordinate from the completed gesture.</param>
    /// <returns>Whether the coordinate belongs to this target.</returns>
    internal bool OwnsCoordinate(ContentPackEditorField field)
    {
        bool Matches(ContentEditorArtworkPlacement pair) =>
            pair != null && (pair.XField == field || pair.YField == field);

        return Matches(dimensions) || placements.Any(pair => Matches(pair) || Matches(pair.Size));
    }

    /// <summary>
    /// Keeps the edited control outlined while focus is in its property panel.
    /// </summary>
    /// <param name="selected">Whether the inspector is editing this control.</param>
    internal void SetEditorSelection(bool selected)
    {
        editorSelected = selected;
        SetHovered(hovered);
    }

    /// <summary>
    /// Shows or hides the placement outline and resize grips.
    /// </summary>
    /// <param name="visible">Whether to draw the target's guides.</param>
    internal void SetGuidesVisible(bool visible)
    {
        if (guidesVisible == visible)
            return;
        guidesVisible = visible;
        SetHovered(hovered);
    }

    /// <summary>
    /// Suppresses hover effects across previews for the duration of a pointer drag.
    /// </summary>
    /// <param name="owner">The component handling the gesture.</param>
    /// <param name="dragging">Whether the owner is starting or ending its gesture.</param>
    internal static void SetPreviewDragging(Component owner, bool dragging)
    {
        if (dragging)
            previewDragOwner = owner;
        else if (previewDragOwner == owner)
            previewDragOwner = null;
    }

    /// <summary>
    /// Configures the represented image field and its navigation callback.
    /// </summary>
    /// <param name="value">The exact field supplying the rendered texture.</param>
    /// <param name="onOpened">The action invoked after an intentional double click.</param>
    /// <param name="contentBounds">The texture-space bounds containing visible pixels.</param>
    /// <exception cref="InvalidOperationException">The target has no graphic to bind.</exception>
    public void Bind(
        ContentPackEditorField value,
        Action<ContentPackEditorField> onOpened,
        RectInt contentBounds
    )
    {
        Bind(value, value, onOpened, contentBounds, contentBounds, null, null, null);
    }

    /// <summary>
    /// Configures the released and hover-state fields represented by one rendered image.
    /// </summary>
    /// <param name="releasedValue">The field supplying the released texture.</param>
    /// <param name="hoverValue">The field supplying the hover texture, or the released field when unchanged.</param>
    /// <param name="onOpened">The action invoked after an intentional double click.</param>
    /// <param name="releasedContentBounds">The released texture's visible-pixel bounds.</param>
    /// <param name="hoverContentBounds">The hover texture's visible-pixel bounds.</param>
    /// <param name="previewHoverTexture">The hover texture to exercise when the gameplay control uses a separate hit area.</param>
    /// <param name="placementBindings">The authored coordinate pairs moved with this image.</param>
    /// <param name="pointerInteractionArea">The optional gameplay hit area that may begin interaction with this image.</param>
    /// <param name="requiresPress">Whether the alternate texture is shown by the gameplay press handler.</param>
    /// <param name="bounds">The optional source-space limits for placement.</param>
    /// <exception cref="InvalidOperationException">The target has no graphic to bind.</exception>
    internal void Bind(
        ContentPackEditorField releasedValue,
        ContentPackEditorField hoverValue,
        Action<ContentPackEditorField> onOpened,
        RectInt releasedContentBounds,
        RectInt hoverContentBounds,
        Texture previewHoverTexture,
        IReadOnlyList<ContentEditorArtworkPlacement> placementBindings = null,
        RectTransform pointerInteractionArea = null,
        bool requiresPress = false,
        RectInt? bounds = null
    )
    {
        if (releasedValue == null && hoverValue == null && placementBindings?.Count is not > 0)
            throw new ArgumentNullException(nameof(releasedValue));
        Graphic graphic = GetComponent<Graphic>();
        if (graphic == null && placementBindings?.Count is not > 0)
            throw new InvalidOperationException("An artwork binding requires a Graphic component.");

        UnbindTextGeometry();
        selectionOnly = false;
        releasedField = releasedValue ?? hoverValue;
        hoverField = hoverValue ?? releasedValue;
        opened =
            releasedField == null
                ? null
                : onOpened ?? throw new ArgumentNullException(nameof(onOpened));
        RawImage image = graphic as RawImage;
        if (graphic != null)
        {
            originalRaycastTarget ??= graphic.raycastTarget;
            graphic.raycastTarget = true;
        }
        releasedTexture = image?.texture;
        hoverTexture = previewHoverTexture;
        interactionArea = pointerInteractionArea;
        this.requiresPress = requiresPress;
        placements = placementBindings ?? Array.Empty<ContentEditorArtworkPlacement>();
        movementBounds = bounds;
        dimensions = placements
            .Select(position => position.Size)
            .FirstOrDefault(size => size != null);
        placementOrigins = Array.Empty<Vector2Int>();
        moving = false;
        CalculateFrameAnchors(image, releasedContentBounds, out frameAnchorMin, out frameAnchorMax);
        CalculateFrameAnchors(
            image,
            hoverContentBounds,
            out hoverFrameAnchorMin,
            out hoverFrameAnchorMax
        );
        hoverFrame ??= CreateHoverFrame(transform);
        SetHovered(false);
    }

    /// <summary>
    /// Enables placement for a graphic with no replaceable image field.
    /// </summary>
    /// <param name="placement">The two authored source coordinates moved with the graphic.</param>
    /// <param name="bounds">The allowed placement area, when the graphic must stay within its preview.</param>
    internal void BindPlacement(ContentEditorArtworkPlacement placement, RectInt? bounds = null)
    {
        Bind(null, null, null, default, default, null, new[] { placement }, bounds: bounds);
        if (GetComponent<Graphic>() is not TMP_Text text)
            return;

        placementText = text;
        placementText.OnPreRenderText += UpdateTextGeometry;
        placementText.ForceMeshUpdate(ignoreActiveState: true);
        SetHovered(false);
    }

    /// <summary>
    /// Moves a visible control while retaining its existing artwork bindings.
    /// </summary>
    /// <param name="placement">The control's editable position.</param>
    /// <param name="onOpened">Opens the position fields when the control has no artwork fields.</param>
    /// <param name="size">The control's editable width and height, when supported.</param>
    /// <param name="useTopLeft">Whether the saved coordinates describe the top-left corner rather than the pivot.</param>
    internal void BindControlPlacement(
        ContentEditorArtworkPlacement placement,
        Action<ContentPackEditorField> onOpened,
        ContentEditorArtworkPlacement size = null,
        bool useTopLeft = false
    )
    {
        if (Field == null)
            Bind(
                placement.XField,
                placement.XField,
                onOpened,
                default,
                default,
                null,
                new[] { placement }
            );
        else
            placements = new[] { placement };
        dimensions = size;
        positionsUseTopLeft = useTopLeft;
        IsContentRegion = true;
    }

    /// <summary>
    /// Gives another instance of a pooled control the same layout and inspector selection.
    /// </summary>
    /// <param name="source">The bound instance of this control.</param>
    /// <param name="onOpened">Opens the selected element in the inspector.</param>
    internal void BindRepeatedPlacement(
        ContentEditorArtworkEditTarget source,
        Action<ContentPackEditorField> onOpened
    )
    {
        if (Field == null)
        {
            var field = source.Field ?? source.placements[0].XField;
            Bind(field, field, onOpened, default, default, null, source.placements);
        }
        else
            placements = source.placements;
        dimensions = source.dimensions;
        positionsUseTopLeft = source.positionsUseTopLeft;
        IsContentRegion = source.IsContentRegion;
    }

    /// <summary>
    /// Adds a selection outline to a non-interactive rectangle that follows a preview object.
    /// </summary>
    internal void BindSelection()
    {
        Clear();
        selectionOnly = true;
        frameAnchorMin = Vector2.zero;
        frameAnchorMax = Vector2.one;
        hoverFrame ??= CreateHoverFrame(transform);
        SetHovered(false);
    }

    /// <summary>
    /// Measures the visible glyph quads after the text renderer lays them out.
    /// </summary>
    /// <param name="textInfo">The text geometry for the current preview frame.</param>
    private void UpdateTextGeometry(TMP_TextInfo textInfo)
    {
        Vector2 minimum = new(float.PositiveInfinity, float.PositiveInfinity);
        Vector2 maximum = new(float.NegativeInfinity, float.NegativeInfinity);
        for (int index = 0; index < textInfo.characterCount; index++)
        {
            TMP_CharacterInfo glyph = textInfo.characterInfo[index];
            if (!glyph.isVisible)
                continue;
            minimum = Vector2.Min(minimum, glyph.bottomLeft);
            maximum = Vector2.Max(maximum, glyph.topRight);
        }

        Rect rect = placementText.rectTransform.rect;
        hasTextInk =
            rect.width > 0f && rect.height > 0f && maximum.x > minimum.x && maximum.y > minimum.y;
        if (hasTextInk)
        {
            frameAnchorMin = (minimum - rect.min) / rect.size;
            frameAnchorMax = (maximum - rect.min) / rect.size;
        }
        textGeometryChanged = true;
    }

    /// <summary>
    /// Releases the listener and geometry belonging to a previous text binding.
    /// </summary>
    private void UnbindTextGeometry()
    {
        if (placementText != null)
            placementText.OnPreRenderText -= UpdateTextGeometry;
        placementText = null;
        hasTextInk = false;
        textGeometryChanged = false;
    }

    /// <summary>
    /// Enables independent edge and corner resizing of an editable rectangle.
    /// </summary>
    /// <param name="position">The fields storing the rectangle's source position.</param>
    /// <param name="size">The fields storing its width and height.</param>
    /// <param name="bounds">The editable bounds in the same source coordinates.</param>
    /// <param name="selectionField">The region field used to select its inspector.</param>
    /// <param name="onOpened">Opens the region's property inspector.</param>
    internal void BindResizableArea(
        ContentEditorArtworkPlacement position,
        ContentEditorArtworkPlacement size,
        RectInt? bounds,
        ContentPackEditorField selectionField = null,
        Action<ContentPackEditorField> onOpened = null
    )
    {
        Bind(
            selectionField,
            selectionField,
            onOpened,
            default,
            default,
            null,
            new[] { position },
            bounds: bounds
        );
        dimensions = size;
        SetHovered(false);
    }

    /// <summary>
    /// Captures the rendered and authored origins for one click-drag placement gesture.
    /// </summary>
    /// <param name="pointer">The pointer grab, when resize is available.</param>
    /// <param name="target">The control represented by a separate hit area, if applicable.</param>
    /// <returns>True when the image has valid movable coordinate fields.</returns>
    internal bool BeginMove(PointerEventData pointer = null, RectTransform target = null)
    {
        if (!CanMove)
            return false;

        resizeEdges =
            pointer == null
                ? Vector2Int.zero
                : GetResizeEdges(
                    pointer.pressPosition,
                    pointer.pressEventCamera ?? pointer.enterEventCamera
                );
        dragPlacements =
            resizeEdges == Vector2Int.zero
                ? placements
                : placements
                    .Concat(
                        placements
                            .Select(position => position.Size)
                            .Append(dimensions)
                            .Where(size => size != null)
                            .Distinct()
                    )
                    .ToArray();
        dragTarget = target ?? (RectTransform)transform;
        var layer = dragTarget.GetComponent<InterfaceLayerBinding>();
        visibleSizeOrigin = Vector2Int.RoundToInt(dragTarget.rect.size);
        List<Vector2Int> origins = new(dragPlacements.Count);
        foreach (ContentEditorArtworkPlacement placement in dragPlacements)
        {
            if (placement == dimensions)
            {
                origins.Add(visibleSizeOrigin);
                continue;
            }
            if (positionsUseTopLeft && layer != null && placements.Contains(placement))
            {
                origins.Add(layer.GetLayoutRect().position);
                continue;
            }
            if (
                !int.TryParse(
                    placement.XField.Value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int x
                )
                || !int.TryParse(
                    placement.YField.Value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int y
                )
            )
                return false;
            origins.Add(new Vector2Int(x, y));
        }

        movementOrigin = dragTarget.anchoredPosition;
        sizeOrigin = dragTarget.sizeDelta;
        placementOrigins = origins;
        previewDelta = Vector2Int.zero;
        previewAspectLocked = false;
        moving = true;
        draggedLayer = layer;
        draggedLayer?.SetPreviewDragging(true);
        return true;
    }

    /// <summary>
    /// Moves the rendered image by a source-space delta without committing project data.
    /// </summary>
    /// <param name="delta">The top-left source-coordinate movement from the grab point.</param>
    /// <param name="preserveAspect">The gesture's resize modifier, or null to read Shift.</param>
    /// <returns>The applied changes in position and size.</returns>
    internal (Vector2Int Position, Vector2Int Size) PreviewMove(
        Vector2Int delta,
        bool? preserveAspect = null
    )
    {
        if (!moving)
            return default;
        previewDelta = delta;
        previewAspectLocked =
            resizeEdges != Vector2Int.zero && (preserveAspect ?? IsAspectModifierHeld);
        (Vector2Int position, Vector2Int size) = GetDragDeltas(delta, previewAspectLocked);
        Vector2Int offset = GetAnchorOffset(position, size);
        dragTarget.anchoredPosition = movementOrigin + new Vector2(offset.x, -offset.y);
        if (resizeEdges != Vector2Int.zero)
            dragTarget.sizeDelta = sizeOrigin + (Vector2)size;
        return (position, size);
    }

    /// <summary>
    /// Completes one preview move and returns every authored coordinate that must be committed.
    /// </summary>
    /// <param name="delta">The final top-left source-coordinate movement.</param>
    /// <param name="preserveAspect">The gesture's resize modifier, or null to read Shift.</param>
    /// <returns>The distinct authored coordinate replacements.</returns>
    internal IReadOnlyList<ContentEditorArtworkPlacementChange> CompleteMove(
        Vector2Int delta,
        bool? preserveAspect = null
    )
    {
        if (!moving)
            return Array.Empty<ContentEditorArtworkPlacementChange>();

        (Vector2Int position, Vector2Int size) = PreviewMove(delta, preserveAspect);
        List<ContentEditorArtworkPlacementChange> changes = new(dragPlacements.Count * 2);
        if (delta != Vector2Int.zero)
        {
            for (int index = 0; index < dragPlacements.Count; index++)
            {
                ContentEditorArtworkPlacement placement = dragPlacements[index];
                Vector2Int origin = placementOrigins[index];
                Vector2Int offset =
                    !placements.Contains(placement) ? Vector2Int.Max(Vector2Int.one - origin, size)
                    : positionsUseTopLeft ? position
                    : GetAnchorOffset(position, size);
                if (offset.x != 0 || resizeEdges == Vector2Int.zero && !positionsUseTopLeft)
                    AddPlacementChange(changes, placement.XField, checked(origin.x + offset.x));
                if (offset.y != 0 || resizeEdges == Vector2Int.zero && !positionsUseTopLeft)
                    AddPlacementChange(changes, placement.YField, checked(origin.y + offset.y));
            }
        }
        if (resizeEdges != Vector2Int.zero || positionsUseTopLeft)
            CancelMove();
        else
        {
            moving = false;
            draggedLayer?.SetPreviewDragging(false);
            draggedLayer = null;
            placementOrigins = Array.Empty<Vector2Int>();
        }
        return changes;
    }

    /// <summary>
    /// Converts leading-edge motion to anchored motion so the opposite edge stays fixed.
    /// </summary>
    /// <param name="position">The displacement of the rectangle's top-left corner.</param>
    /// <param name="size">The change in width and height.</param>
    /// <returns>The corresponding displacement of the control's pivot.</returns>
    private Vector2Int GetAnchorOffset(Vector2Int position, Vector2Int size) =>
        position
        + Vector2Int.RoundToInt(
            new Vector2(size.x * dragTarget.pivot.x, size.y * (1f - dragTarget.pivot.y))
        );

    /// <summary>
    /// Keeps an edited rectangle within its source canvas and preserves a positive size.
    /// </summary>
    /// <param name="delta">The proposed drag from the captured origin.</param>
    /// <param name="preserveAspect">Whether both dimensions scale together.</param>
    /// <returns>Adjustments to the source position and size.</returns>
    private (Vector2Int Position, Vector2Int Size) GetDragDeltas(
        Vector2Int delta,
        bool preserveAspect
    )
    {
        if (delta == Vector2Int.zero)
            return default;
        Vector2Int origin = Vector2Int.RoundToInt(new Vector2(movementOrigin.x, -movementOrigin.y));
        Vector2Int size = visibleSizeOrigin;
        if (resizeEdges == Vector2Int.zero)
        {
            return (
                movementBounds is RectInt bounds
                    ? Vector2Int.Max(bounds.min, Vector2Int.Min(origin + delta, bounds.max - size))
                        - origin
                    : delta,
                Vector2Int.zero
            );
        }
        if (preserveAspect && size.x > 0 && size.y > 0)
            return ResizeProportionally(origin, size, delta);
        Vector2Int minimum = movementBounds?.min ?? new Vector2Int(int.MinValue, int.MinValue);
        Vector2Int maximum = movementBounds?.max ?? new Vector2Int(int.MaxValue, int.MaxValue);
        (int left, int width) = ResizeAxis(
            resizeEdges.x,
            delta.x,
            origin.x,
            size.x,
            minimum.x,
            maximum.x
        );
        (int top, int height) = ResizeAxis(
            resizeEdges.y,
            delta.y,
            origin.y,
            size.y,
            minimum.y,
            maximum.y
        );
        return (new Vector2Int(left, top), new Vector2Int(width, height));
    }

    /// <summary>
    /// Scales the rectangle from the opposite edge or corner, centering movement on an ungrabbed axis.
    /// </summary>
    /// <param name="anchor">The rectangle's original pivot in source coordinates.</param>
    /// <param name="size">The dimensions at the start of the gesture.</param>
    /// <param name="delta">The pointer movement from the start of the gesture.</param>
    /// <returns>Adjustments to the rectangle's leading edge and size.</returns>
    private (Vector2Int Position, Vector2Int Size) ResizeProportionally(
        Vector2Int anchor,
        Vector2Int size,
        Vector2Int delta
    )
    {
        Vector2 direction = new((float)resizeEdges.x * size.x, (float)resizeEdges.y * size.y);
        float scale = 1f + Vector2.Dot(delta, direction) / direction.sqrMagnitude;
        float minimum = 1f / Mathf.Min(size.x, size.y);
        float maximum = float.PositiveInfinity;
        if (movementBounds is RectInt bounds)
        {
            Vector2Int leading = anchor - GetAnchorOffset(Vector2Int.zero, size);
            maximum = Mathf.Min(
                GetScaleLimit(resizeEdges.x, leading.x, size.x, bounds.xMin, bounds.xMax),
                GetScaleLimit(resizeEdges.y, leading.y, size.y, bounds.yMin, bounds.yMax)
            );
        }
        float constrained = Mathf.Clamp(scale, minimum, Mathf.Max(minimum, maximum));
        Vector2Int change = Vector2Int.RoundToInt((Vector2)size * constrained) - size;
        return (
            new Vector2Int(
                ResizeOriginShift(resizeEdges.x, change.x),
                ResizeOriginShift(resizeEdges.y, change.y)
            ),
            change
        );
    }

    /// <summary>
    /// Finds the maximum proportional scale before a grabbed or centered axis reaches its bounds.
    /// </summary>
    /// <param name="edge">The grabbed edge direction, or zero for symmetric scaling.</param>
    /// <param name="origin">The original leading edge.</param>
    /// <param name="length">The original size.</param>
    /// <param name="minimum">The preview's leading boundary.</param>
    /// <param name="maximum">The preview's trailing boundary.</param>
    /// <returns>The largest allowed scale on this axis.</returns>
    private static float GetScaleLimit(int edge, int origin, int length, int minimum, int maximum)
    {
        float before = (float)origin - minimum;
        float after = (float)maximum - origin - length;
        float room =
            edge < 0 ? before
            : edge > 0 ? after
            : 2f * Mathf.Min(before, after);
        return 1f + room / length;
    }

    /// <summary>
    /// Places the resized axis against its fixed opposite edge or around its center.
    /// </summary>
    /// <param name="edge">The grabbed edge direction, or zero for symmetric scaling.</param>
    /// <param name="change">The change in length in whole source pixels.</param>
    /// <returns>The movement of the leading edge.</returns>
    private static int ResizeOriginShift(int edge, int change) =>
        edge < 0 ? -change
        : edge > 0 ? 0
        : -Mathf.RoundToInt(0.5f * change);

    /// <summary>
    /// Resizes one edge while retaining the opposite edge and a positive size.
    /// </summary>
    /// <param name="edge">The direction of the grabbed edge, or zero when this axis is fixed.</param>
    /// <param name="delta">The source-pixel pointer movement on the axis.</param>
    /// <param name="origin">The original leading edge.</param>
    /// <param name="length">The original size.</param>
    /// <param name="minimum">The canvas's leading edge.</param>
    /// <param name="maximum">The canvas's trailing edge.</param>
    /// <returns>The change to the leading edge and size.</returns>
    private static (int Position, int Size) ResizeAxis(
        int edge,
        int delta,
        int origin,
        int length,
        int minimum,
        int maximum
    )
    {
        if (edge == 0 || delta == 0)
            return default;
        if (edge < 0)
        {
            int adjustment = Mathf.Clamp(
                delta,
                (int)System.Math.Max(int.MinValue, (long)minimum - origin),
                length - 1
            );
            return (adjustment, -adjustment);
        }
        if (edge > 0)
            return (
                0,
                Mathf.Clamp(
                    delta,
                    1 - length,
                    (int)System.Math.Min(int.MaxValue, (long)maximum - origin - length)
                )
            );
        return default;
    }

    /// <summary>
    /// Locates the closest resize edge in a narrow band around the selected outline.
    /// </summary>
    /// <param name="position">The screen point to check.</param>
    /// <param name="camera">The event camera for the preview.</param>
    /// <returns>Each grabbed edge as −1 or 1 in source coordinates, or zero on an untouched axis.</returns>
    internal Vector2Int GetResizeEdges(Vector2 position, Camera camera)
    {
        if (
            dimensions == null
            || !guidesVisible
            || !IsContentRegion && !IsSelectedForPlacement
            || transform is not RectTransform rect
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rect,
                position,
                camera,
                out Vector2 point
            )
        )
            return Vector2Int.zero;
        Rect area = rect.rect;
        if (area.width <= 0 || area.height <= 0)
            return Vector2Int.zero;

        const float edgePixels = 6f;
        Vector2 screenOrigin = RectTransformUtility.WorldToScreenPoint(
            camera,
            rect.TransformPoint(area.min)
        );
        Vector2 screenRight = RectTransformUtility.WorldToScreenPoint(
            camera,
            rect.TransformPoint(new Vector2(area.xMax, area.yMin))
        );
        Vector2 screenTop = RectTransformUtility.WorldToScreenPoint(
            camera,
            rect.TransformPoint(new Vector2(area.xMin, area.yMax))
        );
        float horizontal =
            area.width * Mathf.Min(0.25f, edgePixels / Vector2.Distance(screenOrigin, screenRight));
        float vertical =
            area.height * Mathf.Min(0.25f, edgePixels / Vector2.Distance(screenOrigin, screenTop));
        float outsideX = IsSelectedForPlacement ? horizontal * 0.5f : 0f;
        float outsideY = IsSelectedForPlacement ? vertical * 0.5f : 0f;
        if (
            point.x < area.xMin - outsideX
            || point.x > area.xMax + outsideX
            || point.y < area.yMin - outsideY
            || point.y > area.yMax + outsideY
        )
            return Vector2Int.zero;
        return new Vector2Int(
            point.x - area.xMin <= horizontal ? -1
                : area.xMax - point.x <= horizontal ? 1
                : 0,
            area.yMax - point.y <= vertical ? -1
                : point.y - area.yMin <= vertical ? 1
                : 0
        );
    }

    /// <summary>
    /// Restores the rendered origin when an in-progress placement gesture is interrupted.
    /// </summary>
    internal void CancelMove()
    {
        if (moving)
        {
            dragTarget.anchoredPosition = movementOrigin;
            if (dimensions != null)
                dragTarget.sizeDelta = sizeOrigin;
        }
        draggedLayer?.SetPreviewDragging(false);
        draggedLayer = null;
        moving = false;
        placementOrigins = Array.Empty<Vector2Int>();
    }

    /// <summary>
    /// Shows an unfilled frame while the pointer is over the represented image.
    /// </summary>
    /// <param name="eventData">The pointer-enter event.</param>
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (
            GetComponentInParent<ContentEditorArtworkWindowPreview>() is { } preview
            && (UsesAuthoredHitArea || preview.SelectOnSingleClick)
        )
        {
            preview.OnPointerMove(eventData);
            return;
        }
        ContentEditorArtworkEditTarget enteredTarget =
            eventData?.pointerEnter == null
                ? this
                : eventData.pointerEnter.GetComponentInParent<ContentEditorArtworkEditTarget>();
        SetHovered(enteredTarget == this);
    }

    /// <summary>
    /// Hides the frame after the pointer leaves the represented image.
    /// </summary>
    /// <param name="eventData">The pointer-exit event.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        if (
            GetComponentInParent<ContentEditorArtworkWindowPreview>() is not { } preview
            || !UsesAuthoredHitArea && !preview.SelectOnSingleClick
        )
            SetHovered(false);
    }

    /// <summary>
    /// Opens the exact authored image field after an intentional primary-button double click.
    /// </summary>
    /// <param name="eventData">The completed pointer gesture.</param>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (
            eventData.button == PointerEventData.InputButton.Left
            && eventData.clickCount == 1
            && GetComponentInParent<ContentEditorSectorPreview>()
                is { SelectOnSingleClick: true } sector
            && sector.TrySelectArtwork(Field)
        )
        {
            eventData.Use();
            return;
        }
        if (IsPreviewDragging)
            return;
        if (
            GetComponentInParent<ContentEditorArtworkWindowPreview>() is { } preview
            && (UsesAuthoredHitArea || preview.SelectOnSingleClick)
        )
        {
            preview.OnPointerClick(eventData);
            return;
        }
        if (
            eventData?.button == PointerEventData.InputButton.Left
            && GetComponentInParent<IContentEditorArtworkDragPreview>() != null
        )
            Select(this);
        TryOpen(eventData);
    }

    /// <summary>
    /// Gives one preview element keyboard focus or clears it when the background is clicked.
    /// </summary>
    /// <param name="target">The selected artwork, or null to clear artwork focus.</param>
    internal static void Select(ContentEditorArtworkEditTarget target)
    {
        EventSystem events = EventSystem.current;
        GameObject focused = events?.currentSelectedGameObject;
        if (
            events != null
            && (
                target != null
                || focused && focused.TryGetComponent<ContentEditorArtworkEditTarget>(out _)
            )
        )
            events.SetSelectedGameObject(target == null ? null : target.gameObject);
    }

    /// <summary>
    /// Keeps the frame visible as focus enters this artwork.
    /// </summary>
    /// <param name="eventData">The focus event.</param>
    public void OnSelect(BaseEventData eventData) => SetHovered(hovered, true);

    /// <summary>
    /// Returns to the hover outline after focus leaves this artwork.
    /// </summary>
    /// <param name="eventData">The focus event.</param>
    public void OnDeselect(BaseEventData eventData) => SetHovered(hovered, false);

    /// <summary>
    /// Sends a source-pixel nudge to the owning preview.
    /// </summary>
    /// <param name="delta">The horizontal and downward source displacement.</param>
    /// <returns>True when the preview handles movement for this target.</returns>
    internal bool Nudge(Vector2Int delta) =>
        GetComponentInParent<IContentEditorArtworkDragPreview>()?.NudgeArtwork(this, delta) == true;

    /// <summary>
    /// Routes a grab through the preview even when an image has its own gameplay drag handler.
    /// </summary>
    /// <param name="eventData">The initial drag event.</param>
    public void OnBeginDrag(PointerEventData eventData) =>
        GetComponentInParent<IContentEditorArtworkDragPreview>()?.OnBeginDrag(eventData);

    /// <summary>
    /// Routes movement of the current artwork to the preview.
    /// </summary>
    /// <param name="eventData">The current drag event.</param>
    public void OnDrag(PointerEventData eventData) =>
        GetComponentInParent<IContentEditorArtworkDragPreview>()?.OnDrag(eventData);

    /// <summary>
    /// Routes the completed placement gesture to the preview.
    /// </summary>
    /// <param name="eventData">The final drag event.</param>
    public void OnEndDrag(PointerEventData eventData) =>
        GetComponentInParent<IContentEditorArtworkDragPreview>()?.OnEndDrag(eventData);

    /// <summary>
    /// Applies hover state from direct pointer events or a composed-preview router.
    /// </summary>
    /// <param name="hovered">Whether this image is the current edit target.</param>
    /// <param name="selected">The selection state during a focus event, when provided.</param>
    internal void SetHovered(bool hovered, bool? selected = null)
    {
        if (hoverFrame == null || releasedField == null && !CanMove && !selectionOnly)
            return;
        hovered &= !IsPreviewDragging;
        this.hovered = hovered;
        textGeometryChanged = false;
        if (hoverTexture != null && GetComponent<Graphic>() is RawImage image)
            image.texture = hovered ? hoverTexture : releasedTexture;
        bool hasSelection = editorSelected || (selected ?? IsSelected);
        bool showResizeGrips = dimensions != null && hasSelection;
        bool showFrame =
            guidesVisible
            && (hovered || hasSelection)
            && (placementText == null || hasTextInk || showResizeGrips);
        if (showFrame)
        {
            if (hoverClip == null)
            {
                GetComponentsInParent(false, enclosingMasks);
                if (enclosingMasks.Count > 0)
                    hoverClip = hoverFrame.gameObject.AddComponent<RectMask2D>();
            }
            if (showResizeGrips && resizeGrips == null)
                resizeGrips = CreateResizeGrips(hoverFrame);
            if (resizeGrips != null)
                resizeGrips.gameObject.SetActive(showResizeGrips);
            ConfigureFrameGeometry(
                hoverFrame,
                transform,
                showResizeGrips ? Vector2.zero
                    : Field == releasedField ? frameAnchorMin
                    : hoverFrameAnchorMin,
                showResizeGrips ? Vector2.one
                    : Field == releasedField ? frameAnchorMax
                    : hoverFrameAnchorMax,
                showResizeGrips ? resizeGrips : null
            );
        }
        hoverFrame.gameObject.SetActive(showFrame);
        if (showFrame)
            ClipHoverFrame();
    }

    /// <summary>
    /// Opens the state currently represented beneath the pointer after a primary-button double click.
    /// </summary>
    /// <param name="eventData">The completed pointer gesture.</param>
    /// <returns>True when an authored field was opened.</returns>
    internal bool TryOpen(PointerEventData eventData)
    {
        ContentPackEditorField current = Field;
        if (
            current == null
            || eventData?.button != PointerEventData.InputButton.Left
            || eventData.clickCount < 2
        )
            return false;
        eventData.Use();
        opened?.Invoke(current);
        return true;
    }

    /// <summary>
    /// Reports whether the pointer is over the represented image.
    /// </summary>
    /// <param name="position">The pointer's screen position.</param>
    /// <param name="camera">The event camera, when required by the canvas.</param>
    /// <returns>True while the image contains the pointer.</returns>
    internal bool ContainsScreenPoint(Vector2 position, Camera camera) =>
        TryHitScreenPoint(position, camera, out _);

    /// <summary>
    /// Distinguishes a hit on rendered artwork from the associated gameplay grab area.
    /// </summary>
    /// <param name="position">The pointer's screen position.</param>
    /// <param name="camera">The event camera, when required by the canvas.</param>
    /// <param name="onArtwork">Whether the point lies on the artwork itself.</param>
    /// <returns>True when either the artwork or its grab area contains the point.</returns>
    internal bool TryHitScreenPoint(Vector2 position, Camera camera, out bool onArtwork)
    {
        if (
            IsLayerPlacement
            && !IsSelectedForPlacement
            && GetComponent<Graphic>() is { } graphic
            && (
                !graphic.enabled
                || graphic.color.a <= 0f
                || graphic is RawImage { texture: null }
                || graphic is TMP_Text text && string.IsNullOrWhiteSpace(text.text)
            )
        )
        {
            onArtwork = false;
            return false;
        }
        onArtwork = ContainsArtworkPoint(position, camera);
        if (
            !onArtwork
            && (
                interactionArea == null
                || !RectTransformUtility.RectangleContainsScreenPoint(
                    interactionArea,
                    position,
                    camera
                )
            )
        )
            return false;
        for (Transform parent = transform.parent; parent != null; parent = parent.parent)
        {
            if (
                parent.TryGetComponent<ContentEditorArtworkWindowPreview>(out _)
                || parent.TryGetComponent<ContentEditorSectorPreview>(out _)
            )
                break;
            if (
                parent.TryGetComponent(out RectMask2D mask)
                && mask.isActiveAndEnabled
                && !mask.IsRaycastLocationValid(position, camera)
            )
            {
                onArtwork = false;
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Tests the pointer against the rendered bounds rather than the control's layout rectangle.
    /// </summary>
    /// <param name="position">The pointer's screen position.</param>
    /// <param name="camera">The event camera, when required by the canvas.</param>
    /// <returns>True when the pointer is inside the rendered bounds.</returns>
    private bool ContainsArtworkPoint(Vector2 position, Camera camera)
    {
        if (GetResizeEdges(position, camera) != Vector2Int.zero)
            return true;
        if (
            placementText != null && !hasTextInk
            || transform is not RectTransform imageRect
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                imageRect,
                position,
                camera,
                out Vector2 localPoint
            )
        )
            return false;
        Rect rect = imageRect.rect;
        if (rect.width <= 0f || rect.height <= 0f)
            return false;
        Vector2 normalized = new(
            (localPoint.x - rect.xMin) / rect.width,
            (localPoint.y - rect.yMin) / rect.height
        );
        Vector2 minimum =
            hovered && hoverField != releasedField ? hoverFrameAnchorMin : frameAnchorMin;
        Vector2 maximum =
            hovered && hoverField != releasedField ? hoverFrameAnchorMax : frameAnchorMax;
        return normalized.x >= minimum.x
            && normalized.x <= maximum.x
            && normalized.y >= minimum.y
            && normalized.y <= maximum.y;
    }

    /// <summary>
    /// Restricts direct Unity raycasts to the visible artwork instead of its transparent canvas.
    /// </summary>
    /// <param name="screenPoint">The pointer position in screen coordinates.</param>
    /// <param name="eventCamera">The camera used by the owning canvas.</param>
    /// <returns>True when the pointer is over visible artwork represented by this target.</returns>
    public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera) =>
        ContainsScreenPoint(screenPoint, eventCamera);

    /// <summary>
    /// Hides the frame and releases its authored-field reference.
    /// </summary>
    public void Clear()
    {
        CancelMove();
        UnbindTextGeometry();
        Graphic graphic = GetComponent<Graphic>();
        if (graphic != null && originalRaycastTarget.HasValue)
            graphic.raycastTarget = originalRaycastTarget.Value;
        originalRaycastTarget = null;
        releasedField = null;
        hoverField = null;
        releasedTexture = null;
        hoverTexture = null;
        interactionArea = null;
        hovered = false;
        selectionOnly = false;
        editorSelected = false;
        IsContentRegion = false;
        positionsUseTopLeft = false;
        opened = null;
        placements = Array.Empty<ContentEditorArtworkPlacement>();
        dimensions = null;
        movementBounds = null;
        if (hoverFrame != null)
            hoverFrame.gameObject.SetActive(false);
    }

    /// <summary>
    /// Hides the transient frame when its preview or image becomes inactive.
    /// </summary>
    private void OnDisable()
    {
        CancelMove();
        SetHovered(false);
    }

    /// <summary>
    /// Detaches the text renderer if the edit target is removed.
    /// </summary>
    private void OnDestroy() => UnbindTextGeometry();

    /// <summary>
    /// Adds a coordinate replacement once when paired image states share one layout field.
    /// </summary>
    /// <param name="changes">The replacements collected for the gesture.</param>
    /// <param name="field">The authored coordinate field.</param>
    /// <param name="value">The replacement source coordinate.</param>
    private static void AddPlacementChange(
        ICollection<ContentEditorArtworkPlacementChange> changes,
        ContentPackEditorField field,
        int value
    )
    {
        foreach (ContentEditorArtworkPlacementChange change in changes)
        {
            if (
                change.Field.XmlElement == field.XmlElement
                && change.Field.XmlAttributeName == field.XmlAttributeName
            )
                return;
        }
        changes.Add(new ContentEditorArtworkPlacementChange(field, value));
    }

    /// <summary>
    /// Applies a restrained alpha pulse without filling or obscuring the represented image.
    /// </summary>
    private void Update()
    {
        if (moving && resizeEdges != Vector2Int.zero && previewAspectLocked != IsAspectModifierHeld)
            PreviewMove(previewDelta);
        if (textGeometryChanged)
            SetHovered(hovered);
        if (hoverFrame?.gameObject.activeSelf != true)
            return;
        ClipHoverFrame();
        float alpha =
            IsSelected || editorSelected ? 1f : 0.88f + Mathf.Sin(Time.unscaledTime * 5f) * 0.1f;
        foreach (Image border in hoverFrame.GetComponentsInChildren<Image>())
            border.color = new Color(_accentColor.r, _accentColor.g, _accentColor.b, alpha);
    }

    /// <summary>
    /// Applies the enclosing viewport masks inside the frame's top-sorted canvas.
    /// </summary>
    private void ClipHoverFrame()
    {
        if (hoverClip == null)
            return;
        Rect visible = Clipping.FindCullAndClipWorldRect(enclosingMasks, out _);
        Rect frame = hoverClip.canvasRect;
        Vector4 padding = new(
            visible.xMin - frame.xMin,
            visible.yMin - frame.yMin,
            frame.xMax - visible.xMax,
            frame.yMax - visible.yMax
        );
        if (hoverClip.padding != padding)
            hoverClip.padding = padding;
    }

    /// <summary>
    /// Creates a four-stroke frame with no central graphic or raycast target.
    /// </summary>
    /// <param name="parent">The represented image transform.</param>
    /// <returns>The configured frame transform.</returns>
    private static RectTransform CreateHoverFrame(Transform parent)
    {
        GameObject root = new(
            "ContentEditorArtworkHoverFrame",
            typeof(RectTransform),
            typeof(Canvas)
        );
        RectTransform rect = (RectTransform)root.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = _outlineSortingOrder;
        CreateBorder("Top", rect);
        CreateBorder("Right", rect);
        CreateBorder("Bottom", rect);
        CreateBorder("Left", rect);
        return rect;
    }

    /// <summary>
    /// Creates one non-interactive border stroke beneath the hover frame.
    /// </summary>
    /// <param name="name">The border object name.</param>
    /// <param name="parent">The hover frame transform.</param>
    /// <returns>The configured stroke or grip transform.</returns>
    private static RectTransform CreateBorder(string name, Transform parent)
    {
        GameObject border = new(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        border.transform.SetParent(parent, false);
        Image image = border.GetComponent<Image>();
        image.color = _accentColor;
        image.raycastTarget = false;
        return image.rectTransform;
    }

    /// <summary>
    /// Adds small, non-interactive grip marks at the corners and midpoint of each resize edge.
    /// </summary>
    /// <param name="frame">The selected outline.</param>
    /// <returns>The overlay containing the grip marks.</returns>
    private static RectTransform CreateResizeGrips(RectTransform frame)
    {
        RectTransform grips = (RectTransform)
            new GameObject("ResizeGrips", typeof(RectTransform)).transform;
        grips.SetParent(frame, false);
        grips.anchorMin = Vector2.zero;
        grips.anchorMax = Vector2.one;
        grips.offsetMin = Vector2.zero;
        grips.offsetMax = Vector2.zero;
        Vector2[] anchors =
        {
            Vector2.zero,
            new(0.5f, 0f),
            Vector2.right,
            new(0f, 0.5f),
            new(1f, 0.5f),
            Vector2.up,
            new(0.5f, 1f),
            Vector2.one,
        };
        foreach (Vector2 anchor in anchors)
        {
            RectTransform grip = CreateBorder("Grip", grips);
            grip.anchorMin = grip.anchorMax = anchor;
            grip.anchoredPosition = Vector2.zero;
        }
        return grips;
    }

    /// <summary>
    /// Calculates the image-local anchors containing visible texture pixels within the sampled UV rectangle.
    /// </summary>
    /// <param name="image">The rendered image and sampled UV rectangle.</param>
    /// <param name="contentBounds">The texture-space visible-pixel bounds.</param>
    /// <param name="minimum">Receives the lower-left normalized image anchor.</param>
    /// <param name="maximum">Receives the upper-right normalized image anchor.</param>
    private static void CalculateFrameAnchors(
        RawImage image,
        RectInt contentBounds,
        out Vector2 minimum,
        out Vector2 maximum
    )
    {
        minimum = Vector2.zero;
        maximum = Vector2.one;
        if (
            image?.texture == null
            || image.texture.width <= 0
            || image.texture.height <= 0
            || contentBounds.width <= 0
            || contentBounds.height <= 0
            || Mathf.Approximately(image.uvRect.width, 0f)
            || Mathf.Approximately(image.uvRect.height, 0f)
        )
            return;

        Rect uv = image.uvRect;
        float contentMinimumX = (float)contentBounds.xMin / image.texture.width;
        float contentMaximumX = (float)contentBounds.xMax / image.texture.width;
        float contentMinimumY = (float)contentBounds.yMin / image.texture.height;
        float contentMaximumY = (float)contentBounds.yMax / image.texture.height;
        float localX0 = (contentMinimumX - uv.x) / uv.width;
        float localX1 = (contentMaximumX - uv.x) / uv.width;
        float localY0 = (contentMinimumY - uv.y) / uv.height;
        float localY1 = (contentMaximumY - uv.y) / uv.height;
        minimum = new Vector2(
            Mathf.Clamp01(Mathf.Min(localX0, localX1)),
            Mathf.Clamp01(Mathf.Min(localY0, localY1))
        );
        maximum = new Vector2(
            Mathf.Clamp01(Mathf.Max(localX0, localX1)),
            Mathf.Clamp01(Mathf.Max(localY0, localY1))
        );
        if (maximum.x <= minimum.x || maximum.y <= minimum.y)
        {
            minimum = Vector2.zero;
            maximum = Vector2.one;
        }
    }

    /// <summary>
    /// Sizes the four strokes in screen-consistent units just outside the visible artwork bounds.
    /// </summary>
    /// <param name="frame">The unfilled hover frame.</param>
    /// <param name="image">The represented image transform.</param>
    /// <param name="minimum">The visible artwork's lower-left normalized image anchor.</param>
    /// <param name="maximum">The visible artwork's upper-right normalized image anchor.</param>
    /// <param name="grips">The visible resize marks for a selected editable rectangle, if any.</param>
    private static void ConfigureFrameGeometry(
        RectTransform frame,
        Transform image,
        Vector2 minimum,
        Vector2 maximum,
        RectTransform grips
    )
    {
        Canvas rootCanvas = image.GetComponentInParent<Canvas>()?.rootCanvas;
        float rootScale =
            rootCanvas == null
                ? 1f
                : Mathf.Max(0.001f, Mathf.Abs(rootCanvas.transform.lossyScale.x));
        float imageScale = Mathf.Max(0.001f, Mathf.Abs(image.lossyScale.x));
        float inverseScale = rootScale / imageScale;
        float padding = grips == null ? 3f * inverseScale : 0f;
        float thickness = (grips == null ? 3f : 2f) * inverseScale;
        frame.anchorMin = minimum;
        frame.anchorMax = maximum;
        frame.offsetMin = new Vector2(-padding, -padding);
        frame.offsetMax = new Vector2(padding, padding);

        SetBorder(frame.Find("Top") as RectTransform, Vector2.up, true, thickness);
        SetBorder(frame.Find("Right") as RectTransform, Vector2.right, false, thickness);
        SetBorder(frame.Find("Bottom") as RectTransform, Vector2.zero, true, thickness);
        SetBorder(frame.Find("Left") as RectTransform, Vector2.zero, false, thickness);
        if (grips != null)
            foreach (RectTransform grip in grips)
                grip.sizeDelta = Vector2.one * (5f * inverseScale);
    }

    /// <summary>
    /// Anchors one border stroke to a horizontal or vertical frame edge.
    /// </summary>
    /// <param name="border">The border transform.</param>
    /// <param name="edge">The edge anchor.</param>
    /// <param name="horizontal">Whether the stroke spans the frame width.</param>
    /// <param name="thickness">The stroke thickness in image-local units.</param>
    private static void SetBorder(
        RectTransform border,
        Vector2 edge,
        bool horizontal,
        float thickness
    )
    {
        if (border == null)
            return;
        if (horizontal)
        {
            border.anchorMin = new Vector2(0f, edge.y);
            border.anchorMax = new Vector2(1f, edge.y);
            border.pivot = new Vector2(0.5f, edge.y);
            border.offsetMin = new Vector2(0f, -thickness * 0.5f);
            border.offsetMax = new Vector2(0f, thickness * 0.5f);
        }
        else
        {
            border.anchorMin = new Vector2(edge.x, 0f);
            border.anchorMax = new Vector2(edge.x, 1f);
            border.pivot = new Vector2(edge.x, 0.5f);
            border.offsetMin = new Vector2(-thickness * 0.5f, 0f);
            border.offsetMax = new Vector2(thickness * 0.5f, 0f);
        }
    }
}

/// <summary>
/// Routes drags from an artwork edit target to the preview that owns its placement.
/// </summary>
internal interface IContentEditorArtworkDragPreview
    : IBeginDragHandler,
        IDragHandler,
        IEndDragHandler
{
    /// <summary>
    /// Moves the selected interface element through the preview's placement history.
    /// </summary>
    /// <param name="target">The selected element.</param>
    /// <param name="delta">The source-pixel movement, with positive Y down.</param>
    /// <returns>True when the preview handles placement for this target.</returns>
    bool NudgeArtwork(ContentEditorArtworkEditTarget target, Vector2Int delta);
}
