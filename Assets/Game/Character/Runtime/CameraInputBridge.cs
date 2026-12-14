using Game.Character.Input;
using Game.Character.Presentation;
using UnityEngine;

namespace Game.Character.Runtime
{
    /// <summary>
    /// Composition wiring: feeds <see cref="CameraLookInput"/> (Input layer) into the <see cref="FreeLookCameraRig"/>
    /// (Presentation) every frame. Lives here because Input and Presentation must not reference each other.
    /// Runs before the CinemachineBrain (LateUpdate), so the camera reflects this frame's look input.
    /// </summary>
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
