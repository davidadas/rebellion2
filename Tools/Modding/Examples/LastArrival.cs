using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Modding;

/// <summary>
/// Replace Source/Mod.cs with this file to remember the last planet reached in a campaign.
/// </summary>
public sealed class LastArrival : GameMod
{
    private const string _planetKey = "last-arrival/v1/planet";

    /// <summary>
    /// Updates the saved planet after movement settles.
    /// </summary>
    /// <param name="context">The game-provided context for this mod.</param>
    public override void Initialize(ModContext context)
    {
        context.Observe<UnitArrivedResult>(
            (game, arrival) =>
            {
                string planet = arrival.Destination?.InstanceID;
                if (!string.IsNullOrEmpty(planet))
                    context.Data.Set(game, _planetKey, planet);
            }
        );
    }

    /// <summary>
    /// Initializes the last planet for campaigns without an existing entry.
    /// </summary>
    /// <param name="game">The active campaign.</param>
    public override void OnGameLoaded(GameRoot game)
    {
        if (!Context.Data.TryGet(game, _planetKey, out _))
            Context.Data.Set(game, _planetKey, string.Empty);
    }
}
