using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Binds the texture of the raw image on this object to a stable content address that is
/// resolved from installation content at runtime. The address is an authored string, so it
/// survives the player build's removal of development-content object references.
/// </summary>
[RequireComponent(typeof(RawImage))]
public sealed class ContentTextureBinding : MonoBehaviour
{
    [SerializeField]
    private string address;

    [SerializeField]
    private string windowBackgroundID;

    private RawImage cachedImage;
    private Vector2? authoredBackgroundPosition;

    /// <summary>
    /// Gets the stable content address resolved by this binding.
    /// </summary>
    public string Address => address;

    /// <summary>
    /// Gets the pack setting that can replace this background's authored address.
    /// </summary>
    public string WindowBackgroundID => windowBackgroundID;

    /// <summary>
    /// Gives this window background an independent pack override.
    /// </summary>
    /// <param name="id">The stable window background identifier.</param>
    public void SetWindowBackground(string id) => windowBackgroundID = id;

    /// <summary>
    /// Assigns the stable content address resolved when the binding is applied.
    /// </summary>
    /// <param name="contentAddress">The application- or pack-relative content address.</param>
    public void SetAddress(string contentAddress)
    {
        if (string.IsNullOrWhiteSpace(contentAddress))
            throw new ArgumentException(
                "A content texture address is required.",
                nameof(contentAddress)
            );

        address = contentAddress;
    }

    /// <summary>
    /// Resolves the bound texture from the supplied content source and applies it.
    /// </summary>
    /// <param name="contentAssets">The active content asset source.</param>
    public void Bind(IContentAssetSource contentAssets) =>
        Bind(contentAssets, (contentAssets as ContentAssets)?.PackDefinition);

    /// <summary>
    /// Applies the image using the current pack definition.
    /// </summary>
    /// <param name="contentAssets">The active content asset source.</param>
    /// <param name="pack">The working pack definition.</param>
    public void Bind(IContentAssetSource contentAssets, ContentPackDefinition pack)
    {
        if (contentAssets == null)
            throw new ArgumentNullException(nameof(contentAssets));
        if (string.IsNullOrWhiteSpace(address))
            throw new MissingReferenceException($"{name} content texture address is missing.");

        WindowBackgroundArtwork background = string.IsNullOrEmpty(windowBackgroundID)
            ? null
            : pack?.GetWindowBackground(windowBackgroundID);
        Texture2D texture = string.IsNullOrWhiteSpace(background?.ImagePath)
            ? null
            : contentAssets.GetTexture(background.ImagePath);
        RawImage image = ResolveImage();
        image.texture = texture ?? ContentBindings.RequireTexture(contentAssets, address);
        SourcePointLayout offset = background?.PositionOffset;
        if (!string.IsNullOrEmpty(windowBackgroundID))
        {
            authoredBackgroundPosition ??= image.rectTransform.anchoredPosition;
            image.rectTransform.anchoredPosition =
                authoredBackgroundPosition.Value + new Vector2(offset?.X ?? 0, -(offset?.Y ?? 0));
            UILayout.ApplyPointSize(image.rectTransform, offset);
        }
    }

    /// <summary>
    /// Resolves and caches the raw image required by this binding.
    /// </summary>
    /// <returns>The raw image on this object.</returns>
    private RawImage ResolveImage()
    {
        if (cachedImage == null)
            cachedImage = GetComponent<RawImage>();
        return cachedImage;
    }
}
