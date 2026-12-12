using System;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Tests.Game.Combat
{
    [TestFixture]
    public sealed class CombatUnitTests
    {
        [Test]
        public void Create_CapitalShip_CopiesMutableState()
        {
            CapitalShip source = new CapitalShip
            {
                InstanceID = "ship",
                DisplayName = "Entry name",
                CurrentHullStrength = 80,
                SublightEngine = new SublightEngine { ComponentID = "engine", CurrentHealth = 75 },
            };

            CombatUnit combatant = CombatUnit.Create(source);
            CapitalShip battleShip = (CapitalShip)combatant.Unit;
            battleShip.DisplayName = "Battle name";
            battleShip.CurrentHullStrength = 20;
            battleShip.SublightEngine.CurrentHealth = 25;

            Assert.AreEqual("ship", combatant.InstanceID);
            Assert.AreEqual("Entry name", source.DisplayName);
            Assert.AreEqual(80, source.CurrentHullStrength);
            Assert.AreEqual(75, source.SublightEngine.CurrentHealth);
        }

        [Test]
        public void Create_SourceWithoutAnAssignedID_UsesOneIdentityForBothCopies()
        {
            CapitalShip source = new();
            CombatUnit combatant = CombatUnit.Create(source);

            string saved = SerializationHelper.Serialize(combatant);
            CombatUnit loaded = SerializationHelper.Deserialize<CombatUnit>(saved);

            Assert.AreEqual(source.InstanceID, combatant.InstanceID);
            Assert.AreEqual(source.InstanceID, loaded.InstanceID);
            StringAssert.DoesNotContain("SourceUnitInstanceID", saved);
        }

        [Test]
        public void Create_Starfighter_CapturesCampaignCarrierIdentity()
        {
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                StarfighterCapacity = 1,
            };
            Starfighter fighter = new Starfighter { InstanceID = "fighter" };
            carrier.AddChild(fighter);
            fighter.SetParent(carrier);

            CombatUnit combatant = CombatUnit.Create(fighter);

            Assert.AreEqual("fighter", combatant.InstanceID);
            Assert.AreEqual("carrier", combatant.CarrierID);
            Assert.IsNull(combatant.Unit.ParentNode);
        }

        [TestCase(null)]
        [TestCase("alternate-carrier")]
        public void Deserialize_CombatCarrier_RestoresCurrentAssignment(string carrierID)
        {
            CombatUnit combatant = CombatUnit.Create(new Starfighter { InstanceID = "fighter" });
            combatant.CarrierID = carrierID;

            CombatUnit loaded = SerializationHelper.Deserialize<CombatUnit>(
                SerializationHelper.Serialize(combatant)
            );

            Assert.AreEqual(carrierID, loaded.CarrierID);
        }

        [Test]
        public void GetWeaponRatings_StarfighterBanks_PreserveFractionalDamageAndRange()
        {
            Starfighter fighter = new Starfighter { InstanceID = "fighter", MaxSquadronSize = 12 };
            fighter.Components.Hardpoints.Add(
                new Hardpoint
                {
                    Banks = new()
                    {
                        new WeaponBank
                        {
                            WeaponType = HardpointWeaponType.LaserCannon,
                            Projectile = new() { Damage = 0.75 },
                            Range = 30.5,
                        },
                        new WeaponBank
                        {
                            WeaponType = HardpointWeaponType.IonCannon,
                            Projectile = new() { Damage = 1.375 },
                            Range = 12.25,
                        },
                    },
                }
            );

            CombatUnit combatant = CombatUnit.Create(fighter);
            const TacticalWeaponArc facing = TacticalWeaponArc.Forward;
            Assert.AreEqual(
                9,
                combatant.GetWeaponStrength(facing, HardpointWeaponType.LaserCannon)
            );
            Assert.AreEqual(
                30.5f,
                combatant.GetWeaponRange(facing, HardpointWeaponType.LaserCannon)
            );
            Assert.AreEqual(
                16.5,
                combatant.GetWeaponStrength(facing, HardpointWeaponType.IonCannon)
            );
            Assert.AreEqual(
                12.25f,
                combatant.GetWeaponRange(facing, HardpointWeaponType.IonCannon)
            );

            Assert.AreEqual(25.5f, combatant.GetBatteryCapacity(facing));
            ((Starfighter)combatant.Unit).Components.Hardpoints[0].CurrentHealth = 0;

            Assert.Zero(combatant.GetWeaponStrength(facing, HardpointWeaponType.LaserCannon));
            Assert.Zero(combatant.GetWeaponRange(facing, HardpointWeaponType.IonCannon));
            Assert.Zero(combatant.GetBatteryCapacity(facing));

            ((Starfighter)combatant.Unit).Components.Hardpoints[0].CurrentHealth = null;
            Assert.AreEqual(25.5f, combatant.GetBatteryCapacity(facing));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GetWeaponRatings_MultipleBanks_UseEveryEligibleBank(bool reverse)
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                @"<CapitalShip><Components><Hardpoints>
                    <Hardpoint ComponentID=""turret"">
                      <FiringArcs><Arc><SweepDegrees>45</SweepDegrees></Arc></FiringArcs>
                      <Banks>
                        <Bank BankID=""empty"" />
                        <Bank BankID=""short""><WeaponType>LaserCannon</WeaponType><Range>100</Range><Projectile><Damage>3</Damage></Projectile></Bank>
                        <Bank BankID=""long""><WeaponType>LaserCannon</WeaponType><Range>500</Range><Projectile><Damage>9</Damage></Projectile></Bank>
                        <Bank BankID=""ion""><WeaponType>IonCannon</WeaponType><Range>900</Range><Projectile><Damage>5</Damage></Projectile></Bank>
                      </Banks>
                    </Hardpoint>
                    <Hardpoint ComponentID=""timed""><Banks>
                      <Bank BankID=""rapid""><WeaponType>LaserCannon</WeaponType><Range>700</Range>
                        <RandomCooldownSeconds Min=""1"" Max=""2"" /><Projectile><Damage>7</Damage></Projectile>
                      </Bank>
                    </Banks></Hardpoint>
                    <Hardpoint ComponentID=""disabled""><CurrentHealth>0</CurrentHealth><Banks>
                      <Bank BankID=""offline""><WeaponType>LaserCannon</WeaponType><Range>1000</Range><Projectile><Damage>50</Damage></Projectile></Bank>
                    </Banks></Hardpoint>
                  </Hardpoints></Components></CapitalShip>"
            );
            if (reverse)
                ship.GetHardpoints()[0].Banks.Reverse();

            CombatUnit unit = CombatUnit.Create(ship);
            const TacticalWeaponArc facing = TacticalWeaponArc.Forward;
            const HardpointWeaponType weapon = HardpointWeaponType.LaserCannon;

            Assert.That(unit.GetWeaponStrength(facing, weapon), Is.EqualTo(19d));
            Assert.That(unit.GetWeaponRange(facing, weapon), Is.EqualTo(700f));
            Assert.That(unit.GetBatteryWeaponStrength(facing, weapon), Is.EqualTo(12d));
            Assert.That(unit.GetBatteryWeaponRange(facing, weapon), Is.EqualTo(500f));
            Assert.That(unit.GetBatteryCapacity(facing), Is.EqualTo(17f));
            Assert.IsTrue(unit.HasCustomWeaponAim);
        }

        [Test]
        public void DischargeBattery_SameFacing_KeepsEachHardpointsCharge()
        {
            CapitalShip ship = SerializationHelper.Deserialize<CapitalShip>(
                "<CapitalShip><Components><Hardpoints>"
                    + "<Hardpoint ComponentID='left'><Banks><Bank BankID='laser'><Projectile><Damage>12</Damage></Projectile></Bank></Banks></Hardpoint>"
                    + "<Hardpoint ComponentID='right'><Banks><Bank BankID='laser'><Projectile><Damage>18</Damage></Projectile></Bank></Banks></Hardpoint>"
                    + "</Hardpoints></Components></CapitalShip>"
            );
            CombatUnit unit = CombatUnit.Create(ship);
            Assert.That(unit.BatteryCount, Is.EqualTo(5));
            Assert.That(unit.GetBatteryMount(0).ComponentID, Is.EqualTo("left"));
            Assert.That(unit.GetBatteryMount(1).ComponentID, Is.EqualTo("right"));
            unit.SetBatteryCharge(0, 12, ready: true);
            unit.SetBatteryCharge(1, 18, ready: true);

            unit.DischargeBattery(0, 12);

            var restored = SerializationHelper.Deserialize<CombatUnit>(
                SerializationHelper.Serialize(unit)
            );
            Assert.That(restored.BatteryCount, Is.EqualTo(5));
            Assert.That(restored.GetBatteryCharge(0), Is.EqualTo(0));
            Assert.That(restored.IsBatteryReady(0), Is.False);
            Assert.That(restored.GetBatteryCharge(1), Is.EqualTo(18));
            Assert.That(restored.IsBatteryReady(1), Is.True);
            Assert.That(restored.QueuedBatteryCount, Is.EqualTo(1));
            Assert.That(restored.GetQueuedBattery(0), Is.EqualTo(0));
        }

        [TestCase("laser", "laser", true)]
        [TestCase(null, "bank-1", false)]
        public void GetWeaponTimers_MultipleBanks_RestoresEachTimerByBankID(
            string firstBankID,
            string expectedBankID,
            bool firstBankHasCooldown
        )
        {
            CapitalShip ship = new CapitalShip { InstanceID = "ship" };
            ship.Components.Hardpoints.Add(
                new Hardpoint
                {
                    ComponentID = "turret",
                    Banks = new()
                    {
                        new WeaponBank
                        {
                            BankID = firstBankID,
                            WeaponType = HardpointWeaponType.LaserCannon,
                            RandomCooldownSeconds = firstBankHasCooldown
                                ? new CooldownRange { Min = 2, Max = 3 }
                                : null,
                        },
                        new WeaponBank
                        {
                            BankID = "ion",
                            WeaponType = HardpointWeaponType.IonCannon,
                            RandomCooldownSeconds = new CooldownRange { Min = 8, Max = 9 },
                        },
                    },
                }
            );
            CombatUnit combatant = CombatUnit.Create(ship);
            var timers = combatant.GetWeaponTimers();
            Assert.AreEqual(2, timers.Count);
            timers[0].ReadyAtMilliseconds = 123.25;
            timers[0].FiringBurst = true;
            timers[1].ReadyAtMilliseconds = 487.5;

            XElement xml = XElement.Parse(SerializationHelper.Serialize(combatant));
            XElement[] savedTimers = xml.Element("WeaponTimers").Elements().ToArray();
            CollectionAssert.AreEqual(
                new[] { expectedBankID, "ion" },
                savedTimers.Select(timer => (string)timer.Attribute("BankID"))
            );
            Assert.That(
                savedTimers.Select(timer => (string)timer.Attribute("ComponentID")),
                Is.All.EqualTo("turret")
            );
            XElement[] banks = xml.Descendants("Banks").Single().Elements().ToArray();
            banks[0].Remove();
            banks[1].AddAfterSelf(banks[0]);

            CombatUnit loaded = SerializationHelper.Deserialize<CombatUnit>(xml.ToString());
            var loadedTimers = loaded.GetWeaponTimers().ToDictionary(timer => timer.BankID);
            Hardpoint mount = ((CapitalShip)loaded.Unit).GetHardpoints().Single();
            Assert.AreSame(mount.Banks[1], loadedTimers[expectedBankID].Bank);
            Assert.AreEqual(123.25, loadedTimers[expectedBankID].ReadyAtMilliseconds);
            Assert.IsTrue(loadedTimers[expectedBankID].FiringBurst);
            Assert.AreSame(mount.Banks[0], loadedTimers["ion"].Bank);
            Assert.AreEqual(487.5, loadedTimers["ion"].ReadyAtMilliseconds);
            Assert.IsFalse(loadedTimers["ion"].FiringBurst);
        }

        [Test]
        public void Create_UnsupportedUnit_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() => CombatUnit.Create(new Regiment()));
        }
    }
}
