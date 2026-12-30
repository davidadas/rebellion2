using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Fleet
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class FleetWindowProjectorTests
    {
        private const string _ownerId = "FNALL1";

        private CapitalShip _capitalShip;
        private GameFleet _fleet;
        private Officer _officer;
        private Planet _planet;
        private FleetWindowProjector _projector;
        private Regiment _regiment;
        private GameFleet _secondFleet;
        private FleetWindowSession _session;
        private SpecialForces _specialForces;
        private Starfighter _starfighter;
        private UIContext _uiContext;
        private UIWindow _window;
        private GameObject _windowObject;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = _ownerId, DisplayName = "Alliance" });
            game.Summary.PlayerFactionID = _ownerId;
            _uiContext = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _planet = new Planet
            {
                InstanceID = "planet",
                DisplayName = "Corellia",
                OwnerInstanceID = _ownerId,
            };
            _fleet = CreateCompositeFleet();
            CapitalShip secondShip = CreateCapitalShip("second-ship", "Second Ship", false);
            _secondFleet = new GameFleet(
                _ownerId,
                "Second Fleet",
                new List<CapitalShip> { secondShip }
            )
            {
                InstanceID = "second-fleet",
                Movement = TestMovement.Create(),
            };
            _planet.AddChild(_fleet);
            _planet.AddChild(_secondFleet);
            AttachFleetGraph(_planet, _fleet);
            AttachFleetGraph(_planet, _secondFleet);
            _windowObject = new GameObject("FleetWindow", typeof(RectTransform), typeof(UIWindow));
            _window = _windowObject.GetComponent<UIWindow>();
            _window.Configure(1, 18, 29, 410, 300, false, true, true);
            _session = new FleetWindowSession(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), _planet, string.Empty),
                _window
            );
            _projector = new FleetWindowProjector(() => _uiContext);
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
        public void Constructor_NullContextProvider_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new FleetWindowProjector(null));
        }

        [Test]
        public void Build_NullSession_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _projector.Build(null, _window, true));
        }

        [Test]
        public void Build_NullWindow_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _projector.Build(_session, null, true));
        }

        [Test]
        public void Build_UnavailableContext_ThrowsInvalidOperationException()
        {
            FleetWindowProjector projector = new FleetWindowProjector(() => null);

            Assert.Throws<InvalidOperationException>(() =>
                projector.Build(_session, _window, true)
            );
        }

        [Test]
        public void Build_DisabledAndRepairedHyperdrive_UpdatesFleetRowShipRowAndDetailCard()
        {
            _capitalShip.Hyperdrive = 80;
            _capitalShip.Hyperdrives.Single().CurrentHealth = 0;
            Assert.IsTrue(_session.ToggleFleetExpanded(0));

            FleetWindowRenderData stranded = _projector.Build(_session, _window, true);
            Texture badge = stranded.FleetRows[0].DisabledHyperdriveBadgeTexture;
            Assert.IsNotNull(badge);
            Assert.AreSame(badge, stranded.FleetRows[1].DisabledHyperdriveBadgeTexture);
            Assert.AreSame(badge, stranded.DetailItems.Single().DisabledHyperdriveBadgeTexture);

            _capitalShip.Hyperdrives.Single().CurrentHealth = null;
            FleetWindowRenderData repaired = _projector.Build(_session, _window, true);
            Assert.IsNull(repaired.FleetRows[0].DisabledHyperdriveBadgeTexture);
            Assert.IsNull(repaired.FleetRows[1].DisabledHyperdriveBadgeTexture);
            Assert.IsNull(repaired.DetailItems.Single().DisabledHyperdriveBadgeTexture);
        }

        [Test]
        public void Build_FullHullWithDisabledDrive_ShowsDamageUntilDriveRepair()
        {
            _capitalShip.CurrentHullStrength = _capitalShip.MaxHullStrength;
            _capitalShip.Hyperdrive = 80;
            _capitalShip.Hyperdrives.Single().CurrentHealth = 0;
            Assert.IsTrue(_session.ToggleFleetExpanded(0));

            FleetWindowRenderData damaged = _projector.Build(_session, _window, true);

            Assert.IsNotNull(damaged.BannerDamagedOverlayTexture);
            Assert.IsNotNull(damaged.FleetRows[0].DamagedOverlayTexture);
            Assert.IsNotNull(damaged.FleetRows[1].DamagedOverlayTexture);
            Assert.IsNotNull(damaged.DetailItems.Single().DamagedOverlayTexture);

            _capitalShip.Hyperdrives.Single().CurrentHealth = null;
            FleetWindowRenderData repaired = _projector.Build(_session, _window, true);

            Assert.IsNull(repaired.BannerDamagedOverlayTexture);
            Assert.IsNull(repaired.FleetRows[0].DamagedOverlayTexture);
            Assert.IsNull(repaired.FleetRows[1].DamagedOverlayTexture);
            Assert.IsNull(repaired.DetailItems.Single().DamagedOverlayTexture);
        }

        [Test]
        public void Build_SpecialForcesWithoutOfficer_ShowsPersonnelOnShipRowAndCard()
        {
            _capitalShip.RemoveChild(_officer);
            Assert.IsTrue(_session.ToggleFleetExpanded(0));

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.IsNotNull(data.FleetRows[1].PersonnelBadgeTexture);
            Assert.IsNotNull(data.DetailItems.Single().PersonnelBadgeTexture);
        }

        [Test]
        public void Build_CompositeFleet_ReturnsCompleteCapitalShipPresentation()
        {
            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.AreEqual(18, data.X);
            Assert.AreEqual(29, data.Y);
            Assert.AreEqual("Corellia", data.Caption);
            Assert.IsNotNull(data.TitleTexture);
            Assert.IsNotNull(data.DetailBackgroundTexture);
            Assert.AreEqual(2, data.FleetRows.Count);
            FleetListRowRenderData firstRow = data.FleetRows[0];
            Assert.AreEqual("First Fleet", firstRow.Name);
            Assert.IsNotNull(firstRow.IconTexture);
            Assert.IsNull(firstRow.EnrouteOverlayTexture);
            Assert.IsNotNull(firstRow.DamagedOverlayTexture);
            Assert.IsNotNull(firstRow.StarfighterBadgeTexture);
            Assert.IsNotNull(firstRow.TroopBadgeTexture);
            Assert.IsNotNull(firstRow.PersonnelBadgeTexture);
            Assert.IsNotNull(firstRow.SelectionTexture);
            Assert.IsNotNull(data.FleetRows[1].EnrouteOverlayTexture);
            Assert.IsNull(data.FleetRows[1].SelectionTexture);
            Assert.AreEqual(FleetWindowTab.CapitalShips, data.ActiveTab);
            Assert.AreEqual(0, data.SelectedFleetIndex);
            Assert.IsTrue(data.HasSelectedFleet);
            Assert.IsNotNull(data.BannerTexture);
            Assert.IsNull(data.BannerEnrouteOverlayTexture);
            Assert.IsNotNull(data.BannerDamagedOverlayTexture);
            Assert.AreEqual("First Fleet", data.FleetName);
            Assert.AreEqual(
                (Color32)_uiContext.GetTheme(_ownerId).GetPrimaryColor(),
                data.FleetNameColor
            );
            Assert.IsFalse(data.ShowCapacity);
            Assert.AreEqual(string.Empty, data.CapacityLeft);
            Assert.AreEqual(string.Empty, data.CapacityRight);
            Assert.AreEqual(FleetWindowRenderData.TabCount, data.Tabs.Count);
            Assert.IsTrue(data.Tabs.All(tab => tab.Texture != null));
            Assert.IsTrue(data.Tabs.All(tab => tab.PressedTexture != null));
            Assert.AreEqual(1, data.DetailItems.Count);
            StrategyUnitCardRenderData card = data.DetailItems[0];
            Assert.AreEqual("Capital Ship", card.Name);
            Assert.IsFalse(card.UseAlternateNameLayout);
            Assert.IsNull(card.BackgroundTexture);
            Assert.IsNull(card.EnrouteOverlayTexture);
            Assert.IsNotNull(card.DamagedOverlayTexture);
            Assert.IsNotNull(card.EntityTexture);
            Assert.IsNotNull(card.SelectionTexture);
            Assert.AreEqual(-1, card.EntityFrameYOffset);
            Assert.IsNotNull(card.StarfighterBadgeTexture);
            Assert.IsNotNull(card.TroopBadgeTexture);
            Assert.IsNotNull(card.PersonnelBadgeTexture);
            Assert.IsTrue(card.CanDrag);
            Assert.IsNull(card.StatsOverlay);
        }

        [Test]
        public void Build_StatsOverlayEnabled_ReturnsGeneratedCardOverlay()
        {
            FleetWindowProjector projector = new FleetWindowProjector(() => _uiContext, () => true);

            FleetWindowRenderData data = projector.Build(_session, _window, true);

            Assert.IsNotNull(data.DetailItems.Single().StatsOverlay);
        }

        [Test]
        public void Build_ExpandedFleet_ReturnsTerminatedShipTreeBranches()
        {
            Assert.IsTrue(_session.ToggleFleetExpanded(0));

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.AreEqual(3, data.FleetRows.Count);
            FleetListRowRenderData fleetRow = data.FleetRows[0];
            Assert.IsTrue(fleetRow.ShowTreeBranch);
            Assert.IsTrue(fleetRow.TreeHasHorizontalBranch);
            Assert.IsFalse(fleetRow.TreeContinuesAbove);
            Assert.IsTrue(fleetRow.TreeContinuesBelow);
            FleetListRowRenderData shipRow = data.FleetRows[1];
            Assert.IsTrue(shipRow.IsCapitalShip);
            Assert.IsTrue(shipRow.ShowTreeBranch);
            Assert.IsTrue(shipRow.TreeHasHorizontalBranch);
            Assert.IsTrue(shipRow.TreeContinuesAbove);
            Assert.IsFalse(shipRow.TreeContinuesBelow);
            Assert.IsFalse(data.FleetRows[2].ShowTreeBranch);
            Assert.IsFalse(data.FleetRows[2].TreeHasHorizontalBranch);
            Assert.IsFalse(data.FleetRows[2].TreeContinuesAbove);
            Assert.IsFalse(data.FleetRows[2].TreeContinuesBelow);
        }

        [Test]
        public void Build_SelectedExpandedShip_UsesItsArtworkOrderInHeaderAndRow()
        {
            _capitalShip.ArtworkLayerOrder = new List<GameplayArtworkLayer>
            {
                GameplayArtworkLayer.Damage,
                GameplayArtworkLayer.Travel,
                GameplayArtworkLayer.Entity,
                GameplayArtworkLayer.Captured,
            };
            Assert.IsTrue(_session.ToggleFleetExpanded(0));
            Assert.IsTrue(_session.SelectFleetListItem(_capitalShip));

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            CollectionAssert.AreEqual(_capitalShip.ArtworkLayerOrder, data.BannerArtworkLayerOrder);
            CollectionAssert.AreEqual(
                _capitalShip.ArtworkLayerOrder,
                data.FleetRows.Single(row => row.IsCapitalShip).ArtworkLayerOrder
            );
        }

        [Test]
        public void Build_SelectedExpandedShip_UsesShipHeaderArtworkAndContents()
        {
            Assert.IsTrue(_session.ToggleFleetExpanded(0));
            Assert.IsTrue(_session.SelectFleetListItem(_capitalShip));

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.AreEqual("Capital Ship", data.FleetName);
            Assert.AreSame(_uiContext.GetEntityTexture(_capitalShip, false), data.BannerTexture);
            Assert.IsNotNull(data.BannerDamagedOverlayTexture);
            Assert.AreEqual(FleetWindowTab.Starfighters, data.ActiveTab);
            Assert.IsNotNull(data.Tabs[(int)FleetWindowTab.CapitalShips].PressedTexture);
            CollectionAssert.AreEqual(
                new[] { "Starfighter" },
                data.DetailItems.Select(item => item.Name).ToArray()
            );
        }

        [Test]
        public void Build_MultipleSelectedRows_UsesUnnamedFactionSummary()
        {
            SelectionModifierState modifiers = default;
            FleetWindowSession session = new FleetWindowSession(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), _planet, string.Empty),
                _window,
                () => modifiers,
                () => _ownerId
            );
            modifiers = new SelectionModifierState(true, false);
            Assert.IsTrue(session.SelectFleetListItem(_secondFleet));

            FleetWindowRenderData data = _projector.Build(session, _window, true);

            Assert.AreEqual(string.Empty, data.FleetName);
            Assert.AreSame(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(_ownerId).StrategyWindows.Fleet.BannerImagePath
                ),
                data.BannerTexture
            );
            Assert.IsNotNull(data.BannerEnrouteOverlayTexture);
            Assert.IsNull(data.BannerDamagedOverlayTexture);
            CollectionAssert.AreEquivalent(
                new[] { "Capital Ship", "Second Ship" },
                data.DetailItems.Select(item => item.Name).ToArray()
            );
            StrategyUnitCardRenderData stationaryCard = data.DetailItems.Single(item =>
                item.Name == "Capital Ship"
            );
            StrategyUnitCardRenderData movingCard = data.DetailItems.Single(item =>
                item.Name == "Second Ship"
            );
            Assert.IsNull(stationaryCard.EnrouteOverlayTexture);
            Assert.IsNotNull(movingCard.EnrouteOverlayTexture);
        }

        [Test]
        public void Build_MovingFleet_ReturnsFleetAndDetailTransitPresentation()
        {
            _session.SelectItem(_secondFleet);

            FleetWindowRenderData data = _projector.Build(_session, _window, false);

            Assert.AreEqual(1, data.SelectedFleetIndex);
            Assert.AreEqual("Second Fleet", data.FleetName);
            Assert.IsNotNull(data.BannerEnrouteOverlayTexture);
            Assert.IsNull(data.BannerDamagedOverlayTexture);
            Assert.IsNotNull(data.FleetRows[1].EnrouteOverlayTexture);
            Assert.IsNotNull(data.DetailItems[0].EnrouteOverlayTexture);
            Assert.IsNull(data.DetailItems[0].DamagedOverlayTexture);
            Assert.IsNotNull(data.TitleTexture);
        }

        [Test]
        public void Build_StationaryFleetWithMovingCapitalShip_ReturnsStationaryFleetAndMovingShipPresentation()
        {
            _capitalShip.Movement = TestMovement.Create(transitTicks: 10);

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.IsNull(data.FleetRows[0].EnrouteOverlayTexture);
            Assert.IsNull(data.BannerEnrouteOverlayTexture);
            Assert.IsNotNull(data.DetailItems[0].EnrouteOverlayTexture);
        }

        [Test]
        public void Build_ArrivedFleetWithMovingCapitalShip_ReturnsStationaryFleetAndMovingShipPresentation()
        {
            _fleet.Movement = TestMovement.Create(transitTicks: 5, ticksElapsed: 5);
            _capitalShip.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 4);
            _fleet.Movement = null;

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.IsNull(data.FleetRows[0].EnrouteOverlayTexture);
            Assert.IsNull(data.BannerEnrouteOverlayTexture);
            Assert.IsNotNull(data.DetailItems[0].EnrouteOverlayTexture);
        }

        [Test]
        public void Build_StarfighterTab_ReturnsCapacityLossesAndSelectionPresentation()
        {
            _session.SelectTab(FleetWindowTab.Starfighters);

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.IsTrue(data.ShowCapacity);
            Assert.AreEqual("1", data.CapacityLeft);
            Assert.AreEqual("4", data.CapacityRight);
            Assert.AreEqual(1, data.DetailItems.Count);
            StrategyUnitCardRenderData card = data.DetailItems[0];
            Assert.AreEqual("Starfighter", card.Name);
            Assert.IsNull(card.BackgroundTexture);
            Assert.IsNull(card.EnrouteOverlayTexture);
            Assert.IsNotNull(card.DamagedOverlayTexture);
            Assert.IsNotNull(card.SelectionTexture);
            Assert.AreEqual(0, card.EntityFrameYOffset);
        }

        [Test]
        public void Build_StarfighterUnderConstruction_UsesConstructionBackground()
        {
            _starfighter.ManufacturingStatus = ManufacturingStatus.Building;
            _starfighter.Movement = TestMovement.Create();
            _session.SelectTab(FleetWindowTab.Starfighters);

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            StrategyUnitCardRenderData card = data.DetailItems[0];
            Assert.IsNotNull(card.BackgroundTexture);
            Assert.IsNotNull(card.EntityTexture);
            Assert.IsNull(card.EnrouteOverlayTexture);
            Assert.IsNull(card.DamagedOverlayTexture);
        }

        [Test]
        public void Build_RegimentTab_ReturnsCapacityAndPersonnelBackground()
        {
            _session.SelectTab(FleetWindowTab.Regiments);

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.IsTrue(data.ShowCapacity);
            Assert.AreEqual("1", data.CapacityLeft);
            Assert.AreEqual("3", data.CapacityRight);
            Assert.AreEqual(1, data.DetailItems.Count);
            Assert.AreEqual("Regiment", data.DetailItems[0].Name);
            Assert.IsNotNull(data.DetailItems[0].BackgroundTexture);
            Assert.IsNull(data.DetailItems[0].EnrouteOverlayTexture);
        }

        [Test]
        public void Build_MovingRegiment_ReturnsBackgroundAndTransitOverlay()
        {
            _regiment.InTransitSmallImagePath = _starfighter.InTransitSmallImagePath;
            _regiment.Movement = TestMovement.Create();
            _session.SelectTab(FleetWindowTab.Regiments);

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.IsNotNull(data.DetailItems[0].BackgroundTexture);
            Assert.IsNotNull(data.DetailItems[0].EnrouteOverlayTexture);
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void Build_MovingInjuredOfficer_SeparatesTransitAndInjuryArtwork(
            bool preferCompact,
            bool fleetMovement
        )
        {
            _officer.InTransitSmallImagePath = preferCompact
                ? _starfighter.SmallDisplayImagePath
                : null;
            _officer.InTransitImagePath = _starfighter.DisplayImagePath;
            if (fleetMovement)
                _fleet.Movement = TestMovement.Create();
            else
                _officer.Movement = TestMovement.Create();
            _session.SelectTab(FleetWindowTab.Personnel);

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            StrategyUnitCardRenderData card = data.DetailItems[0];
            Texture2D transit = _uiContext.GetTexture(
                preferCompact ? _officer.InTransitSmallImagePath : _officer.InTransitImagePath
            );
            Assert.IsNotNull(transit);
            Assert.AreSame(transit, card.EnrouteOverlayTexture);
            Assert.AreSame(
                _uiContext.GetTexture(_officer.InjuredImagePath),
                card.DamagedOverlayTexture
            );
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void Build_MovingDamagedShip_ResolvesTransitArtworkIndependently(
            bool starfighter,
            bool hasTransitArtwork
        )
        {
            ISceneNode unit = starfighter ? _starfighter : _capitalShip;
            ((IMovable)unit).Movement = TestMovement.Create();
            unit.InTransitSmallImagePath = hasTransitArtwork
                ? _starfighter.SmallDisplayImagePath
                : null;
            unit.InTransitImagePath = null;
            _session.SelectTab(
                starfighter ? FleetWindowTab.Starfighters : FleetWindowTab.CapitalShips
            );

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            StrategyUnitCardRenderData card = data.DetailItems[0];
            Texture2D transit = hasTransitArtwork
                ? _uiContext.GetTexture(unit.InTransitSmallImagePath)
                : null;
            if (hasTransitArtwork)
                Assert.IsNotNull(transit);
            Assert.AreSame(transit, card.EnrouteOverlayTexture);
            Assert.IsNotNull(card.DamagedOverlayTexture);
        }

        [TestCase(FleetWindowTab.Starfighters, "4")]
        [TestCase(FleetWindowTab.Regiments, "3")]
        public void Build_EmptyCarrierTab_ReturnsMaximumCapacity(
            FleetWindowTab tab,
            string capacity
        )
        {
            _capitalShip.RemoveChild(_starfighter);
            _capitalShip.RemoveChild(_regiment);
            _session.Reconcile();
            Assert.IsTrue(_session.SelectTab(tab));

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.IsTrue(data.ShowCapacity);
            Assert.AreEqual("0", data.CapacityLeft);
            Assert.AreEqual(capacity, data.CapacityRight);
            Assert.IsNotNull(data.Tabs[(int)tab].PressedTexture);
            Assert.IsEmpty(data.DetailItems);
        }

        [Test]
        public void Build_EmptyTabs_ReturnPressedTextures()
        {
            Assert.IsTrue(_session.SelectItem(_secondFleet));

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.IsTrue(
                data.Tabs.Where(tab => tab.Tab != FleetWindowTab.CapitalShips)
                    .All(tab => tab.PressedTexture != null)
            );
        }

        [Test]
        public void Build_PersonnelTab_ReturnsOfficerAndSpecialForcesPresentation()
        {
            _officer.CurrentRank = OfficerRank.General;
            _session.SelectTab(FleetWindowTab.Personnel);

            FleetWindowRenderData data = _projector.Build(_session, _window, true);

            Assert.IsFalse(data.ShowCapacity);
            Assert.AreEqual(2, data.DetailItems.Count);
            StrategyUnitCardRenderData officerCard = data.DetailItems[0];
            Assert.AreEqual("General Officer", officerCard.Name);
            Assert.IsTrue(officerCard.UseAlternateNameLayout);
            Assert.IsNotNull(officerCard.BackgroundTexture);
            Assert.IsNotNull(officerCard.DamagedOverlayTexture);
            Assert.IsNotNull(officerCard.CapturedOverlayTexture);
            Assert.IsNotNull(officerCard.SelectionTexture);
            StrategyUnitCardRenderData specialForcesCard = data.DetailItems[1];
            Assert.AreEqual("Special Forces", specialForcesCard.Name);
            Assert.IsTrue(specialForcesCard.UseAlternateNameLayout);
            Assert.IsNotNull(specialForcesCard.BackgroundTexture);
            Assert.IsNull(specialForcesCard.SelectionTexture);
        }

        [Test]
        public void Build_RenameTargets_ReturnsCurrentRenamePlacementAndText()
        {
            _session.BeginRename(_secondFleet);

            FleetWindowRenderData fleetRename = _projector.Build(_session, _window, true);

            Assert.AreEqual(1, fleetRename.RenameFleetRowIndex);
            Assert.AreEqual(-1, fleetRename.RenameDetailItemIndex);
            Assert.AreEqual("Second Fleet", fleetRename.RenameText);

            _session.BeginRename(_capitalShip);

            FleetWindowRenderData shipRename = _projector.Build(_session, _window, true);

            Assert.AreEqual(-1, shipRename.RenameFleetRowIndex);
            Assert.AreEqual(0, shipRename.RenameDetailItemIndex);
            Assert.AreEqual("Capital Ship", shipRename.RenameText);
        }

        [Test]
        public void Build_EmptyPlanet_ReturnsEmptyFleetPresentation()
        {
            Planet planet = new Planet
            {
                InstanceID = "empty",
                DisplayName = "Empty",
                OwnerInstanceID = _ownerId,
            };
            FleetWindowSession session = new FleetWindowSession(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), planet, string.Empty),
                _window
            );

            FleetWindowRenderData data = _projector.Build(session, _window, true);

            Assert.AreEqual("Empty", data.Caption);
            Assert.IsEmpty(data.FleetRows);
            Assert.AreEqual(-1, data.SelectedFleetIndex);
            Assert.IsFalse(data.HasSelectedFleet);
            Assert.IsNull(data.BannerTexture);
            Assert.AreEqual(string.Empty, data.FleetName);
            Assert.IsEmpty(data.Tabs);
            Assert.IsEmpty(data.DetailItems);
        }

        /// <summary>
        /// Creates composite fleet.
        /// </summary>
        /// <returns>The created composite fleet.</returns>
        private GameFleet CreateCompositeFleet()
        {
            _capitalShip = CreateCapitalShip("ship", "Capital Ship", true);
            _capitalShip.StarfighterCapacity = 4;
            _capitalShip.RegimentCapacity = 3;
            Starfighter fighterDefinition = TestContent.Data.Starfighters.First(fighter =>
                fighter.ManufacturingFactionInstanceIDs?.Contains(_ownerId) == true
            );
            _starfighter = new Starfighter
            {
                InstanceID = "starfighter",
                DisplayName = "Starfighter",
                OwnerInstanceID = _ownerId,
                DisplayImagePath = fighterDefinition.DisplayImagePath,
                SmallDisplayImagePath = fighterDefinition.SmallDisplayImagePath,
                InTransitImagePath = fighterDefinition.InTransitImagePath,
                InTransitSmallImagePath = fighterDefinition.InTransitSmallImagePath,
                DamagedImagePath = fighterDefinition.DamagedImagePath,
                DamagedSmallImagePath = fighterDefinition.DamagedSmallImagePath,
                ManufacturingStatus = ManufacturingStatus.Complete,
                CurrentSquadronSize = 6,
                MaxSquadronSize = 12,
            };
            Regiment regimentDefinition = TestContent.Data.Regiments.First(regiment =>
                regiment.ManufacturingFactionInstanceIDs?.Contains(_ownerId) == true
            );
            _regiment = new Regiment
            {
                InstanceID = "regiment",
                DisplayName = "Regiment",
                OwnerInstanceID = _ownerId,
                DisplayImagePath = regimentDefinition.DisplayImagePath,
                SmallDisplayImagePath = regimentDefinition.SmallDisplayImagePath,
                InTransitImagePath = regimentDefinition.InTransitImagePath,
                InTransitSmallImagePath = regimentDefinition.InTransitSmallImagePath,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officerDefinition = TestContent.Data.Officers.First(officer =>
                officer.RecruitingFactionInstanceIDs?.Contains(_ownerId) == true
                && !string.IsNullOrEmpty(officer.InjuredImagePath)
                && !string.IsNullOrEmpty(officer.CapturedOverlayImagePath)
            );
            _officer = new Officer
            {
                InstanceID = "officer",
                DisplayName = "Officer",
                OwnerInstanceID = _ownerId,
                DisplayImagePath = officerDefinition.DisplayImagePath,
                SmallDisplayImagePath = officerDefinition.SmallDisplayImagePath,
                InjuredImagePath = officerDefinition.InjuredImagePath,
                CapturedOverlayImagePath = officerDefinition.CapturedOverlayImagePath,
                InjuryPoints = 1,
                IsCaptured = true,
            };
            SpecialForces specialForcesDefinition = TestContent.Data.SpecialForces.First(unit =>
                unit.ManufacturingFactionInstanceIDs?.Contains(_ownerId) == true
            );
            _specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                DisplayName = "Special Forces",
                OwnerInstanceID = _ownerId,
                DisplayImagePath = specialForcesDefinition.DisplayImagePath,
                SmallDisplayImagePath = specialForcesDefinition.SmallDisplayImagePath,
                InTransitImagePath = specialForcesDefinition.InTransitImagePath,
                InTransitSmallImagePath = specialForcesDefinition.InTransitSmallImagePath,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _capitalShip.AddChild(_starfighter);
            _capitalShip.AddChild(_regiment);
            _capitalShip.AddChild(_officer);
            _capitalShip.AddChild(_specialForces);
            return new GameFleet(_ownerId, "First Fleet", new List<CapitalShip> { _capitalShip })
            {
                InstanceID = "first-fleet",
            };
        }

        /// <summary>
        /// Creates capital ship.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="displayName">The display name.</param>
        /// <param name="damaged">Whether damaged.</param>
        /// <returns>The created capital ship.</returns>
        private static CapitalShip CreateCapitalShip(
            string instanceId,
            string displayName,
            bool damaged
        )
        {
            CapitalShip definition = TestContent.Data.CapitalShips.First(ship =>
                ship.ManufacturingFactionInstanceIDs?.Contains(_ownerId) == true
            );
            return new CapitalShip
            {
                InstanceID = instanceId,
                DisplayName = displayName,
                OwnerInstanceID = _ownerId,
                DisplayImagePath = definition.DisplayImagePath,
                SmallDisplayImagePath = definition.SmallDisplayImagePath,
                InTransitImagePath = definition.InTransitImagePath,
                InTransitSmallImagePath = definition.InTransitSmallImagePath,
                DamagedImagePath = definition.DamagedImagePath,
                DamagedSmallImagePath = definition.DamagedSmallImagePath,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 100,
                CurrentHullStrength = damaged ? 50 : 100,
            };
        }

        /// <summary>
        /// Attaches fleet graph.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="fleet">The fleet.</param>
        private static void AttachFleetGraph(Planet planet, GameFleet fleet)
        {
            fleet.SetParent(planet);
            foreach (CapitalShip ship in fleet.GetChildren<CapitalShip>())
            {
                ship.SetParent(fleet);
                foreach (ISceneNode child in ship.GetChildren())
                    child.SetParent(ship);
            }
        }
    }
}
