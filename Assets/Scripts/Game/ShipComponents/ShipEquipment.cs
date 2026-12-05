using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// The serialized equipment block. Existing combat callers consume the mounts in its flat order.
    /// </summary>
    [PersistableObject]
    internal sealed class ShipEquipment
    {
        [PersistableInlineCollection]
        public List<ShipComponent> Items { get; set; } = new();

        public HardpointLayout Hardpoints { get; set; }

        /// <summary>
        /// Gets the installed drives and assigns IDs to unnamed drives before recording slot damage.
        /// </summary>
        /// <param name="components">The ship's installed equipment.</param>
        /// <param name="mounts">The ship's installed hardpoints.</param>
        /// <returns>The drives in authored order.</returns>
        internal static Hyperdrive[] GetDriveSlots(
            IReadOnlyList<ShipComponent> components,
            IReadOnlyList<Hardpoint> mounts
        )
        {
            Hyperdrive[] drives = components.OfType<Hyperdrive>().ToArray();
            AssignMissingComponentIDs(components, mounts, drives, "hyperdrive");
            return drives;
        }

        /// <summary>
        /// Assigns IDs to unnamed equipment without colliding with authored component identities.
        /// </summary>
        /// <param name="components">The ship's installed equipment.</param>
        /// <param name="mounts">The ship's installed hardpoints.</param>
        /// <param name="items">The equipment that needs stable references.</param>
        /// <param name="prefix">The component type used to name equipment that lacks an ID.</param>
        internal static void AssignMissingComponentIDs(
            IReadOnlyList<ShipComponent> components,
            IReadOnlyList<Hardpoint> mounts,
            IReadOnlyList<ShipComponent> items,
            string prefix
        )
        {
            if (items?.Any(item => string.IsNullOrWhiteSpace(item.ComponentID)) != true)
                return;

            HashSet<string> usedIDs = new(StringComparer.Ordinal);
            foreach (ShipComponent component in components)
            {
                usedIDs.Add(component.ComponentID);
                if (component is StarfighterBay { DockingPorts: { } ports })
                    foreach (DockingPort port in ports)
                        usedIDs.Add(port.ComponentID);
            }
            if (mounts != null)
                foreach (Hardpoint mount in mounts)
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
        /// <param name="components">The installed ship components.</param>
        /// <returns>The combined tractor power.</returns>
        internal static int GetTractorPower(IReadOnlyList<ShipComponent> components)
        {
            int power = 0;
            foreach (ShipComponent component in components)
                if (component is TractorBeam { IsOperational: true } beam)
                    power += beam.Power;
            return power;
        }

        /// <summary>
        /// Combines working engine thrust under the hull speed cap.
        /// </summary>
        /// <param name="limit">The ship-wide forward speed limit.</param>
        /// <param name="components">The installed ship components.</param>
        /// <returns>The current forward sublight rating.</returns>
        internal static float GetSublightSpeed(float limit, IReadOnlyList<ShipComponent> components)
        {
            float available = 0;
            bool hasRatedEngines = false;
            bool hasEngine = false;
            bool hasWorkingEngine = false;
            foreach (ShipComponent component in components)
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
    }

    [PersistableObject]
    internal interface IHardpointEntry { }

    /// <summary>
    /// Mounts authored together as a firing group.
    /// </summary>
    [PersistableObject]
    internal sealed class HardpointGroup : IHardpointEntry
    {
        /// <summary>
        /// The stable key for this hardpoint group within its ship.
        /// </summary>
        [PersistableAttribute]
        public string GroupID { get; set; }

        [PersistableInlineCollection]
        public List<Hardpoint> Hardpoints { get; set; } = new();
    }

    /// <summary>
    /// The serialized ordering of standalone mounts and their groups.
    /// </summary>
    [PersistableObject]
    internal sealed class HardpointLayout
    {
        [PersistableInlineCollection]
        public List<IHardpointEntry> Entries { get; set; } = new();

        /// <summary>
        /// Builds the serialized hardpoint layout from the installed mounts.
        /// </summary>
        /// <param name="mounts">The installed mounts in their authored order.</param>
        /// <returns>The mounts in their standalone and grouped XML layout.</returns>
        internal static HardpointLayout FromMounts(IEnumerable<Hardpoint> mounts)
        {
            var layout = new HardpointLayout();
            var groups = new Dictionary<string, HardpointGroup>(StringComparer.Ordinal);
            foreach (Hardpoint mount in mounts)
            {
                if (mount.GroupID is not { } groupID)
                {
                    layout.Entries.Add(mount);
                    continue;
                }

                if (!groups.TryGetValue(groupID, out HardpointGroup group))
                {
                    group = new HardpointGroup { GroupID = groupID };
                    groups.Add(groupID, group);
                    layout.Entries.Add(group);
                }
                group.Hardpoints.Add(mount);
            }
            return layout;
        }

        /// <summary>
        /// Assigns group membership while reading the installed mounts.
        /// </summary>
        /// <returns>The flat list used by callers that inspect the weapons.</returns>
        internal List<Hardpoint> ToMounts()
        {
            var mounts = new List<Hardpoint>();
            var groupIDs = new HashSet<string>(StringComparer.Ordinal);
            foreach (IHardpointEntry entry in Entries)
            {
                switch (entry)
                {
                    case Hardpoint mount:
                        mount.GroupID = null;
                        mount.GroupUsesCooldowns = false;
                        mounts.Add(mount);
                        break;
                    case HardpointGroup group:
                        if (
                            string.IsNullOrWhiteSpace(group.GroupID) || !groupIDs.Add(group.GroupID)
                        )
                            throw new InvalidDataException(
                                $"Hardpoint group has an empty or repeated GroupID '{group.GroupID}'."
                            );
                        bool usesCooldowns = group.Hardpoints.Exists(member =>
                            member.HasAuthoredCooldown
                        );
                        foreach (Hardpoint member in group.Hardpoints)
                        {
                            member.GroupID = group.GroupID;
                            member.GroupUsesCooldowns = usesCooldowns;
                            mounts.Add(member);
                        }
                        break;
                }
            }
            return mounts;
        }
    }
}
