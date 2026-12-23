using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Presentation
{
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
}
