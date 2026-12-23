namespace Game.Character.Sim
{
    // TASK 03 (Reactions + hit-stop) owns this file. Task 01 created the stub and wired the call site.
    /// <summary>
    /// Hit-stop bookkeeping at the head of phase 5 (Design/08), per entity, before the action system steps the time scale.
    /// NOTE (contract change): <see cref="TimeScaleMath.Step"/> already counts <see cref="TimeScaleState.HitStopTicks"/>
    /// down once per world tick (effective scale is computed before the decrement, so N ticks freeze exactly N ticks).
    /// Do NOT decrement here again. A character is frozen on a tick iff <c>TimeScale.DeltaFx == 0</c> after phase 5.
    /// </summary>
    public static class HitStopSystem
    {
        public static void Tick(ref CharacterState c, in SimContext ctx)
        {
            // TASK 03: nothing to do unless hit-stop needs per-tick side effects.
        }
    }
}
