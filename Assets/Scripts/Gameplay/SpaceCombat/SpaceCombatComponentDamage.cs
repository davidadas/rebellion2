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
        private readonly bool _isStarfighter;
        private readonly Dictionary<string, double> _initialHealth;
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
        /// Checks whether any installed part remains damaged after the encounter.
        /// </summary>
        internal bool HasCampaignDamage =>
            _detachedParts
                .EnumerateComponents()
                .Any(part =>
                    part.GetDisableBehavior(_isStarfighter)
                        == ComponentDisableBehavior.UntilRepaired
                    && GetHealth(part) is double health
                    && health < part.Health
                );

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
        /// <param name="isStarfighter">Whether the equipment belongs to a fighter squadron.</param>
        /// <param name="battleHealth">Part health carried over from the tactical phase of this battle.</param>
        internal SpaceCombatComponentDamage(
            ShipComponentCollection components,
            bool detached,
            bool isStarfighter = false,
            ComponentDamageResult[] battleHealth = null
        )
        {
            _isStarfighter = isStarfighter;
            _initialHealth = battleHealth?.ToDictionary(
                part => part.ComponentID,
                part => part.CurrentHealth,
                StringComparer.Ordinal
            );
            if (detached)
            {
                components.AssignMissingComponentIDs();
                _detachedParts = components;
            }

            foreach (ShipComponent part in components.EnumerateComponents())
            {
                if (
                    GetSystem(part) is not int system
                    || part.Health <= 0
                    || (
                        !detached
                        && part.GetDisableBehavior(isStarfighter)
                            != ComponentDisableBehavior.UntilRepaired
                    )
                )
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
        /// Applies one of the original damage steps to a shield, weapon, or engine system.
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
                if (!_isStarfighter)
                {
                    int levels = (int)Math.Round(Math.Min(multiplier, _maximumSystemDamageLevel));
                    _levels[index] = Math.Min(_levels[index] + levels, _maximumSystemDamageLevel);
                }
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
                        if (drive.CanBeDisabled(_isStarfighter) && IsOperational(drive))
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
                if (part.CanBeDisabled(_isStarfighter) && IsOperational(part))
                    workingCount++;

            if (workingCount == 0)
                return;

            double damagePerPart = damage / workingCount;
            foreach (ShipComponent part in parts)
                if (part.CanBeDisabled(_isStarfighter) && IsOperational(part))
                    ChangeHealth(part, -damagePerPart);

            _levels[index] = GetLevel(parts);
        }

        /// <summary>
        /// Returns the changed conditions that are carried into the campaign.
        /// </summary>
        /// <returns>The changed component health, or null when every part retained its condition.</returns>
        internal ComponentDamageResult[] CaptureChanges()
        {
            if (_changedHealth is not { Count: > 0 })
                return null;

            List<ComponentDamageResult> changes = null;
            foreach (ShipComponent part in _detachedParts.EnumerateComponents())
            {
                if (
                    part.GetDisableBehavior(_isStarfighter)
                        != ComponentDisableBehavior.UntilRepaired
                    || !_changedHealth.TryGetValue(part, out double? health)
                )
                    continue;
                (changes ??= new()).Add(
                    new ComponentDamageResult
                    {
                        ComponentID = part.ComponentID,
                        CurrentHealth = health ?? part.Health,
                    }
                );
            }
            return changes?.ToArray();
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
                + (damage._parts[_driveSystem]?.Count(part => !damage.IsOperational(part)) ?? 0);
            if (random.NextInt(1, 101) > damageControl)
                return;
            if (total > 0)
                damage.RepairLevel(random.NextInt(0, total));

            foreach (ShipComponent part in components.EnumerateComponents())
            {
                if (
                    part.GetCampaignHealth(isStarfighter: false) is not double health
                    || health >= part.Health
                )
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
                if (!IsOperational(drive) && ordinal-- == 0)
                {
                    drive.CurrentHealth = null;
                    return;
                }
        }

        /// <summary>
        /// Projects a collection's lost health onto the original four damage levels.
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
            return Math.Clamp(
                (int)Math.Round(loss * _maximumSystemDamageLevel / parts.Count),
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
            if (!part.CanBeDisabled(_isStarfighter))
                return;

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
                : GetStartingHealth(part);

        /// <summary>
        /// Reads health at the start of this phase, including battle-only damage from the previous phase.
        /// </summary>
        /// <param name="part">The installed component.</param>
        /// <returns>The initial condition, or null for full health.</returns>
        private double? GetStartingHealth(ShipComponent part) =>
            part.GetDisableBehavior(_isStarfighter) == ComponentDisableBehavior.BattleOnly
            && part.ComponentID != null
            && _initialHealth != null
            && _initialHealth.TryGetValue(part.ComponentID, out double pendingHealth)
                ? pendingHealth
                : part.GetCampaignHealth(_isStarfighter);

        /// <summary>
        /// Applies repairs directly and records only changed health during automatic battles.
        /// </summary>
        /// <param name="part">The installed component.</param>
        /// <param name="health">The current condition, or null for full health.</param>
        private void SetHealth(ShipComponent part, double? health)
        {
            if (_detachedParts == null)
                part.CurrentHealth = health;
            else if (GetStartingHealth(part) == health)
                _changedHealth?.Remove(part);
            else
                (_changedHealth ??= new())[part] = health;
        }

        /// <summary>
        /// Maps installed components to the categories targeted by the original combat rolls.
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
