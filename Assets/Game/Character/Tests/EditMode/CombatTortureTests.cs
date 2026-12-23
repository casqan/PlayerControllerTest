using System.Collections.Generic;
using System.IO;
using Game.Character.Data;
using Game.Character.DebugTools;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>
    /// M3 done criterion: rollback torture (random depth 1-8, every tick) reports zero divergences with barrels,
    /// projectiles in flight and juggles active; input-log record -> replay is deterministic over the same scenario;
    /// prop-target hits from several attackers resolve in canonical order.
    /// </summary>
    public class CombatTortureTests
    {
        private const int Launcher = 11, Juggle = 12, SpecLaunch = 20, SpecJuggle = 21, MovesetId = 10, BarrelId = 50;
        private const int PlayerArch = 40, DummyArch = 41, Set = 30, ReactionBase = 1;
        private const int Ticks = 600;

        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null)
                    Object.DestroyImmediate(o);
            _created.Clear();
        }

        // ---------------- content ----------------

        private T Make<T>(int id, string name) where T : IdentifiedDefinition
        {
            var d = ScriptableObject.CreateInstance<T>();
            d.name = name;
            d.SetStableId(id);
            _created.Add(d);
            return d;
        }

        private ActionDefinition Act(int id, int len, ActionTier tier, bool reaction, bool ungrounded, params ActionWindowAuthoring[] windows)
        {
            var a = Make<ActionDefinition>(id, "Action" + id);
            a.lengthTicks = len;
            a.tier = tier;
            a.stopAtLedge = false;
            a.forcedReaction = reaction;
            a.ungrounded = ungrounded;
            a.windows.AddRange(windows);
            return a;
        }

        private static ActionWindowAuthoring W(ActionWindowType type, int s, int e, CancelCategoryMask mask = CancelCategoryMask.None,
            int param = 0) => new ActionWindowAuthoring(type, s, e, mask, 0f, param);

        private SimTables Bake()
        {
            ActionDefinition stagger = Act(ReactionBase, 20, ActionTier.Forced, true, false);
            ActionDefinition knockback = Act(ReactionBase + 1, 30, ActionTier.Forced, true, false);
            ActionDefinition launch = Act(ReactionBase + 2, 200, ActionTier.Forced, true, true);
            ActionDefinition down = Act(ReactionBase + 3, 60, ActionTier.Forced, true, false,
                W(ActionWindowType.Invulnerable, 0, 14), W(ActionWindowType.Cancel, 15, 59, CancelCategoryMask.Evade));
            ActionDefinition death = Act(ReactionBase + 4, 90, ActionTier.Forced, true, false);

            const CancelCategoryMask Cancel = CancelCategoryMask.Basic | CancelCategoryMask.Evade;
            ActionDefinition launcher = Act(Launcher, 28, ActionTier.Basic, false, false,
                W(ActionWindowType.Hitbox, 4, 7, param: SpecLaunch), W(ActionWindowType.Cancel, 8, 27, Cancel),
                W(ActionWindowType.InputBuffer, 0, 27));
            ActionDefinition juggle = Act(Juggle, 22, ActionTier.Basic, false, false,
                W(ActionWindowType.Hitbox, 3, 6, param: SpecJuggle), W(ActionWindowType.Cancel, 7, 21, Cancel),
                W(ActionWindowType.InputBuffer, 0, 21));

            HitboxSpecDefinition Spec(int id, float damage, Vector3 impulse, ReactionTier min)
            {
                var s = Make<HitboxSpecDefinition>(id, "Spec" + id);
                s.damage = damage;
                s.poiseDamage = 12f;
                s.hitStopTicks = 4;
                s.impulseLocal = impulse;
                s.minReaction = min;
                s.shapes.Add(new HitShapeAuthoring(0, HitShapeKind.Sphere, new Vector3(0f, 1f, 1f), new Vector3(1.6f, 0f, 0f)));
                return s;
            }

            HitboxSpecDefinition specLaunch = Spec(SpecLaunch, 5f, new Vector3(0f, 4f, 0.5f), ReactionTier.Launch);
            HitboxSpecDefinition specJuggle = Spec(SpecJuggle, 2f, new Vector3(0f, 3f, 0.2f), ReactionTier.Stagger);

            var set = Make<ReactionSetDefinition>(Set, "Set");
            set.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Stagger, forcedAction = stagger });
            set.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Knockback, forcedAction = knockback });
            set.reactions.Add(new ReactionAuthoring
            {
                tier = ReactionTier.Launch, forcedAction = launch, gravityScale = 0.6f,
                onWall = new ImpactAuthoring { kind = ImpactKind.Reflect, coefficient = 0.5f, minSpeed = 1f },
                onGround = new ImpactAuthoring { kind = ImpactKind.ForcedAction, forcedAction = down, minSpeed = 0f },
            });
            set.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Knockdown, forcedAction = down });
            set.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Death, forcedAction = death });

            CharacterArchetypeDefinition Arch(int id, ArchetypeFlagMask flags)
            {
                var a = Make<CharacterArchetypeDefinition>(id, "Arch" + id);
                a.flags = flags;
                a.mass = 1f;
                a.massClass = 1;
                a.maxHealth = 400f;
                a.maxPoise = 20f;
                a.poiseRegenPerTick = 0.5f;
                a.poiseRegenDelayTicks = 90;
                a.energyMax = 100f;
                a.knockbackImpulse = 3f;
                a.launchImpulse = 8f;
                a.reactionSet = set;
                return a;
            }

            var moveset = Make<MovesetDefinition>(MovesetId, "Moveset");
            moveset.actions.AddRange(new[] { launcher, juggle });
            moveset.entryTransitions.Add(new TransitionAuthoring { target = launcher, button = AuthoringButton.LightAttack });
            foreach (ActionDefinition from in new[] { launcher, juggle })
            {
                var at = new ActionTransitions { from = from };
                at.transitions.Add(new TransitionAuthoring { target = juggle, button = AuthoringButton.LightAttack });
                moveset.actionTransitions.Add(at);
            }

            var barrel = Make<PropDefinition>(BarrelId, "Barrel");
            barrel.maxHealth = 9f;
            barrel.bodyHeight = 1f;
            barrel.explosionRadius = 5f;
            barrel.explosionDamage = 15f;
            barrel.explosionPoise = 40f;
            barrel.falloff = 0f;
            barrel.explosionImpulse = new Vector3(4f, 4f, 0f);
            barrel.hitStopTicks = 4;

            var defs = new List<IdentifiedDefinition>
            {
                stagger, knockback, launch, down, death, launcher, juggle, specLaunch, specJuggle, set, moveset, barrel,
                Arch(PlayerArch, ArchetypeFlagMask.PlayerControlled), Arch(DummyArch, ArchetypeFlagMask.Dummy),
            };
            return SimTablesBaker.Bake(defs);
        }

        /// <summary>Attacker (entity 1) faces +x at the origin; victim (2) at x = 1.5; barrels at (1.2, 1.3) and (4.5, 0.5); wall at x = 6.</summary>
        private SimRunner Build(SimTables tables)
        {
            var motor = new ProjectileSteppingMotor();
            motor.Inner.WallX = 6f;
            var r = new SimRunner(motor, tables, SimConstants.DefaultHistoryTicks, 11);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn
            {
                Rotation = Quaternion.Euler(0f, 90f, 0f), Team = 1, ArchetypeId = PlayerArch, MovesetId = MovesetId,
            }, tables);
            WorldStateOps.AddCharacter(ref r.World, new CharacterSpawn
            {
                Rotation = Quaternion.identity, Team = 2, ArchetypeId = DummyArch, Position = new Vector3(1.5f, 0f, 0f),
            }, tables);
            for (int id = 1; id <= 2; id++)
            {
                r.World.Character(id).Motor.IsStableOnGround = 1;
                r.World.Character(id).Motor.FoundAnyGround = 1;
            }

            WorldStateOps.AddProp(ref r.World, BarrelId, new Vector3(1.2f, 0f, 1.3f), Quaternion.identity, tables);
            WorldStateOps.AddProp(ref r.World, BarrelId, new Vector3(4.5f, 0f, 0.5f), Quaternion.identity, tables);
            r.SaveSnapshot();
            return r;
        }

        private static void Fill(ref TickInputs inputs, int tick)
        {
            inputs.Clear();
            if (tick % 18 == 0) inputs.AtSlot(0).ButtonsHeld = (uint)InputButton.LightAttack;
        }

        private sealed class Tally
        {
            public int Launches, Hits, Detonations, PropDamaged, MaxProjectiles, WallImpacts;

            public void Add(ref WorldState w)
            {
                for (int i = 0; i < w.Events.Count; i++)
                {
                    SimEvent e = w.Events.Get(i);
                    switch (e.Type)
                    {
                        case SimEventType.HitLanded:
                            Hits++;
                            if (SimEvents.HitLandedTier(in e) == ReactionTier.Launch) Launches++;
                            break;
                        case SimEventType.PropDetonated: Detonations++; break;
                        case SimEventType.PropDamaged: PropDamaged++; break;
                        case SimEventType.WallImpact: WallImpacts++; break;
                    }
                }

                int n = 0;
                for (int i = 0; i < ProjectileArray.Capacity; i++)
                    if (w.ProjectileAt(i).Active != 0) n++;
                if (n > MaxProjectiles) MaxProjectiles = n;
            }
        }

        // ---------------- torture ----------------

        [TestCase(1UL)]
        [TestCase(2UL)]
        [TestCase(77UL)]
        public void Torture_BarrelsProjectilesAndJuggles_ZeroDivergences_AndSameHashAsStraightRun(ulong seed)
        {
            SimTables tables = Bake();
            SimRunner straight = Build(tables);
            var hashes = new List<ulong>();
            var tally = new Tally();
            var inputs = new TickInputs[1];
            for (int i = 0; i < Ticks; i++)
            {
                Fill(ref inputs[0], straight.Tick);
                straight.Step(in inputs[0]);
                tally.Add(ref straight.World);
                hashes.Add(straight.Hash());
            }

            // The scenario must really exercise what the criterion names.
            Assert.GreaterOrEqual(tally.Launches, 1, "juggle: launch hits");
            Assert.GreaterOrEqual(tally.Hits, 6, "juggle: repeated hits");
            Assert.GreaterOrEqual(tally.Detonations, 2, "chained barrels");
            Assert.GreaterOrEqual(tally.MaxProjectiles, 3, "projectiles in flight");

            SimRunner tortured = Build(tables);
            var torture = new RollbackTorture(tortured, seed);
            for (int i = 0; i < Ticks; i++)
            {
                Fill(ref inputs[0], tortured.Tick);
                tortured.Step(in inputs[0]);
                Assert.IsTrue(torture.Step(), torture.LastDivergence?.ToString());
                Assert.AreEqual(hashes[i], tortured.Hash(), $"tick {i}");
            }

            Assert.AreEqual(0, torture.Divergences);
            Assert.Greater(torture.Rollbacks, Ticks - 20);
            Assert.AreEqual(straight.Hash(), tortured.Hash());
            TestContext.WriteLine($"seed {seed}: {Ticks} ticks, {torture.Rollbacks} rollbacks, {torture.ReplayedTicks} replayed, " +
                                  $"divergences {torture.Divergences}; launches {tally.Launches} hits {tally.Hits} " +
                                  $"detonations {tally.Detonations} wall {tally.WallImpacts} maxProjectiles {tally.MaxProjectiles}");
        }

        // ---------------- input log ----------------

        [Test]
        public void InputLog_RecordSaveReplay_SameScenario_IsDeterministic_AlsoUnderTorture()
        {
            SimTables tables = Bake();
            SimRunner live = Build(tables);
            var rec = new InputLogRecorder(live, 60);
            var inputs = new TickInputs[1];
            for (int i = 0; i < Ticks; i++)
            {
                int tick = live.Tick;
                Fill(ref inputs[0], tick);
                live.Step(in inputs[0]);
                rec.Capture(tick);
            }

            InputLog log = rec.Finish();
            string path = Path.Combine(Path.GetTempPath(), $"gcil_combat_{System.Guid.NewGuid():N}.gcil");
            try
            {
                log.Save(path);
                InputLog loaded = InputLog.Load(path);
                for (int run = 0; run < 2; run++)
                {
                    InputLogReplayResult res = InputLogReplayer.Replay(loaded, new ProjectileSteppingMotorWithWall(), tables);
                    Assert.IsTrue(res.Success, res.ToString());
                    Assert.AreEqual(live.Hash(), res.FinalHash);
                }

                InputLogReplayResult tortured = InputLogReplayer.Replay(loaded, new ProjectileSteppingMotorWithWall(), tables,
                    torture: true, tortureSeed: 9);
                Assert.IsTrue(tortured.Success, tortured.ToString());
                Assert.AreEqual(0, tortured.TortureDivergences);
                Assert.Greater(tortured.TortureRollbacks, Ticks - 20);
                Assert.AreEqual(live.Hash(), tortured.FinalHash);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        private sealed class ProjectileSteppingMotorWithWall : ICharacterMotor, ISimWorldQuery, ISimPropColliders
        {
            private readonly ProjectileSteppingMotor _m = new ProjectileSteppingMotor { Inner = { WallX = 6f } };

            public void Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt,
                ref MotorHits hits) => _m.Move(entityId, ref state, desiredVelocity, desiredRotation, dt, ref hits);

            public bool HasGround(Vector3 position, float maxDrop) => _m.HasGround(position, maxDrop);
            public bool LineOfSight(Vector3 from, Vector3 to) => _m.LineOfSight(from, to);
            public void SyncProps(in WorldState world) => _m.SyncProps(in world);
        }

        // ---------------- prop-target hit ordering (phase 13) ----------------

        [Test]
        public void PropHitsFromTwoAttackers_ResolveIdentically_RegardlessOfGenerationOrder()
        {
            SimTables tables = Bake();
            var ctx = new SimContext(0, new FlatGroundTestMotor(), tables);

            WorldState[] Run(bool reversed)
            {
                var w = new WorldState[1];
                WorldStateOps.Reset(ref w[0], 1);
                for (int i = 0; i < 3; i++)
                    WorldStateOps.AddCharacter(ref w[0], new CharacterSpawn { Rotation = Quaternion.identity, Team = (byte)(i + 1) }, tables);
                int p = WorldStateOps.AddProp(ref w[0], BarrelId, Vector3.zero, Quaternion.identity, tables);
                for (int k = 0; k < 3; k++)
                {
                    int source = reversed ? 3 - k : k + 1;
                    WorldStateOps.PushPending(ref w[0], new PendingHit
                    {
                        TargetId = p, TargetKind = PendingTargetKind.Prop, SourceEntityId = source, SourceSequence = source,
                        Damage = 1f + source, Kind = PendingHitKind.MeleeHit, SourceActionId = 9,
                    });
                }

                ReactionSystem.Run(ref w[0], in ctx);
                PropSystem.Run(ref w[0], in ctx);
                WorldStateOps.ClearPending(ref w[0]);
                return w;
            }

            WorldState[] a = Run(false);
            WorldState[] b = Run(true);
            Assert.AreEqual(StateHash.World(in a[0]), StateHash.World(in b[0]), "state (incl. event order) is generation-order independent");
            Assert.AreEqual(3, a[0].Prop(1).OwnerEntityId, "the last hit in canonical order (highest source id) owns the prop");
            Assert.AreEqual(9f - 2f - 3f - 4f, a[0].Prop(1).Health);
            for (int i = 0; i < a[0].Events.Count; i++)
                Assert.AreEqual(a[0].Events.Get(i).EventId, b[0].Events.Get(i).EventId, "event " + i);
        }
    }
}
