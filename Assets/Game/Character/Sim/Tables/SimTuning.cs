using System.Runtime.InteropServices;

namespace Game.Character.Sim
{
    /// <summary>
    /// Input tuning (Design/02). Values are data: authored on a tuning asset (Game.Character.Data) and baked into
    /// <see cref="SimTables.Tuning"/>, so they are part of <see cref="SimTables.ContentHash"/>.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct InputTuning
    {
        /// <summary>
        /// Hold threshold used when the intent context marks a button as having a Hold transition but gives no
        /// threshold of its own (Design/05 transitions normally carry "Hold ≥ N ticks"). World ticks, ≥ 1.
        /// </summary>
        public ushort DefaultHoldThresholdTicks;
        public ushort Reserved;

        public static InputTuning Default => new InputTuning { DefaultHoldThresholdTicks = 20 };
    }

    /// <summary>Global sim tuning baked next to the definition tables. Blittable, padding-free, hashed raw.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SimTuning
    {
        public InputTuning Input;

        public static SimTuning Default => new SimTuning { Input = InputTuning.Default };
    }
}
