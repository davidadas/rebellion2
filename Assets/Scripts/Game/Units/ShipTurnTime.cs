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

        internal float MaximumYawRate =>
            Yaw is > 0 and < double.PositiveInfinity ? (float)(2 * System.Math.PI / Yaw.Value) : 0;

        /// <summary>
        /// Copies the axis turn times.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal ShipTurnTime CreateCopy() => (ShipTurnTime)MemberwiseClone();
    }
}
