using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Applies officer deaths, captures and special forces losses during missions.
    /// </summary>
    internal sealed class MissionCasualties
    {
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;
        private readonly PersonnelCommands _personnelCommands;

        /// <summary>
        /// Applies officer deaths, captures and special forces losses during missions.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="provider">The campaign random number provider.</param>
        /// <param name="personnel">Officer state changes.</param>
        public MissionCasualties(
            GameRoot game,
            IRandomNumberProvider provider,
            PersonnelCommands personnel
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _personnelCommands = personnel ?? throw new ArgumentNullException(nameof(personnel));
        }

        /// <summary>
        /// Applies officer-death results before mission teardown relocates surviving participants.
        /// </summary>
        /// <param name="results">The mission results to apply.</param>
        internal void ApplyOfficerDeaths(IEnumerable<GameResult> results)
        {
            HashSet<Officer> handledOfficers = new HashSet<Officer>();
            foreach (OfficerKilledResult result in results.OfType<OfficerKilledResult>())
            {
                Officer officer = result.TargetOfficer;
                if (officer == null)
                    continue;

                result.ParentAtDeath ??= officer.GetParent();
                if (!officer.IsKilled && handledOfficers.Add(officer))
                    _personnelCommands.MarkOfficerKilled(officer);
            }
        }

        /// <summary>
        /// Marks an officer captured at a planet and records the capture state change.
        /// </summary>
        /// <param name="officer">The officer being captured.</param>
        /// <param name="captorInstanceId">The faction taking the officer captive.</param>
        /// <param name="planet">The planet where the capture occurred.</param>
        /// <param name="results">Collection to append the capture result to.</param>
        /// <param name="capturingUnit">The unit responsible for the capture, when applicable.</param>
        internal void CaptureOfficer(
            Officer officer,
            string captorInstanceId,
            Planet planet,
            List<GameResult> results,
            ISceneNode capturingUnit = null
        )
        {
            if (
                !officer.TryCapture(
                    captorInstanceId,
                    _game.Config?.Captive?.EscapeAttemptInterval,
                    _game.CurrentTick,
                    _provider
                )
            )
                return;

            results.Add(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    ParentAtCapture = officer.GetParent(),
                    CapturingUnit = capturingUnit,
                    Context = planet,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Removes a special-forces unit and records its destruction.
        /// </summary>
        /// <param name="specialForces">The unit to destroy.</param>
        /// <param name="planet">The planet where the unit was destroyed.</param>
        /// <param name="results">Collection to append the destruction result to.</param>
        internal void DestroySpecialForces(
            SpecialForces specialForces,
            Planet planet,
            List<GameResult> results
        )
        {
            _game.DeleteNode(specialForces);
            results.Add(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = specialForces,
                    Context = planet,
                    Reason = UnitDestructionReason.Detection,
                    Tick = _game.CurrentTick,
                }
            );
        }
    }
}
