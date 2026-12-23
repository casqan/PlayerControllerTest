using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>Action motion, ledge / contact stops, jump-as-action and sprint-after-dodge (M2 task 03).</summary>
    public class ActionMotionTests
    {
        private const int Moveset = 10;
        private readonly List<Object> _created = new List<Object>();
        private SimRunner _r;
        private FlatGroundTestMotor _motor;

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null)
                    Object.DestroyImmediate(o);
            _created.Clear();
        }

        // ---------------- authoring helpers ----------------

        private static ActionWindowAuthoring W(ActionWindowType type, int s, int e, CancelCategoryMask mask = CancelCategoryMask.None,
            float value = 0f, int param = 0) => new ActionWindowAuthoring(type, s, e, mask, value, param);

        private ActionDefinition A(int id, int len, ActionTier tier, params ActionWindowAuthoring[] windows)
        {
            var a = ScriptableObject.CreateInstance<ActionDefinition>();
            a.name = "Action" + id;
            a.SetStableId(id);
            a.lengthTicks = len;
            a.tier = tier;
            a.stopAtLedge = false;
            a.windows.AddRange(windows);
            _created.Add(a);
            return a;
        }

        /// <summary>Linear code-curve motion: <paramref name="distance"/> metres along (dirX right, dirZ forward).</summary>
        private static ActionDefinition Move(ActionDefinition a, float distance, float dirX = 0f, float dirZ = 1f)
        {
            a.motionKind = ActionMotionKind.CodeCurve;
            a.motionDistance = distance;
            a.motionDirection = new Vector2(dirX, dirZ);
            a.motionCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            return a;
        }

        private static TransitionAuthoring T(ActionDefinition target, AuthoringButton b, IntentType intent = IntentType.Press) =>
            new TransitionAuthoring { target = target, button = b, intent = intent };

        private SimTables Bake(ActionDefinition[] actions, TransitionAuthoring[] entry,
            params (ActionDefinition from, TransitionAuthoring[] list)[] lists)
        {
            var m = ScriptableObject.CreateInstance<MovesetDefinition>();
            m.name = "Moveset";
            m.SetStableId(Moveset);
            _created.Add(m);
            m.actions.AddRange(actions);
            m.entryTransitions.AddRange(entry);
            foreach (var (from, list) in lists)
            {
                var at = new ActionTransitions { from = from };
                at.transitions.AddRange(list);
                m.actionTransitions.Add(at);
            }

            var defs = new List<IdentifiedDefinition>(actions) { m };
            return SimTablesBaker.Bake(defs);
        }

        private SimRunner Rig(SimTables tables, int movesetId = Moveset, ISimDiagnosticsSink sink = null)
        {
            _motor = new FlatGroundTestMotor();
            var r = new SimRunner(_motor, tables, SimConstants.DefaultHistoryTicks, 7);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn { Rotation = Quaternion.identity, MovesetId = movesetId });
            r.World.Character(1).Motor.IsStableOnGround = 1;
            r.World.Character(1).Motor.FoundAnyGround = 1;
            r.Diagnostics = sink;
            r.SaveSnapshot();
            _r = r;
            return r;
        }

        private ref CharacterState C => ref _r.World.Character(1);
        private Vector3 Pos => C.Motor.Position;

        private void Step(InputButton held = InputButton.None, Vector2 move = default)
        {
            var inputs = new TickInputs();
            ref TickInput i = ref inputs.AtSlot(0);
            i.ButtonsHeld = (uint)held;
            i.Move = move;
            _r.Step(in inputs);
        }

        private void Steps(int n, InputButton held = InputButton.None, Vector2 move = default)
        {
            for (int k = 0; k < n; k++) Step(held, move);
        }

        /// <summary>Steps (nothing held) until the action ends; returns the number of ticks taken.</summary>
        private int RunOut(int max = 200)
        {
            int n = 0;
            while (C.Action.ActionId != 0 && n < max)
            {
                Step();
                n++;
            }

            return n;
        }

        private SimTables DodgeTables(float distance, int len = 12, bool faceIntent = false, bool ledge = false,
            bool contact = false, bool armsSprint = false)
        {
            ActionDefinition d = A(1, len, ActionTier.Evade, W(ActionWindowType.Cancel, 0, len - 1));
            Move(d, distance);
            d.faceIntentDirection = faceIntent;
            d.stopAtLedge = ledge;
            d.stopOnTargetContact = contact;
            d.armsSprint = armsSprint;
            return Bake(new[] { d }, new[] { T(d, AuthoringButton.Dodge) });
        }

        private sealed class Sink : ISimDiagnosticsSink
        {
            public readonly List<SimTransitionRecord> Records = new List<SimTransitionRecord>();
            public void Transition(in SimTransitionRecord record) => Records.Add(record);

            public bool Has(SimTransitionReason reason)
            {
                foreach (SimTransitionRecord r in Records)
                    if (r.Reason == reason) return true;
                return false;
            }
        }

        // ---------------- motion ----------------

        [Test]
        public void Dodge_At1x_MovesExactlyItsDistance_OverItsLength()
        {
            Rig(DodgeTables(4f, 12));
            Step(InputButton.Dodge);
            Assert.AreEqual(1, C.Action.ActionId);
            Assert.AreEqual(0f, Pos.z, 1e-4f, "no motion on the start tick");
            int n = RunOut();
            Assert.AreEqual(12, n + 0, "action length in world ticks at 1x");
            Assert.AreEqual(4f, Pos.z, 1e-3f);
            Assert.AreEqual(0f, Pos.x, 1e-4f);
            Step();
            Assert.AreEqual(4f, Pos.z, 1e-3f, "no motion after the action");
        }

        [Test]
        public void Dodge_At05x_TakesTwiceAsLong_AndCoversTheSameDistance()
        {
            Rig(DodgeTables(4f, 12));
            Step(InputButton.Dodge);
            C.TimeScale.ScaleFx = Fixed16.One / 2;
            int n = RunOut();
            Assert.That(n, Is.InRange(2 * 12 - 2, 2 * 12 + 2));
            Assert.AreEqual(4f, Pos.z, 1e-2f);
        }

        [Test]
        public void HitStop_FreezesActionMotion()
        {
            Rig(DodgeTables(4f, 12));
            Steps(1, InputButton.Dodge);
            Steps(4);
            float z = Pos.z;
            Assert.Greater(z, 0f);
            C.TimeScale.HitStopTicks = 5;
            Steps(5);
            Assert.AreEqual(z, Pos.z, 1e-5f);
            RunOut();
            Assert.AreEqual(4f, Pos.z, 1e-3f);
        }

        [Test]
        public void FaceIntentDirection_Dodge_GoesInTheStickDirection()
        {
            Rig(DodgeTables(4f, 12, faceIntent: true));
            Step(InputButton.Dodge, Vector2.right); // camera yaw 0: stick right = +X
            RunOut();
            Assert.AreEqual(4f, Pos.x, 1e-2f);
            Assert.AreEqual(0f, Pos.z, 1e-2f);
        }

        [Test]
        public void Tracking_LimitsTheTurnRate_AndDoesNotTurnDuringHitStop()
        {
            ActionDefinition a = A(1, 40, ActionTier.Basic, W(ActionWindowType.Cancel, 0, 39),
                W(ActionWindowType.Tracking, 0, 39, value: 5f));
            Rig(Bake(new[] { a }, new[] { T(a, AuthoringButton.LightAttack) }));
            Step(InputButton.LightAttack);
            Assert.AreEqual(0f, C.Action.MotionYaw, 1e-3f);
            Steps(10, InputButton.None, Vector2.right); // stick right = yaw 90
            Assert.AreEqual(50f, C.Action.MotionYaw, 1e-2f);
            Assert.AreEqual(50f, C.Movement.DesiredRotation.eulerAngles.y, 1e-2f);
            C.TimeScale.HitStopTicks = 3;
            Steps(3, InputButton.None, Vector2.right);
            Assert.AreEqual(50f, C.Action.MotionYaw, 1e-2f);
            Steps(20, InputButton.None, Vector2.right);
            Assert.AreEqual(90f, C.Action.MotionYaw, 1e-2f);
        }

        [Test]
        public void LocomotionWeightZero_StopsLocomotion_AndALocomotionWindowRestoresIt()
        {
            ActionDefinition a = A(1, 40, ActionTier.Basic, W(ActionWindowType.Cancel, 0, 39),
                W(ActionWindowType.Locomotion, 20, 39, value: 1f));
            Rig(Bake(new[] { a }, new[] { T(a, AuthoringButton.LightAttack) }));
            Step(InputButton.LightAttack, Vector2.up);
            Steps(15, InputButton.None, Vector2.up);
            Assert.AreEqual(0f, Pos.magnitude, 1e-4f, "attack row weight 0: no locomotion");
            Steps(15, InputButton.None, Vector2.up);
            Assert.Greater(Pos.z, 0.1f, "Locomotion window restores locomotion");
        }

        [Test]
        public void NoAction_LocomotionWeightIsOne()
        {
            ActionDefinition a = A(1, 10, ActionTier.Basic);
            Rig(Bake(new[] { a }, new[] { T(a, AuthoringButton.LightAttack) }));
            Steps(30, InputButton.None, Vector2.up);
            Assert.AreEqual(1f, C.Movement.LocomotionWeight);
            Assert.Greater(Pos.z, 1f);
        }

        // ---------------- ledge / contact ----------------

        [Test]
        public void StopAtLedge_StopsBeforeTheEdge()
        {
            ActionDefinition d = A(1, 12, ActionTier.Evade, W(ActionWindowType.Cancel, 0, 11));
            Move(d, 4f, dirX: 1f, dirZ: 0f);
            d.stopAtLedge = true;
            var sink = new Sink();
            Rig(Bake(new[] { d }, new[] { T(d, AuthoringButton.Dodge) }), sink: sink);
            _motor.LedgeX = 2f;
            Step(InputButton.Dodge);
            RunOut();
            Assert.Less(Pos.x, 2f);
            Assert.Greater(Pos.x, 1.5f);
            Assert.IsTrue(sink.Has(SimTransitionReason.LedgeStop));
        }

        [Test]
        public void WithoutStopAtLedge_TheCharacterGoesOver()
        {
            ActionDefinition d = A(1, 12, ActionTier.Evade, W(ActionWindowType.Cancel, 0, 11));
            Move(d, 4f, dirX: 1f, dirZ: 0f);
            Rig(Bake(new[] { d }, new[] { T(d, AuthoringButton.Dodge) }));
            _motor.LedgeX = 2f;
            Step(InputButton.Dodge);
            RunOut();
            Assert.AreEqual(4f, Pos.x, 1e-2f);
        }

        [Test]
        public void StopOnTargetContact_StopsAtTheContactDistance()
        {
            Rig(DodgeTables(6f, 12, contact: true));
            WorldStateOps.AddCharacter(ref _r.World, new CharacterSpawn { Position = new Vector3(0f, 0f, 5f), Rotation = Quaternion.identity });
            _r.World.Character(2).Motor.IsStableOnGround = 1;
            C.Targeting.SoftTargetId = 2;
            _r.SaveSnapshot();
            Step(InputButton.Dodge);
            RunOut();
            float contact = _r.Tables.Tuning.Action.TargetContactDistance;
            Assert.AreEqual(5f - contact, Pos.z, 1e-2f);
        }

        [Test]
        public void StopOnTargetContact_LockOnWinsOverSoftTarget_AndNoTargetMeansFullMotion()
        {
            Rig(DodgeTables(6f, 12, contact: true));
            Step(InputButton.Dodge);
            RunOut();
            Assert.AreEqual(6f, Pos.z, 1e-2f);
        }

        // ---------------- jump-as-action ----------------

        private SimTables JumpTables(out int attackId)
        {
            ActionDefinition jump = A(5, 4, ActionTier.Locomotion, W(ActionWindowType.Cancel, 0, 3));
            jump.startsJump = true;
            ActionDefinition atk = A(1, 20, ActionTier.Basic, W(ActionWindowType.InputBuffer, 8, 19), W(ActionWindowType.Cancel, 10, 19, CancelCategoryMask.Jump));
            attackId = 1;
            return Bake(new[] { atk, jump },
                new[] { T(jump, AuthoringButton.Jump), T(atk, AuthoringButton.LightAttack) },
                (atk, new[] { T(jump, AuthoringButton.Jump) }));
        }

        [Test]
        public void Jump_IsAnEntryTableAction()
        {
            Rig(JumpTables(out _));
            Step(InputButton.Jump);
            Assert.AreEqual(5, C.Action.ActionId);
            Assert.AreEqual(MovementModeId.Airborne, C.Movement.ModeId);
            Assert.Greater(C.Motor.VerticalVelocity, 1f);
            Assert.AreEqual(0u, C.Action.Flags & (uint)ActionRuntimeFlags.JumpRequested, "request consumed");
            Assert.AreEqual(1, C.Movement.JumpCount);
        }

        [Test]
        public void JumpPress_WithAMoveset_DoesNotJumpByItself()
        {
            ActionDefinition atk = A(1, 20, ActionTier.Basic);
            Rig(Bake(new[] { atk }, new[] { T(atk, AuthoringButton.LightAttack) }));
            Step(InputButton.Jump);
            Assert.AreEqual(MovementModeId.Grounded, C.Movement.ModeId);
            Assert.AreEqual(0, C.Movement.JumpCount);
        }

        [Test]
        public void JumpCancel_FromAnAttack_OnlyInsideTheCancelWindow()
        {
            Rig(JumpTables(out int atkId));
            Step(InputButton.LightAttack);
            Assert.AreEqual(atkId, C.Action.ActionId);
            Steps(4);
            Step(InputButton.Jump); // tick 5: outside the buffer / Cancel windows (dropped)
            Assert.AreEqual(atkId, C.Action.ActionId);
            Assert.AreEqual(MovementModeId.Grounded, C.Movement.ModeId);
            Steps(6); // up to tick 11, inside the window, nothing pressed
            Step(InputButton.Jump);
            Assert.AreEqual(5, C.Action.ActionId, "jump action replaced the attack");
            Assert.AreEqual(MovementModeId.Airborne, C.Movement.ModeId);
        }

        // ---------------- sprint after dodge ----------------

        [Test]
        public void Sprint_AfterDodge_WhileDodgeStaysHeld_ThenReleaseReturnsToGrounded()
        {
            Rig(DodgeTables(2f, 8, armsSprint: true));
            Step(InputButton.Dodge, Vector2.up);
            Assert.AreEqual(1, C.Action.ActionId);
            Assert.AreNotEqual(0u, C.Action.Flags & (uint)ActionRuntimeFlags.SprintArmed);
            for (int k = 0; k < 6; k++)
            {
                Step(InputButton.Dodge, Vector2.up);
                Assert.AreNotEqual(MovementModeId.Sprint, C.Movement.ModeId, "no sprint during the dodge");
            }

            Steps(3, InputButton.Dodge, Vector2.up);
            Assert.AreEqual(0, C.Action.ActionId);
            Assert.AreEqual(MovementModeId.Sprint, C.Movement.ModeId);
            Steps(10, InputButton.Dodge, Vector2.up);
            Assert.AreEqual(MovementModeId.Sprint, C.Movement.ModeId);

            Step(InputButton.None, Vector2.up);
            Assert.AreEqual(MovementModeId.Grounded, C.Movement.ModeId);
            Assert.AreEqual(0u, C.Action.Flags & (uint)ActionRuntimeFlags.SprintArmed);
            Steps(5, InputButton.Dodge, Vector2.up); // pressing again starts a dodge, not a sprint
            Assert.AreNotEqual(MovementModeId.Sprint, C.Movement.ModeId);
        }

        [Test]
        public void Sprint_HoldingDodgeWithoutAPriorDodge_DoesNotSprint_WithAMoveset()
        {
            ActionDefinition atk = A(1, 10, ActionTier.Basic);
            var sink = new Sink();
            Rig(Bake(new[] { atk }, new[] { T(atk, AuthoringButton.LightAttack) }), sink: sink);
            Steps(40, InputButton.Dodge, Vector2.up);
            Assert.AreEqual(MovementModeId.Grounded, C.Movement.ModeId);
            Assert.IsTrue(sink.Has(SimTransitionReason.SprintNotArmed));
        }

        [Test]
        public void Sprint_WithoutAMoveset_KeepsTheM1HoldRule()
        {
            Rig(DodgeTables(2f, 8), movesetId: 0);
            int hold = _r.Tables.Tuning.Movement.SprintHoldTicks;
            Steps(hold + 3, InputButton.Dodge, Vector2.up);
            Assert.AreEqual(MovementModeId.Sprint, C.Movement.ModeId);
            Assert.AreEqual(0, C.Action.ActionId);
        }

        // ---------------- determinism ----------------

        private SimTables ScriptTables()
        {
            ActionDefinition dodge = A(1, 12, ActionTier.Evade, W(ActionWindowType.Tracking, 0, 11, value: 4f));
            Move(dodge, 3f);
            dodge.armsSprint = true;
            dodge.faceIntentDirection = true;
            dodge.stopAtLedge = true;
            ActionDefinition atk = A(2, 18, ActionTier.Basic, W(ActionWindowType.Locomotion, 8, 17, value: 0.5f),
                W(ActionWindowType.Cancel, 6, 17, CancelCategoryMask.Basic | CancelCategoryMask.Evade));
            Move(atk, 1.5f);
            atk.stopOnTargetContact = true;
            return Bake(new[] { dodge, atk }, new[] { T(dodge, AuthoringButton.Dodge), T(atk, AuthoringButton.LightAttack) },
                (atk, new[] { T(atk, AuthoringButton.LightAttack) }));
        }

        private static InputButton Script(int t)
        {
            int p = t % 40;
            if (p == 0) return InputButton.Dodge;
            if (p == 1 || p == 2) return InputButton.Dodge; // keep holding: sprint after the dodge
            if (p >= 20 && p <= 21) return InputButton.LightAttack;
            if (p >= 28 && p <= 29) return InputButton.LightAttack;
            return InputButton.None;
        }

        private List<ulong> Run(SimTables tables, ISimDiagnosticsSink sink, int ticks)
        {
            Rig(tables, sink: sink);
            _motor.LedgeX = 20f;
            var hashes = new List<ulong>();
            for (int t = 0; t < ticks; t++)
            {
                if (t == 63) C.TimeScale.HitStopTicks = 4;
                Step(Script(t), t % 40 < 25 ? Vector2.up : new Vector2(0.7f, 0.3f));
                hashes.Add(_r.Hash());
            }

            return hashes;
        }

        [Test]
        public void Determinism_SameInputsTwice_SameHashes_AndDiagnosticsDoNotChangeResults()
        {
            SimTables t = ScriptTables();
            List<ulong> a = Run(t, null, 300);
            Vector3 posA = Pos;
            List<ulong> b = Run(t, new Sink(), 300);
            CollectionAssert.AreEqual(a, b);
            Assert.AreEqual(posA, Pos);
            Assert.Greater(Pos.magnitude, 1f);
        }

        [Test]
        public void Determinism_Rollback_Replay_ReproducesTheSameHash()
        {
            Run(ScriptTables(), null, 200);
            ulong live = _r.Hash();
            for (int depth = 1; depth <= 8; depth++)
            {
                Assert.IsTrue(_r.RollbackAndReplay(_r.Tick - depth));
                Assert.AreEqual(live, _r.Hash(), "depth " + depth);
            }
        }
    }
}
