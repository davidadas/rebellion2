using System;

/// <summary>
/// Stores user-configurable input settings.
/// </summary>
[Serializable]
public sealed class UserInputSettings
{
    public const float MinimumTacticalCameraSpeed = 0.25f;
    public const float MaximumTacticalCameraSpeed = 2.5f;
    public const float DefaultTacticalPanBoost = 2f;
    public const float MaximumTacticalPanBoost = 4f;

    public string BindingOverridesJson;
    public bool OriginalControls;
    public float TacticalPanSpeed = 1f;
    public float TacticalOrbitSpeed = 1f;
    public float TacticalPanBoost = DefaultTacticalPanBoost;
    public float TacticalZoomSpeed = 1f;
    public bool TacticalInvertOrbitX;
    public bool TacticalInvertOrbitY;
    public bool TacticalInvertZoom;

    /// <summary>
    /// Restores usable camera speeds when a profile omits them or stores invalid values.
    /// </summary>
    public void Normalize()
    {
        TacticalPanSpeed = NormalizeCameraSpeed(TacticalPanSpeed);
        TacticalOrbitSpeed = NormalizeCameraSpeed(TacticalOrbitSpeed);
        TacticalZoomSpeed = NormalizeCameraSpeed(TacticalZoomSpeed);
        TacticalPanBoost =
            float.IsFinite(TacticalPanBoost) && TacticalPanBoost > 0
                ? Math.Clamp(TacticalPanBoost, 1f, MaximumTacticalPanBoost)
                : DefaultTacticalPanBoost;
    }

    /// <summary>
    /// Clamps valid sensitivity and replaces invalid or missing values.
    /// </summary>
    /// <param name="speed">The stored sensitivity.</param>
    /// <returns>A usable speed multiplier.</returns>
    private static float NormalizeCameraSpeed(float speed) =>
        float.IsFinite(speed) && speed > 0
            ? Math.Clamp(speed, MinimumTacticalCameraSpeed, MaximumTacticalCameraSpeed)
            : 1f;
}
