using System;
using Rebellion.Game.Combat;
using Rebellion.Tactical;
using Rebellion.Tactical.Rendering;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Vector3N = System.Numerics.Vector3;

namespace Rebellion.UI.SceneUI.TacticalCombat
{
    public sealed partial class TacticalCombatController : IDisposable
    {
        private const float _keyboardPanSpeed = 0.35f;
        private const float _keyboardOrbitStepsPerSecond = 10f;
        private const float _mouseOrbitStepsPerViewport = 24f;
        private static readonly (string Action, TacticalCombatControl Control)[] _cameraShortcuts =
        {
            ("ZoomIn", TacticalCombatControl.CameraZoomIn),
            ("ZoomOut", TacticalCombatControl.CameraZoomOut),
            ("FocusSelection", TacticalCombatControl.FocusCamera),
            ("SaveCamera", TacticalCombatControl.SaveCamera),
            ("RestoreCamera", TacticalCombatControl.RestoreCamera),
        };

        private bool CanUseBattleInput =>
            _ready
            && !_disposed
            && !_completing
            && !_applicationMenuOpen
            && !_session.IsComplete
            && _session.PendingAttackRunMovie == null;

        /// <summary>
        /// Transfers battle input ownership to or from the application menu without changing pause state.
        /// </summary>
        /// <param name="open">Whether an application menu currently owns user input.</param>
        public void SetApplicationMenuOpen(bool open)
        {
            _applicationMenuOpen = open;
            if (open)
            {
                _view.CancelViewportSelection();
                if (_ready)
                    _view.Renderer.CancelZoom();
                foreach (TacticalCombatHudControl definition in TacticalCombatHudLayout.Controls)
                    if (TryCameraControl(definition.Control, out _))
                        _view.ApplyFrameKeyboardActivation(definition.Control, false);
            }
            if (!open)
                CaptureHeldKeys();
            RefreshControls();
        }

        /// <summary>
        /// Captures held keys when battle input resumes so the same press cannot reopen or traverse a panel.
        /// </summary>
        private void CaptureHeldKeys()
        {
            _inspectionKeyHeld = Keyboard.current?.tabKey.isPressed == true;
            _escapeKeyHeld = Keyboard.current?.escapeKey.isPressed == true;
        }

        /// <summary>
        /// Routes native camera and direct-command transitions while preserving their distinct release semantics.
        /// </summary>
        /// <param name="key">The native keyboard key.</param>
        /// <param name="pressed">Whether this is a key-down event.</param>
        /// <returns>Whether the battle currently owns the addressed transition.</returns>
        private bool HandleKeyboardEvent(KeyCode key, bool pressed)
        {
            if (key == KeyCode.Tab && !pressed)
                _inspectionKeyHeld = false;
            if (key == KeyCode.Escape && !pressed)
                _escapeKeyHeld = false;
            if (!CanUseBattleInput)
                return false;
            if (key == KeyCode.Escape)
            {
                if (pressed && !_escapeKeyHeld)
                {
                    _escapeKeyHeld = true;
                    MenuControlRequested?.Invoke(TacticalCombatControl.OpenOptions);
                }
                return true;
            }
            if (
                _tacticalInput == null
                && TacticalCombatKeyboard.TryGetCameraControl(
                    key,
                    out TacticalCombatControl control
                )
            )
            {
                _view.ApplyFrameKeyboardActivation(control, pressed);
                return true;
            }
            if (key == KeyCode.Tab)
            {
                if (pressed && _inspectionKeyHeld)
                    return true;
                _inspectionKeyHeld = pressed;
                Keyboard keyboard = Keyboard.current;
                bool shift =
                    keyboard != null
                    && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
                _view.HandleInspectionKey(Key.Tab, pressed, shift);
                if (pressed)
                    _view.HandleInspectionKey(Key.Tab, false, shift);
                return true;
            }
            if (key == KeyCode.Space)
            {
                if (pressed)
                    _session.Selection.QueueNearestTarget();
                return true;
            }
            if (TacticalCombatKeyboard.TryGetObjectCategoryControl(key, out control))
            {
                if (pressed)
                {
                    _view.ClearCategoryKeyboardState();
                    _view.ApplyFrameKeyboardActivation(control, true);
                }
                return true;
            }
            if (pressed && TacticalCombatKeyboard.TryGetCameraCategory(key, out int category))
            {
                _view.Renderer.ShowCategory(category);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Applies a shared shortcut transition to its camera button.
        /// </summary>
        /// <param name="context">The Input System action transition.</param>
        private void HandleCameraShortcut(InputAction.CallbackContext context)
        {
            if (!CanUseBattleInput || (!context.performed && !context.canceled))
                return;
            foreach ((string action, TacticalCombatControl button) in _cameraShortcuts)
            {
                if (context.action.name != action)
                    continue;
                _view.ApplyFrameKeyboardActivation(button, context.performed);
                return;
            }
        }

        /// <summary>
        /// Routes primary-camera controls while retaining the selected participant's live focus.
        /// </summary>
        /// <param name="command">The requested camera operation.</param>
        /// <param name="steps">One tap or the amount accumulated while a camera control is held.</param>
        private void ApplyCameraCommand(TacticalCombatCameraCommand command, float steps = 1)
        {
            if (command == TacticalCombatCameraCommand.Focus)
            {
                if (_session.Selection.PrimaryWaypoint is Vector3N point)
                    _view.Renderer.Focus(point);
                else
                    _view.Renderer.Focus(_session.Selection.PrimaryUnit);
            }
            else if (
                command is TacticalCombatCameraCommand.ZoomIn or TacticalCombatCameraCommand.ZoomOut
            )
                _view.Renderer.QueueZoom(
                    (command == TacticalCombatCameraCommand.ZoomIn ? steps : -steps)
                        * _inputSettings.TacticalZoomSpeed
                );
            else if (
                command
                is >= TacticalCombatCameraCommand.RotateLeft
                    and <= TacticalCombatCameraCommand.TiltDown
            )
            {
                Vector2 direction = command switch
                {
                    TacticalCombatCameraCommand.RotateLeft => Vector2.left,
                    TacticalCombatCameraCommand.RotateRight => Vector2.right,
                    TacticalCombatCameraCommand.TiltUp => Vector2.up,
                    _ => Vector2.down,
                };
                _view.Renderer.Orbit(direction * (steps * _inputSettings.TacticalOrbitSpeed));
            }
            else
                _view.Renderer.ApplyCameraCommand(command);
        }

        /// <summary>
        /// Queues bounded zoom input at the pointer position.
        /// </summary>
        /// <param name="eventData">Scroll event from the viewport.</param>
        private void HandleViewportScroll(PointerEventData eventData)
        {
            if (!CanUseBattleInput || eventData.scrollDelta.y == 0)
                return;
            Vector2 point = _view.GetViewportPoint(eventData.position, eventData.enterEventCamera);
            float direction = _inputSettings.TacticalInvertZoom ? -1f : 1f;
            _view.Renderer.QueueZoom(
                point,
                Mathf.Clamp(eventData.scrollDelta.y, -8f, 8f)
                    * _inputSettings.TacticalZoomSpeed
                    * direction
            );
        }

        /// <summary>
        /// Updates box selection or pans the camera for the active drag.
        /// </summary>
        /// <param name="eventData">Drag event from the viewport.</param>
        private void HandleViewportDrag(PointerEventData eventData)
        {
            if (!CanUseBattleInput)
                return;
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                if (_session.IsDirectControlEnabled)
                    _view.ShowSelectionBox(eventData);
                return;
            }
            Camera camera = eventData.pressEventCamera;
            Vector2 previous = _view.GetViewportPoint(eventData.position - eventData.delta, camera);
            Vector2 current = _view.GetViewportPoint(eventData.position, camera);
            Vector2 drag = current - previous;
            if (eventData.button == PointerEventData.InputButton.Right)
            {
                float horizontal = _inputSettings.TacticalInvertOrbitX ? -drag.x : drag.x;
                float vertical = _inputSettings.TacticalInvertOrbitY ? drag.y : -drag.y;
                _view.Renderer.Orbit(
                    new Vector2(horizontal, vertical)
                        * (_mouseOrbitStepsPerViewport * _inputSettings.TacticalOrbitSpeed)
                );
            }
            else
                _view.Renderer.PanViewport(-drag * _inputSettings.TacticalPanSpeed);
        }

        /// <summary>
        /// Applies held camera controls and advances smooth zoom for one frame.
        /// </summary>
        /// <param name="elapsedSeconds">Elapsed presentation time in seconds.</param>
        private void AdvanceCameraInput(float elapsedSeconds)
        {
            if (!CanUseBattleInput || elapsedSeconds <= 0)
                return;
            if (
                _view.TryConsumeCameraHold(
                    elapsedSeconds,
                    out TacticalCombatControl control,
                    out float steps
                ) && TryCameraControl(control, out TacticalCombatCameraCommand command)
            )
            {
                if (
                    command
                    is TacticalCombatCameraCommand.ZoomIn
                        or TacticalCombatCameraCommand.ZoomOut
                )
                    _view.Renderer.ZoomHeld(
                        (command == TacticalCombatCameraCommand.ZoomIn ? steps : -steps)
                            * _inputSettings.TacticalZoomSpeed
                    );
                else
                    ApplyCameraCommand(command, steps);
            }

            if (_tacticalInput != null)
            {
                bool left = _tacticalInput.FindAction("OrbitLeft", true).IsPressed();
                bool right = _tacticalInput.FindAction("OrbitRight", true).IsPressed();
                bool up = _tacticalInput.FindAction("OrbitUp", true).IsPressed();
                bool down = _tacticalInput.FindAction("OrbitDown", true).IsPressed();
                _view.SetFrameKeyboardHeld(TacticalCombatControl.CameraRotateLeft, left);
                _view.SetFrameKeyboardHeld(TacticalCombatControl.CameraRotateRight, right);
                _view.SetFrameKeyboardHeld(TacticalCombatControl.CameraTiltUp, up);
                _view.SetFrameKeyboardHeld(TacticalCombatControl.CameraTiltDown, down);
                Vector2 orbit = new(
                    (right ? 1 : 0) - (left ? 1 : 0),
                    (up ? 1 : 0) - (down ? 1 : 0)
                );
                Vector2 pan = new(
                    (_tacticalInput.FindAction("PanRight", true).IsPressed() ? 1 : 0)
                        - (_tacticalInput.FindAction("PanLeft", true).IsPressed() ? 1 : 0),
                    (_tacticalInput.FindAction("PanForward", true).IsPressed() ? 1 : 0)
                        - (_tacticalInput.FindAction("PanBackward", true).IsPressed() ? 1 : 0)
                );
                if (orbit != Vector2.zero || pan != Vector2.zero)
                {
                    float boost = _tacticalInput.FindAction("PanBoost", true).IsPressed()
                        ? _inputSettings.TacticalPanBoost
                        : 1f;
                    float boostedSeconds = elapsedSeconds * boost;
                    if (orbit != Vector2.zero)
                        _view.Renderer.Orbit(
                            orbit
                                * (
                                    _keyboardOrbitStepsPerSecond
                                    * _inputSettings.TacticalOrbitSpeed
                                    * boostedSeconds
                                )
                        );
                    if (pan != Vector2.zero)
                        _view.Renderer.PanAcrossBattle(
                            Vector2.ClampMagnitude(pan, 1)
                                * (
                                    _keyboardPanSpeed
                                    * _inputSettings.TacticalPanSpeed
                                    * boostedSeconds
                                )
                        );
                }
            }
            _view.Renderer.AdvanceZoom(elapsedSeconds);
        }

        /// <summary>
        /// Queues selection or orders from a completed viewport click.
        /// </summary>
        /// <param name="eventData">The source viewport gesture.</param>
        private void HandleViewportSelection(PointerEventData eventData)
        {
            if (!CanUseBattleInput || _session.IsArriving)
                return;
            bool right = eventData.button == PointerEventData.InputButton.Right;
            bool extend = Keyboard.current?.ctrlKey.isPressed == true;
            bool hit = _view.Renderer.TryPickNeighborhood(
                _view.GetViewportPoint(eventData.pressPosition, eventData.pressEventCamera),
                right,
                out CombatUnit unit,
                out Vector3N waypoint
            );
            if (!right && !extend)
            {
                if (hit)
                    _view.ClearCategoryKeyboardState();
                _session.Selection.QueueClear();
            }
            if (hit)
            {
                if (unit != null)
                    _session.Selection.QueueObject(unit, extend);
                else
                    _session.Selection.QueueWaypoint(waypoint, extend);
            }
            _hudRefresh = 0;
        }

        /// <summary>
        /// Queues a selection of controlled capital ships within the rectangle.
        /// </summary>
        /// <param name="bounds">Selection bounds in normalized viewport coordinates.</param>
        private void HandleViewportBoxSelection(Rect bounds)
        {
            if (!CanUseBattleInput || !_session.IsDirectControlEnabled)
                return;
            _session.Selection.QueueCapitalShipSelection(
                _view.Renderer.GetCapitalShipsInViewport(bounds)
            );
            _hudRefresh = 0;
        }

        /// <summary>
        /// Applies a semantic HUD command to the current player selection.
        /// </summary>
        /// <param name="control">The requested control.</param>
        private void HandleControl(TacticalCombatControl control)
        {
            if (!CanUseBattleInput)
                return;
            if (control == TacticalCombatControl.Pause)
                _session.IsPaused = !_session.IsPaused;
            else if (TryCameraControl(control, out TacticalCombatCameraCommand camera))
                ApplyCameraCommand(camera);
            else if (
                control
                is >= TacticalCombatControl.NavigationRing1
                    and <= TacticalCombatControl.NavigationRing4
            )
            {
                int index = (int)control - (int)TacticalCombatControl.NavigationRing1;
                _navigationSelected[index] = !_navigationSelected[index];
                _view.Renderer.ToggleNavigationRing(3 - index);
            }
            else if (control == TacticalCombatControl.OpenMenu)
                _hud.OpenMenu();
            else if (control == TacticalCombatControl.CloseMenu)
                _hud.CloseMenu();
            else if (control == TacticalCombatControl.Withdraw)
            {
                if (_session.PreparePlayerWithdrawal())
                    _hud.OpenWithdrawalConfirmation();
            }
            else if (control == TacticalCombatControl.ConfirmWithdrawal)
            {
                _session.ConfirmPlayerWithdrawal();
                _hud.CloseWithdrawalConfirmation();
            }
            else if (control == TacticalCombatControl.CancelWithdrawal)
                _hud.CloseWithdrawalConfirmation();
            else if (control == TacticalCombatControl.OpenOrders)
                _hud.OpenOrders(SelectedRequestedGroup()?.Order ?? TacticalCombatOrder.None);
            else if (control == TacticalCombatControl.OpenTactics)
            {
                TacticalCombatGroup group = SelectedRequestedGroup();
                _hud.OpenTactics(
                    group?.Order ?? TacticalCombatOrder.None,
                    group?.CloseAttack == true
                );
            }
            else if (control == TacticalCombatControl.CancelPanel)
                _hud.CloseEditor();
            else if (control == TacticalCombatControl.ConfirmPanel)
                ConfirmPanel();
            else if (_hud.Panel is TacticalCombatHudPanel.Orders or TacticalCombatHudPanel.Tactics)
                _hud.SelectControl(control);
            else if (
                control is TacticalCombatControl.PreviousObject or TacticalCombatControl.NextObject
            )
                _session.Selection.QueueDisplayMode(control == TacticalCombatControl.NextObject);
            else if (control == TacticalCombatControl.ResolveImmediately)
                _session.RequestImmediateResult();
            else if (control == TacticalCombatControl.OpenOptions)
            {
                MenuControlRequested?.Invoke(control);
            }
            else if (
                control
                is TacticalCombatControl.HighlightAlliance
                    or TacticalCombatControl.HighlightEmpire
            )
            {
                int faction = control == TacticalCombatControl.HighlightAlliance ? 0 : 1;
                _factionHighlighted[faction] = !_factionHighlighted[faction];
                _view.Renderer.SetFactionHighlight(faction, _factionHighlighted[faction]);
            }
            else if (control == TacticalCombatControl.Superlaser)
                _session.Selection.QueueStationTarget();
            else if (control == TacticalCombatControl.ToggleAutomation)
                _session.Selection.QueueToggleAutomation();
            else if (
                control
                is >= TacticalCombatControl.ObjectGroup1
                    and <= TacticalCombatControl.ObjectGroup8
            )
            {
                int category = (int)control - (int)TacticalCombatControl.ObjectGroup1;
                TacticalCombatSelectionKind kind = _session.Selection.Kind;
                if (
                    _session.GetObjectGroup(_session.PlayerSide, category) != null
                    || _session.Selection.IsMultiSelection
                    || kind == TacticalCombatSelectionKind.SingleObject
                        && _session.IsDirectControlEnabled
                )
                    _session.Selection.QueueObjectCategory(category);
            }
            else if (
                control
                is >= TacticalCombatControl.FighterGroup1
                    and <= TacticalCombatControl.FighterGroup4
            )
                _session.Selection.QueueFighterCategory(
                    (int)control - (int)TacticalCombatControl.FighterGroup1
                );
            RefreshHud();
            RefreshControls();
            _hudRefresh = 0;
        }

        /// <summary>
        /// Reads the inspected ship's requested orders when the selection has no shared category.
        /// </summary>
        /// <returns>The requested owner of the category or inspected ship.</returns>
        private TacticalCombatGroup SelectedRequestedGroup() =>
            _session.Selection.Group ?? _session.GetRequestedGroup(_session.Selection.PrimaryUnit);

        /// <summary>
        /// Commits only the editor's confirmed mission, maneuver, and engagement choices.
        /// </summary>
        private void ConfirmPanel()
        {
            if (_hud.Panel == TacticalCombatHudPanel.Orders && _hud.HasOrderChanges)
                _session.Selection.RequestOrder(_hud.PendingOrder);
            else if (_hud.Panel == TacticalCombatHudPanel.Tactics)
            {
                TacticalCombatGroup group = SelectedRequestedGroup();
                TacticalCombatOrder order = _hud.GetPendingManeuver();
                bool multiple = _session.Selection.IsMultiSelection;
                if (
                    _hud.HasManeuverChanges
                    && (multiple || (group?.Order ?? TacticalCombatOrder.None) != order)
                )
                    _session.Selection.RequestOrder(order);
                if (
                    _hud.HasAttackModeChanges
                    && (multiple || group == null || group.CloseAttack != _hud.PendingCloseAttack)
                )
                    _session.Selection.RequestAttackMode(_hud.PendingCloseAttack);
            }
            _hud.CloseEditor();
        }

        /// <summary>
        /// Installs the right-panel context only at the gameplay owner's actual replacement boundary.
        /// </summary>
        /// <param name="kind">The newly installed selection context.</param>
        private void HandleContextReplaced(TacticalCombatSelectionKind kind)
        {
            _view.ClearCategoryKeyboardState();
            _hud.ReplaceContext(kind);
            _hudRefresh = 0;
        }

        /// <summary>
        /// Resolves one camera image into the same command used by its keyboard shortcut.
        /// </summary>
        /// <param name="control">The image control.</param>
        /// <param name="command">Receives the camera command.</param>
        /// <returns>Whether the control addresses the camera.</returns>
        private static bool TryCameraControl(
            TacticalCombatControl control,
            out TacticalCombatCameraCommand command
        )
        {
            command = control switch
            {
                TacticalCombatControl.CameraZoomIn => TacticalCombatCameraCommand.ZoomIn,
                TacticalCombatControl.CameraZoomOut => TacticalCombatCameraCommand.ZoomOut,
                TacticalCombatControl.CameraRotateLeft => TacticalCombatCameraCommand.RotateLeft,
                TacticalCombatControl.CameraRotateRight => TacticalCombatCameraCommand.RotateRight,
                TacticalCombatControl.CameraTiltUp => TacticalCombatCameraCommand.TiltUp,
                TacticalCombatControl.CameraTiltDown => TacticalCombatCameraCommand.TiltDown,
                TacticalCombatControl.SaveCamera => TacticalCombatCameraCommand.Save,
                TacticalCombatControl.RestoreCamera => TacticalCombatCameraCommand.Restore,
                _ => TacticalCombatCameraCommand.Focus,
            };
            return control
                is TacticalCombatControl.CameraZoomIn
                    or TacticalCombatControl.CameraZoomOut
                    or TacticalCombatControl.CameraRotateLeft
                    or TacticalCombatControl.CameraRotateRight
                    or TacticalCombatControl.CameraTiltUp
                    or TacticalCombatControl.CameraTiltDown
                    or TacticalCombatControl.SaveCamera
                    or TacticalCombatControl.RestoreCamera
                    or TacticalCombatControl.FocusCamera;
        }
    }
}
