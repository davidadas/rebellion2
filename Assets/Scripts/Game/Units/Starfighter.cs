using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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

        [PersistableIgnore]
        public StarfighterSprites Sprites { get; set; }

        /// <summary>
        /// Gets or sets the initial slot in the classic four-group deployment.
        /// </summary>
        [PersistableIgnore]
        public int? TacticalFormationSlot { get; set; }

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
        private bool _hasRole;
        private List<string> _legacyRoles = new List<string>();

        [PersistableMember(Name = nameof(FormationPriority))]
        private int? _formationPriority;

        /// <summary>
        /// Gets or sets the single combat role assigned to this design.
        /// </summary>
        public StarfighterRole? Role
        {
            get => _hasRole ? _role : ReadLegacyRole(_legacyRoles);
            set
            {
                if (value.HasValue && !Enum.IsDefined(typeof(StarfighterRole), value.Value))
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "Choose a listed starfighter role."
                    );
                _role = value;
                _hasRole = true;
            }
        }

        /// <summary>
        /// Accepts deprecated role lists without writing them to new content or saved games.
        /// </summary>
        [Obsolete("Use Role instead.")]
        [PersistableMember(Name = nameof(Roles))]
        [PersistableIgnore]
        private List<string> Roles
        {
            get => _legacyRoles;
            set
            {
                List<string> roles = value ?? new List<string>();
                _ = ReadLegacyRole(roles);
                _legacyRoles = roles;
            }
        }

        /// <summary>
        /// Gets or sets a fixed design slot in its faction's formation order, or null to order
        /// the design by its role when present in battle.
        /// </summary>
        [PersistableIgnore]
        public int? FormationPriority
        {
            get => _formationPriority;
            set => _formationPriority = value;
        }

        [PersistableMember(Name = nameof(HyperdriveCount))]
        private int? _hyperdriveCount;

        private List<ShipComponent> _components = new();
        private HashSet<Type> _authoredComponentTypes;
        private List<Hardpoint> _hardpoints;
        private int _laserCannon;
        private int _ionCannon;
        private int _torpedoes;
        private int _laserRange;
        private int _ionRange;
        private int _torpedoRange;

        [PersistableMember(Name = "Components")]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads and saves authored equipment."
        )]
        private ShipEquipment SavedComponents
        {
            get =>
                _hardpoints == null && _components.Count == 0
                    ? null
                    : new ShipEquipment
                    {
                        Items = _components,
                        Hardpoints =
                            _hardpoints == null ? null : HardpointLayout.FromMounts(_hardpoints),
                    };
            set
            {
                List<ShipComponent> authored = value?.Items ?? new();
                _authoredComponentTypes = new();
                foreach (ShipComponent component in authored)
                    _authoredComponentTypes.Add(component.GetType());

                // Legacy flat values can appear before or after the equipment block.
                foreach (ShipComponent component in _components)
                    if (!_authoredComponentTypes.Contains(component.GetType()))
                        authored.Add(component);
                _components = authored;
                _hardpoints = value?.Hardpoints?.ToMounts();
            }
        }

        [PersistableMember(Name = nameof(ShieldStrength))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads legacy fighter equipment."
        )]
        private int LegacyShieldStrength
        {
            get => ShieldStrength;
            set
            {
                if (!HasAuthoredComponent<ShieldGenerator>())
                    ShieldStrength = value;
            }
        }

        [PersistableMember(Name = nameof(Hyperdrive))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads legacy fighter equipment."
        )]
        private int LegacyHyperdrive
        {
            get => Hyperdrive;
            set
            {
                if (!HasAuthoredComponent<Hyperdrive>())
                    Hyperdrive = value;
            }
        }

        [PersistableMember(Name = nameof(BackupHyperdrive))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads legacy fighter equipment."
        )]
        private int LegacyBackupHyperdrive
        {
            get => BackupHyperdrive;
            set
            {
                if (!HasAuthoredComponent<Hyperdrive>())
                    BackupHyperdrive = value;
            }
        }

        [PersistableMember(Name = nameof(SublightSpeed))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads legacy fighter equipment."
        )]
        private int LegacySublightSpeed
        {
            get => SublightSpeed;
            set
            {
                if (!HasAuthoredComponent<SublightEngine>())
                    SublightSpeed = value;
            }
        }

        [PersistableMember(Name = nameof(Agility))]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads legacy fighter equipment."
        )]
        private int LegacyAgility
        {
            get => Agility;
            set
            {
                if (!HasAuthoredComponent<SublightEngine>())
                    Agility = value;
            }
        }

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

        [PersistableIgnore]
        public int ShieldStrength
        {
            get => GetComponent<ShieldGenerator>()?.TotalCapacity ?? 0;
            set => GetOrAddComponent<ShieldGenerator>().Capacity = value;
        }

        [PersistableIgnore]
        public int Hyperdrive
        {
            get => GetHyperdrive(0)?.Rating ?? 0;
            set => SetHyperdriveRating(0, value);
        }

        [PersistableIgnore]
        public int BackupHyperdrive
        {
            get => GetHyperdrive(1)?.Rating ?? 0;
            set => SetHyperdriveRating(1, value);
        }

        /// <summary>
        /// Gets or sets the number of hyperdrive systems that can be disabled in combat.
        /// An omitted count provides one system when the travel rating is positive.
        /// </summary>
        [PersistableIgnore]
        public int HyperdriveCount
        {
            get => _hyperdriveCount ?? (Hyperdrive > 0 ? 1 : 0);
            set => _hyperdriveCount = value;
        }

        [PersistableIgnore]
        public int SublightSpeed
        {
            get => GetComponent<SublightEngine>()?.SublightSpeed ?? 0;
            set => GetOrAddComponent<SublightEngine>().SublightSpeed = value;
        }

        [PersistableIgnore]
        public int Agility
        {
            get => GetComponent<SublightEngine>()?.Maneuverability ?? 0;
            set => GetOrAddComponent<SublightEngine>().Maneuverability = value;
        }

        [PersistableIgnore]
        public int LaserCannon
        {
            get =>
                _hardpoints == null
                    ? _laserCannon
                    : GetWeaponStrength(HardpointWeaponType.LaserCannon);
            set => _laserCannon = value;
        }

        [PersistableMember(Name = nameof(LaserCannon))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Reads legacy fighter ratings.")]
        private int? LegacyLaserCannon
        {
            get => _hardpoints == null ? _laserCannon : null;
            set => _laserCannon = value.GetValueOrDefault();
        }

        [PersistableIgnore]
        public int IonCannon
        {
            get =>
                _hardpoints == null ? _ionCannon : GetWeaponStrength(HardpointWeaponType.IonCannon);
            set => _ionCannon = value;
        }

        [PersistableMember(Name = nameof(IonCannon))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Reads legacy fighter ratings.")]
        private int? LegacyIonCannon
        {
            get => _hardpoints == null ? _ionCannon : null;
            set => _ionCannon = value.GetValueOrDefault();
        }

        [PersistableIgnore]
        public int Torpedoes
        {
            get =>
                _hardpoints == null
                    ? _torpedoes
                    : GetWeaponStrength(HardpointWeaponType.TorpedoLauncher);
            set => _torpedoes = value;
        }

        [PersistableMember(Name = nameof(Torpedoes))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Reads legacy fighter ratings.")]
        private int? LegacyTorpedoes
        {
            get => _hardpoints == null ? _torpedoes : null;
            set => _torpedoes = value.GetValueOrDefault();
        }

        [PersistableIgnore]
        public int LaserRange
        {
            get =>
                _hardpoints == null ? _laserRange : GetWeaponRange(HardpointWeaponType.LaserCannon);
            set => _laserRange = value;
        }

        [PersistableMember(Name = nameof(LaserRange))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Reads legacy fighter ratings.")]
        private int? LegacyLaserRange
        {
            get => _hardpoints == null ? _laserRange : null;
            set => _laserRange = value.GetValueOrDefault();
        }

        [PersistableIgnore]
        public int IonRange
        {
            get => _hardpoints == null ? _ionRange : GetWeaponRange(HardpointWeaponType.IonCannon);
            set => _ionRange = value;
        }

        [PersistableMember(Name = nameof(IonRange))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Reads legacy fighter ratings.")]
        private int? LegacyIonRange
        {
            get => _hardpoints == null ? _ionRange : null;
            set => _ionRange = value.GetValueOrDefault();
        }

        [PersistableIgnore]
        public int TorpedoRange
        {
            get =>
                _hardpoints == null
                    ? _torpedoRange
                    : GetWeaponRange(HardpointWeaponType.TorpedoLauncher);
            set => _torpedoRange = value;
        }

        [PersistableMember(Name = nameof(TorpedoRange))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Reads legacy fighter ratings.")]
        private int? LegacyTorpedoRange
        {
            get => _hardpoints == null ? _torpedoRange : null;
            set => _torpedoRange = value.GetValueOrDefault();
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
        /// Supplies a fighter's backup travel rating when an older record omitted it.
        /// </summary>
        /// <param name="rating">The fallback rating from the unit template.</param>
        internal void MigrateBackupHyperdrive(int rating)
        {
            if (rating != 0 && !HasAuthoredComponent<Hyperdrive>() && GetHyperdrive(1) == null)
                BackupHyperdrive = rating;
        }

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

        private bool HasAuthoredComponent<T>() =>
            _authoredComponentTypes?.Contains(typeof(T)) == true;

        private T GetComponent<T>()
            where T : ShipComponent => (T)_components.Find(component => component is T);

        private T GetOrAddComponent<T>()
            where T : ShipComponent, new()
        {
            T component = GetComponent<T>();
            if (component == null)
            {
                component = new T();
                _components.Add(component);
            }
            return component;
        }

        private Hyperdrive GetHyperdrive(int slot)
        {
            foreach (ShipComponent component in _components)
                if (component is Hyperdrive drive && slot-- == 0)
                    return drive;
            return null;
        }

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
            copy.Sprites = Sprites?.CreateCopy();
            copy.TacticalFormationSlot = TacticalFormationSlot;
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
            copy.FormationPriority = FormationPriority;
            copy.MaxSquadronSize = MaxSquadronSize;
            copy.CurrentSquadronSize = CurrentSquadronSize;
            copy.NextReplacementTick = NextReplacementTick;
            copy.ReplacementIntervalTicks = ReplacementIntervalTicks;
            copy.DetectionRating = DetectionRating;
            copy.Bombardment = Bombardment;
            copy._hyperdriveCount = _hyperdriveCount;
            copy._hardpoints = _hardpoints?.ConvertAll(mount => (Hardpoint)mount.CreateCopy());
            copy._components = _components.ConvertAll(component => component.CreateCopy());
            copy._authoredComponentTypes =
                _authoredComponentTypes == null ? null : new(_authoredComponentTypes);
            copy._laserCannon = _laserCannon;
            copy._ionCannon = _ionCannon;
            copy._torpedoes = _torpedoes;
            copy._laserRange = _laserRange;
            copy._ionRange = _ionRange;
            copy._torpedoRange = _torpedoRange;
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
        /// Reads deprecated role lists using their established ordering, combining generic
        /// fighters with multirole designs.
        /// </summary>
        /// <param name="roles">The role names or numeric values from an older definition.</param>
        /// <returns>The highest-priority role, or null for an empty list.</returns>
        public static StarfighterRole? ReadLegacyRole(IEnumerable<string> roles)
        {
            int priority = int.MaxValue;
            foreach (string role in roles)
            {
                int candidate = role?.Trim() switch
                {
                    "Fighter" or "0" => 0,
                    "Interceptor" or "1" => 1,
                    "Multirole" or "2" => 2,
                    "Bomber" or "3" => 3,
                    "HeavyAssault" or "4" => 4,
                    _ => throw new ArgumentException($"Unknown starfighter role '{role}'."),
                };
                priority = Math.Min(priority, candidate);
            }
            return priority == int.MaxValue ? null
                : priority == 0 ? StarfighterRole.Multirole
                : (StarfighterRole)priority;
        }

        /// <summary>
        /// Orders the design by an explicit priority or its assigned combat role.
        /// </summary>
        /// <returns>The formation priority, with unclassified designs ordered last.</returns>
        public int GetFormationPriority()
        {
            if (FormationPriority.HasValue)
                return FormationPriority.Value;
            StarfighterRole? role = Role;
            return role.HasValue ? (int)role.Value : int.MaxValue;
        }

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
        public int PresentationIndex { get; set; }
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
                PresentationIndex = PresentationIndex,
                NearImages = NearImages == null ? null : new(NearImages),
                MiddleImages = MiddleImages == null ? null : new(MiddleImages),
                FarImages = FarImages == null ? null : new(FarImages),
            };
    }
}
