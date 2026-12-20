using Rebellion.Game.Results;
using Rebellion.Modding;

/// <summary>
/// Replace Source/Mod.cs with this file to remember the last planet reached in a campaign.
/// </summary>
public sealed class LastArrival : IGameMod
{
    private const string _planetKey = "last-arrival/v1/planet";

    /// <summary>
    /// Initializes new campaigns once and updates the saved planet after movement settles.
    /// </summary>
    /// <param name="context">The game-provided context for this mod.</param>
    public void Initialize(ModContext context)
    {
        context.OnGameLoaded(game =>
        {
            if (!context.Data.TryGet(game, _planetKey, out _))
                context.Data.Set(game, _planetKey, string.Empty);
        });
        context.Observe<UnitArrivedResult>(
            (game, arrival) =>
            {
                string planet = arrival.Destination?.InstanceID;
                if (!string.IsNullOrEmpty(planet))
                    context.Data.Set(game, _planetKey, planet);
            }
        );
    }
}
