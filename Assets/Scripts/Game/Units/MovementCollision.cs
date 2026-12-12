using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Stores the collision volume for capital ship movement.
    /// </summary>
    [PersistableObject]
    public sealed class MovementCollision
    {
        public MovementCollisionCylinder Cylinder { get; set; }

        /// <summary>
        /// Copies the movement volume with the ship.
        /// </summary>
        /// <returns>The ship's independent collision dimensions.</returns>
        internal MovementCollision CreateCopy() => new() { Cylinder = Cylinder?.CreateCopy() };
    }

    /// <summary>
    /// The upright collision cylinder centered on the ship origin.
    /// </summary>
    [PersistableObject]
    public sealed class MovementCollisionCylinder
    {
        internal const float DefaultDiameter = 7.20000028f;
        internal const float DefaultHeight = 6f;

        public float Diameter { get; set; } = DefaultDiameter;
        public float Height { get; set; } = DefaultHeight;

        /// <summary>
        /// Copies the movement cylinder.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal MovementCollisionCylinder CreateCopy() =>
            (MovementCollisionCylinder)MemberwiseClone();
    }
}
