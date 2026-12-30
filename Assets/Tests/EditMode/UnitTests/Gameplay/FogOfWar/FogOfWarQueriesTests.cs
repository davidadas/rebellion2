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
using Rebellion.Tests.Helpers;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class FogOfWarQueriesTests : FogOfWarTestBase
    {
        private FogOfWarQueries _queries;

        /// <summary>
        /// Creates the subject for the arranged faction scene.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _queries = new FogOfWarQueries(_game);
        }

        [TestCase(14, false)]
        [TestCase(15, true)]
        [TestCase(16, true)]
        public void BuildFactionView_ReportedArrival_ProjectsAllUnitTypesWithoutChangingIntel(
            int currentTick,
            bool arrived
        )
        {
            Fleet fleet = CreateFleet("FLEET", _empire);
            _game.AttachNode(fleet, _coruscant);
            CapitalShip ship = AddCapitalShip(fleet, _empire, "SHIP");
            Officer cargo = CreateOfficer("CARGO", _empire);
            _game.AttachNode(cargo, ship);
            Officer officer = CreateOfficer("OFFICER", _empire);
            Regiment regiment = CreateRegiment("REGIMENT", _empire);
            SpecialForces specialForces = new()
            {
                InstanceID = "SPECIAL_FORCES",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter fighter = CreateStarfighter("FIGHTER", _empire);
            Building building = CreateBuilding("BUILDING", _empire);
            _coruscant.EnergyCapacity = 100;
            _game.AttachNode(officer, _coruscant);
            _game.AttachNode(regiment, _coruscant);
            _game.AttachNode(specialForces, _coruscant);
            _game.AttachNode(fighter, _coruscant);
            _game.AttachNode(building, _coruscant);
            IMovable[] units = { fleet, ship, officer, regiment, specialForces, fighter, building };
            foreach (IMovable unit in units)
            {
                unit.Movement = TestMovement.Create(
                    transitTicks: 20,
                    ticksElapsed: 15,
                    destinationPlanetInstanceID: _coruscant.InstanceID
                );
                if (unit is IManufacturable manufactured)
                    manufactured.ManufacturingStatus = ManufacturingStatus.Delivering;
            }
            new FogOfWarRecorder().RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);
            Officer ownOfficer = CreateOfficer("OWN_OFFICER", _alliance);
            ownOfficer.Movement = TestMovement.Create(transitTicks: 20, ticksElapsed: 15);
            _game.AttachNode(ownOfficer, _hoth);
            _game.CurrentTick = currentTick;

            GalaxyMap factionView = _queries.BuildFactionView(_alliance);
            Planet view = factionView
                .GetChildren<Planet>(recursive: true)
                .Single(planet => planet.InstanceID == _coruscant.InstanceID);
            List<IMovable> observed = view.GetChildren<IMovable>(recursive: true)
                .Where(unit => unit.GetOwnerInstanceID() == _empire.InstanceID)
                .ToList();

            Assert.AreEqual(units.Length + 1, observed.Count);
            foreach (IMovable unit in observed)
            {
                Assert.AreEqual(arrived, unit.GetTransitMovement() == null, unit.InstanceID);
                if (unit is IManufacturable manufactured)
                    Assert.AreEqual(
                        arrived ? ManufacturingStatus.Complete : ManufacturingStatus.Delivering,
                        manufactured.ManufacturingStatus,
                        unit.InstanceID
                    );
            }
            Assert.AreSame(
                ownOfficer,
                factionView
                    .GetChildren<Officer>(recursive: true)
                    .Single(unit => unit.InstanceID == ownOfficer.InstanceID)
            );
            Assert.IsNotNull(ownOfficer.Movement);
            foreach (IMovable unit in units)
            {
                Assert.IsNotNull(unit.Movement);
                Assert.AreEqual(15, unit.Movement.TicksElapsed);
                Assert.IsFalse(unit.Movement.IsObservation);
            }
            PlanetSnapshot stored = _alliance.Fog.Snapshots[_coreSector.InstanceID].Planets[
                _coruscant.InstanceID
            ];
            Assert.IsNotNull(stored.Fleets.Single().Movement);
            Assert.AreEqual(10, stored.Fleets.Single().Movement.ObservedAtTick);
            Assert.AreEqual(
                ManufacturingStatus.Delivering,
                stored.Buildings.Single().ManufacturingStatus
            );
        }

        [Test]
        public void BuildFactionView_ReportedFleetArrives_OmitsPrivateModDataFromShip()
        {
            Fleet fleet = CreateFleet("FLEET", _empire);
            _game.AttachNode(fleet, _coruscant);
            AddCapitalShip(fleet, _empire, "SHIP");
            fleet.Movement = TestMovement.Create(transitTicks: 3);
            new FogOfWarRecorder().RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);
            PlanetSnapshot stored = _alliance.Fog.Snapshots[_coreSector.InstanceID].Planets[
                _coruscant.InstanceID
            ];
            CapitalShip ship = stored.Fleets.Single().GetChildren<CapitalShip>().Single();
            ModData data = new("patrol");
            data.Set(ship, "origin", "secret");
            _game.CurrentTick = 13;

            Fleet arrived = _queries
                .BuildFactionView(_alliance)
                .GetChildren<Fleet>(recursive: true)
                .Single(item => item.InstanceID == fleet.InstanceID);

            Assert.IsNull(arrived.Movement);
            Assert.IsFalse(
                data.TryGet(arrived.GetChildren<CapitalShip>().Single(), "origin", out _)
            );
            Assert.IsTrue(data.TryGet(ship, "origin", out _));
        }

        [TestCase(14, false, false, 2, 0)]
        [TestCase(15, false, false, 0, 2)]
        [TestCase(15, true, false, 0, 0)]
        [TestCase(15, false, true, 0, 2)]
        [TestCase(15, true, true, 0, 0)]
        public void BuildFactionView_RedirectedOfficers_UsesFinalArrivalAndCurrentVisibility(
            int tick,
            bool destinationVisible,
            bool destinationBuiltFirst,
            int expectedAtFirstStop,
            int expectedAtDestination
        )
        {
            MakeTatooineImperial();
            Planet firstStop = destinationBuiltFirst ? _tatooine : _coruscant;
            Planet destination = destinationBuiltFirst ? _coruscant : _tatooine;
            foreach (string id in new[] { "FIRST", "SECOND" })
            {
                Officer officer = CreateOfficer(id, _empire);
                _game.AttachNode(officer, firstStop);
                officer.Movement = TestMovement.Create(transitTicks: 2);
                officer.Movement.Redirect(
                    new MovementLeg(3, default, destination.InstanceID),
                    firstStop.InstanceID,
                    _hoth.InstanceID
                );
            }
            FogOfWarRecorder recorder = new();
            recorder.RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);
            recorder.RecordEspionageSnapshot(_alliance, _tatooine, _outerRim, 10);
            if (destinationVisible)
            {
                Fleet fleet = CreateFleet("OBSERVER", _alliance);
                _game.AttachNode(fleet, destination);
                AddCapitalShip(fleet, _alliance, "SHIP");
            }
            _game.CurrentTick = tick;

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            var planets = view.GetChildren<Planet>(recursive: true).ToDictionary(p => p.InstanceID);
            var incoming = planets[firstStop.InstanceID].GetChildren<Officer>();
            var arrived = planets[destination.InstanceID].GetChildren<Officer>();

            Assert.AreEqual(expectedAtFirstStop, incoming.Count);
            Assert.AreEqual(expectedAtDestination, arrived.Count);
            Assert.IsTrue(incoming.All(officer => officer.Movement != null));
            Assert.IsTrue(
                arrived.All(officer =>
                    officer.Movement == null
                    && officer.GetParent() == planets[destination.InstanceID]
                )
            );
            Assert.AreEqual(2, firstStop.GetChildren<Officer>().Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BuildFactionView_PassengerDueBeforeFleet_ProjectsOnlyPassenger(bool visible)
        {
            Fleet inbound = CreateFleet("INBOUND", _empire);
            _game.AttachNode(inbound, _coruscant);
            CapitalShip ship = AddCapitalShip(inbound, _empire, "SHIP");
            Officer passenger = CreateOfficer("PASSENGER", _empire);
            _game.AttachNode(passenger, ship);
            inbound.Movement = TestMovement.Create(transitTicks: 10);
            passenger.Movement = TestMovement.Create(transitTicks: 3);
            new FogOfWarRecorder().RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);
            if (visible)
            {
                Fleet scout = CreateFleet("SCOUT", _alliance);
                _game.AttachNode(scout, _coruscant);
                AddCapitalShip(scout, _alliance, "SCOUT_SHIP");
            }
            _game.CurrentTick = 13;

            Fleet reported = _queries
                .BuildFactionView(_alliance)
                .GetChildren<Fleet>(recursive: true)
                .Single(fleet => fleet.InstanceID == inbound.InstanceID);
            IMovable observed = reported.GetChildren<Officer>(recursive: true).Single();

            Assert.IsNull(observed.Movement);
            Assert.AreSame(reported.Movement, observed.GetTransitMovement());
            Assert.AreEqual(10, reported.Movement.ObservedAtTick);
            Assert.IsNotNull(passenger.Movement);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BuildFactionView_ReportedDecoyArrives_PreservesEarlierViewAndRoster(
            bool disabled
        )
        {
            Mission mission = CreateMission("MISSION", _empire, _coruscant);
            _game.AttachNode(mission, _coruscant);
            Officer officer = CreateOfficer("DECOY", _empire);
            officer.IsEnabled = !disabled;
            mission.AddDecoyParticipant(officer);
            _game.AttachNode(officer, mission);
            officer.Movement = TestMovement.Create(transitTicks: 3);
            new FogOfWarRecorder().RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);

            _game.CurrentTick = 12;
            GalaxyMap earlier = _queries.BuildFactionView(_alliance);
            _game.CurrentTick = 13;
            GalaxyMap current = _queries.BuildFactionView(_alliance);

            Officer Decoy(GalaxyMap view) =>
                (Officer)
                    view.GetChildren<Mission>(recursive: true)
                        .Single()
                        .GetDecoyParticipants(includeDisabled: true)
                        .Single();
            Assert.IsNull(Decoy(current).Movement);
            Assert.AreEqual(!disabled, Decoy(current).IsActive());
            Assert.AreEqual(10, Decoy(earlier).Movement.ObservedAtTick);
            Assert.IsFalse(officer.Movement.IsObservation);
        }

        [TestCase(null, false)]
        [TestCase(10, true)]
        public void BuildFactionView_UnrelatedReport_PreservesKnownOrUnknownArrivalTime(
            int? observedAtTick,
            bool arrived
        )
        {
            Officer officer = CreateOfficer("TRAVELLER", _empire);
            officer.Movement = TestMovement.Create(transitTicks: 20, ticksElapsed: 15);
            _game.AttachNode(officer, _coruscant);
            FogOfWarRecorder recorder = new();
            recorder.RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);
            PlanetSnapshot stored = _alliance.Fog.Snapshots[_coreSector.InstanceID].Planets[
                _coruscant.InstanceID
            ];
            stored.Officers.Single().Movement = TestMovement.Create(
                transitTicks: 20,
                ticksElapsed: 15,
                isObservation: true,
                observedAtTick: observedAtTick
            );
            Officer unrelated = CreateOfficer("UNRELATED", _empire);
            _game.AttachNode(unrelated, _coruscant);
            recorder.RecordSelectedObservations(_game, _alliance, new[] { unrelated }, 14);
            _game.CurrentTick = 15;

            Officer projected = _queries
                .BuildFactionView(_alliance)
                .GetChildren<Officer>(recursive: true)
                .Single(unit => unit.InstanceID == officer.InstanceID);

            Assert.AreEqual(arrived, projected.Movement == null);
            Assert.AreEqual(14, stored.TickCaptured);
            Assert.AreEqual(
                observedAtTick,
                stored
                    .Officers.Single(unit => unit.InstanceID == officer.InstanceID)
                    .Movement.ObservedAtTick
            );
        }

        [Test]
        public void BuildFactionView_DivertedFleet_OnlyHiddenPlanetUsesLastReport()
        {
            Fleet enemy = CreateFleet("ENEMY", _empire);
            enemy.Movement = TestMovement.Create(transitTicks: 5);
            _game.AttachNode(enemy, _coruscant);
            AddCapitalShip(enemy, _empire, "ENEMY_SHIP");
            new FogOfWarRecorder().RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);
            _game.MoveNode(enemy, _tatooine);
            _game.CurrentTick = 14;

            Fleet known = _queries
                .BuildFactionView(_alliance)
                .GetChildren<Fleet>(recursive: true)
                .Single(f => f.InstanceID == enemy.InstanceID);
            Assert.AreEqual(_coruscant.InstanceID, known.GetParentOfType<Planet>().InstanceID);
            Fleet scout = CreateFleet("SCOUT", _alliance);
            _game.AttachNode(scout, _coruscant);
            AddCapitalShip(scout, _alliance, "SCOUT_SHIP");

            GalaxyMap visible = _queries.BuildFactionView(_alliance);

            Assert.IsFalse(
                visible
                    .GetChildren<Fleet>(recursive: true)
                    .Any(f => f.InstanceID == enemy.InstanceID)
            );
            Assert.AreEqual(
                _coruscant.InstanceID,
                _alliance.Fog.EntityLastSeenAt[enemy.InstanceID]
            );
        }

        [Test]
        public void BuildFactionView_PassengerSeenAshore_ShowsOnlyCurrentLocation()
        {
            Fleet enemy = CreateFleet("ENEMY", _empire);
            _game.AttachNode(enemy, _coruscant);
            CapitalShip ship = AddCapitalShip(enemy, _empire, "SHIP");
            Officer passenger = CreateOfficer("PASSENGER", _empire);
            _game.AttachNode(passenger, ship);
            enemy.Movement = TestMovement.Create(transitTicks: 5);
            new FogOfWarRecorder().RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);
            _game.MoveNode(passenger, _coruscant);
            Fleet scout = CreateFleet("SCOUT", _alliance);
            _game.AttachNode(scout, _coruscant);
            AddCapitalShip(scout, _alliance, "SCOUT_SHIP");
            _game.CurrentTick = 14;

            GalaxyMap visible = _queries.BuildFactionView(_alliance);

            CollectionAssert.AreEqual(
                new[] { _coruscant.InstanceID },
                visible
                    .GetChildren<Officer>(recursive: true)
                    .Where(officer => officer.InstanceID == passenger.InstanceID)
                    .Select(officer => officer.ParentInstanceID)
            );
            Fleet inbound = visible
                .GetChildren<Fleet>(recursive: true)
                .Single(fleet => fleet.InstanceID == enemy.InstanceID);
            Assert.AreEqual(10, inbound.Movement.ObservedAtTick);
            Assert.AreEqual(
                ship.InstanceID,
                _alliance
                    .Fog.Snapshots[_coreSector.InstanceID]
                    .Planets[_coruscant.InstanceID]
                    .Fleets.Single()
                    .GetChildren<Officer>(recursive: true)
                    .Single()
                    .ParentInstanceID
            );
        }

        [Test]
        public void BuildFactionView_CurrentVisibility_DoesNotInventArrivedEnemyFleet()
        {
            Fleet enemy = CreateFleet("ENEMY", _empire);
            enemy.Movement = TestMovement.Create(transitTicks: 20, ticksElapsed: 15);
            _game.AttachNode(enemy, _coruscant);
            AddCapitalShip(enemy, _empire, "ENEMY_SHIP");
            new FogOfWarRecorder().RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);
            Fleet own = CreateFleet("OWN", _alliance);
            _game.AttachNode(own, _coruscant);
            AddCapitalShip(own, _alliance, "OWN_SHIP");
            _game.CurrentTick = 15;

            Assert.IsFalse(
                _queries
                    .BuildFactionView(_alliance)
                    .GetChildren<Fleet>(recursive: true)
                    .Any(fleet => fleet.InstanceID == enemy.InstanceID)
            );
        }

        [Test]
        public void IsPlanetControlVisible_UnexploredWorld_OnlyCorePoliticsArePublic()
        {
            Assert.IsTrue(_queries.IsPlanetControlVisible(_coruscant, _alliance));
            Assert.IsFalse(_queries.IsPlanetControlVisible(_tatooine, _alliance));
        }

        [Test]
        public void IsPlanetControlVisible_ExploredCorePlanet_ReceivesPoliticalChangesWithoutFleet()
        {
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 1);

            Assert.IsTrue(_queries.IsPlanetControlVisible(_coruscant, _alliance));
        }

        [Test]
        public void BuildFactionView_HiddenSuppressionSource_PreservesSectorPresence()
        {
            Fleet fleet = new() { OwnerInstanceID = _empire.InstanceID };
            _game.AttachNode(fleet, _coruscant);
            CapitalShip ship = new()
            {
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                SectorSuppression = 2,
            };
            _game.AttachNode(ship, fleet);

            PlanetSector viewSector = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _coreSector.InstanceID);

            Assert.IsFalse(
                viewSector
                    .GetChildren<Planet>()
                    .SelectMany(planet => planet.GetChildren<Fleet>())
                    .SelectMany(candidate => candidate.GetChildren<CapitalShip>())
                    .Any(candidate => candidate.InstanceID == ship.InstanceID)
            );
            Assert.AreEqual(2, viewSector.GetSectorSuppressionDivisor());
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void BuildFactionView_KnownMissionParticipant_PreservesRoster(
            bool decoy,
            bool disabled
        )
        {
            Mission mission = CreateMission("MISSION", _empire, _coruscant);
            _game.AttachNode(mission, _coruscant);
            Officer officer = CreateOfficer("OFFICER", _empire);
            officer.IsEnabled = !disabled;
            if (decoy)
                mission.AddDecoyParticipant(officer);
            _game.AttachNode(officer, mission);
            new FogOfWarRecorder().RecordSelectedObservations(
                _game,
                _alliance,
                new[] { officer },
                10
            );

            Mission observed = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _coruscant.InstanceID)
                .GetChildren<Mission>()
                .Single();

            Assert.AreEqual(
                officer.InstanceID,
                observed.GetAllParticipants(includeDisabled: true).Single().InstanceID
            );
            Assert.AreEqual(
                !disabled,
                observed.GetAllParticipants(includeDisabled: true).Single().IsActive()
            );
            Assert.AreEqual(
                decoy ? 1 : 0,
                observed.GetDecoyParticipants(includeDisabled: true).Count
            );
        }

        [TestCase(PlanetIntelligenceCategory.Officers, false)]
        [TestCase(PlanetIntelligenceCategory.Missions, false)]
        [TestCase(PlanetIntelligenceCategory.Missions, true)]
        public void BuildFactionView_SoleEnemyDiplomatCaptured_HidesRememberedMission(
            PlanetIntelligenceCategory category,
            bool reload
        )
        {
            _game.SetConfig(TestConfig.Create());
            Officer officer = CreateOfficer("DIPLOMAT", _empire);
            Mission mission = new DiplomacyMission
            {
                InstanceID = "DIPLOMACY",
                OwnerInstanceID = _empire.InstanceID,
                LocationInstanceID = _hoth.InstanceID,
            };
            _game.AttachNode(mission, _hoth);
            _game.AttachNode(officer, mission);
            mission.Initiate(10);
            using GameSession session = new(_game, TestGameData.Create(_game.Config));
            new FogOfWarRecorder().RecordIntelligenceSnapshot(
                _alliance,
                _hoth,
                _outerRim,
                10,
                category
            );

            bool captured = session
                .GetService<CaptiveCommands>()
                .TryCaptureOfficer(officer, _alliance, canEscape: false);

            Assert.IsTrue(captured);
            Assert.IsNull(mission.GetParent());
            GameRoot game = reload
                ? SerializationHelper.Deserialize<GameRoot>(SerializationHelper.Serialize(_game))
                : _game;
            Faction observer = game.GetFactionByOwnerInstanceID(_alliance.InstanceID);

            Planet viewPlanet = new FogOfWarQueries(game)
                .BuildFactionView(observer)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _outerRim.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _hoth.InstanceID);

            Assert.IsEmpty(viewPlanet.GetChildren<Mission>(includeDisabled: true));
        }

        [Test]
        public void BuildFactionView_UnexploredPlanet_EmptySnapshot()
        {
            Assert.AreEqual(
                2,
                _game.Galaxy.GetChildren<PlanetSector>().Count,
                "Setup should have added 2 sectors to galaxy"
            );
            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Assert.AreEqual(
                2,
                view.GetChildren<PlanetSector>().Count,
                "BuildFactionView should return galaxy with 2 sectors"
            );

            Planet viewTatooine = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "TATOOINE");

            Assert.AreEqual(0, viewTatooine.GetChildren<Officer>().Count);
            Assert.AreEqual(0, viewTatooine.GetChildren<Fleet>().Count);
            Assert.AreEqual(0, viewTatooine.GetChildren<Regiment>().Count);
        }

        [Test]
        public void BuildFactionView_UnexploredPlanet_PreservesTypeID()
        {
            _tatooine.TypeID = "PLTAT01";

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Planet viewTatooine = view.GetChildren<PlanetSector>()
                .First(sector => sector.InstanceID == _outerRim.InstanceID)
                .GetChildren<Planet>()
                .First(planet => planet.InstanceID == _tatooine.InstanceID);

            Assert.AreEqual(_tatooine.TypeID, viewTatooine.TypeID);
        }

        [Test]
        public void BuildFactionView_UnexploredOwnedPlanet_HidesStatus()
        {
            _coruscant.EnergyCapacity = 7;
            _coruscant.NumRawResourceNodes = 5;

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.IsNull(
                viewCoruscant.OwnerInstanceID,
                "Unexplored planet must not reveal its owner"
            );
            Assert.AreEqual(
                0,
                viewCoruscant.EnergyCapacity,
                "Unexplored planet must not reveal capacity"
            );
            Assert.AreEqual(
                0,
                viewCoruscant.NumRawResourceNodes,
                "Unexplored planet must not reveal resources"
            );
            Assert.IsFalse(
                viewCoruscant.IsColonized,
                "Unexplored planet must not reveal colonization"
            );
            Assert.AreEqual(
                "Coruscant",
                viewCoruscant.GetDisplayName(),
                "Planet identity stays known"
            );
        }

        [Test]
        public void BuildFactionView_OwnFleetInTransitToUnexploredPlanet_ShowsFleetWithoutLivePlanetData()
        {
            _coruscant.EnergyCapacity = 7;

            Fleet ownFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(ownFleet, _coruscant);
            _game.AttachNode(
                new CapitalShip { InstanceID = "cs1", OwnerInstanceID = _alliance.InstanceID },
                ownFleet
            );
            ownFleet.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 0);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Fleet>().Count(f => f.InstanceID == "FLEET1"),
                "Own in-transit fleet must be visible heading to the planet"
            );
            Assert.IsNull(
                viewCoruscant.OwnerInstanceID,
                "An in-transit fleet must not reveal the unvisited destination's owner"
            );
            Assert.AreEqual(
                0,
                viewCoruscant.EnergyCapacity,
                "An in-transit fleet must not reveal the unvisited destination's capacity"
            );
        }

        [Test]
        public void BuildFactionView_UnexploredCore_ShowsPoliticalStateWithoutRevealingUnits()
        {
            _coruscant.PopularSupport[_alliance.InstanceID] = 35;
            _coruscant.IsInUprising = true;
            _game.AttachNode(CreateOfficer("HIDDEN", _empire), _coruscant);
            _tatooine.PopularSupport[_alliance.InstanceID] = 45;
            _tatooine.IsInUprising = true;

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet core = view.GetChildren<Planet>(recursive: true)
                .Single(planet => planet.InstanceID == _coruscant.InstanceID);
            Assert.IsTrue(core.IsUnexploredView);
            Assert.IsTrue(core.IsInUprising);
            Assert.AreEqual(35, core.PopularSupport[_alliance.InstanceID]);
            Assert.AreNotSame(_coruscant.PopularSupport, core.PopularSupport);
            Assert.IsEmpty(core.GetChildren<Officer>());
            Assert.IsFalse(_coruscant.WasVisitedBy(_alliance.InstanceID));

            Planet rim = view.GetChildren<Planet>(recursive: true)
                .Single(planet => planet.InstanceID == _tatooine.InstanceID);
            Assert.IsTrue(rim.IsUnexploredView);
            Assert.IsFalse(rim.IsInUprising);
            Assert.IsEmpty(rim.PopularSupport);
        }

        [Test]
        public void BuildFactionView_SnapshotPlanet_ReturnsVisitedViewPlanet()
        {
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .First(planet => planet.InstanceID == _coruscant.InstanceID);

            Assert.IsTrue(viewCoruscant.WasVisitedBy(_alliance.InstanceID));
            Assert.IsFalse(viewCoruscant.IsUnexploredView);
        }

        [Test]
        public void BuildFactionView_VisiblePlanet_UsesLiveData()
        {
            Officer leia = CreateOfficer("LEIA", _alliance);
            _game.AttachNode(leia, _hoth);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            Assert.AreEqual(1, viewHoth.GetChildren<Officer>().Count);
            Assert.AreEqual("LEIA", viewHoth.GetChildren<Officer>()[0].InstanceID);
        }

        [Test]
        public void BuildFactionView_LivePlanet_ModifyingViewDoesNotAffectGame()
        {
            Officer leia = CreateOfficer("LEIA", _alliance);
            _game.AttachNode(leia, _hoth);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            viewHoth.RemoveChildren<Officer>(_ => true);

            Assert.AreEqual(1, _hoth.GetChildren<Officer>().Count);
        }

        [Test]
        public void BuildFactionView_LivePlanet_BuildingsPreserved()
        {
            Building groundFacility = CreateBuilding("BLDG1", _alliance);
            Building orbitStation = CreateBuilding("BLDG2", _alliance);
            _hoth.AddTestChild(groundFacility);
            _hoth.AddTestChild(orbitStation);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            Assert.AreEqual(2, viewHoth.GetChildren<Building>().Count);
        }

        [Test]
        public void BuildFactionView_OwnedPlanetWithInboundEnemyBuilding_ShowsReservedFacility()
        {
            _hoth.EnergyCapacity = 1;
            Building stationedBuilding = CreateBuilding("STATIONED", _alliance);
            Building inboundBuilding = CreateBuilding(
                "INBOUND",
                _empire,
                ManufacturingStatus.Delivering
            );
            inboundBuilding.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            _hoth.AddTestChild(stationedBuilding);
            _hoth.AddTestChild(inboundBuilding);

            Planet viewHoth = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _outerRim.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _hoth.InstanceID);

            CollectionAssert.AreEquivalent(
                new[] { stationedBuilding.InstanceID, inboundBuilding.InstanceID },
                viewHoth.GetChildren<Building>().Select(building => building.InstanceID)
            );
            Assert.AreNotSame(
                inboundBuilding,
                viewHoth
                    .GetChildren<Building>()
                    .Single(building => building.InstanceID == inboundBuilding.InstanceID)
            );
            Assert.AreEqual(2, viewHoth.AllocatedEnergy);
        }

        [Test]
        public void BuildFactionView_LiveEnemyPlanetWithHiddenBuilding_ShowsCurrentReservedEnergy()
        {
            _coruscant.EnergyCapacity = 3;
            _coruscant.AllocatedEnergy = 1;
            new FogOfWarRecorder().RecordIntelligenceSnapshot(
                _alliance,
                _coruscant,
                _coreSector,
                10,
                PlanetIntelligenceCategory.Planet
            );
            Building stationedBuilding = CreateBuilding("STATIONED", _empire);
            Building hiddenBuilding = CreateBuilding(
                "HIDDEN",
                _empire,
                ManufacturingStatus.Building
            );
            _coruscant.AddTestChild(stationedBuilding);
            _coruscant.AddTestChild(hiddenBuilding);
            Fleet observerFleet = CreateFleet("OBSERVER", _alliance);
            _game.AttachNode(observerFleet, _coruscant);
            AddCapitalShip(observerFleet, _alliance, "OBSERVER_SHIP");

            Planet viewCoruscant = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _coruscant.InstanceID);

            CollectionAssert.AreEqual(
                new[] { stationedBuilding.InstanceID },
                viewCoruscant.GetChildren<Building>().Select(building => building.InstanceID)
            );
            Assert.AreEqual(2, viewCoruscant.AllocatedEnergy);
        }

        [Test]
        public void BuildFactionView_NotVisibleWithSnapshot_UsesSnapshotData()
        {
            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _coruscant);

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(1, viewCoruscant.GetChildren<Officer>().Count);
            Assert.AreEqual("VADER", viewCoruscant.GetChildren<Officer>()[0].InstanceID);
        }

        [Test]
        public void BuildFactionView_Snapshot_ModifyingViewDoesNotAffectSnapshot()
        {
            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _coruscant);

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            viewCoruscant.RemoveChildren<Officer>(_ => true);

            PlanetSectorSnapshot sectorSnapshot = _alliance.Fog.Snapshots["CORE_SECTOR"];
            PlanetSnapshot snapshot = sectorSnapshot.Planets["CORUSCANT"];

            Assert.AreEqual(1, snapshot.Officers.Count);
        }

        [Test]
        public void BuildFactionView_SnapshotBuildings_Visible()
        {
            Building facility = CreateBuilding("BLDG1", _empire);
            _coruscant.AddTestChild(facility);

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(1, viewCoruscant.GetChildren<Building>().Count);
        }

        [Test]
        public void BuildFactionView_UnownedCorePlanet_UsesCurrentPopularSupport()
        {
            _coruscant.PopularSupport["FNALL1"] = 50;
            _coruscant.EnergyCapacity = 8;

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);
            _coruscant.PopularSupport["FNALL1"] = 25;
            _coruscant.EnergyCapacity = 3;

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(25, viewCoruscant.PopularSupport["FNALL1"]);
            Assert.AreEqual(8, viewCoruscant.EnergyCapacity);
        }

        [Test]
        public void BuildFactionView_UnownedCorePlanet_UsesCurrentUprisingState()
        {
            _coruscant.IsInUprising = false;
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);
            _coruscant.IsInUprising = true;

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.IsTrue(viewCoruscant.IsInUprising);
        }

        [Test]
        public void BuildFactionView_Snapshot_PreservesObservedResources()
        {
            _coruscant.NumRawResourceNodes = 5;

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(5, viewCoruscant.NumRawResourceNodes);
        }

        [Test]
        public void BuildFactionView_FleetLeaves_UsesSnapshot()
        {
            _coruscant.NumRawResourceNodes = 5;
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "CS1");

            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _coruscant);

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            _game.MoveNode(allianceFleet, _hoth);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(1, viewCoruscant.GetChildren<Officer>().Count);
            Assert.AreEqual(5, viewCoruscant.NumRawResourceNodes);
        }

        [Test]
        public void BuildFactionView_FleetMoves_FleetNotDuplicated()
        {
            Fleet fleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(fleet, _hoth);
            _game.AttachNode(
                new CapitalShip { InstanceID = "cs1", OwnerInstanceID = _alliance.InstanceID },
                fleet
            );

            _game.MoveNode(fleet, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");
            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                0,
                viewHoth.GetChildren<Fleet>().Count(f => f.InstanceID == "FLEET1"),
                "Fleet must not remain at the origin planet"
            );
            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Fleet>().Count(f => f.InstanceID == "FLEET1"),
                "Fleet must appear at its destination"
            );

            int totalOccurrences = view.GetChildren<PlanetSector>()
                .SelectMany(s => s.GetChildren<Planet>())
                .Sum(p => p.GetChildren<Fleet>().Count(f => f.InstanceID == "FLEET1"));
            Assert.AreEqual(
                1,
                totalOccurrences,
                "Fleet must appear exactly once across the entire faction view"
            );
        }

        [Test]
        public void BuildFactionView_OwnFleetInTransit_DestinationUsesSnapshot()
        {
            _coruscant.NumRawResourceNodes = 5;
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            Fleet ownFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(ownFleet, _coruscant);
            _game.AttachNode(
                new CapitalShip { InstanceID = "cs1", OwnerInstanceID = _alliance.InstanceID },
                ownFleet
            );
            ownFleet.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 0);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Fleet>().Count(f => f.InstanceID == "FLEET1"),
                "Own in-transit fleet must be visible at its destination"
            );
            Assert.AreEqual(
                5,
                viewCoruscant.NumRawResourceNodes,
                "In transit must not grant live vision -- destination stays on the observed snapshot"
            );
        }

        [Test]
        public void BuildFactionView_OwnFleetArrived_DestinationUsesLive()
        {
            _coruscant.NumRawResourceNodes = 5;
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            Fleet ownFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(ownFleet, _coruscant);
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "cs1",
                    OwnerInstanceID = _alliance.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                ownFleet
            );
            ownFleet.Movement = null;

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Fleet>().Count(f => f.InstanceID == "FLEET1"),
                "Own arrived fleet must be visible"
            );
            Assert.AreEqual(
                5,
                viewCoruscant.NumRawResourceNodes,
                "An arrived fleet grants live vision of the destination"
            );
        }

        [Test]
        public void BuildFactionView_LivePlanet_StaleSnapshotFriendlyFleet_NotShown()
        {
            // Fleet A is snapshotted at coruscant, then moves away.
            // Fleet B (a different friendly fleet) arrives and makes the planet live.
            // The view must show only Fleet B; the stale snapshot entry for Fleet A must not appear.
            Fleet fleetA = CreateFleet("FLEET_A", _alliance);
            _game.AttachNode(fleetA, _coruscant);
            _game.AttachNode(
                new CapitalShip { InstanceID = "cs_a", OwnerInstanceID = _alliance.InstanceID },
                fleetA
            );
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            _hoth.OwnerInstanceID = _alliance.InstanceID;
            _game.MoveNode(fleetA, _hoth);

            Fleet fleetB = CreateFleet("FLEET_B", _alliance);
            _game.AttachNode(fleetB, _coruscant);
            _game.AttachNode(
                new CapitalShip { InstanceID = "cs_b", OwnerInstanceID = _alliance.InstanceID },
                fleetB
            );

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Fleet>().Count,
                "Only the live fleet should appear"
            );
            Assert.AreEqual(
                "FLEET_B",
                viewCoruscant.GetChildren<Fleet>()[0].InstanceID,
                "Stale snapshot fleet must not bleed into live view"
            );
        }

        [Test]
        public void BuildFactionView_VaderMovesWithoutObservation_StaleIntelPersists()
        {
            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _coruscant);

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            MakeTatooineImperial();
            _game.MoveNode(vader, _tatooine);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Planet viewTatooine = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "TATOOINE");

            Assert.AreEqual(1, viewCoruscant.GetChildren<Officer>().Count);
            Assert.AreEqual("VADER", viewCoruscant.GetChildren<Officer>()[0].InstanceID);

            Assert.AreEqual(0, viewTatooine.GetChildren<Officer>().Count);
        }

        [Test]
        public void BuildFactionView_PlanetWithNoEntities_HandledCorrectly()
        {
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _tatooine, _outerRim, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewTatooine = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "TATOOINE");

            Assert.AreEqual(0, viewTatooine.GetChildren<Officer>().Count);
            Assert.AreEqual(0, viewTatooine.GetChildren<Fleet>().Count);
        }

        [Test]
        public void BuildFactionView_SectorWithMultiplePlanets_MixedVisibilityHandledCorrectly()
        {
            MakeTatooineImperial();
            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _tatooine);

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _tatooine, _outerRim, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewTatooine = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "TATOOINE");

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            Assert.AreEqual(1, viewTatooine.GetChildren<Officer>().Count);
        }

        [Test]
        public void BuildFactionView_NoSnapshotsAnywhere_AllPlanetsEmptySnapshots()
        {
            GalaxyMap view = _queries.BuildFactionView(_empire);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            Assert.AreEqual(0, viewHoth.GetChildren<Officer>().Count);
        }

        [Test]
        public void BuildFactionView_PlanetsWithSharedEntities_NoDuplicateEntitiesAcrossPlanets()
        {
            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _coruscant);

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            MakeTatooineImperial();
            _game.MoveNode(vader, _tatooine);
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _tatooine, _outerRim, 20);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            List<Officer> allOfficers = view.GetChildren<PlanetSector>()
                .SelectMany(s => s.GetChildren<Planet>())
                .SelectMany(p => p.GetChildren<Officer>())
                .ToList();

            int vaderCount = allOfficers.Count(o => o.InstanceID == "VADER");

            Assert.AreEqual(1, vaderCount);
        }

        [Test]
        public void BuildFactionView_EntitiesOnMultiplePlanets_PreservesInstanceIDs()
        {
            Officer vader = CreateOfficer("VADER", _empire);
            Fleet fleet = CreateFleet("DEATHSTAR", _empire);
            CapitalShip executor = new CapitalShip
            {
                InstanceID = "EX1",
                OwnerInstanceID = _empire.InstanceID,
            };
            Regiment regiment = CreateRegiment("STORMTROOPERS", _empire);
            _game.AttachNode(vader, _coruscant);
            _game.AttachNode(fleet, _coruscant);
            _game.AttachNode(executor, fleet);
            _game.AttachNode(regiment, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_empire);

            PlanetSector viewSector = view.GetChildren<PlanetSector>()
                .FirstOrDefault(s => s.InstanceID == "CORE_SECTOR");
            Assert.IsNotNull(viewSector, "CORE_SECTOR should exist in view");

            Planet viewPlanet = viewSector
                .GetChildren<Planet>()
                .FirstOrDefault(p => p.InstanceID == "CORUSCANT");
            Assert.IsNotNull(viewPlanet, "CORUSCANT should exist in view");

            Assert.AreEqual(
                "VADER",
                viewPlanet.GetChildren<Officer>()[0].InstanceID,
                "Officer InstanceID should be preserved"
            );
            Assert.AreEqual(
                "DEATHSTAR",
                viewPlanet.GetChildren<Fleet>()[0].InstanceID,
                "Fleet InstanceID should be preserved"
            );
            Assert.AreEqual(
                "STORMTROOPERS",
                viewPlanet.GetChildren<Regiment>()[0].InstanceID,
                "Regiment InstanceID should be preserved"
            );
        }

        [Test]
        public void BuildFactionView_CapturedFriendlyOfficerOnVisiblePlanet_ReturnsOfficer()
        {
            // The Alliance fleet supplies visibility independently of the captured officer.
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "CS1");

            Officer leia = CreateOfficer("LEIA", _alliance);
            leia.IsCaptured = true;
            _game.AttachNode(leia, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.IsTrue(
                viewCoruscant.GetChildren<Officer>().Any(o => o.InstanceID == "LEIA"),
                "Captured friendly officer must appear as live data on a visible planet"
            );
        }

        [Test]
        public void BuildFactionView_CaptorsPrisonerInTransit_DoesNotRevealPlanetOrOtherUnits()
        {
            Officer vader = CreateOfficer("VADER", _empire);
            vader.IsCaptured = true;
            vader.CaptorInstanceID = _alliance.InstanceID;
            vader.Movement = TestMovement.Create(
                transitTicks: 10,
                ticksElapsed: 2,
                movementGroupID: "PRISONER_TRANSFER"
            );
            _game.AttachNode(vader, _coruscant);
            Regiment hiddenRegiment = CreateRegiment("HIDDEN_REGIMENT", _empire);
            _game.AttachNode(hiddenRegiment, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");
            Officer viewPrisoner = viewCoruscant
                .GetChildren<Officer>()
                .Single(officer => officer.InstanceID == vader.InstanceID);

            Assert.IsTrue(viewCoruscant.IsUnexploredView);
            Assert.IsEmpty(viewCoruscant.GetChildren<Regiment>());
            Assert.AreNotSame(vader, viewPrisoner, "Enemy prisoners must remain view copies.");
            Assert.IsTrue(viewPrisoner.IsCaptured);
            Assert.AreEqual(_alliance.InstanceID, viewPrisoner.CaptorInstanceID);
            Assert.IsNotNull(viewPrisoner.Movement, "The prisoner must still appear in transit.");
            Assert.AreEqual(
                vader.Movement.MovementGroupID,
                viewPrisoner.Movement.MovementGroupID,
                "The projected prisoner must retain the escort movement group."
            );
        }

        [Test]
        public void BuildFactionView_CapturedFriendlyOfficerOnSnapshotPlanet_DoesNotRevealOfficer()
        {
            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _coruscant);
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            Officer leia = CreateOfficer("LEIA", _alliance);
            leia.IsCaptured = true;
            _game.AttachNode(leia, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.IsFalse(viewCoruscant.GetChildren<Officer>().Any(o => o.InstanceID == "LEIA"));
        }

        [Test]
        public void BuildFactionView_CapturedFriendlyOfficerOnUnexploredPlanet_DoesNotRevealOfficer()
        {
            Officer leia = CreateOfficer("LEIA", _alliance);
            leia.IsCaptured = true;
            _game.AttachNode(leia, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.IsFalse(viewCoruscant.GetChildren<Officer>().Any(o => o.InstanceID == "LEIA"));
        }

        [Test]
        public void BuildFactionView_OwnPlanet_ManufacturingQueueVisible()
        {
            _hoth.SetManufacturingDestinationID(ManufacturingType.Troop, "target");
            Building queuedBuilding = AddQueuedBuilding(_hoth, _alliance, "OWN_BUILDING", 25);

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(sector => sector.InstanceID == _outerRim.InstanceID)
                .GetChildren<Planet>()
                .First(planet => planet.InstanceID == _hoth.InstanceID);

            Assert.AreEqual(
                "target",
                viewHoth.GetManufacturingDestinationID(ManufacturingType.Troop)
            );
            Assert.AreSame(
                queuedBuilding,
                viewHoth.ManufacturingQueue[ManufacturingType.Building].Single()
            );
        }

        [Test]
        public void BuildFactionView_FleetAtEnemyPlanet_ManufacturingRemainsHidden()
        {
            _coruscant.SetManufacturingDestinationID(ManufacturingType.Ship, "hidden");
            AddQueuedBuilding(_coruscant, _empire, "HIDDEN_BUILDING", 25);
            Fleet fleet = CreateFleet("OBSERVING_FLEET", _alliance);
            _game.AttachNode(fleet, _coruscant);
            AddCapitalShip(fleet, _alliance, "OBSERVING_SHIP");

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .First(planet => planet.InstanceID == _coruscant.InstanceID);

            Assert.IsFalse(
                viewCoruscant
                    .GetChildren<Building>()
                    .Any(building => building.InstanceID == "HIDDEN_BUILDING")
            );
            Assert.IsEmpty(viewCoruscant.ManufacturingQueue);
            Assert.IsNull(viewCoruscant.GetManufacturingDestinationID(ManufacturingType.Ship));
            Assert.AreEqual(
                "hidden",
                _coruscant.GetManufacturingDestinationID(ManufacturingType.Ship)
            );
        }

        [Test]
        public void BuildFactionView_OwnPlanet_EnemyMissionsNotVisible()
        {
            // Empire owns coruscant; alliance runs a mission there.
            // Empire's view should not expose the alliance mission.
            Mission allianceMission = CreateMission("M1", _alliance, _coruscant);
            _game.AttachNode(allianceMission, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_empire);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                0,
                viewCoruscant.GetChildren<Mission>().Count,
                "Enemy missions should not be visible on your own planet"
            );
        }

        [Test]
        public void BuildFactionView_OwnPlanet_OwnMissionsVisible()
        {
            // Empire owns coruscant and runs a mission there.
            // Empire's view SHOULD show their own mission.
            // NOTE: This test is RED until BuildFactionView exposes own-faction missions.
            _coruscant.PopularSupport["FNALL1"] = 50;
            Mission empireMission = CreateMission("M1", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);
            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _coruscant);
            _game.MoveNode(vader, empireMission);

            GalaxyMap view = _queries.BuildFactionView(_empire);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Mission viewMission = viewCoruscant.GetChildren<Mission>().Single();
            Officer viewParticipant = viewMission
                .GetMainParticipants(includeDisabled: true)
                .Cast<Officer>()
                .Single();

            Assert.AreNotSame(empireMission, viewMission);
            Assert.AreNotSame(vader, viewParticipant);
            Assert.AreEqual(vader.InstanceID, viewParticipant.InstanceID);
        }

        [Test]
        public void BuildFactionView_RecursiveMissionOfficerAfterOrdinarySnapshot_ShowsOnlyOfficer()
        {
            Mission empireMission = CreateMission("MISSION", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);
            Officer officer = CreateOfficer("OFFICER", _empire);
            _game.AttachNode(officer, empireMission);
            SpecialForces hiddenSpecialForces = new SpecialForces
            {
                InstanceID = "HIDDEN_SPECIAL_FORCES",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(hiddenSpecialForces, empireMission);

            FogOfWarRecorder recorder = new FogOfWarRecorder();
            recorder.RecordIntelligenceSnapshot(
                _alliance,
                _coruscant,
                _coreSector,
                10,
                PlanetIntelligenceCategory.Officers,
                includeDescendants: true
            );
            recorder.RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 20);

            Planet viewCoruscant = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _coruscant.InstanceID);
            Mission viewMission = viewCoruscant.GetChildren<Mission>().Single();

            Assert.IsFalse(
                _alliance
                    .Fog.Snapshots[_coreSector.InstanceID]
                    .Planets[_coruscant.InstanceID]
                    .RevealedCategories.HasFlag(PlanetIntelligenceCategory.Missions)
            );
            CollectionAssert.AreEqual(
                new[] { officer.InstanceID },
                viewMission
                    .GetMainParticipants(includeDisabled: true)
                    .Select(participant => participant.InstanceID)
            );
            Assert.IsEmpty(viewMission.GetChildren<SpecialForces>(includeDisabled: true));
        }

        [Test]
        public void BuildFactionView_RecursiveMissionSpecialForcesAfterPlanetLoss_PreservesDecoyRole()
        {
            Mission empireMission = CreateMission("MISSION", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);
            Officer hiddenOfficer = CreateOfficer("HIDDEN_OFFICER", _empire);
            _game.AttachNode(hiddenOfficer, empireMission);
            SpecialForces decoy = new SpecialForces
            {
                InstanceID = "DECOY",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            empireMission.AddDecoyParticipant(decoy);
            _game.AttachNode(decoy, empireMission);

            FogOfWarRecorder recorder = new FogOfWarRecorder();
            recorder.RecordIntelligenceSnapshot(
                _alliance,
                _coruscant,
                _coreSector,
                10,
                PlanetIntelligenceCategory.SpecialForces,
                includeDescendants: true
            );
            recorder.RecordPlanetLossSnapshot(_alliance, _coruscant, _coreSector, 20);

            Planet viewCoruscant = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _coruscant.InstanceID);
            Mission viewMission = viewCoruscant.GetChildren<Mission>().Single();

            Assert.IsFalse(
                _alliance
                    .Fog.Snapshots[_coreSector.InstanceID]
                    .Planets[_coruscant.InstanceID]
                    .RevealedCategories.HasFlag(PlanetIntelligenceCategory.Missions)
            );
            Assert.IsFalse(
                _alliance
                    .Fog.Snapshots[_coreSector.InstanceID]
                    .Planets[_coruscant.InstanceID]
                    .RevealedCategories.HasFlag(PlanetIntelligenceCategory.SpecialForces)
            );
            Assert.IsEmpty(viewMission.GetChildren<Officer>(includeDisabled: true));
            CollectionAssert.AreEqual(
                new[] { decoy.InstanceID },
                viewMission
                    .GetDecoyParticipants(includeDisabled: true)
                    .Select(participant => participant.InstanceID)
            );
            Assert.IsEmpty(viewMission.GetMainParticipants(includeDisabled: true));
        }

        [Test]
        public void BuildFactionView_MissionParticipantMovesToPlanet_DoesNotShowEmptyMission()
        {
            Mission empireMission = CreateMission("MISSION", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);
            Officer officer = CreateOfficer("OFFICER", _empire);
            _game.AttachNode(officer, empireMission);
            FogOfWarRecorder recorder = new FogOfWarRecorder();
            recorder.RecordIntelligenceSnapshot(
                _alliance,
                _coruscant,
                _coreSector,
                10,
                PlanetIntelligenceCategory.Officers,
                includeDescendants: true
            );
            _game.MoveNode(officer, _coruscant);
            recorder.RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 20);

            Planet viewCoruscant = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _coruscant.InstanceID);

            CollectionAssert.AreEqual(
                new[] { officer.InstanceID },
                viewCoruscant
                    .GetChildren<Officer>(includeDisabled: true)
                    .Select(item => item.InstanceID)
            );
            Assert.IsEmpty(viewCoruscant.GetChildren<Mission>(includeDisabled: true));
        }

        [Test]
        public void BuildFactionView_ExplicitlySelectedMissionWithoutMissionCategory_ShowsParticipants()
        {
            Mission empireMission = CreateMission("MISSION", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);
            Officer officer = CreateOfficer("OFFICER", _empire);
            _game.AttachNode(officer, empireMission);
            SpecialForces decoy = new SpecialForces
            {
                InstanceID = "DECOY",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            empireMission.AddDecoyParticipant(decoy);
            _game.AttachNode(decoy, empireMission);

            new FogOfWarRecorder().RecordSelectedObservations(
                _game,
                _alliance,
                new[] { empireMission },
                10
            );

            PlanetSnapshot snapshot = _alliance.Fog.Snapshots[_coreSector.InstanceID].Planets[
                _coruscant.InstanceID
            ];
            Planet viewCoruscant = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _coruscant.InstanceID);
            Mission viewMission = viewCoruscant.GetChildren<Mission>().Single();

            Assert.IsFalse(
                snapshot.RevealedCategories.HasFlag(PlanetIntelligenceCategory.Missions)
            );
            CollectionAssert.AreEqual(
                new[] { officer.InstanceID },
                viewMission
                    .GetMainParticipants(includeDisabled: true)
                    .Select(participant => participant.InstanceID)
            );
            CollectionAssert.AreEqual(
                new[] { decoy.InstanceID },
                viewMission
                    .GetDecoyParticipants(includeDisabled: true)
                    .Select(participant => participant.InstanceID)
            );
        }

        [Test]
        public void BuildFactionView_LivePlanet_EspionageMissionIntelligenceRemainsVisible()
        {
            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _coruscant);

            Mission empireMission = CreateMission("M1", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);
            Officer agent = CreateOfficer("MISSION_AGENT", _empire);
            _game.AttachNode(agent, empireMission);

            FogOfWarRecorder recorder = new FogOfWarRecorder();
            recorder.RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);

            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "CS1");

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Officer>().Count,
                "Live officer (Vader) should be visible"
            );
            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Mission>().Count,
                "A mission revealed by espionage should remain visible with live planet intel"
            );
        }

        [Test]
        public void BuildFactionView_FleetAtEnemyPlanet_EnemyMissionsStillHidden()
        {
            // Alliance fleet sits at coruscant (empire planet).
            // Alliance should see units (live) but NOT empire missions running there.
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "CS1");

            Mission empireMission = CreateMission("M1", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                0,
                viewCoruscant.GetChildren<Mission>().Count,
                "Enemy missions should remain hidden even when a friendly fleet is present"
            );
        }

        [Test]
        public void BuildFactionView_FleetAtEnemyPlanet_EnemyOfficerVisible()
        {
            // Alliance fleet orbits coruscant (empire's planet) -> live view for _alliance.
            // Empire officer is stationed there (valid because the owner matches the planet).
            // Alliance live view should include the enemy officer.
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "CS1");

            Officer tarkin = CreateOfficer("PALPATINE", _empire);
            _game.AttachNode(tarkin, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Officer>().Count,
                "Enemy officer should be visible when you have live intel on the planet"
            );
            Assert.AreEqual("PALPATINE", viewCoruscant.GetChildren<Officer>()[0].InstanceID);
        }

        [Test]
        public void BuildFactionView_SnapshotPlanet_EntityAddedAfterSnapshot_NotVisible()
        {
            // Snapshot coruscant; then add a new officer after the snapshot is taken.
            // The new officer must NOT appear in the view.
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            Officer lateArrival = CreateOfficer("MOFF1", _empire);
            _game.AttachNode(lateArrival, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                0,
                viewCoruscant.GetChildren<Officer>().Count,
                "Officer added after snapshot should not appear in the view"
            );
        }

        [Test]
        public void BuildFactionView_SnapshotPlanet_BuildingQueuedAfterSnapshot_NotVisible()
        {
            _coruscant.EnergyCapacity = 1;
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            Building queuedBuilding = CreateBuilding(
                "BLDG_AFTER",
                _empire,
                ManufacturingStatus.Building
            );
            queuedBuilding.ConstructionCost = 100;
            queuedBuilding.BaseBuildSpeed = 1;
            queuedBuilding.BuildingType = BuildingType.Mine;

            ManufacturingCommands manufacturing = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game)
            );
            bool enqueued = manufacturing.Enqueue(_coruscant, queuedBuilding, _coruscant);

            Assert.IsTrue(enqueued);
            Assert.AreEqual(1, _coruscant.GetChildren<Building>().Count);
            Assert.AreEqual(ManufacturingStatus.Building, queuedBuilding.ManufacturingStatus);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.IsFalse(
                viewCoruscant.GetChildren<Building>().Any(b => b.InstanceID == "BLDG_AFTER")
            );
        }

        [Test]
        public void BuildFactionView_SnapshotQueuedBuildingOnFullLivePlanet_SkipsGhostBuilding()
        {
            _coruscant.EnergyCapacity = 5;

            Building queuedBuilding = CreateBuilding(
                "BLDG_GHOST",
                _empire,
                ManufacturingStatus.Building
            );
            queuedBuilding.ConstructionCost = 100;
            queuedBuilding.BaseBuildSpeed = 1;
            queuedBuilding.BuildingType = BuildingType.Mine;
            ManufacturingCommands manufacturing = new ManufacturingCommands(
                _game,
                new FleetCommands(_game),
                new ManufacturingQueries(_game)
            );
            Assert.IsTrue(manufacturing.Enqueue(_coruscant, queuedBuilding, _coruscant));
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            _game.DeleteNode(queuedBuilding);
            Building completedBuilding = CreateBuilding("BLDG_DONE", _empire);
            completedBuilding.BuildingType = BuildingType.Refinery;
            _game.AttachNode(completedBuilding, _coruscant);
            _coruscant.EnergyCapacity = 1;

            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "CS1");

            GalaxyMap view = null;
            Assert.DoesNotThrow(() => view = _queries.BuildFactionView(_alliance));

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");
            Assert.IsTrue(
                viewCoruscant
                    .GetChildren<Building>(includeDisabled: true)
                    .All(b => b.InstanceID != "BLDG_GHOST"),
                "Ghost building intel should be skipped when the view planet has no energy capacity"
            );
        }

        [Test]
        public void BuildFactionView_LivePlanet_StaleOwnSnapshotUnits_NotVisible()
        {
            // Snapshot hoth while alliance has a fleet there.
            // Fleet moves away; now stale in the snapshot.
            // Live view should show only what is actually on hoth, not the stale snapshot fleet.
            Fleet staleFleet = CreateFleet("FLEET_STALE", _alliance);
            _game.AttachNode(staleFleet, _hoth);
            AddCapitalShip(staleFleet, _alliance, "CS1");
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _hoth, _outerRim, 10);
            _game.MoveNode(staleFleet, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            Assert.AreEqual(
                0,
                viewHoth.GetChildren<Fleet>().Count,
                "Stale own-faction fleet should not appear"
            );
        }

        [Test]
        public void BuildFactionView_LivePlanet_RemovesAbsentEnemyUnitsFromSnapshot()
        {
            Fleet enemyFleet = CreateFleet("ENEMY_FLEET", _empire);
            Officer enemyOfficer = CreateOfficer("ENEMY_OFFICER", _empire);
            Regiment enemyRegiment = CreateRegiment("ENEMY_REGIMENT", _empire);
            SpecialForces enemySpecialForces = new SpecialForces
            {
                InstanceID = "ENEMY_SPECIAL_FORCES",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter enemyStarfighter = CreateStarfighter("ENEMY_STARFIGHTER", _empire);
            Building enemyBuilding = CreateBuilding("ENEMY_BUILDING", _empire);
            _coruscant.EnergyCapacity = 1;
            _game.AttachNode(enemyFleet, _coruscant);
            AddCapitalShip(enemyFleet, _empire, "ENEMY_SHIP");
            _game.AttachNode(enemyOfficer, _coruscant);
            _game.AttachNode(enemyRegiment, _coruscant);
            _game.AttachNode(enemySpecialForces, _coruscant);
            _game.AttachNode(enemyStarfighter, _coruscant);
            _game.AttachNode(enemyBuilding, _coruscant);
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            _game.DetachNode(enemyFleet);
            _game.DetachNode(enemyOfficer);
            _game.DetachNode(enemyRegiment);
            _game.DetachNode(enemySpecialForces);
            _game.DetachNode(enemyStarfighter);
            _game.DetachNode(enemyBuilding);
            Fleet allianceFleet = CreateFleet("ALLIANCE_FLEET", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "ALLIANCE_SHIP");

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .First(planet => planet.InstanceID == _coruscant.InstanceID);

            CollectionAssert.AreEqual(
                new[] { allianceFleet.InstanceID },
                viewCoruscant.GetChildren<Fleet>().Select(fleet => fleet.InstanceID)
            );
            Assert.IsFalse(
                viewCoruscant
                    .GetChildren<Officer>()
                    .Any(officer => officer.InstanceID == enemyOfficer.InstanceID)
            );
            Assert.IsFalse(
                viewCoruscant
                    .GetChildren<Regiment>()
                    .Any(regiment => regiment.InstanceID == enemyRegiment.InstanceID)
            );
            Assert.IsFalse(
                viewCoruscant
                    .GetChildren<SpecialForces>()
                    .Any(specialForces => specialForces.InstanceID == enemySpecialForces.InstanceID)
            );
            Assert.IsFalse(
                viewCoruscant
                    .GetChildren<Starfighter>()
                    .Any(starfighter => starfighter.InstanceID == enemyStarfighter.InstanceID)
            );
            Assert.IsFalse(
                viewCoruscant
                    .GetChildren<Building>()
                    .Any(building => building.InstanceID == enemyBuilding.InstanceID)
            );

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 20);
            PlanetSnapshot refreshedSnapshot = _alliance
                .Fog
                .Snapshots[_coreSector.InstanceID]
                .Planets[_coruscant.InstanceID];
            Assert.IsEmpty(refreshedSnapshot.Fleets);
            Assert.IsEmpty(refreshedSnapshot.Officers);
            Assert.IsEmpty(refreshedSnapshot.Regiments);
            Assert.IsEmpty(refreshedSnapshot.SpecialForces);
            Assert.IsEmpty(refreshedSnapshot.Starfighters);
            Assert.IsEmpty(refreshedSnapshot.Buildings);
            Assert.IsEmpty(_alliance.Fog.EntityLastSeenAt);
        }

        [Test]
        public void BuildFactionView_PlanetCapturedFromEnemy_UsesOnlyLiveUnits()
        {
            // Coruscant was empire's. Alliance took a snapshot when empire owned it;
            // capturing an empire fleet. Alliance then takes ownership.
            Fleet empireFleet = CreateFleet("EMPIRE_FLEET", _empire);
            CapitalShip destroyer = new CapitalShip
            {
                InstanceID = "SD1",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(empireFleet, _coruscant);
            _game.AttachNode(destroyer, empireFleet);
            Mission empireMission = CreateMission("M1", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _coruscant, _coreSector, 10);

            // Alliance takes ownership; empire units depart.
            _coruscant.OwnerInstanceID = _alliance.InstanceID;
            _game.MoveNode(empireFleet, _hoth);
            _game.DetachNode(empireMission);

            // Alliance officer now stationed on the captured planet.
            Officer leia = CreateOfficer("LEIA", _alliance);
            _game.AttachNode(leia, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Officer>().Count,
                "Live alliance officer should appear"
            );
            Assert.AreEqual("LEIA", viewCoruscant.GetChildren<Officer>()[0].InstanceID);
            Assert.IsEmpty(viewCoruscant.GetChildren<Fleet>());
            Assert.AreEqual(
                0,
                viewCoruscant.GetChildren<Mission>().Count,
                "An ordinary observation should not reveal enemy missions"
            );
        }

        [Test]
        public void BuildFactionView_OwnMission_OnEnemyPlanet_VisibleWithoutSnapshotOrFleet()
        {
            // Alliance runs a mission on coruscant (empire-owned).
            // No alliance fleet there, no prior snapshot.
            // Alliance should still see their own mission.
            Mission allianceMission = CreateMission("M1", _alliance, _coruscant);
            _game.AttachNode(allianceMission, _coruscant);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Mission>().Count,
                "Own mission on enemy planet should be visible without a snapshot or fleet"
            );
            Assert.AreEqual("M1", viewCoruscant.GetChildren<Mission>()[0].InstanceID);
        }

        [Test]
        public void BuildFactionView_OwnMission_OnNeutralPlanet_VisibleWithoutSnapshotOrFleet()
        {
            // Alliance runs a mission on tatooine (neutral, uncolonized).
            // No fleet, no snapshot.
            Mission allianceMission = CreateMission("M1", _alliance, _tatooine);
            _game.AttachNode(allianceMission, _tatooine);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewTatooine = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "TATOOINE");

            Assert.AreEqual(
                1,
                viewTatooine.GetChildren<Mission>().Count,
                "Own mission on neutral planet should be visible without a snapshot or fleet"
            );
            Assert.AreEqual("M1", viewTatooine.GetChildren<Mission>()[0].InstanceID);
        }

        [Test]
        public void BuildFactionView_OwnFleet_AtEnemyPlanet_PlanetLiveWithoutSnapshot()
        {
            // Alliance fleet arrives at coruscant (empire-owned). No prior snapshot.
            // Planet should be live and fleet visible.
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            _game.AttachNode(
                new CapitalShip { InstanceID = "cs1", OwnerInstanceID = _alliance.InstanceID },
                allianceFleet
            );

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Fleet>().Count,
                "Own fleet should be visible"
            );
            Assert.AreEqual("FLEET1", viewCoruscant.GetChildren<Fleet>()[0].InstanceID);
        }

        [Test]
        public void BuildFactionView_BlockadedOwnPlanet_ShowsOnlyPresentCompletedEnemyShips()
        {
            // Alliance owns Hoth; empire fleet is sitting at Hoth (not in transit).
            // Alliance should see the enemy fleet in their live view.
            Fleet empireFleet = CreateFleet("EMPIRE_FLEET", _empire);
            _game.AttachNode(empireFleet, _hoth);
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "cs1",
                    OwnerInstanceID = _empire.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                empireFleet
            );
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "building-ship",
                    OwnerInstanceID = _empire.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Building,
                },
                empireFleet
            );
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "delivering-ship",
                    OwnerInstanceID = _empire.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Delivering,
                },
                empireFleet
            );
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "incoming-ship",
                    OwnerInstanceID = _empire.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5),
                },
                empireFleet
            );

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            Assert.AreEqual(
                1,
                viewHoth.GetChildren<Fleet>().Count,
                "Stationary enemy fleet should be visible"
            );
            Assert.AreEqual("EMPIRE_FLEET", viewHoth.GetChildren<Fleet>()[0].InstanceID);
            CollectionAssert.AreEqual(
                new[] { "cs1" },
                viewHoth
                    .GetChildren<Fleet>()[0]
                    .GetChildren<CapitalShip>()
                    .Select(ship => ship.InstanceID)
            );
        }

        [Test]
        public void BuildFactionView_BlockadedOwnPlanet_EnemyFleetInTransit_NotVisible()
        {
            // Alliance owns Hoth; empire fleet is en route to Hoth (in transit, Movement != null).
            // Fleet is parented to Hoth because RequestMove reparents immediately,
            // but it has not yet arrived. Alliance should NOT see it.
            Fleet empireFleet = CreateFleet("EMPIRE_FLEET", _empire);
            _game.AttachNode(empireFleet, _hoth);
            AddCapitalShip(empireFleet, _empire, "CS1");
            empireFleet.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            Assert.AreEqual(
                0,
                viewHoth.GetChildren<Fleet>().Count,
                "In-transit enemy fleet should not appear in the view"
            );
        }

        [Test]
        public void BuildFactionView_LiveEnemyPlanet_EnemyUnitsInTransit_NotVisible()
        {
            Fleet observerFleet = CreateFleet("ALLIANCE_FLEET", _alliance);
            _game.AttachNode(observerFleet, _coruscant);
            AddCapitalShip(observerFleet, _alliance, "ALLIANCE_SHIP");

            Officer officer = CreateOfficer("MOVING_OFFICER", _empire);
            officer.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            _game.AttachNode(officer, _coruscant);

            Regiment regiment = CreateRegiment("MOVING_REGIMENT", _empire);
            regiment.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            _game.AttachNode(regiment, _coruscant);

            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "MOVING_SPECIAL_FORCES",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5),
            };
            _game.AttachNode(specialForces, _coruscant);

            Starfighter starfighter = CreateStarfighter("MOVING_STARFIGHTER", _empire);
            starfighter.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            _game.AttachNode(starfighter, _coruscant);

            _coruscant.EnergyCapacity = 1;
            Building building = CreateBuilding("MOVING_BUILDING", _empire);
            building.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            _game.AttachNode(building, _coruscant);

            Planet viewCoruscant = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _coruscant.InstanceID);

            Assert.IsEmpty(viewCoruscant.GetChildren<Officer>());
            Assert.IsEmpty(viewCoruscant.GetChildren<Regiment>());
            Assert.IsEmpty(viewCoruscant.GetChildren<SpecialForces>());
            Assert.IsEmpty(viewCoruscant.GetChildren<Starfighter>());
            Assert.IsEmpty(viewCoruscant.GetChildren<Building>());
        }

        [Test]
        public void BuildFactionView_LiveEnemyFleet_InTransitManifestNotVisible()
        {
            Fleet observerFleet = CreateFleet("ALLIANCE_FLEET", _alliance);
            _game.AttachNode(observerFleet, _coruscant);
            AddCapitalShip(observerFleet, _alliance, "ALLIANCE_SHIP");

            Fleet empireFleet = CreateFleet("EMPIRE_FLEET", _empire);
            _game.AttachNode(empireFleet, _coruscant);
            CapitalShip stationaryShip = new CapitalShip
            {
                InstanceID = "STATIONARY_SHIP",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 1,
                StarfighterCapacity = 1,
            };
            _game.AttachNode(stationaryShip, empireFleet);

            CapitalShip movingShip = new CapitalShip
            {
                InstanceID = "MOVING_SHIP",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5),
            };
            _game.AttachNode(movingShip, empireFleet);
            _game.AttachNode(CreateOfficer("CARRIED_OFFICER", _empire), movingShip);

            Officer movingOfficer = CreateOfficer("MOVING_OFFICER", _empire);
            movingOfficer.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            _game.AttachNode(movingOfficer, stationaryShip);

            Regiment movingRegiment = CreateRegiment("MOVING_REGIMENT", _empire);
            movingRegiment.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            _game.AttachNode(movingRegiment, stationaryShip);

            Starfighter movingStarfighter = CreateStarfighter("MOVING_STARFIGHTER", _empire);
            movingStarfighter.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            _game.AttachNode(movingStarfighter, stationaryShip);

            Planet viewCoruscant = _queries
                .BuildFactionView(_alliance)
                .GetChildren<PlanetSector>()
                .Single(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .Single(planet => planet.InstanceID == _coruscant.InstanceID);
            Fleet viewFleet = viewCoruscant
                .GetChildren<Fleet>()
                .Single(fleet => fleet.InstanceID == empireFleet.InstanceID);

            Assert.AreEqual(
                stationaryShip.InstanceID,
                viewFleet.GetChildren<CapitalShip>().Single().InstanceID
            );
            Assert.IsEmpty(viewFleet.GetChildren<CapitalShip>()[0].GetChildren<Officer>());
            Assert.IsEmpty(viewFleet.GetChildren<CapitalShip>()[0].GetChildren<Regiment>());
            Assert.IsEmpty(viewFleet.GetChildren<CapitalShip>()[0].GetChildren<Starfighter>());
        }

        [Test]
        public void BuildFactionView_OwnFleetInTransit_IsVisible()
        {
            // Alliance fleet is in transit to Hoth (alliance-owned). You should see your own fleet.
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _hoth);
            _game.AttachNode(
                new CapitalShip { InstanceID = "cs1", OwnerInstanceID = _alliance.InstanceID },
                allianceFleet
            );
            allianceFleet.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 4);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            Assert.AreEqual(
                1,
                viewHoth.GetChildren<Fleet>().Count,
                "Own in-transit fleet should be visible"
            );
            Assert.AreEqual("FLEET1", viewHoth.GetChildren<Fleet>()[0].InstanceID);
        }

        [Test]
        public void BuildFactionView_LivePlanet_OrbingEnemyFleet_NotDuplicatedFromSnapshot()
        {
            // Empire fleet orbits Hoth (alliance-owned). Alliance takes a snapshot capturing it.
            // Fleet remains orbiting; still present live.
            // The fleet should appear exactly once in the faction view, not twice.
            Fleet empireFleet = CreateFleet("EMPIRE_FLEET", _empire);
            _game.AttachNode(empireFleet, _hoth);
            _game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "cs1",
                    OwnerInstanceID = _empire.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                empireFleet
            );

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _hoth, _outerRim, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewHoth = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "HOTH");

            Assert.AreEqual(
                1,
                viewHoth.GetChildren<Fleet>().Count,
                "Orbiting enemy fleet already visible live should not be duplicated from snapshot"
            );
        }

        [Test]
        public void BuildFactionView_LivePlanet_EspionageSnapshotEnemyMission_IsSurfaced()
        {
            Mission empireMission = CreateMission("M1", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);
            Officer agent = CreateOfficer("MISSION_AGENT", _empire);
            _game.AttachNode(agent, empireMission);

            FogOfWarRecorder recorder = new FogOfWarRecorder();
            recorder.RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);

            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "CS1");

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "CORE_SECTOR")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "CORUSCANT");

            Assert.AreEqual(
                1,
                viewCoruscant.GetChildren<Mission>().Count,
                "Enemy missions captured by espionage should be surfaced"
            );
        }

        [Test]
        public void BuildFactionView_OuterRimSnapshot_PreservesObservedPopularSupport()
        {
            MakeTatooineImperial();
            _tatooine.PopularSupport["FNALL1"] = 40;

            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _tatooine, _outerRim, 10);
            _tatooine.PopularSupport["FNALL1"] = 10;

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewTatooine = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "TATOOINE");

            Assert.AreEqual(40, viewTatooine.PopularSupport["FNALL1"]);
        }

        [Test]
        public void BuildFactionView_OuterRimSnapshot_PreservesObservedUprisingState()
        {
            MakeTatooineImperial();
            _tatooine.IsInUprising = false;
            new FogOfWarRecorder().RecordPlanetSnapshot(_alliance, _tatooine, _outerRim, 10);
            _tatooine.IsInUprising = true;

            GalaxyMap view = _queries.BuildFactionView(_alliance);

            Planet viewTatooine = view.GetChildren<PlanetSector>()
                .First(s => s.InstanceID == "OUTERRIM")
                .GetChildren<Planet>()
                .First(p => p.InstanceID == "TATOOINE");

            Assert.IsFalse(viewTatooine.IsInUprising);
        }

        [Test]
        public void BuildFactionView_OwnOfficer_RetainsLiveReferenceWithoutReparentingOrRecording()
        {
            Officer officer = CreateOfficer("OWN_OFFICER", _alliance);
            _game.AttachNode(officer, _hoth);

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Officer viewedOfficer = view.GetChildren<PlanetSector>()
                .SelectMany(sector => sector.GetChildren<Planet>())
                .SelectMany(planet => planet.GetChildren<Officer>())
                .Single();

            Assert.AreSame(officer, viewedOfficer);
            Assert.AreSame(_hoth, officer.GetParent());
            Assert.IsEmpty(_alliance.Fog.Snapshots);
        }

        [Test]
        public void IsPlanetVisible_OwnedPlanet_ReturnsTrue()
        {
            bool visible = _queries.IsPlanetVisible(_hoth, _alliance);

            Assert.IsTrue(visible);
        }

        [Test]
        public void IsPlanetVisible_FleetPresent_ReturnsTrue()
        {
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "CS1");

            bool visible = _queries.IsPlanetVisible(_coruscant, _alliance);

            Assert.IsTrue(visible);
        }

        [Test]
        public void IsPlanetVisible_OwnFleetWithoutShips_ReturnsFalse()
        {
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);

            bool visible = _queries.IsPlanetVisible(_coruscant, _alliance);

            Assert.IsFalse(visible);
        }

        [Test]
        public void IsPlanetVisible_NoOwnershipNoFleet_ReturnsFalse()
        {
            bool visible = _queries.IsPlanetVisible(_tatooine, _alliance);

            Assert.IsFalse(visible);
        }

        [Test]
        public void IsPlanetVisible_CapturedFriendlyOfficerPresent_ReturnsFalse()
        {
            Officer captive = CreateOfficer("CAPTIVE", _alliance);
            captive.IsCaptured = true;
            captive.CaptorInstanceID = _empire.InstanceID;
            _game.AttachNode(captive, _coruscant);

            bool visible = _queries.IsPlanetVisible(_coruscant, _alliance);

            Assert.IsFalse(visible);
        }

        [Test]
        public void IsPlanetVisible_MultipleFleetsDifferentFactions_OnlyOwnFactionCounts()
        {
            Fleet empireFleet = CreateFleet("FLEET1", _empire);
            _game.AttachNode(empireFleet, _tatooine);
            AddCapitalShip(empireFleet, _empire, "CS1");

            bool allianceVisible = _queries.IsPlanetVisible(_tatooine, _alliance);
            bool empireVisible = _queries.IsPlanetVisible(_tatooine, _empire);

            Assert.IsFalse(allianceVisible);
            Assert.IsTrue(empireVisible);
        }

        [Test]
        public void IsPlanetVisible_OwnFleetInTransit_DoesNotGrantVisibility()
        {
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            AddCapitalShip(allianceFleet, _alliance, "CS1");
            allianceFleet.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 3);

            bool visible = _queries.IsPlanetVisible(_coruscant, _alliance);

            Assert.IsFalse(
                visible,
                "An in-transit own fleet must not grant visibility of the destination"
            );
        }

        [Test]
        public void IsPlanetVisible_OwnCapitalShipInTransit_DoesNotGrantVisibility()
        {
            Fleet allianceFleet = CreateFleet("FLEET1", _alliance);
            _game.AttachNode(allianceFleet, _coruscant);
            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = "CS1",
                OwnerInstanceID = _alliance.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 3),
            };
            _game.AttachNode(capitalShip, allianceFleet);

            Assert.IsFalse(_queries.IsPlanetVisible(_coruscant, _alliance));
        }

        [Test]
        public void BuildFactionView_EspionageSnapshotEnemyManufacturing_RevealsManufacturing()
        {
            AddQueuedBuilding(_coruscant, _empire, "REVEALED_BUILDING", 25);
            FogOfWarRecorder recorder = new FogOfWarRecorder();

            recorder.RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .First(planet => planet.InstanceID == _coruscant.InstanceID);

            Assert.IsTrue(
                viewCoruscant
                    .GetChildren<Building>()
                    .Any(building => building.InstanceID == "REVEALED_BUILDING")
            );
            Assert.AreEqual(
                "REVEALED_BUILDING",
                viewCoruscant.ManufacturingQueue[ManufacturingType.Building].Single().InstanceID
            );
        }

        [Test]
        public void BuildFactionView_EspionageSnapshotEnemyMissions_RevealsMissions()
        {
            Mission empireMission = CreateMission("M1", _empire, _coruscant);
            _game.AttachNode(empireMission, _coruscant);
            Officer agent = CreateOfficer("MISSION_AGENT", _empire);
            _game.AttachNode(agent, empireMission);
            FogOfWarRecorder recorder = new FogOfWarRecorder();

            recorder.RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .First(planet => planet.InstanceID == _coruscant.InstanceID);

            Assert.AreEqual(1, viewCoruscant.GetChildren<Mission>().Count);
            Assert.AreEqual(
                empireMission.InstanceID,
                viewCoruscant.GetChildren<Mission>()[0].InstanceID
            );
            Assert.AreEqual(
                agent.InstanceID,
                viewCoruscant.GetChildren<Mission>()[0].GetMainParticipants().Single().InstanceID
            );
        }

        [Test]
        public void BuildFactionView_EspionageSnapshotIncomingEnemyFleet_RevealsFleet()
        {
            Fleet empireFleet = CreateFleet("INCOMING_FLEET", _empire);
            _game.AttachNode(empireFleet, _coruscant);
            AddCapitalShip(empireFleet, _empire, "INCOMING_SHIP");
            empireFleet.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 5);
            FogOfWarRecorder recorder = new FogOfWarRecorder();

            recorder.RecordEspionageSnapshot(_alliance, _coruscant, _coreSector, 10);

            GalaxyMap view = _queries.BuildFactionView(_alliance);
            Planet viewCoruscant = view.GetChildren<PlanetSector>()
                .First(sector => sector.InstanceID == _coreSector.InstanceID)
                .GetChildren<Planet>()
                .First(planet => planet.InstanceID == _coruscant.InstanceID);

            Assert.AreEqual(1, viewCoruscant.GetChildren<Fleet>().Count);
            Assert.AreEqual(
                empireFleet.InstanceID,
                viewCoruscant.GetChildren<Fleet>()[0].InstanceID
            );
            Assert.IsNotNull(viewCoruscant.GetChildren<Fleet>()[0].Movement);
        }

        [Test]
        public void GetOwnedOfficerSnapshots_OwnOfficer_ReturnsDetachedOfficerWithoutLocation()
        {
            Officer leia = CreateOfficer("LEIA", _alliance);
            _game.AttachNode(leia, _hoth);

            IReadOnlyList<Officer> roster = _queries.GetOwnedOfficerSnapshots(_alliance.InstanceID);

            Assert.AreEqual(1, roster.Count);
            Assert.AreEqual(leia.InstanceID, roster[0].InstanceID);
            Assert.AreNotSame(leia, roster[0]);
            Assert.IsNull(roster[0].GetParent());
        }

        [Test]
        public void GetOwnedOfficerSnapshots_OpposingOfficer_DoesNotRevealOfficer()
        {
            Officer vader = CreateOfficer("VADER", _empire);
            _game.AttachNode(vader, _coruscant);

            IReadOnlyList<Officer> roster = _queries.GetOwnedOfficerSnapshots(_alliance.InstanceID);

            Assert.IsEmpty(roster);
        }
    }
}
