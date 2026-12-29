using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.GalaxyMap
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class GalaxyMapControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private TestActions _actions;
        private GalaxyMapController _controller;
        private GalaxyMapSector _sector;
        private GameObject _rootObject;
        private bool _quickOpenMapItems;
        private GalaxyMapView _view;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions()
                .Add(new Faction { InstanceID = _playerFactionId, DisplayName = "Player" });
            game.Summary.PlayerFactionID = _playerFactionId;
            game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            UIContext uiContext = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _view = _rootObject.GetComponentInChildren<GalaxyMapView>(true);
            UIComponentTestHelper.InvokeLifecycle(_view, "Awake");
            Canvas.ForceUpdateCanvases();
            _actions = new TestActions();
            _quickOpenMapItems = false;
            _controller = new GalaxyMapController(() => uiContext, () => _quickOpenMapItems);
            _controller.Initialize(_actions);
            _controller.BindView(_view);
            _sector = CreateSector();
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_rootObject);
        }

        [Test]
        public void Constructor_NullContextProvider_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new GalaxyMapController(null));
        }

        [Test]
        public void TransitFilters_ButtonClick_TogglesEachCategoryIndependentlyAndRestoresIt()
        {
            StrategyHudView hud = _rootObject.GetComponentInChildren<StrategyHudView>(true);
            hud.ConfigureTransitFilters(_controller.ToggleTransitType);
            foreach (
                MapTransitType type in new[]
                {
                    MapTransitType.Fleet,
                    MapTransitType.Starfighter,
                    MapTransitType.Officer,
                    MapTransitType.SpecialForces,
                    MapTransitType.Regiment,
                    MapTransitType.Building,
                }
            )
            {
                Button button = hud
                    .transform.Find($"TransitFilters/TransitFilter-{type}")
                    .GetComponent<Button>();
                button.onClick.Invoke();
                Assert.AreEqual(MapTransitType.All & ~type, _controller.VisibleTransitTypes);
                button.onClick.Invoke();
                Assert.AreEqual(MapTransitType.All, _controller.VisibleTransitTypes);
            }
            Assert.IsNull(hud.transform.Find("TransitFilters/TransitFilter-CapitalShip"));
            Assert.AreEqual(
                6,
                hud.transform.Find("TransitFilters").GetComponentsInChildren<Button>().Length
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _controller.ToggleTransitType(MapTransitType.All)
            );
        }

        [Test]
        public void TransitFilters_Layout_AvoidsBothFactionsDroidHitAreas()
        {
            StrategyHudView hud = _rootObject.GetComponentInChildren<StrategyHudView>(true);
            hud.ConfigureTransitFilters(_controller.ToggleTransitType);
            RectTransform bar = (RectTransform)hud.transform.Find("TransitFilters");
            RectInt barBounds = UILayout.GetSourceRect(bar);
            FactionThemeLibrary themes = TestContent.CreateThemeLibrary();
            foreach (string factionId in new[] { "FNALL1", "FNEMP1" })
            {
                SourceRectLayout layout = themes
                    .GetTheme(factionId)
                    .StrategyAdvisor.DroidSourceLayout;
                RectInt advisor = new(layout.X, layout.Y, layout.Width, layout.Height);
                foreach (Button button in bar.GetComponentsInChildren<Button>())
                {
                    RectInt local = UILayout.GetSourceRect((RectTransform)button.transform);
                    RectInt bounds = new(
                        barBounds.x + local.x,
                        barBounds.y + local.y,
                        local.width,
                        local.height
                    );
                    Assert.IsFalse(bounds.Overlaps(advisor), $"{button.name} overlaps {factionId}");
                }
            }
        }

        [Test]
        public void BindView_BeforeInitialization_ThrowsInvalidOperationException()
        {
            GalaxyMapController controller = new GalaxyMapController(() => null);

            Assert.Throws<InvalidOperationException>(() => controller.BindView(_view));
        }

        [Test]
        public void Render_BeforeViewBinding_ThrowsInvalidOperationException()
        {
            GalaxyMapController controller = new GalaxyMapController(() => null);
            controller.Initialize(_actions);

            Assert.Throws<InvalidOperationException>(() =>
                controller.Render(
                    Array.Empty<GalaxyMapSector>(),
                    _playerFactionId,
                    GalacticInformationFilterMode.DisplayOff
                )
            );
        }

        [Test]
        public void Render_VisibleSector_RoutesHoverAndOpenRequests()
        {
            _controller.Render(
                new[] { _sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff
            );
            PlanetSectorClusterView cluster = FindRenderedCluster();
            PointerEventData eventData = CreateMapPointerEvent(Vector2.zero);
            eventData.button = PointerEventData.InputButton.Left;
            eventData.clickCount = 2;

            cluster.OnPointerEnter(eventData);
            cluster.OnPointerEnter(eventData);
            cluster.OnPointerExit(eventData);
            cluster.OnPointerClick(eventData);

            Assert.AreEqual(2, _actions.RenderRequestCount);
            Assert.AreSame(_sector.PlanetSector, _actions.OpenedSector);
            Assert.AreEqual(426, _actions.OpenedX);
            Assert.AreEqual(240, _actions.OpenedY);
        }

        [Test]
        public void Render_SingleClickWithoutQuickOpen_DoesNotOpenSector()
        {
            _controller.Render(
                new[] { _sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff
            );
            PlanetSectorClusterView cluster = FindRenderedCluster();
            PointerEventData eventData = CreateMapPointerEvent(Vector2.zero);
            eventData.button = PointerEventData.InputButton.Left;
            eventData.clickCount = 1;

            cluster.OnPointerClick(eventData);

            Assert.IsNull(_actions.OpenedSector);
        }

        [Test]
        public void Render_SingleClickWithQuickOpen_DispatchesThroughHierarchyAndOpensSector()
        {
            _quickOpenMapItems = true;
            _controller.Render(
                new[] { _sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff
            );
            PlanetSectorClusterView cluster = FindRenderedCluster();
            PointerEventData eventData = CreateMapPointerEvent(Vector2.zero);
            eventData.button = PointerEventData.InputButton.Left;
            eventData.clickCount = 1;
            GameObject hitArea = cluster.transform.Find("HitAreaImage").gameObject;
            eventData.pointerCurrentRaycast = new RaycastResult { gameObject = hitArea };

            GameObject clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hitArea);
            ExecuteEvents.Execute(clickHandler, eventData, ExecuteEvents.pointerClickHandler);

            Assert.AreSame(cluster.gameObject, clickHandler);
            Assert.AreSame(_sector.PlanetSector, _actions.OpenedSector);
        }

        [Test]
        public void Render_RenderedCluster_ResolvesStrategyGestureHandlersFromHitArea()
        {
            _controller.Render(
                new[] { _sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff
            );
            PlanetSectorClusterView cluster = FindRenderedCluster();
            GameObject hitArea = cluster.transform.Find("HitAreaImage").gameObject;
            GameObject strategyController = _rootObject
                .GetComponentInChildren<StrategyController>(true)
                .gameObject;

            GameObject pointerDownHandler = ExecuteEvents.GetEventHandler<IPointerDownHandler>(
                hitArea
            );
            GameObject pointerUpHandler = ExecuteEvents.GetEventHandler<IPointerUpHandler>(hitArea);
            GameObject dragHandler = ExecuteEvents.GetEventHandler<IDragHandler>(hitArea);
            GameObject endDragHandler = ExecuteEvents.GetEventHandler<IEndDragHandler>(hitArea);

            Assert.AreSame(strategyController, pointerDownHandler);
            Assert.AreSame(strategyController, pointerUpHandler);
            Assert.AreSame(strategyController, dragHandler);
            Assert.AreSame(strategyController, endDragHandler);
        }

        [Test]
        public void Render_EmptySnapshot_ClearsMissionTargetLookup()
        {
            _controller.Render(
                new[] { _sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff
            );
            PlanetSectorClusterView cluster = FindRenderedCluster();
            PointerEventData eventData = CreateClusterPointerEvent(cluster, new Vector2(10f, 14f));
            _controller.Render(null, _playerFactionId, GalacticInformationFilterMode.DisplayOff);

            bool found = _controller.TryGetMissionTarget(
                eventData,
                out StrategyMissionTarget target
            );

            Assert.IsFalse(found);
            Assert.IsNull(target);
        }

        [Test]
        public void TryGetMissionTarget_RenderedPlanetMarker_ReturnsDomainTarget()
        {
            _controller.Render(
                new[] { _sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff
            );
            PlanetSectorClusterView cluster = FindRenderedCluster();
            PointerEventData eventData = CreateClusterPointerEvent(cluster, new Vector2(10f, 14f));

            bool found = _controller.TryGetMissionTarget(
                eventData,
                out StrategyMissionTarget target
            );

            Assert.IsTrue(found);
            Assert.IsNotNull(target);
            Assert.AreSame(_sector.Planets[0], target.Planet);
            Assert.AreSame(_sector.Planets[0].Planet, target.Item);
        }

        [Test]
        public void FindPlanet_CurrentSnapshot_ReturnsProjectedPlanet()
        {
            _controller.Render(
                new[] { _sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff
            );

            GalaxyMapPlanet planet = _controller.FindPlanet(_sector.Planets[0].Planet.InstanceID);

            Assert.AreSame(_sector.Planets[0], planet);
            Assert.IsNull(_controller.FindPlanet("missing"));
        }

        [Test]
        public void FindSector_CurrentSnapshot_ReturnsProjectedSectorByInstanceID()
        {
            _controller.Render(
                new[] { _sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff
            );
            GalaxyPlanetSector liveSector = new GalaxyPlanetSector
            {
                InstanceID = _sector.PlanetSector.InstanceID,
            };

            GalaxyMapSector sector = _controller.FindSector(liveSector.InstanceID);

            Assert.AreSame(_sector, sector);
            Assert.AreNotSame(liveSector, sector.PlanetSector);
        }

        [Test]
        public void FindSector_SectorOutsideCurrentSnapshot_ReturnsNull()
        {
            _controller.Render(
                new[] { _sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff
            );

            GalaxyMapSector sector = _controller.FindSector("hidden-sector");

            Assert.IsNull(sector);
        }

        [Test]
        public void ClearHover_NoHoveredSector_ReturnsFalse()
        {
            Assert.IsFalse(_controller.ClearHover());
        }

        [Test]
        public void SetSpotlightPlanet_ChangedAndCleared_RequestsRender()
        {
            _controller.SetSpotlightPlanet("planet");
            _controller.SetSpotlightPlanet("planet");
            _controller.SetSpotlightPlanet(null);

            Assert.AreEqual(2, _actions.RenderRequestCount);
        }

        [Test]
        public void GetSectorSourcePosition_NullSector_ReturnsZero()
        {
            Assert.AreEqual(Vector2Int.zero, _controller.GetSectorSourcePosition(null));
        }

        /// <summary>
        /// Creates sector.
        /// </summary>
        /// <returns>The created sector.</returns>
        private static GalaxyMapSector CreateSector()
        {
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector
            {
                InstanceID = "sector",
                DisplayName = "Corellian",
                PositionX = 40,
                PositionY = 50,
            };
            Planet planet = new Planet
            {
                InstanceID = "planet",
                DisplayName = "Corellia",
                OwnerInstanceID = _playerFactionId,
                PositionX = 47,
                PositionY = 61,
            };
            return new GalaxyMapSector(
                planetSector,
                new[] { new GalaxyMapPlanet(planetSector, planet, string.Empty) }
            );
        }

        /// <summary>
        /// Creates map pointer event.
        /// </summary>
        /// <param name="localPosition">The local position.</param>
        /// <returns>The created map pointer event.</returns>
        private PointerEventData CreateMapPointerEvent(Vector2 localPosition)
        {
            RectTransform rect = _view.transform as RectTransform;
            return new PointerEventData(null)
            {
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    rect.TransformPoint(localPosition)
                ),
            };
        }

        /// <summary>
        /// Creates cluster pointer event.
        /// </summary>
        /// <param name="cluster">The cluster.</param>
        /// <param name="sourcePosition">The source position.</param>
        /// <returns>The created cluster pointer event.</returns>
        private static PointerEventData CreateClusterPointerEvent(
            PlanetSectorClusterView cluster,
            Vector2 sourcePosition
        )
        {
            RectTransform rect = cluster.transform as RectTransform;
            Vector3 localPoint = new Vector3(
                rect.rect.xMin + sourcePosition.x,
                rect.rect.yMax - sourcePosition.y,
                0f
            );
            return new PointerEventData(null)
            {
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    rect.TransformPoint(localPoint)
                ),
                pointerCurrentRaycast = new RaycastResult { gameObject = cluster.gameObject },
            };
        }

        /// <summary>
        /// Finds rendered cluster.
        /// </summary>
        /// <returns>The matching rendered cluster.</returns>
        private PlanetSectorClusterView FindRenderedCluster()
        {
            return _view
                .GetComponentsInChildren<PlanetSectorClusterView>(true)
                .Single(cluster => cluster.name == _sector.PlanetSector.InstanceID);
        }

        private sealed class TestActions : IGalaxyMapActions
        {
            public GalaxyPlanetSector OpenedSector { get; private set; }
            public int OpenedX { get; private set; } = -1;
            public int OpenedY { get; private set; } = -1;
            public int RenderRequestCount { get; private set; }

            /// <summary>
            /// Opens planet sector window.
            /// </summary>
            /// <param name="planetSector">The planet sector.</param>
            /// <param name="sourceX">The source x.</param>
            /// <param name="sourceY">The source y.</param>
            public void OpenPlanetSectorWindow(
                GalaxyPlanetSector planetSector,
                int sourceX,
                int sourceY
            )
            {
                OpenedSector = planetSector;
                OpenedX = sourceX;
                OpenedY = sourceY;
            }

            /// <summary>
            /// Executes request galaxy map render.
            /// </summary>
            public void RequestGalaxyMapRender()
            {
                RenderRequestCount++;
            }
        }
    }
}
