using System;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Action phase (phase 5, Design/04, 08; M2-Plan "Semantics decided for M2"): steps the per-entity time scale,
    /// advances the action clock, fires one-shot windows, computes the allowed cancel mask, resolves the buffered
    /// intent through the combo graph, starts / ends actions and expires the buffer. Stateless; writes only the given
    /// character and the tick's event buffer.
    /// </summary>
    public static class ActionSystem
    {
        public static void Tick(ref CharacterState c, in TickInput input, in SimContext ctx, ref SimEventBuffer events)
        {
            // The time scale advances once per tick for every active character, action or not (hit-stop, haste).
            TimeScaleMath.Step(ref c.TimeScale);
            int delta = c.TimeScale.DeltaFx;

            bool inAction = c.Action.ActionId != 0;
            if (!inAction && !c.Buffer.HasIntent) return;

            SimTables tables = ctx.Tables;
            ActionRow row = default;
            ReadOnlySpan<ActionWindowRow> windows = default;
            bool ended = false;
            bool startedNow = false;
            int cur = 0;

            if (inAction)
            {
                if (!tables.TryGetAction(c.Action.ActionId, out row))
                {
                    // Unknown action id (stale state / missing table): leave the action.
                    EndAction(ref c, in ctx, ref events, ActionEndKind.Completed, 0);
                    inAction = false;
                }
                else
                {
                    windows = tables.Windows(in row);
                    ref ActionState a = ref c.Action;
                    a.PrevElapsedTicksFx = a.ElapsedTicksFx;
                    a.ElapsedTicksFx += delta;
                    cur = a.ElapsedTicksFx >> 16;
                    bool crossed = CrossedRange(in a, out int lo, out int hi);
                    if (crossed) FireOneShots(ref c, in ctx, ref events, windows, lo, hi);
                    if (cur > a.LastFiredActionTick) a.LastFiredActionTick = cur;
                    ended = cur >= row.LengthTicks;
                }
            }

            // Allowed cancel categories this tick.
            ushort allowed = (ushort)CancelCategory.AllInput;
            if (inAction && !ended)
            {
                CrossedRange(in c.Action, out int lo, out int hi);
                allowed = AllowedCancelMask(in c, in row, windows, in tables.Tuning.Action, lo, hi);
            }

            // Fire the buffered intent (never while frozen by hit-stop).
            if (c.Buffer.HasIntent && delta > 0)
            {
                if (AllowedFor(in c, allowed))
                {
                    if (AMoveset(in c, tables, out MovesetRow ms))
                    {
                        ComboMatch m = ComboResolver.Resolve(in c, in ctx, in ms, inAction ? cur : -1, ref events);
                        if (m.Found)
                        {
                            StartAction(ref c, in ctx, ref events, m, inAction ? cur : -1);
                            startedNow = true;
                        }
                    }
                }
                else if (ctx.Diagnostics != null)
                {
                    CancelCategory cat = ActionInput.CategoryOf(InputButtons.FromBitIndex(c.Buffer.Button));
                    ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action, SimTransitionOutcome.Rejected,
                        SimTransitionReason.NoCancelWindow, c.Action.ActionId, 0, 1u << c.Buffer.Button, (int)cat, cur);
                }
            }

            if (!startedNow)
            {
                if (inAction)
                {
                    if (ended)
                    {
                        if (ctx.Diagnostics != null)
                            ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action, SimTransitionOutcome.Accepted,
                                SimTransitionReason.Completed, c.Action.ActionId, 0, 0, cur);
                        EndAction(ref c, in ctx, ref events, ActionEndKind.Completed, cur);
                    }
                    else if (delta > 0 && (allowed & (ushort)CancelCategory.Locomotion) != 0 &&
                             ActionInput.StickYaw(input.MoveX, input.MoveY, input.CameraYaw,
                                 tables.Tuning.Movement.MoveDeadZone, out _))
                    {
                        if (ctx.Diagnostics != null)
                            ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action, SimTransitionOutcome.Accepted,
                                SimTransitionReason.MoveCancel, c.Action.ActionId, 0, 0, cur);
                        EndAction(ref c, in ctx, ref events, ActionEndKind.MoveCancel, cur);
                    }
                }

                ExpireBuffer(ref c, in ctx, delta);
            }
        }

        // ---------------- public helpers (debug overlay, replay audit) ----------------

        /// <summary>
        /// Allowed cancel categories for the range of action ticks [lo, hi] this tick: the union of the open authored
        /// Cancel windows, else the tier default; <see cref="ActionFlags.Uncancellable"/> → 0,
        /// <see cref="ActionFlags.CanCancelAnything"/> → all. An ended action allows everything (caller's job).
        /// </summary>
        public static ushort AllowedCancelMask(in CharacterState c, in ActionRow row, ReadOnlySpan<ActionWindowRow> windows,
            in ActionTuning tuning, int lo, int hi)
        {
            if (row.Has(ActionFlags.Uncancellable)) return 0;
            if (row.Has(ActionFlags.CanCancelAnything)) return (ushort)CancelCategory.AllInput;
            bool any = false;
            ushort mask = 0;
            for (int i = 0; i < windows.Length; i++)
            {
                if (windows[i].Type != ActionWindowType.Cancel || !windows[i].Overlaps(lo, hi)) continue;
                any = true;
                mask |= windows[i].Mask;
            }

            return any ? mask : tuning.TierDefault(row.Tier);
        }

        /// <summary>
        /// The action ticks this tick's step moved through: (previous tick, current tick]. Returns true if at least
        /// one new tick was crossed (then [lo, hi] is that range), false if not (0.5×, hit-stop; then lo = hi =
        /// current tick). Derived from Prev/Elapsed, so it also works on the state after the tick.
        /// </summary>
        public static bool CrossedRange(in ActionState a, out int lo, out int hi)
        {
            int cur = a.ElapsedTicksFx >> 16;
            int prev = a.PrevElapsedTicksFx >> 16;
            if (cur > prev)
            {
                lo = prev + 1;
                hi = cur;
                return true;
            }

            lo = hi = cur;
            return false;
        }

        // ---------------- internals ----------------

        private static bool AllowedFor(in CharacterState c, ushort allowed)
        {
            if (c.Action.ActionId == 0) return true;
            CancelCategory cat = ActionInput.CategoryOf(InputButtons.FromBitIndex(c.Buffer.Button));
            return (allowed & (ushort)cat) != 0;
        }

        private static bool AMoveset(in CharacterState c, SimTables tables, out MovesetRow ms) =>
            ActionInput.TryGetMoveset(in c, tables, out ms);

        /// <summary>Fire one-shot windows whose start tick is in [lo, hi], in window order.</summary>
        private static void FireOneShots(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events,
            ReadOnlySpan<ActionWindowRow> windows, int lo, int hi)
        {
            for (int i = 0; i < windows.Length; i++)
            {
                ref readonly ActionWindowRow w = ref windows[i];
                if (w.Start < lo || w.Start > hi) continue;
                switch (w.Type)
                {
                    case ActionWindowType.Event:
                        SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.ActionCue, c.EntityId, c.Motor.Position,
                            c.Action.ActionId, i, 0, w.Param);
                        SimEvents.Emit(ref events, in e);
                        break;
                    case ActionWindowType.Hitbox:
                        HitDetectionSystem.OnHitboxOpen(ref c, in ctx, i, in w);
                        break;
                    // SpawnProjectile (M5) fires here once its system exists.
                }
            }
        }

        private static void StartAction(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events, ComboMatch m,
            int tickBefore)
        {
            SimTables tables = ctx.Tables;
            tables.TryGetAction(m.TargetActionId, out ActionRow target);
            int previous = c.Action.ActionId;
            uint buttonBit = 1u << c.Buffer.Button;

            if (ctx.Diagnostics != null)
            {
                SimTransitionReason reason = m.Kind == ActionStartKind.Transition ? SimTransitionReason.AcceptedTransition
                    : m.Kind == ActionStartKind.Fallback ? SimTransitionReason.AcceptedFallback : SimTransitionReason.AcceptedEntry;
                ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action, SimTransitionOutcome.Accepted, reason,
                    previous, m.TargetActionId, buttonBit, m.Index, tickBefore);
            }

            // Resources: pay the start cost / start the cooldown (never for Forced starts; M3).
            ResourceSystem.PayStartCost(ref c, in ctx, in target);

            // Facing: the current facing, or the intent's stick direction.
            float yaw = ActionInput.FacingYaw(in c);
            if (target.Has(ActionFlags.FaceIntentDirection) &&
                ActionInput.StickYaw(c.Buffer.MoveX, c.Buffer.MoveY, c.Buffer.CameraYaw,
                    tables.Tuning.Movement.MoveDeadZone, out float stickYaw))
                yaw = stickYaw;

            BeginAction(ref c, in ctx, ref events, m.TargetActionId, in target, m.Kind, yaw);
        }

        /// <summary>
        /// Start <paramref name="actionId"/> as a Forced action (reaction, get-up, death): no buffer, cancel-mask, cost or
        /// requirement checks; keeps the current facing; drops the buffered intent. Refusal rules (Invulnerable,
        /// SuperArmor) live in <see cref="ForcedActions.Start"/>. False if the action is unknown.
        /// </summary>
        public static bool StartForcedCore(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events, int actionId,
            ActionStartKind kind)
        {
            if (!ctx.Tables.TryGetAction(actionId, out ActionRow target)) return false;
            if (ctx.Diagnostics != null)
                ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Action, SimTransitionOutcome.Accepted,
                    SimTransitionReason.AcceptedEntry, c.Action.ActionId, actionId, 0, -1, (int)kind);
            c.Buffer = default;
            BeginAction(ref c, in ctx, ref events, actionId, in target, kind, ActionInput.FacingYaw(in c));
            return true;
        }

        private static void BeginAction(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events, int targetActionId,
            in ActionRow target, ActionStartKind kind, float yaw)
        {
            int previous = c.Action.ActionId;
            ref ActionState a = ref c.Action;
            a.PreviousActionId = previous;
            a.ActionId = targetActionId;
            a.StartWorldTick = ctx.Tick;
            a.ElapsedTicksFx = 0;
            a.PrevElapsedTicksFx = 0;
            a.LastFiredActionTick = -1;
            a.MotionYaw = yaw;
            uint flags = a.Flags & ~((uint)ActionRuntimeFlags.JumpRequested | (uint)ActionRuntimeFlags.SprintArmed);
            if (target.Has(ActionFlags.StartsJump)) flags |= (uint)ActionRuntimeFlags.JumpRequested;
            if (target.Has(ActionFlags.ArmsSprint)) flags |= (uint)ActionRuntimeFlags.SprintArmed;
            a.Flags = flags;

            c.Buffer = default;

            SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.ActionStarted, c.EntityId, c.Motor.Position,
                targetActionId, 0, 0, previous, (int)kind);
            SimEvents.Emit(ref events, in e);

            // Tick-0 windows.
            FireOneShots(ref c, in ctx, ref events, ctx.Tables.Windows(in target), 0, 0);
            a.LastFiredActionTick = 0;
        }

        private static void EndAction(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events, ActionEndKind kind,
            int tick)
        {
            ref ActionState a = ref c.Action;
            int ended = a.ActionId;
            if (ended != 0)
            {
                SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.ActionEnded, c.EntityId, c.Motor.Position, ended, 0, 0,
                    (int)kind, tick);
                SimEvents.Emit(ref events, in e);
            }

            a.PreviousActionId = ended;
            a.ActionId = 0;
            // A completed action keeps its final (Prev, Elapsed) so the velocity phase (ActionMovement) can still play
            // the last motion segment of this tick and then clears them; other ends discard the segment.
            if (kind != ActionEndKind.Completed)
            {
                a.ElapsedTicksFx = 0;
                a.PrevElapsedTicksFx = 0;
            }
            a.LastFiredActionTick = 0;
        }

        private static void ExpireBuffer(ref CharacterState c, in SimContext ctx, int delta)
        {
            ref BufferState b = ref c.Buffer;
            if (!b.HasIntent || delta <= 0) return;
            b.ExpiryRemainingFx -= delta;
            if (b.ExpiryRemainingFx > 0) return;
            if (ctx.Diagnostics != null)
                ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Buffer, SimTransitionOutcome.Rejected,
                    SimTransitionReason.Expired, c.Action.ActionId, 0, 1u << b.Button, ctx.Tick - b.CreatedTick);
            c.Buffer = default;
        }
    }
}
