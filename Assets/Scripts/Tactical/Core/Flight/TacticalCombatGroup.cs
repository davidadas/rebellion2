using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;

namespace Rebellion.Tactical
{
    /// <summary>
    /// Owns the orders, navigation points, target lists, and formation of a tactical group.
    /// </summary>
    public sealed partial class TacticalCombatGroup
    {
        private const float _firingLaneTolerance = 5;
        private static readonly Comparer<CombatUnit> _registrationComparer =
            Comparer<CombatUnit>.Create(CompareRegistration);
        private readonly List<CombatUnit> _members = new();
        private readonly List<CombatUnit> _requestedMembers = new();
        private readonly List<CombatUnit> _targets = new();
        private readonly List<CombatUnit> _firingTargets = new();
        private readonly List<Vector3> _waypoints = new();
        private readonly List<CombatUnit> _requestedTargets = new();
        private readonly List<Vector3> _requestedWaypoints = new();
        private float _orbitPhase;
        private bool _primaryTargetLost;
        private Vector3 _attackApproachDirection;
        public int ID { get; }
        public CombatSide Side { get; }
        public Vector3 SideLane { get; }
        public TacticalCombatFormation Formation { get; }
        public TacticalCombatEngagement Engagement { get; } = new();
        public TacticalCombatAttackRun AttackRun { get; internal set; }
        public TacticalCombatOrder Order { get; private set; }
        public TacticalCombatOrder ActiveOrder { get; private set; }
        internal bool HasBattleStationAttackOrder =>
            Order == TacticalCombatOrder.AttackBattleStation
            || ActiveOrder == TacticalCombatOrder.AttackBattleStation;
        public event Action<TacticalCombatGroup, TacticalCombatOrder> OrderRequested;
        public bool CloseAttack { get; private set; }
        public bool ActiveCloseAttack { get; private set; }
        public event Action<TacticalCombatGroup, bool> AttackModeRequested;
        public TacticalCombatGroupKind Kind { get; }
        public bool IsFighterGroup => Kind == TacticalCombatGroupKind.Fighter;
        public int FighterCategory { get; internal set; } = 4;
        public TacticalCombatFormationKind RequestedFormation { get; private set; }
        public bool IsAutomated { get; internal set; }
        public bool HasWaypoints => _waypoints.Count != 0;

        /// <summary>
        /// Gets the first applied navigation point without exposing later requested route changes.
        /// </summary>
        public Vector3? PrimaryWaypoint => _waypoints.Count > 0 ? _waypoints[0] : null;
        public CombatUnit PrimaryTarget => _targets.Count > 0 ? _targets[0] : null;
        public IReadOnlyList<CombatUnit> ComputedTargets { get; }
        public IReadOnlyList<CombatUnit> Targets { get; }
        public IReadOnlyList<CombatUnit> RequestedTargets { get; }
        public IReadOnlyList<Vector3> RequestedWaypoints { get; }
        public IReadOnlyList<CombatUnit> Members { get; }
        public IReadOnlyList<CombatUnit> RequestedMembers { get; }
        public CombatUnit PrimaryMember { get; private set; }
        public CombatUnit RequestedLeader { get; private set; }
        public event Action<CombatUnit> HyperspaceRequested;
        internal event Action<TacticalCombatGroup, CombatUnit> TargetLost;
        public event Action<TacticalCombatGroup> NavigationCompleted;

        /// <summary>
        /// Creates a capital-ship or fighter group from an ordered deployment roster.
        /// </summary>
        /// <param name="id">The battle-local group identifier.</param>
        /// <param name="units">The initial members.</param>
        /// <param name="sideLane">The side's forward direction.</param>
        public TacticalCombatGroup(int id, IReadOnlyList<CombatUnit> units, Vector3 sideLane)
            : this(
                id,
                ValidateMembers(units),
                sideLane,
                units[0].IsFighter
                    ? TacticalCombatGroupKind.Fighter
                    : TacticalCombatGroupKind.Command
            )
        {
            foreach (CombatUnit unit in units)
            {
                AddRequestedMember(unit);
                AddMember(unit);
            }
        }

        /// <summary>
        /// Creates a requested group whose first member joins the active roster at command dispatch.
        /// </summary>
        /// <param name="id">The battle-local group identifier.</param>
        /// <param name="first">The requested leader.</param>
        /// <param name="sideLane">The side's forward direction.</param>
        internal TacticalCombatGroup(int id, CombatUnit first, Vector3 sideLane)
            : this(id, first, sideLane, TacticalCombatGroupKind.Command) { }

        /// <summary>
        /// Creates a group's marker and requested leader without assigning applied ownership.
        /// </summary>
        /// <param name="id">The battle-local group identifier.</param>
        /// <param name="first">The requested leader.</param>
        /// <param name="sideLane">The side's forward direction.</param>
        /// <param name="kind">The command or deployed fighter group kind.</param>
        private TacticalCombatGroup(
            int id,
            CombatUnit first,
            Vector3 sideLane,
            TacticalCombatGroupKind kind
        )
        {
            ID = id;
            Side = first.Side;
            SideLane = sideLane;
            Kind = kind;
            Formation = new TacticalCombatFormation(
                IsFighterGroup
                    ? TacticalCombatFormationKind.Direct
                    : TacticalCombatFormationKind.Line,
                new[] { first },
                sideLane
            );
            RequestedLeader = first;
            RequestedFormation = Formation.Kind;
            Members = _members.AsReadOnly();
            RequestedMembers = _requestedMembers.AsReadOnly();
            ComputedTargets = _firingTargets.AsReadOnly();
            Targets = _targets.AsReadOnly();
            RequestedTargets = _requestedTargets.AsReadOnly();
            RequestedWaypoints = _requestedWaypoints.AsReadOnly();
            AddRequestedMember(first);
        }

        /// <summary>
        /// Captures the registered group, including requested orders due in later command intervals.
        /// </summary>
        /// <param name="deployed">Whether creation has applied to the active group's roster.</param>
        /// <returns>The stored group state.</returns>
        internal ActiveBattle.GroupState CaptureState(bool deployed) =>
            new()
            {
                ID = ID,
                Side = Side,
                Kind = Kind,
                Deployed = deployed,
                FighterCategory = FighterCategory,
                PrimaryMemberID = PrimaryMember?.InstanceID,
                RequestedLeaderID = RequestedLeader?.InstanceID,
                Order = Order,
                ActiveOrder = ActiveOrder,
                CloseAttack = CloseAttack,
                ActiveCloseAttack = ActiveCloseAttack,
                RequestedFormation = RequestedFormation,
                OrbitPhase = _orbitPhase,
                PrimaryTargetLost = _primaryTargetLost,
                AttackApproachDirection =
                    _attackApproachDirection == Vector3.Zero ? null : _attackApproachDirection,
                MinimumRange = Engagement.MinimumRange,
                MaximumRange = Engagement.MaximumRange,
                MovementDistance = Engagement.MovementDistance,
                Formation = Formation.CaptureState(),
                Members = _members.ConvertAll(unit => unit.InstanceID),
                RequestedMembers = _requestedMembers.ConvertAll(unit => unit.InstanceID),
                Targets = _targets.ConvertAll(unit => unit.InstanceID),
                RequestedTargets = _requestedTargets.ConvertAll(unit => unit.InstanceID),
                FiringTargets = _firingTargets.ConvertAll(unit => unit.InstanceID),
                Waypoints = new(_waypoints),
                RequestedWaypoints = new(_requestedWaypoints),
            };

        /// <summary>
        /// Restores applied and requested group state, including groups awaiting creation.
        /// </summary>
        /// <param name="state">The saved group state.</param>
        /// <param name="session">The session supplying the roster and side's heading.</param>
        /// <returns>The restored group, ready to register with the session.</returns>
        internal static TacticalCombatGroup RestoreState(
            ActiveBattle.GroupState state,
            TacticalCombatSession session
        )
        {
            CombatUnit first =
                session.GetUnit(state.PrimaryMemberID ?? state.RequestedLeaderID)
                ?? session.Units.First(unit => unit.Side == state.Side);
            TacticalCombatGroup group = new(
                state.ID,
                first,
                session.GetSide(state.Side).Forward,
                state.Kind
            )
            {
                PrimaryMember = session.GetUnit(state.PrimaryMemberID),
                RequestedLeader = session.GetUnit(state.RequestedLeaderID),
                FighterCategory = state.FighterCategory,
                Order = state.Order,
                ActiveOrder = state.ActiveOrder,
                CloseAttack = state.CloseAttack,
                ActiveCloseAttack = state.ActiveCloseAttack,
                RequestedFormation = state.RequestedFormation,
                _orbitPhase = state.OrbitPhase,
                _attackApproachDirection = state.AttackApproachDirection ?? Vector3.Zero,
            };
            group._members.AddRange(state.Members.Select(session.GetUnit));
            group._requestedMembers.Clear();
            group._requestedMembers.AddRange(state.RequestedMembers.Select(session.GetUnit));
            group._targets.AddRange(state.Targets.Select(session.GetUnit));
            CombatUnit savedPrimary = group.PrimaryTarget;
            group._targets.Sort(_registrationComparer);
            group._primaryTargetLost =
                state.PrimaryTargetLost && savedPrimary == group.PrimaryTarget;
            group._requestedTargets.AddRange(state.RequestedTargets.Select(session.GetUnit));
            group._requestedTargets.Sort(_registrationComparer);
            group._firingTargets.AddRange(state.FiringTargets.Select(session.GetUnit));
            group._waypoints.AddRange(
                state.Waypoints.OrderBy(session.Navigation.GetWaypointRegistrationIndex)
            );
            group._requestedWaypoints.AddRange(
                state.RequestedWaypoints.OrderBy(session.Navigation.GetWaypointRegistrationIndex)
            );
            group.Engagement.RestoreState(state);
            group.Formation.RestoreState(state.Formation, session.GetUnit);
            return group;
        }

        /// <summary>
        /// Validates a deployment roster before changing any member's ownership.
        /// </summary>
        /// <param name="units">The initial members.</param>
        /// <returns>The first member supplying the group's side and category.</returns>
        private static CombatUnit ValidateMembers(IReadOnlyList<CombatUnit> units)
        {
            if (units == null || units.Count == 0)
                throw new ArgumentException(
                    "A tactical group requires at least one unit.",
                    nameof(units)
                );
            CombatUnit first = units[0];
            for (int index = 0; index < units.Count; index++)
            {
                if (units[index].Side != first.Side || units[index].IsFighter != first.IsFighter)
                    throw new ArgumentException(
                        "A tactical group must contain one side and unit category.",
                        nameof(units)
                    );
                for (int previous = 0; previous < index; previous++)
                    if (ReferenceEquals(units[previous], units[index]))
                        throw new ArgumentException(
                            "A tactical group cannot contain duplicate units.",
                            nameof(units)
                        );
            }
            return first;
        }

        /// <summary>
        /// Adds requested ownership without changing the movement and firing roster.
        /// </summary>
        /// <param name="unit">The requested member.</param>
        internal void AddRequestedMember(CombatUnit unit)
        {
            if (!_requestedMembers.Contains(unit))
            {
                int index = _requestedMembers.BinarySearch(unit, _registrationComparer);
                _requestedMembers.Insert(index < 0 ? ~index : index, unit);
            }
        }

        /// <summary>
        /// Releases requested ownership while retaining the active formation until dispatch.
        /// </summary>
        /// <param name="unit">The member being reassigned.</param>
        internal void RemoveRequestedMember(CombatUnit unit)
        {
            _requestedMembers.Remove(unit);
            if (ReferenceEquals(RequestedLeader, unit))
                RequestedLeader = _requestedMembers.Count > 0 ? _requestedMembers[0] : null;
        }

        /// <summary>
        /// Applies a queued membership addition to the movement and firing roster.
        /// </summary>
        /// <param name="unit">The joining member.</param>
        internal void AddMember(CombatUnit unit)
        {
            if (!_members.Contains(unit))
            {
                int index = _members.BinarySearch(unit, _registrationComparer);
                _members.Insert(index < 0 ? ~index : index, unit);
            }
            PrimaryMember ??= unit;
            Formation.AddMember(unit);
        }

        /// <summary>
        /// Removes applied ownership without overwriting a later requested reassignment.
        /// </summary>
        /// <param name="unit">The departing member.</param>
        internal void RemoveMember(CombatUnit unit)
        {
            _members.Remove(unit);
            if (ReferenceEquals(PrimaryMember, unit))
                PrimaryMember = _members.Count > 0 ? _members[0] : null;
            Formation.RemoveMember(unit);
        }

        /// <summary>
        /// Orders combatants by unsigned battle registration identity.
        /// </summary>
        /// <param name="first">The first member.</param>
        /// <param name="second">The second member.</param>
        /// <returns>The registry ordering.</returns>
        private static int CompareRegistration(CombatUnit first, CombatUnit second) =>
            ((uint)first.Index).CompareTo((uint)second.Index);

        /// <summary>
        /// Rebuilds the active marker around its designated leader before adding the remaining roster.
        /// </summary>
        /// <param name="formation">The due marker layout.</param>
        internal void ApplyFormation(TacticalCombatFormationKind formation) =>
            Formation.SetKind(
                formation == TacticalCombatFormationKind.Surround
                        ? TacticalCombatFormationKind.Surround
                    : formation == TacticalCombatFormationKind.Direct
                    && PrimaryMember?.IsFighter == true
                        ? TacticalCombatFormationKind.Direct
                    : TacticalCombatFormationKind.Line,
                PrimaryMember,
                Members
            );

        /// <summary>
        /// Changes the group's tactical behavior and clears the lists owned by that order.
        /// </summary>
        /// <param name="order">The requested group behavior.</param>
        public void SetOrder(TacticalCombatOrder order)
        {
            if (
                (
                    order == TacticalCombatOrder.Recover
                    || order == TacticalCombatOrder.AttackBattleStation
                ) && !IsFighterGroup
            )
                throw new InvalidOperationException("This order requires a fighter group.");
            if (Order == TacticalCombatOrder.HoldFire)
            {
                _requestedTargets.Clear();
                SetAttackMode(true);
            }
            if (order == TacticalCombatOrder.Anvil)
                _waypoints.Clear();
            else
                _requestedWaypoints.Clear();
            if (
                order
                is TacticalCombatOrder.None
                    or TacticalCombatOrder.Recover
                    or TacticalCombatOrder.Withdraw
                    or TacticalCombatOrder.AttackFighters
                    or TacticalCombatOrder.AttackCapitalShips
                    or TacticalCombatOrder.AttackBattleStation
            )
                _requestedTargets.Clear();
            Order = order;
            OrderRequested?.Invoke(this, order);
        }

        /// <summary>
        /// Applies a queued behavior change and clears only the lists owned by that behavior.
        /// </summary>
        /// <param name="order">The due behavior order.</param>
        internal void ApplyOrder(TacticalCombatOrder order)
        {
            if (ActiveOrder != order || order == TacticalCombatOrder.AttackCapitalShips)
                Formation.ClearFiringPositions();
            if (order != TacticalCombatOrder.None)
                _attackApproachDirection = Vector3.Zero;
            if (ActiveOrder == TacticalCombatOrder.HoldFire)
                _targets.Clear();
            ActiveOrder = order;
            if (order != TacticalCombatOrder.None)
                _waypoints.Clear();
            if (
                order
                is TacticalCombatOrder.Recover
                    or TacticalCombatOrder.Withdraw
                    or TacticalCombatOrder.AttackFighters
                    or TacticalCombatOrder.AttackCapitalShips
                    or TacticalCombatOrder.AttackBattleStation
            )
                _targets.Clear();
            if (_targets.Count == 0)
                _primaryTargetLost = false;
            if (order == TacticalCombatOrder.HoldFire && !IsFighterGroup)
                ApplyFormation(TacticalCombatFormationKind.Surround);
            RebuildFiringTargets(null);
        }

        /// <summary>
        /// Replaces or extends the group's designated target list.
        /// </summary>
        /// <param name="target">The designated unit.</param>
        /// <param name="append">Whether to append instead of replace.</param>
        public void SetTarget(CombatUnit target, bool append = false)
        {
            RequestTarget(target, append);
            ApplyTarget(target, append);
        }

        /// <summary>
        /// Updates the requested target list before its delayed command takes effect.
        /// </summary>
        /// <param name="target">The designated unit.</param>
        /// <param name="append">Whether to extend the requested list.</param>
        internal void RequestTarget(CombatUnit target, bool append)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (!append)
                _requestedTargets.Clear();
            InsertTarget(_requestedTargets, target);
        }

        /// <summary>
        /// Applies a target command without overwriting later requested changes.
        /// </summary>
        /// <param name="target">The designated target.</param>
        /// <param name="append">Whether to extend the active list.</param>
        /// <param name="relativeFiringPosition">The firing position relative to the target.</param>
        internal void ApplyTarget(
            CombatUnit target,
            bool append,
            Vector3 relativeFiringPosition = default
        )
        {
            CombatUnit previous = PrimaryTarget;
            if (!append)
            {
                _targets.Clear();
                _primaryTargetLost = false;
            }
            InsertTarget(_targets, target);
            if (PrimaryTarget != previous)
                Formation.ClearFiringPositions();
            if (!append)
                _attackApproachDirection = TacticalCombatGeometry.Normalize(relativeFiringPosition);
            else if (PrimaryTarget != previous)
                _attackApproachDirection = Vector3.Zero;
            RebuildFiringTargets(null);
        }

        /// <summary>
        /// Inserts the target in registration order.
        /// </summary>
        /// <param name="targets">Ordered target list.</param>
        /// <param name="target">Combat unit to insert.</param>
        private static void InsertTarget(List<CombatUnit> targets, CombatUnit target)
        {
            int index = targets.BinarySearch(target, _registrationComparer);
            if (index < 0)
                targets.Insert(~index, target);
        }

        /// <summary>
        /// Removes a target from either the requested or active list.
        /// </summary>
        /// <param name="target">The target being removed.</param>
        /// <param name="requested">Whether to update the requested list before dispatch.</param>
        internal void RemoveTarget(CombatUnit target, bool requested)
        {
            if (requested)
                _requestedTargets.Remove(target);
            else
            {
                if (target == PrimaryTarget)
                {
                    _attackApproachDirection = Vector3.Zero;
                    Formation.ClearFiringPositions();
                }
                _targets.Remove(target);
                _primaryTargetLost = false;
                RebuildFiringTargets(null);
            }
        }

        /// <summary>
        /// Replaces or extends the group's navigation route.
        /// </summary>
        /// <param name="position">The selected navigation point.</param>
        /// <param name="append">Whether to append instead of replace.</param>
        public void SetWaypoint(Vector3 position, bool append = false)
        {
            RequestWaypoint(position, append);
            ApplyWaypoint(position, append);
        }

        /// <summary>
        /// Updates the requested navigation list before command dispatch.
        /// </summary>
        /// <param name="position">The selected navigation point.</param>
        /// <param name="append">Whether to extend the requested route.</param>
        /// <param name="navigation">The encounter's registered navigation points, when available.</param>
        internal void RequestWaypoint(
            Vector3 position,
            bool append,
            TacticalCombatNavigation navigation = null
        )
        {
            if (!append)
                _requestedWaypoints.Clear();
            InsertWaypoint(_requestedWaypoints, position, navigation);
        }

        /// <summary>
        /// Applies a route command without replacing later requested changes.
        /// </summary>
        /// <param name="position">The selected navigation point.</param>
        /// <param name="append">Whether to extend the active route.</param>
        /// <param name="navigation">The encounter's registered navigation points, when available.</param>
        internal void ApplyWaypoint(
            Vector3 position,
            bool append,
            TacticalCombatNavigation navigation = null
        )
        {
            Formation.ClearFiringPositions();
            if (!append)
                _waypoints.Clear();
            InsertWaypoint(_waypoints, position, navigation);
        }

        /// <summary>
        /// Inserts the waypoint in navigation registration order.
        /// </summary>
        /// <param name="waypoints">Ordered waypoint list.</param>
        /// <param name="position">Waypoint to insert.</param>
        /// <param name="navigation">Navigation lattice used to break ties.</param>
        private static void InsertWaypoint(
            List<Vector3> waypoints,
            Vector3 position,
            TacticalCombatNavigation navigation
        )
        {
            if (waypoints.Contains(position))
                return;
            int index = -1;
            if (navigation != null)
            {
                int registration = navigation.GetWaypointRegistrationIndex(position);
                index = waypoints.FindIndex(point =>
                    navigation.GetWaypointRegistrationIndex(point) > registration
                );
            }
            waypoints.Insert(index >= 0 ? index : waypoints.Count, position);
        }

        /// <summary>
        /// Removes a navigation point from either the requested or active route.
        /// </summary>
        /// <param name="position">The navigation point being removed.</param>
        /// <param name="requested">Whether to update the requested route before dispatch.</param>
        internal void RemoveWaypoint(Vector3 position, bool requested)
        {
            if (requested)
                _requestedWaypoints.Remove(position);
            else
                _waypoints.Remove(position);
        }

        /// <summary>
        /// Selects close attack or an engagement range chosen from weapon profiles.
        /// </summary>
        /// <param name="closeAttack">Whether to use close attack.</param>
        public void SetAttackMode(bool closeAttack)
        {
            CloseAttack = closeAttack;
            if (!IsFighterGroup)
                RequestedFormation = closeAttack
                    ? TacticalCombatFormationKind.Surround
                    : TacticalCombatFormationKind.Line;
            AttackModeRequested?.Invoke(this, closeAttack);
        }

        /// <summary>
        /// Updates the requested layout before the active marker is rebuilt by command dispatch.
        /// </summary>
        /// <param name="formation">The requested command-group layout.</param>
        internal void RequestFormation(TacticalCombatFormationKind formation) =>
            RequestedFormation = formation;

        /// <summary>
        /// Applies the due engagement mode and its associated capital-ship formation.
        /// </summary>
        /// <param name="closeAttack">Whether the group should close with its target.</param>
        internal void ApplyAttackMode(bool closeAttack)
        {
            ActiveCloseAttack = closeAttack;
            if (!IsFighterGroup)
                ApplyFormation(
                    closeAttack
                        ? TacticalCombatFormationKind.Surround
                        : TacticalCombatFormationKind.Line
                );
            Engagement.Update(Members, PrimaryTarget, ActiveCloseAttack);
        }

        /// <summary>
        /// Refreshes movement limits, engagement distances, and computed firing targets.
        /// </summary>
        /// <param name="units">The battle's captured active roster.</param>
        /// <param name="systemTime">The elapsed whole seconds.</param>
        public void Refresh(IReadOnlyList<CombatUnit> units, float systemTime)
        {
            Engagement.Update(Members, PrimaryTarget, ActiveCloseAttack);
            Formation.Refresh(systemTime);
            CombatUnit computed = null;
            if (Members.Count > 0)
            {
                CombatUnit primary = Members[0];
                bool hasLaser = false;
                bool hasOther = false;
                for (int arc = 0; arc < 4; arc++)
                {
                    hasLaser |=
                        primary.GetWeaponStrength(
                            (TacticalWeaponArc)arc,
                            HardpointWeaponType.LaserCannon
                        ) != 0;
                    hasOther |=
                        primary.GetWeaponStrength(
                            (TacticalWeaponArc)arc,
                            HardpointWeaponType.IonCannon
                        ) != 0
                        || primary.GetWeaponStrength(
                            (TacticalWeaponArc)arc,
                            HardpointWeaponType.Turbolaser
                        ) != 0;
                }
                float nearest = float.MaxValue;
                if (hasLaser || hasOther)
                    for (int index = 0; index < units.Count; index++)
                    {
                        CombatUnit candidate = units[index];
                        if (
                            candidate.Side == Side
                            || !candidate.IsTargetable
                            || candidate.IsFighter != hasLaser
                        )
                            continue;
                        Vector3 delta = Formation.Position - candidate.Position;
                        float distance = (float)(
                            (double)delta.Y * delta.Y
                            + (double)delta.Z * delta.Z
                            + (double)delta.X * delta.X
                        );
                        if (distance < nearest)
                        {
                            nearest = distance;
                            computed = candidate;
                        }
                    }
            }
            RebuildFiringTargets(computed);
        }

        /// <summary>
        /// Advances navigation, engagement movement, and retreat boundary checks.
        /// </summary>
        /// <param name="elapsedMilliseconds">The continuous movement interval.</param>
        /// <param name="battleDepth">The battle's deployment span.</param>
        /// <param name="withdrawalMilliseconds">The side's remaining retreat delay.</param>
        /// <param name="appliedGroups">The current group of each unit for reciprocal targeting checks.</param>
        public void Advance(
            float elapsedMilliseconds,
            float battleDepth,
            float withdrawalMilliseconds,
            IReadOnlyDictionary<CombatUnit, TacticalCombatGroup> appliedGroups = null
        )
        {
            if (ActiveOrder == TacticalCombatOrder.AttackBattleStation && AttackRun != null)
            {
                AttackRun.AdvanceMovement(elapsedMilliseconds, battleDepth);
                return;
            }
            if (ActiveOrder == TacticalCombatOrder.Withdraw)
            {
                AdvanceWithdrawal(elapsedMilliseconds, battleDepth, withdrawalMilliseconds);
                return;
            }
            if (_waypoints.Count > 0)
            {
                Vector3 point = _waypoints[0];
                Vector3 heading = TacticalCombatGeometry.Normalize(point - Formation.Position);
                if (Formation.MoveTowards(point, elapsedMilliseconds, 1, heading))
                    return;
                if (IsFighterGroup)
                    Formation.SetPosition(point);
                _waypoints.RemoveAt(0);
                _requestedWaypoints.Remove(point);
                if (_waypoints.Count == 0)
                    NavigationCompleted?.Invoke(this);
                if (!IsFighterGroup || _waypoints.Count > 0)
                    return;
            }
            CombatUnit target = PrimaryTarget;
            if (target == null || IsFighterGroup && _primaryTargetLost)
                return;
            if (!target.IsActiveDisplayObject && !_primaryTargetLost)
            {
                _primaryTargetLost = true;
                TargetLost?.Invoke(this, target);
            }
            if (ActiveOrder == TacticalCombatOrder.Stop)
                return;
            if (IsFighterGroup)
                AdvanceFighterEngagement(target, elapsedMilliseconds);
            else
                AdvanceCapitalEngagement(target, elapsedMilliseconds, battleDepth, appliedGroups);
        }

        /// <summary>
        /// Resolves the current displacement requested from a group member.
        /// </summary>
        /// <param name="unit">The moving member.</param>
        /// <param name="battleDepth">The deployment span used by retreat.</param>
        /// <param name="recoveryPosition">The assigned bay entrance in battlefield coordinates.</param>
        /// <returns>The requested displacement.</returns>
        public Vector3 GetMemberMovement(
            CombatUnit unit,
            float battleDepth,
            Vector3? recoveryPosition
        )
        {
            Vector3 movement;
            if (ActiveOrder == TacticalCombatOrder.Recover && recoveryPosition is Vector3 entrance)
                movement = entrance - unit.Position;
            else if (ActiveOrder == TacticalCombatOrder.Withdraw)
            {
                float destinationZ = (float)((double)SideLane.Z * battleDepth * -0.5f);
                movement =
                    Math.Abs((double)unit.Position.Z - destinationZ) > 4
                        ? new Vector3(0, 0, destinationZ - unit.Position.Z)
                        : Vector3.Zero;
            }
            else if (
                !unit.IsFighter
                && Members.Count > 1
                && ActiveOrder is TacticalCombatOrder.None or TacticalCombatOrder.AttackCapitalShips
                && !HasWaypoints
                && !ActiveCloseAttack
                && Formation.Kind == TacticalCombatFormationKind.Line
                && PrimaryTarget is { IsTargetable: true, IsFighter: false } target
                && target.Side != Side
            )
                movement =
                    Formation.Velocity == Vector3.Zero
                        ? Formation.GetFiringMovement(
                            unit,
                            target.Position,
                            TacticalCombatFireControl.GetMaximumRange(unit)
                        )
                        : Formation.GetPursuitMovement(unit);
            else
                movement = Formation.GetMemberMovement(unit);
            unit.DesiredMovement = movement;
            return movement;
        }

        /// <summary>
        /// Resolves a member's requested heading, including stationary battery alignment.
        /// </summary>
        /// <param name="unit">The moving member.</param>
        /// <returns>The normalized requested heading.</returns>
        public Vector3 GetMemberHeading(CombatUnit unit)
        {
            if (!unit.IsFighter && ActiveOrder == TacticalCombatOrder.Withdraw)
                return -SideLane;
            Vector3 heading = unit.DesiredMovement;
            if (IsZeroOrUnordered(heading))
            {
                CombatUnit target = PrimaryTarget;
                if (unit.IsFighter)
                {
                    if (target == null)
                        return Formation.Heading;
                    heading = target.Position - unit.Position;
                }
                else if (
                    target?.IsFighter == false
                    && IsZeroOrUnordered(Formation.Velocity)
                    && Formation.StableUpdates >= 5
                )
                {
                    if (
                        !TacticalCombatFireControl.TryGetAuthoredAttackHeading(
                            unit,
                            target,
                            out heading
                        )
                    )
                    {
                        TacticalWeaponArc arc =
                            TacticalCombatFireControl.GetStrongestArc(unit, false)
                            ?? TacticalWeaponArc.Forward;
                        Vector3 delta = target.Position - unit.Position;
                        double angle = (int)arc * (double)MathF.PI * 0.5;
                        double cosine = Math.Cos(angle);
                        double sine = Math.Sin(angle);
                        heading = new Vector3(
                            (float)(delta.X * (double)(float)cosine - sine * delta.Z),
                            delta.Y,
                            (float)(delta.X * sine + cosine * delta.Z)
                        );
                    }
                }
                else
                    heading = unit.Heading;
            }
            if (unit.IsFighter)
            {
                if (IsZeroOrUnordered(heading))
                    return Formation.Heading;
                return TacticalCombatGeometry.NormalizeWithStoredScale(heading);
            }
            else
            {
                if (
                    (heading.X == 0 || float.IsNaN(heading.X))
                    && (heading.Z == 0 || float.IsNaN(heading.Z))
                )
                    heading = unit.Heading;
                heading.Y = 0;
            }
            return TacticalCombatGeometry.Normalize(heading);
        }

        /// <summary>
        /// Classifies a direction whose components are all zero or unordered.
        /// </summary>
        /// <param name="value">The direction to classify.</param>
        /// <returns>Whether no component is ordered and nonzero.</returns>
        private static bool IsZeroOrUnordered(Vector3 value) =>
            (value.X == 0 || float.IsNaN(value.X))
            && (value.Y == 0 || float.IsNaN(value.Y))
            && (value.Z == 0 || float.IsNaN(value.Z));

        /// <summary>
        /// Calculates the group's sustained attack against a candidate.
        /// </summary>
        /// <param name="target">The candidate target.</param>
        /// <returns>The aggregate attack budget of active members.</returns>
        public float GetAttackRate(CombatUnit target)
        {
            float total = 0;
            for (int index = 0; index < Members.Count; index++)
                if (Members[index].IsActiveDisplayObject)
                    total = (float)(
                        (double)total
                        + TacticalCombatEngagement.GetAttackRate(Members[index], target)
                    );
            return total;
        }

        /// <summary>
        /// Rebuilds the computed firing fallback independently of the designated primary target.
        /// </summary>
        /// <param name="computed">The computed category-specific fallback.</param>
        private void RebuildFiringTargets(CombatUnit computed)
        {
            _firingTargets.Clear();
            if (computed != null)
                _firingTargets.Add(computed);
        }

        /// <summary>
        /// Checks whether a reciprocal target remains a current formation member.
        /// </summary>
        /// <param name="unit">The opposing group's primary target.</param>
        /// <returns>Whether this formation contains the target.</returns>
        private bool ContainsMember(CombatUnit unit)
        {
            foreach (CombatUnit member in Members)
                if (ReferenceEquals(member, unit))
                    return true;
            return false;
        }

        /// <summary>
        /// Advances a capital group's reference point into its selected engagement window.
        /// </summary>
        /// <param name="target">The designated opposing unit.</param>
        /// <param name="elapsedMilliseconds">The continuous movement interval.</param>
        /// <param name="battleDepth">The span used to bound the formation's approach.</param>
        /// <param name="appliedGroups">The encounter's applied group membership.</param>
        private void AdvanceCapitalEngagement(
            CombatUnit target,
            float elapsedMilliseconds,
            float battleDepth,
            IReadOnlyDictionary<CombatUnit, TacticalCombatGroup> appliedGroups
        )
        {
            Vector3 delta = target.Position - Formation.Position;
            Vector3 heading;
            if (delta == Vector3.Zero)
            {
                heading = SideLane;
                delta = SideLane * -5;
            }
            else
                heading = TacticalCombatGeometry.NormalizeWithStoredScale(delta);
            float distance = TacticalCombatGeometry.GetMovementLength(delta);
            double buffered = (double)distance + 2;
            if (
                _attackApproachDirection != Vector3.Zero
                && !ActiveCloseAttack
                && !IsAutomated
                && target.IsTargetable
                && Engagement.FiringPositionRange > 0
            )
            {
                Vector3 point =
                    target.Position + _attackApproachDirection * Engagement.FiringPositionRange;
                float bound = battleDepth * 0.6666667f;
                if (
                    Math.Abs(point.X) <= bound
                    && Math.Abs(point.Y) <= bound
                    && Math.Abs(point.Z) <= bound
                )
                {
                    float depth = Vector3.Dot(-delta, _attackApproachDirection);
                    if (
                        buffered >= Engagement.MinimumRange
                        && buffered <= Engagement.MaximumRange
                        && depth >= 0
                        && (-delta - _attackApproachDirection * depth).LengthSquared()
                            <= _firingLaneTolerance * _firingLaneTolerance
                    )
                        Formation.Stop();
                    else
                        Formation.MoveTowards(point, elapsedMilliseconds, 1, heading);
                    return;
                }
            }
            if (buffered >= Engagement.MinimumRange && buffered <= Engagement.MaximumRange)
            {
                Formation.Stop();
                return;
            }
            if (!ActiveCloseAttack)
            {
                if (distance < Engagement.MinimumRange)
                {
                    if (
                        appliedGroups?.TryGetValue(target, out TacticalCombatGroup opposing) == true
                        && opposing.PrimaryTarget != null
                        && ContainsMember(opposing.PrimaryTarget)
                    )
                    {
                        Formation.Stop();
                        return;
                    }
                    delta = SideLane * (float)((double)Engagement.MinimumRange * -1.1f);
                }
                if (!CloseAttack && IsAutomated && Members.Count >= 8)
                    SetAttackMode(true);
            }
            Vector3 direction = TacticalCombatGeometry.NormalizeMovement(delta);
            double scalar;
            if (ActiveCloseAttack)
                scalar = Engagement.MovementDistance;
            else
            {
                float ratio =
                    Members.Count >= 6 ? 0.9f
                    : Members.Count >= 3 ? 0.75f
                    : 0.5f;
                float span = Engagement.MaximumRange - Engagement.MinimumRange;
                scalar = Math.Max((double)ratio * span + Engagement.MinimumRange, 2);
            }
            Vector3 step = new(
                (float)(scalar * direction.X),
                (float)(scalar * direction.Y),
                (float)(scalar * direction.Z)
            );
            Formation.MoveTowards(Formation.Position + step, elapsedMilliseconds, 2, heading);
        }

        /// <summary>
        /// Advances a fighter group's attack point and its close orbit around the target.
        /// </summary>
        /// <param name="target">The designated opposing unit.</param>
        /// <param name="elapsedMilliseconds">The continuous movement interval.</param>
        private void AdvanceFighterEngagement(CombatUnit target, float elapsedMilliseconds)
        {
            Vector3 delta = target.Position - Formation.Position;
            Vector3 direction = TacticalCombatGeometry.NormalizeMovement(
                delta == Vector3.Zero ? SideLane : delta
            );
            Vector3 point = Formation.Position + direction * Engagement.MovementDistance;
            if (Formation.MoveTowards(point, elapsedMilliseconds, 2, direction))
                return;
            double orbitPhase = (double)elapsedMilliseconds * 3.1415927f * 0.0002f + _orbitPhase;
            _orbitPhase = (float)orbitPhase;
            double fullTurn = (double)3.1415927f + 3.1415927f;
            if (orbitPhase >= fullTurn)
                _orbitPhase = (float)(orbitPhase - fullTurn);
            float radius = Math.Max((float)((double)target.CollisionRadius * 2.4f), 1.5f);
            if (SideLane.Z < 0)
                _orbitPhase = -_orbitPhase;
            double cosine = Math.Cos(_orbitPhase) * radius;
            double sine = Math.Sin(_orbitPhase) * radius;
            float offsetX = (float)(cosine - (float)sine);
            Formation.SetPosition(
                new Vector3(
                    (float)((double)target.Position.X + offsetX),
                    (float)((double)target.Position.Y + (float)((double)radius * 0.5f)),
                    (float)(
                        (double)target.Position.Z + (float)((double)(float)cosine + (float)sine)
                    )
                )
            );
        }

        /// <summary>
        /// Moves toward the departure boundary and requests due hyperspace transitions.
        /// </summary>
        /// <param name="elapsedMilliseconds">The continuous movement interval.</param>
        /// <param name="battleDepth">The battle's deployment span.</param>
        /// <param name="withdrawalMilliseconds">The side's remaining retreat delay.</param>
        private void AdvanceWithdrawal(
            float elapsedMilliseconds,
            float battleDepth,
            float withdrawalMilliseconds
        )
        {
            Vector3 point = Formation.Position;
            point.Z = (float)((double)battleDepth * -SideLane.Z * 0.5f);
            if (Formation.MoveTowards(point, elapsedMilliseconds, 1, -SideLane))
                return;
            if (withdrawalMilliseconds > 0)
                return;
            float origin = point.Z;
            int count = IsFighterGroup ? Members.Count : Math.Min(Members.Count, 1);
            for (int index = 0; index < count; index++)
            {
                CombatUnit unit = Members[index];
                if (
                    !unit.IsTargetable
                    || !unit.HasHyperdrive
                    || TacticalCombatMotion.GetSpeed(unit) == 0
                )
                    continue;
                float separation = (float)(-((double)origin - unit.Position.Z) * SideLane.Z);
                if (IsFighterGroup)
                    origin = separation;
                if (separation <= 8 && unit.Status != CombatUnitStatus.PreparingHyperspace)
                {
                    unit.DesiredHeading = -SideLane;
                    unit.Heading = -SideLane;
                    unit.Status = CombatUnitStatus.PreparingHyperspace;
                    HyperspaceRequested?.Invoke(unit);
                }
            }
        }
    }
}
