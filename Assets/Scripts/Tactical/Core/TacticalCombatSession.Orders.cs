using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Tactical.Synchronization;
using CommandKind = Rebellion.Game.Combat.ActiveBattle.CommandKind;
using CueKind = Rebellion.Game.Combat.ActiveBattle.NotificationKind;

namespace Rebellion.Tactical
{
    public sealed partial class TacticalCombatSession
    {
        private const int _superlaserTravelTicks = 1;
        internal const float SuperlaserTravelSeconds =
            _superlaserTravelTicks * TacticalCombatScheduler.PeriodMilliseconds / 1000f;

        /// <summary>
        /// Gives selected formations a shared target and separate firing positions.
        /// </summary>
        /// <param name="groups">Selected formations receiving the shared attack order.</param>
        /// <param name="target">Hostile capital ship being targeted.</param>
        internal void SetCoordinatedTarget(
            IReadOnlyList<TacticalCombatGroup> groups,
            CombatUnit target
        )
        {
            TacticalCombatEngagement engagement = new();
            List<(TacticalCombatGroup Group, float Range)> formations = new();
            foreach (TacticalCombatGroup group in groups)
            {
                SetOrder(group, TacticalCombatOrder.None);
                if (group.CloseAttack)
                    continue;
                engagement.Update(group.RequestedMembers, target, false);
                if (engagement.FiringPositionRange > 0)
                    formations.Add((group, engagement.FiringPositionRange));
            }
            Dictionary<TacticalCombatGroup, Vector3> positions = GetFiringPositions(
                formations,
                target.Position
            );
            foreach (TacticalCombatGroup group in groups)
                SetTarget(group, target, false, positions.GetValueOrDefault(group));
        }

        /// <summary>
        /// Spreads formations with a shared target across the approach space.
        /// </summary>
        /// <param name="formations">Eligible formations and their firing distances.</param>
        /// <param name="target">World position of the shared target.</param>
        /// <returns>Target-relative positions for formations that can share an approach.</returns>
        private static Dictionary<TacticalCombatGroup, Vector3> GetFiringPositions(
            List<(TacticalCombatGroup Group, float Range)> formations,
            Vector3 target
        )
        {
            Dictionary<TacticalCombatGroup, Vector3> positions = new();
            if (formations.Count < 2)
                return positions;

            Vector3 center = Vector3.Zero;
            foreach (var entry in formations)
                center += entry.Group.Formation.Position;
            center /= formations.Count;
            Vector3 bearing = center - target;
            bearing.Y = 0;
            if (bearing == Vector3.Zero)
                return positions;
            bearing = Vector3.Normalize(bearing);
            if (
                formations.Any(entry =>
                    Vector3.Dot(entry.Group.Formation.Position - target, bearing) < 0
                )
            )
                return positions;

            Vector3 across = Vector3.Cross(Vector3.UnitY, bearing);
            float horizontalSpread = formations.Max(entry =>
                Math.Abs(Vector3.Dot(entry.Group.Formation.Position - center, across))
            );
            float verticalSpread = formations.Max(entry =>
                Math.Abs(entry.Group.Formation.Position.Y - center.Y)
            );
            bool vertical = verticalSpread > horizontalSpread;
            Vector3 axis = vertical ? Vector3.UnitY : across;
            var ordered = formations
                .Select(entry =>
                    (
                        entry.Group,
                        entry.Range,
                        Preferred: Vector3.Dot(entry.Group.Formation.Position - center, axis)
                    )
                )
                .OrderBy(entry => entry.Preferred)
                .ThenBy(entry => entry.Group.ID)
                .ToArray();

            float[] offsets = new float[ordered.Length];
            float lastEdge = float.NegativeInfinity;
            double totalShift = 0;
            for (int index = 0; index < ordered.Length; index++)
            {
                var entry = ordered[index];
                float halfSpan = entry.Group.Formation.GetHalfSpan(vertical) + 0.75f;
                float offset = Math.Max(entry.Preferred, lastEdge + halfSpan);
                offsets[index] = offset;
                lastEdge = offset + halfSpan;
                totalShift += offset - entry.Preferred;
            }

            float centerShift = (float)(totalShift / ordered.Length);
            float scale = 1;
            bool duplicatePosition = false;
            HashSet<(float Range, float Offset)> occupied = new();
            for (int index = 0; index < ordered.Length; index++)
            {
                float offset = offsets[index] - centerShift;
                float distance = Math.Abs(offset);
                float limit = 0.75f * ordered[index].Range;
                if (distance > limit)
                    scale = Math.Min(scale, limit / distance);
                if (!occupied.Add((ordered[index].Range, Math.Clamp(offset, -limit, limit))))
                    duplicatePosition = true;
            }

            // Compress the spread together if the firing radius would put two groups in one spot.
            for (int index = 0; index < ordered.Length; index++)
            {
                var entry = ordered[index];
                float offset = offsets[index] - centerShift;
                float limit = 0.75f * entry.Range;
                offset = duplicatePosition ? offset * scale : Math.Clamp(offset, -limit, limit);
                float depth = MathF.Sqrt(entry.Range * entry.Range - offset * offset);
                positions.Add(entry.Group, bearing * depth + axis * offset);
            }
            return positions;
        }

        /// <summary>
        /// Checks withdrawal eligibility against the live battle's gravity wells and movement systems.
        /// </summary>
        /// <param name="side">The side requesting withdrawal.</param>
        /// <returns>Whether a legal route and at least one mobile hyperdrive unit remain.</returns>
        public bool CanWithdraw(CombatSide side)
        {
            if (side is not (CombatSide.Attacker or CombatSide.Defender))
                return false;
            TacticalCombatSide state = GetSide(side);
            if (!state.HasWithdrawalDestination || state.IsWithdrawing)
                return false;
            foreach (CombatUnit unit in _registeredMobileUnits)
                if (
                    unit.Side != side
                    && !unit.IsFighter
                    && IsDisplayedMember(unit)
                    && unit.HasGravityWell
                )
                    return false;
            for (int pass = 0; pass < 2; pass++)
                foreach (CombatUnit unit in _registeredMobileUnits)
                    if (
                        unit.Side == side
                        && unit.IsFighter == (pass == 0)
                        && IsDisplayedMember(unit)
                        && CheckWithdrawalReadiness(unit)
                    )
                        return true;
            return state.FactionIndex == 1
                && BattleStation != null
                && (BattleStation.IsOperational || !BattleStation.IsConstructionComplete);
        }

        /// <summary>
        /// Checks player departure admission and announces the first unready capital before confirmation opens.
        /// </summary>
        /// <returns>Whether the player may open the withdrawal confirmation.</returns>
        public bool PreparePlayerWithdrawal()
        {
            if (!CanWithdraw(PlayerSide))
                return false;
            foreach (CombatUnit unit in _registeredMobileUnits)
                if (
                    unit.Side == PlayerSide
                    && !unit.IsFighter
                    && IsDisplayedMember(unit)
                    && !CheckWithdrawalReadiness(unit)
                )
                {
                    EnqueueFactionVoice(PlayerSide, "ShipsUnableToEnterHyperspace");
                    break;
                }
            return true;
        }

        /// <summary>
        /// Rechecks the confirmed player departure before queuing its semantic input command.
        /// Dispatch rechecks current availability when the queued command is drained.
        /// </summary>
        /// <returns>Whether the withdrawal command was queued for the player.</returns>
        public bool ConfirmPlayerWithdrawal()
        {
            if (!CanWithdraw(PlayerSide))
                return false;
            Selection.QueueWithdrawal();
            return true;
        }

        /// <summary>
        /// Queues automatic continuation through the same ordered input boundary as withdrawal.
        /// </summary>
        /// <returns>Whether the current encounter admits the request.</returns>
        public bool RequestImmediateResult()
        {
            if (!CanRequestImmediateResult)
                return false;
            Selection.QueueImmediateResult();
            return true;
        }

        /// <summary>
        /// Rechecks queued continuation before releasing the tactical encounter and its command authority.
        /// </summary>
        internal void ApplyImmediateResult()
        {
            if (!CanRequestImmediateResult)
                return;
            SuspendDirectCommands();
            ApplyPendingComponentChanges();
            _ending.FinishWithoutAssessment();
            Complete();
        }

        /// <summary>
        /// Captures the station, faction fighter roots, and existing attack runs.
        /// </summary>
        /// <param name="requestingSide">The side issuing an order, or null for the global Alliance assessment.</param>
        /// <returns>The availability of a new attack run and the active fighter balance.</returns>
        private TacticalCombatBattleStation.AttackReadiness CaptureBattleStationAttackReadiness(
            CombatSide? requestingSide = null
        )
        {
            int allianceFighters = 0;
            int empireFighters = 0;
            int allianceOutsideAttackRuns = 0;
            foreach (CombatUnit unit in _units)
            {
                if (!unit.IsFighter || !unit.IsEngaged)
                    continue;
                bool allied = requestingSide.HasValue
                    ? unit.Side == requestingSide.Value
                    : GetSide(unit.Side).FactionIndex == 0;
                if (allied)
                {
                    allianceFighters++;
                    if (unit.Status != CombatUnitStatus.AttackingBattleStation)
                        allianceOutsideAttackRuns++;
                }
                else
                    empireFighters++;
            }
            bool attackRunActive = false;
            bool attackRunOrdered = false;
            foreach (TacticalCombatGroup group in _groups)
            {
                attackRunActive |=
                    group.ActiveOrder == TacticalCombatOrder.AttackBattleStation
                    && group.AttackRun != null;
                if (requestingSide.HasValue || GetSide(group.Side).FactionIndex == 0)
                    attackRunOrdered |= group.HasBattleStationAttackOrder;
            }
            return new TacticalCombatBattleStation.AttackReadiness(
                BattleStation != null,
                BattleStation?.IsOperational == true,
                BattleStation?.HasPlanetaryProtection == true,
                attackRunActive,
                allianceFighters != 0,
                empireFighters != 0,
                attackRunOrdered,
                allianceFighters,
                empireFighters,
                allianceOutsideAttackRuns
            );
        }

        /// <summary>
        /// Checks station protection, attack availability, and current squadron superiority.
        /// </summary>
        /// <param name="side">The side requesting a fighter attack.</param>
        /// <returns>Whether a battle-station attack is currently available.</returns>
        public bool CanAttackBattleStation(CombatSide side)
        {
            if (
                BattleStation?.CanReceiveAttackRun != true
                || BattleStation.Unit.Side == side
                || GetSide(side).FactionIndex != 0
                || GetSide(side).IsWithdrawing
            )
                return false;
            return CaptureBattleStationAttackReadiness(side).CanAttackBattleStation;
        }

        /// <summary>
        /// Queues the superlaser visual and delayed destruction for an admitted opposing target.
        /// </summary>
        /// <param name="target">The opposing tactical unit.</param>
        /// <returns>Whether the target resolves within this encounter.</returns>
        public bool FireSuperlaser(CombatUnit target)
        {
            RequireSimulationAuthority();
            if (
                BattleStation == null
                || target == null
                || target.Side == BattleStation.Unit.Side
                || !_unitsByID.TryGetValue(target.InstanceID, out CombatUnit registered)
                || !ReferenceEquals(target, registered)
            )
                return false;
            BattleStation.Fire();
            QueueCommand(new Command(CommandKind.Superlaser, BattleStation.Unit, target));
            QueueCommand(
                new Command(CommandKind.Destroy, target, BattleStation.Unit),
                _superlaserTravelTicks
            );
            return true;
        }

        /// <summary>
        /// Starts the side's departure countdown and assigns withdrawal or recovery orders.
        /// </summary>
        /// <param name="side">The side leaving the encounter.</param>
        /// <returns>Whether withdrawal was started.</returns>
        public bool BeginWithdrawal(CombatSide side)
        {
            RequireSimulationAuthority();
            if (!CanWithdraw(side))
                return false;
            ApplyWithdrawal(side);
            return true;
        }

        /// <summary>
        /// Suspends direct player orders while preserving camera and inspection ownership.
        /// </summary>
        internal void SuspendDirectCommands() => _directCommandsSuspended = true;

        /// <summary>
        /// Applies a withdrawal admitted by the caller's current eligibility check.
        /// </summary>
        /// <param name="side">The side whose admitted departure is being applied.</param>
        internal void ApplyWithdrawal(CombatSide side)
        {
            TacticalCombatSide state = GetSide(side);
            state.BeginWithdrawal();
            if (side == PlayerSide || _synchronizationAuthority)
                EnqueueFactionVoice(side, "PreparingHyperspaceJump");
            PrepareWithdrawalGroups(side);
            state.SelectWithdrawalDelay(BattleStation?.IsOperational == true);
        }

        /// <summary>
        /// Changes retained group labels before requesting a separate departure group for each deployed capital.
        /// </summary>
        /// <param name="side">The side whose admitted withdrawal is being prepared.</param>
        private void PrepareWithdrawalGroups(CombatSide side)
        {
            List<TacticalCombatGroup> groups = new();
            foreach (TacticalCombatGroup group in _groups)
                if (group.Side == side)
                    groups.Add(group);
            groups.Sort(CompareGroupRegistration);
            foreach (TacticalCombatGroup group in groups)
            {
                if (!group.IsFighterGroup)
                {
                    SetOrder(group, TacticalCombatOrder.Withdraw);
                    continue;
                }
                if (side == PlayerSide || _synchronizationAuthority)
                    ClearGroupCategories(group);
                if (group.Members.Count == 0)
                    continue;
                if (
                    group.ActiveOrder == TacticalCombatOrder.AttackBattleStation
                    && group.AttackRun != null
                )
                    RequestAttackRunState(group.AttackRun, TacticalCombatAttackRunState.Cancelled);
                bool leadHasHyperdrive = group.Members[0].HasHyperdrive;
                if (group.Members.Any(fighter => fighter.HasHyperdrive != leadHasHyperdrive))
                {
                    CombatUnit[] departing = group
                        .Members.Where(fighter => fighter.HasHyperdrive)
                        .ToArray();
                    foreach (CombatUnit fighter in departing)
                        ReleaseRecovery(fighter);
                    SetOrder(group, TacticalCombatOrder.Recover);
                    SetOrder(
                        CreateGroup(departing, TacticalCombatGroupKind.Fighter),
                        TacticalCombatOrder.Withdraw
                    );
                }
                else
                    SetOrder(
                        group,
                        leadHasHyperdrive
                            ? TacticalCombatOrder.Withdraw
                            : TacticalCombatOrder.Recover
                    );
            }
            foreach (CombatUnit unit in _registeredMobileUnits)
            {
                if (unit.Side != side || unit.IsFighter || !IsDisplayedMember(unit))
                    continue;
                TacticalCombatGroup applied = GetGroup(unit);
                if (applied != null)
                {
                    if (
                        (applied.Side == PlayerSide || _synchronizationAuthority)
                        && !HasUntrackedRequestedOwner(unit)
                    )
                        ClearGroupCategories(applied);
                    RemoveGroupMember(applied, unit);
                }
                TacticalCombatGroup departure = CreateGroup(new[] { unit });
                SetOrder(departure, TacticalCombatOrder.Withdraw);
            }
        }

        /// <summary>
        /// Checks whether requested ownership lies outside the player's retained object categories.
        /// </summary>
        /// <param name="unit">The deployed capital whose secondary ownership is inspected.</param>
        /// <returns>Whether a nonempty requested owner is not retained in an object category.</returns>
        private bool HasUntrackedRequestedOwner(CombatUnit unit)
        {
            TacticalCombatGroup requested = GetRequestedGroup(unit);
            if (requested == null)
                return false;
            for (int category = 0; category < 8; category++)
                if (
                    ReferenceEquals(
                        _objectGroups[
                            (int)(_synchronizationAuthority ? unit.Side : PlayerSide),
                            category
                        ],
                        requested
                    )
                )
                    return false;
            return true;
        }

        /// <summary>
        /// Compares retained group labels by unsigned battle registration identity.
        /// </summary>
        /// <param name="first">The first retained group.</param>
        /// <param name="second">The second retained group.</param>
        /// <returns>The ordered comparison of their registration keys.</returns>
        private static int CompareGroupRegistration(
            TacticalCombatGroup first,
            TacticalCombatGroup second
        ) => unchecked((uint)first.ID).CompareTo(unchecked((uint)second.ID));

        /// <summary>
        /// Changes one group's behavior while releasing recovery reservations owned by its previous order.
        /// </summary>
        /// <param name="group">The group receiving the command.</param>
        /// <param name="order">The requested behavior.</param>
        public void SetOrder(TacticalCombatGroup group, TacticalCombatOrder order)
        {
            RequireSimulationAuthority();
            if (
                !_groupsByID.TryGetValue(group.ID, out TacticalCombatGroup existing)
                || !ReferenceEquals(existing, group)
            )
                throw new ArgumentException("The group is outside this encounter.", nameof(group));
            if (
                group.Side != PlayerSide
                && GetSide(group.Side).IsAutomated
                && order != TacticalCombatOrder.None
                && (
                    group.Order
                        is TacticalCombatOrder.Recover
                            or TacticalCombatOrder.AttackBattleStation
                    || group.ActiveOrder
                        is TacticalCombatOrder.Recover
                            or TacticalCombatOrder.AttackBattleStation
                )
            )
                return;
            if (
                order == TacticalCombatOrder.AttackBattleStation
                && (!group.IsFighterGroup || !CanAttackBattleStation(group.Side))
            )
                throw new InvalidOperationException(
                    "A battle-station attack is unavailable for this group."
                );
            group.SetOrder(order);
        }

        /// <summary>
        /// Checks for a command category that should acknowledge its attack order.
        /// </summary>
        /// <param name="group">Group receiving a target order.</param>
        /// <returns>Whether the group belongs to such a category.</returns>
        private static bool HasCategoryAttackOrder(TacticalCombatGroup group) =>
            group.ActiveOrder
                is TacticalCombatOrder.AttackFighters
                    or TacticalCombatOrder.AttackCapitalShips;

        /// <summary>
        /// Applies a delayed group behavior and its recovery or attack-run lifecycle changes.
        /// </summary>
        /// <param name="group">The registered group.</param>
        /// <param name="order">The due behavior.</param>
        private void ApplyOrder(TacticalCombatGroup group, TacticalCombatOrder order)
        {
            if (
                group.AttackRun?.IsInProgress == true
                && order != TacticalCombatOrder.AttackBattleStation
            )
                group.AttackRun.ApplyState(TacticalCombatAttackRunState.Cancelled);
            if (group.ActiveOrder == TacticalCombatOrder.Recover)
                foreach (CombatUnit unit in group.Members)
                    ReleaseRecovery(unit);
            group.ApplyOrder(order);
            if (
                group.IsFighterGroup
                && order is TacticalCombatOrder.Recover or TacticalCombatOrder.AttackBattleStation
            )
                ClearGroupCategories(group);
            _pendingManeuvers.Remove(group);
            _pendingAttackOrders.Remove(group);
            if (HasCategoryAttackOrder(group))
                _pendingAttackOrders.Add(group);
            if (
                order
                is TacticalCombatOrder.LeftHook
                    or TacticalCombatOrder.RightHook
                    or TacticalCombatOrder.Hammer
                    or TacticalCombatOrder.Anvil
            )
                _pendingManeuvers.Add(group);
            if (order == TacticalCombatOrder.AttackBattleStation)
            {
                DetachAttackRun(group);
                TacticalCombatAttackRun run = CreateAttackRun(group);
                ActiveAttackRun = run;
                AttackRunChanged?.Invoke(run);
            }
        }

        /// <summary>
        /// Connects a new or resumed attack run to the gameplay owners of its mutations.
        /// </summary>
        /// <param name="group">The fighter group performing the attack.</param>
        /// <returns>The group-owned attack run.</returns>
        private TacticalCombatAttackRun CreateAttackRun(TacticalCombatGroup group)
        {
            TacticalCombatAttackRun run = new(
                group,
                _random,
                () => GetSide(group.Side).GetCommandBudget(true),
                GetSide(PlayerSide).FactionIndex
            );
            run.StateChangeRequested += RequestAttackRunState;
            run.MovieRequested += RequestAttackRunMovie;
            run.OrderRequested += SetOrder;
            run.UnitDestroyed += Destroy;
            run.UnitParticipationChanged += _spatial.Update;
            run.VoiceRequested += RequestAttackRunNotification;
            if (_synchronizationAuthority)
                run.ConfigureSynchronizedNotifications(RouteSynchronizedAttackNotification);
            group.AttackRun = run;
            return run;
        }

        /// <summary>
        /// Queues the next phase of a fighter group's staged station attack.
        /// </summary>
        /// <param name="run">The group's active attack sequence.</param>
        /// <param name="state">The requested phase.</param>
        private void RequestAttackRunState(
            TacticalCombatAttackRun run,
            TacticalCombatAttackRunState state
        ) => QueueCommand(new Command(CommandKind.AttackRun, null, run: run, runState: state));

        /// <summary>
        /// Routes one owned attack-run cue through the selected faction's shared notification queue.
        /// </summary>
        /// <param name="cue">The authored voice cue name.</param>
        /// <param name="kind">The kind of voice playback.</param>
        private void RequestAttackRunNotification(string cue, CueKind kind) =>
            EnqueueFactionVoice(PlayerSide, cue, kind);

        /// <summary>
        /// Releases every callback owned by a removed or replaced attack helper.
        /// </summary>
        /// <param name="group">The group whose previous helper is being detached.</param>
        private void DetachAttackRun(TacticalCombatGroup group)
        {
            TacticalCombatAttackRun run = group.AttackRun;
            if (run == null)
                return;
            run.StateChangeRequested -= RequestAttackRunState;
            run.MovieRequested -= RequestAttackRunMovie;
            run.OrderRequested -= SetOrder;
            run.UnitDestroyed -= Destroy;
            run.UnitParticipationChanged -= _spatial.Update;
            run.VoiceRequested -= RequestAttackRunNotification;
            run.ConfigureSynchronizedNotifications(null);
        }

        /// <summary>
        /// Applies the station outcome before beginning its modal movie pause.
        /// </summary>
        /// <param name="run">The attack whose conclusion is launching a movie.</param>
        private void RequestAttackRunMovie(TacticalCombatAttackRun run)
        {
            if (run.State == TacticalCombatAttackRunState.Succeeded && BattleStation != null)
                Destroy(BattleStation.Unit);
            _moviePauses++;
            TacticalCombatMovieRequest request = new(run, CompleteAttackRunMovie);
            PendingAttackRunMovie = request;
            if (_synchronizationAuthority)
            {
                _synchronizedMovieID++;
                RecordSynchronizedEvent(
                    new() { Kind = TacticalCombatEventKind.Movie, MovieID = _synchronizedMovieID }
                );
            }
            bool notificationsEnabled = Audio.Notifications.Enabled;
            Audio.Notifications.Enabled = false;
            try
            {
                AttackRunMovieRequested?.Invoke(request);
            }
            finally
            {
                Audio.Notifications.Enabled = notificationsEnabled;
            }
        }

        /// <summary>
        /// Releases only the pause owned by the movie that completed or was cancelled.
        /// </summary>
        /// <param name="request">The completed movie's ownership token.</param>
        private void CompleteAttackRunMovie(TacticalCombatMovieRequest request)
        {
            _moviePauses = Math.Max(0, _moviePauses - 1);
            if (ReferenceEquals(PendingAttackRunMovie, request))
                PendingAttackRunMovie = null;
        }
    }
}
