using System.Collections.Generic;
using Rebellion.Modding;

/// <summary>
/// A player decision bound to one inspected release. Approval never enables the mod by itself.
/// </summary>
public sealed class CodeModApproval
{
    private readonly CodeModApprovals _approvals;

    internal CodeMod Mod { get; }
    internal IReadOnlyList<ContentModDefinition> Selection { get; }

    /// <summary>
    /// Keeps the approved bytes stable while the player considers the prompt.
    /// </summary>
    /// <param name="approvals">The shared game profile.</param>
    /// <param name="mod">The candidate awaiting approval.</param>
    /// <param name="selection">All selected code manifests, including already approved releases.</param>
    internal CodeModApproval(
        CodeModApprovals approvals,
        CodeMod mod,
        IReadOnlyList<ContentModDefinition> selection
    )
    {
        _approvals = approvals;
        Mod = mod;
        Selection = selection;
    }

    /// <summary>
    /// Approves this release before the caller retries the selection against current files.
    /// </summary>
    public void Approve() => _approvals.Remember(Mod);
}
