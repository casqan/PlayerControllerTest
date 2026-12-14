using System;

namespace Game.Character.Sim
{
    /// <summary>
    /// Pure C# driver around <see cref="WorldSimulation.SimulateWorld"/>: owns the live <see cref="WorldState"/> (on the
    /// heap), the world snapshot ring and the input-history ring, and implements "Events + snapshot" and
    /// rollback = restore snapshot + re-simulate recorded inputs (Design/01). The Unity-side LocalTickRunner, torture
    /// mode, determinism tests and later the Fish-Net adapter build on this. Holds no gameplay state of its own.
    /// </summary>
    public sealed class SimRunner
    {
        private WorldState _world;
        private TickInputs _scratchInputs;

        public SimRunner(ICharacterMotor motor, SimTables tables = null,
            int historyTicks = SimConstants.DefaultHistoryTicks, ulong seed = 0)
        {
            Motor = motor ?? throw new ArgumentNullException(nameof(motor));
            Tables = tables ?? SimTables.Empty;
            Snapshots = new TickRingBuffer<WorldState>(historyTicks);
            Inputs = new TickRingBuffer<TickInputs>(historyTicks);
            WorldStateOps.Reset(ref _world, seed);
        }

        public ICharacterMotor Motor { get; }
        public SimTables Tables { get; }

        /// <summary>Live world. Mutate only between ticks (spawning) and call <see cref="SaveSnapshot"/> afterwards.</summary>
        public ref WorldState World => ref _world;

        /// <summary>Snapshot of the state at the start of tick N, keyed by N.</summary>
        public TickRingBuffer<WorldState> Snapshots { get; }

        /// <summary>Inputs applied when simulating tick N, keyed by N.</summary>
        public TickRingBuffer<TickInputs> Inputs { get; }

        public int Tick => _world.Tick;

        /// <summary>
        /// Optional write-only diagnostics sink (debug overlay transition log). Passed to the sim for live
        /// <see cref="Step"/>s only, never for <see cref="RollbackAndReplay"/>, so replayed ticks are not logged twice.
        /// Has no effect on simulation results.
        /// </summary>
        public ISimDiagnosticsSink Diagnostics { get; set; }

        /// <summary>
        /// Oldest tick <see cref="RollbackAndReplay"/> may restore. Raised by <see cref="SaveSnapshot"/>: an out-of-tick
        /// mutation (spawn, teleport) is not part of any recorded input, so snapshots older than it would silently
        /// drop the mutation on replay (e.g. a character spawned at tick 100 vanishing after a rollback to tick 95).
        /// </summary>
        public int HistoryFloor { get; private set; }

        /// <summary>
        /// Store the current world as the snapshot for its tick (call after out-of-tick setup such as spawning). Also
        /// raises <see cref="HistoryFloor"/> to the current tick: earlier snapshots no longer describe this world.
        /// </summary>
        public void SaveSnapshot()
        {
            Snapshots.Store(_world.Tick, in _world);
            HistoryFloor = _world.Tick;
        }

        /// <summary>
        /// Replace the live world with <paramref name="state"/> (replay tools: start from a recorded initial state) and
        /// <see cref="SaveSnapshot"/> it. The rings are cleared first, since their contents belong to another timeline.
        /// </summary>
        public void LoadWorld(in WorldState state)
        {
            Snapshots.Clear();
            Inputs.Clear();
            _world = state;
            SaveSnapshot();
        }

        /// <summary>Record inputs, simulate one tick, snapshot the result. Returns the new tick.</summary>
        public int Step(in TickInputs inputs)
        {
            int tick = _world.Tick;
            if (!Snapshots.Contains(tick)) Snapshots.Store(tick, in _world);
            Inputs.Store(tick, in inputs);
            WorldSimulation.SimulateWorld(ref _world, in inputs, new SimContext(tick, Motor, Tables, Diagnostics));
            Snapshots.Store(_world.Tick, in _world);
            return _world.Tick;
        }

        /// <summary>
        /// Restore the snapshot at <paramref name="tick"/> and re-simulate every recorded tick up to the present
        /// (re-storing snapshots). Returns false if the snapshot or any input is no longer in the rings, or if
        /// <paramref name="tick"/> is older than <see cref="HistoryFloor"/> (an out-of-tick mutation happened since).
        /// </summary>
        public bool RollbackAndReplay(int tick)
        {
            int present = _world.Tick;
            if (tick > present || tick < HistoryFloor || !Snapshots.Contains(tick)) return false;
            for (int t = tick; t < present; t++)
                if (!Inputs.Contains(t))
                    return false;

            Snapshots.TryCopyTo(tick, ref _world);
            for (int t = tick; t < present; t++)
            {
                Inputs.TryCopyTo(t, ref _scratchInputs);
                WorldSimulation.SimulateWorld(ref _world, in _scratchInputs, new SimContext(t, Motor, Tables));
                Snapshots.Store(_world.Tick, in _world);
            }

            return true;
        }

        public ulong Hash() => StateHash.World(in _world);
    }
}