using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.AI.Proposals;
using Rebellion.AI.Scorers;

namespace Rebellion.AI.Phases
{
    /// <summary>
    /// Applies proposal scores before selection.
    /// </summary>
    public sealed class AIScoringPhase : IAITurnPhase
    {
        private readonly List<IAIProposalScorer> _proposalScorers;

        /// <summary>
        /// Creates a scoring phase.
        /// </summary>
        public AIScoringPhase()
            : this(
                new IAIProposalScorer[]
                {
                    new AIHeadquartersRelocationProposalScorer(),
                    new AIMissionProposalScorer(),
                    new AIFleetProposalScorer(),
                    new AIProductionProposalScorer(),
                }
            ) { }

        /// <summary>
        /// Creates a scoring phase with the supplied proposal scorers.
        /// </summary>
        /// <param name="proposalScorers">Proposal scorers run by this phase.</param>
        internal AIScoringPhase(IEnumerable<IAIProposalScorer> proposalScorers)
        {
            if (proposalScorers == null)
                throw new ArgumentNullException(nameof(proposalScorers));

            _proposalScorers = proposalScorers.ToList();
            if (_proposalScorers.Any(proposalScorer => proposalScorer == null))
                throw new ArgumentException(
                    "Scorer list cannot contain null entries.",
                    nameof(proposalScorers)
                );
        }

        /// <summary>
        /// Scores proposals stored on the turn context.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        public void Execute(AITurnContext context)
        {
            if (context?.Proposals == null)
                return;

            using var infrastructure = context.BeginInfrastructureScoring();
            foreach (AIProposal proposal in context.Proposals)
                ScoreProposal(context, proposal);
        }

        /// <summary>
        /// Scores one proposal with the first matching scorer.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposal">The proposal to score.</param>
        private void ScoreProposal(AITurnContext context, AIProposal proposal)
        {
            if (proposal == null)
                return;

            if (proposal.HasScore)
                return;

            foreach (IAIProposalScorer proposalScorer in _proposalScorers)
            {
                bool canScore = proposalScorer.CanScore(proposal);
                if (!canScore)
                    continue;

                proposal.SetScore(proposalScorer.Score(context, proposal));
                return;
            }

            throw new InvalidOperationException(
                $"No AI proposal scorer is registered for {proposal.GetType().Name}."
            );
        }
    }
}
