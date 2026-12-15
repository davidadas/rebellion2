using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Identifies a mod's authored dependency or relative placement rule.
/// </summary>
internal enum ContentEditorModRule
{
    Requires,
    LoadBefore,
    LoadAfter,
}

/// <summary>
/// Reads requirements and load order from a mod manifest.
/// </summary>
internal static class ContentEditorModRules
{
    /// <summary>
    /// Lists the IDs already selected for one rule on the working mod.
    /// </summary>
    /// <param name="mod">The authored mod manifest.</param>
    /// <param name="rule">The rule being read.</param>
    /// <returns>The mod IDs recorded under the rule.</returns>
    internal static IReadOnlyList<string> GetIDs(
        ContentModDefinition mod,
        ContentEditorModRule rule
    ) =>
        rule switch
        {
            ContentEditorModRule.Requires => mod.Requires.Select(item => item.ID).ToArray(),
            ContentEditorModRule.LoadBefore => mod.LoadBefore,
            ContentEditorModRule.LoadAfter => mod.LoadAfter,
            _ => throw new ArgumentOutOfRangeException(nameof(rule)),
        };
}
