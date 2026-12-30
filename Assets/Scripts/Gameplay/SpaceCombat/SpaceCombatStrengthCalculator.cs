using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Calculates strategic force strength using the weapon effectiveness applied by space combat.
    /// </summary>
    internal static class SpaceCombatStrengthCalculator
    {
        private const int _capitalFirepowerScale = 100;
        private const int _laserCapitalFirepowerDivisor = 6;
        private const int _fighterTargetWeaponScale = 10;
        private const int _fighterSpeedDivisor = 8;

        /// <summary>
        /// Returns the ready strength of a fleet against capital ships.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <param name="command">Optional command ratings for a read-only assignment estimate.</param>
        /// <returns>The fleet's capital-target combat value.</returns>
        internal static int GetFleetCombatValueAgainstCapitalShips(
            Fleet fleet,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatCommandModifiers? command = null
        )
        {
            if (fleet == null || config == null)
                return 0;

            SpaceCombatCommandModifiers modifiers =
                command
                ?? SpaceCombatCommands.GetCommandModifiers(
                    new[] { fleet },
                    null,
                    fleet.GetOwnerInstanceID()
                );
            return fleet
                .GetOperationalCapitalShips()
                .Sum(ship => GetCapitalShipCombatValueAgainstCapitalShips(ship, config, modifiers));
        }

        /// <summary>
        /// Estimates the capital-target strength carried away by a fleet after a split.
        /// </summary>
        /// <param name="ships">The departing capital ships.</param>
        /// <param name="transfers">Passenger placements that fit aboard those ships.</param>
        /// <param name="ownerInstanceId">The departing faction.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <returns>The ready strength of the ships and passengers that can depart.</returns>
        internal static int GetDepartingFleetCombatValue(
            IReadOnlyList<CapitalShip> ships,
            IReadOnlyList<(IMovable Unit, CapitalShip Receiver)> transfers,
            string ownerInstanceId,
            GameConfig.SpaceCombatConfig config
        )
        {
            var transfersByReceiver = transfers.ToLookup(
                transfer => transfer.Receiver,
                transfer => transfer.Unit
            );
            List<Officer> officers = new();
            foreach (CapitalShip ship in ships)
            {
                if (!SpaceCombatQueries.IsActiveCapitalShip(ship))
                    continue;
                officers.AddRange(ship.GetEmbarkedUnits<Officer>());
                officers.AddRange(transfersByReceiver[ship].OfType<Officer>());
            }

            SpaceCombatCommandModifiers modifiers = SpaceCombatCommands.GetFleetCommandModifiers(
                officers,
                ownerInstanceId
            );
            int strength = 0;
            foreach (CapitalShip ship in ships)
            {
                strength += GetCapitalShipCombatValueAgainstCapitalShips(ship, config, modifiers);
                if (ship.MaxHullStrength > 0 && ship.CurrentHullStrength <= 0)
                    continue;
                foreach (Starfighter fighter in transfersByReceiver[ship].OfType<Starfighter>())
                    strength += GetReadyCarriedStarfighterCombatValue(fighter, config, modifiers);
            }
            return strength;
        }

        /// <summary>
        /// Measures one side of an orbital encounter at the expected arrival time.
        /// </summary>
        /// <param name="units">The side's observed ships, passengers and planetary fighters.</param>
        /// <param name="planetaryOfficers">The officers observed on the planet.</param>
        /// <param name="ownerInstanceId">The fleet's controlling faction.</param>
        /// <param name="config">The space combat rules.</param>
        /// <param name="arrivalTicks">The travel time available to each observed unit.</param>
        /// <returns>The side's combat value, firepower and fighter count.</returns>
        internal static (
            long Combat,
            long CapitalFirepower,
            long FighterFirepower,
            int Fighters
        ) GetOrbitalCapabilitiesAtArrival(
            IReadOnlyList<IMovable> units,
            IEnumerable<Officer> planetaryOfficers,
            string ownerInstanceId,
            GameConfig.SpaceCombatConfig config,
            int arrivalTicks
        )
        {
            bool CanParticipate(CapitalShip ship) =>
                IsReadyForArrival(ship, arrivalTicks)
                && (ship.MaxHullStrength <= 0 || ship.CurrentHullStrength > 0);

            IEnumerable<Officer> officers = units
                .OfType<Officer>()
                .Where(officer =>
                    officer.GetParent() is CapitalShip carrier
                    && carrier.CurrentHullStrength > 0
                    && CanParticipate(carrier)
                );
            SpaceCombatCommandModifiers command = SpaceCombatCommands.GetFleetCommandModifiers(
                officers,
                ownerInstanceId,
                arrivalTicks,
                planetaryOfficers
            );
            long combat = 0,
                capitalFirepower = 0,
                fighterFirepower = 0;
            int fighters = 0;
            foreach (IMovable unit in units)
            {
                if (unit is CapitalShip ship && CanParticipate(ship))
                {
                    combat += CalculateCapitalShipCombatValue(
                        ship,
                        ship.CurrentHullStrength,
                        config,
                        command
                    );
                    capitalFirepower += GetCapitalShipFirepowerAgainstCapitalShips(ship);
                    fighterFirepower += GetCapitalShipFirepowerAgainstStarfighters(ship, config);
                }
                else if (
                    unit is Starfighter fighter
                    && fighter.CurrentSquadronSize > 0
                    && IsReadyForArrival(fighter, arrivalTicks)
                )
                {
                    if (fighter.GetParent() is CapitalShip carrier)
                    {
                        if (!CanParticipate(carrier))
                            continue;
                        capitalFirepower += GetStarfighterFirepowerAgainstCapitalShips(
                            fighter,
                            arrivalTicks
                        );
                    }
                    combat += GetCommandedStarfighterCombatValue(
                        fighter,
                        fighter.CurrentSquadronSize,
                        config,
                        command
                    );
                    fighterFirepower += GetStarfighterFirepowerAgainstStarfighters(
                        fighter,
                        arrivalTicks
                    );
                    fighters++;
                }
            }
            return (combat, capitalFirepower, fighterFirepower, fighters);
        }

        /// <summary>
        /// Checks current readiness or completion of an observed movement.
        /// </summary>
        /// <param name="movement">The observed movement, if any.</param>
        /// <param name="arrivalTicks">The available travel window, or null for current readiness only.</param>
        /// <returns>True when movement does not prevent participation.</returns>
        private static bool HasArrived(MovementState movement, int? arrivalTicks)
        {
            return movement == null
                || arrivalTicks.HasValue && movement.TicksRemaining() <= arrivalTicks.Value;
        }

        /// <summary>
        /// Checks readiness now or by the end of a projected travel window.
        /// </summary>
        /// <param name="unit">The manufactured unit.</param>
        /// <param name="arrivalTicks">The travel window, or null for present readiness.</param>
        /// <returns>True if the unit is ready or will finish its current journey in time.</returns>
        private static bool IsReadyForArrival(IManufacturable unit, int? arrivalTicks)
        {
            if (unit == null)
                return false;
            if (!arrivalTicks.HasValue)
                return unit.IsAtAssignedContainer();
            return unit.ManufacturingStatus
                    is ManufacturingStatus.Complete
                        or ManufacturingStatus.Delivering
                && HasArrived(unit.Movement, arrivalTicks);
        }

        /// <summary>
        /// Returns the projected strength of a fleet against capital ships.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <param name="command">Optional command ratings for a read-only assignment estimate.</param>
        /// <returns>The fleet's projected capital-target combat value.</returns>
        internal static int GetProjectedFleetCombatValueAgainstCapitalShips(
            Fleet fleet,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatCommandModifiers? command = null
        )
        {
            if (fleet == null || config == null)
                return 0;

            SpaceCombatCommandModifiers modifiers =
                command
                ?? SpaceCombatCommands.GetCommandModifiers(
                    new[] { fleet },
                    null,
                    fleet.GetOwnerInstanceID()
                );
            return fleet
                .GetChildren<CapitalShip>()
                .Sum(ship =>
                    GetProjectedCapitalShipCombatValueAgainstCapitalShips(ship, config, modifiers)
                );
        }

        /// <summary>
        /// Returns one ready capital ship's strength against capital ships, including its fighters.
        /// </summary>
        /// <param name="ship">The capital ship to inspect.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <param name="command">The fleet's effective command ratings.</param>
        /// <param name="arrivalTicks">The observed travel window, or null for current readiness.</param>
        /// <returns>The ship group's capital-target combat value.</returns>
        private static int GetCapitalShipCombatValueAgainstCapitalShips(
            CapitalShip ship,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatCommandModifiers command,
            int? arrivalTicks = null
        )
        {
            if (
                ship == null
                || !IsReadyForArrival(ship, arrivalTicks)
                || (ship.MaxHullStrength > 0 && ship.CurrentHullStrength <= 0)
            )
                return 0;

            return CalculateCapitalShipCombatValue(ship, ship.CurrentHullStrength, config, command)
                + ship.GetChildren<Starfighter>()
                    .Where(fighter => fighter != null)
                    .Sum(fighter =>
                        GetReadyCarriedStarfighterCombatValue(
                            fighter,
                            config,
                            command,
                            arrivalTicks
                        )
                    );
        }

        /// <summary>
        /// Returns one projected capital ship's strength against capital ships, including its fighters.
        /// </summary>
        /// <param name="ship">The capital ship to inspect.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <param name="command">The fleet's effective command ratings.</param>
        /// <returns>The ship group's projected capital-target combat value.</returns>
        internal static int GetProjectedCapitalShipCombatValueAgainstCapitalShips(
            CapitalShip ship,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatCommandModifiers command = default
        )
        {
            if (
                ship == null
                || (
                    ship.ManufacturingStatus == ManufacturingStatus.Complete
                    && ship.MaxHullStrength > 0
                    && ship.CurrentHullStrength <= 0
                )
            )
                return 0;

            int hullStrength =
                ship.ManufacturingStatus == ManufacturingStatus.Complete
                    ? ship.CurrentHullStrength
                    : ship.MaxHullStrength;
            return CalculateCapitalShipCombatValue(ship, hullStrength, config, command)
                + ship.GetChildren<Starfighter>()
                    .Where(fighter => fighter != null)
                    .Sum(fighter =>
                        GetProjectedCarriedStarfighterCombatValue(fighter, config, command)
                    );
        }

        /// <summary>
        /// Returns a capital-ship weapon's damage multiplier for the selected target type.
        /// </summary>
        /// <param name="weaponType">The primary weapon type.</param>
        /// <param name="targetsFighters">Whether the target is a fighter squadron.</param>
        /// <param name="laserCannonCapitalDamageMultiplier">
        /// The configured capital-target damage multiplier for laser cannons.
        /// </param>
        /// <param name="turbolaserFighterDamageMultiplier">
        /// The configured fighter-target damage multiplier for turbolasers.
        /// </param>
        /// <returns>The target-specific damage multiplier.</returns>
        internal static double GetPrimaryWeaponTargetMultiplier(
            HardpointWeaponType weaponType,
            bool targetsFighters,
            double laserCannonCapitalDamageMultiplier,
            double turbolaserFighterDamageMultiplier
        )
        {
            if (weaponType == HardpointWeaponType.IonCannon && targetsFighters)
                return 0;
            if (weaponType == HardpointWeaponType.Turbolaser && targetsFighters)
                return Math.Max(0, turbolaserFighterDamageMultiplier);
            if (weaponType == HardpointWeaponType.LaserCannon && !targetsFighters)
                return Math.Max(0, laserCannonCapitalDamageMultiplier);
            return 1;
        }

        /// <summary>
        /// Applies the configured capital-target effectiveness to a primary rating.
        /// </summary>
        /// <param name="type">The weapon category being evaluated.</param>
        /// <param name="config">The active damage multipliers.</param>
        /// <returns>The damage multiplier against capital ships.</returns>
        private static double GetCapitalTargetWeight(
            HardpointWeaponType type,
            GameConfig.SpaceCombatConfig config
        ) =>
            GetPrimaryWeaponTargetMultiplier(
                type,
                false,
                config.LaserCannonCapitalDamageMultiplier,
                config.TurbolaserFighterDamageMultiplier
            );

        /// <summary>
        /// Calculates one capital ship's durability-adjusted value against capital ships.
        /// </summary>
        /// <param name="ship">The capital ship to inspect.</param>
        /// <param name="hullStrength">The hull strength used by the estimate.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <param name="command">The fleet's effective command ratings.</param>
        /// <returns>The ship's capital-target combat value.</returns>
        private static int CalculateCapitalShipCombatValue(
            CapitalShip ship,
            int hullStrength,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatCommandModifiers command
        )
        {
            var weapons = ship.GetPrimaryWeaponTotals(operationalOnly: true);
            double attackStrength =
                weapons.Turbolasers * GetCapitalTargetWeight(HardpointWeaponType.Turbolaser, config)
                + weapons.IonCannons * GetCapitalTargetWeight(HardpointWeaponType.IonCannon, config)
                + weapons.LaserCannons
                    * GetCapitalTargetWeight(HardpointWeaponType.LaserCannon, config);

            long durability = Math.Max(0L, hullStrength) + Math.Max(0L, ship.MaxShieldStrength);
            // Sustained fire scales with the Admiral's additive weapon-recharge budget.
            double rechargeBonus =
                config.AdmiralLeadershipDivisor > 0
                    ? (double)command.AdmiralLeadership / config.AdmiralLeadershipDivisor
                    : 0;
            attackStrength *= 1 + rechargeBonus / Math.Max(1, ship.WeaponRecharge);
            if (attackStrength <= 0 || durability <= 0)
                return attackStrength >= int.MaxValue ? int.MaxValue : (int)attackStrength;

            double combatValue = Math.Sqrt(attackStrength * durability);
            return combatValue >= int.MaxValue ? int.MaxValue : (int)combatValue;
        }

        /// <summary>
        /// Returns a capital ship's strongest-arc firepower against capital ships.
        /// </summary>
        /// <param name="ship">The capital ship to inspect.</param>
        /// <returns>The capital-target firepower.</returns>
        internal static int GetCapitalShipFirepowerAgainstCapitalShips(CapitalShip ship)
        {
            return GetStrongestArcFirepower(
                ship,
                turbolaserWeight: _capitalFirepowerScale * _laserCapitalFirepowerDivisor,
                ionCannonWeight: _capitalFirepowerScale * _laserCapitalFirepowerDivisor,
                laserCannonWeight: _capitalFirepowerScale,
                weightDivisor: _laserCapitalFirepowerDivisor,
                maneuverMultiplier: 1
            );
        }

        /// <summary>
        /// Returns a capital ship's strongest-arc firepower against starfighters.
        /// </summary>
        /// <param name="ship">The capital ship to inspect.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <returns>The fighter-target firepower.</returns>
        internal static int GetCapitalShipFirepowerAgainstStarfighters(
            CapitalShip ship,
            GameConfig.SpaceCombatConfig config
        )
        {
            if (config == null)
                return 0;

            return GetStrongestArcFirepower(
                ship,
                turbolaserWeight: _fighterTargetWeaponScale
                    * Math.Max(0, config.TurbolaserFighterDamageMultiplier),
                ionCannonWeight: 0,
                laserCannonWeight: _fighterTargetWeaponScale,
                weightDivisor: 1,
                maneuverMultiplier: Math.Max(0, ship?.Maneuverability ?? 0)
            );
        }

        /// <summary>
        /// Returns whether a ship is an armed escort without bombardment or interdiction capability.
        /// </summary>
        /// <param name="ship">The capital ship to inspect.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <returns>True when the ship satisfies the armed escort capability.</returns>
        internal static bool IsArmedEscort(CapitalShip ship, GameConfig.SpaceCombatConfig config)
        {
            return ship is { Bombardment: <= 0, HasGravityWell: false }
                && GetCapitalShipFirepowerAgainstStarfighters(ship, config) > 0;
        }

        /// <summary>
        /// Returns a ready starfighter squadron's firepower against capital ships.
        /// </summary>
        /// <param name="fighter">The starfighter squadron to inspect.</param>
        /// <param name="arrivalTicks">The observed travel window, or null for current readiness.</param>
        /// <returns>The capital-target firepower.</returns>
        internal static int GetStarfighterFirepowerAgainstCapitalShips(
            Starfighter fighter,
            int? arrivalTicks = null
        )
        {
            return IsReadyForArrival(fighter, arrivalTicks)
                ? GetStarfighterFirepower(
                    fighter,
                    fighter.CurrentSquadronSize,
                    targetsFighters: false
                )
                : 0;
        }

        /// <summary>
        /// Returns a ready starfighter squadron's firepower against starfighters.
        /// </summary>
        /// <param name="fighter">The starfighter squadron to inspect.</param>
        /// <param name="arrivalTicks">The observed travel window, or null for current readiness.</param>
        /// <returns>The fighter-target firepower.</returns>
        internal static int GetStarfighterFirepowerAgainstStarfighters(
            Starfighter fighter,
            int? arrivalTicks = null
        )
        {
            return IsReadyForArrival(fighter, arrivalTicks)
                ? GetStarfighterFirepower(
                    fighter,
                    fighter.CurrentSquadronSize,
                    targetsFighters: true
                )
                : 0;
        }

        /// <summary>
        /// Returns a starfighter squadron's projected firepower against capital ships.
        /// </summary>
        /// <param name="fighter">The starfighter squadron to inspect.</param>
        /// <returns>The projected capital-target firepower.</returns>
        internal static int GetProjectedStarfighterFirepowerAgainstCapitalShips(Starfighter fighter)
        {
            if (fighter == null)
                return 0;

            int squadronSize =
                fighter.ManufacturingStatus == ManufacturingStatus.Complete
                    ? fighter.CurrentSquadronSize
                    : fighter.MaxSquadronSize;
            return GetStarfighterFirepower(fighter, squadronSize, targetsFighters: false);
        }

        /// <summary>
        /// Returns a starfighter squadron's projected firepower against starfighters.
        /// </summary>
        /// <param name="fighter">The starfighter squadron to inspect.</param>
        /// <returns>The projected fighter-target firepower.</returns>
        internal static int GetProjectedStarfighterFirepowerAgainstStarfighters(Starfighter fighter)
        {
            if (fighter == null)
                return 0;

            int squadronSize =
                fighter.ManufacturingStatus == ManufacturingStatus.Complete
                    ? fighter.CurrentSquadronSize
                    : fighter.MaxSquadronSize;
            return GetStarfighterFirepower(fighter, squadronSize, targetsFighters: true);
        }

        /// <summary>
        /// Calculates strongest-arc firepower using target-specific weapon weights.
        /// </summary>
        /// <param name="ship">The capital ship to inspect.</param>
        /// <param name="turbolaserWeight">Turbolaser target weight.</param>
        /// <param name="ionCannonWeight">Ion-cannon target weight.</param>
        /// <param name="laserCannonWeight">Laser-cannon target weight.</param>
        /// <param name="weightDivisor">Common divisor applied after weighting.</param>
        /// <param name="maneuverMultiplier">Target-tracking multiplier.</param>
        /// <returns>The strongest-arc firepower.</returns>
        private static int GetStrongestArcFirepower(
            CapitalShip ship,
            double turbolaserWeight,
            double ionCannonWeight,
            double laserCannonWeight,
            double weightDivisor,
            double maneuverMultiplier
        )
        {
            if (ship == null)
                return 0;

            Span<CapitalShip.PrimaryBattery> batteries = stackalloc CapitalShip.PrimaryBattery[4];
            ship.ReadPrimaryBatteries(batteries, operationalOnly: true);
            double strongestWeighted = 0;
            int strongestWeaponCount = 0;
            foreach (TacticalWeaponArc arc in CapitalShip.WeaponArcs)
            {
                var battery = batteries[(int)arc];
                int turbolasers = Math.Max(0, battery.Turbolasers);
                int ionCannons = Math.Max(0, battery.IonCannons);
                int laserCannons = Math.Max(0, battery.LaserCannons);
                double weighted =
                    turbolasers * turbolaserWeight
                    + ionCannons * ionCannonWeight
                    + laserCannons * laserCannonWeight;
                if (weighted <= strongestWeighted)
                    continue;

                strongestWeighted = weighted;
                strongestWeaponCount =
                    (turbolaserWeight > 0 ? turbolasers : 0)
                    + (ionCannonWeight > 0 ? ionCannons : 0)
                    + (laserCannonWeight > 0 ? laserCannons : 0);
            }

            if (strongestWeighted <= 0 || strongestWeaponCount <= 0)
                return 0;

            double value =
                strongestWeighted
                * Math.Max(0, ship.WeaponRecharge)
                * Math.Max(0, maneuverMultiplier)
                / strongestWeaponCount
                / Math.Max(1, weightDivisor);
            return value >= int.MaxValue ? int.MaxValue : (int)value;
        }

        /// <summary>
        /// Returns the ready strength of a carried fighter squadron.
        /// </summary>
        /// <param name="fighter">The fighter squadron to inspect.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <param name="command">The fleet's effective command ratings.</param>
        /// <param name="arrivalTicks">The observed travel window, or null for current readiness.</param>
        /// <returns>The squadron's ready combat value.</returns>
        private static int GetReadyCarriedStarfighterCombatValue(
            Starfighter fighter,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatCommandModifiers command,
            int? arrivalTicks = null
        )
        {
            if (!IsReadyForArrival(fighter, arrivalTicks))
                return 0;

            return GetCommandedStarfighterCombatValue(
                fighter,
                fighter.CurrentSquadronSize,
                config,
                command
            );
        }

        /// <summary>
        /// Returns the projected strength of a carried fighter squadron.
        /// </summary>
        /// <param name="fighter">The fighter squadron to inspect.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <param name="command">The fleet's effective command ratings.</param>
        /// <returns>The squadron's projected combat value.</returns>
        internal static int GetProjectedCarriedStarfighterCombatValue(
            Starfighter fighter,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatCommandModifiers command
        )
        {
            int squadronSize =
                fighter.ManufacturingStatus == ManufacturingStatus.Complete
                    ? fighter.CurrentSquadronSize
                    : fighter.MaxSquadronSize;
            return GetCommandedStarfighterCombatValue(fighter, squadronSize, config, command);
        }

        /// <summary>
        /// Estimates a squadron's strength with the additive bonus on each usable weapon lane.
        /// </summary>
        /// <param name="fighter">The squadron to inspect.</param>
        /// <param name="squadronSize">The surviving or projected squadron size.</param>
        /// <param name="config">The space-combat rules.</param>
        /// <param name="command">The fleet's effective command ratings.</param>
        /// <returns>The command-adjusted squadron value, without multiplying full-squadron weapon ratings.</returns>
        private static int GetCommandedStarfighterCombatValue(
            Starfighter fighter,
            int squadronSize,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatCommandModifiers command
        )
        {
            int lanes =
                (fighter.LaserCannon > 0 ? 1 : 0)
                + (fighter.IonCannon > 0 ? 1 : 0)
                + (fighter.Torpedoes > 0 ? 1 : 0);
            double bonus =
                config.CommanderCombatDivisor > 0
                    ? (double)command.CommanderCombat / config.CommanderCombatDivisor
                    : 0;
            double fraction =
                fighter.MaxSquadronSize > 0
                    ? (double)Math.Max(0, squadronSize) / fighter.MaxSquadronSize
                    : 1;
            double value = fighter.CalculateCombatValue(squadronSize) + bonus * lanes * fraction;
            return value >= int.MaxValue ? int.MaxValue : (int)value;
        }

        /// <summary>
        /// Returns the fleet-rating contribution of a carried fighter squadron.
        /// </summary>
        /// <param name="fighter">The fighter squadron to inspect.</param>
        /// <param name="squadronSize">The squadron size used by the estimate.</param>
        /// <param name="targetsFighters">Whether the target is a fighter squadron.</param>
        /// <returns>The fighter contribution.</returns>
        private static int GetStarfighterFirepower(
            Starfighter fighter,
            int squadronSize,
            bool targetsFighters
        )
        {
            int count = Math.Max(0, squadronSize);
            if (targetsFighters)
            {
                if (fighter.LaserCannon <= 0)
                    return 0;

                long baseValue =
                    (long)Math.Max(0, fighter.Agility) * count * _fighterTargetWeaponScale;
                long value =
                    baseValue
                    + (long)Math.Max(0, fighter.SublightSpeed) * baseValue / _fighterSpeedDivisor;
                return value >= int.MaxValue ? int.MaxValue : (int)value;
            }

            int ionCannons = Math.Max(0, fighter.IonCannon);
            int lasers = Math.Max(0, fighter.LaserCannon);
            int weaponCount = ionCannons + lasers;
            if (weaponCount <= 0)
                return 0;

            long weighted =
                (long)ionCannons * _capitalFirepowerScale * _laserCapitalFirepowerDivisor
                + (long)lasers * _capitalFirepowerScale;
            long capitalValue = weighted * count / weaponCount / _laserCapitalFirepowerDivisor;
            return capitalValue >= int.MaxValue ? int.MaxValue : (int)capitalValue;
        }
    }
}
