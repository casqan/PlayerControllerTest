using System;
using Game.Character.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Character.Input
{
    /// <summary>
    /// <see cref="IInputSource"/> for the local player (Design/02): reads the Unity Input System (gamepad + keyboard &amp;
    /// mouse, actions from <c>Assets/InputSystem_Actions.inputactions</c>, map "Player") every rendered frame and
    /// latches presses / releases between ticks via <see cref="PlayerInputSampler"/>.
    /// <para>Runner contract: call <see cref="Sample"/> exactly once per simulated tick, in tick order. Sampling polls
    /// the current frame first (once per frame), so it works whether the runner's Update runs before or after this
    /// component's. Several ticks in one frame: only the first gets the latched presses.</para>
    /// Camera yaw / pitch come from an <see cref="ICameraAngleProvider"/> (the camera rig, task 06); until one is set,
    /// the main camera's transform is used.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class PlayerInputSource : MonoBehaviour, IInputSource
    {
        public const string MapName = "Player";

        [SerializeField] private InputActionAsset actions;
        [Tooltip("Physical skill buttons per page (Skill1..SkillN actions). Pages × buttons ≤ 8 logical slots.")]
        [Range(1, 4)] [SerializeField] private int skillButtonsPerPage = 4;
        [Tooltip("Optional component implementing ICameraAngleProvider (e.g. the camera rig).")]
        [SerializeField] private MonoBehaviour cameraAngleProvider;
        [SerializeField] private TargetSwitchDetector targetSwitch = new TargetSwitchDetector();

        // Logical button actions, in InputButton order where they exist.
        private static readonly (string action, InputButton button)[] ButtonActions =
        {
            ("Jump", InputButton.Jump),
            ("Dodge", InputButton.Dodge),
            ("LightAttack", InputButton.LightAttack),
            ("HeavyAttack", InputButton.HeavyAttack),
            ("Aim", InputButton.Aim),
            ("Fire", InputButton.Fire),
            ("LockOn", InputButton.LockOn),
            ("Interact", InputButton.Interact),
            ("Ultimate", InputButton.Ultimate),
        };

        private static readonly string[] SkillActions = { "Skill1", "Skill2", "Skill3", "Skill4" };

        private PlayerInputSampler _sampler;
        private ICameraAngleProvider _camera;
        private InputActionMap _map;
        private InputAction[] _buttonActions;
        private InputAction[] _skillActions;
        private InputAction _move, _look, _pageModifier, _pagePrevious, _pageNext;
        private int _lastObservedFrame = -1;

        public ICameraAngleProvider CameraAngleProvider
        {
            get => _camera;
            set => _camera = value;
        }

        public PlayerInputSampler Sampler => _sampler;

        private void Awake()
        {
            _sampler = new PlayerInputSampler(skillButtonsPerPage, targetSwitch);
            if (_camera == null && cameraAngleProvider is ICameraAngleProvider p) _camera = p;
            if (actions == null)
            {
                Debug.LogError($"{nameof(PlayerInputSource)}: no InputActionAsset assigned.", this);
                enabled = false;
                return;
            }

            _map = actions.FindActionMap(MapName, throwIfNotFound: true);
            _buttonActions = new InputAction[ButtonActions.Length];
            for (int i = 0; i < ButtonActions.Length; i++) _buttonActions[i] = _map.FindAction(ButtonActions[i].action);
            _skillActions = new InputAction[SkillActions.Length];
            for (int i = 0; i < SkillActions.Length; i++) _skillActions[i] = _map.FindAction(SkillActions[i]);
            _move = _map.FindAction("Move", throwIfNotFound: true);
            _look = _map.FindAction("Look");
            _pageModifier = _map.FindAction("SkillPageModifier");
            _pagePrevious = _map.FindAction("SkillPagePrevious");
            _pageNext = _map.FindAction("SkillPageNext");
        }

        private void OnEnable()
        {
            _map?.Enable();
        }

        private void OnDisable()
        {
            _map?.Disable();
            _sampler?.Reset();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) _sampler?.Latch.Observe(0); // releases everything; presses already latched are kept
        }

        private void Update() => ObserveFrameOnce();

        /// <inheritdoc />
        public TickInput Sample(int tick)
        {
            if (_sampler == null) return default;
            ObserveFrameOnce();
            Vector2 move = _move != null ? _move.ReadValue<Vector2>() : Vector2.zero;
            return _sampler.BuildTick(move, _camera ?? MainCameraAngles.Instance);
        }

        private void ObserveFrameOnce()
        {
            if (_sampler == null || _map == null || !_map.enabled) return;
            int frame = Time.frameCount;
            if (frame == _lastObservedFrame) return;
            _lastObservedFrame = frame;

            var f = new FrameInput { FrameSeconds = Time.unscaledDeltaTime };
            for (int i = 0; i < _buttonActions.Length; i++)
            {
                InputAction a = _buttonActions[i];
                if (a == null) continue;
                uint bit = (uint)ButtonActions[i].button;
                if (a.IsPressed()) f.ButtonsHeld |= bit;
                if (a.WasPressedThisFrame()) f.ButtonsPressed |= bit;
                if (a.WasReleasedThisFrame()) f.ButtonsReleased |= bit;
            }

            int skillCount = Math.Min(_skillActions.Length, skillButtonsPerPage);
            for (int i = 0; i < skillCount; i++)
            {
                InputAction a = _skillActions[i];
                if (a == null) continue;
                uint bit = 1u << i;
                if (a.IsPressed()) f.SkillHeld |= bit;
                if (a.WasPressedThisFrame()) f.SkillPressed |= bit;
                if (a.WasReleasedThisFrame()) f.SkillReleased |= bit;
            }

            f.SkillPageModifierHeld = _pageModifier != null && _pageModifier.IsPressed();
            if (_pageNext != null && _pageNext.WasPressedThisFrame()) f.SkillPageCycle++;
            if (_pagePrevious != null && _pagePrevious.WasPressedThisFrame()) f.SkillPageCycle--;

            if (_look != null)
            {
                Vector2 look = _look.ReadValue<Vector2>();
                InputDevice device = _look.activeControl?.device;
                if (device is Pointer) f.MouseDelta = look;
                else if (device is Gamepad || device is Joystick) f.LookStick = look;
            }

            _sampler.ObserveFrame(in f);
        }

        /// <summary>Fallback provider until the camera rig (task 06) supplies one: the main camera's transform.</summary>
        private sealed class MainCameraAngles : ICameraAngleProvider
        {
            public static readonly MainCameraAngles Instance = new MainCameraAngles();

            public bool TryGetCameraAngles(out float yawDegrees, out float pitchDegrees)
            {
                Camera cam = Camera.main;
                if (cam == null)
                {
                    yawDegrees = pitchDegrees = 0f;
                    return false;
                }

                Vector3 e = cam.transform.eulerAngles;
                yawDegrees = e.y;
                pitchDegrees = PlayerInputSampler.NormalizePitch(e.x);
                return true;
            }
        }
    }
}
