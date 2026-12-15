using System;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Supplies community metadata and downloadable files independently of package installation.
/// </summary>
public interface IThunderstoreClient
{
    /// <summary>
    /// Reads the public package catalog and its cacheable document.
    /// </summary>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The package listings and their JSON source.</returns>
    Task<(ThunderstorePackage[] Packages, string Json)> GetCatalogAsync(
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Reads the community's available filter choices.
    /// </summary>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The filter choices and their JSON source.</returns>
    Task<(ThunderstoreCommunityFilters Filters, string Json)> GetCommunityFiltersAsync(
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Streams one release to its transaction-owned destination.
    /// </summary>
    /// <param name="version">The requested release.</param>
    /// <param name="destination">The temporary download file.</param>
    /// <param name="progress">Reports the completed download fraction.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The completion of the download.</returns>
    Task DownloadAsync(
        ThunderstorePackageVersion version,
        string destination,
        Action<float> progress,
        CancellationToken cancellationToken
    );
}
