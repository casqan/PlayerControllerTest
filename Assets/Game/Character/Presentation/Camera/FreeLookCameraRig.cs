using Game.Character.Sim;
using Unity.Cinemachine;
using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>
    /// Cinemachine 3 free-look orbit rig (Design/09): a <c>CinemachineCamera</c> with <see cref="CinemachineOrbitalFollow"/>
    /// (sphere orbit, world-space binding so the camera does not turn with the character) and a RotationComposer,
    /// following the player's <i>interpolated</i> presentation transform. Presentation only; the camera is not simulated.
    /// <list type="bullet">
    /// <item>Orbit input arrives through <see cref="AddOrbitInput"/> (degrees), fed from the project's <c>Player/Look</c>
    /// action by the input layer. No <c>CinemachineInputAxisController</c> is used, so Look has exactly one binding set
    /// and one reader per consumer.</item>
    /// <item>As <see cref="ICameraAngleProvider"/> it reports the orbit yaw / pitch (see <see cref="TryGetCameraAngles"/>)
    /// which the input source quantizes into <see cref="TickInput"/> at tick time. Assign this component
    /// explicitly to <c>PlayerInputSource.cameraAngleProvider</c>.</item>
    /// </list>
    /// </summary>
    public sealed class FreeLookCameraRig : MonoBehaviour, ICameraAngleProvider
    {
        [SerializeField] private CinemachineOrbitalFollow orbit;

        [Tooltip("Output camera transform (the one with the CinemachineBrain).")] [SerializeField]
        private Transform outputCamera;

        public CinemachineOrbitalFollow Orbit => orbit;

        public Transform OutputCamera
        {
            get => outputCamera;
            set => outputCamera = value;
        }

        private void Awake()
        {
            if (orbit == null) orbit = GetComponent<CinemachineOrbitalFollow>();
            if (outputCamera == null && Camera.main != null) outputCamera = Camera.main.transform;
        }

        /// <summary>Rotate the orbit: positive yaw turns the view right, positive pitch looks up.</summary>
        public void AddOrbitInput(float yawDegrees, float pitchUpDegrees)
        {
            if (orbit == null) return;
            InputAxis h = orbit.HorizontalAxis;
            h.Value = h.ClampValue(h.Value + yawDegrees);
            orbit.HorizontalAxis = h;
            InputAxis v = orbit.VerticalAxis;
            v.Value = v.ClampValue(v.Value - pitchUpDegrees); // vertical axis = camera elevation; looking up lowers it
            orbit.VerticalAxis = v;
        }

        /// <summary>
        /// The orbit's intended view angles: with world-space binding, horizontal axis = camera yaw and vertical axis =
        /// elevation = pitch (positive looks down). Read from the axes rather than the rendered camera so position
        /// damping / composer lag can't bend camera-relative movement (moving sideways would otherwise curve as the
        /// lagging camera turns toward the player). Falls back to the output camera transform without an orbit.
        /// </summary>
        public bool TryGetCameraAngles(out float yawDegrees, out float pitchDegrees)
        {
            if (orbit != null)
            {
                yawDegrees = orbit.HorizontalAxis.Value;
                pitchDegrees = orbit.VerticalAxis.Value;
                return true;
            }

            if (outputCamera == null)
            {
                yawDegrees = pitchDegrees = 0f;
                return false;
            }

            Vector3 euler = outputCamera.eulerAngles;
            yawDegrees = euler.y;
            pitchDegrees = euler.x;
            return true;
        }
    }
}