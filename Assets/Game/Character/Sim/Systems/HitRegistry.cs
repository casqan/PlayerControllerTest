namespace Game.Character.Sim
{
    /// <summary>
    /// Per-Hitbox-window hit registry helpers (M3 task 02, Design/07). The registry lives in
    /// <see cref="CharacterState.Hits"/>: it identifies the open window and remembers which targets it already hit
    /// (characters by entity id, props as <c>-propId</c>) and at which scaled action tick.
    /// </summary>
    public static unsafe class HitRegistryOps
    {
        public static int PropKey(int propId) => -propId;

        /// <summary>Reset for a newly opened window.</summary>
        public static void Open(ref HitRegistry r, int actionId, int windowIndex, int worldTick)
        {
            r.WindowActionId = actionId;
            r.WindowIndex = windowIndex;
            r.WindowOpenTick = worldTick;
            r.Count = 0;
            for (int i = 0; i < HitRegistry.Capacity; i++)
            {
                r.TargetIds[i] = 0;
                r.LastHitActionTicks[i] = 0;
            }
        }

        public static bool IsWindow(in HitRegistry r, int actionId, int windowIndex) =>
            r.WindowActionId == actionId && r.WindowIndex == windowIndex;

        /// <summary>Index of <paramref name="key"/> or -1.</summary>
        public static int Find(in HitRegistry r, int key)
        {
            for (int i = 0; i < r.Count; i++)
                if (r.TargetIds[i] == key) return i;
            return -1;
        }

        /// <summary>Append; false when full.</summary>
        public static bool TryAdd(ref HitRegistry r, int key, int actionTick)
        {
            if (r.Count >= HitRegistry.Capacity) return false;
            r.TargetIds[r.Count] = key;
            r.LastHitActionTicks[r.Count] = actionTick;
            r.Count++;
            return true;
        }
    }
}
