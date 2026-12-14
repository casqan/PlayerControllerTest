using System;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests
{
    /// <summary>Movement modes, jump, sprint and velocity composition (M1 task 05, Design/03) with scene-less motors.</summary>
    public class MovementTests
    {
        private const float Dt = SimConstants.FixedDt;
        private static readonly MovementTuning T = MovementTuning.Default;

        // ---------------- helpers ----------------

        private static SimRunner NewRunner(ICharacterMotor motor, Vector3 spawn, SimTables tables = null, bool grounded = true)
        {
            var r = new SimRunner(motor, tables, SimConstants.DefaultHistoryTicks, 99);
            int id = WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Position = spawn, Rotation = Quaternion.identity });
            Assert.AreEqual(1, id);
            if (grounded)
            {
                r.World.Character(1).Motor.IsStableOnGround = 1;
                r.World.Character(1).Motor.FoundAnyGround = 1;
            }
            r.SaveSnapshot();
            return r;
        }

        private static ref CharacterState C(SimRunner r) => ref r.World.Character(1);

        private static TickInputs Input(Vector2 move = default, bool jump = false, bool dodge = false, float yaw = 0f)
        {
            var inputs = new TickInputs();
            ref TickInput i = ref inputs.AtSlot(0);
            i.Move = move;
            i.CameraYawDegrees = yaw;
            i.SetHeld(InputButton.Jump, jump);
            i.SetHeld(InputButton.Dodge, dodge);
            return inputs;
        }

        private static int CountEvents(in WorldState w, SimEventType type)
        {
            int n = 0;
            for (int i = 0; i < w.Events.Count; i++)
                if (w.Events.Get(i).Type == type) n++;
            return n;
        }

        private static SimTables TablesWith(MovementTuning movement)
        {
            SimTuning t = SimTuning.Default;
            t.Movement = movement;
            return new SimTables(Array.Empty<DefinitionEntry>(), Array.Empty<IBakedTable>(), t);
        }

        /// <summary>Jump at tick 0 holding Jump for <paramref name="holdTicks"/>; returns the apex height.</summary>
        private static float JumpApex(int holdTicks, out int jumpedEvents)
        {
            var r = NewRunner(new FlatGroundTestMotor(), Vector3.zero);
            float apex = 0f;
            jumpedEvents = 0;
            for (int t = 0; t < 120; t++)
            {
                TickInputs inputs = Input(jump: t < holdTicks);
                r.Step(in inputs);
                jumpedEvents += CountEvents(in r.World, SimEventType.Jumped);
                apex = Mathf.Max(apex, C(r).Motor.Position.y);
            }
            return apex;
        }

        // ---------------- modes / landing ----------------

        [Test]
        public void Spawn_InAir_BecomesAirborne_ThenLandsOnce_WithLandedEvent()
        {
            var r = NewRunner(new FlatGroundTestMotor(), new Vector3(0f, 2f, 0f), grounded: false);
            var none = new TickInputs();
            r.Step(in none);
            Assert.AreEqual(MovementModeId.Airborne, C(r).Movement.ModeId);
            Assert.IsTrue(C(r).HasFlag(CharacterFlags.Airborne));

            int landedEvents = 0, landedTick = -1;
            SimEvent landed = default;
            for (int t = 1; t < 90; t++)
            {
                r.Step(in none);
                if (CountEvents(in r.World, SimEventType.Landed) > 0)
                {
                    landedEvents++;
                    landedTick = t;
                    landed = r.World.Events.Get(0);
                }
            }

            Assert.AreEqual(1, landedEvents);
            Assert.AreEqual(MovementModeId.Grounded, C(r).Movement.ModeId);
            Assert.IsFalse(C(r).HasFlag(CharacterFlags.Airborne));
            Assert.AreEqual(landedTick, landed.Tick);
            Assert.AreEqual(landedTick, landed.Param1, "airborne ticks = ticks since tick 0");
            Assert.Greater(landed.ParamF0, 5f, "fell 2 m: impact speed ~ sqrt(2*19.62*2) = 8.9");
            Assert.AreEqual(0f, landed.Position.y, 1e-5f);
        }

        [Test]
        public void Grounded_VerticalVelocityStaysZero_NoDriftWhenStandingStill()
        {
            var r = NewRunner(new FlatGroundTestMotor(), new Vector3(1f, 0f, 2f));
            var none = new TickInputs();
            for (int t = 0; t < 600; t++)
            {
                r.Step(in none);
                Assert.AreEqual(0f, C(r).Motor.VerticalVelocity, $"tick {t}");
                Assert.AreEqual(MovementModeId.Grounded, C(r).Movement.ModeId);
            }
            Assert.AreEqual(new Vector3(1f, 0f, 2f), C(r).Motor.Position);
        }

        [Test]
        public void Gravity_IsAppliedExactlyOncePerTick()
        {
            var r = NewRunner(new FlatGroundTestMotor(), new Vector3(0f, 10f, 0f), grounded: false);
            var none = new TickInputs();
            r.Step(in none); // tick 0: becomes airborne, VerticalVelocity 0 -> g*dt
            Assert.AreEqual(T.Gravity * T.FallingGravityScale * Dt, C(r).Motor.VerticalVelocity, 1e-6f);
            float before = C(r).Motor.VerticalVelocity;
            r.Step(in none);
            Assert.AreEqual(before + T.Gravity * Dt, C(r).Motor.VerticalVelocity, 1e-6f);
        }

        [Test]
        public void Falling_IsClampedToTerminalSpeed()
        {
            var r = NewRunner(new FlatGroundTestMotor(), new Vector3(0f, 1000f, 0f), grounded: false);
            var none = new TickInputs();
            for (int t = 0; t < 300; t++) r.Step(in none);
            Assert.AreEqual(-T.TerminalFallSpeed, C(r).Motor.VerticalVelocity, 1e-5f);
        }

        // ---------------- jump ----------------

        [Test]
        public void FullJump_ReachesTunedHeight_AndEmitsJumpedOnce()
        {
            float apex = JumpApex(120, out int jumped);
            Assert.AreEqual(T.JumpHeight, apex, 0.03f);
            Assert.AreEqual(1, jumped, "holding Jump after landing must not re-jump (press intent only)");
        }

        [Test]
        public void JumpedEvent_CarriesTakeOffAndInitialSpeed()
        {
            var r = NewRunner(new FlatGroundTestMotor(), new Vector3(3f, 0f, 0f));
            TickInputs jump = Input(jump: true);
            r.Step(in jump);
            Assert.AreEqual(1, CountEvents(in r.World, SimEventType.Jumped));
            SimEvent e = r.World.Events.Get(0);
            Assert.AreEqual(0, e.Tick);
            Assert.AreEqual(0, e.Param0);
            Assert.AreEqual(MovementModeSystem.JumpSpeed(in T, Dt), e.ParamF1, 1e-6f);
            Assert.AreEqual(new Vector3(3f, 0f, 0f), e.Position);
            Assert.AreEqual(MovementModeId.Airborne, C(r).Movement.ModeId);
        }

        [Test]
        public void VariableJump_EarlyReleaseIsLower()
        {
            float full = JumpApex(120, out _);
            float tap = JumpApex(1, out _);
            float mid = JumpApex(12, out _);
            Assert.Less(tap, full * 0.5f);
            Assert.Less(tap, mid);
            Assert.Less(mid, full);
        }

        [Test]
        public void Jump_SetsUngroundTicks_SoStickyGroundCannotEatIt()
        {
            var r = NewRunner(new StickyGroundTestMotor(), Vector3.zero);
            TickInputs jump = Input(jump: true);
            r.Step(in jump);
            Assert.AreEqual(T.JumpUngroundTicks - 1, C(r).Motor.UngroundTicks, "decremented once by the motor phase");
            Assert.Greater(C(r).Motor.VerticalVelocity, 0f);

            // The sticky motor reports ground whenever it may; the character stays airborne while UngroundTicks > 0.
            for (int t = 1; t < T.JumpUngroundTicks; t++)
            {
                r.Step(in jump);
                Assert.AreEqual(MovementModeId.Airborne, C(r).Movement.ModeId, $"tick {t}");
                Assert.Greater(C(r).Motor.Position.y, 0f);
            }

            r.Step(in jump); // first motor step without forced unground: the sticky motor reports ground
            Assert.AreEqual(0, C(r).Motor.UngroundTicks);
            Assert.IsTrue(C(r).Motor.IsGrounded);
            r.Step(in jump); // the movement phase sees the grounding of the last motor step -> lands
            Assert.AreEqual(MovementModeId.Grounded, C(r).Movement.ModeId);
            Assert.AreEqual(1, CountEvents(in r.World, SimEventType.Landed));
            Assert.AreEqual(0f, C(r).Motor.VerticalVelocity);
        }

        [Test]
        public void CoyoteTime_AllowsJumpShortlyAfterWalkingOffLedge_OnlyWhenTuned()
        {
            Assert.IsTrue(CoyoteJump(5), "coyote 5 ticks: jump 2 ticks after leaving the ledge");
            Assert.IsFalse(CoyoteJump(0), "coyote off by default");
        }

        private static bool CoyoteJump(int coyoteTicks)
        {
            MovementTuning m = T;
            m.CoyoteTicks = (ushort)coyoteTicks;
            var r = NewRunner(new LedgeTestMotor(), new Vector3(-0.5f, 0f, 0f), TablesWith(m));
            int airborneFor = -1;
            for (int t = 0; t < 120; t++)
            {
                bool jump = airborneFor == 2;
                TickInputs inputs = Input(new Vector2(1f, 0f), jump);
                r.Step(in inputs);
                if (CountEvents(in r.World, SimEventType.Jumped) > 0) return true;
                if (C(r).Movement.ModeId == MovementModeId.Airborne) airborneFor++;
                if (airborneFor > 10) return false;
            }
            Assert.Fail("never left the ledge");
            return false;
        }

        // ---------------- locomotion ----------------

        [Test]
        public void Run_ReachesRunSpeed_CameraRelative()
        {
            var r = NewRunner(new FlatGroundTestMotor(), Vector3.zero);
            TickInputs fwd = Input(new Vector2(0f, 1f), yaw: 90f); // camera looks +X
            for (int t = 0; t < 60; t++) r.Step(in fwd);
            Vector3 v = C(r).Movement.LocomotionVelocity;
            Assert.AreEqual(T.RunSpeed, v.x, 1e-3f);
            Assert.AreEqual(0f, v.z, 1e-3f);
            Assert.Greater(Vector3.Dot(C(r).Motor.Rotation * Vector3.forward, Vector3.right), 0.999f, "faces the move direction");
        }

        [Test]
        public void Walk_PartialStick_IsSlowerThanRun()
        {
            var r = NewRunner(new FlatGroundTestMotor(), Vector3.zero);
            // dead zone 0.1, magnitude 0.46 -> rescaled 0.4 -> 2/3 of walk speed
            TickInputs walk = Input(new Vector2(0f, 0.46f));
            for (int t = 0; t < 60; t++) r.Step(in walk);
            float q = TickInput.DequantizeAxis(TickInput.QuantizeAxis(0.46f));
            float expected = Locomotion.GroundSpeed((q - T.MoveDeadZone) / (1f - T.MoveDeadZone), in T);
            Assert.AreEqual(expected, C(r).Movement.LocomotionVelocity.magnitude, 1e-3f);
            Assert.Less(expected, T.WalkSpeed);
        }

        [Test]
        public void NoInput_Decelerates_ToZero()
        {
            var r = NewRunner(new FlatGroundTestMotor(), Vector3.zero);
            TickInputs fwd = Input(new Vector2(0f, 1f));
            for (int t = 0; t < 30; t++) r.Step(in fwd);
            var none = new TickInputs();
            for (int t = 0; t < 30; t++) r.Step(in none);
            Assert.AreEqual(Vector3.zero, C(r).Movement.LocomotionVelocity);
        }

        [Test]
        public void Sprint_OnlyWhileDodgeHeldPastThreshold()
        {
            var r = NewRunner(new FlatGroundTestMotor(), Vector3.zero);
            TickInputs sprint = Input(new Vector2(0f, 1f), dodge: true);
            for (int t = 0; t < T.SprintHoldTicks - 1; t++)
            {
                r.Step(in sprint);
                Assert.AreEqual(MovementModeId.Grounded, C(r).Movement.ModeId, $"tick {t}: below hold threshold");
                Assert.IsFalse(C(r).HasFlag(CharacterFlags.Sprinting));
            }

            r.Step(in sprint); // HoldTicks == SprintHoldTicks
            Assert.AreEqual(MovementModeId.Sprint, C(r).Movement.ModeId);
            Assert.IsTrue(C(r).HasFlag(CharacterFlags.Sprinting));
            for (int t = 0; t < 60; t++) r.Step(in sprint);
            Assert.AreEqual(T.SprintSpeed, C(r).Movement.LocomotionVelocity.magnitude, 1e-3f);

            TickInputs run = Input(new Vector2(0f, 1f));
            r.Step(in run);
            Assert.AreEqual(MovementModeId.Grounded, C(r).Movement.ModeId, "releasing Dodge ends sprint");
            Assert.IsFalse(C(r).HasFlag(CharacterFlags.Sprinting));
            for (int t = 0; t < 60; t++) r.Step(in run);
            Assert.AreEqual(T.RunSpeed, C(r).Movement.LocomotionVelocity.magnitude, 1e-3f);

            // Dodge held without stick input: no sprint.
            TickInputs idleDodge = Input(dodge: true);
            for (int t = 0; t < 40; t++) r.Step(in idleDodge);
            Assert.AreEqual(MovementModeId.Grounded, C(r).Movement.ModeId);
        }

        [Test]
        public void HitStop_FreezesLocomotionAndGravity()
        {
            var r = NewRunner(new FlatGroundTestMotor(), new Vector3(0f, 5f, 0f), grounded: false);
            TickInputs fwd = Input(new Vector2(0f, 1f));
            for (int t = 0; t < 5; t++) r.Step(in fwd);
            CharacterState before = C(r);
            C(r).TimeScale.HitStopTicks = 10;
            for (int t = 0; t < 10; t++) r.Step(in fwd);
            Assert.AreEqual(before.Motor.Position, C(r).Motor.Position);
            Assert.AreEqual(before.Motor.VerticalVelocity, C(r).Motor.VerticalVelocity);
            Assert.AreEqual(before.Movement.LocomotionVelocity, C(r).Movement.LocomotionVelocity);
        }

        [Test]
        public void ExternalVelocity_AddsToPlanar_AndDecaysByGroundFriction()
        {
            var r = NewRunner(new FlatGroundTestMotor(), Vector3.zero);
            C(r).External.Planar = new Vector3(5f, 0f, 0f);
            r.SaveSnapshot();
            var none = new TickInputs();
            r.Step(in none);
            Assert.AreEqual(5f, C(r).Motor.PlanarVelocity.x, 1e-5f, "full external velocity this tick");
            Assert.AreEqual(5f - T.ExternalGroundFriction * Dt, C(r).External.Planar.x, 1e-5f);
            for (int t = 0; t < 60; t++) r.Step(in none);
            Assert.AreEqual(Vector3.zero, C(r).External.Planar);
        }

        // ---------------- data / determinism ----------------

        [Test]
        public void MovementTuning_IsPaddingFree_PartOfContentHash_AndValidated()
        {
            Assert.IsNull(SimLayout.CheckType(typeof(SimTuning)));
            ulong h0 = TablesWith(T).ContentHash;
            Assert.AreEqual(SimTables.Empty.ContentHash, h0);
            MovementTuning changed = T;
            changed.JumpHeight = 2f;
            Assert.AreNotEqual(h0, TablesWith(changed).ContentHash);

            MovementTuning bad = T;
            bad.Gravity = 1f;
            Assert.Throws<ArgumentException>(() => TablesWith(bad));
            bad = T;
            bad.SprintHoldTicks = 0;
            Assert.Throws<ArgumentException>(() => TablesWith(bad));
        }

        private static TickInputs[] MovementLog(int ticks, int seed)
        {
            var rng = new System.Random(seed); // test-side only: generates the recorded input log
            var log = new TickInputs[ticks];
            for (int t = 0; t < ticks; t++)
            {
                for (int slot = 0; slot < 3; slot++)
                {
                    ref TickInput i = ref log[t].AtSlot(slot);
                    int phase = (t / 15 + slot) % 6;
                    i.Move = phase == 0 ? Vector2.zero
                        : new Vector2((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f);
                    i.CameraYawDegrees = t * 2f + slot * 40f;
                    i.SetHeld(InputButton.Jump, (t + slot * 7) % 40 < 6 + slot * 4);
                    i.SetHeld(InputButton.Dodge, phase >= 3);
                    if (rng.Next(0, 10) == 0) i.ButtonsLatched |= (uint)InputButton.Jump;
                }
            }
            return log;
        }

        private static SimRunner MovementWorld(ICharacterMotor motor)
        {
            var r = new SimRunner(motor, null, SimConstants.DefaultHistoryTicks, 5);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Position = new Vector3(0f, 0f, 0f) });
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Position = new Vector3(2f, 3f, 0f) });
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Position = new Vector3(-2f, 0.5f, 1f) });
            r.SaveSnapshot();
            return r;
        }

        [Test]
        public void Movement_TwoRuns_SameInputLog_SameHashEveryTick()
        {
            TickInputs[] log = MovementLog(600, 3);
            SimRunner a = MovementWorld(new FlatGroundTestMotor());
            SimRunner b = MovementWorld(new FlatGroundTestMotor());
            int jumps = 0, landings = 0;
            for (int t = 0; t < log.Length; t++)
            {
                a.Step(in log[t]);
                b.Step(in log[t]);
                Assert.AreEqual(a.Hash(), b.Hash(), $"tick {t}");
                jumps += CountEvents(in a.World, SimEventType.Jumped);
                landings += CountEvents(in a.World, SimEventType.Landed);
            }
            Assert.Greater(jumps, 5, "the log must actually exercise jumping");
            Assert.Greater(landings, 5);
        }

        [Test]
        public void Movement_RollbackTorture_ZeroDivergences()
        {
            TickInputs[] log = MovementLog(600, 11);
            SimRunner r = MovementWorld(new FlatGroundTestMotor());
            var rng = new System.Random(77);
            for (int t = 0; t < log.Length; t++)
            {
                r.Step(in log[t]);
                ulong before = r.Hash();
                int depth = rng.Next(1, 9);
                if (r.Tick - depth < 0) continue;
                Assert.IsTrue(r.RollbackAndReplay(r.Tick - depth));
                Assert.AreEqual(before, r.Hash(), $"divergence after rollback depth {depth} at tick {r.Tick}");
            }
        }
    }

    /// <summary>Reports stable ground whenever not forced to unground (worst case for jump take-off).</summary>
    public sealed class StickyGroundTestMotor : ICharacterMotor
    {
        public void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt, ref MotorHits hits)
        {
            bool force = state.UngroundTicks > 0;
            Vector3 pos = state.Position + desiredVelocity * dt;
            if (pos.y < 0f) pos.y = 0f;
            hits = default;
            bool was = state.IsStableOnGround != 0;
            if (!force) pos.y = 0f; // snaps to the floor
            state.Position = pos;
            state.Rotation = desiredRotation;
            state.IsStableOnGround = state.FoundAnyGround = (byte)(force ? 0 : 1);
            if (!was && !force) hits.Landed = 1;
        }
    }

    /// <summary>Ground plane y = 0 only for x &lt;= 0 (a ledge at x = 0); beyond it the character falls forever.</summary>
    public sealed class LedgeTestMotor : ICharacterMotor
    {
        public void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt, ref MotorHits hits)
        {
            Vector3 pos = state.Position + desiredVelocity * dt;
            bool overGround = pos.x <= 0f;
            bool grounded = overGround && state.UngroundTicks == 0 && pos.y <= 0f;
            if (overGround && pos.y < 0f) pos.y = 0f;
            hits = default;
            state.Position = pos;
            state.Rotation = desiredRotation;
            state.IsStableOnGround = state.FoundAnyGround = (byte)(grounded ? 1 : 0);
        }
    }
}
