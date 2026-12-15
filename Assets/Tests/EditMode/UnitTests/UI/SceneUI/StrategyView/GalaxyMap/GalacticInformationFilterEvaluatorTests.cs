using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.GalaxyMap
{
    [TestFixture]
    public class GalacticInformationFilterEvaluatorTests
    {
        private const string _playerFactionId = "player";
        private const string _opponentFactionId = "opponent";

        private IReadOnlyList<Faction> _factions;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _factions = new[]
            {
                new Faction { InstanceID = _playerFactionId },
                new Faction { InstanceID = _opponentFactionId },
            };
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Evaluate_MissingInput_ReturnsLowestUnownedMarker(bool missingPlanet)
        {
            Planet planet = missingPlanet ? null : CreatePlanet(_playerFactionId);
            GalacticInformationFilterTheme filter = missingPlanet ? CreateFilter() : null;

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                filter
            );

            Assert.AreEqual(0, marker.Index);
            Assert.IsNull(marker.FactionInstanceId);
            Assert.IsFalse(marker.Mixed);
        }

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        [TestCase(3, 3)]
        [TestCase(10, 3)]
        public void Evaluate_PopularSupport_MapsConfiguredThresholdBoundaries(
            int support,
            int expectedIndex
        )
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.PopularSupport[_playerFactionId] = support;
            GalacticInformationFilterTheme filter = CreateFilter(
                GalacticInformationFilterMode.PopularSupport
            );

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                filter
            );

            Assert.AreEqual(expectedIndex, marker.Index);
            Assert.AreEqual(_playerFactionId, marker.FactionInstanceId);
            Assert.IsFalse(marker.Mixed);
        }

        [TestCase(GalacticInformationFilterMode.PopularSupport)]
        [TestCase(GalacticInformationFilterMode.AvailableEnergy)]
        [TestCase(GalacticInformationFilterMode.AvailableRawMaterial)]
        public void Evaluate_DestroyedPlanet_DoesNotExposeRetainedSurfaceValues(
            GalacticInformationFilterMode mode
        )
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.PopularSupport[_playerFactionId] = 100;
            planet.EnergyCapacity = 10;
            planet.NumRawResourceNodes = 10;
            planet.IsDestroyed = true;

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(mode)
            );

            Assert.Zero(marker.Index);
        }

        [Test]
        public void Evaluate_AvailableEnergyWithFullReservation_ReturnsLowestMarker()
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.EnergyCapacity = 3;
            planet.AllocatedEnergy = 3;

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.AvailableEnergy)
            );

            Assert.Zero(marker.Index);
        }

        [TestCase(GalacticInformationFilterMode.Uprisings)]
        [TestCase(GalacticInformationFilterMode.AvailableEnergy)]
        [TestCase(GalacticInformationFilterMode.AvailableRawMaterial)]
        [TestCase(GalacticInformationFilterMode.Mines)]
        [TestCase(GalacticInformationFilterMode.Refineries)]
        [TestCase(GalacticInformationFilterMode.Shipyards)]
        [TestCase(GalacticInformationFilterMode.TrainingFacilities)]
        [TestCase(GalacticInformationFilterMode.ConstructionYards)]
        [TestCase(GalacticInformationFilterMode.Troopers)]
        [TestCase(GalacticInformationFilterMode.FighterSquadrons)]
        [TestCase(GalacticInformationFilterMode.UnitShieldGenerators)]
        [TestCase(GalacticInformationFilterMode.PlanetaryShieldGenerators)]
        [TestCase(GalacticInformationFilterMode.PlanetaryDefenseBatteries)]
        public void Evaluate_ScalarMode_WithOneMatchingValueReturnsLowMarker(
            GalacticInformationFilterMode mode
        )
        {
            Planet planet = CreatePlanet(_playerFactionId);
            AddScalarValue(planet, mode);
            GalacticInformationFilterTheme filter = CreateFilter(mode);

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                filter
            );

            Assert.AreEqual(1, marker.Index);
            Assert.AreEqual(_playerFactionId, marker.FactionInstanceId);
            Assert.IsFalse(marker.Mixed);
        }

        [TestCase(GalacticInformationFilterMode.IdleShipyards, ManufacturingType.Ship)]
        [TestCase(GalacticInformationFilterMode.IdleTrainingFacilities, ManufacturingType.Troop)]
        [TestCase(GalacticInformationFilterMode.IdleConstructionYards, ManufacturingType.Building)]
        public void Evaluate_IdleManufacturing_PlayerOwnedEmptyQueueReturnsLowMarker(
            GalacticInformationFilterMode mode,
            ManufacturingType type
        )
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.AddTestChild(CreateProductionFacility(type));

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(mode)
            );

            Assert.AreEqual(1, marker.Index);
        }

        [Test]
        public void Evaluate_IdleManufacturing_ForeignOwnerOrQueuedWorkReturnsLowestMarker()
        {
            Planet foreignPlanet = CreatePlanet(_opponentFactionId);
            foreignPlanet.AddTestChild(CreateProductionFacility(ManufacturingType.Ship));
            Planet busyPlanet = CreatePlanet(_playerFactionId);
            busyPlanet.AddTestChild(CreateProductionFacility(ManufacturingType.Ship));
            busyPlanet.ManufacturingQueue[ManufacturingType.Ship] = new List<IManufacturable>
            {
                new CapitalShip(),
            };
            GalacticInformationFilterTheme filter = CreateFilter(
                GalacticInformationFilterMode.IdleShipyards
            );

            GalacticInformationMarker foreign = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                foreignPlanet,
                _playerFactionId,
                filter
            );
            GalacticInformationMarker busy = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                busyPlanet,
                _playerFactionId,
                filter
            );

            Assert.AreEqual(0, foreign.Index);
            Assert.AreEqual(0, busy.Index);
        }

        [Test]
        public void Evaluate_ActiveUnits_ExcludesBuildingAndMovingEntities()
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.AddTestChild(
                new Regiment { ManufacturingStatus = ManufacturingStatus.Complete }
            );
            planet.AddTestChild(
                new Regiment { ManufacturingStatus = ManufacturingStatus.Building }
            );
            planet.AddTestChild(
                new Regiment
                {
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    Movement = TestMovement.Create(),
                }
            );
            GalacticInformationFilterTheme filter = CreateFilter(
                GalacticInformationFilterMode.Troopers
            );

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                filter
            );

            Assert.AreEqual(1, marker.Index);
        }

        [Test]
        public void Evaluate_IdleFleets_BothFactionsReturnsHighestMixedMarker()
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.AddTestChild(CreateFleet(_playerFactionId, false));
            planet.AddTestChild(CreateFleet(_opponentFactionId, false));

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.IdleFleets)
            );

            Assert.AreEqual(3, marker.Index);
            Assert.AreEqual(_playerFactionId, marker.FactionInstanceId);
            Assert.IsTrue(marker.Mixed);
        }

        [Test]
        public void Evaluate_IdleFleets_ConstructionOnlyFleetReturnsLowestMarker()
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.AddTestChild(CreateFleet(_playerFactionId, false, ManufacturingStatus.Building));

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.IdleFleets)
            );

            Assert.AreEqual(0, marker.Index);
            Assert.IsFalse(marker.Mixed);
        }

        [Test]
        public void Evaluate_FleetsEnroute_OpposingFleetsReturnsOpponentIntensity()
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.AddTestChild(CreateFleet(_opponentFactionId, true));
            planet.AddTestChild(CreateFleet(_opponentFactionId, true));
            planet.AddTestChild(CreateFleet(_playerFactionId, false));

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.FleetsEnroute)
            );

            Assert.AreEqual(2, marker.Index);
            Assert.AreEqual(_opponentFactionId, marker.FactionInstanceId);
            Assert.IsFalse(marker.Mixed);
        }

        [Test]
        public void Evaluate_FleetWaypoints_PlayerRouteReturnsPlayerIntensity()
        {
            Planet planet = CreatePlanet(_playerFactionId);
            GameFleet waypointFleet = CreateFleet(_playerFactionId, true);
            waypointFleet.Waypoints.Add("destination");
            planet.AddTestChild(waypointFleet);
            planet.AddTestChild(CreateFleet(_playerFactionId, true));

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.FleetWaypoints)
            );

            Assert.AreEqual(1, marker.Index);
            Assert.AreEqual(_playerFactionId, marker.FactionInstanceId);
            Assert.IsFalse(marker.Mixed);
        }

        [Test]
        public void Evaluate_FactionCountWithoutMatches_ReturnsPlanetOwnerAtLowestIntensity()
        {
            Planet planet = CreatePlanet(_opponentFactionId);

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.IdleFleets)
            );

            Assert.AreEqual(0, marker.Index);
            Assert.AreEqual(_opponentFactionId, marker.FactionInstanceId);
            Assert.IsFalse(marker.Mixed);
        }

        [Test]
        public void Evaluate_IdlePersonnel_ExcludesUnavailablePersonnelAndIncompleteForces()
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.AddTestChild(new Officer { OwnerInstanceID = _playerFactionId });
            planet.AddTestChild(
                new Officer { OwnerInstanceID = _playerFactionId, IsCaptured = true }
            );
            planet.AddTestChild(
                new Officer { OwnerInstanceID = _playerFactionId, InjuryPoints = 1 }
            );
            planet.AddTestChild(
                new Officer { OwnerInstanceID = _playerFactionId, IsKilled = true }
            );
            planet.AddTestChild(
                new Officer { OwnerInstanceID = _playerFactionId, Movement = TestMovement.Create() }
            );
            planet.AddTestChild(
                new SpecialForces
                {
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Building,
                }
            );
            planet.AddTestChild(
                new SpecialForces
                {
                    OwnerInstanceID = _playerFactionId,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.IdlePersonnel)
            );

            Assert.AreEqual(2, marker.Index);
            Assert.AreEqual(_playerFactionId, marker.FactionInstanceId);
        }

        [Test]
        public void Evaluate_ActivePersonnel_CountsNonIdleOpposingPersonnel()
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.AddTestChild(
                new Officer
                {
                    OwnerInstanceID = _opponentFactionId,
                    Movement = TestMovement.Create(),
                }
            );
            planet.AddTestChild(
                new Officer { OwnerInstanceID = _opponentFactionId, IsCaptured = true }
            );

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.ActivePersonnel)
            );

            Assert.AreEqual(2, marker.Index);
            Assert.AreEqual(_opponentFactionId, marker.FactionInstanceId);
            Assert.IsFalse(marker.Mixed);
        }

        [TestCase(OfficerRank.Commander)]
        [TestCase(OfficerRank.Admiral)]
        [TestCase(OfficerRank.General)]
        public void Evaluate_IdlePersonnel_CommandingOfficer_ExcludesOfficer(OfficerRank rank)
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.AddTestChild(
                new Officer { OwnerInstanceID = _playerFactionId, CurrentRank = rank }
            );

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.IdlePersonnel)
            );

            Assert.AreEqual(0, marker.Index);
        }

        [TestCase(OfficerRank.Commander)]
        [TestCase(OfficerRank.Admiral)]
        [TestCase(OfficerRank.General)]
        public void Evaluate_ActivePersonnel_CommandingOfficer_CountsOfficer(OfficerRank rank)
        {
            Planet planet = CreatePlanet(_playerFactionId);
            planet.AddTestChild(
                new Officer { OwnerInstanceID = _playerFactionId, CurrentRank = rank }
            );

            GalacticInformationMarker marker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.ActivePersonnel)
            );

            Assert.AreEqual(1, marker.Index);
            Assert.AreEqual(_playerFactionId, marker.FactionInstanceId);
        }

        [Test]
        public void Evaluate_PersonnelCarriedByMovingFleet_CountsAsActive()
        {
            Planet planet = CreatePlanet(_playerFactionId);
            GameFleet fleet = new GameFleet
            {
                OwnerInstanceID = _playerFactionId,
                Movement = TestMovement.Create(),
            };
            CapitalShip ship = new CapitalShip { OwnerInstanceID = _playerFactionId };
            Officer officer = new Officer { OwnerInstanceID = _playerFactionId };
            planet.AddTestChild(fleet);
            fleet.AddTestChild(ship);
            ship.AddTestChild(officer);
            fleet.SetParent(planet);
            ship.SetParent(fleet);
            officer.SetParent(ship);

            GalacticInformationMarker idleMarker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.IdlePersonnel)
            );
            GalacticInformationMarker activeMarker = GalacticInformationFilterEvaluator.Evaluate(
                _factions,
                planet,
                _playerFactionId,
                CreateFilter(GalacticInformationFilterMode.ActivePersonnel)
            );

            Assert.AreEqual(0, idleMarker.Index);
            Assert.AreEqual(1, activeMarker.Index);
        }

        /// <summary>
        /// Creates filter.
        /// </summary>
        /// <param name="mode">The mode.</param>
        /// <returns>The created filter.</returns>
        private static GalacticInformationFilterTheme CreateFilter(
            GalacticInformationFilterMode mode = GalacticInformationFilterMode.PopularSupport
        )
        {
            return new GalacticInformationFilterTheme
            {
                Mode = mode,
                LowThreshold = 1,
                MediumThreshold = 2,
                HighThreshold = 3,
            };
        }

        /// <summary>
        /// Creates planet.
        /// </summary>
        /// <param name="ownerId">The owner id.</param>
        /// <returns>The created planet.</returns>
        private static Planet CreatePlanet(string ownerId)
        {
            return new Planet { OwnerInstanceID = ownerId };
        }

        /// <summary>
        /// Adds scalar value.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="mode">The mode.</param>
        private static void AddScalarValue(Planet planet, GalacticInformationFilterMode mode)
        {
            switch (mode)
            {
                case GalacticInformationFilterMode.Uprisings:
                    planet.IsInUprising = true;
                    break;
                case GalacticInformationFilterMode.AvailableEnergy:
                    planet.EnergyCapacity = 1;
                    break;
                case GalacticInformationFilterMode.AvailableRawMaterial:
                    planet.NumRawResourceNodes = 1;
                    break;
                case GalacticInformationFilterMode.Mines:
                    planet.AddTestChild(CreateBuilding(BuildingType.Mine));
                    break;
                case GalacticInformationFilterMode.Refineries:
                    planet.AddTestChild(CreateBuilding(BuildingType.Refinery));
                    break;
                case GalacticInformationFilterMode.Shipyards:
                    planet.AddTestChild(CreateProductionFacility(ManufacturingType.Ship));
                    break;
                case GalacticInformationFilterMode.TrainingFacilities:
                    planet.AddTestChild(CreateProductionFacility(ManufacturingType.Troop));
                    break;
                case GalacticInformationFilterMode.ConstructionYards:
                    planet.AddTestChild(CreateProductionFacility(ManufacturingType.Building));
                    break;
                case GalacticInformationFilterMode.Troopers:
                    planet.AddTestChild(
                        new Regiment { ManufacturingStatus = ManufacturingStatus.Complete }
                    );
                    break;
                case GalacticInformationFilterMode.FighterSquadrons:
                    planet.AddTestChild(
                        new Starfighter { ManufacturingStatus = ManufacturingStatus.Complete }
                    );
                    break;
                case GalacticInformationFilterMode.UnitShieldGenerators:
                    planet.AddTestChild(CreateUnitShieldGenerator());
                    break;
                case GalacticInformationFilterMode.PlanetaryShieldGenerators:
                    planet.AddTestChild(CreatePlanetaryShieldGenerator());
                    break;
                case GalacticInformationFilterMode.PlanetaryDefenseBatteries:
                    planet.AddTestChild(CreateDefenseWeapon());
                    break;
            }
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
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        /// <summary>
        /// Creates production facility.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <returns>The created production facility.</returns>
        private static Building CreateProductionFacility(ManufacturingType type)
        {
            return new Building
            {
                ProductionType = type,
                ProcessRate = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        /// <summary>
        /// Creates unit shield generator.
        /// </summary>
        /// <returns>The created unit shield generator.</returns>
        private static Building CreateUnitShieldGenerator()
        {
            Building building = new Building
            {
                BuildingType = BuildingType.Defense,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            building.ProtectedUnitTypeIDs.Add("CSEM015");
            return building;
        }

        /// <summary>
        /// Creates planetary shield generator.
        /// </summary>
        /// <returns>The created planetary shield generator.</returns>
        private static Building CreatePlanetaryShieldGenerator()
        {
            return new Building
            {
                BuildingType = BuildingType.Defense,
                ShieldStrength = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        /// <summary>
        /// Creates defense weapon.
        /// </summary>
        /// <returns>The created defense weapon.</returns>
        private static Building CreateDefenseWeapon()
        {
            return new Building
            {
                BuildingType = BuildingType.Weapon,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        /// <summary>
        /// Creates fleet.
        /// </summary>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="enroute">Whether enroute.</param>
        /// <param name="shipStatus">The manufacturing status of the fleet's capital ship.</param>
        /// <returns>The created fleet.</returns>
        private static GameFleet CreateFleet(
            string ownerId,
            bool enroute,
            ManufacturingStatus shipStatus = ManufacturingStatus.Complete
        )
        {
            GameFleet fleet = new GameFleet
            {
                OwnerInstanceID = ownerId,
                Movement = enroute ? TestMovement.Create() : null,
            };
            fleet.AddTestChild(
                new CapitalShip { OwnerInstanceID = ownerId, ManufacturingStatus = shipStatus }
            );
            return fleet;
        }
    }
}
