using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Game.Character.Sim
{
    // Baked, immutable combat data (M3; Design/06, 07, 10). Same rules as ActionRows.cs: blittable, padding-free (hashed
    // raw into SimTables.ContentHash), enum values append-only. Authored in Game.Character.Data, read via CombatData.

    /// <summary>Shape of one keyed hit volume (<see cref="HitShapeKey.Kind"/>).</summary>
    public enum HitShapeKind : byte
    {
        Sphere = 0,
        /// <summary>Capsule along the key rotation's local Y axis: Extents.x = radius, Extents.y = half the segment length.</summary>
        Capsule = 1,
        /// <summary>Oriented box: Extents = half size per local axis.</summary>
        Box = 2,
    }

    /// <summary>Behaviour bits of a hitbox spec. Values are hashed: append only.</summary>
    [Flags]
    public enum HitboxFlags : uint
    {
        None = 0,
        /// <summary>The impulse points away from the hit shape centre (explosion-like) instead of using ImpulseLocal's direction.</summary>
        Radial = 1u << 0,
        /// <summary>May hit its own attacker (lifts only the self-exclusion; never overrides friendly fire for others).</summary>
        AffectsSelf = 1u << 1,
        /// <summary>Armor / SuperArmor scaling of the impulse does not apply.</summary>
        IgnoreArmor = 1u << 2,
        /// <summary>Cannot be blocked / parried (M4); stored now so the data does not change later.</summary>
        Unblockable = 1u << 3,
    }

    /// <summary>
    /// A hitbox spec (Design/07): damage, poise damage, impulse and the keyed shapes swept while a <c>Hitbox</c> window
    /// is open. <see cref="ActionWindowRow.Param"/> of the window holds the spec's stable id. 44 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct HitboxSpecRow
    {
        /// <summary>Slice of <see cref="PoolKind.HitShapes"/>, sorted by key tick (several keys may share a tick).</summary>
        public int ShapeStart;
        public int ShapeCount;
        public float Damage;
        public float PoiseDamage;
        /// <summary>Impulse in the attacker's frame (x right, y up, z forward), rotated by the attacker's facing.</summary>
        public Vector3 ImpulseLocal;
        /// <summary>Energy the attacker gains per hit (through an Effect entry).</summary>
        public float EnergyGain;
        /// <summary>Hit-stop given to attacker and PvE victim, world ticks (before the global multiplier).</summary>
        public ushort HitStopTicks;
        /// <summary>0 = a target is hit once per window; &gt; 0 = it can be re-hit every this many scaled action ticks.</summary>
        public ushort MultiHitIntervalTicks;
        /// <summary>
        /// 0 = none. Otherwise the stable id (&lt;= 65535, validated at bake) of a Forced action that replaces the one the
        /// reaction table would start; the tier used is still <see cref="MinReaction"/> and up.
        /// </summary>
        public ushort ReactionOverrideId;
        /// <summary>Reaction floor: the tier can be higher (impulse size, juggle), never lower.</summary>
        public ReactionTier MinReaction;
        public byte Reserved0;
        public HitboxFlags Flags;

        public bool Has(HitboxFlags f) => (Flags & f) != 0;
    }

    /// <summary>
    /// One keyed hit volume in character space (relative to the attacker's motor position and rotation). Between keys of
    /// consecutive ticks the centre lerps and the rotation slerps; held after the last key. 44 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct HitShapeKey
    {
        /// <summary>Action tick, relative to the Hitbox window's start (0 = first tick of the window).</summary>
        public ushort Tick;
        public HitShapeKind Kind;
        public byte Reserved;
        public Vector3 Center;
        /// <summary>Sphere: x = radius. Capsule: x = radius, y = half segment length. Box: half size.</summary>
        public Vector3 Extents;
        public Quaternion Rotation;
    }

    /// <summary>What happens when a reaction hits a wall / the ground (Design/06 "Wall and ground impacts").</summary>
    public enum ImpactKind : byte
    {
        /// <summary>Velocity along the surface normal is zeroed.</summary>
        Stop = 0,
        /// <summary>Reflect about the normal, scaled by <see cref="ImpactRow.Coefficient"/>.</summary>
        Reflect = 1,
        /// <summary>Start Forced action <see cref="ImpactRow.ForcedActionId"/> (wall splat, launch landing → knockdown).</summary>
        ForcedAction = 2,
    }

    /// <summary>Impact handling for one surface kind. 16 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ImpactRow
    {
        public ImpactKind Kind;
        public byte Reserved0;
        public ushort Reserved1;
        public float Coefficient;
        public int ForcedActionId;
        /// <summary>Minimum impact speed (m/s) for the impact to apply.</summary>
        public float MinSpeed;
    }

    /// <summary>Reaction data for one tier of one reaction set. 52 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ReactionRow
    {
        public ReactionTier Tier;
        public byte Reserved0;
        /// <summary>External planar speed cap in m/s (0 = <see cref="CombatTuning.MaxExternalSpeed"/>).</summary>
        public ushort MaxExternalSpeed;
        /// <summary>Forced action started for this tier (0 = none, e.g. Flinch).</summary>
        public int ForcedActionId;
        public float ImpulseMultiplier;
        /// <summary>Gravity scale while the reaction runs (juggle, e.g. 0.6); 1 = unchanged. Applied through the action's OverrideGravityScale path.</summary>
        public float GravityScale;
        public ImpactRow OnWall;
        public ImpactRow OnGround;
        /// <summary><see cref="CancelCategory"/> bits allowed to cancel once the airborne recovery minimum has passed.</summary>
        public ushort AirRecoveryCancelMask;
        public ushort Reserved1;
    }

    /// <summary>A reaction set (one per archetype family): slice of <see cref="PoolKind.ReactionRows"/>, sorted by tier, one row per tier. 8 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ReactionSetRow
    {
        public int RowStart;
        public int RowCount;
    }

    /// <summary>Behaviour bits of an archetype.</summary>
    [Flags]
    public enum ArchetypeFlags : uint
    {
        None = 0,
        /// <summary>Driven by a player (PvP resolves from both sides having this).</summary>
        PlayerControlled = 1u << 0,
        /// <summary>Training dummy.</summary>
        Dummy = 1u << 1,
    }

    /// <summary>
    /// Static per-archetype combat stats. Mass is fixed per archetype in M3. <see cref="CharacterSpawn.ArchetypeId"/>
    /// selects it; the maxima initialise the pools at spawn. 56 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct CharacterArchetypeRow
    {
        public float Mass;
        public float MaxHealth;
        public float MaxPoise;
        public float PoiseRegenPerTick;
        public float StaminaMax;
        public float StaminaRegenPerTick;
        public float EnergyMax;
        public float HealthRegenPerTick;
        /// <summary>Thresholds on |impulse| / Mass (before multipliers): below Knockback → Stagger, below Launch → Knockback, else Launch.</summary>
        public float KnockbackImpulse;
        public float LaunchImpulse;
        /// <summary>Stable id of a <see cref="DefinitionKind.ReactionSet"/> (0 = none).</summary>
        public int ReactionSetId;
        public ushort PoiseRegenDelayTicks;
        public ushort StaminaRegenDelayTicks;
        /// <summary>0..3 (Light, Medium, Heavy, Boss), copied to <see cref="CharacterState.MassClass"/> at spawn.</summary>
        public byte MassClass;
        public byte Reserved0;
        public ushort Reserved1;
        public ArchetypeFlags Flags;

        public bool Has(ArchetypeFlags f) => (Flags & f) != 0;
    }

    /// <summary>Behaviour bits of a prop definition.</summary>
    [Flags]
    public enum PropDefFlags : byte
    {
        None = 0,
        /// <summary>The explosion is blocked by static geometry (<see cref="ISimWorldQuery.LineOfSight"/>).</summary>
        ExplosionNeedsLineOfSight = 1 << 0,
    }

    /// <summary>
    /// A sim prop definition (barrel...). <see cref="PropState.DefinitionId"/> refers to its stable id. 44 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PropDefRow
    {
        public float MaxHealth;
        public float ExplosionRadius;
        public float ExplosionDamage;
        public float ExplosionPoise;
        /// <summary>Falloff exponent: factor = (1 - d / radius) ^ Falloff.</summary>
        public float Falloff;
        /// <summary>x = radial (planar) impulse magnitude, y = extra vertical impulse, z = reserved (0). Scaled by falloff.</summary>
        public Vector3 ExplosionImpulse;
        public ushort HitStopTicks;
        /// <summary>0 = none; reserved for the KCC collision setup (SimProp layer, M3: 1 = solid static-like).</summary>
        public byte CollisionKind;
        public PropDefFlags Flags;
        /// <summary>Body capsule for hits (base at <see cref="PropState.Position"/>, like characters).</summary>
        public float BodyRadius;
        public float BodyHeight;

        public bool Has(PropDefFlags f) => (Flags & f) != 0;
    }
}
