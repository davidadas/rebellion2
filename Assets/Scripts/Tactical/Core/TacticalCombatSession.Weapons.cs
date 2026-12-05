using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using CommandKind = Rebellion.Game.Combat.ActiveBattle.CommandKind;

namespace Rebellion.Tactical
{
    public sealed partial class TacticalCombatSession
    {
        private readonly List<TimedWeaponGroup> _timedWeaponGroups = new();
        private readonly SortedDictionary<double, Queue<Command>> _weaponCommands = new();
        private double? _weaponTimeMilliseconds;

        /// <summary>
        /// Processes timed weapons at each admitted millisecond of battle time.
        /// </summary>
        /// <param name="elapsedMilliseconds">Elapsed active battle time in milliseconds.</param>
        private void AdvanceTimedWeapons(float elapsedMilliseconds)
        {
            if (
                _timedWeaponGroups.Count == 0
                || !(elapsedMilliseconds > 0)
                || !float.IsFinite(elapsedMilliseconds)
            )
                return;

            double previous = _weaponTimeMilliseconds.GetValueOrDefault();
            if (!_weaponTimeMilliseconds.HasValue)
            {
                elapsedMilliseconds = Math.Min(
                    elapsedMilliseconds,
                    _scheduler.MillisecondsIntoPeriod
                );
                AdvanceTimedWeaponsAt(0);
            }
            double end =
                previous
                + Math.Min(elapsedMilliseconds, TacticalCombatScheduler.PeriodMilliseconds);
            for (double tick = Math.Floor(previous) + 1; tick <= end; tick++)
                AdvanceTimedWeaponsAt(tick);
            _weaponTimeMilliseconds = end;
        }

        /// <summary>
        /// Binds each timed mount to its authored group, with standalone mounts treated as singletons.
        /// </summary>
        /// <param name="unit">The combat unit entering the weapon schedule.</param>
        private void RegisterTimedWeapons(CombatUnit unit)
        {
            foreach (
                var timers in unit.GetWeaponTimers()
                    .GroupBy(timer =>
                        (timer.Mount.GroupID, Single: timer.Mount.GroupID == null ? timer : null)
                    )
            )
                _timedWeaponGroups.Add(
                    new TimedWeaponGroup(
                        unit,
                        timers.ToArray(),
                        GetBatteryForGroup(unit, timers.Key.GroupID)
                    )
                );
        }

        /// <summary>
        /// Locates the charge pool used by members of a group that also contains timed mounts.
        /// </summary>
        /// <param name="unit">The ship with the installed charge pools.</param>
        /// <param name="groupID">The authored group ID.</param>
        /// <returns>The pool index, when the group includes charge-powered mounts.</returns>
        private static int? GetBatteryForGroup(CombatUnit unit, string groupID)
        {
            if (groupID == null)
                return null;

            for (int battery = 0; battery < unit.BatteryCount; battery++)
            {
                IReadOnlyList<Hardpoint> mounts = unit.GetBatteryMounts(battery);
                if (mounts.Count > 0 && mounts[0].GroupID == groupID)
                    return battery;
            }
            return null;
        }

        /// <summary>
        /// Applies due shots and starts ready groups at the current weapon timestamp.
        /// </summary>
        /// <param name="time">The current weapon timestamp in milliseconds.</param>
        private void AdvanceTimedWeaponsAt(double time)
        {
            DispatchWeaponCommands(time);
            foreach (TimedWeaponGroup weapons in _timedWeaponGroups)
            {
                CombatUnit unit = weapons.Unit;
                if (!CanFireTimedWeapon(unit) || GetGroup(unit) is not TacticalCombatGroup group)
                    continue;
                if (
                    weapons.ChargePool is int battery
                    && unit.GetBatteryCapacity(battery) > 0
                    && !unit.IsBatteryReady(battery)
                )
                    continue;

                double readyAt = 0;
                foreach (CombatUnit.WeaponTimer timer in weapons.Timers)
                    if (timer.Mount.IsOperational)
                        readyAt = timer.FiringBurst
                            ? double.PositiveInfinity
                            : Math.Max(readyAt, timer.ReadyAtMilliseconds);
                if (readyAt > time)
                    continue;

                // Admit gun targets together before the first hitscan shot changes the battlefield.
                for (int index = 0; index < weapons.Timers.Length; index++)
                {
                    CombatUnit.WeaponTimer timer = weapons.Timers[index];
                    CombatUnit target = SelectWeaponTarget(unit, group, timer.Mount);
                    weapons.Targets[index] = target;
                    timer.FiringBurst = target != null;
                }

                double fireTime = readyAt > time - 1 ? readyAt : time;
                double chargeSpent = 0;
                for (int index = 0; index < weapons.Timers.Length; index++)
                {
                    if (weapons.Targets[index] is not { } target)
                        continue;
                    CombatUnit.WeaponTimer timer = weapons.Timers[index];
                    WeaponData weapon = timer.Mount.Weapon;
                    TacticalCombatShot shot = new(
                        unit,
                        target,
                        weapon.WeaponType,
                        TacticalCombatFireControl.GetShotDamage(weapon, target.IsFighter),
                        timer.Arc,
                        timer.HardpointIndex
                    );
                    FireInstalledWeapon(shot, weapon.VolleyShots, fireTime, timer);
                    if (!timer.Mount.UsesTimedFire)
                        chargeSpent += weapon.VolleyDamage;
                }
                if (weapons.ChargePool is int spentBattery && chargeSpent > 0)
                    unit.DischargeBattery(spentBattery, chargeSpent);
            }
            DispatchWeaponCommands(time);
        }

        private sealed class TimedWeaponGroup
        {
            internal CombatUnit Unit { get; }
            internal CombatUnit.WeaponTimer[] Timers { get; }
            internal CombatUnit[] Targets { get; }
            internal int? ChargePool { get; }

            /// <summary>
            /// Creates the firing group and its target buffer.
            /// </summary>
            /// <param name="unit">The combat unit that owns the mounts.</param>
            /// <param name="timers">Each member's cooldown and burst state.</param>
            /// <param name="chargePool">The pool serving any members that use charge readiness.</param>
            public TimedWeaponGroup(
                CombatUnit unit,
                CombatUnit.WeaponTimer[] timers,
                int? chargePool
            )
            {
                Unit = unit;
                Timers = timers;
                Targets = new CombatUnit[timers.Length];
                ChargePool = chargePool;
            }
        }

        /// <summary>
        /// Checks the unit and its current orders for fire restrictions.
        /// </summary>
        /// <param name="unit">Unit preparing to fire.</param>
        /// <returns>Whether the unit may fire a timed weapon.</returns>
        private bool CanFireTimedWeapon(CombatUnit unit) =>
            unit.IsTargetable
            && unit.Status != CombatUnitStatus.PreparingHyperspace
            && unit.GetDamage(TacticalShipSystem.Weapons) < 4
            && !(unit.AttackDelay > 0)
            && GetGroup(unit) is { ActiveOrder: not TacticalCombatOrder.HoldFire };

        /// <summary>
        /// Reads the real firing target. A turret can track an eligible target as it comes into range.
        /// </summary>
        /// <param name="source">The firing participant.</param>
        /// <param name="mount">The mount seeking a target.</param>
        /// <returns>The target to track, when available.</returns>
        internal CombatUnit GetTurretTarget(CombatUnit source, Hardpoint mount)
        {
            if (
                !mount.IsOperational
                || mount.Weapon == null
                || !source.IsTargetable
                || source.Status == CombatUnitStatus.PreparingHyperspace
                || source.GetDamage(TacticalShipSystem.Weapons) >= 4
                || GetGroup(source) is not { ActiveOrder: not TacticalCombatOrder.HoldFire } group
            )
                return null;

            return SelectWeaponTarget(source, group, mount)
                ?? SelectWeaponTarget(source, group, mount, requireRange: false);
        }

        /// <summary>
        /// Chooses the designated target or the first candidate the mount can reach.
        /// </summary>
        /// <param name="source">Firing unit.</param>
        /// <param name="group">Group supplying target priorities.</param>
        /// <param name="mount">Mount preparing to fire.</param>
        /// <param name="requireRange">Whether acquisition requires the target to be within weapon range.</param>
        /// <returns>The target that the mount can engage, if any.</returns>
        private static CombatUnit SelectWeaponTarget(
            CombatUnit source,
            TacticalCombatGroup group,
            Hardpoint mount,
            bool requireRange = true
        )
        {
            if (CanAimAt(source, group.PrimaryTarget, mount, requireRange))
                return group.PrimaryTarget;
            foreach (CombatUnit candidate in group.ComputedTargets)
                if (CanAimAt(source, candidate, mount, requireRange))
                    return candidate;
            return null;
        }

        /// <summary>
        /// Checks target eligibility, range, and the hardpoint's firing sector.
        /// </summary>
        /// <param name="source">Firing unit.</param>
        /// <param name="target">Proposed target.</param>
        /// <param name="mount">Mount whose aim is being checked.</param>
        /// <param name="requireRange">Whether acquisition requires the target to be within weapon range.</param>
        /// <returns>Whether the mount can fire at the target.</returns>
        private static bool CanAimAt(
            CombatUnit source,
            CombatUnit target,
            Hardpoint mount,
            bool requireRange = true
        )
        {
            if (!mount.IsOperational || target?.IsTargetable != true || target.Side == source.Side)
                return false;
            Vector3 delta = target.Position - source.Position;
            if (
                requireRange
                && !(TacticalCombatGeometry.MeasureTargetDistance(delta) <= mount.Weapon.Range)
            )
                return false;

            TacticalWeaponArc standardArc = source.IsFighter
                ? TacticalWeaponArc.Forward
                : TacticalCombatGeometry.GetWeaponArc(source.Heading, delta);
            return TacticalCombatGeometry.CanAimMount(
                mount,
                source.Heading,
                delta,
                standardArc,
                source.IsFighter
            );
        }

        /// <summary>
        /// Fires one projectile and schedules the next shot or the end of the burst's cooldown.
        /// </summary>
        /// <param name="shot">The firing mount and its locked target.</param>
        /// <param name="remaining">Number of shots left in the burst including this shot.</param>
        /// <param name="now">Scheduled time of this shot in milliseconds.</param>
        /// <param name="admittedTimer">The mount already admitted at the start of a group volley.</param>
        private void FireInstalledWeapon(
            TacticalCombatShot shot,
            int remaining,
            double now,
            CombatUnit.WeaponTimer admittedTimer = null
        )
        {
            CombatUnit unit = shot.Source;
            CombatUnit.WeaponTimer timer = admittedTimer;
            if (timer == null)
            {
                foreach (CombatUnit.WeaponTimer candidate in unit.GetWeaponTimers())
                    if (
                        candidate.Arc == shot.Arc
                        && candidate.HardpointIndex == shot.HardpointIndex
                    )
                    {
                        timer = candidate;
                        break;
                    }
                if (timer == null)
                    return;

                if (!CanFireTimedWeapon(unit) || !CanAimAt(unit, shot.Target, timer.Mount))
                {
                    timer.FiringBurst = false;
                    SetWeaponCooldown(timer, timer.Mount.Weapon, now);
                    return;
                }
            }
            WeaponData weapon = timer.Mount.Weapon;

            Audio.EnqueueFiringSound(shot, GetSide(unit.Side).FactionIndex);
            ShotFired?.Invoke(shot);
            double chance = TacticalCombatFireControl.GetAccuracy(weapon, shot.Target.IsFighter);
            if (shot.Strength > 0 && (chance >= 1 || chance > 0 && _random.NextDouble() < chance))
            {
                Command hit = new(
                    CommandKind.Hit,
                    unit,
                    shot.Target,
                    shot,
                    position: unit.Position
                );
                ProjectileData projectile = weapon.Projectile;
                if (projectile.DeliveryMode == WeaponDeliveryMode.Hitscan)
                    ApplyCommand(hit);
                else
                {
                    double flightSeconds =
                        projectile.Speed > 0 && float.IsFinite(projectile.Speed)
                            ? TacticalCombatGeometry.MeasureTargetDistance(
                                shot.Target.Position - unit.Position
                            ) / projectile.Speed
                            : shot.ImpactDelay;
                    QueueWeaponCommand(now + flightSeconds * 1000, hit);
                }
            }

            if (remaining > 1)
            {
                double interval = TacticalCombatFireControl.GetFireInterval(weapon);
                // A burst with no explicit separation still advances on the millisecond battle clock.
                QueueWeaponCommand(
                    now + (interval > 0 ? interval * 1000 : 1),
                    new(CommandKind.FireWeapon, unit, shot.Target, shot, value: remaining - 1)
                );
                return;
            }

            timer.FiringBurst = false;
            SetWeaponCooldown(timer, weapon, now);
        }

        /// <summary>
        /// Starts the mount's next cooldown from the scheduled end of its burst.
        /// </summary>
        /// <param name="timer">Timer for the firing mount.</param>
        /// <param name="weapon">Authored cooldown settings.</param>
        /// <param name="now">Scheduled time of burst completion in milliseconds.</param>
        private void SetWeaponCooldown(CombatUnit.WeaponTimer timer, WeaponData weapon, double now)
        {
            if (!timer.Mount.UsesTimedFire)
            {
                timer.ReadyAtMilliseconds = now;
                return;
            }

            (double minimum, double maximum) = TacticalCombatFireControl.GetCooldown(weapon);
            double seconds =
                maximum > minimum ? minimum + (maximum - minimum) * _random.NextDouble() : minimum;
            timer.ReadyAtMilliseconds =
                now + Math.Max(1, Math.Min(seconds, double.MaxValue / 1024) * 1000);
        }

        /// <summary>
        /// Enqueues a shot or impact on the weapon clock.
        /// </summary>
        /// <param name="time">Due time in milliseconds.</param>
        /// <param name="command">Weapon command to enqueue.</param>
        private void QueueWeaponCommand(double time, Command command)
        {
            if (!_weaponCommands.TryGetValue(time, out Queue<Command> bucket))
            {
                bucket = new();
                _weaponCommands.Add(time, bucket);
            }
            bucket.Enqueue(command);
        }

        /// <summary>
        /// Applies due weapon commands in time and insertion order.
        /// </summary>
        /// <param name="time">The active weapon clock in milliseconds.</param>
        private void DispatchWeaponCommands(double time)
        {
            while (_weaponCommands.Count > 0)
            {
                using var commands = _weaponCommands.GetEnumerator();
                commands.MoveNext();
                (double due, Queue<Command> bucket) = commands.Current;
                if (due > time)
                    return;
                Command command = bucket.Dequeue();
                if (bucket.Count == 0)
                    _weaponCommands.Remove(due);
                ApplyCommand(command, due);
            }
        }
    }
}
