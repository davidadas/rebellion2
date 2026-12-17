using System;
using System.Collections.Generic;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;
using Intel = Rebellion.Game.FogOfWar.PlanetIntelligenceCategory;

namespace Rebellion.Game.FogOfWar
{
    [Flags]
    public enum PlanetIntelligenceCategory
    {
        None = 0,
        Planet = 1 << 0,
        CapitalShips = 1 << 1,
        Starfighters = 1 << 2,
        GroundForces = 1 << 3,
        Buildings = 1 << 4,
        Officers = 1 << 5,
        Missions = 1 << 6,
        Manufacturing = 1 << 7,
        PlanetControl = 1 << 8,
        PlanetResources = 1 << 9,
        Regiments = 1 << 10,
        SpecialForces = 1 << 11,
        PlanetaryDefenses = 1 << 12,
        ProductionFacilities = 1 << 13,
        Fleets = 1 << 14,
        PlanetMilitaryProduction =
            Planet | CapitalShips | Starfighters | Buildings | Manufacturing | Regiments,
        All =
            Planet
            | CapitalShips
            | Starfighters
            | GroundForces
            | Buildings
            | Officers
            | Missions
            | Manufacturing
            | PlanetControl
            | PlanetResources
            | Regiments
            | SpecialForces
            | PlanetaryDefenses
            | ProductionFacilities
            | Fleets,
    }

    /// <summary>
    /// Stores the last known state of an observed planet.
    /// </summary>
    [PersistableObject]
    public class PlanetSnapshot
    {
        // Planet State.
        [PersistableMember(Name = nameof(TickCaptured))]
        private int _tickCaptured;

        [PersistableMember(Name = nameof(FullyObservedAtTick))]
        private int? _fullyObservedAtTick;

        [PersistableMember(Name = nameof(FleetsObservedAtTick))]
        private int _fleetsObservedAtTick = -1;

        [PersistableMember(Name = nameof(OwnerInstanceID))]
        private string _ownerInstanceId;

        [PersistableMember(Name = nameof(IsColonized))]
        private bool _isColonized;

        [PersistableMember(Name = nameof(IsInUprising))]
        private bool _isInUprising;

        [PersistableMember(Name = nameof(IsDestroyed))]
        private bool _isDestroyed;

        [PersistableMember(Name = nameof(IsHeadquarters))]
        private bool _isHeadquarters;

        [PersistableMember(Name = nameof(NumRawResourceNodes))]
        private int _numRawResourceNodes;

        [PersistableMember(Name = nameof(EnergyCapacity))]
        private int _energyCapacity;

        [PersistableMember(Name = nameof(AllocatedEnergy))]
        private int _allocatedEnergy;

        // Popular Support.
        [PersistableMember(Name = nameof(PopularSupport))]
        private Dictionary<string, int> _popularSupport;

        // Visible Entities.
        [PersistableMember(Name = nameof(Officers))]
        private List<Officer> _officers;

        [PersistableMember(Name = nameof(Fleets))]
        private List<Fleet> _fleets;

        [PersistableMember(Name = nameof(Regiments))]
        private List<Regiment> _regiments;

        [PersistableMember(Name = nameof(SpecialForces))]
        private List<SpecialForces> _specialForces;

        [PersistableMember(Name = nameof(Buildings))]
        private List<Building> _buildings;

        [PersistableMember(Name = nameof(Starfighters))]
        private List<Starfighter> _starfighters;

        [PersistableMember(Name = nameof(EspionageRaidMovementGroups))]
        private Dictionary<string, string> _espionageRaidMovementGroups;

        [PersistableMember(Name = nameof(Missions))]
        private List<Mission> _missions;

        // Intelligence categories revealed by espionage, informants, and other sources.
        [PersistableMember(Name = nameof(RevealedCategories))]
        private PlanetIntelligenceCategory _revealedCategories;

        // Manufacturing Intelligence.
        [PersistableMember(Name = nameof(HasManufacturingIntelligence))]
        private bool _hasManufacturingIntelligence;

        [PersistableMember(Name = nameof(ManufacturingQueueItems))]
        private List<IManufacturable> _manufacturingQueueItems;

        [PersistableIgnore]
        public int TickCaptured
        {
            get => _tickCaptured;
            set => _tickCaptured = value;
        }

        /// <summary>
        /// Gets or sets the tick of the last planet-wide observation, or -1 when none is known.
        /// Snapshots without this field retain their saved observation time.
        /// </summary>
        [PersistableIgnore]
        public int FullyObservedAtTick
        {
            get => _fullyObservedAtTick ?? _tickCaptured;
            set => _fullyObservedAtTick = value;
        }

        /// <summary>
        /// Gets or sets the tick when the complete fleet presence was last observed, or -1 when unknown.
        /// </summary>
        [PersistableIgnore]
        public int FleetsObservedAtTick
        {
            get => _fleetsObservedAtTick;
            set => _fleetsObservedAtTick = value;
        }

        [PersistableIgnore]
        public string OwnerInstanceID
        {
            get => _ownerInstanceId;
            set => _ownerInstanceId = value;
        }

        [PersistableIgnore]
        public bool IsColonized
        {
            get => _isColonized;
            set => _isColonized = value;
        }

        [PersistableIgnore]
        public bool IsInUprising
        {
            get => _isInUprising;
            set => _isInUprising = value;
        }

        [PersistableIgnore]
        public bool IsDestroyed
        {
            get => _isDestroyed;
            set => _isDestroyed = value;
        }

        [PersistableIgnore]
        public bool IsHeadquarters
        {
            get => _isHeadquarters;
            set => _isHeadquarters = value;
        }

        [PersistableIgnore]
        public int NumRawResourceNodes
        {
            get => _numRawResourceNodes;
            set => _numRawResourceNodes = value;
        }

        [PersistableIgnore]
        public int EnergyCapacity
        {
            get => _energyCapacity;
            set => _energyCapacity = value;
        }

        [PersistableIgnore]
        public int AllocatedEnergy
        {
            get => _allocatedEnergy;
            set => _allocatedEnergy = value;
        }

        [PersistableIgnore]
        public Dictionary<string, int> PopularSupport
        {
            get => _popularSupport;
            set => _popularSupport = value;
        }

        [PersistableIgnore]
        public List<Officer> Officers
        {
            get => _officers;
            set => _officers = value;
        }

        [PersistableIgnore]
        public List<Fleet> Fleets
        {
            get => _fleets;
            set => _fleets = value;
        }

        [PersistableIgnore]
        public List<Regiment> Regiments
        {
            get => _regiments;
            set => _regiments = value;
        }

        [PersistableIgnore]
        public List<SpecialForces> SpecialForces
        {
            get => _specialForces;
            set => _specialForces = value;
        }

        [PersistableIgnore]
        public List<Building> Buildings
        {
            get => _buildings;
            set => _buildings = value;
        }

        [PersistableIgnore]
        public List<Starfighter> Starfighters
        {
            get => _starfighters;
            set => _starfighters = value;
        }

        [PersistableIgnore]
        public Dictionary<string, string> EspionageRaidMovementGroups
        {
            get => _espionageRaidMovementGroups;
            set => _espionageRaidMovementGroups = value;
        }

        [PersistableIgnore]
        public List<Mission> Missions
        {
            get => _missions;
            set => _missions = value;
        }

        [PersistableIgnore]
        public PlanetIntelligenceCategory RevealedCategories
        {
            get => _revealedCategories;
            set => _revealedCategories = value;
        }

        [PersistableIgnore]
        public bool HasManufacturingIntelligence
        {
            get => _hasManufacturingIntelligence;
            set => _hasManufacturingIntelligence = value;
        }

        [PersistableIgnore]
        public List<IManufacturable> ManufacturingQueueItems
        {
            get => _manufacturingQueueItems;
            set => _manufacturingQueueItems = value;
        }

        /// <summary>
        /// Default constructor.
        /// </summary>
        public PlanetSnapshot()
        {
            _popularSupport = new Dictionary<string, int>();
            _officers = new List<Officer>();
            _fleets = new List<Fleet>();
            _regiments = new List<Regiment>();
            _specialForces = new List<SpecialForces>();
            _buildings = new List<Building>();
            _starfighters = new List<Starfighter>();
            _espionageRaidMovementGroups = new Dictionary<string, string>();
            _missions = new List<Mission>();
            _manufacturingQueueItems = new List<IManufacturable>();
        }

        /// <summary>
        /// Checks whether recorded intelligence covers every requested category.
        /// </summary>
        /// <param name="categories">The required categories.</param>
        /// <returns>True when all required information is known.</returns>
        public bool HasIntelligence(Intel categories) =>
            ExpandCategories(RevealedCategories).HasFlag(categories);

        /// <summary>
        /// Expands category coverage without changing stored values.
        /// </summary>
        /// <param name="categories">The categories to interpret.</param>
        /// <returns>The categories and the information they cover.</returns>
        internal static Intel ExpandCategories(Intel categories)
        {
            const Intel troops = Intel.Regiments | Intel.SpecialForces;
            if (categories.HasFlag(Intel.GroundForces) || categories.HasFlag(troops))
                categories |= Intel.GroundForces | troops;
            if (categories.HasFlag(Intel.Buildings))
                categories |= Intel.PlanetaryDefenses | Intel.ProductionFacilities;
            if (categories.HasFlag(Intel.Planet))
                categories |= Intel.PlanetControl | Intel.PlanetResources;
            return categories;
        }
    }
}
