using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Status
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class StatusWindowControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private int _closeCount;
        private StatusWindowController _controller;
        private int _dirtyCount;
        private readonly List<string> _playedSfx = new List<string>();
        private GameObject _rootObject;
        private UIContext _uiContext;
        private ISceneNode _visibleNode;
        private TestActions _actions;
        private StrategyWindowLayerView _windowLayer;
        private UIWindowManager _windowManager;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _closeCount = 0;
            _dirtyCount = 0;
            _playedSfx.Clear();
            _visibleNode = null;
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions()
                .Add(new Faction { InstanceID = _playerFactionId, DisplayName = "Player" });
            game.Summary.PlayerFactionID = _playerFactionId;
            game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            _uiContext = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _windowManager.WindowCloseRequested += window =>
            {
                _closeCount++;
                _windowManager.DestroyWindow(window);
            };
            _controller = CreateController();
            _actions = new TestActions();
            _controller.Initialize(_actions);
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
            Assert.Throws<ArgumentNullException>(() =>
                new StatusWindowController(
                    null,
                    _windowLayer,
                    _windowManager,
                    () => Array.Empty<GalaxyMapSector>(),
                    _ => null,
                    _ => { },
                    () => Vector2Int.zero,
                    _ => { },
                    () => { }
                )
            );
        }

        [Test]
        public void BindWindow_BeforeInitialization_ThrowsInvalidOperationException()
        {
            StatusWindowController controller = CreateController();
            StatusWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.StatusWindowPrefab,
                _rootObject.transform
            );

            Assert.Throws<InvalidOperationException>(() => controller.BindWindow(view));
        }

        [Test]
        public void TryInitializeWindow_InvalidInputs_ReturnFalse()
        {
            StatusWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.StatusWindowPrefab,
                _rootObject.transform
            );
            StrategyStatusTarget target = new StrategyStatusTarget(null, new Officer());

            Assert.IsFalse(_controller.TryInitializeWindow(null, target, false));
            Assert.IsFalse(_controller.TryInitializeWindow(view, null, false));
        }

        [Test]
        public void Open_ValidTarget_CreatesNamedBoundWindowAndMarksDirty()
        {
            Officer officer = new Officer { DisplayName = "General Veers" };

            bool opened = _controller.Open(new StrategyStatusTarget(null, officer));

            Assert.IsTrue(opened);
            Assert.AreEqual(1, _windowManager.Windows.Count);
            UIWindow window = _windowManager.Windows.Single();
            Assert.AreEqual("StatusWindow-General Veers", window.Content.name);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out StatusWindowView _));
            Assert.AreEqual(1, _dirtyCount);
            Assert.AreEqual(0, _closeCount);
        }

        [Test]
        public void Open_NullTarget_ReturnsFalseWithoutCreatingWindow()
        {
            bool opened = _controller.Open(null);

            Assert.IsFalse(opened);
            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(0, _dirtyCount);
        }

        [Test]
        public void Open_ReplacementTarget_ClosesExistingStatusWindow()
        {
            _controller.Open(new StrategyStatusTarget(null, new Officer { DisplayName = "First" }));

            bool opened = _controller.Open(
                new StrategyStatusTarget(null, new Officer { DisplayName = "Second" })
            );

            Assert.IsTrue(opened);
            Assert.AreEqual(1, _windowManager.Windows.Count);
            Assert.AreEqual(1, _closeCount);
            Assert.AreEqual(2, _dirtyCount);
        }

        [Test]
        public void Open_SameTarget_TogglesExistingStatusWindowClosed()
        {
            Officer officer = new Officer { InstanceID = "same", DisplayName = "Same" };
            StrategyStatusTarget target = new StrategyStatusTarget(null, officer);
            _controller.Open(target);

            bool opened = _controller.Open(target);

            Assert.IsFalse(opened);
            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(1, _closeCount);
        }

        [Test]
        public void ReconcileWindows_MissingVisibleTarget_ClosesStatusWindow()
        {
            Officer officer = new Officer { InstanceID = "officer", DisplayName = "Officer" };
            _visibleNode = officer;
            _controller.Open(new StrategyStatusTarget(null, officer));
            _visibleNode = null;

            _controller.ReconcileWindows(Array.Empty<GalaxyMapSector>());

            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(1, _closeCount);
        }

        [Test]
        public void StatusControl_PointerDown_PlaysSharedControlSoundBeforeClick()
        {
            _controller.Open(
                new StrategyStatusTarget(null, new Officer { DisplayName = "Target" })
            );
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out StatusWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindow(view, window);
            RawImagePressVisual closePressVisual =
                view.GetComponentsInChildren<RawImagePressVisual>(true)
                    .Single(visual => visual.name == "CloseButtonImage");

            closePressVisual.OnPointerDown(
                new PointerEventData(null) { button = PointerEventData.InputButton.Left }
            );

            CollectionAssert.AreEqual(new[] { StrategyUISoundPaths.ControlPress }, _playedSfx);
            Assert.AreEqual(0, _closeCount);
        }

        [TestCase(false, false, true)]
        [TestCase(true, true, true)]
        [TestCase(true, false, false)]
        public void RenderWindow_DamagedShipInTransit_DrawsConfiguredArtworkInOneFrame(
            bool isStarfighter,
            bool useCustomOrder,
            bool hasDamageArtwork
        )
        {
            Texture2D hull = new Texture2D(270, 81);
            Texture2D travel = new Texture2D(90, 50);
            Texture2D damage = new Texture2D(50, 80);
            try
            {
                _uiContext = new UIContext(
                    _uiContext.Game,
                    TestContent.CreateThemeLibrary(),
                    _uiContext.EncyclopediaCatalog,
                    path =>
                        path switch
                        {
                            "ship-hull" => hull,
                            "ship-travel" => travel,
                            "ship-damage" => hasDamageArtwork ? damage : null,
                            _ => TestContent.Assets.GetTexture(path),
                        }
                );
                IMovable ship = isStarfighter
                    ? new Starfighter
                    {
                        MaxSquadronSize = 12,
                        CurrentSquadronSize = 8,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    }
                    : new CapitalShip
                    {
                        MaxHullStrength = 100,
                        CurrentHullStrength = 50,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    };
                ship.OwnerInstanceID = _playerFactionId;
                ship.DisplayImagePath = "ship-hull";
                ship.InTransitImagePath = "ship-travel";
                ship.DamagedImagePath = "ship-damage";
                ship.Movement = new MovementState(
                    new MovementLeg(10, System.Drawing.Point.Empty, "destination"),
                    "origin",
                    "group"
                );
                if (useCustomOrder)
                    ship.ArtworkLayerOrder = new List<GameplayArtworkLayer>
                    {
                        GameplayArtworkLayer.Entity,
                        GameplayArtworkLayer.Travel,
                        GameplayArtworkLayer.Damage,
                    };

                _controller.Open(new StrategyStatusTarget(null, ship));
                UIWindow window = _windowManager.Windows.Single();
                _windowManager.TryGetWindowView(window, out StatusWindowView view);
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                _controller.RenderWindow(view, window);

                RawImage[] layers = view.GetComponentsInChildren<RawImage>()
                    .Where(image =>
                        image.name.StartsWith("StatusImage", StringComparison.Ordinal)
                        && image.name != "StatusImageTemplate"
                    )
                    .ToArray();
                Texture2D[] expected =
                    useCustomOrder ? new[] { hull, travel, damage }
                    : hasDamageArtwork ? new[] { travel, damage, hull }
                    : new[] { travel, hull };
                CollectionAssert.AreEqual(expected, layers.Select(layer => layer.texture));
                RectInt bounds = UILayout.GetFittedImageRect(
                    new Vector2Int(hull.width, hull.height),
                    view.LayoutRegions[nameof(StatusWindowLayout.ImageArea)].Bounds
                );
                Assert.That(
                    layers.Select(layer => UILayout.GetSourceRect(layer.rectTransform)),
                    Is.All.EqualTo(bounds)
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(damage);
                UnityEngine.Object.DestroyImmediate(travel);
                UnityEngine.Object.DestroyImmediate(hull);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RenderWindow_PlanetShipyardOverlay_LayersOverlayWithSharedPixelSize(
            bool hasShipyards
        )
        {
            Texture2D planetTexture = new Texture2D(120, 120);
            Texture2D shipyardTexture = new Texture2D(833, 833);
            try
            {
                GameRoot game = TestGame.Create(TestConfig.Create());
                game.GetFactions()
                    .Add(new Faction { InstanceID = _playerFactionId, DisplayName = "Player" });
                game.Summary.PlayerFactionID = _playerFactionId;
                game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
                FactionThemes themes = new FactionThemes
                {
                    new FactionTheme
                    {
                        FactionInstanceID = "DEFAULT",
                        PlanetOverlayTheme = new PlanetOverlayTheme(),
                    },
                    new FactionTheme
                    {
                        FactionInstanceID = _playerFactionId,
                        PlanetOverlayTheme = new PlanetOverlayTheme
                        {
                            PlanetSectorShipyardOverlays = new PlanetShipyardOverlayTheme
                            {
                                Level1ImagePath = "shipyard-level-1",
                            },
                        },
                    },
                };
                _uiContext = new UIContext(
                    game,
                    new FactionThemeLibrary(themes),
                    new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>()),
                    address =>
                        address switch
                        {
                            "planet-icon" => planetTexture,
                            "shipyard-level-1" => shipyardTexture,
                            _ => null,
                        }
                );
                Planet planet = new Planet
                {
                    InstanceID = "kuat",
                    DisplayName = "Kuat",
                    OwnerInstanceID = _playerFactionId,
                    IsColonized = true,
                    EnergyCapacity = 10,
                    PlanetIconPath = "planet-icon",
                };
                if (hasShipyards)
                {
                    game.AttachNode(
                        new Building
                        {
                            InstanceID = "yard-1",
                            OwnerInstanceID = _playerFactionId,
                            BuildingType = BuildingType.Shipyard,
                            ManufacturingStatus = ManufacturingStatus.Complete,
                        },
                        planet
                    );
                }

                _controller.Open(new StrategyStatusTarget(null, planet));
                UIWindow window = _windowManager.Windows.Single();
                _windowManager.TryGetWindowView(window, out StatusWindowView view);
                UIComponentTestHelper.InvokeLifecycle(view, "Awake");
                _controller.RenderWindow(view, window);

                RawImage[] layers = view.GetComponentsInChildren<RawImage>()
                    .Where(image =>
                        image.name.StartsWith("StatusImage", StringComparison.Ordinal)
                        && image.name != "StatusImageTemplate"
                    )
                    .ToArray();
                Texture2D[] expected = hasShipyards
                    ? new[] { planetTexture, shipyardTexture }
                    : new[] { planetTexture };
                CollectionAssert.AreEqual(expected, layers.Select(layer => layer.texture));
                RectInt bounds = UILayout.GetFittedImageRect(
                    new Vector2Int(planetTexture.width, planetTexture.height),
                    view.LayoutRegions[nameof(StatusWindowLayout.ImageArea)].Bounds
                );
                Assert.That(
                    layers.Select(layer => UILayout.GetSourceRect(layer.rectTransform)),
                    Is.All.EqualTo(bounds)
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(shipyardTexture);
                UnityEngine.Object.DestroyImmediate(planetTexture);
            }
        }

        [Test]
        public void ManufacturingSourceRequest_BuildingItem_RoutesCurrentProducerAndWindowPosition()
        {
            Planet producer = new Planet
            {
                InstanceID = "producer",
                DisplayName = "Corellia",
                OwnerInstanceID = _playerFactionId,
            };
            _visibleNode = producer;
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                ManufacturingStatus = ManufacturingStatus.Building,
                ProducerPlanetID = producer.InstanceID,
            };
            _controller.Open(new StrategyStatusTarget(null, ship));
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out StatusWindowView view);
            int sourceX = window.X;
            int sourceY = window.Y;

            view.RequestManufacturingSource();

            Assert.AreEqual(producer.InstanceID, _actions.ProducerPlanetId);
            Assert.AreEqual(sourceX, _actions.SourceX);
            Assert.AreEqual(sourceY, _actions.SourceY);
            Assert.AreEqual(1, _closeCount);
            Assert.IsEmpty(_windowManager.Windows);
        }

        [Test]
        public void ManufacturingSourceRequest_OpponentProducer_DoesNotRouteRequest()
        {
            Planet producer = new Planet
            {
                InstanceID = "producer",
                DisplayName = "Corellia",
                OwnerInstanceID = "opponent",
            };
            _visibleNode = producer;
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                ManufacturingStatus = ManufacturingStatus.Building,
                ProducerPlanetID = producer.InstanceID,
            };
            _controller.Open(new StrategyStatusTarget(null, ship));
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out StatusWindowView view);

            view.RequestManufacturingSource();

            Assert.IsNull(_actions.ProducerPlanetId);
        }

        [Test]
        public void ManufacturingSourceRequest_MissingPlayerFaction_DoesNotRouteRequest()
        {
            _uiContext = null;
            Planet producer = new Planet { InstanceID = "producer", DisplayName = "Corellia" };
            _visibleNode = producer;
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                ManufacturingStatus = ManufacturingStatus.Building,
                ProducerPlanetID = producer.InstanceID,
            };
            _controller.Open(new StrategyStatusTarget(null, ship));
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out StatusWindowView view);

            view.RequestManufacturingSource();

            Assert.IsNull(_actions.ProducerPlanetId);
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <returns>The created controller.</returns>
        private StatusWindowController CreateController()
        {
            return new StatusWindowController(
                () => _uiContext,
                _windowLayer,
                _windowManager,
                () => Array.Empty<GalaxyMapSector>(),
                _ => _visibleNode,
                path => _playedSfx.Add(path),
                () => new Vector2Int(75, 40),
                window =>
                {
                    _closeCount++;
                    _windowManager.Unregister(window);
                    if (window?.Content != null)
                        UnityEngine.Object.DestroyImmediate(window.Content.gameObject);
                },
                () => _dirtyCount++
            );
        }

        private sealed class TestActions : IStatusWindowActions
        {
            public string ProducerPlanetId { get; private set; }

            public int SourceX { get; private set; }

            public int SourceY { get; private set; }

            /// <summary>
            /// Opens status info.
            /// </summary>
            /// <param name="target">The target.</param>
            public void OpenStatusInfo(StrategyStatusTarget target) { }

            /// <summary>
            /// Opens a manufacturing source.
            /// </summary>
            /// <param name="producerPlanetId">The producer identifier.</param>
            /// <param name="sourceX">The source x-coordinate.</param>
            /// <param name="sourceY">The source y-coordinate.</param>
            public void OpenStatusManufacturingSource(
                string producerPlanetId,
                int sourceX,
                int sourceY
            )
            {
                ProducerPlanetId = producerPlanetId;
                SourceX = sourceX;
                SourceY = sourceY;
            }
        }
    }
}
