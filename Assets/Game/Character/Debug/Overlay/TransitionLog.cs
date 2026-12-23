using System;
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
                bool actionLike = r.Subject == SimTransitionSubject.Buffer || r.Subject == SimTransitionSubject.Action ||
                                  r.Subject == SimTransitionSubject.Hit || r.Subject == SimTransitionSubject.Resource;
                if (e.Record.Subject == r.Subject && e.Record.Outcome == r.Outcome && e.Record.Reason == r.Reason &&
                    e.Record.To == r.To && r.Tick - e.Record.Tick <= 1 &&
                    (!actionLike || (e.Record.TargetActionId == r.TargetActionId && e.Record.Button == r.Button &&
                                     e.Record.ActionId == r.ActionId && e.Record.A == r.A)))
                {
                    e.Record = r;
                    e.Repeats++;
                    return;
                }
                // Movement lines: only the newest entry of this entity may merge. Buffer / action lines interleave
                // (NoMatch, Skipped ... every tick), so they keep scanning.
                if (!actionLike) break;
            }

            _ring[_head] = new Entry { Record = r, FirstTick = r.Tick, Repeats = 1 };
            _head = (_head + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        /// <summary>One line, e.g. "t 812 e1 Sprint rejected: Dodge held 12 &lt; 20 (x12)". Allocates (UI only).</summary>
        public static string Format(in Entry e, Func<int, string> names = null)
        {
            SimTransitionRecord r = e.Record;
            string what = Describe(in r, names);
            string repeat = e.Repeats > 1 ? $" (x{e.Repeats}, since t{e.FirstTick})" : "";
            return $"t{r.Tick,6} e{r.EntityId} {what}{repeat}";
        }

        private static string ButtonName(uint bit) => ((InputButton)bit).ToString();

        /// <summary>"Sword_Light_1 (#12)" when <paramref name="names"/> resolves the id, else "action 12".</summary>
        private static string Act(int id, Func<int, string> names)
        {
            if (id == 0) return "none";
            string n = names?.Invoke(id);
            return string.IsNullOrEmpty(n) ? $"action {id}" : $"{n} (#{id})";
        }

        public static string Describe(in SimTransitionRecord r, Func<int, string> names = null)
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
                case SimTransitionReason.Buffered:
                    return $"Buffered: {ButtonName(r.Button)} {(IntentType)r.A}" + (r.B > 0 ? $" (held {r.B})" : "");
                case SimTransitionReason.Replaced: return $"Replaced buffered intent with {ButtonName(r.Button)} {(IntentType)r.B}";
                case SimTransitionReason.RejectedLowerTier:
                    return $"Rejected: {ButtonName(r.Button)} tier {r.A} < buffered tier {r.B}";
                case SimTransitionReason.DroppedNoBufferWindow:
                    return $"Dropped: {ButtonName(r.Button)} outside an InputBuffer window of {Act(r.ActionId, names)} at tick {r.A}";
                case SimTransitionReason.Expired: return $"Expired: {ButtonName(r.Button)} after {r.A} ticks";
                case SimTransitionReason.AcceptedTransition:
                    return $"Accepted: #{r.A} {Act(r.ActionId, names)} -> {Act(r.TargetActionId, names)} ({ButtonName(r.Button)} at tick {r.B})";
                case SimTransitionReason.AcceptedFallback: return $"Fallback: entry #{r.A} -> {Act(r.TargetActionId, names)}";
                case SimTransitionReason.AcceptedEntry: return $"Entry: #{r.A} -> {Act(r.TargetActionId, names)}";
                case SimTransitionReason.NoCancelWindow:
                    return $"Rejected: no cancel window for {(CancelCategory)r.A} at tick {r.B}";
                case SimTransitionReason.NoMatch:
                    return $"No match for {ButtonName(r.Button)} in {Act(r.ActionId, names)} ({r.A} transitions tried), stays buffered";
                case SimTransitionReason.SkippedRequirement:
                    return $"Skipped: #{r.A} -> {Act(r.TargetActionId, names)} requires {(ResourceKind)r.B} {r.ValueB:0.#} (has {r.ValueA:0.#})";
                case SimTransitionReason.SkippedCondition:
                    return $"Skipped: #{r.A} -> {Act(r.TargetActionId, names)}: {(SkipCondition)r.B} condition failed";
                case SimTransitionReason.MoveCancel: return $"{Act(r.ActionId, names)} ended: move cancel at tick {r.A}";
                case SimTransitionReason.Completed: return $"{Act(r.ActionId, names)} ended: completed at tick {r.A}";
                case SimTransitionReason.SprintNotArmed: return $"Sprint {outcome}: not armed (needs a dodge first)";
                case SimTransitionReason.SprintInAction: return $"Sprint {outcome}: {Act(r.ActionId, names)} running";
                case SimTransitionReason.LedgeStop: return $"Action {r.ActionId} motion stopped at ledge (tick {r.A})";
                case SimTransitionReason.TargetContactStop: return $"Action {r.ActionId} motion stopped at contact with {r.A}";
                case SimTransitionReason.InsufficientResource:
                    return $"Rejected: {Act(r.TargetActionId, names)} needs {(ResourceKind)r.B} {r.ValueB:0.#} (has {r.ValueA:0.#})";
                case SimTransitionReason.OnCooldown:
                    return $"Rejected: {Act(r.TargetActionId, names)} on cooldown (slot {r.A}, {r.B} ticks left)";
                case SimTransitionReason.HitRegistryFull:
                    return $"Hit dropped: registry full ({r.B}), target {r.A} not hit";
                case SimTransitionReason.HitIgnoredInvulnerable:
                    return $"Hit from e{r.A} ignored: invulnerable ({(r.B == 1 ? "grace period" : "Invulnerable window")})";
                case SimTransitionReason.HitIgnoredByPvP:
                    return $"Hit from e{r.A} ignored: {(r.B == 1 ? "friendly fire off" : r.B == 2 ? "target is dead" : "PvP rules")}";
                case SimTransitionReason.PoiseAbsorbed:
                    return $"Hit from e{r.A} absorbed by poise ({r.ValueA:0.#} damage, poise left {r.B})";
                case SimTransitionReason.PendingImpulseDeferred:
                    return $"Impulse {r.ValueA:0.#} from e{r.A} deferred until hit-stop ends ({r.B} ticks left)";
                default: return $"{r.Subject} {outcome}: {r.Reason} ({r.A}, {r.B})";
            }
        }
    }
}
