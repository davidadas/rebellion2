using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GLTF.Schema;
using GLTF.Utilities;
using UnityEngine;
using UnityGLTF;
using UnityGLTF.Cache;
using UnityGLTF.Extensions;

/// <summary>
/// Imports native clips against the nodes that UnityGLTF placed in the selected scene.
/// </summary>
internal sealed class ContentSceneImporter : GLTFSceneImporter
{
    private readonly ContentModelTextureCache sharedTextures;
    private readonly GltfMaterialVariants variants;
    private TextureCacheData[] sceneTextures;

    /// <summary>
    /// Creates the importer for one GLB scene.
    /// </summary>
    /// <param name="root">The parsed GLB descriptor.</param>
    /// <param name="file">The GLB data stream.</param>
    /// <param name="options">The model import options.</param>
    /// <param name="textures">The optional shared texture cache for a multi-scene GLB.</param>
    /// <param name="variants">The material mappings collected from imported nodes.</param>
    internal ContentSceneImporter(
        GLTFRoot root,
        Stream file,
        ImportOptions options,
        ContentModelTextureCache textures,
        GltfMaterialVariants variants
    )
        : base(root, file, options)
    {
        sharedTextures = textures;
        this.variants = variants;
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
    /// Reuses a texture across scenes while retaining the sampler and color interpretation from the GLB.
    /// </summary>
    /// <param name="texture">The authored glTF texture, including its sampler.</param>
    /// <param name="textureIndex">Its index in this GLB.</param>
    /// <param name="markGpuOnly">Whether the decoded texture may discard its CPU copy.</param>
    /// <param name="isLinear">Whether the texture stores linear data.</param>
    /// <param name="isNormal">Whether the texture supplies normals.</param>
    /// <returns>The import or reuse of the requested texture.</returns>
    protected override async Task ConstructTexture(
        GLTFTexture texture,
        int textureIndex,
        bool markGpuOnly,
        bool isLinear,
        bool isNormal
    )
    {
        if (sharedTextures == null || GetTextureSourceId(texture) < 0)
        {
            await base.ConstructTexture(texture, textureIndex, markGpuOnly, isLinear, isNormal);
            return;
        }

        sceneTextures ??= _assetCache.TextureCache;
        Texture2D resolved = await sharedTextures.GetAsync(
            (textureIndex, isLinear, isNormal, markGpuOnly),
            DecodeAsync
        );

        var entry = sceneTextures[textureIndex] ??= new TextureCacheData
        {
            TextureDefinition = texture,
        };
        entry.Texture = resolved;
        entry.IsLinear = isLinear;
        entry.IsNormal = isNormal;
        if (resolved != null)
        {
            entry.FilterMode = resolved.filterMode;
            entry.WrapModeU = resolved.wrapModeU;
            entry.WrapModeV = resolved.wrapModeV;
        }

        async Task<Texture2D> DecodeAsync()
        {
            // UnityGLTF also indexes decoded images by source alone. A second interpretation of
            // the same image (e.g. sRGB vs linear) needs a fresh decode.
            int image = GetTextureSourceId(texture);
            sceneTextures[textureIndex] = new TextureCacheData { TextureDefinition = texture };
            if (_assetCache.ImageStreamCache[image] is { CanSeek: true } stream)
                stream.Position = 0;
            try
            {
                await base.ConstructTexture(texture, textureIndex, markGpuOnly, isLinear, isNormal);
                return sceneTextures[textureIndex].Texture;
            }
            catch
            {
                if (_assetCache.ImageCache[image] is { } partial)
                    ContentModelInstance.DestroyObject(partial);
                throw;
            }
            finally
            {
                // The model cache owns a successful decode. Scene teardown only owns its meshes and materials.
                _assetCache.ImageCache[image] = null;
            }
        }
    }

    /// <summary>
    /// Removes shared entries from UnityGLTF's scene-owned cleanup array after material binding.
    /// </summary>
    internal void DetachSharedTextures()
    {
        if (sceneTextures != null)
            Array.Clear(sceneTextures, 0, sceneTextures.Length);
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
        foreach (int index in variants.GetMappedMaterialIndices())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (MaterialCache[index] != null)
                continue;
            GLTFMaterial material = Root.Materials[index];
            await ConstructMaterialImageBuffers(material);
            await ConstructMaterial(material, index);
        }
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
