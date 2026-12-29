using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

/// <summary>
/// Coordinates keyboard and wheel input ownership between shortcuts and focused UI controls.
/// </summary>
internal static class UIInputFocus
{
    private static readonly HashSet<InputControl> consumedControls = new();
    private static readonly HashSet<KeyControl> heldDirections = new();
    private static uint shortcutUpdate;

    /// <summary>
    /// Gets whether a full-screen transition or a focused editor or popup owns input.
    /// </summary>
    internal static bool BlocksShortcuts =>
        LoadingScreenController.IsLoadInProgress
        || AppBootstrap.Instance?.GetCutsceneManager()?.OwnsInput == true
        || IsTextEntryActive(EventSystem.current)
        || IsDropdownOpen(EventSystem.current);

    /// <summary>
    /// Unity also maps Space and Enter to Submit and Escape to Cancel.
    /// </summary>
    internal static bool ConsumedSubmitOrCancel
    {
        get
        {
            if (shortcutUpdate != InputState.updateCount)
                return false;
            foreach (InputControl control in consumedControls)
                if (
                    control is KeyControl key
                    && key.device == Keyboard.current
                    && key.keyCode is Key.Space or Key.Enter or Key.NumpadEnter or Key.Escape
                )
                    return true;
            return false;
        }
    }

    /// <summary>
    /// A held arrow or WASD shortcut must not start repeating as list navigation.
    /// </summary>
    internal static bool ConsumedMove
    {
        get
        {
            heldDirections.RemoveWhere(key =>
                key.device != Keyboard.current || !key.isPressed || WasPressed(key)
            );
            return heldDirections.Count != 0;
        }
    }

    /// <summary>
    /// Prevents a shortcut from acting again in a window it opened or brought to the front.
    /// </summary>
    /// <param name="control">The control that dispatched the shortcut.</param>
    internal static void ConsumeShortcut(InputControl control)
    {
        if (shortcutUpdate != InputState.updateCount)
        {
            shortcutUpdate = InputState.updateCount;
            consumedControls.Clear();
        }
        consumedControls.Add(control);
        if (
            control is KeyControl key
            && key.keyCode
                is Key.W
                    or Key.A
                    or Key.S
                    or Key.D
                    or Key.LeftArrow
                    or Key.RightArrow
                    or Key.UpArrow
                    or Key.DownArrow
        )
            heldDirections.Add(key);
    }

    /// <summary>
    /// Leaves horizontal scrolling and unassigned wheel directions to the UI.
    /// </summary>
    /// <param name="scroll">The movement reported by the event system.</param>
    /// <returns>The portion that was not used by a shortcut.</returns>
    internal static Vector2 AvailableScroll(Vector2 scroll)
    {
        if (
            scroll.y != 0
            && Mouse.current is Mouse mouse
            && WasConsumed(scroll.y > 0 ? mouse.scroll.up : mouse.scroll.down)
        )
            scroll.y = 0;
        return scroll;
    }

    /// <summary>
    /// Checks for a key press that is still available to the focused window.
    /// </summary>
    /// <param name="key">The local key to check.</param>
    /// <returns>True when no shortcut has already used this press.</returns>
    internal static bool WasPressed(KeyControl key) => key.wasPressedThisFrame && !WasConsumed(key);

    /// <summary>
    /// Checks whether a shortcut already handled this control in the current input update.
    /// </summary>
    /// <param name="control">The control that would start a second interaction.</param>
    /// <returns>Whether the shortcut claimed this input.</returns>
    internal static bool WasConsumed(InputControl control) =>
        shortcutUpdate == InputState.updateCount && consumedControls.Contains(control);

    /// <summary>
    /// Leaves Escape, arrows and submit to the open popup, including its selected child toggle.
    /// </summary>
    /// <param name="eventSystem">The event system that owns keyboard navigation.</param>
    /// <returns>True while the current selection is inside an expanded dropdown.</returns>
    private static bool IsDropdownOpen(EventSystem eventSystem)
    {
        GameObject selected = eventSystem?.currentSelectedGameObject;
        return selected != null
            && selected.GetComponentInParent<TMP_Dropdown>()?.IsExpanded == true;
    }

    /// <summary>
    /// Returns whether a supplied event system currently routes input to a focused TMP field.
    /// </summary>
    /// <param name="eventSystem">The event system whose selected hierarchy should be inspected.</param>
    /// <returns>True while the selected UI hierarchy contains a focused text field.</returns>
    internal static bool IsTextEntryActive(EventSystem eventSystem)
    {
        if (eventSystem == null)
            return false;

        GameObject selectedObject = eventSystem.currentSelectedGameObject;
        if (selectedObject == null)
            return false;

        TMP_InputField inputField = selectedObject.GetComponentInParent<TMP_InputField>();
        return inputField?.isActiveAndEnabled == true
            && inputField.interactable
            && inputField.isFocused;
    }
}
