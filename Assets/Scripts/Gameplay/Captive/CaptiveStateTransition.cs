using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Applies shared captive-state transitions independently of their trigger.
    /// </summary>
    internal static class CaptiveStateTransition
    {
        /// <summary>
        /// Finds the capture that still controls each prisoner's placement. Repeated notices from
        /// the same guard preserve the first observation until a release or a change of guard.
        /// </summary>
        /// <param name="results">The ordered results of the encounter.</param>
        /// <returns>Unreleased captures indexed by officer.</returns>
        internal static Dictionary<string, OfficerCaptureChangedResult> GetCurrentCaptures(
            IEnumerable<GameResult> results
        )
        {
            Dictionary<string, OfficerCaptureChangedResult> current = new(StringComparer.Ordinal);
            foreach (GameResult result in results)
            {
                if (
                    result
                    is not OfficerCaptureChangedResult { TargetOfficer: Officer officer } change
                )
                    continue;

                string id = officer.InstanceID;
                if (!change.IsCaptured)
                    current.Remove(id);
                else if (
                    !current.TryGetValue(id, out var prior)
                    || prior.CapturingUnit != change.CapturingUnit
                    || prior.CaptorInstanceID != change.CaptorInstanceID
                )
                    current[id] = change;
            }
            return current;
        }

        /// <summary>
        /// Captures an officer and describes the resulting custody change.
        /// </summary>
        /// <param name="officer">The officer being captured.</param>
        /// <param name="captor">The faction taking custody.</param>
        /// <param name="capturingUnit">The unit responsible for the capture, when present.</param>
        /// <param name="context">The location where the capture occurred.</param>
        /// <param name="game">The current game and capture clock.</param>
        /// <param name="random">The simulation random stream used to arm the escape timer.</param>
        /// <param name="tick">The tick when the capture occurred.</param>
        /// <param name="canEscape">Whether the officer may attempt to escape.</param>
        /// <returns>The capture-state change, or null when the officer cannot be captured.</returns>
        internal static OfficerCaptureChangedResult Capture(
            Officer officer,
            Faction captor,
            ISceneNode capturingUnit,
            Planet context,
            GameRoot game,
            IRandomNumberProvider random,
            int tick,
            bool canEscape = true
        )
        {
            if (
                officer == null
                || captor == null
                || !officer.TryCapture(
                    captor.InstanceID,
                    game.Config?.Captive?.EscapeAttemptInterval,
                    game.CurrentTick,
                    random,
                    canEscape
                )
            )
                return null;

            return new OfficerCaptureChangedResult
            {
                TargetOfficer = officer,
                IsCaptured = true,
                CaptorInstanceID = captor.InstanceID,
                ParentAtCapture = officer.GetParent(),
                CapturingUnit = capturingUnit,
                Context = context,
                Tick = tick,
            };
        }

        /// <summary>
        /// Clears an officer's custody state and describes the release.
        /// </summary>
        /// <param name="officer">The officer being released.</param>
        /// <param name="context">The location where the release occurred.</param>
        /// <param name="tick">The tick when the release occurred.</param>
        /// <param name="captorInstanceId">The faction that held the officer.</param>
        /// <returns>The resulting capture-state change.</returns>
        internal static OfficerCaptureChangedResult Release(
            Officer officer,
            IGameEntity context,
            int tick,
            string captorInstanceId
        )
        {
            officer.ReleaseFromCaptivity();

            return new OfficerCaptureChangedResult
            {
                TargetOfficer = officer,
                IsCaptured = false,
                CaptorInstanceID = captorInstanceId,
                Context = context,
                Tick = tick,
            };
        }
    }
}
