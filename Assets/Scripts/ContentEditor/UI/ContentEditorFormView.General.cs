using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Content;
using Rebellion.Game.ShipComponents;
using UnityEngine;

public sealed partial class ContentEditorFormView
{
    private const int _independentWeapons = 4;

    [SerializeField]
    private RectTransform firingArcPanel;

    [SerializeField]
    private ContentEditorFiringArc firingArcEditor;

    private int hardpointBattery;
    private XElement selectedHardpoint;
    private XElement firingArcMount;
    private bool refreshHardpointPreview;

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
    /// Measures the viewer from the window size before applying the editor's content zoom.
    /// </summary>
    private (RectInt Bounds, Vector2 Inset) MeasureHardpointViewer()
    {
        var pane = (RectTransform)fieldScroll.transform;
        float zoom = pane.parent.localScale.x;
        int width = Mathf.RoundToInt(pane.rect.width * zoom);
        int height = Mathf.RoundToInt(pane.rect.height * zoom);
        const int gap = 12;
        bool beside =
            Mathf.Min(width, pane.rect.width) >= 870 && Mathf.Min(height, pane.rect.height) >= 320;
        int reservedWidth = beside
            ? Mathf.Clamp(Mathf.RoundToInt(width * 0.34f), 370, 495) + gap
            : 24;
        float cardScale = 1f / Mathf.Max(1f, zoom);
        int viewerWidth = Mathf.RoundToInt((width - reservedWidth) * cardScale);
        int viewerHeight = Mathf.RoundToInt(
            (beside ? height : CompactHardpointViewerHeight(width, height)) * cardScale
        );
        if (!beside)
            viewerWidth = Mathf.Min(viewerWidth, Mathf.FloorToInt(pane.rect.width) - 24);
        Vector2 inset =
            beside ? new Vector2(viewerWidth + gap, 0)
            : pane.rect.height >= 500 ? new Vector2(0, viewerHeight + gap)
            : Vector2.zero;
        return (new RectInt(0, 6, viewerWidth, viewerHeight - 6), inset);
    }

    /// <summary>
    /// Keeps the stacked preview proportional to the available window dimensions.
    /// </summary>
    /// <param name="width">The workspace width.</param>
    /// <param name="height">The workspace height.</param>
    /// <returns>The compact model card height.</returns>
    private static int CompactHardpointViewerHeight(int width, int height) =>
        Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(width * 0.47f, height * 0.62f)), 284, 426);

    private void ReturnModelViewerToForm()
    {
        Transform content = fieldScroll.ScrollArea.ContentRoot;
        if (modelCard != null && modelCard.transform.parent != content)
            modelCard.transform.SetParent(content, false);
        fieldScroll.SetViewportInset(Vector2.zero);
    }

    /// <summary>
    /// Edits installed mounts by their actual firing battery or independent firing mode.
    /// </summary>
    private void RenderHardpoints(bool resetScroll)
    {
        ContentPackEditorCollection collection = project.GetCollection(
            selectedRecord,
            selectedRecord.Element,
            ContentEditorContentSections.HardpointsSection
        );
        var mounts = collection
            .Entries.Select(
                (element, index) =>
                {
                    Hardpoint mount = ContentEditorContentSections.ReadHardpoint(element);
                    return (
                        Element: element,
                        Index: index,
                        Weapon: mount.Weapon,
                        Component: mount,
                        Battery: mount.Weapon.FiresIndependently
                            ? _independentWeapons
                            : (int)mount.BatteryArc
                    );
                }
            )
            .ToArray();
        foreach (var mount in mounts)
            if (mount.Element == selectedHardpoint)
                hardpointBattery = mount.Battery;

        (RectInt modelBounds, Vector2 settingsInset) = MeasureHardpointViewer();
        bool docked = settingsInset != Vector2.zero;
        if (docked)
        {
            if (modelCard.transform.parent != fieldScroll.transform)
                modelCard.transform.SetParent(fieldScroll.transform, false);
        }
        else
            ReturnModelViewerToForm();
        int viewerBottom = RenderModelCard(GetModelFields(), modelBounds, editingHardpoints: true);
        string battlefieldBackground = catalogs
            .FirstOrDefault(catalog =>
                catalog.DocumentRecord.Kind == nameof(TacticalCombatDefinition)
            )
            ?.DocumentRecord.Element.Element(nameof(TacticalCombatDefinition.BackgroundImagePath))
            ?.Value;
        modelPreview.SetCombatMapBackground(
            string.IsNullOrWhiteSpace(battlefieldBackground)
                ? null
                : assets?.GetTexture(battlefieldBackground)
        );
        if (settingsInset.y > 0)
            settingsInset.y = viewerBottom + 4;
        fieldScroll.SetViewportInset(settingsInset);
        float width = fieldScroll.ScrollArea.ViewportWidth;

        string[] batteries = Enum.GetNames(typeof(TacticalWeaponArc))
            .Select(name => name + " battery")
            .Append("Independent weapons")
            .Select((name, index) => $"{name} ({mounts.Count(mount => mount.Battery == index)})")
            .ToArray();
        var battery = mounts.Where(mount => mount.Battery == hardpointBattery).ToArray();
        int index = Array.FindIndex(battery, mount => mount.Element == selectedHardpoint);
        if (index < 0)
            index = 0;
        selectedHardpoint = battery.Length == 0 ? null : battery[index].Element;
        int cardIndex = 0;
        int titleTop = docked ? 6 : viewerBottom + 8;
        int controlsTop = BeginInspectorCard(ref cardIndex, "HardpointSelection", titleTop, width);
        GetInspectorContentBounds(width, out float pickerLeft, out float pickerWidth);
        CollectionEditorView batteriesView = PlaceCollectionEditor(
            0,
            controlsTop,
            pickerWidth,
            "Battery",
            batteries,
            hardpointBattery,
            left: pickerLeft,
            compact: true
        );
        batteriesView.Selected += value =>
        {
            if (Commit())
            {
                hardpointBattery = value;
                selectedHardpoint = null;
            }
            Refresh();
        };
        CollectionEditorView mountsView = PlaceCollectionEditor(
            1,
            controlsTop + 42,
            pickerWidth,
            "Hardpoint",
            battery
                .Select(mount =>
                    $"{ContentPackEditorField.FormatName(mount.Weapon.WeaponType.ToString())} (mount {mount.Index + 1})"
                )
                .ToArray(),
            index,
            "Add hardpoint",
            left: pickerLeft,
            compact: true
        );
        mountsView.Selected += value =>
        {
            if (Commit())
                selectedHardpoint = battery[value].Element;
            Refresh();
        };
        mountsView.AddRequested += () =>
        {
            if (!Commit())
                return;
            bool independent = hardpointBattery == _independentWeapons;
            XElement entry = ContentEditorUnitFactory.CreateHardpoint(
                independent ? TacticalWeaponArc.Forward : (TacticalWeaponArc)hardpointBattery,
                independent
            );
            selectedHardpoint = entry;
            CollectionAddRequested?.Invoke(collection, entry);
        };
        mountsView.RemoveRequested += () =>
        {
            if (Commit())
                CollectionRemoveRequested?.Invoke(collection, battery[index].Index);
        };

        ContentPackEditorRecord record = selectedRecord;
        if (firingArcMount != selectedHardpoint)
            modelPreview.PreviewWeaponRange(null);
        Hardpoint[] installed = mounts.Select(mount => mount.Component).ToArray();
        int selection = Array.FindIndex(mounts, mount => mount.Element == selectedHardpoint);
        modelPreview.ShowComponents(installed, selection, SelectPreviewMount, MovePreviewMount);
        UpdateHardpointPlacementAction();
        int top = CompleteInspectorCard(titleTop, controlsTop + 118);
        XElement arcMount = selectedHardpoint;
        if (
            arcMount != null
            && battery[index].Weapon.WeaponType
                is not (HardpointWeaponType.None or HardpointWeaponType.TractorBeam)
        )
        {
            const int arcHeight = 252;
            int arcTop = BeginInspectorCard(ref cardIndex, "FiringArcsCard", top, width);
            GetInspectorContentBounds(width, out float arcLeft, out float arcWidth);
            SetFormRect(firingArcPanel, arcLeft, arcTop, arcWidth, arcHeight);
            firingArcPanel.gameObject.SetActive(true);
            firingArcEditor.Bind(
                battery[index].Component,
                firingArcMount != arcMount,
                coverage =>
                {
                    if (selectedRecord == record && selectedHardpoint == arcMount && Commit())
                        HardpointArcSubmitted?.Invoke(record, arcMount, coverage);
                },
                modelPreview.ShowFiringArc
            );
            top = CompleteInspectorCard(top, arcTop + arcHeight);
        }
        else
            modelPreview.ShowFiringArc(null);
        firingArcMount = arcMount;

        void SelectPreviewMount(int index) => SelectMarker(index);

        void MovePreviewMount(int index, System.Numerics.Vector3 position)
        {
            if (SelectMarker(index, refresh: false))
                HardpointMoved?.Invoke(record, mounts[index].Element, position);
        }

        int fieldIndex = 0;
        if (selectedHardpoint != null)
        {
            int labelIndex = 0;
            int y = BeginInspectorCard(ref cardIndex, "HardpointCard", top, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            y = PlaceInspectorRows(
                ContentEditorContentSections.HardpointFields(
                    selectedRecord,
                    selectedHardpoint,
                    battery[index].Weapon
                ),
                left,
                y,
                contentWidth,
                ref fieldIndex,
                ref labelIndex,
                sectionDepth: 2
            );
            top = CompleteInspectorCard(top, y);
        }
        foreach (ContentEditorFieldView field in fieldViews.Skip(fieldIndex))
            field.Clear();
        fieldScroll.SetContentHeight(top, resetScroll && !reflowingFields);

        bool SelectMarker(int marker, bool refresh = true)
        {
            if (record != selectedRecord || !Commit())
                return false;
            selectedHardpoint = mounts[marker].Element;
            if (refresh)
                Refresh();
            return true;
        }
    }

    internal (int Index, ContentEditorModelPreview.ViewState? View) HardpointSelection =>
        (
            selectedHardpoint?.ElementsBeforeSelf().Count() ?? -1,
            hardpointViewToRestore ?? modelPreview?.CurrentView
        );

    /// <summary>
    /// Restores the selection from the corresponding mount in the rebuilt document.
    /// </summary>
    internal void RestoreHardpointSelection(
        (int Index, ContentEditorModelPreview.ViewState? View) selection
    )
    {
        if (selectedRecord == null)
            return;
        selectedHardpoint = project
            .GetCollection(
                selectedRecord,
                selectedRecord.Element,
                ContentEditorContentSections.HardpointsSection
            )
            .Entries.ElementAtOrDefault(selection.Index);
        hardpointViewToRestore = selection.View;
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
