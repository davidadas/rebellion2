using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GLTF.Schema;
using GLTF.Utilities;
using UnityEngine;
using UnityGLTF;
using UnityGLTF.Extensions;

/// <summary>
/// Imports native clips against the nodes that UnityGLTF placed in the selected scene.
/// </summary>
internal sealed class ContentSceneImporter : GLTFSceneImporter
{
    /// <summary>
    /// Creates the importer for one GLB scene.
    /// </summary>
    /// <param name="root">The parsed GLB descriptor.</param>
    /// <param name="file">The GLB data stream.</param>
    /// <param name="options">The model import options.</param>
    internal ContentSceneImporter(GLTFRoot root, Stream file, ImportOptions options)
        : base(root, file, options)
    {
        // Indexed materials are released by UnityGLTF with the last scene instance.
        MaterialId fallback = null;
        if (root.Meshes == null)
            return;
        foreach (GLTFMesh mesh in root.Meshes)
        foreach (MeshPrimitive primitive in mesh.Primitives)
        {
            if (primitive.Material != null)
                continue;
            if (fallback == null)
            {
                root.Materials ??= new List<GLTFMaterial>();
                fallback = new MaterialId { Root = root, Id = root.Materials.Count };
                root.Materials.Add(DefaultMaterial);
            }
            primitive.Material = fallback;
        }
    }

    /// <summary>
    /// Constructs geometry before binding clips so native LOD nodes are included in the scene.
    /// </summary>
    /// <param name="scene">The selected GLB scene.</param>
    /// <param name="showSceneObj">Whether to activate the imported hierarchy.</param>
    /// <param name="cancellationToken">Cancels the import.</param>
    /// <returns>The scene construction task.</returns>
    protected override async Task ConstructScene(
        GLTFScene scene,
        bool showSceneObj,
        CancellationToken cancellationToken
    )
    {
        _options.AnimationMethod = AnimationMethod.None;
        await base.ConstructScene(scene, showSceneObj, cancellationToken);
        if (CreatedObject == null || Root.Animations is not { Count: > 0 })
            return;

        _options.AnimationMethod = AnimationMethod.Legacy;
        Transform sceneRoot = CreatedObject.transform;
        ContentModelNodeName.MakeAnimationPathsUnique(sceneRoot);
        bool[] inScene = NodeCache
            .Select(node => node && node.transform.IsChildOf(sceneRoot))
            .ToArray();
        List<Node> allNodes = Root.Nodes;
        // Pointer expansion uses the root node table. Empty entries preserve glTF indices while
        // excluding other scenes' material, camera and light references from that lookup.
        Node absent = new();
        Root.Nodes = allNodes.Select((node, index) => inScene[index] ? node : absent).ToList();
        try
        {
            Animation player = null;
            for (int index = 0; index < Root.Animations.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                GLTFAnimation animation = Root.Animations[index];
                var channels = animation.Channels;
                try
                {
                    animation.Channels = channels
                        .Where(channel => TargetsScene(channel.Target, inScene))
                        .ToList();
                    if (animation.Channels.Count == 0)
                        continue;
                    AnimationClip clip = await ConstructClip(sceneRoot, index, cancellationToken);
                    if (clip.empty)
                        continue;
                    if (player == null)
                    {
                        player = CreatedObject.AddComponent<Animation>();
                        player.playAutomatically = false;
                        player.clip = clip;
                    }
                    clip.wrapMode = UnityEngine.WrapMode.Loop;
                    player.AddClip(clip, clip.name);
                }
                finally
                {
                    animation.Channels = channels;
                }
            }
        }
        finally
        {
            Root.Nodes = allNodes;
        }
    }

    /// <summary>
    /// Filters direct node targets before the importer creates animation bindings.
    /// </summary>
    /// <param name="target">The GLB animation channel target.</param>
    /// <param name="inScene">A membership table indexed by glTF node ID.</param>
    /// <returns>Whether to pass the channel to UnityGLTF.</returns>
    private static bool TargetsScene(AnimationChannelTarget target, bool[] inScene)
    {
        if (
            target.Extensions != null
            && target.Extensions.TryGetValue(
                KHR_animation_pointer.EXTENSION_NAME,
                out var extension
            )
            && extension is KHR_animation_pointer pointer
        )
        {
            PointerPath path = new(pointer.path);
            if (path.elementName != "nodes")
                return true;
            return path.FindNext(PointerPath.PathElement.Index) is { index: var index }
                && (uint)index < (uint)inScene.Length
                && inScene[index];
        }
        return target.Node is { Id: var node }
            && (uint)node < (uint)inScene.Length
            && inScene[node];
    }

    /// <summary>
    /// Reads explicit camera framing in the order camera components appear in the scene.
    /// </summary>
    /// <returns>The aspect for each camera, or zero when it uses the viewport aspect.</returns>
    internal float[] GetCameraAspects()
    {
        Dictionary<UnityEngine.Camera, float> aspects = new();
        for (int index = 0; index < NodeCache.Length; index++)
        {
            if (
                NodeCache[index] == null
                || !NodeCache[index].TryGetComponent(out UnityEngine.Camera camera)
            )
                continue;
            if (Root.Nodes[index].Camera?.Value is not { } lens)
                continue;
            // The preview applies the camera's axis conversion after sampling its node pose.
            camera.transform.localRotation *= Quaternion.Inverse(
                ContentModelInstance.GltfCameraAxisConversion
            );
            aspects[camera] = (float)(
                lens.Orthographic is { } orthographic
                    ? orthographic.XMag / orthographic.YMag
                    : lens.Perspective.AspectRatio
            );
            if (lens.Orthographic is { } volume)
                camera.orthographicSize = (float)volume.YMag;
        }
        return CreatedObject
            .GetComponentsInChildren<UnityEngine.Camera>(true)
            .Select(camera => aspects.GetValueOrDefault(camera))
            .ToArray();
    }
}
