using System.Globalization;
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
        string name = Label(manifest.DisplayName);
        if (name.Length == 0)
            name = Label(manifest.ID);
        return $"\u201c{name}\u201d contains executable code.\nDo you want to enable it?";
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
