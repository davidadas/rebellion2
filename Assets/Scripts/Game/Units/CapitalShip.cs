using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    public enum CapitalShipRole
    {
        PrimaryLine,
        SecondaryLine,
        Escort,
        Interdictor,
        Transport,
        Carrier,
        Flagship,
    }

    /// <summary>
    /// Represents a capital ship in the game.
    /// </summary>
    public class CapitalShip : ContainerNode, IManufacturable, IMovable, IEncyclopediaSource
    {
        public string EncyclopediaImagePath { get; set; }
        public List<EncyclopediaEntryStat> EncyclopediaStats { get; set; } =
            new List<EncyclopediaEntryStat>();
        public string EncyclopediaDescription { get; set; }

        // Preserve strategic evaluation order when two arcs have equal attack scores.
        internal static IReadOnlyList<TacticalWeaponArc> WeaponArcs { get; } =
            Array.AsReadOnly(
                new[]
                {
                    TacticalWeaponArc.Forward,
                    TacticalWeaponArc.Aft,
                    TacticalWeaponArc.Port,
                    TacticalWeaponArc.Starboard,
                }
            );

        [PersistableMember(Name = "HasAssignedName")]
        private bool _hasAssignedName;

        public string BattleResultImagePath { get; set; }
        public string BattleResultInTransitImagePath { get; set; }
        public string BattleResultDamagedImagePath { get; set; }
        public string BackgroundImagePath { get; set; }

        // Naming Info.
        public string ShipNamePoolID { get; set; }
        public bool HasAssignedName => _hasAssignedName;

        // Manufacture Info.
        public string ProducerOwnerID { get; set; }
        public string ProducerPlanetID { get; set; }
        public long ManufacturingQueueSequence { get; set; }
        public int ConstructionCost { get; set; }
        public int MaintenanceCost { get; set; }
        public int BaseBuildSpeed { get; set; }
        public List<string> ManufacturingFactionInstanceIDs { get; set; }
        public int ResearchOrder { get; set; }
        public int ResearchDifficulty { get; set; }
        public int UprisingDefense { get; set; }

        // Hull, Shield, and Repair Info.
        [PersistableMember(Name = nameof(MaxHullStrength))]
        private int _maxHullStrength;

        [PersistableMember(Name = nameof(CurrentHullStrength))]
        private int _currentHullStrength;

        [PersistableMember(Name = nameof(NextRepairTick))]
        private int _nextRepairTick;

        [PersistableMember(Name = nameof(RepairIntervalTicks))]
        private int _repairIntervalTicks;

        [PersistableMember(Name = nameof(DamageControl))]
        private int _damageControl;

        private int _maxShieldStrength;

        [PersistableMember(Name = nameof(MaxShieldStrength))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private int? LegacyMaxShieldStrength
        {
            get => ShieldGenerator == null ? _maxShieldStrength : null;
            set => _maxShieldStrength = value.GetValueOrDefault();
        }

        private int _shieldRechargeRate;

        [PersistableMember(Name = nameof(ShieldRechargeRate))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private int? LegacyShieldRechargeRate
        {
            get => ShieldGenerator == null ? _shieldRechargeRate : null;
            set => _shieldRechargeRate = value.GetValueOrDefault();
        }

        // Installed equipment.
        private List<ShipComponent> _components = new();
        private bool _hasAuthoredComponents;
        private bool _hasAuthoredHyperdrives;
        private int _legacyDriveComponents;

        [PersistableMember(Name = nameof(Hyperdrive))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private int? LegacyHyperdrive
        {
            get => null;
            set => ReadLegacyDriveRating(0, value);
        }

        [PersistableMember(Name = "BackupHyperdrive")]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private int? LegacyBackupHyperdrive
        {
            get => null;
            set => ReadLegacyDriveRating(1, value);
        }

        [PersistableMember(Name = "PrimaryDrive")]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private Hyperdrive LegacyPrimaryDrive
        {
            get => null;
            set => ReadLegacyDriveComponent(0, value);
        }

        [PersistableMember(Name = "BackupDrive")]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private Hyperdrive LegacyBackupDrive
        {
            get => null;
            set => ReadLegacyDriveComponent(1, value);
        }

        [PersistableMember(Name = nameof(HyperdriveCount))]
        private int? _hyperdriveCount;

        public CapitalShipSystemDamage SystemDamage { get; set; } = new CapitalShipSystemDamage();
        public CapitalShipGeometry PhysicalGeometry { get; set; }
        public Vector3? MaximumVelocity { get; set; }
        public ShipTurnTime TurnTimeSeconds { get; set; }
        public float? ReverseSpeed { get; set; }
        public float? ForwardAccelerationTimeSeconds { get; set; }
        public float? ForwardDecelerationTimeSeconds { get; set; }
        public float? SlideAccelerationTimeSeconds { get; set; }
        public float? SlideDecelerationTimeSeconds { get; set; }
        public float? SideSlipDampingSeconds { get; set; }
        public float? RotationDampingSeconds { get; set; }
        public float? BankingConstant { get; set; }

        [PersistableMember(Name = "Components")]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private ShipEquipment SavedComponents
        {
            get =>
                new()
                {
                    Items = _components,
                    Hardpoints =
                        _hardpoints.Count == 0 ? null : HardpointLayout.FromMounts(_hardpoints),
                };
            set
            {
                _components = value?.Items ?? new List<ShipComponent>();
                if (value?.Hardpoints is { } hardpoints)
                {
                    _hardpoints = hardpoints.ToMounts();
                    _hasNestedHardpoints = true;
                }
                _hasAuthoredComponents = true;
                _hasAuthoredHyperdrives = true;
            }
        }

        [PersistableCollectionItem(Name = "Path")]
        public List<FlightPath> FlightPaths { get; set; }

        [PersistableMember(Name = nameof(Hyperdrives))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private Hyperdrive[] LegacyHyperdrives
        {
            get => null;
            set
            {
                if (!_hasAuthoredComponents)
                    Hyperdrives = value;
            }
        }

        [PersistableMember(Name = nameof(Engine))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private Engine LegacyEngine
        {
            get => null;
            set => ReadLegacyComponent(value);
        }

        [PersistableMember(Name = nameof(ShieldGenerator))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private ShieldGenerator LegacyShieldGenerator
        {
            get => null;
            set => ReadLegacyComponent(value);
        }

        [PersistableMember(Name = nameof(StarfighterBay))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private StarfighterBay LegacyStarfighterBay
        {
            get => null;
            set => ReadLegacyComponent(value);
        }

        [PersistableMember(Name = nameof(GravityWellGenerator))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private GravityWellGenerator LegacyGravityWellGenerator
        {
            get => null;
            set => ReadLegacyComponent(value);
        }

        [PersistableIgnore]
        public Engine Engine
        {
            get => GetFirstComponent<Engine>();
            set => SetFirstComponent(value);
        }

        [PersistableIgnore]
        public ShieldGenerator ShieldGenerator
        {
            get => GetFirstComponent<ShieldGenerator>();
            set => SetFirstComponent(value);
        }

        [PersistableIgnore]
        public StarfighterBay StarfighterBay
        {
            get => GetFirstComponent<StarfighterBay>();
            set => SetFirstComponent(value);
        }

        [PersistableIgnore]
        public GravityWellGenerator GravityWellGenerator
        {
            get => GetFirstComponent<GravityWellGenerator>();
            set => SetFirstComponent(value);
        }

        [PersistableIgnore]
        public IReadOnlyList<Hyperdrive> Hyperdrives
        {
            get => _components.OfType<Hyperdrive>().ToArray();
            set
            {
                _components.RemoveAll(component => component is Hyperdrive);
                if (value != null)
                    foreach (Hyperdrive drive in value)
                        _components.Add(drive ?? new Hyperdrive());
                _hasAuthoredHyperdrives = true;
            }
        }

        internal bool HasAuthoredHyperdrives => _hasAuthoredHyperdrives || HyperdriveSlotCount > 1;

        internal int HyperdriveSlotCount
        {
            get
            {
                int count = 0;
                foreach (ShipComponent component in _components)
                    if (component is Hyperdrive)
                        count++;
                return count;
            }
        }

        private bool _hasNestedHardpoints;
        private List<Hardpoint> _hardpoints = new();

        [PersistableMember(Name = "Hardpoints")]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads older ship content and saves."
        )]
        private List<Hardpoint> LegacyHardpoints
        {
            get => null;
            set
            {
                if (!_hasNestedHardpoints)
                    _hardpoints = value ?? new List<Hardpoint>();
            }
        }

        private int _sublightSpeed;

        [PersistableMember(Name = nameof(SublightSpeed))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private int? LegacySublightSpeed
        {
            get => Engine == null ? _sublightSpeed : null;
            set => _sublightSpeed = value.GetValueOrDefault();
        }

        private int _maneuverability;

        [PersistableMember(Name = nameof(Maneuverability))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private int? LegacyManeuverability
        {
            get => Engine == null ? _maneuverability : null;
            set => _maneuverability = value.GetValueOrDefault();
        }

        // Capacity Info.
        private int _starfighterCapacity;

        [PersistableMember(Name = nameof(StarfighterCapacity))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private int? LegacyStarfighterCapacity
        {
            get => StarfighterBay == null ? _starfighterCapacity : null;
            set => _starfighterCapacity = value.GetValueOrDefault();
        }

        [PersistableMember(Name = nameof(RegimentCapacity))]
        private int _regimentCapacity;

        [PersistableMember(Name = nameof(Roles))]
        private List<CapitalShipRole> _roles = new List<CapitalShipRole>();

        // Unit Info.
        [PersistableMember(Name = "Officers")]
        private List<Officer> _officers = new List<Officer>();

        [PersistableMember(Name = "Regiments")]
        private List<Regiment> _regiments = new List<Regiment>();

        [PersistableMember(Name = "SpecialForces")]
        private List<SpecialForces> _specialForces = new List<SpecialForces>();

        [PersistableMember(Name = "Starfighters")]
        private List<Starfighter> _starfighters = new List<Starfighter>();

        [PersistableMember(Name = nameof(WeaponRecharge))]
        private int _weaponRecharge;

        [PersistableMember(Name = nameof(Bombardment))]
        private int _bombardment;

        // Manufacturing Info.
        public int ManufacturingProgress { get; set; } = 0;
        public ManufacturingStatus ManufacturingStatus { get; set; } = ManufacturingStatus.Building;

        public int RefinedMaterialProgress { get; set; }
        public int ProductionCapacity { get; set; }
        public int ProductionCapacityUsed { get; set; }
        public int KdyPool { get; set; }
        public int LnrPool { get; set; }

        // Movement Info.
        public MovementState Movement
        {
            get => _movement;
            set
            {
                if (ReferenceEquals(_movement, value))
                    return;
                _movement = value;
                OnAvailabilityChanged();
            }
        }

        private MovementState _movement;

        // Misc Info.
        [PersistableMember(Name = nameof(TractorBeamPower))]
        private int _tractorBeamPower;

        [PersistableMember(Name = nameof(TractorBeamnRange))]
        private int _tractorBeamRange;

        private bool _hasGravityWell;

        [PersistableMember(Name = nameof(HasGravityWell))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private bool? LegacyHasGravityWell
        {
            get => GravityWellGenerator == null ? _hasGravityWell : null;
            set => _hasGravityWell = value.GetValueOrDefault();
        }

        private int? _sectorSuppression;
        private PlanetSector _suppressionSector;

        /// <summary>
        /// Whether this ship can destroy planets.
        /// </summary>
        public bool CanDestroyPlanets { get; set; }

        /// <summary>
        /// Sector garrison divisor while operational and stationary; values zero or one have no effect.
        /// </summary>
        public int SectorSuppression
        {
            get => _sectorSuppression.GetValueOrDefault();
            set
            {
                _sectorSuppression = Math.Max(value, 0);
                UpdateSuppressionSector();
            }
        }

        [PersistableMember(Name = nameof(DetectionRating))]
        private int _detectionRating;

        [PersistableIgnore]
        public int MaxHullStrength
        {
            get => _maxHullStrength;
            set => _maxHullStrength = value;
        }

        [PersistableIgnore]
        public int CurrentHullStrength
        {
            get => _currentHullStrength;
            set => _currentHullStrength = value;
        }

        [PersistableIgnore]
        public int NextRepairTick
        {
            get => _nextRepairTick;
            set => _nextRepairTick = value;
        }

        [PersistableIgnore]
        public int RepairIntervalTicks
        {
            get => _repairIntervalTicks;
            set => _repairIntervalTicks = value;
        }

        [PersistableIgnore]
        public int DamageControl
        {
            get => _damageControl;
            set => _damageControl = value;
        }

        [PersistableIgnore]
        public int MaxShieldStrength
        {
            get => ShieldGenerator?.TotalCapacity ?? _maxShieldStrength;
            set
            {
                if (ShieldGenerator is { } generator)
                    generator.Capacity = value;
                _maxShieldStrength = value;
            }
        }

        [PersistableIgnore]
        public int ShieldRechargeRate
        {
            get => ShieldGenerator?.TotalRechargeRate ?? _shieldRechargeRate;
            set
            {
                if (ShieldGenerator is { } generator)
                    generator.RechargeRate = value;
                _shieldRechargeRate = value;
            }
        }

        [PersistableIgnore]
        public int Hyperdrive
        {
            get => GetHyperdriveRating(0);
            set
            {
                if (GetFirstComponent<Hyperdrive>() is { } drive)
                    drive.Rating = value;
                else if (value != 0)
                    SetHyperdrive(0, new Hyperdrive { Rating = value });
            }
        }

        /// <summary>
        /// Gets or sets the number of hyperdrive systems that can be disabled in combat.
        /// An omitted legacy count uses the installed drives.
        /// </summary>
        [PersistableIgnore]
        public int HyperdriveCount
        {
            get =>
                _hyperdriveCount
                ?? _components.Count(component => component is Hyperdrive { Rating: > 0 });
            set => _hyperdriveCount = value;
        }

        [PersistableIgnore]
        public int SublightSpeed
        {
            get => Engine?.SublightSpeed ?? _sublightSpeed;
            set
            {
                if (Engine is { } engine)
                    engine.SublightSpeed = value;
                _sublightSpeed = value;
            }
        }

        [PersistableIgnore]
        public int Maneuverability
        {
            get => Engine?.Maneuverability ?? _maneuverability;
            set
            {
                if (Engine is { } engine)
                    engine.Maneuverability = value;
                _maneuverability = value;
            }
        }

        [PersistableIgnore]
        public int StarfighterCapacity
        {
            get => StarfighterBay?.Capacity ?? _starfighterCapacity;
            set
            {
                if (StarfighterBay is { } bay)
                    bay.Capacity = value;
                _starfighterCapacity = value;
            }
        }

        [PersistableIgnore]
        public int RegimentCapacity
        {
            get => _regimentCapacity;
            set => _regimentCapacity = value;
        }

        [PersistableIgnore]
        public List<CapitalShipRole> Roles
        {
            get => _roles;
            set => _roles = value;
        }

        [PersistableIgnore]
        public int WeaponRecharge
        {
            get => _weaponRecharge;
            set => _weaponRecharge = value;
        }

        [PersistableIgnore]
        public int Bombardment
        {
            get => _bombardment;
            set => _bombardment = value;
        }

        [PersistableIgnore]
        public int TractorBeamPower
        {
            get => _tractorBeamPower;
            set => _tractorBeamPower = value;
        }

        [PersistableIgnore]
        public int TractorBeamnRange
        {
            get => _tractorBeamRange;
            set => _tractorBeamRange = value;
        }

        [PersistableIgnore]
        public bool HasGravityWell
        {
            get => GravityWellGenerator != null || _hasGravityWell;
            set
            {
                if (!value)
                    GravityWellGenerator = null;
                _hasGravityWell = value;
            }
        }

        [PersistableIgnore]
        public int DetectionRating
        {
            get => _detectionRating;
            set => _detectionRating = value;
        }

        // Owner Info.
        public string InitialParentInstanceID { get; set; }

        /// <summary>
        /// Gets installed non-weapon equipment in its authored order.
        /// </summary>
        /// <returns>The ship's installed components.</returns>
        public IReadOnlyList<ShipComponent> GetComponents() => _components;

        /// <summary>
        /// Finds the first installed component of the requested type.
        /// </summary>
        /// <typeparam name="T">The component type.</typeparam>
        /// <returns>The matching component, when installed.</returns>
        private T GetFirstComponent<T>()
            where T : ShipComponent
        {
            foreach (ShipComponent component in _components)
                if (component is T match)
                    return match;
            return null;
        }

        /// <summary>
        /// Sets the first installed component of this type.
        /// </summary>
        /// <typeparam name="T">The component type.</typeparam>
        /// <param name="replacement">The component to install, or null to remove this type.</param>
        private void SetFirstComponent<T>(T replacement)
            where T : ShipComponent
        {
            if (replacement == null)
            {
                _components.RemoveAll(component => component is T);
                return;
            }

            int index = _components.FindIndex(component => component is T);
            if (index >= 0)
                _components[index] = replacement;
            else
                _components.Add(replacement);
        }

        /// <summary>
        /// Reads fallback equipment when the ship has no authored component list.
        /// </summary>
        /// <typeparam name="T">The component type.</typeparam>
        /// <param name="component">The component read from a separate rating.</param>
        private void ReadLegacyComponent<T>(T component)
            where T : ShipComponent
        {
            if (!_hasAuthoredComponents && component != null)
                SetFirstComponent(component);
        }

        /// <summary>
        /// Adds the legacy catalog drive when older ship data omitted its rating.
        /// </summary>
        /// <param name="rating">The fallback rating from the legacy tactical catalog.</param>
        internal void ApplyLegacyDriveRating(int rating)
        {
            if (!HasAuthoredHyperdrives && rating != 0)
                SetHyperdrive(1, new Hyperdrive { Rating = rating });
        }

        /// <summary>
        /// Reads a drive rating in ship order.
        /// </summary>
        /// <param name="index">The drive index.</param>
        /// <returns>The rating, or zero when the slot is empty.</returns>
        internal int GetHyperdriveRating(int index)
        {
            foreach (ShipComponent component in _components)
                if (component is Hyperdrive drive && index-- == 0)
                    return drive.Rating;
            return 0;
        }

        /// <summary>
        /// Reads a rating from the legacy flat ship XML.
        /// </summary>
        /// <param name="index">The legacy drive index.</param>
        /// <param name="rating">The serialized rating, when supplied.</param>
        private void ReadLegacyDriveRating(int index, int? rating)
        {
            if (
                !_hasAuthoredHyperdrives
                && (_legacyDriveComponents & (1 << index)) == 0
                && rating.HasValue
            )
                SetHyperdrive(index, new Hyperdrive { Rating = rating.Value });
        }

        /// <summary>
        /// Reads a component from older ship XML with separate drive elements.
        /// </summary>
        /// <param name="index">The legacy drive index.</param>
        /// <param name="drive">The serialized drive.</param>
        private void ReadLegacyDriveComponent(int index, Hyperdrive drive)
        {
            if (_hasAuthoredHyperdrives || drive == null)
                return;
            _legacyDriveComponents |= 1 << index;
            SetHyperdrive(index, drive);
        }

        /// <summary>
        /// Stores a drive without changing the order of existing equipment.
        /// </summary>
        /// <param name="index">The drive index.</param>
        /// <param name="drive">The installed drive.</param>
        private void SetHyperdrive(int index, Hyperdrive drive)
        {
            int slot = 0;
            for (int componentIndex = 0; componentIndex < _components.Count; componentIndex++)
                if (_components[componentIndex] is Hyperdrive && slot++ == index)
                {
                    _components[componentIndex] = drive;
                    return;
                }

            for (; slot < index; slot++)
                _components.Add(new Hyperdrive());
            _components.Add(drive);
        }

        /// <summary>
        /// Installs any missing equipment from legacy flat ship ratings.
        /// </summary>
        internal void InstallLegacyEquipment()
        {
            Engine ??= new Engine
            {
                SublightSpeed = _sublightSpeed,
                Maneuverability = _maneuverability,
            };
            ShieldGenerator ??= new ShieldGenerator
            {
                Capacity = _maxShieldStrength,
                RechargeRate = _shieldRechargeRate,
            };
            StarfighterBay ??= new StarfighterBay { Capacity = _starfighterCapacity };
            if (_hasGravityWell)
                GravityWellGenerator ??= new GravityWellGenerator();
        }

        /// <summary>
        /// Reads the installed weapon strength in one derived firing arc.
        /// </summary>
        /// <param name="weapon">The installed weapon type.</param>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>The total strength of the matching mounts.</returns>
        public int GetWeaponStrength(HardpointWeaponType weapon, TacticalWeaponArc arc)
        {
            double strength = 0;
            foreach (Hardpoint mount in _hardpoints)
                if (mount.BatteryArc == arc && mount.Weapon?.WeaponType == weapon)
                    strength += mount.Weapon.VolleyDamage;
            return (int)strength;
        }

        /// <summary>
        /// Reads the longest range among mounts of the given type.
        /// </summary>
        /// <param name="weapon">The installed weapon type.</param>
        /// <returns>The maximum range in campaign units.</returns>
        internal int GetWeaponRange(HardpointWeaponType weapon)
        {
            int range = 0;
            foreach (Hardpoint mount in _hardpoints)
                if (mount.Weapon?.WeaponType == weapon)
                    range = Math.Max(range, (int)mount.Weapon.Range);
            return range;
        }

        /// <summary>
        /// Returns the ship's surviving installed hyperdrive rating.
        /// </summary>
        /// <returns>The rating of the first usable drive, or zero when all drives are unavailable.</returns>
        public int GetOperationalHyperdrive()
        {
            int index = 0;
            foreach (ShipComponent component in _components)
            {
                if (component is not Hyperdrive drive)
                    continue;
                if (drive.Rating > 0 && (SystemDamage?.GetHyperdriveDamage(index) ?? 0) == 0)
                    return drive.Rating;
                index++;
            }
            return 0;
        }

        /// <summary>
        /// Counts the drives that can still support automatic combat withdrawal.
        /// </summary>
        /// <param name="damage">The damage to check when evaluating detached battle state.</param>
        /// <returns>The number of functioning drives up to the legacy auto-resolve limit.</returns>
        internal int GetOperationalHyperdriveCount(CapitalShipSystemDamage damage = null)
        {
            damage ??= SystemDamage;
            int installed = 0;
            int working = 0;
            int index = 0;
            foreach (ShipComponent component in _components)
            {
                if (component is not Hyperdrive drive)
                    continue;
                if (drive.Rating > 0)
                {
                    installed++;
                    if ((damage?.GetHyperdriveDamage(index) ?? 0) == 0)
                        working++;
                }
                index++;
            }

            // Older auto-resolve data can specify systems without individual drive ratings.
            int legacyLimit = Math.Max(_hyperdriveCount ?? installed, 0);
            int unrated = Math.Max(legacyLimit - installed, 0);
            return Math.Min(legacyLimit, working + unrated);
        }

        /// <summary>
        /// Default constructor used for deserialization.
        /// </summary>
        public CapitalShip() { }

        /// <summary>
        /// Updates sector membership after this ship or an ancestor is reparented.
        /// </summary>
        protected override void OnHierarchyChanged()
        {
            UpdateSuppressionSector();
            base.OnHierarchyChanged();
        }

        /// <summary>
        /// Supplies content defaults only when a retained unit predates the suppression property.
        /// </summary>
        /// <param name="suppression">The divisor authored on the unit template.</param>
        internal void ApplySectorSuppressionDefault(int suppression)
        {
            if (!_sectorSuppression.HasValue)
                SectorSuppression = suppression;
        }

        /// <summary>
        /// Maintains suppression membership without scanning sector descendants.
        /// </summary>
        private void UpdateSuppressionSector()
        {
            PlanetSector sector = SectorSuppression > 1 ? GetParentOfType<PlanetSector>() : null;
            if (_suppressionSector == sector)
                return;
            _suppressionSector?.UnregisterSuppressionSource(this);
            _suppressionSector = sector;
            sector?.RegisterSuppressionSource(this);
        }

        /// <summary>
        /// Creates an empty capital-ship copy.
        /// </summary>
        /// <returns>The created node copy.</returns>
        protected override BaseSceneNode CreateNodeCopy() => new CapitalShip();

        /// <summary>
        /// Copies capital-ship state into an empty destination.
        /// </summary>
        /// <param name="destination">The destination.</param>
        protected override void CopyStateTo(BaseSceneNode destination)
        {
            base.CopyStateTo(destination);
            CapitalShip copy = (CapitalShip)destination;
            ((IEncyclopediaSource)this).CopyEncyclopediaStateTo(copy);
            copy.BattleResultImagePath = BattleResultImagePath;
            copy.BattleResultInTransitImagePath = BattleResultInTransitImagePath;
            copy.BattleResultDamagedImagePath = BattleResultDamagedImagePath;
            copy.BackgroundImagePath = BackgroundImagePath;
            copy.ShipNamePoolID = ShipNamePoolID;
            copy._hasAssignedName = _hasAssignedName;
            copy.ProducerOwnerID = ProducerOwnerID;
            copy.ProducerPlanetID = ProducerPlanetID;
            copy.ManufacturingQueueSequence = ManufacturingQueueSequence;
            copy.ConstructionCost = ConstructionCost;
            copy.MaintenanceCost = MaintenanceCost;
            copy.BaseBuildSpeed = BaseBuildSpeed;
            copy.ManufacturingFactionInstanceIDs =
                ManufacturingFactionInstanceIDs == null
                    ? null
                    : new List<string>(ManufacturingFactionInstanceIDs);
            copy.ResearchOrder = ResearchOrder;
            copy.ResearchDifficulty = ResearchDifficulty;
            copy.UprisingDefense = UprisingDefense;
            copy.MaxHullStrength = MaxHullStrength;
            copy.CurrentHullStrength = CurrentHullStrength;
            copy.NextRepairTick = NextRepairTick;
            copy.RepairIntervalTicks = RepairIntervalTicks;
            copy.DamageControl = DamageControl;
            copy.MaxShieldStrength = MaxShieldStrength;
            copy.ShieldRechargeRate = ShieldRechargeRate;
            copy._hyperdriveCount = _hyperdriveCount;
            copy.PhysicalGeometry = PhysicalGeometry?.CreateCopy();
            copy.MaximumVelocity = MaximumVelocity;
            copy.TurnTimeSeconds = TurnTimeSeconds?.CreateCopy();
            copy.ReverseSpeed = ReverseSpeed;
            copy.ForwardAccelerationTimeSeconds = ForwardAccelerationTimeSeconds;
            copy.ForwardDecelerationTimeSeconds = ForwardDecelerationTimeSeconds;
            copy.SlideAccelerationTimeSeconds = SlideAccelerationTimeSeconds;
            copy.SlideDecelerationTimeSeconds = SlideDecelerationTimeSeconds;
            copy.SideSlipDampingSeconds = SideSlipDampingSeconds;
            copy.RotationDampingSeconds = RotationDampingSeconds;
            copy.BankingConstant = BankingConstant;
            copy.FlightPaths = FlightPaths?.ConvertAll(path => path.CreateCopy());
            copy.SystemDamage = SystemDamage?.CreateCopy() ?? new CapitalShipSystemDamage();
            copy.SublightSpeed = SublightSpeed;
            copy.Maneuverability = Maneuverability;
            copy.StarfighterCapacity = StarfighterCapacity;
            copy.RegimentCapacity = RegimentCapacity;
            copy.Roles = new List<CapitalShipRole>(Roles);
            copy.WeaponRecharge = WeaponRecharge;
            copy.Bombardment = Bombardment;
            copy.ManufacturingProgress = ManufacturingProgress;
            copy.ManufacturingStatus = ManufacturingStatus;
            copy.RefinedMaterialProgress = RefinedMaterialProgress;
            copy.ProductionCapacity = ProductionCapacity;
            copy.ProductionCapacityUsed = ProductionCapacityUsed;
            copy.KdyPool = KdyPool;
            copy.LnrPool = LnrPool;
            copy.Movement = Movement?.CreateCopy();
            copy.TractorBeamPower = TractorBeamPower;
            copy.TractorBeamnRange = TractorBeamnRange;
            copy.HasGravityWell = HasGravityWell;
            copy.CanDestroyPlanets = CanDestroyPlanets;
            copy.SectorSuppression = SectorSuppression;
            copy.DetectionRating = DetectionRating;
            copy._components = _components.ConvertAll(component => component.CreateCopy());
            copy._hasAuthoredComponents = _hasAuthoredComponents;
            copy._hasAuthoredHyperdrives = _hasAuthoredHyperdrives;
            copy._hardpoints = _hardpoints.ConvertAll(mount => (Hardpoint)mount.CreateCopy());
            copy.InitialParentInstanceID = InitialParentInstanceID;
        }

        /// <summary>
        /// Replaces the ship's display name and prevents automatic naming from replacing it.
        /// </summary>
        /// <param name="displayName">The name to assign.</param>
        public void AssignName(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("A ship name is required.", nameof(displayName));

            DisplayName = displayName;
            _hasAssignedName = true;
        }

        /// <summary>
        /// Replaces the ship's child collections while constructing a detached projection.
        /// </summary>
        /// <param name="officers">The officers to retain in the projection.</param>
        /// <param name="regiments">The regiments to retain in the projection.</param>
        /// <param name="specialForces">The special-forces units to retain in the projection.</param>
        /// <param name="starfighters">The starfighters to retain in the projection.</param>
        internal void SetChildren(
            IEnumerable<Officer> officers,
            IEnumerable<Regiment> regiments,
            IEnumerable<SpecialForces> specialForces,
            IEnumerable<Starfighter> starfighters
        )
        {
            _officers = officers?.ToList() ?? new List<Officer>();
            _regiments = regiments?.ToList() ?? new List<Regiment>();
            _specialForces = specialForces?.ToList() ?? new List<SpecialForces>();
            _starfighters = starfighters?.ToList() ?? new List<Starfighter>();
        }

        /// <summary>
        /// Returns the maximum number of starfighters this ship can carry.
        /// </summary>
        /// <returns>The starfighter capacity of this ship.</returns>
        public int GetStarfighterCapacity()
        {
            return StarfighterCapacity;
        }

        /// <summary>
        /// Returns the number of starfighters currently assigned to this ship.
        /// </summary>
        /// <returns>The count of starfighters currently on board.</returns>
        public int GetCurrentStarfighterCount()
        {
            return _starfighters.Count;
        }

        /// <summary>
        /// Returns the maximum number of regiments this ship can carry.
        /// </summary>
        /// <returns>The regiment capacity of this ship.</returns>
        public int GetRegimentCapacity()
        {
            return RegimentCapacity;
        }

        /// <summary>
        /// Returns the ship's installed weapon mounts in saved order.
        /// </summary>
        /// <returns>The ship's hardpoints.</returns>
        public List<Hardpoint> GetHardpoints() => _hardpoints;

        /// <summary>
        /// Returns the ship roles used by fleet and production planning.
        /// </summary>
        /// <returns>The roles assigned to this ship type.</returns>
        public IReadOnlyList<CapitalShipRole> GetRoles()
        {
            return Roles;
        }

        /// <summary>
        /// Returns whether this ship has the requested role.
        /// </summary>
        /// <param name="role">The role to inspect.</param>
        /// <returns>True if this ship has the requested role.</returns>
        public bool HasRole(CapitalShipRole role)
        {
            return GetRoles().Contains(role);
        }

        /// <summary>
        /// Returns the ship's combined laser, ion, and turbolaser ratings.
        /// </summary>
        /// <returns>The combined strength used for strategic ship valuation.</returns>
        public int GetWeaponStrength() =>
            GetWeaponStrength(HardpointWeaponType.Turbolaser)
            + GetWeaponStrength(HardpointWeaponType.IonCannon)
            + GetWeaponStrength(HardpointWeaponType.LaserCannon);

        /// <summary>
        /// Returns the mounted weapon rating across all directions.
        /// </summary>
        /// <param name="weapon">The installed weapon type.</param>
        /// <returns>The sum of the rounded directional strength values.</returns>
        public int GetWeaponStrength(HardpointWeaponType weapon)
        {
            Span<double> strengths = stackalloc double[4];
            strengths.Clear();
            foreach (Hardpoint mount in _hardpoints)
                if (mount.Weapon?.WeaponType == weapon)
                    strengths[(int)mount.BatteryArc] += mount.Weapon.VolleyDamage;

            int total = 0;
            foreach (double strength in strengths)
                total += (int)strength;
            return total;
        }

        /// <summary>
        /// Returns active combat value adjusted for current hull condition.
        /// </summary>
        /// <returns>The ship's active combat value, or zero when unavailable.</returns>
        public int GetCombatValue()
        {
            if (ManufacturingStatus != ManufacturingStatus.Complete || Movement != null)
                return 0;

            if (MaxHullStrength > 0 && CurrentHullStrength <= 0)
                return 0;

            return CalculateCombatValue(CurrentHullStrength);
        }

        /// <summary>
        /// Returns combat value at full manufactured durability.
        /// </summary>
        /// <returns>The projected combat value.</returns>
        internal int GetProjectedCombatValue()
        {
            if (
                ManufacturingStatus == ManufacturingStatus.Complete
                && MaxHullStrength > 0
                && CurrentHullStrength <= 0
            )
                return 0;

            int hullStrength =
                ManufacturingStatus == ManufacturingStatus.Complete
                    ? CurrentHullStrength
                    : MaxHullStrength;
            return CalculateCombatValue(hullStrength);
        }

        /// <summary>
        /// Returns combat value at a supplied hull strength without changing the unit.
        /// </summary>
        /// <param name="hullStrength">The remaining hull strength used for the estimate.</param>
        /// <returns>The calculated value.</returns>
        public int CalculateCombatValue(int hullStrength)
        {
            if (MaxHullStrength > 0 && hullStrength <= 0)
                return 0;

            int attackStrength = GetWeaponStrength();
            long durability = Math.Max(0L, hullStrength) + Math.Max(0L, MaxShieldStrength);
            if (attackStrength <= 0 || durability <= 0)
                return attackStrength;

            double combatValue = Math.Sqrt(attackStrength * (double)durability);
            return combatValue >= int.MaxValue ? int.MaxValue : (int)combatValue;
        }

        /// <summary>
        /// Returns the number of regiments currently assigned to this ship.
        /// </summary>
        /// <returns>The count of regiments currently on board.</returns>
        public int GetCurrentRegimentCount()
        {
            return _regiments.Count;
        }

        /// <summary>
        /// Returns the number of additional starfighters this ship can carry.
        /// </summary>
        /// <returns>Remaining starfighter berths (capacity minus current count). Zero if full.</returns>
        public int GetExcessStarfighterCapacity()
        {
            return StarfighterCapacity - _starfighters.Count;
        }

        /// <summary>
        /// Returns the number of additional regiments this ship can carry.
        /// </summary>
        /// <returns>Remaining regiment berths (capacity minus current count). Zero if full.</returns>
        public int GetExcessRegimentCapacity()
        {
            return RegimentCapacity - _regiments.Count;
        }

        /// <summary>
        /// Adds a starfighter to the capital ship.
        /// </summary>
        /// <param name="starfighter">The starfighter to add.</param>
        /// <exception cref="InvalidOperationException">Thrown when adding the starfighter would exceed the capacity.</exception>
        public void AddStarfighter(Starfighter starfighter)
        {
            if (_starfighters.Count >= StarfighterCapacity)
            {
                throw new InvalidOperationException(
                    $"Adding starfighters to \"{this.GetDisplayName()}\" would exceed its capacity."
                );
            }
            _starfighters.Add(starfighter);
        }

        /// <summary>
        /// Checks whether the ship can receive squadrons after its planned departures.
        /// </summary>
        /// <param name="arrivals">The number of squadrons arriving.</param>
        /// <param name="departures">The number of currently hosted squadrons leaving.</param>
        /// <returns>Whether the ship can accept the new squadrons.</returns>
        internal bool CanAcceptStarfighters(int arrivals, int departures = 0) =>
            ManufacturingStatus == ManufacturingStatus.Complete
            && arrivals <= GetExcessStarfighterCapacity() + departures;

        /// <summary>
        /// Adds a regiment to the capital ship.
        /// </summary>
        /// <param name="regiment">The regiment to add.</param>
        /// <exception cref="InvalidOperationException">Thrown when adding the regiment would exceed the capacity limit.</exception>
        public void AddRegiment(Regiment regiment)
        {
            if (_regiments.Count >= RegimentCapacity)
            {
                throw new InvalidOperationException(
                    $"Adding regiments to \"{this.GetDisplayName()}\" would exceed its capacity."
                );
            }
            _regiments.Add(regiment);
        }

        /// <summary>
        /// Adds an officer to the capital ship.
        /// </summary>
        /// <param name="officer">The officer to add.</param>
        /// <exception cref="SceneAccessException">Thrown when the child does not share OwnerInstanceID with parent.</exception>
        public void AddOfficer(Officer officer)
        {
            if (!officer.IsCaptured && this.OwnerInstanceID != officer.OwnerInstanceID)
            {
                throw new SceneAccessException(officer, this);
            }

            _officers.Add(officer);
        }

        /// <summary>
        /// Adds special forces to this ship.
        /// </summary>
        /// <param name="specialForces">The special forces unit to add.</param>
        public void AddSpecialForces(SpecialForces specialForces)
        {
            if (this.OwnerInstanceID != specialForces.OwnerInstanceID)
            {
                throw new SceneAccessException(specialForces, this);
            }

            _specialForces.Add(specialForces);
        }

        /// <summary>
        /// Returns true if this ship can accept the child: Starfighters and Regiments require spare
        /// capacity; Officers must share the ship's owner or be captured.
        /// </summary>
        /// <param name="child">The candidate child node.</param>
        /// <returns>True if AddChild would succeed; otherwise false.</returns>
        public override bool CanAcceptChild(ISceneNode child)
        {
            if (ManufacturingStatus != ManufacturingStatus.Complete)
                return false;

            if (child is Starfighter)
                return CanAcceptStarfighters(1);
            if (child is Regiment)
                return GetExcessRegimentCapacity() > 0;
            if (child is Officer officer)
                return officer.IsCaptured || officer.GetOwnerInstanceID() == GetOwnerInstanceID();
            if (child is SpecialForces specialForces)
                return specialForces.GetOwnerInstanceID() == GetOwnerInstanceID();
            return false;
        }

        /// <summary>
        /// Returns whether the ship can accept a child alongside already planned additions.
        /// </summary>
        /// <param name="child">The child.</param>
        /// <param name="plannedChildren">The planned children.</param>
        /// <returns>True when the accept child condition is met; otherwise false.</returns>
        internal override bool CanAcceptChild(
            ISceneNode child,
            IReadOnlyCollection<ISceneNode> plannedChildren
        )
        {
            if (!CanAcceptChild(child))
                return false;

            if (child is Starfighter)
            {
                return CanAcceptStarfighters(
                    1 + plannedChildren.Count(candidate => candidate is Starfighter)
                );
            }

            if (child is Regiment)
            {
                return plannedChildren.Count(candidate => candidate is Regiment)
                    < GetExcessRegimentCapacity();
            }

            return true;
        }

        /// <summary>
        /// Adds a child to the capital ship.
        /// </summary>
        /// <param name="child">The child to add.</param>
        /// <exception cref="SceneAccessException">Thrown when the child does not share OwnerInstanceID with parent.</exception>
        public override void AddChild(ISceneNode child)
        {
            if (child is Starfighter starfighter)
            {
                AddStarfighter(starfighter);
            }
            else if (child is Regiment regiment)
            {
                AddRegiment(regiment);
            }
            else if (child is Officer officer)
            {
                AddOfficer(officer);
            }
            else if (child is SpecialForces specialForces)
            {
                AddSpecialForces(specialForces);
            }
        }

        /// <summary>
        /// Removes a child from the capital ship.
        /// </summary>
        /// <param name="child">The child to remove.</param>
        public override void RemoveChild(ISceneNode child)
        {
            if (child is Starfighter starfighter)
            {
                _starfighters.Remove(starfighter);
            }
            else if (child is Regiment regiment)
            {
                _regiments.Remove(regiment);
            }
            else if (child is Officer officer)
            {
                _officers.Remove(officer);
            }
            else if (child is SpecialForces specialForces)
            {
                _specialForces.Remove(specialForces);
            }
        }

        /// <summary>
        /// Returns true if this ship has hull damage that can be repaired.
        /// </summary>
        /// <returns>True if current hull strength is below maximum hull strength.</returns>
        public bool IsDamaged() => CurrentHullStrength < MaxHullStrength;

        /// <summary>
        /// Repairs hull damage by the specified amount, capped at MaxHullStrength.
        /// </summary>
        /// <param name="amount">Hull points to restore.</param>
        public void RepairHull(int amount)
        {
            CurrentHullStrength = Math.Min(MaxHullStrength, CurrentHullStrength + amount);
        }

        /// <summary>
        /// Schedules the next hull-repair pulse.
        /// </summary>
        /// <param name="currentTick">The tick from which to measure the interval.</param>
        /// <param name="intervalTicks">The positive number of ticks before the next pulse.</param>
        public void ScheduleRepair(int currentTick, int intervalTicks)
        {
            int clampedInterval = Math.Max(1, intervalTicks);
            NextRepairTick = checked(currentTick + clampedInterval);
            RepairIntervalTicks = clampedInterval;
        }

        /// <summary>
        /// Clears the hull-repair timer.
        /// </summary>
        public void ClearRepairSchedule()
        {
            NextRepairTick = 0;
            RepairIntervalTicks = 0;
        }

        /// <summary>
        /// Returns the manufacturing type of this ship.
        /// </summary>
        /// <returns>The ship manufacturing type.</returns>
        public ManufacturingType GetManufacturingType()
        {
            return ManufacturingType.Ship;
        }

        /// <summary>
        /// Returns whether this ship can start movement.
        /// </summary>
        /// <returns>True if this ship is not currently moving.</returns>
        public bool IsMovable()
        {
            return Movement == null;
        }

        /// <summary>
        /// Collects direct children without allocating a raw traversal iterator.
        /// </summary>
        /// <typeparam name="T">The child type retained in the snapshot.</typeparam>
        /// <param name="collector">The current query's validation and collection state.</param>
        protected override void CollectDirectChildren<T>(ref DirectChildCollector<T> collector)
        {
            if (GetType() != typeof(CapitalShip))
            {
                base.CollectDirectChildren(ref collector);
                return;
            }

            List<Officer> officers = _officers;
            for (int index = 0; index < officers.Count; index++)
                collector.Add(officers[index]);
            List<Starfighter> starfighters = _starfighters;
            for (int index = 0; index < starfighters.Count; index++)
                collector.Add(starfighters[index]);
            List<Regiment> regiments = _regiments;
            for (int index = 0; index < regiments.Count; index++)
                collector.Add(regiments[index]);
            List<SpecialForces> specialForces = _specialForces;
            for (int index = 0; index < specialForces.Count; index++)
                collector.Add(specialForces[index]);
        }

        /// <summary>
        /// Returns the ship's carried units and officers.
        /// </summary>
        /// <returns>The children carried by this ship.</returns>
        protected override IEnumerable<ISceneNode> EnumerateChildren()
        {
            List<Officer> officers = _officers;
            for (int index = 0; index < officers.Count; index++)
                yield return officers[index];
            List<Starfighter> starfighters = _starfighters;
            for (int index = 0; index < starfighters.Count; index++)
                yield return starfighters[index];
            List<Regiment> regiments = _regiments;
            for (int index = 0; index < regiments.Count; index++)
                yield return regiments[index];
            List<SpecialForces> specialForces = _specialForces;
            for (int index = 0; index < specialForces.Count; index++)
                yield return specialForces[index];
        }
    }
}
