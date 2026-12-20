using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Rebellion.Modding;
using UnityEngine;

/// <summary>
/// Keeps consent for exact mod identities in the player's preferences, separate from content settings.
/// </summary>
internal sealed class CodeModApprovals
{
    internal static CodeModApprovals Player { get; } = new("ApprovedGameplayCode");
    private readonly string _preference;

    internal bool HasApprovals => PlayerPrefs.HasKey(_preference);

    /// <summary>
    /// Binds the approval list to one player preference.
    /// </summary>
    /// <param name="preference">The key owned by this list.</param>
    internal CodeModApprovals(string preference)
    {
        _preference = preference;
    }

    /// <summary>
    /// Checks the identifier, version and full digest of the inspected bytes.
    /// </summary>
    /// <param name="mod">The code requested at startup.</param>
    /// <returns>Whether the player already approved this exact release.</returns>
    internal bool IsApproved(CodeMod mod) =>
        PlayerPrefs.GetString(_preference).Split('\n').Contains(CodeMod.Identity(new[] { mod }));

    /// <summary>
    /// Remembers one accepted startup prompt.
    /// </summary>
    /// <param name="mod">The code the player chose to run.</param>
    internal void Remember(CodeMod mod)
    {
        if (IsApproved(mod))
            return;
        string current = PlayerPrefs.GetString(_preference);
        string identity = CodeMod.Identity(new[] { mod });
        PlayerPrefs.SetString(
            _preference,
            current.Length == 0 ? identity : current + "\n" + identity
        );
        PlayerPrefs.Save();
    }

    /// <summary>
    /// Clears all executable approvals without changing the player's other preferences.
    /// </summary>
    internal void ForgetAll()
    {
        PlayerPrefs.DeleteKey(_preference);
        PlayerPrefs.Save();
    }

    /// <summary>
    /// Displays a bounded, plain-text identity above the game's own warning and button actions.
    /// </summary>
    /// <param name="mod">The inspected executable and its manifest.</param>
    /// <returns>The confirmation dialog text.</returns>
    internal static string Prompt(CodeMod mod)
    {
        string name = Label(mod.Manifest.DisplayName, 32);
        if (name.Length == 0)
            name = Label(mod.Manifest.ID, 32);
        return $"Run \u201c{name}\u201d?\n"
            + $"Version {Label(mod.Manifest.Version, 16)} \u00b7 SHA-256 {mod.Digest[..12]}\n"
            + "This mod includes executable code. Only run it if you trust the source.\n"
            + "Yes \u2014 Run and remember this choice.\nNo \u2014 Quit the game.";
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
            Regex.Replace(value ?? string.Empty, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]+", " ").Trim()
        );
        return text.LengthInTextElements <= limit
            ? text.String
            : text.SubstringByTextElements(0, limit - 1) + "\u2026";
    }
}
