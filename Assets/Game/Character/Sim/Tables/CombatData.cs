using System;

namespace Game.Character.Sim
{
    /// <summary>
    /// Validation and allocation-free accessors over the baked combat tables and pools (M3: hitbox specs, reaction
    /// sets, archetypes, props, action costs). Counterpart of <see cref="ActionData"/>. Accessors return empty spans /
    /// false when the data is absent, so a world without combat content still runs.
    /// </summary>
    public static class CombatData
    {
        // ---------------- Accessors ----------------

        public static bool TryGetHitboxSpec(this SimTables t, int id, out HitboxSpecRow row)
        {
            if (t.GetTable(DefinitionKind.HitboxSpec) is BakedTable<HitboxSpecRow> table) return table.TryGet(id, out row);
            row = default;
            return false;
        }

        public static bool TryGetArchetype(this SimTables t, int id, out CharacterArchetypeRow row)
        {
            if (t.GetTable(DefinitionKind.Archetype) is BakedTable<CharacterArchetypeRow> table) return table.TryGet(id, out row);
            row = default;
            return false;
        }

        public static bool TryGetPropDef(this SimTables t, int id, out PropDefRow row)
        {
            if (t.GetTable(DefinitionKind.Prop) is BakedTable<PropDefRow> table) return table.TryGet(id, out row);
            row = default;
            return false;
        }

        public static bool TryGetReactionSet(this SimTables t, int id, out ReactionSetRow row)
        {
            if (t.GetTable(DefinitionKind.ReactionSet) is BakedTable<ReactionSetRow> table) return table.TryGet(id, out row);
            row = default;
            return false;
        }

        /// <summary>The keyed shapes of a spec, sorted by key tick (several keys may share a tick).</summary>
        public static ReadOnlySpan<HitShapeKey> Shapes(this SimTables t, in HitboxSpecRow spec)
        {
            if (spec.ShapeCount == 0) return default;
            var pool = t.GetPool(PoolKind.HitShapes) as BakedPool<HitShapeKey>;
            return pool == null ? default : pool.Slice(spec.ShapeStart, spec.ShapeCount);
        }

        public static ReadOnlySpan<ReactionRow> ReactionRows(this SimTables t, in ReactionSetRow set)
        {
            if (set.RowCount == 0) return default;
            var pool = t.GetPool(PoolKind.ReactionRows) as BakedPool<ReactionRow>;
            return pool == null ? default : pool.Slice(set.RowStart, set.RowCount);
        }

        /// <summary>Reaction row of <paramref name="tier"/> in the set, if the set defines one.</summary>
        public static bool TryGetReaction(this SimTables t, int reactionSetId, ReactionTier tier, out ReactionRow row)
        {
            if (reactionSetId != 0 && t.TryGetReactionSet(reactionSetId, out ReactionSetRow set))
            {
                ReadOnlySpan<ReactionRow> rows = t.ReactionRows(in set);
                for (int i = 0; i < rows.Length; i++)
                {
                    if (rows[i].Tier != tier) continue;
                    row = rows[i];
                    return true;
                }
            }

            row = default;
            return false;
        }

        /// <summary>Archetype row of a character (false when it has none: callers use tuning defaults).</summary>
        public static bool TryGetArchetypeOf(this SimTables t, in CharacterState c, out CharacterArchetypeRow row)
        {
            if (c.ArchetypeId != 0) return t.TryGetArchetype(c.ArchetypeId, out row);
            row = default;
            return false;
        }

        // ---------------- Validation ----------------

        /// <summary>Null if the combat data is consistent, otherwise the first problem found.</summary>
        public static string Validate(SimTables t)
        {
            string err = CheckTypes(t);
            if (err != null) return err;

            var shapes = t.GetPool(PoolKind.HitShapes) as BakedPool<HitShapeKey>;
            var reactionRows = t.GetPool(PoolKind.ReactionRows) as BakedPool<ReactionRow>;

            if (t.GetTable(DefinitionKind.HitboxSpec) is BakedTable<HitboxSpecRow> specs)
            {
                for (int i = 0; i < specs.Count; i++)
                {
                    int id = specs.IdAt(i);
                    ref readonly HitboxSpecRow s = ref specs.RowAt(i);
                    if (s.ShapeCount < 1) return $"HitboxSpec {id}: needs at least one shape.";
                    if (shapes == null || !shapes.IsValidSlice(s.ShapeStart, s.ShapeCount))
                        return $"HitboxSpec {id}: shape slice [{s.ShapeStart}, +{s.ShapeCount}] is out of range.";
                    if (!(s.Damage >= 0f) || !(s.PoiseDamage >= 0f)) return $"HitboxSpec {id}: damage and poise damage must be >= 0.";
                    if (!(s.EnergyGain >= 0f)) return $"HitboxSpec {id}: EnergyGain must be >= 0.";
                    if (s.MinReaction > ReactionTier.Death) return $"HitboxSpec {id}: MinReaction {(int)s.MinReaction} is not a ReactionTier.";
                    if (s.ReactionOverrideId != 0 && (!t.TryGetKind(s.ReactionOverrideId, out DefinitionKind ok) || ok != DefinitionKind.Action))
                        return $"HitboxSpec {id}: ReactionOverrideId {s.ReactionOverrideId} is not a registered Action.";
                    for (int k = 0; k < s.ShapeCount; k++)
                    {
                        ref readonly HitShapeKey key = ref shapes[s.ShapeStart + k];
                        if (k > 0 && shapes[s.ShapeStart + k - 1].Tick > key.Tick)
                            return $"HitboxSpec {id}: shape keys not sorted by tick at index {k}.";
                        string shapeError = ValidateShape(in key);
                        if (shapeError != null) return $"HitboxSpec {id} key {k}: {shapeError}";
                    }
                }
            }

            if (t.GetTable(DefinitionKind.ReactionSet) is BakedTable<ReactionSetRow> sets)
            {
                for (int i = 0; i < sets.Count; i++)
                {
                    int id = sets.IdAt(i);
                    ref readonly ReactionSetRow set = ref sets.RowAt(i);
                    if (set.RowCount < 0 || (set.RowCount > 0 && (reactionRows == null || !reactionRows.IsValidSlice(set.RowStart, set.RowCount))))
                        return $"ReactionSet {id}: row slice [{set.RowStart}, +{set.RowCount}] is out of range.";
                    for (int k = 0; k < set.RowCount; k++)
                    {
                        ref readonly ReactionRow r = ref reactionRows[set.RowStart + k];
                        if (r.Tier == ReactionTier.None || r.Tier > ReactionTier.Death)
                            return $"ReactionSet {id} row {k}: invalid tier {(int)r.Tier}.";
                        if (k > 0 && reactionRows[set.RowStart + k - 1].Tier >= r.Tier)
                            return $"ReactionSet {id}: rows not strictly sorted by tier at index {k}.";
                        if (r.ForcedActionId != 0 && !IsAction(t, r.ForcedActionId))
                            return $"ReactionSet {id} {r.Tier}: ForcedActionId {r.ForcedActionId} is not a registered Action.";
                        if (!(r.ImpulseMultiplier >= 0f) || !(r.GravityScale >= 0f))
                            return $"ReactionSet {id} {r.Tier}: ImpulseMultiplier and GravityScale must be >= 0.";
                        string impact = ValidateImpact(t, in r.OnWall) ?? ValidateImpact(t, in r.OnGround);
                        if (impact != null) return $"ReactionSet {id} {r.Tier}: {impact}";
                    }
                }
            }

            if (t.GetTable(DefinitionKind.Archetype) is BakedTable<CharacterArchetypeRow> archetypes)
            {
                for (int i = 0; i < archetypes.Count; i++)
                {
                    int id = archetypes.IdAt(i);
                    ref readonly CharacterArchetypeRow a = ref archetypes.RowAt(i);
                    if (!(a.Mass > 0f)) return $"Archetype {id}: Mass must be > 0.";
                    if (a.MassClass > 3) return $"Archetype {id}: MassClass {a.MassClass} must be 0..3.";
                    if (!(a.MaxHealth > 0f)) return $"Archetype {id}: MaxHealth must be > 0.";
                    if (!(a.MaxPoise >= 0f) || !(a.PoiseRegenPerTick >= 0f) || !(a.StaminaMax >= 0f) ||
                        !(a.StaminaRegenPerTick >= 0f) || !(a.EnergyMax >= 0f) || !(a.HealthRegenPerTick >= 0f))
                        return $"Archetype {id}: pool maxima and regen rates must be >= 0.";
                    if (!(a.KnockbackImpulse >= 0f) || !(a.LaunchImpulse >= a.KnockbackImpulse))
                        return $"Archetype {id}: need 0 <= KnockbackImpulse <= LaunchImpulse.";
                    if (a.ReactionSetId != 0 && (!t.TryGetKind(a.ReactionSetId, out DefinitionKind rk) || rk != DefinitionKind.ReactionSet))
                        return $"Archetype {id}: ReactionSetId {a.ReactionSetId} is not a registered ReactionSet.";
                }
            }

            if (t.GetTable(DefinitionKind.Prop) is BakedTable<PropDefRow> props)
            {
                for (int i = 0; i < props.Count; i++)
                {
                    int id = props.IdAt(i);
                    ref readonly PropDefRow p = ref props.RowAt(i);
                    if (!(p.MaxHealth > 0f)) return $"Prop {id}: MaxHealth must be > 0.";
                    if (!(p.BodyRadius > 0f) || !(p.BodyHeight >= 2f * p.BodyRadius)) return $"Prop {id}: body capsule needs radius > 0 and height >= 2 * radius.";
                    if (!(p.ExplosionRadius >= 0f) || !(p.ExplosionDamage >= 0f) || !(p.ExplosionPoise >= 0f) || !(p.Falloff >= 0f))
                        return $"Prop {id}: explosion values must be >= 0.";
                }
            }

            if (t.GetTable(DefinitionKind.Action) is BakedTable<ActionRow> actions)
            {
                var windows = t.GetPool(PoolKind.ActionWindows) as BakedPool<ActionWindowRow>;
                for (int i = 0; i < actions.Count; i++)
                {
                    int id = actions.IdAt(i);
                    ref readonly ActionRow a = ref actions.RowAt(i);
                    if (!(a.StartCostAmount >= 0f) || !(a.PerTickCost >= 0f) || !(a.EnergyGainOnHit >= 0f))
                        return $"Action {id}: costs and EnergyGainOnHit must be >= 0.";
                    if (a.StartCostResource > ResourceKind.Energy || a.PerTickCostResource > ResourceKind.Energy)
                        return $"Action {id}: invalid cost resource.";
                    if (a.CooldownSlot > ResourceState.MaxCooldowns) return $"Action {id}: CooldownSlot {a.CooldownSlot} > {ResourceState.MaxCooldowns}.";
                    if (a.CooldownSlot == 0 && a.CooldownTicks != 0) return $"Action {id}: CooldownTicks needs a CooldownSlot.";
                    if (a.CooldownSlot != 0 && a.CooldownTicks == 0) return $"Action {id}: CooldownSlot needs CooldownTicks.";
                    if (windows == null) continue;
                    for (int w = 0; w < a.WindowCount; w++)
                    {
                        ref readonly ActionWindowRow win = ref windows[a.WindowStart + w];
                        if (win.Type == ActionWindowType.Hitbox && win.Param != 0 &&
                            (!t.TryGetKind(win.Param, out DefinitionKind hk) || hk != DefinitionKind.HitboxSpec))
                            return $"Action {id}: Hitbox window {w} Param {win.Param} is not a registered HitboxSpec.";
                    }
                }
            }

            return null;
        }

        private static string CheckTypes(SimTables t)
        {
            if (t.GetTable(DefinitionKind.HitboxSpec) != null && !(t.GetTable(DefinitionKind.HitboxSpec) is BakedTable<HitboxSpecRow>))
                return "HitboxSpec table has the wrong row type.";
            if (t.GetTable(DefinitionKind.ReactionSet) != null && !(t.GetTable(DefinitionKind.ReactionSet) is BakedTable<ReactionSetRow>))
                return "ReactionSet table has the wrong row type.";
            if (t.GetTable(DefinitionKind.Archetype) != null && !(t.GetTable(DefinitionKind.Archetype) is BakedTable<CharacterArchetypeRow>))
                return "Archetype table has the wrong row type.";
            if (t.GetTable(DefinitionKind.Prop) != null && !(t.GetTable(DefinitionKind.Prop) is BakedTable<PropDefRow>))
                return "Prop table has the wrong row type.";
            if (t.GetPool(PoolKind.HitShapes) != null && !(t.GetPool(PoolKind.HitShapes) is BakedPool<HitShapeKey>))
                return "HitShapes pool has the wrong element type.";
            if (t.GetPool(PoolKind.ReactionRows) != null && !(t.GetPool(PoolKind.ReactionRows) is BakedPool<ReactionRow>))
                return "ReactionRows pool has the wrong element type.";
            return null;
        }

        private static bool IsAction(SimTables t, int id) => t.TryGetKind(id, out DefinitionKind k) && k == DefinitionKind.Action;

        private static string ValidateImpact(SimTables t, in ImpactRow r)
        {
            if (r.Kind > ImpactKind.ForcedAction) return $"invalid impact kind {(int)r.Kind}.";
            if (!(r.Coefficient >= 0f) || !(r.MinSpeed >= 0f)) return "impact Coefficient and MinSpeed must be >= 0.";
            if (r.Kind == ImpactKind.ForcedAction && !IsAction(t, r.ForcedActionId))
                return $"impact ForcedActionId {r.ForcedActionId} is not a registered Action.";
            return null;
        }

        private static string ValidateShape(in HitShapeKey k)
        {
            if (k.Kind > HitShapeKind.Box) return $"invalid shape kind {(int)k.Kind}.";
            float qn = k.Rotation.x * k.Rotation.x + k.Rotation.y * k.Rotation.y + k.Rotation.z * k.Rotation.z + k.Rotation.w * k.Rotation.w;
            if (!(qn > 0.99f && qn < 1.01f)) return "rotation is not a unit quaternion.";
            switch (k.Kind)
            {
                case HitShapeKind.Sphere:
                    return k.Extents.x > 0f ? null : "sphere radius must be > 0.";
                case HitShapeKind.Capsule:
                    return k.Extents.x > 0f && k.Extents.y >= 0f ? null : "capsule needs radius > 0 and half length >= 0.";
                default:
                    return k.Extents.x > 0f && k.Extents.y > 0f && k.Extents.z > 0f ? null : "box half size must be > 0.";
            }
        }
    }
}
