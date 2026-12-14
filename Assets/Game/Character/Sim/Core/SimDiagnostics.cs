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
