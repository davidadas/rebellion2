using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Mathematics;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Galaxy
{
    /// <summary>
    /// Identifies a numeric planet property exposed to data-defined comparisons and changes.
    /// </summary>
    public enum PlanetStat
    {
        RawResourceNodes,

        EnergyCapacity,
    }

    /// <summary>
    /// Identifies the concrete kind of planet change recorded for message and reaction routing.
    /// </summary>
    public enum PlanetChangeCategory
    {
        Energy,
        EnergyAllocated,
        Loyalty,
        ProductionModifier,
        RawMaterial,
        RawMaterialAllocated,
        Smuggling,
        TroopWithdrawPercent,
        TroopSurplus,
        TroopRequired,
        ControlUprising,
    }

    /// <summary>
    /// Represents a planet in the game. A planet is a scene node that can contain fleets,
    /// officers, regiments, missions, and buildings. It also has a popular support rating,
    /// which is a measure of how much the planet's population supports a given faction.
    /// </summary>
    public class Planet : ContainerNode, IEncyclopediaSource
    {
        private const int _maximumPopularSupport = 100;

        // Planet Properties.
        public bool IsColonized { get; set; }

        public int PlanetDataId { get; set; }

        public int NumRawResourceNodes { get; set; }
        public int EnergyCapacity { get; set; }
        public int AllocatedEnergy { get; set; }
        public int PositionX { get; set; }
        public int PositionY { get; set; }

        // Planet Asset Info.
        public string PlanetIconPath { get; set; }

        /// <summary>
        /// The image of this planet displayed in space combat.
        /// </summary>
        public string SpaceCombatImagePath { get; set; }
        public string EncyclopediaImagePath { get; set; }
        public List<EncyclopediaEntryStat> EncyclopediaStats { get; set; } =
            new List<EncyclopediaEntryStat>();
        public string EncyclopediaDescription { get; set; }

        // Planet Status.
        [PersistableIgnore]
        public bool IsUnexploredView { get; set; }
        public bool IsDestroyed { get; set; }
        public bool IsHeadquarters { get; set; }

        // Uprising Status.
        public bool IsInUprising { get; set; }
        public int NextUprisingSupportDriftTick { get; set; }
        public int NextUprisingIncidentTick { get; set; }
        public int NextUprisingClearTick { get; set; }
        public int UprisingSupportDriftTimerOrder { get; set; }
        public int UprisingIncidentTimerOrder { get; set; }
        public int UprisingClearTimerOrder { get; set; }
        public int NextUprisingTimerOrder { get; set; }

        // Periodic Support Status.
        public int NextBlockadeSupportShiftTick { get; set; }
        public int BlockadeSupportShiftIntervalTicks { get; set; }

        // Popular Support.
        [PersistableMember(Name = nameof(PopularSupport))]
        private Dictionary<string, int> _popularSupport = new Dictionary<string, int>();

        // Child Nodes.
        [PersistableMember(Name = "Fleets")]
        private List<Fleet> _fleets = new List<Fleet>();

        [PersistableMember(Name = "Officers")]
        private List<Officer> _officers = new List<Officer>();

        [PersistableMember(Name = "Regiments")]
        private List<Regiment> _regiments = new List<Regiment>();

        [PersistableMember(Name = "SpecialForces")]
        private List<SpecialForces> _specialForces = new List<SpecialForces>();

        [PersistableMember(Name = "Starfighters")]
        private List<Starfighter> _starfighters = new List<Starfighter>();

        /// <summary>
        /// Gets the direct fleet collection for orbital queries without copying it.
        /// The view includes disabled children and must not be retained across scene mutations.
        /// </summary>
        internal IReadOnlyList<Fleet> DirectOrbitalFleets => _fleets;

        /// <summary>
        /// Gets the direct fighter collection for orbital queries without copying it.
        /// The view includes disabled children and must not be retained across scene mutations.
        /// </summary>
        internal IReadOnlyList<Starfighter> DirectOrbitalStarfighters => _starfighters;

        [PersistableMember(Name = "Missions")]
        private List<Mission> _missions = new List<Mission>();

        [PersistableMember(Name = "Buildings")]
        private List<Building> _buildings = new List<Building>();

        /// <summary>
        /// Gets the direct building collection, including disabled buildings, for synchronous observation.
        /// </summary>
        internal IReadOnlyList<Building> DirectBuildings =>
            GetType() == typeof(Planet) ? _buildings : GetChildren<Building>(includeDisabled: true);

        // Manufacturing Status.
        [PersistableMember(Name = "ReservedManufacturingTypes")]
        private List<ManufacturingType> _reservedManufacturingTypes = new List<ManufacturingType>();

        [PersistableMember(Name = "ManufacturingDestinations")]
        private Dictionary<ManufacturingType, string> _manufacturingDestinations = new();

        [PersistableIgnore]
        public Dictionary<ManufacturingType, List<IManufacturable>> ManufacturingQueue
        {
            get;
            internal set;
        } = new Dictionary<ManufacturingType, List<IManufacturable>>();

        // Visitor Status.
        [PersistableMember(Name = nameof(VisitingFactionIDs))]
        private List<string> _visitingFactionIds = new List<string>();

        [PersistableIgnore]
        public Dictionary<string, int> PopularSupport
        {
            get => _popularSupport;
            set => _popularSupport = value;
        }

        [PersistableIgnore]
        public List<string> VisitingFactionIDs
        {
            get => _visitingFactionIds;
            set => _visitingFactionIds = value;
        }

        /// <summary>
        /// Default constructor used for deserialization.
        /// </summary>
        public Planet() { }

        /// <summary>
        /// Creates an empty planet copy.
        /// </summary>
        /// <returns>An empty planet.</returns>
        protected override BaseSceneNode CreateNodeCopy() => new Planet();

        /// <summary>
        /// Copies planet state into an empty destination.
        /// </summary>
        /// <param name="destination">The destination node.</param>
        protected override void CopyStateTo(BaseSceneNode destination)
        {
            Planet copy = (Planet)destination;
            CopyPlanetStateTo(copy);
            copy.PopularSupport = new Dictionary<string, int>(PopularSupport);
            copy.ManufacturingQueue = ManufacturingQueue.Keys.ToDictionary(
                type => type,
                _ => new List<IManufacturable>()
            );
            copy.VisitingFactionIDs = new List<string>(VisitingFactionIDs);
        }

        /// <summary>
        /// Creates a detached planet for a projection that supplies its own political and unit data.
        /// </summary>
        /// <returns>The planet containing shared state and empty projection collections.</returns>
        internal Planet CreateProjection()
        {
            Planet projection = new Planet();
            CopyPlanetStateTo(projection);
            return projection;
        }

        /// <summary>
        /// Copies the state shared by full copies and empty projections.
        /// </summary>
        /// <param name="copy">The detached destination planet.</param>
        private void CopyPlanetStateTo(Planet copy)
        {
            base.CopyStateTo(copy);
            copy.IsColonized = IsColonized;
            copy.PlanetDataId = PlanetDataId;
            copy.NumRawResourceNodes = NumRawResourceNodes;
            copy.EnergyCapacity = EnergyCapacity;
            copy.AllocatedEnergy = AllocatedEnergy;
            copy.PositionX = PositionX;
            copy.PositionY = PositionY;
            copy.PlanetIconPath = PlanetIconPath;
            copy.SpaceCombatImagePath = SpaceCombatImagePath;
            ((IEncyclopediaSource)this).CopyEncyclopediaStateTo(copy);
            copy.IsUnexploredView = IsUnexploredView;
            copy.IsDestroyed = IsDestroyed;
            copy.IsHeadquarters = IsHeadquarters;
            copy.IsInUprising = IsInUprising;
            copy.NextUprisingSupportDriftTick = NextUprisingSupportDriftTick;
            copy.NextUprisingIncidentTick = NextUprisingIncidentTick;
            copy.NextUprisingClearTick = NextUprisingClearTick;
            copy.UprisingSupportDriftTimerOrder = UprisingSupportDriftTimerOrder;
            copy.UprisingIncidentTimerOrder = UprisingIncidentTimerOrder;
            copy.UprisingClearTimerOrder = UprisingClearTimerOrder;
            copy.NextUprisingTimerOrder = NextUprisingTimerOrder;
            copy.NextBlockadeSupportShiftTick = NextBlockadeSupportShiftTick;
            copy.BlockadeSupportShiftIntervalTicks = BlockadeSupportShiftIntervalTicks;
            copy._manufacturingDestinations = new Dictionary<ManufacturingType, string>(
                _manufacturingDestinations
            );
            copy._reservedManufacturingTypes.Clear();
            copy._reservedManufacturingTypes.AddRange(_reservedManufacturingTypes);
        }

        /// <summary>
        /// Attaches a copied child and preserves its manufacturing-queue membership.
        /// </summary>
        /// <param name="destination">The copied planet receiving the child.</param>
        /// <param name="sourceChild">The original child.</param>
        /// <param name="copiedChild">The copied child.</param>
        protected override void AttachCopiedChild(
            BaseSceneNode destination,
            ISceneNode sourceChild,
            ISceneNode copiedChild
        )
        {
            base.AttachCopiedChild(destination, sourceChild, copiedChild);
            if (
                sourceChild is not IManufacturable source
                || copiedChild is not IManufacturable copy
            )
                return;

            Planet copiedPlanet = (Planet)destination;
            foreach (
                KeyValuePair<ManufacturingType, List<IManufacturable>> queue in ManufacturingQueue
            )
            {
                if (queue.Value.Contains(source))
                    copiedPlanet.ManufacturingQueue[queue.Key].Add(copy);
            }
        }

        /// <summary>
        /// Returns whether the planet has a living civilian population.
        /// </summary>
        /// <returns>True when the planet is colonized and intact.</returns>
        public bool IsPopulated()
        {
            return !IsDestroyed && IsColonized;
        }

        /// <summary>
        /// Starts a fresh uprising and clears prior timer state.
        /// </summary>
        public void BeginUprising()
        {
            if (IsDestroyed || IsInUprising)
                return;

            IsInUprising = true;
            ResetUprisingTimers();
        }

        /// <summary>
        /// Ends an uprising and clears its scheduled timer state.
        /// </summary>
        public void EndUprising()
        {
            IsInUprising = false;
            ResetUprisingTimers();
        }

        /// <summary>
        /// Clears a destroyed planet's control, population, and scheduled planetary activity.
        /// Registered planets must be removed from their faction's ownership index first.
        /// </summary>
        internal void ClearDestroyedControl()
        {
            if (!IsDestroyed)
                return;

            SetOwnerInstanceID(null);
            IsColonized = false;
            IsHeadquarters = false;
            EndUprising();
            NextBlockadeSupportShiftTick = 0;
            BlockadeSupportShiftIntervalTicks = 0;
        }

        /// <summary>
        /// Clears all scheduled uprising ticks and their ordering state.
        /// </summary>
        private void ResetUprisingTimers()
        {
            NextUprisingSupportDriftTick = 0;
            NextUprisingIncidentTick = 0;
            NextUprisingClearTick = 0;
            UprisingSupportDriftTimerOrder = 0;
            UprisingIncidentTimerOrder = 0;
            UprisingClearTimerOrder = 0;
            NextUprisingTimerOrder = 0;
        }

        /// <summary>
        /// Gets the total energy capacity for this planet.
        /// Each facility uses 1 energy; this caps how many facilities can exist.
        /// </summary>
        /// <returns>Maximum number of energy units available.</returns>
        public int GetEnergyCapacity()
        {
            return EnergyCapacity;
        }

        /// <summary>
        /// Reads the explicit planet property identified by the supplied authored vocabulary.
        /// </summary>
        /// <param name="stat">The planet property to read.</param>
        /// <returns>The current stored value of the selected property.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the stat is unsupported.</exception>
        public int GetStatValue(PlanetStat stat) =>
            stat switch
            {
                PlanetStat.RawResourceNodes => NumRawResourceNodes,
                PlanetStat.EnergyCapacity => EnergyCapacity,
                _ => throw new ArgumentOutOfRangeException(nameof(stat), stat, null),
            };

        /// <summary>
        /// Gets the number of energy units currently consumed by facilities on this planet.
        /// </summary>
        /// <returns>Number of energy units in use.</returns>
        public int GetEnergyUsed()
        {
            return GetChildren<Building>().Count;
        }

        /// <summary>
        /// Gets the remaining energy available for new facilities.
        /// </summary>
        /// <param name="releasedBuildingCount">The number of buildings the order would remove from this planet.</param>
        /// <returns>Remaining energy units, or zero when the planet is destroyed.</returns>
        public int GetAvailableEnergy(int releasedBuildingCount = 0)
        {
            return IsDestroyed
                ? 0
                : Math.Max(0, EnergyCapacity - GetEnergyUsed() + releasedBuildingCount);
        }

        /// <summary>
        /// Gets the total number of raw resource nodes available on the planet.
        /// This represents the maximum number of resources that can be utilized.
        /// </summary>
        /// <returns>The total number of raw resource nodes.</returns>
        public int GetRawResourceNodes()
        {
            return NumRawResourceNodes;
        }

        /// <summary>
        /// Gets the number of raw resource nodes without any mine assigned.
        /// </summary>
        /// <returns>The number of unmined raw resource nodes, or zero when destroyed.</returns>
        public int GetUnminedResourceNodeCount()
        {
            if (IsDestroyed)
                return 0;

            return Math.Max(
                0,
                GetRawResourceNodes() - GetTotalBuildingTypeCount(BuildingType.Mine)
            );
        }

        /// <summary>
        /// Gets the total number of mined resource nodes, capped by the raw resource node count.
        /// This reflects the effective number of resource nodes that can be mined based on mining buildings.
        /// </summary>
        /// <returns>The total number of mined resource nodes, limited by the raw node count.</returns>
        public int GetRawMinedResources()
        {
            int mineCount = GetTotalBuildingTypeCount(BuildingType.Mine);
            return Math.Min(NumRawResourceNodes, mineCount);
        }

        /// <summary>
        /// Gets the number of mined resources counting only completed, stationary mines.
        /// </summary>
        /// <returns>The number of active mined resources, capped by resource nodes.</returns>
        public int GetActiveMinedResources()
        {
            int mineCount = GetBuildingTypeCount(BuildingType.Mine);
            return Math.Min(NumRawResourceNodes, mineCount);
        }

        /// <summary>
        /// Gets the total refinement capacity based on available refinery buildings.
        /// This represents the maximum number of resources that can be refined.
        /// </summary>
        /// <returns>The total refinement capacity.</returns>
        public int GetRawRefinementCapacity()
        {
            return GetTotalBuildingTypeCount(BuildingType.Refinery);
        }

        /// <summary>
        /// Gets the refinement capacity counting only completed, stationary refineries.
        /// </summary>
        /// <returns>The number of active refineries.</returns>
        public int GetActiveRefinementCapacity()
        {
            return GetBuildingTypeCount(BuildingType.Refinery);
        }

        /// <summary>
        /// Returns the popular support for a faction on the planet.
        /// </summary>
        /// <param name="factionInstanceId">The instance ID of the faction.</param>
        /// <returns>The popular support for the faction.</returns>
        public int GetPopularSupport(string factionInstanceId)
        {
            return PopularSupport.TryGetValue(factionInstanceId, out int support) ? support : 0;
        }

        /// <summary>
        /// Returns the planet's popular support that is not aligned with the faction.
        /// </summary>
        /// <param name="factionInstanceId">The instance ID of the faction.</param>
        /// <returns>The opposing popular support value.</returns>
        public int GetOpposingPopularSupport(string factionInstanceId)
        {
            return _maximumPopularSupport - GetPopularSupport(factionInstanceId);
        }

        /// <summary>
        /// Resolves control from stationary regiment owners before falling back to popular support.
        /// </summary>
        /// <param name="factions">Campaign factions in order.</param>
        /// <param name="supportRules">The configured control threshold.</param>
        /// <param name="regimentOwners">The distinct owners of completed stationary regiments.</param>
        /// <param name="projectedSupport">The support values to evaluate for a mission forecast.</param>
        /// <returns>The controlling faction, or null when control is contested or unsupported.</returns>
        internal Faction ResolveController(
            IReadOnlyList<Faction> factions,
            GameConfig.SupportShiftConfig supportRules,
            IReadOnlyList<string> regimentOwners,
            IReadOnlyDictionary<string, int> projectedSupport = null
        )
        {
            return ResolveController(
                factions,
                supportRules,
                regimentOwners.Count,
                regimentOwners.Count == 1 ? regimentOwners[0] : null,
                projectedSupport
            );
        }

        /// <summary>
        /// Resolves control from an assessed regiment-owner count without allocating owner lists.
        /// </summary>
        /// <param name="factions">Campaign factions in order.</param>
        /// <param name="supportRules">The configured control threshold.</param>
        /// <param name="regimentOwnerCount">The number of distinct active regiment owners.</param>
        /// <param name="soleRegimentOwner">The regiment owner when exactly one is present.</param>
        /// <param name="projectedSupport">The support values to evaluate for a mission forecast.</param>
        /// <returns>The controlling faction, or null when control is contested or unsupported.</returns>
        internal Faction ResolveController(
            IReadOnlyList<Faction> factions,
            GameConfig.SupportShiftConfig supportRules,
            int regimentOwnerCount,
            string soleRegimentOwner,
            IReadOnlyDictionary<string, int> projectedSupport = null
        )
        {
            if (IsDestroyed)
                return null;

            if (regimentOwnerCount == 1)
                return factions.FirstOrDefault(faction => faction.InstanceID == soleRegimentOwner)
                    ?? throw new SceneNodeNotFoundException(soleRegimentOwner);
            if (regimentOwnerCount > 1)
                return null;

            if (!IsPopulated())
                return null;

            int threshold = supportRules.OwnershipTransferThreshold;
            Faction controller = null;
            int highestSupport = threshold;
            IReadOnlyDictionary<string, int> supportByFaction = projectedSupport ?? PopularSupport;
            foreach (Faction faction in factions)
            {
                int support = supportByFaction.GetValueOrDefault(faction.InstanceID);
                if (support >= threshold && (controller == null || support > highestSupport))
                {
                    controller = faction;
                    highestSupport = support;
                }
            }
            return controller;
        }

        /// <summary>
        /// Applies a signed shift to the supplied support values using this planet's suppression.
        /// </summary>
        /// <param name="support">The live or projected support values to update.</param>
        /// <param name="faction">The faction whose support changes.</param>
        /// <param name="shift">The signed support adjustment.</param>
        /// <param name="factions">The campaign factions in their established order.</param>
        /// <param name="supportRules">The rules for resistance in a suppressed sector.</param>
        /// <returns>Whether any support value changed.</returns>
        internal bool ApplyPopularSupportShift(
            Dictionary<string, int> support,
            Faction faction,
            int shift,
            IReadOnlyList<Faction> factions,
            GameConfig.SupportShiftConfig supportRules
        )
        {
            if (faction == null || shift == 0 || !IsPopulated())
                return false;

            SupportChange direction = shift > 0 ? SupportChange.Increase : SupportChange.Decrease;
            if (
                faction.Settings.SupportResistance == direction
                && GetParentOfType<PlanetSector>()?.GetSectorSuppressionDivisor() > 1
                && supportRules.WeakSupportPenaltyDivisor > 1
            )
                shift /= supportRules.WeakSupportPenaltyDivisor;

            int currentSupport = support.GetValueOrDefault(faction.InstanceID);
            int newSupport = Math.Clamp(IntegerMath.SaturatingAdd(currentSupport, shift), 0, 100);
            if (newSupport == currentSupport)
                return false;
            if (shift > 0)
                return SetPopularSupport(support, faction.InstanceID, newSupport);

            Faction opponent = factions.FirstOrDefault(candidate =>
                candidate.InstanceID != faction.InstanceID
            );
            return opponent == null
                ? SetPopularSupport(support, faction.InstanceID, newSupport)
                : SetPopularSupport(support, opponent.InstanceID, 100 - newSupport);
        }

        /// <summary>
        /// Calculates the controlling faction's required stationary garrison from support and uprising state.
        /// </summary>
        /// <param name="faction">The faction whose garrison requirement is evaluated.</param>
        /// <param name="config">The configured support threshold, divisor, and uprising multiplier.</param>
        /// <param name="popularSupport">The assumed support percentage, or null to use current support.</param>
        /// <returns>The required regiment count.</returns>
        internal int GetGarrisonRequirement(
            Faction faction,
            GameConfig.GarrisonConfig config,
            int? popularSupport = null
        )
        {
            int garrison = GetNormalGarrisonRequirement(faction, config, popularSupport);
            return IsInUprising ? garrison * config.UprisingMultiplier : garrison;
        }

        /// <summary>
        /// Calculates the garrison needed after an uprising is subdued.
        /// </summary>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="config">The garrison rules.</param>
        /// <param name="popularSupport">The assumed support, or null to use current support.</param>
        /// <returns>The required regiments without the uprising multiplier.</returns>
        internal int GetNormalGarrisonRequirement(
            Faction faction,
            GameConfig.GarrisonConfig config,
            int? popularSupport = null
        )
        {
            if (!IsPopulated())
                return 0;

            int support = popularSupport ?? GetPopularSupport(faction.InstanceID);
            if (support >= config.SupportThreshold)
                return 0;
            int garrison = (int)
                Math.Ceiling((config.SupportThreshold - support) / (double)config.GarrisonDivisor);
            PlanetSector sector = GetParentOfType<PlanetSector>();
            garrison /= sector?.GetSectorSuppressionDivisor(faction.InstanceID) ?? 1;
            return garrison;
        }

        /// <summary>
        /// Counts stationary, completed regiments that suppress uprisings.
        /// </summary>
        /// <param name="config">The uprising rules.</param>
        /// <returns>The suppression contributed by the garrison.</returns>
        internal int GetUprisingSuppression(GameConfig.UprisingConfig config)
        {
            int suppression = 0;
            foreach (Regiment regiment in _regiments)
            {
                if (regiment.SuppressesUprisings(config))
                    suppression++;
            }
            return suppression;
        }

        /// <summary>
        /// Calculates the deterministic incident-score contribution from support, garrison, and missions.
        /// </summary>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="config">The configured support threshold and garrison divisor.</param>
        /// <param name="support">The controlling faction's support before the incident.</param>
        /// <param name="troops">The controlling faction's active regiment count.</param>
        /// <param name="missionAdjustment">The signed adjustment from active mission teams.</param>
        /// <param name="suppression">The garrison's uprising suppression.</param>
        /// <returns>The incident score before dice are added.</returns>
        internal long GetUprisingIncidentBaseScore(
            Faction faction,
            GameConfig.GarrisonConfig config,
            int support,
            int troops,
            int missionAdjustment,
            int suppression
        )
        {
            int threshold =
                support >= config.SupportThreshold
                    ? 0
                    : (int)
                        Math.Ceiling(
                            (config.SupportThreshold - support) / (double)config.GarrisonDivisor
                        );
            int multiplier =
                faction.Settings.UprisingResistance > 1
                && GetParentOfType<PlanetSector>()?.GetSectorSuppressionDivisor(faction.InstanceID)
                    > 1
                    ? faction.Settings.UprisingResistance
                    : 1;
            return (long)threshold - (long)multiplier * troops + missionAdjustment - suppression;
        }

        /// <summary>
        /// Sets the popular support for a faction on the planet.
        /// </summary>
        /// <param name="factionInstanceId">The instance ID of the faction.</param>
        /// <param name="support">The new level of support for the faction.</param>
        public void SetPopularSupport(string factionInstanceId, int support) =>
            SetPopularSupport(PopularSupport, factionInstanceId, support);

        /// <summary>
        /// Updates support values and redistributes any excess above the total cap.
        /// </summary>
        /// <param name="values">The support values to update.</param>
        /// <param name="factionInstanceId">The faction receiving the requested support.</param>
        /// <param name="support">The requested percentage.</param>
        /// <returns>Whether any support value changed.</returns>
        private static bool SetPopularSupport(
            Dictionary<string, int> values,
            string factionInstanceId,
            int support
        )
        {
            int boundedSupport = Math.Clamp(support, 0, _maximumPopularSupport);
            int currentSupport = values.GetValueOrDefault(factionInstanceId);
            int supportDifference = boundedSupport - currentSupport;
            int overage = values.Values.Sum() + supportDifference - _maximumPopularSupport;
            if (overage > 0)
                ShiftFactionSupport(values, factionInstanceId, overage);
            values[factionInstanceId] = boundedSupport;
            return supportDifference != 0 || overage > 0;
        }

        /// <summary>
        /// Sets popular support fully to one faction.
        /// </summary>
        /// <param name="factionInstanceId">The instance ID of the faction.</param>
        public void SetFullPopularSupport(string factionInstanceId)
        {
            SetPopularSupport(factionInstanceId, 100);
        }

        /// <summary>
        /// Reduces other factions' support to make room for a support increase.
        /// </summary>
        /// <param name="values">The support percentages to rebalance.</param>
        /// <param name="excludedFactionId">The faction ID to exclude from reduction.</param>
        /// <param name="overage">The amount of support to reduce from other factions.</param>
        private static void ShiftFactionSupport(
            Dictionary<string, int> values,
            string excludedFactionId,
            int overage
        )
        {
            foreach (
                KeyValuePair<string, int> supportByFaction in values
                    .Where(kvp => kvp.Key != excludedFactionId)
                    .OrderByDescending(kvp => kvp.Value)
                    .ThenBy(kvp => kvp.Key, StringComparer.Ordinal)
                    .ToList()
            )
            {
                if (overage <= 0)
                    break;

                int reduction = Math.Min(overage, supportByFaction.Value);
                values[supportByFaction.Key] -= reduction;
                overage -= reduction;
            }
        }

        /// <summary>
        /// Gets the position of the planet as a Point.
        /// </summary>
        /// <returns>A Point representing the planet's position.</returns>
        public Point GetPosition()
        {
            return new Point(PositionX, PositionY);
        }

        /// <summary>
        /// Calculates the raw Euclidean distance to a position.
        /// </summary>
        /// <param name="targetPosition">The target position.</param>
        /// <returns>Raw Euclidean distance.</returns>
        public double GetRawDistanceTo(Point targetPosition)
        {
            int dx = PositionX - targetPosition.X;
            int dy = PositionY - targetPosition.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// Calculates the raw Euclidean distance to another planet.
        /// </summary>
        /// <param name="targetPlanet">The target planet.</param>
        /// <returns>Raw Euclidean distance.</returns>
        public double GetRawDistanceTo(Planet targetPlanet)
        {
            return GetRawDistanceTo(targetPlanet.GetPosition());
        }

        /// <summary>
        /// Returns the path to the planet's icon asset.
        /// This is used by the UI to load and display the correct icon for the planet.
        /// </summary>
        /// <returns>The path to the planet's icon asset.</returns>
        public string GetPlanetIconPath()
        {
            return PlanetIconPath;
        }

        /// <summary>
        /// Calculates the combined production rate for a specific manufacturing type.
        /// </summary>
        /// <param name="manufacturingType">The manufacturing type to calculate the rate for.</param>
        /// <returns>The combined production rate.</returns>
        private double GetCombinedProductionRate(ManufacturingType manufacturingType)
        {
            return _buildings
                .Where(building =>
                    building.GetProductionType() == manufacturingType
                    && building.IsAtAssignedContainer()
                    && building.GetProcessRate() > 0
                )
                .Sum(building => 1.0 / building.GetProcessRate());
        }

        /// <summary>
        /// Calculates the production throughput for a given manufacturing type on a planet.
        /// </summary>
        /// <param name="type">The manufacturing type.</param>
        /// <returns>The calculated progress.</returns>
        public double GetProductionRate(ManufacturingType type)
        {
            return GetCombinedProductionRate(type);
        }

        /// <summary>
        /// Removes private production targets from a foreign projection or a lost system.
        /// </summary>
        internal void ClearManufacturingDestinations() => _manufacturingDestinations.Clear();

        /// <summary>
        /// Restores local delivery for idle managers whose selected target became invalid.
        /// </summary>
        /// <param name="targetId">The lost or blockaded target.</param>
        internal void ResetIdleManufacturingDestinations(string targetId)
        {
            if (_manufacturingDestinations.Count == 0 || string.IsNullOrEmpty(targetId))
                return;

            ResetIfIdle(ManufacturingType.Ship);
            ResetIfIdle(ManufacturingType.Building);
            ResetIfIdle(ManufacturingType.Troop);

            void ResetIfIdle(ManufacturingType type)
            {
                if (
                    GetManufacturingDestinationID(type) == targetId
                    && (!ManufacturingQueue.TryGetValue(type, out var items) || items.Count == 0)
                )
                    SetManufacturingDestinationID(type, null);
            }
        }

        /// <summary>
        /// Returns the lane's chosen delivery target even when no product is queued.
        /// </summary>
        /// <param name="type">The production lane.</param>
        /// <returns>The destination ID, or null for local delivery.</returns>
        public string GetManufacturingDestinationID(ManufacturingType type) =>
            _manufacturingDestinations.TryGetValue(type, out string id) ? id : null;

        /// <summary>
        /// Stores a delivery target or restores the producing system as the default.
        /// </summary>
        /// <param name="type">The production lane.</param>
        /// <param name="id">The target ID, or null to restore local delivery.</param>
        public void SetManufacturingDestinationID(ManufacturingType type, string id)
        {
            if (string.IsNullOrEmpty(id) || id == InstanceID)
                _manufacturingDestinations.Remove(type);
            else
                _manufacturingDestinations[type] = id;
        }

        /// <summary>
        /// Returns whether advisor automation may use a manufacturing lane on this planet.
        /// </summary>
        /// <param name="type">The manufacturing lane to inspect.</param>
        /// <returns>True when the lane is reserved for manual orders.</returns>
        public bool IsManufacturingReserved(ManufacturingType type)
        {
            return type != ManufacturingType.None && _reservedManufacturingTypes.Contains(type);
        }

        /// <summary>
        /// Sets whether a manufacturing lane is reserved for manual orders.
        /// </summary>
        /// <param name="type">The manufacturing lane to update.</param>
        /// <param name="reserved">Whether advisor automation must leave the lane available.</param>
        public void SetManufacturingReserved(ManufacturingType type, bool reserved)
        {
            if (type == ManufacturingType.None)
                throw new ArgumentOutOfRangeException(nameof(type));

            if (reserved)
            {
                if (!_reservedManufacturingTypes.Contains(type))
                    _reservedManufacturingTypes.Add(type);
            }
            else
            {
                _reservedManufacturingTypes.Remove(type);
            }
        }

        /// <summary>
        /// Gets the manufacturing queue for the planet.
        /// </summary>
        /// <returns>The manufacturing queue.</returns>
        public Dictionary<ManufacturingType, List<IManufacturable>> GetManufacturingQueue()
        {
            return ManufacturingQueue;
        }

        /// <summary>
        /// Adds a manufacturable unit to the manufacturing queue.
        /// </summary>
        /// <param name="manufacturable">The unit to be added to the manufacturing queue.</param>
        public void AddToManufacturingQueue(IManufacturable manufacturable)
        {
            ValidateManufacturable(manufacturable);
            ManufacturingType type = manufacturable.GetManufacturingType();

            if (!ManufacturingQueue.ContainsKey(type))
            {
                ManufacturingQueue.Add(type, new List<IManufacturable>());
            }

            // Don't call SetPosition - units in queue aren't built yet, position comes from parent planet when completed.
            long nextSequence =
                ManufacturingQueue[type]
                    .Select(item => item.ManufacturingQueueSequence)
                    .DefaultIfEmpty()
                    .Max() + 1;
            manufacturable.ManufacturingQueueSequence = nextSequence;
            ManufacturingQueue[type].Add(manufacturable);
        }

        /// <summary>
        /// Validates if a manufacturable can be added to the manufacturing queue.
        /// </summary>
        /// <param name="manufacturable">The manufacturable to validate.</param>
        private void ValidateManufacturable(IManufacturable manufacturable)
        {
            if (manufacturable is ISceneNode sceneNode && sceneNode.GetParent() == null)
            {
                throw new InvalidOperationException(
                    $"Unit {sceneNode.GetDisplayName()} must have a parent to be added to the manufacturing queue."
                );
            }

            if (this.OwnerInstanceID != manufacturable.OwnerInstanceID)
            {
                throw new SceneAccessException(manufacturable, this);
            }
        }

        /// <summary>
        /// Retrieves the count of idle production facilities for a specific manufacturing type.
        /// </summary>
        /// <param name="type">The manufacturing type.</param>
        /// <returns>The count of idle production facilities of the specified type.</returns>
        public int GetIdleManufacturingFacilities(ManufacturingType type)
        {
            if (
                ManufacturingQueue.TryGetValue(type, out List<IManufacturable> manufacturingQueue)
                && manufacturingQueue.Count > 0
            )
            {
                return 0;
            }

            return GetProductionFacilityCount(type);
        }

        /// <summary>
        /// Gets the count of completed production facilities for a manufacturing type.
        /// </summary>
        /// <param name="type">The manufacturing type.</param>
        /// <returns>The number of active production facilities.</returns>
        public int GetProductionFacilityCount(ManufacturingType type)
        {
            if (IsDestroyed)
                return 0;

            int count = 0;
            foreach (Building building in _buildings)
                if (IsActiveProductionFacility(building, type))
                    count++;
            return count;
        }

        /// <summary>
        /// Gets completed, stationary production facilities for a manufacturing type.
        /// </summary>
        /// <param name="type">The manufacturing type.</param>
        /// <returns>The active production facilities ordered by production cycle length.</returns>
        public List<Building> GetProductionFacilities(ManufacturingType type)
        {
            if (IsDestroyed)
                return new List<Building>();

            return _buildings
                .Where(building => IsActiveProductionFacility(building, type))
                .OrderBy(building => building.GetProcessRate())
                .ToList();
        }

        /// <summary>
        /// Determines whether a building currently supplies a production lane.
        /// </summary>
        /// <param name="building">The building to check.</param>
        /// <param name="type">The manufacturing lane being assessed.</param>
        /// <returns>True for a complete, stationary facility with a positive cycle length.</returns>
        private static bool IsActiveProductionFacility(Building building, ManufacturingType type) =>
            building.GetProductionType() == type
            && building.IsAtAssignedContainer()
            && building.GetProcessRate() > 0;

        /// <summary>
        /// Retrieves the number of completed production facilities that can still accept additional queued work.
        /// </summary>
        /// <param name="type">The manufacturing type.</param>
        /// <returns>The number of available production-capacity slots.</returns>
        public int GetAvailableManufacturingCapacity(ManufacturingType type)
        {
            int completedFacilityCount = GetProductionFacilityCount(type);

            int queuedCount = ManufacturingQueue.TryGetValue(
                type,
                out List<IManufacturable> manufacturingQueue
            )
                ? manufacturingQueue.Count
                : 0;

            return Math.Max(0, completedFacilityCount - queuedCount);
        }

        /// <summary>
        /// Records that the given faction has visited this planet.
        /// </summary>
        /// <param name="factionInstanceId">The instance ID of the visiting faction.</param>
        public void AddVisitor(string factionInstanceId)
        {
            if (!VisitingFactionIDs.Contains(factionInstanceId))
            {
                VisitingFactionIDs.Add(factionInstanceId);
            }
        }

        /// <summary>
        /// Returns true if the given faction has visited this planet.
        /// </summary>
        /// <param name="factionInstanceId">The instance ID of the faction to check.</param>
        /// <returns>True if the faction has visited; otherwise false.</returns>
        public bool WasVisitedBy(string factionInstanceId)
        {
            return VisitingFactionIDs.Contains(factionInstanceId);
        }

        /// <summary>
        /// Replaces the planet's child collections while constructing a detached projection.
        /// </summary>
        /// <param name="fleets">The fleets to retain in the projection.</param>
        /// <param name="officers">The officers to retain in the projection.</param>
        /// <param name="regiments">The regiments to retain in the projection.</param>
        /// <param name="specialForces">The special-forces units to retain in the projection.</param>
        /// <param name="starfighters">The starfighters to retain in the projection.</param>
        /// <param name="missions">The missions to retain in the projection.</param>
        /// <param name="buildings">The buildings to retain in the projection.</param>
        internal void SetChildren(
            IEnumerable<Fleet> fleets,
            IEnumerable<Officer> officers,
            IEnumerable<Regiment> regiments,
            IEnumerable<SpecialForces> specialForces,
            IEnumerable<Starfighter> starfighters,
            IEnumerable<Mission> missions,
            IEnumerable<Building> buildings
        )
        {
            _fleets = fleets?.ToList() ?? new List<Fleet>();
            _officers = officers?.ToList() ?? new List<Officer>();
            _regiments = regiments?.ToList() ?? new List<Regiment>();
            _specialForces = specialForces?.ToList() ?? new List<SpecialForces>();
            _starfighters = starfighters?.ToList() ?? new List<Starfighter>();
            _missions = missions?.ToList() ?? new List<Mission>();
            _buildings = buildings?.ToList() ?? new List<Building>();
        }

        /// <summary>
        /// Adds missing units to a detached projection in the order supplied by its observer.
        /// </summary>
        /// <param name="fleets">Fleet references found in live state.</param>
        /// <param name="officers">Officer representations supplied by the observer.</param>
        /// <param name="regiments">Regiments found in live state.</param>
        /// <param name="specialForces">Special-forces units found in live state.</param>
        /// <param name="starfighters">Starfighters found in live state.</param>
        /// <param name="instanceIds">Reusable membership storage, cleared for each category.</param>
        internal void MergeProjectedUnits(
            IEnumerable<Fleet> fleets,
            IEnumerable<Officer> officers,
            IEnumerable<Regiment> regiments,
            IEnumerable<SpecialForces> specialForces,
            IEnumerable<Starfighter> starfighters,
            HashSet<string> instanceIds
        )
        {
            AppendMissingProjectedUnits(_fleets, fleets, instanceIds);
            AppendMissingProjectedUnits(_officers, officers, instanceIds);
            AppendMissingProjectedUnits(_regiments, regiments, instanceIds);
            AppendMissingProjectedUnits(_specialForces, specialForces, instanceIds);
            AppendMissingProjectedUnits(_starfighters, starfighters, instanceIds);
        }

        /// <summary>
        /// Appends previously unrepresented instances to one projected unit collection.
        /// </summary>
        /// <typeparam name="T">The unit category held by this collection.</typeparam>
        /// <param name="projected">The projected units already present.</param>
        /// <param name="additions">The units eligible to append.</param>
        /// <param name="instanceIds">Membership workspace for this category.</param>
        private static void AppendMissingProjectedUnits<T>(
            List<T> projected,
            IEnumerable<T> additions,
            HashSet<string> instanceIds
        )
            where T : ISceneNode
        {
            instanceIds.Clear();
            foreach (T unit in projected)
                instanceIds.Add(unit.InstanceID);
            foreach (T unit in additions)
                if (instanceIds.Add(unit.InstanceID))
                    projected.Add(unit);
        }

        /// <summary>
        /// Adds a fleet to the planet.
        /// </summary>
        /// <param name="fleet">The fleet to add.</param>
        public void AddFleet(Fleet fleet)
        {
            _fleets.Add(fleet);
        }

        /// <summary>
        /// Removes a fleet from the planet.
        /// </summary>
        /// <param name="fleet">The fleet to remove.</param>
        public void RemoveFleet(Fleet fleet)
        {
            _fleets.Remove(fleet);
        }

        /// <summary>
        /// Gets all buildings on the planet.
        /// </summary>
        /// <returns>A list of buildings.</returns>
        public List<Building> GetAllBuildings()
        {
            return _buildings.ToList();
        }

        /// <summary>
        /// Gets the buildings of a specific production type.
        /// </summary>
        /// <param name="productionType">The production type.</param>
        /// <returns>A list of buildings of the specified production type.</returns>
        public List<Building> GetBuildings(ManufacturingType productionType)
        {
            return _buildings
                .Where(building => building.GetProductionType() == productionType)
                .ToList();
        }

        /// <summary>
        /// Returns whether the planet has a completed, operational KDY-150 ion cannon.
        /// </summary>
        /// <returns>True when the operational ion cannon condition is met; otherwise false.</returns>
        public bool HasOperationalIonCannon()
        {
            return _buildings.Any(building =>
                building.BuildingType == BuildingType.Weapon
                && building.DefenseWeaponEffect == DefenseWeaponEffect.ShieldDamage
                && building.IsAtAssignedContainer()
            );
        }

        /// <summary>
        /// Calculates defense strength from completed, stationary shield buildings.
        /// </summary>
        /// <returns>Sum of ShieldStrength across active shield buildings.</returns>
        public int GetDefenseStrength()
        {
            return GetAllBuildings()
                .Where(b => b.IsShieldGenerator() && b.IsAtAssignedContainer())
                .Sum(b => b.ShieldStrength);
        }

        /// <summary>
        /// Gets the count of completed, stationary buildings of a specific type.
        /// </summary>
        /// <param name="buildingType">The type of building to count.</param>
        /// <returns>The count of active buildings of the specified type.</returns>
        public int GetBuildingTypeCount(BuildingType buildingType)
        {
            return _buildings.Count(b =>
                b.GetBuildingType() == buildingType && b.IsAtAssignedContainer()
            );
        }

        /// <summary>
        /// Gets the total count of buildings of a specific type, including those under
        /// construction and in transit.
        /// </summary>
        /// <param name="buildingType">The type of building to count.</param>
        /// <returns>The total count of buildings of the specified type.</returns>
        public int GetTotalBuildingTypeCount(BuildingType buildingType)
        {
            return _buildings.Count(b => b.GetBuildingType() == buildingType);
        }

        /// <summary>
        /// Adds a building to the planet.
        /// </summary>
        /// <param name="building">The building to add.</param>
        /// <exception cref="SceneAccessException">Thrown when a completed building targets an uncolonized planet or ownership is invalid.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the planet is at capacity.</exception>
        private void AddBuilding(Building building)
        {
            if (!IsColonized && building.ManufacturingStatus != ManufacturingStatus.Building)
                throw new SceneAccessException(building, this);

            ValidateBuilding(building);
            _buildings.Add(building);
        }

        /// <summary>
        /// Validates if a building can be added to the planet.
        /// </summary>
        /// <param name="building">The building to validate.</param>
        private void ValidateBuilding(Building building)
        {
            // Check if the building is owned by the planet's owner.
            if (building.GetOwnerInstanceID() != this.GetOwnerInstanceID())
            {
                throw new SceneAccessException(building, this);
            }

            // Check if the planet is at energy capacity.
            if (GetAvailableEnergy() <= 0)
            {
                throw new InvalidOperationException(
                    $"Cannot add {building.GetDisplayName()} to {this.GetDisplayName()}. Planet is at capacity."
                );
            }
        }

        /// <summary>
        /// Removes a building from the planet.
        /// </summary>
        /// <param name="building">The building to remove.</param>
        private void RemoveBuilding(Building building)
        {
            _buildings.Remove(building);
        }

        /// <summary>
        /// Holds a ship survivor while recovery is resolved, even in a hostile system.
        /// Normal stationing still requires permission from the planet owner.
        /// </summary>
        /// <param name="officer">The survivor detached from the destroyed ship.</param>
        internal void AddShipSurvivor(Officer officer) => _officers.Add(officer);

        /// <summary>
        /// Adds an officer to the planet.
        /// </summary>
        /// <param name="officer">The officer to add.</param>
        private void AddOfficer(Officer officer)
        {
            if (!CanAcceptOfficer(officer))
            {
                throw new SceneAccessException(officer, this);
            }
            _officers.Add(officer);
        }

        /// <summary>
        /// Removes an officer from the planet.
        /// </summary>
        /// <param name="officer">The officer to remove.</param>
        private void RemoveOfficer(Officer officer)
        {
            _officers.Remove(officer);
        }

        /// <summary>
        /// Adds a mission to the planet.
        /// </summary>
        /// <param name="mission">The mission to add.</param>
        private void AddMission(Mission mission)
        {
            _missions.Add(mission);
        }

        /// <summary>
        /// Removes a mission from the planet.
        /// </summary>
        /// <param name="mission">The mission to remove.</param>
        private void RemoveMission(Mission mission)
        {
            _missions.Remove(mission);
        }

        /// <summary>
        /// Adds a regiment to the planet.
        /// </summary>
        /// <param name="regiment">The regiment to add.</param>
        private void AddRegiment(Regiment regiment)
        {
            string ownerInstanceId = GetOwnerInstanceID();
            if (
                (IsColonized || !string.IsNullOrEmpty(ownerInstanceId))
                && regiment.GetOwnerInstanceID() != ownerInstanceId
            )
                throw new SceneAccessException(regiment, this);

            _regiments.Add(regiment);
        }

        /// <summary>
        /// Removes a regiment from the planet.
        /// </summary>
        /// <param name="regiment">The regiment to remove.</param>
        private void RemoveRegiment(Regiment regiment)
        {
            _regiments.Remove(regiment);
        }

        /// <summary>
        /// Adds special forces to the planet.
        /// </summary>
        /// <param name="specialForces">The special forces to add.</param>
        private void AddSpecialForces(SpecialForces specialForces)
        {
            if (!CanAcceptChild(specialForces))
                throw new SceneAccessException(specialForces, this);

            _specialForces.Add(specialForces);
        }

        /// <summary>
        /// Removes special forces from the planet.
        /// </summary>
        /// <param name="specialForces">The special forces to remove.</param>
        private void RemoveSpecialForces(SpecialForces specialForces)
        {
            _specialForces.Remove(specialForces);
        }

        /// <summary>
        /// Adds a starfighter to the planet.
        /// </summary>
        /// <param name="starfighter">The starfighter to add.</param>
        private void AddStarfighter(Starfighter starfighter)
        {
            if (!CanAcceptChild(starfighter))
                throw new SceneAccessException(starfighter, this);

            _starfighters.Add(starfighter);
        }

        /// <summary>
        /// Removes a starfighter from the planet.
        /// </summary>
        /// <param name="starfighter">The starfighter to remove.</param>
        private void RemoveStarfighter(Starfighter starfighter)
        {
            _starfighters.Remove(starfighter);
        }

        /// <summary>
        /// Returns all officers on the planet.
        /// </summary>
        /// <returns>A list of officers currently on this planet.</returns>
        public List<Officer> GetAllOfficers()
        {
            return _officers.ToList();
        }

        /// <summary>
        /// Returns all starfighters on the planet.
        /// </summary>
        /// <returns>A list of starfighters currently on this planet.</returns>
        public List<Starfighter> GetAllStarfighters()
        {
            return _starfighters.ToList();
        }

        /// <summary>
        /// Returns all regiments on the planet.
        /// </summary>
        /// <returns>A list of regiments currently on this planet.</returns>
        public List<Regiment> GetAllRegiments()
        {
            return _regiments.ToList();
        }

        /// <summary>
        /// Returns the number of starfighters on the planet.
        /// </summary>
        /// <returns>The count of starfighters currently on this planet.</returns>
        public int GetStarfighterCount()
        {
            return _starfighters.Count;
        }

        /// <summary>
        /// Returns the number of regiments on the planet.
        /// </summary>
        /// <returns>The count of regiments currently on this planet.</returns>
        public int GetRegimentCount()
        {
            return _regiments.Count;
        }

        /// <summary>
        /// Enumerates missions and stationed surface assets in their existing planet order.
        /// </summary>
        /// <returns>Local assets excluding orbital fleets and fighter squadrons.</returns>
        internal IEnumerable<ISceneNode> GetSurfaceAssets() =>
            GetChildren()
                .Where(child =>
                    child is not (Fleet or Starfighter)
                    && (child is not IMovable unit || unit.IsPresentAtDestination())
                );

        /// <summary>
        /// Enumerates active units stationed directly on the planet.
        /// </summary>
        /// <typeparam name="T">The kind of unit to include.</typeparam>
        /// <returns>Arrived units in planet order, excluding passengers and mission participants.</returns>
        internal IEnumerable<T> GetStationedUnits<T>()
            where T : class, IMovable =>
            GetChildren<T>().Where(unit => unit.IsAtAssignedContainer());

        /// <summary>
        /// Returns whether this planet has an active, complete unit of the supplied faction
        /// stationed directly on it rather than in transit, aboard a ship, or on a mission.
        /// </summary>
        /// <param name="ownerInstanceId">The faction whose stationed unit is required.</param>
        /// <returns>True when a qualifying unit is stationed on the planet.</returns>
        internal bool HasStationedUnit(string ownerInstanceId)
        {
            if (string.IsNullOrEmpty(ownerInstanceId))
                return false;

            return GetStationedUnits<IMovable>()
                .Any(unit => unit is not Building && unit.GetOwnerInstanceID() == ownerInstanceId);
        }

        /// <summary>
        /// Returns true if this planet can accept the child. Destroyed planets reject manufactured
        /// surface units. Fleets and missions are always accepted. A planet can station its owner's
        /// starfighters, and an unowned planet can accept starfighters from either faction.
        /// Uncolonized planets accept regiments and facilities under construction. An owned
        /// uncolonized planet with a stationed friendly unit also accepts its owner's other surface
        /// units. Colonized planets accept surface children when ownership and capacity permit them.
        /// </summary>
        /// <param name="child">The candidate child node.</param>
        /// <returns>True if AddChild would succeed; otherwise false.</returns>
        public override bool CanAcceptChild(ISceneNode child)
        {
            if (IsDestroyed && child is IManufacturable)
                return false;

            switch (child)
            {
                case Fleet _:
                case Mission _:
                    return true;
                case Officer officer:
                    return CanAcceptOfficer(officer);
                case Regiment regiment:
                    if (!IsColonized && string.IsNullOrEmpty(GetOwnerInstanceID()))
                        return true;

                    return regiment.GetOwnerInstanceID() == GetOwnerInstanceID();
                case SpecialForces specialForces:
                    return CanHostOwnedUnits()
                        && specialForces.GetOwnerInstanceID() == GetOwnerInstanceID();
                case Starfighter fighter:
                    return string.IsNullOrEmpty(GetOwnerInstanceID())
                        || fighter.GetOwnerInstanceID() == GetOwnerInstanceID();
                case Building building:
                    return (
                            IsColonized
                            || building.ManufacturingStatus == ManufacturingStatus.Building
                        )
                        && building.GetOwnerInstanceID() == GetOwnerInstanceID()
                        && GetAvailableEnergy() > 0;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Returns whether the planet can accept a child alongside other planned additions.
        /// </summary>
        /// <param name="child">The candidate child node.</param>
        /// <param name="plannedChildren">The children already planned for addition.</param>
        /// <returns>True when the child can be accepted without exceeding capacity.</returns>
        internal override bool CanAcceptChild(
            ISceneNode child,
            IReadOnlyCollection<ISceneNode> plannedChildren
        )
        {
            return CanAcceptChild(child)
                && (
                    child is not Building
                    || GetAvailableEnergy() > plannedChildren.OfType<Building>().Count()
                );
        }

        /// <summary>
        /// Returns whether this planet can accept the supplied officer.
        /// </summary>
        /// <param name="officer">The officer to evaluate.</param>
        /// <returns>True when the officer can be added to this planet; otherwise false.</returns>
        private bool CanAcceptOfficer(Officer officer)
        {
            if (!officer.IsActive())
                return true;

            if (officer.IsCaptured)
                return CanHostOwnedUnits();

            return officer.GetOwnerInstanceID() == OwnerInstanceID;
        }

        /// <summary>
        /// Returns whether this planet may host units owned by its controlling faction.
        /// </summary>
        /// <returns>
        /// True when the planet is colonized or has a friendly unit stationed directly on it.
        /// </returns>
        internal bool CanHostOwnedUnits()
        {
            return IsColonized || HasStationedUnit(GetOwnerInstanceID());
        }

        /// <summary>
        /// Adds a reference node to the game.
        /// </summary>
        /// <param name="child">The game node to add as a reference.</param>
        public override void AddChild(ISceneNode child)
        {
            if (IsDestroyed && child is IManufacturable)
                throw new SceneAccessException(child, this);

            switch (child)
            {
                case Fleet fleet:
                    AddFleet(fleet);
                    break;
                case Officer officer:
                    AddOfficer(officer);
                    break;
                case Building building:
                    AddBuilding(building);
                    break;
                case Mission mission:
                    AddMission(mission);
                    break;
                case Regiment regiment:
                    AddRegiment(regiment);
                    break;
                case SpecialForces specialForces:
                    AddSpecialForces(specialForces);
                    break;
                case Starfighter starfighter:
                    AddStarfighter(starfighter);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Cannot add {child.GetDisplayName()} to {this.GetDisplayName()}. "
                            + "Only fleets, officers, buildings, missions, regiments, special forces, and starfighters are allowed."
                    );
            }
        }

        /// <summary>
        /// Removes a child node from the planet.
        /// </summary>
        /// <param name="child">The child node to remove.</param>
        public override void RemoveChild(ISceneNode child)
        {
            switch (child)
            {
                case Fleet fleet:
                    RemoveFleet(fleet);
                    break;
                case Officer officer:
                    RemoveOfficer(officer);
                    break;
                case Building building:
                    RemoveBuilding(building);
                    break;
                case Mission mission:
                    RemoveMission(mission);
                    break;
                case Regiment regiment:
                    RemoveRegiment(regiment);
                    break;
                case SpecialForces specialForces:
                    RemoveSpecialForces(specialForces);
                    break;
                case Starfighter starfighter:
                    RemoveStarfighter(starfighter);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Cannot remove {child.GetDisplayName()} from {this.GetDisplayName()}. "
                            + $"Only fleets, officers, buildings, missions, regiments, and starfighters are allowed."
                    );
            }
        }

        /// <summary>
        /// Collects direct children without allocating a raw traversal iterator.
        /// </summary>
        /// <typeparam name="T">The child type retained in the snapshot.</typeparam>
        /// <param name="collector">The current query's validation and collection state.</param>
        protected override void CollectDirectChildren<T>(ref DirectChildCollector<T> collector)
        {
            if (GetType() != typeof(Planet))
            {
                base.CollectDirectChildren(ref collector);
                return;
            }

            List<Fleet> fleets = _fleets;
            for (int index = 0; index < fleets.Count; index++)
                collector.Add(fleets[index]);
            List<Officer> officers = _officers;
            for (int index = 0; index < officers.Count; index++)
                collector.Add(officers[index]);
            List<Mission> missions = _missions;
            for (int index = 0; index < missions.Count; index++)
                collector.Add(missions[index]);
            List<Regiment> regiments = _regiments;
            for (int index = 0; index < regiments.Count; index++)
                collector.Add(regiments[index]);
            List<SpecialForces> specialForces = _specialForces;
            for (int index = 0; index < specialForces.Count; index++)
                collector.Add(specialForces[index]);
            List<Starfighter> starfighters = _starfighters;
            for (int index = 0; index < starfighters.Count; index++)
                collector.Add(starfighters[index]);
            List<Building> buildings = _buildings;
            for (int index = 0; index < buildings.Count; index++)
                collector.Add(buildings[index]);
        }

        /// <summary>
        /// Gets the child nodes of the planet.
        /// </summary>
        /// <returns>An enumerable of child nodes.</returns>
        protected override IEnumerable<ISceneNode> EnumerateChildren()
        {
            List<Fleet> fleets = _fleets;
            for (int index = 0; index < fleets.Count; index++)
                yield return fleets[index];
            List<Officer> officers = _officers;
            for (int index = 0; index < officers.Count; index++)
                yield return officers[index];
            List<Mission> missions = _missions;
            for (int index = 0; index < missions.Count; index++)
                yield return missions[index];
            List<Regiment> regiments = _regiments;
            for (int index = 0; index < regiments.Count; index++)
                yield return regiments[index];
            List<SpecialForces> specialForces = _specialForces;
            for (int index = 0; index < specialForces.Count; index++)
                yield return specialForces[index];
            List<Starfighter> starfighters = _starfighters;
            for (int index = 0; index < starfighters.Count; index++)
                yield return starfighters[index];
            List<Building> buildings = _buildings;
            for (int index = 0; index < buildings.Count; index++)
                yield return buildings[index];
        }
    }
}
