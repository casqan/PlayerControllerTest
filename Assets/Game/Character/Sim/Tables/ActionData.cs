using System;

namespace Game.Character.Sim
{
    /// <summary>
    /// Validation and allocation-free accessors over the baked action / moveset tables and pools (Design/04, 05).
    /// Accessors are used every tick by the sim; they return empty spans when the data is absent.
    /// </summary>
    public static class ActionData
    {
        private static readonly uint AllButtons = (uint)InputButton.SkillSlot7 * 2u - 1u;

        // ---------------- Accessors ----------------

        public static bool TryGetAction(this SimTables t, int id, out ActionRow row)
        {
            BakedTable<ActionRow> table = t.GetTable(DefinitionKind.Action) as BakedTable<ActionRow>;
            if (table != null) return table.TryGet(id, out row);
            row = default;
            return false;
        }

        public static bool TryGetMoveset(this SimTables t, int id, out MovesetRow row)
        {
            BakedTable<MovesetRow> table = t.GetTable(DefinitionKind.Moveset) as BakedTable<MovesetRow>;
            if (table != null) return table.TryGet(id, out row);
            row = default;
            return false;
        }

        public static ReadOnlySpan<ActionWindowRow> Windows(this SimTables t, in ActionRow row)
        {
            if (row.WindowCount == 0) return default;
            var pool = t.GetPool(PoolKind.ActionWindows) as BakedPool<ActionWindowRow>;
            return pool == null ? default : pool.Slice(row.WindowStart, row.WindowCount);
        }

        public static ReadOnlySpan<ActionMotionSample> Motion(this SimTables t, in ActionRow row)
        {
            if (row.MotionCount == 0) return default;
            var pool = t.GetPool(PoolKind.ActionMotion) as BakedPool<ActionMotionSample>;
            return pool == null ? default : pool.Slice(row.MotionStart, row.MotionCount);
        }

        public static ReadOnlySpan<TransitionRow> EntryTransitions(this SimTables t, in MovesetRow m)
        {
            if (m.EntryCount == 0) return default;
            var pool = t.GetPool(PoolKind.Transitions) as BakedPool<TransitionRow>;
            return pool == null ? default : pool.Slice(m.EntryStart, m.EntryCount);
        }

        /// <summary>Ordered transitions out of <paramref name="actionId"/> in the moveset; empty if the action has none.</summary>
        public static ReadOnlySpan<TransitionRow> TransitionsFor(this SimTables t, in MovesetRow m, int actionId)
        {
            if (m.ActionsCount == 0) return default;
            var actions = t.GetPool(PoolKind.MovesetActions) as BakedPool<MovesetActionRow>;
            var transitions = t.GetPool(PoolKind.Transitions) as BakedPool<TransitionRow>;
            if (actions == null || transitions == null) return default;
            int lo = m.ActionsStart, hi = m.ActionsStart + m.ActionsCount - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                ref readonly MovesetActionRow r = ref actions[mid];
                if (r.ActionId == actionId)
                    return r.TransitionCount == 0 ? default : transitions.Slice(r.TransitionStart, r.TransitionCount);
                if (r.ActionId < actionId) lo = mid + 1;
                else hi = mid - 1;
            }

            return default;
        }

        // ---------------- Validation ----------------

        /// <summary>Null if the action/moveset data is consistent, otherwise the first problem found.</summary>
        public static string Validate(SimTables t)
        {
            var actionTable = t.GetTable(DefinitionKind.Action) as BakedTable<ActionRow>;
            var movesetTable = t.GetTable(DefinitionKind.Moveset) as BakedTable<MovesetRow>;
            if (t.GetTable(DefinitionKind.Action) != null && actionTable == null) return "Action table has the wrong row type.";
            if (t.GetTable(DefinitionKind.Moveset) != null && movesetTable == null) return "Moveset table has the wrong row type.";
            var windows = t.GetPool(PoolKind.ActionWindows) as BakedPool<ActionWindowRow>;
            var motion = t.GetPool(PoolKind.ActionMotion) as BakedPool<ActionMotionSample>;
            var transitions = t.GetPool(PoolKind.Transitions) as BakedPool<TransitionRow>;
            var msActions = t.GetPool(PoolKind.MovesetActions) as BakedPool<MovesetActionRow>;
            if (t.GetPool(PoolKind.ActionWindows) != null && windows == null) return "ActionWindows pool has the wrong element type.";
            if (t.GetPool(PoolKind.ActionMotion) != null && motion == null) return "ActionMotion pool has the wrong element type.";
            if (t.GetPool(PoolKind.Transitions) != null && transitions == null) return "Transitions pool has the wrong element type.";
            if (t.GetPool(PoolKind.MovesetActions) != null && msActions == null) return "MovesetActions pool has the wrong element type.";

            if (actionTable != null)
            {
                for (int i = 0; i < actionTable.Count; i++)
                {
                    int id = actionTable.IdAt(i);
                    ref readonly ActionRow a = ref actionTable.RowAt(i);
                    if (a.LengthTicks < 1 || a.LengthTicks > ushort.MaxValue) return $"Action {id}: LengthTicks {a.LengthTicks} out of range.";
                    if (a.WindowCount < 0 || (a.WindowCount > 0 && (windows == null || !windows.IsValidSlice(a.WindowStart, a.WindowCount))))
                        return $"Action {id}: window slice [{a.WindowStart}, +{a.WindowCount}] is out of range.";
                    if (a.MotionCount != 0 && a.MotionCount != a.LengthTicks + 1)
                        return $"Action {id}: MotionCount {a.MotionCount} must be 0 or LengthTicks+1 ({a.LengthTicks + 1}).";
                    if (a.MotionCount > 0 && (motion == null || !motion.IsValidSlice(a.MotionStart, a.MotionCount)))
                        return $"Action {id}: motion slice [{a.MotionStart}, +{a.MotionCount}] is out of range.";
                    for (int w = 0; w < a.WindowCount; w++)
                    {
                        ref readonly ActionWindowRow win = ref windows[a.WindowStart + w];
                        if (win.Type == ActionWindowType.None) return $"Action {id}: window {w} has type None.";
                        if (win.Start > win.End) return $"Action {id}: window {w} ({win.Type}) start {win.Start} > end {win.End}.";
                        if (win.End >= a.LengthTicks)
                            return $"Action {id}: window {w} ({win.Type}) end {win.End} >= LengthTicks {a.LengthTicks}.";
                    }
                }
            }

            if (movesetTable != null)
            {
                for (int i = 0; i < movesetTable.Count; i++)
                {
                    int id = movesetTable.IdAt(i);
                    ref readonly MovesetRow m = ref movesetTable.RowAt(i);
                    if (m.EntryCount < 0 || (m.EntryCount > 0 && (transitions == null || !transitions.IsValidSlice(m.EntryStart, m.EntryCount))))
                        return $"Moveset {id}: entry slice [{m.EntryStart}, +{m.EntryCount}] is out of range.";
                    if (m.ActionsCount < 0 || (m.ActionsCount > 0 && (msActions == null || !msActions.IsValidSlice(m.ActionsStart, m.ActionsCount))))
                        return $"Moveset {id}: actions slice [{m.ActionsStart}, +{m.ActionsCount}] is out of range.";
                    string err = ValidateTransitions(t, id, transitions, m.EntryStart, m.EntryCount, "entry table");
                    if (err != null) return err;
                    for (int k = 0; k < m.ActionsCount; k++)
                    {
                        ref readonly MovesetActionRow ma = ref msActions[m.ActionsStart + k];
                        if (!t.TryGetKind(ma.ActionId, out DefinitionKind kind) || kind != DefinitionKind.Action)
                            return $"Moveset {id}: action {ma.ActionId} is not a registered Action.";
                        if (k > 0 && msActions[m.ActionsStart + k - 1].ActionId >= ma.ActionId)
                            return $"Moveset {id}: actions not strictly sorted by id at index {k} (action {ma.ActionId}).";
                        if (ma.TransitionCount < 0 || (ma.TransitionCount > 0 && (transitions == null || !transitions.IsValidSlice(ma.TransitionStart, ma.TransitionCount))))
                            return $"Moveset {id}: action {ma.ActionId} transition slice [{ma.TransitionStart}, +{ma.TransitionCount}] is out of range.";
                        err = ValidateTransitions(t, id, transitions, ma.TransitionStart, ma.TransitionCount, $"action {ma.ActionId}");
                        if (err != null) return err;
                    }
                }
            }

            return null;
        }

        private static string ValidateTransitions(SimTables t, int movesetId, BakedPool<TransitionRow> pool, int start, int count, string where)
        {
            for (int j = 0; j < count; j++)
            {
                ref readonly TransitionRow tr = ref pool[start + j];
                if (!t.TryGetKind(tr.TargetActionId, out DefinitionKind kind) || kind != DefinitionKind.Action)
                    return $"Moveset {movesetId} {where} transition {j}: target {tr.TargetActionId} is not a registered Action.";
                if (tr.Button == 0 || (tr.Button & (tr.Button - 1)) != 0 || (tr.Button & ~AllButtons) != 0)
                    return $"Moveset {movesetId} {where} transition {j}: Button 0x{tr.Button:X} is not a single valid InputButton bit.";
            }

            return null;
        }
    }
}
