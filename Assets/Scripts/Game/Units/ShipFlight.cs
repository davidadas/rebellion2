using System.Numerics;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Authored sublight flight limits and response times for the whole ship.
    /// </summary>
    [PersistableObject]
    public sealed class ShipFlight
    {
        public Vector3? MaximumVelocity { get; set; }
        public float? ReverseSpeed { get; set; }
        public ShipTurnTime TurnTimeSeconds { get; set; }
        public float? ForwardAccelerationTimeSeconds { get; set; }
        public float? ForwardDecelerationTimeSeconds { get; set; }
        public float? SlideAccelerationTimeSeconds { get; set; }
        public float? SlideDecelerationTimeSeconds { get; set; }
        public float? SideSlipDampingSeconds { get; set; }
        public float? RotationDampingSeconds { get; set; }
        public float? BankingConstant { get; set; }

        /// <summary>
        /// Copies the authored movement settings and turn times.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal ShipFlight CreateCopy()
        {
            var copy = (ShipFlight)MemberwiseClone();
            copy.TurnTimeSeconds = TurnTimeSeconds?.CreateCopy();
            return copy;
        }
    }

    /// <summary>
    /// Seconds for one full turn about each ship-local axis.
    /// </summary>
    [PersistableObject]
    public sealed class ShipTurnTime
    {
        [PersistableAttribute]
        public float? Pitch { get; set; }

        [PersistableAttribute]
        public float? Yaw { get; set; }

        [PersistableAttribute]
        public float? Roll { get; set; }

        /// <summary>
        /// Copies the turn times for the ship's axes.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal ShipTurnTime CreateCopy() => (ShipTurnTime)MemberwiseClone();
    }
}
