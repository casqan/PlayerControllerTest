using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Character.Input
{
    /// <summary>
    /// Converts the raw <c>Player/Look</c> action (mouse delta or right stick, no processors, the same action the
    /// <see cref="PlayerInputSource"/> reads for target-switch flicks) into camera orbit degrees per frame, device-aware:
    /// mouse = degrees per pixel (frame-rate independent by nature), stick = degrees per second × frame time.
    /// Edge plumbing only; the camera rig applies the result, the sim only ever sees the resulting camera yaw/pitch.
    /// </summary>
    public sealed class CameraLookInput : MonoBehaviour
    {
        [SerializeField] private InputActionReference look;
        [Tooltip("Mouse sensitivity, degrees per pixel of delta.")]
        [SerializeField] private float mouseDegreesPerPixel = 0.12f;
        [Tooltip("Right-stick orbit speed at full deflection, degrees per second (x = yaw, y = pitch).")]
        [SerializeField] private Vector2 stickDegreesPerSecond = new Vector2(200f, 120f);
        [SerializeField] private bool invertY;

        private InputAction _action;

        private void OnEnable()
        {
            _action = look != null ? look.action : null;
            _action?.Enable();
        }

        /// <summary>Orbit delta for this frame: x = yaw (right +), y = pitch (up +), in degrees.</summary>
        public Vector2 ReadDegrees(float frameSeconds)
        {
            if (_action == null) return Vector2.zero;
            if (IsPointer(_action) && Cursor.lockState != CursorLockMode.Locked) return Vector2.zero; // free cursor: no orbit
            Vector2 v = _action.ReadValue<Vector2>();
            Vector2 deg = IsPointer(_action)
                ? v * mouseDegreesPerPixel
                : Vector2.Scale(v, stickDegreesPerSecond) * frameSeconds;
            if (invertY) deg.y = -deg.y;
            return deg;
        }

        private static bool IsPointer(InputAction action) => action.activeControl?.device is Pointer;
    }
}
