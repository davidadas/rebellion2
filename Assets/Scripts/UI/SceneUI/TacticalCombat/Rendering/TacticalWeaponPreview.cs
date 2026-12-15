using System;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Game.ShipComponents;
using UnityEngine;

namespace Rebellion.Tactical.Rendering
{
    /// <summary>
    /// Plays authored weapon effects in an isolated preview camera using fixed demonstration targets.
    /// </summary>
    public sealed class TacticalWeaponPreview : IDisposable
    {
        private readonly Camera _camera;
        private readonly Transform _rig;
        private readonly TacticalCombatEffects _effects;

        public bool IsPlaying => _effects.IsPlaying;

        /// <summary>
        /// Creates the renderer on the preview camera's layer.
        /// </summary>
        /// <param name="camera">The camera used to frame the preview.</param>
        /// <param name="shader">The shader used for weapon effects.</param>
        public TacticalWeaponPreview(Camera camera, Shader shader)
        {
            _camera = camera;
            _rig = camera.transform.parent;
            _effects = new TacticalCombatEffects(_rig, shader, camera.gameObject.layer);
        }

        /// <summary>
        /// Creates a centered unit-size quad for previewing ship artwork.
        /// </summary>
        /// <returns>The mesh owned by the caller.</returns>
        public static Mesh CreateBillboardMesh() =>
            TacticalCombatEffectAnimation.CreateSpriteQuad("Preview billboard");

        /// <summary>
        /// Finds muzzle transforms on the displayed ship model.
        /// </summary>
        /// <param name="hardpoint">The hardpoint selected for the preview.</param>
        /// <param name="modelRoot">The root of the loaded ship model.</param>
        /// <returns>The available muzzle transforms in authored order.</returns>
        public static Transform[] ResolveMuzzles(Hardpoint hardpoint, Transform modelRoot) =>
            TacticalCombatTurret.ResolveMuzzles(hardpoint, modelRoot);

        /// <summary>
        /// Finds the superlaser muzzle on the station artwork.
        /// </summary>
        /// <param name="stationCenter">The center of the station in world coordinates.</param>
        /// <param name="billboardWidth">The width of the displayed station.</param>
        /// <param name="settings">The station's firing settings.</param>
        /// <returns>The muzzle in world coordinates.</returns>
        public static Vector3 GetSuperlaserMuzzle(
            Vector3 stationCenter,
            float billboardWidth,
            Superlaser settings
        ) => TacticalCombatEffects.GetSuperlaserMuzzle(stationCenter, billboardWidth, settings);

        /// <summary>
        /// Loads the authored effect displayed at the muzzle during a beam preview.
        /// </summary>
        /// <param name="effect">The authored firing effect.</param>
        /// <param name="assets">The active content source.</param>
        /// <param name="models">The model cache for the preview.</param>
        /// <param name="cancellationToken">Cancels preparation if the preview closes.</param>
        /// <returns>The effect preparation task.</returns>
        public Task PrepareFiringEffectAsync(
            CombatEffect effect,
            ContentAssets assets,
            ContentModelCache models,
            CancellationToken cancellationToken
        ) => _effects.PrepareFiringEffectAsync(effect, assets, models, cancellationToken);

        /// <summary>
        /// Displays a volley from the selected weapon bank.
        /// </summary>
        /// <param name="bank">The weapon settings for the preview.</param>
        /// <param name="resolveMuzzle">Finds each muzzle in world coordinates.</param>
        /// <param name="destination">The demonstration target in world coordinates.</param>
        /// <param name="factionIndex">The fallback projectile color index.</param>
        public void ShowVolley(
            WeaponBank bank,
            Func<int, Vector3> resolveMuzzle,
            Vector3 destination,
            int factionIndex
        ) =>
            _effects.ShowVolley(
                bank,
                shot => _rig.InverseTransformPoint(resolveMuzzle(shot)),
                _rig.InverseTransformPoint(destination),
                factionIndex
            );

        /// <summary>
        /// Displays the configured beam between the preview's muzzle and target.
        /// </summary>
        /// <param name="origin">The muzzle in world coordinates.</param>
        /// <param name="destination">The demonstration target in world coordinates.</param>
        /// <param name="appearance">The authored beam color and width.</param>
        /// <param name="muzzleScale">The width of the artwork holding the muzzle.</param>
        public void ShowBeam(
            Vector3 origin,
            Vector3 destination,
            BeamEffect appearance,
            float muzzleScale
        ) =>
            _effects.ShowBeam(
                _rig.InverseTransformPoint(origin),
                _rig.InverseTransformPoint(destination),
                appearance,
                _camera,
                muzzleScale
            );

        /// <summary>
        /// Advances the active effects by the elapsed preview time.
        /// </summary>
        /// <param name="seconds">The elapsed time in seconds.</param>
        public void Advance(float seconds) => _effects.Advance(seconds);

        /// <summary>
        /// Releases the preview's effect objects and rendering resources.
        /// </summary>
        public void Dispose() => _effects.Dispose();
    }
}
