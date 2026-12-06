using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using XmlDocument = global::System.Xml.XmlDocument;
using XmlNode = global::System.Xml.XmlNode;

namespace Rebellion.Tests.Game.Units
{
    [TestFixture]
    public class CapitalShipTests
    {
        private CapitalShip _capitalShip;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void Setup()
        {
            _capitalShip = new CapitalShip
            {
                StarfighterCapacity = 2,
                RegimentCapacity = 3,
                OwnerInstanceID = "FNALL1",
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                DamageControl = 10,
                MaxShieldStrength = 50,
                ShieldRechargeRate = 5,
                Hyperdrive = 2,
                SublightSpeed = 15,
                Maneuverability = 8,
                WeaponRecharge = 12,
                Bombardment = 20,
                HasGravityWell = false,
                DetectionRating = 25,
                UprisingDefense = 19,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
        }

        [Test]
        public void SerializeAndDeserialize_DamagedCapitalShip_PreservesDamageAndHullRepairSchedule()
        {
            _capitalShip.Hyperdrives = new Hyperdrive[]
            {
                new() { Rating = 2 },
                new() { Rating = 4 },
            };
            _capitalShip.SystemDamage = new CapitalShipSystemDamage
            {
                Shields = 2,
                Weapons = 3,
                TractorBeam = 4,
                Engines = 1,
                HyperdriveDamage = new[] { 1, 1 },
            };
            _capitalShip.NextRepairTick = 120;
            _capitalShip.RepairIntervalTicks = 30;
            string xml = SerializationHelper.Serialize(_capitalShip);
            StringAssert.DoesNotContain("<RepairDueTick>", xml);
            CapitalShip restored = SerializationHelper.Deserialize<CapitalShip>(xml);
            Assert.AreEqual(120, restored.NextRepairTick);
            Assert.AreEqual(30, restored.RepairIntervalTicks);
            Assert.AreEqual(12, restored.SystemDamage.Total);
        }

        [Test]
        public void SerializeAndDeserialize_LegacyShipWithoutSystemDamage_LoadsUndamagedSystems()
        {
            string xml = SerializationHelper.Serialize(_capitalShip);
            XmlDocument document = new();
            document.LoadXml(xml);
            XmlNode damage = document.DocumentElement.SelectSingleNode("SystemDamage");
            Assert.IsNotNull(damage);
            damage.ParentNode.RemoveChild(damage);
            CapitalShip restored = SerializationHelper.Deserialize<CapitalShip>(document.OuterXml);
            Assert.AreEqual(0, restored.SystemDamage.Total);
        }

        [Test]
        public void CreateCopy_SystemDamage_OwnsIndependentDamageRecord()
        {
            _capitalShip.SystemDamage.Engines = 2;
            CapitalShip copy = (CapitalShip)_capitalShip.CreateCopy();
            copy.SystemDamage.Engines = 0;
            Assert.AreEqual(2, _capitalShip.SystemDamage.Engines);
        }

        [Test]
        public void GetOperationalHyperdrive_DamagedPrimary_UsesInstalledBackup()
        {
            UnitFactory factory = TacticalTestData.CreateUnitFactory(TestConfig.Create());
            CapitalShip ship = factory.Create<CapitalShip>("ALCS008", "owner");
            ship.SystemDamage.SetHyperdriveDamage(0, 1);
            Assert.AreEqual(2, ship.GetOperationalHyperdrive());
        }

        [Test]
        public void GetOperationalHyperdrive_BothDrivesDamaged_ReturnsZero()
        {
            _capitalShip.Hyperdrive = 1;
            _capitalShip.SystemDamage.SetHyperdriveDamage(0, 1);
            _capitalShip.SystemDamage.SetHyperdriveDamage(1, 1);
            Assert.AreEqual(0, _capitalShip.GetOperationalHyperdrive());
        }

        [Test]
        public void Serialize_ReorderedDriveComponents_KeepsDamageOnItsComponentID()
        {
            const string xml =
                @"<CapitalShip>
  <SystemDamage><DriveDamage><Drive ComponentID=""backup"" Level=""1"" /></DriveDamage></SystemDamage>
  <Components>
    <Hyperdrive ComponentID=""main""><Rating>80</Rating></Hyperdrive>
    <Hyperdrive ComponentID=""backup""><Rating>140</Rating></Hyperdrive>
  </Components>
</CapitalShip>";
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(xml);
            ship.Hyperdrives = ship.Hyperdrives.Reverse().ToArray();

            XElement saved = XElement.Parse(SerializationHelper.Serialize(ship));
            XElement damage = saved.Element("SystemDamage");
            Assert.IsNull(damage.Element("HyperdriveDamage"));
            XElement drive = damage.Element("DriveDamage").Elements("Drive").Single();
            Assert.AreEqual("backup", (string)drive.Attribute("ComponentID"));
            Assert.AreEqual(1, (int)drive.Attribute("Level"));

            CapitalShip restored = SerializationHelper.Deserialize<CapitalShip>(saved.ToString());
            Assert.AreEqual("backup", restored.Hyperdrives[0].ComponentID);
            Assert.AreEqual(1, restored.SystemDamage.GetHyperdriveDamage(0));
            Assert.AreEqual(0, restored.SystemDamage.GetHyperdriveDamage(1));
            Assert.AreEqual(80, restored.GetOperationalHyperdrive());
        }

        [Test]
        public void Serialize_BankSequence_RoundTripsOrderedMuzzleSets()
        {
            const string xml =
                @"<CapitalShip><Components><Hardpoints><Hardpoint>
  <Muzzles><Muzzle>left</Muzzle><Muzzle>right</Muzzle></Muzzles>
  <Banks><Bank BankID='main'><WeaponType>Turbolaser</WeaponType><FiringSequence>
    <Step><Muzzles><Muzzle>right</Muzzle></Muzzles></Step>
    <Step><Muzzles><Muzzle>left</Muzzle><Muzzle>right</Muzzle></Muzzles></Step>
  </FiringSequence></Bank></Banks>
</Hardpoint></Hardpoints></Components></CapitalShip>";
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(xml);
            CapitalShip copy = (CapitalShip)ship.CreateCopy();
            string saved = SerializationHelper.Serialize(copy);
            CapitalShip restored = SerializationHelper.Deserialize<CapitalShip>(saved);
            List<WeaponFireStep> steps = restored
                .GetHardpoints()
                .Single()
                .Banks.Single()
                .FiringSequence;

            CollectionAssert.AreEqual(new[] { "right" }, steps[0].Muzzles);
            CollectionAssert.AreEqual(new[] { "left", "right" }, steps[1].Muzzles);
            Assert.AreNotSame(
                ship.GetHardpoints().Single().Banks.Single().FiringSequence[0].Muzzles,
                copy.GetHardpoints().Single().Banks.Single().FiringSequence[0].Muzzles
            );
        }

        [Test]
        public void Serialize_EmptyDriveSlot_PreservesTheLaterDriveAndItsDamage()
        {
            _capitalShip.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = 4 },
                null,
                new Hyperdrive { Rating = 10 },
            };
            _capitalShip.SystemDamage.SetHyperdriveDamage(0, 1);

            CapitalShip restored = SerializationHelper.Deserialize<CapitalShip>(
                SerializationHelper.Serialize(_capitalShip)
            );

            Assert.AreEqual(3, restored.Hyperdrives.Count);
            Assert.AreEqual(0, restored.GetHyperdriveRating(1));
            Assert.AreEqual(10, restored.GetOperationalHyperdrive());
        }

        [Test]
        public void GetOperationalHyperdriveCount_TwoInstalledDrives_CountsWorkingDrives()
        {
            _capitalShip.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = 4 },
                new Hyperdrive { Rating = 8 },
            };
            Assert.AreEqual(2, _capitalShip.GetOperationalHyperdriveCount());
            _capitalShip.SystemDamage.SetHyperdriveDamage(0, 1);

            Assert.AreEqual(8, _capitalShip.GetOperationalHyperdrive());
            Assert.AreEqual(1, _capitalShip.GetOperationalHyperdriveCount());
            _capitalShip.SystemDamage.SetHyperdriveDamage(1, 1);
            Assert.AreEqual(0, _capitalShip.GetOperationalHyperdriveCount());
        }

        [Test]
        public void GetOperationalHyperdrive_WithThreeDrives_UsesFirstWorkingDrive()
        {
            _capitalShip.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = 4 },
                new Hyperdrive { Rating = 8 },
                new Hyperdrive { Rating = 2 },
            };
            _capitalShip.SystemDamage.HyperdriveDamage = new[] { 1, 1 };

            Assert.AreEqual(2, _capitalShip.GetOperationalHyperdrive());

            CapitalShip copy = (CapitalShip)_capitalShip.CreateCopy();
            copy.SystemDamage.RepairComponent(1);
            copy.Hyperdrives[2].Rating = 3;
            Assert.AreEqual(8, copy.GetOperationalHyperdrive());
            Assert.AreEqual(2, _capitalShip.GetOperationalHyperdrive());
        }

        [Test]
        public void SerializeAndCopy_ComponentsList_PreservesPlacements()
        {
            const string xml =
                @"<CapitalShip>
  <MaximumVelocity X=""0"" Y=""0"" Z=""3"" />
  <Components>
    <SublightEngine><Position X=""1"" Y=""2"" Z=""3"" /></SublightEngine>
    <Hyperdrive><Rating>4</Rating></Hyperdrive>
    <SublightEngine>
      <ModelNodePath>Engines/Port</ModelNodePath>
      <Position X=""-1"" Y=""2"" Z=""3"" />
    </SublightEngine>
    <Hyperdrive><Rating>2</Rating></Hyperdrive>
  </Components>
</CapitalShip>";
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(xml);

            Assert.AreEqual(3, ship.SublightSpeed);
            CollectionAssert.AreEqual(
                new[] { 4, 2 },
                ship.Hyperdrives.Select(drive => drive.Rating)
            );
            CapitalShip copy = (CapitalShip)ship.CreateCopy();
            Assert.AreEqual(4, copy.GetComponents().Count);
            Assert.AreNotSame(ship.GetComponents()[2], copy.GetComponents()[2]);
            CapitalShip restored = SerializationHelper.Deserialize<CapitalShip>(
                SerializationHelper.Serialize(copy)
            );
            Assert.AreEqual(new System.Numerics.Vector3(1, 2, 3), restored.SublightEngine.Position);
            SublightEngine port = restored.GetComponents().OfType<SublightEngine>().Last();
            Assert.AreEqual("Engines/Port", port.ModelNodePath);
            Assert.AreEqual(new System.Numerics.Vector3(-1, 2, 3), port.Position);
        }

        [Test]
        public void SerializeAndCopy_MovementBoxAndExhaustNozzles_PreservesTheirPlacement()
        {
            const string xml =
                @"<CapitalShip>
  <MovementCollision>
    <Box>
      <Center X=""1"" Y=""0.5"" Z=""-2"" />
      <Size X=""6"" Y=""2"" Z=""14"" />
    </Box>
  </MovementCollision>
  <Components>
    <SublightEngine ComponentID=""main-engine"">
      <ExhaustNozzles>
        <Nozzle ModelNodePath=""Engines/Port"" Diameter=""0.75"" Effect=""BlueExhaust"" />
        <Nozzle ModelNodePath=""Engines/Starboard"" Diameter=""1.25"" />
      </ExhaustNozzles>
    </SublightEngine>
  </Components>
</CapitalShip>";
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(xml);
            CapitalShip copy = (CapitalShip)ship.CreateCopy();

            Assert.AreNotSame(ship.MovementCollision.Box, copy.MovementCollision.Box);
            Assert.AreNotSame(
                ship.SublightEngine.ExhaustNozzles,
                copy.SublightEngine.ExhaustNozzles
            );
            Assert.AreNotSame(
                ship.SublightEngine.ExhaustNozzles[0],
                copy.SublightEngine.ExhaustNozzles[0]
            );

            string saved = SerializationHelper.Serialize(copy);
            XElement collision = XElement.Parse(saved).Element("MovementCollision");
            CollectionAssert.AreEqual(
                new[] { "Box" },
                collision.Elements().Select(element => element.Name.LocalName)
            );
            CapitalShip restored = SerializationHelper.Deserialize<CapitalShip>(saved);
            Assert.AreEqual(
                new System.Numerics.Vector3(1, 0.5f, -2),
                restored.MovementCollision.Box.Center
            );
            Assert.AreEqual(
                new System.Numerics.Vector3(6, 2, 14),
                restored.MovementCollision.Box.Size
            );
            List<ExhaustNozzle> nozzles = restored.SublightEngine.ExhaustNozzles;
            CollectionAssert.AreEqual(
                new[] { "Engines/Port", "Engines/Starboard" },
                nozzles.Select(nozzle => nozzle.ModelNodePath)
            );
            CollectionAssert.AreEqual(
                new[] { 0.75f, 1.25f },
                nozzles.Select(nozzle => nozzle.Diameter)
            );
            Assert.AreEqual("BlueExhaust", nozzles[0].Effect);
        }

        [Test]
        public void Serialize_MovementCylinder_RoundTripsItsDimensions()
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><MovementCollision><Cylinder><Diameter>16</Diameter>"
                    + "<Height>2</Height></Cylinder></MovementCollision></CapitalShip>"
            );
            string saved = SerializationHelper.Serialize((CapitalShip)ship.CreateCopy());
            XElement collision = XElement.Parse(saved).Element("MovementCollision");
            XElement cylinder = collision.Elements().Single();

            Assert.AreEqual("Cylinder", cylinder.Name.LocalName);
            Assert.AreEqual(16, (float)cylinder.Element("Diameter"));
            Assert.AreEqual(2, (float)cylinder.Element("Height"));
        }

        [TestCase("<Cylinder /><Box />")]
        [TestCase("<Box /><Cylinder />")]
        public void Deserialize_TwoExplicitMovementShapes_RejectsTheAmbiguousDefinition(
            string shapes
        )
        {
            Exception error = Assert.Catch<Exception>(() =>
                SerializationHelper.Deserialize<CapitalShip>(
                    $"<CapitalShip><MovementCollision>{shapes}</MovementCollision></CapitalShip>"
                )
            );
            Assert.That(error.GetBaseException(), Is.TypeOf<System.IO.InvalidDataException>());
        }

        [Test]
        public void Deserialize_ComponentID_PreservesTheAuthoredKeyThroughCopyAndSave()
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><Components><SublightEngine ComponentID=\"port-engine\" />"
                    + "<Hardpoints><Hardpoint ComponentID=\"bow-turbolaser-1\" /></Hardpoints>"
                    + "</Components></CapitalShip>"
            );
            CapitalShip copy = (CapitalShip)ship.CreateCopy();
            CapitalShip restored = SerializationHelper.Deserialize<CapitalShip>(
                SerializationHelper.Serialize(copy)
            );

            Assert.AreEqual("port-engine", restored.SublightEngine.ComponentID);
            Assert.AreEqual("bow-turbolaser-1", restored.GetHardpoints()[0].ComponentID);
        }

        [Test]
        public void AssignName_ValidName_ReplacesDisplayNameAndMarksAssigned()
        {
            _capitalShip.DisplayName = "Generic Ship";

            _capitalShip.AssignName("Assigned Ship");

            Assert.AreEqual("Assigned Ship", _capitalShip.DisplayName);
            Assert.IsTrue(_capitalShip.HasAssignedName);
        }

        [Test]
        public void Serialize_InstalledTractorBeam_UsesTheShipLocalComponentID()
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><Components>"
                    + "<Hyperdrive ComponentID=\"drive\"><Rating>80</Rating></Hyperdrive>"
                    + "<TractorBeam ComponentID=\"emitter\"><Power>7</Power><Range>20</Range></TractorBeam>"
                    + "</Components></CapitalShip>"
            );

            CapitalShip copy = (CapitalShip)ship.CreateCopy();
            XElement xml = XElement.Parse(SerializationHelper.Serialize(copy));
            XElement beam = xml.Element("Components").Elements("TractorBeam").Single();
            Assert.AreEqual("emitter", (string)beam.Attribute("ComponentID"));
            Assert.AreEqual(7, (int)beam.Element("Power"));
            Assert.AreEqual(20, (int)beam.Element("Range"));
            Assert.IsNull(beam.Element("InstanceID"));
            Assert.IsNull(xml.Element("TractorBeamPower"));
            Assert.AreEqual(80, copy.Hyperdrive);
        }

        [Test]
        public void AssignName_WhitespaceName_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() => _capitalShip.AssignName(" "));
            Assert.IsFalse(_capitalShip.HasAssignedName);
        }

        [Test]
        public void AddStarfighter_WithinCapacity_AddsStarfighter()
        {
            Starfighter starfighter = new Starfighter();

            _capitalShip.AddStarfighter(starfighter);

            Assert.Contains(starfighter, _capitalShip.GetChildren<Starfighter>().ToList());
        }

        [Test]
        public void AddStarfighter_ExceedsCapacity_ThrowsException()
        {
            _capitalShip.AddStarfighter(new Starfighter());
            _capitalShip.AddStarfighter(new Starfighter());

            Assert.Throws<InvalidOperationException>(() =>
                _capitalShip.AddStarfighter(new Starfighter())
            );
        }

        [Test]
        public void AddRegiment_WithinCapacity_AddsRegiment()
        {
            Regiment regiment = new Regiment();

            _capitalShip.AddRegiment(regiment);

            Assert.Contains(regiment, _capitalShip.GetChildren<Regiment>().ToList());
        }

        [Test]
        public void AddRegiment_ExceedsCapacity_ThrowsException()
        {
            _capitalShip.AddRegiment(new Regiment());
            _capitalShip.AddRegiment(new Regiment());
            _capitalShip.AddRegiment(new Regiment());

            Assert.Throws<InvalidOperationException>(() =>
                _capitalShip.AddRegiment(new Regiment())
            );
        }

        [Test]
        public void AddOfficer_ValidOwner_AddsOfficer()
        {
            Officer officer = new Officer { OwnerInstanceID = "FNALL1" };

            _capitalShip.AddOfficer(officer);

            Assert.Contains(officer, _capitalShip.GetChildren<Officer>().ToList());
        }

        [Test]
        public void AddOfficer_InvalidOwner_ThrowsException()
        {
            Officer officer = new Officer { OwnerInstanceID = "INVALID", IsCaptured = false };

            Assert.Throws<SceneAccessException>(() => _capitalShip.AddOfficer(officer));
        }

        [Test]
        public void AddOfficer_CapturedEnemy_AddsOfficer()
        {
            Officer officer = new Officer { OwnerInstanceID = "INVALID", IsCaptured = true };

            _capitalShip.AddOfficer(officer);

            Assert.Contains(officer, _capitalShip.GetChildren<Officer>().ToList());
        }

        [Test]
        public void AddSpecialForces_ValidOwner_AddsSpecialForces()
        {
            SpecialForces specialForces = new SpecialForces { OwnerInstanceID = "FNALL1" };

            _capitalShip.AddSpecialForces(specialForces);

            Assert.Contains(specialForces, _capitalShip.GetChildren<SpecialForces>().ToList());
        }

        [Test]
        public void AddSpecialForces_InvalidOwner_ThrowsException()
        {
            SpecialForces specialForces = new SpecialForces { OwnerInstanceID = "INVALID" };

            Assert.Throws<SceneAccessException>(() => _capitalShip.AddSpecialForces(specialForces));
        }

        [Test]
        public void CanAcceptChild_CapturedEnemyOfficer_ReturnsTrue()
        {
            Officer officer = new Officer { OwnerInstanceID = "INVALID", IsCaptured = true };

            Assert.IsTrue(_capitalShip.CanAcceptChild(officer));
        }

        [Test]
        public void CanAcceptChild_UncapturedEnemyOfficer_ReturnsFalse()
        {
            Officer officer = new Officer { OwnerInstanceID = "INVALID", IsCaptured = false };

            Assert.IsFalse(_capitalShip.CanAcceptChild(officer));
        }

        [Test]
        public void CanAcceptChild_FriendlySpecialForces_ReturnsTrue()
        {
            SpecialForces specialForces = new SpecialForces { OwnerInstanceID = "FNALL1" };

            Assert.IsTrue(_capitalShip.CanAcceptChild(specialForces));
        }

        [Test]
        public void CanAcceptChild_EnemySpecialForces_ReturnsFalse()
        {
            SpecialForces specialForces = new SpecialForces { OwnerInstanceID = "INVALID" };

            Assert.IsFalse(_capitalShip.CanAcceptChild(specialForces));
        }

        [Test]
        public void CanAcceptChild_ShipUnderConstruction_ReturnsFalse()
        {
            _capitalShip.ManufacturingStatus = ManufacturingStatus.Building;

            Assert.IsFalse(_capitalShip.CanAcceptChild(new Officer { OwnerInstanceID = "FNALL1" }));
        }

        [Test]
        public void RemoveStarfighter_ExistingStarfighter_RemovesItFromFleet()
        {
            Starfighter starfighter = new Starfighter();
            _capitalShip.AddStarfighter(starfighter);

            _capitalShip.RemoveChild(starfighter);

            Assert.IsFalse(_capitalShip.GetChildren<Starfighter>().Contains(starfighter));
        }

        [Test]
        public void RemoveRegiment_ExistingRegiment_RemovesItFromFleet()
        {
            Regiment regiment = new Regiment();
            _capitalShip.AddRegiment(regiment);

            _capitalShip.RemoveChild(regiment);

            Assert.IsFalse(_capitalShip.GetChildren<Regiment>().Contains(regiment));
        }

        [Test]
        public void RemoveOfficer_ExistingOfficer_RemovesItFromFleet()
        {
            Officer officer = new Officer { OwnerInstanceID = "FNALL1" };
            _capitalShip.AddOfficer(officer);

            _capitalShip.RemoveChild(officer);

            Assert.IsFalse(_capitalShip.GetChildren<Officer>().Contains(officer));
        }

        [Test]
        public void RemoveSpecialForces_ExistingSpecialForces_RemovesItFromFleet()
        {
            SpecialForces specialForces = new SpecialForces { OwnerInstanceID = "FNALL1" };
            _capitalShip.AddSpecialForces(specialForces);

            _capitalShip.RemoveChild(specialForces);

            Assert.IsFalse(_capitalShip.GetChildren<SpecialForces>().Contains(specialForces));
        }

        [Test]
        public void GetChildren_FleetWithChildren_ReturnsAllChildNodes()
        {
            Officer officer = new Officer { OwnerInstanceID = "FNALL1" };
            Starfighter starfighter = new Starfighter();
            Regiment regiment = new Regiment();
            SpecialForces specialForces = new SpecialForces { OwnerInstanceID = "FNALL1" };

            _capitalShip.AddOfficer(officer);
            _capitalShip.AddStarfighter(starfighter);
            _capitalShip.AddRegiment(regiment);
            _capitalShip.AddSpecialForces(specialForces);

            IEnumerable<ISceneNode> children = _capitalShip.GetChildren();

            CollectionAssert.AreEquivalent(
                new ISceneNode[] { officer, starfighter, regiment, specialForces },
                children,
                "CapitalShip should return correct children."
            );
        }

        [Test]
        public void AddChild_ValidStarfighter_AddsToFleet()
        {
            Starfighter starfighter = new Starfighter();

            _capitalShip.AddChild(starfighter);

            Assert.Contains(starfighter, _capitalShip.GetChildren<Starfighter>().ToList());
        }

        [Test]
        public void AddChild_ValidRegiment_AddsToFleet()
        {
            Regiment regiment = new Regiment();

            _capitalShip.AddChild(regiment);

            Assert.Contains(regiment, _capitalShip.GetChildren<Regiment>().ToList());
        }

        [Test]
        public void AddChild_ValidOfficer_AddsToFleet()
        {
            Officer officer = new Officer { OwnerInstanceID = "FNALL1" };

            _capitalShip.AddChild(officer);

            Assert.Contains(officer, _capitalShip.GetChildren<Officer>().ToList());
        }

        [Test]
        public void AddChild_ValidSpecialForces_AddsToFleet()
        {
            SpecialForces specialForces = new SpecialForces { OwnerInstanceID = "FNALL1" };

            _capitalShip.AddChild(specialForces);

            Assert.Contains(specialForces, _capitalShip.GetChildren<SpecialForces>().ToList());
        }

        [Test]
        public void AddChild_InvalidOwner_ThrowsException()
        {
            Officer officer = new Officer { OwnerInstanceID = "INVALID" };

            Assert.Throws<SceneAccessException>(() => _capitalShip.AddChild(officer));
        }

        [Test]
        public void RemoveChild_ExistingStarfighter_RemovesIt()
        {
            Starfighter starfighter = new Starfighter();
            _capitalShip.AddChild(starfighter);

            _capitalShip.RemoveChild(starfighter);

            Assert.IsFalse(_capitalShip.GetChildren<Starfighter>().Contains(starfighter));
        }

        [Test]
        public void RemoveChild_ExistingRegiment_RemovesIt()
        {
            Regiment regiment = new Regiment();
            _capitalShip.AddChild(regiment);

            _capitalShip.RemoveChild(regiment);

            Assert.IsFalse(_capitalShip.GetChildren<Regiment>().Contains(regiment));
        }

        [Test]
        public void RemoveChild_ExistingOfficer_RemovesIt()
        {
            Officer officer = new Officer { OwnerInstanceID = "FNALL1" };
            _capitalShip.AddChild(officer);

            _capitalShip.RemoveChild(officer);

            Assert.IsFalse(_capitalShip.GetChildren<Officer>().Contains(officer));
        }

        [Test]
        public void RemoveChild_ExistingSpecialForces_RemovesIt()
        {
            SpecialForces specialForces = new SpecialForces { OwnerInstanceID = "FNALL1" };
            _capitalShip.AddChild(specialForces);

            _capitalShip.RemoveChild(specialForces);

            Assert.IsFalse(_capitalShip.GetChildren<SpecialForces>().Contains(specialForces));
        }

        [Test]
        public void CreateCopy_BackgroundImagePath_PreservesOverride()
        {
            _capitalShip.BackgroundImagePath = "Pack/Art/capital-ship-background";

            CapitalShip copy = (CapitalShip)_capitalShip.CreateCopy();

            Assert.AreEqual(_capitalShip.BackgroundImagePath, copy.BackgroundImagePath);
        }

        [Test]
        public void SerializeAndDeserialize_CapitalShipWithChildren_MaintainsState()
        {
            _capitalShip.ManufacturingQueueSequence = 7;
            _capitalShip.NextRepairTick = 42;
            _capitalShip.RepairIntervalTicks = 30;
            _capitalShip.ShipNamePoolID = "POOL";
            _capitalShip.AssignName("Named Ship");
            Officer officer = new Officer { OwnerInstanceID = "FNALL1" };
            Starfighter starfighter = new Starfighter();
            Regiment regiment = new Regiment();
            SpecialForces specialForces = new SpecialForces { OwnerInstanceID = "FNALL1" };

            _capitalShip.AddOfficer(officer);
            _capitalShip.AddStarfighter(starfighter);
            _capitalShip.AddRegiment(regiment);
            _capitalShip.AddSpecialForces(specialForces);

            string serialized = SerializationHelper.Serialize(_capitalShip);
            CapitalShip deserialized = SerializationHelper.Deserialize<CapitalShip>(serialized);

            Assert.AreEqual(
                _capitalShip.StarfighterCapacity,
                deserialized.StarfighterCapacity,
                "StarfighterCapacity should be correctly deserialized."
            );
            Assert.AreEqual(
                _capitalShip.RegimentCapacity,
                deserialized.RegimentCapacity,
                "RegimentCapacity should be correctly deserialized."
            );
            Assert.AreEqual(
                _capitalShip.OwnerInstanceID,
                deserialized.OwnerInstanceID,
                "OwnerInstanceID should be correctly deserialized."
            );
            Assert.AreEqual(
                _capitalShip.ManufacturingQueueSequence,
                deserialized.ManufacturingQueueSequence,
                "ManufacturingQueueSequence should be correctly deserialized."
            );
            Assert.AreEqual(_capitalShip.UprisingDefense, deserialized.UprisingDefense);
            Assert.AreEqual(_capitalShip.NextRepairTick, deserialized.NextRepairTick);
            Assert.AreEqual(_capitalShip.RepairIntervalTicks, deserialized.RepairIntervalTicks);
            Assert.AreEqual("POOL", deserialized.ShipNamePoolID);
            Assert.AreEqual("Named Ship", deserialized.DisplayName);
            Assert.IsTrue(deserialized.HasAssignedName);
            Assert.AreEqual(
                _capitalShip.GetChildren<Officer>().Count,
                deserialized.GetChildren<Officer>().Count,
                "Officers should be correctly deserialized."
            );
            Assert.AreEqual(
                _capitalShip.GetChildren<SpecialForces>().Count,
                deserialized.GetChildren<SpecialForces>().Count,
                "SpecialForces should be correctly deserialized."
            );
            Assert.AreEqual(
                _capitalShip.GetChildren<Starfighter>().Count,
                deserialized.GetChildren<Starfighter>().Count,
                "Starfighters should be correctly deserialized."
            );
            Assert.AreEqual(
                _capitalShip.GetChildren<Regiment>().Count,
                deserialized.GetChildren<Regiment>().Count,
                "Regiments should be correctly deserialized."
            );
            Assert.AreEqual(
                _capitalShip.GetChildren<SpecialForces>().Count,
                deserialized.GetChildren<SpecialForces>().Count,
                "SpecialForces should be correctly deserialized."
            );
        }

        [Test]
        public void SetManufacturingStatus_BuildingToComplete_UpdatesSuccessfully()
        {
            _capitalShip.ManufacturingStatus = ManufacturingStatus.Building;

            ((IManufacturable)_capitalShip).SetManufacturingStatus(ManufacturingStatus.Complete);

            Assert.AreEqual(ManufacturingStatus.Complete, _capitalShip.ManufacturingStatus);
        }

        [Test]
        public void SetManufacturingStatus_CompleteToBuilding_ThrowsException()
        {
            _capitalShip.ManufacturingStatus = ManufacturingStatus.Complete;

            Assert.Throws<InvalidOperationException>(() =>
                ((IManufacturable)_capitalShip).SetManufacturingStatus(ManufacturingStatus.Building)
            );
        }

        [Test]
        public void GetStarfighterCapacity_DefaultCapitalShip_ReturnsExpectedValue()
        {
            int capacity = _capitalShip.GetStarfighterCapacity();

            Assert.AreEqual(2, capacity);
        }

        [Test]
        public void GetCurrentStarfighterCount_NoStarfighters_ReturnsZero()
        {
            int count = _capitalShip.GetCurrentStarfighterCount();

            Assert.AreEqual(0, count);
        }

        [Test]
        public void GetCurrentStarfighterCount_WithStarfighters_ReturnsCorrectCount()
        {
            _capitalShip.AddStarfighter(new Starfighter());
            _capitalShip.AddStarfighter(new Starfighter());

            int count = _capitalShip.GetCurrentStarfighterCount();

            Assert.AreEqual(2, count);
        }

        [Test]
        public void GetRegimentCapacity_DefaultCapitalShip_ReturnsExpectedValue()
        {
            int capacity = _capitalShip.GetRegimentCapacity();

            Assert.AreEqual(3, capacity);
        }

        [Test]
        public void GetCurrentRegimentCount_NoRegiments_ReturnsZero()
        {
            int count = _capitalShip.GetCurrentRegimentCount();

            Assert.AreEqual(0, count);
        }

        [Test]
        public void GetCurrentRegimentCount_WithRegiments_ReturnsCorrectCount()
        {
            _capitalShip.AddRegiment(new Regiment());
            _capitalShip.AddRegiment(new Regiment());

            int count = _capitalShip.GetCurrentRegimentCount();

            Assert.AreEqual(2, count);
        }

        [Test]
        public void Deserialize_MultipleComponents_UsesEveryWorkingComponentInEitherOrder()
        {
            const string engine =
                "<SublightEngine ComponentID='aft-engine'><Thrust>4</Thrust></SublightEngine>";
            const string otherEngine =
                "<SublightEngine ComponentID='bow-engine'><Thrust>3</Thrust></SublightEngine>";
            const string bay =
                "<StarfighterBay ComponentID='ventral'><Capacity>2</Capacity><LaunchDelaySeconds>3</LaunchDelaySeconds></StarfighterBay>";
            const string otherBay =
                "<StarfighterBay ComponentID='dorsal'><Capacity>5</Capacity><LaunchDelaySeconds>7</LaunchDelaySeconds></StarfighterBay>";
            const string damaged =
                "<SublightEngine ComponentID='damaged'><CurrentHealth>0</CurrentHealth><Thrust>30</Thrust></SublightEngine>";
            foreach (
                string equipment in new[]
                {
                    engine + bay + otherEngine + otherBay,
                    otherBay + otherEngine + bay + engine,
                }
            )
            {
                CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                    "<CapitalShip><MaximumVelocity X='0' Y='0' Z='9'/><Components>"
                        + equipment
                        + damaged
                        + "</Components></CapitalShip>"
                );
                Assert.AreEqual(7, ship.SublightSpeed);
                Assert.AreEqual(7, ship.StarfighterCapacity);
                ship.SublightSpeed = 6;
                Assert.AreEqual(6, ship.SublightSpeed);
                Assert.That(
                    ship.GetComponents()
                        .OfType<StarfighterBay>()
                        .Select(component => component.LaunchDelaySeconds),
                    Is.EquivalentTo(new[] { 3.0, 7.0 })
                );
            }
        }

        [Test]
        public void Deserialize_PositionedHardpoints_ReadsStrengthByFacingAndPreservesRange()
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><Components><Hardpoints><HardpointGroup GroupID='battery'>"
                    + "<Hardpoint><Position X=\"-1\" Y=\"0.5\" Z=\"0\"/><FacingDegrees>270</FacingDegrees>"
                    + "<FiringArcs><Arc><StartDegrees>310</StartDegrees><SweepDegrees>100</SweepDegrees></Arc></FiringArcs>"
                    + "<Banks><Bank BankID='main'><WeaponType>Turbolaser</WeaponType><Projectile><Damage>30</Damage></Projectile>"
                    + "<Range>16777217</Range><RandomCooldownSeconds Min=\"6.4\" Max=\"9.6\" />"
                    + "</Bank></Banks></Hardpoint></HardpointGroup>"
                    + "</Hardpoints></Components></CapitalShip>"
            );

            Assert.AreEqual(
                30,
                ship.GetWeaponStrength(HardpointWeaponType.Turbolaser, TacticalWeaponArc.Port)
            );
            Assert.AreEqual(
                0,
                ship.GetWeaponStrength(HardpointWeaponType.Turbolaser, TacticalWeaponArc.Starboard)
            );
            Assert.AreEqual(16777217, ship.GetWeaponRange(HardpointWeaponType.Turbolaser));
            string saved = SerializationHelper.Serialize(ship);
            StringAssert.Contains("<FacingDegrees>270</FacingDegrees>", saved);
            StringAssert.Contains("<FiringArcs>", saved);
            StringAssert.Contains("<Arc>", saved);
            Assert.AreEqual(100, ship.GetHardpoints()[0].FiringArcs[0].SweepDegrees);
            XElement savedMount = XElement
                .Parse(saved)
                .Element("Components")
                .Element("Hardpoints")
                .Element("HardpointGroup")
                .Element("Hardpoint");
            Assert.That(savedMount.Element("Weapon"), Is.Null);
            XElement savedBank = savedMount.Element("Banks").Element("Bank");
            Assert.That((double)savedBank.Element("Range"), Is.EqualTo(16777217));
            XElement cooldown = savedBank.Element("RandomCooldownSeconds");
            Assert.That((double)cooldown.Attribute("Min"), Is.EqualTo(6.4));
            Assert.That((double)cooldown.Attribute("Max"), Is.EqualTo(9.6));
            Assert.That(savedBank.Element("MinCooldownSeconds"), Is.Null);
            Assert.That(savedBank.Element("MaxCooldownSeconds"), Is.Null);
        }

        [Test]
        public void SerializeAndCopy_AuthoredShipEquipment_PreservesGroupsBanksAndRoutes()
        {
            const string xml =
                @"
<CapitalShip>
  <MaximumVelocity X=""0"" Y=""5"" Z=""100"" />
  <TurnTimeSeconds Pitch=""163"" Yaw=""188"" Roll=""139"" />
  <ForwardAccelerationTimeSeconds>20</ForwardAccelerationTimeSeconds>
  <RotationDampingSeconds>1</RotationDampingSeconds>
  <Components>
    <Hardpoints>
      <HardpointGroup GroupID='battery'>
        <Hardpoint>
          <Health>580.92</Health>
          <CurrentHealth>0</CurrentHealth>
          <ModelNodePath>detail0/TurretIon001</ModelNodePath>
          <DestroyedModelNodePath>detail0/TurretIon001-destroyed</DestroyedModelNodePath>
          <Bounds><Size X=""1"" Y=""2"" Z=""3"" /></Bounds>
          <Targeting BaseFovDegrees=""90"" BarrelFovDegrees=""180"" IdleResetDelaySeconds=""5"" />
          <Muzzles><Muzzle>Barrel/Muzzle01</Muzzle><Muzzle>Barrel/Muzzle02</Muzzle></Muzzles>
          <Banks>
            <Bank BankID='main'>
              <WeaponType>IonCannon</WeaponType><Range>6500</Range>
              <RandomCooldownSeconds Min=""6.4"" Max=""9.6"" />
              <Projectile>
                <Damage>900</Damage><Speed>8500</Speed><LifetimeSeconds>0.8</LifetimeSeconds>
                <DamageType>Ion_Impact_Damage</DamageType>
                <ModelPath>Pack/Models/ion-bolt</ModelPath>
                <TrailEffect><ModelPath>Pack/Effects/ion-trail</ModelPath></TrailEffect>
                <ShieldImpactEffect><FramePaths><Path>Pack/Effects/ion-hit</Path></FramePaths></ShieldImpactEffect>
                <DamageFactors Hull=""0"" Shield=""1"" Subsystem=""1"" />
                <Shockwave InnerRadius=""12"" OuterRadius=""60"" Speed=""250"" />
              </Projectile>
            </Bank>
            <Bank BankID='alternate'>
              <WeaponType>IonCannon</WeaponType><Range>5000</Range>
              <RandomCooldownSeconds Min=""3.2"" Max=""4.8"" />
            </Bank>
          </Banks>
        </Hardpoint>
        <Hardpoint><ModelNodePath>detail0/TurretIon002</ModelNodePath></Hardpoint>
      </HardpointGroup>
      <Hardpoint><ModelNodePath>detail0/TurretAA001</ModelNodePath></Hardpoint>
    </Hardpoints>
    <StarfighterBay>
      <LaunchDelaySeconds>9</LaunchDelaySeconds>
      <LaunchPaths><LaunchPath PathName=""Bay01"" Reverse=""true"" /></LaunchPaths>
      <RecoveryPaths><RecoveryPath PathName=""Bay01"" /></RecoveryPaths>
      <DockingPorts>
        <DockingPort ComponentID=""Main Hangar Dock 1"">
          <Slots><Slot ModelNodePath=""MainHangarDock01/Slot01"" /></Slots>
          <ApproachPaths><ApproachPath PathName=""Bay01"" /></ApproachPaths>
        </DockingPort>
      </DockingPorts>
    </StarfighterBay>
    <DockingPort ComponentID=""Hull Dock"">
      <Slots><Slot ModelNodePath=""HullDock/Slot01"" /></Slots>
      <ApproachPaths><ApproachPath PathName=""Bay01"" /></ApproachPaths>
    </DockingPort>
  </Components>
  <FlightPaths>
    <Path Name=""Bay01""><Waypoint X=""-150"" Y=""-200"" Z=""1400"" Radius=""50"" /></Path>
  </FlightPaths>
</CapitalShip>";
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(xml);
            var copy = (CapitalShip)ship.CreateCopy();
            Hardpoint turret = copy.GetHardpoints()[0];
            Assert.That(
                copy.GetHardpoints().Select(mount => mount.GroupID),
                Is.EqualTo(new[] { "battery", "battery", null })
            );
            Assert.That(turret.UsesTimedFire, Is.True);
            Assert.That(
                turret.Banks.Select(bank => bank.BankID),
                Is.EqualTo(new[] { "main", "alternate" })
            );
            string serialized = SerializationHelper.Serialize(copy);
            StringAssert.Contains("GroupID=\"battery\"", serialized);
            StringAssert.Contains("BankID=\"alternate\"", serialized);
            Assert.That(
                turret.Banks.Select(bank => bank.Range),
                Is.EqualTo(new double[] { 6500, 5000 })
            );
            Assert.That(turret.Health, Is.EqualTo(580.92));
            Assert.That(turret.CurrentHealth, Is.EqualTo(0));

            Assert.That(turret.Banks[0].MinCooldownSeconds, Is.EqualTo(6.4));
            Assert.That(turret.Banks[1].MaxCooldownSeconds, Is.EqualTo(4.8));
            turret.Banks[0].RandomCooldownSeconds.Min = 7;
            Assert.That(
                ship.GetHardpoints()[0].Banks[0].RandomCooldownSeconds.Min,
                Is.EqualTo(6.4)
            );
            Assert.That(copy.StarfighterBay.LaunchDelaySeconds, Is.EqualTo(9));
            copy.StarfighterBay.LaunchDelaySeconds = 9.25;
            Assert.That(ship.StarfighterBay.LaunchDelaySeconds, Is.EqualTo(9));

            turret.Banks[0].Projectile.Shockwave.OuterRadius = 75;
            copy.FlightPaths[0].Waypoints[0].Radius = 40;
            copy.StarfighterBay.DockingPorts[0].ApproachPaths[0].Reverse = true;
            Assert.That(
                ship.GetHardpoints()[0].Banks[0].Projectile.Shockwave.OuterRadius,
                Is.EqualTo(60)
            );
            Assert.That(ship.FlightPaths[0].Waypoints[0].Radius, Is.EqualTo(50));
            Assert.That(ship.StarfighterBay.DockingPorts[0].ApproachPaths[0].Reverse, Is.Null);

            string saved = SerializationHelper.Serialize(copy);
            XElement equipment = XElement.Parse(saved).Element("Components");
            XElement group = equipment.Element("Hardpoints").Element("HardpointGroup");
            Assert.That(group.Elements("Hardpoint").Count(), Is.EqualTo(2));
            Assert.That(group.Descendants("Bank").Count(), Is.EqualTo(2));
            Assert.That(group.Descendants("Weapon"), Is.Empty);
            Assert.That(
                (string)equipment.Descendants("LaunchPath").Single().Attribute("PathName"),
                Is.EqualTo("Bay01")
            );

            CapitalShip restored = SerializationHelper.Deserialize<CapitalShip>(saved);
            Assert.That(restored.TurnTimeSeconds.Yaw, Is.EqualTo(188));
            Assert.That(XElement.Parse(saved).Element("Flight"), Is.Null);
            Assert.That(
                restored.GetHardpoints()[0].Banks[0].RandomCooldownSeconds.Min,
                Is.EqualTo(7)
            );
            Assert.That(restored.StarfighterBay.LaunchDelaySeconds, Is.EqualTo(9.25));
            ProjectileData projectile = restored.GetHardpoints()[0].Banks[0].Projectile;
            Assert.That(projectile.Shockwave.OuterRadius, Is.EqualTo(75));
            Assert.That(projectile.ModelPath, Is.EqualTo("Pack/Models/ion-bolt"));
            Assert.That(projectile.TrailEffect.ModelPath, Is.EqualTo("Pack/Effects/ion-trail"));
            Assert.That(
                projectile.ShieldImpactEffect.FramePaths,
                Is.EqualTo(new[] { "Pack/Effects/ion-hit" })
            );
            Assert.That(restored.FlightPaths[0].Waypoints[0].Radius, Is.EqualTo(40));
            Assert.That(restored.StarfighterBay.DockingPorts[0].ApproachPaths[0].Reverse, Is.True);
            Assert.That(
                restored.GetComponents().OfType<DockingPort>().Single().ComponentID,
                Is.EqualTo("Hull Dock")
            );
        }

        [Test]
        public void SerializeAndCopy_TurretPivots_PreservesAuthoredTravel()
        {
            const string mount = "<ModelNodePath>detail0/TurretIon001</ModelNodePath>";
            const string yaw =
                "<YawPivot><ModelNodePath>detail0/TurretIon001</ModelNodePath>"
                + "<SpeedDegreesPerSecond>40</SpeedDegreesPerSecond></YawPivot>";
            const string pitch =
                "<PitchPivot><ModelNodePath>detail0/TurretIon001/TurretIon001-arm</ModelNodePath>"
                + "<MinDegrees>-10</MinDegrees><MaxDegrees>80</MaxDegrees>"
                + "<SpeedDegreesPerSecond>30</SpeedDegreesPerSecond></PitchPivot>";
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                $"<CapitalShip><Components><Hardpoints><Hardpoint>{mount}{yaw}{pitch}</Hardpoint></Hardpoints></Components></CapitalShip>"
            );
            var copy = (CapitalShip)ship.CreateCopy();

            Hardpoint original = ship.GetHardpoints().Single();
            Hardpoint copied = copy.GetHardpoints().Single();
            Assert.AreNotSame(original.YawPivot, copied.YawPivot);
            Assert.AreNotSame(original.PitchPivot, copied.PitchPivot);

            XElement saved = XElement
                .Parse(SerializationHelper.Serialize(copy))
                .Descendants("Hardpoint")
                .Single();
            Assert.That(XNode.DeepEquals(XElement.Parse(yaw), saved.Element("YawPivot")));
            Assert.That(XNode.DeepEquals(XElement.Parse(pitch), saved.Element("PitchPivot")));
            TestContext.WriteLine(
                new XElement(
                    "Hardpoint",
                    saved.Element("ModelNodePath"),
                    saved.Element("YawPivot"),
                    saved.Element("PitchPivot")
                )
            );
        }

        [Test]
        public void GetWeaponStrength_WeaponRangeValues_IgnoresRange()
        {
            _capitalShip.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, 10, 20, 30, 40, 900);
            _capitalShip.SetPrimaryWeapon(HardpointWeaponType.IonCannon, 1, 2, 3, 4, 900);
            _capitalShip.SetPrimaryWeapon(HardpointWeaponType.LaserCannon, 5, 0, 0, 0, 900);

            int strength = _capitalShip.GetWeaponStrength();

            Assert.AreEqual(115, strength);
        }

        [Test]
        public void GetCombatValue_ImperialStarDestroyerAndCorvette_ValuesDurability()
        {
            CapitalShip starDestroyer = CreateCombatShip(480, 2750, 300);
            CapitalShip corvette = CreateCombatShip(450, 500, 200);

            Assert.AreEqual(1209, starDestroyer.GetCombatValue());
            Assert.AreEqual(561, corvette.GetCombatValue());
            Assert.Greater(starDestroyer.GetCombatValue(), corvette.GetCombatValue() * 2);
        }

        [TestCase(0)]
        [TestCase(100)]
        public void CalculateCombatValue_WithNoRemainingHull_ReturnsZero(int shieldStrength)
        {
            CapitalShip ship = CreateCombatShip(100, 100, shieldStrength);

            int value = ship.CalculateCombatValue(0);

            Assert.Zero(value);
        }

        [Test]
        public void CalculateCombatValue_WithRequestedHull_PreservesCurrentHull()
        {
            CapitalShip ship = CreateCombatShip(100, 100, 100);

            int value = ship.CalculateCombatValue(25);

            Assert.AreEqual(111, value);
            Assert.AreEqual(100, ship.CurrentHullStrength);
        }

        [Test]
        public void GetCombatValue_WithShieldStrength_IncreasesValue()
        {
            CapitalShip unshielded = CreateCombatShip(100, 100, 0);
            CapitalShip shielded = CreateCombatShip(100, 100, 100);

            Assert.AreEqual(100, unshielded.GetCombatValue());
            Assert.AreEqual(141, shielded.GetCombatValue());
        }

        [Test]
        public void GetCombatValue_WithHullDamage_UsesRemainingDurability()
        {
            CapitalShip ship = CreateCombatShip(100, 100, 0);
            ship.CurrentHullStrength = 25;

            Assert.AreEqual(50, ship.GetCombatValue());
        }

        [Test]
        public void GetCombatValue_WithNoRemainingHull_ReturnsZero()
        {
            CapitalShip ship = CreateCombatShip(100, 100, 100);
            ship.CurrentHullStrength = 0;

            Assert.Zero(ship.GetCombatValue());
            Assert.Zero(ship.GetProjectedCombatValue());
        }

        [Test]
        public void GetProjectedCombatValue_BuildingShip_UsesMaximumDurability()
        {
            CapitalShip ship = CreateCombatShip(100, 100, 0);
            ship.ManufacturingStatus = ManufacturingStatus.Building;
            ship.CurrentHullStrength = 0;

            Assert.Zero(ship.GetCombatValue());
            Assert.AreEqual(100, ship.GetProjectedCombatValue());
        }

        [Test]
        public void ConfiguredCapitalShip_Default_PreservesCombatAndMovementStatistics()
        {
            Assert.AreEqual(12, _capitalShip.WeaponRecharge);
            Assert.AreEqual(20, _capitalShip.Bombardment);
            Assert.AreEqual(100, _capitalShip.CurrentHullStrength);
            Assert.AreEqual(10, _capitalShip.DamageControl);
            Assert.AreEqual(50, _capitalShip.MaxShieldStrength);
            Assert.AreEqual(5, _capitalShip.ShieldRechargeRate);
            Assert.AreEqual(2, _capitalShip.Hyperdrive);
            Assert.AreEqual(15, _capitalShip.SublightSpeed);
            Assert.AreEqual(8, _capitalShip.Maneuverability);
            Assert.IsFalse(_capitalShip.HasGravityWell);
            Assert.AreEqual(25, _capitalShip.DetectionRating);
        }

        /// <summary>
        /// Creates combat ship.
        /// </summary>
        /// <param name="attackStrength">The attack strength.</param>
        /// <param name="hullStrength">The hull strength.</param>
        /// <param name="shieldStrength">The shield strength.</param>
        /// <returns>The created combat ship.</returns>
        private static CapitalShip CreateCombatShip(
            int attackStrength,
            int hullStrength,
            int shieldStrength
        )
        {
            CapitalShip ship = new CapitalShip
            {
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = hullStrength,
                CurrentHullStrength = hullStrength,
                MaxShieldStrength = shieldStrength,
            };
            ship.SetPrimaryWeaponStrength(
                HardpointWeaponType.Turbolaser,
                TacticalWeaponArc.Forward,
                attackStrength
            );
            return ship;
        }
    }
} // namespace Rebellion.Tests.Game.Units
