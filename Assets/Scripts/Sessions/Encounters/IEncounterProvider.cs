using System.Threading;
using System.Threading.Tasks;

namespace Rebellion.Modding
{
    /// <summary>
    /// Lets a gameplay mod resolve a single-player encounter without blocking the simulation thread.
    /// </summary>
    public interface IEncounterProvider<in TEncounter, TOutcome>
    {
        /// <summary>
        /// Checks eligibility without starting the encounter or changing game state.
        /// </summary>
        /// <param name="encounter">The detached encounter snapshot.</param>
        /// <returns>True to take this encounter. The first willing provider in load order wins.</returns>
        bool CanResolve(TEncounter encounter);

        /// <summary>
        /// Runs the encounter. Return promptly and await any external work asynchronously.
        /// </summary>
        /// <param name="encounter">The snapshot accepted by CanResolve.</param>
        /// <param name="cancellationToken">Cancelled on user cancellation or campaign teardown.</param>
        /// <returns>The outcome to validate on the simulation thread.</returns>
        Task<TOutcome> ResolveAsync(TEncounter encounter, CancellationToken cancellationToken);
    }
}
