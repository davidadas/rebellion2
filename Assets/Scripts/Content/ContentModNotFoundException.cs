using System;

/// <summary>
/// Identifies an unavailable mod release so installation can repair it without discarding the saved selection.
/// </summary>
public sealed class ContentModNotFoundException : InvalidOperationException
{
    public string ModID { get; }
    public string RequiredVersion { get; }

    /// <summary>
    /// Records the mod identity and optional exact release that could not be resolved.
    /// </summary>
    /// <param name="modID">The unavailable mod identifier.</param>
    /// <param name="requiredVersion">The required release, or null for an unversioned selection.</param>
    /// <param name="message">Optional additional guidance from the failing selection.</param>
    public ContentModNotFoundException(string modID, string requiredVersion, string message = null)
        : base(
            message
                ?? $"Mod '{modID}'{(string.IsNullOrEmpty(requiredVersion) ? string.Empty : $" version '{requiredVersion}'")} is not installed. Install that release or choose another version in the mod manager."
        )
    {
        ModID = modID;
        RequiredVersion = requiredVersion;
    }
}
