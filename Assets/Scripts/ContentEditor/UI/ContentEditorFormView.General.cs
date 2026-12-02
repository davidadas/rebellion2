using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Content;
using Rebellion.Game.ShipComponents;
using UnityEngine;

public sealed partial class ContentEditorFormView
{
    [SerializeField]
    private RectTransform firingArcPanel;

    [SerializeField]
    private ContentEditorFiringArc firingArcEditor;

    private XElement selectedHardpoint;
    private XElement firingArcMount;
    private bool refreshHardpointPreview;

    /// <summary>
    /// Presents a capital ship's general settings in the same cards as its artwork.
    /// </summary>
    /// <param name="fields">The ship's editable general settings.</param>
    private void RenderCapitalShipGeneral(ContentPackEditorField[] fields)
    {
        float width = fieldScroll.ScrollArea.ViewportWidth;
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
            y =
                group.Key == "Identity"
                    ? PlaceShipIdentity(
                        group,
                        left,
                        y,
                        contentWidth,
                        ref fieldIndex,
                        ref labelIndex
                    )
                    : PlaceInspectorRows(
                        group,
                        left,
                        y,
                        contentWidth,
                        ref fieldIndex,
                        ref labelIndex
                    );
            top = CompleteInspectorCard(top, y);
        }
        fieldScroll.SetContentHeight(top, !reflowingFields);
    }

    /// <summary>
    /// Keeps the name and ID together and places the portrait beside them when it fits.
    /// </summary>
    private int PlaceShipIdentity(
        IEnumerable<ContentPackEditorField> fields,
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
                ? PlaceShipIdentityImage(left + width - previewWidth, top, previewWidth)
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
            return y + PlaceShipIdentityImage(left, y, Mathf.Min(previewWidth, width));
        return Mathf.Max(y, top + sidePreviewHeight);
    }

    private int PlaceShipIdentityImage(float left, int y, float width) =>
        string.IsNullOrWhiteSpace(selectedRecord.ImageAddress)
            ? 0
            : RenderPreview(selectedRecord.ImageAddress, width, 112, left, y);

    /// <summary>
    /// Measures the viewer from the window size before applying the editor's content zoom.
    /// </summary>
    private (RectInt Bounds, Vector2 Inset) MeasureHardpointViewer()
    {
        var pane = (RectTransform)fieldScroll.transform;
        float zoom = pane.parent.localScale.x;
        float displayScale = Mathf.Max(
            0.1f,
            pane.GetComponentInParent<Canvas>()?.rootCanvas.scaleFactor ?? 1f
        );
        int width = Mathf.RoundToInt(pane.rect.width * zoom);
        int height = Mathf.RoundToInt(pane.rect.height * zoom);
        const int gap = 12;
        const int inspectorPixels = 238;
        const int previewPixels = 365;
        int minimumInspector = Mathf.Max(340, Mathf.CeilToInt(inspectorPixels / displayScale));
        bool beside =
            Mathf.Min(width, pane.rect.width) >= 870
            && Mathf.Min(height, pane.rect.height) >= 320
            && width * displayScale >= inspectorPixels + previewPixels + gap * displayScale;
        int reservedWidth = beside
            ? Mathf.Clamp(
                Mathf.RoundToInt(width * 0.28f),
                minimumInspector,
                Mathf.Max(410, minimumInspector)
            ) + gap
            : 24;
        float zoomOut = Mathf.Max(0f, 1f - zoom);
        int viewerWidth = Mathf.RoundToInt((width - reservedWidth) * (1f - 0.42f * zoomOut) / zoom);
        int viewerHeight = Mathf.RoundToInt(
            (beside ? height : CompactHardpointViewerHeight(width, height))
                * (1f - 0.2f * zoomOut)
                / zoom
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
            .Entries.Select(element =>
                (Element: element, Component: ContentEditorContentSections.ReadHardpoint(element))
            )
            .ToArray();
        int selection = Array.FindIndex(mounts, mount => mount.Element == selectedHardpoint);
        if (selection < 0 && mounts.Length > 0)
            selection = 0;
        selectedHardpoint = selection < 0 ? null : mounts[selection].Element;
        Hardpoint selectedMount = selection < 0 ? null : mounts[selection].Component;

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

        ContentPackEditorRecord record = selectedRecord;
        int cardIndex = 0;
        int titleTop = docked ? 6 : viewerBottom + 8;
        int controlsTop = BeginInspectorCard(ref cardIndex, "HardpointSelection", titleTop, width);
        GetInspectorContentBounds(width, out float pickerLeft, out float pickerWidth);
        CollectionEditorView mountsView = PlaceCollectionEditor(
            0,
            controlsTop,
            pickerWidth,
            "Hardpoint",
            mounts
                .Select(
                    (mount, index) =>
                    {
                        WeaponData weapon = mount.Component.Weapon;
                        string name = ContentPackEditorField.FormatName(
                            weapon.WeaponType.ToString()
                        );
                        string battery = weapon.FiresIndependently
                            ? "Independent"
                            : mount.Component.BatteryArc.ToString();
                        return $"{index + 1}. {name} · {battery}";
                    }
                )
                .ToArray(),
            selection,
            "Add hardpoint",
            left: pickerLeft,
            compact: true
        );
        mountsView.Selected += value => SelectMarker(value);
        mountsView.AddRequested += () =>
        {
            if (!Commit())
                return;
            if (!modelPreview.BeginHullPlacement(position => AddMount(position)))
                AddMount(null);
        };
        mountsView.RemoveRequested += () =>
        {
            if (selection >= 0 && Commit())
                CollectionRemoveRequested?.Invoke(collection, selection);
        };

        if (firingArcMount != selectedHardpoint)
            modelPreview.PreviewWeaponRange(null);
        modelPreview.ShowComponents(
            mounts.Select(mount => mount.Component).ToArray(),
            selection,
            SelectPreviewMount,
            MovePreviewMount
        );
        int top = CompleteInspectorCard(titleTop, controlsTop + 78);
        XElement arcMount = selectedHardpoint;
        if (
            arcMount != null
            && selectedMount.Weapon.WeaponType
                is not (HardpointWeaponType.None or HardpointWeaponType.TractorBeam)
        )
        {
            int arcTop = BeginInspectorCard(ref cardIndex, "FiringArcsCard", top, width);
            GetInspectorContentBounds(width, out float arcLeft, out float arcWidth);
            firingArcPanel.gameObject.SetActive(true);
            firingArcEditor.Bind(
                selectedMount,
                firingArcMount != arcMount,
                coverage =>
                {
                    if (selectedRecord == record && selectedHardpoint == arcMount && Commit())
                        HardpointArcSubmitted?.Invoke(record, arcMount, coverage);
                },
                modelPreview.ShowFiringArcs
            );
            int arcHeight = firingArcEditor.Height;
            SetFormRect(firingArcPanel, arcLeft, arcTop, arcWidth, arcHeight);
            top = CompleteInspectorCard(top, arcTop + arcHeight);
        }
        else
            modelPreview.ShowFiringArcs(Array.Empty<FiringArcSector>(), -1);
        firingArcMount = arcMount;
        UpdateHardpointPlacementAction();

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
                    selectedMount.Weapon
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

        void AddMount(System.Numerics.Vector3? position)
        {
            if (record != selectedRecord)
                return;
            XElement entry = ContentEditorUnitFactory.CreateHardpoint(
                selectedMount?.BatteryArc ?? TacticalWeaponArc.Forward,
                selectedMount?.Weapon.FiresIndependently == true,
                position
            );
            selectedHardpoint = entry;
            CollectionAddRequested?.Invoke(collection, entry);
        }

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
}
