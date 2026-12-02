using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Configures the main-menu Exit control from built-in or pack-provided sprite artwork.
/// </summary>
public static class MainMenuExitPresentation
{
    private const string _defaultAnimationAddress =
        "Application/MainMenu/UI/ui_mainmenu_exit_animation";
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
        bool animationOverride = !string.IsNullOrWhiteSpace(layout?.AnimationImagePath);
        if (staticOverride && animationOverride)
        {
            throw new InvalidOperationException(
                "The exit control cannot define both a static image and an animation image."
            );
        }

        Texture2D animationSheet = staticOverride
            ? null
            : ContentBindings.RequireTexture(
                contentAssets,
                animationOverride ? layout.AnimationImagePath : _defaultAnimationAddress
            );
        string pressedAddress = layout?.PressedImagePath;
        if (string.IsNullOrWhiteSpace(pressedAddress) && !staticOverride && !animationOverride)
            pressedAddress = _defaultPressedSpriteAddress;
        Sprite pressedSprite = string.IsNullOrWhiteSpace(pressedAddress)
            ? null
            : ContentBindings.RequireSprite(contentAssets, pressedAddress);
        UISpriteAnimation animation =
            image.GetComponent<UISpriteAnimation>()
            ?? image.gameObject.AddComponent<UISpriteAnimation>();
        animation.Configure(animationSheet, _frameCount, 6, _frameIntervalSeconds, pressedSprite);
        return animation;
    }
}
