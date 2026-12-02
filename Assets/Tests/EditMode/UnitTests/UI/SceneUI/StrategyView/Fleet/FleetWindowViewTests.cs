using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.SceneGraph;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Fleet
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class FleetWindowViewTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/StrategyView/FleetWindow.prefab";

        private Texture2D _backgroundTexture;
        private Texture2D _texture;
        private FleetWindowView _view;
        private GameObject _viewObject;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _viewObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _view = _viewObject.GetComponent<FleetWindowView>();
            _backgroundTexture = new Texture2D(90, 45);
            _texture = new Texture2D(90, 45);
            UIComponentTestHelper.InvokeLifecycle(_view, "Awake");
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_backgroundTexture);
            UnityEngine.Object.DestroyImmediate(_texture);
            UnityEngine.Object.DestroyImmediate(_viewObject);
        }

        [Test]
        public void Render_NullData_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _view.Render(null));
        }

        [Test]
        public void Render_SelectedFleet_AppliesListBannerTabsCapacityAndDetails()
        {
            FleetWindowRenderData data = CreateRenderData(
                true,
                new[] { CreateFleetRow("First Fleet", true), CreateFleetRow("Second Fleet") },
                new[] { CreateDetailItem("First Ship", true), CreateDetailItem("Second Ship") }
            );

            _view.Render(data);

            RectInt windowRect = UILayout.GetSourceRect(_view.transform as RectTransform);
            Assert.AreEqual(17, windowRect.x);
            Assert.AreEqual(29, windowRect.y);
            Assert.AreSame(_texture, FindComponent<RawImage>("TitleImage").texture);
            Assert.AreEqual("Corellia", FindComponent<TextMeshProUGUI>("CaptionTextField").text);
            Assert.AreSame(_texture, FindComponent<RawImage>("DetailBackgroundImage").texture);
            FleetListRowView[] rows = FindFleetRows();
            Assert.AreEqual(2, rows.Length);
            Assert.AreEqual("First Fleet", rows[0].NameTextField.text);
            Assert.IsTrue(FindRowObject(rows[0], "SelectionImage").activeSelf);
            Assert.IsTrue(FindRowObject(rows[0], "EnrouteOverlayImage").activeSelf);
            Assert.IsTrue(FindRowObject(rows[0], "DamagedOverlayImage").activeSelf);
            Assert.IsTrue(FindRowObject(rows[0], "StarfighterBadgeImage").activeSelf);
            Assert.IsTrue(FindRowObject(rows[0], "TroopBadgeImage").activeSelf);
            Assert.IsTrue(FindRowObject(rows[0], "PersonnelBadgeImage").activeSelf);
            Assert.AreSame(_texture, FindComponent<RawImage>("BannerImage").texture);
            Assert.IsTrue(FindObject("BannerEnrouteOverlayImage").activeSelf);
            Assert.IsTrue(FindObject("BannerDamagedOverlayImage").activeSelf);
            Assert.AreEqual(
                "First Fleet",
                FindComponent<TextMeshProUGUI>("FleetNameTextField").text
            );
            Assert.AreEqual("2", FindComponent<TextMeshProUGUI>("CapacityLeftTextField").text);
            Assert.AreEqual("6", FindComponent<TextMeshProUGUI>("CapacityRightTextField").text);
            Assert.IsTrue(FindObject("CapitalShipsTabButtonImage").activeSelf);
            StrategyUnitCardView[] items = FindDetailItems();
            Assert.AreEqual(2, items.Length);
            Assert.AreEqual("First Ship", items[0].NameTextField.text);
        }

        [Test]
        public void ApplyLayout_NarrowUnitList_KeepsTheWholeDetailCardInTheViewport()
        {
            _view.ApplyLayout(
                new FleetWindowLayout
                {
                    UnitListArea = new SourceRectLayout
                    {
                        X = 104,
                        Y = 125,
                        Width = 60,
                        Height = 166,
                    },
                }
            );
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Fleet", true) },
                    new[] { CreateDetailItem("Ship") }
                )
            );

            ScrollAreaView scroll = FindComponent<ScrollAreaView>("DetailItemsScrollArea");
            RectInt card = FindDetailItems().Single().GetSelectionBounds();
            Assert.LessOrEqual(card.xMax, scroll.ViewportWidth);
        }

        [Test]
        public void ApplyLayout_BannerBoundsChange_AllLayersMoveAndReturnToTheirDefaults()
        {
            RectTransform[] layers =
            {
                FindComponent<RawImage>("BannerImage").rectTransform,
                FindComponent<RawImage>("BannerEnrouteOverlayImage").rectTransform,
                FindComponent<RawImage>("BannerDamagedOverlayImage").rectTransform,
            };
            RectInt[] authored = layers.Select(UILayout.GetSourceRect).ToArray();
            RectInt bounds = new RectInt(120, 48, 75, 32);

            _view.ApplyLayout(
                new FleetWindowLayout
                {
                    BannerArea = new SourceRectLayout
                    {
                        X = bounds.x,
                        Y = bounds.y,
                        Width = bounds.width,
                        Height = bounds.height,
                    },
                }
            );

            foreach (RectTransform layer in layers)
                Assert.AreEqual(bounds, UILayout.GetSourceRect(layer));

            _view.ApplyLayout(null);

            CollectionAssert.AreEqual(authored, layers.Select(UILayout.GetSourceRect));
        }

        [Test]
        public void Render_TreeConnector_DrawsTwoContinuousSegments()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[]
                    {
                        CreateFleetRow(
                            "Capital Ship",
                            showTreeBranch: true,
                            treeHasHorizontalBranch: true,
                            treeContinuesAbove: true
                        ),
                    },
                    Array.Empty<StrategyUnitCardRenderData>()
                )
            );
            FleetTreeConnectorView connector = FindRowObject(
                    FindFleetRows().Single(),
                    "TreeConnectorView"
                )
                .GetComponent<FleetTreeConnectorView>();
            Mesh mesh = null;
            try
            {
                connector.Rebuild(CanvasUpdate.PreRender);
                mesh = connector.canvasRenderer.GetMesh();

                Assert.AreEqual(8, mesh.vertexCount);
                Assert.AreEqual(2f, mesh.vertices.Min(vertex => vertex.x));
                Assert.AreEqual(6f, mesh.vertices.Max(vertex => vertex.x));
            }
            finally
            {
                if (mesh != null)
                    UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void Render_NoSelectedFleet_HidesSelectedFleetPresentationAndDetailItems()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("First Fleet") },
                    new[] { CreateDetailItem("Ship") }
                )
            );
            StrategyUnitCardView detailItem = FindDetailItems().Single();

            _view.Render(
                CreateRenderData(
                    false,
                    new[] { CreateFleetRow("First Fleet") },
                    Array.Empty<StrategyUnitCardRenderData>()
                )
            );

            Assert.IsFalse(FindObject("BannerImage").activeSelf);
            Assert.IsFalse(FindObject("DetailBackgroundImage").activeSelf);
            Assert.IsFalse(FindObject("FleetNameTextField").activeSelf);
            Assert.IsFalse(FindObject("CapacityLeftTextField").activeSelf);
            Assert.IsFalse(FindObject("CapacityRightTextField").activeSelf);
            Assert.IsFalse(FindObject("Tabs").activeSelf);
            Assert.IsFalse(detailItem.gameObject.activeSelf);
        }

        [Test]
        public void Render_SelectedFleetAfterNoSelection_ShowsEveryTab()
        {
            _view.Render(
                CreateRenderData(
                    false,
                    new[] { CreateFleetRow("First Fleet") },
                    Array.Empty<StrategyUnitCardRenderData>()
                )
            );

            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("First Fleet") },
                    Array.Empty<StrategyUnitCardRenderData>()
                )
            );

            Assert.IsTrue(FindObject("CapitalShipsTabButtonImage").activeSelf);
            Assert.IsTrue(FindObject("StarfightersTabButtonImage").activeSelf);
            Assert.IsTrue(FindObject("RegimentsTabButtonImage").activeSelf);
            Assert.IsTrue(FindObject("PersonnelTabButtonImage").activeSelf);
        }

        [Test]
        public void Render_SelectedFleetWithoutCapacity_HidesCapacityFields()
        {
            FleetWindowRenderData data = CreateRenderData(
                true,
                new[] { CreateFleetRow("Fleet") },
                Array.Empty<StrategyUnitCardRenderData>(),
                false
            );

            _view.Render(data);

            Assert.IsFalse(FindObject("CapacityLeftTextField").activeSelf);
            Assert.IsFalse(FindObject("CapacityRightTextField").activeSelf);
        }

        [Test]
        public void Render_ShorterCollections_HidesUnusedCachedRowsAndDetailItems()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("First"), CreateFleetRow("Second") },
                    new[] { CreateDetailItem("First"), CreateDetailItem("Second") }
                )
            );
            FleetListRowView secondRow = FindFleetRows()[1];
            StrategyUnitCardView secondItem = FindDetailItems()[1];

            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Replacement") },
                    new[] { CreateDetailItem("Replacement") }
                )
            );

            Assert.IsFalse(secondRow.gameObject.activeSelf);
            Assert.IsFalse(secondItem.gameObject.activeSelf);
            Assert.AreEqual("Replacement", FindFleetRows()[0].NameTextField.text);
            Assert.AreEqual("Replacement", FindDetailItems()[0].NameTextField.text);
        }

        [Test]
        public void RenderDetailSelection_WhenSelectionChanges_UpdatesFrameAndNameColor()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Fleet") },
                    new[] { CreateDetailItem("Ship") }
                )
            );
            StrategyUnitCardView item = FindDetailItems().Single();

            _view.RenderDetailSelection(new[] { 0 }, _texture, Color.red, Color.white);

            Assert.IsTrue(FindCardObject(item, "SelectionImage").activeSelf);
            Assert.AreEqual((Color32)Color.red, (Color32)item.NameTextField.color);

            _view.RenderDetailSelection(Array.Empty<int>(), _texture, Color.red, Color.white);

            Assert.IsFalse(FindCardObject(item, "SelectionImage").activeSelf);
            Assert.AreEqual((Color32)Color.white, (Color32)item.NameTextField.color);
        }

        [Test]
        public void Render_InvalidTabCount_ThrowsArgumentException()
        {
            FleetWindowRenderData data = CreateRenderData(
                true,
                Array.Empty<FleetListRowRenderData>(),
                Array.Empty<StrategyUnitCardRenderData>(),
                true,
                Array.Empty<FleetWindowTabRenderData>()
            );

            Assert.Throws<ArgumentException>(() => _view.Render(data));
        }

        [Test]
        public void Render_InvalidTabOrder_ThrowsArgumentException()
        {
            FleetWindowTabRenderData[] tabs = CreateTabs();
            tabs[0] = new FleetWindowTabRenderData(FleetWindowTab.Starfighters, _texture, _texture);
            FleetWindowRenderData data = CreateRenderData(
                true,
                Array.Empty<FleetListRowRenderData>(),
                Array.Empty<StrategyUnitCardRenderData>(),
                true,
                tabs
            );

            Assert.Throws<ArgumentException>(() => _view.Render(data));
        }

        [Test]
        public void Render_FleetRowRename_SubmitEmitsTrimmedValueAndRestoresLabel()
        {
            string submitted = null;
            _view.RenameSubmitted += (_, value) => submitted = value;
            FleetWindowRenderData data = CreateRenderData(
                true,
                new[] { CreateFleetRow("Fleet") },
                new[] { CreateDetailItem("Ship") },
                true,
                null,
                0,
                -1,
                "Fleet"
            );

            _view.Render(data);
            TMP_InputField input = _viewObject.GetComponentInChildren<TMP_InputField>(true);
            FleetListRowView row = FindFleetRows().Single();
            input.SetTextWithoutNotify("  Renamed Fleet  ");
            input.onSubmit.Invoke(input.text);

            Assert.AreEqual("Renamed Fleet", submitted);
            Assert.IsFalse(input.gameObject.activeSelf);
            Assert.IsTrue(row.NameTextField.enabled);
        }

        [Test]
        public void Render_ExpandedCapitalShipRename_UsesFlattenedFleetRow()
        {
            FleetWindowRenderData data = CreateRenderData(
                true,
                new[]
                {
                    CreateFleetRow("Fleet"),
                    CreateFleetRow("Capital Ship", isCapitalShip: true),
                },
                Array.Empty<StrategyUnitCardRenderData>(),
                true,
                null,
                1,
                -1,
                "Capital Ship"
            );

            _view.Render(data);

            TMP_InputField input = _viewObject.GetComponentInChildren<TMP_InputField>(true);
            FleetListRowView[] rows = FindFleetRows();
            Assert.IsTrue(input.gameObject.activeSelf);
            Assert.IsTrue(rows[0].NameTextField.enabled);
            Assert.IsFalse(rows[1].NameTextField.enabled);
        }

        [Test]
        public void Render_DetailItemRename_EndEditEmitsCancellationAndRestoresLabel()
        {
            int cancelledCount = 0;
            _view.RenameCancelled += _ => cancelledCount++;
            FleetWindowRenderData data = CreateRenderData(
                true,
                new[] { CreateFleetRow("Fleet") },
                new[] { CreateDetailItem("Ship") },
                true,
                null,
                -1,
                0,
                "Ship"
            );

            _view.Render(data);
            TMP_InputField input = _viewObject.GetComponentInChildren<TMP_InputField>(true);
            StrategyUnitCardView item = FindDetailItems().Single();
            input.onEndEdit.Invoke(input.text);

            Assert.AreEqual(1, cancelledCount);
            Assert.IsFalse(input.gameObject.activeSelf);
            Assert.IsTrue(item.NameTextField.enabled);
        }

        [Test]
        public void Render_RemovedRenameTarget_EndsPresentationWithoutSubmitting()
        {
            int submittedCount = 0;
            int cancelledCount = 0;
            _view.RenameSubmitted += (_, _) => submittedCount++;
            _view.RenameCancelled += _ => cancelledCount++;
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Fleet") },
                    Array.Empty<StrategyUnitCardRenderData>(),
                    true,
                    null,
                    0,
                    -1,
                    "Fleet"
                )
            );

            _view.Render(
                CreateRenderData(
                    true,
                    Array.Empty<FleetListRowRenderData>(),
                    Array.Empty<StrategyUnitCardRenderData>()
                )
            );

            Assert.AreEqual(0, submittedCount);
            Assert.AreEqual(0, cancelledCount);
            Assert.IsFalse(
                _viewObject.GetComponentInChildren<TMP_InputField>(true).gameObject.activeSelf
            );
        }

        [Test]
        public void OnPointerClick_PrimaryThenSecondaryClick_RaisesOnlyPrimarySurfaceEvent()
        {
            PointerEventData received = null;
            int clickCount = 0;
            _view.SurfaceClicked += (_, eventData) =>
            {
                clickCount++;
                received = eventData;
            };
            PointerEventData leftClick = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
            };
            PointerEventData rightClick = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Right,
            };

            _view.OnPointerClick(leftClick);
            _view.OnPointerClick(rightClick);
            _view.OnPointerClick(null);

            Assert.AreEqual(1, clickCount);
            Assert.AreSame(leftClick, received);
        }

        [Test]
        public void AuthoredTabButton_Click_RaisesSemanticTabRequest()
        {
            FleetWindowTab? requested = null;
            _view.TabRequested += (_, tab) => requested = tab;
            Button personnelButton = FindComponent<Button>("PersonnelTabButtonImage");

            personnelButton.onClick.Invoke();

            Assert.AreEqual(FleetWindowTab.Personnel, requested);
        }

        [Test]
        public void FleetRowGestures_RenderedRow_RaiseIndexedSemanticEvents()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Fleet") },
                    Array.Empty<StrategyUnitCardRenderData>()
                )
            );
            FleetListRowView row = FindFleetRows().Single();
            UIComponentTestHelper.InvokeLifecycle(row, "Awake");
            int pressedIndex = -1;
            int releasedIndex = -1;
            int droppedIndex = -1;
            int doubleClickedIndex = -1;
            _view.FleetRowPressed += (_, index, _) => pressedIndex = index;
            _view.FleetRowReleased += (_, index, _) => releasedIndex = index;
            _view.FleetRowDropped += (_, index, _) => droppedIndex = index;
            _view.FleetRowDoubleClicked += (_, index, _) => doubleClickedIndex = index;
            UIPointerGestureRelay relay = row.GetComponent<UIPointerGestureRelay>();
            PointerEventData eventData = CreateDoubleClickEvent();

            relay.OnPointerDown(eventData);
            relay.OnPointerClick(eventData);
            relay.OnDrop(eventData);

            Assert.AreEqual(0, pressedIndex);
            Assert.AreEqual(0, releasedIndex);
            Assert.AreEqual(0, droppedIndex);
            Assert.AreEqual(0, doubleClickedIndex);
        }

        [Test]
        public void DetailItemGestures_RenderedItem_RaiseIndexedSemanticEvents()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Fleet") },
                    new[] { CreateDetailItem("Ship", true) }
                )
            );
            StrategyUnitCardView item = FindDetailItems().Single();
            UIComponentTestHelper.InvokeLifecycle(item, "Awake");
            int pressedIndex = -1;
            int releasedIndex = -1;
            int droppedIndex = -1;
            int doubleClickedIndex = -1;
            _view.DetailItemPressed += (_, index, _) => pressedIndex = index;
            _view.DetailItemReleased += (_, index, _) => releasedIndex = index;
            _view.DetailItemDropped += (_, index, _) => droppedIndex = index;
            _view.DetailItemDoubleClicked += (_, index, _) => doubleClickedIndex = index;
            UIPointerGestureRelay relay = item.GetComponent<UIPointerGestureRelay>();
            PointerEventData eventData = CreateDoubleClickEvent();

            relay.OnPointerDown(eventData);
            relay.OnPointerClick(eventData);
            relay.OnDrop(eventData);

            Assert.AreEqual(0, pressedIndex);
            Assert.AreEqual(0, releasedIndex);
            Assert.AreEqual(0, droppedIndex);
            Assert.AreEqual(0, doubleClickedIndex);
        }

        [Test]
        public void ScrollGestures_BothScrollAreas_RaiseTheirDestinationEvents()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Fleet") },
                    new[] { CreateDetailItem("Ship") }
                )
            );
            PointerEventData eventData = new PointerEventData(null);
            int draggedCount = 0;
            int endedCount = 0;
            int destinationDropCount = 0;
            int fleetListDropCount = 0;
            _view.ScrollDragged += (_, _) => draggedCount++;
            _view.ScrollDragEnded += (_, _) => endedCount++;
            _view.FleetDestinationDropped += (_, _) => destinationDropCount++;
            _view.FleetListDropped += (_, _) => fleetListDropCount++;
            ScrollAreaView fleetScrollArea = FindFleetRows()[0]
                .GetComponentInParent<ScrollAreaView>();
            ScrollAreaView detailScrollArea = FindDetailItems()[0]
                .GetComponentInParent<ScrollAreaView>();

            fleetScrollArea.RelayDrag(eventData);
            fleetScrollArea.RelayDragEnd(eventData);
            fleetScrollArea.RelayDrop(eventData);
            detailScrollArea.RelayDrag(eventData);
            detailScrollArea.RelayDragEnd(eventData);
            detailScrollArea.RelayDrop(eventData);

            Assert.AreEqual(2, draggedCount);
            Assert.AreEqual(2, endedCount);
            Assert.AreEqual(1, destinationDropCount);
            Assert.AreEqual(1, fleetListDropCount);
        }

        [Test]
        public void TabDrops_AllAuthoredTabs_RaiseDetailDestinationEvent()
        {
            PointerEventData eventData = new PointerEventData(null);
            int dropCount = 0;
            _view.FleetDestinationDropped += (_, value) =>
            {
                Assert.AreSame(eventData, value);
                dropCount++;
            };
            UIPointerGestureRelay[] tabRelays = _view
                .GetComponentsInChildren<UIPointerGestureRelay>(true)
                .Where(relay => relay.name.EndsWith("TabButtonImage", StringComparison.Ordinal))
                .ToArray();

            foreach (UIPointerGestureRelay relay in tabRelays)
                relay.OnDrop(eventData);

            Assert.AreEqual(FleetWindowRenderData.TabCount, tabRelays.Length);
            Assert.AreEqual(FleetWindowRenderData.TabCount, dropCount);
        }

        [Test]
        public void WindowBackgroundDrop_Default_RoutesToFleetDestination()
        {
            PointerEventData eventData = new PointerEventData(null);
            PointerEventData received = null;
            _view.FleetDestinationDropped += (_, value) => received = value;
            RawImage background = _view.transform.Find("BackgroundImage").GetComponent<RawImage>();
            _viewObject.SetActive(true);

            GameObject handler = ExecuteEvents.ExecuteHierarchy(
                background.gameObject,
                eventData,
                ExecuteEvents.dropHandler
            );

            Assert.AreSame(_view.gameObject, handler);
            Assert.AreSame(eventData, received);
            Assert.IsTrue(background.raycastTarget);
            Assert.AreEqual(
                UILayout.GetSourceRect(_view.transform as RectTransform),
                UILayout.GetSourceRect(background.rectTransform)
            );
        }

        [Test]
        public void SelectionQueries_RenderedRowsAndItems_ResolveSemanticIndexes()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Fleet") },
                    new[] { CreateDetailItem("Ship") }
                )
            );
            FleetListRowView row = FindFleetRows().Single();
            StrategyUnitCardView item = FindDetailItems().Single();
            PointerEventData rowEvent = CreateRaycastEvent(row.gameObject);
            PointerEventData itemEvent = CreateRaycastEvent(item.gameObject);

            bool foundRow = _view.TryGetFleetRowIndex(rowEvent, out int rowIndex);
            bool foundItem = _view.TryGetDetailItemIndex(itemEvent, out int itemIndex);
            bool rowSelection = _view.IsSelectionItemClick(rowEvent);
            bool itemSelection = _view.IsSelectionItemClick(itemEvent);
            bool missingSelection = _view.IsSelectionItemClick(null);

            Assert.IsTrue(foundRow);
            Assert.AreEqual(0, rowIndex);
            Assert.IsTrue(foundItem);
            Assert.AreEqual(0, itemIndex);
            Assert.IsTrue(rowSelection);
            Assert.IsTrue(itemSelection);
            Assert.IsFalse(missingSelection);
        }

        [Test]
        public void FleetRowContainsDragSource_RowLabelRaycast_ReturnsTrue()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Fleet") },
                    new[] { CreateDetailItem("Ship") }
                )
            );
            FleetListRowView row = FindFleetRows().Single();
            PointerEventData eventData = CreateRaycastEvent(row.NameTextField.gameObject);
            eventData.pointerPressRaycast = eventData.pointerCurrentRaycast;

            bool contains = _view.FleetRowContainsDragSource(0, eventData);

            Assert.IsTrue(contains);
        }

        [Test]
        public void DragPreview_MultipleFleetAndDetailItems_PreservesSourceSpacing()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("First Fleet"), CreateFleetRow("Second Fleet") },
                    new[] { CreateDetailItem("First Ship"), CreateDetailItem("Second Ship") }
                )
            );

            bool fleetPreviewCreated = _view.TryCreateFleetDragPreview(
                new[] { 0, 1 },
                100,
                120,
                out DragPreview fleetPreview
            );
            bool detailPreviewCreated = _view.TryCreateDetailDragPreview(
                new[] { 0, 1 },
                100,
                120,
                out DragPreview detailPreview
            );
            bool missingPreviewCreated = _view.TryCreateFleetDragPreview(
                Array.Empty<int>(),
                0,
                0,
                out DragPreview missingPreview
            );

            Assert.IsTrue(fleetPreviewCreated);
            Assert.AreSame(_texture, fleetPreview.Texture);
            Assert.AreEqual(2, fleetPreview.Images.Count);
            Assert.IsTrue(detailPreviewCreated);
            Assert.AreSame(_texture, detailPreview.Texture);
            Assert.AreEqual(2, detailPreview.Images.Count);

            FleetListRowView[] rows = FindFleetRows();
            RectInt firstRowRect = UILayout.GetSourceRect(rows[0].transform as RectTransform);
            RectInt secondRowRect = UILayout.GetSourceRect(rows[1].transform as RectTransform);
            Assert.AreEqual(
                secondRowRect.y - firstRowRect.y,
                fleetPreview.Images[1].Bounds.y - fleetPreview.Images[0].Bounds.y
            );

            StrategyUnitCardView[] items = FindDetailItems();
            RectInt firstItemRect = UILayout.GetSourceRect(items[0].transform as RectTransform);
            RectInt secondItemRect = UILayout.GetSourceRect(items[1].transform as RectTransform);
            Assert.AreEqual(
                secondItemRect.x - firstItemRect.x,
                detailPreview.Images[1].Bounds.x - detailPreview.Images[0].Bounds.x
            );
            Assert.AreEqual(
                secondItemRect.y - firstItemRect.y,
                detailPreview.Images[1].Bounds.y - detailPreview.Images[0].Bounds.y
            );

            Assert.IsFalse(missingPreviewCreated);
            Assert.IsNull(missingPreview);
            Assert.IsFalse(_view.FleetRowContainsDragSource(-1, null));
            Assert.IsFalse(_view.DetailItemContainsDragSource(-1, null));
        }

        [Test]
        public void DetailDragPreview_CardBackgroundAndEntity_PreserveTheirRenderedLayering()
        {
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Fleet") },
                    new[] { CreateDetailItem("Ship", backgroundTexture: _backgroundTexture) }
                )
            );
            StrategyUnitCardView item = FindDetailItems().Single();

            bool created = _view.TryCreateDetailDragPreview(
                new[] { 0 },
                100,
                120,
                out DragPreview preview
            );

            Assert.IsTrue(created);
            Assert.AreEqual(2, preview.Images.Count);
            Assert.AreSame(_backgroundTexture, preview.Images[0].Texture);
            Assert.AreSame(_texture, preview.Images[1].Texture);
            AssertLayerLayoutMatchesCard(
                item,
                "BackgroundImage",
                preview.Images[0],
                "EntityImage",
                preview.Images[1]
            );
        }

        [Test]
        public void ChildViews_NullRenderData_ThrowArgumentNullException()
        {
            FleetListRowView rowTemplate = _viewObject
                .GetComponentsInChildren<FleetListRowView>(true)
                .Single(row => row.name == "FleetListRowTemplate");
            StrategyUnitCardView itemTemplate = _viewObject
                .GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(item => item.name == "FleetDetailItemTemplate");

            Assert.Throws<ArgumentNullException>(() => rowTemplate.Render(null));
            Assert.Throws<ArgumentNullException>(() => itemTemplate.Render(null));
        }

        [Test]
        public void DetailItemTemplate_Status_RendersAboveEntity()
        {
            StrategyUnitCardView itemTemplate = _viewObject
                .GetComponentsInChildren<StrategyUnitCardView>(true)
                .Single(item => item.name == "FleetDetailItemTemplate");
            Transform entity = FindCardObject(itemTemplate, "EntityImage").transform;

            Assert.Greater(
                FindCardObject(itemTemplate, "EnrouteOverlayImage").transform.GetSiblingIndex(),
                entity.GetSiblingIndex()
            );
            Assert.Greater(
                FindCardObject(itemTemplate, "DamagedOverlayImage").transform.GetSiblingIndex(),
                entity.GetSiblingIndex()
            );
        }

        [Test]
        public void OnDestroy_InitializedView_RaisesDestroyedEvent()
        {
            FleetWindowView destroyed = null;
            _view.Destroyed += view => destroyed = view;

            UIComponentTestHelper.InvokeLifecycle(_view, "OnDestroy");

            Assert.AreSame(_view, destroyed);
        }

        [Test]
        public void Render_CustomArtworkThenDefault_RestoresBannerAndRowLayering()
        {
            FleetWindowRenderData defaultData = CreateRenderData(
                true,
                new[] { CreateFleetRow("Default ship", true) },
                Array.Empty<StrategyUnitCardRenderData>()
            );
            _view.Render(defaultData);
            string[] bannerOrder = FindObject("BannerImage")
                .transform.parent.Cast<Transform>()
                .Select(child => child.name)
                .ToArray();
            string[] rowOrder = FindRowObject(FindFleetRows().Single(), "IconImage")
                .transform.parent.Cast<Transform>()
                .Select(child => child.name)
                .ToArray();
            GameplayArtworkLayer[] custom =
            {
                GameplayArtworkLayer.Entity,
                GameplayArtworkLayer.Travel,
                GameplayArtworkLayer.Damage,
                GameplayArtworkLayer.Captured,
            };
            _view.Render(
                CreateRenderData(
                    true,
                    new[] { CreateFleetRow("Ship", true, artworkLayerOrder: custom) },
                    Array.Empty<StrategyUnitCardRenderData>(),
                    artworkLayerOrder: custom
                )
            );

            Assert.Greater(
                FindObject("BannerDamagedOverlayImage").transform.GetSiblingIndex(),
                FindObject("BannerImage").transform.GetSiblingIndex()
            );
            FleetListRowView row = FindFleetRows().Single();
            Assert.Greater(
                FindRowObject(row, "DamagedOverlayImage").transform.GetSiblingIndex(),
                FindRowObject(row, "IconImage").transform.GetSiblingIndex()
            );

            _view.Render(defaultData);

            CollectionAssert.AreEqual(
                bannerOrder,
                FindObject("BannerImage")
                    .transform.parent.Cast<Transform>()
                    .Select(child => child.name)
            );
            CollectionAssert.AreEqual(
                rowOrder,
                FindRowObject(FindFleetRows().Single(), "IconImage")
                    .transform.parent.Cast<Transform>()
                    .Select(child => child.name)
            );
        }

        [Test]
        public void Render_NarrowFleetStatusArtwork_FitsAtIconOrigin()
        {
            var statusTexture = new Texture2D(275, 113);
            try
            {
                var renderRow = new FleetListRowRenderData(
                    "Fleet",
                    _texture,
                    statusTexture,
                    statusTexture,
                    null,
                    null,
                    null,
                    null
                );
                _view.Render(
                    CreateRenderData(
                        true,
                        new[] { renderRow },
                        Array.Empty<StrategyUnitCardRenderData>()
                    )
                );

                FleetListRowView row = FindFleetRows().Single();
                RectInt icon = UILayout.GetSourceRect(
                    (RectTransform)FindRowObject(row, "IconImage").transform
                );
                var expected = new RectInt(icon.x, icon.y, 61, 25);
                Transform travel = FindRowObject(row, "EnrouteOverlayImage").transform;
                Transform damage = FindRowObject(row, "DamagedOverlayImage").transform;

                Assert.AreEqual(expected, UILayout.GetSourceRect((RectTransform)travel));
                Assert.AreEqual(expected, UILayout.GetSourceRect((RectTransform)damage));
                Assert.Less(travel.GetSiblingIndex(), damage.GetSiblingIndex());
                Assert.Less(
                    damage.GetSiblingIndex(),
                    FindRowObject(row, "IconImage").transform.GetSiblingIndex()
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(statusTexture);
            }
        }

        /// <summary>
        /// Creates render data.
        /// </summary>
        /// <param name="hasSelectedFleet">Whether has selected fleet.</param>
        /// <param name="rows">The rows.</param>
        /// <param name="items">The items.</param>
        /// <param name="showCapacity">Whether show capacity.</param>
        /// <param name="tabs">The tabs.</param>
        /// <param name="renameFleetRowIndex">The rename fleet row index.</param>
        /// <param name="renameDetailItemIndex">The rename detail item index.</param>
        /// <param name="renameText">The rename text.</param>
        /// <param name="artworkLayerOrder">The optional ship banner drawing order.</param>
        /// <returns>The created render data.</returns>
        private FleetWindowRenderData CreateRenderData(
            bool hasSelectedFleet,
            FleetListRowRenderData[] rows,
            StrategyUnitCardRenderData[] items,
            bool showCapacity = true,
            FleetWindowTabRenderData[] tabs = null,
            int renameFleetRowIndex = -1,
            int renameDetailItemIndex = -1,
            string renameText = "",
            IReadOnlyList<GameplayArtworkLayer> artworkLayerOrder = null
        )
        {
            return new FleetWindowRenderData(
                17,
                29,
                _texture,
                "Corellia",
                _texture,
                rows,
                FleetWindowTab.CapitalShips,
                hasSelectedFleet ? 0 : -1,
                hasSelectedFleet,
                _texture,
                _texture,
                _texture,
                "First Fleet",
                Color.white,
                showCapacity,
                "2",
                "6",
                tabs ?? CreateTabs(),
                items,
                renameFleetRowIndex,
                renameDetailItemIndex,
                renameText,
                bannerArtworkLayerOrder: artworkLayerOrder
            );
        }

        /// <summary>
        /// Creates tabs.
        /// </summary>
        /// <returns>The created tabs.</returns>
        private FleetWindowTabRenderData[] CreateTabs()
        {
            return FleetWindowRenderData
                .OrderedTabs.Select(tab => new FleetWindowTabRenderData(tab, _texture, _texture))
                .ToArray();
        }

        /// <summary>
        /// Creates fleet row.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="showOptionalImages">Whether show optional images.</param>
        /// <param name="showTreeBranch">Whether the row draws tree connector segments.</param>
        /// <param name="treeHasHorizontalBranch">Whether the connector reaches into the row.</param>
        /// <param name="treeContinuesAbove">Whether the connector reaches the row's top edge.</param>
        /// <param name="isCapitalShip">Whether the row represents an expanded capital ship.</param>
        /// <param name="artworkLayerOrder">The optional ship row drawing order.</param>
        /// <returns>The created fleet row.</returns>
        private FleetListRowRenderData CreateFleetRow(
            string name,
            bool showOptionalImages = false,
            bool showTreeBranch = false,
            bool treeHasHorizontalBranch = false,
            bool treeContinuesAbove = false,
            bool isCapitalShip = false,
            IReadOnlyList<GameplayArtworkLayer> artworkLayerOrder = null
        )
        {
            Texture optionalTexture = showOptionalImages ? _texture : null;
            return new FleetListRowRenderData(
                name,
                _texture,
                optionalTexture,
                optionalTexture,
                optionalTexture,
                optionalTexture,
                optionalTexture,
                optionalTexture,
                isCapitalShip: isCapitalShip,
                showTreeBranch: showTreeBranch,
                treeContinuesAbove: treeContinuesAbove,
                treeHasHorizontalBranch: treeHasHorizontalBranch,
                artworkLayerOrder: artworkLayerOrder
            );
        }

        /// <summary>
        /// Creates detail item.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="showOptionalImages">Whether show optional images.</param>
        /// <param name="backgroundTexture">The background texture.</param>
        /// <returns>The created detail item.</returns>
        private StrategyUnitCardRenderData CreateDetailItem(
            string name,
            bool showOptionalImages = false,
            Texture backgroundTexture = null
        )
        {
            Texture optionalTexture = showOptionalImages ? _texture : null;
            return new StrategyUnitCardRenderData(
                name,
                Color.white,
                true,
                false,
                backgroundTexture ?? optionalTexture,
                optionalTexture,
                optionalTexture,
                _texture,
                optionalTexture,
                optionalTexture,
                0,
                optionalTexture,
                optionalTexture,
                optionalTexture,
                true
            );
        }

        /// <summary>
        /// Executes assert layer layout matches card.
        /// </summary>
        /// <param name="card">The card.</param>
        /// <param name="firstName">The first name.</param>
        /// <param name="first">The first.</param>
        /// <param name="secondName">The second name.</param>
        /// <param name="second">The second.</param>
        private static void AssertLayerLayoutMatchesCard(
            StrategyUnitCardView card,
            string firstName,
            DragPreviewImage first,
            string secondName,
            DragPreviewImage second
        )
        {
            RectInt firstRect = UILayout.GetSourceRect(
                FindCardObject(card, firstName).transform as RectTransform
            );
            RectInt secondRect = UILayout.GetSourceRect(
                FindCardObject(card, secondName).transform as RectTransform
            );
            Assert.AreEqual(firstRect.size, first.Bounds.size);
            Assert.AreEqual(secondRect.size, second.Bounds.size);
            Assert.AreEqual(secondRect.x - firstRect.x, second.Bounds.x - first.Bounds.x);
            Assert.AreEqual(secondRect.y - firstRect.y, second.Bounds.y - first.Bounds.y);
        }

        /// <summary>
        /// Creates double click event.
        /// </summary>
        /// <returns>The created double click event.</returns>
        private static PointerEventData CreateDoubleClickEvent()
        {
            return new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                clickCount = 2,
            };
        }

        /// <summary>
        /// Creates raycast event.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <returns>The created raycast event.</returns>
        private static PointerEventData CreateRaycastEvent(GameObject target)
        {
            return new PointerEventData(null)
            {
                pointerCurrentRaycast = new RaycastResult { gameObject = target },
            };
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
        /// Finds detail items.
        /// </summary>
        /// <returns>The matching detail items.</returns>
        private StrategyUnitCardView[] FindDetailItems()
        {
            return _viewObject
                .GetComponentsInChildren<StrategyUnitCardView>(true)
                .Where(item =>
                    item.name.StartsWith("FleetDetailItem", StringComparison.Ordinal)
                    && item.name != "FleetDetailItemTemplate"
                )
                .OrderBy(item => item.Index)
                .ToArray();
        }

        /// <summary>
        /// Finds fleet rows.
        /// </summary>
        /// <returns>The matching fleet rows.</returns>
        private FleetListRowView[] FindFleetRows()
        {
            return _viewObject
                .GetComponentsInChildren<FleetListRowView>(true)
                .Where(row =>
                    row.name.StartsWith("FleetListRow", StringComparison.Ordinal)
                    && row.name != "FleetListRowTemplate"
                )
                .OrderBy(row => row.Index)
                .ToArray();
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
        /// Finds card object.
        /// </summary>
        /// <param name="card">The card.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching card object.</returns>
        private static GameObject FindCardObject(StrategyUnitCardView card, string objectName)
        {
            return card.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == objectName)
                .gameObject;
        }

        /// <summary>
        /// Finds row object.
        /// </summary>
        /// <param name="row">The row.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching row object.</returns>
        private static GameObject FindRowObject(FleetListRowView row, string objectName)
        {
            return row.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == objectName)
                .gameObject;
        }
    }
}
