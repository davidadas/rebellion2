using Rebellion.Modding;

/// <summary>
/// A player decision bound to one inspected release. Approval never enables the mod by itself.
/// </summary>
public sealed class CodeModApproval
{
    private readonly CodeModApprovals _approvals;

    internal CodeMod Mod { get; }

    /// <summary>
    /// Keeps the approved bytes stable while the player considers the prompt.
    /// </summary>
    /// <param name="approvals">The shared game profile.</param>
    /// <param name="mod">The candidate awaiting approval.</param>
    internal CodeModApproval(CodeModApprovals approvals, CodeMod mod)
    {
        _approvals = approvals;
        Mod = mod;
    }

    /// <summary>
    /// Approves this release before the caller retries the selection against current files.
    /// </summary>
    public void Approve() => _approvals.Remember(Mod);
}
