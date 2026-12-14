using System;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Input
{
    /// <summary>
    /// Detects target-switch flicks in the input layer (Design/02, 09): a right-stick flick (gamepad) or a fast mouse
    /// flick. The detected direction is latched until <see cref="Consume"/> (once per tick). Pure C#, testable.
    /// The sim decides whether a switch applies (only while locked on); this only reports flicks.
    /// </summary>
    [Serializable]
    public sealed class TargetSwitchDetector
    {
        [Tooltip("Stick magnitude that counts as a flick (from rest).")]
        public float StickFlickThreshold = 0.85f;
        [Tooltip("Stick magnitude below which the stick is back at rest and may flick again.")]
        public float StickRearmThreshold = 0.3f;
        [Tooltip("Mouse speed (pixels / second) that counts as a flick.")]
        public float MouseFlickSpeed = 4000f;
        [Tooltip("Mouse speed below which another mouse flick may fire.")]
        public float MouseRearmSpeed = 600f;

        private bool _stickArmed = true;
        private bool _mouseArmed = true;
        private TargetSwitchDirection _latched;

        public TargetSwitchDirection Pending => _latched;

        /// <summary>Feed the right-stick value (-1..1 per axis) for this frame.</summary>
        public void ObserveStick(Vector2 stick)
        {
            float mag = stick.magnitude;
            if (_stickArmed && mag >= StickFlickThreshold)
            {
                Latch(DirectionOf(stick));
                _stickArmed = false;
            }
            else if (!_stickArmed && mag <= StickRearmThreshold)
            {
                _stickArmed = true;
            }
        }

        /// <summary>Feed this frame's mouse delta (pixels) and the frame duration (seconds).</summary>
        public void ObserveMouse(Vector2 delta, float frameSeconds)
        {
            if (frameSeconds <= 0f) return;
            float speed = delta.magnitude / frameSeconds;
            if (_mouseArmed && speed >= MouseFlickSpeed)
            {
                Latch(DirectionOf(delta));
                _mouseArmed = false;
            }
            else if (!_mouseArmed && speed <= MouseRearmSpeed)
            {
                _mouseArmed = true;
            }
        }

        /// <summary>Return the latched direction (first flick since the last consume wins) and clear it.</summary>
        public TargetSwitchDirection Consume()
        {
            TargetSwitchDirection d = _latched;
            _latched = TargetSwitchDirection.None;
            return d;
        }

        public void Reset()
        {
            _latched = TargetSwitchDirection.None;
            _stickArmed = true;
            _mouseArmed = true;
        }

        private void Latch(TargetSwitchDirection d)
        {
            if (_latched == TargetSwitchDirection.None) _latched = d;
        }

        /// <summary>Dominant axis of <paramref name="v"/> (+y = Up). Ties go to the horizontal axis.</summary>
        public static TargetSwitchDirection DirectionOf(Vector2 v)
        {
            if (v == Vector2.zero) return TargetSwitchDirection.None;
            if (Mathf.Abs(v.x) >= Mathf.Abs(v.y))
                return v.x < 0f ? TargetSwitchDirection.Left : TargetSwitchDirection.Right;
            return v.y > 0f ? TargetSwitchDirection.Up : TargetSwitchDirection.Down;
        }
    }
}
