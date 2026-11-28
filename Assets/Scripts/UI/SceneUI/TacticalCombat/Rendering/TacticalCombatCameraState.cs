using System;
using UnityEngine;

namespace Rebellion.Tactical.Rendering
{
    /// <summary>
    /// Identifies a command for the battle camera's primary view.
    /// </summary>
    public enum TacticalCombatCameraCommand
    {
        ZoomIn,
        ZoomOut,
        RotateLeft,
        RotateRight,
        TiltUp,
        TiltDown,
        Save,
        Restore,
        Focus,
    }

    /// <summary>
    /// Owns the primary battle camera's zoom, angular increments, saved view, and tracked focus.
    /// </summary>
    public sealed class TacticalCombatCameraState
    {
        private const float _overviewField = 0.2f;
        private const float _zoomScalePerNotch = 0.965f;
        private const float _zoomResponseSeconds = 0.055f;
        private const float _maxBufferedZoomNotches = 2.5f;
        private const float _maxZoomLogChangePerSecond = 1.2f;
        private readonly int _defaultYaw;
        private readonly float _distance;
        private Func<Vector3> _focus;
        private Snapshot? _saved;
        private Func<TacticalCombatCameraFocus?> _categoryFocus;
        private float _primaryField = _overviewField;
        private float _categoryField;
        private float? _zoomTarget;
        private double _zoomLevel = 5;
        private Vector3 _primaryOffset;
        private Vector3 _categoryOffset;
        private int? _trackedObjectIndex;
        private int? _categoryObjectIndex;
        private Quaternion _lastRotation = Quaternion.identity;
        public int? TrackedObjectIndex =>
            IsCategoryView ? _categoryObjectIndex : _trackedObjectIndex;
        public int? Category { get; private set; }
        public bool IsCategoryView => _categoryFocus != null;
        public float Field => IsCategoryView ? _categoryField : _primaryField;
        internal bool IsZooming => _zoomTarget.HasValue;
        public float NearPlane => IsCategoryView ? 0.1f : 1;
        public uint ZoomLevel => unchecked((uint)(int)_zoomLevel);
        public int AngularStep => Math.Clamp((int)_zoomLevel, 1, 5);
        public float Pitch { get; private set; } = 30;
        public float Yaw { get; private set; }

        /// <summary>
        /// Initializes the encounter's primary camera distance and faction-facing angle.
        /// </summary>
        /// <param name="distance">The camera's distance from the battle origin.</param>
        /// <param name="factionIndex">The player's authored faction index.</param>
        public TacticalCombatCameraState(float distance, int factionIndex)
        {
            _distance = distance;
            _defaultYaw = factionIndex == 0 ? -30 : 150;
            Yaw = _defaultYaw;
        }

        /// <summary>
        /// Applies a primary-camera command without changing encounter simulation time.
        /// </summary>
        /// <param name="command">The camera operation.</param>
        public void Apply(TacticalCombatCameraCommand command)
        {
            if (IsCategoryView)
            {
                if (
                    command
                    is TacticalCombatCameraCommand.ZoomIn
                        or TacticalCombatCameraCommand.ZoomOut
                )
                {
                    ZoomImmediately(command == TacticalCombatCameraCommand.ZoomIn);
                    return;
                }
                if (command == TacticalCombatCameraCommand.Focus)
                {
                    Restore();
                    return;
                }
                if (
                    command
                    is not TacticalCombatCameraCommand.Save
                        and not TacticalCombatCameraCommand.Restore
                )
                    return;
            }
            switch (command)
            {
                case TacticalCombatCameraCommand.ZoomIn:
                    ZoomImmediately(true);
                    break;
                case TacticalCombatCameraCommand.ZoomOut:
                    ZoomImmediately(false);
                    break;
                case TacticalCombatCameraCommand.RotateLeft:
                    Yaw -= AngularStep;
                    break;
                case TacticalCombatCameraCommand.RotateRight:
                    Yaw += AngularStep;
                    break;
                case TacticalCombatCameraCommand.TiltUp:
                    if (Pitch < 90)
                        Pitch += AngularStep;
                    break;
                case TacticalCombatCameraCommand.TiltDown:
                    if (Pitch > -90)
                        Pitch -= AngularStep;
                    break;
                case TacticalCombatCameraCommand.Save:
                    _saved = new Snapshot(this);
                    break;
                case TacticalCombatCameraCommand.Restore:
                    Restore();
                    break;
            }
        }

        /// <summary>
        /// Tracks the selected render object's live world position until another focus is requested.
        /// </summary>
        /// <param name="position">Resolves the object's current world position, or null to clear tracking.</param>
        /// <param name="objectIndex">The tracked unit's battle registration identifier, or null for a point.</param>
        public void Track(Func<Vector3> position, int? objectIndex = null)
        {
            if (IsCategoryView)
                Restore();
            CancelZoom();
            _primaryOffset = Vector3.zero;
            _focus = position;
            _trackedObjectIndex = position == null ? null : objectIndex;
        }

        /// <summary>
        /// Opens a live category view while retaining the primary view independently of its close-up field.
        /// </summary>
        /// <param name="category">The object category from zero through seven, or fighter category from eight through eleven.</param>
        /// <param name="focus">Resolves the current category's presentation objects, or null when it no longer has a primary.</param>
        public void OpenCategory(int category, Func<TacticalCombatCameraFocus?> focus)
        {
            if ((uint)category >= 12)
                throw new ArgumentOutOfRangeException(nameof(category));
            _categoryFocus = focus ?? throw new ArgumentNullException(nameof(focus));
            CancelZoom();
            Category = category;
            _categoryField = 0.02f;
            _categoryOffset = Vector3.zero;
            _categoryObjectIndex = null;
            _saved ??= new Snapshot(this);
        }

        /// <summary>
        /// Computes the camera transform, keeping tracking separate from its orbital position.
        /// </summary>
        /// <param name="origin">The battle scene's world origin.</param>
        /// <param name="position">Receives the camera's world position.</param>
        /// <param name="rotation">Receives the camera's world orientation.</param>
        public void GetPose(Vector3 origin, out Vector3 position, out Quaternion rotation)
        {
            if (IsCategoryView)
            {
                TacticalCombatCameraFocus? focus = _categoryFocus();
                if (focus.HasValue)
                {
                    GetCategoryPose(focus.Value, out position, out rotation);
                    position += _categoryOffset;
                    _lastRotation = rotation;
                    return;
                }
                CloseCategory();
            }
            if (Yaw > 180)
                Yaw -= 360;
            if (Yaw < -180)
                Yaw += 360;
            rotation = Quaternion.Euler(Pitch, Yaw, 0);
            position = origin - rotation * Vector3.forward * _distance;
            if (_focus != null)
                rotation = LookAt(position, _focus(), rotation);
            position += _primaryOffset;
            _lastRotation = rotation;
        }

        /// <summary>
        /// Positions the close-up in its primary object's frame and retains the previous camera up direction when aiming.
        /// </summary>
        /// <param name="focus">The current category presentation references.</param>
        /// <param name="position">Receives the world position.</param>
        /// <param name="rotation">Receives the world orientation.</param>
        private void GetCategoryPose(
            TacticalCombatCameraFocus focus,
            out Vector3 position,
            out Quaternion rotation
        )
        {
            _categoryObjectIndex = focus.ObjectIndex;
            float span = focus.Span;
            Vector3 offset = new(-span, span, span + span);
            if (focus.SecondaryPosition.HasValue)
            {
                Vector3 relative =
                    Quaternion.Inverse(focus.Rotation)
                    * (focus.SecondaryPosition.Value - focus.Position);
                double distance = Math.Sqrt(
                    (double)relative.y * relative.y + (double)relative.x * relative.x
                );
                if (0.001 < distance)
                {
                    offset.x = (float)((double)relative.x * span / distance);
                    offset.y = (float)((double)relative.y * span / distance);
                }
            }
            position = focus.Position + focus.Rotation * offset;
            rotation = focus.SecondaryPosition.HasValue
                ? LookAt(position, focus.SecondaryPosition.Value, _lastRotation)
                : focus.Rotation * Quaternion.LookRotation(Vector3.back, Vector3.up);
        }

        /// <summary>
        /// Reorients the camera while preserving its existing orientation for a coincident destination.
        /// </summary>
        /// <param name="position">The camera position.</param>
        /// <param name="destination">The addressed object's position.</param>
        /// <param name="previous">The camera's current orientation.</param>
        /// <returns>The updated orientation, or the existing orientation for a degenerate direction.</returns>
        private static Quaternion LookAt(Vector3 position, Vector3 destination, Quaternion previous)
        {
            Vector3 direction = Normalize(destination - position);
            if (Vector3.Dot(direction, direction) < 0.5f)
                return previous;
            Vector3 up = Normalize(previous * Vector3.up);
            if (Mathf.Abs(Vector3.Dot(up, direction)) > 0.999f)
                up = Vector3.right;
            Vector3 right = Normalize(Vector3.Cross(up, direction));
            if (Vector3.Dot(right, right) < 0.5f)
                return previous;
            return Quaternion.LookRotation(direction, Vector3.Cross(direction, right));
        }

        /// <summary>
        /// Normalizes a camera-frame vector using its explicit zero-length boundary.
        /// </summary>
        /// <param name="value">The vector to normalize.</param>
        /// <returns>The normalized vector, or zero below the camera frame's length boundary.</returns>
        private static Vector3 Normalize(Vector3 value)
        {
            float length = Mathf.Sqrt(Vector3.Dot(value, value));
            return length > 1e-12f ? value / length : Vector3.zero;
        }

        /// <summary>
        /// Accumulates bounded wheel input for smooth zoom.
        /// </summary>
        /// <param name="notches">Signed wheel input in notches.</param>
        internal void QueueZoom(float notches)
        {
            if (!float.IsFinite(notches) || notches == 0)
                return;

            float field = Field;
            float pending = _zoomTarget ?? field;
            if (notches > 0 ? pending > field : pending < field)
                pending = field;
            float range = Mathf.Pow(_zoomScalePerNotch, _maxBufferedZoomNotches);
            float target = ClampZoomField(
                Mathf.Clamp(
                    pending * Mathf.Pow(_zoomScalePerNotch, notches),
                    field * range,
                    field / range
                )
            );
            _zoomTarget = target == field ? null : target;
        }

        /// <summary>
        /// Moves the field toward the buffered zoom target.
        /// </summary>
        /// <param name="elapsedSeconds">Elapsed presentation time in seconds.</param>
        internal void AdvanceZoom(float elapsedSeconds)
        {
            if (_zoomTarget is not float target || elapsedSeconds <= 0)
                return;

            float previous = Field;
            float remaining = Mathf.Log(target / previous);
            float weight = 1 - Mathf.Exp(-elapsedSeconds / _zoomResponseSeconds);
            float maxChange = _maxZoomLogChangePerSecond * elapsedSeconds;
            float change = Mathf.Clamp(remaining * weight, -maxChange, maxChange);
            float field = previous * Mathf.Exp(change);
            if (Mathf.Abs(field - target) <= target * 0.0001f)
            {
                field = target;
                CancelZoom();
            }
            ApplyZoomField(field);
        }

        /// <summary>
        /// Applies held zoom input for the current frame.
        /// </summary>
        /// <param name="notches">Signed zoom change in notch units.</param>
        internal void ZoomHeld(float notches)
        {
            CancelZoom();
            ApplyZoomField(ClampZoomField(Field * Mathf.Pow(_zoomScalePerNotch, notches)));
        }

        /// <summary>
        /// Applies the field and updates the overview detail scale.
        /// </summary>
        /// <param name="field">New camera field.</param>
        private void ApplyZoomField(float field)
        {
            if (!IsCategoryView)
                _zoomLevel += Math.Log((double)field / Field, 1 / 0.9);
            SetField(field);
        }

        /// <summary>
        /// Clears buffered wheel zoom.
        /// </summary>
        internal void CancelZoom() => _zoomTarget = null;

        /// <summary>
        /// Applies one discrete zoom command.
        /// </summary>
        /// <param name="inward">Whether the command zooms inward.</param>
        private void ZoomImmediately(bool inward)
        {
            CancelZoom();
            SetField(ClampZoomField((float)(Field * (inward ? 0.9 : 1.1))));
            if (!IsCategoryView)
                _zoomLevel += inward ? -1 : 1;
        }

        /// <summary>
        /// Restricts the field to the current camera view's zoom limits.
        /// </summary>
        /// <param name="field">Proposed field.</param>
        /// <returns>The nearest allowed field.</returns>
        private float ClampZoomField(float field) =>
            Mathf.Clamp(field, 0.005f, IsCategoryView ? 0.2f : 1.5f);

        /// <summary>
        /// Stores the field for the active camera view.
        /// </summary>
        /// <param name="field">New camera field.</param>
        private void SetField(float field)
        {
            if (IsCategoryView)
                _categoryField = field;
            else
                _primaryField = field;
        }

        /// <summary>
        /// Offsets the active camera view in battle space.
        /// </summary>
        /// <param name="translation">World-space translation.</param>
        internal void Pan(Vector3 translation)
        {
            if (IsCategoryView)
                _categoryOffset += translation;
            else
                _primaryOffset += translation;
        }

        /// <summary>
        /// Changes the overview camera orientation at a zoom-dependent rate.
        /// </summary>
        /// <param name="steps">Signed yaw and pitch steps.</param>
        internal void Orbit(Vector2 steps)
        {
            if (IsCategoryView)
                return;
            float degreesPerStep = 2.5f * Mathf.Clamp(_primaryField / _overviewField, 0.2f, 1);
            Yaw += steps.x * degreesPerStep;
            if (steps.y != 0)
                Pitch = Mathf.Clamp(Pitch + steps.y * degreesPerStep, -90, 90);
        }

        /// <summary>
        /// Determines the far clip distance after camera translation.
        /// </summary>
        /// <param name="forward">Camera forward direction.</param>
        /// <returns>The depth needed to retain the battle after a backward pan.</returns>
        internal float GetFarPlane(Vector3 forward)
        {
            // A backward pan puts the original view farther down the camera axis.
            Vector3 offset = IsCategoryView ? _categoryOffset : _primaryOffset;
            return _distance * 2.5f + Mathf.Max(0, -Vector3.Dot(offset, forward));
        }

        /// <summary>
        /// Releases the transient category view without restoring a different primary snapshot.
        /// </summary>
        private void CloseCategory()
        {
            CancelZoom();
            _categoryFocus = null;
            _categoryObjectIndex = null;
            Category = null;
        }

        /// <summary>
        /// Restores a saved primary view, or resets its authored angles and field before the first save.
        /// </summary>
        private void Restore()
        {
            CloseCategory();
            if (!_saved.HasValue)
            {
                Pitch = 30;
                Yaw = _defaultYaw;
                _primaryField = _overviewField;
                _primaryOffset = Vector3.zero;
                return;
            }
            Snapshot saved = _saved.Value;
            Pitch = saved.Pitch;
            Yaw = saved.Yaw;
            _primaryField = saved.Field;
            _zoomLevel = saved.ZoomLevel;
            _primaryOffset = saved.Offset;
            _focus = saved.Focus;
            _trackedObjectIndex = saved.TrackedObjectIndex;
        }

        private readonly struct Snapshot
        {
            public float Pitch { get; }
            public float Yaw { get; }
            public float Field { get; }
            public double ZoomLevel { get; }
            public Vector3 Offset { get; }
            public Func<Vector3> Focus { get; }
            public int? TrackedObjectIndex { get; }

            /// <summary>
            /// Captures the primary view while retaining its tracked object's live position provider.
            /// </summary>
            /// <param name="camera">The view being saved.</param>
            public Snapshot(TacticalCombatCameraState camera)
            {
                Pitch = camera.Pitch;
                Yaw = camera.Yaw;
                Field = camera._primaryField;
                ZoomLevel = camera._zoomLevel;
                Offset = camera._primaryOffset;
                Focus = camera._focus;
                TrackedObjectIndex = camera._trackedObjectIndex;
            }
        }
    }
}
