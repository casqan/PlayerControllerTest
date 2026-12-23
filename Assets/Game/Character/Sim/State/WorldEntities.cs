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

    /// <summary>Bits of <see cref="PropState.Flags"/>.</summary>
    [Flags]
    public enum PropStateFlags : byte
    {
        None = 0,
        /// <summary>Health reached 0; detonates at <see cref="PropState.DetonateTick"/> (phase 11).</summary>
        Detonating = 1 << 0,
        /// <summary>Detonated; the slot is cleared on the next tick. Its collider is disabled (enabled = Active &amp;&amp; !Destroyed).</summary>
        Destroyed = 1 << 1,
    }

    /// <summary>Sim-owned prop: barrel, mover (Design/01). Pose lives here and is restored before replay. 88 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PropState
    {
        public const int Size = 88;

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
        /// <summary>World tick the prop detonates (valid while <see cref="PropStateFlags.Detonating"/> is set).</summary>
        public int DetonateTick;
        /// <summary>Last character that damaged it (inherited through chain reactions); 0 = none. The explosion's source.</summary>
        public int OwnerEntityId;

        public bool IsActive => Active != 0;
        public bool IsSolid => Active != 0 && (Flags & (byte)PropStateFlags.Destroyed) == 0;
    }

    public enum PendingHitKind : byte
    {
        None = 0,
        MeleeHit = 1,
        ProjectileHit = 2,
        Explosion = 3,
        /// <summary>Non-damage cross-entity effect (attacker hit-stop, slow debuff ...).</summary>
        Effect = 4,
        /// <summary>Attacker-side effect entry: hit-stop and energy for the attacker (TargetId = attacker; M3, favour-the-attacker friendly).</summary>
        HitStopOnly = 5,
    }

    /// <summary>What <see cref="PendingHit.TargetId"/> refers to.</summary>
    public enum PendingTargetKind : byte
    {
        Character = 0,
        /// <summary>TargetId is a prop id (stored positive in the queue).</summary>
        Prop = 1,
    }

    /// <summary>Bits of <see cref="PendingHit.Flags"/>.</summary>
    [Flags]
    public enum PendingHitFlags : byte
    {
        None = 0,
        AffectsSelf = 1 << 0,
        Radial = 1 << 1,
        Unblockable = 1 << 2,
        IgnoreArmor = 1 << 3,
    }

    /// <summary>
    /// Cross-entity effect queued this tick and applied by the Reactions phase in
    /// (TargetKind, TargetId, SourceEntityId, SourceSequence) order (Design/00 rule 8, Design/06). 72 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PendingHit
    {
        public const int Size = 72;

        public int TargetId;
        public int SourceEntityId;
        /// <summary>Per-source ordinal assigned at generation (0..n in generation order); makes the apply order total. Explosions use propId * 256 + ordinal so two blasts with the same owner never collide on EventId.</summary>
        public int SourceSequence;
        public int SourceActionId;
        public Vector3 Impulse;
        public Vector3 Origin;
        public float Damage;
        public float PoiseDamage;
        public ushort HitboxSpecId;
        public PendingHitKind Kind;
        /// <summary><see cref="PendingHitFlags"/>.</summary>
        public byte Flags;
        /// <summary>The victim's hit-stop (world ticks, already scaled by the global multiplier).</summary>
        public int HitStopTicks;
        /// <summary>Radial hits: explosion radius (m) used for falloff reference; 0 otherwise.</summary>
        public float Radius;
        /// <summary>Energy the attacker gains (applied through the attacker's Effect entry).</summary>
        public float EnergyGain;
        /// <summary>Hit-stop the attacker gets (world ticks); applied through the HitStopOnly entry.</summary>
        public int AttackerHitStopTicks;
        public ushort ReactionOverrideId;
        public PendingTargetKind TargetKind;
        public byte Reserved;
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

        // ---- Combat (M3, Design/06, 07). Character ids are >= 1; prop events use EntityId = -propId. ----
        // EventId caveat: two attackers can hit one victim in the same tick with the same action id, so HitLanded and
        // ReactionStarted carry sourceEntityId * 256 + windowIndex in the window-index slot of the EventId hash
        // (see SimEvents.CombatWindowKey) and the hit's SourceSequence as subKey.

        /// <summary>
        /// A hit was applied. EntityId = victim, SourceActionId = attacker's action, Position = victim position,
        /// ParamF0 = damage dealt (Param0 bits), Param1 = <see cref="SimEvents.PackHitLanded"/>: tier in the low 8 bits
        /// (<see cref="ReactionTier"/>; Flinch for a flinch, None for super-armor absorption), attacker entity id above
        /// (0 = environment / ownerless explosion). Read back with <see cref="SimEvents.HitLandedTier"/> / <see cref="SimEvents.HitLandedAttacker"/>.
        /// </summary>
        HitLanded = 6,

        /// <summary>
        /// A hit was ignored because the victim was invulnerable. EntityId = victim, SourceActionId = attacker's action,
        /// Position = victim position, Param0 = attacker entity id.
        /// </summary>
        HitBlockedByInvuln = 7,

        /// <summary>
        /// A Forced reaction action started. EntityId = victim, SourceActionId = reaction action id, Position = victim
        /// position, Param0 = <see cref="ReactionTier"/>, Param1 = reaction id (the action id, truncated as in ReactionState.ReactionId).
        /// </summary>
        ReactionStarted = 8,

        /// <summary>Poise reached 0. EntityId = victim, Position = victim position, Param0 = attacker entity id.</summary>
        PoiseBroken = 9,

        /// <summary>
        /// A reacting character hit a wall. EntityId = character, Position = position, ParamF0 = impact speed (m/s),
        /// Param1 = <see cref="ImpactKind"/> applied.
        /// </summary>
        WallImpact = 10,

        /// <summary>
        /// A reacting character hit the ground. EntityId = character, Position = position, ParamF0 = impact speed (m/s),
        /// Param1 = <see cref="ImpactKind"/> applied.
        /// </summary>
        GroundImpact = 11,

        /// <summary>The get-up after a knockdown finished. EntityId = character, Position = position.</summary>
        GotUp = 12,

        /// <summary>
        /// A character died. EntityId = character, Position = position, ParamF0 = magnitude of the last impulse (for the
        /// cosmetic ragdoll), Param1 = killer entity id (0 = none).
        /// </summary>
        Died = 13,

        /// <summary>
        /// Hit-stop started or was extended. EntityId = the frozen character, Param0 = remaining ticks, Param1 = 1 if
        /// local-cosmetic-only (PvP victim: no sim freeze), else 0.
        /// </summary>
        HitStopStarted = 14,

        /// <summary>A prop took damage. EntityId = -propId, Position = prop position, ParamF0 = damage, Param1 = attacker entity id.</summary>
        PropDamaged = 15,

        /// <summary>A prop detonated. EntityId = -propId, Position = prop position, ParamF0 = explosion radius, Param1 = owner entity id.</summary>
        PropDetonated = 16,

        /// <summary>A resource pool ran dry while being drained. EntityId = character, Param0 = <see cref="ResourceKind"/>.</summary>
        ResourceDepleted = 17,

        /// <summary>
        /// An action could not start for lack of a resource or because of a cooldown. EntityId = character,
        /// SourceActionId = the action, ParamF0 = amount needed (Param0 bits), Param1 = <see cref="ResourceKind"/> (0 = cooldown).
        /// </summary>
        ActionRejectedResource = 18,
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
        /// <summary>Started by the sim (reaction, M3): ignores buffer, cancel mask and costs.</summary>
        Forced = 3,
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
