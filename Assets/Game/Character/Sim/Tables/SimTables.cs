using System;
using System.Collections.Generic;

namespace Game.Character.Sim
{
    /// <summary>One registered data asset: its stable id and kind (the registry part of the content hash).</summary>
    public readonly struct DefinitionEntry
    {
        public readonly int Id;
        public readonly DefinitionKind Kind;

        public DefinitionEntry(int id, DefinitionKind kind)
        {
            Id = id;
            Kind = kind;
        }

        public override string ToString() => $"{Kind}#{Id}";
    }

    /// <summary>
    /// Immutable baked runtime data (Design/01 "Data IDs and baked data"): the registered definitions (id → kind) plus
    /// one <see cref="BakedTable{T}"/> per kind. Built once at load by the baker (Game.Character.Data) from the
    /// authoring ScriptableObjects; the sim reads only this, via <see cref="SimContext.Tables"/>. Never snapshotted,
    /// never mutated after construction. <see cref="ContentHash"/> is compared by client and server on connect.
    /// </summary>
    public sealed class SimTables
    {
        /// <summary>Bump when the hashing scheme or table semantics change, so old and new builds never match.</summary>
        public const ulong FormatVersion = 3; // 2: pools + ActionTuning (M2); 3: combat data + CombatTuning/ResourceTuning (M3)

        public static readonly SimTables Empty = new SimTables(Array.Empty<DefinitionEntry>(), Array.Empty<IBakedTable>());

        private readonly int[] _ids;
        private readonly DefinitionKind[] _kinds;
        private readonly IBakedTable[] _tablesByKind = new IBakedTable[DefinitionKinds.Count];
        private readonly IBakedPool[] _poolsByKind = new IBakedPool[PoolKinds.Count];
        private readonly SimTuning _tuning;

        /// <summary>
        /// Throws if a definition id is non-positive or duplicated, two tables share a kind, or a table row id is not a
        /// registered definition of the table's kind.
        /// </summary>
        public SimTables(IReadOnlyList<DefinitionEntry> definitions, IReadOnlyList<IBakedTable> tables)
            : this(definitions, tables, SimTuning.Default)
        {
        }

        /// <inheritdoc cref="SimTables(IReadOnlyList{DefinitionEntry}, IReadOnlyList{IBakedTable})"/>
        /// <param name="tuning">Global tuning (hashed into <see cref="ContentHash"/>). Also throws if it is invalid.</param>
        public SimTables(IReadOnlyList<DefinitionEntry> definitions, IReadOnlyList<IBakedTable> tables, SimTuning tuning)
            : this(definitions, tables, tuning, Array.Empty<IBakedPool>())
        {
        }

        /// <inheritdoc cref="SimTables(IReadOnlyList{DefinitionEntry}, IReadOnlyList{IBakedTable})"/>
        /// <param name="tuning">Global tuning (hashed into <see cref="ContentHash"/>). Also throws if it is invalid.</param>
        /// <param name="pools">Variable-length data referenced by table rows. Also throws if a row's slice or reference is
        /// invalid (see <see cref="ActionData.Validate"/>).</param>
        public SimTables(IReadOnlyList<DefinitionEntry> definitions, IReadOnlyList<IBakedTable> tables, SimTuning tuning,
            IReadOnlyList<IBakedPool> pools)
        {
            if (tuning.Input.DefaultHoldThresholdTicks == 0)
                throw new ArgumentException("InputTuning.DefaultHoldThresholdTicks must be >= 1.");
            string movementError = tuning.Movement.Validate();
            if (movementError != null) throw new ArgumentException(movementError);
            string actionError = tuning.Action.Validate();
            if (actionError != null) throw new ArgumentException(actionError);
            string combatError = tuning.Combat.Validate() ?? tuning.Resource.Validate();
            if (combatError != null) throw new ArgumentException(combatError);
            if (pools == null) throw new ArgumentNullException(nameof(pools));
            for (int p = 0; p < pools.Count; p++)
            {
                IBakedPool pool = pools[p] ?? throw new ArgumentException($"pools[{p}] is null.");
                if (_poolsByKind[(int)pool.Kind] != null) throw new ArgumentException($"Two pools of kind {pool.Kind}.");
                _poolsByKind[(int)pool.Kind] = pool;
            }
            _tuning = tuning;
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));
            if (tables == null) throw new ArgumentNullException(nameof(tables));

            _ids = new int[definitions.Count];
            _kinds = new DefinitionKind[definitions.Count];
            for (int i = 0; i < _ids.Length; i++)
            {
                _ids[i] = definitions[i].Id;
                _kinds[i] = definitions[i].Kind;
            }

            Array.Sort(_ids, _kinds);
            for (int i = 0; i < _ids.Length; i++)
            {
                if (_ids[i] <= 0) throw new ArgumentException($"Definition id {_ids[i]} must be > 0.");
                if (i > 0 && _ids[i] == _ids[i - 1]) throw new ArgumentException($"Duplicate definition id {_ids[i]}.");
                if (_kinds[i] == DefinitionKind.None) throw new ArgumentException($"Definition {_ids[i]} has kind None.");
            }

            for (int t = 0; t < tables.Count; t++)
            {
                IBakedTable table = tables[t] ?? throw new ArgumentException($"tables[{t}] is null.");
                if (_tablesByKind[(int)table.Kind] != null) throw new ArgumentException($"Two tables of kind {table.Kind}.");
                for (int r = 0; r < table.Count; r++)
                {
                    int id = table.IdAt(r);
                    if (!TryGetKind(id, out DefinitionKind kind))
                        throw new ArgumentException($"{table.Kind} table row {id} is not a registered definition.");
                    if (kind != table.Kind)
                        throw new ArgumentException($"{table.Kind} table row {id} is registered as {kind}.");
                }
                _tablesByKind[(int)table.Kind] = table;
            }

            string dataError = ActionData.Validate(this);
            if (dataError != null) throw new ArgumentException(dataError);
            dataError = CombatData.Validate(this);
            if (dataError != null) throw new ArgumentException(dataError);
            ContentHash = ComputeContentHash();
        }

        /// <summary>Hash of registry + baked tables; compared by client and server on connect.</summary>
        public ulong ContentHash { get; }

        /// <summary>Global tuning values (Design: tuning is data). Immutable; read by sim systems.</summary>
        public ref readonly SimTuning Tuning => ref _tuning;

        public int DefinitionCount => _ids.Length;
        public DefinitionEntry DefinitionAt(int index) => new DefinitionEntry(_ids[index], _kinds[index]);

        public bool IsRegistered(int id) => Array.BinarySearch(_ids, id) >= 0;

        public bool TryGetKind(int id, out DefinitionKind kind)
        {
            int i = Array.BinarySearch(_ids, id);
            kind = i >= 0 ? _kinds[i] : DefinitionKind.None;
            return i >= 0;
        }

        /// <summary>Untyped table of <paramref name="kind"/>, or null if no rows of that kind were baked.</summary>
        public IBakedTable GetTable(DefinitionKind kind) => _tablesByKind[(int)kind];

        /// <summary>Typed table of <paramref name="kind"/>, or null if absent. Throws if the row type differs.</summary>
        public BakedTable<T> Table<T>(DefinitionKind kind) where T : unmanaged
        {
            IBakedTable t = _tablesByKind[(int)kind];
            if (t == null) return null;
            return t as BakedTable<T> ??
                   throw new InvalidCastException($"{kind} table has rows of {t.RowType.Name}, not {typeof(T).Name}.");
        }

        private ulong ComputeContentHash()
        {
            ulong h = StateHash.Of(FormatVersion);
            h = StateHash.Of(_tuning, h);
            int n = _ids.Length;
            h = StateHash.Of(n, h);
            for (int i = 0; i < n; i++)
            {
                RegistryRow row;
                row.Id = _ids[i];
                row.Kind = (int)_kinds[i];
                h = StateHash.Of(row, h);
            }

            for (int k = 0; k < _tablesByKind.Length; k++)
                if (_tablesByKind[k] != null)
                    h = _tablesByKind[k].ComputeHash(h);
            for (int k = 0; k < _poolsByKind.Length; k++)
                if (_poolsByKind[k] != null)
                    h = _poolsByKind[k].ComputeHash(h);
            return h;
        }

        /// <summary>Untyped pool of <paramref name="kind"/>, or null if none was baked.</summary>
        public IBakedPool GetPool(PoolKind kind) => _poolsByKind[(int)kind];

        /// <summary>Typed pool of <paramref name="kind"/>, or null if absent. Throws if the element type differs.</summary>
        public BakedPool<T> Pool<T>(PoolKind kind) where T : unmanaged
        {
            IBakedPool p = _poolsByKind[(int)kind];
            if (p == null) return null;
            return p as BakedPool<T> ??
                   throw new InvalidCastException($"{kind} pool has elements of {p.ElementType.Name}, not {typeof(T).Name}.");
        }

        private struct RegistryRow
        {
            public int Id;
            public int Kind;
        }
    }
}
