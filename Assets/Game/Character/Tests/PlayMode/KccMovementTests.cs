using System.Collections.Generic;
using Game.Character.Motor.KCC;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests.PlayMode
{
    /// <summary>
    /// Movement modes (task 05) through the full SimulateWorld pipeline against the real KCC motor.
    /// Scene: a 200×1×200 static floor with its top at y = 0.
    /// </summary>
    public class KccMovementTests
    {
        private readonly List<GameObject> _scene = new List<GameObject>();
        private KccCharacterMotor _motor;
        private KccMotorConfig _config;
        private static readonly MovementTuning T = MovementTuning.Default;

        [SetUp]
        public void SetUp()
        {
            Assert.IsTrue(Application.isPlaying, "KCC tests must run in play mode");
            var floor = new GameObject("Floor") { layer = SimPhysicsLayers.StaticWorld };
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(200f, 1f, 200f);
            _scene.Add(floor);
            KccCharacterMotor.SyncPhysics();
            _config = KccMotorConfig.CreateDefault();
            _motor = new KccCharacterMotor(_config);
        }

        [TearDown]
        public void TearDown()
        {
            _motor.Dispose();
            foreach (GameObject go in _scene) Object.DestroyImmediate(go);
            _scene.Clear();
            Object.DestroyImmediate(_config);
        }

        private SimRunner NewRunner(params Vector3[] spawns)
        {
            var r = new SimRunner(_motor, null, SimConstants.DefaultHistoryTicks, 7);
            foreach (Vector3 p in spawns)
                WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Position = p, Rotation = Quaternion.identity });
            r.SaveSnapshot();
            return r;
        }

        private static int Count(in WorldState w, SimEventType type)
        {
            int n = 0;
            for (int i = 0; i < w.Events.Count; i++)
                if (w.Events.Get(i).Type == type) n++;
            return n;
        }

        private static TickInputs Input(Vector2 move, bool jump = false, bool dodge = false)
        {
            var inputs = new TickInputs();
            ref TickInput i = ref inputs.AtSlot(0);
            i.Move = move;
            i.SetHeld(InputButton.Jump, jump);
            i.SetHeld(InputButton.Dodge, dodge);
            return inputs;
        }

        [Test]
        public void StandingStill_ManyTicks_NoSlidingNoVerticalAccumulation()
        {
            SimRunner r = NewRunner(new Vector3(0f, 0.3f, 0f));
            var none = new TickInputs();
            for (int t = 0; t < 30; t++) r.Step(in none); // fall 0.3 m and settle
            Vector3 settled = r.World.Character(1).Motor.Position;
            Assert.AreEqual(0f, settled.y, 0.02f);

            for (int t = 0; t < 900; t++)
            {
                r.Step(in none);
                ref CharacterState c = ref r.World.Character(1);
                Assert.IsTrue(c.Motor.IsGrounded, $"tick {t}");
                Assert.AreEqual(MovementModeId.Grounded, c.Movement.ModeId);
                Assert.AreEqual(0f, c.Motor.VerticalVelocity, $"tick {t}");
            }

            Vector3 end = r.World.Character(1).Motor.Position;
            Assert.Less(Vector3.Distance(settled, end), 1e-4f, $"slid from {settled} to {end}");
        }

        [Test]
        public void RunJumpLand_OnPlane()
        {
            SimRunner r = NewRunner(new Vector3(0f, 0f, 0f));
            var none = new TickInputs();
            for (int t = 0; t < 10; t++) r.Step(in none);

            TickInputs run = Input(new Vector2(0f, 1f));
            float z0 = r.World.Character(1).Motor.Position.z;
            for (int t = 0; t < 60; t++) r.Step(in run);
            ref CharacterState c = ref r.World.Character(1);
            Assert.AreEqual(T.RunSpeed, c.Motor.BaseVelocity.magnitude, 0.05f, "running at run speed");
            Assert.Greater(c.Motor.Position.z - z0, T.RunSpeed * 0.8f, "covered ~1 s of running");
            Assert.AreEqual(0f, c.Motor.Position.y, 0.02f);
            Assert.IsTrue(c.Motor.IsGrounded);

            // Sprint (hold Dodge past the threshold).
            TickInputs sprint = Input(new Vector2(0f, 1f), dodge: true);
            for (int t = 0; t < 60; t++) r.Step(in sprint);
            Assert.AreEqual(MovementModeId.Sprint, r.World.Character(1).Movement.ModeId);
            Assert.AreEqual(T.SprintSpeed, r.World.Character(1).Motor.BaseVelocity.magnitude, 0.05f);

            // Full jump: Jumped once, apex ≈ JumpHeight, lands with a Landed event and stays grounded.
            TickInputs jump = Input(new Vector2(0f, 1f), jump: true);
            int jumped = 0, landed = 0;
            float apex = 0f;
            for (int t = 0; t < 120; t++)
            {
                r.Step(in jump);
                jumped += Count(in r.World, SimEventType.Jumped);
                landed += Count(in r.World, SimEventType.Landed);
                apex = Mathf.Max(apex, r.World.Character(1).Motor.Position.y);
            }

            Assert.AreEqual(1, jumped);
            Assert.AreEqual(1, landed);
            Assert.AreEqual(T.JumpHeight, apex, 0.08f);
            c = ref r.World.Character(1);
            Assert.IsTrue(c.Motor.IsGrounded);
            Assert.AreEqual(MovementModeId.Grounded, c.Movement.ModeId, "jump held, Dodge released: grounded");
            Assert.AreEqual(0f, c.Motor.Position.y, 0.02f);
            Assert.AreEqual(0f, c.Motor.VerticalVelocity);
        }

        [Test]
        public void VariableJump_TapIsLowerThanHold_WithKcc()
        {
            float Apex(int hold)
            {
                SimRunner r = NewRunner(new Vector3(0f, 0f, 0f));
                var none = new TickInputs();
                for (int t = 0; t < 10; t++) r.Step(in none);
                float apex = 0f;
                for (int t = 0; t < 90; t++)
                {
                    TickInputs i = Input(Vector2.zero, jump: t < hold);
                    r.Step(in i);
                    apex = Mathf.Max(apex, r.World.Character(1).Motor.Position.y);
                }
                _motor.DestroyMotor(1);
                return apex;
            }

            float full = Apex(90);
            float tap = Apex(2);
            Assert.Greater(full, T.JumpHeight - 0.08f);
            Assert.Less(tap, full * 0.5f);
        }

        [Test]
        public void RollbackTorture_TwoCharactersUnderGravityWithInputs_ZeroDivergences()
        {
            SimRunner r = NewRunner(new Vector3(0f, 0f, 0f), new Vector3(1f, 2f, 0.5f));
            var rng = new System.Random(5);
            var inputs = new TickInputs();
            int jumps = 0;
            for (int i = 0; i < 400; i++)
            {
                for (int slot = 0; slot < 2; slot++)
                {
                    ref TickInput ti = ref inputs.AtSlot(slot);
                    if (i % 20 == 0)
                        ti.Move = new Vector2((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f);
                    ti.CameraYawDegrees = i * (slot + 1) * 0.7f;
                    ti.ButtonsHeld = 0;
                    ti.SetHeld(InputButton.Jump, (i + slot * 13) % 50 < 4 + slot * 10);
                    ti.SetHeld(InputButton.Dodge, (i / 60 + slot) % 2 == 1);
                }

                r.Step(in inputs);
                jumps += Count(in r.World, SimEventType.Jumped);
                ulong before = r.Hash();
                int depth = rng.Next(1, 9);
                if (r.Tick - depth < 0) continue;
                Assert.IsTrue(r.RollbackAndReplay(r.Tick - depth));
                Assert.AreEqual(before, r.Hash(), $"divergence after rollback depth {depth} at tick {r.Tick}");
            }

            Assert.Greater(jumps, 6);
        }
    }
}
