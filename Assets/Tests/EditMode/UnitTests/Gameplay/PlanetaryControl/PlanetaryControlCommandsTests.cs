using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class PlanetaryControlCommandsTests
    {
        private GameRoot _game;
        private Faction _rebels;
        private Faction _empire;
        private Planet _targetPlanet;
        private Planet _empirePlanet;
        private MovementCommands _movementSystem;
        private PlanetaryControlCommands _commands;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            GameConfig config = TestConfig.Create();
            config.SupportShift.OwnershipTransferThreshold = 60;
            _game = TestGame.Create(config);

            _rebels = new Faction { InstanceID = "rebels", DisplayName = "Rebels" };
            _empire = new Faction { InstanceID = "empire", DisplayName = "Empire" };
            _game.GetFactions().Add(_rebels);
            _game.GetFactions().Add(_empire);

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(planetSector, _game.Galaxy);

            // Planet being transferred; starts neutral
            _targetPlanet = new Planet
            {
                InstanceID = "target",
                DisplayName = "Target",
                OwnerInstanceID = null,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(_targetPlanet, planetSector);

            // Empire's home planet, the fallback destination for evicted units
            _empirePlanet = new Planet
            {
                InstanceID = "empire-home",
                DisplayName = "Empire Home",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
            };
            _game.AttachNode(_empirePlanet, planetSector);

            _movementSystem = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FogOfWarQueries(_game),
                new MovementQueries(_game)
            );
            _commands = new PlanetaryControlCommands(
                _game,
                new PlanetaryControlQueries(_game),
                new FogOfWarQueries(_game)
            );
        }

        [Test]
        public void TryTransferPlanet_UnknownAndUnchangedOwner_PublishesOnlyActualChanges()
        {
            List<GameResult> results = new();
            _commands.ResultsProduced += results.AddRange;
            Planet snapshot = new() { InstanceID = _empirePlanet.InstanceID };

            Assert.IsFalse(
                _commands.TryTransferPlanet(snapshot, new Faction { InstanceID = "unknown" })
            );
            Assert.IsFalse(_commands.TryTransferPlanet(snapshot, _empire));
            Assert.IsEmpty(results);
            Assert.IsTrue(_commands.TryTransferPlanet(snapshot, _rebels));
            Assert.AreSame(
                _empirePlanet,
                results.OfType<PlanetOwnershipChangedResult>().Single().Planet
            );
            Assert.AreEqual(_rebels.InstanceID, _empirePlanet.OwnerInstanceID);
            Assert.IsTrue(_commands.TryClearPlanetOwnership(snapshot));
            Assert.IsFalse(_commands.TryClearPlanetOwnership(snapshot));
            Assert.AreEqual(2, results.Count);
            Assert.IsTrue(string.IsNullOrEmpty(_empirePlanet.OwnerInstanceID));
        }

        [Test]
        public void TryTransferUnit_RegisteredUnit_PublishesOneOwnershipChange()
        {
            Regiment regiment = EntityFactory.CreateRegiment("regiment", _empire.InstanceID);
            _game.AttachNode(regiment, _empirePlanet);
            List<GameResult> results = new();
            _commands.ResultsProduced += results.AddRange;

            Assert.IsFalse(_commands.TryTransferUnit(_empirePlanet, _rebels));
            Assert.IsTrue(_commands.TryTransferUnit(regiment, _rebels));
            Assert.IsFalse(_commands.TryTransferUnit(regiment, _rebels));
            Assert.AreSame(regiment, results.OfType<UnitOwnershipChangedResult>().Single().Unit);
            Assert.AreEqual(_rebels.InstanceID, regiment.OwnerInstanceID);
        }

        [Test]
        public void TryTransferUnit_CapitalShipChangesSide_JoinsNewOwnersFleet()
        {
            Fleet source = new() { InstanceID = "source", OwnerInstanceID = _empire.InstanceID };
            CapitalShip ship = new()
            {
                InstanceID = "patrol",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(source, _empirePlanet);
            _game.AttachNode(ship, source);

            Assert.IsFalse(_commands.TryTransferUnit(source, _rebels));
            Assert.IsTrue(_commands.TryTransferUnit(ship, _rebels));

            Fleet destination = ship.GetParentOfType<Fleet>();
            Assert.IsNotNull(destination);
            Assert.AreNotSame(source, destination);
            Assert.AreEqual(_rebels.InstanceID, destination.OwnerInstanceID);
            Assert.AreEqual(destination.OwnerInstanceID, ship.OwnerInstanceID);
        }

        [Test]
        public void TryChangePopularSupport_RegisteredFaction_PublishesOnlyChangedDistribution()
        {
            _empirePlanet.SetPopularSupport(_empire.InstanceID, 70);
            _empirePlanet.SetPopularSupport(_rebels.InstanceID, 30);
            List<GameResult> results = new();
            _commands.ResultsProduced += results.AddRange;

            Assert.IsFalse(_commands.TryChangePopularSupport(_empirePlanet, _rebels, 0));
            Assert.IsTrue(_commands.TryChangePopularSupport(_empirePlanet, _rebels, 5));

            Assert.AreSame(
                _empirePlanet,
                results.OfType<PlanetSupportChangedResult>().Single().Planet
            );
            Assert.Greater(_empirePlanet.GetPopularSupport(_rebels.InstanceID), 30);
        }

        [Test]
        public void TransferUnits_UnitTransfer_PreservesParentAndUpdatesOwner()
        {
            Officer officer = EntityFactory.CreateOfficer("transferred", _empire.InstanceID);
            _game.AttachNode(officer, _empirePlanet);

            List<GameResult> results = _commands.TransferUnits(
                _rebels,
                new ISceneNode[] { officer }
            );

            Assert.AreSame(_empirePlanet, officer.GetParent());
            Assert.AreEqual(_rebels.InstanceID, officer.OwnerInstanceID);
            CollectionAssert.Contains(_rebels.GetOwnedUnitsByType<Officer>(), officer);
            CollectionAssert.DoesNotContain(_empire.GetOwnedUnitsByType<Officer>(), officer);
            UnitOwnershipChangedResult result = results
                .OfType<UnitOwnershipChangedResult>()
                .Single();
            Assert.AreSame(_empire, result.PreviousOwner);
            Assert.AreSame(_rebels, result.NewOwner);
        }

        [Test]
        public void ProcessTick_DestroyedPlanetWithRetainedSupport_DoesNotJoinFaction()
        {
            _targetPlanet.SetFullPopularSupport(_rebels.InstanceID);
            _targetPlanet.IsDestroyed = true;

            IReadOnlyList<GameResult> results = new PlanetaryControlTickProcessor(
                _commands
            ).ProcessTick(_game);

            Assert.IsEmpty(results);
            Assert.IsNull(_targetPlanet.OwnerInstanceID);
            Assert.IsNull(new PlanetaryControlQueries(_game).GetPlanetController(_targetPlanet));
            Assert.IsNull(_commands.ApplyPlanetTransfer(_targetPlanet, _rebels));
        }

        [TestCase(SupportChange.Decrease, -10, 45)]
        [TestCase(SupportChange.Increase, 10, 55)]
        [TestCase(SupportChange.Decrease, 10, 60)]
        [TestCase(SupportChange.Increase, -10, 40)]
        [TestCase(SupportChange.Decrease, -1, 50)]
        public void ApplyPopularSupportChange_SectorSuppression_ReducesOnlyConfiguredDirection(
            SupportChange resistance,
            int shift,
            int expectedSupport
        )
        {
            _empire.Settings.SupportResistance = resistance;
            _game.Config.SupportShift.WeakSupportPenaltyDivisor = 2;
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 50);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 50);
            Fleet fleet = new Fleet { OwnerInstanceID = _empire.InstanceID };
            _game.AttachNode(fleet, _empirePlanet);
            _game.AttachNode(
                new CapitalShip
                {
                    OwnerInstanceID = _empire.InstanceID,
                    SectorSuppression = 2,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                },
                fleet
            );

            _commands.ApplyPopularSupportChange(_targetPlanet, _empire, shift);

            Assert.AreEqual(expectedSupport, _targetPlanet.GetPopularSupport(_empire.InstanceID));
        }

        [Test]
        public void ApplyPopularSupportChange_SuppressionInAnotherSector_AppliesFullShift()
        {
            _game.Config.SupportShift.WeakSupportPenaltyDivisor = 2;
            _empire.Settings.SupportResistance = SupportChange.Decrease;
            PlanetSector remoteSector = new PlanetSector();
            _game.AttachNode(remoteSector, _game.Galaxy);
            Planet remotePlanet = new Planet
            {
                IsColonized = true,
                OwnerInstanceID = _empire.InstanceID,
            };
            _game.AttachNode(remotePlanet, remoteSector);
            Fleet fleet = new Fleet { OwnerInstanceID = _empire.InstanceID };
            _game.AttachNode(fleet, remotePlanet);
            _game.AttachNode(
                new CapitalShip
                {
                    OwnerInstanceID = _empire.InstanceID,
                    SectorSuppression = 2,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                },
                fleet
            );
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 50);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 50);

            _commands.ApplyPopularSupportChange(_targetPlanet, _empire, -10);

            Assert.AreEqual(40, _targetPlanet.GetPopularSupport(_empire.InstanceID));
        }

        [TestCase(SupportChange.Decrease, -10, 45)]
        [TestCase(SupportChange.Increase, 10, 55)]
        [TestCase(SupportChange.Decrease, 10, 60)]
        [TestCase(SupportChange.Increase, -10, 40)]
        [TestCase(SupportChange.Decrease, -1, 50)]
        public void ApplyPopularSupportChange_EnemySectorSuppression_UsesConfiguredResistance(
            SupportChange resistance,
            int shift,
            int expectedSupport
        )
        {
            _game.Config.SupportShift.WeakSupportPenaltyDivisor = 2;
            _empire.Settings.SupportResistance = resistance;
            Fleet fleet = new Fleet { OwnerInstanceID = _rebels.InstanceID };
            _game.AttachNode(fleet, _targetPlanet);
            _game.AttachNode(
                new CapitalShip
                {
                    OwnerInstanceID = _rebels.InstanceID,
                    SectorSuppression = 2,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                },
                fleet
            );
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 50);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 50);

            _commands.ApplyPopularSupportChange(_targetPlanet, _empire, shift);

            Assert.AreEqual(expectedSupport, _targetPlanet.GetPopularSupport(_empire.InstanceID));
        }

        [Test]
        public void ApplyPlanetTransfer_OwnershipTransition_ReportsBeforeAndAfterOwnerMutation()
        {
            string ownerWhileChanging = "not-called";
            string ownerAfterChange = "not-called";
            _commands.OwnershipChanging += result =>
                ownerWhileChanging = result.Planet.GetOwnerInstanceID();
            _commands.OwnershipChanged += result =>
                ownerAfterChange = result.Planet.GetOwnerInstanceID();

            _commands.ApplyPlanetTransfer(_targetPlanet, _empire);

            Assert.IsNull(ownerWhileChanging);
            Assert.AreEqual(_empire.InstanceID, ownerAfterChange);
        }

        [Test]
        public void TransferUnits_UnitAlreadyOwned_ReturnsNoResults()
        {
            Officer officer = EntityFactory.CreateOfficer("unchanged", _empire.InstanceID);
            _game.AttachNode(officer, _empirePlanet);

            List<GameResult> results = _commands.TransferUnits(
                _empire,
                new ISceneNode[] { officer }
            );

            Assert.IsEmpty(results);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TransferUnits_InvalidSelection_PreservesOwnershipBeforeRejection(
            bool selectPlanet
        )
        {
            Officer officer = EntityFactory.CreateOfficer("transferred", _empire.InstanceID);
            _game.AttachNode(officer, _empirePlanet);
            ISceneNode invalid = selectPlanet ? _empirePlanet : null;

            Assert.Throws<ArgumentException>(() =>
                _commands.TransferUnits(_rebels, new ISceneNode[] { officer, invalid })
            );

            Assert.AreEqual(_empire.InstanceID, officer.OwnerInstanceID);
            Assert.AreEqual(_empire.InstanceID, _empirePlanet.OwnerInstanceID);
        }

        [Test]
        public void ReconcilePlanet_UncolonizedPlanetWithOnlyInboundRegiment_ReroutesRegiment()
        {
            _targetPlanet.IsColonized = false;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            Regiment stationedRegiment = new Regiment
            {
                InstanceID = "stationed-regiment",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(stationedRegiment, _targetPlanet);
            Point currentPosition = new Point(50, 0);
            Regiment inboundRegiment = new Regiment
            {
                InstanceID = "inbound-regiment",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(
                    transitTicks: 10,
                    ticksElapsed: 5,
                    originPosition: _empirePlanet.GetPosition(),
                    currentPosition: currentPosition
                ),
            };
            _game.AttachNode(inboundRegiment, _targetPlanet);
            _game.DetachNode(stationedRegiment);

            List<GameResult> results = ReconcilePlanet(_targetPlanet);

            Assert.IsNull(_targetPlanet.GetOwnerInstanceID());
            Assert.AreSame(_empirePlanet, inboundRegiment.GetParentOfType<Planet>());
            Assert.IsNotNull(inboundRegiment.Movement);
            Assert.AreEqual(currentPosition, inboundRegiment.Movement.OriginPosition);
            Assert.IsTrue(
                results
                    .OfType<PlanetOwnershipChangedResult>()
                    .Any(result =>
                        result.Planet == _targetPlanet
                        && result.PreviousOwner == _empire
                        && result.NewOwner == null
                    )
            );
        }

        [Test]
        public void ApplyPlanetTransfer_ValidTransfer_ChangesPlanetOwner()
        {
            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreEqual("rebels", _targetPlanet.GetOwnerInstanceID());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplyPlanetTransfer_CoreWorld_NotifiesThirdFactionRegardlessOfExploration(
            bool explored
        )
        {
            Faction spectator = new() { InstanceID = "spectator" };
            _game.GetFactions().Add(spectator);
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            if (explored)
                _targetPlanet.AddVisitor(spectator.InstanceID);

            PlanetOwnershipChangedResult result = _commands.ApplyPlanetTransfer(
                _targetPlanet,
                _empire
            );

            CollectionAssert.Contains(result.ObserverFactionInstanceIDs, spectator.InstanceID);
        }

        [Test]
        public void ApplyPlanetTransfer_TransfersBuildings_ToNewOwner()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");
            _targetPlanet.EnergyCapacity = 1;

            Building building = new Building
            {
                InstanceID = "b1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(building, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreEqual("rebels", building.GetOwnerInstanceID());
        }

        [Test]
        public void ApplyPlanetTransfer_InactivePlanet_TransfersRetainedBuildingsToNewOwner()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");
            _targetPlanet.EnergyCapacity = 1;
            Building building = new Building
            {
                InstanceID = "b1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(building, _targetPlanet);
            _targetPlanet.IsEnabled = false;

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreEqual("rebels", building.GetOwnerInstanceID());
        }

        [Test]
        public void ApplyPlanetTransfer_HiddenOuterRimKnownFacility_PreservesLastKnownOwnership()
        {
            Faction observer = AddFaction("observer");
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _targetPlanet.EnergyCapacity = 2;
            Building knownBuilding = AddBuilding(_targetPlanet, "known-building", null);

            CapturePlanetSnapshot(observer, _targetPlanet, 5);
            AddBuilding(_targetPlanet, "unknown-building", null);

            _game.CurrentTick = 20;
            PlanetOwnershipChangedResult result = ApplyPlanetTransfer(_targetPlanet, _empire);

            PlanetSnapshot snapshot = GetPlanetSnapshot(observer, _targetPlanet);
            Assert.AreEqual(5, snapshot.TickCaptured);
            Assert.IsNull(snapshot.OwnerInstanceID);
            Assert.AreEqual(knownBuilding.InstanceID, snapshot.Buildings.Single().InstanceID);
            Assert.IsNull(snapshot.Buildings.Single().OwnerInstanceID);
            CollectionAssert.DoesNotContain(result.ObserverFactionInstanceIDs, observer.InstanceID);
        }

        [Test]
        public void ApplyPlanetTransfer_HiddenOuterRimUnknownPlanet_DoesNotCreateSnapshot()
        {
            Faction observer = AddFaction("observer");
            PlanetSector sector = _targetPlanet.GetParentOfType<PlanetSector>();
            sector.SectorType = PlanetSectorType.OuterRim;

            PlanetOwnershipChangedResult result = ApplyPlanetTransfer(_targetPlanet, _empire);

            Assert.IsFalse(
                observer.Fog.Snapshots.TryGetValue(
                    sector.InstanceID,
                    out PlanetSectorSnapshot sectorSnapshot
                ) && sectorSnapshot.Planets.ContainsKey(_targetPlanet.InstanceID)
            );
            CollectionAssert.DoesNotContain(result.ObserverFactionInstanceIDs, observer.InstanceID);
        }

        [Test]
        public void ApplyPlanetTransfer_CoreObserver_RefreshesFacilitiesWithoutRevealingGarrison()
        {
            Faction observer = AddFaction("observer");
            _targetPlanet.EnergyCapacity = 2;
            Building knownBuilding = AddBuilding(_targetPlanet, "known-building", null);
            CapturePlanetSnapshot(observer, _targetPlanet, 5);
            Building newBuilding = AddBuilding(_targetPlanet, "unknown-building", null);

            _game.CurrentTick = 20;
            PlanetOwnershipChangedResult result = _commands.ApplyPlanetTransfer(
                _targetPlanet,
                _empire
            );
            Regiment regiment = new Regiment
            {
                InstanceID = "unknown-regiment",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(regiment, _targetPlanet);

            PublishResults(_commands, new[] { result });

            PlanetSnapshot snapshot = GetPlanetSnapshot(observer, _targetPlanet);
            Assert.AreEqual(20, snapshot.TickCaptured);
            Assert.AreEqual(5, snapshot.FullyObservedAtTick);
            Assert.AreEqual(_empire.InstanceID, snapshot.OwnerInstanceID);
            CollectionAssert.AreEquivalent(
                new[] { knownBuilding.InstanceID, newBuilding.InstanceID },
                snapshot.Buildings.Select(building => building.InstanceID)
            );
            Assert.IsTrue(
                snapshot.Buildings.All(building => building.OwnerInstanceID == _empire.InstanceID)
            );
            Assert.AreSame(_targetPlanet, regiment.GetParent());
            Assert.IsEmpty(snapshot.Regiments);
            CollectionAssert.Contains(result.ObserverFactionInstanceIDs, observer.InstanceID);
        }

        [Test]
        public void ApplyPlanetTransfer_VisibleOuterRimObserver_UpdatesKnownBuildingOwnershipWithoutRevealingUnknown()
        {
            Faction observer = AddFaction("observer");
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _targetPlanet.EnergyCapacity = 2;
            Building knownBuilding = AddBuilding(_targetPlanet, "known-building", null);
            CapturePlanetSnapshot(observer, _targetPlanet, 5);
            AddBuilding(_targetPlanet, "unknown-building", null);
            Fleet observerFleet = new Fleet(observer.InstanceID, "Observer Fleet");
            CapitalShip observerShip = new CapitalShip
            {
                InstanceID = "observer-ship",
                OwnerInstanceID = observer.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(observerFleet, _targetPlanet);
            _game.AttachNode(observerShip, observerFleet);

            _game.CurrentTick = 20;
            PlanetOwnershipChangedResult result = ApplyPlanetTransfer(_targetPlanet, _empire);

            PlanetSnapshot snapshot = GetPlanetSnapshot(observer, _targetPlanet);
            Assert.AreEqual(5, snapshot.TickCaptured);
            Assert.AreEqual(_empire.InstanceID, snapshot.OwnerInstanceID);
            Assert.AreEqual(knownBuilding.InstanceID, snapshot.Buildings.Single().InstanceID);
            Assert.AreEqual(_empire.InstanceID, snapshot.Buildings.Single().OwnerInstanceID);
            CollectionAssert.Contains(result.ObserverFactionInstanceIDs, observer.InstanceID);
        }

        [Test]
        public void ApplyPlanetTransfer_PreviousOwnerSnapshot_Refreshed()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");

            _game.CurrentTick = 20;
            ApplyPlanetTransfer(_targetPlanet, _rebels);

            PlanetSnapshot snapshot = GetPlanetSnapshot(_empire, _targetPlanet);
            Assert.AreEqual(20, snapshot.TickCaptured);
            Assert.AreEqual("rebels", snapshot.OwnerInstanceID);
        }

        [Test]
        public void ApplyPlanetTransfer_FleetAtPlanet_FleetNotEvicted()
        {
            Fleet empireFleet = new Fleet("empire", "Empire Fleet");
            _game.AttachNode(empireFleet, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNull(empireFleet.Movement, "Fleet should not be evicted on planet transfer");
            Assert.AreEqual(
                _targetPlanet,
                empireFleet.GetParent(),
                "Fleet should remain at the captured planet"
            );
        }

        [Test]
        public void ApplyPlanetTransfer_PlanetWithNewOwnerFleets_DoesNotEvictNewOwnerFleets()
        {
            Fleet rebelFleet = new Fleet("rebels", "Rebel Fleet");
            _game.AttachNode(rebelFleet, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNull(rebelFleet.Movement, "New owner fleet should not be evicted");
        }

        [Test]
        public void ApplyPlanetTransfer_PlanetWithActiveMissions_PreservesMissionsForLifecycleValidation()
        {
            StubMission empireMission = EntityFactory.CreateMission(
                "m1",
                "empire",
                _targetPlanet.InstanceID
            );
            _game.AttachNode(empireMission, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreEqual(_targetPlanet, empireMission.GetParent());
        }

        [Test]
        public void ApplyPlanetTransfer_PlanetWithActiveMission_DoesNotMoveMissionParticipants()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            _game.AttachNode(officer, _targetPlanet);

            StubMission empireMission = EntityFactory.CreateMission(
                "m1",
                "empire",
                _targetPlanet.InstanceID
            );
            _game.AttachNode(empireMission, _targetPlanet);
            _game.MoveNode(officer, empireMission);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNull(officer.Movement);
            Assert.AreEqual(empireMission, officer.GetParent());
        }

        [Test]
        public void ApplyPlanetTransfer_PlanetWithNewOwnerMissions_DoesNotCancelThem()
        {
            StubMission rebelMission = EntityFactory.CreateMission(
                "m1",
                "rebels",
                _targetPlanet.InstanceID
            );
            _game.AttachNode(rebelMission, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNotNull(
                rebelMission.GetParent(),
                "Winning faction's mission should not be canceled"
            );
        }

        [Test]
        public void ApplyPlanetTransfer_PlanetWithNewOwnerDiplomacyMission_DoesNotCancelIt()
        {
            _targetPlanet.PopularSupport = new Dictionary<string, int> { { "rebels", 70 } };
            _targetPlanet.VisitingFactionIDs = new List<string> { "rebels" };
            Officer officer = EntityFactory.CreateOfficer("o1", "rebels");

            Mission diplomacyMission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                _game,
                "rebels",
                _targetPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            _game.AttachNode(diplomacyMission, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreEqual(_targetPlanet, diplomacyMission.GetParent());
            Assert.IsTrue(diplomacyMission.ShouldRepeatAfterCompletion(_game));
        }

        [Test]
        public void ApplyPlanetTransfer_PlanetWithEnemyOfficers_EvictsEnemyOfficers()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");
            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            _game.AttachNode(officer, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNotNull(officer.Movement, "Evicted officer should be in transit");
            Assert.AreEqual(_empirePlanet, officer.GetParentOfType<Planet>());
        }

        [Test]
        public void ApplyPlanetTransfer_PlanetWithEnemyRegiments_EvictsEnemyRegiments()
        {
            _empirePlanet.SetFullPopularSupport(_empire.InstanceID);
            _game.ChangeOwnership(_targetPlanet, "empire");
            _targetPlanet.EnergyCapacity = 1;
            Regiment regiment = EntityFactory.CreateRegiment("reg1", "empire");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNotNull(regiment.Movement, "Evicted regiment should be in transit");
            Assert.AreEqual(_empirePlanet, regiment.GetParentOfType<Planet>());
        }

        [Test]
        public void ApplyPlanetTransfer_EnemyRegimentWithNoReachableDestination_DestroysRegiment()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");
            _game.ChangeOwnership(_empirePlanet, "rebels");
            _targetPlanet.EnergyCapacity = 1;
            Regiment regiment = EntityFactory.CreateRegiment("reg-stranded", "empire");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNull(
                regiment.GetParentOfType<Planet>(),
                "Regiment with nowhere to evacuate should be destroyed"
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplyPlanetTransfer_EnemyOfficerWithNoReachableDestination_CapturesOnlySurvivors(
            bool killed
        )
        {
            _game.Config.DuelResolution.MinimumInjuryChance = 100;
            _game.Config.Assassination.KillProbability = killed ? 100 : 0;
            _game.ChangeOwnership(_targetPlanet, "empire");
            _game.ChangeOwnership(_empirePlanet, "rebels");
            Officer officer = EntityFactory.CreateOfficer("o-stranded", "empire");
            _game.AttachNode(officer, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsTrue(officer.InjuryPoints > 0);
            Assert.AreEqual(killed, officer.IsKilled);
            Assert.AreEqual(!killed, officer.IsCaptured);
            if (killed)
            {
                Assert.IsNull(officer.CaptorInstanceID);
                Assert.AreEqual(0, officer.NextEscapeAttemptTick);
                return;
            }
            Assert.AreEqual("rebels", officer.CaptorInstanceID);
            Assert.AreEqual(
                _targetPlanet,
                officer.GetParentOfType<Planet>(),
                "Captured officer should be held on the planet"
            );
        }

        [Test]
        public void ApplyPlanetTransfer_StationedEnemyStarfighterWithoutHyperdrive_DestroysStarfighter()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");
            Starfighter fighter = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 10,
                CurrentSquadronSize = 10,
                Hyperdrive = 0,
            };
            _game.AttachNode(fighter, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNull(fighter.GetParent());
            Assert.IsNull(fighter.Movement);
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID, true));
        }

        [Test]
        public void ApplyPlanetTransfer_InTransitStarfighterDestinedForPlanet_ReroutesStarfighter()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");
            Point currentPosition = new Point(50, 0);
            Starfighter fighter = new Starfighter
            {
                InstanceID = "inbound-starfighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(
                    transitTicks: 10,
                    ticksElapsed: 5,
                    originPosition: _empirePlanet.GetPosition(),
                    currentPosition: currentPosition
                ),
            };
            _game.AttachNode(fighter, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreSame(_empirePlanet, fighter.GetParentOfType<Planet>());
            Assert.IsNotNull(fighter.Movement);
            Assert.AreEqual(currentPosition, fighter.Movement.OriginPosition);
            Assert.AreSame(
                fighter,
                _game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID)
            );
        }

        [Test]
        public void ApplyPlanetTransfer_InTransitFleetAtPlanet_FleetNotRedirected()
        {
            // Fleet already reparented to target (our immediate-reparent model) but mid-flight.
            Fleet empireFleet = new Fleet("empire", "Empire Fleet");
            _game.AttachNode(empireFleet, _targetPlanet);
            empireFleet.Movement = TestMovement.Create(
                transitTicks: 5,
                ticksElapsed: 2,
                originPosition: _empirePlanet.GetPosition(),
                currentPosition: _empirePlanet.GetPosition()
            );

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreEqual(
                _targetPlanet,
                empireFleet.GetParent(),
                "In-transit fleet should not be redirected on planet transfer"
            );
        }

        [Test]
        public void ApplyPlanetTransfer_InTransitOfficerDestinedForPlanet_EvictsOfficer()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");
            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            _game.AttachNode(officer, _targetPlanet);
            officer.Movement = TestMovement.Create(
                transitTicks: 5,
                ticksElapsed: 2,
                originPosition: _empirePlanet.GetPosition(),
                currentPosition: _empirePlanet.GetPosition()
            );

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNotNull(officer.Movement, "Evicted in-transit officer should be redirected");
            Assert.AreEqual(
                _empirePlanet,
                officer.GetParentOfType<Planet>(),
                "In-transit officer should be redirected to nearest friendly planet"
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplyPlanetTransfer_TravellingOfficers_PreservesSharedTravelOnlyForTheirParty(
            bool separateOrders
        )
        {
            _game.Config.Movement.DistanceDivisor = 1;
            _game.Config.Movement.DefaultPersonnelHyperdrive = 100;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            Officer smuggler = EntityFactory.CreateOfficer("smuggler", _empire.InstanceID);
            Officer companion = EntityFactory.CreateOfficer("companion", _empire.InstanceID);
            _game.AttachNode(smuggler, _empirePlanet);
            _game.AttachNode(companion, _empirePlanet);
            OfficerTraitDefinition trait = new OfficerTraitDefinition
            {
                ID = "travel",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.PersonnelTravelTime,
                        Percent = -50,
                        Scope = OfficerTraitModifierScope.Group,
                    },
                },
            };
            smuggler.Traits.Add(trait.ID);
            smuggler.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
            if (separateOrders)
            {
                _movementSystem.RequestMove(smuggler, _targetPlanet);
                _movementSystem.RequestMove(companion, _targetPlanet);
            }
            else
                _movementSystem.RequestMove(
                    new List<IMovable> { smuggler, companion },
                    _targetPlanet
                );
            Point position = new Point(50, 0);
            smuggler.Movement.SetPosition(position);
            companion.Movement.SetPosition(position);
            MovementQueries queries = new MovementQueries(_game);
            int normalTicks = queries.CalculateTransitTicks(
                companion,
                position,
                _targetPlanet,
                _empirePlanet
            );
            int reducedTicks = queries.CalculateTransitTicks(
                smuggler,
                position,
                _targetPlanet,
                _empirePlanet
            );

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreSame(_empirePlanet, smuggler.GetParent());
            Assert.AreSame(_empirePlanet, companion.GetParent());
            Assert.AreEqual(reducedTicks, smuggler.Movement.TransitTicks);
            Assert.AreEqual(
                !separateOrders ? reducedTicks : normalTicks,
                companion.Movement.TransitTicks
            );
            Assert.AreEqual(
                !separateOrders,
                smuggler.Movement.MovementGroupID == companion.Movement.MovementGroupID
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplyPlanetTransfer_TravellingPartyWithSpecialForces_UsesCommonSafeDestination(
            bool nearerUncolonizedPlanet
        )
        {
            _game.Config.Movement.DistanceDivisor = 1;
            _game.Config.Movement.DefaultPersonnelHyperdrive = 100;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            Officer smuggler = EntityFactory.CreateOfficer("smuggler", _empire.InstanceID);
            Officer companion = EntityFactory.CreateOfficer("companion", _empire.InstanceID);
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            OfficerTraitDefinition trait = new OfficerTraitDefinition
            {
                ID = "travel",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.PersonnelTravelTime,
                        Percent = -50,
                        Scope = OfficerTraitModifierScope.Group,
                    },
                },
            };
            smuggler.Traits.Add(trait.ID);
            smuggler.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
            List<IMovable> party = new() { smuggler, companion, specialForces };
            foreach (IMovable unit in party)
                _game.AttachNode(unit, _empirePlanet);
            _movementSystem.RequestMove(party, _targetPlanet);
            Point position = new Point(50, 0);
            foreach (IMovable unit in party)
                unit.Movement.SetPosition(position);
            if (nearerUncolonizedPlanet)
            {
                Planet uncolonized = new Planet
                {
                    InstanceID = "uncolonized-fallback",
                    OwnerInstanceID = _empire.InstanceID,
                    PositionX = 50,
                    PositionY = 0,
                };
                _game.AttachNode(uncolonized, _empirePlanet.GetParent());
            }
            int expectedTicks = new MovementQueries(_game).CalculateTransitTicks(
                companion,
                position,
                _targetPlanet,
                _empirePlanet
            );

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            foreach (IMovable unit in party)
            {
                Assert.AreSame(_empirePlanet, unit.GetParent());
                Assert.AreEqual(expectedTicks, unit.Movement.TransitTicks);
                Assert.AreEqual(smuggler.Movement.MovementGroupID, unit.Movement.MovementGroupID);
            }
        }

        [Test]
        public void ApplyPlanetTransfer_RedirectsInTransitOfficer_OriginIsCurrentPosition()
        {
            // Officer is mid-flight to _targetPlanet. After the planet changes sides the officer
            // should be redirected to the nearest empire planet, and the new journey must begin
            // from the officer's current visual position, not from targetPlanet's coordinates.
            _game.ChangeOwnership(_targetPlanet, "empire");
            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            _game.AttachNode(officer, _targetPlanet);

            Point midPoint = new Point(50, 0);
            officer.Movement = TestMovement.Create(
                transitTicks: 10,
                ticksElapsed: 5,
                originPosition: _empirePlanet.GetPosition(),
                currentPosition: midPoint
            );

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNotNull(officer.Movement, "Officer should be in transit after redirect");
            Assert.AreEqual(
                _empirePlanet,
                officer.GetParentOfType<Planet>(),
                "Officer should head to nearest friendly planet"
            );
            Assert.AreEqual(
                midPoint,
                officer.Movement.OriginPosition,
                "New journey must start from the officer's current visual position, not from the planet"
            );
        }

        [Test]
        public void ApplyPlanetTransfer_FleetAtPlanet_FleetOwnershipUnchanged()
        {
            Fleet empireFleet = new Fleet("empire", "Empire Fleet");
            _game.AttachNode(empireFleet, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreEqual(
                "empire",
                empireFleet.GetOwnerInstanceID(),
                "Fleet must retain its original owner after planet transfer"
            );
        }

        [Test]
        public void ApplyPlanetTransfer_EvictedOfficer_DoesNotChangeOfficerOwner()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");
            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            _game.AttachNode(officer, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreEqual(
                "empire",
                officer.GetOwnerInstanceID(),
                "Evicted officer must retain its original owner"
            );
        }

        [Test]
        public void ApplyPlanetTransfer_BuildingAtPlanet_BuildingNotEvicted()
        {
            _game.ChangeOwnership(_targetPlanet, "empire");
            _targetPlanet.EnergyCapacity = 1;

            Building building = new Building
            {
                InstanceID = "b1",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(building, _targetPlanet);

            ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.IsNull(
                building.Movement,
                "Building must not be given a movement state on transfer"
            );
            Assert.AreEqual(
                _targetPlanet,
                building.GetParent(),
                "Building must remain at the planet after transfer"
            );
        }

        [Test]
        public void ApplyPlanetRelease_ActiveDiplomacyMission_PreservesMission()
        {
            _game.ChangeOwnership(_targetPlanet, _rebels.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 70 },
            };
            _targetPlanet.AddVisitor(_rebels.InstanceID);

            Officer officer = EntityFactory.CreateOfficer("diplomat", _rebels.InstanceID);
            Mission diplomacyMission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                _game,
                _rebels.InstanceID,
                _targetPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            _game.AttachNode(diplomacyMission, _targetPlanet);
            _game.AttachNode(officer, diplomacyMission);

            _commands.ApplyPlanetRelease(_targetPlanet);

            Assert.AreSame(_targetPlanet, diplomacyMission.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.AreSame(diplomacyMission, officer.GetParent());
        }

        [Test]
        public void ProcessTick_UncolonizedNeutralPlanetWithRegiment_DoesNotClaimWithoutFleetDrop()
        {
            (Planet planet, Regiment regiment) = StageUncolonizedPlanetWithFleet("wild1", "empire");
            _game.MoveNode(regiment, planet);

            IReadOnlyList<GameResult> results = new PlanetaryControlTickProcessor(
                _commands
            ).ProcessTick(_game);

            Assert.IsNull(planet.GetOwnerInstanceID());
            Assert.IsEmpty(
                results.OfType<PlanetOwnershipChangedResult>().Where(r => r.Planet == planet)
            );
        }

        [Test]
        public void ProcessTick_UncolonizedOwnedPlanetWithoutRegiments_ReleasesToNeutral()
        {
            (Planet planet, Regiment regiment) = StageUncolonizedPlanetWithFleet("wild2", "empire");
            _movementSystem.RequestMove(regiment, planet);
            Assert.AreEqual("empire", planet.GetOwnerInstanceID(), "Setup: claim should succeed");

            _game.DetachNode(regiment);

            IReadOnlyList<GameResult> results = new PlanetaryControlTickProcessor(
                _commands
            ).ProcessTick(_game);

            Assert.IsNull(planet.GetOwnerInstanceID());
            Assert.AreEqual(0, planet.GetPopularSupport("empire"));
            Assert.AreEqual(0, planet.GetPopularSupport("rebels"));
            Assert.IsTrue(
                results
                    .OfType<PlanetOwnershipChangedResult>()
                    .Any(r =>
                        r.Planet == planet && r.NewOwner == null && r.PreviousOwner == _empire
                    )
            );
        }

        [Test]
        public void ProcessTick_ReleaseToNeutral_HiddenObserverSnapshot_PreservesLastKnownOwnership()
        {
            Faction observer = AddFaction("observer");
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            (Planet planet, Regiment regiment) = StageUncolonizedPlanetWithFleet(
                "wild-hidden-release",
                "empire"
            );
            _movementSystem.RequestMove(regiment, planet);

            CapturePlanetSnapshot(observer, planet, 5);

            _game.DetachNode(regiment);
            _game.CurrentTick = 20;
            ProcessTick(_commands);

            PlanetSnapshot snapshot = GetPlanetSnapshot(observer, planet);
            Assert.AreEqual(5, snapshot.TickCaptured);
            Assert.AreEqual(_empire.InstanceID, snapshot.OwnerInstanceID);
        }

        [Test]
        public void ProcessTick_ReleaseToNeutral_PreviousOwnerSnapshot_Refreshed()
        {
            (Planet planet, Regiment regiment) = StageUncolonizedPlanetWithFleet(
                "wild-release-owner",
                "empire"
            );
            _movementSystem.RequestMove(regiment, planet);

            _game.DetachNode(regiment);
            _game.CurrentTick = 20;
            ProcessTick(_commands);

            PlanetSnapshot snapshot = GetPlanetSnapshot(_empire, planet);
            Assert.AreEqual(20, snapshot.TickCaptured);
            Assert.IsNull(snapshot.OwnerInstanceID);
        }

        [Test]
        public void ProcessTick_PopularSupportTransfer_SetsOwnershipChangeReason()
        {
            int threshold = _game.Config.SupportShift.OwnershipTransferThreshold;
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, threshold + 1);

            IReadOnlyList<GameResult> results = new PlanetaryControlTickProcessor(
                _commands
            ).ProcessTick(_game);

            PlanetOwnershipChangedResult result = results
                .OfType<PlanetOwnershipChangedResult>()
                .Single(r => r.Planet == _targetPlanet);
            Assert.AreEqual(_rebels, result.NewOwner);
            Assert.AreEqual(PlanetOwnershipChangeReason.PopularSupport, result.Reason);
        }

        [Test]
        public void ProcessTick_OwnedPlanetWithSupport_DoesNotShiftPopularSupport()
        {
            (Planet planet, PlanetaryControlCommands system) = BuildSupportScene(support: 15);

            new PlanetaryControlTickProcessor(system).ProcessTick(_game);

            Assert.AreEqual(15, planet.GetPopularSupport("empire"));
        }

        [TestCase(50, 50, "rebels")]
        [TestCase(40, 60, "empire")]
        [TestCase(49, 49, null)]
        public void ProcessTick_NoGarrison_SelectsHighestQualifyingSupport(
            int rebelSupport,
            int empireSupport,
            string expectedOwner
        )
        {
            _game.Config.SupportShift.OwnershipTransferThreshold = 50;
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, rebelSupport },
                { _empire.InstanceID, empireSupport },
            };

            new PlanetaryControlTickProcessor(_commands).ProcessTick(_game);

            Assert.AreEqual(expectedOwner, _targetPlanet.OwnerInstanceID);
        }

        [Test]
        public void ProcessTick_BlockadeFleetOpposesFavoredSide_ShiftsTowardFavoredSide()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _game.Config.SupportShift.BlockadeOpposeShiftIntervalTicks = 30;
            _game.Config.SupportShift.BlockadeOpposeShift = -1;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 60);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 40);
            Fleet fleet = EntityFactory.CreateFleet("rebel-fleet", _rebels.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "rebel-ship",
                OwnerInstanceID = _rebels.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 1,
                MaxHullStrength = 1,
            };
            _game.AttachNode(fleet, _targetPlanet);
            _game.AttachNode(ship, fleet);
            _game.CurrentTick = 30;

            ProcessTick(_commands);
            _game.CurrentTick = 60;

            ProcessTick(_commands);

            Assert.AreEqual(61, _targetPlanet.GetPopularSupport(_empire.InstanceID));
            Assert.AreEqual(39, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
        }

        [Test]
        public void ProcessTick_BlockadeFleetMatchesFavoredSide_IncreasesFleetSupport()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _game.Config.SupportShift.BlockadeMatchShiftIntervalTicks = 30;
            _game.Config.SupportShift.BlockadeMatchShift = 1;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 40);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 60);
            Fleet fleet = EntityFactory.CreateFleet("rebel-fleet", _rebels.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "rebel-ship",
                OwnerInstanceID = _rebels.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 1,
                MaxHullStrength = 1,
            };
            _game.AttachNode(fleet, _targetPlanet);
            _game.AttachNode(ship, fleet);
            _game.CurrentTick = 30;

            ProcessTick(_commands);
            _game.CurrentTick = 60;

            ProcessTick(_commands);

            Assert.AreEqual(61, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(39, _targetPlanet.GetPopularSupport(_empire.InstanceID));
        }

        [Test]
        public void ProcessTick_BlockadeAtTiedSupport_AppliesOpposingShift()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _game.Config.SupportShift.BlockadeOpposeShiftIntervalTicks = 30;
            _game.Config.SupportShift.BlockadeOpposeShift = -1;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 50);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 50);
            Fleet fleet = EntityFactory.CreateFleet("rebel-fleet", _rebels.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "rebel-ship",
                OwnerInstanceID = _rebels.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 1,
                MaxHullStrength = 1,
            };
            _game.AttachNode(fleet, _targetPlanet);
            _game.AttachNode(ship, fleet);
            _game.CurrentTick = 30;

            ProcessTick(_commands);
            _game.CurrentTick = 60;
            ProcessTick(_commands);

            Assert.AreEqual(49, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(51, _targetPlanet.GetPopularSupport(_empire.InstanceID));
        }

        [Test]
        public void ProcessTick_BlockadeReinforcesCoreAllianceSupport_AppliesShift()
        {
            _game.Config.SupportShift.BlockadeMatchShiftIntervalTicks = 30;
            _game.Config.SupportShift.BlockadeMatchShift = 1;
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 40);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 60);
            Fleet fleet = EntityFactory.CreateFleet("rebel-fleet", _rebels.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "rebel-ship",
                OwnerInstanceID = _rebels.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentHullStrength = 1,
                MaxHullStrength = 1,
            };
            _game.AttachNode(fleet, _targetPlanet);
            _game.AttachNode(ship, fleet);
            _game.CurrentTick = 30;

            ProcessTick(_commands);
            _game.CurrentTick = 60;
            ProcessTick(_commands);

            Assert.AreEqual(61, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(39, _targetPlanet.GetPopularSupport(_empire.InstanceID));
        }

        [Test]
        public void ProcessTick_NeutralPlanetBelowThreshold_DoesNotTransferOwnership()
        {
            (Planet planet, PlanetaryControlCommands system) = BuildSupportScene(
                support: 59,
                ownerInstanceId: null
            );

            new PlanetaryControlTickProcessor(system).ProcessTick(_game);

            Assert.IsNull(planet.GetOwnerInstanceID());
        }

        [Test]
        public void ProcessTick_NeutralPlanetAboveThreshold_TransfersOwnership()
        {
            (Planet planet, PlanetaryControlCommands system) = BuildSupportScene(
                support: 61,
                ownerInstanceId: null
            );

            new PlanetaryControlTickProcessor(system).ProcessTick(_game);

            Assert.AreEqual("empire", planet.GetOwnerInstanceID());
        }

        [Test]
        public void ProcessTick_NeutralPlanetWithRegiments_DoesNotTransferOwnership()
        {
            (Planet planet, PlanetaryControlCommands system) = BuildSupportScene(
                support: 61,
                ownerInstanceId: null
            );
            planet.OwnerInstanceID = "empire";
            planet.AddChild(EntityFactory.CreateRegiment("reg1", "empire"));
            planet.OwnerInstanceID = null;

            new PlanetaryControlTickProcessor(system).ProcessTick(_game);

            Assert.IsNull(planet.GetOwnerInstanceID());
        }

        [Test]
        public void ProcessTick_UncolonizedPlanetAboveThreshold_DoesNotTransferOwnership()
        {
            (Planet planet, PlanetaryControlCommands system) = BuildSupportScene(
                support: 61,
                ownerInstanceId: null,
                isColonized: false
            );

            new PlanetaryControlTickProcessor(system).ProcessTick(_game);

            Assert.IsNull(planet.GetOwnerInstanceID());
        }

        [Test]
        public void ApplyPopularSupportChange_MaximumPositiveShift_SaturatesAtFullSupport()
        {
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 50);

            _commands.ApplyPopularSupportChange(_targetPlanet, _empire, int.MaxValue);

            Assert.AreEqual(100, _targetPlanet.GetPopularSupport(_empire.InstanceID));
        }

        [Test]
        public void ReconcilePlanet_ColonizedPlanetLosesLastRegiment_BecomesNeutralWithoutControllingSupport()
        {
            (Planet planet, Regiment regiment) = StageUncolonizedPlanetWithFleet("wild3", "empire");
            _game.ChangeOwnership(planet, "empire");

            planet.IsColonized = true;
            _game.DetachNode(regiment);

            List<GameResult> results = ReconcilePlanet(planet);

            Assert.IsNull(planet.GetOwnerInstanceID());
            Assert.IsTrue(
                results
                    .OfType<PlanetOwnershipChangedResult>()
                    .Any(result => result.Planet == planet && result.NewOwner == null)
            );
        }

        [Test]
        public void ApplyPlanetRelease_ColonizedPlanet_ReleasesBuildingsAndRetainsSupport()
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 55);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 45);
            _targetPlanet.EnergyCapacity = 1;
            int empireSupport = _targetPlanet.GetPopularSupport(_empire.InstanceID);
            int rebelSupport = _targetPlanet.GetPopularSupport(_rebels.InstanceID);
            Building mine = new Building
            {
                InstanceID = "neutral-mine",
                OwnerInstanceID = _empire.InstanceID,
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(mine, _targetPlanet);

            _commands.ApplyPlanetRelease(_targetPlanet);

            Assert.IsNull(_targetPlanet.GetOwnerInstanceID());
            Assert.IsTrue(_targetPlanet.IsColonized);
            Assert.AreEqual(empireSupport, _targetPlanet.GetPopularSupport(_empire.InstanceID));
            Assert.AreEqual(rebelSupport, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.IsNull(mine.GetOwnerInstanceID());
            Assert.AreSame(_targetPlanet, mine.GetParent());
            CollectionAssert.DoesNotContain(_empire.GetOwnedUnitsByType<Planet>(), _targetPlanet);
            CollectionAssert.DoesNotContain(_empire.GetOwnedUnitsByType<Building>(), mine);

            _commands.ApplyPlanetTransfer(_targetPlanet, _rebels);

            Assert.AreEqual(_rebels.InstanceID, mine.GetOwnerInstanceID());
            CollectionAssert.Contains(_rebels.GetOwnedUnitsByType<Building>(), mine);
        }

        [Test]
        public void ApplyPlanetRelease_ActiveMobileHeadquarters_ProducesDestruction()
        {
            _empire.Settings.Headquarters = new HeadquartersSettings
            {
                FacilityTypeID = "mobile-headquarters",
                IsMobile = true,
            };
            _empire.HQInstanceID = _targetPlanet.InstanceID;
            _targetPlanet.IsHeadquarters = true;
            _targetPlanet.EnergyCapacity = 1;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            Building headquarters = new Building
            {
                InstanceID = "mobile-headquarters",
                OwnerInstanceID = _empire.InstanceID,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(headquarters, _targetPlanet);
            _empire.HeadquartersUnitInstanceID = headquarters.InstanceID;
            GameResultBus bus = new();
            using HeadquartersObserver observer = new(_game);
            observer.Connect(bus);

            List<GameResult> results = bus.Publish(_commands.ApplyPlanetRelease(_targetPlanet));

            Assert.IsNull(_targetPlanet.OwnerInstanceID);
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Building>(headquarters.InstanceID));
            Assert.IsNull(_empire.HQInstanceID);
            Assert.IsTrue(_empire.HasLostHeadquarters);
            Assert.IsFalse(_targetPlanet.IsHeadquarters);
            HeadquartersDestroyedResult destroyed = results
                .OfType<HeadquartersDestroyedResult>()
                .Single();
            Assert.AreSame(_empire, destroyed.Defender);
            Assert.IsNull(destroyed.Attacker);
        }

        [Test]
        public void ApplyPlanetRelease_UncolonizedPlanet_ClearsClaimSupport()
        {
            _targetPlanet.IsColonized = false;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.SetFullPopularSupport(_empire.InstanceID);

            _commands.ApplyPlanetRelease(_targetPlanet);

            Assert.IsNull(_targetPlanet.GetOwnerInstanceID());
            Assert.IsEmpty(_targetPlanet.PopularSupport);
        }

        [TestCase(null)]
        [TestCase("")]
        public void ApplyPlanetRelease_AlreadyNeutral_PreservesHeadquarters(string owner)
        {
            AssertNeutralHeadquartersPreserved(
                owner,
                () => _commands.ApplyPlanetRelease(_targetPlanet)
            );
        }

        [TestCase(null)]
        [TestCase("")]
        public void ApplyPlanetTransfer_AlreadyNeutral_PreservesHeadquarters(string owner)
        {
            AssertNeutralHeadquartersPreserved(
                owner,
                () => _commands.ApplyPlanetTransfer(_targetPlanet, null)
            );
        }

        [Test]
        public void ApplyPlanetTransfer_AlreadyOwned_PreservesUprising()
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.BeginUprising();

            PlanetOwnershipChangedResult result = _commands.ApplyPlanetTransfer(
                _targetPlanet,
                _empire
            );

            Assert.IsNull(result);
            Assert.IsTrue(_targetPlanet.IsInUprising);
        }

        [Test]
        public void ReconcilePlanet_UncolonizedNeutralPlanetWithRegiment_DoesNotClaim()
        {
            (Planet planet, Regiment regiment) = StageUncolonizedPlanetWithFleet("wild5", "empire");
            _game.MoveNode(regiment, planet);

            List<GameResult> results = ReconcilePlanet(planet);

            Assert.IsNull(planet.GetOwnerInstanceID());
            Assert.IsEmpty(results);
        }

        [Test]
        public void ReconcilePlanet_ColonizedPlanetWithoutGarrison_TransfersToSupportController()
        {
            (Planet planet, Regiment _) = StageUncolonizedPlanetWithFleet("wild6", "empire");
            planet.IsColonized = true;
            _game.ChangeOwnership(planet, _empire.InstanceID);
            planet.SetPopularSupport(
                _rebels.InstanceID,
                _game.Config.SupportShift.OwnershipTransferThreshold
            );

            List<GameResult> results = ReconcilePlanet(planet);

            Assert.AreEqual(_rebels.InstanceID, planet.GetOwnerInstanceID());
            PlanetOwnershipChangedResult result = results
                .OfType<PlanetOwnershipChangedResult>()
                .Single(change => change.Planet == planet);
            Assert.AreEqual(_empire, result.PreviousOwner);
            Assert.AreEqual(_rebels, result.NewOwner);
            Assert.AreEqual(PlanetOwnershipChangeReason.PopularSupport, result.Reason);
        }

        [Test]
        public void ReconcilePlanet_ColonizedNeutralPlanetWithRegiment_TransfersToRegimentOwner()
        {
            (Planet planet, Regiment regiment) = StageUncolonizedPlanetWithFleet("wild7", "empire");
            planet.IsColonized = true;
            planet.OwnerInstanceID = "empire";
            _game.MoveNode(regiment, planet);
            planet.OwnerInstanceID = null;

            List<GameResult> results = ReconcilePlanet(planet);

            Assert.AreEqual(_empire.InstanceID, planet.GetOwnerInstanceID());
            PlanetOwnershipChangedResult result = results
                .OfType<PlanetOwnershipChangedResult>()
                .Single(change => change.Planet == planet);
            Assert.IsNull(result.PreviousOwner);
            Assert.AreEqual(_empire, result.NewOwner);
            Assert.AreEqual(PlanetOwnershipChangeReason.None, result.Reason);
        }

        /// <summary>
        /// Builds a regiment-aboard-fleet at an uncolonized planet, ready for the planet
        /// to accept it: complete, not-in-transit, present at the planet via fleet → ship,
        /// and the planet has the regiment's faction as a visitor.
        /// </summary>
        /// <param name="planetId">The planet id.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="positionX">The position x.</param>
        /// <returns>The result of stage uncolonized planet with fleet.</returns>
        private (Planet planet, Regiment regiment) StageUncolonizedPlanetWithFleet(
            string planetId,
            string ownerInstanceId,
            int positionX = 50
        )
        {
            PlanetSector planetSector = _targetPlanet.GetParentOfType<PlanetSector>();

            Planet planet = new Planet
            {
                InstanceID = planetId,
                DisplayName = planetId,
                OwnerInstanceID = null,
                IsColonized = false,
                PositionX = positionX,
                PositionY = 0,
            };
            _game.AttachNode(planet, planetSector);
            planet.AddVisitor(ownerInstanceId);

            Fleet fleet = new Fleet(ownerInstanceId, $"{ownerInstanceId}-fleet");
            _game.AttachNode(fleet, planet);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = $"{planetId}-ship",
                OwnerInstanceID = ownerInstanceId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 4,
            };
            _game.AttachNode(ship, fleet);

            Regiment regiment = new Regiment
            {
                InstanceID = $"{planetId}-reg",
                OwnerInstanceID = ownerInstanceId,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = null,
            };
            _game.AttachNode(regiment, ship);

            return (planet, regiment);
        }

        /// <summary>
        /// Builds support scene.
        /// </summary>
        /// <param name="support">The support.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="isColonized">Whether is colonized.</param>
        /// <returns>The constructed support scene.</returns>
        private static (Planet planet, PlanetaryControlCommands system) BuildSupportScene(
            int support,
            string ownerInstanceId = "empire",
            bool isColonized = true
        )
        {
            GameConfig config = new GameConfig();
            config.SupportShift.OwnershipTransferThreshold = 60;
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            game.AttachNode(planetSector, game.Galaxy);
            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = ownerInstanceId,
                IsColonized = isColonized,
                PopularSupport = new Dictionary<string, int> { { "empire", support } },
            };
            game.AttachNode(planet, planetSector);

            FogOfWarCommands fogOfWarSystem = new FogOfWarCommands(game);
            MovementCommands movementSystem = new MovementCommands(
                game,
                fogOfWarSystem,
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            PlanetaryControlCommands controlSystem = new PlanetaryControlCommands(
                game,
                new PlanetaryControlQueries(game),
                new FogOfWarQueries(game)
            );
            return (planet, controlSystem);
        }

        /// <summary>
        /// Adds faction.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <returns>The result of add faction.</returns>
        private Faction AddFaction(string instanceId)
        {
            Faction faction = new Faction { InstanceID = instanceId, DisplayName = instanceId };
            _game.GetFactions().Add(faction);
            return faction;
        }

        /// <summary>
        /// Adds building.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <returns>The result of add building.</returns>
        private Building AddBuilding(Planet planet, string instanceId, string ownerInstanceId)
        {
            Building building = new Building
            {
                InstanceID = instanceId,
                OwnerInstanceID = planet.GetOwnerInstanceID(),
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };

            _game.AttachNode(building, planet);

            if (building.GetOwnerInstanceID() != ownerInstanceId)
                _game.ChangeOwnership(building, ownerInstanceId);

            return building;
        }

        /// <summary>
        /// Captures planet snapshot.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="tick">The tick.</param>
        private void CapturePlanetSnapshot(Faction faction, Planet planet, int tick)
        {
            PlanetSector planetSector = planet.GetParentOfType<PlanetSector>();
            _game.CurrentTick = tick;
            new FogOfWarCommands(_game).TryRecordPlanetSnapshot(faction, planet);
        }

        /// <summary>
        /// Verifies that a redundant neutral ownership request preserves a stationed headquarters.
        /// </summary>
        /// <param name="owner">The neutral owner representation stored on the planet.</param>
        /// <param name="execute">The ownership request being tested.</param>
        private void AssertNeutralHeadquartersPreserved(
            string owner,
            Func<PlanetOwnershipChangedResult> execute
        )
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _empire.Settings.Headquarters = new HeadquartersSettings { IsMobile = true };
            _empire.HQInstanceID = _targetPlanet.InstanceID;
            _targetPlanet.IsHeadquarters = true;
            _targetPlanet.EnergyCapacity = 1;
            Building headquarters = new()
            {
                InstanceID = "mobile-headquarters",
                OwnerInstanceID = _empire.InstanceID,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(headquarters, _targetPlanet);
            _empire.HeadquartersUnitInstanceID = headquarters.InstanceID;
            _game.ChangeOwnership(_targetPlanet, null);
            _targetPlanet.OwnerInstanceID = owner;
            GameResultBus bus = new();
            using HeadquartersObserver observer = new(_game);
            observer.Connect(bus);

            PlanetOwnershipChangedResult change = execute();
            List<GameResult> results = bus.Publish(change);

            Assert.IsNull(change);
            Assert.IsEmpty(results);
            Assert.AreSame(
                headquarters,
                _game.GetSceneNodeByInstanceID<Building>(headquarters.InstanceID)
            );
            Assert.AreEqual(_empire.InstanceID, headquarters.OwnerInstanceID);
            Assert.IsFalse(_empire.HasLostHeadquarters);
            Assert.IsTrue(_targetPlanet.IsHeadquarters);
        }

        /// <summary>
        /// Transfers a planet and resolves the resulting lifecycle reactions.
        /// </summary>
        /// <param name="planet">The planet to transfer.</param>
        /// <param name="newOwner">The faction receiving control.</param>
        /// <returns>The initial ownership change.</returns>
        private PlanetOwnershipChangedResult ApplyPlanetTransfer(Planet planet, Faction newOwner)
        {
            PlanetOwnershipChangedResult result = _commands.ApplyPlanetTransfer(planet, newOwner);
            PublishResults(_commands, new[] { result });
            return result;
        }

        /// <summary>
        /// Reconciles a planet and resolves the resulting lifecycle reactions.
        /// </summary>
        /// <param name="planet">The planet whose control is reconciled.</param>
        /// <returns>All settled reconciliation results.</returns>
        private List<GameResult> ReconcilePlanet(Planet planet)
        {
            return PublishResults(_commands, _commands.ReconcilePlanet(planet));
        }

        /// <summary>
        /// Advances planetary control and resolves the resulting lifecycle reactions.
        /// </summary>
        /// <param name="commands">The control service to advance.</param>
        /// <returns>All settled tick results.</returns>
        private List<GameResult> ProcessTick(PlanetaryControlCommands commands)
        {
            IReadOnlyList<GameResult> results = new PlanetaryControlTickProcessor(
                commands
            ).ProcessTick(_game);
            return PublishResults(commands, results);
        }

        /// <summary>
        /// Publishes control results through the relevant runtime observers.
        /// </summary>
        /// <param name="commands">The control service that produced the results.</param>
        /// <param name="results">The results to settle.</param>
        /// <returns>The settled result sequence.</returns>
        private List<GameResult> PublishResults(
            PlanetaryControlCommands commands,
            IEnumerable<GameResult> results
        )
        {
            GameResultBus bus = new GameResultBus();
            MovementQueries movementQueries = new MovementQueries(_game);
            new CaptiveObserver(
                _game,
                _movementSystem,
                movementQueries,
                new CaptiveCommands(_game, _game.Random, _movementSystem)
            ).Connect(bus);
            new PlanetaryControlObserver(
                _game,
                commands,
                _movementSystem,
                new PlanetaryControlQueries(_game)
            ).Connect(bus);
            FogOfWarRecorder recorder = new FogOfWarRecorder();
            new FogOfWarObserver(
                _game,
                new FogOfWarCommands(_game, recorder),
                new FogOfWarQueries(_game),
                recorder
            ).Connect(bus);
            return bus.Publish(results);
        }

        /// <summary>
        /// Gets planet snapshot.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="planet">The planet.</param>
        /// <returns>The requested planet snapshot.</returns>
        private static PlanetSnapshot GetPlanetSnapshot(Faction faction, Planet planet)
        {
            PlanetSector planetSector = planet.GetParentOfType<PlanetSector>();
            return faction.Fog.Snapshots[planetSector.InstanceID].Planets[planet.InstanceID];
        }
    }
}
