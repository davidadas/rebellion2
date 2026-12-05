using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// A named route expressed in ship-local coordinates.
    /// </summary>
    [PersistableObject]
    public sealed class FlightPath
    {
        [PersistableAttribute]
        public string Name { get; set; }

        [PersistableInlineCollection]
        public List<FlightWaypoint> Waypoints { get; set; } = new();

        /// <summary>
        /// Copies the flight path and each waypoint.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal FlightPath CreateCopy() =>
            new() { Name = Name, Waypoints = Waypoints.ConvertAll(point => point.CreateCopy()) };
    }

    /// <summary>
    /// A route point and the radius used when approaching it.
    /// </summary>
    [PersistableObject(Name = "Waypoint")]
    public sealed class FlightWaypoint
    {
        [PersistableAttribute]
        public float X { get; set; }

        [PersistableAttribute]
        public float Y { get; set; }

        [PersistableAttribute]
        public float Z { get; set; }

        [PersistableAttribute]
        public float Radius { get; set; }

        /// <summary>
        /// Copies the waypoint and its passage radius.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal FlightWaypoint CreateCopy() => (FlightWaypoint)MemberwiseClone();
    }

    /// <summary>
    /// Selects a route by its name in the ship's flight paths.
    /// </summary>
    [PersistableObject]
    public sealed class FlightPathReference
    {
        [PersistableAttribute]
        public string PathName { get; set; }

        [PersistableAttribute]
        public bool? Reverse { get; set; }

        /// <summary>
        /// Copies this reference to a named route.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal FlightPathReference CreateCopy() => (FlightPathReference)MemberwiseClone();
    }

    /// <summary>
    /// A hull-mounted port or a port housed within a fighter bay.
    /// </summary>
    [PersistableObject]
    public sealed class DockingPort : ShipComponent
    {
        [PersistableAttribute]
        public string Name { get; set; }

        [PersistableCollectionItem(Name = "Slot")]
        public List<DockingSlot> Slots { get; set; }

        [PersistableCollectionItem(Name = "ApproachPath")]
        public List<FlightPathReference> ApproachPaths { get; set; }

        /// <summary>
        /// Copies the docking port, its slots, and approach routes.
        /// </summary>
        /// <returns>The independent copy.</returns>
        public override ShipComponent CreateCopy()
        {
            var copy = new DockingPort
            {
                Name = Name,
                Slots = Slots?.ConvertAll(slot => slot.CreateCopy()),
                ApproachPaths = ApproachPaths?.ConvertAll(path => path.CreateCopy()),
            };
            CopyComponentStateTo(copy);
            return copy;
        }
    }

    /// <summary>
    /// The model node holding the docking slot's position and orientation.
    /// </summary>
    [PersistableObject]
    public sealed class DockingSlot
    {
        [PersistableAttribute]
        public string ModelNodePath { get; set; }

        /// <summary>
        /// Copies the docking slot's model binding.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal DockingSlot CreateCopy() => (DockingSlot)MemberwiseClone();
    }
}
