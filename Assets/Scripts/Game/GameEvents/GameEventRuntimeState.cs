using System;
using System.Collections.Generic;
using Rebellion.Game.Scripting;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.GameEvents
{
    /// <summary>
    /// Stores the persisted activation history owned by the game-event subsystem.
    /// </summary>
    [PersistableObject]
    public sealed class GameEventRuntimeState
    {
        public Dictionary<string, GameEventState> States { get; set; } =
            new Dictionary<string, GameEventState>(StringComparer.Ordinal);
        public Dictionary<string, int> Variables { get; set; } =
            new Dictionary<string, int>(StringComparer.Ordinal);

        [PersistableMember(Name = "OfficerReservations")]
        private Dictionary<string, EventOfficerReservation> _officerReservations = new Dictionary<
            string,
            EventOfficerReservation
        >(StringComparer.Ordinal);
        private HashSet<string> _reservedOfficerIDs;

        internal IReadOnlyDictionary<string, EventOfficerReservation> OfficerReservations =>
            _officerReservations;
        internal bool HasOfficerReservations => _officerReservations.Count > 0;

        /// <summary>
        /// Replaces the reservation owned by the given event.
        /// </summary>
        /// <param name="eventID">The event owning the reservation.</param>
        /// <param name="reservation">The officers and their release conditions.</param>
        internal void ReserveOfficers(string eventID, EventOfficerReservation reservation)
        {
            _officerReservations[eventID] = reservation;
            _reservedOfficerIDs = null;
        }

        /// <summary>
        /// Removes the reservation owned by the given event.
        /// </summary>
        /// <param name="eventID">The event whose reservation has expired.</param>
        internal void ReleaseOfficerReservation(string eventID)
        {
            if (_officerReservations.Remove(eventID))
                _reservedOfficerIDs = null;
        }

        /// <summary>
        /// Checks whether a story event has reserved this officer from new AI assignments.
        /// </summary>
        /// <param name="officerID">The officer being considered by the AI.</param>
        /// <returns>True when at least one active reservation holds the officer.</returns>
        internal bool IsOfficerReserved(string officerID)
        {
            if (!HasOfficerReservations)
                return false;
            if (_reservedOfficerIDs == null)
            {
                _reservedOfficerIDs = new HashSet<string>(StringComparer.Ordinal);
                foreach (EventOfficerReservation reservation in _officerReservations.Values)
                    _reservedOfficerIDs.UnionWith(reservation.OfficerInstanceIDs);
            }
            return _reservedOfficerIDs.Contains(officerID);
        }

        /// <summary>
        /// Gets state.
        /// </summary>
        /// <param name="eventInstanceID">The event instance id.</param>
        /// <returns>The requested state.</returns>
        public GameEventState GetState(string eventInstanceID)
        {
            if (string.IsNullOrWhiteSpace(eventInstanceID))
                throw new ArgumentException(
                    "Event instance ID is required.",
                    nameof(eventInstanceID)
                );
            if (!States.TryGetValue(eventInstanceID, out GameEventState state))
            {
                state = new GameEventState();
                States.Add(eventInstanceID, state);
            }
            return state;
        }

        /// <summary>
        /// Gets variable.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>The requested variable.</returns>
        public int GetVariable(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Event variable key is required.", nameof(key));
            return Variables.TryGetValue(key, out int value) ? value : 0;
        }

        /// <summary>
        /// Sets variable.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="value">The value.</param>
        public void SetVariable(string key, int value)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Event variable key is required.", nameof(key));
            Variables[key] = value;
        }
    }

    /// <summary>
    /// Records officer IDs and release conditions for one event's AI assignment reservation.
    /// </summary>
    [PersistableObject]
    internal sealed class EventOfficerReservation
    {
        public List<string> OfficerInstanceIDs { get; set; } = new List<string>();
        public List<GameConditional> Until { get; set; } = new List<GameConditional>();
    }
}
