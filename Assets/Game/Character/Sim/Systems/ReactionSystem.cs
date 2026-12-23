namespace Game.Character.Sim
{
    // TASK 03 (Reactions + hit-stop) owns this file (and Poise*.cs, ForcedAction*.cs). Task 01 created the stub and
    // wired the call sites.
    public static class ReactionSystem
    {
        /// <summary>
        /// Head of phase 8, per entity, before action movement / velocity composition: applies
        /// <see cref="ReactionState.PendingImpulse"/> on the first tick the character is no longer frozen
        /// (<c>TimeScale.DeltaFx &gt; 0</c>; HitStopTicks is already 0 on the last frozen tick, so test DeltaFx).
        /// </summary>
        public static void ApplyPendingImpulse(ref CharacterState c, in SimContext ctx)
        {
            // TASK 03
        }

        /// <summary>
        /// Phase 13: sort the queue by (TargetKind, TargetId, SourceEntityId, SourceSequence), apply Character-target and
        /// HitStopOnly entries, then hit-stop Effects, then wall / ground impacts. Prop-target entries are left to
        /// <see cref="PropSystem.Run"/>. The queue is cleared by WorldSimulation afterwards.
        /// </summary>
        public static void Run(ref WorldState world, in SimContext ctx)
        {
            // TASK 03
        }
    }
}
