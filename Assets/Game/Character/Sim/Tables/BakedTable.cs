using System;
using System.Collections.Generic;

namespace Game.Character.Sim
{
    /// <summary>Untyped view of a <see cref="BakedTable{T}"/> (for hashing, tooling, debug).</summary>
    public interface IBakedTable
    {
        DefinitionKind Kind { get; }
        Type RowType { get; }
        int RowSize { get; }
        int Count { get; }
        int IdAt(int index);

        /// <summary>Deterministic hash of kind, row layout, ids and raw row bytes (in ascending id order).</summary>
        ulong ComputeHash(ulong seed);
    }

    /// <summary>
    /// Immutable baked runtime table for one <see cref="DefinitionKind"/> (Design/01): rows of a blittable, padding-free
    /// struct keyed by stable id, stored sorted by id. Built once at load from the authoring ScriptableObjects; the sim
    /// reads only these. Never mutated after construction (the arrays are private copies).
    /// </summary>
    public sealed unsafe class BakedTable<T> : IBakedTable where T : unmanaged
    {
        private readonly int[] _ids;
        private readonly T[] _rows;

        /// <summary>
        /// Copies and sorts the input by id. Throws on length mismatch, non-positive ids, duplicate ids or a row type
        /// with implicit padding / bool fields (raw-byte hashing needs canonical bytes).
        /// </summary>
        public BakedTable(DefinitionKind kind, IReadOnlyList<int> ids, IReadOnlyList<T> rows)
        {
            if (ids == null) throw new ArgumentNullException(nameof(ids));
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            if (ids.Count != rows.Count)
                throw new ArgumentException($"ids ({ids.Count}) and rows ({rows.Count}) differ in length.");
            if (kind == DefinitionKind.None) throw new ArgumentException("Table kind must not be None.", nameof(kind));

            string layout = SimLayout.CheckType(typeof(T));
            if (layout != null) throw new ArgumentException($"Row type {typeof(T).Name} is not hashable:\n{layout}");

            Kind = kind;
            _ids = new int[ids.Count];
            _rows = new T[rows.Count];
            for (int i = 0; i < _ids.Length; i++)
            {
                _ids[i] = ids[i];
                _rows[i] = rows[i];
            }

            Array.Sort(_ids, _rows);
            for (int i = 0; i < _ids.Length; i++)
            {
                if (_ids[i] <= 0)
                    throw new ArgumentException($"{kind} table: id {_ids[i]} is not a valid stable id (must be > 0).");
                if (i > 0 && _ids[i] == _ids[i - 1])
                    throw new ArgumentException($"{kind} table: duplicate id {_ids[i]}.");
            }
        }

        public DefinitionKind Kind { get; }
        public Type RowType => typeof(T);
        public int RowSize => sizeof(T);
        public int Count => _ids.Length;

        public int IdAt(int index) => _ids[index];
        public ref readonly T RowAt(int index) => ref _rows[index];

        public bool TryGetIndex(int id, out int index)
        {
            index = Array.BinarySearch(_ids, id);
            return index >= 0;
        }

        public bool Contains(int id) => Array.BinarySearch(_ids, id) >= 0;

        /// <summary>Row for <paramref name="id"/>; throws if absent (missing data is a content bug, not a runtime case).</summary>
        public ref readonly T Get(int id)
        {
            int index = Array.BinarySearch(_ids, id);
            if (index < 0) throw new KeyNotFoundException($"{Kind} table has no row with id {id}.");
            return ref _rows[index];
        }

        public bool TryGet(int id, out T row)
        {
            int index = Array.BinarySearch(_ids, id);
            if (index < 0)
            {
                row = default;
                return false;
            }

            row = _rows[index];
            return true;
        }

        public ulong ComputeHash(ulong seed)
        {
            TableHeader header;
            header.Kind = (int)Kind;
            header.RowSize = sizeof(T);
            header.Count = _ids.Length;
            ulong h = StateHash.Of(header, seed);
            if (_ids.Length == 0) return h;
            fixed (int* pi = _ids) h = StateHash.XxHash64((byte*)pi, (long)_ids.Length * sizeof(int), h);
            fixed (T* pr = _rows) h = StateHash.XxHash64((byte*)pr, (long)_rows.Length * sizeof(T), h);
            return h;
        }

        private struct TableHeader
        {
            public int Kind;
            public int RowSize;
            public int Count;
        }
    }
}