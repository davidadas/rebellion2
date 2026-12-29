using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay.Scripting;
using Rebellion.Util.Serialization;
using UnityEngine;

namespace Rebellion.Tests.UI.Runtime
{
    [TestFixture]
    public class UIContextTests
    {
        private const string _playerFactionId = "FNALL1";

        private UIContext _context;
        private EncyclopediaCatalog _encyclopediaCatalog;
        private GameRoot _game;
        private FactionThemeLibrary _themeLibrary;
        private ContentAssets _assets;
        private string _directory;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = CreateGame(_playerFactionId);
            _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            WriteFixtureTextures();
            _assets = new ContentAssets(new ContentFileResolver(_directory, _directory));
            _themeLibrary = new FactionThemeLibrary(
                new FactionThemes
                {
                    new FactionTheme
                    {
                        MissionIcons = new MissionIconSetTheme
                        {
                            Icons =
                            {
                                new MissionIconTheme
                                {
                                    Key = MissionIconKeys.ResearchFacilityDesign,
                                    LargeImagePath = "Pack/neutral-research",
                                    SmallImagePath = "Pack/neutral-research-small",
                                },
                                new MissionIconTheme
                                {
                                    Key = MissionIconKeys.Diplomacy,
                                    LargeImagePath = "Pack/default-diplomacy",
                                    SmallImagePath = "Pack/default-diplomacy-small",
                                },
                            },
                        },
                    },
                    new FactionTheme
                    {
                        FactionInstanceID = _playerFactionId,
                        FactionPrimaryColorHex = "9B34B0",
                        MissionIcons = new MissionIconSetTheme
                        {
                            Icons =
                            {
                                new MissionIconTheme
                                {
                                    Key = MissionIconKeys.Diplomacy,
                                    LargeImagePath = "Pack/alliance-diplomacy",
                                    SmallImagePath = "Pack/missing-diplomacy-small",
                                },
                                new MissionIconTheme
                                {
                                    Key = MissionIconKeys.ResearchFacilityDesign,
                                    LargeImagePath = "Pack/alliance-research",
                                },
                            },
                        },
                        ConfirmDialogTheme = new ConfirmDialogTheme
                        {
                            BackgroundImagePath = "Pack/confirmation",
                        },
                        GalaxyBackground = new GalaxyBackground
                        {
                            DestroyedPlanetIconPath = "Pack/destroyed-planet",
                        },
                    },
                    new FactionTheme
                    {
                        FactionInstanceID = "FNEMP1",
                        MissionIcons = new MissionIconSetTheme
                        {
                            Icons =
                            {
                                new MissionIconTheme
                                {
                                    Key = MissionIconKeys.ResearchFacilityDesign,
                                    SmallImagePath = "Pack/empire-research-small",
                                },
                            },
                        },
                    },
                }
            );
            _encyclopediaCatalog = new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>());
            _context = new UIContext(
                _game,
                _themeLibrary,
                _encyclopediaCatalog,
                _assets.GetTexture,
                null,
                _assets.GetSmoothTexture
            );
        }

        /// <summary>
        /// Disposes the content assets and removes the fixture images.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _assets?.Dispose();
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Test]
        public void ReplaceGame_AuthoredArrivalEntry_RemainsPrivateToReceivingFactionAfterTransferAndReload()
        {
            Officer pilot = new()
            {
                InstanceID = "pilot",
                TypeID = "T",
                OwnerInstanceID = _playerFactionId,
            };
            EncyclopediaEntries entries = new()
            {
                new EncyclopediaEntry
                {
                    TypeID = "T",
                    Category = EncyclopediaEntryCategory.Personnel,
                    DisplayName = "Secret",
                },
            };
            EncyclopediaCatalog pack = new EncyclopediaCatalogBuilder().Build(
                entries,
                null,
                null,
                null,
                null,
                null,
                null,
                Array.Empty<Officer>(),
                arrivalOfficers: new[] { pilot }
            );
            _game.GetFactions().Add(new Faction { InstanceID = "FNEMP1" });
            UIContext ui = new(_game, _themeLibrary, pack, _assets.GetTexture);
            Assert.That(ui.EncyclopediaCatalog.FindEntry("T", "FNEMP1"), Is.Null);
            Assert.That(ui.EncyclopediaCatalog.GetRows(null, _playerFactionId), Is.Empty);
            PlanetSector sector = new() { InstanceID = "sector" };
            _game.AttachNode(sector, _game.Galaxy);
            _game.AttachNode(
                new Planet { InstanceID = "planet", OwnerInstanceID = _playerFactionId },
                sector
            );
            new GameActionCommands(_game, _game.Random).Execute(
                new[]
                {
                    new AddOfficerAction { Officer = pilot, PlanetInstanceID = "planet" },
                },
                null
            );
            Assert.That(
                ui.EncyclopediaCatalog.FindEntry("T", _playerFactionId).DisplayName,
                Is.EqualTo("Secret")
            );
            _game.ChangeOwnership(_game.GetSceneNodeByInstanceID<Officer>("pilot"), "FNEMP1");
            Assert.That(ui.EncyclopediaCatalog.FindEntry("T", "FNEMP1"), Is.Null);
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(_game)
            );
            restored.SetConfig(TestConfig.Create());
            restored.RebuildSceneState();
            ui.ReplaceGame(restored);
            Assert.That(ui.EncyclopediaCatalog.FindEntry("T", _playerFactionId), Is.Not.Null);
            Assert.That(ui.EncyclopediaCatalog.FindEntry("T", "FNEMP1"), Is.Null);
            ui.ReplaceGame(CreateGame(_playerFactionId));
            Assert.That(ui.EncyclopediaCatalog.Count, Is.Zero);
        }

        [Test]
        public void ReplaceGame_BranchingArrival_ShowsOnlyTheOfficerWhoJoinedInThatSave()
        {
            PlanetSector sector = new() { InstanceID = "sector" };
            Planet planet = new() { InstanceID = "planet", OwnerInstanceID = _playerFactionId };
            _game.AttachNode(sector, _game.Galaxy);
            _game.AttachNode(planet, sector);
            RandomOutcome Outcome(string id) =>
                new()
                {
                    Actions =
                    {
                        new AddOfficerAction
                        {
                            PlanetInstanceID = planet.InstanceID,
                            Officer = new Officer
                            {
                                InstanceID = id,
                                TypeID = id,
                                OwnerInstanceID = _playerFactionId,
                                DisplayName = id,
                                EncyclopediaDescription = "An officer.",
                            },
                        },
                    },
                };

            RollOutcomeAction roll = new() { Outcomes = { Outcome("east"), Outcome("west") } };
            Assert.That(_context.EncyclopediaCatalog.Count, Is.Zero);
            new GameActionCommands(_game, _game.Random).Execute(new[] { roll }, null);
            string joined = _game.RegisteredOfficers.Single().InstanceID;
            string absent = joined == "east" ? "west" : "east";
            Assert.That(
                _context.EncyclopediaCatalog.FindEntry(joined, _playerFactionId),
                Is.Not.Null
            );
            Assert.That(_context.EncyclopediaCatalog.FindEntry(absent, _playerFactionId), Is.Null);
            Assert.That(_context.EncyclopediaCatalog.FindEntry(joined, "other"), Is.Null);

            string save = SerializationHelper.Serialize(_game);
            _context.ReplaceGame(CreateGame(_playerFactionId));
            Assert.That(_context.EncyclopediaCatalog.FindEntry(joined, _playerFactionId), Is.Null);
            Assert.That(_context.EncyclopediaCatalog.GetRows(null, _playerFactionId), Is.Empty);

            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(save);
            restored.SetConfig(TestConfig.Create());
            restored.RebuildSceneState();
            _context.ReplaceGame(restored);
            Assert.That(
                _context.EncyclopediaCatalog.FindEntry(joined, _playerFactionId),
                Is.Not.Null
            );
            Assert.That(
                _context.EncyclopediaCatalog.GetRows(null, _playerFactionId).Single().TypeID,
                Is.EqualTo(joined)
            );
        }

        [Test]
        public void EncyclopediaCatalog_OfficerWithoutTypeOrEntry_SkipsOfficer()
        {
            Planet planet = new() { InstanceID = "planet", OwnerInstanceID = _playerFactionId };
            _game.AttachNode(
                new Officer { InstanceID = "pilot", OwnerInstanceID = _playerFactionId },
                planet
            );
            Assert.That(_context.EncyclopediaCatalog.Count, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EncyclopediaCatalog_AfterTraining_UpdatesArtworkAndPreservesAuthoredContent(
            bool arrival
        )
        {
            Officer officer = new()
            {
                InstanceID = "pilot",
                TypeID = "pilot-type",
                OwnerInstanceID = _playerFactionId,
                EncyclopediaImagePath = "Pack/original",
                BackgroundImagePath = "Pack/original-background",
                IsForceSensitive = true,
                IsForceEligible = true,
                ForceValue = 0,
            };
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceStudent,
                new OfficerImageSet
                {
                    EncyclopediaImagePath = "Pack/missing-jedi",
                    BackgroundImagePath = "Pack/missing-jedi-background",
                }
            );
            EncyclopediaEntries authored = new()
            {
                new EncyclopediaEntry
                {
                    TypeID = officer.TypeID,
                    Category = EncyclopediaEntryCategory.Personnel,
                    DisplayName = "Authored name",
                    Description = "Authored description",
                    ImagePath = "Pack/authored",
                    BackgroundImagePath = "Pack/authored-background",
                },
            };
            EncyclopediaCatalog pack = new EncyclopediaCatalogBuilder().Build(
                authored,
                null,
                null,
                null,
                null,
                null,
                null,
                Array.Empty<Officer>(),
                arrivalOfficers: arrival ? new[] { officer } : null
            );
            PlanetSector sector = new() { InstanceID = "sector" };
            Planet planet = new() { InstanceID = "planet", OwnerInstanceID = _playerFactionId };
            _game.AttachNode(sector, _game.Galaxy);
            _game.AttachNode(planet, sector);
            _game.AttachNode(officer, planet);
            UIContext ui = new(_game, _themeLibrary, pack, _assets.GetTexture);
            Assert.That(
                ui.EncyclopediaCatalog.FindEntry(officer.TypeID, _playerFactionId),
                Is.Not.Null
            );

            officer.ForceValue = 80;
            EncyclopediaEntry entry = ui.EncyclopediaCatalog.FindEntry(
                officer.TypeID,
                _playerFactionId
            );
            Assert.That(entry.ImagePath, Is.EqualTo("Pack/missing-jedi"));
            Assert.That(entry.BackgroundImagePath, Is.EqualTo("Pack/missing-jedi-background"));
            Assert.That(entry.ImageFallbackPath, Is.EqualTo("Pack/original"));
            Assert.That(entry.BackgroundFallbackPath, Is.EqualTo("Pack/original-background"));
            Assert.That(entry.DisplayName, Is.EqualTo("Authored name"));
            Assert.That(entry.Description, Is.EqualTo("Authored description"));
            if (arrival)
                Assert.That(ui.EncyclopediaCatalog.FindEntry(officer.TypeID, "other"), Is.Null);
        }

        [Test]
        public void Constructor_NullDependency_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new UIContext(null, _themeLibrary, _encyclopediaCatalog, _assets.GetTexture)
            );
            Assert.Throws<ArgumentNullException>(() =>
                new UIContext(_game, null, _encyclopediaCatalog, _assets.GetTexture)
            );
            Assert.Throws<ArgumentNullException>(() =>
                new UIContext(_game, _themeLibrary, null, _assets.GetTexture)
            );
            Assert.Throws<ArgumentNullException>(() =>
                new UIContext(_game, _themeLibrary, _encyclopediaCatalog, null)
            );
        }

        [Test]
        public void Properties_ConfiguredContext_ReturnSuppliedDependencies()
        {
            Assert.AreSame(_game, _context.Game);
            Assert.AreSame(_encyclopediaCatalog, _context.EncyclopediaCatalog);
            Assert.AreEqual(_playerFactionId, _context.GetPlayerFactionInstanceID());
            Assert.AreSame(
                _themeLibrary.GetTheme(_playerFactionId),
                _context.GetPlayerFactionTheme()
            );
        }

        [Test]
        public void ReplaceGame_ReplacementGame_UpdatesPlayerContext()
        {
            GameRoot replacement = CreateGame("FNEMP1");
            replacement.Config.AI.Garrison.SupportThreshold = 47;
            replacement.Config.SupportShift.OwnershipTransferThreshold = 61;

            _context.ReplaceGame(replacement);

            Assert.AreSame(replacement, _context.Game);
            Assert.AreEqual("FNEMP1", _context.GetPlayerFactionInstanceID());
            Assert.AreSame(_themeLibrary.GetTheme("FNEMP1"), _context.GetPlayerFactionTheme());
            Assert.AreEqual("FNEMP1", _context.GetPlayerFactionPresentation()?.InstanceID);
            Assert.AreEqual(47, _context.GetGarrisonConfig().SupportThreshold);
            Assert.AreEqual(61, _context.GetOwnershipTransferThreshold());
        }

        [Test]
        public void PresentationSnapshots_AuthoritativeValuesChange_RemainDetached()
        {
            Faction playerFaction = _game.GetFactions()[0];
            GameConfig.GarrisonConfig originalGarrison = _game.Config.AI.Garrison;
            int expectedSupportThreshold = originalGarrison.SupportThreshold;
            int expectedOwnershipThreshold = _game.Config.SupportShift.OwnershipTransferThreshold;

            playerFaction.InstanceID = "changed";
            originalGarrison.SupportThreshold++;
            _game.Config.SupportShift.OwnershipTransferThreshold++;

            Assert.AreNotSame(playerFaction, _context.GetPlayerFactionPresentation());
            Assert.AreEqual(_playerFactionId, _context.GetPlayerFactionPresentation()?.InstanceID);
            Assert.AreNotSame(originalGarrison, _context.GetGarrisonConfig());
            Assert.AreEqual(
                expectedSupportThreshold,
                _context.GetGarrisonConfig().SupportThreshold
            );
            Assert.AreEqual(expectedOwnershipThreshold, _context.GetOwnershipTransferThreshold());
        }

        [Test]
        public void GetPlayerFactionInstanceID_SummaryDisagreesWithHumanController_ReturnsHumanFaction()
        {
            _game.Summary.PlayerFactionID = "FNEMP1";

            UIContext context = new UIContext(
                _game,
                _themeLibrary,
                _encyclopediaCatalog,
                _assets.GetTexture
            );

            Assert.AreEqual(_playerFactionId, context.GetPlayerFactionInstanceID());
        }

        [Test]
        public void GetPlayerFactionInstanceID_NoHumanController_ReturnsSummaryFaction()
        {
            _game.GetPlayers().Clear();

            UIContext context = new UIContext(
                _game,
                _themeLibrary,
                _encyclopediaCatalog,
                _assets.GetTexture
            );

            Assert.AreEqual(_playerFactionId, context.GetPlayerFactionInstanceID());
        }

        [Test]
        public void ReplaceGame_NullGame_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _context.ReplaceGame(null));
        }

        [Test]
        public void ResolveFactionColor_KnownFaction_ReturnsConfiguredPrimaryColor()
        {
            Color color = _context.ResolveFactionColor(_playerFactionId);

            Assert.AreEqual(_themeLibrary.GetTheme(_playerFactionId).GetPrimaryColor(), color);
        }

        [Test]
        public void GetTexture_EmptyOrMissingPath_ReturnsNull()
        {
            Assert.IsNull(_context.GetTexture(null));
            Assert.IsNull(_context.GetTexture(string.Empty));
            Assert.IsNull(_context.GetTexture("Pack/Shared/Strategy/UI/missing/test-asset"));
            Assert.IsNull(_context.GetTexture("Pack/Shared/Strategy/UI/missing/test-asset"));
        }

        [Test]
        public void GetTexture_ConfiguredPath_ReturnsCachedContentTexture()
        {
            string path = _context.GetPlayerFactionTheme().ConfirmDialogTheme.BackgroundImagePath;

            Texture2D first = _context.GetTexture(path);
            Texture2D second = _context.GetTexture(path);

            Assert.IsNotNull(first);
            Assert.AreSame(first, second);
            Assert.AreEqual(FilterMode.Point, first.filterMode);
            Assert.AreEqual(TextureWrapMode.Clamp, first.wrapMode);
        }

        [TestCase(null, false, "Pack/neutral-research")]
        [TestCase("FNALL1", false, "Pack/alliance-research")]
        [TestCase("FNEMP1", true, "Pack/empire-research-small")]
        public void GetMissionIconTexture_FacilityResearch_UsesTheViewingFactionsIcon(
            string faction,
            bool small,
            string address
        )
        {
            Texture2D icon = _context.GetMissionIconTexture(
                faction,
                MissionIconKeys.ResearchFacilityDesign,
                small
            );

            Assert.That(icon, Is.Not.Null);
            Assert.That(icon, Is.SameAs(_context.GetTexture(address)));
        }

        [TestCase("FNALL1", true)]
        [TestCase("FNEMP1", false)]
        public void GetMissionIconTexture_FactionWithoutItsOwnDiplomacyIcon_ReturnsNull(
            string faction,
            bool small
        )
        {
            Assert.That(
                _context.GetMissionIconTexture(faction, MissionIconKeys.Diplomacy, small),
                Is.Null
            );
        }

        [Test]
        public void GetSmoothTexture_ConfiguredPath_ReturnsSmoothContentTexture()
        {
            string path = _context.GetPlayerFactionTheme().ConfirmDialogTheme.BackgroundImagePath;

            Texture2D texture = _context.GetSmoothTexture(path);

            Assert.IsNotNull(texture);
            Assert.AreEqual(FilterMode.Trilinear, texture.filterMode);
            Assert.Greater(texture.mipmapCount, 1);
        }

        [Test]
        public void GetAlphaTintedTexture_ConfiguredResolver_ForwardsPathAndColor()
        {
            Texture2D expected = new Texture2D(1, 1);
            string requestedPath = null;
            Color32 requestedColor = default;
            UIContext context = new UIContext(
                _game,
                _themeLibrary,
                _encyclopediaCatalog,
                _assets.GetTexture,
                null,
                _assets.GetSmoothTexture,
                (path, color) =>
                {
                    requestedPath = path;
                    requestedColor = color;
                    return expected;
                }
            );
            try
            {
                Texture2D actual = context.GetAlphaTintedTexture(
                    "Pack/Shared/mask",
                    new Color32(1, 2, 3, 4)
                );

                Assert.AreSame(expected, actual);
                Assert.AreEqual("Pack/Shared/mask", requestedPath);
                Assert.AreEqual(new Color32(1, 2, 3, 4), requestedColor);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(expected);
            }
        }

        [Test]
        public void GetFactionMask_ThemeWithoutColorScheme_ReturnsAuthoredTexture()
        {
            Texture2D authored = new(1, 1);
            UIContext context = new(
                _game,
                _themeLibrary,
                _encyclopediaCatalog,
                _ => authored,
                loadAlphaTintedTexture: (_, _) =>
                    throw new AssertionException("Legacy artwork was tinted.")
            );
            try
            {
                Assert.That(
                    context.GetFactionMask(
                        "Pack/Shared/selection",
                        new FactionTheme { FactionPrimaryColorHex = "FF0000" },
                        FactionMaskColor.SelectionColorHex
                    ),
                    Is.SameAs(authored)
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(authored);
            }
        }

        [Test]
        public void GetEntityTexture_NullOrUnmappedEntity_ReturnsNull()
        {
            Assert.IsNull(_context.GetEntityTexture(null, false));
            Assert.IsNull(_context.GetEntityTexture(new Officer(), false));
        }

        [Test]
        public void GetEntityTexture_CompactPath_PrefersConfiguredSmallArtwork()
        {
            FactionTheme theme = _context.GetPlayerFactionTheme();
            Officer officer = new Officer
            {
                DisplayImagePath = theme.ConfirmDialogTheme.BackgroundImagePath,
                SmallDisplayImagePath = theme.GalaxyBackground.DestroyedPlanetIconPath,
            };

            Texture2D texture = _context.GetEntityTexture(officer, true);

            Assert.AreSame(
                _context.GetTexture(theme.GalaxyBackground.DestroyedPlanetIconPath),
                texture
            );
        }

        [Test]
        public void GetOfficerArtwork_MissingTrainedImages_UsesSavedOriginals()
        {
            string original = _context
                .GetPlayerFactionTheme()
                .ConfirmDialogTheme.BackgroundImagePath;
            Officer officer = new Officer
            {
                DisplayImagePath = original,
                SmallDisplayImagePath = original,
                InjuredImagePath = original,
                CapturedOverlayImagePath = original,
                IsForceSensitive = true,
                IsForceEligible = true,
                ForceValue = 120,
            };
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceStudent,
                new OfficerImageSet
                {
                    DisplayImagePath = "Pack/neutral-research",
                    SmallDisplayImagePath = "Pack/neutral-research-small",
                    InjuredImagePath = "Pack/neutral-research",
                    CapturedOverlayImagePath = "Pack/neutral-research",
                }
            );
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceKnight,
                new OfficerImageSet
                {
                    DisplayImagePath = "Pack/missing-knight-display",
                    SmallDisplayImagePath = "Pack/missing-knight-small",
                    InjuredImagePath = "Pack/missing-knight-injured",
                    CapturedOverlayImagePath = "Pack/missing-knight-captured",
                }
            );
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceMaster,
                new OfficerImageSet
                {
                    DisplayImagePath = "Pack/missing-master-display",
                    SmallDisplayImagePath = "Pack/missing-master-small",
                    InjuredImagePath = "Pack/missing-master-injured",
                    CapturedOverlayImagePath = "Pack/missing-master-captured",
                }
            );
            officer = SerializationHelper.Deserialize<Officer>(
                SerializationHelper.Serialize(officer)
            );
            officer.BindForceRules(_game.Config.Jedi);
            officer.InjuryPoints = 1;
            officer.IsCaptured = true;
            Texture2D expected = _context.GetTexture("Pack/neutral-research");
            Texture2D expectedSmall = _context.GetTexture("Pack/neutral-research-small");

            Assert.AreSame(expected, _context.GetEntityTexture(officer, false));
            Assert.AreSame(expectedSmall, _context.GetEntityTexture(officer, true));
            Assert.AreSame(expected, _context.GetEntityStatusTexture(officer, false));
            Assert.AreSame(expected, _context.GetEntityCapturedOverlayTexture(officer));
        }

        [Test]
        public void GetEntityTexture_MissingTrainedDisplay_UsesDerivedOriginalSmallImage()
        {
            Officer officer = new()
            {
                DisplayImagePath = "Pack/neutral-research",
                IsForceSensitive = true,
                IsForceEligible = true,
                ForceValue = 100,
            };
            officer.BindForceRules(_game.Config.Jedi);
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceKnight,
                new OfficerImageSet { DisplayImagePath = "Pack/missing-jedi" }
            );
            Assert.AreSame(
                _context.GetTexture("Pack/neutral-research_small"),
                _context.GetEntityTexture(officer, true)
            );
        }

        [Test]
        public void GetEntityStatusTexture_InjuredOfficer_ReturnsInjuryArtwork()
        {
            string path = _context.GetPlayerFactionTheme().ConfirmDialogTheme.BackgroundImagePath;
            Officer officer = new Officer { InjuryPoints = 1, InjuredImagePath = path };

            Texture2D texture = _context.GetEntityStatusTexture(officer, false);

            Assert.AreSame(_context.GetTexture(path), texture);
        }

        [Test]
        public void GetEntityStatusTexture_ShipCarriedByMovingFleet_ReturnsTransitArtwork()
        {
            string path = _context.GetPlayerFactionTheme().ConfirmDialogTheme.BackgroundImagePath;
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector" };
            Planet planet = new Planet { InstanceID = "planet" };
            Fleet fleet = new Fleet
            {
                InstanceID = "fleet",
                Movement = TestMovement.Create(transitTicks: 10),
            };
            CapitalShip ship = new CapitalShip { InstanceID = "ship", InTransitImagePath = path };
            _game.AttachNode(planetSector, _game.GetGalaxyMap());
            _game.AttachNode(planet, planetSector);
            _game.AttachNode(fleet, planet);
            _game.AttachNode(ship, fleet);

            Texture2D texture = _context.GetEntityStatusTexture(ship, false);

            Assert.AreSame(_context.GetTexture(path), texture);
        }

        [Test]
        public void GetEntityCapturedOverlayTexture_CapturedOfficer_ReturnsConfiguredOverlay()
        {
            string path = _context.GetPlayerFactionTheme().ConfirmDialogTheme.BackgroundImagePath;
            Officer officer = new Officer { IsCaptured = true, CapturedOverlayImagePath = path };

            Texture2D texture = _context.GetEntityCapturedOverlayTexture(officer);

            Assert.AreSame(_context.GetTexture(path), texture);
            Assert.IsNull(_context.GetEntityCapturedOverlayTexture(new Officer()));
            Assert.IsNull(_context.GetEntityCapturedOverlayTexture(new Fleet()));
        }

        [Test]
        [Category("RequiresMedia")]
        public void GetEntityCapturedOverlayTexture_OfficerCatalog_ReturnsOverlayForEveryOfficer()
        {
            Officer[] officers = TestContent.Data.Officers;
            UIContext installed = TestContent.CreateUIContext(
                _game,
                TestContent.CreateThemeLibrary(),
                _encyclopediaCatalog
            );

            Assert.IsNotEmpty(officers);
            foreach (Officer officer in officers)
            {
                Officer captured = (Officer)officer.CreateCopy();
                captured.IsCaptured = true;
                Assert.IsFalse(
                    string.IsNullOrEmpty(officer.CapturedOverlayImagePath),
                    $"{officer.DisplayName} is missing captured overlay data."
                );
                Assert.IsNotNull(
                    installed.GetEntityCapturedOverlayTexture(captured),
                    $"{officer.DisplayName} captured overlay could not be loaded."
                );
            }
        }

        [Test]
        public void GetPlanetTexture_DestroyedPlanet_ReturnsFactionDestroyedPlanetArtwork()
        {
            Planet planet = new Planet { IsDestroyed = true };
            string path = _context.GetPlayerFactionTheme().GalaxyBackground.DestroyedPlanetIconPath;

            Texture2D texture = _context.GetPlanetTexture(planet, "unused");

            Assert.AreSame(_context.GetTexture(path), texture);
            Assert.IsNull(_context.GetPlanetTexture(null, path));
        }

        /// <summary>
        /// Creates game.
        /// </summary>
        /// <param name="playerFactionId">The player faction id.</param>
        /// <returns>The created game.</returns>
        private static GameRoot CreateGame(string playerFactionId)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = playerFactionId });
            game.Summary.PlayerFactionID = playerFactionId;
            game.SetFactionController(playerFactionId, "PLAYER1", PlayerControllerType.Human);
            return game;
        }

        /// <summary>
        /// Writes the image files used by the fixture's content resolver.
        /// </summary>
        private void WriteFixtureTextures()
        {
            Texture2D texture = new Texture2D(8, 8);
            byte[] png;
            try
            {
                png = texture.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
            foreach (
                string name in new[]
                {
                    "neutral-research",
                    "neutral-research-small",
                    "neutral-research_small",
                    "default-diplomacy",
                    "default-diplomacy-small",
                    "alliance-diplomacy",
                    "alliance-research",
                    "empire-research-small",
                    "confirmation",
                    "destroyed-planet",
                }
            )
                File.WriteAllBytes(Path.Combine(_directory, name + ".png"), png);
        }
    }
}
