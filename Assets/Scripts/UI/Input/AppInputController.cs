using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

/// <summary>
/// Routes global input actions to application-level runtime commands.
/// </summary>
public sealed class AppInputController : MonoBehaviour
{
    private readonly Stack<InputContext> _contextStack = new();
    private InputManager _inputManager;
    private CancelStack _cancelStack;
    private GameSessionManager _sessionManager;
    private Func<string, Task<bool>> _loadSave;
    private int _shortcutSuppressionCount;

    /// <summary>
    /// Occurs when global input requests the scene's Options menu.
    /// </summary>
    public event Action OptionsMenuRequested;

    /// <summary>
    /// Gets whether modal ownership, input capture, or text entry suppresses menu and gameplay shortcuts.
    /// </summary>
    public bool ShortcutsSuppressed =>
        _shortcutSuppressionCount > 0 || AreApplicationShortcutsSuppressed();

    /// <summary>
    /// Asks whether a scene interaction owns the pressed key.
    /// </summary>
    internal Func<Key, bool> IsKeyReserved { private get; set; }

    /// <summary>
    /// Gets the current input context.
    /// </summary>
    private InputContext CurrentContext =>
        _contextStack.Count > 0 ? _contextStack.Peek() : InputContext.None;

    /// <summary>
    /// Initializes the input context stack.
    /// </summary>
    private void Awake()
    {
        EnsureBaseContext();
    }

    /// <summary>
    /// Restores global input handling when the initialized controller becomes active again.
    /// </summary>
    private void OnEnable()
    {
        AttachInputActions();
    }

    /// <summary>
    /// Detaches global input before Unity suspends the controller or reloads scripts.
    /// </summary>
    private void OnDisable()
    {
        DetachInputActions();
    }

    /// <summary>
    /// Detaches global input handlers.
    /// </summary>
    private void OnDestroy()
    {
        DetachInputActions();
    }

    /// <summary>
    /// Connects this controller to input actions and runtime commands.
    /// </summary>
    /// <param name="inputManager">The input manager to listen to.</param>
    /// <param name="cancelStack">The cancel stack used before opening settings.</param>
    /// <param name="runtime">The runtime that receives global commands.</param>
    /// <param name="loadSave">Starts the application saved-game transition.</param>
    public void Initialize(
        InputManager inputManager,
        CancelStack cancelStack,
        GameSessionManager runtime,
        Func<string, Task<bool>> loadSave = null
    )
    {
        if (_inputManager != null)
            DetachInputActions();

        _inputManager = inputManager;
        _cancelStack = cancelStack;
        _sessionManager = runtime;
        _loadSave = loadSave;

        EnsureBaseContext();
        AttachInputActions();
    }

    /// <summary>
    /// Replaces the current input context.
    /// </summary>
    /// <param name="context">The context to make active.</param>
    public void SetContext(InputContext context)
    {
        _contextStack.Clear();
        _inputManager?.ResetWheel();
        _contextStack.Push(context);
    }

    /// <summary>
    /// Pushes an input context onto the context stack.
    /// </summary>
    /// <param name="context">The context to push.</param>
    public void PushContext(InputContext context)
    {
        _inputManager?.ResetWheel();
        _contextStack.Push(context);
    }

    /// <summary>
    /// Restores the previous input context.
    /// </summary>
    public void PopContext()
    {
        if (_contextStack.Count > 1)
        {
            _inputManager?.ResetWheel();
            _contextStack.Pop();
        }
    }

    /// <summary>
    /// Suppresses global menu and gameplay shortcuts until this independent input owner releases its lease.
    /// UI submission and cancellation routing remain available to the modal presentation.
    /// </summary>
    /// <returns>An idempotent lease that does not modify the scene's input context.</returns>
    public IDisposable SuppressShortcuts()
    {
        _inputManager?.ResetWheel();
        _shortcutSuppressionCount++;
        return new ShortcutSuppression(this);
    }

    /// <summary>
    /// Attaches global action handlers to the input action asset.
    /// </summary>
    private void AttachInputActions()
    {
        if (_inputManager == null)
            return;

        _inputManager.ShortcutInput -= HandleGlobalShortcut;
        _inputManager.ShortcutInput += HandleGlobalShortcut;
        _inputManager.SetGlobalActionsEnabled(true);
    }

    /// <summary>
    /// Detaches global action handlers from the input action asset.
    /// </summary>
    private void DetachInputActions()
    {
        if (_inputManager == null)
            return;

        _inputManager.ShortcutInput -= HandleGlobalShortcut;
        _inputManager.SetGlobalActionsEnabled(false);
    }

    /// <summary>
    /// Applies the current screen's input ownership to global shortcut presses.
    /// Modal cancellation remains available while other commands are suppressed.
    /// </summary>
    /// <param name="action">The shortcut that was pressed.</param>
    /// <param name="control">The button or wheel direction that triggered it.</param>
    /// <param name="complete">Whether this input has reached a full press or wheel step.</param>
    private void HandleGlobalShortcut(InputAction action, InputControl control, bool complete)
    {
        PlayerInputActions.GlobalActions global = _inputManager.Actions.Global;
        if (
            action.actionMap != global.Get()
            || AreApplicationShortcutsSuppressed()
            || action != global.CancelOrSettings && _shortcutSuppressionCount > 0
            || IsShortcutReserved(action, control)
        )
            return;

        if (action == global.CancelOrSettings)
        {
            if (complete && _cancelStack?.TryCancel() == true)
                UIInputFocus.ConsumeShortcut(control);
            return;
        }
        if (action != global.OpenGameMenu && CurrentContext == InputContext.Menu)
            return;

        UIInputFocus.ConsumeShortcut(control);
        if (!complete)
            return;
        if (action == global.OpenGameMenu)
            OptionsMenuRequested?.Invoke();
        else if (action == global.QuickSave)
            QuickSave();
        else if (action == global.QuickLoad)
            QuickLoad();
    }

    /// <summary>
    /// Saves the active game.
    /// </summary>
    private async void QuickSave()
    {
        try
        {
            if (_sessionManager != null)
                await _sessionManager.QuickSaveAsync();
        }
        catch (OperationCanceledException)
        {
            // Closing a coordinated session cancels requests whose completion is no longer known.
        }
    }

    /// <summary>
    /// Loads the quick save through the application transition.
    /// </summary>
    private async void QuickLoad()
    {
        try
        {
            if (_loadSave != null)
                await _loadSave(SaveGameManager.QuickSaveFileName);
        }
        catch (OperationCanceledException)
        {
            // Closing a coordinated session cancels requests whose completion is no longer known.
        }
    }

    /// <summary>
    /// Returns the next slower supported game speed.
    /// </summary>
    /// <param name="speed">The current game speed.</param>
    /// <returns>The next slower speed, bounded at paused.</returns>
    internal static TickSpeed GetSlowerGameSpeed(TickSpeed speed)
    {
        return GameManager.GetAdjacentGameSpeed(speed, false);
    }

    /// <summary>
    /// Returns the next faster supported game speed.
    /// </summary>
    /// <param name="speed">The current game speed.</param>
    /// <returns>The next faster speed, bounded at fast.</returns>
    internal static TickSpeed GetFasterGameSpeed(TickSpeed speed)
    {
        return GameManager.GetAdjacentGameSpeed(speed, true);
    }

    /// <summary>
    /// Gives the active window priority over application shortcuts.
    /// </summary>
    /// <param name="action">The shortcut that was pressed.</param>
    /// <param name="control">The control that triggered it.</param>
    /// <returns>Whether a scene interaction blocks this shortcut.</returns>
    internal bool IsShortcutReserved(InputAction action, InputControl control)
    {
        return control is KeyControl key
            && (
                key.keyCode is < Key.F1 or > Key.F7
                || InputManager.IsOriginalFunctionKey(action, key)
            )
            && IsKeyReserved?.Invoke(key.keyCode) == true;
    }

    /// <summary>
    /// Returns whether another UI interaction currently owns application shortcut input.
    /// </summary>
    /// <returns>True when application shortcut callbacks should ignore input.</returns>
    private bool AreApplicationShortcutsSuppressed()
    {
        return CurrentContext == InputContext.Cutscene
            || _inputManager?.AreApplicationShortcutsSuppressed == true
            || UIInputFocus.BlocksShortcuts;
    }

    /// <summary>
    /// Ensures the context stack always has a default context.
    /// </summary>
    private void EnsureBaseContext()
    {
        if (_contextStack.Count == 0)
            _contextStack.Push(InputContext.None);
    }

    /// <summary>
    /// Releases only the shortcut suppression owned by one modal lifetime.
    /// </summary>
    private sealed class ShortcutSuppression : IDisposable
    {
        private AppInputController _owner;

        /// <summary>
        /// Retains the input controller whose suppression has already been acquired.
        /// </summary>
        /// <param name="owner">The input controller owning the suppression count.</param>
        public ShortcutSuppression(AppInputController owner)
        {
            _owner = owner;
        }

        /// <summary>
        /// Releases this lease once, preserving any other owner's suppression and scene context.
        /// </summary>
        public void Dispose()
        {
            AppInputController owner = _owner;
            _owner = null;
            if (owner != null)
                if (--owner._shortcutSuppressionCount == 0)
                    owner._inputManager?.ResetWheel();
        }
    }
}
