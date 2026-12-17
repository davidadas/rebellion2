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
            WriteTriangle(root);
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
        public async Task PreloadSceneAsync_SelectedScene_ReportsWhetherItHasGeometryAsync(
            bool meshInScene
        )
        {
            WriteTriangle(root, meshInScene);
            using ContentAssets assets = new ContentAssets(new ContentFileResolver(root, root));
            using ContentModelCache models = new ContentModelCache(assets);

            bool hasGeometry = await models.PreloadSceneAsync("Pack/triangle", 0, default);

            Assert.AreEqual(meshInScene, hasGeometry);
        }

        [Test]
        public async Task InstantiateAsync_EmissiveStrength_PreservesHdrMaterialAsync()
        {
            WriteTriangle(root, extended: true);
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
            WriteTriangle(root, extended: extended, variants: true);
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
            WriteTriangle(root, extended: true, camera: true);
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
            WriteTriangle(root, extended: true, lod: true);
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
            WriteTriangle(root, animateMaterial: true);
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

        [TestCase(false)]
        [TestCase(true)]
        public async Task InstantiateAsync_SeparateScenes_BindsOnlySceneAnimationTargetsAsync(
            bool materialPointer
        )
        {
            WriteTriangle(root, animateMaterial: materialPointer, alternateScene: true);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            using ContentModelCache models = new(assets);
            GameObject parent = new("Model test");
            try
            {
                using ContentModelInstance near = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default,
                    0
                );
                using ContentModelInstance far = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default,
                    1
                );
                Assert.That(near.GetAnimations(), Has.Length.EqualTo(1));
                Assert.That(far.GetAnimations(), Has.Length.EqualTo(materialPointer ? 1 : 0));
                AnimationClip nearClip = near.GetAnimations().Single().clip;
                Assert.That(
                    AnimationUtility.GetCurveBindings(nearClip).Select(binding => binding.path),
                    Is.All.EqualTo("Near hull")
                );
                if (materialPointer)
                {
                    AnimationClip farClip = far.GetAnimations().Single().clip;
                    Assert.That(
                        AnimationUtility.GetCurveBindings(farClip).Select(binding => binding.path),
                        Is.All.EqualTo("Far hull")
                    );
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public async Task DuplicateForPlayback_ClipStartsAboveTheHull_PreservesRestingPoseAsync()
        {
            WriteTriangle(root, alternateScene: true);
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
                using ContentModelInstance playback = model.DuplicateForPlayback();
                Animation animation = playback.GetAnimations().Single();
                animation.clip.SampleAnimation(animation.gameObject, 0);
                Assert.That(playback.ModelRoot.localPosition.y, Is.EqualTo(3f));
                Assert.That(model.ModelRoot.localPosition.y, Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [TestCase("Wing")]
        [TestCase("Wing/Starboard")]
        public async Task InstantiateAsync_AmbiguousNodeName_AnimatesTheAuthoredTargetAsync(
            string targetName
        )
        {
            WriteTriangle(root, alternateScene: true);
            RewriteTriangle(
                root,
                model =>
                {
                    model["nodes"][0]["name"] = "Wing";
                    model["nodes"][1]["name"] = targetName;
                    model["scenes"][0]["nodes"] = new JArray(0, 1);
                    model["animations"][0]["channels"][0]["target"]["node"] = 1;
                }
            );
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
                Animation animation = model.GetAnimations().Single();
                animation.clip.SampleAnimation(animation.gameObject, 0);
                Assert.That(model.ModelRoot.GetChild(0).localPosition.y, Is.Zero);
                Assert.That(model.ModelRoot.GetChild(1).localPosition.y, Is.EqualTo(3f));
                Assert.That(
                    ContentModelInstance.FindNode(model.ModelRoot, "Wing"),
                    Is.SameAs(model.ModelRoot.GetChild(0))
                );
                if (targetName.Contains('/'))
                    Assert.That(
                        ContentModelInstance.FindNode(model.ModelRoot, targetName),
                        Is.SameAs(model.ModelRoot.GetChild(1))
                    );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public async Task InstantiateAsync_DetailWithDifferentSampler_PreservesBothSamplersAsync()
        {
            WriteTexturedDetails(root, 2);
            RewriteTriangle(
                root,
                glb =>
                {
                    glb["textures"][1]["source"] = 0;
                    glb["textures"][1]["sampler"] = 0;
                    glb["samplers"] = new JArray(
                        new JObject
                        {
                            ["magFilter"] = 9728,
                            ["minFilter"] = 9728,
                            ["wrapS"] = 33071,
                            ["wrapT"] = 33071,
                        }
                    );
                }
            );
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            using ContentModelCache models = new(assets);
            GameObject parent = new("Model test");
            try
            {
                using var near = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default,
                    0
                );
                using var far = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default,
                    2
                );
                var nearHull = near
                    .ModelRoot.GetComponentInChildren<Renderer>()
                    .sharedMaterial.mainTexture;
                var farHull = far
                    .ModelRoot.GetComponentInChildren<Renderer>()
                    .sharedMaterial.mainTexture;
                Assert.AreNotSame(nearHull, farHull);
                Assert.AreEqual(TextureWrapMode.Repeat, nearHull.wrapModeU);
                Assert.AreEqual(TextureWrapMode.Clamp, farHull.wrapModeU);
                Assert.AreEqual(FilterMode.Point, farHull.filterMode);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public async Task InstantiateAsync_SameTextureForColorAndNormals_KeepsSeparateDecodesAsync()
        {
            WriteTexturedDetails(root, 2);
            RewriteTriangle(
                root,
                glb =>
                {
                    glb["images"][0]["name"] = "Hull test image";
                    glb["materials"][1]["pbrMetallicRoughness"]["baseColorTexture"]["index"] = 0;
                    glb["materials"][1]["normalTexture"] = new JObject { ["index"] = 0 };
                }
            );
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            using ContentModelCache models = new(assets);
            GameObject parent = new("Model test");
            try
            {
                using var near = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default,
                    0
                );
                using var far = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default,
                    2
                );
                Material material = far.ModelRoot.GetComponentInChildren<Renderer>().sharedMaterial;
                var maps = material
                    .GetTexturePropertyNameIDs()
                    .Select(material.GetTexture)
                    .Where(map => map && map.name == "Hull test image")
                    .Distinct()
                    .ToArray();
                Assert.AreSame(
                    near.ModelRoot.GetComponentInChildren<Renderer>().sharedMaterial.mainTexture,
                    material.mainTexture
                );
                Assert.AreEqual(2, maps.Length, "Color and normal decoding must not alias.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public async Task PreloadSceneAsync_AlternateScene_CachesItsExternalTextureAsync()
        {
            WriteTriangle(root, alternateScene: true);
            RewriteTriangle(
                root,
                model =>
                {
                    model["nodes"][1]["mesh"] = 1;
                    JObject mesh = (JObject)model["meshes"][0].DeepClone();
                    mesh["primitives"][0]["material"] = 1;
                    ((JArray)model["meshes"]).Add(mesh);
                    ((JArray)model["materials"]).Add(
                        JObject.Parse(
                            "{\"pbrMetallicRoughness\":{\"baseColorTexture\":{\"index\":0}}}"
                        )
                    );
                    model["textures"] = JArray.Parse("[{\"source\":0}]");
                    model["images"] = JArray.Parse("[{\"uri\":\"far.png\"}]");
                }
            );
            string texturePath = Path.Combine(root, "far.png");
            Texture2D source = new(2, 2);
            try
            {
                File.WriteAllBytes(texturePath, source.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
            }
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            using ContentModelCache models = new(assets);
            GameObject parent = new("Model test");
            try
            {
                Assert.IsTrue(await models.PreloadSceneAsync("Pack/triangle", 1, default));
                File.Delete(texturePath);
                using ContentModelInstance model = await models.InstantiateAsync(
                    "Pack/triangle",
                    parent.transform,
                    default,
                    1
                );
                Assert.That(
                    model.ModelRoot.GetComponentInChildren<Renderer>().sharedMaterial.mainTexture,
                    Is.Not.Null
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        /// <summary>
        /// Writes one opaque triangle with an authored material as a self-contained GLB.
        /// </summary>
        /// <param name="root">The destination directory.</param>
        /// <param name="meshInScene">Whether the scene's node uses the mesh.</param>
        /// <param name="extended">Adds an HDR emissive material extension.</param>
        /// <param name="variants">Adds an alternate primitive material.</param>
        /// <param name="camera">Adds a perspective inspection camera.</param>
        /// <param name="lod">Adds a lower-detail node.</param>
        /// <param name="animateMaterial">Adds an animation that targets roughness.</param>
        /// <param name="alternateScene">Adds a separate scene sharing the same mesh.</param>
        /// <param name="cameraAspect">An optional authored perspective ratio.</param>
        /// <param name="cameraNearClip">The authored near clipping plane.</param>
        /// <param name="cameraFarClip">The authored far clip, or null to omit the property.</param>
        /// <param name="animateCamera">Adds a camera roll clip.</param>
        /// <param name="useDefaultMaterial">Omits the primitive's material binding.</param>
        /// <param name="hullTravelDepth">Adds a clip moving the hull away from the camera.</param>
        /// <param name="morph">Adds a position morph to the single primitive.</param>
        public static void WriteTriangle(
            string root,
            bool meshInScene = true,
            bool extended = false,
            bool variants = false,
            bool camera = false,
            bool lod = false,
            bool animateMaterial = false,
            bool alternateScene = false,
            float? cameraAspect = null,
            float cameraNearClip = 0.01f,
            float? cameraFarClip = 100f,
            bool animateCamera = false,
            bool useDefaultMaterial = false,
            float? hullTravelDepth = null,
            bool morph = false
        )
        {
            string description =
                "{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0,\"NORMAL\":1},\"material\":0}]}],\"materials\":[{\"pbrMetallicRoughness\":{\"baseColorFactor\":[1,1,1,1],\"metallicFactor\":0}}],\"buffers\":[{\"byteLength\":72}],\"bufferViews\":[{\"buffer\":0,\"byteLength\":36},{\"buffer\":0,\"byteOffset\":36,\"byteLength\":36}],\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\",\"min\":[-0.5,-0.5,0],\"max\":[0.5,0.5,0]},{\"bufferView\":1,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"}]}";
            if (!meshInScene)
                description = description.Replace("\"mesh\":0", "\"name\":\"Empty\"");
            if (useDefaultMaterial)
                description = description.Replace(",\"material\":0", "");
            if (morph)
                description = description.Replace(
                    "\"attributes\":{\"POSITION\":0,\"NORMAL\":1}",
                    "\"attributes\":{\"POSITION\":0,\"NORMAL\":1},\"targets\":[{\"POSITION\":0}]"
                );
            const int triangleBytes = 72;
            int bufferLength = triangleBytes;
            if (
                extended
                || variants
                || camera
                || lod
                || animateMaterial
                || alternateScene
                || hullTravelDepth.HasValue
            )
            {
                JObject model = JObject.Parse(description);
                JArray extensions = new();
                model["extensionsUsed"] = extensions;
                int cameraNode = -1;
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
                    cameraNode = ((JArray)model["nodes"]).Count - 1;
                    JObject perspective = new() { ["yfov"] = 0.5f, ["znear"] = cameraNearClip };
                    if (cameraFarClip is float far)
                        perspective["zfar"] = far;
                    if (cameraAspect is float aspect)
                        perspective["aspectRatio"] = aspect;
                    model["cameras"] = new JArray(
                        new JObject { ["type"] = "perspective", ["perspective"] = perspective }
                    );
                }
                if (alternateScene)
                {
                    int otherHull = ((JArray)model["nodes"]).Count;
                    model["nodes"][0]["name"] = "Near hull";
                    ((JArray)model["nodes"]).Add(
                        new JObject { ["name"] = "Far hull", ["mesh"] = 0 }
                    );
                    ((JArray)model["scenes"]).Add(
                        new JObject { ["nodes"] = new JArray(otherHull) }
                    );
                }
                if (animateMaterial || alternateScene || animateCamera || hullTravelDepth.HasValue)
                {
                    int outputBytes =
                        animateMaterial ? 8
                        : animateCamera ? 32
                        : 24;
                    bufferLength += 8 + outputBytes;
                    model["buffers"][0]["byteLength"] = bufferLength;
                    ((JArray)model["bufferViews"]).Add(
                        JObject.Parse("{\"buffer\":0,\"byteOffset\":72,\"byteLength\":8}")
                    );
                    ((JArray)model["bufferViews"]).Add(
                        new JObject
                        {
                            ["buffer"] = 0,
                            ["byteOffset"] = 80,
                            ["byteLength"] = outputBytes,
                        }
                    );
                    ((JArray)model["accessors"]).Add(
                        JObject.Parse(
                            "{\"bufferView\":2,\"componentType\":5126,\"count\":2,\"type\":\"SCALAR\",\"min\":[0],\"max\":[1]}"
                        )
                    );
                    ((JArray)model["accessors"]).Add(
                        new JObject
                        {
                            ["bufferView"] = 3,
                            ["componentType"] = 5126,
                            ["count"] = 2,
                            ["type"] =
                                animateMaterial ? "SCALAR"
                                : animateCamera ? "VEC4"
                                : "VEC3",
                        }
                    );
                    if (animateMaterial)
                        extensions.Add("KHR_animation_pointer");
                    JObject target = animateMaterial
                        ? JObject.Parse(
                            "{\"path\":\"pointer\",\"extensions\":{\"KHR_animation_pointer\":{\"pointer\":\"/materials/0/pbrMetallicRoughness/roughnessFactor\"}}}"
                        )
                        : new JObject
                        {
                            ["path"] = animateCamera ? "rotation" : "translation",
                            ["node"] = animateCamera ? cameraNode : 0,
                        };
                    model["animations"] = new JArray(
                        new JObject
                        {
                            ["name"] = "Pulse",
                            ["samplers"] = new JArray(
                                new JObject { ["input"] = 2, ["output"] = 3 }
                            ),
                            ["channels"] = new JArray(
                                new JObject { ["sampler"] = 0, ["target"] = target }
                            ),
                        }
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
            if (animateMaterial || alternateScene || animateCamera || hullTravelDepth.HasValue)
            {
                writer.Write(0f);
                writer.Write(1f);
                foreach (
                    float value in animateMaterial ? new[] { 0.25f, 0.75f }
                    : animateCamera
                        ? new[]
                        {
                            0f,
                            0f,
                            Mathf.Sin(0.1f),
                            Mathf.Cos(0.1f),
                            0f,
                            0f,
                            Mathf.Sin(0.1f),
                            Mathf.Cos(0.1f),
                        }
                    : hullTravelDepth is float depth ? new[] { 0f, 0f, 0f, 0f, 0f, -depth }
                    : new[] { 0f, 3f, 0f, 0f, 4f, 0f }
                )
                    writer.Write(value);
            }
        }

        /// <summary>
        /// Writes named detail scenes, with one optionally using another texture definition.
        /// </summary>
        /// <param name="root">The temporary model directory.</param>
        /// <param name="separateScene">The scene with a distinct texture, or minus one to share across all three.</param>
        /// <param name="extraScene">An optional fourth named scene.</param>
        public static void WriteTexturedDetails(
            string root,
            int separateScene,
            string extraScene = null
        )
        {
            WriteTriangle(root);
            RewriteTriangle(
                root,
                model =>
                {
                    model["scenes"] = JArray.Parse(
                        "[{\"name\":\"Near\",\"nodes\":[0]},{\"name\":\"Middle\",\"nodes\":[1]},{\"name\":\"Far\",\"nodes\":[2]}]"
                    );
                    if (extraScene != null)
                        ((JArray)model["scenes"]).Add(
                            new JObject { ["name"] = extraScene, ["nodes"] = new JArray(3) }
                        );
                    model["nodes"] = new JArray(
                        Enumerable
                            .Range(0, ((JArray)model["scenes"]).Count)
                            .Select(level => new JObject
                            {
                                ["name"] = $"DetailNode{level}",
                                ["mesh"] = level == separateScene ? 1 : 0,
                            })
                    );
                    var secondMesh = (JObject)model["meshes"][0].DeepClone();
                    secondMesh["primitives"][0]["material"] = 1;
                    ((JArray)model["meshes"]).Add(secondMesh);
                    model["materials"] = JArray.Parse(
                        "[{\"pbrMetallicRoughness\":{\"baseColorTexture\":{\"index\":0}}},{\"pbrMetallicRoughness\":{\"baseColorTexture\":{\"index\":1}}}]"
                    );
                    model["textures"] = JArray.Parse("[{\"source\":0},{\"source\":1}]");
                    model["images"] = JArray.Parse(
                        "[{\"uri\":\"hull.png\"},{\"uri\":\"far.png\"}]"
                    );
                }
            );
            Texture2D image = new(1, 1);
            try
            {
                image.SetPixel(0, 0, Color.red);
                image.Apply();
                File.WriteAllBytes(Path.Combine(root, "hull.png"), image.EncodeToPNG());
                image.SetPixel(0, 0, Color.blue);
                image.Apply();
                File.WriteAllBytes(Path.Combine(root, "far.png"), image.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        /// <summary>
        /// Embeds an image that only the alternate material in two scenes uses for base color.
        /// </summary>
        /// <param name="root">The temporary model directory.</param>
        /// <param name="imageName">The texture name used to count live decodes.</param>
        public static void WriteEmbeddedVariantTexture(string root, string imageName)
        {
            WriteTriangle(root, variants: true, alternateScene: true);
            Texture2D image = new(1, 1);
            byte[] png;
            try
            {
                image.SetPixel(0, 0, Color.magenta);
                image.Apply();
                png = image.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
            RewriteTriangle(
                root,
                glb =>
                {
                    var views = (JArray)glb["bufferViews"];
                    glb["images"] = new JArray(
                        new JObject
                        {
                            ["bufferView"] = views.Count,
                            ["mimeType"] = "image/png",
                            ["name"] = imageName,
                        }
                    );
                    views.Add(
                        new JObject
                        {
                            ["buffer"] = 0,
                            ["byteOffset"] = (int)glb["buffers"][0]["byteLength"],
                            ["byteLength"] = png.Length,
                        }
                    );
                    glb["buffers"][0]["byteLength"] =
                        (int)glb["buffers"][0]["byteLength"] + png.Length;
                    glb["textures"] = new JArray(new JObject { ["source"] = 0 });
                    glb["materials"][1]["pbrMetallicRoughness"]["baseColorTexture"] = new JObject
                    {
                        ["index"] = 0,
                    };
                },
                png
            );
        }

        /// <summary>
        /// Changes the fixture's GLB JSON while retaining its binary chunk.
        /// </summary>
        /// <param name="root">The fixture directory.</param>
        /// <param name="edit">Edits the fixture descriptor.</param>
        /// <param name="append">Optional data to append to the aligned binary chunk.</param>
        internal static void RewriteTriangle(
            string root,
            Action<JObject> edit,
            byte[] append = null
        )
        {
            string path = Path.Combine(root, "triangle.glb");
            byte[] file = File.ReadAllBytes(path);
            using BinaryReader reader = new(new MemoryStream(file));
            reader.BaseStream.Position = 12;
            int jsonLength = reader.ReadInt32();
            int jsonTag = reader.ReadInt32();
            JObject model = JObject.Parse(Encoding.UTF8.GetString(reader.ReadBytes(jsonLength)));
            byte[] bin = reader.ReadBytes(file.Length - (int)reader.BaseStream.Position);
            if (append != null)
            {
                int offset = bin.Length;
                Array.Resize(ref bin, (offset + append.Length + 3) & ~3);
                Buffer.BlockCopy(BitConverter.GetBytes(bin.Length - 8), 0, bin, 0, 4);
                Buffer.BlockCopy(append, 0, bin, offset, append.Length);
            }
            edit(model);
            string description = model.ToString(Newtonsoft.Json.Formatting.None);
            byte[] json = Encoding.UTF8.GetBytes(
                description.PadRight((description.Length + 3) & ~3)
            );
            using BinaryWriter writer = new(File.Create(path));
            writer.Write(0x46546c67);
            writer.Write(2);
            writer.Write(20 + json.Length + bin.Length);
            writer.Write(json.Length);
            writer.Write(jsonTag);
            writer.Write(json);
            writer.Write(bin);
        }
    }
}
