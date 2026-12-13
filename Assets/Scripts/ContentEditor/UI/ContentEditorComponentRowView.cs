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
