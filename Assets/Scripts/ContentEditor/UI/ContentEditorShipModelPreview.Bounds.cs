using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.ShipComponents;
using UnityEngine;
using ShipPosition = System.Numerics.Vector3;

public sealed partial class ContentEditorShipModelPreview
{
    private static readonly Vector3[] _boundsAxes = { Vector3.right, Vector3.up, Vector3.forward };
    private static readonly int[] _boxEdges =
    {
        0,
        1,
        0,
        2,
        0,
        4,
        1,
        3,
        1,
        5,
        2,
        3,
        2,
        6,
        3,
        7,
        4,
        5,
        4,
        6,
        5,
        7,
        6,
        7,
    };

    private ComponentBounds previewBounds;
    private bool componentBounds;
    private Action<ComponentBounds> applyBounds;
    private (
        ComponentBounds Original,
        ComponentBounds Value,
        int Handle,
        Vector2 Press,
        Matrix4x4 Frame
    )? boundsDrag;

    /// <summary>
    /// Checks whether the chosen object has a placement in the model preview.
    /// </summary>
    /// <param name="component">Whether to check the selected part instead of the hull.</param>
    /// <returns>Whether a box can be shown at the object's origin.</returns>
    internal bool CanShowBounds(bool component) => TryGetBoundsFrame(component, out _);

    /// <summary>
    /// Displays an authored box in the model or selected part's local coordinates.
    /// </summary>
    /// <param name="bounds">The authored box, or null to hide it.</param>
    /// <param name="component">Whether the box belongs to the selected part.</param>
    /// <param name="apply">The action that commits a complete gesture.</param>
    internal void ShowBounds(ComponentBounds bounds, bool component, Action<ComponentBounds> apply)
    {
        if (
            component != componentBounds
            || bounds?.Center != previewBounds?.Center
            || bounds?.Size != previewBounds?.Size
        )
            boundsDrag = null;
        previewBounds = bounds;
        componentBounds = component;
        applyBounds = apply;
        UpdateMarkers();
    }

    /// <summary>
    /// Measures the visible GLB geometry along the axes of the authored box.
    /// </summary>
    /// <param name="component">Whether to measure the selected part instead of the hull.</param>
    /// <returns>The fitted box, or null when the selection has no geometry to measure.</returns>
    internal ComponentBounds FitBounds(bool component)
    {
        if (!TryGetBoundsFrame(component, out Matrix4x4 frame))
            return null;
        MeshFilter[] meshes = hullMeshes;
        if (component)
        {
            Transform model = componentModels.TryGetValue(selectedHardpoint, out var asset)
                ? asset.Model.ModelRoot
                : ComponentAttachment();
            if (model == null || model == instance?.ModelRoot)
                return null;
            meshes = model.GetComponentsInChildren<MeshFilter>();
        }

        Bounds? measured = null;
        Matrix4x4 worldToBounds = frame.inverse;
        foreach (MeshFilter mesh in meshes.Where(mesh => mesh.sharedMesh != null))
        {
            Matrix4x4 transform = worldToBounds * mesh.transform.localToWorldMatrix;
            foreach (Vector3 corner in BoxCorners(mesh.sharedMesh.bounds))
            {
                Vector3 point = transform.MultiplyPoint3x4(corner);
                Bounds next = measured ?? new Bounds(point, Vector3.zero);
                next.Encapsulate(point);
                measured = next;
            }
        }
        return measured is { } box
            ? new ComponentBounds { Center = ShipVector(box.center), Size = ShipVector(box.size) }
            : null;
    }

    /// <summary>
    /// Builds a matrix from authored box coordinates to the preview rig.
    /// </summary>
    /// <param name="component">Whether to use the selected part's origin and orientation.</param>
    /// <param name="frame">The resulting transform when a model and placement are available.</param>
    /// <returns>Whether the box can be positioned in the preview.</returns>
    private bool TryGetBoundsFrame(bool component, out Matrix4x4 frame)
    {
        frame = default;
        if (modelMount == null)
            return false;
        ShipPosition origin = default;
        Quaternion rotation = modelMount.transform.rotation;
        if (component)
        {
            if (
                (uint)selectedHardpoint >= (uint)components.Count
                || ComponentPosition(selectedHardpoint) is not { } point
            )
                return false;
            origin = point;
            Transform attachment = ComponentAttachment();
            if (attachment != null)
                rotation = attachment.rotation;
        }
        // The hull dimensions already include the combat model scale. Part boxes use local model units.
        float units = component ? appliedModelScale ?? 1f : 1f;
        Vector3 scale = ContentModelInstance.ToModelPosition(ShipPosition.One * units);
        frame = Matrix4x4.TRS(GetComponentWorldPosition(origin), rotation, scale);
        return true;
    }

    /// <summary>
    /// Resolves the selected part's attachment on the existing hull model.
    /// </summary>
    /// <returns>The authored attachment node when resolved.</returns>
    private Transform ComponentAttachment() =>
        ContentModelInstance.FindNode(
            instance?.ModelRoot,
            components[selectedHardpoint].ModelNodePath
        );

    /// <summary>
    /// Draws the current box and its center and dimension grips in the preview.
    /// </summary>
    /// <returns>Whether bounds controls are visible.</returns>
    private bool ProjectBounds()
    {
        ComponentBounds bounds = boundsDrag?.Value ?? previewBounds;
        if (
            bounds == null
            || !IsFinite(bounds.Center)
            || !IsFinite(bounds.Size)
            || bounds.Size.X < 0f
            || bounds.Size.Y < 0f
            || bounds.Size.Z < 0f
            || PlacingOnHull
            || framingCombatMap
            || DrawingArc
            || !TryGetBoundsFrame(componentBounds, out Matrix4x4 frame)
        )
        {
            markers.ShowBounds(Array.Empty<Vector3>(), Array.Empty<Vector3>());
            return false;
        }

        Vector3 size = ModelVector(bounds.Size);
        Vector3 center = ModelVector(bounds.Center);
        Vector3[] corners = BoxCorners(new Bounds(center, size))
            .Select(point => camera.WorldToViewportPoint(frame.MultiplyPoint3x4(point)))
            .ToArray();
        Vector3[] edges = _boxEdges.Select(index => corners[index]).ToArray();
        Vector3[] handles = new Vector3[4];
        Vector3 projected = camera.WorldToViewportPoint(frame.MultiplyPoint3x4(center));
        handles[3] = projected;
        Vector2 viewportSize = ((RectTransform)transform).rect.size;
        for (int axis = 0; axis < _boundsAxes.Length; axis++)
        {
            Vector3 direction = frame.MultiplyVector(_boundsAxes[axis]);
            Vector3 face = camera.WorldToViewportPoint(
                frame.MultiplyPoint3x4(center) + direction * size[axis] / 2f
            );
            Vector3 directionOnScreen =
                camera.WorldToViewportPoint(frame.MultiplyPoint3x4(center) + direction) - projected;
            float pixels = Vector2.Scale(directionOnScreen, viewportSize).magnitude;
            if (pixels < 0.0001f)
                continue;
            float reach = Vector2.Scale(face - projected, viewportSize).magnitude;
            handles[axis] = face + directionOnScreen * (Mathf.Max(0f, 28f - reach) / pixels);
            handles[axis].z = face.z;
        }
        markers.ShowBounds(edges, handles);
        return true;
    }

    /// <summary>
    /// Captures the box and its axes for a center or dimension drag.
    /// </summary>
    /// <param name="cursor">The pointer position in the viewport.</param>
    /// <returns>Whether a bounds grip was selected.</returns>
    private bool TryGrabBoundsHandle(Vector2 cursor)
    {
        if (
            previewBounds == null
            || markers.PickBoundsHandle(cursor) is not int handle
            || !TryGetBoundsFrame(componentBounds, out Matrix4x4 frame)
        )
            return false;
        boundsDrag = (previewBounds, previewBounds, handle, cursor, frame);
        return true;
    }

    /// <summary>
    /// Updates the box preview while keeping the authored document unchanged during the gesture.
    /// </summary>
    /// <param name="cursor">The current pointer position.</param>
    private void DragBounds(Vector2 cursor)
    {
        var drag = boundsDrag.Value;
        var original = drag.Original;
        Vector3 center = drag.Frame.MultiplyPoint3x4(ModelVector(original.Center));
        Vector3 projected = camera.WorldToViewportPoint(center);
        Vector2 delta = cursor - drag.Press;
        var updated = new ComponentBounds { Center = original.Center, Size = original.Size };
        if (drag.Handle == 3)
        {
            Vector3 moved = camera.ViewportToWorldPoint(projected + (Vector3)delta);
            updated.Center += ShipVector(drag.Frame.inverse.MultiplyVector(moved - center));
        }
        else
        {
            Vector2 viewportSize = ((RectTransform)transform).rect.size;
            Vector2 axis = Vector2.Scale(
                camera.WorldToViewportPoint(
                    center + drag.Frame.MultiplyVector(_boundsAxes[drag.Handle])
                ) - projected,
                viewportSize
            );
            if (axis.sqrMagnitude <= Mathf.Epsilon)
                return;
            float change =
                Vector2.Dot(Vector2.Scale(delta, viewportSize), axis) / axis.sqrMagnitude;
            Vector3 size = ModelVector(original.Size);
            size[drag.Handle] = Mathf.Max(0f, size[drag.Handle] + 2f * change);
            updated.Size = ShipVector(size);
        }
        boundsDrag = (original, updated, drag.Handle, drag.Press, drag.Frame);
        UpdateMarkers();
    }

    /// <summary>
    /// Enumerates the eight corners of a local box.
    /// </summary>
    /// <param name="box">The box in the source coordinates.</param>
    /// <returns>The corners in XYZ bit order.</returns>
    private static IEnumerable<Vector3> BoxCorners(Bounds box)
    {
        Vector3 min = box.min;
        Vector3 max = box.max;
        for (int index = 0; index < 8; index++)
            yield return new Vector3(
                (index & 1) == 0 ? min.x : max.x,
                (index & 2) == 0 ? min.y : max.y,
                (index & 4) == 0 ? min.z : max.z
            );
    }

    /// <summary>
    /// Copies the authored axes into a Unity vector for matrix operations.
    /// </summary>
    /// <param name="point">The authored coordinate.</param>
    /// <returns>The same coordinate in a Unity vector.</returns>
    private static Vector3 ModelVector(ShipPosition point) => new(point.X, point.Y, point.Z);

    /// <summary>
    /// Copies a local Unity vector into the authored box data.
    /// </summary>
    /// <param name="point">The box coordinate in the local frame.</param>
    /// <returns>The same coordinate in the serialized vector type.</returns>
    private static ShipPosition ShipVector(Vector3 point) => new(point.x, point.y, point.z);

    /// <summary>
    /// Checks whether a coordinate can be projected as a visible viewport point.
    /// </summary>
    /// <param name="point">The box center or dimensions.</param>
    /// <returns>Whether all three coordinates are finite.</returns>
    private static bool IsFinite(ShipPosition point) =>
        float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z);
}
