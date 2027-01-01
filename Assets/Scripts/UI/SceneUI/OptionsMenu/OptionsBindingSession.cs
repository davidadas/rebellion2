using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Rebellion.Util.Logging;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

/// <summary>
/// Manages the controls list and input rebinding against authored binding slots.
/// </summary>
internal sealed class OptionsBindingSession : IDisposable
{
    private static string RestartMessage =>
        GameText.Get(
            "Options.RebindingFailed",
            "The shortcut change failed. Restart the game before changing shortcuts again."
        );

    private static readonly string[] _modifierControlPaths =
    {
        "<Keyboard>/ctrl",
        "<Keyboard>/shift",
        "<Keyboard>/alt",
        "<Keyboard>/leftCtrl",
        "<Keyboard>/rightCtrl",
        "<Keyboard>/leftShift",
        "<Keyboard>/rightShift",
        "<Keyboard>/leftAlt",
        "<Keyboard>/rightAlt",
        "<Keyboard>/leftMeta",
        "<Keyboard>/rightMeta",
    };

    private readonly InputManager _inputManager;
    private readonly List<OptionsBindingRow> _rows = new List<OptionsBindingRow>();
    private readonly List<BindingTarget> _targets = new List<BindingTarget>();
    private readonly Dictionary<
        InputControl,
        (string first, string second, bool overflow)
    > _candidateModifiers = new();
    private InputActionRebindingExtensions.RebindingOperation _operation;
    private InputAction _listeningAction;
    private InputBinding[] _previousActionOverrides;
    private UserInputSettings _input;
    private bool _rebindApplied;
    private string _pendingReset;
    private InputAction _conflictOldAction;
    private int _conflictOldIndex;
    private InputAction _editingAction;
    private bool _rebindOwnsShortcutInput;
    private bool _textEntryOwnsShortcutInput;
    private bool _shortcutReleaseScheduled;

    /// <summary>
    /// Raised after a binding override changes.
    /// </summary>
    internal event Action Changed;

    /// <summary>
    /// Raised when a new binding conflicts with an existing binding.
    /// </summary>
    internal event Action<string> ConflictRequested;

    /// <summary>
    /// Raised when listening or rendered binding state changes.
    /// </summary>
    internal event Action PresentationChanged;

    /// <summary>
    /// Raised after a failed edit is cleaned up, with a player-facing recovery message.
    /// </summary>
    internal event Action<string> Failed;

    /// <summary>
    /// Gets the current controls rows.
    /// </summary>
    internal IReadOnlyList<OptionsBindingRow> Rows => _rows;

    /// <summary>
    /// Gets the row currently listening for input, or negative one when idle.
    /// </summary>
    internal int ListeningRow { get; private set; } = -1;

    /// <summary>
    /// Gets whether the secondary slot is currently listening.
    /// </summary>
    internal bool ListeningSecondary { get; private set; }

    /// <summary>
    /// Gets whether a binding conflict is awaiting a decision.
    /// </summary>
    internal bool HasPendingConflict => _conflictOldAction != null || _pendingReset != null;

    /// <summary>
    /// Creates a binding editor for the supplied input manager.
    /// </summary>
    /// <param name="inputManager">The application input manager.</param>
    internal OptionsBindingSession(InputManager inputManager)
    {
        _inputManager = inputManager ?? throw new ArgumentNullException(nameof(inputManager));
    }

    /// <summary>
    /// Rebuilds the controls rows from the authored application and game-mode binding slots.
    /// </summary>
    /// <param name="input">The current settings draft when opening or reverting the page.</param>
    internal void Rebuild(UserInputSettings input)
    {
        _input = input;
        Rebuild();
    }

    /// <summary>
    /// Updates the rows after a binding change in the current draft.
    /// </summary>
    internal void Rebuild()
    {
        if (!EnsureBindingsAvailable())
            return;

        _rows.Clear();
        _targets.Clear();
        foreach (InputActionMap map in _inputManager.Asset.actionMaps)
        {
            if (!InputManager.IsBindableMap(map.name))
                continue;

            foreach (
                InputAction action in map.actions.OrderBy(action => GetSection(action.name).order)
            )
            {
                (BindingSlot primary, BindingSlot secondary) = GetBindingSlots(action);
                _rows.Add(
                    new OptionsBindingRow(
                        map.name,
                        GetActionLabel(action.name),
                        FormatSlot(action, primary),
                        FormatSlot(action, secondary),
                        primaryEditable: !InputManager.HasReservedPrimary(action),
                        section: GetSection(action.name).label,
                        customized: IsCustomized(action, primary, secondary)
                    )
                );
                _targets.Add(new BindingTarget(action, primary, secondary));
            }
        }
    }

    /// <summary>
    /// Starts listening for a replacement for one authored slot.
    /// </summary>
    /// <param name="row">The controls row.</param>
    /// <param name="secondary">Whether to edit the secondary slot.</param>
    internal void BeginRebind(int row, bool secondary)
    {
        if (!EnsureBindingsAvailable())
            return;

        if (
            _editingAction != null
            || _operation != null
            || HasPendingConflict
            || row < 0
            || row >= _targets.Count
        )
            return;

        BindingTarget target = _targets[row];
        if (target.Action == null)
            return;
        if (!secondary && InputManager.HasReservedPrimary(target.Action))
            return;

        try
        {
            _editingAction = target.Action;
            _previousActionOverrides = CaptureOverrides(target.Action);
            ListeningRow = row;
            ListeningSecondary = secondary;
            SetRebindShortcutInputOwnership(true);
            PresentationChanged?.Invoke();
            StartRebind(target.Action, secondary ? target.Secondary : target.Primary);
        }
        catch (Exception exception)
        {
            RecoverRebind(exception);
        }
    }

    /// <summary>
    /// Restores the authored defaults for one binding row.
    /// </summary>
    /// <param name="row">The controls row to restore.</param>
    /// <param name="original">Whether to restore the original game shortcut.</param>
    internal void RestoreDefault(int row, bool original = false)
    {
        if (!EnsureBindingsAvailable())
            return;

        if (_operation != null || HasPendingConflict || row < 0 || row >= _targets.Count)
            return;

        InputAction action = _targets[row].Action;
        if (action == null)
            return;

        RestoreDefaults(action.actionMap, action, original);
    }

    /// <summary>
    /// Replaces all editable shortcuts without touching camera preferences or UI navigation.
    /// </summary>
    /// <param name="input">The staged player settings.</param>
    /// <param name="original">Whether to use the original game's assignments.</param>
    internal void ApplyPreset(UserInputSettings input, bool original)
    {
        if (!EnsureBindingsAvailable() || _operation != null || HasPendingConflict)
            return;
        foreach (InputActionMap map in _inputManager.Asset.actionMaps)
            if (InputManager.IsBindableMap(map.name))
                RestoreMap(map, original);
        input.OriginalControls = original;
        Changed?.Invoke();
        Rebuild(input);
        PresentationChanged?.Invoke();
    }

    /// <summary>
    /// Clears custom bindings for the map together before applying preset differences.
    /// </summary>
    /// <param name="map">The editable action map.</param>
    /// <param name="original">Whether to use the original shortcuts.</param>
    private static void RestoreMap(InputActionMap map, bool original)
    {
        map.RemoveAllBindingOverrides();
        if (original)
            foreach (InputAction action in map.actions)
                ApplyOriginalShortcut(action);
    }

    /// <summary>
    /// Applies only the differences from the authored Rebellion 2 defaults.
    /// </summary>
    /// <param name="action">The action to reset.</param>
    private static void ApplyOriginalShortcut(InputAction action)
    {
        var (primary, secondary) = GetBindingSlots(action);
        Apply(primary, false);
        Apply(secondary, true);

        void Apply(BindingSlot slot, bool alternate)
        {
            var (key, modifier) = InputManager.OriginalShortcut(action.name, alternate);
            if (key != null)
                SetSlot(action, slot, key, modifier);
        }
    }

    /// <summary>
    /// Compares both key slots and aliases to the selected preset without changing live input.
    /// </summary>
    /// <param name="action">The action being displayed.</param>
    /// <param name="primary">The primary slot.</param>
    /// <param name="secondary">The alternate slot.</param>
    /// <returns>Whether a row reset would change this action.</returns>
    private bool IsCustomized(InputAction action, BindingSlot primary, BindingSlot secondary)
    {
        var bindings = action.bindings;
        var first =
            _input?.OriginalControls == true
                ? InputManager.OriginalShortcut(action.name, false)
                : default;
        var second =
            _input?.OriginalControls == true
                ? InputManager.OriginalShortcut(action.name, true)
                : default;
        for (int i = 0; i < bindings.Count; i++)
        {
            string expected = bindings[i].path;
            if (first.key != null)
                expected = ExpectedPath(primary, first.key, first.modifier, i, expected);
            if (second.key != null)
                expected = ExpectedPath(secondary, second.key, second.modifier, i, expected);
            if (
                !string.Equals(
                    expected ?? "",
                    bindings[i].effectivePath ?? "",
                    StringComparison.OrdinalIgnoreCase
                )
            )
                return true;
        }
        return false;

        static string ExpectedPath(
            BindingSlot slot,
            string key,
            string modifier,
            int index,
            string fallback
        )
        {
            if (index == slot.PlainIndex)
                return modifier == null ? key : null;
            if (index == slot.BindingIndex)
                return modifier == null ? null : key;
            return index == slot.ModifierIndex ? modifier : fallback;
        }
    }

    /// <summary>
    /// Applies an authored or captured shortcut using the same slot replacement rules.
    /// </summary>
    /// <param name="action">The action to update.</param>
    /// <param name="slot">The slot to update.</param>
    /// <param name="path">The main control path.</param>
    /// <param name="modifierPath">The optional modifier control.</param>
    /// <param name="secondModifier">The second modifier, if held.</param>
    private static void SetSlot(
        InputAction action,
        BindingSlot slot,
        string path,
        string modifierPath,
        string secondModifier = null
    )
    {
        bool chord = modifierPath != null && secondModifier == null;
        if (action.bindings[slot.CompositeIndex].overridePath != null)
            action.RemoveBindingOverride(slot.CompositeIndex);
        action.ApplyBindingOverride(slot.PlainIndex, modifierPath == null ? path : string.Empty);
        action.ApplyBindingOverride(slot.ModifierIndex, chord ? modifierPath : string.Empty);
        action.ApplyBindingOverride(slot.BindingIndex, chord ? path : string.Empty);
        int pair = slot.TwoModifiersIndex;
        if (
            pair >= 0
            && (
                secondModifier != null
                || !string.IsNullOrEmpty(action.bindings[pair + 1].effectivePath)
            )
        )
        {
            action.ApplyBindingOverride(
                pair + 2,
                secondModifier == null ? string.Empty : modifierPath
            );
            action.ApplyBindingOverride(pair + 3, secondModifier ?? string.Empty);
            action.ApplyBindingOverride(pair + 1, secondModifier == null ? string.Empty : path);
        }
        InputManager.DisableAliases(action, action.bindings[slot.PlainIndex].name);
    }

    /// <summary>
    /// Restores the selected page's key bindings to their authored defaults.
    /// </summary>
    /// <param name="mapName">The binding page's action map.</param>
    /// <param name="original">Whether to restore original shortcuts.</param>
    internal void RestoreMapDefaults(string mapName, bool original = false)
    {
        if (!EnsureBindingsAvailable() || !InputManager.IsBindableMap(mapName))
            return;

        if (_operation != null || HasPendingConflict)
            return;

        RestoreDefaults(_inputManager.Asset.FindActionMap(mapName, true), null, original);
    }

    /// <summary>
    /// Stages a reset that would displace shortcuts outside the reset scope.
    /// </summary>
    /// <param name="map">The selected page.</param>
    /// <param name="row">The selected action, or null for the entire page.</param>
    /// <param name="original">Whether to restore original shortcuts.</param>
    private void RestoreDefaults(InputActionMap map, InputAction row, bool original)
    {
        string previous = _inputManager.SaveBindingOverrides();
        if (row == null)
            RestoreMap(map, original);
        else
        {
            row.RemoveAllBindingOverrides();
            if (original)
                ApplyOriginalShortcut(row);
        }
        var conflicts = FindConflicts(
            (action, _) => row == null ? action.actionMap == map : action == row
        );
        if (conflicts.Count > 0)
        {
            foreach (var conflict in conflicts)
                InputManager.UnbindTopLevel(conflict.action, conflict.index);
            _pendingReset = _inputManager.SaveBindingOverrides();
            _inputManager.LoadBindingOverrides(previous);
            string names = string.Join(
                ", ",
                conflicts.Select(entry => GetActionLabel(entry.action.name)).Distinct()
            );
            ConflictRequested?.Invoke(
                GameText.Format(
                    "Options.ResetShortcuts",
                    $"Reset these shortcuts and clear conflicting bindings on {names}?"
                )
            );
            return;
        }
        PublishReset();
    }

    /// <summary>
    /// Refreshes the current draft after a confirmed reset.
    /// </summary>
    private void PublishReset()
    {
        Changed?.Invoke();
        Rebuild();
        PresentationChanged?.Invoke();
    }

    /// <summary>
    /// Accepts or rejects moving a conflicting binding to the new action.
    /// </summary>
    /// <param name="clearOld">Whether to clear the old action's binding.</param>
    internal void ResolveConflict(bool clearOld)
    {
        if (!HasPendingConflict)
            return;

        if (_pendingReset != null)
        {
            string reset = _pendingReset;
            _pendingReset = null;
            if (clearOld)
            {
                _inputManager.LoadBindingOverrides(reset);
                PublishReset();
            }
            return;
        }

        InputAction oldAction = _conflictOldAction;
        InputBinding[] oldOverrides = null;
        try
        {
            oldOverrides = CaptureOverrides(oldAction);
            if (clearOld)
            {
                InputManager.UnbindTopLevel(oldAction, _conflictOldIndex);
                Changed?.Invoke();
            }
            else
                RestoreOverrides(_editingAction, _previousActionOverrides);

            Rebuild();
            PresentationChanged?.Invoke();
            ClearEdit();
        }
        catch (Exception exception)
        {
            RecoverRebind(exception, oldAction, oldOverrides);
        }
    }

    /// <summary>
    /// Suppresses bindable actions while a text field owns keyboard input.
    /// </summary>
    /// <param name="active">Whether text entry is active.</param>
    internal void SetTextEntryActive(bool active)
    {
        _textEntryOwnsShortcutInput = active;
        if (active)
        {
            CancelScheduledShortcutRelease();
            ApplyShortcutSuppression();
        }
        else
            ReleaseShortcutSuppression();
    }

    /// <summary>
    /// Cancels the active interactive rebind operation.
    /// </summary>
    internal void CancelRebind()
    {
        try
        {
            _operation?.Cancel();
        }
        catch (Exception exception)
        {
            RecoverRebind(exception);
        }
    }

    /// <summary>
    /// Releases the active rebind operation and restores suppressed input state.
    /// </summary>
    public void Dispose()
    {
        try
        {
            StopCapture();
            RestoreOverrides(_editingAction, _previousActionOverrides);
        }
        catch (Exception exception)
        {
            RecoverRebind(exception);
        }
        finally
        {
            ClearEdit();
            _textEntryOwnsShortcutInput = false;
            CancelScheduledShortcutRelease();
            ReleaseShortcutSuppression();
        }
    }

    /// <summary>
    /// Creates an unbound listening action so modifier presses are not committed as the base key.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="slot">The slot.</param>
    private void StartRebind(InputAction action, BindingSlot slot)
    {
        _rebindApplied = false;
        _candidateModifiers.Clear();
        _listeningAction = new InputAction(type: InputActionType.Value);

        _operation = _listeningAction
            .PerformInteractiveRebinding()
            .WithRebindAddingNewBinding()
            // Capture keys, buttons and directional wheel axes. Unity resets scroll
            // before the rebind settles, so the vector and raw axes lose direction.
            .WithExpectedControlType<AxisControl>()
            .WithControlsExcluding("<Mouse>/scroll/x")
            .WithControlsExcluding("<Mouse>/scroll/y")
            .WithControlsExcluding("<Mouse>/scroll/left")
            .WithControlsExcluding("<Mouse>/scroll/right")
            // Allow Escape chords wherever Escape is routed through the global actions.
            .WithCancelingThrough(
                action.actionMap.name == "Tactical" || IsModifierAction(action.name)
                    ? "<Keyboard>/escape"
                    : string.Empty
            )
            .WithControlsExcluding("<Keyboard>/anyKey")
            .WithControlsExcluding("<Mouse>/leftButton")
            .WithControlsExcluding("<Mouse>/rightButton")
            .WithControlsExcluding("<Pointer>/delta")
            .WithControlsExcluding("<Pointer>/position")
            .WithControlsExcluding("<Pointer>/press");
        // The temporary listening action is not part of the player's control scheme.
        // Limit it to the same devices so pen pressure or a drifting stick cannot win capture.
        foreach (var device in _inputManager.Actions.KeyboardMouseScheme.deviceRequirements)
            _operation.WithControlsHavingToMatchPath(device.controlPath);

        // These actions are polled for the duration of a hold. A wheel tick
        // cannot keep a modifier down or move the camera for a predictable time.
        if (IsModifierAction(action.name) || InputManager.IsCameraMovement(action.name))
            _operation
                .WithControlsExcluding("<Mouse>/scroll/up")
                .WithControlsExcluding("<Mouse>/scroll/down");
        if (!IsModifierAction(action.name))
        {
            foreach (string path in _modifierControlPaths)
                _operation.WithControlsExcluding(path);
        }

        _operation
            .OnApplyBinding((_, path) => ApplyRebindPath(action, slot, path))
            .OnCancel(_ => FinishRebind(action, slot, false))
            .OnComplete(_ => FinishRebind(action, slot, true))
            .Start();

        // Observe each event after Unity has added its candidates, before capture settles.
        InputSystem.onEvent += CaptureCandidateModifiers;
    }

    /// <summary>
    /// Remembers the modifier held when each control first becomes a rebind candidate.
    /// </summary>
    /// <param name="eventPtr">The input event that supplied the candidates.</param>
    /// <param name="device">The device supplying the event.</param>
    private void CaptureCandidateModifiers(InputEventPtr eventPtr, InputDevice device)
    {
        if (_operation == null || !eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())
            return;

        var modifier = GetPressedModifiers(device as Keyboard ?? Keyboard.current, eventPtr);
        foreach (InputControl control in _operation.candidates)
        {
            if (!_candidateModifiers.TryAdd(control, modifier))
                continue;
            if (control is KeyControl { keyCode: Key.Escape } && modifier.first == null)
            {
                _operation.Cancel();
                return;
            }
        }
    }

    /// <summary>
    /// Applies a captured key to either the plain or modifier-composite alternative.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="path">The path.</param>
    private void ApplyRebindPath(InputAction action, BindingSlot slot, string path)
    {
        try
        {
            (string first, string second, bool overflow) modifiers = default;
            if (!IsModifierAction(action.name))
                _candidateModifiers.TryGetValue(_operation.selectedControl, out modifiers);
            if (modifiers.overflow)
                return;
            SetSlot(action, slot, path, modifiers.first, modifiers.second);
            _rebindApplied = true;
        }
        catch (Exception exception)
        {
            RecoverRebind(exception);
        }
    }

    /// <summary>
    /// Finalizes a rebind and asks for confirmation when its active signature is duplicated.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="completed">Whether completed.</param>
    private void FinishRebind(InputAction action, BindingSlot slot, bool completed)
    {
        if (_editingAction != action)
            return;

        try
        {
            StopCapture();
            if (!completed || !_rebindApplied)
            {
                if (_rebindApplied)
                    RestoreOverrides(action, _previousActionOverrides);
                Rebuild();
                PresentationChanged?.Invoke();
                ClearEdit();
                if (completed)
                    NotifyFailure(GameText.Label("Use at most two modifier keys for a shortcut."));
                return;
            }

            int activeIndex = GetActiveTopLevelIndex(action, slot);
            var (other, otherIndex) = FindConflicts(
                    (candidate, index) => candidate == action && index == activeIndex
                )
                .FirstOrDefault();
            if (other != null)
            {
                _conflictOldAction = other;
                _conflictOldIndex = otherIndex;
                Rebuild();
                PresentationChanged?.Invoke();
                ConflictRequested?.Invoke(
                    GameText.Format(
                        "Options.BindingConflict",
                        $"That input is already bound to \"{GetActionLabel(other.name)}\". Move it here and clear the old binding?"
                    )
                );
                return;
            }

            Changed?.Invoke();
            Rebuild();
            PresentationChanged?.Invoke();
            ClearEdit();
        }
        catch (Exception exception)
        {
            RecoverRebind(exception);
        }
    }

    /// <summary>
    /// Releases capture resources and listening state even when disposal fails.
    /// </summary>
    private void StopCapture()
    {
        InputSystem.onEvent -= CaptureCandidateModifiers;
        _candidateModifiers.Clear();
        InputActionRebindingExtensions.RebindingOperation operation = _operation;
        InputAction listeningAction = _listeningAction;
        _operation = null;
        _listeningAction = null;
        ListeningRow = -1;
        ListeningSecondary = false;
        try
        {
            operation?.Dispose();
        }
        finally
        {
            try
            {
                listeningAction?.Dispose();
            }
            finally
            {
                SetRebindShortcutInputOwnership(false);
            }
        }
    }

    /// <summary>
    /// Rolls back a failed shortcut edit and reports recovery after releasing capture ownership.
    /// </summary>
    /// <param name="exception">The edit failure.</param>
    /// <param name="oldAction">The action displaced during conflict resolution.</param>
    /// <param name="oldOverrides">The displaced action's overrides before resolution.</param>
    private void RecoverRebind(
        Exception exception,
        InputAction oldAction = null,
        InputBinding[] oldOverrides = null
    )
    {
        List<Exception> failures = new() { exception };
        bool restored = TryRecover(StopCapture, failures);
        restored &= TryRecover(() => RestoreOverrides(oldAction, oldOverrides), failures);
        restored &= TryRecover(
            () => RestoreOverrides(_editingAction, _previousActionOverrides),
            failures
        );
        ClearEdit();
        restored &= TryRecover(Rebuild, failures);
        if (!restored)
            _inputManager.RequireInputRestart();
        // Notification errors must not change whether the binding state was restored.
        TryRecover(() => PresentationChanged?.Invoke(), failures);
        Exception failure = failures.Count == 1 ? exception : new AggregateException(failures);
        GameLogger.Log($"Shortcut rebinding failed: {failure}", GameLogger.LogLevel.Error);
        NotifyFailure(
            restored
                ? GameText.Get(
                    "Options.BindingRestored",
                    "Couldn't change this shortcut. Your previous bindings were restored. Try again."
                )
                : RestartMessage
        );
    }

    /// <summary>
    /// Rejects further binding access after an unrecoverable edit while keeping settings available.
    /// </summary>
    /// <returns>Whether the current runtime bindings remain available for editing.</returns>
    private bool EnsureBindingsAvailable()
    {
        if (!_inputManager.RequiresInputRestart)
            return true;
        NotifyFailure(RestartMessage);
        return false;
    }

    /// <summary>
    /// Presents a binding failure without allowing notification errors to escape cleanup.
    /// </summary>
    /// <param name="message">The player-facing recovery message.</param>
    private void NotifyFailure(string message)
    {
        try
        {
            Failed?.Invoke(message);
        }
        catch (Exception notificationException)
        {
            GameLogger.Log(
                $"Shortcut error notification failed: {notificationException}",
                GameLogger.LogLevel.Error
            );
        }
    }

    /// <summary>
    /// Attempts one recovery step without skipping the remaining cleanup steps on failure.
    /// </summary>
    /// <param name="recover">The recovery step.</param>
    /// <param name="failures">The collected edit and recovery failures.</param>
    /// <returns>Whether the recovery step completed.</returns>
    private static bool TryRecover(Action recover, ICollection<Exception> failures)
    {
        try
        {
            recover();
            return true;
        }
        catch (Exception exception)
        {
            failures.Add(exception);
            return false;
        }
    }

    /// <summary>
    /// Finds assignments outside an edit that would also respond to the edited keys.
    /// </summary>
    /// <param name="edited">Whether a binding belongs to this edit.</param>
    /// <returns>The bindings displaced by accepting the edit.</returns>
    private List<(InputAction action, int index)> FindConflicts(Func<InputAction, int, bool> edited)
    {
        var bindings = _inputManager.ActiveShortcuts().ToList();
        var incoming = bindings
            .Where(entry => edited(entry.action, entry.index))
            .Select(entry => entry.signature)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return bindings
            .Where(entry =>
                !edited(entry.action, entry.index) && incoming.Contains(entry.signature)
            )
            .Select(entry => (entry.action, entry.index))
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// Captures every binding override on an action for cancellation and conflict rejection.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <returns>The result of capture overrides.</returns>
    private static InputBinding[] CaptureOverrides(InputAction action)
    {
        InputBinding[] result = new InputBinding[action.bindings.Count];
        for (int index = 0; index < action.bindings.Count; index++)
            result[index] = action.bindings[index];
        return result;
    }

    /// <summary>
    /// Restores a previously captured set of binding overrides.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="overrides">The overrides.</param>
    private static void RestoreOverrides(InputAction action, IReadOnlyList<InputBinding> overrides)
    {
        if (action == null || overrides == null)
            return;

        if (action.bindings.Count != overrides.Count)
            throw new InvalidOperationException(
                "Shortcut bindings changed during the edit and could not be restored."
            );

        for (int index = 0; index < overrides.Count; index++)
            if (action.bindings[index].id != overrides[index].id)
                throw new InvalidOperationException(
                    "Shortcut bindings changed during the edit and could not be restored."
                );

        action.RemoveAllBindingOverrides();
        for (int index = 0; index < overrides.Count; index++)
            action.ApplyBindingOverride(index, overrides[index]);
    }

    /// <summary>
    /// Clears the completed edit, pending conflict, and rollback snapshot.
    /// </summary>
    private void ClearEdit()
    {
        _pendingReset = null;
        _conflictOldAction = null;
        _editingAction = null;
        _conflictOldIndex = -1;
        _previousActionOverrides = null;
        _rebindApplied = false;
    }

    /// <summary>
    /// Acquires or releases exclusive shortcut ownership for interactive rebinding.
    /// </summary>
    /// <param name="active">Whether an interactive rebind owns shortcut input.</param>
    private void SetRebindShortcutInputOwnership(bool active)
    {
        _rebindOwnsShortcutInput = active;
        if (active)
        {
            CancelScheduledShortcutRelease();
            ApplyShortcutSuppression();
            return;
        }

        if (!_textEntryOwnsShortcutInput)
            ScheduleShortcutRelease();
    }

    /// <summary>
    /// Marks application shortcuts as suppressed while an editor owns keyboard input.
    /// </summary>
    private void ApplyShortcutSuppression()
    {
        _inputManager.SetApplicationShortcutsSuppressed(true);
    }

    /// <summary>
    /// Restores shortcuts after the input event that ended capture has been fully dispatched.
    /// </summary>
    private void ScheduleShortcutRelease()
    {
        if (_shortcutReleaseScheduled)
            return;

        _shortcutReleaseScheduled = true;
        InputSystem.onAfterUpdate += HandleInputUpdateFinished;
    }

    /// <summary>
    /// Releases shortcut ownership at a stable input-system update boundary.
    /// </summary>
    private void HandleInputUpdateFinished()
    {
        CancelScheduledShortcutRelease();
        ReleaseShortcutSuppression();
    }

    /// <summary>
    /// Removes a pending shortcut-restore callback.
    /// </summary>
    private void CancelScheduledShortcutRelease()
    {
        if (!_shortcutReleaseScheduled)
            return;

        InputSystem.onAfterUpdate -= HandleInputUpdateFinished;
        _shortcutReleaseScheduled = false;
    }

    /// <summary>
    /// Allows application shortcuts after exclusive keyboard input ends.
    /// </summary>
    private void ReleaseShortcutSuppression()
    {
        if (_rebindOwnsShortcutInput || _textEntryOwnsShortcutInput)
            return;

        _inputManager.SetApplicationShortcutsSuppressed(false);
    }

    /// <summary>
    /// Reads modifiers in a fixed order so equivalent shortcuts compare equally.
    /// </summary>
    /// <param name="keyboard">The candidate's keyboard or the active keyboard for another device.</param>
    /// <param name="eventPtr">The candidate's state event.</param>
    /// <returns>The two modifier paths and whether more than two were held.</returns>
    private static (string first, string second, bool overflow) GetPressedModifiers(
        Keyboard keyboard,
        InputEventPtr eventPtr
    )
    {
        if (keyboard == null)
            return default;
        string first = null;
        string second = null;
        bool overflow = false;
        Capture(keyboard.leftCtrlKey, keyboard.rightCtrlKey, "<Keyboard>/ctrl");
        Capture(keyboard.leftShiftKey, keyboard.rightShiftKey, "<Keyboard>/shift");
        Capture(keyboard.leftAltKey, keyboard.rightAltKey, "<Keyboard>/alt");
        Capture(
            keyboard.leftMetaKey,
            keyboard.rightMetaKey,
            IsModifierPressed(keyboard.rightMetaKey, eventPtr)
                ? "<Keyboard>/rightMeta"
                : "<Keyboard>/leftMeta"
        );
        return (first, second, overflow);

        void Capture(ButtonControl left, ButtonControl right, string path)
        {
            if (!IsModifierPressed(left, eventPtr) && !IsModifierPressed(right, eventPtr))
                return;
            if (first == null)
                first = path;
            else if (second == null)
                second = path;
            else
                overflow = true;
        }
    }

    /// <summary>
    /// Reads a modifier from its event, retaining held state when that event omits the control.
    /// </summary>
    /// <param name="control">The modifier key.</param>
    /// <param name="eventPtr">The candidate's state event.</param>
    /// <returns>Whether the modifier was held for the candidate.</returns>
    private static bool IsModifierPressed(ButtonControl control, InputEventPtr eventPtr)
    {
        return
            eventPtr.deviceId == control.device.deviceId
            && control.ReadValueFromEvent(eventPtr, out float value)
            ? value >= control.pressPointOrDefault
            : control.isPressed;
    }

    /// <summary>
    /// Gets the two named binding slots authored for an action.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <returns>The requested binding slots.</returns>
    private static (BindingSlot primary, BindingSlot secondary) GetBindingSlots(InputAction action)
    {
        return (GetBindingSlot(action, "Primary"), GetBindingSlot(action, "Secondary"));
    }

    /// <summary>
    /// Resolves one plain/composite binding pair by its authored slot name.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="name">The name.</param>
    /// <returns>The requested binding slot.</returns>
    private static BindingSlot GetBindingSlot(InputAction action, string name)
    {
        int plain = -1;
        int composite = -1;
        int pair = -1;
        int modifier = -1;
        int key = -1;
        for (int index = 0; index < action.bindings.Count; index++)
        {
            InputBinding binding = action.bindings[index];
            if (!binding.isPartOfComposite && binding.name == name)
                plain = index;
            if (binding.isComposite && binding.name == name + "TwoModifiers")
                pair = index;
            if (!binding.isPartOfComposite && binding.name == name + "Chord")
            {
                composite = index;
                for (int part = index + 1; part < action.bindings.Count; part++)
                {
                    InputBinding compositePart = action.bindings[part];
                    if (!compositePart.isPartOfComposite)
                        break;
                    if (compositePart.name == "Modifier")
                        modifier = part;
                    else if (compositePart.name == "Binding")
                        key = part;
                }
            }
        }

        if (plain < 0 || composite < 0 || modifier < 0 || key < 0)
            throw new InvalidOperationException($"Action '{action}' is missing its {name} slot.");
        if (
            !IsModifierAction(action.name)
            && !(InputManager.HasReservedPrimary(action) && name == "Primary")
            && (
                pair < 0
                || pair + 3 >= action.bindings.Count
                || action.bindings[pair + 1].name != "Binding"
                || action.bindings[pair + 2].name != "Modifier1"
                || action.bindings[pair + 3].name != "Modifier2"
            )
        )
            throw new InvalidOperationException(
                $"Action '{action}' is missing its {name} two-modifier slot."
            );
        return new BindingSlot(plain, composite, modifier, key, pair);
    }

    /// <summary>
    /// Returns the active top-level alternative for a slot.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The requested active top level index.</returns>
    private static int GetActiveTopLevelIndex(InputAction action, BindingSlot slot)
    {
        if (!string.IsNullOrEmpty(action.bindings[slot.PlainIndex].effectivePath))
            return slot.PlainIndex;
        if (
            slot.TwoModifiersIndex >= 0
            && !string.IsNullOrEmpty(action.bindings[slot.TwoModifiersIndex + 1].effectivePath)
        )
            return slot.TwoModifiersIndex;
        return slot.CompositeIndex;
    }

    /// <summary>
    /// Formats the active alternative in one binding slot for the Options table.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The formatted slot.</returns>
    private static string FormatSlot(InputAction action, BindingSlot slot)
    {
        InputBinding plain = action.bindings[slot.PlainIndex];
        string caption = string.IsNullOrEmpty(plain.effectivePath)
            ? string.Empty
            : ShortenPath(plain.effectivePath);
        string aliasName = plain.name + "Alias";
        foreach (InputBinding binding in action.bindings)
            if (binding.name == aliasName && !string.IsNullOrEmpty(binding.effectivePath))
                caption +=
                    (caption.Length == 0 ? string.Empty : " / ")
                    + ShortenPath(binding.effectivePath);
        if (caption.Length > 0)
            return caption;

        int composite = GetActiveTopLevelIndex(action, slot);
        string signature = InputManager.GetBindingSignature(action, composite);
        return string.IsNullOrEmpty(signature)
            ? GameText.Label("UNBOUND")
            : string.Join("+", signature.Split('+').Select(ShortenPath));
    }

    /// <summary>
    /// Converts one control path to its compact human-readable display form.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The result of shorten path.</returns>
    private static string ShortenPath(string path)
    {
        if (path == "<Keyboard>/rightMeta")
            return GameText.Label("R CMD");
        if (path == "<Keyboard>/leftMeta")
            return "CMD";
        if (path == "<Mouse>/scroll/up")
            return GameText.Label("WHEEL UP");
        if (path == "<Mouse>/scroll/down")
            return GameText.Label("WHEEL DOWN");

        string display = InputControlPath.ToHumanReadableString(
            path,
            InputControlPath.HumanReadableStringOptions.OmitDevice,
            control: Keyboard.current
        );
        if (!IsReadableKeyName(display))
            display = InputControlPath.ToHumanReadableString(
                path,
                InputControlPath.HumanReadableStringOptions.OmitDevice
            );
        return ShortenKey(display);
    }

    /// <summary>
    /// Checks whether a platform key name can be displayed as a shortcut caption.
    /// </summary>
    /// <param name="name">The platform key name.</param>
    /// <returns>True when the name contains visible text and no control characters.</returns>
    private static bool IsReadableKeyName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        foreach (char character in name)
            if (char.IsControl(character))
                return false;
        return true;
    }

    /// <summary>
    /// Checks whether an action intentionally binds a modifier as its complete input.
    /// </summary>
    /// <param name="actionName">The action name.</param>
    /// <returns>True when the modifier action condition is met; otherwise false.</returns>
    private static bool IsModifierAction(string actionName)
    {
        return actionName is "MultiSelectModifier" or "RangeSelectModifier" or "PanBoost";
    }

    /// <summary>
    /// Shortens a human-readable key name for the compact binding columns.
    /// </summary>
    /// <param name="display">The display.</param>
    /// <returns>The result of shorten key.</returns>
    private static string ShortenKey(string display)
    {
        if (string.IsNullOrWhiteSpace(display))
            return GameText.Label("UNBOUND");
        return display
            .ToUpperInvariant()
            .Replace("ESCAPE", "ESC")
            .Replace("LEFT ", "L ")
            .Replace("RIGHT ", "R ")
            .Replace("CONTROL", "CTRL")
            .Replace("COMMAND", "CMD")
            .Replace("DELETE", "DEL")
            .Replace("INSERT", "INS")
            .Replace("BACKSPACE", "BKSP")
            .Replace("PAGE UP", "PG UP")
            .Replace("PAGE DOWN", "PG DN")
            .Replace("NUMPAD ", "NUM ");
    }

    /// <summary>
    /// Inserts spaces at semantic boundaries in an authored action name.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>The result of humanize.</returns>
    private static string Humanize(string name)
    {
        if (string.IsNullOrEmpty(name))
            return string.Empty;

        StringBuilder builder = new StringBuilder(name.Length + 8);
        for (int index = 0; index < name.Length; index++)
        {
            char value = name[index];
            char previous = index > 0 ? name[index - 1] : '\0';
            bool boundary =
                index > 0
                && (
                    (char.IsUpper(value) && !char.IsUpper(previous))
                    || (char.IsDigit(value) && !char.IsDigit(previous))
                    || (char.IsLetter(value) && char.IsDigit(previous))
                );
            if (boundary)
                builder.Append(' ');
            builder.Append(value);
        }
        return builder.ToString();
    }

    /// <summary>
    /// Groups related commands without changing their stored action IDs or slot indices.
    /// </summary>
    /// <param name="name">The input action name.</param>
    /// <returns>The display order and section caption within the action map.</returns>
    private static (int order, string label) GetSection(string name) =>
        name switch
        {
            "CancelOrSettings" or "OpenGameMenu" or "QuickSave" or "QuickLoad" => (0, ""),
            "PauseGame" or "IncreaseGameSpeed" or "DecreaseGameSpeed" or "OpenChat" or "QuitGame" =>
                (0, GameText.Label("Campaign")),
            "MultiSelectModifier"
            or "RangeSelectModifier"
            or "OpenMissionSetup"
            or "IssueMoveOrder"
            or "ConfirmMoveOrder"
            or "DestroySelectedUnits"
            or "ShowUnitStatus" => (1, GameText.Label("Units and orders")),
            "NextWindow"
            or "PreviousWindow"
            or "CloseAllWindows"
            or "PreviousTab"
            or "NextTab"
            or "NavigateUp"
            or "NavigateDown"
            or "SelectFirstRow"
            or "SelectLastRow"
            or "IncreaseBuildQuantity"
            or "DecreaseBuildQuantity"
            or "ScrollPageUp"
            or "ScrollPageDown"
            or "ReturnToIndex" => (2, GameText.Label("Windows and lists")),
            "OpenSystemFinder"
            or "OpenFleetFinder"
            or "OpenPersonnelFinder"
            or "OpenPlanetFinder"
            or "OpenAllMessages"
            or "OpenEncyclopedia" => (3, GameText.Label("Finders and reports")),
            _ when name.StartsWith("Show", StringComparison.Ordinal) => (
                5,
                GameText.Label("Galaxy overlays")
            ),
            _ when name.StartsWith("BookmarkSlot", StringComparison.Ordinal) => (
                6,
                GameText.Label("Bookmarks")
            ),
            _ when name.StartsWith("SelectTaskForce", StringComparison.Ordinal) => (
                2,
                GameText.Label("Task forces")
            ),
            _ when name.StartsWith("Follow", StringComparison.Ordinal) => (
                3,
                GameText.Label("Follow camera")
            ),
            "AttackNearest" or "NextShip" or "PreviousShip" => (
                0,
                GameText.Label("Orders and selection")
            ),
            _ when name.StartsWith("Pan", StringComparison.Ordinal)
                    || name.StartsWith("Orbit", StringComparison.Ordinal)
                    || name.StartsWith("Zoom", StringComparison.Ordinal)
                    || name.EndsWith("Camera", StringComparison.Ordinal)
                    || name == "FocusSelection" => (1, GameText.Label("Camera")),
            _ => (4, GameText.Label("Advisor")),
        };

    /// <summary>
    /// Returns the player-facing label for one authored input action.
    /// </summary>
    /// <param name="actionName">The authored input action name.</param>
    /// <returns>The label displayed by the Controls page.</returns>
    private string GetActionLabel(string actionName)
    {
        return actionName switch
        {
            "CancelOrSettings" => GameText.Label("Cancel"),
            "OpenPlanetFinder" => GameText.Label("Open Troop Finder"),
            "PauseGame" => _input?.OriginalControls == true
                ? GameText.Label("Pause")
                : GameText.Label("Pause / Resume"),
            "QuitGame" => GameText.Label("Quit to Desktop"),
            "DestroySelectedUnits" => GameText.Label("Scrap Selected Units"),
            "ShowFleetsEnroute" => GameText.Label("Show Fleets En Route"),
            "ShowIdleConstructionYards" => GameText.Label("Idle Construction Yards"),
            "ShowIdleTrainingFacilities" => GameText.Label("Idle Training Facilities"),
            "ShowPlanetaryDefenseBatteries" => GameText.Label("Planetary Defense Batteries"),
            "ShowPlanetaryShieldGenerators" => GameText.Label("Planetary Shields"),
            "ShowUnitShieldGenerators" => GameText.Label("Unit Shield Generators"),
            "ShowAvailableRawMaterial" => GameText.Label("Available Raw Material"),
            "AgentAdvice" => GameText.Label("Advisor Advice"),
            "MultiSelectModifier" => GameText.Label("Toggle Selection Modifier"),
            "RangeSelectModifier" => GameText.Label("Range Selection Modifier"),
            "PanBoost" => GameText.Label("Pan & Orbit Boost"),
            "AdvisorBuildShips" => GameText.Label("Build Ships"),
            "AdvisorBuildTroops" => GameText.Label("Build Troops"),
            "AdvisorBuildFacilities" => GameText.Label("Build Facilities"),
            _ => GameText.Label(Humanize(actionName)),
        };
    }

    /// <summary>
    /// Identifies the authored plain and modifier-composite alternatives for one logical slot.
    /// </summary>
    private readonly struct BindingSlot
    {
        internal readonly int PlainIndex;
        internal readonly int CompositeIndex;
        internal readonly int ModifierIndex;
        internal readonly int BindingIndex;
        internal readonly int TwoModifiersIndex;

        /// <summary>
        /// Creates an authored binding-slot index set.
        /// </summary>
        /// <param name="plainIndex">The plain index.</param>
        /// <param name="compositeIndex">The composite index.</param>
        /// <param name="modifierIndex">The modifier index.</param>
        /// <param name="bindingIndex">The binding index.</param>
        /// <param name="twoModifiersIndex">The optional two-modifier composite.</param>
        internal BindingSlot(
            int plainIndex,
            int compositeIndex,
            int modifierIndex,
            int bindingIndex,
            int twoModifiersIndex
        )
        {
            PlainIndex = plainIndex;
            CompositeIndex = compositeIndex;
            ModifierIndex = modifierIndex;
            BindingIndex = bindingIndex;
            TwoModifiersIndex = twoModifiersIndex;
        }
    }

    /// <summary>
    /// Associates a controls row with its action and two logical slots.
    /// </summary>
    private readonly struct BindingTarget
    {
        internal readonly InputAction Action;
        internal readonly BindingSlot Primary;
        internal readonly BindingSlot Secondary;

        /// <summary>
        /// Creates a row binding target.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="primary">The primary.</param>
        /// <param name="secondary">The secondary.</param>
        internal BindingTarget(InputAction action, BindingSlot primary, BindingSlot secondary)
        {
            Action = action;
            Primary = primary;
            Secondary = secondary;
        }
    }
}
