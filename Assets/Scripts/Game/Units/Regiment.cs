using System.Collections.Generic;
using Rebellion.Game.Encyclopedia;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Represents a regiment that can be stationed on a planet or capital ship.
    /// </summary>
    public class Regiment : LeafNode, IManufacturable, IMovable, IEncyclopediaSource
    {
        [PersistableMember(Name = nameof(ManufacturingDestinationFleetID))]
        private string _manufacturingDestinationFleetId;

        public string EncyclopediaImagePath { get; set; }
        public List<EncyclopediaEntryStat> EncyclopediaStats { get; set; } =
            new List<EncyclopediaEntryStat>();
        public string EncyclopediaDescription { get; set; }

        // Construction Info.
        public int ConstructionCost { get; set; }
        public int MaintenanceCost { get; set; }
        public int BaseBuildSpeed { get; set; }
        public List<string> ManufacturingFactionInstanceIDs { get; set; }
        public int ResearchOrder { get; set; }
        public int ResearchDifficulty { get; set; }

        // Regiment Info.
        public int AttackRating { get; set; }
        public int DefenseRating { get; set; }
        public int DetectionRating { get; set; }
        public int BombardmentDefense { get; set; }
        public int UprisingDefense { get; set; }

        // Status Info.
        public string ProducerOwnerID { get; set; }
        public string ProducerPlanetID { get; set; }

        /// <summary>
        /// Gets the fleet selected for training while a ship reserves the regiment's berth.
        /// </summary>
        [PersistableIgnore]
        public string ManufacturingDestinationFleetID
        {
            get => _manufacturingDestinationFleetId;
            internal set => _manufacturingDestinationFleetId = value;
        }

        public long ManufacturingQueueSequence { get; set; }
        public int ManufacturingProgress { get; set; } = 0;
        public ManufacturingStatus ManufacturingStatus { get; set; } = ManufacturingStatus.Building;

        // Movement Info.
        public MovementState Movement { get; set; }

        /// <summary>
        /// Default constructor used for deserialization.
        /// </summary>
        public Regiment() { }

        /// <summary>
        /// Creates an empty regiment copy.
        /// </summary>
        /// <returns>The created node copy.</returns>
        protected override BaseSceneNode CreateNodeCopy() => new Regiment();

        /// <summary>
        /// Copies regiment state into an empty destination.
        /// </summary>
        /// <param name="destination">The destination.</param>
        protected override void CopyStateTo(BaseSceneNode destination)
        {
            base.CopyStateTo(destination);
            Regiment copy = (Regiment)destination;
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
            copy.AttackRating = AttackRating;
            copy.DefenseRating = DefenseRating;
            copy.DetectionRating = DetectionRating;
            copy.BombardmentDefense = BombardmentDefense;
            copy.UprisingDefense = UprisingDefense;
            copy.ProducerOwnerID = ProducerOwnerID;
            copy.ProducerPlanetID = ProducerPlanetID;
            copy._manufacturingDestinationFleetId = _manufacturingDestinationFleetId;
            copy.ManufacturingQueueSequence = ManufacturingQueueSequence;
            copy.ManufacturingProgress = ManufacturingProgress;
            copy.ManufacturingStatus = ManufacturingStatus;
            copy.Movement = Movement?.CreateCopy();
        }

        /// <summary>
        /// Returns the manufacturing type for this unit.
        /// </summary>
        /// <returns>The manufacturing type.</returns>
        public ManufacturingType GetManufacturingType()
        {
            return ManufacturingType.Troop;
        }

        /// <summary>
        /// Returns whether the regiment can be ordered to move.
        /// </summary>
        /// <returns>True if the regiment has no active movement state; otherwise, false.</returns>
        public bool IsMovable()
        {
            return Movement == null;
        }

        /// <summary>
        /// Checks whether this regiment contributes to uprising suppression at its location.
        /// </summary>
        /// <param name="config">Regiment types and their required controlling factions.</param>
        /// <returns>True for a stationary, completed regiment with a matching type and owner.</returns>
        internal bool SuppressesUprisings(GameConfig.UprisingConfig config)
        {
            return ManufacturingStatus == ManufacturingStatus.Complete
                && Movement == null
                && !string.IsNullOrEmpty(TypeID)
                && !string.IsNullOrEmpty(OwnerInstanceID)
                && config.SuppressionRegiments.TryGetValue(TypeID, out string owner)
                && OwnerInstanceID == owner;
        }
    }
}
