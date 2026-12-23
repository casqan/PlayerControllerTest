using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>Pure shake envelope: a few decaying impulses keyed by EventId (cancellable after a replay).</summary>
    public sealed class ShakeEnvelope
    {
        public const int MaxShakes = 8;

        private struct Shake { public bool Used; public uint EventId; public float Amplitude, Duration, Age; }

        private readonly Shake[] _shakes = new Shake[MaxShakes];

        public bool Contains(uint eventId)
        {
            foreach (var s in _shakes) if (s.Used && s.EventId == eventId) return true;
            return false;
        }

        public int Active
        {
            get { int n = 0; foreach (var s in _shakes) if (s.Used) n++; return n; }
        }

        public void Add(uint eventId, float amplitude, float duration)
        {
            if (Contains(eventId) || amplitude <= 0f || duration <= 0f) return;
            int slot = -1, weakest = 0;
            for (int i = 0; i < MaxShakes; i++)
            {
                if (!_shakes[i].Used) { slot = i; break; }
                if (Remaining(_shakes[i]) < Remaining(_shakes[weakest])) weakest = i;
            }
            if (slot < 0) slot = weakest;
            _shakes[slot] = new Shake { Used = true, EventId = eventId, Amplitude = amplitude, Duration = duration };
        }

        public void Cancel(uint eventId)
        {
            for (int i = 0; i < MaxShakes; i++)
                if (_shakes[i].Used && _shakes[i].EventId == eventId) _shakes[i].Used = false;
        }

        public void Advance(float dt)
        {
            for (int i = 0; i < MaxShakes; i++)
            {
                if (!_shakes[i].Used) continue;
                _shakes[i].Age += dt;
                if (_shakes[i].Age >= _shakes[i].Duration) _shakes[i].Used = false;
            }
        }

        private static float Remaining(in Shake s) => s.Amplitude * Mathf.Clamp01(1f - s.Age / s.Duration);

        /// <summary>Current amplitude (sum of linearly decaying impulses).</summary>
        public float Amplitude
        {
            get
            {
                float a = 0f;
                foreach (var s in _shakes) if (s.Used) a += Remaining(s);
                return a;
            }
        }
    }

    /// <summary>
    /// Cosmetic camera shake: adds a decaying offset to the output camera after the Cinemachine brain has positioned it
    /// (the brain rewrites the transform every frame, so the offset never accumulates). Driven by <see cref="HitEffectsPresenter"/>.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class CameraShake : MonoBehaviour
    {
        [Tooltip("Camera transform to shake (the one with the CinemachineBrain). Defaults to Camera.main.")]
        [SerializeField] private Transform target;
        [SerializeField] private float frequency = 28f;

        private readonly ShakeEnvelope _env = new ShakeEnvelope();

        public ShakeEnvelope Envelope => _env;
        public float Amplitude => _env.Amplitude;
        public Transform Target { get => target; set => target = value; }

        public void AddShake(uint eventId, float amplitude, float duration) => _env.Add(eventId, amplitude, duration);
        public void CancelShake(uint eventId) => _env.Cancel(eventId);

        private void LateUpdate()
        {
            _env.Advance(Time.deltaTime);
            float a = _env.Amplitude;
            if (a <= 0f) return;
            if (target == null && Camera.main != null) target = Camera.main.transform;
            if (target == null) return;
            float t = Time.time * frequency;
            Vector3 off = new Vector3(Mathf.PerlinNoise(t, 0.37f) - 0.5f, Mathf.PerlinNoise(0.91f, t) - 0.5f, 0f) * (2f * a);
            target.position += target.TransformVector(off);
        }
    }
}
