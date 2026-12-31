using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UI;
using StringComparison = global::System.StringComparison;

namespace Rebellion.Tests.UI.SceneUI.LoadingScreen
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class LoadingScreenShuttleTests
    {
        private LoadingScreenView _instance;
        private ContentFileResolver _resolver;

        /// <summary>
        /// Creates the loading screen used to load the shipped shuttle.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            string root = Path.Combine(Application.dataPath, "Content");
            _resolver = new ContentFileResolver(
                root,
                Path.Combine(root, "Packs", "ClassicGalacticCivilWar")
            );
            _instance = Object.Instantiate(Resources.Load<LoadingScreenView>("UI/LoadingScreen"));
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                foreach (Camera camera in _instance.GetComponentsInChildren<Camera>(true))
                    camera.enabled = false;
            }
        }

        /// <summary>
        /// Destroys the loading screen and lets Unity release its model and audio.
        /// </summary>
        /// <returns>The frame after the loading screen is destroyed.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_instance != null)
                Object.Destroy(_instance.gameObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Initialize_ApplicationShuttleExists_LoadsRenderableModel()
        {
            _instance.Initialize(_resolver);

            Transform modelRoot = _instance.transform.Find("ShuttleRig/ModelRoot");
            float timeout = Time.realtimeSinceStartup + 10f;
            while (
                modelRoot.GetComponentsInChildren<Renderer>().Length == 0
                && Time.realtimeSinceStartup < timeout
            )
            {
                yield return null;
            }

            Assert.IsNotEmpty(modelRoot.GetComponentsInChildren<Renderer>());
            Transform engineRoot = null;
            int exhaustPlumeCount = 0;
            foreach (Transform child in modelRoot.GetComponentsInChildren<Transform>())
            {
                if (child.name == "ion-engine_39")
                    engineRoot = child;
                if (child.name.StartsWith("EnginePlume", StringComparison.Ordinal))
                {
                    exhaustPlumeCount++;
                    Assert.AreEqual(engineRoot, child.parent);
                    Assert.AreEqual(
                        "Custom/LoadingShuttleExhaust",
                        child.GetComponent<MeshRenderer>().sharedMaterial.shader.name
                    );
                }
            }
            Assert.IsNotNull(engineRoot);
            Assert.AreEqual(4, exhaustPlumeCount);
            Assert.IsEmpty(modelRoot.GetComponentsInChildren<ParticleSystem>());
            Assert.IsEmpty(modelRoot.GetComponentsInChildren<Light>());
        }

        [UnityTest]
        public IEnumerator Initialize_MainMenuPlanetCameraPresent_ExcludesShuttleAndExhaust()
        {
            _instance.Initialize(_resolver);
            Transform modelRoot = _instance.transform.Find("ShuttleRig/ModelRoot");
            float deadline = Time.realtimeSinceStartup + 10f;
            while (
                modelRoot.GetComponentsInChildren<Renderer>(true).Length == 0
                && Time.realtimeSinceStartup < deadline
            )
                yield return null;
            Renderer[] renderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            Assert.IsNotEmpty(renderers);
            GameObject menu = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/MainMenu/MainMenuRoot.prefab"
            );
            Camera planetCamera = menu.transform.Find("PlanetRig/Camera").GetComponent<Camera>();
            Camera shuttleCamera = _instance
                .transform.Find("ShuttleRig/CameraOrbit/Camera")
                .GetComponent<Camera>();

            foreach (Renderer renderer in renderers)
            {
                int layerMask = 1 << renderer.gameObject.layer;
                Assert.That(shuttleCamera.cullingMask & layerMask, Is.Not.Zero, renderer.name);
                Assert.That(planetCamera.cullingMask & layerMask, Is.Zero, renderer.name);
            }
        }

        [UnityTest]
        public IEnumerator Initialize_HiddenPresentation_NormalizesCompleteModel()
        {
            yield return VerifyModelFraming(true, 1f);
        }

        [UnityTest]
        public IEnumerator Initialize_ScaledCanvas_PreservesCameraDistanceAndModelSize()
        {
            yield return VerifyModelFraming(false, 2f);
        }

        [UnityTest]
        public IEnumerator Initialize_ShippedReactorAudio_LoadsClip()
        {
            _instance.Initialize(_resolver);

            AudioSource flightAudio = _instance.GetComponent<AudioSource>();
            yield return WaitForClip(flightAudio);
            Assert.AreEqual("shuttle-reactor", flightAudio.clip.name);
        }

        [UnityTest]
        public IEnumerator Initialize_ActiveModChanges_UsesItsReactorRecording()
        {
            _instance.Initialize(_resolver);
            AudioSource flightAudio = _instance.GetComponent<AudioSource>();
            yield return WaitForClip(flightAudio);
            int originalSamples = flightAudio.clip.samples;
            string folder = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N"));
            try
            {
                string target = Path.Combine(folder, ApplicationSounds.ShuttleReactor + ".wav");
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(_resolver.ResolveFile(ApplicationSounds.Select, ".wav"), target);
                var modded = new ContentFileResolver(
                    _resolver.ContentRootPath,
                    _resolver.PackRootPath,
                    new[] { folder }
                );

                _instance.Initialize(modded);
                yield return WaitForClip(flightAudio);

                Assert.That(flightAudio.clip.samples, Is.Not.EqualTo(originalSamples));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// Waits for a recording to be assigned by the loading view.
        /// </summary>
        /// <param name="source">The shuttle's audio source.</param>
        /// <returns>The frames needed by the pending load.</returns>
        private static IEnumerator WaitForClip(AudioSource source)
        {
            float deadline = Time.realtimeSinceStartup + 10f;
            while (source.clip == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.IsNotNull(source.clip);
        }

        /// <summary>
        /// Verifies that loading and resizing the UI preserve the shuttle's physical framing.
        /// </summary>
        /// <param name="hidden">Whether the model loads while its presentation is hidden.</param>
        /// <param name="canvasScale">The initial UI scale to apply before loading.</param>
        /// <returns>The asynchronous framing verification sequence.</returns>
        private IEnumerator VerifyModelFraming(bool hidden, float canvasScale)
        {
            // Measure the authored pose before the flight animation moves the shuttle.
            _instance.enabled = false;
            CanvasScaler scaler = _instance.GetComponentInChildren<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = canvasScale;
            yield return null;
            Canvas.ForceUpdateCanvases();
            if (hidden)
                _instance.SetVisible(false);
            _instance.Initialize(_resolver);

            Transform modelRoot = _instance.transform.Find("ShuttleRig/ModelRoot");
            float timeout = Time.realtimeSinceStartup + 10f;
            while (!HasPosedShuttle(modelRoot) && Time.realtimeSinceStartup < timeout)
                yield return null;
            Assert.IsTrue(
                HasPosedShuttle(modelRoot),
                "Shuttle setup did not finish before timeout."
            );
            if (hidden)
                Assert.IsFalse(_instance.gameObject.activeInHierarchy);
            _instance.SetVisible(true);
            yield return null;
            Canvas.ForceUpdateCanvases();

            Bounds bounds = default;
            bool found = false;
            foreach (Renderer renderer in modelRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.name.StartsWith("EnginePlume", StringComparison.Ordinal))
                    continue;
                if (found)
                    bounds.Encapsulate(renderer.bounds);
                else
                    bounds = renderer.bounds;
                found = true;
            }
            Camera camera = _instance
                .transform.Find("ShuttleRig/CameraOrbit/Camera")
                .GetComponent<Camera>();
            float cameraDepth = camera
                .transform.InverseTransformDirection(bounds.center - camera.transform.position)
                .z;
            float largestDimension = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            TestContext.WriteLine(
                $"Hidden={hidden}; canvas={canvasScale}; rigScale={modelRoot.lossyScale}; bounds={bounds.size}; cameraDepth={cameraDepth}; modelScale={modelRoot.GetChild(0).localScale}"
            );
            Assert.That(largestDimension, Is.EqualTo(2.05f).Within(0.03f));
            Assert.That(cameraDepth, Is.EqualTo(6.4f).Within(0.03f));
            Transform rig = modelRoot.parent;
            Transform fillLight = rig.Find("FillLight");
            float fillDistance = Vector3.Distance(fillLight.position, rig.position);
            Assert.That(fillDistance, Is.EqualTo(Mathf.Sqrt(13.5f)).Within(0.01f));

            Vector3 cameraPosition = camera.transform.position;
            Vector3 lightPosition = fillLight.position;
            Vector3 modelScale = modelRoot.lossyScale;
            scaler.scaleFactor = 3f;
            yield return null;
            Canvas.ForceUpdateCanvases();

            Assert.That(camera.transform.position, Is.EqualTo(cameraPosition));
            Assert.That(fillLight.position, Is.EqualTo(lightPosition));
            Assert.That(modelRoot.lossyScale, Is.EqualTo(modelScale));
        }

        /// <summary>
        /// Detects the exhaust meshes added at the end of shuttle setup.
        /// </summary>
        /// <param name="modelRoot">The hierarchy containing the shuttle and its exhaust.</param>
        /// <returns>True when all four exhaust meshes have been created.</returns>
        private static bool HasPosedShuttle(Transform modelRoot)
        {
            return modelRoot
                    .GetComponentsInChildren<Renderer>(true)
                    .Count(renderer =>
                        renderer.name.StartsWith("EnginePlume", StringComparison.Ordinal)
                    ) == 4;
        }
    }
}
