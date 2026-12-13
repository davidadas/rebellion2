using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.UIState;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;
using GameFleet = Rebellion.Game.Units.Fleet;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Bookmarks
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class BookmarkControllerTests
    {
        private const string _playerFactionId = "FNALL1";
        private const string _opposingFactionId = "FNEMP1";

        private BookmarkController _controller;
        private UIStateSection _state;
        private UIContext _uiContext;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions()
                .Add(new Faction { InstanceID = _playerFactionId, DisplayName = "Alliance" });
            game.GetFactions()
                .Add(new Faction { InstanceID = _opposingFactionId, DisplayName = "Empire" });
            game.Summary.PlayerFactionID = _playerFactionId;
            game.SetFactionController(_playerFactionId, "PLAYER1", PlayerControllerType.Human);
            _uiContext = TestContent.CreateUIContext(
                game,
                TestContent.CreateThemeLibrary(),
                new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>())
            );
            _state = new UIStateSection { SectionID = "Strategy" };
            _controller = new BookmarkController(_uiContext, _state.BookmarkedItems);
        }

        [Test]
        public void Constructor_NullContext_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new BookmarkController(null, _state.BookmarkedItems)
            );
        }

        [Test]
        public void Constructor_NullSavedBookmarks_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new BookmarkController(_uiContext, null));
        }

        [Test]
        public void BuildRenderData_EmptyController_ReturnsInactiveAuthoredSlots()
        {
            int expectedCount = _uiContext
                .GetPlayerFactionTheme()
                .StrategyBookmarkLayout.GetSlotCount();

            IReadOnlyList<BookmarkRenderData> data = _controller.BuildRenderData();

            Assert.AreEqual(expectedCount, data.Count);
            Assert.That(data, Has.All.Matches<BookmarkRenderData>(item => !item.Active));
            Assert.That(
                data,
                Has.All.Matches<BookmarkRenderData>(item => item.Label == string.Empty)
            );
            Assert.That(
                data,
                Has.All.Matches<BookmarkRenderData>(item => item.IconTexture == null)
            );
        }

        [TestCase(PlanetIcon.Facility)]
        [TestCase(PlanetIcon.Defense)]
        [TestCase(PlanetIcon.Fleet)]
        [TestCase(PlanetIcon.Mission)]
        public void BuildRenderData_VisiblePlanetMarker_UsesTheSameArtworkWithAContentCrop(
            PlanetIcon icon
        )
        {
            GalaxyMapPlanet mapPlanet = CreatePlanet("planet-1", "Balmorra");
            Planet planet = mapPlanet.Planet;
            planet.OwnerInstanceID = _playerFactionId;
            planet.IsColonized = true;
            planet.EnergyCapacity = 10;
            ISceneNode[] children =
            {
                new Building
                {
                    InstanceID = "mine",
                    OwnerInstanceID = _playerFactionId,
                    BuildingType = BuildingType.Mine,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                new Officer { InstanceID = "officer", OwnerInstanceID = _playerFactionId },
                new GameFleet { InstanceID = "player-fleet", OwnerInstanceID = _playerFactionId },
                new GameFleet
                {
                    InstanceID = "opposing-fleet",
                    OwnerInstanceID = _opposingFactionId,
                },
                CreateAssignedMission(_playerFactionId),
                CreateAssignedMission(_opposingFactionId),
            };
            foreach (ISceneNode child in children)
            {
                child.SetParent(planet);
                planet.AddChild(child);
            }

            GalaxyMapSector sector = new GalaxyMapSector(
                new Rebellion.Game.Galaxy.PlanetSector { InstanceID = "sector" },
                new[] { mapPlanet }
            );
            PlanetSectorPlanetRenderData planetData = new PlanetSectorWindowProjector(() =>
                _uiContext
            )
                .CreateRenderData(sector, null, PlanetIcon.None, null, PlanetIcon.None)
                .Planets.Single();
            Texture2D marker = icon switch
            {
                PlanetIcon.Facility => planetData.FacilityTexture,
                PlanetIcon.Defense => planetData.DefenseTexture,
                PlanetIcon.Fleet => planetData.FleetTexture,
                PlanetIcon.Mission => planetData.MissionTexture,
                _ => throw new ArgumentOutOfRangeException(nameof(icon)),
            };

            Assert.IsTrue(_controller.TryAdd(icon, 10, 20, mapPlanet));
            BookmarkRenderData bookmark = _controller.BuildRenderData()[0];

            Assert.IsNotNull(marker);
            Assert.AreSame(marker, bookmark.IconTexture);
            Assert.AreEqual(_uiContext.GetTextureContentBounds(marker), bookmark.IconContentBounds);
        }

        [TestCase(PlanetIcon.Facility, _opposingFactionId)]
        [TestCase(PlanetIcon.Facility, null)]
        [TestCase(PlanetIcon.Defense, _opposingFactionId)]
        [TestCase(PlanetIcon.Defense, null)]
        [TestCase(PlanetIcon.Fleet, _opposingFactionId)]
        public void BuildRenderData_EmptyPlanetWindow_UsesThePlanetOwnersMarker(
            PlanetIcon icon,
            string ownerId
        )
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Balmorra");
            planet.Planet.OwnerInstanceID = ownerId;
            PlanetOverlayIcons icons = _uiContext
                .GetTheme(ownerId)
                .PlanetOverlayTheme.PlanetOverlayIcons;
            string path = icon switch
            {
                PlanetIcon.Facility => icons.Buildings.NormalImagePath,
                PlanetIcon.Defense => icons.Defenses.NormalImagePath,
                PlanetIcon.Fleet => icons.Fleets.NormalImagePath,
                _ => throw new ArgumentOutOfRangeException(nameof(icon)),
            };

            _controller.TryAdd(icon, 10, 20, planet);

            Assert.AreSame(
                _uiContext.GetSmoothTexture(path),
                _controller.BuildRenderData()[0].IconTexture
            );
        }

        [Test]
        public void BuildRenderData_MixedMissionsOnOpposingPlanet_UsesOpposingArtwork()
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Balmorra");
            planet.Planet.OwnerInstanceID = _opposingFactionId;
            planet.Planet.AddTestChild(CreateAssignedMission(_playerFactionId));
            planet.Planet.AddTestChild(CreateAssignedMission(_opposingFactionId));
            string path = _uiContext
                .GetTheme(_opposingFactionId)
                .PlanetOverlayTheme.PlanetOverlayIcons.Missions.NormalImagePath;
            _controller.TryAdd(PlanetIcon.Mission, 10, 20, planet);

            Assert.AreSame(
                _uiContext.GetSmoothTexture(path),
                _controller.BuildRenderData()[0].IconTexture
            );
        }

        [Test]
        public void BuildRenderData_UnassignedDecoy_UsesNeutralMissionArtwork()
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Balmorra");
            planet.Planet.OwnerInstanceID = _opposingFactionId;
            DiplomacyMission mission = new()
            {
                InstanceID = "mission",
                OwnerInstanceID = _opposingFactionId,
            };
            Officer decoy = new() { InstanceID = "decoy", OwnerInstanceID = _opposingFactionId };
            decoy.SetParent(planet.Planet);
            planet.Planet.AddTestChild(decoy);
            mission.AddDecoyParticipant(decoy);
            planet.Planet.AddTestChild(mission);
            string path = _uiContext.GetTheme(null).StrategyBookmarkIcons.MissionImagePath;
            _controller.TryAdd(PlanetIcon.Mission, 10, 20, planet);

            Assert.AreSame(
                _uiContext.GetSmoothTexture(path),
                _controller.BuildRenderData()[0].IconTexture
            );
        }

        [TestCase(PlanetIcon.Facility)]
        [TestCase(PlanetIcon.Defense)]
        [TestCase(PlanetIcon.Fleet)]
        public void BuildRenderData_UnknownFaction_KeepsTheBookmarkUsable(PlanetIcon icon)
        {
            const string unknownFactionId = "missing-faction";
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Balmorra");
            planet.Planet.OwnerInstanceID = unknownFactionId;
            if (icon == PlanetIcon.Fleet)
            {
                planet.Planet.OwnerInstanceID = _playerFactionId;
                planet.Planet.AddTestChild(new GameFleet(unknownFactionId, "Fleet"));
            }
            _controller.TryAdd(icon, 10, 20, planet);

            BookmarkRenderData bookmark = _controller.BuildRenderData()[0];

            Assert.IsTrue(bookmark.Active);
            Assert.AreEqual("Balmorra", bookmark.Label);
            Assert.IsNull(bookmark.IconTexture);
        }

        [Test]
        public void TryAdd_InvalidBookmark_RejectsWithoutConsumingSlot()
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Coruscant");

            bool nullPlanetAccepted = _controller.TryAdd(PlanetIcon.Fleet, 10, 20, null);
            bool emptyIconAccepted = _controller.TryAdd(PlanetIcon.None, 10, 20, planet);

            Assert.IsFalse(nullPlanetAccepted);
            Assert.IsFalse(emptyIconAccepted);
            Assert.That(
                _controller.BuildRenderData(),
                Has.All.Matches<BookmarkRenderData>(item => !item.Active)
            );
        }

        [Test]
        public void TryAdd_AvailableSlot_ProjectsBookmarkIntoFirstSlot()
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Coruscant");

            bool accepted = _controller.TryAdd(PlanetIcon.Fleet, 10, 20, planet);
            IReadOnlyList<BookmarkRenderData> data = _controller.BuildRenderData();

            Assert.IsTrue(accepted);
            Assert.IsTrue(data[0].Active);
            Assert.AreEqual("Coruscant", data[0].Label);
            Assert.AreSame(
                _uiContext.GetSmoothTexture(
                    _uiContext.GetTheme(null).StrategyBookmarkIcons.FleetImagePath
                ),
                data[0].IconTexture
            );
            Assert.That(data, Has.Exactly(1).Matches<BookmarkRenderData>(item => item.Active));
            Assert.AreEqual("planet-1", _state.BookmarkedItems.Single().TargetInstanceID);
            Assert.AreEqual("Fleet", _state.BookmarkedItems.Single().ItemTypeID);
            Assert.AreEqual(10, _state.BookmarkedItems.Single().X);
            Assert.AreEqual(20, _state.BookmarkedItems.Single().Y);
        }

        [Test]
        public void TryAdd_FullController_RejectsAdditionalBookmark()
        {
            int slotCount = _controller.BuildRenderData().Count;
            for (int index = 0; index < slotCount; index++)
            {
                Assert.IsTrue(
                    _controller.TryAdd(
                        PlanetIcon.Fleet,
                        index,
                        index,
                        CreatePlanet($"planet-{index}", $"Planet {index}")
                    )
                );
            }

            bool accepted = _controller.TryAdd(
                PlanetIcon.Fleet,
                100,
                100,
                CreatePlanet("overflow", "Overflow")
            );

            Assert.IsFalse(accepted);
            Assert.That(
                _controller.BuildRenderData(),
                Has.All.Matches<BookmarkRenderData>(item => item.Active)
            );
        }

        [Test]
        public void TryTake_ValidOccupiedIndex_RemovesAndReturnsBookmark()
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Coruscant");
            _controller.TryAdd(PlanetIcon.Mission, 15, 25, planet);

            bool taken = _controller.TryTake(0, out BookmarkEntry bookmark);

            Assert.IsTrue(taken);
            Assert.AreSame(planet, bookmark.Planet);
            Assert.AreEqual(PlanetIcon.Mission, bookmark.Icon);
            Assert.AreEqual(15, bookmark.X);
            Assert.AreEqual(25, bookmark.Y);
            Assert.IsFalse(_controller.BuildRenderData()[0].Active);
            Assert.IsEmpty(_state.BookmarkedItems);
        }

        [TestCase(-1)]
        [TestCase(int.MaxValue)]
        [TestCase(0)]
        public void TryTake_InvalidOrEmptyIndex_ReturnsFalse(int index)
        {
            bool taken = _controller.TryTake(index, out BookmarkEntry bookmark);

            Assert.IsFalse(taken);
            Assert.IsNull(bookmark);
        }

        [Test]
        public void Take_MatchingPlanetAndIcon_RemovesOnlyMatchingBookmark()
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Coruscant");
            _controller.TryAdd(PlanetIcon.Fleet, 10, 20, planet);
            _controller.TryAdd(PlanetIcon.Mission, 30, 40, planet);

            BookmarkEntry taken = _controller.Take(planet, PlanetIcon.Mission);

            Assert.IsNotNull(taken);
            Assert.AreEqual(PlanetIcon.Mission, taken.Icon);
            Assert.IsTrue(_controller.BuildRenderData()[0].Active);
            Assert.IsFalse(_controller.BuildRenderData()[1].Active);
        }

        [Test]
        public void Take_MissingBookmark_ReturnsNullWithoutMutation()
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Coruscant");
            _controller.TryAdd(PlanetIcon.Fleet, 10, 20, planet);

            BookmarkEntry taken = _controller.Take(planet, PlanetIcon.Defense);

            Assert.IsNull(taken);
            Assert.IsTrue(_controller.BuildRenderData()[0].Active);
        }

        [Test]
        public void ReconcilePlanets_MatchingPersistentID_ReplacesStaleProjection()
        {
            GalaxyMapPlanet original = CreatePlanet("planet-1", "Old Coruscant");
            GalaxyMapPlanet replacement = CreatePlanet("planet-1", "Coruscant");
            GalaxyMapSector sector = new GalaxyMapSector(null, new[] { replacement });
            _controller.TryAdd(PlanetIcon.Fleet, 10, 20, original);

            _controller.ReconcilePlanets(new[] { sector });
            _controller.TryTake(0, out BookmarkEntry bookmark);

            Assert.AreSame(replacement, bookmark.Planet);
            Assert.AreEqual("Coruscant", bookmark.Planet.Planet.GetDisplayName());
        }

        [Test]
        public void ReconcilePlanets_NullSectors_PreservesCurrentProjection()
        {
            GalaxyMapPlanet original = CreatePlanet("planet-1", "Coruscant");
            _controller.TryAdd(PlanetIcon.Fleet, 10, 20, original);

            _controller.ReconcilePlanets(null);
            _controller.TryTake(0, out BookmarkEntry bookmark);

            Assert.AreSame(original, bookmark.Planet);
        }

        [Test]
        public void ResetSession_ReplacementBookmarks_ProjectsReplacementState()
        {
            List<BookmarkedItem> replacement = new List<BookmarkedItem>
            {
                new BookmarkedItem
                {
                    SlotIndex = 1,
                    TargetInstanceID = "planet-2",
                    ItemTypeID = "Mission",
                    X = 45,
                    Y = 55,
                },
            };
            GalaxyMapPlanet planet = CreatePlanet("planet-2", "Corellia");

            _controller.ResetSession(replacement);
            _controller.ReconcilePlanets(new[] { new GalaxyMapSector(null, new[] { planet }) });

            Assert.IsFalse(_controller.BuildRenderData()[0].Active);
            Assert.IsTrue(_controller.BuildRenderData()[1].Active);
            Assert.AreEqual("Corellia", _controller.BuildRenderData()[1].Label);
            Assert.IsTrue(_controller.TryTake(1, out BookmarkEntry bookmark));
            Assert.AreEqual(45, bookmark.X);
            Assert.AreEqual(55, bookmark.Y);
        }

        /// <summary>
        /// Creates a galaxy-map planet with the requested identity and label.
        /// </summary>
        /// <param name="instanceId">The planet instance identifier.</param>
        /// <param name="displayName">The displayed planet name.</param>
        /// <returns>The created galaxy-map planet.</returns>
        private static GalaxyMapPlanet CreatePlanet(string instanceId, string displayName)
        {
            Planet planet = new Planet { InstanceID = instanceId, DisplayName = displayName };
            return new GalaxyMapPlanet(null, planet, string.Empty);
        }

        /// <summary>
        /// Creates a diplomacy mission with an officer assigned to it.
        /// </summary>
        /// <param name="factionId">The officer and mission faction.</param>
        /// <returns>The populated mission.</returns>
        private static DiplomacyMission CreateAssignedMission(string factionId)
        {
            DiplomacyMission mission = new()
            {
                InstanceID = factionId + "-mission",
                OwnerInstanceID = factionId,
            };
            Officer officer = new()
            {
                InstanceID = factionId + "-officer",
                OwnerInstanceID = factionId,
            };
            officer.SetParent(mission);
            mission.AddChild(officer);
            return mission;
        }
    }
}
