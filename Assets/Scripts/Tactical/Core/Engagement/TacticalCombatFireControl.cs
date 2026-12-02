using System;
using System.Collections.Generic;
using System.Numerics;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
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
        internal int[] BatteryMountIndices { get; }
        public Hardpoint Mount =>
            HardpointIndex is int index ? ResolveHardpoint(Source, Arc, index) : null;
        public WeaponData MountedWeapon => Mount?.Weapon;
        public bool IsIndependentFire => MountedWeapon?.FiresIndependently == true;
        public int FiringDelay => Weapon == HardpointWeaponType.IonCannon ? 1 : 0;

        internal IReadOnlyList<Hardpoint> BatteryHardpoints => GetBatteryHardpoints(Source, Arc);

        /// <summary>
        /// Checks whether the mount contributes to this battery discharge.
        /// </summary>
        /// <param name="index">Mount's position within the firing battery.</param>
        /// <returns>The contributing weapon, or null when it did not fire.</returns>
        internal WeaponData GetParticipatingWeapon(int index) =>
            (BatteryMountIndices == null || Array.BinarySearch(BatteryMountIndices, index) >= 0)
            && ResolveMountedWeapon(Source, Arc, index)
                is { VolleyDamage: not 0, FiresIndependently: false } weapon
            && weapon.WeaponType == Weapon
                ? weapon
                : null;

        /// <summary>
        /// Looks up the weapon installed at a hardpoint.
        /// </summary>
        /// <param name="source">Firing unit.</param>
        /// <param name="arc">Battery direction.</param>
        /// <param name="index">Zero-based mount index in the battery.</param>
        /// <returns>The installed weapon, if present.</returns>
        internal static WeaponData ResolveMountedWeapon(
            CombatUnit source,
            TacticalWeaponArc? arc,
            int index
        ) => ResolveHardpoint(source, arc, index)?.Weapon;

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
                ? source.GetBatteryHardpoints(direction)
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
        public TacticalCombatShot(
            CombatUnit source,
            CombatUnit target,
            HardpointWeaponType weapon,
            float strength,
            TacticalWeaponArc? arc = null,
            int? hardpointIndex = null
        )
            : this(source, target, weapon, strength, arc, hardpointIndex, null) { }

        /// <summary>
        /// Captures the mounts admitted by aiming when a modified battery discharges.
        /// </summary>
        /// <param name="source">The firing unit.</param>
        /// <param name="target">The unit receiving the shot.</param>
        /// <param name="weapon">The weapon category.</param>
        /// <param name="strength">The damage before target modifiers.</param>
        /// <param name="arc">The firing battery.</param>
        /// <param name="hardpointIndex">An individual mount for a single-gun shot.</param>
        /// <param name="batteryMountIndices">The mounts participating in a shared volley.</param>
        internal TacticalCombatShot(
            CombatUnit source,
            CombatUnit target,
            HardpointWeaponType weapon,
            float strength,
            TacticalWeaponArc? arc,
            int? hardpointIndex,
            int[] batteryMountIndices
        )
        {
            Source = source;
            Target = target;
            Weapon = weapon;
            Strength = strength;
            Arc = arc;
            HardpointIndex = hardpointIndex;
            BatteryMountIndices = batteryMountIndices;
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

        private readonly float[,] _scores = new float[4, _batteryWeapons.Length];
        private readonly CombatUnit[,] _targets = new CombatUnit[4, _batteryWeapons.Length];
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
            uint weaponDamage = isFighter ? 0 : unit.GetDamage(TacticalShipSystem.Weapons);
            for (int index = 0; index < 4; index++)
            {
                TacticalWeaponArc arc = (TacticalWeaponArc)index;
                float capacity = unit.GetBatteryCapacity(arc);
                unit.SetBatteryCharge(arc, !isFighter && capacity > 0 ? capacity : 0, capacity > 0);
                unit.ResetBatteryRechargePosition(arc);
                if (!isFighter && capacity > 0 && weaponDamage >= 4)
                    unit.ClearBattery(arc);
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
                    * unit.GetDamage(TacticalShipSystem.Weapons);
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
                TacticalWeaponArc arc = unit.GetQueuedBattery(order);
                float capacity = unit.GetBatteryCapacity(arc);
                float charge = unit.GetBatteryCharge(arc);
                double remaining = (double)capacity - charge;
                if (double.IsNaN(remaining) || available < remaining)
                {
                    unit.SetBatteryCharge(arc, (float)(available + charge));
                    // Partial fills retain the remaining budget for subsequent batteries.
                }
                else
                {
                    unit.SetBatteryCharge(arc, capacity, true);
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
                if (!unit.IsBatteryReady(arc))
                    continue;
                float distance = (float)
                    TacticalCombatGeometry.MeasureTargetDistance(
                        candidate.Position - unit.Position
                    );
                ScoreOpportunity(unit, candidate, arc, _laserLane, distance);
                ScoreOpportunity(unit, candidate, arc, _turbolaserLane, distance);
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

            int lanes = _batteryWeapons.Length;
            Span<double> ranges = stackalloc double[4 * lanes];
            ranges.Fill(double.NaN);
            foreach (Hardpoint mount in ship.GetHardpoints())
            {
                if (mount?.Weapon is not { FiresIndependently: false, VolleyDamage: not 0 } weapon)
                    continue;
                int lane = Array.IndexOf(_batteryWeapons, weapon.WeaponType);
                if (lane < 0)
                    continue;
                if (mount.HasCustomFiringArc || !(weapon.Range >= 0))
                    return true;
                int index = (int)mount.BatteryArc * lanes + lane;
                if (double.IsNaN(ranges[index]))
                    ranges[index] = weapon.Range;
                else if (ranges[index] != weapon.Range)
                    return true;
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
        internal static bool TryGetAuthoredAttackHeading(
            CombatUnit unit,
            CombatUnit target,
            out Vector3 heading
        )
        {
            heading = unit.Heading;
            if (
                unit.Unit is not CapitalShip ship
                || !ship.GetHardpoints()
                    .Exists(mount =>
                        mount?.Weapon is { VolleyDamage: > 0 } weapon
                        && (
                            mount.HasCustomFiringArc
                            || weapon.FiresIndependently
                                && (
                                    mount.FacingDegrees != (int)mount.BatteryArc * 90
                                    || mount.FiringArcDegrees > 0
                                )
                        )
                    )
            )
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
                if (
                    mount?.Weapon is not { VolleyDamage: > 0 } weapon
                    || !(weapon.Range >= distance)
                )
                    continue;
                double damage = weapon.FiresIndependently
                    ? GetIndependentAttackRate(weapon, target.IsFighter)
                    : GetRangeScalar(weapon.WeaponType, target.IsFighter) * weapon.VolleyDamage;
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
                if (!batteryOnly)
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
                        TacticalCombatShot.ResolveMountedWeapon(
                            unit,
                            timer.Arc,
                            timer.HardpointIndex
                        )
                            is { Projectile.Damage: > 0 } weapon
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
            for (int weapon = 0; weapon < _batteryWeapons.Length; weapon++)
            {
                HardpointWeaponType type = _batteryWeapons[weapon];
                float weaponRange = unit.GetBatteryWeaponRange(arc, type);
                if (
                    unit.GetBatteryWeaponStrength(arc, type) == 0
                    || float.IsNaN(weaponRange)
                    || weaponRange < distance
                )
                    continue;
                _scores[(int)arc, weapon] = TacticalCombatFireControl.GetTargetDamage(
                    unit,
                    arc,
                    type,
                    target.IsFighter
                );
                _targets[(int)arc, weapon] = target;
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
            for (int index = 0; index < 4; index++)
            {
                TacticalWeaponArc arc = (TacticalWeaponArc)index;
                if (!unit.IsBatteryReady(arc))
                    continue;
                for (int lane = 0; lane < _batteryWeapons.Length; lane++)
                {
                    HardpointWeaponType type = _batteryWeapons[lane];
                    if (type == HardpointWeaponType.IonCannon && (target.IsFighter || opportunity))
                        continue;
                    double strength = GetAimedBatteryStrength(
                        unit,
                        arc,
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
        /// Totals the guns that can engage this target, optionally recording the firing mount indices.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="arc">The battery being scored.</param>
        /// <param name="type">The weapon category.</param>
        /// <param name="delta">The target position relative to the ship.</param>
        /// <param name="standardArc">The battery covering the bearing under standard rules.</param>
        /// <param name="distance">The distance to the target.</param>
        /// <param name="participating">A list to receive indices of contributing mounts.</param>
        /// <returns>The combined strength of the contributing mounts.</returns>
        private static double GetAimedBatteryStrength(
            CombatUnit unit,
            TacticalWeaponArc arc,
            HardpointWeaponType type,
            Vector3 delta,
            TacticalWeaponArc standardArc,
            double distance,
            List<int> participating = null
        )
        {
            IReadOnlyList<Hardpoint> mounts = unit.GetBatteryHardpoints(arc);
            double strength = 0;
            for (int index = 0; index < mounts.Count; index++)
            {
                Hardpoint mount = mounts[index];
                if (
                    mount.Weapon is not { FiresIndependently: false, VolleyDamage: not 0 } weapon
                    || weapon.WeaponType != type
                )
                    continue;
                bool canFire =
                    weapon.Range >= distance
                    && TacticalCombatGeometry.CanAimMount(
                        mount,
                        unit.Heading,
                        delta,
                        standardArc,
                        unit.IsFighter
                    );
                if (!canFire)
                    continue;
                participating?.Add(index);
                strength += weapon.VolleyDamage;
            }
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
        /// <param name="candidate">The candidate squadron.</param>
        /// <param name="arc">The candidate's facing battery.</param>
        /// <param name="lane">The candidate weapon lane.</param>
        /// <param name="distance">The candidate's distance.</param>
        private void ScoreOpportunity(
            CombatUnit unit,
            CombatUnit candidate,
            TacticalWeaponArc arc,
            int lane,
            float distance
        )
        {
            HardpointWeaponType weapon = _batteryWeapons[lane];
            if (
                unit.GetBatteryWeaponStrength(arc, weapon) == 0
                || !(unit.GetBatteryWeaponRange(arc, weapon) >= distance)
            )
                return;
            double unscaled = TacticalCombatFireControl.GetOpportunityDamage(unit, arc, weapon);
            if (!(unscaled > _scores[(int)arc, lane]))
                return;
            _scores[(int)arc, lane] = unit.ScaleByHull((float)unscaled);
            _targets[(int)arc, lane] = candidate;
        }

        /// <summary>
        /// Discharges all qualifying lanes on the highest-scoring battery.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="aimIndividually">Whether to capture participation by individual hardpoint.</param>
        /// <returns>Three when no damage is available, otherwise four.</returns>
        private int FireSelectedBattery(CombatUnit unit, bool aimIndividually = false)
        {
            int selected = -1;
            float best = 0;
            for (int arc = 0; arc < 4; arc++)
            {
                double total =
                    (double)_scores[arc, _turbolaserLane]
                    + _scores[arc, _ionLane]
                    + _scores[arc, _laserLane];
                if (total > best)
                {
                    best = (float)total;
                    selected = arc;
                }
            }
            if (selected < 0)
                return 3;
            FireLane(unit, selected, _ionLane, aimIndividually);
            FireLane(unit, selected, _laserLane, aimIndividually);
            FireLane(unit, selected, _turbolaserLane, aimIndividually);
            return 4;
        }

        /// <summary>
        /// Queues one weapon lane and any fighter torpedoes triggered by its laser discharge.
        /// </summary>
        /// <param name="unit">The firing unit.</param>
        /// <param name="arc">The selected clockwise battery.</param>
        /// <param name="lane">The selected weapon lane.</param>
        /// <param name="aimIndividually">Whether to capture participation by individual hardpoint.</param>
        private void FireLane(CombatUnit unit, int arc, int lane, bool aimIndividually)
        {
            CombatUnit target = _targets[arc, lane];
            float strength = _scores[arc, lane];
            HardpointWeaponType weapon = _batteryWeapons[lane];
            if (
                strength == 0
                || float.IsNaN(strength)
                || target?.IsTargetable != true
                || unit.Status == CombatUnitStatus.PreparingHyperspace
            )
                return;
            TacticalWeaponArc direction = (TacticalWeaponArc)arc;
            if (aimIndividually)
            {
                Vector3 delta = target.Position - unit.Position;
                List<int> participating = new();
                double charge = GetAimedBatteryStrength(
                    unit,
                    direction,
                    weapon,
                    delta,
                    GetFiringArc(unit, delta),
                    TacticalCombatGeometry.MeasureTargetDistance(delta),
                    participating
                );
                ShotRequested?.Invoke(
                    new TacticalCombatShot(
                        unit,
                        target,
                        weapon,
                        strength,
                        direction,
                        null,
                        participating.ToArray()
                    )
                );
                unit.DischargeBattery(direction, charge);
                return;
            }
            ShotRequested?.Invoke(
                new TacticalCombatShot(unit, target, weapon, strength, direction)
            );
            if (
                weapon == HardpointWeaponType.LaserCannon
                && unit.IsFighter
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
            unit.DischargeBattery(direction, weapon);
        }

        /// <summary>
        /// Checks the target's shield ratio and retained distance before a squadron's torpedo discharge.
        /// </summary>
        /// <param name="unit">The firing squadron.</param>
        /// <param name="target">The capital ship receiving the laser discharge.</param>
        /// <returns>Whether the shield and range comparisons admit an accompanying torpedo.</returns>
        private static bool CanFireTorpedo(CombatUnit unit, CombatUnit target)
        {
            double shields = target.HasDirectionalShields
                ? target.GetShieldCharge(
                    TacticalCombatGeometry.GetWeaponArc(
                        target.Heading,
                        unit.Position - target.Position
                    )
                )
                : target.GetShieldFraction();
            if (shields != 0 && !double.IsNaN(shields))
                return false;
            double distance = TacticalCombatGeometry.MeasureTargetDistance(
                target.Position - unit.Position
            );
            return double.IsNaN(distance) || !(distance > unit.TorpedoRange);
        }

        /// <summary>
        /// Resolves the hit probability for the target class.
        /// </summary>
        /// <param name="weapon">Authored weapon settings.</param>
        /// <param name="againstFighter">Whether the target is a starfighter.</param>
        /// <returns>The probability that a shot hits.</returns>
        internal static double GetAccuracy(WeaponData weapon, bool againstFighter)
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
        internal static float GetShotDamage(WeaponData weapon, bool againstFighter)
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
        internal static (double Minimum, double Maximum) GetCooldown(WeaponData weapon)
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
                    timer.Arc == arc
                    && TacticalCombatShot.ResolveMountedWeapon(unit, arc, timer.HardpointIndex)
                        is WeaponData weapon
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
        internal static double GetIndependentAttackRate(WeaponData weapon, bool targetIsFighter)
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
        internal static double GetFireInterval(WeaponData weapon) =>
            float.IsFinite(weapon.FireIntervalSeconds)
                ? Math.Max(0, weapon.FireIntervalSeconds)
                : 0;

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
            for (int arc = 0; arc < 4; arc++)
                if (unit.IsBatteryReady((TacticalWeaponArc)arc))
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
        )
        {
            if (weapon == HardpointWeaponType.IonCannon && targetIsFighter)
                return 0;
            float targetScale = GetTargetScale(weapon, targetIsFighter);
            return (float)(
                (double)_shotScale * targetScale * unit.GetBatteryWeaponStrength(arc, weapon)
            );
        }

        /// <summary>
        /// Gets the rounded per-mount scalar used before recharge and mount count are applied.
        /// </summary>
        /// <param name="weapon">The battery weapon.</param>
        /// <param name="targetIsFighter">Whether the designated target is a fighter squadron.</param>
        /// <returns>The single-precision lane scalar.</returns>
        internal static float GetRangeScalar(HardpointWeaponType weapon, bool targetIsFighter)
        {
            if (weapon == HardpointWeaponType.IonCannon && targetIsFighter)
                return 0;
            float targetScale = GetTargetScale(weapon, targetIsFighter);
            return (float)((double)_shotScale * targetScale);
        }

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
        )
        {
            if (weapon == HardpointWeaponType.IonCannon)
                return 0;
            float targetScale = weapon == HardpointWeaponType.Turbolaser ? 0.5f : 1;
            return (double)_shotScale * targetScale * unit.GetBatteryWeaponStrength(arc, weapon);
        }
    }
}
