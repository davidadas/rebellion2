using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using GLTFast.Materials;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Loads GLB models from installation content into a scene hierarchy. This is kept
/// separate from <see cref="ContentAssets"/>, which owns synchronous textures and preloaded audio.
/// </summary>
public static class ContentModelLoader
{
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

        ContentModelResource extended = await ExtendedGltfModel.TryLoadAsync(
            filePath,
            cancellationToken
        );
        if (extended != null)
            return extended;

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

            return new GltfFastModelResource(gltf, filePath);
        }
        catch (Exception exception)
        {
            gltf.Dispose();
            if (exception is OperationCanceledException)
                throw;
            throw new InvalidOperationException($"Failed to load GLB model: {filePath}", exception);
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
/// Owns the imported data and resources shared by instances of one model.
/// </summary>
internal abstract class ContentModelResource : IDisposable
{
    internal abstract IReadOnlyList<string> SceneNames { get; }
    internal abstract int? DefaultSceneIndex { get; }

    /// <summary>
    /// Checks whether the indexed scene contains geometry.
    /// </summary>
    /// <param name="sceneIndex">The authored scene index.</param>
    /// <returns>Whether the scene has a mesh.</returns>
    internal abstract bool HasGeometry(int sceneIndex);

    /// <summary>
    /// Creates a scene instance that shares this resource's imported data.
    /// </summary>
    /// <param name="parent">The owning transform.</param>
    /// <param name="cancellationToken">Cancels instantiation.</param>
    /// <param name="sceneIndex">The authored scene index, or null for the default.</param>
    /// <returns>The new model instance.</returns>
    public abstract Task<ContentModelInstance> InstantiateAsync(
        Transform parent,
        CancellationToken cancellationToken,
        int? sceneIndex = null
    );

    /// <summary>
    /// Releases the imported data and resources.
    /// </summary>
    public abstract void Dispose();
}

/// <summary>
/// Owns a GLB loaded through the standard glTFast import path.
/// </summary>
internal sealed class GltfFastModelResource : ContentModelResource
{
    private GltfImport importer;
    private readonly string filePath;

    internal override IReadOnlyList<string> SceneNames { get; }
    internal override int? DefaultSceneIndex { get; }

    /// <summary>
    /// Takes ownership of one successfully parsed glTFast resource.
    /// </summary>
    /// <param name="gltfImporter">The gltf importer.</param>
    /// <param name="loadedFilePath">The loaded file path.</param>
    internal GltfFastModelResource(GltfImport gltfImporter, string loadedFilePath)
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
    internal override bool HasGeometry(int sceneIndex)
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
    public override async Task<ContentModelInstance> InstantiateAsync(
        Transform parent,
        CancellationToken cancellationToken,
        int? sceneIndex = null
    )
    {
        if (importer == null)
            throw new ObjectDisposedException(nameof(GltfFastModelResource));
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
            ContentModelInstance result = new(sceneRoot, modelRoot);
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
    public override void Dispose()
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
    private readonly Action<int> applyMaterialVariant;
    private ContentModelResource ownedResource;
    private Transform sceneRoot;

    /// <summary>
    /// Gets the transform that receives the binding's authored pose.
    /// </summary>
    public Transform ModelRoot { get; private set; }
    public IReadOnlyList<string> MaterialVariants { get; }
    public bool UsesAuthoredMaterials { get; }
    public bool UsesTransmission { get; }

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
    /// <param name="materialVariants">The material variant names in their authored order.</param>
    /// <param name="applyVariant">Applies a variant to this instance's renderers.</param>
    /// <param name="usesAuthoredMaterials">Whether the model uses shaders for extended materials.</param>
    /// <param name="usesTransmission">Whether the model requires opaque scene color.</param>
    internal ContentModelInstance(
        Transform loadedSceneRoot,
        Transform modelRoot,
        IReadOnlyList<string> materialVariants = null,
        Action<int> applyVariant = null,
        bool usesAuthoredMaterials = false,
        bool usesTransmission = false
    )
    {
        sceneRoot = loadedSceneRoot
            ? loadedSceneRoot
            : throw new ArgumentNullException(nameof(loadedSceneRoot));
        ModelRoot = modelRoot ? modelRoot : throw new ArgumentNullException(nameof(modelRoot));
        MaterialVariants = materialVariants ?? Array.Empty<string>();
        applyMaterialVariant = applyVariant;
        UsesAuthoredMaterials = usesAuthoredMaterials;
        UsesTransmission = usesTransmission;
    }

    /// <summary>
    /// Applies an authored material variant to this model instance.
    /// </summary>
    /// <param name="index">The variant index, or minus one to restore the default materials.</param>
    public void ApplyMaterialVariant(int index)
    {
        if (index < -1 || index >= MaterialVariants.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        applyMaterialVariant?.Invoke(index);
    }

    /// <summary>
    /// Finds the imported legacy animation players, including clips on the scene root.
    /// </summary>
    /// <returns>The animation components belonging to this instance.</returns>
    public Animation[] GetAnimations() =>
        sceneRoot == null
            ? Array.Empty<Animation>()
            : sceneRoot.GetComponentsInChildren<Animation>(true);

    /// <summary>
    /// Returns the disabled cameras authored in the GLB.
    /// </summary>
    /// <returns>The cameras belonging to this instance.</returns>
    public Camera[] GetCameras() =>
        sceneRoot == null ? Array.Empty<Camera>() : sceneRoot.GetComponentsInChildren<Camera>(true);

    /// <summary>
    /// Finds the authored groups for screen-relative model detail.
    /// </summary>
    /// <returns>The imported level-of-detail groups.</returns>
    public LODGroup[] GetDetailGroups() =>
        sceneRoot == null
            ? Array.Empty<LODGroup>()
            : sceneRoot.GetComponentsInChildren<LODGroup>(true);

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
    internal static void DestroyHierarchy(Transform root) => DestroyObject(root.gameObject);

    /// <summary>
    /// Releases a model-owned Unity object in either editor or player mode.
    /// </summary>
    /// <param name="value">The object to destroy.</param>
    internal static void DestroyObject(UnityEngine.Object value)
    {
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(value);
        else
            UnityEngine.Object.DestroyImmediate(value);
    }
}
