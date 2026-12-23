using System;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Generation;
using UnityEngine;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Combat
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class BattleAlertWindowProjectorTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _opponentFactionId = "FNEMP1";

        [Test]
        public void Project_WithoutEncounter_ReturnsHiddenPresentationAtRequestedPosition()
        {
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Hidden,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                null,
                null,
                _playerFactionId,
                42,
                73,
                null,
                null
            );

            Assert.AreEqual(BattleAlertWindowMode.Hidden, data.Mode);
            Assert.AreEqual(42, data.X);
            Assert.AreEqual(73, data.Y);
            Assert.IsEmpty(data.ViewButtons);
            Assert.IsNull(data.Pending);
            Assert.IsNull(data.Result);
        }

        [Test]
        public void Project_PendingSummary_ReturnsBattleSummaryAndAvailablePlayerCommands()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            PendingCombatResult pending = new PendingCombatResult
            {
                PlanetInstanceID = scene.Planet.InstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                AttackerCanRetreat = true,
                DefenderCanRetreat = false,
            };
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                10,
                20,
                scene.Context,
                scene.Planet
            );

            Assert.AreEqual(BattleAlertWindowMode.Pending, data.Mode);
            Assert.AreEqual("Battle at Test World", data.Pending.Title);
            Assert.AreEqual("Battle Summary", data.Pending.Header);
            StringAssert.Contains("Alliance fleet", data.Pending.Summary);
            StringAssert.Contains("Imperial forces", data.Pending.Summary);
            Assert.IsEmpty(data.Pending.Rows);
            Assert.AreEqual(4, data.ViewButtons.Count);
            Assert.AreEqual(3, data.Pending.CommandButtons.Count);
            Assert.IsTrue(data.Pending.CommandButtons[0].Interactable);
            Assert.IsTrue(data.Pending.CommandButtons[1].Interactable);
            Assert.IsFalse(data.Pending.CommandButtons[2].Interactable);
            Assert.IsNotNull(data.BackgroundTexture);
            Assert.IsNotNull(data.FrameTexture);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Project_OneParticipantResponded_ShowsReceiptsWithoutRevealingChoices(
            bool viewAsAttacker
        )
        {
            var scene = CreateScene();
            PendingCombatResult pending = new()
            {
                PlanetInstanceID = scene.Planet.InstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                RequiresBothResponses = true,
                AttackerRetreatResponse = false,
            };
            BattleAlertWindowRenderData data = new BattleAlertWindowProjector().Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                viewAsAttacker ? _playerFactionId : _opponentFactionId,
                10,
                20,
                scene.Context,
                scene.Planet
            );

            Assert.AreEqual(
                viewAsAttacker ? "Waiting for player" : string.Empty,
                data.Pending.ResponseStatus
            );
            Assert.AreEqual(viewAsAttacker, data.Pending.CommandButtons[1].Selected);
            Assert.IsFalse(data.Pending.CommandButtons[0].Selected);
            StringAssert.DoesNotContain("responses", data.Pending.Title);
        }

        [Test]
        public void Project_PendingSecondForces_ReturnsFleetHierarchyWithoutPlanetDuplicates()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            scene.Game.AttachNode(
                CreateOfficer("known-officer", _opponentFactionId, "Known Officer"),
                scene.OpponentFleet.GetChildren<CapitalShip>().Single()
            );
            PendingCombatResult pending = BeginEncounter(scene.Game);
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.SecondForces,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );

            Assert.AreEqual("Imperial Forces", data.Pending.Header);
            CollectionAssert.AreEqual(
                new[] { "Opponent Fleet", "Opponent Ship", "Known Officer" },
                data.Pending.Rows.Select(row => row.Text)
            );
            Assert.IsTrue(data.Pending.Rows.All(row => row.IconTexture != null));
            Assert.IsTrue(data.ViewButtons[2].Interactable);
        }

        [Test]
        public void Project_PendingForces_WhenSecondFactionAttacks_IconsStillMatchFactionOrder()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            PendingCombatResult pending = BeginEncounter(scene.Game);
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData alliance = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.FirstForces,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );
            BattleAlertWindowRenderData empire = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.SecondForces,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );

            Assert.AreEqual("Alliance Forces", alliance.Pending.Header);
            CollectionAssert.AreEqual(
                new[] { "Player Fleet", "Player Ship" },
                alliance.Pending.Rows.Select(row => row.Text)
            );
            Assert.AreEqual("Imperial Forces", empire.Pending.Header);
            CollectionAssert.AreEqual(
                new[] { "Opponent Fleet", "Opponent Ship" },
                empire.Pending.Rows.Select(row => row.Text)
            );
        }

        [Test]
        public void Project_PendingForces_LiveFactionOrderChanges_UsesCapturedFactionOrder()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            scene.Game.GetFactions().Reverse();
            PendingCombatResult pending = new PendingCombatResult
            {
                PlanetInstanceID = scene.Planet.InstanceID,
                AttackerOwnerInstanceID = _opponentFactionId,
                DefenderOwnerInstanceID = _playerFactionId,
            };

            BattleAlertWindowRenderData data = new BattleAlertWindowProjector().Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.FirstForces,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );

            Assert.AreEqual("Alliance Forces", data.Pending.Header);
        }

        [Test]
        public void Project_PendingForces_LiveFactionNameChanges_UsesCapturedFactionName()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            scene.Game.GetFactionByOwnerInstanceID(_playerFactionId).DisplayName = "Hidden name";
            PendingCombatResult pending = new PendingCombatResult
            {
                PlanetInstanceID = scene.Planet.InstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
            };

            BattleAlertWindowRenderData data = new BattleAlertWindowProjector().Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.FirstForces,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );

            Assert.AreEqual("Alliance Forces", data.Pending.Header);
        }

        [Test]
        public void Project_PendingSecondForces_ExcludesUnfinishedAndInTransitUnits()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            CapitalShip unfinishedShip = CreateCapitalShip(
                "unfinished-ship",
                _opponentFactionId,
                "Unfinished Ship"
            );
            unfinishedShip.ManufacturingStatus = ManufacturingStatus.Building;
            scene.Game.AttachNode(unfinishedShip, scene.OpponentFleet);
            CapitalShip reinforcement = CreateCapitalShip(
                "reinforcement",
                _opponentFactionId,
                "Incoming Reinforcement"
            );
            reinforcement.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            scene.Game.AttachNode(reinforcement, scene.OpponentFleet);
            PendingCombatResult pending = BeginEncounter(scene.Game);
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.SecondForces,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );

            CollectionAssert.AreEqual(
                new[] { "Opponent Fleet", "Opponent Ship" },
                data.Pending.Rows.Select(row => row.Text)
            );
        }

        [Test]
        public void Project_PendingSecondForces_IncludesActivePlanetStarfighters()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            scene.Planet.OwnerInstanceID = _opponentFactionId;
            Starfighter fighter = CreateStarfighter(
                "planet-fighter",
                _opponentFactionId,
                "Planetary Fighter"
            );
            scene.Game.AttachNode(fighter, scene.Planet);
            PendingCombatResult pending = BeginEncounter(scene.Game);
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData forces = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.SecondForces,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );
            BattleAlertWindowRenderData assets = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.SystemAssets,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );

            CollectionAssert.AreEqual(
                new[] { "Opponent Fleet", "Opponent Ship", "Planetary Fighter" },
                forces.Pending.Rows.Select(row => row.Text)
            );
            Assert.IsFalse(assets.Pending.Rows.Any(row => row.Text == "Planetary Fighter"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Project_ArrivingRaid_ShowsEngagedShipsEvenWithFleetIntelligenceOff(
            bool includeFighterDefenders
        )
        {
            var scene = CreateScene(includeFleets: false);
            Planet target = new()
            {
                InstanceID = "raid-target",
                OwnerInstanceID = _opponentFactionId,
                IsColonized = true,
                PositionX = 5,
            };
            scene.Game.AttachNode(target, scene.Planet.GetParent());
            GameFleet defenders = CreateFleet(
                "defenders",
                _opponentFactionId,
                "Defending Fleet",
                "Carrier"
            );
            scene.Game.AttachNode(defenders, target);
            CapitalShip carrier = defenders.GetChildren<CapitalShip>().Single();
            scene.Game.AttachNode(
                CreateCapitalShip("escort", _opponentFactionId, "Escort"),
                defenders
            );
            scene.Game.AttachNode(
                CreateOfficer("passenger", _opponentFactionId, "Hidden Officer"),
                carrier
            );
            if (includeFighterDefenders)
            {
                carrier.StarfighterCapacity = 1;
                scene.Game.AttachNode(
                    CreateStarfighter("embarked", _opponentFactionId, "Carrier Squadron"),
                    carrier
                );
                scene.Game.AttachNode(
                    CreateStarfighter("garrison", _opponentFactionId, "Planet Squadron"),
                    target
                );
            }
            Starfighter[] raiders =
            {
                CreateStarfighter("red", _playerFactionId, "Red Squadron"),
                CreateStarfighter("gold", _playerFactionId, "Gold Squadron"),
            };
            foreach (Starfighter raider in raiders)
            {
                raider.Hyperdrive = 80;
                scene.Game.AttachNode(raider, scene.Planet);
            }

            var generation = GenerationContextFactory.CreateDefault();
            generation.Game = scene.Game;
            generation.Config.StartingIntelligence = new()
            {
                new()
                {
                    Difficulty = generation.Summary.Difficulty,
                    RevealFleets = false,
                    RevealAgents = false,
                },
            };
            new FogOfWarSeeder().Seed(generation);
            using GameSession session = new(scene.Game, TestGameData.Create(scene.Game.Config));
            Assert.IsTrue(
                session
                    .GetService<MovementCommands>()
                    .TryRequestMove(raiders, target, _playerFactionId)
            );
            int transitTicks = raiders[0].Movement.TransitTicks;
            for (int tick = 0; tick < transitTicks; tick++)
                session.Tick.ProcessTick();
            Assert.IsTrue(
                session.GetService<SpaceCombatCommands>().TryGetPendingCombat(out var pending)
            );
            Assert.AreEqual(target.InstanceID, pending.PlanetInstanceID);
            Planet mapPlanet = session
                .GetService<FogOfWarQueries>()
                .BuildFactionView(scene.Game.GetFactionByOwnerInstanceID(_playerFactionId))
                .GetChildren<Planet>(recursive: true)
                .Single(planet => planet.InstanceID == target.InstanceID);
            Assert.IsEmpty(
                mapPlanet
                    .GetChildren<GameFleet>()
                    .Where(fleet => fleet.OwnerInstanceID == _opponentFactionId)
            );

            string[] ForceRows(BattleAlertPanel panel) =>
                new BattleAlertWindowProjector()
                    .Project(
                        BattleAlertWindowMode.Pending,
                        panel,
                        BattleResultPanel.Summary,
                        BattleResultCategory.CapitalShips,
                        pending,
                        null,
                        _playerFactionId,
                        0,
                        0,
                        scene.Context,
                        mapPlanet
                    )
                    .Pending.Rows.Select(row => row.Text)
                    .ToArray();
            CollectionAssert.AreEquivalent(
                new[] { "Red Squadron", "Gold Squadron" },
                ForceRows(BattleAlertPanel.FirstForces)
            );
            CollectionAssert.AreEqual(
                includeFighterDefenders
                    ? new[]
                    {
                        "Defending Fleet",
                        "Carrier",
                        "Carrier Squadron",
                        "Escort",
                        "Planet Squadron",
                    }
                    : new[] { "Defending Fleet", "Carrier", "Escort" },
                ForceRows(BattleAlertPanel.SecondForces)
            );
        }

        [Test]
        public void Project_PendingSystemAssets_ExcludesFleetsAndIncludesPlanetUnits()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            Building building = CreateBuilding("building", _playerFactionId, "Shipyard");
            scene.Game.AttachNode(building, scene.Planet);
            PendingCombatResult pending = new PendingCombatResult
            {
                PlanetInstanceID = scene.Planet.InstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
            };
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.SystemAssets,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );

            Assert.AreEqual("System Assets", data.Pending.Header);
            CollectionAssert.AreEqual(
                new[] { "Shipyard" },
                data.Pending.Rows.Select(row => row.Text)
            );
            Assert.IsFalse(data.Pending.Rows.Any(row => row.Text.Contains("Fleet")));
        }

        [Test]
        public void Project_PendingEmptyPanel_ReturnsContextualEmptyState()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene(includeFleets: false);
            PendingCombatResult pending = new PendingCombatResult
            {
                PlanetInstanceID = scene.Planet.InstanceID,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
            };
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData forces = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.FirstForces,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );
            BattleAlertWindowRenderData assets = projector.Project(
                BattleAlertWindowMode.Pending,
                BattleAlertPanel.SystemAssets,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                pending,
                null,
                _playerFactionId,
                0,
                0,
                scene.Context,
                scene.Planet
            );

            Assert.AreEqual("No units found.", forces.Pending.Rows[0].Text);
            Assert.AreEqual("No system assets found.", assets.Pending.Rows[0].Text);
        }

        [Test]
        public void Project_ResultSummary_PlayerFleetDestroyed_ReportsDestruction()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            SpaceCombatResult result = CreateResult(
                scene.Planet,
                scene.PlayerFleet,
                scene.OpponentFleet,
                SpaceCombatResult.BattleOutcome.Defender,
                SpaceCombatResult.SideOutcome.Destroyed,
                SpaceCombatResult.SideOutcome.Active
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            Assert.AreEqual(BattleAlertWindowMode.Result, data.Mode);
            StringAssert.Contains("fleet was defeated", data.Result.Summary);
            StringAssert.Contains("fleet has been destroyed", data.Result.Summary);
            Assert.AreEqual(4, data.ViewButtons.Count);
            CollectionAssert.AreEqual(
                new[]
                {
                    new RectInt(418, 88, 41, 41),
                    new RectInt(418, 141, 41, 41),
                    new RectInt(418, 196, 41, 41),
                    new RectInt(418, 250, 41, 41),
                },
                data.ViewButtons.Select(button => button.Bounds)
            );
            Assert.IsNotNull(data.BackgroundTexture);
            Assert.IsNotNull(data.FrameTexture);
        }

        [Test]
        public void Project_ResultSummary_PlayerFleetWithdrawn_ReportsWithdrawal()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            SpaceCombatResult result = CreateResult(
                scene.Planet,
                scene.PlayerFleet,
                scene.OpponentFleet,
                SpaceCombatResult.BattleOutcome.Defender,
                SpaceCombatResult.SideOutcome.Withdrawn,
                SpaceCombatResult.SideOutcome.Active
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            StringAssert.Contains("fleet has withdrawn", data.Result.Summary);
            Assert.IsNotNull(data.BackgroundTexture);
        }

        [Test]
        public void Project_ResultSummary_DrawReportsNoVictor()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            SpaceCombatResult result = CreateResult(
                scene.Planet,
                scene.PlayerFleet,
                scene.OpponentFleet,
                SpaceCombatResult.BattleOutcome.Draw,
                SpaceCombatResult.SideOutcome.Active,
                SpaceCombatResult.SideOutcome.Active
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            StringAssert.Contains("indecisive", data.Result.Summary);
            StringAssert.Contains("no victor", data.Result.Summary);
        }

        [Test]
        public void Project_ResultSummary_PlayerDefendsOwnedPlanet_DoesNotReportSelfBlockade()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            SpaceCombatResult result = new SpaceCombatResult
            {
                Planet = scene.Planet,
                PlanetOwnerInstanceID = _playerFactionId,
                AttackerFleet = scene.OpponentFleet,
                DefenderFleet = scene.PlayerFleet,
                AttackerOwnerInstanceID = _opponentFactionId,
                DefenderOwnerInstanceID = _playerFactionId,
                Winner = SpaceCombatResult.BattleOutcome.Defender,
                AttackerOutcome = SpaceCombatResult.SideOutcome.Withdrawn,
                DefenderOutcome = SpaceCombatResult.SideOutcome.Active,
            };
            result.AttackingUnits.AddRange(
                CombatUnitSnapshot.CaptureFleetUnits(new[] { scene.OpponentFleet })
            );
            result.DefendingUnits.AddRange(
                CombatUnitSnapshot.CaptureFleetUnits(new[] { scene.PlayerFleet })
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            Assert.AreEqual(
                "The Alliance fleet is victorious.\n\nThe Imperial fleet has withdrawn.",
                data.Result.Summary
            );
            StringAssert.DoesNotContain("blockade", data.Result.Summary);
        }

        [Test]
        public void Project_ResultSummary_PlayerWinsAtHostilePlanet_ReportsBlockade()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            scene.Planet.OwnerInstanceID = _opponentFactionId;
            SpaceCombatResult result = CreateResult(
                scene.Planet,
                scene.PlayerFleet,
                scene.OpponentFleet,
                SpaceCombatResult.BattleOutcome.Attacker,
                SpaceCombatResult.SideOutcome.Active,
                SpaceCombatResult.SideOutcome.Withdrawn
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            Assert.AreEqual(
                "The Alliance fleet is victorious.\n\nTest World is now under blockade by Alliance forces. The Imperial fleet has withdrawn.",
                data.Result.Summary
            );
        }

        [Test]
        public void Project_ResultSummary_PlayerWinsAtNeutralPlanet_ReportsBlockade()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            scene.Planet.OwnerInstanceID = null;
            SpaceCombatResult result = CreateResult(
                scene.Planet,
                scene.PlayerFleet,
                scene.OpponentFleet,
                SpaceCombatResult.BattleOutcome.Attacker,
                SpaceCombatResult.SideOutcome.Active,
                SpaceCombatResult.SideOutcome.Destroyed
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            Assert.AreEqual(
                "The Alliance fleet is victorious.\n\nTest World is now under blockade by Alliance forces. The Imperial fleet has been completely destroyed.",
                data.Result.Summary
            );
        }

        [Test]
        public void Project_BombardmentResult_ReturnsSourceSummaryAndSixCategoryLayouts()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            scene.Planet.OwnerInstanceID = _opponentFactionId;
            BombardmentResult result = new BombardmentResult
            {
                Planet = scene.Planet,
                AttackingFaction = scene.Game.GetFactionByOwnerInstanceID(_playerFactionId),
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
            };
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData summary = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.CapitalShips,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );
            BattleAlertWindowRenderData details = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.FirstForces,
                BattleResultCategory.Manufacturing,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            Assert.AreEqual("Orbital bombardment of Test World", summary.Result.Title);
            Assert.AreEqual(
                "Alliance ships have conducted an orbital strike on the Imperial system of Test World.",
                summary.Result.Summary
            );
            Assert.IsNotNull(summary.BackgroundTexture);
            CollectionAssert.AreEqual(
                BattleResultCategoryCatalog.Ordered,
                details.Result.ResultCategories.Select(category => category.Category)
            );
            CollectionAssert.AreEqual(
                new[]
                {
                    (RectInt?)new RectInt(36, 59, 49, 41),
                    new RectInt(98, 59, 49, 41),
                    new RectInt(160, 59, 49, 41),
                    new RectInt(222, 59, 49, 41),
                    new RectInt(284, 59, 49, 41),
                    new RectInt(348, 59, 49, 41),
                },
                details.Result.ResultCategories.Select(category => category.Button.Bounds)
            );
            Assert.IsTrue(details.Result.UsesPlanetaryCategoryLayout);
        }

        [Test]
        public void Project_FailedPlanetaryAssault_ReturnsSourceSummaryAndAssaultArtwork()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            scene.Planet.OwnerInstanceID = _opponentFactionId;
            PlanetaryAssaultResult result = new PlanetaryAssaultResult
            {
                Planet = scene.Planet,
                AttackingFaction = scene.Game.GetFactionByOwnerInstanceID(_playerFactionId),
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                Success = false,
            };
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Summary,
                BattleResultCategory.Troops,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            Assert.AreEqual("Assault on Test World", data.Result.Title);
            Assert.AreEqual(
                "Imperial Troops have defended Test World from an Alliance assault.",
                data.Result.Summary
            );
            Assert.IsNotNull(data.BackgroundTexture);
        }

        [TestCase(false, 277)]
        [TestCase(true, 348)]
        public void ProjectResultPreview_MissingPersonnelLayout_UsesCurrentStrip(
            bool planetary,
            int expectedX
        )
        {
            SourceRectLayout otherStrip = new SourceRectLayout
            {
                X = 200,
                Y = 62,
                Width = 40,
                Height = 30,
            };
            FactionTheme theme = new FactionTheme
            {
                StrategyWindows = new StrategyWindowsTheme
                {
                    BattleAlert = new BattleAlertWindowTheme
                    {
                        ResultPersonnelButton = new WindowButtonImageTheme
                        {
                            SourceLayout = planetary ? otherStrip : null,
                        },
                        PlanetaryResultPersonnelLayout = planetary ? null : otherStrip,
                    },
                },
            };

            BattleAlertWindowRenderData data = BattleAlertWindowProjector.ProjectResultPreview(
                theme,
                BattleResultPanel.FirstForces,
                BattleResultCategory.Personnel,
                planetary,
                true,
                null,
                _ => null,
                Array.Empty<(string, Texture2D)>()
            );

            Assert.AreEqual(
                new RectInt(expectedX, 59, 49, 41),
                data.Result.ResultCategories.Single(item =>
                    item.Category == BattleResultCategory.Personnel
                ).Button.Bounds
            );
        }

        [Test]
        public void Project_ResultPersonnel_ReturnsPersonnelColumnsCategoriesAndTable()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            Officer officer = CreateOfficer("officer", _playerFactionId, "Field Officer");
            scene.PlayerFleet.GetChildren<CapitalShip>()[0].AddChild(officer);
            SpaceCombatResult result = CreateResult(
                scene.Planet,
                scene.PlayerFleet,
                scene.OpponentFleet,
                SpaceCombatResult.BattleOutcome.Attacker,
                SpaceCombatResult.SideOutcome.Active,
                SpaceCombatResult.SideOutcome.Destroyed
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.FirstForces,
                BattleResultCategory.Personnel,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            Assert.AreEqual("Alliance Forces", data.Result.ResultForceHeader);
            Assert.AreEqual("Personnel", data.Result.ResultTableTitle);
            CollectionAssert.AreEqual(
                new[] { "Survivors", "Captured", "Killed" },
                data.Result.ResultColumnHeaders
            );
            Assert.AreEqual(4, data.Result.ResultCategories.Count);
            Assert.IsFalse(data.Result.UsesPlanetaryCategoryLayout);
            Assert.IsTrue(data.Result.UsesPersonnelColumns);
            Assert.AreEqual("Field Officer", data.Result.ResultTable.Operational[0].Text);
            Assert.AreEqual("No Casualties", data.Result.ResultTable.Destroyed[0].Text);
        }

        [Test]
        public void Project_ResultForces_WhenSecondFactionAttacks_IconsStillMatchFactionOrder()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            SpaceCombatResult result = new SpaceCombatResult
            {
                Planet = scene.Planet,
                AttackerFleet = scene.OpponentFleet,
                DefenderFleet = scene.PlayerFleet,
                AttackerOwnerInstanceID = _opponentFactionId,
                DefenderOwnerInstanceID = _playerFactionId,
                Winner = SpaceCombatResult.BattleOutcome.Attacker,
                AttackerOutcome = SpaceCombatResult.SideOutcome.Active,
                DefenderOutcome = SpaceCombatResult.SideOutcome.Destroyed,
            };
            result.AttackingUnits.AddRange(
                CombatUnitSnapshot.CaptureFleetUnits(new[] { scene.OpponentFleet })
            );
            result.DefendingUnits.AddRange(
                CombatUnitSnapshot.CaptureFleetUnits(new[] { scene.PlayerFleet })
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();
            BattleResultPresentation presentation = BattleResultPresentation.Create(result);

            BattleAlertWindowRenderData alliance = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.FirstForces,
                BattleResultCategory.CapitalShips,
                null,
                presentation,
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );
            BattleAlertWindowRenderData empire = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.SecondForces,
                BattleResultCategory.CapitalShips,
                null,
                presentation,
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            Assert.AreEqual("Alliance Forces", alliance.Result.ResultForceHeader);
            Assert.AreEqual("Player Ship", alliance.Result.ResultTable.Operational[0].Text);
            Assert.AreEqual("Imperial Forces", empire.Result.ResultForceHeader);
            Assert.AreEqual("Opponent Ship", empire.Result.ResultTable.Operational[0].Text);
        }

        [Test]
        public void Project_ResultDirect_ReturnsNavigationPromptAndButtonsWithoutTable()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            SpaceCombatResult result = CreateResult(
                scene.Planet,
                scene.PlayerFleet,
                scene.OpponentFleet,
                SpaceCombatResult.BattleOutcome.Attacker,
                SpaceCombatResult.SideOutcome.Active,
                SpaceCombatResult.SideOutcome.Destroyed
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Direct,
                BattleResultCategory.CapitalShips,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            StringAssert.Contains("go directly to", data.Result.Summary);
            Assert.AreEqual(2, data.Result.ResultDirectButtons.Count);
            Assert.IsTrue(data.Result.ResultDirectButtons.All(button => button.Interactable));
            Assert.IsNull(data.Result.ResultTable);
            Assert.IsEmpty(data.Result.ResultCategories);
        }

        [Test]
        public void Project_ResultDirect_PlayerFleetDestroyed_HidesFleetNavigation()
        {
            (
                GameRoot Game,
                UIContext Context,
                Planet Planet,
                GameFleet PlayerFleet,
                GameFleet OpponentFleet
            ) scene = CreateScene();
            SpaceCombatResult result = CreateResult(
                scene.Planet,
                scene.PlayerFleet,
                scene.OpponentFleet,
                SpaceCombatResult.BattleOutcome.Defender,
                SpaceCombatResult.SideOutcome.Destroyed,
                SpaceCombatResult.SideOutcome.Active
            );
            BattleAlertWindowProjector projector = new BattleAlertWindowProjector();

            BattleAlertWindowRenderData data = projector.Project(
                BattleAlertWindowMode.Result,
                BattleAlertPanel.Summary,
                BattleResultPanel.Direct,
                BattleResultCategory.CapitalShips,
                null,
                BattleResultPresentation.Create(result),
                _playerFactionId,
                0,
                0,
                scene.Context,
                null
            );

            StringAssert.Contains("Select the following button", data.Result.Summary);
            Assert.AreEqual(2, data.Result.ResultDirectButtons.Count);
            Assert.IsNotNull(data.Result.ResultDirectButtons[0]);
            Assert.IsNull(data.Result.ResultDirectButtons[1]);
        }

        [Test]
        public void GetBombardmentSummaryImagePath_DestroyedAttacker_SelectsLossArtwork()
        {
            BattleAlertWindowTheme theme = new BattleAlertWindowTheme
            {
                BombardmentAttackerLossesImagePath = "attacker-loss",
                BombardmentTargetLossesImagePath = "target-loss",
                BombardmentNoLossesImagePath = "no-loss",
            };
            BombardmentResult attackerDestruction = new BombardmentResult();
            attackerDestruction.AttackingUnits.Add(
                new CombatUnitSnapshot(new CapitalShip { InstanceID = "ship" }) { Destroyed = true }
            );
            BombardmentResult attackerDamage = new BombardmentResult();
            attackerDamage.AttackingUnits.Add(
                new CombatUnitSnapshot(new CapitalShip { InstanceID = "damaged-ship" })
                {
                    Damaged = true,
                }
            );
            BombardmentResult targetLoss = new BombardmentResult();
            targetLoss.DefendingUnits.Add(
                new CombatUnitSnapshot(new Building { InstanceID = "building" })
                {
                    Destroyed = true,
                }
            );

            string attackerPath = BattleAlertWindowProjector.GetBombardmentSummaryImagePath(
                theme,
                attackerDestruction
            );
            string damagedPath = BattleAlertWindowProjector.GetBombardmentSummaryImagePath(
                theme,
                attackerDamage
            );
            string targetPath = BattleAlertWindowProjector.GetBombardmentSummaryImagePath(
                theme,
                targetLoss
            );
            string noLossPath = BattleAlertWindowProjector.GetBombardmentSummaryImagePath(
                theme,
                new BombardmentResult()
            );

            Assert.AreEqual("attacker-loss", attackerPath);
            Assert.AreEqual("no-loss", damagedPath);
            Assert.AreEqual("target-loss", targetPath);
            Assert.AreEqual("no-loss", noLossPath);
        }

        [Test]
        public void GetBombardmentSummary_DefenseFireOutcomes_DescribesHullAndShieldDamage()
        {
            string damagedSummary = BattleAlertWindowProjector.GetBombardmentSummary(
                null,
                "attacker",
                "defender",
                "Test World",
                new[] { ("Assault Frigate", 100, 80) },
                25
            );
            string shieldSummary = BattleAlertWindowProjector.GetBombardmentSummary(
                null,
                "attacker",
                "defender",
                "Test World",
                defenseFireAbsorbedByShields: 25
            );

            StringAssert.Contains("Damaged: Assault Frigate (100 → 80 hull).", damagedSummary);
            StringAssert.Contains("Ship shields absorbed part", damagedSummary);
            StringAssert.EndsWith(
                "Planetary defense fire was absorbed by ship shields.",
                shieldSummary
            );
        }

        /// <summary>
        /// Detects the encounter using the campaign combat rules and returns its pending result.
        /// </summary>
        /// <param name="game">The test campaign containing both forces.</param>
        /// <returns>The pending encounter for the force panels.</returns>
        private static PendingCombatResult BeginEncounter(GameRoot game)
        {
            using GameSession session = new(game, TestGameData.Create(game.Config));
            return new SpaceCombatTickProcessor(session.GetService<SpaceCombatCommands>())
                .ProcessTick(game)
                .OfType<PendingCombatResult>()
                .Single();
        }

        /// <summary>
        /// Creates scene.
        /// </summary>
        /// <param name="includeFleets">Whether include fleets.</param>
        /// <returns>The created scene.</returns>
        private static (
            GameRoot Game,
            UIContext Context,
            Planet Planet,
            GameFleet PlayerFleet,
            GameFleet OpponentFleet
        ) CreateScene(bool includeFleets = true)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions()
                .Add(new Faction { InstanceID = _playerFactionId, DisplayName = "Alliance" });
            game.GetFactions()
                .Add(new Faction { InstanceID = _opponentFactionId, DisplayName = "Imperial" });
            game.Summary.PlayerFactionID = _playerFactionId;
            game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector { InstanceID = "sector" };
            game.AttachNode(planetSector, game.GetGalaxyMap());
            Planet planet = new Planet
            {
                InstanceID = "planet",
                DisplayName = "Test World",
                IsColonized = true,
                OwnerInstanceID = _playerFactionId,
                EnergyCapacity = 10,
            };
            game.AttachNode(planet, planetSector);

            GameFleet playerFleet = null;
            GameFleet opponentFleet = null;
            if (includeFleets)
            {
                playerFleet = CreateFleet(
                    "player-fleet",
                    _playerFactionId,
                    "Player Fleet",
                    "Player Ship"
                );
                opponentFleet = CreateFleet(
                    "opponent-fleet",
                    _opponentFactionId,
                    "Opponent Fleet",
                    "Opponent Ship"
                );
                game.AttachNode(playerFleet, planet);
                game.AttachNode(opponentFleet, planet);
            }

            UIContext context = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            return (game, context, planet, playerFleet, opponentFleet);
        }

        /// <summary>
        /// Creates fleet.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="displayName">The display name.</param>
        /// <param name="shipName">The ship name.</param>
        /// <returns>The created fleet.</returns>
        private static GameFleet CreateFleet(
            string instanceId,
            string ownerId,
            string displayName,
            string shipName
        )
        {
            CapitalShip ship = CreateCapitalShip(instanceId + "-ship", ownerId, shipName);
            return new GameFleet(ownerId, displayName, new[] { ship }.ToList())
            {
                InstanceID = instanceId,
            };
        }

        /// <summary>
        /// Creates capital ship.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="displayName">The display name.</param>
        /// <returns>The created capital ship.</returns>
        private static CapitalShip CreateCapitalShip(
            string instanceId,
            string ownerId,
            string displayName
        )
        {
            CapitalShip definition = TestContent.Data.CapitalShips.First(item =>
                item.ManufacturingFactionInstanceIDs?.Contains(ownerId) == true
            );
            return new CapitalShip
            {
                InstanceID = instanceId,
                TypeID = definition.TypeID,
                OwnerInstanceID = ownerId,
                DisplayName = displayName,
                DisplayImagePath = definition.DisplayImagePath,
                SmallDisplayImagePath = definition.SmallDisplayImagePath,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        /// <summary>
        /// Creates building.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="displayName">The display name.</param>
        /// <returns>The created building.</returns>
        private static Building CreateBuilding(
            string instanceId,
            string ownerId,
            string displayName
        )
        {
            Building definition = TestContent.Data.Buildings.First(item =>
                item.ManufacturingFactionInstanceIDs?.Contains(ownerId) == true
            );
            return new Building
            {
                InstanceID = instanceId,
                OwnerInstanceID = ownerId,
                DisplayName = displayName,
                DisplayImagePath = definition.DisplayImagePath,
                SmallDisplayImagePath = definition.SmallDisplayImagePath,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        /// <summary>
        /// Creates officer.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="displayName">The display name.</param>
        /// <returns>The created officer.</returns>
        private static Officer CreateOfficer(string instanceId, string ownerId, string displayName)
        {
            Officer definition = TestContent.Data.Officers.First(item =>
                item.OwnerInstanceID == ownerId
                || item.RecruitingFactionInstanceIDs?.Contains(ownerId) == true
            );
            return new Officer
            {
                InstanceID = instanceId,
                OwnerInstanceID = ownerId,
                DisplayName = displayName,
                DisplayImagePath = definition.DisplayImagePath,
                SmallDisplayImagePath = definition.SmallDisplayImagePath,
            };
        }

        /// <summary>
        /// Creates starfighter.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="displayName">The display name.</param>
        /// <returns>The created starfighter.</returns>
        private static Starfighter CreateStarfighter(
            string instanceId,
            string ownerId,
            string displayName
        )
        {
            Starfighter definition = TestContent.Data.Starfighters.First(item =>
                item.ManufacturingFactionInstanceIDs?.Contains(ownerId) == true
            );
            return new Starfighter
            {
                InstanceID = instanceId,
                TypeID = definition.TypeID,
                OwnerInstanceID = ownerId,
                DisplayName = displayName,
                DisplayImagePath = definition.DisplayImagePath,
                SmallDisplayImagePath = definition.SmallDisplayImagePath,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = definition.MaxSquadronSize,
                CurrentSquadronSize = definition.MaxSquadronSize,
            };
        }

        /// <summary>
        /// Creates result.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="playerFleet">The player fleet.</param>
        /// <param name="opponentFleet">The opponent fleet.</param>
        /// <param name="winner">The winner.</param>
        /// <param name="playerOutcome">The player outcome.</param>
        /// <param name="opponentOutcome">The opponent outcome.</param>
        /// <returns>The created result.</returns>
        private static SpaceCombatResult CreateResult(
            Planet planet,
            GameFleet playerFleet,
            GameFleet opponentFleet,
            SpaceCombatResult.BattleOutcome winner,
            SpaceCombatResult.SideOutcome playerOutcome,
            SpaceCombatResult.SideOutcome opponentOutcome
        )
        {
            SpaceCombatResult result = new SpaceCombatResult
            {
                Planet = planet,
                PlanetOwnerInstanceID = planet.OwnerInstanceID,
                AttackerFleet = playerFleet,
                DefenderFleet = opponentFleet,
                AttackerOwnerInstanceID = _playerFactionId,
                DefenderOwnerInstanceID = _opponentFactionId,
                Winner = winner,
                AttackerOutcome = playerOutcome,
                DefenderOutcome = opponentOutcome,
            };
            result.AttackingUnits.AddRange(
                CombatUnitSnapshot.CaptureFleetUnits(new[] { playerFleet })
            );
            result.DefendingUnits.AddRange(
                CombatUnitSnapshot.CaptureFleetUnits(new[] { opponentFleet })
            );
            return result;
        }
    }
}
