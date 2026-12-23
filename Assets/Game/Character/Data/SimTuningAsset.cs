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

        [Header("Movement (Design/03)")]
        [Tooltip("Gravity, locomotion, jump, external-channel decay. Speeds m/s, accelerations m/s², timing in ticks.")]
        [SerializeField] private MovementTuning movement = MovementTuning.Default;

        [Header("Actions (Design/04)")]
        [SerializeField] private ActionTuning action = ActionTuning.Default;

        [Header("Combat (M3, Design/06, 07, 08)")]
        [SerializeField] private CombatTuning combat = CombatTuning.Default;

        [Header("Resources (M3, Design/10)")]
        [SerializeField] private ResourceTuning resource = ResourceTuning.Default;

        public CombatTuning Combat
        {
            get => combat;
            set => combat = value;
        }

        public ResourceTuning Resource
        {
            get => resource;
            set => resource = value;
        }

        public ActionTuning Action
        {
            get => action;
            set => action = value;
        }

        public int DefaultHoldThresholdTicks
        {
            get => defaultHoldThresholdTicks;
            set => defaultHoldThresholdTicks = value;
        }

        public MovementTuning Movement
        {
            get => movement;
            set => movement = value;
        }

        /// <summary>Throws (via <see cref="SimTables"/>) at bake time if the movement values are invalid.</summary>
        public SimTuning ToSimTuning()
        {
            SimTuning t = SimTuning.Default;
            t.Input.DefaultHoldThresholdTicks = (ushort)Mathf.Clamp(defaultHoldThresholdTicks, 1, ushort.MaxValue);
            t.Movement = movement;
            t.Movement.Reserved = 0;
            t.Action = action;
            t.Action.Reserved = 0;
            t.Combat = combat;
            t.Combat.Reserved = 0;
            t.Resource = resource;
            t.Resource.Reserved = 0;
            return t;
        }

        private void OnValidate()
        {
            string error = movement.Validate();
            if (error != null) Debug.LogWarning($"{name}: {error}", this);
            error = combat.Validate() ?? resource.Validate();
            if (error != null) Debug.LogWarning($"{name}: {error}", this);
        }
    }
}
