using System.Collections.Generic;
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
    }

    [PersistableObject]
    internal interface IHardpointEntry { }

    /// <summary>
    /// Mounts authored together as a firing group.
    /// </summary>
    [PersistableObject]
    internal sealed class HardpointGroup : IHardpointEntry
    {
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
        /// Builds the serialized ordering of standalone and grouped mounts.
        /// </summary>
        /// <param name="mounts">The ship's installed hardpoints.</param>
        /// <returns>The layout to serialize.</returns>
        internal static HardpointLayout FromMounts(IEnumerable<Hardpoint> mounts)
        {
            var layout = new HardpointLayout();
            var groups = new Dictionary<int, HardpointGroup>();
            foreach (Hardpoint mount in mounts)
            {
                if (mount.GroupIndex is not int groupIndex)
                {
                    layout.Entries.Add(mount);
                    continue;
                }

                if (!groups.TryGetValue(groupIndex, out HardpointGroup group))
                {
                    group = new HardpointGroup();
                    groups.Add(groupIndex, group);
                    layout.Entries.Add(group);
                }
                group.Hardpoints.Add(mount);
            }
            return layout;
        }

        /// <summary>
        /// Reads the layout into installed mounts with group membership.
        /// </summary>
        /// <returns>The ordered list of mounts.</returns>
        internal List<Hardpoint> ToMounts()
        {
            var mounts = new List<Hardpoint>();
            int groupIndex = 0;
            foreach (IHardpointEntry entry in Entries)
            {
                switch (entry)
                {
                    case Hardpoint mount:
                        mounts.Add(mount);
                        break;
                    case HardpointGroup group:
                        foreach (Hardpoint member in group.Hardpoints)
                        {
                            member.GroupIndex = groupIndex;
                            mounts.Add(member);
                        }
                        groupIndex++;
                        break;
                }
            }
            return mounts;
        }
    }
}
