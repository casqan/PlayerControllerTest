using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// A pluggable movement mode (Design/03). Exactly one is active per character (<see cref="MovementState.ModeId"/>).
    /// Implementations are stateless singletons: everything they read or write lives in <see cref="CharacterState"/>.
    /// Mode transitions are decided by <see cref="MovementModeSystem"/>, which asks <see cref="CanEnter"/>.
    /// </summary>
    public interface IMovementMode
    {
        MovementModeId Id { get; }

        /// <summary>Whether the mode may be active this tick (called after grounding has been resolved).</summary>
        bool CanEnter(in CharacterState s, in TickInput input, in SimContext ctx);

        /// <summary>
        /// Advance the mode's locomotion: returns the locomotion planar velocity (before LocomotionWeight) and the
        /// mode's default GravityScale for this tick. May write the facing (DesiredRotation) and, for ground modes,
        /// VerticalVelocity.
        /// </summary>
        void Tick(ref CharacterState s, in TickInput input, in SimContext ctx, out Vector3 planarVelocity,
            out float gravityScale);
    }

    /// <summary>Registry of the movement modes, indexed by <see cref="MovementModeId"/>. Immutable.</summary>
    public static class MovementModes
    {
        public static readonly IMovementMode Grounded = new GroundedMovementMode();
        public static readonly IMovementMode Airborne = new AirborneMovementMode();
        public static readonly IMovementMode Sprint = new SprintMovementMode();

        public static IMovementMode Get(MovementModeId id)
        {
            switch (id)
            {
                case MovementModeId.Airborne: return Airborne;
                case MovementModeId.Sprint: return Sprint;
                default: return Grounded;
            }
        }

        public static bool IsGroundMode(MovementModeId id) => id == MovementModeId.Grounded || id == MovementModeId.Sprint;
    }

    /// <summary>Walk / run on the ground: analog speed from stick magnitude (Design/03).</summary>
    public sealed class GroundedMovementMode : IMovementMode
    {
        public MovementModeId Id => MovementModeId.Grounded;

        public bool CanEnter(in CharacterState s, in TickInput input, in SimContext ctx) =>
            MovementModes.IsGroundMode(s.Movement.ModeId);

        public void Tick(ref CharacterState s, in TickInput input, in SimContext ctx, out Vector3 planarVelocity,
            out float gravityScale)
        {
            ref readonly MovementTuning t = ref ctx.Tables.Tuning.Movement;
            // The ground owns vertical motion while grounded: no accumulated fall speed (KCC would re-project it along
            // the ground into planar sliding). Jumps / launches leave the ground through UngroundTicks first.
            s.Motor.VerticalVelocity = 0f;
            bool hasInput = Locomotion.ReadStick(in input, in t, out Vector3 dir, out float magnitude);
            Vector3 target = hasInput ? dir * Locomotion.GroundSpeed(magnitude, in t) : Vector3.zero;
            planarVelocity = Locomotion.Steer(ref s, target, dir, hasInput, t.GroundAcceleration, t.GroundDeceleration,
                t.GroundTurnRate, ctx.Dt);
            gravityScale = t.GroundedGravityScale;
        }
    }

    /// <summary>
    /// Sprint (Design/02, 03, Decision #56): entered by holding Dodge. M1 has no dodge action yet, so holding Dodge for
    /// <see cref="MovementTuning.SprintHoldTicks"/> while moving on the ground enters it. No stamina drain until M3.
    /// </summary>
    public sealed class SprintMovementMode : IMovementMode
    {
        public MovementModeId Id => MovementModeId.Sprint;

        public bool CanEnter(in CharacterState s, in TickInput input, in SimContext ctx)
        {
            ref readonly MovementTuning t = ref ctx.Tables.Tuning.Movement;
            if (!ResourceSystem.CanSprint(in s, in ctx)) return false; // M3: stamina gate (min to enter, > 0 to stay)
            if (s.Equipment.ComposedMovesetId != 0)
            {
                // With a moveset, Sprint = hold Dodge after an ArmsSprint action (armed), never during an action.
                // Once sprinting it continues while Dodge stays held with stick input (as M1).
                return MovementModes.IsGroundMode(s.Movement.ModeId)
                       && s.Action.ActionId == 0
                       && s.InputEdges.IsHeld(InputButton.Dodge)
                       && (s.Action.Flags & (uint)ActionRuntimeFlags.SprintArmed) != 0
                       && Locomotion.ReadStick(in input, in t, out _, out _);
            }

            return MovementModes.IsGroundMode(s.Movement.ModeId)
                   && s.InputEdges.IsHeld(InputButton.Dodge)
                   && s.InputEdges.GetHoldTicks(InputButton.Dodge) >= t.SprintHoldTicks
                   && Locomotion.ReadStick(in input, in t, out _, out _);
        }

        public void Tick(ref CharacterState s, in TickInput input, in SimContext ctx, out Vector3 planarVelocity,
            out float gravityScale)
        {
            ref readonly MovementTuning t = ref ctx.Tables.Tuning.Movement;
            s.Motor.VerticalVelocity = 0f;
            bool hasInput = Locomotion.ReadStick(in input, in t, out Vector3 dir, out _);
            Vector3 target = hasInput ? dir * t.SprintSpeed : Vector3.zero;
            planarVelocity = Locomotion.Steer(ref s, target, dir, hasInput, t.GroundAcceleration, t.GroundDeceleration,
                t.GroundTurnRate, ctx.Dt);
            gravityScale = t.GroundedGravityScale;
        }
    }

    /// <summary>Jumping / falling with air control. Keeps sprint speed if the character left the ground sprinting.</summary>
    public sealed class AirborneMovementMode : IMovementMode
    {
        public MovementModeId Id => MovementModeId.Airborne;

        public bool CanEnter(in CharacterState s, in TickInput input, in SimContext ctx) => true;

        public void Tick(ref CharacterState s, in TickInput input, in SimContext ctx, out Vector3 planarVelocity,
            out float gravityScale)
        {
            ref readonly MovementTuning t = ref ctx.Tables.Tuning.Movement;
            bool hasInput = Locomotion.ReadStick(in input, in t, out Vector3 dir, out float magnitude);
            float speed = s.HasFlag(CharacterFlags.Sprinting) ? t.SprintSpeed : Locomotion.GroundSpeed(magnitude, in t);
            Vector3 target = hasInput ? dir * speed : Vector3.zero;
            planarVelocity = Locomotion.Steer(ref s, target, dir, hasInput, t.AirAcceleration, t.AirDeceleration,
                t.AirTurnRate, ctx.Dt);
            gravityScale = s.Motor.VerticalVelocity > 0f ? t.RisingGravityScale : t.FallingGravityScale;
        }
    }

    /// <summary>Shared locomotion math (stateless).</summary>
    public static class Locomotion
    {
        /// <summary>
        /// Camera-yaw-relative move direction (unit, planar) and the dead-zone-rescaled stick magnitude (0..1).
        /// Returns false (no input) inside the dead zone.
        /// </summary>
        public static bool ReadStick(in TickInput input, in MovementTuning t, out Vector3 direction, out float magnitude)
        {
            Vector2 stick = input.Move;
            float raw = stick.magnitude;
            if (raw <= t.MoveDeadZone || raw <= 1e-6f)
            {
                direction = Vector3.zero;
                magnitude = 0f;
                return false;
            }

            magnitude = Mathf.Min(1f, (raw - t.MoveDeadZone) / (1f - t.MoveDeadZone));
            Vector3 local = new Vector3(stick.x / raw, 0f, stick.y / raw);
            direction = Quaternion.Euler(0f, input.CameraYawDegrees, 0f) * local;
            direction.y = 0f;
            direction.Normalize();
            return true;
        }

        /// <summary>Analog walk → run: 0..RunStickThreshold maps to 0..WalkSpeed, the rest to WalkSpeed..RunSpeed.</summary>
        public static float GroundSpeed(float magnitude, in MovementTuning t)
        {
            if (magnitude <= t.RunStickThreshold) return t.WalkSpeed * (magnitude / t.RunStickThreshold);
            if (t.RunStickThreshold >= 1f) return t.RunSpeed;
            float k = (magnitude - t.RunStickThreshold) / (1f - t.RunStickThreshold);
            return t.WalkSpeed + (t.RunSpeed - t.WalkSpeed) * k;
        }

        /// <summary>
        /// Move the locomotion velocity toward <paramref name="target"/> (acceleration when speeding up in a
        /// non-opposing direction, deceleration otherwise) and turn the facing toward the input direction. Both are
        /// scaled by the entity's time scale, so hit-stop freezes them. Returns the new locomotion velocity.
        /// </summary>
        public static Vector3 Steer(ref CharacterState s, Vector3 target, Vector3 direction, bool hasInput,
            float acceleration, float deceleration, float turnRateDegrees, float dt)
        {
            float scale = Fixed16.ToFloat(s.TimeScale.DeltaFx);
            Vector3 current = s.Movement.LocomotionVelocity;
            current.y = 0f;

            bool speedingUp = target.sqrMagnitude >= current.sqrMagnitude && Vector3.Dot(target, current) >= 0f;
            float rate = speedingUp ? acceleration : deceleration;
            Vector3 velocity = Vector3.MoveTowards(current, target, rate * dt * scale);

            Quaternion facing = s.Motor.Rotation;
            if (hasInput && scale > 0f)
                facing = Quaternion.RotateTowards(facing, Quaternion.LookRotation(direction, Vector3.up),
                    turnRateDegrees * dt * scale);
            s.Movement.DesiredRotation = facing;
            return velocity;
        }
    }
}
