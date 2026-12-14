using System;
using System.Collections.Generic;
using System.IO;
using Game.Character.Sim;
using Unity.Collections.LowLevel.Unsafe;

namespace Game.Character.DebugTools
{
    /// <summary>
    /// A recorded session for the determinism test (Design/14, Implementation-Order M1 "the determinism test replays a
    /// recorded input log to an identical hash"): the initial <see cref="WorldState"/> (raw bytes: spawns, RNG seed,
    /// tick), the content hash of the <see cref="SimTables"/> it ran with, every tick's <see cref="TickInputs"/> (sparse:
    /// only non-empty slots + commands) and state-hash checkpoints every <see cref="CheckpointInterval"/> ticks plus the
    /// final hash.
    /// <para>File format (little-endian, binary, version 1): magic "GCIL", version, tables hash, start tick, checkpoint
    /// interval, world size + raw world bytes, tick count, per tick { slot count, (slot byte, TickInput 20 B)*, command
    /// count, SimCommand 20 B* }, checkpoint count, (tick, hash)*, end tick, final hash. A file is only valid for the
    /// build that wrote it (raw struct layout) – the world size and layout are checked on load.</para>
    /// </summary>
    public sealed unsafe class InputLog
    {
        public const uint Magic = 0x4C494347; // "GCIL"
        public const int Version = 1;

        public struct Frame
        {
            public byte[] Slots;
            public TickInput[] Inputs;
            public SimCommand[] Commands;
        }

        public struct Checkpoint
        {
            /// <summary>World tick after the step (state at the start of this tick).</summary>
            public int Tick;
            public ulong Hash;
        }

        public ulong TablesContentHash;
        /// <summary>world.Tick of <see cref="InitialWorld"/> (first recorded tick).</summary>
        public int StartTick;
        public int CheckpointInterval;
        public byte[] InitialWorld;
        public readonly List<Frame> Frames = new List<Frame>();
        public readonly List<Checkpoint> Checkpoints = new List<Checkpoint>();
        /// <summary>world.Tick after the last recorded tick.</summary>
        public int EndTick;
        public ulong FinalHash;

        public int TickCount => Frames.Count;

        // ---------------- World / frame conversion ----------------

        public static byte[] CaptureWorld(in WorldState world)
        {
            var bytes = new byte[sizeof(WorldState)];
            fixed (WorldState* src = &world)
            fixed (byte* dst = bytes)
                UnsafeUtility.MemCpy(dst, src, bytes.Length);
            return bytes;
        }

        /// <summary>Copy <see cref="InitialWorld"/> into <paramref name="world"/>.</summary>
        public void RestoreInitialWorld(ref WorldState world)
        {
            if (InitialWorld == null || InitialWorld.Length != sizeof(WorldState))
                throw new InvalidDataException(
                    $"Input log world is {InitialWorld?.Length ?? 0} bytes, this build's WorldState is {sizeof(WorldState)}.");
            fixed (WorldState* dst = &world)
            fixed (byte* src = InitialWorld)
                UnsafeUtility.MemCpy(dst, src, InitialWorld.Length);
        }

        public static Frame Compact(in TickInputs inputs)
        {
            int count = 0;
            for (int slot = 0; slot < TickInputs.Capacity; slot++)
                if (!IsEmpty(inputs.Get(slot)))
                    count++;
            var frame = new Frame
            {
                Slots = new byte[count],
                Inputs = new TickInput[count],
                Commands = new SimCommand[inputs.Commands.Count],
            };
            int n = 0;
            for (int slot = 0; slot < TickInputs.Capacity; slot++)
            {
                TickInput ti = inputs.Get(slot);
                if (IsEmpty(ti)) continue;
                frame.Slots[n] = (byte)slot;
                frame.Inputs[n] = ti;
                n++;
            }
            for (int i = 0; i < frame.Commands.Length; i++) frame.Commands[i] = inputs.GetCommand(i);
            return frame;
        }

        /// <summary>Rebuild the full <see cref="TickInputs"/> of frame <paramref name="index"/>.</summary>
        public void Expand(int index, ref TickInputs into)
        {
            into.Clear();
            Frame f = Frames[index];
            for (int i = 0; i < f.Slots.Length; i++) into.AtSlot(f.Slots[i]) = f.Inputs[i];
            for (int i = 0; i < f.Commands.Length; i++)
                if (!into.TryAddCommand(in f.Commands[i]))
                    throw new InvalidDataException("Too many commands in input log frame.");
        }

        private static bool IsEmpty(in TickInput t) => t.Equals(default(TickInput));

        // ---------------- Serialization ----------------

        public void Save(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var w = new BinaryWriter(stream);
            w.Write(Magic);
            w.Write(Version);
            w.Write(TablesContentHash);
            w.Write(StartTick);
            w.Write(CheckpointInterval);
            w.Write(InitialWorld.Length);
            w.Write(InitialWorld);
            w.Write(Frames.Count);
            foreach (Frame f in Frames)
            {
                w.Write((byte)f.Slots.Length);
                for (int i = 0; i < f.Slots.Length; i++)
                {
                    w.Write(f.Slots[i]);
                    WriteRaw(w, f.Inputs[i]);
                }
                w.Write((byte)f.Commands.Length);
                foreach (SimCommand c in f.Commands) WriteRaw(w, c);
            }
            w.Write(Checkpoints.Count);
            foreach (Checkpoint c in Checkpoints)
            {
                w.Write(c.Tick);
                w.Write(c.Hash);
            }
            w.Write(EndTick);
            w.Write(FinalHash);
        }

        public static InputLog Load(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read);
            using var r = new BinaryReader(stream);
            if (r.ReadUInt32() != Magic) throw new InvalidDataException("Not an input log (bad magic).");
            int version = r.ReadInt32();
            if (version != Version) throw new InvalidDataException($"Unsupported input log version {version}.");
            var log = new InputLog
            {
                TablesContentHash = r.ReadUInt64(),
                StartTick = r.ReadInt32(),
                CheckpointInterval = r.ReadInt32(),
            };
            int worldSize = r.ReadInt32();
            if (worldSize != sizeof(WorldState))
                throw new InvalidDataException(
                    $"Input log was written with a {worldSize}-byte WorldState; this build's is {sizeof(WorldState)}.");
            log.InitialWorld = r.ReadBytes(worldSize);
            int frames = r.ReadInt32();
            for (int i = 0; i < frames; i++)
            {
                int slots = r.ReadByte();
                var f = new Frame { Slots = new byte[slots], Inputs = new TickInput[slots] };
                for (int s = 0; s < slots; s++)
                {
                    f.Slots[s] = r.ReadByte();
                    f.Inputs[s] = ReadRaw<TickInput>(r);
                }
                int commands = r.ReadByte();
                f.Commands = new SimCommand[commands];
                for (int c = 0; c < commands; c++) f.Commands[c] = ReadRaw<SimCommand>(r);
                log.Frames.Add(f);
            }
            int checkpoints = r.ReadInt32();
            for (int i = 0; i < checkpoints; i++)
                log.Checkpoints.Add(new Checkpoint { Tick = r.ReadInt32(), Hash = r.ReadUInt64() });
            log.EndTick = r.ReadInt32();
            log.FinalHash = r.ReadUInt64();
            return log;
        }

        private static void WriteRaw<T>(BinaryWriter w, T value) where T : unmanaged
        {
            byte* p = (byte*)&value;
            for (int i = 0; i < sizeof(T); i++) w.Write(p[i]);
        }

        private static T ReadRaw<T>(BinaryReader r) where T : unmanaged
        {
            T value = default;
            byte* p = (byte*)&value;
            for (int i = 0; i < sizeof(T); i++) p[i] = r.ReadByte();
            return value;
        }
    }
}
