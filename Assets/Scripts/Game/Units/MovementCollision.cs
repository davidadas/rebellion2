using System.IO;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Stores one ship-local shape for capital ship movement.
    /// </summary>
    [PersistableObject]
    public sealed class MovementCollision
    {
        private MovementCollisionCylinder _cylinder;
        private ComponentBounds _box;

        public MovementCollisionCylinder Cylinder
        {
            get => _cylinder;
            set
            {
                if (value != null && _box != null)
                    throw new InvalidDataException("Choose one movement collision shape.");
                _cylinder = value;
            }
        }

        /// <summary>
        /// An optional hull box in ship-local coordinates, with its center relative to the ship origin.
        /// </summary>
        public ComponentBounds Box
        {
            get => _box;
            set
            {
                if (value != null && _cylinder != null)
                    throw new InvalidDataException("Choose one movement collision shape.");
                _box = value;
            }
        }

        /// <summary>
        /// Copies the movement volume with the ship.
        /// </summary>
        /// <returns>The ship's independent collision dimensions.</returns>
        internal MovementCollision CreateCopy() =>
            new() { Cylinder = Cylinder?.CreateCopy(), Box = Box?.CreateCopy() };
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
