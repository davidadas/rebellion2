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
            "UnitQueuedForProduction" => "Unit enters production",
            "UnitDestroyed" => "Unit is destroyed",
            "UnitOwnershipChanged" => "Unit changes owner",
            "OfficerCaptureChanged" => "Officer capture status changes",
            "ForceDiscoveryChanged" => "Force discovery changes",
            "ForceRankChanged" => "Force rank changes",
            "OfficerCommandChanged" => "Officer command assignment changes",
            "OfficerRankChanged" => "Officer command rank changes",
            "HasOfficerRank" => "Officer holds a command rank",
            "PlanetOwnershipChanged" => "Planet changes owner",
            "PlanetStatChanged" => "Planet stat changes",
            "HeadquartersLost" => "Headquarters is lost",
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
            "RollInteger" => "Roll an integer",
            "RollDouble" => "Roll a decimal",
            "SelectFirst" => "First valid destination",
            "SelectBinding" => "Select from a binding",
            "SelectionCount" => "Count selected items",
            "ForEach" => "Run separately for each target",
            "Bind" => "Define a binding",
            "SetEventVariable" => "Set an event variable",
            "SendMessage" => "Send a message",
            "SendUnits" => "Send units",
            "CreateOffMapLocation" => "Create off-map location",
            "ChangeOwner" => "Change ownership",
            "RevealToFaction" => "Reveal intelligence to a faction",
            "TriggerDuel" => "Start a duel",
            _ => Humanize(name),
        };

    /// <summary>
    /// Gives a slot a title appropriate to its owning block.
    /// </summary>
    /// <param name="owner">The block containing the section.</param>
    /// <param name="name">The serialized section name.</param>
    /// <returns>The displayed title.</returns>
    internal static string Section(string owner, string name) =>
        (owner, name) switch
        {
            ("GameEvent", "Schedule") => "When · Schedule",
            ("GameEvent", "Triggers") => "When · Gameplay triggers",
            ("GameEvent", "ForEach") => "For each · Target scope",
            ("GameEvent", "Bindings") => "Bindings",
            ("GameEvent", "Conditionals") => "Only if · All conditions",
            ("GameEvent", "Actions") => "Actions",
            ("If", "Conditionals") => "Test · All conditions",
            ("If", "Actions") => "Then · If true",
            ("If", "Else") => "Else · If false",
            ("RollChance", "Actions") => "On a successful roll",
            ("RollChance", "Probability" or "ProbabilityBinding" or "RollDouble") =>
                "Probability source",
            ("DamagePlanetResources", "LossProbabilityPerResource") => "Loss probability source",
            ("EvaluateBinding" or "EvaluateEventVariable", "CompareTo") => "Compare with",
            ("BackgroundImage", "Path") => "Image source",
            ("BackgroundAudio", "Path") => "Audio source",
            ("OfficerVoice", "Path") => "Voice source",
            (_, "OnSuccess") => "On success",
            (_, "OnFailure") => "On failure",
            ("All" or "Any" or "Not" or "Xor" or "Conditionals", _) => "Conditions",
            (_, "Conditionals") => "Only if all conditions pass",
            (_, "Until") => "Stop when all pass",
            (_, "Bindings") => "Bind result arguments",
            ("Bind", "From") => "Binding source",
            ("ForEach", "From") => "Target selector",
            ("SelectFirst", "From") => "Destinations in priority order",
            (_, "From") => "Select from",
            (_, "Outcomes") => "Weighted outcomes",
            (_, "Events") => "Event dependencies",
            ("ChangeOwner", "Planets" or "Units") => "Ownership targets",
            (_, "ProbabilityBinding") => "Probability source",
            (_, "Amount" or "AmountBinding") => "Amount source",
            (_, "Support" or "SupportBinding") => "Support value source",
            (_, "Operand" or "OperandBinding") => "Operand source",
            _ => Humanize(name),
        };

    /// <summary>
    /// Explains the evaluation rule for a slot where its title alone is ambiguous.
    /// </summary>
    /// <param name="owner">The owning element name.</param>
    /// <param name="slot">The serialized slot name.</param>
    /// <returns>The concise behavior shown next to the slot.</returns>
    internal static string SlotHint(string owner, string slot) =>
        (owner, slot) switch
        {
            ("GameEvent", "Schedule") => "Tick, interval, or event history",
            ("GameEvent", "Triggers") => "Any matching gameplay result",
            ("GameEvent", "ForEach") => "One schedule per selected target",
            ("GameEvent", "Bindings") => "Before conditions, in order",
            ("SendUnits" or "PlaceUnits", "Units") => "Add units by selector",
            ("SendUnits" or "PlaceUnits", "Destination") => "Add candidate destinations",
            ("GameEvent", "Conditionals") => "Every condition must pass",
            ("GameEvent", "Actions") => "Run from first to last",
            (_, "Bindings") => "Capture values from this result",
            (_, "Outcomes") => "Pick one eligible outcome by weight",
            ("AfterAll", "Events") => "Wait for every event to activate",
            ("AfterAny", "Events") => "Wait for any event to activate",
            ("SendMessage", "BodySections") => "Append matching sections in order",
            ("ForEach", "From") => "The target is bound before event values",
            ("SelectFirst", "From") => "Try each selector in order",
            _ => string.Empty,
        };

    /// <summary>
    /// Names a palette option by the value or block it authors in this position.
    /// </summary>
    /// <param name="owner">The owning block name.</param>
    /// <param name="slot">The receiving slot.</param>
    /// <param name="field">The declaration for the option.</param>
    /// <returns>The option's visible name.</returns>
    internal static string Option(string owner, string slot, EventScriptField field) =>
        (owner, slot, field.Name) switch
        {
            ("GameEvent", "Bindings", "Bind") => "Define an event value",
            (_, "Bindings", "Bind") => "Capture a result argument",
            ("Bind", _, "From") => "Select a node",
            (_, _, "Outcome") => "Add a weighted outcome",
            (_, _, "Event") => "Add an event dependency",
            (_, _, "Section") => "Add a body section",
            (
                _,
                _,
                "Operand"
                    or "Amount"
                    or "Support"
                    or "Probability"
                    or "LossProbabilityPerResource"
                    or "CompareTo"
            ) => "Enter a fixed value",
            (
                _,
                _,
                "OperandBinding"
                    or "AmountBinding"
                    or "SupportBinding"
                    or "ProbabilityBinding"
                    or "CompareToBinding"
                    or "Binding"
            ) => "Use a binding",
            (_, _, "CompareToVariable") => "Use an event variable",
            ("BackgroundImage" or "BackgroundAudio" or "OfficerVoice", _, "Path") =>
                "Use an asset path",
            ("BackgroundImage", _, "Key") => "Use an image key",
            ("OfficerVoice", _, "Preset") => "Use the subject's voice preset",
            _ => Block(field.Name),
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
                or "UnitOwnershipChanged"
                or "IntelligenceRevealed"
                or "HeadquartersLost" => "Factions",
                "PlanetStatChanged"
                or "BlockadeChanged"
                or "PlanetUprisingStarted"
                or "PlanetUprisingEnded" => "Planets",
                "OfficerCaptureChanged"
                or "OfficerKilled"
                or "OfficerInjuryChanged"
                or "OfficerRecruited"
                or "OfficerCommandChanged"
                or "OfficerRankChanged" => "Officers",
                "ForceDiscoveryChanged" or "ForceRankChanged" => "The Force",
                "SpaceCombatCompleted"
                or "BombardmentCompleted"
                or "PlanetaryAssaultCompleted"
                or "DuelCompleted" => "Combat",
                "MissionStarted" or "MissionCompleted" => "Missions",
                "UnitDestroyed" or "UnitArrived" => "Units",
                "MaintenanceRequired" => "Maintenance",
                "ResearchAdvanced" => "Research",
                "ManufacturingOrderPlaced"
                or "ManufacturingQueueEmptied"
                or "UnitQueuedForProduction" => "Manufacturing",
                _ => "Other triggers",
            },
            "Conditionals" or "Until" or "All" or "Any" or "Not" or "Xor" => name switch
            {
                "All" or "Any" or "Not" or "Xor" => "Combine conditions",
                "IsCaptured"
                or "IsKilled"
                or "IsInjured"
                or "HasOfficerTrait"
                or "HasOfficerRank" => "Officers",
                "IsForceSensitive" or "HasForceRank" or "IsForceEligible" => "The Force",
                "TickCount"
                or "HasEventActivated"
                or "IsEventComplete"
                or "EvaluateEventVariable" => "Event logic",
                "EvaluateBinding" or "BindingIncludesUnit" => "Bindings",
                "HasBuildingType" or "RollAgainstPopularSupport" => "Planets",
                "IsOwned" or "AreOnOpposingFactions" => "Factions",
                "ShareParent" or "ShareAncestor" or "IsAtLocation" or "HasParent" => "Locations",
                "IsActive" or "IsInTransit" => "Units",
                "IsOnMission" => "Missions",
                _ => "Other conditions",
            },
            "Actions" or "Else" or "OnSuccess" or "OnFailure" => name switch
            {
                "If"
                or "RollOutcome"
                or "RollChance"
                or "PerformSkillCheck"
                or "SetEventVariable" => "Event logic",
                "SendMessage"
                or "PlayVideo"
                or "SetDisplayName"
                or "SetDisplayStatus"
                or "ClearDisplayStatus" => "Presentation",
                "RevealToFaction" or "ChangeOwner" => "Factions",
                "ChangeRawResourceNodes"
                or "ChangeEnergyCapacity"
                or "ChangePopularSupport"
                or "SetPopularSupport"
                or "DamagePlanetResources"
                or "CreateOffMapLocation" => "Planets",
                "DestroyUnits" or "PlaceUnits" or "SendUnits" or "SetNodeState" => "Units",
                "IncreaseForceRank" or "SetForceSensitive" or "SetForceEligible" => "The Force",
                "SetOfficerImages"
                or "SetOfficerVoiceSet"
                or "EscortCaptives"
                or "ChangeOfficerRating"
                or "ApplyOfficerTrait"
                or "RemoveOfficerTrait"
                or "ApplyOfficerInjury"
                or "HealOfficer"
                or "SetCaptureStatus"
                or "ReserveOfficers"
                or "TriggerDuel" => "Officers",
                _ => "Other actions",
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
            ("SendMessage", "RecipientFactionInstanceID") => "To",
            ("SendMessage", "RecipientFactionBinding") => "To (binding)",
            ("SendMessage", "SubjectInstanceID") => "Message subject entity",
            ("SendMessage", "RelatedSubjectInstanceID") => "Related entity",
            ("SendMessage", "Subject") => "Title",
            ("SendMessage", "Body") => "Message",
            ("Section", "Text") => "Paragraph text",
            ("Outcome", "Weight") => "Relative weight",
            ("RollChance", "Probability") => "Probability (0 to 1)",
            ("Bind", "Argument") => "Result argument",
            ("Bind" or "ForEach", "As") => "Binding name",
            _ => Humanize(name),
        };
}
