using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

/// <summary>
/// Builds the command-rank submenu shared by stationed and fleet personnel views.
/// </summary>
internal static class OfficerCommandMenuBuilder
{
    /// <summary>
    /// Builds the Command submenu for one officer.
    /// </summary>
    /// <param name="officer">The selected officer.</param>
    /// <param name="playerControlsOfficer">Whether the player controls the officer.</param>
    /// <returns>The complete command submenu.</returns>
    public static StrategyMenuCommand Build(Officer officer, bool playerControlsOfficer)
    {
        bool hasCommandChoice =
            officer.CurrentRank != OfficerRank.None
            || officer.AllowedRanks?.Any(rank => rank != OfficerRank.None) == true;
        bool commandMenuEnabled =
            playerControlsOfficer
            && hasCommandChoice
            && PersonnelQueries.CanChangeCommand(officer, OfficerRank.None);

        return new StrategyMenuCommand(
            StrategyMenuAction.Command,
            GameText.Label("Command"),
            commandMenuEnabled,
            submenuCommands: new List<StrategyMenuCommand>
            {
                BuildRankCommand(
                    StrategyMenuAction.CommandNone,
                    GameText.Label("None"),
                    OfficerRank.None,
                    officer,
                    commandMenuEnabled
                ),
                BuildRankCommand(
                    StrategyMenuAction.CommandAdmiral,
                    GameText.Label("Admiral"),
                    OfficerRank.Admiral,
                    officer,
                    commandMenuEnabled
                ),
                BuildRankCommand(
                    StrategyMenuAction.CommandGeneral,
                    GameText.Label("General"),
                    OfficerRank.General,
                    officer,
                    commandMenuEnabled
                ),
                BuildRankCommand(
                    StrategyMenuAction.CommandCommander,
                    GameText.Label("Commander"),
                    OfficerRank.Commander,
                    officer,
                    commandMenuEnabled
                ),
            }
        );
    }

    /// <summary>
    /// Builds one radio-style command choice.
    /// </summary>
    /// <param name="action">The semantic appointment action.</param>
    /// <param name="text">The menu label.</param>
    /// <param name="rank">The represented command post.</param>
    /// <param name="officer">The selected officer.</param>
    /// <param name="canChangeCommand">Whether command changes are currently allowed.</param>
    /// <returns>The command choice.</returns>
    private static StrategyMenuCommand BuildRankCommand(
        StrategyMenuAction action,
        string text,
        OfficerRank rank,
        Officer officer,
        bool canChangeCommand
    )
    {
        return new StrategyMenuCommand(
            action,
            text,
            canChangeCommand && PersonnelQueries.CanChangeCommand(officer, rank),
            officer.CurrentRank == rank
                ? StrategyContextMenuIconKeys.CheckMark
                : StrategyContextMenuIconKeys.None
        );
    }
}
