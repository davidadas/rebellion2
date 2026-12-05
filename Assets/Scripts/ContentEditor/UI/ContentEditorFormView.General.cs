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

    internal (int Index, ContentEditorModelPreview.ViewState? View) HardpointSelection =>
        (
            selectedRecord?.GetShipHardpoints().ToList().IndexOf(selectedHardpoint) ?? -1,
            hardpointViewToRestore ?? modelPreview?.CurrentView
        );

    /// <summary>
    /// Measures the viewer from the window size before applying the editor's content zoom.
    /// </summary>
    /// <returns>The viewer bounds and the corresponding settings inset.</returns>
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

    /// <summary>
    /// Returns the viewer to the scrolling form and clears its fixed inset.
    /// </summary>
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
    /// <param name="resetScroll">Whether to reset the settings scroll position.</param>
    private void RenderHardpoints(bool resetScroll)
    {
        var mounts = ContentEditorContentSections.ReadShipHardpoints(selectedRecord);
        int selection = Array.FindIndex(mounts, mount => mount.Element == selectedHardpoint);
        if (selection < 0 && mounts.Length > 0)
            selection = 0;
        selectedHardpoint = selection < 0 ? null : mounts[selection].Element;
        Hardpoint selectedMount = selection < 0 ? null : mounts[selection].Component;
        WeaponData selectedBank = selectedMount?.Banks?.FirstOrDefault();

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
                catalog.DocumentRecord.Kind == nameof(SpaceCombatPresentation)
            )
            ?.DocumentRecord.Element.Element(nameof(SpaceCombatPresentation.BackgroundImagePath))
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
        XElement[] groups =
            record.ShipHardpointLayout?.Elements("HardpointGroup").ToArray()
            ?? Array.Empty<XElement>();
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
                        string name = ContentPackEditorField.FormatName(
                            (
                                mount.Component.Banks?.FirstOrDefault()?.WeaponType
                                ?? HardpointWeaponType.None
                            ).ToString()
                        );
                        int group = Array.IndexOf(groups, mount.Element.Parent);
                        string label = $"{index + 1}. {name}";
                        return group < 0
                            ? $"{label} · Independent"
                            : $"{label} · Group {group + 1}";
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
            if (selection < 0 || !Commit())
                return;
            HardpointRemoveRequested?.Invoke(record, mounts[selection].Element);
            selectedHardpoint = null;
            Refresh();
            PresentationChanged?.Invoke();
        };

        if (firingArcMount != selectedHardpoint)
            modelPreview.PreviewWeaponRange(null);
        modelPreview.ShowComponents(
            mounts.Select(mount => mount.Component).ToArray(),
            selection,
            SelectPreviewMount,
            MovePreviewMount
        );
        int pickerBottom = controlsTop + 78;
        XElement arcMount = selectedHardpoint;
        if (arcMount != null)
        {
            int selectedGroup = Array.IndexOf(groups, arcMount.Parent) + 1;
            string[] groupOptions = new[] { "Independent" }
                .Concat(groups.Select((_, index) => $"Group {index + 1}"))
                .Append("New firing group")
                .ToArray();
            CollectionEditorView groupView = PlaceCollectionEditor(
                1,
                pickerBottom,
                pickerWidth,
                "Firing group",
                groupOptions,
                selectedGroup,
                left: pickerLeft,
                compact: true
            );
            groupView.Selected += index =>
            {
                if (!Commit())
                    return;
                bool newGroup = index == groupOptions.Length - 1;
                HardpointGroupSubmitted?.Invoke(
                    record,
                    arcMount,
                    groups.ElementAtOrDefault(index - 1),
                    newGroup
                );
                Refresh();
                PresentationChanged?.Invoke();
            };
            pickerBottom += 42;
        }
        int top = CompleteInspectorCard(titleTop, pickerBottom);
        if (arcMount != null && selectedBank is { WeaponType: not HardpointWeaponType.None })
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
            float y = BeginInspectorCard(ref cardIndex, "HardpointCard", top, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            y = PlaceInspectorRows(
                ContentEditorContentSections.HardpointFields(
                    selectedRecord,
                    selectedHardpoint,
                    selectedMount
                ),
                left,
                y,
                contentWidth,
                ref fieldIndex,
                ref labelIndex,
                labelWidth: 136,
                sectionDepth: 2
            );
            top = CompleteInspectorCard(top, Mathf.CeilToInt(y));
        }
        foreach (ContentEditorFieldView field in fieldViews.Skip(fieldIndex))
            field.Clear();
        fieldScroll.SetContentHeight(top, resetScroll && !reflowingFields);

        void AddMount(System.Numerics.Vector3? position)
        {
            if (record != selectedRecord)
                return;
            XElement group =
                selectedHardpoint?.Parent is { } parent && parent.Name == "HardpointGroup"
                    ? parent
                    : null;
            selectedHardpoint = HardpointAddRequested?.Invoke(
                record,
                group,
                selectedMount?.FacingDegrees ?? 0,
                position
            );
            Refresh();
            PresentationChanged?.Invoke();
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

    /// <summary>
    /// Restores the selection from the corresponding mount in the rebuilt document.
    /// </summary>
    /// <param name="selection">The mount index and preview view to restore.</param>
    internal void RestoreHardpointSelection(
        (int Index, ContentEditorModelPreview.ViewState? View) selection
    )
    {
        if (selectedRecord == null)
            return;
        selectedHardpoint = selectedRecord.GetShipHardpoints().ElementAtOrDefault(selection.Index);
        hardpointViewToRestore = selection.View;
    }
}
