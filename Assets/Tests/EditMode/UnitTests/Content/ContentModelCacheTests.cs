using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentModelCacheTests
    {
        private string root;

        /// <summary>
        /// Creates an isolated model content root.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(
                Path.GetTempPath(),
                "rebellion2-model-cache-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);
        }

        /// <summary>
        /// Removes the model files created by each test.
        /// </summary>
        [TearDown]
        public void TearDown() => Directory.Delete(root, true);

        [TestCase(false)]
        [TestCase(true)]
        public async Task InstantiateAsync_OpaqueModel_EnablesMotionVectorsAsync(
            bool pipelineInitialized
        )
        {
            WriteTriangle();
            using ContentAssets assets = new ContentAssets(new ContentFileResolver(root, root));
            using ContentModelCache models = new ContentModelCache(assets);
            GameObject parent = new GameObject("Model test");
            string originalPipeline = Shader.globalRenderPipeline;
            try
            {
                Shader.globalRenderPipeline = pipelineInitialized
                    ? "UniversalPipeline"
                    : string.Empty;
                using ContentModelInstance model = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default
                );
                Material material = model
                    .ModelRoot.GetComponentInChildren<Renderer>()
                    .sharedMaterial;
                Assert.That(model.NeedsHdrTarget, Is.False);
                Assert.IsTrue(material.GetShaderPassEnabled("MotionVectors"));
                Assert.IsTrue(material.GetShaderPassEnabled("MOTIONVECTORS"));
            }
            finally
            {
                Shader.globalRenderPipeline = originalPipeline;
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task HasGeometryAsync_SelectedScene_ReportsWhetherItHasGeometryAsync(
            bool meshInScene
        )
        {
            WriteTriangle(meshInScene);
            using ContentAssets assets = new ContentAssets(new ContentFileResolver(root, root));
            using ContentModelCache models = new ContentModelCache(assets);

            bool hasGeometry = await models.HasGeometryAsync("Pack/triangle", 0, default);

            Assert.AreEqual(meshInScene, hasGeometry);
        }

        [Test]
        public async Task InstantiateAsync_EmissiveStrength_PreservesHdrMaterialAsync()
        {
            WriteTriangle(extended: true);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            using ContentModelCache models = new(assets);
            GameObject parent = new("Model test");
            try
            {
                using ContentModelInstance model = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default
                );
                Material material = model
                    .ModelRoot.GetComponentInChildren<Renderer>()
                    .sharedMaterial;
                Assert.That(model.NeedsHdrTarget, Is.True);
                Assert.That(material.GetColor("emissiveFactor").r, Is.GreaterThan(1f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ApplyMaterialVariant_IndependentInstances_ChangesOnlySelectedModelAsync(
            bool extended
        )
        {
            WriteTriangle(extended: extended, variants: true);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            using ContentModelCache models = new(assets);
            GameObject parent = new("Model test");
            try
            {
                using ContentModelInstance first = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default
                );
                using ContentModelInstance second = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default
                );
                Renderer original = first.ModelRoot.GetComponentInChildren<Renderer>();
                Renderer other = second.ModelRoot.GetComponentInChildren<Renderer>();
                Material defaultMaterial = original.sharedMaterial;
                Assert.That(first.MaterialVariants, Is.EqualTo(new[] { "Alternate" }));
                first.ApplyMaterialVariant(0);
                Assert.That(original.sharedMaterial.name, Is.EqualTo("Variant material"));
                Assert.That(other.sharedMaterial, Is.SameAs(defaultMaterial));
                first.ApplyMaterialVariant(-1);
                Assert.That(original.sharedMaterial, Is.SameAs(defaultMaterial));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public async Task GetCameras_EmbeddedCamera_ReturnsDisabledViewAsync()
        {
            WriteTriangle(extended: true, camera: true);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            using ContentModelCache models = new(assets);
            GameObject parent = new("Model test");
            try
            {
                using ContentModelInstance model = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default
                );
                Camera[] cameras = model.GetCameras();
                Assert.That(cameras, Has.Length.EqualTo(1));
                Assert.That(cameras[0].enabled, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public async Task GetDetailGroups_NativeLod_PreservesAuthoredLevelsAsync()
        {
            WriteTriangle(extended: true, lod: true);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            using ContentModelCache models = new(assets);
            GameObject parent = new("Model test");
            try
            {
                using ContentModelInstance model = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default
                );
                LODGroup[] groups = model.GetDetailGroups();
                Assert.That(groups, Has.Length.EqualTo(1));
                LOD[] levels = groups[0].GetLODs();
                Assert.That(levels[0].screenRelativeTransitionHeight, Is.EqualTo(0.2f));
                Assert.That(levels[0].renderers, Has.Length.EqualTo(1));
                Assert.That(levels[1].renderers, Has.Length.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public async Task GetAnimations_MaterialPointer_ImportsAuthoredCurveAsync()
        {
            WriteTriangle(animateMaterial: true);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            using ContentModelCache models = new(assets);
            GameObject parent = new("Model test");
            try
            {
                using ContentModelInstance model = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default
                );
                Animation player = model.GetAnimations().Single();
                Assert.That(player.playAutomatically, Is.False);
                AnimationClip clip = player.GetClip("Pulse");
                EditorCurveBinding binding = AnimationUtility
                    .GetCurveBindings(clip)
                    .Single(curve => curve.propertyName == "material.roughnessFactor");
                AnimationCurve animatedRoughness = AnimationUtility.GetEditorCurve(clip, binding);
                Assert.That(animatedRoughness.Evaluate(1f), Is.EqualTo(0.75f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        /// <summary>
        /// Writes one opaque triangle with an authored material as a self-contained GLB.
        /// </summary>
        /// <param name="meshInScene">Whether the scene's node uses the mesh.</param>
        /// <param name="extended">Adds an HDR emissive material extension.</param>
        /// <param name="variants">Adds an alternate primitive material.</param>
        /// <param name="camera">Adds a perspective inspection camera.</param>
        /// <param name="lod">Adds a lower-detail node.</param>
        /// <param name="animateMaterial">Adds an animation that targets roughness.</param>
        private void WriteTriangle(
            bool meshInScene = true,
            bool extended = false,
            bool variants = false,
            bool camera = false,
            bool lod = false,
            bool animateMaterial = false
        )
        {
            string description =
                "{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0,\"NORMAL\":1},\"material\":0}]}],\"materials\":[{\"pbrMetallicRoughness\":{\"baseColorFactor\":[1,1,1,1],\"metallicFactor\":0}}],\"buffers\":[{\"byteLength\":72}],\"bufferViews\":[{\"buffer\":0,\"byteLength\":36},{\"buffer\":0,\"byteOffset\":36,\"byteLength\":36}],\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\",\"min\":[-0.5,-0.5,0],\"max\":[0.5,0.5,0]},{\"bufferView\":1,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"}]}";
            if (!meshInScene)
                description = description.Replace("\"mesh\":0", "\"name\":\"Empty\"");
            const int triangleBytes = 72;
            int bufferLength = triangleBytes;
            if (extended || variants || camera || lod || animateMaterial)
            {
                JObject model = JObject.Parse(description);
                JArray extensions = new();
                model["extensionsUsed"] = extensions;
                if (extended)
                {
                    extensions.Add("KHR_materials_emissive_strength");
                    model["materials"][0]["emissiveFactor"] = new JArray(0.5, 0, 0);
                    model["materials"][0]["extensions"] = JObject.Parse(
                        "{\"KHR_materials_emissive_strength\":{\"emissiveStrength\":4}}"
                    );
                }
                if (variants)
                {
                    extensions.Add("KHR_materials_variants");
                    model["extensions"] = JObject.Parse(
                        "{\"KHR_materials_variants\":{\"variants\":[{\"name\":\"Alternate\"}]}}"
                    );
                    ((JArray)model["materials"]).Add(
                        JObject.Parse(
                            "{\"name\":\"Variant material\",\"pbrMetallicRoughness\":{\"baseColorFactor\":[1,0,0,1]}}"
                        )
                    );
                    model["meshes"][0]["primitives"][0]["extensions"] = JObject.Parse(
                        "{\"KHR_materials_variants\":{\"mappings\":[{\"material\":1,\"variants\":[0]}]}}"
                    );
                }
                if (lod)
                {
                    extensions.Add("MSFT_lod");
                    ((JArray)model["nodes"]).Add(new JObject { ["mesh"] = 0 });
                    model["nodes"][0]["extensions"] = JObject.Parse("{\"MSFT_lod\":{\"ids\":[1]}}");
                    model["nodes"][0]["extras"] = JObject.Parse(
                        "{\"MSFT_screencoverage\":[0.2,0]}"
                    );
                }
                if (camera)
                {
                    ((JArray)model["nodes"]).Add(
                        JObject.Parse(
                            "{\"name\":\"Inspection\",\"camera\":0,\"translation\":[0,0,3]}"
                        )
                    );
                    ((JArray)model["scenes"][0]["nodes"]).Add(((JArray)model["nodes"]).Count - 1);
                    model["cameras"] = JArray.Parse(
                        "[{\"type\":\"perspective\",\"perspective\":{\"yfov\":0.5,\"znear\":0.01,\"zfar\":100}}]"
                    );
                }
                if (animateMaterial)
                {
                    extensions.Add("KHR_animation_pointer");
                    bufferLength += 16;
                    model["buffers"][0]["byteLength"] = bufferLength;
                    ((JArray)model["bufferViews"]).Add(
                        JObject.Parse("{\"buffer\":0,\"byteOffset\":72,\"byteLength\":8}")
                    );
                    ((JArray)model["bufferViews"]).Add(
                        JObject.Parse("{\"buffer\":0,\"byteOffset\":80,\"byteLength\":8}")
                    );
                    ((JArray)model["accessors"]).Add(
                        JObject.Parse(
                            "{\"bufferView\":2,\"componentType\":5126,\"count\":2,\"type\":\"SCALAR\",\"min\":[0],\"max\":[1]}"
                        )
                    );
                    ((JArray)model["accessors"]).Add(
                        JObject.Parse(
                            "{\"bufferView\":3,\"componentType\":5126,\"count\":2,\"type\":\"SCALAR\"}"
                        )
                    );
                    model["animations"] = JArray.Parse(
                        "[{\"name\":\"Pulse\",\"samplers\":[{\"input\":2,\"output\":3}],"
                            + "\"channels\":[{\"sampler\":0,\"target\":{\"path\":\"pointer\",\"extensions\":{"
                            + "\"KHR_animation_pointer\":{\"pointer\":\"/materials/0/pbrMetallicRoughness/roughnessFactor\"}}}}]}]"
                    );
                }
                description = model.ToString(Newtonsoft.Json.Formatting.None);
            }
            byte[] json = Encoding.UTF8.GetBytes(
                description.PadRight((description.Length + 3) & ~3)
            );
            using BinaryWriter writer = new BinaryWriter(
                File.Create(Path.Combine(root, "triangle.glb"))
            );
            writer.Write(0x46546c67);
            writer.Write(2);
            writer.Write(28 + json.Length + bufferLength);
            writer.Write(json.Length);
            writer.Write(0x4e4f534a);
            writer.Write(json);
            writer.Write(bufferLength);
            writer.Write(0x004e4942);
            foreach (
                float coordinate in new[]
                {
                    -0.5f,
                    -0.5f,
                    0f,
                    0.5f,
                    -0.5f,
                    0f,
                    0f,
                    0.5f,
                    0f,
                    0f,
                    0f,
                    1f,
                    0f,
                    0f,
                    1f,
                    0f,
                    0f,
                    1f,
                }
            )
                writer.Write(coordinate);
            if (animateMaterial)
            {
                writer.Write(0f);
                writer.Write(1f);
                writer.Write(0.25f);
                writer.Write(0.75f);
            }
        }
    }
}
