using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

/// <summary>
/// Tracks one uninterrupted skip gesture. Playback pauses scaled time, so the caller supplies
/// unscaled timestamps. Each movie starts by waiting for the initiating controls to be released.
/// </summary>
internal sealed class CutsceneSkipHold
{
    private const double _holdSeconds = 2.0;
    private const double _hintSeconds = 1.6;
    private const double _fadeSeconds = 0.25;

    private bool _armed;
    private ButtonControl _button;
    private double _pressedAt;
    private double _hideAt;

    internal KeyCode Control { get; private set; }
    internal float Progress { get; private set; }
    internal float Opacity { get; private set; }

    /// <summary>
    /// Forgets both the gesture and the hint when playback or focus changes.
    /// </summary>
    internal void Reset()
    {
        _armed = false;
        _button = null;
        _hideAt = 0;
        Progress = 0f;
        Opacity = 0f;
    }

    /// <summary>
    /// Samples the same physical button until release. A tap reveals the hint without banking time.
    /// </summary>
    /// <param name="mode">The controls admitted for this movie.</param>
    /// <param name="now">The current unscaled time in seconds.</param>
    /// <returns>True when the uninterrupted hold reaches its deadline.</returns>
    internal bool Advance(CutsceneSkipInput mode, double now)
    {
        Mouse mouse = Mouse.current;
        Keyboard keyboard = Keyboard.current;
        ButtonControl primary = mouse?.leftButton;
        ButtonControl escape = keyboard?.escapeKey;
        ButtonControl space = mode == CutsceneSkipInput.HoldToSkip ? keyboard?.spaceKey : null;
        if (!_armed)
        {
            _armed =
                primary?.isPressed != true && escape?.isPressed != true && space?.isPressed != true;
            return false;
        }

        if (
            _button != null
            && (!_button.device.added || !_button.isPressed || _button.wasReleasedThisFrame)
        )
        {
            _button = null;
            _hideAt = now + _hintSeconds;
        }

        if (_button == null)
        {
            if (primary?.wasPressedThisFrame == true)
                Begin(primary, KeyCode.Mouse0, now);
            else if (escape?.wasPressedThisFrame == true)
                Begin(escape, KeyCode.Escape, now);
            else if (space?.wasPressedThisFrame == true)
                Begin(space, KeyCode.Space, now);
            else if (keyboard?.anyKey.wasPressedThisFrame == true)
                Begin(null, KeyCode.Escape, now);
            else if (mouse?.rightButton.wasPressedThisFrame == true)
                Begin(null, KeyCode.Mouse0, now);
        }

        if (_button == null)
        {
            Progress = 0f;
            Opacity = Mathf.Clamp01((float)((_hideAt - now) / _fadeSeconds));
            return false;
        }

        Opacity = 1f;
        Progress = Mathf.Clamp01((float)((now - _pressedAt) / _holdSeconds));
        return now - _pressedAt >= _holdSeconds;
    }

    /// <summary>
    /// Shows the matching glyph, starting a new timer only for a control that is still down.
    /// </summary>
    /// <param name="button">The pressed button, or null for a hint only.</param>
    /// <param name="control">The control to show.</param>
    /// <param name="now">The current unscaled time in seconds.</param>
    private void Begin(ButtonControl button, KeyCode control, double now)
    {
        _button = button?.isPressed == true ? button : null;
        Control = control;
        _pressedAt = now;
        _hideAt = now + _hintSeconds;
    }
}
