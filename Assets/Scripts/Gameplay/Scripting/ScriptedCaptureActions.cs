using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Resolves scripted capture changes and reconciles affected missions.
    /// </summary>
    internal sealed class ScriptedCaptureActions
    {
        private readonly MissionParticipants _missionParticipants;
        private readonly MovementCommands _movementCommands;

        /// <summary>
        /// Binds the campaign services used by these actions.
        /// </summary>
        /// <param name="missionParticipants">Reconciles mission participants after state changes.</param>
        /// <param name="movementCommands">Returns released prisoners to friendly territory.</param>
        internal ScriptedCaptureActions(
            MissionParticipants missionParticipants,
            MovementCommands movementCommands
        )
        {
            _missionParticipants = missionParticipants;
            _movementCommands = movementCommands;
        }

        /// <summary>
        /// Applies the authored captivity state to every selected officer.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        internal void Execute(SetCaptureStatusAction action, GameActionContext context)
        {
            var (officers, captorFactionID, captorUnit, offMapCustody) = ResolveCapture(
                action,
                context
            );
            ApplyCaptureStatus(
                officers,
                action,
                captorFactionID,
                captorUnit,
                offMapCustody,
                context
            );
        }

        /// <summary>
        /// Resolves the officers and custodian involved in an authored captivity change.
        /// </summary>
        /// <param name="action">The authored captivity change.</param>
        /// <param name="context">The current activation.</param>
        /// <returns>The affected officers and the resolved custodian.</returns>
        private static (
            List<Officer> Officers,
            string CaptorFactionID,
            Officer CaptorUnit,
            OffMapLocation OffMapCustody
        ) ResolveCapture(SetCaptureStatusAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            string captorFactionID = action.CaptorFactionInstanceID;
            Officer captorUnit = null;
            if (!string.IsNullOrWhiteSpace(action.CaptorUnitInstanceID))
            {
                captorUnit = game.GetSceneNodeByInstanceID<Officer>(action.CaptorUnitInstanceID);
                if (
                    !action.IsCaptured
                    || captorUnit?.IsKilled != false
                    || !string.IsNullOrWhiteSpace(captorFactionID)
                    || !string.IsNullOrWhiteSpace(action.CaptorLocationInstanceID)
                )
                    throw new InvalidOperationException(
                        "SetCaptureStatus requires a valid capturing officer as the sole captor."
                    );
                captorFactionID = captorUnit.GetOwnerInstanceID();
            }
            OffMapLocation offMapCustody = null;
            if (!string.IsNullOrWhiteSpace(action.CaptorLocationInstanceID))
            {
                offMapCustody = game.GetSceneNodeByInstanceID<OffMapLocation>(
                    action.CaptorLocationInstanceID
                );
                if (
                    offMapCustody?.IsPrison != false
                    || !action.IsCaptured
                    || action.CanEscape
                    || !string.IsNullOrWhiteSpace(action.CaptorFactionInstanceID)
                )
                    throw new InvalidOperationException(
                        "Off-map capture requires a valid location as the sole captor and CanEscape=false."
                    );
            }
            if (
                action.IsCaptured
                && offMapCustody == null
                && string.IsNullOrWhiteSpace(captorFactionID)
            )
                throw new InvalidOperationException(
                    "SetCaptureStatus requires a faction, unit, or location when capturing officers."
                );
            if (!action.IsCaptured && !string.IsNullOrWhiteSpace(action.CaptorFactionInstanceID))
                throw new InvalidOperationException(
                    "SetCaptureStatus cannot specify CaptorFactionInstanceID when releasing officers."
                );
            IEnumerable<ISceneNode> selectedNodes = action.Selectors.SelectMany(selector =>
                GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
            );
            if (!string.IsNullOrWhiteSpace(action.OfficerInstanceID))
            {
                Officer officer = game.GetSceneNodeByInstanceID<Officer>(
                    action.OfficerInstanceID,
                    includeDisabled: true
                );
                if (officer == null)
                    throw new InvalidOperationException(
                        $"SetCaptureStatus could not resolve officer '{action.OfficerInstanceID}'."
                    );
                selectedNodes = new ISceneNode[] { officer }.Concat(selectedNodes);
            }
            List<ISceneNode> selected = selectedNodes.Distinct().ToList();
            if (selected.Count == 0)
                throw new InvalidOperationException(
                    "SetCaptureStatus requires an officer or at least one matching selector."
                );
            if (selected.Any(node => node is not Officer))
                throw new InvalidOperationException(
                    "SetCaptureStatus selectors may return only officers."
                );
            if (captorUnit != null && selected.Contains(captorUnit))
                throw new InvalidOperationException("An officer cannot take themselves captive.");
            List<Officer> officers = selected.Cast<Officer>().ToList();
            foreach (Officer officer in officers)
            {
                OffMapLocation location = officer.GetParent() as OffMapLocation;
                if (!action.IsCaptured && location is { IsPrison: true })
                    continue;
                if (location != offMapCustody || location != null && officer.Movement != null)
                    throw new InvalidOperationException(
                        "Off-map captures require every officer to have arrived at the holding location."
                    );
            }

            return (officers, captorFactionID, captorUnit, offMapCustody);
        }

        /// <summary>
        /// Applies resolved captivity changes and records the resulting custody and mission changes.
        /// </summary>
        /// <param name="officers">The officers affected by the change.</param>
        /// <param name="action">The desired custody and injury settings.</param>
        /// <param name="captorFactionID">The faction taking custody.</param>
        /// <param name="captorUnit">The officer taking custody, if specified.</param>
        /// <param name="offMapCustody">The off-map custody location, if specified.</param>
        /// <param name="context">The current activation.</param>
        private void ApplyCaptureStatus(
            IReadOnlyList<Officer> officers,
            SetCaptureStatusAction action,
            string captorFactionID,
            Officer captorUnit,
            OffMapLocation offMapCustody,
            GameActionContext context
        )
        {
            GameRoot game = context.Game;
            List<GameResult> results = new List<GameResult>();
            List<Officer> capturedOfficers = new List<Officer>();
            foreach (Officer officer in officers)
            {
                if (action.IsCaptured)
                {
                    if (action.RollCaptureInjury && officer.IsKilled)
                        continue;

                    if (
                        action.RollCaptureInjury
                        && ((IMovable)officer).GetTransitMovement() == null
                        && Mission.ApplyEvasionInjury(
                            officer,
                            captorUnit,
                            officer.GetParentOfType<Planet>(),
                            game,
                            context.Random,
                            results
                        )
                    )
                        continue;

                    if (
                        !officer.TryCapture(
                            captorFactionID,
                            game.Config?.Captive?.EscapeAttemptInterval,
                            game.CurrentTick,
                            context.Random,
                            action.CanEscape
                        )
                    )
                        continue;

                    capturedOfficers.Add(officer);
                }
                else if (officer.GetParent() is OffMapLocation { IsPrison: true })
                {
                    MovementCommands movement =
                        _movementCommands
                        ?? throw new InvalidOperationException(
                            "Movement commands are not configured."
                        );
                    movement.Recovery.TryReturnFromPrison(
                        officer,
                        results,
                        context.Evaluation?.SourceEventInstanceID
                    );
                    continue;
                }
                else
                {
                    officer.ReleaseFromCaptivity();
                }

                results.Add(
                    new OfficerCaptureStateResult
                    {
                        TargetOfficer = officer,
                        IsCaptured = action.IsCaptured,
                        CaptorInstanceID = action.IsCaptured ? captorFactionID : null,
                        CapturingUnit = captorUnit,
                        AllowCustodyWithCapturingUnit = captorUnit != null,
                        ParentAtCapture = action.IsCaptured ? officer.GetParent() : null,
                        Context = (IGameEntity)offMapCustody ?? officer.GetParentOfType<Planet>(),
                        Tick = game.CurrentTick,
                    }
                );
            }
            context.Record(results);
            if (capturedOfficers.Count > 0)
                ReconcileMissionsForCapture(capturedOfficers, context);
        }

        /// <summary>
        /// Reconciles captured participants before the next authored action observes their missions.
        /// </summary>
        /// <param name="officers">The newly captured officers.</param>
        /// <param name="context">The activation receiving interruption results.</param>
        private void ReconcileMissionsForCapture(
            IReadOnlyList<Officer> officers,
            GameActionContext context
        )
        {
            if (_missionParticipants == null)
                return;

            try
            {
                context.Results.AddRange(
                    _missionParticipants
                        .ReconcileMissionsForCapturedOfficers(officers)
                        .Where(result => result != null)
                );
            }
            catch (Exception exception)
            {
                throw new GameActionCommandException(
                    "Failed to reconcile missions for captured officers.",
                    exception
                );
            }
        }
    }
}
