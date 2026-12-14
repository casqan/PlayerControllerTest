using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Character.Input
{
    /// <summary>
    /// Locks and hides the mouse cursor for mouse look: click in the game view to lock, Escape to release.
    /// Edge plumbing only; never touches the sim.
    /// </summary>
    public sealed class CursorLock : MonoBehaviour
    {
        [SerializeField] private bool lockOnStart = true;

        private void Start()
        {
            if (lockOnStart) SetLocked(true);
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) SetLocked(false);
            else if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked) SetLocked(true);
        }

        private void OnDisable() => SetLocked(false);

        private static void SetLocked(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }
}
