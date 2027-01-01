using System.Globalization;
using System.Numerics;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tactical;
using Rebellion.Tactical.Rendering;
using Rebellion.UI.SceneUI.TacticalCombat;
using Rebellion.Util.Random;
using TacticalCombatPlanner = global::Rebellion.AI.Tactical.TacticalCombatPlanner;
using Texture2D = global::UnityEngine.Texture2D;

namespace Rebellion.Tests.UI.SceneUI.TacticalCombat
{
    [TestFixture]
    public sealed class TacticalCombatInspectionTests
    {
        [TestCase(0d, 0)]
        [TestCase(0.009d, 0)]
        [TestCase(0.01d, 1)]
        [TestCase(0.249d, 1)]
        [TestCase(0.25d, 2)]
        [TestCase(0.499d, 2)]
        [TestCase(0.5d, 3)]
        [TestCase(0.749d, 3)]
        [TestCase(0.75d, 4)]
        [TestCase(2d, 4)]
        [TestCase(-0.01d, 4)]
        [TestCase(double.NaN, 0)]
        public void Level_RatioAcrossUnsignedTruncatedThresholds_SelectsAuthoredImage(
            double ratio,
            int expected
        )
        {
            Assert.AreEqual(expected, TacticalCombatInspection.Level(ratio));
        }

        [Test]
        public void ReadUnit_EmbarkedPersonnel_ShowsCompactPortraitsInRegistrationOrder()
        {
            var (inspection, ship, unit) = CreateTransportInspection();
            ship.AddRegiment(
                new Regiment
                {
                    DisplayImagePath = "troop",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );
            ship.AddSpecialForces(
                new SpecialForces
                {
                    OwnerInstanceID = ship.OwnerInstanceID,
                    DisplayImagePath = "team",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                }
            );
            ship.AddOfficer(
                new Officer
                {
                    OwnerInstanceID = ship.OwnerInstanceID,
                    DisplayImagePath = "officer",
                    SmallDisplayImagePath = "portrait",
                }
            );

            var data = inspection.ReadUnit(unit);

            CollectionAssert.AreEqual(
                new[] { Texture2D.whiteTexture, Texture2D.grayTexture, Texture2D.blackTexture },
                data.Personnel
            );
            Assert.AreSame(data.Personnel, inspection.ReadUnit(unit).Personnel);
        }

        [Test]
        public void ReadUnit_ReservedBerthsInactivePassengersAndFighters_ShowsNoPersonnel()
        {
            var (inspection, ship, unit) = CreateTransportInspection();
            ship.AddRegiment(
                new Regiment
                {
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    Movement = TestMovement.Create(transitTicks: 5),
                }
            );
            ship.AddSpecialForces(
                new SpecialForces
                {
                    OwnerInstanceID = ship.OwnerInstanceID,
                    ManufacturingStatus = ManufacturingStatus.Building,
                }
            );
            ship.AddOfficer(
                new Officer { OwnerInstanceID = ship.OwnerInstanceID, IsEnabled = false }
            );
            ship.AddStarfighter(
                new Starfighter { ManufacturingStatus = ManufacturingStatus.Complete }
            );

            Assert.IsEmpty(inspection.ReadUnit(unit).Personnel);
        }

        [Test]
        public void ReadUnit_PendingRegroup_UsesRequestedAssignmentAndAppliedRouting()
        {
            CombatUnit unit = Capital("first", CombatSide.Attacker, 1);
            CombatUnit target = Capital("target", CombatSide.Defender, 1000001);
            TacticalCombatSession session = Encounter(unit, target);
            TacticalCombatGroup applied = session.GetGroup(unit);
            applied.SetTarget(target);
            TacticalCombatGroup requested = session.CreateGroup(new[] { unit });
            requested.SetOrder(TacticalCombatOrder.LeftHook);
            session.SetObjectGroup(CombatSide.Attacker, 3, requested);

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadUnit(
                unit
            );

            Assert.AreEqual("Task Force # 4", data.Assignment);
            Assert.AreEqual("Attacking target", data.Orders);
            Assert.AreSame(applied, session.GetGroup(unit));
            Assert.AreSame(requested, session.GetRequestedGroup(unit));
        }

        [Test]
        public void ReadUnit_EnemyCategory_DoesNotExposeOpponentAssignmentOrOverwriteTactics()
        {
            CombatUnit unit = Capital("enemy", CombatSide.Defender, 1000001);
            TacticalCombatSession session = Encounter(unit);

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadUnit(
                unit
            );

            Assert.AreEqual("Task Force Unassigned", data.Assignment);
            Assert.AreEqual("Orders Unavailable", data.Orders);
            Assert.IsNull(data.Tactics);
        }

        [Test]
        public void ReadUnit_RequestedWaypointAndTarget_PrioritizesNavigationBeforeDispatch()
        {
            CombatUnit unit = Capital("first", CombatSide.Attacker, 1);
            CombatUnit target = Capital("target", CombatSide.Defender, 1000001);
            TacticalCombatSession session = Encounter(unit, target);
            TacticalCombatGroup group = session.GetGroup(unit);
            session.SetTarget(group, target);
            session.SetWaypoint(group, new Vector3(30, 0, 20));

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadUnit(
                unit
            );

            Assert.AreEqual("Navigating", data.Orders);
            Assert.IsFalse(group.HasWaypoints);
        }

        [Test]
        public void ReadUnit_DisruptedNavigation_DisplaysDisabled()
        {
            CombatUnit unit = Capital("first", CombatSide.Attacker, 1);
            TacticalCombatSession session = Encounter(unit);
            session.SetWaypoint(session.GetGroup(unit), new Vector3(30, 0, 20));
            unit.ApplyDisruption(0, 1);

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadUnit(
                unit
            );

            Assert.AreEqual("Disabled", data.Orders);
            Assert.AreEqual(0, data.Movement);
        }

        [Test]
        public void ReadUnit_EscortTarget_RetainsEscortLabel()
        {
            CombatUnit unit = Capital("first", CombatSide.Attacker, 1);
            CombatUnit target = Capital("target", CombatSide.Attacker, 2);
            TacticalCombatSession session = Encounter(unit, target);
            TacticalCombatGroup group = session.GetGroup(unit);
            group.SetOrder(TacticalCombatOrder.HoldFire);
            session.SetTarget(group, target);

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadUnit(
                unit
            );

            Assert.AreEqual("Escort target", data.Orders);
        }

        [Test]
        public void ReadUnit_FighterLosesHalfHull_UsesUpdatedWeaponRechargeSample()
        {
            CombatUnit unit = Fighter("fighter", 1, 29, 12, 12);
            TacticalCombatSession session = Encounter(unit);
            TacticalCombatFireControl.GetWeaponRecharge(unit);
            unit.ApplyHullLoss(48);

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadUnit(
                unit
            );

            Assert.AreEqual(4, data.Weapons);
        }

        [Test]
        public void ReadFighters_MixedTypesAndZeroHull_CountsRequestedTypeAndEveryAppliedMember()
        {
            CombatUnit laterType = Fighter("later", 1, 31, 12, 8);
            CombatUnit firstType = Fighter("first", 2, 29, 12, 6);
            CombatUnit lost = Fighter("lost", 3, 29, 12, 12);
            TacticalCombatGroup group = new(
                10,
                new[] { laterType, firstType, lost },
                Vector3.UnitZ
            );
            TacticalCombatSession session = EncounterWithGroups(
                new[] { laterType, firstType, lost },
                new[] { group }
            );
            lost.Destroy();

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadFighters(
                group,
                2
            );

            Assert.AreEqual("Green Group", data.Name);
            Assert.AreEqual("fighter-29", data.PreviewTypeID);
            Assert.AreEqual("X-wings: 2 15/36", data.FighterCounts);
        }

        [Test]
        public void ReadFighters_PendingMemberTransfer_SeparatesRequestedTypeFromAppliedTotals()
        {
            CombatUnit first = Fighter("first", 1, 29, 12, 6);
            CombatUnit second = Fighter("second", 2, 29, 12, 8);
            TacticalCombatGroup group = new(10, new[] { first, second }, Vector3.UnitZ);
            TacticalCombatSession session = EncounterWithGroups(
                new[] { first, second },
                new[] { group }
            );
            session.CreateGroup(new[] { first });

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadFighters(
                group,
                0
            );

            Assert.AreEqual("X-wings: 1 14/24", data.FighterCounts);
            Assert.AreEqual(2, group.Members.Count);
            Assert.AreEqual(1, group.RequestedMembers.Count);
        }

        [Test]
        public void ReadFighters_CustomType_UsesTheTypeIDOutsideClassicPreviewSlots()
        {
            CombatUnit unit = Fighter("first", 1, 65, 12, 12);
            TacticalCombatGroup group = new(10, new[] { unit }, Vector3.UnitZ);
            TacticalCombatSession session = EncounterWithGroups(new[] { unit }, new[] { group });

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadFighters(
                group,
                0
            );

            Assert.AreEqual("fighter-65", data.PreviewTypeID);
            Assert.AreEqual("Custom fighters: 1 12/12", data.FighterCounts);
        }

        [Test]
        public void ReadFighters_RecoverOrder_DisplaysRecoverWithoutMovementDisabledOverride()
        {
            CombatUnit unit = Fighter("first", 1, 29, 12, 12);
            TacticalCombatGroup group = new(10, new[] { unit }, Vector3.UnitZ);
            TacticalCombatSession session = EncounterWithGroups(new[] { unit }, new[] { group });
            group.SetOrder(TacticalCombatOrder.Recover);
            unit.ApplyDisruption(0, 1);

            TacticalCombatInspectionData data = new TacticalCombatInspection(session).ReadFighters(
                group,
                0
            );

            Assert.AreEqual("Recover", data.Orders);
        }

        /// <summary>
        /// Captures an explicitly named capital with movement and system budgets.
        /// </summary>
        /// <param name="name">The participant's identity and display label.</param>
        /// <param name="side">The participating side.</param>
        /// <param name="index">The tactical registration key.</param>
        /// <returns>The captured participant.</returns>
        private static CombatUnit Capital(string name, CombatSide side, int index)
        {
            CapitalShip ship = new()
            {
                InstanceID = name,
                TypeID = "capital",
                Model = new(),
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                SublightSpeed = 10,
                Hyperdrive = 1,
            };
            ship.AssignName(name);
            return TacticalCombatDeployment.CreateUnit(ship, side, index);
        }

        /// <summary>
        /// Creates an opposing transport with a separate campaign ship and compact artwork.
        /// </summary>
        /// <returns>The inspection owner, campaign ship, and detached combat participant.</returns>
        private static (
            TacticalCombatInspection Inspection,
            CapitalShip Ship,
            CombatUnit Unit
        ) CreateTransportInspection()
        {
            var (game, planet, _, _, _) = MissionSceneBuilder.Build();
            var fleet = EntityFactory.CreateFleet("fleet", planet.OwnerInstanceID);
            game.AttachNode(fleet, planet);
            CapitalShip ship = new()
            {
                InstanceID = "transport",
                OwnerInstanceID = fleet.OwnerInstanceID,
                Model = new(),
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                RegimentCapacity = 1,
                StarfighterCapacity = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(ship, fleet);
            UIContext context = new(
                game,
                new FactionThemeLibrary(
                    new FactionThemes { new FactionTheme { FactionInstanceID = "DEFAULT" } }
                ),
                new EncyclopediaCatalog(System.Array.Empty<EncyclopediaEntry>()),
                path =>
                    path switch
                    {
                        "portrait" => Texture2D.whiteTexture,
                        "team_small" => Texture2D.grayTexture,
                        "troop" => Texture2D.blackTexture,
                        _ => null,
                    }
            );
            CombatUnit unit = TacticalCombatDeployment.CreateUnit(
                ship,
                CombatSide.Defender,
                1000001
            );
            return (new TacticalCombatInspection(Encounter(unit), uiContext: context), ship, unit);
        }

        /// <summary>
        /// Captures a fighter with explicit authored type and complete and remaining fighter pools.
        /// </summary>
        /// <param name="id">The squadron identity.</param>
        /// <param name="index">The registration key.</param>
        /// <param name="type">The fixture type number.</param>
        /// <param name="maximum">The complete fighter count.</param>
        /// <param name="current">The remaining fighter count.</param>
        /// <returns>The captured squadron.</returns>
        private static CombatUnit Fighter(
            string id,
            int index,
            int type,
            int maximum,
            int current
        ) =>
            TacticalCombatDeployment.CreateUnit(
                new Starfighter
                {
                    InstanceID = id,
                    TypeID = "fighter-" + type.ToString(CultureInfo.InvariantCulture),
                    FormationOrder = type is >= 29 and <= 32 ? type - 29 : 0,
                    DisplayName = type == 29 ? "X-wings" : "Custom fighters",
                    MaxSquadronSize = maximum,
                    CurrentSquadronSize = current,
                },
                CombatSide.Attacker,
                index
            );

        /// <summary>
        /// Builds one separate applied command group for each capital.
        /// </summary>
        /// <param name="units">The ordered participants.</param>
        /// <returns>The encounter retaining their applied ownership.</returns>
        private static TacticalCombatSession Encounter(params CombatUnit[] units)
        {
            TacticalCombatGroup[] groups = new TacticalCombatGroup[units.Length];
            for (int index = 0; index < units.Length; index++)
                groups[index] = new(10 + index, new[] { units[index] }, Vector3.UnitZ);
            return EncounterWithGroups(units, groups);
        }

        /// <summary>
        /// Builds an encounter with caller-specified applied groups and no command officers.
        /// </summary>
        /// <param name="units">The captured participants.</param>
        /// <param name="groups">Their deployed applied groups.</param>
        /// <returns>The manually controlled encounter.</returns>
        private static TacticalCombatSession EncounterWithGroups(
            CombatUnit[] units,
            TacticalCombatGroup[] groups
        ) =>
            new(
                units,
                groups,
                new(CombatSide.Attacker, 0, Vector3.UnitZ, true, 0, 0, null, null, 0, 0, false),
                new(CombatSide.Defender, 1, -Vector3.UnitZ, true, 0, 0, null, null, 0, 0, false),
                CombatSide.Attacker,
                100,
                new SystemRandomProvider(1),
                TacticalCombatPlanner.Attach
            );
    }
}
