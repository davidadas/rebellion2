using System;
using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// Represents a weapon mount installed on a ship.
    /// </summary>
    [PersistableObject]
    public sealed class Hardpoint : ShipComponent, IHardpointEntry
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

        /// <summary>
        /// The mount's authored coverage. An omitted arc uses the standard coverage for the weapon.
        /// </summary>
        [PersistableCollectionItem(Name = "Arc")]
        public List<FiringArcSector> FiringArcs { get; set; }

        /// <summary>
        /// The optional base pivot that turns the turret around its local up axis.
        /// </summary>
        public TurretPivot YawPivot { get; set; }

        /// <summary>
        /// The optional barrel pivot. Positive angles elevate the barrels.
        /// </summary>
        public TurretPivot PitchPivot { get; set; }

        public TurretTargeting Targeting { get; set; }

        /// <summary>
        /// Ordered muzzle node paths relative to the mounted model.
        /// </summary>
        [PersistableCollectionItem(Name = "Muzzle")]
        public List<string> Muzzles { get; set; }

        [PersistableCollectionItem(Name = "Bank")]
        public List<WeaponData> Banks { get; set; }

        /// <summary>
        /// The first bank used by existing combat callers.
        /// </summary>
        internal WeaponData Weapon
        {
            get => Banks is { Count: > 0 } ? Banks[0] : null;
            set
            {
                if (Banks is not { Count: > 0 })
                    Banks = value == null ? null : new List<WeaponData> { value };
                else if (value == null)
                    Banks.RemoveAt(0);
                else
                    Banks[0] = value;
            }
        }

        /// <summary>
        /// The group assigned by the ship's authored hardpoint layout. Null denotes a standalone mount.
        /// </summary>
        internal string GroupID { get; set; }

        internal bool UsesTimedFire =>
            Weapon?.RandomCooldownSeconds is { Min: not null } or { Max: not null }
            && Weapon?.WeaponType
                is HardpointWeaponType.LaserCannon
                    or HardpointWeaponType.Turbolaser
                    or HardpointWeaponType.IonCannon
                    or HardpointWeaponType.MissileLauncher
                    or HardpointWeaponType.TorpedoLauncher;

        /// <summary>
        /// The ship-relative battery selected by the mount's facing.
        /// </summary>
        internal TacticalWeaponArc BatteryArc { get; private set; }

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

        /// <summary>
        /// Checks whether an explicit sector matches the mount default.
        /// </summary>
        /// <param name="sector">The authored sector.</param>
        /// <returns>Whether the sector uses standard coverage.</returns>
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

        /// <summary>
        /// Gets the default azimuth for the mount or its battery.
        /// </summary>
        /// <returns>The mount-relative start and sweep in degrees.</returns>
        private (float Start, float Sweep) GetStandardFiringAngles()
        {
            bool timed = UsesTimedFire;
            float center = timed ? 0 : (int)BatteryArc * 90 - FacingDegrees;
            return (NormalizeDegrees(center - 45), 90);
        }

        /// <summary>
        /// Wraps a yaw angle into one clockwise turn.
        /// </summary>
        /// <param name="value">The angle in degrees.</param>
        /// <returns>The angle in the range from zero inclusive to 360 exclusive.</returns>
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
                FiringArcs = FiringArcs?.ConvertAll(sector => sector.CreateCopy()),
                YawPivot = YawPivot?.CreateCopy(),
                PitchPivot = PitchPivot?.CreateCopy(),
                Targeting = Targeting?.CreateCopy(),
                Muzzles = Muzzles == null ? null : new List<string>(Muzzles),
                Banks = Banks?.ConvertAll(bank => bank.CreateCopy()),
                GroupID = GroupID,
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
    /// The authored travel and speed of one turret pivot. Angles are relative to its rest pose.
    /// Each travel limit is optional.
    /// </summary>
    [PersistableObject]
    public sealed class TurretPivot
    {
        /// <summary>
        /// The path to the pivot node from the root of the model that contains the turret.
        /// </summary>
        public string ModelNodePath { get; set; }

        public float? MinDegrees { get; set; }
        public float? MaxDegrees { get; set; }
        public float SpeedDegreesPerSecond { get; set; }

        /// <summary>
        /// Copies the turret pivot settings.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal TurretPivot CreateCopy() => (TurretPivot)MemberwiseClone();
    }

    /// <summary>
    /// Per-turret target coverage and idle timing.
    /// </summary>
    [PersistableObject]
    public sealed class TurretTargeting
    {
        [PersistableAttribute]
        public float? BaseFovDegrees { get; set; }

        [PersistableAttribute]
        public float? BarrelFovDegrees { get; set; }

        [PersistableAttribute]
        public float? MaximumBarrelElevationDegrees { get; set; }

        [PersistableAttribute]
        public float? IdleResetDelaySeconds { get; set; }

        /// <summary>
        /// Copies the turret targeting settings.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal TurretTargeting CreateCopy() => (TurretTargeting)MemberwiseClone();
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
    }

    public enum WeaponTargetClass
    {
        CapitalShip,
        Starfighter,
    }

    /// <summary>
    /// Defines the firing profile of one bank on a hardpoint.
    /// </summary>
    [PersistableObject]
    public sealed class WeaponData
    {
        /// <summary>
        /// The stable key for this bank within its hardpoint.
        /// </summary>
        [PersistableAttribute]
        public string BankID { get; set; }

        public HardpointWeaponType WeaponType { get; set; }

        /// <summary>
        /// The bank's engagement limit in combat distance units.
        /// </summary>
        public double Range { get; set; }

        [PersistableCollectionItem(Name = "Path")]
        public List<string> FiringSoundPaths { get; set; }

        /// <summary>
        /// The ordered muzzle sets fired by this bank. Each step names muzzles on the containing hardpoint.
        /// </summary>
        public List<WeaponFireStep> FiringSequence { get; set; }

        public float FireIntervalSeconds { get; set; }
        public int ShotsPerVolley { get; set; } = 1;

        public CooldownRange RandomCooldownSeconds { get; set; }

        /// <summary>
        /// The lower bound used by combat callers.
        /// </summary>
        internal double? MinCooldownSeconds
        {
            get => RandomCooldownSeconds?.Min;
            set
            {
                if (value == null && RandomCooldownSeconds == null)
                    return;

                RandomCooldownSeconds ??= new CooldownRange();
                RandomCooldownSeconds.Min = value;
            }
        }

        /// <summary>
        /// The upper bound used by combat callers.
        /// </summary>
        internal double? MaxCooldownSeconds
        {
            get => RandomCooldownSeconds?.Max;
            set
            {
                if (value == null && RandomCooldownSeconds == null)
                    return;

                RandomCooldownSeconds ??= new CooldownRange();
                RandomCooldownSeconds.Max = value;
            }
        }

        public double? Accuracy { get; set; }
        public Dictionary<WeaponTargetClass, double> AccuracyByTarget { get; set; }
        public ProjectileData Projectile { get; set; } = new();
        internal int VolleyShots => Math.Max(1, ShotsPerVolley);
        internal double VolleyDamage => (Projectile?.Damage ?? 0) * VolleyShots;

        /// <summary>
        /// Creates an independent copy of the authored weapon data.
        /// </summary>
        /// <returns>The copied weapon data.</returns>
        public WeaponData CreateCopy()
        {
            return new WeaponData
            {
                BankID = BankID,
                WeaponType = WeaponType,
                Range = Range,
                FiringSoundPaths = FiringSoundPaths == null ? null : new(FiringSoundPaths),
                FiringSequence = FiringSequence?.ConvertAll(step => step.CreateCopy()),
                FireIntervalSeconds = FireIntervalSeconds,
                ShotsPerVolley = ShotsPerVolley,
                RandomCooldownSeconds = RandomCooldownSeconds?.CreateCopy(),
                Accuracy = Accuracy,
                AccuracyByTarget = AccuracyByTarget == null ? null : new(AccuracyByTarget),
                Projectile = Projectile?.CreateCopy(),
            };
        }
    }

    /// <summary>
    /// A set of muzzle nodes that fire together in one step of a bank's sequence.
    /// </summary>
    [PersistableObject(Name = "Step")]
    public sealed class WeaponFireStep
    {
        [PersistableCollectionItem(Name = "Muzzle")]
        public List<string> Muzzles { get; set; } = new();

        /// <summary>
        /// Copies the ordered muzzle references.
        /// </summary>
        /// <returns>The independent firing step.</returns>
        internal WeaponFireStep CreateCopy() =>
            new() { Muzzles = Muzzles == null ? null : new List<string>(Muzzles) };
    }

    /// <summary>
    /// The authored bounds for a randomly selected recharge wait, in seconds.
    /// </summary>
    [PersistableObject]
    public sealed class CooldownRange
    {
        [PersistableAttribute]
        public double? Min { get; set; }

        [PersistableAttribute]
        public double? Max { get; set; }

        /// <summary>
        /// Copies the cooldown bounds.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal CooldownRange CreateCopy() => (CooldownRange)MemberwiseClone();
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
        public string DamageType { get; set; }
        public ProjectileDamageFactors DamageFactors { get; set; }
        public Dictionary<WeaponTargetClass, double> DamageMultiplierByTarget { get; set; }
        public float Speed { get; set; }
        public float? LifetimeSeconds { get; set; }
        public float Length { get; set; }
        public float Width { get; set; }
        public float EffectDurationSeconds { get; set; }
        public string ColorHex { get; set; }
        public string ModelPath { get; set; }
        public CombatEffect TrailEffect { get; set; }

        [PersistableCollectionItem(Name = "Path")]
        public List<string> ShieldImpactSoundPaths { get; set; }

        [PersistableCollectionItem(Name = "Path")]
        public List<string> HullImpactSoundPaths { get; set; }

        public CombatEffect ShieldImpactEffect { get; set; }
        public CombatEffect HullImpactEffect { get; set; }
        public ProjectileShockwave Shockwave { get; set; }

        /// <summary>
        /// Copies the settings with the weapon that fires this projectile.
        /// </summary>
        /// <returns>The independent projectile data.</returns>
        internal ProjectileData CreateCopy()
        {
            ProjectileData copy = (ProjectileData)MemberwiseClone();
            copy.DamageMultiplierByTarget =
                DamageMultiplierByTarget == null ? null : new(DamageMultiplierByTarget);
            copy.DamageFactors = DamageFactors?.CreateCopy();
            copy.Shockwave = Shockwave?.CreateCopy();
            copy.TrailEffect = TrailEffect?.CreateCopy();
            copy.ShieldImpactSoundPaths =
                ShieldImpactSoundPaths == null ? null : new(ShieldImpactSoundPaths);
            copy.HullImpactSoundPaths =
                HullImpactSoundPaths == null ? null : new(HullImpactSoundPaths);
            copy.ShieldImpactEffect = ShieldImpactEffect?.CreateCopy();
            copy.HullImpactEffect = HullImpactEffect?.CreateCopy();
            return copy;
        }
    }

    /// <summary>
    /// Describes an effect's assets and how they are drawn.
    /// </summary>
    [PersistableObject]
    public class CombatEffect
    {
        [PersistableCollectionItem(Name = "Path")]
        public List<string> FramePaths { get; set; }

        public string ModelPath { get; set; }
        public float? DurationSeconds { get; set; }
        public float Size { get; set; } = 1;
        public float OriginX { get; set; }
        public float OriginY { get; set; }
        public bool CapitalShipsOnly { get; set; }

        internal CombatEffect CreateCopy()
        {
            CombatEffect copy = (CombatEffect)MemberwiseClone();
            copy.FramePaths = FramePaths == null ? null : new(FramePaths);
            return copy;
        }
    }

    /// <summary>
    /// Projectile damage multipliers for each part of the target.
    /// </summary>
    [PersistableObject]
    public sealed class ProjectileDamageFactors
    {
        [PersistableAttribute]
        public double Hull { get; set; } = 1;

        [PersistableAttribute]
        public double Shield { get; set; } = 1;

        [PersistableAttribute]
        public double Subsystem { get; set; } = 1;

        /// <summary>
        /// Copies the damage factors.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal ProjectileDamageFactors CreateCopy() => (ProjectileDamageFactors)MemberwiseClone();
    }

    /// <summary>
    /// The expanding damage area created by a projectile impact.
    /// </summary>
    [PersistableObject]
    public sealed class ProjectileShockwave
    {
        [PersistableAttribute]
        public float InnerRadius { get; set; }

        [PersistableAttribute]
        public float OuterRadius { get; set; }

        [PersistableAttribute]
        public float Speed { get; set; }

        [PersistableAttribute]
        public string DamageType { get; set; }

        /// <summary>
        /// Copies the shockwave settings.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal ProjectileShockwave CreateCopy() => (ProjectileShockwave)MemberwiseClone();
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

    [PersistableObject]
    internal interface IHardpointEntry { }

    /// <summary>
    /// Mounts authored together as a firing group.
    /// </summary>
    [PersistableObject]
    internal sealed class HardpointGroup : IHardpointEntry
    {
        /// <summary>
        /// The stable key for this hardpoint group within its ship.
        /// </summary>
        [PersistableAttribute]
        public string GroupID { get; set; }

        [PersistableInlineCollection]
        public List<Hardpoint> Hardpoints { get; set; } = new();
    }
}
