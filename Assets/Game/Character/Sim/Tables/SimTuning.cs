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

    /// <summary>
    /// Action-system tuning (Design/04, 03). Tier default allow-lists apply at action ticks not covered by an authored
    /// Cancel window (authored windows replace the defaults for their range). Masks are <see cref="CancelCategory"/>.
    /// </summary>
    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct ActionTuning
    {
        [Tooltip("Buffered intent lifetime in scaled action ticks when the action gives none (Design/04: default 12).")]
        public ushort DefaultBufferExpiryTicks;
        [HideInInspector] public ushort Reserved;

        [Tooltip("Default Cancel allow-list (CancelCategory bits) per tier, used where no Cancel window is authored.")]
        public ushort LocomotionTierDefault;
        public ushort BasicTierDefault;
        public ushort SkillTierDefault;
        public ushort EvadeTierDefault;
        public ushort UltimateTierDefault;
        public ushort ForcedTierDefault;

        [Tooltip("StopOnTargetContact: planar centre distance (m) at which a lunge stops.")]
        public float TargetContactDistance;

        [Tooltip("StopAtLedge: a drop deeper than this (m) below the next position counts as a ledge.")]
        public float LedgeMaxDrop;

        public static ActionTuning Default => new ActionTuning
        {
            DefaultBufferExpiryTicks = 12,
            LocomotionTierDefault = (ushort)CancelCategory.AllInput,
            BasicTierDefault = (ushort)CancelCategory.Evade,
            SkillTierDefault = (ushort)CancelCategory.Evade,
            EvadeTierDefault = (ushort)CancelCategory.None,
            UltimateTierDefault = (ushort)CancelCategory.None,
            ForcedTierDefault = (ushort)CancelCategory.None,
            TargetContactDistance = 1.0f,
            LedgeMaxDrop = 0.6f,
        };

        public ushort TierDefault(ActionTier tier)
        {
            switch (tier)
            {
                case ActionTier.Locomotion: return LocomotionTierDefault;
                case ActionTier.Basic: return BasicTierDefault;
                case ActionTier.Skill: return SkillTierDefault;
                case ActionTier.Evade: return EvadeTierDefault;
                case ActionTier.Ultimate: return UltimateTierDefault;
                default: return ForcedTierDefault;
            }
        }

        /// <summary>Null if valid, otherwise the first problem.</summary>
        public string Validate()
        {
            if (DefaultBufferExpiryTicks == 0) return "ActionTuning.DefaultBufferExpiryTicks must be >= 1.";
            if (Reserved != 0) return "ActionTuning.Reserved must be 0.";
            if (TargetContactDistance < 0f || LedgeMaxDrop < 0f) return "ActionTuning distances must be >= 0.";
            return null;
        }
    }

    /// <summary>
    /// Combat tuning (M3; Design/06, 07, 08). Fixed-point values are 16.16. Timing in ticks, speeds m/s, impulses are
    /// velocity changes after dividing by mass. Placeholders until tuned in content (AGENTS.md: tuning is data).
    /// </summary>
    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct CombatTuning
    {
        [Header("Hit-stop")]
        [Tooltip("Global multiplier on every hit's HitStopTicks, 16.16 (65536 = 1.0).")]
        public int HitStopGlobalMultiplierFx;
        [Tooltip("PvP: scale of the attacker's hit-stop, 16.16 (the PvP victim gets no sim hit-stop).")]
        public int PvPAttackerHitStopScaleFx;

        [Header("Impulses")]
        [Tooltip("Global multiplier on every impulse.")]
        public float ImpulseMultiplier;
        [Tooltip("Planar external speed cap (m/s) when a ReactionRow gives none.")]
        public float MaxExternalSpeed;
        [Tooltip("External planar speed below which the channel snaps to 0 (m/s).")]
        public float ExternalRestSpeed;
        [Tooltip("Impulse scale while SuperArmor absorbs the hit (tier None).")]
        public float SuperArmorImpulseScale;
        [Tooltip("Impulse scale of a Flinch (no reaction action). 0 = flinch has no impulse.")]
        public float FlinchImpulseScale;

        [Header("Body")]
        [Tooltip("The one global body capsule used by hit detection (must equal the KCC motor capsule).")]
        public float BodyCapsuleRadius;
        public float BodyCapsuleHeight;

        [Header("Soft separation")]
        [Tooltip("Mobility weight per MassClass (Light, Medium, Heavy, Boss): heavier classes are pushed less.")]
        public float MassWeight0;
        public float MassWeight1;
        public float MassWeight2;
        public float MassWeight3;
        [Tooltip("Cap of one pair's planar push per tick (m).")]
        public float MaxSeparationPerTick;

        [Header("Sweeps")]
        [Tooltip("A sampled-rotation change larger than this many degrees splits the tick's sweep into sub-steps.")]
        public float SweepSubStepDegrees;
        [Tooltip("Maximum sweep sub-steps per tick (>= 1).")]
        public byte MaxSweepSubSteps;
        [Tooltip("Non-zero: friendly teams can hit each other.")]
        public byte FriendlyFire;

        [Header("Timing (ticks)")]
        [Tooltip("Poise regen delay used when an archetype gives none.")]
        public ushort PoiseRegenDelayTicks;
        [Tooltip("Invulnerable ticks of the get-up (authored into the GetUp action; mirrored here for validators).")]
        public ushort GetUpInvulnTicks;
        [Tooltip("Airborne reactions cannot be air-recovered before this many ticks.")]
        public ushort AirRecoveryMinTicks;
        [Tooltip("UngroundTicks set by a launching impulse.")]
        public ushort UngroundTicksOnLaunch;
        [HideInInspector] public ushort Reserved;

        [Header("Energy")]
        [Tooltip("Energy refunded by a perfect dodge (M4).")]
        public float PerfectDodgeEnergy;

        public float MassWeight(int massClass)
        {
            switch (massClass)
            {
                case 0: return MassWeight0;
                case 1: return MassWeight1;
                case 2: return MassWeight2;
                default: return MassWeight3;
            }
        }

        public static CombatTuning Default => new CombatTuning
        {
            HitStopGlobalMultiplierFx = Fixed16.One,
            PvPAttackerHitStopScaleFx = Fixed16.One,
            ImpulseMultiplier = 1f,
            MaxExternalSpeed = 25f,
            ExternalRestSpeed = 0.05f,
            SuperArmorImpulseScale = 0.25f,
            FlinchImpulseScale = 0f,
            BodyCapsuleRadius = 0.4f,
            BodyCapsuleHeight = 1.8f,
            MassWeight0 = 1f,
            MassWeight1 = 0.7f,
            MassWeight2 = 0.35f,
            MassWeight3 = 0.1f,
            MaxSeparationPerTick = 0.05f,
            SweepSubStepDegrees = 20f,
            MaxSweepSubSteps = 4,
            FriendlyFire = 0,
            PoiseRegenDelayTicks = 90,
            GetUpInvulnTicks = 30,
            AirRecoveryMinTicks = 12,
            UngroundTicksOnLaunch = 6,
            PerfectDodgeEnergy = 10f,
        };

        /// <summary>Null if valid, otherwise the first problem.</summary>
        public string Validate()
        {
            if (HitStopGlobalMultiplierFx < 0 || PvPAttackerHitStopScaleFx < 0)
                return "CombatTuning hit-stop multipliers must be >= 0.";
            if (ImpulseMultiplier < 0f || SuperArmorImpulseScale < 0f || FlinchImpulseScale < 0f)
                return "CombatTuning impulse scales must be >= 0.";
            if (!(MaxExternalSpeed > 0f)) return "CombatTuning.MaxExternalSpeed must be > 0.";
            if (ExternalRestSpeed < 0f) return "CombatTuning.ExternalRestSpeed must be >= 0.";
            if (!(BodyCapsuleRadius > 0f) || !(BodyCapsuleHeight >= 2f * BodyCapsuleRadius))
                return "CombatTuning body capsule needs radius > 0 and height >= 2 * radius.";
            if (MassWeight0 < 0f || MassWeight1 < 0f || MassWeight2 < 0f || MassWeight3 < 0f)
                return "CombatTuning mass weights must be >= 0.";
            if (MaxSeparationPerTick < 0f) return "CombatTuning.MaxSeparationPerTick must be >= 0.";
            if (!(SweepSubStepDegrees > 0f)) return "CombatTuning.SweepSubStepDegrees must be > 0.";
            if (MaxSweepSubSteps < 1) return "CombatTuning.MaxSweepSubSteps must be >= 1.";
            if (FriendlyFire > 1) return "CombatTuning.FriendlyFire must be 0 or 1.";
            if (PerfectDodgeEnergy < 0f) return "CombatTuning.PerfectDodgeEnergy must be >= 0.";
            if (Reserved != 0) return "CombatTuning.Reserved must be 0.";
            return null;
        }
    }

    /// <summary>Resource tuning (M3; Design/10). Stamina numbers are a NieR-like placeholder: cheap actions, fast regen.</summary>
    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct ResourceTuning
    {
        [Tooltip("Sprint can only be entered with at least this much stamina (about 1 s of drain).")]
        public float SprintMinStamina;
        [Tooltip("Stamina drained per world tick while sprinting.")]
        public float SprintStaminaPerTick;
        [Tooltip("Default dodge cost, mirrored for content validators (the cost itself lives in the action row).")]
        public float DodgeStaminaDefault;
        [Tooltip("Energy gained per hit when neither the spec nor the action gives a value.")]
        public float EnergyPerHit;
        [Tooltip("Stamina regen delay (world ticks) used when an archetype gives none.")]
        public ushort StaminaRegenDelayDefault;
        [HideInInspector] public ushort Reserved;

        public static ResourceTuning Default => new ResourceTuning
        {
            SprintMinStamina = 15f,
            SprintStaminaPerTick = 0.25f,
            DodgeStaminaDefault = 12f,
            EnergyPerHit = 2f,
            StaminaRegenDelayDefault = 30,
        };

        /// <summary>Null if valid, otherwise the first problem.</summary>
        public string Validate()
        {
            if (SprintMinStamina < 0f || SprintStaminaPerTick < 0f || DodgeStaminaDefault < 0f || EnergyPerHit < 0f)
                return "ResourceTuning values must be >= 0.";
            if (Reserved != 0) return "ResourceTuning.Reserved must be 0.";
            return null;
        }
    }

    /// <summary>Global sim tuning baked next to the definition tables. Blittable, padding-free, hashed raw.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SimTuning
    {
        public InputTuning Input;
        public MovementTuning Movement;
        public ActionTuning Action;
        public CombatTuning Combat;
        public ResourceTuning Resource;

        public static SimTuning Default => new SimTuning
        {
            Input = InputTuning.Default, Movement = MovementTuning.Default, Action = ActionTuning.Default,
            Combat = CombatTuning.Default, Resource = ResourceTuning.Default,
        };
    }
}
