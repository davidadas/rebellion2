using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Seconds for one full turn about each ship-local axis.
    /// </summary>
    [PersistableObject]
    public sealed class ShipTurnTime
    {
        [PersistableAttribute]
        public double? Pitch { get; set; }

        [PersistableAttribute]
        public double? Yaw { get; set; }

        [PersistableAttribute]
        public double? Roll { get; set; }

        /// <summary>
        /// Copies the axis turn times.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal ShipTurnTime CreateCopy() => (ShipTurnTime)MemberwiseClone();
    }
}
