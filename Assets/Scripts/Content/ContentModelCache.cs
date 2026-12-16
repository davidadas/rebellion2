using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Owns parsed GLB resources for the application lifetime and creates lightweight scene instances
/// from them. Repeated requests for one address share the same load task.
/// </summary>
public sealed class ContentModelCache : IDisposable
{
    private readonly ContentAssets contentAssets;
    private readonly Dictionary<string, Task<ContentModelLoader>> loads = new Dictionary<
        string,
        Task<ContentModelLoader>
    >(StringComparer.Ordinal);
    private readonly CancellationTokenSource shutdown = new CancellationTokenSource();
    private bool disposed;

    /// <summary>
    /// Creates a model cache backed by the active external content source.
    /// </summary>
    /// <param name="assets">The assets.</param>
    public ContentModelCache(ContentAssets assets)
    {
        contentAssets = assets ?? throw new ArgumentNullException(nameof(assets));
    }

    /// <summary>
    /// Parses all requested models so later scene instantiation does not touch disk or decode GLB data.
    /// </summary>
    /// <param name="addresses">The addresses.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public Task PreloadAsync(IEnumerable<string> addresses)
    {
        ThrowIfDisposed();
        if (addresses == null)
            throw new ArgumentNullException(nameof(addresses));

        return Task.WhenAll(addresses.Distinct(StringComparer.Ordinal).Select(GetOrLoadAsync));
    }

    /// <summary>
    /// Returns the scene names in glTF index order and the file's default scene index.
    /// </summary>
    /// <param name="address">The model's content address.</param>
    /// <param name="cancellationToken">Cancels access to the model.</param>
    /// <returns>The parsed model's scene names and default scene index.</returns>
    public async Task<(IReadOnlyList<string> Names, int? DefaultIndex)> GetScenesAsync(
        string address,
        CancellationToken cancellationToken
    )
    {
        ThrowIfDisposed();
        ContentModelLoader resource = await GetOrLoadAsync(address);
        cancellationToken.ThrowIfCancellationRequested();
        return (resource.SceneNames, resource.DefaultSceneIndex);
    }

    /// <summary>
    /// Gets scene metadata without starting a model import.
    /// </summary>
    /// <param name="address">The model's content address.</param>
    /// <returns>The available scene metadata, or null when it could not be read.</returns>
    internal (IReadOnlyList<string> Names, int? DefaultIndex)? ReadSceneMetadata(string address)
    {
        ThrowIfDisposed();
        if (
            loads.TryGetValue(address, out Task<ContentModelLoader> load)
            && load.IsCompletedSuccessfully
        )
            return (load.Result.SceneNames, load.Result.DefaultSceneIndex);

        string filePath = contentAssets.ResolveFile(address, ".glb");
        return filePath == null ? null : ContentModelLoader.ReadSceneMetadata(filePath);
    }

    /// <summary>
    /// Checks the selected scene for geometry and loads its assets into the cache.
    /// </summary>
    /// <param name="address">The model's content address.</param>
    /// <param name="sceneIndex">The scene to inspect.</param>
    /// <param name="cancellationToken">Cancels access to the model.</param>
    /// <returns>Whether the scene has geometry and was prepared.</returns>
    internal async Task<bool> PreloadSceneAsync(
        string address,
        int sceneIndex,
        CancellationToken cancellationToken
    )
    {
        ThrowIfDisposed();
        ContentModelLoader resource = await GetOrLoadAsync(address);
        cancellationToken.ThrowIfCancellationRequested();
        if (!resource.HasGeometry(sceneIndex))
            return false;
        await resource.PreloadSceneAsync(sceneIndex);
        cancellationToken.ThrowIfCancellationRequested();
        return true;
    }

    /// <summary>
    /// Instantiates a parsed model beneath an authored scene transform.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <param name="parent">The parent.</param>
    /// <param name="cancellationToken">Cancels model instantiation.</param>
    /// <param name="sceneIndex">The GLB scene to instantiate, or null for its main scene.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task<ContentModelInstance> InstantiateAsync(
        string address,
        Transform parent,
        CancellationToken cancellationToken,
        int? sceneIndex = null
    )
    {
        ThrowIfDisposed();
        ContentModelLoader resource = await GetOrLoadAsync(address);
        cancellationToken.ThrowIfCancellationRequested();
        return await resource.InstantiateAsync(parent, cancellationToken, sceneIndex);
    }

    /// <summary>
    /// Releases all successfully parsed model resources.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        shutdown.Cancel();
        foreach (Task<ContentModelLoader> load in loads.Values)
        {
            if (load.Status == TaskStatus.RanToCompletion)
                load.Result.Dispose();
        }

        loads.Clear();
        shutdown.Dispose();
    }

    /// <summary>
    /// Returns the shared parse task for an address, starting it when necessary.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private Task<ContentModelLoader> GetOrLoadAsync(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            throw new ArgumentException("A model content address is required.", nameof(address));
        if (loads.TryGetValue(address, out Task<ContentModelLoader> load))
            return load;

        string filePath =
            contentAssets.ResolveFile(address, ".glb")
            ?? throw new InvalidOperationException($"Content model is missing: {address}");
        load = LoadOwnedResourceAsync(filePath);
        loads.Add(address, load);
        return load;
    }

    /// <summary>
    /// Loads a resource owned by this cache and releases it if shutdown wins the load race.
    /// </summary>
    /// <param name="filePath">The file path.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private async Task<ContentModelLoader> LoadOwnedResourceAsync(string filePath)
    {
        ContentModelLoader resource = await ContentModelLoader.LoadAsync(filePath, shutdown.Token);
        if (!disposed)
            return resource;

        resource.Dispose();
        throw new ObjectDisposedException(nameof(ContentModelCache));
    }

    /// <summary>
    /// Rejects model operations after application-owned resources have been released.
    /// </summary>
    private void ThrowIfDisposed()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(ContentModelCache));
    }
}
