using System.Text.RegularExpressions;

/// <summary>
/// Names event controls and groups choices by what they do in their current slot.
/// </summary>
internal static class EventScriptNaming
{
    private static readonly Regex WordBoundary = new(
        @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-rt-z])"
    );

    /// <summary>
    /// Converts Pascal case into a readable caption while retaining acronyms.
    /// </summary>
    /// <param name="name">The serialized name.</param>
    /// <returns>The readable caption.</returns>
    internal static string Humanize(string name)
    {
        string[] words = WordBoundary.Split(name);
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index];
            if (word != word.ToUpperInvariant() && word is not "IDs")
                words[index] = word.ToLowerInvariant();
        }
        string caption = string.Join(" ", words);
        return caption.Length == 0
            ? caption
            : char.ToUpperInvariant(caption[0]) + caption.Substring(1);
    }

    /// <summary>
    /// Describes the behavior of a block in the vocabulary of the flow editor.
    /// </summary>
    /// <param name="name">The event element name.</param>
    /// <returns>The visible block title.</returns>
    internal static string Block(string name) =>
        name switch
        {
            "At" => "At a specific tick",
            "Every" => "At a fixed interval",
            "RandomDelay" => "After a random delay",
            "RandomInterval" => "At random intervals",
            "After" => "After another event activates",
            "AfterAll" => "After all selected events activate",
            "AfterAny" => "After any selected event activates",
            "UnitArrived" => "Unit arrives",
            "UnitCreated" => "Unit is created",
            "UnitDestroyed" => "Unit is destroyed",
            "UnitOwnershipChanged" => "Unit changes owner",
            "OfficerCaptureChanged" => "Officer capture status changes",
            "ForceDiscoveryChanged" => "Force discovery changes",
            "PlanetOwnershipChanged" => "Planet changes owner",
            "PlanetStatChanged" => "Planet stat changes",
            "All" => "All of these conditions",
            "Any" => "Any of these conditions",
            "Not" => "None of these conditions",
            "Xor" => "Exactly one of these conditions",
            "IsOwned" => "Planet is owned by a faction",
            "IsActive" => "Entity is active",
            "HasParent" => "Has direct parent",
            "ShareParent" => "Share a direct parent",
            "EvaluateEventVariable" => "Compare an event variable",
            "EvaluateBinding" => "Compare a binding",
            "If" => "If / else branch",
            "RollOutcome" => "Choose a weighted outcome",
            "RollChance" => "Roll a chance",
            "ForEach" => "Run separately for each target",
            "Bind" => "Define a binding",
            "SetEventVariable" => "Set an event variable",
            "SendMessage" => "Send a message",
            "SendUnits" => "Send units to a destination",
            "CreateOffMapLocation" => "Create off-map location",
            "ChangeOwner" => "Change ownership",
            _ => Humanize(name),
        };

    /// <summary>
    /// Identifies wrappers that organize related child blocks in the flow.
    /// </summary>
    /// <param name="name">The serialized child element name.</param>
    /// <returns>Whether to render the wrapper as a section heading.</returns>
    internal static bool IsSection(string name) =>
        name
            is "Schedule"
                or "Triggers"
                or "Bindings"
                or "Conditionals"
                or "Actions"
                or "Else"
                or "OnSuccess"
                or "OnFailure"
                or "Until"
                or "From"
                or "Targets"
                or "Planets"
                or "Units"
                or "Officers"
                or "Outcomes"
                or "Events"
                or "BodySections";

    /// <summary>
    /// Gives a nested section a title appropriate to its owning block.
    /// </summary>
    /// <param name="owner">The block containing the section.</param>
    /// <param name="name">The serialized section name.</param>
    /// <returns>The displayed title.</returns>
    internal static string Section(string owner, string name) =>
        (owner, name) switch
        {
            ("If", "Actions") => "If true",
            ("If", "Else") => "Otherwise",
            (_, "Conditionals") => "Conditions",
            (_, "Until") => "Stop when all pass",
            (_, "From") => "Select from",
            (_, "Events") => "Event dependencies",
            _ => Humanize(name),
        };

    /// <summary>
    /// Groups a choice according to its subject and the slot in which it will be used.
    /// </summary>
    /// <param name="slot">The collection receiving the new block.</param>
    /// <param name="name">The serialized block name.</param>
    /// <returns>The choice group, or null for a short ungrouped list.</returns>
    internal static string Group(string slot, string name) =>
        slot switch
        {
            "Schedule" => name switch
            {
                "Every" or "RandomInterval" => "Recurring",
                "After" or "AfterAll" or "AfterAny" => "After another event",
                _ => "Based on game time",
            },
            "Triggers" => name switch
            {
                "PlanetOwnershipChanged"
                or "PlanetStatChanged"
                or "BlockadeChanged"
                or "UprisingStarted"
                or "UprisingEnded" => "Planets",
                "OfficerCaptureChanged"
                or "OfficerKilled"
                or "OfficerInjured"
                or "OfficerRecruited"
                or "ForceDiscoveryChanged" => "Officers",
                "SpaceCombatCompleted"
                or "BombardmentCompleted"
                or "PlanetaryAssaultCompleted"
                or "DuelCompleted" => "Combat",
                "MissionStarted" or "MissionCompleted" => "Missions",
                "UnitOwnershipChanged" or "UnitCreated" or "UnitDestroyed" or "UnitArrived" =>
                    "Units",
                _ => "Intelligence, research & production",
            },
            "Conditionals" or "Until" or "All" or "Any" or "Not" or "Xor" => name switch
            {
                "All" or "Any" or "Not" or "Xor" => "Combine conditions",
                "IsCaptured" or "IsKilled" or "IsInjured" or "HasForceRank" or "IsForceEligible" =>
                    "Officers",
                "TickCount"
                or "HasEventActivated"
                or "IsEventComplete"
                or "EvaluateEventVariable" => "Time & event state",
                "EvaluateBinding" or "BindingIncludesUnit" => "Bindings",
                "HasBuildingType" or "IsOwned" or "RollAgainstPopularSupport" => "Planets",
                _ => "Units & locations",
            },
            "Actions" or "Else" or "OnSuccess" or "OnFailure" => name switch
            {
                "If" or "RollOutcome" or "RollChance" or "PerformSkillCheck" => "Branches & chance",
                "SetEventVariable" => "Event state",
                "SendMessage" or "SetDisplayName" or "SetDisplayStatus" or "ClearDisplayStatus" =>
                    "Messages & display",
                "RevealToFaction"
                or "ChangeRawResourceNodes"
                or "ChangeEnergyCapacity"
                or "ChangePopularSupport"
                or "SetPopularSupport"
                or "DamagePlanetResources"
                or "ChangeOwner" => "Planets, ownership & intel",
                "DestroyUnits"
                or "PlaceUnits"
                or "SendUnits"
                or "CreateOffMapLocation"
                or "EscortCaptives"
                or "SetNodeState" => "Units & locations",
                _ => "Officers",
            },
            _ => null,
        };

    /// <summary>
    /// Labels message controls by their use in the message rather than their XML spelling.
    /// </summary>
    /// <param name="owner">The block containing the field.</param>
    /// <param name="name">The field's serialized name.</param>
    /// <returns>The displayed field label.</returns>
    internal static string Field(string owner, string name) =>
        (owner, name) switch
        {
            ("GameEvent", "InstanceID") => "Event ID",
            ("GameEvent", "MaximumActivations") => "Activation limit",
            ("SendMessage", "Type") => "Message type",
            ("SendMessage", "RecipientFactionInstanceID") => "Recipient faction",
            ("SendMessage", "SubjectInstanceID") => "Message subject entity",
            ("SendMessage", "RelatedSubjectInstanceID") => "Related entity",
            ("SendMessage", "Subject") => "Message title",
            ("SendMessage", "Body") => "Message body",
            ("Bind" or "ForEach", "As") => "Binding name",
            _ => Humanize(name),
        };
}
