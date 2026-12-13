using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Displays an installed part in the ship's component list.
/// </summary>
public sealed class ContentEditorComponentRowView : SelectableListRowView
{
    [SerializeField]
    private RawImage hitArea;

    [SerializeField]
    private TMP_Text caption;

    /// <summary>
    /// Binds the component name and selection state to a recycled row.
    /// </summary>
    /// <param name="label">The component name to display.</param>
    /// <param name="index">The index in the filtered component list.</param>
    /// <param name="selected">Whether this is the active component.</param>
    internal void Render(string label, int index, bool selected)
    {
        caption.text = label;
        hitArea
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(selected ? ContentEditorColorRole.Selection : ContentEditorColorRole.Input);
        ConfigureSelectableRow(index, hitArea);
        gameObject.SetActive(true);
    }
}
