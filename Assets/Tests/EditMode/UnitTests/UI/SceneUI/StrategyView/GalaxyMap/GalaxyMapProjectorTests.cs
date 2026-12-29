using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using UnityEngine;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;
using Point = global::System.Drawing.Point;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.GalaxyMap
{
    [TestFixture]
    public class GalaxyMapProjectorTests
    {
        private const string _opposingFactionId = "FNEMP1";
        private const string _playerFactionId = "FNALL1";

        private GameRoot _game;
        private GalaxyMapProjector _projector;
        private UIContext _uiContext;
        private StrategyPresentationFixture _presentation;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _game
                .GetFactions()
                .Add(new Faction { InstanceID = _playerFactionId, DisplayName = "Alliance" });
            _game
                .GetFactions()
                .Add(new Faction { InstanceID = _opposingFactionId, DisplayName = "Empire" });
            _game.Summary.PlayerFactionID = _playerFactionId;
            _game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            _presentation = new StrategyPresentationFixture();
            _uiContext = _presentation.CreateContext(_game);
            _projector = new GalaxyMapProjector(() => _uiContext);
        }

        /// <summary>
        /// Disposes the fixture's map textures.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _presentation?.Dispose();
        }

        [Test]
        public void Constructor_NullContextProvider_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new GalaxyMapProjector(null));
        }

        [Test]
        public void RebuildSnapshot_EspionageContact_FollowsReportedJourneyUntilEta()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet destination = CreatePlanet("destination", _opposingFactionId, 80, 48);
            _game.AttachNode(sector, _game.GetGalaxyMap());
            _game.AttachNode(destination, sector);
            Regiment regiment = new()
            {
                InstanceID = "regiment",
                OwnerInstanceID = _opposingFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(
                    transitTicks: 8,
                    ticksElapsed: 2,
                    currentPosition: new Point(20, 12),
                    destinationPlanetInstanceID: destination.InstanceID
                ),
            };
            _game.AttachNode(regiment, destination);
            GalaxyMapController map = new(() => _uiContext);
            FogOfWarQueries queries = new(_game);
            Faction player = _game.GetPlayerFaction();
            map.RebuildSnapshot(player, queries, 20);
            Assert.IsEmpty(map.Transits);

            new FogOfWarRecorder().RecordEspionageSnapshot(player, destination, sector, 20);
            map.RebuildSnapshot(player, queries, 20);
            Assert.AreEqual(new Vector2Int(20, 12), map.Transits.Single().Position);
            regiment.Movement = null;
            map.RebuildSnapshot(player, queries, 22);
            MapTransitRenderData contact = map.Transits.Single();
            Assert.AreEqual(new Vector2Int(40, 24), contact.Position);
            Assert.AreEqual(new Vector2Int(80, 48), contact.Destination);
            Assert.AreEqual(_uiContext.ResolveFactionColor(_opposingFactionId), contact.Color);
            Assert.IsNotNull(contact.Icon);
            map.RebuildSnapshot(player, queries, 25);
            Assert.AreEqual(new Vector2Int(70, 42), map.Transits.Single().Position);
            map.RebuildSnapshot(player, queries, 26);
            Assert.IsEmpty(map.Transits);
            Assert.IsNull(regiment.Movement);
        }

        [Test]
        public void ProjectTransits_RedirectedReport_TurnsAtKnownEndpointWithoutMutatingReport()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet destination = CreatePlanet("destination", _opposingFactionId, 40, 60);
            MovementState report = TestMovement.Create(
                transitTicks: 4,
                destinationPlanetInstanceID: "turn",
                isObservation: true,
                observedAtTick: 10
            );
            report.Redirect(
                new MovementLeg(6, new Point(40, 0), destination.InstanceID),
                "turn",
                null
            );
            destination.AddChild(
                new Regiment
                {
                    InstanceID = "traveller",
                    OwnerInstanceID = _opposingFactionId,
                    Movement = report,
                }
            );
            Dictionary<string, GalaxyMapPlanet> planets = new()
            {
                [destination.InstanceID] = new GalaxyMapPlanet(sector, destination, null),
            };
            MapTransitRenderData before = _projector
                .ProjectTransits(planets, _playerFactionId, 12)
                .Single();
            Assert.AreEqual(new Vector2Int(20, 0), before.Position);
            Assert.AreEqual(new Vector2Int(40, 0), before.Via);
            MapTransitRenderData after = _projector
                .ProjectTransits(planets, _playerFactionId, 17)
                .Single();
            Assert.AreEqual(new Vector2Int(40, 30), after.Position);
            Assert.IsNull(after.Via);
            Assert.IsEmpty(_projector.ProjectTransits(planets, _playerFactionId, 20));
            Assert.IsNotNull(report.NextLeg);
            Assert.AreEqual(0, report.TicksElapsed);
        }

        [Test]
        public void ProjectTransits_EnemyMovement_RequiresObservationAndDoesNotAgeUndatedReports()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet destination = CreatePlanet("destination", _opposingFactionId, 40, 60);
            MovementState movement = TestMovement.Create(
                transitTicks: 4,
                currentPosition: new Point(10, 15),
                destinationPlanetInstanceID: destination.InstanceID
            );
            destination.AddChild(
                new Starfighter
                {
                    InstanceID = "fighter",
                    OwnerInstanceID = _opposingFactionId,
                    Movement = movement,
                }
            );
            Dictionary<string, GalaxyMapPlanet> planets = new()
            {
                [destination.InstanceID] = new GalaxyMapPlanet(sector, destination, null),
            };
            Assert.IsEmpty(_projector.ProjectTransits(planets, _playerFactionId, 500));
            movement.MarkObserved();
            MapTransitRenderData contact = _projector
                .ProjectTransits(planets, _playerFactionId, 500)
                .Single();
            Assert.AreEqual(new Vector2Int(10, 15), contact.Position);
            Assert.IsNotNull(contact.Icon);
            Assert.AreEqual(_opposingFactionId, contact.OwnerInstanceID);
        }

        [Test]
        public void RebuildSnapshot_OwnFleetAndCargo_UsesCarrierPositionAndUnitArtwork()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet destination = CreatePlanet("destination", _playerFactionId, 100, 60);
            destination.IsColonized = true;
            destination.EnergyCapacity = 5;
            _game.AttachNode(sector, _game.GetGalaxyMap());
            _game.AttachNode(destination, sector);
            GameFleet fleet = new(_playerFactionId, "Fleet")
            {
                Movement = TestMovement.Create(
                    transitTicks: 10,
                    currentPosition: new Point(17, 12),
                    destinationPlanetInstanceID: destination.InstanceID
                ),
            };
            _game.AttachNode(fleet, destination);
            CapitalShip ship = new()
            {
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                StarfighterCapacity = 1,
            };
            _game.AttachNode(ship, fleet);
            _game.AttachNode(
                new Officer { OwnerInstanceID = _playerFactionId, InstanceID = "officer" },
                ship
            );
            _game.AttachNode(
                new Starfighter
                {
                    OwnerInstanceID = _playerFactionId,
                    InstanceID = "embarked-fighter",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                ship
            );
            _game.AttachNode(
                new Starfighter
                {
                    OwnerInstanceID = _playerFactionId,
                    InstanceID = "independent-fighter",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    Movement = TestMovement.Create(
                        transitTicks: 3,
                        currentPosition: new Point(50, 12),
                        destinationPlanetInstanceID: destination.InstanceID
                    ),
                },
                destination
            );
            _game.AttachNode(
                new Building
                {
                    OwnerInstanceID = _playerFactionId,
                    BuildingType = BuildingType.Mine,
                    ManufacturingStatus = ManufacturingStatus.Delivering,
                    Movement = TestMovement.Create(
                        transitTicks: 3,
                        currentPosition: new Point(70, 12),
                        destinationPlanetInstanceID: destination.InstanceID
                    ),
                },
                destination
            );
            GalaxyMapController map = new(() => _uiContext);
            map.RebuildSnapshot(_game.GetPlayerFaction(), new FogOfWarQueries(_game), 120);

            Assert.AreEqual(6, map.Transits.Count);
            CollectionAssert.AreEquivalent(
                new[]
                {
                    MapTransitType.Fleet,
                    MapTransitType.Fleet,
                    MapTransitType.Fleet,
                    MapTransitType.Starfighter,
                    MapTransitType.Officer,
                    MapTransitType.Building,
                },
                map.Transits.Select(transit => transit.Type)
            );
            Assert.AreEqual(4, map.Transits.Count(t => t.Position == new Vector2Int(17, 12)));
            Assert.AreEqual(3, map.Transits.Select(t => t.Icon).Distinct().Count());
            Assert.IsTrue(
                map.Transits.All(t => t.Color == _uiContext.ResolveFactionColor(_playerFactionId))
            );
            Assert.AreEqual(0, fleet.Movement.TicksElapsed);

            map.Initialize(new TransitTestActions());
            map.ToggleTransitType(MapTransitType.Fleet);
            CollectionAssert.AreEquivalent(
                new[]
                {
                    MapTransitType.Starfighter,
                    MapTransitType.Officer,
                    MapTransitType.Building,
                },
                map.Transits.Select(t => t.Type)
            );
            map.ToggleTransitType(MapTransitType.Fleet);
            map.ToggleTransitType(MapTransitType.Starfighter);
            Assert.AreEqual(5, map.Transits.Count);
            Assert.AreEqual(3, map.Transits.Count(t => t.Type == MapTransitType.Fleet));
            map.ToggleTransitType(MapTransitType.Fleet);
            CollectionAssert.AreEquivalent(
                new[] { MapTransitType.Officer, MapTransitType.Building },
                map.Transits.Select(t => t.Type)
            );
            map.ToggleTransitType(MapTransitType.Fleet);
            map.ToggleTransitType(MapTransitType.Starfighter);
            map.ToggleTransitType(MapTransitType.Officer);
            Assert.AreEqual(5, map.Transits.Count);
            Assert.IsFalse(map.Transits.Any(t => t.Type == MapTransitType.Officer));
            map.RebuildSnapshot(_game.GetPlayerFaction(), new FogOfWarQueries(_game), 120);
            Assert.AreEqual(5, map.Transits.Count);
            map.ToggleTransitType(MapTransitType.Officer);
            Assert.AreEqual(6, map.Transits.Count);
        }

        [Test]
        public void ProjectTransits_CarriedAndIndependentFighters_FollowsCarrierAndKeepsIndependentVisible()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet destination = CreatePlanet("destination", _playerFactionId, 100, 60);
            GameFleet fleet = new(_playerFactionId, "Fleet")
            {
                InstanceID = "fleet",
                Movement = TestMovement.Create(
                    transitTicks: 10,
                    currentPosition: new Point(17, 12),
                    destinationPlanetInstanceID: destination.InstanceID
                ),
            };
            CapitalShip carriedShip = new()
            {
                InstanceID = "carried-ship",
                OwnerInstanceID = _playerFactionId,
                StarfighterCapacity = 2,
            };
            CapitalShip incomingShip = new()
            {
                InstanceID = "incoming-ship",
                OwnerInstanceID = _playerFactionId,
                StarfighterCapacity = 1,
                Movement = TestMovement.Create(
                    transitTicks: 10,
                    currentPosition: new Point(37, 12),
                    destinationPlanetInstanceID: destination.InstanceID
                ),
            };
            Starfighter incomingFighter = new()
            {
                InstanceID = "incoming-fighter",
                OwnerInstanceID = _playerFactionId,
                Movement = TestMovement.Create(
                    transitTicks: 10,
                    currentPosition: new Point(57, 12),
                    destinationPlanetInstanceID: destination.InstanceID
                ),
            };
            void Attach(ISceneNode child, ISceneNode parent)
            {
                parent.AddChild(child);
                child.SetParent(parent);
            }
            Attach(fleet, destination);
            Attach(carriedShip, fleet);
            Attach(incomingShip, fleet);
            Attach(
                new Starfighter
                {
                    InstanceID = "carried-fighter",
                    OwnerInstanceID = _playerFactionId,
                },
                carriedShip
            );
            Attach(
                new Starfighter { InstanceID = "ship-fighter", OwnerInstanceID = _playerFactionId },
                incomingShip
            );
            Attach(incomingFighter, carriedShip);
            Dictionary<string, GalaxyMapPlanet> planets = new()
            {
                [destination.InstanceID] = new GalaxyMapPlanet(sector, destination, null),
            };

            IReadOnlyList<MapTransitRenderData> transits = _projector.ProjectTransits(
                planets,
                _playerFactionId,
                0
            );
            CollectionAssert.AreEquivalent(
                new[] { MapTransitType.Fleet, MapTransitType.Fleet, MapTransitType.Fleet },
                transits.Where(t => t.Position == new Vector2Int(17, 12)).Select(t => t.Type)
            );
            CollectionAssert.AreEquivalent(
                new[] { MapTransitType.Fleet, MapTransitType.Fleet },
                transits.Where(t => t.Position == new Vector2Int(37, 12)).Select(t => t.Type)
            );
            Assert.AreEqual(
                MapTransitType.Starfighter,
                transits.Single(t => t.Position == new Vector2Int(57, 12)).Type
            );
            Assert.AreEqual(6, transits.Count);
        }

        [Test]
        public void ProjectTransits_EnemyCarrierAndFighters_RequireObservedMovement()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet destination = CreatePlanet("destination", _opposingFactionId, 100, 60);
            GameFleet fleet = new(_opposingFactionId, "Fleet")
            {
                InstanceID = "enemy-fleet",
                Movement = TestMovement.Create(
                    transitTicks: 10,
                    currentPosition: new Point(17, 12),
                    destinationPlanetInstanceID: destination.InstanceID
                ),
            };
            CapitalShip ship = new()
            {
                InstanceID = "enemy-ship",
                OwnerInstanceID = _opposingFactionId,
                StarfighterCapacity = 1,
            };
            Starfighter fighter = new()
            {
                InstanceID = "enemy-fighter",
                OwnerInstanceID = _opposingFactionId,
            };
            _game.AttachNode(fleet, destination);
            _game.AttachNode(ship, fleet);
            _game.AttachNode(fighter, ship);
            Dictionary<string, GalaxyMapPlanet> planets = new()
            {
                [destination.InstanceID] = new GalaxyMapPlanet(sector, destination, null),
            };

            Assert.IsEmpty(_projector.ProjectTransits(planets, _playerFactionId, 0));
            fleet.Movement.MarkObserved();
            IReadOnlyList<MapTransitRenderData> transits = _projector.ProjectTransits(
                planets,
                _playerFactionId,
                0
            );
            Assert.AreEqual(3, transits.Count);
            Assert.IsTrue(transits.All(t => t.Type == MapTransitType.Fleet));
            Assert.IsTrue(transits.All(t => t.Position == new Vector2Int(17, 12)));
        }

        [Test]
        public void ProjectTransits_SevenMovableKinds_UsesFleetTypeForCapitalShips()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet destination = CreatePlanet("destination", _playerFactionId, 100, 60);
            destination.IsColonized = true;
            destination.EnergyCapacity = 5;
            IMovable[] units =
            {
                new GameFleet(_playerFactionId, "Fleet") { InstanceID = "fleet" },
                new CapitalShip { OwnerInstanceID = _playerFactionId, InstanceID = "ship" },
                new Starfighter { OwnerInstanceID = _playerFactionId, InstanceID = "fighter" },
                new Officer { OwnerInstanceID = _playerFactionId, InstanceID = "officer" },
                new SpecialForces { OwnerInstanceID = _playerFactionId, InstanceID = "special" },
                new Regiment { OwnerInstanceID = _playerFactionId, InstanceID = "regiment" },
                new Building { OwnerInstanceID = _playerFactionId, InstanceID = "building" },
            };
            foreach (IMovable unit in units)
            {
                unit.Movement = TestMovement.Create(
                    transitTicks: 10,
                    destinationPlanetInstanceID: destination.InstanceID
                );
                if (unit is CapitalShip)
                    ((GameFleet)units[0]).AddChild(unit);
                else
                    destination.AddChild(unit);
            }
            Dictionary<string, GalaxyMapPlanet> planets = new()
            {
                [destination.InstanceID] = new GalaxyMapPlanet(sector, destination, null),
            };
            CollectionAssert.AreEquivalent(
                new[]
                {
                    MapTransitType.Fleet,
                    MapTransitType.Fleet,
                    MapTransitType.Starfighter,
                    MapTransitType.Officer,
                    MapTransitType.SpecialForces,
                    MapTransitType.Regiment,
                    MapTransitType.Building,
                },
                _projector.ProjectTransits(planets, _playerFactionId, 0).Select(t => t.Type)
            );
        }

        [Test]
        public void ProjectWaypointRoutes_PlayerAndOpposingRoutes_ReturnsOnlyPlayerRoute()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet origin = CreatePlanet("origin", _playerFactionId, 10, 20);
            Planet destination = CreatePlanet("destination", _playerFactionId, 40, 50);
            _game.AttachNode(sector, _game.GetGalaxyMap());
            _game.AttachNode(origin, sector);
            _game.AttachNode(destination, sector);
            GameFleet playerFleet = new GameFleet(_playerFactionId, "Player Fleet")
            {
                Movement = TestMovement.Create(originPosition: new Point(12, 14)),
            };
            playerFleet.Waypoints.Add(destination.InstanceID);
            _game.AttachNode(playerFleet, origin);
            GameFleet opposingFleet = new GameFleet(_opposingFactionId, "Opposing Fleet");
            opposingFleet.Waypoints.Add(destination.InstanceID);
            _game.AttachNode(opposingFleet, origin);

            List<GalaxyMapWaypointRouteRenderData> routes = _projector.ProjectWaypointRoutes(
                GetVisibleSectors(),
                _playerFactionId,
                selectedFleetInstanceIds: new[] { playerFleet.InstanceID, opposingFleet.InstanceID }
            );

            Assert.AreEqual(1, routes.Count);
            Assert.AreEqual(playerFleet.InstanceID, routes[0].FleetInstanceId);
            Assert.AreEqual(new Vector2Int(20, 22), routes[0].Origin);
            Assert.AreEqual(1, routes[0].Waypoints.Count);
            Assert.AreEqual(1, routes[0].Waypoints[0].Order);
            Assert.AreEqual(new Vector2Int(48, 58), routes[0].Waypoints[0].Position);
        }

        [Test]
        public void ProjectWaypointRoutes_UnselectedRoute_ReturnsRouteOnlyWhenAllRoutesEnabled()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet origin = CreatePlanet("origin", _playerFactionId, 10, 20);
            Planet destination = CreatePlanet("destination", _playerFactionId, 40, 50);
            _game.AttachNode(sector, _game.GetGalaxyMap());
            _game.AttachNode(origin, sector);
            _game.AttachNode(destination, sector);
            GameFleet fleet = new GameFleet(_playerFactionId, "Player Fleet");
            fleet.Waypoints.Add(destination.InstanceID);
            _game.AttachNode(fleet, origin);

            List<GalaxyMapWaypointRouteRenderData> defaultRoutes = _projector.ProjectWaypointRoutes(
                GetVisibleSectors(),
                _playerFactionId
            );
            List<GalaxyMapWaypointRouteRenderData> allRoutes = _projector.ProjectWaypointRoutes(
                GetVisibleSectors(),
                _playerFactionId,
                showAllRoutes: true
            );

            Assert.IsEmpty(defaultRoutes);
            Assert.AreEqual(1, allRoutes.Count);
            Assert.AreEqual(fleet.InstanceID, allRoutes[0].FleetInstanceId);
        }

        [Test]
        public void ProjectWaypointRoutes_UncommittedPlan_ReturnsPreviewWithoutMutatingFleet()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet origin = CreatePlanet("origin", _playerFactionId, 10, 20);
            Planet destination = CreatePlanet("destination", _playerFactionId, 40, 50);
            _game.AttachNode(sector, _game.GetGalaxyMap());
            _game.AttachNode(origin, sector);
            _game.AttachNode(destination, sector);
            GameFleet fleet = new GameFleet(_playerFactionId, "Player Fleet");
            _game.AttachNode(fleet, origin);
            StrategyWindowTargetingSource plan = new StrategyWindowTargetingSource(
                null,
                StrategyMenuAction.WaypointMove,
                0,
                0,
                new[] { fleet }
            );
            plan.TryAppendWaypoint(destination.InstanceID);

            List<GalaxyMapWaypointRouteRenderData> routes = _projector.ProjectWaypointRoutes(
                GetVisibleSectors(),
                _playerFactionId,
                plan
            );

            Assert.AreEqual(1, routes.Count);
            Assert.AreEqual(new Vector2Int(18, 28), routes[0].Origin);
            Assert.AreEqual(new Vector2Int(48, 58), routes[0].Waypoints[0].Position);
            Assert.IsEmpty(fleet.Waypoints);
            Assert.IsNull(fleet.Movement);
        }

        [Test]
        public void ProjectWaypointRoutes_CapitalShipPlan_ReturnsSourceFleetPreview()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet origin = CreatePlanet("origin", _playerFactionId, 10, 20);
            Planet destination = CreatePlanet("destination", _playerFactionId, 40, 50);
            _game.AttachNode(sector, _game.GetGalaxyMap());
            _game.AttachNode(origin, sector);
            _game.AttachNode(destination, sector);
            GameFleet fleet = new GameFleet(_playerFactionId, "Player Fleet");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "capital-ship",
                OwnerInstanceID = _playerFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(fleet, origin);
            _game.AttachNode(ship, fleet);
            StrategyWindowTargetingSource plan = new StrategyWindowTargetingSource(
                null,
                StrategyMenuAction.WaypointMove,
                0,
                0,
                new ISceneNode[] { ship }
            );
            plan.TryAppendWaypoint(destination.InstanceID);

            List<GalaxyMapWaypointRouteRenderData> routes = _projector.ProjectWaypointRoutes(
                GetVisibleSectors(),
                _playerFactionId,
                plan
            );

            Assert.AreEqual(1, routes.Count);
            Assert.AreEqual(fleet.InstanceID, routes[0].FleetInstanceId);
            Assert.AreEqual(new Vector2Int(18, 28), routes[0].Origin);
            Assert.AreEqual(new Vector2Int(48, 58), routes[0].Waypoints[0].Position);
            Assert.AreSame(fleet, ship.GetParent());
            Assert.IsEmpty(fleet.Waypoints);
        }

        [Test]
        public void ProjectWaypointRoutes_HiddenDestination_DoesNotRevealRoute()
        {
            GalaxyPlanetSector sector = CreateSector("sector", "Sector", 0, 0);
            Planet origin = CreatePlanet("origin", _playerFactionId, 10, 20);
            Planet hiddenDestination = CreatePlanet(
                "hidden-destination",
                _opposingFactionId,
                40,
                50
            );
            _game.AttachNode(sector, _game.GetGalaxyMap());
            _game.AttachNode(origin, sector);
            _game.AttachNode(hiddenDestination, sector);
            GameFleet fleet = new GameFleet(_playerFactionId, "Player Fleet");
            fleet.Waypoints.Add(hiddenDestination.InstanceID);
            _game.AttachNode(fleet, origin);
            IReadOnlyList<GalaxyMapSector> visibleSectors = new[] { CreateSector(sector, origin) };

            List<GalaxyMapWaypointRouteRenderData> routes = _projector.ProjectWaypointRoutes(
                visibleSectors,
                _playerFactionId,
                selectedFleetInstanceIds: new[] { fleet.InstanceID }
            );

            Assert.IsEmpty(routes);
        }

        [Test]
        public void Project_UnavailableContext_ThrowsInvalidOperationException()
        {
            GalaxyMapProjector projector = new GalaxyMapProjector(() => null);

            Assert.Throws<InvalidOperationException>(() =>
                projector.Project(
                    null,
                    _playerFactionId,
                    GalacticInformationFilterMode.DisplayOff,
                    null
                )
            );
        }

        [Test]
        public void Project_NoSectors_ReturnsConfiguredBackgroundWithoutClusters()
        {
            FactionTheme theme = _uiContext.GetPlayerFactionTheme();

            GalaxyMapRenderData data = _projector.Project(
                null,
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null
            );

            Assert.AreSame(
                _uiContext.GetTexture(theme.GalaxyBackground.ImagePath),
                data.BackgroundTexture
            );
            Assert.AreEqual(theme.GalaxyBackground.SourcePosition.X, data.BackgroundBounds.Value.x);
            Assert.AreEqual(theme.GalaxyBackground.SourcePosition.Y, data.BackgroundBounds.Value.y);
            Assert.AreEqual(
                UILayout.ToSourceUnits(data.BackgroundTexture.width),
                data.BackgroundBounds.Value.width
            );
            Assert.AreEqual(
                UILayout.ToSourceUnits(data.BackgroundTexture.height),
                data.BackgroundBounds.Value.height
            );
            Assert.IsFalse(data.ActiveFilterLabel.Visible);
            Assert.IsEmpty(data.Clusters);
        }

        [Test]
        public void Project_DisplayOff_ReturnsFactionMarkerOffsetsAndHeadquartersOverlay()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 40, 50);
            Planet planet = CreatePlanet("planet", _opposingFactionId, 47, 61);
            planet.IsHeadquarters = true;
            GalaxyMapSector sector = CreateSector(planetSector, planet);
            FactionTheme opposingTheme = _uiContext.GetTheme(_opposingFactionId);

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                planetSector.InstanceID
            );

            Assert.AreEqual(1, data.Clusters.Count);
            GalaxyMapClusterRenderData cluster = data.Clusters[0];
            Assert.AreEqual("sector", cluster.SectorInstanceId);
            Assert.AreEqual(40, cluster.SourceX);
            Assert.AreEqual(50, cluster.SourceY);
            Assert.AreEqual("Corellia", cluster.Label);
            Assert.IsTrue(cluster.ShowLabel);
            Assert.AreEqual(1, cluster.Stars.Count);
            GalaxyMapStarRenderData star = cluster.Stars[0];
            Assert.AreEqual("planet", star.PlanetInstanceId);
            Assert.AreEqual(7, star.SourceX);
            Assert.AreEqual(11, star.SourceY);
            Assert.AreSame(
                _uiContext.GetTexture(opposingTheme.GalaxyBackground.PlanetIcons.Small),
                star.StarTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(opposingTheme.PlanetOverlayTheme.GalaxyHeadquartersImagePath),
                star.HeadquartersTexture
            );
        }

        [Test]
        public void Project_RelocatedHeadquartersInTransit_ShowsOnDestinationPlanet()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 40, 50);
            Planet origin = CreatePlanet("origin", _playerFactionId, 47, 61);
            Planet destination = CreatePlanet("destination", _playerFactionId, 55, 69);
            origin.IsColonized = true;
            destination.IsColonized = true;
            origin.EnergyCapacity = 1;
            destination.EnergyCapacity = 2;
            origin.IsHeadquarters = true;
            Faction player = _game.GetFactionByOwnerInstanceID(_playerFactionId);
            player.HQInstanceID = origin.InstanceID;
            player.Settings = new FactionSettings
            {
                Headquarters = new HeadquartersSettings { IsMobile = true },
            };
            _game.AttachNode(planetSector, _game.GetGalaxyMap());
            _game.AttachNode(origin, planetSector);
            _game.AttachNode(destination, planetSector);
            Building headquarters = new Building
            {
                InstanceID = "headquarters",
                OwnerInstanceID = _playerFactionId,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(headquarters, origin);
            using GameSession session = TestGameData.CreateSession(_game);
            Assert.IsTrue(
                session.GetService<HeadquartersCommands>().TryRelocate(headquarters, destination)
            );

            GalaxyMapRenderData data = _projector.Project(
                new[] { CreateSector(planetSector, origin, destination) },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null
            );

            Assert.IsFalse(destination.IsHeadquarters);
            Assert.IsNotNull(headquarters.Movement);
            Assert.AreEqual(2, data.Clusters[0].Stars.Count);
            GalaxyMapStarRenderData destinationStar = data.Clusters[0]
                .Stars.Single(star => star.PlanetInstanceId == destination.InstanceID);
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext
                        .GetPlayerFactionTheme()
                        .PlanetOverlayTheme.GalaxyHeadquartersImagePath
                ),
                destinationStar.HeadquartersTexture
            );
        }

        [Test]
        public void Project_MultiplePlanets_ReturnsSectorRelativeOffsets()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Sector", 40, 50);
            Planet first = CreatePlanet("first", _playerFactionId, 47, 61);
            Planet second = CreatePlanet("second", _playerFactionId, 71, 82);
            GalaxyMapSector sector = CreateSector(planetSector, first, second);

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null
            );

            GalaxyMapStarRenderData firstStar = data.Clusters[0]
                .Stars.Single(star => star.PlanetInstanceId == first.InstanceID);
            GalaxyMapStarRenderData secondStar = data.Clusters[0]
                .Stars.Single(star => star.PlanetInstanceId == second.InstanceID);
            Assert.AreEqual(7, firstStar.SourceX);
            Assert.AreEqual(11, firstStar.SourceY);
            Assert.AreEqual(31, secondStar.SourceX);
            Assert.AreEqual(32, secondStar.SourceY);
        }

        [Test]
        [Category("RequiresMedia")]
        public void Project_CorellianPlanets_ReturnsAuthoredSeloniaAndDurosOffsets()
        {
            ContentPack classicPack = ContentPackLoader.OpenActive(
                "classic-galactic-civil-war",
                "standard"
            );
            GalaxyPlanetSector planetSector = classicPack.GameData.PlanetSectors.Single(candidate =>
                candidate.TypeID == "PSCOR"
            );
            Planet selonia = planetSector
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == "SELONIA");
            Planet duros = planetSector
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == "DUROS");
            GalaxyMapSector sector = new GalaxyMapSector(
                planetSector,
                new[]
                {
                    new GalaxyMapPlanet(planetSector, selonia, string.Empty),
                    new GalaxyMapPlanet(planetSector, duros, string.Empty),
                }
            );

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null
            );

            GalaxyMapStarRenderData seloniaStar = data.Clusters[0]
                .Stars.Single(star => star.PlanetInstanceId == "SELONIA");
            GalaxyMapStarRenderData durosStar = data.Clusters[0]
                .Stars.Single(star => star.PlanetInstanceId == "DUROS");
            Assert.AreEqual(225, selonia.PositionX);
            Assert.AreEqual(240, duros.PositionX);
            Assert.AreEqual(19, seloniaStar.SourceX);
            Assert.AreEqual(34, durosStar.SourceX);
        }

        [Test]
        public void Project_UnexploredHeadquarters_ReturnsUnknownMarkerWithoutOverlay()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            Planet planet = CreatePlanet("planet", _opposingFactionId, 1, 2);
            planet.IsHeadquarters = true;
            planet.IsUnexploredView = true;
            GalaxyMapSector sector = CreateSector(planetSector, planet);
            FactionTheme playerTheme = _uiContext.GetPlayerFactionTheme();

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null
            );

            GalaxyMapStarRenderData star = data.Clusters[0].Stars[0];
            Assert.AreSame(
                _uiContext.GetTexture(playerTheme.GalaxyBackground.UnexploredPlanetIconPath),
                star.StarTexture
            );
            Assert.IsNull(star.HeadquartersTexture);
            Assert.IsFalse(data.Clusters[0].ShowLabel);
        }

        [Test]
        public void Project_HighestFilterValue_ReturnsExtraLargeMarkerAndActiveLabel()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            Planet planet = CreatePlanet("planet", _playerFactionId, 1, 2);
            planet.IsInUprising = true;
            GalaxyMapSector sector = CreateSector(planetSector, planet);
            FactionTheme playerTheme = _uiContext.GetPlayerFactionTheme();
            GalacticInformationFilterTheme filter =
                playerTheme.GalacticInformationDisplay.GetFilter(
                    GalacticInformationFilterMode.Uprisings
                );

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.Uprisings,
                null
            );

            Assert.AreSame(
                _uiContext.GetTexture(playerTheme.GalaxyBackground.PlanetIcons.XL),
                data.Clusters[0].Stars[0].StarTexture
            );
            Assert.AreEqual(filter.Label, data.ActiveFilterLabel.Text);
            Assert.AreEqual(
                playerTheme.GalacticInformationDisplay.GetActiveFilterLabelColor(),
                data.ActiveFilterLabel.Color
            );
            Assert.AreEqual(
                new RectInt(
                    playerTheme.GalacticInformationDisplay.ActiveFilterLabelSourceLayout.X,
                    playerTheme.GalacticInformationDisplay.ActiveFilterLabelSourceLayout.Y,
                    playerTheme.GalacticInformationDisplay.ActiveFilterLabelSourceLayout.Width,
                    playerTheme.GalacticInformationDisplay.ActiveFilterLabelSourceLayout.Height
                ),
                data.ActiveFilterLabel.Bounds
            );
            Assert.AreEqual(
                playerTheme.GalacticInformationDisplay.ActiveFilterLabelFontSize,
                data.ActiveFilterLabel.FontSize
            );
        }

        [Test]
        public void Project_SpotlightPlanet_OverridesThenRestoresActiveFilterMarkers()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            Planet targetPlanet = CreatePlanet("target", _playerFactionId, 1, 2);
            Planet otherPlanet = CreatePlanet("other", _opposingFactionId, 3, 4);
            targetPlanet.IsInUprising = false;
            otherPlanet.IsInUprising = true;
            GalaxyMapSector sector = CreateSector(planetSector, targetPlanet, otherPlanet);
            FactionTheme playerTheme = _uiContext.GetPlayerFactionTheme();
            GalacticInformationFilterTheme filter =
                playerTheme.GalacticInformationDisplay.GetFilter(
                    GalacticInformationFilterMode.Uprisings
                );

            GalaxyMapRenderData highlighted = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.Uprisings,
                null,
                spotlightPlanetInstanceId: targetPlanet.InstanceID
            );
            GalaxyMapRenderData restored = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.Uprisings,
                null
            );

            Assert.AreSame(
                _uiContext.GetTexture(playerTheme.GalaxyBackground.PlanetIcons.XL),
                highlighted.Clusters[0].Stars[0].StarTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(_opposingFactionId).GalaxyBackground.PlanetIcons.XL
                ),
                highlighted.Clusters[0].Stars[1].StarTexture
            );
            Assert.AreEqual(filter.Label, highlighted.ActiveFilterLabel.Text);
            Assert.AreSame(
                _uiContext.GetTexture(playerTheme.GalaxyBackground.PlanetIcons.Small),
                restored.Clusters[0].Stars[0].StarTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(_opposingFactionId).GalaxyBackground.PlanetIcons.XL
                ),
                restored.Clusters[0].Stars[1].StarTexture
            );
        }

        [Test]
        public void Project_OpponentLoyaltyBriefing_HighlightsOnlyOpponentAndUsesCueLabel()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            Planet playerPlanet = CreatePlanet("player", _playerFactionId, 1, 2);
            Planet opposingPlanet = CreatePlanet("opposing", _opposingFactionId, 3, 4);
            Planet opposingSupportWithoutControl = CreatePlanet(
                "opposing-support",
                _playerFactionId,
                5,
                6
            );
            Planet neutralOpposingControl = CreatePlanet(
                "neutral-opposing-control",
                _opposingFactionId,
                7,
                8
            );
            playerPlanet.SetFullPopularSupport(_playerFactionId);
            opposingPlanet.SetFullPopularSupport(_opposingFactionId);
            opposingSupportWithoutControl.SetFullPopularSupport(_opposingFactionId);
            neutralOpposingControl.SetPopularSupport(
                _opposingFactionId,
                _game.Config.SupportShift.OwnershipTransferThreshold - 1
            );
            GalaxyMapSector sector = CreateSector(
                planetSector,
                playerPlanet,
                opposingPlanet,
                opposingSupportWithoutControl,
                neutralOpposingControl
            );
            FactionTheme playerTheme = _uiContext.GetPlayerFactionTheme();
            FactionTheme opposingTheme = _uiContext.GetTheme(_opposingFactionId);
            StrategyBriefingMapPresentation briefing = new StrategyBriefingMapPresentation(
                StrategyBriefingMapMode.OpponentLoyalty,
                "Systems Loyal to the Empire",
                null,
                null,
                _playerFactionId,
                _opposingFactionId
            );

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null,
                briefing
            );

            Assert.AreEqual("Systems Loyal to the Empire", data.ActiveFilterLabel.Text);
            Assert.AreSame(
                _uiContext.GetTexture(playerTheme.GalaxyBackground.PlanetIcons.Small),
                data.Clusters[0].Stars[0].StarTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(opposingTheme.GalaxyBackground.PlanetIcons.XL),
                data.Clusters[0].Stars[1].StarTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(playerTheme.GalaxyBackground.PlanetIcons.Small),
                data.Clusters[0].Stars[2].StarTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(opposingTheme.GalaxyBackground.PlanetIcons.Small),
                data.Clusters[0].Stars[3].StarTexture
            );
        }

        [TestCase(StrategyBriefingMapMode.PlayerMilitaryControl, true)]
        [TestCase(StrategyBriefingMapMode.OpponentMilitaryControl, false)]
        public void Project_MilitaryControlBriefing_HighlightsControlledPlanetsBelowLoyaltyThreshold(
            StrategyBriefingMapMode mode,
            bool playerControls
        )
        {
            string controllingFaction = playerControls ? _playerFactionId : _opposingFactionId;
            string favoredFaction = playerControls ? _opposingFactionId : _playerFactionId;
            Planet controlledByForce = CreatePlanet(
                "controlled-by-force",
                controllingFaction,
                1,
                2
            );
            Planet loyalToController = CreatePlanet("loyal", controllingFaction, 3, 4);
            Planet favoredButNotControlled = CreatePlanet("not-controlled", favoredFaction, 5, 6);
            int controlThreshold = _game.Config.SupportShift.OwnershipTransferThreshold;
            controlledByForce.SetPopularSupport(controllingFaction, controlThreshold - 1);
            controlledByForce.SetPopularSupport(favoredFaction, 101 - controlThreshold);
            loyalToController.SetFullPopularSupport(controllingFaction);
            favoredButNotControlled.SetPopularSupport(controllingFaction, controlThreshold - 1);
            favoredButNotControlled.SetPopularSupport(favoredFaction, 101 - controlThreshold);
            StrategyBriefingMapPresentation briefing = new StrategyBriefingMapPresentation(
                mode,
                "Systems Under Military Control",
                null,
                null,
                _playerFactionId,
                _opposingFactionId
            );

            GalaxyMapRenderData data = _projector.Project(
                new[]
                {
                    CreateSector(
                        CreateSector("sector", "Corellia", 0, 0),
                        controlledByForce,
                        loyalToController,
                        favoredButNotControlled
                    ),
                },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null,
                briefing
            );

            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(controllingFaction).GalaxyBackground.PlanetIcons.XL
                ),
                data.Clusters[0].Stars[0].StarTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(controllingFaction).GalaxyBackground.PlanetIcons.Small
                ),
                data.Clusters[0].Stars[1].StarTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(favoredFaction).GalaxyBackground.PlanetIcons.Small
                ),
                data.Clusters[0].Stars[2].StarTexture
            );
        }

        [TestCase(StrategyBriefingMapMode.PlayerLoyalty)]
        [TestCase(StrategyBriefingMapMode.OpponentLoyalty)]
        public void Project_DestroyedPlanet_DoesNotReceiveLoyaltyBriefingHighlight(
            StrategyBriefingMapMode mode
        )
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            string ownerId =
                mode == StrategyBriefingMapMode.PlayerLoyalty
                    ? _playerFactionId
                    : _opposingFactionId;
            Planet planet = CreatePlanet("destroyed", ownerId, 1, 2);
            planet.SetFullPopularSupport(ownerId);
            planet.IsDestroyed = true;
            StrategyBriefingMapPresentation briefing = new StrategyBriefingMapPresentation(
                mode,
                "Loyalty",
                null,
                null,
                _playerFactionId,
                _opposingFactionId
            );

            GalaxyMapRenderData data = _projector.Project(
                new[] { CreateSector(planetSector, planet) },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null,
                briefing
            );

            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(ownerId).GalaxyBackground.PlanetIcons.Small
                ),
                data.Clusters[0].Stars[0].StarTexture
            );
        }

        [Test]
        public void Project_UnexploredSystemsBriefing_UsesBlueHighlightForUnexploredPlanets()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Outer Rim", 0, 0);
            Planet exploredPlanet = CreatePlanet("explored", _playerFactionId, 1, 2);
            Planet unexploredPlanet = CreatePlanet("unexplored", null, 3, 4);
            unexploredPlanet.IsUnexploredView = true;
            GalaxyMapSector sector = CreateSector(planetSector, exploredPlanet, unexploredPlanet);
            FactionTheme playerTheme = _uiContext.GetPlayerFactionTheme();
            FactionTheme defaultTheme = _uiContext.GetTheme(null);
            StrategyBriefingMapPresentation briefing = new StrategyBriefingMapPresentation(
                StrategyBriefingMapMode.UnexploredSystems,
                "Unexplored Systems",
                null,
                null,
                _playerFactionId,
                _opposingFactionId
            );

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null,
                briefing
            );

            Assert.AreSame(
                _uiContext.GetTexture(playerTheme.GalaxyBackground.PlanetIcons.Small),
                data.Clusters[0].Stars[0].StarTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(defaultTheme.GalaxyBackground.PlanetIcons.XL),
                data.Clusters[0].Stars[1].StarTexture
            );
        }

        [Test]
        public void Project_AllDefensesBriefing_ExcludesUnitsNotInFactionView()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            Planet livePlanet = CreatePlanet("planet", _opposingFactionId, 1, 2);
            Regiment hiddenRegiment = new Regiment
            {
                InstanceID = "hidden-regiment",
                OwnerInstanceID = _opposingFactionId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(planetSector, _game.GetGalaxyMap());
            _game.AttachNode(livePlanet, planetSector);
            _game.AttachNode(hiddenRegiment, livePlanet);

            Planet factionViewPlanet = CreatePlanet("planet", _opposingFactionId, 1, 2);
            GalaxyMapSector sector = CreateSector(planetSector, factionViewPlanet);
            FactionTheme opposingTheme = _uiContext.GetTheme(_opposingFactionId);
            StrategyBriefingMapPresentation briefing = new StrategyBriefingMapPresentation(
                StrategyBriefingMapMode.AllDefenses,
                "Defenses",
                null,
                null,
                _playerFactionId,
                _opposingFactionId
            );

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null,
                briefing
            );

            Assert.AreSame(
                _uiContext.GetTexture(opposingTheme.GalaxyBackground.PlanetIcons.Small),
                data.Clusters[0].Stars[0].StarTexture
            );
        }

        [Test]
        public void Project_DimmedBriefing_DimsOnlyGalaxyBackground()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            Planet planet = CreatePlanet("planet", _playerFactionId, 1, 2);
            GalaxyMapSector sector = CreateSector(planetSector, planet);
            StrategyBriefingMapPresentation briefing = new StrategyBriefingMapPresentation(
                StrategyBriefingMapMode.Default,
                null,
                null,
                null,
                _playerFactionId,
                _opposingFactionId,
                true
            );

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null,
                briefing
            );

            Assert.AreEqual(new Color(0.5f, 0.5f, 0.5f, 1f), data.BackgroundColor);
            Assert.AreEqual("Briefing", data.ActiveFilterLabel.Text);
            Assert.IsNotNull(data.Clusters[0].Stars[0].StarTexture);
        }

        [Test]
        public void Project_TargetBriefing_RevealsTargetSystemAndOverridesLabel()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            Planet targetPlanet = CreatePlanet("planet", _playerFactionId, 1, 2);
            GalaxyMapSector sector = CreateSector(planetSector, targetPlanet);
            StrategyBriefingMapPresentation briefing = new StrategyBriefingMapPresentation(
                StrategyBriefingMapMode.Spotlight,
                "Mon Mothma",
                planetSector.InstanceID,
                targetPlanet.InstanceID,
                _playerFactionId,
                _opposingFactionId
            );

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null,
                briefing
            );

            Assert.AreEqual("Mon Mothma", data.ActiveFilterLabel.Text);
            Assert.IsTrue(data.Clusters[0].ShowLabel);
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetPlayerFactionTheme().GalaxyBackground.PlanetIcons.XL
                ),
                data.Clusters[0].Stars[0].StarTexture
            );
        }

        [Test]
        public void Project_UnsupportedBriefingMode_ThrowsArgumentOutOfRangeException()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            Planet planet = CreatePlanet("planet", _playerFactionId, 1, 2);
            GalaxyMapSector sector = CreateSector(planetSector, planet);
            StrategyBriefingMapPresentation briefing = new StrategyBriefingMapPresentation(
                (StrategyBriefingMapMode)int.MaxValue,
                "Invalid",
                null,
                null,
                _playerFactionId,
                _opposingFactionId
            );

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _projector.Project(
                    new[] { sector },
                    _playerFactionId,
                    GalacticInformationFilterMode.DisplayOff,
                    null,
                    briefing
                )
            );
        }

        [Test]
        public void Project_MixedFactionFleets_ReturnsMixedMarker()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            Planet planet = CreatePlanet("planet", _playerFactionId, 1, 2);
            GameFleet playerFleet = new GameFleet(_playerFactionId, "Player Fleet");
            playerFleet.AddChild(
                new CapitalShip
                {
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );
            GameFleet opposingFleet = new GameFleet(_opposingFactionId, "Opposing Fleet");
            opposingFleet.AddChild(
                new CapitalShip
                {
                    OwnerInstanceID = _opposingFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );
            planet.AddChild(playerFleet);
            planet.AddChild(opposingFleet);
            GalaxyMapSector sector = CreateSector(planetSector, planet);
            FactionTheme playerTheme = _uiContext.GetPlayerFactionTheme();

            GalaxyMapRenderData data = _projector.Project(
                new[] { sector },
                _playerFactionId,
                GalacticInformationFilterMode.IdleFleets,
                null
            );

            Assert.AreSame(
                _uiContext.GetTexture(playerTheme.GalaxyBackground.PlanetIcons.Mixed),
                data.Clusters[0].Stars[0].StarTexture
            );
        }

        [Test]
        public void Project_NullEntries_SkipsInvalidSectorsAndPlanets()
        {
            GalaxyPlanetSector planetSector = CreateSector("sector", "Corellia", 0, 0);
            GalaxyMapSector sector = new GalaxyMapSector(
                planetSector,
                new GalaxyMapPlanet[]
                {
                    null,
                    new GalaxyMapPlanet(planetSector, null, string.Empty),
                    new GalaxyMapPlanet(
                        planetSector,
                        CreatePlanet("planet", _playerFactionId, 1, 2),
                        string.Empty
                    ),
                }
            );
            GalaxyMapSector[] sectors = { null, new GalaxyMapSector(null, null), sector };

            GalaxyMapRenderData data = _projector.Project(
                sectors,
                _playerFactionId,
                GalacticInformationFilterMode.DisplayOff,
                null
            );

            Assert.AreEqual(1, data.Clusters.Count);
            Assert.AreEqual(1, data.Clusters[0].Stars.Count);
            Assert.AreEqual("planet", data.Clusters[0].Stars[0].PlanetInstanceId);
        }

        [Test]
        public void GetSectorSourcePosition_NullSector_ReturnsZero()
        {
            Vector2Int position = _projector.GetSectorSourcePosition(null);

            Assert.AreEqual(Vector2Int.zero, position);
        }

        [Test]
        public void GetSectorSourcePosition_Sector_ReturnsBackgroundAdjustedPosition()
        {
            GalaxyPlanetSector sector = new GalaxyPlanetSector { PositionX = 12, PositionY = 34 };
            SourcePointLayout backgroundPosition = _uiContext
                .GetPlayerFactionTheme()
                .GalaxyBackground.SourcePosition;

            Vector2Int position = _projector.GetSectorSourcePosition(sector);

            Assert.AreEqual(backgroundPosition.X + 12, position.x);
            Assert.AreEqual(backgroundPosition.Y + 34, position.y);
        }

        [Test]
        public void GetSectorSourcePosition_UnavailableContext_ThrowsInvalidOperationException()
        {
            GalaxyMapProjector projector = new GalaxyMapProjector(() => null);

            Assert.Throws<InvalidOperationException>(() =>
                projector.GetSectorSourcePosition(new GalaxyPlanetSector())
            );
        }

        [TestCase(0, "small")]
        [TestCase(1, "medium")]
        [TestCase(2, "large")]
        [TestCase(3, "xl")]
        [TestCase(8, "xl")]
        public void GetPlanetIconPath_ConfiguredMarker_ReturnsRequestedSize(
            int markerIndex,
            string expected
        )
        {
            PlanetIcons icons = new PlanetIcons
            {
                Small = "small",
                Medium = "medium",
                Large = "large",
                XL = "xl",
            };

            string path = GalaxyMapProjector.GetPlanetIconPath(icons, markerIndex);

            Assert.AreEqual(expected, path);
        }

        [Test]
        public void GetPlanetIconPath_MissingLargerMarkers_ReturnsNearestConfiguredSize()
        {
            PlanetIcons icons = new PlanetIcons { Small = "small" };

            string medium = GalaxyMapProjector.GetPlanetIconPath(icons, 1);
            string large = GalaxyMapProjector.GetPlanetIconPath(icons, 2);
            string extraLarge = GalaxyMapProjector.GetPlanetIconPath(icons, 3);

            Assert.AreEqual("small", medium);
            Assert.AreEqual("small", large);
            Assert.AreEqual("small", extraLarge);
            Assert.IsNull(GalaxyMapProjector.GetPlanetIconPath(null, 0));
        }

        private sealed class TransitTestActions : IGalaxyMapActions
        {
            /// <summary>
            /// No-op sector window action for transit projection tests.
            /// </summary>
            /// <param name="sector">The requested planet sector.</param>
            /// <param name="sourceX">The source-space X coordinate of the click.</param>
            /// <param name="sourceY">The source-space Y coordinate of the click.</param>
            public void OpenPlanetSectorWindow(
                GalaxyPlanetSector sector,
                int sourceX,
                int sourceY
            ) { }

            /// <summary>
            /// No-op render request action for transit projection tests.
            /// </summary>
            public void RequestGalaxyMapRender() { }
        }

        /// <summary>
        /// Creates strategy sector projections from the current test galaxy.
        /// </summary>
        /// <returns>The visible strategy sectors.</returns>
        private IReadOnlyList<GalaxyMapSector> GetVisibleSectors()
        {
            return _game
                .GetGalaxyMap()
                .GetChildren<GalaxyPlanetSector>()
                .Select(sector => new GalaxyMapSector(
                    sector,
                    sector
                        .GetChildren<Planet>()
                        .Select(planet => new GalaxyMapPlanet(sector, planet, string.Empty))
                        .ToArray()
                ))
                .ToArray();
        }

        /// <summary>
        /// Creates planet.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="positionX">The position x.</param>
        /// <param name="positionY">The position y.</param>
        /// <returns>The created planet.</returns>
        private static Planet CreatePlanet(
            string instanceId,
            string ownerInstanceId,
            int positionX,
            int positionY
        )
        {
            return new Planet
            {
                InstanceID = instanceId,
                OwnerInstanceID = ownerInstanceId,
                PositionX = positionX,
                PositionY = positionY,
            };
        }

        /// <summary>
        /// Creates sector.
        /// </summary>
        /// <param name="sector">The sector.</param>
        /// <param name="planets">The planets.</param>
        /// <returns>The created sector.</returns>
        private static GalaxyMapSector CreateSector(
            GalaxyPlanetSector sector,
            params Planet[] planets
        )
        {
            return new GalaxyMapSector(
                sector,
                planets
                    .Select(planet => new GalaxyMapPlanet(sector, planet, string.Empty))
                    .ToArray()
            );
        }

        /// <summary>
        /// Creates sector.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="displayName">The display name.</param>
        /// <param name="positionX">The position x.</param>
        /// <param name="positionY">The position y.</param>
        /// <returns>The created sector.</returns>
        private static GalaxyPlanetSector CreateSector(
            string instanceId,
            string displayName,
            int positionX,
            int positionY
        )
        {
            return new GalaxyPlanetSector
            {
                InstanceID = instanceId,
                DisplayName = displayName,
                PositionX = positionX,
                PositionY = positionY,
            };
        }
    }
}
