namespace Game.Character.Sim
{
    // TASK 02 (Hit detection) owns this file (and HitRegistry*.cs). Task 01 created the stub and wired the call sites.
    public static class HitDetectionSystem
    {
        /// <summary>Phase 11: swept hitboxes -> registry -> world queue (PendingHit, ascending target id per attacker).</summary>
        public static void Run(ref WorldState world, in SimContext ctx)
        {
            // TASK 02
        }

        /// <summary>
        /// Called by ActionSystem when a Hitbox window's start tick is crossed (action start tick 0 included): reset
        /// <see cref="CharacterState.Hits"/> (Count = 0, WindowActionId / WindowIndex / WindowOpenTick set).
        /// </summary>
        public static void OnHitboxOpen(ref CharacterState c, in SimContext ctx, int windowIndex, in ActionWindowRow window)
        {
            // TASK 02
        }
    }
}
