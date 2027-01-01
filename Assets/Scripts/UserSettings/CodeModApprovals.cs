using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rebellion.Modding;
using Rebellion.Util.IO;

/// <summary>
/// Keeps consent for exact mod identities in the player's preferences, separate from content settings.
/// </summary>
internal sealed class CodeModApprovals
{
    internal static CodeModApprovals Player => new(UserDataPaths.GameRoot);
    private readonly string _path;

    internal bool HasApprovals => new FileInfo(_path) is { Exists: true, Length: > 0 };

    /// <summary>
    /// Captures the first outstanding choice without publishing any part of the selection.
    /// </summary>
    /// <param name="mods">The exact resolved assemblies, including dependencies.</param>
    /// <returns>The next decision, or null when the entire selection is approved.</returns>
    internal CodeModApproval Pending(IReadOnlyList<CodeMod> mods)
    {
        if (mods.Count == 0)
            return null;
        var isApproved = ReadSnapshot();
        CodeMod mod = mods.FirstOrDefault(item => !isApproved(item));
        return mod == null
            ? null
            : new CodeModApproval(this, mod, mods.Select(item => item.Manifest).ToArray());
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
    /// <returns>A release check that uses the same decisions for the entire selection.</returns>
    internal Func<CodeMod, bool> ReadSnapshot()
    {
        var identities = Read().Split('\n').ToHashSet(StringComparer.Ordinal);
        return mod => identities.Contains(Identity(mod));
    }

    /// <summary>
    /// Identifies the single release that the player reviewed.
    /// </summary>
    /// <param name="mod">The inspected mod.</param>
    /// <returns>The identity of its ID, version and exact DLL contents.</returns>
    private static string Identity(CodeMod mod) => CodeMod.Identity(new[] { mod });

    /// <summary>
    /// Records the exact release shown to the player, never a later file at the same path.
    /// </summary>
    /// <param name="mod">The inspected release.</param>
    internal void Remember(CodeMod mod)
    {
        string identity = Identity(mod);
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
    internal void ForgetAll() => AtomicTextFile.UpdateAllText(_path, () => string.Empty);
}
