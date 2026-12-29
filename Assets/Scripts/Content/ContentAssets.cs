using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Loads and owns addressed media from application content and one active pack.
/// </summary>
public sealed class ContentAssets : IContentAssetSource, IDisposable
{
    private static readonly string[] _textureExtensions = { ".png", ".jpg", ".jpeg" };
    private readonly Dictionary<string, AudioClip> audioClips = new Dictionary<string, AudioClip>(
        StringComparer.Ordinal
    );
    private readonly Dictionary<string, Task<AudioClip>> audioLoads = new Dictionary<
        string,
        Task<AudioClip>
    >(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>(
        StringComparer.Ordinal
    );
    private readonly Dictionary<(string Address, bool Smooth), Task<Texture2D>> textureLoads =
        new();
    private readonly SemaphoreSlim textureLoadSlots = new(4);
    private readonly Dictionary<string, Texture2D> readableTextures = new Dictionary<
        string,
        Texture2D
    >(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture2D> smoothTextures = new Dictionary<
        string,
        Texture2D
    >(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture2D> alphaTintedTextures = new Dictionary<
        string,
        Texture2D
    >(StringComparer.Ordinal);
    private readonly Dictionary<Texture2D, FactionMaskColor> tintRoles = new();
    private readonly Dictionary<Texture2D, string> textureAddresses =
        new Dictionary<Texture2D, string>();
    private readonly Dictionary<Texture2D, RectInt> textureContentBounds =
        new Dictionary<Texture2D, RectInt>();
    private readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>(
        StringComparer.Ordinal
    );
    private readonly HashSet<string> unavailableTextures = new HashSet<string>(
        StringComparer.Ordinal
    );
    private readonly ContentFileResolver fileResolver;

    private bool disposed;

    /// <summary>
    /// Gets the absolute root of the external content directory.
    /// </summary>
    public string ContentRootPath { get; }

    /// <summary>
    /// Gets the absolute root of the active pack.
    /// </summary>
    public string PackRootPath { get; }

    /// <summary>
    /// Gets the active pack manifest supplied by the application.
    /// </summary>
    internal ContentPackDefinition PackDefinition { get; }

    /// <summary>
    /// Creates an asset store backed by a layered content resolver.
    /// </summary>
    /// <param name="resolver">The resolver that supplies base and modded content files.</param>
    /// <param name="packDefinition">The active pack manifest, when loading game content.</param>
    public ContentAssets(ContentFileResolver resolver, ContentPackDefinition packDefinition = null)
    {
        fileResolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        ContentRootPath = fileResolver.ContentRootPath;
        PackRootPath = fileResolver.PackRootPath;
        PackDefinition = packDefinition;
    }

    /// <summary>
    /// Loads every texture and audio clip declared by a preload manifest.
    /// </summary>
    /// <param name="manifest">The preload manifest to load.</param>
    /// <returns>A task that completes when every declared asset is resident.</returns>
    public Task PreloadAsync(ContentPreloadManifest manifest)
    {
        return PreloadAsync(manifest, CancellationToken.None);
    }

    /// <summary>
    /// Loads declared media while allowing the requesting scene to cancel between frames.
    /// </summary>
    /// <param name="manifest">The preload manifest to load.</param>
    /// <param name="cancellationToken">Cancels media requests after their owner shuts down.</param>
    /// <returns>A task that completes when every declared asset is resident or loading is canceled.</returns>
    public async Task PreloadAsync(
        ContentPreloadManifest manifest,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        if (manifest == null)
            throw new ArgumentNullException(nameof(manifest));
        if (manifest.TexturesPerFrame <= 0)
        {
            throw new InvalidDataException(
                "Content preload manifests require a positive TexturesPerFrame value."
            );
        }

        IEnumerable<string> texturePaths = manifest.Textures.Concat(
            manifest.TextureDirectories.SelectMany(GetTextureAddresses)
        );
        int loadedTextureCount = 0;
        foreach (string path in texturePaths.Distinct(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ =
                GetTexture(path)
                ?? throw new FileNotFoundException($"Preload texture was not found: {path}");
            loadedTextureCount++;
            if (loadedTextureCount % manifest.TexturesPerFrame == 0)
                await Task.Yield();
        }

        cancellationToken.ThrowIfCancellationRequested();
        Task audioPreload = Task.WhenAll(
            manifest.Audio.Distinct(StringComparer.Ordinal).Select(LoadAudioAsync)
        );
        await WaitForCompletionAsync(audioPreload, cancellationToken);
    }

    /// <summary>
    /// Enumerates texture addresses beneath one content directory.
    /// </summary>
    /// <param name="directoryAddress">The content directory address.</param>
    /// <returns>The discovered texture addresses.</returns>
    private IEnumerable<string> GetTextureAddresses(string directoryAddress)
    {
        string normalizedAddress = NormalizeAddress(directoryAddress);
        if (!fileResolver.DirectoryExists(normalizedAddress))
            throw new DirectoryNotFoundException(
                $"Content directory not found: {directoryAddress}"
            );

        return fileResolver
            .EnumerateFileAddresses(normalizedAddress)
            .Where(address =>
                _textureExtensions.Contains(
                    Path.GetExtension(address),
                    StringComparer.OrdinalIgnoreCase
                )
            )
            .Select(address => address[..^Path.GetExtension(address).Length]);
    }

    /// <summary>
    /// Resolves and caches a texture from an explicitly scoped content address.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <returns>The loaded texture, or null when the address cannot be loaded.</returns>
    public Texture2D GetTexture(string path)
    {
        return GetTexture(path, textures, true);
    }

    /// <summary>
    /// Distinguishes a cached lookup or decoding failure from a texture still loading.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <returns>Whether this content session has already ruled out the texture.</returns>
    internal bool IsTextureUnavailable(string path) =>
        unavailableTextures.Contains(NormalizeAddress(path));

    /// <summary>
    /// Checks whether a texture address resolves in the installed content.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <returns>Whether the addressed image file exists.</returns>
    internal bool HasTextureFile(string path)
    {
        ThrowIfDisposed();
        return ResolveOptionalAssetFile(path, _textureExtensions) != null;
    }

    /// <summary>
    /// Resolves an addressed texture without decoding it during a UI update.
    /// </summary>
    /// <param name="path">The relative content address.</param>
    /// <returns>The cached texture, or null when the file is unavailable.</returns>
    public Task<Texture2D> LoadTextureAsync(string path) => LoadTextureAsync(path, smooth: false);

    /// <summary>
    /// Loads smoothly filtered artwork without decoding it during a UI update.
    /// </summary>
    /// <param name="path">The relative content address.</param>
    /// <returns>The cached mipmapped texture, or null when the file is unavailable.</returns>
    public Task<Texture2D> LoadSmoothTextureAsync(string path) =>
        LoadTextureAsync(path, smooth: true);

    /// <summary>
    /// Resolves one texture sampling mode through the corresponding cache and pending loads.
    /// </summary>
    /// <param name="path">The relative content address.</param>
    /// <param name="smooth">Whether to use trilinear filtering and mipmaps.</param>
    /// <returns>The cached texture or the pending load for that sampling mode.</returns>
    private Task<Texture2D> LoadTextureAsync(string path, bool smooth)
    {
        ThrowIfDisposed();
        string address = NormalizeAddress(path);
        if (string.IsNullOrEmpty(address))
            return Task.FromResult<Texture2D>(null);
        Dictionary<string, Texture2D> cache = smooth ? smoothTextures : textures;
        if (cache.TryGetValue(address, out Texture2D cached) && cached != null)
            return Task.FromResult(cached);
        if (unavailableTextures.Contains(address))
            return Task.FromResult<Texture2D>(null);
        var key = (address, smooth);
        if (!textureLoads.TryGetValue(key, out Task<Texture2D> load))
        {
            load = LoadAndCacheTextureAsync(key);
            textureLoads.Add(key, load);
        }
        return load;
    }

    /// <summary>
    /// Shares one bounded background decode per address and sampling mode.
    /// </summary>
    /// <param name="key">The normalized address and its sampling mode.</param>
    /// <returns>The cache-owned texture, or null when the file is unavailable.</returns>
    private async Task<Texture2D> LoadAndCacheTextureAsync((string Address, bool Smooth) key)
    {
        (string address, bool smooth) = key;
        Dictionary<string, Texture2D> cache = smooth ? smoothTextures : textures;
        await Task.Yield();
        await textureLoadSlots.WaitAsync();
        try
        {
            if (disposed)
                return null;
            if (cache.TryGetValue(address, out Texture2D cached) && cached != null)
                return cached;
            if (unavailableTextures.Contains(address))
                return null;
            string path = ResolveOptionalAssetFile(address, _textureExtensions);
            if (path == null)
            {
                unavailableTextures.Add(address);
                return null;
            }

            DownloadedTextureParams parameters = DownloadedTextureParams.Default;
            parameters.readable = false;
            parameters.mipmapChain = smooth;
            using UnityWebRequest request = UnityWebRequestTexture.GetTexture(
                new Uri(path),
                parameters
            );
            await request.SendWebRequest();
            Texture2D texture =
                request.result == UnityWebRequest.Result.Success
                    ? DownloadHandlerTexture.GetContent(request)
                    : null;
            if (disposed || cache.TryGetValue(address, out cached) && cached != null)
            {
                DestroyAsset(texture);
                return disposed ? null : cached;
            }
            if (texture == null)
            {
                unavailableTextures.Add(address);
                return null;
            }

            texture.name = Path.GetFileNameWithoutExtension(path);
            texture.filterMode = smooth ? FilterMode.Trilinear : FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            cache[address] = texture;
            textureAddresses[texture] = address;
            return texture;
        }
        finally
        {
            textureLoads.Remove(key);
            textureLoadSlots.Release();
            if (disposed && textureLoads.Count == 0)
                textureLoadSlots.Dispose();
        }
    }

    /// <summary>
    /// Resolves and caches a mipmapped texture for artwork that is substantially reduced on screen.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <returns>The smoothly filtered texture, or null when the address cannot be loaded.</returns>
    public Texture2D GetSmoothTexture(string path)
    {
        return GetTexture(path, smoothTextures, true, true, FilterMode.Trilinear);
    }

    /// <summary>
    /// Resolves a shared alpha mask and caches a copy colored independently of its source RGB.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <param name="color">The color applied to every visible mask pixel.</param>
    /// <returns>The tinted mask texture, or null when the source cannot be loaded.</returns>
    public Texture2D GetAlphaTintedTexture(string path, Color32 color) =>
        GetAlphaTintedTexture(path, color, FactionMaskColor.None);

    /// <summary>
    /// Colors a shared mask and records the setting that owns this rendered texture.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <param name="color">The color applied to every visible mask pixel.</param>
    /// <param name="role">The editor setting that supplies the color, when known.</param>
    /// <returns>The cached tinted mask, or null when its source cannot be loaded.</returns>
    public Texture2D GetAlphaTintedTexture(string path, Color32 color, FactionMaskColor role)
    {
        ThrowIfDisposed();
        string normalizedPath = NormalizeAddress(path);
        if (string.IsNullOrEmpty(normalizedPath))
            return null;
        string key = FormattableString.Invariant(
            $"{normalizedPath}|{color.r:X2}{color.g:X2}{color.b:X2}{color.a:X2}|{role}"
        );
        if (alphaTintedTextures.TryGetValue(key, out Texture2D tinted) && tinted != null)
            return tinted;

        alphaTintedTextures.Remove(key);
        Texture2D source = GetTexture(normalizedPath, readableTextures, false);
        if (source == null)
            return null;
        Color32[] pixels = source.GetPixels32();
        for (int index = 0; index < pixels.Length; index++)
        {
            byte alpha = (byte)(pixels[index].a * color.a / 255);
            pixels[index] = new Color32(color.r, color.g, color.b, alpha);
        }
        tinted = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false)
        {
            name = source.name + "-tinted",
            filterMode = source.filterMode,
            wrapMode = source.wrapMode,
        };
        tinted.SetPixels32(pixels);
        tinted.Apply(false, false);
        alphaTintedTextures.Add(key, tinted);
        textureContentBounds[tinted] = CalculateTextureContentBounds(
            tinted.width,
            tinted.height,
            pixels
        );
        if (role != FactionMaskColor.None)
            tintRoles[tinted] = role;
        return tinted;
    }

    /// <summary>
    /// Identifies the color setting used to render a faction mask.
    /// </summary>
    /// <param name="texture">The generated texture presented by the preview.</param>
    /// <param name="role">The setting that supplied the texture's color.</param>
    /// <returns>True when the texture was generated for a known color setting.</returns>
    public bool TryGetTintRole(Texture2D texture, out FactionMaskColor role) =>
        tintRoles.TryGetValue(texture, out role);

    /// <summary>
    /// Normalizes an addressed texture without loading its file.
    /// </summary>
    /// <param name="address">The application- or pack-relative texture address.</param>
    /// <returns>The normalized address used by the texture caches.</returns>
    public string GetNormalizedTextureAddress(string address)
    {
        ThrowIfDisposed();
        return NormalizeAddress(address);
    }

    /// <summary>
    /// Finds the normalized content address that supplied an already loaded texture.
    /// </summary>
    /// <param name="texture">A texture owned by this asset store.</param>
    /// <param name="address">Receives its normalized content address.</param>
    /// <returns>True when the texture was loaded by this asset store.</returns>
    public bool TryGetTextureAddress(Texture2D texture, out string address)
    {
        ThrowIfDisposed();
        if (texture != null && textureAddresses.TryGetValue(texture, out address))
            return true;
        address = null;
        return false;
    }

    /// <summary>
    /// Gets the smallest texture rectangle containing every visible pixel.
    /// </summary>
    /// <param name="texture">The addressed texture to inspect.</param>
    /// <returns>The visible-pixel bounds, or the full texture when no tighter bounds are available.</returns>
    public RectInt GetTextureContentBounds(Texture2D texture)
    {
        ThrowIfDisposed();
        if (texture == null)
            return default;

        RectInt fullBounds = new RectInt(0, 0, texture.width, texture.height);
        if (textureContentBounds.TryGetValue(texture, out RectInt bounds))
            return bounds;
        if (!textureAddresses.TryGetValue(texture, out string address))
            return fullBounds;

        string filePath = ResolveOptionalAssetFile(address, _textureExtensions);
        if (filePath == null)
            return fullBounds;

        Texture2D readableTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            if (!ImageConversion.LoadImage(readableTexture, bytes, false))
                return fullBounds;

            bounds = CalculateTextureContentBounds(
                readableTexture.width,
                readableTexture.height,
                readableTexture.GetPixels32()
            );
            textureContentBounds[texture] = bounds;
            return bounds;
        }
        catch (IOException)
        {
            return fullBounds;
        }
        catch (UnauthorizedAccessException)
        {
            return fullBounds;
        }
        finally
        {
            DestroyAsset(readableTexture);
        }
    }

    /// <summary>
    /// Resolves and caches a readable RGBA32 texture shared by pointer masks and cursors.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <returns>The retained readable texture, or null when the address cannot be loaded.</returns>
    public Texture2D GetReadableTexture(string path)
    {
        Texture2D texture = GetTexture(path, readableTextures, false);
        if (texture == null || texture.format == TextureFormat.RGBA32)
            return texture;

        Texture2D readable = new Texture2D(
            texture.width,
            texture.height,
            TextureFormat.RGBA32,
            false
        )
        {
            name = texture.name,
            filterMode = texture.filterMode,
            wrapMode = texture.wrapMode,
        };
        readable.SetPixels32(texture.GetPixels32());
        readable.Apply(false, false);
        readableTextures[NormalizeAddress(path)] = readable;
        DestroyAsset(texture);
        return readable;
    }

    /// <summary>
    /// Resolves and caches a texture that meets Unity's hardware cursor requirements.
    /// </summary>
    /// <param name="path">The application content address.</param>
    /// <returns>The loaded cursor texture, or null when the address cannot be loaded.</returns>
    public Texture2D GetCursor(string path) => GetReadableTexture(path);

    /// <summary>
    /// Resolves and caches a texture with the requested CPU-readability.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="cache">The cache.</param>
    /// <param name="markNonReadable">Whether mark non readable.</param>
    /// <param name="mipChain">Whether to generate progressively smaller texture levels.</param>
    /// <param name="filterMode">The sampling mode applied when the texture is resized.</param>
    /// <returns>The requested texture.</returns>
    private Texture2D GetTexture(
        string path,
        IDictionary<string, Texture2D> cache,
        bool markNonReadable,
        bool mipChain = false,
        FilterMode filterMode = FilterMode.Point
    )
    {
        ThrowIfDisposed();
        string normalizedPath = NormalizeAddress(path);
        if (string.IsNullOrEmpty(normalizedPath))
            return null;
        if (cache.TryGetValue(normalizedPath, out Texture2D texture))
        {
            if (texture != null && (markNonReadable || texture.isReadable))
                return texture;

            // Unity can destroy transient editor-preview objects when a prefab stage closes while
            // domain reload is disabled. Never retain a dead Unity object in the content cache.
            cache.Remove(normalizedPath);
        }
        if (unavailableTextures.Contains(normalizedPath))
            return null;

        string filePath = ResolveOptionalAssetFile(normalizedPath, _textureExtensions);
        if (filePath == null)
        {
            unavailableTextures.Add(normalizedPath);
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain);
            if (!ImageConversion.LoadImage(texture, bytes, markNonReadable))
            {
                DestroyAsset(texture);
                unavailableTextures.Add(normalizedPath);
                return null;
            }
        }
        catch (IOException)
        {
            unavailableTextures.Add(normalizedPath);
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            unavailableTextures.Add(normalizedPath);
            return null;
        }

        texture.name = Path.GetFileNameWithoutExtension(filePath);
        texture.filterMode = filterMode;
        texture.wrapMode = TextureWrapMode.Clamp;
        cache.Add(normalizedPath, texture);
        textureAddresses[texture] = normalizedPath;
        return texture;
    }

    /// <summary>
    /// Resolves and caches a sprite backed by an addressed texture.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The requested sprite.</returns>
    public Sprite GetSprite(string path)
    {
        return GetSprite(path, Vector4.zero);
    }

    /// <summary>
    /// Resolves and caches a sprite backed by an addressed texture with an explicit border.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <param name="border">The sprite's nine-slice border in pixels.</param>
    /// <returns>The loaded sprite, or null when the address cannot be loaded.</returns>
    public Sprite GetSprite(string path, Vector4 border)
    {
        string normalizedPath = NormalizeAddress(path);
        if (string.IsNullOrEmpty(normalizedPath))
            return null;
        string cacheKey = CreateSpriteCacheKey(normalizedPath, border);
        if (sprites.TryGetValue(cacheKey, out Sprite sprite) && sprite != null)
            return sprite;

        sprites.Remove(cacheKey);
        Texture2D texture = GetTexture(normalizedPath);
        if (texture == null)
            return null;

        return CacheSprite(texture, cacheKey, border);
    }

    /// <summary>
    /// Reuses a sprite for a texture already drawn by a content control.
    /// </summary>
    /// <param name="texture">The rendered texture to display.</param>
    /// <returns>The cached sprite, or null when there is no texture.</returns>
    public Sprite GetSprite(Texture2D texture)
    {
        ThrowIfDisposed();
        if (texture == null)
            return null;

        string key = textureAddresses.TryGetValue(texture, out string address)
            ? CreateSpriteCacheKey(address, Vector4.zero)
            : $"Texture/{texture.GetInstanceID()}";
        if (sprites.TryGetValue(key, out Sprite sprite) && sprite != null)
            return sprite;
        return CacheSprite(texture, key, Vector4.zero);
    }

    /// <summary>
    /// Creates a full-texture sprite owned by the content store.
    /// </summary>
    /// <param name="texture">The backing texture.</param>
    /// <param name="cacheKey">The sprite's presentation key.</param>
    /// <param name="border">The optional nine-slice border.</param>
    /// <returns>The created sprite.</returns>
    private Sprite CacheSprite(Texture2D texture, string cacheKey, Vector4 border)
    {
        Sprite sprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            border
        );
        sprite.name = texture.name;
        sprites[cacheKey] = sprite;
        return sprite;
    }

    /// <summary>
    /// Creates a deterministic cache key for one addressed sprite presentation.
    /// </summary>
    /// <param name="normalizedPath">The normalized content address.</param>
    /// <param name="border">The sprite's nine-slice border.</param>
    /// <returns>The cache key.</returns>
    private static string CreateSpriteCacheKey(string normalizedPath, Vector4 border)
    {
        return FormattableString.Invariant(
            $"{normalizedPath}|{border.x:R},{border.y:R},{border.z:R},{border.w:R}"
        );
    }

    /// <summary>
    /// Resolves an addressed content file with the given extension to a safe absolute path,
    /// without loading it. Used by the model loader, which owns asynchronous glTF instantiation.
    /// </summary>
    /// <param name="address">The application- or pack-relative content address.</param>
    /// <param name="extension">The required file extension, including the leading dot.</param>
    /// <returns>The resolved absolute path, or null when the file cannot be found.</returns>
    public string ResolveFile(string address, string extension)
    {
        ThrowIfDisposed();
        return ResolveOptionalAssetFile(address, extension);
    }

    /// <summary>
    /// Asynchronously resolves and caches audio from an explicitly scoped content address.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <returns>A task containing the loaded audio clip.</returns>
    public Task<AudioClip> LoadAudioAsync(string path)
    {
        ThrowIfDisposed();
        string normalizedPath = NormalizeAddress(path);
        if (string.IsNullOrEmpty(normalizedPath))
            throw new ArgumentException("An audio content path is required.", nameof(path));
        if (audioClips.TryGetValue(normalizedPath, out AudioClip clip))
            return Task.FromResult(clip);
        if (audioLoads.TryGetValue(normalizedPath, out Task<AudioClip> load))
            return load;

        load = LoadAndCacheAudioAsync(normalizedPath);
        audioLoads.Add(normalizedPath, load);
        return load;
    }

    /// <summary>
    /// Waits for a shared asset operation without requiring the operation to share one caller's
    /// lifetime.
    /// </summary>
    /// <param name="operation">The shared operation to await.</param>
    /// <param name="cancellationToken">Cancels this caller's wait.</param>
    /// <returns>A task representing the caller's wait.</returns>
    private static async Task WaitForCompletionAsync(
        Task operation,
        CancellationToken cancellationToken
    )
    {
        if (!cancellationToken.CanBeCanceled)
        {
            await operation;
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        TaskCompletionSource<bool> cancellation = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        using CancellationTokenRegistration registration = cancellationToken.Register(() =>
            cancellation.TrySetResult(true)
        );
        Task completed = await Task.WhenAny(operation, cancellation.Task);
        if (completed != operation)
        {
            ObserveFailure(operation);
            cancellationToken.ThrowIfCancellationRequested();
        }

        try
        {
            await operation;
        }
        catch when (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Observes a shared operation that outlives a canceled caller.
    /// </summary>
    /// <param name="operation">The abandoned caller's shared operation.</param>
    private static void ObserveFailure(Task operation)
    {
        _ = operation.ContinueWith(
            completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously | TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default
        );
    }

    /// <summary>
    /// Gets audio that has already been loaded by a preload manifest.
    /// </summary>
    /// <param name="path">The application or pack content address.</param>
    /// <returns>The resident audio clip.</returns>
    public AudioClip GetPreloadedAudio(string path)
    {
        ThrowIfDisposed();
        string normalizedPath = NormalizeAddress(path);
        return audioClips.TryGetValue(normalizedPath, out AudioClip clip)
            ? clip
            : throw new InvalidOperationException($"Audio has not been preloaded at: {path}");
    }

    /// <summary>
    /// Resolves a video content address to a local file URL.
    /// </summary>
    /// <param name="path">The application or pack video address.</param>
    /// <returns>The local video file URL.</returns>
    public string GetVideoUrl(string path)
    {
        ThrowIfDisposed();
        return new Uri(ResolveAssetFile(path, ".mp4", ".webm")).AbsoluteUri;
    }

    /// <summary>
    /// Releases every texture and audio clip owned by this application asset store.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;

        foreach (AudioClip clip in audioClips.Values)
            DestroyAsset(clip);
        foreach (Sprite sprite in sprites.Values)
            DestroyAsset(sprite);
        foreach (Texture2D texture in textures.Values)
            DestroyAsset(texture);
        foreach (Texture2D texture in readableTextures.Values)
            DestroyAsset(texture);
        foreach (Texture2D texture in smoothTextures.Values)
            DestroyAsset(texture);
        foreach (Texture2D texture in alphaTintedTextures.Values)
            DestroyAsset(texture);

        audioClips.Clear();
        audioLoads.Clear();
        textures.Clear();
        readableTextures.Clear();
        smoothTextures.Clear();
        alphaTintedTextures.Clear();
        tintRoles.Clear();
        textureAddresses.Clear();
        textureContentBounds.Clear();
        sprites.Clear();
        unavailableTextures.Clear();
        disposed = true;
        if (textureLoads.Count == 0)
            textureLoadSlots.Dispose();
    }

    /// <summary>
    /// Calculates the smallest bottom-left-origin rectangle containing visible pixels.
    /// </summary>
    /// <param name="width">The texture width in pixels.</param>
    /// <param name="height">The texture height in pixels.</param>
    /// <param name="pixels">The bottom-up texture pixels.</param>
    /// <returns>The visible-pixel bounds, or the full texture when it is empty.</returns>
    private static RectInt CalculateTextureContentBounds(int width, int height, Color32[] pixels)
    {
        int minimumX = width;
        int minimumY = height;
        int maximumX = -1;
        int maximumY = -1;
        for (int index = 0; index < pixels.Length; index++)
        {
            if (pixels[index].a == 0)
                continue;

            int x = index % width;
            int y = index / width;
            minimumX = Mathf.Min(minimumX, x);
            minimumY = Mathf.Min(minimumY, y);
            maximumX = Mathf.Max(maximumX, x);
            maximumY = Mathf.Max(maximumY, y);
        }

        return maximumX < minimumX || maximumY < minimumY
            ? new RectInt(0, 0, width, height)
            : new RectInt(minimumX, minimumY, maximumX - minimumX + 1, maximumY - minimumY + 1);
    }

    /// <summary>
    /// Loads one audio file and stores the completed clip in this asset store.
    /// </summary>
    /// <param name="path">The normalized audio content address.</param>
    /// <returns>A task containing the loaded audio clip.</returns>
    private async Task<AudioClip> LoadAndCacheAudioAsync(string path)
    {
        await Task.Yield();
        try
        {
            ThrowIfDisposed();
            string filePath = ResolveAssetFile(path, ".wav", ".ogg", ".mp3");
            AudioType audioType = Path.GetExtension(filePath).ToLowerInvariant() switch
            {
                ".wav" => AudioType.WAV,
                ".ogg" => AudioType.OGGVORBIS,
                ".mp3" => AudioType.MPEG,
                _ => throw new IOException("Unsupported audio format. Use WAV, OGG, or MP3."),
            };
            using UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(
                new Uri(filePath).AbsoluteUri,
                audioType
            );
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                ThrowIfDisposed();
                await Task.Yield();
            }

            if (request.result != UnityWebRequest.Result.Success)
                throw new IOException(
                    $"Audio could not be loaded at '{filePath}': {request.error}"
                );

            AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
            if (clip == null)
                throw new IOException($"Audio could not be decoded at '{filePath}'.");

            if (disposed)
            {
                DestroyAsset(clip);
                throw new ObjectDisposedException(nameof(ContentAssets));
            }

            clip.name = Path.GetFileNameWithoutExtension(filePath);
            audioClips[path] = clip;
            return clip;
        }
        finally
        {
            audioLoads.Remove(path);
        }
    }

    /// <summary>
    /// Resolves a required asset file from an address and supported extensions.
    /// </summary>
    /// <param name="path">The explicitly scoped content address.</param>
    /// <param name="extensions">The supported file extensions.</param>
    /// <returns>The absolute existing file path.</returns>
    private string ResolveAssetFile(string path, params string[] extensions)
    {
        return ResolveOptionalAssetFile(path, extensions)
            ?? throw new FileNotFoundException($"Content file not found: {path}");
    }

    /// <summary>
    /// Resolves an optional asset file from an address and supported extensions.
    /// </summary>
    /// <param name="path">The explicitly scoped content address.</param>
    /// <param name="extensions">The supported file extensions.</param>
    /// <returns>The absolute existing file path, or null when no file matches.</returns>
    private string ResolveOptionalAssetFile(string path, params string[] extensions)
    {
        string normalizedPath = NormalizeAddress(path);
        if (string.IsNullOrEmpty(normalizedPath))
            return null;

        return fileResolver.ResolveFile(normalizedPath, extensions);
    }

    /// <summary>
    /// Normalizes a content address to forward-slash relative form.
    /// </summary>
    /// <param name="path">The content address to normalize.</param>
    /// <returns>The normalized address, or null when the input is null.</returns>
    private static string NormalizeAddress(string path)
    {
        if (path == null)
            return null;

        string normalizedPath = path.Trim();
        if (
            Path.IsPathRooted(normalizedPath)
            || normalizedPath.StartsWith("/", StringComparison.Ordinal)
            || normalizedPath.StartsWith("\\", StringComparison.Ordinal)
        )
            throw new ArgumentException("Content addresses must be relative.", nameof(path));

        return normalizedPath.Replace('\\', '/');
    }

    /// <summary>
    /// Destroys an owned Unity asset using the lifecycle appropriate to the current context.
    /// </summary>
    /// <param name="asset">The owned asset to destroy.</param>
    private static void DestroyAsset(UnityEngine.Object asset)
    {
        if (asset == null)
            return;
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(asset);
        else
            UnityEngine.Object.DestroyImmediate(asset);
    }

    /// <summary>
    /// Rejects asset operations after this store has been disposed.
    /// </summary>
    private void ThrowIfDisposed()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(ContentAssets));
    }
}
