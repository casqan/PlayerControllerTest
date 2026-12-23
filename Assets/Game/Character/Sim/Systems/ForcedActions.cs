using System;

namespace Game.Character.Sim
{
    /// <summary>Starting Forced-tier actions (reactions, get-up, death) from the sim.</summary>
    public static class ForcedActions
    {
        /// <summary>
        /// Start <paramref name="actionId"/> as a Forced action: ignores the buffer and the cancel mask, pays no cost.
        /// Refused (false) only by an open <c>Invulnerable</c> window or unbroken <c>SuperArmor</c> (effective poise =
        /// <c>Poise.Current</c> + the window's Value, still &gt; 0), except that Death passes
        /// <paramref name="ignoreSuperArmor"/> = true. Also false if the action id is unknown.
        /// </summary>
        public static bool Start(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events, int actionId,
            ActionStartKind kind = ActionStartKind.Forced, bool ignoreSuperArmor = false)
        {
            if (OpenWindow(in c, in ctx, ActionWindowType.Invulnerable, out _)) return false;
            if (!ignoreSuperArmor && OpenWindow(in c, in ctx, ActionWindowType.SuperArmor, out float bonus) &&
                c.Poise.Current + bonus > 0f)
                return false;
            return ActionSystem.StartForcedCore(ref c, in ctx, ref events, actionId, kind);
        }

        /// <summary>
        /// True if a window of <paramref name="type"/> covers the current action tick of <paramref name="c"/>; its
        /// largest <see cref="ActionWindowRow.Value"/> is returned (the SuperArmor poise bonus).
        /// </summary>
        public static bool OpenWindow(in CharacterState c, in SimContext ctx, ActionWindowType type, out float value)
        {
            value = 0f;
            if (c.Action.ActionId == 0 || !ctx.Tables.TryGetAction(c.Action.ActionId, out ActionRow row)) return false;
            ReadOnlySpan<ActionWindowRow> windows = ctx.Tables.Windows(in row);
            int cur = c.Action.ElapsedTicksFx >> 16;
            bool open = false;
            for (int i = 0; i < windows.Length; i++)
            {
                if (windows[i].Type != type || windows[i].Start > cur || windows[i].End < cur) continue;
                if (!open || windows[i].Value > value) value = windows[i].Value;
                open = true;
            }

            return open;
        }
    }
}
