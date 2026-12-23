using System;

namespace Game.Character.Sim
{
    /// <summary>Result of <see cref="ComboResolver.Resolve"/>.</summary>
    public struct ComboMatch
    {
        public bool Found;
        public int TargetActionId;
        public ActionStartKind Kind;
        /// <summary>Index in the list that matched (current action's transitions, or the entry table).</summary>
        public int Index;
    }

    /// <summary>
    /// Combo-graph resolution (Design/05, M2-Plan "Resolution"): first match wins over the current action's ordered
    /// transitions, then the entry table (fallback, Decision #42). Stateless; reads the character, writes nothing but
    /// diagnostics.
    /// </summary>
    public static class ComboResolver
    {
        /// <summary>First resource / cooldown rejection of a candidate whose other conditions all passed.</summary>
        private struct ResourceFail
        {
            public bool Any;
            public int Button;
            public int TargetActionId;
            public ResourceKind Kind;
            public float Amount;
        }

        /// <param name="currentTick">Current action tick (scaled), -1 when there is no action.</param>
        /// <param name="events">
        /// The tick's event buffer. If nothing matched and the best candidate was skipped only for a resource / cooldown
        /// requirement, <see cref="SimEventType.ActionRejectedResource"/> is emitted on the intent's first attempt tick
        /// (<c>Buffer.CreatedTick == ctx.Tick</c>), so a buffered intent that keeps retrying does not spam events.
        /// Payload: <c>ParamF0</c> = amount needed (cooldown: ticks remaining), <c>Param1</c> = <see cref="ResourceKind"/> (0 = cooldown).
        /// </param>
        public static ComboMatch Resolve(in CharacterState c, in SimContext ctx, in MovesetRow moveset, int currentTick,
            ref SimEventBuffer events)
        {
            SimTables tables = ctx.Tables;
            ReadOnlySpan<TransitionRow> own = default;
            if (c.Action.ActionId != 0) own = tables.TransitionsFor(in moveset, c.Action.ActionId);
            ReadOnlySpan<TransitionRow> entry = tables.EntryTransitions(in moveset);

            float facing = ActionInput.FacingYaw(in c);
            float deadZone = tables.Tuning.Movement.MoveDeadZone;
            TransitionDirection dir = ActionInput.ClassifyDirection(c.Buffer.MoveX, c.Buffer.MoveY, c.Buffer.CameraYaw, facing, deadZone);

            ResourceFail rf = default;
            int found = Search(in c, in ctx, own, dir, currentTick, ActionStartKind.Transition, ref rf, out ComboMatch m);
            if (found >= 0) return m;
            bool fallback = c.Action.ActionId != 0;
            found = Search(in c, in ctx, entry, dir, currentTick, fallback ? ActionStartKind.Fallback : ActionStartKind.Entry, ref rf, out m);
            if (found >= 0) return m;

            if (rf.Any && c.Buffer.CreatedTick == ctx.Tick)
            {
                SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.ActionRejectedResource, c.EntityId, c.Motor.Position,
                    c.Action.ActionId, 0, rf.Button, 0, (int)rf.Kind);
                e.ParamF0 = rf.Amount;
                SimEvents.Emit(ref events, in e);
            }

            if (ctx.Diagnostics != null)
                ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action, SimTransitionOutcome.Rejected,
                    SimTransitionReason.NoMatch, c.Action.ActionId, 0, 1u << c.Buffer.Button, own.Length + entry.Length);
            return default;
        }

        private static int Search(in CharacterState c, in SimContext ctx, ReadOnlySpan<TransitionRow> list,
            TransitionDirection dir, int tick, ActionStartKind kind, ref ResourceFail rf, out ComboMatch match)
        {
            uint button = 1u << c.Buffer.Button;
            bool diag = ctx.Diagnostics != null;
            for (int i = 0; i < list.Length; i++)
            {
                ref readonly TransitionRow tr = ref list[i];
                if (tr.Button != button) continue;
                if (!IntentMatches(tr.Intent, c.Buffer.Intent)) continue;

                SkipCondition fail = CheckConditions(in c, in ctx, in tr, dir, tick);
                if (fail != SkipCondition.None)
                {
                    if (diag)
                        ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action, SimTransitionOutcome.Rejected,
                            SimTransitionReason.SkippedCondition, c.Action.ActionId, tr.TargetActionId, button, i, (int)fail);
                    continue;
                }

                if (!ResourceSystem.MeetsRequirement(in c, in ctx, in tr, out SimTransitionReason failReason,
                        out ResourceKind failKind, out float has, out float needs))
                {
                    if (!rf.Any)
                    {
                        rf.Any = true;
                        rf.Button = c.Buffer.Button;
                        rf.TargetActionId = tr.TargetActionId;
                        rf.Kind = failKind;
                        rf.Amount = failReason == SimTransitionReason.OnCooldown ? has : needs;
                    }

                    if (diag)
                        ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action, SimTransitionOutcome.Rejected,
                            failReason, c.Action.ActionId, tr.TargetActionId, button, i, (int)failKind, has, needs);
                    continue;
                }

                match = new ComboMatch { Found = true, TargetActionId = tr.TargetActionId, Kind = kind, Index = i };
                return i;
            }

            match = default;
            return -1;
        }

        /// <summary>Press matches Press and Tap; Tap, Hold and Release match only themselves.</summary>
        public static bool IntentMatches(IntentType required, IntentType actual) =>
            required == actual || (required == IntentType.Press && actual == IntentType.Tap);

        private static SkipCondition CheckConditions(in CharacterState c, in SimContext ctx, in TransitionRow tr,
            TransitionDirection dir, int tick)
        {
            if (tr.Intent == IntentType.Hold)
            {
                int need = tr.HoldTicks > 0 ? tr.HoldTicks : ctx.Tables.Tuning.Input.DefaultHoldThresholdTicks;
                if (c.Buffer.HoldTicks < need) return SkipCondition.HoldTicks;
            }

            if (!ActionInput.DirectionMatches(tr.Direction, dir)) return SkipCondition.Direction;

            bool airborne = c.Movement.ModeId == MovementModeId.Airborne;
            if (tr.Ground == GroundCondition.Grounded && airborne) return SkipCondition.Ground;
            if (tr.Ground == GroundCondition.Airborne && !airborne) return SkipCondition.Ground;

            if (tr.HasTiming)
            {
                if (tick < 0) return SkipCondition.Timing;
                if (tr.TimingStart >= 0 && tick < tr.TimingStart) return SkipCondition.Timing;
                if (tr.TimingEnd >= 0 && tick > tr.TimingEnd) return SkipCondition.Timing;
            }

            uint flags = (uint)c.Flags;
            if ((flags & tr.RequiredFlags) != tr.RequiredFlags || (flags & tr.ForbiddenFlags) != 0) return SkipCondition.Flags;

            uint held = c.InputEdges.PreviousHeld;
            if ((held & tr.HeldMask) != tr.HeldMask || (held & tr.NotHeldMask) != 0) return SkipCondition.Buttons;

            if (tr.ComboMemoryActionId != 0 &&
                (c.Action.ComboMemoryActionId != tr.ComboMemoryActionId || c.Action.ComboMemoryExpiryFx <= 0))
                return SkipCondition.ComboMemory;

            return SkipCondition.None;
        }
    }
}
