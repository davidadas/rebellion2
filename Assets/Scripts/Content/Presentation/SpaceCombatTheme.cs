using System.Collections.Generic;
using Rebellion.Game.ShipComponents;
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
        public List<TacticalCombatEffectDefinition> Effects { get; set; } = new();
        public List<TacticalCombatCue> SoundEffects { get; set; } = new();
        public List<TacticalCombatCue> VoiceSet { get; set; } = new();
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
    /// Names a combat sound or voice line and lists its ordered variants.
    /// </summary>
    [PersistableObject(Name = "Cue")]
    public sealed class TacticalCombatCue
    {
        [PersistableAttribute]
        public string Name { get; set; }

        /// <summary>
        /// Each entry is one variant slot. An empty path represents intentional silence.
        /// </summary>
        [PersistableMember(Name = "Paths")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> Variants { get; set; } = new();
    }

    /// <summary>
    /// Identifies stock cues requested by the simulation.
    /// </summary>
    public enum TacticalCombatSound
    {
        TractorEngaged,
        TractorReleased,
        TargetLocked,
        SmallExplosion,
        MediumExplosion,
        LargeExplosion,
        Superlaser,
        FighterLaunch,
        FighterArrival,
        FighterRetreat,
        CapitalShipArrival,
        CapitalShipRetreat,
        EmpireFighterSelection,
        AllianceFighterSelection,
        LargeCapitalShipSelection,
        MediumCapitalShipSelection,
        SmallCapitalShipSelection,
    }

    /// <summary>
    /// Identifies a shared encounter effect.
    /// </summary>
    public enum TacticalCombatEffectKind
    {
        Destruction,
        TractorRestraint,
        GravityLock,
    }

    /// <summary>
    /// Names an effect shared by an encounter theme.
    /// </summary>
    [PersistableObject(Name = "Effect")]
    public sealed class TacticalCombatEffectDefinition : CombatEffect
    {
        [PersistableAttribute]
        public string EffectID { get; set; }
    }
}
