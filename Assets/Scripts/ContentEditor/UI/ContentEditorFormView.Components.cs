using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Content;
using Rebellion.Game.ShipComponents;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class ContentEditorFormView
{
    private const int _componentRowHeight = 36;
    private const int _componentToolbarHeight = 40;

    private enum ComponentFilter
    {
        All,
        Weapons,
        Systems,
    }

    [SerializeField]
    private RectTransform firingArcPanel;

    [SerializeField]
    private ContentEditorFiringArc firingArcEditor;

    [SerializeField]
    private ScrollAreaLayout componentListScroll;

    [SerializeField]
    private ContentEditorComponentRowView componentRowTemplate;

    [SerializeField]
    private Button addShipComponentButton;

    [SerializeField]
    private Button removeShipComponentButton;

    [SerializeField]
    private TMP_Dropdown componentFilterDropdown;

    private SelectableListView<ContentEditorComponentRowView, string> componentList;
    private XElement[] listedComponents = Array.Empty<XElement>();
    private ComponentFilter componentFilter;
    private XElement selectedComponent;
    private int selectedWeaponBank;
    private XElement firingArcMount;
    private bool refreshHardpointPreview;

    internal (
        string ComponentID,
        int Index,
        int BankIndex,
        ContentEditorShipModelPreview.ViewState? View
    ) ComponentSelection =>
        (
            (string)selectedComponent?.Attribute(nameof(ShipComponent.ComponentID)),
            selectedRecord?.GetShipComponents().ToList().IndexOf(selectedComponent) ?? -1,
            selectedWeaponBank,
            componentViewToRestore ?? modelPreview?.CurrentView
        );

    private void BindComponentsWorkspace()
    {
        componentList = new SelectableListView<ContentEditorComponentRowView, string>(
            componentListScroll.ScrollArea,
            componentRowTemplate,
            "Component",
            (row, _) => SelectComponentRow(row.Index),
            (row, _) => SelectComponentRow(row.Index),
            navigationScope: componentListScroll.transform,
            viewportOnly: true
        );
        componentFilterDropdown.ClearOptions();
        componentFilterDropdown.AddOptions(new List<string> { "All parts", "Weapons", "Systems" });
        componentFilterDropdown.onValueChanged.AddListener(ChangeComponentFilter);
        addShipComponentButton.onClick.AddListener(RequestAddShipComponent);
        removeShipComponentButton.onClick.AddListener(RemoveSelectedShipComponent);
    }

    private void HideComponentsWorkspace()
    {
        componentListScroll.gameObject.SetActive(false);
        componentList?.Hide();
        componentFilterDropdown.gameObject.SetActive(false);
        addShipComponentButton.gameObject.SetActive(false);
        removeShipComponentButton.gameObject.SetActive(false);
    }

    private void RequestAddShipComponent() =>
        AddShipComponentMenuRequested?.Invoke(addShipComponentButton);

    private void SelectComponentRow(int index)
    {
        if ((uint)index < (uint)listedComponents.Length)
            SelectComponent(listedComponents[index]);
    }

    private void ChangeComponentFilter(int index)
    {
        componentFilterDropdown.SetValueWithoutNotify((int)componentFilter);
        var filter = (ComponentFilter)index;
        if (filter == componentFilter)
            return;
        RequestNavigation(() =>
        {
            componentFilter = filter;
            if (selectedComponent != null && !MatchesComponentFilter(selectedComponent))
                SelectShipComponent(null);
            RefreshSelectedComponent();
        });
    }

    private bool MatchesComponentFilter(XElement component) =>
        componentFilter == ComponentFilter.All
        || (component.Name == nameof(Hardpoint)) == (componentFilter == ComponentFilter.Weapons);

    private void SelectComponent(XElement component)
    {
        ContentPackEditorRecord ship = selectedRecord;
        if (component == null || component == selectedComponent)
            return;
        RequestNavigation(() =>
        {
            if (ship == selectedRecord)
            {
                SelectShipComponent(component);
                RefreshSelectedComponent();
            }
        });
    }

    private void SelectShipComponent(XElement component)
    {
        if (selectedComponent != component)
            selectedWeaponBank = 0;
        if (component != null && !MatchesComponentFilter(component))
            componentFilter =
                component.Name == nameof(Hardpoint)
                    ? ComponentFilter.Weapons
                    : ComponentFilter.Systems;
        selectedComponent = component;
    }

    private void RefreshSelectedComponent()
    {
        Refresh();
        if (
            componentFilterDropdown.GetComponentInParent<ContentEditorCardView>()?.transform.parent
            == fieldScroll.transform
        )
            fieldScroll.ScrollArea.AlignContentTop(0);
    }

    private void RemoveSelectedShipComponent()
    {
        ContentPackEditorRecord ship = selectedRecord;
        XElement component = selectedComponent;
        if (component == null)
            return;
        RequestNavigation(() =>
        {
            if (ship != selectedRecord || component != selectedComponent)
                return;
            int previousIndex = Array.IndexOf(listedComponents, component);
            ShipComponentRemoveRequested?.Invoke(ship, component);
            XElement[] remaining = ship.GetShipComponents().Where(MatchesComponentFilter).ToArray();
            SelectShipComponent(
                remaining.ElementAtOrDefault(Math.Min(previousIndex, remaining.Length - 1))
            );
            RefreshSelectedComponent();
            PresentationChanged?.Invoke();
        });
    }

    internal void BeginAddShipComponent(ContentPackEditorRecord ship, string kind)
    {
        if (ship != selectedRecord || section != ContentEditorContentSections.ComponentsSection)
            return;

        float facing =
            ContentEditorContentSections
                .ReadShipHardpoints(ship)
                .FirstOrDefault(mount => mount.Element == selectedComponent)
                .Component?.FacingDegrees
            ?? 0;
        if (!modelPreview.BeginHullPlacement(position => RequestNavigation(() => Add(position))))
            Add(null);

        void Add(System.Numerics.Vector3? position)
        {
            if (ship != selectedRecord || section != ContentEditorContentSections.ComponentsSection)
                return;
            SelectShipComponent(ShipComponentAddRequested?.Invoke(ship, kind, position, facing));
            RefreshSelectedComponent();
            PresentationChanged?.Invoke();
        }
    }

    /// <summary>
    /// Measures the viewer from the window size before applying the editor's content zoom.
    /// </summary>
    /// <returns>The viewer bounds and the corresponding settings inset.</returns>
    private (RectInt Bounds, Vector2 Inset) MeasureShipViewer()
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
        const int inspectorPixels = 316;
        const int previewPixels = 320;
        int minimumInspector = Mathf.Max(340, Mathf.CeilToInt(inspectorPixels / displayScale));
        bool beside =
            Mathf.Min(height, pane.rect.height) >= 320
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
            (beside ? height : CompactShipViewerHeight(width, height))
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
    private static int CompactShipViewerHeight(int width, int height) =>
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
    /// Presents the installed parts, their placement, and the selected part's settings.
    /// </summary>
    /// <param name="resetScroll">Whether to reset the settings scroll position.</param>
    private void RenderComponents(bool resetScroll)
    {
        ContentPackEditorRecord record = selectedRecord;
        var parts = ContentEditorContentSections.ReadShipComponents(record);
        int selection = Array.FindIndex(parts, part => part.Element == selectedComponent);
        if (selection < 0)
            selection = Array.FindIndex(parts, part => MatchesComponentFilter(part.Element));
        SelectShipComponent(selection < 0 ? null : parts[selection].Element);
        ShipComponent component = selection < 0 ? null : parts[selection].Component;
        Hardpoint selectedMount = component as Hardpoint;
        IReadOnlyList<WeaponBank> banks = selectedMount?.Banks is { } installedBanks
            ? installedBanks
            : Array.Empty<WeaponBank>();
        selectedWeaponBank = Mathf.Clamp(selectedWeaponBank, 0, Mathf.Max(0, banks.Count - 1));

        (RectInt modelBounds, Vector2 settingsInset) = MeasureShipViewer();
        bool docked = settingsInset != Vector2.zero;
        if (docked)
        {
            if (modelCard.transform.parent != fieldScroll.transform)
                modelCard.transform.SetParent(fieldScroll.transform, false);
        }
        else
            ReturnModelViewerToForm();
        int viewerBottom = RenderModelCard(
            GetShipModelField(),
            modelBounds,
            editingComponents: true,
            weaponSelected: selectedMount != null
        );
        string battlefieldBackground = ContentEditorPresentation
            .GetNeutralThemeRecord(catalogs)
            ?.Element.Element(nameof(FactionTheme.SpaceCombat))
            ?.Element(nameof(SpaceCombatTheme.BackgroundImagePath))
            ?.Value;
        modelPreview.SetCombatMapBackground(
            string.IsNullOrWhiteSpace(battlefieldBackground)
                ? null
                : assets?.GetTexture(battlefieldBackground)
        );
        var visibleParts = parts.Where(part => MatchesComponentFilter(part.Element)).ToArray();
        listedComponents = visibleParts.Select(part => part.Element).ToArray();
        string[] labels = NumberDuplicateLabels(
            visibleParts.Select(part => DescribeComponent(part.Component))
        );
        int selectedRow = Array.IndexOf(listedComponents, selectedComponent);
        int listHeight = Math.Clamp(visibleParts.Length, 1, 4) * _componentRowHeight;
        int installedHeight =
            6 + 2 * ContentEditorCardView.ContentInset + _componentToolbarHeight + listHeight + 18;
        bool pinPartsList =
            settingsInset.x > 0
            && ((RectTransform)fieldScroll.transform).rect.height >= installedHeight + 240;
        if (pinPartsList)
            settingsInset.y = installedHeight;
        else if (settingsInset.y > 0)
            settingsInset.y = viewerBottom + 4;
        fieldScroll.SetViewportInset(settingsInset);
        float width = fieldScroll.ScrollArea.ViewportWidth;

        int cardIndex = 0;
        int fieldIndex = 0;
        int labelIndex = 0;
        ShipComponent[] installed = parts.Select(part => part.Component).ToArray();
        int top = RenderInstalledComponents(
            docked ? 6 : viewerBottom + 8,
            width,
            labels,
            selectedRow,
            listHeight,
            pinPartsList ? settingsInset.x : 0,
            ref cardIndex,
            ref labelIndex
        );

        XElement partElement = selectedComponent;
        XElement arcMount = selectedMount == null ? null : partElement;
        if (firingArcMount != arcMount)
            modelPreview.PreviewWeaponRange(null);
        modelPreview.ShowComponents(
            installed,
            selection,
            index => SelectComponent(parts[index].Element),
            (index, position) =>
                RequestNavigation(() =>
                {
                    if (record == selectedRecord)
                    {
                        SelectShipComponent(parts[index].Element);
                        ShipComponentMoved?.Invoke(record, selectedComponent, position, null);
                    }
                }),
            selectedWeaponBank,
            ReportValidationError
        );

        if (partElement != null)
            top = RenderComponentSettings(
                record,
                partElement,
                component,
                labels[selectedRow],
                top,
                width,
                ref cardIndex,
                ref fieldIndex,
                ref labelIndex
            );

        if (arcMount != null && banks.Any(bank => bank.WeaponType != HardpointWeaponType.None))
        {
            int arcTop = BeginInspectorCard(ref cardIndex, "FiringArcsCard", top, width);
            GetInspectorContentBounds(width, out float arcLeft, out float arcWidth);
            firingArcPanel.gameObject.SetActive(true);
            firingArcEditor.Bind(
                selectedMount,
                firingArcMount != arcMount,
                coverage =>
                {
                    if (
                        selectedRecord != record
                        || selectedComponent != arcMount
                        || HardpointArcSubmitted == null
                        || !CommitFieldDrafts()
                    )
                        return false;
                    HardpointArcSubmitted.Invoke(record, arcMount, coverage);
                    return true;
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
        UpdateComponentPlacementAction();

        if (selectedMount != null && banks.Count > 0)
        {
            int y = BeginInspectorCard(ref cardIndex, "WeaponBankSettingsCard", top, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            y += PlaceLabel("Bank settings", labelIndex++, left, y, contentWidth, true);
            y = Mathf.CeilToInt(
                PlaceInspectorRows(
                    ContentEditorContentSections.WeaponBankFields(
                        record,
                        partElement,
                        selectedMount,
                        selectedWeaponBank
                    ),
                    left,
                    y,
                    contentWidth,
                    ref fieldIndex,
                    ref labelIndex,
                    labelWidth: 136,
                    sectionDepth: 2
                )
            );
            top = CompleteInspectorCard(top, y);
        }
        foreach (ContentEditorFieldView field in fieldViews.Skip(fieldIndex))
            field.Clear();
        fieldScroll.SetContentHeight(top, resetScroll && !reflowingFields);
    }

    private void RenderWeaponBankPicker(
        ContentPackEditorRecord ship,
        XElement mount,
        IReadOnlyList<WeaponBank> banks,
        int y,
        float left,
        float width
    )
    {
        CollectionEditorView picker = PlaceCollectionEditor(
            1,
            y,
            width,
            "Weapon bank",
            NumberDuplicateLabels(
                banks.Select(bank => ContentPackEditorField.FormatName(bank.WeaponType.ToString()))
            ),
            selectedWeaponBank,
            addCaption: "Add bank",
            left: left,
            compact: true,
            emptyCaption: "No weapon banks",
            removeCaption: "Remove bank"
        );
        picker.Selected += index =>
        {
            picker.SetSelectionWithoutNotify(selectedWeaponBank);
            RequestNavigation(() =>
            {
                if (ship != selectedRecord || mount != selectedComponent)
                    return;
                selectedWeaponBank = index;
                Refresh();
            });
        };
        picker.AddRequested += () =>
            RequestNavigation(() =>
            {
                if (
                    ship != selectedRecord
                    || mount != selectedComponent
                    || CollectionAddRequested == null
                )
                    return;
                var collection = new ContentPackEditorCollection(
                    ship,
                    mount,
                    nameof(Hardpoint.Banks)
                );
                selectedWeaponBank = collection.Entries.Count;
                CollectionAddRequested.Invoke(collection, null);
            });
        picker.RemoveRequested += () =>
            RequestNavigation(() =>
            {
                if (ship == selectedRecord && mount == selectedComponent)
                    CollectionRemoveRequested?.Invoke(
                        new ContentPackEditorCollection(ship, mount, nameof(Hardpoint.Banks)),
                        selectedWeaponBank
                    );
            });
    }

    private int RenderInstalledComponents(
        int top,
        float width,
        string[] labels,
        int selected,
        int listHeight,
        float fixedLeft,
        ref int cardIndex,
        ref int labelIndex
    )
    {
        int y = BeginInspectorCard(
            ref cardIndex,
            "InstalledComponentsCard",
            top,
            width,
            fixedLeft > 0 ? fieldScroll.transform : null
        );
        GetInspectorContentBounds(width, out float left, out float contentWidth);
        float addWidth = Mathf.Min(152, contentWidth * 0.54f);
        SetFormRect(
            (RectTransform)componentFilterDropdown.transform,
            left,
            y,
            contentWidth - addWidth - 8,
            32
        );
        componentFilterDropdown.gameObject.SetActive(true);
        componentFilterDropdown.SetValueWithoutNotify((int)componentFilter);
        SetFormRect(
            (RectTransform)addShipComponentButton.transform,
            left + contentWidth - addWidth,
            y,
            addWidth,
            32
        );
        addShipComponentButton.gameObject.SetActive(true);
        y += _componentToolbarHeight;
        if (labels.Length == 0)
        {
            componentList.Hide();
            componentListScroll.gameObject.SetActive(false);
            PlaceLabel(
                componentFilter switch
                {
                    ComponentFilter.Weapons => "No weapons installed.",
                    ComponentFilter.Systems => "No systems installed.",
                    _ => "Add a component to equip this ship.",
                },
                labelIndex++,
                left,
                y,
                contentWidth,
                false
            );
        }
        else
        {
            SetFormRect(
                (RectTransform)componentListScroll.transform,
                left,
                y,
                contentWidth,
                listHeight
            );
            componentListScroll.gameObject.SetActive(true);
            componentList.Render(
                labels,
                labels.Length * _componentRowHeight,
                _componentRowHeight,
                false,
                _componentRowHeight,
                (row, label, index) => row.Render(label, index, index == selected),
                (_, index) => index == selected
            );
        }
        RectTransform card = activeInspectorCard.RectTransform;
        int bottom = CompleteInspectorCard(top, y + listHeight);
        if (fixedLeft <= 0)
            return bottom;

        RectInt rect = UILayout.GetSourceRect(card);
        UILayout.SetSourceRect(
            card,
            rect.x + Mathf.RoundToInt(fixedLeft),
            rect.y,
            rect.width,
            rect.height
        );
        return 6;
    }

    private int RenderComponentSettings(
        ContentPackEditorRecord ship,
        XElement part,
        ShipComponent component,
        string label,
        int top,
        float width,
        ref int cardIndex,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        int y = BeginInspectorCard(ref cardIndex, "SelectedComponentCard", top, width);
        GetInspectorContentBounds(width, out float left, out float contentWidth);
        const int removeWidth = 76;
        PlaceLabel(label, labelIndex++, left, y, contentWidth - removeWidth - 8, true);
        SetFormRect(
            (RectTransform)removeShipComponentButton.transform,
            left + contentWidth - removeWidth,
            y,
            removeWidth,
            32
        );
        removeShipComponentButton.gameObject.SetActive(true);
        y += 40;
        if (component is Hardpoint hardpoint)
        {
            RenderWeaponBankPicker(
                ship,
                part,
                hardpoint.Banks is { } banks ? banks : Array.Empty<WeaponBank>(),
                y,
                left,
                contentWidth
            );
            y += 84;
        }

        string attached = component.ModelNodePath ?? "";
        IReadOnlyList<string> modelNodes = modelPreview.ModelNodePaths;
        string[] nodes = new[] { "" }.Concat(modelNodes).Append(attached).Distinct().ToArray();
        int selected = Array.IndexOf(nodes, attached);
        CollectionEditorView attachment = PlaceCollectionEditor(
            0,
            y,
            contentWidth,
            "Attach to",
            nodes.Select(GetAttachmentLabel).ToArray(),
            selected,
            left: left,
            compact: true
        );
        attachment.name = "ComponentAttachment";
        attachment.Selected += index =>
        {
            attachment.SetSelectionWithoutNotify(selected);
            if (index != selected)
                RequestNavigation(() =>
                {
                    if (selectedRecord != ship || selectedComponent != part)
                        return;
                    string node = nodes[index];
                    var point =
                        node.Length == 0
                            ? component.Position ?? modelPreview.GetModelNodePosition(attached)
                            : modelPreview.GetModelNodePosition(node);
                    if (point != null || node.Length == 0)
                        ShipComponentMoved?.Invoke(ship, part, point, node);
                });
        };
        y += 44;

        ContentPackEditorField modelField = ContentEditorContentSections.ShipComponentField(
            ship,
            part,
            nameof(ShipComponent.ModelPath),
            typeof(string),
            caption: "Component model"
        );
        int bottom =
            y
            + PlaceField(
                modelField,
                fieldIndex++,
                left,
                y,
                contentWidth,
                labelWidth: 122,
                compact: true
            );
        if (!string.IsNullOrWhiteSpace(modelField.Value))
            bottom = PlaceClearFieldAction(modelField, "Remove model", left, bottom, contentWidth);

        foreach (
            ContentPackEditorField field in ContentEditorContentSections.ShipComponentFields(
                ship,
                part,
                component
            )
        )
            bottom += PlaceField(
                field,
                fieldIndex++,
                left,
                bottom,
                contentWidth,
                labelWidth: Mathf.Min(122, contentWidth * 0.52f),
                height: 44,
                compact: true
            );
        if (component is Hardpoint)
        {
            var facing = ContentEditorContentSections.ShipComponentField(
                ship,
                part,
                nameof(Hardpoint.FacingDegrees),
                typeof(float),
                "0",
                "Facing (degrees)"
            );
            bottom += PlaceField(
                facing,
                fieldIndex++,
                left,
                bottom,
                contentWidth,
                labelWidth: 122,
                height: 44,
                compact: true
            );
            bottom = Mathf.CeilToInt(
                PlaceInspectorRows(
                    ContentEditorContentSections.TurretFields(ship, part),
                    left,
                    bottom,
                    contentWidth,
                    ref fieldIndex,
                    ref labelIndex,
                    labelWidth: 136,
                    sectionDepth: 3
                )
            );
        }
        return CompleteInspectorCard(top, bottom);

        string GetAttachmentLabel(string node)
        {
            if (node.Length == 0)
                return component.Position.HasValue ? "Hull" : "Unplaced";
            if (node == ".")
                return "Model root";
            string name = node[(node.LastIndexOf('/') + 1)..];
            if (modelPreview.Texture != null && !modelNodes.Contains(node))
                return "Missing: " + name;
            return
                modelNodes.Count(path =>
                    path == name || path.EndsWith("/" + name, StringComparison.Ordinal)
                ) > 1
                ? node
                : name;
        }
    }

    private static string[] NumberDuplicateLabels(IEnumerable<string> names)
    {
        string[] labels = names.ToArray();
        var totals = labels.ToLookup(label => label, StringComparer.Ordinal);
        var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int index = 0; index < labels.Length; index++)
        {
            string label = labels[index];
            if (totals[label].Count() == 1)
                continue;
            int ordinal = ordinals.GetValueOrDefault(label) + 1;
            ordinals[label] = ordinal;
            labels[index] = $"{label} {ordinal}";
        }
        return labels;
    }

    private static string DescribeComponent(ShipComponent component) =>
        ContentPackEditorField.FormatName(
            component is Hardpoint mount
            && mount.Banks?.FirstOrDefault()?.WeaponType is { } weapon
            && weapon != HardpointWeaponType.None
                ? weapon.ToString()
                : component.GetType().Name
        );

    /// <summary>
    /// Restores the selection from the corresponding component in the rebuilt document.
    /// </summary>
    /// <param name="selection">The installed part, bank, and preview view to restore.</param>
    internal void RestoreComponentSelection(
        (
            string ComponentID,
            int Index,
            int BankIndex,
            ContentEditorShipModelPreview.ViewState? View
        ) selection
    )
    {
        if (selectedRecord == null)
            return;
        XElement[] parts = selectedRecord.GetShipComponents().ToArray();
        selectedComponent =
            (
                selection.ComponentID == null
                    ? null
                    : parts.FirstOrDefault(part =>
                        (string)part.Attribute(nameof(ShipComponent.ComponentID))
                        == selection.ComponentID
                    )
            ) ?? parts.ElementAtOrDefault(selection.Index);
        selectedWeaponBank = selection.BankIndex;
        componentViewToRestore = selection.View;
    }
}
