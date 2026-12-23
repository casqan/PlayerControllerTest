using System;
using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.DebugTools;
using Game.Character.Sim;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Character.Tests
{
    /// <summary>M3 task 01: combat rows, pools, baking, validation, state layout and the phase wiring contract.</summary>
    public class CombatDataTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
                if (o != null)
                    Object.DestroyImmediate(o);
            _created.Clear();
        }

        private T Make<T>(int id, string name) where T : IdentifiedDefinition
        {
            var d = ScriptableObject.CreateInstance<T>();
            d.name = name;
            d.SetStableId(id);
            _created.Add(d);
            return d;
        }

        private ActionDefinition Action(int id, int length = 20)
        {
            var a = Make<ActionDefinition>(id, "Action" + id);
            a.lengthTicks = length;
            return a;
        }

        private HitboxSpecDefinition Spec(int id)
        {
            var s = Make<HitboxSpecDefinition>(id, "Spec" + id);
            s.damage = 12f;
            s.poiseDamage = 8f;
            s.impulseLocal = new Vector3(1f, 2f, 5f);
            s.hitStopTicks = 5;
            s.multiHitIntervalTicks = 7;
            s.energyGain = 3f;
            s.minReaction = ReactionTier.Stagger;
            s.radial = true;
            // Authored out of order on purpose: the baker sorts by tick (stable).
            s.shapes.Add(new HitShapeAuthoring(4, HitShapeKind.Capsule, new Vector3(0f, 1f, 1.5f), new Vector3(0.3f, 0.6f, 0f), new Vector3(0f, 90f, 0f)));
            s.shapes.Add(new HitShapeAuthoring(0, HitShapeKind.Sphere, new Vector3(0.5f, 1f, 0.8f), new Vector3(0.4f, 0f, 0f)));
            s.shapes.Add(new HitShapeAuthoring(2, HitShapeKind.Box, new Vector3(0f, 1f, 1f), new Vector3(0.5f, 0.5f, 0.5f)));
            return s;
        }

        private List<IdentifiedDefinition> CombatSet(out ActionDefinition attack)
        {
            ActionDefinition hit = Action(1), knock = Action(2), down = Action(3);
            attack = Action(4);
            attack.windows.Add(new ActionWindowAuthoring(ActionWindowType.Hitbox, 3, 8, param: 20));
            attack.startCostResource = ResourceKind.Stamina;
            attack.startCostAmount = 12f;
            attack.cooldownSlot = 2;
            attack.cooldownTicks = 90;
            attack.energyGainOnHit = 1.5f;
            knock.forcedReaction = true;
            down.forcedReaction = true;
            down.ungrounded = true;

            HitboxSpecDefinition spec = Spec(20);
            spec.reactionOverride = down;

            var set = Make<ReactionSetDefinition>(30, "Set30");
            set.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Knockback, forcedAction = knock, impulseMultiplier = 1.5f });
            set.reactions.Add(new ReactionAuthoring
            {
                tier = ReactionTier.Launch, forcedAction = down, gravityScale = 0.6f, maxExternalSpeed = 18,
                onWall = new ImpactAuthoring { kind = ImpactKind.Reflect, coefficient = 0.5f, minSpeed = 5f },
                onGround = new ImpactAuthoring { kind = ImpactKind.ForcedAction, forcedAction = down },
            });
            set.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Flinch });

            var arch = Make<CharacterArchetypeDefinition>(40, "Arch40");
            arch.reactionSet = set;
            arch.mass = 80f;
            arch.massClass = 2;
            arch.flags = ArchetypeFlagMask.PlayerControlled;
            arch.launchImpulse = 0.2f;

            var prop = Make<PropDefinition>(50, "Barrel");
            return new List<IdentifiedDefinition> { hit, knock, down, attack, spec, set, arch, prop };
        }

        [Test]
        public void Layout_IsPaddingFree_AndSizesMatch()
        {
            Assert.IsNull(SimLayout.Validate());
            Assert.AreEqual(56, UnsafeSize<ActionRow>());
            Assert.AreEqual(44, UnsafeSize<HitboxSpecRow>());
            Assert.AreEqual(44, UnsafeSize<HitShapeKey>());
            Assert.AreEqual(16, UnsafeSize<ImpactRow>());
            Assert.AreEqual(52, UnsafeSize<ReactionRow>());
            Assert.AreEqual(8, UnsafeSize<ReactionSetRow>());
            Assert.AreEqual(56, UnsafeSize<CharacterArchetypeRow>());
            Assert.AreEqual(44, UnsafeSize<PropDefRow>());
            Assert.AreEqual(72, PendingHit.Size);
            Assert.AreEqual(88, PropState.Size);
            Assert.LessOrEqual(UnsafeSize<CharacterState>(), SimConstants.CharacterStride);
            foreach (Type t in new[]
                     {
                         typeof(ActionRow), typeof(HitboxSpecRow), typeof(HitShapeKey), typeof(ImpactRow), typeof(ReactionRow),
                         typeof(ReactionSetRow), typeof(CharacterArchetypeRow), typeof(PropDefRow), typeof(CombatTuning),
                         typeof(ResourceTuning), typeof(SimTuning),
                     })
                Assert.IsNull(SimLayout.CheckType(t), t.Name);
            // MaxPendingHits (256) must cover explosions + HitStopOnly entries: 2 entries per hit, 32 hits/tick headroom check.
            Assert.GreaterOrEqual(SimConstants.MaxPendingHits, 256);
        }

        private static int UnsafeSize<T>() where T : unmanaged => Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<T>();

        [Test]
        public void Bake_HitboxSpec_RoundTrips_WithSortedKeyedShapes()
        {
            SimTables t = SimTablesBaker.Bake(CombatSet(out _));
            Assert.IsTrue(t.TryGetHitboxSpec(20, out HitboxSpecRow s));
            Assert.AreEqual(12f, s.Damage);
            Assert.AreEqual(8f, s.PoiseDamage);
            Assert.AreEqual(new Vector3(1f, 2f, 5f), s.ImpulseLocal);
            Assert.AreEqual(5, s.HitStopTicks);
            Assert.AreEqual(7, s.MultiHitIntervalTicks);
            Assert.AreEqual(3f, s.EnergyGain);
            Assert.AreEqual(ReactionTier.Stagger, s.MinReaction);
            Assert.AreEqual(3, s.ReactionOverrideId);
            Assert.IsTrue(s.Has(HitboxFlags.Radial));
            Assert.IsFalse(s.Has(HitboxFlags.AffectsSelf));
            ReadOnlySpan<HitShapeKey> k = t.Shapes(in s);
            Assert.AreEqual(3, k.Length);
            Assert.AreEqual(0, k[0].Tick);
            Assert.AreEqual(HitShapeKind.Sphere, k[0].Kind);
            Assert.AreEqual(2, k[1].Tick);
            Assert.AreEqual(HitShapeKind.Box, k[1].Kind);
            Assert.AreEqual(4, k[2].Tick);
            Assert.AreEqual(HitShapeKind.Capsule, k[2].Kind);
            Assert.AreEqual(0.6f, k[2].Extents.y, 1e-6f);
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.Euler(0f, 90f, 0f), k[2].Rotation), 1e-3f);
            Assert.IsFalse(t.TryGetHitboxSpec(999, out _));
        }

        [Test]
        public void Bake_ReactionSet_Archetype_Prop_RoundTrip()
        {
            SimTables t = SimTablesBaker.Bake(CombatSet(out _));
            Assert.IsTrue(t.TryGetReactionSet(30, out ReactionSetRow set));
            ReadOnlySpan<ReactionRow> rows = t.ReactionRows(in set);
            Assert.AreEqual(3, rows.Length);
            Assert.AreEqual(ReactionTier.Flinch, rows[0].Tier);   // sorted by tier
            Assert.AreEqual(ReactionTier.Knockback, rows[1].Tier);
            Assert.AreEqual(ReactionTier.Launch, rows[2].Tier);
            Assert.IsTrue(t.TryGetReaction(30, ReactionTier.Launch, out ReactionRow launch));
            Assert.AreEqual(3, launch.ForcedActionId);
            Assert.AreEqual(0.6f, launch.GravityScale);
            Assert.AreEqual(18, launch.MaxExternalSpeed);
            Assert.AreEqual(ImpactKind.Reflect, launch.OnWall.Kind);
            Assert.AreEqual(5f, launch.OnWall.MinSpeed);
            Assert.AreEqual(ImpactKind.ForcedAction, launch.OnGround.Kind);
            Assert.AreEqual(3, launch.OnGround.ForcedActionId);
            Assert.IsFalse(t.TryGetReaction(30, ReactionTier.Death, out _));
            Assert.IsFalse(t.TryGetReaction(0, ReactionTier.Launch, out _));

            Assert.IsTrue(t.TryGetArchetype(40, out CharacterArchetypeRow a));
            Assert.AreEqual(80f, a.Mass);
            Assert.AreEqual(2, a.MassClass);
            Assert.AreEqual(30, a.ReactionSetId);
            Assert.IsTrue(a.Has(ArchetypeFlags.PlayerControlled));
            Assert.AreEqual(0.2f, a.LaunchImpulse);

            Assert.IsTrue(t.TryGetPropDef(50, out PropDefRow p));
            Assert.IsTrue(p.Has(PropDefFlags.ExplosionNeedsLineOfSight));
            Assert.Greater(p.ExplosionRadius, 0f);
        }

        [Test]
        public void Bake_ActionCombatFields_RoundTrip()
        {
            SimTables t = SimTablesBaker.Bake(CombatSet(out ActionDefinition attack));
            Assert.IsTrue(t.TryGetAction(attack.StableId, out ActionRow a));
            Assert.AreEqual(ResourceKind.Stamina, a.StartCostResource);
            Assert.AreEqual(12f, a.StartCostAmount);
            Assert.AreEqual(2, a.CooldownSlot);
            Assert.AreEqual(90, a.CooldownTicks);
            Assert.AreEqual(1.5f, a.EnergyGainOnHit);
            Assert.IsTrue(t.TryGetAction(3, out ActionRow down));
            Assert.IsTrue(down.Has(ActionFlags.ForcedReaction));
            Assert.IsTrue(down.Has(ActionFlags.Ungrounded));
            Assert.IsFalse(a.Has(ActionFlags.ForcedReaction));
        }

        [Test]
        public void ContentHash_IsStable_AcrossOrder_AndChangesWithData()
        {
            List<IdentifiedDefinition> set = CombatSet(out _);
            ulong h1 = SimTablesBaker.Bake(set).ContentHash;
            set.Reverse();
            Assert.AreEqual(h1, SimTablesBaker.Bake(set).ContentHash);
            ((HitboxSpecDefinition)set.Find(d => d.StableId == 20)).damage = 13f;
            Assert.AreNotEqual(h1, SimTablesBaker.Bake(set).ContentHash);

            var asset = ScriptableObject.CreateInstance<SimTuningAsset>();
            _created.Add(asset);
            ulong a = SimTablesBaker.Bake(new List<IdentifiedDefinition>(), asset).ContentHash;
            CombatTuning ct = asset.Combat;
            ct.PoiseRegenDelayTicks++;
            asset.Combat = ct;
            Assert.AreNotEqual(a, SimTablesBaker.Bake(new List<IdentifiedDefinition>(), asset).ContentHash);
            ResourceTuning rt = asset.Resource;
            rt.SprintStaminaPerTick += 0.1f;
            asset.Resource = rt;
            Assert.AreNotEqual(a, SimTablesBaker.Bake(new List<IdentifiedDefinition>(), asset).ContentHash);
        }

        [Test]
        public void Validate_RejectsBrokenReferences_AndRanges()
        {
            // Hitbox window pointing at an id that is not a HitboxSpec.
            List<IdentifiedDefinition> set = CombatSet(out ActionDefinition attack);
            attack.windows[0].param = 3;
            Assert.Throws<ArgumentException>(() => SimTablesBaker.Bake(set));
            attack.windows[0].param = 20;

            // Override action that is not registered.
            var ghost = Action(77);
            ((HitboxSpecDefinition)set.Find(d => d.StableId == 20)).reactionOverride = ghost;
            Assert.Throws<ArgumentException>(() => SimTablesBaker.Bake(set));
            ((HitboxSpecDefinition)set.Find(d => d.StableId == 20)).reactionOverride = Action(70000);
            Assert.Throws<BakeException>(() => SimTablesBaker.Bake(set));
            ((HitboxSpecDefinition)set.Find(d => d.StableId == 20)).reactionOverride = null;

            // Cooldown slot without ticks.
            attack.cooldownTicks = 0;
            Assert.Throws<ArgumentException>(() => SimTablesBaker.Bake(set));
            attack.cooldownTicks = 90;

            // No shapes.
            var empty = Make<HitboxSpecDefinition>(90, "Empty");
            Assert.Throws<BakeException>(() => SimTablesBaker.Bake(new List<IdentifiedDefinition> { empty }));

            // Archetype with bad thresholds.
            var bad = Make<CharacterArchetypeDefinition>(91, "Bad");
            bad.knockbackImpulse = 1f;
            bad.launchImpulse = 0.5f;
            Assert.Throws<ArgumentException>(() => SimTablesBaker.Bake(new List<IdentifiedDefinition> { bad }));

            // Duplicate reaction tier.
            var dup = Make<ReactionSetDefinition>(92, "Dup");
            dup.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Stagger });
            dup.reactions.Add(new ReactionAuthoring { tier = ReactionTier.Stagger });
            Assert.Throws<BakeException>(() => SimTablesBaker.Bake(new List<IdentifiedDefinition> { dup }));

            // Everything restored bakes fine.
            Assert.DoesNotThrow(() => SimTablesBaker.Bake(set));
        }

        [Test]
        public void Tuning_Defaults_AreValid_AndInvalidIsRejected()
        {
            Assert.IsNull(CombatTuning.Default.Validate());
            Assert.IsNull(ResourceTuning.Default.Validate());
            CombatTuning ct = CombatTuning.Default;
            ct.BodyCapsuleHeight = 0.1f;
            Assert.IsNotNull(ct.Validate());
            ct = CombatTuning.Default;
            ct.MaxSweepSubSteps = 0;
            Assert.IsNotNull(ct.Validate());
            SimTuning st = SimTuning.Default;
            st.Combat.MaxExternalSpeed = 0f;
            Assert.Throws<ArgumentException>(() => new SimTables(Array.Empty<DefinitionEntry>(), Array.Empty<IBakedTable>(), st));
            Assert.AreEqual(0.7f, CombatTuning.Default.MassWeight(1));
            Assert.AreEqual(0.1f, CombatTuning.Default.MassWeight(3));
        }

        [Test]
        public void AddCharacter_WithArchetype_InitialisesPoolsAndMassClass()
        {
            SimTables t = SimTablesBaker.Bake(CombatSet(out _));
            var world = new WorldState();
            WorldStateOps.Reset(ref world, 1);
            int id = WorldStateOps.AddCharacter(ref world, new CharacterSpawn { Team = 2, ArchetypeId = 40 }, t);
            CharacterState c = world.GetCharacter(id);
            Assert.AreEqual(40, c.ArchetypeId);
            Assert.AreEqual(2, c.MassClass);
            Assert.AreEqual(100f, c.Resources.Health.Current);
            Assert.AreEqual(100f, c.Resources.Health.Max);
            Assert.AreEqual(100f, c.Resources.Stamina.Max);
            Assert.AreEqual(0.8f, c.Resources.Stamina.RegenPerTick);
            Assert.AreEqual(0f, c.Resources.Energy.Current);
            Assert.AreEqual(100f, c.Resources.Energy.Max);
            Assert.AreEqual(30f, c.Poise.Current);
            Assert.IsTrue(t.TryGetArchetypeOf(in c, out CharacterArchetypeRow row));
            Assert.AreEqual(80f, row.Mass);

            // Without tables: only the id is stored.
            int id2 = WorldStateOps.AddCharacter(ref world, new CharacterSpawn { ArchetypeId = 40 });
            Assert.AreEqual(0f, world.GetCharacter(id2).Resources.Health.Max);

            int prop = WorldStateOps.AddProp(ref world, 50, Vector3.zero, Quaternion.identity, t);
            Assert.AreEqual(30f, world.Prop(prop).Health);
            Assert.IsTrue(world.Prop(prop).IsSolid);
            world.Prop(prop).Flags = (byte)PropStateFlags.Destroyed;
            Assert.IsFalse(world.Prop(prop).IsSolid);
        }

        [Test]
        public void PvPRules_Resolve()
        {
            SimTables t = SimTablesBaker.Bake(CombatSet(out _));
            var world = new WorldState();
            WorldStateOps.Reset(ref world, 1);
            int a = WorldStateOps.AddCharacter(ref world, new CharacterSpawn { Team = 1, ArchetypeId = 40 }, t);
            int b = WorldStateOps.AddCharacter(ref world, new CharacterSpawn { Team = 2, ArchetypeId = 40 }, t);
            int d = WorldStateOps.AddCharacter(ref world, new CharacterSpawn { Team = 3 }, t);
            int f = WorldStateOps.AddCharacter(ref world, new CharacterSpawn { Team = 1 }, t);

            PvPResult pvp = PvPRules.Resolve(world.Character(a), world.Character(b), t);
            Assert.IsTrue(pvp.CanHit);
            Assert.IsFalse(pvp.VictimSimHitStop);
            Assert.AreEqual(1f, pvp.AttackerHitStopScale);

            PvPResult pve = PvPRules.Resolve(world.Character(a), world.Character(d), t);
            Assert.IsTrue(pve.CanHit);
            Assert.IsTrue(pve.VictimSimHitStop);

            Assert.IsFalse(PvPRules.Resolve(world.Character(a), world.Character(f), t).CanHit, "same team");
            Assert.IsTrue(PvPRules.Resolve(world.Character(a), world.Character(a), t).CanHit, "self is the caller's decision");

            world.Character(d).Flags |= CharacterFlags.Dead;
            Assert.IsFalse(PvPRules.Resolve(world.Character(a), world.Character(d), t).CanHit);
            Assert.IsFalse(PvPRules.ResolveEnvironment(world.Character(d)).CanHit);
            Assert.IsTrue(PvPRules.ResolveEnvironment(world.Character(b)).CanHit);

            SimTuning st = SimTuning.Default;
            st.Combat.FriendlyFire = 1;
            var ff = new SimTables(Array.Empty<DefinitionEntry>(), Array.Empty<IBakedTable>(), st);
            Assert.IsTrue(PvPRules.Resolve(world.Character(a), world.Character(f), ff).CanHit);
        }

        [Test]
        public void SimEvents_CombatKeys_PackAndSeparate()
        {
            int p = SimEvents.PackHitLanded(ReactionTier.Launch, 7);
            var e = new SimEvent { Param1 = p };
            Assert.AreEqual(ReactionTier.Launch, SimEvents.HitLandedTier(in e));
            Assert.AreEqual(7, SimEvents.HitLandedAttacker(in e));

            // Two attackers, same action, same victim, same tick: different EventIds.
            SimEvent a = SimEvents.Create(10, SimEventType.HitLanded, 3, Vector3.zero, 5, SimEvents.CombatWindowKey(1, 0), 0);
            SimEvent b = SimEvents.Create(10, SimEventType.HitLanded, 3, Vector3.zero, 5, SimEvents.CombatWindowKey(2, 0), 0);
            Assert.AreNotEqual(a.EventId, b.EventId);
            // Prop events (negative entity id) do not collide with character events.
            SimEvent pr = SimEvents.Create(10, SimEventType.PropDetonated, -3, Vector3.zero);
            SimEvent ch = SimEvents.Create(10, SimEventType.PropDetonated, 3, Vector3.zero);
            Assert.AreNotEqual(pr.EventId, ch.EventId);
            var buf = new SimEventBuffer();
            Assert.AreEqual(EmitResult.Emitted, SimEvents.Emit(ref buf, in a));
            Assert.AreEqual(EmitResult.Emitted, SimEvents.Emit(ref buf, in b));
            Assert.AreEqual(EmitResult.Duplicate, SimEvents.Emit(ref buf, in a));
        }

        [Test]
        public void PendingQueue_RoundTrips72ByteEntries()
        {
            var world = new WorldState();
            WorldStateOps.Reset(ref world, 1);
            var h = new PendingHit
            {
                TargetId = 2, SourceEntityId = 1, SourceSequence = 5, Kind = PendingHitKind.HitStopOnly, Radius = 3f,
                EnergyGain = 4f, AttackerHitStopTicks = 6, ReactionOverrideId = 9, TargetKind = PendingTargetKind.Prop,
                Flags = (byte)(PendingHitFlags.AffectsSelf | PendingHitFlags.Radial),
            };
            Assert.IsTrue(WorldStateOps.PushPending(ref world, in h));
            ref PendingHit r = ref world.PendingAt(0);
            Assert.AreEqual(PendingHitKind.HitStopOnly, r.Kind);
            Assert.AreEqual(PendingTargetKind.Prop, r.TargetKind);
            Assert.AreEqual(6, r.AttackerHitStopTicks);
            Assert.AreEqual(9, r.ReactionOverrideId);
            Assert.AreEqual(4f, r.EnergyGain);
        }

        [Test]
        public void TestMotor_WallPlane_ReportsHitWall()
        {
            var motor = new FlatGroundTestMotor { WallX = 5f };
            var m = new MotorState { Position = new Vector3(4.99f, 0f, 0f), Rotation = Quaternion.identity, IsStableOnGround = 1 };
            var hits = new MotorHits();
            motor.Move(1, ref m, new Vector3(6f, 0f, 0f), Quaternion.identity, 1f / 60f, ref hits);
            Assert.AreEqual(1, hits.HitWall);
            Assert.AreEqual(5f, m.Position.x, 1e-5f);
            Assert.AreEqual(6f, hits.WallImpactSpeed, 1e-5f);
            Assert.AreEqual(new Vector3(-1f, 0f, 0f), hits.WallNormal);
            Assert.IsTrue(motor.LineOfSight(Vector3.zero, Vector3.one));
            m.Position = Vector3.zero;
            motor.Move(1, ref m, new Vector3(-6f, 0f, 0f), Quaternion.identity, 1f / 60f, ref hits);
            Assert.AreEqual(0, hits.HitWall);
        }

        [Test]
        public void TransitionLog_FormatsNewReasons()
        {
            foreach (SimTransitionReason r in new[]
                     {
                         SimTransitionReason.InsufficientResource, SimTransitionReason.OnCooldown, SimTransitionReason.HitRegistryFull,
                         SimTransitionReason.HitIgnoredInvulnerable, SimTransitionReason.HitIgnoredByPvP,
                         SimTransitionReason.PoiseAbsorbed, SimTransitionReason.PendingImpulseDeferred,
                     })
            {
                var rec = SimTransitionRecord.Make(1, 1, SimTransitionSubject.Hit, SimTransitionOutcome.Rejected, r, 2, 3);
                string s = TransitionLog.Describe(in rec);
                Assert.IsFalse(string.IsNullOrEmpty(s));
                StringAssert.DoesNotContain("(2, 3)", s, $"{r} fell through to the default format");
            }
        }

        [Test]
        public void ForcedStart_StartsActionWithoutBufferOrCost_AndStubsAreInert()
        {
            ActionDefinition hit = Action(1);
            hit.forcedReaction = true;
            hit.startCostResource = ResourceKind.Stamina;
            hit.startCostAmount = 50f;
            SimTables t = SimTablesBaker.Bake(new List<IdentifiedDefinition> { hit });
            var world = new WorldState();
            WorldStateOps.Reset(ref world, 1);
            int id = WorldStateOps.AddCharacter(ref world, new CharacterSpawn());
            var ctx = new SimContext(0, new FlatGroundTestMotor(), t);
            ref CharacterState c = ref world.Character(id);
            c.Buffer = new BufferState { Intent = IntentType.Press, Button = 2, ExpiryRemainingFx = 1 << 20 };
            Assert.IsTrue(ForcedActions.Start(ref c, in ctx, ref world.Events, 1));
            Assert.AreEqual(1, c.Action.ActionId);
            Assert.IsFalse(c.Buffer.HasIntent);
            Assert.AreEqual(0f, c.Resources.Stamina.Current);
            Assert.AreEqual(1, world.Events.Count);
            SimEvent e = world.Events.Get(0);
            Assert.AreEqual(SimEventType.ActionStarted, e.Type);
            Assert.AreEqual((int)ActionStartKind.Forced, e.Param1);
            Assert.IsFalse(ForcedActions.Start(ref c, in ctx, ref world.Events, 999));
        }
    }
}
