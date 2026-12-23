using System;
using System.Collections.Generic;
using System.Text;
using Game.Character.Sim;

namespace Game.Character.Data
{
    /// <summary>
    /// Collects registered definitions and their rows, then builds an immutable <see cref="SimTables"/>.
    /// Order of <see cref="AddDefinition"/> / <see cref="AddRow{T}"/> calls does not matter: tables sort by id.
    /// </summary>
    public sealed class SimTablesBuilder
    {
        private readonly List<DefinitionEntry> _definitions = new List<DefinitionEntry>();
        private readonly IRowList[] _rowsByKind = new IRowList[DefinitionKinds.Count];
        private readonly IPoolList[] _poolsByKind = new IPoolList[PoolKinds.Count];

        /// <summary>Global tuning baked into the tables (default <see cref="SimTuning.Default"/>).</summary>
        public SimTuning Tuning = SimTuning.Default;

        public void AddDefinition(int id, DefinitionKind kind) => _definitions.Add(new DefinitionEntry(id, kind));

        /// <summary>Add one row of <typeparamref name="T"/> to the table of <paramref name="kind"/>.</summary>
        public void AddRow<T>(DefinitionKind kind, int id, in T row) where T : unmanaged
        {
            IRowList list = _rowsByKind[(int)kind];
            if (list == null) _rowsByKind[(int)kind] = list = new RowList<T>();
            if (!(list is RowList<T> typed))
                throw new InvalidOperationException(
                    $"{kind} rows are {list.RowType.Name}; cannot add a {typeof(T).Name} row (id {id}).");
            typed.Ids.Add(id);
            typed.Rows.Add(row);
        }

        /// <summary>Append items to the pool of <paramref name="kind"/>; returns the start index of the appended slice.</summary>
        public int AppendPool<T>(PoolKind kind, IReadOnlyList<T> items) where T : unmanaged
        {
            IPoolList list = _poolsByKind[(int)kind];
            if (list == null) _poolsByKind[(int)kind] = list = new PoolList<T>();
            if (!(list is PoolList<T> typed))
                throw new InvalidOperationException(
                    $"{kind} pool holds {list.ElementType.Name}; cannot append {typeof(T).Name}.");
            int start = typed.Items.Count;
            for (int i = 0; i < items.Count; i++) typed.Items.Add(items[i]);
            return start;
        }

        /// <summary>Build the tables. Throws (see <see cref="SimTables"/> / <see cref="BakedTable{T}"/>) on bad data.</summary>
        public SimTables Build()
        {
            var tables = new List<IBakedTable>();
            for (int k = 0; k < _rowsByKind.Length; k++)
                if (_rowsByKind[k] != null)
                    tables.Add(_rowsByKind[k].Build((DefinitionKind)k));
            var pools = new List<IBakedPool>();
            for (int k = 0; k < _poolsByKind.Length; k++)
                if (_poolsByKind[k] != null)
                    pools.Add(_poolsByKind[k].Build((PoolKind)k));
            return new SimTables(_definitions, tables, Tuning, pools);
        }

        private interface IPoolList
        {
            Type ElementType { get; }
            IBakedPool Build(PoolKind kind);
        }

        private sealed class PoolList<T> : IPoolList where T : unmanaged
        {
            public readonly List<T> Items = new List<T>();
            public Type ElementType => typeof(T);
            public IBakedPool Build(PoolKind kind) => new BakedPool<T>(kind, Items);
        }

        private interface IRowList
        {
            Type RowType { get; }
            IBakedTable Build(DefinitionKind kind);
        }

        private sealed class RowList<T> : IRowList where T : unmanaged
        {
            public readonly List<int> Ids = new List<int>();
            public readonly List<T> Rows = new List<T>();
            public Type RowType => typeof(T);
            public IBakedTable Build(DefinitionKind kind) => new BakedTable<T>(kind, Ids, Rows);
        }
    }

    /// <summary>Thrown when definitions cannot be baked (missing / duplicate ids, null assets).</summary>
    public sealed class BakeException : Exception
    {
        public BakeException(string message) : base(message) { }
    }

    /// <summary>
    /// Bakes authoring ScriptableObjects into immutable <see cref="SimTables"/> (Design/01: "at load, ScriptableObjects
    /// are baked into immutable blittable tables"). Run once at load (runner bootstrap) or from the editor tool; the
    /// result's <see cref="SimTables.ContentHash"/> is what client and server compare on connect.
    /// Deterministic: the result depends only on the definitions' ids, kinds and baked rows, not on input order.
    /// </summary>
    public static class SimTablesBaker
    {
        /// <param name="tuning">Tuning asset; null bakes <see cref="SimTuning.Default"/>.</param>
        public static SimTables Bake(DefinitionRegistry registry, SimTuningAsset tuning = null)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var defs = new List<IdentifiedDefinition>();
            var missing = new StringBuilder();
            foreach (RegistryEntry e in registry.Data.Entries)
            {
                if (e.Asset == null)
                    missing.AppendLine($"Registry entry id {e.Id} ({e.Kind}, guid {e.Guid}) has no asset reference.");
                else if (e.Asset.StableId != e.Id)
                    missing.AppendLine($"'{e.Asset.name}' has id {e.Asset.StableId} but the registry says {e.Id}.");
                else defs.Add(e.Asset);
            }

            if (missing.Length > 0)
                throw new BakeException("Registry is inconsistent (run Tools/Character/ID Registry/Validate):\n" + missing);
            return Bake(defs, tuning);
        }

        /// <param name="tuning">Tuning asset; null bakes <see cref="SimTuning.Default"/>.</param>
        public static SimTables Bake(IEnumerable<IdentifiedDefinition> definitions, SimTuningAsset tuning = null)
        {
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));
            var list = new List<IdentifiedDefinition>();
            var errors = new StringBuilder();
            foreach (IdentifiedDefinition d in definitions)
            {
                if (d == null) errors.AppendLine("Null definition.");
                else if (d.StableId <= 0) errors.AppendLine($"'{d.name}' ({d.Kind}) has no stable id.");
                else if (d.Kind == DefinitionKind.None) errors.AppendLine($"'{d.name}' has kind None.");
                else list.Add(d);
            }

            list.Sort((a, b) => a.StableId.CompareTo(b.StableId));
            for (int i = 1; i < list.Count; i++)
                if (list[i].StableId == list[i - 1].StableId)
                    errors.AppendLine($"Duplicate stable id {list[i].StableId}: '{list[i - 1].name}' and '{list[i].name}'.");
            if (errors.Length > 0) throw new BakeException(errors.ToString());

            var builder = new SimTablesBuilder();
            if (tuning != null) builder.Tuning = tuning.ToSimTuning();
            foreach (IdentifiedDefinition d in list)
            {
                builder.AddDefinition(d.StableId, d.Kind);
                d.Bake(builder);
            }

            return builder.Build();
        }

        /// <summary>Hex form used in logs / UI / connect handshake.</summary>
        public static string FormatHash(ulong hash) => hash.ToString("X16");
    }
}
