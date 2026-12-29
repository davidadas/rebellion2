using System;
using System.Collections.Generic;
using Rebellion.SceneGraph;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Renders one authored fleet-list row and emits local pointer gestures.
/// </summary>
[RequireComponent(typeof(UIPointerGestureRelay))]
public sealed class FleetListRowView : MonoBehaviour, IStrategyStatusDoubleClickTarget
{
    [SerializeField]
    private RawImage hitAreaImage;

    [SerializeField]
    private FleetTreeConnectorView treeConnectorView;

    [SerializeField]
    private RawImage iconImage;

    [SerializeField]
    private RawImage enrouteOverlayImage;

    [SerializeField]
    private RawImage damagedOverlayImage;

    [SerializeField]
    private RawImage disabledHyperdriveBadgeImage;

    [SerializeField]
    private RawImage starfighterBadgeImage;

    [SerializeField]
    private RawImage troopBadgeImage;

    [SerializeField]
    private RawImage personnelBadgeImage;

    [SerializeField]
    private TextMeshProUGUI nameTextField;

    [SerializeField]
    private RawImage selectionImage;

    private UIPointerGestureRelay pointerGestures;
    private readonly Dictionary<RectTransform, Vector2> artworkPositions = new();

    /// <summary>
    /// Occurs when the control is double-clicked.
    /// </summary>
    public event Action<FleetListRowView, PointerEventData> DoubleClicked;

    /// <summary>
    /// Occurs when a pointer drop is received by the control.
    /// </summary>
    public event Action<FleetListRowView, PointerEventData> Dropped;

    /// <summary>
    /// Occurs when the control is pressed.
    /// </summary>
    public event Action<FleetListRowView, PointerEventData> Pressed;

    /// <summary>
    /// Occurs when the control is released.
    /// </summary>
    public event Action<FleetListRowView, PointerEventData> Released;

    public int Index { get; private set; }

    public int FleetIndex { get; private set; }

    public bool IsCapitalShip { get; private set; }

    internal TextMeshProUGUI NameTextField => nameTextField;

    /// <summary>
    /// Fits the row's label and pointer area to its configured list viewport.
    /// </summary>
    /// <param name="width">The available source width.</param>
    internal void SetAvailableWidth(float width)
    {
        RectTransform root = (RectTransform)transform;
        RectInt label = UILayout.GetSourceRect(nameTextField.rectTransform);
        float inset = root.rect.width - label.xMax;
        root.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(1, width));
        nameTextField.rectTransform.SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal,
            Mathf.Max(1, width - label.x - inset)
        );
        hitAreaImage.rectTransform.SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal,
            Mathf.Max(1, width)
        );
    }

    /// <summary>
    /// Verifies the complete authored row hierarchy.
    /// </summary>
    private void Awake()
    {
        VerifyReferences();
        pointerGestures = GetComponent<UIPointerGestureRelay>();
        pointerGestures.DoubleClicked += HandleDoubleClicked;
        pointerGestures.Dropped += HandleDropped;
        pointerGestures.Pressed += HandlePressed;
        pointerGestures.Released += HandleReleased;
    }

    /// <summary>
    /// Releases subscriptions from shared pointer gestures.
    /// </summary>
    private void OnDestroy()
    {
        if (pointerGestures == null)
            return;

        pointerGestures.DoubleClicked -= HandleDoubleClicked;
        pointerGestures.Dropped -= HandleDropped;
        pointerGestures.Pressed -= HandlePressed;
        pointerGestures.Released -= HandleReleased;
    }

    /// <summary>
    /// Applies one complete row presentation.
    /// </summary>
    /// <param name="data">The immutable row snapshot.</param>
    /// <param name="layout">The same artwork positions used by each fleet-list row.</param>
    public void Render(FleetListRowRenderData data, FleetWindowLayout layout = null)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        VerifyReferences();
        FleetIndex = data.FleetIndex >= 0 ? data.FleetIndex : Index;
        IsCapitalShip = data.IsCapitalShip;
        treeConnectorView.Render(
            data.ShowTreeBranch,
            data.TreeHasHorizontalBranch,
            data.TreeContinuesAbove,
            data.TreeContinuesBelow
        );
        UILayout.SetImageTexture(selectionImage, data.SelectionTexture);
        UILayout.SetImageTexture(iconImage, data.IconTexture);
        UILayout.ApplyImageOffset(iconImage, layout?.ListIconOffset, artworkPositions);
        RectInt iconRect = UILayout.GetSourceRect(iconImage.rectTransform);
        RenderStatusImage(
            enrouteOverlayImage,
            data.EnrouteOverlayTexture,
            iconRect,
            layout?.ListEnrouteOverlayOffset
        );
        RenderStatusImage(
            damagedOverlayImage,
            data.DamagedOverlayTexture,
            iconRect,
            layout?.ListDamagedOverlayOffset
        );
        GameplayArtworkLayout.Apply(
            GameplayArtworkOrder.Resolve(data.ArtworkLayerOrder, GameplayArtworkOrder.ShipDefault),
            iconImage.transform,
            enrouteOverlayImage.transform,
            damagedOverlayImage.transform
        );
        UILayout.SetImageTexture(disabledHyperdriveBadgeImage, data.DisabledHyperdriveBadgeTexture);
        UILayout.SetImageTexture(starfighterBadgeImage, data.StarfighterBadgeTexture);
        UILayout.SetImageTexture(troopBadgeImage, data.TroopBadgeTexture);
        UILayout.SetImageTexture(personnelBadgeImage, data.PersonnelBadgeTexture);
        UILayout.ApplyImageOffset(selectionImage, layout?.ListSelectionOffset, artworkPositions);
        UILayout.ApplyImageOffset(
            starfighterBadgeImage,
            layout?.ListStarfighterBadgeOffset,
            artworkPositions
        );
        UILayout.ApplyImageOffset(troopBadgeImage, layout?.ListTroopBadgeOffset, artworkPositions);
        UILayout.ApplyImageOffset(
            personnelBadgeImage,
            layout?.ListPersonnelBadgeOffset,
            artworkPositions
        );
        UILayout.SetTextContent(nameTextField, data.Name);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Draws a status image from the icon's origin at its authored size within the icon frame.
    /// </summary>
    /// <param name="image">The status image to update.</param>
    /// <param name="texture">The visible status texture, or null.</param>
    /// <param name="iconRect">The fleet icon's authored frame.</param>
    /// <param name="offset">The displacement of the status artwork from its icon.</param>
    private static void RenderStatusImage(
        RawImage image,
        Texture texture,
        RectInt iconRect,
        SourcePointLayout offset
    )
    {
        Vector2Int size = UILayout.GetFittedImageSize(texture, iconRect);
        UILayout.SetImage(
            image,
            texture,
            iconRect.x + (offset?.X ?? 0),
            iconRect.y + (offset?.Y ?? 0),
            offset?.Width is > 0 ? offset.Width.Value : size.x,
            offset?.Height is > 0 ? offset.Height.Value : size.y
        );
    }

    /// <summary>
    /// Assigns this reusable row's visual index.
    /// </summary>
    /// <param name="index">The row index.</param>
    public void SetIndex(int index)
    {
        Index = index;
    }

    /// <summary>
    /// Forwards a normalized double-click gesture.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    private void HandleDoubleClicked(PointerEventData eventData)
    {
        DoubleClicked?.Invoke(this, eventData);
    }

    /// <summary>
    /// Forwards a normalized drop gesture.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    private void HandleDropped(PointerEventData eventData)
    {
        Dropped?.Invoke(this, eventData);
    }

    /// <summary>
    /// Forwards a normalized press gesture.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePressed(PointerEventData eventData)
    {
        Pressed?.Invoke(this, eventData);
    }

    /// <summary>
    /// Forwards a normalized release gesture.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    private void HandleReleased(PointerEventData eventData)
    {
        Released?.Invoke(this, eventData);
    }

    /// <summary>
    /// Reports whether a pointer event originated within this fleet row.
    /// </summary>
    /// <param name="eventData">The pointer event to inspect.</param>
    /// <returns>True when the pressed raycast target belongs to this row.</returns>
    internal bool ContainsDragSource(PointerEventData eventData)
    {
        if (eventData == null)
            return false;

        GameObject target =
            eventData.pointerPressRaycast.gameObject ?? eventData.pointerCurrentRaycast.gameObject;
        return ContainsRaycastTarget(target);
    }

    /// <summary>
    /// Reports whether one raycast target belongs to this row hierarchy.
    /// </summary>
    /// <param name="target">The raycast target.</param>
    /// <returns>True when the target belongs to this row.</returns>
    internal bool ContainsRaycastTarget(GameObject target)
    {
        return target && target.transform.IsChildOf(transform);
    }

    /// <summary>
    /// Returns the current fleet icon used for a drag preview.
    /// </summary>
    /// <param name="texture">Receives the rendered fleet icon.</param>
    /// <param name="sourceTransform">Receives the icon bounds.</param>
    /// <returns>True when the row currently has a drawable fleet icon.</returns>
    internal bool TryGetDragImage(out Texture texture, out RectTransform sourceTransform)
    {
        VerifyReferences();
        texture = iconImage.texture;
        sourceTransform = iconImage.rectTransform;
        return texture != null && iconImage.gameObject.activeInHierarchy;
    }

    /// <summary>
    /// Verifies every serialized row reference required at runtime.
    /// </summary>
    private void VerifyReferences()
    {
        if (hitAreaImage == null)
            throw new MissingReferenceException($"{name}/HitAreaImage is missing.");
        if (treeConnectorView == null)
            throw new MissingReferenceException($"{name}/TreeConnectorView is missing.");
        if (iconImage == null)
            throw new MissingReferenceException($"{name}/IconImage is missing.");
        if (enrouteOverlayImage == null)
            throw new MissingReferenceException($"{name}/EnrouteOverlayImage is missing.");
        if (damagedOverlayImage == null)
            throw new MissingReferenceException($"{name}/DamagedOverlayImage is missing.");
        if (disabledHyperdriveBadgeImage == null)
            throw new MissingReferenceException($"{name}/DisabledHyperdriveBadgeImage is missing.");
        if (starfighterBadgeImage == null)
            throw new MissingReferenceException($"{name}/StarfighterBadgeImage is missing.");
        if (troopBadgeImage == null)
            throw new MissingReferenceException($"{name}/TroopBadgeImage is missing.");
        if (personnelBadgeImage == null)
            throw new MissingReferenceException($"{name}/PersonnelBadgeImage is missing.");
        if (nameTextField == null)
            throw new MissingReferenceException($"{name}/NameTextField is missing.");
        if (selectionImage == null)
            throw new MissingReferenceException($"{name}/SelectionImage is missing.");

        hitAreaImage.enabled = true;
        hitAreaImage.raycastTarget = true;
        hitAreaImage.canvasRenderer.cullTransparentMesh = false;
    }
}
