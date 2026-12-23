using System;

namespace Game.Character.Sim
{
    /// <summary>
    /// Buffer phase (phase 3, Design/04): picks this tick's best intent from the Edges masks and accepts, replaces or
    /// drops it in the single buffer slot. Expiry is decremented in phase 5 (<see cref="ActionSystem"/>), after the fire
    /// attempt, so hit-stop freezes it while buffering continues. Characters without a moveset are not buffered
    /// (M1 behaviour). Stateless; writes only the given character.
    /// </summary>
    public static unsafe class BufferSystem
    {
        private static readonly IntentType[] TypeOrder = { IntentType.Hold, IntentType.Tap, IntentType.Release, IntentType.Press };

        public static void Tick(ref CharacterState c, in TickInput input, in SimContext ctx)
        {
            if (c.Equipment.ComposedMovesetId == 0) return;
            if (!c.InputEdges.AnyIntent) return;
            if (!PickBest(in c.InputEdges, out InputButton button, out IntentType type, out CancelCategory category)) return;

            int bit = InputButtons.BitIndex(button);
            int tier = ActionInput.BufferTier(category);
            bool diag = ctx.Diagnostics != null;
            int actionId = c.Action.ActionId;

            // Accept: locomotion (no action), Evade (always), or an open InputBuffer window.
            ActionRow row = default;
            bool hasRow = actionId != 0 && ctx.Tables.TryGetAction(actionId, out row);
            if (actionId != 0 && category != CancelCategory.Evade)
            {
                int tick = ActionInput.ActionTick(in c);
                bool open = false;
                if (hasRow)
                {
                    ReadOnlySpan<ActionWindowRow> windows = ctx.Tables.Windows(in row);
                    for (int i = 0; i < windows.Length; i++)
                        if (windows[i].Type == ActionWindowType.InputBuffer && windows[i].Overlaps(tick, tick)) { open = true; break; }
                }

                if (!open)
                {
                    if (diag)
                        ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Buffer, SimTransitionOutcome.Rejected,
                            SimTransitionReason.DroppedNoBufferWindow, actionId, 0, (uint)button, tick);
                    return;
                }
            }

            // Replace only with an equal or higher tier.
            ref BufferState buf = ref c.Buffer;
            bool replacing = buf.Intent != IntentType.None;
            if (replacing)
            {
                int oldTier = ActionInput.BufferTier(ActionInput.CategoryOf(InputButtons.FromBitIndex(buf.Button)));
                if (tier < oldTier)
                {
                    if (diag)
                        ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Buffer, SimTransitionOutcome.Rejected,
                            SimTransitionReason.RejectedLowerTier, actionId, 0, (uint)button, tier, oldTier);
                    return;
                }

                if (diag)
                    ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Buffer, SimTransitionOutcome.Accepted,
                        SimTransitionReason.Replaced, actionId, 0, (uint)button, buf.Button, (int)type);
            }

            int expiry = hasRow && row.BufferExpiryTicks > 0 ? row.BufferExpiryTicks : ctx.Tables.Tuning.Action.DefaultBufferExpiryTicks;
            int holdTicks = c.InputEdges.HoldTicks[bit];
            buf.Intent = type;
            buf.Button = (byte)bit;
            buf.MoveX = input.MoveX;
            buf.MoveY = input.MoveY;
            buf.CameraYaw = input.CameraYaw;
            buf.HoldTicks = (ushort)holdTicks;
            buf.CreatedTick = ctx.Tick;
            buf.ExpiryRemainingFx = Fixed16.FromTicks(expiry);

            if (diag && !replacing)
                ActionInput.Report(in ctx, c.EntityId, SimTransitionSubject.Buffer, SimTransitionOutcome.Accepted,
                    SimTransitionReason.Buffered, actionId, 0, (uint)button, (int)type, holdTicks);
        }

        /// <summary>
        /// Best intent of this tick: highest buffer tier, then <see cref="ActionInput.Priority"/>; for one button
        /// Hold &gt; Tap &gt; Release &gt; Press.
        /// </summary>
        public static bool PickBest(in InputEdgeState e, out InputButton bestButton, out IntentType bestType,
            out CancelCategory bestCategory)
        {
            bestButton = InputButton.None;
            bestType = IntentType.None;
            bestCategory = CancelCategory.None;
            int bestTier = -1, bestPriority = -1;
            uint any = (e.PressIntents | e.TapIntents | e.HoldIntents | e.ReleaseIntents) & InputButtons.AllMask;
            for (int i = 0; i < TickInput.ButtonCount; i++)
            {
                uint bit = 1u << i;
                if ((any & bit) == 0) continue;
                var button = (InputButton)bit;
                CancelCategory cat = ActionInput.CategoryOf(button);
                if (cat == CancelCategory.None) continue;
                IntentType type = IntentType.None;
                for (int t = 0; t < TypeOrder.Length; t++)
                    if ((e.IntentMask(TypeOrder[t]) & bit) != 0) { type = TypeOrder[t]; break; }
                if (type == IntentType.None) continue;
                int tier = ActionInput.BufferTier(cat), pri = ActionInput.Priority(button);
                if (tier > bestTier || (tier == bestTier && pri > bestPriority))
                {
                    bestTier = tier;
                    bestPriority = pri;
                    bestButton = button;
                    bestType = type;
                    bestCategory = cat;
                }
            }

            return bestType != IntentType.None;
        }
    }
}
