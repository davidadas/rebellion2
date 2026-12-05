using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Content
{
    /// <summary>
    /// Contains a faction's space combat artwork and cues. Neutral supplies the shared assets.
    /// </summary>
    [PersistableObject]
    public sealed class SpaceCombatTheme
    {
        public string BackgroundImagePath { get; set; }
        public List<TacticalCombatHudImage> Hud { get; set; } = new();
        public Dictionary<string, PlanetBattleAppearance> PlanetAppearances { get; set; } = new();
        public List<TacticalCombatEffectDefinition> Effects { get; set; } = new();
        public List<TacticalCombatCue> Cues { get; set; } = new();
        public string AttackRunSuccessMoviePath { get; set; }
        public string AttackRunFailureMoviePath { get; set; }
    }

    /// <summary>
    /// Associates one semantic tactical image with a content address.
    /// </summary>
    [PersistableObject]
    public sealed class TacticalCombatHudImage
    {
        public string Key { get; set; }
        public string Path { get; set; }
        public string Label { get; set; }
    }

    /// <summary>
    /// Defines one ordered set of clip variants addressed by number, name, or both.
    /// </summary>
    [PersistableObject(Name = "Cue")]
    public sealed class TacticalCombatCue
    {
        public int? MessageID { get; set; }
        public string Name { get; set; }

        /// <summary>
        /// Each entry is one variant slot. An empty path represents intentional silence.
        /// </summary>
        [PersistableCollectionItem(Name = "Clip")]
        public List<string> Variants { get; set; } = new();
    }

    /// <summary>
    /// Identifies stock cues requested by the simulation.
    /// </summary>
    public enum TacticalCombatSound
    {
        CapitalLaser = 0,
        HeavyWeapon = 1,
        CapitalIon = 2,
        AllianceFighterLaser = 3,
        EmpireFighterLaser = 4,
        FighterIon = 5,
        TractorEngaged = 6,
        TractorReleased = 7,
        TargetLocked = 8,
        SmallExplosion = 9,
        MediumExplosion = 10,
        LargeExplosion = 11,
        HeavyShieldHit = 12,
        LaserShieldHit = 13,
        IonShieldHit = 14,
        HeavyHullHit = 17,
        LaserHullHit = 18,
        IonHullHit = 19,
        Superlaser = 20,
        FighterLaunch = 27,
    }

    /// <summary>
    /// Identifies an authored tactical impact animation.
    /// </summary>
    public enum TacticalCombatEffectKind
    {
        ShieldHit,
        HullHit,
        IonShieldHit,
        IonHullHit,
        TorpedoHullHit,
        Destruction,
        TractorRestraint,
        GravityLock,
    }

    /// <summary>
    /// Provides animation frames, drawing size, and the image's normalized anchor.
    /// </summary>
    [PersistableObject(Name = "Effect")]
    public sealed class TacticalCombatEffectDefinition
    {
        [PersistableAttribute]
        public string EffectID { get; set; }

        public List<string> FramePaths { get; set; }
        public string ModelPath { get; set; }
        public float? DurationSeconds { get; set; }
        public float Size { get; set; }
        public float OriginX { get; set; }
        public float OriginY { get; set; }
    }

    /// <summary>
    /// Provides planet scenery and palette-dependent model textures for one planetary appearance.
    /// </summary>
    [PersistableObject]
    public sealed class PlanetBattleAppearance
    {
        public string PlanetImagePath { get; set; }
        public Dictionary<string, string> TextureOverrides { get; set; } = new();
    }
}
