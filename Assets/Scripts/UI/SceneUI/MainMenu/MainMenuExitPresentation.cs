using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Configures the main-menu Exit control from built-in or pack-provided sprite artwork.
/// </summary>
public static class MainMenuExitPresentation
{
    private const string _defaultAnimationRoot = "Application/MainMenu/UI/ui_mainmenu_exit_";
    private const string _defaultPressedSpriteAddress =
        "Application/MainMenu/UI/ui_mainmenu_exit_pressed";
    private const int _frameCount = 30;
    private const float _frameIntervalSeconds = 1f / 60f;

    /// <summary>
    /// Configures one Exit image as the default animation, a pack animation, or a static image.
    /// </summary>
    /// <param name="image">The image displayed by the Exit control.</param>
    /// <param name="contentAssets">The active content source.</param>
    /// <param name="layout">The optional pack override for the Exit control.</param>
    /// <returns>The animation component controlling the image.</returns>
    public static UISpriteAnimation Configure(
        Image image,
        IContentAssetSource contentAssets,
        MainMenuControlLayout layout
    )
    {
        if (image == null)
            throw new ArgumentNullException(nameof(image));
        if (contentAssets == null)
            throw new ArgumentNullException(nameof(contentAssets));

        bool staticOverride = !string.IsNullOrWhiteSpace(layout?.ImagePath);
        bool animationOverride = !string.IsNullOrWhiteSpace(layout?.AnimationImageRoot);
        if (staticOverride && animationOverride)
        {
            throw new InvalidOperationException(
                "The exit control cannot define both a static image and animation frames."
            );
        }

        Sprite[] frames =
            staticOverride ? Array.Empty<Sprite>()
            : animationOverride
                ? LoadFrames(
                    contentAssets,
                    index =>
                        layout.AnimationImageRoot.TrimEnd('/') + "/frame-" + index.ToString("000")
                )
            : LoadFrames(contentAssets, index => _defaultAnimationRoot + index.ToString("00"));
        string pressedAddress = layout?.PressedImagePath;
        if (string.IsNullOrWhiteSpace(pressedAddress) && !staticOverride && !animationOverride)
            pressedAddress = _defaultPressedSpriteAddress;
        Sprite pressedSprite = string.IsNullOrWhiteSpace(pressedAddress)
            ? null
            : ContentBindings.RequireSprite(contentAssets, pressedAddress);
        UISpriteAnimation animation =
            image.GetComponent<UISpriteAnimation>()
            ?? image.gameObject.AddComponent<UISpriteAnimation>();
        animation.Configure(frames, _frameIntervalSeconds, pressedSprite);
        return animation;
    }

    /// <summary>
    /// Loads one complete Exit animation using a caller-owned frame address convention.
    /// </summary>
    /// <param name="contentAssets">The active content source.</param>
    /// <param name="getAddress">Returns the content address for a one-based frame index.</param>
    /// <returns>The loaded animation frames.</returns>
    private static Sprite[] LoadFrames(
        IContentAssetSource contentAssets,
        Func<int, string> getAddress
    )
    {
        Sprite[] frames = new Sprite[_frameCount];
        for (int index = 0; index < frames.Length; index++)
        {
            string address = getAddress(index + 1);
            frames[index] =
                contentAssets.GetSprite(address)
                ?? throw new InvalidOperationException(
                    $"Required main menu animation frame is missing: {address}"
                );
        }
        return frames;
    }
}
