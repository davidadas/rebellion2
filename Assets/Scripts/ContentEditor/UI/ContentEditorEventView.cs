using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents an event as an activation, conditions and ordered actions.
/// </summary>
public sealed class ContentEditorEventView : MonoBehaviour
{
    [SerializeField]
    private ScrollAreaLayout scroll;

    [SerializeField]
    private TMP_Text labelTemplate;

    [SerializeField]
    private TMP_InputField inputTemplate;

    [SerializeField]
    private Button buttonTemplate;

    [SerializeField]
    private Button choiceTemplate;

    [SerializeField]
    private TMP_Text feedback;

    [SerializeField]
    private Button apply;

    [SerializeField]
    private Button discard;

    [SerializeField]
    private Button play;

    private readonly HashSet<XElement> expanded = new();
    private readonly HashSet<XElement> expandedOptions = new();
    private ContentEditorEventDraft draft;
    private ContentPackEditorRecord record;
    private RectTransform content;
    private RectTransform activationColumn;
    private RectTransform actionColumn;
    private RectTransform settingsColumn;
    private XmlSchemaElement definition;
    private string schemaRoot;
    private IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> references;
    private SelectionDialogView picker;
    private ActionDialogView confirmation;
    private bool eventSettings;
    private bool resizePending;
    private bool bound;

    internal event Action ApplyRequested;
    internal event Action DiscardRequested;
    internal event Action<Button> PlayRequested;

    internal bool HasDraft => draft?.HasChanges == true;
    internal string Text => draft?.Root.ToString();
    internal string InputError => draft?.GetInputError();

    /// <summary>
    /// Connects footer actions and reflows content after the pane changes size.
    /// </summary>
    private void Awake() => BindControls();

    /// <summary>
    /// Connects the authored controls before their first render.
    /// </summary>
    private void BindControls()
    {
        if (bound)
            return;
        apply.onClick.AddListener(() => ApplyRequested?.Invoke());
        discard.onClick.AddListener(() => DiscardRequested?.Invoke());
        play.onClick.AddListener(() => PlayRequested?.Invoke(play));
        scroll.WidthChanged += QueueReflow;
        bound = true;
    }

    /// <summary>
    /// Takes a fresh draft of the current event and resolves the compatible schema and pickers.
    /// </summary>
    /// <param name="project">The current project used to read display names and its schema path.</param>
    /// <param name="value">The selected definition.</param>
    /// <param name="selectionDialog">The shared searchable picker.</param>
    /// <param name="confirmationDialog">The shared confirmation dialog.</param>
    internal void Show(
        ContentPackEditorProject project,
        ContentPackEditorRecord value,
        SelectionDialogView selectionDialog,
        ActionDialogView confirmationDialog
    )
    {
        BindControls();
        gameObject.SetActive(true);
        if (record == value && draft != null)
            return;
        Clear();
        record = value;
        picker = selectionDialog;
        confirmation = confirmationDialog;
        try
        {
            if (definition == null || schemaRoot != project.ContentRootPath)
            {
                definition = ContentEditorEventDraft.ReadDefinition(project.ContentRootPath);
                schemaRoot = project.ContentRootPath;
            }
        }
        catch (Exception error)
            when (error is IOException or InvalidDataException or XmlException or XmlSchemaException
            )
        {
            SetFeedback("Could not open the visual editor. " + error.Message);
            return;
        }
        references = ContentEditorEventPresentation.GetReferences(project, value);
        ResetDraft();
    }

    /// <summary>
    /// Releases the selected event and its rendered draft.
    /// </summary>
    internal void Clear()
    {
        record = null;
        draft = null;
        references = null;
        RemoveContent();
        SetFeedback(null);
    }

    /// <summary>
    /// Restores the current event's authored configuration after a discard.
    /// </summary>
    internal void ResetDraft()
    {
        if (record == null || definition == null)
            return;
        draft = new ContentEditorEventDraft(record.Element);
        expanded.Clear();
        expandedOptions.Clear();
        eventSettings = false;
        foreach (string section in new[] { "Schedule", "Triggers", "Actions" })
            if (draft.Root.Element(section)?.Elements().Take(2).ToArray() is { Length: 1 } entries)
                expanded.Add(entries[0]);
        Render(resetScroll: true);
    }

    /// <summary>
    /// Reports a rejected draft while keeping its fields available for correction.
    /// </summary>
    /// <param name="error">The validation message, if present.</param>
    internal void SetFeedback(string error)
    {
        feedback.text = error ?? (HasDraft ? "Unapplied changes" : string.Empty);
        feedback
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(error == null ? ContentEditorColorRole.Muted : ContentEditorColorRole.Error);
        apply.interactable = discard.interactable = HasDraft;
        play.interactable = draft != null;
    }

    /// <summary>
    /// Queues a layout update outside the canvas resize callback.
    /// </summary>
    private void QueueReflow() => resizePending = true;

    /// <summary>
    /// Updates the scroll bounds after the resized viewport has settled.
    /// </summary>
    private void LateUpdate()
    {
        if (resizePending && content != null)
            Reflow(false);
    }

    /// <summary>
    /// Renders the event's authoring sequence from the current detached draft.
    /// </summary>
    /// <param name="resetScroll">Whether to return to the top of the sequence.</param>
    private void Render(bool resetScroll = false)
    {
        RemoveContent();
        content = new GameObject(
            "Event steps",
            typeof(RectTransform)
        ).GetComponent<RectTransform>();
        content.SetParent(scroll.ScrollArea.ContentRoot, false);
        content.anchorMin = content.pivot = Vector2.up;
        content.anchorMax = Vector2.one;
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;

        activationColumn = Stack(content, "Activation and conditions", 12, 0);
        actionColumn = Stack(content, "Actions", 12, 0);
        settingsColumn = Stack(content, "Event settings", 8, 0);
        RectTransform timing = Section(activationColumn, "When", null);
        RenderActivation(timing);
        RectTransform conditions = Section(
            activationColumn,
            "Only if",
            "All conditions must pass."
        );
        RenderGroup(conditions, "Conditionals", "Add condition");
        RectTransform actions = Section(actionColumn, "Then", "Actions run in order.");
        RenderGroup(actions, "Actions", "Add action");

        Button settings = Command(
            settingsColumn,
            "EventSettings",
            eventSettings ? "Hide event settings" : "Event settings",
            () =>
            {
                eventSettings = !eventSettings;
                Render();
            }
        );
        settings.GetComponent<LayoutElement>().preferredHeight = 32;
        if (eventSettings)
            RenderSettings(Section(settingsColumn, "Event settings", null));
        SetFeedback(null);
        Reflow(resetScroll);
    }

    /// <summary>
    /// Keeps actions beside timing on wide panes and stacks both on narrow panes.
    /// </summary>
    /// <param name="resetScroll">Whether to return to the first card.</param>
    private void Reflow(bool resetScroll)
    {
        resizePending = false;
        int width = Mathf.Max(1, Mathf.RoundToInt(scroll.ViewportWidth) - 10);
        const int inset = 5;
        const int gap = 12;
        bool sideBySide = width >= 760;
        int activationWidth = sideBySide
            ? Mathf.Clamp(Mathf.RoundToInt(width * 0.34f), 298, 390)
            : width;
        int activationHeight = LayoutColumn(activationColumn, inset, inset, activationWidth);
        int actionTop = sideBySide ? inset : inset + activationHeight + gap;
        int actionLeft = sideBySide ? inset + activationWidth + gap : inset;
        int actionWidth = sideBySide ? width - activationWidth - gap : width;
        int actionHeight = LayoutColumn(actionColumn, actionLeft, actionTop, actionWidth);
        int settingsTop = sideBySide
            ? inset + activationHeight + gap
            : actionTop + actionHeight + gap;
        int settingsHeight = LayoutColumn(settingsColumn, inset, settingsTop, activationWidth);
        int height = Mathf.Max(actionTop + actionHeight, settingsTop + settingsHeight) + inset;
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        scroll.SetContentHeight(height, resetScroll);
    }

    /// <summary>
    /// Places an event column and measures its content without replacing its controls.
    /// </summary>
    /// <param name="column">The column to lay out.</param>
    /// <param name="left">Its left edge in the scroll content.</param>
    /// <param name="top">Its top edge in the scroll content.</param>
    /// <param name="width">Its width in source units.</param>
    /// <returns>The height required by its current cards.</returns>
    private static int LayoutColumn(RectTransform column, int left, int top, int width)
    {
        UILayout.SetSourceRect(column, left, top, width, 0);
        LayoutRebuilder.ForceRebuildLayoutImmediate(column);
        int height = Mathf.CeilToInt(LayoutUtility.GetPreferredHeight(column));
        column.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        return height;
    }

    /// <summary>
    /// Removes the old controls before displaying a different structure.
    /// </summary>
    private void RemoveContent()
    {
        if (content == null)
            return;
        content.gameObject.SetActive(false);
        if (Application.isPlaying)
            Destroy(content.gameObject);
        else
            DestroyImmediate(content.gameObject);
        content = null;
    }

    /// <summary>
    /// Presents the active schedule or result triggers with an explicit replacement command.
    /// </summary>
    /// <param name="parent">The activation section.</param>
    private void RenderActivation(RectTransform parent)
    {
        XElement schedule = draft.Root.Element("Schedule");
        XElement triggers = draft.Root.Element("Triggers");
        XElement scope = draft.Root.Element("ForEach");
        if (schedule != null)
            RenderChildren(
                parent,
                schedule,
                ContentEditorEventDraft.FindChild(definition, "Schedule"),
                false
            );
        if (triggers != null)
        {
            XmlSchemaElement type = ContentEditorEventDraft.FindChild(definition, "Triggers");
            RenderChildren(parent, triggers, type, triggers.Elements().Skip(1).Any());
            AddBlockPicker(parent, triggers, type, "Add another trigger");
        }
        Command(
            parent,
            "ChooseActivation",
            "Change when it runs",
            () =>
            {
                Dictionary<string, string> choices = new(StringComparer.Ordinal);
                foreach (
                    XmlSchemaElement option in ContentEditorEventDraft.GetChoices(
                        null,
                        ContentEditorEventDraft.FindChild(definition, "Schedule")
                    )
                )
                    if (scope == null || option.Name is "Every" or "RandomInterval")
                        choices.Add(
                            option.Name,
                            ContentEditorEventPresentation.Caption(option.Name)
                        );
                if (scope == null && triggers == null)
                    foreach (
                        XmlSchemaElement option in ContentEditorEventDraft.GetChoices(
                            null,
                            ContentEditorEventDraft.FindChild(definition, "Triggers")
                        )
                    )
                        choices.Add(
                            option.Name,
                            ContentEditorEventPresentation.Caption(option.Name)
                        );
                picker.ShowSingle(
                    "When should this event run?",
                    choices,
                    null,
                    selected =>
                    {
                        if (
                            selected == null
                            || selected == schedule?.Elements().FirstOrDefault()?.Name.LocalName
                        )
                            return;
                        bool scheduled =
                            ContentEditorEventDraft.FindChild(
                                ContentEditorEventDraft.FindChild(definition, "Schedule"),
                                selected
                            ) != null;
                        void Replace()
                        {
                            expanded.Add(draft.SetActivation(selected, scheduled));
                            Render();
                        }
                        if (triggers != null || schedule?.Descendants("Until").Any() == true)
                            confirmation.Show(
                                "Replace the current activation and its settings?",
                                "Replace activation",
                                Replace
                            );
                        else
                            Replace();
                    }
                );
            }
        );
        ShowOptionalBlock(parent, "ForEach", canAdd: false);
        ShowOptionalBlock(parent, "Bindings", canAdd: false);
        if ((string)draft.Root.Attribute("MaximumActivations") is string limit)
            Label(parent, "Activation limit · " + limit, 14, ContentEditorColorRole.Muted);
    }

    /// <summary>
    /// Displays event identity, classification, and the optional activation limit.
    /// </summary>
    /// <param name="parent">The settings section.</param>
    private void RenderSettings(RectTransform parent)
    {
        AddText(
            parent,
            "Event ID",
            draft.Root.Element("InstanceID")?.Value,
            value =>
            {
                ContentEditorEventDraft.SetChildText(draft.Root, definition, "InstanceID", value);
                SetFeedback(null);
            }
        );
        foreach (XmlSchemaAttribute attribute in ContentEditorEventDraft.GetAttributes(definition))
            RenderAttribute(parent, draft.Root, attribute);
        if (
            draft.Root.Element("ForEach") == null
            && draft.Root.Element("Schedule")?.Elements().FirstOrDefault()?.Name.LocalName
                is "Every"
                    or "RandomInterval"
        )
            ShowOptionalBlock(parent, "ForEach", canAdd: true);
        if (draft.Root.Element("Bindings") == null)
            ShowOptionalBlock(parent, "Bindings", canAdd: true);
    }

    /// <summary>
    /// Shows a top-level scope or binding block and its explicit add action.
    /// </summary>
    /// <param name="parent">The activation section.</param>
    /// <param name="name">The authored block name.</param>
    /// <param name="canAdd">Whether the active source permits this block.</param>
    private void ShowOptionalBlock(RectTransform parent, string name, bool canAdd)
    {
        XElement element = draft.Root.Element(name);
        if (element != null)
            RenderBlock(
                parent,
                element,
                ContentEditorEventDraft.FindChild(definition, name),
                true,
                false
            );
        else if (canAdd)
            Command(
                parent,
                "Add" + name,
                "Add " + ContentEditorEventPresentation.Caption(name).ToLowerInvariant(),
                () =>
                {
                    expanded.Add(ContentEditorEventDraft.AddChild(draft.Root, definition, name));
                    Render();
                }
            );
    }

    /// <summary>
    /// Displays the event's flat list of conditions or authored actions.
    /// </summary>
    /// <param name="parent">The corresponding authoring section.</param>
    /// <param name="name">The group's authored name.</param>
    /// <param name="caption">The add command caption.</param>
    private void RenderGroup(RectTransform parent, string name, string caption)
    {
        XElement group = draft.Root.Element(name);
        XmlSchemaElement type = ContentEditorEventDraft.FindChild(definition, name);
        if (group != null)
            RenderChildren(parent, group, type, true);
        void Add(string selected)
        {
            group ??= ContentEditorEventDraft.AddChild(draft.Root, definition, name);
            expanded.Add(ContentEditorEventDraft.AddChild(group, type, selected));
            Render();
        }
        if (
            name == "Actions"
            && group?.HasElements != true
            && ContentEditorEventDraft.FindChild(type, "SendMessage") != null
        )
            Command(parent, "AddMessage", "Send a message", () => Add("SendMessage"));
        ShowBlockPicker(parent, ContentEditorEventDraft.GetChoices(group, type), caption, Add);
    }

    /// <summary>
    /// Renders a container's children in authored order.
    /// </summary>
    /// <param name="parent">The card or section holding the blocks.</param>
    /// <param name="group">The authored container.</param>
    /// <param name="type">The containing schema declaration.</param>
    /// <param name="canRemove">Whether child blocks can be removed from the container.</param>
    /// <param name="skip">Optional fields already presented by a dedicated control.</param>
    private void RenderChildren(
        RectTransform parent,
        XElement group,
        XmlSchemaElement type,
        bool canRemove,
        Func<string, bool> skip = null
    )
    {
        bool ordered = type?.ElementSchemaType.QualifiedName.Name == "ActionsType";
        foreach (XElement element in group.Elements())
        {
            string name = element.Name.LocalName;
            if (skip?.Invoke(name) == true)
                continue;
            RenderBlock(
                parent,
                element,
                ContentEditorEventDraft.FindChild(type, name),
                canRemove,
                ordered
            );
        }
    }

    /// <summary>
    /// Presents one editable card, retaining unrecognized content with its neighbors.
    /// </summary>
    /// <param name="parent">The container where the card appears.</param>
    /// <param name="element">The authored block.</param>
    /// <param name="type">Its installed schema declaration, if available.</param>
    /// <param name="canRemove">Whether the card has a remove command.</param>
    /// <param name="ordered">Whether order controls should appear for this action.</param>
    private void RenderBlock(
        RectTransform parent,
        XElement element,
        XmlSchemaElement type,
        bool canRemove,
        bool ordered
    )
    {
        string caption = ContentEditorEventPresentation.Caption(element.Name.LocalName);
        if (type == null)
        {
            Label(parent, caption + " · Edit in XML", 14, ContentEditorColorRole.Muted);
            return;
        }

        RectTransform card = Stack(parent, element.Name.LocalName, 8, 10);
        Tint(card.gameObject.AddComponent<Image>(), ContentEditorColorRole.Input);
        RectTransform header = Row(card, "Block header");
        bool isExpanded = expanded.Contains(element);
        string summary = !isExpanded ? (string)element.Element("Subject") : null;
        string title = string.IsNullOrWhiteSpace(summary) ? caption : caption + " · " + summary;
        Button disclosure = Command(
            header,
            "EditBlock",
            (isExpanded ? "-  " : "+  ") + title,
            () =>
            {
                if (!expanded.Add(element))
                    expanded.Remove(element);
                Render();
            }
        );
        disclosure.GetComponent<LayoutElement>().flexibleWidth = 1;
        disclosure.GetComponentInChildren<TMP_Text>().alignment = TextAlignmentOptions.MidlineLeft;
        if (ordered && element.ElementsBeforeSelf().Any())
            Command(header, "MoveEarlier", "Up", () => Move(element, true), 46);
        if (ordered && element.ElementsAfterSelf().Any())
            Command(header, "MoveLater", "Down", () => Move(element, false), 56);
        if (canRemove)
            Command(
                header,
                "RemoveBlock",
                "Remove",
                () =>
                    confirmation.Show(
                        "Remove " + caption.ToLowerInvariant() + " from this event?",
                        "Remove",
                        () =>
                        {
                            ContentEditorEventDraft.Remove(element);
                            Render();
                        }
                    ),
                78
            );
        if (!isExpanded)
            return;
        if (type.ElementSchemaType is XmlSchemaSimpleType)
        {
            string name = element.Name.LocalName;
            string block = element.Parent.Name.LocalName;
            RenderValue(
                card,
                ContentEditorEventPresentation.FieldCaption(block, name),
                element.Value,
                type.ElementSchemaType,
                ContentEditorEventPresentation.ChoicesFor(references, block, name),
                value =>
                {
                    ContentEditorEventDraft.SetText(element, value);
                    SetFeedback(null);
                }
            );
            return;
        }
        if (element.Name == "SendMessage")
        {
            RenderMessage(card, element, type);
            return;
        }
        foreach (XmlSchemaAttribute attribute in ContentEditorEventDraft.GetAttributes(type))
            RenderAttribute(card, element, attribute);
        RenderChildren(card, element, type, true);
        AddBlockPicker(card, element, type, "Add to " + caption.ToLowerInvariant());
    }

    /// <summary>
    /// Places the recipient and message copy first and keeps additional message options available.
    /// </summary>
    /// <param name="parent">The message card.</param>
    /// <param name="element">The authored message action.</param>
    /// <param name="type">The installed message declaration.</param>
    private void RenderMessage(RectTransform parent, XElement element, XmlSchemaElement type)
    {
        bool IsMainField(XmlSchemaAttribute field) =>
            field.Name == "RecipientFactionInstanceID"
            || field.Name == "RecipientFactionBinding" && element.Attribute(field.Name) != null;
        XmlSchemaAttribute[] attributes = ContentEditorEventDraft.GetAttributes(type).ToArray();
        foreach (
            XmlSchemaAttribute attribute in attributes
                .Where(IsMainField)
                .OrderBy(field => field.Name == "RecipientFactionInstanceID" ? 0 : 1)
        )
            RenderAttribute(parent, element, attribute);

        RectTransform preview = Stack(parent, "Message text preview", 5, 12);
        Tint(preview.gameObject.AddComponent<Image>(), ContentEditorColorRole.Panel);
        Label(preview, "Message text preview", 13, ContentEditorColorRole.Muted);
        TMP_Text previewSubject = Label(
            preview,
            (string)element.Element("Subject"),
            18,
            ContentEditorColorRole.Accent
        );
        TMP_Text previewBody = Label(
            preview,
            (string)element.Element("Body"),
            15,
            ContentEditorColorRole.Text,
            62
        );
        previewBody.textWrappingMode = TextWrappingModes.Normal;
        previewBody.alignment = TextAlignmentOptions.TopLeft;
        AddText(
            parent,
            "Subject",
            (string)element.Element("Subject"),
            value =>
            {
                ContentEditorEventDraft.SetChildText(element, type, "Subject", value);
                previewSubject.text = value;
                SetFeedback(null);
            }
        );
        AddText(
            parent,
            "Message",
            (string)element.Element("Body"),
            value =>
            {
                ContentEditorEventDraft.SetChildText(element, type, "Body", value);
                previewBody.text = value;
                SetFeedback(null);
            },
            multiline: true
        );
        preview.SetAsLastSibling();

        bool more = expandedOptions.Contains(element);
        Command(
            parent,
            "MessageOptions",
            more ? "Hide media and delivery options" : "Media and delivery options",
            () =>
            {
                if (!expandedOptions.Add(element))
                    expandedOptions.Remove(element);
                Render();
            }
        );
        if (!more)
            return;
        foreach (XmlSchemaAttribute attribute in attributes.Where(field => !IsMainField(field)))
            RenderAttribute(parent, element, attribute);
        RenderChildren(parent, element, type, true, name => name is "Subject" or "Body");
        ShowBlockPicker(
            parent,
            ContentEditorEventDraft
                .GetChoices(element, type)
                .Where(option => option.Name is not ("Subject" or "Body")),
            "Add media or message sections",
            selected =>
            {
                expanded.Add(ContentEditorEventDraft.AddChild(element, type, selected));
                Render();
            }
        );
    }

    /// <summary>
    /// Moves an action and refreshes its visible position.
    /// </summary>
    /// <param name="element">The action to move.</param>
    /// <param name="before">Whether to move it earlier.</param>
    private void Move(XElement element, bool before)
    {
        ContentEditorEventDraft.MoveAction(element, before);
        Render();
    }

    /// <summary>
    /// Offers additional schema blocks for a container.
    /// </summary>
    /// <param name="parent">The place for the add command.</param>
    /// <param name="element">The draft container.</param>
    /// <param name="type">The container's schema declaration.</param>
    /// <param name="caption">The command caption.</param>
    private void AddBlockPicker(
        RectTransform parent,
        XElement element,
        XmlSchemaElement type,
        string caption
    ) =>
        ShowBlockPicker(
            parent,
            ContentEditorEventDraft.GetChoices(element, type),
            caption,
            name =>
            {
                expanded.Add(ContentEditorEventDraft.AddChild(element, type, name));
                Render();
            }
        );

    /// <summary>
    /// Opens a searchable menu of permitted blocks, or adds the only option directly.
    /// </summary>
    /// <param name="parent">The command's container.</param>
    /// <param name="options">The installed choices.</param>
    /// <param name="caption">The command caption.</param>
    /// <param name="add">Adds the selected block to the draft.</param>
    private void ShowBlockPicker(
        RectTransform parent,
        IEnumerable<XmlSchemaElement> options,
        string caption,
        Action<string> add
    )
    {
        Dictionary<string, string> choices = options
            .GroupBy(option => option.Name, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => ContentEditorEventPresentation.Caption(group.Key),
                StringComparer.Ordinal
            );
        if (choices.Count == 0)
            return;
        if (choices.Count == 1)
        {
            var option = choices.Single();
            Command(
                parent,
                "AddBlock",
                "Add " + option.Value.ToLowerInvariant(),
                () => add(option.Key)
            );
        }
        else
            Command(
                parent,
                "AddBlock",
                caption,
                () =>
                    picker.ShowSingle(
                        caption,
                        choices,
                        null,
                        selected =>
                        {
                            if (selected != null)
                                add(selected);
                        }
                    )
            );
    }

    /// <summary>
    /// Renders a typed attribute with its current value and any named reference choices.
    /// </summary>
    /// <param name="parent">The card that owns the field.</param>
    /// <param name="element">The draft block.</param>
    /// <param name="attribute">The schema field.</param>
    private void RenderAttribute(
        RectTransform parent,
        XElement element,
        XmlSchemaAttribute attribute
    )
    {
        string name = attribute.Name;
        string block = element.Name.LocalName;
        string caption = ContentEditorEventPresentation.FieldCaption(block, name);
        RenderValue(
            parent,
            caption,
            (string)element.Attribute(name) ?? string.Empty,
            attribute.AttributeSchemaType,
            ContentEditorEventPresentation.ChoicesFor(references, block, name),
            value =>
            {
                ContentEditorEventDraft.SetAttribute(element, name, value);
                SetFeedback(null);
            },
            attribute.DefaultValue,
            attribute.Use == XmlSchemaUse.Required
                || name == "RecipientFactionInstanceID"
                    && element.Attribute("RecipientFactionBinding") == null
        );
    }

    /// <summary>
    /// Selects a value control from the schema type and known project references.
    /// </summary>
    /// <param name="parent">The card holding the field.</param>
    /// <param name="caption">The user-facing field name.</param>
    /// <param name="value">The current authored value.</param>
    /// <param name="type">The schema value type.</param>
    /// <param name="named">The current pack's named choices, if available.</param>
    /// <param name="change">Updates the draft value.</param>
    /// <param name="defaultValue">The schema's displayable default, if specified.</param>
    /// <param name="required">Whether the schema requires this attribute.</param>
    private void RenderValue(
        RectTransform parent,
        string caption,
        string value,
        XmlSchemaType type,
        IReadOnlyDictionary<string, string> named,
        Action<string> change,
        string defaultValue = null,
        bool required = false
    )
    {
        string[] values = ContentEditorEventDraft.GetValues(type).ToArray();
        if (type.TypeCode == XmlTypeCode.Boolean)
            values = new[] { "true", "false" };
        if (values.Length > 0)
        {
            Dictionary<string, string> choices = values.ToDictionary(
                key => key,
                key => ContentEditorEventPresentation.Caption(key),
                StringComparer.Ordinal
            );
            Choice(parent, caption, value, choices, change, defaultValue, required);
            return;
        }
        if (named?.Count > 0)
        {
            Choice(
                parent,
                caption,
                value,
                named,
                change,
                defaultValue,
                required,
                allowCustom: true
            );
            return;
        }
        AddText(
            parent,
            caption,
            value,
            change,
            hint: defaultValue ?? (required ? "Required" : null)
        );
    }

    /// <summary>
    /// Presents a readable picked value and keeps manually authored references available.
    /// </summary>
    /// <param name="parent">The card holding the field.</param>
    /// <param name="caption">The field name.</param>
    /// <param name="value">The current authored value.</param>
    /// <param name="choices">Available keys and captions.</param>
    /// <param name="change">Applies a selected value to the draft.</param>
    /// <param name="defaultValue">The value implied by omission, when documented.</param>
    /// <param name="required">Whether a value must be chosen.</param>
    /// <param name="allowCustom">Whether to accept IDs that are only known at runtime.</param>
    private void Choice(
        RectTransform parent,
        string caption,
        string value,
        IReadOnlyDictionary<string, string> choices,
        Action<string> change,
        string defaultValue,
        bool required,
        bool allowCustom = false
    )
    {
        Label(parent, caption, 14, ContentEditorColorRole.Text);
        RectTransform row = Row(parent, "Choose " + caption);
        Button button = null;
        TMP_InputField custom = null;
        string DisplayValue() =>
            choices.TryGetValue(value, out string label) ? label
            : value.Length > 0 ? value
            : defaultValue != null
                ? ContentEditorEventPresentation.Caption(defaultValue) + " (default)"
            : required ? "Choose a value"
            : "Unspecified";
        void SetValue(string selected)
        {
            value = selected ?? string.Empty;
            change(value);
            button.GetComponentInChildren<TMP_Text>().text = DisplayValue();
            custom?.SetTextWithoutNotify(value);
        }
        button = Command(
            row,
            "ChooseValue",
            DisplayValue(),
            () => picker.ShowSingle(caption, choices, value, SetValue),
            template: choiceTemplate
        );
        button.GetComponent<LayoutElement>().flexibleWidth = 1;
        button.GetComponentInChildren<TMP_Text>().alignment = TextAlignmentOptions.MidlineLeft;
        if (allowCustom)
            Command(
                row,
                "EnterID",
                "Enter ID",
                () =>
                {
                    if (custom != null)
                        return;
                    custom = AddText(
                        parent,
                        caption + " ID",
                        value,
                        typed =>
                        {
                            value = typed;
                            change(value);
                            button.GetComponentInChildren<TMP_Text>().text = DisplayValue();
                        }
                    );
                    custom.transform.parent.SetSiblingIndex(row.GetSiblingIndex() + 1);
                    custom.Select();
                    custom.ActivateInputField();
                    Reflow(false);
                },
                82
            );
    }

    /// <summary>
    /// Creates a standard editor text control with an optional multiline area.
    /// </summary>
    /// <param name="parent">The field's container.</param>
    /// <param name="caption">The visible field label.</param>
    /// <param name="value">The currently authored text.</param>
    /// <param name="change">Receives changed draft text.</param>
    /// <param name="multiline">Whether to allow line breaks in the value.</param>
    /// <param name="hint">The visible placeholder when the field has no value.</param>
    /// <returns>The editable text control.</returns>
    private TMP_InputField AddText(
        RectTransform parent,
        string caption,
        string value,
        Action<string> change,
        bool multiline = false,
        string hint = null
    )
    {
        RectTransform field = Stack(parent, caption, 4, 0);
        Label(field, caption, 14, ContentEditorColorRole.Text);
        TMP_InputField input = Instantiate(inputTemplate, field);
        input.name = caption;
        input.gameObject.AddComponent<LayoutElement>().preferredHeight = multiline ? 100 : 34;
        input.lineType = multiline
            ? TMP_InputField.LineType.MultiLineNewline
            : TMP_InputField.LineType.SingleLine;
        if (multiline)
        {
            input.textComponent.alignment = TextAlignmentOptions.TopLeft;
            input.textComponent.textWrappingMode = TextWrappingModes.Normal;
        }
        ((TMP_Text)input.placeholder).text = hint ?? string.Empty;
        input.SetTextWithoutNotify(value ?? string.Empty);
        input.onValueChanged.AddListener(text => change(text));
        input.gameObject.SetActive(true);
        return input;
    }

    /// <summary>
    /// Adds a tinted workspace section with a short description of its role.
    /// </summary>
    /// <param name="parent">The column holding the section.</param>
    /// <param name="heading">The section's visible title.</param>
    /// <param name="description">Optional authoring guidance.</param>
    /// <returns>The section's content stack.</returns>
    private RectTransform Section(RectTransform parent, string heading, string description)
    {
        RectTransform section = Stack(parent, heading, 8, 14);
        Tint(section.gameObject.AddComponent<Image>(), ContentEditorColorRole.Panel);
        Label(section, heading, 22, ContentEditorColorRole.Accent, 30).fontStyle = FontStyles.Bold;
        if (description != null)
            Label(section, description, 14, ContentEditorColorRole.Muted);
        return section;
    }

    /// <summary>
    /// Creates a label matching the rest of the content editor.
    /// </summary>
    /// <param name="parent">The owning stack.</param>
    /// <param name="caption">The text to display.</param>
    /// <param name="size">The font size.</param>
    /// <param name="role">The editor palette role.</param>
    /// <param name="height">The label's layout height.</param>
    /// <returns>The new label.</returns>
    private TMP_Text Label(
        RectTransform parent,
        string caption,
        int size,
        ContentEditorColorRole role,
        int height = 22
    )
    {
        TMP_Text label = Instantiate(labelTemplate, parent);
        label.text = caption ?? string.Empty;
        label.fontSize = size;
        label.GetComponent<ContentEditorColorBinding>().SetRole(role);
        label.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
        label.gameObject.SetActive(true);
        return label;
    }

    /// <summary>
    /// Creates a command using the shared editor button template.
    /// </summary>
    /// <param name="parent">The command's container.</param>
    /// <param name="name">The control name.</param>
    /// <param name="caption">The user-facing caption.</param>
    /// <param name="action">The click callback.</param>
    /// <param name="width">An optional fixed width inside a command row.</param>
    /// <param name="template">An optional field-style button template.</param>
    /// <returns>The command button.</returns>
    private Button Command(
        RectTransform parent,
        string name,
        string caption,
        Action action,
        int width = -1,
        Button template = null
    )
    {
        Button button = Instantiate(template ?? buttonTemplate, parent);
        button.name = name;
        TMP_Text text = button.GetComponentInChildren<TMP_Text>(true);
        text.text = caption;
        if (width < 0)
            text.alignment = TextAlignmentOptions.MidlineLeft;
        LayoutElement layout = button.gameObject.AddComponent<LayoutElement>();
        layout.preferredWidth = width;
        layout.preferredHeight = 34;
        button.onClick.AddListener(() => action());
        button.gameObject.SetActive(true);
        return button;
    }

    /// <summary>
    /// Creates a vertical layout for an event section, card or field.
    /// </summary>
    /// <param name="parent">The owning transform.</param>
    /// <param name="name">The layout name.</param>
    /// <param name="spacing">Spacing between rows.</param>
    /// <param name="padding">Padding around the stack.</param>
    /// <returns>The layout transform.</returns>
    private static RectTransform Stack(Transform parent, string name, int spacing, int padding)
    {
        GameObject container = new(name, typeof(RectTransform), typeof(VerticalLayoutGroup));
        RectTransform rect = (RectTransform)container.transform;
        rect.SetParent(parent, false);
        VerticalLayoutGroup layout = container.GetComponent<VerticalLayoutGroup>();
        layout.spacing = spacing;
        layout.padding = new RectOffset(padding, padding, padding, padding);
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        return rect;
    }

    /// <summary>
    /// Places compact card commands next to their primary field.
    /// </summary>
    /// <param name="parent">The owning stack.</param>
    /// <param name="name">The layout name.</param>
    /// <returns>The horizontal row.</returns>
    private static RectTransform Row(Transform parent, string name)
    {
        GameObject container = new(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
        RectTransform rect = (RectTransform)container.transform;
        rect.SetParent(parent, false);
        HorizontalLayoutGroup layout = container.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 6;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        return rect;
    }

    /// <summary>
    /// Gives a card a background in the current editor palette.
    /// </summary>
    /// <param name="image">The card's background.</param>
    /// <param name="role">The palette role.</param>
    private static void Tint(Image image, ContentEditorColorRole role)
    {
        image.raycastTarget = false;
        image.gameObject.AddComponent<ContentEditorColorBinding>().Bind(image, role);
    }
}
