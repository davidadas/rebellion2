using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.UI;
using UnityEngine;
using TacticalCombatEffectKind = global::Rebellion.Content.TacticalCombatEffectKind;

namespace Rebellion.Tactical.Rendering
{
    public sealed partial class TacticalCombatRenderer
        : MonoBehaviour,
            ITacticalCombatArrivalPresentation
    {
        /// <summary>
        /// Updates the tractor lock effect for an ordinary capital ship.
        /// </summary>
        /// <param name="unit">The ship whose tractor sources changed.</param>
        /// <param name="enabled">Whether the ship has an active tractor source.</param>
        private void HandleTractorSourcesChanged(CombatUnit unit, bool enabled)
        {
            if (_showPyro && !unit.IsBattleStation && !unit.IsFighter && !unit.HasGravityWell)
                _impacts.SetLock(unit, TacticalCombatEffectKind.TractorRestraint, enabled);
        }

        /// <summary>
        /// Starts the gravity well effect on the activating capital ship.
        /// </summary>
        /// <param name="unit">The capital ship supplying the gravity well.</param>
        private void HandleGravityWell(CombatUnit unit)
        {
            if (_showPyro && !unit.IsBattleStation && !unit.IsFighter && unit.HasGravityWell)
                _impacts.SetLock(unit, TacticalCombatEffectKind.GravityLock, true);
        }

        /// <summary>
        /// Displays a discharge using the firing faction's authored beam color.
        /// </summary>
        /// <param name="shot">The applied discharge.</param>
        /// <param name="factionIndex">The firing faction's color index.</param>
        public void ShowShot(TacticalCombatShot shot, int factionIndex) =>
            _effects.ShowShot(shot, factionIndex);

        /// <summary>
        /// Advances visual effect timers independently of campaign and tactical simulation ticks.
        /// </summary>
        /// <param name="elapsedSeconds">The unscaled frame interval.</param>
        public void AdvanceEffects(float elapsedSeconds)
        {
            _effects.Advance(elapsedSeconds);
            _impacts.Advance(elapsedSeconds);
        }

        /// <summary>
        /// Displays the animation associated with one applied weapon impact.
        /// </summary>
        /// <param name="unit">The impacted encounter participant.</param>
        /// <param name="weapon">The impacting weapon.</param>
        /// <param name="impact">The affected surface or destruction transition.</param>
        /// <param name="effect">The projectile's authored impact effect.</param>
        public void ShowImpact(
            CombatUnit unit,
            HardpointWeaponType weapon,
            TacticalCombatImpactKind impact,
            CombatEffect effect = null
        )
        {
            if (_showPyro)
                _impacts.ShowImpact(unit, weapon, impact, effect);
        }

        /// <summary>
        /// Begins the capital model's authored destruction sequence.
        /// </summary>
        /// <param name="unit">The destroyed encounter participant.</param>
        public void ShowDestruction(CombatUnit unit)
        {
            if (_showPyro)
                _impacts.ShowDestruction(unit);
        }

        /// <summary>
        /// Fires the station's superlaser from its rendered emitter position.
        /// </summary>
        /// <param name="station">The firing station.</param>
        /// <param name="target">The selected capital ship.</param>
        internal void ShowSuperlaser(CombatUnit station, CombatUnit target)
        {
            if (!_visualsByIndex.TryGetValue(station.Index, out Visual visual))
                return;
            Superlaser settings = (station.Unit as CapitalShip)?.Superlaser;
            if (settings == null)
            {
                float depth = _session.BattleDepth;
                Vector3 stationPosition = visual.StationPosition ?? ToUnity(station.Position);
                Vector3 muzzle = stationPosition + new Vector3(0, depth * 0.11f, -depth * 0.09f);
                _effects.ShowDefaultSuperlaser(muzzle, target, depth);
                return;
            }

            _effects.ShowBeam(
                () =>
                    TacticalCombatEffects.GetSuperlaserMuzzle(
                        visual.Billboard == null
                            ? visual.StationPosition ?? ToUnity(station.Position)
                            : _modelRoot.InverseTransformPoint(visual.Billboard.position),
                        visual.Billboard?.localScale.x ?? 1,
                        settings
                    ),
                target,
                settings.Beam,
                TacticalCombatSession.SuperlaserTravelSeconds,
                _battleCamera,
                visual.Billboard?.localScale.x ?? 1
            );
        }
    }
}
