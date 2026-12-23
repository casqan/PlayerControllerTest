using System.Collections.Generic;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Tests
{
    /// <summary>
    /// Trivial deterministic motor for scene-less tests: integrates velocity and clamps to an infinite ground plane at
    /// y = 0. Keeps no state between calls (everything comes from MotorState), per the ICharacterMotor contract.
    /// </summary>
    public sealed class FlatGroundTestMotor : ICharacterMotor, ISimWorldQuery
    {
        /// <summary>Optional cliff: ground exists only where x &lt; LedgeX (HasGround query only; the plane itself stays infinite).</summary>
        public float? LedgeX;

        public bool HasGround(Vector3 position, float maxDrop) => !LedgeX.HasValue || position.x < LedgeX.Value;

        public void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt, ref MotorHits hits)
        {
            bool wasGrounded = state.IsStableOnGround != 0;
            Vector3 pos = state.Position + desiredVelocity * dt;
            bool forceUnground = state.UngroundTicks > 0;
            bool grounded = !forceUnground && pos.y <= 0f;
            if (pos.y < 0f) pos.y = 0f;

            hits = default;
            if (grounded && !wasGrounded)
            {
                hits.Landed = 1;
                hits.LandingSpeed = desiredVelocity.y < 0f ? -desiredVelocity.y : 0f;
            }

            state.Position = pos;
            state.Rotation = desiredRotation;
            state.BaseVelocity = grounded ? new Vector3(desiredVelocity.x, 0f, desiredVelocity.z) : desiredVelocity;
            state.FoundAnyGround = (byte)(grounded ? 1 : 0);
            state.IsStableOnGround = (byte)(grounded ? 1 : 0);
            state.LastMovementIterationFoundAnyGround = state.FoundAnyGround;
            state.GroundNormal = state.InnerGroundNormal = state.OuterGroundNormal = Vector3.up;
            state.MustUnground = (byte)(forceUnground ? 1 : 0);
        }
    }

    /// <summary>Records the order in which the Motor phase visits entities; does not move anything.</summary>
    public sealed class RecordingMotor : ICharacterMotor
    {
        public readonly List<int> Calls = new List<int>();

        public void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt, ref MotorHits hits)
        {
            Calls.Add(entityId);
        }
    }
}
