using System;
using System.Collections.Generic;

/// <summary>
/// Identifies a game-pack release unavailable in the current installation.
/// </summary>
public sealed class ContentPackNotFoundException : InvalidOperationException
{
    public IReadOnlyList<ContentPackDependency> MissingPacks { get; }
    public string PackID { get; }
    public string RequiredVersion { get; }
    public string DiagnosticDetails { get; }

    /// <summary>
    /// Finds a missing native pack through a wrapping authoring or deserialization failure.
    /// </summary>
    /// <param name="exception">The reported operation failure.</param>
    /// <returns>The missing pack, or null when the failure has another cause.</returns>
    public static ContentPackNotFoundException FromException(Exception exception)
    {
        for (Exception detail = exception; detail != null; detail = detail.InnerException)
            if (detail is ContentPackNotFoundException missing)
                return missing;
        return null;
    }

    /// <summary>
    /// Separates a recoverable missing-pack message from its installation diagnostics.
    /// </summary>
    /// <param name="packID">The unavailable native game-pack identifier.</param>
    /// <param name="requiredVersion">The required release, or null when none was specified.</param>
    /// <param name="diagnosticDetails">The searched installation and discovered definitions.</param>
    /// <param name="missingPacks">All known gaps in the same pinned inheritance chain.</param>
    internal ContentPackNotFoundException(
        string packID,
        string requiredVersion,
        string diagnosticDetails,
        IReadOnlyList<ContentPackDependency> missingPacks = null
    )
        : base(
            string.IsNullOrEmpty(requiredVersion)
                ? $"Game pack '{packID}' couldn't be found in this installation."
                : $"Game pack '{packID}' version '{requiredVersion}' couldn't be found in this installation."
        )
    {
        MissingPacks =
            missingPacks
            ?? new[]
            {
                new ContentPackDependency { ID = packID, Version = requiredVersion },
            };
        PackID = packID;
        RequiredVersion = requiredVersion;
        DiagnosticDetails = diagnosticDetails;
    }
}
