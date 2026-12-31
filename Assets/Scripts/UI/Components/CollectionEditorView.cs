using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Provides consistent selection, addition, and removal for a named collection.
/// </summary>
public sealed class CollectionEditorView : MonoBehaviour
{
    [SerializeField]
    private TMP_Text heading;

    [SerializeField]
    private HelpTooltipView help;

    [SerializeField]
    private TMP_Dropdown entries;

    [SerializeField]
    private Button add;

    [SerializeField]
    private Button remove;
    private bool bound;
    public event Action<int> Selected;
    public event Action AddRequested;
    public event Action RemoveRequested;
    public bool HasOpenChoice => entries.IsExpanded;

    /// <summary>
    /// Connects authored controls once.
    /// </summary>
    private void Awake() => Bind();

    /// <summary>
    /// Verifies reusable collection controls before presentation.
    /// </summary>
    private void Bind()
    {
        if (bound)
            return;
        if (heading == null || entries == null || add == null || remove == null)
            throw new MissingReferenceException(name + " has incomplete collection references.");
        entries.onValueChanged.AddListener(Select);
        add.onClick.AddListener(RequestAdd);
        remove.onClick.AddListener(RequestRemove);
        bound = true;
    }

    /// <summary>
    /// Releases control listeners.
    /// </summary>
    private void OnDestroy()
    {
        if (!bound)
            return;
        entries.onValueChanged.RemoveListener(Select);
        add.onClick.RemoveListener(RequestAdd);
        remove.onClick.RemoveListener(RequestRemove);
    }

    /// <summary>
    /// Displays one collection with complete-width controls on separate rows.
    /// </summary>
    /// <param name="title">The collection's purpose.</param>
    /// <param name="names">The entry captions.</param>
    /// <param name="selected">The selected entry index, or minus one to prompt for a choice.</param>
    /// <param name="addCaption">The creation action, or null for a selection-only control.</param>
    /// <param name="compact">Whether to use the compact arrangement.</param>
    /// <param name="emptyCaption">The text displayed when the collection has no entries.</param>
    /// <param name="removeCaption">The optional label for the removal action.</param>
    /// <param name="helpText">Optional guidance for the collection picker.</param>
    /// <param name="canAdd">Whether the creation action is currently available.</param>
    public void Render(
        string title,
        IReadOnlyList<string> names,
        int selected,
        string addCaption,
        bool compact = false,
        string emptyCaption = "No entries",
        string removeCaption = null,
        string helpText = null,
        bool canAdd = true
    )
    {
        Bind();
        heading.text = title;
        add.gameObject.SetActive(addCaption != null);
        add.interactable = canAdd;
        remove.gameObject.SetActive(addCaption != null);
        TMP_Text addLabel = add.GetComponentInChildren<TMP_Text>(true);
        TMP_Text removeLabel = remove.GetComponentInChildren<TMP_Text>(true);
        addLabel.text = addCaption ?? string.Empty;
        removeLabel.text = removeCaption ?? (compact ? "Remove" : "Delete entry");
        entries.ClearOptions();
        entries.AddOptions(names.Count == 0 ? new List<string> { emptyCaption } : names.ToList());
        SetSelectionWithoutNotify(names.Count == 0 ? 0 : selected);
        entries.interactable = names.Count > 0;
        remove.interactable = names.Count > 0 && selected >= 0;
        const int padding = 4;
        const int gap = 8;
        const int controlHeight = 34;
        var root = (RectTransform)transform;
        int width = Mathf.Max(1, Mathf.FloorToInt(root.rect.width) - 2 * padding);
        bool hasHelp = !string.IsNullOrWhiteSpace(helpText);
        int helpWidth = hasHelp
            ? Mathf.RoundToInt(((RectTransform)help.transform).rect.width) + 4
            : 0;
        int labelWidth = Mathf.CeilToInt(heading.GetPreferredValues().x) + 2 + helpWidth;
        bool inline = compact && addCaption == null && width - labelWidth - gap >= 144;
        int headingWidth = Mathf.Max(1, (inline ? labelWidth : width) - helpWidth);
        int labelHeight = inline
            ? controlHeight
            : Mathf.Max(
                24,
                Mathf.CeilToInt(
                    heading.GetPreferredValues(title, headingWidth, float.PositiveInfinity).y
                ) + 2
            );
        int inputLeft = inline ? labelWidth + gap : 0;
        int inputTop = inline ? 0 : labelHeight + 4;
        UILayout.SetSourceRect(heading.rectTransform, padding, 0, headingWidth, labelHeight);
        help.Configure(helpText, captionFont: heading.font);
        help.gameObject.SetActive(hasHelp);
        if (hasHelp)
            help.PositionBeside(heading, padding);
        UILayout.SetSourceRect(
            (RectTransform)entries.transform,
            padding + inputLeft,
            inputTop,
            width - inputLeft,
            controlHeight
        );
        int height = inputTop + controlHeight;
        if (addCaption != null)
        {
            int leftWidth = (width - gap) / 2;
            int minimumWidth =
                Mathf.CeilToInt(
                    Mathf.Max(addLabel.GetPreferredValues().x, removeLabel.GetPreferredValues().x)
                ) + 20;
            bool stack = leftWidth < minimumWidth;
            int top = height + gap;
            UILayout.SetSourceRect(
                (RectTransform)add.transform,
                padding,
                top,
                stack ? width : leftWidth,
                controlHeight
            );
            UILayout.SetSourceRect(
                (RectTransform)remove.transform,
                stack ? padding : padding + leftWidth + gap,
                stack ? top + controlHeight + gap : top,
                stack ? width : width - leftWidth - gap,
                controlHeight
            );
            height = top + controlHeight + (stack ? controlHeight + gap : 0);
        }
        root.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Shows the accepted selection without submitting another request.
    /// </summary>
    /// <param name="index">The accepted entry index.</param>
    public void SetSelectionWithoutNotify(int index)
    {
        entries.SetValueWithoutNotify(index);
        entries.RefreshShownValue();
    }

    /// <summary>
    /// Publishes a selection intent.
    /// </summary>
    /// <param name="index">The selected entry.</param>
    private void Select(int index) => Selected?.Invoke(index);

    /// <summary>
    /// Publishes a collection creation intent.
    /// </summary>
    private void RequestAdd() => AddRequested?.Invoke();

    /// <summary>
    /// Publishes a collection removal intent.
    /// </summary>
    private void RequestRemove() => RemoveRequested?.Invoke();

    /// <summary>
    /// Releases the previous collection binding before this pooled control is reused.
    /// </summary>
    public void Clear()
    {
        Selected = null;
        AddRequested = null;
        RemoveRequested = null;
        gameObject.SetActive(false);
    }
}
