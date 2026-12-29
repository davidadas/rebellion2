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
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Windows
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class StrategyWindowCommandControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _opponentFactionId = "FNIMP1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private UIWindow _clearedWindow;
        private StrategyWindowCommandController _controller;
        private int _dirtyCount;
        private GalaxyMapPlanet _destination;
        private GameRoot _game;
        private GameSession _session;
        private int _invalidOrderRejectionCount;
        private GalaxyMapPlanet _missionTarget;
        private MissionCreateWindowController _missionCreateController;
        private Officer _officer;
        private int _playedSfxCount;
        private int _transitRejectionCount;
        private int _underConstructionRejectionCount;
        private GameObject _rootObject;
        private SpecialForces _specialForces;
        private UIWindow _sourceWindow;
        private UIContext _uiContext;
        private StrategyWindowLayerView _windowLayer;
        private UIWindowManager _windowManager;
        private IReadOnlyList<ISceneNode> _windowSelection;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _clearedWindow = null;
            _dirtyCount = 0;
            _invalidOrderRejectionCount = 0;
            _playedSfxCount = 0;
            _transitRejectionCount = 0;
            _underConstructionRejectionCount = 0;
            _game = CreateGame(
                out Planet origin,
                out GalaxyMapPlanet destination,
                out GalaxyMapPlanet missionTarget
            );
            _destination = destination;
            _missionTarget = missionTarget;
            _officer = new Officer { InstanceID = "officer", OwnerInstanceID = _playerFactionId };
            _windowSelection = new ISceneNode[] { _officer };
            _specialForces = new SpecialForces
            {
                InstanceID = "recon-team",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                AllowedMissionTypeIDs = new List<string> { ReconnaissanceMission.MissionTypeID },
            };
            _game.AttachNode(_officer, origin);
            _game.AttachNode(_specialForces, origin);
            _session = TestContent.CreateGameSession(_game);
            _uiContext = TestContent.CreateUIContext(
                _game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _sourceWindow = CreateSourceWindow();
            _missionCreateController = new MissionCreateWindowController(
                _session,
                TestPlayerRequests.Create(_session, () => _playerFactionId),
                () => _uiContext,
                _ => { },
                _windowLayer,
                _windowManager,
                () => new Vector2Int(100, 80),
                window => _windowManager.DestroyWindow(window),
                () => { }
            );
            _missionCreateController.Initialize(new MissionCreateActions());
            _controller = CreateController(
                TestPlayerRequests.Create(_session, () => _playerFactionId)
            );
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
        public void Constructor_NullMissionCreateController_ThrowsArgumentNullException()
        {
            ConfirmDialogWindowController confirmController = new ConfirmDialogWindowController(
                () => _uiContext,
                _ => { },
                _windowLayer,
                _windowManager,
                () => Vector2Int.zero,
                _ => { },
                () => { }
            );

            Assert.Throws<ArgumentNullException>(() =>
                new StrategyWindowCommandController(
                    null,
                    confirmController,
                    _session,
                    TestPlayerRequests.Create(_session, () => _playerFactionId),
                    () => _uiContext,
                    _ => { },
                    _ => Array.Empty<ISceneNode>(),
                    _ => { },
                    () => { }
                )
            );
        }

        [Test]
        public async Task TryExecuteMoveAsync_InvalidSelection_ReturnsFalseWithoutCallbacksAsync()
        {
            bool moved = await _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                Array.Empty<ISceneNode>()
            );

            Assert.IsFalse(moved);
            Assert.IsNull(_clearedWindow);
            Assert.AreEqual(0, _dirtyCount);
        }

        [Test]
        public async Task TryExecuteMoveAsync_ValidSelection_ClearsSourceAndInvalidatesSnapshotAsync()
        {
            bool moved = await _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                new ISceneNode[] { _officer }
            );

            Assert.IsTrue(moved);
            Assert.AreSame(_sourceWindow, _clearedWindow);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public async Task TryExecuteMoveAsync_FleetTarget_MergesSourceFleetIntoExactFleetAsync()
        {
            Rebellion.Game.Units.Fleet sourceFleet = CreateOperationalFleet();
            CapitalShip sourceShip = sourceFleet.GetChildren<CapitalShip>().Single();
            Rebellion.Game.Units.Fleet destinationFleet = new Rebellion.Game.Units.Fleet(
                _playerFactionId,
                "destination-fleet"
            );
            _game.AttachNode(destinationFleet, _destination.Planet);
            _windowSelection = new ISceneNode[] { sourceFleet };

            bool moved = await _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, destinationFleet),
                new ISceneNode[] { sourceFleet }
            );

            Assert.IsTrue(moved);
            Assert.AreSame(destinationFleet, sourceShip.GetParent());
            Assert.IsNull(sourceFleet.GetParent());
            Assert.AreSame(_sourceWindow, _clearedWindow);
        }

        [Test]
        public async Task TryExecuteMoveAsync_MobileHeadquarters_UsesHeadquartersRelocationRulesAsync()
        {
            Planet origin = _officer.GetParentOfType<Planet>();
            Planet destination = _destination.Planet;
            origin.EnergyCapacity = 1;
            destination.EnergyCapacity = 1;
            origin.IsHeadquarters = true;
            Faction player = _game.GetFactionByOwnerInstanceID(_playerFactionId);
            player.HQInstanceID = origin.InstanceID;
            player.Settings = new FactionSettings
            {
                Headquarters = new HeadquartersSettings { IsMobile = true },
            };
            Building headquarters = new Building
            {
                InstanceID = "headquarters",
                OwnerInstanceID = _playerFactionId,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(headquarters, origin);
            player.HeadquartersUnitInstanceID = headquarters.InstanceID;
            _windowSelection = new ISceneNode[] { headquarters };

            bool moved = await _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                new ISceneNode[] { headquarters }
            );

            Assert.IsTrue(moved);
            Assert.IsNotNull(headquarters.Movement);
            Assert.IsFalse(origin.IsHeadquarters);
            Assert.IsNull(player.HQInstanceID);
            Assert.AreSame(_sourceWindow, _clearedWindow);
        }

        [Test]
        public async Task TryExecuteMoveAsync_AlreadyAtDestination_DoesNotPlayOrderAudioAsync()
        {
            _officer.VoiceSet.OrderPaths.Add("officer-order");
            StrategyMissionTarget target = new StrategyMissionTarget(_destination, null);
            Assert.IsTrue(
                await _controller.TryExecuteMoveAsync(
                    _sourceWindow,
                    target,
                    new ISceneNode[] { _officer }
                )
            );
            _officer.Movement = null;
            _playedSfxCount = 0;

            bool moved = await _controller.TryExecuteMoveAsync(
                _sourceWindow,
                target,
                new ISceneNode[] { _officer }
            );

            Assert.IsFalse(moved);
            Assert.AreEqual(0, _playedSfxCount);
        }

        [Test]
        public async Task TryExecuteMoveAsync_UnitInTransit_PlaysAdvisorRejectionAsync()
        {
            _officer.Movement = TestMovement.Create(transitTicks: 10);

            bool moved = await _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                new ISceneNode[] { _officer }
            );

            Assert.IsFalse(moved);
            Assert.AreEqual(1, _transitRejectionCount);
            Assert.AreEqual(0, _playedSfxCount);
        }

        [Test]
        public async Task TryExecuteMoveAsync_UnsupportedFighterRaid_PlaysGenericRejectionAsync()
        {
            Starfighter fighter = new()
            {
                InstanceID = "raider",
                OwnerInstanceID = _playerFactionId,
                Hyperdrive = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentSquadronSize = 12,
                MaxSquadronSize = 12,
            };
            _game.AttachNode(fighter, _officer.GetParent());
            _destination.Planet.OwnerInstanceID = _opponentFactionId;
            GalaxyPlanetSector sector = new() { InstanceID = "outside-sector" };
            _game.AttachNode(sector, _game.GetGalaxyMap());
            _game.DetachNode(_destination.Planet);
            _game.AttachNode(_destination.Planet, sector);
            Assert.IsFalse(
                await _controller.TryExecuteMoveAsync(
                    _sourceWindow,
                    new StrategyMissionTarget(_destination, null),
                    new ISceneNode[] { fighter }
                )
            );
            Assert.AreEqual(1, _invalidOrderRejectionCount);
            Assert.IsNull(_clearedWindow);
            Assert.IsNull(fighter.Movement);
        }

        [Test]
        public async Task TryExecuteMoveAsync_ShipUnderConstruction_PlaysAdvisorRejectionAsync()
        {
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "unfinished-ship",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            Rebellion.Game.Units.Fleet fleet = new Rebellion.Game.Units.Fleet(
                _playerFactionId,
                "fleet"
            );
            _game.AttachNode(fleet, _destination.Planet);
            _game.AttachNode(ship, fleet);

            bool moved = await _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, ship),
                new ISceneNode[] { _officer }
            );

            Assert.IsFalse(moved);
            Assert.AreEqual(1, _underConstructionRejectionCount);
            Assert.AreEqual(0, _playedSfxCount);
        }

        [Test]
        public void TryAppendFleetWaypoint_ValidDestination_StagesRouteWithoutMovingFleet()
        {
            Rebellion.Game.Units.Fleet fleet = CreateOperationalFleet();
            Planet origin = fleet.GetParentOfType<Planet>();
            StrategyWindowTargetingSource source = new StrategyWindowTargetingSource(
                _sourceWindow,
                StrategyMenuAction.WaypointMove,
                0,
                0,
                new ISceneNode[] { fleet }
            );

            bool appended = _controller.TryAppendFleetWaypoint(
                source,
                new StrategyMissionTarget(_destination, null)
            );

            Assert.IsTrue(appended);
            CollectionAssert.AreEqual(
                new[] { _destination.Planet.InstanceID },
                source.WaypointPlanetIds
            );
            Assert.AreSame(origin, fleet.GetParent());
            Assert.IsNull(fleet.Movement);
            Assert.IsEmpty(fleet.Waypoints);
        }

        [Test]
        public async Task TryCommitFleetWaypointPlanAsync_StagedRoute_StartsFleetMovementAsync()
        {
            Rebellion.Game.Units.Fleet fleet = CreateOperationalFleet();
            StrategyWindowTargetingSource source = new StrategyWindowTargetingSource(
                _sourceWindow,
                StrategyMenuAction.WaypointMove,
                0,
                0,
                new ISceneNode[] { fleet }
            );
            _controller.TryAppendFleetWaypoint(
                source,
                new StrategyMissionTarget(_destination, null)
            );

            bool committed = await _controller.TryCommitFleetWaypointPlanAsync(source);

            Assert.IsTrue(committed);
            Assert.AreSame(_destination.Planet, fleet.GetParent());
            Assert.IsNotNull(fleet.Movement);
            CollectionAssert.AreEqual(new[] { _destination.Planet.InstanceID }, fleet.Waypoints);
        }

        [Test]
        public void ExecuteTargetedCommand_MoveConfirmWithoutSourceWindow_OpensConfirmationWindow()
        {
            _controller.ExecuteTargetedCommand(
                new StrategyWindowTargetingSource(
                    null,
                    StrategyMenuAction.MoveConfirm,
                    0,
                    0,
                    new ISceneNode[] { _officer }
                ),
                new StrategyMissionTarget(_destination, null)
            );

            UIWindow window = _windowManager.Windows.Single();
            Assert.IsTrue(window.Modal);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out ConfirmDialogWindowView _));
        }

        [Test]
        public void ExecuteTargetedCommand_CreateMission_OpensMissionCreateWindow()
        {
            _controller.ExecuteTargetedCommand(
                new StrategyWindowTargetingSource(
                    _sourceWindow,
                    StrategyMenuAction.CreateMission,
                    0,
                    0,
                    new ISceneNode[] { _specialForces }
                ),
                new StrategyMissionTarget(_missionTarget, _missionTarget.Planet)
            );

            UIWindow window = _windowManager.Windows.Single();
            Assert.IsTrue(window.Modal);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out MissionCreateWindowView _));
        }

        [Test]
        public void ExecuteItemDrop_EnemyCapitalShipOverFriendlyPlanet_OpensMissionCreateWindow()
        {
            CapitalShip target = new CapitalShip
            {
                InstanceID = "target-capital-ship",
                OwnerInstanceID = _opponentFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            AssertEnemyFleetUnitDropOpensMission(target);
        }

        [Test]
        public void ExecuteItemDrop_EnemyStarfighterOverFriendlyPlanet_OpensMissionCreateWindow()
        {
            Starfighter target = new Starfighter
            {
                InstanceID = "target-starfighter",
                OwnerInstanceID = _opponentFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            AssertEnemyFleetUnitDropOpensMission(target);
        }

        [Test]
        public void ExecuteItemDrop_EnemyRegimentOverFriendlyPlanet_OpensMissionCreateWindow()
        {
            Regiment target = new Regiment
            {
                InstanceID = "target-regiment",
                OwnerInstanceID = _opponentFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            AssertEnemyFleetUnitDropOpensMission(target);
        }

        [Test]
        public void ExecuteItemDrop_EnemyOfficerOverFriendlyPlanet_OpensMissionCreateWindow()
        {
            Officer target = new Officer
            {
                InstanceID = "target-officer",
                OwnerInstanceID = _opponentFactionId,
            };

            AssertEnemyFleetUnitDropOpensMission(target);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExecuteItemDrop_CapturedFriendlyOfficer_OpensRescueMission(bool aboardShip)
        {
            Officer captive = EntityFactory.CreateOfficer("captive", _playerFactionId);
            captive.DisplayName = "Captured Officer";
            captive.IsCaptured = true;
            captive.CaptorInstanceID = _opponentFactionId;
            ISceneNode destination = _missionTarget.Planet;
            if (aboardShip)
            {
                var fleet = new Rebellion.Game.Units.Fleet(_opponentFactionId, "captor-fleet")
                {
                    InstanceID = "captor-fleet",
                };
                var ship = new CapitalShip
                {
                    InstanceID = "captor-ship",
                    OwnerInstanceID = _opponentFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                _game.AttachNode(fleet, _missionTarget.Planet);
                _game.AttachNode(ship, fleet);
                destination = ship;
            }
            _game.AttachNode(captive, destination);
            var target = new StrategyMissionTarget(_missionTarget, captive);
            var selection = new ISceneNode[] { _officer };
            Assert.IsTrue(_missionCreateController.CanOpen(target, selection, _playerFactionId));

            _controller.ExecuteItemDrop(_sourceWindow, target, selection);

            UIWindow window = _windowManager.Windows.Single();
            Assert.IsTrue(window.Modal);
            Assert.IsTrue(
                _windowManager.TryGetWindowView(window, out MissionCreateWindowView missionView)
            );
            Assert.AreEqual("MissionCreateWindow-Captured Officer", missionView.name);
            Assert.IsNull(_officer.Movement);
            Assert.AreSame(destination, captive.GetParent());
            Assert.IsTrue(_missionCreateController.TrySubmitActiveWindow());
            RescueMission mission = _game.GetSceneNodesByType<RescueMission>().Single();
            Assert.AreEqual(captive.InstanceID, mission.TargetOfficerInstanceID);
            CollectionAssert.Contains(mission.GetMainParticipants(), _officer);
        }

        [Test]
        public void ExecuteItemDrop_FreeFriendlyOfficer_ExecutesMove()
        {
            Officer target = EntityFactory.CreateOfficer("friendly", _playerFactionId);
            _game.AttachNode(target, _destination.Planet);

            _controller.ExecuteItemDrop(
                _sourceWindow,
                new StrategyMissionTarget(_destination, target),
                new ISceneNode[] { _officer }
            );

            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreSame(_destination.Planet, _officer.GetParent());
            Assert.IsNotNull(_officer.Movement);
        }

        [Test]
        public void TryHandleSourceDragPointerUp_EnemyOfficerOnActiveMission_OpensMissionCreateWindow()
        {
            DiplomacyMission mission = new DiplomacyMission
            {
                InstanceID = "enemy-mission",
                OwnerInstanceID = _opponentFactionId,
            };
            Officer target = new Officer
            {
                InstanceID = "target-officer",
                OwnerInstanceID = _opponentFactionId,
                DisplayName = "Target Officer",
            };
            _game.AttachNode(mission, _destination.Planet);
            _game.AttachNode(target, mission);

            FactionThemes themes = new FactionThemes();
            foreach (FactionTheme theme in TestContent.Data.FactionThemes)
                themes.Add(theme);
            themes.Add(new FactionTheme { FactionInstanceID = _opponentFactionId });
            _uiContext = TestContent.CreateUIContext(
                _game,
                new FactionThemeLibrary(themes),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            TargetingController targeting = new TargetingController();
            MissionsWindowController missions = new MissionsWindowController(
                () => _uiContext,
                _ => null,
                targeting,
                _windowLayer,
                _windowManager,
                (x, y) => new Vector2Int(x, y),
                () => { }
            );
            missions.Initialize(new MissionCreateActions());
            UIWindow missionsWindow = missions.Open(_destination, 0, 0, out _);
            Assert.IsTrue(
                _windowManager.TryGetWindowView(missionsWindow, out MissionsWindowView view)
            );
            missions.RenderWindow(view, missionsWindow, true);
            MissionParticipantRowView row = view.GetComponentsInChildren<MissionParticipantRowView>(
                    true
                )
                .Single(item => item.gameObject.activeSelf);
            UIComponentTestHelper.InvokeLifecycle(row, "Awake");

            Texture2D texture = new Texture2D(1, 1);
            try
            {
                StrategyWindowItemDragController drag = new StrategyWindowItemDragController(
                    targeting,
                    new DragController(5),
                    _ => Array.Empty<ISceneNode>(),
                    ResolveNoPreview,
                    _ => null,
                    _controller
                );
                drag.StartCandidate(
                    _officer,
                    DragPreviewTestFactory.Create(texture, 20, 20, 0, 0),
                    0,
                    0
                );
                Assert.AreEqual(
                    StrategyWindowItemDragStartResult.SourceDragStarted,
                    drag.TryStartMoveDragFromCandidate(5, 0)
                );

                row.GetComponent<UIPointerGestureRelay>()
                    .OnDrop(
                        new PointerEventData(null) { button = PointerEventData.InputButton.Left }
                    );
                Assert.IsTrue(drag.TryHandleSourceDragPointerUp(null, 10, 10));

                UIWindow window = _windowManager.Windows.Single(item => item.Modal);
                Assert.IsTrue(
                    _windowManager.TryGetWindowView(window, out MissionCreateWindowView missionView)
                );
                Assert.AreEqual("MissionCreateWindow-Target Officer", missionView.name);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }

            static bool ResolveNoPreview(UIWindow _, int __, int ___, out DragPreview preview)
            {
                preview = null;
                return false;
            }
        }

        [Test]
        public void ExecuteItemDrop_MissionTargetOnFriendlyPlanet_OpensMissionCreateWindow()
        {
            _controller.ExecuteItemDrop(
                _sourceWindow,
                new StrategyMissionTarget(
                    _destination,
                    _destination.Planet,
                    missionCreationRequested: true
                ),
                new ISceneNode[] { _officer }
            );

            UIWindow window = _windowManager.Windows.Single();
            Assert.IsTrue(window.Modal);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out MissionCreateWindowView _));
        }

        [Test]
        public void ExecuteItemDrop_MissionTargetWithoutDestinationOption_ExecutesMove()
        {
            _windowSelection = new ISceneNode[] { _specialForces };
            _controller.ExecuteItemDrop(
                _sourceWindow,
                new StrategyMissionTarget(
                    _destination,
                    _destination.Planet,
                    missionCreationRequested: true
                ),
                new ISceneNode[] { _specialForces }
            );

            Assert.IsEmpty(_windowManager.Windows);
            Assert.IsNotNull(_specialForces.Movement);
            Assert.AreSame(_sourceWindow, _clearedWindow);
            Assert.AreEqual(0, _invalidOrderRejectionCount);
        }

        [Test]
        public void ExecuteItemDrop_EnemyFleet_DoesNotOpenMissionCreateWindow()
        {
            Rebellion.Game.Units.Fleet fleet = new Rebellion.Game.Units.Fleet(
                _opponentFactionId,
                "target-fleet"
            )
            {
                InstanceID = "target-fleet",
            };
            _game.AttachNode(fleet, _destination.Planet);

            _controller.ExecuteItemDrop(
                _sourceWindow,
                new StrategyMissionTarget(_destination, fleet),
                new ISceneNode[] { _officer }
            );

            Assert.IsEmpty(_windowManager.Windows);
        }

        [Test]
        public void ExecuteItemDrop_FriendlyCapitalShipOverEnemyPlanet_ExecutesMove()
        {
            Rebellion.Game.Units.Fleet fleet = new Rebellion.Game.Units.Fleet(
                _playerFactionId,
                "friendly-fleet"
            )
            {
                InstanceID = "friendly-fleet",
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "friendly-ship",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(fleet, _missionTarget.Planet);
            _game.AttachNode(ship, fleet);

            _controller.ExecuteItemDrop(
                _sourceWindow,
                new StrategyMissionTarget(_missionTarget, ship),
                new ISceneNode[] { _officer }
            );

            Assert.IsEmpty(_windowManager.Windows);
            Assert.IsNotNull(_officer.Movement);
            Assert.AreSame(_sourceWindow, _clearedWindow);
        }

        [Test]
        public void ExecuteItemDrop_UnitInFullTransport_BoardsAnotherShipInFleet()
        {
            Rebellion.Game.Units.Fleet fleet = CreateOperationalFleet();
            CapitalShip fullTransport = fleet.GetChildren<CapitalShip>().Single();
            fullTransport.RegimentCapacity = 1;
            CapitalShip availableTransport = new CapitalShip
            {
                InstanceID = "available-transport",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 1,
                Hyperdrive = 1,
            };
            Regiment embarked = new Regiment
            {
                InstanceID = "embarked-regiment",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Regiment incoming = new Regiment
            {
                InstanceID = "incoming-regiment",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Planet origin = _officer.GetParentOfType<Planet>();
            _game.AttachNode(availableTransport, fleet);
            _game.AttachNode(embarked, fullTransport);
            _game.AttachNode(incoming, origin);
            GalaxyMapPlanet planet = new GalaxyMapPlanet(
                origin.GetParentOfType<GalaxyPlanetSector>(),
                origin,
                _playerFactionId
            );

            _controller.ExecuteItemDrop(
                _sourceWindow,
                new StrategyMissionTarget(planet, embarked),
                new ISceneNode[] { incoming }
            );

            Assert.AreSame(availableTransport, incoming.GetParent());
            Assert.AreEqual(0, _invalidOrderRejectionCount);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ExecuteTargetedCommand_ClickPersonnel_OnlyTeamMembersResolveToPlanet(
            bool teamMember
        )
        {
            Planet origin = _officer.GetParentOfType<Planet>();
            origin.VisitingFactionIDs.Add(_playerFactionId);
            _officer.SetBaseRating(SkillRating.Diplomacy, 70);
            var planet = new GalaxyMapPlanet(
                origin.GetParentOfType<GalaxyPlanetSector>(),
                origin,
                _playerFactionId
            );
            var source = new StrategyWindowTargetingSource(
                _sourceWindow,
                StrategyMenuAction.CreateMission,
                0,
                0,
                new ISceneNode[] { _officer }
            );
            Assert.IsTrue(
                _missionCreateController.CanOpen(
                    new StrategyMissionTarget(planet, origin),
                    source.Items,
                    _playerFactionId
                )
            );

            _controller.ExecuteTargetedCommand(
                source,
                new StrategyMissionTarget(
                    planet,
                    teamMember ? (ISceneNode)_officer : _specialForces
                )
            );

            Assert.AreEqual(teamMember ? 1 : 0, _windowManager.Windows.Count);
            Assert.AreEqual(teamMember ? 0 : 1, _invalidOrderRejectionCount);
            if (teamMember)
                Assert.IsTrue(
                    _windowManager.TryGetWindowView(
                        _windowManager.Windows.Single(),
                        out MissionCreateWindowView _
                    )
                );
        }

        [Test]
        public void ExecuteTargetedCommand_CreateMissionWithoutItem_PlaysAdvisorRejection()
        {
            _controller.ExecuteTargetedCommand(
                new StrategyWindowTargetingSource(
                    _sourceWindow,
                    StrategyMenuAction.CreateMission,
                    0,
                    0,
                    new ISceneNode[] { _specialForces }
                ),
                new StrategyMissionTarget(_missionTarget, null)
            );

            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(1, _invalidOrderRejectionCount);
        }

        [Test]
        public void ExecuteTargetedCommand_CreateMissionWithoutValidOption_PlaysAdvisorRejection()
        {
            Rebellion.Game.Units.Fleet fleet = new Rebellion.Game.Units.Fleet(
                _opponentFactionId,
                "target-fleet"
            );
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "target-ship",
                OwnerInstanceID = _opponentFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(fleet, _missionTarget.Planet);
            _game.AttachNode(ship, fleet);

            _controller.ExecuteTargetedCommand(
                new StrategyWindowTargetingSource(
                    _sourceWindow,
                    StrategyMenuAction.CreateMission,
                    0,
                    0,
                    new ISceneNode[] { _specialForces }
                ),
                new StrategyMissionTarget(_missionTarget, ship)
            );

            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(1, _invalidOrderRejectionCount);
        }

        [Test]
        public void OpenMoveConfirmWindow_ConfirmedMove_MovesUnitAndRefreshesSource()
        {
            _controller.OpenMoveConfirmWindow(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                new ISceneNode[] { _officer }
            );

            ConfirmOpenDialog();

            Assert.AreEqual("target", _officer.GetParentOfType<Planet>().InstanceID);
            Assert.IsNotNull(_officer.Movement);
            Assert.AreSame(_sourceWindow, _clearedWindow);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OpenScrapConfirmWindow_UnconfirmedExecution_KeepsSelectionAndConfirmationWithoutRefresh()
        {
            RecordingPlayerRequestDispatcher dispatcher = new RecordingPlayerRequestDispatcher(_ =>
                Task.FromResult(
                    new PlayerRequestOutcome(false, "Connection ended", outcomeKnown: false)
                )
            );
            _controller = CreateController(dispatcher);
            _controller.OpenScrapConfirmWindow(_sourceWindow, new ISceneNode[] { _specialForces });
            int dirtyBeforeConfirmation = _dirtyCount;

            ConfirmOpenDialog();

            Assert.That(dispatcher.Requests.Count, Is.EqualTo(1));
            Assert.That(_windowManager.Windows.Count, Is.EqualTo(1));
            Assert.That(_clearedWindow, Is.Null);
            Assert.That(_dirtyCount, Is.EqualTo(dirtyBeforeConfirmation));
            Assert.That(
                _game.GetSceneNodeByInstanceID<SpecialForces>(_specialForces.InstanceID),
                Is.SameAs(_specialForces)
            );
        }

        [Test]
        public void OpenScrapConfirmWindow_ConfirmedFleet_ScrapsShipsAndClosesDialog()
        {
            Rebellion.Game.Units.Fleet fleet = CreateOperationalFleet();
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            _windowSelection = new ISceneNode[] { fleet };
            _controller.OpenScrapConfirmWindow(_sourceWindow, _windowSelection);

            ConfirmOpenDialog();

            Assert.IsNull(_game.GetSceneNodeByInstanceID<CapitalShip>(ship.InstanceID));
            Assert.IsNull(
                _game.GetSceneNodeByInstanceID<Rebellion.Game.Units.Fleet>(fleet.InstanceID)
            );
            Assert.IsEmpty(_windowManager.Windows);
        }

        [Test]
        public void OpenScrapConfirmWindow_ValidSelection_OpensConfirmationWindow()
        {
            _controller.OpenScrapConfirmWindow(_sourceWindow, new ISceneNode[] { _specialForces });

            UIWindow window = _windowManager.Windows.Single();
            Assert.IsTrue(window.Modal);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out ConfirmDialogWindowView _));
        }

        [Test]
        public void OpenStopConstructionConfirmWindow_BuildingItem_OpensConfirmationWindow()
        {
            _specialForces.ManufacturingStatus = ManufacturingStatus.Building;

            _controller.OpenStopConstructionConfirmWindow(
                _sourceWindow,
                new ISceneNode[] { _specialForces }
            );

            UIWindow window = _windowManager.Windows.Single();
            Assert.IsTrue(window.Modal);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out ConfirmDialogWindowView _));
        }

        [Test]
        public void OpenStopConstructionConfirmWindow_ConfirmedCancellation_InvokesSuccessCallback()
        {
            Planet producer = _specialForces.GetParentOfType<Planet>();
            _specialForces.ManufacturingStatus = ManufacturingStatus.Building;
            _specialForces.ProducerPlanetID = producer.InstanceID;
            producer.GetManufacturingQueue()[ManufacturingType.Troop] = new List<IManufacturable>
            {
                _specialForces,
            };
            int callbackCount = 0;
            _windowSelection = new ISceneNode[] { _specialForces };
            _controller.OpenStopConstructionConfirmWindow(
                _sourceWindow,
                new ISceneNode[] { _specialForces },
                () => callbackCount++
            );

            ConfirmOpenDialog();

            Assert.AreEqual(1, callbackCount);
            Assert.IsFalse(producer.GetManufacturingQueue().ContainsKey(ManufacturingType.Troop));
            Assert.AreSame(_sourceWindow, _clearedWindow);
        }

        [Test]
        public void OpenRetireConfirmWindow_WithoutSourceWindow_OpensConfirmationWindow()
        {
            _controller.OpenRetireConfirmWindow(null, new ISceneNode[] { _officer });

            UIWindow window = _windowManager.Windows.Single();
            Assert.IsTrue(window.Modal);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out ConfirmDialogWindowView _));
        }

        [Test]
        public void OpenRetireConfirmWindow_ConfirmedRetirement_RemovesOfficerAndRefreshesSource()
        {
            _controller.OpenRetireConfirmWindow(_sourceWindow, new ISceneNode[] { _officer });

            ConfirmOpenDialog();

            Assert.IsFalse(_officer.IsActive());
            Assert.AreSame(_sourceWindow, _clearedWindow);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public void OpenRetireConfirmWindow_OfficerCapturedBeforeConfirmation_PreservesOfficer()
        {
            _controller.OpenRetireConfirmWindow(_sourceWindow, new ISceneNode[] { _officer });
            _officer.IsCaptured = true;

            ConfirmOpenDialog();

            Assert.IsTrue(_officer.IsActive());
            Assert.IsFalse(_officer.IsRetired);
        }

        [Test]
        public void OpenRetireConfirmWindow_GameReplacedBeforeConfirmation_RetiresReplacementOfficer()
        {
            _controller.OpenRetireConfirmWindow(_sourceWindow, new ISceneNode[] { _officer });
            GameRoot replacement = CreateGame(out Planet origin, out _, out _);
            Officer replacementOfficer = new Officer
            {
                InstanceID = _officer.InstanceID,
                OwnerInstanceID = _playerFactionId,
            };
            replacement.AttachNode(replacementOfficer, origin);
            _session.ReplaceGame(replacement);

            ConfirmOpenDialog();

            Assert.IsTrue(replacementOfficer.IsRetired);
            Assert.IsFalse(_officer.IsRetired);
        }

        [Test]
        public void OpenMissionAbortConfirmWindow_AllMissionsRemainWorking_AbortsCompleteSelection()
        {
            Planet origin = _specialForces.GetParentOfType<Planet>();
            Officer secondOfficer = new Officer
            {
                InstanceID = "second-officer",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(secondOfficer, origin);
            DiplomacyMission firstMission = CreateWorkingMission("first-mission", _officer);
            DiplomacyMission secondMission = CreateWorkingMission("second-mission", secondOfficer);
            _windowSelection = new ISceneNode[] { firstMission, secondMission };

            _controller.OpenMissionAbortConfirmWindow(
                _sourceWindow,
                new ISceneNode[] { firstMission, secondMission }
            );
            ConfirmOpenDialog();

            Assert.IsNull(firstMission.GetParent());
            Assert.IsNull(secondMission.GetParent());
            Assert.AreSame(origin, _officer.GetParent());
            Assert.AreSame(origin, secondOfficer.GetParent());
            Assert.AreSame(_sourceWindow, _clearedWindow);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public async Task TryAbortMissionAsync_WorkingPlayerMission_AbortsWithoutSourceWindowAsync()
        {
            Planet origin = _officer.GetParentOfType<Planet>();
            DiplomacyMission mission = CreateWorkingMission("mission", _officer);

            bool aborted = await _controller.TryAbortMissionAsync(mission.InstanceID);

            Assert.IsTrue(aborted);
            Assert.IsNull(mission.GetParent());
            Assert.AreSame(origin, _officer.GetParent());
            Assert.IsNull(_clearedWindow);
            Assert.AreEqual(1, _dirtyCount);
        }

        [Test]
        public async Task TryAbortMissionAsync_MissingMission_ReturnsFalseWithoutCallbacksAsync()
        {
            bool aborted = await _controller.TryAbortMissionAsync("missing");

            Assert.IsFalse(aborted);
            Assert.AreEqual(0, _dirtyCount);
        }

        [Test]
        public void OpenMissionAbortConfirmWindow_MissionStartsWaitingBeforeConfirmation_PreservesCompleteSelection()
        {
            Planet origin = _specialForces.GetParentOfType<Planet>();
            Officer secondOfficer = new Officer
            {
                InstanceID = "second-officer",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(secondOfficer, origin);
            DiplomacyMission firstMission = CreateWorkingMission("first-mission", _officer);
            DiplomacyMission secondMission = CreateWorkingMission("second-mission", secondOfficer);
            _controller.OpenMissionAbortConfirmWindow(
                _sourceWindow,
                new ISceneNode[] { firstMission, secondMission }
            );
            secondOfficer.Movement = TestMovement.Create(transitTicks: 10);

            ConfirmOpenDialog();

            Assert.AreSame(origin, firstMission.GetParent());
            Assert.AreSame(origin, secondMission.GetParent());
            Assert.AreSame(firstMission, _officer.GetParent());
            Assert.AreSame(secondMission, secondOfficer.GetParent());
            Assert.IsNull(_clearedWindow);
            Assert.AreEqual(0, _dirtyCount);
        }

        [Test]
        public async Task TryExecuteMoveAsync_NullSelectionMember_RejectsWithoutCallbacksAsync()
        {
            bool accepted = await _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                new ISceneNode[] { null }
            );

            Assert.IsFalse(accepted);
            Assert.IsNull(_clearedWindow);
            Assert.AreEqual(0, _playedSfxCount);
        }

        [Test]
        public async Task TryExecuteMoveAsync_PendingExecution_WaitsBeforeClearingSelectionOrPlayingVoiceAsync()
        {
            TaskCompletionSource<PlayerRequestOutcome> completion =
                new TaskCompletionSource<PlayerRequestOutcome>();
            RecordingPlayerRequestDispatcher dispatcher = new RecordingPlayerRequestDispatcher(_ =>
                completion.Task
            );
            _controller = CreateController(dispatcher);
            _officer.VoiceSet.OrderPaths.AddRange(new[] { "first-order", "second-order" });
            long randomIndex = _game.RandomIndex;

            Task<bool> pending = _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                new ISceneNode[] { _officer }
            );

            Assert.IsFalse(pending.IsCompleted);
            Assert.IsNull(_clearedWindow);
            Assert.AreEqual(0, _playedSfxCount);
            completion.SetResult(new PlayerRequestOutcome(true));
            Assert.IsTrue(await pending);
            Assert.AreSame(_sourceWindow, _clearedWindow);
            Assert.AreEqual(1, _playedSfxCount);
            Assert.AreEqual(randomIndex, _game.RandomIndex);
        }

        [Test]
        public async Task TryExecuteMoveAsync_RejectedExecution_PreservesSelectionAndPresentationAsync()
        {
            TaskCompletionSource<PlayerRequestOutcome> completion =
                new TaskCompletionSource<PlayerRequestOutcome>();
            RecordingPlayerRequestDispatcher dispatcher = new RecordingPlayerRequestDispatcher(_ =>
                completion.Task
            );
            _controller = CreateController(dispatcher);
            Task<bool> pending = _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                new ISceneNode[] { _officer }
            );

            MoveRequest request = dispatcher.Requests.Single() as MoveRequest;
            Assert.IsNotNull(request);
            CollectionAssert.AreEqual(new[] { _officer.InstanceID }, request.ItemIDs);
            Assert.AreEqual(_destination.Planet.InstanceID, request.DestinationID);
            completion.SetResult(new PlayerRequestOutcome(false, "Unavailable"));

            Assert.IsFalse(await pending);
            Assert.IsNull(_clearedWindow);
            Assert.AreEqual(0, _playedSfxCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TryExecuteMoveAsync_OriginatingPresentationReplaced_DoesNotRefreshOrPlayVoiceAsync(
            bool replaceGame
        )
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            _officer.VoiceSet.OrderPaths.Add("officer-order");
            Task<bool> pending = _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                new ISceneNode[] { _officer }
            );
            Assert.AreEqual(1, dispatcher.Requests.Count);
            ReplacePresentation(replaceGame);

            completion.SetResult(new PlayerRequestOutcome(true));

            Assert.IsTrue(await pending);
            Assert.IsNull(_clearedWindow);
            Assert.AreEqual(0, _playedSfxCount);
            Assert.Zero(_dirtyCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TryCommitFleetWaypointPlanAsync_OriginatingPresentationReplaced_DoesNotRefreshAsync(
            bool replaceGame
        )
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            StrategyWindowTargetingSource source = new(
                _sourceWindow,
                StrategyMenuAction.WaypointMove,
                0,
                0,
                new ISceneNode[] { CreateOperationalFleet() }
            );
            source.TryAppendWaypoint(_destination.Planet.InstanceID);
            Task<bool> pending = _controller.TryCommitFleetWaypointPlanAsync(source);
            Assert.AreEqual(1, dispatcher.Requests.Count);
            ReplacePresentation(replaceGame);

            completion.SetResult(new PlayerRequestOutcome(true));

            Assert.IsTrue(await pending);
            Assert.Zero(_dirtyCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ClearFleetWaypointsAsync_OriginatingPresentationReplaced_DoesNotRefreshAsync(
            bool replaceGame
        )
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            Task<bool> pending = _controller.ClearFleetWaypointsAsync(
                new ISceneNode[] { CreateOperationalFleet() }
            );
            Assert.AreEqual(1, dispatcher.Requests.Count);
            ReplacePresentation(replaceGame);

            completion.SetResult(new PlayerRequestOutcome(true));

            Assert.IsTrue(await pending);
            Assert.Zero(_dirtyCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task OpenStopConstructionConfirmWindow_OriginatingPresentationReplaced_DoesNotInvokeCallbackAsync(
            bool replaceGame
        )
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            _specialForces.ManufacturingStatus = ManufacturingStatus.Building;
            int callbackCount = 0;
            _controller.OpenStopConstructionConfirmWindow(
                _sourceWindow,
                new ISceneNode[] { _specialForces },
                () => callbackCount++
            );
            ConfirmOpenDialog();
            Assert.AreEqual(1, dispatcher.Requests.Count);
            ReplacePresentation(replaceGame);

            completion.SetResult(new PlayerRequestOutcome(true));
            await Task.Yield();

            Assert.AreEqual(0, callbackCount);
            Assert.Zero(_dirtyCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TryAbortMissionAsync_OriginatingPresentationReplaced_DoesNotRefreshAsync(
            bool replaceGame
        )
        {
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(dispatcher);
            DiplomacyMission mission = CreateWorkingMission("mission", _officer);
            Task<bool> pending = _controller.TryAbortMissionAsync(mission.InstanceID);
            Assert.AreEqual(1, dispatcher.Requests.Count);
            ReplacePresentation(replaceGame);

            completion.SetResult(new PlayerRequestOutcome(true));

            Assert.IsTrue(await pending);
            Assert.Zero(_dirtyCount);
        }

        [Test]
        public async Task TryExecuteMoveAsync_FleetWindowSelectionChanged_PreservesNewSelectionAsync()
        {
            Rebellion.Game.Units.Fleet fleet = CreateOperationalFleet();
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            _game.MoveNode(_officer, ship);
            Officer laterSelection = new()
            {
                InstanceID = "later-selection",
                OwnerInstanceID = _playerFactionId,
            };
            _game.AttachNode(laterSelection, ship);
            Planet origin = fleet.GetParentOfType<Planet>();
            FleetWindowSession selection = new(
                new GalaxyMapPlanet(
                    origin.GetParentOfType<GalaxyPlanetSector>(),
                    origin,
                    _playerFactionId
                ),
                _sourceWindow,
                getPlayerFactionInstanceId: () => _playerFactionId
            );
            Assert.IsTrue(selection.SelectTarget(_officer, FleetWindowTab.Personnel));
            Assert.IsTrue(selection.SelectItem(_officer));
            TaskCompletionSource<PlayerRequestOutcome> completion = new();
            RecordingPlayerRequestDispatcher dispatcher = new(_ => completion.Task);
            _controller = CreateController(
                dispatcher,
                _ => selection.ClearItemSelection(),
                _ => selection.GetContextItems()
            );
            Task<bool> pending = _controller.TryExecuteMoveAsync(
                _sourceWindow,
                new StrategyMissionTarget(_destination, null),
                selection.GetContextItems()
            );
            Assert.AreEqual(1, dispatcher.Requests.Count);
            Assert.IsTrue(selection.SelectItem(laterSelection));
            CollectionAssert.AreEqual(new[] { laterSelection }, selection.GetContextItems());

            PlayerRequestOutcome outcome = await TestPlayerRequests
                .Create(_session, () => _playerFactionId)
                .ExecuteAsync(dispatcher.Requests.Single());
            Assert.IsTrue(outcome.Accepted);
            completion.SetResult(outcome);
            Assert.IsTrue(await pending);

            CollectionAssert.AreEqual(new[] { laterSelection }, selection.GetContextItems());
        }

        /// <summary>
        /// Replaces the displayed game or ends presentation before an order completes.
        /// </summary>
        /// <param name="replaceGame">Whether a replacement game remains displayed.</param>
        private void ReplacePresentation(bool replaceGame)
        {
            if (replaceGame)
                _uiContext.ReplaceGame(CreateGame(out _, out _, out _));
            else
                _uiContext = null;
        }

        /// <summary>
        /// Creates the shared controller with an explicit execution-completion boundary.
        /// </summary>
        /// <param name="playerRequests">Completes the fixture's player requests.</param>
        /// <param name="clearSelection">Clears the real window selection when supplied.</param>
        /// <param name="getSelection">Returns the real window selection when supplied.</param>
        /// <returns>The initialized shared command controller.</returns>
        private StrategyWindowCommandController CreateController(
            IPlayerRequestDispatcher playerRequests,
            Action<UIWindow> clearSelection = null,
            Func<UIWindow, IReadOnlyList<ISceneNode>> getSelection = null
        )
        {
            ConfirmDialogWindowController confirmController = new ConfirmDialogWindowController(
                () => _uiContext,
                _ => { },
                _windowLayer,
                _windowManager,
                () => new Vector2Int(120, 90),
                window => _windowManager.DestroyWindow(window),
                () => { }
            );
            return new StrategyWindowCommandController(
                _missionCreateController,
                confirmController,
                _session,
                playerRequests,
                () => _uiContext,
                _ => _playedSfxCount++,
                getSelection ?? (_ => _windowSelection),
                clearSelection ?? (window => _clearedWindow = window),
                () => _dirtyCount++,
                () => _invalidOrderRejectionCount++,
                () => _transitRejectionCount++,
                () => _underConstructionRejectionCount++
            );
        }

        /// <summary>
        /// Creates one attached working mission for a selected officer.
        /// </summary>
        /// <param name="instanceId">The mission instance identifier.</param>
        /// <param name="participant">The mission participant.</param>
        /// <returns>The attached working mission.</returns>
        private DiplomacyMission CreateWorkingMission(string instanceId, Officer participant)
        {
            Planet planet = participant.GetParentOfType<Planet>();
            DiplomacyMission mission = new DiplomacyMission
            {
                InstanceID = instanceId,
                OwnerInstanceID = _playerFactionId,
                LocationInstanceID = planet.InstanceID,
            };
            _game.AttachNode(mission, planet);
            _game.MoveNode(participant, mission);
            mission.Initiate(1);
            return mission;
        }

        /// <summary>
        /// Creates game.
        /// </summary>
        /// <param name="origin">Receives the origin.</param>
        /// <param name="destination">Receives the destination.</param>
        /// <param name="missionTarget">Receives the mission target.</param>
        /// <returns>The created game.</returns>
        private GameRoot CreateGame(
            out Planet origin,
            out GalaxyMapPlanet destination,
            out GalaxyMapPlanet missionTarget
        )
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
            }.WithMapPosition(0, 0);
            Planet target = new Planet
            {
                InstanceID = "target",
                DisplayName = "Target",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            }.WithMapPosition(100, 0);
            Planet enemyTarget = new Planet
            {
                InstanceID = "enemy-target",
                DisplayName = "Enemy Target",
                OwnerInstanceID = _opponentFactionId,
                IsColonized = true,
            }.WithMapPosition(200, 0);
            game.AttachNode(origin, planetSector);
            game.AttachNode(target, planetSector);
            game.AttachNode(enemyTarget, planetSector);
            destination = new GalaxyMapPlanet(planetSector, target, _playerFactionId);
            missionTarget = new GalaxyMapPlanet(planetSector, enemyTarget, _playerFactionId);
            return game;
        }

        /// <summary>
        /// Creates source window.
        /// </summary>
        /// <returns>The created source window.</returns>
        private UIWindow CreateSourceWindow()
        {
            GameObject sourceObject = new GameObject(
                "SourceWindow",
                typeof(RectTransform),
                typeof(UIWindow)
            );
            sourceObject.transform.SetParent(_rootObject.transform, false);
            UIWindow window = sourceObject.GetComponent<UIWindow>();
            window.Configure(500, 20, 30, 100, 80, false, true, false);
            return window;
        }

        /// <summary>
        /// Creates operational fleet.
        /// </summary>
        /// <returns>The created operational fleet.</returns>
        private Rebellion.Game.Units.Fleet CreateOperationalFleet()
        {
            Planet origin = _officer.GetParentOfType<Planet>();
            Rebellion.Game.Units.Fleet fleet = new Rebellion.Game.Units.Fleet(
                _playerFactionId,
                "fleet"
            );
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Hyperdrive = 1,
            };
            _game.AttachNode(fleet, origin);
            _game.AttachNode(ship, fleet);
            return fleet;
        }

        /// <summary>
        /// Verifies an enemy fleet unit above a friendly planet opens mission creation when dropped.
        /// </summary>
        /// <param name="target">The exact fleet unit receiving the drop.</param>
        private void AssertEnemyFleetUnitDropOpensMission(ISceneNode target)
        {
            Rebellion.Game.Units.Fleet fleet = new Rebellion.Game.Units.Fleet(
                _opponentFactionId,
                "target-fleet"
            )
            {
                InstanceID = "target-fleet",
            };
            _game.AttachNode(fleet, _destination.Planet);
            if (target is CapitalShip)
                _game.AttachNode(target, fleet);
            else
            {
                CapitalShip carrier = new CapitalShip
                {
                    InstanceID = "target-carrier",
                    OwnerInstanceID = _opponentFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    StarfighterCapacity = 1,
                    RegimentCapacity = 1,
                };
                _game.AttachNode(carrier, fleet);
                _game.AttachNode(target, carrier);
            }

            _controller.ExecuteItemDrop(
                _sourceWindow,
                new StrategyMissionTarget(_destination, target),
                new ISceneNode[] { _officer }
            );

            UIWindow window = _windowManager.Windows.Single();
            Assert.IsTrue(window.Modal);
            Assert.IsTrue(_windowManager.TryGetWindowView(window, out MissionCreateWindowView _));
        }

        /// <summary>
        /// Executes confirm open dialog.
        /// </summary>
        private void ConfirmOpenDialog()
        {
            UIWindow window = _windowManager.Windows.Single();
            _windowManager.TryGetWindowView(window, out ConfirmDialogWindowView view);
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ConfirmButtonImage")
                .onClick.Invoke();
        }

        private sealed class MissionCreateActions
            : IMissionCreateWindowActions,
                IMissionsWindowActions
        {
            /// <summary>
            /// Opens mission create info.
            /// </summary>
            public void OpenMissionCreateInfo() { }

            /// <summary>
            /// Opens mission-abort confirmation.
            /// </summary>
            /// <param name="sourceWindow">The source Missions window.</param>
            /// <param name="missionInstanceId">The mission to abort.</param>
            public void OpenAbortMissionConfirmWindow(
                UIWindow sourceWindow,
                string missionInstanceId
            ) { }

            /// <summary>
            /// Opens status for a Missions-window target.
            /// </summary>
            /// <param name="target">The target to inspect.</param>
            public void OpenMissionsStatus(StrategyStatusTarget target) { }

            /// <summary>
            /// Opens encyclopedia information for a Missions-window target.
            /// </summary>
            /// <param name="target">The target to inspect.</param>
            public void OpenMissionsInfo(StrategyStatusTarget target) { }
        }
    }
}
