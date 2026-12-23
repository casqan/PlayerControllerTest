using System;
using System.Collections.Generic;
using System.Text;
using Game.Character.Sim;

namespace Game.Character.DebugTools
{
    /// <summary>Counts produced by <see cref="IntentAudit"/>.</summary>
    public sealed class IntentAuditResult
    {
        /// <summary>Buffered records (intents that entered the buffer).</summary>
        public int Intents;
        public int Accepted;
        /// <summary>Accepted intents that fired on the first legal tick (allowed + matched).</summary>
        public int FiredFirstLegal;
        /// <summary>Accepted later than the first legal tick. Must be 0.</summary>
        public int FiredLate;
        /// <summary>Accepted on a tick where the cancel category was not allowed or the time scale was 0. Must be 0.</summary>
        public int FiredIllegal;
        public int Replaced;
        public int Expired;
        /// <summary>Intents that vanished without Accepted / Replaced / Expired (or accepts with no intent). Must be 0.</summary>
        public int SilentDrops;
        /// <summary>Intents still buffered when the audit ended (neither an error nor a drop).</summary>
        public int PendingAtEnd;
        /// <summary>Early mash dropped by design (no InputBuffer window open).</summary>
        public int DroppedNoBufferWindow;
        public int RejectedLowerTier;
        /// <summary>Target action ids in firing order (all entities).</summary>
        public readonly List<int> StartedActions = new List<int>();
        public readonly List<string> Problems = new List<string>();

        public bool Clean => FiredLate == 0 && FiredIllegal == 0 && SilentDrops == 0;

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append($"intents {Intents}: accepted {Accepted} (first-legal {FiredFirstLegal}, late {FiredLate}, illegal {FiredIllegal}), ")
                .Append($"replaced {Replaced}, expired {Expired}, silent drops {SilentDrops}, pending at end {PendingAtEnd}; ")
                .Append($"early mash dropped by design {DroppedNoBufferWindow}, rejected lower tier {RejectedLowerTier}");
            foreach (string p in Problems) sb.Append("\n  ! ").Append(p);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Replay audit of the input buffer (M2 done criterion "buffered input fires on the first legal tick"). Collects the
    /// sim's diagnostics while a scripted input sequence runs through a <see cref="SimRunner"/>, then checks every
    /// Buffered record ends in exactly one of Accepted / Replaced / Expired, and that every Accepted intent fired on
    /// the first tick &gt;= creation where time ran (DeltaFx &gt; 0), its category was allowed (computed independently
    /// from the pre-tick snapshot with <see cref="ActionSystem.AllowedCancelMask"/>) and a transition matched.
    /// </summary>
    public sealed class IntentAudit : ISimDiagnosticsSink
    {
        public readonly List<SimTransitionRecord> Records = new List<SimTransitionRecord>();

        public void Transition(in SimTransitionRecord record) => Records.Add(record);

        /// <summary>Install the sink on <paramref name="runner"/>, step <paramref name="ticks"/> ticks with the given inputs and analyze.</summary>
        public static IntentAuditResult Run(SimRunner runner, int ticks, Func<int, TickInputs> inputsForTick,
            Action<int> afterTick = null)
        {
            var audit = new IntentAudit();
            ISimDiagnosticsSink previous = runner.Diagnostics;
            runner.Diagnostics = audit;
            int from = runner.Tick;
            try
            {
                for (int i = 0; i < ticks; i++)
                {
                    int tick = runner.Tick;
                    TickInputs inputs = inputsForTick(tick);
                    runner.Step(in inputs);
                    afterTick?.Invoke(tick);
                }
            }
            finally
            {
                runner.Diagnostics = previous;
            }

            return audit.Analyze(runner, from);
        }

        private struct Open
        {
            public int Created;
            public uint Button;
        }

        /// <summary>Analyze the collected records against the runner's snapshot ring (must still cover the audited ticks).</summary>
        public IntentAuditResult Analyze(SimRunner runner, int fromTick)
        {
            var r = new IntentAuditResult();
            var open = new Dictionary<int, Open>();
            SimTables tables = runner.Tables;

            foreach (SimTransitionRecord rec in Records)
            {
                if (rec.Subject != SimTransitionSubject.Buffer && rec.Subject != SimTransitionSubject.Action) continue;
                int e = rec.EntityId;
                switch (rec.Reason)
                {
                    case SimTransitionReason.Buffered:
                        r.Intents++;
                        if (open.ContainsKey(e))
                        {
                            r.SilentDrops++;
                            r.Problems.Add($"t{rec.Tick} e{e}: new intent buffered while another was still open (no Replaced)");
                        }

                        open[e] = new Open { Created = rec.Tick, Button = rec.Button };
                        break;
                    case SimTransitionReason.Replaced:
                        r.Replaced++;
                        if (!Close(open, e, rec.Tick, runner, r, "replaced")) { }
                        break;
                    case SimTransitionReason.Expired:
                        r.Expired++;
                        Close(open, e, rec.Tick, runner, r, "expired");
                        break;
                    case SimTransitionReason.DroppedNoBufferWindow: r.DroppedNoBufferWindow++; break;
                    case SimTransitionReason.RejectedLowerTier: r.RejectedLowerTier++; break;
                    case SimTransitionReason.AcceptedTransition:
                    case SimTransitionReason.AcceptedFallback:
                    case SimTransitionReason.AcceptedEntry:
                        r.Accepted++;
                        r.StartedActions.Add(rec.TargetActionId);
                        if (!open.TryGetValue(e, out Open o))
                        {
                            r.SilentDrops++;
                            r.Problems.Add($"t{rec.Tick} e{e}: action accepted with no buffered intent");
                            break;
                        }

                        if (Close(open, e, rec.Tick, runner, r, "accepted"))
                            CheckFirstLegal(runner, tables, e, o, rec.Tick, r);
                        break;
                }
            }

            foreach (KeyValuePair<int, Open> kv in open)
            {
                ref readonly WorldState w = ref runner.Snapshots.Get(runner.Tick);
                CharacterState c = w.GetCharacter(kv.Key);
                if (c.Buffer.HasIntent && c.Buffer.CreatedTick == kv.Value.Created) r.PendingAtEnd++;
                else
                {
                    r.SilentDrops++;
                    r.Problems.Add($"e{kv.Key}: intent created t{kv.Value.Created} vanished without a record");
                }
            }

            return r;
        }

        /// <summary>Remove the open intent; verifies the buffer held it on every pre-tick state until the close tick.</summary>
        private static bool Close(Dictionary<int, Open> open, int entity, int tick, SimRunner runner, IntentAuditResult r,
            string how)
        {
            if (!open.TryGetValue(entity, out Open o))
            {
                r.SilentDrops++;
                r.Problems.Add($"t{tick} e{entity}: {how} with no buffered intent");
                return false;
            }

            open.Remove(entity);
            for (int t = o.Created + 1; t <= tick; t++)
            {
                if (!runner.Snapshots.Contains(t)) continue;
                CharacterState c = runner.Snapshots.Get(t).GetCharacter(entity);
                if (c.Buffer.HasIntent) continue;
                r.SilentDrops++;
                r.Problems.Add($"e{entity}: intent created t{o.Created} was gone from the buffer at t{t} before it was {how}");
                return false;
            }

            return true;
        }

        private void CheckFirstLegal(SimRunner runner, SimTables tables, int entity, Open o, int fireTick,
            IntentAuditResult r)
        {
            CancelCategory cat = ActionInput.CategoryOf(InputButtons.FromBitIndex(BitIndex(o.Button)));
            bool late = false;
            for (int t = o.Created; t <= fireTick; t++)
            {
                if (!runner.Snapshots.Contains(t)) continue; // outside the history window: cannot verify
                CharacterState s = runner.Snapshots.Get(t).GetCharacter(entity);
                bool legal = IsLegal(s, tables, cat);
                if (t == fireTick)
                {
                    if (legal) { if (!late) r.FiredFirstLegal++; }
                    else
                    {
                        r.FiredIllegal++;
                        r.Problems.Add($"t{t} e{entity}: intent (created t{o.Created}) fired on an illegal tick (not allowed or frozen)");
                    }

                    return;
                }

                if (legal && !HasNoMatch(entity, t))
                {
                    late = true;
                    r.FiredLate++;
                    r.Problems.Add($"e{entity}: intent created t{o.Created} was legal and matching at t{t} but fired at t{fireTick}");
                    return;
                }
            }
        }

        private bool HasNoMatch(int entity, int tick)
        {
            foreach (SimTransitionRecord rec in Records)
                if (rec.Tick == tick && rec.EntityId == entity && rec.Reason == SimTransitionReason.NoMatch)
                    return true;
            return false;
        }

        /// <summary>Time runs this tick and the intent's category may fire (pre-tick state <paramref name="pre"/>).</summary>
        private static bool IsLegal(CharacterState pre, SimTables tables, CancelCategory cat)
        {
            TimeScaleState ts = pre.TimeScale;
            TimeScaleMath.Step(ref ts);
            int delta = ts.DeltaFx;
            if (delta <= 0) return false;
            if (pre.Action.ActionId == 0) return true;
            if (!tables.TryGetAction(pre.Action.ActionId, out ActionRow row)) return true;
            ActionState a = pre.Action;
            a.PrevElapsedTicksFx = a.ElapsedTicksFx;
            a.ElapsedTicksFx += delta;
            int cur = a.ElapsedTicksFx >> 16;
            if (cur >= row.LengthTicks) return true; // ended: everything allowed
            ActionSystem.CrossedRange(in a, out int lo, out int hi);
            ushort allowed = ActionSystem.AllowedCancelMask(in pre, in row, tables.Windows(in row), in tables.Tuning.Action, lo, hi);
            return (allowed & (ushort)cat) != 0;
        }

        private static int BitIndex(uint button)
        {
            for (int i = 0; i < 32; i++)
                if ((button >> i) == 1u) return i;
            return 0;
        }
    }
}
