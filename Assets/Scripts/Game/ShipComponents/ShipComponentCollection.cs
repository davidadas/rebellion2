using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// Holds the installed components and weapon mounts of a ship.
    /// </summary>
    [PersistableObject]
    internal sealed class ShipComponentCollection
    {
        [PersistableInlineCollection]
        public List<ShipComponent> Items { get; set; } = new();

        internal List<Hardpoint> Hardpoints { get; private set; } = new();

        [PersistableMember(Name = "Hardpoints")]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private List<IHardpointEntry> AuthoredHardpoints
        {
            get => Hardpoints.Count == 0 ? null : GroupHardpoints();
            set => Hardpoints = ReadHardpoints(value);
        }

        internal ShipComponentCollection CreateCopy() =>
            new()
            {
                Items = Items.ConvertAll(component => component.CreateCopy()),
                Hardpoints = Hardpoints.ConvertAll(mount => (Hardpoint)mount.CreateCopy()),
            };

        /// <summary>
        /// Gets the installed drives and assigns IDs to unnamed drives before recording slot damage.
        /// </summary>
        /// <returns>The drives in authored order.</returns>
        internal Hyperdrive[] GetDriveSlots()
        {
            Hyperdrive[] drives = Items.OfType<Hyperdrive>().ToArray();
            AssignMissingComponentIDs(drives, "hyperdrive");
            return drives;
        }

        internal void AssignMissingHardpointIDs() =>
            AssignMissingComponentIDs(Hardpoints, "hardpoint");

        /// <summary>
        /// Assigns IDs to unnamed equipment without colliding with authored component identities.
        /// </summary>
        /// <param name="items">The components that need stable references.</param>
        /// <param name="prefix">The component type used to name equipment that lacks an ID.</param>
        private void AssignMissingComponentIDs(IReadOnlyList<ShipComponent> items, string prefix)
        {
            if (items?.Any(item => string.IsNullOrWhiteSpace(item.ComponentID)) != true)
                return;

            HashSet<string> usedIDs = new(StringComparer.Ordinal);
            foreach (ShipComponent component in Items)
            {
                usedIDs.Add(component.ComponentID);
                if (component is StarfighterBay { DockingPorts: { } ports })
                    foreach (DockingPort port in ports)
                        usedIDs.Add(port.ComponentID);
            }
            foreach (Hardpoint mount in Hardpoints)
                usedIDs.Add(mount.ComponentID);
            for (int index = 0; index < items.Count; index++)
            {
                ShipComponent item = items[index];
                if (!string.IsNullOrWhiteSpace(item.ComponentID))
                    continue;
                int suffix = index + 1;
                string id;
                do id = FormattableString.Invariant($"{prefix}-{suffix++}");
                while (!usedIDs.Add(id));
                item.ComponentID = id;
            }
        }

        /// <summary>
        /// Totals the rated power of working tractor emitters.
        /// </summary>
        /// <returns>The combined tractor power.</returns>
        internal int GetTractorPower()
        {
            int power = 0;
            foreach (ShipComponent component in Items)
                if (component is TractorBeam { IsOperational: true } beam)
                    power += beam.Power;
            return power;
        }

        /// <summary>
        /// Combines working engine thrust under the hull speed cap.
        /// </summary>
        /// <param name="limit">The ship-wide forward speed limit.</param>
        /// <returns>The current forward sublight rating.</returns>
        internal float GetSublightSpeed(float limit)
        {
            float available = 0;
            bool hasRatedEngines = false;
            bool hasEngine = false;
            bool hasWorkingEngine = false;
            foreach (ShipComponent component in Items)
            {
                if (component is not SublightEngine engine)
                    continue;
                hasEngine = true;
                hasWorkingEngine |= engine.IsOperational;
                if (engine.Thrust is not float thrust)
                    continue;
                hasRatedEngines = true;
                if (engine.IsOperational)
                    available += thrust;
            }
            if (hasRatedEngines)
                return Math.Min(limit, available);
            return hasEngine && !hasWorkingEngine ? 0 : limit;
        }

        /// <summary>
        /// Writes standalone and grouped mounts in equipment order.
        /// </summary>
        private List<IHardpointEntry> GroupHardpoints()
        {
            List<IHardpointEntry> entries = new();
            var groups = new Dictionary<string, HardpointGroup>(StringComparer.Ordinal);
            foreach (Hardpoint mount in Hardpoints)
            {
                if (mount.GroupID is not { } groupID)
                {
                    entries.Add(mount);
                    continue;
                }

                if (!groups.TryGetValue(groupID, out HardpointGroup group))
                {
                    group = new HardpointGroup { GroupID = groupID };
                    groups.Add(groupID, group);
                    entries.Add(group);
                }
                group.Hardpoints.Add(mount);
            }
            return entries;
        }

        /// <summary>
        /// Reads installed mounts and retains the firing group of each mount.
        /// </summary>
        private static List<Hardpoint> ReadHardpoints(List<IHardpointEntry> entries)
        {
            var mounts = new List<Hardpoint>();
            var groupIDs = new HashSet<string>(StringComparer.Ordinal);
            foreach (IHardpointEntry entry in entries ?? Enumerable.Empty<IHardpointEntry>())
            {
                switch (entry)
                {
                    case Hardpoint mount:
                        mount.GroupID = null;
                        mounts.Add(mount);
                        break;
                    case HardpointGroup group:
                        if (
                            string.IsNullOrWhiteSpace(group.GroupID) || !groupIDs.Add(group.GroupID)
                        )
                            throw new InvalidDataException(
                                $"Hardpoint group has an empty or repeated GroupID '{group.GroupID}'."
                            );
                        foreach (Hardpoint member in group.Hardpoints)
                        {
                            member.GroupID = group.GroupID;
                            mounts.Add(member);
                        }
                        break;
                }
            }
            return mounts;
        }
    }
}
