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
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Missions
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class MissionCreateWindowControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _opponentFactionId = "FNIMP1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private TestActions _actions;
        private UIWindow _closedWindow;
        private MissionCreateWindowController _controller;
        private int _dirtyCount;
        private GameRoot _game;
        private GameSession _session;
        private GameObject _rootObject;
        private SpecialForces _specialForces;
        private bool _showMissionOdds;
        private int _showMissionOddsSaveCount;
        private StrategyMissionTarget _target;
        private UIContext _uiContext;
        private StrategyWindowLayerView _windowLayer;
        private UIWindowManager _windowManager;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _closedWindow = null;
            _dirtyCount = 0;
            _showMissionOdds = true;
            _showMissionOddsSaveCount = 0;
            _game = CreateGame(out Planet origin, out GalaxyMapPlanet targetPlanet);
            _session = TestContent.CreateGameSession(_game);
            _uiContext = TestContent.CreateUIContext(
                _game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _specialForces = new SpecialForces
            {
                InstanceID = "recon-team",
                DisplayName = "Recon Team",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                AllowedMissionTypeIDs = new List<string> { ReconnaissanceMission.MissionTypeID },
            };
            _game.AttachNode(_specialForces, origin);
            _target = new StrategyMissionTarget(targetPlanet, targetPlanet.Planet);
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _windowManager.WindowCloseRequested += window =>
            {
                _closedWindow = window;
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
        public void Constructor_NullServices_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new MissionCreateWindowController(
                    null,
                    TestPlayerRequests.RejectAll(),
                    () => _uiContext,
                    _ => { },
                    _windowLayer,
                    _windowManager,
                    () => Vector2Int.zero,
                    _ => { },
                    () => { }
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
            MissionCreateWindowController controller = CreateController();
            MissionCreateWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.MissionCreateWindowPrefab,
                _rootObject.transform
            );

            Assert.Throws<InvalidOperationException>(() => controller.BindWindow(view));
        }

        [Test]
        public void Open_InvalidParticipantSelection_DestroysRejectedWindow()
        {
            _controller.Open(_target, Array.Empty<ISceneNode>());

            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(0, _dirtyCount);
        }

        [Test]
        public void CanOpen_ReconnaissanceParticipantAndUnvisitedEnemyPlanet_ReturnsTrue()
        {
            bool canOpen = _controller.CanOpen(
                _target,
                new ISceneNode[] { _specialForces },
                _playerFactionId
            );

            Assert.IsTrue(canOpen);
        }

        [Test]
        public void CanOpen_ReconnaissanceParticipantAndVisitedEnemyPlanet_ReturnsTrue()
        {
            _target.Planet.Planet.AddVisitor(_playerFactionId);

            bool canOpen = _controller.CanOpen(
                _target,
                new ISceneNode[] { _specialForces },
                _playerFactionId
            );

            Assert.IsTrue(canOpen);
        }

        [Test]
        public void CanOpen_ReconnaissanceParticipantAndFriendlyPlanet_ReturnsFalse()
        {
            _target.Planet.Planet.OwnerInstanceID = _playerFactionId;

            bool canOpen = _controller.CanOpen(
                _target,
                new ISceneNode[] { _specialForces },
                _playerFactionId
            );

            Assert.IsFalse(canOpen);
        }

        [Test]
        public void Open_ValidSelection_CreatesNamedModalWindowAtAuthoredPosition()
        {
            MissionCreateWindowView view = OpenWindow(out UIWindow window);

            Assert.AreEqual(
                $"MissionCreateWindow-{_target.Planet.Planet.GetDisplayName()}",
                view.name
            );
            Assert.AreEqual(new Vector2Int(141, 73), new Vector2Int(window.X, window.Y));
            Assert.IsTrue(window.Modal);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void Open_SameTarget_TogglesExistingWindowClosed()
        {
            OpenWindow(out UIWindow firstWindow);

            _controller.Open(_target, new ISceneNode[] { _specialForces });

            Assert.AreSame(firstWindow, _closedWindow);
            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void InfoButton_InitializedSession_RoutesSemanticAction()
        {
            MissionCreateWindowView view = OpenWindow(out UIWindow window);

            FindButton(view, "InfoButtonImage").onClick.Invoke();

            Assert.AreEqual(1, _actions.InfoCount);
            Assert.AreSame(window, _windowManager.ActiveWindow);
        }

        [Test]
        public void RenderWindow_WithAMovedMissionDropdown_KeepsItsPopupWithTheButton()
        {
            MissionCreateWindowView view = OpenWindow(out UIWindow window);
            RectTransform button = (RectTransform)FindButton(view, "DropdownButtonImage").transform;
            RectTransform popup = view.GetComponentsInChildren<RectTransform>(true)
                .Single(rect => rect.name == "Dropdown");
            RectInt buttonBounds = UILayout.GetSourceRect(button);
            RectInt popupBounds = UILayout.GetSourceRect(popup);
            Vector2Int offset = new(14, -20);
            MissionCreateWindowTheme theme = _uiContext
                .GetPlayerFactionTheme()
                .StrategyWindows.MissionCreate;
            MissionCreateWindowLayout original = theme.Layout;
            try
            {
                theme.Layout = new MissionCreateWindowLayout
                {
                    MissionDropdownButtonArea = new SourceRectLayout
                    {
                        X = buttonBounds.x + offset.x,
                        Y = buttonBounds.y + offset.y,
                        Width = buttonBounds.width,
                        Height = buttonBounds.height,
                    },
                };

                _controller.RenderWindow(view, window);

                Assert.That(
                    UILayout.GetSourceRect(button).position,
                    Is.EqualTo(buttonBounds.position + offset)
                );
                Assert.That(
                    UILayout.GetSourceRect(popup).position,
                    Is.EqualTo(popupBounds.position + offset)
                );
            }
            finally
            {
                theme.Layout = original;
            }
        }

        [Test]
        public void ChangeTab_ActiveMission_SwitchesBetweenMissionAndPersonnel()
        {
            MissionCreateWindowView view = OpenWindow(out UIWindow window);
            var mission = view.transform.Find("MissionSelection").gameObject;
            _controller.ChangeTab(view);
            _controller.RenderWindow(view, window);
            Assert.IsFalse(mission.activeSelf);
            _controller.ChangeTab(view);
            _controller.RenderWindow(view, window);
            Assert.IsTrue(mission.activeSelf);
        }

        [Test]
        public void DropdownButton_InitializedSession_ChangesLocalStateAndInvalidates()
        {
            MissionCreateWindowView view = OpenWindow(out UIWindow window);

            FindButton(view, "DropdownButtonImage").onClick.Invoke();

            Assert.AreEqual(2, _dirtyCount);
            Assert.AreSame(window, _windowManager.ActiveWindow);
        }

        /// <summary>
        /// Offers repeat entries only for missions whose picker option supports them.
        /// </summary>
        /// <param name="espionage">Whether to use repeatable espionage instead of reconnaissance.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void DropdownButton_MissionRepeatPolicy_OffersExpectedChoices(bool espionage)
        {
            if (espionage)
            {
                _specialForces.AllowedMissionTypeIDs = new List<string>
                {
                    EspionageMission.MissionTypeID,
                };
                _target.Planet.Planet.AddVisitor(_playerFactionId);
            }
            MissionCreateWindowView view = OpenWindow(out UIWindow window);
            FindButton(view, "DropdownButtonImage").onClick.Invoke();
            _controller.RenderWindow(view, window);
            StrategyDropdownItemView[] rows =
                view.GetComponentsInChildren<StrategyDropdownItemView>(true)
                    .Where(row => row.gameObject.activeSelf)
                    .OrderBy(row => row.Index)
                    .ToArray();
            string[] labels = rows.Select(row =>
                    row.GetComponentsInChildren<TextMeshProUGUI>(true)
                        .Single(text => text.name == "ItemTextField")
                        .text
                )
                .ToArray();

            CollectionAssert.AreEqual(
                espionage
                    ? new[] { "Espionage", "Espionage (Repeat)" }
                    : new[] { "Reconnaissance" },
                labels
            );
            Assert.AreEqual(355, UILayout.GetSourceRect((RectTransform)view.transform).height);
            Assert.AreEqual(1, view.GetComponentsInChildren<UICheckboxView>(true).Length);
        }

        [Test]
        public void MissionOddsCheckbox_InitializedSession_ChangesVisibilityAndInvalidates()
        {
            MissionCreateWindowView view = OpenWindow(out UIWindow window);
            UICheckboxView checkbox = view.GetComponentInChildren<UICheckboxView>(true);
            UIComponentTestHelper.InvokeLifecycle(checkbox, "Awake");
            _controller.RenderWindow(view, window);

            checkbox.GetComponent<Toggle>().isOn = false;
            _controller.RenderWindow(view, window);

            Assert.IsFalse(checkbox.IsChecked);
            Assert.AreEqual(2, _dirtyCount);
            Assert.IsFalse(_showMissionOdds);
            Assert.AreEqual(1, _showMissionOddsSaveCount);
            Assert.AreSame(window, _windowManager.ActiveWindow);
        }

        [Test]
        public void MissionOddsCheckbox_PersistedHiddenState_InitializesHidden()
        {
            _showMissionOdds = false;

            MissionCreateWindowView view = OpenWindow(out UIWindow window);
            UICheckboxView checkbox = view.GetComponentInChildren<UICheckboxView>(true);
            UIComponentTestHelper.InvokeLifecycle(checkbox, "Awake");
            _controller.RenderWindow(view, window);

            Assert.IsFalse(checkbox.IsChecked);
            Assert.AreEqual(0, _showMissionOddsSaveCount);
        }

        [Test]
        public void RenderWindow_HiddenDepartureDefenders_UpdatesOddsOnlyWhenObserved()
        {
            Planet origin = _specialForces.GetParentOfType<Planet>();
            origin.OwnerInstanceID = _opponentFactionId;
            Regiment hidden = new Regiment
            {
                InstanceID = "hidden-guard",
                OwnerInstanceID = _opponentFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(hidden, origin);
            _game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            Planet observedOrigin = (Planet)origin.CreateCopy();
            _controller = CreateController(getObservedPlanet: id =>
                id == origin.InstanceID ? observedOrigin : _target.Planet.Planet
            );
            _controller.Initialize(_actions);

            MissionCreateWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            TextMeshProUGUI label = view.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text =>
                    text.name == "FoilOddsTextField" && text.gameObject.activeInHierarchy
                );

            Assert.AreEqual("FOILED\n~0%", label.text);

            Regiment observedGuard = (Regiment)hidden.CreateCopy();
            observedGuard.SetParent(observedOrigin);
            observedOrigin.AddChild(observedGuard);
            _controller.RenderWindow(view, window);
            Assert.AreEqual("FOILED\n~100%", label.text);
        }

        [Test]
        public void CancelButton_InitializedSession_ClosesOwningWindow()
        {
            MissionCreateWindowView view = OpenWindow(out UIWindow window);

            FindButton(view, "CancelButtonImage").onClick.Invoke();

            Assert.AreSame(window, _closedWindow);
            Assert.IsEmpty(_windowManager.Windows);
        }

        [Test]
        public void RenderWindow_InciteWithStrongGarrison_ShowsZeroSuccessInGameView()
        {
            Planet planet = _target.Planet.Planet;
            planet.PopularSupport = new Dictionary<string, int>
            {
                { _opponentFactionId, 50 },
                { _playerFactionId, 50 },
            };
            planet.AddVisitor(_playerFactionId);
            _specialForces.AllowedMissionTypeIDs = new List<string>
            {
                InciteUprisingMission.MissionTypeID,
            };
            _game.Config.ProbabilityTables.Mission.InciteUprising = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            for (int index = 0; index < 20; index++)
                _game.AttachNode(
                    new Regiment
                    {
                        InstanceID = $"guard-{index}",
                        OwnerInstanceID = _opponentFactionId,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    planet
                );

            MissionCreateWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);

            TextMeshProUGUI label = view.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text =>
                    text.name == "OverallSuccessOddsTextField" && text.gameObject.activeInHierarchy
                );
            Assert.AreEqual("SUCCESS\n~0%", label.text);
        }

        [Test]
        public void ViewDestroyed_InitializedSession_RejectsFurtherRendering()
        {
            MissionCreateWindowView view = OpenWindow(out UIWindow window);

            UIComponentTestHelper.InvokeLifecycle(view, "OnDestroy");

            Assert.Throws<InvalidOperationException>(() => _controller.RenderWindow(view, window));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ConfirmButton_OriginatingPresentationReplaced_DoesNotCloseItAsync(
            bool replaceGame
        )
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            _controller.Initialize(_actions);
            MissionCreateWindowView view = OpenWindow(out UIWindow window);
            FindButton(view, "OkButtonImage").onClick.Invoke();
            Assert.AreEqual(1, dispatcher.Requests.Count);
            if (replaceGame)
                _uiContext.ReplaceGame(CreateGame(out _, out _));
            else
                _windowManager.DestroyWindow(window);

            completion.SetResult(new PlayerRequestOutcome(true));
            await Task.Yield();

            Assert.IsNull(_closedWindow);
        }

        [Test]
        public void TrySubmitActiveWindow_ActiveMissionWindow_SubmitsMission()
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            _controller.Initialize(_actions);
            OpenWindow(out _);

            Assert.IsTrue(_controller.OwnsSubmit);
            Assert.IsTrue(_controller.TrySubmitActiveWindow());
            Assert.AreEqual(1, dispatcher.Requests.Count);
        }

        [Test]
        public void TrySubmitActiveWindow_NoMissionWindow_ReturnsFalse()
        {
            Assert.IsFalse(_controller.OwnsSubmit);
            Assert.IsFalse(_controller.TrySubmitActiveWindow());
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <returns>The created controller.</returns>
        /// <param name="playerRequests">Overrides request completion for deferred-operation tests.</param>
        /// <param name="getObservedPlanet">Overrides the observed-planet lookup.</param>
        private MissionCreateWindowController CreateController(
            IPlayerRequestDispatcher playerRequests = null,
            Func<string, Planet> getObservedPlanet = null
        )
        {
            return new MissionCreateWindowController(
                _session,
                playerRequests ?? TestPlayerRequests.Create(_session, () => _playerFactionId),
                () => _uiContext,
                _ => { },
                _windowLayer,
                _windowManager,
                () => new Vector2Int(141, 73),
                CloseWindow,
                () => _dirtyCount++,
                getObservedPlanet: getObservedPlanet,
                getShowMissionOdds: () => _showMissionOdds,
                setShowMissionOdds: visible =>
                {
                    _showMissionOdds = visible;
                    _showMissionOddsSaveCount++;
                }
            );
        }

        /// <summary>
        /// Creates game.
        /// </summary>
        /// <param name="origin">Receives the origin.</param>
        /// <param name="targetPlanet">Receives the target planet.</param>
        /// <returns>The created game.</returns>
        private GameRoot CreateGame(out Planet origin, out GalaxyMapPlanet targetPlanet)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = _playerFactionId });
            game.GetFactions().Add(new Faction { InstanceID = _opponentFactionId });
            game.Summary.PlayerFactionID = _playerFactionId;
            game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector
            {
                InstanceID = "sector",
                DisplayName = "Core Sector",
            };
            game.AttachNode(planetSector, game.GetGalaxyMap());
            origin = new Planet
            {
                InstanceID = "origin",
                DisplayName = "Origin",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            };
            Planet target = new Planet
            {
                InstanceID = "target",
                DisplayName = "Target",
                OwnerInstanceID = _opponentFactionId,
                IsColonized = true,
            };
            game.AttachNode(origin, planetSector);
            game.AttachNode(target, planetSector);
            targetPlanet = new GalaxyMapPlanet(planetSector, target, _playerFactionId);
            return game;
        }

        /// <summary>
        /// Executes close window.
        /// </summary>
        /// <param name="window">The window.</param>
        private void CloseWindow(UIWindow window)
        {
            _closedWindow = window;
            _windowManager.DestroyWindow(window);
        }

        /// <summary>
        /// Opens window.
        /// </summary>
        /// <param name="window">Receives the window.</param>
        /// <returns>The result of open window.</returns>
        private MissionCreateWindowView OpenWindow(out UIWindow window)
        {
            _controller.Open(_target, new ISceneNode[] { _specialForces });
            window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out MissionCreateWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            return view;
        }

        /// <summary>
        /// Finds button.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching button.</returns>
        private static Button FindButton(MissionCreateWindowView view, string objectName)
        {
            return view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == objectName);
        }

        private sealed class TestActions : IMissionCreateWindowActions
        {
            public int InfoCount { get; private set; }

            /// <summary>
            /// Opens mission create info.
            /// </summary>
            public void OpenMissionCreateInfo()
            {
                InfoCount++;
            }
        }
    }
}
