using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Results;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Screen
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class StrategyViewSceneTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";
        private const string _galacticInformationDisplayPrefabPath =
            "Assets/Prefabs/UI/StrategyView/GalacticInformationDisplay.prefab";
        private const string _scenePath = "Assets/Scenes/StrategyView.unity";

        [Test]
        public void AuthoredScene_CanvasScaler_FitsCompleteStrategySurface()
        {
            Scene scene = EditorSceneManager.OpenScene(_scenePath, OpenSceneMode.Additive);
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(_prefabPath);

            try
            {
                CanvasScaler canvasScaler = GetSceneCanvasScaler(scene);
                RectTransform strategySurface =
                    prefabRoot.transform.Find("UI/Canvas/StrategyView/Viewport") as RectTransform;

                Assert.IsNotNull(strategySurface);
                Assert.AreEqual(
                    strategySurface.sizeDelta.x,
                    canvasScaler.referenceResolution.x,
                    0.0001f
                );
                Assert.AreEqual(
                    strategySurface.sizeDelta.y,
                    canvasScaler.referenceResolution.y,
                    0.0001f
                );
                Assert.AreEqual(CanvasScaler.ScreenMatchMode.Expand, canvasScaler.screenMatchMode);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void AuthoredPrefab_StrategyController_ReferencesRootContentGroup()
        {
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(_prefabPath);

            try
            {
                StrategyController controller =
                    prefabRoot.GetComponentInChildren<StrategyController>(true);
                CanvasGroup contentGroup = controller.GetComponent<CanvasGroup>();
                CanvasGroup assignedGroup = (CanvasGroup)
                    typeof(StrategyController)
                        .GetField("contentGroup", BindingFlags.Instance | BindingFlags.NonPublic)
                        .GetValue(controller);

                Assert.IsNotNull(contentGroup);
                Assert.AreSame(contentGroup, assignedGroup);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [TestCase("Alliance", "Rebel Victory")]
        [TestCase("Empire", "Imperial Victory")]
        [TestCase("Rebel Alliance", "Rebel Victory")]
        [TestCase("Galactic Empire", "Imperial Victory")]
        [TestCase("Custom Faction", "Custom Faction Victory")]
        public void AuthoredPrefab_VictoryScreen_RendersAndContinues(
            string factionName,
            string expectedTitle
        )
        {
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(_prefabPath);
            try
            {
                GameFlowController flow = prefabRoot.GetComponentInChildren<GameFlowController>(
                    true
                );
                VictoryScreenView view = prefabRoot.GetComponentInChildren<VictoryScreenView>(true);
                Assert.AreSame(
                    view,
                    typeof(GameFlowController)
                        .GetField("victoryScreen", BindingFlags.Instance | BindingFlags.NonPublic)
                        .GetValue(flow)
                );
                Assert.IsFalse(view.gameObject.activeSelf);
                RawImage background = view.transform.Find("Background").GetComponent<RawImage>();
                Assert.IsNotNull(background.texture);
                Texture placeholder = background.texture;
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                Faction winner = new Faction { InstanceID = "winner", DisplayName = factionName };
                GameRoot game = new GameRoot();
                game.GetFactions().Add(winner);
                VictorySummary summary = VictorySummary.Capture(
                    game,
                    new VictoryResult { Winner = winner, Tick = 42 },
                    new ContentPackDefinition
                    {
                        ID = "test-pack",
                        DisplayName = "Fall of the Galaxy",
                    }
                );
                int continued = 0;

                view.Show(summary, Texture2D.whiteTexture, () => continued++);

                Assert.IsTrue(view.gameObject.activeSelf);
                Assert.AreSame(Texture2D.whiteTexture, background.texture);
                Assert.AreEqual(
                    expectedTitle,
                    view.transform.Find("SummaryPanel/Title").GetComponent<TextMeshProUGUI>().text
                );
                Assert.AreEqual(
                    "Base game pack",
                    view.transform.Find("SummaryPanel/Label0").GetComponent<TextMeshProUGUI>().text
                );
                Assert.AreEqual(
                    "Fall of the Galaxy",
                    view.transform.Find("SummaryPanel/Value0").GetComponent<TextMeshProUGUI>().text
                );
                Assert.AreEqual(
                    "42",
                    view.transform.Find("SummaryPanel/Value3").GetComponent<TextMeshProUGUI>().text
                );
                view.transform.Find("SummaryPanel/ContinueButton")
                    .GetComponent<Button>()
                    .onClick.Invoke();
                Assert.AreEqual(1, continued);
                Assert.IsFalse(view.gameObject.activeSelf);
                view.Show(summary, null, () => continued++);
                Assert.AreSame(placeholder, background.texture);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [Test]
        public void LoadStarting_AuthoredPrefab_ConcealsCompleteStrategyPresentation()
        {
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(_prefabPath);

            try
            {
                StrategyController controller =
                    prefabRoot.GetComponentInChildren<StrategyController>(true);
                CanvasGroup contentGroup = controller.GetComponent<CanvasGroup>();
                MethodInfo handler = typeof(StrategyController).GetMethod(
                    "HandleLoadStarting",
                    BindingFlags.Instance | BindingFlags.NonPublic
                );

                Assert.IsNotNull(handler);
                handler.Invoke(controller, null);

                Assert.AreEqual(0f, contentGroup.alpha);
                Assert.IsFalse(contentGroup.interactable);
                Assert.IsFalse(contentGroup.blocksRaycasts);
                Assert.IsFalse(
                    prefabRoot.GetComponentInChildren<GameChatView>(true).gameObject.activeSelf
                );
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [Test]
        public void AuthoredPrefab_Default_FitsCenteredSixteenByNineViewport()
        {
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(_prefabPath);

            try
            {
                AspectRatioFitter fitter = prefabRoot.GetComponentInChildren<AspectRatioFitter>(
                    true
                );
                Assert.IsNotNull(fitter);
                Assert.AreEqual(AspectRatioFitter.AspectMode.FitInParent, fitter.aspectMode);
                Assert.AreEqual(16f / 9f, fitter.aspectRatio, 0.0001f);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [Test]
        public void AuthoredPrefab_GalacticInformationDisplay_IsStoredOutsideSceneHierarchy()
        {
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(_prefabPath);

            try
            {
                Assert.IsNotNull(
                    AssetDatabase.LoadAssetAtPath<GalacticInformationDisplayView>(
                        _galacticInformationDisplayPrefabPath
                    )
                );
                Assert.IsNull(
                    prefabRoot.GetComponentInChildren<GalacticInformationDisplayView>(true)
                );
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        /// Gets scene canvas scaler.
        /// </summary>
        /// <param name="scene">The scene.</param>
        /// <returns>The requested scene canvas scaler.</returns>
        private static CanvasScaler GetSceneCanvasScaler(Scene scene)
        {
            Transform gameRoot = scene
                .GetRootGameObjects()
                .Single(root => root.name == "StrategyViewRoot")
                .transform;
            CanvasScaler canvasScaler = gameRoot.Find("UI/Canvas").GetComponent<CanvasScaler>();

            return canvasScaler
                ?? throw new InvalidOperationException("Strategy View CanvasScaler is missing.");
        }
    }
}
