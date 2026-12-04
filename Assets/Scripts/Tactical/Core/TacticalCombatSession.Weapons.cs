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
        private readonly List<CombatUnit> _independentlyArmedUnits = new();
        private readonly SortedDictionary<double, Queue<Command>> _weaponCommands = new();
        private double? _weaponTimeMilliseconds;

        /// <summary>
        /// Processes independent weapons at each admitted millisecond of battle time.
        /// </summary>
        /// <param name="elapsedMilliseconds">Elapsed active battle time in milliseconds.</param>
        private void AdvanceIndependentWeapons(float elapsedMilliseconds)
        {
            if (
                _independentlyArmedUnits.Count == 0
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
                AdvanceIndependentWeaponsAt(0);
            }
            double end =
                previous
                + Math.Min(elapsedMilliseconds, TacticalCombatScheduler.PeriodMilliseconds);
            for (double tick = Math.Floor(previous) + 1; tick <= end; tick++)
                AdvanceIndependentWeaponsAt(tick);
            _weaponTimeMilliseconds = end;
        }

        /// <summary>
        /// Applies due shots and starts ready bursts at an admitted battle timestamp.
        /// </summary>
        /// <param name="time">The active weapon clock in milliseconds.</param>
        private void AdvanceIndependentWeaponsAt(double time)
        {
            DispatchWeaponCommands(time);
            foreach (CombatUnit unit in _independentlyArmedUnits)
            {
                if (
                    !CanFireIndependentWeapon(unit)
                    || GetGroup(unit) is not TacticalCombatGroup group
                )
                    continue;
                foreach (CombatUnit.WeaponTimer timer in unit.GetWeaponTimers())
                {
                    if (timer.FiringBurst || timer.ReadyAtMilliseconds > time)
                        continue;
                    Hardpoint mount = TacticalCombatShot.ResolveHardpoint(
                        unit,
                        timer.Arc,
                        timer.HardpointIndex
                    );
                    if (mount?.Weapon is not { FiresIndependently: true } weapon)
                        continue;

                    CombatUnit target = SelectWeaponTarget(unit, group, mount);
                    if (target == null)
                        continue;
                    timer.FiringBurst = true;
                    TacticalCombatShot shot = new(
                        unit,
                        target,
                        weapon.WeaponType,
                        TacticalCombatFireControl.GetShotDamage(weapon, target.IsFighter),
                        timer.Arc,
                        timer.HardpointIndex
                    );
                    double fireTime =
                        timer.ReadyAtMilliseconds > time - 1 ? timer.ReadyAtMilliseconds : time;
                    FireInstalledWeapon(shot, weapon.VolleyShots, fireTime);
                }
            }
            DispatchWeaponCommands(time);
        }

        /// <summary>
        /// Checks the unit and its current orders for fire restrictions.
        /// </summary>
        /// <param name="unit">Unit preparing to fire.</param>
        /// <returns>Whether the unit may fire an independent weapon.</returns>
        private bool CanFireIndependentWeapon(CombatUnit unit) =>
            unit.IsTargetable
            && unit.Status != CombatUnitStatus.PreparingHyperspace
            && unit.GetDamage(TacticalShipSystem.Weapons) < 4
            && !(unit.AttackDelay > 0)
            && GetGroup(unit) is { ActiveOrder: not TacticalCombatOrder.HoldFire };

        /// <summary>
        /// Reads the real firing target. A turret can track an eligible target as it comes into range.
        /// </summary>
        internal CombatUnit GetTurretTarget(CombatUnit source, Hardpoint mount)
        {
            if (
                mount.Weapon == null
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
            if (target?.IsTargetable != true || target.Side == source.Side)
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
        private void FireInstalledWeapon(TacticalCombatShot shot, int remaining, double now)
        {
            CombatUnit unit = shot.Source;
            TacticalWeaponArc arc = shot.Arc.Value;
            int hardpointIndex = shot.HardpointIndex.Value;
            CombatUnit.WeaponTimer timer = null;
            foreach (CombatUnit.WeaponTimer candidate in unit.GetWeaponTimers())
                if (candidate.Arc == arc && candidate.HardpointIndex == hardpointIndex)
                {
                    timer = candidate;
                    break;
                }
            if (timer == null)
                return;

            Hardpoint mount = TacticalCombatShot.ResolveHardpoint(unit, arc, hardpointIndex);
            if (
                mount?.Weapon is not { FiresIndependently: true } weapon
                || !CanFireIndependentWeapon(unit)
                || !CanAimAt(unit, shot.Target, mount)
            )
            {
                timer.FiringBurst = false;
                if (mount?.Weapon is { FiresIndependently: true } interrupted)
                    SetWeaponCooldown(timer, interrupted, now);
                return;
            }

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
            (double minimum, double maximum) = TacticalCombatFireControl.GetCooldown(weapon);
            double seconds =
                maximum > minimum ? minimum + (maximum - minimum) * _random.NextDouble() : minimum;
            timer.ReadyAtMilliseconds =
                now + Math.Max(1, Math.Min(seconds, double.MaxValue / 1024) * 1000);
        }

        /// <summary>
        /// Enqueues a shot or impact on the independent weapon clock.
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
