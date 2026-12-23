using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Game.Character.Sim
{
    // All structs here are blittable, padding-free (every field group is 4-byte sized, no bool), and contain only
    // fixed-size buffers. Layout is verified by SimLayout.Validate / LayoutTests. Many fields are reserved for later
    // milestones (M2+) so the snapshot shape stays stable; they stay zero until their systems land.

    [Flags]
    public enum CharacterFlags : uint
    {
        None = 0,
        Sprinting = 1u << 0,
        Airborne = 1u << 1,
        LockedOn = 1u << 2,
        Aiming = 1u << 3,
        Dead = 1u << 4,
    }

    public enum MovementModeId : byte
    {
        None = 0,
        Grounded = 1,
        Airborne = 2,
        Sprint = 3,
    }

    public enum ReactionTier : byte
    {
        None = 0,
        Flinch = 1,
        Stagger = 2,
        Knockback = 3,
        Launch = 4,
        Knockdown = 5,
        Death = 6,
    }

    /// <summary>Bits of <see cref="CharacterState.HitFlags"/> (M3 reactions).</summary>
    [Flags]
    public enum CharacterHitFlags : byte
    {
        None = 0,
        /// <summary>The get-up after a knockdown is running.</summary>
        InGetUp = 1 << 0,
        /// <summary>The Death reaction / Died event were already produced for this character.</summary>
        DeathHandled = 1 << 1,
    }

    public enum IntentType : byte
    {
        None = 0,
        Press = 1,
        Tap = 2,
        Hold = 3,
        Release = 4,
    }

    /// <summary>Which clock a status effect counts on (Design/08).</summary>
    public enum StatusClock : byte
    {
        WorldTicks = 0,
        ScaledActionTicks = 1,
    }

    /// <summary>Bits of <see cref="MovementState.JumpFlags"/>.</summary>
    [Flags]
    public enum MovementJumpFlags : byte
    {
        None = 0,
        /// <summary>A ground jump is rising and releasing Jump may still cut its upward velocity (once).</summary>
        JumpCutAvailable = 1 << 0,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MovementState
    {
        /// <summary>Planar velocity requested by the active movement mode this tick.</summary>
        public Vector3 LocomotionVelocity;
        /// <summary>Rotation the sim wants the motor to end at this tick.</summary>
        public Quaternion DesiredRotation;
        /// <summary>Resolved each tick (mode default → action override → reaction override), Design/03.</summary>
        public float GravityScale;
        /// <summary>How much locomotion the current action allows (0..1).</summary>
        public float LocomotionWeight;
        public MovementModeId ModeId;
        public byte JumpCount;
        public byte AirDodgeCount;
        /// <summary><see cref="MovementJumpFlags"/> (variable-jump bookkeeping).</summary>
        public byte JumpFlags;
        /// <summary>World tick the current mode was entered.</summary>
        public int ModeEnteredTick;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ActionState
    {
        /// <summary>Stable authored action id; 0 = none (locomotion).</summary>
        public int ActionId;
        /// <summary>Scaled action ticks since start, 16.16 fixed-point (Design/08).</summary>
        public int ElapsedTicksFx;
        /// <summary>Last action tick whose windows fired (crossing detection / catch-up).</summary>
        public int LastFiredActionTick;
        /// <summary>World tick the action started.</summary>
        public int StartWorldTick;
        public int ComboMemoryActionId;
        /// <summary>Remaining combo-memory time, scaled action ticks 16.16.</summary>
        public int ComboMemoryExpiryFx;
        public int PreviousActionId;
        /// <summary><see cref="ActionRuntimeFlags"/>.</summary>
        public uint Flags;
        /// <summary>Yaw (degrees, world) of the action's motion frame; also the facing during the action. Set at start,
        /// turned by Tracking windows and motion yaw.</summary>
        public float MotionYaw;
        /// <summary>Elapsed (16.16) at the end of the previous tick; the motion phase samples between this and ElapsedTicksFx.</summary>
        public int PrevElapsedTicksFx;
    }

    /// <summary>Runtime bits of <see cref="ActionState.Flags"/> (M2).</summary>
    [Flags]
    public enum ActionRuntimeFlags : uint
    {
        None = 0,
        /// <summary>Set by an action with <see cref="ActionFlags.StartsJump"/>; consumed by the movement phase this tick.</summary>
        JumpRequested = 1u << 0,
        /// <summary>Sprint may start while Dodge stays held (after an ArmsSprint action); cleared on Dodge release.</summary>
        SprintArmed = 1u << 1,
    }

    /// <summary>Single-slot input buffer (Design/04).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BufferState
    {
        public IntentType Intent;
        /// <summary>Button bit index (0..31) of the buffered intent.</summary>
        public byte Button;
        public sbyte MoveX;
        public sbyte MoveY;
        public ushort CameraYaw;
        /// <summary>World ticks the button had been held when the intent was created (Hold intents: &gt;= threshold).</summary>
        public ushort HoldTicks;
        /// <summary>World tick the intent was created.</summary>
        public int CreatedTick;
        /// <summary>Remaining lifetime in scaled action ticks, 16.16 (default 12 ticks).</summary>
        public int ExpiryRemainingFx;

        public bool HasIntent => Intent != IntentType.None;
    }

    /// <summary>Edge-derivation state per button (Design/02). Named InputEdges in CharacterState.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct InputEdgeState
    {
        public const int MaxButtons = 32;

        /// <summary>Previous tick's held bitmask (= this tick's held mask after the Edges phase).</summary>
        public uint PreviousHeld;
        /// <summary>Derived this tick by the Edges phase.</summary>
        public uint Pressed;
        public uint Released;
        /// <summary>Buttons pressed whose tap/hold resolution is pending.</summary>
        public uint PendingTapHold;

        // Intents created this tick (Design/02), one bitmask per IntentType, overwritten every tick by the Edges
        // phase. Several buttons (and, rarely, several types for one button) can fire on one tick; the buffer
        // (M2, Design/04) picks by tier, then Evade > Ultimate > Skill > Heavy > Light.
        public uint PressIntents;
        public uint TapIntents;
        public uint HoldIntents;
        public uint ReleaseIntents;

        /// <summary>Consecutive world ticks held, per button bit (saturating).</summary>
        public fixed ushort HoldTicks[MaxButtons];
        /// <summary>
        /// Hold threshold captured when a pending tap/hold press began, per button bit (valid while the
        /// <see cref="PendingTapHold"/> bit is set). Captured so a context change mid-hold cannot change it.
        /// </summary>
        public fixed ushort PendingHoldThreshold[MaxButtons];

        public bool AnyIntent => (PressIntents | TapIntents | HoldIntents | ReleaseIntents) != 0;

        /// <summary>The intent mask of <paramref name="type"/> (0 for None).</summary>
        public uint IntentMask(IntentType type)
        {
            switch (type)
            {
                case IntentType.Press: return PressIntents;
                case IntentType.Tap: return TapIntents;
                case IntentType.Hold: return HoldIntents;
                case IntentType.Release: return ReleaseIntents;
                default: return 0;
            }
        }

        public bool HasIntent(IntentType type, InputButton button) => (IntentMask(type) & (uint)button) != 0;

        public bool IsPressed(InputButton b) => (Pressed & (uint)b) != 0;
        public bool IsReleased(InputButton b) => (Released & (uint)b) != 0;
        public bool IsHeld(InputButton b) => (PreviousHeld & (uint)b) != 0;

        /// <summary>Consecutive ticks <paramref name="button"/> (a single bit) has been held.</summary>
        public int GetHoldTicks(InputButton button) => HoldTicks[InputButtons.BitIndex(button)];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ExternalVelocity
    {
        /// <summary>Planar knockback channel (never contains gravity), Design/06.</summary>
        public Vector3 Planar;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ReactionState
    {
        /// <summary>Impulse stored while in hit-stop; applied the tick the freeze ends (Design/06, 08).</summary>
        public Vector3 PendingImpulse;
        public ReactionTier Tier;
        public byte HasPendingImpulse;
        /// <summary>Id of the reaction row in effect (stable id of the Forced action started by the last reaction; 0 = none, truncated to 16 bits).</summary>
        public ushort ReactionId;
        public int StartTick;
        /// <summary>Hits are ignored while the world tick is &lt;= this (get-up / post-reaction grace).</summary>
        public int InvulnUntilTick;
        public int LastHitTick;
        public int LastHitSource;
        /// <summary>SourceSequence of the last applied hit (diagnostics, juggle ordering).</summary>
        public int LastHitSequence;
        /// <summary>Magnitude of the last applied impulse (the Died event forwards it to the ragdoll).</summary>
        public float LastImpulseMagnitude;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PoiseState
    {
        public float Current;
        public float Max;
        /// <summary>World ticks until regen resumes.</summary>
        public int RegenDelayTicks;
        public int LastBrokenTick;
        /// <summary>World tick poise was last reduced (regen delay runs from it).</summary>
        public int LastDamagedTick;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ResourcePool
    {
        public float Current;
        public float Max;
        /// <summary>World ticks until regen resumes.</summary>
        public int RegenDelayTicks;
        /// <summary>Regen per world tick once the delay since <see cref="LastSpentTick"/> has passed.</summary>
        public float RegenPerTick;
        /// <summary>World tick the pool was last spent from (regen delay runs from it).</summary>
        public int LastSpentTick;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct ResourceState
    {
        public const int MaxCooldowns = 8;

        public ResourcePool Health;
        public ResourcePool Stamina;
        public ResourcePool Energy;
        /// <summary>Per-skill cooldowns, world ticks remaining (Design/10).</summary>
        public fixed int CooldownTicks[MaxCooldowns];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TargetingState
    {
        /// <summary>Entity ids; 0 = none.</summary>
        public int SoftTargetId;
        public int LockOnTargetId;
        public int LastHitTargetId;
    }

    /// <summary>
    /// Per-entity time scale (Design/08) — the single source of truth for hit-stop. Advanced by
    /// <see cref="TimeScaleMath.Step"/> with 16.16 fixed-point accumulation.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TimeScaleState
    {
        /// <summary>Remaining hit-stop, world ticks. While &gt; 0 the effective scale is 0.</summary>
        public int HitStopTicks;
        /// <summary>Product of active modifiers, 16.16 (1.0 = 65536). Clamped to [0.25, 2.0] when applied.</summary>
        public int ScaleFx;
        /// <summary>Fractional scaled-tick remainder, 16.16 (0..65535 after each step).</summary>
        public int AccumulatorFx;
        /// <summary>Effective scale applied on the last step, 16.16 (0 during hit-stop).</summary>
        public int DeltaFx;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct StatusEffect
    {
        public const int Size = 16;

        public ushort EffectId;
        public StatusClock Clock;
        /// <summary>Bit 0 = active.</summary>
        public byte Flags;
        /// <summary>Remaining duration: world ticks, or scaled action ticks 16.16 (per <see cref="Clock"/>).</summary>
        public int Remaining;
        public int MagnitudeFx;
        public int SourceEntityId;

        public bool IsActive => (Flags & 1) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct StatusEffects
    {
        public const int Capacity = 8;

        internal fixed byte Bytes[Capacity * StatusEffect.Size];
    }

    /// <summary>Per-Hitbox-window hit registry: 16 × (target id, last hit action tick), Design/07.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct HitRegistry
    {
        public const int Capacity = 16;

        public int WindowActionId;
        public int WindowIndex;
        public int Count;
        /// <summary>World tick the open window was (re)opened.</summary>
        public int WindowOpenTick;
        public fixed int TargetIds[Capacity];
        public fixed int LastHitActionTicks[Capacity];
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct EquipmentState
    {
        public const int MaxEquipped = 8;

        /// <summary>Deterministic hash of equipped item + socketed skill ids (Design/11).</summary>
        public uint ComposedMovesetId;
        public int LastCombatTick;
        public fixed int EquippedItemIds[MaxEquipped];
    }

    /// <summary>
    /// Complete per-character sim state (Design/01). Lives in a <see cref="WorldState"/> character slot;
    /// slot index = EntityId - 1, so slot order is entity-id order.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct CharacterState
    {
        public int EntityId;
        public byte Team;
        public byte MassClass;
        /// <summary>1 = slot in use.</summary>
        public byte Active;
        /// <summary><see cref="CharacterHitFlags"/>.</summary>
        public byte HitFlags;
        public CharacterFlags Flags;
        /// <summary>Stable id of the character's <see cref="DefinitionKind.Archetype"/> (0 = none; ids &lt;= 65535).</summary>
        public ushort ArchetypeId;
        public ushort Reserved;

        public MotorState Motor;
        public MotorHits MotorHits;
        public MovementState Movement;
        public ActionState Action;
        public BufferState Buffer;
        public InputEdgeState InputEdges;
        public ExternalVelocity External;
        public ReactionState Reaction;
        public PoiseState Poise;
        public ResourceState Resources;
        public TargetingState Targeting;
        public TimeScaleState TimeScale;
        public StatusEffects Status;
        public HitRegistry Hits;
        public EquipmentState Equipment;

        public bool IsActive => Active != 0;
        public bool HasFlag(CharacterFlags f) => (Flags & f) != 0;
    }

    public static unsafe class CharacterStateExtensions
    {
        public static ref StatusEffect StatusAt(this ref StatusEffects s, int index)
        {
            if ((uint)index >= StatusEffects.Capacity) throw new ArgumentOutOfRangeException(nameof(index));
            return ref Unity.Collections.LowLevel.Unsafe.UnsafeUtility.As<byte, StatusEffect>(ref s.Bytes[index * StatusEffect.Size]);
        }
    }
}
