using System;
using System.Collections.Generic;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents one event value as text or a choice, with direct ID input for content references.
/// </summary>
public sealed class ContentEventFieldRow : MonoBehaviour
{
    [SerializeField]
    private TextMeshProUGUI label;

    [SerializeField]
    private HelpTooltipView help;

    [SerializeField]
    private TMP_Dropdown dropdown;

    [SerializeField]
    private TMP_InputField input;

    [SerializeField]
    private TMP_InputField multiline;

    [SerializeField]
    private Button mode;

    [SerializeField]
    private Button previewAudio;

    [SerializeField]
    private LayoutElement layout;

    internal XElement Owner { get; set; }

    /// <summary>
    /// Binds a field without treating the displayed value as a new edit.
    /// </summary>
    /// <param name="caption">The displayed field name.</param>
    /// <param name="value">The stored value.</param>
    /// <param name="placeholder">The omitted-value caption.</param>
    /// <param name="choices">Named stored values, if available.</param>
    /// <param name="reference">Whether an arbitrary authored ID is also accepted.</param>
    /// <param name="longText">Whether the input should support multiple lines.</param>
    /// <param name="change">Receives the next authored value.</param>
    /// <param name="playAudio">Previews the selected audio value when the field identifies a clip.</param>
    /// <param name="description">Contextual help for the field.</param>
    internal void Bind(
        string caption,
        string value,
        string placeholder,
        IReadOnlyList<ContentEventReferences.Entry> choices,
        bool reference,
        bool longText,
        Action<string> change,
        Action<string> playAudio = null,
        string description = null
    )
    {
        label.text = caption;
        TMP_InputField text = longText ? multiline : input;
        help.gameObject.SetActive(!string.IsNullOrWhiteSpace(description));
        if (help.gameObject.activeSelf)
            help.Configure(description, captionFont: label.font);
        layout.minHeight = layout.preferredHeight = longText ? 118 : 56;
        input.gameObject.SetActive(false);
        multiline.gameObject.SetActive(false);
        mode.gameObject.SetActive(reference);
        previewAudio.gameObject.SetActive(playAudio != null);
        if (reference || playAudio != null)
        {
            int inset =
                playAudio == null
                    ? 0
                    : Mathf.CeilToInt(((RectTransform)previewAudio.transform).rect.width) + 5;
            if (reference)
            {
                var modeRect = (RectTransform)mode.transform;
                int width = Mathf.CeilToInt(modeRect.rect.width);
                UILayout.SetTopRightRect(modeRect, inset, 20, width, 32);
                inset += width + 5;
            }
            SetActionInset((RectTransform)dropdown.transform, inset);
            SetActionInset((RectTransform)text.transform, inset);
        }
        bool useText = longText || choices.Count == 0;
        dropdown.gameObject.SetActive(!useText);
        text.gameObject.SetActive(useText);
        text.SetTextWithoutNotify(value ?? string.Empty);
        ((TMP_Text)text.placeholder).text = placeholder;
        text.GetComponent<TextInputHistory>()?.ClearHistory();

        List<ContentEventReferences.Entry> options = new()
        {
            new ContentEventReferences.Entry(string.Empty, placeholder),
        };
        options.AddRange(choices);
        string current = value;
        if (playAudio != null)
        {
            previewAudio.interactable = !string.IsNullOrWhiteSpace(current);
            text.onValueChanged.AddListener(edited =>
                previewAudio.interactable = !string.IsNullOrWhiteSpace(edited)
            );
            previewAudio.onClick.AddListener(() =>
            {
                string selected = text.gameObject.activeSelf ? text.text : current;
                if (!string.IsNullOrWhiteSpace(selected))
                    playAudio(selected.Trim());
            });
        }
        int index = options.FindIndex(option => option.Id == (current ?? string.Empty));
        if (index < 0)
        {
            index = options.Count;
            options.Add(new ContentEventReferences.Entry(current, current));
        }
        dropdown.ClearOptions();
        dropdown.AddOptions(options.ConvertAll(option => option.Caption));
        dropdown.SetValueWithoutNotify(index);
        dropdown.onValueChanged.AddListener(chosen =>
        {
            if (chosen < 0 || chosen >= options.Count)
                return;
            current = options[chosen].Id;
            previewAudio.interactable = !string.IsNullOrWhiteSpace(current);
            text.SetTextWithoutNotify(current ?? string.Empty);
            change(current);
        });
        text.onEndEdit.AddListener(edited =>
        {
            if (edited == current)
                return;
            current = edited;
            change(edited);
        });
        if (reference)
            mode.onClick.AddListener(() => ToggleReferenceMode(text, options, current));
    }

    /// <summary>
    /// Submits a focused text value before a keyboard or navigation command reads the draft.
    /// </summary>
    internal void CommitFocused()
    {
        TMP_InputField field = multiline.isFocused ? multiline : input;
        if (field.isFocused)
            field.onEndEdit.Invoke(field.text);
    }

    /// <summary>
    /// Focuses the visible control so the value can be corrected immediately.
    /// </summary>
    internal void Focus()
    {
        if (dropdown.gameObject.activeSelf)
        {
            dropdown.Select();
            return;
        }
        TMP_InputField field = multiline.gameObject.activeSelf ? multiline : input;
        field.Select();
        field.ActivateInputField();
    }

    /// <summary>
    /// Switches between named choices and the editable stored ID.
    /// </summary>
    /// <param name="text">The reference input.</param>
    /// <param name="options">The dropdown entries.</param>
    /// <param name="current">The value currently stored in the draft.</param>
    private void ToggleReferenceMode(
        TMP_InputField text,
        List<ContentEventReferences.Entry> options,
        string current
    )
    {
        bool showText = dropdown.gameObject.activeSelf;
        text.gameObject.SetActive(showText);
        dropdown.gameObject.SetActive(!showText);
        mode.GetComponentInChildren<TMP_Text>().text = showText ? "List" : "Edit ID";
        if (showText)
        {
            text.SetTextWithoutNotify(current);
            text.GetComponent<TextInputHistory>()?.ClearHistory();
            text.Select();
            text.ActivateInputField();
            return;
        }
        int index = options.FindIndex(option => option.Id == (current ?? string.Empty));
        if (index < 0)
        {
            index = options.Count;
            options.Add(new ContentEventReferences.Entry(current, current));
            dropdown.AddOptions(new List<string> { current });
        }
        dropdown.SetValueWithoutNotify(index);
    }

    /// <summary>
    /// Reserves room for the field's actions beside its input.
    /// </summary>
    /// <param name="control">The input or selector rectangle.</param>
    /// <param name="inset">The width occupied by the actions.</param>
    private static void SetActionInset(RectTransform control, int inset) =>
        control.offsetMax = new Vector2(-inset, control.offsetMax.y);
}
