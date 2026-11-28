using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.UI.SceneUI.TacticalCombat
{
    /// <summary>
    /// Dispatches tactical image-button clicks and tracks held camera controls.
    /// </summary>
    public sealed class TacticalCombatHudButton : Button, ICanvasRaycastFilter
    {
        [SerializeField]
        private int _repeatMilliseconds;
        private Texture2D _hitMask;
        private bool _held;
        private bool _keyboardPressed;
        private bool _cancelPendingPointerClick;
        private bool _holdHandled;
        public event Action<bool> HoverChanged;

        /// <summary>
        /// Retains a fixed readable image for bitmap-shaped hit testing independently of draw state.
        /// </summary>
        /// <param name="mask">The authored up-image mask, or null for a rectangular control.</param>
        public void SetHitMask(Texture2D mask) => _hitMask = mask;

        /// <summary>
        /// Tests the addressed pixel against the fixed control mask without consulting pressed artwork.
        /// </summary>
        /// <param name="screenPoint">The pointer in screen coordinates.</param>
        /// <param name="eventCamera">The canvas event camera.</param>
        /// <returns>Whether the pointer addresses a visible mask pixel or a rectangular control.</returns>
        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        {
            if (_hitMask == null)
                return true;
            RectTransform rect = (RectTransform)transform;
            if (
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    rect,
                    screenPoint,
                    eventCamera,
                    out Vector2 local
                )
            )
                return false;
            int x = Mathf.FloorToInt((local.x - rect.rect.xMin) * _hitMask.width / rect.rect.width);
            int y = Mathf.FloorToInt(
                (rect.rect.yMax - local.y) * _hitMask.height / rect.rect.height
            );
            return x > 0
                && y > 0
                && x < _hitMask.width
                && y < _hitMask.height
                && _hitMask.GetPixel(x, _hitMask.height - 1 - y).a != 0;
        }

        /// <summary>
        /// Captures the authored repeat interval used by camera controls.
        /// </summary>
        /// <param name="milliseconds">The repeat interval, or zero for a single press.</param>
        public void SetRepeatInterval(int milliseconds) => _repeatMilliseconds = milliseconds;

        /// <summary>
        /// Captures a primary pointer press.
        /// </summary>
        /// <param name="eventData">The button pointer event.</param>
        public override void OnPointerDown(PointerEventData eventData)
        {
            _keyboardPressed = false;
            base.OnPointerDown(eventData);
            if (
                eventData.button != PointerEventData.InputButton.Left
                || !IsActive()
                || !IsInteractable()
            )
                return;
            _cancelPendingPointerClick = false;
            _held = true;
            _holdHandled = false;
        }

        /// <summary>
        /// Ends held-button ownership when the pointer is released.
        /// </summary>
        /// <param name="eventData">The button pointer event.</param>
        public override void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                _keyboardPressed = false;
                _held = false;
            }
            base.OnPointerUp(eventData);
        }

        /// <summary>
        /// Dispatches one completed primary click through the standard button release boundary.
        /// </summary>
        /// <param name="eventData">The completed pointer click.</param>
        public override void OnPointerClick(PointerEventData eventData)
        {
            if (!_cancelPendingPointerClick && !_holdHandled)
                base.OnPointerClick(eventData);
        }

        /// <summary>
        /// Posts an active control's keyboard command independently of pointer eligibility.
        /// Pressed artwork is retained until the corresponding release or category-state replacement.
        /// </summary>
        /// <param name="activate">Whether to dispatch a completed click rather than only release press ownership.</param>
        public void ApplyKeyboardActivation(bool activate)
        {
            if (activate && !IsActive())
            {
                _cancelPendingPointerClick = true;
                return;
            }
            _cancelPendingPointerClick = !activate;
            _keyboardPressed = activate;
            if (activate)
            {
                DoStateTransition(
                    IsInteractable() ? SelectionState.Pressed : SelectionState.Disabled,
                    false
                );
                onClick.Invoke();
            }
            else
            {
                base.OnPointerUp(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );
            }
        }

        /// <summary>
        /// Tracks the held state of the button's keyboard shortcut.
        /// </summary>
        /// <param name="held">Whether the shortcut is currently held.</param>
        internal void SetKeyboardHeld(bool held)
        {
            if (_keyboardPressed == held)
                return;
            _keyboardPressed = held;
            DoStateTransition(currentSelectionState, false);
        }

        /// <summary>
        /// Clears keyboard press artwork without canceling an independently held pointer click.
        /// </summary>
        public void ClearKeyboardArtwork()
        {
            _keyboardPressed = false;
            DoStateTransition(
                IsInteractable() ? SelectionState.Normal : SelectionState.Disabled,
                false
            );
        }

        /// <summary>
        /// Retains a keyboard press when live sprite bindings refresh during the held key.
        /// </summary>
        /// <param name="state">The selectable's current visual state.</param>
        /// <param name="instant">Whether to apply the state without a transition interval.</param>
        protected override void DoStateTransition(SelectionState state, bool instant) =>
            base.DoStateTransition(
                _keyboardPressed && state != SelectionState.Disabled
                    ? SelectionState.Pressed
                    : state,
                instant
            );

        /// <summary>
        /// Starts the view's shared delayed tooltip.
        /// </summary>
        /// <param name="eventData">The pointer entering this button.</param>
        public override void OnPointerEnter(PointerEventData eventData)
        {
            base.OnPointerEnter(eventData);
            HoverChanged?.Invoke(true);
        }

        /// <summary>
        /// Cancels the view's shared tooltip without changing a held-button command.
        /// </summary>
        /// <param name="eventData">The pointer leaving this button.</param>
        public override void OnPointerExit(PointerEventData eventData)
        {
            base.OnPointerExit(eventData);
            HoverChanged?.Invoke(false);
        }

        /// <summary>
        /// Releases pointer ownership when the authored control is hidden or disabled.
        /// </summary>
        protected override void OnDisable()
        {
            _keyboardPressed = false;
            _held = false;
            HoverChanged?.Invoke(false);
            base.OnDisable();
        }

        /// <summary>
        /// Converts held time into camera steps using the authored interval. A handled hold consumes
        /// the release click so the camera does not jump when the button is released.
        /// </summary>
        /// <param name="elapsedSeconds">Elapsed presentation time in seconds.</param>
        /// <returns>The number of repeat steps to apply this frame.</returns>
        internal float ConsumeHold(float elapsedSeconds)
        {
            if (
                !_held
                || _repeatMilliseconds <= 0
                || !IsActive()
                || !IsInteractable()
                || elapsedSeconds <= 0
            )
                return 0;
            _holdHandled = true;
            return elapsedSeconds * 1000 / _repeatMilliseconds;
        }
    }
}
