namespace Game.Character.Sim
{
    /// <summary>
    /// Fixed simulation timing and world capacities. All gameplay timing is expressed in ticks at this rate (AGENTS.md rule 1).
    /// Capacities are compile-time constants because <see cref="WorldState"/> is one fixed-size blittable block (Design/01).
    /// </summary>
    public static class SimConstants
    {
        public const int TicksPerSecond = 60;
        public const float FixedDt = 1f / TicksPerSecond;

        /// <summary>Character slots. Server budget is 100 combatants per zone (Design/01).</summary>
        public const int MaxCharacters = 128;

        /// <summary>
        /// Bytes reserved per character slot inside <see cref="WorldState"/>. Must be &gt;= sizeof(CharacterState)
        /// (checked by <see cref="SimLayout.Validate"/> and the layout tests). The slack is never written, so it stays zero
        /// and does not affect hashing. Bump it (keep a multiple of 8) when CharacterState outgrows it.
        /// </summary>
        public const int CharacterStride = 1024;

        public const int MaxProjectiles = 256;
        public const int MaxProps = 64;
        public const int MaxPendingHits = 256;
        public const int MaxEventsPerTick = 128;
        public const int MaxCommandsPerTick = 8;

        /// <summary>Default snapshot / input-history ring depth: ~1 s, covers RTT + interpolation + rewind cap (Design/01).</summary>
        public const int DefaultHistoryTicks = 64;

        /// <summary>Gravity in m/s^2 (negative = down). Tunable later via data; used once by velocity composition (Design/03).</summary>
        public const float Gravity = -9.81f * 2f;
    }
}