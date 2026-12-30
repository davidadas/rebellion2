using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Status
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class StrategyStatusInfoBuilderTests
    {
        private const string _ownerId = "owner";
        private const string _opponentId = "opponent";

        private GameRoot _game;
        private GalaxyPlanetSector _planetSector;
        private Planet _planet;
        private GalaxyMapPlanet _mapPlanet;
        private GalaxyMapSector _sector;
        private StrategyStatusInfoBuilder _builder;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _game.CurrentTick = 100;
            _game.GetFactions().Add(new Faction { InstanceID = _ownerId });
            _game.GetFactions().Add(new Faction { InstanceID = _opponentId });
            _game.Summary.PlayerFactionID = _ownerId;
            _game.SetFactionController(_ownerId, "PLAYER1", PlayerControllerType.Human);

            _planetSector = new GalaxyPlanetSector
            {
                InstanceID = "sector",
                DisplayName = "Core Sector",
            };
            _planet = new Planet
            {
                InstanceID = "planet",
                DisplayName = "Corellia",
                OwnerInstanceID = _ownerId,
                IsColonized = true,
                EnergyCapacity = 12,
            };
            _planet.SetPopularSupport(_ownerId, 63);
            _game.AttachNode(_planetSector, _game.GetGalaxyMap());
            _game.AttachNode(_planet, _planetSector);

            _mapPlanet = new GalaxyMapPlanet(_planetSector, _planet, "planet/icon");
            _sector = new GalaxyMapSector(_planetSector, new[] { _mapPlanet });
            _builder = CreateBuilder(_game, _sector);
        }

        [Test]
        public void Constructor_NullSectors_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyStatusInfoBuilder(null, _ => null, _ownerId, 0, null)
            );
        }

        [Test]
        public void Constructor_NullNodeResolver_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new StrategyStatusInfoBuilder(
                    Array.Empty<GalaxyMapSector>(),
                    null,
                    _ownerId,
                    0,
                    null
                )
            );
        }

        [Test]
        public void Build_NullTarget_ReturnsNull()
        {
            StrategyStatusInfo info = _builder.Build(null);

            Assert.IsNull(info);
        }

        [Test]
        public void Build_UnsupportedItemWithoutPlanet_ReturnsNull()
        {
            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(null, _game.GetGalaxyMap())
            );

            Assert.IsNull(info);
        }

        [Test]
        public void Build_Planet_ReturnsPlanetStatus()
        {
            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, _planet));

            Assert.AreEqual(_ownerId, info.OwnerFactionId);
            Assert.AreEqual("Planet Status", info.Header);
            Assert.AreEqual("Corellia", info.Label);
            Assert.IsTrue(info.CenterImage);
            CollectionAssert.AreEqual(new[] { _planet }, info.ImageItems);
            CollectionAssert.AreEqual(
                new[]
                {
                    "Location:|Core Sector",
                    "Status:|Active",
                    "General:|Not Assigned",
                    "Commander:|Not Assigned",
                    "Popular Support:|63",
                    "Energy:|12",
                },
                info.Rows.Select(row => row.Left + "|" + row.Right)
            );
        }

        [Test]
        public void Build_PlanetWithReservedEnergy_ReturnsUnreservedEnergy()
        {
            _planet.EnergyCapacity = 3;
            _planet.AllocatedEnergy = 2;

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, _planet));

            Assert.AreEqual("1", info.Rows.Single(row => row.Left == "Energy:").Right);
        }

        [Test]
        public void Build_DestroyedPlanet_HidesOperationalStatusRows()
        {
            _planet.IsDestroyed = true;

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, _planet));

            CollectionAssert.AreEqual(
                new[] { "Location:|Core Sector", "Status:|Destroyed" },
                info.Rows.Select(row => row.Left + "|" + row.Right)
            );
        }

        [Test]
        public void Build_Planet_ReturnsSystemCommandersButExcludesOrbitingFleetCommanders()
        {
            Officer systemGeneral = EntityFactory.CreateOfficer("system-general", _ownerId);
            systemGeneral.DisplayName = "Carlist Rieekan";
            systemGeneral.CurrentRank = OfficerRank.General;
            _game.AttachNode(systemGeneral, _planet);
            GameFleet fleet = new GameFleet { InstanceID = "fleet", OwnerInstanceID = _ownerId };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer fleetCommander = EntityFactory.CreateOfficer("fleet-commander", _ownerId);
            fleetCommander.DisplayName = "Wedge Antilles";
            fleetCommander.CurrentRank = OfficerRank.Commander;
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(ship, fleet);
            _game.AttachNode(fleetCommander, ship);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, _planet));

            Assert.AreEqual(
                "General Rieekan",
                info.Rows.Single(row => row.Left == "General:").Right
            );
            Assert.AreEqual(
                "Not Assigned",
                info.Rows.Single(row => row.Left == "Commander:").Right
            );
        }

        [Test]
        public void Build_PlanetTargetWithoutItem_ReturnsPlanetStatus()
        {
            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, null));

            Assert.AreEqual("Planet Status", info.Header);
            Assert.AreEqual("Corellia", info.Label);
            CollectionAssert.AreEqual(new[] { _planet }, info.ImageItems);
        }

        [Test]
        public void Build_PlanetReceivingRelocatedHeadquarters_ReturnsHeadquartersEta()
        {
            Faction player = _game.GetFactionByOwnerInstanceID(_ownerId);
            player.HQInstanceID = "origin";
            player.Settings = new FactionSettings
            {
                Headquarters = new HeadquartersSettings { IsMobile = true },
            };
            Planet origin = new Planet
            {
                InstanceID = "origin",
                DisplayName = "Origin",
                OwnerInstanceID = _ownerId,
                IsColonized = true,
                IsHeadquarters = true,
                EnergyCapacity = 1,
                PositionX = 100,
            };
            _game.AttachNode(origin, _planetSector);
            Building headquarters = new Building
            {
                InstanceID = "headquarters",
                OwnerInstanceID = _ownerId,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(headquarters, origin);
            GameSession session = TestContent.CreateGameSession(_game);
            Assert.IsTrue(
                session.GetService<HeadquartersCommands>().TryRelocate(headquarters, _planet)
            );

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, _planet));

            StrategyStatusRow eta = info.Rows.Single(row => row.Left == "Headquarters ETA:");
            Assert.AreEqual(
                $"Day {_game.CurrentTick + headquarters.Movement.TicksRemaining()}",
                eta.Right
            );
        }

        [Test]
        public void Build_NeutralPlanet_ReturnsNeutralStatus()
        {
            Planet neutralPlanet = new Planet
            {
                InstanceID = "neutral-planet",
                DisplayName = "Neutral World",
                EnergyCapacity = 4,
            };
            _game.AttachNode(neutralPlanet, _planetSector);
            GalaxyMapPlanet mapPlanet = new GalaxyMapPlanet(
                _planetSector,
                neutralPlanet,
                string.Empty
            );

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(mapPlanet, neutralPlanet)
            );

            Assert.IsNull(info.OwnerFactionId);
            Assert.AreEqual("Neutral", info.Rows.Single(row => row.Left == "Status:").Right);
            Assert.AreEqual("0", info.Rows.Single(row => row.Left == "Popular Support:").Right);
        }

        [Test]
        public void Build_ManufacturingLaneWithoutFacility_ReturnsNoFacilitiesStatus()
        {
            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, null, ManufacturingType.Ship)
            );

            Assert.AreEqual("Ship Construction", info.Header);
            Assert.AreEqual("Shipyards", info.Label);
            Assert.IsTrue(info.CenterImage);
            CollectionAssert.AreEqual(new[] { StatusWindowImage.Shipyard }, info.Images);
            CollectionAssert.AreEqual(
                new[] { "Location:|Corellia", "Status:|No Facilities" },
                info.Rows.Select(row => row.Left + "|" + row.Right)
            );
        }

        [Test]
        public void Build_IdleTroopManufacturingLane_ReturnsIdleTrainingStatus()
        {
            AttachBuilding(
                new Building
                {
                    InstanceID = "training-facility",
                    DisplayName = "Training Facility",
                    OwnerInstanceID = _ownerId,
                    BuildingType = BuildingType.TrainingFacility,
                    ProductionType = ManufacturingType.Troop,
                    ProcessRate = 2,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, null, ManufacturingType.Troop)
            );

            Assert.AreEqual("Troops in Training", info.Header);
            Assert.AreEqual("Training Facilities", info.Label);
            CollectionAssert.AreEqual(new[] { StatusWindowImage.Training }, info.Images);
            Assert.AreEqual("Idle", info.Rows.Single(row => row.Left == "Status:").Right);
            Assert.IsFalse(info.Rows.Any(row => row.Left == "Items to Build:"));
        }

        [Test]
        public void Build_QueuedBuildingManufacturingLane_ReturnsQueueCompletionStatus()
        {
            AttachBuilding(
                new Building
                {
                    InstanceID = "construction-facility",
                    DisplayName = "Construction Yard",
                    OwnerInstanceID = _ownerId,
                    BuildingType = BuildingType.ConstructionFacility,
                    ProductionType = ManufacturingType.Building,
                    ProcessRate = 2,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );
            _planet.ManufacturingQueue[ManufacturingType.Building] = new List<IManufacturable>
            {
                new Building
                {
                    OwnerInstanceID = _ownerId,
                    ConstructionCost = 25,
                    ManufacturingProgress = 5,
                },
            };

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, null, ManufacturingType.Building)
            );

            Assert.AreEqual("Facilities Under Construction", info.Header);
            Assert.AreEqual("Construction Yards", info.Label);
            CollectionAssert.AreEqual(new[] { StatusWindowImage.Construction }, info.Images);
            Assert.AreEqual("Building", info.Rows.Single(row => row.Left == "Status:").Right);
            Assert.AreEqual("1", info.Rows.Single(row => row.Left == "Items to Build:").Right);
            Assert.AreEqual(
                "140",
                info.Rows.Single(row => row.Left == "Estimated Day of Completion:").Right
            );
        }

        [Test]
        public void Build_QueuedTroopManufacturingLane_ReturnsTrainingStatus()
        {
            AttachBuilding(
                new Building
                {
                    InstanceID = "training-facility",
                    DisplayName = "Training Facility",
                    OwnerInstanceID = _ownerId,
                    BuildingType = BuildingType.TrainingFacility,
                    ProductionType = ManufacturingType.Troop,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );
            _planet.ManufacturingQueue[ManufacturingType.Troop] = new List<IManufacturable>
            {
                new Regiment { OwnerInstanceID = _ownerId, ConstructionCost = 3 },
            };

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, null, ManufacturingType.Troop)
            );

            Assert.AreEqual("Training", info.Rows.Single(row => row.Left == "Status:").Right);
            Assert.AreEqual(
                "103",
                info.Rows.Single(row => row.Left == "Estimated Day of Completion:").Right
            );
        }

        [Test]
        public void Build_ManufacturingBuilding_ReturnsManufacturingFacilityStatus()
        {
            Building building = new Building
            {
                InstanceID = "shipyard",
                DisplayName = "Orbital Shipyard",
                OwnerInstanceID = _ownerId,
                BuildingType = BuildingType.Shipyard,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 7,
                ProcessRate = 4,
                Bombardment = 2,
            };
            AttachBuilding(building);

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, building)
            );

            Assert.AreEqual("Manufacturing Status", info.Header);
            Assert.AreEqual("Orbital Shipyard", info.Label);
            CollectionAssert.AreEqual(new[] { building }, info.ImageItems);
            CollectionAssert.AreEqual(
                new[]
                {
                    "Location:|Corellia",
                    "Status:|Active",
                    "Maintenance Cost:|7",
                    "Standard Processing Rate:|4",
                    "Bombardment Resistance:|2",
                },
                info.Rows.Select(row => row.Left + "|" + row.Right)
            );
        }

        [Test]
        public void Build_DefenseBuilding_ReturnsDefenseFacilityStatus()
        {
            Building building = new Building
            {
                InstanceID = "shield",
                DisplayName = "Shield Generator",
                OwnerInstanceID = _ownerId,
                BuildingType = BuildingType.Defense,
                ManufacturingStatus = ManufacturingStatus.Building,
                MaintenanceCost = 8,
                WeaponPower = 13,
                ShieldStrength = 21,
                Bombardment = 5,
            };
            AttachBuilding(building);

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, building)
            );

            Assert.AreEqual("Defense Facility Status", info.Header);
            Assert.AreEqual(
                "Under Construction",
                info.Rows.Single(row => row.Left == "Status:").Right
            );
            Assert.AreEqual("13", info.Rows.Single(row => row.Left == "Weapon Power:").Right);
            Assert.AreEqual("21", info.Rows.Single(row => row.Left == "Shield Strength:").Right);
            Assert.AreEqual("5", info.Rows.Single(row => row.Left == "Bombardment Defense:").Right);
            Assert.IsFalse(info.Rows.Any(row => row.Left == "Standard Processing Rate:"));
        }

        [Test]
        public void Build_Starfighter_ReturnsCalculatedSquadronRatings()
        {
            Starfighter starfighter = new Starfighter
            {
                InstanceID = "fighter",
                DisplayName = "X-wing Squadron",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentSquadronSize = 8,
                MaxSquadronSize = 12,
                NextReplacementTick = 102,
                ReplacementIntervalTicks = 2,
                LaserCannon = 3,
                IonCannon = 2,
                Torpedoes = 4,
                MaintenanceCost = 6,
                Hyperdrive = 1,
                ShieldStrength = 9,
                SublightSpeed = 7,
                Agility = 10,
                DetectionRating = 11,
                Bombardment = 5,
                DamagedImagePath = "fighter/damaged",
            };
            _game.AttachNode(starfighter, _planet);

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, starfighter)
            );

            Assert.AreEqual("Fighter Squadron Status", info.Header);
            Assert.AreEqual("8:12", info.Rows.Single(row => row.Left == "Squadron Size:").Right);
            Assert.AreEqual(
                "Day 108",
                info.Rows.Single(row => row.Left == "Estimated Repair Completion:").Right
            );
            Assert.AreEqual("24:36", info.Rows.Single(row => row.Left == "Laser Rating:").Right);
            Assert.AreEqual("16:24", info.Rows.Single(row => row.Left == "Ion Cannon:").Right);
            Assert.AreEqual("32:48", info.Rows.Single(row => row.Left == "Torpedoes:").Right);
            CollectionAssert.IsEmpty(info.Images);
            CollectionAssert.AreEqual(new[] { starfighter }, info.ImageItems);
        }

        [Test]
        public void Build_OpponentStarfighterWithReplacementSchedule_OmitsRepairCompletion()
        {
            Starfighter starfighter = new Starfighter
            {
                InstanceID = "opponent-fighter",
                DisplayName = "Opponent Squadron",
                OwnerInstanceID = _opponentId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentSquadronSize = 8,
                MaxSquadronSize = 12,
                NextReplacementTick = 102,
                ReplacementIntervalTicks = 2,
            };
            GameFleet fleet = new()
            {
                InstanceID = "opponent-fleet",
                OwnerInstanceID = _opponentId,
            };
            CapitalShip carrier = new()
            {
                InstanceID = "opponent-carrier",
                OwnerInstanceID = _opponentId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                StarfighterCapacity = 1,
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(carrier, fleet);
            _game.AttachNode(starfighter, carrier);

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, starfighter)
            );

            Assert.IsFalse(info.Rows.Any(row => row.Left == "Estimated Repair Completion:"));
        }

        [Test]
        public void Build_StarfighterWithNegativeSquadronValues_ClampsRatiosToZero()
        {
            Starfighter starfighter = new Starfighter
            {
                DisplayName = "Damaged Squadron",
                OwnerInstanceID = _ownerId,
                CurrentSquadronSize = -2,
                MaxSquadronSize = -1,
                LaserCannon = 3,
                IonCannon = 2,
                Torpedoes = 4,
            };

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, starfighter)
            );

            Assert.AreEqual("0:0", info.Rows.Single(row => row.Left == "Squadron Size:").Right);
            Assert.AreEqual("0:0", info.Rows.Single(row => row.Left == "Laser Rating:").Right);
            Assert.AreEqual("0:0", info.Rows.Single(row => row.Left == "Ion Cannon:").Right);
            Assert.AreEqual("0:0", info.Rows.Single(row => row.Left == "Torpedoes:").Right);
        }

        [Test]
        public void Build_Regiment_ReturnsTrooperStatus()
        {
            Regiment regiment = new Regiment
            {
                InstanceID = "regiment",
                DisplayName = "Assault Regiment",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaintenanceCost = 4,
                AttackRating = 12,
                DefenseRating = 15,
                BombardmentDefense = 9,
                DetectionRating = 6,
            };
            _game.AttachNode(regiment, _planet);

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, regiment)
            );

            Assert.AreEqual("Trooper Regiment Status", info.Header);
            Assert.AreEqual(
                "Awaiting Orders",
                info.Rows.Single(row => row.Left == "Status:").Right
            );
            Assert.AreEqual("12", info.Rows.Single(row => row.Left == "Attack Strength:").Right);
            Assert.AreEqual("15", info.Rows.Single(row => row.Left == "Defense Strength:").Right);
            Assert.AreEqual("9", info.Rows.Single(row => row.Left == "Bombardment Value:").Right);
            Assert.AreEqual("6", info.Rows.Single(row => row.Left == "Detection Value:").Right);
        }

        [Test]
        public void Build_SpecialForces_ReturnsMissionRatings()
        {
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                DisplayName = "Infiltrator Team",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Building,
                MaintenanceCost = 5,
            };
            specialForces.SetBaseRating(SkillRating.Diplomacy, 11);
            specialForces.SetBaseRating(SkillRating.Espionage, 22);
            specialForces.SetBaseRating(SkillRating.Combat, 33);
            specialForces.SetBaseRating(SkillRating.Leadership, 44);
            _game.AttachNode(specialForces, _planet);

            StrategyStatusInfo info = _builder.Build(
                new StrategyStatusTarget(_mapPlanet, specialForces)
            );

            Assert.AreEqual("Trooper Regiment Status", info.Header);
            Assert.AreEqual("Training", info.Rows.Single(row => row.Left == "Status:").Right);
            Assert.AreEqual("11", info.Rows.Single(row => row.Left == "Diplomacy Rating:").Right);
            Assert.AreEqual("22", info.Rows.Single(row => row.Left == "Espionage Rating:").Right);
            Assert.AreEqual("33", info.Rows.Single(row => row.Left == "Combat Rating:").Right);
            Assert.AreEqual("44", info.Rows.Single(row => row.Left == "Leadership Rating:").Right);
        }

        [Test]
        public void Build_Officer_ReturnsCommandForceResearchAndRankStatus()
        {
            Officer officer = new Officer
            {
                InstanceID = "officer",
                DisplayName = "Commander Antilles",
                OwnerInstanceID = _ownerId,
                IsForceSensitive = true,
                ForceValue = _game.Config.Jedi.GetMinimumRank(ForceRankLabel.ForceMaster),
                ShipResearch = 1,
                TroopResearch = 0,
                FacilityResearch = 2,
                AllowedRanks = new[] { OfficerRank.Admiral, OfficerRank.Commander },
            };
            officer.SetBaseRating(SkillRating.Diplomacy, 10);
            officer.SetBaseRating(SkillRating.Espionage, 20);
            officer.SetBaseRating(SkillRating.Combat, 30);
            officer.SetBaseRating(SkillRating.Leadership, 40);
            _game.AttachNode(officer, _planet);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, officer));

            Assert.AreEqual("Character Status", info.Header);
            Assert.AreEqual(
                "Not Assigned",
                info.Rows.Single(row => row.Left == "Commanding:").Right
            );
            Assert.AreEqual(
                "Awaiting Orders",
                info.Rows.Single(row => row.Left == "Status:").Right
            );
            Assert.AreEqual(
                "Jedi Master",
                info.Rows.Single(row => row.Left == "Force Ranking:").Right
            );
            Assert.AreEqual("Yes", info.Rows.Single(row => row.Left == "Ship Design:").Right);
            Assert.AreEqual("No", info.Rows.Single(row => row.Left == "Troop Training:").Right);
            Assert.AreEqual("Yes", info.Rows.Single(row => row.Left == "Facility Design:").Right);
            Assert.AreEqual("Yes", info.Rows.Single(row => row.Left == "Admiral:").Right);
            Assert.AreEqual("No", info.Rows.Single(row => row.Left == "General:").Right);
            Assert.AreEqual("Yes", info.Rows.Single(row => row.Left == "Commander:").Right);
        }

        [Test]
        public void Build_OfficerWithoutParent_OmitsAttachedLocation()
        {
            Officer officer = new Officer
            {
                InstanceID = "officer-in-void",
                DisplayName = "Luke Skywalker",
                OwnerInstanceID = _ownerId,
            };
            _game.AttachNode(officer, _planet);
            officer.IsEnabled = false;

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, officer));

            Assert.IsFalse(info.Rows.Any(row => row.Left == "Attached:"));
        }

        [Test]
        public void Build_OfficerInFleet_DerivesCommandingAssignmentFromLocation()
        {
            GameFleet fleet = new GameFleet
            {
                InstanceID = "command-fleet",
                DisplayName = "First Fleet",
                OwnerInstanceID = _ownerId,
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "command-ship",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = new Officer
            {
                InstanceID = "command-officer",
                DisplayName = "Wedge Antilles",
                OwnerInstanceID = _ownerId,
                CurrentRank = OfficerRank.Commander,
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(ship, fleet);
            _game.AttachNode(officer, ship);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, officer));

            Assert.AreEqual("Commander Antilles", info.Label);
            Assert.AreEqual(
                "First Fleet",
                info.Rows.Single(row => row.Left == "Commanding:").Right
            );
        }

        [Test]
        public void Build_IndependentlyMovingOfficer_DoesNotCommandDestinationBeforeArrival()
        {
            Officer officer = new Officer
            {
                InstanceID = "moving-command-officer",
                DisplayName = "Wedge Antilles",
                OwnerInstanceID = _ownerId,
                CurrentRank = OfficerRank.Commander,
                Movement = TestMovement.Create(transitTicks: 9, ticksElapsed: 4),
            };
            _game.AttachNode(officer, _planet);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, officer));

            Assert.AreEqual(
                "Not Assigned",
                info.Rows.Single(row => row.Left == "Commanding:").Right
            );
        }

        [Test]
        public void Build_OfficerAboardMovingFleet_StillCommandsFleet()
        {
            GameFleet fleet = new GameFleet
            {
                InstanceID = "moving-command-fleet",
                DisplayName = "First Fleet",
                OwnerInstanceID = _ownerId,
                Movement = TestMovement.Create(transitTicks: 9, ticksElapsed: 4),
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "moving-command-ship",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = new Officer
            {
                InstanceID = "moving-fleet-commander",
                DisplayName = "Wedge Antilles",
                OwnerInstanceID = _ownerId,
                CurrentRank = OfficerRank.Commander,
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(ship, fleet);
            _game.AttachNode(officer, ship);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, officer));

            Assert.AreEqual(
                "First Fleet",
                info.Rows.Single(row => row.Left == "Commanding:").Right
            );
        }

        [Test]
        public void Build_OfficerWithDisplayStatus_ShowsDisplayStatus()
        {
            Officer officer = new Officer
            {
                InstanceID = "officer-in-void",
                DisplayName = "Luke Skywalker",
                OwnerInstanceID = _ownerId,
            };
            _game.AttachNode(officer, _planet);
            officer.IsEnabled = false;
            officer.DisplayStatus = "Training";

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, officer));

            Assert.AreEqual("Training", info.Rows.Single(row => row.Left == "Status:").Right);
        }

        [Test]
        public void Build_CapturedOfficer_ReturnsCapturedStatusWithPrimaryImageOnly()
        {
            Officer officer = new Officer
            {
                InstanceID = "captured-officer",
                DisplayName = "Captured Officer",
                OwnerInstanceID = _ownerId,
                IsCaptured = true,
                CapturedOverlayImagePath = "officer/captured-overlay",
            };
            _game.AttachNode(officer, _planet);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, officer));

            Assert.AreEqual("Captured", info.Rows.Single(row => row.Left == "Status:").Right);
            CollectionAssert.AreEqual(new[] { officer }, info.ImageItems);
        }

        [Test]
        public void Build_MovingOfficerWithTransitImage_ReturnsOnlyPrimaryImage()
        {
            Officer officer = new Officer
            {
                DisplayName = "Traveling Officer",
                OwnerInstanceID = _ownerId,
                Movement = TestMovement.Create(transitTicks: 9, ticksElapsed: 4),
                InTransitImagePath = "officer/in-transit",
            };

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, officer));

            Assert.AreEqual("Enroute", info.Rows.Single(row => row.Left == "Status:").Right);
            Assert.AreEqual(
                "Day 105",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
            CollectionAssert.IsEmpty(info.Images);
            CollectionAssert.AreEqual(new[] { officer }, info.ImageItems);
        }

        [Test]
        public void Build_MovingOfficerWithoutTransitImage_ReturnsOnlyPrimaryImage()
        {
            Officer officer = new Officer
            {
                DisplayName = "Traveling Officer",
                OwnerInstanceID = _ownerId,
                Movement = TestMovement.Create(transitTicks: 9, ticksElapsed: 4),
            };

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, officer));

            CollectionAssert.IsEmpty(info.Images);
            CollectionAssert.AreEqual(new[] { officer }, info.ImageItems);
        }

        [Test]
        public void Build_Fleet_ReturnsMovementDamageCommandAndCapacityStatus()
        {
            GameFleet fleet = new GameFleet
            {
                InstanceID = "fleet",
                DisplayName = "First Fleet",
                OwnerInstanceID = _ownerId,
                Movement = TestMovement.Create(transitTicks: 12, ticksElapsed: 5),
            };
            _game.AttachNode(fleet, _planet);
            CapitalShip damagedShip = new CapitalShip
            {
                InstanceID = "damaged-ship",
                DisplayName = "Carrier",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 100,
                CurrentHullStrength = 60,
                Hyperdrive = 2,
                StarfighterCapacity = 3,
                RegimentCapacity = 2,
            };
            CapitalShip escort = new CapitalShip
            {
                InstanceID = "escort",
                DisplayName = "Escort",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Hyperdrive = 2,
                MaxHullStrength = 80,
                CurrentHullStrength = 80,
                StarfighterCapacity = 1,
                RegimentCapacity = 1,
            };
            _game.AttachNode(damagedShip, fleet);
            _game.AttachNode(escort, fleet);
            Officer admiral = new Officer
            {
                InstanceID = "admiral",
                DisplayName = "Admiral Ackbar",
                OwnerInstanceID = _ownerId,
                CurrentRank = OfficerRank.Admiral,
            };
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "fleet-special-forces",
                OwnerInstanceID = _ownerId,
            };
            _game.AttachNode(admiral, damagedShip);
            _game.AttachNode(specialForces, damagedShip);
            _game.AttachNode(
                new Starfighter { InstanceID = "fleet-fighter", OwnerInstanceID = _ownerId },
                damagedShip
            );
            _game.AttachNode(
                new Regiment { InstanceID = "fleet-regiment", OwnerInstanceID = _ownerId },
                damagedShip
            );

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, fleet));

            CollectionAssert.AreEqual(
                new[]
                {
                    StatusWindowImage.FleetBannerEnroute,
                    StatusWindowImage.FleetBannerDamaged,
                    StatusWindowImage.FleetBanner,
                },
                info.Images
            );
            Assert.AreEqual("Enroute", info.Rows.Single(row => row.Left == "Status:").Right);
            Assert.AreEqual(
                "Day 107",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
            Assert.AreEqual(
                "Admiral Ackbar",
                info.Rows.Single(row => row.Left == "Admiral:").Right
            );
            Assert.AreEqual("Not Assigned", info.Rows.Single(row => row.Left == "General:").Right);
            Assert.AreEqual(
                "Not Assigned",
                info.Rows.Single(row => row.Left == "Commander:").Right
            );
            Assert.AreEqual("2", info.Rows.Single(row => row.Left == "Number of Ships:").Right);
            CollectionAssert.AreEqual(
                new[] { "4", "1" },
                info.Rows.Where(row => row.Left == "Fighter Squadrons:").Select(row => row.Right)
            );
            CollectionAssert.AreEqual(
                new[] { "3", "1" },
                info.Rows.Where(row => row.Left == "Trooper Regiments:").Select(row => row.Right)
            );
            Assert.AreEqual("2", info.Rows.Single(row => row.Left == "Personnel:").Right);
            Assert.AreEqual("1", info.Rows.Single(row => row.Left == "Damaged Ships:").Right);
            Assert.AreEqual("Yes", info.Rows.Single(row => row.Left == "Hyperdrive Rating:").Right);
        }

        [Test]
        public void Build_FleetWithOneStrandedShip_ReportsDamageAndUnavailableHyperdrive()
        {
            GameFleet fleet = new GameFleet { InstanceID = "fleet", OwnerInstanceID = _ownerId };
            _game.AttachNode(fleet, _planet);
            CapitalShip stranded = CreateIntactShip("stranded");
            stranded.Hyperdrives.Single().CurrentHealth = 0;
            _game.AttachNode(CreateIntactShip("ready"), fleet);
            _game.AttachNode(stranded, fleet);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, fleet));

            CollectionAssert.Contains(info.Images, StatusWindowImage.FleetBannerDamaged);
            Assert.AreEqual("1", info.Rows.Single(row => row.Left == "Damaged Ships:").Right);
            Assert.AreEqual("No", info.Rows.Single(row => row.Left == "Hyperdrive Rating:").Right);
        }

        [Test]
        public void Build_StationaryFleetWithMovingCapitalShip_ReturnsAwaitingOrdersWithoutFleetArrivalDay()
        {
            GameFleet fleet = new GameFleet
            {
                InstanceID = "stationary-fleet",
                DisplayName = "Stationary Fleet",
                OwnerInstanceID = _ownerId,
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "incoming-ship",
                    DisplayName = "Incoming Ship",
                    OwnerInstanceID = _ownerId,
                    Movement = TestMovement.Create(transitTicks: 12, ticksElapsed: 5),
                },
                fleet
            );

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, fleet));

            Assert.AreEqual(
                "Awaiting Orders",
                info.Rows.Single(row => row.Left == "Status:").Right
            );
            Assert.IsFalse(info.Rows.Any(row => row.Left == "ETA Destination:"));
            CollectionAssert.DoesNotContain(info.Images, StatusWindowImage.FleetBannerEnroute);
        }

        [Test]
        public void Build_ArrivedFleetWithMovingCapitalShip_ReturnsAwaitingOrdersWithoutFleetArrivalDay()
        {
            GameFleet fleet = new GameFleet
            {
                InstanceID = "arrived-fleet",
                DisplayName = "Arrived Fleet",
                OwnerInstanceID = _ownerId,
                Movement = TestMovement.Create(transitTicks: 5, ticksElapsed: 5),
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "following-ship",
                    DisplayName = "Following Ship",
                    OwnerInstanceID = _ownerId,
                    Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 4),
                },
                fleet
            );
            fleet.Movement = null;

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, fleet));

            Assert.AreEqual(
                "Awaiting Orders",
                info.Rows.Single(row => row.Left == "Status:").Right
            );
            Assert.IsFalse(info.Rows.Any(row => row.Left == "ETA Destination:"));
            CollectionAssert.DoesNotContain(info.Images, StatusWindowImage.FleetBannerEnroute);
        }

        [Test]
        public void Build_CapitalShip_ReturnsCompleteShipStatus()
        {
            GameFleet fleet = new GameFleet
            {
                InstanceID = "fleet",
                DisplayName = "Second Fleet",
                OwnerInstanceID = _ownerId,
            };
            _game.AttachNode(fleet, _planet);
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><Components><TractorBeam><Power>9</Power><Range>20</Range></TractorBeam></Components></CapitalShip>"
            );
            ship.InstanceID = "capital-ship";
            ship.TypeID = "assault-frigate";
            ship.DisplayName = "Griffin";
            ship.OwnerInstanceID = _ownerId;
            ship.ManufacturingStatus = ManufacturingStatus.Complete;
            ship.MaintenanceCost = 12;
            ship.StarfighterCapacity = 2;
            ship.RegimentCapacity = 3;
            ship.MaxHullStrength = 360;
            ship.CurrentHullStrength = 300;
            ship.NextRepairTick = 102;
            ship.RepairIntervalTicks = 2;
            ship.DamageControl = 5;
            ship.Hyperdrive = 100;
            ship.ShieldRechargeRate = 7;
            ship.MaxShieldStrength = 80;
            ship.SublightSpeed = 11;
            ship.Maneuverability = 13;
            ship.DetectionRating = 15;
            ship.WeaponRecharge = 17;
            ship.Bombardment = 19;
            ship.DamagedImagePath = "ship/damaged";
            _game.AttachNode(ship, fleet);
            _game.AttachNode(
                new Starfighter { InstanceID = "ship-fighter", OwnerInstanceID = _ownerId },
                ship
            );
            _game.AttachNode(
                new Regiment { InstanceID = "ship-regiment", OwnerInstanceID = _ownerId },
                ship
            );
            _game.AttachNode(
                new Officer { InstanceID = "ship-officer", OwnerInstanceID = _ownerId },
                ship
            );
            _game.AttachNode(
                new SpecialForces { InstanceID = "ship-team", OwnerInstanceID = _ownerId },
                ship
            );

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, ship));

            Assert.AreEqual("Capital Ship Status", info.Header);
            Assert.AreEqual("2", info.Rows.Single(row => row.Left == "Personnel:").Right);
            Assert.AreEqual("Assault Frigate", info.Rows.Single(row => row.Left == "Class:").Right);
            Assert.AreEqual("Second Fleet", info.Rows.Single(row => row.Left == "Fleet:").Right);
            Assert.AreEqual("Active", info.Rows.Single(row => row.Left == "Status:").Right);
            Assert.AreEqual("Yes", info.Rows.Single(row => row.Left == "Ship Damaged:").Right);
            Assert.AreEqual("300:360", info.Rows.Single(row => row.Left == "Hull Value:").Right);
            Assert.AreEqual(
                "Day 104",
                info.Rows.Single(row => row.Left == "Estimated Repair Completion:").Right
            );
            Assert.AreEqual(
                "5",
                info.Rows.Single(row => row.Left == "Damage Control Rating:").Right
            );
            Assert.AreEqual(
                "100:100",
                info.Rows.Single(row => row.Left == "Hyperdrive Rating:").Right
            );
            Assert.AreEqual(
                "7:7",
                info.Rows.Single(row => row.Left == "Shield Recharge Rate:").Right
            );
            Assert.AreEqual(
                "80",
                info.Rows.Single(row => row.Left == "Maximum Shield Strength:").Right
            );
            Assert.AreEqual(
                "7:9",
                info.Rows.Single(row => row.Left == "Tractor Beam Power:").Right
            );
            Assert.AreEqual(
                "9:11",
                info.Rows.Single(row => row.Left == "Sub-Light Engine Rating:").Right
            );
            Assert.AreEqual("13", info.Rows.Single(row => row.Left == "Maneuverability:").Right);
            Assert.AreEqual("15", info.Rows.Single(row => row.Left == "Detection Rating:").Right);
            Assert.AreEqual(
                "17:17",
                info.Rows.Single(row => row.Left == "Weapon Recharge Rate:").Right
            );
            Assert.AreEqual(
                "15",
                info.Rows.Single(row => row.Left == "Bombardment Modifier:").Right
            );
            CollectionAssert.IsEmpty(info.Images);
            CollectionAssert.AreEqual(new[] { ship }, info.ImageItems);
        }

        [TestCase(0, "0:80")]
        [TestCase(100, "180:80")]
        public void Build_DisabledPrimaryDrive_ShowsWorkingRatingAgainstPrimaryRating(
            int backupHealth,
            string expected
        )
        {
            CapitalShip ship = CreateIntactShip("ship");
            ship.Hyperdrives.Single().CurrentHealth = 0;
            ship.Components.Items.Add(
                new Hyperdrive { Rating = 180, CurrentHealth = backupHealth }
            );

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, ship));

            Assert.AreEqual("Yes", info.Rows.Single(row => row.Left == "Ship Damaged:").Right);
            Assert.AreEqual(
                expected,
                info.Rows.Single(row => row.Left == "Hyperdrive Rating:").Right
            );
        }

        [TestCase(0, "0:10")]
        [TestCase(50, "5:10")]
        [TestCase(75, "8:10")]
        public void Build_DamagedGenerator_ShowsReducedRechargeAndInstalledCapacity(
            int health,
            string expected
        )
        {
            CapitalShip ship = CreateIntactShip("ship");
            ship.ShieldGenerator = new ShieldGenerator
            {
                Capacity = 200,
                RechargeRate = 10,
                CurrentHealth = health,
            };

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, ship));

            Assert.AreEqual(
                expected,
                info.Rows.Single(row => row.Left == "Shield Recharge Rate:").Right
            );
            Assert.AreEqual(
                "200",
                info.Rows.Single(row => row.Left == "Maximum Shield Strength:").Right
            );
            Assert.AreEqual("Yes", info.Rows.Single(row => row.Left == "Ship Damaged:").Right);
        }

        [Test]
        public void Build_OneOfTwoGeneratorsDisabled_ShowsCombinedRatings()
        {
            CapitalShip ship = CreateIntactShip("ship");
            ship.Components.Items.Add(
                new ShieldGenerator
                {
                    Capacity = 120,
                    RechargeRate = 6,
                    CurrentHealth = 0,
                }
            );
            ship.Components.Items.Add(new ShieldGenerator { Capacity = 80, RechargeRate = 4 });

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, ship));

            Assert.AreEqual(
                "5:10",
                info.Rows.Single(row => row.Left == "Shield Recharge Rate:").Right
            );
            Assert.AreEqual(
                "200",
                info.Rows.Single(row => row.Left == "Maximum Shield Strength:").Right
            );
        }

        [Test]
        public void Build_DamagedShipSystems_ShowsReducedCurrentRatings()
        {
            CapitalShip ship = CreateIntactShip("ship");
            ship.CurrentHullStrength = 50;
            ship.SublightSpeed = 12;
            ship.WeaponRecharge = 16;
            ship.Bombardment = 18;
            ship.Components.Items.Add(
                new TractorBeam
                {
                    Power = 20,
                    Health = 100,
                    CurrentHealth = 50,
                }
            );
            ship.Components.Items.Add(new SublightEngine { Health = 100, CurrentHealth = 50 });
            ship.Components.Hardpoints.Add(new Hardpoint { Health = 100, CurrentHealth = 50 });

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, ship));

            Assert.AreEqual(
                "5:20",
                info.Rows.Single(row => row.Left == "Tractor Beam Power:").Right
            );
            Assert.AreEqual(
                "3:12",
                info.Rows.Single(row => row.Left == "Sub-Light Engine Rating:").Right
            );
            Assert.AreEqual(
                "8:16",
                info.Rows.Single(row => row.Left == "Weapon Recharge Rate:").Right
            );
            Assert.AreEqual(
                "9",
                info.Rows.Single(row => row.Left == "Bombardment Modifier:").Right
            );
        }

        [Test]
        public void Build_OpponentCapitalShipWithRepairSchedule_OmitsRepairCompletion()
        {
            GameFleet fleet = new GameFleet
            {
                InstanceID = "opponent-fleet",
                DisplayName = "Opponent Fleet",
                OwnerInstanceID = _opponentId,
            };
            _game.AttachNode(fleet, _planet);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "opponent-capital-ship",
                DisplayName = "Opponent Ship",
                OwnerInstanceID = _opponentId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 360,
                CurrentHullStrength = 300,
                NextRepairTick = 102,
                RepairIntervalTicks = 2,
            };
            _game.AttachNode(ship, fleet);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, ship));

            Assert.IsFalse(info.Rows.Any(row => row.Left == "Estimated Repair Completion:"));
        }

        [Test]
        public void Build_CapitalShipUnderConstruction_ReturnsLinkedProducerAndCompletionDay()
        {
            _game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = _ownerId,
                    BuildingType = BuildingType.Shipyard,
                    ProductionType = ManufacturingType.Ship,
                    ProcessRate = 2,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                _planet
            );
            GameFleet fleet = new GameFleet
            {
                InstanceID = "destination-fleet",
                OwnerInstanceID = _ownerId,
            };
            _game.AttachNode(fleet, _planet);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "queued-ship",
                DisplayName = "Queued Ship",
                OwnerInstanceID = _ownerId,
                ConstructionCost = 20,
                ManufacturingProgress = 5,
                ManufacturingStatus = ManufacturingStatus.Building,
                ProducerPlanetID = _planet.InstanceID,
            };
            _game.AttachNode(ship, fleet);
            _planet.AddToManufacturingQueue(ship);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, ship));

            StrategyStatusRow status = info.Rows.Single(row => row.Left == "Status:");
            Assert.AreEqual("Under Construction", status.Right);
            Assert.IsFalse(status.OpensManufacturingSource);
            StrategyStatusRow productionLocation = info.Rows.Single(row => row.Left == "Producer:");
            Assert.AreEqual("Corellia", productionLocation.Right);
            Assert.IsTrue(productionLocation.OpensManufacturingSource);
            Assert.AreEqual(
                "Day 130",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
        }

        [Test]
        public void Build_CapitalShipUnderConstructionAtOpponentPlanet_DoesNotLinkProducer()
        {
            _planet.OwnerInstanceID = _opponentId;
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "queued-ship",
                DisplayName = "Queued Ship",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Building,
                ProducerPlanetID = _planet.InstanceID,
            };

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, ship));

            StrategyStatusRow status = info.Rows.Single(row => row.Left == "Status:");
            Assert.AreEqual("Under Construction", status.Right);
            Assert.IsFalse(status.OpensManufacturingSource);
            Assert.IsFalse(info.Rows.Any(row => row.Left == "Producer:"));
        }

        [Test]
        public void Build_CapitalShipCarriedByMovingFleet_ReturnsTransitStatusAndArrivalDay()
        {
            GameFleet fleet = new GameFleet
            {
                InstanceID = "moving-fleet",
                DisplayName = "Moving Fleet",
                OwnerInstanceID = _ownerId,
                Movement = TestMovement.Create(transitTicks: 12, ticksElapsed: 5),
            };
            _game.AttachNode(fleet, _planet);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "carried-ship",
                DisplayName = "Carried Ship",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                InTransitImagePath = "ship/in-transit",
            };
            _game.AttachNode(ship, fleet);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, ship));

            Assert.AreEqual("Enroute", info.Rows.Single(row => row.Left == "Status:").Right);
            Assert.AreEqual(
                "Day 107",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
            CollectionAssert.IsEmpty(info.Images);
            CollectionAssert.AreEqual(new[] { ship }, info.ImageItems);
        }

        [Test]
        public void Build_MissionWithExplicitTarget_ReturnsTargetAndTeamCounts()
        {
            Building targetBuilding = new Building
            {
                InstanceID = "mission-target",
                DisplayName = "Shield Generator",
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            AttachBuilding(targetBuilding);
            SabotageMission mission = new SabotageMission
            {
                InstanceID = "mission",
                DisplayName = "Sabotage Mission",
                OwnerInstanceID = _ownerId,
                LocationInstanceID = _planet.InstanceID,
                SabotageTargetInstanceID = targetBuilding.InstanceID,
            };
            mission.AddChildren(
                new IMissionParticipant[]
                {
                    new Officer
                    {
                        Movement = TestMovement.Create(transitTicks: 9, ticksElapsed: 4),
                    },
                    new SpecialForces(),
                }
            );
            mission.AddDecoyParticipant(new Officer());
            _game.AttachNode(mission, _planet);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, mission));

            Assert.AreEqual("Mission Status", info.Header);
            Assert.AreEqual(
                "Shield Generator",
                info.Rows.Single(row => row.Left == "Target:").Right
            );
            Assert.AreEqual("3", info.Rows.Single(row => row.Left == "Team Size:").Right);
            Assert.AreEqual("1", info.Rows.Single(row => row.Left == "Decoys:").Right);
            Assert.AreEqual(
                "Day 105",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
        }

        [Test]
        public void Build_MissionWithoutExplicitTarget_ReturnsLocation()
        {
            StubMission mission = new StubMission(_ownerId, _planet.InstanceID)
            {
                InstanceID = "mission",
                DisplayName = "Reconnaissance Mission",
            };
            _game.AttachNode(mission, _planet);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, mission));

            Assert.AreEqual("Corellia", info.Rows.Single(row => row.Left == "Target:").Right);
            Assert.AreEqual("0", info.Rows.Single(row => row.Left == "Team Size:").Right);
            Assert.AreEqual("0", info.Rows.Single(row => row.Left == "Decoys:").Right);
        }

        [Test]
        public void Build_RecruitmentMission_ReturnsPlanetAsTarget()
        {
            Officer recruitedOfficer = new Officer
            {
                InstanceID = "recruited-officer",
                DisplayName = "Recruited Officer",
                OwnerInstanceID = _ownerId,
            };
            _game.AttachNode(recruitedOfficer, _planet);
            RecruitmentMission mission = new RecruitmentMission
            {
                InstanceID = "recruitment",
                DisplayName = "Recruitment Mission",
                OwnerInstanceID = _ownerId,
                LocationInstanceID = _planet.InstanceID,
                RecruitedOfficerInstanceID = recruitedOfficer.InstanceID,
            };
            _game.AttachNode(mission, _planet);

            StrategyStatusInfo info = _builder.Build(new StrategyStatusTarget(_mapPlanet, mission));

            Assert.AreEqual("Corellia", info.Rows.Single(row => row.Left == "Target:").Right);
        }

        [TestCase(100)]
        [TestCase(109)]
        public void Build_ObservedOfficerStillEnroute_PreservesArrivalDay(int currentTick)
        {
            Officer officer = ObserveMovingEnemyOfficer();
            _game.CurrentTick = currentTick;
            officer.Movement = null;

            StrategyStatusInfo info = BuildObservedOfficerStatus(officer.InstanceID);

            Assert.AreEqual(
                "Day 110",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
        }

        [TestCase(110)]
        [TestCase(113)]
        public void Build_ReportedOfficerArrival_RemovesEtaAndShowsNormalStatus(int currentTick)
        {
            Officer officer = ObserveMovingEnemyOfficer();
            _game.CurrentTick = currentTick;

            StrategyStatusInfo info = BuildObservedOfficerStatus(officer.InstanceID);

            Assert.IsFalse(info.Rows.Any(row => row.Left == "ETA Destination:"));
            Assert.AreEqual(
                "Awaiting Orders",
                info.Rows.Single(row => row.Left == "Status:").Right
            );
        }

        [Test]
        public void Build_PartialPlanetIntelligence_PreservesOlderOfficerArrivalDay()
        {
            Officer officer = ObserveMovingEnemyOfficer();
            _game.CurrentTick = 109;
            new FogOfWarRecorder().RecordIntelligenceSnapshot(
                _game.GetPlayerFaction(),
                _planet,
                _planetSector,
                _game.CurrentTick,
                PlanetIntelligenceCategory.Planet
            );

            StrategyStatusInfo info = BuildObservedOfficerStatus(officer.InstanceID);

            Assert.AreEqual(
                "Day 110",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
            _game.CurrentTick = 110;
            StrategyStatusInfo arrived = BuildObservedOfficerStatus(officer.InstanceID);
            Assert.IsFalse(arrived.Rows.Any(row => row.Left == "ETA Destination:"));
        }

        [Test]
        public void Build_FreshOfficerIntelligence_UpdatesObservedArrivalDay()
        {
            Officer officer = ObserveMovingEnemyOfficer();
            _game.CurrentTick = 110;
            officer.Movement = TestMovement.Create(transitTicks: 30, ticksElapsed: 5);
            new FogOfWarRecorder().RecordIntelligenceSnapshot(
                _game.GetPlayerFaction(),
                _planet,
                _planetSector,
                110,
                PlanetIntelligenceCategory.Officers
            );

            StrategyStatusInfo info = BuildObservedOfficerStatus(officer.InstanceID);

            Assert.AreEqual(
                "Day 135",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
        }

        [Test]
        public void Build_LegacyMovementIntelligence_OmitsUnknownArrivalDay()
        {
            Officer officer = ObserveMovingEnemyOfficer();
            Officer observedOfficer = _game
                .GetPlayerFaction()
                .Fog.Snapshots[_planetSector.InstanceID]
                .Planets[_planet.InstanceID]
                .Officers.Single();
            MovementState legacyMovement = observedOfficer.Movement;
            observedOfficer.Movement = TestMovement.Create(
                transitTicks: legacyMovement.TransitTicks,
                ticksElapsed: legacyMovement.TicksElapsed
            );
            _game.CurrentTick = 110;

            StrategyStatusInfo info = BuildObservedOfficerStatus(officer.InstanceID);

            Assert.IsFalse(info.Rows.Any(row => row.Left == "ETA Destination:"));
            Assert.AreEqual("Enroute", info.Rows.Single(row => row.Left == "Status:").Right);
        }

        [TestCase(100, 10)]
        [TestCase(105, 15)]
        [TestCase(109, 19)]
        public void Build_LiveOfficerMovement_UsesCurrentProgress(int currentTick, int elapsed)
        {
            Officer officer = new Officer
            {
                InstanceID = "friendly-moving",
                OwnerInstanceID = _ownerId,
                Movement = TestMovement.Create(transitTicks: 20, ticksElapsed: elapsed),
            };
            _game.AttachNode(officer, _planet);
            _game.CurrentTick = currentTick;

            StrategyStatusInfo info = CreateBuilder(_game, _sector)
                .Build(new StrategyStatusTarget(_mapPlanet, officer));

            Assert.AreEqual(
                "Day 110",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
            Assert.IsFalse(officer.Movement.IsObservation);
            Assert.IsNull(officer.Movement.ObservedAtTick);
        }

        [Test]
        public void Build_OfficerCarriedByObservedFleet_UsesFleetObservationTime()
        {
            _game.ChangeOwnership(_planet, _opponentId);
            GameFleet fleet = new GameFleet
            {
                InstanceID = "observed-fleet",
                OwnerInstanceID = _opponentId,
                Movement = TestMovement.Create(transitTicks: 20, ticksElapsed: 10),
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = _opponentId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = new Officer
            {
                InstanceID = "carried-officer",
                OwnerInstanceID = _opponentId,
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(ship, fleet);
            _game.AttachNode(officer, ship);
            new FogOfWarRecorder().RecordEspionageSnapshot(
                _game.GetPlayerFaction(),
                _planet,
                _planetSector,
                100
            );
            _game.CurrentTick = 109;

            StrategyStatusInfo info = BuildObservedOfficerStatus(officer.InstanceID);

            Assert.AreEqual(
                "Day 110",
                info.Rows.Single(row => row.Left == "ETA Destination:").Right
            );
            _game.CurrentTick = 113;
            StrategyStatusInfo arrived = BuildObservedOfficerStatus(officer.InstanceID);
            Assert.IsFalse(arrived.Rows.Any(row => row.Left == "ETA Destination:"));
            Assert.AreEqual(
                "Awaiting Orders",
                arrived.Rows.Single(row => row.Left == "Status:").Right
            );
        }

        /// <summary>
        /// Creates a completed ship with an undamaged hull and a working primary drive.
        /// </summary>
        /// <param name="id">The ship's instance ID.</param>
        /// <returns>The ship before any component damage is applied.</returns>
        private static CapitalShip CreateIntactShip(string id) =>
            new()
            {
                InstanceID = id,
                OwnerInstanceID = _ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 100,
                MaxHullStrength = 100,
                Hyperdrive = 80,
            };

        /// <summary>
        /// Records a moving enemy officer through the espionage observation boundary.
        /// </summary>
        /// <returns>The authoritative officer whose observed copy has ten travel ticks remaining.</returns>
        private Officer ObserveMovingEnemyOfficer()
        {
            _game.ChangeOwnership(_planet, _opponentId);
            Officer officer = new Officer
            {
                InstanceID = "observed-officer",
                DisplayName = "Observed Officer",
                OwnerInstanceID = _opponentId,
                Movement = TestMovement.Create(transitTicks: 20, ticksElapsed: 10),
            };
            _game.AttachNode(officer, _planet);
            new FogOfWarRecorder().RecordEspionageSnapshot(
                _game.GetPlayerFaction(),
                _planet,
                _planetSector,
                100
            );
            return officer;
        }

        /// <summary>
        /// Projects an observed officer through the faction view and the status presentation boundary.
        /// </summary>
        /// <param name="instanceId">The observed officer's instance identifier.</param>
        /// <returns>The officer status presented from the faction's permitted information.</returns>
        private StrategyStatusInfo BuildObservedOfficerStatus(string instanceId)
        {
            var galaxy = new FogOfWarQueries(_game).BuildFactionView(_game.GetPlayerFaction());
            var sector = galaxy.GetChildren<GalaxyPlanetSector>().Single();
            Planet planet = sector.GetChildren<Planet>().Single();
            Officer officer = planet
                .GetChildren<Officer>(recursive: true)
                .Single(item => item.InstanceID == instanceId);
            var mapPlanet = new GalaxyMapPlanet(sector, planet, "planet/icon");
            var mapSector = new GalaxyMapSector(sector, new[] { mapPlanet });
            return CreateBuilder(_game, mapSector)
                .Build(new StrategyStatusTarget(mapPlanet, officer));
        }

        /// <summary>
        /// Attaches building.
        /// </summary>
        /// <param name="building">The building.</param>
        private void AttachBuilding(Building building)
        {
            _game.AttachNode(building, _planet);
        }

        /// <summary>
        /// Creates builder.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="sector">The sector.</param>
        /// <returns>The created builder.</returns>
        private static StrategyStatusInfoBuilder CreateBuilder(
            GameRoot game,
            GalaxyMapSector sector
        )
        {
            return new StrategyStatusInfoBuilder(
                new[] { sector },
                instanceId => game.GetSceneNodeByInstanceID<ISceneNode>(instanceId),
                game.GetPlayerFaction()?.InstanceID,
                game.CurrentTick,
                game.Config?.Jedi,
                typeId => typeId == "assault-frigate" ? "Assault Frigate" : null
            );
        }
    }
}
