using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.ShipComponents;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Describes the combat tasks a starfighter design is intended to perform.
    /// </summary>
    public enum StarfighterRole
    {
        Interceptor = 1,
        Multirole = 2,
        Bomber = 3,
        HeavyAssault = 4,
    }

    /// <summary>
    /// Represents a starfighter squadron that can be stationed on a planet or capital ship.
    /// </summary>
    public class Starfighter : LeafNode, IManufacturable, IMovable, IEncyclopediaSource
    {
        public string EncyclopediaImagePath { get; set; }
        public List<EncyclopediaEntryStat> EncyclopediaStats { get; set; } =
            new List<EncyclopediaEntryStat>();
        public string EncyclopediaDescription { get; set; }
        public string BattleResultImagePath { get; set; }
        public string BattleResultInTransitImagePath { get; set; }
        public string BattleResultDamagedImagePath { get; set; }
        public string BackgroundImagePath { get; set; }

        [PersistableIgnore]
        public ShipModel Model { get; set; }

        /// <summary>
        /// Offsets which hyperspace animation variant plays for this design.
        /// </summary>
        [PersistableIgnore]
        public int? HyperspaceStagger { get; set; }

        [PersistableIgnore]
        public StarfighterSprites Sprites { get; set; }

        // Construction Info.
        public int ConstructionCost { get; set; }
        public int MaintenanceCost { get; set; }
        public int BaseBuildSpeed { get; set; }
        public List<string> ManufacturingFactionInstanceIDs { get; set; }
        public int ResearchOrder { get; set; }
        public int ResearchDifficulty { get; set; }
        public int UprisingDefense { get; set; }

        // General Info.
        [PersistableMember(Name = nameof(MaxSquadronSize))]
        private int _maxSquadronSize;

        [PersistableMember(Name = nameof(CurrentSquadronSize))]
        private int _currentSquadronSize;

        [PersistableMember(Name = nameof(NextReplacementTick))]
        private int _nextReplacementTick;

        [PersistableMember(Name = nameof(ReplacementIntervalTicks))]
        private int _replacementIntervalTicks;

        [PersistableMember(Name = nameof(DetectionRating))]
        private int _detectionRating;

        [PersistableMember(Name = nameof(Bombardment))]
        private int _bombardment;

        private StarfighterRole? _role;

        /// <summary>
        /// Gets or sets the single combat role assigned to this design.
        /// </summary>
        public StarfighterRole? Role
        {
            get => _role;
            set
            {
                if (value.HasValue && !Enum.IsDefined(typeof(StarfighterRole), value.Value))
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "Choose a listed starfighter role."
                    );
                _role = value;
            }
        }

        /// <summary>
        /// Gets or sets this design's order in its faction's combat formation.
        /// </summary>
        public int? FormationOrder { get; set; }

        private List<ShipComponent> _components = new();
        private Hyperdrive[] _driveSlots;
        private List<Hardpoint> _hardpoints = new();

        [PersistableMember(Name = "Components")]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads and saves authored equipment."
        )]
        private ShipEquipment SavedComponents
        {
            get
            {
                if (_hardpoints.Count == 0 && _components.Count == 0)
                    return null;
                GetDriveSlots();
                return new ShipEquipment
                {
                    Items = _components,
                    Hardpoints =
                        _hardpoints.Count == 0 ? null : HardpointLayout.FromMounts(_hardpoints),
                };
            }
            set
            {
                _components = value?.Items ?? new();
                _hardpoints = value?.Hardpoints?.ToMounts() ?? new();
                _driveSlots = null;
            }
        }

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

        [PersistableIgnore]
        public int MaxSquadronSize
        {
            get => _maxSquadronSize;
            set => _maxSquadronSize = value;
        }

        [PersistableIgnore]
        public int CurrentSquadronSize
        {
            get => _currentSquadronSize;
            set => _currentSquadronSize = value;
        }

        [PersistableIgnore]
        public int NextReplacementTick
        {
            get => _nextReplacementTick;
            set => _nextReplacementTick = value;
        }

        [PersistableIgnore]
        public int ReplacementIntervalTicks
        {
            get => _replacementIntervalTicks;
            set => _replacementIntervalTicks = value;
        }

        [PersistableIgnore]
        public int DetectionRating
        {
            get => _detectionRating;
            set => _detectionRating = value;
        }

        [PersistableIgnore]
        public int Bombardment
        {
            get => _bombardment;
            set => _bombardment = value;
        }

        [PersistableIgnore(OnRead = true)]
        public int ShieldStrength
        {
            get =>
                _components
                    .OfType<ShieldGenerator>()
                    .Where(generator => generator.IsOperational)
                    .Sum(generator => generator.TotalCapacity);
            set
            {
                if (GetComponent<ShieldGenerator>() is { } generator)
                    generator.Capacity = value;
                else if (value != 0)
                    _components.Add(new ShieldGenerator { Capacity = value });
            }
        }

        [PersistableIgnore(OnRead = true)]
        public int Hyperdrive
        {
            get => GetHyperdrive(0)?.Rating ?? 0;
            set
            {
                if (value != 0 || HyperdriveSlotCount > 0)
                    SetHyperdriveRating(0, value);
            }
        }

        internal int BackupHyperdrive
        {
            get => GetHyperdrive(1)?.Rating ?? 0;
            set => SetHyperdriveRating(1, value);
        }

        internal int HyperdriveSlotCount => GetDriveSlots().Length;

        internal float EffectiveSublightSpeed =>
            ShipEquipment.GetSublightSpeed(MaximumVelocity?.Z ?? 0, _components);

        [PersistableIgnore(OnRead = true)]
        public int SublightSpeed
        {
            get => (int)EffectiveSublightSpeed;
            set =>
                MaximumVelocity = new Vector3(
                    MaximumVelocity?.X ?? 0,
                    MaximumVelocity?.Y ?? 0,
                    value
                );
        }

        public int Agility { get; set; }

        [PersistableIgnore(OnRead = true)]
        public int LaserCannon
        {
            get => GetWeaponStrength(HardpointWeaponType.LaserCannon);
            set => SetWeaponStrength(HardpointWeaponType.LaserCannon, value);
        }

        [PersistableIgnore(OnRead = true)]
        public int IonCannon
        {
            get => GetWeaponStrength(HardpointWeaponType.IonCannon);
            set => SetWeaponStrength(HardpointWeaponType.IonCannon, value);
        }

        [PersistableIgnore(OnRead = true)]
        public int Torpedoes
        {
            get => GetWeaponStrength(HardpointWeaponType.TorpedoLauncher);
            set => SetWeaponStrength(HardpointWeaponType.TorpedoLauncher, value);
        }

        [PersistableIgnore(OnRead = true)]
        public int LaserRange
        {
            get => GetWeaponRange(HardpointWeaponType.LaserCannon);
            set => SetWeaponRange(HardpointWeaponType.LaserCannon, value);
        }

        [PersistableIgnore(OnRead = true)]
        public int IonRange
        {
            get => GetWeaponRange(HardpointWeaponType.IonCannon);
            set => SetWeaponRange(HardpointWeaponType.IonCannon, value);
        }

        [PersistableIgnore(OnRead = true)]
        public int TorpedoRange
        {
            get => GetWeaponRange(HardpointWeaponType.TorpedoLauncher);
            set => SetWeaponRange(HardpointWeaponType.TorpedoLauncher, value);
        }

        // Manufacturing Info.
        public string ProducerOwnerID { get; set; }
        public string ProducerPlanetID { get; set; }
        public long ManufacturingQueueSequence { get; set; }
        public int ManufacturingProgress { get; set; } = 0;
        public ManufacturingStatus ManufacturingStatus { get; set; } = ManufacturingStatus.Building;

        // Movement Info.
        public MovementState Movement { get; set; }

        /// <summary>
        /// Returns the authored weapon mounts for one craft of the squadron.
        /// </summary>
        /// <returns>The per-craft loadout, when the design declares one.</returns>
        internal IReadOnlyList<Hardpoint> GetHardpoints() => _hardpoints;

        /// <summary>
        /// Returns the authored non-weapon equipment for one craft of the squadron.
        /// </summary>
        /// <returns>The installed components in their authored order.</returns>
        internal IReadOnlyList<ShipComponent> GetComponents() => _components;

        /// <summary>
        /// Finds the first installed component of the requested type.
        /// </summary>
        /// <typeparam name="T">The installed component type.</typeparam>
        /// <returns>The first matching component, or null when absent.</returns>
        private T GetComponent<T>()
            where T : ShipComponent => (T)_components.Find(component => component is T);

        /// <summary>
        /// Gets the first matching weapon or installs a mount for it.
        /// </summary>
        /// <param name="type">The weapon type to include.</param>
        /// <returns>The bank that receives the requested rating.</returns>
        private WeaponData GetOrInstallWeapon(HardpointWeaponType type)
        {
            foreach (Hardpoint mount in _hardpoints)
                if (mount.Weapon?.WeaponType == type)
                    return mount.Weapon;

            var weapon = new WeaponData { WeaponType = type };
            _hardpoints.Add(new Hardpoint { Weapon = weapon });
            return weapon;
        }

        /// <summary>
        /// Sets the combined per-craft volley rating through an installed weapon.
        /// </summary>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="strength">The new total volley damage per craft.</param>
        private void SetWeaponStrength(HardpointWeaponType type, int strength)
        {
            if (strength != 0 || GetWeaponStrength(type) != 0)
            {
                WeaponData weapon = GetOrInstallWeapon(type);
                weapon.Projectile ??= new ProjectileData();
                weapon.Projectile.Damage +=
                    (strength - GetWeaponStrength(type)) / (double)weapon.VolleyShots;
            }
        }

        /// <summary>
        /// Stores the requested range on an installed weapon.
        /// </summary>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="range">The requested engagement range.</param>
        private void SetWeaponRange(HardpointWeaponType type, int range)
        {
            if (range != 0 || GetWeaponRange(type) != 0)
                GetOrInstallWeapon(type).Range = range;
        }

        /// <summary>
        /// Reads one installed hyperdrive in equipment order.
        /// </summary>
        /// <param name="slot">The zero-based hyperdrive slot.</param>
        /// <returns>The drive in the requested slot, when present.</returns>
        internal Hyperdrive GetHyperdrive(int slot)
        {
            Hyperdrive[] drives = GetDriveSlots();
            return (uint)slot < (uint)drives.Length ? drives[slot] : null;
        }

        /// <summary>
        /// Reads the fighter's drive slots in their saved equipment order.
        /// </summary>
        /// <returns>The stable drive slots for this fighter.</returns>
        internal Hyperdrive[] GetDriveSlots() =>
            _driveSlots ??= ShipEquipment.GetDriveSlots(_components, _hardpoints);

        /// <summary>
        /// Assigns the rating of one installed hyperdrive.
        /// </summary>
        /// <param name="slot">The zero-based hyperdrive slot.</param>
        /// <param name="rating">The drive rating.</param>
        private void SetHyperdriveRating(int slot, int rating)
        {
            foreach (ShipComponent component in _components)
            {
                if (component is Hyperdrive drive && slot-- == 0)
                {
                    drive.Rating = rating;
                    return;
                }
            }

            while (slot-- > 0)
                _components.Add(new Hyperdrive());
            _components.Add(new Hyperdrive { Rating = rating });
            _driveSlots = null;
        }

        /// <summary>
        /// Sums installed weapons of one type into the classic per-craft attack rating.
        /// </summary>
        /// <param name="type">The weapon type to total.</param>
        /// <returns>The combined per-craft volley strength.</returns>
        private int GetWeaponStrength(HardpointWeaponType type)
        {
            double strength = 0;
            foreach (Hardpoint mount in _hardpoints)
                if (mount.Weapon is { } weapon && weapon.WeaponType == type)
                    strength += weapon.VolleyDamage;
            return (int)strength;
        }

        /// <summary>
        /// Reads the longest bank range used by the classic squadron rules.
        /// </summary>
        /// <param name="type">The weapon type being measured.</param>
        /// <returns>The maximum authored range.</returns>
        private int GetWeaponRange(HardpointWeaponType type)
        {
            int range = 0;
            foreach (Hardpoint mount in _hardpoints)
                if (mount.Weapon is { } weapon && weapon.WeaponType == type)
                    range = Math.Max(range, (int)weapon.Range);
            return range;
        }

        /// <summary>
        /// Default constructor used for deserialization.
        /// </summary>
        public Starfighter() { }

        /// <summary>
        /// Creates an empty starfighter copy.
        /// </summary>
        /// <returns>The created node copy.</returns>
        protected override BaseSceneNode CreateNodeCopy() => new Starfighter();

        /// <summary>
        /// Copies starfighter state into an empty destination.
        /// </summary>
        /// <param name="destination">The destination.</param>
        protected override void CopyStateTo(BaseSceneNode destination)
        {
            base.CopyStateTo(destination);
            Starfighter copy = (Starfighter)destination;
            ((IEncyclopediaSource)this).CopyEncyclopediaStateTo(copy);
            copy.BattleResultImagePath = BattleResultImagePath;
            copy.BattleResultInTransitImagePath = BattleResultInTransitImagePath;
            copy.BattleResultDamagedImagePath = BattleResultDamagedImagePath;
            copy.BackgroundImagePath = BackgroundImagePath;
            copy.Model = Model?.CreateCopy();
            copy.HyperspaceStagger = HyperspaceStagger;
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
            copy.Agility = Agility;
            copy.Sprites = Sprites?.CreateCopy();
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
            copy.Role = Role;
            copy.FormationOrder = FormationOrder;
            copy.MaxSquadronSize = MaxSquadronSize;
            copy.CurrentSquadronSize = CurrentSquadronSize;
            copy.NextReplacementTick = NextReplacementTick;
            copy.ReplacementIntervalTicks = ReplacementIntervalTicks;
            copy.DetectionRating = DetectionRating;
            copy.Bombardment = Bombardment;
            copy._hardpoints = _hardpoints.ConvertAll(mount => (Hardpoint)mount.CreateCopy());
            copy._components = _components.ConvertAll(component => component.CreateCopy());
            copy.ProducerOwnerID = ProducerOwnerID;
            copy.ProducerPlanetID = ProducerPlanetID;
            copy.ManufacturingQueueSequence = ManufacturingQueueSequence;
            copy.ManufacturingProgress = ManufacturingProgress;
            copy.ManufacturingStatus = ManufacturingStatus;
            copy.Movement = Movement?.CreateCopy();
        }

        /// <summary>
        /// Returns true if this squadron has lost fighters that can be replaced.
        /// </summary>
        /// <returns>True if CurrentSquadronSize is below MaxSquadronSize.</returns>
        public bool HasLosses() => CurrentSquadronSize < MaxSquadronSize;

        /// <summary>
        /// Reads the design's formation order, defaulting to its assigned role.
        /// </summary>
        /// <returns>The formation order, with unclassified designs ordered last.</returns>
        internal int GetFormationOrder() =>
            FormationOrder ?? (Role is { } role ? (int)role : int.MaxValue);

        /// <summary>
        /// Replaces lost fighters by the specified amount, capped at MaxSquadronSize.
        /// </summary>
        /// <param name="amount">Fighters to replace.</param>
        public void ReplaceFighters(int amount)
        {
            CurrentSquadronSize = Math.Min(MaxSquadronSize, CurrentSquadronSize + amount);
        }

        /// <summary>
        /// Schedules the next lost-fighter replacement pulse.
        /// </summary>
        /// <param name="currentTick">The tick from which to measure the interval.</param>
        /// <param name="intervalTicks">The positive number of ticks before the next pulse.</param>
        public void ScheduleReplacement(int currentTick, int intervalTicks)
        {
            int clampedInterval = Math.Max(1, intervalTicks);
            NextReplacementTick = checked(currentTick + clampedInterval);
            ReplacementIntervalTicks = clampedInterval;
        }

        /// <summary>
        /// Clears the lost-fighter replacement timer.
        /// </summary>
        public void ClearReplacementSchedule()
        {
            NextReplacementTick = 0;
            ReplacementIntervalTicks = 0;
        }

        /// <summary>
        /// Returns the combined weapon strength of one fighter in the squadron.
        /// </summary>
        /// <returns>The combined laser, ion cannon, and torpedo strength.</returns>
        public int GetWeaponStrength()
        {
            return LaserCannon + IonCannon + Torpedoes;
        }

        /// <summary>
        /// Returns the combat value of the available squadron.
        /// </summary>
        /// <returns>The squadron's combat value, or zero when it is unavailable.</returns>
        public int GetCombatValue()
        {
            if (ManufacturingStatus != ManufacturingStatus.Complete || Movement != null)
                return 0;

            return CalculateCombatValue(CurrentSquadronSize);
        }

        /// <summary>
        /// Returns combat value using the current size of a completed squadron or the full size of
        /// a squadron still under construction.
        /// </summary>
        /// <returns>The projected squadron combat value.</returns>
        internal int GetProjectedCombatValue()
        {
            int squadronSize =
                ManufacturingStatus == ManufacturingStatus.Complete
                    ? CurrentSquadronSize
                    : MaxSquadronSize;
            return CalculateCombatValue(squadronSize);
        }

        /// <summary>
        /// Returns the squadron's weapon strength adjusted for its available fighters.
        /// </summary>
        /// <param name="squadronSize">The number of fighters contributing weapon strength.</param>
        /// <returns>The squadron combat value.</returns>
        public int CalculateCombatValue(int squadronSize)
        {
            int weaponStrength = GetWeaponStrength();
            return MaxSquadronSize > 0
                ? weaponStrength * Math.Max(0, squadronSize) / MaxSquadronSize
                : weaponStrength;
        }

        /// <summary>
        /// Returns the manufacturing type for this unit.
        /// </summary>
        /// <returns>The manufacturing type.</returns>
        public ManufacturingType GetManufacturingType()
        {
            return ManufacturingType.Ship;
        }

        /// <summary>
        /// Returns whether the starfighter squadron can be ordered to move.
        /// </summary>
        /// <returns>True if the squadron is not currently in transit; otherwise, false.</returns>
        public bool IsMovable()
        {
            return Movement == null;
        }
    }

    /// <summary>
    /// Provides the three fighter sprite detail levels, each ordered by friendly group and enemy.
    /// </summary>
    [PersistableObject]
    public sealed class StarfighterSprites
    {
        public List<string> NearImages { get; set; } = new();
        public List<string> MiddleImages { get; set; } = new();
        public List<string> FarImages { get; set; } = new();

        /// <summary>
        /// Copies the ordered sprite addresses with the squadron.
        /// </summary>
        /// <returns>The squadron's independent sprite settings.</returns>
        internal StarfighterSprites CreateCopy() =>
            new()
            {
                NearImages = NearImages == null ? null : new(NearImages),
                MiddleImages = MiddleImages == null ? null : new(MiddleImages),
                FarImages = FarImages == null ? null : new(FarImages),
            };
    }
}
