using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Velocity composition (phase 8, Design/03):
    /// planar = locomotion × LocomotionWeight + action motion + planar external velocity;
    /// VerticalVelocity += gravity × GravityScale × dt, applied exactly once, here (clamped to terminal fall speed).
    /// The external channel then decays by ground friction / air drag (Design/06). Gravity, decay and (in the motor
    /// phase) the resulting motion are scaled by the entity's time scale, so hit-stop freezes them (Design/08).
    /// </summary>
    public static class VelocityComposer
    {
        public static void Tick(ref CharacterState c, in MovementTuning t, float dt) =>
            Tick(ref c, in t, dt, Vector3.zero);

        /// <summary><paramref name="actionMotion"/>: planar velocity from <see cref="ActionMovement"/> (already divided by the time scale).</summary>
        public static void Tick(ref CharacterState c, in MovementTuning t, float dt, Vector3 actionMotion)
        {
            float scale = Fixed16.ToFloat(c.TimeScale.DeltaFx);
            ref MotorState m = ref c.Motor;

            Vector3 planar = c.Movement.LocomotionVelocity * c.Movement.LocomotionWeight + actionMotion + c.External.Planar;
            // Soft separation (phase 10 of the previous tick) can only reach the capsule through the next Motor step.
            planar += m.SeparationPush / dt;
            m.SeparationPush = Vector3.zero;
            planar.y = 0f;
            m.PlanarVelocity = planar;

            m.VerticalVelocity += t.Gravity * c.Movement.GravityScale * dt * scale;
            if (m.VerticalVelocity < -t.TerminalFallSpeed) m.VerticalVelocity = -t.TerminalFallSpeed;

            bool grounded = MovementModes.IsGroundMode(c.Movement.ModeId);
            float decay = (grounded ? t.ExternalGroundFriction : t.ExternalAirDrag) * dt * scale;
            c.External.Planar = Vector3.MoveTowards(c.External.Planar, Vector3.zero, decay);
        }
    }
}
