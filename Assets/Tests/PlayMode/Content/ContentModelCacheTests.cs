using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Rebellion.Tests.PlayMode.Content
{
    [TestFixture]
    public sealed class ContentModelCacheTests
    {
        [UnityTest]
        public IEnumerator InstantiateAsync_ThreeDetailScenes_SharesOnlyMatchingTextures(
            [Values(-1, 0, 2)] int separateScene
        )
        {
            string root = Path.Combine(Path.GetTempPath(), "model-textures-" + Guid.NewGuid());
            Directory.CreateDirectory(root);
            GameObject parent = new("Model test");
            try
            {
                Rebellion.Tests.Content.ContentModelCacheTests.WriteTexturedDetails(
                    root,
                    separateScene
                );
                using ContentAssets assets = new(new ContentFileResolver(root, root));
                using ContentModelCache models = new(assets);
                var loading = Task.WhenAll(
                    Enumerable
                        .Range(0, 3)
                        .Select(level =>
                            models.InstantiateAsync(
                                "Pack/triangle",
                                parent.transform,
                                default,
                                level
                            )
                        )
                );
                while (!loading.IsCompleted)
                    yield return null;
                var scenes = loading.GetAwaiter().GetResult();
                try
                {
                    var textures = scenes
                        .Select(scene =>
                            scene
                                .ModelRoot.GetComponentInChildren<Renderer>()
                                .sharedMaterial.mainTexture
                        )
                        .ToArray();
                    Assert.IsNotNull(textures[0]);
                    Assert.IsNotNull(textures[2]);
                    Assert.AreEqual(separateScene != 0, ReferenceEquals(textures[0], textures[1]));
                    Assert.AreEqual(separateScene != 2, ReferenceEquals(textures[1], textures[2]));
                    models.Dispose();
                    scenes[0].Dispose();
                    yield return null;
                    Assert.IsTrue(
                        textures[1] && textures[2],
                        "Surviving LODs retain their textures."
                    );
                    scenes[1].Dispose();
                    scenes[2].Dispose();
                    for (int frame = 0; frame < 5 && textures.Any(texture => texture); frame++)
                        yield return null;
                    Assert.IsTrue(
                        textures.All(texture => !texture),
                        "The last instance releases the textures."
                    );
                }
                finally
                {
                    foreach (var scene in scenes)
                        scene.Dispose();
                }
            }
            finally
            {
                Object.Destroy(parent);
                Directory.Delete(root, true);
            }
        }

        [UnityTest]
        public IEnumerator ApplyMaterialVariant_EmbeddedVariantOnlyTexture_RetainsOneDecodeAcrossScenes()
        {
            string root = Path.Combine(Path.GetTempPath(), "variant-texture-" + Guid.NewGuid());
            Directory.CreateDirectory(root);
            string imageName = "Variant-only hull " + Guid.NewGuid();
            GameObject parent = new("Model test");
            try
            {
                Rebellion.Tests.Content.ContentModelCacheTests.WriteEmbeddedVariantTexture(
                    root,
                    imageName
                );
                using ContentAssets assets = new(new ContentFileResolver(root, root));
                using ContentModelCache models = new(assets);
                var loading = Task.WhenAll(
                    models.InstantiateAsync("Pack/triangle", parent.transform, default, 0),
                    models.InstantiateAsync("Pack/triangle", parent.transform, default, 1)
                );
                while (!loading.IsCompleted)
                    yield return null;
                var scenes = loading.GetAwaiter().GetResult();
                using var near = scenes[0];
                using var far = scenes[1];
                near.ApplyMaterialVariant(0);
                far.ApplyMaterialVariant(0);
                Texture bound = near
                    .ModelRoot.GetComponentInChildren<Renderer>()
                    .sharedMaterial.mainTexture;
                Assert.That(bound.name, Is.EqualTo(imageName));
                Assert.That(bound.isDataSRGB, Is.True);
                Assert.That(
                    far.ModelRoot.GetComponentInChildren<Renderer>().sharedMaterial.mainTexture,
                    Is.SameAs(bound)
                );
                Assert.That(
                    Resources
                        .FindObjectsOfTypeAll<Texture2D>()
                        .Where(texture => texture.name == imageName),
                    Is.EquivalentTo(new[] { bound })
                );

                models.Dispose();
                near.Dispose();
                far.Dispose();
                for (int frame = 0; frame < 5 && bound; frame++)
                    yield return null;
                Assert.That(
                    Resources
                        .FindObjectsOfTypeAll<Texture2D>()
                        .Any(texture => texture.name == imageName),
                    Is.False
                );
            }
            finally
            {
                Object.Destroy(parent);
                Directory.Delete(root, true);
            }
        }

        [UnityTest]
        public IEnumerator Dispose_LiveClone_KeepsAssetsUntilTheCloneIsReleased(
            [Values(false, true)] bool useDefaultMaterial
        )
        {
            string root = Path.Combine(Path.GetTempPath(), "model-lifetime-" + Guid.NewGuid());
            Directory.CreateDirectory(root);
            GameObject parent = new("Model test");
            try
            {
                Rebellion.Tests.Content.ContentModelCacheTests.WriteTriangle(
                    root,
                    useDefaultMaterial: useDefaultMaterial
                );
                using ContentAssets assets = new(new ContentFileResolver(root, root));
                using ContentModelCache models = new(assets);
                var loading = models.InstantiateAsync("Pack/triangle", parent.transform, default);
                while (!loading.IsCompleted)
                    yield return null;
                using ContentModelInstance model = loading.GetAwaiter().GetResult();
                Mesh mesh = model.ModelRoot.GetComponentInChildren<MeshFilter>().sharedMesh;
                Material material = model
                    .ModelRoot.GetComponentInChildren<Renderer>()
                    .sharedMaterial;

                models.Dispose();
                yield return null;
                Assert.That(mesh != null && material != null, Is.True);

                model.Dispose();
                yield return null;
                Assert.That(mesh == null && material == null, Is.True);
            }
            finally
            {
                Object.Destroy(parent);
                Directory.Delete(root, true);
            }
        }
    }
}
