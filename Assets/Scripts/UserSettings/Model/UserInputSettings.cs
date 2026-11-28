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
    public float TacticalPanSpeed = 1f;
    public float TacticalOrbitSpeed = 1f;
    public float TacticalPanBoost = DefaultTacticalPanBoost;

    /// <summary>
    /// Restores usable camera speeds when a profile omits them or stores invalid values.
    /// </summary>
    public void Normalize()
    {
        TacticalPanSpeed =
            float.IsFinite(TacticalPanSpeed) && TacticalPanSpeed > 0
                ? Math.Clamp(
                    TacticalPanSpeed,
                    MinimumTacticalCameraSpeed,
                    MaximumTacticalCameraSpeed
                )
                : 1f;
        TacticalOrbitSpeed =
            float.IsFinite(TacticalOrbitSpeed) && TacticalOrbitSpeed > 0
                ? Math.Clamp(
                    TacticalOrbitSpeed,
                    MinimumTacticalCameraSpeed,
                    MaximumTacticalCameraSpeed
                )
                : 1f;
        TacticalPanBoost =
            float.IsFinite(TacticalPanBoost) && TacticalPanBoost > 0
                ? Math.Clamp(TacticalPanBoost, 1f, MaximumTacticalPanBoost)
                : DefaultTacticalPanBoost;
    }
}
