using System.Collections.Generic;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents a game event as native, editable When / Only-if / Then sections so authors assemble
/// events by choosing building blocks instead of writing XML. Edits flow into the shared XML draft
/// and commit through the existing apply pipeline.
/// </summary>
public sealed class ContentEventEditorView : MonoBehaviour
{
    [SerializeField]
    private ContentEditorXmlView xml;

    [SerializeField]
    private TMP_Dropdown scheduleDropdown;

    [SerializeField]
    private RectTransform conditionsRoot;

    [SerializeField]
    private RectTransform actionsRoot;

    [SerializeField]
    private Button addConditionButton;

    [SerializeField]
    private Button addActionButton;

    [SerializeField]
    private Button applyButton;

    [SerializeField]
    private Button revertButton;

    [SerializeField]
    private ContentEventEditorRow rowTemplate;

    [SerializeField]
    private TextMeshProUGUI outline;

    private XElement _event;
    private readonly List<GameObject> _rows = new List<GameObject>();
    private bool _wired;

    /// <summary>
    /// Connects the section controls once before the first event is shown.
    /// </summary>
    private void Awake() => Wire();

    /// <summary>
    /// Connects add, apply, revert, and schedule controls exactly once.
    /// </summary>
    private void Wire()
    {
        if (_wired)
            return;
        _wired = true;
        if (addConditionButton != null)
            addConditionButton.onClick.AddListener(AddCondition);
        if (addActionButton != null)
            addActionButton.onClick.AddListener(AddAction);
        if (applyButton != null)
            applyButton.onClick.AddListener(() => xml?.ApplyDraft());
        if (revertButton != null)
            revertButton.onClick.AddListener(() => xml?.DiscardDraft());
        if (scheduleDropdown != null)
            scheduleDropdown.onValueChanged.AddListener(HandleScheduleChanged);
    }

    /// <summary>
    /// Shows the editor for one event parsed from the current draft text.
    /// </summary>
    /// <param name="eventXml">The event's serialized XML.</param>
    public void Show(string eventXml)
    {
        Wire();
        _event = ParseOrEmpty(eventXml);
        gameObject.SetActive(true);
        Render();
    }

    /// <summary>
    /// Hides the editor without changing the draft.
    /// </summary>
    public void Hide() => gameObject.SetActive(false);

    /// <summary>
    /// Parses event XML, returning an empty event element when the text cannot be read.
    /// </summary>
    /// <param name="eventXml">The event XML text.</param>
    /// <returns>The parsed element, or a new empty GameEvent element.</returns>
    private static XElement ParseOrEmpty(string eventXml)
    {
        if (!string.IsNullOrWhiteSpace(eventXml))
        {
            try
            {
                return XElement.Parse(eventXml);
            }
            catch (XmlException) { }
        }
        return new XElement("GameEvent");
    }

    /// <summary>
    /// Rebuilds the section rows, schedule selection, and outline from the current event.
    /// </summary>
    private void Render()
    {
        foreach (GameObject row in _rows)
            Destroy(row);
        _rows.Clear();

        RenderSchedule();
        RenderSection(
            conditionsRoot,
            _event.Element("Conditionals"),
            EventScriptCatalog.Conditionals
        );
        RenderSection(actionsRoot, _event.Element("Actions"), EventScriptCatalog.Actions);

        if (outline != null)
            outline.text = EventScriptOutline.Describe(_event);
    }

    /// <summary>
    /// Fills the schedule selector from the catalog and selects the event's current schedule.
    /// </summary>
    private void RenderSchedule()
    {
        if (scheduleDropdown == null)
            return;
        List<string> labels = new List<string> { "When triggered" };
        foreach (EventScriptBlock scheduleBlock in EventScriptCatalog.Schedules)
            labels.Add(scheduleBlock.DisplayName);

        XElement schedule = _event.Element("Schedule");
        string current = schedule?.Elements().FirstOrDefault()?.Name.LocalName;
        int selected = 0;
        for (int index = 0; index < EventScriptCatalog.Schedules.Count; index++)
            if (
                string.Equals(
                    EventScriptCatalog.Schedules[index].ElementName,
                    current,
                    System.StringComparison.Ordinal
                )
            )
                selected = index + 1;

        scheduleDropdown.ClearOptions();
        scheduleDropdown.AddOptions(labels);
        scheduleDropdown.SetValueWithoutNotify(selected);
    }

    /// <summary>
    /// Clones one row per child element of a section container.
    /// </summary>
    /// <param name="root">The section's row container.</param>
    /// <param name="container">The event's section element, or null when empty.</param>
    /// <param name="choices">The blocks offered for the section.</param>
    private void RenderSection(
        RectTransform root,
        XElement container,
        IReadOnlyList<EventScriptBlock> choices
    )
    {
        if (root == null || container == null)
            return;
        foreach (XElement child in container.Elements())
        {
            ContentEventEditorRow row = Instantiate(rowTemplate, root);
            row.gameObject.SetActive(true);
            _rows.Add(row.gameObject);
            row.Bind(child, choices, Commit, Commit);
        }
    }

    /// <summary>
    /// Replaces the event's schedule with the selected kind, or clears it for trigger-driven events.
    /// </summary>
    /// <param name="index">The selected schedule option.</param>
    private void HandleScheduleChanged(int index)
    {
        if (_event == null)
            return;
        _event.Element("Schedule")?.Remove();
        if (index >= 1 && index - 1 < EventScriptCatalog.Schedules.Count)
            _event.Add(
                new XElement(
                    "Schedule",
                    new XElement(EventScriptCatalog.Schedules[index - 1].ElementName)
                )
            );
        Commit();
    }

    /// <summary>
    /// Adds a starter condition the author can then refine.
    /// </summary>
    private void AddCondition() => AddBlock(EventScriptCatalog.Conditionals);

    /// <summary>
    /// Adds a starter action the author can then refine.
    /// </summary>
    private void AddAction() => AddBlock(EventScriptCatalog.Actions);

    /// <summary>
    /// Inserts the first block of a kind into the event and refreshes the view.
    /// </summary>
    /// <param name="choices">The section's blocks.</param>
    private void AddBlock(IReadOnlyList<EventScriptBlock> choices)
    {
        if (_event == null || choices.Count == 0)
            return;
        EventScriptInsertion.Insert(_event, choices[0]);
        Commit();
    }

    /// <summary>
    /// Pushes the edited event into the draft and rebuilds the rows.
    /// </summary>
    private void Commit()
    {
        xml?.SetDraftText(_event.ToString());
        Render();
    }
}
