using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Rebellion.Tests.Content;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Hud
{
    [TestFixture]
    public sealed class StrategyAdvisorModelTests
    {
        private string root;
        private GameObject parent;
        private ContentAssets assets;
        private ContentModelCache cache;
        private StrategyAdvisorTheme theme;

        /// <summary>
        /// Creates an isolated pack under a hidden, zero-scale parent.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "advisor-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            assets = new ContentAssets(new ContentFileResolver(root, root));
            cache = new ContentModelCache(assets);
            parent = new GameObject("Advisor test");
            parent.SetActive(false);
            parent.transform.localScale = Vector3.zero;
            theme = new StrategyAdvisorTheme
            {
                ProtocolModelPath = "Pack/triangle",
                AnimationImageRoot = "Pack/Portraits",
                ProtocolIdleAnimation = "Idle",
            };
        }

        /// <summary>
        /// Releases the cache and its temporary pack.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            cache.Dispose();
            assets.Dispose();
            Object.DestroyImmediate(parent);
            Directory.Delete(root, true);
        }

        [Test]
        public async Task LoadAsync_ImageRole_SkipsModelAndPreviewLookupsAsync()
        {
            using StrategyAdvisorModel role = await StrategyAdvisorModel.LoadAsync(
                theme,
                true,
                cache,
                assets,
                parent.transform,
                default
            );

            Assert.IsNull(role);
            Assert.AreEqual(0, parent.transform.childCount);
        }

        [Test]
        public void LoadAsync_CanceledBeforeLoading_LeavesNoHiddenInstance()
        {
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await StrategyAdvisorModel.LoadAsync(
                    theme,
                    false,
                    cache,
                    assets,
                    parent.transform,
                    new CancellationToken(true)
                )
            );

            Assert.AreEqual(0, parent.transform.childCount);
        }

        [Test]
        public async Task LoadAsync_UnriggedMesh_ReleasesFailedInstanceAsync()
        {
            WritePreview(root);
            ContentModelCacheTests.WriteTriangle(root);

            try
            {
                using StrategyAdvisorModel bad = await StrategyAdvisorModel.LoadAsync(
                    theme,
                    false,
                    cache,
                    assets,
                    parent.transform,
                    default
                );
                Assert.Fail("Accepted a model without a rig.");
            }
            catch (InvalidDataException)
            {
                Assert.AreEqual(0, parent.transform.childCount);
            }
        }

        [Test]
        public async Task Sample_ZeroScaleCanvas_InterpolatesVisiblePoseAsync()
        {
            RequireGraphics();
            WriteModel(root);
            using StrategyAdvisorModel role = await StrategyAdvisorModel.LoadAsync(
                theme,
                false,
                cache,
                assets,
                parent.transform,
                default
            );
            double idle = Center(role.Portrait);
            role.Begin("Notifications__Report__Motion");
            role.Sample(.5f, .5f);
            double halfway = Center(role.Portrait);
            role.Sample(.98f, .48f);
            double end = Center(role.Portrait);

            Assert.That(Math.Abs(end - idle), Is.GreaterThan(12));
            Assert.That(halfway, Is.EqualTo((idle + end) * .5).Within(1));
        }

        [Test]
        public async Task ShowIdle_CompletedCue_BlendsBackBeforeSettlingAsync()
        {
            RequireGraphics();
            WriteModel(root);
            using StrategyAdvisorModel role = await StrategyAdvisorModel.LoadAsync(
                theme,
                false,
                cache,
                assets,
                parent.transform,
                default
            );
            double idle = Center(role.Portrait);
            role.Begin("Notifications__Report__Motion");
            role.Sample(.9f, .9f);
            double end = Center(role.Portrait);

            role.ShowIdle();
            Assert.That(Center(role.Portrait), Is.EqualTo(end).Within(.1));
            role.Settle(.07f);
            Assert.That(Center(role.Portrait), Is.EqualTo((idle + end) * .5).Within(1));
            role.Settle(.2f);
            Assert.That(Center(role.Portrait), Is.EqualTo(idle).Within(.1));
        }

        /// <summary>
        /// Skips pixel comparisons on graphics-free test workers.
        /// </summary>
        internal static void RequireGraphics()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("This test reads pixels from the active graphics device.");
        }

        /// <summary>
        /// Writes a skinned triangle with two named transform clips.
        /// </summary>
        /// <param name="directory">The temporary pack root.</param>
        /// <param name="droid">Whether to author alert clips instead of report clips.</param>
        internal static void WriteModel(string directory, bool droid = false)
        {
            WritePreview(directory);
            string alert = Path.Combine(directory, "Portraits", "Alert", "Idle");
            Directory.CreateDirectory(alert);
            File.Copy(
                Path.Combine(directory, "Portraits", "Report", "Idle", "frame-000.png"),
                Path.Combine(alert, "frame-000.png")
            );
            ContentModelCacheTests.WriteTriangle(directory);
            // One direct joint moves a triangle along X. The held clip shares the first two keys.
            using MemoryStream stream = new();
            using BinaryWriter writer = new(stream);
            writer.Write(new byte[12]);
            for (int i = 0; i < 3; i++)
                WriteVector(writer, 1, 0, 0, 0);
            for (int i = 0; i < 16; i++)
                writer.Write(i % 5 == 0 ? 1f : 0f);
            WriteVector(writer, 0, 1);
            WriteVector(writer, 0, 0, 0, 0, 0, 0, .4f, 0, 0);
            ContentModelCacheTests.RewriteTriangle(
                directory,
                doc =>
                {
                    doc["nodes"] = JArray.Parse(
                        "[{name:'Actor',mesh:0,skin:0,children:[1,2,3]},{name:'Joint'},"
                            + "{name:'Deck',translation:[0,-0.8,0]},{name:'Indicator'}]"
                    );
                    doc["skins"] = JArray.Parse("[{skeleton:0,joints:[1],inverseBindMatrices:4}]");
                    JToken input = doc["meshes"][0]["primitives"][0]["attributes"];
                    input["JOINTS_0"] = 2;
                    input["WEIGHTS_0"] = 3;
                    AddAccessor(doc, 72, 12, 3, "VEC4", 5121);
                    AddAccessor(doc, 84, 48, 3, "VEC4");
                    AddAccessor(doc, 132, 64, 1, "MAT4");
                    AddAccessor(doc, 196, 8, 2, "SCALAR");
                    doc["accessors"][5]["min"] = new JArray(0);
                    doc["accessors"][5]["max"] = new JArray(1);
                    AddAccessor(doc, 204, 24, 2, "VEC3");
                    AddAccessor(doc, 216, 24, 2, "VEC3");
                    doc["buffers"][0]["byteLength"] = 240;
                    string prefix = droid ? "Notifications__Alert__" : "Notifications__Report__";
                    doc["animations"] = new JArray(
                        Clip(prefix + "Idle", 6),
                        Clip(prefix + "Motion", 7)
                    );
                },
                stream.ToArray()
            );
        }

        /// <summary>
        /// Appends a tightly packed accessor to the fixture.
        /// </summary>
        /// <param name="doc">The glTF document.</param>
        /// <param name="byteOffset">The first byte in the buffer.</param>
        /// <param name="byteLength">The size of the view in bytes.</param>
        /// <param name="count">The number of elements.</param>
        /// <param name="type">The shape of each element.</param>
        /// <param name="componentType">The numeric component type.</param>
        private static void AddAccessor(
            JObject doc,
            int byteOffset,
            int byteLength,
            int count,
            string type,
            int componentType = 5126
        )
        {
            var views = (JArray)doc["bufferViews"];
            var accessors = (JArray)doc["accessors"];
            accessors.Add(
                JObject.FromObject(
                    new
                    {
                        bufferView = views.Count,
                        componentType,
                        count,
                        type,
                    }
                )
            );
            views.Add(
                JObject.FromObject(
                    new
                    {
                        buffer = 0,
                        byteOffset,
                        byteLength,
                    }
                )
            );
        }

        /// <summary>
        /// Creates a translation clip for the single link.
        /// </summary>
        /// <param name="name">The embedded clip name.</param>
        /// <param name="output">The translation accessor index.</param>
        /// <returns>The embedded clip description.</returns>
        private static JObject Clip(string name, int output) =>
            JObject.FromObject(
                new
                {
                    name,
                    channels = new[]
                    {
                        new { sampler = 0, target = new { node = 1, path = "translation" } },
                    },
                    samplers = new[]
                    {
                        new
                        {
                            input = 5,
                            output,
                            interpolation = "LINEAR",
                        },
                    },
                }
            );

        /// <summary>
        /// Writes consecutive little-endian values.
        /// </summary>
        /// <param name="writer">The binary writer.</param>
        /// <param name="components">The scalar components.</param>
        private static void WriteVector(BinaryWriter writer, params float[] components)
        {
            foreach (float component in components)
                writer.Write(component);
        }

        /// <summary>
        /// Writes a portrait that sets the model target size.
        /// </summary>
        /// <param name="directory">The temporary pack root.</param>
        private static void WritePreview(string directory)
        {
            string output = Path.Combine(directory, "Portraits", "Report", "Idle");
            Directory.CreateDirectory(output);
            Texture2D still = new(96, 96);
            File.WriteAllBytes(Path.Combine(output, "frame-000.png"), still.EncodeToPNG());
            Object.DestroyImmediate(still);
        }

        /// <summary>
        /// Locates the opaque triangle independently of the translucent floor.
        /// </summary>
        /// <param name="portrait">The rendered portrait.</param>
        /// <returns>The mean X coordinate of opaque pixels.</returns>
        private static double Center(RenderTexture portrait)
        {
            var texture = new Texture2D(
                portrait.width,
                portrait.height,
                TextureFormat.RGBA32,
                false
            );
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = portrait;
                texture.ReadPixels(new Rect(0, 0, portrait.width, portrait.height), 0, 0);
                Color32[] pixels = texture.GetPixels32();
                var body = Enumerable
                    .Range(0, pixels.Length)
                    .Where(i => pixels[i].a > 230)
                    .ToArray();
                Assert.That(body.Length, Is.GreaterThan(100));
                return body.Average(i => i % portrait.width);
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(texture);
            }
        }
    }
}
