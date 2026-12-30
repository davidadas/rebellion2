using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using UnityEngine;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Facility
{
    [TestFixture]
    public class FacilityWindowSessionTests
    {
        private GameObject _windowObject;
        private Planet _planet;
        private GalaxyMapPlanet _mapPlanet;
        private FacilityWindowSession _session;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _windowObject = new GameObject(
                "FacilityWindow",
                typeof(RectTransform),
                typeof(UIWindow)
            );
            UIWindow window = _windowObject.GetComponent<UIWindow>();
            window.Configure(1, 10, 20, 100, 100, false, true, false);
            _planet = new Planet
            {
                InstanceID = "planet",
                DisplayName = "Corellia",
                NumRawResourceNodes = 4,
            };
            _mapPlanet = new GalaxyMapPlanet(new GalaxyPlanetSector(), _planet, string.Empty);
            _session = new FacilityWindowSession(window, _mapPlanet);
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_windowObject);
        }

        [Test]
        public void RefreshManufacturingQueue_QueueHeadChanges_UsesNextQueuedItem()
        {
            _planet.OwnerInstanceID = "player";
            Building finished = CreateBuilding("finished", "Finished", BuildingType.Mine);
            Building next = CreateBuilding("next", "Next", BuildingType.Mine);
            _planet.ManufacturingQueue[ManufacturingType.Building] = new List<IManufacturable>
            {
                finished,
                next,
            };
            Planet producer = new Planet
            {
                InstanceID = _planet.InstanceID,
                OwnerInstanceID = "player",
            };
            producer.ManufacturingQueue[ManufacturingType.Building] = new List<IManufacturable>
            {
                next,
            };

            _session.RefreshManufacturingQueue(producer);

            CollectionAssert.AreEqual(
                new IManufacturable[] { next },
                _planet.ManufacturingQueue[ManufacturingType.Building]
            );
        }

        [Test]
        public void RefreshManufacturingQueue_ProducerQueueCleared_RemovesStaleQueue()
        {
            _planet.OwnerInstanceID = "player";
            _planet.ManufacturingQueue[ManufacturingType.Building] = new List<IManufacturable>
            {
                CreateBuilding("finished", "Finished", BuildingType.Mine),
            };
            Planet producer = new Planet
            {
                InstanceID = _planet.InstanceID,
                OwnerInstanceID = "player",
            };

            _session.RefreshManufacturingQueue(producer);

            Assert.IsEmpty(_planet.ManufacturingQueue);
        }

        [Test]
        public void RefreshManufacturingQueue_MatchingProducer_DoesNotShareQueueCollections()
        {
            _planet.OwnerInstanceID = "player";
            Planet producer = new Planet
            {
                InstanceID = _planet.InstanceID,
                OwnerInstanceID = "player",
            };
            List<IManufacturable> queue = new()
            {
                CreateBuilding("next", "Next", BuildingType.Mine),
            };
            producer.ManufacturingQueue[ManufacturingType.Building] = queue;

            _session.RefreshManufacturingQueue(producer);
            _planet.ManufacturingQueue[ManufacturingType.Building].Clear();

            Assert.AreEqual(1, queue.Count);
        }

        [TestCase("other", "player")]
        [TestCase("planet", "enemy")]
        public void RefreshManufacturingQueue_DifferentPlanetOrOwner_LeavesProjectionUnchanged(
            string producerId,
            string ownerId
        )
        {
            _planet.OwnerInstanceID = "player";
            var original = _planet.ManufacturingQueue;
            Planet producer = new Planet { InstanceID = producerId, OwnerInstanceID = ownerId };

            _session.RefreshManufacturingQueue(producer);

            Assert.AreSame(original, _planet.ManufacturingQueue);
        }

        [Test]
        public void RefreshManufacturingQueue_SelectedManufacturingLane_PreservesSelection()
        {
            _planet.OwnerInstanceID = "player";
            _session.SelectManufacturingCard(0);
            Planet producer = new Planet
            {
                InstanceID = _planet.InstanceID,
                OwnerInstanceID = "player",
            };

            _session.RefreshManufacturingQueue(producer);

            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedCards);
        }

        [Test]
        public void RefreshManufacturingQueue_ProjectionIsLiveProducer_DoesNotReplaceQueue()
        {
            var original = _planet.ManufacturingQueue;

            _session.RefreshManufacturingQueue(_planet);

            Assert.AreSame(original, _planet.ManufacturingQueue);
        }

        [Test]
        public void Constructor_NullWindow_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new FacilityWindowSession(null, _mapPlanet));
        }

        [Test]
        public void Constructor_PlanetProjectionWithoutPlanet_ThrowsArgumentException()
        {
            GalaxyMapPlanet projection = new GalaxyMapPlanet(
                new GalaxyPlanetSector(),
                null,
                string.Empty
            );

            Assert.Throws<ArgumentException>(() =>
                new FacilityWindowSession(_windowObject.GetComponent<UIWindow>(), projection)
            );
        }

        [Test]
        public void Reconcile_MixedFacilities_OrdersInventoryAndCalculatesDisplayCounts()
        {
            _planet.AddTestChild(CreateBuilding("z-shipyard", "Zeta", BuildingType.Shipyard));
            _planet.AddTestChild(CreateBuilding("a-shipyard", "Alpha", BuildingType.Shipyard));
            _planet.AddTestChild(
                CreateBuilding("training", "Training", BuildingType.TrainingFacility)
            );
            _planet.AddTestChild(CreateBuilding("mine", "Mine", BuildingType.Mine));

            _session.Reconcile();

            CollectionAssert.AreEqual(
                new[] { "Alpha", "Zeta" },
                _session.GetItems(FacilityWindowTab.Shipyards).Select(item => item.DisplayName)
            );
            Assert.AreEqual(1, _session.GetDisplayCount(FacilityWindowTab.Manufacturing));
            Assert.AreEqual(2, _session.GetDisplayCount(FacilityWindowTab.Shipyards));
            Assert.AreEqual(1, _session.GetDisplayCount(FacilityWindowTab.Training));
            Assert.AreEqual(0, _session.GetDisplayCount(FacilityWindowTab.Construction));
            Assert.AreEqual(4, _session.GetDisplayCount(FacilityWindowTab.Mines));
        }

        [Test]
        public void Reconcile_RemovedContextBuilding_ClearsSelectionAndContext()
        {
            Building building = CreateBuilding("shipyard", "Shipyard", BuildingType.Shipyard);
            _planet.AddTestChild(building);
            _session.Reconcile();
            _session.SetActiveTab(FacilityWindowTab.Shipyards);
            _session.SelectBuildingForContext(0);

            _planet.RemoveChildren<Building>(_ => true);
            _session.Reconcile();

            Assert.IsEmpty(_session.SelectedBuildingIds);
            Assert.IsNull(_session.GetContextBuilding());
            Assert.IsNull(_session.GetStatusBuilding());
        }

        [Test]
        public void SelectManufacturingCard_ValidCard_SelectsSemanticLane()
        {
            _session.SelectManufacturingCard(0);

            Assert.AreEqual(FacilityWindowTab.Shipyards, _session.GetSelectedManufacturingTab());
            Assert.AreEqual(FacilityWindowTab.Shipyards, _session.GetContextManufacturingTab());
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedCards);
        }

        [Test]
        public void SelectManufacturingCard_InvalidCard_DoesNotChangeSelection()
        {
            _session.SelectManufacturingCard(0);

            _session.SelectManufacturingCard(-1);

            Assert.AreEqual(FacilityWindowTab.Shipyards, _session.GetSelectedManufacturingTab());
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedCards);
        }

        [Test]
        public void SelectManufacturingCardForContext_DifferentLane_ReplacesSelection()
        {
            _session.SelectManufacturingCard(0);

            _session.SelectManufacturingCardForContext(FacilityWindowTab.Training);

            Assert.AreEqual(FacilityWindowTab.Training, _session.ContextManufacturingTab);
            Assert.AreEqual(FacilityWindowTab.Training, _session.GetContextManufacturingTab());
            CollectionAssert.AreEqual(new[] { 1 }, _session.SelectedCards);
        }

        [Test]
        public void SetActiveTab_DifferentTab_ClearsManufacturingSelectionAndContext()
        {
            _session.SelectManufacturingCardForContext(FacilityWindowTab.Shipyards);

            _session.SetActiveTab(FacilityWindowTab.Shipyards);

            Assert.AreEqual(FacilityWindowTab.Shipyards, _session.ActiveTab);
            Assert.IsEmpty(_session.SelectedCards);
            Assert.IsNull(_session.ContextManufacturingTab);
            Assert.IsNull(_session.GetSelectedManufacturingTab());
            Assert.IsNull(_session.GetContextManufacturingTab());
        }

        [Test]
        public void SelectBuilding_ValidIndex_SelectsBuildingByIdentity()
        {
            Building alpha = CreateBuilding("alpha", "Alpha", BuildingType.Shipyard);
            Building zeta = CreateBuilding("zeta", "Zeta", BuildingType.Shipyard);
            _planet.AddTestChild(zeta);
            _planet.AddTestChild(alpha);
            _session.Reconcile();
            _session.SetActiveTab(FacilityWindowTab.Shipyards);

            _session.SelectBuilding(0);

            CollectionAssert.AreEqual(new[] { "alpha" }, _session.SelectedBuildingIds);
            CollectionAssert.AreEqual(new[] { alpha }, _session.GetSelectedBuildings());
            Assert.AreSame(alpha, _session.GetStatusBuilding());
            Assert.AreSame(alpha, _session.GetInventoryBuilding(0));
        }

        [Test]
        public void SelectBuilding_InvalidIndex_PreservesSelection()
        {
            Building building = CreateBuilding("shipyard", "Shipyard", BuildingType.Shipyard);
            _planet.AddTestChild(building);
            _session.Reconcile();
            _session.SetActiveTab(FacilityWindowTab.Shipyards);
            _session.SelectBuilding(0);

            _session.SelectBuilding(2);

            CollectionAssert.AreEqual(new[] { "shipyard" }, _session.SelectedBuildingIds);
            CollectionAssert.AreEqual(new[] { building }, _session.GetSelectedBuildings());
        }

        [TestCase(BuildingType.Shipyard, FacilityWindowTab.Shipyards)]
        [TestCase(BuildingType.TrainingFacility, FacilityWindowTab.Training)]
        [TestCase(BuildingType.ConstructionFacility, FacilityWindowTab.Construction)]
        [TestCase(BuildingType.Refinery, FacilityWindowTab.Refineries)]
        [TestCase(BuildingType.Mine, FacilityWindowTab.Mines)]
        public void CanDragSelectedBuildings_UnderConstructionFacility_ReturnsTrue(
            BuildingType buildingType,
            FacilityWindowTab tab
        )
        {
            Building building = CreateBuilding("building", "Building", buildingType);
            _planet.AddTestChild(building);
            _session.Reconcile();
            _session.SetActiveTab(tab);

            _session.SelectBuildingForDrag(0);

            CollectionAssert.AreEqual(new[] { 0 }, _session.GetSelectedBuildingIndexes());
            Assert.IsTrue(_session.CanDragSelectedBuildings());
        }

        [Test]
        public void CanDragSelectedBuildings_CompletedFacility_ReturnsFalse()
        {
            Building building = CreateBuilding("building", "Building", BuildingType.Shipyard);
            building.ManufacturingStatus = ManufacturingStatus.Complete;
            _planet.AddTestChild(building);
            _session.Reconcile();
            _session.SetActiveTab(FacilityWindowTab.Shipyards);

            _session.SelectBuildingForDrag(0);

            Assert.IsFalse(_session.CanDragSelectedBuildings());
        }

        [Test]
        public void SelectBuilding_KnownBuilding_NavigatesToInventoryTab()
        {
            Building refinery = CreateBuilding("refinery", "Refinery", BuildingType.Refinery);
            _planet.AddTestChild(refinery);
            _session.Reconcile();

            bool selected = _session.SelectBuilding(FacilityWindowTab.Refineries, refinery);

            Assert.IsTrue(selected);
            Assert.AreEqual(FacilityWindowTab.Refineries, _session.ActiveTab);
            CollectionAssert.AreEqual(new[] { "refinery" }, _session.SelectedBuildingIds);
            CollectionAssert.AreEqual(new[] { refinery }, _session.GetSelectedBuildings());
        }

        [Test]
        public void SelectBuilding_BuildingOutsideTab_ReturnsFalse()
        {
            Building refinery = CreateBuilding("refinery", "Refinery", BuildingType.Refinery);
            _planet.AddTestChild(refinery);
            _session.Reconcile();

            bool selected = _session.SelectBuilding(FacilityWindowTab.Shipyards, refinery);

            Assert.IsFalse(selected);
            Assert.AreEqual(FacilityWindowTab.Manufacturing, _session.ActiveTab);
            Assert.IsEmpty(_session.SelectedBuildingIds);
        }

        [Test]
        public void SelectBuildingForContext_UnselectedBuilding_ReplacesSelection()
        {
            Building alpha = CreateBuilding("alpha", "Alpha", BuildingType.Shipyard);
            Building beta = CreateBuilding("beta", "Beta", BuildingType.Shipyard);
            _planet.AddTestChild(alpha);
            _planet.AddTestChild(beta);
            _session.Reconcile();
            _session.SetActiveTab(FacilityWindowTab.Shipyards);
            _session.SelectBuilding(0);

            _session.SelectBuildingForContext(1);

            CollectionAssert.AreEqual(new[] { "beta" }, _session.SelectedBuildingIds);
            Assert.AreSame(beta, _session.GetContextBuilding());
            Assert.AreSame(beta, _session.GetStatusBuilding());
        }

        [Test]
        public void RebindPlanet_ReplacementBuildingWithSameID_PreservesSelection()
        {
            Building original = CreateBuilding("shipyard", "Original", BuildingType.Shipyard);
            _planet.AddTestChild(original);
            _session.Reconcile();
            _session.SelectBuilding(FacilityWindowTab.Shipyards, original);
            Building replacement = CreateBuilding(
                original.InstanceID,
                "Replacement",
                BuildingType.Shipyard
            );
            Planet refreshedPlanet = new Planet { InstanceID = _planet.InstanceID };
            refreshedPlanet.AddTestChild(replacement);
            GalaxyMapPlanet refreshedProjection = new GalaxyMapPlanet(
                new GalaxyPlanetSector(),
                refreshedPlanet,
                string.Empty
            );

            _session.RebindPlanet(refreshedProjection);

            Assert.AreSame(refreshedProjection, _session.Planet);
            CollectionAssert.AreEqual(new[] { original.InstanceID }, _session.SelectedBuildingIds);
            CollectionAssert.AreEqual(new[] { replacement }, _session.GetSelectedBuildings());
        }

        [Test]
        public void RebindPlanet_ForeignOwner_DiscardsCachedDestination()
        {
            _planet.OwnerInstanceID = "original";
            _session.SetDestination(ManufacturingType.Ship, "remote", "fleet");
            Planet captured = new() { InstanceID = _planet.InstanceID, OwnerInstanceID = "new" };
            _session.RebindPlanet(
                new GalaxyMapPlanet(_mapPlanet.PlanetSector, captured, string.Empty)
            );

            _session.GetDestination(ManufacturingType.Ship, out string planetId, out string itemId);
            Assert.AreEqual(captured.InstanceID, planetId);
            Assert.IsNull(itemId);
        }

        [Test]
        public void GetDestination_WithoutOverride_ReturnsRepresentedPlanet()
        {
            _session.GetDestination(ManufacturingType.Ship, out string planetId, out string itemId);

            Assert.AreEqual(_planet.InstanceID, planetId);
            Assert.IsNull(itemId);
        }

        [Test]
        public void SetDestination_ValidPair_ReturnsStoredDestination()
        {
            _session.SetDestination(ManufacturingType.Troop, "destination-planet", "fleet");

            _session.GetDestination(
                ManufacturingType.Troop,
                out string planetId,
                out string itemId
            );

            Assert.AreEqual("destination-planet", planetId);
            Assert.AreEqual("fleet", itemId);
        }

        [Test]
        public void SetDestination_EmptyPlanetID_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                _session.SetDestination(ManufacturingType.Building, string.Empty, null)
            );
        }

        [Test]
        public void ClearContext_SelectedBuilding_PreservesSelection()
        {
            Building building = CreateBuilding("shipyard", "Shipyard", BuildingType.Shipyard);
            _planet.AddTestChild(building);
            _session.Reconcile();
            _session.SetActiveTab(FacilityWindowTab.Shipyards);
            _session.SelectBuildingForContext(0);

            _session.ClearContext();

            CollectionAssert.AreEqual(new[] { "shipyard" }, _session.SelectedBuildingIds);
            CollectionAssert.AreEqual(new[] { building }, _session.GetSelectedBuildings());
            Assert.IsNull(_session.GetContextBuilding());
        }

        [Test]
        public void ClearSelection_SelectedBuilding_ClearsSelectionAndContext()
        {
            Building building = CreateBuilding("shipyard", "Shipyard", BuildingType.Shipyard);
            _planet.AddTestChild(building);
            _session.Reconcile();
            _session.SetActiveTab(FacilityWindowTab.Shipyards);
            _session.SelectBuildingForContext(0);

            _session.ClearSelection();

            Assert.IsEmpty(_session.SelectedBuildingIds);
            Assert.IsEmpty(_session.SelectedCards);
            Assert.IsNull(_session.GetContextBuilding());
            Assert.IsNull(_session.GetStatusBuilding());
        }

        /// <summary>
        /// Creates building.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="displayName">The display name.</param>
        /// <param name="buildingType">The building type.</param>
        /// <returns>The created building.</returns>
        private static Building CreateBuilding(
            string instanceId,
            string displayName,
            BuildingType buildingType
        )
        {
            return new Building
            {
                InstanceID = instanceId,
                DisplayName = displayName,
                BuildingType = buildingType,
            };
        }
    }
}
