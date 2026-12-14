using Game.Character.Input;
using Game.Character.Presentation;
using UnityEngine;

namespace Game.Character.Runtime
{
    /// <summary>
    /// Composition wiring: feeds <see cref="CameraLookInput"/> (Input layer) into the <see cref="FreeLookCameraRig"/>
    /// (Presentation) every frame. Lives here because Input and Presentation must not reference each other.
    /// Runs before the tick runner, so the camera yaw sampled into this frame's ticks already includes this frame's look
    /// input, and before the CinemachineBrain (LateUpdate), so the camera reflects it too.
    /// </summary>
    [DefaultExecutionOrder(-75)] // after PlayerInputSource (-100), before LocalTickRunner (-50): ticks use this frame's yaw
    public sealed class CameraInputBridge : MonoBehaviour
    {
        [SerializeField] private CameraLookInput lookInput;
        [SerializeField] private FreeLookCameraRig cameraRig;

        private void Update()
        {
            if (lookInput == null || cameraRig == null) return;
            Vector2 d = lookInput.ReadDegrees(Time.deltaTime);
            if (d != Vector2.zero) cameraRig.AddOrbitInput(d.x, d.y);
        }
    }
}