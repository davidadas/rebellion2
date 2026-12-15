using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using UnityEngine;
using ShadowCastingMode = global::UnityEngine.Rendering.ShadowCastingMode;

namespace Rebellion.Tactical.Rendering
{
    /// <summary>
    /// Owns pooled weapon effects and their independent presentation lifetimes.
    /// </summary>
    public sealed class TacticalCombatEffects : IDisposable
    {
        private readonly Transform _parent;
        private readonly int _layer;
        private readonly Func<CombatUnit, Vector3> _getPosition;
        private readonly Func<TacticalCombatShot, Vector3> _getShotOrigin;
        private readonly Mesh[] _meshes;
        private readonly Mesh _boltMesh;
        private readonly Mesh _beamMesh;
        private Mesh _focusingEmitterMesh;
        private readonly Material[] _materials;
        private TacticalCombatEffectAnimation _firingEffect;
        private readonly Dictionary<Color, Material> _authoredMaterials = new();
        private readonly List<Beam> _active = new();
        private readonly List<(
            TacticalCombatShot Shot,
            WeaponBank Weapon,
            int Faction,
            int Remaining,
            float Delay
        )> _bursts = new();
        private readonly Stack<Beam> _available = new();
        private IEnumerator<(double Time, int Index)> _previewShots;
        private (
            WeaponBank Bank,
            Func<int, Vector3> Muzzle,
            Vector3 Target,
            int Faction
        ) _previewVolley;
        private double _previewTime;
        public bool IsPlaying => _active.Count > 0 || _bursts.Count > 0 || _previewShots != null;

        /// <summary>
        /// Resolves available barrel nodes in the hardpoint's firing order.
        /// </summary>
        /// <param name="hardpoint">The installed hardpoint.</param>
        /// <param name="modelRoot">The ship's loaded model root.</param>
        /// <returns>The barrel transforms in authored order.</returns>
        public static Transform[] ResolveMuzzles(Hardpoint hardpoint, Transform modelRoot)
        {
            if (modelRoot == null || hardpoint.Muzzles is not { Count: > 0 } paths)
                return Array.Empty<Transform>();

            Transform mount = string.IsNullOrWhiteSpace(hardpoint.ModelNodePath)
                ? modelRoot
                : ContentModelInstance.FindNode(modelRoot, hardpoint.ModelNodePath);
            List<Transform> muzzles = new(paths.Count);
            foreach (string path in paths)
                if (ContentModelInstance.FindNode(mount, path) is { } muzzle)
                    muzzles.Add(muzzle);
            return muzzles.ToArray();
        }

        /// <summary>
        /// Creates the quad used for ship billboards and sprite effects.
        /// </summary>
        /// <param name="name">The mesh name.</param>
        /// <param name="x">The horizontal pivot from the left edge.</param>
        /// <param name="y">The vertical pivot from the bottom edge.</param>
        /// <param name="size">The width and height of the quad.</param>
        /// <returns>The mesh owned by the caller.</returns>
        public static Mesh CreateSpriteQuad(
            string name,
            float x = 0.5f,
            float y = 0.5f,
            float size = 1
        )
        {
            Mesh mesh = new Mesh
            {
                name = name,
                vertices = new[]
                {
                    new Vector3(-x, -y, 0) * size,
                    new Vector3(1 - x, -y, 0) * size,
                    new Vector3(-x, 1 - y, 0) * size,
                    new Vector3(1 - x, 1 - y, 0) * size,
                },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one },
                triangles = new[] { 0, 2, 1, 2, 3, 1 },
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Resolves a superlaser muzzle in the station's battle frame.
        /// </summary>
        /// <param name="stationCenter">The center of the station artwork.</param>
        /// <param name="billboardWidth">The width of the station artwork in scene units.</param>
        /// <param name="settings">The station's authored firing settings.</param>
        /// <returns>The fixed 3D emitter position.</returns>
        public static Vector3 GetSuperlaserMuzzle(
            Vector3 stationCenter,
            float billboardWidth,
            Superlaser settings
        ) =>
            settings?.MuzzleOffset is { } offset
                ? stationCenter + new Vector3(offset.X, offset.Y, offset.Z) * billboardWidth
                : stationCenter;

        /// <summary>
        /// Creates the shared wireframe geometry and faction-colored beam materials.
        /// </summary>
        /// <param name="parent">The encounter's isolated rendering hierarchy.</param>
        /// <param name="shader">The unlit tactical effect shader.</param>
        /// <param name="getPosition">Resolves a participant's current encounter-local rendering position.</param>
        /// <param name="getShotOrigin">Resolves the muzzle position for a discharge.</param>
        internal TacticalCombatEffects(
            Transform parent,
            Shader shader,
            Func<CombatUnit, Vector3> getPosition,
            Func<TacticalCombatShot, Vector3> getShotOrigin
        )
            : this(parent, shader, PresentationLayers.TacticalCombat)
        {
            _getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
            _getShotOrigin =
                getShotOrigin ?? throw new ArgumentNullException(nameof(getShotOrigin));
        }

        /// <summary>
        /// Prepares effects for a rendering layer with fixed preview targets.
        /// </summary>
        /// <param name="parent">The scene node owning the effects.</param>
        /// <param name="shader">The combat effects shader.</param>
        /// <param name="layer">The layer rendered by the preview camera.</param>
        public TacticalCombatEffects(Transform parent, Shader shader, int layer)
        {
            _parent = parent;
            _layer = layer;
            _meshes = new[]
            {
                CreateMesh(new[] { 0, 1, 2, 2, 1, 0 }),
                CreateMesh(new[] { 0, 3, 2, 2, 3, 0, 4, 1, 5, 5, 1, 4 }),
                CreateMesh(new[] { 6, 7, 8, 8, 7, 6, 9, 10, 11, 11, 10, 9 }),
            };
            _boltMesh = CreateBoltMesh();
            _beamMesh = CreateBeamMesh();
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
        /// Loads the optional art that appears at the muzzle when the station fires.
        /// </summary>
        /// <param name="effect">The firing ship's authored effect.</param>
        /// <param name="assets">The battle's addressed media source.</param>
        /// <param name="models">The shared model cache.</param>
        /// <param name="cancellationToken">The battle presentation lifetime.</param>
        /// <returns>The effect preparation task.</returns>
        public async Task PrepareFiringEffectAsync(
            CombatEffect effect,
            ContentAssets assets,
            ContentModelCache models,
            CancellationToken cancellationToken
        )
        {
            _firingEffect = new TacticalCombatEffectAnimation(effect, _materials[0].shader, assets);
            await _firingEffect.PrepareModelAsync(models, _parent, cancellationToken, _layer);
        }

        /// <summary>
        /// Displays one applied weapon discharge without altering the simulation's impact schedule.
        /// </summary>
        /// <param name="shot">The applied discharge.</param>
        /// <param name="factionIndex">The firing faction's authored color index.</param>
        internal void ShowShot(TacticalCombatShot shot, int factionIndex)
        {
            WeaponBank weapon = shot.MountedWeapon;
            ShowProjectile(shot, weapon?.Projectile, factionIndex);
            if (shot.IsTimedFire)
                return;

            int count = GetBatteryVolleyShotCount(weapon);
            if (count > 1)
                _bursts.Add((shot, weapon, factionIndex, count - 1, weapon.FireIntervalSeconds));
        }

        /// <summary>
        /// Counts the visible shots scheduled for a battery discharge.
        /// </summary>
        /// <param name="weapon">The optional bank supplying the burst settings.</param>
        /// <returns>The number of shots drawn for the discharge.</returns>
        private static int GetBatteryVolleyShotCount(WeaponBank weapon) =>
            weapon is { FireIntervalSeconds: > 0 and < float.PositiveInfinity }
                ? weapon.VolleyShots
                : 1;

        /// <summary>
        /// Resolves a battle discharge's current muzzle before drawing it.
        /// </summary>
        /// <param name="shot">The applied discharge.</param>
        /// <param name="projectile">The weapon's authored projectile settings, when available.</param>
        /// <param name="factionIndex">The firing faction's color index.</param>
        private void ShowProjectile(
            TacticalCombatShot shot,
            ProjectileData projectile,
            int factionIndex
        ) =>
            ShowProjectile(
                shot.Weapon,
                shot.Strength,
                _getShotOrigin(shot),
                shot.Target,
                default,
                projectile,
                factionIndex
            );

        /// <summary>
        /// Starts a single volley from the selected bank toward a demonstration target.
        /// </summary>
        /// <param name="weapon">The selected bank.</param>
        /// <param name="resolveMuzzle">Resolves each shot's muzzle in the preview rig.</param>
        /// <param name="destination">The demonstration target in the same frame.</param>
        /// <param name="factionIndex">The fallback color index.</param>
        public void ShowVolley(
            WeaponBank weapon,
            Func<int, Vector3> resolveMuzzle,
            Vector3 destination,
            int factionIndex
        )
        {
            _previewShots?.Dispose();
            _previewShots = GetVolleyShots(weapon).GetEnumerator();
            _previewVolley = (weapon, resolveMuzzle, destination, factionIndex);
            _previewTime = 0;
            if (!_previewShots.MoveNext())
                ClearPreviewVolley();
            AdvancePreviewVolley(0);
        }

        /// <summary>
        /// Schedules one volley using the timing for the bank's combat firing mode.
        /// </summary>
        /// <param name="bank">The bank supplying the volley.</param>
        /// <returns>Each visible shot's time and index.</returns>
        private static IEnumerable<(double Time, int Index)> GetVolleyShots(WeaponBank bank)
        {
            bool timed = bank.UsesTimedFire;
            int count = timed ? bank.VolleyShots : GetBatteryVolleyShotCount(bank);
            double interval = timed
                ? TacticalCombatFireControl.GetTimedShotIntervalMilliseconds(bank) / 1000
                : TacticalCombatFireControl.GetFireInterval(bank);
            for (int shot = 0; shot < count; shot++)
                yield return (shot * interval, shot);
        }

        /// <summary>
        /// Emits each preview shot when its firing step is due.
        /// </summary>
        /// <param name="seconds">The unscaled frame interval.</param>
        private void AdvancePreviewVolley(float seconds)
        {
            _previewTime += seconds;
            while (_previewShots != null && _previewShots.Current.Time <= _previewTime)
            {
                var (bank, resolveMuzzle, target, faction) = _previewVolley;
                ShowProjectile(
                    bank.WeaponType,
                    (float)(bank.Projectile?.Damage ?? 0),
                    resolveMuzzle(_previewShots.Current.Index),
                    null,
                    target,
                    bank.Projectile,
                    faction
                );
                if (!_previewShots.MoveNext())
                    ClearPreviewVolley();
            }
        }

        /// <summary>
        /// Releases the volley schedule and its preview scene references.
        /// </summary>
        private void ClearPreviewVolley()
        {
            _previewShots?.Dispose();
            _previewShots = null;
            _previewVolley = default;
        }

        /// <summary>
        /// Selects the projectile geometry and color for one discharge.
        /// </summary>
        /// <param name="weapon">The weapon type.</param>
        /// <param name="strength">The shot strength used to select a geometry variant.</param>
        /// <param name="origin">The muzzle in local rendering coordinates.</param>
        /// <param name="target">The moving battle target, when available.</param>
        /// <param name="destination">The fixed preview target used without a battle target.</param>
        /// <param name="projectile">The projectile's authored appearance and timing.</param>
        /// <param name="factionIndex">The fallback color index.</param>
        private void ShowProjectile(
            HardpointWeaponType weapon,
            float strength,
            Vector3 origin,
            CombatUnit target,
            Vector3 destination,
            ProjectileData projectile,
            int factionIndex
        )
        {
            int variant = 0;
            float length;
            switch (weapon)
            {
                case HardpointWeaponType.IonCannon:
                    length = strength >= 32 ? 1 : 0.4f;
                    variant = strength >= 32 ? 2 : 0;
                    break;
                case HardpointWeaponType.MissileLauncher:
                case HardpointWeaponType.TorpedoLauncher:
                    length = 0.2f;
                    variant = strength >= 12.8f ? 2 : 0;
                    break;
                case HardpointWeaponType.Turbolaser:
                    if (strength >= 34.666668f)
                    {
                        length = 1;
                        variant = 2;
                    }
                    else
                        length = 0.65f;
                    break;
                default:
                    length = 0.5f;
                    variant = strength >= 28.8f ? 1 : 0;
                    break;
            }
            int color = weapon switch
            {
                HardpointWeaponType.IonCannon => 2,
                HardpointWeaponType.TorpedoLauncher or HardpointWeaponType.MissileLauncher => 3,
                _ => factionIndex == 1 ? 1 : 0,
            };
            Material material = GetMaterial(projectile?.ColorHex, _materials[color]);
            bool hasWidth = projectile is { Width: > 0 and < float.PositiveInfinity };
            Beam beam = Acquire();
            beam.Configure(
                origin,
                target,
                hasWidth ? _boltMesh : _meshes[variant],
                material,
                length,
                weapon is HardpointWeaponType.TorpedoLauncher or HardpointWeaponType.MissileLauncher
                    ? 2
                    : 1,
                projectile,
                hasWidth ? projectile.Width : 1,
                destination
            );
        }

        /// <summary>
        /// Draws a beam that grows from its muzzle to the live target over the shot's travel time.
        /// </summary>
        /// <param name="origin">Resolves the muzzle in encounter-local coordinates.</param>
        /// <param name="target">The selected enemy capital ship.</param>
        /// <param name="appearance">The authored color and width.</param>
        /// <param name="travelSeconds">The duration from the fire command to impact.</param>
        /// <param name="camera">The camera that faces any sprite frames toward the player.</param>
        /// <param name="muzzleScale">The world size of the art holding the muzzle.</param>
        internal void ShowBeam(
            Func<Vector3> origin,
            CombatUnit target,
            BeamEffect appearance,
            float travelSeconds,
            Camera camera,
            float muzzleScale
        ) => ShowBeam(origin, target, default, appearance, travelSeconds, camera, muzzleScale);

        /// <summary>
        /// Plays a superlaser shot between two fixed preview points.
        /// </summary>
        /// <param name="origin">The muzzle in preview rig coordinates.</param>
        /// <param name="destination">The demonstration target in the same frame.</param>
        /// <param name="appearance">The beam color and width.</param>
        /// <param name="camera">The camera facing the sprite frames.</param>
        /// <param name="muzzleScale">The width of the art holding the muzzle.</param>
        public void ShowBeam(
            Vector3 origin,
            Vector3 destination,
            BeamEffect appearance,
            Camera camera,
            float muzzleScale
        ) =>
            ShowBeam(
                () => origin,
                null,
                destination,
                appearance,
                TacticalCombatSession.SuperlaserTravelSeconds,
                camera,
                muzzleScale
            );

        /// <summary>
        /// Starts the beam and its accompanying muzzle animation.
        /// </summary>
        /// <param name="origin">Resolves the muzzle in local rendering coordinates.</param>
        /// <param name="target">The moving battle target, when available.</param>
        /// <param name="destination">The fixed preview target used without a battle target.</param>
        /// <param name="appearance">The beam color and width.</param>
        /// <param name="travelSeconds">The beam's growth time in seconds.</param>
        /// <param name="camera">The camera facing the sprite frames.</param>
        /// <param name="muzzleScale">The width of the art holding the muzzle.</param>
        private void ShowBeam(
            Func<Vector3> origin,
            CombatUnit target,
            Vector3 destination,
            BeamEffect appearance,
            float travelSeconds,
            Camera camera,
            float muzzleScale
        )
        {
            Beam beam = Acquire();
            beam.Configure(
                origin(),
                target,
                _beamMesh,
                GetMaterial(appearance?.ColorHex, _materials[3]),
                0,
                travelSeconds,
                width: appearance is { Width: > 0 and < float.PositiveInfinity }
                    ? appearance.Width
                    : 0.01f,
                destination: destination
            );
            beam.ExtendFrom(origin, _firingEffect, camera, muzzleScale);
        }

        /// <summary>
        /// Draws the stock beam and focusing emitter when a station has no authored effect.
        /// </summary>
        /// <param name="muzzle">The station's dish in encounter-local coordinates.</param>
        /// <param name="target">The ship being struck.</param>
        /// <param name="battleDepth">The deployment span used to size the emitter.</param>
        internal void ShowDefaultSuperlaser(Vector3 muzzle, CombatUnit target, float battleDepth)
        {
            Beam beam = Acquire();
            beam.Configure(
                muzzle,
                target,
                _beamMesh,
                _materials[1],
                1,
                TacticalCombatSession.SuperlaserTravelSeconds,
                width: 0.01f
            );
            beam.ExtendFrom(() => muzzle, animation: null, camera: null, muzzleScale: 1);
            beam.ShowFocusingEmitter(_focusingEmitterMesh ??= CreateFocusingEmitter(), battleDepth);
        }

        /// <summary>
        /// Reuses the unlit material for an authored weapon color.
        /// </summary>
        /// <param name="colorHex">The optional authored color.</param>
        /// <param name="fallback">The ordinary color for the effect.</param>
        /// <returns>The resolved shared material.</returns>
        private Material GetMaterial(string colorHex, Material fallback)
        {
            if (
                string.IsNullOrWhiteSpace(colorHex)
                || !ColorUtility.TryParseHtmlString(colorHex, out Color color)
            )
                return fallback;
            if (!_authoredMaterials.TryGetValue(color, out Material material))
            {
                material = new Material(fallback) { color = color };
                _authoredMaterials.Add(color, material);
            }
            return material;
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
                    ShowProjectile(burst.Shot, burst.Weapon.Projectile, burst.Faction);
                    burst.Remaining--;
                    burst.Delay += interval;
                }
                if (burst.Remaining == 0)
                    _bursts.RemoveAt(index);
                else
                    _bursts[index] = burst;
            }
            if (_previewShots != null)
                AdvancePreviewVolley(seconds);
        }

        /// <summary>
        /// Reuses an inactive effect or creates one additional renderer-owned object.
        /// </summary>
        /// <returns>The newly active beam.</returns>
        private Beam Acquire()
        {
            Beam beam =
                _available.Count > 0 ? _available.Pop() : new Beam(_parent, _getPosition, _layer);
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
        /// Creates a rectangular beam that the renderer scales to its authored width and length.
        /// </summary>
        /// <returns>The shared growing beam geometry.</returns>
        private static Mesh CreateBeamMesh()
        {
            Vector3[] vertices =
            {
                new(-0.5f, -0.5f, 0),
                new(-0.5f, -0.5f, 1),
                new(-0.5f, 0.5f, 1),
                new(-0.5f, 0.5f, 0),
                new(0.5f, -0.5f, 0),
                new(0.5f, -0.5f, 1),
                new(0.5f, 0.5f, 1),
                new(0.5f, 0.5f, 0),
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
        /// Builds the stock station's octagonal focusing emitter at unit size.
        /// </summary>
        /// <returns>The shared wireframe geometry.</returns>
        private static Mesh CreateFocusingEmitter()
        {
            const int sides = 8;
            Vector3[] vertices = new Vector3[sides + 1];
            int[] faces = new int[sides * 4 + 1];
            for (int side = 0; side < sides; side++)
            {
                float angle = side * Mathf.PI * 2 / sides;
                vertices[side] = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                int start = side * 4;
                faces[start] = 3;
                faces[start + 1] = (side + 1) % sides;
                faces[start + 2] = sides;
                faces[start + 3] = side;
            }
            vertices[sides] = Vector3.forward;
            return CreatePolygonMesh(vertices, faces);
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
                name = "Tactical beam",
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
            UnityEngine.Object.Destroy(_beamMesh);
            UnityEngine.Object.Destroy(_focusingEmitterMesh);
            _firingEffect?.Dispose();
            foreach (Material material in _materials)
                UnityEngine.Object.Destroy(material);
            foreach (Material material in _authoredMaterials.Values)
                UnityEngine.Object.Destroy(material);
            _bursts.Clear();
            ClearPreviewVolley();
        }

        /// <summary>
        /// Holds one reusable effect's captured origin, target, and timer.
        /// </summary>
        private sealed class Beam
        {
            private readonly MeshFilter _mesh;
            private readonly MeshRenderer _renderer;
            private readonly Func<CombatUnit, Vector3> _getPosition;
            private Func<Vector3> _getBeamOrigin;
            private TacticalCombatEffectAnimation _muzzleAnimation;
            private Camera _muzzleCamera;
            private MeshRenderer _muzzleSprite;
            private GameObject _muzzle;
            private GameObject _focusingEmitter;
            private float _muzzleDuration;
            private Vector3 _origin;
            private CombatUnit _target;
            private Vector3 _destination;
            private float _duration;
            private float _elapsed;
            private float _projectileSpeed;
            private bool _hitscan;
            public GameObject Root { get; }
            private Vector3 TargetPosition =>
                _target == null ? _destination : _getPosition(_target);

            /// <summary>
            /// Creates the reusable render object beneath the battle's isolated hierarchy.
            /// </summary>
            /// <param name="parent">The encounter's rendering root.</param>
            /// <param name="getPosition">Resolves a participant's live encounter-local rendering position.</param>
            /// <param name="layer">The layer seen by the effect's camera.</param>
            public Beam(Transform parent, Func<CombatUnit, Vector3> getPosition, int layer)
            {
                _getPosition = getPosition;
                Root = new GameObject("Weapon beam");
                Root.layer = layer;
                Root.transform.SetParent(parent, false);
                GameObject geometry = new GameObject(
                    "Beam geometry",
                    typeof(MeshFilter),
                    typeof(MeshRenderer)
                );
                geometry.layer = layer;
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
            /// <param name="projectile">The gun's authored projectile settings.</param>
            /// <param name="width">The geometry's transverse scale.</param>
            /// <param name="destination">The rendering position for a fixed target.</param>
            public void Configure(
                Vector3 origin,
                CombatUnit target,
                Mesh mesh,
                Material material,
                float length,
                float duration,
                ProjectileData projectile = null,
                float width = 1,
                Vector3 destination = default
            )
            {
                _origin = origin;
                _target = target;
                _destination = destination;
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
                _getBeamOrigin = null;
                _mesh.sharedMesh = mesh;
                _renderer.sharedMaterial = material;
                _renderer.enabled = true;
                _focusingEmitter?.SetActive(false);
                Root.transform.localPosition = origin;
                Vector3 delta = TargetPosition - origin;
                float extent =
                    _hitscan ? delta.magnitude
                    : projectile is { Length: > 0 } ? projectile.Length
                    : length;
                _mesh.transform.localScale = new Vector3(width, width, extent);
                Root.transform.localRotation =
                    delta.sqrMagnitude > 0 ? Quaternion.LookRotation(delta) : Quaternion.identity;
            }

            /// <summary>
            /// Draws the stock dish wireframe alongside the growing beam.
            /// </summary>
            /// <param name="mesh">The unit-sized dish wireframe.</param>
            /// <param name="battleDepth">The deployment span used for the wireframe dimensions.</param>
            public void ShowFocusingEmitter(Mesh mesh, float battleDepth)
            {
                if (_focusingEmitter == null)
                {
                    _focusingEmitter = new GameObject(
                        "Focusing emitter",
                        typeof(MeshFilter),
                        typeof(MeshRenderer)
                    );
                    _focusingEmitter.layer = Root.layer;
                    _focusingEmitter.transform.SetParent(Root.transform, false);
                    _focusingEmitter.transform.localPosition = new Vector3(0, 0, -10);
                    _focusingEmitter.GetComponent<MeshFilter>().sharedMesh = mesh;
                    MeshRenderer renderer = _focusingEmitter.GetComponent<MeshRenderer>();
                    renderer.sharedMaterial = _renderer.sharedMaterial;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
                _focusingEmitter.transform.localScale = new Vector3(
                    battleDepth * 0.06f,
                    battleDepth * 0.06f,
                    battleDepth * 0.15f
                );
                _focusingEmitter.SetActive(true);
            }

            /// <summary>
            /// Keeps the growing beam and any firing art attached to the same muzzle.
            /// </summary>
            /// <param name="getOrigin">Resolves the current muzzle position.</param>
            /// <param name="animation">The optional effect at the muzzle.</param>
            /// <param name="camera">The camera facing the sprite effect.</param>
            /// <param name="muzzleScale">The world size of the art holding the muzzle.</param>
            public void ExtendFrom(
                Func<Vector3> getOrigin,
                TacticalCombatEffectAnimation animation,
                Camera camera,
                float muzzleScale
            )
            {
                _getBeamOrigin = getOrigin;
                if (animation == null)
                    return;
                _muzzleAnimation = animation;
                _muzzleCamera = camera;
                if (animation.HasModel)
                    _muzzle = animation.InstantiateModel(Root.transform, loop: false);
                else if (animation.Frames.Length != 0)
                {
                    _muzzle = new GameObject(
                        "Muzzle flash",
                        typeof(MeshFilter),
                        typeof(MeshRenderer)
                    );
                    _muzzle.layer = Root.layer;
                    _muzzle.transform.SetParent(Root.transform, false);
                    _muzzle.GetComponent<MeshFilter>().sharedMesh = animation.Mesh;
                    _muzzleSprite = _muzzle.GetComponent<MeshRenderer>();
                    _muzzleSprite.sharedMaterial = animation.Frames[0];
                    _muzzleSprite.shadowCastingMode = ShadowCastingMode.Off;
                    _muzzleSprite.receiveShadows = false;
                    _muzzle.transform.rotation = camera.transform.rotation;
                }
                if (_muzzle != null)
                    _muzzle.transform.localScale *= muzzleScale;
                _muzzleDuration = animation.DurationSeconds is > 0 and < float.PositiveInfinity
                    ? animation.DurationSeconds.Value
                    : 0.1f * animation.Frames.Length;
            }

            /// <summary>
            /// Advances the muzzle animation independently of the beam.
            /// </summary>
            private void AdvanceMuzzle()
            {
                if (_muzzle == null)
                    return;
                if (_elapsed >= _muzzleDuration)
                {
                    UnityEngine.Object.Destroy(_muzzle);
                    _muzzle = null;
                    _muzzleSprite = null;
                    _muzzleAnimation = null;
                    _muzzleCamera = null;
                    return;
                }
                if (_muzzleSprite != null)
                {
                    _muzzle.transform.rotation = _muzzleCamera.transform.rotation;
                    Material[] frames = _muzzleAnimation.Frames;
                    int index = Mathf.Min(
                        frames.Length - 1,
                        (int)(_elapsed / _muzzleDuration * frames.Length)
                    );
                    _muzzleSprite.sharedMaterial = frames[index];
                }
            }

            /// <summary>
            /// Moves a projectile or extends a beam toward its current target.
            /// </summary>
            /// <param name="seconds">The frame interval in seconds.</param>
            /// <returns>Whether the effect's lifetime remains active.</returns>
            public bool Advance(float seconds)
            {
                _elapsed += seconds;
                if (_getBeamOrigin != null)
                {
                    bool visible = _elapsed <= _duration;
                    Root.transform.localPosition = _getBeamOrigin();
                    Vector3 direction = TargetPosition - Root.transform.localPosition;
                    if (direction.sqrMagnitude > 0)
                        Root.transform.localRotation = Quaternion.LookRotation(direction);
                    Vector3 previousScale = _mesh.transform.localScale;
                    previousScale.z = direction.magnitude * Mathf.Clamp01(_elapsed / _duration);
                    _mesh.transform.localScale = previousScale;
                    _renderer.enabled = visible;
                    AdvanceMuzzle();
                    return visible || _muzzle != null;
                }

                if (_elapsed > _duration)
                    return false;
                Vector3 target = TargetPosition;
                if (_hitscan)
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
