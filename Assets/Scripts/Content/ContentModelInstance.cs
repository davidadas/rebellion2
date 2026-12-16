using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Owns one instantiated GLB hierarchy and the imported resources backing it.
/// </summary>
public sealed class ContentModelInstance : IDisposable
{
    private readonly Action<int> applyMaterialVariant;
    private ContentModelLoader ownedResource;
    private Transform sceneRoot;

    /// <summary>
    /// Gets the transform that receives the binding's authored pose.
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
    /// <param name="needsHdrTarget">Whether emission or transmission needs an HDR target.</param>
    /// <param name="usesTransmission">Whether the model requires opaque scene color.</param>
    internal ContentModelInstance(
        Transform loadedSceneRoot,
        Transform modelRoot,
        IReadOnlyList<string> materialVariants = null,
        Action<int> applyVariant = null,
        bool needsHdrTarget = false,
        bool usesTransmission = false
    )
    {
        sceneRoot = loadedSceneRoot
            ? loadedSceneRoot
            : throw new ArgumentNullException(nameof(loadedSceneRoot));
        ModelRoot = modelRoot ? modelRoot : throw new ArgumentNullException(nameof(modelRoot));
        MaterialVariants = materialVariants ?? Array.Empty<string>();
        applyMaterialVariant = applyVariant;
        NeedsHdrTarget = needsHdrTarget;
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
