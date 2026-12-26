using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class GameDataCatalogTests
    {
        [TestCase("<MuzzleOffset X='NaN' Y='0' Z='0'/>", "MuzzleOffset")]
        [TestCase("<MuzzleOffset X='0' Y='0' Z='NaN'/>", "MuzzleOffset")]
        [TestCase("<Beam><Width>-0.1</Width></Beam>", "beam width")]
        [TestCase(
            "<FiringEffect><ModelPath>Pack/flash</ModelPath><FramePaths><Path>Pack/frame</Path></FramePaths></FiringEffect>",
            "either sprite frames or a model"
        )]
        public void Create_InvalidSuperlaser_ReportsTheShipAndSetting(
            string settings,
            string expected
        )
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                $"<CapitalShip><TypeID>station</TypeID><Superlaser>{settings}</Superlaser></CapitalShip>"
            );

            InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
                TestGameData.Create(capitalShips: new[] { ship })
            );
            StringAssert.Contains("Ship 'station' superlaser", error.Message);
            StringAssert.Contains(expected, error.Message);
        }

        [TestCase(
            "<Hardpoint ComponentID='misplaced'/>",
            "hardpoint 'misplaced' belongs inside <Components><Hardpoints>"
        )]
        [TestCase(
            "<Hardpoints><Hardpoint><Targetable>true</Targetable></Hardpoint></Hardpoints>",
            "ComponentID"
        )]
        [TestCase("<SublightEngine/>", "ComponentID")]
        [TestCase("<DockingPort/><DockingPort/>", "ComponentID")]
        [TestCase(
            "<SublightEngine ComponentID='engine'><Health>0</Health></SublightEngine>",
            "invalid health"
        )]
        [TestCase(
            "<Hyperdrive ComponentID='shared'/><SublightEngine ComponentID='shared'/>",
            "repeated ComponentID 'shared'"
        )]
        [TestCase(
            "<StarfighterBay ComponentID='ventral'><LaunchPaths><FlightPath Name='main'><Waypoint Z='1'/></FlightPath><FlightPath Name='main'><Waypoint Z='2'/></FlightPath></LaunchPaths></StarfighterBay>",
            "repeated path name 'main' in LaunchPaths"
        )]
        [TestCase(
            "<StarfighterBay ComponentID='ventral'><Capacity>-1</Capacity></StarfighterBay>",
            "negative capacity"
        )]
        [TestCase(
            "<StarfighterBay ComponentID='ventral'><LaunchDelaySeconds>-2</LaunchDelaySeconds></StarfighterBay>",
            "nonnegative launch delay"
        )]
        [TestCase(
            "<StarfighterBay ComponentID='ventral'><LaunchDelaySeconds>NaN</LaunchDelaySeconds></StarfighterBay>",
            "finite, nonnegative launch delay"
        )]
        [TestCase(
            "<SublightEngine ComponentID='left'><DestructionEffect><DurationSeconds>1</DurationSeconds></DestructionEffect></SublightEngine>",
            "needs either sprite frames or a model"
        )]
        [TestCase(
            "<ShieldGenerator ComponentID='bow'><Capacity>-1</Capacity></ShieldGenerator>",
            "nonnegative capacity and recharge ratings"
        )]
        [TestCase(
            "<ShieldGenerator ComponentID='bow'><RechargeRate>-1</RechargeRate></ShieldGenerator>",
            "nonnegative capacity and recharge ratings"
        )]
        [TestCase(
            "<Hardpoints><Hardpoint ComponentID='bow'><Banks><Bank/></Banks></Hardpoint></Hardpoints>",
            "empty or repeated BankID"
        )]
        [TestCase(
            "<Hardpoints><Hardpoint ComponentID='bow'><Banks><Bank BankID='laser'/><Bank BankID='laser'/></Banks></Hardpoint></Hardpoints>",
            "repeated BankID 'laser'"
        )]
        [TestCase(
            "<Hardpoints><Hardpoint ComponentID='bow'><Banks><Bank BankID='laser'><ShotsPerVolley>1</ShotsPerVolley><FiringSequence/></Bank></Banks></Hardpoint></Hardpoints>",
            "must author either FiringSequence or ShotsPerVolley"
        )]
        [TestCase(
            "<Hardpoints><Hardpoint ComponentID='bow'><Banks><Bank BankID='laser'><FiringSequence/></Bank></Banks></Hardpoint></Hardpoints>",
            "needs at least one step in FiringSequence"
        )]
        [TestCase(
            "<Hardpoints><Hardpoint ComponentID='bow'><Banks><Bank BankID='laser'><RandomCooldownSeconds Min='9' Max='1'/></Bank></Banks></Hardpoint></Hardpoints>",
            "hardpoint 'bow' bank 'laser' requires RandomCooldownSeconds Min to be at most Max"
        )]
        public void Create_InvalidCombatEquipment_ReportsTheShipAndInvalidSetting(
            string equipment,
            string expected
        )
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><TypeID>authored-ship</TypeID><Components>"
                    + equipment
                    + "</Components></CapitalShip>"
            );

            InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
                TestGameData.Create(capitalShips: new[] { ship })
            );
            StringAssert.Contains("authored-ship", error.Message);
            StringAssert.Contains(expected, error.Message);
        }

        [TestCase("Min='1'")]
        [TestCase("Min='1.0345' Max='1.037'")]
        [TestCase("Max='1'")]
        [TestCase("Min='1' Max='1'")]
        public void Create_BankCooldown_AllowsSingleBoundsAndFixedDelay(string attributes)
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><TypeID>authored-ship</TypeID><Components><Hardpoints>"
                    + "<Hardpoint ComponentID='bow'><Banks><Bank BankID='laser'>"
                    + $"<RandomCooldownSeconds {attributes}/>"
                    + "</Bank></Banks></Hardpoint></Hardpoints></Components></CapitalShip>"
            );

            Assert.DoesNotThrow(() => TestGameData.Create(capitalShips: new[] { ship }));
        }

        [TestCase("<Projectile><Damage>NaN</Damage></Projectile>", "projectile damage")]
        [TestCase("<Projectile><Damage>-999</Damage></Projectile>", "projectile damage")]
        [TestCase("<Range>NaN</Range>", "Range")]
        [TestCase("<Range>-1.5</Range>", "Range")]
        [TestCase("<RandomCooldownSeconds Min='-1'/>", "RandomCooldownSeconds")]
        [TestCase("<RandomCooldownSeconds Max='NaN'/>", "RandomCooldownSeconds")]
        [TestCase("<FireIntervalSeconds>-0.5</FireIntervalSeconds>", "FireIntervalSeconds")]
        public void Create_InvalidBankNumber_RejectsTheBank(string settings, string field)
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><TypeID>frigate</TypeID><Components><Hardpoints>"
                    + "<Hardpoint ComponentID='bow'><Banks><Bank BankID='main'>"
                    + settings
                    + "</Bank></Banks></Hardpoint></Hardpoints></Components></CapitalShip>"
            );
            InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
                TestGameData.Create(capitalShips: new[] { ship })
            );
            StringAssert.Contains("bank 'main'", error.Message);
            StringAssert.Contains(field, error.Message);
        }

        [Test]
        public void Create_EmptyFlightPath_ReportsTheShipAndRoute()
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><TypeID>carrier</TypeID><Components><StarfighterBay ComponentID='bay'>"
                    + "<LaunchPaths><FlightPath Name='empty'/></LaunchPaths>"
                    + "</StarfighterBay></Components></CapitalShip>"
            );

            Assert.That(
                () => TestGameData.Create(capitalShips: new[] { ship }),
                Throws
                    .TypeOf<InvalidDataException>()
                    .With.Message.Contains(
                        "Ship 'carrier' component 'bay' path 'empty' in LaunchPaths needs a waypoint."
                    )
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BindOfficerDefinitions_MatchingTemplate_RestoresAuthoredProtection(
            bool canBetray
        )
        {
            Officer template = EntityFactory.CreateOfficer(
                "definition",
                "authored-owner",
                canBetray: canBetray,
                loyalty: 99
            );
            template.TypeID = "officer-type";
            Officer officer = EntityFactory.CreateOfficer(
                "runtime",
                "different-owner",
                canBetray: !canBetray,
                loyalty: 37
            );
            officer.TypeID = template.TypeID;
            GameDataCatalog catalog = TestGameData.Create(officers: new[] { template });

            catalog.BindOfficerDefinitions(new[] { officer });

            Assert.AreEqual(canBetray, officer.CanBetray);
            Assert.AreEqual(37, officer.Loyalty);
            Assert.AreEqual("different-owner", officer.OwnerInstanceID);
            Assert.AreEqual(canBetray, officer.TryAdjustLoyalty(5));
            Assert.AreEqual(canBetray ? 42 : 37, officer.Loyalty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BindOfficerDefinitions_MissingTemplate_PreservesSavedProtection(bool canBetray)
        {
            Officer officer = EntityFactory.CreateOfficer(
                "runtime",
                "owner",
                canBetray: canBetray,
                loyalty: 37
            );
            officer.TypeID = "missing-definition";
            GameDataCatalog catalog = TestGameData.Create();

            catalog.BindOfficerDefinitions(new[] { officer });

            Assert.AreEqual(canBetray, officer.CanBetray);
            Assert.AreEqual(37, officer.Loyalty);
            Assert.AreEqual("owner", officer.OwnerInstanceID);
        }

        [TestCase(BuildingType.None, ManufacturingType.None)]
        [TestCase(BuildingType.Mine, ManufacturingType.None)]
        [TestCase(BuildingType.Refinery, ManufacturingType.None)]
        [TestCase(BuildingType.Shipyard, ManufacturingType.Ship)]
        [TestCase(BuildingType.TrainingFacility, ManufacturingType.Troop)]
        [TestCase(BuildingType.ConstructionFacility, ManufacturingType.Building)]
        [TestCase(BuildingType.Defense, ManufacturingType.None)]
        [TestCase(BuildingType.Weapon, ManufacturingType.None)]
        [TestCase(BuildingType.Headquarters, ManufacturingType.None)]
        public void ValidateBuildingCapabilities_ValidProductionCombination_DoesNotThrow(
            BuildingType buildingType,
            ManufacturingType productionType
        )
        {
            Building building = CreateBuilding("building");
            building.BuildingType = buildingType;
            building.ProductionType = productionType;

            Assert.DoesNotThrow(() =>
                GameDataCatalog.ValidateBuildingCapabilities(new[] { building })
            );
        }

        [TestCaseSource(nameof(InvalidBuildingProductionTypes))]
        public void ValidateBuildingCapabilities_InvalidProductionCombination_ThrowsInvalidDataException(
            BuildingType buildingType,
            ManufacturingType productionType
        )
        {
            Building building = CreateBuilding("building");
            building.BuildingType = buildingType;
            building.ProductionType = productionType;

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateBuildingCapabilities(new[] { building })
            );

            StringAssert.Contains("requires production type", exception.Message);
        }

        [TestCase(-1)]
        [TestCase(999)]
        public void ValidateBuildingCapabilities_UndefinedBuildingType_ThrowsInvalidDataException(
            int buildingType
        )
        {
            Building building = CreateBuilding("building");
            building.BuildingType = (BuildingType)buildingType;

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateBuildingCapabilities(new[] { building })
            );

            Assert.AreEqual(
                $"Building 'building' declares unsupported building type '{buildingType}'.",
                exception.Message
            );
        }

        [Test]
        public void ValidateBuildingCapabilities_WeaponStrength_ThrowsInvalidDataException()
        {
            Building building = CreateBuilding("building");
            building.WeaponStrength = 1;

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateBuildingCapabilities(new[] { building })
            );

            StringAssert.Contains("unsupported weapon strength", exception.Message);
        }

        [Test]
        public void ValidateBuildingUpgrades_ValidUpgradePath_DoesNotThrow()
        {
            Building basic = CreateBuilding("basic", "advanced");
            Building advanced = CreateBuilding("advanced");

            Assert.DoesNotThrow(() =>
                GameDataCatalog.ValidateBuildingUpgrades(new[] { basic, advanced })
            );
        }

        [Test]
        public void ValidateBuildingUpgrades_MissingUpgrade_ThrowsInvalidDataException()
        {
            Building building = CreateBuilding("basic", "missing");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateBuildingUpgrades(new[] { building })
            );

            StringAssert.Contains("references missing upgrade 'missing'", exception.Message);
        }

        [Test]
        public void ValidateBuildingUpgrades_DuplicateUpgrade_ThrowsInvalidDataException()
        {
            Building basic = CreateBuilding("basic", "advanced", "advanced");
            Building advanced = CreateBuilding("advanced");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateBuildingUpgrades(new[] { basic, advanced })
            );

            StringAssert.Contains("contains duplicate upgrade 'advanced'", exception.Message);
        }

        [Test]
        public void ValidateBuildingUpgrades_SelfUpgrade_ThrowsInvalidDataException()
        {
            Building building = CreateBuilding("basic", "basic");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateBuildingUpgrades(new[] { building })
            );

            StringAssert.Contains("cannot upgrade to itself", exception.Message);
        }

        [Test]
        public void ValidateBuildingUpgrades_IndirectCycle_ThrowsInvalidDataException()
        {
            Building basic = CreateBuilding("basic", "advanced");
            Building advanced = CreateBuilding("advanced", "basic");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateBuildingUpgrades(new[] { basic, advanced })
            );

            StringAssert.Contains("contain a cycle", exception.Message);
        }

        [Test]
        public void ValidateBuildingUpgrades_DiamondUpgradePath_DoesNotThrow()
        {
            Building basic = CreateBuilding("basic", "left", "right");
            Building left = CreateBuilding("left", "top");
            Building right = CreateBuilding("right", "top");
            Building top = CreateBuilding("top");

            Assert.DoesNotThrow(() =>
                GameDataCatalog.ValidateBuildingUpgrades(new[] { basic, left, right, top })
            );
        }

        [Test]
        public void ValidateOfficerTraits_ValidDefinitionAndReference_ReturnsIndexedDefinition()
        {
            OfficerTraitDefinition trait = CreateTrait("travel");
            Officer officer = new Officer { InstanceID = "officer" };
            officer.Traits.Add(trait.ID);

            IReadOnlyDictionary<string, OfficerTraitDefinition> result =
                GameDataCatalog.ValidateOfficerTraits(new[] { trait }, new[] { officer });

            Assert.AreSame(trait, result[trait.ID]);
        }

        [Test]
        public void ValidateOfficerTraits_DuplicateDefinition_ThrowsInvalidDataException()
        {
            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateOfficerTraits(
                    new[] { CreateTrait("duplicate"), CreateTrait("duplicate") },
                    new Officer[0]
                )
            );

            StringAssert.Contains("Duplicate officer trait ID 'duplicate'", exception.Message);
        }

        [Test]
        public void ValidateOfficerTraits_MissingOfficerReference_ThrowsInvalidDataException()
        {
            Officer officer = new Officer { InstanceID = "officer" };
            officer.Traits.Add("missing");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateOfficerTraits(
                    new OfficerTraitDefinition[0],
                    new[] { officer }
                )
            );

            StringAssert.Contains("references missing trait 'missing'", exception.Message);
        }

        [TestCase(OfficerTraitStat.None)]
        [TestCase((OfficerTraitStat)999)]
        public void ValidateOfficerTraits_InvalidModifierStat_ThrowsInvalidDataException(
            OfficerTraitStat stat
        )
        {
            OfficerTraitDefinition trait = new()
            {
                ID = "invalid",
                Modifiers = new()
                {
                    new() { Stat = stat, Amount = 10 },
                },
            };

            Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateOfficerTraits(new[] { trait }, new Officer[0])
            );
        }

        [Test]
        public void ValidateOfficerTraits_ModifierWithoutAdjustment_ThrowsInvalidDataException()
        {
            OfficerTraitDefinition trait = new()
            {
                ID = "invalid",
                Modifiers = new() { new() { Stat = OfficerTraitStat.Combat } },
            };

            Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateOfficerTraits(new[] { trait }, new Officer[0])
            );
        }

        [Test]
        public void ValidateOfficerTraits_NonTravelGroupScope_ThrowsInvalidDataException()
        {
            OfficerTraitDefinition trait = new()
            {
                ID = "invalid",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.Combat,
                        Amount = 10,
                        Scope = OfficerTraitModifierScope.Group,
                    },
                },
            };

            Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateOfficerTraits(new[] { trait }, new Officer[0])
            );
        }

        [Test]
        public void ValidateOfficerTraits_InvalidScope_ThrowsInvalidDataException()
        {
            OfficerTraitDefinition trait = new()
            {
                ID = "invalid",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.PersonnelTravelTime,
                        Amount = -1,
                        Scope = (OfficerTraitModifierScope)999,
                    },
                },
            };

            Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateOfficerTraits(new[] { trait }, new Officer[0])
            );
        }

        [Test]
        public void ValidateOfficerTraits_GroupTravelScope_AcceptsModifier()
        {
            OfficerTraitDefinition trait = new()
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

            Assert.DoesNotThrow(() =>
                GameDataCatalog.ValidateOfficerTraits(new[] { trait }, new Officer[0])
            );
        }

        [Test]
        public void ValidateOfficerTraits_SignedModifiers_AcceptsDecreases()
        {
            OfficerTraitDefinition trait = new()
            {
                ID = "penalty",
                Modifiers = new()
                {
                    new()
                    {
                        Stat = OfficerTraitStat.Combat,
                        Amount = -10,
                        Percent = -25,
                    },
                },
            };

            Assert.DoesNotThrow(() =>
                GameDataCatalog.ValidateOfficerTraits(new[] { trait }, new Officer[0])
            );
        }

        [Test]
        public void Constructor_AlternativeArrivals_ShareBindingButBothReceiveTraits()
        {
            Officer template = new()
            {
                InstanceID = "pilot",
                TypeID = "T",
                Traits = { "command" },
            };
            Officer alternative = (Officer)template.CreateCopy();
            GameDataCatalog data = CreateArrivalCatalog(template, alternative);
            Assert.That(data.OfficerDefinitions.Count, Is.EqualTo(1));
            Assert.That(alternative.GetEffectiveRating(SkillRating.Leadership), Is.EqualTo(5));
            data.BindOfficerDefinitions(
                new[]
                {
                    new Officer { InstanceID = "pilot", TypeID = "T" },
                }
            );
        }

        [Test]
        public void AlternativeArrivals_ConflictingTemplate_ReportsOfficer()
        {
            Officer template = new() { InstanceID = "pilot", TypeID = "T" };
            Officer alternative = (Officer)template.CreateCopy();
            alternative.IsKnownJedi = true;
            Assert.That(
                () => CreateArrivalCatalog(template, alternative),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains("pilot")
            );
        }

        [Test]
        public void Constructor_NestedArrival_BindsTraitsOutsideTheStartingRoster()
        {
            Officer template = new Officer
            {
                InstanceID = "agent",
                TypeID = "OFF1",
                Traits = { "command" },
            };
            GameDataCatalog data = CreateArrivalCatalog(template);

            Assert.That(data.Officers, Is.Empty);
            Officer arrival = (Officer)template.CreateCopy();
            Assert.That(arrival.GetEffectiveRating(SkillRating.Leadership), Is.EqualTo(5));
        }

        [TestCase(null, "original")]
        [TestCase("saved", "saved")]
        public void BindOfficerDefinitions_TransferredArrival_PreservesDiscovery(
            string saved,
            string expected
        )
        {
            GameDataCatalog data = CreateArrivalCatalog(
                new Officer
                {
                    InstanceID = "pilot",
                    TypeID = "T",
                    OwnerInstanceID = "original",
                }
            );
            Officer loaded = new()
            {
                InstanceID = "pilot",
                TypeID = "T",
                OwnerInstanceID = "other",
                ArrivalFactionInstanceID = saved,
            };
            data.BindOfficerDefinitions(new[] { loaded });
            Assert.That(loaded.ArrivalFactionInstanceID, Is.EqualTo(expected));
        }

        [Test]
        public void BindOfficerDefinitions_ReloadedArrival_RestoresForceSettings()
        {
            GameDataCatalog data = CreateArrivalCatalog(
                new Officer
                {
                    InstanceID = "agent",
                    TypeID = "OFF1",
                    IsKnownJedi = true,
                }
            );
            Officer loaded = new Officer { InstanceID = "agent", TypeID = "OFF1" };

            data.BindOfficerDefinitions(new[] { loaded });

            Assert.That(loaded.IsKnownJedi, Is.True);
        }

        [Test]
        public void Constructor_SharedShipTemplates_DoesNotMutateRuntimeEquipmentBindings()
        {
            GameDataCatalog source = TacticalTestData.CreateCatalog(TestConfig.Create());
            CapitalShip template = source.CapitalShips.First(ship =>
                ship.GetHyperdriveRating(1) > 0
            );
            CapitalShip[] supplied = { template };
            GameDataCatalog derived = new(
                source.GameConfig,
                source.GenerationConfig,
                source.Factions,
                source.PlanetSectors,
                source.Buildings,
                supplied,
                source.Starfighters,
                source.Regiments,
                source.SpecialForces,
                source.Officers,
                source.GameEvents,
                source.MessageDefinitions,
                source.EncyclopediaEntries,
                source.FactionThemes,
                source.OfficerTraits
            );
            UnitFactory sourceFactory = new(
                source.Buildings,
                supplied,
                source.Starfighters,
                source.Regiments,
                source.SpecialForces
            );
            UnitFactory derivedFactory = new(
                source.Buildings,
                derived.CapitalShips,
                source.Starfighters,
                source.Regiments,
                source.SpecialForces
            );
            CapitalShip captured = sourceFactory.Create<CapitalShip>(template.TypeID, "owner");
            derivedFactory.Create<CapitalShip>(template.TypeID, "owner");
            captured.Hyperdrives[0].CurrentHealth = 0;
            Assert.Greater(captured.GetOperationalHyperdrive(), 0);
            Assert.AreSame(template, derived.CapitalShips[0]);
        }

        [Test]
        public void BindStarfighterContent_LoadedSquadron_RebindsArtworkAndKeepsSavedEquipment()
        {
            Starfighter template = SerializationHelper.Deserialize<Starfighter>(
                "<Starfighter><TypeID>fighter</TypeID><FormationOrder>2</FormationOrder>"
                    + "<Components><Hyperdrive ComponentID='hyperdrive-1'><Rating>1</Rating></Hyperdrive>"
                    + "<Hyperdrive ComponentID='hyperdrive-2'><Rating>3</Rating></Hyperdrive></Components>"
                    + "<Model><ModelPath>Pack/Models/fighter</ModelPath>"
                    + "<HyperspaceVariantOffset>3</HyperspaceVariantOffset>"
                    + "<BurningEffect><ModelPath>Pack/Models/fighter-fire</ModelPath></BurningEffect>"
                    + "<BreakupModelPaths><Path>Pack/Models/fighter-breakup</Path><Path>Pack/Models/fighter-breakup-alt</Path></BreakupModelPaths>"
                    + "<DestructionEffect><FramePaths><Path>Pack/Effects/fighter-explosion</Path></FramePaths></DestructionEffect>"
                    + "<LevelOfDetails><LevelOfDetail><SpritePaths><Path>Pack/Sprites/near</Path></SpritePaths></LevelOfDetail>"
                    + "<LevelOfDetail><MaxScreenHeight>0.5</MaxScreenHeight><SpritePaths><Path>Pack/Sprites/middle</Path></SpritePaths></LevelOfDetail>"
                    + "<LevelOfDetail><MaxScreenHeight>0.25</MaxScreenHeight><SpritePaths><Path>Pack/Sprites/far</Path></SpritePaths></LevelOfDetail></LevelOfDetails></Model>"
                    + "</Starfighter>"
            );
            Starfighter loaded = new()
            {
                TypeID = template.TypeID,
                FormationOrder = 1,
                Hyperdrive = 2,
                BackupHyperdrive = 4,
            };
            GameDataCatalog catalog = TestGameData.Create(starfighters: new[] { template });

            catalog.BindStarfighterContent(new[] { loaded });

            Assert.AreEqual(1, loaded.FormationOrder);
            Assert.AreEqual(4, loaded.BackupHyperdrive);
            Assert.AreEqual(3, loaded.Model.HyperspaceVariantOffset);
            Assert.AreEqual(3, ((Starfighter)loaded.CreateCopy()).Model.HyperspaceVariantOffset);
            Assert.AreEqual("Pack/Models/fighter", loaded.Model.ModelPath);
            Assert.AreEqual("Pack/Models/fighter-fire", loaded.Model.BurningEffect.ModelPath);
            CollectionAssert.AreEqual(
                new[] { "Pack/Models/fighter-breakup", "Pack/Models/fighter-breakup-alt" },
                loaded.Model.BreakupModelPaths
            );
            CollectionAssert.AreEqual(
                new[] { "Pack/Effects/fighter-explosion" },
                loaded.Model.DestructionEffect.FramePaths
            );
            Assert.AreNotSame(template.Model.BreakupModelPaths, loaded.Model.BreakupModelPaths);
            Assert.AreNotSame(template.Model.DestructionEffect, loaded.Model.DestructionEffect);
            CollectionAssert.AreEqual(
                new[] { "Pack/Sprites/near" },
                loaded.Model.LevelOfDetails[0].SpritePaths
            );
            CollectionAssert.AreEqual(
                new[] { "Pack/Sprites/middle" },
                loaded.Model.LevelOfDetails[1].SpritePaths
            );
            CollectionAssert.AreEqual(
                new[] { "Pack/Sprites/far" },
                loaded.Model.LevelOfDetails[2].SpritePaths
            );
            Assert.AreNotSame(template.Model, loaded.Model);
            Assert.AreNotSame(
                template.Model.LevelOfDetails[2].SpritePaths,
                loaded.Model.LevelOfDetails[2].SpritePaths
            );
            XElement modelXml = XElement.Parse(SerializationHelper.Serialize(loaded.Model));
            CollectionAssert.AreEqual(
                new[] { "Pack/Sprites/near", "Pack/Sprites/middle", "Pack/Sprites/far" },
                modelXml
                    .Element("LevelOfDetails")
                    .Elements("LevelOfDetail")
                    .SelectMany(level =>
                        level.Element("SpritePaths").Elements("Path").Select(path => path.Value)
                    )
            );
            string saved = SerializationHelper.Serialize(loaded);
            StringAssert.Contains("<FormationOrder>1</FormationOrder>", saved);
            StringAssert.DoesNotContain("<Model>", saved);
            StringAssert.DoesNotContain("<HyperspaceVariantOffset>", saved);
        }

        /// <summary>
        /// Creates building.
        /// </summary>
        /// <param name="typeID">The type id.</param>
        /// <param name="upgrades">The upgrades.</param>
        /// <returns>The created building.</returns>
        private static Building CreateBuilding(string typeID, params string[] upgrades)
        {
            Building building = new Building { TypeID = typeID };
            building.Upgrades.AddRange(upgrades);
            return building;
        }

        /// <summary>
        /// Enumerates every building and production-type pairing outside the supported matrix.
        /// </summary>
        /// <returns>The invalid building capability combinations.</returns>
        private static IEnumerable<TestCaseData> InvalidBuildingProductionTypes()
        {
            IReadOnlyDictionary<BuildingType, ManufacturingType> validProductionTypes =
                new Dictionary<BuildingType, ManufacturingType>
                {
                    [BuildingType.None] = ManufacturingType.None,
                    [BuildingType.Mine] = ManufacturingType.None,
                    [BuildingType.Refinery] = ManufacturingType.None,
                    [BuildingType.Shipyard] = ManufacturingType.Ship,
                    [BuildingType.TrainingFacility] = ManufacturingType.Troop,
                    [BuildingType.ConstructionFacility] = ManufacturingType.Building,
                    [BuildingType.Defense] = ManufacturingType.None,
                    [BuildingType.Weapon] = ManufacturingType.None,
                    [BuildingType.Headquarters] = ManufacturingType.None,
                };

            return Enum.GetValues(typeof(BuildingType))
                .Cast<BuildingType>()
                .SelectMany(buildingType =>
                    Enum.GetValues(typeof(ManufacturingType))
                        .Cast<ManufacturingType>()
                        .Where(productionType =>
                            productionType != validProductionTypes[buildingType]
                        )
                        .Select(productionType =>
                            new TestCaseData(buildingType, productionType).SetName(
                                $"ValidateBuildingCapabilities_{buildingType}_{productionType}_ThrowsInvalidDataException"
                            )
                        )
                );
        }

        /// <summary>
        /// Creates a catalog with one officer nested in an event branch.
        /// </summary>
        /// <param name="officer">The officer to introduce.</param>
        /// <param name="alternative">Optional second definition in the opposite branch.</param>
        /// <returns>The catalog with the command trait available.</returns>
        private static GameDataCatalog CreateArrivalCatalog(
            Officer officer,
            Officer alternative = null
        )
        {
            GameDataCatalog source = TacticalTestData.CreateCatalog(TestConfig.Create());
            GameEvent arrival = new GameEvent
            {
                InstanceID = "arrival",
                Actions =
                {
                    new IfAction { Else = { new AddOfficerAction { Officer = officer } } },
                },
            };
            if (alternative != null)
                ((IfAction)arrival.Actions.Single()).Actions.Add(
                    new AddOfficerAction { Officer = alternative, PlanetInstanceID = "other" }
                );
            OfficerTraitDefinition trait = CreateTrait("command");
            trait.Modifiers.Add(
                new OfficerTraitModifier { Stat = OfficerTraitStat.Leadership, Amount = 5 }
            );
            return new GameDataCatalog(
                source.GameConfig,
                source.GenerationConfig,
                source.Factions,
                source.PlanetSectors,
                source.Buildings,
                source.CapitalShips,
                source.Starfighters,
                source.Regiments,
                source.SpecialForces,
                Array.Empty<Officer>(),
                new[] { arrival },
                source.MessageDefinitions,
                source.EncyclopediaEntries,
                source.FactionThemes,
                new[] { trait }
            );
        }

        /// <summary>
        /// Creates an officer trait with neutral modifier defaults.
        /// </summary>
        /// <param name="id">The trait identifier.</param>
        /// <returns>The created trait.</returns>
        private static OfficerTraitDefinition CreateTrait(string id) =>
            new OfficerTraitDefinition { ID = id };
    }
}
