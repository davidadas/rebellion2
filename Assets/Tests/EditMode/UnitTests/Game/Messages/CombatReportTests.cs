using System.Linq;
using NUnit.Framework;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Messages
{
    [TestFixture]
    public class CombatReportTests
    {
        [Test]
        public void CreateCopy_EditingCopiedOutcome_DoesNotChangeReport()
        {
            CombatReport source = new CombatReport
            {
                Title = "Encounter",
                DefenseFireAbsorbedByShields = 75,
                AttackingUnits =
                {
                    new CombatReportUnit { InstanceID = "attacker", Destroyed = false },
                },
                DefendingUnits =
                {
                    new CombatReportUnit { InstanceID = "defender", Captured = false },
                },
                ShipDamage =
                {
                    new CombatReportShipDamage { UnitInstanceID = "ship", HullAfter = 50 },
                },
                FighterLosses =
                {
                    new CombatReportFighterLoss { UnitInstanceID = "fighter", SquadsAfter = 2 },
                },
            };
            string before = SerializationHelper.Serialize(source);
            CombatReport copy = (CombatReport)source.CreateCopy();

            Assert.AreEqual(75, copy.DefenseFireAbsorbedByShields);

            copy.Read = true;
            copy.AttackingUnits[0].Destroyed = true;
            copy.DefendingUnits[0].Captured = true;
            copy.ShipDamage[0].HullAfter = 0;
            copy.FighterLosses[0].SquadsAfter = 0;

            Assert.AreEqual(before, SerializationHelper.Serialize(source));
        }

        [Test]
        public void Capture_OfficerWithoutTravelArtwork_OmitsDefaultOrder()
        {
            SpaceCombatResult result = new()
            {
                AttackingUnits = { new CombatUnitSnapshot(new Officer()) },
            };

            CombatReport report = CombatReport.Capture(result, "FNALL1", "Battle", "Resolved");

            Assert.IsNull(report.AttackingUnits.Single().ArtworkLayerOrder);
        }

        [Test]
        public void Capture_TrainedOfficer_PreservesOriginalArtworkInCopiesAndSaves()
        {
            Officer officer = new()
            {
                DisplayImagePath = "original-display",
                InTransitImagePath = "original-transit",
                CapturedOverlayImagePath = "original-captured",
                IsForceSensitive = true,
                IsForceEligible = true,
                ForceValue = 100,
            };
            officer.BindForceRules(TestConfig.Create().Jedi);
            officer.SetForceRankImageSet(
                ForceRankLabel.Trainee,
                new OfficerImageSet { DisplayImagePath = "trainee-display" }
            );
            officer.SetForceRankImageSet(
                ForceRankLabel.ForceKnight,
                new OfficerImageSet
                {
                    DisplayImagePath = "missing-display",
                    InTransitImagePath = "missing-transit",
                    CapturedOverlayImagePath = "missing-captured",
                }
            );
            SpaceCombatResult result = new()
            {
                AttackingUnits = { new CombatUnitSnapshot(officer) },
            };
            CombatReport report = CombatReport.Capture(result, "FNALL1", "Battle", "Resolved");
            CombatReport restored = SerializationHelper.Deserialize<CombatReport>(
                SerializationHelper.Serialize((CombatReport)report.CreateCopy())
            );
            OfficerImageSet fallback = restored.AttackingUnits.Single().ArtworkFallback;
            Assert.That(fallback.DisplayImagePath, Is.EqualTo("trainee-display"));
            Assert.That(fallback.InTransitImagePath, Is.EqualTo("original-transit"));
            Assert.That(fallback.CapturedOverlayImagePath, Is.EqualTo("original-captured"));
        }

        [Test]
        public void CaptureBombardment_DestroyedMine_AppearsInDefendingUnits()
        {
            Building mine = new Building
            {
                InstanceID = "MINE1",
                DisplayName = "Mining Facility",
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            CombatUnitSnapshot snapshot = new CombatUnitSnapshot(mine);
            snapshot.Destroyed = true;

            BombardmentResult result = new BombardmentResult
            {
                DefendingUnits = { snapshot },
                DestroyedBuildings = { mine },
            };

            CombatReport report = CombatReport.Capture(result, "FNALL1", "Title", "Body");

            Assert.IsNotNull(report);
            Assert.AreEqual(1, report.DefendingUnits.Count);
            Assert.AreEqual(
                CombatReportUnitCategory.ManufacturingFacility,
                report.DefendingUnits[0].Category
            );
            Assert.IsTrue(report.DefendingUnits[0].Destroyed);
        }

        [Test]
        public void CaptureBombardment_DestroyedRefinery_AppearsInDefendingUnits()
        {
            Building refinery = new Building
            {
                InstanceID = "REF1",
                DisplayName = "Refinery",
                BuildingType = BuildingType.Refinery,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            CombatUnitSnapshot snapshot = new CombatUnitSnapshot(refinery);
            snapshot.Destroyed = true;

            BombardmentResult result = new BombardmentResult
            {
                DefendingUnits = { snapshot },
                DestroyedBuildings = { refinery },
            };

            CombatReport report = CombatReport.Capture(result, "FNALL1", "Title", "Body");

            Assert.IsNotNull(report);
            Assert.AreEqual(1, report.DefendingUnits.Count);
            Assert.AreEqual(
                CombatReportUnitCategory.ManufacturingFacility,
                report.DefendingUnits[0].Category
            );
            Assert.IsTrue(report.DefendingUnits[0].Destroyed);
        }

        [Test]
        public void CaptureBombardment_ShieldAbsorption_PreservesDefenseOutcome()
        {
            BombardmentResult result = new BombardmentResult { DefenseFireAbsorbedByShields = 75 };

            CombatReport report = CombatReport.Capture(result, "FNALL1", "Title", "Body");

            Assert.AreEqual(75, report.DefenseFireAbsorbedByShields);
        }

        [Test]
        public void CaptureVisible_HiddenOpposingUnit_ExcludesUnitFromReport()
        {
            CapitalShip attackingShip = new CapitalShip
            {
                InstanceID = "ATTACKER",
                OwnerInstanceID = "FNALL1",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Building visibleBuilding = new Building
            {
                InstanceID = "VISIBLE",
                OwnerInstanceID = "FNEMP1",
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Building hiddenBuilding = new Building
            {
                InstanceID = "HIDDEN",
                OwnerInstanceID = "FNEMP1",
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            BombardmentResult result = new BombardmentResult
            {
                AttackerOwnerInstanceID = "FNALL1",
                DefenderOwnerInstanceID = "FNEMP1",
                AttackingUnits = { new CombatUnitSnapshot(attackingShip) },
                DefendingUnits =
                {
                    new CombatUnitSnapshot(visibleBuilding),
                    new CombatUnitSnapshot(hiddenBuilding),
                },
            };

            CombatReport report = CombatReport.CaptureVisible(
                result,
                "FNALL1",
                new[] { "VISIBLE" }
            );

            Assert.AreEqual("ATTACKER", report.AttackingUnits.Single().InstanceID);
            Assert.AreEqual("VISIBLE", report.DefendingUnits.Single().InstanceID);
        }

        [Test]
        public void SerializeAndDeserialize_CombatReport_MaintainsState()
        {
            CombatReport report = new CombatReport
            {
                InstanceID = "MSG1",
                Type = MessageType.Conflict,
                ResultType = MessageResultType.Bombardment,
                Title = "Support gained",
                Body = "Support gained",
                BackgroundImageKey = "mission_report",
                OverlayImagePath = "overlay-card",
                EventLocationInstanceID = "PLANET1",
                NavigationTargetInstanceID = "OFFICER1",
                NavigationSecondaryTargetInstanceID = "MISSION1",
                MissionInstanceID = "mission-1",
                CombatType = CombatReportType.SpaceBattle,
                PlanetInstanceID = "PLANET1",
                PlanetName = "Test System",
                RawResourceDamage = 2,
                DefenseFireAbsorbedByShields = 75,
                Winner = SpaceCombatResult.BattleOutcome.Attacker,
                AttackerOutcome = SpaceCombatResult.SideOutcome.Active,
                DefenderOutcome = SpaceCombatResult.SideOutcome.Destroyed,
                AttackingUnits =
                {
                    new CombatReportUnit
                    {
                        InstanceID = "SHIP1",
                        DisplayName = "Test Cruiser",
                        Category = CombatReportUnitCategory.CapitalShip,
                        WasOperational = true,
                    },
                },
                CreatedTick = 42,
                Read = true,
            };

            string serialized = SerializationHelper.Serialize(report);
            Message deserialized = SerializationHelper.Deserialize<Message>(serialized);

            Assert.IsInstanceOf<CombatReport>(deserialized);
            CombatReport deserializedReport = (CombatReport)deserialized;
            Assert.AreEqual(report.InstanceID, deserializedReport.InstanceID);
            Assert.AreEqual(report.Type, deserializedReport.Type);
            Assert.AreEqual(report.ResultType, deserializedReport.ResultType);
            Assert.AreEqual(report.Title, deserializedReport.Title);
            Assert.AreEqual(report.Body, deserializedReport.Body);
            Assert.AreEqual(report.BackgroundImageKey, deserializedReport.BackgroundImageKey);
            Assert.AreEqual(report.OverlayImagePath, deserializedReport.OverlayImagePath);
            Assert.AreEqual(
                report.EventLocationInstanceID,
                deserializedReport.EventLocationInstanceID
            );
            Assert.AreEqual(
                report.NavigationTargetInstanceID,
                deserializedReport.NavigationTargetInstanceID
            );
            Assert.AreEqual(
                report.NavigationSecondaryTargetInstanceID,
                deserializedReport.NavigationSecondaryTargetInstanceID
            );
            Assert.AreEqual(report.MissionInstanceID, deserializedReport.MissionInstanceID);
            Assert.AreEqual(report.CreatedTick, deserializedReport.CreatedTick);
            Assert.AreEqual(report.Read, deserializedReport.Read);
            Assert.AreEqual(report.CombatType, deserializedReport.CombatType);
            Assert.AreEqual(report.PlanetName, deserializedReport.PlanetName);
            Assert.AreEqual(report.RawResourceDamage, deserializedReport.RawResourceDamage);
            Assert.AreEqual(
                report.DefenseFireAbsorbedByShields,
                deserializedReport.DefenseFireAbsorbedByShields
            );
            Assert.AreEqual(report.DefenderOutcome, deserializedReport.DefenderOutcome);
            Assert.AreEqual(
                report.AttackingUnits[0].DisplayName,
                deserializedReport.AttackingUnits[0].DisplayName
            );
        }
    }
}
