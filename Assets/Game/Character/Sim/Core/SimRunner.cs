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

        public SimRunner(ICharacterMotor motor, SimTables tables = null, int historyTicks = SimConstants.DefaultHistoryTicks, ulong seed = 0)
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

        /// <summary>Store the current world as the snapshot for its tick (call after out-of-tick setup such as spawning).</summary>
        public void SaveSnapshot() => Snapshots.Store(_world.Tick, in _world);

        /// <summary>Record inputs, simulate one tick, snapshot the result. Returns the new tick.</summary>
        public int Step(in TickInputs inputs)
        {
            int tick = _world.Tick;
            if (!Snapshots.Contains(tick)) Snapshots.Store(tick, in _world);
            Inputs.Store(tick, in inputs);
            WorldSimulation.SimulateWorld(ref _world, in inputs, new SimContext(tick, Motor, Tables));
            Snapshots.Store(_world.Tick, in _world);
            return _world.Tick;
        }

        /// <summary>
        /// Restore the snapshot at <paramref name="tick"/> and re-simulate every recorded tick up to the present
        /// (re-storing snapshots). Returns false if the snapshot or any input is no longer in the rings.
        /// </summary>
        public bool RollbackAndReplay(int tick)
        {
            int present = _world.Tick;
            if (tick > present || !Snapshots.Contains(tick)) return false;
            for (int t = tick; t < present; t++)
                if (!Inputs.Contains(t)) return false;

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
