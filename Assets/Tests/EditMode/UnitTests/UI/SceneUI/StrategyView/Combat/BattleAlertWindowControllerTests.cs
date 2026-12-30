using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Combat
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class BattleAlertWindowControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _opponentFactionId = "FNEMP1";
        private const string _strategyViewPrefabPath =
            "Assets/Prefabs/UI/StrategyView/StrategyViewRoot.prefab";

        private TestActions _actions;
        private BattleAlertWindowController _controller;
        private int _dirtyCount;
        private GameRoot _game;
        private PendingCombatResult _pending;
        private int _pendingSnapshotReads;
        private SpaceCombatCompletedResult _resolveResult;
        private GameResultPipeline _pipeline;
        private TaskCompletionSource<SpaceCombatCompletedResult> _resolutionCompletion;
        private GameObject _rootObject;
        private int _stopMusicCount;
        private UIContext _uiContext;
        private Planet _retreatPlanet;
        private Planet _visiblePlanet;
        private StrategyWindowLayerView _windowLayer;
        private UIWindowManager _windowManager;
        private readonly List<string> _playedSfx = new List<string>();
        private readonly List<string> _playedTracks = new List<string>();

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dirtyCount = 0;
            _pending = null;
            _pendingSnapshotReads = 0;
            _resolveResult = null;
            _resolutionCompletion = null;
            _stopMusicCount = 0;
            _playedSfx.Clear();
            _playedTracks.Clear();
            _game = CreateGame(
                out Planet planet,
                out GameFleet playerFleet,
                out GameFleet opponentFleet
            );
            _uiContext = TestContent.CreateUIContext(
                _game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _pending = new PendingCombatResult
            {
                PlanetInstanceID = planet.InstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                AttackerCanRetreat = true,
            };
            _visiblePlanet = planet;
            _retreatPlanet = new Planet
            {
                InstanceID = "retreat-planet",
                DisplayName = "Bortras",
                OwnerInstanceID = _playerFactionId,
                IsColonized = true,
            };
            _game.AttachNode(_retreatPlanet, planet.GetParent());
            _resolveResult = new SpaceCombatCompletedResult
            {
                Planet = planet,
                AttackerFleet = playerFleet,
                DefenderFleet = opponentFleet,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                Winner = SpaceCombatCompletedResult.BattleOutcome.Defender,
                AttackerOutcome = SpaceCombatCompletedResult.SideOutcome.Withdrawn,
                DefenderOutcome = SpaceCombatCompletedResult.SideOutcome.Active,
                AttackerRetreatPlanetInstanceID = _retreatPlanet.InstanceID,
            };
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_strategyViewPrefabPath);
            _windowLayer = _rootObject.GetComponentInChildren<StrategyWindowLayerView>(true);
            _windowManager = _rootObject.GetComponentInChildren<UIWindowManager>(true);
            _controller = CreateController();
            _actions = new TestActions();
            _controller.Initialize(_actions);
            GameResultBus results = new GameResultBus();
            _pipeline = new GameResultPipeline(() => results, () => null);
            _pipeline.ResultsResolved += _controller.PresentResolvedResults;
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
        public void Constructor_NullPendingCombatProvider_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new BattleAlertWindowController(
                    () => _pending != null,
                    null,
                    () => Task.FromResult(_resolveResult),
                    () => Task.FromResult(_resolveResult),
                    () => _uiContext,
                    _ => _visiblePlanet,
                    _ => { },
                    _ => { },
                    () => { },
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
        public void SyncPendingCombatWindow_BeforeInitialize_ThrowsInvalidOperationException()
        {
            BattleAlertWindowController controller = CreateController();

            Assert.Throws<InvalidOperationException>(() => controller.SyncPendingCombatWindow());
        }

        [Test]
        public void SyncPendingCombatWindow_NoPendingCombat_DoesNotCreateWindow()
        {
            _pending = null;

            bool changed = _controller.SyncPendingCombatWindow();

            Assert.IsFalse(changed);
            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(0, _dirtyCount);
        }

        [Test]
        public void SyncPendingCombatWindow_NewCombat_CreatesNamedModalAndStartsMusic()
        {
            bool changed = _controller.SyncPendingCombatWindow();

            BattleAlertWindowView view = _controller.FindWindow();
            UIWindow window = _windowManager.Windows.Single();
            Assert.IsTrue(changed);
            Assert.AreEqual("BattleAlertWindow", view.name);
            Assert.AreEqual(new Vector2Int(141, 73), new Vector2Int(window.X, window.Y));
            Assert.IsTrue(window.Modal);
            Assert.AreEqual(1, _dirtyCount);
            Assert.AreEqual(1, _playedTracks.Count);
            Assert.IsNotEmpty(_playedTracks[0]);
        }

        [Test]
        public void SyncPendingCombatWindow_ExistingCombat_ReusesWindow()
        {
            _controller.SyncPendingCombatWindow();
            BattleAlertWindowView firstView = _controller.FindWindow();

            bool changed = _controller.SyncPendingCombatWindow();

            Assert.IsFalse(changed);
            Assert.AreSame(firstView, _controller.FindWindow());
            Assert.AreEqual(1, _windowManager.Windows.Count);
            Assert.AreEqual(1, _playedTracks.Count);
        }

        [Test]
        public void SyncPendingCombatWindow_NoPendingCombat_DoesNotBuildCombatSnapshot()
        {
            _pending = null;

            _controller.SyncPendingCombatWindow();

            Assert.AreEqual(0, _pendingSnapshotReads);
        }

        [Test]
        public void SyncPendingCombatWindow_ExistingPendingCombat_DoesNotRebuildCombatSnapshot()
        {
            _controller.SyncPendingCombatWindow();
            _pendingSnapshotReads = 0;

            _controller.SyncPendingCombatWindow();

            Assert.AreEqual(0, _pendingSnapshotReads);
        }

        [Test]
        public void SyncPendingCombatWindow_OpenResultWithQueuedOutcome_DoesNotBuildCombatSnapshot()
        {
            _controller.OpenResult(
                new BombardmentCompletedResult
                {
                    Planet = _resolveResult.Planet,
                    AttackerOwnerInstanceID = _playerFactionId,
                    DefenderOwnerInstanceID = _opponentFactionId,
                }
            );
            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            _pendingSnapshotReads = 0;

            _controller.SyncPendingCombatWindow();

            Assert.AreEqual(0, _pendingSnapshotReads);
        }

        [Test]
        public void SyncPendingCombatWindow_PendingCombatCleared_ClosesPendingWindow()
        {
            OpenWindow(out UIWindow window);
            _pending = null;

            bool changed = _controller.SyncPendingCombatWindow();

            Assert.IsTrue(changed);
            Assert.IsNull(_controller.FindWindow());
            Assert.IsEmpty(_windowManager.Windows);
            Assert.IsFalse(_windowManager.Windows.Contains(window));
        }

        [Test]
        public void SyncPendingCombatWindow_ResultWithPendingCleared_PreservesResultWindow()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);
            FindButton(view, "RetreatButtonImage").onClick.Invoke();
            _pending = null;

            bool changed = _controller.SyncPendingCombatWindow();

            Assert.IsFalse(changed);
            Assert.AreSame(view, _controller.FindWindow());
            Assert.IsTrue(_controller.HasCombatResult(view));
        }

        [Test]
        public void CreateRenderData_PendingCombat_UsesVisiblePlanetProjection()
        {
            _resolveResult.Planet.EnergyCapacity = 10;
            Building hiddenBuilding = new Building
            {
                InstanceID = "hidden-building",
                DisplayName = "Hidden shipyard",
                OwnerInstanceID = _opponentFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(hiddenBuilding, _resolveResult.Planet);
            _visiblePlanet = new Planet
            {
                InstanceID = _resolveResult.Planet.InstanceID,
                DisplayName = _resolveResult.Planet.DisplayName,
                OwnerInstanceID = _opponentFactionId,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            Building visibleBuilding = new Building
            {
                InstanceID = "visible-building",
                DisplayName = "Visible mine",
                OwnerInstanceID = _opponentFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _visiblePlanet.AddChild(visibleBuilding);
            visibleBuilding.SetParent(_visiblePlanet);
            BattleAlertWindowView view = OpenWindow(out UIWindow _);
            view.RequestPrimaryPanel(BattleAlertPanel.SystemAssets);

            BattleAlertWindowRenderData data = _controller.CreateRenderData(
                view,
                _playerFactionId,
                141,
                73
            );

            CollectionAssert.AreEqual(
                new[] { "Visible mine" },
                data.Pending.Rows.Select(row => row.Text)
            );
        }

        [Test]
        public void CreateRenderData_RetreatEligibilityChanged_UpdatesRetreatButton()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);
            _controller.CreateRenderData(view, _playerFactionId, 0, 0);
            _pending = new PendingCombatResult
            {
                PlanetInstanceID = _pending.PlanetInstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                AttackerCanRetreat = false,
            };
            _controller.SyncPendingCombatWindow();

            BattleAlertWindowRenderData data = _controller.CreateRenderData(
                view,
                _playerFactionId,
                0,
                0
            );

            Assert.IsFalse(data.Pending.CommandButtons[0].Interactable);
        }

        [Test]
        public void BindWindow_BeforeInitialize_ThrowsInvalidOperationException()
        {
            BattleAlertWindowController controller = CreateController();
            BattleAlertWindowView view = UnityEngine.Object.Instantiate(
                _windowLayer.BattleAlertWindowPrefab,
                _rootObject.transform
            );

            Assert.Throws<InvalidOperationException>(() => controller.BindWindow(view));
        }

        [Test]
        public void RetreatButton_ResolvedCombat_PreservesResultAndRoutesRefresh()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);

            FindButton(view, "RetreatButtonImage").onClick.Invoke();

            Assert.IsTrue(_controller.HasCombatResult(view));
            Assert.AreEqual(1, _stopMusicCount);
            Assert.AreEqual(1, _actions.RebuildCount);
            Assert.AreEqual(2, _dirtyCount);
        }

        [Test]
        public void PresentResolvedResults_RemoteCombat_PreservesWindowAndPresentsResult()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);
            _pending = null;

            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);

            Assert.AreSame(view, _controller.FindWindow());
            Assert.IsTrue(_controller.HasCombatResult(view));
            Assert.AreEqual(2, _playedTracks.Count);
            Assert.AreEqual(1, _stopMusicCount);
            Assert.AreEqual(1, _actions.RebuildCount);
            Assert.IsFalse(_controller.SyncPendingCombatWindow());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RenderWindow_TacticalCommandAvailability_RendersAndGatesTakeCommand(
            bool availability
        )
        {
            BattleAlertWindowView requested = null;
            _pipeline.ResultsResolved -= _controller.PresentResolvedResults;
            const string missingArtwork = "3D model missing for the Assault Frigate.";
            _controller = CreateController(
                availability,
                view =>
                {
                    requested = view;
                    return Task.CompletedTask;
                },
                unavailableReason: availability ? null : missingArtwork
            );
            _controller.Initialize(_actions);
            _pipeline.ResultsResolved += _controller.PresentResolvedResults;
            BattleAlertWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);

            Button takeCommand = FindButton(view, "TakeCommandButtonImage");
            Assert.IsTrue(takeCommand.gameObject.activeInHierarchy);
            Assert.AreEqual(availability, takeCommand.IsInteractable());
            WindowButtonImageTheme artwork = _uiContext
                .GetPlayerFactionTheme()
                .StrategyWindows.BattleAlert.TakeCommandButton;
            Texture expectedTexture = _uiContext.GetTexture(
                availability ? artwork.UpImagePath : artwork.DisabledImagePath
            );
            Assert.AreSame(expectedTexture, takeCommand.GetComponent<RawImage>().texture);
            TMP_Text reason = view.GetComponentsInChildren<TMP_Text>(true)
                .Single(label => label.name == "TakeCommandUnavailableText");
            Assert.That(reason.gameObject.activeInHierarchy, Is.EqualTo(!availability));
            if (!availability)
                Assert.That(reason.text, Is.EqualTo(missingArtwork));
            takeCommand.onClick.Invoke();
            Assert.AreSame(availability ? view : null, requested);
            Assert.IsFalse(_controller.HasCombatResult(view));

            Button autoResolve = FindButton(view, "AutoResolveButtonImage");
            Assert.IsTrue(autoResolve.gameObject.activeSelf);
            Assert.IsTrue(autoResolve.interactable);
            autoResolve.onClick.Invoke();
            Assert.IsTrue(_controller.HasCombatResult(view));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ShowTacticalLaunchFailure_PendingBattle_ResolvesOnlyOnExplicitRequest(
            bool runSimulation
        )
        {
            const string reason = "3D model couldn’t load for the Assault Frigate.";
            _pipeline.ResultsResolved -= _controller.PresentResolvedResults;
            _controller = CreateController(unavailableReason: reason);
            _controller.Initialize(_actions);
            _pipeline.ResultsResolved += _controller.PresentResolvedResults;
            BattleAlertWindowView view = OpenWindow(out UIWindow window);
            view.RequestPrimaryPanel(BattleAlertPanel.SystemAssets);

            _controller.ShowTacticalLaunchFailure(view, "Couldn’t load the Assault Frigate model.");
            _controller.RenderWindow(view, window);

            UIWindow modal = _windowManager.FindWindow<ActionDialogView>();
            Assert.That(modal, Is.Not.Null);
            Assert.That(_windowManager.CanInteractWithWindow(window), Is.False);
            Assert.That(_controller.HasCombatResult(view), Is.False);
            Assert.That(FindButton(view, "TakeCommandButtonImage").interactable, Is.False);
            Button choice = modal
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == (runSimulation ? "Primary" : "Cancel"));
            Assert.That(
                choice.GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo(runSimulation ? "Run Simulation" : "Back to Battle")
            );
            choice.onClick.Invoke();

            Assert.That(_windowManager.FindWindow<ActionDialogView>(), Is.Null);
            Assert.That(_controller.HasCombatResult(view), Is.EqualTo(runSimulation));
            if (!runSimulation)
            {
                Assert.That(_windowManager.CanInteractWithWindow(window), Is.True);
                Assert.That(FindButton(view, "AutoResolveButtonImage").IsInteractable(), Is.True);
                Assert.That(
                    _controller.CreateRenderData(view, _playerFactionId, 0, 0).Pending.Panel,
                    Is.EqualTo(BattleAlertPanel.SystemAssets)
                );
            }
        }

        [Test]
        public async Task RequestTakeCommand_PendingLoad_KeepsAlertOpenForRecoveryAsync()
        {
            TaskCompletionSource<bool> load = new();
            _controller = CreateController(
                true,
                async origin =>
                {
                    await load.Task;
                    _controller.ShowTacticalLaunchFailure(
                        origin,
                        "Could not load the Assault Frigate model."
                    );
                }
            );
            _controller.Initialize(_actions);
            BattleAlertWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            Button takeCommand = FindButton(view, "TakeCommandButtonImage");
            Button simulation = FindButton(view, "AutoResolveButtonImage");

            takeCommand.onClick.Invoke();

            Assert.That(takeCommand.interactable, Is.False);
            Assert.That(simulation.interactable, Is.False);
            Assert.That(_controller.TryCloseWindow(window), Is.True);
            Assert.That(_controller.FindWindow(), Is.SameAs(view));

            load.SetResult(true);
            await Task.Yield();

            Assert.That(_windowManager.FindWindow<ActionDialogView>(), Is.Not.Null);
            Assert.That(_controller.HasCombatResult(view), Is.False);
            Assert.That(simulation.interactable, Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RenderWindow_MissingCommandArtwork_KeepsActionsVisible(bool canRespond)
        {
            BattleAlertWindowTheme theme = _uiContext
                .GetPlayerFactionTheme()
                .StrategyWindows.BattleAlert;
            WindowButtonImageTheme simulationArtwork = theme.AutoResolveButton;
            WindowButtonImageTheme tacticalArtwork = theme.TakeCommandButton;
            try
            {
                theme.AutoResolveButton = null;
                theme.TakeCommandButton = null;
                _controller = CreateController(true, canSubmitResponse: () => canRespond);
                _controller.Initialize(_actions);
                BattleAlertWindowView view = OpenWindow(out UIWindow window);

                _controller.RenderWindow(view, window);

                foreach (
                    (string name, string text) in new[]
                    {
                        ("AutoResolveButtonImage", "Run Simulation"),
                        ("TakeCommandButtonImage", "Take Command"),
                    }
                )
                {
                    Button button = FindButton(view, name);
                    TMP_Text label = button.GetComponentInChildren<TMP_Text>();
                    Assert.IsTrue(button.gameObject.activeInHierarchy);
                    Assert.AreEqual(canRespond, button.interactable);
                    Assert.AreSame(Texture2D.whiteTexture, button.GetComponent<RawImage>().texture);
                    Assert.AreEqual(text, label.text);
                }
            }
            finally
            {
                theme.AutoResolveButton = simulationArtwork;
                theme.TakeCommandButton = tacticalArtwork;
            }
        }

        [Test]
        public async Task RenderWindow_InFlightCombatResponse_ReenablesSimulationAfterSubmissionAsync()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            Button autoResolve = FindButton(view, "AutoResolveButtonImage");
            _resolutionCompletion = new TaskCompletionSource<SpaceCombatCompletedResult>();

            autoResolve.onClick.Invoke();

            Assert.IsTrue(autoResolve.gameObject.activeInHierarchy);
            Assert.IsFalse(autoResolve.interactable);

            _pending.RequiresBothResponses = true;
            _pending.AttackerRetreatResponse = false;
            _resolutionCompletion.SetResult(null);
            await Task.Yield();

            Assert.IsTrue(autoResolve.gameObject.activeInHierarchy);
            Assert.IsTrue(autoResolve.interactable);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ShowTacticalResult_SharedDeliveryInEitherOrder_PresentsOnce(bool sharedFirst)
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);
            _pending = null;
            if (sharedFirst)
                _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);

            _controller.ShowTacticalResult(view, _resolveResult);

            if (!sharedFirst)
                _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            Assert.AreSame(view, _controller.FindWindow());
            Assert.IsTrue(_controller.HasCombatResult(view));
            Assert.AreEqual(2, _playedTracks.Count);
            Assert.AreEqual(1, _stopMusicCount);
            Assert.AreEqual(1, _actions.RebuildCount);
            Assert.AreEqual(2, _dirtyCount);
            Assert.IsFalse(_controller.SyncPendingCombatWindow());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ShowTacticalResult_RemoteEntryWithoutOrigin_UsesLocalResultWindowOnce(
            bool existingWindow
        )
        {
            BattleAlertWindowView existing = existingWindow ? OpenWindow(out UIWindow _) : null;
            _pending = null;

            _controller.ShowTacticalResult(null, _resolveResult);
            BattleAlertWindowView presented = _controller.FindWindow();
            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);

            Assert.IsNotNull(presented);
            if (existingWindow)
                Assert.AreSame(existing, presented);
            Assert.IsTrue(_controller.HasCombatResult(presented));
            Assert.AreEqual(existingWindow ? 2 : 1, _playedTracks.Count);
            Assert.AreEqual(1, _actions.RebuildCount);
            Assert.AreSame(presented, _controller.FindWindow());
            Assert.IsFalse(_controller.SyncPendingCombatWindow());
        }

        [Test]
        public void PresentResolvedResults_DismissedDuplicate_DoesNotReopenOrReplayAudio()
        {
            _pending = null;
            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            BattleAlertWindowView view = _controller.FindWindow();
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            view.RequestClose();
            int dirtyCount = _dirtyCount;

            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            _controller.SyncPendingCombatWindow();

            Assert.IsNull(_controller.FindWindow());
            Assert.IsEmpty(_windowManager.Windows);
            Assert.AreEqual(1, _playedTracks.Count);
            Assert.AreEqual(1, _stopMusicCount);
            Assert.AreEqual(dirtyCount, _dirtyCount);
        }

        [Test]
        public void PresentResolvedResults_UninvolvedFaction_DoesNotOpenWindow()
        {
            _pending = null;
            _resolveResult.AttackerOwnerInstanceID = "third-faction";
            _resolveResult.DefenderOwnerInstanceID = "fourth-faction";

            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);

            Assert.IsNull(_controller.FindWindow());
            Assert.IsEmpty(_playedTracks);
            Assert.AreEqual(0, _actions.RebuildCount);
        }

        [TestCase(_playerFactionId, 0)]
        [TestCase(_opponentFactionId, 1)]
        public void PresentResolvedResults_ExplicitWithdrawal_PreservesParticipantAudio(
            string retreatingFactionID,
            int playedTracks
        )
        {
            _pending = null;
            _resolveResult.ManualRetreatingFactionID = retreatingFactionID;

            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);

            Assert.IsTrue(_controller.HasCombatResult(_controller.FindWindow()));
            Assert.AreEqual(playedTracks, _playedTracks.Count);
            Assert.AreEqual(1, _stopMusicCount);
        }

        [TestCase(BattleAlertChoice.Retreat)]
        [TestCase(BattleAlertChoice.AutoResolve)]
        public async Task PresentResolvedResults_LocalRequestCompletes_DoesNotReplayPresentationAsync(
            BattleAlertChoice choice
        )
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);
            _resolutionCompletion = new TaskCompletionSource<SpaceCombatCompletedResult>();
            view.RequestChoice(choice);
            _pending = null;
            _resolveResult.ManualRetreatingFactionID =
                choice == BattleAlertChoice.Retreat ? _playerFactionId : null;
            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            int tracks = _playedTracks.Count;
            int stopped = _stopMusicCount;
            int dirty = _dirtyCount;

            _resolutionCompletion.SetResult(_resolveResult);
            await _resolutionCompletion.Task;
            await Task.Yield();

            Assert.AreSame(view, _controller.FindWindow());
            Assert.IsTrue(_controller.HasCombatResult(view));
            Assert.AreEqual(tracks, _playedTracks.Count);
            Assert.AreEqual(stopped, _stopMusicCount);
            Assert.AreEqual(dirty, _dirtyCount);
            Assert.AreEqual(1, _actions.RebuildCount);
        }

        [Test]
        public void PresentResolvedResults_NewerPendingEncounter_DefersWithoutReplacingDecision()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);
            _pending = new PendingCombatResult
            {
                Tick = _resolveResult.Tick + 1,
                PlanetInstanceID = _retreatPlanet.InstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
            };

            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            _controller.SyncPendingCombatWindow();

            Assert.AreSame(view, _controller.FindWindow());
            Assert.IsFalse(_controller.HasCombatResult(view));
            Assert.AreEqual(
                BattleAlertWindowMode.Pending,
                _controller.CreateRenderData(view, _playerFactionId, 0, 0).Mode
            );
            Assert.AreEqual(1, _playedTracks.Count);

            _pending = null;
            _controller.SyncPendingCombatWindow();

            Assert.IsTrue(_controller.HasCombatResult(view));
            Assert.AreEqual(2, _playedTracks.Count);
        }

        [Test]
        public void PresentResolvedResults_PendingEncounterWithSameDisplayIdentity_PreservesDecision()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);

            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);

            Assert.IsFalse(_controller.HasCombatResult(view));
        }

        [Test]
        public void SyncPendingCombatWindow_NewerPendingWithQueuedOutcome_DoesNotBuildCombatSnapshot()
        {
            _controller.SyncPendingCombatWindow();
            _pending = new PendingCombatResult
            {
                Tick = _resolveResult.Tick + 1,
                PlanetInstanceID = _retreatPlanet.InstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
            };
            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            _pendingSnapshotReads = 0;

            _controller.SyncPendingCombatWindow();

            Assert.AreEqual(0, _pendingSnapshotReads);
        }

        [Test]
        public void PresentResolvedResults_OpenResult_QueuesNextOutcomeUntilClose()
        {
            _pending = null;
            _controller.OpenResult(
                new BombardmentCompletedResult
                {
                    Planet = _resolveResult.Planet,
                    AttackerOwnerInstanceID = _playerFactionId,
                    DefenderOwnerInstanceID = _opponentFactionId,
                }
            );
            BattleAlertWindowView firstView = _controller.FindWindow();

            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);

            Assert.AreEqual(
                "Orbital bombardment of Corellia",
                _controller.CreateRenderData(firstView, _playerFactionId, 0, 0).Result.Title
            );
            Assert.IsEmpty(_playedTracks);
            UIComponentTestHelper.InvokeLifecycle(firstView, "Awake");
            firstView.RequestClose();
            _controller.SyncPendingCombatWindow();

            BattleAlertWindowView resultView = _controller.FindWindow();
            Assert.IsTrue(_controller.HasCombatResult(resultView));
            Assert.AreEqual(1, _windowManager.Windows.Count);
            Assert.AreEqual(1, _playedTracks.Count);
        }

        [Test]
        public void ResetSession_GameReplaced_DoesNotPresentQueuedOldOutcome()
        {
            _pending = null;
            _controller.OpenResult(
                new BombardmentCompletedResult
                {
                    Planet = _resolveResult.Planet,
                    AttackerOwnerInstanceID = _playerFactionId,
                    DefenderOwnerInstanceID = _opponentFactionId,
                }
            );
            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            _controller.ResetSession();
            foreach (UIWindow window in _windowManager.Windows.ToArray())
                _windowManager.DestroyWindow(window);
            GameRoot replacement = CreateGame(out Planet planet, out _, out _);
            _uiContext.ReplaceGame(replacement);
            _visiblePlanet = planet;

            bool changed = _controller.SyncPendingCombatWindow();

            Assert.IsFalse(changed);
            Assert.IsNull(_controller.FindWindow());
            Assert.IsEmpty(_playedTracks);
        }

        [Test]
        public void ResetSession_GameReplaced_PresentsNewOutcomes()
        {
            _pending = null;
            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            _controller.ResetSession();
            foreach (UIWindow window in _windowManager.Windows.ToArray())
                _windowManager.DestroyWindow(window);
            GameRoot replacement = CreateGame(
                out Planet planet,
                out GameFleet playerFleet,
                out GameFleet opponentFleet
            );
            planet.DisplayName = "Replacement world";
            _uiContext.ReplaceGame(replacement);
            _visiblePlanet = planet;
            SpaceCombatCompletedResult result = new()
            {
                Planet = planet,
                AttackerFleet = playerFleet,
                DefenderFleet = opponentFleet,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                Winner = SpaceCombatCompletedResult.BattleOutcome.Defender,
            };

            _pipeline.ProcessResults(new[] { result }, processMessages: false);

            BattleAlertWindowView view = _controller.FindWindow();
            Assert.IsTrue(_controller.HasCombatResult(view));
            Assert.That(
                _controller.CreateRenderData(view, _playerFactionId, 0, 0).Result.Title,
                Does.Contain("Replacement world")
            );
        }

        [Test]
        public async Task PresentResolvedResults_DismissedBeforeLocalCompletion_DoesNotReplaceNewDecisionAsync()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);
            _resolutionCompletion = new TaskCompletionSource<SpaceCombatCompletedResult>();
            view.RequestChoice(BattleAlertChoice.AutoResolve);
            _pending = null;
            _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            view.RequestClose();
            _pending = new PendingCombatResult
            {
                Tick = _resolveResult.Tick + 1,
                PlanetInstanceID = _retreatPlanet.InstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
            };
            _controller.SyncPendingCombatWindow();
            BattleAlertWindowView nextView = _controller.FindWindow();
            int tracks = _playedTracks.Count;

            _resolutionCompletion.SetResult(_resolveResult);
            await _resolutionCompletion.Task;
            await Task.Yield();

            Assert.AreSame(nextView, _controller.FindWindow());
            Assert.IsFalse(_controller.HasCombatResult(nextView));
            Assert.AreEqual(tracks, _playedTracks.Count);
        }

        [Test]
        public void OpenResult_Bombardment_OpensSharedResultWindowWithoutBattleMusic()
        {
            _pending = null;
            BombardmentCompletedResult result = new BombardmentCompletedResult
            {
                Planet = _resolveResult.Planet,
                AttackingFaction = _game.GetFactionByOwnerInstanceID(_playerFactionId),
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
            };

            _controller.OpenResult(result);

            BattleAlertWindowView view = _controller.FindWindow();
            BattleAlertWindowRenderData data = _controller.CreateRenderData(
                view,
                _playerFactionId,
                141,
                73
            );
            Assert.IsTrue(_controller.HasCombatResult(view));
            Assert.IsTrue(_windowManager.Windows.Single().Modal);
            Assert.AreEqual(BattleAlertWindowMode.Result, data.Mode);
            Assert.AreEqual(BattleResultCategory.CapitalShips, data.Result.Category);
            Assert.AreEqual("Orbital bombardment of Corellia", data.Result.Title);
            Assert.IsEmpty(_playedTracks);
            CollectionAssert.AreEqual(
                new[] { StrategyUISoundPaths.OrbitalBombardment },
                _playedSfx
            );
        }

        [Test]
        public void OpenResult_PlanetaryAssault_DefaultsToTroopsWithoutBattleMusic()
        {
            _pending = null;
            PlanetaryAssaultCompletedResult result = new PlanetaryAssaultCompletedResult
            {
                Planet = _resolveResult.Planet,
                AttackingFaction = _game.GetFactionByOwnerInstanceID(_playerFactionId),
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
            };

            _controller.OpenResult(result);

            BattleAlertWindowView view = _controller.FindWindow();
            BattleAlertWindowRenderData data = _controller.CreateRenderData(
                view,
                _playerFactionId,
                141,
                73
            );
            Assert.IsTrue(_controller.HasCombatResult(view));
            Assert.IsTrue(_windowManager.Windows.Single().Modal);
            Assert.AreEqual(BattleAlertWindowMode.Result, data.Mode);
            Assert.AreEqual(BattleResultCategory.Troops, data.Result.Category);
            Assert.AreEqual("Assault on Corellia", data.Result.Title);
            Assert.IsEmpty(_playedTracks);
            CollectionAssert.AreEqual(new[] { StrategyUISoundPaths.PlanetaryAssault }, _playedSfx);
        }

        [Test]
        public void OpenResult_SpaceCombat_PlaysCompletedBattleMusic()
        {
            _pending = null;

            _controller.OpenResult(_resolveResult);

            Assert.AreEqual(1, _stopMusicCount);
            Assert.AreEqual(1, _playedTracks.Count);
            Assert.IsNotEmpty(_playedTracks[0]);
        }

        [Test]
        public void OpenReport_SpaceCombat_PreservesStrategyMusic()
        {
            CombatReport report = new CombatReport
            {
                CombatType = CombatReportType.SpaceBattle,
                PerspectiveOwnerInstanceID = _playerFactionId,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                Winner = SpaceCombatCompletedResult.BattleOutcome.Defender,
                Title = "Battle at Corellia",
                Body = "The defending fleet was victorious.",
            };

            _controller.OpenReport(report);

            Assert.AreEqual(0, _stopMusicCount);
            Assert.IsEmpty(_playedTracks);
        }

        [Test]
        public void OpenReport_PlanetaryAssault_PlaysReportSoundWithoutChangingMusic()
        {
            CombatReport report = new CombatReport
            {
                CombatType = CombatReportType.PlanetaryAssault,
                PerspectiveOwnerInstanceID = _playerFactionId,
                AttackerOwnerInstanceID = _opponentFactionId,
                DefenderOwnerInstanceID = _playerFactionId,
                Title = "Assault on Corellia",
                Body = "The defending troops repulsed the assault.",
            };

            _controller.OpenReport(report);

            Assert.AreEqual(0, _stopMusicCount);
            Assert.IsEmpty(_playedTracks);
            CollectionAssert.AreEqual(new[] { StrategyUISoundPaths.PlanetaryAssault }, _playedSfx);
        }

        [Test]
        public void OpenReport_Bombardment_PlaysReportSoundWithoutChangingMusic()
        {
            CombatReport report = new CombatReport
            {
                CombatType = CombatReportType.Bombardment,
                PerspectiveOwnerInstanceID = _playerFactionId,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                Title = "Orbital bombardment of Corellia",
                Body = "The bombardment damaged planetary defenses.",
            };

            _controller.OpenReport(report);

            Assert.AreEqual(0, _stopMusicCount);
            Assert.IsEmpty(_playedTracks);
            CollectionAssert.AreEqual(
                new[] { StrategyUISoundPaths.OrbitalBombardment },
                _playedSfx
            );
        }

        [Test]
        public void OpenFleet_PlayerFleetWithdrawn_OpensRetreatPlanet()
        {
            _pending = null;
            _controller.OpenResult(_resolveResult);
            BattleAlertWindowView view = _controller.FindWindow();

            view.RequestOpenFleet();

            Assert.AreSame(_retreatPlanet, _actions.OpenedFleet);
        }

        [Test]
        public void OpenFleet_RetreatPlanetHidden_DoesNotOpenPlanet()
        {
            _pending = null;
            _retreatPlanet = null;
            _controller.OpenResult(_resolveResult);
            BattleAlertWindowView view = _controller.FindWindow();

            view.RequestOpenFleet();

            Assert.IsNull(_actions.OpenedFleet);
        }

        [Test]
        public void CloseRequested_ReportWithContinuation_ClosesWindowAndInvokesContinuation()
        {
            _pending = null;
            int continuationCount = 0;
            CombatReport report = new CombatReport
            {
                CombatType = CombatReportType.SpaceBattle,
                PerspectiveOwnerInstanceID = _playerFactionId,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                Title = "Battle at Corellia",
                Body = "The defending fleet was victorious.",
            };
            _controller.OpenReport(report, () => continuationCount++);
            BattleAlertWindowView view = _controller.FindWindow();

            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            view.RequestClose();

            Assert.IsNull(_controller.FindWindow());
            Assert.AreEqual(1, continuationCount);
        }

        [Test]
        public void TryCloseWindow_ReportWithContinuation_ClosesWindowAndInvokesContinuation()
        {
            _pending = null;
            int continuationCount = 0;
            CombatReport report = new CombatReport
            {
                CombatType = CombatReportType.SpaceBattle,
                PerspectiveOwnerInstanceID = _playerFactionId,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                Title = "Battle at Corellia",
                Body = "The defending fleet was victorious.",
            };
            _controller.OpenReport(report, () => continuationCount++);
            UIWindow window = _windowManager.Windows.Single();

            bool handled = _controller.TryCloseWindow(window);

            Assert.IsTrue(handled);
            Assert.IsNull(_controller.FindWindow());
            Assert.AreEqual(1, continuationCount);
        }

        [Test]
        public void ControlButton_PointerDown_PlaysSharedControlSoundBeforeClick()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow window);
            _controller.RenderWindow(view, window);
            RawImagePressVisual pressVisual = view.GetComponentsInChildren<RawImagePressVisual>(
                    true
                )
                .Single(visual => visual.name == "SummaryButtonImage");

            pressVisual.OnPointerDown(
                new PointerEventData(null) { button = PointerEventData.InputButton.Left }
            );

            CollectionAssert.AreEqual(new[] { StrategyUISoundPaths.ControlPress }, _playedSfx);
        }

        [Test]
        public void ViewDestroyed_BoundSession_ReleasesControllerState()
        {
            BattleAlertWindowView view = OpenWindow(out UIWindow _);

            UIComponentTestHelper.InvokeLifecycle(view, "OnDestroy");

            Assert.Throws<InvalidOperationException>(() =>
                _controller.CreateRenderData(view, _playerFactionId, 0, 0)
            );
        }

        /// <summary>
        /// Creates controller.
        /// </summary>
        /// <param name="takeCommandAvailability">Whether Take Command accepts input.</param>
        /// <param name="takeCommand">Receives an admitted tactical request.</param>
        /// <param name="canSubmitResponse">Gets whether the session can submit battle responses.</param>
        /// <param name="unavailableReason">The reason Take Command is unavailable.</param>
        /// <returns>The created controller.</returns>
        private BattleAlertWindowController CreateController(
            bool takeCommandAvailability = false,
            Func<BattleAlertWindowView, Task> takeCommand = null,
            Func<bool> canSubmitResponse = null,
            string unavailableReason = null
        )
        {
            return new BattleAlertWindowController(
                () => _pending != null,
                () =>
                {
                    _pendingSnapshotReads++;
                    return _pending;
                },
                () => ResolveCombatAsync(true),
                () => ResolveCombatAsync(false),
                () => _uiContext,
                instanceId =>
                    _retreatPlanet?.InstanceID == instanceId ? _retreatPlanet
                    : _visiblePlanet?.InstanceID == instanceId ? _visiblePlanet
                    : null,
                path => _playedSfx.Add(path),
                path => _playedTracks.Add(path),
                () => _stopMusicCount++,
                _windowLayer,
                _windowManager,
                () => new Vector2Int(141, 73),
                window => _windowManager.DestroyWindow(window),
                () => _dirtyCount++,
                () => (takeCommandAvailability, unavailableReason),
                takeCommand,
                canSubmitResponse
            );
        }

        /// <summary>
        /// Releases a fixture combat outcome through the same pipeline boundary as the live session.
        /// </summary>
        /// <param name="retreat">Whether the local participant explicitly requested withdrawal.</param>
        /// <returns>The fixture-controlled execution completion.</returns>
        private Task<SpaceCombatCompletedResult> ResolveCombatAsync(bool retreat)
        {
            if (_resolutionCompletion != null)
                return _resolutionCompletion.Task;
            if (_resolveResult != null)
            {
                _resolveResult.ManualRetreatingFactionID = retreat ? _playerFactionId : null;
                _pending = null;
                _pipeline.ProcessResults(new[] { _resolveResult }, processMessages: false);
            }
            return Task.FromResult(_resolveResult);
        }

        /// <summary>
        /// Creates game.
        /// </summary>
        /// <param name="planet">Receives the planet.</param>
        /// <param name="playerFleet">Receives the player fleet.</param>
        /// <param name="opponentFleet">Receives the opponent fleet.</param>
        /// <returns>The created game.</returns>
        private GameRoot CreateGame(
            out Planet planet,
            out GameFleet playerFleet,
            out GameFleet opponentFleet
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
            planet = new Planet
            {
                InstanceID = "planet",
                DisplayName = "Corellia",
                OwnerInstanceID = _opponentFactionId,
                IsColonized = true,
            };
            game.AttachNode(planet, planetSector);
            playerFleet = CreateFleet("player-fleet", _playerFactionId);
            opponentFleet = CreateFleet("opponent-fleet", _opponentFactionId);
            return game;
        }

        /// <summary>
        /// Creates fleet.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <returns>The created fleet.</returns>
        private static GameFleet CreateFleet(string instanceId, string ownerId)
        {
            CapitalShip ship = new CapitalShip
            {
                InstanceID = $"{instanceId}-ship",
                OwnerInstanceID = ownerId,
            };
            return new GameFleet(ownerId, instanceId, new List<CapitalShip> { ship })
            {
                InstanceID = instanceId,
            };
        }

        /// <summary>
        /// Opens window.
        /// </summary>
        /// <param name="window">Receives the window.</param>
        /// <returns>The result of open window.</returns>
        private BattleAlertWindowView OpenWindow(out UIWindow window)
        {
            _controller.SyncPendingCombatWindow();
            BattleAlertWindowView view = _controller.FindWindow();
            window = _windowManager.Windows.Single();
            UIComponentTestHelper.InvokeLifecycle(view, "Awake");
            return view;
        }

        /// <summary>
        /// Finds button.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="objectName">The object name.</param>
        /// <returns>The matching button.</returns>
        private static Button FindButton(BattleAlertWindowView view, string objectName)
        {
            return view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == objectName);
        }

        private sealed class TestActions : IBattleAlertWindowActions
        {
            public Planet OpenedFleet { get; private set; }

            public int RebuildCount { get; private set; }

            /// <summary>
            /// Opens battle result fleet.
            /// </summary>
            /// <param name="planet">The planet.</param>
            /// <param name="sourceX">The source x.</param>
            /// <param name="sourceY">The source y.</param>
            public void OpenBattleResultFleet(Planet planet, int sourceX, int sourceY)
            {
                OpenedFleet = planet;
            }

            /// <summary>
            /// Opens battle result sector.
            /// </summary>
            /// <param name="planetSector">The planet sector.</param>
            /// <param name="sourceX">The source x.</param>
            /// <param name="sourceY">The source y.</param>
            public void OpenBattleResultSector(
                GalaxyPlanetSector planetSector,
                int sourceX,
                int sourceY
            ) { }

            /// <summary>
            /// Rebuilds battle snapshot.
            /// </summary>
            public void RebuildBattleSnapshot()
            {
                RebuildCount++;
            }
        }
    }
}
