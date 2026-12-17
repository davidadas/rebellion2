using System.Collections.Generic;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Describes one visual level in a ship's ordered list, from most to least detailed.
    /// </summary>
    [PersistableObject]
    public sealed class ShipModelLOD
    {
        public string Scene { get; set; }
        public float MaxScreenHeight { get; set; }

        [PersistableCollectionItem(Name = "Path")]
        public List<string> SpritePaths { get; set; }

        /// <summary>
        /// Copies the level and its independently editable squadron sprite paths.
        /// </summary>
        /// <returns>A copy of the authored level.</returns>
        internal ShipModelLOD CreateCopy()
        {
            ShipModelLOD copy = (ShipModelLOD)MemberwiseClone();
            copy.SpritePaths = SpritePaths == null ? null : new(SpritePaths);
            return copy;
        }
    }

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

        [PersistableCollectionItem(Name = "LOD")]
        public List<ShipModelLOD> LODs { get; set; }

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
            copy.LODs = LODs?.ConvertAll(level => level.CreateCopy());
            copy.BurningEffect = BurningEffect?.CreateCopy();
            copy.BreakupModelPaths = BreakupModelPaths == null ? null : new(BreakupModelPaths);
            copy.DestructionEffect = DestructionEffect?.CreateCopy();
            return copy;
        }
    }
}
