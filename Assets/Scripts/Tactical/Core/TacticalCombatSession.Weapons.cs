using System;
using System.Collections.Generic;
using System.Numerics;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using CommandKind = Rebellion.Game.Combat.ActiveBattle.CommandKind;

namespace Rebellion.Tactical
{
    public sealed partial class TacticalCombatSession
    {
        private readonly List<(CombatUnit Unit, CombatUnit.WeaponTimer Timer)> _timedWeapons =
            new();
        private readonly SortedDictionary<double, Queue<Command>> _weaponCommands = new();
        private double? _weaponTimeMilliseconds;

        /// <summary>
        /// Processes timed weapons at each admitted millisecond of battle time.
        /// </summary>
        /// <param name="elapsedMilliseconds">Elapsed active battle time in milliseconds.</param>
        private void AdvanceTimedWeapons(float elapsedMilliseconds)
        {
            if (
                _timedWeapons.Count == 0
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
        /// Registers the timed banks installed on a newly registered ship.
        /// </summary>
        /// <param name="unit">The combat unit entering the weapon schedule.</param>
        private void RegisterTimedWeapons(CombatUnit unit)
        {
            foreach (CombatUnit.WeaponTimer timer in unit.GetWeaponTimers())
                _timedWeapons.Add((unit, timer));
        }

        /// <summary>
        /// Applies due shots and starts ready banks at the current weapon timestamp.
        /// </summary>
        /// <param name="time">Current weapon-clock time in milliseconds.</param>
        private void AdvanceTimedWeaponsAt(double time)
        {
            DispatchWeaponCommands(time);
            foreach (var (unit, timer) in _timedWeapons)
            {
                if (
                    timer.FiringBurst
                    || timer.ReadyAtMilliseconds > time
                    || !timer.Mount.IsOperational
                    || !CanFireTimedWeapon(unit)
                    || GetGroup(unit) is not TacticalCombatGroup group
                )
                    continue;

                WeaponBank bank = timer.Bank;
                CombatUnit target = SelectWeaponTarget(unit, group, timer.Mount, bank);
                if (target == null)
                    continue;

                timer.FiringBurst = true;
                double readyAt = timer.ReadyAtMilliseconds;
                double fireTime = readyAt > time - 1 ? readyAt : time;
                TacticalCombatShot shot = new(
                    unit,
                    target,
                    bank.WeaponType,
                    TacticalCombatFireControl.GetShotDamage(bank, target.IsFighter),
                    timer.Arc,
                    timer.HardpointIndex,
                    bank.BankID
                );
                FireInstalledWeapon(shot, bank.VolleyShots, fireTime, timer);
            }
            DispatchWeaponCommands(time);
        }

        /// <summary>
        /// Checks the unit and its current orders for fire restrictions.
        /// </summary>
        /// <param name="unit">Unit preparing to fire.</param>
        /// <returns>Whether the unit may fire a timed weapon.</returns>
        private bool CanFireTimedWeapon(CombatUnit unit) =>
            unit.IsTargetable
            && unit.Status != CombatUnitStatus.PreparingHyperspace
            && TacticalCombatDamage.GetDamage(unit, TacticalShipSystem.Weapons) < 4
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
                || mount.Banks is not { Count: > 0 }
                || !source.IsTargetable
                || source.Status == CombatUnitStatus.PreparingHyperspace
                || TacticalCombatDamage.GetDamage(source, TacticalShipSystem.Weapons) >= 4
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
        /// <param name="bank">The scheduled bank, or null when acquiring for the mount.</param>
        /// <param name="requireRange">Whether acquisition requires the target to be within weapon range.</param>
        /// <returns>The target that the mount can engage, if any.</returns>
        private static CombatUnit SelectWeaponTarget(
            CombatUnit source,
            TacticalCombatGroup group,
            Hardpoint mount,
            WeaponBank bank = null,
            bool requireRange = true
        )
        {
            if (CanAimAt(source, group.PrimaryTarget, mount, bank, requireRange))
                return group.PrimaryTarget;
            foreach (CombatUnit candidate in group.ComputedTargets)
                if (CanAimAt(source, candidate, mount, bank, requireRange))
                    return candidate;
            return null;
        }

        /// <summary>
        /// Checks target eligibility, range, and the hardpoint's firing sector.
        /// </summary>
        /// <param name="source">Firing unit.</param>
        /// <param name="target">Proposed target.</param>
        /// <param name="mount">Mount whose aim is being checked.</param>
        /// <param name="bank">The scheduled bank, or null when acquiring for the mount.</param>
        /// <param name="requireRange">Whether acquisition requires the target to be within weapon range.</param>
        /// <returns>Whether the mount can fire at the target.</returns>
        private static bool CanAimAt(
            CombatUnit source,
            CombatUnit target,
            Hardpoint mount,
            WeaponBank bank = null,
            bool requireRange = true
        )
        {
            if (!mount.IsOperational || target?.IsTargetable != true || target.Side == source.Side)
                return false;
            Vector3 delta = target.Position - source.Position;
            if (requireRange)
            {
                double distance = TacticalCombatGeometry.MeasureTargetDistance(delta);
                if (
                    bank != null
                        ? !(distance <= bank.Range)
                        : !mount.Banks.Exists(item => distance <= item.Range)
                )
                    return false;
            }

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
        /// <param name="admittedTimer">The bank already admitted at the start of a burst.</param>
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
                        && candidate.BankID == shot.BankID
                    )
                    {
                        timer = candidate;
                        break;
                    }
                if (timer == null)
                    return;

                if (
                    !CanFireTimedWeapon(unit)
                    || !CanAimAt(unit, shot.Target, timer.Mount, timer.Bank)
                )
                {
                    timer.FiringBurst = false;
                    SetWeaponCooldown(timer, timer.Bank, now);
                    return;
                }
            }
            WeaponBank weapon = timer.Bank;

            Audio.EnqueueWeaponSounds(shot);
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
        private void SetWeaponCooldown(CombatUnit.WeaponTimer timer, WeaponBank weapon, double now)
        {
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
