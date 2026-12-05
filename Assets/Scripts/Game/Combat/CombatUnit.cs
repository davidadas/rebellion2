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
        private CapitalShipSystemDamage _fighterDamage;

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
            internal IReadOnlyList<Hardpoint> Mounts { get; set; }
            internal TacticalWeaponArc Facing { get; set; }
            internal int FacingMask { get; set; }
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

            internal TacticalWeaponArc Arc { get; set; }
            internal int HardpointIndex { get; set; }
            internal Hardpoint Mount { get; set; }
            public double ReadyAtMilliseconds { get; set; }
            public bool FiringBurst { get; set; }
        }

        [PersistableMember(Name = "ShieldChargeByArc")]
        private float[] _shieldChargeByArc;

        private List<Hardpoint>[] _hardpointsByArc;
        private HashSet<string> _timedGroupIDs;
        private bool _hasCustomWeaponAim;

        public string SourceUnitInstanceID { get; set; }
        public bool HasPlanetaryProtection { get; internal set; }
        public int PayloadCount { get; internal set; }
        public int FighterCapacity { get; internal set; }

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
                _ => 2, // Older positional damage can be read before the unit.
            };
        public bool IsBattleStation => Unit is CapitalShip { CanDestroyPlanets: true };
        public int InitialSquadronSize => (Unit as Starfighter)?.CurrentSquadronSize ?? 0;
        public float InitialHull =>
            Unit is Starfighter fighter
                ? fighter.CurrentSquadronSize * 8
                : (Unit as CapitalShip)?.CurrentHullStrength ?? 0;
        public float TorpedoRange => (Unit as Starfighter)?.TorpedoRange ?? 0;
        public bool HasGravityWell => Unit is CapitalShip { HasGravityWell: true };
        public float CollisionRadius { get; internal set; }
        public float HalfHeight { get; internal set; }
        public Vector3 HullDimensions { get; internal set; }
        public Vector3 Position { get; internal set; }
        public Vector3 Heading { get; internal set; }
        public Vector3 Velocity { get; internal set; }
        public CombatUnitStatus Status { get; internal set; }
        public string CarrierID { get; internal set; }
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

        [PersistableMember(Name = "ComponentDamage")]
        [SuppressMessage("Roslynator", "RCS1213", Justification = "Used by the game serializer.")]
        private CapitalShipSystemDamage SavedFighterDamage
        {
            get => _unit is CapitalShip || _fighterDamage == null ? null : ComponentDamage;
            set => _fighterDamage = value;
        }

        private CapitalShipSystemDamage ComponentDamage
        {
            get
            {
                if (_unit is CapitalShip ship)
                {
                    ship.SystemDamage ??= new CapitalShipSystemDamage();
                    return ship.SystemDamage;
                }

                _fighterDamage ??= new CapitalShipSystemDamage();
                if (_unit is Starfighter fighter)
                    _fighterDamage.BindDrives(fighter.GetDriveSlots());
                return _fighterDamage;
            }
        }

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
        internal bool HasDirectionalShields => _shieldChargeByArc != null;

        public float AttackDelay { get; internal set; }
        public float MovementDelay { get; internal set; }
        public bool IsAlive => Hull > 0;

        public bool HasHyperdrive =>
            GetDamage(TacticalShipSystem.Hyperdrive) < CountInstalledHyperdrives();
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
        internal bool HasComponentDamage => Unit is CapitalShip || _fighterDamage != null;

        internal float SharedShieldCharge =>
            HasDirectionalShields ? Math.Max(0, Shields - SumDirectionalShields()) : Shields;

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
        /// Captures directional charge for a replica.
        /// </summary>
        /// <returns>A detached copy of the four facing values, when present.</returns>
        internal float[] CaptureDirectionalShieldCharge() =>
            _shieldChargeByArc == null ? null : (float[])_shieldChargeByArc.Clone();

        /// <summary>
        /// Updates the directional pools from a replica snapshot.
        /// </summary>
        /// <param name="charge">The four facing charges in clockwise order.</param>
        internal void RestoreDirectionalShieldCharge(float[] charge)
        {
            if (charge != null)
            {
                _shieldChargeByArc ??= new float[4];
                charge.CopyTo(_shieldChargeByArc, 0);
            }
        }

        /// <summary>
        /// Reads one facing before applying shared shield charge.
        /// </summary>
        /// <param name="arc">The facing to inspect.</param>
        /// <returns>The current charge for that facing.</returns>
        internal float GetDirectionalShieldCharge(TacticalWeaponArc arc) =>
            _shieldChargeByArc[(int)arc];

        /// <summary>
        /// Reads the directional and shared charge available against an incoming hit.
        /// </summary>
        /// <param name="arc">The direction of the hit.</param>
        /// <returns>The charge available against the hit.</returns>
        internal float GetShieldCharge(TacticalWeaponArc arc) =>
            HasDirectionalShields ? GetDirectionalShieldCharge(arc) + SharedShieldCharge : Shields;

        /// <summary>
        /// Updates a facing while preserving the shared charge.
        /// </summary>
        /// <param name="arc">The facing to recharge.</param>
        /// <param name="charge">The new directional charge.</param>
        internal void SetDirectionalShieldCharge(TacticalWeaponArc arc, float charge)
        {
            float shared = SharedShieldCharge;
            _shieldChargeByArc[(int)arc] = charge;
            SetSharedShieldCharge(shared);
        }

        /// <summary>
        /// Updates the shared charge and the total displayed for the ship.
        /// </summary>
        /// <param name="charge">The new shared charge.</param>
        internal void SetSharedShieldCharge(float charge) =>
            Shields = HasDirectionalShields ? SumDirectionalShields() + charge : charge;

        /// <summary>
        /// Spends the facing's charge before drawing from the shared pool.
        /// </summary>
        /// <param name="arc">The direction of the hit.</param>
        /// <param name="remainingCharge">The surviving charge for that direction and the shared pool.</param>
        internal void SetShieldChargeAfterHit(TacticalWeaponArc arc, float remainingCharge)
        {
            float shared = Math.Min(SharedShieldCharge, remainingCharge);
            _shieldChargeByArc[(int)arc] = remainingCharge - shared;
            SetSharedShieldCharge(shared);
        }

        /// <summary>
        /// Totals the charge retained by the four directional pools.
        /// </summary>
        /// <returns>The combined charge from the directional pools.</returns>
        private float SumDirectionalShields()
        {
            float total = 0;
            foreach (float charge in _shieldChargeByArc)
                total += charge;
            return total;
        }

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

            SourceUnitInstanceID = sourceUnit.InstanceID;
            _unit = (BaseSceneNode)sourceUnit.CreateCopy();
            if (sourceUnit is Starfighter)
                CarrierID = (sourceUnit.ParentNode as CapitalShip)?.InstanceID;
            else if (sourceUnit is CapitalShip ship)
            {
                FighterCapacity = ship.StarfighterCapacity;
                CapitalShip battleShip = (CapitalShip)_unit;
                List<Hardpoint> mounts = battleShip.GetHardpoints();
                ShipEquipment.AssignMissingComponentIDs(
                    battleShip.GetComponents(),
                    mounts,
                    mounts,
                    "hardpoint"
                );
            }
        }

        /// <summary>
        /// Gets installed mounts in authored order within one facing.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>The mounts facing that direction, in authored order.</returns>
        internal IReadOnlyList<Hardpoint> GetHardpointsFacing(TacticalWeaponArc arc)
        {
            EnsureWeaponLayout();
            return (uint)arc < 4 && _hardpointsByArc[(int)arc] is { } mounts
                ? mounts
                : Array.Empty<Hardpoint>();
        }

        /// <summary>
        /// Binds saved charge pools to the detached unit's current hardpoint groups.
        /// </summary>
        private void EnsureWeaponLayout()
        {
            if (_hardpointsByArc != null)
                return;

            var facings = new List<Hardpoint>[4];
            var poweredGroups = new List<IReadOnlyList<Hardpoint>>();
            if (Unit is CapitalShip ship)
            {
                List<Hardpoint> mounts = ship.GetHardpoints();
                foreach (Hardpoint mount in mounts)
                    if (mount.GroupID is { } group && mount.UsesTimedFire)
                        (_timedGroupIDs ??= new(StringComparer.Ordinal)).Add(group);

                foreach (Hardpoint mount in mounts)
                {
                    (facings[(int)mount.BatteryArc] ??= new()).Add(mount);
                    _hasCustomWeaponAim |=
                        mount.Weapon is { VolleyDamage: > 0 }
                        && (
                            mount.HasCustomFiringArc
                            || mount.UsesTimedFire
                                && mount.FacingDegrees != (int)mount.BatteryArc * 90
                        );
                }
                poweredGroups.AddRange(
                    mounts
                        .Where(mount => !mount.UsesTimedFire)
                        .GroupBy(mount =>
                            (mount.GroupID, Single: mount.GroupID == null ? mount : null)
                        )
                        .Select(group => group.ToArray())
                );
            }
            else if (Unit is Starfighter fighter)
            {
                List<Hardpoint> mounts = new()
                {
                    CreateSquadronMount(
                        HardpointWeaponType.LaserCannon,
                        fighter.LaserCannon * fighter.MaxSquadronSize,
                        fighter.LaserRange
                    ),
                    CreateSquadronMount(
                        HardpointWeaponType.IonCannon,
                        fighter.IonCannon * fighter.MaxSquadronSize,
                        fighter.IonRange
                    ),
                };
                facings[(int)TacticalWeaponArc.Forward] = mounts;
                poweredGroups.Add(mounts);
            }

            var groups =
                new List<(TacticalWeaponArc Facing, IReadOnlyList<Hardpoint> Mounts, int Mask)>();
            int coveredFacings = 0;
            foreach (IReadOnlyList<Hardpoint> mounts in poweredGroups)
            {
                TacticalWeaponArc facing = mounts[0].BatteryArc;
                int mask = 0;
                foreach (Hardpoint mount in mounts)
                    mask |= 1 << (int)mount.BatteryArc;
                RequiresPerMountBatteryAim |=
                    (coveredFacings & mask) != 0 || mask != 1 << (int)facing;
                coveredFacings |= mask;
                groups.Add((facing, mounts, mask));
            }

            // Ion disruption can discharge an empty facing. Its recovery still participates in
            // the fire-control readiness check and keeps the battle's firing draws in order.
            for (int arc = 0; arc < 4; arc++)
                if ((coveredFacings & (1 << arc)) == 0)
                    groups.Add(((TacticalWeaponArc)arc, Array.Empty<Hardpoint>(), 1 << arc));

            var ordered = groups.OrderBy(group => group.Facing).ToArray();
            if (_batteries == null)
                _batteries = ordered.Select(_ => new Battery()).ToList();
            else if (_batteries.Count != ordered.Length)
                throw new InvalidDataException(
                    $"Battery state for '{InstanceID}' does not match its equipment."
                );

            for (int index = 0; index < ordered.Length; index++)
            {
                (TacticalWeaponArc facing, IReadOnlyList<Hardpoint> mounts, int mask) = ordered[
                    index
                ];
                _batteries[index].Facing = facing;
                _batteries[index].Mounts = mounts;
                _batteries[index].FacingMask = mask;
            }
            foreach (int index in _batteryRechargeOrder)
                if ((uint)index >= (uint)_batteries.Count)
                    throw new InvalidDataException(
                        $"Battery recharge for '{InstanceID}' refers to an unknown group."
                    );

            _hardpointsByArc = facings;
        }

        /// <summary>
        /// Builds a single battery mount for a squadron's combined weapon rating.
        /// </summary>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="damage">The total damage for a full squadron.</param>
        /// <param name="range">The squadron's weapon range.</param>
        /// <returns>The mount for the squadron battery.</returns>
        private static Hardpoint CreateSquadronMount(
            HardpointWeaponType type,
            int damage,
            int range
        ) =>
            new()
            {
                GroupID = "squadron-guns",
                Weapon = new WeaponData
                {
                    WeaponType = type,
                    Projectile = new() { Damage = damage },
                    Range = range,
                },
            };

        /// <summary>
        /// Gets the mounts powered by one charge pool.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <returns>The group's mounts in authored order.</returns>
        internal IReadOnlyList<Hardpoint> GetBatteryMounts(int battery) =>
            _batteries[battery].Mounts;

        /// <summary>
        /// Gets the direction used to score the group's battery.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <returns>The direction of the group's first mount or its empty facing.</returns>
        internal TacticalWeaponArc GetBatteryFacing(int battery) => _batteries[battery].Facing;

        /// <summary>
        /// Checks whether this direction participates in the group's charge pool.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>Whether the group tracks charge for that direction.</returns>
        internal bool BatteryCoversFacing(int battery, TacticalWeaponArc arc) =>
            (_batteries[battery].FacingMask & (1 << (int)arc)) != 0;

        /// <summary>
        /// Checks whether the group can fire or has recovered from disruption.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <returns>Whether the group's charge pool is ready.</returns>
        internal bool IsBatteryReady(int battery) => _batteries[battery].Ready;

        /// <summary>
        /// Checks whether a mount shares a firing group with a bank using its own cooldown.
        /// </summary>
        /// <param name="mount">A mount in this unit's bound layout.</param>
        /// <returns>Whether the group is coordinated by the weapon scheduler.</returns>
        private bool IsTimedGroupMember(Hardpoint mount) =>
            mount.GroupID is { } groupID && _timedGroupIDs?.Contains(groupID) == true;

        /// <summary>
        /// Checks whether any group installed in this facing can fire.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>Whether at least one group scored in this direction is ready.</returns>
        public bool IsBatteryReady(TacticalWeaponArc arc)
        {
            for (int index = 0; index < BatteryCount; index++)
                if (GetBatteryFacing(index) == arc && IsBatteryReady(index))
                    return true;
            return false;
        }

        /// <summary>
        /// Resolves a saved component ID to its position in the detached ship's batteries.
        /// </summary>
        /// <param name="componentID">The ship-local hardpoint identity.</param>
        /// <returns>The current battery and index of the hardpoint.</returns>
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
                foreach (WeaponTimer timer in saved)
                {
                    (TacticalWeaponArc arc, int index) = GetHardpointLocation(timer.ComponentID);
                    Hardpoint mount = GetHardpointsFacing(arc)[index];
                    if (!mount.UsesTimedFire && !IsTimedGroupMember(mount))
                        throw new InvalidDataException(
                            $"Hardpoint '{timer.ComponentID}' on '{InstanceID}' has no scheduled firing group."
                        );
                    timer.Arc = arc;
                    timer.HardpointIndex = index;
                    timer.Mount = mount;
                }
                _weaponTimersBound = true;
                return saved;
            }

            _weaponTimersBound = true;
            for (int arc = 0; arc < 4; arc++)
            {
                IReadOnlyList<Hardpoint> hardpoints = GetHardpointsFacing((TacticalWeaponArc)arc);
                for (int index = 0; index < hardpoints.Count; index++)
                    if (hardpoints[index].UsesTimedFire || IsTimedGroupMember(hardpoints[index]))
                    {
                        _weaponTimers ??= new();
                        _weaponTimers.Add(
                            new()
                            {
                                ComponentID = hardpoints[index].ComponentID,
                                Arc = (TacticalWeaponArc)arc,
                                HardpointIndex = index,
                                Mount = hardpoints[index],
                            }
                        );
                    }
            }
            return _weaponTimers is { } timers ? timers : Array.Empty<WeaponTimer>();
        }

        /// <summary>
        /// Gets the next group at a given position in the recharge queue.
        /// </summary>
        /// <param name="index">The zero-based queue position.</param>
        /// <returns>The group's battery index.</returns>
        internal int GetQueuedBattery(int index) => _batteryRechargeOrder[index];

        /// <summary>
        /// Updates the charge and readiness of one firing group.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <param name="charge">The group's remaining charge.</param>
        /// <param name="ready">Whether the group can fire.</param>
        internal void SetBatteryCharge(int battery, float charge, bool ready = false)
        {
            _batteries[battery].Charge = charge;
            _batteries[battery].Ready = ready;
        }

        /// <summary>
        /// Removes a group from the recharge queue.
        /// </summary>
        /// <param name="index">The zero-based queue position.</param>
        internal void RemoveQueuedBattery(int index) => _batteryRechargeOrder.RemoveAt(index);

        /// <summary>
        /// Gets the charge stored by a single group.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <returns>The current charge.</returns>
        internal float GetBatteryCharge(int battery) => _batteries[battery].Charge;

        /// <summary>
        /// Gets the total charge stored by groups facing in this direction.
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
        /// Computes a group's full charge from its weapon ratings.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <returns>The amount of charge the group can store.</returns>
        internal float GetBatteryCapacity(int battery) =>
            (float)(
                GetBatteryWeaponStrength(battery, HardpointWeaponType.LaserCannon)
                + GetBatteryWeaponStrength(battery, HardpointWeaponType.IonCannon)
                + GetBatteryWeaponStrength(battery, HardpointWeaponType.Turbolaser)
            );

        /// <summary>
        /// Gets the combined recharge capacity of groups in this facing.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        /// <returns>The sum of the matching groups' charge capacities.</returns>
        public float GetBatteryCapacity(TacticalWeaponArc arc)
        {
            float total = 0;
            for (int index = 0; index < BatteryCount; index++)
                if (GetBatteryFacing(index) == arc)
                    total += GetBatteryCapacity(index);
            return total;
        }

        /// <summary>
        /// Totals the volley ratings of one weapon type in the group.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <returns>The matching volley damage.</returns>
        internal double GetBatteryWeaponStrength(int battery, HardpointWeaponType type) =>
            SumWeaponStrength(GetBatteryMounts(battery), type, batteryOnly: true);

        /// <summary>
        /// Gets the longest range of one weapon type in the group.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <returns>The maximum range, or zero for an absent weapon.</returns>
        internal float GetBatteryWeaponRange(int battery, HardpointWeaponType type) =>
            MaxWeaponRange(GetBatteryMounts(battery), type, batteryOnly: true);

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
        ) => SumWeaponStrength(GetHardpointsFacing(arc), type, batteryOnly);

        /// <summary>
        /// Adds the volley damage of matching weapons.
        /// </summary>
        /// <param name="mounts">The mounts to inspect.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="batteryOnly">Whether to include only charge-powered weapons.</param>
        /// <returns>The total damage before applying combat modifiers.</returns>
        private static double SumWeaponStrength(
            IReadOnlyList<Hardpoint> mounts,
            HardpointWeaponType type,
            bool batteryOnly
        )
        {
            double strength = 0;
            for (int index = 0; index < mounts.Count; index++)
                if (
                    mounts[index] is { IsOperational: true, Weapon: { } weapon } mount
                    && weapon.WeaponType == type
                    && (!batteryOnly || !mount.UsesTimedFire)
                )
                    strength += weapon.VolleyDamage;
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
        ) => MaxWeaponRange(GetHardpointsFacing(arc), type, batteryOnly);

        /// <summary>
        /// Finds the longest range of the matching mounts.
        /// </summary>
        /// <param name="mounts">The mounts to inspect.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="batteryOnly">Whether to include only charge-powered weapons.</param>
        /// <returns>The maximum range, or zero for an absent weapon.</returns>
        private static float MaxWeaponRange(
            IReadOnlyList<Hardpoint> mounts,
            HardpointWeaponType type,
            bool batteryOnly
        )
        {
            double? range = null;
            for (int index = 0; index < mounts.Count; index++)
                if (
                    mounts[index] is { IsOperational: true, Weapon: { } weapon } mount
                    && weapon.WeaponType == type
                    && (!batteryOnly || !mount.UsesTimedFire)
                )
                    range = range.HasValue ? Math.Max(range.Value, weapon.Range) : weapon.Range;
            return (float)range.GetValueOrDefault();
        }

        /// <summary>
        /// Discharges the matching weapon lane on groups in the specified facing.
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
        /// Spends charge for the current volley and queues the group to recharge.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <param name="strength">The volley rating to deduct from the charge pool.</param>
        internal void DischargeBattery(int battery, double strength)
        {
            SetBatteryCharge(battery, (float)((double)GetBatteryCharge(battery) - strength));
            QueueRecharge(battery);
        }

        /// <summary>
        /// Clears groups in the selected facing after a weapon-system disruption.
        /// </summary>
        /// <param name="arc">The ship-relative direction.</param>
        public void ClearBattery(TacticalWeaponArc arc)
        {
            for (int index = 0; index < BatteryCount; index++)
                if (BatteryCoversFacing(index, arc))
                    ClearBattery(index);
        }

        /// <summary>
        /// Disrupts a group's charge and queues it to recover.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
        internal void ClearBattery(int battery)
        {
            SetBatteryCharge(battery, 0);
            QueueRecharge(battery);
        }

        /// <summary>
        /// Adds a charge pool to the end of the recharge queue if needed.
        /// </summary>
        /// <param name="battery">The charge-powered group's index.</param>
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
            _shieldChargeByArc = null;
            if (Unit is CapitalShip { HasDirectionalShields: true } ship)
            {
                _shieldChargeByArc = new float[4];
                for (int index = 0; index < _shieldChargeByArc.Length; index++)
                    _shieldChargeByArc[index] = ship.GetShieldPool(
                        (TacticalWeaponArc)index
                    ).Capacity;
                SetSharedShieldCharge(ship.GetShieldPool(null).Capacity);
            }
            _weaponRecharge = weaponRechargeRate;
            _shieldRecharge = shieldRechargeRate;
            _movementBudget = movementBudget;
            _turnBonus = maneuverability;
            _tractorBudget = tractorPower;
            _damageControl = damageControlRating;
        }

        /// <summary>
        /// Captures the component damage for the campaign in the ship's equipment order.
        /// </summary>
        /// <returns>The component damage to commit with the battle result.</returns>
        public CapitalShipSystemDamage CaptureDamage()
        {
            CapitalShipSystemDamage damage = ComponentDamage.CreateCopy();
            damage.IncludeDriveSlots(DriveSlotCount);
            return damage;
        }

        /// <summary>
        /// Copies the damage recorded at each drive position.
        /// </summary>
        /// <returns>The independent drive damage array.</returns>
        internal int[] CaptureDriveDamage() => ComponentDamage.HyperdriveDamage;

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
        /// Counts the drives installed per the captured equipment.
        /// </summary>
        /// <returns>The number of valid drives in equipment order.</returns>
        private uint CountInstalledHyperdrives()
        {
            IReadOnlyList<ShipComponent> components = Unit switch
            {
                CapitalShip ship => ship.GetComponents(),
                Starfighter fighter => fighter.GetComponents(),
                _ => Array.Empty<ShipComponent>(),
            };
            uint count = 0;
            bool primary = true;
            for (int index = 0; index < components.Count; index++)
            {
                if (components[index] is not Hyperdrive drive)
                    continue;
                if (primary ? drive.Rating != 0 : drive.Rating > 0)
                    count++;
                primary = false;
            }
            return count;
        }

        /// <summary>
        /// Gets the accumulated damage level for a component.
        /// </summary>
        /// <param name="system">The component to inspect.</param>
        /// <returns>The component's damage level.</returns>
        public uint GetDamage(TacticalShipSystem system)
        {
            return unchecked((uint)ComponentDamage.GetCombatDamage(system));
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
            uint installed = CountInstalledHyperdrives();
            return installed == 0
                ? 0
                : (double)(
                    installed - Math.Min(installed, GetDamage(TacticalShipSystem.Hyperdrive))
                ) / installed;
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

        /// <summary>
        /// Gets stored damage at one drive position.
        /// </summary>
        /// <param name="index">The affected drive slot.</param>
        /// <returns>The damage stored at that slot.</returns>
        internal int GetDriveDamage(int index) => ComponentDamage.GetHyperdriveDamage(index);

        /// <summary>
        /// Stores damage at one drive position.
        /// </summary>
        /// <param name="index">The affected drive slot.</param>
        /// <param name="damage">The new damage there.</param>
        internal void SetDriveDamage(int index, int damage) =>
            ComponentDamage.SetHyperdriveDamage(index, damage);

        /// <summary>
        /// Sets the damage recorded for a component system.
        /// </summary>
        /// <param name="system">The affected component.</param>
        /// <param name="damage">The new damage level.</param>
        internal void SetSystemDamage(TacticalShipSystem system, uint damage) =>
            ComponentDamage.SetCombatDamage(system, unchecked((int)damage));

        /// <summary>
        /// Restores component damage and the exact damage to each installed drive.
        /// </summary>
        /// <param name="damage">Damage indexed by ship system.</param>
        /// <param name="driveDamage">Damage indexed by installed hyperdrive slot.</param>
        internal void RestoreComponentDamage(uint[] damage, int[] driveDamage)
        {
            ComponentDamage.HyperdriveDamage = driveDamage;
            for (int system = 0; system < (int)TacticalShipSystem.Hyperdrive; system++)
                SetSystemDamage((TacticalShipSystem)system, damage[system]);
        }
    }
}
