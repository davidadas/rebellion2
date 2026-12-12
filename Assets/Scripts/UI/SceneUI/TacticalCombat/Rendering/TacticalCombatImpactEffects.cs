using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using UnityEngine;
using ShadowCastingMode = global::UnityEngine.Rendering.ShadowCastingMode;

namespace Rebellion.Tactical.Rendering
{
    /// <summary>
    /// Owns authored impact sequences independently of combat rules.
    /// </summary>
    internal sealed class TacticalCombatImpactEffects : IDisposable
    {
        private readonly Transform _parent;
        private readonly Camera _camera;
        private readonly Func<CombatUnit, Vector3> _getPosition;
        private readonly Func<int?> _getCloseUpPrimary;
        private readonly Dictionary<string, Animation> _animations = new(StringComparer.Ordinal);
        private readonly Dictionary<CombatEffect, Animation> _impactAnimations = new();
        private readonly List<Animation> _resources = new();
        private readonly Dictionary<CombatUnit, Visual> _visuals = new();

        /// <summary>
        /// Prepares shared animation resources before the encounter starts advancing.
        /// </summary>
        /// <param name="parent">The isolated encounter hierarchy.</param>
        /// <param name="camera">The camera used to face animation billboards.</param>
        /// <param name="shader">The tactical unlit shader.</param>
        /// <param name="definitions">The authored frame sequences and image anchors.</param>
        /// <param name="assets">The selected pack's media source.</param>
        /// <param name="getPosition">Resolves a participant's current encounter-local rendering position.</param>
        /// <param name="getCloseUpPrimary">Resolves the current category close-up's primary participant, or null.</param>
        /// <param name="impacts">Effects from the encounter weapons.</param>
        public TacticalCombatImpactEffects(
            Transform parent,
            Camera camera,
            Shader shader,
            IReadOnlyList<TacticalCombatEffectDefinition> definitions,
            ContentAssets assets,
            Func<CombatUnit, Vector3> getPosition,
            Func<int?> getCloseUpPrimary,
            IEnumerable<CombatEffect> impacts = null
        )
        {
            _parent = parent;
            _camera = camera;
            _getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
            _getCloseUpPrimary =
                getCloseUpPrimary ?? throw new ArgumentNullException(nameof(getCloseUpPrimary));
            try
            {
                foreach (TacticalCombatEffectDefinition definition in definitions)
                {
                    if (_animations.ContainsKey(definition.EffectID))
                        throw new ArgumentException(
                            $"Tactical effect '{definition.EffectID}' is repeated.",
                            nameof(definitions)
                        );
                    Animation animation = new(definition, shader, assets);
                    _resources.Add(animation);
                    _animations.Add(definition.EffectID, animation);
                }

                // Identical authored effects across weapons share the same render resources.
                var byAssets =
                    new Dictionary<(string, string, float?, float, float, float), Animation>();
                foreach (CombatEffect effect in impacts ?? Array.Empty<CombatEffect>())
                {
                    if (effect == null || _impactAnimations.ContainsKey(effect))
                        continue;
                    var key = (
                        effect.ModelPath,
                        effect.FramePaths == null ? null : string.Join("\0", effect.FramePaths),
                        effect.DurationSeconds,
                        effect.Size,
                        effect.OriginX,
                        effect.OriginY
                    );
                    if (!byAssets.TryGetValue(key, out Animation animation))
                    {
                        animation = new Animation(effect, shader, assets);
                        _resources.Add(animation);
                        byAssets.Add(key, animation);
                    }
                    _impactAnimations.Add(effect, animation);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>
        /// Loads model templates for the battle effects.
        /// </summary>
        /// <param name="models">The shared model cache.</param>
        /// <param name="cancellationToken">The battle presentation lifetime.</param>
        /// <returns>The model preparation task.</returns>
        internal async Task PrepareModelsAsync(
            ContentModelCache models,
            CancellationToken cancellationToken
        )
        {
            foreach (Animation animation in _resources)
                await animation.PrepareModelAsync(models, _parent, cancellationToken);
        }

        /// <summary>
        /// Requests the effect associated with the weapon and the surface reached by its applied impact.
        /// </summary>
        /// <param name="unit">The impacted encounter participant.</param>
        /// <param name="weapon">The impacting weapon.</param>
        /// <param name="impact">The surface reached by the simulation's damage calculation.</param>
        /// <param name="effect">The projectile's authored effect for the contacted surface.</param>
        public void ShowImpact(
            CombatUnit unit,
            HardpointWeaponType weapon,
            TacticalCombatImpactKind impact,
            CombatEffect effect = null
        )
        {
            if (impact == TacticalCombatImpactKind.None)
                return;
            if (impact == TacticalCombatImpactKind.Destroyed)
            {
                ShowDestruction(unit);
                return;
            }
            if (
                effect == null
                || effect is ProjectileImpactEffect { CapitalShipsOnly: true }
                    && (unit.IsFighter || unit.IsBattleStation)
            )
                return;
            if (_impactAnimations.TryGetValue(effect, out Animation animation))
            {
                int priority =
                    impact == TacticalCombatImpactKind.Shield
                        ? (weapon == HardpointWeaponType.IonCannon ? 4 : 8)
                        : weapon switch
                        {
                            HardpointWeaponType.IonCannon => 16,
                            HardpointWeaponType.TorpedoLauncher
                            or HardpointWeaponType.MissileLauncher => 64,
                            _ => 32,
                        };
                Show(unit, animation, priority);
            }
        }

        /// <summary>
        /// Requests a capital-ship destruction sequence for scuttling and direct destruction commands.
        /// </summary>
        /// <param name="unit">The destroyed encounter participant.</param>
        public void ShowDestruction(CombatUnit unit)
        {
            CombatEffect effect = GetDestructionEffect(unit);
            if (effect != null && _impactAnimations.TryGetValue(effect, out Animation animation))
                Show(unit, animation, 128);
            else if (!unit.IsFighter && !unit.IsBattleStation)
                Show(unit, nameof(TacticalCombatEffectKind.Destruction), 128);
        }

        /// <summary>
        /// Gets the destruction effect authored on the unit's model.
        /// </summary>
        /// <param name="unit">The destroyed participant.</param>
        /// <returns>The unit's destruction effect, when authored.</returns>
        internal static CombatEffect GetDestructionEffect(CombatUnit unit) =>
            unit.Unit switch
            {
                CapitalShip ship => ship.Model?.DestructionEffect,
                Starfighter fighter => fighter.Model?.DestructionEffect,
                _ => null,
            };

        /// <summary>
        /// Applies a tractor or gravity lock transition without restarting an unchanged selector.
        /// </summary>
        /// <param name="unit">The capital ship receiving the visual transition.</param>
        /// <param name="kind">The tractor-restraint or gravity-lock animation.</param>
        /// <param name="enabled">Whether the addressed lock selector is enabled.</param>
        public void SetLock(CombatUnit unit, TacticalCombatEffectKind kind, bool enabled)
        {
            if (
                kind
                is not TacticalCombatEffectKind.TractorRestraint
                    and not TacticalCombatEffectKind.GravityLock
            )
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (unit.IsFighter || unit.IsBattleStation || !_animations.ContainsKey(kind.ToString()))
                return;
            if (enabled)
                GetVisual(unit).SetLock(kind, true, _animations);
            else if (_visuals.TryGetValue(unit, out Visual visual))
                visual.SetLock(kind, false, _animations);
        }

        /// <summary>
        /// Detaches both lock selectors when a capital ship's presentation is reset.
        /// </summary>
        /// <param name="unit">The capital ship whose lock visuals are released.</param>
        public void ClearLocks(CombatUnit unit)
        {
            if (_visuals.TryGetValue(unit, out Visual visual))
            {
                visual.SetLock(TacticalCombatEffectKind.TractorRestraint, false, _animations);
                visual.SetLock(TacticalCombatEffectKind.GravityLock, false, _animations);
            }
        }

        /// <summary>
        /// Reattaches enabled lock selectors after a capital model changes detail level.
        /// </summary>
        /// <param name="unit">The capital ship whose model detail changed.</param>
        public void RestartLocks(CombatUnit unit)
        {
            if (_visuals.TryGetValue(unit, out Visual visual))
                visual.RestartLocks(_animations);
        }

        /// <summary>
        /// Keeps a lock billboard behind the ship's live presentation pose during temporary movement.
        /// </summary>
        /// <param name="unit">The capital ship owning the lock billboard.</param>
        /// <param name="position">Its current position in the encounter's rendering frame.</param>
        public void SetLockPosition(CombatUnit unit, Vector3 position)
        {
            if (_visuals.TryGetValue(unit, out Visual visual))
                visual.SetLockPosition(position, _parent, _camera);
        }

        /// <summary>
        /// Checks whether a destruction sequence is still showing its underlying capital model.
        /// </summary>
        /// <param name="unit">The participant whose model visibility is being projected.</param>
        /// <returns>Whether the destruction sequence has not yet detached its model.</returns>
        public bool KeepsModelVisible(CombatUnit unit) =>
            _visuals.TryGetValue(unit, out Visual visual) && visual.KeepsModelVisible;

        /// <summary>
        /// Advances the active presentation sequences and faces their images toward the battle camera.
        /// </summary>
        /// <param name="seconds">The unscaled presentation interval.</param>
        public void Advance(float seconds)
        {
            foreach (KeyValuePair<CombatUnit, Visual> pair in _visuals)
                pair.Value.Advance(
                    seconds,
                    _getPosition(pair.Key),
                    _getCloseUpPrimary() == pair.Key.Index,
                    _parent,
                    _camera,
                    _animations
                );
        }

        /// <summary>
        /// Applies effect precedence without restarting another impact in the same effect family.
        /// </summary>
        /// <param name="unit">The affected capital ship.</param>
        /// <param name="effectID">The authored effect identity.</param>
        /// <param name="priority">The effect's ordering and family bits.</param>
        private void Show(CombatUnit unit, string effectID, int priority)
        {
            if (_animations.TryGetValue(effectID, out Animation animation))
                Show(unit, animation, priority);
        }

        /// <summary>
        /// Starts the resolved animation on the affected participant.
        /// </summary>
        /// <param name="unit">The participant receiving the effect.</param>
        /// <param name="animation">The loaded animation frames.</param>
        /// <param name="priority">The effect ordering and family flags.</param>
        private void Show(CombatUnit unit, Animation animation, int priority)
        {
            Visual visual = GetVisual(unit);
            if (visual.Show(animation, priority) && _getCloseUpPrimary() == unit.Index)
                visual.SuppressInitialImpact(_animations);
        }

        /// <summary>
        /// Creates at most one reusable impact owner per affected capital ship.
        /// </summary>
        /// <param name="unit">The affected participant.</param>
        /// <returns>The unit's reusable effect owner.</returns>
        private Visual GetVisual(CombatUnit unit)
        {
            if (!_visuals.TryGetValue(unit, out Visual visual))
            {
                visual = new Visual(_parent);
                _visuals.Add(unit, visual);
            }
            return visual;
        }

        /// <summary>
        /// Releases owned render objects, materials, and image-anchored meshes.
        /// </summary>
        public void Dispose()
        {
            foreach (Visual visual in _visuals.Values)
                visual.Dispose();
            foreach (Animation animation in _resources)
                animation.Dispose();
            _visuals.Clear();
            _animations.Clear();
            _resources.Clear();
            _impactAnimations.Clear();
        }

        private sealed class Animation : IDisposable
        {
            private readonly string _modelPath;
            private readonly float _size;
            private ContentModelInstance _model;
            private GameObject _template;

            public Mesh Mesh { get; }
            public Material[] Frames { get; } = Array.Empty<Material>();
            public float? DurationSeconds { get; private set; }
            public bool HasModel => _template != null;

            /// <summary>
            /// Captures one shared animation's frames and image-anchored quad.
            /// </summary>
            /// <param name="definition">The authored frames and drawing geometry.</param>
            /// <param name="shader">The tactical unlit shader.</param>
            /// <param name="assets">The addressed texture source.</param>
            public Animation(CombatEffect definition, Shader shader, ContentAssets assets)
            {
                _modelPath = string.IsNullOrWhiteSpace(definition.ModelPath)
                    ? null
                    : definition.ModelPath;
                _size = definition.Size;
                DurationSeconds = definition.DurationSeconds;
                if (_modelPath != null)
                    return;

                float x = definition.OriginX;
                float y = definition.OriginY;
                float size = definition.Size;
                Mesh = new Mesh
                {
                    name = "Tactical impact",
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
                Mesh.RecalculateBounds();
                Frames = new Material[definition.FramePaths?.Count ?? 0];
                try
                {
                    for (int index = 0; index < Frames.Length; index++)
                    {
                        Texture texture =
                            assets.GetTexture(definition.FramePaths[index])
                            ?? throw new InvalidOperationException(
                                $"Tactical effect frame is missing: {definition.FramePaths[index]}"
                            );
                        Frames[index] = new Material(shader) { mainTexture = texture };
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            /// <summary>
            /// Loads one model effect into an inactive template.
            /// </summary>
            /// <param name="models">The shared model cache.</param>
            /// <param name="parent">The battle effect hierarchy.</param>
            /// <param name="cancellationToken">Cancels model preparation.</param>
            /// <returns>The template preparation task.</returns>
            public async Task PrepareModelAsync(
                ContentModelCache models,
                Transform parent,
                CancellationToken cancellationToken
            )
            {
                if (_modelPath == null)
                    return;
                _template = new GameObject("Impact model template");
                _template.transform.SetParent(parent, false);
                _template.SetActive(false);
                _template.transform.localScale = Vector3.one * (_size > 0 ? _size : 1);
                _model = await models.InstantiateAsync(
                    _modelPath,
                    _template.transform,
                    cancellationToken
                );
                float longestClip = 0;
                foreach (Transform node in _template.GetComponentsInChildren<Transform>(true))
                    node.gameObject.layer = PresentationLayers.TacticalCombat;
                foreach (
                    UnityEngine.Animation player in _template.GetComponentsInChildren<UnityEngine.Animation>(
                        true
                    )
                )
                foreach (AnimationState clip in player)
                    longestClip = Mathf.Max(longestClip, clip.length);
                DurationSeconds ??= longestClip > 0 ? longestClip : 1;
            }

            /// <summary>
            /// Creates a playable instance of the prepared model effect.
            /// </summary>
            /// <param name="parent">The effect pose owner.</param>
            /// <param name="loop">Whether the model animation repeats.</param>
            /// <returns>The effect hierarchy owned by the displayed instance.</returns>
            public GameObject InstantiateModel(Transform parent, bool loop)
            {
                GameObject instance = UnityEngine.Object.Instantiate(_template, parent, false);
                instance.SetActive(true);
                foreach (
                    UnityEngine.Animation player in instance.GetComponentsInChildren<UnityEngine.Animation>()
                )
                {
                    if (loop)
                        player.wrapMode = WrapMode.Loop;
                    player.Play();
                }
                return instance;
            }

            /// <summary>
            /// Releases this sequence's shared materials and mesh.
            /// </summary>
            public void Dispose()
            {
                _model?.Dispose();
                UnityEngine.Object.Destroy(_template);
                UnityEngine.Object.Destroy(Mesh);
                foreach (Material frame in Frames)
                    UnityEngine.Object.Destroy(frame);
            }
        }

        private sealed class Visual : IDisposable
        {
            private readonly GameObject _root;
            private readonly MeshFilter _impactMesh;
            private readonly MeshRenderer _impactRenderer;
            private readonly MeshFilter _lockMesh;
            private readonly MeshRenderer _lockRenderer;
            private Animation _impact;
            private Animation _lock;
            private GameObject _impactModel;
            private GameObject _lockModel;
            private int _priority;
            private int _frame;
            private float _elapsed;
            private int _lockFlags;
            private bool _lockRegistered;
            private int _lockFrame;
            private float _lockElapsed;
            public bool KeepsModelVisible => _priority == 128 && _frame < 12;

            /// <summary>
            /// Creates one reusable impact billboard.
            /// </summary>
            /// <param name="parent">The isolated battle hierarchy.</param>
            public Visual(Transform parent)
            {
                _root = new GameObject("Impact effects");
                _root.transform.SetParent(parent, false);
                (_impactMesh, _impactRenderer) = CreateBillboard("Impact", _root.transform);
                (_lockMesh, _lockRenderer) = CreateBillboard("Lock", _root.transform);
            }

            /// <summary>
            /// Retains selector ownership while attaching or releasing its shared animation.
            /// </summary>
            /// <param name="kind">The addressed lock animation.</param>
            /// <param name="enabled">Whether that selector is enabled.</param>
            /// <param name="animations">The encounter's authored animation resources.</param>
            public void SetLock(
                TacticalCombatEffectKind kind,
                bool enabled,
                IReadOnlyDictionary<string, Animation> animations
            )
            {
                int selector = kind == TacticalCombatEffectKind.TractorRestraint ? 1 : 2;
                if (enabled && selector == 2 && (_lockFlags & 1) != 0)
                    SetLock(TacticalCombatEffectKind.TractorRestraint, false, animations);
                if (!enabled)
                {
                    _lockFlags &= ~selector;
                    _lock = null;
                    UnityEngine.Object.Destroy(_lockModel);
                    _lockModel = null;
                    _lockRenderer.enabled = false;
                    if (
                        selector == 1 && (_lockFlags & 2) == 0
                        || selector == 2 && (_lockFlags & 1) == 0
                    )
                        _lockRegistered = false;
                }
                else
                {
                    if (selector == (_lockFlags & 3))
                        return;
                    if (!animations.TryGetValue(kind.ToString(), out Animation animation))
                        return;
                    if ((_lockFlags & 3) == 0)
                        _lockRegistered = true;
                    _lockFlags |= selector;
                    _lockFrame = 0;
                    _lockElapsed = 0;
                    _lock = animation;
                    UnityEngine.Object.Destroy(_lockModel);
                    _lockModel = animation.HasModel
                        ? animation.InstantiateModel(_root.transform, loop: true)
                        : null;
                    _lockRenderer.enabled = animation.Frames.Length != 0;
                    if (_lockRenderer.enabled)
                    {
                        _lockMesh.sharedMesh = animation.Mesh;
                        _lockRenderer.sharedMaterial = animation.Frames[0];
                    }
                }
                if (!enabled && selector == 2 && (_lockFlags & 1) != 0)
                    SetLock(TacticalCombatEffectKind.TractorRestraint, true, animations);
            }

            /// <summary>
            /// Preserves selector reattachment order across a model detail transition.
            /// </summary>
            /// <param name="animations">The encounter's authored animation resources.</param>
            public void RestartLocks(IReadOnlyDictionary<string, Animation> animations)
            {
                bool gravity = (_lockFlags & 2) != 0;
                if (gravity)
                    SetLock(TacticalCombatEffectKind.GravityLock, false, animations);
                bool tractor = (_lockFlags & 1) != 0;
                if (tractor)
                    SetLock(TacticalCombatEffectKind.TractorRestraint, false, animations);
                if (gravity)
                    SetLock(TacticalCombatEffectKind.GravityLock, true, animations);
                if (tractor)
                    SetLock(TacticalCombatEffectKind.TractorRestraint, true, animations);
            }

            /// <summary>
            /// Positions the active loop behind the presented capital relative to the camera.
            /// </summary>
            /// <param name="position">The capital's live encounter-local rendering position.</param>
            /// <param name="parent">The encounter's world-coordinate frame.</param>
            /// <param name="camera">The active battle camera.</param>
            public void SetLockPosition(Vector3 position, Transform parent, Camera camera)
            {
                if (!_lockRenderer.enabled && _lockModel == null)
                    return;
                Vector3 towardCamera = (
                    parent.InverseTransformPoint(camera.transform.position) - position
                ).normalized;
                _lockMesh.transform.position = parent.TransformPoint(position - towardCamera);
                if (_lockModel != null)
                    _lockModel.transform.SetPositionAndRotation(
                        _lockMesh.transform.position,
                        parent.rotation
                    );
            }

            /// <summary>
            /// Creates a render-only quad owner without adding a physics collider.
            /// </summary>
            /// <param name="name">The renderer's authored role.</param>
            /// <param name="parent">The effect owner.</param>
            /// <returns>The mesh and renderer pair.</returns>
            private static (MeshFilter, MeshRenderer) CreateBillboard(string name, Transform parent)
            {
                GameObject root = new(name, typeof(MeshFilter), typeof(MeshRenderer));
                root.layer = PresentationLayers.TacticalCombat;
                root.transform.SetParent(parent, false);
                MeshRenderer renderer = root.GetComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.enabled = false;
                return (root.GetComponent<MeshFilter>(), renderer);
            }

            /// <summary>
            /// Applies one impact when its ordering and effect-family rules allow replacement.
            /// </summary>
            /// <param name="animation">The shared authored sequence.</param>
            /// <param name="priority">The effect's precedence and family bits.</param>
            /// <returns>Whether the requested effect replaced the current sequence.</returns>
            public bool Show(Animation animation, int priority)
            {
                if (
                    priority <= _priority
                    || (priority & 0x70) != 0 && (_priority & 0x70) != 0
                    || (priority & 12) != 0 && (_priority & 12) != 0
                )
                    return false;
                _impact = animation;
                _priority = priority;
                _frame = 0;
                _elapsed = 0;
                UnityEngine.Object.Destroy(_impactModel);
                _impactModel = animation.HasModel
                    ? animation.InstantiateModel(_root.transform, loop: false)
                    : null;
                _impactRenderer.enabled = animation.Frames.Length != 0;
                if (_impactRenderer.enabled)
                {
                    _impactMesh.sharedMesh = animation.Mesh;
                    _impactRenderer.sharedMaterial = animation.Frames[0];
                }
                return true;
            }

            /// <summary>
            /// Leaves a newly admitted close-up impact unattached while clearing both lock selectors.
            /// </summary>
            /// <param name="animations">The encounter's authored impact and lock animations.</param>
            public void SuppressInitialImpact(IReadOnlyDictionary<string, Animation> animations)
            {
                _impactRenderer.enabled = false;
                if (_impactModel)
                    _impactModel.SetActive(false);
                SetLock(TacticalCombatEffectKind.TractorRestraint, false, animations);
                SetLock(TacticalCombatEffectKind.GravityLock, false, animations);
            }

            /// <summary>
            /// Advances the frame-driven impact sequence with its independent presentation timer.
            /// </summary>
            /// <param name="seconds">The unscaled frame interval.</param>
            /// <param name="position">The moving effect owner's live encounter-local rendering position.</param>
            /// <param name="isCloseUpPrimary">Whether the category close-up currently owns this participant.</param>
            /// <param name="parent">The encounter's coordinate frame.</param>
            /// <param name="camera">The battle camera.</param>
            /// <param name="animations">The encounter's authored impact and lock animations.</param>
            public void Advance(
                float seconds,
                Vector3 position,
                bool isCloseUpPrimary,
                Transform parent,
                Camera camera,
                IReadOnlyDictionary<string, Animation> animations
            )
            {
                _root.transform.localPosition = position;
                _root.transform.rotation = camera.transform.rotation;
                Vector3 towardCamera = (
                    parent.InverseTransformPoint(camera.transform.position) - position
                ).normalized;
                _impactMesh.transform.position = parent.TransformPoint(position + towardCamera);
                _lockMesh.transform.position = parent.TransformPoint(position - towardCamera);
                if (_lockModel != null)
                    _lockModel.transform.SetPositionAndRotation(
                        _lockMesh.transform.position,
                        parent.rotation
                    );
                if (_impactModel != null)
                    _impactModel.transform.SetPositionAndRotation(
                        _root.transform.position,
                        parent.rotation
                    );
                if (_lockRegistered)
                {
                    _lockElapsed += seconds;
                    if (_lockElapsed > .1f)
                    {
                        if (_lock == null)
                        {
                            SetLock(TacticalCombatEffectKind.TractorRestraint, false, animations);
                            SetLock(TacticalCombatEffectKind.GravityLock, false, animations);
                        }
                        else if (_lock.Frames.Length != 0)
                        {
                            _lockRenderer.sharedMaterial = _lock.Frames[_lockFrame];
                            _lockFrame = (_lockFrame + 1) % _lock.Frames.Length;
                        }
                        _lockElapsed = 0;
                    }
                }
                if (_impact != null)
                {
                    if (
                        (_impactRenderer.enabled || _impactModel && _impactModel.activeSelf)
                        && isCloseUpPrimary
                    )
                    {
                        _priority = 0;
                        _impact = null;
                        _impactRenderer.enabled = false;
                        UnityEngine.Object.Destroy(_impactModel);
                        _impactModel = null;
                        _frame = 0;
                        _lockFlags = 0;
                        return;
                    }
                    _elapsed += seconds;
                    if (_impact.DurationSeconds is { } duration)
                    {
                        if (_elapsed >= duration)
                        {
                            _priority = 0;
                            _impact = null;
                            _impactRenderer.enabled = false;
                            UnityEngine.Object.Destroy(_impactModel);
                            _impactModel = null;
                        }
                        else if (_impact.Frames.Length != 0)
                        {
                            int frame = (int)(_elapsed * _impact.Frames.Length / duration);
                            _impactRenderer.sharedMaterial = _impact.Frames[
                                Math.Min(frame, _impact.Frames.Length - 1)
                            ];
                        }
                        return;
                    }
                    if (_frame >= _impact.Frames.Length)
                    {
                        _priority = 0;
                        _impact = null;
                        _impactRenderer.enabled = false;
                    }
                    else
                    {
                        if (_frame == 0 || _elapsed > .1f)
                        {
                            _impactRenderer.sharedMaterial = _impact.Frames[_frame];
                            _elapsed = 0;
                        }
                        if (_priority == 128 && _frame == 11)
                        {
                            SetLock(TacticalCombatEffectKind.TractorRestraint, false, animations);
                            SetLock(TacticalCombatEffectKind.GravityLock, false, animations);
                        }
                        _frame++;
                    }
                }
            }

            /// <summary>
            /// Releases this unit's reusable render hierarchy.
            /// </summary>
            public void Dispose() => UnityEngine.Object.Destroy(_root);
        }
    }
}
