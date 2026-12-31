using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class ContentEditorFormView
{
    private readonly Dictionary<ContentPackEditorRecord, XElement> layerCollections = new();
    private readonly Dictionary<(ContentPackEditorRecord, string), XElement> layerEntries = new();
    private readonly Dictionary<XElement, (string ID, string Caption)> layerCaptions = new();
    private ContentPackEditorField[][] authoredInterfaceElements;
    private ContentPackEditorField interfacePreviewContext;

    /// <summary>
    /// Applies current authored draw order to the editor's reused gameplay surface.
    /// </summary>
    /// <param name="root">The composed preview surface.</param>
    /// <param name="theme">The optional faction owning the preview.</param>
    private void ApplyInterfaceLayerOverrides(GameObject root, ContentPackEditorRecord theme = null)
    {
        InterfaceLayerBinding.Apply(
            root,
            ReadInterfaceLayers(GetInterfaceLayerManifest()),
            ReadInterfaceLayers(theme),
            restoreDefaults: true
        );
    }

    /// <summary>
    /// Finds the working manifest that owns controls shared by all factions.
    /// </summary>
    /// <returns>The working pack definition record.</returns>
    private ContentPackEditorRecord GetInterfaceLayerManifest() =>
        selectedRecord.Kind == nameof(ContentPack)
            ? selectedRecord
            : project
                .GetCatalogs()
                .FirstOrDefault(catalog => catalog.Document.Address == "Pack/pack.xml")
                ?.DocumentRecord;

    /// <summary>
    /// Reads the current draw order without waiting for a project save or reopen.
    /// </summary>
    /// <param name="record">The manifest or faction record holding the settings.</param>
    /// <returns>The authored entries, or null for the default order.</returns>
    private static IReadOnlyList<InterfaceLayer> ReadInterfaceLayers(
        ContentPackEditorRecord record
    ) =>
        record
            ?.Element.Element(nameof(ContentPackDefinition.InterfaceLayers))
            ?.Elements(nameof(InterfaceLayer))
            .Select(entry =>
                ContentDefinitionSerializer.DeserializeText<InterfaceLayer>(
                    entry.ToString(SaveOptions.DisableFormatting)
                )
            )
            .ToArray();

    /// <summary>
    /// Identifies Finder slots that display different tabs or commands across panels.
    /// </summary>
    /// <param name="binding">The rendered control's layer binding.</param>
    /// <returns>Whether the layer is shared by multiple controls.</returns>
    private static bool IsReusedFinderSlot(InterfaceLayerBinding binding) =>
        binding.TryGetComponent(out RawImage image)
        && image.GetComponentInParent<FinderWindowView>(true) is { } finder
        && (
            finder.GetTabIndex(image) >= 0
            || image.name.EndsWith("LayoutShipButtonImage", StringComparison.Ordinal)
            || image.name.EndsWith("LayoutFleetButtonImage", StringComparison.Ordinal)
        );

    /// <summary>
    /// Identifies the buttons and tabs in the Finder and Encyclopedia previews.
    /// </summary>
    /// <param name="binding">The rendered control's layer binding.</param>
    /// <returns>True for a button belonging to one of the Finder pages.</returns>
    private static bool IsFinderButton(InterfaceLayerBinding binding) =>
        binding.TryGetComponent<Button>(out _)
        && (
            binding.GetComponentInParent<FinderWindowView>(true) != null
            || binding.GetComponentInParent<EncyclopediaWindowView>(true) != null
        );

    /// <summary>
    /// Provides a draw-order field for the selected graphic without writing a default override.
    /// </summary>
    /// <param name="record">The editor record that owns the override.</param>
    /// <param name="binding">The actual rendered control's draw-order binding.</param>
    /// <returns>The draw-order field, or null when the layer does not belong to a single control.</returns>
    private ContentPackEditorField GetInterfaceLayerField(
        ContentPackEditorRecord record,
        InterfaceLayerBinding binding
    )
    {
        if (IsReusedFinderSlot(binding))
            return null;
        var (layer, attach) = GetInterfaceLayer(record, binding.ID);
        return ContentPackEditorField.CreateOptional(
            record,
            layer,
            nameof(InterfaceLayer.Order),
            typeof(int),
            "Draw order",
            attachOwner: attach,
            containerTypeOverride: typeof(InterfaceLayer),
            defaultValue: (binding.AppliedOrder ?? binding.DefaultOrder).ToString(
                CultureInfo.InvariantCulture
            )
        );
    }

    /// <summary>
    /// Finds the layer or prepares an override to attach on the first edit.
    /// </summary>
    /// <param name="record">The manifest or faction that owns the layer.</param>
    /// <param name="id">The identifier on the generated control.</param>
    /// <returns>The layer and its deferred attachment.</returns>
    private (XElement Layer, Action Attach) GetInterfaceLayer(
        ContentPackEditorRecord record,
        string id
    )
    {
        string member = nameof(ContentPackDefinition.InterfaceLayers);
        if (!layerCollections.TryGetValue(record, out XElement layers))
            layerCollections[record] = layers =
                record.Element.Element(member) ?? new XElement(member);
        if (!layerEntries.TryGetValue((record, id), out XElement layer))
            layerEntries[(record, id)] = layer =
                layers
                    .Elements(nameof(InterfaceLayer))
                    .FirstOrDefault(entry =>
                        (string)entry.Attribute(nameof(InterfaceLayer.ID)) == id
                    )
                ?? new XElement(
                    nameof(InterfaceLayer),
                    new XAttribute(nameof(InterfaceLayer.ID), id)
                );
        return (
            layer,
            () =>
            {
                if (layers.Parent == null)
                    record.Element.Add(layers);
                if (layer.Parent == null)
                    layers.Add(layer);
            }
        );
    }

    /// <summary>
    /// Discards the field bindings for the previous interface workspace.
    /// </summary>
    private void ClearInterfaceLayerFields()
    {
        layerCollections.Clear();
        layerEntries.Clear();
        layerCaptions.Clear();
    }

    /// <summary>
    /// Binds source-space coordinates and dimensions for a control with no dedicated layout.
    /// </summary>
    /// <param name="record">The pack or faction to edit.</param>
    /// <param name="binding">The rendered control and its authored identity.</param>
    /// <returns>The parent-local X, Y, width, and height fields.</returns>
    private ContentPackEditorField[] GetLayerBoundsFields(
        ContentPackEditorRecord record,
        InterfaceLayerBinding binding
    )
    {
        var (layer, attach) = GetInterfaceLayer(record, binding.ID);
        RectInt rect = binding.GetLayoutRect();
        ContentPackEditorField Field(string member, int value) =>
            ContentPackEditorField.CreateOptional(
                record,
                layer,
                member,
                typeof(int),
                attachOwner: attach,
                containerTypeOverride: typeof(InterfaceLayer),
                defaultValue: value.ToString(CultureInfo.InvariantCulture)
            );
        ContentPackEditorField[] fields =
        {
            Field(nameof(InterfaceLayer.X), rect.x),
            Field(nameof(InterfaceLayer.Y), rect.y),
            Field(nameof(InterfaceLayer.Width), Mathf.Max(1, rect.width)),
            Field(nameof(InterfaceLayer.Height), Mathf.Max(1, rect.height)),
        };
        string[] names = binding.ID.Split('/');
        string caption = string.Join(
            " / ",
            names
                .Skip(names.Length > 2 ? 1 : 0)
                .Where(name =>
                    name == names[^1]
                    || name is not ("ScrollRect" or "Viewport" or "Content" or "LayoutTemplates")
                )
                .Select(name =>
                    ContentPackEditorField.FormatName(
                        Uri.UnescapeDataString(name)
                            .Replace("Template", "")
                            .Replace("TextField", " text")
                    )
                )
        );
        layerCaptions[fields[0].Container] = (binding.ID, caption);
        return fields;
    }

    /// <summary>
    /// Keeps a button drawn with prefab artwork on the same layout as its themed counterpart.
    /// </summary>
    /// <param name="theme">The faction displaying the Finder window.</param>
    /// <param name="binding">The rendered slot without an authored image field.</param>
    /// <returns>The button's optional rectangle, or null for a control placed by its layer.</returns>
    private ContentPackEditorField[] GetFinderButtonBounds(
        ContentPackEditorRecord theme,
        InterfaceLayerBinding binding
    )
    {
        if (
            !binding.TryGetComponent(out RawImage image)
            || !image.TryGetComponent<Button>(out _)
            || image.GetComponentInParent<FinderWindowView>() == null
        )
            return null;
        RectInt rect = UILayout.GetSourceRect(image.rectTransform);
        string member;
        if (artworkWindowPreview.GetFinderTab(image) is { } source)
        {
            member = source.Button;
            theme = GetInterfaceThemes()
                .First(record =>
                    record.Element.Element(nameof(FactionTheme.FactionInstanceID))?.Value
                    == source.Faction
                );
            rect.position = Vector2Int.zero;
        }
        else
        {
            string path = image.GetComponent<ContentEditorThemeTextureBinding>()?.MemberPath;
            if (path == null)
                return null;
            member = path.Split('.')[^2];
        }
        XElement windows =
            theme.Element.Element(nameof(FactionTheme.StrategyWindows))
            ?? new XElement(nameof(FactionTheme.StrategyWindows));
        XElement settings =
            windows.Element(nameof(StrategyWindowsTheme.Finder))
            ?? new XElement(nameof(StrategyWindowsTheme.Finder));
        XElement owner = settings.Element(member) ?? new XElement(member);
        var fields = ContentEditorArtworkPlacement.CreateRectangleFields(
            theme,
            owner,
            nameof(WindowButtonImageTheme.SourceLayout),
            rect,
            () =>
            {
                if (windows.Parent == null)
                    theme.Element.Add(windows);
                if (settings.Parent == null)
                    windows.Add(settings);
                if (owner.Parent == null)
                    settings.Add(owner);
            }
        );
        string caption =
            member == nameof(FinderWindowTheme.SystemsButton)
                ? GetInterfaceScopeName(theme) + " tab"
                : ContentPackEditorField.FormatName(member);
        layerCaptions[fields[0].Container] = (binding.ID, caption);
        return fields;
    }

    /// <summary>
    /// Adds layout fields for the remaining controls, including whole scroll areas.
    /// </summary>
    /// <param name="surface">The preview subtree being edited.</param>
    /// <param name="record">The pack or faction that owns layout overrides.</param>
    /// <param name="selectedKey">The selected placement in the current scope.</param>
    private void BindRemainingInterfaceControls(
        Transform surface,
        ContentPackEditorRecord record,
        string selectedKey
    )
    {
        if (record == null || surface == null)
            return;
        var elements = authoredInterfaceElements.ToList();
        var declared = interfaceRegions
            .Where(region => region.Control != null)
            .Select(region => region.Control)
            .ToHashSet();
        foreach (
            var (binding, target, bounds) in BindLayerControls(
                surface,
                record,
                declared,
                selectedKey
            )
        )
        {
            int existing =
                target?.Field == null
                    ? -1
                    : elements.FindIndex(fields =>
                        fields.Any(field => SameField(field, target.Field))
                    );
            if (
                existing >= 0
                && !elements[existing]
                    .Any(field =>
                        field.Container != null && layerCaptions.ContainsKey(field.Container)
                    )
            )
                elements[existing] = elements[existing].Concat(bounds).ToArray();
            else
                elements.Add(bounds);
        }
        interfaceElements = elements.ToArray();
    }

    /// <summary>
    /// Binds each graphic to its placement fields across all visible instances of a prefab.
    /// </summary>
    /// <param name="surface">The preview surface.</param>
    /// <param name="record">The pack or faction to edit.</param>
    /// <param name="selectedKey">The control being edited in this scope.</param>
    /// <param name="declared">Controls already served by a dedicated layout region.</param>
    /// <returns>The additional controls to expose in the inspector.</returns>
    private IEnumerable<(
        InterfaceLayerBinding Layer,
        ContentEditorArtworkEditTarget Target,
        ContentPackEditorField[] Bounds
    )> BindLayerControls(
        Transform surface,
        ContentPackEditorRecord record,
        HashSet<RectTransform> declared,
        string selectedKey = null
    )
    {
        // A missing faction button falls back to the player's button. The tabs then edit
        // one rectangle unless a layer explicitly positions a particular slot.
        (string ID, string Faction) PlacementKey(InterfaceLayerBinding binding) =>
            !binding.HasAppliedBounds
            && artworkWindowPreview?.GetFinderTab(binding) is { Shared: true } tab
                ? (tab.Button, tab.Faction)
                : (binding.ID, null);

        foreach (
            var group in surface
                .GetComponentsInChildren<InterfaceLayerBinding>(true)
                .Where(binding =>
                    binding.ID != null
                    && !ContentEditorArtworkWindowPreview.IsListDetail(binding.transform, surface)
                    // A raw placement on an inactive slot would override the visible button's layout.
                    && (binding.gameObject.activeInHierarchy || !IsFinderButton(binding))
                    && (
                        binding.TryGetComponent<ScrollAreaView>(out _)
                        || binding.TryGetComponent<Graphic>(out _)
                        || binding.TryGetComponent<Selectable>(out _)
                        || binding.TryGetComponent<ScrollRect>(out _)
                    )
                )
                .GroupBy(PlacementKey)
        )
        {
            var controls = group
                .OrderByDescending(binding => binding.gameObject.activeInHierarchy)
                .ToArray();
            var binding = controls[0];
            if (controls.Any(item => declared.Contains((RectTransform)item.transform)))
                continue;
            // A dropdown's authored rectangle already moves its embedded list.
            if (
                binding.TryGetComponent<ScrollAreaView>(out _)
                && declared.Any(region => binding.transform.IsChildOf(region))
            )
                continue;
            // The same prefab contains separate report modes and both sides of a battle alert.
            if (
                selectedPage.InterfaceCategory
                    is "Advisor"
                        or "Combat"
                        or ContentEditorContentSections.CombatResultsCategory
                && !binding.gameObject.activeInHierarchy
            )
                continue;
            bool sharedBackground =
                binding.TryGetComponent<ContentTextureBinding>(out var texture)
                && !string.IsNullOrEmpty(texture.WindowBackgroundID)
                && interfaceSharedControls.Any(control =>
                    GetInterfaceBackgroundID(control.Fields[0]) == texture.WindowBackgroundID
                );
            if (sharedBackground)
            {
                if (record.Kind == "ContentPack")
                    continue;
                // The shared artwork and the faction placement are separate edits to the same image.
                if (binding.ID != selectedKey)
                {
                    yield return (binding, null, GetLayerBoundsFields(record, binding));
                    continue;
                }
            }
            // Repeated controls share one placement. The first visible instance may have
            // no artwork, for example when only one planet in the sector is destroyed.
            var targets = controls.Select(control =>
                control.GetComponent<ContentEditorArtworkEditTarget>()
            );
            var target = targets.FirstOrDefault(handle => handle?.Field != null);
            var existing = targets.FirstOrDefault(handle =>
                handle is { CanMove: true, CanResize: true }
            );
            // Explicit slot coordinates win over a button layout in the live window.
            bool slotBounds = binding.HasAppliedBounds && IsFinderButton(binding);
            // Keep the slot's coordinates separate from the other tab's shared artwork.
            if (slotBounds && artworkWindowPreview.GetFinderTab(binding) is { Shared: true })
                target?.Clear();
            if (!sharedBackground && existing != null && !slotBounds)
            {
                // Pooled instances with dynamic artwork use the same layout as the template.
                foreach (var control in controls.Where(item => item.gameObject.activeInHierarchy))
                {
                    var handle = control.GetComponent<ContentEditorArtworkEditTarget>();
                    if (handle is { CanMove: true, CanResize: true })
                        continue;
                    handle ??= control.gameObject.AddComponent<ContentEditorArtworkEditTarget>();
                    handle.BindRepeatedPlacement(existing, OpenWindowArtwork);
                }
                continue;
            }
            // A shared window can contain faction artwork. Its bounds must follow the
            // artwork's theme just like its draw order, including when dragged.
            var owner =
                record.Kind == nameof(ContentPack)
                && target?.Field?.Record is { Kind: nameof(FactionTheme) } theme
                    ? theme
                    : record;
            var buttonBounds = slotBounds ? null : GetFinderButtonBounds(owner, binding);
            var bounds = buttonBounds ?? GetLayerBoundsFields(owner, binding);
            var position = new ContentEditorArtworkPlacement(
                bounds[0],
                bounds[1],
                new(bounds[2], bounds[3])
            );
            foreach (var control in controls.Where(item => item.gameObject.activeInHierarchy))
            {
                var handle =
                    control.GetComponent<ContentEditorArtworkEditTarget>()
                    ?? control.gameObject.AddComponent<ContentEditorArtworkEditTarget>();
                handle.BindControlPlacement(
                    position,
                    OpenWindowArtwork,
                    position.Size,
                    useTopLeft: buttonBounds == null
                );
            }
            yield return (binding, sharedBackground ? null : target, bounds);
        }
    }
}
