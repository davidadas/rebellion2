using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// Owns a ship's installed equipment and its ordered hardpoint groups.
    /// </summary>
    [PersistableObject]
    internal sealed class ShipComponentCollection
    {
        [PersistableInlineCollection]
        public List<ShipComponent> Items { get; set; } = new();

        public List<IHardpointEntry> Hardpoints { get; set; } = new();

        /// <summary>
        /// Enumerates the mounts in the order they were installed.
        /// </summary>
        /// <returns>The mounts, including members of each group.</returns>
        internal IEnumerable<Hardpoint> EnumerateHardpoints()
        {
            foreach (IHardpointEntry entry in Hardpoints)
            {
                if (entry is Hardpoint single)
                    yield return single;
                else if (entry is HardpointGroup group)
                    foreach (Hardpoint member in group.Hardpoints)
                        yield return member;
            }
        }

        /// <summary>
        /// Enumerates every bank on the matching mounts in authored order.
        /// </summary>
        /// <param name="arc">The optional ship-relative facing to include.</param>
        /// <param name="operationalOnly">Whether to skip disabled mounts.</param>
        /// <returns>The installed mounts paired with their banks.</returns>
        internal IEnumerable<(Hardpoint Mount, WeaponBank Bank)> EnumerateWeaponBanks(
            TacticalWeaponArc? arc = null,
            bool operationalOnly = true
        )
        {
            foreach (Hardpoint mount in EnumerateHardpoints())
            {
                if (
                    (operationalOnly && !mount.IsOperational)
                    || (arc.HasValue && mount.BatteryArc != arc.Value)
                    || mount.Banks is not { } banks
                )
                    continue;

                foreach (WeaponBank bank in banks)
                    if (bank != null)
                        yield return (mount, bank);
            }
        }

        /// <summary>
        /// Enumerates the ship's individually installed parts.
        /// </summary>
        /// <returns>The installed components and hardpoints.</returns>
        internal IEnumerable<ShipComponent> EnumerateComponents()
        {
            foreach (ShipComponent component in Items)
            {
                yield return component;
                if (component is StarfighterBay { DockingPorts: { } ports })
                    foreach (DockingPort port in ports)
                        yield return port;
            }

            foreach (Hardpoint mount in EnumerateHardpoints())
                yield return mount;
        }

        /// <summary>
        /// Copies the equipment and preserves each hardpoint's parent group.
        /// </summary>
        /// <returns>The independent equipment.</returns>
        internal ShipComponentCollection CreateCopy() =>
            new()
            {
                Items = Items.ConvertAll(component => component.CreateCopy()),
                Hardpoints = Hardpoints.ConvertAll<IHardpointEntry>(entry =>
                    entry is HardpointGroup group
                        ? group.CreateCopy()
                        : (Hardpoint)((Hardpoint)entry).CreateCopy()
                ),
            };

        /// <summary>
        /// Reads the drives in their authored order.
        /// </summary>
        /// <returns>The installed drives.</returns>
        internal Hyperdrive[] GetDriveSlots() => Items.OfType<Hyperdrive>().ToArray();

        /// <summary>
        /// Reads one drive in authored order.
        /// </summary>
        /// <param name="index">The zero-based drive slot.</param>
        /// <returns>The installed drive in that slot, or null.</returns>
        internal Hyperdrive GetDrive(int index)
        {
            foreach (ShipComponent part in Items)
                if (part is Hyperdrive drive && index-- == 0)
                    return drive;
            return null;
        }

        /// <summary>
        /// Gives programmatically installed equipment the identities needed by combat.
        /// </summary>
        internal void AssignMissingComponentIDs()
        {
            if (
                !EnumerateComponents()
                    .Any(part =>
                        string.IsNullOrWhiteSpace(part.ComponentID)
                        && ShipComponent.RequiresComponentID(part.GetType())
                    )
            )
                return;

            ShipComponent[] parts = EnumerateComponents().ToArray();
            HashSet<string> usedIDs = parts
                .Select(part => part.ComponentID)
                .ToHashSet(StringComparer.Ordinal);
            for (int index = 0; index < parts.Length; index++)
            {
                ShipComponent part = parts[index];
                if (
                    string.IsNullOrWhiteSpace(part.ComponentID)
                    && ShipComponent.RequiresComponentID(part.GetType())
                )
                    part.ComponentID = ReserveID(usedIDs, "component", index + 1);
            }
        }

        /// <summary>
        /// Assigns keys to programmatically installed banks within each hardpoint.
        /// </summary>
        internal void AssignMissingBankIDs()
        {
            foreach (Hardpoint mount in EnumerateHardpoints())
            {
                if (
                    mount.Banks is not { } banks
                    || !banks.Exists(bank => string.IsNullOrWhiteSpace(bank.BankID))
                )
                    continue;

                HashSet<string> usedIDs = banks
                    .Select(bank => bank.BankID)
                    .ToHashSet(StringComparer.Ordinal);
                for (int index = 0; index < banks.Count; index++)
                    if (string.IsNullOrWhiteSpace(banks[index].BankID))
                        banks[index].BankID = ReserveID(usedIDs, "bank", index + 1);
            }
        }

        /// <summary>
        /// Reserves an unused key within one ordered collection.
        /// </summary>
        /// <param name="usedIDs">The keys already assigned in the collection.</param>
        /// <param name="prefix">The name used when generating the key.</param>
        /// <param name="suffix">The initial number to try.</param>
        /// <returns>The reserved key.</returns>
        private static string ReserveID(HashSet<string> usedIDs, string prefix, int suffix)
        {
            string id;
            do id = FormattableString.Invariant($"{prefix}-{suffix++}");
            while (!usedIDs.Add(id));
            return id;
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
        /// Gets the hull's forward speed while an installed engine can run.
        /// </summary>
        /// <param name="forwardSpeed">The hull's authored forward speed.</param>
        /// <returns>The current forward sublight rating.</returns>
        internal float GetSublightSpeed(float forwardSpeed)
        {
            bool hasEngine = false;
            foreach (ShipComponent component in Items)
            {
                if (component is not SublightEngine engine)
                    continue;
                if (engine.IsOperational)
                    return forwardSpeed;
                hasEngine = true;
            }
            return hasEngine ? 0 : forwardSpeed;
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

        /// <summary>
        /// Copies the group and its mounts.
        /// </summary>
        /// <returns>The independent group.</returns>
        internal HardpointGroup CreateCopy() =>
            new()
            {
                GroupID = GroupID,
                Hardpoints = Hardpoints.ConvertAll(mount => (Hardpoint)mount.CreateCopy()),
            };
    }
}
