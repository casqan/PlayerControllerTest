using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>
    /// Death-only ragdoll (Design/13): on <see cref="SimEventType.Died"/> the Animator is switched off and the authored ragdoll
    /// rigidbodies take over, seeded with the death impulse. Cosmetic only: the sim body stays a corpse. A cancelled
    /// <c>Died</c> (mispredicted death) restores the saved bone pose and the Animator. Needs a ragdoll authored on the model
    /// (rigidbodies + colliders under <see cref="ModelRoot"/>, e.g. via Unity's Ragdoll wizard); without one it only freezes the pose.
    /// </summary>
    public sealed class RagdollSwap : MonoBehaviour, ISimEventListener
    {
        [SerializeField] private int entityId;
        [SerializeField] private Animator animator;
        [Tooltip("Root of the skinned model (parent of the ragdoll bones). Defaults to the Animator's transform.")]
        [SerializeField] private Transform modelRoot;
        [Tooltip("Detach the model from the sim-driven root on death so the corpse root cannot drag the ragdoll.")]
        [SerializeField] private bool detachOnDeath = true;
        [SerializeField] private float impulseScale = 0.05f;

        private Rigidbody[] _bodies;
        private Collider[] _colliders;
        private Transform[] _bones;
        private Vector3[] _savedPos;
        private Quaternion[] _savedRot;
        private Transform _savedParent;
        private bool _animatorWasEnabled = true;

        public bool IsRagdolled { get; private set; }
        public uint DeathEventId { get; private set; }
        public int BodyCount { get { if (_bodies == null) Capture(); return _bodies.Length; } }
        public Transform ModelRoot => modelRoot;
        public int EntityId => entityId;
        public void Bind(int id) => entityId = id;

        private void Awake() => Capture();

        private void Capture()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (modelRoot == null) modelRoot = animator != null ? animator.transform : transform;
            _bodies = modelRoot.GetComponentsInChildren<Rigidbody>(true);
            var cols = new System.Collections.Generic.List<Collider>();
            foreach (var b in _bodies)
            {
                b.isKinematic = true;
                b.detectCollisions = false;
                foreach (var c in b.GetComponents<Collider>()) cols.Add(c);
            }
            _colliders = cols.ToArray();
            foreach (var c in _colliders) c.enabled = false;
            _bones = modelRoot.GetComponentsInChildren<Transform>(true);
            _savedPos = new Vector3[_bones.Length];
            _savedRot = new Quaternion[_bones.Length];
            _savedParent = modelRoot.parent;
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
            if (e.Type != SimEventType.Died || e.EntityId != ResolveId() || IsRagdolled) return;
            Vector3 push = -transform.forward * (e.ParamF0 * impulseScale);
            Swap(e.EventId, push);
        }

        public void OnSimEventCancelled(in SimEvent e)
        {
            if (e.Type == SimEventType.Died && IsRagdolled && e.EventId == DeathEventId) Restore();
        }

        /// <summary>Switch to the ragdoll (public for tests and for a debug "kill" tool).</summary>
        public void Swap(uint eventId, Vector3 velocityChange)
        {
            if (IsRagdolled) return;
            if (_bodies == null) Capture();
            for (int i = 0; i < _bones.Length; i++)
            {
                _savedPos[i] = _bones[i].localPosition;
                _savedRot[i] = _bones[i].localRotation;
            }
            if (animator != null) { _animatorWasEnabled = animator.enabled; animator.enabled = false; }
            if (detachOnDeath && modelRoot != transform) modelRoot.SetParent(null, true);
            foreach (var c in _colliders) c.enabled = true;
            foreach (var b in _bodies)
            {
                b.detectCollisions = true;
                b.isKinematic = false;
                b.linearVelocity = velocityChange;
            }
            IsRagdolled = true;
            DeathEventId = eventId;
        }

        /// <summary>Undo <see cref="Swap"/> (mispredicted death).</summary>
        public void Restore()
        {
            if (!IsRagdolled) return;
            foreach (var b in _bodies)
            {
                b.linearVelocity = Vector3.zero;
                b.angularVelocity = Vector3.zero;
                b.isKinematic = true;
                b.detectCollisions = false;
            }
            foreach (var c in _colliders) c.enabled = false;
            if (detachOnDeath && modelRoot != transform) modelRoot.SetParent(_savedParent, false);
            for (int i = 0; i < _bones.Length; i++)
            {
                _bones[i].localPosition = _savedPos[i];
                _bones[i].localRotation = _savedRot[i];
            }
            if (animator != null) animator.enabled = _animatorWasEnabled;
            IsRagdolled = false;
        }
    }
}
