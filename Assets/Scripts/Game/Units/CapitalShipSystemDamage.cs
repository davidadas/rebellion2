using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Stores damaged capital-ship components that persist between battles.
    /// </summary>
    [PersistableObject]
    public sealed class CapitalShipSystemDamage
    {
        public int Shields { get; set; }
        public int Weapons { get; set; }
        public int TractorBeam { get; set; }
        public int Engines { get; set; }
        private IReadOnlyList<Hyperdrive> _drives;
        private Dictionary<string, int> _driveDamage;
        private int[] _unboundDriveDamage = Array.Empty<int>();
        private int _driveDamageLength;

        [PersistableObject]
        private sealed class DriveDamage
        {
            [PersistableAttribute]
            public string ComponentID { get; set; }

            [PersistableAttribute]
            public int Level { get; set; }
        }

        [PersistableMember(Name = "DriveDamage")]
        [PersistableCollectionItem(Name = "Drive")]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private List<DriveDamage> SavedDriveDamage
        {
            get
            {
                if (_driveDamage is not { Count: > 0 })
                    return null;
                List<DriveDamage> entries = new(_driveDamage.Count);
                foreach ((string id, int level) in _driveDamage)
                    entries.Add(new DriveDamage { ComponentID = id, Level = level });
                entries.Sort(
                    (first, second) => string.CompareOrdinal(first.ComponentID, second.ComponentID)
                );
                return entries;
            }
            set
            {
                _driveDamage = value == null ? null : new(StringComparer.Ordinal);
                if (value == null)
                    return;
                foreach (DriveDamage entry in value)
                    _driveDamage.Add(entry.ComponentID, entry.Level);
            }
        }

        /// <summary>
        /// Projects drive damage in battle registration order for the existing simulation and snapshot.
        /// </summary>
        internal int[] HyperdriveDamage
        {
            get
            {
                if (_driveDamageLength == 0)
                    return Array.Empty<int>();
                int[] damage = new int[_driveDamageLength];
                for (int index = 0; index < damage.Length; index++)
                    damage[index] = GetHyperdriveDamage(index);
                return damage;
            }
            set
            {
                _driveDamage?.Clear();
                _unboundDriveDamage = Array.Empty<int>();
                _driveDamageLength = value?.Length ?? 0;
                for (int index = 0; index < _driveDamageLength; index++)
                    SetHyperdriveDamage(index, value[index]);
            }
        }

        [PersistableIgnore]
        public int Total => Shields + Weapons + TractorBeam + Engines + TotalHyperdriveDamage;

        private int TotalHyperdriveDamage
        {
            get
            {
                int total = 0;
                if (_drives == null && _driveDamage != null)
                    foreach (int level in _driveDamage.Values)
                        total += level;
                for (int index = 0; index < _driveDamageLength; index++)
                    total += GetHyperdriveDamage(index);
                return total;
            }
        }

        /// <summary>
        /// Binds indexed combat damage to the installed drive IDs.
        /// </summary>
        /// <param name="drives">The drive components in the ship's equipment order.</param>
        internal void BindDrives(IReadOnlyList<Hyperdrive> drives)
        {
            if (ReferenceEquals(_drives, drives))
                return;
            _drives = drives;

            int unboundCount = Math.Min(_unboundDriveDamage.Length, drives.Count);
            for (int index = 0; index < unboundCount; index++)
            {
                int level = _unboundDriveDamage[index];
                if (level != 0)
                    (_driveDamage ??= new(StringComparer.Ordinal)).TryAdd(
                        drives[index].ComponentID,
                        level
                    );
                _unboundDriveDamage[index] = 0;
            }
            if (Array.TrueForAll(_unboundDriveDamage, level => level == 0))
                _unboundDriveDamage = Array.Empty<int>();

            for (int index = 0; index < drives.Count; index++)
                if (_driveDamage?.ContainsKey(drives[index].ComponentID) == true)
                    _driveDamageLength = Math.Max(_driveDamageLength, index + 1);
        }

        /// <summary>
        /// Determines whether every named damage entry belongs to an installed drive.
        /// </summary>
        /// <returns>Whether the record matches the bound loadout.</returns>
        internal bool HasValidDriveIDs()
        {
            if (_driveDamage is not { Count: > 0 })
                return true;
            if (_drives == null)
                return false;
            int matched = 0;
            foreach (Hyperdrive drive in _drives)
                if (_driveDamage.ContainsKey(drive.ComponentID))
                    matched++;
            return matched == _driveDamage.Count;
        }

        /// <summary>
        /// Retains the registered slot count when capturing a combat result.
        /// </summary>
        /// <param name="count">The number of slots in the captured equipment.</param>
        internal void IncludeDriveSlots(int count) =>
            _driveDamageLength = Math.Max(_driveDamageLength, count);

        /// <summary>
        /// Reads the recorded damage to one installed drive.
        /// </summary>
        /// <param name="index">The drive index.</param>
        /// <returns>The recorded damage, or zero if the drive is undamaged.</returns>
        internal int GetHyperdriveDamage(int index)
        {
            if (_drives != null && index < _drives.Count)
                return _driveDamage?.GetValueOrDefault(_drives[index].ComponentID) ?? 0;
            return index < _unboundDriveDamage.Length ? _unboundDriveDamage[index] : 0;
        }

        /// <summary>
        /// Updates one drive and preserves damage to the other drives.
        /// </summary>
        /// <param name="index">The drive index.</param>
        /// <param name="damage">The new damage level.</param>
        internal void SetHyperdriveDamage(int index, int damage)
        {
            if (damage != 0)
                IncludeDriveSlots(index + 1);
            if (_drives != null && index < _drives.Count)
            {
                string componentID = _drives[index].ComponentID;
                if (damage != 0)
                    (_driveDamage ??= new(StringComparer.Ordinal))[componentID] = damage;
                else
                    _driveDamage?.Remove(componentID);
                return;
            }

            if (index >= _unboundDriveDamage.Length)
            {
                if (damage == 0)
                    return;
                Array.Resize(ref _unboundDriveDamage, index + 1);
            }
            _unboundDriveDamage[index] = damage;
        }

        /// <summary>
        /// Reads damage using the system categories shared by both battle modes.
        /// </summary>
        /// <param name="system">The affected ship system.</param>
        /// <returns>The damage level for the selected system.</returns>
        internal int GetCombatDamage(TacticalShipSystem system) =>
            system switch
            {
                TacticalShipSystem.Shields => Shields,
                TacticalShipSystem.Weapons => Weapons,
                TacticalShipSystem.TractorBeam => TractorBeam,
                TacticalShipSystem.Engines => Engines,
                TacticalShipSystem.Hyperdrive => TotalHyperdriveDamage,
                _ => throw new ArgumentOutOfRangeException(nameof(system)),
            };

        /// <summary>
        /// Increments a system's damage up to its installed capacity.
        /// </summary>
        /// <param name="system">The affected ship system.</param>
        /// <param name="capacity">The maximum damage allowed for the installed system.</param>
        internal void AddCombatDamage(TacticalShipSystem system, int capacity) =>
            SetCombatDamage(system, Math.Min(GetCombatDamage(system) + 1, capacity));

        /// <summary>
        /// Stores the new damage level for a combat system.
        /// </summary>
        /// <param name="system">The affected ship system.</param>
        /// <param name="damage">The new damage level.</param>
        internal void SetCombatDamage(TacticalShipSystem system, int damage)
        {
            switch (system)
            {
                case TacticalShipSystem.Shields:
                    Shields = damage;
                    break;
                case TacticalShipSystem.Weapons:
                    Weapons = damage;
                    break;
                case TacticalShipSystem.TractorBeam:
                    TractorBeam = damage;
                    break;
                case TacticalShipSystem.Engines:
                    Engines = damage;
                    break;
                case TacticalShipSystem.Hyperdrive:
                    // The automatic resolver uses the total without mapping it to installed equipment.
                    HyperdriveDamage = damage == 0 ? Array.Empty<int>() : new[] { damage };
                    break;
            }
        }

        /// <summary>
        /// Copies the component levels without sharing mutable campaign state.
        /// </summary>
        /// <returns>An independent component-damage record.</returns>
        public CapitalShipSystemDamage CreateCopy()
        {
            return new CapitalShipSystemDamage
            {
                Shields = Shields,
                Weapons = Weapons,
                TractorBeam = TractorBeam,
                Engines = Engines,
                _drives = _drives,
                _driveDamage =
                    _driveDamage == null ? null : new(_driveDamage, StringComparer.Ordinal),
                _unboundDriveDamage = (int[])_unboundDriveDamage.Clone(),
                _driveDamageLength = _driveDamageLength,
            };
        }

        /// <summary>
        /// Repairs one component selected in proportion to its remaining damage levels.
        /// </summary>
        /// <param name="index">A zero-based selection below the total damage level.</param>
        internal void RepairComponent(int index)
        {
            if (index < 0 || index >= Total)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (index < Shields)
            {
                Shields--;
                return;
            }
            index -= Shields;
            if (index < Weapons)
            {
                Weapons--;
                return;
            }
            index -= Weapons;
            if (index < TractorBeam)
            {
                TractorBeam--;
                return;
            }
            index -= TractorBeam;
            if (index < Engines)
            {
                Engines--;
                return;
            }
            index -= Engines;
            for (int drive = 0; drive < _driveDamageLength; drive++)
            {
                int damage = GetHyperdriveDamage(drive);
                if (index < damage)
                {
                    SetHyperdriveDamage(drive, damage - 1);
                    return;
                }
                index -= damage;
            }
        }
    }
}
