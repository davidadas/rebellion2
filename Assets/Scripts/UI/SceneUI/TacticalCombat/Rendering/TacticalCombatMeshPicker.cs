using System;
using System.Collections.Generic;
using Rebellion.Game.Combat;
using UnityEngine;

namespace Rebellion.Tactical.Rendering
{
    /// <summary>
    /// Resolves battle-unit selection against registered, visible model faces.
    /// </summary>
    internal sealed class TacticalCombatMeshPicker
    {
        private readonly Dictionary<Mesh, Geometry> _geometry = new();
        private readonly List<Entry> _entries = new();

        /// <summary>
        /// Captures shared mesh geometry once while a unit's presentation is prepared.
        /// </summary>
        /// <param name="root">The unit's owned model hierarchy.</param>
        /// <param name="unit">The associated encounter unit.</param>
        public void Register(GameObject root, CombatUnit unit)
        {
            Dictionary<Renderer, NativeDetail> details = new();
            foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(true))
            {
                var detail = new NativeDetail(group, group.GetLODs());
                foreach (LOD level in detail.Levels)
                foreach (Renderer renderer in level.renderers)
                    if (renderer != null)
                        details[renderer] = detail;
            }
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                if (mesh == null || renderer == null)
                    continue;
                if (!_geometry.TryGetValue(mesh, out Geometry geometry))
                {
                    geometry = new Geometry(mesh.vertices, mesh.triangles);
                    _geometry.Add(mesh, geometry);
                }
                _entries.Add(
                    new Entry(unit, renderer, geometry, details.GetValueOrDefault(renderer))
                );
            }
        }

        /// <summary>
        /// Finds the nearest visible participant intersected by a viewport ray.
        /// </summary>
        /// <param name="ray">The battle camera's world-space ray.</param>
        /// <param name="distance">The maximum distance, replaced with the closest hit distance.</param>
        /// <param name="camera">The camera whose native detail levels are tested.</param>
        /// <returns>The intersected unit, or null.</returns>
        public CombatUnit Pick(Ray ray, ref float distance, Camera camera = null)
        {
            CombatUnit selected = null;
            foreach (Entry entry in _entries)
            {
                MeshRenderer renderer = entry.Renderer;
                if (
                    !renderer.enabled
                    || renderer.forceRenderingOff
                    || !renderer.gameObject.activeInHierarchy
                    || !renderer.bounds.IntersectRay(ray, out float boundDistance)
                    || boundDistance > distance
                    || entry.Detail?.Includes(renderer, camera) == false
                )
                    continue;
                Vector3 origin = renderer.transform.InverseTransformPoint(ray.origin);
                Vector3 direction = renderer.transform.InverseTransformVector(ray.direction);
                Vector3[] vertices = entry.Geometry.Vertices;
                int[] triangles = entry.Geometry.Triangles;
                for (int face = 0; face < triangles.Length; face += 3)
                    if (
                        TryIntersect(
                            origin,
                            direction,
                            vertices[triangles[face]],
                            vertices[triangles[face + 1]],
                            vertices[triangles[face + 2]],
                            out float hit
                        )
                        && hit < distance
                    )
                    {
                        distance = hit;
                        selected = entry.Unit;
                    }
            }
            return selected;
        }

        /// <summary>
        /// Intersects a ray with one triangle while retaining the world ray's distance parameter.
        /// </summary>
        /// <param name="origin">The ray origin in the mesh's coordinate system.</param>
        /// <param name="direction">The unnormalized transformed ray direction.</param>
        /// <param name="first">The first triangle vertex.</param>
        /// <param name="second">The second triangle vertex.</param>
        /// <param name="third">The third triangle vertex.</param>
        /// <param name="distance">Receives the nonnegative ray distance.</param>
        /// <returns>Whether the ray intersects the triangle.</returns>
        internal static bool TryIntersect(
            Vector3 origin,
            Vector3 direction,
            Vector3 first,
            Vector3 second,
            Vector3 third,
            out float distance
        )
        {
            distance = 0;
            Vector3 edge = second - first;
            Vector3 other = third - first;
            Vector3 cross = Vector3.Cross(direction, other);
            float determinant = Vector3.Dot(edge, cross);
            if (determinant == 0)
                return false;
            Vector3 delta = origin - first;
            float u = Vector3.Dot(delta, cross) / determinant;
            if (u < 0 || u > 1)
                return false;
            Vector3 normal = Vector3.Cross(delta, edge);
            float v = Vector3.Dot(direction, normal) / determinant;
            if (v < 0 || u + v > 1)
                return false;
            distance = Vector3.Dot(other, normal) / determinant;
            return distance >= 0;
        }

        /// <summary>
        /// Resolves screen-relative detail for the camera used to pick a model.
        /// </summary>
        private sealed class NativeDetail
        {
            private readonly LODGroup group;
            public LOD[] Levels { get; }

            /// <summary>
            /// Captures the renderer membership of each native detail level.
            /// </summary>
            /// <param name="group">The model's native detail group.</param>
            /// <param name="levels">The levels and their screen-size thresholds.</param>
            public NativeDetail(LODGroup group, LOD[] levels)
            {
                this.group = group;
                Levels = levels;
            }

            /// <summary>
            /// Checks whether the mesh is part of the selected native detail level.
            /// </summary>
            /// <param name="renderer">The candidate mesh renderer.</param>
            /// <param name="camera">The camera testing the mesh.</param>
            /// <returns>Whether the renderer belongs to the camera's detail level.</returns>
            public bool Includes(Renderer renderer, Camera camera)
            {
                if (!group.enabled || camera == null)
                    return true;
                Transform transform = group.transform;
                Vector3 scale = transform.lossyScale;
                float largestScale = Mathf.Max(
                    Mathf.Abs(scale.x),
                    Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z))
                );
                float worldSize = group.size * largestScale;
                float halfHeight = camera.orthographic
                    ? camera.orthographicSize
                    : Vector3.Distance(
                        camera.transform.position,
                        transform.TransformPoint(group.localReferencePoint)
                    ) * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
                float relativeHeight = worldSize * QualitySettings.lodBias / (2f * halfHeight);
                int first = Mathf.Min(QualitySettings.maximumLODLevel, Levels.Length - 1);
                for (int index = first; index < Levels.Length; index++)
                    if (relativeHeight >= Levels[index].screenRelativeTransitionHeight)
                        return Array.IndexOf(Levels[index].renderers, renderer) >= 0;
                return false;
            }
        }

        /// <summary>
        /// Holds shared immutable mesh coordinates without retaining extra Unity resources.
        /// </summary>
        private sealed class Geometry
        {
            public Vector3[] Vertices { get; }
            public int[] Triangles { get; }

            /// <summary>
            /// Captures one mesh's face data for repeated pointer queries.
            /// </summary>
            /// <param name="vertices">The mesh-local positions.</param>
            /// <param name="triangles">The indexed faces.</param>
            public Geometry(Vector3[] vertices, int[] triangles)
            {
                Vertices = vertices;
                Triangles = triangles;
            }
        }

        /// <summary>
        /// Associates one visible mesh instance with its encounter participant.
        /// </summary>
        private readonly struct Entry
        {
            public CombatUnit Unit { get; }
            public MeshRenderer Renderer { get; }
            public Geometry Geometry { get; }
            public NativeDetail Detail { get; }

            /// <summary>
            /// Captures a renderer and its shared mesh data.
            /// </summary>
            /// <param name="unit">The selected encounter participant.</param>
            /// <param name="renderer">The visible mesh instance.</param>
            /// <param name="geometry">The shared face data.</param>
            /// <param name="detail">The renderer's native detail group, if present.</param>
            public Entry(
                CombatUnit unit,
                MeshRenderer renderer,
                Geometry geometry,
                NativeDetail detail
            )
            {
                Unit = unit;
                Renderer = renderer;
                Geometry = geometry;
                Detail = detail;
            }
        }
    }
}
