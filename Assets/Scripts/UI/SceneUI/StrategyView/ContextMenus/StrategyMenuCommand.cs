using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;

/// <summary>
/// Describes a strategy command with optional owner-managed selection presentation.
/// </summary>
public sealed class StrategyMenuCommand : IContextMenuParentCommand
{
    private readonly IReadOnlyList<Color32> selectionColors;

    public StrategyMenuAction Action { get; }

    public string Text { get; }

    public bool Enabled { get; }

    public int IconKey { get; }

    public bool Selected { get; }
    public IReadOnlyList<Color32> SelectionColors => SelectionState?.Colors ?? selectionColors;
    public ContextMenuSelectionState SelectionState { get; }

    public IReadOnlyList<StrategyMenuCommand> SubmenuCommands { get; }

    public IReadOnlyList<IContextMenuCommand> ChildCommands => SubmenuCommands;

    public bool HasIcon => IconKey != StrategyContextMenuIconKeys.None;

    public bool IsSubmenu { get; }

    public bool UsesIconColumn => HasIcon || IsSubmenu;

    /// <summary>
    /// Creates one strategy context-menu command.
    /// </summary>
    /// <param name="action">The semantic action identifier.</param>
    /// <param name="text">The displayed command text.</param>
    /// <param name="enabled">Whether the command can be selected.</param>
    /// <param name="iconKey">The optional semantic icon identifier.</param>
    /// <param name="submenuCommands">The ordered child commands.</param>
    /// <param name="selected">Whether the owning player has selected this command.</param>
    /// <param name="selectionColors">The faction colors of participants selecting this command.</param>
    /// <param name="selectionState">The optional owner of selection updates for an open menu.</param>
    public StrategyMenuCommand(
        StrategyMenuAction action,
        string text,
        bool enabled,
        int iconKey = 0,
        IReadOnlyList<StrategyMenuCommand> submenuCommands = null,
        bool selected = false,
        IReadOnlyList<Color32> selectionColors = null,
        ContextMenuSelectionState selectionState = null
    )
    {
        Action = action;
        Text = text;
        Enabled = enabled;
        IconKey = iconKey;
        Selected = selected;
        this.selectionColors = Array.AsReadOnly(
            selectionColors?.ToArray() ?? Array.Empty<Color32>()
        );
        SelectionState = selectionState;
        SubmenuCommands = submenuCommands?.ToList() ?? new List<StrategyMenuCommand>();
        IsSubmenu = submenuCommands != null;
    }

    /// <summary>
    /// Creates one submenu command.
    /// </summary>
    /// <param name="text">The displayed submenu text.</param>
    /// <param name="enabled">Whether the submenu can be opened.</param>
    /// <param name="submenuCommands">The ordered child commands.</param>
    public StrategyMenuCommand(
        string text,
        bool enabled,
        IReadOnlyList<StrategyMenuCommand> submenuCommands
    )
        : this(StrategyMenuAction.None, text, enabled, 0, submenuCommands) { }
}

/// <summary>
/// Identifies semantic actions emitted by strategy context menus.
/// </summary>
public enum StrategyMenuAction
{
    None,
    Build,
    Stop,
    CreateMission,
    Destination,
    Reserve,
    Scrap,
    Move,
    Retire,
    Status,
    MoveConfirm,
    WaypointMove,
    PlanetaryBombardment,
    Encyclopedia,
    Abort,
    DestroyPlanet,
    Rename,
    CreateFleet,
    BombardMilitaryFacilities,
    BombardCivilianFacilities,
    GeneralBombardment,
    PlanetaryAssault,
    GameSpeedPause,
    GameSpeedVerySlow,
    GameSpeedSlow,
    GameSpeedMedium,
    GameSpeedFast,
    AdvisorBuildShips,
    AdvisorBuildTroops,
    AdvisorBuildFacilities,
    AdvisorGalaxyOverview,
    AdvisorObjectives,
    AdvisorManageGarrisons,
    AdvisorManageProduction,
    AdvisorManageNaming,
    AdvisorTranslateCounterpart,
    AdvisorAgentAdvice,
    AdvisorMessages,
    AdvisorMarkAllMessagesRead,
    AdvisorLoyaltyMessages,
    AdvisorFleetMessages,
    AdvisorMissionMessages,
    AdvisorResourceMessages,
    AdvisorManufacturingMessages,
    AdvisorDefenseMessages,
    AdvisorConflictMessages,
    AdvisorStoryMessages,
    AdvisorAdviceMessages,
    ToggleIdleBarTracking,
    Command,
    CommandNone,
    CommandCommander,
    CommandAdmiral,
    CommandGeneral,
}

/// <summary>
/// Resolves strategy menu actions to their domain values.
/// </summary>
public static class StrategyMenuActionExtensions
{
    /// <summary>
    /// Tries to resolve a command-menu action to its officer rank.
    /// </summary>
    /// <param name="action">The semantic action identifier.</param>
    /// <param name="rank">Receives the matching officer rank.</param>
    /// <returns>True when the action is a command appointment.</returns>
    public static bool TryGetOfficerRank(this StrategyMenuAction action, out OfficerRank rank)
    {
        switch (action)
        {
            case StrategyMenuAction.CommandNone:
                rank = OfficerRank.None;
                return true;
            case StrategyMenuAction.CommandCommander:
                rank = OfficerRank.Commander;
                return true;
            case StrategyMenuAction.CommandAdmiral:
                rank = OfficerRank.Admiral;
                return true;
            case StrategyMenuAction.CommandGeneral:
                rank = OfficerRank.General;
                return true;
            default:
                rank = default;
                return false;
        }
    }

    /// <summary>
    /// Tries to resolve a game-speed action to its simulation speed.
    /// </summary>
    /// <param name="action">The semantic action identifier.</param>
    /// <param name="speed">Receives the matching simulation speed.</param>
    /// <returns><see langword="true"/> when the action changes game speed.</returns>
    public static bool TryGetGameSpeed(this StrategyMenuAction action, out TickSpeed speed)
    {
        switch (action)
        {
            case StrategyMenuAction.GameSpeedPause:
                speed = TickSpeed.Paused;
                return true;
            case StrategyMenuAction.GameSpeedVerySlow:
                speed = TickSpeed.VerySlow;
                return true;
            case StrategyMenuAction.GameSpeedSlow:
                speed = TickSpeed.Slow;
                return true;
            case StrategyMenuAction.GameSpeedMedium:
                speed = TickSpeed.Medium;
                return true;
            case StrategyMenuAction.GameSpeedFast:
                speed = TickSpeed.Fast;
                return true;
            default:
                speed = default;
                return false;
        }
    }

    /// <summary>
    /// Tries to resolve a context-menu action to its bombardment target profile.
    /// </summary>
    /// <param name="action">The semantic action identifier.</param>
    /// <param name="type">Receives the matching bombardment target profile.</param>
    /// <returns>True when the action executes a bombardment.</returns>
    public static bool TryGetBombardmentType(
        this StrategyMenuAction action,
        out BombardmentType type
    )
    {
        switch (action)
        {
            case StrategyMenuAction.BombardMilitaryFacilities:
                type = BombardmentType.Military;
                return true;
            case StrategyMenuAction.BombardCivilianFacilities:
                type = BombardmentType.Civilian;
                return true;
            case StrategyMenuAction.GeneralBombardment:
                type = BombardmentType.General;
                return true;
            case StrategyMenuAction.DestroyPlanet:
                type = BombardmentType.DestroyPlanet;
                return true;
            default:
                type = default;
                return false;
        }
    }
}

/// <summary>
/// Builds the source-ordered planetary bombardment submenu.
/// </summary>
internal static class StrategyBombardmentMenuBuilder
{
    /// <summary>
    /// Creates the bombardment parent and its four target-profile commands.
    /// </summary>
    /// <param name="canBombard">Whether ordinary bombardment profiles can execute.</param>
    /// <param name="canDestroyPlanet">Whether the selected fleets can destroy the planet.</param>
    /// <returns>The complete bombardment submenu.</returns>
    public static StrategyMenuCommand Build(bool canBombard, bool canDestroyPlanet)
    {
        return new StrategyMenuCommand(
            StrategyMenuAction.PlanetaryBombardment,
            GameText.Label("Planetary Bombardment"),
            canBombard || canDestroyPlanet,
            submenuCommands: new List<StrategyMenuCommand>
            {
                new StrategyMenuCommand(
                    StrategyMenuAction.BombardMilitaryFacilities,
                    GameText.Label("Target Military Facilities"),
                    canBombard
                ),
                new StrategyMenuCommand(
                    StrategyMenuAction.BombardCivilianFacilities,
                    GameText.Label("Target Civilian Facilities"),
                    canBombard
                ),
                new StrategyMenuCommand(
                    StrategyMenuAction.GeneralBombardment,
                    GameText.Label("General Bombardment"),
                    canBombard
                ),
                new StrategyMenuCommand(
                    StrategyMenuAction.DestroyPlanet,
                    GameText.Label("Destroy Planet"),
                    canDestroyPlanet
                ),
            }
        );
    }
}

/// <summary>
/// Evaluates whether selected strategy items can execute shared context-menu actions.
/// </summary>
public static class StrategyContextMenuAvailability
{
    /// <summary>
    /// Determines whether a building can change its delivery destination.
    /// </summary>
    /// <param name="building">The building to inspect.</param>
    /// <returns><see langword="true"/> when the building is still under construction.</returns>
    public static bool CanRetargetBuilding(Building building)
    {
        return building?.ManufacturingStatus == ManufacturingStatus.Building;
    }

    /// <summary>
    /// Determines whether every selected mission is owned by the player and actively working.
    /// </summary>
    /// <param name="items">The selected mission scene nodes.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <returns><see langword="true"/> when the complete selection can be aborted.</returns>
    public static bool CanAbortMissions(IReadOnlyList<ISceneNode> items, string playerFactionId)
    {
        if (items == null || items.Count == 0)
            return false;

        foreach (ISceneNode item in items)
        {
            if (
                item is not Mission mission
                || string.IsNullOrEmpty(mission.InstanceID)
                || !PlayerControlsItem(mission, playerFactionId)
                || !mission.HasInitiated
                || mission.IsWaitingForParticipants()
            )
                return false;
        }

        return true;
    }

    /// <summary>
    /// Determines whether idle-bar tracking is available for one context-menu item.
    /// </summary>
    /// <param name="item">The context-targeted scene node.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <param name="idleBarEnabled">Whether the idle bar is enabled.</param>
    /// <returns><see langword="true"/> when tracking can be changed for the item.</returns>
    public static bool CanToggleIdleBarTracking(
        ISceneNode item,
        string playerFactionId,
        bool idleBarEnabled
    )
    {
        return idleBarEnabled
            && item is Officer or SpecialForces or Fleet or Planet
            && string.Equals(item.GetOwnerInstanceID(), playerFactionId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Determines whether every selected item can move under player control.
    /// </summary>
    /// <param name="items">The selected scene nodes.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <returns><see langword="true"/> when the complete selection can move.</returns>
    public static bool CanMoveItems(IReadOnlyList<ISceneNode> items, string playerFactionId)
    {
        if (items == null || items.Count == 0)
            return false;

        if (!PlayerControlsItems(items, playerFactionId))
            return false;

        foreach (ISceneNode item in items)
        {
            if (
                item is not IManufacturable { ManufacturingStatus: ManufacturingStatus.Building }
                && IsInTransit(item)
            )
                return false;
        }

        return CapturedOfficersHavePlayerEscort(items, playerFactionId);
    }

    /// <summary>
    /// Checks that each selected fleet has a ship present and each selected unit has arrived.
    /// </summary>
    /// <param name="items">The player-controlled selection.</param>
    /// <returns>True when every selected item has a valid scrap target.</returns>
    public static bool CanScrapItems(IReadOnlyList<ISceneNode> items)
    {
        return items is { Count: > 0 }
            && items.All(item =>
                item is Fleet fleet
                    ? fleet.GetScrappableShips().Any()
                    : item is IManufacturable unit && unit.IsPresentAtDestination()
            );
    }

    /// <summary>
    /// Determines whether every selected item can participate in a new mission.
    /// </summary>
    /// <param name="items">The selected scene nodes.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <returns><see langword="true"/> when the complete selection can create a mission.</returns>
    public static bool CanCreateMission(IReadOnlyList<ISceneNode> items, string playerFactionId)
    {
        if (items == null || items.Count == 0)
            return false;

        if (!PlayerControlsItems(items, playerFactionId))
            return false;

        List<IMissionParticipant> participants = new List<IMissionParticipant>();
        foreach (ISceneNode item in items)
        {
            if (item is Officer officer)
            {
                if (officer.IsCaptured || officer.InjuryPoints > 0 || IsInTransit(item))
                    return false;

                participants.Add(officer);
                continue;
            }

            if (item is SpecialForces specialForces)
            {
                if (
                    IsInTransit(item)
                    || specialForces.ManufacturingStatus == ManufacturingStatus.Building
                )
                    return false;

                participants.Add(specialForces);
                continue;
            }

            return false;
        }

        return participants.Count > 0;
    }

    /// <summary>
    /// Determines whether the player controls every selected item.
    /// </summary>
    /// <param name="items">The selected scene nodes.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <returns><see langword="true"/> when the player controls the complete selection.</returns>
    public static bool PlayerControlsItems(IReadOnlyList<ISceneNode> items, string playerFactionId)
    {
        if (items == null || items.Count == 0)
            return false;

        foreach (ISceneNode item in items)
        {
            if (!PlayerControlsItem(item, playerFactionId))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Determines whether the player controls one scene node.
    /// </summary>
    /// <param name="item">The scene node to evaluate.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <returns><see langword="true"/> when the player controls the item.</returns>
    public static bool PlayerControlsItem(ISceneNode item, string playerFactionId)
    {
        if (item is Officer { IsCaptured: true } officer)
            return string.Equals(
                officer.CaptorInstanceID,
                playerFactionId,
                StringComparison.Ordinal
            );

        return string.Equals(item?.GetOwnerInstanceID(), playerFactionId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Determines whether an item is currently traveling, including travel inherited from a container.
    /// </summary>
    /// <param name="item">The scene node to evaluate.</param>
    /// <returns><see langword="true"/> when the item is in transit.</returns>
    private static bool IsInTransit(ISceneNode item)
    {
        return item is IMovable movable && movable.GetTransitMovement() != null;
    }

    /// <summary>
    /// Determines whether every captured officer has a player-controlled escort in the selection.
    /// </summary>
    /// <param name="items">The selected scene nodes.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <returns><see langword="true"/> when each captured officer has an escort.</returns>
    private static bool CapturedOfficersHavePlayerEscort(
        IReadOnlyList<ISceneNode> items,
        string playerFactionId
    )
    {
        if (items == null)
            return false;

        foreach (
            Officer capturedOfficer in items.OfType<Officer>().Where(officer => officer.IsCaptured)
        )
        {
            bool hasEscort = items.Any(item =>
                !ReferenceEquals(item, capturedOfficer)
                && string.Equals(
                    item.GetOwnerInstanceID(),
                    playerFactionId,
                    StringComparison.Ordinal
                )
                && (item is SpecialForces || item is Officer { IsCaptured: false })
            );

            if (!hasEscort)
                return false;
        }

        return true;
    }
}
