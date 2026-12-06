using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// Converts serialized event element and member names into author-friendly labels and groupings
/// so the editor never surfaces raw XML identifiers.
/// </summary>
internal static class EventScriptNaming
{
    /// <summary>
    /// Converts a serialized identifier into a spaced, sentence-cased label.
    /// </summary>
    /// <param name="name">The serialized element or member name, such as "PlanetInstanceID".</param>
    /// <returns>A readable label such as "Planet instance ID".</returns>
    internal static string Humanize(string name)
    {
        if (string.IsNullOrEmpty(name))
            return name;

        List<string> words = SplitWords(name);
        for (int index = 0; index < words.Count; index++)
            if (!IsAcronym(words[index]))
                words[index] = words[index].ToLowerInvariant();

        string joined = string.Join(" ", words);
        return char.ToUpperInvariant(joined[0]) + joined.Substring(1);
    }

    /// <summary>
    /// Determines whether a string member reads as a reference to another content entity.
    /// </summary>
    /// <param name="memberName">The serialized member name.</param>
    /// <returns>True when the member should be edited with an entity picker.</returns>
    internal static bool LooksLikeReference(string memberName)
    {
        if (string.IsNullOrEmpty(memberName))
            return false;
        return memberName.EndsWith("InstanceID", StringComparison.Ordinal)
            || memberName.EndsWith("InstanceIDs", StringComparison.Ordinal)
            || memberName.EndsWith("TypeID", StringComparison.Ordinal)
            || memberName.EndsWith("TraitID", StringComparison.Ordinal)
            || memberName.EndsWith("Binding", StringComparison.Ordinal);
    }

    /// <summary>
    /// Assigns a block to a palette grouping based on its role and the subject in its name.
    /// </summary>
    /// <param name="kind">The block's authoring role.</param>
    /// <param name="elementName">The serialized element name.</param>
    /// <returns>A grouping label used to organize the palette.</returns>
    internal static string Categorize(EventScriptBlockKind kind, string elementName)
    {
        if (kind == EventScriptBlockKind.Schedule)
            return "Timing";

        string name = elementName ?? string.Empty;

        if (IsFlowBlock(name))
            return "Logic & flow";
        if (ContainsAny(name, "Event", "Variable", "Binding"))
            return "Event memory";
        if (ContainsAny(name, "Officer", "Force", "Duel", "Skill", "Trait", "Injury"))
            return "Officers";
        if (ContainsAny(name, "Combat", "Bombardment", "Assault"))
            return "Combat";
        if (ContainsAny(name, "Mission"))
            return "Missions";
        if (ContainsAny(name, "Research", "Technology"))
            return "Research";
        if (
            ContainsAny(
                name,
                "Message",
                "DisplayName",
                "DisplayStatus",
                "Reveal",
                "Notification",
                "Image",
                "Voice"
            )
        )
            return "Messaging & presentation";
        if (
            ContainsAny(
                name,
                "Planet",
                "Resource",
                "Energy",
                "PopularSupport",
                "Building",
                "Blockade",
                "Uprising"
            )
        )
            return "Planets";
        if (
            ContainsAny(
                name,
                "Unit",
                "Fleet",
                "Ship",
                "Regiment",
                "SpecialForces",
                "Spawn",
                "Destroy",
                "Send",
                "Place",
                "Owner",
                "Escort",
                "Node",
                "Location"
            )
        )
            return "Units & locations";
        return "General";
    }

    /// <summary>
    /// Determines whether a block controls branching, iteration, or random flow.
    /// </summary>
    /// <param name="name">The serialized element name.</param>
    /// <returns>True when the block is a logic or flow construct.</returns>
    private static bool IsFlowBlock(string name)
    {
        switch (name)
        {
            case "If":
            case "Any":
            case "All":
            case "Not":
            case "Xor":
            case "ForEach":
            case "RollOutcome":
            case "RollChance":
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Splits a camel or Pascal identifier into its component words, keeping acronyms whole.
    /// </summary>
    /// <param name="name">The identifier to split.</param>
    /// <returns>The component words in order.</returns>
    private static List<string> SplitWords(string name)
    {
        List<string> words = new List<string>();
        StringBuilder current = new StringBuilder();
        for (int index = 0; index < name.Length; index++)
        {
            char character = name[index];
            bool loneTrailingS =
                index + 1 < name.Length
                && name[index + 1] == 's'
                && (index + 2 == name.Length || char.IsUpper(name[index + 2]));
            bool acronymBoundary =
                index > 0
                && index + 1 < name.Length
                && char.IsLower(name[index + 1])
                && char.IsUpper(name[index - 1])
                && !loneTrailingS;
            bool boundary =
                index > 0
                && char.IsUpper(character)
                && (char.IsLower(name[index - 1]) || acronymBoundary);
            if (boundary && current.Length > 0)
            {
                words.Add(current.ToString());
                current.Clear();
            }
            current.Append(character);
        }
        if (current.Length > 0)
            words.Add(current.ToString());
        return words;
    }

    /// <summary>
    /// Determines whether a word is an all-uppercase acronym that should keep its casing.
    /// </summary>
    /// <param name="word">The word to test.</param>
    /// <returns>True when the word is a multi-letter acronym.</returns>
    private static bool IsAcronym(string word)
    {
        if (word.Length < 2)
            return false;
        int upperLength = word[word.Length - 1] == 's' ? word.Length - 1 : word.Length;
        if (upperLength < 2)
            return false;
        for (int index = 0; index < upperLength; index++)
            if (!char.IsUpper(word[index]))
                return false;
        return true;
    }

    /// <summary>
    /// Determines whether a name contains any of the supplied substrings.
    /// </summary>
    /// <param name="name">The name to search.</param>
    /// <param name="fragments">The substrings to look for.</param>
    /// <returns>True when any fragment is present.</returns>
    private static bool ContainsAny(string name, params string[] fragments)
    {
        foreach (string fragment in fragments)
            if (name.IndexOf(fragment, StringComparison.Ordinal) >= 0)
                return true;
        return false;
    }
}
