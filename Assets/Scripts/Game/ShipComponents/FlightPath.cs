using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// A route in ship-local coordinates. Its name identifies it within its owning collection.
    /// </summary>
    [PersistableObject]
    public sealed class FlightPath
    {
        [PersistableAttribute]
        public string Name { get; set; }

        [PersistableInlineCollection]
        public List<FlightWaypoint> Waypoints { get; set; } = new();

        /// <summary>
        /// Copies the route and its waypoints.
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
        /// Copies the waypoint.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal FlightWaypoint CreateCopy() => (FlightWaypoint)MemberwiseClone();
    }

    /// <summary>
    /// A docking point built into the ship's hull.
    /// </summary>
    [PersistableObject]
    public sealed class DockingPort : ShipComponent
    {
        public List<FlightPath> ApproachPaths { get; set; }

        /// <summary>
        /// Copies the docking port and its routes.
        /// </summary>
        /// <returns>The independent copy.</returns>
        public override ShipComponent CreateCopy()
        {
            var copy = new DockingPort
            {
                ApproachPaths = ApproachPaths?.ConvertAll(path => path.CreateCopy()),
            };
            CopyComponentStateTo(copy);
            return copy;
        }
    }
}
