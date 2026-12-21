using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game;
using Rebellion.Util.Serialization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class ContentEditorFormView
{
    /// <summary>
    /// Switches the current setup task only after accepting pending form edits.
    /// </summary>
    /// <param name="index">The selected task.</param>
    internal void SelectGenerationTask(int index)
    {
        if (Commit())
            setupTasks[section] = index;
        Refresh();
        PresentationChanged?.Invoke();
    }

    /// <summary>
    /// Opens the setup task and collection entries containing a requested field.
    /// </summary>
    /// <param name="field">The nested setting to reveal.</param>
    private void ShowGenerationField(ContentPackEditorField field)
    {
        XElement[] path = field
            .Container.AncestorsAndSelf()
            .TakeWhile(element => element != selectedRecord.Element)
            .Reverse()
            .ToArray();
        var groups = ContentEditorGenerationLayout.Groups(section);
        int task = -1;
        for (int i = 0; i < groups.Count; i++)
        {
            string[] groupPath = groups[i].Path;
            if (
                (task < 0 || groupPath.Length > groups[task].Path.Length)
                && groupPath.SequenceEqual(
                    path.Take(groupPath.Length).Select(element => element.Name.LocalName)
                )
            )
                task = i;
        }
        if (task < 0)
            return;

        string[] selectedPath = groups[task].Path;
        bool changedTask =
            !setupTasks.TryGetValue(section, out int previousTask) || previousTask != task;
        setupTasks[section] = task;
        for (int i = selectedPath.Length - 1; i + 1 < path.Length; i++)
        {
            XElement container = path[i];
            Type item = ContentPackEditorFieldSchema.GetItemType(
                ContentPackEditorFieldSchema.GetValueType(selectedRecord.Element, container)
            );
            if (item == null || TypeHelper.IsScalar(item))
                continue;

            ContentPackEditorCollection collection =
                i == selectedPath.Length - 1
                    ? project.GetCollection(selectedRecord, selectedRecord.Element, selectedPath)
                    : project.GetCollection(
                        selectedRecord,
                        container.Parent,
                        container.Name.LocalName
                    );
            int entry = path[i + 1].ElementsBeforeSelf().Count();
            changedTask |=
                !setupEntries.TryGetValue(collection.Key, out int previousEntry)
                || previousEntry != entry;
            setupEntries[collection.Key] = entry;
        }
        if (changedTask)
            RenderFields(true);
    }

    /// <summary>
    /// Presents one generation task using the shared compact configuration rows.
    /// </summary>
    private void RenderGenerationSettings()
    {
        previewPane.SetActive(false);
        var groups = ContentEditorGenerationLayout.Groups(section);
        int task = Mathf.Clamp(
            setupTasks.TryGetValue(section, out int selected) ? selected : 0,
            0,
            groups.Count - 1
        );
        setupTasks[section] = task;
        float panelWidth = fieldScroll.ScrollArea.ViewportWidth;
        float width = ContentEditorInspectorLayout.ContentWidth(panelWidth);
        int y = BeginInspectorCard("Generation", 0, panelWidth),
            fieldIndex = 0,
            labelIndex = 0,
            collectionIndex = 0,
            unitIndex = 0;
        if (groups.Count > 1)
        {
            generationTask.ClearOptions();
            generationTask.AddOptions(groups.Select(group => group.Caption).ToList());
            generationTask.SetValueWithoutNotify(task);
            generationTask.RefreshShownValue();
            SetFormRect(
                (RectTransform)generationTask.transform,
                _inspectorPadding + 4,
                y,
                Mathf.RoundToInt(width - 8),
                34
            );
            generationTask.gameObject.SetActive(true);
            y += 50;
        }
        string[] path = groups[task].Path;
        XElement owner = selectedRecord.Element;
        foreach (string member in path.Take(path.Length - 1))
            owner = owner?.Element(member);
        string memberName = path.Last();
        Type ownerType =
            owner == selectedRecord.Element ? ContentPackEditorFieldSchema.GetRecordType(owner)
            : owner == null ? null
            : ContentPackEditorFieldSchema.GetValueType(selectedRecord.Element, owner);
        Type memberType =
            ownerType == null ? null : SerializationMetadata.GetElementType(ownerType, memberName);
        if (
            memberType != null
            && ContentPackEditorFieldSchema.GetItemType(memberType) is Type item
            && !TypeHelper.IsScalar(item)
        )
            RenderSetupCollection(
                project.GetCollection(selectedRecord, selectedRecord.Element, path),
                width,
                ref y,
                ref fieldIndex,
                ref labelIndex,
                ref collectionIndex,
                ref unitIndex
            );
        else if (owner?.Element(memberName) is XElement scope)
            RenderSetupObject(
                scope,
                width,
                ref y,
                ref fieldIndex,
                ref labelIndex,
                ref collectionIndex,
                ref unitIndex
            );
        fieldScroll.SetContentHeight(CompleteInspectorCard(y), !reflowingFields);
    }

    /// <summary>
    /// Displays one selected object while keeping each child collection independently editable.
    /// </summary>
    /// <param name="owner">The selected setup entry.</param>
    /// <param name="width">Available form width.</param>
    /// <param name="y">Next vertical position.</param>
    /// <param name="fieldIndex">Next field slot.</param>
    /// <param name="labelIndex">Next heading slot.</param>
    /// <param name="collectionIndex">Next collection control slot.</param>
    /// <param name="unitIndex">Next unit-picker slot.</param>
    private void RenderSetupObject(
        XElement owner,
        float width,
        ref int y,
        ref int fieldIndex,
        ref int labelIndex,
        ref int collectionIndex,
        ref int unitIndex
    )
    {
        var collections = ContentEditorGenerationLayout.Collections(project, selectedRecord, owner);
        var fields = selectedRecord
            .GetFields(owner)
            .Where(field =>
                !collections.Any(collection =>
                    field.XmlElement.AncestorsAndSelf().Contains(collection.Element)
                )
            )
            .ToList();
        HashSet<XElement> ranges = new();
        ContentPackEditorField[] previousTerms = Array.Empty<ContentPackEditorField>();
        foreach (var field in fields)
        {
            XElement parent = field.XmlElement.Parent;
            Type type =
                parent == null
                    ? null
                    : ContentPackEditorFieldSchema.GetValueType(selectedRecord.Element, parent);
            if (
                type == typeof(DiceFormula)
                || type == typeof(SupportFormula)
                || type == typeof(PlanetSizeProfile)
            )
            {
                if (!ranges.Add(parent))
                    continue;
                ContentPackEditorField[] terms = fields
                    .Where(term => term.XmlElement.Parent == parent)
                    .ToArray();
                bool showHeaders = !terms
                    .Select(term => (term.MemberName, term.HelpText))
                    .SequenceEqual(previousTerms.Select(term => (term.MemberName, term.HelpText)));
                previousTerms = terms;
                y += RenderRange(
                    terms,
                    parent.Name.LocalName == "NumStartingOfficers"
                        ? "Starting officer count"
                        : ContentPackEditorField.FormatName(parent.Name.LocalName),
                    _inspectorPadding,
                    y,
                    width,
                    ref fieldIndex,
                    ref labelIndex,
                    showHeaders
                );
            }
            else
            {
                previousTerms = Array.Empty<ContentPackEditorField>();
                y += PlaceField(
                    field,
                    fieldIndex++,
                    _inspectorPadding,
                    y,
                    width,
                    Mathf.Min(_captionWidth, width * 0.45f)
                );
            }
        }
        foreach (var collection in collections)
            RenderSetupCollection(
                collection,
                width,
                ref y,
                ref fieldIndex,
                ref labelIndex,
                ref collectionIndex,
                ref unitIndex
            );
    }

    /// <summary>
    /// Shows collection selection and explicit creation, including quantity selection for starting units.
    /// </summary>
    /// <param name="collection">The authored collection.</param>
    /// <param name="width">Available form width.</param>
    /// <param name="y">Next vertical position.</param>
    /// <param name="fieldIndex">Next field slot.</param>
    /// <param name="labelIndex">Next heading slot.</param>
    /// <param name="collectionIndex">Next collection slot.</param>
    /// <param name="unitIndex">Next unit-picker slot.</param>
    private void RenderSetupCollection(
        ContentPackEditorCollection collection,
        float width,
        ref int y,
        ref int fieldIndex,
        ref int labelIndex,
        ref int collectionIndex,
        ref int unitIndex
    )
    {
        if (collection.ItemType == typeof(UnitEntry))
        {
            string title = collection.Name == "Cargo" ? "Cargo" : "Units";
            y += PlaceLabel(title, labelIndex++, _inspectorPadding + 4, y + 8, width - 8, true) + 8;
            while (setupUnitButtons.Count <= unitIndex)
                setupUnitButtons.Add(
                    Instantiate(setupUnitsTemplate, fieldScroll.ScrollArea.ContentRoot)
                );
            Button button = setupUnitButtons[unitIndex++];
            button.GetComponentInChildren<TMP_Text>().text = "Choose units and quantities...";
            SetFormRect(
                (RectTransform)button.transform,
                _inspectorPadding + 4,
                y,
                Mathf.RoundToInt(Mathf.Min(280, width - 8)),
                34
            );
            button.onClick.AddListener(() =>
            {
                if (Commit())
                    UnitSelectionRequested?.Invoke(collection);
            });
            button.gameObject.SetActive(true);
            y += 44;
            var options = project.GetCollectionUnitOptions(collection);
            string summary = string.Join(
                "\n",
                collection.Entries.Select(entry =>
                    (entry.Element("Count")?.Value ?? "0")
                    + " x "
                    + (
                        options.TryGetValue(
                            entry.Element("TypeID")?.Value ?? string.Empty,
                            out string name
                        )
                            ? name
                            : "Missing: " + entry.Element("TypeID")?.Value
                    )
                )
            );
            if (summary.Length > 0)
                y +=
                    PlaceLabel(summary, labelIndex++, _inspectorPadding + 4, y, width - 8, false)
                    + 12;
            return;
        }
        int index = Mathf.Clamp(
            setupEntries.TryGetValue(collection.Key, out int current) ? current : 0,
            0,
            Math.Max(0, collection.Entries.Count - 1)
        );
        setupEntries[collection.Key] = index;
        CollectionEditorView view = PlaceCollectionEditor(
            collectionIndex++,
            y,
            width,
            ContentEditorGenerationLayout.Caption(collection.Name),
            collection
                .Entries.Select(
                    (entry, ordinal) =>
                        ContentEditorGenerationLayout.EntryCaption(project, entry, ordinal)
                )
                .ToArray(),
            index,
            ContentEditorGenerationLayout.AddCaption(collection.Name),
            left: _inspectorPadding,
            canAdd: ContentEditorGenerationFactory.CanCreate(
                collection.ItemType,
                collection.Entries
            )
        );
        view.Selected += value =>
        {
            if (Commit())
            {
                setupEntries[collection.Key] = value;
                Refresh();
            }
            else
                Refresh();
        };
        view.AddRequested += () =>
        {
            if (Commit())
            {
                setupEntries[collection.Key] = collection.Entries.Count;
                CollectionAddRequested?.Invoke(collection, null);
            }
        };
        view.RemoveRequested += () =>
        {
            if (Commit())
                CollectionRemoveRequested?.Invoke(collection, index);
        };
        y += Mathf.CeilToInt(((RectTransform)view.transform).rect.height) + 12;
        if (collection.Entries.Count > 0)
            RenderSetupObject(
                collection.Entries[index],
                width,
                ref y,
                ref fieldIndex,
                ref labelIndex,
                ref collectionIndex,
                ref unitIndex
            );
    }

    /// <summary>
    /// Places a generation formula's base and independent random terms together on one readable row.
    /// </summary>
    /// <param name="terms">The formula's authored terms.</param>
    /// <param name="caption">The resource or support value generated by the formula.</param>
    /// <param name="x">The row's left edge.</param>
    /// <param name="y">The row's top edge.</param>
    /// <param name="width">The available width.</param>
    /// <param name="fieldIndex">The next reusable input.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <param name="showHeaders">Whether the column names or their help differ from the previous row.</param>
    /// <returns>The occupied height.</returns>
    private int RenderRange(
        ContentPackEditorField[] terms,
        string caption,
        float x,
        float y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        bool showHeaders
    )
    {
        float captionWidth = Mathf.Min(_captionWidth, width * 0.45f);
        float cellWidth = Mathf.Min(144, (width - captionWidth) / terms.Length);
        int headerHeight = 0;
        for (int i = 0; showHeaders && i < terms.Length; i++)
        {
            ContentPackEditorField term = terms[i];
            float left = x + captionWidth + i * cellWidth;
            string name =
                term.MemberName is "Small" or "Medium" or "Large" ? term.MemberName
                : term.MemberName == "Base" ? "Base"
                : terms.Length == 2 ? "+ random"
                : "+ random " + i;
            headerHeight = Mathf.Max(
                headerHeight,
                PlaceLabel(name, labelIndex++, left + 4, y, cellWidth - 8, false, term.HelpText)
            );
        }
        int captionHeight = PlaceLabel(
            caption,
            labelIndex++,
            x + 4,
            y + headerHeight + 4,
            captionWidth - 12,
            false,
            ContentEditorGenerationLayout.GroupDescription(
                terms.FirstOrDefault()?.XmlElement.Parent?.Name.LocalName ?? string.Empty
            )
        );
        int fieldHeight = 44;
        for (int i = 0; i < terms.Length; i++)
        {
            ContentPackEditorField term = terms[i];
            float left = x + captionWidth + i * cellWidth;
            fieldHeight = Mathf.Max(
                fieldHeight,
                PlaceField(term, fieldIndex++, left, y + headerHeight, cellWidth, 0, 44)
            );
        }
        return Mathf.Max(headerHeight + fieldHeight + 4, captionHeight + headerHeight + 8);
    }
}
