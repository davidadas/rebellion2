/// <summary>
/// Reserves separate render layers for UI presentations that coexist during scene transitions.
/// Cameras and lights use the same assignments as their presentation's renderers.
/// </summary>
public static class PresentationLayers
{
    // The loading shuttle, its exhaust, and its isolated camera and lights.
    public const int LoadingScreen = 26;

    // Tactical models, fighter billboards, and the isolated battle camera.
    public const int TacticalCombat = 25;

    // The Mod Kit ship preview's camera and lights.
    public const int ShipPreview = 24;

    // The main-menu planetary backdrop and its isolated camera and sun.
    public const int MainMenuPlanet = 31;
}
