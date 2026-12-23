using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>
    /// Pure envelope of the cosmetic flinch (Design/13: Flinch is a cosmetic additive upper-body layer, never a sim action).
    /// Each kick rises over <see cref="RiseSeconds"/> and decays over <see cref="DecaySeconds"/>; kicks are keyed by
    /// <see cref="SimEvent.EventId"/> so a mispredicted hit can be cancelled after a replay and a replayed one is not added twice.
    /// </summary>
    public sealed class FlinchEnvelope
    {
        public const int MaxKicks = 4;

        private struct Kick
        {
            public bool Used;
            public uint EventId;
            public float Age;
            public float Strength;
            public Vector3 Direction;
        }

        private readonly Kick[] _kicks = new Kick[MaxKicks];

        public float RiseSeconds = 0.05f;
        public float DecaySeconds = 0.30f;

        /// <summary>Combined weight 0..1.</summary>
        public float Weight { get; private set; }

        /// <summary>Weighted push direction (world, planar, unit length while <see cref="Weight"/> &gt; 0).</summary>
        public Vector3 Direction { get; private set; } = Vector3.back;

        public int ActiveKicks
        {
            get
            {
                int n = 0;
                foreach (var k in _kicks) if (k.Used) n++;
                return n;
            }
        }

        public bool Contains(uint eventId)
        {
            foreach (var k in _kicks) if (k.Used && k.EventId == eventId) return true;
            return false;
        }

        /// <summary>Add a kick. Ignored if the event id is already present. Oldest kick is replaced when full.</summary>
        public void Add(uint eventId, float strength, Vector3 direction)
        {
            if (Contains(eventId)) return;
            int slot = -1, oldest = 0;
            for (int i = 0; i < MaxKicks; i++)
            {
                if (!_kicks[i].Used) { slot = i; break; }
                if (_kicks[i].Age > _kicks[oldest].Age) oldest = i;
            }
            if (slot < 0) slot = oldest;
            direction.y = 0f;
            if (direction.sqrMagnitude < 1e-6f) direction = Vector3.back;
            _kicks[slot] = new Kick { Used = true, EventId = eventId, Age = 0f, Strength = Mathf.Clamp01(strength), Direction = direction.normalized };
            Recompute();
        }

        public void Cancel(uint eventId)
        {
            for (int i = 0; i < MaxKicks; i++)
                if (_kicks[i].Used && _kicks[i].EventId == eventId) _kicks[i].Used = false;
            Recompute();
        }

        public void Clear()
        {
            for (int i = 0; i < MaxKicks; i++) _kicks[i].Used = false;
            Recompute();
        }

        public void Advance(float dt)
        {
            for (int i = 0; i < MaxKicks; i++)
            {
                if (!_kicks[i].Used) continue;
                _kicks[i].Age += dt;
                if (_kicks[i].Age >= RiseSeconds + DecaySeconds) _kicks[i].Used = false;
            }
            Recompute();
        }

        private float Profile(float age)
        {
            if (age < RiseSeconds) return RiseSeconds <= 0f ? 1f : age / RiseSeconds;
            float d = (age - RiseSeconds) / Mathf.Max(1e-4f, DecaySeconds);
            return Mathf.Clamp01(1f - d);
        }

        private void Recompute()
        {
            float total = 0f;
            Vector3 dir = Vector3.zero;
            foreach (var k in _kicks)
            {
                if (!k.Used) continue;
                float w = Profile(k.Age) * k.Strength;
                total += w;
                dir += k.Direction * w;
            }
            Weight = Mathf.Clamp01(total);
            if (dir.sqrMagnitude > 1e-8f) Direction = dir.normalized;
        }
    }

    /// <summary>
    /// Cosmetic flinch recoil, driven by <see cref="SimEventType.HitLanded"/> events whose tier is Flinch (Design/13). Rolls the
    /// spine/chest bone away from the hit as an additive offset applied in LateUpdate (after the Animator and the Playables graph,
    /// so it layers over any action/locomotion pose without touching <see cref="CharacterAnimationGraph"/>). Reads events only.
    /// </summary>
    [DefaultExecutionOrder(900)]
    public sealed class FlinchLayer : MonoBehaviour, ISimEventListener
    {
        [SerializeField] private int entityId;
        [SerializeField] private Animator animator;
        [Tooltip("Bone that recoils (humanoid chest, else spine).")]
        [SerializeField] private Transform bone;
        [SerializeField] private float maxAngleDegrees = 18f;
        [SerializeField] private float strength = 1f;
        [SerializeField] private float riseSeconds = 0.05f;
        [SerializeField] private float decaySeconds = 0.30f;

        private readonly FlinchEnvelope _env = new FlinchEnvelope();

        public int EntityId => entityId;
        public float Weight => _env.Weight;
        public FlinchEnvelope Envelope => _env;
        public Transform Bone { get => bone; set => bone = value; }

        public void Bind(int id) => entityId = id;

        private void Awake()
        {
            _env.RiseSeconds = riseSeconds;
            _env.DecaySeconds = decaySeconds;
            if (animator == null) animator = GetComponentInChildren<Animator>();
        }

        private int ResolveId()
        {
            if (entityId == 0)
            {
                var p = GetComponentInParent<CharacterPresenter>();
                if (p != null) entityId = p.EntityId;
            }
            return entityId;
        }

        public void OnSimEvent(in SimEvent e)
        {
            if (e.Type != SimEventType.HitLanded || e.EntityId != ResolveId()) return;
            if (SimEvents.HitLandedTier(in e) != ReactionTier.Flinch) return;
            Vector3 away = transform.position - e.Position;
            _env.Add(e.EventId, strength, away);
        }

        public void OnSimEventCancelled(in SimEvent e)
        {
            if (e.Type == SimEventType.HitLanded) _env.Cancel(e.EventId);
        }

        private void LateUpdate()
        {
            _env.Advance(Time.deltaTime);
            if (_env.Weight <= 0f) return;
            if (bone == null && animator != null && animator.isHuman)
                bone = animator.GetBoneTransform(HumanBodyBones.Chest) ?? animator.GetBoneTransform(HumanBodyBones.Spine);
            if (bone == null) return;
            // Lean away from the hit: rotate about the axis perpendicular to the push direction.
            Vector3 axis = Vector3.Cross(Vector3.up, _env.Direction);
            bone.rotation = Quaternion.AngleAxis(_env.Weight * maxAngleDegrees, axis) * bone.rotation;
        }
    }
}
