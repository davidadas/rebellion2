using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Configures the main-menu Exit control from the mechanical lever or pack-provided artwork.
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
    /// Resolves the Exit lever artwork used by the game and content editor.
    /// </summary>
    /// <param name="layout">The optional artwork override.</param>
    /// <returns>The effective animation sheet and pressed image addresses.</returns>
    public static (string Animation, string Pressed) GetArtworkAddresses(
        MainMenuControlLayout layout
    )
    {
        bool staticOverride = !string.IsNullOrWhiteSpace(layout?.ImagePath);
        bool animationOverride = !string.IsNullOrWhiteSpace(layout?.AnimationImagePath);
        string animation =
            staticOverride ? null
            : animationOverride ? layout.AnimationImagePath
            : _defaultAnimationAddress;
        string pressed = layout?.PressedImagePath;
        if (string.IsNullOrWhiteSpace(pressed) && !staticOverride && !animationOverride)
            pressed = _defaultPressedSpriteAddress;
        return (animation, pressed);
    }

    /// <summary>
    /// Selects the mounted lever, a pack animation, or a static Exit image.
    /// </summary>
    /// <param name="image">The image displayed by the Exit control.</param>
    /// <param name="contentAssets">The active content source.</param>
    /// <param name="layout">The optional pack override for the Exit control.</param>
    /// <returns>The sprite animation when using image artwork, otherwise null.</returns>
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

        MainMenuLever lever = image.GetComponent<MainMenuLever>();
        bool useLever =
            !staticOverride
            && !animationOverride
            && string.IsNullOrWhiteSpace(layout?.PressedImagePath);
        lever.SetVisible(useLever);
        image.color = useLever ? Color.clear : Color.white;
        if (useLever)
            return null;

        (string animationAddress, string pressedAddress) = GetArtworkAddresses(layout);
        Texture2D animationSheet =
            animationAddress == null
                ? null
                : ContentBindings.RequireTexture(contentAssets, animationAddress);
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
