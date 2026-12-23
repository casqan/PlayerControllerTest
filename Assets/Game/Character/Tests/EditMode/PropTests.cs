using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>M3 task 05: sim props, explosive barrel, radial hit generation, chain reactions (Design/06).</summary>
    public class PropTests
    {
        private const int BarrelId = 50;
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null)
                    Object.DestroyImmediate(o);
            _created.Clear();
        }

        /// <summary>Motor whose line of sight is cut by a wall plane at x = BlockX (segments crossing it are blocked).</summary>
        private sealed class BlockingMotor : ICharacterMotor, ISimWorldQuery
        {
            public float? BlockX;
            public void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt, ref MotorHits hits) { }
            public bool HasGround(Vector3 position, float maxDrop) => true;
            public bool LineOfSight(Vector3 from, Vector3 to) =>
                !BlockX.HasValue || (from.x - BlockX.Value) * (to.x - BlockX.Value) > 0f;
        }

        private SimTables Tables(bool needsLos = false, float falloff = 1f, float maxHealth = 30f, int hitStop = 6)
        {
            var d = ScriptableObject.CreateInstance<PropDefinition>();
            d.name = "Barrel";
            d.SetStableId(BarrelId);
            d.maxHealth = maxHealth;
            d.bodyHeight = 1f;
            d.explosionRadius = 4f;
            d.explosionDamage = 40f;
            d.explosionPoise = 60f;
            d.falloff = falloff;
            d.explosionImpulse = new Vector3(14f, 6f, 0f);
            d.hitStopTicks = hitStop;
            d.explosionNeedsLineOfSight = needsLos;
            _created.Add(d);
            return SimTablesBaker.Bake(new List<IdentifiedDefinition> { d });
        }

        private static WorldState[] NewWorld()
        {
            var w = new WorldState[1];
            WorldStateOps.Reset(ref w[0]);
            return w;
        }

        private static int Char(ref WorldState w, Vector3 pos)
        {
            int id = WorldStateOps.AddCharacter(ref w, new CharacterSpawn { Position = pos, Rotation = Quaternion.identity, Team = 1 });
            w.Character(id).Resources.Health.Current = w.Character(id).Resources.Health.Max = 100f;
            return id;
        }

        private static void Hurt(ref WorldState w, int propId, float damage, int source)
        {
            WorldStateOps.PushPending(ref w, new PendingHit
            {
                TargetId = propId, TargetKind = PendingTargetKind.Prop, SourceEntityId = source, Damage = damage,
                Kind = PendingHitKind.MeleeHit, SourceActionId = 9,
            });
        }

        private static List<PendingHit> Queue(ref WorldState w)
        {
            var l = new List<PendingHit>();
            for (int i = 0; i < w.Pending.Count; i++) l.Add(w.PendingAt(i));
            return l;
        }

        private static List<SimEvent> Events(ref WorldState w, SimEventType type)
        {
            var l = new List<SimEvent>();
            for (int i = 0; i < w.Events.Count; i++)
                if (w.EventAt(i).Type == type) l.Add(w.EventAt(i));
            return l;
        }

        // ---------------- Damage and the one-tick delay ----------------

        [Test]
        public void Hit_ReducesHealth_EmitsPropDamaged_AndKeepsTheOwner()
        {
            SimTables t = Tables();
            var w = NewWorld();
            int p = WorldStateOps.AddProp(ref w[0], BarrelId, Vector3.zero, Quaternion.identity, t);
            Assert.AreEqual(30f, w[0].Prop(p).Health);
            Hurt(ref w[0], p, 10f, 3);
            PropSystem.Run(ref w[0], new SimContext(0, new FlatGroundTestMotor(), t));
            Assert.AreEqual(20f, w[0].Prop(p).Health);
            Assert.AreEqual(3, w[0].Prop(p).OwnerEntityId);
            Assert.AreEqual(0, w[0].Prop(p).Flags & (byte)PropStateFlags.Detonating);
            List<SimEvent> ev = Events(ref w[0], SimEventType.PropDamaged);
            Assert.AreEqual(1, ev.Count);
            Assert.AreEqual(-p, ev[0].EntityId);
            Assert.AreEqual(10f, ev[0].ParamF0);
            Assert.AreEqual(3, ev[0].Param1);
        }

        [Test]
        public void LethalHit_ArmsDetonationForNextTick_NotThisOne()
        {
            SimTables t = Tables();
            var w = NewWorld();
            int p = WorldStateOps.AddProp(ref w[0], BarrelId, Vector3.zero, Quaternion.identity, t);
            w[0].Tick = 4;
            Hurt(ref w[0], p, 99f, 1);
            var ctx = new SimContext(4, new FlatGroundTestMotor(), t);
            PropSystem.Run(ref w[0], ctx);
            Assert.AreNotEqual(0, w[0].Prop(p).Flags & (byte)PropStateFlags.Detonating);
            Assert.AreEqual(5, w[0].Prop(p).DetonateTick);

            WorldStateOps.ClearPending(ref w[0]);
            PropSystem.RunDetonations(ref w[0], ctx);
            Assert.AreEqual(0, Events(ref w[0], SimEventType.PropDetonated).Count, "not on the tick it was killed");

            w[0].Tick = 5;
            PropSystem.RunDetonations(ref w[0], new SimContext(5, new FlatGroundTestMotor(), t));
            Assert.AreEqual(1, Events(ref w[0], SimEventType.PropDetonated).Count);
            Assert.IsFalse(w[0].Prop(p).IsSolid, "destroyed: collider off");
        }

        [Test]
        public void DestroyedProp_LeavesTheWorldOnALaterTick_AndIgnoresFurtherHits()
        {
            SimTables t = Tables();
            var w = NewWorld();
            int p = WorldStateOps.AddProp(ref w[0], BarrelId, Vector3.zero, Quaternion.identity, t);
            ref PropState ps = ref w[0].Prop(p);
            ps.Health = 0f;
            ps.Flags |= (byte)PropStateFlags.Detonating;
            ps.DetonateTick = 2;
            w[0].Tick = 2;
            var ctx = new SimContext(2, new FlatGroundTestMotor(), t);
            PropSystem.RunDetonations(ref w[0], ctx);
            WorldStateOps.ClearPending(ref w[0]);
            Hurt(ref w[0], p, 10f, 1);
            PropSystem.Run(ref w[0], ctx);
            Assert.AreEqual(1, w[0].Prop(p).Active, "kept through the tick it detonated (presenters read it)");
            Assert.AreEqual(0, Events(ref w[0], SimEventType.PropDamaged).Count);
            w[0].Tick = 3;
            PropSystem.Run(ref w[0], new SimContext(3, new FlatGroundTestMotor(), t));
            Assert.AreEqual(0, w[0].Prop(p).Active);
        }

        // ---------------- Explosion hits ----------------

        private static void ArmNow(ref WorldState w, int propId, int owner, int tick)
        {
            ref PropState p = ref w.Prop(propId);
            p.Health = 0f;
            p.Flags |= (byte)PropStateFlags.Detonating;
            p.DetonateTick = tick;
            p.OwnerEntityId = owner;
            w.Tick = tick;
        }

        [Test]
        public void Explosion_EnqueuesRadialHitsWithFalloff_IncludingTheOwner()
        {
            SimTables t = Tables(falloff: 1f);
            var w = NewWorld();
            int owner = Char(ref w[0], new Vector3(2f, 0f, 0f));
            int near = Char(ref w[0], new Vector3(0f, 0f, 1f));
            int far = Char(ref w[0], new Vector3(0f, 0f, 9f));
            int p = WorldStateOps.AddProp(ref w[0], BarrelId, Vector3.zero, Quaternion.identity, t);
            ArmNow(ref w[0], p, owner, 3);
            PropSystem.RunDetonations(ref w[0], new SimContext(3, new FlatGroundTestMotor(), t));

            List<PendingHit> q = Queue(ref w[0]);
            Assert.AreEqual(2, q.Count, "owner and near; far is out of range");
            PendingHit self = q[0], other = q[1];
            Assert.AreEqual(owner, self.TargetId);
            Assert.AreEqual(near, other.TargetId);
            Assert.AreEqual(owner, self.SourceEntityId, "owner = source: the explosion can hurt its owner");
            Assert.AreEqual(PendingHitKind.Explosion, self.Kind);
            Assert.AreEqual((byte)(PendingHitFlags.Radial | PendingHitFlags.AffectsSelf), self.Flags);
            Assert.AreEqual(p * 256 + 0, self.SourceSequence);
            Assert.AreEqual(p * 256 + 1, other.SourceSequence);
            Assert.AreEqual(6, self.HitStopTicks);
            Assert.AreEqual(4f, self.Radius);

            // Centre of the barrel body is at y = 0.5, character centre at y = 0.9 (body height 1.8).
            float dSelf = Mathf.Sqrt(4f + 0.16f), dNear = Mathf.Sqrt(1f + 0.16f);
            float fSelf = 1f - dSelf / 4f, fNear = 1f - dNear / 4f;
            Assert.AreEqual(40f * fSelf, self.Damage, 1e-3f);
            Assert.AreEqual(60f * fSelf, self.PoiseDamage, 1e-3f);
            Assert.AreEqual(40f * fNear, other.Damage, 1e-3f);
            Assert.Greater(other.Damage, self.Damage, "closer = more damage");
            Assert.AreEqual(14f * fSelf, self.Impulse.x, 1e-3f, "pushed away from the centre (+X)");
            Assert.AreEqual(0f, self.Impulse.z, 1e-4f);
            Assert.AreEqual(6f * fSelf, self.Impulse.y, 1e-3f, "vertical bias launches");
            Assert.AreEqual(14f * fNear, other.Impulse.z, 1e-3f, "near character is pushed along +Z");
            Assert.AreEqual(0, w[0].Pending.Overflow);
            Assert.AreEqual(1, Events(ref w[0], SimEventType.PropDetonated).Count);
            _ = far;
        }

        [Test]
        public void Explosion_FalloffExponent_ShapesTheDamage()
        {
            float Damage(float falloff)
            {
                SimTables t = Tables(falloff: falloff);
                var w = NewWorld();
                int c = Char(ref w[0], new Vector3(0f, 0f, 2f));
                int p = WorldStateOps.AddProp(ref w[0], BarrelId, Vector3.zero, Quaternion.identity, t);
                ArmNow(ref w[0], p, 0, 1);
                PropSystem.RunDetonations(ref w[0], new SimContext(1, new FlatGroundTestMotor(), t));
                Assert.AreEqual(c, Queue(ref w[0])[0].TargetId);
                Assert.AreEqual(0, Queue(ref w[0])[0].SourceEntityId, "no owner = environment");
                return Queue(ref w[0])[0].Damage;
            }
            Assert.AreEqual(40f, Damage(0f), 1e-3f, "falloff 0: full damage inside the radius");
            Assert.Greater(Damage(1f), Damage(2f));
        }

        [Test]
        public void Explosion_LineOfSight_BlocksWhenEnabled_AndIgnoredWhenDisabled()
        {
            int Hits(bool needsLos)
            {
                SimTables t = Tables(needsLos: needsLos);
                var w = NewWorld();
                Char(ref w[0], new Vector3(-2f, 0f, 0f)); // behind the wall
                Char(ref w[0], new Vector3(2f, 0f, 0f)); // clear
                int p = WorldStateOps.AddProp(ref w[0], BarrelId, Vector3.zero, Quaternion.identity, t);
                ArmNow(ref w[0], p, 0, 1);
                PropSystem.RunDetonations(ref w[0], new SimContext(1, new BlockingMotor { BlockX = -1f }, t));
                return w[0].Pending.Count;
            }
            Assert.AreEqual(1, Hits(true));
            Assert.AreEqual(2, Hits(false));
        }

        [Test]
        public void Explosion_SkipsDeadCharacters()
        {
            SimTables t = Tables();
            var w = NewWorld();
            int c = Char(ref w[0], new Vector3(1f, 0f, 0f));
            w[0].Character(c).Flags |= CharacterFlags.Dead;
            int p = WorldStateOps.AddProp(ref w[0], BarrelId, Vector3.zero, Quaternion.identity, t);
            ArmNow(ref w[0], p, 0, 1);
            PropSystem.RunDetonations(ref w[0], new SimContext(1, new FlatGroundTestMotor(), t));
            Assert.AreEqual(0, w[0].Pending.Count);
        }

        // ---------------- Chain reactions through the full tick ----------------

        [Test]
        public void ChainReaction_StepsOneTickPerHop_AndOwnerIsInherited()
        {
            SimTables t = Tables();
            var runner = new SimRunner(new FlatGroundTestMotor(), t, seed: 1);
            ref WorldState w = ref runner.World;
            int player = Char(ref w, new Vector3(30f, 0f, 0f)); // far away, only the owner id matters
            int a = WorldStateOps.AddProp(ref w, BarrelId, new Vector3(0f, 0f, 0f), Quaternion.identity, t);
            int b = WorldStateOps.AddProp(ref w, BarrelId, new Vector3(2f, 0f, 0f), Quaternion.identity, t);
            int c = WorldStateOps.AddProp(ref w, BarrelId, new Vector3(4f, 0f, 0f), Quaternion.identity, t);
            runner.SaveSnapshot();
            var inputs = new TickInputs();

            // Tick 0: the player's melee hit kills A (phase 13).
            Hurt(ref w, a, 999f, player);
            runner.Step(in inputs);
            Assert.AreNotEqual(0, w.Prop(a).Flags & (byte)PropStateFlags.Detonating);
            Assert.AreEqual(1, w.Prop(a).DetonateTick);

            // Tick 1: A detonates and damages B (kills it with these numbers: 40 * (1 - 2/4) = 20 < 30 -> not lethal alone).
            runner.Step(in inputs);
            Assert.AreEqual(1, DetonatedAt(ref w).Count);
            Assert.AreEqual(-a, DetonatedAt(ref w)[0].EntityId);
            Assert.Less(w.Prop(b).Health, 30f);
            Assert.AreEqual(player, w.Prop(b).OwnerEntityId, "owner inherited through the chain");
        }

        private static List<SimEvent> DetonatedAt(ref WorldState w) => Events(ref w, SimEventType.PropDetonated);

        [Test]
        public void ChainReaction_LethalExplosion_DetonatesNeighbourOneTickLater()
        {
            SimTables t = Tables(maxHealth: 15f); // 40 * (1 - 2/4) = 20 >= 15: a neighbour 2 m away dies
            var runner = new SimRunner(new FlatGroundTestMotor(), t, seed: 1);
            ref WorldState w = ref runner.World;
            int player = Char(ref w, new Vector3(30f, 0f, 0f));
            int a = WorldStateOps.AddProp(ref w, BarrelId, new Vector3(0f, 0f, 0f), Quaternion.identity, t);
            int b = WorldStateOps.AddProp(ref w, BarrelId, new Vector3(2f, 0f, 0f), Quaternion.identity, t);
            int c = WorldStateOps.AddProp(ref w, BarrelId, new Vector3(4f, 0f, 0f), Quaternion.identity, t);
            runner.SaveSnapshot();
            var inputs = new TickInputs();

            Hurt(ref w, a, 999f, player);
            var detonatedTick = new Dictionary<int, int>();
            for (int i = 0; i < 8; i++)
            {
                runner.Step(in inputs);
                foreach (SimEvent e in DetonatedAt(ref w))
                    detonatedTick[-e.EntityId] = e.Tick;
                Assert.AreEqual(0, w.Pending.Overflow);
            }
            Assert.AreEqual(1, detonatedTick[a]);
            Assert.AreEqual(2, detonatedTick[b], "one tick per hop");
            Assert.AreEqual(3, detonatedTick[c], "one tick per hop");
            Assert.AreEqual(0, w.Prop(a).Active, "cleared after detonating");
            Assert.AreEqual(0, w.Prop(b).Active);
            Assert.AreEqual(0, w.Prop(c).Active);
        }

        [Test]
        public void ExplosionHit_ReachesTheOwnerThroughTheQueue_WithOwnerAsSource()
        {
            // Full tick: the queue is consumed by the Reactions phase, so check the observable events instead.
            SimTables t = Tables();
            var runner = new SimRunner(new FlatGroundTestMotor(), t, seed: 1);
            ref WorldState w = ref runner.World;
            int player = Char(ref w, new Vector3(1.5f, 0f, 0f));
            int a = WorldStateOps.AddProp(ref w, BarrelId, Vector3.zero, Quaternion.identity, t);
            runner.SaveSnapshot();
            var inputs = new TickInputs();
            Hurt(ref w, a, 999f, player);
            runner.Step(in inputs); // tick 0: barrel killed
            Assert.AreEqual(0, Events(ref w, SimEventType.PropDetonated).Count);
            runner.Step(in inputs); // tick 1: detonates; the explosion hit is queued and applied the same tick
            List<SimEvent> det = Events(ref w, SimEventType.PropDetonated);
            Assert.AreEqual(1, det.Count);
            Assert.AreEqual(player, det[0].Param1, "owner = last attacker");
            Assert.AreEqual(4f, det[0].ParamF0);
            Assert.AreEqual(0, w.Pending.Count, "queue cleared after the Reactions phase");
        }

        // ---------------- Rollback ----------------

        [Test]
        public void PropState_IsRollbackSafe_HashEqualAfterReplay()
        {
            SimTables t = Tables(maxHealth: 15f);
            var runner = new SimRunner(new FlatGroundTestMotor(), t, seed: 9);
            ref WorldState w = ref runner.World;
            Char(ref w, new Vector3(1f, 0f, 1f));
            int a = WorldStateOps.AddProp(ref w, BarrelId, Vector3.zero, Quaternion.identity, t);
            WorldStateOps.AddProp(ref w, BarrelId, new Vector3(2f, 0f, 0f), Quaternion.identity, t);
            // Arm barrel A to blow at tick 5 (part of the snapshot, so replays reproduce it).
            ArmNow(ref w, a, 1, 5);
            w.Tick = 0;
            runner.SaveSnapshot();
            var inputs = new TickInputs();
            var hashes = new ulong[16];
            for (int i = 0; i < 15; i++)
            {
                runner.Step(in inputs);
                hashes[i] = runner.Hash();
            }
            ulong final = runner.Hash();
            for (int depth = 1; depth <= 8; depth++)
            {
                Assert.IsTrue(runner.RollbackAndReplay(runner.Tick - depth), "depth " + depth);
                Assert.AreEqual(final, runner.Hash(), "rollback depth " + depth);
            }
            Assert.AreEqual(0, runner.World.Prop(a).Active);
        }
    }
}
