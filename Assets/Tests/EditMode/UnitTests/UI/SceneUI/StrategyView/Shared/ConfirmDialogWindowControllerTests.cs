using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Shared
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class ConfirmDialogWindowControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private ConfirmDialogWindowController _controller;
        private int _confirmedCount;
        private int _dirtyCount;
        private GameObject _rootObject;
        private List<string> _playedSounds;
        private UIWindow _requestedCloseWindow;
        private CapitalShip _sourceShip;
        private Dictionary<string, Texture2D> _textures;
        private UIContext _uiContext;
        private StrategyWindowLayerView _windowLayer;
        private UIWindowManager _windowManager;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _confirmedCount = 0;
            _dirtyCount = 0;
            _requestedCloseWindow = null;
            GameRoot game = CreateGame();
            _textures = new Dictionary<string, Texture2D>
            {
                { "confirm-background", new Texture2D(1, 1) },
                { "scrap-title", new Texture2D(1, 1) },
            };
            _uiContext = new UIContext(
                game,
                CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>()),
                path => _textures.TryGetValue(path, out Texture2D texture) ? texture : null
            );
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _sourceShip = CreateSourceShip(game);
            _playedSounds = new List<string>();
            _controller = CreateController();
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_rootObject);
            foreach (Texture2D texture in _textures.Values)
                UnityEngine.Object.DestroyImmediate(texture);
        }

        [Test]
        public void Constructor_NullRequiredDependency_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new ConfirmDialogWindowController(
                    null,
                    _ => { },
                    _windowLayer,
                    _windowManager,
                    () => Vector2Int.zero,
                    _ => { },
                    () => { }
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                new ConfirmDialogWindowController(
                    () => _uiContext,
                    _ => { },
                    _windowLayer,
                    _windowManager,
                    () => Vector2Int.zero,
                    _ => { },
                    null
                )
            );
        }

        [Test]
        public void BindWindow_NullView_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _controller.BindWindow(null));
        }

        [Test]
        public void OpenScrap_ValidSelection_CreatesModalSessionPlaysPromptAndMarksDirty()
        {
            _controller.OpenScrap(new ISceneNode[] { _sourceShip }, ConfirmAsync);

            UIWindow window = _windowManager.Windows.Single();
            Assert.AreEqual("ConfirmDialogWindow", window.Content.name);
            Assert.AreEqual(new Vector2Int(122, 81), new Vector2Int(window.X, window.Y));
            Assert.IsTrue(window.Modal);
            Assert.AreEqual(1, _dirtyCount);
            CollectionAssert.AreEqual(
                new[]
                {
                    _uiContext.GetPlayerFactionTheme().ConfirmDialogTheme.ScrapRetireSoundPath,
                },
                _playedSounds
            );
        }

        [Test]
        public void RenderWindows_OpenScrap_RendersPromptSelectionAndConfiguredArtwork()
        {
            _controller.OpenScrap(new ISceneNode[] { _sourceShip }, ConfirmAsync);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");

            _controller.RenderWindows();

            string[] lines = GetVisibleLines(view);
            CollectionAssert.AreEqual(new[] { "Scrap these units?", "Assault Frigate" }, lines);
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetPlayerFactionTheme().ConfirmDialogTheme.BackgroundImagePath
                ),
                FindImage(view, "BackgroundImage").texture
            );
            Assert.IsTrue(view.gameObject.activeSelf);
        }

        [Test]
        public void RenderWindows_ScrapFleet_ListsOnlyShipsAndUnitsLostWithFleet()
        {
            GameFleet fleet = _sourceShip.GetParentOfType<GameFleet>();
            _sourceShip.StarfighterCapacity = 2;
            _uiContext.Game.AttachNode(
                new Starfighter
                {
                    InstanceID = "aboard",
                    DisplayName = "Fighter",
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _sourceShip
            );
            _uiContext.Game.AttachNode(
                new Starfighter
                {
                    InstanceID = "inbound",
                    DisplayName = "Inbound",
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    Movement = TestMovement.Create(transitTicks: 5),
                },
                _sourceShip
            );
            _uiContext.Game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "queued",
                    DisplayName = "Queued",
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Building,
                },
                fleet
            );
            _uiContext.Game.AttachNode(
                new SpecialForces
                {
                    InstanceID = "training",
                    DisplayName = "Infiltrators",
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Building,
                },
                _sourceShip
            );
            _controller.OpenScrap(new ISceneNode[] { fleet }, ConfirmAsync);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");

            _controller.RenderWindows();

            CollectionAssert.AreEqual(
                new[]
                {
                    "Scrap these units?",
                    fleet.GetDisplayName(),
                    "  Also scrapped: Assault Frigate",
                    "  Also scrapped: Fighter",
                    "  Also scrapped: Infiltrators",
                },
                GetVisibleLines(view)
            );
        }

        [Test]
        public void RenderWindows_OpenScrapWithCarriedUnits_ListsDestroyedChildrenAndOmitsOfficer()
        {
            _sourceShip.StarfighterCapacity = 1;
            _sourceShip.RegimentCapacity = 1;
            Starfighter fighter = new Starfighter
            {
                InstanceID = "fighter",
                DisplayName = "X-wing Squadron",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Regiment regiment = new Regiment
            {
                InstanceID = "regiment",
                DisplayName = "SpecForce Regiment",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                DisplayName = "Infiltrators",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = new Officer
            {
                InstanceID = "officer",
                DisplayName = "General Dodonna",
                OwnerInstanceID = _playerFactionId,
            };
            _uiContext.Game.AttachNode(fighter, _sourceShip);
            _uiContext.Game.AttachNode(regiment, _sourceShip);
            _uiContext.Game.AttachNode(specialForces, _sourceShip);
            _uiContext.Game.AttachNode(officer, _sourceShip);

            _controller.OpenScrap(new ISceneNode[] { _sourceShip }, ConfirmAsync);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");

            _controller.RenderWindows();

            CollectionAssert.AreEqual(
                new[]
                {
                    "Scrap these units?",
                    "Assault Frigate",
                    "  Also scrapped: X-wing Squadron",
                    "  Also scrapped: SpecForce Regiment",
                    "  Also scrapped: Infiltrators",
                },
                GetVisibleLines(view)
            );
        }

        [Test]
        public void CancelButton_OpenScrap_ClosesWithoutInvokingAction()
        {
            ConfirmDialogWindowView view = OpenScrapAndInitializeView(out UIWindow window);

            FindButton(view, "CancelButtonImage").onClick.Invoke();

            Assert.AreSame(window, _requestedCloseWindow);
            Assert.AreEqual(0, _confirmedCount);
        }

        [Test]
        public void ConfirmButton_OpenScrap_InvokesActionAndClosesDialog()
        {
            ConfirmDialogWindowView view = OpenScrapAndInitializeView(out UIWindow window);

            FindButton(view, "ConfirmButtonImage").onClick.Invoke();

            Assert.AreEqual(1, _confirmedCount);
            Assert.AreSame(window, _requestedCloseWindow);
        }

        [Test]
        public void ConfirmButton_OperationRejected_KeepsDialogOpenUntilLocalCancellation()
        {
            _controller.OpenScrap(new ISceneNode[] { _sourceShip }, () => Task.FromResult(false));
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");

            FindButton(view, "ConfirmButtonImage").onClick.Invoke();

            Assert.That(_requestedCloseWindow, Is.Null);
            Assert.DoesNotThrow(() => _controller.RenderWindow(view, window));
            FindButton(view, "CancelButtonImage").onClick.Invoke();
            Assert.That(_requestedCloseWindow, Is.SameAs(window));
        }

        [Test]
        public async Task ConfirmButton_OperationPending_ClosesOnlyAfterAcceptanceAsync()
        {
            TaskCompletionSource<bool> completion = new TaskCompletionSource<bool>();
            _controller.OpenScrap(new ISceneNode[] { _sourceShip }, () => completion.Task);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");

            FindButton(view, "ConfirmButtonImage").onClick.Invoke();
            Assert.That(_requestedCloseWindow, Is.Null);
            completion.SetResult(true);
            await Task.Yield();

            Assert.That(_requestedCloseWindow, Is.SameAs(window));
        }

        [Test]
        public void ConfirmButton_RepeatedChoice_InvokesActionOnce()
        {
            ConfirmDialogWindowView view = OpenScrapAndInitializeView(out _);
            Button confirmButton = FindButton(view, "ConfirmButtonImage");

            confirmButton.onClick.Invoke();
            confirmButton.onClick.Invoke();

            Assert.AreEqual(1, _confirmedCount);
        }

        [Test]
        public void OpenStopConstruction_NullAction_DoesNotKeepWindowOrPlayAudio()
        {
            _controller.OpenStopConstruction(new ISceneNode[] { _sourceShip }, null);

            Assert.IsEmpty(_windowManager.Windows);
            Assert.IsEmpty(_playedSounds);
        }

        [Test]
        public void OpenStopConstruction_Selection_RendersPromptAndPlaysStopSound()
        {
            Building building = new Building { DisplayName = "Shield Generator" };

            _controller.OpenStopConstruction(new ISceneNode[] { building }, ConfirmAsync);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindows();

            Assert.AreEqual(
                "Are you sure you want to stop construction of the following? Shield Generator",
                string.Join(" ", GetVisibleLines(view))
            );
            CollectionAssert.AreEqual(
                new[]
                {
                    _uiContext.GetPlayerFactionTheme().ConfirmDialogTheme.StopConstructionSoundPath,
                },
                _playedSounds
            );
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OpenRetire_Selection_RendersPromptAndPlaysRetireSound()
        {
            Officer officer = new Officer { DisplayName = "General Veers" };

            _controller.OpenRetire(new ISceneNode[] { officer }, ConfirmAsync);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindows();

            CollectionAssert.AreEqual(
                new[] { "Retire these personnel?", "General Veers" },
                GetVisibleLines(view)
            );
            CollectionAssert.AreEqual(
                new[]
                {
                    _uiContext.GetPlayerFactionTheme().ConfirmDialogTheme.ScrapRetireSoundPath,
                },
                _playedSounds
            );
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OpenMove_Selection_RendersProvidedTransitTimeWithoutPromptSound()
        {
            _controller.OpenMove(new ISceneNode[] { _sourceShip }, 12, ConfirmAsync);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindows();

            CollectionAssert.AreEqual(
                new[] { "Transit Time in Days 12", "Assault Frigate" },
                GetVisibleLines(view)
            );
            Assert.IsEmpty(_playedSounds);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OpenMissionAbort_Mission_RendersOriginalPromptWithoutPromptSound()
        {
            Mission mission = new TestMission { DisplayName = "Diplomacy" };

            _controller.OpenMissionAbort(mission, ConfirmAsync);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindows();

            CollectionAssert.AreEqual(
                new[] { "Are you sure you want to abort this mission?" },
                GetVisibleLines(view)
            );
            Assert.IsEmpty(_playedSounds);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OpenMissionAbort_MultipleMissions_RendersCountedPromptWithoutPromptSound()
        {
            Mission firstMission = new TestMission { DisplayName = "Diplomacy" };
            Mission secondMission = new TestMission { DisplayName = "Espionage" };

            _controller.OpenMissionAbort(new[] { firstMission, secondMission }, ConfirmAsync);
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            _controller.RenderWindows();

            CollectionAssert.AreEqual(
                new[] { "Are you sure you want to abort these 2 missions?" },
                GetVisibleLines(view)
            );
            Assert.IsEmpty(_playedSounds);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void ViewDestroyed_InitializedSession_ReleasesSessionState()
        {
            ConfirmDialogWindowView view = OpenScrapAndInitializeView(out UIWindow window);

            UIComponentTestHelper.InvokeLifecycle(view, "OnDestroy");

            Assert.Throws<InvalidOperationException>(() => _controller.RenderWindow(view, window));
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <returns>The created controller.</returns>
        private ConfirmDialogWindowController CreateController()
        {
            return new ConfirmDialogWindowController(
                () => _uiContext,
                path => _playedSounds?.Add(path),
                _windowLayer,
                _windowManager,
                () => new Vector2Int(122, 81),
                window => _requestedCloseWindow = window,
                () => _dirtyCount++
            );
        }

        private sealed class TestMission : Mission
        {
            /// <summary>
            /// Creates node copy.
            /// </summary>
            /// <returns>The created node copy.</returns>
            protected override BaseSceneNode CreateNodeCopy() => new TestMission();

            /// <summary>
            /// Checks whether the repeat after completion condition is met.
            /// </summary>
            /// <param name="game">The game.</param>
            /// <returns>True when the repeat after completion condition is met; otherwise false.</returns>
            public override bool ShouldRepeatAfterCompletion(GameRoot game) => false;
        }

        /// <summary>
        /// Creates game.
        /// </summary>
        /// <returns>The created game.</returns>
        private static GameRoot CreateGame()
        {
            GameRoot game = TestGame.Create(new GameConfig());
            game.GetFactions().Add(new Faction { InstanceID = _playerFactionId });
            game.Summary.PlayerFactionID = _playerFactionId;
            game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            return game;
        }

        /// <summary>
        /// Creates the confirmation theme required by the controller fixture.
        /// </summary>
        /// <returns>A theme library containing default and player-faction themes.</returns>
        private static FactionThemeLibrary CreateThemeLibrary()
        {
            ConfirmDialogTheme confirmDialogTheme = new ConfirmDialogTheme
            {
                BackgroundImagePath = "confirm-background",
                ScrapTitleImagePath = "scrap-title",
                ScrapRetireSoundPath = "scrap-retire",
                StopConstructionSoundPath = "stop-construction",
            };
            return new FactionThemeLibrary(
                new FactionThemes
                {
                    new FactionTheme { FactionInstanceID = "DEFAULT" },
                    new FactionTheme
                    {
                        FactionInstanceID = _playerFactionId,
                        ConfirmDialogTheme = confirmDialogTheme,
                    },
                }
            );
        }

        /// <summary>
        /// Creates source ship.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <returns>The created source ship.</returns>
        private static CapitalShip CreateSourceShip(GameRoot game)
        {
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector { InstanceID = "sector" };
            game.AttachNode(planetSector, game.GetGalaxyMap());
            Planet planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            };
            game.AttachNode(planet, planetSector);
            GameFleet fleet = new GameFleet
            {
                InstanceID = "fleet",
                DisplayName = "First Fleet",
                OwnerInstanceID = _playerFactionId,
            };
            game.AttachNode(fleet, planet);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                DisplayName = "Assault Frigate",
                OwnerInstanceID = _playerFactionId,
                Hyperdrive = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(ship, fleet);
            return ship;
        }

        /// <summary>
        /// Opens scrap and initialize view.
        /// </summary>
        /// <param name="window">Receives the window.</param>
        /// <returns>The result of open scrap and initialize view.</returns>
        private ConfirmDialogWindowView OpenScrapAndInitializeView(out UIWindow window)
        {
            _controller.OpenScrap(new ISceneNode[] { _sourceShip }, ConfirmAsync);
            window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            return view;
        }

        /// <summary>
        /// Executes confirm.
        /// </summary>
        /// <returns>The completed fixture action.</returns>
        private Task<bool> ConfirmAsync()
        {
            _confirmedCount++;
            return Task.FromResult(true);
        }

        /// <summary>
        /// Gets visible lines.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The requested visible lines.</returns>
        private static string[] GetVisibleLines(ConfirmDialogWindowView view)
        {
            return view.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Where(text => text.gameObject.activeSelf)
                .Select(text => text.text)
                .ToArray();
        }

        /// <summary>
        /// Finds button.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching button.</returns>
        private static Button FindButton(ConfirmDialogWindowView view, string objectName)
        {
            return view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == objectName);
        }

        /// <summary>
        /// Finds image.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching image.</returns>
        private static RawImage FindImage(ConfirmDialogWindowView view, string objectName)
        {
            return view.GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == objectName);
        }
    }
}
