using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>
    /// Authoring asset for global sim tuning (<see cref="SimTuning"/>). Baked by <see cref="SimTablesBaker"/> into
    /// <see cref="SimTables.Tuning"/>; the sim never reads this asset. Timing values are in 60 Hz ticks.
    /// </summary>
    [CreateAssetMenu(menuName = "Game/Character/Sim Tuning", fileName = "SimTuning")]
    public sealed class SimTuningAsset : ScriptableObject
    {
        [Header("Input (Design/02)")]
        [Tooltip("Fallback hold threshold in world ticks (60 Hz) when a Hold transition gives none.")]
        [Min(1)]
        [SerializeField] private int defaultHoldThresholdTicks = InputTuning.Default.DefaultHoldThresholdTicks;

        public int DefaultHoldThresholdTicks
        {
            get => defaultHoldThresholdTicks;
            set => defaultHoldThresholdTicks = value;
        }

        public SimTuning ToSimTuning()
        {
            SimTuning t = SimTuning.Default;
            t.Input.DefaultHoldThresholdTicks = (ushort)Mathf.Clamp(defaultHoldThresholdTicks, 1, ushort.MaxValue);
            return t;
        }
    }
}
