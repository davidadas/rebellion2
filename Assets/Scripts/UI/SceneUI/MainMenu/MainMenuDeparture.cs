using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Flies the menu camera out of orbit and into hyperspace while the cockpit stays in place.
/// </summary>
public sealed class MainMenuDeparture : MonoBehaviour
{
    private const float _climb = 24f;
    private const float _yaw = 54f;
    private const float _turnDuration = 2.1f;
    private const float _duration = 4.6f;
    private const float _fadeDuration = 1.2f;
    private static readonly int _skyRotation = Shader.PropertyToID("_SkyRotation");
    private static readonly int _jumpRotation = Shader.PropertyToID("_JumpRotation");
    private static readonly int _flight = Shader.PropertyToID("_Flight");

    [SerializeField]
    private Camera _planetCamera;

    [SerializeField]
    private Transform _flare;

    [SerializeField]
    private RawImage _starfield;

    [SerializeField]
    private RawImage _planet;

    [SerializeField]
    private Image _cockpit;

    [SerializeField]
    private RawImage _fade;

    [SerializeField]
    private CanvasGroup _controls;

    [SerializeField]
    private Shader _shader;

    private MainMenuArtwork _artwork;
    private Material _sky;
    private Material _originalSky;
    private Material _glints;
    private Material _originalCockpit;
    private Color _planetColor;
    private Pose _origin;
    private Vector3 _flarePosition;
    private Vector2 _planetPosition;
    private float _direction;
    private double _elapsed;
    private int _selectionFrame;

    internal event Action JumpStarted;

    internal bool IsActive => _sky != null;

    /// <summary>
    /// Locks the cockpit and aims the flight at the selected medallion.
    /// </summary>
    /// <param name="button">The selected faction's button in the current menu layout.</param>
    internal void Begin(RectTransform button)
    {
        if (IsActive)
            return;

        RectTransform panel = (RectTransform)transform;
        Vector3 center = panel.InverseTransformPoint(button.TransformPoint(button.rect.center));
        _direction = Mathf.Sign(center.x - panel.rect.center.x);
        Transform eye = _planetCamera.transform;
        _origin = new Pose(eye.localPosition, eye.localRotation);
        _flarePosition = _flare.localPosition;
        _planetPosition = _planet.rectTransform.anchoredPosition;
        _planetColor = _planet.color;
        _originalSky = _starfield.material;
        _originalCockpit = _cockpit.material;
        _glints = new Material(_shader) { hideFlags = HideFlags.HideAndDontSave };
        _glints.EnableKeyword("FLIGHT_DECK");
        _cockpit.material = _glints;
        _sky = new Material(_shader) { hideFlags = HideFlags.HideAndDontSave };
        _starfield.material = _sky;
        _controls.interactable = false;
        _controls.blocksRaycasts = false;
        _artwork = _controls.GetComponent<MainMenuArtwork>();
        _artwork.BlankScreens(button.parent);
        _selectionFrame = Time.frameCount;
        _elapsed = 0f;
        Advance(0f);
    }

    /// <summary>
    /// Advances the flight and fades the entire cockpit to black before loading the campaign.
    /// </summary>
    /// <param name="deltaTime">Seconds since the last frame, independent of game speed.</param>
    /// <param name="skipRequested">Whether the player pressed a skip control this frame.</param>
    /// <returns>True only on the frame that should start loading the campaign.</returns>
    internal bool Advance(float deltaTime, bool skipRequested = false)
    {
        if (!IsActive || _elapsed >= _duration)
            return false;

        if (skipRequested && Time.frameCount != _selectionFrame)
        {
            _elapsed = _duration;
            _fade.color = Color.black;
            return true;
        }

        float previousTime = (float)_elapsed;
        _elapsed += deltaTime;
        float time = (float)_elapsed;
        float progress = Mathf.Clamp01(time / _turnDuration);
        float turn = Mathf.SmoothStep(0f, 1f, progress);
        if (previousTime < _turnDuration)
            Steer(progress, turn);

        float height = 2f * Mathf.Tan(0.5f * _planetCamera.fieldOfView * Mathf.Deg2Rad);
        Vector4 flight = new(height * _planetCamera.aspect, height, turn, time - _turnDuration);
        _sky.SetVector(_flight, flight);
        _glints.SetVector(_flight, flight);

        float fade = Mathf.InverseLerp(_duration - _fadeDuration, _duration, time);
        _fade.color = Color.black * Mathf.SmoothStep(0f, 1f, fade);
        if (previousTime < _turnDuration && time >= _turnDuration)
            JumpStarted?.Invoke();

        return _elapsed >= _duration;
    }

    /// <summary>
    /// Banks first, then pitches up to line up the jump clear of the atmosphere.
    /// </summary>
    /// <param name="progress">Fraction of the maneuver completed.</param>
    /// <param name="turn">Smoothed yaw progress.</param>
    private void Steer(float progress, float turn)
    {
        float lift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.39f, 1f, progress));
        float bank =
            23f * Mathf.Sin(Mathf.PI * Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, progress * 1.25f)));
        Quaternion heading = Quaternion.Euler(-_climb, _direction * _yaw, 0f);
        Quaternion rotation = Quaternion.Euler(
            -_climb * lift,
            _direction * _yaw * turn,
            -_direction * bank
        );
        if (_planet.texture == _planetCamera.targetTexture)
        {
            float distance = progress * progress;
            Vector3 travel = new Vector3(_direction * 0.88f, 0.58f * progress, 0.82f) * distance;
            _planetCamera.transform.SetLocalPositionAndRotation(
                _origin.position + _origin.rotation * travel,
                _origin.rotation * rotation
            );
            _flare.localPosition = Quaternion.Inverse(rotation) * _flarePosition;
        }
        else
        {
            Rect frame = ((RectTransform)transform).rect;
            _planet.rectTransform.anchoredPosition =
                _planetPosition - new Vector2(_direction * frame.width * turn, frame.height * lift);
        }

        Color tint = _planetColor;
        tint.a *= Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.78f, 1f, progress));
        _planet.color = tint;
        _planet.enabled = progress < 1f;
        _sky.SetMatrix(_skyRotation, Matrix4x4.Rotate(rotation));
        _sky.SetMatrix(_jumpRotation, Matrix4x4.Rotate(Quaternion.Inverse(heading) * rotation));
    }

    /// <summary>
    /// Restores the interactive menu after a rejected or failed scene load.
    /// </summary>
    internal void Restore()
    {
        if (!IsActive)
            return;

        _planetCamera.transform.SetLocalPositionAndRotation(_origin.position, _origin.rotation);
        _flare.localPosition = _flarePosition;
        _planet.rectTransform.anchoredPosition = _planetPosition;
        _planet.enabled = true;
        _planet.color = _planetColor;
        _cockpit.material = _originalCockpit;
        _starfield.material = _originalSky;
        _fade.color = Color.clear;
        _artwork.RestoreScreens();
        _controls.interactable = true;
        _controls.blocksRaycasts = true;
        Release(_sky);
        Release(_glints);
        _sky = null;
        _glints = null;
    }

    /// <summary>
    /// Disposes of a temporary material after it has been detached from the canvas.
    /// </summary>
    /// <param name="material">The material owned by this flight.</param>
    private static void Release(Material material)
    {
        if (Application.isPlaying)
            Destroy(material);
        else
            DestroyImmediate(material);
    }

    /// <summary>
    /// Releases the temporary sky material when the menu leaves the scene.
    /// </summary>
    private void OnDisable()
    {
        Restore();
    }
}
