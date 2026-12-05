using System;
using System.Numerics;
using Rebellion.Game.ShipComponents;

namespace Rebellion.Tactical
{
    /// <summary>
    /// Provides the geometry shared by tactical movement, targeting, and presentation.
    /// Tactical positions and headings use a forward positive Z axis.
    /// </summary>
    public static class TacticalCombatGeometry
    {
        private const float _quarterTurnComponent = 0.70710677f;

        /// <summary>
        /// Measures the angle above the horizontal ship plane.
        /// </summary>
        /// <param name="delta">The target's displacement in combat space.</param>
        /// <returns>The elevation in degrees.</returns>
        internal static double GetElevation(Vector3 delta)
        {
            double horizontal = Math.Sqrt((double)delta.X * delta.X + (double)delta.Z * delta.Z);
            return Math.Atan2(delta.Y, horizontal) * (180 / Math.PI);
        }

        /// <summary>
        /// Checks the vertical extent of an authored firing sector.
        /// </summary>
        /// <param name="arc">The sector to check.</param>
        /// <param name="elevation">The elevation in degrees.</param>
        /// <returns>Whether the elevation is inside the sector boundaries.</returns>
        internal static bool CoversElevation(FiringArcSector arc, double elevation) =>
            arc != null
            && elevation >= arc.MinElevationDegrees
            && elevation <= arc.MaxElevationDegrees;

        /// <summary>
        /// Checks a mount's authored horizontal and vertical coverage for the ship-relative bearing.
        /// Restricted sectors take precedence over overlapping firing sectors.
        /// </summary>
        /// <param name="mount">The mount with explicit firing coverage.</param>
        /// <param name="heading">The firing ship's heading.</param>
        /// <param name="delta">The direction from the firing ship to its target.</param>
        /// <returns>Whether the mount may shoot in that direction.</returns>
        internal static bool IsInFiringArc(Hardpoint mount, Vector3 heading, Vector3 delta)
        {
            double elevation = GetElevation(delta);
            double yaw =
                Math.Atan2(delta.X, delta.Z) * (180 / Math.PI)
                - Math.Atan2(heading.X, heading.Z) * (180 / Math.PI)
                - mount.FacingDegrees;
            bool canFire = false;
            foreach (FiringArcSector sector in mount.FiringArcs)
            {
                if (!CoversElevation(sector, elevation))
                    continue;
                double offset = (yaw - sector.StartDegrees) % 360;
                if (offset < 0)
                    offset += 360;
                if (!(offset < sector.SweepDegrees))
                    continue;
                if (sector.Mode != FiringArcMode.Fire)
                    return false;
                canFire = true;
            }
            return canFire;
        }

        /// <summary>
        /// Checks whether this mount can aim at the target.
        /// </summary>
        /// <param name="mount">The installed mount.</param>
        /// <param name="heading">The firing ship's heading.</param>
        /// <param name="delta">The target offset from the firing unit.</param>
        /// <param name="standardArc">The bearing under standard battery rules.</param>
        /// <param name="isFighter">Whether the firing unit is a squadron.</param>
        /// <returns>Whether the mount's firing arc includes the target.</returns>
        internal static bool CanAimMount(
            Hardpoint mount,
            Vector3 heading,
            Vector3 delta,
            TacticalWeaponArc standardArc,
            bool isFighter
        )
        {
            if (mount.HasCustomFiringArc)
                return IsInFiringArc(mount, heading, delta);
            if (!mount.Weapon.FiresIndependently)
                return mount.BatteryArc == standardArc;

            TacticalWeaponArc arc = mount.BatteryArc;
            float bearing = mount.FacingDegrees;
            bool defaultFacing = bearing == (int)arc * 90 || !float.IsFinite(bearing);
            float width = mount.FiringArcDegrees;
            if (!(width > 0) || !float.IsFinite(width))
            {
                if (isFighter)
                    return true;
                if (defaultFacing)
                    return arc == standardArc;
                width = 90;
            }

            Vector3 facing = new(heading.X, 0, heading.Z);
            Vector3 right = new(facing.Z, 0, -facing.X);
            Vector3 target = new(delta.X, 0, delta.Z);
            double radians = bearing * Math.PI / 180;
            Vector3 outward = defaultFacing
                ? arc switch
                {
                    TacticalWeaponArc.Starboard => right,
                    TacticalWeaponArc.Aft => -facing,
                    TacticalWeaponArc.Port => -right,
                    _ => facing,
                }
                : (float)Math.Cos(radians) * facing + (float)Math.Sin(radians) * right;
            double span = Math.Sqrt((double)outward.LengthSquared() * target.LengthSquared());
            return span == 0
                || Vector3.Dot(outward, target)
                    >= span * Math.Cos(Math.Min(width, 360) * Math.PI / 360);
        }

        /// <summary>
        /// Selects the weapon battery facing a relative target position.
        /// The positive diagonal belongs to the forward or port battery.
        /// </summary>
        /// <param name="heading">The firing ship's heading.</param>
        /// <param name="targetDelta">The target position relative to the firing ship.</param>
        /// <returns>The facing weapon battery.</returns>
        public static TacticalWeaponArc GetWeaponArc(Vector3 heading, Vector3 targetDelta)
        {
            float firstX = (float)(
                (double)_quarterTurnComponent * heading.X
                - (double)_quarterTurnComponent * heading.Z
            );
            float firstZ = (float)(
                (double)_quarterTurnComponent * heading.X
                + (double)_quarterTurnComponent * heading.Z
            );
            float secondX = (float)(
                (double)_quarterTurnComponent * heading.X
                + (double)_quarterTurnComponent * heading.Z
            );
            float secondZ = (float)(
                -(double)_quarterTurnComponent * heading.X
                + (double)_quarterTurnComponent * heading.Z
            );
            float firstDot = (float)(
                (double)targetDelta.X * firstX + (double)targetDelta.Z * firstZ
            );
            float secondDot = (float)(
                (double)targetDelta.X * secondX + (double)targetDelta.Z * secondZ
            );
            bool firstNegative = firstDot < 0 || float.IsNaN(firstDot);
            bool secondNegative = secondDot < 0 || float.IsNaN(secondDot);
            if (firstNegative)
                return secondNegative ? TacticalWeaponArc.Aft : TacticalWeaponArc.Starboard;
            return secondNegative ? TacticalWeaponArc.Port : TacticalWeaponArc.Forward;
        }

        /// <summary>
        /// Integrates a velocity expressed in tactical distance units per second.
        /// </summary>
        /// <param name="position">The position before movement.</param>
        /// <param name="velocity">The current velocity.</param>
        /// <param name="elapsedMilliseconds">The elapsed movement time in milliseconds.</param>
        /// <returns>The position after movement.</returns>
        public static Vector3 Integrate(
            Vector3 position,
            Vector3 velocity,
            float elapsedMilliseconds
        )
        {
            double elapsed = (double)elapsedMilliseconds * 0.001f;
            float deltaX = (float)(elapsed * velocity.X);
            return new Vector3(
                (float)((double)position.X + deltaX),
                (float)(elapsed * velocity.Y + position.Y),
                (float)(elapsed * velocity.Z + position.Z)
            );
        }

        /// <summary>
        /// Measures the angle between two stored, normalized headings without rescaling their components.
        /// </summary>
        /// <param name="heading">The current heading.</param>
        /// <param name="targetHeading">The requested heading.</param>
        /// <returns>The unsigned angle in radians.</returns>
        public static float GetHeadingAngle(Vector3 heading, Vector3 targetHeading)
        {
            float dot = (float)(
                (double)targetHeading.Y * heading.Y
                + (double)targetHeading.Z * heading.Z
                + (double)targetHeading.X * heading.X
            );
            if (dot > 1)
                dot = 1;
            if (dot < -1)
                dot = -1;
            return (float)Math.Acos(dot);
        }

        /// <summary>
        /// Turns a heading about the vertical axis, snapping to the requested heading
        /// when the available turn reaches it.
        /// </summary>
        /// <param name="heading">The normalized current heading.</param>
        /// <param name="targetHeading">The normalized requested heading.</param>
        /// <param name="turnRate">The available turn rate in radians per second.</param>
        /// <param name="elapsedMilliseconds">The elapsed movement time in milliseconds.</param>
        /// <param name="appliedAngle">Receives the signed applied angle in radians.</param>
        /// <returns>The heading after turning.</returns>
        public static Vector3 TurnTowards(
            Vector3 heading,
            Vector3 targetHeading,
            float turnRate,
            float elapsedMilliseconds,
            out float appliedAngle
        )
        {
            if (elapsedMilliseconds == 0 || float.IsNaN(elapsedMilliseconds))
            {
                appliedAngle = 0;
                return heading;
            }
            float angle = GetHeadingAngle(heading, targetHeading);
            appliedAngle = angle;
            if (angle == 0 || float.IsNaN(angle))
                return heading;

            double side =
                -(double)heading.Z * targetHeading.X
                + (double)targetHeading.Z * heading.X
                + (double)targetHeading.Y * heading.Y;
            double signedAngle = side < 0 || double.IsNaN(side) ? -(double)angle : angle;
            double ratio = (double)turnRate * elapsedMilliseconds / ((double)angle * 1000);
            if (ratio >= 1)
            {
                appliedAngle = (float)signedAngle;
                return targetHeading;
            }

            double turn = ratio * signedAngle;
            float cosine = (float)Math.Cos(turn);
            float sine = (float)Math.Sin(turn);
            appliedAngle = (float)turn;
            return NormalizeTurnDirection(
                new Vector3(
                    (float)((double)heading.X * cosine - (double)sine * heading.Z),
                    heading.Y,
                    (float)((double)heading.X * sine + (double)cosine * heading.Z)
                )
            );
        }

        /// <summary>
        /// Normalizes a turn direction using the stored X/Z/Y magnitude.
        /// </summary>
        /// <param name="direction">The direction to normalize.</param>
        /// <returns>The normalized direction, preserving a zero or unordered magnitude.</returns>
        internal static Vector3 NormalizeTurnDirection(Vector3 direction)
        {
            double x = direction.X;
            double y = direction.Y;
            double z = direction.Z;
            return Normalize(direction, (float)Math.Sqrt(x * x + z * z + y * y));
        }

        /// <summary>
        /// Normalizes a vector while retaining a zero vector without selecting a heading.
        /// </summary>
        /// <param name="vector">The vector to normalize.</param>
        /// <returns>The normalized vector, or the supplied zero vector.</returns>
        public static Vector3 Normalize(Vector3 vector)
        {
            return Normalize(vector, GetLength(vector));
        }

        /// <summary>
        /// Normalizes a movement vector with a 53-bit magnitude and a retained reciprocal scale.
        /// </summary>
        /// <param name="vector">The movement vector to normalize.</param>
        /// <returns>The normalized vector, preserving a zero or unordered magnitude.</returns>
        internal static Vector3 NormalizeMovement(Vector3 vector)
        {
            return Normalize(vector, GetMovementLength(vector));
        }

        /// <summary>
        /// Normalizes a vector using its stored magnitude without rounding the reciprocal scale.
        /// </summary>
        /// <param name="vector">The vector to normalize.</param>
        /// <param name="length">The vector's stored magnitude.</param>
        /// <returns>The normalized vector, preserving a zero or unordered magnitude.</returns>
        internal static Vector3 Normalize(Vector3 vector, float length)
        {
            if (length <= 0 || float.IsNaN(length))
                return vector;
            double inverse = 1.0 / length;
            return new Vector3(
                (float)(vector.X * inverse),
                (float)(vector.Y * inverse),
                (float)(vector.Z * inverse)
            );
        }

        /// <summary>
        /// Normalizes a direction with a stored single-precision scale.
        /// </summary>
        /// <param name="heading">The requested direction before normalization.</param>
        /// <returns>The normalized direction, preserving a zero or unordered direction.</returns>
        internal static Vector3 NormalizeWithStoredScale(Vector3 heading)
        {
            return NormalizeWithStoredScale(heading, GetMovementLength(heading));
        }

        /// <summary>
        /// Measures movement magnitude with 53-bit arithmetic, adding Y and Z squares before X.
        /// </summary>
        /// <param name="vector">The movement vector to measure.</param>
        /// <returns>The magnitude rounded to a float.</returns>
        internal static float GetMovementLength(Vector3 vector)
        {
            return (float)
                Math.Sqrt(
                    (double)vector.Y * vector.Y
                        + (double)vector.Z * vector.Z
                        + (double)vector.X * vector.X
                );
        }

        /// <summary>
        /// Normalizes a direction using its stored magnitude and a single-precision scale.
        /// </summary>
        /// <param name="heading">The requested direction before normalization.</param>
        /// <param name="length">The direction's stored magnitude.</param>
        /// <returns>The normalized direction, preserving a zero or unordered magnitude.</returns>
        internal static Vector3 NormalizeWithStoredScale(Vector3 heading, float length)
        {
            if (!(length > 0))
                return heading;
            float inverse = (float)(1.0 / length);
            return new Vector3(
                (float)((double)heading.X * inverse),
                (float)((double)heading.Y * inverse),
                (float)((double)heading.Z * inverse)
            );
        }

        /// <summary>
        /// Measures a vector's length without storing a single-precision magnitude.
        /// </summary>
        /// <param name="vector">The vector to measure.</param>
        /// <returns>The magnitude before single-precision rounding.</returns>
        internal static double MeasureLength(Vector3 vector)
        {
            return Math.Sqrt(
                (double)vector.X * vector.X
                    + ((double)vector.Y * vector.Y + (double)vector.Z * vector.Z)
            );
        }

        /// <summary>
        /// Measures a target separation in coordinate order without storing the resulting magnitude.
        /// </summary>
        /// <param name="delta">The target position relative to the firing unit.</param>
        /// <returns>The retained target distance before single-precision rounding.</returns>
        internal static double MeasureTargetDistance(Vector3 delta)
        {
            return Math.Sqrt(
                (double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z
            );
        }

        /// <summary>
        /// Measures a tractor separation with retained differences and stored horizontal scratch values.
        /// </summary>
        /// <param name="source">The tractor source position.</param>
        /// <param name="target">The target position.</param>
        /// <returns>The float distance after 53-bit products, ordered Y/Z/X addition, and square root.</returns>
        public static float GetTractorDistance(Vector3 source, Vector3 target)
        {
            double z = (double)source.Z - target.Z;
            float storedZ = (float)z;
            double y = (double)source.Y - target.Y;
            double x = (double)source.X - target.X;
            float storedX = (float)x;
            return (float)Math.Sqrt(y * y + z * storedZ + x * storedX);
        }

        /// <summary>
        /// Measures recovery separation with float stores after differences, squares, and ordered sums.
        /// </summary>
        /// <param name="position">The recovering unit's position.</param>
        /// <param name="destination">The carrier entrance position.</param>
        /// <returns>The single-precision square root of the stored Y/Z/X squared distance.</returns>
        public static float GetRecoveryDistance(Vector3 position, Vector3 destination)
        {
            float x = (float)((double)position.X - destination.X);
            float y = (float)((double)position.Y - destination.Y);
            float z = (float)((double)position.Z - destination.Z);
            float squaredY = (float)((double)y * y);
            float squaredZ = (float)((double)z * z);
            float squaredX = (float)((double)x * x);
            float yz = (float)((double)squaredY + squaredZ);
            float squaredDistance = (float)((double)yz + squaredX);
            return MathF.Sqrt(squaredDistance);
        }

        /// <summary>
        /// Measures a vector's three-dimensional length with a single final float rounding.
        /// </summary>
        /// <param name="vector">The vector to measure.</param>
        /// <returns>The vector's length.</returns>
        public static float GetLength(Vector3 vector)
        {
            return (float)MeasureLength(vector);
        }
    }
}
