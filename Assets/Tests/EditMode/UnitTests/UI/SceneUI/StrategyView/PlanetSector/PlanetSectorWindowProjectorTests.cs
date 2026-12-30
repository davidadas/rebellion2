using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using UnityEngine;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.PlanetSector
{
    [TestFixture]
    public class PlanetSectorWindowProjectorTests
    {
        private const string _opposingFactionId = "FNEMP1";
        private const string _playerFactionId = "FNALL1";

        private GameRoot _game;
        private GalaxyPlanetSector _planetSector;
        private PlanetSectorWindowProjector _projector;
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
            _planetSector = new GalaxyPlanetSector
            {
                InstanceID = "sector",
                DisplayName = "Corellian",
                PositionX = 10,
                PositionY = 20,
            };
            _projector = new PlanetSectorWindowProjector(() => _uiContext);
        }

        /// <summary>
        /// Disposes the fixture's sector textures.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _presentation?.Dispose();
        }

        [Test]
        public void CreateRenderData_SoleEnemyDiplomatCaptured_HidesMissionIcon()
        {
            Faction player = _game.GetFactionByOwnerInstanceID(_playerFactionId);
            Planet planet = CreatePlanet("target", _playerFactionId, 13, 25);
            planet.IsColonized = true;
            _game.AttachNode(_planetSector, _game.GetGalaxyMap());
            _game.AttachNode(planet, _planetSector);
            Mission mission = new DiplomacyMission
            {
                InstanceID = "diplomacy",
                OwnerInstanceID = _opposingFactionId,
                LocationInstanceID = planet.InstanceID,
            };
            Officer officer = EntityFactory.CreateOfficer("diplomat", _opposingFactionId);
            _game.AttachNode(mission, planet);
            _game.AttachNode(officer, mission);
            mission.Initiate(10);
            using GameSession session = new(_game, TestGameData.Create(_game.Config));
            new FogOfWarRecorder().RecordIntelligenceSnapshot(
                player,
                planet,
                _planetSector,
                10,
                PlanetIntelligenceCategory.Missions
            );

            Assert.IsTrue(
                session
                    .GetService<CaptiveCommands>()
                    .TryCaptureOfficer(officer, player, canEscape: false)
            );
            Planet viewPlanet = new FogOfWarQueries(_game)
                .BuildFactionView(player)
                .GetChildren<GalaxyPlanetSector>()
                .Single()
                .GetChildren<Planet>()
                .Single();
            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                CreateSector(new GalaxyMapPlanet(_planetSector, viewPlanet, string.Empty)),
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsNull(data.Planets.Single().MissionTexture);
            Assert.IsNull(data.Planets.Single().MissionPressedTexture);
        }

        [Test]
        public void Constructor_NullContextProvider_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new PlanetSectorWindowProjector(null));
        }

        [Test]
        public void ProjectWaypointRoutes_PlayerAndOpposingRoutes_ReturnsVisiblePlayerRoute()
        {
            Planet origin = CreatePlanet("origin", _playerFactionId, 10, 20);
            Planet firstDestination = CreatePlanet("first", _playerFactionId, 13, 24);
            Planet secondDestination = CreatePlanet("second", _playerFactionId, 16, 28);
            _game.AttachNode(_planetSector, _game.GetGalaxyMap());
            _game.AttachNode(origin, _planetSector);
            _game.AttachNode(firstDestination, _planetSector);
            _game.AttachNode(secondDestination, _planetSector);
            GameFleet playerFleet = new GameFleet(_playerFactionId, "Player Fleet")
            {
                Movement = TestMovement.Create(originPosition: origin.GetPosition()),
            };
            playerFleet.Waypoints.Add(firstDestination.InstanceID);
            playerFleet.Waypoints.Add(secondDestination.InstanceID);
            _game.AttachNode(playerFleet, origin);
            GameFleet opposingFleet = new GameFleet(_opposingFactionId, "Opposing Fleet");
            opposingFleet.Waypoints.Add(firstDestination.InstanceID);
            _game.AttachNode(opposingFleet, origin);
            GalaxyMapPlanet[] visiblePlanets =
            {
                new GalaxyMapPlanet(_planetSector, origin, string.Empty),
                new GalaxyMapPlanet(_planetSector, firstDestination, string.Empty),
                new GalaxyMapPlanet(_planetSector, secondDestination, string.Empty),
            };

            _projector.ProjectWaypointRoutes(
                new GalaxyMapSector(_planetSector, visiblePlanets),
                null,
                out List<PlanetSectorWaypointSegmentRenderData> segments,
                out List<PlanetSectorWaypointRenderData> waypoints,
                new[] { playerFleet.InstanceID, opposingFleet.InstanceID }
            );

            Assert.AreEqual(2, segments.Count);
            Assert.AreEqual(0, segments[0].StartPlanetIndex);
            Assert.AreEqual(1, segments[0].EndPlanetIndex);
            Assert.AreEqual(1, segments[1].StartPlanetIndex);
            Assert.AreEqual(2, segments[1].EndPlanetIndex);
            Assert.AreEqual(2, waypoints.Count);
            Assert.AreEqual(1, waypoints[0].Order);
            Assert.AreEqual(1, waypoints[0].PlanetIndex);
            Assert.AreEqual(2, waypoints[1].Order);
            Assert.AreEqual(2, waypoints[1].PlanetIndex);
        }

        [Test]
        public void ProjectWaypointRoutes_UnselectedRoute_ReturnsRouteOnlyWhenAllRoutesEnabled()
        {
            Planet origin = CreatePlanet("origin", _playerFactionId, 10, 20);
            Planet destination = CreatePlanet("destination", _playerFactionId, 13, 24);
            _game.AttachNode(_planetSector, _game.GetGalaxyMap());
            _game.AttachNode(origin, _planetSector);
            _game.AttachNode(destination, _planetSector);
            GameFleet fleet = new GameFleet(_playerFactionId, "Player Fleet");
            fleet.Waypoints.Add(destination.InstanceID);
            _game.AttachNode(fleet, origin);
            GalaxyMapPlanet[] visiblePlanets =
            {
                new GalaxyMapPlanet(_planetSector, origin, string.Empty),
                new GalaxyMapPlanet(_planetSector, destination, string.Empty),
            };
            GalaxyMapSector mapSector = new GalaxyMapSector(_planetSector, visiblePlanets);

            _projector.ProjectWaypointRoutes(
                mapSector,
                null,
                out List<PlanetSectorWaypointSegmentRenderData> defaultSegments,
                out List<PlanetSectorWaypointRenderData> defaultWaypoints
            );
            _projector.ProjectWaypointRoutes(
                mapSector,
                null,
                out List<PlanetSectorWaypointSegmentRenderData> allSegments,
                out List<PlanetSectorWaypointRenderData> allWaypoints,
                showAllRoutes: true
            );

            Assert.IsEmpty(defaultSegments);
            Assert.IsEmpty(defaultWaypoints);
            Assert.AreEqual(1, allSegments.Count);
            Assert.AreEqual(1, allWaypoints.Count);
        }

        [Test]
        public void ProjectWaypointRoutes_UncommittedPlan_ReturnsVisiblePreview()
        {
            Planet origin = CreatePlanet("origin", _playerFactionId, 10, 20);
            Planet destination = CreatePlanet("destination", _playerFactionId, 13, 24);
            _game.AttachNode(_planetSector, _game.GetGalaxyMap());
            _game.AttachNode(origin, _planetSector);
            _game.AttachNode(destination, _planetSector);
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
            GalaxyMapPlanet[] visiblePlanets =
            {
                new GalaxyMapPlanet(_planetSector, origin, string.Empty),
                new GalaxyMapPlanet(_planetSector, destination, string.Empty),
            };

            _projector.ProjectWaypointRoutes(
                new GalaxyMapSector(_planetSector, visiblePlanets),
                plan,
                out List<PlanetSectorWaypointSegmentRenderData> segments,
                out List<PlanetSectorWaypointRenderData> waypoints
            );

            Assert.AreEqual(1, segments.Count);
            Assert.AreEqual(0, segments[0].StartPlanetIndex);
            Assert.AreEqual(1, segments[0].EndPlanetIndex);
            Assert.AreEqual(1, waypoints.Count);
            Assert.AreEqual(1, waypoints[0].Order);
            Assert.AreEqual(1, waypoints[0].PlanetIndex);
            Assert.IsEmpty(fleet.Waypoints);
            Assert.IsNull(fleet.Movement);
        }

        [Test]
        public void CreateRenderData_UnavailableContext_ThrowsInvalidOperationException()
        {
            PlanetSectorWindowProjector projector = new PlanetSectorWindowProjector(() => null);

            Assert.Throws<InvalidOperationException>(() =>
                projector.CreateRenderData(null, null, PlanetIcon.None, null, PlanetIcon.None)
            );
        }

        [Test]
        public void CreateRenderData_NullSector_ReturnsEmptyPresentation()
        {
            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                null,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.AreEqual(string.Empty, data.Title);
            Assert.IsEmpty(data.Planets);
        }

        [Test]
        public void CreateRenderData_CompositePlanet_ReturnsCompletePresentation()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 13, 25);
            planet.IsColonized = true;
            planet.IsHeadquarters = true;
            planet.EnergyCapacity = 3;
            planet.NumRawResourceNodes = 4;
            planet.PopularSupport[_playerFactionId] = 75;
            planet.PopularSupport[_opposingFactionId] = 25;
            planet.AddTestChild(CreateBuilding(BuildingType.Mine));
            planet.AddTestChild(CreateBuilding(BuildingType.Defense));
            planet.AddTestChild(new GameFleet(_playerFactionId, "Player Fleet"));
            planet.AddTestChild(new GameFleet(_opposingFactionId, "Opposing Fleet"));
            planet.AddTestChild(CreateAssignedMission(_playerFactionId));
            planet.AddTestChild(CreateAssignedMission(_opposingFactionId));
            string planetTexturePath = _uiContext
                .GetPlayerFactionTheme()
                .GalaxyBackground.ImagePath;
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, planetTexturePath)
            );
            FactionTheme playerTheme = _uiContext.GetTheme(_playerFactionId);
            FactionTheme opposingTheme = _uiContext.GetTheme(_opposingFactionId);

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                planet.InstanceID,
                PlanetIcon.Fleet,
                planet.InstanceID,
                PlanetIcon.Mission
            );

            Assert.AreEqual("Corellian", data.Title);
            Assert.AreEqual(1, data.Planets.Count);
            PlanetSectorPlanetRenderData presentation = data.Planets[0];
            Assert.AreEqual(0, presentation.PlanetIndex);
            Assert.AreEqual(new Vector2Int(3, 5), presentation.GalaxyOffset);
            Assert.AreSame(_uiContext.GetTexture(planetTexturePath), presentation.PlanetTexture);
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Buildings.NormalImagePath
                ),
                presentation.FacilityTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Buildings.HoverImagePath
                ),
                presentation.FacilityPressedTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Defenses.NormalImagePath
                ),
                presentation.DefenseTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Defenses.HoverImagePath
                ),
                presentation.DefensePressedTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Fleets.NormalImagePath
                ),
                presentation.FleetTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Fleets.HoverImagePath
                ),
                presentation.FleetPressedTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    opposingTheme.PlanetOverlayTheme.PlanetOverlayIcons.Missions.NormalImagePath
                ),
                presentation.MissionTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    opposingTheme.PlanetOverlayTheme.PlanetOverlayIcons.Missions.HoverImagePath
                ),
                presentation.MissionPressedTexture
            );
            Assert.AreSame(
                _uiContext.GetTexture(
                    playerTheme.PlanetOverlayTheme.PlanetSectorHeadquartersImagePath
                ),
                presentation.HeadquartersTexture
            );
            Assert.AreEqual("Corellia", presentation.Name);
            Assert.AreEqual((Color32)playerTheme.GetPrimaryColor(), presentation.NameColor);
            Assert.AreEqual(PlanetIcon.Fleet, presentation.SelectedIcon);
            Assert.AreEqual(PlanetIcon.Mission, presentation.HoveredIcon);
            Assert.IsTrue(presentation.EnergyBar.Visible);
            Assert.AreEqual(3, presentation.EnergyBar.CellCount);
            Assert.AreEqual(2, presentation.EnergyBar.LitCells);
            Assert.AreEqual(new Color32(255, 255, 255, 255), presentation.EnergyBar.FillColor);
            Assert.AreEqual(new Color32(64, 132, 255, 255), presentation.EnergyBar.EmptyColor);
            Assert.AreEqual(
                new Color32(160, 160, 160, 255),
                presentation.EnergyBar.BackgroundColor
            );
            Assert.AreEqual("Energy Consumption 2/3", presentation.EnergyBar.TooltipText);
            Assert.AreEqual(4, presentation.RawResourceBar.CellCount);
            Assert.AreEqual(1, presentation.RawResourceBar.LitCells);
            Assert.AreEqual(new Color32(255, 255, 84, 255), presentation.RawResourceBar.FillColor);
            Assert.AreEqual(new Color32(236, 106, 46, 255), presentation.RawResourceBar.EmptyColor);
            Assert.AreEqual("Raw Materials 1/4", presentation.RawResourceBar.TooltipText);
            Assert.IsTrue(presentation.SupportBar.Visible);
            Assert.AreEqual(0.75f, presentation.SupportBar.FillRatio);
            Assert.AreEqual(
                (Color32)playerTheme.GetPrimaryColor(),
                presentation.SupportBar.FillColor
            );
            Assert.AreEqual(
                (Color32)opposingTheme.GetPrimaryColor(),
                presentation.SupportBar.BackgroundColor
            );
            Assert.AreEqual("Popular Support 75/100", presentation.SupportBar.TooltipText);
            Assert.IsNull(presentation.GalacticInformationTexture);
        }

        [Test]
        public void CreateRenderData_ReservedEnergyAboveCapacity_ShowsExactConsumption()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 2, 0);
            planet.EnergyCapacity = 1;
            planet.AllocatedEnergy = 2;
            planet.AddTestChild(CreateBuilding(BuildingType.Defense));
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.AreEqual(2, data.Planets[0].EnergyBar.LitCells);
            Assert.AreEqual("Energy Consumption 2/1", data.Planets[0].EnergyBar.TooltipText);
        }

        [TestCase(53, 53, 11, 7)]
        [TestCase(1, 2, 16, 2)]
        [TestCase(0, 2, 16, 1)]
        public void CreateRenderData_OversizedResourceBars_PreservesExactUsedCounts(
            int energyCapacity,
            int buildings,
            int rawNodes,
            int mines
        )
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 13, 25);
            planet.EnergyCapacity = energyCapacity;
            planet.NumRawResourceNodes = rawNodes;
            for (int index = 0; index < buildings; index++)
                planet.AddTestChild(
                    CreateBuilding(index < mines ? BuildingType.Mine : BuildingType.Defense)
                );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsTrue(data.Planets[0].UseResourceValues);
            Assert.AreEqual(buildings, data.Planets[0].EnergyBar.LitCells);
            Assert.AreEqual(energyCapacity, data.Planets[0].EnergyBar.CellCount);
            Assert.AreEqual(mines, data.Planets[0].RawResourceBar.LitCells);
        }

        [Test]
        public void CreateRenderData_IdleShipyardFilter_ReturnsEvaluatedMarkerTexture()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 13, 25);
            planet.AddTestChild(
                new Building
                {
                    OwnerInstanceID = _playerFactionId,
                    BuildingType = BuildingType.Shipyard,
                    ProductionType = ManufacturingType.Ship,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );
            FactionTheme playerTheme = _uiContext.GetPlayerFactionTheme();

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None,
                filterMode: GalacticInformationFilterMode.IdleShipyards
            );

            Assert.AreSame(
                _uiContext.GetTexture(playerTheme.GalaxyBackground.PlanetIcons.XL),
                data.Planets[0].GalacticInformationTexture
            );
        }

        [Test]
        public void CreateRenderData_RelocatedHeadquartersInTransit_ShowsOnDestinationPlanet()
        {
            Planet origin = CreatePlanet("origin", _playerFactionId, 13, 25);
            Planet destination = CreatePlanet("destination", _playerFactionId, 21, 34);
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
            _game.AttachNode(_planetSector, _game.GetGalaxyMap());
            _game.AttachNode(origin, _planetSector);
            _game.AttachNode(destination, _planetSector);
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
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, origin, string.Empty),
                new GalaxyMapPlanet(_planetSector, destination, string.Empty)
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsFalse(destination.IsHeadquarters);
            Assert.IsNotNull(headquarters.Movement);
            Assert.IsNull(data.Planets[0].HeadquartersTexture);
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext
                        .GetPlayerFactionTheme()
                        .PlanetOverlayTheme.PlanetSectorHeadquartersImagePath
                ),
                data.Planets[1].HeadquartersTexture
            );
        }

        [Test]
        public void CreateRenderData_OwnedRegimentUnderConstruction_ReturnsDefenseTexture()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            planet.AddTestChild(
                new Regiment
                {
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Building,
                }
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsNotNull(data.Planets[0].DefenseTexture);
        }

        [Test]
        public void CreateRenderData_OwnedDefenseUnderConstruction_ReturnsDefenseTexture()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            Building defense = CreateBuilding(BuildingType.Defense);
            defense.OwnerInstanceID = _playerFactionId;
            defense.ManufacturingStatus = ManufacturingStatus.Building;
            planet.AddTestChild(defense);

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsNotNull(data.Planets[0].DefenseTexture);
        }

        [Test]
        public void CreateRenderData_UncolonizedPlanetWithSupport_HidesSupportBar()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 13, 25);
            planet.IsColonized = false;
            planet.SetFullPopularSupport(_playerFactionId);
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsFalse(data.Planets[0].SupportBar.Visible);
        }

        [Test]
        public void CreateRenderData_PopularSupport_ReturnsSupportedOpposingFactionColor()
        {
            _game
                .GetFactions()
                .Insert(1, new Faction { InstanceID = "SPECTATOR", DisplayName = "Spectator" });
            Planet planet = CreatePlanet("planet", _playerFactionId, 13, 25);
            planet.IsColonized = true;
            planet.PopularSupport[_playerFactionId] = 75;
            planet.PopularSupport[_opposingFactionId] = 25;
            FactionTheme opposingTheme = _uiContext.GetTheme(_opposingFactionId);

            PlanetSectorPlanetRenderData presentation = _projector
                .CreateRenderData(
                    CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                    null,
                    PlanetIcon.None,
                    null,
                    PlanetIcon.None
                )
                .Planets[0];

            Assert.AreEqual(
                (Color32)opposingTheme.GetPrimaryColor(),
                presentation.SupportBar.BackgroundColor
            );
        }

        [Test]
        public void CreateRenderData_UnselectedPlanet_ReturnsNoInteractionState()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                "other",
                PlanetIcon.Facility,
                "other",
                PlanetIcon.Defense
            );

            Assert.AreEqual(PlanetIcon.None, data.Planets[0].SelectedIcon);
            Assert.AreEqual(PlanetIcon.None, data.Planets[0].HoveredIcon);
        }

        [Test]
        public void CreateRenderData_MissionDropPlanetWithoutMission_ReturnsPlayerMissionIcon()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );

            PlanetSectorPlanetRenderData presentation = _projector
                .CreateRenderData(
                    sector,
                    null,
                    PlanetIcon.None,
                    null,
                    PlanetIcon.None,
                    missionDropPlanetInstanceId: planet.InstanceID
                )
                .Planets[0];

            FactionTheme playerTheme = _uiContext.GetPlayerFactionTheme();
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Missions.NormalImagePath
                ),
                presentation.MissionTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Missions.HoverImagePath
                ),
                presentation.MissionPressedTexture
            );
        }

        [TestCase(DefenseWindowItemKind.Officer)]
        [TestCase(DefenseWindowItemKind.SpecialForces)]
        [TestCase(DefenseWindowItemKind.Regiment)]
        [TestCase(DefenseWindowItemKind.Starfighter)]
        [TestCase(DefenseWindowItemKind.Shield)]
        [TestCase(DefenseWindowItemKind.Battery)]
        public void CreateRenderData_ActiveDefenseItem_ReturnsDefenseOverlay(
            DefenseWindowItemKind itemKind
        )
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            IMovable item = CreateDefenseWindowItem(itemKind);
            planet.AddTestChild((ISceneNode)item);
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsNotNull(data.Planets[0].DefenseTexture);
            Assert.IsNotNull(data.Planets[0].DefensePressedTexture);
        }

        [TestCase(DefenseWindowItemKind.Officer)]
        [TestCase(DefenseWindowItemKind.SpecialForces)]
        [TestCase(DefenseWindowItemKind.Regiment)]
        [TestCase(DefenseWindowItemKind.Starfighter)]
        [TestCase(DefenseWindowItemKind.Shield)]
        [TestCase(DefenseWindowItemKind.Battery)]
        public void CreateRenderData_UnitMovesToEmptyPlanet_ReturnsDefenseOverlay(
            DefenseWindowItemKind itemKind
        )
        {
            Planet origin = CreatePlanet("origin", _playerFactionId, 10, 20);
            Planet destination = CreatePlanet("destination", _playerFactionId, 20, 30);
            origin.IsColonized = true;
            destination.IsColonized = true;
            origin.EnergyCapacity = 1;
            destination.EnergyCapacity = 1;
            IMovable item = CreateDefenseWindowItem(itemKind);
            _game.AttachNode(_planetSector, _game.GetGalaxyMap());
            _game.AttachNode(origin, _planetSector);
            _game.AttachNode(destination, _planetSector);
            using GameSession session = TestGameData.CreateSession(_game);

            MoveDefenseWindowItem(session, item, origin, destination);
            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                CreateSector(
                    new GalaxyMapPlanet(_planetSector, origin, string.Empty),
                    new GalaxyMapPlanet(_planetSector, destination, string.Empty)
                ),
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.AreSame(destination, item.GetParent());
            Assert.IsNotNull(item.Movement);
            Assert.IsNull(data.Planets[0].DefenseTexture);
            Assert.IsNotNull(data.Planets[1].DefenseTexture);
            Assert.IsNotNull(data.Planets[1].DefensePressedTexture);
        }

        [TestCase(DefenseWindowItemKind.Officer)]
        [TestCase(DefenseWindowItemKind.SpecialForces)]
        [TestCase(DefenseWindowItemKind.Regiment)]
        [TestCase(DefenseWindowItemKind.Starfighter)]
        [TestCase(DefenseWindowItemKind.Shield)]
        [TestCase(DefenseWindowItemKind.Battery)]
        public void CreateRenderData_InactiveDefenseItem_ReturnsNoDefenseOverlay(
            DefenseWindowItemKind itemKind
        )
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            IMovable item = CreateDefenseWindowItem(itemKind);
            item.IsEnabled = false;
            planet.AddTestChild((ISceneNode)item);

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsNull(data.Planets[0].DefenseTexture);
            Assert.IsNull(data.Planets[0].DefensePressedTexture);
        }

        [Test]
        public void CreateRenderData_CapturedInjuredEnemyOfficer_ReturnsDefenseOverlay()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            planet.AddTestChild(
                new Officer
                {
                    OwnerInstanceID = _opposingFactionId,
                    IsCaptured = true,
                    InjuryPoints = 1,
                }
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsNotNull(data.Planets[0].DefenseTexture);
            Assert.IsNotNull(data.Planets[0].DefensePressedTexture);
        }

        [Test]
        public void CreateRenderData_UprisingPlanet_ReturnsUprisingAndMissionOverlays()
        {
            Planet planet = CreatePlanet("planet", _opposingFactionId, 10, 20);
            planet.IsInUprising = true;
            planet.AddTestChild(CreateAssignedMission(_opposingFactionId));
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );
            FactionTheme opposingTheme = _uiContext.GetTheme(_opposingFactionId);

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.AreSame(
                _uiContext.GetTexture(
                    opposingTheme.PlanetOverlayTheme.PlanetSectorUprisingImagePath
                ),
                data.Planets[0].UprisingTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    opposingTheme.PlanetOverlayTheme.PlanetOverlayIcons.Missions.NormalImagePath
                ),
                data.Planets[0].MissionTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    opposingTheme.PlanetOverlayTheme.PlanetOverlayIcons.Missions.HoverImagePath
                ),
                data.Planets[0].MissionPressedTexture
            );
        }

        [Test]
        public void CreateRenderData_NeutralUprisingPlanet_ReturnsNoUprisingOverlay()
        {
            Planet planet = CreatePlanet("planet", null, 10, 20);
            planet.IsInUprising = true;

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.IsNull(data.Planets[0].UprisingTexture);
        }

        [Test]
        public void CreateRenderData_NeutralPlanet_ReturnsNeutralFacilityAndDefenseTextures()
        {
            Planet planet = CreatePlanet("planet", null, 10, 20);
            planet.AddTestChild(CreateBuilding(BuildingType.Mine));
            planet.AddTestChild(CreateBuilding(BuildingType.Defense));
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );
            FactionTheme neutralTheme = _uiContext.GetTheme(null);

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            PlanetSectorPlanetRenderData presentation = data.Planets[0];
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    neutralTheme.PlanetOverlayTheme.PlanetOverlayIcons.Buildings.NormalImagePath
                ),
                presentation.FacilityTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    neutralTheme.PlanetOverlayTheme.PlanetOverlayIcons.Buildings.HoverImagePath
                ),
                presentation.FacilityPressedTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    neutralTheme.PlanetOverlayTheme.PlanetOverlayIcons.Defenses.NormalImagePath
                ),
                presentation.DefenseTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    neutralTheme.PlanetOverlayTheme.PlanetOverlayIcons.Defenses.HoverImagePath
                ),
                presentation.DefensePressedTexture
            );
            Assert.IsNull(presentation.FleetTexture);
            Assert.IsNull(presentation.FleetPressedTexture);
            Assert.IsNull(presentation.MissionTexture);
            Assert.IsNull(presentation.MissionPressedTexture);
        }

        [Test]
        public void CreateRenderData_UnexploredPlanet_ReturnsHiddenDetails()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            planet.IsUnexploredView = true;
            planet.IsInUprising = true;
            planet.IsHeadquarters = true;
            planet.EnergyCapacity = 3;
            planet.NumRawResourceNodes = 4;
            planet.PopularSupport[_playerFactionId] = 100;
            planet.AddTestChild(CreateBuilding(BuildingType.Mine));
            planet.AddTestChild(new Regiment());
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            PlanetSectorPlanetRenderData presentation = data.Planets[0];
            Assert.IsNull(presentation.FacilityTexture);
            Assert.IsNull(presentation.FacilityPressedTexture);
            Assert.IsNull(presentation.DefenseTexture);
            Assert.IsNull(presentation.DefensePressedTexture);
            Assert.IsNull(presentation.HeadquartersTexture);
            Assert.IsNull(presentation.UprisingTexture);
            Assert.IsFalse(presentation.EnergyBar.Visible);
            Assert.IsFalse(presentation.RawResourceBar.Visible);
            Assert.IsFalse(presentation.SupportBar.Visible);
            Assert.IsEmpty(presentation.EnergyBar.TooltipText);
            Assert.IsEmpty(presentation.RawResourceBar.TooltipText);
            Assert.IsEmpty(presentation.SupportBar.TooltipText);
        }

        [Test]
        public void CreateRenderData_UnexploredMissionDropPlanet_ReturnsOnlyMissionAffordance()
        {
            Planet planet = CreatePlanet("planet", _opposingFactionId, 10, 20);
            planet.IsUnexploredView = true;
            planet.IsInUprising = true;
            planet.IsHeadquarters = true;
            planet.AddTestChild(CreateBuilding(BuildingType.Mine));
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );

            PlanetSectorPlanetRenderData presentation = _projector
                .CreateRenderData(
                    sector,
                    null,
                    PlanetIcon.None,
                    null,
                    PlanetIcon.None,
                    missionDropPlanetInstanceId: planet.InstanceID
                )
                .Planets[0];

            FactionTheme playerTheme = _uiContext.GetPlayerFactionTheme();
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Missions.NormalImagePath
                ),
                presentation.MissionTexture
            );
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    playerTheme.PlanetOverlayTheme.PlanetOverlayIcons.Missions.HoverImagePath
                ),
                presentation.MissionPressedTexture
            );
            Assert.IsNull(presentation.FacilityTexture);
            Assert.IsNull(presentation.DefenseTexture);
            Assert.IsNull(presentation.HeadquartersTexture);
            Assert.IsNull(presentation.UprisingTexture);
            Assert.IsFalse(presentation.EnergyBar.Visible);
            Assert.IsFalse(presentation.RawResourceBar.Visible);
            Assert.IsFalse(presentation.SupportBar.Visible);
        }

        [Test]
        public void CreateRenderData_EmptyCapacities_ReturnsContinuousEmptyBars()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, planet, string.Empty)
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            PlanetSectorPlanetRenderData presentation = data.Planets[0];
            Assert.IsTrue(presentation.EnergyBar.Visible);
            Assert.AreEqual(0, presentation.EnergyBar.CellCount);
            Assert.AreEqual(1f, presentation.EnergyBar.FillRatio);
            Assert.AreEqual(new Color32(0, 0, 255, 255), presentation.EnergyBar.FillColor);
            Assert.AreEqual("Energy Consumption 0/0", presentation.EnergyBar.TooltipText);
            Assert.IsTrue(presentation.RawResourceBar.Visible);
            Assert.AreEqual(0, presentation.RawResourceBar.CellCount);
            Assert.AreEqual(1f, presentation.RawResourceBar.FillRatio);
            Assert.AreEqual(new Color32(236, 106, 46, 255), presentation.RawResourceBar.FillColor);
            Assert.AreEqual("Raw Materials 0/0", presentation.RawResourceBar.TooltipText);
            Assert.IsFalse(presentation.SupportBar.Visible);
            Assert.IsEmpty(presentation.SupportBar.TooltipText);
        }

        [Test]
        public void CreateRenderData_DestroyedPlanet_HidesSurfaceDetailsAndUsesDestroyedTexture()
        {
            Planet planet = CreatePlanet("planet", _playerFactionId, 10, 20);
            planet.IsColonized = true;
            planet.EnergyCapacity = 8;
            planet.NumRawResourceNodes = 5;
            planet.PopularSupport[_playerFactionId] = 100;
            planet.IsHeadquarters = true;
            planet.IsInUprising = true;
            foreach (BuildingType type in new[] { BuildingType.Mine, BuildingType.Defense })
            {
                Building building = CreateBuilding(type);
                building.OwnerInstanceID = _playerFactionId;
                planet.AddChild(building);
            }
            planet.IsDestroyed = true;
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(
                    _planetSector,
                    planet,
                    _uiContext.GetPlayerFactionTheme().GalaxyBackground.ImagePath
                )
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetPlayerFactionTheme().GalaxyBackground.DestroyedPlanetIconPath
                ),
                data.Planets[0].PlanetTexture
            );
            PlanetSectorPlanetRenderData presentation = data.Planets[0];
            Assert.IsFalse(presentation.EnergyBar.Visible);
            Assert.IsFalse(presentation.RawResourceBar.Visible);
            Assert.IsFalse(presentation.SupportBar.Visible);
            Assert.IsEmpty(presentation.EnergyBar.TooltipText);
            Assert.IsEmpty(presentation.RawResourceBar.TooltipText);
            Assert.IsEmpty(presentation.SupportBar.TooltipText);
            Assert.IsNull(presentation.FacilityTexture);
            Assert.IsNull(presentation.DefenseTexture);
            Assert.IsNull(presentation.HeadquartersTexture);
            Assert.IsNull(presentation.UprisingTexture);
            Assert.AreEqual(
                (Color32)_uiContext.GetTheme(null).GetPrimaryColor(),
                presentation.NameColor
            );
        }

        [Test]
        public void CreateRenderData_NullPlanet_ReturnsSectorRelativePlaceholder()
        {
            GalaxyMapSector sector = CreateSector(
                new GalaxyMapPlanet(_planetSector, null, string.Empty)
            );

            PlanetSectorWindowRenderData data = _projector.CreateRenderData(
                sector,
                null,
                PlanetIcon.None,
                null,
                PlanetIcon.None
            );

            Assert.AreEqual(1, data.Planets.Count);
            Assert.AreEqual(string.Empty, data.Planets[0].Name);
            Assert.AreEqual(new Vector2Int(-10, -20), data.Planets[0].GalaxyOffset);
            Assert.IsNull(data.Planets[0].PlanetTexture);
            Assert.IsNull(data.Planets[0].UprisingTexture);
            Assert.IsNull(data.Planets[0].FacilityTexture);
            Assert.IsNull(data.Planets[0].DefenseTexture);
            Assert.IsNull(data.Planets[0].FleetTexture);
            Assert.IsNull(data.Planets[0].MissionTexture);
        }

        /// <summary>
        /// Creates building.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <returns>The created building.</returns>
        private static Building CreateBuilding(BuildingType type)
        {
            return new Building
            {
                BuildingType = type,
                ShieldStrength = type == BuildingType.Defense ? 1 : 0,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        /// <summary>
        /// Creates one active item represented by the Defense window.
        /// </summary>
        /// <param name="itemKind">The Defense-window item category to create.</param>
        /// <returns>The configured item.</returns>
        private static IMovable CreateDefenseWindowItem(DefenseWindowItemKind itemKind)
        {
            return itemKind switch
            {
                DefenseWindowItemKind.Officer => new Officer
                {
                    InstanceID = "officer",
                    OwnerInstanceID = _playerFactionId,
                },
                DefenseWindowItemKind.SpecialForces => new SpecialForces
                {
                    InstanceID = "special-forces",
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                DefenseWindowItemKind.Regiment => new Regiment
                {
                    InstanceID = "regiment",
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                DefenseWindowItemKind.Starfighter => new Starfighter
                {
                    InstanceID = "starfighter",
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                DefenseWindowItemKind.Shield => new Building
                {
                    InstanceID = "shield",
                    OwnerInstanceID = _playerFactionId,
                    BuildingType = BuildingType.Defense,
                    ShieldStrength = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                DefenseWindowItemKind.Battery => new Building
                {
                    InstanceID = "battery",
                    OwnerInstanceID = _playerFactionId,
                    BuildingType = BuildingType.Weapon,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _ => throw new ArgumentOutOfRangeException(nameof(itemKind), itemKind, null),
            };
        }

        /// <summary>
        /// Starts transit for one Defense-window item using its normal movement path.
        /// </summary>
        /// <param name="session">The active game session.</param>
        /// <param name="item">The item to move.</param>
        /// <param name="origin">The item's origin planet.</param>
        /// <param name="destination">The item's destination planet.</param>
        private void MoveDefenseWindowItem(
            GameSession session,
            IMovable item,
            Planet origin,
            Planet destination
        )
        {
            MovementCommands commands = session.GetService<MovementCommands>();
            if (item is Building building)
            {
                building.ManufacturingStatus = ManufacturingStatus.Delivering;
                _game.AttachNode(building, destination);
                commands.RequestMove(building, destination, origin);
                return;
            }

            _game.AttachNode((ISceneNode)item, origin);
            commands.RequestMove(item, destination);
        }

        [TestCase(0, null)]
        [TestCase(1, "Pack/alliance-shipyard-1")]
        [TestCase(4, "Pack/alliance-shipyard-1")]
        [TestCase(5, "Pack/alliance-shipyard-2")]
        [TestCase(9, "Pack/alliance-shipyard-2")]
        [TestCase(10, "Pack/alliance-shipyard-3")]
        [TestCase(12, "Pack/alliance-shipyard-3")]
        public void CreateRenderData_CompletedShipyardCounts_SelectExpectedOverlayTier(
            int shipyardCount,
            string expectedPath
        )
        {
            Dictionary<string, Texture2D> textures = new(StringComparer.Ordinal);
            try
            {
                UIContext context = CreateShipyardOverlayContext(
                    textures,
                    new PlanetShipyardOverlayTheme
                    {
                        Level1ImagePath = "Pack/alliance-shipyard-1",
                        Level2ImagePath = "Pack/alliance-shipyard-2",
                        Level3ImagePath = "Pack/alliance-shipyard-3",
                    },
                    neutralOverlays: null
                );
                Planet planet = CreatePlanet("kuat", _playerFactionId, 13, 25);
                planet.IsColonized = true;
                planet.EnergyCapacity = 20;
                for (int i = 0; i < shipyardCount; i++)
                {
                    Building shipyard = new Building
                    {
                        InstanceID = $"yard-{i}",
                        OwnerInstanceID = _playerFactionId,
                        BuildingType = BuildingType.Shipyard,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    };
                    _game.AttachNode(shipyard, planet);
                }

                PlanetSectorWindowRenderData data = new PlanetSectorWindowProjector(() =>
                    context
                ).CreateRenderData(
                    CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                    null,
                    PlanetIcon.None,
                    null,
                    PlanetIcon.None
                );

                Texture2D expected = expectedPath == null ? null : textures[expectedPath];
                Assert.AreSame(expected, data.Planets.Single().ShipyardTexture);
            }
            finally
            {
                foreach (Texture2D texture in textures.Values)
                    UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void CreateRenderData_BuildingOrDeliveringShipyards_AreExcludedFromOverlayTier()
        {
            Dictionary<string, Texture2D> textures = new(StringComparer.Ordinal);
            try
            {
                UIContext context = CreateShipyardOverlayContext(
                    textures,
                    new PlanetShipyardOverlayTheme
                    {
                        Level1ImagePath = "Pack/alliance-shipyard-1",
                        Level2ImagePath = "Pack/alliance-shipyard-2",
                        Level3ImagePath = "Pack/alliance-shipyard-3",
                    },
                    neutralOverlays: null
                );
                Planet planet = CreatePlanet("kuat", _playerFactionId, 13, 25);
                planet.IsColonized = true;
                planet.EnergyCapacity = 20;
                for (int i = 0; i < 4; i++)
                {
                    _game.AttachNode(
                        new Building
                        {
                            InstanceID = $"complete-{i}",
                            OwnerInstanceID = _playerFactionId,
                            BuildingType = BuildingType.Shipyard,
                            ManufacturingStatus = ManufacturingStatus.Complete,
                        },
                        planet
                    );
                }
                _game.AttachNode(
                    new Building
                    {
                        InstanceID = "building",
                        OwnerInstanceID = _playerFactionId,
                        BuildingType = BuildingType.Shipyard,
                        ManufacturingStatus = ManufacturingStatus.Building,
                    },
                    planet
                );
                _game.AttachNode(
                    new Building
                    {
                        InstanceID = "delivering",
                        OwnerInstanceID = _playerFactionId,
                        BuildingType = BuildingType.Shipyard,
                        ManufacturingStatus = ManufacturingStatus.Delivering,
                        Movement = TestMovement.Create(transitTicks: 5),
                    },
                    planet
                );

                PlanetSectorWindowRenderData data = new PlanetSectorWindowProjector(() =>
                    context
                ).CreateRenderData(
                    CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                    null,
                    PlanetIcon.None,
                    null,
                    PlanetIcon.None
                );

                Assert.AreSame(
                    textures["Pack/alliance-shipyard-1"],
                    data.Planets.Single().ShipyardTexture
                );
            }
            finally
            {
                foreach (Texture2D texture in textures.Values)
                    UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void CreateRenderData_UnexploredOrDestroyedPlanet_HidesShipyardOverlay(
            bool unexplored,
            bool destroyed
        )
        {
            Dictionary<string, Texture2D> textures = new(StringComparer.Ordinal);
            try
            {
                UIContext context = CreateShipyardOverlayContext(
                    textures,
                    new PlanetShipyardOverlayTheme
                    {
                        Level1ImagePath = "Pack/alliance-shipyard-1",
                        Level2ImagePath = "Pack/alliance-shipyard-2",
                        Level3ImagePath = "Pack/alliance-shipyard-3",
                    },
                    neutralOverlays: null
                );
                Planet planet = CreatePlanet("kuat", _playerFactionId, 13, 25);
                planet.IsColonized = true;
                planet.EnergyCapacity = 20;
                _game.AttachNode(
                    new Building
                    {
                        InstanceID = "yard",
                        OwnerInstanceID = _playerFactionId,
                        BuildingType = BuildingType.Shipyard,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    planet
                );
                planet.IsUnexploredView = unexplored;
                planet.IsDestroyed = destroyed;

                PlanetSectorWindowRenderData data = new PlanetSectorWindowProjector(() =>
                    context
                ).CreateRenderData(
                    CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                    null,
                    PlanetIcon.None,
                    null,
                    PlanetIcon.None
                );

                Assert.IsNull(data.Planets.Single().ShipyardTexture);
            }
            finally
            {
                foreach (Texture2D texture in textures.Values)
                    UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [TestCase(null)]
        [TestCase(_opposingFactionId)]
        public void CreateRenderData_PlanetWithoutFactionShipyardOverlays_FallsBackToNeutralTheme(
            string ownerFactionId
        )
        {
            Dictionary<string, Texture2D> textures = new(StringComparer.Ordinal);
            try
            {
                UIContext context = CreateShipyardOverlayContext(
                    textures,
                    playerOverlays: null,
                    neutralOverlays: new PlanetShipyardOverlayTheme
                    {
                        Level1ImagePath = "Pack/neutral-shipyard-1",
                        Level2ImagePath = "Pack/neutral-shipyard-2",
                        Level3ImagePath = "Pack/neutral-shipyard-3",
                    }
                );
                Planet planet = CreatePlanet("kuat", ownerFactionId, 13, 25);
                planet.IsColonized = true;
                planet.EnergyCapacity = 20;
                for (int i = 0; i < 6; i++)
                {
                    _game.AttachNode(
                        new Building
                        {
                            InstanceID = $"yard-{i}",
                            OwnerInstanceID = ownerFactionId,
                            BuildingType = BuildingType.Shipyard,
                            ManufacturingStatus = ManufacturingStatus.Complete,
                        },
                        planet
                    );
                }

                PlanetSectorWindowRenderData data = new PlanetSectorWindowProjector(() =>
                    context
                ).CreateRenderData(
                    CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                    null,
                    PlanetIcon.None,
                    null,
                    PlanetIcon.None
                );

                Assert.AreSame(
                    textures["Pack/neutral-shipyard-2"],
                    data.Planets.Single().ShipyardTexture
                );
            }
            finally
            {
                foreach (Texture2D texture in textures.Values)
                    UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void CreateRenderData_PartialShipyardOverlayConfig_FallsBackToLowerConfiguredTier()
        {
            Dictionary<string, Texture2D> textures = new(StringComparer.Ordinal);
            try
            {
                UIContext context = CreateShipyardOverlayContext(
                    textures,
                    new PlanetShipyardOverlayTheme { Level1ImagePath = "Pack/alliance-shipyard-1" },
                    neutralOverlays: null
                );
                Planet planet = CreatePlanet("kuat", _playerFactionId, 13, 25);
                planet.IsColonized = true;
                planet.EnergyCapacity = 20;
                for (int i = 0; i < 10; i++)
                {
                    _game.AttachNode(
                        new Building
                        {
                            InstanceID = $"yard-{i}",
                            OwnerInstanceID = _playerFactionId,
                            BuildingType = BuildingType.Shipyard,
                            ManufacturingStatus = ManufacturingStatus.Complete,
                        },
                        planet
                    );
                }

                PlanetSectorWindowRenderData data = new PlanetSectorWindowProjector(() =>
                    context
                ).CreateRenderData(
                    CreateSector(new GalaxyMapPlanet(_planetSector, planet, string.Empty)),
                    null,
                    PlanetIcon.None,
                    null,
                    PlanetIcon.None
                );

                Assert.AreSame(
                    textures["Pack/alliance-shipyard-1"],
                    data.Planets.Single().ShipyardTexture
                );
            }
            finally
            {
                foreach (Texture2D texture in textures.Values)
                    UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        /// Creates a UI context configured with faction and neutral shipyard overlay textures.
        /// </summary>
        /// <param name="textures">The dictionary tracking created test textures.</param>
        /// <param name="playerOverlays">The player faction's shipyard overlay theme.</param>
        /// <param name="neutralOverlays">The neutral theme's shipyard overlay theme.</param>
        /// <returns>The configured UI context.</returns>
        private UIContext CreateShipyardOverlayContext(
            IDictionary<string, Texture2D> textures,
            PlanetShipyardOverlayTheme playerOverlays,
            PlanetShipyardOverlayTheme neutralOverlays
        )
        {
            FactionThemes themes = new FactionThemes
            {
                new FactionTheme
                {
                    FactionInstanceID = "DEFAULT",
                    PlanetOverlayTheme = new PlanetOverlayTheme
                    {
                        PlanetSectorShipyardOverlays = neutralOverlays,
                    },
                },
                new FactionTheme
                {
                    FactionInstanceID = _playerFactionId,
                    PlanetOverlayTheme = new PlanetOverlayTheme
                    {
                        PlanetSectorShipyardOverlays = playerOverlays,
                    },
                },
                new FactionTheme
                {
                    FactionInstanceID = _opposingFactionId,
                    PlanetOverlayTheme = new PlanetOverlayTheme(),
                },
            };
            return new UIContext(
                _game,
                new FactionThemeLibrary(themes),
                new Rebellion.Game.Encyclopedia.EncyclopediaCatalog(
                    Array.Empty<Rebellion.Game.Encyclopedia.EncyclopediaEntry>()
                ),
                address =>
                {
                    if (!textures.TryGetValue(address, out Texture2D texture))
                    {
                        texture = new Texture2D(16, 16) { name = address };
                        textures[address] = texture;
                    }
                    return texture;
                }
            );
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
                DisplayName = "Corellia",
                OwnerInstanceID = ownerInstanceId,
                PositionX = positionX,
                PositionY = positionY,
            };
        }

        /// <summary>
        /// Creates sector.
        /// </summary>
        /// <param name="planets">The planets.</param>
        /// <returns>The created sector.</returns>
        private GalaxyMapSector CreateSector(params GalaxyMapPlanet[] planets)
        {
            return new GalaxyMapSector(_planetSector, planets);
        }

        /// <summary>
        /// Creates a mission with an officer assigned to it.
        /// </summary>
        /// <param name="factionId">The officer and mission faction.</param>
        /// <returns>The populated mission.</returns>
        private static TestMission CreateAssignedMission(string factionId)
        {
            TestMission mission = new(factionId) { InstanceID = factionId + "-mission" };
            Officer officer = new()
            {
                InstanceID = factionId + "-officer",
                OwnerInstanceID = factionId,
            };
            officer.SetParent(mission);
            mission.AddChild(officer);
            return mission;
        }

        private sealed class TestMission : Mission
        {
            /// <summary>
            /// Creates an empty test mission copy.
            /// </summary>
            /// <returns>An empty test mission.</returns>
            protected override BaseSceneNode CreateNodeCopy() => new TestMission(null);

            /// <summary>
            /// Initializes a new instance of the TestMission class.
            /// </summary>
            /// <param name="ownerInstanceId">The owner instance id.</param>
            public TestMission(string ownerInstanceId)
            {
                OwnerInstanceID = ownerInstanceId;
            }

            /// <summary>
            /// Checks whether the repeat after completion condition is met.
            /// </summary>
            /// <param name="game">The game.</param>
            /// <returns>True when the repeat after completion condition is met; otherwise false.</returns>
            public override bool ShouldRepeatAfterCompletion(GameRoot game)
            {
                return false;
            }
        }

        public enum DefenseWindowItemKind
        {
            Officer,
            SpecialForces,
            Regiment,
            Starfighter,
            Shield,
            Battery,
        }
    }
}
