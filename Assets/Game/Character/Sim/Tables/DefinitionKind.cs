namespace Game.Character.Sim
{
    /// <summary>
    /// Kind of an ID-ed data asset (Design/01 "Data IDs and baked data"). Stable IDs share ONE global id space across
    /// all kinds (an id names exactly one asset); the kind only selects the baked table. Values are serialized and
    /// hashed: append only, never renumber.
    /// </summary>
    public enum DefinitionKind : byte
    {
        None = 0,
        Action = 1,
        Moveset = 2,
        Skill = 3,
        Item = 4,
        HitboxSpec = 5,
        Projectile = 6,
        Prop = 7,
        /// <summary>Character archetype (mass, resource maxima, thresholds, reaction set; M3).</summary>
        Archetype = 8,
        /// <summary>Per-archetype reaction table (one row per ReactionTier; M3).</summary>
        ReactionSet = 9,
        /// <summary>Reserved for tests / tooling experiments. Never used by shipped content.</summary>
        Test = 255,
    }

    public static class DefinitionKinds
    {
        /// <summary>Upper bound (exclusive) for indexing per-kind arrays.</summary>
        public const int Count = 256;
    }
}
