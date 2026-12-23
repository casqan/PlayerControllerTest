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

    /// <summary>
    /// Kinematic proxy that lets a character shove cosmetic (non-sim) props. It follows the character's visual transform on the
    /// <c>Character</c> layer, which KCC ignores; the layer matrix must let it collide with <c>CosmeticProp</c>. Props never
    /// push the character back (hard rule 13).
    /// </summary>
    public sealed class CosmeticShoveProxy : MonoBehaviour
    {
        [SerializeField] private string layerName = "Character";
        [SerializeField] private float radius = 0.4f;
        [SerializeField] private float height = 1.8f;

        private Rigidbody _body;
        private CapsuleCollider _capsule;

        public Rigidbody Body { get { Build(); return _body; } }
        public CapsuleCollider Capsule { get { Build(); return _capsule; } }

        private void Awake() => Build();

        public void Build()
        {
            if (_body != null) return;
            var go = new GameObject("CosmeticShoveProxy");
            go.transform.SetParent(transform, false);
            int layer = LayerMask.NameToLayer(layerName);
            if (layer >= 0) go.layer = layer;
            _capsule = go.AddComponent<CapsuleCollider>();
            _capsule.radius = radius;
            _capsule.height = height;
            _capsule.center = new Vector3(0f, height * 0.5f, 0f);
            _body = go.AddComponent<Rigidbody>();
            _body.isKinematic = true;
            _body.useGravity = false;
            _body.interpolation = RigidbodyInterpolation.None;
        }

        private void Update()
        {
            if (_body == null) return;
            // Move (not teleport) so the solver derives the proxy velocity from the displacement.
            _body.MovePosition(transform.position);
            _body.MoveRotation(transform.rotation);
        }
    }

    /// <summary>
    /// <see cref="SimEventType.PropDetonated"/> makes cosmetic rigidbody props fly: <c>AddExplosionForce</c> at the event position
    /// within the event radius (<c>ParamF0</c>). One-shot per EventId (the event presenter dedups replays); a cancelled
    /// detonation cannot be undone, which is harmless for cosmetic debris.
    /// </summary>
    public sealed class CosmeticExplosionResponder : MonoBehaviour, ISimEventListener
    {
        [SerializeField] private LayerMask cosmeticMask = ~0;
        [SerializeField] private float force = 8f;
        [SerializeField] private float upwardsModifier = 0.5f;

        private readonly Collider[] _hits = new Collider[64];
        private readonly System.Collections.Generic.HashSet<Rigidbody> _seen = new System.Collections.Generic.HashSet<Rigidbody>();

        public LayerMask CosmeticMask { get => cosmeticMask; set => cosmeticMask = value; }
        public float Force { get => force; set => force = value; }

        public void OnSimEvent(in SimEvent e)
        {
            if (e.Type == SimEventType.PropDetonated) ApplyExplosion(e.Position, e.ParamF0);
        }

        public void OnSimEventCancelled(in SimEvent e) { }

        /// <summary>Returns the number of rigidbodies pushed.</summary>
        public int ApplyExplosion(Vector3 position, float radius)
        {
            if (radius <= 0f) return 0;
            int n = Physics.OverlapSphereNonAlloc(position, radius, _hits, cosmeticMask, QueryTriggerInteraction.Ignore);
            _seen.Clear();
            int pushed = 0;
            for (int i = 0; i < n; i++)
            {
                Rigidbody rb = _hits[i].attachedRigidbody;
                if (rb == null || rb.isKinematic || !_seen.Add(rb)) continue;
                rb.AddExplosionForce(force, position, radius, upwardsModifier, ForceMode.Impulse);
                pushed++;
            }
            return pushed;
        }
    }
}
