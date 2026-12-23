namespace Game.Character.Sim
{
    /// <summary>
    /// Resources (M3 task 04, Design/10): regen with a delay since the last spend, cooldowns, per-tick drains, sprint
    /// drain, action start costs. Everything counts in world ticks (Design/08). Stateless; all state is in
    /// <see cref="ResourceState"/>. Pools with Max == 0 (characters without resources configured) are ignored by
    /// regen and by the sprint rules, so zero-cost content never needs stamina.
    /// </summary>
    public static unsafe class ResourceSystem
    {
        /// <summary>Phase 6, per entity: regen, cooldown countdown (world ticks), per-tick drains, sprint drain.</summary>
        public static void Run(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events)
        {
            // Cooldowns: 1 per world tick, also during hit-stop.
            for (int i = 0; i < ResourceState.MaxCooldowns; i++)
                if (c.Resources.CooldownTicks[i] > 0) c.Resources.CooldownTicks[i]--;

            // Drains first (they restart the regen delay), then regen.
            if (c.Movement.ModeId == MovementModeId.Sprint && c.Resources.Stamina.Max > 0f)
                Drain(ref c, in ctx, ref events, ResourceKind.Stamina, ctx.Tables.Tuning.Resource.SprintStaminaPerTick);

            if (c.Action.ActionId != 0 && c.TimeScale.HitStopTicks <= 0 &&
                ctx.Tables.TryGetAction(c.Action.ActionId, out ActionRow row) &&
                row.PerTickCostResource != ResourceKind.None && row.PerTickCost > 0f)
                Drain(ref c, in ctx, ref events, row.PerTickCostResource, row.PerTickCost);

            Regen(ref c.Resources.Health, ctx.Tick);
            Regen(ref c.Resources.Stamina, ctx.Tick);
            Regen(ref c.Resources.Energy, ctx.Tick);
        }

        /// <summary>
        /// Called by ActionSystem when an action starts from input (combo match, entry, fallback), never for Forced
        /// starts: deduct StartCostAmount, set LastSpentTick, start the cooldown. Never refunded.
        /// </summary>
        public static void PayStartCost(ref CharacterState c, in SimContext ctx, in ActionRow action)
        {
            if (action.StartCostResource != ResourceKind.None && action.StartCostAmount > 0f)
            {
                ref ResourcePool p = ref PoolRef(ref c, action.StartCostResource);
                if (!IsNullPool(action.StartCostResource))
                {
                    p.Current -= action.StartCostAmount;
                    if (p.Current < 0f) p.Current = 0f;
                    p.LastSpentTick = ctx.Tick;
                }
            }

            if (action.CooldownSlot > 0 && action.CooldownTicks > 0)
                c.Resources.CooldownTicks[action.CooldownSlot - 1] = action.CooldownTicks;
        }

        /// <summary>
        /// Called by ComboResolver for a transition whose button / intent / conditions matched. Returns true if the
        /// transition may fire. On false, <paramref name="reason"/> (SkippedRequirement, InsufficientResource, OnCooldown),
        /// <paramref name="kind"/>, <paramref name="has"/> and <paramref name="needs"/> feed the diagnostics record. The target
        /// action's start cost and cooldown belong here too.
        /// </summary>
        public static bool MeetsRequirement(in CharacterState c, in SimContext ctx, in TransitionRow tr,
            out SimTransitionReason reason, out ResourceKind kind, out float has, out float needs)
        {
            reason = SimTransitionReason.SkippedRequirement;
            kind = tr.RequirementResource;
            has = 0f;
            needs = tr.RequirementAmount;
            if (tr.RequirementResource != ResourceKind.None)
            {
                has = Pool(in c, tr.RequirementResource);
                if (has < tr.RequirementAmount) return false;
            }

            if (!ctx.Tables.TryGetAction(tr.TargetActionId, out ActionRow target)) return true;

            if (target.CooldownSlot > 0 && c.Resources.CooldownTicks[target.CooldownSlot - 1] > 0)
            {
                reason = SimTransitionReason.OnCooldown;
                kind = ResourceKind.None;
                has = c.Resources.CooldownTicks[target.CooldownSlot - 1];
                needs = 0f;
                return false;
            }

            if (target.StartCostResource != ResourceKind.None && target.StartCostAmount > 0f)
            {
                float pool = Pool(in c, target.StartCostResource);
                if (pool < target.StartCostAmount)
                {
                    reason = SimTransitionReason.InsufficientResource;
                    kind = target.StartCostResource;
                    has = pool;
                    needs = target.StartCostAmount;
                    return false;
                }
            }

            return true;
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

        /// <summary>
        /// Sprint gate (MovementModes): with a stamina pool, entering needs <c>SprintMinStamina</c>, staying needs &gt; 0.
        /// Characters without a stamina pool are not gated.
        /// </summary>
        public static bool CanSprint(in CharacterState c, in SimContext ctx)
        {
            if (c.Resources.Stamina.Max <= 0f) return true;
            return c.Movement.ModeId == MovementModeId.Sprint
                ? c.Resources.Stamina.Current > 0f
                : c.Resources.Stamina.Current >= ctx.Tables.Tuning.Resource.SprintMinStamina;
        }

        private static bool IsNullPool(ResourceKind k) => k != ResourceKind.Health && k != ResourceKind.Stamina && k != ResourceKind.Energy;

        private static ref ResourcePool PoolRef(ref CharacterState c, ResourceKind kind)
        {
            switch (kind)
            {
                case ResourceKind.Health: return ref c.Resources.Health;
                case ResourceKind.Energy: return ref c.Resources.Energy;
                default: return ref c.Resources.Stamina;
            }
        }

        private static void Drain(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events, ResourceKind kind, float amount)
        {
            if (amount <= 0f || IsNullPool(kind)) return;
            ref ResourcePool p = ref PoolRef(ref c, kind);
            if (p.Current <= 0f) return;
            p.Current -= amount;
            p.LastSpentTick = ctx.Tick;
            if (p.Current <= 0f)
            {
                p.Current = 0f;
                SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.ResourceDepleted, c.EntityId, c.Motor.Position,
                    c.Action.ActionId, 0, (int)kind, (int)kind);
                SimEvents.Emit(ref events, in e);
            }
        }

        private static void Regen(ref ResourcePool p, int tick)
        {
            if (p.RegenPerTick <= 0f || p.Current >= p.Max) return;
            if (tick - p.LastSpentTick < p.RegenDelayTicks) return;
            p.Current += p.RegenPerTick;
            if (p.Current > p.Max) p.Current = p.Max;
        }
    }
}
