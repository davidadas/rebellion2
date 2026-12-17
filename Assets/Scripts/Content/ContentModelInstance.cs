using System;
using System.Collections.Generic;
using UnityEngine;
using UnityGLTF;

/// <summary>
/// Owns one instantiated GLB hierarchy and the imported resources backing it.
/// </summary>
public sealed class ContentModelInstance : IDisposable
{
    internal static readonly Quaternion GltfCameraAxisConversion = Quaternion.Euler(0f, 180f, 0f);

    private readonly Action<int> applyMaterialVariant;
    private readonly GltfMaterialVariants variants;
    private readonly float[] cameraAspects;
    private ContentModelLoader ownedResource;
    private Transform sceneRoot;

    /// <summary>
    /// Gets the imported model root for finding authored nodes.
    /// </summary>
    public Transform ModelRoot { get; private set; }
    public IReadOnlyList<string> MaterialVariants { get; }
    public bool NeedsHdrTarget { get; }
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
    public static Transform FindNode(Transform root, string path)
    {
        if (root == null || string.IsNullOrWhiteSpace(path))
            return null;
        if (path == "." || path == root.name || path == ContentModelNodeName.GetAuthoredName(root))
            return root;
        return root.Find(path) ?? ContentModelNodeName.FindAuthoredPath(root, path);
    }

    /// <summary>
    /// Converts the sampled model node pose to the authored camera's view direction.
    /// </summary>
    /// <param name="camera">The embedded camera whose node may be animated.</param>
    /// <returns>The world rotation of the authored view.</returns>
    public static Quaternion GetAuthoredCameraRotation(Camera camera) =>
        camera.TryGetComponent<Light>(out _)
            ? camera.transform.rotation
            : camera.transform.rotation * GltfCameraAxisConversion;

    /// <summary>
    /// Initializes ownership of one instantiated GLB scene.
    /// </summary>
    /// <param name="loadedSceneRoot">The complete instantiated scene hierarchy.</param>
    /// <param name="materialVariants">The authored material swaps.</param>
    /// <param name="cameraAspects">The authored aspect of each imported camera.</param>
    /// <param name="needsHdrTarget">Whether emission or transmission needs an HDR target.</param>
    /// <param name="usesTransmission">Whether the model requires opaque scene color.</param>
    private ContentModelInstance(
        Transform loadedSceneRoot,
        GltfMaterialVariants materialVariants,
        float[] cameraAspects,
        bool needsHdrTarget,
        bool usesTransmission
    )
    {
        sceneRoot = loadedSceneRoot
            ? loadedSceneRoot
            : throw new ArgumentNullException(nameof(loadedSceneRoot));
        ModelRoot = sceneRoot.childCount == 1 ? sceneRoot.GetChild(0) : sceneRoot;
        variants = materialVariants;
        MaterialVariants = materialVariants.Names;
        applyMaterialVariant = materialVariants.BindInstance(sceneRoot);
        this.cameraAspects = cameraAspects;
        NeedsHdrTarget = needsHdrTarget;
        UsesTransmission = usesTransmission;
    }

    /// <summary>
    /// Instantiates an independent scene and takes a reference to its imported assets.
    /// </summary>
    /// <param name="source">The hierarchy to copy.</param>
    /// <param name="parent">The clone's parent transform.</param>
    /// <param name="variants">The authored material swaps.</param>
    /// <param name="cameraAspects">The authored aspect of each imported camera.</param>
    /// <param name="needsHdrTarget">Whether the model needs an HDR target.</param>
    /// <param name="usesTransmission">Whether the model needs scene color.</param>
    /// <returns>The independent model instance.</returns>
    internal static ContentModelInstance Instantiate(
        InstantiatedGLTFObject source,
        Transform parent,
        GltfMaterialVariants variants,
        float[] cameraAspects,
        bool needsHdrTarget,
        bool usesTransmission
    )
    {
        Transform scene = source.Duplicate().transform;
        try
        {
            scene.SetParent(parent, false);
            ContentModelInstance instance = new(
                scene,
                variants,
                cameraAspects,
                needsHdrTarget,
                usesTransmission
            );
            scene.gameObject.SetActive(true);
            return instance;
        }
        catch
        {
            DestroyHierarchy(scene);
            throw;
        }
    }

    /// <summary>
    /// Creates a sibling used for playback while this instance retains its resting pose.
    /// </summary>
    /// <returns>The independent playback model.</returns>
    public ContentModelInstance DuplicateForPlayback() =>
        Instantiate(
            sceneRoot.GetComponent<InstantiatedGLTFObject>(),
            sceneRoot.parent,
            variants,
            cameraAspects,
            NeedsHdrTarget,
            UsesTransmission
        );

    /// <summary>
    /// Shows or hides the whole imported scene.
    /// </summary>
    /// <param name="visible">Whether the scene is active.</param>
    public void SetVisible(bool visible) => sceneRoot.gameObject.SetActive(visible);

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
    /// Reads the framing aspect of an authored camera.
    /// </summary>
    /// <param name="index">The index in scene camera order.</param>
    /// <returns>The authored aspect, or zero when the viewport determines the aspect.</returns>
    public float GetCameraAspect(int index) => cameraAspects[index];

    /// <summary>
    /// Computes the combined world bounds of a model's renderers.
    /// </summary>
    /// <param name="model">The model to measure.</param>
    /// <param name="bounds">The combined world bounds when renderers exist.</param>
    /// <returns>True when the model has at least one renderer.</returns>
    internal static bool TryGetBounds(Transform model, out Bounds bounds)
    {
        Renderer[] renderers = model.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
        {
            bounds = default;
            return false;
        }

        bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        return true;
    }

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
    internal void TakeOwnership(ContentModelLoader resource)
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
        root.gameObject.SetActive(false);
        // Never-activated runtime templates can be destroyed without receiving OnDestroy.
        // UnityGLTF's final release uses delayed UnityEngine.Object.Destroy.
        if (Application.isPlaying && root.TryGetComponent(out InstantiatedGLTFObject model))
            model.CachedData = null;
        DestroyObject(root.gameObject);
    }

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
