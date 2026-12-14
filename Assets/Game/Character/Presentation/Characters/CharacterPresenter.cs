using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>
    /// Visual for one sim character (Design/13). Reads sim state only, never writes it.
    /// <list type="bullet">
    /// <item><b>Render interpolation</b>: the transform is placed between the pose at the start of the last simulated tick
    /// (<see cref="MotorState.PreviousPosition"/>/<see cref="MotorState.PreviousRotation"/>) and its result
    /// (<see cref="MotorState.Position"/>/<see cref="MotorState.Rotation"/>) by the runner's accumulator alpha.
    /// KCC's own interpolation is off; KCC host objects are never rendered.</item>
    /// <item><b>Animation (M1 stand-in for the M2 Playables presenter)</b>: a cosmetic Animator Controller with root motion
    /// disabled, driven by planar speed, grounded state and vertical speed read from the sim, plus Jumped/Landed
    /// <see cref="SimEvent"/>s. Gameplay never reads the Animator.</item>
    /// </list>
    /// </summary>
    public sealed class CharacterPresenter : MonoBehaviour, ISimEventListener
    {
        public static readonly int SpeedParam = Animator.StringToHash("Speed");
        public static readonly int GroundedParam = Animator.StringToHash("Grounded");
        public static readonly int VerticalSpeedParam = Animator.StringToHash("VerticalSpeed");
        public static readonly int JumpTrigger = Animator.StringToHash("Jump");
        public static readonly int LandTrigger = Animator.StringToHash("Land");

        [SerializeField] private Animator animator;
        [Tooltip("Damping time (s) of the Speed parameter (cosmetic smoothing of the blend).")]
        [SerializeField] private float speedDampTime = 0.08f;

        private int _entityId;
        private bool _wasGrounded = true;

        public int EntityId => _entityId;
        public Animator Animator => animator;

        private void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator != null) animator.applyRootMotion = false; // motion comes from the sim (hard rule 6)
        }

        public void Bind(int entityId)
        {
            _entityId = entityId;
            _wasGrounded = true;
        }

        /// <summary>Apply the interpolated pose and animation parameters. Called by the runner once per frame.</summary>
        public void Present(in WorldState world, float alpha, float deltaTime)
        {
            if (_entityId < 1 || _entityId > CharacterArray.Capacity) return;
            CharacterState c = world.GetCharacter(_entityId);
            if (c.Active == 0) return;

            Vector3 pos = Vector3.LerpUnclamped(c.Motor.PreviousPosition, c.Motor.Position, alpha);
            Quaternion rot = Quaternion.Slerp(c.Motor.PreviousRotation, c.Motor.Rotation, alpha);
            transform.SetPositionAndRotation(pos, rot);

            if (animator == null || animator.runtimeAnimatorController == null) return;
            Vector3 v = c.Motor.BaseVelocity;
            float planarSpeed = new Vector2(v.x, v.z).magnitude;
            bool grounded = c.Movement.ModeId != MovementModeId.Airborne;

            if (deltaTime > 0f) animator.SetFloat(SpeedParam, planarSpeed, speedDampTime, deltaTime);
            else animator.SetFloat(SpeedParam, planarSpeed);
            animator.SetFloat(VerticalSpeedParam, c.Motor.VerticalVelocity);
            animator.SetBool(GroundedParam, grounded);
            if (_wasGrounded && !grounded) animator.ResetTrigger(LandTrigger); // stale landing must not end the next fall
            _wasGrounded = grounded;
        }

        public void OnSimEvent(in SimEvent e)
        {
            if (e.EntityId != _entityId || animator == null) return;
            switch (e.Type)
            {
                case SimEventType.Jumped:
                    animator.ResetTrigger(LandTrigger);
                    animator.SetTrigger(JumpTrigger);
                    break;
                case SimEventType.Landed:
                    animator.ResetTrigger(JumpTrigger);
                    animator.SetTrigger(LandTrigger);
                    break;
            }
        }

        public void OnSimEventCancelled(in SimEvent e)
        {
            if (e.EntityId != _entityId || animator == null) return;
            if (e.Type == SimEventType.Jumped) animator.ResetTrigger(JumpTrigger);
            else if (e.Type == SimEventType.Landed) animator.ResetTrigger(LandTrigger);
        }
    }
}
