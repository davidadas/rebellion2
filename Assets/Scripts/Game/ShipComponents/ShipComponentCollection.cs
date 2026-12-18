using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// Owns a ship's installed components and hardpoints.
    /// </summary>
    [PersistableObject]
    internal sealed class ShipComponentCollection
    {
        [PersistableInlineCollection]
        public List<ShipComponent> Items { get; set; } = new();

        public List<Hardpoint> Hardpoints { get; set; } = new();

        /// <summary>
        /// Enumerates every bank on the matching mounts in authored order.
        /// </summary>
        /// <param name="arc">The optional ship-relative facing to include.</param>
        /// <param name="operationalOnly">Whether to skip disabled mounts.</param>
        /// <param name="campaignStarfighter">The campaign equipment policy, or null for live combat health.</param>
        /// <returns>The installed mounts paired with their banks.</returns>
        internal IEnumerable<(Hardpoint Mount, WeaponBank Bank)> EnumerateWeaponBanks(
            TacticalWeaponArc? arc = null,
            bool operationalOnly = true,
            bool? campaignStarfighter = null
        )
        {
            foreach (Hardpoint mount in Hardpoints)
            {
                if (
                    (
                        operationalOnly
                        && !(
                            campaignStarfighter is bool fighter
                                ? mount.IsOperationalInCampaign(fighter)
                                : mount.IsOperational
                        )
                    )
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
                yield return component;

            foreach (Hardpoint mount in Hardpoints)
                yield return mount;
        }

        /// <summary>
        /// Copies the installed components and hardpoints.
        /// </summary>
        /// <returns>The independent equipment.</returns>
        internal ShipComponentCollection CreateCopy() =>
            new()
            {
                Items = Items.ConvertAll(component => component.CreateCopy()),
                Hardpoints = Hardpoints.ConvertAll(mount => (Hardpoint)mount.CreateCopy()),
            };

        /// <summary>
        /// Reads the drives in their authored order.
        /// </summary>
        /// <returns>The installed drives.</returns>
        internal Hyperdrive[] GetDriveSlots() => Items.OfType<Hyperdrive>().ToArray();

        /// <summary>
        /// Reads the first rated hyperdrive in equipment order.
        /// </summary>
        /// <param name="operationalOnly">Whether to skip disabled drives.</param>
        /// <returns>The primary or backup rating, or zero when none qualifies.</returns>
        internal int GetHyperdriveRating(bool operationalOnly)
        {
            foreach (ShipComponent part in Items)
                if (
                    part is Hyperdrive { Rating: > 0 } drive
                    && (!operationalOnly || drive.IsOperational)
                )
                    return drive.Rating;
            return 0;
        }

        /// <summary>
        /// Reads the first rated drive available for campaign travel.
        /// </summary>
        /// <param name="isStarfighter">Whether the equipment belongs to a squadron.</param>
        /// <returns>The surviving primary or backup rating, or zero.</returns>
        internal int GetCampaignHyperdriveRating(bool isStarfighter)
        {
            foreach (ShipComponent part in Items)
                if (
                    part is Hyperdrive { Rating: > 0 } drive
                    && (drive.GetCampaignHealth(isStarfighter) ?? drive.Health) > 0
                )
                    return drive.Rating;
            return 0;
        }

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
            foreach (Hardpoint mount in Hardpoints)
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
        /// <param name="isStarfighter">Whether the equipment belongs to a squadron.</param>
        /// <returns>The current forward sublight rating.</returns>
        internal float GetSublightSpeed(float forwardSpeed, bool isStarfighter)
        {
            bool hasEngine = false;
            foreach (ShipComponent component in Items)
            {
                if (component is not SublightEngine engine)
                    continue;
                if (engine.IsOperationalInCampaign(isStarfighter))
                    return forwardSpeed;
                hasEngine = true;
            }
            return hasEngine ? 0 : forwardSpeed;
        }
    }
}
