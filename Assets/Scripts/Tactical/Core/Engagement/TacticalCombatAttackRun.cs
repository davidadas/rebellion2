using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Rebellion.Game.Combat;
using Rebellion.Util.Random;
using CueKind = Rebellion.Game.Combat.ActiveBattle.NotificationKind;

namespace Rebellion.Tactical
{
    /// <summary>
    /// Owns the staged approach, survivor selection, and two-minute attack sequence for one fighter group.
    /// </summary>
    public sealed class TacticalCombatAttackRun
    {
        private readonly IRandomNumberProvider _random;
        private readonly Func<float> _commandBudget;
        private readonly int _playerFactionIndex;
        private Action<int, string, CueKind> _networkNotifications;
        private readonly List<CombatUnit> _candidates = new();
        private readonly Dictionary<CombatUnit, Pools> _entryPools = new();
        private bool _transitionPending;
        private bool _approachAnnounced;
        private bool _candidateDecayed;
        private int _progressNotice;
        public TacticalCombatGroup Group { get; }
        public TacticalCombatAttackRunState State { get; private set; } =
            TacticalCombatAttackRunState.Approaching;
        public float RemainingMilliseconds { get; private set; }
        public bool IsInProgress =>
            State
                is TacticalCombatAttackRunState.Approaching
                    or TacticalCombatAttackRunState.Starting
                    or TacticalCombatAttackRunState.Succeeding
                    or TacticalCombatAttackRunState.Failing;
        public event Action<
            TacticalCombatAttackRun,
            TacticalCombatAttackRunState
        > StateChangeRequested;
        public event Action<CombatUnit> UnitDestroyed;
        public event Action<CombatUnit> UnitParticipationChanged;
        public event Action<TacticalCombatAttackRun, int> ProgressChanged;
        public event Action<string, CueKind> VoiceRequested;
        public event Action<TacticalCombatAttackRun> MovieRequested;
        public event Action<TacticalCombatGroup, TacticalCombatOrder> OrderRequested;

        /// <summary>
        /// Routes both factions' existing attack cues through the shared presentation authority.
        /// </summary>
        /// <param name="notifications">The recipient-faction and authored-message sink.</param>
        internal void ConfigureSynchronizedNotifications(
            Action<int, string, CueKind> notifications
        ) => _networkNotifications = notifications;

        /// <summary>
        /// Emits one faction's authored cue without changing the attack's random decisions.
        /// </summary>
        /// <param name="faction">The authored recipient faction index.</param>
        /// <param name="cue">The authored voice cue name.</param>
        /// <param name="kind">The kind of voice playback.</param>
        private void NotifyFaction(int faction, string cue, CueKind kind = CueKind.Voice)
        {
            if (_networkNotifications != null)
                _networkNotifications(faction, cue, kind);
            else if (_playerFactionIndex == faction)
                VoiceRequested?.Invoke(cue, kind);
        }

        /// <summary>
        /// Emits the existing paired command cues for the two recipient factions.
        /// </summary>
        /// <param name="alliance">The Alliance message.</param>
        /// <param name="empire">The Empire message.</param>
        private void NotifyFactions(string alliance, string empire)
        {
            NotifyFaction(0, alliance, CueKind.AttackRunVoice);
            NotifyFaction(1, empire);
        }

        /// <summary>
        /// Restores visible attack progress without advancing or selecting a local outcome.
        /// </summary>
        /// <param name="state">The authoritative attack state.</param>
        /// <param name="remainingMilliseconds">The stored attack countdown.</param>
        internal void ApplySnapshot(TacticalCombatAttackRunState state, float remainingMilliseconds)
        {
            State = state;
            RemainingMilliseconds = remainingMilliseconds;
        }

        /// <summary>
        /// Captures the phase and retained entry pools without advancing the run.
        /// </summary>
        /// <returns>The saved attack run.</returns>
        internal ActiveBattle.AttackRunState CaptureState() =>
            new()
            {
                Phase = State,
                RemainingMilliseconds = RemainingMilliseconds,
                TransitionPending = _transitionPending,
                ApproachAnnounced = _approachAnnounced,
                CandidateDecayed = _candidateDecayed,
                ProgressNotice = _progressNotice,
                EntryPools = _entryPools
                    .Select(pair => new ActiveBattle.AttackRunState.FighterPools
                    {
                        UnitID = pair.Key.InstanceID,
                        Hull = pair.Value.Hull,
                        Shields = pair.Value.Shields,
                    })
                    .ToList(),
            };

        /// <summary>
        /// Restores an attack run without applying its entry or next transition again.
        /// </summary>
        /// <param name="state">The saved attack run.</param>
        /// <param name="getUnit">Resolves entry pool owners in the loaded encounter.</param>
        internal void RestoreState(
            ActiveBattle.AttackRunState state,
            Func<string, CombatUnit> getUnit
        )
        {
            State = state.Phase;
            RemainingMilliseconds = state.RemainingMilliseconds;
            _transitionPending = state.TransitionPending;
            _approachAnnounced = state.ApproachAnnounced;
            _candidateDecayed = state.CandidateDecayed;
            _progressNotice = state.ProgressNotice;
            foreach (ActiveBattle.AttackRunState.FighterPools pools in state.EntryPools)
                _entryPools.Add(getUnit(pools.UnitID), new Pools(pools.Hull, pools.Shields));
        }

        /// <summary>
        /// Creates the attack sequence after an eligible fighter group receives its order.
        /// </summary>
        /// <param name="group">The attacking fighter group.</param>
        /// <param name="random">The battle's attack-selection stream.</param>
        /// <param name="commandBudget">The live fighter command budget.</param>
        /// <param name="playerFactionIndex">The faction whose command notifications are selected.</param>
        public TacticalCombatAttackRun(
            TacticalCombatGroup group,
            IRandomNumberProvider random,
            Func<float> commandBudget,
            int playerFactionIndex
        )
        {
            Group = group ?? throw new ArgumentNullException(nameof(group));
            this._random = random ?? throw new ArgumentNullException(nameof(random));
            this._commandBudget =
                commandBudget ?? throw new ArgumentNullException(nameof(commandBudget));
            if (playerFactionIndex is not 0 and not 1)
                throw new ArgumentOutOfRangeException(nameof(playerFactionIndex));
            _playerFactionIndex = playerFactionIndex;
            if (!group.IsFighterGroup)
                throw new ArgumentException(
                    "An attack run requires a fighter group.",
                    nameof(group)
                );
        }

        /// <summary>
        /// Moves the group's reference point to its attack entry while its fighters remain targetable.
        /// </summary>
        /// <param name="elapsedMilliseconds">The elapsed movement interval.</param>
        /// <param name="battleDepth">The encounter's deployment span.</param>
        public void AdvanceMovement(float elapsedMilliseconds, float battleDepth)
        {
            if (State != TacticalCombatAttackRunState.Approaching || _transitionPending)
                return;
            Vector3 heading = new(-Group.SideLane.Z, 0, Group.SideLane.X);
            Vector3 point = heading * (battleDepth * 0.5f);
            if (!Group.Formation.MoveTowards(point, elapsedMilliseconds, 0.2f, heading))
                RequestState(TacticalCombatAttackRunState.Starting);
        }

        /// <summary>
        /// Advances the selected success or failure sequence and requests its queued conclusion.
        /// </summary>
        /// <param name="elapsedMilliseconds">The elapsed system interval.</param>
        public void Advance(float elapsedMilliseconds)
        {
            AnnounceApproach();
            if (
                _transitionPending
                || State
                    is not TacticalCombatAttackRunState.Succeeding
                        and not TacticalCombatAttackRunState.Failing
            )
                return;
            if (_progressNotice < 9 && RemainingMilliseconds <= 120000 - _progressNotice * 12000)
            {
                int notice = _progressNotice++;
                string cue = GetProgressVoice(notice);
                if (cue != null)
                    NotifyFaction(0, cue, CueKind.AttackRunVoice);
                ProgressChanged?.Invoke(this, notice);
            }
            RemainingMilliseconds -= elapsedMilliseconds;
            if (RemainingMilliseconds <= 0)
            {
                RequestState(
                    State == TacticalCombatAttackRunState.Succeeding
                        ? TacticalCombatAttackRunState.Succeeded
                        : TacticalCombatAttackRunState.Failed
                );
                RemainingMilliseconds = 120000;
            }
        }

        /// <summary>
        /// Applies a queued attack-state transition and its unit participation changes.
        /// </summary>
        /// <param name="state">The requested attack state.</param>
        public void ApplyState(TacticalCombatAttackRunState state)
        {
            TacticalCombatAttackRunState previous = State;
            State = state;
            _transitionPending = false;
            if (state == TacticalCombatAttackRunState.Starting)
            {
                AnnounceApproach();
                _entryPools.Clear();
                foreach (CombatUnit unit in Group.Members)
                {
                    _entryPools.Add(unit, new Pools(unit.Hull, unit.Shields));
                    unit.Status = CombatUnitStatus.AttackingBattleStation;
                    UnitParticipationChanged?.Invoke(unit);
                }
                RemainingMilliseconds = 120000;
                _progressNotice = 0;
                NotifyFactions(
                    GetGroupVoice("DeathStarAttackCommencing"),
                    "DeathStarAttackContinuing"
                );
                SelectSurvivor();
            }
            else if (state == TacticalCombatAttackRunState.Succeeded)
            {
                int count = Group.Members.Count;
                int losses =
                    count > 1
                        ? (count & ~1) < 3
                            ? 1
                            : count >> 1
                        : 0;
                CombatUnit[] members = new CombatUnit[count];
                for (int index = 0; index < count; index++)
                    members[index] = Group.Members[index];
                for (int index = 0; index < members.Length; index++)
                    if (index < losses)
                        UnitDestroyed?.Invoke(members[index]);
                    else
                        Restore(members[index]);
                MovieRequested?.Invoke(this);
                OrderRequested?.Invoke(Group, TacticalCombatOrder.None);
            }
            else if (state == TacticalCombatAttackRunState.Failed)
            {
                NotifyFaction(0, GetGroupVoice("DeathStarAttackFailed"), CueKind.AttackRunVoice);
                MovieRequested?.Invoke(this);
                foreach (CombatUnit member in new List<CombatUnit>(Group.Members))
                    UnitDestroyed?.Invoke(member);
            }
            else if (state == TacticalCombatAttackRunState.Cancelled)
            {
                if (previous != TacticalCombatAttackRunState.Approaching)
                    foreach (CombatUnit unit in Group.Members)
                        Restore(unit);
                OrderRequested?.Invoke(Group, TacticalCombatOrder.Withdraw);
            }
        }

        /// <summary>
        /// Selects attack success through ordered maneuver-loss and torpedo-command checks.
        /// </summary>
        private void SelectSurvivor()
        {
            _candidateDecayed = false;
            _candidates.Clear();
            for (int index = 0; index < Group.Members.Count; index++)
                _candidates.Add(Group.Members[index]);
            int attempts = 0;
            while (_candidates.Count > 0)
            {
                CombatUnit unit = _candidates[0];
                _candidates.RemoveAt(0);
                int maneuver = (int)TacticalCombatMotion.GetManeuverability(unit);
                if (maneuver < _random.NextInt(1, 11))
                {
                    _candidateDecayed = true;
                    int fighters = (int)(unit.Hull / 8);
                    unit.ApplyHullLoss(
                        fighters <= 1 ? 100000 : _random.NextInt(1, fighters + 1) * 8
                    );
                }
                if (unit.Hull > 0)
                {
                    float threshold = (float)(
                        (double)TacticalCombatFireControl.GetTorpedoDamage(unit)
                        + Math.Min(_commandBudget(), 9)
                    );
                    int roll = _random.NextInt(1, 101);
                    if (roll <= (uint)(threshold * 0.5f))
                    {
                        State = TacticalCombatAttackRunState.Succeeding;
                        RemainingMilliseconds = 120000;
                        foreach (CombatUnit member in Group.Members)
                            RestorePools(member);
                        _candidates.Clear();
                        return;
                    }
                }
                if (++attempts > 1000)
                    break;
                if (unit.Hull > 0)
                    _candidates.Insert(0, unit);
            }
            State = TacticalCombatAttackRunState.Failing;
            RemainingMilliseconds = 120000;
            _candidates.Clear();
        }

        /// <summary>
        /// Requests the approach cue once before this helper's first update or attack entry.
        /// </summary>
        private void AnnounceApproach()
        {
            if (_approachAnnounced)
                return;
            _approachAnnounced = true;
            NotifyFactions(GetGroupVoice("DeathStarAttackApproach"), "DeathStarUnderAttack");
        }

        /// <summary>
        /// Gets the fighter group's spoken attack-run cue.
        /// </summary>
        /// <param name="cue">The attack-run action being announced.</param>
        /// <returns>The authored cue name.</returns>
        private string GetGroupVoice(string cue) =>
            TacticalCombatAudio.GetGroupVoiceCue(cue, Group.FighterCategory, fighterGroup: true);

        /// <summary>
        /// Selects a timed Alliance progress cue from the chosen outcome and candidate-loss sequence.
        /// Empire command notifications have no timed progress schedule.
        /// </summary>
        /// <param name="index">The due progress threshold, from zero through eight.</param>
        /// <returns>The progress message, or null for a silent threshold.</returns>
        private string GetProgressVoice(int index)
        {
            bool losses = _candidateDecayed || State == TacticalCombatAttackRunState.Failing;
            return index switch
            {
                0 => "AttackRunAllWingsReportIn",
                1 => losses ? "AttackRunWatchYourBack" : "AttackRunAttackSpeed",
                2 => losses ? "AttackRunStabilizeRearDeflectors" : "AttackRunStayLow",
                3 => losses ? "AttackRunEnemyOnYourTail" : "AttackRunExhaustPortNotVisible",
                4 => losses ? "AttackRunCannotShakePursuer" : "AttackRunExhaustPortLocked",
                5 => losses ? "AttackRunCannotManeuver" : "AttackRunSwitchToTargetingComputer",
                6 => losses ? "AttackRunStayOnTarget" : "AttackRunTargetingComputerLocked",
                7 => State == TacticalCombatAttackRunState.Failing ? "AttackRunPilotHit" : null,
                8 => State == TacticalCombatAttackRunState.Failing ? "AttackRunEject" : null,
                _ => null,
            };
        }

        /// <summary>
        /// Queues a transition while preventing the same phase from issuing duplicate commands.
        /// </summary>
        /// <param name="state">The requested attack state.</param>
        private void RequestState(TacticalCombatAttackRunState state)
        {
            _transitionPending = true;
            StateChangeRequested?.Invoke(this, state);
        }

        /// <summary>
        /// Restores a returning squadron's entry pools and spatial participation.
        /// </summary>
        /// <param name="unit">The returning squadron.</param>
        private void Restore(CombatUnit unit)
        {
            RestorePools(unit);
            unit.Status = CombatUnitStatus.Active;
            UnitParticipationChanged?.Invoke(unit);
        }

        /// <summary>
        /// Restores the hull and shields captured when the squadron entered its attack sequence.
        /// </summary>
        /// <param name="unit">The squadron whose pools are restored.</param>
        private void RestorePools(CombatUnit unit)
        {
            if (_entryPools.TryGetValue(unit, out Pools pools))
                unit.RestorePools(pools.Hull, pools.Shields);
        }

        /// <summary>
        /// Captures the hull and shields hidden during attack-run selection.
        /// </summary>
        private readonly struct Pools
        {
            public float Hull { get; }
            public float Shields { get; }

            /// <summary>
            /// Captures a squadron's attack-entry pools.
            /// </summary>
            /// <param name="hull">The remaining hull.</param>
            /// <param name="shields">The current shields.</param>
            public Pools(float hull, float shields)
            {
                Hull = hull;
                Shields = shields;
            }
        }
    }

    /// <summary>
    /// Owns one battle-station movie's completion acknowledgement and simulation pause.
    /// </summary>
    public sealed class TacticalCombatMovieRequest
    {
        private Action<TacticalCombatMovieRequest> _complete;
        public TacticalCombatAttackRun AttackRun { get; }
        public bool IsComplete => _complete == null;

        /// <summary>
        /// Captures the attack outcome and the pause released when its movie ends.
        /// </summary>
        /// <param name="attackRun">The attack whose terminal state selected the movie.</param>
        /// <param name="complete">Releases this request's simulation pause.</param>
        internal TacticalCombatMovieRequest(
            TacticalCombatAttackRun attackRun,
            Action<TacticalCombatMovieRequest> complete
        )
        {
            AttackRun = attackRun ?? throw new ArgumentNullException(nameof(attackRun));
            _complete = complete ?? throw new ArgumentNullException(nameof(complete));
        }

        /// <summary>
        /// Acknowledges playback completion once, preserving every other pause owner.
        /// </summary>
        public void Complete()
        {
            Action<TacticalCombatMovieRequest> complete = _complete;
            _complete = null;
            complete?.Invoke(this);
        }
    }
}
