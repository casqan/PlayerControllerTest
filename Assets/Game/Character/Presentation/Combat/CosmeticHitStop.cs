using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>
    /// Pure cosmetic freeze (Design/13): holds a pose and root transform for a duration, then eases the root back to the live
    /// (interpolated) pose over <see cref="CatchUpSeconds"/>. Used for PvP victims, whose sim is not frozen.
    /// </summary>
    public sealed class CosmeticFreeze
    {
        public enum Phase : byte { Idle, Holding, CatchUp }

        public float CatchUpSeconds = 0.12f;

        public Phase State { get; private set; }
        public uint EventId { get; private set; }
        public float HoldRemaining { get; private set; }
        public bool IsActive => State != Phase.Idle;

        private Vector3 _pos;
        private Quaternion _rot = Quaternion.identity;
        private float _catchAge;

        /// <summary>Start (or extend: the longer remaining wins, like sim hit-stop) a freeze holding the given pose.</summary>
        public void Begin(uint eventId, float holdSeconds, Vector3 pos, Quaternion rot)
        {
            if (holdSeconds <= 0f) return;
            if (State == Phase.Holding)
            {
                if (holdSeconds > HoldRemaining) { HoldRemaining = holdSeconds; EventId = eventId; }
                return;
            }
            // From catch-up: hold where the character currently is (the last resolved pose).
            State = Phase.Holding;
            HoldRemaining = holdSeconds;
            EventId = eventId;
            _pos = pos;
            _rot = rot;
        }

        /// <summary>Drop the freeze at once (the hit was mispredicted).</summary>
        public void Cancel(uint eventId)
        {
            if (State != Phase.Idle && EventId == eventId) State = Phase.Idle;
        }

        public void Step(float dt)
        {
            if (State == Phase.Holding)
            {
                HoldRemaining -= dt;
                if (HoldRemaining <= 0f)
                {
                    State = Phase.CatchUp;
                    _catchAge = 0f;
                    HoldRemaining = 0f;
                }
            }
            else if (State == Phase.CatchUp)
            {
                _catchAge += dt;
                if (_catchAge >= CatchUpSeconds) State = Phase.Idle;
            }
        }

        /// <summary>Pose to display given the live interpolated pose.</summary>
        public void Resolve(Vector3 livePos, Quaternion liveRot, out Vector3 pos, out Quaternion rot)
        {
            switch (State)
            {
                case Phase.Holding:
                    pos = _pos; rot = _rot; return;
                case Phase.CatchUp:
                {
                    float t = CatchUpSeconds <= 0f ? 1f : Mathf.Clamp01(_catchAge / CatchUpSeconds);
                    t = t * t * (3f - 2f * t);
                    pos = Vector3.Lerp(_pos, livePos, t);
                    rot = Quaternion.Slerp(_rot, liveRot, t);
                    return;
                }
                default:
                    pos = livePos; rot = liveRot; return;
            }
        }

        /// <summary>Animator speed multiplier: 0 while holding, 1 otherwise.</summary>
        public float AnimatorSpeed => State == Phase.Holding ? 0f : 1f;
    }

    /// <summary>
    /// Cosmetic hit-stop for characters whose sim is NOT frozen (PvP victims: <see cref="SimEventType.HitStopStarted"/> with
    /// <c>Param1 != 0</c>). Freezes the Animator pose and the interpolated root together, then the root catches up. Runs after
    /// <see cref="CharacterPresenter.Present"/> placed the transform. Sim hit-stop (PvE) needs nothing here: the sim itself freezes.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class CosmeticHitStop : MonoBehaviour, ISimEventListener
    {
        public const float TickSeconds = 1f / 60f;

        [SerializeField] private int entityId;
        [SerializeField] private Animator animator;
        [SerializeField] private float catchUpSeconds = 0.12f;

        private readonly CosmeticFreeze _freeze = new CosmeticFreeze();
        private bool _animatorHeld;

        public CosmeticFreeze Freeze => _freeze;
        public int EntityId => entityId;
        public void Bind(int id) => entityId = id;

        private bool _init;

        private void Awake() => EnsureInit();

        private void EnsureInit()
        {
            if (_init) return;
            _init = true;
            _freeze.CatchUpSeconds = catchUpSeconds;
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
            if (e.Type != SimEventType.HitStopStarted || e.EntityId != ResolveId()) return;
            if (e.Param1 == 0) return; // sim-frozen victim: the sim already holds pose and root
            _freeze.Begin(e.EventId, e.Param0 * TickSeconds, transform.position, transform.rotation);
        }

        public void OnSimEventCancelled(in SimEvent e)
        {
            if (e.Type == SimEventType.HitStopStarted) _freeze.Cancel(e.EventId);
        }

        private void LateUpdate() => Tick(Time.deltaTime);

        /// <summary>One presentation frame (public for tests).</summary>
        public void Tick(float dt)
        {
            EnsureInit();
            if (_freeze.IsActive)
            {
                _freeze.Resolve(transform.position, transform.rotation, out var p, out var r);
                transform.SetPositionAndRotation(p, r);
                _freeze.Step(dt);
            }
            bool hold = _freeze.State == CosmeticFreeze.Phase.Holding;
            if (animator != null && hold != _animatorHeld)
            {
                // A disabled Animator keeps the last evaluated bone pose, which is the frozen pose.
                animator.enabled = !hold;
                _animatorHeld = hold;
            }
        }
    }
}
