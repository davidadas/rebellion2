using System;
using System.Collections.Generic;
using System.Numerics;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Tactical
{
    /// <summary>
    /// Advances capital ships and fighter squadrons with their distinct steering and collision rules.
    /// </summary>
    public sealed class TacticalCombatMotion
    {
        private readonly List<CombatUnit> _neighbors = new();
        private readonly List<CombatUnit> _equalHeight = new();
        private float _lower;
        private float _upper;
        private bool _hasLower;
        private bool _hasUpper;
        private bool _moveUp;
        private bool _moveDown;

        /// <summary>
        /// Calculates the current sublight speed after command support and tractor restraint.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The available movement speed.</returns>
        internal static float GetSpeed(CombatUnit unit)
        {
            return GetMovementBudget(unit, unit.CommandBudget, unit.TractorRestraint);
        }

        /// <summary>
        /// Calculates the current maneuver rating for turning and incoming fighter attacks.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The current maneuver rating.</returns>
        internal static float GetManeuverability(CombatUnit unit)
        {
            return GetTurnBudget(unit, unit.CommandBudget, unit.TractorRestraint);
        }

        /// <summary>
        /// Gets the angular speed selected when the unit entered tactical combat.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The angular speed in radians per second.</returns>
        internal static float GetInitialTurnRate(CombatUnit unit)
        {
            float budget = GetManeuverability(unit);
            if (budget <= 1)
                return 0.2617994f;
            float rate = (float)((double)1.5707964f * budget * 0.11111111f);
            if (unit.MaximumTurnRate > 0)
                rate = Math.Min(rate, unit.MaximumTurnRate);
            return rate;
        }

        /// <summary>
        /// Calculates movement after command support, engine damage, and tractor restraint.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <param name="commandBudget">The side's active command support budget.</param>
        /// <param name="tractorRestraint">The combined opposing tractor restraint.</param>
        /// <returns>The nonnegative available movement speed.</returns>
        internal static float GetMovementBudget(
            CombatUnit unit,
            float commandBudget,
            float tractorRestraint
        ) => (float)GetAvailableMovement(unit, commandBudget, tractorRestraint);

        /// <summary>
        /// Compares live supported movement with the unit's stored engine budget.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <param name="commandBudget">The side's live command support.</param>
        /// <param name="tractorRestraint">The ordered sum of retained tractor contributions.</param>
        /// <returns>The movement ratio, or zero when the stored budget is zero or unordered.</returns>
        internal static double GetMovementRatio(
            CombatUnit unit,
            double commandBudget,
            float tractorRestraint
        ) =>
            unit.MovementBudget == 0 || float.IsNaN(unit.MovementBudget)
                ? 0
                : GetAvailableMovement(unit, commandBudget, tractorRestraint) / unit.MovementBudget;

        /// <summary>
        /// Checks both departure budgets before narrowing movement to a stored single-precision speed.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <param name="commandBudget">The selected command officer's live movement support.</param>
        /// <param name="tractorRestraint">The ordered, single-precision sum of retained tractor contributions.</param>
        /// <returns>Whether installed hyperdrive and available movement budgets are both ordered and nonzero.</returns>
        internal static bool CanEnterHyperspace(
            CombatUnit unit,
            double commandBudget,
            float tractorRestraint
        ) => unit.HasHyperdrive && GetAvailableMovement(unit, commandBudget, tractorRestraint) > 0;

        /// <summary>
        /// Calculates available movement without a return-value store between the budget and its eligibility check.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <param name="commandBudget">The selected command officer's live movement support.</param>
        /// <param name="tractorRestraint">The ordered sum of retained tractor contributions.</param>
        /// <returns>The ordered positive budget, or zero when movement is unavailable.</returns>
        internal static double GetAvailableMovement(
            CombatUnit unit,
            double commandBudget,
            float tractorRestraint
        )
        {
            if (
                !unit.IsFighter && unit.MovementBudget == 0
                || unit.MovementDelay != 0 && !float.IsNaN(unit.MovementDelay)
            )
                return 0;
            double total = commandBudget + unit.MovementBudget;
            double consumed =
                total * 0.25f * TacticalCombatDamage.GetDamage(unit, TacticalShipSystem.Engines);
            double remaining = total - (consumed + tractorRestraint);
            return remaining > 0 ? remaining : 0;
        }

        /// <summary>
        /// Calculates the maneuver rating used by turning and fighter damage.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <param name="commandBudget">The side's active command support budget.</param>
        /// <param name="tractorRestraint">The combined opposing tractor restraint.</param>
        /// <returns>The unit's maneuver rating, capped at nine.</returns>
        internal static float GetTurnBudget(
            CombatUnit unit,
            float commandBudget,
            float tractorRestraint
        )
        {
            if (GetAvailableMovement(unit, commandBudget, tractorRestraint) == 0)
                return 1;
            double value = unit.IsFighter
                ? (double)unit.Maneuverability + 1
                : (double)commandBudget + unit.Maneuverability;
            return (float)Math.Min(value, 9);
        }

        /// <summary>
        /// Retains the hull-scaled tractor contribution until it is added to the target's ordered accumulator.
        /// </summary>
        /// <param name="unit">The unit supplying tractor power.</param>
        /// <param name="target">The target whose distance limits which emitters contribute.</param>
        /// <param name="retained">Whether a retained lock waits for the queued unlock.</param>
        /// <returns>The nonnegative contribution after hull and tractor-system damage.</returns>
        internal static double GetTractorContribution(
            CombatUnit unit,
            CombatUnit target = null,
            bool retained = false
        )
        {
            float power = unit.TractorPower;
            if (target != null && unit.Unit is CapitalShip ship)
            {
                IReadOnlyList<ShipComponent> components = ship.GetComponents();
                float distance = TacticalCombatGeometry.GetTractorDistance(
                    unit.Position,
                    target.Position
                );
                power = 0;
                foreach (ShipComponent component in components)
                    if (
                        component is TractorBeam { IsOperational: true } beam
                        && distance <= beam.Range
                    )
                        power += beam.Power;
                // Keep the native restraint until the queued release is applied.
                if (retained && power == 0)
                    power = ship.Components.GetTractorPower();
            }
            float scaled = unit.ScaleByHull(power);
            double remaining =
                scaled
                - (double)power
                    * 0.25f
                    * TacticalCombatDamage.GetDamage(unit, TacticalShipSystem.TractorBeam);
            return remaining < 0 || double.IsNaN(remaining) ? 0 : remaining;
        }

        /// <summary>
        /// Compares available tractor power with its stored complete-unit budget.
        /// </summary>
        /// <param name="unit">The affected battle unit.</param>
        /// <returns>The tractor ratio, or zero when the stored budget is zero or unordered.</returns>
        internal static double GetTractorRatio(CombatUnit unit) =>
            unit.TractorPower == 0 || float.IsNaN(unit.TractorPower)
                ? 0
                : GetTractorContribution(unit) / unit.TractorPower;

        /// <summary>
        /// Advances one active unit, then clamps it to the battle volume and updates its index.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="group">The unit's active group.</param>
        /// <param name="recoveryPosition">The assigned bay entrance, when recovering.</param>
        /// <param name="battleDepth">The battle deployment span.</param>
        /// <param name="spatialIndex">The battle's spatial indexes.</param>
        /// <param name="elapsedMilliseconds">The continuous movement interval.</param>
        public void Advance(
            CombatUnit unit,
            TacticalCombatGroup group,
            Vector3? recoveryPosition,
            float battleDepth,
            TacticalCombatSpatialIndex spatialIndex,
            float elapsedMilliseconds
        )
        {
            if (unit.Status != CombatUnitStatus.Active)
                return;
            if (unit.IsFighter)
                AdvanceFighter(
                    unit,
                    group,
                    recoveryPosition,
                    battleDepth,
                    spatialIndex,
                    elapsedMilliseconds
                );
            else
                AdvanceCapitalShip(
                    unit,
                    group,
                    recoveryPosition,
                    battleDepth,
                    spatialIndex,
                    elapsedMilliseconds
                );
            float bound = battleDepth * 0.6666667f;
            Vector3 position = unit.Position;
            position.X = ClampCoordinate(position.X, bound);
            position.Y = ClampCoordinate(position.Y, bound);
            position.Z = ClampCoordinate(position.Z, bound);
            unit.Position = position;
            spatialIndex.Update(unit);
        }

        /// <summary>
        /// Applies the lower coordinate bound before the upper bound, including unordered positions.
        /// </summary>
        /// <param name="position">The coordinate after movement.</param>
        /// <param name="bound">The positive-side coordinate boundary.</param>
        /// <returns>The coordinate admitted by the ordered boundary comparisons.</returns>
        private static float ClampCoordinate(float position, float bound)
        {
            float limited = -bound < position ? position : -bound;
            if (limited >= bound)
                limited = bound;
            return limited;
        }

        /// <summary>
        /// Applies capital-ship vertical avoidance, horizontal arrival, and delayed heading steering.
        /// </summary>
        /// <param name="unit">The moving capital ship.</param>
        /// <param name="group">The active group.</param>
        /// <param name="recoveryPosition">The assigned bay entrance, when recovering.</param>
        /// <param name="depth">The deployment span.</param>
        /// <param name="index">The battle spatial index.</param>
        /// <param name="elapsed">The movement interval in milliseconds.</param>
        private void AdvanceCapitalShip(
            CombatUnit unit,
            TacticalCombatGroup group,
            Vector3? recoveryPosition,
            float depth,
            TacticalCombatSpatialIndex index,
            float elapsed
        )
        {
            unit.HasCollision = false;
            float speed = GetSpeed(unit);
            if (speed == 0 || float.IsNaN(speed))
                return;
            Vector3 desired = group.GetMemberMovement(unit, depth, recoveryPosition);
            speed = Math.Min(speed, group.Formation.MovementSpeed);
            _neighbors.Clear();
            if (desired != Vector3.Zero)
                index.QueryCollision(unit, (float)((double)speed * elapsed * 0.001f), _neighbors);
            ResolveVerticalBounds(unit);
            desired = group.GetMemberMovement(unit, depth, recoveryPosition);
            float verticalSpeed = (float)((double)speed * 0.4f);
            float verticalStep = (float)((double)verticalSpeed * elapsed * 0.001f);
            float originalY = unit.Position.Y;
            bool collision = ApplyVerticalSeparation(unit, verticalStep);
            if (desired.Y != 0 && !_moveUp && !_moveDown)
            {
                double step = Math.Min(Math.Abs((double)desired.Y), verticalStep);
                if (desired.Y > 0)
                {
                    if (_hasUpper)
                        step = Math.Min(step, (double)_upper - unit.Position.Y);
                    SetY(unit, (float)(unit.Position.Y + step));
                }
                else
                {
                    if (_hasLower)
                        step = Math.Min(step, (double)unit.Position.Y - _lower);
                    SetY(unit, (float)(unit.Position.Y - step));
                }
                if (step == 0)
                    collision = true;
            }
            if (
                unit.Position.Y != originalY
                && TacticalCombatSpatialIndex.Overlaps(unit, _neighbors)
            )
            {
                collision = true;
                SetY(unit, originalY);
            }
            float dot = (float)(
                (double)unit.Heading.Z * unit.DesiredHeading.Z
                + (double)unit.DesiredHeading.X * unit.Heading.X
            );
            if (dot < 0 || float.IsNaN(dot))
                dot = 0;
            Vector3 previous = unit.Position;
            bool horizontal = false;
            if (desired.X != 0 || desired.Z != 0)
            {
                double length = Math.Sqrt(
                    (double)desired.X * desired.X + (double)desired.Z * desired.Z
                );
                double budget = (double)speed * elapsed * 0.001f;
                if (length <= budget && dot >= 0.7070000171661377f)
                {
                    Vector3 position = unit.Position;
                    position.X += desired.X;
                    position.Z += desired.Z;
                    unit.Position = position;
                    horizontal = true;
                    group.GetMemberMovement(unit, depth, recoveryPosition);
                }
            }
            unit.DesiredHeading = group.GetMemberHeading(unit);
            float turnAngle = TacticalCombatGeometry.GetHeadingAngle(
                unit.Heading,
                unit.DesiredHeading
            );
            float threshold = (float)((double)3.1415927f * 0.020833334f);
            if (GetSpeed(unit) != 0 && elapsed != 0 && turnAngle > threshold)
                unit.Heading = TacticalCombatGeometry.TurnTowards(
                    unit.Heading,
                    unit.DesiredHeading,
                    unit.TurnRate,
                    elapsed,
                    out _
                );
            if (dot != 0 && unit.DesiredMovement != Vector3.Zero)
            {
                unit.Velocity = new Vector3(
                    (float)((double)unit.Heading.X * speed * dot),
                    0,
                    (float)((double)unit.Heading.Z * speed * dot)
                );
                unit.Position = TacticalCombatGeometry.Integrate(
                    unit.Position,
                    unit.Velocity,
                    elapsed
                );
                horizontal = true;
            }
            if (horizontal && TacticalCombatSpatialIndex.Overlaps(unit, _neighbors))
                unit.Position = previous;
            unit.HasCollision = collision;
        }

        /// <summary>
        /// Applies fighter pursuit steering and vertical separation from capital ships.
        /// </summary>
        /// <param name="unit">The moving fighter squadron.</param>
        /// <param name="group">The active group.</param>
        /// <param name="recoveryPosition">The assigned bay entrance, when recovering.</param>
        /// <param name="depth">The deployment span.</param>
        /// <param name="index">The battle spatial index.</param>
        /// <param name="elapsed">The movement interval in milliseconds.</param>
        private void AdvanceFighter(
            CombatUnit unit,
            TacticalCombatGroup group,
            Vector3? recoveryPosition,
            float depth,
            TacticalCombatSpatialIndex index,
            float elapsed
        )
        {
            Vector3 desired = group.GetMemberMovement(unit, depth, recoveryPosition);
            if (desired == Vector3.Zero && group.ActiveOrder == TacticalCombatOrder.Withdraw)
                return;
            unit.DesiredHeading = group.GetMemberHeading(unit);
            unit.Heading = TurnFighter(unit, elapsed);
            float dot = (float)(
                (double)unit.DesiredHeading.X * unit.Heading.X
                + (double)unit.DesiredHeading.Z * unit.Heading.Z
                + (double)unit.DesiredHeading.Y * unit.Heading.Y
            );
            if (dot < 0.25f || float.IsNaN(dot))
                dot = 0.25f;
            double speed = GetAvailableMovement(unit, unit.CommandBudget, unit.TractorRestraint);
            float distance = (float)(speed * dot * elapsed * 0.001f);
            index.QueryCollision(unit, distance, _neighbors);
            ResolveVerticalBounds(unit);
            float verticalSpeed = (float)(speed * 0.4f);
            float step = (float)((double)verticalSpeed * elapsed * 0.001f);
            ApplyVerticalSeparation(unit, step);
            unit.Velocity = new Vector3(
                (float)(speed * unit.Heading.X * dot),
                (float)(speed * unit.Heading.Y * dot),
                (float)(speed * unit.Heading.Z * dot)
            );
            unit.Position = TacticalCombatGeometry.Integrate(unit.Position, unit.Velocity, elapsed);
        }

        /// <summary>
        /// Turns a fighter in the horizontal plane while interpolating its vertical heading.
        /// </summary>
        /// <param name="unit">The steering squadron.</param>
        /// <param name="elapsed">The movement interval in milliseconds.</param>
        /// <returns>The normalized heading after steering.</returns>
        private static Vector3 TurnFighter(CombatUnit unit, float elapsed)
        {
            float angle = TacticalCombatGeometry.GetHeadingAngle(unit.Heading, unit.DesiredHeading);
            if (
                GetAvailableMovement(unit, unit.CommandBudget, unit.TractorRestraint) == 0
                || angle == 0
                || float.IsNaN(angle)
                || elapsed == 0
                || float.IsNaN(elapsed)
            )
                return unit.Heading;
            double ratio = (double)unit.TurnRate * elapsed / ((double)angle * 1000);
            if (ratio >= 1)
                return unit.DesiredHeading;
            float roundedRatio = (float)ratio;
            float dot = (float)(
                (double)unit.DesiredHeading.Z * unit.Heading.Z
                + (double)unit.DesiredHeading.X * unit.Heading.X
            );
            if (float.IsNaN(dot) || dot > 1)
                dot = 1;
            if (dot < -1)
                dot = -1;
            double turn = Math.Acos(dot) * roundedRatio;
            double side =
                -(double)unit.Heading.Z * unit.DesiredHeading.X
                + (double)unit.DesiredHeading.Z * unit.Heading.X;
            if (side < 0 || double.IsNaN(side))
                turn = -turn;
            double cosine = Math.Cos(turn);
            double sine = Math.Sin(turn);
            return TacticalCombatGeometry.NormalizeMovement(
                new Vector3(
                    (float)((double)(float)cosine * unit.Heading.X - sine * unit.Heading.Z),
                    (float)(
                        (double)unit.Heading.Y
                        + ((double)unit.DesiredHeading.Y - unit.Heading.Y) * roundedRatio
                    ),
                    (float)(sine * unit.Heading.X + cosine * unit.Heading.Z)
                )
            );
        }

        /// <summary>
        /// Resolves upper and lower separation bounds, including equal-height tie handling.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        private void ResolveVerticalBounds(CombatUnit unit)
        {
            _lower = -float.MaxValue;
            _upper = float.MaxValue;
            _hasLower = false;
            _hasUpper = false;
            _moveUp = false;
            _moveDown = false;
            _equalHeight.Clear();
            for (int index = 0; index < _neighbors.Count; index++)
            {
                CombatUnit candidate = _neighbors[index];
                double delta = (double)candidate.Position.Y - unit.Position.Y;
                if (delta > 0)
                    UpdateUpper(unit, candidate);
                else if (delta < 0)
                    UpdateLower(unit, candidate);
                else
                    _equalHeight.Add(candidate);
            }
            for (int index = 0; index < _equalHeight.Count; index++)
            {
                CombatUnit candidate = _equalHeight[index];
                if (unchecked((uint)unit.Index) < unchecked((uint)candidate.Index))
                {
                    if (!_hasLower)
                        UpdateUpper(unit, candidate);
                    else if (
                        !_hasUpper
                        || (double)unit.Position.Y - _lower <= (double)_upper - unit.Position.Y
                    )
                        UpdateLower(unit, candidate);
                    else
                        UpdateUpper(unit, candidate);
                }
                else if (!_hasUpper)
                    UpdateLower(unit, candidate);
                else if (!_hasLower)
                    UpdateUpper(unit, candidate);
                else if ((double)unit.Position.Y - _lower <= (double)_upper - unit.Position.Y)
                    UpdateLower(unit, candidate);
                else
                    UpdateUpper(unit, candidate);
            }
        }

        /// <summary>
        /// Separates the unit from the surrounding capital ships.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="step">The available vertical movement.</param>
        /// <returns>Whether the unit is trapped between opposing bounds.</returns>
        private bool ApplyVerticalSeparation(CombatUnit unit, float step)
        {
            if (_moveDown && _moveUp)
            {
                double gap = (double)_upper - _lower;
                if ((double)unit.HalfHeight + unit.HalfHeight <= gap)
                    MoveY(unit, gap * 0.5f - unit.Position.Y, step);
                else
                    return true;
            }
            else if (_moveDown)
                MoveY(unit, (double)_upper - unit.Position.Y, step);
            else if (_moveUp)
                MoveY(unit, (double)_lower - unit.Position.Y, step);
            return false;
        }

        /// <summary>
        /// Adds the vertical exclusion bound below a higher ship.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="candidate">The higher capital ship.</param>
        private void UpdateUpper(CombatUnit unit, CombatUnit candidate)
        {
            _hasUpper = true;
            double value = (double)candidate.Position.Y - candidate.HalfHeight - unit.HalfHeight;
            _upper = (float)Math.Min(value, _upper);
            if (value < unit.Position.Y)
                _moveDown = true;
        }

        /// <summary>
        /// Adds the vertical exclusion bound above a lower ship.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="candidate">The lower capital ship.</param>
        private void UpdateLower(CombatUnit unit, CombatUnit candidate)
        {
            _hasLower = true;
            double value = (double)candidate.Position.Y + candidate.HalfHeight + unit.HalfHeight;
            _lower = (float)Math.Max(value, _lower);
            if (unit.Position.Y < value)
                _moveUp = true;
        }

        /// <summary>
        /// Moves vertically by the available signed distance.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="delta">The requested signed vertical displacement.</param>
        /// <param name="maximumStep">The available vertical movement.</param>
        private static void MoveY(CombatUnit unit, double delta, float maximumStep)
        {
            if (delta > 0)
                SetY(unit, (float)(unit.Position.Y + Math.Min(delta, maximumStep)));
            else if (delta < 0)
                SetY(unit, (float)(unit.Position.Y - Math.Min(-delta, maximumStep)));
        }

        /// <summary>
        /// Updates a position's vertical component without changing its horizontal coordinates.
        /// </summary>
        /// <param name="unit">The moving unit.</param>
        /// <param name="y">The new vertical coordinate.</param>
        private static void SetY(CombatUnit unit, float y)
        {
            Vector3 position = unit.Position;
            position.Y = y;
            unit.Position = position;
        }
    }
}
