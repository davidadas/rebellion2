using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Content
{
    /// <summary>
    /// Contains the shared sound banks and the cues loaded for the selected content pack.
    /// </summary>
    [PersistableObject]
    public sealed class SpaceCombatAudio
    {
        public List<TacticalCombatSoundDefinition> Sounds { get; set; } = new();
        public List<TacticalCombatNotificationDefinition> Notifications { get; set; } = new();
    }

    /// <summary>
    /// Provides the sound variants associated with one combat event.
    /// </summary>
    [PersistableObject]
    public sealed class TacticalCombatSoundDefinition
    {
        public string Name { get; set; }
        public TacticalCombatSound? Kind { get; set; }
        public List<TacticalCombatSoundClip> Variants { get; set; } = new();
    }

    /// <summary>
    /// Provides an addressed sound for battle audio playback.
    /// </summary>
    [PersistableObject]
    public sealed class TacticalCombatSoundClip
    {
        public string Path { get; set; }
    }

    /// <summary>
    /// Addresses the ordered playback variants for one tactical notification and optional faction.
    /// An empty variant path records a resource that is unavailable in that faction's sound bank.
    /// </summary>
    [PersistableObject]
    public sealed class TacticalCombatNotificationDefinition
    {
        public int MessageID { get; set; }
        public string FactionInstanceID { get; set; }
        public List<TacticalCombatSoundClip> Variants { get; set; } = new();
    }

    /// <summary>
    /// Identifies a combat sound requested by a weapon, impact, or unit transition.
    /// </summary>
    public enum TacticalCombatSound
    {
        CapitalLaser,
        HeavyWeapon,
        CapitalIon,
        AllianceFighterLaser,
        EmpireFighterLaser,
        FighterIon,
        TractorEngaged,
        TractorReleased,
        TargetLocked,
        SmallExplosion,
        MediumExplosion,
        LargeExplosion,
        HeavyShieldHit,
        LaserShieldHit,
        IonShieldHit,
        HeavyHullHit,
        LaserHullHit,
        IonHullHit,
        Superlaser,
        FighterLaunch,
    }
}
