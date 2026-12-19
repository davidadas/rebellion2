using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Numerics;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Combat
{
    /// <summary>
    /// Identifies a unit's participation state in a tactical battle.
    /// </summary>
    public enum CombatUnitStatus
    {
        Docked,
        UnderConstruction,
        Active,
        Recovered,
        PreparingHyperspace,
        EnteringHyperspace,
        AwaitingWithdrawal,
        Withdrawn,
        Destroyed,
        AttackingBattleStation,
    }

    /// <summary>
    /// Identifies a ship system that can suffer damage or receive repairs in combat.
    /// </summary>
    public enum TacticalShipSystem
    {
        Shields,
        Weapons,
        TractorBeam,
        Engines,
        Hyperdrive,
    }

    /// <summary>
    /// Owns the independently mutable copy of one strategic battle participant.
    /// </summary>
    [PersistableObject]
    public sealed class CombatUnit
    {
        private BaseSceneNode _unit;

        [PersistableMember(Name = nameof(Unit))]
        [PersistableInclude(typeof(CapitalShip))]
        [PersistableInclude(typeof(Starfighter))]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private BaseSceneNode SavedUnit
        {
            get => _unit;
            set => _unit = value;
        }

        [PersistableMember(Name = "Batteries")]
        [PersistableCollectionItem(Name = "Battery")]
        private List<Battery> _batteries;

        [PersistableMember(Name = "BatteryRechargeOrder")]
        [PersistableCollectionItem(Name = "Index")]
        private List<int> _batteryRechargeOrder = new();

        [PersistableObject]
        private sealed class Battery
        {
            internal Hardpoint Mount { get; set; }
            internal TacticalWeaponArc Facing { get; set; }
            public float Charge { get; set; }
            public bool Ready { get; set; }
        }

        [PersistableMember(Name = "WeaponTimers")]
        private List<WeaponTimer> _weaponTimers;
        private bool _weaponTimersBound;

        [PersistableObject]
        internal sealed class WeaponTimer
        {
            [PersistableAttribute]
            public string ComponentID { get; set; }

            [PersistableAttribute]
            public string BankID { get; set; }

            internal TacticalWeaponArc Arc { get; set; }
            internal int HardpointIndex { get; set; }
            internal Hardpoint Mount { get; set; }
            internal WeaponBank Bank { get; set; }
            public double ReadyAtMilliseconds { get; set; }
            public bool FiringBurst { get; set; }
        }

        private List<Hardpoint>[] _hardpointsByArc;
        private bool _hasCustomWeaponAim;

        public bool HasPlanetaryProtection { get; internal set; }
        public int PayloadCount { get; internal set; }

        [PersistableIgnore]
        public BaseSceneNode Unit => _unit;

        public string InstanceID => Unit?.InstanceID;
        public string TypeID => Unit?.TypeID;
        public string DisplayName => Unit?.GetDisplayName();

        public CombatSide Side { get; internal set; }
        public bool IsFighter => Unit is Starfighter;
        internal int DriveSlotCount =>
            Unit switch
            {
                CapitalShip ship => ship.HyperdriveSlotCount,
                Starfighter fighter => fighter.HyperdriveSlotCount,
                _ => 0,
            };
        public bool IsBattleStation => Unit is CapitalShip { CanDestroyPlanets: true };
        public int InitialSquadronSize => (Unit as Starfighter)?.CurrentSquadronSize ?? 0;
        public float InitialHull =>
            Unit is Starfighter fighter
                ? fighter.CurrentSquadronSize * 8
                : (Unit as CapitalShip)?.CurrentHullStrength ?? 0;
        public float TorpedoRange =>
            (Unit as Starfighter)?.GetWeaponRange(
                HardpointWeaponType.TorpedoLauncher,
                liveHealth: true
            ) ?? 0;
        public bool HasGravityWell =>
            Unit is CapitalShip ship
            && ship.Components.Items.Exists(part =>
                part is GravityWellGenerator { IsOperational: true }
            );
        public float CollisionRadius { get; internal set; }
        public float HalfHeight { get; internal set; }
        public Vector3 HullDimensions { get; internal set; }
        public Vector3 Position { get; internal set; }
        public Vector3 Heading { get; internal set; }
        public Vector3 Velocity { get; internal set; }
        public CombatUnitStatus Status { get; internal set; }
        public string CarrierID { get; internal set; }

        [PersistableMember]
        internal CombatUnitStatus? ProvisionalRecoveryStatus { get; set; }

        public float HyperspaceMilliseconds { get; internal set; }
        public float TractorRestraint { get; internal set; }

        /// <summary>
        /// Gets whether the retained tractor-source chain contains any contributor, even with no current restraint.
        /// </summary>
        public bool HasTractorSources { get; internal set; }

        public float CommandBudget { get; internal set; }
        public float MaximumTurnRate { get; internal set; }
        public int Index { get; internal set; }
        public string TractorTargetID { get; internal set; }

        [PersistableMember]
        internal bool TractorCommandPending { get; set; }

        public Vector3 DesiredMovement { get; internal set; }
        public Vector3 DesiredHeading { get; internal set; }
        public float TurnRate { get; internal set; }
        public bool HasCollision { get; internal set; }

        [PersistableMember]
        internal float CollisionRecoveryTime { get; set; }

        [PersistableMember]
        internal int CollisionRecoveryPhase { get; set; }

        /// <summary>
        /// Gets whether the ordinary unit remains in an active display state, independently of hull strength.
        /// </summary>
        public bool IsActiveDisplayObject =>
            !IsBattleStation
            && Status is CombatUnitStatus.Active or CombatUnitStatus.PreparingHyperspace;
        public bool IsTargetable => IsActiveDisplayObject && IsAlive;
        public bool IsEngaged =>
            Status
                is CombatUnitStatus.Active
                    or CombatUnitStatus.PreparingHyperspace
                    or CombatUnitStatus.EnteringHyperspace
                    or CombatUnitStatus.AwaitingWithdrawal
                    or CombatUnitStatus.AttackingBattleStation;
        public int SquadronSize => IsAlive ? Math.Max((int)(Hull / 8), 1) : 0;

        [PersistableMember(Name = "WeaponRecharge")]
        private float _weaponRecharge;

        [PersistableMember(Name = "ShieldRecharge")]
        private float _shieldRecharge;

        [PersistableMember(Name = "MovementBudget")]
        private float _movementBudget;

        [PersistableMember(Name = "TractorBudget")]
        private float _tractorBudget;

        [PersistableMember(Name = "TurnBonus")]
        private float _turnBonus;

        [PersistableMember(Name = "DamageControl")]
        private float _damageControl;

        [PersistableMember(Name = "DamageEventCount")]
        private uint _damageEventCount;

        [PersistableMember(Name = "RepairMilliseconds")]
        private float _repairMilliseconds;

        [PersistableMember(Name = "ShieldLimit")]
        private float _shieldLimit;

        public float MaximumHull { get; private set; }
        public float Hull { get; internal set; }
        public float Shields { get; internal set; }
        public float MaximumShields => _shieldLimit;

        public float AttackDelay { get; internal set; }
        public float MovementDelay { get; internal set; }
        public bool IsAlive => Hull > 0;

        public bool HasHyperdrive => GetHyperdriveRatio() > 0;

        private bool? _receivesComponentDamage;

        /// <summary>
        /// Gets whether ordinary hits may generate a subsystem event for this combatant.
        /// </summary>
        internal bool ReceivesComponentDamage =>
            _receivesComponentDamage ??=
                Unit is not Starfighter fighter
                || fighter
                    .Components.EnumerateComponents()
                    .Any(part => part.CanBeDisabled(isStarfighter: true));
        public double HullFraction => (double)Hull / MaximumHull;

        internal float WeaponRechargeSample
        {
            get => _weaponRecharge;
            set => _weaponRecharge = value;
        }

        internal float ShieldRechargeSample
        {
            get => _shieldRecharge;
            set => _shieldRecharge = value;
        }

        internal float MovementBudget => _movementBudget;
        internal float TractorPower => _tractorBudget;
        internal float Maneuverability => _turnBonus;

        internal float ShieldLimit
        {
            get => _shieldLimit;
            set => _shieldLimit = value;
        }

        internal float RepairMilliseconds
        {
            get => _repairMilliseconds;
            set => _repairMilliseconds = value;
        }

        internal int QueuedBatteryCount => _batteryRechargeOrder.Count;
        internal int BatteryCount
        {
            get
            {
                EnsureWeaponLayout();
                return _batteries.Count;
            }
        }

        internal bool RequiresPerMountBatteryAim { get; private set; }

        internal float DamageControl => _damageControl;

        [PersistableIgnore]
        internal uint DamageEventCount
        {
            get => _damageEventCount;
            set => _damageEventCount = value;
        }

        /// <summary>
        /// Gets whether the detached ship carries a weapon with its own aiming angles.
        /// </summary>
        internal bool HasCustomWeaponAim
        {
            get
            {
                EnsureWeaponLayout();
                return _hasCustomWeaponAim;
            }
        }

        /// <summary>
        /// Captures the campaign unit state used for the duration of one battle.
        /// </summary>
        /// <param name="sourceUnit">The strategic capital ship or starfighter.</param>
        /// <returns>An independently mutable combat copy.</returns>
        public static CombatUnit Create(BaseSceneNode sourceUnit)
        {
            CombatUnit unit = new();
            unit.CaptureSource(sourceUnit);
            return unit;
        }

        /// <summary>
        /// Creates a battle unit for deserialization.
        /// </summary>
        public CombatUnit() { }

        /// <summary>
        /// Copies the campaign unit and its starting carrier association.
        /// </summary>
        /// <param name="sourceUnit">The campaign unit entering the battle.</param>
        private void CaptureSource(BaseSceneNode sourceUnit)
        {
            if (sourceUnit == null)
                throw new ArgumentNullException(nameof(sourceUnit));
            if (sourceUnit is not CapitalShip && sourceUnit is not Starfighter)
                throw new ArgumentException(
                    "Only capital ships and starfighters can enter a space battle.",
                    nameof(sourceUnit)
                );

            ShipComponentCollection components = sourceUnit switch
            {
                CapitalShip capital => capital.Components,
                Starfighter fighter => fighter.Components,
                _ => throw new InvalidOperationException(
                    "The combatant must have installed equipment."
                ),
            };
            components.AssignMissingComponentIDs();
            components.AssignMissingBankIDs();
            _unit = (BaseSceneNode)sourceUnit.CreateCopy();
            _unit.InstanceID = sourceUnit.InstanceID;
            if (sourceUnit is Starfighter)
                CarrierID = (sourceUnit.ParentNode as CapitalShip)?.InstanceID;
        }

        /// <summary>
        /// Gets installed mounts in authored order within one facing.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>The mounts facing that direction, in authored order.</returns>
        internal IReadOnlyList<Hardpoint> GetHardpointsFacing(TacticalWeaponArc arc)
        {
            EnsureWeaponLayout();
            if ((uint)arc >= 4 || _hardpointsByArc[(int)arc] is not { } mounts)
                return Array.Empty<Hardpoint>();

            if (Unit is Starfighter fighter)
                UpdateSquadronBanks(fighter, mounts[0]);
            return mounts;
        }

        /// <summary>
        /// Binds charge to each installed hardpoint in facing and authored order.
        /// </summary>
        private void EnsureWeaponLayout()
        {
            if (_hardpointsByArc != null)
                return;

            var facings = new List<Hardpoint>[4];
            if (Unit is CapitalShip ship)
            {
                foreach (Hardpoint mount in ship.Components.Hardpoints)
                {
                    (facings[(int)mount.BatteryArc] ??= new()).Add(mount);
                    _hasCustomWeaponAim |=
                        mount.Banks?.Exists(bank => bank is { VolleyDamage: > 0 }) == true
                        && (
                            mount.HasCustomFiringArc
                            || mount.UsesTimedFire
                                && mount.FacingDegrees != (int)mount.BatteryArc * 90
                        );
                }
            }
            else if (Unit is Starfighter)
            {
                facings[(int)TacticalWeaponArc.Forward] = new()
                {
                    new Hardpoint
                    {
                        Banks = new()
                        {
                            new()
                            {
                                WeaponType = HardpointWeaponType.LaserCannon,
                                Projectile = new(),
                            },
                            new()
                            {
                                WeaponType = HardpointWeaponType.IonCannon,
                                Projectile = new(),
                            },
                        },
                    },
                };
            }

            var layout = new List<(TacticalWeaponArc Facing, Hardpoint Mount)>();
            for (int arc = 0; arc < facings.Length; arc++)
            {
                int first = layout.Count;
                if (facings[arc] is { } mounts)
                    foreach (Hardpoint mount in mounts)
                        if (
                            !mount.UsesTimedFire
                            || mount.Banks.Exists(bank => bank is { UsesTimedFire: false })
                        )
                            layout.Add(((TacticalWeaponArc)arc, mount));

                // An empty facing still recovers from ion disruption.
                if (layout.Count == first)
                    layout.Add(((TacticalWeaponArc)arc, null));
                else if (layout.Count > first + 1)
                    RequiresPerMountBatteryAim = true;
            }

            if (_batteries == null)
                _batteries = layout.ConvertAll(_ => new Battery());
            else if (_batteries.Count != layout.Count)
                throw new InvalidDataException(
                    $"Battery state for '{InstanceID}' does not match its equipment."
                );

            for (int index = 0; index < layout.Count; index++)
            {
                (TacticalWeaponArc facing, Hardpoint mount) = layout[index];
                _batteries[index].Facing = facing;
                _batteries[index].Mount = mount;
            }
            foreach (int index in _batteryRechargeOrder)
                if ((uint)index >= (uint)_batteries.Count)
                    throw new InvalidDataException(
                        $"Battery recharge for '{InstanceID}' refers to an unknown charge pool."
                    );

            _hardpointsByArc = facings;
        }

        /// <summary>
        /// Totals the squadron's currently operational banks without replacing its charge pool.
        /// </summary>
        /// <param name="fighter">The squadron supplying the installed weapons.</param>
        /// <param name="squadronMount">The combined mount used by the forward charge pool.</param>
        private static void UpdateSquadronBanks(Starfighter fighter, Hardpoint squadronMount)
        {
            foreach (WeaponBank bank in squadronMount.Banks)
            {
                double strength = 0;
                double? range = 0;
                foreach (Hardpoint mount in fighter.Components.Hardpoints)
                {
                    strength = AddMountStrength(mount, bank.WeaponType, strength);
                    range = MaxMountRange(mount, bank.WeaponType, range);
                }
                bank.Range = range.GetValueOrDefault();
                bank.Projectile.Damage = strength * fighter.MaxSquadronSize;
            }
        }

        /// <summary>
        /// Gets the hardpoint drawing from this charge pool.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <returns>The hardpoint, or null for an empty facing.</returns>
        internal Hardpoint GetBatteryMount(int battery)
        {
            Hardpoint mount = _batteries[battery].Mount;
            if (mount != null && Unit is Starfighter fighter)
                UpdateSquadronBanks(fighter, mount);
            return mount;
        }

        /// <summary>
        /// Gets the direction used to score the charge pool.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <returns>The direction of the hardpoint or empty facing.</returns>
        internal TacticalWeaponArc GetBatteryFacing(int battery) => _batteries[battery].Facing;

        /// <summary>
        /// Checks whether the pool faces the given direction.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>Whether the pool tracks charge for that direction.</returns>
        internal bool BatteryCoversFacing(int battery, TacticalWeaponArc arc) =>
            GetBatteryFacing(battery) == arc;

        /// <summary>
        /// Checks whether the hardpoint can fire or the facing has recovered from disruption.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <returns>Whether the charge pool is ready.</returns>
        internal bool IsBatteryReady(int battery) => _batteries[battery].Ready;

        /// <summary>
        /// Checks whether any hardpoint facing this direction can fire.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>Whether any charge pool facing this direction is ready.</returns>
        public bool IsBatteryReady(TacticalWeaponArc arc)
        {
            for (int index = 0; index < BatteryCount; index++)
                if (GetBatteryFacing(index) == arc && IsBatteryReady(index))
                    return true;
            return false;
        }

        /// <summary>
        /// Resolves a saved component ID to its position among the ship's hardpoints.
        /// </summary>
        /// <param name="componentID">The ship-local hardpoint identity.</param>
        /// <returns>The facing and index of the hardpoint.</returns>
        internal (TacticalWeaponArc Arc, int Index) GetHardpointLocation(string componentID)
        {
            if (string.IsNullOrWhiteSpace(componentID))
                throw new InvalidDataException(
                    $"Battle unit '{InstanceID}' has an empty saved hardpoint ID."
                );

            (TacticalWeaponArc Arc, int Index)? location = null;
            for (int arc = 0; arc < 4; arc++)
            {
                IReadOnlyList<Hardpoint> hardpoints = GetHardpointsFacing((TacticalWeaponArc)arc);
                for (int index = 0; index < hardpoints.Count; index++)
                    if (hardpoints[index].ComponentID == componentID)
                    {
                        if (location.HasValue)
                            throw new InvalidDataException(
                                $"Battle unit '{InstanceID}' repeats hardpoint '{componentID}'."
                            );
                        location = ((TacticalWeaponArc)arc, index);
                    }
            }

            return location
                ?? throw new InvalidDataException(
                    $"Battle unit '{InstanceID}' has no hardpoint '{componentID}'."
                );
        }

        /// <summary>
        /// Binds one live timer to each independently configured weapon on the detached ship.
        /// </summary>
        /// <returns>Timers bound to the unit's independently fired weapons.</returns>
        internal IReadOnlyList<WeaponTimer> GetWeaponTimers()
        {
            if (_weaponTimersBound)
                return _weaponTimers is { } bound ? bound : Array.Empty<WeaponTimer>();

            if (_weaponTimers is { } saved)
            {
                HashSet<(string ComponentID, string BankID)> identities = new();
                foreach (WeaponTimer timer in saved)
                {
                    (TacticalWeaponArc arc, int index) = GetHardpointLocation(timer.ComponentID);
                    Hardpoint mount = GetHardpointsFacing(arc)[index];
                    WeaponBank bank = mount.Banks?.Find(candidate =>
                        candidate.BankID == timer.BankID
                    );
                    if (
                        string.IsNullOrWhiteSpace(timer.BankID)
                        || bank?.UsesTimedFire != true
                        || !identities.Add((timer.ComponentID, timer.BankID))
                    )
                        throw new InvalidDataException(
                            $"Hardpoint '{timer.ComponentID}' on '{InstanceID}' has an invalid or repeated timed bank '{timer.BankID}'."
                        );
                    timer.Arc = arc;
                    timer.HardpointIndex = index;
                    timer.Mount = mount;
                    timer.Bank = bank;
                }
                _weaponTimersBound = true;
                return saved;
            }

            List<WeaponTimer> timers = null;
            for (int arc = 0; arc < 4; arc++)
            {
                IReadOnlyList<Hardpoint> hardpoints = GetHardpointsFacing((TacticalWeaponArc)arc);
                for (int index = 0; index < hardpoints.Count; index++)
                {
                    Hardpoint mount = hardpoints[index];
                    if (mount.Banks is not { } banks)
                        continue;

                    foreach (WeaponBank bank in banks)
                    {
                        if (bank?.UsesTimedFire != true)
                            continue;
                        timers ??= new();
                        timers.Add(
                            new()
                            {
                                ComponentID = mount.ComponentID,
                                BankID = bank.BankID,
                                Arc = (TacticalWeaponArc)arc,
                                HardpointIndex = index,
                                Mount = mount,
                                Bank = bank,
                            }
                        );
                    }
                }
            }
            _weaponTimers = timers;
            _weaponTimersBound = true;
            return timers is not null ? timers : Array.Empty<WeaponTimer>();
        }

        /// <summary>
        /// Gets the charge pool at the given position in the recharge queue.
        /// </summary>
        /// <param name="index">The zero-based queue position.</param>
        /// <returns>The charge pool index.</returns>
        internal int GetQueuedBattery(int index) => _batteryRechargeOrder[index];

        /// <summary>
        /// Updates the charge and readiness of one charge pool.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <param name="charge">The remaining charge.</param>
        /// <param name="ready">Whether the pool is ready.</param>
        internal void SetBatteryCharge(int battery, float charge, bool ready = false)
        {
            _batteries[battery].Charge = charge;
            _batteries[battery].Ready = ready;
        }

        /// <summary>
        /// Removes a charge pool from the recharge queue.
        /// </summary>
        /// <param name="index">The zero-based queue position.</param>
        internal void RemoveQueuedBattery(int index) => _batteryRechargeOrder.RemoveAt(index);

        /// <summary>
        /// Gets the charge stored by one hardpoint.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <returns>The current charge.</returns>
        internal float GetBatteryCharge(int battery) => _batteries[battery].Charge;

        /// <summary>
        /// Gets the total charge facing this direction.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>The sum of the matching charge pools.</returns>
        public float GetBatteryCharge(TacticalWeaponArc arc)
        {
            float total = 0;
            for (int index = 0; index < BatteryCount; index++)
                if (GetBatteryFacing(index) == arc)
                    total += GetBatteryCharge(index);
            return total;
        }

        /// <summary>
        /// Computes a hardpoint's full charge from its weapon ratings.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <returns>The amount of charge the hardpoint can store.</returns>
        internal float GetBatteryCapacity(int battery)
        {
            Hardpoint mount = GetBatteryMount(battery);
            return (float)(
                AddMountStrength(
                    mount,
                    HardpointWeaponType.LaserCannon,
                    0,
                    batteryOnly: true,
                    operationalOnly: false
                )
                + AddMountStrength(
                    mount,
                    HardpointWeaponType.IonCannon,
                    0,
                    batteryOnly: true,
                    operationalOnly: false
                )
                + AddMountStrength(
                    mount,
                    HardpointWeaponType.Turbolaser,
                    0,
                    batteryOnly: true,
                    operationalOnly: false
                )
            );
        }

        /// <summary>
        /// Gets the combined recharge capacity of hardpoints in this facing.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>The sum of the matching charge capacities.</returns>
        public float GetBatteryCapacity(TacticalWeaponArc arc)
        {
            float total = 0;
            for (int index = 0; index < BatteryCount; index++)
                if (GetBatteryFacing(index) == arc && GetBatteryMount(index)?.IsOperational == true)
                    total += GetBatteryCapacity(index);
            return total;
        }

        /// <summary>
        /// Totals the volley ratings of one weapon type on the hardpoint.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <returns>The matching volley damage.</returns>
        internal double GetBatteryWeaponStrength(int battery, HardpointWeaponType type) =>
            AddMountStrength(GetBatteryMount(battery), type, 0, batteryOnly: true);

        /// <summary>
        /// Gets the longest range of one weapon type on the hardpoint.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <returns>The maximum range, or zero for an absent weapon.</returns>
        internal float GetBatteryWeaponRange(int battery, HardpointWeaponType type) =>
            (float)
                MaxMountRange(GetBatteryMount(battery), type, null, batteryOnly: true)
                    .GetValueOrDefault();

        /// <summary>
        /// Reads the combined rating for a weapon in one battery arc.
        /// </summary>
        /// <param name="arc">The requested ship-relative weapon arc.</param>
        /// <param name="weapon">The weapon type on the authored mounts.</param>
        /// <returns>The weapon strength across matching mounts.</returns>
        public double GetWeaponStrength(TacticalWeaponArc arc, HardpointWeaponType weapon) =>
            GetWeaponStrength(arc, weapon, batteryOnly: false);

        /// <summary>
        /// Reads the range of a weapon in one battery arc.
        /// </summary>
        /// <param name="arc">The requested ship-relative weapon arc.</param>
        /// <param name="weapon">The weapon type on the authored mounts.</param>
        /// <returns>The matching weapon range, or zero when absent.</returns>
        public float GetWeaponRange(TacticalWeaponArc arc, HardpointWeaponType weapon) =>
            GetWeaponRange(arc, weapon, batteryOnly: false);

        /// <summary>
        /// Totals the strength of charge-powered mounts of one weapon type in the given direction.
        /// </summary>
        /// <param name="arc">Battery direction.</param>
        /// <param name="weapon">Weapon type to include.</param>
        /// <returns>The combined volley damage.</returns>
        internal double GetBatteryWeaponStrength(
            TacticalWeaponArc arc,
            HardpointWeaponType weapon
        ) => GetWeaponStrength(arc, weapon, batteryOnly: true);

        /// <summary>
        /// Finds the longest range among charge-powered mounts of one weapon type.
        /// </summary>
        /// <param name="arc">Battery direction.</param>
        /// <param name="weapon">Weapon type to include.</param>
        /// <returns>The maximum range of the matching mounts.</returns>
        internal float GetBatteryWeaponRange(TacticalWeaponArc arc, HardpointWeaponType weapon) =>
            GetWeaponRange(arc, weapon, batteryOnly: true);

        /// <summary>
        /// Totals weapon ratings across the mounts facing one direction.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="batteryOnly">Whether to include only charge-powered weapons.</param>
        /// <returns>The combined volley damage of the matching mounts.</returns>
        private double GetWeaponStrength(
            TacticalWeaponArc arc,
            HardpointWeaponType type,
            bool batteryOnly
        )
        {
            double strength = 0;
            IReadOnlyList<Hardpoint> mounts = GetHardpointsFacing(arc);
            for (int index = 0; index < mounts.Count; index++)
                strength = AddMountStrength(mounts[index], type, strength, batteryOnly);
            return strength;
        }

        /// <summary>
        /// Adds the volley damage of the matching banks on one hardpoint.
        /// </summary>
        /// <param name="mount">The hardpoint to inspect.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="strength">The damage already counted for this direction.</param>
        /// <param name="batteryOnly">Whether to skip independently timed banks.</param>
        /// <param name="operationalOnly">Whether to skip a disabled mount.</param>
        /// <returns>The total damage before applying combat modifiers.</returns>
        private static double AddMountStrength(
            Hardpoint mount,
            HardpointWeaponType type,
            double strength,
            bool batteryOnly = false,
            bool operationalOnly = true
        )
        {
            if (mount is { Banks: { } banks } && (!operationalOnly || mount.IsOperational))
                foreach (WeaponBank bank in banks)
                    if (bank?.WeaponType == type && (!batteryOnly || !bank.UsesTimedFire))
                        strength += bank.VolleyDamage;
            return strength;
        }

        /// <summary>
        /// Gets the longest matching weapon range in one direction.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="batteryOnly">Whether to include only charge-powered weapons.</param>
        /// <returns>The maximum range, or zero for an absent weapon.</returns>
        private float GetWeaponRange(
            TacticalWeaponArc arc,
            HardpointWeaponType type,
            bool batteryOnly
        )
        {
            double? range = null;
            IReadOnlyList<Hardpoint> mounts = GetHardpointsFacing(arc);
            for (int index = 0; index < mounts.Count; index++)
                range = MaxMountRange(mounts[index], type, range, batteryOnly);
            return (float)range.GetValueOrDefault();
        }

        /// <summary>
        /// Finds the longest range of the matching banks on one hardpoint.
        /// </summary>
        /// <param name="mount">The hardpoint to inspect.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="range">The maximum range already measured for this direction.</param>
        /// <param name="batteryOnly">Whether to skip independently timed banks.</param>
        /// <returns>The maximum range, or null when the weapon is absent.</returns>
        private static double? MaxMountRange(
            Hardpoint mount,
            HardpointWeaponType type,
            double? range,
            bool batteryOnly = false
        )
        {
            if (mount is { IsOperational: true, Banks: { } banks })
                foreach (WeaponBank bank in banks)
                    if (bank?.WeaponType == type && (!batteryOnly || !bank.UsesTimedFire))
                        range = range.HasValue ? Math.Max(range.Value, bank.Range) : bank.Range;
            return range;
        }

        /// <summary>
        /// Discharges the matching weapon lane for every charge pool in the specified facing.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <param name="weapon">The weapon type to include.</param>
        public void DischargeBattery(TacticalWeaponArc arc, HardpointWeaponType weapon)
        {
            for (int index = 0; index < BatteryCount; index++)
                if (GetBatteryFacing(index) == arc)
                    DischargeBattery(index, GetBatteryWeaponStrength(index, weapon));
        }

        /// <summary>
        /// Spends charge for the current volley and queues the pool to recharge.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        /// <param name="strength">The volley rating to deduct from the charge pool.</param>
        internal void DischargeBattery(int battery, double strength)
        {
            SetBatteryCharge(battery, (float)((double)GetBatteryCharge(battery) - strength));
            QueueRecharge(battery);
        }

        /// <summary>
        /// Clears charge pools in the selected facing after a weapon-system disruption.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        public void ClearBattery(TacticalWeaponArc arc)
        {
            for (int index = 0; index < BatteryCount; index++)
                if (BatteryCoversFacing(index, arc))
                    ClearBattery(index);
        }

        /// <summary>
        /// Disrupts a hardpoint's charge and queues it to recover.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        internal void ClearBattery(int battery)
        {
            SetBatteryCharge(battery, 0);
            QueueRecharge(battery);
        }

        /// <summary>
        /// Adds a charge pool to the end of the recharge queue if needed.
        /// </summary>
        /// <param name="battery">The charge pool index.</param>
        private void QueueRecharge(int battery)
        {
            if (!_batteryRechargeOrder.Contains(battery))
                _batteryRechargeOrder.Add(battery);
        }

        /// <summary>
        /// Captures one unit's combat system values before the battle begins.
        /// </summary>
        /// <param name="maximumHull">The complete unit's hull pool.</param>
        /// <param name="currentHull">The surviving hull pool at entry.</param>
        /// <param name="maximumShields">The complete shield pool.</param>
        /// <param name="weaponRechargeRate">The capital ship's weapon recharge rate.</param>
        /// <param name="shieldRechargeRate">The capital ship's shield recharge rate.</param>
        /// <param name="movementBudget">The unit's initial movement budget.</param>
        /// <param name="maneuverability">The unit's maneuverability rating.</param>
        /// <param name="tractorPower">The unit's tractor beam strength.</param>
        /// <param name="damageControlRating">The damage-control repair chance out of 100.</param>
        internal void InitializeCombatPools(
            float maximumHull,
            float currentHull,
            float maximumShields,
            float weaponRechargeRate,
            float shieldRechargeRate,
            float movementBudget,
            float maneuverability,
            float tractorPower,
            float damageControlRating
        )
        {
            AttackDelay = MovementDelay = _repairMilliseconds = 0;
            _damageEventCount = 0;
            MaximumHull = maximumHull;
            Hull = currentHull;
            _shieldLimit = maximumShields;
            Shields = maximumShields;
            _weaponRecharge = weaponRechargeRate;
            _shieldRecharge = shieldRechargeRate;
            _movementBudget = movementBudget;
            _turnBonus = maneuverability;
            _tractorBudget = tractorPower;
            _damageControl = damageControlRating;
        }

        /// <summary>
        /// Checks whether the captured unit has a drive at the given position.
        /// </summary>
        /// <param name="index">The drive index.</param>
        /// <returns>Whether that drive participates in tactical combat.</returns>
        internal bool HasHyperdriveAt(int index)
        {
            int rating = Unit switch
            {
                CapitalShip ship => ship.GetHyperdriveRating(index),
                Starfighter fighter => fighter.GetHyperdrive(index)?.Rating ?? 0,
                _ => 0,
            };
            return index == 0 ? rating != 0 : rating > 0;
        }

        /// <summary>
        /// Scales a value by the remaining hull, rounding after the multiplication and division.
        /// </summary>
        /// <param name="value">The complete unit's value.</param>
        /// <returns>The hull-scaled value.</returns>
        public float ScaleByHull(float value) => (float)((double)Hull * value / MaximumHull);

        /// <summary>
        /// Compares the current shield pool with the current shield limit.
        /// </summary>
        /// <returns>The shield fraction, or zero when its limit is zero or unordered.</returns>
        public double GetShieldFraction() =>
            _shieldLimit == 0 || float.IsNaN(_shieldLimit) ? 0 : (double)Shields / _shieldLimit;

        /// <summary>
        /// Compares remaining installed hyperdrives with the complete drive count.
        /// </summary>
        /// <returns>The available drive fraction, or zero when no drives are installed.</returns>
        public double GetHyperdriveRatio()
        {
            IReadOnlyList<ShipComponent> components = Unit switch
            {
                CapitalShip ship => ship.GetComponents(),
                Starfighter fighter => fighter.GetComponents(),
                _ => Array.Empty<ShipComponent>(),
            };
            int installed = 0;
            int working = 0;
            int driveSlot = 0;
            foreach (ShipComponent part in components)
            {
                if (part is not Hyperdrive drive)
                    continue;
                if (driveSlot++ == 0 ? drive.Rating == 0 : drive.Rating <= 0)
                    continue;
                installed++;
                if (drive.IsOperational)
                    working++;
            }
            return installed == 0 ? 0 : (double)working / installed;
        }

        /// <summary>
        /// Applies the temporary delays from a queued ion disruption.
        /// </summary>
        /// <param name="attackDelay">The additional attack delay in seconds.</param>
        /// <param name="movementDelay">The additional movement delay in seconds.</param>
        public void ApplyDisruption(float attackDelay, float movementDelay)
        {
            AttackDelay += attackDelay;
            MovementDelay += movementDelay;
        }

        /// <summary>
        /// Clears the unit's hull when its deactivation command is applied.
        /// </summary>
        public void Destroy() => Hull = 0;

        /// <summary>
        /// Removes hull directly and clears a living unit's shields during a staged attack sequence.
        /// </summary>
        /// <param name="loss">The hull loss, independent of shields.</param>
        public void ApplyHullLoss(float loss)
        {
            if (!IsAlive)
            {
                Hull = 0;
                return;
            }
            double remaining = (double)Hull - loss;
            Shields = 0;
            Hull = remaining > 0 ? (float)remaining : 0;
        }

        /// <summary>
        /// Restores the pools captured when a staged fighter attack began.
        /// </summary>
        /// <param name="hull">The captured hull strength.</param>
        /// <param name="shields">The captured shield strength.</param>
        public void RestorePools(float hull, float shields)
        {
            Hull = hull;
            Shields = shields;
        }
    }
}
