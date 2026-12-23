using Game.Character.Sim;

namespace Game.Character.DebugTools
{
    /// <summary>
    /// What the debug overlay needs from the tick driver (implemented by LocalTickRunner in Game.Character.Runtime, so
    /// this assembly needs no reference to it). Read-only except for the debug toggles.
    /// </summary>
    public interface ISimDebugSource
    {
        /// <summary>Null until initialized.</summary>
        SimRunner Runner { get; }
        int TicksLastFrame { get; }
        /// <summary>Rendered frames per second (smoothed).</summary>
        float FramesPerSecond { get; }
        /// <summary>Simulated live ticks per real second (measured).</summary>
        float TicksPerSecond { get; }
        /// <summary>Wall time of the last live tick incl. torture replay, milliseconds.</summary>
        float LastTickMilliseconds { get; }
        long DroppedTicks { get; }
        bool Paused { get; }

        /// <summary>Rollback torture mode on/off (off by default).</summary>
        bool TortureMode { get; set; }
        /// <summary>Null while torture mode is off.</summary>
        RollbackTorture Torture { get; }

        bool IsRecording { get; }
        /// <summary>Start recording an input log, or stop and save it.</summary>
        void ToggleRecording();
        /// <summary>Replay the last saved input log and verify its hashes.</summary>
        void ReplayLastLog();
        /// <summary>One-line status of the recorder / last replay (may be null).</summary>
        string RecorderStatus { get; }

        /// <summary>Display name of a definition's stable id (action / moveset), or null if unknown.</summary>
        string DescribeDefinition(int stableId);
    }
}
