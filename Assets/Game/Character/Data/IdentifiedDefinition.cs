using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>
    /// Base of every ID-ed authoring asset (actions, movesets, skills, items, hitbox specs, projectiles ...; Design/01
    /// "Data IDs and baked data"). Carries an authored <b>stable integer id</b> assigned by the ID registry tool
    /// (Tools/Character/ID Registry) — never derived from asset or build order, never reused after retirement.
    /// The sim never reads this ScriptableObject: at load <see cref="SimTablesBaker"/> bakes it into immutable
    /// <see cref="BakedTable{T}"/> rows inside <see cref="SimTables"/>.
    /// <para>Derive content types from <see cref="IdentifiedDefinition{TRow}"/>. Reference other definitions by asset
    /// field in authoring, and write their <see cref="StableId"/> into the baked row.</para>
    /// </summary>
    public abstract class IdentifiedDefinition : ScriptableObject
    {
        [SerializeField]
        [Tooltip("Authored stable id from the ID registry. Assigned by the registry tool; do not edit by hand.")]
        private int _stableId;

        /// <summary>Authored stable id (&gt; 0 once assigned; 0 = not yet registered).</summary>
        public int StableId => _stableId;

        /// <summary>Which baked table this definition belongs to.</summary>
        public abstract DefinitionKind Kind { get; }

        /// <summary>Written only by the registry tool (and tests).</summary>
        internal void SetStableId(int id) => _stableId = id;

        /// <summary>
        /// Add this definition's runtime row(s) to <paramref name="builder"/>. The registry entry (id → kind) is added by
        /// the baker; the default adds no row (pure registry entry).
        /// </summary>
        public virtual void Bake(SimTablesBuilder builder) { }
    }

    /// <summary>
    /// Definition that bakes to exactly one blittable, padding-free row of <typeparamref name="TRow"/> (a struct
    /// declared in Game.Character.Sim) in the table of its <see cref="IdentifiedDefinition.Kind"/>.
    /// </summary>
    public abstract class IdentifiedDefinition<TRow> : IdentifiedDefinition where TRow : unmanaged
    {
        /// <summary>Produce the immutable runtime row. Must be a pure function of this asset's serialized data.</summary>
        protected abstract TRow BakeRow();

        public sealed override void Bake(SimTablesBuilder builder) => builder.AddRow(Kind, StableId, BakeRow());
    }
}
