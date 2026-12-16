using System;
using System.Collections;
using System.IO;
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
