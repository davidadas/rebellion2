using System;
using System.Collections.Generic;
using System.Numerics;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Tactical
{
    /// <summary>
    /// Captures a weapon discharge and its delayed impact.
    /// </summary>
    public readonly struct TacticalCombatShot
    {
        public CombatUnit Source { get; }
        public CombatUnit Target { get; }
        public HardpointWeaponType Weapon { get; }
        public float Strength { get; }
        public int ImpactDelay { get; }
        public TacticalWeaponArc? Arc { get; }
        public int? HardpointIndex { get; }
        public string BankID { get; }
        public Hardpoint Mount =>
            HardpointIndex is int index ? ResolveHardpoint(Source, Arc, index) : null;
        public WeaponBank MountedWeapon => FindWeapon(Mount, Weapon, BankID);
        public bool IsTimedFire => MountedWeapon?.UsesTimedFire == true;
        public int FiringDelay => Weapon == HardpointWeaponType.IonCannon ? 1 : 0;

        internal IReadOnlyList<Hardpoint> BatteryHardpoints => GetBatteryHardpoints(Source, Arc);

        /// <summary>
        /// Checks whether the mount contributes to this battery discharge.
        /// </summary>
        /// <param name="index">Mount's position within the firing battery.</param>
        /// <returns>The contributing weapon, or null when it did not fire.</returns>
        internal WeaponBank GetParticipatingWeapon(int index)
        {
            if (HardpointIndex.HasValue && HardpointIndex != index)
                return null;
            Hardpoint mount = ResolveHardpoint(Source, Arc, index);
            if (mount?.IsOperational != true)
                return null;
            WeaponBank bank = FindWeapon(mount, Weapon, BankID, batteryOnly: true);
            return bank is { VolleyDamage: not 0 } ? bank : null;
        }

        /// <summary>
        /// Finds the first contributing mount with an effect for the contacted surface.
        /// </summary>
        /// <param name="impact">The contacted surface, or None for the firing sound.</param>
        /// <returns>The contributing mount index, when an effect is authored.</returns>
        internal int? FindImpactEffectMount(TacticalCombatImpactKind impact)
        {
            if (impact is not (TacticalCombatImpactKind.Shield or TacticalCombatImpactKind.Hull))
                return null;
            if (HardpointIndex.HasValue)
                return GetImpactEffect(MountedWeapon, impact) != null ? HardpointIndex : null;
            for (int index = 0; index < BatteryHardpoints.Count; index++)
                if (GetImpactEffect(GetParticipatingWeapon(index), impact) != null)
                    return index;
            return null;
        }

        /// <summary>
        /// Gets the projectile effect for the contacted surface.
        /// </summary>
        /// <param name="weapon">The bank that fired the shot.</param>
        /// <param name="impact">The contacted surface, or None for the firing sound.</param>
        /// <returns>The impact effect, when authored.</returns>
        internal static CombatEffect GetImpactEffect(
            WeaponBank weapon,
            TacticalCombatImpactKind impact
        ) =>
            impact switch
            {
                TacticalCombatImpactKind.Shield => weapon?.Projectile?.ShieldImpactEffect,
                TacticalCombatImpactKind.Hull => weapon?.Projectile?.HullImpactEffect,
                _ => null,
            };

        /// <summary>
        /// Resolves the bank on a mount referenced by an authoritative battle event.
        /// </summary>
        /// <param name="source">The firing combatant.</param>
        /// <param name="arc">The mount's recorded facing.</param>
        /// <param name="index">The recorded mount index for that facing.</param>
        /// <param name="weapon">The expected weapon type when known.</param>
        /// <param name="bankID">The authored bank identity when supplied.</param>
        /// <returns>The matching bank, if present.</returns>
        internal static WeaponBank ResolveMountedWeapon(
            CombatUnit source,
            TacticalWeaponArc? arc,
            int index,
            HardpointWeaponType? weapon,
            string bankID
        ) => FindWeapon(ResolveHardpoint(source, arc, index), weapon, bankID);

        /// <summary>
        /// Finds the matching bank on a mounted hardpoint.
        /// </summary>
        /// <param name="mount">The installed hardpoint.</param>
        /// <param name="weapon">The expected weapon type.</param>
        /// <param name="bankID">The exact bank identity when known.</param>
        /// <param name="batteryOnly">Whether to skip independently timed banks.</param>
        /// <returns>The matching bank, if present.</returns>
        private static WeaponBank FindWeapon(
            Hardpoint mount,
            HardpointWeaponType? weapon,
            string bankID = null,
            bool batteryOnly = false
        ) =>
            mount?.Banks?.Find(bank =>
                (weapon == null || bank.WeaponType == weapon)
                && (bankID == null || bank.BankID == bankID)
                && (!batteryOnly || !bank.UsesTimedFire)
            );

        /// <summary>
        /// Looks up a mount by battery direction and index.
        /// </summary>
        /// <param name="source">Firing unit.</param>
        /// <param name="arc">Battery direction.</param>
        /// <param name="index">Zero-based mount index in the battery.</param>
        /// <returns>The matching hardpoint, if present.</returns>
        internal static Hardpoint ResolveHardpoint(
            CombatUnit source,
            TacticalWeaponArc? arc,
            int index
        )
        {
            IReadOnlyList<Hardpoint> hardpoints = GetBatteryHardpoints(source, arc);
            return (uint)index < (uint)hardpoints.Count ? hardpoints[index] : null;
        }

        /// <summary>
        /// Returns the mounts for the selected battery direction.
        /// </summary>
        /// <param name="source">Firing unit.</param>
        /// <param name="arc">Battery direction, if known.</param>
        /// <returns>The mounts in their registered order.</returns>
        private static IReadOnlyList<Hardpoint> GetBatteryHardpoints(
            CombatUnit source,
            TacticalWeaponArc? arc
        ) =>
            source != null && arc is TacticalWeaponArc direction
                ? source.GetHardpointsFacing(direction)
                : Array.Empty<Hardpoint>();

        /// <summary>
        /// Creates a discharge after firing control selects a battery and target.
        /// </summary>
        /// <param name="source">The firing unit.</param>
        /// <param name="target">The unit receiving the shot.</param>
        /// <param name="weapon">The weapon used.</param>
        /// <param name="strength">The attack strength before target damage handling.</param>
        /// <param name="arc">The firing battery when the shot uses an installed weapon.</param>
        /// <param name="hardpointIndex">The mount firing the projectile within the battery.</param>
        /// <param name="bankID">The authored bank that fired the shot.</param>
        public TacticalCombatShot(
            CombatUnit source,
            CombatUnit target,
            HardpointWeaponType weapon,
            float strength,
            TacticalWeaponArc? arc = null,
            int? hardpointIndex = null,
            string bankID = null
        )
        {
            Source = source;
            Target = target;
            Weapon = weapon;
            Strength = strength;
            Arc = arc;
            HardpointIndex = hardpointIndex;
            BankID = bankID;
            ImpactDelay = weapon
                is HardpointWeaponType.IonCannon
                    or HardpointWeaponType.TorpedoLauncher
                    or HardpointWeaponType.MissileLauncher
                ? 2
                : 1;
        }
    }

    /// <summary>
    /// Selects one ready directional battery per firing opportunity and queues its valid lanes.
    /// This component acquires targets without applying impact damage or changing campaign units.
    /// </summary>
    public sealed class TacticalCombatFireControl
    {
        private const int _laserLane = 0;
        private const int _ionLane = 1;
        private const int _turbolaserLane = 2;
        private static readonly HardpointWeaponType[] _batteryWeapons =
        {
            HardpointWeaponType.LaserCannon,
            HardpointWeaponType.IonCannon,
            HardpointWeaponType.Turbolaser,
        };

        private float[,] _scores = new float[4, _batteryWeapons.Length];
        private CombatUnit[,] _targets = new CombatUnit[4, _batteryWeapons.Length];
        private readonly List<CombatUnit> _neighbors = new();
        public event Action<TacticalCombatShot> ShotRequested;
        public event Action<CombatUnit, CombatUnit> TractorTargetRequested;

        private const float _shotScale = 0.26666668f;
        private const float _laserCapitalScale = 0.167f;

        /// <summary>
        /// Establishes the initial charge and readiness for the deployed participant's batteries.
        /// </summary>
        /// <param name="unit">The deployed participant.</param>
        internal static void InitializeBatteries(CombatUnit unit)
        {
            bool isFighter = unit.IsFighter;
            uint weaponDamage = isFighter
                ? 0
                : TacticalCombatDamage.GetDamage(unit, TacticalShipSystem.Weapons);
            for (int battery = 0; battery < unit.BatteryCount; battery++)
            {
                float capacity = unit.GetBatteryCapacity(battery);
                unit.SetBatteryCharge(
                    battery,
                    !isFighter && capacity > 0 ? capacity : 0,
                    capacity > 0
                );
                if (!isFighter && capacity > 0 && weaponDamage >= 4)
                    unit.ClearBattery(battery);
            }
        }

        /// <summary>
        /// Calculates the squadron's torpedo attack after entry and battle losses.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The torpedo attack strength.</returns>
        internal static float GetTorpedoDamage(CombatUnit unit) => (float)GetTorpedoAttack(unit);

        /// <summary>
        /// Retains the hull-scaled torpedo contribution until its consumer chooses the stored boundary.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The live torpedo attack strength after the per-mount scalar store.</returns>
        internal static double GetTorpedoAttack(CombatUnit unit)
        {
            float strength = (float)(
                (double)(
                    unit.Unit is Starfighter fighter
                        ? fighter.Torpedoes * fighter.MaxSquadronSize
                        : 0
                ) * 0.53333336f
            );
            return (double)unit.Hull * strength / unit.MaximumHull;
        }

        /// <summary>
        /// Gets the weapon recharge available for one second.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The weapon recharge budget after hull and component damage.</returns>
        internal static double GetWeaponRecharge(CombatUnit unit)
        {
            if (unit.IsFighter)
            {
                double recharge = (double)unit.Hull * 3.751f / 8.0f;
                unit.WeaponRechargeSample = (float)recharge;
                return recharge;
            }
            float scaled = unit.ScaleByHull(unit.WeaponRechargeSample);
            double remaining =
                scaled
                - (double)unit.WeaponRechargeSample
                    * 0.25f
                    * TacticalCombatDamage.GetDamage(unit, TacticalShipSystem.Weapons);
            return double.IsNaN(remaining) || remaining < 0 ? 0 : remaining;
        }

        /// <summary>
        /// Compares live weapon recharge with its stored rate after the getter updates its sample.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The recharge ratio, or zero when the stored rate is zero or unordered.</returns>
        internal static double GetWeaponRechargeRatio(CombatUnit unit)
        {
            if (unit.WeaponRechargeSample == 0 || float.IsNaN(unit.WeaponRechargeSample))
                return 0;
            double recharge = GetWeaponRecharge(unit);
            return recharge / unit.WeaponRechargeSample;
        }

        /// <summary>
        /// Advances queued batteries using the unit's recharge budget.
        /// </summary>
        /// <param name="unit">The ship or squadron whose batteries are recharging.</param>
        /// <param name="seconds">The elapsed recharge interval in seconds.</param>
        /// <param name="rechargeRate">The unit's available recharge per second.</param>
        internal static void RechargeBatteries(CombatUnit unit, float seconds, double rechargeRate)
        {
            double available = rechargeRate * seconds;
            for (int order = 0; order < unit.QueuedBatteryCount && available > 0; order++)
            {
                int battery = unit.GetQueuedBattery(order);
                float capacity = unit.GetBatteryCapacity(battery);
                float charge = unit.GetBatteryCharge(battery);
                double remaining = (double)capacity - charge;
                if (double.IsNaN(remaining) || available < remaining)
                {
                    unit.SetBatteryCharge(battery, (float)(available + charge));
                    // Partial fills retain the remaining budget for subsequent batteries.
                }
                else
                {
                    unit.SetBatteryCharge(battery, capacity, true);
                    available -= remaining;
                }
            }

            for (int order = 0; order < unit.QueuedBatteryCount; order++)
                if (unit.IsBatteryReady(unit.GetQueuedBattery(order)))
                    unit.RemoveQueuedBattery(order);
        }

        /// <summary>
        /// Attempts designated targets first, followed by opportunity shots at nearby fighters.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="group">The unit's orders and designated targets.</param>
        /// <param name="spatialIndex">The active battle spatial index.</param>
        /// <param name="random">The battle's firing-opportunity stream.</param>
        public void AcquireTargets(
            CombatUnit unit,
            TacticalCombatGroup group,
            TacticalCombatSpatialIndex spatialIndex,
            IRandomNumberProvider random
        )
        {
            if (
                !unit.IsTargetable
                || unit.Status == CombatUnitStatus.PreparingHyperspace
                || !HasReadyBattery(unit)
            )
                return;
            TacticalCombatOrder order = group.ActiveOrder;
            if (random.NextInt(0, 3) != 0 || order == TacticalCombatOrder.HoldFire)
                return;
            if (_scores.GetLength(0) < unit.BatteryCount)
            {
                _scores = new float[unit.BatteryCount, _batteryWeapons.Length];
                _targets = new CombatUnit[unit.BatteryCount, _batteryWeapons.Length];
            }

            bool aimIndividually = ShouldAimMountsIndividually(unit);
            CombatUnit primary = group.PrimaryTarget;
            int status = 2;
            if (primary != null)
            {
                if (GetStrongestArc(unit, primary.IsFighter, batteryOnly: true) == null)
                    return;
                status = TryDesignatedTarget(unit, primary, aimIndividually);
            }
            for (int index = 0; index < group.ComputedTargets.Count && status == 2; index++)
                status = TryDesignatedTarget(unit, group.ComputedTargets[index], aimIndividually);
            TractorTargetRequested?.Invoke(unit, primary);
            if (
                order is not TacticalCombatOrder.HoldFire and not TacticalCombatOrder.AttackFighters
            )
            {
                if (!HasLaserBattery(unit) || status != 2)
                    return;
            }
            spatialIndex.QueryFighters(unit, GetMaximumRange(unit, batteryOnly: true), _neighbors);
            if (_neighbors.Count == 0)
                return;
            ClearScores();
            for (int index = 0; index < _neighbors.Count; index++)
            {
                CombatUnit candidate = _neighbors[index];
                if (aimIndividually)
                {
                    ScoreAuthoredBatteries(unit, candidate, opportunity: true);
                    continue;
                }
                TacticalWeaponArc arc = GetFiringArc(unit, candidate.Position - unit.Position);
                float distance = (float)
                    TacticalCombatGeometry.MeasureTargetDistance(
                        candidate.Position - unit.Position
                    );
                for (int battery = 0; battery < unit.BatteryCount; battery++)
                {
                    if (unit.GetBatteryFacing(battery) != arc || !unit.IsBatteryReady(battery))
                        continue;
                    ScoreOpportunity(unit, candidate, battery, _laserLane, distance);
                    ScoreOpportunity(unit, candidate, battery, _turbolaserLane, distance);
                }
            }
            FireSelectedBattery(unit, aimIndividually);
        }

        /// <summary>
        /// Checks whether a capital ship needs to aim each mount within its shared batteries.
        /// </summary>
        /// <param name="unit">The firing ship or squadron.</param>
        /// <returns>Whether any battery lane has different ranges or a custom arc.</returns>
        private static bool ShouldAimMountsIndividually(CombatUnit unit)
        {
            if (unit.Unit is not CapitalShip ship)
                return false;

            if (unit.RequiresPerMountBatteryAim)
                return true;

            int lanes = _batteryWeapons.Length;
            Span<double> ranges = stackalloc double[4 * lanes];
            ranges.Fill(double.NaN);
            foreach (Hardpoint mount in ship.GetHardpoints())
            {
                if (mount is not { IsOperational: true, Banks: { } banks })
                    continue;
                foreach (WeaponBank weapon in banks)
                {
                    if (weapon.UsesTimedFire || weapon.VolleyDamage == 0)
                        continue;
                    int lane = Array.IndexOf(_batteryWeapons, weapon.WeaponType);
                    if (lane < 0)
                        continue;
                    if (
                        mount.HasCustomFiringArc
                        || mount.UsesTimedFire && mount.FacingDegrees != (int)mount.BatteryArc * 90
                        || !(weapon.Range >= 0)
                    )
                        return true;
                    int index = (int)mount.BatteryArc * lanes + lane;
                    if (double.IsNaN(ranges[index]))
                        ranges[index] = weapon.Range;
                    else if (ranges[index] != weapon.Range)
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Finds the highest-strength battery for a specified target category.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="targetIsFighter">Whether the target is a squadron.</param>
        /// <returns>The strongest clockwise battery, or null when no battery can damage the target.</returns>
        public static TacticalWeaponArc? GetStrongestArc(CombatUnit unit, bool targetIsFighter) =>
            GetStrongestArc(unit, targetIsFighter, batteryOnly: false);

        /// <summary>
        /// Selects the heading that exposes the most usable weapon damage when a mount has
        /// authored coverage. Weapon coverage stays constant between consecutive arc edges.
        /// </summary>
        /// <param name="unit">The unit attempting to aim.</param>
        /// <param name="target">The selected target.</param>
        /// <param name="heading">The selected heading when there is usable authored coverage.</param>
        /// <returns>Whether the authored arcs support an attack heading.</returns>
        internal static bool TryGetAuthoredAttackHeading(
            CombatUnit unit,
            CombatUnit target,
            out Vector3 heading
        )
        {
            heading = unit.Heading;
            if (unit.Unit is not CapitalShip ship || !unit.HasCustomWeaponAim)
                return false;

            Vector3 delta = target.Position - unit.Position;
            if (delta.X == 0 && delta.Z == 0)
                return true;

            double distance = TacticalCombatGeometry.MeasureTargetDistance(delta);
            double elevation = TacticalCombatGeometry.GetElevation(delta);
            double bearing = Math.Atan2(delta.X, delta.Z);
            List<(Hardpoint Mount, double Damage)> weapons = new();
            List<double> edges = new();
            foreach (Hardpoint mount in ship.GetHardpoints())
            {
                if (mount is not { IsOperational: true, Banks: { } banks })
                    continue;
                double damage = 0;
                foreach (WeaponBank weapon in banks)
                {
                    if (weapon.VolleyDamage <= 0 || !(weapon.Range >= distance))
                        continue;
                    damage += weapon.UsesTimedFire
                        ? GetIndependentAttackRate(weapon, target.IsFighter)
                        : GetRangeScalar(weapon.WeaponType, target.IsFighter) * weapon.VolleyDamage;
                }
                if (!(damage > 0))
                    continue;

                weapons.Add((mount, damage));
                if (mount.HasCustomFiringArc)
                {
                    foreach (FiringArcSector arc in mount.FiringArcs)
                        AddEdges(mount, arc);
                }
                else
                    AddEdges(mount, mount.CreateStandardFiringArc());
            }

            double bestDamage = ScoreHeading(heading);
            float bestAlignment = Vector3.Dot(unit.Heading, heading);
            edges.Sort();
            for (int index = 0; index < edges.Count; index++)
            {
                double start = edges[index];
                double end = index + 1 < edges.Count ? edges[index + 1] : edges[0] + 360;
                if (end <= start)
                    continue;
                double angle = bearing - (start + end) * (Math.PI / 360);
                Vector3 candidate = new((float)Math.Sin(angle), 0, (float)Math.Cos(angle));
                double damage = ScoreHeading(candidate);
                float alignment = Vector3.Dot(unit.Heading, candidate);
                if (
                    damage > bestDamage
                    || damage > 0 && damage == bestDamage && alignment > bestAlignment
                )
                {
                    heading = candidate;
                    bestDamage = damage;
                    bestAlignment = alignment;
                }
            }
            return true;

            void AddEdges(Hardpoint mount, FiringArcSector arc)
            {
                if (
                    !TacticalCombatGeometry.CoversElevation(arc, elevation)
                    || !(arc.SweepDegrees > 0 && arc.SweepDegrees < 360)
                    || !double.IsFinite(arc.StartDegrees + (double)mount.FacingDegrees)
                )
                    return;
                double start = (arc.StartDegrees + (double)mount.FacingDegrees) % 360;
                if (start < 0)
                    start += 360;
                edges.Add(start);
                edges.Add((start + arc.SweepDegrees) % 360);
            }

            double ScoreHeading(Vector3 candidate)
            {
                TacticalWeaponArc standardArc = TacticalCombatGeometry.GetWeaponArc(
                    candidate,
                    delta
                );
                double total = 0;
                foreach (var weapon in weapons)
                    if (
                        TacticalCombatGeometry.CanAimMount(
                            weapon.Mount,
                            candidate,
                            delta,
                            standardArc,
                            false
                        )
                    )
                        total += weapon.Damage;
                return total;
            }
        }

        /// <summary>
        /// Chooses the battery with the highest estimated damage against the target class.
        /// </summary>
        /// <param name="unit">Firing unit.</param>
        /// <param name="targetIsFighter">Whether the target is a starfighter.</param>
        /// <param name="batteryOnly">Whether to exclude independently fired weapons.</param>
        /// <returns>The direction of the strongest battery.</returns>
        private static TacticalWeaponArc? GetStrongestArc(
            CombatUnit unit,
            bool targetIsFighter,
            bool batteryOnly
        )
        {
            TacticalWeaponArc? selected = null;
            float best = 0;
            bool includeIndependent = !batteryOnly && unit.GetWeaponTimers().Count != 0;
            for (int index = 0; index < 4; index++)
            {
                TacticalWeaponArc arc = (TacticalWeaponArc)index;
                double total =
                    (double)
                        TacticalCombatFireControl.GetTargetDamage(
                            unit,
                            arc,
                            HardpointWeaponType.IonCannon,
                            targetIsFighter
                        )
                    + TacticalCombatFireControl.GetTargetDamage(
                        unit,
                        arc,
                        HardpointWeaponType.Turbolaser,
                        targetIsFighter
                    )
                    + TacticalCombatFireControl.GetTargetDamage(
                        unit,
                        arc,
                        HardpointWeaponType.LaserCannon,
                        targetIsFighter
                    );
                if (includeIndependent)
                    total += GetIndependentAttackRate(unit, arc, targetIsFighter);
                if (total > best)
                {
                    best = (float)total;
                    selected = arc;
                }
            }
            return selected;
        }

        /// <summary>
        /// Gets the largest range of a weapon present on any battery.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <returns>The maximum active weapon range.</returns>
        public static float GetMaximumRange(CombatUnit unit) =>
            GetMaximumRange(unit, batteryOnly: false);

        /// <summary>
        /// Finds the longest usable weapon range across all battery directions.
        /// </summary>
        /// <param name="unit">Firing unit.</param>
        /// <param name="batteryOnly">Whether to exclude independently fired weapons.</param>
        /// <returns>The maximum range for the eligible weapons.</returns>
        private static float GetMaximumRange(CombatUnit unit, bool batteryOnly)
        {
            float range = 0;
            for (int arc = 0; arc < 4; arc++)
                foreach (HardpointWeaponType weapon in _batteryWeapons)
                    if (unit.GetBatteryWeaponStrength((TacticalWeaponArc)arc, weapon) != 0)
                        range = Math.Max(
                            range,
                            unit.GetBatteryWeaponRange((TacticalWeaponArc)arc, weapon)
                        );
            if (!batteryOnly)
                foreach (CombatUnit.WeaponTimer timer in unit.GetWeaponTimers())
                    if (
                        timer.Mount.IsOperational
                        && timer.Bank is { Projectile.Damage: > 0 } weapon
                        && double.IsFinite(weapon.Range)
                    )
                        range = Math.Max(range, (float)Math.Min(weapon.Range, float.MaxValue));
            return range;
        }

        /// <summary>
        /// Attempts a designated target without spending an opportunity on a different battery.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="target">The designated target.</param>
        /// <param name="aimIndividually">Whether each mount needs its own range or arc check.</param>
        /// <returns>One for unavailable charge, two for out of range, three for no damage, or four for a discharge.</returns>
        private int TryDesignatedTarget(CombatUnit unit, CombatUnit target, bool aimIndividually)
        {
            if (aimIndividually)
            {
                ClearScores();
                ScoreAuthoredBatteries(unit, target, opportunity: false);
                return FireSelectedBattery(unit, aimIndividually: true) == 4 ? 4 : 2;
            }
            if (target.IsFighter && !unit.IsBatteryReady(TacticalWeaponArc.Forward))
                return 1;
            Vector3 delta = target.Position - unit.Position;
            float squaredDistance = (float)(
                (double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z
            );
            float range = GetMaximumRange(unit, batteryOnly: true);
            double squaredRange = (double)range * range;
            if (double.IsNaN(squaredRange) || squaredRange < squaredDistance)
                return 2;
            ClearScores();
            TacticalWeaponArc arc = GetFiringArc(unit, delta);
            if (!unit.IsBatteryReady(arc))
                return 1;
            float distance = (float)Math.Sqrt(squaredDistance);
            for (int battery = 0; battery < unit.BatteryCount; battery++)
            {
                if (unit.GetBatteryFacing(battery) != arc || !unit.IsBatteryReady(battery))
                    continue;
                for (int lane = 0; lane < _batteryWeapons.Length; lane++)
                {
                    HardpointWeaponType type = _batteryWeapons[lane];
                    double strength = unit.GetBatteryWeaponStrength(battery, type);
                    float weaponRange = unit.GetBatteryWeaponRange(battery, type);
                    if (strength == 0 || float.IsNaN(weaponRange) || weaponRange < distance)
                        continue;
                    _scores[battery, lane] = GetTargetDamage(strength, type, target.IsFighter);
                    _targets[battery, lane] = target;
                }
            }
            return FireSelectedBattery(unit);
        }

        /// <summary>
        /// Scores the ready batteries using the individual arcs of their installed guns.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="target">The proposed target.</param>
        /// <param name="opportunity">Whether the target is an opportunistic fighter.</param>
        private void ScoreAuthoredBatteries(CombatUnit unit, CombatUnit target, bool opportunity)
        {
            Vector3 delta = target.Position - unit.Position;
            TacticalWeaponArc standardArc = GetFiringArc(unit, delta);
            double distance = TacticalCombatGeometry.MeasureTargetDistance(delta);
            for (int index = 0; index < unit.BatteryCount; index++)
            {
                if (!unit.IsBatteryReady(index))
                    continue;
                for (int lane = 0; lane < _batteryWeapons.Length; lane++)
                {
                    HardpointWeaponType type = _batteryWeapons[lane];
                    if (type == HardpointWeaponType.IonCannon && (target.IsFighter || opportunity))
                        continue;
                    double strength = GetAimedBatteryStrength(
                        unit,
                        unit.GetBatteryMount(index),
                        type,
                        delta,
                        standardArc,
                        distance
                    );
                    double damage =
                        (double)_shotScale * GetTargetScale(type, target.IsFighter) * strength;
                    float score = opportunity ? unit.ScaleByHull((float)damage) : (float)damage;
                    if (!(score > _scores[index, lane]))
                        continue;
                    _scores[index, lane] = score;
                    _targets[index, lane] = target;
                }
            }
        }

        /// <summary>
        /// Totals the installed banks that can engage the target from this mount.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="mount">The firing hardpoint.</param>
        /// <param name="type">The weapon type to include.</param>
        /// <param name="delta">The target offset from the firing unit.</param>
        /// <param name="standardArc">The target bearing under standard battery rules.</param>
        /// <param name="distance">The distance to the target.</param>
        /// <returns>The combined volley damage of eligible banks.</returns>
        private static double GetAimedBatteryStrength(
            CombatUnit unit,
            Hardpoint mount,
            HardpointWeaponType type,
            Vector3 delta,
            TacticalWeaponArc standardArc,
            double distance
        )
        {
            if (
                mount is not { IsOperational: true, Banks: { } banks }
                || !TacticalCombatGeometry.CanAimMount(
                    mount,
                    unit.Heading,
                    delta,
                    standardArc,
                    unit.IsFighter
                )
            )
                return 0;

            double strength = 0;
            foreach (WeaponBank bank in banks)
                if (!bank.UsesTimedFire && bank.WeaponType == type && bank.Range >= distance)
                    strength += bank.VolleyDamage;
            return strength;
        }

        /// <summary>
        /// Selects a capital ship's facing battery or a squadron's shared forward battery.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="targetDelta">The target position relative to the firing unit.</param>
        /// <returns>The battery used to score the target.</returns>
        private static TacticalWeaponArc GetFiringArc(CombatUnit unit, Vector3 targetDelta) =>
            unit.IsFighter
                ? TacticalWeaponArc.Forward
                : TacticalCombatGeometry.GetWeaponArc(unit.Heading, targetDelta);

        /// <summary>
        /// Retains a qualifying opportunity target for one battery lane.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="candidate">The possible opportunity target.</param>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <param name="lane">The weapon lane within the battery.</param>
        /// <param name="distance">The distance to the candidate.</param>
        private void ScoreOpportunity(
            CombatUnit unit,
            CombatUnit candidate,
            int battery,
            int lane,
            float distance
        )
        {
            HardpointWeaponType weapon = _batteryWeapons[lane];
            double strength = unit.GetBatteryWeaponStrength(battery, weapon);
            if (strength == 0 || !(unit.GetBatteryWeaponRange(battery, weapon) >= distance))
                return;
            double unscaled = GetOpportunityDamage(strength, weapon);
            if (!(unscaled > _scores[battery, lane]))
                return;
            _scores[battery, lane] = unit.ScaleByHull((float)unscaled);
            _targets[battery, lane] = candidate;
        }

        /// <summary>
        /// Discharges all qualifying lanes on the highest-scoring battery.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="aimIndividually">Whether to capture participation by individual hardpoint.</param>
        /// <returns>Three when no damage is available, otherwise four.</returns>
        private int FireSelectedBattery(CombatUnit unit, bool aimIndividually = false)
        {
            Span<double> scoresByFacing = stackalloc double[4];
            scoresByFacing.Clear();
            for (int battery = 0; battery < unit.BatteryCount; battery++)
                scoresByFacing[(int)unit.GetBatteryFacing(battery)] +=
                    (double)_scores[battery, _turbolaserLane]
                    + _scores[battery, _ionLane]
                    + _scores[battery, _laserLane];

            int selected = -1;
            float best = 0;
            for (int facing = 0; facing < scoresByFacing.Length; facing++)
            {
                double total = scoresByFacing[facing];
                if (total > best)
                {
                    best = (float)total;
                    selected = facing;
                }
            }
            if (selected < 0)
                return 3;

            TacticalWeaponArc direction = (TacticalWeaponArc)selected;
            for (int battery = 0; battery < unit.BatteryCount; battery++)
            {
                if (unit.GetBatteryFacing(battery) != direction)
                    continue;
                FireLane(unit, battery, _ionLane, aimIndividually);
                FireLane(unit, battery, _laserLane, aimIndividually);
                FireLane(unit, battery, _turbolaserLane, aimIndividually);
            }
            return 4;
        }

        /// <summary>
        /// Emits the selected shot and discharges the firing group.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="battery">The charge-powered group's index.</param>
        /// <param name="lane">The weapon lane within the battery.</param>
        /// <param name="aimIndividually">Whether to record the mounts able to aim at the target.</param>
        private void FireLane(CombatUnit unit, int battery, int lane, bool aimIndividually)
        {
            CombatUnit target = _targets[battery, lane];
            float strength = _scores[battery, lane];
            HardpointWeaponType weapon = _batteryWeapons[lane];
            if (
                strength == 0
                || float.IsNaN(strength)
                || target?.IsTargetable != true
                || unit.Status == CombatUnitStatus.PreparingHyperspace
            )
                return;

            double spent = unit.GetBatteryWeaponStrength(battery, weapon);
            if (unit.IsFighter)
            {
                ShotRequested?.Invoke(
                    new TacticalCombatShot(
                        unit,
                        target,
                        weapon,
                        strength,
                        TacticalWeaponArc.Forward
                    )
                );
                if (
                    weapon == HardpointWeaponType.LaserCannon
                    && !target.IsFighter
                    && CanFireTorpedo(unit, target)
                )
                    ShotRequested?.Invoke(
                        new TacticalCombatShot(
                            unit,
                            target,
                            HardpointWeaponType.TorpedoLauncher,
                            GetTorpedoDamage(unit)
                        )
                    );
            }
            else if (unit.GetBatteryMount(battery) is { Banks: { } banks } mount)
            {
                Vector3 delta = target.Position - unit.Position;
                double distance = TacticalCombatGeometry.MeasureTargetDistance(delta);
                TacticalWeaponArc direction = unit.GetBatteryFacing(battery);
                int mountIndex = unit.GetHardpointLocation(mount.ComponentID).Index;
                if (aimIndividually)
                {
                    spent = GetAimedBatteryStrength(
                        unit,
                        mount,
                        weapon,
                        delta,
                        GetFiringArc(unit, delta),
                        distance
                    );
                }
                if (spent == 0)
                    return;

                foreach (WeaponBank bank in banks)
                    if (
                        bank.WeaponType == weapon
                        && !bank.UsesTimedFire
                        && bank.VolleyDamage != 0
                        && (!aimIndividually || bank.Range >= distance)
                    )
                        ShotRequested?.Invoke(
                            new TacticalCombatShot(
                                unit,
                                target,
                                weapon,
                                (float)(strength * (bank.VolleyDamage / spent)),
                                direction,
                                mountIndex,
                                bank.BankID
                            )
                        );
            }
            unit.DischargeBattery(battery, spent);
        }

        /// <summary>
        /// Checks the target's shield ratio and retained distance before a squadron's torpedo discharge.
        /// </summary>
        /// <param name="unit">The firing squadron.</param>
        /// <param name="target">The capital ship receiving the laser discharge.</param>
        /// <returns>Whether the shield and range comparisons admit an accompanying torpedo.</returns>
        private static bool CanFireTorpedo(CombatUnit unit, CombatUnit target)
        {
            double shields = target.GetShieldFraction();
            if (shields != 0 && !double.IsNaN(shields))
                return false;
            double distance = TacticalCombatGeometry.MeasureTargetDistance(
                target.Position - unit.Position
            );
            return double.IsNaN(distance) || !(distance > unit.TorpedoRange);
        }

        /// <summary>
        /// Checks the available weapons against the opposing unit classes, independent of current aim.
        /// </summary>
        /// <param name="participants">The units that can still participate in the encounter.</param>
        /// <returns>Whether either side can deal hull damage.</returns>
        internal static bool CanDamageHulls(
            IEnumerable<(BaseSceneNode Unit, CombatSide Side)> participants
        )
        {
            var targets = new (bool Ships, bool Fighters)[2];
            foreach (var (unit, side) in participants)
            {
                if (unit is Starfighter)
                    targets[(int)side].Fighters = true;
                else if (unit is CapitalShip ship)
                {
                    if (
                        ship.CanDestroyPlanets
                        && ship.ManufacturingStatus == ManufacturingStatus.Complete
                    )
                        return true;
                    targets[(int)side].Ships = true;
                }
            }
            foreach (var (unit, side) in participants)
            {
                var enemy = targets[
                    (int)(side == CombatSide.Attacker ? CombatSide.Defender : CombatSide.Attacker)
                ];
                if (!enemy.Fighters && !enemy.Ships)
                    continue;
                if (unit is Starfighter fighter)
                {
                    // Squadron batteries pool laser strength and take the longest installed laser range.
                    bool damage = false,
                        range = false;
                    foreach (
                        var (mount, bank) in fighter.Components.EnumerateWeaponBanks(
                            operationalOnly: false
                        )
                    )
                        if (mount.Health > 0 && bank.WeaponType == HardpointWeaponType.LaserCannon)
                        {
                            damage |= bank.VolleyDamage > 0;
                            range |= bank.Range > 0;
                        }
                    if (damage && range)
                        return true;
                }
                else if (
                    unit is CapitalShip ship
                    && TacticalCombatDamage.GetDamage(ship, TacticalShipSystem.Weapons) < 4
                )
                    foreach (var (_, bank) in ship.Components.EnumerateWeaponBanks())
                    {
                        if (
                            bank.WeaponType
                                is HardpointWeaponType.None
                                    or HardpointWeaponType.IonCannon
                            || !(bank.VolleyDamage > 0 && bank.Range > 0)
                        )
                            continue;
                        if (!bank.UsesTimedFire)
                        {
                            if (
                                bank.WeaponType
                                is HardpointWeaponType.Turbolaser
                                    or HardpointWeaponType.LaserCannon
                            )
                                return true;
                            continue;
                        }
                        if (
                            enemy.Ships
                                && GetAccuracy(bank, false) > 0
                                && GetShotDamage(bank, false) > 0
                            || enemy.Fighters
                                && GetAccuracy(bank, true) > 0
                                && GetShotDamage(bank, true) > 0
                        )
                            return true;
                    }
            }
            return false;
        }

        /// <summary>
        /// Resolves the hit probability for the target class.
        /// </summary>
        /// <param name="weapon">Authored weapon settings.</param>
        /// <param name="againstFighter">Whether the target is a starfighter.</param>
        /// <returns>The probability that a shot hits.</returns>
        internal static double GetAccuracy(WeaponBank weapon, bool againstFighter)
        {
            WeaponTargetClass target = GetTargetClass(againstFighter);
            double accuracy =
                weapon.AccuracyByTarget?.GetValueOrDefault(target, weapon.Accuracy ?? 1)
                ?? weapon.Accuracy
                ?? 1;
            return double.IsFinite(accuracy) ? Math.Clamp(accuracy, 0, 1) : 1;
        }

        /// <summary>
        /// Applies the target-class damage multiplier to the projectile's base damage.
        /// </summary>
        /// <param name="weapon">Authored weapon settings.</param>
        /// <param name="againstFighter">Whether the target is a starfighter.</param>
        /// <returns>The damage of one successful shot.</returns>
        internal static float GetShotDamage(WeaponBank weapon, bool againstFighter)
        {
            WeaponTargetClass target = GetTargetClass(againstFighter);
            ProjectileData projectile = weapon.Projectile;
            double damage =
                (projectile?.Damage ?? 0)
                * (projectile?.DamageMultiplierByTarget?.GetValueOrDefault(target, 1) ?? 1);
            return damage > 0 && double.IsFinite(damage)
                ? (float)Math.Min(damage, float.MaxValue)
                : 0;
        }

        /// <summary>
        /// Maps combat unit kind to an authored weapon target class.
        /// </summary>
        /// <param name="isFighter">Whether the unit is a starfighter.</param>
        /// <returns>The class used for weapon damage and accuracy overrides.</returns>
        private static WeaponTargetClass GetTargetClass(bool isFighter) =>
            isFighter ? WeaponTargetClass.Starfighter : WeaponTargetClass.CapitalShip;

        /// <summary>
        /// Resolves the minimum and maximum delay after a burst.
        /// </summary>
        /// <param name="weapon">Authored weapon settings.</param>
        /// <returns>The nonnegative cooldown bounds in seconds.</returns>
        internal static (double Minimum, double Maximum) GetCooldown(WeaponBank weapon)
        {
            double minimum = weapon.MinCooldownSeconds ?? weapon.MaxCooldownSeconds ?? 1;
            minimum = double.IsFinite(minimum) ? Math.Max(0, minimum) : 1;
            double maximum = weapon.MaxCooldownSeconds ?? minimum;
            return (minimum, double.IsFinite(maximum) ? Math.Max(minimum, maximum) : minimum);
        }

        /// <summary>
        /// Estimates the sustained damage rate for independently fired mounts in a battery.
        /// </summary>
        /// <param name="unit">Firing unit.</param>
        /// <param name="arc">Battery direction.</param>
        /// <param name="targetIsFighter">Whether the target is a starfighter.</param>
        /// <returns>The combined expected damage per second.</returns>
        internal static double GetIndependentAttackRate(
            CombatUnit unit,
            TacticalWeaponArc arc,
            bool targetIsFighter
        )
        {
            double damage = 0;
            foreach (CombatUnit.WeaponTimer timer in unit.GetWeaponTimers())
                if (
                    timer.Mount.IsOperational
                    && timer.Arc == arc
                    && timer.Bank is WeaponBank weapon
                )
                    damage += GetIndependentAttackRate(weapon, targetIsFighter);
            return damage;
        }

        /// <summary>
        /// Estimates sustained damage from one independently fired weapon.
        /// </summary>
        /// <param name="weapon">Authored weapon settings.</param>
        /// <param name="targetIsFighter">Whether the target is a starfighter.</param>
        /// <returns>The expected damage per second across repeated bursts.</returns>
        internal static double GetIndependentAttackRate(WeaponBank weapon, bool targetIsFighter)
        {
            (double minimum, double maximum) = GetCooldown(weapon);
            double cycle =
                minimum * 0.5 + maximum * 0.5 + (weapon.VolleyShots - 1) * GetFireInterval(weapon);
            return GetShotDamage(weapon, targetIsFighter)
                * (double)weapon.VolleyShots
                * GetAccuracy(weapon, targetIsFighter)
                / Math.Max(cycle, 0.001);
        }

        /// <summary>
        /// Normalizes the authored delay between shots of a burst.
        /// </summary>
        /// <param name="weapon">Authored weapon settings.</param>
        /// <returns>The nonnegative interval in seconds.</returns>
        internal static double GetFireInterval(WeaponBank weapon) =>
            float.IsFinite(weapon.FireIntervalSeconds)
                ? Math.Max(0, weapon.FireIntervalSeconds)
                : 0;

        /// <summary>
        /// Measures the time between timed shots, using one battle-clock millisecond when no delay is set.
        /// </summary>
        /// <param name="weapon">The firing bank.</param>
        /// <returns>The time until the next shot in milliseconds.</returns>
        internal static double GetTimedShotIntervalMilliseconds(WeaponBank weapon)
        {
            double interval = GetFireInterval(weapon);
            return interval > 0 ? interval * 1000 : 1;
        }

        /// <summary>
        /// Clears the reusable battery scores and target slots.
        /// </summary>
        private void ClearScores()
        {
            Array.Clear(_scores, 0, _scores.Length);
            Array.Clear(_targets, 0, _targets.Length);
        }

        /// <summary>
        /// Checks for any charged battery before consuming a firing-opportunity draw.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <returns>Whether any battery is ready.</returns>
        private static bool HasReadyBattery(CombatUnit unit)
        {
            for (int battery = 0; battery < unit.BatteryCount; battery++)
                if (
                    unit.IsBatteryReady(battery)
                    && unit.GetBatteryMount(battery)?.IsOperational != false
                )
                    return true;
            return false;
        }

        /// <summary>
        /// Checks the laser lanes used by opportunity targeting.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <returns>Whether the unit has any laser cannons.</returns>
        private static bool HasLaserBattery(CombatUnit unit)
        {
            for (int arc = 0; arc < 4; arc++)
                if (
                    unit.GetBatteryWeaponStrength(
                        (TacticalWeaponArc)arc,
                        HardpointWeaponType.LaserCannon
                    ) != 0
                )
                    return true;
            return false;
        }

        /// <summary>
        /// Calculates a weapon's attack strength against a designated target.
        /// </summary>
        /// <param name="unit">The unit firing the weapon.</param>
        /// <param name="arc">The firing battery.</param>
        /// <param name="weapon">The battery weapon.</param>
        /// <param name="targetIsFighter">Whether the designated target is a fighter squadron.</param>
        /// <returns>The queued weapon attack strength.</returns>
        internal static float GetTargetDamage(
            CombatUnit unit,
            TacticalWeaponArc arc,
            HardpointWeaponType weapon,
            bool targetIsFighter
        ) => GetTargetDamage(unit.GetBatteryWeaponStrength(arc, weapon), weapon, targetIsFighter);

        /// <summary>
        /// Scales the weapon rating against the designated target class.
        /// </summary>
        /// <param name="strength">The combined volley damage.</param>
        /// <param name="weapon">The weapon type to include.</param>
        /// <param name="targetIsFighter">Whether the target is a fighter squadron.</param>
        /// <returns>The damage to queue for a designated target.</returns>
        private static float GetTargetDamage(
            double strength,
            HardpointWeaponType weapon,
            bool targetIsFighter
        ) =>
            weapon == HardpointWeaponType.IonCannon && targetIsFighter
                ? 0
                : (float)((double)_shotScale * GetTargetScale(weapon, targetIsFighter) * strength);

        /// <summary>
        /// Gets the per-mount stand-off score multiplier, including ion batteries against fighters.
        /// </summary>
        /// <param name="weapon">The battery weapon.</param>
        /// <param name="targetIsFighter">Whether the designated target is a fighter squadron.</param>
        /// <returns>The single-precision lane scalar.</returns>
        internal static float GetRangeScalar(HardpointWeaponType weapon, bool targetIsFighter) =>
            (float)((double)_shotScale * GetTargetScale(weapon, targetIsFighter));

        /// <summary>
        /// Selects the configured lane multiplier for the target category.
        /// </summary>
        /// <param name="weapon">The battery weapon.</param>
        /// <param name="targetIsFighter">Whether the target is a fighter squadron.</param>
        /// <returns>The target-category multiplier.</returns>
        private static float GetTargetScale(HardpointWeaponType weapon, bool targetIsFighter) =>
            weapon == HardpointWeaponType.LaserCannon
                ? targetIsFighter
                    ? 1
                    : _laserCapitalScale
                : targetIsFighter
                    ? 0.5f
                    : 1;

        /// <summary>
        /// Calculates an opportunity shot's complete attack strength while scanning nearby targets.
        /// </summary>
        /// <param name="unit">The unit firing the weapon.</param>
        /// <param name="arc">The firing battery.</param>
        /// <param name="weapon">The battery weapon.</param>
        /// <returns>The opportunity-shot attack strength before hull scaling.</returns>
        internal static double GetOpportunityDamage(
            CombatUnit unit,
            TacticalWeaponArc arc,
            HardpointWeaponType weapon
        ) => GetOpportunityDamage(unit.GetBatteryWeaponStrength(arc, weapon), weapon);

        /// <summary>
        /// Scales the weapon rating for an unassigned opportunity target.
        /// </summary>
        /// <param name="strength">The combined volley damage.</param>
        /// <param name="weapon">The weapon type to include.</param>
        /// <returns>The opportunity damage before the firing unit's hull modifier.</returns>
        private static double GetOpportunityDamage(double strength, HardpointWeaponType weapon) =>
            weapon == HardpointWeaponType.IonCannon
                ? 0
                : (double)_shotScale * GetTargetScale(weapon, targetIsFighter: true) * strength;
    }
}
