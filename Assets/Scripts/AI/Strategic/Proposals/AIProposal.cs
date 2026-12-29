using Rebellion.SceneGraph;

namespace Rebellion.AI.Proposals
{
    internal enum AIProposalPriority
    {
        Filler = -1,
        DeferredPlanetaryDefense,
        Optional,
        Mandatory,
        Critical,
        MaintenanceRecovery,
        Recruitment,
    }

    /// <summary>
    /// Base type for an AI proposal that can be scored, selected, and executed.
    /// </summary>
    public abstract class AIProposal
    {
        // Selection State.
        public double Score { get; private set; }
        public bool HasScore { get; private set; }
        internal virtual AIProposalPriority Priority => AIProposalPriority.Optional;

        /// <summary>
        /// Sets the score used by proposal selection.
        /// </summary>
        /// <param name="score">The proposal score.</param>
        public void SetScore(double score)
        {
            Score = score;
            HasScore = true;
        }

        /// <summary>
        /// Returns whether a scene node exists and is owned by the context faction.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="node">The scene node to inspect.</param>
        /// <returns>True when the node is owned by the context faction.</returns>
        protected static bool IsOwnedBy(AITurnContext context, BaseSceneNode node)
        {
            return context?.Faction != null
                && node != null
                && node.GetOwnerInstanceID() == context.Faction.InstanceID;
        }

        /// <summary>
        /// Returns a stable key used to sort otherwise equivalent proposals.
        /// </summary>
        /// <returns>A stable sort key.</returns>
        public abstract string GetSortKey();

        /// <summary>
        /// Returns whether this proposal may be selected.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True if this proposal may be selected.</returns>
        public abstract bool CanSelect(AITurnContext context);

        /// <summary>
        /// Returns whether this proposal may execute against the current game state.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True if this proposal may execute.</returns>
        public abstract bool CanExecute(AITurnContext context);

        /// <summary>
        /// Applies this proposal to the game state.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        public abstract void Execute(AITurnContext context);

        /// <summary>
        /// Applies a proposal immediately after its execution checks succeeded.
        /// </summary>
        /// <param name="context">The unchanged context just validated by the execution phase.</param>
        internal virtual void ExecuteValidated(AITurnContext context)
        {
            Execute(context);
        }
    }
}
