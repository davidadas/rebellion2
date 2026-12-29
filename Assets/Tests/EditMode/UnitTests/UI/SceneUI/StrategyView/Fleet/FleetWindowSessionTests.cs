using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;
using ArgumentException = global::System.ArgumentException;
using ArgumentNullException = global::System.ArgumentNullException;
using GalaxyPlanetSector = Rebellion.Game.Galaxy.PlanetSector;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Fleet
{
    [TestFixture]
    public class FleetWindowSessionTests
    {
        private CapitalShip _capitalShip;
        private CapitalShip _secondCapitalShip;
        private GameFleet _fleet;
        private GameFleet _secondFleet;
        private Officer _officer;
        private Planet _planet;
        private Regiment _regiment;
        private FleetWindowSession _session;
        private SpecialForces _specialForces;
        private Starfighter _starfighter;
        private GameObject _windowObject;
        private UIWindow _window;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _capitalShip = CreateCapitalShip("ship", "Capital Ship");
            _starfighter = new Starfighter
            {
                InstanceID = "starfighter",
                DisplayName = "Starfighter",
                OwnerInstanceID = "owner",
            };
            _regiment = new Regiment
            {
                InstanceID = "regiment",
                DisplayName = "Regiment",
                OwnerInstanceID = "owner",
            };
            _officer = new Officer
            {
                InstanceID = "officer",
                DisplayName = "Officer",
                OwnerInstanceID = "owner",
            };
            _specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                DisplayName = "Special Forces",
                OwnerInstanceID = "owner",
            };
            _capitalShip.AddTestChild(_starfighter);
            _capitalShip.AddTestChild(_regiment);
            _capitalShip.AddTestChild(_officer);
            _capitalShip.AddTestChild(_specialForces);
            _fleet = CreateFleet("fleet", "Fleet", _capitalShip);
            _secondCapitalShip = CreateCapitalShip("second-ship", "Second Ship");
            _secondFleet = CreateFleet("second-fleet", "Second Fleet", _secondCapitalShip);
            _planet = new Planet { InstanceID = "planet" };
            _planet.AddChildren(new[] { _fleet, _secondFleet });
            AttachFleetGraph(_planet, _fleet);
            AttachFleetGraph(_planet, _secondFleet);
            _windowObject = new GameObject("FleetWindow", typeof(RectTransform), typeof(UIWindow));
            _window = _windowObject.GetComponent<UIWindow>();
            _window.Configure(1, 0, 0, 100, 100, false, true, false);
            _session = new FleetWindowSession(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), _planet, string.Empty),
                _window
            );
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_windowObject);
        }

        [Test]
        public void Constructor_WithFleetAndDetailItem_SelectsBoth()
        {
            Assert.AreSame(_fleet, _session.SelectedFleet);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedFleetItems.ToArray());
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems.ToArray());
        }

        [Test]
        public void FleetShips_MixedRoles_OrderByHighestPriorityRoleThenUndamagedValue()
        {
            CapitalShip transport = CreateRoleShip("transport", 1000, CapitalShipRole.Transport);
            CapitalShip carrier = CreateRoleShip("carrier", 1000, CapitalShipRole.Carrier);
            CapitalShip interdictor = CreateRoleShip(
                "interdictor",
                1000,
                CapitalShipRole.Interdictor
            );
            CapitalShip escort = CreateRoleShip("escort", 1000, CapitalShipRole.Escort);
            CapitalShip secondary = CreateRoleShip(
                "secondary",
                1000,
                CapitalShipRole.SecondaryLine
            );
            CapitalShip weakPrimary = CreateRoleShip("weak", 25, CapitalShipRole.PrimaryLine);
            CapitalShip strongPrimary = CreateRoleShip("strong", 100, CapitalShipRole.PrimaryLine);
            CapitalShip equalPrimary = CreateRoleShip("equal", 100, CapitalShipRole.PrimaryLine);
            CapitalShip flagship = CreateRoleShip(
                "flagship",
                1,
                CapitalShipRole.Transport,
                CapitalShipRole.Flagship
            );
            CapitalShip unassigned = CreateRoleShip("unassigned", 2000);
            CapitalShip unknown = CreateRoleShip("unknown", 2000, (CapitalShipRole)99);
            CapitalShip[] original =
            {
                transport,
                carrier,
                interdictor,
                escort,
                secondary,
                weakPrimary,
                strongPrimary,
                equalPrimary,
                flagship,
                unassigned,
                unknown,
            };
            foreach (CapitalShip ship in original)
                _fleet.AddTestChild(ship);
            _fleet.RemoveChild(_capitalShip);

            _session.Reconcile();
            Assert.IsTrue(_session.ToggleFleetExpanded(0));

            CapitalShip[] expected =
            {
                flagship,
                strongPrimary,
                equalPrimary,
                weakPrimary,
                secondary,
                escort,
                interdictor,
                carrier,
                transport,
                unassigned,
                unknown,
            };
            CollectionAssert.AreEqual(expected, _session.DetailItems);
            CollectionAssert.AreEqual(expected, _session.FleetListItems.OfType<CapitalShip>());
            CollectionAssert.AreEqual(original, _fleet.GetChildren<CapitalShip>());
        }

        [Test]
        public void Reconcile_RoleChanges_PreservesDetailSelectionByIdentity()
        {
            CapitalShip other = CreateRoleShip("other", 100, CapitalShipRole.PrimaryLine);
            _capitalShip.Roles.Add(CapitalShipRole.Escort);
            _fleet.AddTestChild(other);
            other.SetParent(_fleet);
            _session.Reconcile();
            Assert.IsTrue(_session.SelectItem(_capitalShip));

            _capitalShip.Roles.Add(CapitalShipRole.Flagship);
            _session.Reconcile();

            Assert.AreSame(_capitalShip, _session.DetailItems[0]);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems);
            CollectionAssert.AreEqual(new[] { _capitalShip }, _session.GetSelectedItems());
        }

        [Test]
        public void Reconcile_RoleChanges_PreservesExpandedShipSelectionByIdentity()
        {
            CapitalShip other = CreateRoleShip("other", 100, CapitalShipRole.PrimaryLine);
            _capitalShip.Roles.Add(CapitalShipRole.Escort);
            _fleet.AddTestChild(other);
            other.SetParent(_fleet);
            _session.Reconcile();
            Assert.IsTrue(_session.ToggleFleetExpanded(0));
            Assert.IsTrue(_session.SelectFleetListItem(_capitalShip));

            _capitalShip.Roles.Add(CapitalShipRole.Flagship);
            _session.Reconcile();

            Assert.AreSame(_capitalShip, _session.FleetListItems[1]);
            CollectionAssert.AreEqual(new[] { 1 }, _session.SelectedFleetListItems);
            CollectionAssert.AreEqual(new[] { _capitalShip }, _session.SelectedFleetListSources);
        }

        [Test]
        public void Projector_ExpandedFleet_UsesSessionShipOrderForRowsAndDetails()
        {
            CapitalShip flagship = CreateRoleShip("flagship", 10, CapitalShipRole.Flagship);
            _capitalShip.Roles.Add(CapitalShipRole.Transport);
            _fleet.AddTestChild(flagship);
            flagship.SetParent(_fleet);
            _session.Reconcile();
            Assert.IsTrue(_session.ToggleFleetExpanded(0));
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "owner" });
            game.Summary.PlayerFactionID = "owner";
            FactionThemes themes = new FactionThemes
            {
                new FactionTheme { FactionInstanceID = "DEFAULT" },
                new FactionTheme { FactionInstanceID = "owner" },
            };
            UIContext context = new UIContext(
                game,
                new FactionThemeLibrary(themes),
                new EncyclopediaCatalog(System.Array.Empty<EncyclopediaEntry>()),
                _ => null
            );
            FleetWindowProjector projector = new FleetWindowProjector(() => context);

            FleetWindowRenderData data = projector.Build(_session, _window, true);

            CollectionAssert.AreEqual(
                new[] { "flagship", "Capital Ship" },
                data.FleetRows.Where(row => row.IsCapitalShip).Select(row => row.Name)
            );
            CollectionAssert.AreEqual(
                new[] { "flagship", "Capital Ship" },
                data.DetailItems.Select(item => item.Name)
            );
            Assert.AreSame(flagship, _session.FleetListItems[1]);
            Assert.AreSame(_capitalShip, _session.FleetListItems[2]);
        }

        [Test]
        public void Constructor_NullPlanet_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new FleetWindowSession(null, _window));
        }

        [Test]
        public void Constructor_NullWindow_ThrowsArgumentNullException()
        {
            GalaxyMapPlanet planet = new GalaxyMapPlanet(
                new GalaxyPlanetSector(),
                _planet,
                string.Empty
            );

            Assert.Throws<ArgumentNullException>(() => new FleetWindowSession(planet, null));
        }

        [Test]
        public void Constructor_EmptyPlanet_InitializesEmptySelection()
        {
            Planet planet = new Planet { InstanceID = "empty" };

            FleetWindowSession session = new FleetWindowSession(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), planet, string.Empty),
                _window
            );

            Assert.IsEmpty(session.Fleets);
            Assert.IsNull(session.SelectedFleet);
            Assert.AreEqual(-1, session.SelectedFleetIndex);
            Assert.IsEmpty(session.SelectedFleetItems);
            Assert.IsEmpty(session.DetailItems);
            Assert.IsEmpty(session.SelectedDetailItems);
        }

        [Test]
        public void ClearItemSelection_WithAvailableItems_RestoresRequiredSelections()
        {
            _session.ClearItemSelection();

            Assert.AreSame(_fleet, _session.SelectedFleet);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedFleetItems.ToArray());
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems.ToArray());
        }

        [Test]
        public void RebindPlanet_NullProjection_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() => _session.RebindPlanet(null));
            Assert.Throws<ArgumentException>(() =>
                _session.RebindPlanet(
                    new GalaxyMapPlanet(new GalaxyPlanetSector(), null, string.Empty)
                )
            );
        }

        [Test]
        public void RebindPlanet_RecreatedNodes_PreservesSelectionByIdentity()
        {
            _session.SelectItem(_secondFleet);
            CapitalShip replacementShip = CreateCapitalShip("second-ship", "Replacement Ship");
            GameFleet replacementFleet = CreateFleet(
                "second-fleet",
                "Replacement Fleet",
                replacementShip
            );
            Planet replacementPlanet = new Planet { InstanceID = "planet" };
            replacementPlanet.AddTestChild(replacementFleet);
            AttachFleetGraph(replacementPlanet, replacementFleet);
            GalaxyMapPlanet replacementProjection = new GalaxyMapPlanet(
                new GalaxyPlanetSector(),
                replacementPlanet,
                string.Empty
            );

            _session.RebindPlanet(replacementProjection);

            Assert.AreSame(replacementProjection, _session.Planet);
            Assert.AreSame(replacementFleet, _session.SelectedFleet);
            Assert.AreEqual(0, _session.SelectedFleetIndex);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedFleetItems);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems);
            Assert.AreSame(replacementShip, _session.DetailItems[0]);
        }

        [Test]
        public void Reconcile_SelectedFleetRemoved_SelectsNearestRemainingFleet()
        {
            _session.SelectItem(_secondFleet);
            _planet.RemoveChild(_secondFleet);

            _session.Reconcile();

            Assert.AreSame(_fleet, _session.SelectedFleet);
            Assert.AreEqual(0, _session.SelectedFleetIndex);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedFleetItems);
        }

        [Test]
        public void Reconcile_AllFleetsRemoved_ClearsFleetAndDetailState()
        {
            _session.CaptureContext(_capitalShip);
            _session.BeginRename(_capitalShip);
            _planet.RemoveChildren<GameFleet>(_ => true);

            _session.Reconcile();

            Assert.IsNull(_session.SelectedFleet);
            Assert.AreEqual(-1, _session.SelectedFleetIndex);
            Assert.IsEmpty(_session.SelectedFleetItems);
            Assert.IsEmpty(_session.DetailItems);
            Assert.IsEmpty(_session.SelectedDetailItems);
            Assert.AreEqual(-1, _session.ContextDetailItemIndex);
            Assert.IsNull(_session.RenameTarget);
        }

        [Test]
        public void SelectTarget_NullOrForeignTarget_ReturnsFalseWithoutChangingSelection()
        {
            CapitalShip foreign = CreateCapitalShip("foreign", "Foreign");

            bool nullSelected = _session.SelectTarget(null, FleetWindowTab.CapitalShips);
            bool foreignSelected = _session.SelectTarget(foreign, FleetWindowTab.CapitalShips);

            Assert.IsFalse(nullSelected);
            Assert.IsFalse(foreignSelected);
            Assert.AreSame(_fleet, _session.SelectedFleet);
            Assert.AreEqual(FleetWindowTab.CapitalShips, _session.ActiveTab);
        }

        [Test]
        public void GetSelectedItems_BothListsHighlighted_UsesExplicitSelection()
        {
            Assert.IsEmpty(_session.GetSelectedItems());
            Assert.IsTrue(_session.SelectItem(_fleet));
            CollectionAssert.AreEqual(new[] { _fleet }, _session.GetSelectedItems());
            Assert.IsTrue(_session.SelectTab(FleetWindowTab.Personnel));
            Assert.IsTrue(_session.SelectItem(_officer));
            CollectionAssert.AreEqual(new[] { _officer }, _session.GetSelectedItems());
            Assert.IsTrue(_session.SelectItem(_secondFleet));
            CollectionAssert.AreEqual(new[] { _secondFleet }, _session.GetSelectedItems());
            _session.ClearItemSelection();
            Assert.IsEmpty(_session.GetSelectedItems());
        }

        [Test]
        public void GetSelectedItems_ContextCleared_PreservesSelectedOfficer()
        {
            _session.SelectItem(_fleet);
            _session.SelectTab(FleetWindowTab.Personnel);
            _session.SelectItem(_officer);

            _session.ClearContext();

            Assert.IsEmpty(_session.GetContextItems());
            CollectionAssert.AreEqual(new[] { _officer }, _session.GetSelectedItems());
        }

        [Test]
        public void GetContextItems_ClickedFleetLeft_DoesNotRetargetOtherSelectedRows()
        {
            _session.SelectItem(_fleet);
            _session.SelectItem(_secondFleet, new SelectionModifierState(true, false));
            CollectionAssert.AreEqual(new[] { _fleet, _secondFleet }, _session.GetContextItems());
            _planet.RemoveChild(_secondFleet);

            Assert.IsEmpty(_session.GetContextItems());
            CollectionAssert.AreEqual(new[] { _fleet }, _session.GetSelectedItems());
            CollectionAssert.AreEqual(new[] { _fleet, _secondFleet }, _session.FleetListItems);
        }

        [Test]
        public void GetSelectedItems_LastFleetDeselected_DoesNotOrderDisplayedFleet()
        {
            _session.SelectItem(_fleet);
            _session.SelectItem(_fleet, new SelectionModifierState(true, false));

            Assert.IsEmpty(_session.SelectedFleetListItems);
            Assert.IsEmpty(_session.GetSelectedItems());
            Assert.IsFalse(_session.HasExplicitSelection);
            _session.Reconcile();
            Assert.IsEmpty(_session.GetSelectedItems());
        }

        [Test]
        public void GetSelectedItems_LastClickedFleetRemoved_KeepsOtherSelectedFleet()
        {
            _session.SelectItem(_fleet);
            _session.SelectItem(_secondFleet, new SelectionModifierState(true, false));
            CollectionAssert.AreEqual(new[] { _fleet, _secondFleet }, _session.GetSelectedItems());

            _planet.RemoveChild(_secondFleet);

            CollectionAssert.AreEqual(new[] { _fleet }, _session.GetSelectedItems());
        }

        [Test]
        public void GetSelectedItems_FleetLeftBeforeRedraw_DoesNotOrderItsOfficer()
        {
            _session.SelectTab(FleetWindowTab.Personnel);
            _session.SelectItem(_officer);
            _planet.RemoveChild(_fleet);

            Assert.IsTrue(_session.HasExplicitSelection);
            Assert.IsEmpty(_session.GetSelectedItems());
            Assert.IsEmpty(_session.ResolveCurrentItems(new[] { _officer }, false));
            Assert.IsEmpty(_session.ResolveCurrentItems(new[] { _fleet }, true));
        }

        [Test]
        public void GetSelectedItems_OnlySelectedFleetRemoved_IgnoresAutomaticHighlight()
        {
            _session.SelectItem(_secondFleet);
            _planet.RemoveChild(_secondFleet);

            Assert.IsEmpty(_session.GetSelectedItems());
            Assert.IsTrue(_session.HasExplicitSelection);
            _session.Reconcile();
            Assert.IsFalse(_session.HasExplicitSelection);
            Assert.AreSame(_fleet, _session.SelectedFleet);
        }

        [Test]
        public void GetSelectedItems_ChangePersonnelTab_DoesNotOrderFirstShip()
        {
            _session.SelectTab(FleetWindowTab.Personnel);
            _session.SelectItem(_officer);
            CollectionAssert.AreEqual(new[] { _officer }, _session.GetSelectedItems());

            _session.SelectTab(FleetWindowTab.CapitalShips);

            Assert.IsEmpty(_session.GetSelectedItems());
            Assert.IsNotEmpty(_session.SelectedDetailItems);
        }

        [Test]
        public void SelectTarget_ContainedStarfighter_SelectsFleetTabAndItem()
        {
            bool selected = _session.SelectTarget(_starfighter, FleetWindowTab.Starfighters);

            Assert.IsTrue(selected);
            Assert.AreSame(_fleet, _session.SelectedFleet);
            Assert.AreEqual(FleetWindowTab.Starfighters, _session.ActiveTab);
            Assert.AreSame(_starfighter, _session.DetailItems[0]);
            CollectionAssert.AreEqual(new[] { _starfighter }, _session.GetSelectedItems());
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedFleetItems);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems);
        }

        [Test]
        public void TryGetFleet_Index_ReturnsOnlyCurrentRows()
        {
            bool found = _session.TryGetFleet(1, out GameFleet fleet);
            bool missing = _session.TryGetFleet(2, out GameFleet absent);

            Assert.IsTrue(found);
            Assert.AreSame(_secondFleet, fleet);
            Assert.IsFalse(missing);
            Assert.IsNull(absent);
        }

        [Test]
        public void TryGetDetailItem_Index_ReturnsOnlyCurrentCards()
        {
            bool found = _session.TryGetDetailItem(0, out ISceneNode item);
            bool missing = _session.TryGetDetailItem(-1, out ISceneNode absent);

            Assert.IsTrue(found);
            Assert.AreSame(_capitalShip, item);
            Assert.IsFalse(missing);
            Assert.IsNull(absent);
        }

        [Test]
        public void CaptureContext_Fleet_SelectsFleetAndReturnsContextItems()
        {
            bool captured = _session.CaptureContext(_secondFleet);

            List<ISceneNode> items = _session.GetContextItems();

            Assert.IsTrue(captured);
            Assert.AreEqual(1, _session.ContextFleetIndex);
            Assert.AreEqual(-1, _session.ContextDetailItemIndex);
            Assert.AreSame(_secondFleet, _session.SelectedFleet);
            CollectionAssert.AreEqual(new ISceneNode[] { _secondFleet }, items);
        }

        [Test]
        public void CaptureContext_DetailItem_SelectsItemAndReturnsContextItems()
        {
            bool captured = _session.CaptureContext(_capitalShip);

            List<ISceneNode> items = _session.GetContextItems();

            Assert.IsTrue(captured);
            Assert.AreEqual(-1, _session.ContextFleetIndex);
            Assert.AreEqual(0, _session.ContextDetailItemIndex);
            CollectionAssert.AreEqual(new ISceneNode[] { _capitalShip }, items);
        }

        [Test]
        public void CaptureContext_InvalidTargets_ReturnFalse()
        {
            Assert.IsFalse(_session.CaptureContext(null));
            Assert.IsFalse(_session.CaptureContext(CreateFleet("missing", "Missing")));
            Assert.IsFalse(
                _session.CaptureContext(CreateCapitalShip("missing-ship", "Missing Ship"))
            );
            Assert.AreEqual(-1, _session.ContextFleetIndex);
            Assert.AreEqual(-1, _session.ContextDetailItemIndex);
        }

        [Test]
        public void PrepareDragSelection_SelectedFleet_PreservesSelectionForDrag()
        {
            bool canStartDrag = _session.PrepareDragSelection(_fleet);

            Assert.IsTrue(canStartDrag);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedFleetItems);
        }

        [Test]
        public void PrepareDragSelection_UnselectedFleet_SelectsFleetAndAllowsDrag()
        {
            bool canStartDrag = _session.PrepareDragSelection(_secondFleet);

            Assert.IsTrue(canStartDrag);
            Assert.AreSame(_secondFleet, _session.SelectedFleet);
            CollectionAssert.AreEqual(new[] { 1 }, _session.SelectedFleetItems);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems);
        }

        [Test]
        public void PrepareDragSelection_UnselectedDetail_SelectsItemAndAllowsDrag()
        {
            CapitalShip additionalShip = CreateCapitalShip("additional-ship", "Additional Ship");
            _fleet.AddTestChild(additionalShip);
            additionalShip.SetParent(_fleet);
            _session.Reconcile();

            bool canStartDrag = _session.PrepareDragSelection(additionalShip);

            Assert.IsTrue(canStartDrag);
            CollectionAssert.AreEqual(new[] { 1 }, _session.SelectedDetailItems);
            CollectionAssert.AreEqual(
                new ISceneNode[] { additionalShip },
                _session.GetContextItems()
            );
        }

        [Test]
        public void PrepareDragSelection_SelectedAndInvalidDetails_ReturnExpectedState()
        {
            bool selectedCanDrag = _session.PrepareDragSelection(_capitalShip);
            bool invalidCanDrag = _session.PrepareDragSelection(
                CreateCapitalShip("missing-ship", "Missing Ship")
            );

            Assert.IsTrue(selectedCanDrag);
            Assert.IsFalse(invalidCanDrag);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems);
        }

        [Test]
        public void SelectItem_Fleet_ChangesDisplayedFleetAndRequiredSelections()
        {
            bool selected = _session.SelectItem(_secondFleet);

            Assert.IsTrue(selected);
            Assert.AreSame(_secondFleet, _session.SelectedFleet);
            CollectionAssert.AreEqual(new[] { 1 }, _session.SelectedFleetItems);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems);
            Assert.AreSame(_secondCapitalShip, _session.DetailItems[0]);
        }

        [Test]
        public void SelectItem_ExpandedCapitalShip_FiltersDetailsToSelectedShip()
        {
            CapitalShip additionalShip = CreateCapitalShip("additional-ship", "Additional Ship");
            Officer additionalOfficer = new Officer
            {
                InstanceID = "additional-officer",
                DisplayName = "Additional Officer",
                OwnerInstanceID = "owner",
            };
            additionalShip.AddTestChild(additionalOfficer);
            _fleet.AddTestChild(additionalShip);
            _session.Reconcile();

            Assert.IsTrue(_session.ToggleFleetExpanded(0));
            Assert.IsTrue(_session.SelectTab(FleetWindowTab.Personnel));
            Assert.IsTrue(_session.SelectFleetListItem(_capitalShip));

            CollectionAssert.AreEqual(
                new ISceneNode[] { _officer, _specialForces },
                _session.DetailItems
            );
            CollectionAssert.AreEqual(new[] { 1 }, _session.SelectedFleetListItems);
            Assert.IsEmpty(_session.SelectedFleetItems);
        }

        [Test]
        public void SelectTab_ExpandedCapitalShipCapitalShips_SelectsEmptyTab()
        {
            Assert.IsTrue(_session.ToggleFleetExpanded(0));
            Assert.IsTrue(_session.SelectFleetListItem(_capitalShip));

            Assert.AreEqual(FleetWindowTab.Starfighters, _session.ActiveTab);
            Assert.IsFalse(_session.HasDetailItems(FleetWindowTab.CapitalShips));
            Assert.IsTrue(_session.SelectTab(FleetWindowTab.CapitalShips));
            Assert.AreEqual(FleetWindowTab.CapitalShips, _session.ActiveTab);
            Assert.IsEmpty(_session.DetailItems);
        }

        [Test]
        public void SelectFleetListItem_ToggledShipLeavesFleetSelected_PreservesCapitalShipTab()
        {
            SelectionModifierState modifiers = new SelectionModifierState(true, false);
            FleetWindowSession session = new FleetWindowSession(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), _planet, string.Empty),
                _window,
                () => modifiers
            );
            Assert.IsTrue(session.ToggleFleetExpanded(0));
            Assert.IsTrue(session.SelectFleetListItem(_capitalShip));
            Assert.IsTrue(session.SelectTab(FleetWindowTab.CapitalShips));

            Assert.IsTrue(session.SelectFleetListItem(_capitalShip));

            CollectionAssert.AreEqual(
                new ISceneNode[] { _fleet },
                session.SelectedFleetListSources
            );
            Assert.AreEqual(FleetWindowTab.CapitalShips, session.ActiveTab);
        }

        [Test]
        public void GetSelectedCapacity_ParentFleetAndExpandedShip_CountsCarrierOnce()
        {
            _capitalShip.StarfighterCapacity = 4;
            _capitalShip.RegimentCapacity = 3;
            SelectionModifierState modifiers = new SelectionModifierState(true, false);
            FleetWindowSession session = new FleetWindowSession(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), _planet, string.Empty),
                _window,
                () => modifiers
            );
            Assert.IsTrue(session.ToggleFleetExpanded(0));
            Assert.IsTrue(session.SelectFleetListItem(_capitalShip));
            CollectionAssert.AreEqual(
                new ISceneNode[] { _fleet, _capitalShip },
                session.SelectedFleetListSources
            );

            session.GetSelectedCapacity(
                FleetWindowTab.Starfighters,
                out int fighters,
                out int bays
            );
            session.GetSelectedCapacity(FleetWindowTab.Regiments, out int regiments, out int holds);

            Assert.AreEqual(1, fighters);
            Assert.AreEqual(4, bays);
            Assert.AreEqual(1, regiments);
            Assert.AreEqual(3, holds);
        }

        [Test]
        public void CaptureFleetListContext_ExpandedCapitalShip_DisablesCapitalShipTab()
        {
            Assert.IsTrue(_session.ToggleFleetExpanded(0));

            Assert.IsTrue(_session.CaptureFleetListContext(_capitalShip));

            Assert.AreEqual(FleetWindowTab.Starfighters, _session.ActiveTab);
            CollectionAssert.AreEqual(new ISceneNode[] { _starfighter }, _session.DetailItems);
        }

        [Test]
        public void SelectFleetListItem_MixedFactionModifierSelection_KeepsPlayerSideOnly()
        {
            SelectionModifierState modifiers = default;
            CapitalShip enemyShip = new CapitalShip
            {
                InstanceID = "enemy-ship",
                DisplayName = "Enemy Ship",
                OwnerInstanceID = "enemy",
            };
            GameFleet enemyFleet = new GameFleet(
                "enemy",
                "Enemy Fleet",
                new List<CapitalShip> { enemyShip }
            )
            {
                InstanceID = "enemy-fleet",
            };
            _planet.AddTestChild(enemyFleet);
            AttachFleetGraph(_planet, enemyFleet);
            FleetWindowSession session = new FleetWindowSession(
                new GalaxyMapPlanet(new GalaxyPlanetSector(), _planet, string.Empty),
                _window,
                () => modifiers,
                () => "owner"
            );

            modifiers = new SelectionModifierState(true, false);
            Assert.IsTrue(session.SelectFleetListItem(enemyFleet));

            CollectionAssert.AreEqual(
                new ISceneNode[] { _fleet },
                session.SelectedFleetListSources
            );

            modifiers = default;
            Assert.IsTrue(session.SelectFleetListItem(enemyFleet));
            CollectionAssert.AreEqual(
                new ISceneNode[] { enemyFleet },
                session.SelectedFleetListSources
            );

            modifiers = new SelectionModifierState(true, false);
            Assert.IsTrue(session.SelectFleetListItem(_fleet));
            CollectionAssert.AreEqual(
                new ISceneNode[] { _fleet },
                session.SelectedFleetListSources
            );
        }

        [Test]
        public void SelectItem_InvalidDetail_ReturnsFalseWithoutChangingSelection()
        {
            bool selected = _session.SelectItem(CreateCapitalShip("missing-ship", "Missing Ship"));

            Assert.IsFalse(selected);
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems);
        }

        [Test]
        public void SelectTab_ValidTab_RefreshesItemsAndRequiredSelection()
        {
            _session.CaptureContext(_capitalShip);
            _session.BeginRename(_capitalShip);

            bool selected = _session.SelectTab(FleetWindowTab.Personnel);

            Assert.IsTrue(selected);
            Assert.AreEqual(FleetWindowTab.Personnel, _session.ActiveTab);
            CollectionAssert.AreEqual(
                new ISceneNode[] { _officer, _specialForces },
                _session.DetailItems
            );
            CollectionAssert.AreEqual(new[] { 0 }, _session.SelectedDetailItems);
            Assert.AreEqual(-1, _session.ContextDetailItemIndex);
            Assert.IsNull(_session.RenameTarget);
        }

        [Test]
        public void SelectTab_CurrentOrUnsupportedTab_ReturnsFalse()
        {
            Assert.IsFalse(_session.SelectTab(FleetWindowTab.CapitalShips));
            Assert.IsFalse(_session.SelectTab((FleetWindowTab)99));
            Assert.AreEqual(FleetWindowTab.CapitalShips, _session.ActiveTab);
        }

        [TestCase(FleetWindowTab.Starfighters)]
        [TestCase(FleetWindowTab.Regiments)]
        [TestCase(FleetWindowTab.Personnel)]
        public void SelectTab_EmptyTab_SelectsTab(FleetWindowTab tab)
        {
            Assert.IsTrue(_session.SelectItem(_secondFleet));

            bool selected = _session.SelectTab(tab);

            Assert.IsTrue(selected);
            Assert.AreEqual(tab, _session.ActiveTab);
            Assert.IsEmpty(_session.DetailItems);
        }

        [Test]
        public void BeginRename_FleetAndCapitalShip_TracksCurrentVisualTarget()
        {
            bool fleetRename = _session.BeginRename(_secondFleet);

            Assert.IsTrue(fleetRename);
            Assert.AreSame(_secondFleet, _session.RenameTarget);
            Assert.AreEqual(1, _session.RenameFleetRowIndex);
            Assert.AreEqual(-1, _session.RenameDetailItemIndex);

            bool shipRename = _session.BeginRename(_capitalShip);

            Assert.IsTrue(shipRename);
            Assert.AreSame(_capitalShip, _session.RenameTarget);
            Assert.AreEqual(-1, _session.RenameFleetRowIndex);
            Assert.AreEqual(0, _session.RenameDetailItemIndex);
        }

        [Test]
        public void BeginRename_FleetAfterExpandedRows_TracksFlattenedRowIndex()
        {
            Assert.IsTrue(_session.ToggleFleetExpanded(0));

            Assert.IsTrue(_session.BeginRename(_secondFleet));

            Assert.AreEqual(2, _session.RenameFleetRowIndex);
            Assert.AreEqual(-1, _session.RenameDetailItemIndex);
        }

        [Test]
        public void BeginRename_ExpandedCapitalShipContext_TracksFleetListRow()
        {
            Assert.IsTrue(_session.ToggleFleetExpanded(0));
            Assert.IsTrue(_session.CaptureFleetListContext(_capitalShip));

            Assert.IsTrue(_session.BeginRename(_capitalShip));

            Assert.AreEqual(1, _session.RenameFleetRowIndex);
            Assert.AreEqual(-1, _session.RenameDetailItemIndex);
        }

        [Test]
        public void BeginRename_UnsupportedOrHiddenTarget_ReturnsFalse()
        {
            Assert.IsFalse(_session.BeginRename(_regiment));

            _session.SelectTab(FleetWindowTab.Starfighters);

            Assert.IsFalse(_session.BeginRename(_capitalShip));
            Assert.IsNull(_session.RenameTarget);
        }

        [Test]
        public void EndRename_ActiveTarget_ClearsRenameState()
        {
            _session.BeginRename(_fleet);

            _session.EndRename();

            Assert.IsNull(_session.RenameTarget);
            Assert.AreEqual(-1, _session.RenameFleetRowIndex);
            Assert.AreEqual(-1, _session.RenameDetailItemIndex);
        }

        [Test]
        public void ClearContext_ActiveTarget_PreservesSelectionAndClearsContext()
        {
            _session.CaptureContext(_secondFleet);

            _session.ClearContext();

            Assert.AreEqual(-1, _session.ContextFleetIndex);
            Assert.AreEqual(-1, _session.ContextDetailItemIndex);
            Assert.AreSame(_secondFleet, _session.SelectedFleet);
            CollectionAssert.AreEqual(new[] { 1 }, _session.SelectedFleetItems);
            Assert.IsEmpty(_session.GetContextItems());
        }

        [Test]
        public void HasDetailItems_Tab_ReturnsSelectedFleetContentAvailability()
        {
            Assert.IsTrue(_session.HasDetailItems(FleetWindowTab.CapitalShips));
            Assert.IsTrue(_session.HasDetailItems(FleetWindowTab.Starfighters));
            Assert.IsTrue(_session.HasDetailItems(FleetWindowTab.Regiments));
            Assert.IsTrue(_session.HasDetailItems(FleetWindowTab.Personnel));
            Assert.IsFalse(_session.HasDetailItems((FleetWindowTab)99));

            _session.SelectItem(_secondFleet);

            Assert.IsTrue(_session.HasDetailItems(FleetWindowTab.CapitalShips));
            Assert.IsFalse(_session.HasDetailItems(FleetWindowTab.Starfighters));
            Assert.IsFalse(_session.HasDetailItems(FleetWindowTab.Regiments));
            Assert.IsFalse(_session.HasDetailItems(FleetWindowTab.Personnel));
        }

        /// <summary>
        /// Creates capital ship.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="displayName">The display name.</param>
        /// <returns>The created capital ship.</returns>
        private static CapitalShip CreateCapitalShip(string instanceId, string displayName)
        {
            return new CapitalShip
            {
                InstanceID = instanceId,
                DisplayName = displayName,
                OwnerInstanceID = "owner",
            };
        }

        /// <summary>
        /// Creates a ship with roles and a predictable combat value.
        /// </summary>
        /// <param name="instanceId">The ship's identity and name.</param>
        /// <param name="hull">The ship's maximum hull strength.</param>
        /// <param name="roles">The ship's assigned roles.</param>
        /// <returns>The configured ship.</returns>
        private static CapitalShip CreateRoleShip(
            string instanceId,
            int hull,
            params CapitalShipRole[] roles
        )
        {
            CapitalShip ship = CreateCapitalShip(instanceId, instanceId);
            ship.Roles = roles.ToList();
            ship.MaxHullStrength = hull;
            ship.CurrentHullStrength = hull;
            ship.SetPrimaryWeaponStrength(
                HardpointWeaponType.Turbolaser,
                TacticalWeaponArc.Forward,
                100
            );
            return ship;
        }

        /// <summary>
        /// Creates fleet.
        /// </summary>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="displayName">The display name.</param>
        /// <param name="ships">The ships.</param>
        /// <returns>The created fleet.</returns>
        private static GameFleet CreateFleet(
            string instanceId,
            string displayName,
            params CapitalShip[] ships
        )
        {
            return new GameFleet("owner", displayName, ships.ToList()) { InstanceID = instanceId };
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
