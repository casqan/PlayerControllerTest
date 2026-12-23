using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Presentation
{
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
