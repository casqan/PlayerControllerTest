using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// Collision layer behind which KCC (or a test / replacement motor) sits (Design/03).
    /// <para>Contract:</para>
    /// <list type="bullet">
    /// <item>Called once per active character per tick in the Motor phase, in ascending entity-id order.</item>
    /// <item><paramref name="state"/> is the complete motor state; the implementation must load it fully before moving
    /// (KCC: <c>ApplyState</c>) and write the complete result back (KCC: <c>GetState</c>). Any internal state the
    /// implementation keeps must be fully overwritten from <paramref name="state"/> each call, so rollback/replay works.</item>
    /// <item>Resolves collisions only against static geometry and sim-owned kinematic props (whose poses are already in
    /// <c>WorldState.Props</c>); never against other characters.</item>
    /// <item>Writes Position, Rotation, BaseVelocity and grounding fields. It must not touch the sim-owned fields
    /// (VerticalVelocity, PlanarVelocity, UngroundTicks, Previous*) except as documented by the adapter. When
    /// <see cref="MotorState.UngroundTicks"/> &gt; 0 it must force ungrounding (KCC ForceUnground).</item>
    /// <item>Overwrites <paramref name="hits"/> completely with this move's wall / ground impacts.</item>
    /// <item>Must be deterministic for the same inputs on the same build; no Unity time, no physics callbacks.</item>
    /// </list>
    /// </summary>
    public interface ICharacterMotor
    {
        void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt,
            ref MotorHits hits);
    }

    /// <summary>
    /// Optional static-world queries a motor may offer (obtained as <c>ctx.Motor as ISimWorldQuery</c>; null means "no
    /// query available", callers then treat ground as present). Deterministic, static geometry (and sim-owned kinematic
    /// props) only, no callbacks, no state.
    /// </summary>
    public interface ISimWorldQuery
    {
        /// <summary>True if there is walkable ground within <paramref name="maxDrop"/> metres below <paramref name="position"/>.</summary>
        bool HasGround(Vector3 position, float maxDrop);

        /// <summary>
        /// True if no static geometry blocks the segment <paramref name="from"/> → <paramref name="to"/> (explosion line of
        /// sight, M3). Static layers only (never characters or sim props). Default: unobstructed; motors that can answer
        /// (KCC: <c>Physics.Linecast</c>, test motor) override it.
        /// </summary>
        bool LineOfSight(Vector3 from, Vector3 to) => true;
    }

    /// <summary>
    /// Optional motor capability (obtained as <c>ctx.Motor as ISimPropColliders</c>; M3, Design/01, 03): keeps the physics
    /// colliders of sim props in step with <see cref="WorldState.Props"/>. Called at the head of the Motor phase every
    /// tick (so replays after a rollback restore are covered). The collider state must be a pure function of
    /// <c>world.Props</c> (enabled = <see cref="PropState.IsSolid"/>, pose = Position / Rotation), never of scene state.
    /// Implementations apply only what differs from what they last applied and sync transforms only if something changed.
    /// </summary>
    public interface ISimPropColliders
    {
        void SyncProps(in WorldState world);
    }

    /// <summary>Source of per-tick input for one entity (Design/02): player, AI (server-only) or replay.</summary>
    public interface IInputSource
    {
        /// <summary>
        /// Build the input for <paramref name="tick"/>. Called exactly once per simulated tick, in tick order (never
        /// for replays: replays read the recorded history). Latched press/release bits are consumed by this call.
        /// </summary>
        TickInput Sample(int tick);
    }

    /// <summary>
    /// Edge service (not used by the sim): supplies the camera orientation an input source writes into
    /// <see cref="TickInput.CameraYaw"/> / <see cref="TickInput.CameraPitch"/> at tick time (Design/02, 09). Implemented
    /// by the camera rig (Cinemachine, Presentation); lives here so Input and Presentation need no reference to each other.
    /// </summary>
    public interface ICameraAngleProvider
    {
        /// <summary>
        /// Current camera yaw in degrees (world, around +Y, 0 = looking along +Z, clockwise seen from above, i.e.
        /// Unity's <c>transform.eulerAngles.y</c>) and pitch in degrees (positive = looking down, Unity's euler x
        /// convention, in [-90, 90]). Returns false if no camera is available yet (the source then keeps the last value).
        /// </summary>
        bool TryGetCameraAngles(out float yawDegrees, out float pitchDegrees);
    }

    /// <summary>
    /// Read-only per-tick context: tick, dt, motor, baked tables (later: static-world queries, PvPRules).
    /// Not state — holds references to immutable / external services only.
    /// </summary>
    public readonly struct SimContext
    {
        public readonly int Tick;
        public readonly ICharacterMotor Motor;
        public readonly SimTables Tables;

        /// <summary>Optional write-only diagnostics hook (debug overlay); null in replays, tests and servers. Never affects results.</summary>
        public readonly ISimDiagnosticsSink Diagnostics;

        public SimContext(int tick, ICharacterMotor motor, SimTables tables, ISimDiagnosticsSink diagnostics = null)
        {
            Tick = tick;
            Motor = motor;
            Tables = tables ?? SimTables.Empty;
            Diagnostics = diagnostics;
        }

        public float Dt => SimConstants.FixedDt;

        public SimContext WithTick(int tick) => new SimContext(tick, Motor, Tables, Diagnostics);
    }
}