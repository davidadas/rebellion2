using System;
using System.Linq;
using System.Xml.Linq;
using System.Xml.Schema;

/// <summary>
/// Resolves short descriptions for blocks selected in the event inspector.
/// </summary>
internal static class EventScriptDescriptions
{
    /// <summary>
    /// Reads the schema's help text or supplies a description of the built-in block.
    /// </summary>
    /// <param name="node">The selected block.</param>
    /// <param name="field">The block's declaration in its owning slot.</param>
    /// <returns>The block description, or null when none is available.</returns>
    internal static string Describe(XElement node, EventScriptField field) =>
        Documentation(field?.Annotation)
        ?? Documentation(field?.Type?.Annotation)
        ?? BlockDescription(node.Name.LocalName, field?.Type?.Name);

    /// <summary>
    /// Explains a value in the context of its block, preferring the schema author's documentation.
    /// </summary>
    /// <param name="owner">The block containing the field.</param>
    /// <param name="field">The selected field declaration.</param>
    /// <returns>The field guidance, when available.</returns>
    internal static string DescribeField(XElement owner, EventScriptField field) =>
        Documentation(field.Annotation)
        ?? Documentation(field.Type.Annotation)
        ?? (owner.Name.LocalName, field.Name) switch
        {
            ("SendMessage", "Subject") => "The heading the recipient sees in the message list.",
            ("SendMessage", "Body") =>
                "The message starts with this text. Use {subject}, {relatedSubject}, {location}, or {faction} to insert their names.",
            ("Section", "Text") =>
                "Appended exactly as written when this paragraph's conditions pass. Include a leading space or line break if needed.",
            ("SendMessage", "RecipientFactionInstanceID") =>
                "The faction that receives this message.",
            ("SendMessage", "RecipientFactionBinding") =>
                "Use a faction identified by the running event as the recipient.",
            ("SendMessage", "SubjectInstanceID" or "SubjectBinding") =>
                "The object the message is about. Its name supplies {subject} in the text.",
            ("SendMessage", "RelatedSubjectInstanceID" or "RelatedSubjectBinding") =>
                "The second object in the message. Its name supplies {relatedSubject} in the text.",
            ("SendMessage", "LocationInstanceID" or "LocationBinding") =>
                "The planet named by {location}. If omitted, the game uses the subject's planet when available.",
            ("SendMessage", "ShowSubjectImage") =>
                "Use the subject officer's portrait when no overlay image is set.",
            ("SendMessage", "Type") =>
                "The category used for this message in the recipient's message list.",
            ("BackgroundImage", "Path") => "The image behind the message text.",
            ("BackgroundImage", "Key") =>
                "Choose a background from the receiving faction's message artwork.",
            ("BackgroundImage", "Binding") =>
                "Use an image path supplied by the event when it runs.",
            ("BackgroundAudio", "Binding") => "The event supplies the sound file when it runs.",
            ("OverlayImage", "Path") => "The image drawn over the message background.",
            ("BackgroundAudio", "Path") =>
                "The sound played in the background when the message opens.",
            ("OfficerVoice", "Path") => "The voice clip played when the message opens.",
            ("OfficerVoice", "Preset") => "Use a voice line from the message subject's voice set.",
            ("AdvisorNotification", "Preset") =>
                "Use the receiving faction's advisor announcement for this kind of message. Expand Droid or Protocol to customize it.",
            ("Droid" or "Protocol", "Animation") =>
                "The animation name in the receiving faction's advisor artwork.",
            ("Droid" or "Protocol", "AnimationPath") =>
                "The folder that holds the animation frames, starting with frame-000.",
            ("Droid" or "Protocol", "FrameCount") =>
                "How many frames to play from that animation, starting at frame zero.",
            ("Droid" or "Protocol", "Audio") =>
                "A clip name under the receiving faction's advisor audio folder.",
            ("Droid" or "Protocol", "AudioPath") =>
                "The sound file to play with this advisor animation.",
            ("Droid" or "Protocol", "DelayBeforeSeconds") =>
                "How long to wait before this part of the announcement begins, in seconds.",
            ("Protocol", "RequiresAnnouncementsEnabled") =>
                "Only play this part if the player has advisor announcements enabled.",
            ("Droid", "RequiresAnnouncementsEnabled") =>
                "This setting only controls protocol announcements. The droid still plays.",
            (_, "AudioPath") => "The content path of the sound to play.",
            (_, "As") when field.Type.Name == "BindingNameType" =>
                "Name this value so other blocks in the event can use it.",
            _ when field.Type.Name == "BindingNameType" =>
                "Use the named value supplied by this event when it runs.",
            _ => null,
        };

    /// <summary>
    /// Reads plain text from a schema documentation annotation.
    /// </summary>
    /// <param name="annotation">An optional annotation on the element or type.</param>
    /// <returns>The documented behavior, or null when the annotation has no text.</returns>
    private static string Documentation(XmlSchemaAnnotation annotation)
    {
        if (annotation == null)
            return null;
        string text = string.Join(
            " ",
            annotation
                .Items.OfType<XmlSchemaDocumentation>()
                .Where(entry => entry.Markup != null)
                .SelectMany(entry => entry.Markup)
                .Where(node => node != null)
                .SelectMany(node =>
                    node.InnerText.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                )
        );
        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// Explains what playing an event with this built-in block does.
    /// </summary>
    /// <param name="name">The element's serialized name.</param>
    /// <param name="type">The declaration's schema type.</param>
    /// <returns>The block description, or null for a block with no built-in description.</returns>
    private static string BlockDescription(string name, string type) =>
        (name, type) switch
        {
            ("GameEvent", _) =>
                "Choose what makes the event check its conditions and run its actions.",
            ("Schedule", _) => "Choose when the event can start and whether it can repeat.",
            ("At", _) => "The event can run once, starting at the campaign tick you choose.",
            ("RandomDelay", _) =>
                "Picks a random tick between the limits you set. The event can run once, starting at that tick.",
            ("Every", _) =>
                "Lets the event repeat after the same wait each time. You can set a different wait before the first run.",
            ("RandomInterval", _) =>
                "Chooses a random wait within your range before the first run and each repeat.",
            ("After", _) => "Waits for the chosen event to run, then applies the delay you set.",
            ("AfterAll", _) =>
                "Waits until all the listed events have run. The delay starts from the latest run.",
            ("AfterAny", _) =>
                "Waits until at least one listed event has run, then applies the delay you set.",
            ("Event", _) => "Choose one event that this schedule should watch.",
            ("Events", _) => "Choose the events this schedule should wait for.",
            ("ForEach", _) =>
                "Gives each selected target its own timer so the event can run and stop separately for each one.",
            ("Until", _) =>
                "Ends this schedule or releases the reserved officers once all of these conditions are met.",

            ("Triggers", _) =>
                "Any trigger here can start the event. Its conditions decide whether the actions run.",
            ("PlanetOwnershipChanged", _) =>
                "Checks this event when a planet changes hands. You can choose whose takeover to watch for.",
            ("PlanetStatChanged", _) =>
                "Checks this event when a planet's value changes, such as its energy or a faction's support.",
            ("BlockadeChanged", _) =>
                "Checks this event when a blockade starts or is lifted. You can watch for either change.",
            ("PlanetUprisingStarted", _) =>
                "Checks this event when a planet rises up. You can choose which faction started the uprising.",
            ("PlanetUprisingEnded", _) => "Checks this event when an uprising ends on a planet.",
            ("IntelligenceRevealed", _) =>
                "Checks this event when a faction gains intel. Choose a faction or a specific piece of intel to watch for.",
            ("MaintenanceRequired", _) =>
                "Checks this event when a faction falls short on maintenance.",
            ("HeadquartersLost", _) =>
                "Checks this event when a faction's headquarters is captured, neutralized, or destroyed.",
            ("ResearchAdvanced", _) =>
                "Checks this event when a faction's research advances. You can watch for a specific technology.",
            ("MissionStarted", _) =>
                "Checks this event when a mission starts. A team sent to a distant target is still on its way.",
            ("MissionCompleted", _) =>
                "Checks this event when a mission ends. You can choose an outcome or require someone to have taken part.",
            ("Participants", _) =>
                "Matches a mission when at least one participant fits any of the rules here.",
            ("OfficerCaptureChanged", _) =>
                "Checks this event when an officer is taken prisoner or released. You can choose which change to watch for.",
            ("OfficerKilled", _) =>
                "Checks this event when an officer dies. You can choose a specific officer.",
            ("OfficerInjuryChanged", _) =>
                "Checks this event when an officer is injured or fully recovers. Recovery has severity zero.",
            ("OfficerRecruited", _) =>
                "Checks this event when an officer is recruited. You can watch for a specific recruit.",
            ("ForceRankChanged", _) =>
                "Checks this event when training or experience changes an officer's Force rank label. Gains within one rank are ignored.",
            ("OfficerCommandChanged", _) =>
                "Checks this event when an officer takes or leaves a post. Context identifies the affected fleet or planet.",
            ("OfficerRankChanged", _) =>
                "Checks this event when an officer takes, changes or leaves a command. Choose None for the new rank to watch for relief from command.",
            ("HasOfficerRank", _) =>
                "Checks the officer's current command rank. None means the officer has no command.",
            ("ForceDiscoveryChanged", _) =>
                "Checks this event when an officer starts searching for Force users or a Force user is discovered.",
            ("UnitOwnershipChanged", _) =>
                "Checks this event when a unit changes factions. You can choose the old or new owner.",
            ("UnitQueuedForProduction", _) =>
                "Checks this event when a unit enters a production queue.",
            ("UnitDestroyed", _) =>
                "Checks this event when a unit is destroyed. You can watch for a cause such as sabotage.",
            ("UnitArrived", _) =>
                "Checks this event when a unit finishes traveling. You can choose where it must arrive.",
            ("SpaceCombatCompleted", _) =>
                "Checks this event after a space battle. You can watch for a particular winner.",
            ("BombardmentCompleted", _) =>
                "Checks this event after bombardment. You can watch for whether the planet was destroyed.",
            ("PlanetaryAssaultCompleted", _) =>
                "Checks this event after a planetary assault. You can watch for success, failure, or shields blocking the assault.",
            ("DuelCompleted", _) =>
                "Checks this event after a duel. You can choose which officers must take part.",
            ("ManufacturingQueueEmptied", _) =>
                "Checks this event when a production queue becomes empty.",
            ("ManufacturingOrderPlaced", _) =>
                "Checks this event when a manufacturing order is placed. Location is the intended destination.",

            ("Bind", "TriggerArgumentBindingType") =>
                "Gives something from the trigger a name so you can use it in later blocks.",
            ("Bindings", "TriggerArgumentBindingsType") =>
                "Name details from the trigger, such as which unit arrived, so other blocks can use them.",
            ("Bind", _) => "Gives a number, unit, or other value a name you can use in this event.",
            ("Bindings", _) =>
                "Set up values for the conditions and actions to use each time the event is checked.",
            ("RollInteger", _) =>
                "Picks a random whole number. Both the lowest and highest values can be picked.",
            ("RollDouble", _) =>
                "Picks a random decimal at or above the minimum and below the maximum.",
            ("SkillRating" or "OfficerRating", _) =>
                "Looks up the officer's current rating in the skill you choose.",
            ("OfficerForce", _) => "Looks up the officer's current Force rank.",
            ("PlanetStat", _) => "Looks up the value you choose on a particular planet.",
            ("SelectionCount", _) =>
                "Counts each selected item once, even if several rules select the same item.",

            ("Conditionals", _) => "Every condition in this group must be met to continue.",
            ("All", _) => "Passes only when every condition in this group is met.",
            ("Any", _) => "Passes when one or more conditions in this group are met.",
            ("Not", _) => "Passes only when none of the conditions in this group are met.",
            ("Xor", _) => "Passes only when exactly one condition in this group is met.",
            ("TickCount", _) => "Checks the current campaign tick against the number you choose.",
            ("HasEventActivated", _) =>
                "Checks whether the chosen event has already run at least once.",
            ("IsEventComplete", _) =>
                "Checks whether the chosen event has finished and can no longer run.",
            ("EvaluateEventVariable", _) =>
                "Checks a saved event number. Use it to test a counter or track a story milestone.",
            ("EvaluateBinding", _) =>
                "Compares a named value from this event with a value you enter or another named value.",
            ("BindingIncludesUnit", _) =>
                "Checks whether the chosen unit is in a group you named earlier.",
            ("IsOwned", _) =>
                "Checks whether a planet has an owner. Choose a faction to check for that owner specifically.",
            ("RollAgainstPopularSupport", _) =>
                "Uses a faction's current support on the planet as the chance of this check passing.",
            ("IsAtLocation", _) =>
                "Checks whether a unit is at the chosen place, including inside a ship or fleet there.",
            ("HasParent", _) =>
                "Checks what holds the unit directly. A fighter aboard a ship is checked against that ship.",
            ("ShareParent", _) =>
                "Checks whether all the units are directly in the same place, ship, or fleet.",
            ("ShareAncestor", _) =>
                "Checks whether all the units are part of the same larger location, such as the same planet.",
            ("AreOnOpposingFactions", _) => "Checks whether the two units have different owners.",
            ("IsActive", _) => "Checks whether the chosen object is currently in play.",
            ("IsOnMission", _) => "Checks whether the unit is assigned to a mission right now.",
            ("IsInTransit", _) => "Checks whether the unit is on its way to a destination.",
            ("IsCaptured", _) =>
                "Checks whether the officer is being held prisoner. Choose a faction to check who is holding them.",
            ("IsKilled", _) => "Checks whether the chosen officer has died.",
            ("IsInjured", _) => "Checks whether the chosen officer is currently injured.",
            ("IsForceEligible", _) =>
                "Checks whether the officer can use and develop Force abilities.",
            ("HasForceRank", _) =>
                "Checks the officer's current Force rank against the rank you choose.",
            ("HasBuildingType", _) =>
                "Checks whether the planet has a completed building of the type you choose.",

            ("Actions", _) => "Runs the actions in this list from top to bottom.",
            ("If", _) =>
                "Runs Then when all conditions are met. Add Else to give the event something to do when a condition fails.",
            ("Else", _) => "Runs these actions when a condition in the If block fails.",
            ("RollOutcome", _) =>
                "Picks one outcome whose conditions are met. Higher weights make an outcome more likely.",
            ("Outcome", _) => "Sets the odds and actions for one possible outcome.",
            ("Outcomes", _) => "Choose which outcomes the event can roll for.",
            ("RollChance", _) =>
                "Rolls once at the odds you set. The actions run if the roll succeeds.",
            ("PerformSkillCheck", _) =>
                "Uses an officer's skill to roll for success, then runs the matching success or failure actions.",
            ("OnSuccess", _) => "Runs these actions when the skill check succeeds.",
            ("OnFailure", _) => "Runs these actions when the skill check fails.",
            ("SetEventVariable", _) =>
                "Changes a saved number that any event can read. Use it to count something or remember what happened in the story.",
            ("RevealToFaction", _) =>
                "Gives the chosen faction up-to-date intel about a planet or selected objects.",
            ("SendMessage", _) => "Sends a campaign message to the faction you choose.",
            ("ChangeEnergyCapacity", _) =>
                "Adds or removes energy capacity on the selected planets.",
            ("ChangeRawResourceNodes", _) =>
                "Adds or removes raw resource sites on the selected planets.",
            ("ChangePopularSupport", _) =>
                "Raises or lowers a faction's support on the selected planets.",
            ("SetPopularSupport", _) =>
                "Sets a faction's support to the percentage you choose on the selected planets.",
            ("DamagePlanetResources", _) =>
                "Uses the odds you set to knock out raw resource sites and energy capacity.",
            ("DestroyUnits", _) =>
                "Permanently removes the selected units. Anything aboard a selected unit is destroyed too.",
            ("ChangeOwner", _) => "Hands the selected planets or units over to another faction.",
            ("PlaceUnits", _) =>
                "Puts existing or newly created units at a destination right away.",
            ("SendUnits", _) =>
                "Orders units to travel to a destination using the usual travel time.",
            ("CreateOffMapLocation", _) => "Creates a named place outside the campaign map.",
            ("EscortCaptives", _) =>
                "Moves an officer and the prisoners at their off-map location to the destination.",
            ("SetNodeState", _) =>
                "Takes an object out of play or brings it back. Inactive objects are kept in the save.",
            ("SetCaptureStatus", _) => "Takes the chosen officers prisoner or releases them.",
            ("ChangeOfficerRating", _) =>
                "Raises or lowers one skill rating for the selected officers.",
            ("ApplyOfficerTrait", _) => "Gives the selected officers the trait you choose.",
            ("RemoveOfficerTrait", _) =>
                "Takes away a trait that this event gave the selected officers.",
            ("ReserveOfficers", _) =>
                "Keeps the AI from assigning these officers until the release conditions are met.",
            ("IncreaseForceRank", _) =>
                "Advances the selected officers toward a higher Force rank.",
            ("SetForceSensitive", _) =>
                "Gives an officer the potential to develop Force abilities.",
            ("SetForceEligible", _) =>
                "Lets a Force-sensitive officer start developing and using Force abilities.",
            ("ApplyOfficerInjury", _) =>
                "Injures the chosen officer. The injury's severity is rolled from your range.",
            ("TriggerDuel", _) =>
                "Starts a duel between the chosen officers or special-forces units.",
            ("PlayVideo", _) => "Plays the video you choose on the campaign screen.",
            ("SetOfficerImages", _) => "Changes the artwork the game shows for an officer.",
            ("SetOfficerVoiceSet", _) =>
                "Changes the voice clips an officer uses for moments such as receiving an order or arriving.",
            ("SetDisplayName", _) => "Changes the name players see for the selected objects.",
            ("SetDisplayStatus", _) =>
                "Adds or replaces the status text shown with the selected objects.",
            ("ClearDisplayStatus", _) =>
                "Clears the extra status text shown with the selected objects.",

            ("SelectPlanets", _) =>
                "Finds planets by owner, sector, or the specific planet you choose.",
            ("SelectPlanetSectors", _) =>
                "Finds a sector you choose or sectors in the Core or Outer Rim.",
            ("SelectOfficers", _) =>
                "Finds officers by faction, location, or whether they are being held prisoner.",
            ("SelectSpecialForces", _) => "Finds special-forces units by faction or location.",
            ("SelectMissions", _) => "Finds missions by faction or planet.",
            ("SelectFleets", _) => "Finds fleets by faction or planet.",
            ("SelectCapitalShips", _) =>
                "Finds capital ships by type, location, owner, or build status.",
            ("SelectStarfighters", _) =>
                "Finds starfighters by type, location, owner, or build status.",
            ("SelectRegiments", _) => "Finds regiments by type, location, owner, or build status.",
            ("SelectBuildings", _) => "Finds buildings by type, location, owner, or build status.",
            ("SelectManufacturingOrders", _) =>
                "Finds queued construction orders by planet, faction, or what is being built.",
            ("From", _) => "Combines the choices below in order and keeps each result only once.",
            ("SelectRandom", _) =>
                "Picks at random from the choices below. You can set how many to pick.",
            ("SelectFirst", _) =>
                "Picks the first match. For a destination, it tries the choices in order until one can take the units.",
            ("SelectBinding", _) =>
                "Uses an object or group you've already given a name in this event.",
            ("SelectNearestParent", _) =>
                "Finds the closest place of the type you choose, such as the planet an officer is on.",
            ("SelectParent", _) =>
                "Finds what holds a unit directly, such as the ship it's aboard.",
            ("SelectEscapeDestinations", _) =>
                "Finds where an officer can escape and lists those places in the order they'd be tried.",
            ("SelectPreviousLocation", _) =>
                "Finds the last location the game recorded for the unit.",
            ("SpawnUnits", _) =>
                "Creates new units of the type and faction you choose for placement.",
            ("Destination", _) => "Choose where the units should be placed or sent.",
            ("Units", _) => "Choose which units this block uses.",
            ("Unit", _) => "Choose one unit to use here.",
            ("UnitInstanceIDs", _) => "List the specific units this check should use.",
            ("String", _) => "Enter one unit's ID for this list.",
            ("Officers", _) => "Choose which officers this action affects.",
            ("Planets", _) => "Choose which planets this action affects.",
            ("Combatants", _) =>
                "Choose which officers or special-forces units can take part in the duel.",
            ("Targets", _) => "Choose what the receiving faction learns about.",

            ("BodySections", _) =>
                "Adds the matching sections to the end of the message, in order.",
            ("Section", _) => "Adds this passage to the message if all its conditions are met.",
            ("BackgroundImage", _) => "Choose the artwork behind the message.",
            ("OverlayImage", _) => "Choose an image to layer over the message background.",
            ("BackgroundAudio", _) =>
                "Choose what plays in the background while the message is shown.",
            ("OfficerVoice", _) =>
                "Choose a voice clip or use a voice line from the officer's voice set.",
            ("AdvisorNotification", _) => "Choose how the advisor announces this message.",
            ("Droid" or "Protocol", "AdvisorAnimationType") =>
                "Choose the animation and sound the advisor uses for this notification.",
            ("Path", _) => "Choose which image or sound file to use here.",
            (_, "PathListType") => "List the clips the officer can use for this voice line.",
            _ => null,
        };
}
