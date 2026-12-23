namespace Game.Character.Sim
{
    // TASK 05 (Soft separation + sim props) owns this file (and Explosion*.cs). Task 01 created the stub and wired the call sites.
    public static class PropSystem
    {
        /// <summary>Phase 11, after hit detection: props whose DetonateTick has arrived explode (events + radial PendingHits, chain per hop).</summary>
        public static void RunDetonations(ref WorldState world, in SimContext ctx)
        {
            // TASK 05
        }

        /// <summary>Phase 13, after <see cref="ReactionSystem.Run"/>: apply Prop-target queue entries (damage, Detonating); clear destroyed props.</summary>
        public static void Run(ref WorldState world, in SimContext ctx)
        {
            // TASK 05
        }
    }
}
