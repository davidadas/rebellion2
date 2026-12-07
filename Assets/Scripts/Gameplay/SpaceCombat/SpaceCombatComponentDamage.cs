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
    /// Applies the original quarter-strength system hits and repair rolls to installed components.
    /// </summary>
    internal sealed class SpaceCombatComponentDamage
    {
        private const int _maximumLevel = 4;
        private const int _driveSystem = (int)TacticalShipSystem.Hyperdrive;
        private readonly List<ShipComponent>[] _parts = new List<ShipComponent>[_driveSystem + 1];
        private readonly int[] _levels = new int[_driveSystem];
        private readonly List<(ShipComponent Installed, ShipComponent State)> _captured;

        /// <summary>
        /// Checks whether any installed drive remains operational.
        /// </summary>
        internal bool HasWorkingDrive =>
            _parts[_driveSystem]?.Exists(part => part.IsOperational) == true;

        /// <summary>
        /// Checks whether the detached encounter left any of its tracked parts damaged.
        /// </summary>
        internal bool HasDamage => _captured.Exists(part => part.State.NeedsRepair);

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
                _captured = new();
            }

            // A component already disabled when battle starts is excluded from the initial ratings.
            // Measure additional damage against the working parts represented in those ratings.
            bool[] operational = new bool[_driveSystem];
            if (detached)
                foreach (ShipComponent part in components.EnumerateComponents())
                    if (
                        GetSystem(part) is int system
                        && system < _driveSystem
                        && part.IsOperational
                    )
                        operational[system] = true;

            foreach (ShipComponent part in components.EnumerateComponents())
            {
                if (GetSystem(part) is not int system || part.Health <= 0)
                    continue;

                if (system < _driveSystem && operational[system] && !part.IsOperational)
                    continue;

                ShipComponent state = part;
                if (detached)
                {
                    state = part.CopyForDamage();
                    _captured.Add((part, state));
                }
                (_parts[system] ??= new()).Add(state);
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
        /// Applies one hit without changing the original damage roll or category.
        /// </summary>
        /// <param name="system">The system selected by combat.</param>
        internal void ApplyHit(TacticalShipSystem system)
        {
            int index = (int)system;
            List<ShipComponent> parts = _parts[index];
            if (index == _driveSystem)
            {
                if (parts?.Find(part => part.IsOperational) is { } drive)
                    drive.CurrentHealth = 0;
                return;
            }

            if (parts == null)
            {
                // The resolver still uses these levels for target ordering within this encounter.
                // With no installed part, there is no component health to carry back.
                _levels[index] = Math.Min(_levels[index] + 1, _maximumLevel);
                return;
            }

            ChangeHealth(parts, -1d / _maximumLevel);
            _levels[index] = GetLevel(parts);
        }

        /// <summary>
        /// Returns the new conditions of the parts damaged during the encounter.
        /// </summary>
        /// <returns>The changed component health, or null when every part retained its condition.</returns>
        internal ComponentDamageResult[] CaptureChanges()
        {
            List<ComponentDamageResult> changes = null;
            foreach ((ShipComponent installed, ShipComponent state) in _captured)
            {
                if (state.CurrentHealth == installed.CurrentHealth)
                    continue;
                (changes ??= new()).Add(
                    new()
                    {
                        ComponentID = installed.ComponentID,
                        CurrentHealth = state.CurrentHealth ?? state.Health,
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
        /// <param name="repairAmount">The repair applied to parts without a classic damage level.</param>
        internal static void Repair(
            ShipComponentCollection components,
            IRandomNumberProvider random,
            int damageControl,
            double repairAmount
        )
        {
            var damage = new SpaceCombatComponentDamage(components, detached: false);
            int total =
                damage._levels.Sum()
                + (damage._parts[_driveSystem]?.Count(part => !part.IsOperational) ?? 0);
            if (total > 0 && random.NextInt(1, 101) <= damageControl)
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
                    ChangeHealth(part, repairAmount);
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
                    ChangeHealth(_parts[index], 1d / _maximumLevel);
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
        /// Projects a collection's lost health onto the original four damage levels.
        /// </summary>
        /// <param name="parts">The parts supplying that system.</param>
        /// <returns>The number of damage levels represented by their condition.</returns>
        private static int GetLevel(List<ShipComponent> parts)
        {
            if (parts is not { Count: > 0 })
                return 0;
            double loss = 0;
            foreach (ShipComponent part in parts)
                loss += 1 - (part.CurrentHealth ?? part.Health) / part.Health;
            return Math.Clamp(
                (int)Math.Round(loss * _maximumLevel / parts.Count),
                0,
                _maximumLevel
            );
        }

        /// <summary>
        /// Adds or removes the same fraction of maximum health across parts of one system.
        /// </summary>
        /// <param name="parts">The parts supplying the system.</param>
        /// <param name="fraction">The change as a fraction of each part's full health.</param>
        private static void ChangeHealth(List<ShipComponent> parts, double fraction)
        {
            foreach (ShipComponent part in parts)
                ChangeHealth(part, part.Health * fraction);
        }

        /// <summary>
        /// Applies and normalizes a change in installed health.
        /// </summary>
        /// <param name="part">The affected part.</param>
        /// <param name="change">The signed health change.</param>
        private static void ChangeHealth(ShipComponent part, double change)
        {
            double health = Math.Clamp(
                (part.CurrentHealth ?? part.Health) + change,
                0,
                part.Health
            );
            part.CurrentHealth = health == part.Health ? null : health;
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
