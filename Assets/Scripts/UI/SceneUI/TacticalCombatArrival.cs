using System;
using System.Collections.Generic;
using System.Numerics;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Tactical;

namespace Rebellion.UI
{
    /// <summary>
    /// Presents arrival effects without changing a unit's simulation position.
    /// </summary>
    public interface ITacticalCombatArrivalPresentation
    {
        /// <summary>
        /// Changes whether arrival presentation owns the affected member transforms.
        /// </summary>
        /// <param name="active">Whether arrival is being presented.</param>
        void SetArrivalActive(bool active);

        /// <summary>
        /// Resets a unit's presentation effect before its first arrival transform.
        /// </summary>
        /// <param name="unitIndex">The battle registration identifier.</param>
        void ResetArrival(int unitIndex);

        /// <summary>
        /// Applies one presentation transform.
        /// </summary>
        /// <param name="unitIndex">The battle registration identifier.</param>
        /// <param name="position">The presentation position.</param>
        /// <param name="direction">The presentation direction.</param>
        void SetTransform(int unitIndex, Vector4 position, Vector4 direction);

        /// <summary>
        /// Refreshes a unit's presentation visibility after a transform.
        /// </summary>
        /// <param name="unitIndex">The battle registration identifier.</param>
        void Refresh(int unitIndex);
    }

    /// <summary>
    /// Captures the explicit presentation inputs of one ordered arrival member.
    /// </summary>
    public readonly struct TacticalCombatArrivalMember
    {
        public int UnitIndex { get; }
        public int PresentationOrdinal { get; }
        public CombatSide Side { get; }
        public bool IsFighter { get; }
        public bool IsDocked { get; }
        public Vector4 Position { get; }
        public Vector4 Direction { get; }

        /// <summary>
        /// Captures a unit's registration, authored ordinal, and unmodified transform.
        /// </summary>
        /// <param name="unitIndex">The battle registration identifier.</param>
        /// <param name="presentationOrdinal">The authored presentation type ordinal.</param>
        /// <param name="side">The encounter side containing this member.</param>
        /// <param name="isFighter">Whether this member uses fighter arrival audio.</param>
        /// <param name="isDocked">Whether this member remains aboard a carrier.</param>
        /// <param name="position">The unmodified simulation position.</param>
        /// <param name="direction">The unmodified presentation direction.</param>
        public TacticalCombatArrivalMember(
            int unitIndex,
            int presentationOrdinal,
            CombatSide side,
            bool isFighter,
            bool isDocked,
            Vector4 position,
            Vector4 direction
        )
        {
            UnitIndex = unitIndex;
            PresentationOrdinal = presentationOrdinal;
            Side = side;
            IsFighter = isFighter;
            IsDocked = isDocked;
            Position = position;
            Direction = direction;
        }
    }

    /// <summary>
    /// Applies the entering force's ordered fly-in and arrival sounds on presentation time.
    /// </summary>
    public sealed class TacticalCombatArrival : ITacticalCombatEntry
    {
        private static readonly float[] _distances = { 400, 575, 650, 325 };
        private static readonly float[] _coefficients =
        {
            CalculateCoefficient(400, 0),
            CalculateCoefficient(575, 250),
            CalculateCoefficient(650, 75),
            CalculateCoefficient(325, 275),
        };

        private readonly CombatSide _enteringSide;
        private readonly IReadOnlyList<TacticalCombatArrivalMember> _members;
        private readonly Vector3 _lane;
        private readonly ITacticalCombatArrivalPresentation _presentation;
        private readonly Action<TacticalCombatSound> _requestNotification;
        private bool _initialized;

        public float ElapsedMilliseconds { get; private set; }
        public bool IsComplete { get; private set; }

        /// <summary>
        /// Creates the local fly-in from the battle's ordered display groups.
        /// </summary>
        /// <param name="session">The deployed battle supplying unit positions and notification cues.</param>
        /// <param name="presentation">The renderer that owns the arrival effects.</param>
        /// <param name="getHyperspaceStagger">Selects the unit type's animation variant.</param>
        /// <returns>The local arrival sequence for the battle's entry gate.</returns>
        public static TacticalCombatArrival CreateFor(
            TacticalCombatSession session,
            ITacticalCombatArrivalPresentation presentation,
            Func<CombatUnit, int> getHyperspaceStagger = null
        )
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));

            CombatSide playerSide = session.PlayerSide;
            List<TacticalCombatArrivalMember> members = new();
            foreach (TacticalCombatGroup group in session.Groups)
            {
                if (group.Side != playerSide)
                    continue;
                foreach (CombatUnit unit in group.Members)
                    members.Add(
                        new TacticalCombatArrivalMember(
                            unit.Index,
                            getHyperspaceStagger?.Invoke(unit) ?? 0,
                            unit.Side,
                            unit.IsFighter,
                            unit.Status == CombatUnitStatus.Docked,
                            new Vector4(unit.Position, -1),
                            new Vector4(unit.Heading, -1)
                        )
                    );
            }

            return new TacticalCombatArrival(
                playerSide,
                members,
                session.GetSide(playerSide).Forward,
                presentation,
                sound => session.Audio.Enqueue(sound)
            );
        }

        /// <summary>
        /// Captures an explicitly selected entering side and its ordered presentation members.
        /// </summary>
        /// <param name="enteringSide">The local player's side in this battle.</param>
        /// <param name="members">Members in display-group order, then group member order.</param>
        /// <param name="lane">The entering side's authored display lane.</param>
        /// <param name="presentation">The owner of the affected rendering objects.</param>
        /// <param name="requestNotification">Requests a one-shot authored notification.</param>
        public TacticalCombatArrival(
            CombatSide enteringSide,
            IReadOnlyList<TacticalCombatArrivalMember> members,
            Vector3 lane,
            ITacticalCombatArrivalPresentation presentation,
            Action<TacticalCombatSound> requestNotification
        )
        {
            if (enteringSide is not CombatSide.Attacker and not CombatSide.Defender)
                throw new ArgumentOutOfRangeException(nameof(enteringSide));
            _enteringSide = enteringSide;
            _members = members ?? throw new ArgumentNullException(nameof(members));
            _lane = lane;
            _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
            _requestNotification =
                requestNotification ?? throw new ArgumentNullException(nameof(requestNotification));
        }

        /// <summary>
        /// Presents one unscaled frame, including the final snap before reporting completion.
        /// The caller starts simulation clocks only after this method returns true.
        /// </summary>
        /// <param name="elapsedMilliseconds">The frame's unscaled presentation time.</param>
        /// <returns>Whether the complete arrival interval has elapsed.</returns>
        public bool Advance(float elapsedMilliseconds)
        {
            float delta = (float)((double)elapsedMilliseconds * (double)0.4f);
            if (delta > 200)
                delta = 200;
            _presentation.SetArrivalActive(true);
            if (!_initialized)
                Initialize();

            for (int index = 0; index < _members.Count; index++)
            {
                TacticalCombatArrivalMember member = _members[index];
                if (!Includes(member))
                    continue;
                if (ElapsedMilliseconds == 0 || float.IsNaN(ElapsedMilliseconds))
                    _requestNotification(
                        member.IsFighter
                            ? TacticalCombatSound.FighterArrival
                            : TacticalCombatSound.CapitalShipArrival
                    );
                Present(member, GetAnimatedPosition(member, delta));
            }

            float elapsed = (float)((double)ElapsedMilliseconds + delta);
            ElapsedMilliseconds = elapsed;
            if (elapsed >= 1500)
            {
                for (int index = 0; index < _members.Count; index++)
                {
                    TacticalCombatArrivalMember member = _members[index];
                    if (Includes(member))
                        Present(member, member.Position);
                }
                IsComplete = true;
                _presentation.SetArrivalActive(false);
            }
            return IsComplete;
        }

        /// <summary>
        /// Resets eligible members and carries the most recently selected initial displacement.
        /// </summary>
        private void Initialize()
        {
            _initialized = true;
            ElapsedMilliseconds = 0;
            Vector3 offset = Vector3.Zero;
            for (int index = 0; index < _members.Count; index++)
            {
                TacticalCombatArrivalMember member = _members[index];
                if (!Includes(member))
                    continue;
                int selector = GetSelector(member);
                if (selector < 3)
                    offset = new Vector3(
                        (float)((double)_lane.X * -_distances[selector]),
                        (float)((double)_lane.Y * -_distances[selector]),
                        (float)((double)_lane.Z * -_distances[selector])
                    );
                Vector4 position = member.Position;
                position.X = (float)((double)position.X + offset.X);
                position.Y = (float)((double)position.Y + offset.Y);
                position.Z = (float)((double)position.Z + offset.Z);
                position.W = -1;
                _presentation.ResetArrival(member.UnitIndex);
                Present(member, position);
            }
        }

        /// <summary>
        /// Computes the accelerated z transform without moving the simulation object.
        /// </summary>
        /// <param name="member">The member being presented.</param>
        /// <param name="delta">The already scaled and upper-clamped frame interval.</param>
        /// <returns>The interpolated presentation position.</returns>
        private Vector4 GetAnimatedPosition(TacticalCombatArrivalMember member, float delta)
        {
            float elapsed = (float)((double)ElapsedMilliseconds + delta);
            if (elapsed > 1500)
                elapsed = 1500;
            float seconds = (float)(elapsed * (double)0.001f);
            int selector = GetSelector(member);
            float squaredSeconds = (float)((double)seconds * seconds);
            float product = (float)((double)squaredSeconds * _coefficients[selector]);
            float distance = (float)((double)product - _distances[selector]);
            float displacement = (float)((double)_lane.Z * distance);
            float z = (float)((double)member.Position.Z + displacement);
            if (!(_lane.Z > 0))
            {
                if (!(z > member.Position.Z))
                    z = member.Position.Z;
            }
            else if (member.Position.Z <= z)
                z = member.Position.Z;
            return new Vector4(member.Position.X, member.Position.Y, z, -1);
        }

        /// <summary>
        /// Applies the transform before refreshing presentation state.
        /// </summary>
        /// <param name="member">The ordered member.</param>
        /// <param name="position">The transform to apply.</param>
        private void Present(TacticalCombatArrivalMember member, Vector4 position)
        {
            _presentation.SetTransform(member.UnitIndex, position, member.Direction);
            _presentation.Refresh(member.UnitIndex);
        }

        /// <summary>
        /// Determines whether this member belongs to the entering force and is not docked.
        /// </summary>
        /// <param name="member">The candidate member.</param>
        /// <returns>Whether this member participates in arrival.</returns>
        private bool Includes(TacticalCombatArrivalMember member) =>
            member.Side == _enteringSide && !member.IsDocked;

        /// <summary>
        /// Combines battle registration and authored presentation ordinals.
        /// </summary>
        /// <param name="member">The member whose arrival staggering is required.</param>
        /// <returns>The arrival displacement selector.</returns>
        private static int GetSelector(TacticalCombatArrivalMember member) =>
            unchecked(member.UnitIndex + member.PresentationOrdinal) & 3;

        /// <summary>
        /// Computes one rounded acceleration coefficient from the stored time-scale operand.
        /// </summary>
        /// <param name="distance">The initial displacement magnitude.</param>
        /// <param name="offsetMilliseconds">The staggering offset within the arrival interval.</param>
        /// <returns>The acceleration coefficient.</returns>
        private static float CalculateCoefficient(float distance, float offsetMilliseconds)
        {
            double seconds = (1500.0 - offsetMilliseconds) * (double)0.001f;
            return (float)(distance / (seconds * seconds));
        }
    }
}
