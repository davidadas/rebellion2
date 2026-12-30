using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Modding;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Sessions
{
    public sealed class EncounterProvidersTests
    {
        private const string _player = "FNEMP1";
        private const string _enemy = "FNALL1";
        private GameRoot _game;
        private Planet _planet;
        private GameSession _session;
        private TestMod _mod;

        /// <summary>
        /// Creates the two factions, target planet and gameplay mod.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TacticalTestData.ConfigureCampaignRules(TestConfig.Create()));
            _game.GetFactions().Add(new Faction { InstanceID = _enemy, DisplayName = "Alliance" });
            _game.GetFactions().Add(new Faction { InstanceID = _player, DisplayName = "Empire" });
            foreach (var faction in _game.GetFactions())
                faction.Settings = new FactionSettings { BattleLossLoyaltyDivisor = 80 };
            _game.Summary.PlayerFactionID = _player;
            _game.SetFactionController(_player, "player", PlayerControllerType.Human);
            _game.SetGameSpeed(TickSpeed.Fast);
            var sector = new PlanetSector { InstanceID = "sector" };
            _game.AttachNode(sector, _game.Galaxy);
            _planet = new Planet
            {
                InstanceID = "target",
                DisplayName = "Target",
                OwnerInstanceID = _enemy,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            _game.AttachNode(_planet, sector);
            _mod = new TestMod();
        }

        /// <summary>
        /// Releases registrations and campaign state.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _mod.Context?.Disconnect();
            _session?.Dispose();
        }

        [Test]
        public void Connect_CoordinatedCampaign_DisablesAllProviders()
        {
            Connect(true);
            Assert.IsFalse(_session.Encounters.HasMissionProvider);
            Assert.IsFalse(_session.Encounters.HasAssaultProvider);
            Assert.IsFalse(_session.Encounters.HasSpaceProvider);
        }

        [Test]
        public void Disconnect_ActiveCampaign_RemovesAllProviders()
        {
            Connect();
            _mod.Context.Disconnect();
            Assert.IsFalse(_session.Encounters.HasMissionProvider);
            Assert.IsFalse(_session.Encounters.HasAssaultProvider);
            Assert.IsFalse(_session.Encounters.HasSpaceProvider);
        }

        [Test]
        public void RegisterMissionProvider_AfterInitialization_RejectsRegistration()
        {
            Connect();
            Assert.Throws<InvalidOperationException>(() =>
                _mod.Context.RegisterMissionProvider(_mod)
            );
        }

        [Test]
        public void ProcessTick_PendingObjective_SuspendsUntilFailureAndFinishesOnce()
        {
            PrepareDiplomacy();
            int completions = 0;
            _session.Tick.TickCompleted += () => completions++;
            _session.Tick.ProcessTick();
            Assert.IsNotNull(_mod.Objective);
            Assert.AreEqual("diplomat", _mod.Objective.Participants.Single().InstanceID);
            Assert.AreEqual(0, completions);
            Assert.IsFalse(_session.CanCaptureSettledState);
            var command = _session.ExecuteCommandAsync(() => _game.CurrentTick);
            Assert.IsFalse(command.IsCompleted);
            _session.Tick.ProcessTick();
            _mod.Mission.SetResult(new MissionObjectiveOutcome(null));
            _session.PumpCommands();
            _session.PumpCommands();
            Assert.IsTrue(command.IsCompleted);
            Assert.AreEqual(1, completions);
            Assert.AreEqual(1, _game.CurrentTick);
            Assert.AreNotEqual(_player, _planet.OwnerInstanceID);
            Assert.IsTrue(_session.CanCaptureSettledState);
        }

        [TestCase("diplomat", 0)]
        [TestCase("unknown", 100)]
        public void ProcessTick_ProvidedOrInvalidParticipant_AppliesSuccessOrRollsNormally(
            string id,
            int chance
        )
        {
            PrepareDiplomacy(chance);
            _mod.Mission.SetResult(new MissionObjectiveOutcome(id));
            _session.Tick.ProcessTick();
            _session.PumpCommands();
            Assert.AreEqual(_player, _planet.OwnerInstanceID);
            Assert.IsTrue(_session.Tick.IsSettled);
        }

        [Test]
        public void ProcessTick_DeclinedMission_UsesOrdinaryRollWithoutSuspending()
        {
            PrepareDiplomacy();
            _mod.Accept = false;
            _session.Tick.ProcessTick();
            Assert.IsNull(_mod.Objective);
            Assert.IsTrue(_session.Tick.IsSettled);
            Assert.AreEqual(_player, _planet.OwnerInstanceID);
        }

        [Test]
        public void ProcessTick_FaultedMission_LogsAndUsesNormalResolution()
        {
            PrepareDiplomacy();
            UnityEngine.TestTools.LogAssert.Expect(
                UnityEngine.LogType.Error,
                new System.Text.RegularExpressions.Regex(
                    "Could not resolve MissionEncounter: .*provider failure"
                )
            );
            _mod.Mission.SetException(new InvalidOperationException("provider failure"));
            _session.Tick.ProcessTick();
            _session.PumpCommands();
            Assert.IsTrue(_session.Tick.IsSettled);
            Assert.AreEqual(_player, _planet.OwnerInstanceID);
        }

        [Test]
        public void ProcessTick_SecondProviderAccepts_UsesFirstWillingModOnly()
        {
            PrepareDiplomacy();
            var other = new TestMod();
            var context = new ModContext(
                ContentModDefinition.Create(
                    "other",
                    "1",
                    "Other",
                    new ContentPackDefinition { ID = "base", Version = "1" }
                )
            );
            context.Initialize(other);
            context.Connect(_session, false);
            try
            {
                _session.Tick.ProcessTick();
                Assert.IsNotNull(_mod.Objective);
                Assert.IsNull(other.Objective);
            }
            finally
            {
                context.Disconnect();
            }
        }

        [Test]
        public void Cancel_UnresponsiveMission_ResumesNormalResolution()
        {
            PrepareDiplomacy();
            _session.Tick.ProcessTick();
            _session.Encounters.Cancel();
            _session.PumpCommands();
            Assert.IsTrue(_mod.Token.IsCancellationRequested);
            Assert.IsTrue(_session.Tick.IsSettled);
            Assert.AreEqual(_player, _planet.OwnerInstanceID);
        }

        [Test]
        public void ReplaceGame_UnfinishedMission_IgnoresLateResult()
        {
            PrepareDiplomacy();
            _session.Tick.ProcessTick();
            var replacement = TestGame.Create(TestConfig.Create());
            _session.ReplaceGame(replacement);
            Assert.IsTrue(_mod.Token.IsCancellationRequested);
            _mod.Mission.SetResult(new MissionObjectiveOutcome("diplomat"));
            _session.PumpCommands();
            Assert.IsTrue(_session.CanCaptureSettledState);
            Assert.AreSame(replacement, _session.Game);
            Assert.AreEqual(0, replacement.CurrentTick);
            Assert.AreNotEqual(_player, _planet.OwnerInstanceID);
        }

        [Test]
        public async Task ExecuteAsync_CancelledAssault_KeepsRegimentsAndDiscardsLateResult()
        {
            var order = Assault();
            _session.Encounters.Cancel();
            _session.PumpCommands();
            _mod.Assault.SetResult(
                new PlanetaryAssaultOutcome(Array.Empty<string>(), new[] { "garrison" })
            );
            _session.PumpCommands();
            Assert.IsFalse((await order).Accepted);
            Assert.IsTrue(_mod.Token.IsCancellationRequested);
            Assert.IsNotNull(_game.GetSceneNodeByInstanceID<Regiment>("garrison"));
            Assert.IsTrue(_session.CanCaptureSettledState);
        }

        [Test]
        public async Task ExecuteAsync_ProvidedAssault_TransfersPlanetAndPublishesOnce()
        {
            var order = Assault();
            Assert.IsFalse(order.IsCompleted);
            Assert.IsFalse(_session.CanExecuteCommands);
            Assert.IsFalse(_session.Tick.CanAcceptPlayerActions);
            Assert.IsTrue(_session.Tick.IsBusy);
            Assert.AreEqual("garrison", _mod.Landing.Defenders.Single().InstanceID);
            int events = 0;
            _session.Pipeline.PlanetaryAssaultsResolved += results => events += results.Count;
            _mod.Assault.SetResult(
                new PlanetaryAssaultOutcome(Array.Empty<string>(), new[] { "garrison" })
            );
            _session.PumpCommands();
            var result = await order;
            Assert.IsTrue(result.Accepted);
            Assert.IsNotNull(result.CombatReport);
            Assert.AreEqual(_player, _planet.OwnerInstanceID);
            Assert.AreEqual(1, events);
        }

        [TestCase("invader")]
        [TestCase("unknown")]
        [TestCase("garrison,garrison")]
        public async Task ExecuteAsync_InvalidAssaultLoss_RejectsWithoutChangingEitherSide(
            string losses
        )
        {
            var order = Assault();
            _mod.Assault.SetResult(
                new PlanetaryAssaultOutcome(new[] { "invader" }, losses.Split(','))
            );
            _session.PumpCommands();
            Assert.IsFalse((await order).Accepted);
            Assert.AreEqual(_enemy, _planet.OwnerInstanceID);
            Assert.IsNotNull(_game.GetSceneNodeByInstanceID<Regiment>("invader"));
            Assert.IsNotNull(_game.GetSceneNodeByInstanceID<Regiment>("garrison"));
            Assert.IsTrue(_session.CanExecuteCommands);
        }

        [Test]
        public void Begin_ValidSpaceOutcome_ResumesTickWithCampaignLosses()
        {
            var battle = Battle();
            Assert.IsFalse(battle.IsCompleted);
            Assert.IsFalse(_session.CanCaptureSettledState);
            Assert.AreEqual(1, _mod.Battle.Attackers.Count);
            bool canAutosave = false;
            _session.Tick.TickCompleted += () => canAutosave = _session.CanCaptureSettledState;
            _mod.Space.SetResult(
                new SpaceCombatOutcome(
                    new[]
                    {
                        new SpaceCombatUnitOutcome("player-ship", 85),
                        new SpaceCombatUnitOutcome("enemy-ship", 0),
                    }
                )
            );
            _session.PumpCommands();
            Assert.IsTrue(battle.IsCompleted);
            Assert.IsNotNull(battle.Result);
            Assert.IsTrue(canAutosave);
            Assert.AreEqual(
                85,
                _game.GetSceneNodeByInstanceID<CapitalShip>("player-ship").CurrentHullStrength
            );
            Assert.IsNull(_session.GetService<SpaceCombatCommands>().ActiveTacticalCombat);
            Assert.IsTrue(_session.Tick.IsSettled);
        }

        [TestCase("enemy-ship", 101)]
        [TestCase("enemy-ship", -1)]
        [TestCase("unknown", 0)]
        [TestCase("player-ship", 0)]
        public void Begin_InvalidSpaceOutcome_KeepsTheOriginalDecision(string id, int remaining)
        {
            var battle = Battle();
            _mod.Space.SetResult(
                new SpaceCombatOutcome(
                    new[]
                    {
                        new SpaceCombatUnitOutcome("player-ship", 25),
                        new SpaceCombatUnitOutcome(id, remaining),
                    }
                )
            );
            _session.PumpCommands();
            Assert.IsTrue(battle.IsCompleted);
            Assert.IsNull(battle.Result);
            Assert.AreEqual(
                100,
                _game.GetSceneNodeByInstanceID<CapitalShip>("player-ship").CurrentHullStrength
            );
            var commands = _session.GetService<SpaceCombatCommands>();
            Assert.IsNull(commands.ActiveTacticalCombat);
            Assert.IsTrue(commands.HasPendingDecision);
            Assert.IsTrue(_session.CanExecuteCommands);
        }

        /// <summary>
        /// Creates a session and activates the mod.
        /// </summary>
        /// <param name="coordinated">Whether a multiplayer owner coordinates the session.</param>
        private void Connect(bool coordinated = false)
        {
            _session = TestGameData.CreateSession(_game);
            var context = new ModContext(
                ContentModDefinition.Create(
                    "test",
                    "1",
                    "Test",
                    new ContentPackDefinition { ID = "base", Version = "1" }
                )
            );
            context.Initialize(_mod);
            context.Connect(_session, coordinated);
        }

        /// <summary>
        /// Starts a manual battle at the player decision.
        /// </summary>
        /// <returns>The pending campaign result.</returns>
        private Task<SpaceCombatResult> Battle()
        {
            AddShip("player", _player);
            AddShip("enemy", _enemy);
            Connect();
            _session.Tick.ReconcileLoadedState();
            var commands = _session.GetService<SpaceCombatCommands>();
            Assert.IsTrue(commands.TryGetPendingTacticalRoster(out var roster));
            var launch = SpaceCombatProviderAdapter.Select(_session, roster);
            Assert.IsNotNull(launch);
            return launch();
        }

        /// <summary>
        /// Submits a local assault against a defended planet.
        /// </summary>
        /// <returns>The pending player order.</returns>
        private Task<PlayerRequestOutcome> Assault()
        {
            CapitalShip ship = AddShip("player", _player);
            var troop = EntityFactory.CreateRegiment("invader", _player);
            troop.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(troop, ship);
            var defender = EntityFactory.CreateRegiment("garrison", _enemy);
            defender.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(defender, _planet);
            Connect();
            var executor = new PlayerRequestExecutor(
                _session,
                new GameManager(() => _game, _session.Tick)
            );
            return executor.ExecuteAsync(
                _player,
                new AssaultRequest { ItemIDs = new[] { "player" }, ObservedTarget = _planet }
            );
        }

        /// <summary>
        /// Adds an operational ship to a fleet.
        /// </summary>
        /// <param name="id">Fleet ID.</param>
        /// <param name="owner">Owning faction.</param>
        /// <returns>The deployed ship.</returns>
        private CapitalShip AddShip(string id, string owner)
        {
            Fleet fleet = EntityFactory.CreateFleet(id, owner);
            var ship = new CapitalShip
            {
                InstanceID = id + "-ship",
                TypeID = owner == _player ? "CSEM006" : "ALCS008",
                OwnerInstanceID = owner,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                RegimentCapacity = 1,
                WeaponRecharge = 10,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Hyperdrive = 1,
                SublightSpeed = 4,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, 10, 10, 10, 10, 100);
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(ship, fleet);
            return ship;
        }

        /// <summary>
        /// Prepares a diplomacy mission due next tick.
        /// </summary>
        /// <param name="chance">Normal success chance.</param>
        private void PrepareDiplomacy(int chance = 100)
        {
            _planet.OwnerInstanceID = null;
            _planet.SetPopularSupport(_player, 50);
            _planet.SetPopularSupport(_enemy, 50);
            _planet.AddVisitor(_player);
            _planet.AddVisitor(_enemy);
            _game.Config.ProbabilityTables.Mission.Diplomacy = new Dictionary<int, int>
            {
                { -10000, chance },
            };
            _game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int>
            {
                { -10000, 0 },
            };
            _game.Config.SupportShift.OwnershipTransferThreshold = 60;
            _game.Config.SupportShift.DiplomacyNeutralPlanetSupportBase = 10;
            _game.Config.SupportShift.DiplomacyNeutralPlanetSupportRange = 0;
            _game.Config.SupportShift.ControlChangeSupportShift = 0;
            Connect();
            Officer officer = EntityFactory.CreateOfficer("diplomat", _player);
            officer.SetBaseRating(SkillRating.Diplomacy, 100);
            Mission mission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                _game,
                _player,
                _planet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            _game.AttachNode(mission, _planet);
            _game.AttachNode(officer, mission);
            mission.Initiate(0);
        }

        private sealed class TestMod
            : GameMod,
                ISpaceCombatProvider,
                IPlanetaryAssaultProvider,
                IMissionProvider
        {
            public bool Accept = true;
            public MissionEncounter Objective;
            public PlanetaryAssaultEncounter Landing;
            public SpaceCombatEncounter Battle;
            public CancellationToken Token;
            public readonly TaskCompletionSource<MissionObjectiveOutcome> Mission = new();
            public readonly TaskCompletionSource<PlanetaryAssaultOutcome> Assault = new();
            public readonly TaskCompletionSource<SpaceCombatOutcome> Space = new();

            /// <summary>
            /// Registers all provider types.
            /// </summary>
            /// <param name="context">Gameplay mod context.</param>
            public override void Initialize(ModContext context)
            {
                context.RegisterMissionProvider(this);
                context.RegisterPlanetaryAssaultProvider(this);
                context.RegisterSpaceCombatProvider(this);
            }

            /// <summary>
            /// Checks the configured acceptance policy.
            /// </summary>
            /// <param name="encounter">The encounter offered by the game.</param>
            /// <returns>Whether to substitute the mod.</returns>
            public bool CanResolve(MissionEncounter encounter) => Accept;

            /// <summary>
            /// Checks the configured acceptance policy.
            /// </summary>
            /// <param name="encounter">The encounter offered by the game.</param>
            /// <returns>Whether to substitute the mod.</returns>
            public bool CanResolve(PlanetaryAssaultEncounter encounter) => Accept;

            /// <summary>
            /// Checks the configured acceptance policy.
            /// </summary>
            /// <param name="encounter">The encounter offered by the game.</param>
            /// <returns>Whether to substitute the mod.</returns>
            public bool CanResolve(SpaceCombatEncounter encounter) => Accept;

            /// <summary>
            /// Records the snapshot and waits for the test result.
            /// </summary>
            /// <param name="encounter">The accepted encounter.</param>
            /// <param name="cancellationToken">Session cancellation signal.</param>
            /// <returns>The controllable provider task.</returns>
            public Task<MissionObjectiveOutcome> ResolveAsync(
                MissionEncounter encounter,
                CancellationToken cancellationToken
            )
            {
                Objective = encounter;
                Token = cancellationToken;
                return Mission.Task;
            }

            /// <summary>
            /// Records the snapshot and waits for the test result.
            /// </summary>
            /// <param name="encounter">The accepted encounter.</param>
            /// <param name="cancellationToken">Session cancellation signal.</param>
            /// <returns>The controllable provider task.</returns>
            public Task<PlanetaryAssaultOutcome> ResolveAsync(
                PlanetaryAssaultEncounter encounter,
                CancellationToken cancellationToken
            )
            {
                Landing = encounter;
                Token = cancellationToken;
                return Assault.Task;
            }

            /// <summary>
            /// Records the snapshot and waits for the test result.
            /// </summary>
            /// <param name="encounter">The accepted encounter.</param>
            /// <param name="cancellationToken">Session cancellation signal.</param>
            /// <returns>The controllable provider task.</returns>
            public Task<SpaceCombatOutcome> ResolveAsync(
                SpaceCombatEncounter encounter,
                CancellationToken cancellationToken
            )
            {
                Battle = encounter;
                Token = cancellationToken;
                return Space.Task;
            }
        }
    }
}
