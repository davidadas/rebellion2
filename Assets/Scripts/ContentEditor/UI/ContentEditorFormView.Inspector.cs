using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed partial class ContentEditorFormView
{
    /// <summary>
    /// Presents a unit's identity and its editable sections in reading order.
    /// </summary>
    /// <param name="fields">The typed fields for the unit.</param>
    private void RenderUnitFields(ContentPackEditorField[] fields)
    {
        float width = fieldScroll.ScrollArea.ViewportWidth;
        if (ContentEditorUnitArtworkLayout.IsHeadquartersIcon(selectedRecord))
            fields = fields.Where(field => field.MemberName is "TypeID" or "DisplayName").ToArray();

        int fieldIndex = 0;
        int labelIndex = 0;
        int height = PlaceInspectorFields(
            fields,
            width,
            0,
            ref fieldIndex,
            ref labelIndex,
            identityArtworkWidth: 200
        );
        fieldScroll.SetContentHeight(height, !reflowingFields);
    }

    /// <summary>
    /// Places inspector headings at the same inset with artwork and fields below them.
    /// </summary>
    /// <param name="fields">The fields on the main inspector page.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="top">The top of the inspector section.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="labelIndex">The next pooled label.</param>
    /// <param name="identityArtworkWidth">The width reserved for identity artwork, when used.</param>
    /// <returns>The position below the complete form.</returns>
    private int PlaceInspectorFields(
        IEnumerable<ContentPackEditorField> fields,
        float width,
        int top,
        ref int fieldIndex,
        ref int labelIndex,
        float identityArtworkWidth = 0
    )
    {
        var sections = fields
            .OrderBy(ContentEditorInspectorLayout.GetOrder)
            .ThenBy(ContentEditorInspectorLayout.GetFieldOrder)
            .GroupBy(ContentPackEditorFieldMetadata.GetInspectorGroup)
            .ToArray();
        // Keep sections in their reading order even as edits change individual row heights.
        bool split = sections.Length > 1 && ContentEditorInspectorLayout.CanSplitSections(width);
        float sectionWidth = split
            ? Mathf.Floor((width - ContentEditorInspectorLayout.SectionGap) / 2)
            : width;
        int rightTop = top;
        for (int index = 0; index < sections.Length; index++)
        {
            var group = sections[index];
            bool right = split && index % 2 != 0;
            float left = right ? sectionWidth + ContentEditorInspectorLayout.SectionGap : 0;
            int start = right ? rightTop : top;
            bool identity = group.Key == "Identity";
            float x = left + _inspectorPadding;
            int y = BeginInspectorCard(group.Key, start, sectionWidth, left);
            float innerWidth = ContentEditorInspectorLayout.ContentWidth(sectionWidth);
            y += PlaceLabel(group.Key, labelIndex++, x + 4, y, innerWidth - 8, true) + 4;
            int contentTop = y;
            float artworkWidth = Mathf.Min(identityArtworkWidth, innerWidth);
            int artworkHeight =
                identity && artworkWidth > 8
                    ? PlaceInspectorIdentityArtwork(
                        artworkWidth,
                        y,
                        group.Any(ContentEditorContentSections.IsIdentityArtworkField)
                    )
                    : 0;
            if (artworkHeight > 0)
            {
                if (innerWidth - artworkWidth >= ContentEditorInspectorLayout.MinInlineWidth)
                {
                    x += artworkWidth + _inspectorPadding;
                    innerWidth -= artworkWidth + _inspectorPadding;
                }
                else
                    y += artworkHeight + ContentEditorInspectorLayout.SectionGap;
            }

            float fieldsBottom;
            if (
                group.Key == "Skills"
                && group.Any(field =>
                    field.MemberName.EndsWith("Variance", StringComparison.Ordinal)
                )
            )
                fieldsBottom = PlaceInspectorSkills(
                    group.ToArray(),
                    x,
                    y,
                    innerWidth,
                    ref fieldIndex,
                    ref labelIndex
                );
            else
                fieldsBottom = PlaceInspectorRows(
                    group,
                    x,
                    y,
                    innerWidth,
                    ref fieldIndex,
                    ref labelIndex,
                    identity ? 136 : 248,
                    singleColumn: identity && group.Count() <= 2
                );

            float contentBottom = Mathf.Max(fieldsBottom, contentTop + artworkHeight);
            int bottom = CompleteInspectorCard(Mathf.CeilToInt(contentBottom));
            if (right)
                rightTop = bottom;
            else
                top = bottom;
        }
        return Mathf.Max(top, rightTop);
    }

    /// <summary>
    /// Places the selected record's artwork below its identity heading.
    /// </summary>
    /// <param name="width">The space reserved for the artwork.</param>
    /// <param name="top">The top of the panel body.</param>
    /// <param name="smooth">Whether the identity image uses filtered artwork.</param>
    /// <returns>The occupied artwork height.</returns>
    private int PlaceInspectorIdentityArtwork(float width, int top, bool smooth)
    {
        if (!ContentEditorUnitArtworkLayout.IsHeadquartersIcon(selectedRecord))
            return Mathf.Max(
                0,
                RenderPreview(
                    selectedPage?.ImageAddress ?? selectedRecord.ImageAddress,
                    width,
                    2 * _inspectorRowHeight,
                    top,
                    _inspectorPadding,
                    smooth: smooth
                ) - _previewMargin
            );

        ContentPackEditorField display = selectedRecord.GetField("DisplayImagePath");
        Texture2D icon = ResolveArtworkTexture(display);
        if (icon == null || !TryGetArtworkDimensions(display, out Vector2Int size))
            return 0;
        int imageIndex = 0;
        int iconWidth = Mathf.Min(size.x, Mathf.Max(1, Mathf.FloorToInt(width - 8)));
        int iconHeight = Mathf.CeilToInt((float)iconWidth * size.y / size.x);
        PlaceArtworkComposition(
            "Headquarters",
            _inspectorPadding,
            top,
            iconWidth,
            iconHeight,
            size,
            null,
            icon,
            Array.Empty<Texture2D>(),
            ref imageIndex
        );
        return iconHeight;
    }

    /// <summary>
    /// Fits short controls side by side inside their own section and gives long values a full row.
    /// </summary>
    /// <param name="fields">The related settings.</param>
    /// <param name="x">The left edge of the section content.</param>
    /// <param name="y">The top of the fields.</param>
    /// <param name="width">The width inside the section.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="labelIndex">The next pooled label.</param>
    /// <param name="labelWidth">The preferred width for inline captions.</param>
    /// <param name="sectionDepth">The number of section headings already shown in the panel.</param>
    /// <param name="singleColumn">Whether to keep a short set of fields beside its portrait.</param>
    /// <returns>The position below the fields.</returns>
    private float PlaceInspectorRows(
        IEnumerable<ContentPackEditorField> fields,
        float x,
        float y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        float labelWidth = 200,
        int sectionDepth = 0,
        bool singleColumn = false
    )
    {
        bool wide = !singleColumn && ContentEditorInspectorLayout.CanPairFields(width);
        float columnWidth = (width - ContentEditorInspectorLayout.ColumnGap) / 2;
        int column = 0;
        int rowHeight = 0;
        IReadOnlyList<string> previous = Array.Empty<string>();
        foreach (ContentPackEditorField field in fields)
        {
            bool color = field.IsProjectileColor;
            IReadOnlyList<string> sections = ContentEditorInspectorLayout.GetHeadings(
                field,
                sectionDepth
            );
            bool stacked =
                field.IsMultiline
                || field.IsList
                || field.IsMedia && width - labelWidth < 260
                || (!field.IsBoolean && width < ContentEditorInspectorLayout.MinInlineWidth);
            bool fullRow = !wide || stacked || color || field.IsMedia;
            if (fullRow || !sections.SequenceEqual(previous))
            {
                y += rowHeight;
                rowHeight = 0;
                column = 0;
            }
            y = PlaceSections(sections, previous, ref labelIndex, x + 4, y, width - 8);
            previous = sections;
            if (
                field.MediaType == ContentPackEditorMediaType.Audio
                && field.IsList
                && !field.IsMediaDirectory
            )
            {
                y += _audioLibrary.PlaceInline(project, field, x, y, width);
                continue;
            }
            if (color)
            {
                y += PlaceProjectileColor(field, x, y, width);
                continue;
            }
            if (stacked)
                y += PlaceLabel(
                    field.Caption,
                    labelIndex++,
                    x + 4,
                    y,
                    width - 8,
                    false,
                    field.HelpText
                );

            float rowWidth = fullRow ? width : columnWidth;
            int height = PlaceField(
                field,
                fieldIndex++,
                x + column * (columnWidth + ContentEditorInspectorLayout.ColumnGap),
                y,
                rowWidth,
                stacked ? 0 : Mathf.Min(labelWidth, rowWidth * 0.52f),
                stacked ? 0 : _inspectorRowHeight,
                compact: true
            );
            rowHeight = Mathf.Max(rowHeight, height);
            if (fullRow || column == 1)
            {
                y += rowHeight;
                rowHeight = 0;
                column = 0;
            }
            else
                column = 1;
        }
        return y + rowHeight;
    }

    /// <summary>
    /// Groups mission and research ratings so both tables can be read together.
    /// </summary>
    /// <param name="fields">The skill fields for one unit.</param>
    /// <param name="x">The left edge of the column.</param>
    /// <param name="y">The top of the ratings.</param>
    /// <param name="width">The available column width.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="labelIndex">The next pooled label.</param>
    /// <returns>The position below the ratings.</returns>
    private float PlaceInspectorSkills(
        ContentPackEditorField[] fields,
        float x,
        float y,
        float width,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        if (width < 220)
            return PlaceInspectorRows(fields, x, y, width, ref fieldIndex, ref labelIndex);

        ContentPackEditorField[] research = fields
            .Where(field => field.MemberName.Contains("Research", StringComparison.Ordinal))
            .ToArray();
        if (research.Length == 0 || research.Length == fields.Length)
            return PlaceSkillRows(fields, x, y, width, ref fieldIndex, ref labelIndex);

        ContentPackEditorField[] ratings = fields.Except(research).ToArray();
        bool beside = ContentEditorInspectorLayout.CanPairFields(width);
        float tableWidth = beside ? (width - ContentEditorInspectorLayout.ColumnGap) / 2 : width;
        float ratingsBottom = PlaceSkillRows(
            ratings,
            x,
            y,
            tableWidth,
            ref fieldIndex,
            ref labelIndex,
            "Mission ratings"
        );
        float researchX = beside ? x + tableWidth + ContentEditorInspectorLayout.ColumnGap : x;
        float researchTop = beside ? y : ratingsBottom + ContentEditorInspectorLayout.SectionGap;
        return Mathf.Max(
            ratingsBottom,
            PlaceSkillRows(
                research,
                researchX,
                researchTop,
                tableWidth,
                ref fieldIndex,
                ref labelIndex,
                "Research"
            )
        );
    }

    /// <summary>
    /// Keeps each skill's base rating and variance on the same editable row.
    /// </summary>
    /// <param name="fields">The related ratings and their variances.</param>
    /// <param name="x">The left edge of the table.</param>
    /// <param name="y">The top of the ratings.</param>
    /// <param name="width">The available table width.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="labelIndex">The next pooled label.</param>
    /// <param name="title">The name of the rating group shown beside its column headings.</param>
    /// <returns>The position below the ratings.</returns>
    private float PlaceSkillRows(
        ContentPackEditorField[] fields,
        float x,
        float y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        string title = null
    )
    {
        bool hasVariance = fields.Any(field =>
            field.MemberName.EndsWith("Variance", StringComparison.Ordinal)
        );
        width = Mathf.Min(width, ContentEditorInspectorLayout.MaxColumnWidth);
        float inputWidth = Mathf.Clamp((width - 216) / 2, 78, 144);
        float baseX = x + width - (hasVariance ? inputWidth * 2 + 4 : inputWidth);
        float varianceX = x + width - inputWidth;
        int headerHeight = 24;
        if (title != null)
            headerHeight = PlaceLabel(title, labelIndex++, x + 4, y, baseX - x - 12, false);
        PlaceLabel("Base", labelIndex++, baseX + 4, y, inputWidth - 8, false);
        if (hasVariance)
            PlaceLabel("Variance", labelIndex++, varianceX + 4, y, inputWidth - 8, false);
        y += headerHeight;
        foreach (
            ContentPackEditorField field in fields.Where(field =>
                !field.MemberName.EndsWith("Variance", StringComparison.Ordinal)
            )
        )
        {
            int captionHeight = PlaceLabel(
                field.Caption,
                labelIndex++,
                x + 4,
                y + 12,
                Mathf.Max(1, baseX - x - 16),
                false,
                field.HelpText
            );
            int rowHeight = PlaceField(
                field,
                fieldIndex++,
                baseX,
                y,
                inputWidth,
                0,
                40,
                compact: true
            );
            string key =
                field.Group == "Ratings" ? field.Name.Replace(" ", string.Empty) : field.MemberName;
            ContentPackEditorField variance = fields.FirstOrDefault(candidate =>
                candidate.MemberName == key + "Variance"
            );
            if (variance != null)
                rowHeight = Mathf.Max(
                    rowHeight,
                    PlaceField(
                        variance,
                        fieldIndex++,
                        varianceX,
                        y,
                        inputWidth,
                        0,
                        40,
                        compact: true
                    )
                );
            y += Mathf.Max(rowHeight, captionHeight + 12);
        }
        return y;
    }
}
