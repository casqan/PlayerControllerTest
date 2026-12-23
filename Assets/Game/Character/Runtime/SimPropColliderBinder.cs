using Game.Character.Presentation;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Runtime
{
    /// <summary>
    /// Scene glue for one sim prop (explosive barrel; M3 task 07a). Registers the prop's solid collider (SimProp layer) with the
    /// KCC motor, whose per-tick sync makes it a pure function of <c>WorldState.Props</c>; shows or hides the visual from the sim
    /// prop state (polled, so a rollback that un-destroys a barrel brings it back) and spawns an explosion effect on
    /// <see cref="SimEventType.PropDetonated"/>. Never writes sim state.
    /// </summary>
    public sealed class SimPropColliderBinder : MonoBehaviour, ISimEventListener
    {
        [Tooltip("Solid collider KCC collides with (must be on the SimProp layer).")]
        [SerializeField] private Collider solidCollider;
        [Tooltip("Visual root hidden while the prop is destroyed.")]
        [SerializeField] private GameObject visual;
        [Tooltip("Optional explosion effect prefab spawned at the detonation.")]
        [SerializeField] private GameObject explosionPrefab;
        [SerializeField] private float explosionLifetime = 3f;

        private LocalTickRunner _runner;
        private int _propId;
        private int _explosions;

        public int PropId => _propId;
        public Collider SolidCollider => solidCollider;
        public bool VisualVisible => visual == null || visual.activeSelf;
        public int ExplosionsSpawned => _explosions;

        /// <summary>Bind to sim prop <paramref name="propId"/> (already spawned in the world).</summary>
        public void Bind(LocalTickRunner runner, int propId)
        {
            _runner = runner;
            _propId = propId;
            if (solidCollider == null) solidCollider = GetComponentInChildren<Collider>();
            runner.Motor.RegisterPropCollider(propId, solidCollider);
            runner.AddEventListener(this);
            runner.SyncPhysics();
        }

        private void Update()
        {
            if (_runner == null || !_runner.IsInitialized || visual == null) return;
            bool solid = _runner.Runner.World.Prop(_propId).IsSolid;
            if (visual.activeSelf != solid) visual.SetActive(solid);
        }

        public void OnSimEvent(in SimEvent e)
        {
            if (e.Type != SimEventType.PropDetonated || e.EntityId != -_propId) return;
            _explosions++;
            if (explosionPrefab == null) return;
            GameObject go = Instantiate(explosionPrefab, e.Position + Vector3.up * 0.5f, Quaternion.identity);
            Destroy(go, explosionLifetime);
        }

        public void OnSimEventCancelled(in SimEvent e) { }

        /// <summary>Unregister the collider now (a replacement may reuse the prop id before this object is destroyed).</summary>
        public void Release()
        {
            if (_runner != null && _runner.Motor != null) _runner.Motor.UnregisterPropCollider(_propId);
            _runner = null;
        }

        private void OnDestroy() => Release();
    }
}
