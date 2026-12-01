using System;
using System.Collections.Generic;
using Rebellion.Game.Encyclopedia;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Represents the different types of buildings available in the game.
    /// </summary>
    public enum BuildingType
    {
        None,
        Mine,
        Refinery,
        Shipyard,
        TrainingFacility,
        ConstructionFacility,
        Defense,
        Weapon,
        Headquarters,
    }

    /// <summary>
    /// Defines how a planetary defense weapon applies damage after depleting ship shields.
    /// </summary>
    public enum DefenseWeaponEffect
    {
        HullDamage,
        ShieldDamage,
    }

    /// <summary>
    /// Stores the progress and ready point for a single building output.
    /// </summary>
    [PersistableObject]
    public sealed class ProductionCycle
    {
        public double Progress { get; set; }
        public bool PointReady { get; set; }
    }

    /// <summary>
    /// Represents a building in the game, implementing both IManufacturable and IMovable interfaces.
    /// </summary>
    public class Building : LeafNode, IManufacturable, IMovable, IEncyclopediaSource
    {
        [PersistableIgnore]
        [PersistableMember(Name = "ProductionType")]
        private ManufacturingType _legacyProductionType;

        public static IReadOnlyList<ManufacturingType> SupportedProductionTypes { get; } =
            Array.AsReadOnly(
                new[]
                {
                    ManufacturingType.Ship,
                    ManufacturingType.Building,
                    ManufacturingType.Troop,
                }
            );

        public string EncyclopediaImagePath { get; set; }
        public List<EncyclopediaEntryStat> EncyclopediaStats { get; set; }
        public string EncyclopediaDescription { get; set; }

        // Construction Info.
        public int ConstructionCost { get; set; }
        public int MaintenanceCost { get; set; }
        public int BaseBuildSpeed { get; set; }
        public List<string> ManufacturingFactionInstanceIDs { get; set; }
        public int ResearchOrder { get; set; }
        public int ResearchDifficulty { get; set; }

        // Building Info.
        public BuildingType BuildingType { get; set; }
        public int ProcessRate { get; set; }
        public Dictionary<ManufacturingType, int> ProductionRates { get; set; }
        public int Bombardment { get; set; }
        public int WeaponStrength { get; set; }
        public int ShieldStrength { get; set; }
        public int WeaponPower { get; set; }
        public DefenseWeaponEffect DefenseWeaponEffect { get; set; }
        public bool IsDetectionBlocker { get; set; }
        public List<string> ProtectedUnitTypeIDs { get; set; }
        public int ProductionModifier { get; set; }
        public List<string> Upgrades { get; set; }

        // Manufacturing Info.
        public string ProducerOwnerID { get; set; }
        public string ProducerPlanetID { get; set; }
        public long ManufacturingQueueSequence { get; set; }
        public int ManufacturingProgress { get; set; } = 0;
        public ManufacturingStatus ManufacturingStatus { get; set; } = ManufacturingStatus.Building;

        public Dictionary<ManufacturingType, ProductionCycle> ProductionCycles { get; set; }
        public double ProductionCycleProgress { get; set; }
        public int ProductionCycleDuration { get; set; }
        public bool ProductionPointReady { get; set; }
        public bool ProductionInputReserved { get; set; }
        public int ResourceMaintenanceAllocation { get; set; }
        public bool ResourceStartupCyclePending { get; set; } = true;

        // Movement Info.
        public MovementState Movement { get; set; }

        /// <summary>
        /// Creates a building with the default state used for gameplay and deserialization.
        /// </summary>
        public Building()
            : this(initializeDefaultState: true) { }

        /// <summary>
        /// Creates a building with optional defaults before copied state is populated.
        /// </summary>
        /// <param name="initializeDefaultState">Whether to initialize fresh state instead of leaving it for the copy pipeline.</param>
        private Building(bool initializeDefaultState)
        {
            if (!initializeDefaultState)
                return;

            EncyclopediaStats = new List<EncyclopediaEntryStat>();
            ProtectedUnitTypeIDs = new List<string>();
            Upgrades = new List<string>();
        }

        /// <summary>
        /// Creates a building for copying, retaining default state for derived factory callers.
        /// </summary>
        /// <returns>The created node copy.</returns>
        protected override BaseSceneNode CreateNodeCopy() =>
            GetType() == typeof(Building)
                ? new Building(initializeDefaultState: false)
                : new Building();

        /// <summary>
        /// Copies building state into an empty destination.
        /// </summary>
        /// <param name="destination">The destination.</param>
        protected override void CopyStateTo(BaseSceneNode destination)
        {
            base.CopyStateTo(destination);
            Building copy = (Building)destination;
            ((IEncyclopediaSource)this).CopyEncyclopediaStateTo(copy);
            copy.ConstructionCost = ConstructionCost;
            copy.MaintenanceCost = MaintenanceCost;
            copy.BaseBuildSpeed = BaseBuildSpeed;
            copy.ManufacturingFactionInstanceIDs =
                ManufacturingFactionInstanceIDs == null
                    ? null
                    : new List<string>(ManufacturingFactionInstanceIDs);
            copy.ResearchOrder = ResearchOrder;
            copy.ResearchDifficulty = ResearchDifficulty;
            copy.BuildingType = BuildingType;
            copy.ProcessRate = ProcessRate;
            copy.ProductionRates =
                ProductionRates == null
                    ? null
                    : new Dictionary<ManufacturingType, int>(ProductionRates);
            copy.Bombardment = Bombardment;
            copy.WeaponStrength = WeaponStrength;
            copy.ShieldStrength = ShieldStrength;
            copy.WeaponPower = WeaponPower;
            copy.DefenseWeaponEffect = DefenseWeaponEffect;
            copy.IsDetectionBlocker = IsDetectionBlocker;
            copy.ProtectedUnitTypeIDs =
                ProtectedUnitTypeIDs == null
                    ? new List<string>()
                    : new List<string>(ProtectedUnitTypeIDs);
            copy.ProductionModifier = ProductionModifier;
            copy.Upgrades = Upgrades == null ? new List<string>() : new List<string>(Upgrades);
            copy.ProducerOwnerID = ProducerOwnerID;
            copy.ProducerPlanetID = ProducerPlanetID;
            copy.ManufacturingQueueSequence = ManufacturingQueueSequence;
            copy.ManufacturingProgress = ManufacturingProgress;
            copy.ManufacturingStatus = ManufacturingStatus;
            copy._legacyProductionType = _legacyProductionType;
            if (ProductionCycles != null)
            {
                copy.ProductionCycles = new Dictionary<ManufacturingType, ProductionCycle>(
                    ProductionCycles.Count
                );
                foreach (var entry in ProductionCycles)
                    copy.ProductionCycles.Add(
                        entry.Key,
                        new ProductionCycle
                        {
                            Progress = entry.Value.Progress,
                            PointReady = entry.Value.PointReady,
                        }
                    );
            }
            copy.ProductionCycleProgress = ProductionCycleProgress;
            copy.ProductionCycleDuration = ProductionCycleDuration;
            copy.ProductionPointReady = ProductionPointReady;
            copy.ProductionInputReserved = ProductionInputReserved;
            copy.ResourceMaintenanceAllocation = ResourceMaintenanceAllocation;
            copy.ResourceStartupCyclePending = ResourceStartupCyclePending;
            copy.Movement = Movement?.CreateCopy();
        }

        /// <summary>
        /// Returns the building's type.
        /// </summary>
        /// <returns>The building's type.</returns>
        public BuildingType GetBuildingType()
        {
            return BuildingType;
        }

        /// <summary>
        /// Returns the process rate for this facility's building category.
        /// </summary>
        /// <returns>The process rate of the building.</returns>
        public int GetProcessRate()
        {
            ManufacturingType type = GetCategoryProductionType(BuildingType);
            return type == ManufacturingType.None ? ProcessRate : GetProductionRate(type);
        }

        /// <summary>
        /// Determines whether this building can be replaced by the specified upgrade.
        /// </summary>
        /// <param name="upgrade">The proposed replacement building.</param>
        /// <returns>True when the replacement is an authored upgrade for this building.</returns>
        public bool CanUpgradeTo(Building upgrade)
        {
            return upgrade != null && Upgrades?.Contains(upgrade.TypeID) == true;
        }

        /// <summary>
        /// Returns whether this building participates in planetary defense.
        /// </summary>
        /// <returns>True for defense and weapon facilities.</returns>
        public bool IsDefenseFacility()
        {
            return BuildingType is BuildingType.Defense or BuildingType.Weapon;
        }

        /// <summary>
        /// Returns whether this building generates shields that protect its planet.
        /// </summary>
        /// <returns>True when the building supplies planetary shield strength.</returns>
        public bool IsPlanetaryShieldGenerator()
        {
            return BuildingType == BuildingType.Defense && ShieldStrength > 0;
        }

        /// <summary>
        /// Returns whether this building protects specific authored unit types.
        /// </summary>
        /// <returns>True when at least one protected unit type is configured.</returns>
        public bool IsUnitShieldGenerator()
        {
            return ProtectedUnitTypeIDs?.Count > 0;
        }

        /// <summary>
        /// Returns whether this building generates either planetary or unit-specific shields.
        /// </summary>
        /// <returns>True when the building provides either form of shield protection.</returns>
        public bool IsShieldGenerator()
        {
            return IsPlanetaryShieldGenerator() || IsUnitShieldGenerator();
        }

        /// <summary>
        /// Gets the production output associated with a facility's category.
        /// </summary>
        /// <param name="buildingType">The building category.</param>
        /// <returns>The matching manufacturing output, or none for non-manufacturing buildings.</returns>
        public static ManufacturingType GetCategoryProductionType(BuildingType buildingType)
        {
            return buildingType switch
            {
                BuildingType.ConstructionFacility => ManufacturingType.Building,
                BuildingType.Shipyard => ManufacturingType.Ship,
                BuildingType.TrainingFacility => ManufacturingType.Troop,
                _ => ManufacturingType.None,
            };
        }

        /// <summary>
        /// Gets the cycle length configured for one production output.
        /// </summary>
        /// <param name="type">The production output.</param>
        /// <returns>The configured cycle length, or zero when the output is absent.</returns>
        public int GetProductionRate(ManufacturingType type) =>
            ProductionRates?.TryGetValue(type, out int rate) == true ? rate : 0;

        /// <summary>
        /// Gets the configured cycle length when this facility can advance the specified queue.
        /// </summary>
        /// <param name="type">The production output.</param>
        /// <returns>The positive cycle length or zero for an inactive output.</returns>
        public int GetOperationalProductionRate(ManufacturingType type) =>
            IsEnabled && ManufacturingStatus == ManufacturingStatus.Complete && Movement == null
                ? Math.Max(0, GetProductionRate(type))
                : 0;

        /// <summary>
        /// Returns whether this facility supplies an output outside its building category.
        /// </summary>
        /// <returns>True when an additional output has a positive production rate.</returns>
        internal bool HasAdditionalProductionOutputs()
        {
            if (ProductionRates == null)
                return false;

            ManufacturingType categoryOutput = GetCategoryProductionType(BuildingType);
            foreach (var output in ProductionRates)
                if (output.Key != categoryOutput && output.Value > 0)
                    return true;

            return false;
        }

        /// <summary>
        /// Returns the combined nominal output of this facility's production queues.
        /// </summary>
        /// <returns>The number of production points per tick at the base speed.</returns>
        public double GetProductionThroughput()
        {
            double throughput = 0;
            if (ProductionRates != null)
                foreach (int rate in ProductionRates.Values)
                    if (rate > 0)
                        throughput += 1d / rate;
            return throughput;
        }

        /// <summary>
        /// Retrieves the saved cycle for an output, optionally starting a new cycle.
        /// </summary>
        /// <param name="type">The production output.</param>
        /// <param name="create">Whether to create a missing cycle.</param>
        /// <returns>The cycle or null when no cycle has been started.</returns>
        public ProductionCycle GetProductionCycle(ManufacturingType type, bool create = false)
        {
            if (ProductionCycles?.TryGetValue(type, out ProductionCycle cycle) == true)
                return cycle;
            if (!create)
                return null;

            ProductionCycles ??= new Dictionary<ManufacturingType, ProductionCycle>();
            cycle = new ProductionCycle();
            ProductionCycles.Add(type, cycle);
            return cycle;
        }

        /// <summary>
        /// Converts a saved single-output facility's rate and in-progress cycle.
        /// </summary>
        internal void RestoreLegacyProduction()
        {
            if (_legacyProductionType == ManufacturingType.None || ProductionRates != null)
                return;

            ProductionRates = new Dictionary<ManufacturingType, int>
            {
                [_legacyProductionType] = ProcessRate,
            };
            if (ProductionCycleProgress != 0 || ProductionPointReady)
            {
                ProductionCycle cycle = GetProductionCycle(_legacyProductionType, create: true);
                cycle.Progress = ProductionCycleProgress;
                cycle.PointReady = ProductionPointReady;
            }
            _legacyProductionType = ManufacturingType.None;
            ProcessRate = 0;
            ProductionCycleProgress = 0;
            ProductionPointReady = false;
        }

        /// <summary>
        /// Returns this node's manufacturing type.
        /// </summary>
        /// <returns>ManufacturingType.Building</returns>
        public ManufacturingType GetManufacturingType()
        {
            return ManufacturingType.Building;
        }

        /// <summary>
        /// Returns this unit's manufacturing status.
        /// </summary>
        /// <returns>The manufacturing status.</returns>
        public ManufacturingStatus GetManufacturingStatus()
        {
            return ManufacturingStatus;
        }

        /// <summary>
        /// Sets the manufacturing status of the building.
        /// </summary>
        /// <param name="manufacturingStatus">The manufacturing status to set.</param>
        /// <exception cref="InvalidOperationException">Thrown when the requested status would reverse the manufacturing lifecycle.</exception>
        public void SetManufacturingStatus(ManufacturingStatus manufacturingStatus)
        {
            if (
                (
                    ManufacturingStatus == ManufacturingStatus.Delivering
                    && manufacturingStatus == ManufacturingStatus.Building
                )
                || (
                    ManufacturingStatus == ManufacturingStatus.Complete
                    && manufacturingStatus != ManufacturingStatus.Complete
                )
            )
            {
                throw new InvalidOperationException(
                    $"Invalid manufacturing status transition from '{ManufacturingStatus}' to '{manufacturingStatus}'."
                );
            }
            ManufacturingStatus = manufacturingStatus;
        }

        /// <summary>
        /// Returns this building's ability to move.
        /// </summary>
        /// <returns>True if the building is not in transit; otherwise, false.</returns>
        public bool IsMovable()
        {
            return Movement == null;
        }
    }
}
