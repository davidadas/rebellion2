using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.ShipComponents;
using UnityEngine;

public sealed partial class ContentEditorFormView
{
    /// <summary>
    /// Presents a unit's general settings in the same cards as its artwork.
    /// </summary>
    /// <param name="fields">The unit's editable general settings.</param>
    private void RenderUnitGeneral(ContentPackEditorField[] fields)
    {
        float width = fieldScroll.ScrollArea.ViewportWidth;
        bool headquarters = ContentEditorUnitArtworkLayout.IsHeadquartersIcon(selectedRecord);
        if (headquarters)
            fields = fields.Where(field => field.MemberName is "TypeID" or "DisplayName").ToArray();

        int top = 6;
        int cardIndex = 0;
        int fieldIndex = 0;
        int labelIndex = 0;
        foreach (
            IGrouping<string, ContentPackEditorField> group in fields
                .OrderBy(ContentEditorInspectorLayout.GetOrder)
                .GroupBy(ContentPackEditorFieldMetadata.GetInspectorGroup)
        )
        {
            int y = BeginInspectorCard(ref cardIndex, "InspectorCard-" + group.Key, top, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            y += PlaceLabel(group.Key, labelIndex++, left, y, contentWidth, true);
            if (group.Key == "Identity")
            {
                y = PlaceUnitIdentity(
                    group,
                    headquarters,
                    left,
                    y,
                    contentWidth,
                    ref fieldIndex,
                    ref labelIndex
                );
            }
            else if (group.Key == "Skills" && selectedRecord.Kind is "Officer" or "SpecialForce")
            {
                y = PlaceSkillRatings(
                    group.ToArray(),
                    left,
                    y,
                    contentWidth,
                    ref fieldIndex,
                    ref labelIndex
                );
            }
            else
            {
                y = PlaceInspectorRows(
                    group,
                    left,
                    y,
                    contentWidth,
                    ref fieldIndex,
                    ref labelIndex
                );
            }
            top = CompleteInspectorCard(top, y);
        }
        fieldScroll.SetContentHeight(top, !reflowingFields);
    }

    /// <summary>
    /// Keeps the name and ID together and places the portrait beside them when it fits.
    /// </summary>
    private int PlaceUnitIdentity(
        IEnumerable<ContentPackEditorField> fields,
        bool headquarters,
        float left,
        int top,
        float width,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        const int previewWidth = 224;
        const int gap = 20;
        int sidePreviewHeight =
            width >= 660
                ? PlaceIdentityImage(headquarters, left + width - previewWidth, top, previewWidth)
                : 0;
        float fieldWidth = sidePreviewHeight > 0 ? width - previewWidth - gap : width;
        int y = PlaceInspectorRows(
            fields.OrderBy(field =>
                field.MemberName switch
                {
                    "DisplayName" => 0,
                    "TypeID" => 1,
                    _ => 2,
                }
            ),
            left,
            top,
            fieldWidth,
            ref fieldIndex,
            ref labelIndex
        );
        if (width < 660)
            return y + PlaceIdentityImage(headquarters, left, y, Mathf.Min(previewWidth, width));
        return Mathf.Max(y, top + sidePreviewHeight);
    }

    /// <summary>
    /// Renders a small recognition image using the existing artwork compositor.
    /// </summary>
    private int PlaceIdentityImage(bool headquarters, float left, int y, float width)
    {
        if (!headquarters)
        {
            return string.IsNullOrWhiteSpace(selectedRecord.ImageAddress)
                ? 0
                : RenderPreview(selectedRecord.ImageAddress, width, 112, left, y);
        }
        ContentPackEditorField display = selectedRecord.GetField("DisplayImagePath");
        Texture2D icon = ResolveArtworkTexture(display);
        if (icon == null || !TryGetArtworkDimensions(display, out Vector2Int size))
            return 0;
        int imageWidth = Mathf.Min(size.x, Mathf.FloorToInt(width));
        int imageHeight = Mathf.CeilToInt(imageWidth * size.y / (float)size.x);
        int imageIndex = 0;
        PlaceArtworkComposition(
            "Headquarters",
            Mathf.RoundToInt(left),
            y,
            imageWidth,
            imageHeight,
            size,
            null,
            icon,
            Array.Empty<Texture2D>(),
            ref imageIndex
        );
        return imageHeight + 8;
    }

    /// <summary>
    /// Groups the selected ship's weapon mounts under their authored arcs.
    /// </summary>
    /// <param name="fields">The existing fields inside the ship's hardpoint groups.</param>
    private void RenderHardpoints(ContentPackEditorField[] fields)
    {
        collectionItems = fields
            .Select(ContentEditorContentSections.GetHardpointGroup)
            .Distinct()
            .ToArray();
        if (!collectionItems.Contains(selectedCollection))
            selectedCollection = collectionItems.FirstOrDefault();
        if (selectedCollection == null)
        {
            fieldScroll.SetContentHeight(0);
            return;
        }

        float width = fieldScroll.ScrollArea.ViewportWidth;
        int top = 6;
        int cardIndex = 0;
        int fieldIndex = 0;
        int labelIndex = 0;
        int mount = 0;
        if (collectionItems.Length > 1)
        {
            collectionDropdown.ClearOptions();
            string[] arcs = collectionItems
                .Select(item => (string)item.Element(nameof(HardpointGroup.Arc)))
                .ToArray();
            collectionDropdown.AddOptions(
                arcs.Select(
                        (arc, index) =>
                        {
                            if (string.IsNullOrWhiteSpace(arc))
                                return $"Group {index + 1}";
                            string caption = ContentPackEditorField.FormatName(arc);
                            return arcs.Count(other => other == arc) > 1
                                ? $"{caption} (group {index + 1})"
                                : caption;
                        }
                    )
                    .ToList()
            );
            collectionDropdown.SetValueWithoutNotify(
                Array.IndexOf(collectionItems, selectedCollection)
            );
            SetFormRect(
                (RectTransform)collectionDropdown.transform,
                _inspectorCardLeft,
                top,
                Mathf.Min(320, width - 8),
                34
            );
            collectionDropdown.gameObject.SetActive(true);
            top += 48;
        }

        foreach (
            IGrouping<XElement, ContentPackEditorField> group in fields
                .Where(field =>
                    ContentEditorContentSections.GetHardpointGroup(field) == selectedCollection
                )
                .GroupBy(field =>
                    field
                        .XmlElement.AncestorsAndSelf()
                        .FirstOrDefault(element =>
                            element.Name.LocalName == nameof(Hardpoint)
                            && element.Parent?.Parent == selectedCollection
                        )
                )
        )
        {
            string name = group.Key == null ? "Firing arc" : $"Hardpoint {++mount}";
            int y = BeginInspectorCard(ref cardIndex, "HardpointCard-" + name, top, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            y += PlaceLabel(name, labelIndex++, left, y, contentWidth, true);
            y = PlaceInspectorRows(
                group,
                left,
                y,
                contentWidth,
                ref fieldIndex,
                ref labelIndex,
                sectionDepth: (group.Key ?? selectedCollection)
                    .AncestorsAndSelf()
                    .TakeWhile(element => element != selectedRecord.Element)
                    .Count()
            );
            top = CompleteInspectorCard(top, y);
        }
        fieldScroll.SetContentHeight(top, !reflowingFields);
    }

    /// <summary>
    /// Lays out readable field pairs and gives lists and text areas the complete row.
    /// </summary>
    private int PlaceInspectorRows(
        IEnumerable<ContentPackEditorField> fields,
        float left,
        int y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        int sectionDepth = 0
    )
    {
        const int gap = 24;
        int columns = width >= 760 ? 2 : 1;
        float columnWidth = (width - gap * (columns - 1)) / columns;
        IReadOnlyList<string> previousSections = Array.Empty<string>();
        int column = 0;
        int rowHeight = 0;
        foreach (ContentPackEditorField field in fields)
        {
            IReadOnlyList<string> sections =
                sectionDepth == 0
                    ? field.SectionPath
                    : field.SectionPath.Skip(sectionDepth).ToArray();
            bool newSection = !sections.SequenceEqual(previousSections);
            bool fullRow = field.IsList || field.IsMultiline;
            if (newSection || fullRow)
            {
                y += rowHeight;
                column = rowHeight = 0;
            }
            if (newSection)
            {
                y = Mathf.CeilToInt(
                    PlaceSections(sections, previousSections, ref labelIndex, left, y, width)
                );
                previousSections = sections;
            }

            float fieldWidth = fullRow ? width : columnWidth;
            float x = left + column * (columnWidth + gap);
            bool stacked =
                field.IsMultiline || fieldWidth < 270 || field.IsList && fieldWidth < 460;
            int captionHeight = stacked
                ? PlaceLabel(
                    field.Caption,
                    labelIndex++,
                    x + 4,
                    y,
                    fieldWidth - 8,
                    false,
                    field.HelpText
                )
                : 0;
            rowHeight = Mathf.Max(
                rowHeight,
                captionHeight
                    + PlaceField(
                        field,
                        fieldIndex++,
                        x,
                        y + captionHeight,
                        fieldWidth,
                        stacked ? 0 : Mathf.Min(208, fieldWidth * 0.48f)
                    )
            );
            if (++column == columns || fullRow)
            {
                y += rowHeight;
                column = rowHeight = 0;
            }
        }
        return y + rowHeight;
    }

    /// <summary>
    /// Aligns officer and special forces ratings with their optional variances.
    /// </summary>
    private int PlaceSkillRatings(
        ContentPackEditorField[] fields,
        float left,
        int y,
        float width,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        width = Mathf.Min(width, 590);
        bool hasVariance = fields.Any(field =>
            field.MemberName.EndsWith("Variance", StringComparison.Ordinal)
        );
        float valueWidth = Mathf.Min(114, width * 0.24f);
        float baseX = left + width - valueWidth * (hasVariance ? 2 : 1);
        float varianceX = baseX + valueWidth;
        PlaceLabel("Base", labelIndex++, baseX + 4, y, valueWidth - 8, false);
        if (hasVariance)
            PlaceLabel("Variance", labelIndex++, varianceX + 4, y, valueWidth - 8, false);
        y += 32;

        HashSet<ContentPackEditorField> paired = new();
        foreach (ContentPackEditorField field in fields)
        {
            if (field.MemberName.EndsWith("Variance", StringComparison.Ordinal))
                continue;
            int captionHeight = PlaceLabel(
                field.Caption,
                labelIndex++,
                left + 4,
                y + 4,
                baseX - left - 12,
                false,
                field.HelpText
            );
            int rowHeight = PlaceField(field, fieldIndex++, baseX, y, valueWidth, 0, 48);
            string key =
                field.Group == "Ratings" ? field.Name.Replace(" ", string.Empty) : field.MemberName;
            ContentPackEditorField variance = fields.FirstOrDefault(candidate =>
                candidate.MemberName == key + "Variance"
            );
            if (variance != null)
            {
                rowHeight = Mathf.Max(
                    rowHeight,
                    PlaceField(variance, fieldIndex++, varianceX, y, valueWidth, 0, 48)
                );
                paired.Add(variance);
            }
            y += Mathf.Max(rowHeight, captionHeight + 8);
            paired.Add(field);
        }
        return PlaceInspectorRows(
            fields.Where(field => !paired.Contains(field)),
            left,
            y,
            width,
            ref fieldIndex,
            ref labelIndex
        );
    }
}
