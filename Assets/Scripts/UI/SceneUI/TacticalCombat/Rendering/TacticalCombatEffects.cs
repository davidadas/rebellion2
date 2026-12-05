using System;
using System.Collections.Generic;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using UnityEngine;
using ShadowCastingMode = global::UnityEngine.Rendering.ShadowCastingMode;

namespace Rebellion.Tactical.Rendering
{
    /// <summary>
    /// Owns pooled weapon effects and their independent presentation lifetimes.
    /// </summary>
    internal sealed class TacticalCombatEffects : IDisposable
    {
        private readonly Transform _parent;
        private readonly Func<CombatUnit, Vector3> _getPosition;
        private readonly Func<TacticalCombatShot, Vector3> _getShotOrigin;
        private readonly Mesh[] _meshes;
        private readonly Mesh _boltMesh;
        private readonly Material[] _materials;
        private readonly Dictionary<Color, Material> _authoredMaterials = new();
        private readonly List<Beam> _active = new();
        private readonly List<(
            TacticalCombatShot Shot,
            WeaponData Weapon,
            int Faction,
            bool Split,
            int Remaining,
            float Delay
        )> _bursts = new();
        private readonly Stack<Beam> _available = new();

        /// <summary>
        /// Creates the shared wireframe geometry and faction-colored beam materials.
        /// </summary>
        /// <param name="parent">The encounter's isolated rendering hierarchy.</param>
        /// <param name="shader">The unlit tactical effect shader.</param>
        /// <param name="battleDepth">The deployment span used by the station emitter geometry.</param>
        /// <param name="getPosition">Resolves a participant's current encounter-local rendering position.</param>
        /// <param name="getShotOrigin">Resolves the muzzle position for a discharge.</param>
        public TacticalCombatEffects(
            Transform parent,
            Shader shader,
            float battleDepth,
            Func<CombatUnit, Vector3> getPosition,
            Func<TacticalCombatShot, Vector3> getShotOrigin
        )
        {
            _parent = parent;
            _getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
            _getShotOrigin =
                getShotOrigin ?? throw new ArgumentNullException(nameof(getShotOrigin));
            _meshes = new[]
            {
                CreateMesh(new[] { 0, 1, 2, 2, 1, 0 }),
                CreateMesh(new[] { 0, 3, 2, 2, 3, 0, 4, 1, 5, 5, 1, 4 }),
                CreateMesh(new[] { 6, 7, 8, 8, 7, 6, 9, 10, 11, 11, 10, 9 }),
                CreateSuperlaserLine(),
                CreateSuperlaserEmitter(battleDepth),
            };
            _boltMesh = CreateBoltMesh();
            Color[] colors = { Color.red, Color.green, Color.blue, Color.white };
            _materials = new Material[colors.Length];
            for (int index = 0; index < colors.Length; index++)
                _materials[index] = new Material(shader)
                {
                    mainTexture = Texture2D.whiteTexture,
                    color = colors[index],
                };
        }

        /// <summary>
        /// Displays one applied weapon discharge without altering the simulation's impact schedule.
        /// </summary>
        /// <param name="shot">The applied discharge.</param>
        /// <param name="factionIndex">The firing faction's authored color index.</param>
        /// <param name="split">Whether to use the split beam variant for a heavy turbolaser shot.</param>
        public void ShowShot(TacticalCombatShot shot, int factionIndex, bool split)
        {
            WeaponData weapon = shot.MountedWeapon;
            ShowProjectile(shot, weapon?.Projectile, factionIndex, split);
            if (
                !shot.IsTimedFire
                && weapon is { ShotsPerVolley: > 1, FireIntervalSeconds: > 0 }
                && float.IsFinite(weapon.FireIntervalSeconds)
            )
                _bursts.Add(
                    (
                        shot,
                        weapon,
                        factionIndex,
                        split,
                        weapon.ShotsPerVolley - 1,
                        weapon.FireIntervalSeconds
                    )
                );
        }

        /// <summary>
        /// Renders one projectile from its gun with authored settings and legacy effect defaults.
        /// </summary>
        /// <param name="shot">The applied discharge.</param>
        /// <param name="projectile">The weapon's authored projectile settings, when available.</param>
        /// <param name="factionIndex">The firing faction's color index.</param>
        /// <param name="split">Whether to use the split turbolaser beam geometry.</param>
        private void ShowProjectile(
            TacticalCombatShot shot,
            ProjectileData projectile,
            int factionIndex,
            bool split
        )
        {
            int variant = 0;
            float length;
            switch (shot.Weapon)
            {
                case HardpointWeaponType.IonCannon:
                    length = shot.Strength >= 32 ? 1 : 0.4f;
                    variant = shot.Strength >= 32 ? 2 : 0;
                    break;
                case HardpointWeaponType.MissileLauncher:
                case HardpointWeaponType.TorpedoLauncher:
                    length = 0.2f;
                    variant = shot.Strength >= 12.8f ? 2 : 0;
                    break;
                case HardpointWeaponType.Turbolaser:
                    if (shot.Strength >= 34.666668f)
                    {
                        length = split ? 0.75f : 1;
                        variant = split ? 1 : 2;
                    }
                    else
                        length = 0.65f;
                    break;
                default:
                    length = 0.5f;
                    variant = shot.Strength >= 28.8f ? 1 : 0;
                    break;
            }
            int color = shot.Weapon switch
            {
                HardpointWeaponType.IonCannon => 2,
                HardpointWeaponType.TorpedoLauncher or HardpointWeaponType.MissileLauncher => 3,
                _ => factionIndex == 1 ? 1 : 0,
            };
            Material material = _materials[color];
            if (
                projectile?.ColorHex is string colorHex
                && ColorUtility.TryParseHtmlString(colorHex, out Color authoredColor)
            )
            {
                if (!_authoredMaterials.TryGetValue(authoredColor, out Material authored))
                {
                    authored = new Material(material) { color = authoredColor };
                    _authoredMaterials.Add(authoredColor, authored);
                }
                material = authored;
            }
            bool hasWidth = projectile is { Width: > 0 and < float.PositiveInfinity };
            Beam beam = Acquire();
            beam.Configure(
                _getShotOrigin(shot),
                shot.Target,
                hasWidth ? _boltMesh : _meshes[variant],
                material,
                length,
                shot.Weapon
                    is HardpointWeaponType.TorpedoLauncher
                        or HardpointWeaponType.MissileLauncher
                    ? 2
                    : 1,
                false,
                null,
                projectile,
                hasWidth ? projectile.Width : 1
            );
        }

        /// <summary>
        /// Displays the station's growing superlaser from its rendered emitter position.
        /// </summary>
        /// <param name="origin">The emitter in encounter-local coordinates.</param>
        /// <param name="target">The selected enemy capital ship.</param>
        public void ShowSuperlaser(Vector3 origin, CombatUnit target)
        {
            Beam beam = Acquire();
            beam.Configure(origin, target, _meshes[3], _materials[1], 1, 1, true, _meshes[4]);
        }

        /// <summary>
        /// Advances effects using their presentation clock and recycles completed objects.
        /// </summary>
        /// <param name="seconds">The unscaled frame interval.</param>
        public void Advance(float seconds)
        {
            for (int index = _active.Count - 1; index >= 0; index--)
            {
                Beam beam = _active[index];
                if (beam.Advance(seconds))
                    continue;
                beam.Root.SetActive(false);
                _active.RemoveAt(index);
                _available.Push(beam);
            }
            for (int index = _bursts.Count - 1; index >= 0; index--)
            {
                var burst = _bursts[index];
                burst.Delay -= seconds;
                float interval = burst.Weapon.FireIntervalSeconds;
                while (burst.Remaining > 0 && burst.Delay <= 0)
                {
                    ShowProjectile(burst.Shot, burst.Weapon.Projectile, burst.Faction, burst.Split);
                    burst.Remaining--;
                    burst.Delay += interval;
                }
                if (burst.Remaining == 0)
                    _bursts.RemoveAt(index);
                else
                    _bursts[index] = burst;
            }
        }

        /// <summary>
        /// Reuses an inactive effect or creates one additional renderer-owned object.
        /// </summary>
        /// <returns>The newly active beam.</returns>
        private Beam Acquire()
        {
            Beam beam = _available.Count > 0 ? _available.Pop() : new Beam(_parent, _getPosition);
            beam.Root.SetActive(true);
            _active.Add(beam);
            return beam;
        }

        /// <summary>
        /// Creates the selected wireframe face stream from the shared beam vertices.
        /// </summary>
        /// <param name="faces">The triangle vertex indices in drawing order.</param>
        /// <returns>The shared beam mesh.</returns>
        private static Mesh CreateMesh(int[] faces)
        {
            Vector3[] vertices =
            {
                new(0, -0.001f, 0),
                new(0, 0, 1),
                new(0, 0.001f, 0),
                new(0, 0, 0.333f),
                new(0, -0.001f, 0.666f),
                new(0, 0.001f, 0.666f),
                new(0.1f, -0.001f, 0),
                new(0.1f, 0, 1),
                new(0.1f, 0.001f, 1),
                new(-0.1f, -0.001f, 0),
                new(-0.1f, 0, 1),
                new(-0.1f, 0.001f, 1),
            };
            int[] lines = new int[faces.Length * 2];
            for (int index = 0; index < faces.Length; index += 3)
            {
                int destination = index * 2;
                lines[destination] = faces[index];
                lines[destination + 1] = faces[index + 1];
                lines[destination + 2] = faces[index + 1];
                lines[destination + 3] = faces[index + 2];
                lines[destination + 4] = faces[index + 2];
                lines[destination + 5] = faces[index];
            }
            Mesh mesh = new Mesh
            {
                name = "Tactical beam",
                vertices = vertices,
                uv = new Vector2[vertices.Length],
            };
            mesh.SetIndices(lines, MeshTopology.Lines, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Creates a tapered bolt with a unit diameter and length.
        /// </summary>
        /// <returns>The unit-sized projectile mesh.</returns>
        private static Mesh CreateBoltMesh()
        {
            Vector3[] vertices =
            {
                Vector3.zero,
                new(0.5f, 0, 0.12f),
                new(0, 0.5f, 0.12f),
                new(-0.5f, 0, 0.12f),
                new(0, -0.5f, 0.12f),
                new(0.5f, 0, 0.88f),
                new(0, 0.5f, 0.88f),
                new(-0.5f, 0, 0.88f),
                new(0, -0.5f, 0.88f),
                Vector3.forward,
            };
            int[] triangles = new int[4 * 12];
            for (int side = 0; side < 4; side++)
            {
                int near = side + 1;
                int next = (side + 1) % 4 + 1;
                int far = near + 4;
                int farNext = next + 4;
                int index = side * 12;
                triangles[index] = 0;
                triangles[index + 1] = near;
                triangles[index + 2] = next;
                triangles[index + 3] = near;
                triangles[index + 4] = far;
                triangles[index + 5] = next;
                triangles[index + 6] = next;
                triangles[index + 7] = far;
                triangles[index + 8] = farNext;
                triangles[index + 9] = far;
                triangles[index + 10] = 9;
                triangles[index + 11] = farNext;
            }
            return new Mesh
            {
                name = "Tactical bolt",
                vertices = vertices,
                uv = new Vector2[vertices.Length],
                triangles = triangles,
            };
        }

        /// <summary>
        /// Creates the superlaser's narrow rectangular wireframe.
        /// </summary>
        /// <returns>The shared growing beam geometry.</returns>
        private static Mesh CreateSuperlaserLine()
        {
            Vector3[] vertices =
            {
                new(-0.005f, -0.005f, 0),
                new(-0.005f, -0.005f, 1),
                new(-0.005f, 0.005f, 1),
                new(-0.005f, 0.005f, 0),
                new(0.005f, -0.005f, 0),
                new(0.005f, -0.005f, 1),
                new(0.005f, 0.005f, 1),
                new(0.005f, 0.005f, 0),
            };
            return CreatePolygonMesh(
                vertices,
                new[]
                {
                    4,
                    0,
                    3,
                    2,
                    1,
                    4,
                    0,
                    4,
                    7,
                    3,
                    4,
                    0,
                    1,
                    5,
                    4,
                    4,
                    6,
                    7,
                    4,
                    5,
                    4,
                    6,
                    5,
                    1,
                    2,
                    4,
                    6,
                    2,
                    3,
                    7,
                    0,
                }
            );
        }

        /// <summary>
        /// Creates the station's octagonal focusing emitter independently of the growing beam.
        /// </summary>
        /// <param name="depth">The deployment span.</param>
        /// <returns>The shared fixed emitter geometry.</returns>
        private static Mesh CreateSuperlaserEmitter(float depth)
        {
            Vector3[] vertices =
            {
                new(1, 0, 0),
                new(0.70710677f, 0.70710677f, 0),
                new(0, 1, 0),
                new(-0.70710677f, 0.70710677f, 0),
                new(-1, 0, 0),
                new(-0.70710677f, -0.70710677f, 0),
                new(0, -1, 0),
                new(0.70710677f, -0.70710677f, 0),
                new(0, 0, 1),
            };
            for (int index = 0; index < vertices.Length; index++)
                vertices[index] = new Vector3(
                    vertices[index].x * depth * 0.06f,
                    vertices[index].y * depth * 0.06f,
                    vertices[index].z * depth * 0.15f - 10
                );
            return CreatePolygonMesh(
                vertices,
                new[]
                {
                    3,
                    1,
                    8,
                    0,
                    3,
                    2,
                    8,
                    1,
                    3,
                    3,
                    8,
                    2,
                    3,
                    4,
                    8,
                    3,
                    3,
                    5,
                    8,
                    4,
                    3,
                    6,
                    8,
                    5,
                    3,
                    7,
                    8,
                    6,
                    3,
                    0,
                    8,
                    7,
                    0,
                }
            );
        }

        /// <summary>
        /// Converts a counted polygon stream into wireframe edges without adding triangulation diagonals.
        /// </summary>
        /// <param name="vertices">The shared vertex positions.</param>
        /// <param name="faces">The counted polygon stream, terminated by zero.</param>
        /// <returns>The wireframe mesh.</returns>
        private static Mesh CreatePolygonMesh(Vector3[] vertices, int[] faces)
        {
            List<int> lines = new();
            for (int offset = 0; faces[offset] != 0; )
            {
                int count = faces[offset++];
                for (int edge = 0; edge < count; edge++)
                {
                    lines.Add(faces[offset + edge]);
                    lines.Add(faces[offset + (edge + 1) % count]);
                }
                offset += count;
            }
            Mesh mesh = new Mesh
            {
                name = "Station beam",
                vertices = vertices,
                uv = new Vector2[vertices.Length],
            };
            mesh.SetIndices(lines, MeshTopology.Lines, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Releases the owned objects, shared meshes, and materials.
        /// </summary>
        public void Dispose()
        {
            foreach (Beam beam in _active)
                UnityEngine.Object.Destroy(beam.Root);
            foreach (Beam beam in _available)
                UnityEngine.Object.Destroy(beam.Root);
            _active.Clear();
            _available.Clear();
            foreach (Mesh mesh in _meshes)
                UnityEngine.Object.Destroy(mesh);
            UnityEngine.Object.Destroy(_boltMesh);
            foreach (Material material in _materials)
                UnityEngine.Object.Destroy(material);
            foreach (Material material in _authoredMaterials.Values)
                UnityEngine.Object.Destroy(material);
            _bursts.Clear();
        }

        /// <summary>
        /// Holds one reusable effect's captured origin, target, and timer.
        /// </summary>
        private sealed class Beam
        {
            private readonly MeshFilter _mesh;
            private readonly MeshRenderer _renderer;
            private readonly Func<CombatUnit, Vector3> _getPosition;
            private GameObject _emitter;
            private Vector3 _origin;
            private CombatUnit _target;
            private float _duration;
            private float _elapsed;
            private float _superlaserExtent;
            private bool _superlaser;
            private float _projectileSpeed;
            private bool _hitscan;
            public GameObject Root { get; }

            /// <summary>
            /// Creates the reusable render object beneath the battle's isolated hierarchy.
            /// </summary>
            /// <param name="parent">The encounter's rendering root.</param>
            /// <param name="getPosition">Resolves a participant's live encounter-local rendering position.</param>
            public Beam(Transform parent, Func<CombatUnit, Vector3> getPosition)
            {
                _getPosition = getPosition;
                Root = new GameObject("Weapon beam");
                Root.layer = PresentationLayers.TacticalCombat;
                Root.transform.SetParent(parent, false);
                GameObject geometry = new GameObject(
                    "Beam geometry",
                    typeof(MeshFilter),
                    typeof(MeshRenderer)
                );
                geometry.layer = PresentationLayers.TacticalCombat;
                geometry.transform.SetParent(Root.transform, false);
                _mesh = geometry.GetComponent<MeshFilter>();
                _renderer = geometry.GetComponent<MeshRenderer>();
                _renderer.shadowCastingMode = ShadowCastingMode.Off;
                _renderer.receiveShadows = false;
            }

            /// <summary>
            /// Captures one discharge's immutable drawing parameters and initial direction.
            /// </summary>
            /// <param name="origin">The initial emitter position.</param>
            /// <param name="target">The moving target.</param>
            /// <param name="mesh">The shared wireframe pattern.</param>
            /// <param name="material">The shared beam color.</param>
            /// <param name="length">The effect's initial length.</param>
            /// <param name="duration">The presentation lifetime in seconds.</param>
            /// <param name="superlaser">Whether the effect grows from its origin instead of traveling.</param>
            /// <param name="emitter">The optional fixed focusing emitter.</param>
            /// <param name="projectile">The gun's authored projectile settings.</param>
            /// <param name="width">The geometry's transverse scale.</param>
            public void Configure(
                Vector3 origin,
                CombatUnit target,
                Mesh mesh,
                Material material,
                float length,
                float duration,
                bool superlaser,
                Mesh emitter,
                ProjectileData projectile = null,
                float width = 1
            )
            {
                _origin = origin;
                _target = target;
                _projectileSpeed = projectile?.Speed ?? 0;
                _hitscan = projectile?.DeliveryMode == WeaponDeliveryMode.Hitscan;
                _duration =
                    projectile is { EffectDurationSeconds: > 0 } ? projectile.EffectDurationSeconds
                    : !_hitscan
                    && _projectileSpeed > 0
                    && projectile is { LifetimeSeconds: > 0 and < float.PositiveInfinity }
                        ? projectile.LifetimeSeconds.Value
                    : duration;
                _elapsed = 0;
                _superlaserExtent = 0;
                _superlaser = superlaser;
                _mesh.sharedMesh = mesh;
                _renderer.sharedMaterial = material;
                Root.transform.localPosition = origin;
                Vector3 delta = _getPosition(target) - origin;
                float extent =
                    _hitscan ? delta.magnitude
                    : projectile is { Length: > 0 } ? projectile.Length
                    : length;
                _mesh.transform.localScale = new Vector3(width, width, extent);
                if (emitter != null)
                {
                    if (_emitter == null)
                    {
                        _emitter = new GameObject(
                            "Focusing emitter",
                            typeof(MeshFilter),
                            typeof(MeshRenderer)
                        );
                        _emitter.layer = PresentationLayers.TacticalCombat;
                        _emitter.transform.SetParent(Root.transform, false);
                    }
                    _emitter.GetComponent<MeshFilter>().sharedMesh = emitter;
                    _emitter.GetComponent<MeshRenderer>().sharedMaterial = material;
                }
                _emitter?.SetActive(emitter != null);
                Root.transform.localRotation =
                    delta.sqrMagnitude > 0 ? Quaternion.LookRotation(delta) : Quaternion.identity;
            }

            /// <summary>
            /// Moves a traveling beam toward its live target or grows a superlaser from its fixed origin.
            /// </summary>
            /// <param name="seconds">The frame interval in seconds.</param>
            /// <returns>Whether the effect's lifetime remains active.</returns>
            public bool Advance(float seconds)
            {
                _elapsed += seconds;
                if (_elapsed > _duration)
                    return false;
                Vector3 target = _getPosition(_target);
                if (_superlaser)
                {
                    Vector3 delta = target - _origin;
                    if (delta.sqrMagnitude > 0)
                        Root.transform.localRotation = Quaternion.LookRotation(delta);
                    if (_superlaserExtent == 0 && _elapsed > 0)
                        _superlaserExtent = delta.magnitude;
                    _mesh.transform.localScale = new Vector3(1, 1, _superlaserExtent * _elapsed);
                }
                else if (_hitscan)
                {
                    Vector3 delta = target - _origin;
                    if (delta.sqrMagnitude > 0)
                        Root.transform.localRotation = Quaternion.LookRotation(delta);
                    Vector3 scale = _mesh.transform.localScale;
                    scale.z = delta.magnitude;
                    _mesh.transform.localScale = scale;
                }
                else if (_projectileSpeed > 0)
                {
                    Vector3 delta = target - _origin;
                    float distance = delta.magnitude;
                    float travelled = _elapsed * _projectileSpeed;
                    if (travelled >= distance)
                        return false;
                    Root.transform.localPosition = _origin + delta * (travelled / distance);
                    Root.transform.localRotation = Quaternion.LookRotation(delta);
                }
                else
                    Root.transform.localPosition = Vector3.LerpUnclamped(
                        _origin,
                        target,
                        _elapsed / _duration
                    );
                return true;
            }
        }
    }
}
