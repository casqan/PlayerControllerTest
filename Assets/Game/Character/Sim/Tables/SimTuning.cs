using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Input tuning (Design/02). Values are data: authored on a tuning asset (Game.Character.Data) and baked into
    /// <see cref="SimTables.Tuning"/>, so they are part of <see cref="SimTables.ContentHash"/>.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct InputTuning
    {
        /// <summary>
        /// Hold threshold used when the intent context marks a button as having a Hold transition but gives no
        /// threshold of its own (Design/05 transitions normally carry "Hold ≥ N ticks"). World ticks, ≥ 1.
        /// </summary>
        public ushort DefaultHoldThresholdTicks;

        public ushort Reserved;

        public static InputTuning Default => new InputTuning { DefaultHoldThresholdTicks = 20 };
    }

    /// <summary>
    /// Movement tuning (Design/03, 06). Speeds in m/s, accelerations in m/s², rates in degrees/s, timing in 60 Hz
    /// ticks. All values are placeholders until tuned (AGENTS.md: tuning is data, never hard-coded). Serializable so the
    /// authoring asset can embed it; padding-free because it is hashed raw into the content hash.
    /// </summary>
    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct MovementTuning
    {
        [Header("Gravity")]
        [Tooltip("Gravity in m/s² (negative = down). Applied once per tick by velocity composition (Design/03).")]
        public float Gravity;

        [Tooltip("Maximum downward speed in m/s (positive).")]
        public float TerminalFallSpeed;

        [Tooltip(
            "GravityScale supplied by the ground modes. 0: KCC ground snapping holds the character on the ground; " +
            "gravity accumulated while grounded is re-projected by KCC into planar sliding.")]
        public float GroundedGravityScale;

        [Tooltip("GravityScale supplied by the Airborne mode while rising (VerticalVelocity > 0).")]
        public float RisingGravityScale;

        [Tooltip("GravityScale supplied by the Airborne mode while falling (VerticalVelocity <= 0).")]
        public float FallingGravityScale;

        [Header("Ground locomotion")]
        [Tooltip("Speed at stick magnitude = Run Stick Threshold (analog walk below it).")]
        public float WalkSpeed;

        [Tooltip("Speed at full stick.")]
        public float RunSpeed;

        [Tooltip("Speed while sprinting (Dodge held past Sprint Hold Ticks).")]
        public float SprintSpeed;

        [Tooltip("Stick magnitude (after dead zone) at which walk speed is reached; run speed is reached at 1.")]
        public float RunStickThreshold;

        [Tooltip("Stick magnitudes below this are no input; above it the magnitude is rescaled to 0..1.")]
        public float MoveDeadZone;

        [Tooltip("Ground acceleration toward the target velocity (m/s²).")]
        public float GroundAcceleration;

        [Tooltip("Ground deceleration when stopping, reversing or slowing down (m/s²).")]
        public float GroundDeceleration;

        [Tooltip("Ground facing turn rate (degrees/s).")]
        public float GroundTurnRate;

        [Header("Air control")]
        public float AirAcceleration;
        public float AirDeceleration;
        public float AirTurnRate;

        [Header("Jump")]
        [Tooltip("Apex height of a full (held) jump in metres, with Rising Gravity Scale.")]
        public float JumpHeight;

        [Tooltip("Releasing Jump while rising multiplies the upward velocity by this once (variable jump height).")]
        public float JumpReleaseVelocityFactor;

        [Header("External velocity channel (Design/06)")]
        [Tooltip("Decay of the planar knockback channel while grounded (m/s²).")]
        public float ExternalGroundFriction;

        [Tooltip("Decay of the planar knockback channel while airborne (m/s²).")]
        public float ExternalAirDrag;

        [Header("Timing (ticks)")]
        [Tooltip("Dodge must be held this many ticks before sprint starts (Design/02: sprint = hold Dodge).")]
        public ushort SprintHoldTicks;

        [Tooltip("UngroundTicks set by a jump so KCC ground snapping cannot eat the take-off.")]
        public ushort JumpUngroundTicks;

        [Tooltip("Ticks after walking off a ledge during which a ground jump is still allowed. 0 = off.")]
        public ushort CoyoteTicks;

        [HideInInspector] public ushort Reserved;

        public static MovementTuning Default => new MovementTuning
        {
            Gravity = -19.62f,
            TerminalFallSpeed = 40f,
            GroundedGravityScale = 0f,
            RisingGravityScale = 1f,
            FallingGravityScale = 1f,
            WalkSpeed = 2f,
            RunSpeed = 6f,
            SprintSpeed = 9f,
            RunStickThreshold = 0.6f,
            MoveDeadZone = 0.1f,
            GroundAcceleration = 40f,
            GroundDeceleration = 50f,
            GroundTurnRate = 1080f,
            AirAcceleration = 15f,
            AirDeceleration = 4f,
            AirTurnRate = 360f,
            JumpHeight = 1.5f,
            JumpReleaseVelocityFactor = 0.45f,
            ExternalGroundFriction = 30f,
            ExternalAirDrag = 3f,
            SprintHoldTicks = 20,
            JumpUngroundTicks = 3,
            CoyoteTicks = 0,
        };

        /// <summary>Null if valid, otherwise the first problem.</summary>
        public string Validate()
        {
            if (!(Gravity < 0f)) return "MovementTuning.Gravity must be < 0.";
            if (!(TerminalFallSpeed > 0f)) return "MovementTuning.TerminalFallSpeed must be > 0.";
            if (GroundedGravityScale < 0f || FallingGravityScale < 0f)
                return "MovementTuning gravity scales must be >= 0.";
            if (!(RisingGravityScale > 0f)) return "MovementTuning.RisingGravityScale must be > 0 (jump apex).";
            if (WalkSpeed < 0f || RunSpeed < 0f || SprintSpeed < 0f) return "MovementTuning speeds must be >= 0.";
            if (!(RunStickThreshold > 0f && RunStickThreshold <= 1f))
                return "MovementTuning.RunStickThreshold must be in (0, 1].";
            if (!(MoveDeadZone >= 0f && MoveDeadZone < 1f)) return "MovementTuning.MoveDeadZone must be in [0, 1).";
            if (GroundAcceleration < 0f || GroundDeceleration < 0f || AirAcceleration < 0f || AirDeceleration < 0f)
                return "MovementTuning accelerations must be >= 0.";
            if (GroundTurnRate < 0f || AirTurnRate < 0f) return "MovementTuning turn rates must be >= 0.";
            if (JumpHeight < 0f) return "MovementTuning.JumpHeight must be >= 0.";
            if (!(JumpReleaseVelocityFactor >= 0f && JumpReleaseVelocityFactor <= 1f))
                return "MovementTuning.JumpReleaseVelocityFactor must be in [0, 1].";
            if (ExternalGroundFriction < 0f || ExternalAirDrag < 0f)
                return "MovementTuning external decay must be >= 0.";
            if (SprintHoldTicks == 0) return "MovementTuning.SprintHoldTicks must be >= 1.";
            if (Reserved != 0) return "MovementTuning.Reserved must be 0.";
            return null;
        }
    }

    /// <summary>Global sim tuning baked next to the definition tables. Blittable, padding-free, hashed raw.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SimTuning
    {
        public InputTuning Input;
        public MovementTuning Movement;

        public static SimTuning Default => new SimTuning
            { Input = InputTuning.Default, Movement = MovementTuning.Default };
    }
}
