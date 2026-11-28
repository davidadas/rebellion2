using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// Groups weapon mounts that operate together.
    /// </summary>
    [PersistableObject]
    public sealed class HardpointGroup
    {
        [PersistableMember(Name = "Hardpoints")]
        private List<Hardpoint> _hardpoints = new List<Hardpoint>();

        public TacticalWeaponArc Arc { get; set; }

        /// <summary>
        /// Returns the weapon mounts in this group.
        /// </summary>
        /// <returns>The group's hardpoints.</returns>
        public List<Hardpoint> GetHardpoints()
        {
            return _hardpoints;
        }

        /// <summary>
        /// Totals the damage ratings of mounts in this battery that use one weapon type.
        /// </summary>
        /// <param name="weaponType">The authored weapon type that identifies the matching mounts.</param>
        /// <param name="batteryOnly">Whether to exclude independently fired weapons.</param>
        /// <returns>The combined authored damage rating.</returns>
        internal double GetStrength(HardpointWeaponType weaponType, bool batteryOnly = false)
        {
            double strength = 0;
            foreach (Hardpoint hardpoint in _hardpoints)
                if (
                    hardpoint.Weapon is { } weapon
                    && weapon.WeaponType == weaponType
                    && (!batteryOnly || !weapon.FiresIndependently)
                )
                    strength += weapon.VolleyDamage;
            return strength;
        }

        /// <summary>
        /// Finds the maximum range among mounts with the given weapon type.
        /// </summary>
        /// <param name="weaponType">The authored weapon type that identifies the matching mounts.</param>
        /// <param name="batteryOnly">Whether to exclude independently fired weapons.</param>
        /// <returns>The maximum range, or zero when no mount matches.</returns>
        internal double GetRange(HardpointWeaponType weaponType, bool batteryOnly = false)
        {
            double? range = null;
            foreach (Hardpoint hardpoint in _hardpoints)
                if (
                    hardpoint.Weapon is { } weapon
                    && weapon.WeaponType == weaponType
                    && (!batteryOnly || !weapon.FiresIndependently)
                )
                    range = range.HasValue
                        ? System.Math.Max(range.Value, weapon.Range)
                        : weapon.Range;
            return range.GetValueOrDefault();
        }

        /// <summary>
        /// Creates an independent copy of the hardpoint group and its mounts.
        /// </summary>
        /// <returns>The copied hardpoint group.</returns>
        public HardpointGroup CreateCopy()
        {
            return new HardpointGroup
            {
                Arc = Arc,
                _hardpoints = _hardpoints?.ConvertAll(hardpoint =>
                    (Hardpoint)hardpoint?.CreateCopy()
                ),
            };
        }
    }

    /// <summary>
    /// Represents a weapon mount installed on a ship.
    /// </summary>
    [PersistableObject]
    public sealed class Hardpoint : ShipComponent
    {
        private WeaponData _weapon;
        private string _legacyFiringSound;
        public float FiringArcDegrees { get; set; }

        public WeaponData Weapon
        {
            get => _weapon;
            set
            {
                _weapon = value;
                if (_weapon != null)
                    _weapon.FiringSound ??= _legacyFiringSound;
                _legacyFiringSound = null;
            }
        }

        [PersistableMember(Name = "FiringSound")]
        [PersistableIgnore]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Reads older hardpoints.")]
        private string LegacyFiringSound
        {
            get => null;
            set
            {
                if (Weapon == null)
                    _legacyFiringSound = value;
                else
                    Weapon.FiringSound ??= value;
            }
        }

        /// <summary>
        /// Creates an independent copy of the hardpoint.
        /// </summary>
        /// <returns>The copied hardpoint.</returns>
        public override ShipComponent CreateCopy()
        {
            Hardpoint copy = new Hardpoint
            {
                FiringArcDegrees = FiringArcDegrees,
                Weapon = Weapon?.CreateCopy(),
            };
            CopyComponentStateTo(copy);
            return copy;
        }
    }

    /// <summary>
    /// Identifies the gameplay function of a hardpoint weapon.
    /// </summary>
    public enum HardpointWeaponType
    {
        None,
        LaserCannon,
        Turbolaser,
        IonCannon,
        MissileLauncher,
        TorpedoLauncher,
        TractorBeam,
    }

    public enum WeaponTargetClass
    {
        CapitalShip,
        Starfighter,
    }

    /// <summary>
    /// Defines the authored combat characteristics of a weapon.
    /// </summary>
    [PersistableObject]
    public sealed class WeaponData
    {
        public HardpointWeaponType WeaponType { get; set; }
        public double Range { get; set; }
        public string FiringSound { get; set; }
        public float FireIntervalSeconds { get; set; }
        public int ShotsPerVolley { get; set; } = 1;
        public double? MinCooldownSeconds { get; set; }
        public double? MaxCooldownSeconds { get; set; }
        public double? Accuracy { get; set; }
        public Dictionary<WeaponTargetClass, double> AccuracyByTarget { get; set; }
        public ProjectileData Projectile { get; set; } = new();
        internal int VolleyShots => Math.Max(1, ShotsPerVolley);
        internal double VolleyDamage => (Projectile?.Damage ?? 0) * VolleyShots;

        internal bool FiresIndependently =>
            WeaponType switch
            {
                HardpointWeaponType.MissileLauncher or HardpointWeaponType.TorpedoLauncher => true,
                HardpointWeaponType.LaserCannon
                or HardpointWeaponType.Turbolaser
                or HardpointWeaponType.IonCannon => MinCooldownSeconds.HasValue
                    || MaxCooldownSeconds.HasValue
                    || Accuracy.HasValue
                    || AccuracyByTarget?.Count > 0
                    || Projectile?.DamageMultiplierByTarget?.Count > 0,
                _ => false,
            };

        [PersistableMember(Name = "Damage")]
        [PersistableIgnore]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Reads older weapon damage.")]
        private double LegacyDamage
        {
            get => 0;
            set
            {
                Projectile ??= new();
                Projectile.Damage = value;
            }
        }

        /// <summary>
        /// Creates an independent copy of the authored weapon data.
        /// </summary>
        /// <returns>The copied weapon data.</returns>
        public WeaponData CreateCopy()
        {
            return new WeaponData
            {
                WeaponType = WeaponType,
                Range = Range,
                FiringSound = FiringSound,
                FireIntervalSeconds = FireIntervalSeconds,
                ShotsPerVolley = ShotsPerVolley,
                MinCooldownSeconds = MinCooldownSeconds,
                MaxCooldownSeconds = MaxCooldownSeconds,
                Accuracy = Accuracy,
                AccuracyByTarget = AccuracyByTarget == null ? null : new(AccuracyByTarget),
                Projectile = Projectile?.CreateCopy(),
            };
        }
    }

    /// <summary>
    /// Identifies the presentation of a weapon's discharge.
    /// </summary>
    public enum WeaponDeliveryMode
    {
        Projectile,
        Hitscan,
    }

    /// <summary>
    /// Defines a shot's damage, appearance, travel, and impact sound.
    /// </summary>
    [PersistableObject]
    public sealed class ProjectileData
    {
        public WeaponDeliveryMode? DeliveryMode { get; set; }
        public double Damage { get; set; }
        public Dictionary<WeaponTargetClass, double> DamageMultiplierByTarget { get; set; }
        public float Speed { get; set; }
        public float Length { get; set; }
        public float Width { get; set; }
        public float EffectDurationSeconds { get; set; }
        public string ColorHex { get; set; }
        public string ImpactSound { get; set; }

        /// <summary>
        /// Copies the settings with the weapon that fires this projectile.
        /// </summary>
        /// <returns>The independent projectile data.</returns>
        internal ProjectileData CreateCopy()
        {
            ProjectileData copy = (ProjectileData)MemberwiseClone();
            copy.DamageMultiplierByTarget =
                DamageMultiplierByTarget == null ? null : new(DamageMultiplierByTarget);
            return copy;
        }
    }

    /// <summary>
    /// Identifies a ship's directional weapon battery in clockwise order.
    /// </summary>
    public enum TacticalWeaponArc
    {
        Forward,
        Starboard,
        Aft,
        Port,
    }
}
