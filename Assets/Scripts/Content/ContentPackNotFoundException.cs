using System;

/// <summary>
/// Identifies a game-pack release unavailable in the current installation.
/// </summary>
public sealed class ContentPackNotFoundException : InvalidOperationException
{
    public string PackID { get; }
    public string RequiredVersion { get; }
    public string DiagnosticDetails { get; }

    /// <summary>
    /// Separates a recoverable missing-pack message from its installation diagnostics.
    /// </summary>
    /// <param name="packID">The unavailable native game-pack identifier.</param>
    /// <param name="requiredVersion">The required release, or null when none was specified.</param>
    /// <param name="diagnosticDetails">The searched installation and discovered definitions.</param>
    internal ContentPackNotFoundException(
        string packID,
        string requiredVersion,
        string diagnosticDetails
    )
        : base(
            string.IsNullOrEmpty(requiredVersion)
                ? $"Game pack '{packID}' couldn't be found in this installation."
                : $"Game pack '{packID}' version '{requiredVersion}' couldn't be found in this installation."
        )
    {
        PackID = packID;
        RequiredVersion = requiredVersion;
        DiagnosticDetails = diagnosticDetails;
    }
}
