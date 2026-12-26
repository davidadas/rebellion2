using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.PlanetSector
{
    [TestFixture]
    public class PlanetSectorWindowContextMenuBuilderTests
    {
        private const string _opposingFactionId = "FNEMP1";
        private const string _playerFactionId = "FNALL1";

        [Test]
        public void Create_MissingHit_ReturnsDisabledPlanetInformationCommands()
        {
            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                null,
                null,
                _playerFactionId
            );

            Assert.AreEqual(2, commands.Count);
            Assert.AreEqual(StrategyMenuAction.Encyclopedia, commands[0].Action);
            Assert.AreEqual("Encyclopedia", commands[0].Text);
            Assert.IsFalse(commands[0].Enabled);
            Assert.AreEqual(StrategyMenuAction.Status, commands[1].Action);
            Assert.AreEqual("Status", commands[1].Text);
            Assert.IsFalse(commands[1].Enabled);
        }

        [TestCase(PlanetIcon.None, false)]
        [TestCase(PlanetIcon.Facility, false)]
        [TestCase(PlanetIcon.Defense, false)]
        [TestCase(PlanetIcon.Fleet, true)]
        public void Create_PlanetInformationHit_ReturnsEnabledPlanetInformationCommands(
            PlanetIcon icon,
            bool planetImage
        )
        {
            PlanetSectorWindowHit hit = CreateHit(icon, planetImage);

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                null,
                _playerFactionId
            );

            Assert.AreEqual(2, commands.Count);
            Assert.AreEqual(StrategyMenuAction.Encyclopedia, commands[0].Action);
            Assert.IsTrue(commands[0].Enabled);
            Assert.AreEqual(StrategyMenuAction.Status, commands[1].Action);
            Assert.IsTrue(commands[1].Enabled);
        }

        [Test]
        public void Create_MissionHitWithoutOwnedMissions_ReturnsDisabledMissionCommands()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Mission, false);

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                null,
                _playerFactionId
            );

            Assert.AreEqual(3, commands.Count);
            Assert.AreEqual(StrategyMenuAction.Encyclopedia, commands[0].Action);
            Assert.AreEqual("Encyclopedia", commands[0].Text);
            Assert.IsFalse(commands[0].Enabled);
            Assert.AreEqual(StrategyMenuAction.Status, commands[1].Action);
            Assert.AreEqual("Status", commands[1].Text);
            Assert.IsFalse(commands[1].Enabled);
            Assert.AreEqual(StrategyMenuAction.Abort, commands[2].Action);
            Assert.AreEqual("Abort", commands[2].Text);
            Assert.IsFalse(commands[2].Enabled);
        }

        [Test]
        public void Create_MissionHitWithWorkingMissions_ReturnsEnabledAbortCommand()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Mission, false);
            DiplomacyMission firstMission = CreateMission("first-mission");
            DiplomacyMission secondMission = CreateMission("second-mission");

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                new List<ISceneNode> { firstMission, secondMission },
                _playerFactionId
            );

            Assert.IsTrue(
                commands.Single(command => command.Action == StrategyMenuAction.Abort).Enabled
            );
        }

        [Test]
        public void Create_MissionHitWithWaitingMission_ReturnsDisabledAbortCommand()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Mission, false);
            DiplomacyMission workingMission = CreateMission("working-mission");
            DiplomacyMission waitingMission = CreateMission("waiting-mission");
            waitingMission.AddChild(
                new Officer
                {
                    OwnerInstanceID = _playerFactionId,
                    Movement = TestMovement.Create(transitTicks: 10),
                }
            );

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                new List<ISceneNode> { workingMission, waitingMission },
                _playerFactionId
            );

            Assert.IsFalse(
                commands.Single(command => command.Action == StrategyMenuAction.Abort).Enabled
            );
        }

        [Test]
        public void Create_MobileHeadquarters_ReturnsMoveCommands()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.None, true);
            Building headquarters = new Building
            {
                BuildingType = BuildingType.Headquarters,
                OwnerInstanceID = _playerFactionId,
            };

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                new List<ISceneNode> { headquarters },
                _playerFactionId,
                headquarters
            );

            Assert.AreEqual(4, commands.Count);
            Assert.AreEqual(StrategyMenuAction.Move, commands[0].Action);
            Assert.IsTrue(commands[0].Enabled);
            Assert.AreEqual(StrategyMenuAction.MoveConfirm, commands[1].Action);
            Assert.IsTrue(commands[1].Enabled);
        }

        [Test]
        public void Create_EmptyFleetHit_ReturnsDisabledFleetCommands()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Fleet, false);

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                null,
                _playerFactionId
            );

            Assert.AreEqual(8, commands.Count);
            Assert.AreEqual(StrategyMenuAction.Move, commands[0].Action);
            Assert.IsFalse(commands[0].Enabled);
            Assert.AreEqual(StrategyMenuAction.MoveConfirm, commands[1].Action);
            Assert.IsFalse(commands[1].Enabled);
            Assert.AreEqual(StrategyMenuAction.WaypointMove, commands[2].Action);
            Assert.IsFalse(commands[2].Enabled);
            Assert.AreEqual(StrategyMenuAction.PlanetaryBombardment, commands[3].Action);
            Assert.IsFalse(commands[3].Enabled);
            Assert.AreEqual(StrategyMenuAction.PlanetaryAssault, commands[4].Action);
            Assert.IsFalse(commands[4].Enabled);
            Assert.AreEqual(StrategyMenuAction.Encyclopedia, commands[5].Action);
            Assert.IsFalse(commands[5].Enabled);
            Assert.AreEqual(StrategyMenuAction.Status, commands[6].Action);
            Assert.IsFalse(commands[6].Enabled);
            Assert.AreEqual(StrategyMenuAction.Scrap, commands[7].Action);
            Assert.IsFalse(commands[7].Enabled);
        }

        [Test]
        public void Create_FleetWithOnlyIncomingShip_DisablesScrap()
        {
            GameFleet fleet = CreateFleetWithShip();
            fleet.GetChildren<CapitalShip>().Single().Movement = TestMovement.Create(
                transitTicks: 5
            );

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                CreateHit(PlanetIcon.Fleet, false),
                new List<ISceneNode> { fleet },
                _playerFactionId
            );

            Assert.IsFalse(
                commands.Single(command => command.Action == StrategyMenuAction.Scrap).Enabled
            );
        }

        [Test]
        public void Create_PlayerFleetHit_ReturnsEnabledFleetCommandsAndStatus()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Fleet, false);
            List<ISceneNode> fleets = new List<ISceneNode> { CreateFleetWithShip() };

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                fleets,
                _playerFactionId,
                canBombard: true,
                canDestroyPlanet: false,
                canAssault: true
            );

            Assert.IsTrue(commands[0].Enabled);
            Assert.IsTrue(commands[1].Enabled);
            Assert.IsTrue(commands[2].Enabled);
            Assert.IsTrue(commands[3].Enabled);
            Assert.IsTrue(commands[4].Enabled);
            Assert.IsFalse(commands[5].Enabled);
            Assert.IsTrue(commands[6].Enabled);
            Assert.IsTrue(commands[7].Enabled);
            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.BombardMilitaryFacilities,
                    StrategyMenuAction.BombardCivilianFacilities,
                    StrategyMenuAction.GeneralBombardment,
                    StrategyMenuAction.DestroyPlanet,
                },
                commands[3].SubmenuCommands.Select(command => command.Action)
            );
            CollectionAssert.AreEqual(
                new[] { true, true, true, false },
                commands[3].SubmenuCommands.Select(command => command.Enabled)
            );
        }

        [Test]
        public void Create_OpposingFleetHit_ReturnsDisabledCommandsAndEnabledStatus()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Fleet, false);
            List<ISceneNode> fleets = new List<ISceneNode>
            {
                new GameFleet(_opposingFactionId, "Fleet"),
            };

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                fleets,
                _playerFactionId,
                canBombard: true,
                canDestroyPlanet: true,
                canAssault: true
            );

            Assert.IsFalse(commands[0].Enabled);
            Assert.IsFalse(commands[1].Enabled);
            Assert.IsFalse(commands[2].Enabled);
            Assert.IsFalse(commands[3].Enabled);
            Assert.IsFalse(commands[4].Enabled);
            Assert.IsTrue(commands[6].Enabled);
            Assert.IsFalse(commands[7].Enabled);
        }

        [Test]
        public void Create_MultiplePlayerFleets_ReturnsCommandsWithoutSingleFleetStatus()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Fleet, false);
            List<ISceneNode> fleets = new List<ISceneNode>
            {
                CreateFleetWithShip(),
                CreateFleetWithShip(),
            };

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                fleets,
                _playerFactionId,
                canBombard: true,
                canDestroyPlanet: false,
                canAssault: true
            );

            Assert.IsTrue(commands[0].Enabled);
            Assert.IsTrue(commands[1].Enabled);
            Assert.IsTrue(commands[2].Enabled);
            Assert.IsTrue(commands[3].Enabled);
            Assert.IsTrue(commands[4].Enabled);
            Assert.IsFalse(commands[6].Enabled);
            Assert.IsTrue(commands[7].Enabled);
        }

        [Test]
        public void Create_PlayerFleetInTransitWithWaypoints_ReturnsClearWaypointsCommand()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Fleet, false);
            GameFleet fleet = new GameFleet(_playerFactionId, "Fleet")
            {
                Movement = new MovementState(),
            };
            fleet.Waypoints.Add("destination");

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                new List<ISceneNode> { fleet },
                _playerFactionId
            );

            Assert.AreEqual("Clear Waypoints", commands[2].Text);
            Assert.IsTrue(commands[2].Enabled);
        }

        [Test]
        public void Create_PlayerFleetInTransitWithoutWaypoints_ReturnsEnabledWaypointMoveCommand()
        {
            PlanetSectorWindowHit hit = CreateHit(PlanetIcon.Fleet, false);
            GameFleet fleet = new GameFleet(_playerFactionId, "Fleet")
            {
                Movement = new MovementState(),
            };

            List<StrategyMenuCommand> commands = PlanetSectorWindowContextMenuBuilder.Create(
                hit,
                new List<ISceneNode> { fleet },
                _playerFactionId
            );

            Assert.AreEqual("Waypoint Move", commands[2].Text);
            Assert.IsTrue(commands[2].Enabled);
        }

        /// <summary>
        /// Creates a fleet with one finished ship.
        /// </summary>
        /// <returns>The fleet represented by the menu.</returns>
        private static GameFleet CreateFleetWithShip()
        {
            GameFleet fleet = new GameFleet(_playerFactionId, "Fleet");
            fleet.AddChild(
                new CapitalShip
                {
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );
            return fleet;
        }

        /// <summary>
        /// Creates one working mission owned by the player.
        /// </summary>
        /// <param name="instanceId">The mission instance identifier.</param>
        /// <returns>The working mission.</returns>
        private static DiplomacyMission CreateMission(string instanceId)
        {
            DiplomacyMission mission = new DiplomacyMission
            {
                InstanceID = instanceId,
                OwnerInstanceID = _playerFactionId,
            };
            mission.Initiate(1);
            return mission;
        }

        /// <summary>
        /// Creates hit.
        /// </summary>
        /// <param name="icon">The icon.</param>
        /// <param name="planetImage">Whether planet image.</param>
        /// <returns>The created hit.</returns>
        private static PlanetSectorWindowHit CreateHit(PlanetIcon icon, bool planetImage)
        {
            GalaxyPlanetSector planetSector = new GalaxyPlanetSector();
            GalaxyMapPlanet planet = new GalaxyMapPlanet(planetSector, new Planet(), string.Empty);
            return new PlanetSectorWindowHit(planet, icon, planetImage);
        }
    }
}
