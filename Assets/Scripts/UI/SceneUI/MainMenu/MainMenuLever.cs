using UnityEngine;

/// <summary>
/// Turns an authored handle about its local hinge while its UI control stays stationary.
/// </summary>
[RequireComponent(typeof(UnityEngine.UI.Button))]
public sealed class MainMenuLever : MonoBehaviour
{
    [SerializeField]
    private Transform handle;

    [SerializeField]
    private GameObject display;

    [SerializeField]
    private float degreesPerSecond;

    private Quaternion destination;

    /// <summary>
    /// Connects the stationary control to its mesh and the corresponding camera image.
    /// </summary>
    /// <param name="pivot">The handle with its local X axis aligned to the bearing.</param>
    /// <param name="surface">The artwork to hide when a pack supplies its own image.</param>
    /// <param name="speed">The angular travel rate in degrees per second.</param>
    public void Configure(Transform pivot, GameObject surface, float speed)
    {
        handle = pivot;
        display = surface;
        degreesPerSecond = speed;
        enabled = false;
    }

    /// <summary>
    /// Shows or hides the mechanical artwork without changing the button's hit area.
    /// </summary>
    /// <param name="visible">Whether to show the mesh and its mount.</param>
    public void SetVisible(bool visible)
    {
        display.SetActive(visible);
        handle.gameObject.SetActive(visible);
    }

    /// <summary>
    /// Moves the lever to a detent or places it directly when restoring the menu.
    /// </summary>
    /// <param name="angle">The requested hinge angle in degrees.</param>
    /// <param name="immediate">Whether to skip travel to the target.</param>
    public void TurnTo(float angle, bool immediate = false)
    {
        destination = Quaternion.Euler(angle, 0f, 0f);
        enabled = Application.isPlaying && !immediate && display.activeInHierarchy;
        if (!enabled)
            handle.localRotation = destination;
    }

    /// <summary>
    /// Advances the hinge independently of the simulation clock until it reaches its stop.
    /// </summary>
    private void Update()
    {
        Quaternion next = Quaternion.RotateTowards(
            handle.localRotation,
            destination,
            degreesPerSecond * Time.unscaledDeltaTime
        );
        bool arrived = next == destination;
        handle.localRotation = arrived ? destination : next;
        if (arrived)
            enabled = false;
    }
}
