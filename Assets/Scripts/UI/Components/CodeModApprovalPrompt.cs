using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>
/// Identifies the mod requesting permission to run code in the game and content editor.
/// </summary>
public static class CodeModApprovalPrompt
{
    /// <summary>
    /// Formats a plain-text warning for the mod awaiting approval.
    /// </summary>
    /// <param name="approval">The decision for the inspected release.</param>
    /// <returns>The confirmation dialog text.</returns>
    public static string Format(CodeModApproval approval)
    {
        var manifest = approval.Mod.Manifest;
        string name = DisplayName(manifest);
        string warning = $"\u201c{name}\u201d contains executable code.\n";
        var matches = approval
            .Selection.Where(item =>
                string.Equals(DisplayName(item), name, StringComparison.OrdinalIgnoreCase)
            )
            .ToArray();
        if (matches.Length == 1)
            return warning + "Do you want to enable it?";

        string id = Label(manifest.ID);
        if (
            matches.Any(item =>
                item != manifest
                && string.Equals(Label(item.ID), id, StringComparison.OrdinalIgnoreCase)
            )
        )
            id = $"{id} (#{Array.IndexOf(matches, manifest) + 1})";
        return warning + $"Enable \u201c{id}\u201d?";
    }

    /// <summary>
    /// Resolves the visible label before comparing names for ambiguity.
    /// </summary>
    /// <param name="manifest">The selected code mod.</param>
    /// <returns>The displayed name or its identifier when the name is blank.</returns>
    private static string DisplayName(ContentModDefinition manifest)
    {
        string name = Label(manifest.DisplayName);
        return name.Length == 0 ? Label(manifest.ID) : name;
    }

    /// <summary>
    /// Keeps manifest text on one line, excluding direction overrides and control characters.
    /// </summary>
    /// <param name="value">Text supplied by the mod author.</param>
    /// <returns>A short label suitable for a plain-text dialog.</returns>
    private static string Label(string value)
    {
        const int limit = 32;
        var text = new StringInfo(
            Regex.Replace(value ?? string.Empty, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}\\<>]+", " ").Trim()
        );
        return text.LengthInTextElements <= limit
            ? text.String
            : text.SubstringByTextElements(0, limit - 1) + "\u2026";
    }
}
