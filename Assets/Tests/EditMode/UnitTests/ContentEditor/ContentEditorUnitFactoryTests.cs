using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorUnitFactoryTests
    {
        [TestCase("Officer", typeof(Officer))]
        [TestCase("SpecialForce", typeof(SpecialForces))]
        [TestCase("Regiment", typeof(Regiment))]
        [TestCase("CapitalShip", typeof(CapitalShip))]
        [TestCase("Starfighter", typeof(Starfighter))]
        [TestCase("Building", typeof(Building))]
        public void Create_UnitCategory_LoadsThroughTheEngineWithNoRuntimeAssignments(
            string kind,
            Type type
        )
        {
            XElement definition = ContentEditorUnitFactory.Create(kind);
            using StringReader text = new StringReader(definition.ToString());
            BaseSceneNode unit = (BaseSceneNode)new GameSerializer(type).Deserialize(text);

            Assert.IsTrue(string.IsNullOrEmpty(unit.DisplayImagePath));
            Assert.IsTrue(string.IsNullOrEmpty(unit.SmallDisplayImagePath));
            Assert.IsTrue(string.IsNullOrEmpty(unit.Description));
            Assert.IsNull(unit.ParentInstanceID);
            Assert.IsNull(unit.OwnerInstanceID);
            Assert.IsNull(((IMovable)unit).Movement);
            Assert.IsNull(definition.Element("ManufacturingStatus"));
            Assert.IsNull(definition.Element("ManufacturingProgress"));
            Assert.IsNull(definition.Element("ProducerPlanetID"));
            if (unit is IManufacturable manufacturable)
                Assert.IsEmpty(manufacturable.ManufacturingFactionInstanceIDs);
            else
                Assert.IsEmpty(((Officer)unit).RecruitingFactionInstanceIDs);
        }

        [Test]
        public void Create_Starfighter_ExposesEmptyCombatStatsAndACompleteSquadron()
        {
            XElement definition = ContentEditorUnitFactory.Create("Starfighter");
            using StringReader text = new StringReader(definition.ToString());
            Starfighter unit = (Starfighter)
                new GameSerializer(typeof(Starfighter)).Deserialize(text);

            Assert.AreEqual(0, unit.LaserCannon);
            Assert.AreEqual(0, unit.IonCannon);
            Assert.AreEqual(0, unit.Torpedoes);
            Assert.Greater(unit.MaxSquadronSize, 0);
            Assert.AreEqual(unit.MaxSquadronSize, unit.CurrentSquadronSize);
            XElement components = definition.Element("Components");
            Assert.IsNotNull(components?.Element(nameof(SublightEngine)));
            Assert.IsNotNull(components?.Element(nameof(ShieldGenerator)));
            Assert.IsNotNull(components?.Element(nameof(Hyperdrive)));
            Assert.IsNull(definition.Element(nameof(Starfighter.Hyperdrive)));
            Assert.IsNull(definition.Element("HyperdriveCount"));
            Assert.AreEqual(0, unit.Hyperdrive);
            Assert.IsNotNull(definition.Element(nameof(Starfighter.ConstructionCost)));
            Assert.IsNull(definition.Element("Roles"));
            Assert.IsNull(unit.Role);
        }

        [Test]
        public void Create_CapitalShip_StartsWithNoHardpointsOrCargo()
        {
            XElement definition = ContentEditorUnitFactory.Create("CapitalShip");
            using StringReader text = new StringReader(definition.ToString());
            CapitalShip unit = (CapitalShip)
                new GameSerializer(typeof(CapitalShip)).Deserialize(text);

            Assert.IsEmpty(unit.GetHardpoints());
            Assert.IsNotNull(definition.Element("Components")?.Element("Hardpoints"));
            Assert.IsNull(definition.Element("PrimaryWeapons"));
            foreach (HardpointWeaponType weapon in Enum.GetValues(typeof(HardpointWeaponType)))
            {
                Assert.AreEqual(0, unit.GetWeaponStrength(weapon));
                Assert.AreEqual(0, unit.GetWeaponRange(weapon));
            }
            Assert.AreEqual(unit.MaxHullStrength, unit.CurrentHullStrength);
            Assert.IsNull(definition.Element("HyperdriveCount"));
            Assert.IsNull(definition.Element("TractorBeamnRange"));
            Assert.IsNull(definition.Element("TractorBeamPower"));
            Assert.AreEqual(0, unit.Hyperdrive);
            Assert.IsNull(definition.Element("Officers"));
            Assert.IsNull(definition.Element("Starfighters"));
            Assert.IsFalse(unit.HasGravityWell);
            Assert.IsFalse(unit.CanDestroyPlanets);
        }

        [TestCase("Officer", typeof(Officer))]
        [TestCase("CapitalShip", typeof(CapitalShip))]
        [TestCase("Starfighter", typeof(Starfighter))]
        public void Create_BackgroundCapableUnit_ExposesEmptyBackgroundOverride(
            string kind,
            Type type
        )
        {
            XElement definition = ContentEditorUnitFactory.Create(kind);
            using StringReader text = new StringReader(definition.ToString());
            BaseSceneNode unit = (BaseSceneNode)new GameSerializer(type).Deserialize(text);

            Assert.IsNotNull(definition.Element("BackgroundImagePath"));
            Assert.IsTrue(
                string.IsNullOrEmpty(
                    unit switch
                    {
                        Officer officer => officer.BackgroundImagePath,
                        CapitalShip ship => ship.BackgroundImagePath,
                        Starfighter fighter => fighter.BackgroundImagePath,
                        _ => throw new InvalidOperationException(),
                    }
                )
            );
        }

        [Test]
        public void Create_Building_OmitsUnsupportedWeaponStrength()
        {
            XElement definition = ContentEditorUnitFactory.Create("Building");

            Assert.IsNull(definition.Element(nameof(Building.WeaponStrength)));
        }

        [Test]
        public void Create_UnsupportedCategory_RejectsCreation()
        {
            Assert.Throws<ArgumentException>(() => ContentEditorUnitFactory.Create("GameConfig"));
        }
    }
}
