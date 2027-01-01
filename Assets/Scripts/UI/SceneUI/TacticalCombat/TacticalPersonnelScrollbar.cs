using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.UI.SceneUI.TacticalCombat
{
    /// <summary>
    /// Scrolls by portrait at the ends and by viewport on the track. Unity owns grip dragging.
    /// </summary>
    public sealed class TacticalPersonnelScrollbar : Scrollbar
    {
        [SerializeField]
        private Image _left;

        [SerializeField]
        private Image _right;

        [SerializeField]
        private ScrollRect _row;

        private Sprite _leftPressed;
        private Sprite _rightPressed;
        private Image _pressed;
        private bool _gripHeld;

        /// <summary>
        /// Applies the shared or faction-specific button and grip artwork.
        /// </summary>
        /// <param name="left">The released left arrow.</param>
        /// <param name="leftPressed">The pressed left arrow.</param>
        /// <param name="right">The released right arrow.</param>
        /// <param name="rightPressed">The pressed right arrow.</param>
        /// <param name="grip">The horizontally sliced grip.</param>
        internal void SetArtwork(
            Sprite left,
            Sprite leftPressed,
            Sprite right,
            Sprite rightPressed,
            Sprite grip
        )
        {
            _left.enabled = _right.enabled = true;
            SetTrackInset(_left.rectTransform.rect.width);
            _left.sprite = left;
            _right.sprite = right;
            _leftPressed = leftPressed;
            _rightPressed = rightPressed;
            image.sprite = grip;
            image.color = Color.white;
        }

        /// <summary>
        /// Retains a full-width draggable grip for themes without passenger controls.
        /// </summary>
        internal void UsePlainTrack()
        {
            _left.enabled = _right.enabled = false;
            SetTrackInset(0);
            image.sprite = null;
            image.color = new Color(0.72f, 0.72f, 0.72f);
        }

        /// <summary>
        /// Starts arrow repeat or pages the row toward a press on the track.
        /// </summary>
        /// <param name="eventData">The pointer over an arrow, track, or grip.</param>
        public override void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !IsInteractable())
                return;

            CancelPress();
            GameObject hit = eventData.pointerCurrentRaycast.gameObject;
            _gripHeld = hit == handleRect.gameObject;
            if (hit == _left.gameObject || hit == _right.gameObject)
            {
                _pressed = hit == _left.gameObject ? _left : _right;
                _pressed.overrideSprite = _pressed == _left ? _leftPressed : _rightPressed;
                StartCoroutine(RepeatArrow());
            }
            else if (hit == handleRect.parent.gameObject)
                StartCoroutine(PageToward(eventData));
        }

        /// <summary>
        /// Steps once when the pointer releases on the same arrow.
        /// </summary>
        /// <param name="eventData">The releasing pointer.</param>
        public override void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;
            if (
                _pressed != null
                && eventData.pointerCurrentRaycast.gameObject == _pressed.gameObject
            )
                StepArrow();
            CancelPress();
        }

        /// <summary>
        /// Keeps a press on a button or the track from dragging the grip.
        /// </summary>
        /// <param name="eventData">The drag that began inside this scrollbar.</param>
        public override void OnDrag(PointerEventData eventData)
        {
            if (_gripHeld)
                base.OnDrag(eventData);
        }

        /// <summary>
        /// Stops repeating when inspection closes or the passengers fit without scrolling.
        /// </summary>
        protected override void OnDisable()
        {
            CancelPress();
            base.OnDisable();
        }

        /// <summary>
        /// Clears any held arrow or track gesture when changing ships.
        /// </summary>
        internal void CancelPress()
        {
            StopAllCoroutines();
            _gripHeld = false;
            if (_pressed != null)
                _pressed.overrideSprite = null;
            _pressed = null;
        }

        /// <summary>
        /// Reserves space for the arrows when the theme supplies them.
        /// </summary>
        /// <param name="inset">Width of each end button.</param>
        private void SetTrackInset(float inset)
        {
            var track = (RectTransform)handleRect.parent;
            track.SetInsetAndSizeFromParentEdge(
                RectTransform.Edge.Left,
                inset,
                ((RectTransform)transform).rect.width - 2 * inset
            );
        }

        /// <summary>
        /// Repeats portrait steps after the initial hold delay, including while combat is paused.
        /// </summary>
        /// <returns>The unscaled repeat schedule.</returns>
        private IEnumerator RepeatArrow()
        {
            yield return new WaitForSecondsRealtime(0.35f);
            var interval = new WaitForSecondsRealtime(0.05f);
            while (_pressed != null)
            {
                StepArrow();
                yield return interval;
            }
        }

        /// <summary>
        /// Moves one wheel step in the held direction.
        /// </summary>
        private void StepArrow()
        {
            float step = Mathf.Abs(_row.scrollSensitivity);
            ScrollBy(_pressed == _left ? -step : step);
        }

        /// <summary>
        /// Pages until the grip reaches the pointer or the row reaches its end.
        /// </summary>
        /// <param name="pointer">The track press to follow.</param>
        /// <returns>The unscaled page repeat schedule.</returns>
        private IEnumerator PageToward(PointerEventData pointer)
        {
            var interval = new WaitForSecondsRealtime(0.15f);
            while (
                RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    handleRect,
                    pointer.position,
                    pointer.pressEventCamera,
                    out Vector2 local
                )
            )
            {
                if (local.x < handleRect.rect.xMin && value > 0)
                    ScrollBy(-_row.viewport.rect.width);
                else if (local.x > handleRect.rect.xMax && value < 1)
                    ScrollBy(_row.viewport.rect.width);
                else
                    yield break;
                yield return interval;
            }
        }

        /// <summary>
        /// Converts a panel distance to the normalized range shared with the portrait row.
        /// </summary>
        /// <param name="distance">Signed distance in panel pixels.</param>
        private void ScrollBy(float distance)
        {
            float overflow = _row.content.rect.width - _row.viewport.rect.width;
            if (overflow > 0)
                value = Mathf.Clamp01(value + distance / overflow);
        }
    }
}
