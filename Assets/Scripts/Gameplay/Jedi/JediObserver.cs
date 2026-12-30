using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Updates discovery eligibility after campaign results settle.
    /// </summary>
    internal sealed class JediObserver : IResultObserver, IDisposable
    {
        private readonly GameRoot _game;
        private readonly JediCommands _commands;
        private IDisposable _resultSubscription;

        /// <summary>
        /// Connects officer availability changes to the session's discovery schedule.
        /// </summary>
        /// <param name="game">The active game containing the affected officers.</param>
        /// <param name="commands">The discovery operations shared with the tick processor.</param>
        public JediObserver(GameRoot game, JediCommands commands)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        }

        /// <summary>
        /// Observes the results of completed campaign operations.
        /// </summary>
        /// <param name="results">The campaign result bus.</param>
        public void Connect(GameResultBus results)
        {
            if (_resultSubscription != null)
                throw new InvalidOperationException("Jedi observer is already connected.");
            _resultSubscription = (
                results ?? throw new ArgumentNullException(nameof(results))
            ).ObserveAll(ObserveResults);
        }

        /// <summary>
        /// Disconnects from the campaign result bus.
        /// </summary>
        public void Dispose()
        {
            _resultSubscription?.Dispose();
            _resultSubscription = null;
        }

        /// <summary>
        /// Refreshes officers affected by each settled result in publication order.
        /// </summary>
        /// <param name="results">Results after their campaign reactions have settled.</param>
        private void ObserveResults(IReadOnlyList<GameResult> results)
        {
            foreach (GameResult result in results)
            {
                switch (result)
                {
                    case MissionStartedResult started:
                        foreach (Officer officer in started.Participants.OfType<Officer>())
                            _commands.ReconcileForceDiscoveryState(officer, unavailable: true);
                        break;
                    case MissionOfficersReleasedResult release:
                        foreach (Officer officer in release.Officers)
                            _commands.ReconcileForceDiscoveryState(officer);
                        break;
                    case OfficerCaptureStateResult custody:
                        RefreshAffectedOfficers(
                            custody.TargetOfficer,
                            unavailable: custody.IsCaptured
                        );
                        break;
                    case OfficerKilledResult death:
                        RefreshAffectedOfficers(death.TargetOfficer);
                        break;
                    case OfficerRecruitedResult recruitment:
                        RefreshAffectedOfficers(recruitment.Officer);
                        break;
                    case ForceProgressionResult progression:
                        RefreshAffectedOfficers(progression.Officer);
                        break;
                    case OfficerForceEligibilityChangedResult eligibility:
                        RefreshAffectedOfficers(eligibility.Officer);
                        break;
                    case GameObjectEnrouteActiveResult transit:
                        RefreshAffectedOfficers(transit.GameObject, unavailable: transit.IsActive);
                        break;
                    case UnitArrivedResult arrival:
                        RefreshAffectedOfficers(arrival.Unit);
                        break;
                    case UnitPlacedResult placement:
                        RefreshAffectedOfficers(placement.Unit);
                        break;
                    case SceneNodeActivationChangedResult activation:
                        RefreshAffectedOfficers(activation.Node, unavailable: !activation.IsActive);
                        break;
                    case GameObjectCreatedResult creation:
                        RefreshAffectedOfficers(creation.GameObject);
                        break;
                }
            }
        }

        /// <summary>
        /// Updates an officer or the passengers affected by a change to their container.
        /// </summary>
        /// <param name="entity">The officer or container described by a result.</param>
        /// <param name="unavailable">Whether this result stopped discovery at any point in the batch.</param>
        private void RefreshAffectedOfficers(IGameEntity entity, bool unavailable = false)
        {
            if (entity is Officer officer)
                _commands.ReconcileForceDiscoveryState(officer, unavailable);
            else if (entity is ContainerNode container && _game.RegisteredOfficers.Count != 0)
                container.TraverseIncludingDisabled(child =>
                {
                    if (child is Officer passenger)
                        _commands.ReconcileForceDiscoveryState(passenger, unavailable);
                });
        }
    }
}
