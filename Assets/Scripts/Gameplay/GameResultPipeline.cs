using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Preserves ordered gameplay reactions, presentation callbacks, and message delivery.
    /// </summary>
    public sealed class GameResultPipeline
    {
        private int _processingDepth;
        internal bool IsProcessing => _processingDepth > 0;
        private readonly Func<GameResultBus> _getResults;
        private readonly Func<MessageObserver> _getMessageObserver;

        public event Action<IReadOnlyList<GameResult>> ResultsResolved;
        public event Action<
            IReadOnlyList<PlanetaryAssaultCompletedResult>
        > PlanetaryAssaultsResolved;
        public event Action<IReadOnlyList<VictoryResult>> VictoriesResolved;
        public event Action<MessageDeliveredResult> MessageDelivered;
        public event Action<HeadquartersLostResult> HeadquartersLost;
        public event Action<VictoryResult> VictoryDeclared;
        public event Action<BombardmentCompletedResult> BombardmentCompleted;

        /// <summary>
        /// Creates ordered delivery against the current components during in-place replacement.
        /// </summary>
        /// <param name="getResults">Returns the current gameplay result bus.</param>
        /// <param name="getMessageObserver">Returns the current automatic-message observer.</param>
        internal GameResultPipeline(
            Func<GameResultBus> getResults,
            Func<MessageObserver> getMessageObserver
        )
        {
            _getResults = getResults ?? throw new ArgumentNullException(nameof(getResults));
            _getMessageObserver =
                getMessageObserver ?? throw new ArgumentNullException(nameof(getMessageObserver));
        }

        /// <summary>
        /// Resolves domain reactions and then presents the completed result batch to observers.
        /// Per-result logging belongs to the operation that produced the result.
        /// </summary>
        /// <param name="results">Batch of completed changes.</param>
        /// <param name="processMessages">Whether to create faction messages for this batch.</param>
        /// <returns>The initial results followed by every result produced by their reactions.</returns>
        public List<GameResult> ProcessResults(
            IEnumerable<GameResult> results,
            bool processMessages = true
        )
        {
            return ProcessResults(results, processMessages, null);
        }

        /// <summary>
        /// Processes results while allowing the encounter to supply pending command results.
        /// </summary>
        /// <param name="results">The result batch entering this operation.</param>
        /// <param name="processMessages">Whether to create faction messages for this batch.</param>
        /// <param name="collectPending">Drains command-owned facts into the next ordinary reaction wave.</param>
        /// <param name="afterReactions">Applies the producing operation's follow-up effects once its reactions have settled.</param>
        /// <returns>All initial results and reactions in settlement order.</returns>
        internal List<GameResult> ProcessResults(
            IEnumerable<GameResult> results,
            bool processMessages,
            Func<IReadOnlyList<GameResult>> collectPending,
            Func<IReadOnlyList<GameResult>, List<GameResult>> afterReactions = null
        )
        {
            _processingDepth++;
            try
            {
                return ProcessResultsCore(results, processMessages, collectPending, afterReactions);
            }
            finally
            {
                _processingDepth--;
            }
        }

        /// <summary>
        /// Resolves and presents results inside the active publication boundary.
        /// </summary>
        /// <param name="results">The completed facts.</param>
        /// <param name="processMessages">Whether to release message reactions.</param>
        /// <param name="collectPending">Drains commands caused by the current combat encounter.</param>
        /// <param name="afterReactions">Applies the producing operation's follow-up effects.</param>
        /// <returns>The settled results.</returns>
        private List<GameResult> ProcessResultsCore(
            IEnumerable<GameResult> results,
            bool processMessages,
            Func<IReadOnlyList<GameResult>> collectPending,
            Func<IReadOnlyList<GameResult>, List<GameResult>> afterReactions
        )
        {
            List<GameResult> resolvedResults = _getResults()
                .Publish(results, collectPending, afterReactions);
            if (resolvedResults.Count > 0)
                ResultsResolved?.Invoke(resolvedResults);
            List<PlanetaryAssaultCompletedResult> assaultResults = resolvedResults
                .OfType<PlanetaryAssaultCompletedResult>()
                .ToList();
            if (assaultResults.Count > 0)
                PlanetaryAssaultsResolved?.Invoke(assaultResults);

            List<VictoryResult> victoryResults = resolvedResults.OfType<VictoryResult>().ToList();
            if (victoryResults.Count > 0)
                VictoriesResolved?.Invoke(victoryResults);

            if (processMessages)
                ProcessMessageReactions(resolvedResults);

            foreach (
                HeadquartersLostResult headquarters in resolvedResults.OfType<HeadquartersLostResult>()
            )
                HeadquartersLost?.Invoke(headquarters);

            foreach (VictoryResult victory in resolvedResults.OfType<VictoryResult>())
                VictoryDeclared?.Invoke(victory);
            return resolvedResults;
        }

        /// <summary>
        /// Delivers messages and drains any result reactions that request additional messages.
        /// </summary>
        /// <param name="resolvedResults">The already-processed results to extend in place.</param>
        public void ProcessMessageReactions(List<GameResult> resolvedResults) =>
            ProcessMessageReactions(resolvedResults, null);

        /// <summary>
        /// Releases the messages restored with a battle and the newly settled consequences.
        /// </summary>
        /// <param name="resolvedResults">The settled facts to extend with delivery reactions.</param>
        /// <param name="deferred">The deliveries that were waiting when the battle was saved.</param>
        internal void ProcessMessageReactions(
            List<GameResult> resolvedResults,
            IReadOnlyList<ActiveBattle.DeferredMessage> deferred
        )
        {
            _processingDepth++;
            try
            {
                ProcessMessageReactionsCore(resolvedResults, deferred);
            }
            finally
            {
                _processingDepth--;
            }
        }

        /// <summary>
        /// Delivers callbacks inside the active publication boundary.
        /// </summary>
        /// <param name="resolvedResults">The completed facts to deliver.</param>
        /// <param name="deferred">The deliveries that were waiting when the battle was saved.</param>
        private void ProcessMessageReactionsCore(
            List<GameResult> resolvedResults,
            IReadOnlyList<ActiveBattle.DeferredMessage> deferred
        )
        {
            HashSet<MessageDeliveredResult> notifiedDeliveries = new();
            List<GameResult> pendingMessageResults = new List<GameResult>(resolvedResults);
            while (pendingMessageResults.Count > 0 || deferred?.Count > 0)
            {
                NotifyMessageDeliveries(pendingMessageResults, notifiedDeliveries);
                List<GameResult> deliveredResults = _getMessageObserver()
                    .ProcessResults(pendingMessageResults, deferred);
                deferred = null;
                if (deliveredResults.Count == 0)
                    return;
                List<GameResult> deliveryReactions = _getResults().Publish(deliveredResults);
                resolvedResults.AddRange(deliveryReactions);
                pendingMessageResults = deliveryReactions;
            }
        }

        /// <summary>
        /// Releases each newly settled message delivery to presentation exactly once.
        /// </summary>
        /// <param name="results">The settled result wave containing completed deliveries.</param>
        /// <param name="notifiedDeliveries">Deliveries already released during this message boundary.</param>
        private void NotifyMessageDeliveries(
            IEnumerable<GameResult> results,
            ISet<MessageDeliveredResult> notifiedDeliveries
        )
        {
            foreach (
                MessageDeliveredResult delivery in (
                    results ?? Enumerable.Empty<GameResult>()
                ).OfType<MessageDeliveredResult>()
            )
            {
                if (notifiedDeliveries.Add(delivery))
                    MessageDelivered?.Invoke(delivery);
            }
        }

        /// <summary>
        /// Routes results emitted by an immediate command.
        /// </summary>
        /// <param name="results">The results emitted by the command.</param>
        public void ProcessImmediate(IReadOnlyList<GameResult> results)
        {
            _processingDepth++;
            try
            {
                ProcessImmediateCore(results);
            }
            finally
            {
                _processingDepth--;
            }
        }

        /// <summary>
        /// Delivers callbacks inside the active publication boundary.
        /// </summary>
        /// <param name="results">The completed facts to deliver.</param>
        private void ProcessImmediateCore(IReadOnlyList<GameResult> results)
        {
            List<GameResult> resolvedResults = ProcessResults(results);
            foreach (
                BombardmentCompletedResult result in resolvedResults.OfType<BombardmentCompletedResult>()
            )
                BombardmentCompleted?.Invoke(result);
        }
    }
}
