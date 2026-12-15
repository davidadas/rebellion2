using System;
using System.Collections.Generic;
using Rebellion.Game.ShipComponents;
using UnityEngine;

namespace Rebellion.Tactical.Rendering
{
    /// <summary>
    /// Poses one authored hardpoint and resolves a barrel tip as each shot is rendered.
    /// </summary>
    internal sealed class TacticalCombatTurret
    {
        private readonly Hardpoint _mount;
        private readonly Model[] _models;
        private Model _referenceModel;
        private float _yaw;
        private float _pitch;
        private float _idleSeconds;
        private int _nextMuzzle;

        /// <summary>
        /// Creates the turret pose owner for one hardpoint.
        /// </summary>
        /// <param name="mount">The installed hardpoint.</param>
        /// <param name="detailCount">The number of ship detail levels.</param>
        internal TacticalCombatTurret(Hardpoint mount, int detailCount)
        {
            _mount = mount;
            _models = new Model[detailCount];
        }

        /// <summary>
        /// Resolves the mount nodes in one model detail level.
        /// </summary>
        /// <param name="detail">The model detail level.</param>
        /// <param name="modelRoot">The root of the loaded model.</param>
        internal void BindModel(int detail, Transform modelRoot)
        {
            Transform yaw = Find(modelRoot, _mount.YawPivot?.ModelNodePath);
            Transform pitch = Find(modelRoot, _mount.PitchPivot?.ModelNodePath);
            Transform[] muzzles = ResolveMuzzles(_mount, modelRoot);

            if (yaw == null && pitch == null && muzzles.Length == 0)
                return;
            Model model = new(yaw, pitch, muzzles);
            _models[detail] = model;
            if (_referenceModel == null || _referenceModel.Pitch == null && pitch != null)
                _referenceModel = model;
        }

        /// <summary>
        /// Resolves available barrel nodes in the hardpoint's firing order.
        /// </summary>
        /// <param name="hardpoint">The installed hardpoint.</param>
        /// <param name="modelRoot">The ship's loaded model root.</param>
        /// <returns>The barrel transforms in authored order.</returns>
        internal static Transform[] ResolveMuzzles(Hardpoint hardpoint, Transform modelRoot)
        {
            if (modelRoot == null || hardpoint.Muzzles is not { Count: > 0 } paths)
                return Array.Empty<Transform>();

            Transform mount = string.IsNullOrWhiteSpace(hardpoint.ModelNodePath)
                ? modelRoot
                : Find(modelRoot, hardpoint.ModelNodePath);
            List<Transform> muzzles = new(paths.Count);
            foreach (string path in paths)
                if (Find(mount, path) is { } muzzle)
                    muzzles.Add(muzzle);
            return muzzles.ToArray();
        }

        /// <summary>
        /// Moves the turret toward its target or idle pose.
        /// </summary>
        /// <param name="detail">The active model detail level.</param>
        /// <param name="target">The world-space aim point, when available.</param>
        /// <param name="elapsedSeconds">The elapsed frame time.</param>
        internal void Advance(int detail, Vector3? target, float elapsedSeconds)
        {
            Model model = _models[detail] ?? _referenceModel;
            if (model == null)
                return;
            if (target.HasValue)
                _idleSeconds = 0;
            else
            {
                _idleSeconds += elapsedSeconds;
                if (_idleSeconds < (_mount.Targeting?.IdleResetDelaySeconds ?? 0))
                    return;
            }

            float yaw = 0;
            float pitch = 0;
            float yawHalfFov = _mount.Targeting?.BaseFovDegrees is float fov
                ? Mathf.Clamp(fov * 0.5f, 0f, 180f)
                : 180f;

            if (target is Vector3 position)
            {
                if (model.Yaw != null)
                {
                    Vector3 direction = InRestFrame(
                        model.Yaw,
                        model.RestYaw,
                        position - model.Yaw.position
                    );
                    yaw =
                        direction.x * direction.x + direction.z * direction.z > 0.000001f
                            ? Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg
                            : _yaw;
                }
                _yaw = StepAngle(_yaw, yaw, _mount.YawPivot, yawHalfFov, elapsedSeconds);
                model.ApplyYaw(_yaw);
                if (model.Pitch != null)
                    pitch = GetPitch(model, position);
            }
            else
                _yaw = StepAngle(_yaw, 0, _mount.YawPivot, yawHalfFov, elapsedSeconds);

            _pitch = StepAngle(_pitch, pitch, _mount.PitchPivot, 180f, elapsedSeconds);
            foreach (Model detailModel in _models)
                detailModel?.ApplyPose(_yaw, _pitch);
        }

        /// <summary>
        /// Advances to the next muzzle on the active model.
        /// </summary>
        /// <param name="detail">The active detail level.</param>
        /// <param name="position">The muzzle world position.</param>
        /// <returns>Whether a muzzle position was resolved.</returns>
        internal bool TryTakeMuzzle(int detail, out Vector3 position)
        {
            Model model = _models[detail];
            if (model is not { Muzzles: { Length: > 0 } })
                foreach (Model candidate in _models)
                    if (candidate is { Muzzles: { Length: > 0 } })
                    {
                        model = candidate;
                        break;
                    }
            if (model is not { Muzzles: { Length: > 0 } })
            {
                position = default;
                return false;
            }

            int index = _nextMuzzle % model.Muzzles.Length;
            _nextMuzzle = (index + 1) % model.Muzzles.Length;
            position = model.Muzzles[index].position;
            return true;
        }

        /// <summary>
        /// Measures the needed barrel elevation in the pivot rest frame.
        /// </summary>
        /// <param name="model">The turret model containing the pitch pivot.</param>
        /// <param name="target">The world-space aim point.</param>
        /// <returns>The next pitch target in degrees.</returns>
        private float GetPitch(Model model, Vector3 target)
        {
            Vector3 direction = target - model.Pitch.position;
            if (model.Yaw != null && _mount.Targeting is { } targeting)
            {
                Vector3 up = model.Yaw.up;
                Vector3 horizontal = Vector3.ProjectOnPlane(direction, up);
                float elevation =
                    Mathf.Atan2(Vector3.Dot(up, direction), horizontal.magnitude) * Mathf.Rad2Deg;
                float high = targeting.MaximumBarrelElevationDegrees ?? 90f;
                float low = targeting.BarrelFovDegrees is float fov
                    ? Mathf.Min(high, 90f - Mathf.Clamp(fov * 0.5f, 0f, 180f))
                    : -90f;
                float clamped = Mathf.Clamp(elevation, low, high);
                if (clamped != elevation && horizontal.sqrMagnitude > 0.000001f)
                {
                    float radians = clamped * Mathf.Deg2Rad;
                    direction =
                        horizontal.normalized * Mathf.Cos(radians) + up * Mathf.Sin(radians);
                }
            }

            Vector3 local = InRestFrame(model.Pitch, model.RestPitch, direction);
            local.x = 0;
            return model.RestBore.sqrMagnitude > 0.000001f && local.sqrMagnitude > 0.000001f
                ? Vector3.SignedAngle(model.RestBore, local, Vector3.right)
                : _pitch;
        }

        /// <summary>
        /// Moves a pivot toward its target within the allowed travel.
        /// </summary>
        /// <param name="current">The current angle in degrees.</param>
        /// <param name="target">The desired angle in degrees.</param>
        /// <param name="pivot">The authored pivot settings.</param>
        /// <param name="halfFov">The allowed half angle in degrees.</param>
        /// <param name="elapsed">The elapsed time in seconds.</param>
        /// <returns>The updated pivot angle.</returns>
        private static float StepAngle(
            float current,
            float target,
            TurretPivot pivot,
            float halfFov,
            float elapsed
        )
        {
            if (pivot == null || !float.IsFinite(pivot.SpeedDegreesPerSecond))
                return current;
            float step = Mathf.Max(0f, pivot.SpeedDegreesPerSecond) * elapsed;
            float minimum = Mathf.Max(-halfFov, pivot.MinDegrees ?? -180f);
            float maximum = Mathf.Min(halfFov, pivot.MaxDegrees ?? 180f);
            if (minimum > maximum)
                return current;
            return minimum <= -180f && maximum >= 180f
                ? Mathf.MoveTowardsAngle(current, target, step)
                : Mathf.MoveTowards(current, Mathf.Clamp(target, minimum, maximum), step);
        }

        /// <summary>
        /// Transforms a world direction into the pivot rest frame.
        /// </summary>
        /// <param name="pivot">The pivot transform.</param>
        /// <param name="rest">The authored rest rotation.</param>
        /// <param name="direction">The world-space direction.</param>
        /// <returns>The direction expressed in the rest frame.</returns>
        private static Vector3 InRestFrame(Transform pivot, Quaternion rest, Vector3 direction)
        {
            Quaternion parent = pivot.parent != null ? pivot.parent.rotation : Quaternion.identity;
            return Quaternion.Inverse(parent * rest) * direction;
        }

        /// <summary>
        /// Resolves a model node from its authored relative path.
        /// </summary>
        /// <param name="root">The model hierarchy to search.</param>
        /// <param name="path">The path relative to the root.</param>
        /// <returns>The resolved transform, when present.</returns>
        private static Transform Find(Transform root, string path) =>
            ContentModelInstance.FindNode(root, path);

        private sealed class Model
        {
            internal Transform Yaw { get; }
            internal Transform Pitch { get; }
            internal Quaternion RestYaw { get; }
            internal Quaternion RestPitch { get; }
            internal Vector3 RestBore { get; }
            internal Transform[] Muzzles { get; }

            /// <summary>
            /// Captures the original pivot rotations and the muzzle nodes.
            /// </summary>
            /// <param name="yaw">The yaw pivot, when present.</param>
            /// <param name="pitch">The pitch pivot, when present.</param>
            /// <param name="muzzles">The loaded muzzle transforms.</param>
            internal Model(Transform yaw, Transform pitch, Transform[] muzzles)
            {
                Yaw = yaw;
                Pitch = pitch;
                RestYaw = yaw != null ? yaw.localRotation : Quaternion.identity;
                RestPitch = pitch != null ? pitch.localRotation : Quaternion.identity;
                Vector3 bore =
                    pitch != null && muzzles.Length > 0
                        ? pitch.InverseTransformDirection(muzzles[0].forward)
                        : Vector3.forward;
                RestBore = Vector3.ProjectOnPlane(bore, Vector3.right);
                Muzzles = muzzles;
            }

            /// <summary>
            /// Applies yaw relative to the rest rotation.
            /// </summary>
            /// <param name="angle">The yaw angle in degrees.</param>
            internal void ApplyYaw(float angle)
            {
                if (Yaw != null)
                    Yaw.localRotation = RestYaw * Quaternion.AngleAxis(angle, Vector3.up);
            }

            /// <summary>
            /// Applies the current yaw and pitch relative to the rest rotations.
            /// </summary>
            /// <param name="yaw">The yaw angle in degrees.</param>
            /// <param name="pitch">The pitch angle in degrees.</param>
            internal void ApplyPose(float yaw, float pitch)
            {
                ApplyYaw(yaw);
                if (Pitch != null)
                    Pitch.localRotation = RestPitch * Quaternion.AngleAxis(pitch, Vector3.right);
            }
        }
    }
}
