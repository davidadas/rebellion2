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
    private const int _componentToolbarHeight = 42;

    private enum ComponentFilter
    {
        All,
        Weapons,
        Systems,
    }

    private enum ComponentPanel
    {
        Banks,
        Arcs,
        Mount,
    }

    [SerializeField]
    private RectTransform firingArcPanel;

    [SerializeField]
    private ContentEditorFiringArc firingArcEditor;

    [SerializeField]
    private ScrollAreaLayout componentListScroll;

    [SerializeField]
    private ContentEditorCardView componentSettingsFrame;

    [SerializeField]
    private ContentEditorComponentRowView componentRowTemplate;

    [SerializeField]
    private Button addShipComponentButton;

    [SerializeField]
    private Button removeShipComponentButton;

    [SerializeField]
    private Button placeShipComponentButton;

    [SerializeField]
    private TMP_Dropdown componentFilterDropdown;

    [SerializeField]
    private Button[] componentPanelButtons;

    private SelectableListView<ContentEditorComponentRowView, string> componentList;
    private XElement[] listedComponents = Array.Empty<XElement>();
    private ComponentFilter componentFilter;
    private ComponentPanel componentPanel;
    private XElement selectedComponent;
    private bool SuperlaserSelected =>
        selectedComponent != null && selectedComponent == selectedRecord?.SuperlaserSettings;
    private int selectedWeaponBank;
    private XElement firingArcMount;
    private bool refreshShipPreview;

    internal (
        string ComponentID,
        int Index,
        int BankIndex,
        ContentEditorShipModelPreview.ViewState? View
    ) ComponentSelection =>
        (
            (string)selectedComponent?.Attribute(nameof(ShipComponent.ComponentID)),
            selectedRecord?.GetShipInspectorParts().ToList().IndexOf(selectedComponent) ?? -1,
            selectedWeaponBank,
            componentViewToRestore ?? modelPreview?.CurrentView
        );

    /// <summary>
    /// Binds the component list, filter, and editing commands.
    /// </summary>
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
        placeShipComponentButton.onClick.AddListener(ToggleComponentHullPlacement);
        for (int index = 0; index < componentPanelButtons.Length; index++)
        {
            var panel = (ComponentPanel)index;
            componentPanelButtons[index].onClick.AddListener(() => OpenComponentPanel(panel));
        }
    }

    /// <summary>
    /// Hides the component controls when leaving the Components tab.
    /// </summary>
    private void HideComponentsWorkspace()
    {
        componentListScroll.gameObject.SetActive(false);
        componentList?.Hide();
        componentFilterDropdown.gameObject.SetActive(false);
        addShipComponentButton.gameObject.SetActive(false);
        removeShipComponentButton.gameObject.SetActive(false);
        previewWeaponButton.gameObject.SetActive(false);
        placeShipComponentButton.gameObject.SetActive(false);
        componentSettingsFrame.gameObject.SetActive(false);
        HideComponentPanels();
    }

    /// <summary>
    /// Hides the hardpoint panel switches for selections without weapon settings.
    /// </summary>
    private void HideComponentPanels()
    {
        foreach (Button button in componentPanelButtons)
            button.gameObject.SetActive(false);
    }

    /// <summary>
    /// Switches the hardpoint inspector after resolving pending edits.
    /// </summary>
    /// <param name="panel">The panel to display.</param>
    /// <param name="next">The optional viewport action to run after switching.</param>
    private void OpenComponentPanel(ComponentPanel panel, Action next = null)
    {
        XElement component = selectedComponent;
        RequestNavigation(() =>
        {
            if (
                section != ContentEditorContentSections.ComponentsSection
                || component == null
                || component != selectedComponent
            )
                return;
            if (componentPanel != panel)
            {
                modelPreview.CancelArcDrawing();
                modelPreview.CancelHullPlacement();
                if (panel != ComponentPanel.Banks && modelPreview.RangeViewSelected)
                    modelPreview.ToggleRangeView();
                componentPanel = panel;
                RefreshSelectedComponent();
            }
            next?.Invoke();
        });
    }

    /// <summary>
    /// Opens the bank settings and switches between ship and range views.
    /// </summary>
    private void ToggleComponentRangeView() =>
        OpenComponentPanel(ComponentPanel.Banks, modelPreview.ToggleRangeView);

    /// <summary>
    /// Opens or closes direct arc editing in the preview.
    /// </summary>
    private void ToggleComponentArcEditing()
    {
        if (modelPreview.DrawingArc)
            modelPreview.ToggleArcDrawing();
        else
            OpenComponentPanel(ComponentPanel.Arcs, modelPreview.ToggleArcDrawing);
    }

    /// <summary>
    /// Starts or cancels placement of the selected component on the hull.
    /// </summary>
    private void ToggleComponentHullPlacement()
    {
        if (modelPreview.CancelHullPlacement())
            return;

        if (selectedComponent?.Name == nameof(Hardpoint))
            OpenComponentPanel(ComponentPanel.Mount, BeginHullPlacement);
        else
            RequestNavigation(BeginHullPlacement);

        void BeginHullPlacement()
        {
            if (!modelPreview.BeginHullPlacement())
                return;
            ScrollAreaView scroll = fieldScroll.ScrollArea;
            if (modelCard.transform.parent == scroll.ContentRoot)
            {
                RectInt bounds = UILayout.GetSourceRect(modelCard.RectTransform);
                scroll.RevealContentRect(
                    bounds.yMin,
                    Mathf.Min(bounds.height, scroll.ViewportHeight)
                );
            }
        }
    }

    /// <summary>
    /// Opens the add menu beside the component list.
    /// </summary>
    private void RequestAddShipComponent() =>
        AddShipComponentMenuRequested?.Invoke(addShipComponentButton);

    /// <summary>
    /// Selects an installed part from the filtered list.
    /// </summary>
    /// <param name="index">The index of the visible row.</param>
    private void SelectComponentRow(int index)
    {
        if ((uint)index < (uint)listedComponents.Length)
            SelectComponent(listedComponents[index]);
    }

    /// <summary>
    /// Applies the component filter after resolving pending edits.
    /// </summary>
    /// <param name="index">The selected filter option.</param>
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

    /// <summary>
    /// Checks whether an installed part belongs in the current list.
    /// </summary>
    /// <param name="component">The installed part's XML.</param>
    /// <returns>Whether the active filter includes the part.</returns>
    private bool MatchesComponentFilter(XElement component) =>
        componentFilter == ComponentFilter.All
        || IsWeapon(component) == (componentFilter == ComponentFilter.Weapons);

    /// <summary>
    /// Identifies the weapon rows in the equipment inspector.
    /// </summary>
    /// <param name="component">The installed part's XML.</param>
    /// <returns>Whether the row belongs under Weapons.</returns>
    private static bool IsWeapon(XElement component) =>
        component.Name.LocalName is nameof(Hardpoint) or nameof(Superlaser);

    /// <summary>
    /// Switches the inspector to an installed part after resolving pending edits.
    /// </summary>
    /// <param name="component">The requested component.</param>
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

    /// <summary>
    /// Updates the selected part, bank, and list filter together.
    /// </summary>
    /// <param name="component">The new selection, or null to clear it.</param>
    private void SelectShipComponent(XElement component)
    {
        if (selectedComponent != component)
        {
            selectedWeaponBank = 0;
            modelPreview.StopWeaponPreview();
        }
        if (component != null && !MatchesComponentFilter(component))
            componentFilter = IsWeapon(component)
                ? ComponentFilter.Weapons
                : ComponentFilter.Systems;
        selectedComponent = component;
    }

    /// <summary>
    /// Refreshes the inspector and reveals the top of the selected part's settings.
    /// </summary>
    private void RefreshSelectedComponent()
    {
        Refresh();
        if (
            componentFilterDropdown.GetComponentInParent<ContentEditorCardView>()?.transform.parent
            == fieldScroll.transform
        )
            fieldScroll.ScrollArea.AlignContentTop(0);
    }

    /// <summary>
    /// Requests removal and selects a remaining part after confirmation.
    /// </summary>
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
            ShipComponentRemoveRequested?.Invoke(
                ship,
                component,
                () =>
                {
                    XElement[] remaining = ship.GetShipInspectorParts()
                        .Where(MatchesComponentFilter)
                        .ToArray();
                    SelectShipComponent(
                        remaining.ElementAtOrDefault(Math.Min(previousIndex, remaining.Length - 1))
                    );
                    RefreshSelectedComponent();
                    PresentationChanged?.Invoke();
                }
            );
        });
    }

    /// <summary>
    /// Adds an unplaced part or lets the user choose its position on the hull.
    /// </summary>
    /// <param name="ship">The ship being edited.</param>
    /// <param name="kind">The component type chosen in the add menu.</param>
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
            if (selectedComponent?.Name == nameof(Hardpoint))
                componentPanel = ComponentPanel.Banks;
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
        const int inspectorPixels = 352;
        const int previewPixels = 320;
        float zoomOut = Mathf.Max(0f, 1f - zoom);
        int minimumInspector = Mathf.Max(
            Mathf.RoundToInt(416 - 96 * zoomOut),
            Mathf.CeilToInt(inspectorPixels / displayScale)
        );
        bool beside =
            Mathf.Min(height, pane.rect.height) >= 320
            && width * displayScale >= inspectorPixels + previewPixels + gap * displayScale;
        int reservedWidth = beside
            ? Mathf.Clamp(
                Mathf.RoundToInt(width * 0.36f),
                minimumInspector,
                Mathf.Max(520, minimumInspector)
            ) + gap
            : 24;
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
        listedComponents = record.GetShipInspectorParts().Where(MatchesComponentFilter).ToArray();
        if (!listedComponents.Contains(selectedComponent))
            SelectShipComponent(listedComponents.FirstOrDefault());
        int selection = Array.FindIndex(parts, part => part.Element == selectedComponent);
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
            hardpointSelected: selectedMount != null,
            showWeaponRange: banks.Count > 0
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
        var componentByElement = parts.ToDictionary(part => part.Element, part => part.Component);
        string[] labels = NumberDuplicateLabels(
            listedComponents.Select(part =>
                componentByElement.TryGetValue(part, out ShipComponent item)
                    ? DescribeComponent(item)
                    : "Superlaser"
            )
        );
        int selectedRow = Array.IndexOf(listedComponents, selectedComponent);
        Rect pane = ((RectTransform)fieldScroll.transform).rect;
        int paneHeight = Mathf.FloorToInt(pane.height);
        int maxRows = Mathf.Clamp((paneHeight - 460) / _componentRowHeight, 2, 5);
        int listHeight = Math.Clamp(listedComponents.Length, 1, maxRows) * _componentRowHeight;
        int installedHeight =
            6 + 2 * ContentEditorCardView.ContentInset + _componentToolbarHeight + listHeight + 18;
        bool pinPartsList = settingsInset.x > 0 && paneHeight >= installedHeight + 240;
        if (!pinPartsList)
        {
            if (settingsInset.y > 0)
                settingsInset.y = viewerBottom + 4;
            fieldScroll.SetViewportInset(settingsInset);
        }
        float width = pinPartsList
            ? pane.width - settingsInset.x
            : fieldScroll.ScrollArea.ViewportWidth;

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

        bool framedSettings = pinPartsList && selectedComponent != null;
        if (framedSettings)
        {
            const int inset = ContentEditorCardView.ContentInset;
            const int bottomMargin = 6;
            componentSettingsFrame.Begin(
                settingsInset.x + _inspectorCardLeft,
                top,
                width - _inspectorCardLeft * 2
            );
            componentSettingsFrame.Complete(paneHeight - top - bottomMargin);
            fieldScroll.SetViewportInset(
                new Vector2(settingsInset.x + inset, top + inset),
                new Vector2(_inspectorCardLeft + inset, bottomMargin + inset)
            );
        }
        else
        {
            componentSettingsFrame.gameObject.SetActive(false);
            if (pinPartsList)
                fieldScroll.SetViewportInset(new Vector2(settingsInset.x, top));
        }
        if (pinPartsList)
            top = 0;
        width = fieldScroll.ScrollArea.ViewportWidth;

        XElement partElement = selectedComponent;
        XElement arcMount = selectedMount == null ? null : partElement;
        if (partElement == null || selectedMount != null && componentPanel != ComponentPanel.Mount)
            modelPreview.ShowBounds(null, component: true, apply: null);
        placeShipComponentButton.gameObject.SetActive(
            component != null
                && (selectedMount == null || componentPanel == ComponentPanel.Mount)
                && modelPreview.HasModel
        );
        firingArcPanel.gameObject.SetActive(
            arcMount != null && componentPanel == ComponentPanel.Arcs
        );
        if (firingArcMount != arcMount)
            modelPreview.PreviewWeaponRange(null);
        modelPreview.ShowComponents(
            installed,
            selection,
            index => SelectComponent(parts[index].Element),
            (index, position, onHull) =>
                RequestNavigation(() =>
                {
                    if (record == selectedRecord)
                    {
                        SelectShipComponent(parts[index].Element);
                        ShipComponentMoved?.Invoke(
                            record,
                            selectedComponent,
                            position,
                            onHull ? "" : null
                        );
                    }
                }),
            selectedWeaponBank,
            ReportValidationError
        );

        if (arcMount != null)
        {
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
        }
        else
            modelPreview.ShowFiringArcs(Array.Empty<FiringArcSector>(), -1);
        firingArcMount = arcMount;
        UpdateComponentPlacementAction();

        if (
            (componentPanel != ComponentPanel.Banks || banks.Count == 0)
            && colorPickers.Count > 0
            && colorPickers[0].Field?.IsProjectileColor == true
        )
            colorPickers[0].Clear();
        if (selectedMount == null)
            HideComponentPanels();
        if (partElement != null)
            top = RenderComponentSettings(
                record,
                partElement,
                component,
                labels[selectedRow],
                top,
                width,
                framedSettings,
                ref cardIndex,
                ref fieldIndex,
                ref labelIndex
            );
        else
        {
            removeShipComponentButton.gameObject.SetActive(false);
            previewWeaponButton.gameObject.SetActive(false);
        }
        foreach (ContentEditorFieldView field in fieldViews.Skip(fieldIndex))
            field.Clear();
        foreach (ContentEditorCardView card in inspectorCards.Skip(cardIndex))
            card.gameObject.SetActive(false);
        fieldScroll.SetContentHeight(top, resetScroll && !reflowingFields);
    }

    /// <summary>
    /// Places the shared color picker for the bank's projectile.
    /// </summary>
    /// <param name="field">The projectile color field.</param>
    /// <param name="x">The left edge of the picker.</param>
    /// <param name="y">The top of the picker.</param>
    /// <param name="width">The available width.</param>
    /// <returns>The height used by the picker and its bottom margin.</returns>
    private int PlaceProjectileColor(ContentPackEditorField field, float x, float y, float width)
    {
        ContentEditorColorPickerView picker = GetColorPicker(0);
        Rect bounds = PrepareFormRect((RectTransform)picker.transform, x, y, width, 1);
        picker.Render(
            field,
            default,
            default,
            default,
            (submittedField, color) => SubmitField(submittedField, new[] { color }),
            HandleFieldChanged
        );
        return picker.SetLayout(bounds.x, bounds.y, bounds.width) + 8;
    }

    /// <summary>
    /// Binds the bank selector and collection commands for a hardpoint.
    /// </summary>
    /// <param name="ship">The record containing the mount.</param>
    /// <param name="mount">The hardpoint being edited.</param>
    /// <param name="banks">The banks in their authored order.</param>
    /// <param name="y">The top of the control.</param>
    /// <param name="left">The left edge of the control.</param>
    /// <param name="width">The available width.</param>
    /// <returns>The position below the bank selector.</returns>
    private int RenderWeaponBankPicker(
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
            removeCaption: "Remove bank",
            helpText: "A bank is one firing setup on this mount, with its own weapon type, range, and projectile."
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
        return y + Mathf.CeilToInt(((RectTransform)picker.transform).rect.height) + 12;
    }

    /// <summary>
    /// Lays out the installed-parts list and its filter and add controls.
    /// </summary>
    /// <param name="top">The top of the list card.</param>
    /// <param name="width">The available width.</param>
    /// <param name="labels">The names in filtered list order.</param>
    /// <param name="selected">The selected row index, or minus one.</param>
    /// <param name="listHeight">The height of the list viewport.</param>
    /// <param name="fixedLeft">The inset for a list pinned beside the viewer, or zero.</param>
    /// <param name="cardIndex">The next reusable card slot.</param>
    /// <param name="labelIndex">The next reusable heading slot.</param>
    /// <returns>The position below the list card.</returns>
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
        float addWidth =
            Mathf.Ceil(
                addShipComponentButton.GetComponentInChildren<TMP_Text>(true).GetPreferredValues().x
            ) + 38;
        bool stack = contentWidth - addWidth - 8 < 104;
        SetFormRect(
            (RectTransform)componentFilterDropdown.transform,
            left,
            y,
            stack ? contentWidth : contentWidth - addWidth - 8,
            34
        );
        componentFilterDropdown.gameObject.SetActive(true);
        componentFilterDropdown.SetValueWithoutNotify((int)componentFilter);
        SetFormRect(
            (RectTransform)addShipComponentButton.transform,
            stack ? left : left + contentWidth - addWidth,
            stack ? y + _componentToolbarHeight : y,
            stack ? contentWidth : addWidth,
            34
        );
        addShipComponentButton.gameObject.SetActive(true);
        y += _componentToolbarHeight * (stack ? 2 : 1);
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
        return bottom;
    }

    /// <summary>
    /// Lays out the settings for the selected part in its current panel.
    /// </summary>
    /// <param name="ship">The record containing the part.</param>
    /// <param name="part">The part's editable XML.</param>
    /// <param name="component">The part data read from that XML.</param>
    /// <param name="label">The displayed name of the part.</param>
    /// <param name="top">The top of the settings.</param>
    /// <param name="width">The available width.</param>
    /// <param name="framedSettings">Whether a fixed card already frames the settings viewport.</param>
    /// <param name="cardIndex">The next reusable card slot.</param>
    /// <param name="fieldIndex">The next reusable field slot.</param>
    /// <param name="labelIndex">The next reusable heading slot.</param>
    /// <returns>The position below the settings.</returns>
    private int RenderComponentSettings(
        ContentPackEditorRecord ship,
        XElement part,
        ShipComponent component,
        string label,
        int top,
        float width,
        bool framedSettings,
        ref int cardIndex,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        int y = framedSettings
            ? top
            : BeginInspectorCard(ref cardIndex, "SelectedComponentCard", top, width);
        GetInspectorContentBounds(width, out float left, out float contentWidth);
        const int gap = 8;
        int removeWidth =
            component != null
                ? Mathf.CeilToInt(
                    removeShipComponentButton
                        .GetComponentInChildren<TMP_Text>(true)
                        .GetPreferredValues()
                        .x
                ) + 24
                : 0;
        int previewWidth =
            modelPreview.Texture != null
            && (SuperlaserSelected || component is Hardpoint { Banks.Count: > 0 })
                ? 92
                : 0;
        int actionWidth =
            removeWidth + previewWidth + (removeWidth > 0 && previewWidth > 0 ? gap : 0);
        bool inlineActions = contentWidth >= actionWidth + 150 + gap;
        int headingHeight = PlaceLabel(
            label,
            labelIndex++,
            left,
            y,
            inlineActions ? contentWidth - actionWidth - gap : contentWidth,
            true
        );
        int actionTop = inlineActions ? y : y + headingHeight;
        float actionLeft = inlineActions ? left + contentWidth - actionWidth : left;
        previewWeaponButton.gameObject.SetActive(previewWidth > 0);
        if (previewWidth > 0)
            SetFormRect(
                (RectTransform)previewWeaponButton.transform,
                actionLeft,
                actionTop,
                previewWidth,
                34
            );
        removeShipComponentButton.gameObject.SetActive(removeWidth > 0);
        if (removeWidth > 0)
            SetFormRect(
                (RectTransform)removeShipComponentButton.transform,
                actionLeft + actionWidth - removeWidth,
                actionTop,
                removeWidth,
                34
            );
        y = Mathf.Max(y + headingHeight, actionTop + (actionWidth > 0 ? 34 : 0)) + gap;
        if (SuperlaserSelected)
        {
            y = Mathf.CeilToInt(
                PlaceInspectorRows(
                    ship.GetFields(part),
                    left,
                    y,
                    contentWidth,
                    ref fieldIndex,
                    ref labelIndex,
                    labelWidth: 144,
                    sectionDepth: 2
                )
            );
            return FinishSettings(y);
        }
        if (component is Hardpoint hardpoint)
        {
            float buttonWidth =
                (contentWidth - gap * (componentPanelButtons.Length - 1))
                / componentPanelButtons.Length;
            for (int index = 0; index < componentPanelButtons.Length; index++)
            {
                Button button = componentPanelButtons[index];
                SetFormRect(
                    (RectTransform)button.transform,
                    left + index * (buttonWidth + gap),
                    y,
                    buttonWidth,
                    34
                );
                ContentEditorArtworkWorkspace.SetSelected(button, (int)componentPanel == index);
                button.gameObject.SetActive(true);
            }
            y += 46;
            if (componentPanel == ComponentPanel.Banks)
            {
                y = RenderWeaponBankPicker(
                    ship,
                    part,
                    hardpoint.Banks is { } banks ? banks : Array.Empty<WeaponBank>(),
                    y,
                    left,
                    contentWidth
                );
                y = Mathf.CeilToInt(
                    PlaceInspectorRows(
                        ContentEditorContentSections.WeaponBankFields(
                            ship,
                            part,
                            hardpoint,
                            selectedWeaponBank
                        ),
                        left,
                        y,
                        contentWidth,
                        ref fieldIndex,
                        ref labelIndex,
                        labelWidth: 144,
                        sectionDepth: 2
                    )
                );
                return FinishSettings(y);
            }
            if (componentPanel == ComponentPanel.Arcs)
            {
                int arcHeight = firingArcEditor.Layout(contentWidth);
                SetFormRect(firingArcPanel, left, y, contentWidth, arcHeight);
                return FinishSettings(y + arcHeight);
            }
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
            compact: true,
            helpText: "Choose a named point in the ship model, or use Place on hull to set the position visually."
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
        y += Mathf.CeilToInt(((RectTransform)attachment.transform).rect.height) + 8;
        if (placeShipComponentButton.gameObject.activeSelf)
        {
            TMP_Text caption = placeShipComponentButton.GetComponentInChildren<TMP_Text>();
            int buttonWidth = Mathf.CeilToInt(caption.GetPreferredValues("Place on hull").x) + 24;
            SetFormRect(
                (RectTransform)placeShipComponentButton.transform,
                left,
                y,
                buttonWidth,
                34
            );
            y += 42;
        }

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

        bottom = RenderBounds(part, bottom, left, contentWidth, ref fieldIndex, ref labelIndex);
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
                "Facing (°)"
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
        return FinishSettings(bottom);

        int FinishSettings(int contentBottom) =>
            framedSettings ? contentBottom : CompleteInspectorCard(top, contentBottom);

        string GetAttachmentLabel(string node)
        {
            if (node.Length == 0)
                return component.Position.HasValue ? "Hull" : "Unplaced";
            if (node == ".")
                return "Model root";
            string name = node[(node.LastIndexOf('/') + 1)..];
            if (modelPreview.HasModel && modelPreview.GetModelNodePosition(node) == null)
                return "Missing: " + name;
            return
                modelNodes.Count(path =>
                    path == name || path.EndsWith("/" + name, StringComparison.Ordinal)
                ) > 1
                ? node
                : name;
        }
    }

    /// <summary>
    /// Adds ordinals to repeated names in their display order.
    /// </summary>
    /// <param name="names">The names before disambiguation.</param>
    /// <returns>The resulting captions in the same order.</returns>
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

    /// <summary>
    /// Uses the first bank's weapon type when naming a hardpoint in the list.
    /// </summary>
    /// <param name="component">The installed part being listed.</param>
    /// <returns>The component's display name.</returns>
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
        XElement[] parts = selectedRecord.GetShipInspectorParts().ToArray();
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
