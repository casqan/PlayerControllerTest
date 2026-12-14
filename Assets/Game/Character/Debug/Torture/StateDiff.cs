using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Game.Character.Sim;
using Unity.Collections.LowLevel.Unsafe;

namespace Game.Character.DebugTools
{
    /// <summary>
    /// Field-level diff of two <see cref="WorldState"/>s for divergence reports (Design/14: "reports the diverging tick,
    /// entity and sub-struct"). Byte offsets are mapped to field paths by reflecting over the struct layout
    /// (<see cref="UnsafeUtility.GetFieldOffset(FieldInfo)"/>), so new state fields show up automatically. Debug only;
    /// allocates.
    /// </summary>
    public static unsafe class StateDiff
    {
        private struct Leaf
        {
            public string Path;
            public int Offset;
            public int Size;
            public Type Type;
        }

        /// <summary>Fixed buffers larger than this are reported as one region instead of per element.</summary>
        private const int MaxExpandedBufferBytes = 256;

        private static Leaf[] _characterLeaves;
        private static Leaf[] _worldLeaves;
        private static int _charactersOffset = -1;

        /// <summary>Byte offset of <see cref="WorldState.Characters"/> inside the world block.</summary>
        public static int CharactersOffset
        {
            get
            {
                if (_charactersOffset < 0)
                    _charactersOffset = UnsafeUtility.GetFieldOffset(typeof(WorldState).GetField(nameof(WorldState.Characters)));
                return _charactersOffset;
            }
        }

        /// <summary>Byte offset of <see cref="CharacterState.Active"/> inside a character.</summary>
        public static readonly int ActiveOffset =
            UnsafeUtility.GetFieldOffset(typeof(CharacterState).GetField(nameof(CharacterState.Active)));

        /// <summary>Field paths ("Motor.Position.x", "InputEdges.HoldTicks[1]") of every leaf whose bytes differ.</summary>
        public static List<string> DiffCharacter(in CharacterState expected, in CharacterState actual)
        {
            var result = new List<string>();
            fixed (CharacterState* e = &expected)
            fixed (CharacterState* a = &actual)
                DiffLeaves(CharacterLeaves, (byte*)e, (byte*)a, "", result, int.MaxValue);
            return result;
        }

        /// <summary>
        /// Human-readable diff: world header fields, then per diverging character every differing field with
        /// expected → actual values, then other world regions (projectiles, props, queues, events) by field / offset.
        /// Returns an empty string if the worlds are byte-identical.
        /// </summary>
        public static string Describe(in WorldState expected, in WorldState actual, int maxLines = 60)
        {
            var lines = new List<string>();
            fixed (WorldState* we = &expected)
            fixed (WorldState* wa = &actual)
            {
                byte* e = (byte*)we;
                byte* a = (byte*)wa;
                int charOff = CharactersOffset;
                int charBlock = CharacterArray.Capacity * CharacterArray.Stride;

                // Characters, per entity.
                for (int slot = 0; slot < CharacterArray.Capacity; slot++)
                {
                    byte* ce = e + charOff + slot * CharacterArray.Stride;
                    byte* ca = a + charOff + slot * CharacterArray.Stride;
                    if (UnsafeUtility.MemCmp(ce, ca, CharacterArray.Stride) == 0) continue;
                    ulong he = StateHash.XxHash64(ce, CharacterArray.Stride);
                    ulong ha = StateHash.XxHash64(ca, CharacterArray.Stride);
                    lines.Add($"Entity {slot + 1}: character hash {he:X16} -> {ha:X16}");
                    DiffLeaves(CharacterLeaves, ce, ca, "  ", lines, maxLines);
                    int size = UnsafeUtility.SizeOf<CharacterState>();
                    if (UnsafeUtility.MemCmp(ce + size, ca + size, CharacterArray.Stride - size) != 0)
                        lines.Add("  (slot slack bytes differ: memory was not cleared)");
                }

                // Everything else in the world (header, projectiles, props, pending queue, events).
                var other = new List<string>();
                foreach (Leaf leaf in WorldLeaves)
                {
                    if (leaf.Offset >= charOff && leaf.Offset < charOff + charBlock) continue;
                    if (UnsafeUtility.MemCmp(e + leaf.Offset, a + leaf.Offset, leaf.Size) == 0) continue;
                    other.Add("World." + leaf.Path + ": " + Format(leaf, e + leaf.Offset, a + leaf.Offset));
                }
                lines.InsertRange(0, other);
            }

            if (lines.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Count && i < maxLines; i++) sb.AppendLine(lines[i]);
            if (lines.Count > maxLines) sb.AppendLine($"... {lines.Count - maxLines} more");
            return sb.ToString();
        }

        // ---------------- Layout map ----------------

        private static Leaf[] CharacterLeaves => _characterLeaves ??= BuildLeaves(typeof(CharacterState));
        private static Leaf[] WorldLeaves => _worldLeaves ??= BuildLeaves(typeof(WorldState));

        private static Leaf[] BuildLeaves(Type root)
        {
            var list = new List<Leaf>();
            Collect(root, 0, "", list);
            return list.ToArray();
        }

        private static void Collect(Type t, int baseOffset, string prefix, List<Leaf> list)
        {
            foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                int offset = baseOffset + UnsafeUtility.GetFieldOffset(f);
                string path = prefix.Length == 0 ? f.Name : prefix + "." + f.Name;
                var fixedBuf = f.GetCustomAttribute<FixedBufferAttribute>();
                if (fixedBuf != null)
                {
                    int elem = UnsafeUtility.SizeOf(fixedBuf.ElementType);
                    int total = elem * fixedBuf.Length;
                    if (total > MaxExpandedBufferBytes)
                    {
                        list.Add(new Leaf { Path = path, Offset = offset, Size = total, Type = null });
                        continue;
                    }
                    for (int i = 0; i < fixedBuf.Length; i++)
                        list.Add(new Leaf
                            { Path = $"{path}[{i}]", Offset = offset + i * elem, Size = elem, Type = fixedBuf.ElementType });
                    continue;
                }

                Type ft = f.FieldType;
                if (ft.IsPrimitive || ft.IsEnum)
                    list.Add(new Leaf { Path = path, Offset = offset, Size = UnsafeUtility.SizeOf(ft), Type = ft });
                else if (ft.IsValueType)
                    Collect(ft, offset, path, list);
            }
        }

        private static void DiffLeaves(Leaf[] leaves, byte* e, byte* a, string indent, List<string> output, int maxLines)
        {
            foreach (Leaf leaf in leaves)
            {
                if (output.Count >= maxLines) return;
                if (UnsafeUtility.MemCmp(e + leaf.Offset, a + leaf.Offset, leaf.Size) == 0) continue;
                output.Add(indent + leaf.Path + ": " + Format(leaf, e + leaf.Offset, a + leaf.Offset));
            }
        }

        private static string Format(Leaf leaf, byte* e, byte* a)
        {
            if (leaf.Type == null)
            {
                int first = 0;
                while (first < leaf.Size && e[first] == a[first]) first++;
                return $"{leaf.Size}-byte region differs, first at +{first} (0x{e[first]:X2} -> 0x{a[first]:X2})";
            }
            return Value(leaf.Type, e) + " -> " + Value(leaf.Type, a);
        }

        private static string Value(Type t, byte* p)
        {
            Type u = t.IsEnum ? Enum.GetUnderlyingType(t) : t;
            string raw;
            if (u == typeof(float))
            {
                float f = *(float*)p;
                return f.ToString("R", CultureInfo.InvariantCulture) + $" (0x{*(uint*)p:X8})";
            }
            if (u == typeof(double)) raw = (*(double*)p).ToString("R", CultureInfo.InvariantCulture);
            else if (u == typeof(int)) raw = (*(int*)p).ToString(CultureInfo.InvariantCulture);
            else if (u == typeof(uint)) raw = (*(uint*)p).ToString(CultureInfo.InvariantCulture);
            else if (u == typeof(short)) raw = (*(short*)p).ToString(CultureInfo.InvariantCulture);
            else if (u == typeof(ushort)) raw = (*(ushort*)p).ToString(CultureInfo.InvariantCulture);
            else if (u == typeof(byte)) raw = (*p).ToString(CultureInfo.InvariantCulture);
            else if (u == typeof(sbyte)) raw = (*(sbyte*)p).ToString(CultureInfo.InvariantCulture);
            else if (u == typeof(long)) raw = (*(long*)p).ToString(CultureInfo.InvariantCulture);
            else if (u == typeof(ulong)) raw = (*(ulong*)p).ToString(CultureInfo.InvariantCulture);
            else raw = "?";
            return t.IsEnum ? $"{raw} ({Enum.ToObject(t, ParseUnderlying(u, p))})" : raw;
        }

        private static object ParseUnderlying(Type u, byte* p)
        {
            if (u == typeof(byte)) return *p;
            if (u == typeof(sbyte)) return *(sbyte*)p;
            if (u == typeof(short)) return *(short*)p;
            if (u == typeof(ushort)) return *(ushort*)p;
            if (u == typeof(int)) return *(int*)p;
            if (u == typeof(uint)) return *(uint*)p;
            if (u == typeof(long)) return *(long*)p;
            return *(ulong*)p;
        }
    }
}
