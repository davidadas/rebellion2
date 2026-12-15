using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Util.Random;
using CueKind = Rebellion.Game.Combat.ActiveBattle.NotificationKind;

namespace Rebellion.Tactical
{
    /// <summary>
    /// Schedules tactical effects and spoken notifications in their shared ordered queue.
    /// Variant selection uses the battle stream before each capacity check; playback activity,
    /// pending lifetimes, and simulation pause are resolved through their owning boundaries.
    /// </summary>
    internal sealed class TacticalCombatNotifications : IDisposable
    {
        private const int _effectPlaybackLimit = 5;
        private const uint _voiceLifetimeMilliseconds = 8000;
        private const uint _effectLifetimeMilliseconds = 225;
        private const uint _attackRunLifetimeMilliseconds = 3000;
        private const int _pausedLifetimeShift = 2;
        private static readonly IReadOnlyList<string> _silentVoice = new string[] { null };
        private readonly Dictionary<string, IReadOnlyList<string>> _sounds = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, IReadOnlyList<string>> _voices = new(
            StringComparer.Ordinal
        );
        private readonly LinkedList<Notification> _active = new();
        private readonly LinkedList<Notification> _pending = new();
        private readonly IRandomNumberProvider _random;
        private readonly Func<uint> _clock;
        private readonly Func<bool> _isPaused;
        private readonly Func<string, bool, ITacticalCombatNotificationPlayback> _play;
        private uint _nextQueueID = 1;
        private uint _activeIDSeed = 1;
        private uint _pendingIDSeed = 1;
        private bool _disposed;
        private ActiveBattle.NotificationQueue _loadedQueue;

        public bool Enabled { get; set; } = true;
        internal IEnumerable<string> ClipPaths =>
            _sounds.Values.Concat(_voices.Values).SelectMany(paths => paths);

        /// <summary>
        /// Captures the selected faction's authored message bank and live playback boundaries.
        /// </summary>
        /// <param name="sounds">Shared and faction-specific sound effects.</param>
        /// <param name="voices">The selected faction's voice lines.</param>
        /// <param name="random">The battle's shared random-number stream.</param>
        /// <param name="clock">The unscaled presentation clock in unsigned milliseconds.</param>
        /// <param name="isPaused">Whether tactical simulation is currently paused.</param>
        /// <param name="play">Starts an owned playback, or returns null when playback fails.</param>
        public TacticalCombatNotifications(
            IEnumerable<TacticalCombatCue> sounds,
            IEnumerable<TacticalCombatCue> voices,
            IRandomNumberProvider random,
            Func<uint> clock,
            Func<bool> isPaused,
            Func<string, bool, ITacticalCombatNotificationPlayback> play
        )
        {
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _isPaused = isPaused ?? throw new ArgumentNullException(nameof(isPaused));
            _play = play ?? throw new ArgumentNullException(nameof(play));
            LoadCues(_sounds, sounds, allowSilence: false);
            LoadCues(_voices, voices, allowSilence: true);
        }

        /// <summary>
        /// Uses the firing ship's authored variants for an existing battle sound.
        /// </summary>
        /// <param name="sound">The sound requested by the simulation.</param>
        /// <param name="paths">The authored paths, or an empty list for silence.</param>
        internal void SetSound(TacticalCombatSound sound, IReadOnlyList<string> paths)
        {
            string name = sound.ToString();
            if (paths.Count == 0)
                _sounds.Remove(name);
            else
                _sounds[name] = paths;
        }

        /// <summary>
        /// Indexes the cue paths by their authored names.
        /// </summary>
        /// <param name="bank">The destination cue index.</param>
        /// <param name="cues">The cue definitions to index.</param>
        /// <param name="allowSilence">Whether an empty variant may produce silence.</param>
        private static void LoadCues(
            Dictionary<string, IReadOnlyList<string>> bank,
            IEnumerable<TacticalCombatCue> cues,
            bool allowSilence
        )
        {
            foreach (TacticalCombatCue cue in cues)
            {
                string name = cue?.Name?.Trim();
                if (string.IsNullOrEmpty(name) || cue.Variants is not { Count: > 0 })
                    throw new InvalidDataException(
                        "A tactical cue needs a name and at least one variant."
                    );
                if (!allowSilence && cue.Variants.Exists(string.IsNullOrWhiteSpace))
                    throw new InvalidDataException(
                        $"The tactical sound '{name}' requires a path for every clip."
                    );
                if (!bank.TryAdd(name, cue.Variants))
                    throw new InvalidDataException($"The tactical cue '{name}' is declared twice.");
            }
        }

        /// <summary>
        /// Queues a named sound or voice line from the encounter's loaded content.
        /// </summary>
        /// <param name="name">The cue's name in the current battle.</param>
        /// <param name="kind">The notification channel.</param>
        /// <param name="loop">Whether eligible playback repeats.</param>
        /// <returns>The queue ID, or zero if no cue was accepted.</returns>
        internal uint Enqueue(string name, CueKind kind = CueKind.Sound, bool loop = false)
        {
            IReadOnlyList<string> paths = FindClips(name, kind);
            return paths == null ? 0 : Enqueue(name, kind, paths, loop);
        }

        /// <summary>
        /// Queues the clip paths authored directly on a weapon or projectile.
        /// </summary>
        /// <param name="paths">The ordered paths from which playback selects a clip.</param>
        /// <returns>The queue ID, or zero if no clips were accepted.</returns>
        internal uint EnqueueClips(IReadOnlyList<string> paths) =>
            paths is { Count: > 0 } ? Enqueue(null, CueKind.Sound, paths, loop: false) : 0;

        /// <summary>
        /// Starts or queues a notification with the supplied variants.
        /// </summary>
        /// <param name="name">The theme cue name, when authored.</param>
        /// <param name="kind">The notification channel.</param>
        /// <param name="paths">The ordered paths from which playback selects a clip.</param>
        /// <param name="loop">Whether eligible playback repeats.</param>
        /// <returns>The queue ID, or zero if the request was not scheduled.</returns>
        private uint Enqueue(string name, CueKind kind, IReadOnlyList<string> paths, bool loop)
        {
            ThrowIfDisposed();
            ResumePlayback();
            uint timestamp = _clock();
            uint queueID = _nextQueueID = unchecked(_nextQueueID + 1);
            if (!Enabled)
                return 0;

            Notification record = new(queueID, name, kind, paths, timestamp, loop);
            Update();
            if (TryStart(record))
            {
                if (Find(_active, record.QueueID) != null)
                    return 0;
                Insert(_active, record, ref _activeIDSeed);
                return record.QueueID;
            }
            if (loop)
                return 0;
            Insert(_pending, record, ref _pendingIDSeed);
            return record.QueueID;
        }

        /// <summary>
        /// Removes finished active playbacks, then starts or expires pending requests in queue-ID order.
        /// Active cleanup continues while notification scheduling is disabled.
        /// </summary>
        public void Update()
        {
            ThrowIfDisposed();
            ResumePlayback();
            LinkedListNode<Notification> node = _active.First;
            while (node != null)
            {
                LinkedListNode<Notification> next = node.Next;
                Notification record = node.Value;
                record.Started = record.Playback?.IsPlaying == true;
                if (!record.Started)
                    Remove(_active, record.QueueID);
                node = next;
            }
            if (!Enabled)
                return;

            Span<int> counts = stackalloc int[]
            {
                CountActive(CueKind.Sound),
                CountActive(CueKind.Voice),
                CountActive(CueKind.AttackRunVoice),
            };
            uint now = _clock();
            node = _pending.First;
            while (node != null)
            {
                LinkedListNode<Notification> next = node.Next;
                Notification record = node.Value;
                CueKind kind = record.Kind;
                uint lifetime = GetPendingLifetime(kind);
                if (kind == CueKind.Voice && _isPaused())
                    lifetime <<= _pausedLifetimeShift;
                if (unchecked(now - record.Created) > lifetime)
                    _pending.Remove(node);
                else if (counts[(int)kind] < GetActiveLimit(kind))
                {
                    _pending.Remove(node);
                    if (TryStart(record))
                    {
                        counts[(int)kind]++;
                        Insert(_active, record, ref _activeIDSeed);
                    }
                }
                node = next;
            }
        }

        /// <summary>
        /// Captures notification queues with timestamps relative to their presentation clock.
        /// </summary>
        /// <returns>The notification state to rebind when the loaded view is ready.</returns>
        internal ActiveBattle.NotificationQueue CaptureState()
        {
            uint now = _clock();
            ActiveBattle.NotificationQueue state = new()
            {
                Enabled = Enabled,
                NextID = _nextQueueID,
                ActiveIDSeed = _activeIDSeed,
                PendingIDSeed = _pendingIDSeed,
            };
            foreach (Notification notification in _active)
                state.Active.Add(SaveNotification(notification, now));
            foreach (Notification notification in _pending)
                state.Pending.Add(SaveNotification(notification, now));
            return state;
        }

        /// <summary>
        /// Defers playback rebinding until the first notification operation of the loaded view.
        /// </summary>
        /// <param name="state">The saved notification queues.</param>
        internal void RestoreState(ActiveBattle.NotificationQueue state)
        {
            _loadedQueue = state;
            Enabled = state.Enabled;
            _nextQueueID = state.NextID;
            _activeIDSeed = state.ActiveIDSeed;
            _pendingIDSeed = state.PendingIDSeed;
        }

        /// <summary>
        /// Copies one queue entry without selecting an audio variant.
        /// </summary>
        /// <param name="notification">The current notification.</param>
        /// <param name="now">The current clock sample.</param>
        /// <returns>The cue and any active playback position.</returns>
        private static ActiveBattle.NotificationState SaveNotification(
            Notification notification,
            uint now
        ) =>
            new()
            {
                QueueID = notification.QueueID,
                CueName = notification.Name,
                Kind = notification.Kind,
                ClipPaths = notification.Name == null ? new List<string>(notification.Paths) : null,
                AgeMilliseconds = unchecked(now - notification.Created),
                Loop = notification.Loop,
                VariantIndex = notification.VariantIndex,
                PlaybackSample =
                    notification.Playback?.IsPlaying == true
                        ? (
                            notification.Playback as ITacticalCombatNotificationPosition
                        )?.PositionSamples
                            ?? 0
                        : null,
            };

        /// <summary>
        /// Restores existing cue handles without advancing the shared random stream.
        /// </summary>
        private void ResumePlayback()
        {
            if (_loadedQueue == null)
                return;

            ActiveBattle.NotificationQueue state = _loadedQueue;
            _loadedQueue = null;
            uint now = _clock();
            foreach (ActiveBattle.NotificationState active in state.Active)
            {
                Notification notification = RestoreNotification(active, now);
                if (notification == null)
                    continue;
                if (active.PlaybackSample is int sample)
                {
                    string clip = notification.Paths[active.VariantIndex];
                    notification.Started = true;
                    notification.Playback = string.IsNullOrEmpty(clip)
                        ? null
                        : _play(clip, notification.Loop);
                    if (notification.Playback is ITacticalCombatNotificationPosition position)
                        position.PositionSamples = sample;
                }
                _active.AddLast(notification);
            }
            foreach (ActiveBattle.NotificationState pending in state.Pending)
                if (RestoreNotification(pending, now) is Notification notification)
                    _pending.AddLast(notification);
        }

        /// <summary>
        /// Resolves a stored bank and aligns its age with the loaded view's clock.
        /// </summary>
        /// <param name="state">The saved notification.</param>
        /// <param name="now">The loaded presentation clock sample.</param>
        /// <returns>The restored queue entry.</returns>
        private Notification RestoreNotification(ActiveBattle.NotificationState state, uint now)
        {
            IReadOnlyList<string> paths =
                state.CueName == null ? state.ClipPaths : FindClips(state.CueName, state.Kind);
            if (paths == null || (uint)state.VariantIndex >= (uint)paths.Count)
                return null;

            return new Notification(
                state.QueueID,
                state.CueName,
                state.Kind,
                paths,
                unchecked(now - state.AgeMilliseconds),
                state.Loop
            )
            {
                VariantIndex = state.VariantIndex,
            };
        }

        /// <summary>
        /// Resolves a named cue in the requested channel.
        /// </summary>
        /// <param name="name">The cue's name in the current battle.</param>
        /// <param name="kind">The notification channel.</param>
        /// <returns>The clip variants, or null if the cue is absent.</returns>
        private IReadOnlyList<string> FindClips(string name, CueKind kind)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;
            if (kind == CueKind.Sound)
                return _sounds.GetValueOrDefault(name);
            return _voices.GetValueOrDefault(name) ?? (_voices.Count == 0 ? null : _silentVoice);
        }

        /// <summary>
        /// Reports whether an owned active record remains started after its latest playback refresh.
        /// </summary>
        /// <param name="queueID">The active queue identity held by a playback consumer.</param>
        /// <returns>Whether the active record exists and retains its started state.</returns>
        public bool IsActive(uint queueID)
        {
            ThrowIfDisposed();
            return Find(_active, queueID)?.Value.Started == true;
        }

        /// <summary>
        /// Stops and removes an active queue handle; pending handles are unaffected.
        /// </summary>
        /// <param name="queueID">The active playback to stop.</param>
        public void Stop(uint queueID)
        {
            ThrowIfDisposed();
            Notification record = Find(_active, queueID)?.Value;
            if (record == null)
                return;
            record.Playback?.Stop();
            Remove(_active, record.QueueID);
        }

        /// <summary>
        /// Releases active playback resources while retaining their records for the next status refresh.
        /// Pending requests, scheduling eligibility, and queue handles remain unchanged.
        /// </summary>
        public void ReleasePlaybacks()
        {
            ThrowIfDisposed();
            foreach (Notification record in _active)
            {
                record.Playback?.Stop();
                record.Playback = null;
            }
        }

        /// <summary>
        /// Stops every active owned playback before discarding pending requests.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            while (_active.First != null)
                Stop(_active.First.Value.QueueID);
            _pending.Clear();
            _disposed = true;
        }

        /// <summary>
        /// Selects an ordered variant before checking the notification's active group capacity.
        /// A failed wave start still owns an active record until the next cleanup sweep.
        /// </summary>
        /// <param name="record">The queued notification to prepare.</param>
        /// <returns>Whether a playback start was attempted.</returns>
        private bool TryStart(Notification record)
        {
            IReadOnlyList<string> variants = record.Paths;
            int index = variants.Count > 1 ? _random.NextInt(0, variants.Count) : 0;
            string clip = variants[index];
            CueKind kind = record.Kind;
            if (CountActive(kind) >= GetActiveLimit(kind))
            {
                record.Started = false;
                return false;
            }
            if (record.Started)
                return false;
            record.Started = true;
            record.VariantIndex = index;
            record.Playback = string.IsNullOrEmpty(clip) ? null : _play(clip, record.Loop);
            return true;
        }

        /// <summary>
        /// Counts currently linked active records in one authored message group.
        /// </summary>
        /// <param name="kind">The kind of playback to count.</param>
        /// <returns>The linked record count, including starts awaiting their first status refresh.</returns>
        private int CountActive(CueKind kind)
        {
            int count = 0;
            foreach (Notification record in _active)
                if (record.Kind == kind)
                    count++;
            return count;
        }

        /// <summary>
        /// Gets the simultaneous playback limit for a channel.
        /// </summary>
        /// <param name="kind">The notification channel.</param>
        /// <returns>The maximum number of active playbacks.</returns>
        private static int GetActiveLimit(CueKind kind) =>
            kind == CueKind.Sound ? _effectPlaybackLimit : 1;

        /// <summary>
        /// Gets the default time a cue may wait for playback.
        /// </summary>
        /// <param name="kind">The notification channel.</param>
        /// <returns>The wait limit in milliseconds.</returns>
        private static uint GetPendingLifetime(CueKind kind) =>
            kind switch
            {
                CueKind.Sound => _effectLifetimeMilliseconds,
                CueKind.Voice => _voiceLifetimeMilliseconds,
                CueKind.AttackRunVoice => _attackRunLifetimeMilliseconds,
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };

        /// <summary>
        /// Links a record in ascending unsigned queue-ID order and advances its owning ID seed.
        /// </summary>
        /// <param name="records">The active or pending owner.</param>
        /// <param name="record">The record to link.</param>
        /// <param name="seed">The owner's next assignable identifier.</param>
        private static void Insert(
            LinkedList<Notification> records,
            Notification record,
            ref uint seed
        )
        {
            if (record.QueueID == 0)
            {
                record.QueueID = seed;
                seed = unchecked(seed + 1);
            }
            else if (seed <= record.QueueID)
                seed = unchecked(record.QueueID + 1);
            LinkedListNode<Notification> previous = records.Last;
            while (previous != null && previous.Value.QueueID > record.QueueID)
                previous = previous.Previous;
            if (previous == null)
                records.AddFirst(record);
            else
                records.AddAfter(previous, record);
        }

        /// <summary>
        /// Resolves the first linked record with an active or pending queue identifier.
        /// </summary>
        /// <param name="records">The owning ordered queue.</param>
        /// <param name="queueID">The identifier to find.</param>
        /// <returns>The matching node, or null when the identifier is absent.</returns>
        private static LinkedListNode<Notification> Find(
            LinkedList<Notification> records,
            uint queueID
        )
        {
            for (LinkedListNode<Notification> node = records.First; node != null; node = node.Next)
                if (node.Value.QueueID == queueID)
                    return node;
            return null;
        }

        /// <summary>
        /// Removes a linked record without stopping an already finished playback.
        /// </summary>
        /// <param name="records">The record owner.</param>
        /// <param name="queueID">The identifier to unlink.</param>
        private static void Remove(LinkedList<Notification> records, uint queueID)
        {
            LinkedListNode<Notification> node = Find(records, queueID);
            if (node != null)
                records.Remove(node);
        }

        /// <summary>
        /// Rejects calls after the encounter releases notification ownership.
        /// </summary>
        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(TacticalCombatNotifications));
        }

        private sealed class Notification
        {
            public uint QueueID { get; set; }
            public string Name { get; }
            public CueKind Kind { get; }
            public IReadOnlyList<string> Paths { get; }
            public uint Created { get; }
            public bool Loop { get; }
            public bool Started { get; set; }
            public int VariantIndex { get; set; }
            public ITacticalCombatNotificationPlayback Playback { get; set; }

            /// <summary>
            /// Captures a sound or voice request at enqueue time.
            /// </summary>
            /// <param name="queueID">The assigned queue ID.</param>
            /// <param name="name">The theme cue name, when available.</param>
            /// <param name="kind">The notification channel.</param>
            /// <param name="paths">The ordered paths from which playback selects a clip.</param>
            /// <param name="created">The presentation clock sample at enqueue.</param>
            /// <param name="loop">Whether eligible playback repeats.</param>
            public Notification(
                uint queueID,
                string name,
                CueKind kind,
                IReadOnlyList<string> paths,
                uint created,
                bool loop
            )
            {
                QueueID = queueID;
                Name = name;
                Kind = kind;
                Paths = paths;
                Created = created;
                Loop = loop;
            }
        }
    }
}
