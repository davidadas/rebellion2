using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class ContentEditorFormView
{
    /// <summary>
    /// Presents only the selected mission's settings and success curve.
    /// </summary>
    private void RenderMissionRules()
    {
        ContentPackEditorField[] fields = selectedPage
            .Fields.Where(field => field.Record.Kind == "GameConfig")
            .ToArray();
        RenderRules(fields);
    }

    /// <summary>
    /// Names the settings card for a mission or a shared rule.
    /// </summary>
    /// <param name="field">The setting to group.</param>
    /// <returns>The section title used in the rules inspector.</returns>
    private static string GetSettingsTitle(ContentPackEditorField field)
    {
        if (field.XmlElement.Parent?.Parent?.Name == "TickRanges")
            return "Timing";
        string title = string.Join(
            " / ",
            field
                .SectionPath.Skip(1)
                .Where(part => part is not "Value" and not "Game modifier" and not "Mission")
        );
        return string.IsNullOrEmpty(title) ? "Settings" : title;
    }

    /// <summary>
    /// Presents a focused rules page with compact properties and numeric lookup tables.
    /// </summary>
    /// <param name="fields">The selected page's rules.</param>
    private void RenderRules(ContentPackEditorField[] fields)
    {
        previewPane.SetActive(false);
        ContentEditorNumericGrid grid = probabilityGrid ??= new(fields, selectedPage?.MissionID);
        float panelWidth = fieldScroll.ScrollArea.ViewportWidth;
        const float left = _inspectorPadding;
        float width = panelWidth - 2 * left;
        int y = 0,
            fieldIndex = 0,
            groupIndex = 0;
        foreach (var group in grid.Settings.GroupBy(GetSettingsTitle))
        {
            string title = group.Key;
            y = BeginInspectorCard(title, y, panelWidth);
            RenderSettings(
                title,
                group,
                left,
                Mathf.Min(
                    width,
                    ContentEditorInspectorLayout.MaxSettingsColumns
                        * ContentEditorInspectorLayout.MaxColumnWidth
                ),
                ref y,
                ref fieldIndex,
                ref groupIndex
            );
            y = CompleteInspectorCard(y);
        }
        if (grid.Columns.Count > 0)
        {
            y = BeginInspectorCard("NumericTable", y, panelWidth);
            y = RenderNumericTable(grid, y, width, ref fieldIndex, ref groupIndex);
            y = CompleteInspectorCard(y);
        }
        fieldScroll.SetContentHeight(y, !reflowingFields);
    }

    /// <summary>
    /// Lays out one lookup table with an optional probability curve.
    /// </summary>
    /// <param name="grid">The current page's numeric values.</param>
    /// <param name="y">The first row position, inside the card.</param>
    /// <param name="availableWidth">The padded width available for the table and chart.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="groupIndex">The next pooled label.</param>
    /// <returns>The bottom of the table or chart, whichever extends further.</returns>
    private int RenderNumericTable(
        ContentEditorNumericGrid grid,
        int y,
        float availableWidth,
        ref int fieldIndex,
        ref int groupIndex
    )
    {
        const float left = _inspectorPadding;
        string keyCaption = grid.IsProbability ? "Score" : "Threshold";
        // Measure the key with the same weight and size as its rendered heading.
        SetLabelTypography(groupTemplate, true);
        float keyWidth = Mathf.Ceil(groupTemplate.GetPreferredValues(keyCaption).x) + 16;
        float width = Mathf.Min(availableWidth, keyWidth + 180 * grid.Columns.Count + 42);
        bool sideCurve = grid.IsProbability && availableWidth - width >= 320;
        y +=
            PlaceLabel(
                grid.IsProbability ? "Probability tables" : "Lookup tables",
                groupIndex++,
                left + 4,
                y,
                width - 8,
                true
            ) + 8;
        y +=
            PlaceLabel(
                grid.IsProbability
                    ? "Each score uses the preceding threshold. Blank cells have no entry."
                    : "Values by threshold. Blank cells have no entry.",
                groupIndex++,
                left + 4,
                y,
                width - 8,
                false
            ) + 10;
        if (grid.IsProbability && !sideCurve)
            y += RenderCurve(grid, left, y, availableWidth, ref groupIndex) + 12;
        scoreInput.gameObject.SetActive(true);
        addScoreButton.gameObject.SetActive(true);
        SetFormRect((RectTransform)scoreInput.transform, left + 4, y, 110, 32);
        SetFormRect((RectTransform)addScoreButton.transform, left + 124, y, 116, 32);
        y += 44;
        int chartBottom = sideCurve
            ? y
                + RenderCurve(
                    grid,
                    left + width + 20,
                    y,
                    availableWidth - width - 20,
                    ref groupIndex
                )
            : 0;
        float scoreWidth = Mathf.Min(keyWidth, width * 0.5f);
        float cellWidth = (width - scoreWidth - 42) / grid.Columns.Count;
        int headerStart = groupIndex;
        int headerHeight = PlaceLabel(keyCaption, groupIndex++, left + 4, y, scoreWidth - 8, true);
        for (int column = 0; column < grid.Columns.Count; column++)
            headerHeight = Mathf.Max(
                headerHeight,
                PlaceLabel(
                    grid.Columns[column] + (grid.IsProbability ? " (%)" : string.Empty),
                    groupIndex++,
                    left + scoreWidth + column * cellWidth + 4,
                    y,
                    cellWidth - 8,
                    true
                )
            );
        for (int index = headerStart; index < groupIndex; index++)
        {
            TextMeshProUGUI heading = groupLabels[index];
            heading.alignment = TextAlignmentOptions.Center;
            heading.rectTransform.sizeDelta = new Vector2(
                heading.rectTransform.sizeDelta.x,
                headerHeight
            );
        }
        y += headerHeight + 8;
        for (int rowIndex = 0; rowIndex < grid.Scores.Count; rowIndex++)
        {
            int score = grid.Scores[rowIndex];
            ContentEditorColorRole rowRole =
                rowIndex % 2 == 0
                    ? ContentEditorColorRole.Panel
                    : ContentEditorColorRole.Background;
            PlaceLabel(
                score.ToString(CultureInfo.InvariantCulture),
                groupIndex++,
                left + 4,
                y + 6,
                scoreWidth - 8,
                false
            );
            groupLabels[groupIndex - 1].alignment = TextAlignmentOptions.Center;
            int rowHeight = 44;
            for (int column = 0; column < grid.Columns.Count; column++)
            {
                ContentPackEditorField field = grid.GetCell(score, column);
                rowHeight = Mathf.Max(
                    rowHeight,
                    PlaceField(
                        field,
                        fieldIndex++,
                        left + scoreWidth + column * cellWidth,
                        y,
                        cellWidth,
                        0,
                        44
                    )
                );
                ContentEditorFieldView cell = fieldViews[fieldIndex - 1];
                cell.name = "Probability" + column + "Score" + score + "Field";
                cell.SetBackgroundRole(rowRole);
                cell.SetCellLayout();
            }
            PlaceTableRowControls(grid, rowIndex, new Rect(left, y, width, rowHeight), rowRole);
            y += rowHeight;
        }
        return Mathf.Max(y, chartBottom);
    }

    /// <summary>
    /// Arranges scalar rules beside compact inputs and gives text and lists full-width rows.
    /// </summary>
    /// <param name="title">The contextual section heading.</param>
    /// <param name="settings">The existing authored properties.</param>
    /// <param name="left">The left edge of the settings inside the form.</param>
    /// <param name="width">The available inspector width.</param>
    /// <param name="y">The next available row position.</param>
    /// <param name="fieldIndex">The next reusable input slot.</param>
    /// <param name="labelIndex">The next reusable label slot.</param>
    private void RenderSettings(
        string title,
        IEnumerable<ContentPackEditorField> settings,
        float left,
        float width,
        ref int y,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        ContentPackEditorField[] fields = settings.ToArray();
        if (fields.Length == 0)
            return;
        y += PlaceLabel(title, labelIndex++, left + 4, y, width - 8, true) + 10;
        int columns = ContentEditorInspectorLayout.SettingsColumns(width);
        float columnWidth = Mathf.Min(ContentEditorInspectorLayout.MaxColumnWidth, width / columns);
        for (int start = 0; start < fields.Length; )
        {
            if (!fields[start].IsNumber && !fields[start].IsBoolean)
            {
                ContentPackEditorField text = fields[start++];
                y += PlaceLabel(text.Caption, labelIndex++, left + 4, y, width - 8, false);
                y += PlaceField(text, fieldIndex++, left, y, width, 0);
                continue;
            }
            int rowHeight = 44;
            for (int column = 0; column < columns && start < fields.Length; column++)
            {
                ContentPackEditorField field = fields[start];
                if (!field.IsNumber && !field.IsBoolean)
                    break;
                start++;
                float x = left + column * columnWidth;
                const int fieldWidth = 100;
                const int gap = 8;
                float labelLeft = x + 4;
                Vector2Int labelSize = LayoutLabel(
                    field.Caption,
                    labelIndex++,
                    labelLeft,
                    y + 4,
                    columnWidth - 16 - fieldWidth - gap,
                    false,
                    field.HelpText,
                    fitToText: true
                );
                rowHeight = Mathf.Max(rowHeight, labelSize.y + 8);
                rowHeight = Mathf.Max(
                    rowHeight,
                    PlaceField(
                        field,
                        fieldIndex++,
                        labelLeft + labelSize.x + gap,
                        y,
                        fieldWidth,
                        0,
                        40
                    )
                );
            }
            y += rowHeight;
        }
    }

    /// <summary>
    /// Places the remove button and alternating background for the same numeric table row.
    /// </summary>
    /// <param name="grid">The table bound to the row.</param>
    /// <param name="rowIndex">The index shared by the score and its controls.</param>
    /// <param name="bounds">The row bounds in form coordinates.</param>
    /// <param name="role">The background color used by the row and its cells.</param>
    private void PlaceTableRowControls(
        ContentEditorNumericGrid grid,
        int rowIndex,
        Rect bounds,
        ContentEditorColorRole role
    )
    {
        while (removeRowButtons.Count <= rowIndex)
            removeRowButtons.Add(
                Instantiate(removeRowTemplate, fieldScroll.ScrollArea.ContentRoot)
            );
        Button remove = removeRowButtons[rowIndex];
        remove
            .GetComponent<HelpTooltipView>()
            .Configure("Remove this threshold from every column. Undo restores the row.");
        remove.gameObject.SetActive(true);
        remove.onClick.RemoveAllListeners();
        int removedScore = grid.Scores[rowIndex];
        remove.onClick.AddListener(() =>
        {
            if (Commit())
                ClearFieldsRequested?.Invoke(
                    Enumerable
                        .Range(0, grid.Columns.Count)
                        .Select(column => grid.GetCell(removedScore, column))
                        .ToArray()
                );
        });
        SetFormRect((RectTransform)remove.transform, bounds.xMax - 38, bounds.y + 6, 34, 32);

        if (rowIndex == tableRows.Count)
            tableRows.Add(Instantiate(tableRowTemplate, fieldScroll.ScrollArea.ContentRoot));
        RawImage row = tableRows[rowIndex];
        row.GetComponent<ContentEditorColorBinding>().SetRole(role);
        SetFormRect(
            row.rectTransform,
            bounds.x,
            bounds.y,
            Mathf.Floor(bounds.width),
            bounds.height
        );
        row.transform.SetAsFirstSibling();
        row.gameObject.SetActive(true);
    }

    /// <summary>
    /// Draws one exact stepwise probability curve beside or above its editable table.
    /// </summary>
    /// <param name="grid">The current authored probability tables.</param>
    /// <param name="x">The chart's left edge.</param>
    /// <param name="y">The chart's top edge.</param>
    /// <param name="width">The chart's available width.</param>
    /// <param name="labelIndex">The next reusable caption.</param>
    /// <returns>The occupied height.</returns>
    private int RenderCurve(
        ContentEditorNumericGrid grid,
        float x,
        float y,
        float width,
        ref int labelIndex
    )
    {
        selectedCurve = Mathf.Clamp(selectedCurve, 0, grid.Columns.Count - 1);
        if (grid.Columns.Count > 1)
        {
            curveDropdown.gameObject.SetActive(true);
            curveDropdown.ClearOptions();
            curveDropdown.AddOptions(grid.Columns.ToList());
            curveDropdown.SetValueWithoutNotify(selectedCurve);
            SetFormRect(
                (RectTransform)curveDropdown.transform,
                Mathf.RoundToInt(x + 44),
                Mathf.RoundToInt(y),
                Mathf.RoundToInt(width - 48),
                32
            );
        }
        else
            PlaceLabel(grid.Columns[0] + " (%)", labelIndex++, x + 44, y, width - 48, false);
        IReadOnlyList<KeyValuePair<int, int>> entries = grid.GetEntries(selectedCurve);
        if (entries.Count == 0)
            return 40
                + PlaceLabel(
                    "Fill a cell to preview this curve.",
                    labelIndex++,
                    x + 44,
                    y + 40,
                    width - 48,
                    false
                );
        int minimum = grid.Scores.First();
        int maximum = grid.Scores.Last();
        float low = Mathf.Min(0, entries.Min(entry => entry.Value));
        float high = Mathf.Max(100, entries.Max(entry => entry.Value));
        List<Vector2> points = new() { new Vector2(0, (entries[0].Value - low) / (high - low)) };
        float previous = points[0].y;
        foreach (var entry in entries)
        {
            float pointX =
                maximum == minimum
                    ? 0
                    : (float)(((double)entry.Key - minimum) / ((double)maximum - minimum));
            float pointY = (entry.Value - low) / (high - low);
            points.Add(new Vector2(pointX, previous));
            points.Add(new Vector2(pointX, pointY));
            previous = pointY;
        }
        points.Add(new Vector2(1, previous));
        SetFormRect(
            (RectTransform)curveGraphic.transform,
            Mathf.RoundToInt(x + 44),
            Mathf.RoundToInt(y + 44),
            Mathf.RoundToInt(width - 52),
            180
        );
        curveGraphic.gameObject.SetActive(true);
        curveGraphic.Render(points);
        PlaceLabel(
            high.ToString("0", CultureInfo.InvariantCulture),
            labelIndex++,
            x,
            y + 38,
            40,
            false
        );
        PlaceLabel(
            low.ToString("0", CultureInfo.InvariantCulture),
            labelIndex++,
            x,
            y + 208,
            40,
            false
        );
        PlaceLabel(
            minimum.ToString(CultureInfo.InvariantCulture),
            labelIndex++,
            x + 44,
            y + 232,
            70,
            false
        );
        PlaceLabel(
            maximum.ToString(CultureInfo.InvariantCulture),
            labelIndex++,
            x + width - 70,
            y + 232,
            70,
            false
        );
        return 272;
    }

    /// <summary>
    /// Selects a probability column for the plot without discarding current field drafts.
    /// </summary>
    /// <param name="index">The selected curve.</param>
    private void SelectCurve(int index)
    {
        selectedCurve = index;
        RenderFields(false);
    }

    /// <summary>
    /// Adds one pending threshold through the grid's ordinary detached field bindings.
    /// </summary>
    private void AddScore()
    {
        if (
            !int.TryParse(
                scoreInput.text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int score
            )
        )
        {
            ValidationFailed?.Invoke("Enter a whole-number score.");
            return;
        }
        if (!Commit())
            return;
        if (!probabilityGrid.AddScore(score))
        {
            ValidationFailed?.Invoke("That score already exists.");
            return;
        }
        Refresh(rebind: false);
    }
}
