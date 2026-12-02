using System;
using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// Represents a weapon mount installed on a ship.
    /// </summary>
    [PersistableObject]
    public sealed class Hardpoint : ShipComponent
    {
        private float _facingDegrees;

        /// <summary>
        /// The mount's yaw in degrees clockwise from the ship's forward direction.
        /// </summary>
        public float FacingDegrees
        {
            get => _facingDegrees;
            set
            {
                _facingDegrees = NormalizeDegrees(value);
                BatteryArc = _facingDegrees switch
                {
                    > 45 and <= 135 => TacticalWeaponArc.Starboard,
                    > 135 and < 225 => TacticalWeaponArc.Aft,
                    >= 225 and < 315 => TacticalWeaponArc.Port,
                    _ => TacticalWeaponArc.Forward,
                };
            }
        }

        public float FiringArcDegrees { get; set; }

        /// <summary>
        /// The mount's authored coverage. An omitted arc uses the standard coverage for the weapon.
        /// </summary>
        [PersistableCollectionItem(Name = "Arc")]
        public List<FiringArcSector> FiringArcs { get; set; }

        public WeaponData Weapon { get; set; }

        /// <summary>
        /// The ship-relative battery selected by the mount's facing.
        /// </summary>
        [PersistableIgnore]
        public TacticalWeaponArc BatteryArc { get; private set; }

        /// <summary>
        /// Whether this mount overrides its ordinary firing coverage.
        /// An explicitly saved standard sector uses the same battery and boundary rules as an omitted one.
        /// </summary>
        [PersistableIgnore]
        public bool HasCustomFiringArc =>
            FiringArcs is { Count: > 0 } sectors
            && (sectors.Count != 1 || !MatchesStandardFiringArc(sectors[0]));

        /// <summary>
        /// Creates the mount-relative sector for the standard firing coverage.
        /// Stock capital batteries cover a horizontal quarter turn with unrestricted elevation.
        /// </summary>
        /// <returns>The sector an editor can display or use as a starting point.</returns>
        public FiringArcSector CreateStandardFiringArc()
        {
            (float start, float sweep) = GetStandardFiringAngles();
            return new FiringArcSector { StartDegrees = start, SweepDegrees = sweep };
        }

        private bool MatchesStandardFiringArc(FiringArcSector sector)
        {
            if (
                sector
                is not {
                    Mode: FiringArcMode.Fire,
                    MinElevationDegrees: -90,
                    MaxElevationDegrees: 90,
                }
            )
                return false;

            (float start, float sweep) = GetStandardFiringAngles();
            return sector.SweepDegrees == sweep && NormalizeDegrees(sector.StartDegrees) == start;
        }

        private (float Start, float Sweep) GetStandardFiringAngles()
        {
            bool independent = Weapon?.FiresIndependently == true;
            float sweep =
                independent && FiringArcDegrees > 0 && float.IsFinite(FiringArcDegrees)
                    ? Math.Min(FiringArcDegrees, 360)
                    : 90;
            float center = independent ? 0 : (int)BatteryArc * 90 - FacingDegrees;
            return (NormalizeDegrees(center - sweep / 2), sweep);
        }

        private static float NormalizeDegrees(float value)
        {
            float angle = value % 360;
            return angle < 0 ? angle + 360 : angle;
        }

        /// <summary>
        /// Creates an independent copy of the hardpoint.
        /// </summary>
        /// <returns>The copied hardpoint.</returns>
        public override ShipComponent CreateCopy()
        {
            Hardpoint copy = new Hardpoint
            {
                FacingDegrees = FacingDegrees,
                FiringArcDegrees = FiringArcDegrees,
                FiringArcs = FiringArcs?.ConvertAll(sector => sector.CreateCopy()),
                Weapon = Weapon?.CreateCopy(),
            };
            CopyComponentStateTo(copy);
            return copy;
        }
    }

    /// <summary>
    /// A clockwise sector relative to the hardpoint's facing, with elevation above the ship plane.
    /// </summary>
    [PersistableObject]
    public sealed class FiringArcSector
    {
        public float StartDegrees { get; set; }
        public float SweepDegrees { get; set; } = 360;
        public float MinElevationDegrees { get; set; } = -90;
        public float MaxElevationDegrees { get; set; } = 90;
        public FiringArcMode Mode { get; set; }

        /// <summary>
        /// Copies the sector so arc edits cannot affect a detached ship.
        /// </summary>
        /// <returns>The independent sector.</returns>
        internal FiringArcSector CreateCopy() => (FiringArcSector)MemberwiseClone();
    }

    /// <summary>
    /// Describes what the mount can do within a sector.
    /// </summary>
    public enum FiringArcMode
    {
        Fire,
        TraverseOnly,
        Blocked,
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
        public bool? FireIndependently { get; set; }
        public double? MinCooldownSeconds { get; set; }
        public double? MaxCooldownSeconds { get; set; }
        public double? Accuracy { get; set; }
        public Dictionary<WeaponTargetClass, double> AccuracyByTarget { get; set; }
        public ProjectileData Projectile { get; set; } = new();
        internal int VolleyShots => Math.Max(1, ShotsPerVolley);
        internal double VolleyDamage => (Projectile?.Damage ?? 0) * VolleyShots;

        /// <summary>
        /// Whether the mounted weapon fires on its own timer.
        /// </summary>
        [PersistableIgnore]
        public bool FiresIndependently =>
            WeaponType switch
            {
                HardpointWeaponType.MissileLauncher or HardpointWeaponType.TorpedoLauncher => true,
                HardpointWeaponType.LaserCannon
                or HardpointWeaponType.Turbolaser
                or HardpointWeaponType.IonCannon => FireIndependently == true,
                _ => false,
            };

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
                FireIndependently = FireIndependently,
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
