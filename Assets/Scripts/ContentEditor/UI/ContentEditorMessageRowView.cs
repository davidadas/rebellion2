using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents one starting message with its resolved faction background and category.
/// </summary>
public sealed class ContentEditorMessageRowView : SelectableListRowView
{
    [SerializeField]
    private RawImage hitArea;

    [SerializeField]
    private RawImage thumbnail;

    [SerializeField]
    private TMP_Text emptyImage;

    [SerializeField]
    private TMP_Text title;

    [SerializeField]
    private TMP_Text category;

    internal XElement Message { get; private set; }

    /// <summary>
    /// Displays the message without changing its authored content.
    /// </summary>
    /// <param name="message">The starting-message element.</param>
    /// <param name="index">Its position in the visible list.</param>
    /// <param name="selected">Whether it is open in the editor.</param>
    /// <param name="background">The effective message background, when available.</param>
    internal void Render(XElement message, int index, bool selected, Texture2D background)
    {
        Message = message;
        title.text = string.IsNullOrWhiteSpace(message.Element("Title")?.Value)
            ? "Untitled message"
            : message.Element("Title").Value;
        category.text = ContentPackEditorField.FormatName(
            message.Element("Type")?.Value ?? "Message"
        );
        thumbnail.texture = background;
        thumbnail.enabled = background != null;
        emptyImage.gameObject.SetActive(background == null);
        if (background != null)
            thumbnail.GetComponent<AspectRatioFitter>().aspectRatio =
                (float)background.width / background.height;
        hitArea
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(selected ? ContentEditorColorRole.Selection : ContentEditorColorRole.Panel);
        ConfigureSelectableRow(index, hitArea);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Releases source references when the pooled row is hidden.
    /// </summary>
    private void OnDisable()
    {
        if (gameObject.activeSelf)
            return;
        Message = null;
        thumbnail.texture = null;
    }
}
