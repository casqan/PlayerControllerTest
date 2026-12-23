using System;
using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Presentation;
using Game.Character.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Character.Runtime
{
    /// <summary>
    /// M3 scene composition (task 07a): spawns the training dummies and explosive barrels into the sim through the
    /// <see cref="LocalTickRunner"/>, gives each its presenter / collider binder, and registers the combat presentation
    /// listeners (flinch, cosmetic hit-stop, ragdoll, hit effects, cosmetic explosions) with the event presenter.
    /// Press <c>R</c> to respawn dead dummies and detonated barrels (debug). Holds no gameplay state: everything that affects
    /// the sim lives in <c>WorldState</c>.
    /// </summary>
    public sealed class CombatSceneSetup : MonoBehaviour
    {
        [Serializable]
        public class DummySlot
        {
            public GameObject prefab;
            public Transform spawn;
            public CharacterArchetypeDefinition archetype;
            public byte team = 2;
        }

        [Serializable]
        public class BarrelSlot
        {
            public GameObject prefab;
            public Transform spawn;
            public PropDefinition definition;
        }

        [SerializeField] private LocalTickRunner runner;
        [SerializeField] private CharacterPresenter playerPresenter;
        [SerializeField] private List<DummySlot> dummies = new List<DummySlot>();
        [SerializeField] private List<BarrelSlot> barrels = new List<BarrelSlot>();
        [Tooltip("Scene-wide listeners (HitEffectsPresenter, CosmeticExplosionResponder, ...).")]
        [SerializeField] private List<MonoBehaviour> sceneListeners = new List<MonoBehaviour>();

        private sealed class LiveDummy
        {
            public DummySlot Slot;
            public int EntityId;
            public GameObject Instance;
            public RagdollSwap Ragdoll;
        }

        private sealed class LiveBarrel
        {
            public BarrelSlot Slot;
            public int PropId;
            public GameObject Instance;
            public SimPropColliderBinder Binder;
        }

        private readonly List<LiveDummy> _dummies = new List<LiveDummy>();
        private readonly List<LiveBarrel> _barrels = new List<LiveBarrel>();

        public IReadOnlyList<int> DummyEntityIds
        {
            get
            {
                var ids = new List<int>();
                foreach (LiveDummy d in _dummies) ids.Add(d.EntityId);
                return ids;
            }
        }

        public IReadOnlyList<int> BarrelPropIds
        {
            get
            {
                var ids = new List<int>();
                foreach (LiveBarrel b in _barrels) ids.Add(b.PropId);
                return ids;
            }
        }

        private void Start()
        {
            if (runner == null) runner = FindFirstObjectByType<LocalTickRunner>();
            if (runner == null || !runner.IsInitialized)
            {
                Debug.LogError($"{nameof(CombatSceneSetup)}: no initialized LocalTickRunner.", this);
                return;
            }

            BindPlayer();
            foreach (DummySlot slot in dummies) SpawnDummy(slot);
            foreach (BarrelSlot slot in barrels) SpawnBarrel(slot);
            foreach (MonoBehaviour l in sceneListeners)
                if (l is ISimEventListener listener) runner.AddEventListener(listener);
            foreach (MonoBehaviour l in sceneListeners)
                if (l is HitEffectsPresenter fx) fx.LocalEntityId = runner.PlayerEntityId;
            runner.SyncPhysics();
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.rKey.wasPressedThisFrame) RespawnAll();
        }

        /// <summary>Debug: bring back dead dummies and detonated barrels.</summary>
        public void RespawnAll()
        {
            foreach (LiveDummy d in _dummies)
            {
                ref CharacterState c = ref runner.Runner.World.Character(d.EntityId);
                if ((c.Flags & CharacterFlags.Dead) == 0) continue;
                Respawn(d);
            }

            foreach (LiveBarrel b in _barrels)
            {
                if (runner.Runner.World.Prop(b.PropId).IsSolid) continue;
                b.Binder.Release();
                Destroy(b.Instance);
                SpawnBarrelInto(b);
            }
        }

        private void Respawn(LiveDummy d)
        {
            Transform t = d.Slot.spawn;
            int arch = d.Slot.archetype != null ? d.Slot.archetype.StableId : 0;
            d.Ragdoll?.Restore();
            runner.RespawnCharacter(d.EntityId, t.position, Quaternion.Euler(0f, t.eulerAngles.y, 0f), d.Slot.team, 0, arch);
        }

        private void BindPlayer()
        {
            if (playerPresenter == null) return;
            int id = runner.PlayerEntityId;
            foreach (FlinchLayer l in playerPresenter.GetComponentsInChildren<FlinchLayer>(true)) { l.Bind(id); runner.AddEventListener(l); }
            foreach (CosmeticHitStop l in playerPresenter.GetComponentsInChildren<CosmeticHitStop>(true)) { l.Bind(id); runner.AddEventListener(l); }
            foreach (RagdollSwap l in playerPresenter.GetComponentsInChildren<RagdollSwap>(true)) { l.Bind(id); runner.AddEventListener(l); }
        }

        private void SpawnDummy(DummySlot slot)
        {
            if (slot.prefab == null || slot.spawn == null) return;
            int arch = slot.archetype != null ? slot.archetype.StableId : 0;
            Transform t = slot.spawn;
            int id = runner.SpawnCharacter(t.position, Quaternion.Euler(0f, t.eulerAngles.y, 0f), slot.team, 0, 0, arch);
            GameObject go = Instantiate(slot.prefab, t.position, t.rotation);
            go.name = slot.prefab.name + "_" + id;
            var presenter = go.GetComponentInChildren<CharacterPresenter>();
            runner.AddPresenter(presenter, id);
            foreach (FlinchLayer l in go.GetComponentsInChildren<FlinchLayer>(true)) { l.Bind(id); runner.AddEventListener(l); }
            foreach (CosmeticHitStop l in go.GetComponentsInChildren<CosmeticHitStop>(true)) { l.Bind(id); runner.AddEventListener(l); }
            RagdollSwap rag = null;
            foreach (RagdollSwap l in go.GetComponentsInChildren<RagdollSwap>(true)) { l.Bind(id); runner.AddEventListener(l); rag = l; }
            _dummies.Add(new LiveDummy { Slot = slot, EntityId = id, Instance = go, Ragdoll = rag });
        }

        private void SpawnBarrel(BarrelSlot slot)
        {
            if (slot.prefab == null || slot.spawn == null || slot.definition == null) return;
            var b = new LiveBarrel { Slot = slot };
            SpawnBarrelInto(b);
            _barrels.Add(b);
        }

        private void SpawnBarrelInto(LiveBarrel b)
        {
            Transform t = b.Slot.spawn;
            Quaternion rot = Quaternion.Euler(0f, t.eulerAngles.y, 0f);
            int propId = runner.SpawnProp(b.Slot.definition, t.position, rot);
            if (propId == 0)
            {
                Debug.LogError($"{nameof(CombatSceneSetup)}: could not spawn prop '{b.Slot.definition.name}'.", this);
                return;
            }

            b.PropId = propId;
            b.Instance = Instantiate(b.Slot.prefab, t.position, rot);
            b.Instance.name = b.Slot.prefab.name + "_" + propId;
            b.Binder = b.Instance.GetComponent<SimPropColliderBinder>();
            b.Binder.Bind(runner, propId);
        }
    }
}
