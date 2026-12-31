using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>
/// Presents the same release identity and trust warning in the game and the content editor.
/// </summary>
public static class CodeModApprovalPrompt
{
    /// <summary>
    /// Formats the inspected release and the warning as bounded, plain text.
    /// </summary>
    /// <param name="approval">The decision for the inspected release.</param>
    /// <returns>The confirmation dialog text.</returns>
    public static string Format(CodeModApproval approval)
    {
        var mod = approval.Mod;
        string name = Label(mod.Manifest.DisplayName, 32);
        if (name.Length == 0)
            name = Label(mod.Manifest.ID, 32);
        return $"Trust \u201c{name}\u201d to run code?\n"
            + $"Version {Label(mod.Manifest.Version, 16)} \u00b7 SHA-256 {mod.Digest[..12]}";
    }

    /// <summary>
    /// Keeps manifest text on one line, excluding direction overrides and control characters.
    /// </summary>
    /// <param name="value">Text supplied by the mod author.</param>
    /// <param name="limit">Maximum text elements to display.</param>
    /// <returns>A short label suitable for a plain-text dialog.</returns>
    private static string Label(string value, int limit)
    {
        var text = new StringInfo(
            Regex.Replace(value ?? string.Empty, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}\\<>]+", " ").Trim()
        );
        return text.LengthInTextElements <= limit
            ? text.String
            : text.SubstringByTextElements(0, limit - 1) + "\u2026";
    }
}
