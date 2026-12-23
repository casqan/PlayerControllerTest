using System.Runtime.InteropServices;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Motor state (Design/01, 03). The first block mirrors KCC's full <c>KinematicCharacterMotorState</c>
    /// (<c>GetState()</c>/<c>ApplyState()</c>) field for field, with bools stored as bytes (0/1) and the attached
    /// rigidbody stored as a sim prop id. The second block holds the sim-owned motion fields Design/01 places in
    /// MotorState (prev pose, composed planar velocity, the single VerticalVelocity, UngroundTicks).
    /// No implicit padding: every field group is 4-byte sized.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MotorState
    {
        // ---- KCC KinematicCharacterMotorState mirror ----
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 BaseVelocity;
        public Vector3 AttachedRigidbodyVelocity;
        /// <summary>KCC GroundingStatus.GroundNormal.</summary>
        public Vector3 GroundNormal;
        /// <summary>KCC GroundingStatus.InnerGroundNormal.</summary>
        public Vector3 InnerGroundNormal;
        /// <summary>KCC GroundingStatus.OuterGroundNormal.</summary>
        public Vector3 OuterGroundNormal;
        /// <summary>KCC MustUngroundTime (KCC-internal seconds; mirrored verbatim).</summary>
        public float MustUngroundTime;
        /// <summary>KCC AttachedRigidbody, mapped to a sim prop id (<see cref="PropState.PropId"/>); 0 = none.</summary>
        public int AttachedMoverId;
        public byte MustUnground;
        public byte LastMovementIterationFoundAnyGround;
        /// <summary>KCC GroundingStatus.FoundAnyGround.</summary>
        public byte FoundAnyGround;
        /// <summary>KCC GroundingStatus.IsStableOnGround.</summary>
        public byte IsStableOnGround;
        /// <summary>KCC GroundingStatus.SnappingPrevented.</summary>
        public byte SnappingPrevented;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;

        // ---- Sim-owned motion (Design/01, 03) ----
        /// <summary>Pose at the start of the tick (render interpolation / sweeps).</summary>
        public Vector3 PreviousPosition;
        public Quaternion PreviousRotation;
        /// <summary>Planar velocity composed this tick (locomotion × weight + action motion + external).</summary>
        public Vector3 PlanarVelocity;
        /// <summary>Single owner of vertical motion. Gravity is applied once, in velocity composition.</summary>
        public float VerticalVelocity;
        /// <summary>While &gt; 0 the motor adapter forces ungrounding (jump / launch). Counts down in world ticks.</summary>
        public int UngroundTicks;
        /// <summary>
        /// Planar displacement (m) requested by soft separation this tick; consumed (added to the planar desired
        /// velocity as push / dt, then zeroed) by velocity composition so the next Motor step applies it through KCC.
        /// </summary>
        public Vector3 SeparationPush;

        public bool IsGrounded => IsStableOnGround != 0;
    }

    /// <summary>
    /// Impacts reported by the motor for the Reactions phase (Design/03, 06). Overwritten by every Move call.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MotorHits
    {
        public byte HitWall;
        /// <summary>Became stably grounded this tick (was not grounded before the move).</summary>
        public byte Landed;
        public byte HitCeiling;
        public byte Reserved;
        public Vector3 WallNormal;
        /// <summary>Speed into the wall (along -WallNormal) at impact, m/s.</summary>
        public float WallImpactSpeed;
        /// <summary>Downward speed at landing, m/s (positive).</summary>
        public float LandingSpeed;
    }
}
