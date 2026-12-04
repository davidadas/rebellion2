using System.Diagnostics.CodeAnalysis;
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
    }

    /// <summary>
    /// Describes the cylinder used for capital ship movement collisions.
    /// </summary>
    [PersistableObject]
    public sealed class MovementCollision
    {
        internal const float DefaultDiameter = 7.20000028f;
        internal const float DefaultHeight = 6f;

        public float Diameter { get; set; } = DefaultDiameter;
        public float Height { get; set; } = DefaultHeight;

        [PersistableMember(Name = "Radius")]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads saved movement cylinders."
        )]
        private float LegacyRadius
        {
            get => Diameter / 2;
            set => Diameter = value * 2;
        }

        [PersistableMember(Name = "HalfHeight")]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads saved movement cylinders."
        )]
        private float LegacyHalfHeight
        {
            get => Height / 2;
            set => Height = value * 2;
        }

        /// <summary>
        /// Copies the movement cylinder with the ship.
        /// </summary>
        /// <returns>The ship's independent collision dimensions.</returns>
        internal MovementCollision CreateCopy() => (MovementCollision)MemberwiseClone();
    }
}
