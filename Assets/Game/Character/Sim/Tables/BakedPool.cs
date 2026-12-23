using System;
using System.Collections.Generic;

namespace Game.Character.Sim
{
    /// <summary>
    /// Variable-length baked data shared by many rows (window lists, motion samples, transitions). A row refers to a
    /// slice (start, count) of a pool. Values are hashed: append only, never renumber.
    /// </summary>
    public enum PoolKind : byte
    {
        None = 0,
        ActionWindows = 1,
        ActionMotion = 2,
        Transitions = 3,
        MovesetActions = 4,
        /// <summary>Keyed hit shapes of hitbox specs (M3).</summary>
        HitShapes = 5,
        /// <summary>Per-tier reaction rows of reaction sets (M3).</summary>
        ReactionRows = 6,
    }

    public static class PoolKinds
    {
        public const int Count = 256;
    }

    /// <summary>Untyped view of a <see cref="BakedPool{T}"/>.</summary>
    public interface IBakedPool
    {
        PoolKind Kind { get; }
        Type ElementType { get; }
        int Count { get; }
        ulong ComputeHash(ulong seed);
    }

    /// <summary>
    /// Immutable array of blittable, padding-free elements (Design/01 baked data). Built once by the baker; elements are
    /// appended in definition-id order, so the layout and hash do not depend on asset load order.
    /// </summary>
    public sealed unsafe class BakedPool<T> : IBakedPool where T : unmanaged
    {
        private readonly T[] _items;

        public BakedPool(PoolKind kind, IReadOnlyList<T> items)
        {
            if (kind == PoolKind.None) throw new ArgumentException("Pool kind must not be None.", nameof(kind));
            if (items == null) throw new ArgumentNullException(nameof(items));
            string layout = SimLayout.CheckType(typeof(T));
            if (layout != null) throw new ArgumentException($"Pool element {typeof(T).Name} is not hashable:\n{layout}");
            Kind = kind;
            _items = new T[items.Count];
            for (int i = 0; i < _items.Length; i++) _items[i] = items[i];
        }

        public PoolKind Kind { get; }
        public Type ElementType => typeof(T);
        public int Count => _items.Length;

        public ref readonly T this[int index] => ref _items[index];

        /// <summary>Read-only slice; throws if out of range (a corrupt row is a bake bug).</summary>
        public ReadOnlySpan<T> Slice(int start, int count) => new ReadOnlySpan<T>(_items, start, count);

        public bool IsValidSlice(int start, int count) => start >= 0 && count >= 0 && start <= _items.Length - count;

        public ulong ComputeHash(ulong seed)
        {
            PoolHeader header;
            header.Kind = (int)Kind;
            header.ElementSize = sizeof(T);
            header.Count = _items.Length;
            ulong h = StateHash.Of(header, seed);
            if (_items.Length == 0) return h;
            fixed (T* p = _items) h = StateHash.XxHash64((byte*)p, (long)_items.Length * sizeof(T), h);
            return h;
        }

        private struct PoolHeader
        {
            public int Kind;
            public int ElementSize;
            public int Count;
        }
    }
}
