using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GLTF;
using GLTF.Schema;
using UnityEngine;
using UnityGLTF;
using UnityGLTF.Loader;
using UnityGLTF.Plugins;

/// <summary>
/// Loads models whose authored extensions require UnityGLTF's material, animation or LOD support.
/// Keeps a hidden template per scene so ships can share meshes and textures.
/// </summary>
internal sealed class ExtendedGltfModel : ContentModelResource
{
    private static readonly HashSet<string> _extensions = new(StringComparer.Ordinal)
    {
        "KHR_animation_pointer",
        "KHR_materials_anisotropy",
        "KHR_materials_clearcoat",
        "KHR_materials_dispersion",
        "KHR_materials_emissive_strength",
        "KHR_materials_ior",
        "KHR_materials_iridescence",
        "KHR_materials_sheen",
        "KHR_materials_specular",
        "KHR_materials_transmission",
        "KHR_materials_variants",
        "KHR_materials_volume",
        "MSFT_lod",
    };

    private readonly string filePath;
    private readonly GLTFRoot source;
    private readonly Dictionary<int, Task<SceneTemplate>> templates = new();
    private readonly CancellationTokenSource shutdown = new();
    private bool disposed;

    internal override IReadOnlyList<string> SceneNames { get; }
    internal override int? DefaultSceneIndex { get; }

    /// <summary>
    /// Records the source scene names and default index for the shared model cache.
    /// </summary>
    /// <param name="path">The GLB path.</param>
    /// <param name="root">The parsed model description.</param>
    private ExtendedGltfModel(string path, GLTFRoot root)
    {
        filePath = path;
        source = root;
        SceneNames = root.Scenes?.Select(scene => scene.Name).ToArray() ?? Array.Empty<string>();
        DefaultSceneIndex = root.Scene?.Id;
    }

    /// <summary>
    /// Loads the default scene of a model with extended features.
    /// </summary>
    /// <param name="path">The GLB path.</param>
    /// <param name="cancellationToken">Cancels the model load.</param>
    /// <returns>The extended model, or null for a model handled by the standard importer.</returns>
    internal static async Task<ContentModelResource> TryLoadAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        GLTFRoot root;
        using (Stream stream = File.OpenRead(path))
            GLTFParser.ParseJson(stream, out root);

        cancellationToken.ThrowIfCancellationRequested();
        if (
            root.ExtensionsUsed?.Any(_extensions.Contains) != true
            && root.ExtensionsRequired?.Any(_extensions.Contains) != true
        )
            return null;

        ExtendedGltfModel model = new(path, root);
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
    internal override bool HasGeometry(int sceneIndex)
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
    /// Instantiates an independent hierarchy from the scene template.
    /// </summary>
    /// <param name="parent">The destination transform.</param>
    /// <param name="cancellationToken">Cancels creating the instance.</param>
    /// <param name="sceneIndex">The scene to instantiate, or null for the default.</param>
    /// <returns>The instantiated model.</returns>
    public override async Task<ContentModelInstance> InstantiateAsync(
        Transform parent,
        CancellationToken cancellationToken,
        int? sceneIndex = null
    )
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(ExtendedGltfModel));
        if (parent == null)
            throw new ArgumentNullException(nameof(parent));
        cancellationToken.ThrowIfCancellationRequested();
        SceneTemplate template = await GetTemplateAsync(sceneIndex ?? DefaultSceneIndex ?? 0);
        cancellationToken.ThrowIfCancellationRequested();
        if (disposed)
            throw new ObjectDisposedException(nameof(ExtendedGltfModel));

        Transform scene = template.Model.Duplicate().transform;
        try
        {
            scene.SetParent(parent, false);
            Transform model = scene.childCount == 1 ? scene.GetChild(0) : scene;
            ContentModelInstance instance = template.Variants.CreateInstance(scene, model);
            scene.gameObject.SetActive(true);
            return instance;
        }
        catch
        {
            ContentModelInstance.DestroyHierarchy(scene);
            throw;
        }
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
        MaterialExtensionsImport materials =
            ScriptableObject.CreateInstance<MaterialExtensionsImport>();
        GLTFParser.ParseJson(file, out GLTFRoot model);
        file.Position = 0;
        GltfMaterialVariants variants = new(model);
        GameObject scene = null;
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
            using GLTFSceneImporter importer = new(model, file, options)
            {
                LoadUnreferencedImagesAndMaterials = variants.HasVariants,
            };
            await importer.LoadSceneAsync(
                index,
                showSceneObj: false,
                cancellationToken: cancellationToken
            );
            scene = importer.LastLoadedScene;
            cancellationToken.ThrowIfCancellationRequested();
            foreach (Animation animation in scene.GetComponentsInChildren<Animation>(true))
                animation.playAutomatically = false;
            variants.BindTemplate(scene, importer.MaterialCache);
            SceneTemplate result = new(scene.GetComponent<InstantiatedGLTFObject>(), variants);
            scene = null;
            return result;
        }
        finally
        {
            ContentModelInstance.DestroyObject(materials);
            if (scene != null)
                ContentModelInstance.DestroyHierarchy(scene.transform);
        }
    }

    /// <summary>
    /// Cancels pending template imports and releases completed templates.
    /// </summary>
    public override void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        shutdown.Cancel();
        foreach (Task<SceneTemplate> template in templates.Values)
            if (template.IsCompletedSuccessfully)
                ContentModelInstance.DestroyHierarchy(template.Result.Model.transform);
        templates.Clear();
        shutdown.Dispose();
    }

    private sealed class SceneTemplate
    {
        public InstantiatedGLTFObject Model { get; }
        public GltfMaterialVariants Variants { get; }

        /// <summary>
        /// Stores the imported scene and its variant mappings.
        /// </summary>
        /// <param name="model">The imported template.</param>
        /// <param name="variants">The imported material mappings.</param>
        public SceneTemplate(InstantiatedGLTFObject model, GltfMaterialVariants variants)
        {
            Model = model;
            Variants = variants;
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
