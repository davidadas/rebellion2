using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Tracks component health during auto-resolve and applies campaign repairs.
    /// </summary>
    internal sealed class SpaceCombatComponentDamage
    {
        private const int _maximumSystemDamageLevel = 4;
        private const int _driveSystem = (int)TacticalShipSystem.Hyperdrive;
        private readonly List<ShipComponent>[] _parts = new List<ShipComponent>[_driveSystem + 1];
        private readonly int[] _levels = new int[_driveSystem];
        private readonly ShipComponentCollection _detachedParts;
        private Dictionary<ShipComponent, double?> _changedHealth;

        /// <summary>
        /// Checks whether any installed drive remains operational.
        /// </summary>
        internal bool HasWorkingDrive
        {
            get
            {
                if (_parts[_driveSystem] is not { } drives)
                    return false;
                foreach (ShipComponent drive in drives)
                    if ((GetHealth(drive) ?? drive.Health) > 0)
                        return true;
                return false;
            }
        }

        /// <summary>
        /// Checks whether the detached encounter left any of its tracked parts damaged.
        /// </summary>
        internal bool HasDamage => _changedHealth is { Count: > 0 };

        /// <summary>
        /// The current version of the set of working weapons.
        /// </summary>
        internal int WeaponAvailability { get; private set; }

        /// <summary>
        /// Checks installed health in the detached encounter.
        /// </summary>
        /// <param name="part">The installed component.</param>
        /// <returns>Whether the part is operational.</returns>
        internal bool IsOperational(ShipComponent part) => (GetHealth(part) ?? part.Health) > 0;

        /// <summary>
        /// Binds the installed parts in order, with detached health for an automatic encounter.
        /// </summary>
        /// <param name="components">The unit's installed components.</param>
        /// <param name="detached">Whether local damage must leave the campaign unit untouched.</param>
        internal SpaceCombatComponentDamage(ShipComponentCollection components, bool detached)
        {
            if (detached)
            {
                components.AssignMissingComponentIDs();
                _detachedParts = components;
            }

            foreach (ShipComponent part in components.EnumerateComponents())
            {
                if (GetSystem(part) is not int system || part.Health <= 0)
                    continue;

                (_parts[system] ??= new()).Add(part);
            }

            for (int system = 0; system < _levels.Length; system++)
                _levels[system] = GetLevel(_parts[system]);
        }

        /// <summary>
        /// Returns the original combat damage level projected from the installed parts.
        /// </summary>
        /// <param name="system">The system whose effectiveness is being evaluated.</param>
        /// <returns>The number of quarter-strength reductions.</returns>
        internal int GetLevel(TacticalShipSystem system) => _levels[(int)system];

        /// <summary>
        /// Reads installed shield capacity and recharge, applying generator damage to recharge only.
        /// </summary>
        /// <param name="components">The ship's installed equipment.</param>
        /// <returns>The current recharge rating, undamaged rating and installed capacity.</returns>
        internal static (int Recharge, int NominalRecharge, int Capacity) GetShieldRatings(
            ShipComponentCollection components
        )
        {
            (int recharge, int capacity, int damageLevel) = ReadShieldState(components);
            int penalty = (int)((long)recharge * damageLevel / _maximumSystemDamageLevel);
            return (recharge - penalty, recharge, capacity);
        }

        /// <summary>
        /// Calculates shield capacity after component and hull damage are applied in that order.
        /// </summary>
        /// <param name="components">The ship's installed equipment.</param>
        /// <param name="currentHull">The ship's remaining hull strength.</param>
        /// <param name="maximumHull">The ship's undamaged hull strength.</param>
        /// <returns>The shield capacity available at the current condition.</returns>
        internal static int GetEffectiveShieldCapacity(
            ShipComponentCollection components,
            int currentHull,
            int maximumHull
        )
        {
            (int _, int capacity, int damageLevel) = ReadShieldState(components);
            if (maximumHull <= 0)
                return capacity;

            long effective =
                (long)capacity
                * (_maximumSystemDamageLevel - damageLevel)
                / _maximumSystemDamageLevel;
            effective = effective * Math.Min(maximumHull, Math.Max(0, currentHull)) / maximumHull;
            return (int)effective;
        }

        /// <summary>
        /// Calculates a system rating after its component damage and optional hull damage.
        /// </summary>
        /// <param name="components">The ship's installed equipment.</param>
        /// <param name="system">The component system supplying the rating.</param>
        /// <param name="nominalRating">The undamaged rating.</param>
        /// <param name="currentHull">The ship's remaining hull strength.</param>
        /// <param name="maximumHull">The ship's undamaged hull strength.</param>
        /// <param name="scaleByHull">Whether remaining hull further limits the rating.</param>
        /// <returns>The rating available at the current condition.</returns>
        internal static int GetEffectiveSystemRating(
            ShipComponentCollection components,
            TacticalShipSystem system,
            int nominalRating,
            int currentHull,
            int maximumHull,
            bool scaleByHull
        )
        {
            if (
                system
                is not TacticalShipSystem.Weapons
                    and not TacticalShipSystem.TractorBeam
                    and not TacticalShipSystem.Engines
            )
                throw new ArgumentOutOfRangeException(nameof(system));

            var damage = new SpaceCombatComponentDamage(components, detached: false);
            long effective =
                (long)Math.Max(0, nominalRating)
                * (_maximumSystemDamageLevel - damage.GetLevel(system))
                / _maximumSystemDamageLevel;
            if (scaleByHull && maximumHull > 0)
                effective =
                    effective * Math.Min(maximumHull, Math.Max(0, currentHull)) / maximumHull;
            return (int)effective;
        }

        /// <summary>
        /// Reads nominal shield ratings and their shared four-step damage level.
        /// </summary>
        /// <param name="components">The ship's installed equipment.</param>
        /// <returns>The nominal recharge, nominal capacity, and current damage level.</returns>
        private static (int Recharge, int Capacity, int DamageLevel) ReadShieldState(
            ShipComponentCollection components
        )
        {
            int capacity = 0;
            int recharge = 0;
            double loss = 0;
            int count = 0;
            foreach (ShipComponent part in components.Items)
            {
                if (part is not ShieldGenerator generator)
                    continue;

                capacity += generator.Capacity.GetValueOrDefault();
                recharge += generator.RechargeRate.GetValueOrDefault();
                if (generator.Health <= 0)
                    continue;

                loss += 1 - (generator.CurrentHealth ?? generator.Health) / generator.Health;
                count++;
            }

            return (recharge, capacity, GetLevel(loss, count));
        }

        /// <summary>
        /// Applies one damage step to a shield, weapon, or engine system.
        /// </summary>
        /// <param name="system">The system selected by combat.</param>
        /// <param name="multiplier">The projectile's strength against ship systems.</param>
        internal void ApplySystemHit(TacticalShipSystem system, double multiplier = 1)
        {
            if (multiplier <= 0)
                return;

            int index = (int)system;
            List<ShipComponent> parts = _parts[index];
            if (parts == null)
            {
                // The resolver still uses these levels for target ordering within this encounter.
                // With no installed part, there is no component health to carry back.
                int levels = (int)Math.Round(Math.Min(multiplier, _maximumSystemDamageLevel));
                _levels[index] = Math.Min(_levels[index] + levels, _maximumSystemDamageLevel);
                return;
            }

            ChangeHealth(parts, -multiplier / _maximumSystemDamageLevel);
            _levels[index] = GetLevel(parts);
        }

        /// <summary>
        /// Applies delivered damage to a hyperdrive or shares it among working tractor beams.
        /// </summary>
        /// <param name="system">The system selected by combat.</param>
        /// <param name="damage">The damage budget for this component hit.</param>
        internal void ApplyComponentHit(TacticalShipSystem system, double damage)
        {
            if (damage <= 0)
                return;

            int index = (int)system;
            List<ShipComponent> parts = _parts[index];
            if (index == _driveSystem)
            {
                if (parts != null)
                    foreach (ShipComponent drive in parts)
                        if ((GetHealth(drive) ?? drive.Health) > 0)
                        {
                            ChangeHealth(drive, -damage);
                            break;
                        }
                return;
            }

            if (parts == null)
            {
                ApplySystemHit(system);
                return;
            }

            int workingCount = 0;
            foreach (ShipComponent part in parts)
                if ((GetHealth(part) ?? part.Health) > 0)
                    workingCount++;

            if (workingCount == 0)
                return;

            double damagePerPart = damage / workingCount;
            foreach (ShipComponent part in parts)
                if ((GetHealth(part) ?? part.Health) > 0)
                    ChangeHealth(part, -damagePerPart);

            _levels[index] = GetLevel(parts);
        }

        /// <summary>
        /// Disables the first working drive in installed order.
        /// </summary>
        internal void DisableNextDrive()
        {
            if (_parts[_driveSystem] is not { } drives)
                return;
            foreach (ShipComponent drive in drives)
                if ((GetHealth(drive) ?? drive.Health) > 0)
                {
                    ChangeHealth(drive, -drive.Health);
                    return;
                }
        }

        /// <summary>
        /// Returns the new conditions of the parts damaged during the encounter.
        /// </summary>
        /// <returns>The changed component health, or null when every part retained its condition.</returns>
        internal ComponentDamageResult[] CaptureChanges()
        {
            if (!HasDamage)
                return null;

            ComponentDamageResult[] changes = new ComponentDamageResult[_changedHealth.Count];
            int index = 0;
            foreach (ShipComponent part in _detachedParts.EnumerateComponents())
            {
                if (!_changedHealth.TryGetValue(part, out double? health))
                    continue;
                changes[index++] = new()
                {
                    ComponentID = part.ComponentID,
                    CurrentHealth = health ?? part.Health,
                };
            }
            return changes;
        }

        /// <summary>
        /// Runs the campaign repair roll against installed health.
        /// </summary>
        /// <param name="components">The ship's installed components.</param>
        /// <param name="random">The campaign random stream.</param>
        /// <param name="damageControl">The chance to repair one level at this interval.</param>
        /// <param name="repairFraction">The fraction of full health restored to a part without a classic damage level.</param>
        internal static void Repair(
            ShipComponentCollection components,
            IRandomNumberProvider random,
            int damageControl,
            double repairFraction
        )
        {
            var damage = new SpaceCombatComponentDamage(components, detached: false);
            int total =
                damage._levels.Sum()
                + (damage._parts[_driveSystem]?.Count(part => !part.IsOperational) ?? 0);
            if (random.NextInt(1, 101) > damageControl)
                return;
            if (total > 0)
                damage.RepairLevel(random.NextInt(0, total));

            foreach (ShipComponent part in components.EnumerateComponents())
            {
                if (!part.NeedsRepair)
                    continue;
                int? system = GetSystem(part);
                if (
                    system == null
                    || (
                        system == _driveSystem
                            ? part.IsOperational
                            : damage._levels[system.Value] == 0
                    )
                )
                {
                    damage.ChangeHealth(part, part.Health * repairFraction);
                    break;
                }
            }
        }

        /// <summary>
        /// Repairs the selected system level in the same order as the combat damage categories.
        /// </summary>
        /// <param name="ordinal">The selected damage level in the ordered total.</param>
        private void RepairLevel(int ordinal)
        {
            for (int index = 0; index < _levels.Length; index++)
            {
                if (ordinal < _levels[index])
                {
                    ChangeHealth(_parts[index], 1d / _maximumSystemDamageLevel);
                    return;
                }
                ordinal -= _levels[index];
            }

            foreach (ShipComponent drive in _parts[_driveSystem])
                if (!drive.IsOperational && ordinal-- == 0)
                {
                    drive.CurrentHealth = null;
                    return;
                }
        }

        /// <summary>
        /// Reads system damage using the current encounter's component health.
        /// </summary>
        /// <param name="parts">The parts supplying that system.</param>
        /// <returns>The number of damage levels represented by their condition.</returns>
        private int GetLevel(List<ShipComponent> parts)
        {
            if (parts is not { Count: > 0 })
                return 0;
            double loss = 0;
            foreach (ShipComponent part in parts)
                loss += 1 - (GetHealth(part) ?? part.Health) / part.Health;
            return GetLevel(loss, parts.Count);
        }

        /// <summary>
        /// Converts the mean fraction of lost health into a system damage level.
        /// </summary>
        /// <param name="loss">The sum of the health fractions lost by contributing parts.</param>
        /// <param name="count">The number of contributing parts with positive maximum health.</param>
        /// <returns>The number of quarter-strength reductions.</returns>
        private static int GetLevel(double loss, int count)
        {
            if (count == 0)
                return 0;
            return Math.Clamp(
                (int)Math.Round(loss * _maximumSystemDamageLevel / count),
                0,
                _maximumSystemDamageLevel
            );
        }

        /// <summary>
        /// Adds or removes the same fraction of maximum health across parts of one system.
        /// </summary>
        /// <param name="parts">The parts supplying the system.</param>
        /// <param name="fraction">The change as a fraction of each part's full health.</param>
        private void ChangeHealth(List<ShipComponent> parts, double fraction)
        {
            foreach (ShipComponent part in parts)
                ChangeHealth(part, part.Health * fraction);
        }

        /// <summary>
        /// Applies and normalizes a change in installed health.
        /// </summary>
        /// <param name="part">The affected part.</param>
        /// <param name="change">The signed health change.</param>
        private void ChangeHealth(ShipComponent part, double change)
        {
            double previous = GetHealth(part) ?? part.Health;
            double health = Math.Clamp(previous + change, 0, part.Health);
            if (part is Hardpoint && (previous > 0) != (health > 0))
                WeaponAvailability++;
            SetHealth(part, health == part.Health ? null : health);
        }

        /// <summary>
        /// Reads the simulated condition of an installed part.
        /// </summary>
        /// <param name="part">The installed component.</param>
        /// <returns>The current condition, or null for full health.</returns>
        private double? GetHealth(ShipComponent part) =>
            _changedHealth != null && _changedHealth.TryGetValue(part, out double? health)
                ? health
                : part.CurrentHealth;

        /// <summary>
        /// Applies repairs directly and records only changed health during automatic battles.
        /// </summary>
        /// <param name="part">The installed component.</param>
        /// <param name="health">The current condition, or null for full health.</param>
        private void SetHealth(ShipComponent part, double? health)
        {
            if (_detachedParts == null)
                part.CurrentHealth = health;
            else if (part.CurrentHealth == health)
                _changedHealth?.Remove(part);
            else
                (_changedHealth ??= new())[part] = health;
        }

        /// <summary>
        /// Maps installed components to the categories targeted by combat damage rolls.
        /// </summary>
        /// <param name="part">The installed component.</param>
        /// <returns>The category, when the part participates in those rolls.</returns>
        private static int? GetSystem(ShipComponent part) =>
            part switch
            {
                ShieldGenerator => (int)TacticalShipSystem.Shields,
                Hardpoint => (int)TacticalShipSystem.Weapons,
                TractorBeam => (int)TacticalShipSystem.TractorBeam,
                SublightEngine => (int)TacticalShipSystem.Engines,
                Hyperdrive { Rating: > 0 } => _driveSystem,
                _ => null,
            };
    }
}
