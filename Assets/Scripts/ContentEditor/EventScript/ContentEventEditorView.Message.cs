using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class ContentEventEditorView
{
    private const int _messageEditorLeft = 12;
    private const int _messageEditorRight = 8;
    private const int _messageRemoveWidth = 76;
    private readonly Dictionary<XElement, bool> messageExpansion = new();

    /// <summary>
    /// Reads the binding that takes precedence over a fixed recipient.
    /// </summary>
    /// <param name="message">The authored message.</param>
    /// <returns>The receiving faction's binding when one is configured.</returns>
    private static string MessageRecipientBinding(XElement message)
    {
        string binding = (string)message.Attribute("RecipientFactionBinding");
        return string.IsNullOrWhiteSpace(binding) ? null : binding;
    }

    /// <summary>
    /// Shows message text, conditional paragraphs, and media in the same inspector.
    /// </summary>
    /// <param name="message">The selected message action.</param>
    private void RenderMessageInspector(XElement message)
    {
        RectTransform content = inspectorScroll.ScrollArea.ContentRoot;
        string recipientField =
            MessageRecipientBinding(message) == null
                ? "RecipientFactionInstanceID"
                : "RecipientFactionBinding";
        RenderFields(
            message,
            false,
            include: field => IsPrimaryMessageField(field, recipientField)
        );
        EventScriptSlot[] slots = draft.Slots(message).ToArray();
        foreach (EventScriptSlot slot in slots.Where(slot => slot.Name == "BodySections"))
            RenderMessageSlot(message, slot, content, 0);
        Row(inspectorScroll, "Artwork and sound", string.Empty, 30, section: true);
        foreach (EventScriptSlot slot in slots.Where(slot => slot.Name != "BodySections"))
            RenderMessageSlot(message, slot, content, 0);

        if (
            !draft.ScalarFields(message).Any(field => !IsPrimaryMessageField(field, recipientField))
        )
            return;
        Row(
            inspectorScroll,
            MessageDisclosure(message) + "More options",
            string.Empty,
            34,
            () => ToggleMessageEntry(message)
        );
        if (MessageEntryExpanded(message))
            RenderFields(
                message,
                false,
                CreateMessageColumn(content),
                include: field => !IsPrimaryMessageField(field, recipientField)
            );
    }

    /// <summary>
    /// Identifies the values needed when composing the text of a message.
    /// </summary>
    /// <param name="field">A message field declaration.</param>
    /// <param name="recipientField">The recipient source determining who receives this message.</param>
    /// <returns>Whether the field belongs above the paragraph and artwork controls.</returns>
    private static bool IsPrimaryMessageField(EventScriptField field, string recipientField) =>
        field.Name is "Subject" or "Body" || field.Name == recipientField;

    /// <summary>
    /// Presents a message detail or a collection of paragraphs and conditions.
    /// </summary>
    /// <param name="owner">The element containing the detail.</param>
    /// <param name="slot">The allowed schema entries.</param>
    /// <param name="content">The column containing the controls.</param>
    /// <param name="inset">The width reserved by enclosing columns.</param>
    private void RenderMessageSlot(
        XElement owner,
        EventScriptSlot slot,
        RectTransform content,
        int inset
    )
    {
        XElement[] entries = SlotEntries(owner, slot);
        if (!slot.Repeats && !slot.IsChoice && slot.Container == null && entries.Length == 1)
        {
            RenderMessageEntry(entries[0], content, inset);
            return;
        }

        string caption = slot.Name switch
        {
            "BodySections" => "Conditional text",
            "Conditionals" when owner.Name == "Section" => "Show when",
            _ => EventScriptNaming.Section(owner.Name.LocalName, slot.Name),
        };
        XElement parent = slot.Parent(owner);
        bool hasChoice = slot.Options.Any(field => EventScriptSlot.HasEntry(parent, field));
        bool canAdd =
            slot.Repeats || slot.Options.Any(field => !EventScriptSlot.HasEntry(parent, field));
        string command = slot.IsChoice
            ? hasChoice
                ? "Change"
                : "Choose"
            : slot.Name == "BodySections"
                ? "Add paragraph"
                : (slot.Container?.Type.Name ?? draft.TypeOf(owner)?.Name)
                    is "ConditionalsType"
                        or "ConditionalGroupType"
                    ? "Add condition"
                    : "Add";

        Row(
            inspectorScroll,
            caption,
            string.Empty,
            36,
            first: canAdd
                ? (
                    command,
                    () =>
                    {
                        if (slot.Options.Count == 1)
                            InsertBlock(owner, slot, slot.Options[0]);
                        else
                            OpenChoices(owner, slot, caption);
                    }
                )
                : default,
            section: true,
            content: content,
            guidance: slot.Name switch
            {
                "BodySections" =>
                    "Add a paragraph, then choose when it appears. For example, add a capture report only if an officer is captured. Matching paragraphs appear in order after the message.",
                "Conditionals" when owner.Name == "Section" => entries.Length == 0
                    ? "This paragraph always appears. Add a condition to limit when it appears."
                    : "This paragraph appears when all the conditions below are true.",
                _ => null,
            }
        );

        if (slot.Repeats && entries.Length > 1)
            RenderOrderRows(entries, content, inset);
        else
            foreach (XElement entry in entries)
                RenderMessageEntry(entry, content, inset);
    }

    /// <summary>
    /// Shows one detail row and its fields when the row is expanded.
    /// </summary>
    /// <param name="node">The authored setting or paragraph.</param>
    /// <param name="content">The column containing the row.</param>
    /// <param name="inset">The width reserved by enclosing columns.</param>
    private void RenderMessageEntry(XElement node, RectTransform content, int inset)
    {
        string summary = MessageItemSummary(node);
        bool expanded = MessageEntryExpanded(node);
        Row(
            inspectorScroll,
            MessageItemCaption(node),
            summary,
            summary.Length == 0 ? 34 : 42,
            () => ToggleMessageEntry(node),
            first: expanded ? ("Remove", () => RemoveMessageEntry(node)) : default,
            content: content
        );
        if (expanded)
            BuildMessageEntryEditor(content, node, inset);
    }

    /// <summary>
    /// Builds the fields inside one expanded setting, paragraph, or condition.
    /// </summary>
    /// <param name="parent">The row or column containing the fields.</param>
    /// <param name="node">The authored entry.</param>
    /// <param name="inset">The width reserved before adding this column.</param>
    /// <returns>The column containing the fields.</returns>
    private RectTransform BuildMessageEntryEditor(Transform parent, XElement node, int inset)
    {
        RectTransform content = CreateMessageColumn(parent);
        if (draft.TypeOf(node)?.Datatype != null)
        {
            AddTextNodeField(node, content);
            return content;
        }

        EventScriptSlot[] slots = draft.Slots(node).ToArray();
        foreach (EventScriptSlot slot in slots.Where(IsMessageSourceChoice))
            RenderMessageSource(node, slot, content);

        RenderFields(node, false, content, preview: RenderImagePreview(node, content));
        foreach (EventScriptSlot slot in slots.Where(slot => !IsMessageSourceChoice(slot)))
            RenderMessageSlot(
                node,
                slot,
                content,
                inset + _messageEditorLeft + _messageEditorRight
            );
        return content;
    }

    /// <summary>
    /// Checks whether the slot chooses between simple values in one field.
    /// </summary>
    /// <param name="slot">The message setting's schema slot.</param>
    /// <returns>Whether the choice fits in a dropdown.</returns>
    private static bool IsMessageSourceChoice(EventScriptSlot slot) =>
        slot.IsChoice && slot.Container == null && slot.Options.All(option => option.IsScalar);

    /// <summary>
    /// Shows the active file, preset, or binding source beside its editable field.
    /// </summary>
    /// <param name="owner">The object consuming the source.</param>
    /// <param name="slot">The supported sources.</param>
    /// <param name="content">The column containing the source picker.</param>
    private void RenderMessageSource(XElement owner, EventScriptSlot slot, RectTransform content)
    {
        List<string> labels = new();
        int current = -1;
        string name = owner.Name.LocalName;
        for (int index = 0; index < slot.Options.Count; index++)
        {
            EventScriptField option = slot.Options[index];
            labels.Add(EventScriptNaming.Option(name, slot.Name, option));
            if (current < 0 && EventScriptSlot.HasEntry(owner, option))
                current = index;
        }
        int offset = current < 0 ? 1 : 0;
        if (offset != 0)
            labels.Insert(0, "Choose a source");
        int selected = current + offset;

        TMP_Dropdown dropdown = Instantiate(activationTemplate, content);
        dropdown.name = "MessageSource-" + name;
        dropdown.ClearOptions();
        dropdown.AddOptions(labels);
        dropdown.SetValueWithoutNotify(selected);
        dropdown.onValueChanged.AddListener(index =>
        {
            dropdown.SetValueWithoutNotify(selected);
            if (index >= offset)
                InsertBlock(owner, slot, slot.Options[index - offset]);
        });
        dropdown.gameObject.SetActive(true);
    }

    /// <summary>
    /// Attaches the existing removal control to an editable, sortable message row.
    /// </summary>
    /// <param name="row">The paragraph or condition row.</param>
    /// <param name="node">The entry that the control removes.</param>
    private void AddMessageRemoveButton(SortableRowView row, XElement node)
    {
        Button remove = Instantiate(removeButton, row.Trailing);
        remove.name = "RemoveMessageEntry";
        remove.onClick.RemoveAllListeners();
        remove.onClick.AddListener(() => RemoveMessageEntry(node));
        UILayout.SetSourceRect((RectTransform)remove.transform, 0, 2, _messageRemoveWidth, 28);
        remove.gameObject.SetActive(true);
    }

    /// <summary>
    /// Creates the indented fields belonging to one expanded message row.
    /// </summary>
    /// <param name="parent">The row or scroll content holding the fields.</param>
    /// <returns>The column receiving the fields and child rows.</returns>
    private static RectTransform CreateMessageColumn(Transform parent)
    {
        GameObject group = new(
            "Message settings",
            typeof(RectTransform),
            typeof(VerticalLayoutGroup)
        );
        RectTransform content = group.GetComponent<RectTransform>();
        content.SetParent(parent, false);
        VerticalLayoutGroup layout = group.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(_messageEditorLeft, _messageEditorRight, 5, 6);
        layout.spacing = 6f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        return content;
    }

    /// <summary>
    /// Names a detail and indicates whether clicking it expands or collapses its fields.
    /// </summary>
    /// <param name="node">The message entry.</param>
    /// <returns>The label for the row.</returns>
    private string MessageItemCaption(XElement node) =>
        MessageDisclosure(node)
        + (node.Name == "Section" ? MessageParagraphName(node) : BlockCaption(node));

    /// <summary>
    /// Names a paragraph from its current position in the message.
    /// </summary>
    /// <param name="paragraph">The authored paragraph.</param>
    /// <returns>The same title used in the message inspector.</returns>
    private static string MessageParagraphName(XElement paragraph) =>
        $"Paragraph {paragraph.ElementsBeforeSelf("Section").Count() + 1}";

    /// <summary>
    /// Identifies a parked wire's destination inside the selected message.
    /// </summary>
    /// <param name="connection">The eligible inline destination.</param>
    /// <returns>The paragraph and any intervening condition groups.</returns>
    private string MessageConnectionCaption(EventScriptConnection connection)
    {
        IEnumerable<string> path = connection
            .Owner.AncestorsAndSelf()
            .TakeWhile(node => node.Name != "SendMessage")
            .Where(node => node.Name.LocalName is not ("BodySections" or "Conditionals"))
            .Reverse()
            .Select(node =>
            {
                if (node.Name == "Section")
                    return MessageParagraphName(node);
                string caption = BlockCaption(node);
                int index = node.ElementsBeforeSelf(node.Name).Count();
                return index > 0 || node.ElementsAfterSelf(node.Name).Any()
                    ? $"{caption} {index + 1}"
                    : caption;
            });
        if (connection.Owner.Name == "Section" && connection.Container?.Name == "Conditionals")
            path = path.Append("Show when");
        return string.Join(" · ", path);
    }

    /// <summary>
    /// Includes the paragraph text so wire destinations can be recognized by content.
    /// </summary>
    /// <param name="owner">The element receiving the wire.</param>
    /// <returns>The first line of its enclosing paragraph, when present.</returns>
    private static string MessageConnectionSummary(XElement owner) =>
        MessageSummaryLine(
            (string)owner.AncestorsAndSelf("Section").FirstOrDefault()?.Element("Text")
        );

    /// <summary>
    /// Gives a collapsed row enough detail to recognize a paragraph or setting.
    /// </summary>
    /// <param name="node">The message entry.</param>
    /// <returns>A compact summary of the authored value.</returns>
    private string MessageItemSummary(XElement node)
    {
        if (MessageEntryExpanded(node))
            return string.Empty;
        string asset = MessageAssetPath(node);
        string text =
            node.Name == "Section" ? (string)node.Element("Text")
            : string.IsNullOrWhiteSpace(asset) ? Summary(node, draft.TypeOf(node))
            : asset.Replace('\\', '/').Split('/').Last();
        return MessageSummaryLine(text);
    }

    /// <summary>
    /// Fits an authored value into one inspector row.
    /// </summary>
    /// <param name="text">The authored value.</param>
    /// <returns>A short first line of text.</returns>
    private static string MessageSummaryLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        string line = text.Trim().Split('\r', '\n')[0];
        return line.Length <= 64 ? line : line[..61] + "…";
    }

    /// <summary>
    /// Reads the direct asset address from an authored message setting.
    /// </summary>
    /// <param name="node">The optional media settings.</param>
    /// <returns>The asset address, when explicitly selected.</returns>
    private static string MessageAssetPath(XElement node) =>
        (string)node?.Attribute("Path") ?? (string)node?.Element("Path");

    /// <summary>
    /// Identifies the settings that contribute artwork to the message card.
    /// </summary>
    /// <param name="node">The authored message detail.</param>
    /// <returns>Whether the thumbnail depends on this setting.</returns>
    private static bool IsMessageArtwork(XElement node) =>
        node.Name.LocalName is "BackgroundImage" or "OverlayImage";

    /// <summary>
    /// Indicates the expansion state of a row in the message inspector.
    /// </summary>
    /// <param name="node">The message entry.</param>
    /// <returns>The row's disclosure symbol.</returns>
    private string MessageDisclosure(XElement node) => MessageEntryExpanded(node) ? "- " : "+ ";

    /// <summary>
    /// Checks whether the author has opened the details in this message row.
    /// </summary>
    /// <param name="node">The message entry.</param>
    /// <returns>Whether its editor is visible.</returns>
    private bool MessageEntryExpanded(XElement node) => messageExpansion.GetValueOrDefault(node);

    /// <summary>
    /// Expands or collapses one message entry in place.
    /// </summary>
    /// <param name="node">The row being opened or closed.</param>
    private void ToggleMessageEntry(XElement node)
    {
        CommitFocused();
        messageExpansion[node] = !MessageEntryExpanded(node);
        RefreshMessageInspector(InspectorOffset());
    }

    /// <summary>
    /// Reveals a newly added setting inside each of its owning message rows.
    /// </summary>
    /// <param name="node">The new or reattached detail.</param>
    /// <param name="message">The message whose inspector owns the detail.</param>
    private void ExpandMessageDetails(XElement node, XElement message)
    {
        foreach (XElement entry in node.AncestorsAndSelf().TakeWhile(item => item != message))
            messageExpansion[entry] = true;
    }

    /// <summary>
    /// Removes just one message setting, paragraph, or condition from the draft.
    /// </summary>
    /// <param name="node">The entry being removed.</param>
    private void RemoveMessageEntry(XElement node)
    {
        CommitFocused();
        XElement message = EventScriptAuthoring.InlineOwner(node);
        if (
            message == null
            || message != selection
            || node.Ancestors().LastOrDefault() != draft?.Event
        )
            return;

        void Remove()
        {
            if (message != selection || node.Ancestors().LastOrDefault() != draft?.Event)
                return;
            float offset = InspectorOffset();
            ForgetBlockLayout(node);
            draft.Remove(node);
            WriteDraft();
            if (IsMessageArtwork(node))
                RenderFlow(false);
            RefreshMessageInspector(offset);
        }

        XElement conditions = node.Ancestors("Conditionals")
            .FirstOrDefault(group => group.Parent?.Name == "Section");
        if (
            conditions != null
            && KnownConditionResult(conditions, null) != true
            && KnownConditionResult(conditions, node) == true
        )
        {
            confirmation.Show(
                "This paragraph will appear every time the message is sent.",
                "Remove condition",
                Remove,
                title: "Remove the last condition?",
                focusCancel: true
            );
            return;
        }
        int count = CountRemovableBlocks(node);
        if (count > 1)
            confirmation.Show($"Delete {count} blocks?", "Delete", Remove, focusCancel: true);
        else
            Remove();
    }

    /// <summary>
    /// Computes a group's result when its structure alone determines whether it passes.
    /// </summary>
    /// <param name="condition">The authored condition or paragraph guard.</param>
    /// <param name="removed">The condition omitted by the proposed edit.</param>
    /// <returns>The certain result, or null when it depends on gameplay values.</returns>
    private static bool? KnownConditionResult(XElement condition, XElement removed)
    {
        string kind = condition.Name.LocalName;
        if (kind is not ("All" or "Any" or "Not" or "Xor" or "Conditionals"))
            return null;
        bool?[] children = condition
            .Elements()
            .Where(child => child != removed)
            .Select(child => KnownConditionResult(child, removed))
            .ToArray();
        int passing = children.Count(result => result == true);
        int failing = children.Count(result => result == false);
        bool uncertain = passing + failing < children.Length;
        return kind switch
        {
            "Any" => passing > 0 ? true
            : uncertain ? null
            : false,
            "Not" => passing > 0 ? false
            : uncertain ? null
            : true,
            "Xor" => passing > 1 ? false
            : uncertain ? null
            : passing == 1,
            _ => failing > 0 ? false
            : uncertain ? null
            : true,
        };
    }

    /// <summary>
    /// Refreshes controls when an author clears one of a slot's alternative values.
    /// </summary>
    /// <param name="message">The message owning an inline field, if any.</param>
    private void RefreshInspectorAfterSetting(XElement message)
    {
        if (message == null)
            RenderInspector();
        else
            RefreshMessageInspector(InspectorOffset());
    }

    /// <summary>
    /// Rebuilds the message controls while retaining the reader's position in the form.
    /// </summary>
    /// <param name="offset">The distance from the top of the message inspector.</param>
    private void RefreshMessageInspector(float offset)
    {
        RenderInspector(resetScroll: false);
        RestoreInspectorOffset(offset);
    }

    /// <summary>
    /// Reads the top-relative scroll position of the message editor.
    /// </summary>
    /// <returns>The offset in UI units.</returns>
    private float InspectorOffset() => inspectorScroll.ScrollArea.ContentRoot.anchoredPosition.y;

    /// <summary>
    /// Restores a top-relative position after the message layout changes height.
    /// </summary>
    /// <param name="offset">The desired scroll position.</param>
    private void RestoreInspectorOffset(float offset)
    {
        ScrollAreaView scroll = inspectorScroll.ScrollArea;
        float range = scroll.ContentRoot.rect.height - scroll.ViewportHeight;
        scroll.VerticalNormalizedPosition = range > 0 ? 1f - Mathf.Clamp01(offset / range) : 1f;
    }
}
