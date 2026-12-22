using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class SpaceCombatStrengthCalculatorTests
    {
        [TestCase(0.5, 30)]
        [TestCase(0.25, 15)]
        public void GetCapitalShipFirepowerAgainstStarfighters_ConfiguredMultiplier_ScalesTurbolasers(
            double multiplier,
            int expectedFirepower
        )
        {
            CapitalShip ship = CreateTurbolaserShip();
            GameConfig.SpaceCombatConfig config = new GameConfig.SpaceCombatConfig
            {
                TurbolaserFighterDamageMultiplier = multiplier,
            };

            int firepower =
                SpaceCombatStrengthCalculator.GetCapitalShipFirepowerAgainstStarfighters(
                    ship,
                    config
                );

            Assert.AreEqual(expectedFirepower, firepower);
        }

        [Test]
        public void GetCapitalShipFirepowerAgainstStarfighters_EqualWeightedArcs_UsesFirstArc()
        {
            CapitalShip ship = CreateTurbolaserShip();
            ship.SetPrimaryWeaponStrength(
                HardpointWeaponType.LaserCannon,
                TacticalWeaponArc.Aft,
                2
            );
            var config = new GameConfig.SpaceCombatConfig
            {
                TurbolaserFighterDamageMultiplier = 0.5,
            };

            Assert.AreEqual(
                30,
                SpaceCombatStrengthCalculator.GetCapitalShipFirepowerAgainstStarfighters(
                    ship,
                    config
                )
            );
        }

        [Test]
        public void GetCapitalShipFirepowerAgainstStarfighters_FractionalBanks_TruncatesPerTypeAndArc()
        {
            CapitalShip ship = CreateTurbolaserShip();
            var banks = ship.Components.Hardpoints.Single().Banks;
            banks.Clear();
            banks.Add(
                new WeaponBank
                {
                    WeaponType = HardpointWeaponType.Turbolaser,
                    Projectile = new() { Damage = 0.75 },
                }
            );
            banks.Add(
                new WeaponBank
                {
                    WeaponType = HardpointWeaponType.Turbolaser,
                    Projectile = new() { Damage = 0.75 },
                }
            );
            banks.Add(
                new WeaponBank
                {
                    WeaponType = HardpointWeaponType.LaserCannon,
                    Projectile = new() { Damage = 0.75 },
                }
            );
            banks.Add(
                new WeaponBank
                {
                    WeaponType = HardpointWeaponType.TorpedoLauncher,
                    Projectile = new() { Damage = 20 },
                }
            );
            var config = new GameConfig.SpaceCombatConfig
            {
                TurbolaserFighterDamageMultiplier = 0.5,
            };

            Assert.AreEqual(
                30,
                SpaceCombatStrengthCalculator.GetCapitalShipFirepowerAgainstStarfighters(
                    ship,
                    config
                )
            );
        }

        [Test]
        public void IsArmedEscort_DisabledTurbolaserEffectiveness_RejectsTurbolaserOnlyShip()
        {
            CapitalShip ship = CreateTurbolaserShip();
            GameConfig.SpaceCombatConfig config = new GameConfig.SpaceCombatConfig
            {
                TurbolaserFighterDamageMultiplier = 0,
            };

            bool isEscort = SpaceCombatStrengthCalculator.IsArmedEscort(ship, config);

            Assert.IsFalse(isEscort);
        }

        [Test]
        public void GetFleetCombatValueAgainstCapitalShips_DisabledMounts_OnlyCountsWorkingWeapons()
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            PlanetSector sector = new() { InstanceID = "sector" };
            Planet planet = new() { InstanceID = "planet" };
            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip ship = CreateTurbolaserShip();
            ship.InstanceID = "ship";
            ship.OwnerInstanceID = "empire";
            ship.ManufacturingStatus = ManufacturingStatus.Complete;
            ship.MaxHullStrength = ship.CurrentHullStrength = 100;
            ship.SetPrimaryWeaponStrength(HardpointWeaponType.IonCannon, TacticalWeaponArc.Aft, 5);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            var mounts = ship.Components.Hardpoints.ToArray();
            int ready = SpaceCombatStrengthCalculator.GetFleetCombatValueAgainstCapitalShips(
                fleet,
                config.Combat.SpaceCombat
            );

            mounts[0].CurrentHealth = 0;
            int reduced = SpaceCombatStrengthCalculator.GetFleetCombatValueAgainstCapitalShips(
                fleet,
                config.Combat.SpaceCombat
            );
            mounts[1].CurrentHealth = 0;

            Assert.That(reduced, Is.GreaterThan(0).And.LessThan(ready));
            Assert.That(
                SpaceCombatStrengthCalculator.GetFleetCombatValueAgainstCapitalShips(
                    fleet,
                    config.Combat.SpaceCombat
                ),
                Is.Zero
            );
        }

        /// <summary>
        /// Creates a capital ship whose fighter-target strength comes entirely from turbolasers.
        /// </summary>
        /// <returns>The configured capital ship.</returns>
        private static CapitalShip CreateTurbolaserShip()
        {
            CapitalShip ship = new CapitalShip { Maneuverability = 2, WeaponRecharge = 3 };
            ship.SetPrimaryWeaponStrength(
                HardpointWeaponType.Turbolaser,
                TacticalWeaponArc.Forward,
                4
            );
            return ship;
        }
    }
}
