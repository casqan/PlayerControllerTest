using System;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Game.Character.Sim
{
    public enum EmitResult : byte
    {
        Emitted = 0,
        /// <summary>An event with the same EventId already exists this tick; the new one was dropped.</summary>
        Duplicate = 1,
        /// <summary>The per-tick buffer was full; the event was dropped.</summary>
        Overflow = 2,
    }

    /// <summary>
    /// Rollback-safe side-effect pipeline, sim side (Design/01 "Event pipeline", Decision #47). Stateless.
    /// <para><b>EventId</b> = hash(entityId, tick, type, sourceActionId, windowIndex, subKey) — content-derived, never an
    /// ordinal counter, so a replay that produces the same event produces the same id, and a different event can never
    /// inherit a stale id. <c>subKey</c> disambiguates events that share the other five fields (projectile / explosion
    /// events pass the projectile id, per Design/01; per-target events pass the target id); it is 0 otherwise.</para>
    /// <para><b>Emission</b>: phases emit into <see cref="WorldState.Events"/> in entity-id order, so the buffer order
    /// is deterministic. A duplicate EventId within a tick is dropped (<see cref="SimEventBuffer.Duplicates"/>), and
    /// emits beyond <see cref="SimEventBuffer.Capacity"/> are dropped (<see cref="SimEventBuffer.Overflow"/>). Both
    /// outcomes depend only on emission order, so they are identical on every replay. Never spawn VFX/SFX from the sim.</para>
    /// </summary>
    public static unsafe class SimEvents
    {
        /// <summary>Seed for the EventId hash; bump if the key layout changes.</summary>
        private const ulong EventIdSeed = 0x5E1D_EE17_0000_0001UL;

        /// <summary>Content-derived event identity. Never returns 0 (0 = "no event").</summary>
        public static uint ComputeEventId(int entityId, int tick, SimEventType type, int sourceActionId, int windowIndex,
            int subKey = 0)
        {
            EventKey key;
            key.EntityId = entityId;
            key.Tick = tick;
            key.Type = (int)type;
            key.SourceActionId = sourceActionId;
            key.WindowIndex = windowIndex;
            key.SubKey = subKey;
            ulong h = StateHash.XxHash64((byte*)&key, sizeof(EventKey), EventIdSeed);
            uint id = (uint)(h ^ (h >> 32));
            return id == 0 ? 1u : id;
        }

        /// <summary>
        /// Window-index key for combat events (HitLanded, ReactionStarted): <c>sourceEntityId * 256 + windowIndex</c>, so
        /// two attackers using the same action on one victim in the same tick get different EventIds (fits ushort for ids &lt;= 255).
        /// Pass the hit's <c>SourceSequence</c> as <c>subKey</c>.
        /// </summary>
        public static int CombatWindowKey(int sourceEntityId, int windowIndex) => sourceEntityId * 256 + (windowIndex & 0xFF);

        /// <summary>Pack the <see cref="SimEventType.HitLanded"/> Param1: tier (low 8 bits) and attacker id.</summary>
        public static int PackHitLanded(ReactionTier tier, int attackerId) => (int)tier | (attackerId << 8);

        public static ReactionTier HitLandedTier(in SimEvent e) => (ReactionTier)(e.Param1 & 0xFF);
        public static int HitLandedAttacker(in SimEvent e) => e.Param1 >> 8;

        /// <summary>Build an event with its content-derived <see cref="SimEvent.EventId"/>.</summary>
        public static SimEvent Create(int tick, SimEventType type, int entityId, Vector3 position, int sourceActionId = 0,
            int windowIndex = 0, int subKey = 0, int param0 = 0, int param1 = 0)
        {
            if ((uint)windowIndex > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(windowIndex));
            return new SimEvent
            {
                Tick = tick,
                EventId = ComputeEventId(entityId, tick, type, sourceActionId, windowIndex, subKey),
                Type = type,
                WindowIndex = (ushort)windowIndex,
                EntityId = entityId,
                SourceActionId = sourceActionId,
                Position = position,
                Param0 = param0,
                Param1 = param1,
            };
        }

        /// <summary>
        /// Emit during <see cref="WorldSimulation.SimulateWorld"/>: the event's tick is the tick being simulated
        /// (<see cref="WorldState.Tick"/>). Float payloads: pass <c>BitConverter.SingleToInt32Bits(x)</c> or set
        /// <see cref="SimEvent.ParamF0"/> on a <see cref="Create"/>d event and use the buffer overload.
        /// </summary>
        public static EmitResult Emit(ref WorldState world, SimEventType type, int entityId, Vector3 position,
            int sourceActionId = 0, int windowIndex = 0, int subKey = 0, int param0 = 0, int param1 = 0)
        {
            SimEvent e = Create(world.Tick, type, entityId, position, sourceActionId, windowIndex, subKey, param0, param1);
            return Emit(ref world.Events, in e);
        }

        /// <summary>
        /// Append a fully built event (see <see cref="Create"/>) to this tick's set. For systems that receive only the
        /// buffer (<c>ref world.Events</c>) rather than the whole world.
        /// </summary>
        public static EmitResult Emit(ref SimEventBuffer buffer, in SimEvent e)
        {
            if (Contains(in buffer, e.EventId))
            {
                buffer.Duplicates++;
                return EmitResult.Duplicate;
            }

            if (buffer.Count >= SimEventBuffer.Capacity)
            {
                buffer.Overflow++;
                return EmitResult.Overflow;
            }

            UnsafeUtility.As<byte, SimEvent>(ref buffer.Bytes[buffer.Count * SimEvent.Size]) = e;
            buffer.Count++;
            return EmitResult.Emitted;
        }

        public static bool Contains(in SimEventBuffer buffer, uint eventId)
        {
            fixed (byte* p = buffer.Bytes)
            {
                var events = (SimEvent*)p;
                for (int i = 0; i < buffer.Count; i++)
                    if (events[i].EventId == eventId)
                        return true;
            }

            return false;
        }

        public static ref SimEvent At(this ref SimEventBuffer buffer, int index)
        {
            if ((uint)index >= (uint)buffer.Count) throw new ArgumentOutOfRangeException(nameof(index));
            return ref UnsafeUtility.As<byte, SimEvent>(ref buffer.Bytes[index * SimEvent.Size]);
        }

        /// <summary>Copy of event <paramref name="index"/> from a readonly buffer (presentation, snapshots).</summary>
        public static SimEvent Get(this in SimEventBuffer buffer, int index)
        {
            if ((uint)index >= (uint)buffer.Count) throw new ArgumentOutOfRangeException(nameof(index));
            fixed (byte* p = buffer.Bytes)
                return ((SimEvent*)p)[index];
        }

        /// <summary>Zero the used entries and counters (keeps raw-byte hashing canonical).</summary>
        public static void Clear(ref SimEventBuffer buffer)
        {
            fixed (byte* p = buffer.Bytes)
                UnsafeUtility.MemClear(p, buffer.Count * SimEvent.Size);
            buffer.Count = 0;
            buffer.Overflow = 0;
            buffer.Duplicates = 0;
            buffer.Reserved = 0;
        }

        private struct EventKey
        {
            public int EntityId;
            public int Tick;
            public int Type;
            public int SourceActionId;
            public int WindowIndex;
            public int SubKey;
        }
    }
}
