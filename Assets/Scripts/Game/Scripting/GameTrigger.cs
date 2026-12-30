using System;
using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Scripting
{
    /// <summary>
    /// Defines a typed predicate over one concrete kind of simulation result.
    /// </summary>
    [PersistableObject]
    public abstract class GameTrigger
    {
        [PersistableIgnore]
        internal abstract Type ResultType { get; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }

        // Trigger Bindings.
        public List<GameBinding> Bindings { get; set; } = new List<GameBinding>();
    }

    /// <summary>
    /// Identifies how a faction lost its headquarters.
    /// </summary>
    public enum HeadquartersLossOutcome
    {
        Captured,
        Neutralized,
        Destroyed,
    }

    /// <summary>
    /// Selects the participants that qualify a mission result.
    /// </summary>
    [PersistableObject(Name = "Participants")]
    public sealed class MissionParticipantFilter
    {
        [PersistableInlineCollection]
        public List<GameSelector> Selectors { get; set; } = new List<GameSelector>();
    }
}
