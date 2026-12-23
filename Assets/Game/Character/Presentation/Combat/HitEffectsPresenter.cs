using System.Collections.Generic;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>
    /// Hit sparks and camera shake from sim events (Design/13). Listens for HitLanded, PropDetonated and Died; spawns a spark
    /// at the event position and shakes the camera. Sparks are keyed by EventId: a replay never spawns a second spark for the
    /// same hit, and a cancelled (mispredicted) hit removes its spark and shake. Never written back to the sim.
    /// </summary>
    public sealed class HitEffectsPresenter : MonoBehaviour, ISimEventListener
    {
        [Tooltip("Optional spark prefab. When unset an empty marker object is spawned (useful for tests).")]
        [SerializeField] private GameObject sparkPrefab;
        [SerializeField] private CameraShake cameraShake;
        [SerializeField] private float sparkLifetime = 1f;
        [Tooltip("Shake amplitude (m) per reaction tier index (Flinch..Death) plus damage scale.")]
        [SerializeField] private float shakePerTier = 0.01f;
        [SerializeField] private float shakeDuration = 0.18f;
        [SerializeField] private float explosionShake = 0.12f;
        [SerializeField] private float explosionShakeDuration = 0.5f;
        [Tooltip("Only the local player's hits shake the camera: entity id of the local character (0 = any).")]
        [SerializeField] private int localEntityId;

        private readonly Dictionary<uint, GameObject> _sparks = new Dictionary<uint, GameObject>();

        public int SparksSpawned { get; private set; }
        public int LiveSparks
        {
            get { Prune(); return _sparks.Count; }
        }
        public CameraShake Shake { get => cameraShake; set => cameraShake = value; }
        public GameObject SparkPrefab { get => sparkPrefab; set => sparkPrefab = value; }
        public int LocalEntityId { get => localEntityId; set => localEntityId = value; }

        public bool HasSpark(uint eventId) => _sparks.TryGetValue(eventId, out var go) && go != null;

        public void OnSimEvent(in SimEvent e)
        {
            switch (e.Type)
            {
                case SimEventType.HitLanded:
                {
                    ReactionTier tier = SimEvents.HitLandedTier(in e);
                    if (_sparks.ContainsKey(e.EventId)) return;
                    Spawn(e.EventId, e.Position);
                    float amp = shakePerTier * Mathf.Max(1, (int)tier);
                    if (localEntityId == 0 || e.EntityId == localEntityId || SimEvents.HitLandedAttacker(in e) == localEntityId)
                        if (cameraShake != null) cameraShake.AddShake(e.EventId, amp, shakeDuration);
                    break;
                }
                case SimEventType.PropDetonated:
                    if (cameraShake != null) cameraShake.AddShake(e.EventId, explosionShake, explosionShakeDuration);
                    break;
                case SimEventType.Died:
                    if (cameraShake != null) cameraShake.AddShake(e.EventId, shakePerTier * 6f, shakeDuration * 2f);
                    break;
            }
        }

        public void OnSimEventCancelled(in SimEvent e)
        {
            if (_sparks.TryGetValue(e.EventId, out var go))
            {
                _sparks.Remove(e.EventId);
                Dispose(go);
            }
            if (cameraShake != null) cameraShake.CancelShake(e.EventId);
        }

        private void Spawn(uint id, Vector3 pos)
        {
            Prune();
            GameObject go = sparkPrefab != null ? Instantiate(sparkPrefab, pos, Quaternion.identity) : new GameObject("HitSpark");
            go.transform.position = pos;
            _sparks[id] = go;
            SparksSpawned++;
            if (Application.isPlaying) Destroy(go, sparkLifetime);
        }

        private readonly List<uint> _dead = new List<uint>();

        private void Prune()
        {
            _dead.Clear();
            foreach (var kv in _sparks) if (kv.Value == null) _dead.Add(kv.Key);
            foreach (var k in _dead) _sparks.Remove(k);
        }

        private static void Dispose(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) Destroy(go); else DestroyImmediate(go);
        }

        private void OnDestroy()
        {
            foreach (var go in _sparks.Values) Dispose(go);
            _sparks.Clear();
        }
    }
}
