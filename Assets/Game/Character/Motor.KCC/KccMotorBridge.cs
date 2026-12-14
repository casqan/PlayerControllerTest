using Game.Character.Sim;
using KinematicCharacterController;
using UnityEngine;

namespace Game.Character.Motor.KCC
{
    /// <summary>
    /// KCC <see cref="ICharacterController"/> for one motor host. Pure pass-through: velocity and rotation come from the
    /// sim, collision filtering comes from the config, and movement hits are collected into a <see cref="MotorHits"/>.
    /// Every field is (re)written by <see cref="KccCharacterMotor.Move"/> before KCC runs, so nothing survives between
    /// ticks (no hidden state).
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class KccMotorBridge : MonoBehaviour, ICharacterController
    {
        /// <summary>|normal·up| below this (and not stable) counts as a ceiling hit when negative.</summary>
        private const float CeilingDot = -0.5f;

        public KinematicCharacterMotor Motor { get; private set; }
        public int EntityId { get; private set; }

        private int _collidableMask;

        // Per-Move scratch, overwritten at the start of every Move.
        private Vector3 _desiredVelocity;
        private Quaternion _desiredRotation;
        private MotorHits _hits;

        internal void Init(int entityId, KinematicCharacterMotor motor, int collidableMask)
        {
            EntityId = entityId;
            Motor = motor;
            _collidableMask = collidableMask;
            motor.CharacterController = this;
        }

        internal void Begin(Vector3 desiredVelocity, Quaternion desiredRotation)
        {
            _desiredVelocity = desiredVelocity;
            _desiredRotation = desiredRotation;
            _hits = default;
        }

        internal MotorHits Hits => _hits;

        // ---------------- ICharacterController ----------------

        public void UpdateRotation(ref Quaternion currentRotation, float deltaTime)
        {
            Quaternion q = _desiredRotation;
            float sqr = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (sqr > 1e-8f) currentRotation = q; // a zeroed quaternion (uninitialised) keeps the current rotation
        }

        public void UpdateVelocity(ref Vector3 currentVelocity, float deltaTime) => currentVelocity = _desiredVelocity;

        public void BeforeCharacterUpdate(float deltaTime) { }
        public void PostGroundingUpdate(float deltaTime) { }
        public void AfterCharacterUpdate(float deltaTime) { }

        /// <summary>
        /// Static geometry + sim kinematic props only: the collider's layer must be in the collidable mask (which never
        /// contains the Character layer), it must not belong to another character, and it must not be a dynamic body.
        /// </summary>
        public bool IsColliderValidForCollisions(Collider coll)
        {
            if (((1 << coll.gameObject.layer) & _collidableMask) == 0) return false;
            Rigidbody rb = coll.attachedRigidbody;
            if (rb != null && !rb.isKinematic) return false;
            return true;
        }

        public void OnGroundHit(Collider hitCollider, Vector3 hitNormal, Vector3 hitPoint, ref HitStabilityReport hitStabilityReport) { }

        public void OnMovementHit(Collider hitCollider, Vector3 hitNormal, Vector3 hitPoint, ref HitStabilityReport hitStabilityReport)
        {
            if (hitStabilityReport.IsStable || hitStabilityReport.ValidStepDetected) return;

            Vector3 up = Motor.CharacterUp;
            float upDot = Vector3.Dot(hitNormal, up);
            if (upDot < CeilingDot)
            {
                _hits.HitCeiling = 1;
                return;
            }

            Vector3 n = Vector3.ProjectOnPlane(hitNormal, up);
            if (n.sqrMagnitude < 1e-8f) return;
            n.Normalize();
            float speed = Vector3.Dot(_desiredVelocity, -n);
            if (_hits.HitWall == 0 || speed > _hits.WallImpactSpeed)
            {
                _hits.HitWall = 1;
                _hits.WallNormal = n;
                _hits.WallImpactSpeed = speed > 0f ? speed : 0f;
            }
        }

        public void ProcessHitStabilityReport(Collider hitCollider, Vector3 hitNormal, Vector3 hitPoint, Vector3 atCharacterPosition,
            Quaternion atCharacterRotation, ref HitStabilityReport hitStabilityReport) { }

        public void OnDiscreteCollisionDetected(Collider hitCollider) { }
    }
}
