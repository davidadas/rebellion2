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
        public ShipModelDetail Near { get; set; }
        public ShipModelDetail Middle { get; set; }
        public ShipModelDetail Far { get; set; }
        public float Scale { get; set; } = 1;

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
            copy.Near = Near?.CreateCopy();
            copy.Middle = Middle?.CreateCopy();
            copy.Far = Far?.CreateCopy();
            return copy;
        }

        /// <summary>
        /// Resolves the requested level, using the closest available artwork when it is absent.
        /// </summary>
        /// <param name="level">Zero for near, one for middle, or two for far.</param>
        /// <param name="allowSprites">Whether fighter sprites are supported for this unit.</param>
        /// <returns>The artwork for the requested level, when configured.</returns>
        internal ShipModelDetail GetDetail(int level, bool allowSprites)
        {
            ShipModelDetail near = Available(Near);
            ShipModelDetail middle = Available(Middle);
            ShipModelDetail far = Available(Far);
            return level switch
            {
                0 => near ?? middle ?? far,
                1 => middle ?? near ?? far,
                _ => far ?? middle ?? near,
            };

            ShipModelDetail Available(ShipModelDetail detail) =>
                !string.IsNullOrWhiteSpace(detail?.ModelPath)
                || allowSprites && detail?.SpritePaths is { Count: > 0 }
                    ? detail
                    : null;
        }
    }

    /// <summary>
    /// Supplies the artwork for one level of ship detail.
    /// </summary>
    [PersistableObject]
    public sealed class ShipModelDetail
    {
        public string ModelPath { get; set; }
        public List<string> SpritePaths { get; set; } = new();

        /// <summary>
        /// Copies the artwork and its ordered sprite choices.
        /// </summary>
        /// <returns>The independent level of detail.</returns>
        internal ShipModelDetail CreateCopy() =>
            new()
            {
                ModelPath = ModelPath,
                SpritePaths = SpritePaths == null ? null : new(SpritePaths),
            };
    }
}
