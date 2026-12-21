using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Rebellion.Game;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.MainMenu
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class MainMenuViewTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/MainMenu/MainMenuRoot.prefab";

        private GameObject _prefabRoot;
        private MainMenuView _view;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _prefabRoot = PrefabUtility.LoadPrefabContents(_prefabPath);
            if (_prefabRoot == null)
                throw new InvalidOperationException($"Missing test prefab at {_prefabPath}.");

            _view = _prefabRoot.GetComponentInChildren<MainMenuView>(true);
            UIComponentTestHelper.InvokeLifecycle(_view, "OnEnable");
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UIComponentTestHelper.InvokeLifecycle(_view, "OnDisable");
            PrefabUtility.UnloadPrefabContents(_prefabRoot);
        }

        [TestCase(GameVictoryCondition.Conquest, "Standard Game")]
        [TestCase(GameVictoryCondition.Headquarters, "Headquarters Victory")]
        public void RenderVictoryCondition_KnownCondition_AppliesMatchingSpriteAndText(
            GameVictoryCondition condition,
            string expectedText
        )
        {
            Sprite expectedSprite =
                condition == GameVictoryCondition.Headquarters
                    ? GetField<Sprite>("headquartersVictoryConditionSprite")
                    : GetField<Sprite>("standardVictoryConditionSprite");

            _view.RenderVictoryCondition(condition);

            Image icon = GetField<Image>("victoryConditionIcon");
            Assert.AreSame(expectedSprite, icon.sprite);
            Assert.IsTrue(icon.gameObject.activeSelf);
            Assert.AreEqual(expectedText, GetField<TMP_Text>("victoryConditionText").text);
            Assert.AreEqual(
                condition == GameVictoryCondition.Headquarters,
                GetField<GameObject>("victoryConditionSelectionOverlay").activeSelf
            );
            Assert.AreEqual(
                condition != GameVictoryCondition.Headquarters,
                GetField<AutoRotate>("victoryConditionSpinner").enabled
            );
        }

        [Test]
        public void VerifyReferences_AuthoredPrefab_DoesNotThrow()
        {
            Assert.DoesNotThrow(() =>
                UIComponentTestHelper.InvokeLifecycle(_view, "VerifyReferences")
            );
        }

        [Test]
        public void AuthoredPrefab_ConfirmationLayer_IsFullScreenOutsideLetterboxedViewport()
        {
            Transform layer = _prefabRoot.transform.Find("UI/SceneConfirmationCanvas");
            Canvas canvas = layer.GetComponent<Canvas>();
            Transform viewport = _prefabRoot.transform.Find("UI/Canvas/Viewport");
            RectTransform blocker = (RectTransform)
                layer.Find("ConfirmationDialogTemplate/InputBlocker");

            Assert.AreEqual(RenderMode.ScreenSpaceOverlay, canvas.renderMode);
            Assert.IsTrue(canvas.isRootCanvas);
            Assert.IsFalse(layer.IsChildOf(viewport));
            Assert.AreEqual(Vector2.zero, blocker.anchorMin);
            Assert.AreEqual(Vector2.one, blocker.anchorMax);
            Assert.AreEqual(Vector2.zero, blocker.offsetMin);
            Assert.AreEqual(Vector2.zero, blocker.offsetMax);
        }

        [Test]
        public void AuthoredPrefab_IconAtlas_PreservesSourceColorEncoding()
        {
            Camera[] cameras = _prefabRoot.GetComponentsInChildren<Camera>(true);
            Camera atlas = cameras.Single(camera => camera.name == "IconAtlasCamera");
            Camera source = cameras.Single(camera =>
                camera.transform.parent.name == "IconRig_Faction1"
            );

            Assert.IsNotNull(_prefabRoot.GetComponent<ModelPreviewAtlas>());
            Assert.IsFalse(atlas.enabled);
            Assert.AreEqual(GraphicsFormat.R8G8B8A8_UNorm, source.targetTexture.graphicsFormat);
            Assert.AreEqual(GraphicsFormat.D16_UNorm, source.targetTexture.depthStencilFormat);
            Assert.AreEqual(1, source.targetTexture.antiAliasing);
            Assert.AreEqual(TextureWrapMode.Clamp, source.targetTexture.wrapMode);
            Assert.AreEqual(
                source.targetTexture.graphicsFormat,
                atlas.targetTexture.graphicsFormat
            );
            Assert.AreEqual(source.targetTexture.sRGB, atlas.targetTexture.sRGB);
            Assert.AreEqual(
                source.targetTexture.depthStencilFormat,
                atlas.targetTexture.depthStencilFormat
            );
        }

        [TestCase("EasyDifficultyToggle")]
        [TestCase("MediumDifficultyToggle")]
        [TestCase("HardDifficultyToggle")]
        public void AuthoredPrefab_DifficultyDisplay_UsesSquareAtlasCrop(string toggle)
        {
            _prefabRoot.GetComponent<ModelPreviewAtlas>().Initialize();
            RawImage icon = _prefabRoot
                .transform.Find(
                    $"UI/Canvas/Viewport/MainMenuControls/DifficultyGroup/{toggle}/Icon3D"
                )
                .GetComponent<RawImage>();

            Assert.AreEqual(
                icon.uvRect.width * icon.texture.width,
                icon.uvRect.height * icon.texture.height
            );
        }

        [Test]
        public void AuthoredPrefab_IconAtlas_KeepsLocalLightsOutsideOtherImageCrops()
        {
            ModelPreviewAtlas atlas = _prefabRoot.GetComponent<ModelPreviewAtlas>();
            atlas.Initialize();
            Camera camera = _prefabRoot
                .GetComponentsInChildren<Camera>(true)
                .Single(candidate => candidate.name == "IconAtlasCamera");
            RenderTexture texture = camera.targetTexture;
            RawImage[] images = _prefabRoot
                .GetComponentsInChildren<RawImage>(true)
                .Where(image => image.texture == texture)
                .ToArray();
            Light[] lights = _prefabRoot
                .GetComponentsInChildren<Light>(true)
                .Where(light => light.type != LightType.Directional)
                .ToArray();
            Assert.IsNotEmpty(images);
            Assert.IsNotEmpty(lights);

            float pixelsPerUnit = texture.height / (2f * camera.orthographicSize);
            foreach (Light light in lights)
            {
                Assert.IsTrue(light.type == LightType.Point || light.type == LightType.Spot);
                Vector3 owner = camera.WorldToViewportPoint(light.transform.parent.position);
                Vector2 ownerUv = new Vector2(owner.x, owner.y);
                Assert.AreEqual(1, images.Count(image => image.uvRect.Contains(ownerUv)));
                Vector3 position = camera.WorldToViewportPoint(light.transform.position);
                Vector2 lightPixel = new Vector2(
                    position.x * texture.width,
                    position.y * texture.height
                );
                float radius = light.range * pixelsPerUnit;
                if (light.type == LightType.Spot)
                {
                    Assert.AreEqual(
                        1f,
                        Mathf.Abs(Vector3.Dot(light.transform.forward, camera.transform.forward)),
                        0.0001f,
                        "The spot-cone projection requires alignment with the atlas camera."
                    );
                    // This bounds the entire finite cone, independently of model depth or rotation.
                    radius *= Mathf.Tan(light.spotAngle * 0.5f * Mathf.Deg2Rad);
                }

                foreach (RawImage image in images)
                {
                    Rect uv = image.uvRect;
                    if (uv.Contains(ownerUv))
                        continue;

                    Vector2 nearest = new Vector2(
                        Mathf.Clamp(lightPixel.x, uv.xMin * texture.width, uv.xMax * texture.width),
                        Mathf.Clamp(
                            lightPixel.y,
                            uv.yMin * texture.height,
                            uv.yMax * texture.height
                        )
                    );
                    Assert.Greater(
                        Vector2.Distance(lightPixel, nearest),
                        radius,
                        $"{light.transform.parent.name}/{light.name} reaches {image.transform.parent.name}."
                    );
                }
            }
        }

        [Test]
        public void AuthoredPrefab_OptionsOverlay_IsFullScreenAndInitiallyHidden()
        {
            Transform overlay = _prefabRoot.transform.Find("UI/OptionsOverlayCanvas");
            Assert.IsNotNull(overlay);
            Assert.IsFalse(overlay.gameObject.activeSelf);
            Assert.IsNotNull(overlay.GetComponent<UIWindowManager>());

            RectTransform dimmer = (RectTransform)overlay.Find("OptionsDimmer");
            RectTransform modalLayer = (RectTransform)overlay.Find("OptionsModalLayer");
            Assert.AreEqual(Vector2.zero, dimmer.anchorMin);
            Assert.AreEqual(Vector2.one, dimmer.anchorMax);
            Assert.AreEqual(Vector2.zero, dimmer.offsetMin);
            Assert.AreEqual(Vector2.zero, dimmer.offsetMax);
            Assert.AreEqual(Vector2.zero, modalLayer.anchorMin);
            Assert.AreEqual(Vector2.one, modalLayer.anchorMax);
            Assert.AreEqual(new Color(0f, 0f, 0f, 0.8f), dimmer.GetComponent<Image>().color);
        }

        [Test]
        public void AuthoredPrefab_AnalyticsConsentPage_BlocksInputAndStartsHidden()
        {
            Transform overlay = _prefabRoot.transform.Find("UI/AnalyticsConsentCanvas");
            Assert.IsNotNull(overlay);
            Assert.IsFalse(overlay.gameObject.activeSelf);
            Assert.AreEqual(1100, overlay.GetComponent<Canvas>().sortingOrder);
            Assert.IsNotNull(overlay.GetComponent<CanvasGroup>());

            AnalyticsConsentView consentView = overlay.GetComponent<AnalyticsConsentView>();
            Assert.IsNotNull(consentView);
            Assert.DoesNotThrow(consentView.VerifyReferences);
            Assert.IsTrue(overlay.Find("InputBlocker").GetComponent<Image>().raycastTarget);
            Assert.AreEqual(
                new Color(0f, 0f, 0f, 0.9f),
                overlay.Find("InputBlocker").GetComponent<Image>().color
            );
            RawImage backdrop = overlay.Find("Backdrop").GetComponent<RawImage>();
            Assert.IsFalse(backdrop.raycastTarget);
            Assert.AreEqual(Color.clear, backdrop.color);
            RectTransform page = (RectTransform)overlay.Find("ConsentPage");
            Assert.AreEqual(new Vector2(0.5f, 0.5f), page.anchorMin);
            Assert.AreEqual(new Vector2(0.5f, 0.5f), page.anchorMax);
            Assert.AreEqual(new Vector2(0.5f, 0.5f), page.pivot);
            Assert.AreEqual(Vector2.zero, page.anchoredPosition);
            Assert.AreEqual(new Vector2(300f, 154f), page.sizeDelta);
            Assert.AreEqual(
                new Vector2(298f, 152f),
                ((RectTransform)page.Find("PanelFill")).sizeDelta
            );

            Transform backgroundTransform = page.Find("Background");
            Image background = backgroundTransform.GetComponent<Image>();
            Assert.AreEqual(Image.Type.Sliced, background.type);
            Assert.AreEqual(new Color(0.34f, 0.37f, 0.40f, 0.50f), background.color);
            Assert.IsNull(backgroundTransform.GetComponent<Outline>());
            Assert.AreEqual("OPTIONAL", page.Find("Optional").GetComponent<TextMeshProUGUI>().text);
            Assert.AreEqual(
                "HELP US IMPROVE",
                page.Find("Heading").GetComponent<TextMeshProUGUI>().text
            );
            Assert.AreEqual(
                "Share optional analytics to help us improve the game.\nYou can change this any time in Settings.",
                page.Find("Body").GetComponent<TextMeshProUGUI>().text
            );
            Assert.IsNull(page.Find("Plea"));
            Assert.IsNull(page.Find("SobEmoji"));

            RectTransform allowButton = (RectTransform)page.Find("AllowButton");
            RectTransform declineButton = (RectTransform)page.Find("DeclineButton");
            Assert.AreEqual(allowButton.anchoredPosition.y, declineButton.anchoredPosition.y);
            Assert.AreEqual(new Vector2(128f, 23f), allowButton.sizeDelta);
            Assert.AreEqual(new Vector2(116f, 23f), declineButton.sizeDelta);
            Assert.IsNotNull(
                allowButton.Find("SurfaceMask/Surface").GetComponent<VerticalGradientEffect>()
            );
            Assert.IsNotNull(
                declineButton.Find("SurfaceMask/Surface").GetComponent<VerticalGradientEffect>()
            );
            Assert.AreEqual(
                new Color(0.31f, 0.82f, 0.87f, 0.70f),
                allowButton.GetComponent<Image>().color
            );
            Assert.AreEqual(
                new Color(0.50f, 0.53f, 0.56f, 0.58f),
                declineButton.GetComponent<Image>().color
            );
            Assert.IsNull(allowButton.GetComponent<Outline>());
            Assert.IsNull(declineButton.GetComponent<Outline>());
            Assert.IsNull(allowButton.GetComponent<ContentSpriteBinding>());
            Assert.IsNull(declineButton.GetComponent<ContentSpriteBinding>());

            Button allow = allowButton.GetComponent<Button>();
            Button decline = declineButton.GetComponent<Button>();
            Assert.AreEqual(Navigation.Mode.Explicit, allow.navigation.mode);
            Assert.AreSame(decline, allow.navigation.selectOnRight);
            Assert.AreSame(allow, decline.navigation.selectOnLeft);
            Assert.AreSame(allow, allow.navigation.selectOnUp);
            Assert.AreSame(decline, decline.navigation.selectOnDown);
        }

        [Test]
        public void AuthoredPrefab_ExitConfirmation_BlockerFillsMainMenu()
        {
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                "exitConfirmationDialog"
            );
            RectTransform root = (RectTransform)confirmation.transform;
            RectTransform blocker = (RectTransform)root.Find("InputBlocker");
            RectTransform dialogSurface = (RectTransform)root.Find("DialogSurface");

            Assert.AreEqual(Vector2.zero, root.anchorMin);
            Assert.AreEqual(Vector2.one, root.anchorMax);
            Assert.AreEqual(Vector2.zero, root.offsetMin);
            Assert.AreEqual(Vector2.zero, root.offsetMax);
            Assert.AreEqual(Vector2.zero, blocker.anchorMin);
            Assert.AreEqual(Vector2.one, blocker.anchorMax);
            Assert.AreEqual(Vector2.zero, blocker.offsetMin);
            Assert.AreEqual(Vector2.zero, blocker.offsetMax);
            Assert.AreEqual(Vector3.one * 3f, dialogSurface.localScale);
        }

        [Test]
        public void AuthoredPrefab_ExitConfirmation_RendersAboveCockpitLights()
        {
            Transform viewport = _prefabRoot.transform.Find("UI/Canvas/Viewport");
            Transform lights = viewport.Find("CockpitLights");
            Transform dialog = GetField<ConfirmationDialogView>("exitConfirmationDialog").transform;

            Assert.AreSame(viewport, dialog.parent);
            Assert.Greater(dialog.GetSiblingIndex(), lights.GetSiblingIndex());
        }

        [Test]
        public void AuthoredPrefab_CockpitBackdropAndControls_ShareFullCanvas()
        {
            Transform canvas = _prefabRoot.transform.Find("UI/Canvas");
            Transform viewport = canvas.Find("Viewport");
            Assert.IsNull(canvas.Find("DesignSurface"));
            Assert.IsNotNull(viewport);
            Assert.AreEqual(
                AspectRatioFitter.AspectMode.FitInParent,
                viewport.GetComponent<AspectRatioFitter>().aspectMode
            );
            Assert.IsNotNull(viewport.Find("SpaceBackdrop/Starfield"));
            Assert.IsNotNull(viewport.Find("SpaceBackdrop/Planet"));
            Assert.IsNotNull(viewport.Find("Cockpit"));
            Assert.AreSame(viewport, viewport.Find("MainMenuControls").parent);
            Assert.AreEqual(7, _prefabRoot.GetComponentsInChildren<AutoRotate>(true).Length);
        }

        [Test]
        public void ApplyImages_DefaultStarfield_FitsViewportAndUsesBilinearFiltering()
        {
            using ContentAssets assets = new(TestContent.Pack.FileResolver);
            Transform viewport = _prefabRoot.transform.Find("UI/Canvas/Viewport");
            ContentBindings.Apply(viewport.gameObject, assets);
            viewport.GetComponent<MainMenuArtwork>().ApplyImages(assets);

            RawImage sky = viewport.Find("SpaceBackdrop/Starfield").GetComponent<RawImage>();
            Assert.AreEqual(FilterMode.Bilinear, sky.texture.filterMode);
            Assert.AreEqual(
                sky.texture.width * MainMenuLayout.ReferenceHeight,
                sky.texture.height * MainMenuLayout.ReferenceWidth
            );
        }

        [Test]
        public void AuthoredPrefab_ModelTurntables_UsePresentationSpeeds()
        {
            float[] speeds = _prefabRoot
                .GetComponentsInChildren<AutoRotate>(true)
                .Select(spinner => Mathf.Abs(spinner.DegreesPerSecond))
                .OrderBy(speed => speed)
                .ToArray();

            CollectionAssert.AreEqual(new[] { 120f, 120f, 180f, 180f, 180f, 240f, 240f }, speeds);
        }

        [Test]
        public void ResetNewGameSettingsPresentation_RotatedHolocron_RestoresAuthoredAngle()
        {
            AutoRotate spinner = GetField<AutoRotate>("newGameSettingsSpinner");
            UIComponentTestHelper.InvokeLifecycle(spinner, "Awake");
            Quaternion authoredRotation = spinner.transform.localRotation;
            spinner.transform.Rotate(Vector3.up, 90f, Space.Self);

            _view.ResetNewGameSettingsPresentation();

            Assert.AreEqual(authoredRotation, spinner.transform.localRotation);
        }

        [Test]
        public void AuthoredPrefab_RuntimeBehaviours_AreEnabled()
        {
            Assert.IsTrue(_prefabRoot.GetComponentInChildren<MainMenuController>(true).enabled);
            Assert.IsTrue(_prefabRoot.GetComponentInChildren<MainMenuView>(true).enabled);
            Assert.IsTrue(_prefabRoot.GetComponentInChildren<AppBootstrap>(true).enabled);

            AudioManager audioManager = _prefabRoot.GetComponentInChildren<AudioManager>(true);
            Assert.IsTrue(audioManager.enabled);
            Assert.IsTrue(audioManager.GetComponents<AudioSource>().All(source => source.enabled));
        }

        [Test]
        public void AuthoredPrefab_PlanetRig_UsesAuthoredPlanetarySystem()
        {
            Transform pivot = _prefabRoot.transform.Find("PlanetRig/Pivot");
            Transform primaryPlanet = pivot.Find("Pelagos");
            Camera camera = _prefabRoot.transform.Find("PlanetRig/Camera").GetComponent<Camera>();
            Transform flare = camera.transform.Find("Stellar Flare");
            RawImage planet = _prefabRoot
                .transform.Find("UI/Canvas/Viewport/SpaceBackdrop/Planet")
                .GetComponent<RawImage>();

            Assert.IsNotNull(primaryPlanet);
            Assert.AreEqual(Vector2.zero, planet.rectTransform.anchorMin);
            Assert.AreEqual(Vector2.one, planet.rectTransform.anchorMax);
            Assert.AreEqual(Vector2.zero, planet.rectTransform.sizeDelta);
            Assert.AreEqual(Vector3.one * 2f, primaryPlanet.localScale);
            Material primarySurface = primaryPlanet.GetComponent<Renderer>().sharedMaterial;
            Assert.AreEqual(
                "Assets/Art/MainMenu/Planet/Materials/Pelagos.mat",
                AssetDatabase.GetAssetPath(primarySurface)
            );
            Assert.AreEqual("Rebellion/Main Menu/Pelagos", primarySurface.shader.name);
            Assert.IsNotNull(primarySurface.GetTexture("_Ground"));
            Assert.IsNotNull(primarySurface.GetTexture("_Weather"));
            Assert.IsNotNull(primarySurface.GetTexture("_Relief"));
            Assert.IsNotNull(primarySurface.GetTexture("_Cities"));
            Assert.AreNotEqual(0f, primarySurface.GetFloat("_RotationSpeed"));
            Assert.AreNotEqual(0f, primarySurface.GetFloat("_CloudDrift"));
            Assert.Greater(primaryPlanet.GetComponent<MeshFilter>().sharedMesh.vertexCount, 1000);
            Assert.IsFalse(primaryPlanet.Find("Atmosphere").GetComponent<Renderer>().enabled);

            Assert.IsNull(pivot.Find("Thunderstorm Moon"));

            Assert.IsNotNull(flare);
            Assert.IsNotNull(flare.GetComponent<MeshFilter>().sharedMesh);
            Assert.IsNotNull(flare.GetComponent<MeshRenderer>().sharedMaterial);

            Light sun = pivot.Find("Planet Sun").GetComponent<Light>();
            Assert.AreEqual(LightType.Directional, sun.type);
            Assert.AreEqual(1f, sun.intensity);
            Assert.AreEqual(1 << 31, sun.cullingMask);

            Assert.AreSame(camera.targetTexture, planet.texture);
            Assert.AreEqual(MainMenuLayout.ReferenceWidth, camera.targetTexture.width);
            Assert.AreEqual(MainMenuLayout.ReferenceHeight, camera.targetTexture.height);
            Assert.IsTrue(camera.allowHDR);
            Assert.IsNotNull(camera.GetComponent<UniversalAdditionalCameraData>());
            Assert.IsNotNull(planet.material);
            Assert.AreEqual("Custom/PremultipliedTexture", planet.material.shader.name);
        }

        [Test]
        public void AuthoredPrefab_OrbitalHorizon_SpansBothWindowsWithSkyAbove()
        {
            Transform rig = _prefabRoot.transform.Find("PlanetRig");
            Camera camera = rig.Find("Camera").GetComponent<Camera>();
            Transform planet = rig.Find("Pivot/Pelagos");
            float radius = planet.lossyScale.x * 0.5f;

            bool SeesSurface(float x, float y)
            {
                Ray ray = camera.ViewportPointToRay(new Vector3(x, y, 0f));
                Vector3 toCenter = planet.position - ray.origin;
                return Vector3.Dot(toCenter, ray.direction) > 0f
                    && Vector3.Cross(toCenter, ray.direction).magnitude < radius;
            }

            Assert.IsFalse(camera.orthographic);
            Assert.AreEqual(
                1.3f * radius,
                Vector3.Distance(planet.position, camera.transform.position),
                0.002f
            );
            Assert.IsTrue(SeesSurface(0.05f, 0.35f));
            Assert.IsTrue(SeesSurface(0.95f, 0.35f));
            Assert.IsTrue(SeesSurface(0.5f, 0.65f));
            Assert.IsFalse(SeesSurface(0.5f, 0.75f));
        }

        [Test]
        public void AuthoredPrefab_TemporalJitter_ProjectsSubpixelOffsetsAccurately()
        {
            Transform rig = _prefabRoot.transform.Find("PlanetRig");
            Camera camera = rig.Find("Camera").GetComponent<Camera>();
            Transform planet = rig.Find("Pivot/Pelagos");
            float halfWidth = camera.targetTexture.width * 0.5f;
            float halfHeight = camera.targetTexture.height * 0.5f;

            // Apply the jitter before the view and model matrices, as in the shader's MVP.
            Vector2 ProjectCenter(Vector2 offset)
            {
                Vector3 shift = new Vector3(offset.x / halfWidth, offset.y / halfHeight, 0f);
                Matrix4x4 mvp =
                    Matrix4x4.Translate(shift)
                    * camera.projectionMatrix
                    * camera.worldToCameraMatrix
                    * planet.localToWorldMatrix;
                Vector3 center = mvp.MultiplyPoint(Vector3.zero);
                return new Vector2(center.x * halfWidth, center.y * halfHeight);
            }

            Vector2 jitter = new Vector2(0.25f, -0.33f);
            Vector2 projected = ProjectCenter(jitter) - ProjectCenter(Vector2.zero);
            Assert.That(Vector2.Distance(projected, jitter), Is.LessThan(0.05f));
        }

        [Test]
        public void AuthoredPrefab_PlanetDependencies_UseMainMenuModelPackage()
        {
            string[] dependencies = AssetDatabase.GetDependencies(
                "Assets/Prefabs/UI/MainMenu/MainMenuRoot.prefab",
                true
            );

            Assert.IsTrue(
                dependencies.Any(path =>
                    path.StartsWith("Assets/Art/MainMenu/Planet/", StringComparison.Ordinal)
                )
            );
            Assert.IsFalse(
                dependencies.Any(path =>
                    path.StartsWith("Assets/FORGE3D/", StringComparison.Ordinal)
                )
            );
        }

        [Test]
        public void RenderOptionsOverlay_Default_ChangesAuthoredOverlayVisibility()
        {
            GameObject overlay = GetField<GameObject>("optionsOverlay");

            _view.RenderOptionsOverlay(true);
            Assert.IsTrue(overlay.activeSelf);

            _view.RenderOptionsOverlay(false);
            Assert.IsFalse(overlay.activeSelf);
        }

        [Test]
        public void RenderDifficulty_Value_SelectsMappedToggleWithoutRequest()
        {
            Array bindings = GetBindings("difficultyBindings");
            SetAllToggles(bindings, false);
            object selectedBinding = bindings.GetValue(1);
            GameDifficulty expected = GetBindingValue<GameDifficulty>(selectedBinding, "Value");
            int requestCount = 0;
            _view.DifficultySelected += _ => requestCount++;

            _view.RenderDifficulty(expected);

            Assert.IsTrue(GetBindingValue<Toggle>(selectedBinding, "Toggle").isOn);
            Assert.AreEqual(
                1,
                bindings
                    .Cast<object>()
                    .Count(binding => GetBindingValue<Toggle>(binding, "Toggle").isOn)
            );
            Assert.AreEqual(0, requestCount);
        }

        [Test]
        public void RenderGalaxySize_Value_SelectsMappedToggleWithoutRequest()
        {
            Array bindings = GetBindings("galaxySizeBindings");
            SetAllToggles(bindings, false);
            object selectedBinding = bindings.GetValue(2);
            GameSize expected = GetBindingValue<GameSize>(selectedBinding, "Value");
            int requestCount = 0;
            _view.GalaxySizeSelected += _ => requestCount++;

            _view.RenderGalaxySize(expected);

            Assert.IsTrue(GetBindingValue<Toggle>(selectedBinding, "Toggle").isOn);
            Assert.AreEqual(
                1,
                bindings
                    .Cast<object>()
                    .Count(binding => GetBindingValue<Toggle>(binding, "Toggle").isOn)
            );
            Assert.AreEqual(0, requestCount);
        }

        [Test]
        public void CommandButtons_Click_RaiseMatchingSemanticRequests()
        {
            int loadCount = 0;
            int exitCount = 0;
            int creditsCount = 0;
            int victoryCount = 0;
            _view.SaveLoadMenuRequested += () => loadCount++;
            _view.ExitRequested += () => exitCount++;
            _view.CreditsRequested += () => creditsCount++;
            _view.VictoryConditionToggleRequested += () => victoryCount++;

            GetField<Button>("loadGameButton").onClick.Invoke();
            GetField<Button>("exitButton").onClick.Invoke();
            GetField<Button>("creditsButton").onClick.Invoke();
            GetField<Button>("victoryConditionButton").onClick.Invoke();

            Assert.AreEqual(1, loadCount);
            Assert.AreEqual(0, exitCount);
            ConfirmationDialogView confirmation = GetField<ConfirmationDialogView>(
                "exitConfirmationDialog"
            );
            Assert.IsTrue(confirmation.gameObject.activeSelf);
            confirmation
                .GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ConfirmButtonImage")
                .onClick.Invoke();
            Assert.AreEqual(1, exitCount);
            Assert.AreEqual(1, creditsCount);
            Assert.AreEqual(1, victoryCount);
        }

        [Test]
        public void GalaxySizeToggle_Selected_RaisesMappedGalaxySize()
        {
            Array bindings = GetBindings("galaxySizeBindings");
            SetAllToggles(bindings, false);
            object selectedBinding = bindings.GetValue(1);
            Toggle toggle = GetBindingValue<Toggle>(selectedBinding, "Toggle");
            GameSize expected = GetBindingValue<GameSize>(selectedBinding, "Value");
            GameSize? selected = null;
            _view.GalaxySizeSelected += value => selected = value;

            toggle.isOn = true;

            Assert.AreEqual(expected, selected);
        }

        [Test]
        public void DifficultyToggle_Selected_RaisesMappedDifficulty()
        {
            Array bindings = GetBindings("difficultyBindings");
            SetAllToggles(bindings, false);
            object selectedBinding = bindings.GetValue(2);
            Toggle toggle = GetBindingValue<Toggle>(selectedBinding, "Toggle");
            GameDifficulty expected = GetBindingValue<GameDifficulty>(selectedBinding, "Value");
            GameDifficulty? selected = null;
            _view.DifficultySelected += value => selected = value;

            toggle.isOn = true;

            Assert.AreEqual(expected, selected);
        }

        [TestCase("FNEMP1")]
        [TestCase("FNALL1")]
        public void FactionLaunchButtons_ReleaseWithoutClick_DoesNotPlaySelectionCue(string id)
        {
            int cueCount = 0;
            _view.AudioCueRequested += _ => cueCount++;

            ExecuteEvents.Execute(
                _view.GetFactionButton(id).gameObject,
                new PointerEventData(EventSystem.current),
                ExecuteEvents.pointerUpHandler
            );

            Assert.AreEqual(0, cueCount);
        }

        [Test]
        public void FactionLaunchButtons_Click_RaiseConfiguredFactionIDs()
        {
            Array bindings = GetBindings("factionLaunchBindings");
            string firstRequestedId = null;
            string secondRequestedId = null;
            int requestIndex = 0;
            _view.StartGameRequested += factionId =>
            {
                if (requestIndex++ == 0)
                    firstRequestedId = factionId;
                else
                    secondRequestedId = factionId;
            };

            GetBindingValue<Button>(bindings.GetValue(0), "Button").onClick.Invoke();
            GetBindingValue<Button>(bindings.GetValue(1), "Button").onClick.Invoke();

            Assert.AreEqual(
                GetBindingValue<string>(bindings.GetValue(0), "FactionId"),
                firstRequestedId
            );
            Assert.AreEqual(
                GetBindingValue<string>(bindings.GetValue(1), "FactionId"),
                secondRequestedId
            );
        }

        [Test]
        public void RenderFactions_CustomMedallionModel_ReplacesOnlyConfiguredModel()
        {
            Array bindings = GetBindings("factionLaunchBindings");
            ContentModelBinding firstModel = GetBindingValue<ContentModelBinding>(
                bindings.GetValue(0),
                "MedallionModel"
            );
            ContentModelBinding secondModel = GetBindingValue<ContentModelBinding>(
                bindings.GetValue(1),
                "MedallionModel"
            );
            string secondAuthoredAddress = secondModel.Address;
            FactionThemeLibrary themes = new FactionThemeLibrary(
                new FactionThemes
                {
                    new FactionTheme { FactionInstanceID = "DEFAULT" },
                    new FactionTheme
                    {
                        FactionInstanceID = "CUSTOM1",
                        MainMenuMedallionModelPath = "Pack/Models/custom-medallion",
                    },
                    new FactionTheme { FactionInstanceID = "CUSTOM2" },
                }
            );

            _view.RenderFactions(new[] { "CUSTOM1", "CUSTOM2" }, themes);

            Assert.AreEqual("Pack/Models/custom-medallion", firstModel.Address);
            Assert.AreEqual(secondAuthoredAddress, secondModel.Address);
            Assert.AreEqual("CUSTOM1", GetBindingValue<string>(bindings.GetValue(0), "FactionId"));
            Assert.AreEqual("CUSTOM2", GetBindingValue<string>(bindings.GetValue(1), "FactionId"));
        }

        [Test]
        public void GetFactionButton_FactionRemovedFromScenario_IgnoresHiddenSlot()
        {
            FactionThemeLibrary themes = new(
                new FactionThemes
                {
                    new FactionTheme { FactionInstanceID = "DEFAULT" },
                    new FactionTheme { FactionInstanceID = "FNEMP1" },
                    new FactionTheme { FactionInstanceID = "FNALL1" },
                }
            );
            _view.RenderFactions(new[] { "FNEMP1", "FNALL1" }, themes);
            Assert.IsNotNull(_view.GetFactionButton("FNALL1"));

            _view.RenderFactions(new[] { "FNEMP1" }, themes);

            Assert.IsNull(_view.GetFactionButton("FNALL1"));
        }

        [Test]
        public void GetFactionButton_FactionFromAnotherPack_ReturnsNull()
        {
            Assert.IsNull(_view.GetFactionButton("OTHER"));
        }

        [Test]
        public void RenderFactions_AuthoredSlotOffset_MovesTheButtonAndItsMedallion()
        {
            Array bindings = GetBindings("factionLaunchBindings");
            RectTransform left = (RectTransform)
                GetBindingValue<Button>(bindings.GetValue(0), "Button").transform;
            RectTransform right = (RectTransform)
                GetBindingValue<Button>(bindings.GetValue(1), "Button").transform;
            Vector2 leftMinimum = left.anchorMin;
            Vector2 leftMaximum = left.anchorMax;
            Vector2 rightMinimum = right.anchorMin;
            FactionThemeLibrary themes = new(
                new FactionThemes
                {
                    new FactionTheme { FactionInstanceID = "DEFAULT" },
                    new FactionTheme { FactionInstanceID = "FNEMP1" },
                    new FactionTheme { FactionInstanceID = "FNALL1" },
                }
            );
            MainMenuLayout layout = new() { LeftLaunchX = 256, LeftLaunchY = 144 };

            _view.RenderFactions(new[] { "FNEMP1", "FNALL1" }, themes, layout);
            _view.RenderFactions(new[] { "FNEMP1", "FNALL1" }, themes, layout);

            Assert.AreEqual(leftMinimum + new Vector2(0.1f, -0.1f), left.anchorMin);
            Assert.AreEqual(leftMaximum + new Vector2(0.1f, -0.1f), left.anchorMax);
            Assert.AreEqual(rightMinimum, right.anchorMin);
        }

        [Test]
        public void AudioCue_ConfiguredPointerEvent_RaisesConfiguredResourcePath()
        {
            object binding = GetBindings("audioCueBindings").GetValue(0);
            EventTrigger trigger = GetBindingValue<EventTrigger>(binding, "Trigger");
            EventTriggerType eventType = GetBindingValue<EventTriggerType>(binding, "EventType");
            string expectedPath = GetBindingValue<string>(binding, "ResourcePath");
            string requestedPath = null;
            _view.AudioCueRequested += path => requestedPath = path;

            InvokeTrigger(trigger, eventType);

            Assert.AreEqual(expectedPath, requestedPath);
        }

        [Test]
        public void AudioCue_LoadGameButton_HasNoGenericPointerBinding()
        {
            EventTrigger loadTrigger = GetField<Button>("loadGameButton")
                .GetComponent<EventTrigger>();
            Array bindings = GetBindings("audioCueBindings");

            bool hasLoadBinding = bindings
                .Cast<object>()
                .Any(binding =>
                    ReferenceEquals(loadTrigger, GetBindingValue<EventTrigger>(binding, "Trigger"))
                );

            Assert.IsFalse(hasLoadBinding);
        }

        [Test]
        public void NewGameSettingsButton_PointerUp_RaisesSelectionCue()
        {
            EventTrigger trigger = _prefabRoot
                .transform.Find("UI/Canvas/Viewport/MainMenuControls/NewGameSettingsButton")
                .GetComponent<EventTrigger>();
            string cue = null;
            _view.AudioCueRequested += path => cue = path;

            InvokeTrigger(trigger, EventTriggerType.PointerUp);

            Assert.AreEqual("Application/MainMenu/Audio/select", cue);
        }

        [TestCase(EventTriggerType.PointerUp)]
        [TestCase(EventTriggerType.PointerExit)]
        public void ExitLever_PointerReleasedOrLeaves_RestoresRestingPose(EventTriggerType release)
        {
            _view.InitializeContent(TestContent.Assets);
            EventTrigger trigger = GetField<Button>("exitButton").GetComponent<EventTrigger>();
            Transform hinge = _prefabRoot.transform.Find("LeverRig/Exit/Handle");
            Quaternion rest = hinge.localRotation;
            PointerEventData pointer = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
            };

            trigger.OnPointerDown(pointer);
            Assert.That(
                Quaternion.Angle(Quaternion.Euler(-79f, 0f, 0f), hinge.localRotation),
                Is.LessThan(0.1f)
            );
            if (release == EventTriggerType.PointerExit)
                trigger.OnPointerExit(pointer);
            else
                trigger.OnPointerUp(pointer);

            Assert.That(Quaternion.Angle(rest, hinge.localRotation), Is.Zero);
        }

        [Test]
        public void GalaxySizeLever_RepeatedClicks_ReversesAtBothEnds()
        {
            _view.RenderGalaxySize(GameSize.Large);
            Button lever = GetField<MainMenuLever>("galaxyLever").GetComponent<Button>();
            var sizes = new System.Collections.Generic.List<GameSize>();
            _view.GalaxySizeSelected += sizes.Add;

            for (int click = 0; click < 4; click++)
                lever.onClick.Invoke();

            CollectionAssert.AreEqual(
                new[] { GameSize.Medium, GameSize.Small, GameSize.Medium, GameSize.Large },
                sizes
            );
        }

        [TestCase(GameSize.Small, GameSize.Large)]
        [TestCase(GameSize.Large, GameSize.Small)]
        public void GalaxySizeLever_MiddleSelectedDirectly_ContinuesTowardOtherEnd(
            GameSize start,
            GameSize expected
        )
        {
            _view.RenderGalaxySize(start);
            Transform hinge = _prefabRoot.transform.Find("LeverRig/Galaxy/Handle");
            Toggle middle = _prefabRoot
                .GetComponentsInChildren<Toggle>(true)
                .Single(toggle => toggle.name == "MediumGalaxyToggle");
            middle.isOn = true;
            Assert.That(Quaternion.Angle(Quaternion.identity, hinge.localRotation), Is.Zero);
            GameSize? selected = null;
            _view.GalaxySizeSelected += size => selected = size;

            GetField<MainMenuLever>("galaxyLever").GetComponent<Button>().onClick.Invoke();

            Assert.AreEqual(expected, selected);
        }

        [Test]
        public void AuthoredPrefab_CockpitLights_SweepUpwardAtDifferentPhases()
        {
            Transform lights = _prefabRoot.transform.Find("UI/Canvas/Viewport/CockpitLights");
            AnimationClip track = lights
                .GetComponent<Animator>()
                .runtimeAnimatorController.animationClips.Single();
            RawImage[] strips = lights
                .GetComponentsInChildren<RawImage>()
                .Where(image => image.name.EndsWith(" strip", StringComparison.Ordinal))
                .ToArray();

            Assert.IsTrue(track.isLooping);
            Assert.AreEqual(4, strips.Length);
            track.SampleAnimation(lights.gameObject, 0f);
            float[] phases = strips.Select(strip => strip.uvRect.y).ToArray();
            Assert.AreEqual(strips.Length, phases.Distinct().Count());
            track.SampleAnimation(lights.gameObject, 1f);
            for (int i = 0; i < strips.Length; i++)
            {
                Assert.AreEqual(TextureWrapMode.Repeat, strips[i].texture.wrapModeV);
                Assert.Less(strips[i].uvRect.y, phases[i], strips[i].name);
            }
        }

        [Test]
        public void AuthoredPrefab_OverheadColorStrips_StayLit()
        {
            Transform lights = _prefabRoot.transform.Find("UI/Canvas/Viewport/CockpitLights");
            AnimationClip track = lights
                .GetComponent<Animator>()
                .runtimeAnimatorController.animationClips.Single();
            var bindings = AnimationUtility.GetCurveBindings(track);
            for (int i = 1; i <= 4; i++)
            {
                foreach (string color in new[] { "green", "blue", "red" })
                {
                    string name = $"Overhead {i} {color} lens 1";
                    RawImage lens = lights.Find(name).GetComponent<RawImage>();
                    Assert.IsTrue(lens.enabled, name);
                    Assert.Greater(lens.color.a, 0f, name);
                    Assert.IsFalse(bindings.Any(binding => binding.path == name), name);
                }
            }
        }

        [Test]
        public void AuthoredPrefab_ButtonLights_FadeOnAndOff()
        {
            Transform lights = _prefabRoot.transform.Find("UI/Canvas/Viewport/CockpitLights");
            AnimationClip track = lights
                .GetComponent<Animator>()
                .runtimeAnimatorController.animationClips.Single();
            CanvasGroup[] lamps = lights.GetComponentsInChildren<CanvasGroup>();
            Assert.IsNotEmpty(lamps);
            foreach (CanvasGroup lamp in lamps)
            {
                string path = AnimationUtility.CalculateTransformPath(lamp.transform, lights);
                AnimationCurve curve = AnimationUtility.GetEditorCurve(
                    track,
                    EditorCurveBinding.FloatCurve(path, typeof(CanvasGroup), "m_Alpha")
                );
                Assert.IsNotNull(curve, lamp.name);
                Keyframe[] keys = curve.keys;
                Assert.That(keys.Min(key => key.value), Is.Zero.Within(0.001f), lamp.name);
                Assert.That(keys.Max(key => key.value), Is.GreaterThan(0f), lamp.name);
                for (int i = 1; i < keys.Length; i++)
                    if (keys[i].value != keys[i - 1].value)
                        Assert.GreaterOrEqual(keys[i].time - keys[i - 1].time, 1f, lamp.name);
            }
        }

        [Test]
        public void AuthoredPrefab_ScreenReflections_DontBlockInput()
        {
            Transform viewport = _prefabRoot.transform.Find("UI/Canvas/Viewport");
            Transform lights = viewport.Find("CockpitLights");
            Assert.Greater(
                lights.GetSiblingIndex(),
                viewport.Find("MainMenuControls").GetSiblingIndex()
            );
            Assert.AreEqual(19, lights.Find("ScreenGlass").childCount);
            Assert.IsFalse(
                lights.GetComponentsInChildren<Graphic>().Any(image => image.raycastTarget)
            );
        }

        [Test]
        public void AuthoredPrefab_GalaxyDrawOrder_KeepsPackOverridesBetweenMonitors()
        {
            var controls = _prefabRoot.GetComponentInChildren<MainMenuArtwork>(true).Controls;
            var small = controls.Single(control => control.ID == "SmallGalaxyToggle");
            var medium = controls.Single(control => control.ID == "MediumGalaxyToggle");

            InterfaceLayerBinding.Apply(
                _prefabRoot,
                new[]
                {
                    new InterfaceLayer
                    {
                        ID = "MainMenu/MainMenuControls/GalaxySizeGroup/SmallGalaxyToggle",
                        Order = 4,
                    },
                }
            );

            Assert.Greater(
                small.Target.GetSiblingIndex(),
                small.Selection.transform.GetSiblingIndex()
            );
            Assert.Less(small.Target.GetSiblingIndex(), medium.Target.GetSiblingIndex());
        }

        [Test]
        public void Move_ResizedCockpit_KeepsLightingAligned()
        {
            MainMenuArtwork artwork = _prefabRoot.GetComponentInChildren<MainMenuArtwork>(true);
            MainMenuArtwork.Control cockpit = artwork.Controls.Single(item => item.ID == "Cockpit");
            RectTransform lights = (RectTransform)artwork.transform.Find("CockpitLights");

            cockpit.Move(new Vector2(37f, -23f));
            cockpit.Resize(1280f, 720f);

            Assert.AreEqual(cockpit.Target.anchoredPosition, lights.anchoredPosition);
            Assert.AreEqual(cockpit.Target.rect.size, lights.rect.size);
        }

        [Test]
        public void Prepare_ReplacedCockpit_HidesPanelSpecificLightsAndSelector()
        {
            MainMenuArtwork artwork = _prefabRoot.GetComponentInChildren<MainMenuArtwork>(true);
            MainMenuLayout layout = new()
            {
                Controls = new()
                {
                    new MainMenuControlLayout { ID = "Cockpit", ImagePath = "Pack/Deck" },
                },
            };

            artwork.Prepare(layout);

            Assert.IsFalse(artwork.transform.Find("CockpitLights").gameObject.activeSelf);
            Assert.IsFalse(GetField<MainMenuLever>("galaxyLever").gameObject.activeSelf);
        }

        [Test]
        public void AuthoredPrefab_ExitLever_HasNoNumberedFrameBinding()
        {
            Button exitButton = GetField<Button>("exitButton");

            Assert.IsNull(exitButton.GetComponent<ContentSpriteBinding>());
        }

        [Test]
        public void ExitLever_PointerDown_RaisesExitAudioCue()
        {
            string requestedPath = null;
            _view.AudioCueRequested += path => requestedPath = path;

            InvokeTrigger(
                GetField<Button>("exitButton").GetComponent<EventTrigger>(),
                EventTriggerType.PointerDown
            );

            Assert.AreEqual("Application/MainMenu/Audio/faction-select", requestedPath);
        }

        [Test]
        public void ExitLever_PointerUp_DoesNotRaiseAudioCue()
        {
            int cueCount = 0;
            _view.AudioCueRequested += _ => cueCount++;

            InvokeTrigger(
                GetField<Button>("exitButton").GetComponent<EventTrigger>(),
                EventTriggerType.PointerUp
            );

            Assert.AreEqual(0, cueCount);
        }

        [Test]
        public void InitializeContent_DefaultExit_DoesNotLoadReplacementImages()
        {
            RecordingContentAssetSource assets = new(TestContent.Assets);
            _view.InitializeContent(assets, new MainMenuLayout());

            CollectionAssert.DoesNotContain(
                assets.RequestedTextures,
                "Application/MainMenu/UI/ui_mainmenu_exit_animation"
            );
            CollectionAssert.DoesNotContain(
                assets.RequestedSprites,
                "Application/MainMenu/UI/ui_mainmenu_exit_pressed"
            );
            Assert.IsTrue(
                GetField<Button>("exitButton").transform.Find("ExitPlate").gameObject.activeSelf
            );
        }

        [Test]
        public void InitializeContent_PressedOnlyExit_RetainsAnimatedRestingImage()
        {
            RecordingContentAssetSource assets = new(TestContent.Assets);
            MainMenuLayout layout = new()
            {
                Controls = new()
                {
                    new MainMenuControlLayout
                    {
                        ID = "ExitButton",
                        PressedImagePath = "Pack/MainMenu/custom-exit-pressed",
                    },
                },
            };
            _view.InitializeContent(assets, layout);

            Assert.IsTrue(
                GetField<Button>("exitButton").GetComponent<UISpriteAnimation>().IsAnimated
            );
            Assert.Contains("Pack/MainMenu/custom-exit-pressed", assets.RequestedSprites);
        }

        [Test]
        public void InitializeContent_ExitOverrideUsesAnimationImage_LoadsPackAnimation()
        {
            RecordingContentAssetSource contentAssets = new(TestContent.Assets);
            MainMenuLayout layout = new()
            {
                Controls = new()
                {
                    new MainMenuControlLayout
                    {
                        ID = "ExitButton",
                        AnimationImagePath = "Pack/Animations/Exit",
                    },
                },
            };

            _view.InitializeContent(contentAssets, layout);

            Assert.IsTrue(
                GetField<Button>("exitButton").GetComponent<UISpriteAnimation>().IsAnimated
            );
            Assert.Contains("Pack/Animations/Exit", contentAssets.RequestedTextures);
            Assert.IsFalse(
                GetField<Button>("exitButton").transform.Find("ExitPlate").gameObject.activeSelf
            );
        }

        [Test]
        public void InitializeContent_ExitOverrideUsesCustomImage_DisablesAuthoredAnimation()
        {
            MainMenuLayout layout = new()
            {
                Controls = new()
                {
                    new MainMenuControlLayout
                    {
                        ID = "ExitButton",
                        ImagePath = "Pack/MainMenu/custom-exit",
                    },
                },
            };

            _view.InitializeContent(TestContent.Assets, layout);

            Assert.IsFalse(
                GetField<Button>("exitButton").GetComponent<UISpriteAnimation>().IsAnimated
            );
        }

        [Test]
        public void InitializeContent_ExitOverrideUsesPressedImage_SwapsAndRestoresStaticImage()
        {
            RecordingContentAssetSource contentAssets = new(TestContent.Assets);
            MainMenuLayout layout = new()
            {
                Controls = new()
                {
                    new MainMenuControlLayout
                    {
                        ID = "ExitButton",
                        ImagePath = "Pack/MainMenu/custom-exit",
                        PressedImagePath = "Pack/MainMenu/custom-exit-pressed",
                    },
                },
            };
            _view.InitializeContent(contentAssets, layout);
            Image image = GetField<Button>("exitButton").targetGraphic as Image;
            Sprite released = image.sprite;
            UISpriteAnimation animation = image.GetComponent<UISpriteAnimation>();
            PointerEventData pointer = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
            };

            animation.OnPointerDown(pointer);
            Assert.AreSame(contentAssets.CustomSprite, image.sprite);

            animation.OnPointerUp(pointer);
            Assert.AreSame(released, image.sprite);
        }

        [Test]
        public void InitializeContent_ExitOverrideDefinesStaticAndAnimation_RejectsAmbiguousArtwork()
        {
            MainMenuLayout layout = new()
            {
                Controls = new()
                {
                    new MainMenuControlLayout
                    {
                        ID = "ExitButton",
                        ImagePath = "Pack/MainMenu/custom-exit",
                        AnimationImagePath = "Pack/Animations/Exit",
                    },
                },
            };

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                _view.InitializeContent(TestContent.Assets, layout)
            );

            StringAssert.Contains("both a static image and an animation image", exception.Message);
        }

        [Test]
        public void GetAudioCuePaths_AuthoredBindings_ReturnsDistinctConfiguredPaths()
        {
            CollectionAssert.AreEquivalent(
                new[]
                {
                    "Application/MainMenu/Audio/select",
                    "Application/MainMenu/Audio/galaxysize-select",
                    "Application/MainMenu/Audio/faction-select",
                    "Application/MainMenu/Audio/multiplayer-select",
                },
                _view.GetAudioCuePaths()
            );
        }

        [Test]
        public void OnEnable_AlreadyBound_DoesNotDuplicateListeners()
        {
            int loadCount = 0;
            _view.SaveLoadMenuRequested += () => loadCount++;

            UIComponentTestHelper.InvokeLifecycle(_view, "OnEnable");
            GetField<Button>("loadGameButton").onClick.Invoke();

            Assert.AreEqual(1, loadCount);
        }

        [Test]
        public void OnDisable_BoundView_UnbindsControls()
        {
            int loadCount = 0;
            int cueCount = 0;
            _view.SaveLoadMenuRequested += () => loadCount++;
            _view.AudioCueRequested += _ => cueCount++;

            UIComponentTestHelper.InvokeLifecycle(_view, "OnDisable");
            GetField<Button>("loadGameButton").onClick.Invoke();
            InvokeTrigger(
                GetBindingValue<EventTrigger>(
                    GetBindings("audioCueBindings").GetValue(0),
                    "Trigger"
                ),
                GetBindingValue<EventTriggerType>(
                    GetBindings("audioCueBindings").GetValue(0),
                    "EventType"
                )
            );

            Assert.AreEqual(0, loadCount);
            Assert.AreEqual(0, cueCount);
        }

        /// <summary>
        /// Gets bindings.
        /// </summary>
        /// <param name="fieldName">The field name.</param>
        /// <returns>The requested bindings.</returns>
        private Array GetBindings(string fieldName)
        {
            return GetField<Array>(fieldName);
        }

        /// <summary>
        /// Gets field.
        /// </summary>
        /// <param name="fieldName">The field name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested field.</returns>
        private T GetField<T>(string fieldName)
        {
            return (T)
                typeof(MainMenuView)
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(_view);
        }

        /// <summary>
        /// Gets binding value.
        /// </summary>
        /// <param name="binding">The binding.</param>
        /// <param name="propertyName">The property name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested binding value.</returns>
        private static T GetBindingValue<T>(object binding, string propertyName)
        {
            return (T)binding.GetType().GetProperty(propertyName).GetValue(binding);
        }

        /// <summary>
        /// Sets all toggles.
        /// </summary>
        /// <param name="bindings">The bindings.</param>
        /// <param name="value">Whether value.</param>
        private static void SetAllToggles(Array bindings, bool value)
        {
            foreach (object binding in bindings)
                GetBindingValue<Toggle>(binding, "Toggle").SetIsOnWithoutNotify(value);
        }

        /// <summary>
        /// Executes invoke trigger.
        /// </summary>
        /// <param name="trigger">The trigger.</param>
        /// <param name="eventType">The event type.</param>
        private static void InvokeTrigger(EventTrigger trigger, EventTriggerType eventType)
        {
            foreach (EventTrigger.Entry entry in trigger.triggers)
            {
                if (entry != null && entry.eventID == eventType)
                    entry.callback.Invoke(new BaseEventData(null));
            }
        }

        private sealed class RecordingContentAssetSource : IContentAssetSource
        {
            private readonly IContentAssetSource source;

            public System.Collections.Generic.List<string> RequestedTextures { get; } = new();

            public System.Collections.Generic.List<string> RequestedSprites { get; } = new();

            public Sprite CustomSprite =>
                source.GetSprite("Application/MainMenu/UI/ui_mainmenu_exit_pressed");

            /// <summary>
            /// Wraps a content source and records requested sprite addresses.
            /// </summary>
            /// <param name="source">The content source supplying test assets.</param>
            public RecordingContentAssetSource(IContentAssetSource source)
            {
                this.source = source;
            }

            /// <summary>
            /// Delegates texture requests to the wrapped source.
            /// </summary>
            /// <param name="address">The requested texture address.</param>
            /// <returns>The resolved texture.</returns>
            public Texture2D GetTexture(string address)
            {
                RequestedTextures.Add(address);
                return address == "Pack/Animations/Exit"
                    ? source.GetTexture("Application/MainMenu/UI/ui_mainmenu_exit_animation")
                    : source.GetTexture(address);
            }

            /// <summary>
            /// Records and resolves a sprite request.
            /// </summary>
            /// <param name="address">The requested sprite address.</param>
            /// <returns>The resolved sprite.</returns>
            public Sprite GetSprite(string address)
            {
                RequestedSprites.Add(address);
                return address == "Pack/MainMenu/custom-exit-pressed"
                    ? CustomSprite
                    : source.GetSprite(address);
            }

            /// <summary>
            /// Records and resolves a bordered sprite request.
            /// </summary>
            /// <param name="address">The requested sprite address.</param>
            /// <param name="border">The requested sprite border.</param>
            /// <returns>The resolved sprite.</returns>
            public Sprite GetSprite(string address, Vector4 border)
            {
                RequestedSprites.Add(address);
                return source.GetSprite(address, border);
            }
        }
    }
}
