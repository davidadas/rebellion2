using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GLTF;
using GLTF.Schema;
using UnityEngine;
using UnityGLTF;
using UnityGLTF.Loader;
using UnityGLTF.Plugins;

/// <summary>
/// Loads GLB scenes and keeps hidden templates so instances share meshes and textures.
/// </summary>
internal sealed class ContentModelLoader : IDisposable
{
    private const uint _glbMagic = 0x46546c67;
    private const uint _glbJsonChunk = 0x4e4f534a;

    private readonly string filePath;
    private readonly GLTFRoot source;
    private readonly bool needsHdrTarget;
    private readonly bool usesTransmission;
    private readonly ContentModelTextureCache sharedTextures;
    private readonly Dictionary<int, Task<SceneTemplate>> templates = new();
    private readonly CancellationTokenSource shutdown = new();
    private bool disposed;

    internal IReadOnlyList<string> SceneNames { get; }
    internal int? DefaultSceneIndex { get; }

    /// <summary>
    /// Records the source scene names and default index for the shared model cache.
    /// </summary>
    /// <param name="path">The GLB path.</param>
    /// <param name="root">The parsed model description.</param>
    private ContentModelLoader(string path, GLTFRoot root)
    {
        filePath = path;
        source = root;
        SceneNames = root.Scenes?.Select(scene => scene.Name).ToArray() ?? Array.Empty<string>();
        DefaultSceneIndex = root.Scene?.Id;
        if (SceneNames.Count > 1 && root.Textures is { Count: > 0 })
            sharedTextures = new ContentModelTextureCache();
        usesTransmission = root.ExtensionsUsed?.Contains("KHR_materials_transmission") == true;
        needsHdrTarget =
            usesTransmission
            || root.ExtensionsUsed?.Contains("KHR_materials_emissive_strength") == true;
    }

    /// <summary>
    /// Reads scene names from the GLB's JSON chunk without importing its geometry or textures.
    /// </summary>
    /// <param name="path">The local GLB file.</param>
    /// <returns>The scene names and default index, or null when the metadata is invalid.</returns>
    internal static (IReadOnlyList<string> Names, int? DefaultIndex)? ReadSceneMetadata(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using BinaryReader reader = new(stream);
        if (
            stream.Length < 20
            || reader.ReadUInt32() != _glbMagic
            || reader.ReadUInt32() != 2
            || reader.ReadUInt32() != stream.Length
        )
            return null;

        uint length = reader.ReadUInt32();
        if (
            reader.ReadUInt32() != _glbJsonChunk
            || length > int.MaxValue
            || length > stream.Length - stream.Position
        )
            return null;

        SceneDirectory directory = new();
        try
        {
            JsonUtility.FromJsonOverwrite(
                Encoding.UTF8.GetString(reader.ReadBytes((int)length)),
                directory
            );
        }
        catch (ArgumentException)
        {
            return null;
        }

        if (directory.scenes is not { Length: > 0 } scenes)
            return null;
        return (
            Array.ConvertAll(scenes, scene => scene?.name),
            directory.scene >= 0 ? directory.scene : null
        );
    }

    /// <summary>
    /// Loads the default scene and records the scene metadata for the cache.
    /// </summary>
    /// <param name="path">The GLB path.</param>
    /// <param name="cancellationToken">Cancels the model load.</param>
    /// <returns>The loaded model resource.</returns>
    internal static async Task<ContentModelLoader> LoadAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("A GLB file path is required.", nameof(path));

        cancellationToken.ThrowIfCancellationRequested();
        GLTFRoot root;
        using (Stream stream = File.OpenRead(path))
            GLTFParser.ParseJson(stream, out root);

        ContentModelLoader model = new(path, root);
        try
        {
            using CancellationTokenRegistration registration = cancellationToken.Register(
                model.shutdown.Cancel
            );
            await model.GetTemplateAsync(model.DefaultSceneIndex ?? 0);
            cancellationToken.ThrowIfCancellationRequested();
            return model;
        }
        catch
        {
            model.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Checks the authored scene tree for meshes with vertex data.
    /// </summary>
    /// <param name="sceneIndex">The scene index.</param>
    /// <returns>Whether the scene contains geometry.</returns>
    internal bool HasGeometry(int sceneIndex)
    {
        if ((uint)sceneIndex >= (uint)SceneNames.Count || source.Scenes[sceneIndex].Nodes == null)
            return false;
        Stack<NodeId> pending = new(source.Scenes[sceneIndex].Nodes);
        HashSet<int> visited = new();
        while (pending.TryPop(out NodeId node))
        {
            if (!visited.Add(node.Id))
                continue;
            if (
                node.Value.Mesh?.Value.Primitives.Any(primitive =>
                    primitive.Attributes.TryGetValue("POSITION", out AccessorId positions)
                    && positions.Value.Count > 0
                ) == true
            )
                return true;
            if (node.Value.Children != null)
                foreach (NodeId child in node.Value.Children)
                    pending.Push(child);
        }
        return false;
    }

    /// <summary>
    /// Imports a selected scene into the cache before the caller commits to battle.
    /// </summary>
    /// <param name="sceneIndex">The selected detail scene.</param>
    /// <returns>The template import task.</returns>
    internal Task PreloadSceneAsync(int sceneIndex) => GetTemplateAsync(sceneIndex);

    /// <summary>
    /// Instantiates an independent hierarchy from the scene template.
    /// </summary>
    /// <param name="parent">The destination transform.</param>
    /// <param name="cancellationToken">Cancels creating the instance.</param>
    /// <param name="sceneIndex">The scene to instantiate, or null for the default.</param>
    /// <returns>The instantiated model.</returns>
    public async Task<ContentModelInstance> InstantiateAsync(
        Transform parent,
        CancellationToken cancellationToken,
        int? sceneIndex = null
    )
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(ContentModelLoader));
        if (parent == null)
            throw new ArgumentNullException(nameof(parent));
        cancellationToken.ThrowIfCancellationRequested();
        SceneTemplate template = await GetTemplateAsync(sceneIndex ?? DefaultSceneIndex ?? 0);
        cancellationToken.ThrowIfCancellationRequested();
        if (disposed)
            throw new ObjectDisposedException(nameof(ContentModelLoader));

        return ContentModelInstance.Instantiate(
            template.Model,
            parent,
            template.Variants,
            template.CameraAspects,
            needsHdrTarget,
            usesTransmission
        );
    }

    /// <summary>
    /// Reuses the import task for concurrent requests for the same scene.
    /// </summary>
    /// <param name="index">The authored scene index.</param>
    /// <returns>The scene template task.</returns>
    private Task<SceneTemplate> GetTemplateAsync(int index)
    {
        if ((uint)index >= (uint)SceneNames.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (!templates.TryGetValue(index, out Task<SceneTemplate> template))
        {
            template = LoadTemplateAsync(index, shutdown.Token);
            templates.Add(index, template);
        }
        return template;
    }

    /// <summary>
    /// Imports a hidden template with advanced materials, embedded cameras and authored clips.
    /// </summary>
    /// <param name="index">The authored scene index.</param>
    /// <param name="cancellationToken">Cancels loading when the cache closes.</param>
    /// <returns>The loaded template and its material variants.</returns>
    private async Task<SceneTemplate> LoadTemplateAsync(
        int index,
        CancellationToken cancellationToken
    )
    {
        using Stream file = File.OpenRead(filePath);
        GLTFParser.ParseJson(file, out GLTFRoot model);
        file.Position = 0;
        GltfMaterialVariants variants = new(model);
        MaterialExtensionsImport materials =
            ScriptableObject.CreateInstance<MaterialExtensionsImport>();
        ContentSceneImporter importer = null;
        ContentModelTextureLease textureLease = null;
        bool retained = false;
        try
        {
            ImportOptions options = new()
            {
                DataLoader = new ModelFileLoader(Path.GetDirectoryName(filePath)),
            };
            options.ImportContext.Plugins.RemoveAll(plugin =>
                plugin
                    is AnimationPointerImportContext
                        or LodsImportContext
                        or MaterialExtensionsImportContext
            );
            options.ImportContext.Plugins.Add(new AnimationPointerImportContext());
            options.ImportContext.Plugins.Add(new LodsImportContext());
            options.ImportContext.Plugins.Add(materials.CreateInstance(options.ImportContext));
            options.ImportContext.Plugins.Add(variants);
            importer = new ContentSceneImporter(model, file, options, sharedTextures)
            {
                LoadUnreferencedImagesAndMaterials = variants.HasVariants,
            };
            if (sharedTextures != null)
            {
                textureLease = ContentModelTextureLease.Acquire(sharedTextures);
                importer.GenericObjectReferences.Add(textureLease);
            }
            await importer.LoadSceneAsync(
                index,
                showSceneObj: false,
                cancellationToken: cancellationToken
            );
            GameObject scene = importer.LastLoadedScene;
            cancellationToken.ThrowIfCancellationRequested();
            // The cache survives scene transitions and owns the hidden template.
            if (Application.isPlaying)
                UnityEngine.Object.DontDestroyOnLoad(scene);
            foreach (var material in importer.MaterialCache)
            {
                material?.UnityMaterialWithVertexColor?.SetShaderPassEnabled("MotionVectors", true);
                material?.UnityMaterialWithVertexColor?.SetShaderPassEnabled("MOTIONVECTORS", true);
            }
            variants.BindTemplate(scene, importer.MaterialCache);
            SceneTemplate result = new(
                scene.GetComponent<InstantiatedGLTFObject>(),
                variants,
                importer.GetCameraAspects()
            );
            retained = true;
            return result;
        }
        finally
        {
            importer?.DetachSharedTextures();
            // Once the scene has its reference-counted data, UnityGLTF owns the lease.
            if (
                textureLease != null
                && (
                    importer.CreatedObject == null
                    || importer.CreatedObject.GetComponent<InstantiatedGLTFObject>()?.CachedData
                        == null
                )
            )
                ContentModelInstance.DestroyObject(textureLease);
            ContentModelInstance.DestroyObject(materials);
            if (!retained && importer?.CreatedObject is { } scene && scene != null)
                ContentModelInstance.DestroyHierarchy(scene.transform);
            importer?.Dispose();
        }
    }

    /// <summary>
    /// Cancels pending template imports and releases completed templates.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        shutdown.Cancel();
        foreach (Task<SceneTemplate> template in templates.Values)
            if (template.IsCompletedSuccessfully && template.Result.Model != null)
                ContentModelInstance.DestroyHierarchy(template.Result.Model.transform);
        templates.Clear();
        shutdown.Dispose();
    }

    [Serializable]
    private sealed class SceneDirectory
    {
        public int scene = -1;
        public SceneName[] scenes;
    }

    [Serializable]
    private sealed class SceneName
    {
        public string name;
    }

    private sealed class SceneTemplate
    {
        public InstantiatedGLTFObject Model { get; }
        public GltfMaterialVariants Variants { get; }
        public float[] CameraAspects { get; }

        /// <summary>
        /// Stores the imported scene and its variant mappings.
        /// </summary>
        /// <param name="model">The imported template.</param>
        /// <param name="variants">The imported material mappings.</param>
        /// <param name="cameraAspects">The imported cameras' authored aspect ratios.</param>
        public SceneTemplate(
            InstantiatedGLTFObject model,
            GltfMaterialVariants variants,
            float[] cameraAspects
        )
        {
            Model = model;
            Variants = variants;
            CameraAspects = cameraAspects;
        }
    }

    private sealed class ModelFileLoader : IDataLoader
    {
        private readonly string directory;

        /// <summary>
        /// Resolves model sidecar files against the GLB directory.
        /// </summary>
        /// <param name="directory">The directory holding the GLB.</param>
        public ModelFileLoader(string directory) => this.directory = directory;

        /// <summary>
        /// Opens a relative model resource from disk.
        /// </summary>
        /// <param name="relativeFilePath">The model's relative resource URI.</param>
        /// <returns>The open resource stream.</returns>
        public Task<Stream> LoadStreamAsync(string relativeFilePath)
        {
            string path = Uri.UnescapeDataString(relativeFilePath);
            if (Path.IsPathRooted(path) || Uri.TryCreate(path, UriKind.Absolute, out _))
                throw new InvalidDataException($"Model resource must use a relative path: {path}");
            return Task.FromResult<Stream>(
                File.OpenRead(ContentFileResolver.ResolveWithinRoot(directory, path))
            );
        }
    }
}
