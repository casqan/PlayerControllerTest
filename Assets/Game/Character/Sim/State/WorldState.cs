using System;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>Character slots. Slot i holds entity id i + 1, so ascending slot order = ascending entity-id order.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct CharacterArray
    {
        public const int Capacity = SimConstants.MaxCharacters;
        public const int Stride = SimConstants.CharacterStride;

        internal fixed byte Bytes[Capacity * Stride];
    }

    /// <summary>Projectile pool with an intrusive free-list (LIFO). Zeroed memory = all slots free, in index order.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct ProjectileArray
    {
        public const int Capacity = SimConstants.MaxProjectiles;

        /// <summary>Index of the first free slot; == Capacity when full.</summary>
        public int FreeHead;
        public int ActiveCount;
        internal fixed byte Bytes[Capacity * ProjectileState.Size];
    }

    /// <summary>Sim-owned props. Slot i holds prop id i + 1.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct PropArray
    {
        public const int Capacity = SimConstants.MaxProps;

        internal fixed byte Bytes[Capacity * PropState.Size];
    }

    /// <summary>World queue of cross-entity effects for the current tick (Design/00 rule 8).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct PendingHitQueue
    {
        public const int Capacity = SimConstants.MaxPendingHits;

        public int Count;
        /// <summary>Pushes dropped this tick because the queue was full (should stay 0; surfaced to debug).</summary>
        public int Overflow;
        internal fixed byte Bytes[Capacity * PendingHit.Size];
    }

    /// <summary>
    /// This tick's SimEvent set. Cleared at the start of every SimulateWorld, so the snapshot of tick N+1 holds tick N's
    /// events. Write only through <see cref="SimEvents.Emit(ref SimEventBuffer, in SimEvent)"/> (dedup + overflow).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct SimEventBuffer
    {
        public const int Capacity = SimConstants.MaxEventsPerTick;

        public int Count;
        /// <summary>Emits dropped this tick because the buffer was full (should stay 0; surfaced to debug).</summary>
        public int Overflow;
        /// <summary>Emits dropped this tick because an event with the same EventId was already emitted (a content-key bug).</summary>
        public int Duplicates;
        public int Reserved;
        internal fixed byte Bytes[Capacity * SimEvent.Size];
    }

    /// <summary>
    /// All mutable sim state in one blittable block (Design/01). Snapshotted whole into the ring buffer and hashed over
    /// raw bytes. <see cref="Tick"/> is the index of the next tick to simulate (= number of ticks simulated).
    /// Create with <see cref="WorldStateOps.Reset"/> (zeroes everything, including slack bytes) — zeroed memory is a
    /// valid empty world. Large (~170 KB): keep it on the heap (class field / array), pass by ref.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct WorldState
    {
        /// <summary>World RNG state (seeded; advance only through <see cref="WorldStateOps.NextRandom"/>).</summary>
        public ulong RngState;
        public int Tick;
        public uint NextProjectileId;

        public CharacterArray Characters;
        public ProjectileArray Projectiles;
        public PropArray Props;
        public PendingHitQueue Pending;
        public SimEventBuffer Events;
    }

    /// <summary>Spawn parameters for <see cref="WorldStateOps.AddCharacter"/>.</summary>
    public struct CharacterSpawn
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public byte Team;
        public byte MassClass;
        /// <summary>Stable id of the character's moveset (0 = none). Written to Equipment.ComposedMovesetId.</summary>
        public int MovesetId;
        /// <summary>Stable id of the character's archetype (0 = none; must be &lt;= 65535). Stats come from the baked table.</summary>
        public int ArchetypeId;
    }

    /// <summary>Accessors and structural operations on <see cref="WorldState"/>. Stateless.</summary>
    public static unsafe class WorldStateOps
    {
        // ---------------- Whole-world ----------------

        /// <summary>Zero the whole block (every byte, including slack) and seed the RNG.</summary>
        public static void Reset(ref WorldState world, ulong seed = 0)
        {
            fixed (WorldState* p = &world)
                UnsafeUtility.MemClear(p, sizeof(WorldState));
            world.RngState = seed;
        }

        /// <summary>SplitMix64 step on the world RNG (the only RNG the sim may use).</summary>
        public static ulong NextRandom(ref WorldState world)
        {
            ulong z = world.RngState += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        // ---------------- Characters ----------------

        public static ref CharacterState CharacterAtSlot(this ref WorldState world, int slot)
        {
            if ((uint)slot >= CharacterArray.Capacity) throw new ArgumentOutOfRangeException(nameof(slot));
            return ref UnsafeUtility.As<byte, CharacterState>(ref world.Characters.Bytes[slot * CharacterArray.Stride]);
        }

        /// <summary>Character by entity id (1-based). Throws for ids out of range; check <see cref="CharacterState.IsActive"/>.</summary>
        public static ref CharacterState Character(this ref WorldState world, int entityId) =>
            ref world.CharacterAtSlot(entityId - 1);

        public static bool IsCharacterActive(this ref WorldState world, int entityId) =>
            entityId >= 1 && entityId <= CharacterArray.Capacity && world.Character(entityId).Active != 0;

        /// <summary>Copy of a character from a readonly world (presentation / debug).</summary>
        public static CharacterState GetCharacter(this in WorldState world, int entityId)
        {
            int slot = entityId - 1;
            if ((uint)slot >= CharacterArray.Capacity) throw new ArgumentOutOfRangeException(nameof(entityId));
            fixed (byte* p = world.Characters.Bytes)
                return *(CharacterState*)(p + slot * CharacterArray.Stride);
        }

        public static int CountCharacters(this ref WorldState world)
        {
            int n = 0;
            for (int s = 0; s < CharacterArray.Capacity; s++)
                if (world.CharacterAtSlot(s).Active != 0) n++;
            return n;
        }

        /// <summary>
        /// Occupy the lowest free slot and return its entity id (slot + 1), or 0 if full. The slot is zeroed first, then
        /// defaults are written (identity rotation, scale 1.0, gravity scale 1, locomotion weight 1, Grounded mode).
        /// </summary>
        public static int AddCharacter(ref WorldState world, in CharacterSpawn spawn) => AddCharacter(ref world, in spawn, null);

        /// <summary>
        /// As <see cref="AddCharacter(ref WorldState, in CharacterSpawn)"/>; when <paramref name="tables"/> resolves
        /// <see cref="CharacterSpawn.ArchetypeId"/>, the archetype's mass class and pool maxima / regen rates are written into
        /// the character (Health, Poise and Stamina start full, Energy empty).
        /// </summary>
        public static int AddCharacter(ref WorldState world, in CharacterSpawn spawn, SimTables tables)
        {
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active != 0) continue;

                ClearCharacterSlot(ref world, slot);
                Quaternion rot = spawn.Rotation;
                if (rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f) rot = Quaternion.identity;

                c.EntityId = slot + 1;
                c.Active = 1;
                c.Team = spawn.Team;
                c.MassClass = spawn.MassClass;
                c.Equipment.ComposedMovesetId = (uint)spawn.MovesetId;
                c.Motor.Position = spawn.Position;
                c.Motor.Rotation = rot;
                c.Motor.PreviousPosition = spawn.Position;
                c.Motor.PreviousRotation = rot;
                c.Motor.GroundNormal = Vector3.up;
                c.Motor.InnerGroundNormal = Vector3.up;
                c.Motor.OuterGroundNormal = Vector3.up;
                c.Movement.DesiredRotation = rot;
                c.Movement.GravityScale = 1f;
                c.Movement.LocomotionWeight = 1f;
                c.Movement.ModeId = MovementModeId.Grounded;
                c.Movement.ModeEnteredTick = world.Tick;
                c.TimeScale.ScaleFx = Fixed16.One;
                c.ArchetypeId = (ushort)spawn.ArchetypeId;
                if (tables != null && spawn.ArchetypeId != 0 && tables.TryGetArchetype(spawn.ArchetypeId, out CharacterArchetypeRow arch))
                {
                    c.MassClass = arch.MassClass;
                    c.Resources.Health = new ResourcePool { Current = arch.MaxHealth, Max = arch.MaxHealth, RegenPerTick = arch.HealthRegenPerTick };
                    c.Resources.Stamina = new ResourcePool { Current = arch.StaminaMax, Max = arch.StaminaMax, RegenPerTick = arch.StaminaRegenPerTick };
                    c.Resources.Energy = new ResourcePool { Current = 0f, Max = arch.EnergyMax };
                    c.Poise.Current = c.Poise.Max = arch.MaxPoise;
                }

                return c.EntityId;
            }
            return 0;
        }

        /// <summary>Free a character slot (zeroes it). Ids are reused by the next AddCharacter into that slot.</summary>
        public static void RemoveCharacter(ref WorldState world, int entityId) => ClearCharacterSlot(ref world, entityId - 1);

        private static void ClearCharacterSlot(ref WorldState world, int slot)
        {
            if ((uint)slot >= CharacterArray.Capacity) throw new ArgumentOutOfRangeException(nameof(slot));
            fixed (byte* p = world.Characters.Bytes)
                UnsafeUtility.MemClear(p + slot * CharacterArray.Stride, CharacterArray.Stride);
        }

        // ---------------- Projectiles ----------------

        public static ref ProjectileState ProjectileAt(this ref WorldState world, int index)
        {
            if ((uint)index >= ProjectileArray.Capacity) throw new ArgumentOutOfRangeException(nameof(index));
            return ref UnsafeUtility.As<byte, ProjectileState>(ref world.Projectiles.Bytes[index * ProjectileState.Size]);
        }

        /// <summary>
        /// Take a slot from the free-list, zero it, assign the next deterministic projectile id. Returns the slot index,
        /// or -1 if the pool is full.
        /// </summary>
        public static int SpawnProjectile(ref WorldState world, int ownerId, ushort definitionId, Vector3 position, Vector3 velocity, ProjectileFlags flags)
        {
            ref ProjectileArray pa = ref world.Projectiles;
            int index = pa.FreeHead;
            if (index < 0 || index >= ProjectileArray.Capacity) return -1;

            ref ProjectileState p = ref world.ProjectileAt(index);
            pa.FreeHead = index + 1 + p.NextFreeOffset;
            p = default;
            p.Id = ++world.NextProjectileId;
            p.OwnerId = ownerId;
            p.DefinitionId = definitionId;
            p.Position = position;
            p.Velocity = velocity;
            p.Flags = flags;
            p.Active = 1;
            pa.ActiveCount++;
            return index;
        }

        /// <summary>Return a slot to the free-list (zeroed except the link).</summary>
        public static void DespawnProjectile(ref WorldState world, int index)
        {
            ref ProjectileState p = ref world.ProjectileAt(index);
            if (p.Active == 0) return;
            ref ProjectileArray pa = ref world.Projectiles;
            p = default;
            p.NextFreeOffset = pa.FreeHead - index - 1;
            pa.FreeHead = index;
            pa.ActiveCount--;
        }

        // ---------------- Props ----------------

        public static ref PropState PropAtSlot(this ref WorldState world, int slot)
        {
            if ((uint)slot >= PropArray.Capacity) throw new ArgumentOutOfRangeException(nameof(slot));
            return ref UnsafeUtility.As<byte, PropState>(ref world.Props.Bytes[slot * PropState.Size]);
        }

        /// <summary>Prop by prop id (1-based).</summary>
        public static ref PropState Prop(this ref WorldState world, int propId) => ref world.PropAtSlot(propId - 1);

        /// <summary>Occupy the lowest free prop slot; returns prop id or 0 if full.</summary>
        public static int AddProp(ref WorldState world, ushort definitionId, Vector3 position, Quaternion rotation) =>
            AddProp(ref world, definitionId, position, rotation, null);

        /// <summary>As <see cref="AddProp(ref WorldState, ushort, Vector3, Quaternion)"/>; Health starts at the definition's MaxHealth when <paramref name="tables"/> resolves it.</summary>
        public static int AddProp(ref WorldState world, ushort definitionId, Vector3 position, Quaternion rotation, SimTables tables)
        {
            for (int slot = 0; slot < PropArray.Capacity; slot++)
            {
                ref PropState p = ref world.PropAtSlot(slot);
                if (p.Active != 0) continue;
                p = default;
                p.PropId = slot + 1;
                p.Active = 1;
                p.DefinitionId = definitionId;
                p.Position = p.PreviousPosition = position;
                p.Rotation = p.PreviousRotation = rotation;
                if (tables != null && tables.TryGetPropDef(definitionId, out PropDefRow def)) p.Health = def.MaxHealth;
                return p.PropId;
            }
            return 0;
        }

        public static void RemoveProp(ref WorldState world, int propId) => world.Prop(propId) = default;

        // ---------------- Pending queue ----------------

        public static ref PendingHit PendingAt(this ref WorldState world, int index)
        {
            if ((uint)index >= (uint)world.Pending.Count) throw new ArgumentOutOfRangeException(nameof(index));
            return ref UnsafeUtility.As<byte, PendingHit>(ref world.Pending.Bytes[index * PendingHit.Size]);
        }

        /// <summary>Append to the world queue. Order of application is decided by the Reactions phase, not push order.</summary>
        public static bool PushPending(ref WorldState world, in PendingHit hit)
        {
            ref PendingHitQueue q = ref world.Pending;
            if (q.Count >= PendingHitQueue.Capacity)
            {
                q.Overflow++;
                return false;
            }
            UnsafeUtility.As<byte, PendingHit>(ref q.Bytes[q.Count * PendingHit.Size]) = hit;
            q.Count++;
            return true;
        }

        /// <summary>Empty the queue, zeroing used entries so stale bytes never reach the hash.</summary>
        public static void ClearPending(ref WorldState world)
        {
            ref PendingHitQueue q = ref world.Pending;
            fixed (byte* p = q.Bytes)
                UnsafeUtility.MemClear(p, q.Count * PendingHit.Size);
            q.Count = 0;
            q.Overflow = 0;
        }

        // ---------------- Events ----------------

        public static ref SimEvent EventAt(this ref WorldState world, int index) => ref world.Events.At(index);

        /// <summary>Zero the event set (start of every tick).</summary>
        public static void ClearEvents(ref WorldState world) => SimEvents.Clear(ref world.Events);
    }
}
