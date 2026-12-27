using System;
using System.Collections.Generic;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Random;

namespace Rebellion.Tactical
{
    internal sealed class TacticalCombatDamage
    {
        // A positive delay stops movement until the next systems update. A nanosecond
        // preserves this pause when several hits arrive together, using a normal float.
        private const float _ionMovementPauseSeconds = 1e-9f;

        private const int _systemDamageSteps = 4;

        private static readonly TacticalShipSystem[] _repairOrder =
        {
            TacticalShipSystem.Engines,
            TacticalShipSystem.Shields,
            TacticalShipSystem.Hyperdrive,
            TacticalShipSystem.TractorBeam,
            TacticalShipSystem.Weapons,
        };

        internal event Action<CombatUnit, TacticalSystemEvent> SystemChangeRequested;
        internal event Action<CombatUnit, string> LethalHit;
        internal event Action<
            CombatUnit,
            HardpointWeaponType,
            TacticalCombatImpactKind,
            TacticalCombatShot
        > ImpactApplied;

        /// <summary>
        /// Applies a queued component hit or repair.
        /// </summary>
        /// <param name="unit">The affected participant.</param>
        /// <param name="system">The affected component.</param>
        /// <param name="isRepair">Whether to repair one damage level.</param>
        internal static void ApplyComponentEvent(
            CombatUnit unit,
            TacticalShipSystem system,
            bool isRepair
        )
        {
            if (unit.Unit is not CapitalShip ship || (isRepair && unit.DamageEventCount == 0))
                return;

            if (isRepair)
                unit.DamageEventCount--;
            else
                unit.DamageEventCount++;

            if (system == TacticalShipSystem.Hyperdrive)
            {
                ChangeDriveDamage(ship, isRepair);
                return;
            }

            IReadOnlyList<ShipComponent> parts = GetSystemParts(ship, system);
            foreach (ShipComponent part in parts)
            {
                if (!ProvidesSystem(part, system) || part.Health <= 0)
                    continue;

                double health = part.CurrentHealth ?? part.Health;
                double delta = part.Health / _systemDamageSteps;
                health = Math.Clamp(health + (isRepair ? delta : -delta), 0, part.Health);
                part.CurrentHealth = health < part.Health ? health : null;
            }
        }

        /// <summary>
        /// Derives the tactical system's effectiveness from damage on its installed components.
        /// </summary>
        /// <param name="unit">The affected participant.</param>
        /// <param name="system">The system being assessed.</param>
        /// <returns>Damage in the original system scale, or the disabled drive count.</returns>
        internal static uint GetDamage(CombatUnit unit, TacticalShipSystem system)
        {
            return unit.Unit is CapitalShip ship ? GetDamage(ship, system) : 0;
        }

        /// <summary>
        /// Projects installed capital-ship health onto the tactical damage scale.
        /// </summary>
        /// <param name="ship">The capital ship carrying the equipment.</param>
        /// <param name="system">The system being assessed.</param>
        /// <returns>The number of quarter-strength reductions or disabled drives.</returns>
        internal static uint GetDamage(CapitalShip ship, TacticalShipSystem system)
        {
            if (system != TacticalShipSystem.Hyperdrive)
                return GetDamage(GetSystemParts(ship, system), system);

            uint disabled = 0;
            int slotCount = ship.HyperdriveSlotCount;
            for (int index = 0; index < slotCount; index++)
                if (GetInstalledDrive(ship, index) is { IsOperational: false })
                    disabled++;
            return disabled;
        }

        /// <summary>
        /// Calculates system damage from all parts supplying that system.
        /// </summary>
        /// <param name="parts">The available equipment.</param>
        /// <param name="system">The system being assessed.</param>
        /// <returns>The number of quarter-strength reductions.</returns>
        private static uint GetDamage(IReadOnlyList<ShipComponent> parts, TacticalShipSystem system)
        {
            double damage = 0;
            int count = 0;
            for (int index = 0; index < parts.Count; index++)
            {
                ShipComponent part = parts[index];
                if (!ProvidesSystem(part, system) || part.Health <= 0)
                    continue;
                damage += 1 - (part.CurrentHealth ?? part.Health) / part.Health;
                count++;
            }
            return count == 0
                ? 0
                : (uint)
                    Math.Clamp(
                        Math.Round(damage * _systemDamageSteps / count),
                        0,
                        _systemDamageSteps
                    );
        }

        /// <summary>
        /// Gets the component collection to search for a tactical system.
        /// </summary>
        /// <param name="ship">The capital ship carrying the equipment.</param>
        /// <param name="system">The system to assess.</param>
        /// <returns>The ship's hardpoints or installed parts.</returns>
        private static IReadOnlyList<ShipComponent> GetSystemParts(
            CapitalShip ship,
            TacticalShipSystem system
        ) =>
            system == TacticalShipSystem.Weapons
                ? ship.Components.Hardpoints
                : ship.Components.Items;

        /// <summary>
        /// Checks whether a component contributes to a tactical system.
        /// </summary>
        /// <param name="part">The installed component.</param>
        /// <param name="system">The system to assess.</param>
        /// <returns>Whether the component supplies the system.</returns>
        private static bool ProvidesSystem(ShipComponent part, TacticalShipSystem system) =>
            system switch
            {
                TacticalShipSystem.Shields => part is ShieldGenerator,
                TacticalShipSystem.Weapons => part is Hardpoint,
                TacticalShipSystem.Engines => part is SublightEngine,
                TacticalShipSystem.TractorBeam => part is TractorBeam,
                _ => false,
            };

        /// <summary>
        /// Gets the rated drive eligible for damage at the given slot.
        /// </summary>
        /// <param name="ship">The capital ship carrying the drive.</param>
        /// <param name="index">The zero-based drive slot.</param>
        /// <returns>The eligible hyperdrive, or null when the slot cannot take damage.</returns>
        private static Hyperdrive GetInstalledDrive(CapitalShip ship, int index)
        {
            Hyperdrive drive = ship.Components.GetDrive(index);
            int rating = drive?.Rating ?? 0;
            return (index == 0 ? rating != 0 : rating > 0) ? drive : null;
        }

        /// <summary>
        /// Damages the first working drive or repairs the last disabled drive in equipment order.
        /// </summary>
        /// <param name="ship">The affected capital ship.</param>
        /// <param name="isRepair">Whether the event repairs a drive.</param>
        private static void ChangeDriveDamage(CapitalShip ship, bool isRepair)
        {
            int slotCount = ship.HyperdriveSlotCount;
            for (int position = 0; position < slotCount; position++)
            {
                int index = isRepair ? slotCount - 1 - position : position;
                if (GetInstalledDrive(ship, index) is not { } drive)
                    continue;
                if (drive.IsOperational == isRepair)
                    continue;

                drive.CurrentHealth = isRepair ? null : 0;
                return;
            }
        }

        /// <summary>
        /// Gets the shield recharge available for one second and updates the fighter's stored sample.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The live recharge budget after hull and component damage.</returns>
        internal static double GetShieldRecharge(CombatUnit unit)
        {
            if (unit.IsFighter)
            {
                double recharge = (double)unit.Hull * 0.025f / 8.0f;
                unit.ShieldRechargeSample = (float)recharge;
                return recharge;
            }
            return GetCapitalShieldRecharge(unit, unit.ShieldRechargeSample);
        }

        /// <summary>
        /// Calculates how much shield charge the ship can recover this update.
        /// </summary>
        /// <param name="unit">Ship receiving the recharge.</param>
        /// <param name="rechargeRate">Authored recharge rating.</param>
        /// <returns>The charge available for this update.</returns>
        private static double GetCapitalShieldRecharge(CombatUnit unit, float rechargeRate)
        {
            float scaled = unit.ScaleByHull(rechargeRate);
            double remaining =
                scaled - (double)rechargeRate * 0.25f * GetDamage(unit, TacticalShipSystem.Shields);
            return double.IsNaN(remaining) || remaining < 0 ? 0 : remaining;
        }

        /// <summary>
        /// Compares live recharge with its current stored rate, retaining the getter's sample update.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The recharge ratio, or zero when the stored rate is zero or unordered.</returns>
        internal static double GetShieldRechargeRatio(CombatUnit unit)
        {
            if (unit.ShieldRechargeSample == 0 || float.IsNaN(unit.ShieldRechargeSample))
                return 0;
            double recharge = GetShieldRecharge(unit);
            return recharge / unit.ShieldRechargeSample;
        }

        /// <summary>
        /// Recharges shields, recovers temporary delays, and requests due component repairs.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <param name="elapsedMilliseconds">The system update interval in milliseconds.</param>
        /// <param name="random">The battle's random-number stream.</param>
        internal void AdvanceSystems(
            CombatUnit unit,
            float elapsedMilliseconds,
            IRandomNumberProvider random
        )
        {
            float seconds = elapsedMilliseconds * 0.001f;
            if (unit.IsFighter)
            {
                // The original fighter update scales the previous cap each time.
                double limit = (double)unit.Hull * unit.ShieldLimit / unit.MaximumHull;
                unit.ShieldLimit = (float)limit;
                unit.Shields = (float)(limit > unit.Shields ? unit.Shields : limit);
            }
            double recharge = GetShieldRecharge(unit) * seconds;
            if (unit.ShieldLimit - unit.Shields > 0)
            {
                double charged = recharge + unit.Shields;
                unit.Shields = (float)(charged >= unit.ShieldLimit ? unit.ShieldLimit : charged);
            }
            if (unit.IsFighter)
                return;

            unit.MovementDelay = DecayDelay(unit.MovementDelay, elapsedMilliseconds);
            unit.AttackDelay = DecayDelay(unit.AttackDelay, elapsedMilliseconds);
            if (unit.DamageEventCount == 0)
                return;
            unit.RepairMilliseconds -= elapsedMilliseconds;
            if (unit.RepairMilliseconds > 0)
                return;
            unit.RepairMilliseconds = 50000;
            RequestComponentRepair(unit, random);
        }

        /// <summary>
        /// Stores elapsed seconds before reducing a positive disruption delay.
        /// </summary>
        /// <param name="delay">The stored disruption delay in seconds.</param>
        /// <param name="elapsedMilliseconds">The elapsed repair interval in milliseconds.</param>
        /// <returns>The remaining delay after its ordered lower-bound comparison.</returns>
        private static float DecayDelay(float delay, float elapsedMilliseconds)
        {
            if (!(delay > 0))
                return delay;
            float seconds = (float)((double)elapsedMilliseconds * 0.001f);
            float remaining = delay - seconds;
            return remaining < 0 || float.IsNaN(remaining) ? 0 : remaining;
        }

        /// <summary>
        /// Applies one weapon impact and requests its resulting component events.
        /// </summary>
        /// <param name="unit">The unit receiving the impact.</param>
        /// <param name="weapon">The impacting weapon.</param>
        /// <param name="damage">The queued attack strength.</param>
        /// <param name="ownTurnBudget">The target's current maneuver rating.</param>
        /// <param name="attackerTurnBudget">The attacker's current maneuver rating.</param>
        /// <param name="random">The battle's random-number stream.</param>
        /// <param name="attackerInstanceID">The firing unit's identity for a lethal impact report.</param>
        /// <param name="playSound">The encounter audio callback, when playback is available.</param>
        /// <param name="useAuthoredDamage">Whether to apply the projectile's damage directly.</param>
        /// <param name="shot">The discharge supplying presentation data.</param>
        /// <returns>The affected surface, destruction, or no impact for an inactive target.</returns>
        internal TacticalCombatImpactKind ApplyHit(
            CombatUnit unit,
            HardpointWeaponType weapon,
            float damage,
            float ownTurnBudget,
            float attackerTurnBudget,
            IRandomNumberProvider random,
            string attackerInstanceID,
            Action<TacticalCombatImpactKind> playSound = null,
            bool useAuthoredDamage = false,
            TacticalCombatShot shot = default
        )
        {
            if (!unit.IsAlive)
            {
                unit.Hull = 0;
                return TacticalCombatImpactKind.None;
            }

            float previousHull = unit.Hull;
            float previousShields = unit.Shields;
            double applied = damage;
            if (!useAuthoredDamage)
            {
                if (unit.IsFighter && weapon != HardpointWeaponType.TorpedoLauncher)
                {
                    float ratio = (float)((double)ownTurnBudget / attackerTurnBudget);
                    applied /= Math.Max(ratio, 0.1f);
                }
                applied = Math.Max(applied, 1);
            }
            double remainingShields = (double)previousShields - applied;
            bool absorbed = remainingShields >= 0;
            float shieldCharge = absorbed ? (float)remainingShields : 0;
            unit.Shields = shieldCharge;
            if (!absorbed)
            {
                if (weapon == HardpointWeaponType.IonCannon)
                {
                    playSound?.Invoke(TacticalCombatImpactKind.Hull);
                    ImpactApplied?.Invoke(unit, weapon, TacticalCombatImpactKind.Hull, shot);
                    if (!unit.IsFighter)
                        RequestIonDisruption(unit, (float)-remainingShields, random);
                    return TacticalCombatImpactKind.Hull;
                }

                float remainingHull = (float)(remainingShields + previousHull);
                unit.Hull = remainingHull;
                playSound?.Invoke(TacticalCombatImpactKind.Hull);
                if (!unit.IsAlive)
                {
                    LethalHit?.Invoke(unit, attackerInstanceID);
                    unit.Hull = 0;
                    ImpactApplied?.Invoke(unit, weapon, TacticalCombatImpactKind.Destroyed, shot);
                    playSound?.Invoke(TacticalCombatImpactKind.Destroyed);
                    return TacticalCombatImpactKind.Destroyed;
                }

                ImpactApplied?.Invoke(unit, weapon, TacticalCombatImpactKind.Hull, shot);
                if (!unit.IsFighter)
                    RequestHullHitEvent(unit, previousHull, random);
                return TacticalCombatImpactKind.Hull;
            }

            playSound?.Invoke(TacticalCombatImpactKind.Shield);
            if (!unit.IsFighter)
            {
                double progress =
                    100.0 / previousShields * ((double)previousShields - shieldCharge);
                float chance = progress < 1 ? 1 : (float)progress;
                if (!(random.NextInt(0, 101) > chance))
                    SystemChangeRequested?.Invoke(
                        unit,
                        new TacticalSystemEvent(TacticalShipSystem.Shields, false)
                    );
            }
            ImpactApplied?.Invoke(unit, weapon, TacticalCombatImpactKind.Shield, shot);
            return TacticalCombatImpactKind.Shield;
        }

        /// <summary>
        /// Requests the component event selected after a surviving hull impact.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <param name="previousHull">The hull strength before impact.</param>
        /// <param name="random">The battle's random-number stream.</param>
        private void RequestHullHitEvent(
            CombatUnit unit,
            float previousHull,
            IRandomNumberProvider random
        )
        {
            double score =
                ((double)unit.Hull - previousHull) * 100 / previousHull + random.NextInt(0, 101);
            if (!(score > 50))
                return;
            float roundedScore = (float)score;
            TacticalShipSystem system =
                roundedScore <= 65 ? TacticalShipSystem.Shields
                : roundedScore <= 80 ? TacticalShipSystem.Weapons
                : roundedScore <= 90 ? TacticalShipSystem.TractorBeam
                : roundedScore <= 95 ? TacticalShipSystem.Engines
                : TacticalShipSystem.Hyperdrive;
            if (roundedScore > 100)
            {
                unit.Hull = 0;
                return;
            }
            SystemChangeRequested?.Invoke(unit, new TacticalSystemEvent(system, false));
        }

        /// <summary>
        /// Requests the battery disruptions applied by the original ion event reader.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <param name="excessDamage">The ion strength past the shields.</param>
        /// <param name="random">The battle's random-number stream.</param>
        private void RequestIonDisruption(
            CombatUnit unit,
            float excessDamage,
            IRandomNumberProvider random
        )
        {
            int arcs = 0;
            while (excessDamage > 0)
            {
                int component = random.NextInt(1, 11);
                // The original event reader starts two words early. It misses the generated
                // timers and reads the first two battery flags as aft and port.
                if (component <= 2)
                    random.NextInt(30, 51);
                else if (component <= 6)
                    arcs |= 1 << ((int)TacticalWeaponArc.Aft + ((component - 3) >> 1));
                excessDamage = (float)((double)excessDamage - 1);
            }
            SystemChangeRequested?.Invoke(
                unit,
                new TacticalSystemEvent(0, _ionMovementPauseSeconds, arcs)
            );
        }

        /// <summary>
        /// Checks whether any damage-control roll can select a damaged system.
        /// Hits on missing or fully disabled parts can outnumber the remaining repair steps.
        /// </summary>
        /// <param name="unit">The participant whose repair work is being checked.</param>
        /// <returns>Whether a repair can still change the participant's equipment.</returns>
        internal static bool CanRepairComponent(CombatUnit unit) =>
            unit.DamageEventCount > 0
            && unit.DamageControl >= 1
            && FindRepairTarget(unit, 1).HasValue;

        /// <summary>
        /// Selects a damaged component after a successful damage-control roll.
        /// </summary>
        /// <param name="unit">The battle unit undergoing repairs.</param>
        /// <param name="random">The battle's random-number stream.</param>
        private void RequestComponentRepair(CombatUnit unit, IRandomNumberProvider random)
        {
            if (
                unit.DamageControl == 0
                || float.IsNaN(unit.DamageControl)
                || random.NextInt(1, 101) > unit.DamageControl
            )
                return;
            uint roll =
                unit.DamageEventCount > 1
                    ? (uint)random.NextInt(1, (int)unit.DamageEventCount + 1)
                    : 1;
            if (FindRepairTarget(unit, roll) is TacticalShipSystem system)
                SystemChangeRequested?.Invoke(unit, new TacticalSystemEvent(system, true));
        }

        /// <summary>
        /// Maps a one-based repair roll to a remaining damage step in system order.
        /// </summary>
        /// <param name="unit">The participant undergoing repairs.</param>
        /// <param name="roll">The damage step selected for repair.</param>
        /// <returns>The affected system, or null when the roll exceeds the damage left.</returns>
        private static TacticalShipSystem? FindRepairTarget(CombatUnit unit, uint roll)
        {
            foreach (TacticalShipSystem system in _repairOrder)
            {
                uint damage = GetDamage(unit, system);
                if (roll <= damage)
                    return system;
                roll -= damage;
            }
            return null;
        }
    }

    /// <summary>
    /// Identifies the surface reached by an applied tactical weapon impact.
    /// </summary>
    public enum TacticalCombatImpactKind
    {
        None,
        Shield,
        Hull,
        Destroyed,
    }

    /// <summary>
    /// Identifies a persistent component change or temporary ion disruption.
    /// </summary>
    public enum TacticalSystemEventKind
    {
        Damage,
        Repair,
        Disruption,
    }

    /// <summary>
    /// Describes a system event awaiting application by the battle's command queue.
    /// </summary>
    public readonly struct TacticalSystemEvent
    {
        public TacticalShipSystem System { get; }
        public TacticalSystemEventKind Kind { get; }
        public bool IsRepair => Kind == TacticalSystemEventKind.Repair;

        /// <summary>
        /// Gets the attack timer increment for disruption, or null for a component change.
        /// </summary>
        public float? AttackDelay { get; }

        /// <summary>
        /// Gets the movement timer increment for disruption, or null for a component change.
        /// </summary>
        public float? MovementDelay { get; }
        public int DischargedArcMask { get; }

        /// <summary>
        /// Creates a persistent component damage or repair event.
        /// </summary>
        /// <param name="system">The affected ship system.</param>
        /// <param name="isRepair">Whether the event repairs one damage level.</param>
        public TacticalSystemEvent(TacticalShipSystem system, bool isRepair)
        {
            System = system;
            Kind = isRepair ? TacticalSystemEventKind.Repair : TacticalSystemEventKind.Damage;
            AttackDelay = null;
            MovementDelay = null;
            DischargedArcMask = 0;
        }

        /// <summary>
        /// Creates a disruption event with explicit timer increments and discharged batteries.
        /// </summary>
        /// <param name="attackDelay">The additional attack delay in seconds.</param>
        /// <param name="movementDelay">The additional movement delay in seconds.</param>
        /// <param name="dischargedArcMask">The batteries whose charge must be cleared.</param>
        public TacticalSystemEvent(float attackDelay, float movementDelay, int dischargedArcMask)
        {
            System = TacticalShipSystem.Weapons;
            Kind = TacticalSystemEventKind.Disruption;
            AttackDelay = attackDelay;
            MovementDelay = movementDelay;
            DischargedArcMask = dischargedArcMask;
        }
    }
}
