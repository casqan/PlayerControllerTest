using System;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests
{
    public class SimulateWorldTests
    {
        private static TickInputs[] RandomInputLog(int ticks, int seed)
        {
            var rng = new System.Random(seed); // test-side only: generates the recorded input log
            var log = new TickInputs[ticks];
            for (int t = 0; t < ticks; t++)
            {
                for (int slot = 0; slot < 4; slot++)
                {
                    ref TickInput i = ref log[t].AtSlot(slot);
                    i.ButtonsHeld = (uint)rng.Next(0, 1 << 17);
                    i.Move = new Vector2((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f);
                    i.CameraYawDegrees = (float)rng.NextDouble() * 360f;
                }
            }
            return log;
        }

        private static SimRunner NewRunner(ICharacterMotor motor)
        {
            var r = new SimRunner(motor, seed: 1234);
            TestWorlds.Populate(ref r.World, 4, 1234);
            r.SaveSnapshot();
            return r;
        }

        [Test]
        public void SimulateWorld_AdvancesTick_AndRequiresMatchingContextTick()
        {
            var w = TestWorlds.NewWorld();
            TestWorlds.Populate(ref w[0]);
            var inputs = new TickInputs[1];
            var motor = new FlatGroundTestMotor();

            WorldSimulation.SimulateWorld(ref w[0], in inputs[0], new SimContext(0, motor, null));
            Assert.AreEqual(1, w[0].Tick);
            Assert.Throws<InvalidOperationException>(() =>
                WorldSimulation.SimulateWorld(ref w[0], in inputs[0], new SimContext(5, motor, null)));
        }

        [Test]
        public void SimulateWorld_MovesAndLands_WithTrivialMotor()
        {
            var r = NewRunner(new FlatGroundTestMotor());
            var inputs = new TickInputs();
            inputs.AtSlot(0).Move = new Vector2(1f, 0f); // camera yaw 0: stick right = +X
            Vector3 start = r.World.Character(1).Motor.Position;
            bool landed = false;
            for (int t = 0; t < 60; t++)
            {
                r.Step(in inputs);
                landed |= r.World.Character(1).MotorHits.Landed != 0;
            }
            ref CharacterState c = ref r.World.Character(1);
            Assert.IsTrue(landed, "character starting at y=1 should land within 1 s");
            Assert.AreEqual(0f, c.Motor.Position.y, 1e-6f);
            Assert.Greater(c.Motor.Position.x, start.x + 0.5f);
            Assert.AreEqual(60, r.Tick);

            // Hit-stopped character (id 4, 5 ticks) is frozen for those ticks but resumes afterwards.
            Assert.AreEqual(0, r.World.Character(4).TimeScale.HitStopTicks);
        }

        [Test]
        public void TwoRuns_SameInputLog_SameHashEveryTick()
        {
            const int ticks = 300;
            TickInputs[] log = RandomInputLog(ticks, 7);
            var a = NewRunner(new FlatGroundTestMotor());
            var b = NewRunner(new FlatGroundTestMotor());
            Assert.AreEqual(a.Hash(), b.Hash());

            for (int t = 0; t < ticks; t++)
            {
                a.Step(in log[t]);
                b.Step(in log[t]);
                Assert.AreEqual(a.Hash(), b.Hash(), $"diverged at tick {t}");
            }
        }

        [Test]
        public void RollbackAndReplay_RandomDepth1To8_ZeroDivergences()
        {
            const int ticks = 200;
            TickInputs[] log = RandomInputLog(ticks, 99);
            var reference = NewRunner(new FlatGroundTestMotor());
            var tortured = NewRunner(new FlatGroundTestMotor());
            var rng = new System.Random(42);

            for (int t = 0; t < ticks; t++)
            {
                reference.Step(in log[t]);
                tortured.Step(in log[t]);

                int depth = rng.Next(1, 9);
                int target = Math.Max(0, tortured.Tick - depth);
                Assert.IsTrue(tortured.RollbackAndReplay(target), $"rollback to {target} failed at tick {t}");
                Assert.AreEqual(reference.Tick, tortured.Tick);
                Assert.AreEqual(reference.Hash(), tortured.Hash(), $"divergence after rollback depth {depth} at tick {t}");
            }
        }

        [Test]
        public void RollbackBeyondHistory_IsRejected()
        {
            var r = new SimRunner(new FlatGroundTestMotor(), historyTicks: 16);
            TestWorlds.Populate(ref r.World);
            r.SaveSnapshot();
            var inputs = new TickInputs();
            for (int t = 0; t < 40; t++) r.Step(in inputs);
            Assert.IsFalse(r.RollbackAndReplay(10));
            Assert.IsTrue(r.RollbackAndReplay(30));
            Assert.AreEqual(40, r.Tick);
        }

        [Test]
        public void Phases_VisitEntitiesInAscendingIdOrder()
        {
            var motor = new RecordingMotor();
            var w = TestWorlds.NewWorld();
            WorldStateOps.AddCharacter(ref w[0], default); // 1
            WorldStateOps.AddCharacter(ref w[0], default); // 2
            WorldStateOps.AddCharacter(ref w[0], default); // 3
            WorldStateOps.AddCharacter(ref w[0], default); // 4
            WorldStateOps.RemoveCharacter(ref w[0], 2);
            WorldStateOps.RemoveCharacter(ref w[0], 1);
            Assert.AreEqual(1, WorldStateOps.AddCharacter(ref w[0], default)); // most recent add reuses lowest slot

            var inputs = new TickInputs[1];
            WorldSimulation.SimulateWorld(ref w[0], in inputs[0], new SimContext(0, motor, null));
            CollectionAssert.AreEqual(new[] { 1, 3, 4 }, motor.Calls);
        }

        [Test]
        public void PerEntityTimeScale_FreezesMotionDuringHitStop()
        {
            var r = NewRunner(new FlatGroundTestMotor());
            var inputs = new TickInputs();
            Vector3 p0 = r.World.Character(4).Motor.Position; // HitStopTicks = 5
            for (int t = 0; t < 5; t++) r.Step(in inputs);
            Assert.AreEqual(p0, r.World.Character(4).Motor.Position);
            r.Step(in inputs);
            Assert.AreNotEqual(p0, r.World.Character(4).Motor.Position);
        }
    }
}
