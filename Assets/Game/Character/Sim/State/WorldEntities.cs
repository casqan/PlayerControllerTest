using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Game.Character.Sim
{
    [Flags]
    public enum ProjectileFlags : byte
    {
        None = 0,
        Hitscan = 1 << 0,
    }

    /// <summary>Sim-stepped projectile (Design/07). 44 bytes, no padding.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ProjectileState
    {
        public const int Size = 44;

        /// <summary>Deterministic projectile id (from <see cref="WorldState.NextProjectileId"/>); 0 = free slot.</summary>
        public uint Id;
        public int OwnerId;
        public Vector3 Position;
        public Vector3 Velocity;
        public ushort DefinitionId;
        public ushort TicksAlive;
        public byte Bounces;
        public ProjectileFlags Flags;
        public byte Active;
        public byte Reserved;
        /// <summary>Free-list link, stored relative so zeroed memory is a valid list: next = index + 1 + NextFreeOffset.</summary>
        public int NextFreeOffset;

        public bool IsActive => Active != 0;
    }

    /// <summary>Sim-owned prop: barrel, mover (Design/01). Pose lives here and is restored before replay. 84 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PropState
    {
        public const int Size = 84;

        /// <summary>slot + 1; 0 = free slot.</summary>
        public int PropId;
        public ushort DefinitionId;
        public byte Active;
        public byte Flags;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 PreviousPosition;
        public Quaternion PreviousRotation;
        public Vector3 Velocity;
        public float Health;
        public int Reserved;

        public bool IsActive => Active != 0;
    }

    public enum PendingHitKind : byte
    {
        None = 0,
        MeleeHit = 1,
        ProjectileHit = 2,
        Explosion = 3,
        /// <summary>Non-damage cross-entity effect (attacker hit-stop, slow debuff ...).</summary>
        Effect = 4,
    }

    /// <summary>
    /// Cross-entity effect queued this tick and applied by the Reactions phase in
    /// (TargetId, SourceEntityId, SourceSequence) order (Design/00 rule 8, Design/06). 56 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PendingHit
    {
        public const int Size = 56;

        public int TargetId;
        public int SourceEntityId;
        /// <summary>Per-source deterministic ordering key (e.g. hitbox window index × 256 + hit index).</summary>
        public int SourceSequence;
        public int SourceActionId;
        public Vector3 Impulse;
        public Vector3 Origin;
        public float Damage;
        public float PoiseDamage;
        public ushort HitboxSpecId;
        public PendingHitKind Kind;
        public byte Flags;
        public int HitStopTicks;
    }

    /// <summary>
    /// Side-effect event types (Design/01 event pipeline). Values are hashed into EventId and stored in snapshots:
    /// append only, never renumber. Each value documents its payload (fields of <see cref="SimEvent"/>).
    /// </summary>
    public enum SimEventType : ushort
    {
        None = 0,

        // ---- Movement (M1; emitted by the movement task) ----

        /// <summary>
        /// Character left the ground by jumping. EntityId = jumper, Position = take-off position,
        /// Param0 = 0 ground jump (reserved: 1+ air jumps), ParamF1 = initial vertical speed (m/s). No source action.
        /// </summary>
        Jumped = 1,

        /// <summary>
        /// Character became grounded after being airborne. EntityId = character, Position = landing position,
        /// ParamF0 = downward impact speed (m/s, &gt;= 0), Param1 = airborne ticks. No source action.
        /// </summary>
        Landed = 2,

        // ---- Actions (M2, Design/04) ----

        /// <summary>
        /// An action started. EntityId = character, SourceActionId = new action, Position = character position,
        /// Param0 = previous action id (0 = from locomotion), Param1 = <see cref="ActionStartKind"/>.
        /// </summary>
        ActionStarted = 3,

        /// <summary>
        /// An action ended without a follow-up action (back to locomotion). SourceActionId = ended action,
        /// Param0 = <see cref="ActionEndKind"/>, Param1 = action tick reached.
        /// </summary>
        ActionEnded = 4,

        /// <summary>An Event window's start tick was crossed. SourceActionId = action, WindowIndex = window index, Param0 = cue id.</summary>
        ActionCue = 5,
    }

    /// <summary>How an action was reached (<see cref="SimEventType.ActionStarted"/> Param1).</summary>
    public enum ActionStartKind : byte
    {
        /// <summary>From locomotion via the entry table.</summary>
        Entry = 0,
        /// <summary>A transition of the current action matched.</summary>
        Transition = 1,
        /// <summary>No transition of the current action matched; the entry table did (Decision #42).</summary>
        Fallback = 2,
    }

    /// <summary>Why an action ended (<see cref="SimEventType.ActionEnded"/> Param0).</summary>
    public enum ActionEndKind : byte
    {
        /// <summary>Reached its length.</summary>
        Completed = 0,
        /// <summary>Move input inside a Cancel window allowing Locomotion.</summary>
        MoveCancel = 1,
    }

    /// <summary>
    /// Rollback-safe side effect (Design/01). <see cref="EventId"/> is content-derived (hash of entity, tick, type,
    /// source action, window index and an optional sub-key; see <see cref="SimEvents"/>), never an ordinal counter.
    /// Build with <see cref="SimEvents.Create"/>, emit with <c>SimEvents.Emit</c>. 40 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SimEvent
    {
        public const int Size = 40;

        public int Tick;
        public uint EventId;
        public SimEventType Type;
        /// <summary>Index of the action window that produced the event (0 if not window-driven).</summary>
        public ushort WindowIndex;
        public int EntityId;
        /// <summary>Stable id of the action that produced the event (0 = none).</summary>
        public int SourceActionId;
        public Vector3 Position;
        public int Param0;
        public int Param1;

        /// <summary><see cref="Param0"/> reinterpreted as float (bit-exact).</summary>
        public float ParamF0
        {
            readonly get => BitConverter.Int32BitsToSingle(Param0);
            set => Param0 = BitConverter.SingleToInt32Bits(value);
        }

        /// <summary><see cref="Param1"/> reinterpreted as float (bit-exact).</summary>
        public float ParamF1
        {
            readonly get => BitConverter.Int32BitsToSingle(Param1);
            set => Param1 = BitConverter.SingleToInt32Bits(value);
        }

        public override readonly string ToString() =>
            $"{Type} id={EventId:X8} tick={Tick} entity={EntityId} action={SourceActionId} window={WindowIndex}";
    }
}
