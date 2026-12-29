using System;
using Rebellion.Game.Combat;
using Rebellion.UI;
using UnityEngine;
using Vector3N = System.Numerics.Vector3;

namespace Rebellion.Tactical.Rendering
{
    public sealed partial class TacticalCombatRenderer
        : MonoBehaviour,
            ITacticalCombatArrivalPresentation
    {
        private static readonly Vector2 ViewportCenter = new(0.5f, 0.5f);
        private Vector2 _zoomFromCenter;
        private float _zoomDepth;

        /// <summary>
        /// Applies one semantic camera operation independently of simulation pause.
        /// </summary>
        /// <param name="command">The requested primary-camera operation.</param>
        public void ApplyCameraCommand(TacticalCombatCameraCommand command)
        {
            _cameraState.Apply(command);
            UpdateCamera();
        }

        /// <summary>
        /// Queues a zoom around a viewport point.
        /// </summary>
        /// <param name="point">Cursor location in normalized viewport coordinates.</param>
        /// <param name="notches">Signed wheel input in notches.</param>
        internal void QueueZoom(Vector2 point, float notches)
        {
            _zoomFromCenter = point - ViewportCenter;
            if (_zoomFromCenter != Vector2.zero)
                _zoomDepth = GetZoomDepth(point);
            _cameraState.QueueZoom(notches);
        }

        /// <summary>
        /// Queues wheel zoom using the default navigation depth.
        /// </summary>
        /// <param name="notches">Signed wheel input in notches.</param>
        internal void QueueZoom(float notches) => QueueZoom(ViewportCenter, notches);

        /// <summary>
        /// Applies held zoom and updates the rendered camera.
        /// </summary>
        /// <param name="notches">Signed zoom change in notch units.</param>
        internal void ZoomHeld(float notches)
        {
            _cameraState.ZoomHeld(notches);
            UpdateCamera();
        }

        /// <summary>
        /// Smooths wheel zoom and preserves the point under the cursor.
        /// </summary>
        /// <param name="elapsedSeconds">Elapsed presentation time in seconds.</param>
        internal void AdvanceZoom(float elapsedSeconds)
        {
            if (!_cameraState.IsZooming || elapsedSeconds <= 0)
                return;

            UpdateCamera();
            Vector3 before = GetViewportTranslation(_zoomFromCenter, _zoomDepth);
            _cameraState.AdvanceZoom(elapsedSeconds);
            UpdateFieldOfView();
            _cameraState.Pan(before - GetViewportTranslation(_zoomFromCenter, _zoomDepth));
        }

        /// <summary>
        /// Clears pending renderer zoom input.
        /// </summary>
        internal void CancelZoom() => _cameraState.CancelZoom();

        /// <summary>
        /// Finds the depth under the cursor to anchor wheel zoom.
        /// </summary>
        /// <param name="point">Cursor location in normalized viewport coordinates.</param>
        /// <returns>The picked contact or navigation depth.</returns>
        private float GetZoomDepth(Vector2 point)
        {
            Ray ray = _battleCamera.ViewportPointToRay(point);
            float hitDistance = _battleCamera.farClipPlane;
            CombatUnit unit = _picker.Pick(ray, ref hitDistance, _battleCamera);
            if (_navigation.TryPick(ray, hitDistance, out Vector3N waypoint))
                return Project(waypoint).z;
            return unit != null
                ? _battleCamera.WorldToViewportPoint(ray.GetPoint(hitDistance)).z
                : GetNavigationDepth();
        }

        /// <summary>
        /// Moves the camera parallel to its viewport plane.
        /// </summary>
        /// <param name="delta">Normalized viewport displacement.</param>
        internal void PanViewport(Vector2 delta)
        {
            float depth = GetNavigationDepth();
            _cameraState.Pan(GetViewportTranslation(delta, depth));
            UpdateCamera();
        }

        /// <summary>
        /// Translates the camera along the battle plane.
        /// </summary>
        /// <param name="delta">Signed right and forward movement in viewport units.</param>
        internal void PanAcrossBattle(Vector2 delta)
        {
            Transform camera = _battleCamera.transform;
            Vector3 up = _modelRoot.up;
            Vector3 right = Vector3.ProjectOnPlane(camera.right, up).normalized;
            if (right == Vector3.zero)
                right = Vector3.Cross(up, camera.forward).normalized;
            Vector3 forward = Vector3.Cross(right, up);
            Vector2 movement = GetViewportDistance(delta, GetNavigationDepth());
            _cameraState.Pan(right * movement.x + forward * movement.y);
            UpdateCamera();
        }

        /// <summary>
        /// Rotates the camera by the requested yaw and pitch steps.
        /// </summary>
        /// <param name="steps">Signed yaw and pitch steps.</param>
        internal void Orbit(Vector2 steps)
        {
            _cameraState.Orbit(steps);
            UpdateCamera();
        }

        /// <summary>
        /// Converts a viewport displacement into a world-space translation.
        /// </summary>
        /// <param name="delta">Normalized viewport displacement.</param>
        /// <param name="depth">Camera-space depth.</param>
        /// <returns>The world-space displacement.</returns>
        private Vector3 GetViewportTranslation(Vector2 delta, float depth) =>
            _battleCamera.transform.TransformDirection(GetViewportDistance(delta, depth));

        /// <summary>
        /// Measures how much camera-space motion a viewport displacement represents.
        /// </summary>
        /// <param name="delta">Normalized viewport displacement.</param>
        /// <param name="depth">Camera-space depth.</param>
        /// <returns>The horizontal and vertical displacement at that depth.</returns>
        private Vector2 GetViewportDistance(Vector2 delta, float depth)
        {
            // Keep the calculation relative to the camera to preserve precision far from the scene origin.
            Matrix4x4 projection = _battleCamera.projectionMatrix;
            return new Vector2(
                2 * delta.x * depth / projection.m00,
                2 * delta.y * depth / projection.m11
            );
        }

        /// <summary>
        /// Finds a reference depth for camera movement.
        /// </summary>
        /// <returns>The tracked unit's depth or the current view's reference depth.</returns>
        private float GetNavigationDepth()
        {
            if (
                _cameraState.TrackedObjectIndex is int unitIndex
                && _visualsByIndex.TryGetValue(unitIndex, out Visual visual)
            )
            {
                float depth = _battleCamera.WorldToViewportPoint(GetCameraPosition(visual)).z;
                if (depth > _battleCamera.nearClipPlane)
                    return depth;
            }

            return _cameraState.IsCategoryView ? _battleCamera.nearClipPlane : _distance;
        }

        /// <summary>
        /// Opens an occupied object or fighter category without changing its command selection.
        /// </summary>
        /// <param name="category">The object category from zero through seven, or fighter category from eight through eleven.</param>
        /// <returns>Whether the category has a registered owner.</returns>
        public bool ShowCategory(int category)
        {
            if ((uint)category >= 12)
                throw new ArgumentOutOfRangeException(nameof(category));
            if (GetCameraGroup(category) == null)
                return false;
            _cameraState.OpenCategory(category, () => ResolveCameraFocus(category));
            UpdateCamera();
            return true;
        }

        /// <summary>
        /// Resolves the current owner of one camera category independently of its prior slot contents.
        /// </summary>
        /// <param name="category">The camera category from zero through eleven.</param>
        /// <returns>The current category owner, or null for an empty slot.</returns>
        private TacticalCombatGroup GetCameraGroup(int category) =>
            category < 8
                ? _session.GetObjectGroup(_session.PlayerSide, category)
                : _session.GetFighterGroup(_session.PlayerSide, category - 8);

        /// <summary>
        /// Resolves the live category participant independently of the last camera refresh.
        /// </summary>
        /// <param name="category">The current object or fighter category.</param>
        /// <param name="group">The category's current owner, or null for an empty slot.</param>
        /// <returns>The inspected object or applied group leader.</returns>
        private CombatUnit GetCameraPrimary(int category, TacticalCombatGroup group) =>
            group == null ? null
            : category < 8 && _session.Selection.Kind == TacticalCombatSelectionKind.ObjectGroup
                ? _session.Selection.PrimaryUnit ?? group.PrimaryMember
            : group.PrimaryMember;

        /// <summary>
        /// Identifies only a category close-up's primary participant for effect attachment decisions.
        /// </summary>
        /// <returns>The current registered primary identifier, or null for the ordinary camera.</returns>
        private int? GetCloseUpPrimary()
        {
            if (!_cameraState.IsCategoryView || !_cameraState.Category.HasValue)
                return null;
            int category = _cameraState.Category.Value;
            CombatUnit primary = GetCameraPrimary(category, GetCameraGroup(category));
            return primary != null && _visualsByIndex.ContainsKey(primary.Index)
                ? primary.Index
                : null;
        }

        /// <summary>
        /// Resolves applied members, route points, and targets against the screen's cached presentations.
        /// </summary>
        /// <param name="category">The live category slot.</param>
        /// <returns>The current close-up references, or null when no primary render object resolves.</returns>
        private TacticalCombatCameraFocus? ResolveCameraFocus(int category)
        {
            TacticalCombatGroup group = GetCameraGroup(category);
            if (group == null)
                return null;
            CombatUnit primary = GetCameraPrimary(category, group);
            if (primary == null || !_visualsByIndex.TryGetValue(primary.Index, out Visual visual))
                return null;
            Vector3? secondaryPosition = null;
            CombatUnit secondary = null;
            if (group.PrimaryWaypoint is Vector3N waypoint)
            {
                if (_navigation.TryGetWorldPosition(waypoint, out Vector3 markerPosition))
                    secondaryPosition = markerPosition;
            }
            else if (group.Targets.Count > 0)
                secondary = group.Targets[0];
            if (
                category >= 8
                && !group.PrimaryWaypoint.HasValue
                && secondary == null
                && group.Order == TacticalCombatOrder.Recover
                && group.Members.Count > 0
            )
                secondary = _session.GetUnit(group.Members[0].CarrierID);
            if (
                secondary != null
                && !ReferenceEquals(primary, secondary)
                && _visualsByIndex.TryGetValue(secondary.Index, out Visual secondaryVisual)
            )
            {
                ApplyTransform(secondaryVisual);
                secondaryPosition = GetCameraPosition(secondaryVisual);
            }
            ApplyTransform(visual);
            visual.Root.SetActive(true);
            visual.SelectionBox?.SetState(1, false);
            Vector3 span = visual.SelectionBox?.Bounds.size ?? Vector3.zero;
            return new TacticalCombatCameraFocus(
                primary.Index,
                GetCameraPosition(visual),
                primary.IsBattleStation ? _modelRoot.rotation : visual.Root.transform.rotation,
                span.x > span.y ? span.x : span.y,
                secondaryPosition
            );
        }

        /// <summary>
        /// Tracks the selected participant's live render position without translating the camera orbit.
        /// </summary>
        /// <param name="unit">The selected participant, or null to clear tracking.</param>
        public void Focus(CombatUnit unit)
        {
            if (unit == null || !_visualsByIndex.TryGetValue(unit.Index, out Visual visual))
                _cameraState.Track(null);
            else
            {
                _cameraState.Track(
                    () =>
                    {
                        ApplyTransform(visual);
                        return GetCameraPosition(visual);
                    },
                    unit.Index
                );
            }
            UpdateCamera();
        }

        /// <summary>
        /// Resolves the logical object frame independently of any offset background billboard.
        /// </summary>
        /// <param name="visual">The registered object's presentation.</param>
        /// <returns>The logical render frame's world position.</returns>
        private Vector3 GetCameraPosition(Visual visual) =>
            visual.Unit.IsBattleStation ? _modelRoot.position : visual.Root.transform.position;

        /// <summary>
        /// Aims the primary camera at an addressed navigation marker without moving its orbit.
        /// </summary>
        /// <param name="point">The marker's fixed encounter-local position.</param>
        public void Focus(Vector3N point)
        {
            _cameraState.Track(() => _modelRoot.TransformPoint(ToUnity(point)));
            UpdateCamera();
        }

        /// <summary>
        /// Projects an encounter-local point into normalized viewport coordinates.
        /// </summary>
        /// <param name="position">The encounter-local position.</param>
        /// <returns>The normalized projection and signed camera depth.</returns>
        public Vector3 Project(Vector3N position) =>
            _battleCamera.WorldToViewportPoint(_modelRoot.TransformPoint(ToUnity(position)));

        /// <summary>
        /// Updates the isolated camera's orbit transform.
        /// </summary>
        private void UpdateCamera()
        {
            _cameraState.GetPose(
                _modelRoot.position,
                out Vector3 position,
                out Quaternion rotation
            );
            _battleCamera.transform.SetPositionAndRotation(position, rotation);
            _battleCamera.nearClipPlane = _cameraState.NearPlane;
            _battleCamera.farClipPlane = _cameraState.GetFarPlane(rotation * Vector3.forward);
            UpdateFieldOfView();
        }
    }
}
