using System.Collections.Generic;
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
        public ShipModelDetail HighDetail { get; set; }
        public ShipModelDetail MediumDetail { get; set; }
        public ShipModelDetail LowDetail { get; set; }
        public float Scale { get; set; } = 1;

        public string BillboardImagePath { get; set; }
        public string ConstructionBillboardImagePath { get; set; }
        public string BurningEffect { get; set; }
        public string BreakupModelPath { get; set; }
        public string DestructionEffect { get; set; }

        /// <summary>
        /// Copies the authored model settings with the ship.
        /// </summary>
        /// <returns>The ship's independent model settings.</returns>
        internal ShipModel CreateCopy()
        {
            ShipModel copy = (ShipModel)MemberwiseClone();
            copy.HighDetail = HighDetail?.CreateCopy();
            copy.MediumDetail = MediumDetail?.CreateCopy();
            copy.LowDetail = LowDetail?.CreateCopy();
            return copy;
        }
    }

    /// <summary>
    /// Supplies the fighter sprites for one level of ship detail.
    /// </summary>
    [PersistableObject]
    public sealed class ShipModelDetail
    {
        public List<string> SpritePaths { get; set; } = new();

        /// <summary>
        /// Copies the artwork and its ordered sprite choices.
        /// </summary>
        /// <returns>The independent level of detail.</returns>
        internal ShipModelDetail CreateCopy() =>
            new() { SpritePaths = SpritePaths == null ? null : new(SpritePaths) };
    }
}
