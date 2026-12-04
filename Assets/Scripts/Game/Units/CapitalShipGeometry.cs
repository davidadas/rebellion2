using System.Diagnostics.CodeAnalysis;
using System.IO;
using Rebellion.Game.ShipComponents;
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
    /// Stores one ship-local shape for capital ship movement.
    /// </summary>
    [PersistableObject]
    public sealed class MovementCollision
    {
        private MovementCollisionCylinder _cylinder;
        private ComponentBounds _box;
        private MovementCollisionCylinder _legacyCylinder;

        public MovementCollisionCylinder Cylinder
        {
            get => _box == null ? _cylinder ?? LegacyCylinder : null;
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

        private MovementCollisionCylinder LegacyCylinder => _legacyCylinder ??= new();

        [PersistableMember(Name = "Diameter")]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads saved movement cylinders."
        )]
        private float LegacyDiameter
        {
            get => LegacyCylinder.Diameter;
            set => LegacyCylinder.Diameter = value;
        }

        [PersistableMember(Name = "Height")]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads saved movement cylinders."
        )]
        private float LegacyHeight
        {
            get => LegacyCylinder.Height;
            set => LegacyCylinder.Height = value;
        }

        [PersistableMember(Name = "Radius")]
        [PersistableIgnore]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Reads saved movement cylinders."
        )]
        private float LegacyRadius
        {
            get => LegacyCylinder.Diameter / 2;
            set => LegacyCylinder.Diameter = value * 2;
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
            get => LegacyCylinder.Height / 2;
            set => LegacyCylinder.Height = value * 2;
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

        internal MovementCollisionCylinder CreateCopy() =>
            (MovementCollisionCylinder)MemberwiseClone();
    }
}
