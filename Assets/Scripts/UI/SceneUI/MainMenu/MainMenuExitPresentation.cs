using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Configures the main-menu Exit control from the mechanical lever or pack-provided artwork.
/// </summary>
public static class MainMenuExitPresentation
{
    private const string _pressedOverrideAnimationAddress =
        "Application/MainMenu/UI/ui_mainmenu_exit_animation";
    private const int _frameCount = 30;
    private const int _columns = 6;
    private const float _frameIntervalSeconds = 1f / 60f;

    /// <summary>
    /// Checks that the exit animation can be divided into the frames used by the menu.
    /// </summary>
    /// <param name="sheet">The decoded exit animation sheet.</param>
    public static void ValidateAnimationSheet(Texture2D sheet) =>
        UISpriteAnimation.GetFrameSize(sheet, _frameCount, _columns);

    /// <summary>
    /// Identifies the built-in handle when the pack supplies no replacement artwork.
    /// </summary>
    /// <param name="layout">The optional Exit control settings.</param>
    /// <returns>Whether to show the 3D lever.</returns>
    public static bool UsesLever(MainMenuControlLayout layout) =>
        string.IsNullOrWhiteSpace(layout?.ImagePath)
        && string.IsNullOrWhiteSpace(layout?.AnimationImagePath)
        && string.IsNullOrWhiteSpace(layout?.PressedImagePath);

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
        bool useLever = UsesLever(layout);
        lever.SetVisible(useLever);
        image.color = useLever ? Color.clear : Color.white;
        if (useLever)
            return null;

        Texture2D animationSheet = staticOverride
            ? null
            : ContentBindings.RequireTexture(
                contentAssets,
                animationOverride ? layout.AnimationImagePath : _pressedOverrideAnimationAddress
            );
        Sprite pressedSprite = string.IsNullOrWhiteSpace(layout.PressedImagePath)
            ? null
            : ContentBindings.RequireSprite(contentAssets, layout.PressedImagePath);
        UISpriteAnimation animation =
            image.GetComponent<UISpriteAnimation>()
            ?? image.gameObject.AddComponent<UISpriteAnimation>();
        animation.Configure(
            animationSheet,
            _frameCount,
            _columns,
            _frameIntervalSeconds,
            pressedSprite
        );
        return animation;
    }
}
