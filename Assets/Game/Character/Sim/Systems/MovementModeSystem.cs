using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Movement-mode phase (phase 7, Design/00, 03): resolves grounding from the last motor step (landing / leaving the
    /// ground), jumps and variable-jump cuts, Grounded ↔ Sprint, then runs the active <see cref="IMovementMode"/> to
    /// produce this tick's locomotion velocity, facing and default GravityScale. Stateless; writes only the given
    /// character and the tick's event buffer.
    /// </summary>
    public static class MovementModeSystem
    {
        public static void Tick(ref CharacterState c, in TickInput input, in SimContext ctx, ref SimEventBuffer events)
        {
            ref readonly MovementTuning t = ref ctx.Tables.Tuning.Movement;
            ref MovementState mv = ref c.Movement;
            ref MotorState m = ref c.Motor;
            // Hit-stop (scale 0) freezes motion: no jump starts or jump cuts are applied while frozen (Design/08).
            bool frozen = c.TimeScale.DeltaFx == 0;

            // 1. Grounding from the last motor step. While UngroundTicks > 0 the motor is forced off the ground.
            bool motorGrounded = m.IsStableOnGround != 0 && m.UngroundTicks == 0;
            if (mv.ModeId == MovementModeId.Airborne)
            {
                if (motorGrounded) Land(ref c, in ctx, ref events);
            }
            else if (!motorGrounded)
            {
                EnterMode(ref mv, MovementModeId.Airborne, ctx.Tick); // walked off a ledge / lost ground
            }

            // 2. Ceiling bump (reported by last tick's motor step) ends the rise.
            if (mv.ModeId == MovementModeId.Airborne && c.MotorHits.HitCeiling != 0 && m.VerticalVelocity > 0f)
            {
                m.VerticalVelocity = 0f;
                mv.JumpFlags = (byte)(mv.JumpFlags & ~(byte)MovementJumpFlags.JumpCutAvailable);
            }

            // 3. Jump on a Jump press intent (M2: the jump becomes an entry-table action through the buffer), else the
            //    variable-jump cut: releasing Jump while rising cuts the upward velocity once.
            if (!frozen && c.InputEdges.HasIntent(IntentType.Press, InputButton.Jump) && CanGroundJump(in c, in t, ctx.Tick))
                Jump(ref c, in t, in ctx, ref events);
            else if (!frozen)
                ApplyJumpCut(ref c, in t);

            // 4. Ground modes: Grounded ↔ Sprint.
            if (MovementModes.IsGroundMode(mv.ModeId))
            {
                MovementModeId wanted = MovementModes.Sprint.CanEnter(in c, in input, in ctx)
                    ? MovementModeId.Sprint
                    : MovementModeId.Grounded;
                if (wanted != mv.ModeId) EnterMode(ref mv, wanted, ctx.Tick);
                SetFlag(ref c, CharacterFlags.Sprinting, wanted == MovementModeId.Sprint);
            }
            // Airborne keeps the Sprinting flag it left the ground with (sprint-jump momentum); landing re-evaluates it.

            // 5. Active mode → locomotion velocity, facing, default GravityScale (actions/reactions override in M2/M3).
            IMovementMode mode = MovementModes.Get(mv.ModeId);
            mode.Tick(ref c, in input, in ctx, out Vector3 planar, out float gravityScale);
            planar.y = 0f;
            mv.LocomotionVelocity = planar;
            mv.GravityScale = gravityScale;
            SetFlag(ref c, CharacterFlags.Airborne, mv.ModeId == MovementModeId.Airborne);
        }

        /// <summary>
        /// Initial jump speed for <see cref="MovementTuning.JumpHeight"/>. The sim integrates semi-implicitly (gravity is
        /// added before the motor moves), which loses v0·dt/2 of apex height; the +a·dt/2 term compensates.
        /// </summary>
        public static float JumpSpeed(in MovementTuning t, float dt)
        {
            float a = -t.Gravity * t.RisingGravityScale;
            if (t.JumpHeight <= 0f || a <= 0f) return 0f;
            return Mathf.Sqrt(2f * a * t.JumpHeight) + a * dt * 0.5f;
        }

        private static bool CanGroundJump(in CharacterState c, in MovementTuning t, int tick)
        {
            if (MovementModes.IsGroundMode(c.Movement.ModeId)) return true;
            // Coyote time: shortly after walking off a ledge (no jump yet, not rising).
            return t.CoyoteTicks > 0
                   && c.Movement.JumpCount == 0
                   && c.Motor.VerticalVelocity <= 0f
                   && tick - c.Movement.ModeEnteredTick < t.CoyoteTicks;
        }

        private static void Jump(ref CharacterState c, in MovementTuning t, in SimContext ctx, ref SimEventBuffer events)
        {
            ref MovementState mv = ref c.Movement;
            ref MotorState m = ref c.Motor;
            float v0 = JumpSpeed(in t, ctx.Dt);
            m.VerticalVelocity = v0;
            if (m.UngroundTicks < t.JumpUngroundTicks) m.UngroundTicks = t.JumpUngroundTicks;
            if (mv.JumpCount < byte.MaxValue) mv.JumpCount++;
            mv.JumpFlags = (byte)(mv.JumpFlags | (byte)MovementJumpFlags.JumpCutAvailable);
            EnterMode(ref mv, MovementModeId.Airborne, ctx.Tick);

            SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.Jumped, c.EntityId, m.Position, param0: 0);
            e.ParamF1 = v0;
            SimEvents.Emit(ref events, in e);
        }

        private static void ApplyJumpCut(ref CharacterState c, in MovementTuning t)
        {
            ref MovementState mv = ref c.Movement;
            if ((mv.JumpFlags & (byte)MovementJumpFlags.JumpCutAvailable) == 0) return;
            if (c.Motor.VerticalVelocity <= 0f)
            {
                mv.JumpFlags = (byte)(mv.JumpFlags & ~(byte)MovementJumpFlags.JumpCutAvailable); // apex: too late
                return;
            }

            if (c.InputEdges.IsHeld(InputButton.Jump)) return;
            c.Motor.VerticalVelocity *= t.JumpReleaseVelocityFactor;
            mv.JumpFlags = (byte)(mv.JumpFlags & ~(byte)MovementJumpFlags.JumpCutAvailable);
        }

        private static void Land(ref CharacterState c, in SimContext ctx, ref SimEventBuffer events)
        {
            ref MovementState mv = ref c.Movement;
            ref MotorState m = ref c.Motor;
            float impactSpeed = m.VerticalVelocity < 0f ? -m.VerticalVelocity : 0f;
            int airborneTicks = ctx.Tick - mv.ModeEnteredTick;

            m.VerticalVelocity = 0f;
            mv.JumpCount = 0;
            mv.AirDodgeCount = 0;
            mv.JumpFlags = 0;
            EnterMode(ref mv, MovementModeId.Grounded, ctx.Tick);

            SimEvent e = SimEvents.Create(ctx.Tick, SimEventType.Landed, c.EntityId, m.Position,
                param1: airborneTicks);
            e.ParamF0 = impactSpeed;
            SimEvents.Emit(ref events, in e);
        }

        private static void EnterMode(ref MovementState mv, MovementModeId id, int tick)
        {
            mv.ModeId = id;
            mv.ModeEnteredTick = tick;
        }

        private static void SetFlag(ref CharacterState c, CharacterFlags flag, bool on)
        {
            if (on) c.Flags |= flag;
            else c.Flags &= ~flag;
        }
    }
}
