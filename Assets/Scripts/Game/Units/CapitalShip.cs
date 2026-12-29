using System;
using System.Collections.Generic;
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
        public string ManufacturingDestinationID { get; set; }
        public long ManufacturingQueueSequence { get; set; }
        public int ConstructionCost { get; set; }
        public int MaintenanceCost { get; set; }
        public bool IsAutoscrapRequested { get; set; }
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

        /// <summary>
        /// Whether hull points need restoring.
        /// </summary>
        internal bool HasHullDamage => CurrentHullStrength < MaxHullStrength;

        /// <summary>
        /// Whether any installed part or weapon mount still needs a repair roll.
        /// </summary>
        internal bool HasDamagedComponents =>
            Components.Items.Exists(component => component.NeedsRepair)
            || Components.Hardpoints.Exists(mount => mount.NeedsRepair);

        /// <summary>
        /// Whether the hull or any installed component still needs repairs.
        /// </summary>
        internal bool NeedsRepair => HasHullDamage || HasDamagedComponents;

        [PersistableIgnore]
        public ShipModel Model { get; set; }

        public ComponentBounds Bounds { get; set; }

        public MovementCollision MovementCollision { get; set; }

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

        [PersistableMember(Name = nameof(Components))]
        internal ShipComponentCollection Components { get; private set; } = new();

        internal SublightEngine SublightEngine
        {
            get => GetFirstComponent<SublightEngine>();
            set => SetFirstComponent(value);
        }

        internal ShieldGenerator ShieldGenerator
        {
            get => GetFirstComponent<ShieldGenerator>();
            set => SetFirstComponent(value);
        }

        internal StarfighterBay StarfighterBay
        {
            get => GetFirstComponent<StarfighterBay>();
            set => SetFirstComponent(value);
        }

        internal GravityWellGenerator GravityWellGenerator
        {
            get => GetFirstComponent<GravityWellGenerator>();
            set => SetFirstComponent(value);
        }

        internal IReadOnlyList<Hyperdrive> Hyperdrives
        {
            get => Array.AsReadOnly(Components.GetDriveSlots());
            set
            {
                Hyperdrive[] drives = value?.ToArray();
                Components.Items.RemoveAll(component => component is Hyperdrive);
                if (drives != null)
                    foreach (Hyperdrive drive in drives)
                        Components.Items.Add(drive ?? new Hyperdrive());
            }
        }

        internal int HyperdriveSlotCount => Components.Items.Count(part => part is Hyperdrive);

        private int? _maneuverability;

        // Capacity Info.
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
        private int? _sectorSuppression;
        private PlanetSector _suppressionSector;

        /// <summary>
        /// Whether this ship can destroy planets.
        /// </summary>
        public bool CanDestroyPlanets { get; set; }

        public Superlaser Superlaser { get; set; }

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

        [PersistableIgnore(OnRead = true)]
        public int MaxShieldStrength
        {
            get =>
                Components
                    .Items.OfType<ShieldGenerator>()
                    .Where(generator => generator.IsOperational)
                    .Sum(generator => generator.Capacity.GetValueOrDefault());
            set
            {
                if (ShieldGenerator is { } generator)
                    generator.Capacity = value;
                else if (value != 0)
                    ShieldGenerator = new ShieldGenerator { Capacity = value };
            }
        }

        [PersistableIgnore(OnRead = true)]
        public int ShieldRechargeRate
        {
            get =>
                Components
                    .Items.OfType<ShieldGenerator>()
                    .Where(generator => generator.IsOperational)
                    .Sum(generator => generator.RechargeRate.GetValueOrDefault());
            set
            {
                if (ShieldGenerator is { } generator)
                    generator.RechargeRate = value;
                else if (value != 0)
                    ShieldGenerator = new ShieldGenerator { RechargeRate = value };
            }
        }

        [PersistableIgnore(OnRead = true)]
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

        internal float EffectiveSublightSpeed =>
            Components.GetSublightSpeed(MaximumVelocity?.Z ?? 0);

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

        public int Maneuverability
        {
            get => _maneuverability ?? 0;
            set => _maneuverability = value;
        }

        [PersistableIgnore(OnRead = true)]
        public int StarfighterCapacity
        {
            get =>
                Components
                    .Items.OfType<StarfighterBay>()
                    .Where(bay => bay.IsOperational)
                    .Sum(bay => bay.Capacity);
            set
            {
                if (StarfighterBay is { } bay)
                    bay.Capacity = value;
                else if (value != 0)
                    StarfighterBay = new StarfighterBay { Capacity = value };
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

        [PersistableIgnore(OnRead = true)]
        public bool HasGravityWell
        {
            get =>
                Components.Items.Exists(component =>
                    component is GravityWellGenerator { IsOperational: true }
                );
            set
            {
                if (!value)
                    GravityWellGenerator = null;
                else if (GravityWellGenerator == null)
                    GravityWellGenerator = new GravityWellGenerator();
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
        /// Reads a drive rating in ship order.
        /// </summary>
        /// <param name="index">The drive index.</param>
        /// <returns>The rating, or zero when the slot is empty.</returns>
        internal int GetHyperdriveRating(int index) => Components.GetDrive(index)?.Rating ?? 0;

        /// <summary>
        /// Gets installed non-weapon equipment in its authored order.
        /// </summary>
        /// <returns>The installed non-weapon components.</returns>
        public IReadOnlyList<ShipComponent> GetComponents() => Components.Items;

        /// <summary>
        /// Enumerates installed systems and hardpoints in their authored order.
        /// </summary>
        /// <returns>The components that belong to this ship.</returns>
        internal IEnumerable<ShipComponent> GetInstalledComponents() =>
            Components.EnumerateComponents();

        /// <summary>
        /// Finds the first installed component of a given type.
        /// </summary>
        /// <typeparam name="T">The requested component type.</typeparam>
        /// <returns>The first matching component, when present.</returns>
        private T GetFirstComponent<T>()
            where T : ShipComponent
        {
            foreach (ShipComponent component in Components.Items)
                if (component is T match)
                    return match;
            return null;
        }

        /// <summary>
        /// Replaces the first installed component without changing its position.
        /// </summary>
        /// <typeparam name="T">The updated component type.</typeparam>
        /// <param name="replacement">The replacement component, or null to clear that component type.</param>
        private void SetFirstComponent<T>(T replacement)
            where T : ShipComponent
        {
            if (replacement == null)
            {
                Components.Items.RemoveAll(component => component is T);
                return;
            }

            int index = Components.Items.FindIndex(component => component is T);
            if (index >= 0)
                Components.Items[index] = replacement;
            else
                Components.Items.Add(replacement);
        }

        /// <summary>
        /// Stores a drive without changing the order of existing equipment.
        /// </summary>
        /// <param name="index">The drive index.</param>
        /// <param name="drive">The installed drive.</param>
        private void SetHyperdrive(int index, Hyperdrive drive)
        {
            int slot = 0;
            for (int componentIndex = 0; componentIndex < Components.Items.Count; componentIndex++)
                if (Components.Items[componentIndex] is Hyperdrive && slot++ == index)
                {
                    Components.Items[componentIndex] = drive;
                    return;
                }

            for (; slot < index; slot++)
                Components.Items.Add(new Hyperdrive());
            Components.Items.Add(drive);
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
            foreach (var (_, bank) in Components.EnumerateWeaponBanks(arc))
                if (bank.WeaponType == weapon)
                    strength += bank.VolleyDamage;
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
            foreach (var (_, bank) in Components.EnumerateWeaponBanks())
                if (bank.WeaponType == weapon)
                    range = Math.Max(range, (int)bank.Range);
            return range;
        }

        /// <summary>
        /// Returns the ship's surviving installed hyperdrive rating.
        /// </summary>
        /// <returns>The rating of the first usable drive, or zero when all drives are unavailable.</returns>
        public int GetOperationalHyperdrive() =>
            Components.GetHyperdriveRating(operationalOnly: true);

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
            copy.Model = Model?.CreateCopy();
            copy.Bounds = Bounds?.CreateCopy();
            copy.MovementCollision = MovementCollision?.CreateCopy();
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
            copy.Maneuverability = Maneuverability;
            copy.RegimentCapacity = RegimentCapacity;
            copy.Roles = new List<CapitalShipRole>(Roles);
            copy.WeaponRecharge = WeaponRecharge;
            copy.Bombardment = Bombardment;
            ((IManufacturable)this).CopyManufacturingStateTo(copy);
            copy.RefinedMaterialProgress = RefinedMaterialProgress;
            copy.ProductionCapacity = ProductionCapacity;
            copy.ProductionCapacityUsed = ProductionCapacityUsed;
            copy.KdyPool = KdyPool;
            copy.LnrPool = LnrPool;
            copy.Movement = Movement?.CreateCopy();
            copy.CanDestroyPlanets = CanDestroyPlanets;
            copy.Superlaser = Superlaser?.CreateCopy();
            copy.SectorSuppression = SectorSuppression;
            copy.DetectionRating = DetectionRating;
            copy.Components = Components.CreateCopy();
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
        /// Enumerates units aboard this ship, excluding reservations for future arrivals.
        /// </summary>
        /// <typeparam name="T">The type of passenger to include.</typeparam>
        /// <param name="includeDisabled">Include inactive passengers when resolving a loss.</param>
        /// <returns>Embarked units in ship order.</returns>
        internal IEnumerable<T> GetEmbarkedUnits<T>(bool includeDisabled = false)
            where T : class, IMovable =>
            GetChildren<T>(includeDisabled: includeDisabled)
                .Where(unit => unit.IsAtAssignedContainer());

        /// <summary>
        /// Counts the officers, regiments and special forces aboard the ship.
        /// </summary>
        /// <returns>The number of embarked personnel units.</returns>
        internal int GetEmbarkedPersonnelCount() =>
            GetEmbarkedUnits<IMovable>()
                .Count(unit => unit is Officer or Regiment or SpecialForces);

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
        public IReadOnlyList<Hardpoint> GetHardpoints() => Components.Hardpoints.ToArray();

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
        public int GetWeaponStrength() => GetWeaponStrength(operationalOnly: false);

        /// <summary>
        /// Totals the three primary weapon ratings for the selected readiness calculation.
        /// </summary>
        /// <param name="operationalOnly">Whether to exclude disabled mounts.</param>
        /// <returns>The combined weapon ratings.</returns>
        private int GetWeaponStrength(bool operationalOnly)
        {
            var totals = GetPrimaryWeaponTotals(operationalOnly);
            return totals.Turbolasers + totals.IonCannons + totals.LaserCannons;
        }

        /// <summary>
        /// Accumulates bank damage in authored order before truncating each weapon type per arc.
        /// </summary>
        internal struct PrimaryBattery
        {
            private double _turbolasers;
            private double _ionCannons;
            private double _laserCannons;

            public int Turbolasers => (int)_turbolasers;
            public int IonCannons => (int)_ionCannons;
            public int LaserCannons => (int)_laserCannons;

            /// <summary>
            /// Accumulates the volley of one primary weapon bank.
            /// </summary>
            /// <param name="bank">The next bank facing this direction.</param>
            internal void Add(WeaponBank bank)
            {
                switch (bank.WeaponType)
                {
                    case HardpointWeaponType.Turbolaser:
                        _turbolasers += bank.VolleyDamage;
                        break;
                    case HardpointWeaponType.IonCannon:
                        _ionCannons += bank.VolleyDamage;
                        break;
                    case HardpointWeaponType.LaserCannon:
                        _laserCannons += bank.VolleyDamage;
                        break;
                }
            }
        }

        /// <summary>
        /// Reads all primary ratings in a single pass over the current mounts.
        /// </summary>
        /// <param name="batteries">Scratch storage indexed by the four tactical arcs.</param>
        /// <param name="operationalOnly">Whether to skip disabled mounts.</param>
        internal void ReadPrimaryBatteries(Span<PrimaryBattery> batteries, bool operationalOnly)
        {
            batteries.Clear();
            foreach (
                var (mount, bank) in Components.EnumerateWeaponBanks(
                    operationalOnly: operationalOnly
                )
            )
                batteries[(int)mount.BatteryArc].Add(bank);
        }

        /// <summary>
        /// Totals the independently truncated primary ratings across all arcs.
        /// </summary>
        /// <param name="operationalOnly">Whether to skip disabled mounts.</param>
        /// <returns>Turbolaser, ion cannon and laser cannon totals.</returns>
        internal (int Turbolasers, int IonCannons, int LaserCannons) GetPrimaryWeaponTotals(
            bool operationalOnly
        )
        {
            Span<PrimaryBattery> batteries = stackalloc PrimaryBattery[4];
            ReadPrimaryBatteries(batteries, operationalOnly);
            int turbolasers = 0,
                ionCannons = 0,
                laserCannons = 0;
            foreach (var battery in batteries)
            {
                turbolasers += battery.Turbolasers;
                ionCannons += battery.IonCannons;
                laserCannons += battery.LaserCannons;
            }
            return (turbolasers, ionCannons, laserCannons);
        }

        /// <summary>
        /// Returns the mounted weapon rating across all directions.
        /// </summary>
        /// <param name="weapon">The installed weapon type.</param>
        /// <returns>The sum of the rounded directional strength values.</returns>
        public int GetWeaponStrength(HardpointWeaponType weapon) =>
            GetWeaponStrength(weapon, operationalOnly: false);

        /// <summary>
        /// Totals the ship's weapon ratings by their derived arcs.
        /// </summary>
        /// <param name="weapon">The installed weapon type.</param>
        /// <param name="operationalOnly">Whether to exclude disabled mounts.</param>
        /// <returns>The sum of the rounded directional strength values.</returns>
        internal int GetWeaponStrength(HardpointWeaponType weapon, bool operationalOnly)
        {
            Span<double> strengths = stackalloc double[4];
            strengths.Clear();
            foreach (
                (Hardpoint mount, WeaponBank bank) in Components.EnumerateWeaponBanks(
                    operationalOnly: operationalOnly
                )
            )
                if (bank.WeaponType == weapon)
                    strengths[(int)mount.BatteryArc] += bank.VolleyDamage;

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
            if (!this.IsAtAssignedContainer())
                return 0;

            if (MaxHullStrength > 0 && CurrentHullStrength <= 0)
                return 0;

            return CalculateCombatValue(CurrentHullStrength, operationalOnly: true);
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
        public int CalculateCombatValue(int hullStrength) =>
            CalculateCombatValue(hullStrength, operationalOnly: false);

        /// <summary>
        /// Returns the combat value of the installed equipment at full hull and component health.
        /// </summary>
        /// <returns>The undamaged combat value.</returns>
        public int GetUndamagedCombatValue() =>
            CalculateCombatValue(
                MaxHullStrength,
                operationalOnly: false,
                includeDisabledShields: true
            );

        /// <summary>
        /// Calculates ship value from durability and the weapon ratings for the requested readiness.
        /// </summary>
        /// <param name="hullStrength">The remaining hull strength used for the estimate.</param>
        /// <param name="operationalOnly">Whether to exclude disabled mounts.</param>
        /// <param name="includeDisabledShields">Whether to count disabled shield generators.</param>
        /// <returns>The calculated value.</returns>
        private int CalculateCombatValue(
            int hullStrength,
            bool operationalOnly,
            bool includeDisabledShields = false
        )
        {
            if (MaxHullStrength > 0 && hullStrength <= 0)
                return 0;

            int attackStrength = GetWeaponStrength(operationalOnly);
            long shields = includeDisabledShields
                ? Components
                    .Items.OfType<ShieldGenerator>()
                    .Sum(generator => (long)generator.Capacity.GetValueOrDefault())
                : MaxShieldStrength;
            long durability = Math.Max(0L, hullStrength) + Math.Max(0L, shields);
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
        /// Returns true if this ship has hull or installed-component damage that can be repaired.
        /// </summary>
        /// <returns>True if the hull or an installed component has not fully recovered.</returns>
        public bool IsDamaged() => NeedsRepair;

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
