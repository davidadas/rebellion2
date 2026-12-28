using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Rebellion.Modding;
using Rebellion.Util.IO;

/// <summary>
/// Keeps consent for exact mod identities in the player's preferences, separate from content settings.
/// </summary>
internal sealed class CodeModApprovals
{
    internal static CodeModApprovals Player => new(UserDataPaths.GameRoot);
    private readonly string _path;

    internal bool HasApprovals => Read().Length != 0;

    /// <summary>
    /// Captures the first outstanding choice without publishing any part of the selection.
    /// </summary>
    /// <param name="mods">The exact resolved assemblies, including dependencies.</param>
    /// <returns>The next decision, or null when the entire selection is approved.</returns>
    internal CodeModApproval Pending(IReadOnlyList<CodeMod> mods)
    {
        if (mods.Count == 0)
            return null;
        var approved = ReadIdentities();
        CodeMod mod = mods.FirstOrDefault(item =>
            !approved.Contains(CodeMod.Identity(new[] { item }))
        );
        return mod == null ? null : new CodeModApproval(this, mod);
    }

    /// <summary>
    /// Reopens startup content without unapproved releases or add-ons that require them.
    /// </summary>
    /// <param name="pack">The remembered selection.</param>
    /// <returns>The approved selection in its previous relative order.</returns>
    internal ContentPack FilterStartup(ContentPack pack)
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<CodeMod> mods;
        try
        {
            mods = pack.CodeMods;
        }
        catch (Exception error)
            when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            mods = CodeMod.Read(
                pack.FileResolver,
                (id, message) =>
                {
                    excluded.Add(id);
                    Rebellion.Util.Logging.GameLogger.Warning($"Disabling mod '{id}': {message}");
                }
            );
            if (excluded.Count == 0)
                throw;
        }
        if (mods.Count > 0)
        {
            var approved = ReadIdentities();
            foreach (var mod in mods)
                if (!approved.Contains(CodeMod.Identity(new[] { mod })))
                    excluded.Add(mod.Manifest.ID);
        }
        if (excluded.Count == 0)
            return pack;

        var retained = pack.FileResolver.Mods.Where(mod => !excluded.Contains(mod.ID)).ToArray();
        var active = ContentModLoadOrder.Resolve(
            retained,
            new List<ContentModIssue>(),
            retained.Select(mod => mod.ID).ToArray()
        );
        ContentPack filtered = ContentPackLoader.OpenDefaultScenario(
            pack.ContentRootPath,
            pack.Definition.ID,
            excluded,
            active.Select(mod => mod.ID).ToArray(),
            requireValidSelection: true,
            appliedModVersions: active.Select(mod => mod.Version).ToArray(),
            packVersion: pack.Definition.Version
        );
        if (
            filtered.Scenario.ID == pack.Scenario.ID
            || !filtered.Scenarios.Any(item => item.ID == pack.Scenario.ID)
        )
            return filtered;
        return ContentPackLoader.LoadPack(
            filtered.FileResolver,
            filtered.Definition,
            pack.Scenario.ID
        );
    }

    /// <summary>
    /// Shares approval decisions between the game and editor for this profile.
    /// </summary>
    /// <param name="profile">The game profile, or the isolated test game's profile.</param>
    internal CodeModApprovals(string profile)
    {
        _path = Path.Combine(profile, "approved-gameplay-code.txt");
    }

    /// <summary>
    /// Reads the latest decisions, including changes published by the other application.
    /// </summary>
    /// <returns>The approved release identities, one per line.</returns>
    private string Read() => File.Exists(_path) ? AtomicTextFile.ReadAllText(_path) : string.Empty;

    /// <summary>
    /// Opens one snapshot of the decisions for a resolved load order.
    /// </summary>
    /// <returns>The approved release identities in this profile.</returns>
    private HashSet<string> ReadIdentities() =>
        Read().Split('\n').ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Records the exact release shown to the player, never a later file at the same path.
    /// </summary>
    /// <param name="mod">The inspected release.</param>
    internal void Remember(CodeMod mod)
    {
        string identity = CodeMod.Identity(new[] { mod });
        AtomicTextFile.UpdateAllText(
            _path,
            () =>
            {
                string current = Read();
                return current.Split('\n').Contains(identity) ? current
                    : current.Length == 0 ? identity
                    : current + "\n" + identity;
            }
        );
    }

    /// <summary>
    /// Clears only executable approvals in the shared profile.
    /// </summary>
    internal void ForgetAll() => AtomicTextFile.WriteAllText(_path, string.Empty);

    /// <summary>
    /// Displays a bounded, plain-text identity above the game's own warning and button actions.
    /// </summary>
    /// <param name="mod">The inspected executable and its manifest.</param>
    /// <param name="showChoices">Whether the dialog uses the game's Yes and No buttons.</param>
    /// <returns>The confirmation dialog text.</returns>
    internal static string Prompt(CodeMod mod, bool showChoices = true)
    {
        string name = Label(mod.Manifest.DisplayName, 32);
        if (name.Length == 0)
            name = Label(mod.Manifest.ID, 32);
        return $"Enable \u201c{name}\u201d?\n"
            + $"Version {Label(mod.Manifest.Version, 16)} \u00b7 SHA-256 {mod.Digest[..12]}\n"
            + "This mod includes executable code. Only run it if you trust the source."
            + (
                showChoices
                    ? "\nYes \u2014 Enable and remember this choice.\nNo \u2014 Leave disabled."
                    : string.Empty
            );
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
