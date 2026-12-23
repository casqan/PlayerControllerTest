using Game.Character.Presentation;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;

namespace Game.Character.Tests
{
    public class CombatPresentationTests
    {
        private readonly System.Collections.Generic.List<GameObject> _gos = new System.Collections.Generic.List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in _gos) if (g != null) Object.DestroyImmediate(g);
            _gos.Clear();
        }

        private GameObject Go(string n)
        {
            var g = new GameObject(n);
            _gos.Add(g);
            return g;
        }

        private static SimEventBuffer Buf(params SimEvent[] events)
        {
            var b = new SimEventBuffer();
            foreach (var e in events) SimEvents.Emit(ref b, e);
            return b;
        }

        private static SimEvent Hit(int tick, int victim, int attacker, ReactionTier tier, Vector3 pos, int seq = 0) =>
            SimEvents.Create(tick, SimEventType.HitLanded, victim, pos, 5, SimEvents.CombatWindowKey(attacker, 0), seq,
                param1: SimEvents.PackHitLanded(tier, attacker));

        [Test]
        public void HitSpark_SpawnsOnce_AndReplayDoesNotDuplicate_AndCancelRemoves()
        {
            var host = Go("fx");
            var fx = host.AddComponent<HitEffectsPresenter>();
            var presenter = new SimEventPresenter(16);
            presenter.AddListener(fx);

            var hit = Hit(10, 2, 1, ReactionTier.Flinch, new Vector3(1, 1, 0));
            presenter.Present(10, Buf(hit));
            Assert.AreEqual(1, fx.SparksSpawned);
            Assert.IsTrue(fx.HasSpark(hit.EventId));

            presenter.Present(10, Buf(hit)); // replay with the same event
            Assert.AreEqual(1, fx.SparksSpawned, "replayed tick must not double the spark");

            presenter.Present(10, Buf()); // mispredicted: the hit vanished
            Assert.IsFalse(fx.HasSpark(hit.EventId));
            Assert.AreEqual(0, fx.LiveSparks);
        }

        [Test]
        public void HitShake_AddedAndCancelledWithEvent()
        {
            var host = Go("fx");
            var fx = host.AddComponent<HitEffectsPresenter>();
            var shake = host.AddComponent<CameraShake>();
            fx.Shake = shake;
            var hit = Hit(3, 2, 1, ReactionTier.Knockback, Vector3.zero);
            fx.OnSimEvent(in hit);
            Assert.Greater(shake.Amplitude, 0f);
            fx.OnSimEventCancelled(in hit);
            Assert.AreEqual(0f, shake.Amplitude);
        }

        [Test]
        public void ExplosionEvent_ShakesCamera()
        {
            var host = Go("fx");
            var fx = host.AddComponent<HitEffectsPresenter>();
            var shake = host.AddComponent<CameraShake>();
            fx.Shake = shake;
            var e = SimEvents.Create(4, SimEventType.PropDetonated, -1, Vector3.zero);
            fx.OnSimEvent(in e);
            Assert.Greater(shake.Amplitude, 0f);
        }

        [Test]
        public void Flinch_WeightRisesThenDecays_AndIgnoresOtherTiersAndEntities()
        {
            var host = Go("c");
            var flinch = host.AddComponent<FlinchLayer>();
            flinch.Bind(2);
            var heavy = Hit(1, 2, 1, ReactionTier.Knockback, Vector3.zero);
            var other = Hit(1, 3, 1, ReactionTier.Flinch, Vector3.zero);
            flinch.OnSimEvent(in heavy);
            flinch.OnSimEvent(in other);
            Assert.AreEqual(0f, flinch.Weight);

            var hit = Hit(2, 2, 1, ReactionTier.Flinch, new Vector3(0, 0, 1));
            flinch.OnSimEvent(in hit);
            var env = flinch.Envelope;
            env.RiseSeconds = 0.1f; env.DecaySeconds = 0.4f;
            Assert.AreEqual(0f, env.Weight, 1e-4f); // age 0
            env.Advance(0.05f);
            float mid = env.Weight;
            env.Advance(0.05f);
            float peak = env.Weight;
            env.Advance(0.2f);
            float decayed = env.Weight;
            Assert.Less(mid, peak);
            Assert.AreEqual(1f, peak, 1e-3f);
            Assert.Less(decayed, peak);
            Assert.Greater(decayed, 0f);
            env.Advance(1f);
            Assert.AreEqual(0f, env.Weight);
            Assert.AreEqual(0, env.ActiveKicks);
        }

        [Test]
        public void Flinch_CancelRemovesKick_DuplicateIdIgnored()
        {
            var env = new FlinchEnvelope();
            env.Add(7, 1f, Vector3.back);
            env.Add(7, 1f, Vector3.back);
            Assert.AreEqual(1, env.ActiveKicks);
            env.Advance(0.05f);
            Assert.Greater(env.Weight, 0f);
            env.Cancel(7);
            Assert.AreEqual(0f, env.Weight);
        }

        [Test]
        public void CosmeticFreeze_HoldsPose_ThenCatchesUp()
        {
            var f = new CosmeticFreeze { CatchUpSeconds = 0.1f };
            f.Begin(1, 0.1f, new Vector3(1, 0, 0), Quaternion.identity);
            var live = new Vector3(2, 0, 0);
            f.Resolve(live, Quaternion.identity, out var p, out _);
            Assert.AreEqual(1f, p.x, 1e-5f);
            Assert.AreEqual(0f, f.AnimatorSpeed);
            f.Step(0.05f);
            f.Resolve(new Vector3(5, 0, 0), Quaternion.identity, out p, out _);
            Assert.AreEqual(1f, p.x, 1e-5f, "root stays held while the live pose moves on");
            f.Step(0.06f); // hold over -> catch-up
            Assert.AreEqual(CosmeticFreeze.Phase.CatchUp, f.State);
            Assert.AreEqual(1f, f.AnimatorSpeed);
            f.Resolve(new Vector3(5, 0, 0), Quaternion.identity, out p, out _);
            Assert.AreEqual(1f, p.x, 1e-4f); // catch-up begins at the held pose, no pop
            f.Step(0.05f);
            f.Resolve(new Vector3(5, 0, 0), Quaternion.identity, out p, out _);
            Assert.Greater(p.x, 1f);
            Assert.Less(p.x, 5f);
            f.Step(0.1f);
            Assert.IsFalse(f.IsActive);
            f.Resolve(new Vector3(5, 0, 0), Quaternion.identity, out p, out _);
            Assert.AreEqual(5f, p.x, 1e-5f);
        }

        [Test]
        public void CosmeticFreeze_OverlapKeepsLongerRemaining_AndCancelStops()
        {
            var f = new CosmeticFreeze();
            f.Begin(1, 0.2f, Vector3.zero, Quaternion.identity);
            f.Begin(2, 0.1f, Vector3.one, Quaternion.identity);
            Assert.AreEqual(0.2f, f.HoldRemaining, 1e-5f);
            f.Cancel(2); // not the owning event
            Assert.IsTrue(f.IsActive);
            f.Cancel(1);
            Assert.IsFalse(f.IsActive);
        }

        [Test]
        public void CosmeticHitStop_OnlyCosmeticFlag_FreezesTransformAndAnimator()
        {
            var host = Go("c");
            var anim = host.AddComponent<Animator>();
            var hs = host.AddComponent<CosmeticHitStop>();
            hs.Bind(2);
            host.transform.position = new Vector3(1, 0, 0);

            var simFrozen = SimEvents.Create(5, SimEventType.HitStopStarted, 2, Vector3.zero, param0: 6, param1: 0);
            hs.OnSimEvent(in simFrozen);
            Assert.IsFalse(hs.Freeze.IsActive, "PvE victim: sim does the freezing");

            var cosmetic = SimEvents.Create(6, SimEventType.HitStopStarted, 2, Vector3.zero, param0: 6, param1: 1);
            hs.OnSimEvent(in cosmetic);
            Assert.IsTrue(hs.Freeze.IsActive);
            host.transform.position = new Vector3(3, 0, 0); // interpolation moved the root
            hs.Tick(1f / 60f);
            Assert.AreEqual(1f, host.transform.position.x, 1e-4f);
            Assert.IsFalse(anim.enabled);

            for (int i = 0; i < 8; i++) hs.Tick(1f / 60f); // hold ends (6 ticks) and catch-up begins
            Assert.IsTrue(anim.enabled);

            hs.OnSimEventCancelled(in cosmetic);
            host.transform.position = new Vector3(9, 0, 0);
            hs.Tick(1f / 60f);
            Assert.AreEqual(9f, host.transform.position.x, 1e-4f);
        }

        [Test]
        public void Ragdoll_SwapsOnDied_AndRestoresOnCancel()
        {
            var host = Go("c");
            var model = new GameObject("model");
            model.transform.SetParent(host.transform, false);
            _gos.Add(model);
            var anim = model.AddComponent<Animator>();
            var bone = new GameObject("hips");
            bone.transform.SetParent(model.transform, false);
            bone.transform.localPosition = new Vector3(0, 1, 0);
            bone.AddComponent<BoxCollider>();
            var rb = bone.AddComponent<Rigidbody>();
            var rag = host.AddComponent<RagdollSwap>();
            rag.Bind(2);
            Assert.AreEqual(1, rag.BodyCount);
            Assert.IsTrue(rb.isKinematic);

            var other = SimEvents.Create(8, SimEventType.Died, 3, Vector3.zero);
            rag.OnSimEvent(in other);
            Assert.IsFalse(rag.IsRagdolled);

            var died = SimEvents.Create(9, SimEventType.Died, 2, Vector3.zero);
            rag.OnSimEvent(in died);
            Assert.IsTrue(rag.IsRagdolled);
            Assert.IsFalse(anim.enabled);
            Assert.IsFalse(rb.isKinematic);
            Assert.IsNull(model.transform.parent, "model detached from the sim-driven root");

            rag.OnSimEventCancelled(in died);
            Assert.IsFalse(rag.IsRagdolled);
            Assert.IsTrue(anim.enabled);
            Assert.IsTrue(rb.isKinematic);
            Assert.AreEqual(host.transform, model.transform.parent);
            Assert.AreEqual(1f, bone.transform.localPosition.y, 1e-5f);
        }

        [Test]
        public void Stepper_AccumulatesFixedSteps()
        {
            var s = Go("s").AddComponent<CosmeticPhysicsStepper>();
            Assert.AreEqual(0, s.Accumulate(0.01f));
            Assert.AreEqual(1, s.Accumulate(0.01f)); // 0.02 > 1/60
            Assert.AreEqual(4, s.Accumulate(1f), "capped per frame");
        }

        [Test]
        public void ShoveProxy_IsKinematicOnCharacterLayerBody()
        {
            var host = Go("c");
            var proxy = host.AddComponent<CosmeticShoveProxy>();
            Assert.IsNotNull(proxy.Body);
            Assert.IsTrue(proxy.Body.isKinematic);
            Assert.IsNotNull(proxy.Capsule);
        }

        [Test]
        public void ExplosionResponder_ZeroRadiusPushesNothing()
        {
            var r = Go("r").AddComponent<CosmeticExplosionResponder>();
            Assert.AreEqual(0, r.ApplyExplosion(Vector3.zero, 0f));
        }
    }
}
