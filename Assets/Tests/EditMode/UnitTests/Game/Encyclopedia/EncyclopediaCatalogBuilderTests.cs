using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Encyclopedia
{
    [TestFixture]
    public class EncyclopediaCatalogBuilderTests
    {
        [Test]
        public void Build_WithEntityEncyclopediaData_UsesEntitySpecificFields()
        {
            CapitalShip ship = new CapitalShip
            {
                TypeID = "SHIP1",
                DisplayName = "Static Ship",
                DisplayImagePath =
                    "Art/HD/UI/Units/ent_capital_ship_empire_victory_1_star_destroyer_primary",
                EncyclopediaImagePath =
                    "Art/HD/UI/Encyclopedia/ui_encyclopedia_ship_victory_ii_star_destroyer",
                EncyclopediaStats = new List<EncyclopediaEntryStat>
                {
                    new EncyclopediaEntryStat { Label = "Maintenance Cost", Value = "4" },
                },
                Description = "Static description.",
                EncyclopediaDescription = "Encyclopedia description.",
            };

            EncyclopediaCatalog catalog = BuildCatalog(
                new EncyclopediaEntries(),
                capitalShips: new[] { ship }
            );

            EncyclopediaEntry entry = catalog.FindEntry("SHIP1", null);

            Assert.IsNotNull(entry);
            Assert.AreEqual("Static Ship", entry.DisplayName);
            Assert.AreEqual(EncyclopediaEntryCategory.Ship, entry.Category);
            Assert.AreEqual(
                "Art/HD/UI/Encyclopedia/ui_encyclopedia_ship_victory_ii_star_destroyer",
                entry.ImagePath
            );
            Assert.AreEqual(1, entry.Stats.Count);
            Assert.AreEqual("Maintenance Cost", entry.Stats[0].Label);
            Assert.AreEqual("4", entry.Stats[0].Value);
            Assert.AreEqual("Encyclopedia description.", entry.Description);
        }

        [Test]
        public void Build_WithDerivedWeaponStat_UsesTheFourAuthoredFacingsInDisplayOrder()
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><TypeID>SHIP1</TypeID><Components><Hardpoints>"
                    + Mount(0, 40)
                    + Mount(90, 20)
                    + Mount(270, 70)
                    + Mount(180, 60)
                    + "</Hardpoints></Components></CapitalShip>"
            );
            ship.EncyclopediaStats.Add(
                new EncyclopediaEntryStat
                {
                    Label = "Turbolaser",
                    WeaponType = HardpointWeaponType.Turbolaser,
                }
            );

            EncyclopediaEntry entry = BuildCatalog(
                    new EncyclopediaEntries(),
                    capitalShips: new[] { ship }
                )
                .FindEntry("SHIP1", null);

            Assert.AreEqual("40\t\t60\t\t70\t\t20", entry.Stats.Single().Value);

            static string Mount(int facing, int strength) =>
                $"<Hardpoint><FacingDegrees>{facing}</FacingDegrees><Banks><Bank BankID='turbolaser'>"
                + "<WeaponType>Turbolaser</WeaponType>"
                + $"<Projectile><Damage>{strength}</Damage></Projectile>"
                + "</Bank></Banks></Hardpoint>";
        }

        [Test]
        public void Build_WithOwnedUnits_UsesArtworkOverrideOrMatchingFactionDefault()
        {
            FactionThemeLibrary themes = new FactionThemeLibrary(
                new FactionThemes
                {
                    new FactionTheme { FactionInstanceID = "DEFAULT" },
                    new FactionTheme
                    {
                        FactionInstanceID = "RED",
                        ArtworkDefaults = new FactionArtworkDefaults
                        {
                            OfficerBackgroundImagePath = "Pack/Red/officer-background",
                            CapitalShipBackgroundImagePath = "Pack/Red/ship-background",
                            StarfighterBackgroundImagePath = "Pack/Red/fighter-background",
                        },
                    },
                }
            );
            Officer officer = new Officer
            {
                TypeID = "OFFICER",
                EncyclopediaImagePath = "Pack/officer",
                BackgroundImagePath = "Pack/officer-background",
                RecruitingFactionInstanceIDs = new List<string> { "RED" },
            };
            CapitalShip ship = new CapitalShip
            {
                TypeID = "SHIP",
                EncyclopediaImagePath = "Pack/ship",
                ManufacturingFactionInstanceIDs = new List<string> { "RED" },
            };
            Starfighter fighter = new Starfighter
            {
                TypeID = "FIGHTER",
                EncyclopediaImagePath = "Pack/fighter",
                ManufacturingFactionInstanceIDs = new List<string> { "RED" },
            };

            EncyclopediaCatalog catalog = new EncyclopediaCatalogBuilder().Build(
                new EncyclopediaEntries(),
                null,
                null,
                new[] { ship },
                new[] { fighter },
                null,
                null,
                new[] { officer },
                themes.GetEncyclopediaArtworkBackground
            );

            Assert.AreEqual(
                "Pack/officer-background",
                catalog.FindEntry("OFFICER", "RED").BackgroundImagePath
            );
            Assert.AreEqual(
                "Pack/Red/ship-background",
                catalog.FindEntry("SHIP", "RED").BackgroundImagePath
            );
            Assert.AreEqual(
                "Pack/Red/fighter-background",
                catalog.FindEntry("FIGHTER", "RED").BackgroundImagePath
            );
        }

        [Test]
        public void Build_WithEntityWithoutEncyclopediaData_OmitsEntry()
        {
            Building building = new Building
            {
                TypeID = "BUILDING1",
                DisplayName = "Construction Yard",
                DisplayImagePath = "Art/HD/UI/Units/ent_building_construction_yard",
                Description = "Static building description.",
            };

            EncyclopediaCatalog catalog = BuildCatalog(
                new EncyclopediaEntries(),
                buildings: new[] { building }
            );

            EncyclopediaEntry entry = catalog.FindEntry("BUILDING1", null);

            Assert.IsNull(entry);
        }

        [Test]
        public void Build_WithAuthoredEntityDuplicate_KeepsGeneratedEntityEntry()
        {
            EncyclopediaEntries authoredEntries = new EncyclopediaEntries
            {
                new EncyclopediaEntry
                {
                    TypeID = "BUILDING1",
                    DisplayName = "Authored Facility",
                    Category = EncyclopediaEntryCategory.Concept,
                },
            };
            Building building = new Building
            {
                TypeID = "BUILDING1",
                DisplayName = "Construction Yard",
            };

            EncyclopediaCatalog catalog = BuildCatalog(
                authoredEntries,
                buildings: new[] { building }
            );

            EncyclopediaEntry entry = catalog.FindEntry("BUILDING1", null);

            Assert.IsNotNull(entry);
            Assert.AreEqual("Authored Facility", entry.DisplayName);
            Assert.AreEqual(EncyclopediaEntryCategory.Concept, entry.Category);
        }

        [Test]
        public void Build_WithConceptOverlay_KeepsAuthoredEntry()
        {
            EncyclopediaEntries authoredEntries = new EncyclopediaEntries
            {
                new EncyclopediaEntry
                {
                    TypeID = "FLEET",
                    DisplayName = "Fleet",
                    Category = EncyclopediaEntryCategory.Concept,
                    VisibleFactionInstanceID = "FNALL1",
                    ImagePath = "Art/HD/UI/Encyclopedia/ui_encyclopedia_concept_fleet",
                    Description = "Concept description.",
                },
            };

            EncyclopediaCatalog catalog = BuildCatalog(authoredEntries);

            EncyclopediaEntry entry = catalog.FindEntry("FLEET", "FNALL1");

            Assert.IsNotNull(entry);
            Assert.AreEqual(EncyclopediaEntryCategory.Concept, entry.Category);
            Assert.AreEqual(
                "Art/HD/UI/Encyclopedia/ui_encyclopedia_concept_fleet",
                entry.ImagePath
            );
            Assert.AreEqual("Concept description.", entry.Description);
            Assert.IsNull(catalog.FindEntry("FLEET", "FNEMP1"));
        }

        [Test]
        public void Build_WithPlanetSector_AddsPlanetEntries()
        {
            PlanetSector sector = new PlanetSector();
            sector.AddChild(
                new Planet
                {
                    TypeID = "PLANET1",
                    DisplayName = "Balmorra",
                    PlanetIconPath =
                        "Art/HD/UI/StrategyView/ui_strategyview_planetsector_planet_preview",
                    EncyclopediaImagePath =
                        "Art/HD/UI/Encyclopedia/ui_encyclopedia_system_ringed_planet",
                    Description = "Planet description.",
                    EncyclopediaDescription = "Planet encyclopedia description.",
                }
            );

            EncyclopediaCatalog catalog = BuildCatalog(
                new EncyclopediaEntries(),
                planetSectors: new[] { sector }
            );

            EncyclopediaEntry entry = catalog.FindEntry("PLANET1", null);

            Assert.IsNotNull(entry);
            Assert.AreEqual("Balmorra", entry.DisplayName);
            Assert.AreEqual(EncyclopediaEntryCategory.System, entry.Category);
            Assert.AreEqual(
                "Art/HD/UI/Encyclopedia/ui_encyclopedia_system_ringed_planet",
                entry.ImagePath
            );
            Assert.AreEqual("Planet encyclopedia description.", entry.Description);
        }

        [Test]
        [Category("RequiresMedia")]
        public void Build_FromActivePack_UsesPackEncyclopediaImages()
        {
            GameDataCatalog gameData = TestContent.Data;
            EncyclopediaCatalog catalog = BuildCatalog(
                gameData.EncyclopediaEntries,
                gameData.PlanetSectors,
                gameData.Buildings,
                gameData.CapitalShips,
                gameData.Starfighters,
                gameData.Regiments,
                gameData.SpecialForces,
                gameData.Officers
            );

            List<EncyclopediaEntry> entriesWithWrongImagePath = catalog
                .Where(entry =>
                    string.IsNullOrEmpty(entry.ImagePath) || !entry.ImagePath.StartsWith("Pack/")
                )
                .ToList();

            Assert.IsEmpty(entriesWithWrongImagePath);
        }

        [Test]
        public void Build_WithSingleProducerFaction_SetsEntryOwner()
        {
            Starfighter starfighter = new Starfighter
            {
                TypeID = "FIGHTER1",
                DisplayName = "A-Wing Squadron",
                ManufacturingFactionInstanceIDs = new List<string> { "FNALL1" },
                EncyclopediaImagePath = "Pack/Starfighters/a-wing/encyclopedia",
            };

            EncyclopediaCatalog catalog = BuildCatalog(
                new EncyclopediaEntries(),
                starfighters: new[] { starfighter }
            );

            EncyclopediaEntry entry = catalog.FindEntry("FIGHTER1", null);

            Assert.IsNotNull(entry);
            Assert.AreEqual("FNALL1", entry.OwnerInstanceID);
        }

        [Test]
        public void Build_WithNullStaticEntries_IgnoresNullEntries()
        {
            PlanetSector sector = new PlanetSector();
            sector.AddChildren(
                new Planet[]
                {
                    null,
                    new Planet
                    {
                        TypeID = "PLANET1",
                        DisplayName = "Balmorra",
                        EncyclopediaImagePath = "Pack/Systems/Balmorra/encyclopedia",
                    },
                }
            );
            Building building = new Building
            {
                TypeID = "BUILDING1",
                DisplayName = "Construction Yard",
                EncyclopediaImagePath = "Pack/Facilities/construction-yard/encyclopedia",
            };

            EncyclopediaCatalog catalog = BuildCatalog(
                new EncyclopediaEntries(),
                planetSectors: new[] { sector },
                buildings: new Building[] { null, building }
            );

            Assert.AreEqual(2, catalog.Count);
            Assert.IsNotNull(catalog.FindEntry("PLANET1", null));
            Assert.IsNotNull(catalog.FindEntry("BUILDING1", null));
        }

        [Test]
        public void IncludeCampaignOfficers_TrainedOfficerWithoutPersonalArtwork_UsesAuthoredAndDefaultFallbacks()
        {
            Officer officer = new Officer
            {
                TypeID = "OF_JEDI",
                DisplayName = "Padawan",
                OwnerInstanceID = "FNALL1",
                EncyclopediaDescription = "Trained officer.",
                IsForceSensitive = true,
                IsForceEligible = true,
                ForceValue = 100,
            };
            officer.BindForceRules(TestConfig.Create().Jedi);
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceKnight,
                new OfficerImageSet
                {
                    EncyclopediaImagePath = "Pack/jedi-encyclopedia",
                    BackgroundImagePath = "Pack/jedi-background",
                }
            );

            EncyclopediaCatalogBuilder builder = new EncyclopediaCatalogBuilder();
            EncyclopediaCatalog generated = builder.Build(
                new EncyclopediaEntries(),
                null,
                null,
                null,
                null,
                null,
                null,
                new[] { officer },
                defaultBackground: (_, _) => "Pack/default-background"
            );
            EncyclopediaEntry generatedEntry = generated.FindEntry("OF_JEDI", "FNALL1");
            Assert.AreEqual("Pack/jedi-encyclopedia", generatedEntry.ImagePath);
            Assert.AreEqual("Pack/jedi-background", generatedEntry.BackgroundImagePath);
            Assert.AreEqual("Pack/default-background", generatedEntry.BackgroundFallbackPath);

            EncyclopediaCatalog authored = builder.Build(
                new EncyclopediaEntries
                {
                    new EncyclopediaEntry
                    {
                        TypeID = "OF_JEDI",
                        Category = EncyclopediaEntryCategory.Personnel,
                        DisplayName = "Padawan",
                        ImagePath = "Pack/authored-image",
                        BackgroundImagePath = "Pack/authored-background",
                    },
                },
                null,
                null,
                null,
                null,
                null,
                null,
                System.Array.Empty<Officer>()
            );
            EncyclopediaCatalog updated = EncyclopediaCatalogBuilder.IncludeCampaignOfficers(
                authored,
                new[] { officer },
                (_, _) => "Pack/default-background"
            );
            EncyclopediaEntry updatedEntry = updated.FindEntry("OF_JEDI", null);
            Assert.AreEqual("Pack/jedi-encyclopedia", updatedEntry.ImagePath);
            Assert.AreEqual("Pack/authored-image", updatedEntry.ImageFallbackPath);
            Assert.AreEqual("Pack/jedi-background", updatedEntry.BackgroundImagePath);
            Assert.AreEqual("Pack/authored-background", updatedEntry.BackgroundFallbackPath);
        }

        /// <summary>
        /// Builds catalog.
        /// </summary>
        /// <param name="authoredEntries">The authored entries.</param>
        /// <param name="planetSectors">The planet sectors.</param>
        /// <param name="buildings">The buildings.</param>
        /// <param name="capitalShips">The capital ships.</param>
        /// <param name="starfighters">The starfighters.</param>
        /// <param name="regiments">The regiments.</param>
        /// <param name="specialForces">The special forces.</param>
        /// <param name="officers">The officers.</param>
        /// <returns>The constructed catalog.</returns>
        private static EncyclopediaCatalog BuildCatalog(
            EncyclopediaEntries authoredEntries,
            IEnumerable<PlanetSector> planetSectors = null,
            IEnumerable<Building> buildings = null,
            IEnumerable<CapitalShip> capitalShips = null,
            IEnumerable<Starfighter> starfighters = null,
            IEnumerable<Regiment> regiments = null,
            IEnumerable<SpecialForces> specialForces = null,
            IEnumerable<Officer> officers = null
        )
        {
            EncyclopediaCatalogBuilder builder = new EncyclopediaCatalogBuilder();
            return builder.Build(
                authoredEntries,
                planetSectors,
                buildings,
                capitalShips,
                starfighters,
                regiments,
                specialForces,
                officers
            );
        }
    }
}
