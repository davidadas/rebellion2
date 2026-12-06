using System;
using System.Collections.Generic;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One editable block in the visual event editor: a type selector and a remove control bound to a
/// single serialized trigger, conditional, or action element.
/// </summary>
public sealed class ContentEventEditorRow : MonoBehaviour
{
    [SerializeField]
    private TMP_Dropdown typeDropdown;

    [SerializeField]
    private Button removeButton;

    [SerializeField]
    private TextMeshProUGUI detail;

    private XElement _node;
    private IReadOnlyList<EventScriptBlock> _choices;
    private Action _changed;
    private Action _removed;
    private bool _binding;

    /// <summary>
    /// Connects the row's controls once on creation.
    /// </summary>
    private void Awake()
    {
        if (typeDropdown != null)
            typeDropdown.onValueChanged.AddListener(HandleTypeChanged);
        if (removeButton != null)
            removeButton.onClick.AddListener(HandleRemove);
    }

    /// <summary>
    /// Binds the row to one block element and the palette of types valid in its section.
    /// </summary>
    /// <param name="node">The serialized element the row edits.</param>
    /// <param name="choices">The blocks offered for this section, in display order.</param>
    /// <param name="changed">Raised after the row changes the event.</param>
    /// <param name="removed">Raised after the row removes its element.</param>
    internal void Bind(
        XElement node,
        IReadOnlyList<EventScriptBlock> choices,
        Action changed,
        Action removed
    )
    {
        _node = node;
        _choices = choices;
        _changed = changed;
        _removed = removed;

        _binding = true;
        typeDropdown.ClearOptions();
        List<string> labels = new List<string>(choices.Count);
        int selected = 0;
        for (int index = 0; index < choices.Count; index++)
        {
            labels.Add(choices[index].DisplayName);
            if (
                string.Equals(
                    choices[index].ElementName,
                    node.Name.LocalName,
                    StringComparison.Ordinal
                )
            )
                selected = index;
        }
        typeDropdown.AddOptions(labels);
        typeDropdown.SetValueWithoutNotify(selected);
        _binding = false;

        if (detail != null)
            detail.text = Summarize(node);
    }

    /// <summary>
    /// Replaces the element's type while keeping its position in the event.
    /// </summary>
    /// <param name="index">The selected block index.</param>
    private void HandleTypeChanged(int index)
    {
        if (_binding || _node == null || index < 0 || index >= _choices.Count)
            return;
        XElement replacement = new XElement(_choices[index].ElementName);
        _node.ReplaceWith(replacement);
        _node = replacement;
        if (detail != null)
            detail.text = Summarize(_node);
        _changed?.Invoke();
    }

    /// <summary>
    /// Removes the row's element from the event.
    /// </summary>
    private void HandleRemove()
    {
        if (_node == null)
            return;
        EventScriptAuthoring.RemoveChild(_node);
        _removed?.Invoke();
    }

    /// <summary>
    /// Produces a short, attribute-based description shown beside the type selector.
    /// </summary>
    /// <param name="node">The element to describe.</param>
    /// <returns>A compact detail string, or an empty string when there is nothing to show.</returns>
    private static string Summarize(XElement node)
    {
        List<string> parts = new List<string>();
        foreach (XAttribute attribute in node.Attributes())
            parts.Add(attribute.Value);
        return string.Join(" · ", parts);
    }
}
