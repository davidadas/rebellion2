using System;
using System.Collections.Generic;
using System.Linq;
using GLTF.Schema;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityGLTF.Cache;
using UnityGLTF.Plugins;

/// <summary>
/// Binds native material variant mappings to meshes imported through UnityGLTF.
/// </summary>
internal sealed class GltfMaterialVariants : GLTFImportPluginContext
{
    private const string _extension = "KHR_materials_variants";
    private readonly string[] names;
    private readonly bool usesTransmission;
    private readonly Dictionary<Renderer, IList<MeshPrimitive>> importedMeshes = new();
    private readonly List<(
        int Index,
        Material[] Defaults,
        Replacement[] Replacements
    )> rendererMaterials = new();

    internal bool HasVariants => names.Length > 0;

    /// <summary>
    /// Reads the global variant names in their authored order.
    /// </summary>
    /// <param name="model">The parsed source document.</param>
    internal GltfMaterialVariants(GLTFRoot model)
    {
        usesTransmission = model.ExtensionsUsed?.Contains("KHR_materials_transmission") == true;
        names =
            ReadExtension(model)?["variants"]?.Select(variant => (string)variant["name"]).ToArray()
            ?? Array.Empty<string>();
    }

    /// <summary>
    /// Associates an imported renderer with its source material slots.
    /// </summary>
    /// <param name="node">The authored node.</param>
    /// <param name="nodeIndex">The index of the authored node.</param>
    /// <param name="nodeObject">The Unity hierarchy node.</param>
    public override void OnAfterImportNode(Node node, int nodeIndex, GameObject nodeObject)
    {
        if (HasVariants && node.Mesh != null && nodeObject.TryGetComponent(out Renderer renderer))
            importedMeshes.Add(renderer, node.Mesh.Value.Primitives);
    }

    /// <summary>
    /// Resolves each variant's replacements against the template's material cache.
    /// </summary>
    /// <param name="template">The imported template hierarchy.</param>
    /// <param name="materials">The complete material cache for its GLB.</param>
    internal void BindTemplate(GameObject template, MaterialCacheData[] materials)
    {
        if (!HasVariants)
            return;
        Renderer[] renderers = template.GetComponentsInChildren<Renderer>(true);
        for (int index = 0; index < renderers.Length; index++)
        {
            Renderer renderer = renderers[index];
            if (!importedMeshes.TryGetValue(renderer, out IList<MeshPrimitive> primitives))
                continue;
            Material[] defaults = renderer.sharedMaterials;
            List<Replacement> replacements = new();
            for (int slot = 0; slot < Mathf.Min(primitives.Count, defaults.Length); slot++)
            {
                if (ReadExtension(primitives[slot])?["mappings"] is not JArray mappings)
                    continue;
                foreach (JToken mapping in mappings)
                {
                    int materialIndex = (int)mapping["material"];
                    Material material = materials[materialIndex].UnityMaterialWithVertexColor;
                    foreach (JToken variant in mapping["variants"])
                        replacements.Add(new Replacement((int)variant, slot, material));
                }
            }
            if (replacements.Count > 0)
                rendererMaterials.Add((index, defaults, replacements.ToArray()));
        }
        importedMeshes.Clear();
    }

    /// <summary>
    /// Binds the template's material choices to the cloned renderers.
    /// </summary>
    /// <param name="scene">The full cloned hierarchy.</param>
    /// <param name="model">The model root used for positioning and editing.</param>
    /// <returns>The owned instance with independently selectable materials.</returns>
    internal ContentModelInstance CreateInstance(Transform scene, Transform model)
    {
        Renderer[] renderers = HasVariants ? scene.GetComponentsInChildren<Renderer>(true) : null;
        return new ContentModelInstance(
            scene,
            model,
            names,
            HasVariants ? index => ApplyVariant(renderers, index) : null,
            usesAuthoredMaterials: true,
            usesTransmission: usesTransmission
        );
    }

    /// <summary>
    /// Replaces mapped materials and restores default materials on unaffected slots.
    /// </summary>
    /// <param name="renderers">The renderers of the individual scene instance.</param>
    /// <param name="index">The selected variant, or minus one for the default.</param>
    private void ApplyVariant(Renderer[] renderers, int index)
    {
        foreach (var binding in rendererMaterials)
        {
            Material[] materials = (Material[])binding.Defaults.Clone();
            foreach (Replacement replacement in binding.Replacements)
                if (replacement.Variant == index)
                    materials[replacement.Slot] = replacement.Material;
            renderers[binding.Index].sharedMaterials = materials;
        }
    }

    /// <summary>
    /// Reads a variant extension preserved by the GLB parser.
    /// </summary>
    /// <param name="property">The document or material slot carrying the extension.</param>
    /// <returns>The extension object, if authored.</returns>
    private static JToken ReadExtension(GLTFProperty property) =>
        property.Extensions != null
        && property.Extensions.TryGetValue(_extension, out IExtension extension)
            ? extension.Serialize().Value
            : null;

    private readonly struct Replacement
    {
        public int Variant { get; }
        public int Slot { get; }
        public Material Material { get; }

        /// <summary>
        /// Identifies a material replacement for a variant and mesh slot.
        /// </summary>
        /// <param name="variant">The authored variant index.</param>
        /// <param name="slot">The renderer material slot.</param>
        /// <param name="material">The replacement material.</param>
        public Replacement(int variant, int slot, Material material)
        {
            Variant = variant;
            Slot = slot;
            Material = material;
        }
    }
}
