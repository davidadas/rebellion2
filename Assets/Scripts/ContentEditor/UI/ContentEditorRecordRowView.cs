using System;
using System.IO;
using Rebellion.Game.GameEvents;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents a named catalog entry using shared selectable-list navigation.
/// </summary>
public sealed class ContentEditorRecordRowView : SelectableListRowView
{
    [SerializeField]
    private RawImage hitArea;

    [SerializeField]
    private TextMeshProUGUI caption;

    [SerializeField]
    private TextMeshProUGUI disclosure;

    [SerializeField]
    private Button disclosureButton;

    [SerializeField]
    private RectTransform thumbnailSlot;

    [SerializeField]
    private RawImage thumbnail;
    private Action<ContentEditorTreeNode> expandRequested;
    private OverflowTextTooltipTrigger overflowTooltip;
    private ContentAssets thumbnailAssets;
    private string thumbnailAddress;
    private bool smoothThumbnail;
    private float indent;
    private bool bound;
    public ContentEditorTreeNode Node { get; private set; }

    /// <summary>
    /// Keeps branch expansion separate from row selection.
    /// </summary>
    private void Awake()
    {
        BindControls();
    }

    /// <summary>
    /// Binds disclosure actions once for both authored previews and the player.
    /// </summary>
    private void BindControls()
    {
        if (bound)
            return;
        if (
            hitArea == null
            || caption == null
            || disclosure == null
            || disclosureButton == null
            || thumbnailSlot == null
            || thumbnail == null
        )
            throw new MissingReferenceException(name + " has incomplete content-row references.");
        overflowTooltip = GetComponent<OverflowTextTooltipTrigger>();
        disclosureButton.onClick.AddListener(() => expandRequested?.Invoke(Node));
        bound = true;
    }

    /// <summary>
    /// Releases references when the row leaves the list while preserving them when its page is hidden.
    /// </summary>
    private void OnDisable()
    {
        if (gameObject.activeSelf)
            return;
        Node = null;
        expandRequested = null;
        thumbnailAssets = null;
        thumbnailAddress = null;
        if (thumbnail != null)
            thumbnail.texture = null;
    }

    /// <summary>
    /// Binds a catalog entry and selection state to the row.
    /// </summary>
    /// <param name="node">The represented hierarchy node.</param>
    /// <param name="index">The source index.</param>
    /// <param name="selected">Whether this record is selected.</param>
    /// <param name="expanded">Whether the branch is expanded.</param>
    /// <param name="assets">The project's media store.</param>
    /// <param name="onExpand">The branch expansion request.</param>
    public void Render(
        ContentEditorTreeNode node,
        int index,
        bool selected,
        bool expanded,
        ContentAssets assets,
        Action<ContentEditorTreeNode> onExpand
    )
    {
        BindControls();
        Node = node;
        expandRequested = onExpand;
        caption.text = node.Caption;
        if (overflowTooltip != null)
            overflowTooltip.enabled = node.Record?.Kind != nameof(GameEvent);
        caption
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(
                node.CreationCatalog != null
                    ? ContentEditorColorRole.Accent
                    : ContentEditorColorRole.Text
            );
        indent = 10 + node.Depth * 18;
        disclosureButton.gameObject.SetActive(node.Children.Count > 0 && onExpand != null);
        ((RectTransform)disclosureButton.transform).anchoredPosition = new Vector2(indent, -3);
        disclosure.rectTransform.localRotation = Quaternion.Euler(0, 0, expanded ? -90 : 0);
        thumbnailSlot.anchoredPosition = new Vector2(indent + 22, -6);
        thumbnailSlot.sizeDelta = new Vector2(32, 24);
        hitArea
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(
                selected ? ContentEditorColorRole.Selection : ContentEditorColorRole.Transparent
            );
        ConfigureSelectableRow(index, hitArea);
        gameObject.SetActive(true);
        RefreshThumbnail(assets);
    }

    /// <summary>
    /// Updates the illustration without rebinding the row or changing selection.
    /// </summary>
    /// <param name="assets">The project's media store.</param>
    internal void RefreshThumbnail(ContentAssets assets)
    {
        string address = Node.ImageAddress;
        bool smooth = Node.Record?.Kind == "Faction";
        if (thumbnailAssets == assets && thumbnailAddress == address && smoothThumbnail == smooth)
        {
            ApplyThumbnail(thumbnail.texture);
            return;
        }
        thumbnailAssets = assets;
        thumbnailAddress = address;
        smoothThumbnail = smooth;
        ApplyThumbnail(null);
        if (assets != null && !string.IsNullOrEmpty(address))
            LoadThumbnail(assets, address, smooth);
    }

    /// <summary>
    /// Displays a rendered interface in the same image slot used for record artwork.
    /// </summary>
    /// <param name="image">The optional captured window.</param>
    internal void SetInterfaceThumbnail(Texture image)
    {
        thumbnailAssets = null;
        thumbnailAddress = null;
        thumbnailSlot.anchoredPosition = new Vector2(indent + 22, -4);
        thumbnailSlot.sizeDelta = new Vector2(44, 28);
        ApplyThumbnail(image);
    }

    /// <summary>
    /// Loads the thumbnail and applies it only while the row represents that media address.
    /// </summary>
    /// <param name="assets">The project owning the media.</param>
    /// <param name="address">The thumbnail's content address.</param>
    /// <param name="smooth">Whether the artwork uses smooth filtering.</param>
    private async void LoadThumbnail(ContentAssets assets, string address, bool smooth)
    {
        Texture2D texture;
        try
        {
            if (Application.isPlaying)
                texture = await (
                    smooth
                        ? assets.LoadSmoothTextureAsync(address)
                        : assets.LoadTextureAsync(address)
                );
            else
                texture = smooth ? assets.GetSmoothTexture(address) : assets.GetTexture(address);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            return;
        }
        if (
            this != null
            && thumbnailAssets == assets
            && thumbnailAddress == address
            && smoothThumbnail == smooth
        )
            ApplyThumbnail(texture);
    }

    /// <summary>
    /// Displays the current thumbnail with its authored proportions.
    /// </summary>
    /// <param name="texture">The thumbnail, or null until it is available.</param>
    private void ApplyThumbnail(Texture texture)
    {
        thumbnail.texture = texture;
        thumbnail.enabled = texture != null;
        if (texture != null)
            thumbnail.GetComponent<AspectRatioFitter>().aspectRatio =
                (float)texture.width / texture.height;
        float start = thumbnail.enabled ? thumbnailSlot.sizeDelta.x + 30 : 24;
        caption.rectTransform.offsetMin = new Vector2(indent + start, 0);
    }
}
