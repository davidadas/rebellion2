using TMPro;
using UnityEngine;

/// <summary>
/// Tracks the authored caption on a generated game control across language changes.
/// </summary>
[DisallowMultipleComponent]
public sealed class LocalizedLabel : MonoBehaviour
{
    [SerializeField]
    private TMP_Text _label;

    [SerializeField]
    private string _source;
    private string _rendered;

    /// <summary>
    /// Records the initial caption while building the prefab.
    /// </summary>
    /// <param name="label">The non-editable caption to translate.</param>
    public void Bind(TMP_Text label)
    {
        _label = label;
        _source = label.text;
    }

    /// <summary>
    /// Refreshes the caption when its panel becomes visible.
    /// </summary>
    private void OnEnable()
    {
        GameText.Changed += Refresh;
        Refresh();
    }

    /// <summary>
    /// Stops listening while the panel is hidden.
    /// </summary>
    private void OnDisable()
    {
        GameText.Changed -= Refresh;
    }

    /// <summary>
    /// Preserves dynamic text supplied by the control's presenter.
    /// </summary>
    private void Refresh()
    {
        if (_label == null || (_label.text != _source && _label.text != _rendered))
            return;
        _rendered = GameText.Label(_source);
        _label.text = _rendered;
    }
}
