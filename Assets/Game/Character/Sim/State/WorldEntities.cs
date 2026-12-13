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

    public enum SimEventType : ushort
    {
        None = 0,
    }

    /// <summary>
    /// Rollback-safe side effect (Design/01). EventId is content-derived (hash of entity, tick, type, source action,
    /// window index), never an ordinal counter. 40 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SimEvent
    {
        public const int Size = 40;

        public int Tick;
        public uint EventId;
        public SimEventType Type;
        public ushort Reserved;
        public int EntityId;
        public int SourceActionId;
        public Vector3 Position;
        public int Param0;
        public int Param1;
    }
}
