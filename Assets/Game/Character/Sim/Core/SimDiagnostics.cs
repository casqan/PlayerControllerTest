namespace Game.Character.Sim
{
    /// <summary>What a <see cref="SimTransitionRecord"/> is about.</summary>
    public enum SimTransitionSubject : byte
    {
        None = 0,
        /// <summary>Movement-mode change (From → To).</summary>
        MovementMode = 1,
        Jump = 2,
        JumpCut = 3,
        Sprint = 4,
        /// <summary>Input buffer decision (M2, Design/04).</summary>
        Buffer = 5,
        /// <summary>Action / combo-graph decision (M2, Design/04, 05).</summary>
        Action = 6,
        /// <summary>Hit pipeline decision (M3, Design/06, 07): generation, pre-checks, poise, impulses.</summary>
        Hit = 7,
        /// <summary>Resource pool decision (M3, Design/10): costs, cooldowns, drains.</summary>
        Resource = 8,
    }

    public enum SimTransitionOutcome : byte
    {
        Accepted = 0,
        Rejected = 1,
    }

    /// <summary>Why a transition was accepted / rejected. <see cref="SimTransitionRecord.A"/>/<c>B</c> carry the numbers.</summary>
    public enum SimTransitionReason : byte
    {
        None = 0,
        // movement mode
        Landed = 1,            // A = airborne ticks
        LostGround = 2,
        Jumped = 3,
        // jump
        GroundJump = 10,
        CoyoteJump = 11,       // A = ticks since leaving ground, B = coyote ticks
        NotGrounded = 12,      // A = ticks since leaving ground, B = coyote ticks
        AlreadyJumped = 13,    // A = jump count
        HitStop = 14,
        // jump cut
        JumpReleased = 20,
        CeilingHit = 21,
        // sprint
        DodgeHeld = 30,        // A = hold ticks, B = required
        HoldTooShort = 31,     // A = hold ticks, B = required
        NoMoveInput = 32,
        DodgeReleased = 33,
        SprintNotArmed = 34,   // moveset: Sprint needs a prior ArmsSprint action
        SprintInAction = 35,   // moveset: Sprint not allowed during an action
        // input buffer (Button = intent button)
        Buffered = 50,              // A = IntentType, B = hold ticks
        Replaced = 51,              // A = replaced intent's button bit index, B = IntentType
        RejectedLowerTier = 52,     // A = new tier, B = buffered tier
        DroppedNoBufferWindow = 53, // A = action tick (action = ActionId)
        Expired = 54,               // A = ticks the intent lived (scaled)
        // action / combo graph
        AcceptedTransition = 60,    // A = transition index in the current action's list; ActionId -> TargetActionId
        AcceptedFallback = 61,      // A = entry-table index (current action had no match)
        AcceptedEntry = 62,         // A = entry-table index
        NoCancelWindow = 63,        // A = CancelCategory of the intent, B = action tick
        NoMatch = 64,               // A = number of transitions tried
        SkippedRequirement = 65,    // A = transition index, B = ResourceKind, ValueA = has, ValueB = needs
        SkippedCondition = 66,      // A = transition index, B = SkipCondition
        MoveCancel = 67,            // A = action tick
        Completed = 68,             // A = action tick
        LedgeStop = 70,             // action motion zeroed: no ground ahead (A = action tick)
        TargetContactStop = 71,     // action motion clamped at the target contact distance (A = target id)
        // resources (Subject Resource / Action; ActionId = the action, TargetActionId = the target action)
        InsufficientResource = 80,  // A = transition index (-1 = none), B = ResourceKind, ValueA = has, ValueB = needs
        OnCooldown = 81,            // A = cooldown slot (1-based), B = ticks remaining
        // hits (Subject Hit; EntityId = victim, A = attacker id, B = detail)
        HitRegistryFull = 90,       // EntityId = attacker, A = target id, B = registry capacity
        HitIgnoredInvulnerable = 91, // A = attacker id, B = 1 if by InvulnUntilTick, 0 if by an Invulnerable window
        HitIgnoredByPvP = 92,       // A = attacker id, B = 1 friendly fire, 2 dead target, 3 other
        PoiseAbsorbed = 93,         // A = attacker id, B = effective poise remaining (rounded), ValueA = damage
        PendingImpulseDeferred = 94, // A = attacker id, B = hit-stop ticks remaining, ValueA = impulse magnitude
    }

    /// <summary>Which condition of a button-matching transition failed (<see cref="SimTransitionReason.SkippedCondition"/> B).</summary>
    public enum SkipCondition : byte
    {
        None = 0,
        HoldTicks = 1,
        Direction = 2,
        Ground = 3,
        Timing = 4,
        Flags = 5,
        Buttons = 6,
        ComboMemory = 7,
    }

    /// <summary>
    /// One accepted / rejected transition attempt, reported to an <see cref="ISimDiagnosticsSink"/> for the debug
    /// overlay's transition log (AGENTS.md: "log every accepted or rejected transition with a reason"). Plain value, no
    /// strings: formatting happens in the sink, outside the sim.
    /// </summary>
    public struct SimTransitionRecord
    {
        public int Tick;
        public int EntityId;
        public SimTransitionSubject Subject;
        public SimTransitionOutcome Outcome;
        public SimTransitionReason Reason;
        public MovementModeId From;
        public MovementModeId To;
        public int A;
        public int B;
        /// <summary>Action / Buffer subjects: the current action (0 = locomotion).</summary>
        public int ActionId;
        /// <summary>Action subject: the transition's target action.</summary>
        public int TargetActionId;
        /// <summary>Buffer / Action subjects: the intent's <see cref="InputButton"/> bit (0 = none).</summary>
        public uint Button;
        /// <summary>Numeric detail for requirement skips (has / needs).</summary>
        public float ValueA;
        public float ValueB;

        public static SimTransitionRecord Make(int tick, int entityId, SimTransitionSubject subject,
            SimTransitionOutcome outcome, SimTransitionReason reason, int a = 0, int b = 0,
            MovementModeId from = MovementModeId.None, MovementModeId to = MovementModeId.None) =>
            new SimTransitionRecord
            {
                Tick = tick, EntityId = entityId, Subject = subject, Outcome = outcome, Reason = reason, A = a, B = b,
                From = from, To = to,
            };
    }

    /// <summary>
    /// Write-only diagnostic hook for the sim (debug overlay transition log). Set from outside through
    /// <see cref="SimContext.Diagnostics"/> / <see cref="SimRunner.Diagnostics"/>; sim code calls it only when non-null.
    /// <para><b>Determinism safety:</b> the sim never reads anything back from the sink, never branches on its presence
    /// except to skip building the record, and the sink keeps its data outside <see cref="WorldState"/>. Results are
    /// therefore identical with or without a sink (covered by tests). <see cref="SimRunner"/> passes the sink only for
    /// live ticks, never for rollback replays, so a replay does not log a transition twice. Implementations must not
    /// throw and should not allocate per call.</para>
    /// </summary>
    public interface ISimDiagnosticsSink
    {
        void Transition(in SimTransitionRecord record);
    }
}
