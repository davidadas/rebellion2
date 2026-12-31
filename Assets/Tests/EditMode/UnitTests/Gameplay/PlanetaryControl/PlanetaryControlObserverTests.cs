using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using Rebellion.Util.Random;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class PlanetaryControlObserverTests
    {
        private GameRoot _game;
        private Faction _rebels;
        private Faction _empire;
        private Planet _targetPlanet;
        private Planet _empirePlanet;
        private MovementCommands _movementSystem;
        private PlanetaryControlCommands _commands;
        private PlanetaryControlObserver _observer;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());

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

            MovementQueries movementQueries = new MovementQueries(_game);
            _movementSystem = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                movementQueries
            );
            PlanetaryControlQueries controlQueries = new PlanetaryControlQueries(_game);
            _commands = new PlanetaryControlCommands(
                _game,
                controlQueries,
                new FogOfWarQueries(_game)
            );
            _observer = new PlanetaryControlObserver(
                _game,
                _commands,
                _movementSystem,
                controlQueries
            );
        }

        [Test]
        public void Connect_HeadquartersBombardedAndRemoved_AppliesOnePenaltyInItsSector()
        {
            Building headquarters = AttachMobileHeadquarters();
            PlanetSector sector = _targetPlanet.GetParentOfType<PlanetSector>();
            Planet empty = new() { InstanceID = "empty" };
            Planet destroyed = new()
            {
                InstanceID = "destroyed",
                IsDestroyed = true,
                IsColonized = true,
            };
            PlanetSector other = new() { InstanceID = "other" };
            Planet remote = new() { InstanceID = "remote", IsColonized = true };
            _game.AttachNode(empty, sector);
            _game.AttachNode(destroyed, sector);
            _game.AttachNode(other, _game.Galaxy);
            _game.AttachNode(remote, other);
            foreach (Planet planet in new[] { empty, destroyed, remote })
            {
                planet.SetPopularSupport(_rebels.InstanceID, 50);
                planet.SetPopularSupport(_empire.InstanceID, 50);
            }

            GameResultBus bus = new();
            using HeadquartersObserver observer = new(_game);
            observer.Connect(bus);
            _observer.Connect(bus);
            _game.DeleteNode(headquarters);
            List<GameResult> results = bus.Publish(
                new GameResult[]
                {
                    new BombardmentResult
                    {
                        Planet = _targetPlanet,
                        AttackingFaction = _empire,
                        DefenderOwnerInstanceID = _rebels.InstanceID,
                        HeadquartersDestroyed = true,
                        DestroyedBuildings = new List<Building> { headquarters },
                    },
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = headquarters,
                        Context = _targetPlanet,
                    },
                }
            );

            Assert.AreEqual(70, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(10, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
            CollectionAssert.AreEquivalent(
                new[] { _targetPlanet, _empirePlanet },
                results.OfType<PlanetSupportChangedResult>().Select(change => change.Planet)
            );
        }

        [Test]
        public void Connect_HostileTakeoverDestroysMobileHeadquarters_ResolvesNeighborControl()
        {
            AttachMobileHeadquarters();
            _game.Config.SupportShift.ControlChangeSupportShift = 0;
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 70);
            _game.ChangeOwnership(_empirePlanet, null);
            _empirePlanet.SetPopularSupport(_empire.InstanceID, 50);
            GameResultBus bus = new();
            using HeadquartersObserver observer = new(_game);
            observer.Connect(bus);
            _observer.Connect(bus);
            PlanetOwnershipChangedResult capture = _commands.TransferPlanet(_targetPlanet, _empire);
            capture.SourceEventInstanceID = "takeover";

            List<GameResult> results = bus.Publish(capture);

            PlanetOwnershipChangedResult claim = results
                .OfType<PlanetOwnershipChangedResult>()
                .Single(change => change.Planet == _empirePlanet);
            Assert.AreSame(_empire, claim.NewOwner);
            Assert.AreEqual(capture.SourceEventInstanceID, claim.SourceEventInstanceID);
        }

        [TestCase(false, 10, 80)]
        [TestCase(true, 0, 80)]
        [TestCase(true, 7, 73)]
        public void Connect_HeadquartersDestroyed_UsesOnlyConfiguredMobilePenalty(
            bool mobile,
            int penalty,
            int expectedSupport
        )
        {
            _rebels.Settings.Headquarters.IsMobile = mobile;
            _rebels.Settings.Headquarters.LossPenalty = penalty;
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 80);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 20);
            _game.ChangeOwnership(_targetPlanet, _rebels.InstanceID);
            GameResultBus bus = new();
            _observer.Connect(bus);

            bus.Publish(
                new HeadquartersDestroyedResult { Planet = _targetPlanet, Defender = _rebels }
            );

            Assert.AreEqual(expectedSupport, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
        }

        [Test]
        public void Connect_MobileHeadquartersDeparts_PreservesSectorSupport()
        {
            Building headquarters = AttachMobileHeadquarters();
            GameResultBus bus = new();
            using HeadquartersObserver observer = new(_game);
            observer.Connect(bus);
            _observer.Connect(bus);

            bus.Publish(
                new GameObjectEnrouteResult
                {
                    GameObject = headquarters,
                    PreviousPlanet = _targetPlanet,
                }
            );

            Assert.IsFalse(_targetPlanet.IsHeadquarters);
            Assert.AreEqual(80, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
        }

        [TestCase(false, 15)]
        [TestCase(true, 7)]
        public void Connect_FixedCapitalCapture_ShiftsOnlyPopulatedSystemsInItsSector(
            bool suppression,
            int expectedShift
        )
        {
            ConfigureFixedCapital();
            _game.CurrentTick = 10;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _empirePlanet.SetPopularSupport(_rebels.InstanceID, 80);
            _empirePlanet.SetPopularSupport(_empire.InstanceID, 20);

            PlanetSector sector = _targetPlanet.GetParentOfType<PlanetSector>();
            Planet unpopulated = new Planet { InstanceID = "unpopulated" };
            Planet destroyed = new Planet
            {
                InstanceID = "destroyed",
                IsColonized = true,
                IsDestroyed = true,
            };
            _game.AttachNode(unpopulated, sector);
            _game.AttachNode(destroyed, sector);
            PlanetSector otherSector = new PlanetSector { InstanceID = "other-sector" };
            _game.AttachNode(otherSector, _game.Galaxy);
            Planet remote = new Planet { InstanceID = "remote", IsColonized = true };
            _game.AttachNode(remote, otherSector);
            remote.SetPopularSupport(_rebels.InstanceID, 50);
            remote.SetPopularSupport(_empire.InstanceID, 50);

            if (suppression)
            {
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
            }

            GameResultBus bus = new();
            using HeadquartersObserver headquartersObserver = new(_game);
            headquartersObserver.Connect(bus);
            _observer.Connect(bus);
            PlanetOwnershipChangedResult capture = _commands.TransferPlanet(_empirePlanet, _rebels);
            capture.SourceEventInstanceID = "capture";
            List<GameResult> results = bus.Publish(capture);

            Assert.AreEqual(
                50 + expectedShift,
                _targetPlanet.GetPopularSupport(_rebels.InstanceID)
            );
            Assert.AreEqual(
                80 + expectedShift,
                _empirePlanet.GetPopularSupport(_rebels.InstanceID)
            );
            Assert.AreEqual(50, remote.GetPopularSupport(_rebels.InstanceID));
            CollectionAssert.AreEquivalent(
                new[] { _targetPlanet, _empirePlanet },
                results.OfType<PlanetSupportChangedResult>().Select(result => result.Planet)
            );
            PlanetOwnershipChangedResult reaction = results
                .OfType<PlanetOwnershipChangedResult>()
                .Single(result => result.Planet == _targetPlanet);
            Assert.AreEqual(10, reaction.Tick);
            Assert.AreEqual("capture", reaction.SourceEventInstanceID);
            Assert.AreEqual(suppression ? null : _rebels.InstanceID, _targetPlanet.OwnerInstanceID);
            _observer.Dispose();
        }

        [Test]
        public void HandleResults_CapitalBonusAtFullSupport_DoesNotTransferNeutralPlanet()
        {
            ConfigureFixedCapital();
            _targetPlanet.SetFullPopularSupport(_rebels.InstanceID);
            _empirePlanet.SetFullPopularSupport(_rebels.InstanceID);

            List<GameResult> results = _observer.HandleResults(
                new[] { _commands.TransferPlanet(_empirePlanet, _rebels) }
            );

            Assert.IsNull(_targetPlanet.OwnerInstanceID);
            Assert.IsEmpty(results.OfType<PlanetOwnershipChangedResult>());
        }

        [TestCase("empire", "rebels", 99, 16)]
        [TestCase("empire", "rebels", 100, 0)]
        [TestCase("rebels", "empire", 89, 26)]
        [TestCase("rebels", "empire", 90, 10)]
        [TestCase("empire", null, 50, 55)]
        [TestCase(null, "rebels", 50, 60)]
        [TestCase("rebels", null, 50, 60)]
        [TestCase(null, "empire", 50, 55)]
        public void HandleResults_FixedCapitalChanges_UseParticipatingSidesAndBeneficiaryLimit(
            string previousOwner,
            string newOwner,
            int opposingSupport,
            int expectedSupport
        )
        {
            ConfigureFixedCapital();
            _game.ChangeOwnership(_empirePlanet, previousOwner);
            Faction beneficiary =
                (newOwner == "rebels" || (newOwner == null && previousOwner == "empire"))
                    ? _rebels
                    : _empire;
            Faction opponent = beneficiary == _rebels ? _empire : _rebels;
            _targetPlanet.SetPopularSupport(opponent.InstanceID, opposingSupport);
            _targetPlanet.SetPopularSupport(beneficiary.InstanceID, 100 - opposingSupport);
            PlanetOwnershipChangedResult change =
                newOwner == null
                    ? _commands.ClearPlanetOwnership(_empirePlanet)
                    : _commands.TransferPlanet(_empirePlanet, beneficiary);

            _observer.HandleResults(new[] { change });

            Assert.AreEqual(
                expectedSupport,
                _targetPlanet.GetPopularSupport(beneficiary.InstanceID)
            );
        }

        [TestCase(false, 69)]
        [TestCase(true, 65)]
        public void HandleResults_FixedCapitalCapture_AppliesBonusRegardlessOfOrdinaryShiftLimit(
            bool alreadyShifted,
            int expectedSupport
        )
        {
            ConfigureFixedCapital();
            _game.CurrentTick = 10;
            _game.Config.SupportShift.ControlChangeSupportShift = 2;
            if (alreadyShifted)
                _empire.LastControlSupportShiftTick = _game.CurrentTick;

            _observer.HandleResults(
                new[]
                {
                    _commands.TransferPlanet(
                        _empirePlanet,
                        _rebels,
                        PlanetOwnershipChangeReason.PopularSupport
                    ),
                }
            );

            Assert.AreEqual(expectedSupport, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
        }

        [TestCase(90, 14)]
        [TestCase(89, 30)]
        public void HandleResults_CapitalRecaptured_ChecksSupportBeforeOrdinaryShift(
            int allianceSupport,
            int expectedEmpireSupport
        )
        {
            ConfigureFixedCapital();
            _game.CurrentTick = 10;
            _game.Config.SupportShift.ControlChangeSupportShift = 2;
            _game.ChangeOwnership(_empirePlanet, _rebels.InstanceID);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, allianceSupport);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 100 - allianceSupport);

            _observer.HandleResults(
                new[]
                {
                    _commands.TransferPlanet(
                        _empirePlanet,
                        _empire,
                        PlanetOwnershipChangeReason.PopularSupport
                    ),
                }
            );

            Assert.AreEqual(
                expectedEmpireSupport,
                _targetPlanet.GetPopularSupport(_empire.InstanceID)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Connect_TwoGarrisonsWithdrawnTogether_KeepsLoyalNeighborUnderRebelControl(
            bool capitalFirst
        )
        {
            ConfigureFixedCapital();
            _game.Config.SupportShift.GarrisonRemovalSupportShift = 10;
            _game.ChangeOwnership(_targetPlanet, _rebels.InstanceID);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 90);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 10);
            _game.ChangeOwnership(_empirePlanet, _rebels.InstanceID);
            _empirePlanet.SetFullPopularSupport(_empire.InstanceID);
            Planet other = new Planet
            {
                InstanceID = "other",
                OwnerInstanceID = _rebels.InstanceID,
                IsColonized = true,
            };
            _game.AttachNode(other, _targetPlanet.GetParentOfType<PlanetSector>());
            other.SetFullPopularSupport(_empire.InstanceID);
            GameResultBus bus = new();
            _observer.Connect(bus);

            bus.Publish(
                new[]
                {
                    new PlanetGarrisonChangedResult
                    {
                        Planet = capitalFirst ? _empirePlanet : other,
                    },
                    new PlanetGarrisonChangedResult
                    {
                        Planet = capitalFirst ? other : _empirePlanet,
                    },
                }
            );

            Assert.AreEqual(30, _targetPlanet.GetPopularSupport(_empire.InstanceID));
            Assert.AreEqual(_rebels.InstanceID, _targetPlanet.OwnerInstanceID);
        }

        [TestCase(89, 27)]
        [TestCase(90, 21)]
        [TestCase(100, 10)]
        public void Connect_SectorShiftCapturesCapital_ChecksNeighborWhenCapitalChangesHands(
            int rebelSupport,
            int expectedEmpireSupport
        )
        {
            ConfigureFixedCapital();
            _game.Config.SupportShift.GarrisonRemovalSupportShift = 10;
            _game.Config.SupportShift.ControlChangeSupportShift = 1;
            _game.ChangeOwnership(_targetPlanet, _rebels.InstanceID);
            _targetPlanet.SetFullPopularSupport(_empire.InstanceID);
            _game.ChangeOwnership(_empirePlanet, null);
            _empirePlanet.SetPopularSupport(_rebels.InstanceID, 48);
            _empirePlanet.SetPopularSupport(_empire.InstanceID, 52);
            Planet neighbor = new Planet
            {
                InstanceID = "neighbor",
                OwnerInstanceID = _rebels.InstanceID,
                IsColonized = true,
            };
            _game.AttachNode(neighbor, _targetPlanet.GetParentOfType<PlanetSector>());
            neighbor.SetPopularSupport(_rebels.InstanceID, rebelSupport);
            neighbor.SetPopularSupport(_empire.InstanceID, 100 - rebelSupport);
            GameResultBus bus = new();
            _observer.Connect(bus);

            bus.Publish(new PlanetGarrisonChangedResult { Planet = _targetPlanet });

            Assert.AreEqual(_empire.InstanceID, _empirePlanet.OwnerInstanceID);
            Assert.AreEqual(expectedEmpireSupport, neighbor.GetPopularSupport(_empire.InstanceID));
        }

        [TestCase(89, 79)]
        [TestCase(90, 85)]
        [TestCase(100, 96)]
        public void Connect_BombardmentTransfersCapital_ChecksLimitsBeforeSectorPenalty(
            int rebelSupport,
            int expectedRebelSupport
        )
        {
            ConfigureFixedCapital();
            _game.Config.SupportShift.ControlChangeSupportShift = 1;
            _game.Config.Combat.Bombardment.CivilianSupportPenalty = -20;
            _rebels.Settings.CivilianBombardmentCoreSupportPenalty = -4;
            _empirePlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            _game.ChangeOwnership(_empirePlanet, null);
            _empirePlanet.SetPopularSupport(_rebels.InstanceID, 45);
            _empirePlanet.SetPopularSupport(_empire.InstanceID, 55);
            _game.ChangeOwnership(_targetPlanet, _rebels.InstanceID);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, rebelSupport);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 100 - rebelSupport);
            GameResultBus bus = new();
            _observer.Connect(bus);

            bus.Publish(
                new BombardmentResult
                {
                    Planet = _empirePlanet,
                    AttackingFaction = _rebels,
                    Type = BombardmentType.Civilian,
                    EnergyCapacityDamage = 1,
                }
            );

            Assert.AreEqual(_empire.InstanceID, _empirePlanet.OwnerInstanceID);
            Assert.AreEqual(
                expectedRebelSupport,
                _targetPlanet.GetPopularSupport(_rebels.InstanceID)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Connect_CombatReducesExistingNeutralClaim_LeavesItForPlanetaryControl(
            bool bombardment
        )
        {
            ConfigureFixedCapital();
            _game.Config.SupportShift.ControlChangeSupportShift = 1;
            _rebels.Settings.CivilianBombardmentCoreSupportPenalty = -1;
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 61);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 39);
            _empirePlanet.SetFullPopularSupport(_empire.InstanceID);
            GameResultBus bus = new();
            _observer.Connect(bus);
            GameResult combat = bombardment
                ? new BombardmentResult
                {
                    Planet = _empirePlanet,
                    AttackingFaction = _rebels,
                    Type = BombardmentType.Civilian,
                    EnergyCapacityDamage = 1,
                }
                : new PopularSupportShiftResult
                {
                    Planet = _targetPlanet,
                    Faction = _rebels,
                    Shift = -1,
                };

            bus.Publish(combat);

            Assert.IsNull(_targetPlanet.OwnerInstanceID);
            Assert.AreEqual(60, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            bus.Publish(new PlanetaryControlTickProcessor(_commands).ProcessTick(_game));
            Assert.AreEqual(_rebels.InstanceID, _targetPlanet.OwnerInstanceID);
        }

        [TestCase(true, 68)]
        [TestCase(false, 53)]
        public void Connect_BattleSupportTransfersCapital_ChecksNeighborAtTransfer(
            bool capitalFirst,
            int expectedRebelSupport
        )
        {
            ConfigureFixedCapital();
            _game.Config.SupportShift.ControlChangeSupportShift = 1;
            _game.ChangeOwnership(_empirePlanet, _rebels.InstanceID);
            _empirePlanet.SetPopularSupport(_rebels.InstanceID, 60);
            _empirePlanet.SetPopularSupport(_empire.InstanceID, 40);
            _game.ChangeOwnership(_targetPlanet, _rebels.InstanceID);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 90);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 10);
            GameResultBus bus = new();
            _observer.Connect(bus);
            Planet[] planets = capitalFirst
                ? new[] { _empirePlanet, _targetPlanet }
                : new[] { _targetPlanet, _empirePlanet };

            bus.Publish(
                planets
                    .Select(planet => new PopularSupportShiftResult
                    {
                        Planet = planet,
                        Faction = _rebels,
                        Shift = -20,
                    })
                    .ToArray()
            );

            Assert.AreEqual(_empire.InstanceID, _empirePlanet.OwnerInstanceID);
            Assert.AreEqual(
                expectedRebelSupport,
                _targetPlanet.GetPopularSupport(_rebels.InstanceID)
            );
            Assert.AreEqual(
                capitalFirst ? _rebels.InstanceID : null,
                _targetPlanet.OwnerInstanceID
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_MobileHeadquartersOrDisabledBonus_DoesNotShiftSupport(bool mobile)
        {
            ConfigureFixedCapital();
            _empire.Settings.Headquarters.IsMobile = mobile;
            if (!mobile)
            {
                _empire.Settings.FixedCapitalSupportShift = 0;
                _rebels.Settings.FixedCapitalSupportShift = 0;
            }

            _observer.HandleResults(new[] { _commands.TransferPlanet(_empirePlanet, _rebels) });

            Assert.AreEqual(50, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
        }

        [Test]
        public void HandleResults_SequentialSupportTransfers_PreservesResultOrderAndTicks()
        {
            _game.CurrentTick = 50;
            _game.Config.SupportShift.OwnershipTransferThreshold = 60;
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _empire.InstanceID, 50 },
                { _rebels.InstanceID, 50 },
            };

            List<GameResult> results = _observer.HandleResults(
                new[]
                {
                    new PopularSupportShiftResult
                    {
                        Planet = _targetPlanet,
                        Faction = _empire,
                        Shift = 20,
                        Tick = 4,
                    },
                    new PopularSupportShiftResult
                    {
                        Planet = _targetPlanet,
                        Faction = _empire,
                        Shift = -20,
                        Tick = 5,
                    },
                }
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    typeof(PlanetStatChangedResult),
                    typeof(PlanetOwnershipChangedResult),
                    typeof(PlanetStatChangedResult),
                    typeof(PlanetOwnershipChangedResult),
                },
                results.Select(result => result.GetType())
            );
            CollectionAssert.AreEqual(new[] { 4, 4, 5, 5 }, results.Select(result => result.Tick));
        }

        [Test]
        public void HandleResults_ClampedBombardmentPenalty_DoesNotReconcileUnchangedSupport()
        {
            _targetPlanet.IsDestroyed = true;
            _empirePlanet.SetFullPopularSupport(_rebels.InstanceID);
            string ownerBefore = _empirePlanet.OwnerInstanceID;

            List<GameResult> results = _observer.HandleResults(
                new[]
                {
                    new BombardmentCompletedResult
                    {
                        Planet = _targetPlanet,
                        PlanetDestroyed = true,
                        AttackingFaction = _empire,
                    },
                }
            );

            Assert.IsEmpty(results.OfType<PlanetOwnershipChangedResult>());
            Assert.AreEqual(ownerBefore, _empirePlanet.OwnerInstanceID);
            Assert.AreEqual(100, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
        }

        [Test]
        public void HandleResults_DestroyedPlanetGarrisonChange_DoesNotAssignController()
        {
            _targetPlanet.SetFullPopularSupport(_rebels.InstanceID);
            _targetPlanet.IsDestroyed = true;

            List<GameResult> results = _observer.HandleResults(
                new[] { new PlanetGarrisonChangedResult { Planet = _targetPlanet } }
            );

            Assert.IsEmpty(results);
            Assert.IsNull(_targetPlanet.OwnerInstanceID);
        }

        [Test]
        public void HandleResults_CoreSinglePointSupportShift_AppliesShiftAndReconcilesOwnership()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            _game.ChangeOwnership(_targetPlanet, _rebels.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _empire.InstanceID, 60 },
                { _rebels.InstanceID, 40 },
            };
            List<GameResult> results = _observer.HandleResults(
                new[]
                {
                    new PopularSupportShiftResult
                    {
                        Planet = _targetPlanet,
                        Faction = _empire,
                        Shift = 1,
                    },
                }
            );

            Assert.AreEqual(61, _targetPlanet.GetPopularSupport(_empire.InstanceID));
            Assert.AreEqual(_empire.InstanceID, _targetPlanet.OwnerInstanceID);
            Assert.AreEqual(2, results.Count);
        }

        [Test]
        public void HandleResults_NullGarrisonEntryAfterChange_ThrowsAfterApplyingEarlierChange()
        {
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 100);

            Assert.Throws<NullReferenceException>(() =>
                _observer.HandleResults(
                    new PlanetGarrisonChangedResult[]
                    {
                        new PlanetGarrisonChangedResult { Planet = _targetPlanet },
                        null,
                    }
                )
            );

            Assert.AreEqual(_empire.InstanceID, _targetPlanet.OwnerInstanceID);
        }

        [Test]
        public void HandleResults_NullGarrisonBatch_ReturnsNoReactions()
        {
            Assert.IsEmpty(
                _observer.HandleResults((IReadOnlyList<PlanetGarrisonChangedResult>)null)
            );
        }

        [Test]
        public void HandleResults_NullSupportBatch_ReturnsNoReactions()
        {
            Assert.IsEmpty(_observer.HandleResults((IReadOnlyList<PopularSupportShiftResult>)null));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_MultipleGarrisonChanges_UsesFinalSourcePerPlanet(bool colonized)
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.IsColonized = colonized;
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 100);
            _empirePlanet.SetPopularSupport(_rebels.InstanceID, 100);

            List<GameResult> results = _observer.HandleResults(
                new[]
                {
                    new PlanetGarrisonChangedResult
                    {
                        Planet = _targetPlanet,
                        SourceEventInstanceID = "FIRST",
                    },
                    new PlanetGarrisonChangedResult { Planet = _empirePlanet },
                    new PlanetGarrisonChangedResult
                    {
                        Planet = _targetPlanet,
                        SourceEventInstanceID = "LAST",
                    },
                }
            );

            PlanetOwnershipChangedResult[] transfers = results
                .OfType<PlanetOwnershipChangedResult>()
                .ToArray();
            Assert.AreEqual(2, transfers.Length);
            Assert.AreSame(_targetPlanet, transfers[0].Planet);
            Assert.AreEqual("LAST", transfers[0].SourceEventInstanceID);
            Assert.AreSame(_empirePlanet, transfers[1].Planet);
            Assert.IsNull(transfers[1].SourceEventInstanceID);
        }

        [TestCase("empire", 60, "empire")]
        [TestCase("empire", 59, null)]
        [TestCase("rebels", 60, "rebels")]
        public void HandleResults_LastStationedRegiment_ReconcilesControl(
            string supportFactionId,
            int support,
            string expectedOwnerId
        )
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport.Clear();
            _targetPlanet.SetPopularSupport(supportFactionId, support);

            Regiment regiment = EntityFactory.CreateRegiment("garrison", _empire.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);

            Fleet fleet = EntityFactory.CreateFleet("carrier-fleet", _empire.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 1,
            };
            _game.AttachNode(fleet, _targetPlanet);
            _game.AttachNode(ship, fleet);

            _movementSystem.RequestMove(regiment, ship);
            IReadOnlyList<GameResult> movementResults = new MovementTickProcessor(
                _movementSystem
            ).ProcessTick(_game);
            List<GameResult> controlResults = _observer.HandleResults(
                movementResults.OfType<PlanetGarrisonChangedResult>().ToList()
            );

            Assert.AreEqual(expectedOwnerId, _targetPlanet.GetOwnerInstanceID());
            Assert.IsTrue(
                movementResults
                    .OfType<PlanetGarrisonChangedResult>()
                    .Any(result => result.Planet == _targetPlanet)
            );

            List<PlanetOwnershipChangedResult> changes = controlResults
                .OfType<PlanetOwnershipChangedResult>()
                .Where(result => result.Planet == _targetPlanet)
                .ToList();

            if (expectedOwnerId == _empire.InstanceID)
            {
                Assert.IsEmpty(changes);
                return;
            }

            PlanetOwnershipChangedResult change = changes.Single();
            Assert.AreEqual(_empire, change.PreviousOwner);
            Assert.AreEqual(expectedOwnerId, change.NewOwner?.InstanceID);
            Assert.AreEqual(PlanetOwnershipChangeReason.GarrisonRemoved, change.Reason);
            Assert.IsEmpty(
                new PlanetaryControlTickProcessor(_commands)
                    .ProcessTick(_game)
                    .OfType<PlanetOwnershipChangedResult>()
                    .Where(result => result.Planet == _targetPlanet)
            );
        }

        [Test]
        public void HandleResults_LastOuterRimGarrisonRemoved_ReroutesAllInboundUnitsToNearestFleet()
        {
            (Regiment garrison, List<IMovable> inboundUnits) = BuildOuterRimGarrisonRemovalScene(
                unitsPerType: 2
            );
            (_, Fleet fleet, CapitalShip carrier) = AddNearbyCarrier(
                "nearest",
                positionX: 35,
                starfighterCapacity: 2,
                regimentCapacity: 2
            );

            RemoveGarrisonAndReconcile(garrison);

            Assert.AreEqual(_rebels.InstanceID, _targetPlanet.GetOwnerInstanceID());
            Assert.IsTrue(inboundUnits.All(unit => unit.GetParentOfType<Fleet>() == fleet));
            Assert.IsTrue(inboundUnits.All(unit => unit.GetParent() == carrier));
        }

        [Test]
        public void HandleResults_NearestFleetHasPartialCapacity_ReroutesOverflowToNextPlanet()
        {
            (Regiment garrison, List<IMovable> inboundUnits) = BuildOuterRimGarrisonRemovalScene(
                unitsPerType: 2
            );
            (_, _, CapitalShip carrier) = AddNearbyCarrier(
                "nearest",
                positionX: 35,
                starfighterCapacity: 1,
                regimentCapacity: 1
            );

            RemoveGarrisonAndReconcile(garrison);

            Assert.AreEqual(
                1,
                inboundUnits.OfType<Starfighter>().Count(unit => unit.GetParent() == carrier)
            );
            Assert.AreEqual(
                1,
                inboundUnits.OfType<Regiment>().Count(unit => unit.GetParent() == carrier)
            );
            Assert.AreEqual(
                2,
                inboundUnits.OfType<Officer>().Count(unit => unit.GetParent() == carrier)
            );
            Assert.AreEqual(
                1,
                inboundUnits.OfType<Starfighter>().Count(unit => unit.GetParent() == _empirePlanet)
            );
            Assert.AreEqual(
                1,
                inboundUnits.OfType<Regiment>().Count(unit => unit.GetParent() == _empirePlanet)
            );
        }

        [Test]
        public void HandleResults_TwoNearbyFleetsHavePartialCapacity_DistributesOverflowByProximity()
        {
            (Regiment garrison, List<IMovable> inboundUnits) = BuildOuterRimGarrisonRemovalScene(
                unitsPerType: 3
            );
            (_, _, CapitalShip nearestCarrier) = AddNearbyCarrier(
                "nearest",
                positionX: 35,
                starfighterCapacity: 1,
                regimentCapacity: 1
            );
            (_, _, CapitalShip secondCarrier) = AddNearbyCarrier(
                "second",
                positionX: 45,
                starfighterCapacity: 1,
                regimentCapacity: 1
            );

            RemoveGarrisonAndReconcile(garrison);

            Assert.AreEqual(
                1,
                inboundUnits.OfType<Starfighter>().Count(unit => unit.GetParent() == nearestCarrier)
            );
            Assert.AreEqual(
                1,
                inboundUnits.OfType<Regiment>().Count(unit => unit.GetParent() == nearestCarrier)
            );
            Assert.AreEqual(
                3,
                inboundUnits.OfType<Officer>().Count(unit => unit.GetParent() == nearestCarrier)
            );
            Assert.AreEqual(
                1,
                inboundUnits.OfType<Starfighter>().Count(unit => unit.GetParent() == secondCarrier)
            );
            Assert.AreEqual(
                1,
                inboundUnits.OfType<Regiment>().Count(unit => unit.GetParent() == secondCarrier)
            );
            Assert.AreEqual(
                1,
                inboundUnits.OfType<Starfighter>().Count(unit => unit.GetParent() == _empirePlanet)
            );
            Assert.AreEqual(
                1,
                inboundUnits.OfType<Regiment>().Count(unit => unit.GetParent() == _empirePlanet)
            );
        }

        [Test]
        public void HandleResults_LastOuterRimGarrisonRemoved_SkipsBlockadedDestination()
        {
            (Regiment garrison, List<IMovable> inboundUnits) = BuildOuterRimGarrisonRemovalScene(
                unitsPerType: 1
            );
            Planet blockadedPlanet = AddEmpirePlanet("blockaded", positionX: 35);
            AddBlockadingFleet(blockadedPlanet, "blockading");

            RemoveGarrisonAndReconcile(garrison);

            Assert.IsTrue(BlockadeQueries.IsBlockaded(null, blockadedPlanet));
            Assert.IsTrue(inboundUnits.All(unit => unit.GetParent() == _empirePlanet));
        }

        [Test]
        public void HandleResults_LastOuterRimGarrisonRemovedWithNoSafeDestination_CapturesOfficerAndDestroysCombatUnits()
        {
            (Regiment garrison, List<IMovable> inboundUnits) = BuildOuterRimGarrisonRemovalScene(
                unitsPerType: 1
            );
            AddBlockadingFleet(_empirePlanet, "blockading");
            Officer officer = inboundUnits.OfType<Officer>().Single();
            Starfighter starfighter = inboundUnits.OfType<Starfighter>().Single();
            Regiment regiment = inboundUnits.OfType<Regiment>().Single();

            RemoveGarrisonAndReconcile(garrison);

            Assert.IsTrue(BlockadeQueries.IsBlockaded(null, _empirePlanet));
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual(_rebels.InstanceID, officer.CaptorInstanceID);
            Assert.AreSame(_targetPlanet, officer.GetParent());
            Assert.IsNull(
                _game.GetSceneNodeByInstanceID<Starfighter>(starfighter.InstanceID, true)
            );
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID, true));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_LastGarrisonRemovedWithoutDestination_DestroysStationedFighter(
            bool becomesNeutral
        )
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(
                becomesNeutral,
                1
            );
            _game.DeleteNode(_empirePlanet);

            List<GameResult> results = RemoveGarrisonAndReconcile(garrison);

            Assert.AreEqual(
                becomesNeutral ? null : _rebels.InstanceID,
                _targetPlanet.OwnerInstanceID
            );
            Assert.AreEqual(
                1,
                results
                    .OfType<UnitDestroyedResult>()
                    .Count(result => result.DestroyedObject == fighter)
            );
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID, true));
            Assert.IsNull(fighter.GetParent());
            Assert.IsNull(fighter.Movement);
            Assert.AreEqual(_empire.InstanceID, fighter.OwnerInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_LastGarrisonRemovedWithoutHyperdrive_DestroysStationedFighter(
            bool becomesNeutral
        )
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(
                becomesNeutral,
                0
            );

            RemoveGarrisonAndReconcile(garrison);

            Assert.IsNull(_game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID, true));
            Assert.IsNull(fighter.GetParent());
            Assert.IsNull(fighter.Movement);
        }

        [Test]
        public void HandleResults_StationedFighterCannotEvacuate_LogsLossBelowWarningLevel()
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(false, 0);
            string fighterName = fighter.GetDisplayName();
            GameLogger.LogLevel previousLevel = GameLogger.MinimumLevel;
            List<UnityEngine.LogType> evacuationLogs = new();
            UnityEngine.Application.LogCallback capture = (message, _, type) =>
            {
                if (
                    message.Contains(fighterName, StringComparison.Ordinal)
                    && message.Contains("evacuat", StringComparison.Ordinal)
                )
                    evacuationLogs.Add(type);
            };

            GameLogger.SetMinimumLevel(GameLogger.LogLevel.Debug);
            UnityEngine.Application.logMessageReceived += capture;
            try
            {
                RemoveGarrisonAndReconcile(garrison);
            }
            finally
            {
                UnityEngine.Application.logMessageReceived -= capture;
                GameLogger.SetMinimumLevel(previousLevel);
            }

            Assert.That(evacuationLogs, Is.EqualTo(new[] { UnityEngine.LogType.Log }));
        }

        [TestCase(false, 0)]
        [TestCase(false, 1)]
        [TestCase(true, 0)]
        [TestCase(true, 1)]
        public void HandleResults_LastGarrisonRemovedWithLocalCarrier_BoardsStationedFighter(
            bool becomesNeutral,
            int hyperdrive
        )
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(
                becomesNeutral,
                hyperdrive
            );
            (_, Fleet fleet, CapitalShip carrier) = AddNearbyCarrier("local", 35, 1, 0);
            _game.MoveNode(fleet, _targetPlanet);
            _commands.OwnershipChanging += _observer.ObserveOwnershipChange;

            RemoveGarrisonAndReconcile(garrison);

            Assert.AreSame(carrier, fighter.GetParent());
            Assert.AreSame(_targetPlanet, fighter.GetParentOfType<Planet>());
            Assert.IsNull(fighter.Movement);
            Assert.IsTrue(fighter.IsActive());
            Assert.AreEqual(_empire.InstanceID, fighter.OwnerInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_ManufacturedDeliveryDisplacedToLocalCarrier_KeepsFighterOperational(
            bool reload
        )
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            (_, Fleet fleet, CapitalShip carrier) = AddNearbyCarrier("local", 0, 1, 0);
            _game.MoveNode(fleet, _targetPlanet);
            Starfighter fighter = EntityFactory.CreateStarfighter("delivering", _empire.InstanceID);
            fighter.MaxSquadronSize = 12;
            fighter.CurrentSquadronSize = 12;
            fighter.ManufacturingStatus = ManufacturingStatus.Delivering;
            _game.AttachNode(fighter, _targetPlanet);
            _movementSystem.RequestMove(fighter, _targetPlanet, _empirePlanet);
            Assert.IsNotNull(fighter.Movement);
            fighter.Movement.SetPosition(new Point(1, 0));
            _commands.OwnershipChanging += _observer.ObserveOwnershipChange;

            PlanetOwnershipChangedResult change = _commands.TransferPlanet(_targetPlanet, _rebels);
            List<GameResult> results = _observer.HandleResults(new[] { change });

            Assert.AreSame(carrier, fighter.GetParent());
            Assert.IsNull(fighter.Movement);
            GameObjectDeployedResult deployment = results
                .OfType<GameObjectDeployedResult>()
                .Single();
            Assert.AreSame(fighter, deployment.GameObject);
            Assert.AreEqual(_game.CurrentTick, deployment.Tick);
            if (reload)
            {
                GameSerializer serializer = new GameSerializer(typeof(GameRoot));
                using StringWriter output = new StringWriter();
                serializer.Serialize(output, _game);
                using StringReader input = new StringReader(output.ToString());
                GameRoot restored = (GameRoot)serializer.Deserialize(input);
                fighter = restored.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID);
            }

            Assert.IsTrue(SpaceCombatQueries.IsActiveStarfighter(fighter));
            Assert.IsTrue(new CombatUnitSnapshot(fighter).WasOperational);
        }

        [Test]
        public void HandleResults_DelayedNeutralizationWithLocalCarrier_BoardsDespiteBlockade()
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(true, 0);
            (_, Fleet fleet, CapitalShip carrier) = AddNearbyCarrier("local", 35, 1, 0);
            _game.MoveNode(fleet, _targetPlanet);
            AddBlockadingFleet(_targetPlanet, "blockading");

            RemoveGarrisonAndReconcile(garrison);

            Assert.IsTrue(BlockadeQueries.IsBlockadedFor(null, _targetPlanet, _empire.InstanceID));
            Assert.AreSame(carrier, fighter.GetParent());
            Assert.IsNull(fighter.Movement);
            Assert.AreEqual(_empire.InstanceID, fighter.OwnerInstanceID);
        }

        [Test]
        public void HandleResults_LastGarrisonRemovedOnNeutralPlanet_RetainsUnfinishedFighter()
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(true, 0);
            fighter.ManufacturingStatus = ManufacturingStatus.Building;
            _game.DeleteNode(_empirePlanet);

            RemoveGarrisonAndReconcile(garrison);

            Assert.AreSame(_targetPlanet, fighter.GetParent());
            Assert.AreSame(
                fighter,
                _game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID)
            );
            Assert.IsNull(fighter.Movement);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_LastGarrisonRemovedWithRemoteDestinations_PrefersFriendlyPlanet(
            bool becomesNeutral
        )
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(
                becomesNeutral,
                1
            );
            AddNearbyCarrier("nearer", 35, 1, 0);

            RemoveGarrisonAndReconcile(garrison);

            Assert.AreSame(_empirePlanet, fighter.GetParent());
            Assert.IsNotNull(fighter.Movement);
            Assert.AreEqual(_targetPlanet.PositionX, fighter.Movement.CurrentPosition.X);
            Assert.AreEqual(_empire.InstanceID, fighter.OwnerInstanceID);
            Assert.IsTrue(fighter.IsActive());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_LastGarrisonRemovedWithOnlyRemoteCarrier_EvacuatesStationedFighter(
            bool becomesNeutral
        )
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(
                becomesNeutral,
                1
            );
            (_, _, CapitalShip carrier) = AddNearbyCarrier("remote", 35, 1, 0);
            _game.DeleteNode(_empirePlanet);

            RemoveGarrisonAndReconcile(garrison);

            Assert.AreSame(carrier, fighter.GetParent());
            Assert.IsNotNull(fighter.Movement);
            Assert.AreEqual(_empire.InstanceID, fighter.OwnerInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_EvacuatedStationedFighter_CompletesArrival(bool useCarrier)
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(true, 1);
            ContainerNode destination = _empirePlanet;
            if (useCarrier)
            {
                (_, _, CapitalShip carrier) = AddNearbyCarrier("remote", 35, 1, 0);
                _game.DeleteNode(_empirePlanet);
                destination = carrier;
            }
            RemoveGarrisonAndReconcile(garrison);
            Assert.IsNotNull(fighter.Movement);
            MovementTickProcessor processor = new MovementTickProcessor(_movementSystem);
            int remainingTicks = fighter.Movement.TicksRemaining();

            for (int tick = 0; tick <= remainingTicks; tick++)
                processor.ProcessTick(_game);

            Assert.AreSame(destination, fighter.GetParent());
            Assert.IsNull(fighter.Movement);
            Assert.IsTrue(fighter.IsActive());
            Assert.AreEqual(_empire.InstanceID, fighter.OwnerInstanceID);
        }

        [TestCase(false, 0)]
        [TestCase(false, 1)]
        [TestCase(true, 0)]
        [TestCase(true, 1)]
        public void HandleResults_LastGarrisonRemovedWithFullLocalCarrier_RequiresHyperdriveToEscape(
            bool becomesNeutral,
            int hyperdrive
        )
        {
            (Regiment garrison, Starfighter fighter) = BuildStationedFighterScene(
                becomesNeutral,
                hyperdrive
            );
            (_, Fleet fleet, _) = AddNearbyCarrier("full", 35, 0, 0);
            _game.MoveNode(fleet, _targetPlanet);

            RemoveGarrisonAndReconcile(garrison);

            Assert.AreSame(hyperdrive == 0 ? null : _empirePlanet, fighter.GetParent());
            Assert.AreEqual(hyperdrive != 0, fighter.Movement != null);
        }

        [Test]
        public void HandleResults_DelayedOwnershipChange_PreservesCaptureTickAndUsesCurrentEscapeClock()
        {
            _game.CurrentTick = 50;
            _game.Config.Captive.EscapeAttemptInterval.Minimum = 4;
            _game.Config.Captive.EscapeAttemptInterval.Maximum = 4;
            _game.ChangeOwnership(_empirePlanet, null);
            _game.Config.Assassination.KillProbability = 0;
            Officer officer = EntityFactory.CreateOfficer("displaced", _empire.InstanceID);
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _game.AttachNode(officer, _targetPlanet);
            _game.ChangeOwnership(_targetPlanet, _rebels.InstanceID);

            List<GameResult> results = _observer.HandleResults(
                new[]
                {
                    new PlanetOwnershipChangedResult
                    {
                        Planet = _targetPlanet,
                        PreviousOwner = _empire,
                        NewOwner = _rebels,
                        Tick = 4,
                    },
                }
            );

            Assert.AreEqual(4, results.OfType<OfficerCaptureChangedResult>().Single().Tick);
            Assert.AreEqual(54, officer.NextEscapeAttemptTick);
        }

        [Test]
        public void HandleResults_BlockadedOwnershipChange_ResolvesEvacuationAgainstPriorBlockade()
        {
            _game.Config.Blockade.CapitalShipWithdrawalPenaltyPercent = 100;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            AddBlockadingFleet(_targetPlanet, "capturing");
            Regiment regiment = EntityFactory.CreateRegiment("evacuating", _empire.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);

            MovementQueries movementQueries = new MovementQueries(_game);
            MovementCommands movement = new MovementCommands(
                _game,
                new FogOfWarCommands(_game),
                new FleetCommands(_game),
                new FogOfWarQueries(_game),
                movementQueries,
                new FixedRNG()
            );
            PlanetaryControlObserver observer = new PlanetaryControlObserver(
                _game,
                _commands,
                movement,
                new PlanetaryControlQueries(_game)
            );

            PlanetOwnershipChangedResult change = _commands.TransferPlanet(_targetPlanet, _rebels);
            List<GameResult> reactions = observer.HandleResults(new[] { change });

            CollectionAssert.Contains(change.BlockadedFactionInstanceIDs, _empire.InstanceID);
            Assert.IsFalse(BlockadeQueries.IsBlockaded(null, _targetPlanet));
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID, true));
            Assert.AreSame(
                regiment,
                reactions.OfType<EvacuationLossesResult>().Single().LostRegiments.Single()
            );
        }

        [TestCase(true, 100, 0, true, true)]
        [TestCase(true, 100, 0, false, true)]
        [TestCase(true, 100, 100, true, false)]
        [TestCase(true, 0, 0, true, false)]
        [TestCase(false, 100, 0, true, false)]
        public void HandleResults_LastGarrisonRemoved_StationedOfficerFacesRemainingFleet(
            bool blockaded,
            int detection,
            int evasion,
            bool immediateTransition,
            bool captured
        )
        {
            PrepareOfficerEvacuation(detection, evasion);
            _targetPlanet.IsColonized = false;
            Regiment garrison = EntityFactory.CreateRegiment("garrison", _empire.InstanceID);
            garrison.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(garrison, _targetPlanet);
            Officer officer = StationOfficer("evacuee");
            if (blockaded)
                AddBlockadingFleet(_targetPlanet, "blockading");

            using CaptiveObserver captiveObserver = new(
                _game,
                _movementSystem,
                new MovementQueries(_game),
                new CaptiveCommands(_game, _game.Random, _movementSystem)
            );
            GameResultBus bus = new();
            _observer.Connect(bus);
            captiveObserver.Connect(bus);
            if (immediateTransition)
                _commands.OwnershipChanging += _observer.ObserveOwnershipChange;
            _game.DeleteNode(garrison);

            List<GameResult> results = bus.Publish(
                new PlanetGarrisonChangedResult { Planet = _targetPlanet, Tick = _game.CurrentTick }
            );

            Assert.IsNull(_targetPlanet.OwnerInstanceID);
            Assert.AreEqual(captured, officer.IsCaptured);
            Assert.AreEqual(captured ? _rebels.InstanceID : null, officer.CaptorInstanceID);
            Assert.AreEqual(
                captured ? 1 : 0,
                results.OfType<OfficerCaptureChangedResult>().Count()
            );
            if (captured)
            {
                Assert.AreEqual(_rebels.InstanceID, officer.GetParent().OwnerInstanceID);
                Assert.IsNull(officer.Movement);
            }
            else
            {
                Assert.AreSame(_empirePlanet, officer.GetParent());
                Assert.IsNotNull(officer.Movement);
            }
        }

        [Test]
        public void HandleResults_OfficersFleeingTogether_DecoyShieldsLeaderThroughArrival()
        {
            PrepareOfficerEvacuation();
            _game.Config.ProbabilityTables.Mission.FleetDecoy = new() { { -1000, 100 } };
            Officer decoy = StationOfficer("decoy");
            Officer leader = StationOfficer("leader");
            leader.IsMain = true;
            AddBlockadingFleet(_targetPlanet, "departure");

            List<GameResult> results = LosePlanet();

            Assert.IsEmpty(results.OfType<OfficerCaptureChangedResult>());
            Assert.IsNotNull(leader.Movement);
            Assert.IsNotNull(decoy.Movement);
            Assert.AreEqual(leader.Movement.MovementGroupID, decoy.Movement.MovementGroupID);
            Assert.AreEqual(leader.Movement.TransitTicks, decoy.Movement.TransitTicks);
            Assert.AreEqual(leader.InstanceID, decoy.Movement.RecoveryLeaderInstanceID);
            Assert.AreEqual(leader.InstanceID, leader.Movement.RecoveryLeaderInstanceID);
            AddBlockadingFleet(_empirePlanet, "arrival");
            _game.Config.ProbabilityTables.Mission.FleetDecoy = new() { { -1000, 0 } };
            foreach (Officer officer in new[] { decoy, leader })
            {
                officer.Movement = SerializationHelper.Deserialize<MovementState>(
                    SerializationHelper.Serialize(officer.Movement)
                );
                TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);
            }

            IReadOnlyList<GameResult> arrivals = new MovementTickProcessor(
                _movementSystem
            ).ProcessTick(_game);

            Assert.AreEqual(2, arrivals.OfType<OfficerCaptureChangedResult>().Count());
            Assert.IsEmpty(arrivals.OfType<UnitArrivedResult>());
        }

        [TestCase(false, false, false)]
        [TestCase(false, false, true)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        public void HandleResults_DecoyDuelsPatrol_OnlyFreeDecoyShieldsLeader(
            bool arrival,
            bool captured,
            bool injured
        )
        {
            PrepareEvacuationDuel(captured);
            _game.Config.DuelResolution.MinimumInjuryChance = injured ? 100 : 0;

            (Officer leader, Officer decoy) = ResolveDecoyDuel(arrival);

            Assert.AreEqual(injured, decoy.InjuryPoints > 0);
            Assert.AreEqual(captured, decoy.IsCaptured);
            Assert.AreEqual(captured, leader.IsCaptured);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_FirstShipWoundsDecoy_SecondShipUsesReducedCombat(bool arrival)
        {
            PrepareOfficerEvacuation(detection: 0);
            _game.Config.ProbabilityTables.Mission.FleetDecoy = new() { { -1000, 0 } };
            _game.Config.ProbabilityTables.Mission.Evasion = new() { { 0, 0 }, { 40, 100 } };
            _game.Config.DuelResolution.MinimumInjuryChance = 100;
            Officer leader = StationOfficer("leader");
            leader.IsMain = true;
            Officer decoy = StationOfficer("decoy");
            decoy.Ratings[SkillRating.Combat] = 40;
            Planet checkpoint = arrival ? _empirePlanet : _targetPlanet;
            AddBlockadingFleet(checkpoint, "first");
            AddBlockadingFleet(checkpoint, "second");
            List<GameResult> results = arrival ? LosePlanet(leader, decoy) : LosePlanet();

            OfficerInjuryChangedResult[] hits = results
                .OfType<OfficerInjuryChangedResult>()
                .Where(hit => hit.Officer == decoy)
                .ToArray();
            Assert.AreEqual(2, hits.Length);
            Assert.Greater(hits[1].PreviousInjuryPoints, 0);
            Assert.AreEqual(_rebels.InstanceID, decoy.CaptorInstanceID);
            Assert.AreEqual("second-capital-ship", decoy.GetParent().InstanceID);
            Assert.IsFalse(leader.IsCaptured);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void HandleResults_PatrolDuel_AdmiralLosesCommandOnlyOnInjury(
            bool duelInjury,
            bool eventInjury
        )
        {
            PrepareEvacuationDuel(captured: false);
            _game.Config.DuelResolution.MinimumInjuryChance = duelInjury ? 100 : 0;
            StationOfficer("traveler").ForceValue = 100;
            Officer defender = AddForcePatrol(_targetPlanet);
            defender.CurrentRank = OfficerRank.Admiral;
            defender.Ratings[SkillRating.Leadership] = 90;
            if (eventInjury)
                _game
                    .GetEventPool()
                    .Add(
                        new GameEvent
                        {
                            InstanceID = "patrol-injury",
                            Triggers = new() { new GameTrigger("DuelCompleted") },
                            Actions = new()
                            {
                                new ApplyOfficerInjuryAction
                                {
                                    OfficerInstanceID = defender.InstanceID,
                                    Amount = 9,
                                },
                            },
                        }
                    );
            Fleet fleet = defender.GetParentOfType<Fleet>();
            fleet.GetChildren<CapitalShip>().Single().Bombardment = 10;
            int Strength() =>
                BombardmentQueries.GetBombardmentStrength(
                    new[] { fleet },
                    _game.Config.Combat.Bombardment
                );
            int commanded = Strength();
            Assert.Greater(commanded, 10);

            List<GameResult> results = LosePlanet();

            bool wounded = duelInjury || eventInjury;
            Assert.AreEqual(wounded, defender.InjuryPoints > 0);
            Assert.AreEqual(wounded ? 10 : commanded, Strength());
            Assert.AreEqual(wounded ? OfficerRank.None : OfficerRank.Admiral, defender.CurrentRank);
            Assert.AreEqual(wounded ? 1 : 0, results.OfType<OfficerRankChangedResult>().Count());
            if (wounded)
            {
                OfficerCommandChangedResult change = results
                    .OfType<OfficerCommandChangedResult>()
                    .Single();
                Assert.AreSame(defender, change.Officer);
                Assert.AreSame(fleet, change.Context);
                Assert.IsNull(change.CommandTarget);
                Assert.AreEqual(eventInjury ? "patrol-injury" : null, change.SourceEventInstanceID);
            }
        }

        [TestCase(false, PlanetOwnershipChangeReason.None)]
        [TestCase(true, PlanetOwnershipChangeReason.None)]
        [TestCase(false, PlanetOwnershipChangeReason.Assault)]
        [TestCase(true, PlanetOwnershipChangeReason.Assault)]
        public void HandleResults_OrbitalCaptureDuringTakeover_PrisonerBoardsCapturingShip(
            bool duel,
            PlanetOwnershipChangeReason reason
        )
        {
            PrepareEvacuationDuel(captured: true);
            Officer officer = StationOfficer("traveler");
            officer.ForceValue = duel ? 100 : 0;
            Officer defender = AddForcePatrol(_targetPlanet);
            using GameSession session = TestGameData.CreateSession(_game);
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();

            List<GameResult> results = session.Pipeline.ProcessResults(
                new[] { control.TransferPlanet(_targetPlanet, _rebels, reason) }
            );

            var capture = results.OfType<OfficerCaptureChangedResult>().Single();
            Assert.AreEqual(duel, capture.ReportContext is DuelCompletedResult);
            Assert.AreSame(_targetPlanet, capture.ParentAtCapture);
            Assert.AreSame(defender.GetParent(), officer.GetParent());
            Assert.AreEqual(_rebels.InstanceID, officer.CaptorInstanceID);
            Assert.IsNull(officer.Movement);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_PatrolDuel_MovingPatrolPreservesCustodyAndInjuryLocation(
            bool moveFleet
        )
        {
            PrepareEvacuationDuel(captured: true);
            _game.Config.DuelResolution.MinimumInjuryChance = 100;
            Officer traveler = StationOfficer("traveler");
            traveler.ForceValue = 100;
            Officer defender = AddForcePatrol(_targetPlanet);
            CapitalShip ship = defender.GetParentOfType<CapitalShip>();
            Planet elsewhere = AddEmpirePlanet("elsewhere", 300);
            _game.ChangeOwnership(elsewhere, _rebels.InstanceID);
            _game
                .GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "recall-patrol",
                        Triggers = new() { new GameTrigger("DuelCompleted") },
                        Actions = new()
                        {
                            new PlaceUnitsAction
                            {
                                UnitInstanceID = moveFleet
                                    ? ship.GetParent().InstanceID
                                    : defender.InstanceID,
                                DestinationInstanceID = elsewhere.InstanceID,
                            },
                        },
                    }
                );
            using GameSession session = TestGameData.CreateSession(
                _game,
                new MessageDefinition
                {
                    ResultType = MessageResultType.OfficerInjured,
                    MessageType = MessageType.Mission,
                    Subject = "Injured at {system}",
                }
            );
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();

            List<GameResult> results = session.Pipeline.ProcessResults(
                new[] { control.ClearPlanetOwnership(_targetPlanet) }
            );

            Assert.AreSame(elsewhere, defender.GetParentOfType<Planet>());
            var report = _rebels.Messages.Values.SelectMany(list => list).Single();
            Assert.AreEqual(_targetPlanet.InstanceID, report.EventLocationInstanceID);
            Assert.AreEqual(defender.InstanceID, report.NavigationTargetInstanceID);
            Assert.IsTrue(traveler.IsCaptured);
            Assert.AreSame(ship, traveler.GetParent());
            Assert.AreSame(moveFleet ? elsewhere : _targetPlanet, ship.GetParentOfType<Planet>());
            var capture = results.OfType<OfficerCaptureChangedResult>().Single();
            Assert.AreSame(_targetPlanet, capture.ParentAtCapture);
            Assert.AreSame(defender, capture.CapturingUnit);
            Assert.AreEqual(_rebels.InstanceID, capture.CaptorInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_PatrolDuelChangesOrigin_UsesCommittedOwner(bool captured)
        {
            PrepareEvacuationDuel(captured);
            Officer traveler = StationOfficer("traveler");
            traveler.ForceValue = 100;
            AddForcePatrol(_targetPlanet);
            _game
                .GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "take-control",
                        MaximumActivations = 1,
                        Triggers = new() { new GameTrigger("DuelCompleted") },
                        Actions = new()
                        {
                            new ChangeOwnerAction
                            {
                                FactionInstanceID = _rebels.InstanceID,
                                Planets =
                                {
                                    new SelectPlanets { InstanceID = _targetPlanet.InstanceID },
                                },
                            },
                        },
                    }
                );

            List<GameResult> results = LosePlanet();

            var changes = results.OfType<PlanetOwnershipChangedResult>().ToList();
            Assert.AreEqual(2, changes.Count);
            Assert.AreSame(_empire, changes[0].PreviousOwner);
            Assert.IsNull(changes[0].NewOwner);
            Assert.IsNull(changes[1].PreviousOwner);
            Assert.AreSame(_rebels, changes[1].NewOwner);
            Assert.AreEqual("take-control", changes[1].SourceEventInstanceID);
            Assert.AreEqual(_rebels.InstanceID, _targetPlanet.OwnerInstanceID);
            Assert.AreEqual(captured, traveler.IsCaptured);
            Assert.AreEqual(
                captured ? 0 : 1,
                results.OfType<GameObjectEnrouteResult>().Count(r => r.GameObject == traveler)
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_PatrolChangesFleet_ReroutesIncomingOfficersAndSplitsCargo(
            bool transferDefender
        )
        {
            Officer defender = AddForcePatrol(_targetPlanet);
            defender.CurrentRank = OfficerRank.Admiral;
            CapitalShip ship = defender.GetParentOfType<CapitalShip>();
            Fleet fleet = ship.GetParentOfType<Fleet>();
            ship.StarfighterCapacity = ship.RegimentCapacity = 1;
            CapitalShip escort = (CapitalShip)ship.CreateCopy(recursive: false);
            escort.InstanceID = "escort";
            _game.AttachNode(escort, fleet);
            Starfighter squadron = new()
            {
                InstanceID = "squadron",
                OwnerInstanceID = _rebels.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Regiment troops = new()
            {
                InstanceID = "troops",
                OwnerInstanceID = _rebels.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                ManufacturingFactionInstanceIDs = new() { _rebels.InstanceID },
            };
            SpecialForces team = new()
            {
                InstanceID = "team",
                OwnerInstanceID = _rebels.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Planet origin = AddEmpirePlanet("origin", 300);
            _game.ChangeOwnership(origin, _rebels.InstanceID);
            Officer inbound = EntityFactory.CreateOfficer("inbound", _rebels.InstanceID);
            inbound.Movement = TestMovement.Create(
                18,
                3,
                previousLocationInstanceID: origin.InstanceID,
                destinationPlanetInstanceID: _targetPlanet.InstanceID
            );
            foreach (IMovable unit in new IMovable[] { squadron, troops, team, inbound })
                _game.AttachNode(unit, ship);

            ISceneNode[] transfers = transferDefender
                ? new ISceneNode[] { defender, ship }
                : new ISceneNode[] { ship };
            using GameSession session = TestGameData.CreateSession(_game);
            List<GameResult> results = session.Pipeline.ProcessResults(
                session
                    .GetService<PlanetaryControlCommands>()
                    .ChangeOwnership(_empire, Array.Empty<Planet>(), transfers)
            );

            Assert.AreSame(fleet, escort.GetParent());
            Assert.AreSame(escort, squadron.GetParent());
            Assert.AreSame(transferDefender ? ship : escort, defender.GetParent());
            Assert.AreEqual(OfficerRank.None, defender.CurrentRank);
            Assert.AreSame(fleet, results.OfType<OfficerCommandChangedResult>().Single().Context);
            Assert.AreSame(origin, inbound.GetParent());
            Assert.IsNotNull(inbound.Movement);
            Assert.AreEqual(_empire.InstanceID, team.OwnerInstanceID);
            Assert.AreSame(ship, team.GetParent());
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Regiment>(troops.InstanceID));
            Assert.AreSame(troops, results.OfType<UnitDestroyedResult>().Single().DestroyedObject);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HandleResults_PatrolChangesSides_PreservesInactiveCrewAndEscort(
            bool disableShip
        )
        {
            Officer officer = AddForcePatrol(_targetPlanet);
            CapitalShip ship = officer.GetParentOfType<CapitalShip>();
            CapitalShip escort = (CapitalShip)ship.CreateCopy(recursive: false);
            escort.InstanceID = "escort";
            _game.AttachNode(escort, ship.GetParent());
            Planet refuge = AddEmpirePlanet("refuge", 300);
            _game.ChangeOwnership(refuge, _rebels.InstanceID);
            _game.SetNodeEnabled(escort, false);
            _game.SetNodeEnabled(officer, false);
            _game.SetNodeEnabled(ship, !disableShip);

            using GameSession session = TestGameData.CreateSession(_game);
            session.Pipeline.ProcessResults(
                session
                    .GetService<PlanetaryControlCommands>()
                    .ChangeOwnership(_empire, Array.Empty<Planet>(), new[] { ship })
            );

            Assert.AreSame(
                escort,
                _game.GetSceneNodeByInstanceID<CapitalShip>(
                    escort.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.IsFalse(escort.IsEnabled);
            Assert.IsFalse(officer.IsEnabled);
            Assert.AreEqual(!disableShip, ship.IsEnabled);
            Assert.AreSame(refuge, officer.GetParent());
            _game.SetNodeEnabled(ship, true);
            _game.SetNodeEnabled(escort, true);
            _game.SetNodeEnabled(officer, true);
            Assert.AreEqual(_empire.InstanceID, ship.GetParent().OwnerInstanceID);
            Assert.AreEqual(_rebels.InstanceID, escort.GetParent().OwnerInstanceID);
            Assert.DoesNotThrow(() => ship.GetParentOfType<Fleet>().CreateCopy(recursive: true));
        }

        [TestCase(true, true, false, false)]
        [TestCase(true, false, false, false)]
        [TestCase(false, true, false, false)]
        [TestCase(false, false, false, false)]
        [TestCase(true, true, true, false)]
        [TestCase(true, false, true, false)]
        [TestCase(false, true, true, false)]
        [TestCase(true, false, true, true)]
        public void HandleResults_PatrolChangesSides_PreservesValidCustody(
            bool transferShip,
            bool transferDefender,
            bool departFirst,
            bool disableShip
        )
        {
            PrepareEvacuationDuel(captured: true);
            Officer traveler = StationOfficer("traveler");
            traveler.ForceValue = 100;
            Officer defender = AddForcePatrol(_targetPlanet);
            CapitalShip ship = defender.GetParentOfType<CapitalShip>();
            Planet refuge = AddEmpirePlanet("refuge", 300);
            _game.ChangeOwnership(refuge, _rebels.InstanceID);
            bool transferTraveler = !transferShip && !transferDefender;
            ChangeOwnerAction transfer = new()
            {
                FactionInstanceID = transferTraveler ? _rebels.InstanceID : _empire.InstanceID,
            };
            if (transferShip)
                transfer.Units.Add(
                    new SelectCapitalShips
                    {
                        InstanceID = ship.InstanceID,
                        IncludeInactive = disableShip,
                    }
                );
            if (transferDefender || transferTraveler)
                transfer.Units.Add(
                    new SelectOfficers
                    {
                        InstanceID = transferTraveler ? traveler.InstanceID : defender.InstanceID,
                    }
                );
            GameEvent change = new()
            {
                InstanceID = "change-allegiance",
                Triggers = new() { new GameTrigger("DuelCompleted") },
            };
            if (departFirst)
                change.Actions.Add(
                    new SendUnitsAction
                    {
                        UnitInstanceID = ship.GetParent().InstanceID,
                        DestinationInstanceID = refuge.InstanceID,
                    }
                );
            if (disableShip)
                change.Actions.Add(
                    new SetNodeStateAction
                    {
                        InstanceID = ship.InstanceID,
                        State = SceneNodeState.Inactive,
                    }
                );
            change.Actions.Add(transfer);
            _game.GetEventPool().Add(change);

            LosePlanet();

            Assert.AreEqual(
                transferShip ? _empire.InstanceID : _rebels.InstanceID,
                ship.OwnerInstanceID
            );
            Assert.AreEqual(
                transferDefender ? _empire.InstanceID : _rebels.InstanceID,
                defender.OwnerInstanceID
            );
            Assert.AreEqual(
                transferTraveler ? _rebels.InstanceID : _empire.InstanceID,
                traveler.OwnerInstanceID
            );
            Assert.AreSame(ship, traveler.GetParent());
            Assert.AreEqual(traveler.OwnerInstanceID != ship.OwnerInstanceID, traveler.IsCaptured);
            Assert.AreEqual(
                traveler.IsCaptured ? ship.OwnerInstanceID : null,
                traveler.CaptorInstanceID
            );
            Assert.AreEqual(
                defender.OwnerInstanceID == ship.OwnerInstanceID,
                defender.GetParent() == ship
            );
            Assert.AreEqual(ship.OwnerInstanceID, ship.GetParent().OwnerInstanceID);
            Assert.DoesNotThrow(() => ship.GetParentOfType<Fleet>().CreateCopy(recursive: true));
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(_game)
            );
            restored.SetConfig(_game.Config);
            using GameSession resumed = TestGameData.CreateSession(restored);
            resumed.Tick.ReconcileLoadedState();
            CapitalShip restoredShip = restored.GetSceneNodeByInstanceID<CapitalShip>(
                ship.InstanceID,
                includeDisabled: true
            );
            Assert.AreEqual(!disableShip, restoredShip.IsEnabled);
            restored.SetNodeEnabled(restoredShip, true);
            Officer loaded = restored.GetSceneNodeByInstanceID<Officer>(traveler.InstanceID);
            Assert.AreEqual(ship.InstanceID, loaded.GetParent().InstanceID);
            Assert.AreEqual(traveler.IsCaptured, loaded.IsCaptured);
            MovementState journey = loaded.GetParentOfType<Fleet>().Movement;
            Assert.AreEqual(departFirst, journey != null);
            if (departFirst && transferDefender != transferShip)
            {
                Officer displaced = restored.GetSceneNodeByInstanceID<Officer>(defender.InstanceID);
                Assert.IsNotNull(displaced.Movement);
                Assert.AreEqual(journey.TransitTicks, displaced.Movement.TransitTicks);
                Assert.AreEqual(journey.TicksElapsed, displaced.Movement.TicksElapsed);
            }
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void HandleResults_PrisonerTakenByAnotherGuard_UsesTheirShip(
            bool arrival,
            bool destroyPatrol
        )
        {
            PrepareEvacuationDuel(captured: true);
            Officer traveler = StationOfficer("traveler");
            traveler.ForceValue = 100;
            Officer patrol = AddForcePatrol(arrival ? _empirePlanet : _targetPlanet);
            CapitalShip first = patrol.GetParentOfType<CapitalShip>();
            CapitalShip second = (CapitalShip)first.CreateCopy(recursive: false);
            second.InstanceID = "guard-ship";
            _game.AttachNode(second, first.GetParent());
            Officer guard = EntityFactory.CreateOfficer("guard", _rebels.InstanceID);
            _game.AttachNode(guard, second);
            GameEvent change = new()
            {
                InstanceID = "change-guard",
                Triggers = new()
                {
                    new GameTrigger("DuelCompleted")
                    {
                        Filters = { ["FirstOfficerInstanceID"] = traveler.InstanceID },
                    },
                },
                Actions = new()
                {
                    new SetCaptureStatusAction
                    {
                        OfficerInstanceID = traveler.InstanceID,
                        IsCaptured = false,
                    },
                    new SetCaptureStatusAction
                    {
                        OfficerInstanceID = traveler.InstanceID,
                        IsCaptured = true,
                        CaptorUnitInstanceID = guard.InstanceID,
                        CanEscape = false,
                    },
                },
            };
            if (destroyPatrol)
                change.Actions.Add(
                    new DestroyUnitsAction
                    {
                        Selectors = { new SelectCapitalShips { InstanceID = first.InstanceID } },
                    }
                );
            _game.GetEventPool().Add(change);

            List<GameResult> results = arrival ? LosePlanet(traveler) : LosePlanet();

            CollectionAssert.AreEqual(
                new[] { true, false, true },
                results
                    .OfType<OfficerCaptureChangedResult>()
                    .Where(change => change.TargetOfficer == traveler)
                    .Select(change => change.IsCaptured)
            );
            Assert.IsTrue(traveler.IsCaptured);
            Assert.IsFalse(traveler.CanEscape);
            Assert.AreSame(second, traveler.GetParent());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_SecondDuelDestroysPatrol_BothPrisonersContinue(bool arrival)
        {
            PrepareEvacuationDuel(captured: true);
            Officer leader = StationOfficer("leader");
            leader.IsMain = true;
            Officer decoy = StationOfficer("decoy");
            leader.ForceValue = decoy.ForceValue = 100;
            Officer defender = AddForcePatrol(arrival ? _empirePlanet : _targetPlanet);
            CapitalShip ship = defender.GetParentOfType<CapitalShip>();
            Officer other = EntityFactory.CreateOfficer("other", _rebels.InstanceID);
            other.ForceValue = 100;
            _game.AttachNode(other, ship);
            _game
                .GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "destroy-patrol",
                        Triggers = new()
                        {
                            new GameTrigger("DuelCompleted")
                            {
                                Filters = { ["FirstOfficerInstanceID"] = leader.InstanceID },
                            },
                        },
                        Actions = new()
                        {
                            new DestroyUnitsAction
                            {
                                Selectors =
                                {
                                    new SelectCapitalShips { InstanceID = ship.InstanceID },
                                },
                            },
                        },
                    }
                );

            Officer[] party = { leader, decoy };
            List<GameResult> results = arrival ? LosePlanet(party) : LosePlanet();
            foreach (Officer officer in party)
            {
                CollectionAssert.AreEqual(
                    new[] { true, false },
                    results
                        .OfType<OfficerCaptureChangedResult>()
                        .Where(change => change.TargetOfficer == officer)
                        .Select(change => change.IsCaptured)
                );
                Assert.IsFalse(officer.IsCaptured);
                Assert.AreSame(_empirePlanet, officer.GetParent());
                if (arrival)
                    Assert.AreEqual(
                        1,
                        results.OfType<UnitArrivedResult>().Count(r => r.Unit == officer)
                    );
                else
                    Assert.AreEqual(leader.InstanceID, officer.Movement.RecoveryLeaderInstanceID);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_PrisonerFreedDuringDuel_ContinuesEvacuation(bool destroyShip)
        {
            PrepareEvacuationDuel(captured: true);
            Officer traveler = StationOfficer("traveler");
            traveler.ForceValue = 100;
            Officer patrol = AddForcePatrol(_targetPlanet);
            Planet refuge = AddEmpirePlanet("refuge", 300);
            _game.ChangeOwnership(refuge, _rebels.InstanceID);
            GameAction action = destroyShip
                ? new DestroyUnitsAction
                {
                    Selectors =
                    {
                        new SelectCapitalShips { InstanceID = patrol.GetParent().InstanceID },
                    },
                }
                : new SetCaptureStatusAction
                {
                    OfficerInstanceID = traveler.InstanceID,
                    IsCaptured = false,
                };
            _game
                .GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "free-traveler",
                        Triggers = new() { new GameTrigger("DuelCompleted") },
                        Actions = new() { action },
                    }
                );

            List<GameResult> results = LosePlanet();

            CollectionAssert.AreEqual(
                new[] { true, false },
                results
                    .OfType<OfficerCaptureChangedResult>()
                    .Where(change => change.TargetOfficer == traveler)
                    .Select(change => change.IsCaptured)
            );
            Assert.IsFalse(traveler.IsCaptured);
            Assert.AreEqual(0, traveler.NextEscapeAttemptTick);
            Assert.AreSame(_empirePlanet, traveler.GetParent());
            Assert.AreEqual(traveler.InstanceID, traveler.Movement.RecoveryLeaderInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_WoundedOfficerLeaves_ReportsDepartureSystem(bool duel)
        {
            PrepareEvacuationDuel(captured: false);
            _game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, 100 } };
            _game.Config.DuelResolution.MinimumInjuryChance = 100;
            Officer traveler = StationOfficer("traveler");
            traveler.ForceValue = duel ? 100 : 0;
            AddForcePatrol(_targetPlanet);
            using GameSession session = TestGameData.CreateSession(
                _game,
                new MessageDefinition
                {
                    ResultType = MessageResultType.OfficerInjured,
                    MessageType = MessageType.Mission,
                    Subject = "Injured at {system}",
                }
            );
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();
            session.Pipeline.ProcessResults(new[] { control.ClearPlanetOwnership(_targetPlanet) });

            Assert.AreSame(_empirePlanet, traveler.GetParent());
            Assert.IsNotNull(traveler.Movement);
            var message = _empire.Messages.Values.SelectMany(list => list).Single();
            Assert.AreEqual(_targetPlanet.InstanceID, message.EventLocationInstanceID);
            Assert.AreEqual("Injured at Target", message.Title);
            Assert.AreEqual(traveler.InstanceID, message.NavigationTargetInstanceID);
        }

        [TestCase(0, 1)]
        [TestCase(10, 0)]
        public void HandleResults_DecoyHurtInDuelAndInterception_ReportsOnlyNewInjury(
            int initialInjury,
            int expectedReports
        )
        {
            PrepareEvacuationDuel(captured: false);
            _game.Config.DuelResolution.MinimumInjuryChance = 100;
            _game.Config.ProbabilityTables.Mission.FleetDecoy = new() { { -1000, 0 } };
            _game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 0 } };
            StationOfficer("leader").IsMain = true;
            Officer decoy = StationOfficer("decoy");
            decoy.ForceValue = 100;
            decoy.InjuryPoints = initialInjury;
            AddForcePatrol(_targetPlanet);
            using GameSession session = TestGameData.CreateSession(
                _game,
                new MessageDefinition
                {
                    ResultType = MessageResultType.OfficerInjured,
                    MessageType = MessageType.Mission,
                    Subject = "Injured",
                }
            );
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();

            List<GameResult> results = session.Pipeline.ProcessResults(
                new[] { control.ClearPlanetOwnership(_targetPlanet) }
            );

            Assert.AreEqual(
                2,
                results.OfType<OfficerInjuryChangedResult>().Count(hit => hit.Officer == decoy)
            );
            Assert.AreEqual(
                expectedReports,
                _empire
                    .Messages.Values.SelectMany(list => list)
                    .Count(message => message.ResultType == MessageResultType.OfficerInjured)
            );
        }

        [TestCase(false, "leader")]
        [TestCase(false, "decoy")]
        [TestCase(true, "leader")]
        [TestCase(true, "decoy")]
        public void HandleResults_DuelTransfersOfficer_RemovesOfficerFromPatrolCheck(
            bool arrival,
            string transferred
        )
        {
            PrepareEvacuationDuel(captured: false);
            ChangeOwnerAction transfer = new()
            {
                FactionInstanceID = _rebels.InstanceID,
                Units = { new SelectOfficers { InstanceID = transferred } },
            };

            (Officer leader, Officer decoy) = ResolveDecoyDuel(arrival, transfer);

            Officer switched = transferred == "leader" ? leader : decoy;
            Assert.AreEqual(_rebels.InstanceID, switched.OwnerInstanceID);
            Assert.IsFalse(switched.IsCaptured);
            Assert.AreEqual(transferred == "decoy", leader.IsCaptured);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_DuelMovesLeader_PatrolCannotCaptureAtAnotherPlanet(bool arrival)
        {
            PrepareEvacuationDuel(captured: false);
            Planet elsewhere = AddEmpirePlanet("other", 300);
            AddBlockadingFleet(elsewhere, "other-patrol");
            PlaceUnitsAction move = new()
            {
                UnitInstanceID = "leader",
                DestinationInstanceID = elsewhere.InstanceID,
            };

            (Officer leader, _) = ResolveDecoyDuel(arrival, move, diversion: 0);

            Assert.AreSame(elsewhere, leader.GetParent());
            Assert.IsFalse(leader.IsCaptured);
            Assert.IsNull(leader.Movement);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void HandleResults_ForceDefenderInOrbit_DuelReplacesOrdinaryCapture(
            bool captured,
            bool losesRefuge
        )
        {
            PrepareEvacuationDuel(captured);
            Officer traveler = StationOfficer("traveler");
            traveler.ForceValue = 100;
            Officer defender = AddForcePatrol(_targetPlanet);
            GameEvent duelEvent = new()
            {
                InstanceID = "evacuation-duel",
                Triggers = new() { new GameTrigger("DuelCompleted") },
                Actions = new()
                {
                    new SetEventVariableAction
                    {
                        Key = "duels",
                        Operation = EventVariableOperation.Add,
                        Operand = 1,
                    },
                },
            };
            _game.GetEventPool().Add(duelEvent);
            if (losesRefuge)
            {
                AddNearbyCarrier("fallback", 30, 0, 0);
                duelEvent.Actions.Add(
                    new ChangeOwnerAction
                    {
                        FactionInstanceID = _rebels.InstanceID,
                        Planets = { new SelectPlanets { InstanceID = _empirePlanet.InstanceID } },
                    }
                );
            }

            List<GameResult> results = LosePlanet();

            Assert.AreEqual(1, _game.EventRuntime.GetVariable("duels"));
            Assert.AreEqual(captured, traveler.IsCaptured);
            Assert.AreEqual(
                captured ? 1 : 0,
                results.OfType<OfficerCaptureChangedResult>().Count()
            );
            Assert.AreEqual(!captured, traveler.Movement != null);
            if (losesRefuge)
            {
                Assert.AreEqual(_rebels.InstanceID, _empirePlanet.OwnerInstanceID);
                Assert.AreEqual("fallback-carrier", traveler.GetParent().InstanceID);
            }
            if (captured)
            {
                OfficerCaptureChangedResult capture = results
                    .OfType<OfficerCaptureChangedResult>()
                    .Single();
                DuelCompletedResult duel = (DuelCompletedResult)capture.ReportContext;
                Assert.AreSame(traveler, duel.EncounteredOfficer);
                Assert.AreSame(defender, duel.OpposingOfficer);
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void HandleResults_DisplacedGeneral_ResignsOnceBeforeInterception(
            bool evades,
            bool killed
        )
        {
            PrepareOfficerEvacuation(evasion: evades ? 100 : 0);
            Officer officer = StationOfficer("general");
            officer.CurrentRank = OfficerRank.General;
            _game.Config.DuelResolution.MinimumInjuryChance = killed ? 100 : 0;
            _game.Config.Assassination.KillProbability = killed ? 100 : 0;
            AddBlockadingFleet(_targetPlanet, "patrol");

            List<GameResult> results = LosePlanet();

            Assert.AreEqual(killed, officer.IsKilled);
            Assert.AreEqual(!evades && !killed, officer.IsCaptured);
            Assert.AreEqual(OfficerRank.None, officer.CurrentRank);
            OfficerRankChangedResult rank = results.OfType<OfficerRankChangedResult>().Single();
            Assert.AreEqual(OfficerRank.General, rank.PreviousRank);
            OfficerCommandChangedResult resignation = results
                .OfType<OfficerCommandChangedResult>()
                .Single();
            Assert.AreSame(_targetPlanet, resignation.Context);
            Assert.IsNull(resignation.CommandTarget);
            Assert.Less(
                results.IndexOf(resignation),
                results.FindIndex(result =>
                    result
                        is OfficerCaptureChangedResult
                            or OfficerKilledResult
                            or GameObjectEnrouteResult
                )
            );
        }

        [TestCase(false, 0)]
        [TestCase(true, 0)]
        [TestCase(false, 1)]
        [TestCase(true, 1)]
        public void HandleResults_LastFriendlyFighterDisplaced_RechecksOrbitBeforeDeparture(
            bool fighterFirst,
            int hyperdrive
        )
        {
            PrepareOfficerEvacuation();
            Officer officer = fighterFirst ? null : StationOfficer("evacuee");
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", _empire.InstanceID);
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.MaxSquadronSize = 1;
            fighter.CurrentSquadronSize = 1;
            fighter.Hyperdrive = hyperdrive;
            _game.AttachNode(fighter, _targetPlanet);
            officer ??= StationOfficer("evacuee");
            AddBlockadingFleet(_targetPlanet, "patrol");
            Assert.IsFalse(
                BlockadeQueries.IsBlockadedFor(_game, _targetPlanet, _empire.InstanceID)
            );

            List<GameResult> results = LosePlanet();

            if (hyperdrive == 0)
                Assert.AreSame(
                    fighter,
                    results.OfType<UnitDestroyedResult>().Single().DestroyedObject
                );
            else
            {
                Assert.AreSame(_empirePlanet, fighter.GetParent());
                Assert.IsNotNull(fighter.Movement);
            }
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsNull(officer.Movement);
            Assert.AreEqual(1, results.OfType<OfficerCaptureChangedResult>().Count());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Connect_ContestedOrbitAfterReload_EvacuatesOnceAgainstSurvivingForces(
            bool enemyWins
        )
        {
            PrepareOfficerEvacuation();
            Officer officer = StationOfficer("waiting");
            officer.CurrentRank = OfficerRank.General;
            (Planet rebelHome, Fleet friendly, _) = AddNearbyCarrier("friendly", 10, 0, 0);
            _game.MoveNode(friendly, _targetPlanet);
            _game.ChangeOwnership(rebelHome, _rebels.InstanceID);
            AddBlockadingFleet(_targetPlanet, "opponent");
            string withdrawing = enemyWins ? _empire.InstanceID : _rebels.InstanceID;
            _game.SetFactionController(withdrawing, "player", PlayerControllerType.Human);

            List<GameResult> initial = LosePlanet();

            Assert.IsEmpty(initial.OfType<OfficerCaptureChangedResult>());
            Assert.AreSame(_targetPlanet, officer.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.AreEqual(OfficerRank.General, officer.CurrentRank);
            // Reactivating an unrelated officer here does not give them an evacuation order.
            Officer visitor = EntityFactory.CreateOfficer("visitor", _empire.InstanceID);
            _game.SetNodeEnabled(visitor, false);
            _game.AttachNode(visitor, _targetPlanet);
            _game.SetNodeEnabled(visitor, true);
            string saved = SerializationHelper.Serialize(_game);
            Assert.IsTrue(saved.Contains("PendingEvacuationPlanetInstanceID=\"target\""));
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(saved);
            restored.SetConfig(_game.Config);
            restored.Random = new FixedRNG();
            using GameSession session = TestGameData.CreateSession(restored);
            Planet planet = restored.GetSceneNodeByInstanceID<Planet>(_targetPlanet.InstanceID);
            Officer waiting = restored.GetSceneNodeByInstanceID<Officer>(officer.InstanceID);
            List<GameResult> results = new();
            using IDisposable observed = session.Results.Observe<GameResult>(results.AddRange);
            session.Tick.ReconcileLoadedState();
            Assert.IsTrue(session.GetService<SpaceCombatCommands>().HasPendingDecision);
            Assert.AreSame(planet, waiting.GetParent());
            Assert.IsNull(waiting.Movement);

            SpaceCombatCompletedResult combat = session.Tick.ResolveCombatRetreat(withdrawing);

            Assert.IsNotNull(combat);
            Assert.IsTrue(session.Tick.IsSettled);
            Assert.AreEqual(enemyWins, waiting.IsCaptured);
            Assert.AreEqual(OfficerRank.None, waiting.CurrentRank);
            Assert.AreEqual(1, results.OfType<OfficerCommandChangedResult>().Count());
            Officer other = restored.GetSceneNodeByInstanceID<Officer>(visitor.InstanceID);
            Assert.AreSame(planet, other.GetParent());
            Assert.IsFalse(other.IsCaptured);
            Assert.IsNull(other.Movement);
            if (!enemyWins)
                Assert.IsInstanceOf<CapitalShip>(waiting.GetParent());
            session.Tick.ReconcileLoadedState();
            Assert.AreEqual(1, results.OfType<OfficerCommandChangedResult>().Count());
            Assert.IsNull(waiting.PendingEvacuationPlanetInstanceID);
            StringAssert.DoesNotContain(
                "PendingEvacuationPlanetInstanceID",
                SerializationHelper.Serialize(waiting)
            );
        }

        [Test]
        public void HandleResults_OnlyFriendlyWorldIsBlockaded_InterceptsOnArrival()
        {
            PrepareOfficerEvacuation();
            Officer officer = StationOfficer("officer");
            AddBlockadingFleet(_empirePlanet, "arrival");

            List<GameResult> results = LosePlanet();

            Assert.IsEmpty(results.OfType<OfficerCaptureChangedResult>());
            Assert.AreSame(_empirePlanet, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);
            IReadOnlyList<GameResult> arrival = new MovementTickProcessor(
                _movementSystem
            ).ProcessTick(_game);

            Assert.AreSame(
                _empirePlanet,
                arrival.OfType<OfficerCaptureChangedResult>().Single().Context
            );
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void HandleResults_OpenWorldFartherThanFleet_PrefersOpenWorld()
        {
            PrepareOfficerEvacuation();
            AddNearbyCarrier("nearby", 20, 0, 0);
            Officer officer = StationOfficer("officer");

            LosePlanet();

            Assert.AreSame(_empirePlanet, officer.GetParent());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_NeutralPlanetWithoutEscape_ResolvesInjuryBeforeCustody(
            bool killed
        )
        {
            PrepareOfficerEvacuation();
            _game.ChangeOwnership(_empirePlanet, null);
            _game.Config.DuelResolution.MinimumInjuryChance = 100;
            _game.Config.Assassination.KillProbability = killed ? 100 : 0;
            Officer officer = StationOfficer("stranded");
            officer.CurrentRank = OfficerRank.General;

            List<GameResult> results = LosePlanet();

            Assert.AreEqual(OfficerRank.None, officer.CurrentRank);
            Assert.AreEqual(killed, officer.IsKilled);
            Assert.AreEqual(!killed, officer.IsCaptured);
            Assert.AreEqual(1, results.OfType<OfficerInjuryChangedResult>().Count());
            if (killed)
            {
                Assert.IsEmpty(results.OfType<OfficerCaptureChangedResult>());
                Assert.IsNull(officer.Movement);
                return;
            }
            Assert.AreEqual(_rebels.InstanceID, officer.CaptorInstanceID);
            Assert.IsInstanceOf<OffMapLocation>(officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.AreSame(
                officer,
                results.OfType<OfficerCaptureChangedResult>().Single().TargetOfficer
            );
        }

        [Test]
        public void Connect_DefensiveFireEliminatesFleet_ResumesOnlyOnCompletedBombardment()
        {
            PrepareOfficerEvacuation();
            Officer officer = StationOfficer("waiting");
            (_, Fleet friendly, CapitalShip ship) = AddNearbyCarrier("friendly", 10, 0, 0);
            _game.MoveNode(friendly, _targetPlanet);
            AddBlockadingFleet(_targetPlanet, "opponent");
            using GameSession session = TestGameData.CreateSession(_game);
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();
            session.Results.Publish(control.ClearPlanetOwnership(_targetPlanet));
            _game.DeleteNode(friendly);
            session.Results.Publish(
                new UnitDestroyedResult
                {
                    DestroyedObject = ship,
                    Location = _targetPlanet,
                    Reason = UnitDestructionReason.Combat,
                }
            );
            session.Results.Publish(new BombardmentCompletedResult { Planet = _empirePlanet });
            Assert.AreEqual(_targetPlanet.InstanceID, officer.PendingEvacuationPlanetInstanceID);

            session.Results.Publish(
                new BombardmentCompletedResult
                {
                    Planet = _targetPlanet,
                    DestroyedCapitalShips = { ship },
                }
            );

            Assert.IsNull(officer.PendingEvacuationPlanetInstanceID);
            Assert.IsTrue(officer.IsCaptured);
        }

        [Test]
        public void Connect_CapturedWhileAwaitingEvacuation_LosesCommandOnce()
        {
            PrepareOfficerEvacuation();
            Officer officer = StationOfficer("waiting");
            officer.CurrentRank = OfficerRank.General;
            (_, Fleet friendly, _) = AddNearbyCarrier("friendly", 10, 0, 0);
            _game.MoveNode(friendly, _targetPlanet);
            AddBlockadingFleet(_targetPlanet, "opponent");
            var captor = _game.GetSceneNodeByInstanceID<CapitalShip>("opponent-capital-ship");
            using GameSession session = TestGameData.CreateSession(_game);
            List<GameResult> results = new();
            using IDisposable observation = session.Results.Observe<GameResult>(results.AddRange);
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();
            session.Results.Publish(control.ClearPlanetOwnership(_targetPlanet));
            Assert.AreEqual(_targetPlanet.InstanceID, officer.PendingEvacuationPlanetInstanceID);

            Assert.IsTrue(
                session.GetService<CaptiveCommands>().TryCaptureOfficer(officer, _rebels, captor)
            );

            Assert.IsNull(officer.PendingEvacuationPlanetInstanceID);
            Assert.AreEqual(OfficerRank.None, officer.CurrentRank);
            Assert.AreSame(captor, officer.GetParent());
            var resignation = results.OfType<OfficerCommandChangedResult>().Single();
            Assert.AreSame(officer, resignation.Officer);
            Assert.AreSame(_targetPlanet, resignation.Context);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Connect_LastShipScrappedDuringDecision_ResumesWhenNoBattleRemains(bool reload)
        {
            PrepareOfficerEvacuation();
            Officer officer = StationOfficer("waiting");
            officer.CurrentRank = OfficerRank.General;
            (_, Fleet friendly, CapitalShip ship) = AddNearbyCarrier("friendly", 10, 0, 0);
            _game.MoveNode(friendly, _targetPlanet);
            AddBlockadingFleet(_targetPlanet, "opponent");
            _game.SetFactionController(_empire.InstanceID, "player", PlayerControllerType.Human);
            using GameSession session = TestGameData.CreateSession(_game);
            session.Tick.ReconcileLoadedState();
            Assert.IsTrue(session.GetService<SpaceCombatCommands>().HasPendingDecision);
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();
            session.Results.Publish(control.ClearPlanetOwnership(_targetPlanet));
            Assert.IsTrue(
                session
                    .GetService<MaintenanceCommands>()
                    .TryScrap(new[] { ship }, _empire.InstanceID)
            );
            Assert.AreEqual(_targetPlanet.InstanceID, officer.PendingEvacuationPlanetInstanceID);
            Assert.IsFalse(officer.IsMovable());
            Assert.IsFalse(
                session
                    .GetService<MovementQueries>()
                    .TryGetSelectionTransitTicks(
                        new[] { officer },
                        _empirePlanet,
                        _empire.InstanceID,
                        out _
                    )
            );
            Assert.IsFalse(
                session
                    .GetService<MovementCommands>()
                    .TryRequestMove(new[] { officer }, _empirePlanet, _empire.InstanceID)
            );

            if (reload)
            {
                GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                    SerializationHelper.Serialize(_game)
                );
                restored.SetConfig(_game.Config);
                restored.Random = new FixedRNG();
                using GameSession resumed = TestGameData.CreateSession(restored);
                resumed.Tick.ReconcileLoadedState();
                officer = restored.GetSceneNodeByInstanceID<Officer>(officer.InstanceID);
            }
            else
                Assert.IsNull(session.Tick.ResolveCombat(autoResolve: true));

            Assert.IsNull(officer.PendingEvacuationPlanetInstanceID);
            Assert.AreEqual(OfficerRank.None, officer.CurrentRank);
            Assert.IsTrue(officer.IsCaptured);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Connect_OrbitsSettleTogether_AssignsRollsInSettlementOrderAcrossReload(
            bool reload
        )
        {
            PrepareOfficerEvacuation(detection: 50);
            _game.Random = new SequenceRNG(doubleValues: new[] { 0.99, 0.01 });
            Planet second = AddEmpirePlanet("second", 300);
            foreach (Planet planet in new[] { _targetPlanet, second })
            {
                Officer officer = EntityFactory.CreateOfficer(
                    planet.InstanceID + "-officer",
                    _empire.InstanceID
                );
                _game.AttachNode(officer, planet);
                (_, Fleet fleet, _) = AddNearbyCarrier(planet.InstanceID, 10, 0, 0);
                _game.MoveNode(fleet, planet);
                AddBlockadingFleet(planet, planet.InstanceID + "-patrol");
            }
            using GameSession live = TestGameData.CreateSession(_game);
            PlanetaryControlCommands control = live.GetService<PlanetaryControlCommands>();
            live.Results.Publish(control.ClearPlanetOwnership(second));
            live.Results.Publish(control.ClearPlanetOwnership(_targetPlanet));
            GameRoot game = reload
                ? SerializationHelper.Deserialize<GameRoot>(SerializationHelper.Serialize(_game))
                : _game;
            if (reload)
            {
                game.SetConfig(_game.Config);
                game.Random = new SequenceRNG(doubleValues: new[] { 0.99, 0.01 });
            }
            using GameSession restored = reload ? TestGameData.CreateSession(game) : null;
            GameSession session = restored ?? live;
            CapitalShip[] ships = new[] { _targetPlanet, second }
                .Select(planet =>
                    game.GetSceneNodeByInstanceID<CapitalShip>(planet.InstanceID + "-carrier")
                )
                .ToArray();

            Assert.IsTrue(
                session.GetService<MaintenanceCommands>().TryScrap(ships, _empire.InstanceID)
            );

            Officer firstOfficer = game.GetSceneNodeByInstanceID<Officer>(
                _targetPlanet.InstanceID + "-officer"
            );
            Officer secondOfficer = game.GetSceneNodeByInstanceID<Officer>(
                second.InstanceID + "-officer"
            );
            Assert.IsFalse(firstOfficer.IsCaptured);
            Assert.IsNotNull(firstOfficer.Movement);
            Assert.IsTrue(secondOfficer.IsCaptured);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Connect_LastFriendlyFleetLost_RechecksAfterTransferOrCompletedBattle(
            bool capturedFleet
        )
        {
            PrepareOfficerEvacuation();
            Officer officer = StationOfficer("waiting");
            (_, Fleet friendly, CapitalShip ship) = AddNearbyCarrier("friendly", 10, 0, 0);
            _game.MoveNode(friendly, _targetPlanet);
            AddBlockadingFleet(_targetPlanet, "opponent");
            using GameSession session = TestGameData.CreateSession(_game);
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();
            session.Results.Publish(control.ClearPlanetOwnership(_targetPlanet));
            Assert.AreSame(_targetPlanet, officer.GetParent());

            if (capturedFleet)
            {
                session.Results.Publish(
                    control.ChangeOwnership(
                        _rebels,
                        Array.Empty<Planet>(),
                        new ISceneNode[] { friendly, ship }
                    )
                );
            }
            else
            {
                _game.DeleteNode(friendly);
                session.Results.Publish(
                    new UnitDestroyedResult
                    {
                        DestroyedObject = friendly,
                        Location = _targetPlanet,
                        Reason = UnitDestructionReason.Combat,
                    }
                );
                // Ship survivors can start their own journey before combat has settled.
                Officer survivor = EntityFactory.CreateOfficer("survivor", _empire.InstanceID);
                _game.AttachNode(survivor, _empirePlanet);
                session.Results.Publish(
                    new GameObjectEnrouteResult
                    {
                        GameObject = survivor,
                        PreviousPlanet = _targetPlanet,
                    }
                );
                Assert.IsFalse(officer.IsCaptured);
                Assert.IsNull(officer.Movement);
                session.Results.Publish(new SpaceCombatCompletedResult { Planet = _targetPlanet });
            }
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsNull(officer.PendingEvacuationPlanetInstanceID);
            Assert.AreEqual(_rebels.InstanceID, officer.GetParent().OwnerInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Connect_FleetLeavesBeforeBattle_OnlyDisplacedOfficersDepart(bool recaptured)
        {
            PrepareOfficerEvacuation();
            Officer officer = StationOfficer("waiting");
            (_, Fleet friendly, _) = AddNearbyCarrier("friendly", 10, 0, 0);
            _game.MoveNode(friendly, _targetPlanet);
            AddBlockadingFleet(_targetPlanet, "opponent");
            using GameSession session = TestGameData.CreateSession(_game);
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();
            session.Results.Publish(control.ClearPlanetOwnership(_targetPlanet));
            Assert.AreSame(_targetPlanet, officer.GetParent());
            if (recaptured)
                session.Results.Publish(control.TransferPlanet(_targetPlanet, _empire));
            _game.MoveNode(friendly, _empirePlanet);

            List<GameResult> results = session.Results.Publish(
                new GameObjectEnrouteResult
                {
                    GameObject = friendly,
                    PreviousPlanet = _targetPlanet,
                }
            );

            Assert.AreEqual(!recaptured, officer.IsCaptured);
            Assert.AreEqual(
                recaptured ? 0 : 1,
                results.OfType<OfficerCaptureChangedResult>().Count()
            );
            Assert.IsNull(officer.Movement);
            if (recaptured)
                Assert.AreSame(_targetPlanet, officer.GetParent());
        }

        [Test]
        public void LastGarrisonRemoved_OfficerAlreadyInTransit_IsNotInterceptedAtDestination()
        {
            (Regiment garrison, List<IMovable> inboundUnits) = BuildOuterRimGarrisonRemovalScene(
                unitsPerType: 1
            );
            Officer officer = inboundUnits.OfType<Officer>().Single();
            AddBlockadingFleet(_targetPlanet, "blockading");
            _game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            _game.Config.ProbabilityTables.Mission.Evasion = new Dictionary<int, int>
            {
                { -1000, 0 },
            };

            RemoveGarrisonAndReconcile(garrison);

            Assert.IsFalse(officer.IsCaptured);
            Assert.AreSame(_empirePlanet, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
        }

        [Test]
        public void HandleResults_OwnershipChangeStartsBlockade_ReportsBlockadeStart()
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            Fleet fleet = EntityFactory.CreateFleet("former-owner-fleet", _empire.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "former-owner-ship",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(fleet, _targetPlanet);
            _game.AttachNode(ship, fleet);
            PlanetaryControlObserver observer = new PlanetaryControlObserver(
                _game,
                _commands,
                _movementSystem,
                new PlanetaryControlQueries(_game)
            );

            PlanetOwnershipChangedResult change = _commands.TransferPlanet(_targetPlanet, _rebels);
            List<GameResult> reactions = observer.HandleResults(new[] { change });

            BlockadeChangedResult blockade = reactions.OfType<BlockadeChangedResult>().Single();
            Assert.AreSame(_targetPlanet, blockade.Planet);
            Assert.AreSame(fleet, blockade.BlockadingFleet);
            Assert.IsTrue(blockade.Blockaded);
        }

        [Test]
        public void HandleResults_LastStationedRegiment_PreservesMissionForLifecycleValidation()
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _empire.InstanceID, 40 },
                { _rebels.InstanceID, 60 },
            };
            _targetPlanet.AddVisitor(_empire.InstanceID);

            Officer officer = EntityFactory.CreateOfficer("diplomat", _empire.InstanceID);
            Mission diplomacyMission = MissionTestFactory.TryCreate(
                DiplomacyMission.MissionTypeID,
                _game,
                _empire.InstanceID,
                _targetPlanet,
                new List<IMissionParticipant> { officer },
                new List<IMissionParticipant>()
            );
            _game.AttachNode(diplomacyMission, _targetPlanet);
            _game.AttachNode(officer, diplomacyMission);

            Regiment regiment = EntityFactory.CreateRegiment("garrison", _empire.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);

            Fleet fleet = EntityFactory.CreateFleet("carrier-fleet", _empire.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 1,
            };
            _game.AttachNode(fleet, _targetPlanet);
            _game.AttachNode(ship, fleet);

            _movementSystem.RequestMove(regiment, ship);
            IReadOnlyList<GameResult> movementResults = new MovementTickProcessor(
                _movementSystem
            ).ProcessTick(_game);
            _observer.HandleResults(movementResults.OfType<PlanetGarrisonChangedResult>().ToList());

            Assert.AreEqual(_rebels.InstanceID, _targetPlanet.GetOwnerInstanceID());
            Assert.AreSame(_targetPlanet, diplomacyMission.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.AreSame(diplomacyMission, officer.GetParent());
        }

        [Test]
        public void HandleResults_CorePopularSupportShift_AppliesFullShiftAndReportsChange()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _empire.InstanceID, 50 },
                { _rebels.InstanceID, 50 },
            };
            List<GameResult> reactions = _observer.HandleResults(
                new[]
                {
                    new PopularSupportShiftResult
                    {
                        Planet = _targetPlanet,
                        Faction = _empire,
                        Shift = 6,
                        Tick = 14,
                    },
                }
            );

            Assert.AreEqual(56, _targetPlanet.GetPopularSupport(_empire.InstanceID));
            PlanetStatChangedResult change = reactions.OfType<PlanetStatChangedResult>().Single();
            Assert.AreEqual(PlanetChangeCategory.Loyalty, change.Category);
            Assert.AreEqual(50, change.OldValue);
            Assert.AreEqual(56, change.NewValue);
            Assert.AreEqual(14, change.Tick);
        }

        [Test]
        public void HandleResults_SupportCrossesThreshold_ReportsPopularSupportOwnershipChange()
        {
            _game.Config.SupportShift.OwnershipTransferThreshold = 60;
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _empire.InstanceID, 59 },
                { _rebels.InstanceID, 41 },
            };

            List<GameResult> reactions = _observer.HandleResults(
                new[]
                {
                    new PopularSupportShiftResult
                    {
                        Planet = _targetPlanet,
                        Faction = _empire,
                        Shift = 2,
                        Tick = 18,
                    },
                }
            );

            Assert.AreEqual(_empire.InstanceID, _targetPlanet.GetOwnerInstanceID());
            PlanetOwnershipChangedResult change = reactions
                .OfType<PlanetOwnershipChangedResult>()
                .Single();
            Assert.AreEqual(PlanetOwnershipChangeReason.PopularSupport, change.Reason);
            Assert.AreEqual(18, change.Tick);
        }

        [TestCase(1, 0)]
        [TestCase(0, 1)]
        public void HandleResults_ResourceCapacityDamage_AppliesCivilianBombardmentPenalty(
            int energyCapacityDamage,
            int rawResourceDamage
        )
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 50 },
                { _empire.InstanceID, 50 },
            };
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 20 },
                { _empire.InstanceID, 80 },
            };
            _game.Config.Combat.Bombardment.CivilianSupportPenalty = -20;
            _rebels.Settings.CivilianBombardmentOuterRimSupportPenalty = -2;
            Regiment regiment = EntityFactory.CreateRegiment("garrison", _empire.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);

            _observer.HandleResults(
                new[]
                {
                    new BombardmentCompletedResult
                    {
                        Planet = _targetPlanet,
                        AttackingFaction = _rebels,
                        EnergyCapacityDamage = energyCapacityDamage,
                        RawResourceDamage = rawResourceDamage,
                    },
                }
            );

            Assert.AreEqual(28, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(18, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
        }

        [Test]
        public void HandleResults_GarrisonRemoval_DoesNotShiftUncolonizedNeighbourSupport()
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.SetFullPopularSupport(_empire.InstanceID);
            _empirePlanet.IsColonized = false;
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _empire.InstanceID, 20 },
                { _rebels.InstanceID, 80 },
            };

            _observer.HandleResults(
                new[]
                {
                    new PlanetOwnershipChangedResult
                    {
                        Planet = _targetPlanet,
                        PreviousOwner = _rebels,
                        NewOwner = _empire,
                        Reason = PlanetOwnershipChangeReason.GarrisonRemoved,
                    },
                }
            );

            Assert.AreEqual(20, _empirePlanet.GetPopularSupport(_empire.InstanceID));
            Assert.AreEqual(_empire.InstanceID, _empirePlanet.OwnerInstanceID);
        }

        [Test]
        public void Connect_PopularSupportTransfer_ShiftsSectorSupport()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 59 },
                { _empire.InstanceID, 41 },
            };
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 20 },
                { _empire.InstanceID, 80 },
            };
            GameResultBus bus = new GameResultBus();
            _observer.Connect(bus);

            List<GameResult> results = bus.Publish(
                new PopularSupportShiftResult
                {
                    Planet = _targetPlanet,
                    Faction = _rebels,
                    Shift = 1,
                    Tick = 10,
                }
            );

            Assert.AreEqual(_rebels.InstanceID, _targetPlanet.OwnerInstanceID);
            Assert.AreEqual(61, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(21, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
            CollectionAssert.AreEqual(
                new[] { _targetPlanet },
                results.OfType<PlanetOwnershipChangedResult>().Select(result => result.Planet)
            );
        }

        [Test]
        public void Connect_PlanetFullySupportsDisplacedFaction_PreservesSupport()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 59 },
                { _empire.InstanceID, 41 },
            };
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 0 },
                { _empire.InstanceID, 100 },
            };
            GameResultBus bus = new GameResultBus();
            _observer.Connect(bus);

            bus.Publish(
                new PopularSupportShiftResult
                {
                    Planet = _targetPlanet,
                    Faction = _rebels,
                    Shift = 1,
                    Tick = 10,
                }
            );

            Assert.AreEqual(0, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(100, _empirePlanet.GetPopularSupport(_empire.InstanceID));
        }

        [Test]
        public void Connect_NeutralTransfers_CascadesSectorSupport()
        {
            PlanetSector sector = _targetPlanet.GetParentOfType<PlanetSector>();
            sector.SectorType = PlanetSectorType.OuterRim;
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 59 },
                { _empire.InstanceID, 41 },
            };
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 20 },
                { _empire.InstanceID, 80 },
            };
            Planet secondNeutral = new Planet
            {
                InstanceID = "second-neutral",
                DisplayName = "Second neutral",
                IsColonized = true,
                PopularSupport = new Dictionary<string, int>
                {
                    { _rebels.InstanceID, 59 },
                    { _empire.InstanceID, 41 },
                },
            };
            _game.AttachNode(secondNeutral, sector);
            GameResultBus bus = new GameResultBus();
            _observer.Connect(bus);

            List<GameResult> results = bus.Publish(
                new PopularSupportShiftResult
                {
                    Planet = _targetPlanet,
                    Faction = _rebels,
                    Shift = 1,
                    Tick = 10,
                }
            );

            Assert.AreEqual(_rebels.InstanceID, secondNeutral.OwnerInstanceID);
            Assert.AreEqual(62, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(61, secondNeutral.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(22, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
            CollectionAssert.AreEqual(
                new[] { _targetPlanet, secondNeutral },
                results.OfType<PlanetOwnershipChangedResult>().Select(result => result.Planet)
            );
        }

        [Test]
        public void Connect_OwnedTransfers_ShiftsOnceForDisplacedFaction()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 59 },
                { _empire.InstanceID, 41 },
            };
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 59 },
                { _empire.InstanceID, 41 },
            };
            GameResultBus bus = new GameResultBus();
            _observer.Connect(bus);

            List<GameResult> results = bus.Publish(
                new PopularSupportShiftResult
                {
                    Planet = _targetPlanet,
                    Faction = _rebels,
                    Shift = 1,
                    Tick = 10,
                }
            );

            Assert.AreEqual(_rebels.InstanceID, _targetPlanet.OwnerInstanceID);
            Assert.AreEqual(_rebels.InstanceID, _empirePlanet.OwnerInstanceID);
            Assert.AreEqual(62, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(61, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(2, results.OfType<PlanetOwnershipChangedResult>().Count());
        }

        [Test]
        public void Connect_SavedEarlierControlLoss_DoesNotRepeatSectorSupportShift()
        {
            _game.CurrentTick = 10;
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 59 },
                { _empire.InstanceID, 41 },
            };
            PlanetSector secondSector = new PlanetSector
            {
                InstanceID = "second-sector",
                SectorType = PlanetSectorType.OuterRim,
            };
            _game.AttachNode(secondSector, _game.Galaxy);
            Planet second = new Planet
            {
                InstanceID = "second-loss",
                OwnerInstanceID = _empire.InstanceID,
                IsColonized = true,
                PopularSupport = new Dictionary<string, int>
                {
                    { _rebels.InstanceID, 59 },
                    { _empire.InstanceID, 41 },
                },
            };
            Planet neighbor = new Planet
            {
                InstanceID = "second-neighbor",
                OwnerInstanceID = _empire.InstanceID,
                IsColonized = true,
                PopularSupport = new Dictionary<string, int>
                {
                    { _rebels.InstanceID, 20 },
                    { _empire.InstanceID, 80 },
                },
            };
            _game.AttachNode(second, secondSector);
            _game.AttachNode(neighbor, secondSector);
            GameResultBus firstBus = new GameResultBus();
            _observer.Connect(firstBus);
            firstBus.Publish(
                new PopularSupportShiftResult
                {
                    Planet = _targetPlanet,
                    Faction = _rebels,
                    Shift = 1,
                    Tick = 10,
                }
            );
            Assert.That(_targetPlanet.OwnerInstanceID, Is.EqualTo(_rebels.InstanceID));
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(_game)
            );
            restored.SetConfig(_game.Config);
            restored.RebuildSceneState();
            PlanetaryControlQueries queries = new PlanetaryControlQueries(restored);
            PlanetaryControlCommands commands = new PlanetaryControlCommands(
                restored,
                queries,
                new FogOfWarQueries(restored)
            );
            MovementCommands movement = new MovementCommands(
                restored,
                new FogOfWarCommands(restored),
                new FleetCommands(restored),
                new FogOfWarQueries(restored),
                new MovementQueries(restored)
            );
            PlanetaryControlObserver observer = new PlanetaryControlObserver(
                restored,
                commands,
                movement,
                queries
            );
            GameResultBus secondBus = new GameResultBus();
            observer.Connect(secondBus);

            secondBus.Publish(
                new PopularSupportShiftResult
                {
                    Planet = restored.GetSceneNodeByInstanceID<Planet>(second.InstanceID),
                    Faction = restored.GetFactionByOwnerInstanceID(_rebels.InstanceID),
                    Shift = 1,
                    Tick = 10,
                }
            );

            Assert.That(
                restored
                    .GetSceneNodeByInstanceID<Planet>(neighbor.InstanceID)
                    .GetPopularSupport(_rebels.InstanceID),
                Is.EqualTo(20)
            );
            observer.Dispose();
            _observer.Dispose();
        }

        [Test]
        public void Connect_GarrisonRemoved_ShiftsSectorByTen()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 60 },
                { _empire.InstanceID, 40 },
            };
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 0 },
                { _empire.InstanceID, 100 },
            };
            Regiment regiment = EntityFactory.CreateRegiment("garrison", _empire.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);
            _game.DetachNode(regiment);
            GameResultBus bus = new GameResultBus();
            _observer.Connect(bus);

            List<GameResult> results = bus.Publish(
                new PlanetGarrisonChangedResult { Planet = _targetPlanet, Tick = 10 }
            );

            Assert.AreEqual(_rebels.InstanceID, _targetPlanet.OwnerInstanceID);
            Assert.AreEqual(70, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(10, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
            PlanetOwnershipChangedResult change = results
                .OfType<PlanetOwnershipChangedResult>()
                .Single();
            Assert.AreEqual(PlanetOwnershipChangeReason.GarrisonRemoved, change.Reason);
        }

        [Test]
        public void Connect_GarrisonRemovedFromUprising_EmitsUprisingEndedForNewController()
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 60 },
                { _empire.InstanceID, 40 },
            };
            _targetPlanet.IsInUprising = true;
            Regiment regiment = EntityFactory.CreateRegiment("garrison", _empire.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);
            _game.DetachNode(regiment);
            GameResultBus bus = new GameResultBus();
            _commands.OwnershipChanging += _observer.ObserveOwnershipChange;
            _observer.Connect(bus);

            List<GameResult> results = bus.Publish(
                new PlanetGarrisonChangedResult { Planet = _targetPlanet, Tick = 10 }
            );

            PlanetUprisingEndedResult ended = results.OfType<PlanetUprisingEndedResult>().Single();
            Assert.AreSame(_targetPlanet, ended.Planet);
            Assert.AreSame(_rebels, ended.Faction);
            Assert.AreEqual(_game.CurrentTick, ended.Tick);
            Assert.IsFalse(_targetPlanet.IsInUprising);
        }

        [Test]
        public void Connect_CoreGarrisonRemoved_AppliesFullSectorShift()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.Core;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 60 },
                { _empire.InstanceID, 40 },
            };
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 0 },
                { _empire.InstanceID, 100 },
            };
            Regiment regiment = EntityFactory.CreateRegiment("garrison", _empire.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);
            _game.DetachNode(regiment);
            GameResultBus bus = new GameResultBus();
            _observer.Connect(bus);

            bus.Publish(new PlanetGarrisonChangedResult { Planet = _targetPlanet, Tick = 10 });

            Assert.AreEqual(70, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(10, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
        }

        [Test]
        public void Connect_GarrisonRemovalCreatesNeutrality_DrainsResultingTransfer()
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 50 },
                { _empire.InstanceID, 50 },
            };
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 20 },
                { _empire.InstanceID, 80 },
            };
            Regiment regiment = EntityFactory.CreateRegiment("garrison", _empire.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(regiment, _targetPlanet);
            _game.DetachNode(regiment);
            GameResultBus bus = new GameResultBus();
            _observer.Connect(bus);

            List<GameResult> results = bus.Publish(
                new PlanetGarrisonChangedResult { Planet = _targetPlanet, Tick = 10 }
            );

            Assert.AreEqual(_rebels.InstanceID, _targetPlanet.OwnerInstanceID);
            Assert.AreEqual(61, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(31, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
            CollectionAssert.AreEqual(
                new[]
                {
                    PlanetOwnershipChangeReason.GarrisonRemoved,
                    PlanetOwnershipChangeReason.PopularSupport,
                },
                results.OfType<PlanetOwnershipChangedResult>().Select(result => result.Reason)
            );
        }

        [Test]
        public void Connect_UnclassifiedOwnershipChange_DoesNotShiftSectorSupport()
        {
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 60 },
                { _empire.InstanceID, 40 },
            };
            _empirePlanet.PopularSupport = new Dictionary<string, int>
            {
                { _rebels.InstanceID, 20 },
                { _empire.InstanceID, 80 },
            };
            GameResultBus bus = new GameResultBus();
            _observer.Connect(bus);

            bus.Publish(
                new PlanetOwnershipChangedResult
                {
                    Planet = _targetPlanet,
                    PreviousOwner = _empire,
                    NewOwner = _rebels,
                    Reason = PlanetOwnershipChangeReason.None,
                }
            );

            Assert.AreEqual(60, _targetPlanet.GetPopularSupport(_rebels.InstanceID));
            Assert.AreEqual(20, _empirePlanet.GetPopularSupport(_rebels.InstanceID));
        }

        /// <summary>
        /// Sets departure odds without incidental injuries.
        /// </summary>
        /// <param name="detection">The chance of detection by each defender.</param>
        /// <param name="evasion">The chance of escaping after detection.</param>
        private void PrepareOfficerEvacuation(int detection = 100, int evasion = 0)
        {
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, detection } };
            _game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, evasion } };
            _game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 0;
            _game.Config.DuelResolution.MinimumInjuryChance = 0;
            _game.Config.Assassination.KillProbability = 0;
            _game.Random = new FixedRNG();
        }

        /// <summary>
        /// Forces a match with a known capture outcome for the traveling officer.
        /// </summary>
        /// <param name="captured">Whether the traveler fails to evade capture.</param>
        private void PrepareEvacuationDuel(bool captured)
        {
            PrepareOfficerEvacuation();
            _game.Config.Jedi.MissionParticipantEncounterMinimum = 1;
            _game.Config.Jedi.MissionDefenderEncounterMinimum = 60;
            _game.Config.Jedi.EncounterProbabilityOffset = -100;
            _game.Config.DuelResolution.CombatCaptureAvoidance = new()
            {
                { -1000, captured ? 0 : 100 },
            };
        }

        /// <summary>
        /// Crews a blockading ship with a defender able to initiate a duel.
        /// </summary>
        /// <param name="planet">The system to patrol.</param>
        /// <returns>The officer aboard the patrol ship.</returns>
        private Officer AddForcePatrol(Planet planet)
        {
            AddBlockadingFleet(planet, "defender");
            CapitalShip ship = planet.GetChildren<CapitalShip>(recursive: true).Single();
            Officer defender = EntityFactory.CreateOfficer("defender", _rebels.InstanceID);
            defender.ForceValue = 100;
            _game.AttachNode(defender, ship);
            return defender;
        }

        /// <summary>
        /// Runs a two-officer evacuation with a single duel at the selected checkpoint.
        /// </summary>
        /// <param name="arrival">Whether the patrol is at the destination.</param>
        /// <param name="action">Optional action triggered by the duel.</param>
        /// <param name="diversion">The chance for an eligible decoy to divert the patrol.</param>
        /// <returns>The leader and decoy after the encounter.</returns>
        private (Officer leader, Officer decoy) ResolveDecoyDuel(
            bool arrival,
            GameAction action = null,
            int diversion = 100
        )
        {
            _game.Config.ProbabilityTables.Mission.FleetDecoy = new() { { -1000, diversion } };
            Officer leader = StationOfficer("leader");
            leader.IsMain = true;
            Officer decoy = StationOfficer("decoy");
            decoy.ForceValue = 100;
            GameEvent duel = new()
            {
                InstanceID = "decoy-duel",
                Triggers = new() { new GameTrigger("DuelCompleted") },
                Actions = new()
                {
                    action
                        ?? new SetEventVariableAction
                        {
                            Key = "duels",
                            Operation = EventVariableOperation.Add,
                            Operand = 1,
                        },
                },
            };
            _game.GetEventPool().Add(duel);
            if (!arrival)
                AddForcePatrol(_targetPlanet);
            using GameSession session = TestGameData.CreateSession(_game);
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();
            session.Pipeline.ProcessResults(new[] { control.ClearPlanetOwnership(_targetPlanet) });
            if (arrival)
            {
                AddForcePatrol(_empirePlanet);
                foreach (Officer officer in new[] { leader, decoy })
                    TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);
                session.Pipeline.ProcessResults(
                    new MovementTickProcessor(session.GetService<MovementCommands>()).ProcessTick(
                        _game
                    )
                );
            }
            Assert.AreEqual(1, _game.EventRuntime.GetState(duel.InstanceID).ActivationCount);
            return (leader, decoy);
        }

        /// <summary>
        /// Stations a free officer on the planet about to change control.
        /// </summary>
        /// <param name="id">The officer's identifier.</param>
        /// <returns>The stationed officer.</returns>
        private Officer StationOfficer(string id)
        {
            Officer officer = EntityFactory.CreateOfficer(id, _empire.InstanceID);
            _game.AttachNode(officer, _targetPlanet);
            return officer;
        }

        /// <summary>
        /// Clears control through the session's immediate and published ownership reactions.
        /// </summary>
        /// <param name="arrivals">Officers to advance through a destination encounter, if any.</param>
        /// <returns>The settled results for the requested checkpoint.</returns>
        private List<GameResult> LosePlanet(params Officer[] arrivals)
        {
            using GameSession session = TestGameData.CreateSession(_game);
            PlanetaryControlCommands control = session.GetService<PlanetaryControlCommands>();
            List<GameResult> results = session.Pipeline.ProcessResults(
                new[] { control.ClearPlanetOwnership(_targetPlanet) }
            );
            if (arrivals.Length == 0)
                return results;

            foreach (Officer officer in arrivals)
                TestMovement.AdvanceTo(officer.Movement, officer.Movement.TransitTicks - 1);
            return session.Pipeline.ProcessResults(
                new MovementTickProcessor(session.GetService<MovementCommands>()).ProcessTick(_game)
            );
        }

        /// <summary>
        /// Builds a planet whose last garrison is holding control over a stationary fighter.
        /// </summary>
        /// <param name="becomesNeutral">Whether support leaves the planet neutral after garrison loss.</param>
        /// <param name="hyperdrive">The fighter's interplanetary travel capability.</param>
        /// <returns>The last garrison and the completed stationary fighter.</returns>
        private (Regiment garrison, Starfighter fighter) BuildStationedFighterScene(
            bool becomesNeutral,
            int hyperdrive
        )
        {
            (Regiment garrison, _) = BuildOuterRimGarrisonRemovalScene(0);
            _game.Config.SupportShift.OwnershipTransferThreshold = becomesNeutral ? 70 : 60;
            _targetPlanet.PopularSupport[_rebels.InstanceID] = becomesNeutral ? 50 : 60;
            _targetPlanet.PopularSupport[_empire.InstanceID] = becomesNeutral ? 50 : 40;
            Starfighter fighter = EntityFactory.CreateStarfighter("stationed", _empire.InstanceID);
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Hyperdrive = hyperdrive;
            _game.AttachNode(fighter, _targetPlanet);
            return (garrison, fighter);
        }

        /// <summary>
        /// Builds an outer-rim planet with one stationed regiment and equal groups of inbound
        /// starfighters, officers, and regiments owned by the planet's current faction.
        /// </summary>
        /// <param name="unitsPerType">The number of inbound units to create for each unit type.</param>
        /// <returns>The stationed garrison and all inbound units.</returns>
        private (Regiment garrison, List<IMovable> inboundUnits) BuildOuterRimGarrisonRemovalScene(
            int unitsPerType
        )
        {
            _targetPlanet.GetParentOfType<PlanetSector>().SectorType = PlanetSectorType.OuterRim;
            _game.ChangeOwnership(_targetPlanet, _empire.InstanceID);
            _targetPlanet.PopularSupport = new Dictionary<string, int>
            {
                { _empire.InstanceID, 40 },
                { _rebels.InstanceID, 60 },
            };
            _empirePlanet.PositionX = 100;

            Regiment garrison = EntityFactory.CreateRegiment("garrison", _empire.InstanceID);
            garrison.ManufacturingStatus = ManufacturingStatus.Complete;
            _game.AttachNode(garrison, _targetPlanet);

            List<IMovable> inboundUnits = new List<IMovable>();
            for (int index = 0; index < unitsPerType; index++)
            {
                Starfighter starfighter = EntityFactory.CreateStarfighter(
                    $"inbound-fighter-{index}",
                    _empire.InstanceID
                );
                starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
                starfighter.Hyperdrive = 1;
                Officer officer = EntityFactory.CreateOfficer(
                    $"inbound-officer-{index}",
                    _empire.InstanceID
                );
                Regiment regiment = EntityFactory.CreateRegiment(
                    $"inbound-regiment-{index}",
                    _empire.InstanceID
                );
                regiment.ManufacturingStatus = ManufacturingStatus.Complete;

                inboundUnits.Add(starfighter);
                inboundUnits.Add(officer);
                inboundUnits.Add(regiment);
            }

            foreach (IMovable unit in inboundUnits)
            {
                _game.AttachNode(unit, _empirePlanet);
                _movementSystem.RequestMove(unit, _targetPlanet);
                unit.Movement.SetPosition(new Point(30, 0));
            }

            return (garrison, inboundUnits);
        }

        /// <summary>
        /// Adds a stationary friendly carrier at a neutral nearby planet so the fleet, rather
        /// than its host planet, is the valid receiving destination.
        /// </summary>
        /// <param name="id">The identifier prefix for the new scene nodes.</param>
        /// <param name="positionX">The carrier planet's horizontal position.</param>
        /// <param name="starfighterCapacity">The carrier's starfighter capacity.</param>
        /// <param name="regimentCapacity">The carrier's regiment capacity.</param>
        /// <returns>The carrier location, fleet, and capital ship.</returns>
        private (Planet planet, Fleet fleet, CapitalShip carrier) AddNearbyCarrier(
            string id,
            int positionX,
            int starfighterCapacity,
            int regimentCapacity
        )
        {
            Planet planet = new Planet
            {
                InstanceID = $"{id}-carrier-location",
                DisplayName = $"{id} carrier location",
                IsColonized = true,
                PositionX = positionX,
                PositionY = 0,
            };
            Fleet fleet = EntityFactory.CreateFleet($"{id}-fleet", _empire.InstanceID);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = $"{id}-carrier",
                OwnerInstanceID = _empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Hyperdrive = 1,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                StarfighterCapacity = starfighterCapacity,
                RegimentCapacity = regimentCapacity,
            };

            _game.AttachNode(planet, _targetPlanet.GetParentOfType<PlanetSector>());
            _game.AttachNode(fleet, planet);
            _game.AttachNode(carrier, fleet);
            return (planet, fleet, carrier);
        }

        /// <summary>
        /// Adds a colonized Empire planet used as a relocation destination.
        /// </summary>
        /// <param name="id">The planet identifier prefix.</param>
        /// <param name="positionX">The planet's horizontal position.</param>
        /// <returns>The added Empire planet.</returns>
        private Planet AddEmpirePlanet(string id, int positionX)
        {
            Planet planet = new Planet
            {
                InstanceID = $"{id}-planet",
                DisplayName = $"{id} planet",
                OwnerInstanceID = _empire.InstanceID,
                IsColonized = true,
                PositionX = positionX,
                PositionY = 0,
            };
            _game.AttachNode(planet, _targetPlanet.GetParentOfType<PlanetSector>());
            return planet;
        }

        /// <summary>
        /// Adds a stationary Rebels fleet with an operational capital ship above a planet.
        /// </summary>
        /// <param name="planet">The planet to blockade.</param>
        /// <param name="id">The fleet identifier prefix.</param>
        private void AddBlockadingFleet(Planet planet, string id)
        {
            Fleet fleet = EntityFactory.CreateFleet($"{id}-fleet", _rebels.InstanceID);
            CapitalShip capitalShip = new CapitalShip
            {
                InstanceID = $"{id}-capital-ship",
                OwnerInstanceID = _rebels.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                Hyperdrive = 1,
            };
            _game.AttachNode(fleet, planet);
            _game.AttachNode(capitalShip, fleet);
        }

        /// <summary>
        /// Removes the planet's last stationed regiment and delivers the resulting garrison
        /// change to planetary control reconciliation.
        /// </summary>
        /// <param name="garrison">The last stationed regiment to remove.</param>
        /// <returns>The garrison and ownership reactions, including any unit losses.</returns>
        private List<GameResult> RemoveGarrisonAndReconcile(Regiment garrison)
        {
            _game.DeleteNode(garrison);
            List<GameResult> results = _observer.HandleResults(
                new[]
                {
                    new PlanetGarrisonChangedResult
                    {
                        Planet = _targetPlanet,
                        Tick = _game.CurrentTick,
                    },
                }
            );
            results.AddRange(
                _observer.HandleResults(results.OfType<PlanetOwnershipChangedResult>().ToList())
            );
            return results;
        }

        /// <summary>
        /// Places a mobile headquarters and sets both planets above their owners' control threshold.
        /// </summary>
        /// <returns>The headquarters stationed on the target planet.</returns>
        private Building AttachMobileHeadquarters()
        {
            _game.Config.SupportShift.OwnershipTransferThreshold = 60;
            _targetPlanet.EnergyCapacity = 1;
            _game.ChangeOwnership(_targetPlanet, _rebels.InstanceID);
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 80);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 20);
            _empirePlanet.SetPopularSupport(_rebels.InstanceID, 20);
            _empirePlanet.SetPopularSupport(_empire.InstanceID, 80);
            Building headquarters = new()
            {
                InstanceID = "mobile-hq",
                OwnerInstanceID = _rebels.InstanceID,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(headquarters, _targetPlanet);
            _targetPlanet.IsHeadquarters = true;
            _rebels.HeadquartersUnitInstanceID = headquarters.InstanceID;
            _rebels.HQInstanceID = _targetPlanet.InstanceID;
            _rebels.Settings.Headquarters.IsMobile = true;
            _rebels.Settings.Headquarters.LossPenalty = 10;
            return headquarters;
        }

        /// <summary>
        /// Configures the classic capital rules and a neighboring planet with equal support.
        /// </summary>
        private void ConfigureFixedCapital()
        {
            _game.Config.SupportShift.WeakSupportPenaltyDivisor = 2;
            _game.Config.SupportShift.OwnershipTransferThreshold = 60;
            _game.Config.SupportShift.ControlChangeSupportShift = 0;
            _empire.HQInstanceID = _empirePlanet.InstanceID;
            _empire.Settings.FixedCapitalSupportShift = 5;
            _empire.Settings.FixedCapitalOpposingSupportLimit = 90;
            _empire.Settings.SupportResistance = SupportChange.Decrease;
            _rebels.Settings.FixedCapitalSupportShift = 10;
            _rebels.Settings.FixedCapitalOpposingSupportLimit = 100;
            _targetPlanet.SetPopularSupport(_rebels.InstanceID, 50);
            _targetPlanet.SetPopularSupport(_empire.InstanceID, 50);
        }
    }
}
