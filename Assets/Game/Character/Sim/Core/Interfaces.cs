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
        void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt, ref MotorHits hits);
    }

    /// <summary>Source of per-tick input for one entity (Design/02): player, AI (server-only) or replay.</summary>
    public interface IInputSource
    {
        TickInput Sample(int tick);
    }

    /// <summary>
    /// Immutable baked runtime data tables (Design/01). Placeholder until the ID registry / baking task fills it.
    /// Never snapshotted; never mutated after load.
    /// </summary>
    public sealed class SimTables
    {
        public static readonly SimTables Empty = new SimTables(0);

        public SimTables(ulong contentHash) { ContentHash = contentHash; }

        /// <summary>Hash of registry + baked tables; compared by client and server on connect.</summary>
        public ulong ContentHash { get; }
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

        public SimContext(int tick, ICharacterMotor motor, SimTables tables)
        {
            Tick = tick;
            Motor = motor;
            Tables = tables ?? SimTables.Empty;
        }

        public float Dt => SimConstants.FixedDt;

        public SimContext WithTick(int tick) => new SimContext(tick, Motor, Tables);
    }
}
