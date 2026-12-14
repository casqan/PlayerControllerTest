using System;
using System.Diagnostics;
using Game.Character.Sim;

namespace Game.Character.DebugTools
{
    /// <summary>
    /// Records an <see cref="InputLog"/> from a live <see cref="SimRunner"/>: the world at construction time, then
    /// <see cref="Capture"/> after every live tick reads that tick's inputs from the runner's input-history ring (what
    /// the sim actually consumed) and writes hash checkpoints. Not sim code; allocates per tick.
    /// </summary>
    public sealed class InputLogRecorder
    {
        private readonly SimRunner _runner;

        public InputLogRecorder(SimRunner runner, int checkpointInterval = 60)
        {
            _runner = runner ?? throw new ArgumentNullException(nameof(runner));
            Log = new InputLog
            {
                TablesContentHash = runner.Tables.ContentHash,
                StartTick = runner.Tick,
                CheckpointInterval = Math.Max(1, checkpointInterval),
                InitialWorld = InputLog.CaptureWorld(in runner.World),
            };
        }

        public InputLog Log { get; }
        public bool Finished { get; private set; }
        public int NextTick => Log.StartTick + Log.Frames.Count;

        /// <summary>Call after the live tick <paramref name="tick"/> was simulated (and any torture replay finished).</summary>
        public void Capture(int tick)
        {
            if (Finished) throw new InvalidOperationException("Recorder already finished.");
            if (tick != NextTick)
                throw new InvalidOperationException($"Input log expected tick {NextTick}, got {tick} (missed or repeated tick).");
            if (_runner.HistoryFloor > Log.StartTick)
                throw new InvalidOperationException(
                    $"Out-of-tick world mutation at tick {_runner.HistoryFloor} during recording (spawn?): the log cannot reproduce it.");

            Log.Frames.Add(InputLog.Compact(in _runner.Inputs.Get(tick)));
            int done = Log.Frames.Count;
            if (done % Log.CheckpointInterval == 0)
                Log.Checkpoints.Add(new InputLog.Checkpoint { Tick = _runner.Tick, Hash = _runner.Hash() });
        }

        public InputLog Finish()
        {
            if (!Finished)
            {
                Log.EndTick = _runner.Tick;
                Log.FinalHash = _runner.Hash();
                Finished = true;
            }
            return Log;
        }
    }

    /// <summary>Result of <see cref="InputLogReplayer.Replay"/>.</summary>
    public sealed class InputLogReplayResult
    {
        public bool Success;
        public int Ticks;
        public ulong ExpectedFinalHash;
        public ulong FinalHash;
        public int CheckpointsVerified;
        /// <summary>First checkpoint tick whose hash did not match (-1 = none).</summary>
        public int FirstMismatchTick = -1;
        public long TortureRollbacks;
        public long TortureDivergences;
        public double Milliseconds;
        public string Message;

        public override string ToString() =>
            $"{(Success ? "OK" : "FAILED")}: {Ticks} ticks, final {FinalHash:X16} (expected {ExpectedFinalHash:X16}), " +
            $"{CheckpointsVerified} checkpoints ok, first mismatch {FirstMismatchTick}, torture {TortureRollbacks} rollbacks / " +
            $"{TortureDivergences} divergences, {Milliseconds:0} ms. {Message}";
    }

    /// <summary>
    /// Re-runs an <see cref="InputLog"/> from its initial state through a fresh <see cref="SimRunner"/> and compares
    /// every checkpoint and the final hash with the recording. Optional rollback torture during the replay.
    /// </summary>
    public static class InputLogReplayer
    {
        public static InputLogReplayResult Replay(InputLog log, ICharacterMotor motor, SimTables tables,
            bool torture = false, ulong tortureSeed = 1, int historyTicks = SimConstants.DefaultHistoryTicks)
        {
            var result = new InputLogReplayResult { ExpectedFinalHash = log.FinalHash };
            if (tables.ContentHash != log.TablesContentHash)
            {
                result.Message =
                    $"SimTables content hash {tables.ContentHash:X16} != recorded {log.TablesContentHash:X16} (different data/tuning).";
                return result;
            }

            var sw = Stopwatch.StartNew();
            var runner = new SimRunner(motor, tables, historyTicks);
            var initial = new WorldState[1];
            log.RestoreInitialWorld(ref initial[0]);
            runner.LoadWorld(in initial[0]);
            RollbackTorture t = torture ? new RollbackTorture(runner, tortureSeed) : null;

            var inputs = new TickInputs[1];
            int cp = 0;
            for (int i = 0; i < log.Frames.Count; i++)
            {
                log.Expand(i, ref inputs[0]);
                runner.Step(in inputs[0]);
                t?.Step();
                while (cp < log.Checkpoints.Count && log.Checkpoints[cp].Tick <= runner.Tick)
                {
                    InputLog.Checkpoint c = log.Checkpoints[cp++];
                    if (c.Tick != runner.Tick) continue;
                    if (runner.Hash() == c.Hash) result.CheckpointsVerified++;
                    else if (result.FirstMismatchTick < 0) result.FirstMismatchTick = c.Tick;
                }
                result.Ticks++;
            }

            result.FinalHash = runner.Hash();
            result.Milliseconds = sw.Elapsed.TotalMilliseconds;
            if (t != null)
            {
                result.TortureRollbacks = t.Rollbacks;
                result.TortureDivergences = t.Divergences;
                if (t.FirstDivergence != null) result.Message = t.FirstDivergence.ToString();
            }
            result.Success = runner.Tick == log.EndTick && result.FinalHash == log.FinalHash &&
                             result.FirstMismatchTick < 0 && result.TortureDivergences == 0;
            return result;
        }
    }
}
