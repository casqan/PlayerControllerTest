namespace Game.Character.Sim
{
    // TASK 04 (Resources) owns this file. Task 01 created the stubs and wired the call sites; the bodies below keep
    // M2 behaviour (requirements read the pools directly, nothing regenerates, nothing is paid).
    public static class ResourceSystem
    {
        /// <summary>Phase 6, per entity: regen, cooldown countdown (world ticks), per-tick drains, sprint drain.</summary>
        public static void Run(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events)
        {
            // TASK 04
        }

        /// <summary>
        /// Called by ActionSystem when an action starts from input (combo match, entry, fallback), never for Forced
        /// starts: deduct StartCostAmount, set LastSpentTick, start the cooldown. Never refunded.
        /// </summary>
        public static void PayStartCost(ref CharacterState c, in SimContext ctx, in ActionRow action)
        {
            // TASK 04
        }

        /// <summary>
        /// Called by ComboResolver for a transition whose button / intent / conditions matched. Returns true if the
        /// transition may fire. On false, <paramref name="reason"/> (SkippedRequirement, InsufficientResource, OnCooldown),
        /// <paramref name="kind"/>, <paramref name="has"/> and <paramref name="needs"/> feed the diagnostics record. The target
        /// action's start cost and cooldown (<c>ctx.Tables.TryGetAction(tr.TargetActionId, ...)</c>) belong here too.
        /// </summary>
        public static bool MeetsRequirement(in CharacterState c, in SimContext ctx, in TransitionRow tr,
            out SimTransitionReason reason, out ResourceKind kind, out float has, out float needs)
        {
            reason = SimTransitionReason.SkippedRequirement;
            kind = tr.RequirementResource;
            has = 0f;
            needs = tr.RequirementAmount;
            if (tr.RequirementResource == ResourceKind.None) return true;
            has = Pool(in c, tr.RequirementResource);
            return has >= tr.RequirementAmount;
        }

        /// <summary>Current value of a pool (0 for None).</summary>
        public static float Pool(in CharacterState c, ResourceKind kind)
        {
            switch (kind)
            {
                case ResourceKind.Health: return c.Resources.Health.Current;
                case ResourceKind.Stamina: return c.Resources.Stamina.Current;
                case ResourceKind.Energy: return c.Resources.Energy.Current;
                default: return 0f;
            }
        }
    }
}
