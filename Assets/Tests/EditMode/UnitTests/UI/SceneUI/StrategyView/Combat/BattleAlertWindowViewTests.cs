using System;
using System.Linq;
using NUnit.Framework;
using Rebellion.SceneGraph;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Combat
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class BattleAlertWindowViewTests
    {
        private const string _prefabPath =
            "Assets/Prefabs/UI/StrategyView/BattleAlertWindow.prefab";

        private Texture2D _texture;
        private BattleAlertWindowView _view;
        private GameObject _viewObject;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _viewObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _view = _viewObject.GetComponent<BattleAlertWindowView>();
            _texture = new Texture2D(96, 48);
            UIComponentTestHelper.InvokeLifecycle(_view, "Awake");
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_texture);
            UnityEngine.Object.DestroyImmediate(_viewObject);
        }

        [Test]
        public void Render_NullData_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _view.Render(null));
        }

        [Test]
        public void Render_PendingSummary_AppliesWindowSummaryAndButtons()
        {
            BattleAlertPendingRenderData pending = CreatePending(BattleAlertPanel.Summary);
            BattleAlertWindowRenderData data = CreateWindowData(
                BattleAlertWindowMode.Pending,
                pending,
                null
            );

            _view.Render(data);

            RectInt rect = UILayout.GetSourceRect(_view.transform as RectTransform);
            Assert.AreEqual(21, rect.x);
            Assert.AreEqual(34, rect.y);
            Assert.AreSame(_texture, FindComponent<RawImage>("PanelBackgroundImage").texture);
            Assert.AreSame(_texture, FindComponent<RawImage>("FrameImage").texture);
            Assert.AreEqual("Battle at Corellia", FindText("TitleTextField").text);
            Assert.AreEqual("The battle is pending.", FindText("SummaryTextField").text);
            Assert.IsTrue(FindObject("SummaryTextField").activeSelf);
            Assert.IsFalse(FindObject("HeaderTextField").activeSelf);
            Assert.IsFalse(FindObject("RowsScrollArea").activeSelf);
            Assert.IsTrue(FindObject("RetreatButtonImage").activeSelf);
            Assert.IsTrue(FindComponent<Button>("RetreatButtonImage").interactable);
            Assert.IsFalse(FindComponent<Button>("AutoResolveButtonImage").interactable);
        }

        [Test]
        public void Render_PendingRows_AppliesHeaderIconsLabelsAndCachedVisibility()
        {
            BattleAlertPendingRenderData twoRows = CreatePending(
                BattleAlertPanel.FirstForces,
                new[]
                {
                    new BattleAlertRowRenderData("First Fleet", _texture),
                    new BattleAlertRowRenderData("Second Fleet", null),
                }
            );
            BattleAlertPendingRenderData oneRow = CreatePending(
                BattleAlertPanel.FirstForces,
                new[] { new BattleAlertRowRenderData("Replacement Fleet", _texture) }
            );

            _view.Render(CreateWindowData(BattleAlertWindowMode.Pending, twoRows, null));
            BattleAlertRowView[] rows = FindRows();
            BattleAlertRowView secondRow = rows[1];
            _view.Render(CreateWindowData(BattleAlertWindowMode.Pending, oneRow, null));

            Assert.AreEqual("Friendly Forces", FindText("HeaderTextField").text);
            Assert.IsTrue(FindObject("HeaderTextField").activeSelf);
            Assert.IsFalse(FindObject("SummaryTextField").activeSelf);
            Assert.AreEqual(2, rows.Length);
            Assert.AreEqual("Replacement Fleet", FindRowText(rows[0], "TextField").text);
            Assert.AreSame(_texture, FindRowImage(rows[0], "IconImage").texture);
            Assert.IsTrue(FindRowObject(rows[0], "IconImage").activeSelf);
            Assert.IsFalse(secondRow.gameObject.activeSelf);
        }

        [TestCase(110)]
        [TestCase(12)]
        public void Render_ForcesAreaWidthChanges_FitsReusedRowAndRestoresItsWidth(int width)
        {
            BattleAlertWindowRenderData data = CreateWindowData(
                BattleAlertWindowMode.Pending,
                CreatePending(
                    BattleAlertPanel.FirstForces,
                    new[] { new BattleAlertRowRenderData("Friendly capital ships", _texture) }
                ),
                null
            );
            _view.Render(data);
            BattleAlertRowView row = FindRows().Single();
            RectTransform rowRect = (RectTransform)row.transform;
            float authoredWidth = rowRect.rect.width;

            _view.ApplyLayout(
                new BattleAlertWindowLayout
                {
                    ForcesArea = new SourceRectLayout
                    {
                        X = 32,
                        Y = 70,
                        Width = width,
                        Height = 134,
                    },
                }
            );
            _view.Render(data);

            Assert.AreEqual(width, rowRect.rect.width);
            Assert.LessOrEqual(
                UILayout.GetSourceRect(FindRowText(row, "TextField").rectTransform).xMax,
                width
            );

            _view.ApplyLayout(null);
            _view.Render(data);

            Assert.AreEqual(authoredWidth, rowRect.rect.width);
        }

        [Test]
        public void Render_HiddenAfterPending_ClearsAndDeactivatesWindow()
        {
            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Pending,
                    CreatePending(BattleAlertPanel.Summary),
                    null
                )
            );

            _view.Render(CreateWindowData(BattleAlertWindowMode.Hidden, null, null));

            Assert.IsFalse(_viewObject.activeSelf);
            Assert.IsNull(FindComponent<RawImage>("PanelBackgroundImage").texture);
            Assert.IsNull(FindComponent<RawImage>("FrameImage").texture);
            Assert.IsFalse(FindObject("SummaryButtonImage").activeSelf);
            Assert.IsFalse(FindObject("RetreatButtonImage").activeSelf);
        }

        [Test]
        public void Render_ResultSummary_AppliesSummaryAndCloseControl()
        {
            BattleAlertResultRenderData result = CreateResult(
                BattleResultPanel.Summary,
                planetary: true
            );

            _view.Render(CreateWindowData(BattleAlertWindowMode.Result, null, result));

            TextMeshProUGUI title = FindText("ResultPlanetaryTitleTextField");
            TextMeshProUGUI summary = FindText("ResultSummaryTextField");
            Assert.AreEqual("Battle at Corellia", title.text);
            Assert.AreEqual(
                new RectInt(12, 13, 400, 28),
                UILayout.GetSourceRect(title.rectTransform)
            );
            Assert.AreEqual(24f, title.fontSize);
            Assert.LessOrEqual(
                title.GetPreferredValues(title.text).y,
                title.rectTransform.rect.height
            );
            Assert.AreEqual(FontStyles.Normal, title.fontStyle);
            Assert.AreEqual(TextAlignmentOptions.Top, title.alignment);
            Assert.IsFalse(title.GetComponent<Shadow>().enabled);
            Assert.AreEqual("Victory", summary.text);
            RectTransform summaryArea = (RectTransform)
                FindObject("ResultSummaryScrollArea").transform;
            Assert.AreEqual(new RectInt(25, 212, 374, 97), UILayout.GetSourceRect(summaryArea));
            Assert.AreEqual(16f, summary.fontSize);
            Assert.AreEqual(FontStyles.Normal, summary.fontStyle);
            Assert.AreEqual(TextAlignmentOptions.TopLeft, summary.alignment);
            Assert.AreEqual(TextWrappingModes.Normal, summary.textWrappingMode);
            Assert.IsTrue(summary.GetComponent<Shadow>().enabled);
            Assert.IsTrue(FindObject("ResultSummaryTextField").activeSelf);
            Assert.IsTrue(FindObject("ResultCloseButtonImage").activeSelf);
            Assert.AreEqual(
                new RectInt(418, 88, 41, 41),
                UILayout.GetSourceRect(FindComponent<RawImage>("SummaryButtonImage").rectTransform)
            );
            Assert.IsFalse(FindObject("ResultRowsScrollArea").activeSelf);
            Assert.IsFalse(FindObject("ResultCapitalShipsButtonImage").activeSelf);
            Assert.IsFalse(FindObject("ResultDirectSectorButtonImage").activeSelf);
        }

        [Test]
        public void Render_LongResultSummary_AllowsScrollingToTheEnd()
        {
            string summary = string.Join("\n", Enumerable.Repeat("A damaged ship withdrew.", 12));
            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Result,
                    null,
                    CreateResult(BattleResultPanel.Summary, summary: summary)
                )
            );

            ScrollAreaView area = FindComponent<ScrollAreaView>("ResultSummaryScrollArea");
            TextMeshProUGUI text = FindText("ResultSummaryTextField");
            float lastLineTop = text.rectTransform.rect.height - text.fontSize;
            area.RevealContentRect(lastLineTop, text.fontSize);

            Assert.AreEqual(summary, text.text);
            Assert.Greater(area.ContentRoot.anchoredPosition.y, 0f);
            Assert.GreaterOrEqual(
                area.ContentRoot.anchoredPosition.y + area.ViewportHeight,
                lastLineTop + text.fontSize
            );
        }

        [Test]
        public void Render_StandardResultDetail_AppliesHeadersCategoriesAndBothColumns()
        {
            BattleResultTableRenderData table = new BattleResultTableRenderData(
                new[]
                {
                    new BattleResultItemRenderData(
                        "Operational Ship",
                        _texture,
                        _texture,
                        _texture,
                        _texture
                    ),
                },
                new[] { new BattleResultItemRenderData("Destroyed Ship", _texture) }
            );
            BattleAlertResultRenderData result = CreateResult(
                BattleResultPanel.FirstForces,
                BattleResultCategory.CapitalShips,
                table
            );

            _view.Render(CreateWindowData(BattleAlertWindowMode.Result, null, result));

            TextMeshProUGUI title = FindText("ResultFleetTitleTextField");
            TextMeshProUGUI forceHeader = FindText("ResultFleetForceHeaderTextField");
            TextMeshProUGUI filters = FindText("ResultFleetFiltersTextField");
            TextMeshProUGUI tableTitle = FindText("ResultFleetTableTitleTextField");
            TextMeshProUGUI operationalHeader = FindText("ResultFleetOperationalHeaderTextField");
            TextMeshProUGUI destroyedHeader = FindText("ResultFleetDestroyedHeaderTextField");
            Assert.AreEqual("Battle at Corellia", title.text);
            Assert.AreEqual(
                new RectInt(12, 17, 400, 28),
                UILayout.GetSourceRect(title.rectTransform)
            );
            Assert.AreEqual("Alliance Forces", forceHeader.text);
            Assert.AreEqual(
                new RectInt(12, 40, 400, 19),
                UILayout.GetSourceRect(forceHeader.rectTransform)
            );
            Assert.AreEqual(16f, forceHeader.fontSize);
            Assert.LessOrEqual(
                title.GetPreferredValues(title.text).y,
                title.rectTransform.rect.height
            );
            Assert.LessOrEqual(
                forceHeader.GetPreferredValues(forceHeader.text).y,
                forceHeader.rectTransform.rect.height
            );
            Assert.AreEqual(FontStyles.Normal, forceHeader.fontStyle);
            Assert.AreEqual(TextAlignmentOptions.Center, forceHeader.alignment);
            Assert.IsFalse(forceHeader.GetComponent<Shadow>().enabled);
            Assert.AreEqual(
                new RectInt(82, 69, 44, 18),
                UILayout.GetSourceRect(filters.rectTransform)
            );
            Assert.AreEqual(14f, filters.fontSize);
            Assert.AreEqual("Capital Ships", tableTitle.text);
            Assert.AreEqual(
                new RectInt(39, 100, 343, 17),
                UILayout.GetSourceRect(tableTitle.rectTransform)
            );
            Assert.AreEqual(14f, tableTitle.fontSize);
            Assert.AreEqual("Operational", operationalHeader.text);
            Assert.AreEqual(
                new RectInt(37, 118, 165, 16),
                UILayout.GetSourceRect(operationalHeader.rectTransform)
            );
            Assert.AreEqual("Destroyed", destroyedHeader.text);
            Assert.AreEqual(
                new RectInt(202, 118, 165, 16),
                UILayout.GetSourceRect(destroyedHeader.rectTransform)
            );
            Assert.IsTrue(FindObject("ResultStandardOperationalColumn").activeSelf);
            Assert.IsTrue(FindObject("ResultStandardDestroyedColumn").activeSelf);
            Assert.IsFalse(FindObject("ResultPersonnelOperationalColumn").activeSelf);
            Assert.IsTrue(FindObject("ResultCapitalShipsButtonImage").activeSelf);
            Assert.IsFalse(FindComponent<Button>("ResultPersonnelButtonImage").interactable);
            Assert.IsTrue(FindObject("ResultFleetFiltersTextField").activeSelf);
            Assert.IsFalse(FindObject("ResultPlanetaryForceHeaderTextField").activeSelf);
            BattleResultItemView operational = FindResultItems("ResultStandardOperationalColumn")
                .Single();
            BattleResultItemView destroyed = FindResultItems("ResultStandardDestroyedColumn")
                .Single();
            Assert.AreEqual("Operational Ship", FindItemText(operational, "NameTextField").text);
            Assert.AreSame(_texture, FindItemImage(operational, "BaseImage").texture);
            Assert.AreSame(_texture, FindItemImage(operational, "WithdrawingOverlayImage").texture);
            Assert.AreSame(_texture, FindItemImage(operational, "DamagedOverlayImage").texture);
            Assert.AreSame(_texture, FindItemImage(operational, "CapturedOverlayImage").texture);
            TextMeshProUGUI operationalName = FindItemText(operational, "NameTextField");
            Assert.AreEqual(14f, operationalName.fontSize);
            Assert.AreEqual(FontStyles.Normal, operationalName.fontStyle);
            Assert.IsFalse(operationalName.GetComponent<Shadow>().enabled);
            Assert.AreEqual("Destroyed Ship", FindItemText(destroyed, "NameTextField").text);
        }

        [Test]
        public void Render_PlanetaryResultDetail_UsesSourceLabelsWithoutFilters()
        {
            BattleAlertResultRenderData result = CreateResult(
                BattleResultPanel.FirstForces,
                BattleResultCategory.Manufacturing,
                planetary: true
            );

            _view.Render(CreateWindowData(BattleAlertWindowMode.Result, null, result));

            TextMeshProUGUI forceHeader = FindText("ResultPlanetaryForceHeaderTextField");
            TextMeshProUGUI tableTitle = FindText("ResultPlanetaryTableTitleTextField");
            TextMeshProUGUI operationalHeader = FindText(
                "ResultPlanetaryOperationalHeaderTextField"
            );
            TextMeshProUGUI destroyedHeader = FindText("ResultPlanetaryDestroyedHeaderTextField");
            Assert.IsFalse(FindObject("ResultFleetFiltersTextField").activeSelf);
            Assert.IsFalse(FindObject("ResultFleetForceHeaderTextField").activeSelf);
            Assert.AreEqual("Alliance Forces", forceHeader.text);
            RectInt headingBounds = UILayout.GetSourceRect(forceHeader.rectTransform);
            RectInt titleBounds = UILayout.GetSourceRect(
                FindText("ResultPlanetaryTitleTextField").rectTransform
            );
            Assert.AreEqual(titleBounds.center.x, headingBounds.center.x);
            Assert.AreEqual(16f, forceHeader.fontSize);
            Assert.AreEqual(FontStyles.Normal, forceHeader.fontStyle);
            Assert.AreEqual("Capital Ships", tableTitle.text);
            Assert.AreEqual(
                new RectInt(39, 100, 343, 17),
                UILayout.GetSourceRect(tableTitle.rectTransform)
            );
            Assert.AreEqual(14f, tableTitle.fontSize);
            Assert.AreEqual(
                new RectInt(37, 118, 165, 16),
                UILayout.GetSourceRect(operationalHeader.rectTransform)
            );
            Assert.AreEqual(
                new RectInt(202, 118, 165, 16),
                UILayout.GetSourceRect(destroyedHeader.rectTransform)
            );
            Assert.AreEqual(
                new RectInt(36, 59, 49, 41),
                UILayout.GetSourceRect(
                    FindComponent<RawImage>("ResultCapitalShipsButtonImage").rectTransform
                )
            );
            Assert.AreEqual(
                new RectInt(348, 59, 49, 41),
                UILayout.GetSourceRect(
                    FindComponent<RawImage>("ResultPersonnelButtonImage").rectTransform
                )
            );
        }

        [Test]
        public void Render_PersonnelResultDetail_UsesPersonnelHeadersAndColumns()
        {
            BattleResultTableRenderData table = new BattleResultTableRenderData(
                new[] { new BattleResultItemRenderData("Luke", _texture) },
                new[] { new BattleResultItemRenderData("No Casualties", null) }
            );
            BattleAlertResultRenderData result = CreateResult(
                BattleResultPanel.SecondForces,
                BattleResultCategory.Personnel,
                table
            );

            _view.Render(CreateWindowData(BattleAlertWindowMode.Result, null, result));

            Assert.IsFalse(FindObject("ResultStandardOperationalColumn").activeSelf);
            Assert.IsFalse(FindObject("ResultStandardDestroyedColumn").activeSelf);
            Assert.IsTrue(FindObject("ResultPersonnelOperationalColumn").activeSelf);
            Assert.IsTrue(FindObject("ResultPersonnelDestroyedColumn").activeSelf);
            Assert.AreEqual("Survivors", FindText("ResultFleetSurvivorsHeaderTextField").text);
            Assert.AreEqual("Captured", FindText("ResultFleetCapturedHeaderTextField").text);
            Assert.AreEqual("Killed", FindText("ResultFleetKilledHeaderTextField").text);
            BattleResultItemView emptyItem = FindResultItems("ResultPersonnelDestroyedColumn")
                .Single();
            Assert.IsFalse(FindItemObject(emptyItem, "NameTextField").activeSelf);
            Assert.IsTrue(FindItemObject(emptyItem, "EmptyTextField").activeSelf);
            TextMeshProUGUI emptyText = FindItemText(emptyItem, "EmptyTextField");
            Assert.AreEqual("No Casualties", emptyText.text);
            Assert.AreEqual(14f, emptyText.fontSize);
            Assert.AreEqual(FontStyles.Normal, emptyText.fontStyle);
            Assert.AreEqual(TextAlignmentOptions.Center, emptyText.alignment);
        }

        [TestCase(BattleResultCategory.CapitalShips, "ResultStandardOperationalColumn")]
        [TestCase(BattleResultCategory.Personnel, "ResultPersonnelOperationalColumn")]
        public void Render_ResultItem_KeepsArtworkAndNameInsideItsRow(
            BattleResultCategory category,
            string column
        )
        {
            _texture.Reinitialize(720, 720);
            BattleResultTableRenderData table = new BattleResultTableRenderData(
                new[] { new BattleResultItemRenderData("Operational unit", _texture) },
                Array.Empty<BattleResultItemRenderData>()
            );
            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Result,
                    null,
                    CreateResult(BattleResultPanel.FirstForces, category, table)
                )
            );

            BattleResultItemView item = FindResultItems(column).Single();
            RectInt artwork = UILayout.GetSourceRect(
                FindItemImage(item, "BaseImage").rectTransform
            );
            RectInt name = UILayout.GetSourceRect(
                FindItemText(item, "NameTextField").rectTransform
            );
            Assert.LessOrEqual(artwork.yMax, name.yMin);
            Assert.LessOrEqual(name.yMax, item.Height);
        }

        [Test]
        public void Render_ResultDetailWithoutTable_HidesResultColumns()
        {
            BattleAlertResultRenderData result = CreateResult(
                BattleResultPanel.FirstForces,
                BattleResultCategory.CapitalShips,
                null
            );

            _view.Render(CreateWindowData(BattleAlertWindowMode.Result, null, result));

            Assert.IsFalse(FindObject("ResultRowsScrollArea").activeSelf);
            Assert.IsFalse(FindObject("ResultStandardOperationalColumn").activeSelf);
            Assert.IsFalse(FindObject("ResultStandardDestroyedColumn").activeSelf);
            Assert.IsFalse(FindObject("ResultPersonnelOperationalColumn").activeSelf);
            Assert.IsFalse(FindObject("ResultPersonnelDestroyedColumn").activeSelf);
        }

        [Test]
        public void Render_SwitchingResultLayouts_HidesCachedItemsFromInactiveLayout()
        {
            BattleResultTableRenderData standardTable = new BattleResultTableRenderData(
                new[] { new BattleResultItemRenderData("Ship", _texture) },
                Array.Empty<BattleResultItemRenderData>()
            );
            BattleResultTableRenderData personnelTable = new BattleResultTableRenderData(
                new[] { new BattleResultItemRenderData("Officer", _texture) },
                Array.Empty<BattleResultItemRenderData>()
            );
            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Result,
                    null,
                    CreateResult(
                        BattleResultPanel.FirstForces,
                        BattleResultCategory.CapitalShips,
                        standardTable
                    )
                )
            );
            BattleResultItemView standardItem = FindResultItems("ResultStandardOperationalColumn")
                .Single();

            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Result,
                    null,
                    CreateResult(
                        BattleResultPanel.FirstForces,
                        BattleResultCategory.Personnel,
                        personnelTable
                    )
                )
            );

            Assert.IsFalse(standardItem.gameObject.activeSelf);
            Assert.AreEqual(
                "Officer",
                FindItemText(
                    FindResultItems("ResultPersonnelOperationalColumn").Single(),
                    "NameTextField"
                ).text
            );
        }

        [Test]
        public void Render_ShorterResultColumns_HidesUnusedCachedItems()
        {
            BattleResultTableRenderData twoItems = new BattleResultTableRenderData(
                new[]
                {
                    new BattleResultItemRenderData("First", _texture),
                    new BattleResultItemRenderData("Second", _texture),
                },
                Array.Empty<BattleResultItemRenderData>()
            );
            BattleResultTableRenderData oneItem = new BattleResultTableRenderData(
                new[] { new BattleResultItemRenderData("Replacement", _texture) },
                Array.Empty<BattleResultItemRenderData>()
            );
            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Result,
                    null,
                    CreateResult(
                        BattleResultPanel.FirstForces,
                        BattleResultCategory.CapitalShips,
                        twoItems
                    )
                )
            );
            BattleResultItemView secondItem = FindResultItems("ResultStandardOperationalColumn")[1];

            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Result,
                    null,
                    CreateResult(
                        BattleResultPanel.FirstForces,
                        BattleResultCategory.CapitalShips,
                        oneItem
                    )
                )
            );

            Assert.IsFalse(secondItem.gameObject.activeSelf);
            Assert.AreEqual(
                "Replacement",
                FindItemText(
                    FindResultItems("ResultStandardOperationalColumn")[0],
                    "NameTextField"
                ).text
            );
        }

        [Test]
        public void Render_ResultRows_LeavesRoomBelowFinalName()
        {
            BattleResultTableRenderData table = new BattleResultTableRenderData(
                new[]
                {
                    new BattleResultItemRenderData("First", _texture),
                    new BattleResultItemRenderData("Second", _texture),
                    new BattleResultItemRenderData("Third", _texture),
                },
                Array.Empty<BattleResultItemRenderData>()
            );

            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Result,
                    null,
                    CreateResult(
                        BattleResultPanel.FirstForces,
                        BattleResultCategory.CapitalShips,
                        table
                    )
                )
            );

            ScrollAreaView scrollArea = FindComponent<ScrollAreaView>("ResultRowsScrollArea");
            BattleResultItemView finalItem = FindResultItems("ResultStandardOperationalColumn")[2];
            TextMeshProUGUI finalName = FindItemText(finalItem, "NameTextField");
            RectInt nameRect = UILayout.GetSourceRect(finalName.rectTransform);
            float requiredHeight =
                UILayout.GetSourceRect(finalItem.transform as RectTransform).y
                + nameRect.y
                + finalName.fontSize;

            Assert.GreaterOrEqual(scrollArea.ContentRoot.rect.height, requiredHeight);
        }

        [Test]
        public void Render_DirectResult_ShowsAuthoredNavigationPrompt()
        {
            BattleAlertResultRenderData result = CreateResult(BattleResultPanel.Direct);

            _view.Render(CreateWindowData(BattleAlertWindowMode.Result, null, result));

            TextMeshProUGUI prompt = FindText("ResultDirectPromptTextField");
            Assert.AreEqual("Victory", prompt.text);
            Assert.AreEqual(
                new RectInt(29, 128, 366, 48),
                UILayout.GetSourceRect(prompt.rectTransform)
            );
            Assert.AreEqual(16f, prompt.fontSize);
            Assert.AreEqual(TextAlignmentOptions.BottomLeft, prompt.alignment);
            Assert.IsFalse(FindObject("ResultSummaryTextField").activeSelf);
        }

        [Test]
        public void Render_DirectResult_ShowsNavigationControls()
        {
            BattleAlertResultRenderData result = CreateResult(BattleResultPanel.Direct);

            _view.Render(CreateWindowData(BattleAlertWindowMode.Result, null, result));

            Assert.IsTrue(FindObject("ResultDirectSectorButtonImage").activeSelf);
            Assert.IsTrue(FindObject("ResultDirectFleetButtonImage").activeSelf);
            Assert.IsFalse(FindObject("ResultCapitalShipsButtonImage").activeSelf);
            Assert.IsFalse(FindObject("ResultRowsScrollArea").activeSelf);
        }

        [Test]
        public void Render_ResultWithUnsupportedCategory_IgnoresCategoryButton()
        {
            BattleResultCategoryRenderData[] categories =
            {
                new BattleResultCategoryRenderData((BattleResultCategory)99, CreateButton(true)),
            };
            BattleAlertResultRenderData result = CreateResult(
                BattleResultPanel.FirstForces,
                categoryButtons: categories
            );

            _view.Render(CreateWindowData(BattleAlertWindowMode.Result, null, result));

            Assert.IsFalse(FindObject("ResultCapitalShipsButtonImage").activeSelf);
        }

        [Test]
        public void PrimaryPanelButton_PressThenClick_RaisesControlBeforeOrderedPanelRequest()
        {
            int pressedCount = 0;
            BattleAlertPanel? requested = null;
            _view.ControlPressed += () => pressedCount++;
            _view.PrimaryPanelRequested += (_, panel) => requested = panel;
            Button button = FindComponent<Button>("SecondForcesButtonImage");
            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Pending,
                    CreatePending(BattleAlertPanel.Summary),
                    null
                )
            );

            Press("SecondForcesButtonImage");

            Assert.AreEqual(1, pressedCount);
            Assert.IsNull(requested);
            button.onClick.Invoke();

            Assert.AreEqual(1, pressedCount);
            Assert.AreEqual(BattleAlertPanel.SecondForces, requested);
        }

        [Test]
        public void CommandButton_Click_RaisesOrderedChoiceRequest()
        {
            BattleAlertChoice? requested = null;
            _view.ChoiceRequested += (_, choice) => requested = choice;
            Button button = FindComponent<Button>("AutoResolveButtonImage");

            button.onClick.Invoke();

            Assert.AreEqual(BattleAlertChoice.AutoResolve, requested);
        }

        [Test]
        public void ResultCategoryButton_Click_RaisesOrderedCategoryRequest()
        {
            BattleResultCategory? requested = null;
            _view.ResultCategoryRequested += (_, category) => requested = category;
            Button button = FindComponent<Button>("ResultTroopsButtonImage");

            button.onClick.Invoke();

            Assert.AreEqual(BattleResultCategory.Troops, requested);
        }

        [Test]
        public void ResultControls_PressThenClick_RaiseControlBeforeSemanticRequests()
        {
            int pressedCount = 0;
            int closeCount = 0;
            int sectorCount = 0;
            int fleetCount = 0;
            _view.ControlPressed += () => pressedCount++;
            _view.CloseRequested += _ => closeCount++;
            _view.OpenSectorRequested += _ => sectorCount++;
            _view.OpenFleetRequested += _ => fleetCount++;
            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Result,
                    null,
                    CreateResult(BattleResultPanel.Direct)
                )
            );
            string[] buttonNames =
            {
                "ResultCloseButtonImage",
                "ResultDirectSectorButtonImage",
                "ResultDirectFleetButtonImage",
            };

            foreach (string buttonName in buttonNames)
                Press(buttonName);

            Assert.AreEqual(3, pressedCount);
            Assert.AreEqual(0, closeCount);
            Assert.AreEqual(0, sectorCount);
            Assert.AreEqual(0, fleetCount);

            foreach (string buttonName in buttonNames)
                FindComponent<Button>(buttonName).onClick.Invoke();

            Assert.AreEqual(3, pressedCount);
            Assert.AreEqual(1, closeCount);
            Assert.AreEqual(1, sectorCount);
            Assert.AreEqual(1, fleetCount);
        }

        [Test]
        public void ChildViews_NullRenderData_ThrowArgumentNullException()
        {
            BattleAlertRowView rowTemplate = _viewObject
                .GetComponentsInChildren<BattleAlertRowView>(true)
                .Single(row => row.name == "RowTemplate");
            BattleResultItemView[] itemTemplates = _viewObject
                .GetComponentsInChildren<BattleResultItemView>(true)
                .Where(item => item.name.EndsWith("ItemTemplate", StringComparison.Ordinal))
                .ToArray();

            Assert.Throws<ArgumentNullException>(() => rowTemplate.Render(null));
            Assert.AreEqual(2, itemTemplates.Length);
            Assert.Throws<ArgumentNullException>(() => itemTemplates[0].Render(null));
            Assert.Throws<ArgumentNullException>(() => itemTemplates[1].Render(null));
        }

        [TestCase("ResultStandardItemTemplate")]
        [TestCase("ResultPersonnelItemTemplate")]
        public void Render_CustomArtworkThenDefault_RestoresResultTemplateLayering(string name)
        {
            BattleResultItemView item = _viewObject
                .GetComponentsInChildren<BattleResultItemView>(true)
                .Single(view => view.name == name);
            Transform imageParent = FindItemImage(item, "BaseImage").transform.parent;
            string[] original = imageParent.Cast<Transform>().Select(child => child.name).ToArray();
            RectInt slot = item.GetArtworkRect(new Vector2Int(_texture.width, _texture.height));
            item.Render(
                new BattleResultItemRenderData(
                    "Custom",
                    _texture,
                    _texture,
                    _texture,
                    _texture,
                    new[]
                    {
                        GameplayArtworkLayer.Captured,
                        GameplayArtworkLayer.Damage,
                        GameplayArtworkLayer.Travel,
                        GameplayArtworkLayer.Entity,
                    }
                )
            );

            Assert.Less(
                FindItemImage(item, "DamagedOverlayImage").transform.GetSiblingIndex(),
                FindItemImage(item, "BaseImage").transform.GetSiblingIndex()
            );
            Assert.AreEqual(
                slot,
                item.GetArtworkRect(new Vector2Int(_texture.width, _texture.height))
            );

            item.Render(
                new BattleResultItemRenderData("Default", _texture, _texture, _texture, _texture)
            );

            CollectionAssert.AreEqual(
                original,
                imageParent.Cast<Transform>().Select(child => child.name)
            );
        }

        [Test]
        public void OnDestroy_InitializedView_UnbindsControlsAndRaisesDestroyedEvent()
        {
            BattleAlertWindowView destroyed = null;
            int controlCount = 0;
            int panelRequestCount = 0;
            _view.Destroyed += view => destroyed = view;
            _view.ControlPressed += () => controlCount++;
            _view.PrimaryPanelRequested += (_, _) => panelRequestCount++;
            Button button = FindComponent<Button>("SummaryButtonImage");
            _view.Render(
                CreateWindowData(
                    BattleAlertWindowMode.Pending,
                    CreatePending(BattleAlertPanel.Summary),
                    null
                )
            );

            UIComponentTestHelper.InvokeLifecycle(_view, "OnDestroy");
            Press("SummaryButtonImage");
            button.onClick.Invoke();

            Assert.AreSame(_view, destroyed);
            Assert.AreEqual(0, controlCount);
            Assert.AreEqual(0, panelRequestCount);
        }

        /// <summary>
        /// Creates window data.
        /// </summary>
        /// <param name="mode">The mode.</param>
        /// <param name="pending">The pending.</param>
        /// <param name="result">The result.</param>
        /// <returns>The created window data.</returns>
        private BattleAlertWindowRenderData CreateWindowData(
            BattleAlertWindowMode mode,
            BattleAlertPendingRenderData pending,
            BattleAlertResultRenderData result
        )
        {
            return new BattleAlertWindowRenderData(
                mode,
                21,
                34,
                _texture,
                _texture,
                Color.yellow,
                CreateViewButtons(mode),
                pending,
                result
            );
        }

        /// <summary>
        /// Creates pending.
        /// </summary>
        /// <param name="panel">The panel.</param>
        /// <param name="rows">The rows.</param>
        /// <returns>The created pending.</returns>
        private BattleAlertPendingRenderData CreatePending(
            BattleAlertPanel panel,
            BattleAlertRowRenderData[] rows = null
        )
        {
            BattleAlertButtonRenderData[] buttons =
            {
                CreateButton(true),
                CreateButton(false),
                CreateButton(true),
            };
            return new BattleAlertPendingRenderData(
                panel,
                "Battle at Corellia",
                "Friendly Forces",
                "The battle is pending.",
                rows ?? Array.Empty<BattleAlertRowRenderData>(),
                buttons
            );
        }

        /// <summary>
        /// Creates result.
        /// </summary>
        /// <param name="panel">The panel.</param>
        /// <param name="category">The category.</param>
        /// <param name="table">The table.</param>
        /// <param name="planetary">Whether planetary.</param>
        /// <param name="categoryButtons">The category buttons.</param>
        /// <param name="summary">The result summary.</param>
        /// <returns>The created result.</returns>
        private BattleAlertResultRenderData CreateResult(
            BattleResultPanel panel,
            BattleResultCategory category = BattleResultCategory.CapitalShips,
            BattleResultTableRenderData table = null,
            bool planetary = false,
            BattleResultCategoryRenderData[] categoryButtons = null,
            string summary = "Victory"
        )
        {
            string[] headers =
                category == BattleResultCategory.Personnel
                    ? new[] { "Survivors", "Captured", "Killed" }
                    : new[] { "Operational", "Destroyed" };
            BattleResultCategory[] categoryOrder = planetary
                ? BattleResultCategoryCatalog.Ordered.ToArray()
                : new[]
                {
                    BattleResultCategory.CapitalShips,
                    BattleResultCategory.Starfighters,
                    BattleResultCategory.Troops,
                    BattleResultCategory.Personnel,
                };
            int[] categoryXs = planetary
                ? new[] { 36, 98, 160, 222, 284, 348 }
                : new[] { 130, 179, 228, 277 };
            BattleResultCategoryRenderData[] renderedCategories = categoryOrder
                .Select(
                    (value, index) =>
                        new BattleResultCategoryRenderData(
                            value,
                            CreateButton(index != 3, new RectInt(categoryXs[index], 59, 49, 41))
                        )
                )
                .ToArray();
            return new BattleAlertResultRenderData(
                panel,
                category,
                "Battle at Corellia",
                summary,
                CreateButton(true),
                "Alliance Forces",
                Color.green,
                category == BattleResultCategory.Personnel ? "Personnel" : "Capital Ships",
                headers,
                categoryButtons ?? renderedCategories,
                planetary,
                CreateButtons(2),
                table
            );
        }

        /// <summary>
        /// Creates view buttons.
        /// </summary>
        /// <param name="mode">The mode.</param>
        /// <returns>The created view buttons.</returns>
        private BattleAlertButtonRenderData[] CreateViewButtons(BattleAlertWindowMode mode)
        {
            int[] yPositions =
                mode == BattleAlertWindowMode.Result
                    ? new[] { 88, 141, 196, 250 }
                    : new[] { 21, 81, 141, 201 };
            return yPositions
                .Select(y => CreateButton(true, new RectInt(418, y, 41, 41)))
                .ToArray();
        }

        /// <summary>
        /// Creates buttons.
        /// </summary>
        /// <param name="count">The count.</param>
        /// <returns>The created buttons.</returns>
        private BattleAlertButtonRenderData[] CreateButtons(int count)
        {
            return Enumerable.Range(0, count).Select(_ => CreateButton(true)).ToArray();
        }

        /// <summary>
        /// Creates button.
        /// </summary>
        /// <param name="interactable">Whether interactable.</param>
        /// <param name="bounds">The bounds.</param>
        /// <returns>The created button.</returns>
        private BattleAlertButtonRenderData CreateButton(bool interactable, RectInt? bounds = null)
        {
            return new BattleAlertButtonRenderData(interactable, _texture, _texture, bounds);
        }

        /// <summary>
        /// Finds rows.
        /// </summary>
        /// <returns>The matching rows.</returns>
        private BattleAlertRowView[] FindRows()
        {
            return _viewObject
                .GetComponentsInChildren<BattleAlertRowView>(true)
                .Where(row => row.name.StartsWith("BattleAlertRow", StringComparison.Ordinal))
                .OrderBy(row => row.name)
                .ToArray();
        }

        /// <summary>
        /// Finds result items.
        /// </summary>
        /// <param name="columnName">The column name.</param>
        /// <returns>The matching result items.</returns>
        private BattleResultItemView[] FindResultItems(string columnName)
        {
            Transform column = FindObject(columnName).transform;
            return column
                .GetComponentsInChildren<BattleResultItemView>(true)
                .Where(item =>
                    item.name.StartsWith("BattleResultTableItem", StringComparison.Ordinal)
                )
                .OrderBy(item => UILayout.GetSourceRect(item.transform as RectTransform).y)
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
            return _viewObject
                .GetComponentsInChildren<T>(true)
                .Single(component => component.name == objectName);
        }

        /// <summary>
        /// Executes press.
        /// </summary>
        /// <param name="objectName">The object name.</param>
        private void Press(string objectName)
        {
            FindComponent<RawImagePressVisual>(objectName)
                .OnPointerDown(
                    new PointerEventData(null) { button = PointerEventData.InputButton.Left }
                );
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

        /// <summary>
        /// Finds object.
        /// </summary>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching object.</returns>
        private GameObject FindObject(string objectName)
        {
            return _viewObject
                .GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == objectName)
                .gameObject;
        }

        /// <summary>
        /// Finds item image.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching item image.</returns>
        private static RawImage FindItemImage(BattleResultItemView item, string objectName)
        {
            return item.GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == objectName);
        }

        /// <summary>
        /// Finds item object.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching item object.</returns>
        private static GameObject FindItemObject(BattleResultItemView item, string objectName)
        {
            return item.GetComponentsInChildren<Transform>(true)
                .Single(transform => transform.name == objectName)
                .gameObject;
        }

        /// <summary>
        /// Finds item text.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching item text.</returns>
        private static TextMeshProUGUI FindItemText(BattleResultItemView item, string objectName)
        {
            return item.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == objectName);
        }

        /// <summary>
        /// Finds row image.
        /// </summary>
        /// <param name="row">The row.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching row image.</returns>
        private static RawImage FindRowImage(BattleAlertRowView row, string objectName)
        {
            return row.GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == objectName);
        }

        /// <summary>
        /// Finds row object.
        /// </summary>
        /// <param name="row">The row.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching row object.</returns>
        private static GameObject FindRowObject(BattleAlertRowView row, string objectName)
        {
            return row.GetComponentsInChildren<Transform>(true)
                .Single(transform => transform.name == objectName)
                .gameObject;
        }

        /// <summary>
        /// Finds row text.
        /// </summary>
        /// <param name="row">The row.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching row text.</returns>
        private static TextMeshProUGUI FindRowText(BattleAlertRowView row, string objectName)
        {
            return row.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == objectName);
        }
    }
}
