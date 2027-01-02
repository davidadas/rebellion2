using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

/// <summary>
/// Projects fleet-window selections into their exact ordered context-menu commands.
/// </summary>
internal static class FleetWindowContextMenuBuilder
{
    /// <summary>
    /// Builds the ordered command set for one fleet-window selection.
    /// </summary>
    /// <param name="items">The selected scene nodes.</param>
    /// <param name="playerControlsItems">Whether all selected items are player controlled.</param>
    /// <param name="canMove">Whether the selected items can move.</param>
    /// <param name="canCreateMission">Whether the selected personnel can start a mission.</param>
    /// <param name="canRetire">Whether the selected personnel can retire.</param>
    /// <param name="canBombard">Whether the selected fleet can bombard its current planet.</param>
    /// <param name="canDestroyPlanet">Whether the selected fleet can destroy its current planet.</param>
    /// <param name="canAssault">Whether the selected fleet can assault its current planet.</param>
    /// <returns>The ordered context-menu commands.</returns>
    public static List<StrategyMenuCommand> Build(
        IReadOnlyList<ISceneNode> items,
        bool playerControlsItems,
        bool canMove,
        bool canCreateMission,
        bool canRetire,
        bool canBombard = false,
        bool canDestroyPlanet = false,
        bool canAssault = false
    )
    {
        if (items == null || items.Count == 0)
            return BuildUnavailableInformationCommands();

        int fleetCount = items.OfType<Fleet>().Count();
        int shipCount = items.OfType<CapitalShip>().Count();
        if (fleetCount > 0 || shipCount > 0)
            return BuildFleetAndCapitalShipCommands(
                items,
                fleetCount,
                shipCount,
                playerControlsItems,
                canMove,
                canBombard,
                canDestroyPlanet,
                canAssault
            );

        int fighterCount = items.OfType<Starfighter>().Count();
        int troopCount = items.OfType<Regiment>().Count();
        if (fighterCount > 0 || troopCount > 0)
            return BuildTransportedUnitCommands(items, playerControlsItems, canMove);

        List<ISceneNode> personnel = items
            .Where(item => item is Officer || item is SpecialForces)
            .ToList();
        return personnel.Count > 0
            ? BuildPersonnelCommands(
                personnel,
                playerControlsItems,
                canMove,
                canCreateMission,
                canRetire
            )
            : BuildUnavailableInformationCommands();
    }

    /// <summary>
    /// Builds commands shared by fleet and capital-ship selections.
    /// </summary>
    /// <param name="items">The selected fleet or capital-ship nodes.</param>
    /// <param name="fleetCount">The selected fleet count.</param>
    /// <param name="shipCount">The selected capital-ship count.</param>
    /// <param name="playerControlsItems">Whether all selected items are player controlled.</param>
    /// <param name="canMove">Whether the complete selection can move.</param>
    /// <param name="canBombard">Whether the selected fleet can bombard its current planet.</param>
    /// <param name="canDestroyPlanet">Whether the selected fleet can destroy its current planet.</param>
    /// <param name="canAssault">Whether the selected fleet can assault its current planet.</param>
    /// <returns>The ordered commands.</returns>
    private static List<StrategyMenuCommand> BuildFleetAndCapitalShipCommands(
        IReadOnlyList<ISceneNode> items,
        int fleetCount,
        int shipCount,
        bool playerControlsItems,
        bool canMove,
        bool canBombard,
        bool canDestroyPlanet,
        bool canAssault
    )
    {
        int itemCount = fleetCount + shipCount;
        List<StrategyMenuCommand> commands = new List<StrategyMenuCommand>
        {
            new StrategyMenuCommand(StrategyMenuAction.Move, GameText.Label("Move"), canMove),
            new StrategyMenuCommand(
                StrategyMenuAction.MoveConfirm,
                GameText.Label("Confirmed Move"),
                canMove
            ),
        };

        bool hasWaypoints = items.OfType<Fleet>().Any(fleet => fleet.HasWaypoints());
        bool allFleetsAreMoving =
            fleetCount == itemCount && items.OfType<Fleet>().All(fleet => fleet.Movement != null);
        commands.Add(
            new StrategyMenuCommand(
                StrategyMenuAction.WaypointMove,
                hasWaypoints ? GameText.Label("Clear Waypoints") : GameText.Label("Waypoint Move"),
                playerControlsItems && (canMove || allFleetsAreMoving || hasWaypoints)
            )
        );

        if (fleetCount > 0 && shipCount == 0)
        {
            commands.Add(
                StrategyBombardmentMenuBuilder.Build(
                    playerControlsItems && canBombard,
                    playerControlsItems && canDestroyPlanet
                )
            );
            commands.Add(
                new StrategyMenuCommand(
                    StrategyMenuAction.PlanetaryAssault,
                    GameText.Label("Planetary Assault"),
                    playerControlsItems && canAssault
                )
            );
        }
        else if (fleetCount == 0)
        {
            commands.Add(
                new StrategyMenuCommand(
                    StrategyMenuAction.CreateFleet,
                    GameText.Label("Create Fleet"),
                    canMove
                )
            );
        }

        commands.Add(
            new StrategyMenuCommand(
                StrategyMenuAction.Rename,
                GameText.Label("Rename"),
                itemCount == 1 && playerControlsItems
            )
        );
        commands.Add(
            new StrategyMenuCommand(
                StrategyMenuAction.Encyclopedia,
                GameText.Label("Encyclopedia"),
                itemCount == 1
            )
        );
        commands.Add(
            new StrategyMenuCommand(
                StrategyMenuAction.Status,
                GameText.Label("Status"),
                itemCount == 1
            )
        );
        AddScrapOrStopCommand(commands, items, playerControlsItems, canMove);
        return commands;
    }

    /// <summary>
    /// Builds commands for starfighter and regiment selections.
    /// </summary>
    /// <param name="items">The selected transported units.</param>
    /// <param name="playerControlsItems">Whether the player controls all selected units.</param>
    /// <param name="canMove">Whether all selected items can move.</param>
    /// <returns>The ordered commands.</returns>
    private static List<StrategyMenuCommand> BuildTransportedUnitCommands(
        IReadOnlyList<ISceneNode> items,
        bool playerControlsItems,
        bool canMove
    )
    {
        List<StrategyMenuCommand> commands = new List<StrategyMenuCommand>
        {
            new StrategyMenuCommand(StrategyMenuAction.Move, GameText.Label("Move"), canMove),
            new StrategyMenuCommand(
                StrategyMenuAction.MoveConfirm,
                GameText.Label("Confirmed Move"),
                canMove
            ),
            new StrategyMenuCommand(
                StrategyMenuAction.Encyclopedia,
                GameText.Label("Encyclopedia"),
                items.Count == 1
            ),
            new StrategyMenuCommand(
                StrategyMenuAction.Status,
                GameText.Label("Status"),
                items.Count == 1
            ),
        };
        AddScrapOrStopCommand(commands, items, playerControlsItems, canMove);
        return commands;
    }

    /// <summary>
    /// Builds commands for officer and special-forces selections.
    /// </summary>
    /// <param name="personnel">The selected personnel.</param>
    /// <param name="playerControlsItems">Whether the player controls the selection.</param>
    /// <param name="canMove">Whether all selected personnel can move.</param>
    /// <param name="canCreateMission">Whether the selection can start a mission.</param>
    /// <param name="canRetire">Whether all selected personnel can retire.</param>
    /// <returns>The ordered commands.</returns>
    private static List<StrategyMenuCommand> BuildPersonnelCommands(
        IReadOnlyList<ISceneNode> personnel,
        bool playerControlsItems,
        bool canMove,
        bool canCreateMission,
        bool canRetire
    )
    {
        List<StrategyMenuCommand> commands = new List<StrategyMenuCommand>
        {
            new StrategyMenuCommand(StrategyMenuAction.Move, GameText.Label("Move"), canMove),
            new StrategyMenuCommand(
                StrategyMenuAction.MoveConfirm,
                GameText.Label("Confirmed Move"),
                canMove
            ),
            new StrategyMenuCommand(
                StrategyMenuAction.CreateMission,
                GameText.Label("Mission"),
                canCreateMission
            ),
        };
        if (personnel.Count == 1 && personnel[0] is Officer officer)
            commands.Add(OfficerCommandMenuBuilder.Build(officer, playerControlsItems));

        commands.Add(
            new StrategyMenuCommand(
                StrategyMenuAction.Encyclopedia,
                GameText.Label("Encyclopedia"),
                personnel.Count == 1
            )
        );
        commands.Add(
            new StrategyMenuCommand(
                StrategyMenuAction.Status,
                GameText.Label("Status"),
                personnel.Count == 1
            )
        );
        commands.Add(
            new StrategyMenuCommand(StrategyMenuAction.Retire, GameText.Label("Retire "), canRetire)
        );
        return commands;
    }

    /// <summary>
    /// Builds disabled information commands for an unsupported or empty selection.
    /// </summary>
    /// <returns>The ordered disabled information commands.</returns>
    private static List<StrategyMenuCommand> BuildUnavailableInformationCommands()
    {
        return new List<StrategyMenuCommand>
        {
            new StrategyMenuCommand(
                StrategyMenuAction.Encyclopedia,
                GameText.Label("Encyclopedia"),
                false
            ),
            new StrategyMenuCommand(StrategyMenuAction.Status, GameText.Label("Status"), false),
        };
    }

    /// <summary>
    /// Adds the destructive command appropriate to the selected manufacturing state.
    /// </summary>
    /// <param name="commands">The destination command list.</param>
    /// <param name="items">The selected scene nodes.</param>
    /// <param name="playerControlsItems">Whether the player controls the selection.</param>
    /// <param name="canMove">Whether all selected items can move.</param>
    private static void AddScrapOrStopCommand(
        List<StrategyMenuCommand> commands,
        IReadOnlyList<ISceneNode> items,
        bool playerControlsItems,
        bool canMove
    )
    {
        if (AreUnderConstruction(items))
        {
            commands.Add(
                new StrategyMenuCommand(
                    StrategyMenuAction.Stop,
                    GameText.Label("Stop"),
                    playerControlsItems
                )
            );
            return;
        }

        commands.Add(
            new StrategyMenuCommand(
                StrategyMenuAction.Scrap,
                GameText.Label("Scrap"),
                canMove && StrategyContextMenuAvailability.CanScrapItems(items)
            )
        );
    }

    /// <summary>
    /// Reports whether every selected item is still being manufactured.
    /// </summary>
    /// <param name="items">The selected scene nodes.</param>
    /// <returns>True when all selected items are under construction.</returns>
    private static bool AreUnderConstruction(IReadOnlyList<ISceneNode> items)
    {
        return items.Count > 0
            && items.All(item =>
                item is IManufacturable { ManufacturingStatus: ManufacturingStatus.Building }
            );
    }
}
