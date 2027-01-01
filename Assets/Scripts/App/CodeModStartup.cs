using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rebellion.Modding;

/// <summary>
/// Applies the player's code approvals to normal startup and isolated test launches.
/// </summary>
public sealed class CodeModStartup
{
    public static CodeModStartup Player => new(CodeModApprovals.Player);

    private readonly CodeModApprovals _approvals;

    /// <summary>
    /// Uses the same profile for checking a selection and recording a pending decision.
    /// </summary>
    /// <param name="approvals">The player's approval store.</param>
    internal CodeModStartup(CodeModApprovals approvals)
    {
        _approvals = approvals;
    }

    /// <summary>
    /// Reopens startup content without unapproved releases or add-ons that require them.
    /// </summary>
    /// <param name="pack">The remembered selection.</param>
    /// <returns>The approved selection in its previous relative order.</returns>
    internal ContentPack FilterSelection(ContentPack pack)
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        Func<CodeMod, bool> isApproved = null;
        try
        {
            foreach (var mod in pack.CodeMods)
            {
                isApproved ??= _approvals.ReadSnapshot();
                if (!isApproved(mod))
                    excluded.Add(mod.Manifest.ID);
            }
        }
        catch (InvalidDataException)
        {
            CodeMod.Read(pack.FileResolver, excluded, isApproved ?? _approvals.ReadSnapshot());
            if (excluded.Count == 0)
                throw;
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
            modProjectFolders: ContentModDefinition.GetProjectFolders(active),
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
    /// Copies only the exact approved releases required by a frozen editor test.
    /// </summary>
    /// <param name="pack">The validated snapshot to launch.</param>
    /// <param name="profile">The new test game's private profile.</param>
    /// <returns>The outstanding decision, or null when the snapshot may launch.</returns>
    public CodeModApproval PrepareProfile(ContentPack pack, string profile)
    {
        CodeModApproval pending = _approvals.Pending(pack.CodeMods, pack.FileResolver.Mods);
        if (pending != null)
            return pending;
        var isolated = new CodeModApprovals(profile);
        foreach (CodeMod mod in pack.CodeMods)
            isolated.Remember(mod);
        return null;
    }
}
