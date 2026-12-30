using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Video;

/// <summary>
/// Checks referenced media with the runtime decoders without retaining a pack-sized asset cache.
/// </summary>
internal static class ContentEditorMediaValidator
{
    /// <summary>
    /// Checks the selected file against the exit control's animation grid before it is used.
    /// </summary>
    /// <param name="path">The local path of the animation sheet.</param>
    internal static void ValidateExitAnimation(string path)
    {
        var sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!ImageConversion.LoadImage(sheet, File.ReadAllBytes(path), true))
                throw new ArgumentException("The exit animation sheet could not be decoded.");
            MainMenuExitPresentation.ValidateAnimationSheet(sheet);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("The exit animation sheet could not be read.", exception);
        }
        finally
        {
            DestroyTemporary(sheet);
        }
    }

    /// <summary>
    /// Loads one referenced asset and releases all temporary decoder resources.
    /// </summary>
    /// <param name="resolver">The project's content layers.</param>
    /// <param name="address">The scoped media address.</param>
    /// <param name="type">The field's declared media category.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <param name="validateScenes">Checks any ship-specific scenes in the loaded GLB.</param>
    /// <returns>The completion of decoding or a descriptive validation failure.</returns>
    internal static async Task ValidateAsync(
        ContentFileResolver resolver,
        string address,
        ContentPackEditorMediaType type,
        CancellationToken cancellationToken,
        Func<ContentModelCache, Task> validateScenes = null
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        using ContentAssets assets = new ContentAssets(resolver);
        try
        {
            switch (type)
            {
                case ContentPackEditorMediaType.Image:
                    if (assets.GetTexture(address) == null)
                        throw new InvalidDataException("Image could not be decoded.");
                    break;
                case ContentPackEditorMediaType.Audio:
                    await ValidateAudioAsync(assets, address, cancellationToken);
                    break;
                case ContentPackEditorMediaType.Model:
                    await ValidateModelAsync(assets, address, cancellationToken, validateScenes);
                    break;
                case ContentPackEditorMediaType.Video:
                    string url = assets.GetVideoUrl(address);
                    if (!LaunchArguments.DisableVideos)
                        await ValidateVideoAsync(url, cancellationToken);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(type));
            }
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidDataException(
                $"Media could not be loaded: {address}. {exception.Message}",
                exception
            );
        }
    }

    /// <summary>
    /// Cancels an isolated asset store when its audio request is no longer needed.
    /// </summary>
    /// <param name="assets">The store owned exclusively by this validation check.</param>
    /// <param name="address">The scoped audio address.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The completion of loading and request cleanup.</returns>
    private static async Task ValidateAudioAsync(
        ContentAssets assets,
        string address,
        CancellationToken cancellationToken
    )
    {
        Task<AudioClip> pending = assets.LoadAudioAsync(address);
        while (!pending.IsCompleted)
        {
            if (cancellationToken.IsCancellationRequested)
                assets.Dispose();
            await Task.Yield();
        }
        try
        {
            await pending;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Instantiates the model's main scene under an inactive temporary parent before releasing it.
    /// </summary>
    /// <param name="assets">The isolated asset store owned by this validation.</param>
    /// <param name="address">The scoped model address.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <param name="validateScenes">Checks any ship-specific scenes using the same model cache.</param>
    /// <returns>The completion of parsing and scene validation.</returns>
    private static async Task ValidateModelAsync(
        ContentAssets assets,
        string address,
        CancellationToken cancellationToken,
        Func<ContentModelCache, Task> validateScenes
    )
    {
        GameObject host = new GameObject("Content validation model")
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        host.SetActive(false);
        try
        {
            using ContentModelCache models = new ContentModelCache(assets);
            using CancellationTokenRegistration registration = cancellationToken.Register(
                models.Dispose
            );
            using ContentModelInstance instance = await models.InstantiateAsync(
                address,
                host.transform,
                cancellationToken
            );
            if (validateScenes != null)
                await validateScenes(models);
        }
        finally
        {
            DestroyTemporary(host);
        }
    }

    /// <summary>
    /// Prepares a video with the platform decoder without showing frames or playing its audio.
    /// </summary>
    /// <param name="url">The resolved local video URL.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The completion of decoder preparation.</returns>
    private static async Task ValidateVideoAsync(string url, CancellationToken cancellationToken)
    {
        GameObject host = new GameObject("Content validation video")
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        try
        {
            VideoPlayer player = host.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.renderMode = VideoRenderMode.APIOnly;
            player.audioOutputMode = VideoAudioOutputMode.None;
            player.source = VideoSource.Url;
            player.url = url;
            string failure = null;
            player.errorReceived += (_, message) => failure = message;
            player.Prepare();
            while (!player.isPrepared)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (failure != null)
                    throw new InvalidDataException(failure);
#if UNITY_EDITOR
                if (!Application.isPlaying)
                    UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
#endif
                await Task.Yield();
            }
            player.Stop();
        }
        finally
        {
            DestroyTemporary(host);
        }
    }

    /// <summary>
    /// Releases a temporary decoder or texture in the running tool and in edit mode.
    /// </summary>
    /// <param name="resource">The temporary object owned by the validator.</param>
    private static void DestroyTemporary(UnityEngine.Object resource)
    {
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(resource);
        else
            UnityEngine.Object.DestroyImmediate(resource);
    }
}
