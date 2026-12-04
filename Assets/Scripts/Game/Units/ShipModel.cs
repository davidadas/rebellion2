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
        public List<string> Paths { get; set; } = new();
        public float Scale { get; set; } = 1;
        public int PresentationIndex { get; set; }
        public string BillboardImagePath { get; set; }
        public string ConstructionBillboardImagePath { get; set; }
        public bool SplitTurbolaserBeams { get; set; }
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
            copy.Paths = Paths == null ? null : new List<string>(Paths);
            return copy;
        }
    }
}
