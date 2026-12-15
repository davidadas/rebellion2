using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;

public sealed partial class ContentEditorFormView
{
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
            .Where(entry =>
                int.TryParse(
                    (string)entry.Element(nameof(InterfaceLayer.Order)),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out _
                )
            )
            .Select(entry => new InterfaceLayer
            {
                ID = (string)entry.Attribute(nameof(InterfaceLayer.ID)),
                Order = (int)entry.Element(nameof(InterfaceLayer.Order)),
            })
            .ToArray();

    /// <summary>
    /// Provides a draw-order field for the selected graphic without writing a default override.
    /// </summary>
    /// <param name="record">The editor record that owns the override.</param>
    /// <param name="binding">The actual rendered control's draw-order binding.</param>
    /// <returns>The existing or optional draw-order field.</returns>
    private static ContentPackEditorField GetInterfaceLayerField(
        ContentPackEditorRecord record,
        InterfaceLayerBinding binding
    )
    {
        string member = nameof(ContentPackDefinition.InterfaceLayers);
        XElement layers = record.Element.Element(member) ?? new XElement(member);
        XElement layer =
            layers
                .Elements(nameof(InterfaceLayer))
                .FirstOrDefault(entry =>
                    (string)entry.Attribute(nameof(InterfaceLayer.ID)) == binding.ID
                )
            ?? new XElement(
                nameof(InterfaceLayer),
                new XAttribute(nameof(InterfaceLayer.ID), binding.ID),
                new XElement(
                    nameof(InterfaceLayer.Order),
                    binding.AppliedOrder ?? binding.DefaultOrder
                )
            );
        return ContentPackEditorField.CreateOptional(
            record,
            layer,
            nameof(InterfaceLayer.Order),
            typeof(int),
            "Draw order",
            attachOwner: () =>
            {
                if (layers.Parent == null)
                    record.Element.Add(layers);
                if (layer.Parent == null)
                    layers.Add(layer);
            },
            containerTypeOverride: typeof(InterfaceLayer)
        );
    }
}
