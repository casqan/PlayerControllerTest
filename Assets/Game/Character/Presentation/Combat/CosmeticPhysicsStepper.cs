using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>
    /// Steps Unity physics for cosmetic props only, outside the sim (Design/13). The sim never reads the result (hard rule 13:
    /// cosmetic props are not in WorldState). Only steps when <c>Physics.simulationMode == Script</c>; otherwise Unity already steps.
    /// </summary>
    [DefaultExecutionOrder(500)]
    public sealed class CosmeticPhysicsStepper : MonoBehaviour
    {
        public const float StepSeconds = 1f / 60f;
        [SerializeField] private int maxStepsPerFrame = 4;

        private float _accumulator;

        /// <summary>Whole steps due after adding <paramref name="dt"/>; the accumulator keeps the remainder (capped).</summary>
        public int Accumulate(float dt)
        {
            _accumulator += dt;
            int n = 0;
            while (_accumulator >= StepSeconds && n < maxStepsPerFrame) { _accumulator -= StepSeconds; n++; }
            if (n == maxStepsPerFrame) _accumulator = Mathf.Min(_accumulator, StepSeconds); // drop backlog
            return n;
        }

        private void Update()
        {
            int steps = Accumulate(Time.deltaTime);
            if (Physics.simulationMode != SimulationMode.Script) return;
            for (int i = 0; i < steps; i++) Physics.Simulate(StepSeconds);
        }
    }
}
