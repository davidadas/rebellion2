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

        internal TacticalCombatTurret(Hardpoint mount, int detailCount)
        {
            _mount = mount;
            _models = new Model[detailCount];
        }

        internal void BindModel(int detail, Transform modelRoot)
        {
            Transform mount = string.IsNullOrWhiteSpace(_mount.ModelNodePath)
                ? modelRoot
                : Find(modelRoot, _mount.ModelNodePath);
            Transform yaw = Find(modelRoot, _mount.YawPivot?.ModelNodePath);
            Transform pitch = Find(modelRoot, _mount.PitchPivot?.ModelNodePath);
            List<Transform> muzzles = new();
            if (_mount.Muzzles != null)
                foreach (string path in _mount.Muzzles)
                    if (Find(mount, path) is { } muzzle)
                        muzzles.Add(muzzle);

            if (yaw == null && pitch == null && muzzles.Count == 0)
                return;
            Model model = new(yaw, pitch, muzzles.ToArray());
            _models[detail] = model;
            if (_referenceModel == null || _referenceModel.Pitch == null && pitch != null)
                _referenceModel = model;
        }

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

        private static Vector3 InRestFrame(Transform pivot, Quaternion rest, Vector3 direction)
        {
            Quaternion parent = pivot.parent != null ? pivot.parent.rotation : Quaternion.identity;
            return Quaternion.Inverse(parent * rest) * direction;
        }

        private static Transform Find(Transform root, string path) =>
            root != null && !string.IsNullOrWhiteSpace(path) ? root.Find(path) : null;

        private sealed class Model
        {
            internal Transform Yaw { get; }
            internal Transform Pitch { get; }
            internal Quaternion RestYaw { get; }
            internal Quaternion RestPitch { get; }
            internal Vector3 RestBore { get; }
            internal Transform[] Muzzles { get; }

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

            internal void ApplyYaw(float angle)
            {
                if (Yaw != null)
                    Yaw.localRotation = RestYaw * Quaternion.AngleAxis(angle, Vector3.up);
            }

            internal void ApplyPose(float yaw, float pitch)
            {
                ApplyYaw(yaw);
                if (Pitch != null)
                    Pitch.localRotation = RestPitch * Quaternion.AngleAxis(pitch, Vector3.right);
            }
        }
    }
}
