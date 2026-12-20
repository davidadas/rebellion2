using System;
using System.Collections.Generic;
using Rebellion.SceneGraph;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Renders one authored mission-participant row and reports its pointer gestures.
/// </summary>
[RequireComponent(typeof(UIPointerGestureRelay))]
public sealed class MissionParticipantRowView : MonoBehaviour
{
    [SerializeField]
    private UIPointerGestureRelay pointerGestures;

    [SerializeField]
    private RawImage backgroundImage;

    [SerializeField]
    private RawImage entityImage;

    [SerializeField]
    private RawImage statusOverlayImage;

    [SerializeField]
    private TextMeshProUGUI nameTextField;

    private RectInt entitySlotRect;
    private bool hasEntitySlotRect;

    /// <summary>
    /// Occurs when a pointer drop is received by the participant.
    /// </summary>
    internal event Action<MissionParticipantRowView, PointerEventData> Dropped;

    /// <summary>
    /// Occurs when the control is released.
    /// </summary>
    internal event Action<MissionParticipantRowView, PointerEventData> Released;

    /// <summary>
    /// Occurs when the control is pressed.
    /// </summary>
    internal event Action<MissionParticipantRowView, PointerEventData> Pressed;

    internal int Index { get; private set; }

    internal MissionParticipantRole Role { get; private set; }

    /// <summary>
    /// Verifies the row's authored references.
    /// </summary>
    private void Awake()
    {
        VerifyReferences();
        BindPointerGestures();
    }

    /// <summary>
    /// Releases the shared pointer-gesture subscriptions.
    /// </summary>
    private void OnDestroy()
    {
        UnbindPointerGestures();
    }

    /// <summary>
    /// Assigns the row's semantic role and visual index.
    /// </summary>
    /// <param name="role">The parent-defined participant role.</param>
    /// <param name="index">The zero-based visual index.</param>
    internal void SetPosition(MissionParticipantRole role, int index)
    {
        Role = role;
        Index = index;
    }

    /// <summary>
    /// Binds the shared pointer relay to the row's semantic gestures.
    /// </summary>
    private void BindPointerGestures()
    {
        pointerGestures.Dropped += HandleDropped;
        pointerGestures.Pressed += HandlePressed;
        pointerGestures.Released += HandleReleased;
    }

    /// <summary>
    /// Releases the shared pointer relay from the row's semantic gestures.
    /// </summary>
    private void UnbindPointerGestures()
    {
        if (pointerGestures == null)
            return;

        pointerGestures.Dropped -= HandleDropped;
        pointerGestures.Pressed -= HandlePressed;
        pointerGestures.Released -= HandleReleased;
    }

    /// <summary>
    /// Forwards a pointer drop with the owning mission participant row.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    private void HandleDropped(PointerEventData eventData)
    {
        Dropped?.Invoke(this, eventData);
    }

    /// <summary>
    /// Forwards one supported pointer press.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    private void HandlePressed(PointerEventData eventData)
    {
        Pressed?.Invoke(this, eventData);
    }

    /// <summary>
    /// Forwards one completed primary-button gesture with its original click count.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    private void HandleReleased(PointerEventData eventData)
    {
        Released?.Invoke(this, eventData);
    }

    /// <summary>
    /// Fits the row's name and pointer area to its containing list.
    /// </summary>
    /// <param name="width">The available viewport width.</param>
    internal void SetAvailableWidth(float width)
    {
        RectTransform root = (RectTransform)transform;
        RectInt label = UILayout.GetSourceRect(nameTextField.rectTransform);
        float rightInset = root.rect.width - label.xMax;
        root.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(1, width));
        nameTextField.rectTransform.SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal,
            Mathf.Max(1, width - label.x - rightInset)
        );
    }

    /// <summary>
    /// Applies one complete participant-row presentation snapshot.
    /// </summary>
    /// <param name="data">The immutable row snapshot.</param>
    internal void Render(MissionParticipantRowRenderData data)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        VerifyReferences();
        UILayout.SetInteractiveImageTexture(backgroundImage, data.BackgroundTexture);
        UILayout.SetCenteredImage(entityImage, data.EntityTexture, entitySlotRect);
        UILayout.SetCenteredImage(statusOverlayImage, data.StatusOverlayTexture, entitySlotRect);
        GameplayArtworkLayout.Apply(
            GameplayArtworkOrder.Resolve(data.ArtworkLayerOrder),
            entityImage.transform,
            statusOverlayImage.transform,
            null
        );
        UILayout.SetTextContent(nameTextField, data.Name, data.NameColor);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Ensures every authored row reference is assigned and caches its image slot.
    /// </summary>
    private void VerifyReferences()
    {
        if (pointerGestures == null)
            throw new MissingReferenceException($"{name}/PointerGestures is missing.");
        if (backgroundImage == null)
            throw new MissingReferenceException($"{name}/BackgroundImage is missing.");
        if (entityImage == null)
            throw new MissingReferenceException($"{name}/EntityImage is missing.");
        if (statusOverlayImage == null)
            throw new MissingReferenceException($"{name}/StatusOverlayImage is missing.");
        if (nameTextField == null)
            throw new MissingReferenceException($"{name}/NameTextField is missing.");
        if (hasEntitySlotRect)
            return;

        entitySlotRect = UILayout.GetSourceRect(entityImage.rectTransform);
        hasEntitySlotRect = true;
    }
}

/// <summary>
/// Contains immutable presentation data for one mission participant row.
/// </summary>
public sealed class MissionParticipantRowRenderData
{
    public string Name { get; }

    public Color32 NameColor { get; }

    public Texture BackgroundTexture { get; }

    public Texture EntityTexture { get; }

    public Texture StatusOverlayTexture { get; }

    public IReadOnlyList<GameplayArtworkLayer> ArtworkLayerOrder { get; }

    /// <summary>
    /// Creates one complete participant-row presentation snapshot.
    /// </summary>
    /// <param name="name">The displayed participant name.</param>
    /// <param name="nameColor">The displayed participant-name color.</param>
    /// <param name="backgroundTexture">The optional state background.</param>
    /// <param name="entityTexture">The displayed participant image.</param>
    /// <param name="statusOverlayTexture">The optional movement-state overlay.</param>
    /// <param name="artworkLayerOrder">The optional drawing order for the participant artwork.</param>
    public MissionParticipantRowRenderData(
        string name,
        Color32 nameColor,
        Texture backgroundTexture,
        Texture entityTexture,
        Texture statusOverlayTexture = null,
        IReadOnlyList<GameplayArtworkLayer> artworkLayerOrder = null
    )
    {
        Name = name ?? string.Empty;
        NameColor = nameColor;
        BackgroundTexture = backgroundTexture;
        EntityTexture = entityTexture;
        StatusOverlayTexture = statusOverlayTexture;
        ArtworkLayerOrder = artworkLayerOrder;
    }
}
