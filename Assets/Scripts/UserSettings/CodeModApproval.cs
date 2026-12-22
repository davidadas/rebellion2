using Rebellion.Modding;

/// <summary>
/// An editor decision bound to one inspected release. Approval never enables the mod by itself.
/// </summary>
public sealed class CodeModApproval
{
    private readonly CodeModApprovals _approvals;
    private readonly CodeMod _mod;

    internal string GamePrompt => CodeModApprovals.Prompt(_mod);
    public string Message => CodeModApprovals.Prompt(_mod, showChoices: false);

    /// <summary>
    /// Copies only the exact approved releases required by a frozen editor test.
    /// </summary>
    /// <param name="pack">The validated snapshot to launch.</param>
    /// <param name="profile">The new test game's private profile.</param>
    /// <returns>The outstanding decision, or null when the snapshot may launch.</returns>
    public static CodeModApproval PrepareTest(ContentPack pack, string profile)
    {
        CodeModApproval pending = CodeModApprovals.Player.Pending(pack.CodeMods);
        if (pending != null)
            return pending;
        var isolated = new CodeModApprovals(profile);
        foreach (CodeMod mod in pack.CodeMods)
            isolated.Remember(mod);
        return null;
    }

    /// <summary>
    /// Keeps the approved bytes stable while the player considers the prompt.
    /// </summary>
    /// <param name="approvals">The shared game profile.</param>
    /// <param name="mod">The candidate awaiting approval.</param>
    internal CodeModApproval(CodeModApprovals approvals, CodeMod mod)
    {
        _approvals = approvals;
        _mod = mod;
    }

    /// <summary>
    /// Approves this release before the caller retries the selection against current files.
    /// </summary>
    public void Approve() => _approvals.Remember(_mod);
}
