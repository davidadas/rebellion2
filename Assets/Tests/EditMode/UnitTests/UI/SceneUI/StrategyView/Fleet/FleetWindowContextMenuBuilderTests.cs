using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Fleet
{
    [TestFixture]
    public class FleetWindowContextMenuBuilderTests
    {
        [Test]
        public void Build_EmptySelection_ReturnsDisabledInformationCommands()
        {
            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                null,
                false,
                false,
                false,
                false
            );

            CollectionAssert.AreEqual(
                new[] { StrategyMenuAction.Encyclopedia, StrategyMenuAction.Status },
                commands.Select(command => command.Action)
            );
            Assert.IsTrue(commands.All(command => !command.Enabled));
        }

        [Test]
        public void Build_SingleFleet_ReturnsFleetOperationsInAuthoredOrder()
        {
            GameFleet fleet = CreateFleetWithShip();

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { fleet },
                true,
                true,
                false,
                false,
                true,
                false,
                true
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.Move,
                    StrategyMenuAction.MoveConfirm,
                    StrategyMenuAction.WaypointMove,
                    StrategyMenuAction.PlanetaryBombardment,
                    StrategyMenuAction.PlanetaryAssault,
                    StrategyMenuAction.Rename,
                    StrategyMenuAction.Encyclopedia,
                    StrategyMenuAction.Status,
                    StrategyMenuAction.Scrap,
                },
                commands.Select(command => command.Action)
            );
            CollectionAssert.AreEqual(
                new[]
                {
                    "Move",
                    "Confirmed Move",
                    "Waypoint Move",
                    "Planetary Bombardment",
                    "Planetary Assault",
                    "Rename",
                    "Encyclopedia",
                    "Status",
                    "Scrap",
                },
                commands.Select(command => command.Text)
            );
            Assert.IsTrue(commands.All(command => command.Enabled));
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
                new[]
                {
                    "Target Military Facilities",
                    "Target Civilian Facilities",
                    "General Bombardment",
                    "Destroy Planet",
                },
                commands[3].SubmenuCommands.Select(command => command.Text)
            );
            CollectionAssert.AreEqual(
                new[] { true, true, true, false },
                commands[3].SubmenuCommands.Select(command => command.Enabled)
            );
        }

        [Test]
        public void Build_MultipleFleets_OffersFleetCommandsAndDisablesSingleItemCommands()
        {
            GameFleet first = CreateFleetWithShip();
            GameFleet second = CreateFleetWithShip();

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { first, second },
                true,
                true,
                false,
                false,
                true,
                false,
                true
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.Move,
                    StrategyMenuAction.MoveConfirm,
                    StrategyMenuAction.WaypointMove,
                    StrategyMenuAction.PlanetaryBombardment,
                    StrategyMenuAction.PlanetaryAssault,
                    StrategyMenuAction.Rename,
                    StrategyMenuAction.Encyclopedia,
                    StrategyMenuAction.Status,
                    StrategyMenuAction.Scrap,
                },
                commands.Select(command => command.Action)
            );
            CollectionAssert.AreEqual(
                new[] { true, true, true, true, true, false, false, false, true },
                commands.Select(command => command.Enabled)
            );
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
        }

        [TestCase(ManufacturingStatus.Building, false)]
        [TestCase(ManufacturingStatus.Delivering, true)]
        [TestCase(ManufacturingStatus.Complete, true)]
        public void Build_FleetWithoutPresentShip_DisablesScrap(
            ManufacturingStatus status,
            bool inTransit
        )
        {
            GameFleet fleet = CreateFleetWithShip(status, inTransit);

            Assert.IsFalse(ScrapEnabled(fleet));
        }

        [Test]
        public void Build_FleetWithPresentAndIncomingShips_EnablesScrap()
        {
            GameFleet fleet = CreateFleetWithShip(ManufacturingStatus.Complete, true);
            fleet.AddChild(new CapitalShip { ManufacturingStatus = ManufacturingStatus.Complete });

            Assert.IsTrue(ScrapEnabled(fleet));
        }

        [Test]
        public void Build_OneSelectedFleetHasNoPresentShip_DisablesScrapForSelection()
        {
            GameFleet ready = CreateFleetWithShip();
            GameFleet incoming = CreateFleetWithShip(ManufacturingStatus.Complete, true);

            Assert.IsFalse(ScrapEnabled(ready, incoming));
        }

        [Test]
        public void Build_FleetWithWaypoints_ReturnsEnabledClearWaypointsCommand()
        {
            GameFleet fleet = new GameFleet();
            fleet.Waypoints.Add("destination");

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { fleet },
                true,
                false,
                false,
                false
            );

            StrategyMenuCommand command = commands.Single(candidate =>
                candidate.Action == StrategyMenuAction.WaypointMove
            );
            Assert.AreEqual("Clear Waypoints", command.Text);
            Assert.IsTrue(command.Enabled);
        }

        [Test]
        public void Build_MovingFleetWithoutWaypoints_ReturnsEnabledWaypointMoveCommand()
        {
            GameFleet fleet = new GameFleet { Movement = new MovementState() };

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { fleet },
                true,
                false,
                false,
                false
            );

            StrategyMenuCommand command = commands.Single(candidate =>
                candidate.Action == StrategyMenuAction.WaypointMove
            );
            Assert.AreEqual("Waypoint Move", command.Text);
            Assert.IsTrue(command.Enabled);
        }

        [Test]
        public void Build_SingleCapitalShip_ReturnsCreateFleetAndRenameCommands()
        {
            CapitalShip ship = new CapitalShip
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { ship },
                true,
                true,
                false,
                false
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.Move,
                    StrategyMenuAction.MoveConfirm,
                    StrategyMenuAction.WaypointMove,
                    StrategyMenuAction.CreateFleet,
                    StrategyMenuAction.Rename,
                    StrategyMenuAction.Encyclopedia,
                    StrategyMenuAction.Status,
                    StrategyMenuAction.Scrap,
                },
                commands.Select(command => command.Action)
            );
            Assert.IsTrue(commands.All(command => command.Enabled));
        }

        [Test]
        public void Build_CapitalShipUnderConstruction_AllowsDeliveryReassignment()
        {
            CapitalShip ship = new CapitalShip
            {
                ManufacturingStatus = ManufacturingStatus.Building,
            };

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { ship },
                true,
                true,
                false,
                false
            );

            Assert.IsTrue(commands[0].Enabled);
            Assert.IsTrue(commands[1].Enabled);
            Assert.IsTrue(commands[2].Enabled);
            Assert.IsTrue(commands[3].Enabled);
            Assert.AreEqual(StrategyMenuAction.Stop, commands.Last().Action);
            Assert.AreEqual("Stop", commands.Last().Text);
            Assert.IsTrue(commands.Last().Enabled);
        }

        [Test]
        public void Build_CapitalShipWithoutMoveEligibility_DisablesMovementCommands()
        {
            CapitalShip ship = new CapitalShip
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { ship },
                true,
                false,
                false,
                false
            );

            Assert.IsFalse(commands[0].Enabled);
            Assert.IsFalse(commands[1].Enabled);
            Assert.IsFalse(commands[2].Enabled);
            Assert.IsFalse(commands[3].Enabled);
            Assert.IsFalse(commands.Last().Enabled);
        }

        [Test]
        public void Build_CompletedTransportedUnit_UsesMoveEligibilityForScrap()
        {
            Starfighter starfighter = new Starfighter
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { starfighter },
                true,
                false,
                false,
                false
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.Move,
                    StrategyMenuAction.MoveConfirm,
                    StrategyMenuAction.Encyclopedia,
                    StrategyMenuAction.Status,
                    StrategyMenuAction.Scrap,
                },
                commands.Select(command => command.Action)
            );
            CollectionAssert.AreEqual(
                new[] { false, false, true, true, false },
                commands.Select(command => command.Enabled)
            );
        }

        [Test]
        public void Build_PresentAndUnfinishedUnits_DisablesScrapForSelection()
        {
            Starfighter ready = new Starfighter
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter building = new Starfighter
            {
                ManufacturingStatus = ManufacturingStatus.Building,
            };

            Assert.IsFalse(ScrapEnabled(ready, building));
        }

        [Test]
        public void Build_TransportedUnitUnderConstruction_UsesControlEligibilityForStop()
        {
            Regiment regiment = new Regiment { ManufacturingStatus = ManufacturingStatus.Building };

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { regiment },
                true,
                false,
                false,
                false
            );

            Assert.AreEqual(StrategyMenuAction.Stop, commands.Last().Action);
            Assert.IsTrue(commands.Last().Enabled);
        }

        [Test]
        public void Build_OfficerSelection_ReturnsPersonnelOperations()
        {
            Officer officer = new Officer
            {
                AllowedRanks = new[]
                {
                    OfficerRank.Commander,
                    OfficerRank.Admiral,
                    OfficerRank.General,
                },
            };
            Planet planet = new Planet();
            GameFleet fleet = new GameFleet();
            fleet.SetParent(planet);
            officer.SetParent(fleet);

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { officer },
                true,
                true,
                true,
                true
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.Move,
                    StrategyMenuAction.MoveConfirm,
                    StrategyMenuAction.CreateMission,
                    StrategyMenuAction.Command,
                    StrategyMenuAction.Encyclopedia,
                    StrategyMenuAction.Status,
                    StrategyMenuAction.Retire,
                },
                commands.Select(command => command.Action)
            );
            Assert.AreEqual("Retire ", commands.Last().Text);
            Assert.IsTrue(commands.All(command => command.Enabled));
            StrategyMenuCommand commandMenu = commands.Single(command =>
                command.Action == StrategyMenuAction.Command
            );
            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.CommandNone,
                    StrategyMenuAction.CommandAdmiral,
                    StrategyMenuAction.CommandGeneral,
                    StrategyMenuAction.CommandCommander,
                },
                commandMenu.SubmenuCommands.Select(command => command.Action)
            );
            CollectionAssert.AreEqual(
                new[] { "None", "Admiral", "General", "Commander" },
                commandMenu.SubmenuCommands.Select(command => command.Text)
            );
            CollectionAssert.AreEqual(
                new[] { true, true, true, true },
                commandMenu.SubmenuCommands.Select(command => command.Enabled)
            );
            Assert.AreEqual(
                StrategyContextMenuIconKeys.CheckMark,
                commandMenu.SubmenuCommands[0].IconKey
            );
        }

        [Test]
        public void Build_OfficerAtPlanet_DisablesFleetOnlyAdmiralPost()
        {
            Officer officer = new Officer
            {
                AllowedRanks = new[]
                {
                    OfficerRank.Commander,
                    OfficerRank.Admiral,
                    OfficerRank.General,
                },
            };
            officer.SetParent(new Planet());

            StrategyMenuCommand commandMenu = FleetWindowContextMenuBuilder
                .Build(new ISceneNode[] { officer }, true, true, true, true)
                .Single(command => command.Action == StrategyMenuAction.Command);

            CollectionAssert.AreEqual(
                new[] { true, false, true, true },
                commandMenu.SubmenuCommands.Select(command => command.Enabled)
            );
        }

        [Test]
        public void Build_OfficerWithLimitedRanks_DisablesUnavailableCommandChoices()
        {
            Officer officer = new Officer
            {
                AllowedRanks = new[] { OfficerRank.General },
                CurrentRank = OfficerRank.General,
            };
            officer.SetParent(new Planet());

            StrategyMenuCommand commandMenu = FleetWindowContextMenuBuilder
                .Build(new ISceneNode[] { officer }, true, true, true, true)
                .Single(command => command.Action == StrategyMenuAction.Command);

            CollectionAssert.AreEqual(
                new[] { true, false, true, false },
                commandMenu.SubmenuCommands.Select(command => command.Enabled)
            );
            Assert.AreEqual(
                StrategyContextMenuIconKeys.CheckMark,
                commandMenu.SubmenuCommands[2].IconKey
            );
        }

        [Test]
        public void Build_OfficerWithoutPossibleRank_DisablesCommandMenu()
        {
            Officer officer = new Officer();
            officer.SetParent(new Planet());

            StrategyMenuCommand commandMenu = FleetWindowContextMenuBuilder
                .Build(new ISceneNode[] { officer }, true, true, true, true)
                .Single(command => command.Action == StrategyMenuAction.Command);

            Assert.IsFalse(commandMenu.Enabled);
            Assert.IsTrue(commandMenu.SubmenuCommands.All(command => !command.Enabled));
            Assert.AreEqual(
                StrategyContextMenuIconKeys.CheckMark,
                commandMenu.SubmenuCommands[0].IconKey
            );
        }

        [Test]
        public void Build_SpecialForcesSelection_ReturnsPersonnelOperations()
        {
            SpecialForces specialForces = new SpecialForces();

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { specialForces },
                true,
                true,
                false,
                false
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    StrategyMenuAction.Move,
                    StrategyMenuAction.MoveConfirm,
                    StrategyMenuAction.CreateMission,
                    StrategyMenuAction.Encyclopedia,
                    StrategyMenuAction.Status,
                    StrategyMenuAction.Retire,
                },
                commands.Select(command => command.Action)
            );
            CollectionAssert.AreEqual(
                new[] { true, true, false, true, true, false },
                commands.Select(command => command.Enabled)
            );
        }

        [Test]
        public void Build_UnsupportedSelection_ReturnsDisabledInformationCommands()
        {
            Building building = new Building();

            List<StrategyMenuCommand> commands = FleetWindowContextMenuBuilder.Build(
                new ISceneNode[] { building },
                true,
                true,
                true,
                true
            );

            Assert.AreEqual(2, commands.Count);
            Assert.IsTrue(commands.All(command => !command.Enabled));
        }

        /// <summary>
        /// Creates a fleet with one ship at the specified stage of production or travel.
        /// </summary>
        /// <param name="status">The ship's manufacturing status.</param>
        /// <param name="inTransit">Whether the ship is traveling to the fleet.</param>
        /// <returns>The stationary fleet.</returns>
        private static GameFleet CreateFleetWithShip(
            ManufacturingStatus status = ManufacturingStatus.Complete,
            bool inTransit = false
        )
        {
            GameFleet fleet = new GameFleet();
            fleet.AddChild(
                new CapitalShip
                {
                    ManufacturingStatus = status,
                    Movement = inTransit ? TestMovement.Create(transitTicks: 5) : null,
                }
            );
            return fleet;
        }

        /// <summary>
        /// Checks the Scrap command for a selection that passes the movement and control checks.
        /// </summary>
        /// <param name="items">The selected fleets or units.</param>
        /// <returns>True when Scrap is enabled.</returns>
        private static bool ScrapEnabled(params ISceneNode[] items) =>
            FleetWindowContextMenuBuilder
                .Build(items, true, true, false, false)
                .Single(command => command.Action == StrategyMenuAction.Scrap)
                .Enabled;
    }
}
