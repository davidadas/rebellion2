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
    /// Installs a sprite-sheet animation and optional pressed-state sprite.
    /// </summary>
    /// <param name="animationSheet">The texture containing frames in row order, or null for a static image.</param>
    /// <param name="frameCount">The number of playable frames in the sheet.</param>
    /// <param name="columns">The number of frames in each sheet row.</param>
    /// <param name="intervalSeconds">The time between animation frames.</param>
    /// <param name="pressedStateSprite">The optional sprite displayed while the pointer is held.</param>
    public void Configure(
        Texture2D animationSheet,
        int frameCount,
        int columns,
        float intervalSeconds,
        Sprite pressedStateSprite = null
    )
    {
        if (animationSheet != null && frameCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(frameCount));
        if (animationSheet != null && columns <= 0)
            throw new ArgumentOutOfRangeException(nameof(columns));
        if (animationSheet != null && frameCount > 1 && intervalSeconds <= 0f)
            throw new ArgumentOutOfRangeException(
                nameof(intervalSeconds),
                "An animated image requires a positive frame interval."
            );

        RestoreCurrentFrame();
        ReleaseFrames();
        frames =
            animationSheet == null
                ? Array.Empty<Sprite>()
                : CreateFrames(animationSheet, frameCount, columns);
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
    /// Releases runtime sprites created for the current animation sheet.
    /// </summary>
    private void OnDestroy()
    {
        ReleaseFrames();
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
        else
            ResolveImage().sprite = releasedSprite;
        releasedSprite = null;
    }

    /// <summary>
    /// Checks the sheet grid and returns its frame dimensions without allocating sprites.
    /// </summary>
    /// <param name="sheet">The source sprite sheet.</param>
    /// <param name="frameCount">The number of animation frames.</param>
    /// <param name="columns">The number of frames per row.</param>
    /// <returns>The width and height of one frame in pixels.</returns>
    internal static (int Width, int Height) GetFrameSize(
        Texture2D sheet,
        int frameCount,
        int columns
    )
    {
        int rows = (frameCount - 1) / columns + 1;
        if (sheet.width % columns != 0 || sheet.height % rows != 0)
        {
            throw new ArgumentException(
                $"Animation sheet {sheet.width}x{sheet.height} cannot be divided into {columns} columns and {rows} rows."
            );
        }

        return (sheet.width / columns, sheet.height / rows);
    }

    /// <summary>
    /// Creates ordered sprite views into one evenly divided animation texture.
    /// </summary>
    /// <param name="sheet">The source sprite-sheet texture.</param>
    /// <param name="frameCount">The number of frames to create.</param>
    /// <param name="columns">The number of frames in each row.</param>
    /// <returns>The generated frames in row order from the top left.</returns>
    private static Sprite[] CreateFrames(Texture2D sheet, int frameCount, int columns)
    {
        (int frameWidth, int frameHeight) = GetFrameSize(sheet, frameCount, columns);
        var sprites = new Sprite[frameCount];
        for (int index = 0; index < frameCount; index++)
        {
            int column = index % columns;
            int row = index / columns;
            sprites[index] = Sprite.Create(
                sheet,
                new Rect(
                    column * frameWidth,
                    sheet.height - (row + 1) * frameHeight,
                    frameWidth,
                    frameHeight
                ),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect
            );
            sprites[index].name = $"{sheet.name} frame {index + 1}";
        }
        return sprites;
    }

    /// <summary>
    /// Destroys the transient sprites created from the current sheet without touching its texture.
    /// </summary>
    private void ReleaseFrames()
    {
        foreach (Sprite frame in frames)
        {
            if (frame == null)
                continue;
            if (Application.isPlaying)
                Destroy(frame);
            else
                DestroyImmediate(frame);
        }
        frames = Array.Empty<Sprite>();
    }
}
