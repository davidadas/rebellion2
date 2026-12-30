using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Facility
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class FacilityWindowViewTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/StrategyView/FacilityWindow.prefab";

        private Texture2D _texture;
        private FacilityWindowView _view;
        private GameObject _viewObject;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _viewObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _view = _viewObject.GetComponent<FacilityWindowView>();
            _texture = new Texture2D(90, 45);
            foreach (
                ManufacturingLaneCardView card in _viewObject.GetComponentsInChildren<ManufacturingLaneCardView>(
                    true
                )
            )
                UIComponentTestHelper.InvokeLifecycle(card, "Awake");
            UIComponentTestHelper.InvokeLifecycle(_view, "Awake");
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_texture);
            if (_viewObject != null)
                UnityEngine.Object.DestroyImmediate(_viewObject);
        }

        [Test]
        public void Render_NullData_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _view.Render(null));
        }

        [Test]
        public void Render_ManufacturingMode_AppliesLanePresentationAndProgress()
        {
            ManufacturingLaneCardRenderData[] cards =
            {
                new ManufacturingLaneCardRenderData(
                    _texture,
                    _texture,
                    999,
                    1000,
                    "Ship Construction",
                    "No Ships",
                    "Current Ship",
                    "Building 2",
                    "Destination: Corellia",
                    "1:2"
                ),
                new ManufacturingLaneCardRenderData(
                    _texture,
                    null,
                    0,
                    0,
                    "Troop Training",
                    "No Troops",
                    string.Empty,
                    string.Empty,
                    "Destination: Coruscant",
                    "0:1"
                ),
                new ManufacturingLaneCardRenderData(
                    _texture,
                    _texture,
                    100,
                    100,
                    "Facility Construction",
                    "No Facilities",
                    "Current Facility",
                    "Building 1",
                    "Destination: Kessel",
                    "2:2"
                ),
            };
            FacilityWindowRenderData data = CreateRenderData(
                FacilityWindowTab.Manufacturing,
                cards,
                Array.Empty<FacilityInventoryItemRenderData>()
            );

            _view.Render(data);

            RectInt windowRect = UILayout.GetSourceRect(_view.transform as RectTransform);
            Assert.AreEqual(17, windowRect.x);
            Assert.AreEqual(29, windowRect.y);
            Assert.AreSame(_texture, FindComponent<RawImage>("TitleImage").texture);
            Assert.AreEqual("Corellia", FindComponent<TextMeshProUGUI>("CaptionTextField").text);
            Assert.IsTrue(FindObject("ManufacturingStripImage").activeSelf);
            Assert.IsFalse(FindObject("Inventory").activeSelf);
            ManufacturingLaneCardView shipCard = FindCard("ShipyardsManufacturingLaneCard");
            Assert.AreEqual("Ship Construction", FindCardText(shipCard, "TitleTextField").text);
            Assert.AreEqual("Current Ship", FindCardText(shipCard, "CurrentNameTextField").text);
            Assert.IsTrue(FindCardObject(shipCard, "EntityImage").activeSelf);
            Assert.IsFalse(FindCardObject(shipCard, "EmptyTextField").activeSelf);
            Assert.IsTrue(FindCardObject(shipCard, "ProgressFillImage").activeSelf);
            RectInt progressRect = UILayout.GetSourceRect(
                FindCardObject(shipCard, "ProgressFillImage").transform as RectTransform
            );
            Assert.AreEqual(new RectInt(56, 126, 160, 4), progressRect);
            ManufacturingLaneCardView troopCard = FindCard("TrainingManufacturingLaneCard");
            Assert.IsFalse(FindCardObject(troopCard, "EntityImage").activeSelf);
            Assert.IsTrue(FindCardObject(troopCard, "EmptyTextField").activeSelf);
            Assert.AreEqual("No Troops", FindCardText(troopCard, "EmptyTextField").text);
        }

        [Test]
        public void Render_PositiveSubpixelManufacturingProgress_ShowsOnePixelFill()
        {
            ManufacturingLaneCardRenderData[] cards =
            {
                new ManufacturingLaneCardRenderData(
                    _texture,
                    _texture,
                    1,
                    1000,
                    "Ship Construction",
                    "No Ships",
                    "Current Ship",
                    "Building 1",
                    "Destination: Corellia",
                    "1:1"
                ),
            };

            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Manufacturing,
                    cards,
                    Array.Empty<FacilityInventoryItemRenderData>()
                )
            );

            ManufacturingLaneCardView card = FindCard("ShipyardsManufacturingLaneCard");
            GameObject progressFill = FindCardObject(card, "ProgressFillImage");
            RectInt progressRect = UILayout.GetSourceRect(progressFill.transform as RectTransform);
            Assert.IsTrue(progressFill.activeSelf);
            Assert.AreEqual(1, progressRect.width);
        }

        [Test]
        public void DestinationLinkClick_ActiveManufacturingItem_RaisesRequestedLaneIndex()
        {
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Manufacturing,
                    new[]
                    {
                        new ManufacturingLaneCardRenderData(
                            _texture,
                            _texture,
                            0,
                            1,
                            "Title",
                            "Empty",
                            "Current",
                            "Count",
                            "Destination: Corellia",
                            "Facilities",
                            true
                        ),
                    },
                    Array.Empty<FacilityInventoryItemRenderData>()
                )
            );
            FacilityWindowView requestedView = null;
            int requestedIndex = -1;
            _view.ManufacturingItemRequested += (view, index) =>
            {
                requestedView = view;
                requestedIndex = index;
            };
            ManufacturingLaneCardView card = FindCard("ShipyardsManufacturingLaneCard");
            RawImage link = card.GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == "DestinationLinkImage");

            link.GetComponent<Button>().onClick.Invoke();

            Assert.AreSame(_view, requestedView);
            Assert.AreEqual(0, requestedIndex);
            Assert.IsTrue(link.gameObject.activeSelf);
            Assert.IsTrue(link.raycastTarget);
            TextMeshProUGUI destination = card.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == "DestinationTextField");
            Assert.AreEqual(
                1f,
                -link.rectTransform.anchoredPosition.y
                    + destination.rectTransform.anchoredPosition.y,
                0.001f
            );
            Assert.AreEqual(
                Selectable.Transition.ColorTint,
                link.GetComponent<Button>().transition
            );
        }

        [Test]
        public void Render_LongDestinationName_EllipsizesBeforeDestinationLink()
        {
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Manufacturing,
                    new[]
                    {
                        new ManufacturingLaneCardRenderData(
                            _texture,
                            _texture,
                            0,
                            1,
                            "Title",
                            "Empty",
                            "Current",
                            "Count",
                            "Destination: An exceptionally long renamed destination fleet",
                            "Facilities",
                            true
                        ),
                    },
                    Array.Empty<FacilityInventoryItemRenderData>()
                )
            );
            ManufacturingLaneCardView card = FindCard("ShipyardsManufacturingLaneCard");
            TextMeshProUGUI destination = FindCardText(card, "DestinationTextField");
            RawImage link = card.GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == "DestinationLinkImage");
            RectInt destinationRect = UILayout.GetSourceRect(destination.rectTransform);
            RectInt linkRect = UILayout.GetSourceRect(link.rectTransform);

            Assert.AreEqual(TextOverflowModes.Ellipsis, destination.overflowMode);
            Assert.LessOrEqual(destinationRect.xMax, linkRect.x);
        }

        [Test]
        public void Render_IdleManufacturingLane_HidesDestinationLink()
        {
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Manufacturing,
                    new[]
                    {
                        new ManufacturingLaneCardRenderData(
                            _texture,
                            null,
                            0,
                            0,
                            "Title",
                            "Empty",
                            string.Empty,
                            string.Empty,
                            "Destination: Corellia",
                            "Facilities"
                        ),
                    },
                    Array.Empty<FacilityInventoryItemRenderData>()
                )
            );

            ManufacturingLaneCardView card = FindCard("ShipyardsManufacturingLaneCard");
            RawImage link = card.GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == "DestinationLinkImage");

            Assert.IsFalse(link.gameObject.activeSelf);
        }

        [Test]
        public void Render_HalfManufacturingProgress_AppliesInclusiveFillWidth()
        {
            ManufacturingLaneCardRenderData[] cards =
            {
                new ManufacturingLaneCardRenderData(
                    _texture,
                    _texture,
                    500,
                    1000,
                    "Ship Construction",
                    "No Ships",
                    "Current Ship",
                    "Building 1",
                    "Destination: Corellia",
                    "1:1"
                ),
            };

            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Manufacturing,
                    cards,
                    Array.Empty<FacilityInventoryItemRenderData>()
                )
            );

            ManufacturingLaneCardView card = FindCard("ShipyardsManufacturingLaneCard");
            RectInt progressRect = UILayout.GetSourceRect(
                FindCardObject(card, "ProgressFillImage").transform as RectTransform
            );
            Assert.AreEqual(81, progressRect.width);
        }

        [Test]
        public void Render_InventoryMode_AppliesGridSelectionAndHidesManufacturingCards()
        {
            FacilityWindowRenderData initial = CreateRenderData(
                FacilityWindowTab.Manufacturing,
                new[]
                {
                    new ManufacturingLaneCardRenderData(
                        _texture,
                        _texture,
                        0,
                        1,
                        "Title",
                        "Empty",
                        "Current",
                        "Count",
                        "Destination",
                        "Facilities"
                    ),
                },
                Array.Empty<FacilityInventoryItemRenderData>()
            );
            _view.Render(initial);
            FacilityWindowRenderData inventory = CreateRenderData(
                FacilityWindowTab.Mines,
                Array.Empty<ManufacturingLaneCardRenderData>(),
                new[]
                {
                    new FacilityInventoryItemRenderData(_texture, true),
                    new FacilityInventoryItemRenderData(_texture, false),
                    new FacilityInventoryItemRenderData(null, false),
                }
            );

            _view.Render(inventory);

            Assert.IsFalse(FindObject("ManufacturingStripImage").activeSelf);
            Assert.IsTrue(FindObject("Inventory").activeSelf);
            Assert.AreEqual(
                "Mines",
                FindComponent<TextMeshProUGUI>("InventoryTitleTextField").text
            );
            Assert.Greater(_view.InventoryColumnCount, 0);
            FacilityInventoryItemView[] items = FindInventoryItems();
            Assert.AreEqual(3, items.Length);
            Assert.AreEqual(0, items[0].Index);
            Assert.AreEqual(1, items[1].Index);
            Assert.AreEqual(2, items[2].Index);
            Assert.IsTrue(FindInventoryObject(items[0], "SelectionImage").activeSelf);
            Assert.IsFalse(FindInventoryObject(items[1], "SelectionImage").activeSelf);
            Assert.IsTrue(FindInventoryObject(items[2], "ItemImage").activeSelf);
            Assert.IsFalse(FindCard("ShipyardsManufacturingLaneCard").gameObject.activeSelf);
        }

        [Test]
        public void ApplyLayout_NarrowerInventory_WrapsFixedSizeCardsInsideBothMargins()
        {
            var data = CreateRenderData(
                FacilityWindowTab.Mines,
                Array.Empty<ManufacturingLaneCardRenderData>(),
                Enumerable.Repeat(new FacilityInventoryItemRenderData(_texture, false), 3).ToArray()
            );
            _view.Render(data);
            RectInt original = UILayout.GetSourceRect(
                (RectTransform)FindInventoryItems()[0].transform
            );
            int width = original.x * 2 + original.width * 2 - 1;
            _view.ApplyLayout(
                new FacilityWindowLayout
                {
                    InventoryArea = new SourceRectLayout
                    {
                        X = 23,
                        Y = 11,
                        Width = width,
                        Height = 230,
                    },
                }
            );
            _view.Render(data);
            var cards = FindInventoryItems();
            Assert.That(_view.InventoryColumnCount, Is.EqualTo(1));
            for (int i = 0; i < cards.Length; i++)
            {
                var rect = (RectTransform)cards[i].transform;
                Assert.That(
                    UILayout.GetSourceRect(rect),
                    Is.EqualTo(
                        new RectInt(
                            original.x,
                            original.y + i * original.height,
                            original.width,
                            original.height
                        )
                    )
                );
                Assert.That(
                    rect.parent,
                    Is.SameAs(
                        _view.LayoutRegions[nameof(FacilityWindowLayout.InventoryArea)].Control
                    )
                );
            }
        }

        [Test]
        public void Render_ShorterInventory_HidesUnusedCachedItems()
        {
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Mines,
                    Array.Empty<ManufacturingLaneCardRenderData>(),
                    new[]
                    {
                        new FacilityInventoryItemRenderData(_texture, false),
                        new FacilityInventoryItemRenderData(_texture, false),
                    }
                )
            );
            FacilityInventoryItemView second = FindInventoryItems()[1];

            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Mines,
                    Array.Empty<ManufacturingLaneCardRenderData>(),
                    new[] { new FacilityInventoryItemRenderData(_texture, false) }
                )
            );

            Assert.IsFalse(second.gameObject.activeSelf);
        }

        [Test]
        public void Render_InvalidTabCount_ThrowsArgumentException()
        {
            FacilityWindowRenderData data = new FacilityWindowRenderData(
                0,
                0,
                _texture,
                "Caption",
                FacilityWindowTab.Manufacturing,
                Array.Empty<FacilityWindowTabRenderData>(),
                _texture,
                _texture,
                Array.Empty<ManufacturingLaneCardRenderData>(),
                string.Empty,
                Array.Empty<FacilityInventoryItemRenderData>(),
                _texture
            );

            Assert.Throws<ArgumentException>(() => _view.Render(data));
        }

        [Test]
        public void Render_InvalidTabOrder_ThrowsArgumentException()
        {
            FacilityWindowTabRenderData[] tabs = CreateTabs(FacilityWindowTab.Manufacturing);
            tabs[0] = new FacilityWindowTabRenderData(
                FacilityWindowTab.Shipyards,
                FacilityWindowTabState.Active
            );
            FacilityWindowRenderData data = new FacilityWindowRenderData(
                0,
                0,
                _texture,
                "Caption",
                FacilityWindowTab.Manufacturing,
                tabs,
                _texture,
                _texture,
                Array.Empty<ManufacturingLaneCardRenderData>(),
                string.Empty,
                Array.Empty<FacilityInventoryItemRenderData>(),
                _texture
            );

            Assert.Throws<ArgumentException>(() => _view.Render(data));
        }

        [Test]
        public void OnPointerClick_PrimaryThenSecondaryClick_RaisesOnlyPrimaryBackgroundEvent()
        {
            PointerEventData received = null;
            int clickCount = 0;
            _view.BackgroundClicked += (_, eventData) =>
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
        public void AuthoredTabButton_Click_RaisesSemanticTabSelection()
        {
            FacilityWindowTab? selected = null;
            _view.TabSelected += (_, tab) => selected = tab;
            Button minesButton = FindComponent<Button>("MinesTabButtonImage");

            minesButton.onClick.Invoke();

            Assert.AreEqual(FacilityWindowTab.Mines, selected);
        }

        [Test]
        public void ManufacturingDrag_CardHitArea_RoutesDropBeforeDragEnd()
        {
            ManufacturingLaneCardRenderData lane = new(
                _texture,
                null,
                0,
                0,
                "Shipyard",
                "Idle",
                null,
                null,
                "Destination: Corellia",
                "1:1"
            );
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Manufacturing,
                    new[] { lane },
                    Array.Empty<FacilityInventoryItemRenderData>()
                )
            );
            _viewObject.SetActive(true);
            ManufacturingLaneCardView card = FindCard("ShipyardsManufacturingLaneCard");
            GameObject hit = FindCardObject(card, "HitAreaImage");
            GameObject background = FindObject("BackgroundImage");
            Assert.IsTrue(hit.GetComponent<RawImage>().raycastTarget);
            List<string> events = new();
            _view.ManufacturingCardPressed += (_, _, _) => events.Add("press");
            _view.ItemDragged += (_, _) => events.Add("drag");
            _view.BackgroundClicked += (_, _) => events.Add("drop");
            _view.ItemDragEnded += (_, _) => events.Add("end");
            PointerEventData pointer = new(null) { eligibleForClick = true };
            ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerDownHandler);
            pointer.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(hit);
            Assert.AreSame(card.gameObject, pointer.pointerDrag);
            pointer.useDragThreshold = true;
            ExecuteEvents.Execute(
                pointer.pointerDrag,
                pointer,
                ExecuteEvents.initializePotentialDrag
            );
            Assert.IsFalse(pointer.useDragThreshold);
            pointer.dragging = true;
            ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.dragHandler);
            ExecuteEvents.ExecuteHierarchy(background, pointer, ExecuteEvents.dropHandler);
            ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.endDragHandler);
            Assert.IsFalse(pointer.eligibleForClick);
            CollectionAssert.AreEqual(new[] { "press", "drag", "drop", "end" }, events);
        }

        [Test]
        public void ManufacturingCardGestures_AuthoredCard_RaiseIndexedEvents()
        {
            int pressedIndex = -1;
            int releasedIndex = -1;
            int releasedCount = 0;
            _view.ManufacturingCardPressed += (_, index, _) => pressedIndex = index;
            _view.ManufacturingCardReleased += (_, index, _) =>
            {
                releasedCount++;
                releasedIndex = index;
            };
            ManufacturingLaneCardView card = FindCard("ShipyardsManufacturingLaneCard");
            UIPointerGestureRelay relay = card.GetComponent<UIPointerGestureRelay>();
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
            };

            relay.OnPointerDown(eventData);
            relay.OnPointerClick(eventData);
            relay.OnDrop(eventData);

            Assert.AreEqual(0, pressedIndex);
            Assert.AreEqual(0, releasedIndex);
            Assert.AreEqual(2, releasedCount);
        }

        [Test]
        public void InventoryItemGestures_RenderedItem_RaiseIndexedEvents()
        {
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Mines,
                    Array.Empty<ManufacturingLaneCardRenderData>(),
                    new[] { new FacilityInventoryItemRenderData(_texture, false) }
                )
            );
            int pressedIndex = -1;
            int releasedIndex = -1;
            int doubleClickedIndex = -1;
            _view.InventoryItemPressed += (_, index, _) => pressedIndex = index;
            _view.InventoryItemReleased += (_, index, _) => releasedIndex = index;
            _view.InventoryItemDoubleClicked += (_, index, _) => doubleClickedIndex = index;
            FacilityInventoryItemView item = FindInventoryItems().Single();
            UIComponentTestHelper.InvokeLifecycle(item, "Awake");
            UIPointerGestureRelay relay = item.GetComponent<UIPointerGestureRelay>();
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                clickCount = 2,
            };

            relay.OnPointerDown(eventData);
            relay.OnPointerClick(eventData);
            relay.OnDrop(eventData);

            Assert.AreEqual(0, pressedIndex);
            Assert.AreEqual(0, releasedIndex);
            Assert.AreEqual(0, doubleClickedIndex);
        }

        [Test]
        public void InventoryItemDrag_DraggableItem_RaisesEventsAndCreatesPreview()
        {
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Mines,
                    Array.Empty<ManufacturingLaneCardRenderData>(),
                    new[] { new FacilityInventoryItemRenderData(_texture, true, true) }
                )
            );
            int draggedCount = 0;
            int endedCount = 0;
            _view.ItemDragged += (_, _) => draggedCount++;
            _view.ItemDragEnded += (_, _) => endedCount++;
            FacilityInventoryItemView item = FindInventoryItems().Single();
            UIComponentTestHelper.InvokeLifecycle(item, "Awake");
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
            };

            item.OnDrag(eventData);
            item.OnEndDrag(eventData);
            bool created = _view.TryCreateDragPreview(
                new[] { 0 },
                100,
                120,
                out DragPreview preview
            );

            Assert.AreEqual(1, draggedCount);
            Assert.AreEqual(1, endedCount);
            Assert.IsTrue(created);
            Assert.IsNotNull(preview);
            Assert.AreSame(_texture, preview.Texture);
            Assert.AreEqual(1, preview.Images.Count);
        }

        [Test]
        public void OnEndDrag_EligibilityRemovedAfterDrag_RaisesEndEvent()
        {
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Mines,
                    Array.Empty<ManufacturingLaneCardRenderData>(),
                    new[] { new FacilityInventoryItemRenderData(_texture, true, true) }
                )
            );
            FacilityInventoryItemView item = FindInventoryItems().Single();
            UIComponentTestHelper.InvokeLifecycle(item, "Awake");
            int endedCount = 0;
            _view.ItemDragEnded += (_, _) => endedCount++;
            PointerEventData eventData = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
            };
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Mines,
                    Array.Empty<ManufacturingLaneCardRenderData>(),
                    new[] { new FacilityInventoryItemRenderData(_texture, true) }
                )
            );

            item.OnEndDrag(eventData);

            Assert.AreEqual(1, endedCount);
        }

        [Test]
        public void TryCreateDragPreview_CompletedItem_ReturnsFalse()
        {
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Mines,
                    Array.Empty<ManufacturingLaneCardRenderData>(),
                    new[] { new FacilityInventoryItemRenderData(_texture, true) }
                )
            );

            bool created = _view.TryCreateDragPreview(
                new[] { 0 },
                100,
                120,
                out DragPreview preview
            );

            Assert.IsFalse(created);
            Assert.IsNull(preview);
        }

        [Test]
        public void PointerTargetQueries_RenderedControls_ReturnSemanticIndexes()
        {
            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Manufacturing,
                    new[]
                    {
                        new ManufacturingLaneCardRenderData(
                            _texture,
                            _texture,
                            0,
                            1,
                            "Title",
                            "Empty",
                            "Current",
                            "Count",
                            "Destination",
                            "Facilities"
                        ),
                    },
                    Array.Empty<FacilityInventoryItemRenderData>()
                )
            );
            ManufacturingLaneCardView card = FindCard("ShipyardsManufacturingLaneCard");
            PointerEventData cardEvent = CreateRaycastEvent(card.gameObject);
            bool foundCard = _view.TryGetManufacturingCardIndex(cardEvent, out int cardIndex);

            _view.Render(
                CreateRenderData(
                    FacilityWindowTab.Mines,
                    Array.Empty<ManufacturingLaneCardRenderData>(),
                    new[] { new FacilityInventoryItemRenderData(_texture, false) }
                )
            );
            FacilityInventoryItemView item = FindInventoryItems().Single();
            PointerEventData itemEvent = CreateRaycastEvent(item.gameObject);
            bool foundItem = _view.TryGetInventoryItemIndex(itemEvent, out int itemIndex);
            bool foundMissing = _view.TryGetInventoryItemIndex(null, out int missingIndex);

            Assert.IsTrue(foundCard);
            Assert.AreEqual(0, cardIndex);
            Assert.IsTrue(foundItem);
            Assert.AreEqual(0, itemIndex);
            Assert.IsFalse(foundMissing);
            Assert.AreEqual(-1, missingIndex);
        }

        [Test]
        public void ChildViews_NullRenderData_ThrowArgumentNullException()
        {
            ManufacturingLaneCardView card = FindCard("ShipyardsManufacturingLaneCard");
            FacilityInventoryItemView template = _viewObject
                .GetComponentsInChildren<FacilityInventoryItemView>(true)
                .Single(item => item.name == "InventoryItemTemplate");

            Assert.Throws<ArgumentNullException>(() => card.Render(null));
            Assert.Throws<ArgumentNullException>(() =>
                template.Render(0, null, _texture, new RectInt(0, 0, 10, 10))
            );
        }

        [Test]
        public void OnDestroy_InitializedView_RaisesDestroyedEvent()
        {
            FacilityWindowView destroyed = null;
            _view.Destroyed += view => destroyed = view;

            UIComponentTestHelper.InvokeLifecycle(_view, "OnDestroy");

            Assert.AreSame(_view, destroyed);
        }

        /// <summary>
        /// Creates render data.
        /// </summary>
        /// <param name="activeTab">The active tab.</param>
        /// <param name="cards">The cards.</param>
        /// <param name="items">The items.</param>
        /// <returns>The created render data.</returns>
        private FacilityWindowRenderData CreateRenderData(
            FacilityWindowTab activeTab,
            IReadOnlyList<ManufacturingLaneCardRenderData> cards,
            IReadOnlyList<FacilityInventoryItemRenderData> items
        )
        {
            return new FacilityWindowRenderData(
                17,
                29,
                _texture,
                "Corellia",
                activeTab,
                CreateTabs(activeTab),
                _texture,
                _texture,
                cards,
                activeTab == FacilityWindowTab.Mines ? "Mines" : "Inventory",
                items,
                _texture
            );
        }

        /// <summary>
        /// Creates tabs.
        /// </summary>
        /// <param name="activeTab">The active tab.</param>
        /// <returns>The created tabs.</returns>
        private static FacilityWindowTabRenderData[] CreateTabs(FacilityWindowTab activeTab)
        {
            return FacilityWindowRenderData
                .OrderedTabs.Select(tab => new FacilityWindowTabRenderData(
                    tab,
                    tab == activeTab ? FacilityWindowTabState.Active
                        : tab == FacilityWindowTab.Construction ? FacilityWindowTabState.Disabled
                        : FacilityWindowTabState.Inactive
                ))
                .ToArray();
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
        /// Finds card.
        /// </summary>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching card.</returns>
        private ManufacturingLaneCardView FindCard(string objectName)
        {
            return _viewObject
                .GetComponentsInChildren<ManufacturingLaneCardView>(true)
                .Single(card => card.name == objectName);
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
        /// Finds inventory items.
        /// </summary>
        /// <returns>The matching inventory items.</returns>
        private FacilityInventoryItemView[] FindInventoryItems()
        {
            return _viewObject
                .GetComponentsInChildren<FacilityInventoryItemView>(true)
                .Where(item =>
                    item.name.StartsWith("InventoryItem", StringComparison.Ordinal)
                    && item.name != "InventoryItemTemplate"
                )
                .OrderBy(item => item.Index)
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
        private static GameObject FindCardObject(ManufacturingLaneCardView card, string objectName)
        {
            return card.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == objectName)
                .gameObject;
        }

        /// <summary>
        /// Finds card text.
        /// </summary>
        /// <param name="card">The card.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching card text.</returns>
        private static TextMeshProUGUI FindCardText(
            ManufacturingLaneCardView card,
            string objectName
        )
        {
            return card.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == objectName);
        }

        /// <summary>
        /// Finds inventory object.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching inventory object.</returns>
        private static GameObject FindInventoryObject(
            FacilityInventoryItemView item,
            string objectName
        )
        {
            return item.GetComponentsInChildren<Transform>(true)
                .Single(child => child.name == objectName)
                .gameObject;
        }
    }
}
