using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Units
{
    [TestFixture]
    public class StarfighterTests
    {
        private Starfighter _starfighter;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _starfighter = new Starfighter
            {
                InstanceID = "STARFIGHTER1",
                OwnerInstanceID = "FACTION1",
                ConstructionCost = 200,
                MaintenanceCost = 15,
                BaseBuildSpeed = 8,
                ResearchOrder = 2,
                ResearchDifficulty = 24,
                UprisingDefense = 7,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                DetectionRating = 50,
                Bombardment = 30,
                ShieldStrength = 40,
                Hyperdrive = 3,
                SublightSpeed = 80,
                Agility = 70,
                LaserCannon = 20,
                IonCannon = 15,
                Torpedoes = 10,
                LaserRange = 5,
                IonRange = 4,
                TorpedoRange = 6,
                Movement = null,
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingProgress = 0,
                ProducerOwnerID = "PRODUCER1",
            };
        }

        [Test]
        public void CreateCopy_WithFormationMetadata_CopiesRoleAndPriority()
        {
            Starfighter source = new Starfighter
            {
                Role = StarfighterRole.Bomber,
                FormationOrder = 7,
            };

            Starfighter copy = (Starfighter)source.CreateCopy();

            Assert.AreEqual(source.Role, copy.Role);
            Assert.AreEqual(7, copy.FormationOrder);
            copy.Role = StarfighterRole.Interceptor;
            copy.FormationOrder = null;
            Assert.AreEqual(StarfighterRole.Bomber, source.Role);
            Assert.AreEqual(7, source.FormationOrder);
        }

        [Test]
        public void CreateCopy_WithArtworkBackground_PreservesBackground()
        {
            Starfighter source = new Starfighter
            {
                BackgroundImagePath = "Pack/Art/starfighter-background",
            };

            Starfighter copy = (Starfighter)source.CreateCopy();

            Assert.AreEqual(source.BackgroundImagePath, copy.BackgroundImagePath);
        }

        [TestCase(null)]
        [TestCase(3)]
        public void Serialize_FormationMetadata_RetainsRoleAndOptionalPriority(int? priority)
        {
            Starfighter source = new Starfighter
            {
                Role = StarfighterRole.Multirole,
                FormationOrder = priority,
            };

            Starfighter loaded = SerializationHelper.Deserialize<Starfighter>(
                SerializationHelper.Serialize(source)
            );

            Assert.AreEqual(source.Role, loaded.Role);
            Assert.AreEqual(priority, loaded.FormationOrder);
        }

        [Test]
        public void Deserialize_OmittedFormationMetadata_UsesAutomaticOrdering()
        {
            Starfighter fighter = SerializationHelper.Deserialize<Starfighter>("<Starfighter/>");

            Assert.IsNull(fighter.Role);
            Assert.IsNull(fighter.FormationOrder);
            Assert.AreEqual(int.MaxValue, fighter.GetFormationOrder());
        }

        [TestCase(ComponentDisableBehavior.Never, 20, 40, 80)]
        [TestCase(ComponentDisableBehavior.BattleOnly, 20, 40, 80)]
        [TestCase(ComponentDisableBehavior.UntilRepaired, 0, 0, 0)]
        public void Deserialize_SavedComponentHealth_UsesCampaignDamagePolicy(
            ComponentDisableBehavior behavior,
            int laserStrength,
            int shieldStrength,
            int sublightSpeed
        )
        {
            Hardpoint laser = _starfighter.Components.Hardpoints.Single(mount =>
                mount.Banks.Any(bank => bank.WeaponType == HardpointWeaponType.LaserCannon)
            );
            ShieldGenerator shield = _starfighter
                .Components.Items.OfType<ShieldGenerator>()
                .Single();
            laser.DisableBehavior = behavior;
            laser.CurrentHealth = 0;
            shield.DisableBehavior = behavior;
            shield.CurrentHealth = 0;
            _starfighter.Components.Items.Add(
                new SublightEngine { DisableBehavior = behavior, CurrentHealth = 0 }
            );
            Starfighter loaded = SerializationHelper.Deserialize<Starfighter>(
                SerializationHelper.Serialize(_starfighter)
            );

            Assert.That(loaded.LaserCannon, Is.EqualTo(laserStrength));
            Assert.That(loaded.ShieldStrength, Is.EqualTo(shieldStrength));
            Assert.That(loaded.SublightSpeed, Is.EqualTo(sublightSpeed));
        }

        [TestCase(null, 1)]
        [TestCase(8, 8)]
        public void GetFormationOrder_SingleRole_HonorsAnExplicitOverride(
            int? priority,
            int expected
        )
        {
            Starfighter fighter = new Starfighter
            {
                Role = StarfighterRole.Interceptor,
                FormationOrder = priority,
            };

            Assert.AreEqual(expected, fighter.GetFormationOrder());
        }

        [Test]
        public void Role_AvailableChoices_ContainsOnlyFourRoles()
        {
            CollectionAssert.AreEqual(
                new[] { "Interceptor", "Multirole", "Bomber", "HeavyAssault" },
                Enum.GetNames(typeof(StarfighterRole))
            );
        }

        [TestCase(0)]
        [TestCase(5)]
        public void Role_UndefinedValue_RejectsTheAssignment(int value)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _starfighter.Role = (StarfighterRole)value
            );
        }

        [Test]
        public void GetManufacturingType_ForStarfighter_ReturnsShip()
        {
            ManufacturingType type = _starfighter.GetManufacturingType();

            Assert.AreEqual(ManufacturingType.Ship, type, "Starfighter should be of type Ship");
        }

        [Test]
        public void Deserialize_FighterEquipment_CopiesAndRoundTrips()
        {
            const string components =
                "<MaximumVelocity X=\"0\" Y=\"0\" Z=\"8\" /><Agility>5</Agility><Components>"
                + "<SublightEngine ComponentID=\"sublight-engine-1\" />"
                + "<ShieldGenerator ComponentID=\"shield-generator-1\"><Capacity>20</Capacity>"
                + "</ShieldGenerator>"
                + "<Hyperdrive ComponentID=\"hyperdrive-1\"><Rating>60</Rating></Hyperdrive>"
                + "</Components>";
            Starfighter fighter = SerializationHelper.Deserialize<Starfighter>(
                $"<Starfighter>{components}</Starfighter>"
            );
            Starfighter copy = (Starfighter)fighter.CreateCopy();
            copy.SublightSpeed = 11;
            Assert.AreEqual(8, fighter.SublightSpeed);

            string saved = SerializationHelper.Serialize(copy);
            XElement record = XElement.Parse(saved);
            Assert.IsNull(record.Element(nameof(Starfighter.SublightSpeed)));
            Assert.AreEqual(5, (int)record.Element(nameof(Starfighter.Agility)));
            Assert.AreEqual(11, (int)record.Element("MaximumVelocity").Attribute("Z"));
            Assert.IsNull(record.Element(nameof(Starfighter.ShieldStrength)));
            Assert.IsNull(record.Element(nameof(Starfighter.Hyperdrive)));
            Assert.IsNull(record.Element(nameof(Starfighter.BackupHyperdrive)));
            Starfighter restored = SerializationHelper.Deserialize<Starfighter>(saved);
            Assert.AreEqual(11, restored.SublightSpeed);
            Assert.AreEqual(5, restored.Agility);
            Assert.AreEqual(20, restored.ShieldStrength);
            Assert.AreEqual(60, restored.Hyperdrive);
            Assert.AreEqual(0, restored.BackupHyperdrive);
        }

        [Test]
        public void Serialize_FighterWeaponRatings_UseTheInstalledBanks()
        {
            XElement record = XElement.Parse(SerializationHelper.Serialize(_starfighter));
            Assert.IsNull(record.Element(nameof(Starfighter.LaserCannon)));
            Assert.IsNull(record.Element(nameof(Starfighter.IonCannon)));
            Assert.IsNull(record.Element(nameof(Starfighter.Torpedoes)));
            Assert.IsNotNull(record.Element("Components").Element("Hardpoints"));

            Starfighter restored = SerializationHelper.Deserialize<Starfighter>(record.ToString());
            Assert.AreEqual(_starfighter.GetWeaponStrength(), restored.GetWeaponStrength());
        }

        [Test]
        public void GetWeaponStrength_WithConfiguredWeapons_ReturnsCombinedStrength()
        {
            int weaponStrength = _starfighter.GetWeaponStrength();

            Assert.AreEqual(45, weaponStrength);
        }

        [TestCase(0, 0)]
        [TestCase(6, 22)]
        [TestCase(12, 45)]
        public void CalculateCombatValue_WithRequestedSquadronSize_ScalesWithoutChangingSquadron(
            int count,
            int expected
        )
        {
            int value = _starfighter.CalculateCombatValue(count);

            Assert.AreEqual(expected, value);
            Assert.AreEqual(12, _starfighter.CurrentSquadronSize);
        }

        [Test]
        public void GetCombatValue_WithPartialSquadron_ReturnsScaledWeaponStrength()
        {
            _starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            _starfighter.CurrentSquadronSize = 6;

            int combatValue = _starfighter.GetCombatValue();

            Assert.AreEqual(22, combatValue);
        }

        [Test]
        public void GetCombatValue_WhenUnavailable_ReturnsZero()
        {
            _starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            _starfighter.Movement = TestMovement.Create();

            int combatValue = _starfighter.GetCombatValue();

            Assert.AreEqual(0, combatValue);
        }

        [Test]
        public void IsMovable_WhenInTransit_ReturnsFalse()
        {
            _starfighter.Movement = TestMovement.Create();

            bool isMovable = _starfighter.IsMovable();

            Assert.IsFalse(isMovable, "Starfighter should not be movable when in transit");
        }

        [Test]
        public void IsMovable_WhenIdle_ReturnsTrue()
        {
            _starfighter.Movement = null;

            bool isMovable = _starfighter.IsMovable();

            Assert.IsTrue(isMovable, "Starfighter should be movable when idle");
        }

        [Test]
        public void LaserCannon_SetAndGet_StoresCorrectValue()
        {
            _starfighter.LaserCannon = 25;

            Assert.AreEqual(
                25,
                _starfighter.LaserCannon,
                "LaserCannon should store and return the correct value"
            );
        }

        [Test]
        public void IonCannon_SetAndGet_StoresCorrectValue()
        {
            _starfighter.IonCannon = 18;

            Assert.AreEqual(
                18,
                _starfighter.IonCannon,
                "IonCannon should store and return the correct value"
            );
        }

        [Test]
        public void Torpedoes_SetAndGet_StoresCorrectValue()
        {
            _starfighter.Torpedoes = 12;

            Assert.AreEqual(
                12,
                _starfighter.Torpedoes,
                "Torpedoes should store and return the correct value"
            );
        }

        [Test]
        public void LaserRange_SetAndGet_StoresCorrectValue()
        {
            _starfighter.LaserRange = 7;

            Assert.AreEqual(
                7,
                _starfighter.LaserRange,
                "LaserRange should store and return the correct value"
            );
        }

        [Test]
        public void IonRange_SetAndGet_StoresCorrectValue()
        {
            _starfighter.IonRange = 6;

            Assert.AreEqual(
                6,
                _starfighter.IonRange,
                "IonRange should store and return the correct value"
            );
        }

        [Test]
        public void TorpedoRange_SetAndGet_StoresCorrectValue()
        {
            _starfighter.TorpedoRange = 8;

            Assert.AreEqual(
                8,
                _starfighter.TorpedoRange,
                "TorpedoRange should store and return the correct value"
            );
        }

        [Test]
        public void SquadronSize_SetAndGet_StoresCorrectValue()
        {
            _starfighter.CurrentSquadronSize = 24;

            Assert.AreEqual(
                24,
                _starfighter.CurrentSquadronSize,
                "SquadronSize should store and return the correct value"
            );
        }

        [Test]
        public void SquadronSize_DefaultValue_IsZero()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.AreEqual(
                0,
                newStarfighter.CurrentSquadronSize,
                "SquadronSize should default to 0"
            );
        }

        [Test]
        public void DetectionRating_SetAndGet_StoresCorrectValue()
        {
            _starfighter.DetectionRating = 75;

            Assert.AreEqual(
                75,
                _starfighter.DetectionRating,
                "DetectionRating should store and return the correct value"
            );
        }

        [Test]
        public void DetectionRating_DefaultValue_IsZero()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.AreEqual(
                0,
                newStarfighter.DetectionRating,
                "DetectionRating should default to 0"
            );
        }

        [Test]
        public void Bombardment_SetAndGet_StoresCorrectValue()
        {
            _starfighter.Bombardment = 45;

            Assert.AreEqual(
                45,
                _starfighter.Bombardment,
                "Bombardment should store and return the correct value"
            );
        }

        [Test]
        public void Bombardment_DefaultValue_IsZero()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.AreEqual(0, newStarfighter.Bombardment, "Bombardment should default to 0");
        }

        [Test]
        public void Hyperdrive_SetAndGet_StoresCorrectValue()
        {
            _starfighter.Hyperdrive = 5;

            Assert.AreEqual(
                5,
                _starfighter.Hyperdrive,
                "Hyperdrive should store and return the correct value"
            );
        }

        [Test]
        public void Hyperdrive_DefaultValue_IsZero()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.AreEqual(0, newStarfighter.Hyperdrive, "Hyperdrive should default to 0");
        }

        [Test]
        public void SublightSpeed_SetAndGet_StoresCorrectValue()
        {
            _starfighter.SublightSpeed = 95;

            Assert.AreEqual(
                95,
                _starfighter.SublightSpeed,
                "SublightSpeed should store and return the correct value"
            );
        }

        [Test]
        public void SublightSpeed_DefaultValue_IsZero()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.AreEqual(0, newStarfighter.SublightSpeed, "SublightSpeed should default to 0");
        }

        [Test]
        public void Agility_SetAndGet_StoresCorrectValue()
        {
            _starfighter.Agility = 85;

            Assert.AreEqual(
                85,
                _starfighter.Agility,
                "Agility should store and return the correct value"
            );
        }

        [Test]
        public void Agility_DefaultValue_IsZero()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.AreEqual(0, newStarfighter.Agility, "Agility should default to 0");
        }

        [Test]
        public void ShieldStrength_SetAndGet_StoresCorrectValue()
        {
            _starfighter.ShieldStrength = 60;

            Assert.AreEqual(
                60,
                _starfighter.ShieldStrength,
                "ShieldStrength should store and return the correct value"
            );
        }

        [Test]
        public void ShieldStrength_DefaultValue_IsZero()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.AreEqual(0, newStarfighter.ShieldStrength, "ShieldStrength should default to 0");
        }

        [Test]
        public void ManufacturingProgress_SetAndGet_StoresCorrectValue()
        {
            _starfighter.ManufacturingProgress = 150;

            Assert.AreEqual(
                150,
                _starfighter.ManufacturingProgress,
                "ManufacturingProgress should store and return the correct value"
            );
        }

        [Test]
        public void ManufacturingProgress_DefaultValue_IsZero()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.AreEqual(
                0,
                newStarfighter.ManufacturingProgress,
                "ManufacturingProgress should default to 0"
            );
        }

        [Test]
        public void ManufacturingProgress_Increment_UpdatesCorrectly()
        {
            _starfighter.ManufacturingProgress = 50;
            _starfighter.ManufacturingProgress += 25;

            Assert.AreEqual(
                75,
                _starfighter.ManufacturingProgress,
                "ManufacturingProgress should increment correctly"
            );
        }

        [Test]
        public void ManufacturingStatus_SetToCompleted_StoresCorrectValue()
        {
            _starfighter.ManufacturingStatus = ManufacturingStatus.Complete;

            Assert.AreEqual(
                ManufacturingStatus.Complete,
                _starfighter.ManufacturingStatus,
                "ManufacturingStatus should be set to Completed"
            );
        }

        [Test]
        public void ManufacturingStatus_DefaultValue_IsBuilding()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.AreEqual(
                ManufacturingStatus.Building,
                newStarfighter.ManufacturingStatus,
                "ManufacturingStatus should default to Building"
            );
        }

        [Test]
        public void ProducerOwnerID_SetAndGet_StoresCorrectValue()
        {
            _starfighter.ProducerOwnerID = "PRODUCER123";

            Assert.AreEqual(
                "PRODUCER123",
                _starfighter.ProducerOwnerID,
                "ProducerOwnerID should store and return the correct value"
            );
        }

        [Test]
        public void ProducerOwnerID_DefaultValue_IsNull()
        {
            Starfighter newStarfighter = new Starfighter();

            Assert.IsNull(newStarfighter.ProducerOwnerID, "ProducerOwnerID should default to null");
        }

        [Test]
        public void ProducerOwnerID_SetToNull_StoresNull()
        {
            _starfighter.ProducerOwnerID = "PRODUCER123";
            _starfighter.ProducerOwnerID = null;

            Assert.IsNull(
                _starfighter.ProducerOwnerID,
                "ProducerOwnerID should be able to be set to null"
            );
        }

        [Test]
        public void CreateCopy_WithEncyclopediaData_CopiesIndependentEncyclopediaData()
        {
            _starfighter.EncyclopediaImagePath = "encyclopedia/starfighter";
            _starfighter.EncyclopediaDescription = "Starfighter description.";
            _starfighter.EncyclopediaStats = new List<EncyclopediaEntryStat>
            {
                new EncyclopediaEntryStat { Label = "Agility", Value = "70" },
            };

            Starfighter copy = (Starfighter)_starfighter.CreateCopy();

            Assert.AreEqual(_starfighter.EncyclopediaImagePath, copy.EncyclopediaImagePath);
            Assert.AreEqual(_starfighter.EncyclopediaDescription, copy.EncyclopediaDescription);
            Assert.AreNotSame(_starfighter.EncyclopediaStats, copy.EncyclopediaStats);
            Assert.AreNotSame(_starfighter.EncyclopediaStats[0], copy.EncyclopediaStats[0]);
            Assert.AreEqual("Agility", copy.EncyclopediaStats[0].Label);
            Assert.AreEqual("70", copy.EncyclopediaStats[0].Value);
        }

        [Test]
        public void SerializeAndDeserialize_WithEncyclopediaData_PreservesFields()
        {
            _starfighter.EncyclopediaImagePath = "encyclopedia/starfighter";
            _starfighter.EncyclopediaDescription = "Starfighter description.";
            _starfighter.EncyclopediaStats = new List<EncyclopediaEntryStat>
            {
                new EncyclopediaEntryStat { Label = "Agility", Value = "70" },
            };

            string serialized = SerializationHelper.Serialize(_starfighter);
            Starfighter deserialized = SerializationHelper.Deserialize<Starfighter>(serialized);

            StringAssert.Contains("<EncyclopediaImagePath>", serialized);
            StringAssert.Contains("<EncyclopediaStats>", serialized);
            StringAssert.Contains("<EncyclopediaDescription>", serialized);
            Assert.AreEqual(_starfighter.EncyclopediaImagePath, deserialized.EncyclopediaImagePath);
            Assert.AreEqual(
                _starfighter.EncyclopediaDescription,
                deserialized.EncyclopediaDescription
            );
            Assert.AreEqual(1, deserialized.EncyclopediaStats.Count);
            Assert.AreEqual("Agility", deserialized.EncyclopediaStats[0].Label);
            Assert.AreEqual("70", deserialized.EncyclopediaStats[0].Value);
        }

        [Test]
        public void SerializeAndDeserialize_WithPopulatedStarfighter_MaintainsState()
        {
            _starfighter.ManufacturingQueueSequence = 7;
            _starfighter.NextReplacementTick = 42;
            _starfighter.ReplacementIntervalTicks = 30;
            string serialized = SerializationHelper.Serialize(_starfighter);
            Starfighter deserialized = SerializationHelper.Deserialize<Starfighter>(serialized);

            Assert.AreEqual(
                _starfighter.InstanceID,
                deserialized.InstanceID,
                "InstanceID should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.OwnerInstanceID,
                deserialized.OwnerInstanceID,
                "OwnerInstanceID should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.ConstructionCost,
                deserialized.ConstructionCost,
                "ConstructionCost should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.MaintenanceCost,
                deserialized.MaintenanceCost,
                "MaintenanceCost should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.BaseBuildSpeed,
                deserialized.BaseBuildSpeed,
                "BaseBuildSpeed should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.ResearchOrder,
                deserialized.ResearchOrder,
                "ResearchOrder should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.ResearchDifficulty,
                deserialized.ResearchDifficulty,
                "ResearchDifficulty should be correctly deserialized."
            );
            Assert.AreEqual(_starfighter.UprisingDefense, deserialized.UprisingDefense);
            Assert.AreEqual(
                _starfighter.CurrentSquadronSize,
                deserialized.CurrentSquadronSize,
                "SquadronSize should be correctly deserialized."
            );
            Assert.AreEqual(_starfighter.NextReplacementTick, deserialized.NextReplacementTick);
            Assert.AreEqual(
                _starfighter.ReplacementIntervalTicks,
                deserialized.ReplacementIntervalTicks
            );
            Assert.AreEqual(
                _starfighter.DetectionRating,
                deserialized.DetectionRating,
                "DetectionRating should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.Bombardment,
                deserialized.Bombardment,
                "Bombardment should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.ShieldStrength,
                deserialized.ShieldStrength,
                "ShieldStrength should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.Hyperdrive,
                deserialized.Hyperdrive,
                "Hyperdrive should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.SublightSpeed,
                deserialized.SublightSpeed,
                "SublightSpeed should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.Agility,
                deserialized.Agility,
                "Agility should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.LaserCannon,
                deserialized.LaserCannon,
                "LaserCannon should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.IonCannon,
                deserialized.IonCannon,
                "IonCannon should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.Torpedoes,
                deserialized.Torpedoes,
                "Torpedoes should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.LaserRange,
                deserialized.LaserRange,
                "LaserRange should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.IonRange,
                deserialized.IonRange,
                "IonRange should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.TorpedoRange,
                deserialized.TorpedoRange,
                "TorpedoRange should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.Movement,
                deserialized.Movement,
                "MovementStatus should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.ManufacturingStatus,
                deserialized.ManufacturingStatus,
                "ManufacturingStatus should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.ManufacturingProgress,
                deserialized.ManufacturingProgress,
                "ManufacturingProgress should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.ManufacturingQueueSequence,
                deserialized.ManufacturingQueueSequence,
                "ManufacturingQueueSequence should be correctly deserialized."
            );
            Assert.AreEqual(
                _starfighter.ProducerOwnerID,
                deserialized.ProducerOwnerID,
                "ProducerOwnerID should be correctly deserialized."
            );
            Assert.AreEqual(
                ((IMovable)_starfighter).GetPosition().X,
                ((IMovable)deserialized).GetPosition().X,
                "PositionX should be correctly deserialized."
            );
            Assert.AreEqual(
                ((IMovable)_starfighter).GetPosition().Y,
                ((IMovable)deserialized).GetPosition().Y,
                "PositionY should be correctly deserialized."
            );
        }
    }
}
