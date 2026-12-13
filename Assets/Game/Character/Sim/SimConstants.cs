namespace Game.Character.Sim
{
    /// <summary>
    /// Fixed simulation timing. All gameplay timing is expressed in ticks at this rate (AGENTS.md rule 1).
    /// </summary>
    public static class SimConstants
    {
        public const int TicksPerSecond = 60;
        public const float FixedDt = 1f / TicksPerSecond;
    }
}
