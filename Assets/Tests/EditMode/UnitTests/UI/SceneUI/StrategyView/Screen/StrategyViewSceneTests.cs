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
                // Headless screen-space canvases have zero scale, so use fixed world-space bounds.
                Canvas canvas = view.GetComponentInParent<Canvas>(true);
                canvas.GetComponent<CanvasScaler>().enabled = false;
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.scaleFactor = 1;
                canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(854, 480);
                canvas.transform.localScale = Vector3.one;
                RawImage background = view.transform.Find("Background").GetComponent<RawImage>();
                Assert.IsNotNull(background.texture);
                Texture placeholder = background.texture;
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                Faction winner = new Faction { InstanceID = "winner", DisplayName = factionName };
                GameRoot game = new GameRoot();
                game.GetFactions().Add(winner);
                game.GetFactions().Add(new Faction { InstanceID = "opponent" });
                VictorySummary summary = VictorySummary.Capture(
                    game,
                    new VictoryResult { Winner = winner, Tick = 42 },
                    new ContentPackDefinition
                    {
                        ID = "test-pack",
                        DisplayName = "Fate of the Galaxy",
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
                    "Fate of the Galaxy",
                    view.transform.Find("SummaryPanel/Value0").GetComponent<TextMeshProUGUI>().text
                );
                Assert.AreEqual(
                    "42",
                    view.transform.Find("SummaryPanel/Value3").GetComponent<TextMeshProUGUI>().text
                );
                ScrollRect historyScroll = view
                    .transform.Find("SummaryPanel/HistoryPanel/Scroll")
                    .GetComponent<ScrollRect>();
                Assert.IsNotNull(historyScroll.viewport);
                Assert.IsNotNull(historyScroll.content);
                Assert.IsNotNull(historyScroll.verticalScrollbar);
                StringAssert.Contains(
                    "unavailable",
                    historyScroll.content.GetComponentInChildren<TextMeshProUGUI>().text
                );
                view.transform.Find("SummaryPanel/ContinueButton")
                    .GetComponent<Button>()
                    .onClick.Invoke();
                Assert.AreEqual(1, continued);
                Assert.IsFalse(view.gameObject.activeSelf);
                game.CampaignStatistics.TrackingStartTick = 10;
                game.CampaignStatistics.ForFaction(winner.InstanceID).BattlesWon = 3;
                VictorySummary partial = VictorySummary.Capture(
                    game,
                    new VictoryResult { Winner = winner, Tick = 42 },
                    new ContentPackDefinition { ID = "test-pack" }
                );
                view.Show(partial, null, () => continued++);
                Assert.AreSame(placeholder, background.texture);
                StringAssert.Contains(
                    "Partial history",
                    historyScroll.content.GetComponentsInChildren<TextMeshProUGUI>()[0].text
                );
                CollectionAssert.Contains(
                    historyScroll
                        .content.GetComponentsInChildren<TextMeshProUGUI>()
                        .Select(text => text.text),
                    "3"
                );
                Assert.IsTrue(historyScroll.isActiveAndEnabled);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [Test]
        public void VictoryScreen_StandardAndExtraMissions_FitsThenScrolls()
        {
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(_prefabPath);
            try
            {
                VictoryScreenView view = prefabRoot.GetComponentInChildren<VictoryScreenView>(true);
                Canvas canvas = view.GetComponentInParent<Canvas>(true);
                canvas.GetComponent<CanvasScaler>().enabled = false;
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.scaleFactor = 1;
                canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(854, 480);
                canvas.transform.localScale = Vector3.one;
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                GameRoot game = new GameRoot();
                Faction winner = new Faction { InstanceID = "winner", DisplayName = "Alliance" };
                Faction opponent = new Faction { InstanceID = "opponent", DisplayName = "Empire" };
                game.GetFactions().Add(winner);
                game.GetFactions().Add(opponent);
                game.CampaignStatistics.TrackingStartTick = 0;
                OfficerCampaignStatistics officer = new OfficerCampaignStatistics
                {
                    Name = "Tara Venn",
                };
                string[] missions =
                {
                    "Abduction",
                    "Assassination",
                    "Diplomacy",
                    "Espionage",
                    "InciteUprising",
                    "JediTraining",
                    "Reconnaissance",
                    "Recruitment",
                    "Rescue",
                    "Research",
                    "Sabotage",
                    "SubdueUprising",
                };
                foreach (string mission in missions)
                    officer.SuccessfulMissions[mission] = 2;
                game.CampaignStatistics.ForFaction("winner").Officers["officer"] = officer;
                game.CampaignStatistics.ForFaction("winner").Officers["tie"] =
                    new OfficerCampaignStatistics
                    {
                        Name = "Rian Vale",
                        SuccessfulMissions = new System.Collections.Generic.Dictionary<string, long>
                        {
                            ["Espionage"] = 2,
                        },
                    };
                OfficerCampaignStatistics opponentOfficer = new OfficerCampaignStatistics
                {
                    Name = "Corvin Marr",
                };
                foreach (string mission in missions)
                    opponentOfficer.SuccessfulMissions[mission] = 3;
                game.CampaignStatistics.ForFaction("opponent").Officers["officer"] =
                    opponentOfficer;
                VictoryResult result = new VictoryResult { Winner = winner };
                ContentPackDefinition pack = new ContentPackDefinition { ID = "pack" };
                view.Show(VictorySummary.Capture(game, result, pack), null, () => { });
                ScrollRect history = view
                    .transform.Find("SummaryPanel/HistoryPanel/Scroll")
                    .GetComponent<ScrollRect>();
                ScrollRect table = view
                    .transform.Find("SummaryPanel/MissionsPanel/Scroll")
                    .GetComponent<ScrollRect>();
                Assert.LessOrEqual(history.content.rect.height, history.viewport.rect.height);
                Assert.LessOrEqual(table.content.rect.height, table.viewport.rect.height);
                Assert.LessOrEqual(table.content.rect.width, table.viewport.rect.width + 0.01f);
                CollectionAssert.Contains(
                    table
                        .content.GetComponentsInChildren<TextMeshProUGUI>()
                        .Select(text => text.text),
                    "Subdue Uprising"
                );
                CollectionAssert.Contains(
                    table
                        .content.GetComponentsInChildren<TextMeshProUGUI>()
                        .Select(text => text.text),
                    "Rian Vale, Tara Venn (2)"
                );

                game.GetFactions().Add(new Faction { InstanceID = "third", DisplayName = "Third" });
                for (int i = 0; i < 20; i++)
                    officer.SuccessfulMissions["ExtraMission" + i] = 1;
                game.CampaignStatistics.ForFaction("winner").Officers["second"] =
                    new OfficerCampaignStatistics
                    {
                        Name = "A remarkably long officer name that needs to wrap",
                        SuccessfulMissions = new System.Collections.Generic.Dictionary<string, long>
                        {
                            ["Espionage"] = 2,
                        },
                    };
                view.Show(VictorySummary.Capture(game, result, pack), null, () => { });
                Assert.Greater(table.content.rect.width, table.viewport.rect.width);
                Assert.Greater(table.content.rect.height, table.viewport.rect.height);
                TextMeshProUGUI tie = table
                    .content.GetComponentsInChildren<TextMeshProUGUI>()
                    .Single(text => text.text.Contains("A remarkably long officer"));
                Assert.Greater(tie.rectTransform.rect.height, 15.5f);
                table.verticalNormalizedPosition = 0;
                table.horizontalNormalizedPosition = 1;
                Assert.That(table.verticalNormalizedPosition, Is.EqualTo(0).Within(0.01));
                Assert.That(table.horizontalNormalizedPosition, Is.EqualTo(1).Within(0.01));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [TestCase("FNALL1", "Renamed Alliance", 0.43f)]
        [TestCase("FNEMP1", "Renamed Empire", 0.68f)]
        [TestCase("custom", "Custom faction", 0.25f)]
        public void VictoryScreen_WinnerFaction_UsesMatchingStyle(
            string id,
            string name,
            float accentRed
        )
        {
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(_prefabPath);
            try
            {
                VictoryScreenView view = prefabRoot.GetComponentInChildren<VictoryScreenView>(true);
                Canvas canvas = view.GetComponentInParent<Canvas>(true);
                canvas.GetComponent<CanvasScaler>().enabled = false;
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(854, 480);
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                GameRoot game = new GameRoot();
                Faction winner = new Faction { InstanceID = id, DisplayName = name };
                game.GetFactions().Add(winner);
                view.Show(
                    VictorySummary.Capture(
                        game,
                        new VictoryResult { Winner = winner },
                        new ContentPackDefinition { ID = "pack" }
                    ),
                    null,
                    () => { }
                );
                Image trim = view.transform.Find("SummaryPanel/TopTrim").GetComponent<Image>();
                Assert.That(trim.color.r, Is.EqualTo(accentRed).Within(0.001f));
                Assert.IsNotNull(
                    view.transform.Find("SummaryPanel/HistoryPanel").GetComponent<Outline>()
                );
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [Test]
        public void VictoryScreen_SnapshotFields_FitWithinSnapshotFrame()
        {
            GameObject canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            try
            {
                Type builder = Type.GetType(
                    "VictoryScreenPrefabBuilder, Assembly-CSharp-Editor",
                    true
                );
                VictoryScreenView view = (VictoryScreenView)
                    builder
                        .GetMethod("Build", BindingFlags.Static | BindingFlags.NonPublic)
                        .Invoke(null, new object[] { canvas.transform });
                RectTransform snapshot = (RectTransform)
                    view.transform.Find("SummaryPanel/Snapshot");
                float bottom = snapshot.anchoredPosition.y - snapshot.sizeDelta.y / 2;
                float top = snapshot.anchoredPosition.y + snapshot.sizeDelta.y / 2;
                for (int i = 0; i < 10; i++)
                {
                    foreach (string prefix in new[] { "Label", "Value" })
                    {
                        RectTransform field = (RectTransform)
                            view.transform.Find("SummaryPanel/" + prefix + i);
                        Assert.GreaterOrEqual(
                            field.anchoredPosition.y - field.sizeDelta.y / 2,
                            bottom
                        );
                        Assert.LessOrEqual(field.anchoredPosition.y + field.sizeDelta.y / 2, top);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvas);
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
