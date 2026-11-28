using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Ship dimensions and maneuver limits used by combat.
    /// </summary>
    [PersistableObject]
    public sealed class CapitalShipGeometry
    {
        // Original default planar collision size, stored as 0x40666667.
        internal const float DefaultCollisionRadius = 3.60000014f;
        internal const float DefaultHalfHeight = 3f;

        public float CollisionRadius { get; set; } = DefaultCollisionRadius;
        public float HalfHeight { get; set; } = DefaultHalfHeight;
        public float HullWidth { get; set; }
        public float HullHeight { get; set; }
        public float HullDepth { get; set; }
        public float MaximumTurnRate { get; set; }

        /// <summary>
        /// Copies the ship's hull dimensions and maneuver limit.
        /// </summary>
        /// <returns>The independent physical definition.</returns>
        internal CapitalShipGeometry CreateCopy() => (CapitalShipGeometry)MemberwiseClone();
    }
}
