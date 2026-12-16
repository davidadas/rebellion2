using System.Collections.Generic;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Describes how the ship appears in a tactical battle.
    /// </summary>
    [PersistableObject]
    public sealed class ShipModel
    {
        public string ModelPath { get; set; }

        /// <summary>
        /// The GLB material variant used in battle, if authored.
        /// </summary>
        public string MaterialVariant { get; set; }

        /// <summary>
        /// The GLB clip looped by this model in battle, if authored.
        /// </summary>
        public string AnimationClip { get; set; }

        [PersistableCollectionItem(Name = "Path")]
        public List<string> HighDetailSpritePaths { get; set; }

        [PersistableCollectionItem(Name = "Path")]
        public List<string> MediumDetailSpritePaths { get; set; }

        [PersistableCollectionItem(Name = "Path")]
        public List<string> LowDetailSpritePaths { get; set; }

        public float Scale { get; set; } = 1;

        /// <summary>
        /// Offsets the arrival and departure animation variant for this model.
        /// </summary>
        public int? HyperspaceVariantOffset { get; set; }

        public string BillboardImagePath { get; set; }
        public string ConstructionBillboardImagePath { get; set; }
        public CombatEffect BurningEffect { get; set; }

        [PersistableCollectionItem(Name = "Path")]
        public List<string> BreakupModelPaths { get; set; }

        public CombatEffect DestructionEffect { get; set; }

        /// <summary>
        /// Copies the authored model settings with the ship.
        /// </summary>
        /// <returns>The ship's independent model settings.</returns>
        internal ShipModel CreateCopy()
        {
            ShipModel copy = (ShipModel)MemberwiseClone();
            copy.HighDetailSpritePaths =
                HighDetailSpritePaths == null ? null : new(HighDetailSpritePaths);
            copy.MediumDetailSpritePaths =
                MediumDetailSpritePaths == null ? null : new(MediumDetailSpritePaths);
            copy.LowDetailSpritePaths =
                LowDetailSpritePaths == null ? null : new(LowDetailSpritePaths);
            copy.BurningEffect = BurningEffect?.CreateCopy();
            copy.BreakupModelPaths = BreakupModelPaths == null ? null : new(BreakupModelPaths);
            copy.DestructionEffect = DestructionEffect?.CreateCopy();
            return copy;
        }
    }
}
