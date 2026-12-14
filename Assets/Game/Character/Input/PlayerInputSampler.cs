using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Input
{
    /// <summary>One rendered frame of device input, already mapped to logical buttons (except skill buttons).</summary>
    public struct FrameInput
    {
        /// <summary><see cref="InputButton"/> mask (non-skill buttons) held now.</summary>
        public uint ButtonsHeld;
        /// <summary>Pressed / released during this frame (catches press + release inside one frame).</summary>
        public uint ButtonsPressed;
        public uint ButtonsReleased;

        /// <summary>Physical skill buttons (bit i = physical skill button i), mapped to slots by the page resolver.</summary>
        public uint SkillHeld;
        public uint SkillPressed;
        public uint SkillReleased;
        public bool SkillPageModifierHeld;
        /// <summary>-1 / +1 when a page-cycle button was pressed this frame, else 0.</summary>
        public int SkillPageCycle;

        /// <summary>Right-stick value this frame (gamepad), for target-switch flicks.</summary>
        public Vector2 LookStick;
        /// <summary>Mouse delta this frame (pixels), for target-switch flicks.</summary>
        public Vector2 MouseDelta;
        public float FrameSeconds;
    }

    /// <summary>
    /// Device-independent core of <see cref="PlayerInputSource"/>: per-frame observation (latching, skill pages,
    /// target-switch flicks) and per-tick <see cref="TickInput"/> construction. Pure C#, so the latching rules are
    /// unit-tested without devices.
    /// </summary>
    public sealed class PlayerInputSampler
    {
        private readonly ButtonLatch _latch = new ButtonLatch();
        private readonly SkillPageResolver _pages;
        private readonly TargetSwitchDetector _targetSwitch;
        private float _lastYaw;
        private float _lastPitch;

        public PlayerInputSampler(int skillButtonsPerPage = 4, TargetSwitchDetector targetSwitch = null)
        {
            _pages = new SkillPageResolver(skillButtonsPerPage);
            _targetSwitch = targetSwitch ?? new TargetSwitchDetector();
        }

        public SkillPageResolver Pages => _pages;
        public ButtonLatch Latch => _latch;

        /// <summary>Call once per rendered frame (and at most once per frame).</summary>
        public void ObserveFrame(in FrameInput f)
        {
            if (f.SkillPageCycle != 0) _pages.CyclePage(f.SkillPageCycle);

            _pages.Resolve(f.SkillHeld, f.SkillPressed, f.SkillReleased, f.SkillPageModifierHeld,
                out uint slotHeld, out uint slotPressed, out uint slotReleased);

            const uint skillMask = SkillSlotMask;
            _latch.Observe((f.ButtonsHeld & ~skillMask) | slotHeld,
                (f.ButtonsPressed & ~skillMask) | slotPressed,
                (f.ButtonsReleased & ~skillMask) | slotReleased);

            _targetSwitch.ObserveStick(f.LookStick);
            _targetSwitch.ObserveMouse(f.MouseDelta, f.FrameSeconds);
        }

        /// <summary>
        /// Build the input for one tick and consume the latches. <paramref name="move"/> is the move stick at tick time;
        /// camera angles come from the provider (the last known value is kept when it has none).
        /// </summary>
        public TickInput BuildTick(Vector2 move, ICameraAngleProvider camera)
        {
            if (camera != null && camera.TryGetCameraAngles(out float yaw, out float pitch))
            {
                _lastYaw = yaw;
                _lastPitch = pitch;
            }

            _latch.Consume(out uint held, out uint pressed, out uint released);
            if (move.sqrMagnitude > 1f) move.Normalize();

            var input = new TickInput
            {
                ButtonsHeld = held,
                ButtonsLatched = pressed,
                ButtonsReleasedLatched = released,
                MoveX = TickInput.QuantizeAxis(move.x),
                MoveY = TickInput.QuantizeAxis(move.y),
                CameraYaw = TickInput.QuantizeYaw(_lastYaw),
                CameraPitch = TickInput.QuantizePitch(NormalizePitch(_lastPitch)),
            };
            input.TargetSwitchDir = _targetSwitch.Consume();
            return input;
        }

        public void Reset()
        {
            _latch.Reset();
            _pages.Reset();
            _targetSwitch.Reset();
        }

        public const uint SkillSlotMask =
            (uint)(InputButton.SkillSlot0 | InputButton.SkillSlot1 | InputButton.SkillSlot2 | InputButton.SkillSlot3 |
                   InputButton.SkillSlot4 | InputButton.SkillSlot5 | InputButton.SkillSlot6 | InputButton.SkillSlot7);

        /// <summary>Map an euler-style pitch (e.g. 350°) into [-180, 180) so -10° is not read as 350°.</summary>
        public static float NormalizePitch(float degrees)
        {
            float d = degrees % 360f;
            if (d >= 180f) d -= 360f;
            else if (d < -180f) d += 360f;
            return d;
        }
    }
}
