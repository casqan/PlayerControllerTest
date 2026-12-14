using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.DebugTools
{
    /// <summary>
    /// Deterministic "bot" input for soak / determinism tests and debug dummies: a pure function of (seed, tick), so it
    /// keeps no state and produces the same stream on every run. Time is cut into segments of 20–140 ticks; each segment
    /// picks a behaviour (idle, walk, run, sprint via held Dodge, jump / sprint-jump, turning run, short Dodge taps)
    /// with a random stick direction and camera yaw that may drift during the segment.
    /// </summary>
    public sealed class SeededInputScript : IInputSource
    {
        private readonly ulong _seed;

        public SeededInputScript(ulong seed) => _seed = seed;

        public TickInput Sample(int tick) => Generate(_seed, tick);

        public static TickInput Generate(ulong seed, int tick)
        {
            // Time is cut into 160-tick slots; slot k plays one behaviour for a seeded length, then idles (O(1) lookup).
            const int slot = 160;
            int k = tick / slot;
            int t = tick - k * slot;
            ulong h = Mix(seed ^ ((ulong)(uint)k * 0x9E3779B97F4A7C15UL));
            int length = 20 + (int)(h % 121);
            var input = new TickInput();

            float yaw0 = (Mix(h + 1) % 3600) / 10f;
            float yawDrift = ((int)(Mix(h + 2) % 241) - 120) / 60f; // -2..2 deg per tick
            input.CameraYawDegrees = yaw0 + yawDrift * t;
            input.CameraPitchDegrees = 15f;

            if (t >= length) return input; // idle tail of the slot

            float angle = (Mix(h + 3) % 3600) / 10f * Mathf.Deg2Rad;
            var dir = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            int behaviour = (int)(Mix(h + 4) % 8);
            switch (behaviour)
            {
                case 0: // idle
                    break;
                case 1: // walk
                    input.Move = dir * 0.35f;
                    break;
                case 2: // run
                    input.Move = dir;
                    break;
                case 3: // sprint (hold Dodge)
                    input.Move = dir;
                    input.SetHeld(InputButton.Dodge, true);
                    break;
                case 4: // run + jump with variable height
                    input.Move = dir;
                    input.SetHeld(InputButton.Jump, t >= 10 && t < 10 + 3 + (int)(Mix(h + 5) % 25));
                    break;
                case 5: // sprint-jump
                    input.Move = dir;
                    input.SetHeld(InputButton.Dodge, true);
                    input.SetHeld(InputButton.Jump, t >= 40 && t < 60);
                    break;
                case 6: // turning run: stick rotates
                {
                    float a = angle + t * 0.08f;
                    input.Move = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                    break;
                }
                default: // Dodge taps + repeated jumps in place
                    input.SetHeld(InputButton.Dodge, (t / 7) % 2 == 0);
                    input.SetHeld(InputButton.Jump, (t / 30) % 2 == 1 && t % 30 < 6);
                    input.Move = (t / 15) % 2 == 0 ? dir * 0.6f : Vector2.zero;
                    break;
            }
            return input;
        }

        private static ulong Mix(ulong z)
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
