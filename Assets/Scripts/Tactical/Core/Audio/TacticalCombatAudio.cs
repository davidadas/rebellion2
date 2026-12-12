using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Random;
using CueKind = Rebellion.Game.Combat.ActiveBattle.NotificationKind;
using Stopwatch = global::System.Diagnostics.Stopwatch;

namespace Rebellion.Tactical
{
    /// <summary>
    /// Routes typed combat sounds and authored notifications through the encounter's shared scheduler.
    /// Playback handles remain owned by that scheduler instead of a separate duration-based sound queue.
    /// </summary>
    public sealed class TacticalCombatAudio : IDisposable
    {
        private bool _playbackAvailable = true;
        internal event Action<string, CueKind, bool> CueRequested;
        internal event Action<
            TacticalCombatShot,
            int,
            TacticalCombatImpactKind
        > WeaponSoundRequested;
        internal TacticalCombatNotifications Notifications { get; }
        private readonly IReadOnlyList<string> _themeClipPaths;
        public Func<string, bool, ITacticalCombatNotificationPlayback> Playback { get; set; }

        /// <summary>
        /// Selects the explosion size from the captured unit category and complete hull.
        /// </summary>
        /// <returns>The unit's destruction sound.</returns>
        /// <param name="unit">The destroyed unit whose size selects the explosion.</param>
        internal static TacticalCombatSound GetExplosionSound(CombatUnit unit) =>
            unit.IsFighter || !(unit.MaximumHull >= 1100) ? TacticalCombatSound.SmallExplosion
            : unit.MaximumHull <= 2000 ? TacticalCombatSound.MediumExplosion
            : TacticalCombatSound.LargeExplosion;

        /// <summary>
        /// Binds the installed theme data to the audio scheduler created for each battle.
        /// </summary>
        /// <param name="themes">The loaded faction and shared combat themes.</param>
        /// <returns>The factory for a faction's battle audio.</returns>
        public static Func<
            string,
            IRandomNumberProvider,
            Func<bool>,
            TacticalCombatAudio
        > CreateFactory(FactionThemes themes)
        {
            if (themes == null)
                throw new ArgumentNullException(nameof(themes));
            return (factionID, random, isPaused) =>
                new TacticalCombatAudio(
                    themes.GetCombatSounds(factionID),
                    themes.GetCombatVoices(factionID),
                    random,
                    isPaused
                );
        }

        /// <summary>
        /// Captures sound and selected-faction notification banks on the shared battle random stream.
        /// </summary>
        /// <param name="sounds">Shared sound effects and any faction overrides.</param>
        /// <param name="voices">The selected faction's voice lines.</param>
        /// <param name="random">The shared battle random-number stream.</param>
        /// <param name="isPaused">Whether the tactical simulation is currently paused.</param>
        /// <param name="clock">An optional unscaled millisecond clock for replay.</param>
        internal TacticalCombatAudio(
            IEnumerable<TacticalCombatCue> sounds,
            IEnumerable<TacticalCombatCue> voices,
            IRandomNumberProvider random,
            Func<bool> isPaused = null,
            Func<uint> clock = null
        )
        {
            Notifications = new TacticalCombatNotifications(
                sounds,
                voices,
                random,
                clock ?? CreatePresentationClock(),
                isPaused ?? (() => false),
                Play
            );
            _themeClipPaths = Array.AsReadOnly(
                sounds.Concat(voices).SelectMany(cue => cue.Variants).ToArray()
            );
        }

        /// <summary>
        /// Collects the theme and installed weapon clips used by the battle view.
        /// </summary>
        /// <param name="weapons">The installed banks whose clips are needed.</param>
        /// <returns>The clip paths needed by the battle view.</returns>
        internal IEnumerable<string> GetClipPaths(IEnumerable<WeaponBank> weapons) =>
            _themeClipPaths.Concat(
                weapons.SelectMany(weapon =>
                    (weapon.FiringSoundPaths ?? Enumerable.Empty<string>())
                        .Concat(
                            weapon.Projectile?.ShieldImpactSoundPaths ?? Enumerable.Empty<string>()
                        )
                        .Concat(
                            weapon.Projectile?.HullImpactSoundPaths ?? Enumerable.Empty<string>()
                        )
                )
            );

        /// <summary>
        /// Plays each distinct set of clips once for the mounts contributing to a volley.
        /// </summary>
        /// <param name="shot">The discharge and its contributing mounts.</param>
        /// <param name="impact">The contacted surface, or None for the firing sound.</param>
        internal void EnqueueWeaponSounds(
            TacticalCombatShot shot,
            TacticalCombatImpactKind impact = TacticalCombatImpactKind.None
        )
        {
            if (shot.HardpointIndex is int mountedIndex && shot.IsTimedFire)
            {
                if (GetWeaponSoundPaths(shot.MountedWeapon, impact) is { Count: > 0 } clips)
                    Queue(mountedIndex, clips);
                return;
            }

            List<string> first = null;
            List<List<string>> others = null;
            int mountCount = shot.BatteryHardpoints.Count;
            for (int index = 0; index < mountCount; index++)
            {
                if (
                    GetWeaponSoundPaths(shot.GetParticipatingWeapon(index), impact)
                    is not { Count: > 0 } clips
                )
                    continue;
                if (first == null)
                    first = clips;
                else
                {
                    if (
                        first.SequenceEqual(clips)
                        || others?.Exists(other => other.SequenceEqual(clips)) == true
                    )
                        continue;
                    (others ??= new()).Add(clips);
                }
                Queue(index, clips);
            }

            void Queue(int index, List<string> clips)
            {
                WeaponSoundRequested?.Invoke(shot, index, impact);
                Notifications.EnqueueClips(clips);
            }
        }

        /// <summary>
        /// Queues the sound authored for one bank.
        /// </summary>
        /// <param name="weapon">The bank that fired the shot.</param>
        /// <param name="impact">The contacted surface, or None for the firing sound.</param>
        internal void EnqueueWeaponSound(WeaponBank weapon, TacticalCombatImpactKind impact) =>
            Notifications.EnqueueClips(GetWeaponSoundPaths(weapon, impact));

        /// <summary>
        /// Selects the bank's sound for the requested phase.
        /// </summary>
        /// <param name="weapon">The bank that fired the shot.</param>
        /// <param name="impact">The contacted surface, or None for the firing sound.</param>
        /// <returns>The authored variants when available.</returns>
        private static List<string> GetWeaponSoundPaths(
            WeaponBank weapon,
            TacticalCombatImpactKind impact
        ) =>
            impact switch
            {
                TacticalCombatImpactKind.None => weapon?.FiringSoundPaths,
                TacticalCombatImpactKind.Shield => weapon?.Projectile?.ShieldImpactSoundPaths,
                TacticalCombatImpactKind.Hull => weapon?.Projectile?.HullImpactSoundPaths,
                _ => null,
            };

        /// <summary>
        /// Queues a named battle sound.
        /// </summary>
        /// <param name="sound">The battle sound to play.</param>
        /// <param name="loop">Whether eligible playback repeats.</param>
        /// <returns>The queue ID, or zero if the sound was unavailable.</returns>
        internal uint Enqueue(TacticalCombatSound sound, bool loop = false) =>
            EnqueueCue(sound.ToString(), loop: loop);

        /// <summary>
        /// Queues a theme cue and reports the request to listeners.
        /// </summary>
        /// <param name="name">The cue's name in the current battle.</param>
        /// <param name="kind">The notification channel.</param>
        /// <param name="loop">Whether eligible playback repeats.</param>
        /// <returns>The queue ID, or zero if the cue was unavailable.</returns>
        internal uint EnqueueCue(string name, CueKind kind = CueKind.Sound, bool loop = false)
        {
            CueRequested?.Invoke(name, kind, loop);
            return Notifications.Enqueue(name, kind, loop);
        }

        /// <summary>
        /// Finds the cue name spoken by the selected group.
        /// </summary>
        /// <param name="cue">The spoken action.</param>
        /// <param name="category">The group's tactical category.</param>
        /// <param name="fighterGroup">Whether the group consists of fighters.</param>
        /// <returns>The theme cue name.</returns>
        internal static string GetGroupVoiceCue(string cue, int category, bool fighterGroup)
        {
            if (!fighterGroup)
                return $"TaskForce{category + 1}{cue}";
            string color = category switch
            {
                0 => "Red",
                1 => "Blue",
                2 => "Green",
                _ => "Gold",
            };
            return $"{color}Group{cue}";
        }

        /// <summary>
        /// Refreshes owned playbacks and pending notifications using unscaled presentation time.
        /// </summary>
        public void Update() => Notifications.Update();

        /// <summary>
        /// Releases active sounds when playback becomes unavailable and permits future sounds on return.
        /// Pending notifications retain their queue state and continue their normal status updates.
        /// </summary>
        /// <param name="available">Whether this encounter can acquire sound playback.</param>
        public void SetPlaybackAvailable(bool available)
        {
            if (_playbackAvailable == available)
                return;
            _playbackAvailable = available;
            if (!available)
                Notifications.ReleasePlaybacks();
        }

        /// <summary>
        /// Stops the encounter's active notification playbacks and discards pending requests.
        /// </summary>
        public void Dispose()
        {
            Notifications.Dispose();
            Playback = null;
        }

        /// <summary>
        /// Starts an unscaled monotonic millisecond clock for this notification queue.
        /// </summary>
        /// <returns>The provider used for relative pending-message lifetimes.</returns>
        private static Func<uint> CreatePresentationClock()
        {
            Stopwatch clock = Stopwatch.StartNew();
            return () => unchecked((uint)clock.ElapsedMilliseconds);
        }

        /// <summary>
        /// Starts a playback through the presentation owner's provider.
        /// </summary>
        /// <param name="path">The already selected clip address.</param>
        /// <param name="loop">Whether the queue handle must be stopped explicitly.</param>
        /// <returns>The owned playback, or null when audio playback is unavailable.</returns>
        private ITacticalCombatNotificationPlayback Play(string path, bool loop)
        {
            return _playbackAvailable ? Playback?.Invoke(path, loop) : null;
        }
    }

    /// <summary>
    /// Exposes the activity and cancellation of one owned notification playback.
    /// </summary>
    public interface ITacticalCombatNotificationPlayback
    {
        bool IsPlaying { get; }

        /// <summary>
        /// Stops this playback without stopping other application audio.
        /// </summary>
        void Stop();
    }

    /// <summary>
    /// Restores the position of a previously selected audio variant.
    /// </summary>
    internal interface ITacticalCombatNotificationPosition
    {
        int PositionSamples { get; set; }
    }
}
