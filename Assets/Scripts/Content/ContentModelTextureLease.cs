using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Keeps a model's textures alive for the lifetime of a UnityGLTF scene and its clones.
/// </summary>
internal sealed class ContentModelTextureLease : ScriptableObject
{
    private ContentModelTextureCache cache;

    /// <summary>
    /// Acquires a reference for a scene's reference-counted generic objects.
    /// </summary>
    /// <param name="textures">The shared textures for this model.</param>
    /// <returns>The object released by UnityGLTF with the last scene instance.</returns>
    internal static ContentModelTextureLease Acquire(ContentModelTextureCache textures)
    {
        var lease = CreateInstance<ContentModelTextureLease>();
        lease.cache = textures;
        textures.Retain();
        return lease;
    }

    /// <summary>
    /// Releases the scene's reference after UnityGLTF releases its last instance.
    /// </summary>
    [SuppressMessage("Roslynator", "RCS1213", Justification = "Invoked by Unity.")]
    private void OnDestroy() => cache?.Release();
}

/// <summary>
/// Shares the import of each compatible glTF texture across scenes of one model.
/// </summary>
internal sealed class ContentModelTextureCache
{
    private readonly Dictionary<
        (int Index, bool Linear, bool Normal, bool GpuOnly),
        Task<Texture2D>
    > loads = new();
    private int references;

    /// <summary>
    /// Retains the shared assets for another scene.
    /// </summary>
    internal void Retain() => references++;

    /// <summary>
    /// Destroys imported textures when every scene and its clones have been released.
    /// </summary>
    internal void Release()
    {
        if (--references != 0)
            return;
        foreach (var load in loads.Values)
            if (load.IsCompletedSuccessfully && load.Result is { } texture)
                ContentModelInstance.DestroyObject(texture);
        loads.Clear();
    }

    /// <summary>
    /// Coalesces concurrent requests for the same texture definition and import settings.
    /// </summary>
    /// <param name="key">The glTF texture index, including its sampler, and decoding options.</param>
    /// <param name="load">Imports a texture using the requesting scene's glTF data.</param>
    /// <returns>The cached or in-progress texture import.</returns>
    internal async Task<Texture2D> GetAsync(
        (int Index, bool Linear, bool Normal, bool GpuOnly) key,
        Func<Task<Texture2D>> load
    )
    {
        if (loads.TryGetValue(key, out var existing))
            return await existing;

        var pending = load();
        loads.Add(key, pending);
        try
        {
            var result = await pending;
            if (result == null)
                loads.Remove(key);
            return result;
        }
        catch
        {
            loads.Remove(key);
            throw;
        }
    }
}
