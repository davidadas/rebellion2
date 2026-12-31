using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

/// <summary>
/// Owns the generated input action asset and binding override persistence.
/// </summary>
public sealed class InputManager : MonoBehaviour
{
    private PlayerInputActions _actions;

    private AxisControl _wheelControl;
    private InputAction _wheelAction;
    private float _wheelTravel;
    private float _wheelTravelThisUpdate;
    private double _lastWheelTime;
    private uint _wheelUpdate;
    private bool _globalActionsRequested;
    private bool _bindingShortcutsSuppressed;
    private int _shortcutSuppressionCount;

    /// <summary>
    /// Reports a shortcut to its active screen. The final argument is true for a press
    /// or a complete wheel step. The screen can claim partial wheel movement without
    /// issuing a command or scrolling the list under the pointer.
    /// </summary>
    internal event Action<InputAction, InputControl, bool> ShortcutInput;

    /// <summary>
    /// Gets whether application shortcuts should ignore input while another UI interaction owns it.
    /// </summary>
    internal bool AreApplicationShortcutsSuppressed =>
        _bindingShortcutsSuppressed || _shortcutSuppressionCount > 0;

    /// <summary>
    /// Gets whether an unrecoverable edit has made runtime overrides unsafe to persist or replace.
    /// </summary>
    internal bool RequiresInputRestart { get; private set; }

    /// <summary>
    /// Gets the generated input action wrapper.
    /// </summary>
    public PlayerInputActions Actions
    {
        get { return _actions ??= CreateActions(); }
    }

    /// <summary>
    /// Gets the generated input action asset.
    /// </summary>
    public InputActionAsset Asset => Actions.asset;

    /// <summary>
    /// Reserves application shortcut input for an independently focused presentation.
    /// Overlapping reservations remain active until every owner releases its lease.
    /// </summary>
    /// <returns>The idempotent suppression lease.</returns>
    internal IDisposable SuppressApplicationShortcuts()
    {
        if (++_shortcutSuppressionCount == 1)
            RefreshGlobalActions();
        return new ShortcutSuppression(this);
    }

    /// <summary>
    /// Tracks whether the application controller is listening for global shortcuts.
    /// </summary>
    /// <param name="enabled">Whether global callbacks are attached.</param>
    internal void SetGlobalActionsEnabled(bool enabled)
    {
        _globalActionsRequested = enabled;
        RefreshGlobalActions();
    }

    /// <summary>
    /// Suspend the map itself while another screen owns input. Unity can consume
    /// the key before a suppressed global callback gets a chance to ignore it.
    /// </summary>
    private void RefreshGlobalActions()
    {
        ResetWheel();
        if (_globalActionsRequested && _shortcutSuppressionCount == 0 && isActiveAndEnabled)
            Actions.Global.Enable();
        else if (_actions != null)
            _actions.Global.Disable();
    }

    /// <summary>
    /// Owns one application-shortcut suppression reservation.
    /// </summary>
    private sealed class ShortcutSuppression : IDisposable
    {
        private InputManager owner;

        /// <summary>
        /// Captures the manager that owns this reservation.
        /// </summary>
        /// <param name="owner">The input manager.</param>
        internal ShortcutSuppression(InputManager owner) => this.owner = owner;

        /// <summary>
        /// Releases this reservation exactly once.
        /// </summary>
        public void Dispose()
        {
            if (ReferenceEquals(owner, null))
                return;
            if (--owner._shortcutSuppressionCount == 0 && owner != null)
                owner.RefreshGlobalActions();
            owner = null;
        }
    }

    /// <summary>
    /// Captures the currently held, user-configured strategy selection modifiers.
    /// </summary>
    /// <returns>The active selection modifier state.</returns>
    public SelectionModifierState GetSelectionModifierState()
    {
        PlayerInputActions.StrategyActions strategy = Actions.Strategy;
        return new SelectionModifierState(
            strategy.MultiSelectModifier.IsPressed(),
            strategy.RangeSelectModifier.IsPressed()
        );
    }

    /// <summary>
    /// Attempts to return the generated input action wrapper without creating it.
    /// </summary>
    /// <param name="actions">The generated input action wrapper when one has been created.</param>
    /// <returns>True when input actions have been created; otherwise false.</returns>
    public bool TryGetActions(out PlayerInputActions actions)
    {
        actions = _actions;
        return actions != null;
    }

    /// <summary>
    /// Changes whether application shortcut callbacks may act on input.
    /// </summary>
    /// <param name="suppressed">Whether application shortcuts should ignore input.</param>
    internal void SetApplicationShortcutsSuppressed(bool suppressed)
    {
        if (suppressed)
            ResetWheel();
        _bindingShortcutsSuppressed = suppressed;
    }

    /// <summary>
    /// Resumes the application shortcuts if their controller is still attached.
    /// </summary>
    private void OnEnable()
    {
        if (_actions != null)
            InputSystem.onEvent += CaptureWheel;
        RefreshGlobalActions();
    }

    /// <summary>
    /// Disables every created action map before Unity suspends this manager or reloads scripts.
    /// </summary>
    private void OnDisable()
    {
        InputSystem.onEvent -= CaptureWheel;
        ResetWheel();
        if (_actions != null)
            DisableAllActionMaps();
    }

    /// <summary>
    /// Disables and disposes the generated input action wrapper.
    /// </summary>
    private void OnDestroy()
    {
        if (_actions == null)
            return;

        DisableAllActionMaps();
        foreach (InputActionMap map in _actions.asset.actionMaps)
            if (IsBindableMap(map.name))
                map.actionTriggered -= HandleAction;
        _actions.Dispose();
        _actions = null;
    }

    /// <summary>
    /// Disables every action map on the generated input action asset.
    /// </summary>
    private void DisableAllActionMaps()
    {
        foreach (InputActionMap actionMap in _actions.asset.actionMaps)
            actionMap.Disable();
    }

    /// <summary>
    /// Saves all runtime binding overrides.
    /// </summary>
    /// <returns>The serialized binding override data.</returns>
    /// <exception cref="InvalidOperationException">Runtime bindings require a restart.</exception>
    public string SaveBindingOverrides()
    {
        if (RequiresInputRestart)
            throw new InvalidOperationException(
                "Shortcut overrides cannot be saved until the game restarts."
            );
        RemoveReservedShortcutOverrides(Actions.asset);
        return Actions.asset.SaveBindingOverridesAsJson();
    }

    /// <summary>
    /// Exports overrides only while runtime bindings remain safe to persist.
    /// </summary>
    /// <param name="bindingOverrides">The exported overrides, or null when a restart is required.</param>
    /// <returns>Whether runtime overrides can be included in a settings save.</returns>
    internal bool TrySaveBindingOverrides(out string bindingOverrides)
    {
        if (RequiresInputRestart)
        {
            bindingOverrides = null;
            return false;
        }
        bindingOverrides = SaveBindingOverrides();
        return true;
    }

    /// <summary>
    /// Prevents an unrecoverable runtime edit from replacing the last saved input configuration.
    /// </summary>
    internal void RequireInputRestart()
    {
        RequiresInputRestart = true;
    }

    /// <summary>
    /// Replaces runtime binding overrides with the supplied override data.
    /// </summary>
    /// <param name="bindingOverrides">The serialized binding override data.</param>
    public void LoadBindingOverrides(string bindingOverrides)
    {
        if (RequiresInputRestart)
            return;

        InputActionAsset asset = Actions.asset;
        ResetWheel();
        asset.RemoveAllBindingOverrides();
        if (!string.IsNullOrWhiteSpace(bindingOverrides))
            asset.LoadBindingOverridesFromJson(bindingOverrides);
        RemoveReservedShortcutOverrides(asset);
        if (!string.IsNullOrWhiteSpace(bindingOverrides))
            ResolveLoadedConflicts();
    }

    /// <summary>
    /// Preserves saved shortcuts when new defaults use the same input. Plain
    /// Escape always wins, even over a saved assignment.
    /// </summary>
    private void ResolveLoadedConflicts()
    {
        foreach (
            var group in ActiveShortcuts()
                .GroupBy(entry => entry.signature, StringComparer.OrdinalIgnoreCase)
        )
        {
            foreach (
                var duplicate in group
                    .OrderByDescending(entry => Priority(entry.action, entry.index))
                    .Skip(1)
            )
                UnbindTopLevel(duplicate.action, duplicate.index);
        }

        static int Priority(InputAction action, int index)
        {
            var bindings = action.bindings;
            if (HasReservedPrimary(action) && bindings[index].name is "Primary" or "PrimaryChord")
                return 2;
            do
            {
                if (bindings[index].overridePath != null)
                    return 1;
                index++;
            } while (index < bindings.Count && bindings[index].isPartOfComposite);
            return 0;
        }
    }

    /// <summary>
    /// Enumerates assigned shortcuts in the contexts where they compete for input.
    /// </summary>
    /// <returns>Each binding and its context-qualified signature.</returns>
    internal IEnumerable<(InputAction action, int index, string signature)> ActiveShortcuts()
    {
        foreach (var map in Asset.actionMaps)
        {
            if (!IsBindableMap(map.name))
                continue;
            foreach (var action in map.actions)
            {
                for (int index = 0; index < action.bindings.Count; index++)
                {
                    if (action.bindings[index].isPartOfComposite)
                        continue;
                    string signature = GetBindingSignature(action, index);
                    if (signature.Length == 0)
                        continue;

                    string prefix = map.name == "Tactical" ? "Tactical:" : string.Empty;
                    // A standalone modifier accepts either side. Chords keep their full
                    // signature so a selection modifier never displaces Ctrl+key bindings.
                    string modifier = signature switch
                    {
                        "<Keyboard>/shift" => "Shift",
                        "<Keyboard>/ctrl" => "Ctrl",
                        "<Keyboard>/alt" => "Alt",
                        _ => null,
                    };
                    if (modifier == null)
                        yield return (action, index, prefix + signature);
                    else
                    {
                        yield return (action, index, prefix + "<Keyboard>/left" + modifier);
                        yield return (action, index, prefix + "<Keyboard>/right" + modifier);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Routes button presses through the same command handlers as complete wheel steps.
    /// Unity reports scroll as a frame total, so its action phases cannot distinguish
    /// two directions or a change of modifier between packets.
    /// </summary>
    /// <param name="context">The transition reported by Unity.</param>
    private void HandleAction(InputAction.CallbackContext context)
    {
        if (
            !context.performed
            || context.control.device is Mouse mouse && context.control.parent == mouse.scroll
        )
            return;
        if (TryAcceptShortcutPress(context.action, context.control))
            ShortcutInput?.Invoke(context.action, context.control, true);
    }

    /// <summary>
    /// Reads each wheel packet before Unity adds it to the frame total. A change
    /// of direction or binding starts a new gesture, even for an unbound direction.
    /// </summary>
    /// <param name="eventPtr">The incoming input event.</param>
    /// <param name="device">The device reporting it.</param>
    private void CaptureWheel(InputEventPtr eventPtr, InputDevice device)
    {
        if (
            device is not Mouse mouse
            || !eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()
            || !mouse.scroll.y.ReadValueFromEvent(eventPtr, out float delta)
            || delta == 0
        )
            return;

        bool up = delta > 0;
        AxisControl control = up ? mouse.scroll.up : mouse.scroll.down;
        InputActionMap map =
            _actions.Tactical.enabled ? _actions.Tactical.Get()
            : _actions.Strategy.enabled ? _actions.Strategy.Get()
            : _actions.Global.Get();
        InputAction action =
            map.enabled
            && (
                map == _actions.Tactical.Get()
                || !AreApplicationShortcutsSuppressed && !UIInputFocus.BlocksShortcuts
            )
                ? ResolveScrollAction(map, up)
                : null;
        if (
            control != _wheelControl
            || action != _wheelAction
            || eventPtr.time - _lastWheelTime > 0.5
        )
        {
            // A later packet cannot reassign a completed step to another command.
            if (_wheelUpdate == InputState.updateCount && _wheelTravel >= 1f)
            {
                _wheelTravel = 1f;
                return;
            }
            ResetWheel();
        }

        if (action != null && (_wheelUpdate != InputState.updateCount || _wheelAction == null))
            InputSystem.onAfterUpdate += FinishWheelUpdate;
        // An unbound direction is a decision too. The viewport must not re-evaluate it
        // with a modifier pressed after the wheel event.
        if (_wheelUpdate != InputState.updateCount)
            _wheelTravelThisUpdate = 0;
        _wheelAction = action;
        _wheelControl = control;
        _wheelUpdate = InputState.updateCount;
        _lastWheelTime = eventPtr.time;
        if (action != null)
        {
            _wheelTravel += Mathf.Abs(delta);
            _wheelTravelThisUpdate += Mathf.Abs(delta);
        }
    }

    /// <summary>
    /// Issues at most one discrete command per input update, retaining sub-step travel.
    /// </summary>
    private void FinishWheelUpdate()
    {
        InputSystem.onAfterUpdate -= FinishWheelUpdate;
        if (_wheelAction?.enabled != true || !_wheelControl.device.added)
        {
            ResetWheel();
            return;
        }
        bool complete = _wheelTravel >= 1f;
        if (complete)
            _wheelTravel %= 1f;
        ShortcutInput?.Invoke(_wheelAction, _wheelControl, complete);
    }

    /// <summary>
    /// Discards partial wheel motion when its input owner or bindings change.
    /// </summary>
    internal void ResetWheel()
    {
        if (_wheelAction != null)
            InputSystem.onAfterUpdate -= FinishWheelUpdate;
        _wheelAction = null;
        _wheelControl = null;
        _wheelTravel = 0;
        _wheelTravelThisUpdate = 0;
    }

    /// <summary>
    /// A modifier pressed after the main key cannot start another held command.
    /// </summary>
    /// <param name="action">The held action to inspect.</param>
    /// <returns>Whether the main control started the current hold.</returns>
    internal static bool IsShortcutHeld(InputAction action) =>
        action.IsPressed() && GetMainButtonPath(action, action.activeControl) != null;

    /// <summary>
    /// Identifies the main control, including the button part of a chord.
    /// </summary>
    /// <param name="action">The bound action.</param>
    /// <param name="control">The control driving this action.</param>
    /// <returns>The bound path, or null for a modifier or inactive control.</returns>
    private static string GetMainButtonPath(InputAction action, InputControl control)
    {
        if (control == null)
            return null;
        int index = action.GetBindingIndexForControl(control);
        if (index < 0)
            return null;
        InputBinding binding = action.bindings[index];
        return !binding.isPartOfComposite || binding.name == "Binding"
            ? binding.effectivePath
            : null;
    }

    /// <summary>
    /// Keeps the wheel event's modifiers even if released before the viewport
    /// receives the cursor position and scroll delta.
    /// </summary>
    /// <param name="map">The map handling the viewport.</param>
    /// <param name="delta">The signed wheel movement reported by the UI.</param>
    /// <returns>The active command and its share of the movement, in UI scroll units.</returns>
    internal (string action, float amount) GetViewportScroll(InputActionMap map, float delta)
    {
        bool up = delta > 0;
        float amount = Mathf.Abs(delta);
        if (_wheelUpdate != InputState.updateCount || _wheelControl?.device is not Mouse mouse)
            return (GetScrollAction(map, up), amount);
        if (
            _wheelAction?.actionMap != map
            || _wheelControl != (up ? mouse.scroll.up : mouse.scroll.down)
        )
            return default;

        // The UI reports the whole frame in its own units, even if only part of the
        // movement belonged to this binding before or after a modifier changed.
        float total = Mathf.Abs(mouse.scroll.y.ReadValue());
        if (total > _wheelTravelThisUpdate)
            amount *= _wheelTravelThisUpdate / total;
        return (_wheelAction.name, amount);
    }

    /// <summary>
    /// Resolves a viewport scroll against the current bindings, including fractional
    /// wheel deltas below the Input System button press threshold.
    /// </summary>
    /// <param name="map">The active input map.</param>
    /// <param name="up">Whether the wheel moved up.</param>
    /// <returns>The action with the most matching modifiers, or null for unbound scroll.</returns>
    internal static string GetScrollAction(InputActionMap map, bool up) =>
        ResolveScrollAction(map, up)?.name;

    /// <summary>
    /// Selects the winning scroll action across the active maps.
    /// </summary>
    /// <param name="map">The primary map.</param>
    /// <param name="up">Whether the wheel moved up.</param>
    /// <returns>The bound action, or null for an unassigned direction.</returns>
    private static InputAction ResolveScrollAction(InputActionMap map, bool up)
    {
        string path = up ? "<Mouse>/scroll/up" : "<Mouse>/scroll/down";
        var keyboard = Keyboard.current;
        int modifiers = map.name == "Tactical" ? 0 : CountModifiers(keyboard);
        var local = GetShortcutAction(map, path, keyboard, modifiers);
        // Global and Strategy compete for the same input. Tactical owns its
        // shortcuts exclusively while a battle is active.
        InputActionMap other = map.name switch
        {
            "Global" => map.asset.FindActionMap("Strategy"),
            "Strategy" => map.asset.FindActionMap("Global"),
            _ => null,
        };
        if (other?.enabled == true)
        {
            var competing = GetShortcutAction(other, path, keyboard, modifiers);
            if (competing.modifiers > local.modifiers)
                return competing.action;
        }
        return local.action;
    }

    /// <summary>
    /// Applies the complete shortcut on key-down. Unity also performs a shorter
    /// chord when extra modifiers are down, including Ctrl+L on Ctrl+Alt+L.
    /// Tactical input has its own held modifiers for selection and camera speed.
    /// </summary>
    /// <param name="action">The action Unity performed.</param>
    /// <param name="control">The control that drove the action.</param>
    /// <returns>Whether this press belongs to the action.</returns>
    private static bool TryAcceptShortcutPress(InputAction action, InputControl control)
    {
        string path = GetMainButtonPath(action, control);
        if (path == null)
            return false;

        Keyboard keyboard = control.device as Keyboard ?? Keyboard.current;
        int modifiers = CountModifiers(keyboard);
        if (action.actionMap.name == "Tactical")
        {
            // Boost and selection can accompany a battle command. Two equally
            // specific chords must not win by registration order.
            bool requireAlt =
                control.device is Keyboard
                && keyboard.altKey.isPressed
                && action.name != "PanBoost";
            if (modifiers < 2 && !requireAlt)
                return true;

            // Keep OS shortcuts such as Alt+Tab out of battle unless the player
            // explicitly chose Alt for this chord or as the camera speed modifier.
            var match = GetShortcutAction(action.actionMap, path, keyboard);
            if (
                match.action == action
                && (!requireAlt || match.usesAlt || UsesAltForBoost(action, keyboard))
            )
                return true;

            // Camera movement also polls IsPressed, so reject the entire hold.
            action.Reset();
            return false;
        }
        if (modifiers == 0)
            return true;

        // The original window handles F1 through F7 directly, including with Shift held.
        if (
            modifiers == 1
            && keyboard.shiftKey.isPressed
            && control is KeyControl key
            && IsOriginalFunctionKey(action, key)
        )
            return true;

        return GetShortcutAction(action.actionMap, path, keyboard, modifiers).action == action;
    }

    /// <summary>
    /// Identifies camera movement actions that are polled while held.
    /// </summary>
    /// <param name="name">The action name.</param>
    /// <returns>Whether movement depends on holding the control.</returns>
    internal static bool IsCameraMovement(string name) =>
        name.StartsWith("Pan", StringComparison.Ordinal)
        || name.StartsWith("Orbit", StringComparison.Ordinal);

    /// <summary>
    /// Checks the binding directly because movement and boost can arrive in the same input event.
    /// </summary>
    /// <param name="action">The performed battle action.</param>
    /// <param name="keyboard">The keyboard supplying Alt.</param>
    /// <returns>Whether the held Alt key is a camera boost binding for this action.</returns>
    private static bool UsesAltForBoost(InputAction action, Keyboard keyboard)
    {
        if (!IsCameraMovement(action.name))
            return false;

        InputAction boost = action.actionMap.FindAction("PanBoost", true);
        return boost.GetBindingIndexForControl(keyboard.altKey) >= 0
            || (
                keyboard.leftAltKey.isPressed
                && boost.GetBindingIndexForControl(keyboard.leftAltKey) >= 0
            )
            || (
                keyboard.rightAltKey.isPressed
                && boost.GetBindingIndexForControl(keyboard.rightAltKey) >= 0
            );
    }

    /// <summary>
    /// Counts held modifier families, so either side or both count as one.
    /// </summary>
    /// <param name="keyboard">The keyboard supplying the modifiers.</param>
    /// <returns>The number of distinct modifiers currently held.</returns>
    private static int CountModifiers(Keyboard keyboard) =>
        keyboard == null
            ? 0
            : (keyboard.shiftKey.isPressed ? 1 : 0)
                + (keyboard.ctrlKey.isPressed ? 1 : 0)
                + (keyboard.altKey.isPressed ? 1 : 0)
                + (keyboard.leftMetaKey.isPressed || keyboard.rightMetaKey.isPressed ? 1 : 0);

    /// <summary>
    /// Selects the binding whose modifiers most specifically match the pressed keys.
    /// </summary>
    /// <param name="map">The map to search.</param>
    /// <param name="path">The main control path.</param>
    /// <param name="keyboard">The keyboard supplying modifiers.</param>
    /// <param name="minimumModifiers">Minimum number of modifiers the binding must match.</param>
    /// <returns>The best match and modifier count, or a null action if there is no unique match.</returns>
    private static (InputAction action, int modifiers, bool usesAlt) GetShortcutAction(
        InputActionMap map,
        string path,
        Keyboard keyboard,
        int minimumModifiers = 0
    )
    {
        var bindings = map.bindings;
        string action = null;
        int best = minimumModifiers - 1;
        bool bestUsesAlt = false;
        for (int index = 0; index < bindings.Count; index++)
        {
            InputBinding binding = bindings[index];
            if (!string.Equals(binding.effectivePath, path, StringComparison.OrdinalIgnoreCase))
                continue;
            int count = 0;
            bool usesAlt = false;
            if (binding.isPartOfComposite)
            {
                if (binding.name != "Binding")
                    continue;
                for (
                    int part = index + 1;
                    part < bindings.Count && bindings[part].isPartOfComposite;
                    part++
                )
                {
                    string modifier = bindings[part].effectivePath;
                    if (
                        keyboard == null
                        || string.IsNullOrEmpty(modifier)
                        || InputControlPath
                            .TryFindControl<ButtonControl>(keyboard, modifier)
                            ?.isPressed != true
                    )
                    {
                        count = -1;
                        break;
                    }
                    usesAlt |= modifier == "<Keyboard>/alt";
                    count++;
                }
            }
            if (count > best)
            {
                best = count;
                action = binding.action;
                bestUsesAlt = usesAlt;
            }
            else if (count == best)
            {
                if (action != binding.action)
                    action = null;
                bestUsesAlt |= usesAlt;
            }
        }
        return (action == null ? null : map.FindAction(action), best, bestUsesAlt);
    }

    /// <summary>
    /// Returns the paths of a plain key or complete modifier chord in capture order.
    /// </summary>
    /// <param name="action">The bound action.</param>
    /// <param name="bindingIndex">The top-level binding.</param>
    /// <returns>The shortcut signature, or empty for a disabled or incomplete slot.</returns>
    internal static string GetBindingSignature(InputAction action, int bindingIndex)
    {
        var bindings = action.bindings;
        var binding = bindings[bindingIndex];
        if (!binding.isComposite || string.IsNullOrEmpty(binding.effectivePath))
            return binding.effectivePath ?? string.Empty;
        // Unity evaluates a composite once per event. The key must be registered
        // first so its press time is known when modifiers arrive in the same event.
        // The displayed shortcut signature still puts modifiers first.
        string key = bindings[bindingIndex + 1].effectivePath;
        if (string.IsNullOrEmpty(key))
            return string.Empty;
        string signature = string.Empty;
        for (int i = bindingIndex + 2; i < bindings.Count && bindings[i].isPartOfComposite; i++)
        {
            string path = bindings[i].effectivePath;
            if (string.IsNullOrEmpty(path))
                return string.Empty;
            signature += path + "+";
        }
        return signature + key;
    }

    /// <summary>
    /// Clears one active top-level binding and any composite parts it owns.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="index">The index.</param>
    internal static void UnbindTopLevel(InputAction action, int index)
    {
        if (action == null || index < 0 || index >= action.bindings.Count)
            return;

        if (!action.bindings[index].isComposite)
        {
            action.ApplyBindingOverride(index, string.Empty);
            return;
        }
        for (int partIndex = index + 1; partIndex < action.bindings.Count; partIndex++)
        {
            if (!action.bindings[partIndex].isPartOfComposite)
                break;
            action.ApplyBindingOverride(partIndex, string.Empty);
        }
    }

    /// <summary>
    /// Clears the default aliases associated with a replaced slot.
    /// </summary>
    /// <param name="action">The action being edited.</param>
    /// <param name="slotName">The primary or secondary slot.</param>
    internal static void DisableAliases(InputAction action, string slotName)
    {
        string aliasName = slotName + "Alias";
        for (int index = 0; index < action.bindings.Count; index++)
            if (action.bindings[index].name == aliasName)
                UnbindTopLevel(action, index);
    }

    /// <summary>
    /// Checks whether an action map is exposed by the Options controls page.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns>True when the bindable map condition is met; otherwise false.</returns>
    internal static bool IsBindableMap(string map)
    {
        return map is "Global" or "Strategy" or "Tactical";
    }

    /// <summary>
    /// Protects the primary Escape binding used to cancel and close windows.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <returns>True when the reserved primary condition is met; otherwise false.</returns>
    internal static bool HasReservedPrimary(InputAction action)
    {
        return action?.actionMap?.name == "Global" && action.name == "CancelOrSettings";
    }

    /// <summary>
    /// Returns the original preset's replacement paths, leaving shared assignments untouched.
    /// </summary>
    /// <param name="name">The action name.</param>
    /// <param name="alternate">Whether to look up the alternate slot.</param>
    /// <returns>The key and optional modifier, or no replacement.</returns>
    internal static (string key, string modifier) OriginalShortcut(string name, bool alternate)
    {
        const string alt = "<Keyboard>/alt";
        if (alternate)
            return name switch
            {
                "OpenGameMenu" => ("<Keyboard>/f1", null),
                "PanLeft" or "PanRight" or "PanForward" or "PanBackward" => (string.Empty, null),
                "OrbitUp" => ("<Keyboard>/upArrow", null),
                "OrbitDown" => ("<Keyboard>/downArrow", null),
                "IncreaseGameSpeed" => ("<Keyboard>/equals", alt),
                "DecreaseGameSpeed" => ("<Keyboard>/minus", alt),
                _ => default,
            };
        string command = UnityEngine.Application.platform
            is UnityEngine.RuntimePlatform.OSXEditor
                or UnityEngine.RuntimePlatform.OSXPlayer
            ? "<Keyboard>/leftMeta"
            : "<Keyboard>/ctrl";
        return name switch
        {
            "OrbitLeft" => ("<Keyboard>/leftArrow", null),
            "OrbitRight" => ("<Keyboard>/rightArrow", null),
            "QuickSave" => ("<Keyboard>/s", command),
            "QuickLoad" => ("<Keyboard>/l", command),
            "QuitGame" => ("<Keyboard>/x", command),
            "PreviousTab" => ("<Keyboard>/leftArrow", null),
            "NextTab" => ("<Keyboard>/rightArrow", null),
            "NavigateUp" => ("<Keyboard>/upArrow", null),
            "NavigateDown" => ("<Keyboard>/downArrow", null),
            "SelectFirstRow" => ("<Keyboard>/home", null),
            "SelectLastRow" => ("<Keyboard>/end", null),
            "IncreaseBuildQuantity" => ("<Keyboard>/numpadPlus", null),
            "DecreaseBuildQuantity" => ("<Keyboard>/numpadMinus", null),
            "OpenSystemFinder" => ("<Keyboard>/f2", null),
            "OpenFleetFinder" => ("<Keyboard>/f3", null),
            "OpenPlanetFinder" => ("<Keyboard>/f4", null),
            "OpenPersonnelFinder" => ("<Keyboard>/f5", null),
            "OpenAllMessages" => ("<Keyboard>/f6", null),
            "OpenEncyclopedia" => ("<Keyboard>/f7", null),
            "CloseAllWindows" => ("<Keyboard>/w", alt),
            "PauseGame" => ("<Keyboard>/p", alt),
            "IncreaseGameSpeed" => ("<Keyboard>/numpadPlus", alt),
            "DecreaseGameSpeed" => ("<Keyboard>/numpadMinus", alt),
            _ => default,
        };
    }

    /// <summary>
    /// Identifies the original strategy function keys without reserving a
    /// player's explicit modifier chord or a tactical camera binding.
    /// </summary>
    /// <param name="action">The action receiving the key.</param>
    /// <param name="key">The pressed function key.</param>
    /// <returns>Whether this is the plain original shortcut.</returns>
    internal static bool IsOriginalFunctionKey(InputAction action, KeyControl key)
    {
        if (key.keyCode is < Key.F1 or > Key.F7 || action.actionMap.name == "Tactical")
            return false;
        string path = OriginalShortcut(action.name, action.name == "OpenGameMenu").key;
        return !string.IsNullOrEmpty(path)
            && InputControlPath.Matches(path, key)
            && GetShortcutAction(action.actionMap, path, key.device as Keyboard, 1).action
                != action;
    }

    /// <summary>
    /// Applies the platform-specific default for shortcuts authored with the Control modifier.
    /// </summary>
    /// <param name="asset">The input action asset to update.</param>
    /// <param name="useCommandKey">Whether Command replaces Control.</param>
    internal static void SetShortcutModifier(InputActionAsset asset, bool useCommandKey)
    {
        foreach (InputActionMap actionMap in asset.actionMaps)
        {
            foreach (InputAction action in actionMap.actions)
            {
                // Command+Tab belongs to the macOS application switcher.
                if (action.name is "NextWindow" or "PreviousWindow")
                    continue;
                bool hasControlDefault = action.bindings.Any(binding =>
                    binding.path == "<Keyboard>/ctrl"
                );
                if (!hasControlDefault)
                    continue;

                for (int index = 0; index < action.bindings.Count; index++)
                {
                    string path = action.bindings[index].path;
                    if (path == "<Keyboard>/ctrl")
                    {
                        if (useCommandKey)
                            action.ChangeBinding(index).WithPath("<Keyboard>/leftMeta");
                    }
                    else if (path == "<Keyboard>/leftMeta")
                    {
                        action.ChangeBinding(index).WithPath(string.Empty);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Creates the generated actions and selects the native desktop shortcut modifier.
    /// </summary>
    /// <returns>The configured player input actions.</returns>
    private PlayerInputActions CreateActions()
    {
        PlayerInputActions actions = new PlayerInputActions();
        bool useCommandKey =
            Application.platform == RuntimePlatform.OSXEditor
            || Application.platform == RuntimePlatform.OSXPlayer;
        SetShortcutModifier(actions.asset, useCommandKey);
        foreach (InputActionMap map in actions.asset.actionMaps)
            if (IsBindableMap(map.name))
                map.actionTriggered += HandleAction;
        if (isActiveAndEnabled)
            InputSystem.onEvent += CaptureWheel;
        return actions;
    }

    /// <summary>
    /// Keeps plain Escape available even if saved settings override Cancel.
    /// </summary>
    /// <param name="asset">The asset.</param>
    private static void RemoveReservedShortcutOverrides(InputActionAsset asset)
    {
        InputAction action = asset.FindAction("Global/CancelOrSettings", true);
        bool insidePrimaryChord = false;
        for (int index = 0; index < action.bindings.Count; index++)
        {
            InputBinding binding = action.bindings[index];
            if (!binding.isPartOfComposite)
            {
                insidePrimaryChord = binding.name == "PrimaryChord";
                if (binding.name == "Primary" || insidePrimaryChord)
                    action.RemoveBindingOverride(index);
                continue;
            }

            if (insidePrimaryChord)
                action.RemoveBindingOverride(index);
        }
    }
}
