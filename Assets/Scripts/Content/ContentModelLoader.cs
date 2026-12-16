using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using GLTFast.Materials;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Loads GLB models from installation content into a scene hierarchy using glTFast. This is kept
/// separate from <see cref="ContentAssets"/>, which owns synchronous textures and preloaded audio.
/// </summary>
public static class ContentModelLoader
{
    private const uint _glbMagic = 0x46546c67;
    private const uint _glbJsonChunk = 0x4e4f534a;

    private static IMaterialGenerator materialGenerator;

    /// <summary>
    /// Binds the companion editor's shipped shaders for glTFast's material generation.
    /// </summary>
    /// <param name="shaders">The shader assets referenced by the editor scene.</param>
    public static void ConfigureMaterialShaders(IReadOnlyList<Shader> shaders)
    {
        RenderPipelineAsset pipelineAsset =
            QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline;
        if (pipelineAsset is UniversalRenderPipelineAsset pipeline)
            materialGenerator = new ReferencedUrpMaterialGenerator(pipeline, shaders);
    }

    /// <summary>
    /// Parses a GLB into a reusable model resource without instantiating its scene.
    /// </summary>
    /// <param name="filePath">The file path.</param>
    /// <param name="cancellationToken">Cancels GLB loading.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    internal static async Task<ContentModelResource> LoadResourceAsync(
        string filePath,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("A GLB file path is required.", nameof(filePath));

        IDeferAgent deferAgent = Application.isPlaying ? null : new UninterruptedDeferAgent();
        GltfImport gltf = new GltfImport(
            deferAgent: deferAgent,
            materialGenerator: materialGenerator
        );
        try
        {
            bool loaded = await gltf.LoadFile(
                filePath,
                importSettings: new ImportSettings { GenerateMipMaps = true },
                cancellationToken: cancellationToken
            );
            cancellationToken.ThrowIfCancellationRequested();
            if (!loaded)
                throw new InvalidOperationException($"glTFast rejected the GLB file: {filePath}");

            for (int index = 0; index < gltf.MaterialCount; index++)
            {
                Material material = gltf.GetMaterial(index);
                if (material == null)
                    continue;
                // The active shader passes can change when the first camera initializes URP.
                material.SetShaderPassEnabled("MotionVectors", true);
                material.SetShaderPassEnabled("MOTIONVECTORS", true);
            }

            return new ContentModelResource(gltf, filePath);
        }
        catch (Exception exception)
        {
            gltf.Dispose();
            if (exception is OperationCanceledException)
                throw;
            throw new InvalidOperationException($"Failed to load GLB model: {filePath}", exception);
        }
    }

    /// <summary>
    /// Reads scene metadata from the GLB's JSON chunk without opening its mesh or texture data.
    /// </summary>
    /// <param name="filePath">The local GLB file.</param>
    /// <returns>The scene names and default index when the JSON chunk can be read.</returns>
    internal static (IReadOnlyList<string> Names, int? DefaultIndex)? ReadSceneMetadata(
        string filePath
    )
    {
        using FileStream stream = File.OpenRead(filePath);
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

        try
        {
            GLTFast.Schema.Root root = JsonUtility.FromJson<GLTFast.Schema.Root>(
                Encoding.UTF8.GetString(reader.ReadBytes((int)length))
            );
            if (root?.Scenes is not { Count: > 0 } scenes)
                return null;

            string[] names = new string[scenes.Count];
            for (int index = 0; index < names.Length; index++)
                names[index] = scenes[index]?.name;
            return (names, root.scene >= 0 ? root.scene : null);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private sealed class ReferencedUrpMaterialGenerator : UniversalRPMaterialGenerator
    {
        private readonly Dictionary<string, Shader> shaders = new(StringComparer.Ordinal);

        /// <summary>
        /// Indexes the shader assets shipped with the editor for glTFast's material generator.
        /// </summary>
        /// <param name="pipeline">The active render pipeline asset.</param>
        /// <param name="references">The shaders referenced by the editor scene.</param>
        internal ReferencedUrpMaterialGenerator(
            UniversalRenderPipelineAsset pipeline,
            IReadOnlyList<Shader> references
        )
            : base(pipeline)
        {
            foreach (Shader shader in references)
                shaders.Add(shader.name, shader);
        }

        /// <summary>
        /// Resolves a shader from the editor's assets or the package's default lookup.
        /// </summary>
        /// <param name="shaderName">The name requested by glTFast.</param>
        /// <returns>The shader used to generate the material.</returns>
        protected override Shader FindShader(string shaderName) =>
            shaders.TryGetValue(shaderName, out Shader shader)
                ? shader
                : base.FindShader(shaderName);
    }
}

/// <summary>
/// Owns one parsed GLB and can instantiate its main scene repeatedly.
/// </summary>
internal sealed class ContentModelResource : IDisposable
{
    private GltfImport importer;
    private readonly string filePath;

    internal IReadOnlyList<string> SceneNames { get; }
    internal int? DefaultSceneIndex { get; }

    /// <summary>
    /// Takes ownership of one successfully parsed glTFast resource.
    /// </summary>
    /// <param name="gltfImporter">The gltf importer.</param>
    /// <param name="loadedFilePath">The loaded file path.</param>
    internal ContentModelResource(GltfImport gltfImporter, string loadedFilePath)
    {
        importer = gltfImporter ?? throw new ArgumentNullException(nameof(gltfImporter));
        filePath = loadedFilePath;
        string[] names = new string[importer.SceneCount];
        for (int index = 0; index < names.Length; index++)
            names[index] = importer.GetSceneName(index);
        SceneNames = Array.AsReadOnly(names);
        DefaultSceneIndex = importer.DefaultSceneIndex;
    }

    /// <summary>
    /// Checks for imported geometry reachable from the selected scene's roots.
    /// </summary>
    /// <param name="sceneIndex">The scene to inspect.</param>
    /// <returns>Whether the selected scene contains a mesh with vertices.</returns>
    internal bool HasGeometry(int sceneIndex)
    {
        if (importer.GetSourceScene(sceneIndex)?.nodes is not { Length: > 0 } roots)
            return false;

        Stack<uint> remaining = new(roots);
        HashSet<uint> visited = new();
        while (remaining.TryPop(out uint index))
        {
            if (!visited.Add(index) || importer.GetSourceNode((int)index) is not { } node)
                continue;

            if (node.mesh >= 0)
                foreach (Mesh mesh in importer.GetMeshes(node.mesh))
                    if (mesh?.vertexCount > 0)
                        return true;

            if (node.children != null)
                foreach (uint child in node.children)
                    remaining.Push(child);
        }

        return false;
    }

    /// <summary>
    /// Creates one scene hierarchy backed by this parsed model resource.
    /// </summary>
    /// <param name="parent">The parent.</param>
    /// <param name="cancellationToken">Cancels scene instantiation.</param>
    /// <param name="sceneIndex">The GLB scene to instantiate, or null for its main scene.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task<ContentModelInstance> InstantiateAsync(
        Transform parent,
        CancellationToken cancellationToken,
        int? sceneIndex = null
    )
    {
        if (importer == null)
            throw new ObjectDisposedException(nameof(ContentModelResource));
        if (parent == null)
            throw new ArgumentNullException(nameof(parent));

        GameObjectInstantiator instantiator = new GameObjectInstantiator(importer, parent);
        Transform sceneRoot = null;
        bool ownershipTransferred = false;
        try
        {
            bool instantiated = sceneIndex is int index
                ? await importer.InstantiateSceneAsync(instantiator, index, cancellationToken)
                : await importer.InstantiateMainSceneAsync(instantiator, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!instantiated)
                throw new InvalidOperationException($"glTFast could not instantiate: {filePath}");

            sceneRoot = instantiator.SceneTransform;
            if (sceneRoot == null)
                throw new InvalidOperationException($"GLB scene root is missing: {filePath}");

            Transform modelRoot = sceneRoot.childCount == 1 ? sceneRoot.GetChild(0) : sceneRoot;
            ContentModelInstance result = new ContentModelInstance(sceneRoot, modelRoot);
            ownershipTransferred = true;
            return result;
        }
        finally
        {
            Transform failedSceneRoot = sceneRoot ?? instantiator.SceneTransform;
            if (!ownershipTransferred && failedSceneRoot != null)
                ContentModelInstance.DestroyHierarchy(failedSceneRoot);
        }
    }

    /// <summary>
    /// Releases all meshes, materials, and textures owned by the parsed GLB.
    /// </summary>
    public void Dispose()
    {
        importer?.Dispose();
        importer = null;
    }
}

/// <summary>
/// Owns one instantiated GLB hierarchy and the imported resources backing it.
/// </summary>
public sealed class ContentModelInstance : IDisposable
{
    private ContentModelResource ownedResource;
    private Transform sceneRoot;

    /// <summary>
    /// Gets the transform that receives the binding's authored pose.
    /// </summary>
    public Transform ModelRoot { get; private set; }

    // GLB models face negative Z. The ship's positions use positive Z for forward.
    /// <summary>
    /// Converts an authored ship position to the preview model's axes.
    /// </summary>
    /// <param name="point">The location in authored ship coordinates.</param>
    /// <returns>The converted model position.</returns>
    public static Vector3 ToModelPosition(System.Numerics.Vector3 point) =>
        new(-point.X, point.Y, -point.Z);

    /// <summary>
    /// Converts a model position to the game's ship coordinates.
    /// </summary>
    /// <param name="point">The location along the model's axes.</param>
    /// <returns>The converted ship position.</returns>
    public static System.Numerics.Vector3 ToShipPosition(Vector3 point) =>
        new(-point.x, point.y, -point.z);

    /// <summary>
    /// Finds a model transform by its path from the imported root.
    /// </summary>
    /// <param name="root">The imported model root.</param>
    /// <param name="path">The model-relative node path.</param>
    /// <returns>The transform at the path, or null if the path is unresolved.</returns>
    public static Transform FindNode(Transform root, string path) =>
        root == null || string.IsNullOrWhiteSpace(path) ? null
        : path == "." || path == root.name ? root
        : root.Find(path);

    /// <summary>
    /// Initializes ownership of one instantiated GLB scene.
    /// </summary>
    /// <param name="loadedSceneRoot">The complete instantiated scene hierarchy.</param>
    /// <param name="modelRoot">The model transform that receives authored posing.</param>
    internal ContentModelInstance(Transform loadedSceneRoot, Transform modelRoot)
    {
        sceneRoot = loadedSceneRoot
            ? loadedSceneRoot
            : throw new ArgumentNullException(nameof(loadedSceneRoot));
        ModelRoot = modelRoot ? modelRoot : throw new ArgumentNullException(nameof(modelRoot));
    }

    /// <summary>
    /// Transfers ownership of a one-off parsed resource to this model instance.
    /// </summary>
    /// <param name="resource">The resource.</param>
    internal void TakeOwnership(ContentModelResource resource)
    {
        ownedResource = resource ?? throw new ArgumentNullException(nameof(resource));
    }

    /// <summary>
    /// Destroys the instantiated hierarchy and releases all imported resources.
    /// </summary>
    public void Dispose()
    {
        if (sceneRoot != null)
            DestroyHierarchy(sceneRoot);
        sceneRoot = null;
        ModelRoot = null;

        ownedResource?.Dispose();
        ownedResource = null;
    }

    /// <summary>
    /// Destroys an instantiated model correctly in both player and editor test contexts.
    /// </summary>
    /// <param name="root">The instantiated scene hierarchy.</param>
    internal static void DestroyHierarchy(Transform root)
    {
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(root.gameObject);
        else
            UnityEngine.Object.DestroyImmediate(root.gameObject);
    }
}
