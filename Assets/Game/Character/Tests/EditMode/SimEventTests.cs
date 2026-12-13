using System.Collections.Generic;
using Game.Character.Presentation;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests
{
    public class SimEventTests
    {
        private sealed class RecordingListener : ISimEventListener
        {
            public readonly List<SimEvent> Fired = new List<SimEvent>();
            public readonly List<SimEvent> Cancelled = new List<SimEvent>();

            public void OnSimEvent(in SimEvent e) => Fired.Add(e);
            public void OnSimEventCancelled(in SimEvent e) => Cancelled.Add(e);

            public void Reset()
            {
                Fired.Clear();
                Cancelled.Clear();
            }
        }

        private static SimEventBuffer[] NewBuffer() => new SimEventBuffer[1];

        /// <summary>Deterministic stand-in for sim systems: what tick <paramref name="tick"/> emits for an entity.</summary>
        private static void EmitTick(ref SimEventBuffer b, int tick, bool landed)
        {
            SimEvents.Clear(ref b);
            SimEvents.Emit(ref b, SimEvents.Create(tick, SimEventType.Jumped, 1, new Vector3(tick, 0, 0)));
            if (landed) SimEvents.Emit(ref b, SimEvents.Create(tick, SimEventType.Landed, 2, Vector3.zero));
        }

        // ---------------- EventId ----------------

        [Test]
        public void EventId_IsDeterministic_AndNonZero()
        {
            uint a = SimEvents.ComputeEventId(3, 120, SimEventType.Landed, 42, 2, 7);
            uint b = SimEvents.ComputeEventId(3, 120, SimEventType.Landed, 42, 2, 7);
            Assert.AreEqual(a, b);
            Assert.AreNotEqual(0u, a);
            Assert.AreNotEqual(0u, SimEvents.ComputeEventId(0, 0, SimEventType.None, 0, 0));
        }

        [Test]
        public void EventId_DependsOnEveryContentField()
        {
            uint baseId = SimEvents.ComputeEventId(3, 120, SimEventType.Landed, 42, 2, 7);
            var variants = new[]
            {
                SimEvents.ComputeEventId(4, 120, SimEventType.Landed, 42, 2, 7),
                SimEvents.ComputeEventId(3, 121, SimEventType.Landed, 42, 2, 7),
                SimEvents.ComputeEventId(3, 120, SimEventType.Jumped, 42, 2, 7),
                SimEvents.ComputeEventId(3, 120, SimEventType.Landed, 43, 2, 7),
                SimEvents.ComputeEventId(3, 120, SimEventType.Landed, 42, 3, 7),
                SimEvents.ComputeEventId(3, 120, SimEventType.Landed, 42, 2, 8),
            };
            var all = new HashSet<uint> { baseId };
            foreach (uint v in variants) Assert.IsTrue(all.Add(v), "EventId collided for a different content key");
        }

        [Test]
        public void EventId_DoesNotDependOnPayloadOrEmissionOrder()
        {
            SimEvent a = SimEvents.Create(10, SimEventType.Landed, 1, new Vector3(1, 2, 3), param0: 5);
            SimEvent b = SimEvents.Create(10, SimEventType.Landed, 1, new Vector3(9, 9, 9), param0: 6);
            Assert.AreEqual(a.EventId, b.EventId);

            SimEventBuffer[] x = NewBuffer(), y = NewBuffer();
            SimEvent j = SimEvents.Create(10, SimEventType.Jumped, 2, Vector3.zero);
            SimEvents.Emit(ref x[0], a);
            SimEvents.Emit(ref x[0], j);
            SimEvents.Emit(ref y[0], j);
            SimEvents.Emit(ref y[0], a);
            Assert.AreEqual(x[0].Get(0).EventId, y[0].Get(1).EventId);
            Assert.AreEqual(x[0].Get(1).EventId, y[0].Get(0).EventId);
        }

        [Test]
        public void Create_FillsFields_AndFloatParamsRoundTrip()
        {
            SimEvent e = SimEvents.Create(7, SimEventType.Landed, 5, new Vector3(1, 2, 3), sourceActionId: 9, windowIndex: 4);
            e.ParamF0 = 12.5f;
            e.Param1 = 33;
            Assert.AreEqual(7, e.Tick);
            Assert.AreEqual(SimEventType.Landed, e.Type);
            Assert.AreEqual(5, e.EntityId);
            Assert.AreEqual(9, e.SourceActionId);
            Assert.AreEqual(4, e.WindowIndex);
            Assert.AreEqual(12.5f, e.ParamF0);
            Assert.AreEqual(33, e.Param1);
            Assert.AreEqual(SimEvents.ComputeEventId(5, 7, SimEventType.Landed, 9, 4), e.EventId);
        }

        // ---------------- Emission ----------------

        [Test]
        public void Emit_IntoWorld_UsesWorldTick_AndDropsDuplicates()
        {
            WorldState[] w = TestWorlds.NewWorld();
            w[0].Tick = 33;
            Assert.AreEqual(EmitResult.Emitted, SimEvents.Emit(ref w[0], SimEventType.Jumped, 1, Vector3.up));
            Assert.AreEqual(EmitResult.Duplicate, SimEvents.Emit(ref w[0], SimEventType.Jumped, 1, Vector3.down));
            Assert.AreEqual(EmitResult.Emitted, SimEvents.Emit(ref w[0], SimEventType.Jumped, 2, Vector3.up));

            Assert.AreEqual(2, w[0].Events.Count);
            Assert.AreEqual(1, w[0].Events.Duplicates);
            Assert.AreEqual(33, w[0].EventAt(0).Tick);
            Assert.AreEqual(Vector3.up, w[0].EventAt(0).Position, "first emit wins");
        }

        [Test]
        public void Emit_Overflow_IsCountedAndDeterministic()
        {
            SimEventBuffer[] a = NewBuffer(), b = NewBuffer();
            for (int run = 0; run < 2; run++)
            {
                ref SimEventBuffer buf = ref (run == 0 ? ref a[0] : ref b[0]);
                for (int i = 0; i < SimEventBuffer.Capacity + 5; i++)
                {
                    EmitResult r = SimEvents.Emit(ref buf, SimEvents.Create(1, SimEventType.Jumped, i + 1, Vector3.zero));
                    Assert.AreEqual(i < SimEventBuffer.Capacity ? EmitResult.Emitted : EmitResult.Overflow, r);
                }
            }

            Assert.AreEqual(SimEventBuffer.Capacity, a[0].Count);
            Assert.AreEqual(5, a[0].Overflow);
            Assert.AreEqual(StateHash.Of(a[0]), StateHash.Of(b[0]));
        }

        [Test]
        public void ClearEvents_ZeroesBytes_SoHashMatchesFreshBuffer()
        {
            SimEventBuffer[] b = NewBuffer(), fresh = NewBuffer();
            EmitTick(ref b[0], 5, landed: true);
            SimEvents.Emit(ref b[0], SimEvents.Create(5, SimEventType.Jumped, 1, Vector3.zero)); // duplicate
            SimEvents.Clear(ref b[0]);
            Assert.AreEqual(StateHash.Of(fresh[0]), StateHash.Of(b[0]));
        }

        [Test]
        public void SimulateWorld_ClearsEventsAtTickStart_AndSnapshotCarriesTickSet()
        {
            var runner = new SimRunner(new FlatGroundTestMotor(), seed: 1);
            TestWorlds.Populate(ref runner.World, 2, 1);
            runner.SaveSnapshot();
            SimEvents.Emit(ref runner.World, SimEventType.Jumped, 1, Vector3.zero); // stale, from "before" the tick
            runner.Step(default);
            Assert.AreEqual(0, runner.World.Events.Count, "events are cleared at the start of each tick");
            Assert.AreEqual(0, runner.Snapshots.Get(runner.Tick).Events.Count);
        }

        // ---------------- Presenter diffing ----------------

        [Test]
        public void Presenter_FirstPresentation_FiresEveryEventOnce()
        {
            var p = new SimEventPresenter(16);
            var l = new RecordingListener();
            p.AddListener(l);
            SimEventBuffer[] b = NewBuffer();
            for (int t = 0; t < 5; t++)
            {
                EmitTick(ref b[0], t, landed: t == 3);
                p.Present(t, in b[0]);
            }

            Assert.AreEqual(6, l.Fired.Count);
            Assert.AreEqual(0, l.Cancelled.Count);
            Assert.AreEqual(4, p.NewestTick);
        }

        [Test]
        public void Presenter_ReplayWithIdenticalEvents_FiresNothing()
        {
            var p = new SimEventPresenter(16);
            var l = new RecordingListener();
            p.AddListener(l);
            SimEventBuffer[] b = NewBuffer();
            for (int t = 0; t < 10; t++)
            {
                EmitTick(ref b[0], t, landed: t % 3 == 0);
                p.Present(t, in b[0]);
            }

            l.Reset();
            // Rollback 6 ticks and replay: the deterministic sim re-emits the same content -> same EventIds.
            for (int t = 4; t < 10; t++)
            {
                EmitTick(ref b[0], t, landed: t % 3 == 0);
                p.Present(t, in b[0]);
            }

            Assert.AreEqual(0, l.Fired.Count, "unchanged events must not re-fire after a replay");
            Assert.AreEqual(0, l.Cancelled.Count);
        }

        [Test]
        public void Presenter_ReplayWithChangedEvent_CancelsOldAndFiresNew()
        {
            var p = new SimEventPresenter(16);
            var l = new RecordingListener();
            p.AddListener(l);
            SimEventBuffer[] b = NewBuffer();

            // Predicted: entity 2 lands on tick 5.
            for (int t = 0; t < 8; t++)
            {
                EmitTick(ref b[0], t, landed: t == 5);
                p.Present(t, in b[0]);
            }

            uint predictedLanding = SimEvents.ComputeEventId(2, 5, SimEventType.Landed, 0, 0);
            Assert.IsTrue(p.HasEvent(5, predictedLanding));
            l.Reset();

            // Corrected: entity 2 actually lands on tick 6.
            for (int t = 3; t < 8; t++)
            {
                EmitTick(ref b[0], t, landed: t == 6);
                p.Present(t, in b[0]);
            }

            Assert.AreEqual(1, l.Cancelled.Count);
            Assert.AreEqual(predictedLanding, l.Cancelled[0].EventId);
            Assert.AreEqual(5, l.Cancelled[0].Tick);
            Assert.AreEqual(1, l.Fired.Count);
            Assert.AreEqual(SimEventType.Landed, l.Fired[0].Type);
            Assert.AreEqual(6, l.Fired[0].Tick);
            Assert.IsFalse(p.HasEvent(5, predictedLanding));
        }

        [Test]
        public void Presenter_EmptyReplayedTick_CancelsVanishedEvents()
        {
            var p = new SimEventPresenter(8);
            var l = new RecordingListener();
            p.AddListener(l);
            SimEventBuffer[] b = NewBuffer();
            EmitTick(ref b[0], 2, landed: true);
            p.Present(2, in b[0]);
            l.Reset();

            SimEvents.Clear(ref b[0]);
            p.Present(2, in b[0]);
            Assert.AreEqual(2, l.Cancelled.Count);
            Assert.AreEqual(0, l.Fired.Count);
        }

        [Test]
        public void Presenter_IgnoresTicksOlderThanWindow()
        {
            var p = new SimEventPresenter(4);
            var l = new RecordingListener();
            p.AddListener(l);
            SimEventBuffer[] b = NewBuffer();
            for (int t = 0; t < 10; t++)
            {
                EmitTick(ref b[0], t, landed: false);
                p.Present(t, in b[0]);
            }

            l.Reset();
            EmitTick(ref b[0], 5, landed: true); // tick 5 <= newest(9) - 4: outside the window
            p.Present(5, in b[0]);
            Assert.AreEqual(0, l.Fired.Count + l.Cancelled.Count);

            EmitTick(ref b[0], 6, landed: true); // inside the window: only the new Landed fires
            p.Present(6, in b[0]);
            Assert.AreEqual(1, l.Fired.Count);
            Assert.AreEqual(SimEventType.Landed, l.Fired[0].Type);
        }

        [Test]
        public void Presenter_WithSimRunner_RollbackReplayFiresNothingNew()
        {
            var runner = new SimRunner(new FlatGroundTestMotor(), seed: 7);
            TestWorlds.Populate(ref runner.World, 3, 7);
            runner.SaveSnapshot();
            var p = new SimEventPresenter();
            var l = new RecordingListener();
            p.AddListener(l);

            for (int i = 0; i < 20; i++)
            {
                runner.Step(default);
                p.Present(in runner.World);
            }

            Assert.AreEqual(19, p.NewestTick);
            l.Reset();
            int present = runner.Tick;
            Assert.IsTrue(runner.RollbackAndReplay(present - 8));
            p.PresentReplay(runner.Snapshots, present - 8, present);
            Assert.AreEqual(0, l.Fired.Count + l.Cancelled.Count);
        }
    }
}
