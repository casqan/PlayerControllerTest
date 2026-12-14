using Game.Character.DebugTools;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Character.Runtime
{
    /// <summary>
    /// Debug hotkeys for the <see cref="SimDebugOverlay"/>, read from the Input System keyboard (the project uses the
    /// Input System only, so IMGUI key events are not relied on). F1 overlay, F2 torture mode, F3 record / stop input
    /// log, F4 replay + verify last log. No gameplay action binds F-keys. Debug only: never feeds the sim.
    /// </summary>
    public sealed class DebugHotkeys : MonoBehaviour
    {
        [SerializeField] private SimDebugOverlay overlay;
        [SerializeField] private Key toggleOverlayKey = Key.F1;
        [SerializeField] private Key toggleTortureKey = Key.F2;
        [SerializeField] private Key toggleRecordKey = Key.F3;
        [SerializeField] private Key replayKey = Key.F4;

        private void Awake()
        {
            if (overlay == null) overlay = GetComponent<SimDebugOverlay>();
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null || overlay == null) return;
            if (kb[toggleOverlayKey].wasPressedThisFrame) overlay.Command(SimDebugOverlay.DebugCommand.ToggleOverlay);
            if (kb[toggleTortureKey].wasPressedThisFrame) overlay.Command(SimDebugOverlay.DebugCommand.ToggleTorture);
            if (kb[toggleRecordKey].wasPressedThisFrame) overlay.Command(SimDebugOverlay.DebugCommand.ToggleRecording);
            if (kb[replayKey].wasPressedThisFrame) overlay.Command(SimDebugOverlay.DebugCommand.ReplayLastLog);
        }
    }
}
