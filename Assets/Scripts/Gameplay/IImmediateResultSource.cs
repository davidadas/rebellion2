using System;
using System.Collections.Generic;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Publishes completed operations outside the current simulation batch.
    /// </summary>
    internal interface IImmediateResultSource
    {
        /// <summary>
        /// Delivers each completed operation to the owning session once.
        /// </summary>
        event Action<IReadOnlyList<GameResult>> ResultsProduced;
    }
}
