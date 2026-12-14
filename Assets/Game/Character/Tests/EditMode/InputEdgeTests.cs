using System;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests
{
    /// <summary>Edges phase (Design/02): press / release / hold derivation, intra-tick taps, Press/Tap/Hold/Release intents.</summary>
    public unsafe class InputEdgeTests
    {
        private const InputButton L = InputButton.LightAttack;
        private const InputButton H = InputButton.HeavyAttack;
        private static readonly InputTuning Tuning = InputTuning.Default;

        // --- Helpers -------------------------------------------------------------------------------------------------

        /// <summary>Raw tick input: held mask plus latched press / release masks.</summary>
        private static TickInput In(InputButton held = 0, InputButton pressed = 0, InputButton released = 0) =>
            new TickInput
            {
                ButtonsHeld = (uint)held,
                ButtonsLatched = (uint)pressed,
                ButtonsReleasedLatched = (uint)released,
            };

        /// <summary>What a latching source produces for "button held from tick a to tick b" (inclusive).</summary>
        private static TickInput HeldInput(InputButton b, int tick, int pressTick, int releaseTick)
        {
            if (tick == pressTick) return In(b, pressed: b);
            if (tick > pressTick && tick < releaseTick) return In(b);
            if (tick == releaseTick) return In(released: b);
            return In();
        }

        private static void Step(ref InputEdgeState s, in TickInput input, in IntentContext ctx) =>
            InputEdgeSystem.Tick(ref s, input, ctx, Tuning);

        private static void Step(ref InputEdgeState s, in TickInput input)
        {
            IntentContext none = IntentContext.None;
            InputEdgeSystem.Tick(ref s, input, none, Tuning);
        }

        private static IntentContext HoldCtx(InputButton b, int threshold)
        {
            var ctx = new IntentContext();
            ctx.SetHold(b, threshold);
            return ctx;
        }

        // --- Edges ---------------------------------------------------------------------------------------------------

        [Test]
        public void Press_IsLatchedAndNotHeldLastTick_OnlyOnce()
        {
            var s = new InputEdgeState();
            Step(ref s, In(L, pressed: L));
            Assert.IsTrue(s.IsPressed(L));
            Assert.IsFalse(s.IsReleased(L));
            Assert.AreEqual((uint)L, s.PressIntents);
            Assert.AreEqual(1, s.GetHoldTicks(L));

            Step(ref s, In(L));
            Assert.IsFalse(s.IsPressed(L), "still held → no new press");
            Assert.AreEqual(0u, s.PressIntents);
            Assert.AreEqual(2, s.GetHoldTicks(L));
        }

        [Test]
        public void HeldWithoutLatch_RisingEdge_StillCountsAsPress()
        {
            var s = new InputEdgeState();
            Step(ref s, In(L));
            Assert.IsTrue(s.IsPressed(L));
        }

        [Test]
        public void Release_HeldLastTick_NotHeldNow()
        {
            var s = new InputEdgeState();
            Step(ref s, In(L, pressed: L));
            Step(ref s, In(L));
            Step(ref s, In(released: L));
            Assert.IsTrue(s.IsReleased(L));
            Assert.IsFalse(s.IsPressed(L));
            Assert.AreEqual(0, s.GetHoldTicks(L));
            Assert.AreEqual(0u, s.ReleaseIntents, "no Release transition in context → no Release intent");

            // Release without a latched release bit (non-latching source) is still a release.
            var t = new InputEdgeState();
            Step(ref t, In(L, pressed: L));
            Step(ref t, In());
            Assert.IsTrue(t.IsReleased(L));
        }

        [Test]
        public void HoldTicks_CountConsecutiveTicks_AndSaturate()
        {
            var s = new InputEdgeState();
            Step(ref s, In(L, pressed: L));
            for (int i = 0; i < 9; i++) Step(ref s, In(L));
            Assert.AreEqual(10, s.GetHoldTicks(L));

            s.HoldTicks[InputButtons.BitIndex(L)] = ushort.MaxValue;
            Step(ref s, In(L));
            Assert.AreEqual(ushort.MaxValue, s.GetHoldTicks(L), "saturating");
        }

        [Test]
        public void IntraTickTap_ProducesPressAndRelease()
        {
            var s = new InputEdgeState();
            Step(ref s, In(0, pressed: L, released: L));
            Assert.IsTrue(s.IsPressed(L));
            Assert.IsTrue(s.IsReleased(L));
            Assert.AreEqual(0, s.GetHoldTicks(L), "never held at a tick");
            Assert.AreEqual((uint)L, s.PressIntents, "no Hold transition → Press intent");

            Step(ref s, In());
            Assert.IsFalse(s.IsPressed(L));
            Assert.IsFalse(s.IsReleased(L));
        }

        [Test]
        public void ReleaseAndRepressWithinOneTick_IsReleaseThenPress()
        {
            var s = new InputEdgeState();
            Step(ref s, In(L, pressed: L));
            Step(ref s, In(L));
            Step(ref s, In(L, pressed: L, released: L));
            Assert.IsTrue(s.IsReleased(L));
            Assert.IsTrue(s.IsPressed(L));
            Assert.AreEqual(1, s.GetHoldTicks(L), "hold counter restarts");
        }

        [Test]
        public void MultipleButtons_SameTick_AllProduceIntents()
        {
            var s = new InputEdgeState();
            Step(ref s, In(L | H | InputButton.Dodge, pressed: L | H | InputButton.Dodge));
            Assert.AreEqual((uint)(L | H | InputButton.Dodge), s.PressIntents);
        }

        // --- Tap / Hold / Release intents --------------------------------------------------------------------------------

        [Test]
        public void HoldContext_ReleasedBeforeThreshold_IsTapAtReleaseTick()
        {
            IntentContext ctx = HoldCtx(H, 20);
            var s = new InputEdgeState();
            Step(ref s, In(H, pressed: H), ctx);
            Assert.IsFalse(s.AnyIntent, "press with Hold transition is deferred");
            Assert.AreEqual((uint)H, s.PendingTapHold);

            for (int t = 1; t < 5; t++)
            {
                Step(ref s, In(H), ctx);
                Assert.IsFalse(s.AnyIntent);
            }

            Step(ref s, In(released: H), ctx);
            Assert.AreEqual((uint)H, s.TapIntents);
            Assert.AreEqual(0u, s.HoldIntents);
            Assert.AreEqual(0u, s.PendingTapHold);
        }

        [Test]
        public void HoldContext_HeldToThreshold_IsHoldAtThatTick_ThenReleaseIsNotTap()
        {
            const int threshold = 20;
            IntentContext ctx = HoldCtx(H, threshold);
            var s = new InputEdgeState();
            int holdTick = -1;
            for (int t = 0; t < 30; t++)
            {
                Step(ref s, HeldInput(H, t, 0, 100), ctx);
                if (s.HoldIntents != 0)
                {
                    Assert.AreEqual(-1, holdTick, "Hold fires once");
                    holdTick = t;
                }
            }

            Assert.AreEqual(threshold - 1, holdTick, "HoldTicks reaches 20 on the 20th held tick (tick 19)");
            Step(ref s, In(released: H), ctx);
            Assert.IsFalse(s.AnyIntent, "release after Hold resolved → no Tap");
        }

        [Test]
        public void HoldContext_IntraTickTap_IsTapImmediately()
        {
            IntentContext ctx = HoldCtx(H, 20);
            var s = new InputEdgeState();
            Step(ref s, In(0, pressed: H, released: H), ctx);
            Assert.AreEqual((uint)H, s.TapIntents);
            Assert.AreEqual(0u, s.PressIntents);
            Assert.AreEqual(0u, s.PendingTapHold);
        }

        [Test]
        public void HoldContext_ThresholdZero_UsesTuningDefault()
        {
            IntentContext ctx = HoldCtx(H, 0);
            var s = new InputEdgeState();
            var tuning = new InputTuning { DefaultHoldThresholdTicks = 3 };
            InputEdgeSystem.Tick(ref s, In(H, pressed: H), ctx, tuning);
            InputEdgeSystem.Tick(ref s, In(H), ctx, tuning);
            Assert.AreEqual(0u, s.HoldIntents);
            InputEdgeSystem.Tick(ref s, In(H), ctx, tuning);
            Assert.AreEqual((uint)H, s.HoldIntents);
        }

        [Test]
        public void HoldContext_ThresholdOne_HoldsOnPressTick()
        {
            IntentContext ctx = HoldCtx(H, 1);
            var s = new InputEdgeState();
            Step(ref s, In(H, pressed: H), ctx);
            Assert.AreEqual((uint)H, s.HoldIntents);
            Assert.AreEqual(0u, s.PendingTapHold);
        }

        [Test]
        public void PendingThreshold_IsCapturedAtPress_ContextChangeDoesNotAffectIt()
        {
            var s = new InputEdgeState();
            Step(ref s, In(H, pressed: H), HoldCtx(H, 5));
            // Context loses the Hold transition (e.g. the action ended): pending press still resolves with 5.
            for (int t = 1; t < 4; t++) Step(ref s, In(H));
            Assert.AreEqual(0u, s.HoldIntents);
            Step(ref s, In(H));
            Assert.AreEqual((uint)H, s.HoldIntents);
        }

        [Test]
        public void ReleaseContext_ProducesReleaseIntent()
        {
            var ctx = new IntentContext();
            ctx.SetRelease(H);
            var s = new InputEdgeState();
            Step(ref s, In(H, pressed: H), ctx);
            Assert.AreEqual((uint)H, s.PressIntents);
            Step(ref s, In(released: H), ctx);
            Assert.AreEqual((uint)H, s.ReleaseIntents);

            Step(ref s, In(0, pressed: H, released: H), ctx);
            Assert.AreEqual((uint)H, s.PressIntents, "intra-tick tap: Press …");
            Assert.AreEqual((uint)H, s.ReleaseIntents, "… and Release");
        }

        [Test]
        public void IntentContext_SetHold_RejectsMultiBitButtons()
        {
            var ctx = new IntentContext();
            Assert.Throws<ArgumentException>(() => ctx.SetHold(L | H, 5));
        }

        [Test]
        public void StateIsCanonical_AfterResolution()
        {
            // Pending thresholds are cleared once nothing is pending, so equal histories hash equal.
            IntentContext ctx = HoldCtx(H, 3);
            var a = new InputEdgeState();
            for (int t = 0; t < 10; t++) Step(ref a, HeldInput(H, t, 0, 5), ctx);
            var b = new InputEdgeState();
            for (int t = 0; t < 10; t++) Step(ref b, In());
            Assert.AreEqual(StateHash.Of(b), StateHash.Of(a));
        }

        // --- Rollback / determinism ---------------------------------------------------------------------------------

        [Test]
        public void HeldAcrossRollbackReplay_YieldsSameIntents()
        {
            const int ticks = 120;
            IntentContext ctx = HoldCtx(H, 20);
            ctx.SetRelease(L);
            var log = new TickInput[ticks];
            for (int t = 0; t < ticks; t++)
            {
                TickInput a = HeldInput(H, t, 10, 50);          // Hold resolves at tick 29
                TickInput b = HeldInput(L, t, 60, 64);          // short press → Press + Release
                TickInput c = t == 70 ? In(0, H, H) : In();     // intra-tick tap → Tap
                TickInput d = HeldInput(H, t, 80, 90);          // released before threshold → Tap at 90
                log[t] = new TickInput
                {
                    ButtonsHeld = a.ButtonsHeld | b.ButtonsHeld | c.ButtonsHeld | d.ButtonsHeld,
                    ButtonsLatched = a.ButtonsLatched | b.ButtonsLatched | c.ButtonsLatched | d.ButtonsLatched,
                    ButtonsReleasedLatched = a.ButtonsReleasedLatched | b.ButtonsReleasedLatched |
                                             c.ButtonsReleasedLatched | d.ButtonsReleasedLatched,
                };
            }

            var snapshots = new InputEdgeState[ticks + 1];
            var reference = new InputEdgeState[ticks];
            var s = new InputEdgeState();
            for (int t = 0; t < ticks; t++)
            {
                snapshots[t] = s;
                Step(ref s, log[t], ctx);
                reference[t] = s;
            }

            Assert.AreEqual((uint)H, reference[29].HoldIntents);
            Assert.AreEqual((uint)L, reference[60].PressIntents);
            Assert.AreEqual((uint)L, reference[64].ReleaseIntents);
            Assert.AreEqual((uint)H, reference[70].TapIntents);
            Assert.AreEqual((uint)H, reference[90].TapIntents);

            // Roll back to every tick inside the long hold (and elsewhere) and replay to the end.
            for (int from = 0; from < ticks; from += 3)
            {
                InputEdgeState r = snapshots[from];
                for (int t = from; t < ticks; t++)
                {
                    Step(ref r, log[t], ctx);
                    Assert.AreEqual(StateHash.Of(reference[t]), StateHash.Of(r), $"replay from {from} diverged at {t}");
                }
            }
        }

        [Test]
        public void SimRunner_EdgesPhase_RollbackTorture_ZeroDivergences()
        {
            const int ticks = 240;
            var rng = new System.Random(5);
            var log = new TickInputs[ticks];
            var held = new uint[4];
            for (int t = 0; t < ticks; t++)
            {
                for (int slot = 0; slot < 4; slot++)
                {
                    // Random-walk held masks with occasional intra-tick taps, latched like a real source.
                    uint prev = held[slot];
                    uint now = prev;
                    if (rng.Next(4) == 0) now ^= 1u << rng.Next(TickInput.ButtonCount);
                    uint tap = rng.Next(10) == 0 ? (1u << rng.Next(TickInput.ButtonCount)) & ~now & ~prev : 0u;
                    ref TickInput i = ref log[t].AtSlot(slot);
                    i.ButtonsHeld = now;
                    i.ButtonsLatched = (now & ~prev) | tap;
                    i.ButtonsReleasedLatched = (prev & ~now) | tap;
                    held[slot] = now;
                }
            }

            var reference = new SimRunner(new FlatGroundTestMotor(), seed: 3);
            var tortured = new SimRunner(new FlatGroundTestMotor(), seed: 3);
            TestWorlds.Populate(ref reference.World, 4, 3);
            TestWorlds.Populate(ref tortured.World, 4, 3);
            reference.SaveSnapshot();
            tortured.SaveSnapshot();

            int presses = 0;
            for (int t = 0; t < ticks; t++)
            {
                reference.Step(in log[t]);
                tortured.Step(in log[t]);
                presses += BitCount(reference.World.Character(1).InputEdges.PressIntents);
                int target = Math.Max(0, tortured.Tick - rng.Next(1, 9));
                Assert.IsTrue(tortured.RollbackAndReplay(target));
                for (int id = 1; id <= 4; id++)
                    Assert.AreEqual(StateHash.Of(reference.World.Character(id).InputEdges),
                        StateHash.Of(tortured.World.Character(id).InputEdges), $"entity {id} edges diverged at {t}");
                Assert.AreEqual(reference.Hash(), tortured.Hash(), $"world diverged at {t}");
            }

            Assert.Greater(presses, 10, "the log should exercise presses");
        }

        [Test]
        public void SimulateWorld_WritesEdgesIntoCharacterState()
        {
            var r = new SimRunner(new FlatGroundTestMotor());
            TestWorlds.Populate(ref r.World, 2);
            r.SaveSnapshot();
            var inputs = new TickInputs();
            inputs.AtSlot(1) = In(InputButton.Jump, pressed: InputButton.Jump);
            r.Step(in inputs);
            Assert.AreEqual(0u, r.World.Character(1).InputEdges.PressIntents);
            Assert.AreEqual((uint)InputButton.Jump, r.World.Character(2).InputEdges.PressIntents);
            Assert.AreEqual((uint)InputButton.Jump, r.World.Character(2).InputEdges.PreviousHeld);
        }

        [Test]
        public void SimTables_TuningIsPartOfContentHash()
        {
            var defs = Array.Empty<DefinitionEntry>();
            var tables = Array.Empty<IBakedTable>();
            SimTuning t = SimTuning.Default;
            ulong h0 = new SimTables(defs, tables, t).ContentHash;
            Assert.AreEqual(SimTables.Empty.ContentHash, h0);
            t.Input.DefaultHoldThresholdTicks = 7;
            var changed = new SimTables(defs, tables, t);
            Assert.AreNotEqual(h0, changed.ContentHash);
            Assert.AreEqual(7, changed.Tuning.Input.DefaultHoldThresholdTicks);
            t.Input.DefaultHoldThresholdTicks = 0;
            Assert.Throws<ArgumentException>(() => new SimTables(defs, tables, t));
        }

        private static int BitCount(uint v)
        {
            int n = 0;
            for (; v != 0; v &= v - 1) n++;
            return n;
        }
    }

    public class QuantizationTests
    {
        [Test]
        public void MoveAxis_RoundTrip_WithinHalfStep_AndExactOnRequantize()
        {
            for (int i = -200; i <= 200; i++)
            {
                float v = i / 200f;
                sbyte q = TickInput.QuantizeAxis(v);
                float d = TickInput.DequantizeAxis(q);
                Assert.AreEqual(v, d, 0.5f / 127f + 1e-6f);
                Assert.AreEqual(q, TickInput.QuantizeAxis(d), "requantizing a dequantized value is exact");
            }

            Assert.AreEqual(127, TickInput.QuantizeAxis(5f));
            Assert.AreEqual(-127, TickInput.QuantizeAxis(-5f));
            Assert.AreEqual(0, TickInput.QuantizeAxis(float.NaN));
            Assert.AreEqual(0, TickInput.QuantizeAxis(0f));
        }

        [Test]
        public void Yaw_RoundTrip_AndWraps()
        {
            const float step = 360f / 65536f;
            for (int i = -720; i <= 720; i++)
            {
                float deg = i * 0.73f;
                ushort q = TickInput.QuantizeYaw(deg);
                float back = TickInput.DequantizeYaw(q);
                float wrapped = ((deg % 360f) + 360f) % 360f;
                float diff = Mathf.Abs(Mathf.DeltaAngle(wrapped, back));
                Assert.LessOrEqual(diff, step * 0.5f + 1e-4f, $"{deg}");
                Assert.AreEqual(q, TickInput.QuantizeYaw(back));
            }

            Assert.AreEqual(0, TickInput.QuantizeYaw(360f));
            Assert.AreEqual(TickInput.QuantizeYaw(-90f), TickInput.QuantizeYaw(270f));
        }

        [Test]
        public void Pitch_RoundTrip_AndClamps()
        {
            const float step = TickInput.MaxPitchDegrees / 32767f;
            for (int i = -90; i <= 90; i++)
            {
                float deg = i * 0.997f;
                short q = TickInput.QuantizePitch(deg);
                Assert.AreEqual(deg, TickInput.DequantizePitch(q), step * 0.5f + 1e-5f);
                Assert.AreEqual(q, TickInput.QuantizePitch(TickInput.DequantizePitch(q)));
            }

            Assert.AreEqual(32767, TickInput.QuantizePitch(120f));
            Assert.AreEqual(-32767, TickInput.QuantizePitch(-120f));
        }

        [Test]
        public void Quantization_IsDeterministic()
        {
            var rng = new System.Random(11);
            for (int i = 0; i < 1000; i++)
            {
                float v = (float)(rng.NextDouble() * 4 - 2);
                float a = (float)(rng.NextDouble() * 1000 - 500);
                Assert.AreEqual(TickInput.QuantizeAxis(v), TickInput.QuantizeAxis(v));
                Assert.AreEqual(TickInput.QuantizeYaw(a), TickInput.QuantizeYaw(a));
                Assert.AreEqual(TickInput.QuantizePitch(a), TickInput.QuantizePitch(a));
            }
        }
    }
}
