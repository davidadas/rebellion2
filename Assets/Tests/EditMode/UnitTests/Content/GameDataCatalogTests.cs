using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class GameDataCatalogTests
    {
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

        [Test]
        public void ValidateBuildingCapabilities_MultipleProductionOutputs_AcceptsBuilding()
        {
            Building building = CreateBuilding("building");
            building.BuildingType = BuildingType.Shipyard;
            building.ProductionRates = new()
            {
                [ManufacturingType.Ship] = 4,
                [ManufacturingType.Building] = 6,
            };

            Assert.DoesNotThrow(() =>
                GameDataCatalog.ValidateBuildingCapabilities(new[] { building })
            );
        }

        [TestCase(ManufacturingType.None, 4)]
        [TestCase((ManufacturingType)100, 4)]
        [TestCase(ManufacturingType.Ship, -1)]
        public void ValidateBuildingCapabilities_InvalidProductionRate_ThrowsInvalidDataException(
            ManufacturingType productionType,
            int rate
        )
        {
            Building building = CreateBuilding("building");
            building.ProductionRates = new() { [productionType] = rate };

            Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateBuildingCapabilities(new[] { building })
            );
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

        [Test]
        public void ValidateOfficerTraits_InvalidTravelPercentage_ThrowsInvalidDataException()
        {
            OfficerTraitDefinition trait = CreateTrait("travel");
            trait.PersonnelTravelTimePercent = 0;

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                GameDataCatalog.ValidateOfficerTraits(new[] { trait }, new Officer[0])
            );

            StringAssert.Contains("travel-time percentage", exception.Message);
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
        /// Creates an officer trait with neutral modifier defaults.
        /// </summary>
        /// <param name="id">The trait identifier.</param>
        /// <returns>The created trait.</returns>
        private static OfficerTraitDefinition CreateTrait(string id) =>
            new OfficerTraitDefinition { ID = id };
    }
}
