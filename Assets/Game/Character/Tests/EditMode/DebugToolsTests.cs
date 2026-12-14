using System.Collections.Generic;
using System.IO;
using Game.Character.DebugTools;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests
{
    /// <summary>
    /// M1 task 07 tooling, scene-less: rollback torture harness (incl. that it catches a hidden-state motor), field
    /// diff, input-log record / save / load / replay, history floor, and the diagnostics sink's determinism safety.
    /// </summary>
    public class DebugToolsTests
    {
        /// <summary>Breaks the ICharacterMotor contract on purpose: keeps a per-entity counter outside MotorState.</summary>
        private sealed class HiddenStateMotor : ICharacterMotor
        {
            private readonly FlatGroundTestMotor _inner = new FlatGroundTestMotor();
            private readonly Dictionary<int, int> _calls = new Dictionary<int, int>();

            public void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation,
                float dt, ref MotorHits hits)
            {
                _inner.Move(entityId, ref state, desiredVelocity, desiredRotation, dt, ref hits);
                _calls.TryGetValue(entityId, out int n);
                _calls[entityId] = n + 1;
                state.Position.x += n * 1e-4f; // depends on how often we were called: replays change it
            }
        }

        private sealed class CollectingSink : ISimDiagnosticsSink
        {
            public readonly List<SimTransitionRecord> Records = new List<SimTransitionRecord>();
            public void Transition(in SimTransitionRecord record) => Records.Add(record);
        }

        private static SimRunner NewRunner(ICharacterMotor motor, int characters = 2, ulong seed = 7)
        {
            var r = new SimRunner(motor, null, SimConstants.DefaultHistoryTicks, seed);
            for (int i = 0; i < characters; i++)
            {
                int id = WorldStateOps.AddCharacter(ref r.World,
                    new CharacterSpawn { Position = new Vector3(i * 3f, 0f, 0f), Rotation = Quaternion.identity });
                r.World.Character(id).Motor.IsStableOnGround = 1;
                r.World.Character(id).Motor.FoundAnyGround = 1;
            }
            r.SaveSnapshot();
            return r;
        }

        private static void FillInputs(ref TickInputs inputs, int tick, int characters)
        {
            inputs.Clear();
            for (int i = 0; i < characters; i++)
                inputs.AtSlot(i) = SeededInputScript.Generate(1000UL + (ulong)i, tick);
        }

        [Test]
        public void Torture_FlatMotor_ZeroDivergences()
        {
            SimRunner r = NewRunner(new FlatGroundTestMotor(), 3);
            var torture = new RollbackTorture(r, 42);
            var inputs = new TickInputs[1];
            for (int i = 0; i < 1500; i++)
            {
                FillInputs(ref inputs[0], r.Tick, 3);
                r.Step(in inputs[0]);
                Assert.IsTrue(torture.Step(), torture.LastDivergence?.ToString());
            }
            Assert.AreEqual(0, torture.Divergences);
            Assert.Greater(torture.Rollbacks, 1400);
            Assert.That(torture.ReplayedTicks, Is.InRange(torture.Rollbacks, torture.Rollbacks * 8));
        }

        [Test]
        public void Torture_SameSeed_SameDepthSequence()
        {
            var a = new RollbackTorture(NewRunner(new FlatGroundTestMotor(), 1), 5);
            var b = new RollbackTorture(NewRunner(new FlatGroundTestMotor(), 1), 5);
            // depth is drawn even when the rollback is skipped (history too short at start)
            for (int i = 0; i < 20; i++)
            {
                a.Step();
                b.Step();
                Assert.AreEqual(a.LastDepth, b.LastDepth);
                Assert.That(a.LastDepth, Is.InRange(1, 8));
            }
        }

        [Test]
        public void Torture_HiddenStateMotor_IsDetectedWithFieldDiff()
        {
            SimRunner r = NewRunner(new HiddenStateMotor(), 2);
            var torture = new RollbackTorture(r, 1);
            var inputs = new TickInputs[1];
            for (int i = 0; i < 30; i++)
            {
                FillInputs(ref inputs[0], r.Tick, 2);
                r.Step(in inputs[0]);
                torture.Step();
            }
            Assert.Greater(torture.Divergences, 0);
            DivergenceReport rep = torture.FirstDivergence;
            StringAssert.Contains("Motor.Position.x", rep.Diff);
            StringAssert.Contains("Entity 1", rep.Diff);
            Assert.AreNotEqual(rep.ExpectedHash, rep.ActualHash);
            StringAssert.Contains("1", rep.Entities);
        }

        [Test]
        public void StateDiff_ReportsFieldPaths_AndEmptyForIdentical()
        {
            SimRunner r = NewRunner(new FlatGroundTestMotor(), 2);
            var a = new WorldState[1];
            var b = new WorldState[1];
            a[0] = r.World;
            b[0] = r.World;
            Assert.AreEqual(string.Empty, StateDiff.Describe(in a[0], in b[0]));

            b[0].Character(2).Movement.ModeId = MovementModeId.Sprint;
            b[0].Character(2).Motor.VerticalVelocity = 3f;
            b[0].RngState ^= 1;
            string d = StateDiff.Describe(in a[0], in b[0]);
            StringAssert.Contains("Entity 2", d);
            StringAssert.Contains("Movement.ModeId", d);
            StringAssert.Contains("Sprint", d);
            StringAssert.Contains("Motor.VerticalVelocity", d);
            StringAssert.Contains("World.RngState", d);
            StringAssert.DoesNotContain("Entity 1", d);
        }

        [Test]
        public void HistoryFloor_BlocksRollbackAcrossOutOfTickSpawn()
        {
            SimRunner r = NewRunner(new FlatGroundTestMotor(), 1);
            var inputs = new TickInputs[1];
            for (int i = 0; i < 10; i++) r.Step(in inputs[0]);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Position = Vector3.one, Rotation = Quaternion.identity });
            r.SaveSnapshot();
            Assert.AreEqual(10, r.HistoryFloor);
            for (int i = 0; i < 5; i++) r.Step(in inputs[0]);
            Assert.IsFalse(r.RollbackAndReplay(8), "rollback before the spawn would drop the spawned character");
            Assert.IsTrue(r.RollbackAndReplay(10));
            Assert.IsTrue(r.World.IsCharacterActive(2));
        }

        [Test]
        public void InputLog_RecordSaveLoadReplay_IdenticalHash_AlsoUnderTorture()
        {
            SimRunner live = NewRunner(new FlatGroundTestMotor(), 2);
            var inputs = new TickInputs[1];
            for (int i = 0; i < 25; i++)
            {
                FillInputs(ref inputs[0], live.Tick, 2);
                live.Step(in inputs[0]); // recording starts mid-session
            }

            var rec = new InputLogRecorder(live, 50);
            for (int i = 0; i < 900; i++)
            {
                int tick = live.Tick;
                FillInputs(ref inputs[0], tick, 2);
                live.Step(in inputs[0]);
                rec.Capture(tick);
            }
            InputLog log = rec.Finish();
            Assert.AreEqual(900, log.TickCount);
            Assert.AreEqual(18, log.Checkpoints.Count);

            string path = Path.Combine(Path.GetTempPath(), $"gcil_test_{System.Guid.NewGuid():N}.gcil");
            try
            {
                log.Save(path);
                InputLog loaded = InputLog.Load(path);
                Assert.AreEqual(log.FinalHash, loaded.FinalHash);
                Assert.AreEqual(log.TickCount, loaded.TickCount);

                for (int run = 0; run < 2; run++)
                {
                    InputLogReplayResult res = InputLogReplayer.Replay(loaded, new FlatGroundTestMotor(), SimTables.Empty);
                    Assert.IsTrue(res.Success, res.ToString());
                    Assert.AreEqual(log.FinalHash, res.FinalHash);
                    Assert.AreEqual(18, res.CheckpointsVerified);
                }

                InputLogReplayResult tortured = InputLogReplayer.Replay(loaded, new FlatGroundTestMotor(), SimTables.Empty,
                    torture: true, tortureSeed: 3);
                Assert.IsTrue(tortured.Success, tortured.ToString());
                Assert.Greater(tortured.TortureRollbacks, 800);

                // A tampered input must be caught at the next checkpoint.
                InputLog.Frame f = loaded.Frames[400];
                Assert.Greater(f.Slots.Length, 0, "frame 400 has input (camera yaw is always set)");
                f.Inputs[0].MoveX = (sbyte)(f.Inputs[0].MoveX == 0 ? 100 : -f.Inputs[0].MoveX);
                InputLogReplayResult bad = InputLogReplayer.Replay(loaded, new FlatGroundTestMotor(), SimTables.Empty);
                Assert.IsFalse(bad.Success);
                Assert.That(bad.FirstMismatchTick, Is.InRange(log.StartTick + 401, log.StartTick + 450));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void InputLog_RejectsDifferentTables()
        {
            SimRunner live = NewRunner(new FlatGroundTestMotor(), 1);
            var rec = new InputLogRecorder(live);
            InputLog log = rec.Finish();
            log.TablesContentHash ^= 0xFF;
            InputLogReplayResult res = InputLogReplayer.Replay(log, new FlatGroundTestMotor(), SimTables.Empty);
            Assert.IsFalse(res.Success);
            StringAssert.Contains("content hash", res.Message);
        }

        [Test]
        public void DiagnosticsSink_DoesNotChangeResults_AndReportsReasons()
        {
            SimRunner plain = NewRunner(new FlatGroundTestMotor(), 2);
            SimRunner logged = NewRunner(new FlatGroundTestMotor(), 2);
            var sink = new CollectingSink();
            logged.Diagnostics = sink;
            var inputs = new TickInputs[1];
            for (int i = 0; i < 2000; i++)
            {
                FillInputs(ref inputs[0], plain.Tick, 2);
                plain.Step(in inputs[0]);
                logged.Step(in inputs[0]);
                Assert.AreEqual(plain.Hash(), logged.Hash(), $"tick {i}");
            }

            Assert.IsTrue(sink.Records.Exists(r => r.Reason == SimTransitionReason.HoldTooShort && r.A < r.B));
            Assert.IsTrue(sink.Records.Exists(r => r.Reason == SimTransitionReason.DodgeHeld && r.To == MovementModeId.Sprint));
            Assert.IsTrue(sink.Records.Exists(r => r.Reason == SimTransitionReason.GroundJump));
            Assert.IsTrue(sink.Records.Exists(r => r.Reason == SimTransitionReason.Landed));

            // Replays do not log.
            int before = sink.Records.Count;
            Assert.IsTrue(logged.RollbackAndReplay(logged.Tick - 8));
            Assert.AreEqual(before, sink.Records.Count);
            Assert.AreEqual(plain.Hash(), logged.Hash());
        }

        [Test]
        public void TransitionLog_CollapsesRepeatsPerEntity()
        {
            var log = new TransitionLog();
            for (int t = 0; t < 10; t++)
            {
                log.Transition(SimTransitionRecord.Make(t, 1, SimTransitionSubject.Sprint, SimTransitionOutcome.Rejected,
                    SimTransitionReason.HoldTooShort, t + 1, 20));
                log.Transition(SimTransitionRecord.Make(t, 2, SimTransitionSubject.Sprint, SimTransitionOutcome.Rejected,
                    SimTransitionReason.NoMoveInput, 30, 20));
            }
            Assert.AreEqual(2, log.Count);
            string line = TransitionLog.Format(in log.Recent(1));
            StringAssert.Contains("Sprint REJECTED: Dodge held 10 < 20", line);
            StringAssert.Contains("x10", line);
        }
    }
}
