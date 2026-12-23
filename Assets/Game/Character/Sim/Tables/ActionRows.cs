using System;
using System.Runtime.InteropServices;

namespace Game.Character.Sim
{
    // Baked, immutable action / moveset data (Design/04, 05). Authored as ScriptableObjects in Game.Character.Data and
    // baked into SimTables at load; the sim reads only these rows. Every row is blittable and padding-free (hashed raw
    // into SimTables.ContentHash). Enum values are serialized and hashed: append only, never renumber.

    /// <summary>Global execution tiers (Design/04). Order matters: buffer replacement compares tiers.</summary>
    public enum ActionTier : byte
    {
        Locomotion = 0,
        Basic = 1,
        Skill = 2,
        Evade = 3,
        Ultimate = 4,
        /// <summary>Sim only (reactions, M3); never produced by input.</summary>
        Forced = 5,
    }

    /// <summary>
    /// What a <c>Cancel</c> window allows to interrupt (Design/04 "allow-list"). One bit per input category. An intent's
    /// category comes from its button (<see cref="ActionInput.CategoryOf"/>); <see cref="Locomotion"/> means "move input
    /// ends the action" (move-to-cancel recovery tail), <see cref="Jump"/> a jump-cancel (Decision #56).
    /// </summary>
    [Flags]
    public enum CancelCategory : ushort
    {
        None = 0,
        Locomotion = 1 << 0,
        Jump = 1 << 1,
        Basic = 1 << 2,
        Skill = 1 << 3,
        Evade = 1 << 4,
        Ultimate = 1 << 5,
        AllInput = Locomotion | Jump | Basic | Skill | Evade | Ultimate,
    }

    /// <summary>Tagged window types (Design/04 "Window types").</summary>
    public enum ActionWindowType : byte
    {
        None = 0,
        Startup = 1,
        Active = 2,
        Recovery = 3,
        /// <summary>Param = HitboxSpec id (M3).</summary>
        Hitbox = 4,
        /// <summary>Mask = <see cref="CancelCategory"/> allow-list.</summary>
        Cancel = 5,
        InputBuffer = 6,
        Invulnerable = 7,
        /// <summary>Value = poise bonus (M3).</summary>
        SuperArmor = 8,
        /// <summary>Param = kind (M4).</summary>
        PerfectDefense = 9,
        /// <summary>Value = max turn rate, degrees per action tick.</summary>
        Tracking = 10,
        /// <summary>Param = projectile id (M5). Fires once when its start tick is crossed.</summary>
        SpawnProjectile = 11,
        /// <summary>Param = cue id. Fires once (SimEvent ActionCue) when its start tick is crossed.</summary>
        Event = 12,
        /// <summary>Value = LocomotionWeight override for the range.</summary>
        Locomotion = 13,
    }

    /// <summary>Per-action flags (Design/03, 04). Values are hashed: append only.</summary>
    [Flags]
    public enum ActionFlags : uint
    {
        None = 0,
        /// <summary>Empty allow-list for input tiers (authored Cancel windows and tier defaults are ignored). Does not block Forced.</summary>
        Uncancellable = 1u << 0,
        /// <summary>Every input category may interrupt at any tick (e.g. certain ultimates).</summary>
        CanCancelAnything = 1u << 1,
        /// <summary>Action motion stops at a ledge instead of carrying the character off (Design/03, Decision #59).</summary>
        StopAtLedge = 1u << 2,
        /// <summary>A lunge stops at the target's contact distance (Design/03, Decision #59).</summary>
        StopOnTargetContact = 1u << 3,
        /// <summary>The action's GravityScale replaces the movement mode's (e.g. air-combo hover).</summary>
        OverrideGravityScale = 1u << 4,
        /// <summary>At start, face the intent's stick direction (camera-relative) if the stick is outside the dead zone.</summary>
        FaceIntentDirection = 1u << 5,
        /// <summary>Starting the action performs a jump (Jump is an entry-table action, Decision #56).</summary>
        StartsJump = 1u << 6,
        /// <summary>Holding Dodge when this action ends (or is move-cancelled) enters Sprint (Design/02: sprint = hold Dodge after a dodge).</summary>
        ArmsSprint = 1u << 7,
        /// <summary>A Forced reaction action (flinch-free hit reaction, knockback, launch, knockdown, get-up, death; M3). Wall/ground impacts apply only while this runs.</summary>
        ForcedReaction = 1u << 8,
        /// <summary>The reaction is airborne (launch): the movement mode treats the character as ungrounded while it runs (M3).</summary>
        Ungrounded = 1u << 9,
    }

    /// <summary>Where an action's motion comes from (Design/13, Decision #46).</summary>
    public enum ActionMotionKind : byte
    {
        None = 0,
        /// <summary>Authored distance / easing curve, baked per tick (primary).</summary>
        CodeCurve = 1,
        /// <summary>Root motion sampled from a clip at bake time into a per-tick curve.</summary>
        BakedRootMotion = 2,
    }

    /// <summary>One action (Design/04). 56 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ActionRow
    {
        /// <summary>Length in action ticks (60 Hz). The action occupies ticks 0..Length-1 and ends when tick Length is reached.</summary>
        public int LengthTicks;
        public ActionFlags Flags;
        public ActionTier Tier;
        public ActionMotionKind MotionKind;
        /// <summary>Buffer expiry for intents buffered during this action, scaled action ticks; 0 = tuning default.</summary>
        public ushort BufferExpiryTicks;
        /// <summary>Resource paid once when the action starts from input (never refunded, never paid by Forced starts; M3).</summary>
        public ResourceKind StartCostResource;
        /// <summary>Resource drained every action tick (M3; 0 = none).</summary>
        public ResourceKind PerTickCostResource;
        /// <summary>1-based cooldown slot into <see cref="ResourceState.CooldownTicks"/> (slot - 1); 0 = none.</summary>
        public byte CooldownSlot;
        public byte Reserved;
        /// <summary>Share of locomotion velocity kept during the action (attacks 0, aim-walk 0.5). Locomotion windows override it.</summary>
        public float LocomotionWeight;
        /// <summary>Used when <see cref="ActionFlags.OverrideGravityScale"/> is set.</summary>
        public float GravityScale;
        /// <summary>Slice of <see cref="PoolKind.ActionWindows"/>, sorted by (start, type).</summary>
        public int WindowStart;
        public int WindowCount;
        /// <summary>Slice of <see cref="PoolKind.ActionMotion"/>: LengthTicks + 1 cumulative samples, or 0 if no motion.</summary>
        public int MotionStart;
        public int MotionCount;
        public float StartCostAmount;
        public float PerTickCost;
        /// <summary>Energy gained by the attacker per hit of this action (added to the hitbox spec's EnergyGain; M3).</summary>
        public float EnergyGainOnHit;
        /// <summary>Cooldown started at action start, world ticks (0 = none).</summary>
        public ushort CooldownTicks;
        public ushort Reserved1;

        public bool Has(ActionFlags f) => (Flags & f) != 0;
    }

    /// <summary>A tagged window over inclusive action ticks [Start, End]. 16 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ActionWindowRow
    {
        public ActionWindowType Type;
        public byte Reserved;
        /// <summary>Cancel: <see cref="CancelCategory"/> allow-list; otherwise 0.</summary>
        public ushort Mask;
        public ushort Start;
        public ushort End;
        /// <summary>Tracking: degrees per action tick. Locomotion: weight. SuperArmor: poise bonus.</summary>
        public float Value;
        /// <summary>Hitbox spec id, cue id, projectile id, perfect-defense kind.</summary>
        public int Param;

        public bool Overlaps(int lo, int hi) => Start <= hi && End >= lo;
    }

    /// <summary>
    /// Cumulative action motion at an action tick, in the action's motion frame (yaw <see cref="ActionState.MotionYaw"/>
    /// at the time of each step): metres forward / right, and degrees of yaw. Sample k = total since tick 0. 12 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ActionMotionSample
    {
        public float Forward;
        public float Right;
        public float Yaw;
    }

    /// <summary>Stick direction condition, classified at fire time against the facing (Design/05).</summary>
    public enum TransitionDirection : byte
    {
        Any = 0,
        Neutral = 1,
        Forward = 2,
        Back = 3,
        Left = 4,
        Right = 5,
        /// <summary>Any non-neutral direction.</summary>
        AnyDirectional = 6,
    }

    public enum GroundCondition : byte
    {
        Any = 0,
        Grounded = 1,
        Airborne = 2,
    }

    /// <summary>Resource a transition requires (Design/10). Costs are paid from M3; requirements are already matched.</summary>
    public enum ResourceKind : byte
    {
        None = 0,
        Health = 1,
        Stamina = 2,
        Energy = 3,
    }

    /// <summary>One ordered combo-graph transition (Design/05). 44 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TransitionRow
    {
        public int TargetActionId;
        /// <summary>Single <see cref="InputButton"/> bit.</summary>
        public uint Button;
        /// <summary>Press matches Press and Tap intents; Tap, Hold and Release match only themselves.</summary>
        public IntentType Intent;
        public TransitionDirection Direction;
        public GroundCondition Ground;
        public ResourceKind RequirementResource;
        /// <summary>Hold: threshold in world ticks (0 = tuning default).</summary>
        public ushort HoldTicks;
        /// <summary>Inclusive scaled-action-tick range of the current action the intent must fire in; -1 = unbounded.</summary>
        public short TimingStart;
        public short TimingEnd;
        public ushort Reserved;
        /// <summary><see cref="CharacterFlags"/> that must all be set / must all be clear.</summary>
        public uint RequiredFlags;
        public uint ForbiddenFlags;
        /// <summary>Buttons that must all be held / must all be released at fire time.</summary>
        public uint HeldMask;
        public uint NotHeldMask;
        /// <summary>Combo memory condition (dodge offset, M4); 0 = none.</summary>
        public int ComboMemoryActionId;
        public float RequirementAmount;

        public bool HasTiming => TimingStart >= 0 || TimingEnd >= 0;
    }

    /// <summary>A moveset (Design/05): its entry table and per-action transition lists. 16 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MovesetRow
    {
        /// <summary>Slice of <see cref="PoolKind.Transitions"/>: the ordered entry table.</summary>
        public int EntryStart;
        public int EntryCount;
        /// <summary>Slice of <see cref="PoolKind.MovesetActions"/>, sorted by action id.</summary>
        public int ActionsStart;
        public int ActionsCount;
    }

    /// <summary>An action's outgoing transitions inside one moveset. 16 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MovesetActionRow
    {
        public int ActionId;
        /// <summary>Slice of <see cref="PoolKind.Transitions"/>, in authored order.</summary>
        public int TransitionStart;
        public int TransitionCount;
        public int Reserved;
    }
}
