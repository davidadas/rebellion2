using Rebellion.Game.Units;
using Rebellion.SceneGraph;

/// <summary>
/// Projects content names for display without renaming simulation or player data.
/// </summary>
internal static class LocalizedNames
{
    /// <summary>
    /// Uses a type-specific translation, falling back to a shared name or the authored text.
    /// </summary>
    /// <param name="entity">The observed unit, location or faction.</param>
    /// <returns>The name for this client, preserving assigned fleet and ship names.</returns>
    internal static string LocalizedName(this IGameEntity entity)
    {
        if (
            entity == null
            || !GameText.IsTranslated
            || entity is Fleet or CapitalShip { HasAssignedName: true }
        )
            return entity?.GetDisplayName();
        string name = ContentName(entity.TypeID, entity.DisplayName);
        if (entity is not Officer officer || string.IsNullOrWhiteSpace(name))
            return name;
        string title = officer.CurrentRank switch
        {
            OfficerRank.Commander => GameText.Label("Commander"),
            OfficerRank.General => GameText.Label("General"),
            OfficerRank.Admiral => GameText.Label("Admiral"),
            _ => null,
        };
        if (title == null)
            return name;
        string commandName = Officer.GetCommandName(name);
        return string.IsNullOrWhiteSpace(commandName)
            ? name
            : GameText.Format("Officer.RankedName", $"{title} {commandName}");
    }

    /// <summary>
    /// Resolves an authored name shared by a catalog entry and its game entities.
    /// </summary>
    /// <param name="typeID">The content type, when available.</param>
    /// <param name="name">The unmodified catalog name.</param>
    /// <returns>The best matching local name.</returns>
    internal static string ContentName(string typeID, string name) =>
        string.IsNullOrEmpty(typeID)
            ? GameText.Label(name)
            : GameText.Get(typeID + ".DisplayName", null) ?? GameText.Label(name);
}
