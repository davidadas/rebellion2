using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Construction
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class ConstructionWindowControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private TestActions _actions;
        private UIWindow _closedWindow;
        private ConstructionWindowController _controller;
        private int _dirtyCount;
        private GameSession _session;
        private GalaxyMapPlanet _planet;
        private GameObject _rootObject;
        private UIWindow _sourceWindow;
        private UIContext _uiContext;
        private StrategyWindowLayerView _windowLayer;
        private UIWindowManager _windowManager;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dirtyCount = 0;
            _closedWindow = null;
            GameRoot game = CreateGame();
            _session = TestContent.CreateGameSession(game);
            _uiContext = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _planet = CreatePlanet(game);
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _windowManager.WindowCloseRequested += _windowManager.DestroyWindow;
            _sourceWindow = CreateSourceWindow();
            _actions = new TestActions();
            _controller = CreateController();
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
        public void Constructor_NullServices_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new ConstructionWindowController(
                    null,
                    TestPlayerRequests.RejectAll(),
                    () => _uiContext,
                    _windowLayer,
                    _windowManager,
                    (_, _) => Vector2Int.zero,
                    () => Vector2Int.zero,
                    _ => { },
                    () => { },
                    _ => null
                )
            );
        }

        [Test]
        public void Initialize_NullActions_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _controller.Initialize(null));
        }

        [Test]
        public void BindWindow_BeforeInitialize_ThrowsInvalidOperationException()
        {
            ConstructionWindowController controller = CreateController();
            ConstructionWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.ConstructionWindowPrefab,
                _rootObject.transform
            );

            Assert.Throws<InvalidOperationException>(() => controller.BindWindow(view));
        }

        [Test]
        public void OpenFromFacility_NullSourceWindow_DoesNotCreateWindow()
        {
            _controller.OpenFromFacility(
                _planet,
                null,
                FacilityWindowTab.Shipyards,
                _planet.Planet.InstanceID,
                null
            );

            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(0, _dirtyCount);
        }

        [Test]
        public void OpenFromAdvisor_ValidPlanets_CreatesNamedSessionAtUtilityPosition()
        {
            _controller.OpenFromAdvisor(_planet, _planet, FacilityWindowTab.Shipyards);

            UIWindow window = _windowManager.Windows.Single();
            Assert.AreEqual(
                $"ConstructionWindow-{_planet.Planet.GetDisplayName()}",
                window.Content.name
            );
            Assert.AreEqual(new Vector2Int(141, 73), new Vector2Int(window.X, window.Y));
            Assert.IsTrue(window.Modal);
            Assert.AreEqual(1, _dirtyCount);
            _windowManager.TryGetWindowView(window, out ConstructionWindowView view);
            Assert.AreSame(_planet, _controller.GetPlanet(view));
            Assert.IsNotNull(_controller.GetStatusTarget(view));
        }

        [Test]
        public void OpenFromAdvisor_ActiveManufacturingOrder_DisplaysProductQuantity()
        {
            IReadOnlyList<IManufacturable> templates = new ConstructionOrderController(
                _session,
                TestPlayerRequests.RejectAll()
            ).GetBuildSelection(FacilityWindowTab.Shipyards, _playerFactionId);
            IManufacturable template = templates.OfType<CapitalShip>().First();
            Rebellion.Game.Units.Fleet fleet = EntityFactory.CreateFleet(
                "production-fleet",
                _playerFactionId
            );
            _session.Game.AttachNode(fleet, _planet.Planet);
            for (int index = 0; index < 3; index++)
            {
                ISceneNode item = ((ISceneNode)template).CreateCopy();
                item.InstanceID = $"queued-{index}";
                item.OwnerInstanceID = _playerFactionId;
                IManufacturable queued = (IManufacturable)item;
                queued.ManufacturingStatus = ManufacturingStatus.Building;
                _session.Game.AttachNode(item, fleet);
                _planet.Planet.AddToManufacturingQueue(queued);
            }

            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);
            _controller.RenderWindow(view, window, true);

            TMP_InputField input = view.GetComponentInChildren<TMP_InputField>(true);
            Assert.AreEqual("3", input.text);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OpenFromAdvisor_StarfighterDestinationShip_RequiresOriginalShip(bool removeShip)
        {
            Starfighter template = new Starfighter
            {
                TypeID = "fighter",
                DisplayName = "Fighter",
                ManufacturingFactionInstanceIDs = new List<string> { _playerFactionId },
            };
            _session.Game.GetFactions().Single().RebuildResearchCatalog(new[] { template });
            _session.Game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = _playerFactionId,
                    BuildingType = BuildingType.Shipyard,
                    ProductionType = ManufacturingType.Ship,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    ProcessRate = 1,
                },
                _planet.Planet
            );
            Rebellion.Game.Units.Fleet fleet = EntityFactory.CreateFleet(
                "destination-fleet",
                _playerFactionId
            );
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "destination-ship",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                StarfighterCapacity = 1,
            };
            _session.Game.AttachNode(fleet, _planet.Planet);
            _session.Game.AttachNode(ship, fleet);

            _controller.OpenFromAdvisor(_planet, _planet, FacilityWindowTab.Shipyards, ship);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConstructionWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            if (removeShip)
                _session.Game.DetachNode(ship);
            view.RequestStart();
            if (removeShip)
            {
                Assert.IsEmpty(_planet.Planet.GetManufacturingQueue());
                Assert.Contains(window, _windowManager.Windows.ToList());
                return;
            }

            Starfighter queued =
                _planet.Planet.GetManufacturingQueue()[ManufacturingType.Ship].Single()
                as Starfighter;
            Assert.IsNotNull(queued);
            Assert.AreSame(ship, queued.GetParent());
        }

        [Test]
        public void OpenFromAdvisor_DifferentTab_ReplacesExistingWindow()
        {
            _controller.OpenFromAdvisor(_planet, _planet, FacilityWindowTab.Shipyards);
            UIWindow firstWindow = _windowManager.Windows.Single();

            _controller.OpenFromAdvisor(_planet, _planet, FacilityWindowTab.Training);

            Assert.AreEqual(1, _windowManager.Windows.Count);
            Assert.AreNotSame(firstWindow, _windowManager.Windows.Single());
            Assert.AreEqual(2, _dirtyCount);
        }

        [Test]
        public void OpenFromAdvisor_SameRequest_TogglesExistingWindowClosed()
        {
            _controller.OpenFromAdvisor(_planet, _planet, FacilityWindowTab.Shipyards);

            _controller.OpenFromAdvisor(_planet, _planet, FacilityWindowTab.Shipyards);

            Assert.IsEmpty(_windowManager.Windows);
        }

        [Test]
        public void TryInitializeWindow_NonManufacturingTab_ReturnsFalse()
        {
            ConstructionWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.ConstructionWindowPrefab,
                _rootObject.transform
            );
            UIWindow window = view.GetComponent<UIWindow>();

            bool initialized = _controller.TryInitializeWindow(
                view,
                window,
                _planet,
                _sourceWindow,
                FacilityWindowTab.Manufacturing,
                _planet.Planet.InstanceID,
                null
            );

            Assert.IsFalse(initialized);
            Assert.IsNull(_controller.GetPlanet(view));
        }

        [Test]
        public void ReconcileWindow_InitializedSession_RebindsFreshPlanetProjection()
        {
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow _);
            GalaxyMapPlanet freshPlanet = new GalaxyMapPlanet(
                new GalaxyPlanetSector { InstanceID = "fresh-sector" },
                new Planet
                {
                    InstanceID = _planet.Planet.InstanceID,
                    DisplayName = "Fresh Producer",
                },
                _playerFactionId
            );

            _controller.ReconcileWindow(view, freshPlanet);

            Assert.AreSame(freshPlanet, _controller.GetPlanet(view));
        }

        [Test]
        public void TryCreateContextMenu_DefaultBuildSelection_ReturnsEnabledInformationCommands()
        {
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);
            StrategyContextMenuProviderContext context = new StrategyContextMenuProviderContext(
                window,
                new StrategyContextMenuLayout(1, 2, 3, 4, 5, 6, 177),
                null,
                10,
                20
            );

            bool created = _controller.TryCreateContextMenu(
                context,
                out ContextMenuRequest request,
                out int width
            );

            Assert.IsTrue(created);
            Assert.AreEqual(177, width);
            Assert.AreEqual(2, request.Commands.Count);
            Assert.IsTrue(
                request.Commands.Cast<StrategyMenuCommand>().All(command => command.Enabled)
            );
            Assert.AreSame(view, window.Content);
        }

        [Test]
        public void ViewDestroyed_InitializedSession_ReleasesPlanetAssociation()
        {
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow _);

            UIComponentTestHelper.InvokeLifecycle(view, "OnDestroy");

            Assert.IsNull(_controller.GetPlanet(view));
        }

        [Test]
        public void StepQuantity_BuildCount_StopsAtOneAndUsesTheDisplayedCount()
        {
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);
            TMP_InputField input = view.GetComponentInChildren<TMP_InputField>(true);
            view.RequestBuildCount("1");
            _controller.StepQuantity(view, false);
            _controller.RenderWindow(view, window, true);
            Assert.AreEqual("1", input.text);

            view.RequestBuildCount("12");
            _controller.StepQuantity(view, true);
            _controller.RenderWindow(view, window, true);
            Assert.AreEqual("13", input.text);
        }

        [Test]
        public void BuildCountSubmitted_ValidInteger_UpdatesRenderedQuantity()
        {
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);
            TMP_InputField input = view.GetComponentInChildren<TMP_InputField>(true);

            view.RequestBuildCount("12");
            _controller.RenderWindow(view, window, true);

            Assert.AreEqual("12", input.text);
            Assert.AreEqual(2, _dirtyCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RequestStart_OriginatingPresentationReplaced_DoesNotCloseItAsync(
            bool replaceGame
        )
        {
            SetBuildTemplates();
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            _controller.Initialize(_actions);
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);
            view.RequestStart();
            Assert.AreEqual(1, dispatcher.Requests.Count);
            if (replaceGame)
                _uiContext.ReplaceGame(CreateGame());
            else
                _windowManager.DestroyWindow(window);

            completion.SetResult(new PlayerRequestOutcome(true));
            await Task.Yield();

            Assert.IsNull(_closedWindow);
        }

        [Test]
        public async Task RequestStart_DestroyedViewReceivesRejection_DoesNotInvalidatePresentationAsync()
        {
            SetBuildTemplates();
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            _controller = CreateController(
                new RecordingPlayerRequestDispatcher(_ => completion.Task)
            );
            _controller.Initialize(_actions);
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);
            view.RequestStart();
            _windowManager.DestroyWindow(window);
            int dirtyBeforeCompletion = _dirtyCount;

            completion.SetResult(new PlayerRequestOutcome(false));
            await Task.Yield();

            Assert.AreEqual(dirtyBeforeCompletion, _dirtyCount);
        }

        [Test]
        public void BuildCountInputSubmitted_ValidOrder_QueuesEnteredQuantity()
        {
            SetBuildTemplates();
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow _);
            TMP_InputField input = view.GetComponentInChildren<TMP_InputField>(true);

            input.onSubmit.Invoke("12");

            ManufacturingOrder order = ManufacturingQueries.GetManufacturingOrder(
                _planet.Planet,
                ManufacturingType.Ship
            );
            Assert.IsNotNull(order);
            Assert.AreEqual(12, order.Quantity);
        }

        [Test]
        public void TrySubmitActiveWindow_ValidOrder_QueuesOrderAndClosesWindow()
        {
            SetBuildTemplates();
            OpenAdvisorWindow(out UIWindow window);

            Assert.IsTrue(_controller.OwnsSubmit);
            Assert.IsTrue(_controller.TrySubmitActiveWindow());

            Assert.IsNotNull(
                ManufacturingQueries.GetManufacturingOrder(_planet.Planet, ManufacturingType.Ship)
            );
            Assert.AreSame(window, _closedWindow);
        }

        [Test]
        public void TrySubmitActiveWindow_NoConstructionWindow_ReturnsFalse()
        {
            Assert.IsFalse(_controller.OwnsSubmit);
            Assert.IsFalse(_controller.TrySubmitActiveWindow());
        }

        [Test]
        public void OpenFromAdvisor_AfterSuccessfulOrder_RemembersProductAcrossPlanets()
        {
            CapitalShip[] templates = SetBuildTemplates();
            OrderSecondTemplate();
            _planet = CreateIdlePlanet();

            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);

            Assert.AreSame(templates[1], _controller.GetStatusTarget(view).Item);
            _controller.RenderWindow(view, window, true);
            Assert.AreEqual("1", view.GetComponentInChildren<TMP_InputField>(true).text);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OpenFromAdvisor_CancelledOrFailedOrder_DoesNotReplaceLastOrder(bool start)
        {
            CapitalShip[] templates = SetBuildTemplates();
            OrderSecondTemplate();
            _planet = CreateIdlePlanet();
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);
            SelectTemplate(view, window, 0);
            if (start)
                view.RequestStart();
            else
                view.RequestCancel();
            Assert.IsNull(
                ManufacturingQueries.GetManufacturingOrder(_planet.Planet, ManufacturingType.Ship)
            );
            _windowManager.DestroyWindow(window);

            view = OpenAdvisorWindow(out UIWindow _);

            Assert.AreSame(templates[1], _controller.GetStatusTarget(view).Item);
        }

        [Test]
        public void OpenFromAdvisor_ActiveOrder_TakesPriorityOverRememberedProduct()
        {
            CapitalShip[] templates = SetBuildTemplates();
            OrderSecondTemplate();
            Assert.IsTrue(
                _session
                    .GetService<ManufacturingCommands>()
                    .SetManufacturingOrder(
                        _planet.Planet,
                        templates[0],
                        _planet.Planet,
                        3,
                        _playerFactionId
                    )
            );

            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);

            Assert.AreSame(templates[0], _controller.GetStatusTarget(view).Item);
            _controller.RenderWindow(view, window, true);
            Assert.AreEqual("3", view.GetComponentInChildren<TMP_InputField>(true).text);
        }

        [Test]
        public void OpenFromAdvisor_UnavailableRememberedProduct_FallsBackToFirstTemplate()
        {
            CapitalShip[] templates = SetBuildTemplates();
            OrderSecondTemplate();
            _planet = CreateIdlePlanet();
            Faction faction = _session.Game.GetFactions().Single();
            faction.RebuildResearchCatalog(new IManufacturable[] { templates[0] });
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);
            Assert.AreSame(templates[0], _controller.GetStatusTarget(view).Item);
            _windowManager.DestroyWindow(window);
            faction.RebuildResearchCatalog(templates);

            view = OpenAdvisorWindow(out UIWindow _);

            Assert.AreSame(templates[1], _controller.GetStatusTarget(view).Item);
        }

        [Test]
        public void OpenFromAdvisor_NewController_DoesNotRetainRememberedProduct()
        {
            CapitalShip[] templates = SetBuildTemplates();
            OrderSecondTemplate();
            _planet = CreateIdlePlanet();
            _controller = CreateController();
            _controller.Initialize(_actions);

            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow _);

            Assert.AreSame(templates[0], _controller.GetStatusTarget(view).Item);
        }

        [Test]
        public void OpenFromAdvisor_DifferentManufacturingTab_DoesNotReuseOtherTabsProduct()
        {
            CapitalShip[] ships = SetBuildTemplates();
            OrderSecondTemplate();
            _planet = CreateIdlePlanet();
            Regiment[] troops =
            {
                new Regiment { TypeID = "alpha", DisplayName = "Alpha" },
                new Regiment { TypeID = "beta", DisplayName = "Beta" },
            };
            foreach (Regiment troop in troops)
                troop.ManufacturingFactionInstanceIDs = new List<string> { _playerFactionId };
            _session
                .Game.GetFactions()
                .Single()
                .RebuildResearchCatalog(ships.Cast<IManufacturable>().Concat(troops).ToArray());
            _controller.OpenFromAdvisor(_planet, _planet, FacilityWindowTab.Training);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConstructionWindowView view);
            Assert.AreSame(troops[0], _controller.GetStatusTarget(view).Item);
            _windowManager.DestroyWindow(window);

            view = OpenAdvisorWindow(out UIWindow _);

            Assert.AreSame(ships[1], _controller.GetStatusTarget(view).Item);
        }

        /// <summary>
        /// Supplies two zero-maintenance templates and a working shipyard.
        /// </summary>
        /// <returns>The templates in alphabetical order.</returns>
        private CapitalShip[] SetBuildTemplates()
        {
            CapitalShip[] templates =
            {
                new CapitalShip { TypeID = "alpha", DisplayName = "Alpha" },
                new CapitalShip { TypeID = "beta", DisplayName = "Beta" },
            };
            foreach (CapitalShip template in templates)
                template.ManufacturingFactionInstanceIDs = new List<string> { _playerFactionId };
            _session.Game.GetFactions().Single().RebuildResearchCatalog(templates);
            _session.Game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = _playerFactionId,
                    BuildingType = BuildingType.Shipyard,
                    ProductionType = ManufacturingType.Ship,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    ProcessRate = 1,
                },
                _planet.Planet
            );
            return templates;
        }

        /// <summary>
        /// Orders the second template and destroys its construction window.
        /// </summary>
        private void OrderSecondTemplate()
        {
            ConstructionWindowView view = OpenAdvisorWindow(out UIWindow window);
            SelectTemplate(view, window, 1);
            view.RequestBuildCount("2");
            view.RequestStart();
            ManufacturingOrder order = ManufacturingQueries.GetManufacturingOrder(
                _planet.Planet,
                ManufacturingType.Ship
            );
            Assert.IsNotNull(order);
            Assert.AreEqual("beta", order.ProductTypeID);
            _windowManager.DestroyWindow(window);
        }

        /// <summary>
        /// Creates another owned planet without an active manufacturing order.
        /// </summary>
        /// <returns>The idle strategy planet.</returns>
        private GalaxyMapPlanet CreateIdlePlanet()
        {
            Planet planet = new Planet
            {
                InstanceID = "idle-producer",
                DisplayName = "Idle Producer",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            };
            GalaxyPlanetSector sector = _session
                .Game.GetGalaxyMap()
                .GetChildren<GalaxyPlanetSector>()
                .Single();
            _session.Game.AttachNode(planet, sector);
            return new GalaxyMapPlanet(sector, planet, _playerFactionId);
        }

        /// <summary>
        /// Selects a template through its authored dropdown button.
        /// </summary>
        /// <param name="view">The construction view.</param>
        /// <param name="window">The owning window.</param>
        /// <param name="index">The requested template index.</param>
        private void SelectTemplate(ConstructionWindowView view, UIWindow window, int index)
        {
            view.RequestToggleDropdown();
            _controller.RenderWindow(view, window, true);
            StrategyDropdownItemView row = view.GetComponentsInChildren<StrategyDropdownItemView>(
                    true
                )
                .Single(item => item.name == $"DropdownItemRow{index}");
            UIComponentTestHelper.InvokeLifecycle(row, "Awake");
            row.GetComponentInChildren<Button>(true).onClick.Invoke();
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <returns>The created controller.</returns>
        /// <param name="playerRequests">Overrides request completion for deferred-operation tests.</param>
        private ConstructionWindowController CreateController(
            IPlayerRequestDispatcher playerRequests = null
        )
        {
            return new ConstructionWindowController(
                _session,
                playerRequests ?? TestPlayerRequests.Create(_session, () => _playerFactionId),
                () => _uiContext,
                _windowLayer,
                _windowManager,
                (x, y) => new Vector2Int(x + 17, y + 19),
                () => new Vector2Int(141, 73),
                window => _closedWindow = window,
                () => _dirtyCount++,
                instanceId => _session.Game.GetSceneNodeByInstanceID<ISceneNode>(instanceId)
            );
        }

        /// <summary>
        /// Creates game.
        /// </summary>
        /// <returns>The created game.</returns>
        private GameRoot CreateGame()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = _playerFactionId });
            game.Summary.PlayerFactionID = _playerFactionId;
            game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            return game;
        }

        /// <summary>
        /// Creates planet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <returns>The created planet.</returns>
        private GalaxyMapPlanet CreatePlanet(GameRoot game)
        {
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector
            {
                InstanceID = "sector",
                DisplayName = "Core Sector",
            };
            game.AttachNode(planetSector, game.GetGalaxyMap());
            Planet planet = new Planet
            {
                InstanceID = "producer",
                DisplayName = "Corellia",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
                EnergyCapacity = 1,
            };
            game.AttachNode(planet, planetSector);
            return new GalaxyMapPlanet(planetSector, planet, _playerFactionId);
        }

        /// <summary>
        /// Creates source window.
        /// </summary>
        /// <returns>The created source window.</returns>
        private UIWindow CreateSourceWindow()
        {
            GameObject sourceObject = new GameObject(
                "FacilityWindow",
                typeof(RectTransform),
                typeof(UIWindow)
            );
            sourceObject.transform.SetParent(_rootObject.transform, false);
            UIWindow window = sourceObject.GetComponent<UIWindow>();
            window.Configure(500, 20, 30, 100, 80, false, true, false);
            return window;
        }

        /// <summary>
        /// Opens advisor window.
        /// </summary>
        /// <param name="window">Receives the window.</param>
        /// <returns>The result of open advisor window.</returns>
        private ConstructionWindowView OpenAdvisorWindow(out UIWindow window)
        {
            _controller.OpenFromAdvisor(_planet, _planet, FacilityWindowTab.Shipyards);
            window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConstructionWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            return view;
        }

        private sealed class TestActions : IConstructionWindowActions
        {
            /// <summary>
            /// Opens construction info.
            /// </summary>
            /// <param name="item">The item.</param>
            public void OpenConstructionInfo(ISceneNode item) { }

            /// <summary>
            /// Opens construction status.
            /// </summary>
            /// <param name="target">The target.</param>
            public void OpenConstructionStatus(StrategyStatusTarget target) { }
        }
    }
}
