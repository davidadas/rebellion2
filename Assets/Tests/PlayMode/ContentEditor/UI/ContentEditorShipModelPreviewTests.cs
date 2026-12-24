using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UI;
using CacheFixture = Rebellion.Tests.Content.ContentModelCacheTests;
using Object = UnityEngine.Object;
using PreviewFixture = Rebellion.Tests.ContentEditor.UI.ContentEditorShipModelPreviewTests;

namespace Rebellion.Tests.PlayMode.ContentEditor.UI
{
    [TestFixture]
    public sealed class ContentEditorShipModelPreviewTests
    {
        private string root;
        private GameObject rig;
        private Camera camera;
        private TMP_Dropdown cameras;
        private TMP_Dropdown clips;
        private ContentEditorShipModelPreview preview;

        /// <summary>
        /// Creates the preview and binds its runtime camera and animation controls.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "ship-preview-" + Guid.NewGuid());
            Directory.CreateDirectory(root);
            rig = new GameObject("Preview rig");
            camera = new GameObject("Preview camera", typeof(Camera)).GetComponent<Camera>();
            camera.transform.SetParent(rig.transform, false);
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                camera.gameObject.SetActive(false);
            var viewport = new GameObject("Viewport", typeof(RawImage));
            viewport.transform.SetParent(rig.transform, false);
            viewport.SetActive(false);
            preview = viewport.AddComponent<ContentEditorShipModelPreview>();
            cameras = new GameObject("Cameras", typeof(TMP_Dropdown)).GetComponent<TMP_Dropdown>();
            cameras.transform.SetParent(viewport.transform, false);
            clips = new GameObject("Clips", typeof(TMP_Dropdown)).GetComponent<TMP_Dropdown>();
            clips.transform.SetParent(viewport.transform, false);
            using SerializedObject serialized = new(preview);
            serialized.FindProperty("camera").objectReferenceValue = camera;
            serialized.FindProperty("cameraDropdown").objectReferenceValue = cameras;
            serialized.FindProperty("clipDropdown").objectReferenceValue = clips;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            viewport.SetActive(true);
        }

        /// <summary>
        /// Releases the preview and removes the generated GLB files.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(rig);
            Directory.Delete(root, true);
        }

        [UnityTest]
        public IEnumerator Show_NewModelAfterEmbeddedCamera_RestoresOrbitClipping()
        {
            CacheFixture.WriteTriangle(root, camera: true, cameraNearClip: 10f);
            File.Move(Path.Combine(root, "triangle.glb"), Path.Combine(root, "inspection.glb"));
            CacheFixture.WriteTriangle(root);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            var first = PreviewFixture.ShowAsync(preview, assets, "Pack/inspection");
            while (!first.IsCompleted)
                yield return null;
            first.GetAwaiter().GetResult();
            cameras.value = 1;
            Assert.That(camera.nearClipPlane, Is.EqualTo(10f));

            var next = PreviewFixture.ShowAsync(preview, assets, "Pack/triangle");
            while (!next.IsCompleted)
                yield return null;
            next.GetAwaiter().GetResult();
            Assert.That(camera.nearClipPlane, Is.EqualTo(0.01f));
        }

        [UnityTest]
        public IEnumerator Show_EmbeddedCameraWithoutFixedAspect_UsesViewportProjection()
        {
            CacheFixture.WriteTriangle(root, camera: true);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            var loading = PreviewFixture.ShowAsync(
                preview,
                assets,
                "Pack/triangle",
                viewport: new Vector2Int(400, 800)
            );
            while (!loading.IsCompleted)
                yield return null;
            loading.GetAwaiter().GetResult();
            cameras.value = 1;

            Matrix4x4 projection = camera.projectionMatrix;
            Assert.That(projection.m11 / projection.m00, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(camera.fieldOfView, Is.EqualTo(0.5f * Mathf.Rad2Deg).Within(0.0001f));
        }

        [UnityTest]
        public IEnumerator Show_EmbeddedCameraWithFixedAspect_FitsAuthoredFraming()
        {
            CacheFixture.WriteTriangle(root, camera: true, cameraAspect: 2f);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            var loading = PreviewFixture.ShowAsync(
                preview,
                assets,
                "Pack/triangle",
                viewport: new Vector2Int(400, 800)
            );
            while (!loading.IsCompleted)
                yield return null;
            loading.GetAwaiter().GetResult();
            cameras.value = 1;

            // Preserve the authored horizontal field at any viewport aspect.
            float authoredHorizontal = 2f * Mathf.Tan(0.25f);
            Assert.That(
                1f / camera.projectionMatrix.m00,
                Is.EqualTo(authoredHorizontal).Within(0.0001f)
            );
        }

        [UnityTest]
        public IEnumerator Show_AnimationToggledOff_RestoresUnanimatedHull()
        {
            CacheFixture.WriteTriangle(root, alternateScene: true);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            var loading = PreviewFixture.ShowAsync(preview, assets, "Pack/triangle", scale: 10f);
            while (!loading.IsCompleted)
                yield return null;
            loading.GetAwaiter().GetResult();
            Transform hull = rig.GetComponentInChildren<MeshFilter>().transform;

            clips.value = 1;
            yield return null;
            Transform animated = rig.GetComponentInChildren<MeshFilter>().transform;
            Assert.That(animated.localPosition.y, Is.GreaterThanOrEqualTo(3f));
            Assert.That(animated.lossyScale.x, Is.EqualTo(10f).Within(0.0001f));

            clips.value = 0;
            Assert.That(rig.GetComponentInChildren<MeshFilter>().transform, Is.SameAs(hull));
            Assert.That(hull.localPosition.y, Is.Zero);
        }

        [UnityTest]
        public IEnumerator Show_EmbeddedCameraOnScaledShip_ScalesClippingDistances()
        {
            CacheFixture.WriteTriangle(root, camera: true, cameraNearClip: 1f, cameraFarClip: 4f);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            var loading = PreviewFixture.ShowAsync(preview, assets, "Pack/triangle", scale: 3f);
            while (!loading.IsCompleted)
                yield return null;
            loading.GetAwaiter().GetResult();
            cameras.value = 1;

            Assert.That(camera.nearClipPlane, Is.EqualTo(3f));
            Assert.That(camera.farClipPlane, Is.EqualTo(12f));
            Assert.That(camera.WorldToViewportPoint(Vector3.zero).z, Is.InRange(3f, 12f));
        }

        [UnityTest]
        public IEnumerator Show_EmbeddedCameraWithoutFarPlane_KeepsProjectionFinite()
        {
            CacheFixture.WriteTriangle(root, camera: true, cameraFarClip: null);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            var loading = PreviewFixture.ShowAsync(preview, assets, "Pack/triangle");
            while (!loading.IsCompleted)
                yield return null;
            loading.GetAwaiter().GetResult();
            cameras.value = 1;

            Assert.That(float.IsFinite(camera.projectionMatrix.m22), Is.True);
            Assert.That(
                camera.WorldToViewportPoint(Vector3.zero).z,
                Is.InRange(camera.nearClipPlane, camera.farClipPlane)
            );
        }

        [UnityTest]
        public IEnumerator Show_AnimatedHullWithNoFarPlane_RemainsInsideTheCameraRange()
        {
            CacheFixture.WriteTriangle(
                root,
                camera: true,
                cameraFarClip: null,
                hullTravelDepth: 40f
            );
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            var loading = PreviewFixture.ShowAsync(preview, assets, "Pack/triangle");
            while (!loading.IsCompleted)
                yield return null;
            loading.GetAwaiter().GetResult();
            cameras.value = 1;
            float originalFar = camera.farClipPlane;
            clips.value = 1;
            var animation = rig.GetComponentInChildren<Animation>();
            animation["Pulse"].speed = 0;
            animation["Pulse"].time = 0.5f;
            animation.Sample();
            yield return null;
            yield return null;

            Vector3 hull = rig.GetComponentInChildren<MeshFilter>().transform.position;
            float depth = camera.WorldToViewportPoint(hull).z;
            Assert.That(depth, Is.GreaterThan(originalFar));
            Assert.That(depth, Is.LessThan(camera.farClipPlane));
        }

        [UnityTest]
        public IEnumerator Show_EmbeddedCameraRoll_KeepsHullInFrontDuringAndAfterPlayback()
        {
            CacheFixture.WriteTriangle(root, camera: true, animateCamera: true);
            using ContentAssets assets = new(new ContentFileResolver(root, root));
            var loading = PreviewFixture.ShowAsync(preview, assets, "Pack/triangle");
            while (!loading.IsCompleted)
                yield return null;
            loading.GetAwaiter().GetResult();
            cameras.value = 1;
            Quaternion resting = camera.transform.rotation;

            clips.value = 1;
            yield return null;
            yield return null;
            Assert.That(Quaternion.Angle(resting, camera.transform.rotation), Is.GreaterThan(1f));
            Assert.That(camera.WorldToViewportPoint(Vector3.zero).z, Is.GreaterThan(0f));

            clips.value = 0;
            Assert.That(Quaternion.Angle(resting, camera.transform.rotation), Is.LessThan(0.01f));
            Assert.That(camera.WorldToViewportPoint(Vector3.zero).z, Is.GreaterThan(0f));
        }
    }
}
