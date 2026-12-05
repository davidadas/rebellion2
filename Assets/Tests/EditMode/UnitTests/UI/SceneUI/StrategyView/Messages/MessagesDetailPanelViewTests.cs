using System;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Messages
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class MessagesDetailPanelViewTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/StrategyView/MessagesWindow.prefab";

        private Texture2D _cardTexture;
        private Texture2D _iconTexture;
        private Texture2D _overlayTexture;
        private MessagesDetailPanelView _view;
        private GameObject _windowObject;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _windowObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _view = _windowObject.GetComponentInChildren<MessagesDetailPanelView>(true);
            _cardTexture = new Texture2D(80, 40);
            _overlayTexture = new Texture2D(40, 80);
            _iconTexture = new Texture2D(16, 16);
            UIComponentTestHelper.InvokeLifecycle(_view, "Awake");
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_iconTexture);
            UnityEngine.Object.DestroyImmediate(_overlayTexture);
            UnityEngine.Object.DestroyImmediate(_cardTexture);
            UnityEngine.Object.DestroyImmediate(_windowObject);
        }

        [Test]
        public void ApplyLayout_CustomRegions_BoundsImagesTextAndNavigationAcrossRepeatedRenders()
        {
            _view.ApplyLayout(
                new MessagesWindowLayout
                {
                    DetailImageArea = new SourceRectLayout
                    {
                        X = 25,
                        Y = 30,
                        Width = 100,
                        Height = 70,
                    },
                    HeaderArea = new SourceRectLayout
                    {
                        X = 25,
                        Y = 110,
                        Width = 200,
                        Height = 20,
                    },
                    TextArea = new SourceRectLayout
                    {
                        X = 25,
                        Y = 140,
                        Width = 200,
                        Height = 100,
                    },
                    NextButtonArea = new SourceRectLayout
                    {
                        X = 260,
                        Y = 20,
                        Width = 24,
                        Height = 20,
                    },
                    PreviousButtonArea = new SourceRectLayout
                    {
                        X = 230,
                        Y = 20,
                        Width = 24,
                        Height = 20,
                    },
                }
            );

            _view.Render(
                CreateDetail("A message that wraps inside its configured text area.", false, false)
            );
            _view.Render(
                CreateDetail("A message that wraps inside its configured text area.", false, false)
            );

            RectInt image = UILayout.GetSourceRect(
                FindComponent<RawImage>("DetailCardImage").rectTransform
            );
            Assert.That(image.xMin, Is.GreaterThanOrEqualTo(25));
            Assert.That(image.xMax, Is.LessThanOrEqualTo(125));
            Assert.That(image.yMin, Is.GreaterThanOrEqualTo(30));
            Assert.That(image.yMax, Is.LessThanOrEqualTo(100));
            Assert.That(
                _view.LayoutRegions[nameof(MessagesWindowLayout.NextButtonArea)].Bounds,
                Is.EqualTo(new RectInt(260, 20, 24, 20))
            );
            Assert.That(
                _view.LayoutRegions[nameof(MessagesWindowLayout.TextArea)].Bounds,
                Is.EqualTo(new RectInt(25, 140, 200, 100))
            );
            Assert.That(
                FindDetailLines().All(line => line.rectTransform.rect.width <= 200),
                Is.True
            );
        }

        [Test]
        public void ApplyLayout_MissionChoiceTextBounds_RestoreNormalTextBoundsAfterTheChoice()
        {
            _view.ApplyLayout(
                new MessagesWindowLayout
                {
                    TextArea = new SourceRectLayout
                    {
                        X = 25,
                        Y = 140,
                        Width = 200,
                        Height = 100,
                    },
                    MissionChoiceTextArea = new SourceRectLayout
                    {
                        X = 25,
                        Y = 160,
                        Width = 200,
                        Height = 50,
                    },
                }
            );
            _view.Render(CreateDetail("Continue the mission?", false, false, true));
            ScrollAreaView text = _view.GetComponentInChildren<ScrollAreaView>();
            Assert.That(
                UILayout.GetSourceRect((RectTransform)text.transform),
                Is.EqualTo(new RectInt(25, 160, 200, 50))
            );

            _view.Render(CreateDetail("A normal message.", false, false));

            Assert.That(
                UILayout.GetSourceRect((RectTransform)text.transform),
                Is.EqualTo(new RectInt(25, 140, 200, 100))
            );
        }

        [Test]
        public void Render_NullData_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _view.Render(null));
        }

        [Test]
        public void Render_PlainTextMessage_DisplaysMarkupLiterallyAndRestoresAuthoredFormatting()
        {
            TextMeshProUGUI header = FindText("DetailHeaderTextField");
            TextMeshProUGUI template = FindText("DetailLineTextTemplate");
            bool headerRichText = header.richText;
            bool lineRichText = template.richText;
            const string literal = "<b>literal</b>";
            MessagesDetailPanelRenderData data = new MessagesDetailPanelRenderData(
                "chat",
                literal,
                literal,
                _cardTexture,
                _overlayTexture,
                _iconTexture,
                false,
                false,
                plainText: true
            );

            _view.Render(data);

            Assert.IsFalse(header.richText);
            Assert.AreEqual(literal, header.text);
            Assert.IsTrue(FindDetailLines().All(line => !line.richText));
            Assert.AreEqual(literal, FindDetailLines().Single().text);
            _view.Render(CreateDetail("Authored", false, false));
            Assert.AreEqual(headerRichText, header.richText);
            Assert.IsTrue(FindDetailLines().All(line => line.richText == lineRichText));
        }

        [Test]
        public void Render_Detail_AppliesScaledArtworkHeaderNavigationAndLines()
        {
            RawImage card = FindComponent<RawImage>("DetailCardImage");
            RawImage overlay = FindComponent<RawImage>("DetailOverlayImage");
            RectInt expectedCardRect = MessagesDetailPanelView.GetScaledImageRect(
                _cardTexture,
                UILayout.GetSourceRect(card.rectTransform)
            );
            RectInt expectedOverlayRect = MessagesDetailPanelView.GetScaledImageRect(
                _overlayTexture,
                UILayout.GetSourceRect(overlay.rectTransform)
            );
            MessagesDetailPanelRenderData data = CreateDetail(
                "First line\nSecond line",
                true,
                false
            );

            _view.Render(data);

            Assert.IsTrue(_view.gameObject.activeSelf);
            Assert.AreSame(_cardTexture, card.texture);
            Assert.AreEqual(expectedCardRect, UILayout.GetSourceRect(card.rectTransform));
            Assert.AreSame(_overlayTexture, overlay.texture);
            Assert.AreEqual(expectedOverlayRect, UILayout.GetSourceRect(overlay.rectTransform));
            Assert.AreSame(_iconTexture, FindComponent<RawImage>("DetailIconImage").texture);
            Assert.AreEqual("Mission report", FindText("DetailHeaderTextField").text);
            Assert.IsFalse(FindComponent<Button>("DetailPreviousButtonImage").interactable);
            Assert.IsFalse(FindComponent<RawImage>("DetailPreviousButtonImage").raycastTarget);
            Assert.IsTrue(FindComponent<Button>("DetailNextButtonImage").interactable);
            Assert.IsTrue(FindComponent<RawImage>("DetailNextButtonImage").raycastTarget);
            CollectionAssert.AreEqual(
                new[] { "First line", "Second line" },
                FindDetailLines().Select(line => line.text).ToArray()
            );
        }

        [Test]
        public void Render_MissingArtwork_HidesCardAndOverlay()
        {
            _view.Render(CreateDetail("Message", false, false));
            MessagesDetailPanelRenderData data = new MessagesDetailPanelRenderData(
                "message-8",
                "No artwork",
                "Message",
                null,
                null,
                _iconTexture,
                false,
                false
            );

            _view.Render(data);

            Assert.IsFalse(FindObject("DetailCardImage").activeSelf);
            Assert.IsFalse(FindObject("DetailOverlayImage").activeSelf);
        }

        [Test]
        public void Render_ShorterText_HidesUnusedCachedLineFields()
        {
            _view.Render(CreateDetail("First\nSecond\nThird", false, false));
            TextMeshProUGUI thirdLine = FindDetailLines().Single(line => line.text == "Third");

            _view.Render(CreateDetail("Replacement", false, true));

            Assert.IsFalse(thirdLine.gameObject.activeSelf);
            Assert.AreEqual("Replacement", FindDetailLines().Single().text);
        }

        [Test]
        public void GetScaledImageRect_ValidTexture_PreservesAuthoredWidthAndAspectRatio()
        {
            RectInt template = new RectInt(3, 4, 160, 120);

            RectInt result = MessagesDetailPanelView.GetScaledImageRect(_cardTexture, template);

            Assert.AreEqual(new RectInt(3, 4, 160, 80), result);
        }

        [Test]
        public void GetScaledImageRect_MissingTexture_ReturnsAuthoredRect()
        {
            RectInt template = new RectInt(3, 4, 160, 120);

            RectInt result = MessagesDetailPanelView.GetScaledImageRect(null, template);

            Assert.AreEqual(template, result);
        }

        [Test]
        public void NavigationButtons_Click_RaisePreviousAndNextRequests()
        {
            int previousCount = 0;
            int nextCount = 0;
            _view.PreviousRequested += () => previousCount++;
            _view.NextRequested += () => nextCount++;

            FindComponent<Button>("DetailPreviousButtonImage").onClick.Invoke();
            FindComponent<Button>("DetailNextButtonImage").onClick.Invoke();

            Assert.AreEqual(1, previousCount);
            Assert.AreEqual(1, nextCount);
        }

        [Test]
        public void Render_ContinuingMissionChoice_ShowsControlsAndReservesBodyWidth()
        {
            ScrollAreaView scrollArea = FindComponent<ScrollAreaView>("DetailLinesScrollArea");
            RectInt authoredRect = UILayout.GetSourceRect(scrollArea.transform as RectTransform);
            RectInt authoredViewportRect = UILayout.GetSourceRect(scrollArea.ViewportRoot);
            Scrollbar scrollbar = scrollArea.GetComponentInChildren<Scrollbar>(true);
            RectInt authoredScrollbarRect = UILayout.GetSourceRect(
                scrollbar.transform as RectTransform
            );
            TextMeshProUGUI lineTemplate = FindText("DetailLineTextTemplate");
            RectInt authoredLineRect = UILayout.GetSourceRect(lineTemplate.rectTransform);

            _view.Render(CreateDetail("Message", false, false, true));

            Assert.IsTrue(FindObject("MissionContinueButton").activeSelf);
            Assert.IsTrue(FindObject("MissionAbortButton").activeSelf);
            Assert.AreEqual(
                new RectInt(355, 244, 51, 35),
                UILayout.GetSourceRect(
                    FindComponent<RawImage>("MissionContinueButton").rectTransform
                )
            );
            Assert.AreEqual(
                new RectInt(355, 281, 51, 35),
                UILayout.GetSourceRect(FindComponent<RawImage>("MissionAbortButton").rectTransform)
            );
            Assert.AreEqual(
                "ui_strategyview_messages_window_mission_continue_button_up",
                FindComponent<RawImage>("MissionContinueButton").texture.name
            );
            Assert.AreEqual(
                "ui_strategyview_messages_window_mission_abort_button_up",
                FindComponent<RawImage>("MissionAbortButton").texture.name
            );
            Assert.AreEqual(
                new RectInt(24, 242, 322, 70),
                UILayout.GetSourceRect(scrollArea.transform as RectTransform)
            );
            Assert.AreEqual(
                new RectInt(0, 0, 309, 70),
                UILayout.GetSourceRect(scrollArea.ViewportRoot)
            );
            Assert.AreEqual(
                new RectInt(309, 0, 13, 70),
                UILayout.GetSourceRect(scrollbar.transform as RectTransform)
            );
            Assert.AreEqual(
                new RectInt(0, 0, 309, authoredLineRect.height),
                UILayout.GetSourceRect(lineTemplate.rectTransform)
            );

            _view.Render(CreateDetail("Message", false, false));

            Assert.IsFalse(FindObject("MissionContinueButton").activeSelf);
            Assert.IsFalse(FindObject("MissionAbortButton").activeSelf);
            Assert.AreEqual(
                authoredRect,
                UILayout.GetSourceRect(scrollArea.transform as RectTransform)
            );
            Assert.AreEqual(authoredViewportRect, UILayout.GetSourceRect(scrollArea.ViewportRoot));
            Assert.AreEqual(
                authoredScrollbarRect,
                UILayout.GetSourceRect(scrollbar.transform as RectTransform)
            );
            Assert.AreEqual(authoredLineRect, UILayout.GetSourceRect(lineTemplate.rectTransform));
        }

        [Test]
        public void Render_ContinuingMissionChoice_BindsPressedArtwork()
        {
            _view.Render(CreateDetail("Message", false, false, true));
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
            };

            FindComponent<RawImagePressVisual>("MissionContinueButton").OnPointerDown(eventData);
            Assert.AreEqual(
                "ui_strategyview_messages_window_mission_continue_button_pressed",
                FindComponent<RawImage>("MissionContinueButton").texture.name
            );

            FindComponent<RawImagePressVisual>("MissionAbortButton").OnPointerDown(eventData);
            Assert.AreEqual(
                "ui_strategyview_messages_window_mission_abort_button_pressed",
                FindComponent<RawImage>("MissionAbortButton").texture.name
            );
        }

        [Test]
        public void MissionChoiceButtons_Click_RaiseControlAndSemanticRequests()
        {
            int controlCount = 0;
            int continueCount = 0;
            int abortCount = 0;
            _view.MissionChoiceControlPressed += () => controlCount++;
            _view.MissionContinueRequested += () => continueCount++;
            _view.MissionAbortRequested += () => abortCount++;

            FindComponent<Button>("MissionContinueButton").onClick.Invoke();
            FindComponent<Button>("MissionAbortButton").onClick.Invoke();

            Assert.AreEqual(2, controlCount);
            Assert.AreEqual(1, continueCount);
            Assert.AreEqual(1, abortCount);
        }

        [Test]
        public void Hide_VisiblePanel_DeactivatesPanel()
        {
            _view.Render(CreateDetail("Message", false, false));

            _view.Hide();

            Assert.IsFalse(_view.gameObject.activeSelf);
        }

        [Test]
        public void OnDestroy_InitializedView_UnbindsNavigationControls()
        {
            int previousCount = 0;
            int nextCount = 0;
            _view.PreviousRequested += () => previousCount++;
            _view.NextRequested += () => nextCount++;

            UIComponentTestHelper.InvokeLifecycle(_view, "OnDestroy");
            FindComponent<Button>("DetailPreviousButtonImage").onClick.Invoke();
            FindComponent<Button>("DetailNextButtonImage").onClick.Invoke();

            Assert.AreEqual(0, previousCount);
            Assert.AreEqual(0, nextCount);
        }

        /// <summary>
        /// Creates detail.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="previousDisabled">Whether previous disabled.</param>
        /// <param name="nextDisabled">Whether next disabled.</param>
        /// <param name="missionContinuationChoiceVisible">Whether mission continuation controls are visible.</param>
        /// <returns>The created detail.</returns>
        private MessagesDetailPanelRenderData CreateDetail(
            string text,
            bool previousDisabled,
            bool nextDisabled,
            bool missionContinuationChoiceVisible = false
        )
        {
            return new MessagesDetailPanelRenderData(
                "message-7",
                "Mission report",
                text,
                _cardTexture,
                _overlayTexture,
                _iconTexture,
                previousDisabled,
                nextDisabled,
                missionContinuationChoiceVisible
            );
        }

        /// <summary>
        /// Finds detail lines.
        /// </summary>
        /// <returns>The matching detail lines.</returns>
        private TextMeshProUGUI[] FindDetailLines()
        {
            return _windowObject
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Where(text =>
                    text.name.StartsWith("DetailLineTextField", StringComparison.Ordinal)
                    && text.name != "DetailLineTextTemplate"
                    && text.gameObject.activeSelf
                )
                .OrderBy(text => UILayout.GetSourceRect(text.rectTransform).y)
                .ToArray();
        }

        /// <summary>
        /// Finds component.
        /// </summary>
        /// <param name="objectName">The object name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The matching component.</returns>
        private T FindComponent<T>(string objectName)
            where T : Component
        {
            return _windowObject
                .GetComponentsInChildren<T>(true)
                .Single(component => component.name == objectName);
        }

        /// <summary>
        /// Finds object.
        /// </summary>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching object.</returns>
        private GameObject FindObject(string objectName)
        {
            return _windowObject
                .GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == objectName)
                .gameObject;
        }

        /// <summary>
        /// Finds text.
        /// </summary>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching text.</returns>
        private TextMeshProUGUI FindText(string objectName)
        {
            return FindComponent<TextMeshProUGUI>(objectName);
        }
    }
}
