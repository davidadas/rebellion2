using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class ContentEditorFormView
{
    [SerializeField]
    private RectTransform messageBrowser;

    [SerializeField]
    private TMP_InputField messageSearch;

    [SerializeField]
    private TMP_Text messageCount;

    [SerializeField]
    private ScrollAreaLayout messageListScroll;

    [SerializeField]
    private ContentEditorMessageRowView messageRowTemplate;

    [SerializeField]
    private RectTransform messagePreviewSlot;

    [SerializeField]
    private RawImage messagePreview;

    [SerializeField]
    private TMP_Text messagePreviewEmpty;

    private SelectableListView<ContentEditorMessageRowView, XElement> messageList;
    private MessagesWindowTheme messageTheme;
    private ContentPackEditorDocument _messageDocument;
    private bool IsFactionMessages =>
        section == "Messages"
        && selectedPage?.Key.StartsWith("factions/", StringComparison.Ordinal) == true;

    /// <summary>
    /// The position in the faction's category list. Titles can repeat and history replaces XML nodes.
    /// </summary>
    private (string Category, int Index, int Count)? MessageSelection =>
        IsFactionMessages && MessageCategory(selectedCollection) is string category
            ? (
                category,
                selectedCollection.ElementsBeforeSelf("Message").Count(),
                selectedCollection.Parent.Elements("Message").Count()
            )
            : null;

    /// <summary>
    /// Identifies the list that owns a starting message, if it is still attached.
    /// </summary>
    /// <param name="message">The selected or candidate message.</param>
    /// <returns>The containing dictionary key, or null for a missing or detached message.</returns>
    private static string MessageCategory(XElement message) =>
        message?.Ancestors("Entry").FirstOrDefault()?.Element("Key")?.Value;

    /// <summary>
    /// Follows a starting message across history and disk reloads. After a bulk edit,
    /// a unique title and a unique body must agree when both survive.
    /// </summary>
    /// <param name="reloaded">Whether the document was replaced from disk.</param>
    /// <returns>The current message node, or null if the user must choose a message.</returns>
    private XElement FindRestoredMessage(bool reloaded)
    {
        if (MessageSelection is not { } previous)
            return null;
        XElement[] messages = collectionItems
            .Where(message => MessageCategory(message) == previous.Category)
            .ToArray();
        if (!reloaded)
        {
            if (HasSameHistoryPosition(selectedCollection, previous.Index, messages))
                return messages[previous.Index];
            // Redoing a deletion can leave just the other, unchanged message.
            if (
                collectionItems.Length == 1
                && messages.Length == 1
                && selectedCollection
                    .Parent.Elements("Message")
                    .Where(sibling => sibling != selectedCollection)
                    .SequenceEqual(messages, XNode.EqualityComparer)
            )
                return messages[0];
        }
        XElement saved = reloaded
            ? _messageDocument.FindSavedElement(selectedCollection)
            : selectedCollection;
        XElement byTitle =
            FindReloadedEntry(selectedCollection, saved, messages, "Type", "Title")
            ?? FindReloadedEntry(selectedCollection, saved, messages, "Type", "Title", "Body");
        XElement byBody = string.IsNullOrWhiteSpace((string)selectedCollection.Element("Body"))
            ? null
            : FindReloadedEntry(selectedCollection, saved, messages, "Type", "Body");
        if (byTitle != null && byBody != null && byTitle != byBody)
            return null;
        // Independent disk edits still need the title at the save point.
        return byTitle ?? (reloaded ? null : byBody);
    }

    /// <summary>
    /// Connects the message browser to the shared list and existing edit commands.
    /// </summary>
    private void BindMessageBrowser()
    {
        if (
            messageBrowser == null
            || messageSearch == null
            || messageCount == null
            || messageListScroll == null
            || messageRowTemplate == null
            || messagePreviewSlot == null
            || messagePreview == null
            || messagePreviewEmpty == null
        )
            throw new MissingReferenceException(
                name + " has incomplete message browser references."
            );
        messageList = new SelectableListView<ContentEditorMessageRowView, XElement>(
            messageListScroll.ScrollArea,
            messageRowTemplate,
            "Message",
            (row, _) => SelectMessage(row.Message),
            (row, _) => SelectMessage(row.Message),
            navigationScope: messageListScroll.transform
        );
        messageSearch.onValueChanged.AddListener(SearchMessages);
    }

    /// <summary>
    /// Hides the browser and restores the inspector's normal viewport.
    /// </summary>
    private void HideMessageBrowser()
    {
        messageBrowser.gameObject.SetActive(false);
        messagePreviewSlot.gameObject.SetActive(false);
        messagePreview.texture = null;
        messageList?.Hide();
        fieldScroll.SetViewportInset(Vector2.zero);
        if (addMessageButton.transform.parent != fieldScroll.ScrollArea.ContentRoot)
            addMessageButton.transform.SetParent(fieldScroll.ScrollArea.ContentRoot, false);
    }

    /// <summary>
    /// Opens one message only after the current editor accepts its pending values.
    /// </summary>
    /// <param name="message">The message selected by pointer or keyboard.</param>
    private void SelectMessage(XElement message)
    {
        if (message == null || message == selectedCollection)
            return;
        if (!Commit())
        {
            RenderMessageList();
            return;
        }
        selectedCollection = message;
        RenderFields(true);
    }

    /// <summary>
    /// Filters the list without rebuilding the selected message's draft controls.
    /// </summary>
    /// <param name="query">The current search text.</param>
    private void SearchMessages(string query) => RenderMessageList(true);

    /// <summary>
    /// Tests the message's title, category, and body against the browser query.
    /// </summary>
    /// <param name="message">The starting message.</param>
    /// <returns>Whether the entry remains visible.</returns>
    private bool MatchesMessageSearch(XElement message)
    {
        string query = messageSearch.text.Trim();
        return query.Length == 0
            || new[] { "Title", "Type", "Body" }.Any(member =>
                (message.Element(member)?.Value ?? string.Empty).Contains(
                    query,
                    StringComparison.OrdinalIgnoreCase
                )
            );
    }

    /// <summary>
    /// Resolves the explicit illustration or the faction's keyed message background.
    /// </summary>
    /// <param name="message">The message whose effective artwork is requested.</param>
    /// <returns>The shared content texture, or null for unavailable artwork.</returns>
    private Texture2D GetMessageBackground(XElement message)
    {
        string address = message.Element("DisplayImagePath")?.Value;
        if (string.IsNullOrEmpty(address))
        {
            string key = message.Element("BackgroundImageKey")?.Value;
            if (string.IsNullOrEmpty(key) && message.Element("Type")?.Value == "Advice")
                key = "advice";
            address = messageTheme?.GetDetailImagePath(key);
        }
        if (string.IsNullOrWhiteSpace(address))
            return null;
        try
        {
            return assets.GetTexture(address);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reuses message rows while preserving selection and independent list scrolling.
    /// </summary>
    /// <param name="resetScroll">Whether a new search should return to the first result.</param>
    private void RenderMessageList(bool resetScroll = false)
    {
        if (!IsFactionMessages || !messageBrowser.gameObject.activeSelf)
            return;
        XElement[] visible = collectionItems.Where(MatchesMessageSearch).ToArray();
        messageCount.text =
            visible.Length == collectionItems.Length
                ? collectionItems.Length + (collectionItems.Length == 1 ? " message" : " messages")
                : visible.Length + " of " + collectionItems.Length + " messages";
        int width = Mathf.FloorToInt(messageListScroll.AvailableWidth);
        messageList.Render(
            visible,
            visible.Length * 92,
            92,
            resetScroll,
            92,
            (row, message, index) =>
            {
                UILayout.SetSourceRect((RectTransform)row.transform, 0, index * 92, width, 84);
                row.Render(
                    message,
                    index,
                    message == selectedCollection,
                    GetMessageBackground(message)
                );
            },
            (message, _) => message == selectedCollection
        );
        if (selectedCollection != null)
        {
            messagePreview.texture = GetMessageBackground(selectedCollection);
            messagePreview.enabled = messagePreview.texture != null;
            messagePreviewEmpty.gameObject.SetActive(messagePreview.texture == null);
            if (messagePreview.texture != null)
                messagePreview.GetComponent<AspectRatioFitter>().aspectRatio =
                    (float)messagePreview.texture.width / messagePreview.texture.height;
        }
    }

    /// <summary>
    /// Presents starting messages as a thumbnail browser beside their ordinary history-backed fields.
    /// </summary>
    private void RenderFactionMessages()
    {
        previewPane.SetActive(false);
        ContentPackEditorRecord theme = selectedPage.RelatedRecords.FirstOrDefault(record =>
            record.Kind == nameof(FactionTheme)
        );
        messageTheme =
            theme == null
                ? null
                : ContentEditorPresentation.GetFactionTheme(theme).StrategyWindows?.Messages;
        collectionItems = selectedPage
            .Fields.Select(field =>
                field
                    .XmlElement.AncestorsAndSelf()
                    .FirstOrDefault(element => element.Name.LocalName == "Message")
            )
            .Where(message => message != null)
            .Distinct()
            .ToArray();
        ContentPackEditorDocument document = selectedPage
            .Fields.FirstOrDefault(field => field.Container?.Name == "Message")
            ?.Document;
        // An empty selection in an already bound browser is waiting for the user's choice.
        if (
            _messageDocument == null
            || selectedCollection != null && !collectionItems.Contains(selectedCollection)
        )
        {
            bool reloaded = _messageDocument != null && _messageDocument != document;
            // Only the first visit and an explicit deletion start without an attached message.
            selectedCollection =
                !reloaded && MessageSelection == null
                    ? collectionItems.FirstOrDefault(MatchesMessageSearch)
                        ?? collectionItems.FirstOrDefault()
                    : FindRestoredMessage(reloaded);
            if (selectedCollection == null || !MatchesMessageSearch(selectedCollection))
                messageSearch.SetTextWithoutNotify(string.Empty);
        }
        _messageDocument = document;
        _inspectedEntry = MessageSelection;
        Rect available = ((RectTransform)fieldScroll.transform).rect;
        bool columns = available.width >= 760;
        int browserWidth = columns
            ? Mathf.Clamp(Mathf.RoundToInt(available.width * 0.29f), 240, 320)
            : Mathf.FloorToInt(available.width - 24);
        int browserHeight = columns
            ? Mathf.FloorToInt(available.height)
            : Mathf.Min(240, Mathf.Max(180, Mathf.FloorToInt(available.height * 0.35f)));
        UILayout.SetSourceRect(messageBrowser, 0, 0, browserWidth, browserHeight);
        messageBrowser.gameObject.SetActive(true);
        UILayout.SetSourceRect(messageCount.rectTransform, 4, 0, browserWidth - 116, 32);
        UILayout.SetSourceRect((RectTransform)messageSearch.transform, 4, 42, browserWidth - 8, 36);
        UILayout.SetSourceRect(
            (RectTransform)messageListScroll.transform,
            4,
            90,
            browserWidth - 8,
            browserHeight - 94
        );
        addMessageButton.transform.SetParent(messageBrowser, false);
        addMessageButton.name = "AddFactionMessage";
        addMessageButton.GetComponentInChildren<TMP_Text>().text = "Add message";
        UILayout.SetSourceRect(
            (RectTransform)addMessageButton.transform,
            browserWidth - 108,
            0,
            104,
            32
        );
        addMessageButton.gameObject.SetActive(true);
        fieldScroll.SetViewportInset(
            columns ? new Vector2(browserWidth + 20, 0) : new Vector2(0, browserHeight + 16)
        );
        RenderMessageList();
        float panelWidth = fieldScroll.ScrollArea.ViewportWidth;
        float width = ContentEditorInspectorLayout.ContentWidth(panelWidth);
        const int left = _inspectorPadding;
        int y = BeginInspectorCard("StartingMessage", 0, panelWidth),
            label = 0,
            index = 0;
        if (selectedCollection == null)
        {
            y += PlaceLabel(
                collectionItems.Length == 0
                    ? "Add a starting message to begin."
                    : "Select a message to edit.",
                label,
                left + 4,
                y,
                width - 8,
                false
            );
            fieldScroll.SetContentHeight(CompleteInspectorCard(y));
            return;
        }
        ContentPackEditorField[] fields = selectedPage
            .Fields.Where(field => field.XmlElement.Ancestors().Contains(selectedCollection))
            .ToArray();
        if (!fields.Any(field => field.MemberName == "BackgroundImageKey"))
            fields = fields
                .Append(
                    ContentPackEditorField.CreateOptional(
                        fields[0].Record,
                        selectedCollection,
                        "BackgroundImageKey",
                        typeof(string)
                    )
                )
                .ToArray();
        y += PlaceLabel("Edit message", label++, left + 4, y, width - 148, true) + 12;
        removeMessageButton.gameObject.SetActive(true);
        SetFormRect(
            (RectTransform)removeMessageButton.transform,
            Mathf.FloorToInt(left + width - 140),
            _inspectorPadding,
            132,
            32
        );
        foreach (string member in new[] { "Title", "Type" })
            y = PlaceMessageField(fields, member, left, y, width, ref index, ref label);
        bool previewAlongside = width >= 720;
        float bodyWidth = previewAlongside ? Mathf.Floor((width - 20) * 0.66f) : width;
        int bodyBottom = PlaceMessageField(
            fields,
            "Body",
            left,
            y,
            bodyWidth,
            ref index,
            ref label
        );
        float backgroundX = previewAlongside ? left + bodyWidth + 20 : left;
        float backgroundWidth = left + width - backgroundX;
        int backgroundBottom = PlaceMessageField(
            fields,
            "BackgroundImageKey",
            backgroundX,
            previewAlongside ? y : bodyBottom,
            backgroundWidth,
            ref index,
            ref label
        );
        messagePreviewSlot.gameObject.SetActive(true);
        SetFormRect(
            messagePreviewSlot,
            Mathf.RoundToInt(backgroundX + 4),
            backgroundBottom,
            Mathf.FloorToInt(backgroundWidth - 8),
            180
        );
        y = Mathf.Max(bodyBottom, backgroundBottom + 196);
        foreach (
            ContentPackEditorField field in fields.Where(field =>
                field.MemberName is not ("Title" or "Type" or "Body" or "BackgroundImageKey")
            )
        )
        {
            y += PlaceLabel(
                field.MemberName == "Read" ? "Already read when the game starts" : field.Caption,
                label++,
                left + 4,
                y,
                width - 8,
                false
            );
            y += PlaceField(field, index++, left, y, width, 0);
        }
        fieldScroll.SetContentHeight(CompleteInspectorCard(y), !reflowingFields);
    }

    /// <summary>
    /// Places a message field using the existing validation and history bindings.
    /// </summary>
    /// <param name="fields">The selected message's authored fields.</param>
    /// <param name="member">The member to display.</param>
    /// <param name="x">The column's left edge.</param>
    /// <param name="top">The next vertical position.</param>
    /// <param name="width">The column width.</param>
    /// <param name="fieldIndex">The next pooled field control.</param>
    /// <param name="labelIndex">The next pooled heading.</param>
    /// <returns>The first position below the field.</returns>
    private int PlaceMessageField(
        IReadOnlyList<ContentPackEditorField> fields,
        string member,
        float x,
        int top,
        float width,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        ContentPackEditorField field = fields.FirstOrDefault(item => item.MemberName == member);
        if (field == null)
            return top;
        top += PlaceLabel(
            member == "Type" ? "Category"
                : member == "BackgroundImageKey" ? "Background"
                : field.Caption,
            labelIndex++,
            x + 4,
            top,
            width - 8,
            false
        );
        Dictionary<string, string> choices = null;
        if (member == "BackgroundImageKey")
        {
            choices = new Dictionary<string, string> { [string.Empty] = "Default for category" };
            foreach (
                MessageDetailImageTheme background in messageTheme?.DetailImages
                    ?? new List<MessageDetailImageTheme>()
            )
                if (background != null && !string.IsNullOrEmpty(background.Key))
                    choices[background.Key] = ContentPackEditorField.FormatName(
                        background.Key.Replace('_', ' ')
                    );
            if (!choices.ContainsKey(field.Value))
                choices[field.Value] = field.Value + " (not defined in this faction)";
        }
        return top
            + PlaceField(
                field,
                fieldIndex++,
                x,
                top,
                width,
                0,
                member == "Body" ? 220 : 56,
                referenceLabels: choices
            );
    }
}
