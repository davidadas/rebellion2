using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Random;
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
        public event Action<int, bool> NotificationRequested;
        internal event Action<string> SoundRequested;
        internal TacticalCombatNotifications Notifications { get; }
        public IReadOnlyList<string> ClipPaths { get; }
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
        /// Selects the original discharge cue for a weapon without an authored sound.
        /// </summary>
        /// <param name="shot">The requested discharge.</param>
        /// <param name="factionIndex">The firing side's authored faction index.</param>
        /// <returns>The cue requested when the discharge is applied.</returns>
        private static TacticalCombatSound GetDefaultFiringSound(
            TacticalCombatShot shot,
            int factionIndex
        ) =>
            shot.Weapon switch
            {
                HardpointWeaponType.LaserCannon when shot.Source.IsFighter => factionIndex == 0
                    ? TacticalCombatSound.AllianceFighterLaser
                    : TacticalCombatSound.EmpireFighterLaser,
                HardpointWeaponType.LaserCannon => TacticalCombatSound.CapitalLaser,
                HardpointWeaponType.IonCannon => shot.Source.IsFighter
                    ? TacticalCombatSound.FighterIon
                    : TacticalCombatSound.CapitalIon,
                _ => TacticalCombatSound.HeavyWeapon,
            };

        /// <summary>
        /// Selects the impact sound family before any resulting component-damage roll.
        /// </summary>
        /// <param name="weapon">The impacting weapon.</param>
        /// <param name="hull">Whether the impact passed through the shields.</param>
        /// <returns>The sound associated with this impact.</returns>
        internal static TacticalCombatSound GetImpactSound(HardpointWeaponType weapon, bool hull) =>
            weapon switch
            {
                HardpointWeaponType.LaserCannon => hull
                    ? TacticalCombatSound.LaserHullHit
                    : TacticalCombatSound.LaserShieldHit,
                HardpointWeaponType.IonCannon => hull
                    ? TacticalCombatSound.IonHullHit
                    : TacticalCombatSound.IonShieldHit,
                _ => hull ? TacticalCombatSound.HeavyHullHit : TacticalCombatSound.HeavyShieldHit,
            };

        /// <summary>
        /// Composes notification scheduling from the battle's explicitly supplied stream and live clocks.
        /// </summary>
        /// <param name="themes">The authoritative themes supplying battle audio.</param>
        /// <param name="random">The shared encounter stream.</param>
        /// <param name="factionInstanceID">The selected spoken notification faction.</param>
        /// <param name="isPaused">The live encounter pause state.</param>
        /// <param name="clock">The optional controlled presentation clock.</param>
        /// <returns>The owned notification service.</returns>
        internal static TacticalCombatAudio Create(
            FactionThemes themes,
            IRandomNumberProvider random,
            string factionInstanceID,
            Func<bool> isPaused,
            Func<uint> clock
        )
        {
            TacticalCombatCue[] cues =
                themes
                    ?.Where(theme =>
                        FactionThemes.IsNeutral(theme.FactionInstanceID)
                        || theme.FactionInstanceID == factionInstanceID
                    )
                    .SelectMany(theme =>
                        theme.SpaceCombat?.Cues ?? Enumerable.Empty<TacticalCombatCue>()
                    )
                    .ToArray()
                ?? Array.Empty<TacticalCombatCue>();
            return new TacticalCombatAudio(cues, random, isPaused, clock);
        }

        /// <summary>
        /// Captures sound and selected-faction notification banks on the shared battle random stream.
        /// </summary>
        /// <param name="cues">The shared and selected faction's battle cues.</param>
        /// <param name="random">The shared battle random-number stream.</param>
        /// <param name="isPaused">Whether the tactical simulation is currently paused.</param>
        /// <param name="clock">An optional unscaled millisecond clock for replay.</param>
        internal TacticalCombatAudio(
            IReadOnlyList<TacticalCombatCue> cues,
            IRandomNumberProvider random,
            Func<bool> isPaused = null,
            Func<uint> clock = null
        )
        {
            Notifications = new TacticalCombatNotifications(
                cues,
                random,
                clock ?? CreatePresentationClock(),
                isPaused ?? (() => false),
                Play
            );
            ClipPaths = Array.AsReadOnly(cues.SelectMany(cue => cue.Variants).ToArray());
        }

        /// <summary>
        /// Queues the sounds named by the installed mounts contributing to this discharge.
        /// </summary>
        /// <param name="shot">The discharged weapon lane and its battery.</param>
        /// <param name="factionIndex">The firing faction used by legacy content.</param>
        internal void EnqueueFiringSound(TacticalCombatShot shot, int factionIndex)
        {
            if (!EnqueueWeaponSounds(shot, impact: false))
                Enqueue(GetDefaultFiringSound(shot, factionIndex));
        }

        /// <summary>
        /// Resolves authored projectile audio for each impact cue in this attack.
        /// </summary>
        /// <param name="shot">The attack reaching its selected target.</param>
        /// <param name="cue">The default impact or destruction cue.</param>
        internal void EnqueueImpactSound(TacticalCombatShot shot, TacticalCombatSound cue)
        {
            if (
                cue is >= TacticalCombatSound.HeavyShieldHit and <= TacticalCombatSound.IonHullHit
                && EnqueueWeaponSounds(shot, impact: true)
            )
                return;
            Enqueue(cue);
        }

        /// <summary>
        /// Queues the distinct sound names attached to the participating weapons or projectiles.
        /// </summary>
        /// <param name="shot">The attack identifying the battery and weapon type.</param>
        /// <param name="impact">Whether to use the projectile's impact sound.</param>
        /// <returns>Whether any sound is explicitly authored.</returns>
        private bool EnqueueWeaponSounds(TacticalCombatShot shot, bool impact)
        {
            if (shot.Mount is { UsesTimedFire: true, Weapon: { } installed })
            {
                string name = impact ? installed.Projectile?.ImpactSound : installed.FiringSound;
                if (string.IsNullOrWhiteSpace(name))
                    return false;
                EnqueueSound(name.Trim());
                return true;
            }
            HashSet<string> sounds = null;
            for (int index = 0; index < shot.BatteryHardpoints.Count; index++)
            {
                WeaponData weapon = shot.GetParticipatingWeapon(index);
                if (weapon == null)
                    continue;

                string name = impact ? weapon.Projectile.ImpactSound : weapon.FiringSound;
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                sounds ??= new(StringComparer.Ordinal);
                name = name.Trim();
                if (sounds.Add(name))
                    EnqueueSound(name);
            }

            return sounds != null;
        }

        /// <summary>
        /// Requests a named effect from the shared sound bank.
        /// </summary>
        /// <param name="name">The authored sound name.</param>
        internal void EnqueueSound(string name)
        {
            if (Notifications.HasSound(name))
            {
                SoundRequested?.Invoke(name);
                Notifications.EnqueueSound(name);
            }
            else if (
                Enum.TryParse(name, out TacticalCombatSound legacy)
                && legacy.ToString() == name
            )
            {
                Enqueue(legacy);
            }
        }

        /// <summary>
        /// Requests an authored typed combat sound as a one-shot notification.
        /// </summary>
        /// <param name="sound">The weapon or unit event requesting sound.</param>
        public void Enqueue(TacticalCombatSound sound)
        {
            EnqueueNotification((int)sound);
        }

        /// <summary>
        /// Requests an authored notification through the selected content bank's shared scheduler.
        /// </summary>
        /// <param name="messageID">The addressed notification.</param>
        /// <param name="loop">Whether playback repeats until its queue handle is stopped.</param>
        /// <returns>The queue handle, or zero when the selected content bank omits this message.</returns>
        public uint EnqueueNotification(int messageID, bool loop = false)
        {
            NotificationRequested?.Invoke(messageID, loop);
            return Notifications.HasMessage(messageID) ? Notifications.Enqueue(messageID, loop) : 0;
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
