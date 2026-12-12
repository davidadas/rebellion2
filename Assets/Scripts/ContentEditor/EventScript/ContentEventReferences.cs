using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Rebellion.Game.Scripting;
using Rebellion.Gameplay.Scripting;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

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
    private readonly Dictionary<string, IReadOnlyDictionary<string, Type>> triggerArguments = new(
        StringComparer.Ordinal
    );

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
    /// Returns the exact serialized arguments exposed by the trigger that owns this binding.
    /// </summary>
    /// <param name="binding">The trigger's binding block.</param>
    /// <param name="field">The schema declaration for its argument.</param>
    /// <returns>The argument choices shared by the runtime contract and the schema.</returns>
    internal IReadOnlyList<Entry> ForTriggerArgument(XElement binding, EventScriptField field) =>
        Arguments(binding.Parent.Parent)
            .Where(pair => field.Options.Contains(pair.Key))
            .Select(pair => new Entry(
                pair.Key,
                EventScriptNaming.Humanize(pair.Key)
                    + " · "
                    + EventScriptNaming.Humanize(pair.Value.Name)
            ))
            .OrderBy(entry => entry.Caption, StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Suggests existing aliases that are visible at the edited position.
    /// </summary>
    /// <param name="root">The event draft.</param>
    /// <param name="node">The block that reads a binding.</param>
    /// <param name="acceptsType">The optional test for the field's expected value type.</param>
    /// <returns>The available aliases in declaration order.</returns>
    internal IReadOnlyList<Entry> ForBindings(
        XElement root,
        XElement node,
        Func<Type, bool> acceptsType = null
    )
    {
        if (
            node.AncestorsAndSelf()
                .Any(element => element.Name == "ForEach" || element.Name == "Triggers")
        )
            return Array.Empty<Entry>();
        List<string> aliases = new();
        if (
            (string)root.Element("ForEach")?.Attribute("As") is { Length: > 0 } target
            && (acceptsType == null || acceptsType(typeof(ISceneNode)))
        )
            aliases.Add(target);

        Dictionary<string, Type> shared = null;
        foreach (
            XElement trigger in root.Element("Triggers")?.Elements() ?? Enumerable.Empty<XElement>()
        )
        {
            IReadOnlyDictionary<string, Type> arguments = Arguments(trigger);
            Dictionary<string, Type> current = new(StringComparer.Ordinal);
            foreach (
                XElement binding in trigger.Element("Bindings")?.Elements("Bind")
                    ?? Enumerable.Empty<XElement>()
            )
                if (
                    (string)binding.Attribute("As") is { Length: > 0 } alias
                    && (string)binding.Attribute("Argument") is { Length: > 0 } argument
                    && arguments.TryGetValue(argument, out Type valueType)
                )
                    current.TryAdd(alias, valueType);
            shared =
                shared == null
                    ? current
                    : shared
                        .Where(pair =>
                            current.TryGetValue(pair.Key, out Type type) && type == pair.Value
                        )
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        }
        if (shared != null)
            aliases.AddRange(
                shared
                    .Where(entry => acceptsType == null || acceptsType(entry.Value))
                    .Select(entry => entry.Key)
            );

        foreach (
            XElement binding in root.Element("Bindings")?.Elements("Bind")
                ?? Enumerable.Empty<XElement>()
        )
        {
            if (node.AncestorsAndSelf().Contains(binding))
                break;
            if (
                (string)binding.Attribute("As") is { Length: > 0 } alias
                && (acceptsType == null || acceptsType(DraftBindingType(binding)))
            )
                aliases.Add(alias);
        }
        return aliases
            .Distinct(StringComparer.Ordinal)
            .Select(alias => new Entry(alias, alias))
            .ToArray();
    }

    /// <summary>
    /// Reads the type exported by an event binding using the game's serialized definition.
    /// </summary>
    /// <param name="binding">The authored binding element.</param>
    /// <returns>The declared type, or null while the binding is incomplete or invalid.</returns>
    private static Type DraftBindingType(XElement binding)
    {
        if (binding.Elements().Count() != 1)
            return null;
        try
        {
            using XmlReader reader = binding.CreateReader();
            return GameBindingResolver.GetValueType(
                (GameBinding)new GameSerializer(typeof(GameBinding)).Deserialize(reader)
            );
        }
        catch (Exception exception)
            when (exception
                    is ArgumentException
                        or FormatException
                        or OverflowException
                        or InvalidDataException
                        or InvalidOperationException
                        or XmlException
            )
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a trigger's argument definitions from the registered serialized type and runtime matcher.
    /// </summary>
    /// <param name="trigger">The authored trigger.</param>
    /// <returns>The exported argument names and types.</returns>
    private IReadOnlyDictionary<string, Type> Arguments(XElement trigger)
    {
        string name = trigger.Name.LocalName;
        if (triggerArguments.TryGetValue(name, out IReadOnlyDictionary<string, Type> arguments))
            return arguments;
        Type type = SerializationMetadata
            .GetTypes(name)
            .FirstOrDefault(candidate =>
                !candidate.IsAbstract && typeof(GameTrigger).IsAssignableFrom(candidate)
            );
        arguments =
            type == null
                ? new Dictionary<string, Type>()
                : GameTriggerMatcher.GetBindingArguments(
                    (GameTrigger)Activator.CreateInstance(type)
                );
        triggerArguments.Add(name, arguments);
        return arguments;
    }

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
