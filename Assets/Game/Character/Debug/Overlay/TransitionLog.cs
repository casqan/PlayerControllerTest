using Game.Character.Sim;

namespace Game.Character.DebugTools
{
    /// <summary>
    /// Ring of the last <see cref="Capacity"/> transition attempts reported by the sim through
    /// <see cref="ISimDiagnosticsSink"/> (debug overlay "transition log"). Repeats of the same attempt on consecutive
    /// ticks (e.g. "Sprint rejected: Dodge held 12 &lt; 20" every tick while the button is held) collapse into one line
    /// whose numbers and repeat count update. Allocation-free on the write path; lives outside WorldState and is never
    /// read by the sim.
    /// </summary>
    public sealed class TransitionLog : ISimDiagnosticsSink
    {
        public struct Entry
        {
            public SimTransitionRecord Record;
            public int FirstTick;
            public int Repeats;
        }

        public const int Capacity = 64;

        private readonly Entry[] _ring = new Entry[Capacity];
        private int _head; // next write index
        private int _count;

        public int Count => _count;
        public long TotalRecords { get; private set; }

        /// <summary>Entry <paramref name="age"/> steps back from the newest (0 = newest).</summary>
        public ref readonly Entry Recent(int age) => ref _ring[(_head - 1 - age + Capacity * 2) % Capacity];

        public void Clear()
        {
            _head = 0;
            _count = 0;
        }

        public void Transition(in SimTransitionRecord r)
        {
            TotalRecords++;
            // Merge with the newest entry of the same entity if it is the same attempt continuing tick after tick.
            int scan = _count < 8 ? _count : 8;
            for (int age = 0; age < scan; age++)
            {
                int idx = (_head - 1 - age + Capacity * 2) % Capacity;
                ref Entry e = ref _ring[idx];
                if (e.Record.EntityId != r.EntityId) continue;
                if (e.Record.Subject == r.Subject && e.Record.Outcome == r.Outcome && e.Record.Reason == r.Reason &&
                    e.Record.To == r.To && r.Tick - e.Record.Tick <= 1)
                {
                    e.Record = r;
                    e.Repeats++;
                    return;
                }
                break; // only the newest entry of this entity may merge
            }

            _ring[_head] = new Entry { Record = r, FirstTick = r.Tick, Repeats = 1 };
            _head = (_head + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        /// <summary>One line, e.g. "t 812 e1 Sprint rejected: Dodge held 12 &lt; 20 (x12)". Allocates (UI only).</summary>
        public static string Format(in Entry e)
        {
            SimTransitionRecord r = e.Record;
            string what = Describe(in r);
            string repeat = e.Repeats > 1 ? $" (x{e.Repeats}, since t{e.FirstTick})" : "";
            return $"t{r.Tick,6} e{r.EntityId} {what}{repeat}";
        }

        public static string Describe(in SimTransitionRecord r)
        {
            string outcome = r.Outcome == SimTransitionOutcome.Accepted ? "accepted" : "REJECTED";
            switch (r.Reason)
            {
                case SimTransitionReason.Landed: return $"{r.From} -> {r.To}: landed after {r.A} airborne ticks";
                case SimTransitionReason.LostGround: return $"{r.From} -> {r.To}: lost ground";
                case SimTransitionReason.GroundJump: return $"Jump {outcome} from {r.From}";
                case SimTransitionReason.CoyoteJump: return $"Jump {outcome} (coyote {r.A} < {r.B} ticks)";
                case SimTransitionReason.NotGrounded:
                    return $"Jump {outcome}: not grounded ({r.From}, left ground {r.A} ticks ago, coyote {r.B})";
                case SimTransitionReason.AlreadyJumped: return $"Jump {outcome}: already jumped ({r.A})";
                case SimTransitionReason.HitStop: return $"{r.Subject} {outcome}: hit-stop";
                case SimTransitionReason.JumpReleased: return "Jump cut: Jump released while rising";
                case SimTransitionReason.CeilingHit: return "Jump cut: hit ceiling";
                case SimTransitionReason.DodgeHeld: return $"{r.From} -> {r.To}: Dodge held {r.A} >= {r.B}";
                case SimTransitionReason.HoldTooShort: return $"Sprint {outcome}: Dodge held {r.A} < {r.B}";
                case SimTransitionReason.NoMoveInput:
                    return r.Subject == SimTransitionSubject.MovementMode
                        ? $"{r.From} -> {r.To}: no move input"
                        : $"Sprint {outcome}: no move input";
                case SimTransitionReason.DodgeReleased: return $"{r.From} -> {r.To}: Dodge released";
                default: return $"{r.Subject} {outcome}: {r.Reason} ({r.A}, {r.B})";
            }
        }
    }
}
