namespace Game.Character.Sim
{
    // TASK 03 (Reactions + hit-stop) owns this file. Task 01 created it; Start already works (no refusal rules yet).
    /// <summary>Starting Forced-tier actions (reactions, get-up, death) from the sim.</summary>
    public static class ForcedActions
    {
        /// <summary>
        /// Start <paramref name="actionId"/> as a Forced action: ignores the buffer and the cancel mask, pays no cost.
        /// Refused (false) only by an open <c>Invulnerable</c> window or unbroken <c>SuperArmor</c>, except that Death
        /// passes <paramref name="ignoreSuperArmor"/> = true. Also false if the action id is unknown.
        /// </summary>
        public static bool Start(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events, int actionId,
            ActionStartKind kind = ActionStartKind.Forced, bool ignoreSuperArmor = false)
        {
            // TASK 03: add the Invulnerable / SuperArmor refusal checks here, then call the shared start path.
            return ActionSystem.StartForcedCore(ref c, in ctx, ref events, actionId, kind);
        }
    }
}
