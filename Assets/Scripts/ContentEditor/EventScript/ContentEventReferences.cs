using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

/// <summary>
/// Provides selectable, authored IDs for the event fields that reference known content.
/// </summary>
internal sealed class ContentEventReferences
{
    internal readonly struct Entry
    {
        internal string Id { get; }
        internal string Caption { get; }

        /// <summary>
        /// Pairs one authored identifier with its display caption.
        /// </summary>
        /// <param name="id">The exact stored value.</param>
        /// <param name="caption">The name shown to the author.</param>
        internal Entry(string id, string caption)
        {
            Id = id;
            Caption = caption;
        }
    }

    private readonly Dictionary<string, Dictionary<string, string>> byKind = new(
        StringComparer.Ordinal
    );
    private readonly Dictionary<string, string> names = new(StringComparer.Ordinal);

    /// <summary>
    /// Indexes the current project's named definitions and authored off-map locations.
    /// </summary>
    /// <param name="project">The project owning the edited event.</param>
    internal ContentEventReferences(ContentPackEditorProject project)
    {
        foreach (KeyValuePair<string, string> faction in project.GetFactionOptions())
            Add("Faction", faction.Key, faction.Value);

        foreach (KeyValuePair<string, string> trait in project.GetTraitOptions())
            Add("Trait", trait.Key, trait.Value);

        foreach (
            ContentPackEditorRecord record in project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
        )
        {
            foreach (ContentPackEditorRecord planet in record.Planets)
                Add("Planet", (string)planet.Element.Element("InstanceID"), planet.Name);
            switch (record.Kind)
            {
                case "Planet":
                case "Officer":
                    Add(record.Kind, (string)record.Element.Element("InstanceID"), record.Name);
                    break;
                case "CapitalShip":
                case "Starfighter":
                case "Regiment":
                case "SpecialForce":
                    Add("UnitType", (string)record.Element.Element("TypeID"), record.Name);
                    break;
                case "Building":
                    Add("BuildingType", (string)record.Element.Element("TypeID"), record.Name);
                    break;
                case "GameEvent":
                    Add("Event", (string)record.Element.Element("InstanceID"), record.Name);
                    foreach (
                        XElement destination in record.Element.Descendants("CreateOffMapLocation")
                    )
                        Add(
                            "Location",
                            (string)destination.Attribute("InstanceID"),
                            (string)destination.Attribute("DisplayName")
                        );
                    break;
            }
        }
    }

    /// <summary>
    /// Returns named suggestions for a scalar reference with a known identifier kind.
    /// </summary>
    /// <param name="owner">The owning block's element name.</param>
    /// <param name="field">The field's exact serialized name.</param>
    /// <returns>The available suggestions in display order.</returns>
    internal IReadOnlyList<Entry> For(string owner, string field)
    {
        string[] kinds = field switch
        {
            "TraitID" => new[] { "Trait" },
            "UnitTypeID" => new[] { "UnitType" },
            "BuildingTypeID" => new[] { "BuildingType" },
            "LocationInstanceID" or "DestinationInstanceID" or "ParentInstanceID" => new[]
            {
                "Planet",
                "Location",
            },
            "UnitInstanceID"
                when owner
                    is "UnitArrived"
                        or "SendUnits"
                        or "PlaceUnits"
                        or "IsOnMission"
                        or "IsInTransit"
                        or "IsAtLocation"
                        or "HasParent" => new[] { "Officer" },
            "NodeInstanceID"
            or "SubjectInstanceID"
            or "RelatedSubjectInstanceID"
            or "TargetInstanceID" => new[] { "Officer", "Planet", "Location" },
            "InstanceID" when owner == "SetNodeState" => new[] { "Officer", "Planet", "Location" },
            _ when field.EndsWith("FactionInstanceID", StringComparison.Ordinal) => new[]
            {
                "Faction",
            },
            _ when field.EndsWith("OfficerInstanceID", StringComparison.Ordinal) => new[]
            {
                "Officer",
            },
            _ when field.EndsWith("PlanetInstanceID", StringComparison.Ordinal) => new[]
            {
                "Planet",
            },
            _ when field.EndsWith("EventInstanceID", StringComparison.Ordinal) => new[] { "Event" },
            _ => Array.Empty<string>(),
        };
        return kinds
            .Where(byKind.ContainsKey)
            .SelectMany(kind => byKind[kind])
            .GroupBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(group => new Entry(group.Key, group.First().Value))
            .OrderBy(entry => entry.Caption, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Id, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Resolves a known identifier for a summary while retaining unknown authored IDs.
    /// </summary>
    /// <param name="id">The stored identifier.</param>
    /// <returns>The name or the exact identifier if unnamed.</returns>
    internal string NameOf(string id) =>
        id != null && names.TryGetValue(id, out string name) ? name : id;

    /// <summary>
    /// Records one authored identity under its reference kind.
    /// </summary>
    /// <param name="kind">The kind of identifier.</param>
    /// <param name="id">The exact identifier.</param>
    /// <param name="name">The human-readable label.</param>
    private void Add(string kind, string id, string name)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        if (!byKind.TryGetValue(kind, out Dictionary<string, string> entries))
        {
            entries = new Dictionary<string, string>(StringComparer.Ordinal);
            byKind.Add(kind, entries);
        }
        string caption = string.IsNullOrEmpty(name) ? id : name;
        entries.TryAdd(id, caption);
        names.TryAdd(id, caption);
    }
}
