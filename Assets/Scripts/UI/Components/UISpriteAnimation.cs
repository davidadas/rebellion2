using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Animates one UI image and temporarily swaps to an optional pressed sprite while the pointer is held.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Image))]
public sealed class UISpriteAnimation
    : MonoBehaviour,
        IPointerDownHandler,
        IPointerUpHandler,
        IPointerExitHandler
{
    private Image image;
    private Sprite[] frames = Array.Empty<Sprite>();
    private Sprite pressedSprite;
    private Sprite releasedSprite;
    private int frameIndex;
    private float elapsedSeconds;
    private float frameIntervalSeconds;
    private bool pressed;

    /// <summary>
    /// Gets whether this image currently has a multi-frame animation.
    /// </summary>
    public bool IsAnimated => frames.Length > 1;

    /// <summary>
    /// Installs an ordered animation and optional pressed-state sprite.
    /// </summary>
    /// <param name="animationFrames">The ordered animation frames, or an empty collection for a static image.</param>
    /// <param name="intervalSeconds">The time between animation frames.</param>
    /// <param name="pressedStateSprite">The optional sprite displayed while the pointer is held.</param>
    public void Configure(
        Sprite[] animationFrames,
        float intervalSeconds,
        Sprite pressedStateSprite = null
    )
    {
        if (animationFrames == null)
            throw new ArgumentNullException(nameof(animationFrames));
        if (animationFrames.Length > 1 && intervalSeconds <= 0f)
            throw new ArgumentOutOfRangeException(
                nameof(intervalSeconds),
                "An animated image requires a positive frame interval."
            );
        if (Array.Exists(animationFrames, frame => frame == null))
            throw new ArgumentException(
                "Animation frames cannot contain null.",
                nameof(animationFrames)
            );

        RestoreCurrentFrame();
        frames = animationFrames;
        frameIntervalSeconds = intervalSeconds;
        pressedSprite = pressedStateSprite;
        releasedSprite = null;
        frameIndex = 0;
        elapsedSeconds = 0f;
        pressed = false;
        if (frames.Length > 0)
            ResolveImage().sprite = frames[0];
    }

    /// <summary>
    /// Advances the active animation using time that is independent of game simulation speed.
    /// </summary>
    private void Update()
    {
        if (pressed || frames.Length < 2 || frameIntervalSeconds <= 0f)
            return;

        elapsedSeconds += Time.unscaledDeltaTime;
        while (elapsedSeconds >= frameIntervalSeconds)
        {
            elapsedSeconds -= frameIntervalSeconds;
            frameIndex = (frameIndex + 1) % frames.Length;
        }
        ResolveImage().sprite = frames[frameIndex];
    }

    /// <summary>
    /// Displays the configured pressed sprite while the primary pointer is held.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    public void OnPointerDown(PointerEventData eventData)
    {
        if (
            eventData?.button != PointerEventData.InputButton.Left
            || pressedSprite == null
            || pressed
        )
            return;

        pressed = true;
        Image target = ResolveImage();
        releasedSprite = target.sprite;
        target.sprite = pressedSprite;
    }

    /// <summary>
    /// Restores the active animation frame after the pointer is released.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData?.button == PointerEventData.InputButton.Left)
            RestoreCurrentFrame();
    }

    /// <summary>
    /// Restores the active animation frame if the pointer leaves while held.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        RestoreCurrentFrame();
    }

    /// <summary>
    /// Restores the released presentation whenever this behavior is disabled.
    /// </summary>
    private void OnDisable()
    {
        RestoreCurrentFrame();
    }

    /// <summary>
    /// Returns the image controlled by this behavior.
    /// </summary>
    /// <returns>The required image component.</returns>
    private Image ResolveImage()
    {
        if (image == null)
            image = GetComponent<Image>();
        return image;
    }

    /// <summary>
    /// Clears pressed state and restores the current animation frame when one is configured.
    /// </summary>
    private void RestoreCurrentFrame()
    {
        if (!pressed)
            return;

        pressed = false;
        if (frames.Length > 0)
            ResolveImage().sprite = frames[Mathf.Clamp(frameIndex, 0, frames.Length - 1)];
        else if (releasedSprite != null)
            ResolveImage().sprite = releasedSprite;
        releasedSprite = null;
    }
}
