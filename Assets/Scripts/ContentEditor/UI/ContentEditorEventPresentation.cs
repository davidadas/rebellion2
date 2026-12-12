using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Gives event blocks readable names and resolves suggestions from the current authored pack.
/// </summary>
internal static class ContentEditorEventPresentation
{
    /// <summary>
    /// Describes a schema choice as an authoring command or block.
    /// </summary>
    /// <param name="name">The authored element or enum value.</param>
    /// <returns>The visible choice caption.</returns>
    internal static string Caption(string name) =>
        name switch
        {
            "At" => "At a campaign tick",
            "Every" => "Repeat at a fixed interval",
            "RandomDelay" => "At a random campaign tick",
            "RandomInterval" => "Repeat at a random interval",
            "After" => "After another event",
            "AfterAll" => "After all selected events",
            "AfterAny" => "After any selected event",
            "UnitArrived" => "A unit arrives",
            "PlanetOwnershipChanged" => "A planet changes hands",
            "MissionCompleted" => "A mission finishes",
            "MissionStarted" => "A mission starts",
            "IsActive" => "A game object is active",
            "IsCaptured" => "An officer is captured",
            "IsKilled" => "An officer is dead",
            "IsInTransit" => "A unit is traveling",
            "HasEventActivated" => "An event has already run",
            "SendMessage" => "Send a message",
            "If" => "Branch on conditions",
            "All" => "All of these",
            "Any" => "Any of these",
            "Not" => "Invert a condition",
            "ForEach" => "One schedule per target",
            "Until" => "Stop repeating when",
            _ => ContentPackEditorField.FormatName(name),
        };

    /// <summary>
    /// Names fields by their role in the event rather than their serialized identifiers.
    /// </summary>
    /// <param name="block">The owning authored block.</param>
    /// <param name="name">The authored field name.</param>
    /// <returns>The visible field caption.</returns>
    internal static string FieldCaption(string block, string name) =>
        (block, name) switch
        {
            ("At", "Tick") => "Campaign tick",
            ("Every", "Ticks") => "Ticks between activations",
            ("SendMessage", "Type") => "Message category",
            ("SendMessage", "RecipientFactionInstanceID") => "Recipient faction",
            ("SendMessage", "SubjectInstanceID") => "Message subject character or object",
            (_, "MaximumActivations") => "Maximum times this event can run",
            (_, "InitialDelayTicks") => "Initial delay (ticks)",
            (_, "MinimumTicks") => "Minimum ticks",
            (_, "MaximumTicks") => "Maximum ticks",
            (_, "DelayTicks") => "Ticks to wait after activation",
            ("CreateOffMapLocation", "InstanceID") => "Location ID",
            ("SetNodeState", "InstanceID") => "Game object",
            (_, "InstanceID") => "Instance ID",
            (_, "NodeInstanceID") => "Game object",
            (_, "DestinationInstanceID") => "Destination",
            (_, "SourceEventInstanceID") => "Event that produced the result",
            _ => ContentPackEditorField.FormatName(
                name.EndsWith("InstanceID", StringComparison.Ordinal) ? name[..^10] : name
            ),
        };

    /// <summary>
    /// Indexes named authored objects for event pickers without scanning the active game.
    /// </summary>
    /// <param name="project">The open content project.</param>
    /// <param name="eventRecord">The event being edited.</param>
    /// <returns>The available instance ID choices keyed by object kind.</returns>
    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> GetReferences(
        ContentPackEditorProject project,
        ContentPackEditorRecord eventRecord
    )
    {
        Dictionary<string, string> units = new(StringComparer.Ordinal);
        Dictionary<string, string> officers = new(StringComparer.Ordinal);
        Dictionary<string, string> planets = new(StringComparer.Ordinal);
        Dictionary<string, string> events = new(StringComparer.Ordinal);
        foreach (
            ContentPackEditorRecord record in project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
        )
        {
            if (record.Kind == "GameEvent" && record.Element != eventRecord.Element)
                events[record.ID] = record.Name;
            if (record.Kind == "PlanetSector")
                foreach (ContentPackEditorRecord planet in record.Planets)
                    Add(planet, planets);
            if (record.Kind == "Officer")
                Add(record, officers);
            if (
                record.Kind
                is "Officer"
                    or "CapitalShip"
                    or "Starfighter"
                    or "Regiment"
                    or "SpecialForce"
                    or "Building"
            )
                Add(record, units);
        }

        IReadOnlyDictionary<string, string> factions = project.GetFactionOptions();
        Dictionary<string, string> objects = new(units, StringComparer.Ordinal);
        foreach (var item in planets.Concat(factions))
            objects.TryAdd(item.Key, item.Value);
        return new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["Faction"] = factions,
            ["Planet"] = planets,
            ["Officer"] = officers,
            ["Unit"] = units,
            ["Event"] = events,
            ["Object"] = objects,
        };
    }

    /// <summary>
    /// Finds suggestions for a reference field, leaving custom IDs available in the editor.
    /// </summary>
    /// <param name="references">The current pack's named references.</param>
    /// <param name="block">The authored block that owns the field.</param>
    /// <param name="name">The authored field name.</param>
    /// <returns>Named suggestions when the field has a known reference type.</returns>
    internal static IReadOnlyDictionary<string, string> ChoicesFor(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> references,
        string block,
        string name
    ) =>
        (block, name) switch
        {
            ("SelectPlanets", "InstanceID") => references["Planet"],
            ("SelectOfficers", "InstanceID") => references["Officer"],
            ("SetNodeState", "InstanceID") => references["Object"],
            (_, "EventInstanceID" or "SourceEventInstanceID") => references["Event"],
            (_, "DestinationInstanceID" or "LocationInstanceID" or "PlanetInstanceID") =>
                references["Planet"],
            (_, "UnitInstanceID") => references["Unit"],
            (
                _,
                "NodeInstanceID"
                    or "SubjectInstanceID"
                    or "RelatedSubjectInstanceID"
                    or "TargetInstanceID"
            ) => references["Object"],
            _ when name.EndsWith("FactionInstanceID", StringComparison.Ordinal) => references[
                "Faction"
            ],
            _ when name.EndsWith("OfficerInstanceID", StringComparison.Ordinal) => references[
                "Officer"
            ],
            _ => null,
        };

    /// <summary>
    /// Adds a concrete instance with its authored display name.
    /// </summary>
    /// <param name="record">The authored definition.</param>
    /// <param name="options">The destination lookup.</param>
    private static void Add(ContentPackEditorRecord record, IDictionary<string, string> options)
    {
        string id = (string)record.Element.Element("InstanceID");
        if (!string.IsNullOrWhiteSpace(id))
            options[id] = record.Name;
    }
}
