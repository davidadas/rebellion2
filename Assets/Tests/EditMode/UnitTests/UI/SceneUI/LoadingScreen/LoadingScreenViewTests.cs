using System.Collections;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.LoadingScreen
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class LoadingScreenViewTests
    {
        private LoadingScreenView _instance;

        /// <summary>
        /// Removes the instantiated loading view after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_instance != null)
                Object.DestroyImmediate(_instance.gameObject);
        }

        [Test]
        public void GeneratedPrefab_LoadedFromResources_ConfiguresLoadingPresentation()
        {
            LoadingScreenView prefab = Resources.Load<LoadingScreenView>("UI/LoadingScreen");

            Assert.IsNotNull(prefab);
            Canvas canvas = prefab.GetComponentInChildren<Canvas>();
            Assert.IsNotNull(canvas);
            Assert.AreEqual(RenderMode.ScreenSpaceOverlay, canvas.renderMode);
            Assert.AreEqual(short.MaxValue, canvas.sortingOrder);
            Assert.IsNotNull(
                prefab
                    .transform.Find("Canvas/Background/HyperspaceField")
                    .GetComponent<HyperspaceStarfieldGraphic>()
            );
            Assert.IsNotNull(
                prefab.transform.Find("Canvas/Background").GetComponent<CanvasGroup>()
            );
            Transform fadeOverlay = prefab.transform.Find("Canvas/FadeOverlay");
            Assert.IsNotNull(fadeOverlay.GetComponent<Image>());
            Assert.IsNotNull(fadeOverlay.GetComponent<CanvasGroup>());
            Transform shuttleViewport = prefab.transform.Find("Canvas/Background/ShuttleViewport");
            RawImage shuttleViewportImage = shuttleViewport.GetComponent<RawImage>();
            Assert.IsNotNull(shuttleViewportImage);
            Assert.IsFalse(shuttleViewportImage.raycastTarget);
            Transform commandShade = prefab.transform.Find("Canvas/Background/BottomCommandShade");
            Assert.Less(commandShade.GetSiblingIndex(), shuttleViewport.GetSiblingIndex());
            Assert.IsNull(prefab.transform.Find("Canvas/Background/LoadingHud"));
            Transform continueButton = prefab.transform.Find("Canvas/Background/ContinueButton");
            Assert.IsNotNull(continueButton);
            Assert.IsNotNull(continueButton.GetComponent<Button>());
            Assert.IsFalse(continueButton.gameObject.activeSelf);
            Assert.IsNotNull(prefab.transform.Find("ShuttleRig/ModelRoot"));
            AudioSource flightAudio = prefab.GetComponent<AudioSource>();
            Assert.IsNotNull(flightAudio);
            Assert.IsTrue(flightAudio.loop);
            Assert.IsFalse(flightAudio.playOnAwake);
            Assert.AreEqual(0f, flightAudio.spatialBlend);
            Assert.IsNotNull(
                prefab.transform.Find("ShuttleRig/CameraOrbit/Camera").GetComponent<Camera>()
            );
            Assert.IsNull(prefab.transform.Find("Canvas/Background/TransitLabel"));
            Assert.IsNull(prefab.transform.Find("Canvas/Background/DetailTextField"));
            Assert.IsNotNull(prefab.transform.Find("Canvas/Background/FailureDetailTextField"));

            Transform status = prefab.transform.Find("Canvas/Background/StatusTextField");
            Assert.IsNotNull(status);
            Assert.AreEqual("LOADING, PLEASE WAIT...", status.GetComponent<TextMeshProUGUI>().text);
        }

        [Test]
        public void GeneratedPrefab_ShuttleCamera_UsesCloseFlightFraming()
        {
            LoadingScreenView prefab = Resources.Load<LoadingScreenView>("UI/LoadingScreen");
            Camera camera = prefab
                .transform.Find("ShuttleRig/CameraOrbit/Camera")
                .GetComponent<Camera>();

            Assert.AreEqual(new Vector3(0f, 0.08f, -6.4f), camera.transform.localPosition);
            Assert.AreEqual(32f, camera.fieldOfView);
        }

        [Test]
        public void GeneratedPrefab_MainMenuPlanetsPresent_ExcludesThemFromShuttleCamera()
        {
            LoadingScreenView prefab = Resources.Load<LoadingScreenView>("UI/LoadingScreen");
            GameObject menu = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/MainMenu/MainMenuRoot.prefab"
            );
            Camera camera = prefab
                .transform.Find("ShuttleRig/CameraOrbit/Camera")
                .GetComponent<Camera>();

            foreach (
                Renderer renderer in menu
                    .transform.Find("PlanetRig")
                    .GetComponentsInChildren<Renderer>(true)
            )
                Assert.That(
                    camera.cullingMask & (1 << renderer.gameObject.layer),
                    Is.Zero,
                    renderer.name
                );
        }

        [Test]
        public void GeneratedPrefab_MainMenuLightingPresent_ExcludesLightsFromOtherPresentation()
        {
            LoadingScreenView prefab = Resources.Load<LoadingScreenView>("UI/LoadingScreen");
            GameObject menu = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/MainMenu/MainMenuRoot.prefab"
            );
            Camera shuttleCamera = prefab
                .transform.Find("ShuttleRig/CameraOrbit/Camera")
                .GetComponent<Camera>();
            Camera planetCamera = menu.transform.Find("PlanetRig/Camera").GetComponent<Camera>();

            foreach (Light light in menu.GetComponentsInChildren<Light>(true))
                if (light.type == LightType.Directional)
                    Assert.That(light.cullingMask & shuttleCamera.cullingMask, Is.Zero, light.name);
            foreach (Light light in prefab.GetComponentsInChildren<Light>(true))
                Assert.That(light.cullingMask & planetCamera.cullingMask, Is.Zero, light.name);
        }

        [Test]
        public void PrepareEntrance_TransitionLayers_StartOverOutgoingScene()
        {
            CreateView();
            CanvasGroup presentation = _instance
                .transform.Find("Canvas/Background")
                .GetComponent<CanvasGroup>();
            CanvasGroup fade = _instance
                .transform.Find("Canvas/FadeOverlay")
                .GetComponent<CanvasGroup>();

            _instance.PrepareEntrance();

            Assert.IsTrue(_instance.gameObject.activeSelf);
            Assert.AreEqual(0f, presentation.alpha);
            Assert.AreEqual(0f, fade.alpha);

            _instance.SetBlackOpacity(1f);
            Assert.IsTrue(fade.blocksRaycasts);
            _instance.SetPresentationVisible(true);

            Assert.AreEqual(1f, presentation.alpha);
            Assert.AreEqual(1f, fade.alpha);

            _instance.SetBlackOpacity(0f);

            Assert.IsFalse(fade.blocksRaycasts);
        }

        [Test]
        public void ShowLoadFailure_ThenPrepareEntrance_RestoresLoadingStatus()
        {
            CreateView();
            TextMeshProUGUI status = _instance
                .transform.Find("Canvas/Background/StatusTextField")
                .GetComponent<TextMeshProUGUI>();
            Vector2 loadingPosition = status.rectTransform.anchoredPosition;

            _instance.ShowLoadFailure("Required content is unavailable.");

            Assert.AreEqual("LOAD FAILED\nRESTORING MAIN MENU...", status.text);
            Assert.AreEqual(
                "Required content is unavailable.",
                _instance
                    .transform.Find("Canvas/Background/FailureDetailTextField")
                    .GetComponent<TextMeshProUGUI>()
                    .text
            );

            _instance.PrepareEntrance();

            Assert.AreEqual("LOADING, PLEASE WAIT...", status.text);
            Assert.AreEqual(loadingPosition, status.rectTransform.anchoredPosition);
            Assert.IsFalse(
                _instance
                    .transform.Find("Canvas/Background/FailureDetailTextField")
                    .gameObject.activeSelf
            );
        }

        [Test]
        public void ShowReady_LoadCompleted_ShowsContinuePrompt()
        {
            CreateView();
            Button continueButton = _instance
                .transform.Find("Canvas/Background/ContinueButton")
                .GetComponent<Button>();
            Assert.IsTrue(continueButton.targetGraphic.raycastTarget);
            TextMeshProUGUI status = _instance
                .transform.Find("Canvas/Background/StatusTextField")
                .GetComponent<TextMeshProUGUI>();
            TextMeshProUGUI continueLabel =
                continueButton.GetComponentInChildren<TextMeshProUGUI>();
            CanvasGroup fade = _instance
                .transform.Find("Canvas/FadeOverlay")
                .GetComponent<CanvasGroup>();

            _instance.ShowReady();

            Assert.AreEqual(string.Empty, status.text);
            Assert.AreEqual("CONTINUE", continueLabel.text);
            Assert.AreEqual(
                "PRESS ENTER",
                continueButton.transform.Find("KeyboardHint").GetComponent<TextMeshProUGUI>().text
            );
            Assert.IsNotNull(continueButton.transform.Find("OuterGlow"));
            Assert.IsNotNull(continueButton.transform.Find("Frame"));
            Assert.IsNotNull(continueButton.transform.Find("Panel"));
            Assert.IsNotNull(continueButton.transform.Find("LeftAccent"));
            Assert.IsNotNull(continueButton.transform.Find("RightAccent"));
            Assert.AreEqual(Selectable.Transition.None, continueButton.transition);
            Assert.IsNotNull(continueButton.GetComponent<LoadingContinueButtonFeedback>());
            Assert.IsTrue(continueButton.gameObject.activeSelf);
            Assert.IsTrue(continueButton.interactable);
            Assert.IsFalse(fade.blocksRaycasts);
        }

        [Test]
        public void ShowTerminalFailure_UnrecoverableFailure_ShowsQuitAction()
        {
            CreateView();
            TextMeshProUGUI status = _instance
                .transform.Find("Canvas/Background/StatusTextField")
                .GetComponent<TextMeshProUGUI>();
            TextMeshProUGUI detail = _instance
                .transform.Find("Canvas/Background/FailureDetailTextField")
                .GetComponent<TextMeshProUGUI>();
            Button continueButton = _instance
                .transform.Find("Canvas/Background/ContinueButton")
                .GetComponent<Button>();

            const string message = @"Invalid <b> element in C:\releases\new-pack\catalog.xml.";
            _instance.ShowTerminalFailure(message);
            detail.ForceMeshUpdate();

            Assert.AreEqual("APPLICATION RECOVERY FAILED", status.text);
            Assert.AreEqual(message, detail.GetParsedText());
            RectInt headingBounds = UILayout.GetSourceRect(status.rectTransform);
            RectInt detailBounds = UILayout.GetSourceRect(detail.rectTransform);
            RectInt buttonBounds = UILayout.GetSourceRect((RectTransform)continueButton.transform);
            Assert.That(headingBounds.yMax, Is.LessThanOrEqualTo(detailBounds.yMin));
            Assert.That(detailBounds.yMax, Is.LessThan(buttonBounds.yMin));
            Assert.AreEqual(
                "QUIT",
                continueButton.transform.Find("Label").GetComponent<TextMeshProUGUI>().text
            );
            Assert.IsTrue(continueButton.gameObject.activeSelf);
            Assert.IsTrue(continueButton.interactable);
        }

        [Test]
        public void ShowRecoveryReady_CompletedRecovery_KeepsFailureUntilAcknowledged()
        {
            LoadingScreenView prefab = Resources.Load<LoadingScreenView>("UI/LoadingScreen");
            _instance = Object.Instantiate(prefab);
            Transform background = _instance.transform.Find("Canvas/Background");
            TMP_Text detail = background.Find("FailureDetailTextField").GetComponent<TMP_Text>();
            Button button = background.Find("ContinueButton").GetComponent<Button>();
            int requests = 0;
            _instance.ContinueRequested += () => requests++;
            const string message = "The selected pack could not load.\nA required file is missing.";

            _instance.ShowLoadFailure(message);
            Assert.That(button.gameObject.activeSelf, Is.False);

            _instance.ShowRecoveryReady();

            Assert.That(detail.gameObject.activeSelf, Is.True);
            Assert.That(detail.text, Is.EqualTo(message));
            Assert.That(button.gameObject.activeSelf, Is.True);
            Assert.That(
                button.transform.Find("Label").GetComponent<TMP_Text>().text,
                Is.EqualTo("RETURN TO MENU")
            );
            Assert.That(requests, Is.Zero);

            button.onClick.Invoke();
            button.onClick.Invoke();

            Assert.That(requests, Is.EqualTo(1));
        }

        [Test]
        public void ShowReady_ContinueButtonClicked_RaisesContinueRequest()
        {
            CreateView();
            Button continueButton = _instance
                .transform.Find("Canvas/Background/ContinueButton")
                .GetComponent<Button>();
            bool requested = false;
            _instance.ContinueRequested += () => requested = true;

            _instance.ShowReady();
            continueButton.onClick.Invoke();

            Assert.IsTrue(requested);
            Assert.IsFalse(continueButton.interactable);
        }

        [UnityTest]
        public IEnumerator ShowReady_ContinueButtonClicked_KeepsLoadingStatusHidden()
        {
            CreateView();
            Button continueButton = _instance
                .transform.Find("Canvas/Background/ContinueButton")
                .GetComponent<Button>();
            TextMeshProUGUI status = _instance
                .transform.Find("Canvas/Background/StatusTextField")
                .GetComponent<TextMeshProUGUI>();

            _instance.ShowReady();
            continueButton.onClick.Invoke();
            yield return null;

            Assert.AreEqual(string.Empty, status.text);
        }

        [UnityTest]
        public IEnumerator ContinueButton_PointerEntered_BrightensWithoutResizingControl()
        {
            CreateView();
            _instance.ShowReady();
            Transform continueTransform = _instance.transform.Find(
                "Canvas/Background/ContinueButton"
            );
            LoadingContinueButtonFeedback feedback =
                continueTransform.GetComponent<LoadingContinueButtonFeedback>();
            Image frame = continueTransform.Find("Frame").GetComponent<Image>();
            float initialScale = continueTransform.localScale.x;
            Color initialFrameColor = frame.color;

            feedback.OnPointerEnter(null);
            yield return null;

            Assert.AreEqual(initialScale, continueTransform.localScale.x);
            Assert.Greater(frame.color.grayscale, initialFrameColor.grayscale);
        }

        /// <summary>
        /// Creates a loading screen from the generated test prefab.
        /// </summary>
        private void CreateView()
        {
            LoadingScreenView prefab = Resources.Load<LoadingScreenView>("UI/LoadingScreen");
            _instance = Object.Instantiate(prefab);
        }
    }
}
