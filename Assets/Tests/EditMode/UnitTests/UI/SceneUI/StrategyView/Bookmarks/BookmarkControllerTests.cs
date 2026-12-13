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
        public void BuildRenderData_EmptyFacilityOrDefenseWindow_UsesPlanetOwnerArtwork(
            PlanetIcon icon
        )
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Balmorra");
            planet.Planet.OwnerInstanceID = _opposingFactionId;
            StrategyBookmarkIcons icons = _uiContext
                .GetTheme(_opposingFactionId)
                .StrategyBookmarkIcons;
            string path =
                icon == PlanetIcon.Facility ? icons.FacilityImagePath : icons.DefenseImagePath;

            _controller.TryAdd(icon, 10, 20, planet);

            AssertFirstBookmarkTexture(_uiContext.GetTexture(path));
        }

        [Test]
        public void BuildRenderData_SavedFleetBookmarkWithoutFleets_UsesPlanetOwnerArtwork()
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Balmorra");
            planet.Planet.OwnerInstanceID = _opposingFactionId;
            _controller.ResetSession(
                new List<BookmarkedItem>
                {
                    new BookmarkedItem
                    {
                        SlotIndex = 0,
                        TargetInstanceID = planet.Planet.InstanceID,
                        ItemTypeID = nameof(PlanetIcon.Fleet),
                    },
                }
            );

            _controller.ReconcilePlanets(new[] { new GalaxyMapSector(null, new[] { planet }) });

            AssertFirstBookmarkTexture(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(_opposingFactionId).StrategyBookmarkIcons.FleetImagePath
                )
            );
        }

        [TestCase(true, _playerFactionId)]
        [TestCase(false, _opposingFactionId)]
        public void BuildRenderData_PresentFleets_PrefersPlayerFleetThenOpposingFleet(
            bool playerFleetActive,
            string expectedFactionId
        )
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Balmorra");
            planet.Planet.OwnerInstanceID = _playerFactionId;
            AddFleet(planet.Planet, _opposingFactionId);
            AddFleet(planet.Planet, _playerFactionId).IsEnabled = playerFleetActive;

            _controller.TryAdd(PlanetIcon.Fleet, 10, 20, planet);

            AssertFirstBookmarkTexture(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(expectedFactionId).StrategyBookmarkIcons.FleetImagePath
                )
            );
        }

        [TestCase(true, _opposingFactionId)]
        [TestCase(false, _playerFactionId)]
        public void BuildRenderData_AssignedMissionParticipants_PrefersOpposingThenPlayerArtwork(
            bool includeOpposingMission,
            string expectedFactionId
        )
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Balmorra");
            planet.Planet.OwnerInstanceID = _opposingFactionId;
            Mission playerMission = AddMission(planet.Planet, _playerFactionId);
            Officer participant = new Officer { OwnerInstanceID = _playerFactionId };
            participant.SetParent(playerMission);
            playerMission.AddChild(participant);
            if (includeOpposingMission)
            {
                Mission opposingMission = AddMission(planet.Planet, _opposingFactionId);
                Officer decoy = new Officer { OwnerInstanceID = _opposingFactionId };
                decoy.SetParent(opposingMission);
                opposingMission.AddDecoyParticipant(decoy);
            }

            _controller.TryAdd(PlanetIcon.Mission, 10, 20, planet);

            AssertFirstBookmarkTexture(
                _uiContext.GetTexture(
                    _uiContext.GetTheme(expectedFactionId).StrategyBookmarkIcons.MissionImagePath
                )
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BuildRenderData_MissionWithoutActiveAssignments_UsesNeutralArtwork(
            bool participantAssigned
        )
        {
            GalaxyMapPlanet planet = CreatePlanet("planet-1", "Balmorra");
            planet.Planet.OwnerInstanceID = _opposingFactionId;
            Mission mission = AddMission(planet.Planet, _opposingFactionId);
            Officer participant = new Officer
            {
                OwnerInstanceID = _opposingFactionId,
                IsEnabled = !participantAssigned,
            };
            participant.SetParent(participantAssigned ? mission : (ISceneNode)planet.Planet);
            mission.AddChild(participant);

            _controller.TryAdd(PlanetIcon.Mission, 10, 20, planet);

            AssertFirstBookmarkTexture(
                _uiContext.GetSmoothTexture(
                    _uiContext.GetTheme(null).StrategyBookmarkIcons.MissionImagePath
                )
            );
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
        /// Adds a fleet owned by the given faction to the test planet.
        /// </summary>
        /// <param name="planet">The planet hosting the fleet.</param>
        /// <param name="factionId">The fleet owner.</param>
        /// <returns>The added fleet.</returns>
        private static GameFleet AddFleet(Planet planet, string factionId)
        {
            GameFleet fleet = new GameFleet
            {
                InstanceID = $"fleet-{factionId}",
                OwnerInstanceID = factionId,
            };
            fleet.SetParent(planet);
            planet.AddChild(fleet);
            return fleet;
        }

        /// <summary>
        /// Adds an empty mission for the given faction at the test planet.
        /// </summary>
        /// <param name="planet">The mission planet.</param>
        /// <param name="factionId">The mission owner.</param>
        /// <returns>The added mission.</returns>
        private static Mission AddMission(Planet planet, string factionId)
        {
            Mission mission = new DiplomacyMission
            {
                InstanceID = $"mission-{factionId}",
                OwnerInstanceID = factionId,
            };
            mission.SetParent(planet);
            planet.AddChild(mission);
            return mission;
        }

        /// <summary>
        /// Checks the rendered artwork of the first bookmark slot.
        /// </summary>
        /// <param name="expected">The expected artwork texture.</param>
        private void AssertFirstBookmarkTexture(Texture2D expected)
        {
            Assert.That(expected, Is.Not.Null);
            Assert.That(_controller.BuildRenderData()[0].IconTexture, Is.SameAs(expected));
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
    }
}
